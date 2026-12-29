using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using IK4RUS.Desktop.Core.Corners;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Input;

public enum PointerEventKind
{
    Move,
    ButtonDown,
    ButtonUp,
    Wheel
}

public enum PointerButton
{
    None,
    Left,
    Right,
    Middle,
    XButton1,
    XButton2
}

[Flags]
public enum PointerModifierFlags
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4
}

public readonly record struct PointerInputEvent(
    PointerEventKind Kind,
    PointerButton Button,
    int ScreenX,
    int ScreenY,
    long TimestampMs,
    PointerModifierFlags Modifiers = PointerModifierFlags.None,
    bool IsInjected = false);

public readonly record struct PointerForegroundContext(
    string ProcessName,
    bool IsFullscreen,
    bool IsGamingActive,
    bool IsOwnProcessWindow);

public interface IPointerInputSource : IDisposable
{
    bool IsHookInstalled { get; }
    event Func<PointerInputEvent, bool>? PointerEventReceived;
    bool Start();
    void Stop();
}

public interface IPointerEnvironmentProvider
{
    IReadOnlyList<MonitorInfoModel> GetMonitors();
    MonitorInfoModel? GetMonitorAt(int screenX, int screenY);
    PointerForegroundContext GetForegroundContext(MonitorInfoModel? monitor);
}

/// <summary>
/// Single bounded mouse-only low-level hook source (WH_MOUSE_LL = 14).
/// Strict privacy & safety guarantees:
/// - ZERO keyboard hook (WH_KEYBOARD_LL is NEVER installed here; zero keylogging).
/// - ZERO hook installed when stopped / disabled.
/// - Ignores injected synthetic OS mouse events (LLMHF_INJECTED) to prevent feedback loops.
/// - Hard-prevents swallowing normal Move, Left-button, or Wheel events.
/// </summary>
public sealed class Win32MouseHookSource : IPointerInputSource
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;
    private const uint LLMHF_INJECTED = 0x00000001;

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public NativeMethods.POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private LowLevelMouseProc? _hookProc;
    private IntPtr _hookHandle = IntPtr.Zero;
    private bool _disposed;

    public bool IsHookInstalled => _hookHandle != IntPtr.Zero;
    public event Func<PointerInputEvent, bool>? PointerEventReceived;

    public bool Start()
    {
        if (_disposed) return false;
        if (_hookHandle != IntPtr.Zero) return true;

        _hookProc = HookCallback;
        _hookHandle = SetWindowsHookEx(WH_MOUSE_LL, _hookProc, IntPtr.Zero, 0);
        if (_hookHandle == IntPtr.Zero)
        {
            _hookProc = null;
            return false;
        }
        return true;
    }

    public void Stop()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
        _hookProc = null;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_disposed && PointerEventReceived is not null)
        {
            int msg = wParam.ToInt32();
            if (TryDecodeMouseEvent(msg, lParam, out var ev) && !ev.IsInjected)
            {
                bool requestedConsume = false;
                try
                {
                    requestedConsume = PointerEventReceived.Invoke(ev);
                }
                catch
                {
                    requestedConsume = false;
                }

                // Hard safety boundary: NEVER swallow normal pointer move, wheel, or left-button clicks
                bool canEverConsume = ev.Kind is PointerEventKind.ButtonDown or PointerEventKind.ButtonUp &&
                                      ev.Button is PointerButton.Middle or PointerButton.Right or PointerButton.XButton1 or PointerButton.XButton2;
                if (requestedConsume && canEverConsume)
                {
                    return (IntPtr)1;
                }
            }
        }

        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private static bool TryDecodeMouseEvent(int msg, IntPtr lParam, out PointerInputEvent ev)
    {
        ev = default;
        PointerEventKind kind;
        PointerButton btn = PointerButton.None;

        var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
        bool injected = (info.flags & LLMHF_INJECTED) != 0;

        switch (msg)
        {
            case WM_MOUSEMOVE:
                kind = PointerEventKind.Move;
                break;
            case WM_LBUTTONDOWN:
                kind = PointerEventKind.ButtonDown;
                btn = PointerButton.Left;
                break;
            case WM_LBUTTONUP:
                kind = PointerEventKind.ButtonUp;
                btn = PointerButton.Left;
                break;
            case WM_RBUTTONDOWN:
                kind = PointerEventKind.ButtonDown;
                btn = PointerButton.Right;
                break;
            case WM_RBUTTONUP:
                kind = PointerEventKind.ButtonUp;
                btn = PointerButton.Right;
                break;
            case WM_MBUTTONDOWN:
                kind = PointerEventKind.ButtonDown;
                btn = PointerButton.Middle;
                break;
            case WM_MBUTTONUP:
                kind = PointerEventKind.ButtonUp;
                btn = PointerButton.Middle;
                break;
            case WM_XBUTTONDOWN:
                kind = PointerEventKind.ButtonDown;
                btn = ((info.mouseData >> 16) & 0xFFFF) == 2 ? PointerButton.XButton2 : PointerButton.XButton1;
                break;
            case WM_XBUTTONUP:
                kind = PointerEventKind.ButtonUp;
                btn = ((info.mouseData >> 16) & 0xFFFF) == 2 ? PointerButton.XButton2 : PointerButton.XButton1;
                break;
            case WM_MOUSEWHEEL:
                kind = PointerEventKind.Wheel;
                break;
            default:
                return false;
        }

        PointerModifierFlags mods = PointerModifierFlags.None;
        if (kind == PointerEventKind.ButtonDown)
        {
            if ((GetAsyncKeyState(0x11) & 0x8000) != 0) mods |= PointerModifierFlags.Ctrl;
            if ((GetAsyncKeyState(0x12) & 0x8000) != 0) mods |= PointerModifierFlags.Alt;
            if ((GetAsyncKeyState(0x10) & 0x8000) != 0) mods |= PointerModifierFlags.Shift;
        }

        ev = new PointerInputEvent(
            kind,
            btn,
            info.pt.X,
            info.pt.Y,
            Environment.TickCount64,
            mods,
            injected);
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}

/// <summary>
/// Read-only Win32 environment context provider with short-lived foreground PID caching
/// so mouse move events never allocate Process handles repeatedly.
/// </summary>
public sealed class Win32PointerEnvironmentProvider : IPointerEnvironmentProvider
{
    private readonly MonitorService _monitorService;
    private readonly ForegroundFocusGuard _focusGuard;
    private readonly Func<bool> _isGamingProfileActive;
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    private uint _cachedPid;
    private string _cachedProcName = string.Empty;
    private long _cachedAtMs;
    private long _cachedFsAtMs;
    private bool _cachedFs;
    private string _cachedFsMonitor = string.Empty;

    public Win32PointerEnvironmentProvider(
        MonitorService monitorService,
        ForegroundFocusGuard focusGuard,
        Func<bool> isGamingProfileActive)
    {
        _monitorService = monitorService;
        _focusGuard = focusGuard;
        _isGamingProfileActive = isGamingProfileActive;
    }

    public IReadOnlyList<MonitorInfoModel> GetMonitors() => _monitorService.GetMonitors();

    public MonitorInfoModel? GetMonitorAt(int screenX, int screenY)
    {
        var mons = _monitorService.GetMonitors();
        for (int i = 0; i < mons.Count; i++)
        {
            var m = mons[i];
            if (screenX >= m.PixelLeft && screenX < m.PixelLeft + m.PixelWidth &&
                screenY >= m.PixelTop && screenY < m.PixelTop + m.PixelHeight)
            {
                return m;
            }
        }
        return _monitorService.GetPrimaryMonitor();
    }

    public PointerForegroundContext GetForegroundContext(MonitorInfoModel? monitor)
    {
        long now = Environment.TickCount64;
        IntPtr fg = NativeMethods.GetForegroundWindow();
        uint pid = 0;
        if (fg != IntPtr.Zero)
            NativeMethods.GetWindowThreadProcessId(fg, out pid);

        bool own = pid == _ownPid;
        string procName = string.Empty;

        if (pid != 0 && !own)
        {
            if (pid == _cachedPid && (now - _cachedAtMs) < 350)
            {
                procName = _cachedProcName;
            }
            else
            {
                try
                {
                    using var p = Process.GetProcessById((int)pid);
                    procName = p.ProcessName;
                }
                catch
                {
                    procName = string.Empty;
                }
                _cachedPid = pid;
                _cachedProcName = procName;
                _cachedAtMs = now;
            }
        }

        bool isFs = false;
        if (monitor is not null)
        {
            if (string.Equals(_cachedFsMonitor, monitor.DeviceName, StringComparison.OrdinalIgnoreCase) &&
                (now - _cachedFsAtMs) < 250)
            {
                isFs = _cachedFs;
            }
            else
            {
                isFs = _focusGuard.IsFullscreenActiveOnMonitor(monitor);
                _cachedFsMonitor = monitor.DeviceName;
                _cachedFs = isFs;
                _cachedFsAtMs = now;
            }
        }

        bool gaming = false;
        try { gaming = _isGamingProfileActive(); } catch { }

        return new PointerForegroundContext(procName, isFs, gaming, own);
    }
}

public sealed record MouseGestureExecutionEvent(
    GestureRecognitionResult Recognition,
    MouseGestureBinding Binding,
    bool Executed,
    string? Error);

/// <summary>
/// Single shared opt-in pointer coordinator uniting:
/// - Quick Wheel (#16)
/// - Mouse Gestures (#8)
/// - Smart Corners (#3)
/// - Spotlight Cursor (#9)
///
/// Guarantees:
/// - ZERO hook installed and ZERO polling timers when all 4 features are disabled (the default).
/// - Single shared mouse-only hook when >= 1 feature is enabled (never duplicates hooks).
/// - Conditional 40ms runtime timer ONLY while a button hold, corner dwell, or spotlight display is active.
/// - Clean suppression during fullscreen, Gaming Mode, and excluded processes.
/// - 100% testable headlessly via injected IPointerInputSource, IPointerEnvironmentProvider, and IQuickWheelActionExecutor.
/// </summary>
public sealed class SharedPointerCoordinator : IIk4rusService
{
    public const int MaxStrokePoints = 256;
    /// <summary>
    /// If the user drags more than this distance (in DIP) BEFORE Quick Wheel's HoldThresholdMs elapses
    /// (and Mouse Gestures is not sharing the trigger), cancel the Quick Wheel hold so native drags
    /// (middle-button pan/orbit, right-button drag) pass through unconsumed.
    /// </summary>
    public const double HoldMoveCancelDip = 18.0;

    private readonly object _gate = new();
    private readonly IPointerInputSource _inputSource;
    private readonly IPointerEnvironmentProvider _env;
    private readonly QuickWheelService _quickWheel;
    private readonly MouseGestureService _mouseGestures;
    private readonly SmartCornersService _smartCorners;
    private readonly SpotlightCursorService _spotlightCursor;
    private readonly Func<string?, bool>? _isAppPointerSuppressed;
    private readonly DispatcherTimer? _conditionalTimer;

    private IQuickWheelActionExecutor? _actionExecutor;
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;
    private bool _gamingSuspended;
    private bool _disposed;

    // Active mouse button bitmask (to yield Smart Corners & Spotlight Cursor while dragging!)
    private int _pressedButtonsMask;

    // Active trigger / gesture capture state
    private bool _triggerPending;
    private PointerButton _pendingButton = PointerButton.None;
    private bool _pendingCanOpenWheel;
    private bool _pendingCanRunGesture;
    private long _pendingPressMs;
    private int _pendingOriginX;
    private int _pendingOriginY;
    private MonitorInfoModel? _pendingMonitor;
    private PointerForegroundContext _pendingFgContext;
    private readonly List<GesturePoint> _strokePoints = new(64);

    // Quick Wheel button tracking
    private PointerButton _wheelOwnedButton = PointerButton.None;
    private PointerButton _swallowedBackButton = PointerButton.None;

    public string ServiceId => "SharedPointerCoordinator";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => ActiveConsumerCount;
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public int ActiveConsumerCount
    {
        get
        {
            int n = 0;
            if (_quickWheel.IsEnabled) n++;
            if (_mouseGestures.IsEnabled) n++;
            if (_smartCorners.IsEnabled) n++;
            if (_spotlightCursor.IsEnabled) n++;
            return n;
        }
    }

    public bool IsHookActive => _inputSource.IsHookInstalled;
    public bool IsGamingSuspended { get { lock (_gate) return _gamingSuspended; } }

    public void SetGamingSuspended(bool suspended)
    {
        bool changed;
        lock (_gate)
        {
            changed = _gamingSuspended != suspended;
            _gamingSuspended = suspended;
        }
        if (changed)
            RefreshHookState();
    }

    public bool NeedsActiveTimer
    {
        get
        {
            lock (_gate)
            {
                return _triggerPending ||
                       _smartCorners.HasPendingDwell ||
                       _spotlightCursor.IsSpotlightActive;
            }
        }
    }

    public event Action<MonitorInfoModel>? QuickWheelSessionOpened;
    public event Action<QuickWheelInvokeResult>? QuickWheelActionInvoked;
    public event Action<MouseGestureExecutionEvent>? MouseGestureExecuted;
    public event Action<SmartCornerTriggerEvent, bool, string?>? SmartCornerExecuted;

    public SharedPointerCoordinator(
        IPointerInputSource inputSource,
        IPointerEnvironmentProvider environmentProvider,
        QuickWheelService quickWheel,
        MouseGestureService mouseGestures,
        SmartCornersService smartCorners,
        SpotlightCursorService spotlightCursor,
        IQuickWheelActionExecutor? actionExecutor = null,
        Dispatcher? uiDispatcher = null,
        Func<string?, bool>? isAppPointerSuppressed = null)
    {
        _inputSource = inputSource;
        _env = environmentProvider;
        _quickWheel = quickWheel;
        _mouseGestures = mouseGestures;
        _smartCorners = smartCorners;
        _spotlightCursor = spotlightCursor;
        _actionExecutor = actionExecutor;
        _isAppPointerSuppressed = isAppPointerSuppressed;

        _inputSource.PointerEventReceived += OnPointerEvent;

        _quickWheel.ConfigChanged += RefreshHookState;
        _mouseGestures.BindingsChanged += RefreshHookState;
        _smartCorners.ConfigChanged += RefreshHookState;
        _spotlightCursor.ConfigChanged += RefreshHookState;

        if (uiDispatcher is not null)
        {
            _conditionalTimer = new DispatcherTimer(DispatcherPriority.Background, uiDispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(40)
            };
            _conditionalTimer.Tick += (_, _) =>
            {
                Tick(Environment.TickCount64);
                UpdateConditionalTimerState();
            };
        }

        RefreshHookState();
    }

    public void SetActionExecutor(IQuickWheelActionExecutor? executor)
    {
        lock (_gate) _actionExecutor = executor;
    }

    public void RefreshHookState()
    {
        if (_disposed) return;

        bool shouldRun;
        lock (_gate)
        {
            shouldRun = ActiveConsumerCount > 0 && !_gamingSuspended;
            if (shouldRun)
            {
                if (!_inputSource.IsHookInstalled)
                {
                    bool started = _inputSource.Start();
                    _state = started ? ServiceLifecycleState.Running : ServiceLifecycleState.Faulted;
                    if (!started)
                    {
                        FaultCount++;
                        LastError = "PointerHookInstallFailed";
                    }
                }
                else
                {
                    _state = ServiceLifecycleState.Running;
                }
            }
            else
            {
                ResetInFlightStateLocked();
                if (_inputSource.IsHookInstalled)
                    _inputSource.Stop();
                _state = _gamingSuspended && ActiveConsumerCount > 0
                    ? ServiceLifecycleState.Paused
                    : ServiceLifecycleState.Stopped;
            }
        }

        UpdateConditionalTimerState();
    }

    /// <summary>
    /// Opens Quick Wheel explicitly (e.g., via CustomHotkey, Command Space, or Smart Corner action)
    /// without requiring a held mouse button.
    /// </summary>
    public bool OpenQuickWheelExplicit(int cursorPxX, int cursorPxY, long nowMs)
    {
        if (_disposed || !_quickWheel.IsEnabled) return false;
        var mon = _env.GetMonitorAt(cursorPxX, cursorPxY);
        if (mon is null) return false;

        var fg = _env.GetForegroundContext(mon);
        bool opened = _quickWheel.OpenSessionAt(
            cursorPxX, cursorPxY, mon, fg.ProcessName, fg.IsFullscreen, fg.IsGamingActive);
        if (opened)
        {
            lock (_gate)
            {
                _wheelOwnedButton = PointerButton.None;
                ResetTriggerPendingLocked();
            }
            QuickWheelSessionOpened?.Invoke(mon);
        }
        return opened;
    }

    /// <summary>
    /// Evaluates time-based transitions (Quick Wheel hold threshold, Smart Corner dwell, Spotlight timeout).
    /// Deterministic and directly callable in synthetic tests without wall-clock sleeps.
    /// </summary>
    public void Tick(long nowMs)
    {
        if (_disposed) return;

        MonitorInfoModel? wheelOpenedMonitor = null;
        SmartCornerTriggerEvent? cornerEv = null;

        lock (_gate)
        {
            if (_triggerPending && _pendingCanOpenWheel && !_quickWheel.IsSessionOpen && _pendingMonitor is not null)
            {
                var cfg = _quickWheel.GetConfig();
                if ((nowMs - _pendingPressMs) >= cfg.HoldThresholdMs)
                {
                    bool opened = _quickWheel.OpenSessionAt(
                        _pendingOriginX, _pendingOriginY,
                        _pendingMonitor,
                        _pendingFgContext.ProcessName,
                        _pendingFgContext.IsFullscreen,
                        _pendingFgContext.IsGamingActive);
                    if (opened)
                    {
                        _wheelOwnedButton = _pendingButton;
                        wheelOpenedMonitor = _pendingMonitor;
                        ResetTriggerPendingLocked();
                    }
                }
            }
        }

        if (wheelOpenedMonitor is not null)
            QuickWheelSessionOpened?.Invoke(wheelOpenedMonitor);

        if (_smartCorners.IsEnabled && !_quickWheel.IsSessionOpen && _pressedButtonsMask == 0)
        {
            cornerEv = _smartCorners.EvaluateDwell(nowMs);
            if (cornerEv is not null)
                DispatchSmartCornerAction(cornerEv);
        }

        if (_spotlightCursor.IsEnabled && _spotlightCursor.IsSpotlightActive)
        {
            _spotlightCursor.EvaluateTimeout(nowMs);
        }
    }

    private bool OnPointerEvent(PointerInputEvent ev)
    {
        if (_disposed || ActiveConsumerCount == 0) return false;

        try
        {
            bool consume = ev.Kind switch
            {
                PointerEventKind.ButtonDown => HandleButtonDown(ev),
                PointerEventKind.Move => HandleMove(ev),
                PointerEventKind.ButtonUp => HandleButtonUp(ev),
                _ => false
            };

            UpdateConditionalTimerState();
            return consume;
        }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
            return false;
        }
    }

    private bool HandleButtonDown(PointerInputEvent ev)
    {
        MonitorInfoModel? wheelOpenedMonitor = null;
        bool consume = false;

        lock (_gate)
        {
            bool otherButtonAlreadyHeld = _pressedButtonsMask != 0;
            SetButtonBitLocked(ev.Button, down: true);

            // Reset Smart Corner dwell and Spotlight shake buffer on any button press
            _smartCorners.ResetTracking();
            _spotlightCursor.NotifyButtonDown(ev.Button is PointerButton.Left or PointerButton.Right);

            // If Quick Wheel is already open (e.g., inside a nested submenu or explicit open):
            if (_quickWheel.IsSessionOpen)
            {
                if (ev.Button is PointerButton.Right or PointerButton.XButton1 &&
                    ev.Button != _wheelOwnedButton)
                {
                    _swallowedBackButton = ev.Button;
                    _quickWheel.NavigateBack();
                    return true;
                }
                return false;
            }

            // Preserve native multi-button drag/drop interactions (e.g., Left drag + Right-click cancel):
            // never arm a new hold/gesture trigger while another mouse button is already pressed.
            if (otherButtonAlreadyHeld)
                return false;

            var mon = _env.GetMonitorAt(ev.ScreenX, ev.ScreenY);
            if (mon is null) return false;
            var fg = _env.GetForegroundContext(mon);

            if (IsAppPointerSuppressed(fg.ProcessName))
                return false;

            bool wheelImmediateChord = false;
            bool wheelMatches = _quickWheel.IsEnabled &&
                                !_quickWheel.ShouldSuppress(fg.IsFullscreen, fg.IsGamingActive, fg.ProcessName) &&
                                MatchesTrigger(_quickWheel.GetConfig().ActivationTrigger, ev.Button, ev.Modifiers, out wheelImmediateChord);

            bool gestureMatches = _mouseGestures.IsEnabled &&
                                  !_mouseGestures.ShouldSuppress(fg.IsFullscreen, fg.IsGamingActive, fg.ProcessName) &&
                                  MatchesTrigger(_mouseGestures.ActivationTrigger, ev.Button, ev.Modifiers, out _);

            if (!wheelMatches && !gestureMatches)
                return false;

            // Explicit modifier+button chord (e.g. Alt+RightClick or Ctrl+MiddleClick) opens Quick Wheel immediately!
            if (wheelMatches && wheelImmediateChord)
            {
                if (_quickWheel.OpenSessionAt(ev.ScreenX, ev.ScreenY, mon, fg.ProcessName, fg.IsFullscreen, fg.IsGamingActive))
                {
                    _wheelOwnedButton = ev.Button;
                    wheelOpenedMonitor = mon;
                    consume = true;
                }
            }
            else
            {
                _triggerPending = true;
                _pendingButton = ev.Button;
                _pendingCanOpenWheel = wheelMatches;
                _pendingCanRunGesture = gestureMatches;
                _pendingPressMs = ev.TimestampMs;
                _pendingOriginX = ev.ScreenX;
                _pendingOriginY = ev.ScreenY;
                _pendingMonitor = mon;
                _pendingFgContext = fg;
                _strokePoints.Clear();
                _strokePoints.Add(new GesturePoint(ev.ScreenX, ev.ScreenY, ev.TimestampMs));
            }
        }

        if (wheelOpenedMonitor is not null)
            QuickWheelSessionOpened?.Invoke(wheelOpenedMonitor);

        return consume;
    }

    private bool HandleMove(PointerInputEvent ev)
    {
        MonitorInfoModel? wheelOpenedMonitor = null;
        bool wheelOpen = false;
        bool anyButtonDown;

        lock (_gate)
        {
            anyButtonDown = _pressedButtonsMask != 0;

            if (_quickWheel.IsSessionOpen)
            {
                wheelOpen = true;
            }
            else if (_triggerPending && _pendingMonitor is not null)
            {
                // Append bounded stroke point if moved >= 4px from last sample
                if (_pendingCanRunGesture && _strokePoints.Count < MaxStrokePoints)
                {
                    var last = _strokePoints[^1];
                    if (double.Hypot(ev.ScreenX - last.X, ev.ScreenY - last.Y) >= 4.0)
                        _strokePoints.Add(new GesturePoint(ev.ScreenX, ev.ScreenY, ev.TimestampMs));
                }

                // Check if Quick Wheel hold threshold elapsed
                if (_pendingCanOpenWheel)
                {
                    var cfg = _quickWheel.GetConfig();
                    double dpi = _pendingMonitor.ScaleX > 0 ? _pendingMonitor.ScaleX : 1.0;
                    double movedDip = double.Hypot(ev.ScreenX - _pendingOriginX, ev.ScreenY - _pendingOriginY) / dpi;

                    // If Mouse Gestures shares the same trigger and user already drew a long fast stroke
                    // BEFORE HoldThresholdMs, let Mouse Gestures own this stroke instead of popping Quick Wheel!
                    if (_pendingCanRunGesture &&
                        (ev.TimestampMs - _pendingPressMs) < cfg.HoldThresholdMs &&
                        movedDip >= _mouseGestures.MinSegmentDistanceDip)
                    {
                        _pendingCanOpenWheel = false;
                    }
                    // If Quick Wheel is NOT sharing with Gestures and user intentionally drags > HoldMoveCancelDip
                    // BEFORE HoldThresholdMs (e.g. middle-button CAD/browser pan or right-drag), cancel hold so
                    // Quick Wheel never steals a native drag operation!
                    else if (!_pendingCanRunGesture &&
                             (ev.TimestampMs - _pendingPressMs) < cfg.HoldThresholdMs &&
                             movedDip >= HoldMoveCancelDip)
                    {
                        _pendingCanOpenWheel = false;
                    }
                    else if ((ev.TimestampMs - _pendingPressMs) >= cfg.HoldThresholdMs)
                    {
                        if (_quickWheel.OpenSessionAt(
                                _pendingOriginX, _pendingOriginY,
                                _pendingMonitor,
                                _pendingFgContext.ProcessName,
                                _pendingFgContext.IsFullscreen,
                                _pendingFgContext.IsGamingActive))
                        {
                            _wheelOwnedButton = _pendingButton;
                            wheelOpenedMonitor = _pendingMonitor;
                            ResetTriggerPendingLocked();
                            wheelOpen = true;
                        }
                    }
                }
            }
        }

        if (wheelOpenedMonitor is not null)
            QuickWheelSessionOpened?.Invoke(wheelOpenedMonitor);

        if (wheelOpen)
        {
            _quickWheel.UpdatePointer(ev.ScreenX, ev.ScreenY);
            return false;
        }

        // Route shared move sample to Smart Corners (#3) & Spotlight Cursor (#9)
        if (_smartCorners.IsEnabled || _spotlightCursor.IsEnabled)
        {
            var monitors = _env.GetMonitors();
            var mon = _env.GetMonitorAt(ev.ScreenX, ev.ScreenY);
            if (mon is not null)
            {
                var fg = _env.GetForegroundContext(mon);
                if (IsAppPointerSuppressed(fg.ProcessName))
                {
                    _smartCorners.ResetTracking();
                    return false;
                }

                if (_smartCorners.IsEnabled)
                {
                    var cornerEv = _smartCorners.ProcessPointerSample(
                        ev.ScreenX, ev.ScreenY, ev.TimestampMs,
                        monitors, fg.IsFullscreen, fg.IsGamingActive, fg.ProcessName, anyButtonDown);
                    if (cornerEv is not null)
                        DispatchSmartCornerAction(cornerEv);
                }

                if (_spotlightCursor.IsEnabled)
                {
                    _spotlightCursor.ProcessPointerSample(
                        ev.ScreenX, ev.ScreenY, ev.TimestampMs,
                        mon, fg.IsFullscreen, fg.IsGamingActive, fg.ProcessName, anyButtonDown);
                }
            }
        }

        return false;
    }

    private bool HandleButtonUp(PointerInputEvent ev)
    {
        QuickWheelInvokeResult? wheelInvoke = null;
        MouseGestureExecutionEvent? gestureExec = null;
        MonitorInfoModel? wheelOpenedByGesture = null;
        bool consume = false;

        IQuickWheelActionExecutor? executor;
        List<GesturePoint>? strokeSnapshot = null;
        MonitorInfoModel? strokeMonitor = null;
        PointerForegroundContext strokeFg = default;
        bool shouldInvokeWheel = false;

        lock (_gate)
        {
            SetButtonBitLocked(ev.Button, down: false);
            executor = _actionExecutor;

            if (_swallowedBackButton != PointerButton.None && ev.Button == _swallowedBackButton)
            {
                _swallowedBackButton = PointerButton.None;
                return true;
            }

            if (_quickWheel.IsSessionOpen)
            {
                if (ev.Button == _wheelOwnedButton ||
                    (_wheelOwnedButton == PointerButton.None && ev.Button == PointerButton.Left))
                {
                    shouldInvokeWheel = true;
                    consume = ev.Button != PointerButton.Left;
                }
            }
            else if (_triggerPending && ev.Button == _pendingButton)
            {
                if (_pendingCanRunGesture && _strokePoints.Count >= 2)
                {
                    _strokePoints.Add(new GesturePoint(ev.ScreenX, ev.ScreenY, ev.TimestampMs));
                    strokeSnapshot = [.. _strokePoints];
                    strokeMonitor = _pendingMonitor;
                    strokeFg = _pendingFgContext;
                }
                ResetTriggerPendingLocked();
            }
        }

        if (shouldInvokeWheel)
        {
            _quickWheel.UpdatePointer(ev.ScreenX, ev.ScreenY);
            wheelInvoke = _quickWheel.ReleaseAndInvoke(executor, explicitUserGesture: true);
            lock (_gate)
            {
                if (wheelInvoke.Outcome != QuickWheelInvokeOutcome.OpenedSubmenu)
                    _wheelOwnedButton = PointerButton.None;
                else
                    _wheelOwnedButton = PointerButton.None; // Submenu awaits next click/selection
            }
            QuickWheelActionInvoked?.Invoke(wheelInvoke);
            return consume;
        }

        if (strokeSnapshot is not null && strokeMonitor is not null)
        {
            double dpi = strokeMonitor.ScaleX > 0 ? strokeMonitor.ScaleX : 1.0;
            var (rec, matched) = _mouseGestures.EvaluateStroke(
                strokeSnapshot, dpi, strokeFg.ProcessName, strokeFg.IsFullscreen, strokeFg.IsGamingActive);

            if (matched is not null)
            {
                consume = true;
                if (string.Equals(matched.ActionKind, "OpenQuickWheel", StringComparison.OrdinalIgnoreCase))
                {
                    if (_quickWheel.IsEnabled &&
                        _quickWheel.OpenSessionAt(ev.ScreenX, ev.ScreenY, strokeMonitor, strokeFg.ProcessName, strokeFg.IsFullscreen, strokeFg.IsGamingActive))
                    {
                        lock (_gate) _wheelOwnedButton = PointerButton.None;
                        wheelOpenedByGesture = strokeMonitor;
                        gestureExec = new MouseGestureExecutionEvent(rec, matched, true, null);
                    }
                    else
                    {
                        gestureExec = new MouseGestureExecutionEvent(rec, matched, false, "QuickWheelDisabledOrSuppressed");
                    }
                }
                else
                {
                    var kind = ValidatedPointerActionExecutor.ParseGestureActionKind(matched.ActionKind);
                    bool ok = false;
                    string? err = "NoExecutorConfigured";
                    if (executor is ValidatedPointerActionExecutor validated)
                    {
                        ok = validated.ExecuteAction(kind, matched.ActionTarget, out err);
                    }
                    else if (executor is not null)
                    {
                        var wedge = new QuickWheelWedge { ActionKind = kind, ActionTarget = matched.ActionTarget };
                        var safety = QuickWheelActionSafetyValidator.Validate(wedge);
                        if (safety.IsAllowed) ok = executor.Execute(wedge, out err);
                        else err = safety.RejectionReason;
                    }
                    gestureExec = new MouseGestureExecutionEvent(rec, matched, ok, err);
                }
            }
        }

        if (wheelOpenedByGesture is not null)
            QuickWheelSessionOpened?.Invoke(wheelOpenedByGesture);
        if (gestureExec is not null)
            MouseGestureExecuted?.Invoke(gestureExec);

        return consume;
    }

    private void DispatchSmartCornerAction(SmartCornerTriggerEvent ev)
    {
        IQuickWheelActionExecutor? executor;
        lock (_gate) executor = _actionExecutor;

        // Special built-in cross-feature triggers
        if (ev.Binding.ActionKind == QuickWheelActionKind.Ik4rusAction &&
            string.Equals(ev.Binding.ActionTarget, "quick-wheel", StringComparison.OrdinalIgnoreCase))
        {
            int cx = ev.Monitor.PixelLeft + ev.Monitor.PixelWidth / 2;
            int cy = ev.Monitor.PixelTop + ev.Monitor.PixelHeight / 2;
            bool opened = OpenQuickWheelExplicit(cx, cy, ev.TriggeredAtMs);
            SmartCornerExecuted?.Invoke(ev, opened, opened ? null : "QuickWheelDisabledOrSuppressed");
            return;
        }

        if (ev.Binding.ActionKind == QuickWheelActionKind.Ik4rusAction &&
            string.Equals(ev.Binding.ActionTarget, "spotlight-cursor", StringComparison.OrdinalIgnoreCase))
        {
            int cx = ev.Monitor.PixelLeft + ev.Monitor.PixelWidth / 2;
            int cy = ev.Monitor.PixelTop + ev.Monitor.PixelHeight / 2;
            bool okSpot = _spotlightCursor.TriggerExplicitSpotlight(cx, cy, ev.Monitor, ev.TriggeredAtMs);
            SmartCornerExecuted?.Invoke(ev, okSpot, okSpot ? null : "SpotlightDisabled");
            return;
        }

        bool ok = false;
        string? err = "NoExecutorConfigured";
        if (executor is ValidatedPointerActionExecutor validated)
        {
            ok = validated.ExecuteAction(ev.Binding.ActionKind, ev.Binding.ActionTarget, out err);
        }
        else if (executor is not null)
        {
            var wedge = new QuickWheelWedge
            {
                ActionKind = ev.Binding.ActionKind,
                ActionTarget = ev.Binding.ActionTarget
            };
            var safety = QuickWheelActionSafetyValidator.Validate(wedge);
            if (safety.IsAllowed) ok = executor.Execute(wedge, out err);
            else err = safety.RejectionReason;
        }

        SmartCornerExecuted?.Invoke(ev, ok, err);
    }

    public static bool MatchesTrigger(
        GestureActivationTrigger trigger,
        PointerButton button,
        PointerModifierFlags modifiers,
        out bool isImmediateChord)
    {
        isImmediateChord = false;
        switch (trigger)
        {
            case GestureActivationTrigger.MiddleButtonHold:
                return button == PointerButton.Middle && modifiers == PointerModifierFlags.None;
            case GestureActivationTrigger.RightButtonHold:
                return button == PointerButton.Right && modifiers == PointerModifierFlags.None;
            case GestureActivationTrigger.XButton1Hold:
                return button == PointerButton.XButton1 && modifiers == PointerModifierFlags.None;
            case GestureActivationTrigger.XButton2Hold:
                return button == PointerButton.XButton2 && modifiers == PointerModifierFlags.None;
            case GestureActivationTrigger.AltRightClick:
                isImmediateChord = true;
                return button == PointerButton.Right && modifiers.HasFlag(PointerModifierFlags.Alt);
            case GestureActivationTrigger.CtrlMiddleClick:
                isImmediateChord = true;
                return button == PointerButton.Middle && modifiers.HasFlag(PointerModifierFlags.Ctrl);
            case GestureActivationTrigger.CustomHotkey:
            default:
                return false;
        }
    }

    private bool IsAppPointerSuppressed(string? foregroundProcessName)
    {
        if (_isAppPointerSuppressed is null || string.IsNullOrWhiteSpace(foregroundProcessName))
            return false;
        try { return _isAppPointerSuppressed(foregroundProcessName); }
        catch { return false; }
    }

    private void SetButtonBitLocked(PointerButton btn, bool down)
    {
        int bit = btn switch
        {
            PointerButton.Left => 1,
            PointerButton.Right => 2,
            PointerButton.Middle => 4,
            PointerButton.XButton1 => 8,
            PointerButton.XButton2 => 16,
            _ => 0
        };
        if (bit == 0) return;
        if (down) _pressedButtonsMask |= bit;
        else _pressedButtonsMask &= ~bit;
    }

    private void ResetTriggerPendingLocked()
    {
        _triggerPending = false;
        _pendingButton = PointerButton.None;
        _pendingCanOpenWheel = false;
        _pendingCanRunGesture = false;
        _pendingPressMs = 0;
        _pendingMonitor = null;
        _strokePoints.Clear();
    }

    private void ResetInFlightStateLocked()
    {
        _pressedButtonsMask = 0;
        _wheelOwnedButton = PointerButton.None;
        _swallowedBackButton = PointerButton.None;
        ResetTriggerPendingLocked();
        _smartCorners.ResetTracking();
    }

    private void UpdateConditionalTimerState()
    {
        if (_conditionalTimer is null || _conditionalTimer.Dispatcher.HasShutdownStarted) return;
        bool need = !_disposed && ActiveConsumerCount > 0 && NeedsActiveTimer;

        void Apply()
        {
            if (need && !_conditionalTimer.IsEnabled) _conditionalTimer.Start();
            else if (!need && _conditionalTimer.IsEnabled) _conditionalTimer.Stop();
        }

        if (_conditionalTimer.Dispatcher.CheckAccess()) Apply();
        else _conditionalTimer.Dispatcher.BeginInvoke(Apply);
    }

    public void Start() => RefreshHookState();

    public void Stop()
    {
        lock (_gate)
        {
            ResetInFlightStateLocked();
            if (_inputSource.IsHookInstalled) _inputSource.Stop();
            _state = ServiceLifecycleState.Stopped;
        }
        UpdateConditionalTimerState();
    }

    public void Pause()
    {
        lock (_gate)
        {
            ResetInFlightStateLocked();
            _state = ServiceLifecycleState.Paused;
        }
        UpdateConditionalTimerState();
    }

    public void Resume() => RefreshHookState();

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _quickWheel.ConfigChanged -= RefreshHookState;
        _mouseGestures.BindingsChanged -= RefreshHookState;
        _smartCorners.ConfigChanged -= RefreshHookState;
        _spotlightCursor.ConfigChanged -= RefreshHookState;
        _inputSource.PointerEventReceived -= OnPointerEvent;

        lock (_gate)
        {
            ResetInFlightStateLocked();
            _state = ServiceLifecycleState.Disposed;
        }

        if (_conditionalTimer is not null && !_conditionalTimer.Dispatcher.HasShutdownStarted)
        {
            if (_conditionalTimer.Dispatcher.CheckAccess()) _conditionalTimer.Stop();
            else _conditionalTimer.Dispatcher.BeginInvoke(() => _conditionalTimer.Stop());
        }

        _inputSource.Dispose();
    }
}
