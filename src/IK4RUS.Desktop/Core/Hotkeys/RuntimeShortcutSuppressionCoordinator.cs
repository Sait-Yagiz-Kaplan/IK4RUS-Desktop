using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using IK4RUS.Desktop.Core.Gaming;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Hotkeys;

/// <summary>
/// Event-driven foreground window change source (zero continuous polling, zero global keyboard hook).
/// </summary>
public interface IForegroundWindowChangeSource : IDisposable
{
    bool IsListening { get; }
    event Action<string>? ForegroundProcessChanged;
    string GetCurrentForegroundProcessName();
    bool Start();
    void Stop();
}

/// <summary>
/// Lightweight Win32 SetWinEventHook (EVENT_SYSTEM_FOREGROUND, WINEVENT_OUTOFCONTEXT) observer.
/// Guarantees:
/// - ZERO continuous polling timer and ZERO global keyboard hook (WH_KEYBOARD_LL is never used).
/// - Installed ONLY while at least one enabled per-app shortcut rule exists; unhooked immediately otherwise.
/// - Cleanly releases its hook via UnhookWinEvent on Stop/Dispose.
/// </summary>
public sealed class Win32ForegroundWindowChangeSource : IForegroundWindowChangeSource
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private WinEventDelegate? _winEventProc;
    private IntPtr _hookHandle;
    private string _lastNormalizedProcess = string.Empty;
    private bool _disposed;

    public bool IsListening => _hookHandle != IntPtr.Zero;
    public event Action<string>? ForegroundProcessChanged;

    public bool Start()
    {
        if (_disposed) return false;
        if (_hookHandle != IntPtr.Zero) return true;

        _lastNormalizedProcess = GetCurrentForegroundProcessName();
        _winEventProc = OnWinEvent;
        _hookHandle = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND,
            EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _winEventProc,
            0,
            0,
            WINEVENT_OUTOFCONTEXT);

        if (_hookHandle == IntPtr.Zero)
        {
            _winEventProc = null;
            return false;
        }

        return true;
    }

    public void Stop()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWinEvent(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
        _winEventProc = null;
        _lastNormalizedProcess = string.Empty;
    }

    public string GetCurrentForegroundProcessName()
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        return ResolveNormalizedProcessName(fg);
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || eventType != EVENT_SYSTEM_FOREGROUND) return;
        string proc = ResolveNormalizedProcessName(hwnd != IntPtr.Zero ? hwnd : NativeMethods.GetForegroundWindow());
        if (string.Equals(proc, _lastNormalizedProcess, StringComparison.OrdinalIgnoreCase))
            return;

        _lastNormalizedProcess = proc;
        ForegroundProcessChanged?.Invoke(proc);
    }

    private string ResolveNormalizedProcessName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return string.Empty;
        try
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == _ownPid) return string.Empty;

            IntPtr hProc = NativeMethods.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc != IntPtr.Zero)
            {
                try
                {
                    var sb = new StringBuilder(512);
                    uint size = (uint)sb.Capacity;
                    if (NativeMethods.QueryFullProcessImageName(hProc, 0, sb, ref size) && size > 0)
                    {
                        string exe = Path.GetFileNameWithoutExtension(sb.ToString(0, (int)size));
                        return GamingModeClassifier.NormalizeProcessName(exe);
                    }
                }
                finally
                {
                    NativeMethods.CloseHandle(hProc);
                }
            }
        }
        catch { }

        return string.Empty;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}

public sealed record RuntimeSuppressionSnapshot(
    string ActiveForegroundProcess,
    bool IsGamingModeActive,
    bool IsForegroundHookListening,
    IReadOnlyList<string> SuppressedGlobalSlotIds,
    bool IsPointerSuppressedByAppRule,
    bool IsForegroundHookFailed = false,
    IReadOnlyList<string>? FailedRestoreSlotIds = null,
    string? ActiveBoundProfileId = null);

/// <summary>
/// Event-driven runtime coordinator that ACTUALLY releases (UnregisterHotKey) IK4RUS's own global
/// hotkeys when a suppressed foreground app or opt-in Gaming Mode becomes active, and restores
/// (RegisterHotKey) them cleanly when focus leaves or Gaming Mode ends.
///
/// Guarantees:
/// - Never merely drops WM_HOTKEY while holding the OS hotkey hostage.
/// - Only releases/restores IK4RUS's own registered global hotkey slots.
/// - Installs zero WinEvent hook when no per-app rules are enabled (zero background cost).
/// - Fails safely if SetWinEventHook fails (never strands hotkeys suspended without a focus-exit observer).
/// - Tracks and surfaces RestoreSlot failures (e.g., OS error 1409 occupied or error 5) with retry support.
/// - Zero continuous polling and zero global keyboard hook.
/// </summary>
public sealed class RuntimeShortcutSuppressionCoordinator : IDisposable
{
    private readonly IGlobalHotkeySlotRegistrar _registrar;
    private readonly ShortcutAppRulesService _appRules;
    private readonly IForegroundWindowChangeSource _foregroundSource;
    private readonly bool _ownsForegroundSource;
    private readonly Action<Action>? _marshalToUiThread;
    private readonly Dictionary<string, HotkeyRegistrationStatus> _failedRestores = new(StringComparer.OrdinalIgnoreCase);

    private string _currentForegroundProcess = string.Empty;
    private string? _activeBoundProfileId;
    private bool _isGamingModeActive;
    private bool _isForegroundHookFailed;
    private string? _lastHookError;
    private bool _disposed;

    public event Action<RuntimeSuppressionSnapshot>? SuppressionStateChanged;
    public event Action<string, HotkeyRegistrationStatus>? SlotRestoreFailed;
    public event Action<string, string?>? AppBoundProfileChanged;

    public bool IsForegroundHookListening => _foregroundSource.IsListening;
    public bool IsForegroundHookFailed => _isForegroundHookFailed;
    public string? LastHookError => _lastHookError;
    public string CurrentForegroundProcess => _currentForegroundProcess;
    public string? ActiveBoundProfileId => _activeBoundProfileId;
    public bool IsGamingModeActive => _isGamingModeActive;

    public IReadOnlyDictionary<string, HotkeyRegistrationStatus> GetFailedRestores() =>
        new Dictionary<string, HotkeyRegistrationStatus>(_failedRestores, StringComparer.OrdinalIgnoreCase);

    public RuntimeShortcutSuppressionCoordinator(
        IGlobalHotkeySlotRegistrar registrar,
        ShortcutAppRulesService appRules,
        IForegroundWindowChangeSource? foregroundSource = null,
        Action<Action>? marshalToUiThread = null)
    {
        _registrar = registrar ?? throw new ArgumentNullException(nameof(registrar));
        _appRules = appRules ?? throw new ArgumentNullException(nameof(appRules));
        if (foregroundSource is not null)
        {
            _foregroundSource = foregroundSource;
            _ownsForegroundSource = false;
        }
        else
        {
            _foregroundSource = new Win32ForegroundWindowChangeSource();
            _ownsForegroundSource = true;
        }
        _marshalToUiThread = marshalToUiThread;

        _appRules.RulesChanged += OnRulesChanged;
        _foregroundSource.ForegroundProcessChanged += OnForegroundProcessChanged;

        SyncHookLifecycleAndReconcile();
    }

    public void SetGamingModeActive(bool active)
    {
        if (_disposed) return;
        RunOnUiThread(() =>
        {
            if (_disposed || _isGamingModeActive == active) return;
            _isGamingModeActive = active;
            ReconcileOnUiThread();
        });
    }

    public void ReconcileNow()
    {
        if (_disposed) return;
        RunOnUiThread(SyncHookLifecycleAndReconcileOnUiThread);
    }

    public int RetryFailedRestores()
    {
        if (_disposed) return 0;
        int restoredCount = 0;
        RunOnUiThread(() =>
        {
            if (_disposed || _failedRestores.Count == 0) return;
            var enabledSet = _registrar.GetConfiguredEnabledSlotIds().ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string slotId in _failedRestores.Keys.ToList())
            {
                bool stillSuppressed = _appRules.ShouldSuppressShortcut(
                    slotId, _currentForegroundProcess, _isGamingModeActive, out _);
                if (stillSuppressed || !enabledSet.Contains(slotId))
                {
                    _failedRestores.Remove(slotId);
                    continue;
                }

                var status = _registrar.RestoreSlot(slotId);
                if (status.IsRegistered)
                {
                    _failedRestores.Remove(slotId);
                    restoredCount++;
                }
                else
                {
                    _failedRestores[slotId] = status;
                }
            }
            if (restoredCount > 0)
                SuppressionStateChanged?.Invoke(GetSnapshot());
        });
        return restoredCount;
    }

    public bool ShouldSuspendPointerTriggers(string? foregroundProcessName) =>
        !_disposed && _appRules.ShouldSuspendPointerTriggers(foregroundProcessName, out _);

    public RuntimeSuppressionSnapshot GetSnapshot()
    {
        var suppressed = ShortcutCatalogFactory.GlobalSlots
            .Where(s => _registrar.IsSlotSuspended(s.Id))
            .Select(s => s.Id)
            .ToList();
        bool ptrSupp = _appRules.ShouldSuspendPointerTriggers(_currentForegroundProcess, out _);
        return new RuntimeSuppressionSnapshot(
            _currentForegroundProcess,
            _isGamingModeActive,
            _foregroundSource.IsListening,
            suppressed,
            ptrSupp,
            _isForegroundHookFailed,
            _failedRestores.Keys.ToList(),
            _activeBoundProfileId);
    }

    private void OnRulesChanged()
    {
        if (_disposed) return;
        RunOnUiThread(SyncHookLifecycleAndReconcileOnUiThread);
    }

    private void OnForegroundProcessChanged(string normalizedProcessName)
    {
        if (_disposed) return;
        string clean = GamingModeClassifier.NormalizeProcessName(normalizedProcessName);
        RunOnUiThread(() =>
        {
            if (_disposed) return;
            _currentForegroundProcess = clean;
            ReconcileOnUiThread();
        });
    }

    private void SyncHookLifecycleAndReconcile() => RunOnUiThread(SyncHookLifecycleAndReconcileOnUiThread);

    private void SyncHookLifecycleAndReconcileOnUiThread()
    {
        if (_disposed) return;

        bool needForegroundHook = _appRules.HasAnyEnabledForegroundAppRule();
        if (needForegroundHook)
        {
            if (!_foregroundSource.IsListening)
            {
                bool started = _foregroundSource.Start();
                if (!started)
                {
                    // Safe degradation: do NOT suspend slots for per-app rules when we cannot observe focus exit!
                    _isForegroundHookFailed = true;
                    _lastHookError = "ForegroundWinEventHookStartFailed";
                    _currentForegroundProcess = string.Empty;
                }
                else
                {
                    _isForegroundHookFailed = false;
                    _lastHookError = null;
                    _currentForegroundProcess = GamingModeClassifier.NormalizeProcessName(_foregroundSource.GetCurrentForegroundProcessName());
                }
            }
            else
            {
                _isForegroundHookFailed = false;
                _lastHookError = null;
                _currentForegroundProcess = GamingModeClassifier.NormalizeProcessName(_foregroundSource.GetCurrentForegroundProcessName());
            }
        }
        else
        {
            _isForegroundHookFailed = false;
            _lastHookError = null;
            if (_foregroundSource.IsListening)
                _foregroundSource.Stop();
            _currentForegroundProcess = string.Empty;
        }

        ReconcileOnUiThread();
    }

    private void ReconcileOnUiThread()
    {
        if (_disposed) return;

        // If foreground hook is not listening, only Gaming Mode can safely drive suppression (never app-focus rules)
        string effectiveFgProcess = _foregroundSource.IsListening ? _currentForegroundProcess : string.Empty;
        var enabledSet = _registrar.GetConfiguredEnabledSlotIds().ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool changed = false;
        foreach (var slot in ShortcutCatalogFactory.GlobalSlots)
        {
            bool shouldSuppress = _appRules.ShouldSuppressShortcut(
                slot.Id,
                effectiveFgProcess,
                _isGamingModeActive,
                out string? reason);

            if (shouldSuppress)
            {
                _failedRestores.Remove(slot.Id);
                if (_registrar.IsSlotRegistered(slot.Id) || !_registrar.IsSlotSuspended(slot.Id))
                {
                    if (_registrar.SuspendSlot(slot.Id, reason ?? "Suppressed"))
                        changed = true;
                }
            }
            else if (_registrar.IsSlotSuspended(slot.Id) || _failedRestores.ContainsKey(slot.Id))
            {
                if (!enabledSet.Contains(slot.Id))
                {
                    _failedRestores.Remove(slot.Id);
                    if (_registrar.IsSlotSuspended(slot.Id))
                        _registrar.RestoreSlot(slot.Id);
                    changed = true;
                    continue;
                }

                var restoreStatus = _registrar.RestoreSlot(slot.Id);
                changed = true;

                if (restoreStatus.IsRegistered)
                {
                    _failedRestores.Remove(slot.Id);
                }
                else
                {
                    _failedRestores[slot.Id] = restoreStatus;
                    SlotRestoreFailed?.Invoke(slot.Id, restoreStatus);
                }
            }
        }

        // Reconcile per-app bound profile (if an enabled rule specifies BoundProfileId)
        string? nextBoundProfile = null;
        if (!string.IsNullOrEmpty(effectiveFgProcess) &&
            _appRules.TryGetBoundProfileId(effectiveFgProcess, out string? foundProfile))
        {
            nextBoundProfile = foundProfile;
        }
        if (!string.Equals(_activeBoundProfileId, nextBoundProfile, StringComparison.OrdinalIgnoreCase))
        {
            _activeBoundProfileId = nextBoundProfile;
            changed = true;
            AppBoundProfileChanged?.Invoke(effectiveFgProcess, nextBoundProfile);
        }

        if (changed)
            SuppressionStateChanged?.Invoke(GetSnapshot());
    }

    private void RunOnUiThread(Action action)
    {
        if (_marshalToUiThread is not null)
            _marshalToUiThread(action);
        else
            action();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _appRules.RulesChanged -= OnRulesChanged;
        _foregroundSource.ForegroundProcessChanged -= OnForegroundProcessChanged;

        _foregroundSource.Stop();
        if (_ownsForegroundSource)
            _foregroundSource.Dispose();
    }
}
