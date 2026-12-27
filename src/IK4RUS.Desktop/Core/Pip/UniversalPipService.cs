using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Windows;

namespace IK4RUS.Desktop.Core.Pip;

public sealed record PipSessionOptions(
    DwmPixelRect? SourceCrop = null,
    bool LockAspectRatio = true,
    double Opacity = 0.98,
    bool Topmost = true,
    bool ClickThrough = false,
    bool SnapToEdges = true,
    double InitialWidthDip = 420,
    double InitialHeightDip = 260)
{
    public PipSessionOptions Normalize() => this with
    {
        Opacity = Math.Clamp(Opacity, 0.25, 1.0),
        InitialWidthDip = Math.Clamp(InitialWidthDip, 180, 1400),
        InitialHeightDip = Math.Clamp(InitialHeightDip, 120, 900)
    };
}

public sealed class PipSessionModel
{
    public string SessionId { get; init; } = "pip-" + Guid.NewGuid().ToString("N")[..8];
    public IntPtr SourceHwnd { get; init; }
    public string SourceTitle { get; set; } = string.Empty;
    public string SourceAppName { get; set; } = string.Empty;
    public DwmPixelRect? SourceCrop { get; set; }
    public bool LockAspectRatio { get; set; } = true;
    public double AspectRatio { get; set; } = 16.0 / 9.0;
    public double Opacity { get; set; } = 0.98;
    public bool Topmost { get; set; } = true;
    public bool ClickThrough { get; set; }
    public bool SnapToEdges { get; set; } = true;
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
}

public sealed record PipCreateResult(
    bool Success,
    PipSessionModel? Session,
    string Message);

/// <summary>
/// Centralized Universal PiP session coordinator (`Ik4rusServiceHub.UniversalPip`).
/// Uses safe DWM live-thumbnail mode ONLY (never reparents or mutates source apps,
/// rejects DRM/WDA protected windows cleanly), supports multiple simultaneous PiP sessions,
/// crop regions, aspect-locked resize, opacity, topmost, click-through, multi-monitor edge snapping,
/// return-to-source activation, and guaranteed automatic cleanup when a source window closes.
/// </summary>
public sealed class UniversalPipService : IIk4rusService
{
    public const int MaxConcurrentSessions = 8;

    private readonly WindowTrackerService _tracker;
    private readonly MonitorService _monitorService;
    private readonly object _gate = new();
    private readonly List<PipSessionModel> _sessions = [];
    private IDisposable? _trackerSub;
    private bool _paused;
    private bool _disposed;
    private DateTime? _lastActivityUtc;

    public string ServiceId => "universal-pip";
    public ServiceLifecycleState State => _disposed
        ? ServiceLifecycleState.Disposed
        : _paused
            ? ServiceLifecycleState.Paused
            : ActiveCount > 0
                ? ServiceLifecycleState.Running
                : ServiceLifecycleState.Stopped;
    public int ActiveSubscriberCount => ActiveCount;
    public long FaultCount => 0;
    public string? LastError => null;
    public bool IsRunning => !_disposed && !_paused && ActiveCount > 0;

    public void Start() => _paused = false;
    public void Stop() => CloseAll("ServiceStopped");
    public void Pause() => _paused = true;
    public void Resume() => _paused = false;

    public event Action<PipSessionModel>? SessionCreated;
    public event Action<PipSessionModel>? SessionUpdated;
    public event Action<string, string>? SessionClosed; // (sessionId, reason)

    public UniversalPipService(WindowTrackerService tracker, MonitorService monitorService)
    {
        _tracker = tracker;
        _monitorService = monitorService;
        _tracker.WindowClosed += OnSourceWindowClosed;
    }

    public IReadOnlyList<PipSessionModel> ActiveSessions
    {
        get { lock (_gate) return _sessions.ToList(); }
    }

    public int ActiveCount
    {
        get { lock (_gate) return _sessions.Count; }
    }

    public PipCreateResult CreateSession(TrackedWindowInfo source, PipSessionOptions? options = null)
    {
        if (_disposed)
            return new PipCreateResult(false, null, "Universal PiP service is disposed.");

        if (source.Hwnd == IntPtr.Zero)
            return new PipCreateResult(false, null, "Invalid source window handle.");

        if (source.IsProtectedContent)
            return new PipCreateResult(false, null, "Protected content (WDA/DRM) cannot be captured into Universal PiP.");

        var opts = (options ?? new PipSessionOptions()).Normalize();

        PipSessionModel session;
        lock (_gate)
        {
            if (_sessions.Count >= MaxConcurrentSessions)
                return new PipCreateResult(false, null, $"Maximum {MaxConcurrentSessions} concurrent PiP windows reached.");

            double ratio = 16.0 / 9.0;
            if (opts.SourceCrop.HasValue && !opts.SourceCrop.Value.IsEmpty)
                ratio = (double)opts.SourceCrop.Value.Width / Math.Max(1, opts.SourceCrop.Value.Height);
            else if (source.Width > 0 && source.Height > 0)
                ratio = (double)source.Width / Math.Max(1, source.Height);

            session = new PipSessionModel
            {
                SourceHwnd = source.Hwnd,
                SourceTitle = source.Title,
                SourceAppName = source.DisplayAppName,
                SourceCrop = opts.SourceCrop,
                LockAspectRatio = opts.LockAspectRatio,
                AspectRatio = Math.Clamp(ratio, 0.25, 4.0),
                Opacity = opts.Opacity,
                Topmost = opts.Topmost,
                ClickThrough = opts.ClickThrough,
                SnapToEdges = opts.SnapToEdges
            };

            _sessions.Add(session);
            if (_sessions.Count == 1 && _trackerSub is null)
                _trackerSub = _tracker.Subscribe(_ => { });
        }

        _lastActivityUtc = DateTime.UtcNow;
        SessionCreated?.Invoke(session);
        return new PipCreateResult(true, session, "Created safe DWM thumbnail PiP session.");
    }

    public bool UpdateCrop(string sessionId, DwmPixelRect? crop, DwmPixelSize? sourceSize = null)
    {
        PipSessionModel? target;
        lock (_gate)
        {
            target = _sessions.FirstOrDefault(s => s.SessionId == sessionId);
            if (target is null) return false;
            target.SourceCrop = sourceSize.HasValue ? DwmThumbnailSession.ClampCrop(crop, sourceSize.Value) : crop;
            if (target.SourceCrop.HasValue && !target.SourceCrop.Value.IsEmpty)
            {
                target.AspectRatio = Math.Clamp(
                    (double)target.SourceCrop.Value.Width / Math.Max(1, target.SourceCrop.Value.Height),
                    0.25, 4.0);
            }
            else if (sourceSize.HasValue && sourceSize.Value.IsValid)
            {
                target.AspectRatio = Math.Clamp(
                    (double)sourceSize.Value.Width / Math.Max(1, sourceSize.Value.Height),
                    0.25, 4.0);
            }
        }
        SessionUpdated?.Invoke(target);
        return true;
    }

    public bool UpdateSettings(
        string sessionId,
        double? opacity = null,
        bool? topmost = null,
        bool? clickThrough = null,
        bool? lockAspectRatio = null,
        bool? snapToEdges = null)
    {
        PipSessionModel? target;
        lock (_gate)
        {
            target = _sessions.FirstOrDefault(s => s.SessionId == sessionId);
            if (target is null) return false;
            if (opacity.HasValue) target.Opacity = Math.Clamp(opacity.Value, 0.25, 1.0);
            if (topmost.HasValue) target.Topmost = topmost.Value;
            if (clickThrough.HasValue) target.ClickThrough = clickThrough.Value;
            if (lockAspectRatio.HasValue) target.LockAspectRatio = lockAspectRatio.Value;
            if (snapToEdges.HasValue) target.SnapToEdges = snapToEdges.Value;
        }
        SessionUpdated?.Invoke(target);
        return true;
    }

    public int DisableClickThroughAll()
    {
        List<PipSessionModel> changed = [];
        lock (_gate)
        {
            foreach (var s in _sessions)
            {
                if (s.ClickThrough)
                {
                    s.ClickThrough = false;
                    changed.Add(s);
                }
            }
        }
        foreach (var s in changed) SessionUpdated?.Invoke(s);
        return changed.Count;
    }

    public bool ReturnToSource(string sessionId)
    {
        IntPtr hwnd;
        lock (_gate)
        {
            var target = _sessions.FirstOrDefault(s => s.SessionId == sessionId);
            if (target is null) return false;
            hwnd = target.SourceHwnd;
        }
        return _tracker.ActivateWindow(hwnd);
    }

    public bool CloseSession(string sessionId, string reason = "UserClosed")
    {
        bool removed;
        bool stopSub = false;
        lock (_gate)
        {
            removed = _sessions.RemoveAll(s => s.SessionId == sessionId) > 0;
            if (removed && _sessions.Count == 0)
                stopSub = true;
        }
        if (stopSub)
        {
            _trackerSub?.Dispose();
            _trackerSub = null;
        }
        if (removed)
            SessionClosed?.Invoke(sessionId, reason);
        return removed;
    }

    public void CloseAll(string reason = "CloseAll")
    {
        List<string> ids;
        lock (_gate)
        {
            ids = _sessions.Select(s => s.SessionId).ToList();
            _sessions.Clear();
        }
        _trackerSub?.Dispose();
        _trackerSub = null;
        foreach (string id in ids)
            SessionClosed?.Invoke(id, reason);
    }

    private void OnSourceWindowClosed(IntPtr closedHwnd)
    {
        if (closedHwnd == IntPtr.Zero || _disposed) return;
        List<string> affected;
        lock (_gate)
        {
            affected = _sessions.Where(s => s.SourceHwnd == closedHwnd).Select(s => s.SessionId).ToList();
        }
        foreach (string id in affected)
            CloseSession(id, "SourceWindowClosed");
    }

    /// <summary>
    /// Computes aspect-locked dimensions given requested width/height and chrome header height.
    /// </summary>
    public static (double Width, double Height) ComputeResizedDimensions(
        double requestedWidth,
        double requestedHeight,
        double contentAspectRatio,
        bool lockAspectRatio,
        double chromeHeightDip = 32,
        double minWidth = 200,
        double minHeight = 140,
        double maxWidth = 1440,
        double maxHeight = 960)
    {
        double w = Math.Clamp(requestedWidth, minWidth, maxWidth);
        if (!lockAspectRatio || contentAspectRatio <= 0.05)
            return (w, Math.Clamp(requestedHeight, minHeight, maxHeight));

        double contentH = Math.Max(80, w / contentAspectRatio);
        double totalH = contentH + chromeHeightDip;
        if (totalH < minHeight)
        {
            totalH = minHeight;
            w = Math.Clamp((totalH - chromeHeightDip) * contentAspectRatio, minWidth, maxWidth);
        }
        else if (totalH > maxHeight)
        {
            totalH = maxHeight;
            w = Math.Clamp((totalH - chromeHeightDip) * contentAspectRatio, minWidth, maxWidth);
        }
        return (Math.Round(w), Math.Round(totalH));
    }

    /// <summary>
    /// Magnetic multi-monitor edge snapping in DIPs against the monitor hosting the window center.
    /// </summary>
    public (double LeftDip, double TopDip) ComputeSnappedPosition(
        double leftDip,
        double topDip,
        double widthDip,
        double heightDip,
        double snapThresholdDip = 18.0,
        double marginDip = 10.0)
    {
        var monitors = _monitorService.GetMonitors();
        if (monitors.Count == 0) return (leftDip, topDip);

        double cx = leftDip + widthDip / 2.0;
        double cy = topDip + heightDip / 2.0;

        MonitorInfoModel? host = null;
        foreach (var m in monitors)
        {
            double s = m.DpiX > 0 ? m.DpiX / 96.0 : 1.0;
            double ml = m.PixelLeft / s;
            double mt = m.PixelTop / s;
            double mr = ml + m.PixelWidth / s;
            double mb = mt + m.PixelHeight / s;
            if (cx >= ml && cx <= mr && cy >= mt && cy <= mb)
            {
                host = m;
                break;
            }
        }
        host ??= _monitorService.GetPrimaryMonitor();

        double scale = host.DpiX > 0 ? host.DpiX / 96.0 : 1.0;
        double wl = host.WorkLeft / scale + marginDip;
        double wt = host.WorkTop / scale + marginDip;
        double wr = (host.WorkLeft + host.WorkWidth) / scale - marginDip;
        double wb = (host.WorkTop + host.WorkHeight) / scale - marginDip;

        double snappedLeft = leftDip;
        double snappedTop = topDip;

        if (Math.Abs(leftDip - wl) <= snapThresholdDip) snappedLeft = wl;
        else if (Math.Abs((leftDip + widthDip) - wr) <= snapThresholdDip) snappedLeft = wr - widthDip;

        if (Math.Abs(topDip - wt) <= snapThresholdDip) snappedTop = wt;
        else if (Math.Abs((topDip + heightDip) - wb) <= snapThresholdDip) snappedTop = wb - heightDip;

        return (Math.Round(snappedLeft), Math.Round(snappedTop));
    }

    public ServiceHealthSnapshot GetHealthSnapshot()
    {
        return new ServiceHealthSnapshot(
            ServiceId,
            State,
            ActiveCount,
            FaultCount,
            LastError,
            _lastActivityUtc);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tracker.WindowClosed -= OnSourceWindowClosed;
        CloseAll("ServiceDisposed");
    }
}
