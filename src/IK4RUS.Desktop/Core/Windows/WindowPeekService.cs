using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Windows;

public enum WindowPeekStatus
{
    Off,
    Idle,
    PendingHover,
    ActiveLiveDwm,
    ProtectedBlocked,
    Unavailable,
    SuppressedGaming,
    SuppressedFullscreen,
    SuppressedScreenOff
}

public enum WindowPeekTriggerKind
{
    None,
    ExplicitHover,
    KeyboardShortcut,
    CommandSpace
}

public sealed class WindowPeekConfig
{
    public bool Enabled { get; set; } = false; // Strict opt-in OFF default
    public int HoverDelayMs { get; set; } = 260; // 80..1200 ms
    public double PreviewWidthDip { get; set; } = 360.0; // 220..640 DIP
    public double PreviewHeightDip { get; set; } = 224.0; // 140..420 DIP
    public bool ShowWindowMetadata { get; set; } = true;
    public bool SourceClientAreaOnly { get; set; } = false;
    public bool PauseOnGaming { get; set; } = true;
    public bool PauseOnFullscreen { get; set; } = true;
    public bool EnableHoverFromDock { get; set; } = true;
    public bool EnableKeyboardShortcut { get; set; } = true;
    public string ShortcutModifiers { get; set; } = "Alt+Shift";
    public string ShortcutKey { get; set; } = "K";

    public WindowPeekConfig Clone() => new()
    {
        Enabled = Enabled,
        HoverDelayMs = HoverDelayMs,
        PreviewWidthDip = PreviewWidthDip,
        PreviewHeightDip = PreviewHeightDip,
        ShowWindowMetadata = ShowWindowMetadata,
        SourceClientAreaOnly = SourceClientAreaOnly,
        PauseOnGaming = PauseOnGaming,
        PauseOnFullscreen = PauseOnFullscreen,
        EnableHoverFromDock = EnableHoverFromDock,
        EnableKeyboardShortcut = EnableKeyboardShortcut,
        ShortcutModifiers = ShortcutModifiers,
        ShortcutKey = ShortcutKey
    };

    public WindowPeekConfig Normalize()
    {
        var c = Clone();
        c.HoverDelayMs = Math.Clamp(c.HoverDelayMs <= 0 ? 260 : c.HoverDelayMs, 80, 1200);
        c.PreviewWidthDip = Math.Clamp(c.PreviewWidthDip <= 0 ? 360.0 : c.PreviewWidthDip, 220.0, 640.0);
        c.PreviewHeightDip = Math.Clamp(c.PreviewHeightDip <= 0 ? 224.0 : c.PreviewHeightDip, 140.0, 420.0);
        if (string.IsNullOrWhiteSpace(c.ShortcutModifiers)) c.ShortcutModifiers = "Alt+Shift";
        if (string.IsNullOrWhiteSpace(c.ShortcutKey)) c.ShortcutKey = "K";
        return c;
    }
}

public readonly record struct PeekPlacementDip(
    double LeftDip,
    double TopDip,
    double WidthDip,
    double HeightDip,
    string MonitorDevice);

public sealed record WindowPeekSnapshot(
    WindowPeekStatus Status,
    WindowPeekTriggerKind TriggerKind,
    TrackedWindowInfo? TargetWindow,
    PeekPlacementDip? Placement,
    bool IsOverlayVisible,
    bool IsDwmLivePermitted,
    int CycleIndex,
    int CycleCount,
    string Reason);

/// <summary>
/// V3.0 Window Peek service (Feature #7):
/// - Focusless, non-activating live DWM thumbnail preview triggered by explicit hover or keyboard shortcut.
/// - Reuses shared WindowTrackerService (zero duplicate HWND hooks/enumeration).
/// - Strict DRM/protected-content boundary: NEVER permits live DWM thumbnail registration or fallback capture
///   for protected or unverifiable windows (`TrackedWindowInfo.IsProtectedContent == true`).
/// - Automatic cleanup on target close, monitor disconnect, Gaming Mode, Fullscreen, Screen-Off, Disable, or Dispose.
/// - Strict opt-in OFF default (`Enabled = false`).
/// </summary>
public sealed class WindowPeekService : IIk4rusService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly WindowTrackerService _windowTracker;
    private readonly Func<IReadOnlyList<MonitorInfoModel>> _monitorProvider;
    private readonly PerformanceService? _performance;
    private readonly Func<IntPtr, bool>? _extraProtectedCheck;

    private WindowPeekConfig _config = new();
    private WindowPeekStatus _status = WindowPeekStatus.Off;
    private WindowPeekTriggerKind _triggerKind = WindowPeekTriggerKind.None;
    private TrackedWindowInfo? _activeWindow;
    private PeekPlacementDip? _activePlacement;
    private int _cycleIndex = -1;
    private int _cycleCount;
    private string _lastReason = "Off";

    // Pending hover dwell state
    private IntPtr _pendingHoverHwnd = IntPtr.Zero;
    private int _pendingAnchorX;
    private int _pendingAnchorY;
    private long _pendingHoverStartMs;

    private IDisposable? _trackerSub;
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;
    private bool _disposed;

    public string ServiceId => "WindowPeekService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => (PeekChanged?.GetInvocationList().Length ?? 0) + (ConfigChanged?.GetInvocationList().Length ?? 0);
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled { get { lock (_gate) return _config.Enabled; } }
    public bool IsOverlayVisible { get { lock (_gate) return IsVisibleStatus(_status); } }
    public WindowPeekStatus CurrentStatus { get { lock (_gate) return _status; } }

    public event Action<WindowPeekSnapshot>? PeekChanged;
    public event Action? ConfigChanged;

    public WindowPeekService(
        string dataDirectory,
        WindowTrackerService windowTracker,
        Func<IReadOnlyList<MonitorInfoModel>> monitorProvider,
        PerformanceService? performance = null,
        Func<IntPtr, bool>? extraProtectedCheck = null,
        bool enabled = false)
    {
        _storePath = Path.Combine(dataDirectory, "window_peek.json");
        _windowTracker = windowTracker;
        _monitorProvider = monitorProvider;
        _performance = performance;
        _extraProtectedCheck = extraProtectedCheck;

        Load();
        if (enabled && !_config.Enabled)
            _config.Enabled = true;

        _windowTracker.WindowClosed += OnTrackedWindowClosed;
        if (_performance is not null)
            _performance.PolicyChanged += OnPerformancePolicyChanged;

        if (_config.Enabled)
        {
            _status = ResolveIdleOrSuppressedLocked(out _lastReason);
            _state = ServiceLifecycleState.Running;
        }
        else
        {
            _status = WindowPeekStatus.Off;
            _state = ServiceLifecycleState.Stopped;
        }
    }

    public WindowPeekConfig GetConfig()
    {
        lock (_gate) return _config.Clone();
    }

    public WindowPeekSnapshot GetSnapshot()
    {
        lock (_gate) return BuildSnapshotLocked();
    }

    public void UpdateConfig(WindowPeekConfig updated)
    {
        if (updated is null) return;
        WindowPeekSnapshot? snapToEmit = null;
        IDisposable? subToDispose = null;

        lock (_gate)
        {
            var clean = updated.Normalize();
            bool wasEnabled = _config.Enabled;
            _config = clean;

            if (!_config.Enabled)
            {
                subToDispose = ClearActiveLocked(WindowPeekStatus.Off, "DisabledByUser");
                _state = ServiceLifecycleState.Stopped;
                snapToEmit = BuildSnapshotLocked();
            }
            else
            {
                _state = ServiceLifecycleState.Running;
                var policyStatus = ResolveIdleOrSuppressedLocked(out string policyReason);
                if (policyStatus != WindowPeekStatus.Idle)
                {
                    subToDispose = ClearActiveLocked(policyStatus, policyReason);
                    snapToEmit = BuildSnapshotLocked();
                }
                else if (!wasEnabled || _status == WindowPeekStatus.Off)
                {
                    _status = WindowPeekStatus.Idle;
                    _lastReason = "Ready";
                    snapToEmit = BuildSnapshotLocked();
                }
            }

            SaveLocked();
        }

        subToDispose?.Dispose();
        ConfigChanged?.Invoke();
        if (snapToEmit is not null) PeekChanged?.Invoke(snapToEmit);
    }

    public void SetEnabled(bool enabled)
    {
        var cfg = GetConfig();
        if (cfg.Enabled == enabled) return;
        cfg.Enabled = enabled;
        UpdateConfig(cfg);
    }

    /// <summary>
    /// Begins an explicit hover dwell request (e.g. hovering a Dock app window or Switcher item).
    /// Does NOT open peek immediately until TickHover confirms the configured HoverDelayMs has elapsed.
    /// </summary>
    public WindowPeekSnapshot RequestHoverPeek(IntPtr targetHwnd, int anchorScreenX, int anchorScreenY, long nowMs)
    {
        WindowPeekSnapshot snap;
        lock (_gate)
        {
            if (!_config.Enabled || targetHwnd == IntPtr.Zero)
                return BuildSnapshotLocked();

            var policyStatus = ResolveIdleOrSuppressedLocked(out string policyReason);
            if (policyStatus != WindowPeekStatus.Idle)
            {
                _status = policyStatus;
                _lastReason = policyReason;
                return BuildSnapshotLocked();
            }

            // If already showing this exact window, keep showing & update placement cleanly
            if (IsVisibleStatus(_status) && _activeWindow is not null && _activeWindow.Hwnd == targetHwnd)
            {
                _activePlacement = ComputePlacementLocked(anchorScreenX, anchorScreenY);
                snap = BuildSnapshotLocked();
            }
            else
            {
                _pendingHoverHwnd = targetHwnd;
                _pendingAnchorX = anchorScreenX;
                _pendingAnchorY = anchorScreenY;
                _pendingHoverStartMs = nowMs;
                if (!IsVisibleStatus(_status))
                {
                    _status = WindowPeekStatus.PendingHover;
                    _triggerKind = WindowPeekTriggerKind.ExplicitHover;
                    _lastReason = "HoverDwellPending";
                }
                snap = BuildSnapshotLocked();
            }
        }

        PeekChanged?.Invoke(snap);
        return snap;
    }

    /// <summary>
    /// Evaluates a pending explicit hover dwell. Activates live peek ONLY once HoverDelayMs has elapsed
    /// and the target window is still alive and non-suppressed.
    /// </summary>
    public WindowPeekSnapshot TickHover(long nowMs)
    {
        IntPtr target;
        int ax, ay;
        lock (_gate)
        {
            if (!_config.Enabled || _pendingHoverHwnd == IntPtr.Zero)
                return BuildSnapshotLocked();

            if (nowMs - _pendingHoverStartMs < _config.HoverDelayMs)
                return BuildSnapshotLocked();

            target = _pendingHoverHwnd;
            ax = _pendingAnchorX;
            ay = _pendingAnchorY;
            _pendingHoverHwnd = IntPtr.Zero;
        }

        return ShowExplicitPeek(target, ax, ay, WindowPeekTriggerKind.ExplicitHover);
    }

    public void CancelPendingHover()
    {
        WindowPeekSnapshot? snap = null;
        lock (_gate)
        {
            _pendingHoverHwnd = IntPtr.Zero;
            if (_status == WindowPeekStatus.PendingHover)
            {
                _status = ResolveIdleOrSuppressedLocked(out _lastReason);
                _triggerKind = WindowPeekTriggerKind.None;
                snap = BuildSnapshotLocked();
            }
        }
        if (snap is not null) PeekChanged?.Invoke(snap);
    }

    /// <summary>
    /// Shows a focusless preview for an explicit target window (shortcut, Command Space, or completed hover dwell).
    /// Respects DRM/protected-content policy strictly and never steals focus.
    /// </summary>
    public WindowPeekSnapshot ShowExplicitPeek(
        IntPtr targetHwnd,
        int anchorScreenX,
        int anchorScreenY,
        WindowPeekTriggerKind triggerKind = WindowPeekTriggerKind.KeyboardShortcut)
    {
        if (targetHwnd == IntPtr.Zero)
            return HidePeek("EmptyTarget");

        IReadOnlyList<TrackedWindowInfo> windows;
        IDisposable? suppressedSub = null;
        WindowPeekSnapshot? suppressedSnap = null;
        lock (_gate)
        {
            if (!_config.Enabled)
                return BuildSnapshotLocked();

            var policyStatus = ResolveIdleOrSuppressedLocked(out string policyReason);
            if (policyStatus != WindowPeekStatus.Idle)
            {
                suppressedSub = ClearActiveLocked(policyStatus, policyReason);
                suppressedSnap = BuildSnapshotLocked();
            }
        }
        if (suppressedSnap is not null)
        {
            suppressedSub?.Dispose();
            PeekChanged?.Invoke(suppressedSnap);
            return suppressedSnap;
        }

        windows = _windowTracker.GetCachedSnapshot();
        if (windows.Count == 0)
            windows = _windowTracker.RefreshSnapshot();

        var target = windows.FirstOrDefault(w => w.Hwnd == targetHwnd);
        if (target is null || !_windowTracker.IsWindowAlive(target.Hwnd))
            return HidePeek("TargetNotFoundOrClosed");

        return ActivatePeekForWindow(target, anchorScreenX, anchorScreenY, triggerKind, windows);
    }

    /// <summary>
    /// Cycles through shared tracked windows via keyboard shortcut without stealing foreground focus.
    /// </summary>
    public WindowPeekSnapshot CyclePeek(
        int step = 1,
        int? anchorScreenX = null,
        int? anchorScreenY = null,
        WindowPeekTriggerKind triggerKind = WindowPeekTriggerKind.KeyboardShortcut)
    {
        IDisposable? suppressedSub = null;
        WindowPeekSnapshot? suppressedSnap = null;
        lock (_gate)
        {
            if (!_config.Enabled)
                return BuildSnapshotLocked();

            var policyStatus = ResolveIdleOrSuppressedLocked(out string policyReason);
            if (policyStatus != WindowPeekStatus.Idle)
            {
                suppressedSub = ClearActiveLocked(policyStatus, policyReason);
                suppressedSnap = BuildSnapshotLocked();
            }
        }
        if (suppressedSnap is not null)
        {
            suppressedSub?.Dispose();
            PeekChanged?.Invoke(suppressedSnap);
            return suppressedSnap;
        }

        var windows = _windowTracker.RefreshSnapshot();
        if (windows.Count == 0)
            return HidePeek("NoWindowsAvailable");

        int nextIdx;
        lock (_gate)
        {
            int curIdx = _activeWindow is not null
                ? windows.ToList().FindIndex(w => w.Hwnd == _activeWindow.Hwnd)
                : -1;
            if (curIdx < 0)
                nextIdx = step >= 0 ? 0 : windows.Count - 1;
            else
                nextIdx = (curIdx + step % windows.Count + windows.Count) % windows.Count;
        }

        var target = windows[nextIdx];
        var monitors = _monitorProvider();
        var targetMon = monitors.FirstOrDefault(m =>
            m.DeviceName.Equals(target.MonitorDeviceName, StringComparison.OrdinalIgnoreCase))
            ?? monitors.FirstOrDefault(m => m.IsPrimary)
            ?? monitors.FirstOrDefault();

        int ax = anchorScreenX ?? (targetMon is not null ? targetMon.WorkLeft + targetMon.WorkWidth / 2 : 960);
        int ay = anchorScreenY ?? (targetMon is not null ? targetMon.WorkTop + targetMon.WorkHeight - 160 : 880);

        return ActivatePeekForWindow(target, ax, ay, triggerKind, windows, nextIdx);
    }

    public WindowPeekSnapshot HidePeek(string reason = "HiddenByUser")
    {
        WindowPeekSnapshot snap;
        IDisposable? subToDispose;
        lock (_gate)
        {
            var nextStatus = _config.Enabled
                ? ResolveIdleOrSuppressedLocked(out _)
                : WindowPeekStatus.Off;
            subToDispose = ClearActiveLocked(nextStatus, reason);
            snap = BuildSnapshotLocked();
        }
        subToDispose?.Dispose();
        PeekChanged?.Invoke(snap);
        return snap;
    }

    /// <summary>
    /// Cleans up or re-clamps active peek when monitor topology changes (disconnect/DPI change).
    /// </summary>
    public WindowPeekSnapshot HandleMonitorTopologyChanged(IReadOnlyList<MonitorInfoModel> currentMonitors)
    {
        WindowPeekSnapshot? snap = null;
        IDisposable? subToDispose = null;
        lock (_gate)
        {
            if (!IsVisibleStatus(_status) || _activeWindow is null)
                return BuildSnapshotLocked();

            if (!_windowTracker.IsWindowAlive(_activeWindow.Hwnd))
            {
                subToDispose = ClearActiveLocked(ResolveIdleOrSuppressedLocked(out _), "TargetClosedOnDisconnect");
                snap = BuildSnapshotLocked();
            }
            else
            {
                bool monStillExists = _activePlacement is not null &&
                    currentMonitors.Any(m => m.DeviceName.Equals(_activePlacement.Value.MonitorDevice, StringComparison.OrdinalIgnoreCase));

                if (!monStillExists)
                {
                    subToDispose = ClearActiveLocked(ResolveIdleOrSuppressedLocked(out _), "MonitorDisconnected");
                    snap = BuildSnapshotLocked();
                }
            }
        }
        subToDispose?.Dispose();
        if (snap is not null) PeekChanged?.Invoke(snap);
        return snap ?? GetSnapshot();
    }

    /// <summary>
    /// Pure DPI-safe, multi-monitor work-area clamped placement calculation.
    /// Keeps the preview card completely inside the monitor work area across portrait, negative-origin,
    /// and mixed-DPI displays.
    /// </summary>
    public static PeekPlacementDip ComputePeekPlacementDip(
        int anchorScreenX,
        int anchorScreenY,
        double previewWidthDip,
        double previewHeightDip,
        IReadOnlyList<MonitorInfoModel> monitors)
    {
        double w = Math.Clamp(previewWidthDip, 220.0, 640.0);
        double h = Math.Clamp(previewHeightDip, 140.0, 420.0);
        if (monitors.Count == 0)
            return new PeekPlacementDip(32, 32, w, h, @"\\.\DISPLAY1");

        var mon = monitors.FirstOrDefault(m =>
            anchorScreenX >= m.PixelLeft && anchorScreenX < m.PixelLeft + m.PixelWidth &&
            anchorScreenY >= m.PixelTop && anchorScreenY < m.PixelTop + m.PixelHeight)
            ?? monitors.FirstOrDefault(m => m.IsPrimary)
            ?? monitors[0];

        double scaleX = mon.ScaleX > 0 ? mon.ScaleX : 1.0;
        double scaleY = mon.ScaleY > 0 ? mon.ScaleY : 1.0;

        double anchorDipX = mon.WorkDipLeft + (anchorScreenX - mon.WorkLeft) / scaleX;
        double anchorDipY = mon.WorkDipTop + (anchorScreenY - mon.WorkTop) / scaleY;

        double margin = 12.0;
        double clampedW = Math.Min(w, Math.Max(200.0, mon.WorkDipWidth - margin * 2));
        double clampedH = Math.Min(h, Math.Max(140.0, mon.WorkDipHeight - margin * 2));

        // Prefer above anchor (e.g. Dock hover at bottom); flip below if near top edge
        double desiredLeft = anchorDipX - clampedW / 2.0;
        double desiredTop = anchorDipY - clampedH - 18.0;
        if (desiredTop < mon.WorkDipTop + margin)
            desiredTop = anchorDipY + 22.0;

        double maxLeft = mon.WorkDipLeft + Math.Max(margin, mon.WorkDipWidth - clampedW - margin);
        double maxTop = mon.WorkDipTop + Math.Max(margin, mon.WorkDipHeight - clampedH - margin);

        double finalLeft = Math.Clamp(desiredLeft, mon.WorkDipLeft + margin, maxLeft);
        double finalTop = Math.Clamp(desiredTop, mon.WorkDipTop + margin, maxTop);

        return new PeekPlacementDip(
            Math.Round(finalLeft, 1),
            Math.Round(finalTop, 1),
            Math.Round(clampedW, 1),
            Math.Round(clampedH, 1),
            mon.DeviceName);
    }

    private WindowPeekSnapshot ActivatePeekForWindow(
        TrackedWindowInfo target,
        int anchorScreenX,
        int anchorScreenY,
        WindowPeekTriggerKind triggerKind,
        IReadOnlyList<TrackedWindowInfo> allWindows,
        int? explicitIndex = null)
    {
        bool isProtected = target.IsProtectedContent;
        if (!isProtected && _extraProtectedCheck is not null)
        {
            try { isProtected = _extraProtectedCheck(target.Hwnd); }
            catch { isProtected = true; } // Fail closed!
        }

        WindowPeekSnapshot snap;
        lock (_gate)
        {
            if (!_config.Enabled)
                return BuildSnapshotLocked();

            _pendingHoverHwnd = IntPtr.Zero;
            _activeWindow = target;
            _triggerKind = triggerKind;
            _activePlacement = ComputePlacementLocked(anchorScreenX, anchorScreenY);
            _cycleCount = allWindows.Count;
            _cycleIndex = explicitIndex ?? allWindows.ToList().FindIndex(w => w.Hwnd == target.Hwnd);

            _trackerSub ??= _windowTracker.Subscribe(OnWindowsSnapshotUpdated);

            if (isProtected)
            {
                _status = WindowPeekStatus.ProtectedBlocked;
                _lastReason = "ProtectedContentBlocked";
            }
            else if (!_windowTracker.SupportsRealDwmThumbnails)
            {
                _status = WindowPeekStatus.Unavailable;
                _lastReason = "DwmThumbnailsUnavailable";
            }
            else
            {
                _status = WindowPeekStatus.ActiveLiveDwm;
                _lastReason = target.WindowState == TrackedWindowState.Minimized
                    ? "ActiveLiveDwmMinimized"
                    : "ActiveLiveDwm";
            }

            snap = BuildSnapshotLocked();
        }

        PeekChanged?.Invoke(snap);
        return snap;
    }

    private PeekPlacementDip ComputePlacementLocked(int anchorScreenX, int anchorScreenY) =>
        ComputePeekPlacementDip(anchorScreenX, anchorScreenY, _config.PreviewWidthDip, _config.PreviewHeightDip, _monitorProvider());

    private void OnTrackedWindowClosed(IntPtr closedHwnd)
    {
        if (_disposed || closedHwnd == IntPtr.Zero) return;
        WindowPeekSnapshot? snap = null;
        IDisposable? subToDispose = null;

        lock (_gate)
        {
            if (_pendingHoverHwnd == closedHwnd)
                _pendingHoverHwnd = IntPtr.Zero;

            if (_activeWindow is not null && _activeWindow.Hwnd == closedHwnd)
            {
                subToDispose = ClearActiveLocked(
                    _config.Enabled ? ResolveIdleOrSuppressedLocked(out _) : WindowPeekStatus.Off,
                    "TargetWindowClosed");
                snap = BuildSnapshotLocked();
            }
        }

        subToDispose?.Dispose();
        if (snap is not null) PeekChanged?.Invoke(snap);
    }

    private void OnWindowsSnapshotUpdated(IReadOnlyList<TrackedWindowInfo> windows)
    {
        if (_disposed) return;
        WindowPeekSnapshot? snap = null;
        IDisposable? subToDispose = null;

        lock (_gate)
        {
            if (!IsVisibleStatus(_status) || _activeWindow is null) return;
            var updated = windows.FirstOrDefault(w => w.Hwnd == _activeWindow.Hwnd);
            if (updated is null)
            {
                subToDispose = ClearActiveLocked(
                    _config.Enabled ? ResolveIdleOrSuppressedLocked(out _) : WindowPeekStatus.Off,
                    "TargetWindowRemoved");
                snap = BuildSnapshotLocked();
            }
            else if (updated.IsProtectedContent && _status == WindowPeekStatus.ActiveLiveDwm)
            {
                // Window became protected while being peeked -> immediately block & unbind!
                _activeWindow = updated;
                _status = WindowPeekStatus.ProtectedBlocked;
                _lastReason = "WindowBecameProtected";
                snap = BuildSnapshotLocked();
            }
        }

        subToDispose?.Dispose();
        if (snap is not null) PeekChanged?.Invoke(snap);
    }

    private void OnPerformancePolicyChanged(PerformancePolicySnapshot _)
    {
        if (_disposed) return;
        WindowPeekSnapshot? snap = null;
        IDisposable? subToDispose = null;

        lock (_gate)
        {
            if (!_config.Enabled) return;
            var policyStatus = ResolveIdleOrSuppressedLocked(out string policyReason);
            if (policyStatus != WindowPeekStatus.Idle)
            {
                subToDispose = ClearActiveLocked(policyStatus, policyReason);
                snap = BuildSnapshotLocked();
            }
            else if (_status is WindowPeekStatus.SuppressedGaming or WindowPeekStatus.SuppressedFullscreen or WindowPeekStatus.SuppressedScreenOff)
            {
                _status = WindowPeekStatus.Idle;
                _lastReason = "SuppressionCleared";
                snap = BuildSnapshotLocked();
            }
        }

        subToDispose?.Dispose();
        if (snap is not null) PeekChanged?.Invoke(snap);
    }

    private WindowPeekStatus ResolveIdleOrSuppressedLocked(out string reason)
    {
        if (!_config.Enabled)
        {
            reason = "Off";
            return WindowPeekStatus.Off;
        }

        var policy = _performance?.CurrentPolicy;
        if (policy is not null)
        {
            if (policy.IsScreenOffOrLocked)
            {
                reason = "SuppressedScreenOff";
                return WindowPeekStatus.SuppressedScreenOff;
            }
            if (_config.PauseOnGaming && policy.IsGamingSuppressionActive)
            {
                reason = "SuppressedGaming";
                return WindowPeekStatus.SuppressedGaming;
            }
            if (_config.PauseOnFullscreen && policy.IsFullscreenSuppressionActive)
            {
                reason = "SuppressedFullscreen";
                return WindowPeekStatus.SuppressedFullscreen;
            }
        }

        reason = "Ready";
        return WindowPeekStatus.Idle;
    }

    private IDisposable? ClearActiveLocked(WindowPeekStatus newStatus, string reason)
    {
        _pendingHoverHwnd = IntPtr.Zero;
        _activeWindow = null;
        _activePlacement = null;
        _triggerKind = WindowPeekTriggerKind.None;
        _cycleIndex = -1;
        _cycleCount = 0;
        _status = newStatus;
        _lastReason = reason;
        var sub = _trackerSub;
        _trackerSub = null;
        return sub;
    }

    private static bool IsVisibleStatus(WindowPeekStatus st) =>
        st is WindowPeekStatus.ActiveLiveDwm or WindowPeekStatus.ProtectedBlocked or WindowPeekStatus.Unavailable;

    private WindowPeekSnapshot BuildSnapshotLocked() => new(
        Status: _status,
        TriggerKind: _triggerKind,
        TargetWindow: _activeWindow,
        Placement: _activePlacement,
        IsOverlayVisible: IsVisibleStatus(_status),
        IsDwmLivePermitted: _status == WindowPeekStatus.ActiveLiveDwm && _activeWindow is { IsProtectedContent: false },
        CycleIndex: _cycleIndex,
        CycleCount: _cycleCount,
        Reason: _lastReason);

    private void Load()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<WindowPeekConfig>(_storePath, JsonOpts);
            if (res.Value is not null)
                _config = res.Value.Normalize();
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
    public void Stop() => HidePeek("ServiceStopped");
    public void Pause() => HidePeek("ServicePaused");
    public void Resume() { }

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _windowTracker.WindowClosed -= OnTrackedWindowClosed;
        if (_performance is not null)
            _performance.PolicyChanged -= OnPerformancePolicyChanged;
        IDisposable? sub;
        lock (_gate)
        {
            sub = ClearActiveLocked(WindowPeekStatus.Off, "Disposed");
            _state = ServiceLifecycleState.Disposed;
        }
        sub?.Dispose();
    }
}
