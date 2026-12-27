using System.Runtime.InteropServices;
using System.Windows.Threading;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Shelf;

public sealed record EdgeDwellDecision(
    bool ShouldOpen,
    bool ShouldCancelAutoHide,
    MonitorInfoModel? TargetMonitor,
    string Edge,
    bool IsAtTargetEdge,
    bool IsSharedSeam);

/// <summary>
/// Event-driven screen-edge drag detector for IK4RUS Shelf auto-open (V0.3.5).
/// Architecture & guarantees:
/// - ZERO continuous high-frequency mouse polling at rest!
/// - Installs lightweight Win32 SetWinEventHook strictly for EVENT_SYSTEM_DRAGDROPSTART (0x000E)
///   and EVENT_SYSTEM_DRAGDROPEND (0x000F). Only while an OS drag-drop is actively in flight does a
///   low-cost 50ms dwell check measure the ~300ms edge hold.
/// - Supports Left & Right edges, per-monitor edge preferences, and multi-monitor seam guard.
/// - Prevents false triggers during normal text selection, scrolling, or window dragging.
/// - Optional suppression during fullscreen games/applications.
/// - When drag is cancelled without dropping into Shelf, requests Shelf auto-hide cleanly.
/// </summary>
public sealed class ShelfEdgeDragMonitor : IDisposable
{
    public const int DefaultDwellMs = 300;
    public const int OuterEdgeThresholdPx = 10;
    public const int SharedSeamThresholdPx = 4;

    private const uint EVENT_SYSTEM_DRAGDROPSTART = 0x000E;
    private const uint EVENT_SYSTEM_DRAGDROPEND = 0x000F;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild,
        uint dwEventThread, uint dwmsEventTime);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc,
        uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    private readonly MonitorService _monitorService;
    private readonly ForegroundFocusGuard _focusGuard;
    private readonly DispatcherTimer _dwellTimer;

    private WinEventDelegate? _winEventDelegate;
    private IntPtr _hookHandle = IntPtr.Zero;

    private bool _enabled;
    private bool _disableInFullscreen = true;
    private string _defaultEdge = "Right";
    private int _dwellMs = DefaultDwellMs;
    private IReadOnlyDictionary<string, string>? _edgeByMonitor;

    private bool _dragActive;
    private bool _autoOpenedDuringCurrentDrag;
    private bool _dropReceivedDuringCurrentDrag;
    private long _edgeEnterTickMs;
    private string? _edgeEnterMonitorDevice;
    private bool _disposed;

    public bool IsHookInstalled => _hookHandle != IntPtr.Zero;
    public bool IsDragActive => _dragActive;

    public event Action<MonitorInfoModel, string>? AutoOpenTriggered;
    public event Action? AutoCancelHideRequested;

    public ShelfEdgeDragMonitor(MonitorService monitorService, ForegroundFocusGuard focusGuard, Dispatcher dispatcher)
    {
        _monitorService = monitorService;
        _focusGuard = focusGuard;
        _dwellTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(50)
        };
        _dwellTimer.Tick += OnDragDwellTick;
    }

    public int ConfiguredDwellMs => _dwellMs;

    public void Configure(
        bool enabled,
        string defaultEdge,
        IReadOnlyDictionary<string, string>? edgeByMonitor,
        bool disableInFullscreen,
        int dwellMs = DefaultDwellMs)
    {
        if (_disposed) return;
        _enabled = enabled;
        _defaultEdge = string.Equals(defaultEdge, "Left", StringComparison.OrdinalIgnoreCase) ? "Left" : "Right";
        _edgeByMonitor = edgeByMonitor;
        _disableInFullscreen = disableInFullscreen;
        _dwellMs = Math.Clamp(dwellMs, 120, 800);

        if (_enabled && _hookHandle == IntPtr.Zero)
        {
            _winEventDelegate = OnWinEvent;
            _hookHandle = SetWinEventHook(
                EVENT_SYSTEM_DRAGDROPSTART,
                EVENT_SYSTEM_DRAGDROPEND,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        }
        else if (!_enabled && _hookHandle != IntPtr.Zero)
        {
            UnhookWinEvent(_hookHandle);
            _hookHandle = IntPtr.Zero;
            _winEventDelegate = null;
            StopDragTracking();
        }
    }

    public void NotifyItemDroppedOnShelf()
    {
        _dropReceivedDuringCurrentDrag = true;
    }

    private void OnWinEvent(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild,
        uint dwEventThread, uint dwmsEventTime)
    {
        if (!_enabled || _disposed) return;

        if (eventType == EVENT_SYSTEM_DRAGDROPSTART)
        {
            _dragActive = true;
            _autoOpenedDuringCurrentDrag = false;
            _dropReceivedDuringCurrentDrag = false;
            _edgeEnterTickMs = 0;
            _edgeEnterMonitorDevice = null;
            if (!_dwellTimer.IsEnabled) _dwellTimer.Start();
        }
        else if (eventType == EVENT_SYSTEM_DRAGDROPEND)
        {
            bool shouldHide = _autoOpenedDuringCurrentDrag && !_dropReceivedDuringCurrentDrag;
            StopDragTracking();
            if (shouldHide)
            {
                AutoCancelHideRequested?.Invoke();
            }
        }
    }

    private void StopDragTracking()
    {
        _dragActive = false;
        _edgeEnterTickMs = 0;
        _edgeEnterMonitorDevice = null;
        _autoOpenedDuringCurrentDrag = false;
        _dropReceivedDuringCurrentDrag = false;
        _dwellTimer.Stop();
    }

    private void OnDragDwellTick(object? sender, EventArgs e)
    {
        if (!_enabled || !_dragActive)
        {
            _dwellTimer.Stop();
            return;
        }

        if (!NativeMethods.GetCursorPos(out var pt))
            return;

        var monitors = _monitorService.GetMonitors();
        var cursorMon = _monitorService.GetCursorMonitor();
        bool fsActive = _disableInFullscreen && _focusGuard.IsFullscreenActiveOnMonitor(cursorMon);
        long now = Environment.TickCount64;

        var decision = EvaluateEdgeDwell(
            pt.X, pt.Y,
            monitors,
            _defaultEdge,
            _edgeByMonitor,
            dragActive: true,
            fullscreenActive: fsActive,
            disableInFullscreen: _disableInFullscreen,
            nowMs: now,
            ref _edgeEnterTickMs,
            ref _edgeEnterMonitorDevice,
            alreadyOpened: _autoOpenedDuringCurrentDrag,
            dwellMs: _dwellMs);

        if (decision.ShouldOpen && decision.TargetMonitor is not null)
        {
            _autoOpenedDuringCurrentDrag = true;
            AutoOpenTriggered?.Invoke(decision.TargetMonitor, decision.Edge);
        }
    }

    /// <summary>
    /// Pure, deterministic edge-dwell evaluator (unit-testable across single/multi-monitor geometries,
    /// shared seams, per-monitor left/right edges, 300ms dwell timing, and fullscreen suppression).
    /// </summary>
    public static EdgeDwellDecision EvaluateEdgeDwell(
        int cursorX,
        int cursorY,
        IReadOnlyList<MonitorInfoModel> monitors,
        string defaultEdge,
        IReadOnlyDictionary<string, string>? edgeByMonitor,
        bool dragActive,
        bool fullscreenActive,
        bool disableInFullscreen,
        long nowMs,
        ref long edgeEnterTickMs,
        ref string? edgeEnterMonitorDevice,
        bool alreadyOpened,
        int dwellMs = DefaultDwellMs)
    {
        if (!dragActive || monitors.Count == 0 || (disableInFullscreen && fullscreenActive))
        {
            edgeEnterTickMs = 0;
            edgeEnterMonitorDevice = null;
            return new EdgeDwellDecision(false, false, null, defaultEdge, false, false);
        }

        MonitorInfoModel? current = null;
        foreach (var m in monitors)
        {
            if (cursorX >= m.PixelLeft && cursorX < m.PixelLeft + m.PixelWidth &&
                cursorY >= m.PixelTop && cursorY < m.PixelTop + m.PixelHeight)
            {
                current = m;
                break;
            }
        }

        if (current is null)
        {
            edgeEnterTickMs = 0;
            edgeEnterMonitorDevice = null;
            return new EdgeDwellDecision(false, false, null, defaultEdge, false, false);
        }

        string edge = defaultEdge;
        if (edgeByMonitor is not null && edgeByMonitor.TryGetValue(current.DeviceName, out var perMon) && !string.IsNullOrWhiteSpace(perMon))
        {
            edge = perMon;
        }
        bool isLeft = string.Equals(edge, "Left", StringComparison.OrdinalIgnoreCase);
        edge = isLeft ? "Left" : "Right";

        bool isSharedSeam = HasAdjacentMonitorOnEdge(current, monitors, isLeft);
        int threshold = isSharedSeam ? SharedSeamThresholdPx : OuterEdgeThresholdPx;
        int requiredDwell = isSharedSeam ? Math.Max(dwellMs + 60, 360) : dwellMs;

        int distToEdge = isLeft
            ? cursorX - current.PixelLeft
            : (current.PixelLeft + current.PixelWidth - 1) - cursorX;

        bool atTargetEdge = distToEdge >= 0 && distToEdge <= threshold;
        if (!atTargetEdge)
        {
            edgeEnterTickMs = 0;
            edgeEnterMonitorDevice = null;
            return new EdgeDwellDecision(false, false, current, edge, false, isSharedSeam);
        }

        if (edgeEnterTickMs == 0 || !string.Equals(edgeEnterMonitorDevice, current.DeviceName, StringComparison.OrdinalIgnoreCase))
        {
            edgeEnterTickMs = nowMs;
            edgeEnterMonitorDevice = current.DeviceName;
            return new EdgeDwellDecision(false, false, current, edge, true, isSharedSeam);
        }

        bool elapsed = (nowMs - edgeEnterTickMs) >= requiredDwell;
        return new EdgeDwellDecision(
            ShouldOpen: elapsed && !alreadyOpened,
            ShouldCancelAutoHide: false,
            TargetMonitor: current,
            Edge: edge,
            IsAtTargetEdge: true,
            IsSharedSeam: isSharedSeam);
    }

    public static bool HasAdjacentMonitorOnEdge(MonitorInfoModel current, IReadOnlyList<MonitorInfoModel> monitors, bool checkLeftEdge)
    {
        int edgeX = checkLeftEdge ? current.PixelLeft : current.PixelLeft + current.PixelWidth;
        int curTop = current.PixelTop;
        int curBottom = current.PixelTop + current.PixelHeight;

        foreach (var other in monitors)
        {
            if (string.Equals(other.DeviceName, current.DeviceName, StringComparison.OrdinalIgnoreCase))
                continue;

            bool verticalOverlap = other.PixelTop < curBottom && (other.PixelTop + other.PixelHeight) > curTop;
            if (!verticalOverlap) continue;

            int otherFacingX = checkLeftEdge ? (other.PixelLeft + other.PixelWidth) : other.PixelLeft;
            if (Math.Abs(otherFacingX - edgeX) <= 4)
                return true;
        }
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopDragTracking();
        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWinEvent(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
        _winEventDelegate = null;
    }
}
