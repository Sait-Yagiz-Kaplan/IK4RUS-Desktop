using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Spotlight;

public enum SpotlightCursorStyle
{
    Ring,
    Halo,
    SpotlightDim
}

public enum ShakeSensitivity
{
    Low,
    Normal,
    High
}

public sealed class SpotlightCursorConfig
{
    public ShakeSensitivity Sensitivity { get; set; } = ShakeSensitivity.Normal;
    public double RadiusDip { get; set; } = 74.0;            // 36..160
    public int DisplayDurationMs { get; set; } = 2200;       // 800..6000
    public double Opacity { get; set; } = 0.88;              // 0.40..1.0
    public SpotlightCursorStyle Style { get; set; } = SpotlightCursorStyle.Halo;
    public string? AccentHex { get; set; }
    public bool ShowCenterReticle { get; set; } = true;
    public bool DismissOnClick { get; set; } = false;
    public bool SuppressInFullscreen { get; set; } = true;
    public bool SuppressInGaming { get; set; } = true;
    public List<string> ExcludedProcesses { get; set; } = [];

    public SpotlightCursorConfig DeepClone() => new()
    {
        Sensitivity = Sensitivity,
        RadiusDip = Math.Clamp(RadiusDip, 36.0, 160.0),
        DisplayDurationMs = Math.Clamp(DisplayDurationMs, 800, 6000),
        Opacity = Math.Clamp(Opacity, 0.40, 1.0),
        Style = Style,
        AccentHex = AccentHex,
        ShowCenterReticle = ShowCenterReticle,
        DismissOnClick = DismissOnClick,
        SuppressInFullscreen = SuppressInFullscreen,
        SuppressInGaming = SuppressInGaming,
        ExcludedProcesses = [.. ExcludedProcesses]
    };
}

public readonly record struct ShakeEvaluationResult(
    bool Detected,
    int ReversalCount,
    double TotalPathDip,
    double OscillationRatio,
    double SpeedDipPerSec);

/// <summary>
/// Pure DPI-normalized cursor shake detector for Spotlight Cursor (#9).
/// Engineered to detect intentional rapid mouse shaking while rejecting straight pans,
/// slow positioning, micro-jitter, circular movement, and button-held dragging.
/// </summary>
public sealed class CursorShakeDetector
{
    public const int WindowMs = 550;
    public const int MaxGapMs = 260;
    public const int MaxSamples = 128;

    private readonly record struct Sample(double XDip, double YDip, long TimestampMs);

    private readonly List<Sample> _samples = new(64);
    private long _lastTriggerMs = -100_000;

    public void Reset() => _samples.Clear();

    public ShakeEvaluationResult PushSample(
        double screenPxX,
        double screenPxY,
        long nowMs,
        double dpiScale,
        ShakeSensitivity sensitivity,
        bool anyButtonDown = false,
        int minRetriggerGapMs = 350)
    {
        if (anyButtonDown)
        {
            _samples.Clear();
            return new ShakeEvaluationResult(false, 0, 0, 0, 0);
        }

        double safeScale = Math.Clamp(dpiScale, 0.5, 4.0);
        double xDip = screenPxX / safeScale;
        double yDip = screenPxY / safeScale;

        if (_samples.Count > 0 && (nowMs - _samples[^1].TimestampMs) > MaxGapMs)
        {
            _samples.Clear();
        }

        // Ignore duplicate stationary points
        if (_samples.Count > 0)
        {
            var prev = _samples[^1];
            if (Math.Abs(xDip - prev.XDip) < 1.0 && Math.Abs(yDip - prev.YDip) < 1.0)
                return new ShakeEvaluationResult(false, 0, 0, 0, 0);
        }

        _samples.Add(new Sample(xDip, yDip, nowMs));

        // Prune samples outside sliding window and enforce hard cap
        long cutoff = nowMs - WindowMs;
        int removeCount = 0;
        while (removeCount < _samples.Count && _samples[removeCount].TimestampMs < cutoff)
            removeCount++;
        if (removeCount > 0)
            _samples.RemoveRange(0, removeCount);
        if (_samples.Count > MaxSamples)
            _samples.RemoveRange(0, _samples.Count - MaxSamples);

        if (_samples.Count < 4)
            return new ShakeEvaluationResult(false, 0, 0, 0, 0);

        long dtMs = _samples[^1].TimestampMs - _samples[0].TimestampMs;
        if (dtMs < 70 || dtMs > WindowMs)
            return new ShakeEvaluationResult(false, 0, 0, 0, 0);

        (int reqReversals, double minLegDip, double minTotalPathDip, double minSpeedDipPerSec) = sensitivity switch
        {
            ShakeSensitivity.Low => (4, 56.0, 300.0, 780.0),
            ShakeSensitivity.High => (3, 28.0, 150.0, 420.0),
            _ => (3, 40.0, 210.0, 580.0) // Normal
        };

        double totalPath = 0.0;
        for (int i = 1; i < _samples.Count; i++)
        {
            totalPath += double.Hypot(
                _samples[i].XDip - _samples[i - 1].XDip,
                _samples[i].YDip - _samples[i - 1].YDip);
        }

        double netDisp = double.Hypot(
            _samples[^1].XDip - _samples[0].XDip,
            _samples[^1].YDip - _samples[0].YDip);
        double oscRatio = totalPath / Math.Max(12.0, netDisp);
        double speed = totalPath / (dtMs / 1000.0);

        int xRev = CountAxisReversals(_samples, useX: true, minLegDip);
        int yRev = CountAxisReversals(_samples, useX: false, minLegDip);
        int reversals = Math.Max(xRev, yRev);

        bool detected =
            reversals >= reqReversals &&
            totalPath >= minTotalPathDip &&
            oscRatio >= 2.0 &&
            speed >= minSpeedDipPerSec &&
            (nowMs - _lastTriggerMs) >= minRetriggerGapMs;

        if (detected)
        {
            _lastTriggerMs = nowMs;
            _samples.Clear();
        }

        return new ShakeEvaluationResult(
            detected,
            reversals,
            Math.Round(totalPath, 2),
            Math.Round(oscRatio, 2),
            Math.Round(speed, 1));
    }

    private static int CountAxisReversals(List<Sample> samples, bool useX, double minLegDip)
    {
        if (samples.Count < 3) return 0;

        int reversals = 0;
        double legStart = useX ? samples[0].XDip : samples[0].YDip;
        double legExtreme = legStart;
        int dir = 0; // +1 increasing, -1 decreasing
        double reverseThreshold = minLegDip * 0.72;

        for (int i = 1; i < samples.Count; i++)
        {
            double v = useX ? samples[i].XDip : samples[i].YDip;
            if (dir == 0)
            {
                double delta = v - legStart;
                if (Math.Abs(delta) >= minLegDip * 0.5)
                {
                    dir = delta > 0 ? 1 : -1;
                    legExtreme = v;
                }
                continue;
            }

            if (dir > 0)
            {
                if (v > legExtreme)
                {
                    legExtreme = v;
                }
                else if ((legExtreme - v) >= reverseThreshold)
                {
                    if ((legExtreme - legStart) >= minLegDip)
                        reversals++;
                    legStart = legExtreme;
                    legExtreme = v;
                    dir = -1;
                }
            }
            else
            {
                if (v < legExtreme)
                {
                    legExtreme = v;
                }
                else if ((v - legExtreme) >= reverseThreshold)
                {
                    if ((legStart - legExtreme) >= minLegDip)
                        reversals++;
                    legStart = legExtreme;
                    legExtreme = v;
                    dir = 1;
                }
            }
        }

        return reversals;
    }
}

internal sealed class SpotlightCursorStoreDocument
{
    public int FormatVersion { get; set; } = 1;
    public SpotlightCursorConfig Config { get; set; } = new();
}

/// <summary>
/// V3.0 Spotlight Cursor Service (Feature #9):
/// - Shake-to-highlight cursor with DPI-normalized oscillation detector & anti-false-trigger guards.
/// - Strictly opt-in (default OFF), driven by SharedPointerCoordinator (zero dedicated hooks or idle polling).
/// - Coordinates non-activating, click-through SpotlightCursorOverlayWindow.
/// </summary>
public sealed class SpotlightCursorService : IIk4rusService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly CursorShakeDetector _detector = new();
    private SpotlightCursorConfig _config = new();

    private bool _isEnabled;
    private bool _isSpotlightActive;
    private long _activeUntilMs;
    private int _cursorPxX;
    private int _cursorPxY;
    private MonitorInfoModel? _currentMonitor;
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;

    public string ServiceId => "SpotlightCursorService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => 0;
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled => _isEnabled;
    public bool IsSpotlightActive { get { lock (_gate) return _isSpotlightActive; } }
    public long ActiveUntilMs { get { lock (_gate) return _activeUntilMs; } }
    public (int PxX, int PxY) CurrentCursorPx { get { lock (_gate) return (_cursorPxX, _cursorPxY); } }

    public event Action? ConfigChanged;
    public event Action<int, int, MonitorInfoModel>? SpotlightActivated;
    public event Action<int, int, MonitorInfoModel>? SpotlightPositionUpdated;
    public event Action? SpotlightDeactivated;

    public SpotlightCursorService(string dataDirectory, bool enabled = false)
    {
        _storePath = Path.Combine(dataDirectory, "spotlight_cursor.json");
        _isEnabled = enabled;
        _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        LoadOrSeed();
    }

    public void SetEnabled(bool enabled)
    {
        bool wasActive;
        lock (_gate)
        {
            _isEnabled = enabled;
            wasActive = _isSpotlightActive;
            if (!enabled)
            {
                _detector.Reset();
                _isSpotlightActive = false;
                _activeUntilMs = 0;
            }
            _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        }
        if (!enabled && wasActive)
            SpotlightDeactivated?.Invoke();
        ConfigChanged?.Invoke();
    }

    public SpotlightCursorConfig GetConfig()
    {
        lock (_gate) return _config.DeepClone();
    }

    public void UpdateConfig(Action<SpotlightCursorConfig> mutator)
    {
        lock (_gate)
        {
            mutator(_config);
            _config = _config.DeepClone();
            SaveLocked();
        }
        ConfigChanged?.Invoke();
    }

    public bool ShouldSuppress(bool isFullscreen, bool isGamingActive, string? foregroundProcessName)
    {
        if (!_isEnabled) return true;
        lock (_gate)
        {
            if (_config.SuppressInFullscreen && isFullscreen) return true;
            if (_config.SuppressInGaming && isGamingActive) return true;
            if (!string.IsNullOrWhiteSpace(foregroundProcessName) &&
                _config.ExcludedProcesses.Any(p => p.Equals(foregroundProcessName.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    public void NotifyButtonDown(bool isPrimaryOrSecondaryClick)
    {
        bool dismiss = false;
        lock (_gate)
        {
            _detector.Reset();
            if (_isSpotlightActive && isPrimaryOrSecondaryClick && _config.DismissOnClick)
            {
                _isSpotlightActive = false;
                _activeUntilMs = 0;
                dismiss = true;
            }
        }
        if (dismiss) SpotlightDeactivated?.Invoke();
    }

    public ShakeEvaluationResult ProcessPointerSample(
        int screenPxX,
        int screenPxY,
        long nowMs,
        MonitorInfoModel monitor,
        bool isFullscreen = false,
        bool isGamingActive = false,
        string? foregroundProcessName = null,
        bool anyButtonDown = false)
    {
        if (!_isEnabled)
            return new ShakeEvaluationResult(false, 0, 0, 0, 0);

        if (ShouldSuppress(isFullscreen, isGamingActive, foregroundProcessName))
        {
            bool deactivated = false;
            lock (_gate)
            {
                _detector.Reset();
                if (_isSpotlightActive)
                {
                    _isSpotlightActive = false;
                    _activeUntilMs = 0;
                    deactivated = true;
                }
            }
            if (deactivated) SpotlightDeactivated?.Invoke();
            return new ShakeEvaluationResult(false, 0, 0, 0, 0);
        }

        ShakeEvaluationResult eval;
        bool fireActivated = false;
        bool fireMoved = false;
        bool fireDeactivated = false;

        lock (_gate)
        {
            if (!_isEnabled) return new ShakeEvaluationResult(false, 0, 0, 0, 0);

            _cursorPxX = screenPxX;
            _cursorPxY = screenPxY;
            _currentMonitor = monitor;

            double dpiScale = monitor.ScaleX > 0 ? monitor.ScaleX : 1.0;
            eval = _detector.PushSample(screenPxX, screenPxY, nowMs, dpiScale, _config.Sensitivity, anyButtonDown);

            if (eval.Detected)
            {
                bool newlyActivated = !_isSpotlightActive;
                _isSpotlightActive = true;
                _activeUntilMs = nowMs + _config.DisplayDurationMs;
                fireActivated = newlyActivated;
                fireMoved = !newlyActivated;
            }
            else if (_isSpotlightActive)
            {
                if (nowMs >= _activeUntilMs)
                {
                    _isSpotlightActive = false;
                    _activeUntilMs = 0;
                    fireDeactivated = true;
                }
                else
                {
                    fireMoved = true;
                }
            }
        }

        if (fireActivated) SpotlightActivated?.Invoke(screenPxX, screenPxY, monitor);
        else if (fireMoved) SpotlightPositionUpdated?.Invoke(screenPxX, screenPxY, monitor);
        else if (fireDeactivated) SpotlightDeactivated?.Invoke();

        return eval;
    }

    public bool EvaluateTimeout(long nowMs)
    {
        bool deactivated = false;
        lock (_gate)
        {
            if (_isSpotlightActive && nowMs >= _activeUntilMs)
            {
                _isSpotlightActive = false;
                _activeUntilMs = 0;
                deactivated = true;
            }
        }
        if (deactivated) SpotlightDeactivated?.Invoke();
        return deactivated;
    }

    public bool TriggerExplicitSpotlight(int screenPxX, int screenPxY, MonitorInfoModel monitor, long nowMs)
    {
        if (!_isEnabled) return false;
        lock (_gate)
        {
            _cursorPxX = screenPxX;
            _cursorPxY = screenPxY;
            _currentMonitor = monitor;
            _isSpotlightActive = true;
            _activeUntilMs = nowMs + _config.DisplayDurationMs;
        }
        SpotlightActivated?.Invoke(screenPxX, screenPxY, monitor);
        return true;
    }

    public void Dismiss()
    {
        bool wasActive;
        lock (_gate)
        {
            wasActive = _isSpotlightActive;
            _isSpotlightActive = false;
            _activeUntilMs = 0;
            _detector.Reset();
        }
        if (wasActive) SpotlightDeactivated?.Invoke();
    }

    private void LoadOrSeed()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<SpotlightCursorStoreDocument>(_storePath, JsonOpts);
            _config = res.Value?.Config is not null
                ? res.Value.Config.DeepClone()
                : new SpotlightCursorConfig();
        }
    }

    private void SaveLocked()
    {
        try
        {
            var doc = new SpotlightCursorStoreDocument
            {
                FormatVersion = 1,
                Config = _config.DeepClone()
            };
            AtomicJsonStore.SaveAtomic(_storePath, doc, JsonOpts);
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
    public void Resume() => _state = _isEnabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose()
    {
        bool wasActive;
        lock (_gate)
        {
            _isEnabled = false;
            wasActive = _isSpotlightActive;
            _isSpotlightActive = false;
            _activeUntilMs = 0;
            _detector.Reset();
            _state = ServiceLifecycleState.Disposed;
        }
        if (wasActive) SpotlightDeactivated?.Invoke();
    }
}
