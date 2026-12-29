using System.Runtime.InteropServices;
using System.Windows.Interop;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Hotkeys;

public enum HotkeyProbeOutcome
{
    Unavailable,
    Available,
    Occupied,
    AccessDeniedOrSandbox,
    InvalidChord
}

public sealed record HotkeyProbeResult(
    ShortcutChord Chord,
    HotkeyProbeOutcome Outcome,
    int Win32Error,
    string Reason,
    bool UnregisteredCleanly)
{
    public bool IsConfirmedAvailable => Outcome == HotkeyProbeOutcome.Available && UnregisteredCleanly;
    public bool IsConfirmedOccupied => Outcome == HotkeyProbeOutcome.Occupied;
    public bool IsProbeBlocked => Outcome is HotkeyProbeOutcome.AccessDeniedOrSandbox or HotkeyProbeOutcome.Unavailable;
}

/// <summary>
/// Controlled, non-interactive RegisterHotKey availability probe abstraction.
/// Safety guarantees:
/// - NEVER interferes with existing OS or third-party hotkeys.
/// - Immediately calls UnregisterHotKey ONLY for its own successful disposable probe registration.
/// - Honestly distinguishes Available vs Occupied (1409) vs AccessDenied/Sandbox (5).
/// </summary>
public interface IHotkeyAvailabilityProbe
{
    HotkeyProbeResult Probe(ShortcutChord chord);
}

/// <summary>
/// Disposable Win32 RegisterHotKey probe using a dedicated hidden message window and isolated probe ID (0x49FE).
/// Never reuses active IK4RUS hotkey IDs (0x4943..0x495A) and never unregisters anything it did not register.
/// </summary>
public sealed class Win32DisposableHotkeyProbe : IHotkeyAvailabilityProbe, IDisposable
{
    public const int DisposableProbeHotkeyId = 0x49FE;

    private const int ErrorAccessDenied = 5;
    private const int ErrorInvalidParameter = 87;
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    private HwndSource? _hwndSource;
    private bool _disposed;

    public HotkeyProbeResult Probe(ShortcutChord chord)
    {
        if (_disposed)
            return new(chord, HotkeyProbeOutcome.Unavailable, 0, "ProbeDisposed", false);

        if (chord.IsEmpty || chord.VirtualKey == 0)
            return new(chord, HotkeyProbeOutcome.InvalidChord, ErrorInvalidParameter, "EmptyOrInvalidChord", false);

        IntPtr hwnd = EnsureMessageWindow();
        if (hwnd == IntPtr.Zero)
            return new(chord, HotkeyProbeOutcome.Unavailable, 0, "MessageWindowUnavailable", false);

        uint mods = chord.ToWin32Modifiers(noRepeat: true);
        uint vk = chord.VirtualKey;

        bool registered = NativeMethods.RegisterHotKey(hwnd, DisposableProbeHotkeyId, mods, vk);
        if (registered)
        {
            bool unregistered = NativeMethods.UnregisterHotKey(hwnd, DisposableProbeHotkeyId);
            return new(
                chord,
                HotkeyProbeOutcome.Available,
                0,
                unregistered
                    ? "RegisterHotKey succeeded and immediately unregistered cleanly (OS global table free; app-local bindings unknown)."
                    : "RegisterHotKey succeeded but UnregisterHotKey reported failure.",
                unregistered);
        }

        int err = Marshal.GetLastWin32Error();
        return err switch
        {
            ErrorHotkeyAlreadyRegistered => new(
                chord,
                HotkeyProbeOutcome.Occupied,
                err,
                "Win32 error 1409 (ERROR_HOTKEY_ALREADY_REGISTERED): Occupied in Windows global hotkey table.",
                false),
            ErrorAccessDenied => new(
                chord,
                HotkeyProbeOutcome.AccessDeniedOrSandbox,
                err,
                "Win32 error 5 (ERROR_ACCESS_DENIED): RegisterHotKey blocked by sandbox/AppContainer or UIPI.",
                false),
            ErrorInvalidParameter => new(
                chord,
                HotkeyProbeOutcome.InvalidChord,
                err,
                "Win32 error 87 (ERROR_INVALID_PARAMETER): Invalid modifier or virtual-key code.",
                false),
            _ => new(
                chord,
                HotkeyProbeOutcome.Unavailable,
                err,
                $"Win32 error {err}: RegisterHotKey could not complete probe.",
                false)
        };
    }

    private IntPtr EnsureMessageWindow()
    {
        if (_hwndSource is not null && _hwndSource.Handle != IntPtr.Zero)
            return _hwndSource.Handle;

        try
        {
            var parameters = new HwndSourceParameters("IK4RUS_DisposableHotkeyProbe")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0
            };
            _hwndSource = new HwndSource(parameters);
            return _hwndSource.Handle;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hwndSource?.Dispose();
        _hwndSource = null;
    }
}

/// <summary>
/// Deterministic headless probe for controlled automated tests.
/// </summary>
public sealed class MockHotkeyAvailabilityProbe : IHotkeyAvailabilityProbe
{
    public HashSet<string> OccupiedChords { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool SimulateAccessDeniedSandbox { get; set; }
    public List<string> ProbedChords { get; } = [];

    public HotkeyProbeResult Probe(ShortcutChord chord)
    {
        if (chord.IsEmpty)
            return new(chord, HotkeyProbeOutcome.InvalidChord, 87, "EmptyChord", false);

        ProbedChords.Add(chord.NormalizedId);

        if (SimulateAccessDeniedSandbox)
            return new(chord, HotkeyProbeOutcome.AccessDeniedOrSandbox, 5, "Simulated sandbox error 5", false);

        if (OccupiedChords.Contains(chord.NormalizedId))
            return new(chord, HotkeyProbeOutcome.Occupied, 1409, "Simulated occupied (1409)", false);

        return new(chord, HotkeyProbeOutcome.Available, 0, "Simulated available & unregistered", true);
    }
}
