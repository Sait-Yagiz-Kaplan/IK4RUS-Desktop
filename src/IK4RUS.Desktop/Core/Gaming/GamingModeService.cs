using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Gaming;

public enum GamingDetectionMode
{
    ManualOnly,
    AllowlistOnly,
    FullscreenAndAllowlist
}

public enum GamingClassificationReason
{
    Disabled,
    None,
    ManualOverride,
    AllowlistedProcess,
    ExclusiveD3DFullscreen,
    BorderlessFullscreenUnexcluded,
    ExcludedNonGameFullscreen,
    OwnProcessIgnored,
    ShellDesktopIgnored,
    GracePeriodHold
}

/// <summary>
/// Read-only foreground window metadata snapshot for Gaming Mode classification.
/// Uses ONLY standard Win32 foreground metadata — NEVER inspects game process memory,
/// NEVER calls OpenProcess(PROCESS_VM_READ), and NEVER interacts with anti-cheat drivers.
/// </summary>
public sealed record GamingForegroundSnapshot(
    string ProcessName,
    string WindowClass,
    bool IsExclusiveD3DFullscreen,
    bool IsBorderlessFullscreen,
    bool IsOwnProcess,
    string? MonitorDevice = null);

public interface IGamingForegroundProbe
{
    GamingForegroundSnapshot ProbeForeground();
}

/// <summary>
/// Safe Win32 foreground metadata probe for live Windows sessions.
/// Strictly read-only: queries GetForegroundWindow, GetClassName, GetWindowRect,
/// SHQueryUserNotificationState, and Process.ProcessName only.
/// </summary>
public sealed class Win32GamingForegroundProbe : IGamingForegroundProbe
{
    private readonly MonitorService _monitorService;
    private readonly ForegroundFocusGuard _focusGuard;
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    private uint _cachedPid;
    private string _cachedProcessName = string.Empty;
    private long _cachedAtMs;

    public Win32GamingForegroundProbe(MonitorService monitorService, ForegroundFocusGuard focusGuard)
    {
        _monitorService = monitorService;
        _focusGuard = focusGuard;
    }

    public GamingForegroundSnapshot ProbeForeground()
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero)
            return new GamingForegroundSnapshot(string.Empty, string.Empty, false, false, false);

        NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == 0 || pid == _ownPid)
            return new GamingForegroundSnapshot(string.Empty, string.Empty, false, false, pid == _ownPid);

        var cls = new StringBuilder(64);
        NativeMethods.GetClassName(fg, cls, cls.Capacity);
        string className = cls.ToString();

        string procName = ResolveProcessNameCached(pid);

        bool exclusiveD3D = NativeMethods.SHQueryUserNotificationState(out var qState) == 0 &&
                            qState == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN;

        bool borderless = false;
        string? monDevice = null;

        if (NativeMethods.GetWindowRect(fg, out var rect))
        {
            int cx = (rect.Left + rect.Right) / 2;
            int cy = (rect.Top + rect.Bottom) / 2;
            var mon = _monitorService.GetMonitors().FirstOrDefault(m =>
                cx >= m.PixelLeft && cx < m.PixelLeft + m.PixelWidth &&
                cy >= m.PixelTop && cy < m.PixelTop + m.PixelHeight)
                ?? _monitorService.GetPrimaryMonitor();

            monDevice = mon.DeviceName;
            const int tolerance = 2;
            borderless =
                rect.Left <= mon.PixelLeft + tolerance &&
                rect.Top <= mon.PixelTop + tolerance &&
                rect.Right >= mon.PixelLeft + mon.PixelWidth - tolerance &&
                rect.Bottom >= mon.PixelTop + mon.PixelHeight - tolerance;
        }

        return new GamingForegroundSnapshot(procName, className, exclusiveD3D, borderless, false, monDevice);
    }

    private string ResolveProcessNameCached(uint pid)
    {
        long now = Environment.TickCount64;
        if (pid == _cachedPid && (now - _cachedAtMs) < 400)
            return _cachedProcessName;

        string name = string.Empty;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            name = p.ProcessName;
        }
        catch { }

        _cachedPid = pid;
        _cachedProcessName = name;
        _cachedAtMs = now;
        return name;
    }
}

public sealed class GamingModeConfig
{
    public bool Enabled { get; set; } = false; // Strict opt-in OFF by default
    public GamingDetectionMode DetectionMode { get; set; } = GamingDetectionMode.FullscreenAndAllowlist;
    public int ExitGraceMs { get; set; } = 2500; // Prevents Alt+Tab flapping (0..15000ms)
    public bool SuspendPointerHooks { get; set; } = true;
    public bool PauseAudioVisualizer { get; set; } = true;
    public bool PauseDynamicWallpaper { get; set; } = true;
    public bool PauseAmbientLighting { get; set; } = true;
    public bool HideDynamicCore { get; set; } = true;
    public bool QuietNotifications { get; set; } = true;
    public bool SwitchToEcoPerformance { get; set; } = true;
    public List<string> GameAllowlist { get; set; } = [];
    public List<string> ExcludedFullscreenProcesses { get; set; } =
    [
        "explorer", "chrome", "msedge", "firefox", "zen", "brave", "opera",
        "vlc", "mpv", "mpc-hc64", "powerpnt", "mstsc", "obs64", "code", "devenv"
    ];

    public GamingModeConfig Clone() => new()
    {
        Enabled = Enabled,
        DetectionMode = DetectionMode,
        ExitGraceMs = ExitGraceMs,
        SuspendPointerHooks = SuspendPointerHooks,
        PauseAudioVisualizer = PauseAudioVisualizer,
        PauseDynamicWallpaper = PauseDynamicWallpaper,
        PauseAmbientLighting = PauseAmbientLighting,
        HideDynamicCore = HideDynamicCore,
        QuietNotifications = QuietNotifications,
        SwitchToEcoPerformance = SwitchToEcoPerformance,
        GameAllowlist = [.. GameAllowlist],
        ExcludedFullscreenProcesses = [.. ExcludedFullscreenProcesses]
    };
}

public sealed record PreGamingStateSnapshot(
    PerformanceMode PreviousPerformanceMode,
    bool PreviousNotificationFilterActive,
    DateTime CapturedUtc);

public sealed record GamingModeStatusSnapshot(
    bool IsEnabled,
    bool IsGamingActive,
    bool IsManualOverride,
    GamingClassificationReason Reason,
    string? ActiveGameProcess,
    bool PointerHooksSuspended,
    bool VisualizerPaused,
    bool WallpaperPaused,
    bool AmbientLightingPaused,
    bool DynamicCoreHidden,
    bool NotificationsQuieted);

/// <summary>
/// Pure deterministic classifier for Gaming Mode (Feature #4).
/// Never inspects process memory or anti-cheat drivers.
/// </summary>
public static class GamingModeClassifier
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow"
    };

    public static string NormalizeProcessName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        return Path.GetFileNameWithoutExtension(trimmed).Trim();
    }

    public static (bool IsGameDetected, GamingClassificationReason Reason) Classify(
        GamingForegroundSnapshot fg,
        GamingModeConfig config)
    {
        if (!config.Enabled)
            return (false, GamingClassificationReason.Disabled);

        if (config.DetectionMode == GamingDetectionMode.ManualOnly)
            return (false, GamingClassificationReason.None);

        if (fg.IsOwnProcess)
            return (false, GamingClassificationReason.OwnProcessIgnored);

        if (!string.IsNullOrWhiteSpace(fg.WindowClass) && ShellClasses.Contains(fg.WindowClass))
            return (false, GamingClassificationReason.ShellDesktopIgnored);

        string proc = NormalizeProcessName(fg.ProcessName);

        // 1. Explicit user Game Allowlist wins (supports windowed, borderless, and exclusive games)
        if (!string.IsNullOrWhiteSpace(proc) &&
            config.GameAllowlist.Any(a => NormalizeProcessName(a).Equals(proc, StringComparison.OrdinalIgnoreCase)))
        {
            return (true, GamingClassificationReason.AllowlistedProcess);
        }

        if (config.DetectionMode == GamingDetectionMode.AllowlistOnly)
            return (false, GamingClassificationReason.None);

        // 2. Fullscreen classification with explicit non-game exclusion list
        if (fg.IsExclusiveD3DFullscreen || fg.IsBorderlessFullscreen)
        {
            if (!string.IsNullOrWhiteSpace(proc) &&
                config.ExcludedFullscreenProcesses.Any(e => NormalizeProcessName(e).Equals(proc, StringComparison.OrdinalIgnoreCase)))
            {
                return (false, GamingClassificationReason.ExcludedNonGameFullscreen);
            }

            return (true, fg.IsExclusiveD3DFullscreen
                ? GamingClassificationReason.ExclusiveD3DFullscreen
                : GamingClassificationReason.BorderlessFullscreenUnexcluded);
        }

        return (false, GamingClassificationReason.None);
    }
}

/// <summary>
/// V3.0 Gaming Mode coordinator service (Feature #4):
/// - Strictly opt-in OFF by default (zero background work & zero state mutations when disabled).
/// - Classifies real foreground fullscreen/allowlisted games via safe read-only Win32 metadata only.
/// - Reversibly suspends pointer hooks, audio visualizer, dynamic wallpaper, ambient lighting,
///   Dynamic Core, and low-priority notifications while gaming, and restores the exact prior state on exit.
/// </summary>
public sealed class GamingModeService : IIk4rusService
{
    public const int MaxListEntries = 64;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly PerformanceService? _performance;
    private readonly NotificationService? _notifications;

    private GamingModeConfig _config = new();
    private PreGamingStateSnapshot? _preGamingSnapshot;
    private bool _isGamingActive;
    private bool _isManualOverride;
    private GamingClassificationReason _lastReason = GamingClassificationReason.Disabled;
    private string? _activeGameProcess;
    private DateTime? _lastDetectedUtc;
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;

    public string ServiceId => "GamingModeService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => (StateChanged?.GetInvocationList().Length ?? 0) + (ConfigChanged?.GetInvocationList().Length ?? 0);
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled { get { lock (_gate) return _config.Enabled; } }
    public bool IsGamingActive { get { lock (_gate) return _isGamingActive; } }
    public bool IsManualOverride { get { lock (_gate) return _isManualOverride; } }
    public PreGamingStateSnapshot? CapturedPreGamingState { get { lock (_gate) return _preGamingSnapshot; } }

    public event Action<GamingModeStatusSnapshot>? StateChanged;
    public event Action? ConfigChanged;

    public GamingModeService(
        string dataDirectory,
        PerformanceService? performance = null,
        NotificationService? notifications = null,
        bool enabled = false)
    {
        _storePath = Path.Combine(dataDirectory, "gaming_mode.json");
        _performance = performance;
        _notifications = notifications;
        Load();
        if (enabled && !_config.Enabled)
            _config.Enabled = true;
        _state = _config.Enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        _lastReason = _config.Enabled ? GamingClassificationReason.None : GamingClassificationReason.Disabled;
    }

    public GamingModeConfig GetConfig()
    {
        lock (_gate) return _config.Clone();
    }

    public GamingModeStatusSnapshot GetStatus()
    {
        lock (_gate) return BuildStatusLocked();
    }

    public void UpdateConfig(GamingModeConfig updated)
    {
        if (updated is null) return;
        GamingModeStatusSnapshot? exitStatus = null;
        Action? sideEffects = null;

        lock (_gate)
        {
            var clean = updated.Clone();
            clean.ExitGraceMs = Math.Clamp(clean.ExitGraceMs, 0, 15000);
            clean.GameAllowlist = clean.GameAllowlist
                .Select(GamingModeClassifier.NormalizeProcessName)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxListEntries)
                .ToList();
            clean.ExcludedFullscreenProcesses = clean.ExcludedFullscreenProcesses
                .Select(GamingModeClassifier.NormalizeProcessName)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxListEntries)
                .ToList();

            bool wasActive = _isGamingActive;
            _config = clean;
            _state = _config.Enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;

            if (!_config.Enabled && wasActive)
            {
                sideEffects = ExitGamingLocked(GamingClassificationReason.Disabled);
                exitStatus = BuildStatusLocked();
            }
            else if (!_config.Enabled)
            {
                _lastReason = GamingClassificationReason.Disabled;
            }
            else if (wasActive)
            {
                exitStatus = BuildStatusLocked();
            }

            SaveLocked();
        }

        sideEffects?.Invoke();
        ConfigChanged?.Invoke();
        if (exitStatus is not null)
            StateChanged?.Invoke(exitStatus);
    }

    public void SetEnabled(bool enabled)
    {
        var cfg = GetConfig();
        if (cfg.Enabled == enabled) return;
        cfg.Enabled = enabled;
        UpdateConfig(cfg);
    }

    public bool AddAllowedGame(string processName)
    {
        string norm = GamingModeClassifier.NormalizeProcessName(processName);
        if (string.IsNullOrWhiteSpace(norm)) return false;
        var cfg = GetConfig();
        if (cfg.GameAllowlist.Contains(norm, StringComparer.OrdinalIgnoreCase)) return false;
        cfg.GameAllowlist.Add(norm);
        cfg.ExcludedFullscreenProcesses.RemoveAll(e => e.Equals(norm, StringComparison.OrdinalIgnoreCase));
        UpdateConfig(cfg);
        return true;
    }

    public bool RemoveAllowedGame(string processName)
    {
        string norm = GamingModeClassifier.NormalizeProcessName(processName);
        var cfg = GetConfig();
        if (cfg.GameAllowlist.RemoveAll(a => a.Equals(norm, StringComparison.OrdinalIgnoreCase)) == 0)
            return false;
        UpdateConfig(cfg);
        return true;
    }

    public bool AddExcludedFullscreenApp(string processName)
    {
        string norm = GamingModeClassifier.NormalizeProcessName(processName);
        if (string.IsNullOrWhiteSpace(norm)) return false;
        var cfg = GetConfig();
        if (cfg.ExcludedFullscreenProcesses.Contains(norm, StringComparer.OrdinalIgnoreCase)) return false;
        cfg.ExcludedFullscreenProcesses.Add(norm);
        UpdateConfig(cfg);
        return true;
    }

    public bool RemoveExcludedFullscreenApp(string processName)
    {
        string norm = GamingModeClassifier.NormalizeProcessName(processName);
        var cfg = GetConfig();
        if (cfg.ExcludedFullscreenProcesses.RemoveAll(e => e.Equals(norm, StringComparison.OrdinalIgnoreCase)) == 0)
            return false;
        UpdateConfig(cfg);
        return true;
    }

    public GamingModeStatusSnapshot ActivateManual(DateTime? utcNow = null)
    {
        GamingModeStatusSnapshot status;
        Action? sideEffects = null;
        bool changed = false;
        lock (_gate)
        {
            if (!_config.Enabled)
                return BuildStatusLocked();

            _isManualOverride = true;
            if (!_isGamingActive)
            {
                sideEffects = EnterGamingLocked(GamingClassificationReason.ManualOverride, "Manual", utcNow ?? DateTime.UtcNow);
                changed = true;
            }
            else
            {
                _lastReason = GamingClassificationReason.ManualOverride;
                changed = true;
            }
            status = BuildStatusLocked();
        }
        sideEffects?.Invoke();
        if (changed) StateChanged?.Invoke(status);
        return status;
    }

    public GamingModeStatusSnapshot DeactivateManual()
    {
        GamingModeStatusSnapshot status;
        Action? sideEffects = null;
        bool changed = false;
        lock (_gate)
        {
            if (!_isManualOverride && !_isGamingActive)
                return BuildStatusLocked();

            _isManualOverride = false;
            if (_isGamingActive)
            {
                sideEffects = ExitGamingLocked(GamingClassificationReason.None);
                changed = true;
            }
            status = BuildStatusLocked();
        }
        sideEffects?.Invoke();
        if (changed) StateChanged?.Invoke(status);
        return status;
    }

    /// <summary>
    /// Evaluates a foreground window metadata snapshot against current detection rules & exit grace period.
    /// Safe to invoke with synthetic GamingForegroundSnapshot fixtures in headless tests.
    /// </summary>
    public GamingModeStatusSnapshot EvaluateForeground(GamingForegroundSnapshot fg, DateTime? utcNow = null)
    {
        DateTime now = utcNow ?? DateTime.UtcNow;
        GamingModeStatusSnapshot status;
        Action? sideEffects = null;
        bool changed = false;

        lock (_gate)
        {
            if (!_config.Enabled)
            {
                if (_isGamingActive)
                {
                    sideEffects = ExitGamingLocked(GamingClassificationReason.Disabled);
                    changed = true;
                }
                status = BuildStatusLocked();
            }
            else if (_isManualOverride)
            {
                status = BuildStatusLocked();
            }
            else
            {
                var (detected, reason) = GamingModeClassifier.Classify(fg, _config);
                if (detected)
                {
                    _lastDetectedUtc = now;
                    string proc = GamingModeClassifier.NormalizeProcessName(fg.ProcessName);
                    if (!_isGamingActive)
                    {
                        sideEffects = EnterGamingLocked(reason, string.IsNullOrEmpty(proc) ? "Fullscreen" : proc, now);
                        changed = true;
                    }
                    else if (!string.Equals(_activeGameProcess, proc, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(proc))
                    {
                        _activeGameProcess = proc;
                        _lastReason = reason;
                        changed = true;
                    }
                }
                else if (_isGamingActive)
                {
                    bool graceElapsed = !_lastDetectedUtc.HasValue ||
                                        (now - _lastDetectedUtc.Value).TotalMilliseconds >= _config.ExitGraceMs;
                    if (graceElapsed)
                    {
                        sideEffects = ExitGamingLocked(reason);
                        changed = true;
                    }
                    else
                    {
                        _lastReason = GamingClassificationReason.GracePeriodHold;
                    }
                }
                else
                {
                    _lastReason = reason;
                }

                status = BuildStatusLocked();
            }
        }

        sideEffects?.Invoke();
        if (changed) StateChanged?.Invoke(status);
        return status;
    }

    private Action EnterGamingLocked(GamingClassificationReason reason, string activeProcess, DateTime nowUtc)
    {
        _preGamingSnapshot ??= new PreGamingStateSnapshot(
            PreviousPerformanceMode: _performance?.CurrentPolicy.Mode ?? PerformanceMode.Balanced,
            PreviousNotificationFilterActive: _notifications?.FocusFilterActive ?? false,
            CapturedUtc: nowUtc);

        _isGamingActive = true;
        _lastReason = reason;
        _activeGameProcess = activeProcess;
        _lastDetectedUtc = nowUtc;

        bool switchEco = _config.SwitchToEcoPerformance;
        bool quietNotif = _config.QuietNotifications;

        return () =>
        {
            if (_performance is not null)
            {
                if (switchEco)
                    _performance.SetMode(PerformanceMode.Eco);
                _performance.SetGamingSuppression(true);
            }

            if (_notifications is not null && quietNotif)
                _notifications.FocusFilterActive = true;
        };
    }

    private Action ExitGamingLocked(GamingClassificationReason reason)
    {
        var snap = _preGamingSnapshot;
        _preGamingSnapshot = null;
        _isGamingActive = false;
        _isManualOverride = false;
        _activeGameProcess = null;
        _lastDetectedUtc = null;
        _lastReason = reason;

        return () =>
        {
            if (_performance is not null)
            {
                _performance.SetGamingSuppression(false);
                if (snap is not null)
                    _performance.SetMode(snap.PreviousPerformanceMode);
            }

            if (_notifications is not null && snap is not null)
                _notifications.FocusFilterActive = snap.PreviousNotificationFilterActive;
        };
    }

    private GamingModeStatusSnapshot BuildStatusLocked() => new(
        IsEnabled: _config.Enabled,
        IsGamingActive: _isGamingActive,
        IsManualOverride: _isManualOverride,
        Reason: _lastReason,
        ActiveGameProcess: _activeGameProcess,
        PointerHooksSuspended: _isGamingActive && _config.SuspendPointerHooks,
        VisualizerPaused: _isGamingActive && _config.PauseAudioVisualizer,
        WallpaperPaused: _isGamingActive && _config.PauseDynamicWallpaper,
        AmbientLightingPaused: _isGamingActive && _config.PauseAmbientLighting,
        DynamicCoreHidden: _isGamingActive && _config.HideDynamicCore,
        NotificationsQuieted: _isGamingActive && _config.QuietNotifications);

    private void Load()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<GamingModeConfig>(_storePath, JsonOpts);
            if (res.Value is not null)
            {
                _config = res.Value;
                _config.GameAllowlist ??= [];
                _config.ExcludedFullscreenProcesses ??= [];
                _config.ExitGraceMs = Math.Clamp(_config.ExitGraceMs, 0, 15000);
            }
        }
    }

    private void SaveLocked()
    {
        try
        {
            AtomicJsonStore.SaveAtomic(_storePath, _config, JsonOpts);
        }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
        }
    }

    public void Start() => SetEnabled(true);
    public void Stop() => SetEnabled(false);
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = _config.Enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose()
    {
        GamingModeStatusSnapshot? exitStatus = null;
        Action? sideEffects = null;
        lock (_gate)
        {
            if (_isGamingActive)
            {
                sideEffects = ExitGamingLocked(GamingClassificationReason.Disabled);
                exitStatus = BuildStatusLocked();
            }
            _state = ServiceLifecycleState.Disposed;
        }
        sideEffects?.Invoke();
        if (exitStatus is not null)
            StateChanged?.Invoke(exitStatus);
    }
}
