using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.SystemInfo;

public enum OverlayCornerPreset
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public enum OverlayLayoutMode
{
    CompactBar,
    DetailedCard,
    MinimalStrip
}

public enum OverlayTempUnit
{
    Celsius,
    Fahrenheit
}

public enum OverlayMemoryUnit
{
    GiB,
    MiB
}

public enum OverlayNetworkUnit
{
    Auto,
    KBps,
    MBps
}

public enum OverlayGamingModeBehavior
{
    SuspendOverlay,
    ThrottleLowOverhead,
    KeepActive
}

public enum PerformanceOverlayStatus
{
    Off,
    Active,
    ActiveGamingThrottled,
    SuspendedGaming,
    SuspendedScreenOff
}

/// <summary>
/// Explicit provenance/scope for FPS telemetry.
/// NEVER presents WPF CompositionTarget.Rendering or UI frame callbacks as Game FPS.
/// </summary>
public enum FpsTelemetryScope
{
    Unavailable,
    SupportedPresentationProvider,
    Ik4rusOverlayUiOnly
}

public sealed record PresentationTelemetryReading(
    double? Fps,
    double? FrameTimeMs,
    FpsTelemetryScope Scope,
    string ScopeLabel,
    string StatusMessage)
{
    public bool IsSupportedGameOrPresentationFps =>
        Scope == FpsTelemetryScope.SupportedPresentationProvider && Fps.HasValue && Fps.Value > 0;

    public static PresentationTelemetryReading CreateUnavailable(string? reason = null) => new(
        Fps: null,
        FrameTimeMs: null,
        Scope: FpsTelemetryScope.Unavailable,
        ScopeLabel: "Unavailable",
        StatusMessage: string.IsNullOrWhiteSpace(reason)
            ? "No supported non-intrusive presentation telemetry provider active"
            : reason);
}

/// <summary>
/// Strictly read-only, non-intrusive presentation telemetry provider interface.
/// Zero game injection, zero process memory inspection, zero hooks, zero admin drivers, zero screen capture.
/// </summary>
public interface IPresentationTelemetryProvider
{
    PresentationTelemetryReading Sample();
}

/// <summary>
/// Honest default provider: reports FPS as Unavailable when no supported non-intrusive Windows
/// presentation telemetry source is configured/available. Never fabricates FPS from WPF UI ticks.
/// </summary>
public sealed class UnavailablePresentationTelemetryProvider : IPresentationTelemetryProvider
{
    public PresentationTelemetryReading Sample() =>
        PresentationTelemetryReading.CreateUnavailable("No supported non-intrusive presentation telemetry active");
}

public sealed class PerformanceOverlayConfig
{
    public bool Enabled { get; set; } = false; // Strict opt-in OFF default
    public string TargetMonitorDevice { get; set; } = string.Empty;
    public OverlayCornerPreset Position { get; set; } = OverlayCornerPreset.TopRight;
    public double OffsetXDip { get; set; } = 16.0; // 0..240 DIP
    public double OffsetYDip { get; set; } = 16.0; // 0..240 DIP
    public double Scale { get; set; } = 1.0; // 0.75..1.50
    public double Opacity { get; set; } = 0.88; // 0.45..1.00
    public int RefreshIntervalMs { get; set; } = 1000; // 500..5000 ms
    public OverlayLayoutMode LayoutMode { get; set; } = OverlayLayoutMode.DetailedCard;
    public bool ShowGraphs { get; set; } = true;
    public int HistoryCapacity { get; set; } = 45; // 15..120 bounded samples
    public bool ClickThrough { get; set; } = false; // Optional, always reversible explicitly
    public OverlayGamingModeBehavior GamingModeBehavior { get; set; } = OverlayGamingModeBehavior.SuspendOverlay;

    // Configurable sensors (all sourced from shared SystemMonitorService / SharedTelemetryService)
    public bool ShowCpu { get; set; } = true;
    public bool ShowCpuFreq { get; set; } = true;
    public bool ShowGpu { get; set; } = true;
    public bool ShowGpuTemp { get; set; } = true;
    public bool ShowRam { get; set; } = true;
    public bool ShowVram { get; set; } = true;
    public bool ShowDisk { get; set; } = false;
    public bool ShowNetwork { get; set; } = false;
    public bool ShowOwnProcessMetrics { get; set; } = true;
    public bool ShowFpsTelemetry { get; set; } = true;

    // Units
    public OverlayTempUnit TempUnit { get; set; } = OverlayTempUnit.Celsius;
    public OverlayMemoryUnit MemoryUnit { get; set; } = OverlayMemoryUnit.GiB;
    public OverlayNetworkUnit NetworkUnit { get; set; } = OverlayNetworkUnit.Auto;

    public PerformanceOverlayConfig Clone() => new()
    {
        Enabled = Enabled,
        TargetMonitorDevice = TargetMonitorDevice,
        Position = Position,
        OffsetXDip = OffsetXDip,
        OffsetYDip = OffsetYDip,
        Scale = Scale,
        Opacity = Opacity,
        RefreshIntervalMs = RefreshIntervalMs,
        LayoutMode = LayoutMode,
        ShowGraphs = ShowGraphs,
        HistoryCapacity = HistoryCapacity,
        ClickThrough = ClickThrough,
        GamingModeBehavior = GamingModeBehavior,
        ShowCpu = ShowCpu,
        ShowCpuFreq = ShowCpuFreq,
        ShowGpu = ShowGpu,
        ShowGpuTemp = ShowGpuTemp,
        ShowRam = ShowRam,
        ShowVram = ShowVram,
        ShowDisk = ShowDisk,
        ShowNetwork = ShowNetwork,
        ShowOwnProcessMetrics = ShowOwnProcessMetrics,
        ShowFpsTelemetry = ShowFpsTelemetry,
        TempUnit = TempUnit,
        MemoryUnit = MemoryUnit,
        NetworkUnit = NetworkUnit
    };

    public PerformanceOverlayConfig Normalize()
    {
        var c = Clone();
        c.OffsetXDip = Math.Clamp(c.OffsetXDip, 0.0, 240.0);
        c.OffsetYDip = Math.Clamp(c.OffsetYDip, 0.0, 240.0);
        c.Scale = Math.Round(Math.Clamp(c.Scale <= 0 ? 1.0 : c.Scale, 0.75, 1.50), 2);
        c.Opacity = Math.Round(Math.Clamp(c.Opacity <= 0 ? 0.88 : c.Opacity, 0.45, 1.00), 2);
        c.RefreshIntervalMs = Math.Clamp(c.RefreshIntervalMs <= 0 ? 1000 : c.RefreshIntervalMs, 500, 5000);
        c.HistoryCapacity = Math.Clamp(c.HistoryCapacity <= 0 ? 45 : c.HistoryCapacity, 15, 120);
        return c;
    }
}

public readonly record struct PerformanceOverlayPlacementDip(
    double LeftDip,
    double TopDip,
    double WidthDip,
    double HeightDip,
    string ResolvedMonitorDevice,
    bool UsedMonitorFallback);

public sealed record PerformanceOverlaySnapshot(
    PerformanceOverlayStatus Status,
    bool IsOverlayVisible,
    bool IsClickThrough,
    bool GraphsSuppressed,
    int EffectiveRefreshMs,
    PerformanceOverlayConfig Config,
    PerformanceOverlayPlacementDip Placement,
    SystemTelemetrySnapshot? Telemetry,
    PresentationTelemetryReading PresentationTelemetry,
    IReadOnlyList<double> CpuHistory,
    IReadOnlyList<double> GpuHistory,
    IReadOnlyList<double> RamHistory,
    string Reason);

/// <summary>
/// Pure deterministic multi-monitor, negative-origin, mixed-DPI geometry calculator for Performance Overlay.
/// </summary>
public static class PerformanceOverlayGeometry
{
    public static (double BaseWidthDip, double BaseHeightDip) EstimateSizeDip(PerformanceOverlayConfig cfg)
    {
        double baseW = cfg.LayoutMode switch
        {
            OverlayLayoutMode.MinimalStrip => 220.0,
            OverlayLayoutMode.CompactBar => 360.0,
            _ => 264.0
        };

        int rows = 0;
        if (cfg.ShowCpu) rows++;
        if (cfg.ShowGpu) rows++;
        if (cfg.ShowRam) rows++;
        if (cfg.ShowVram) rows++;
        if (cfg.ShowDisk) rows++;
        if (cfg.ShowNetwork) rows++;
        if (cfg.ShowOwnProcessMetrics) rows++;
        if (cfg.ShowFpsTelemetry) rows++;
        rows = Math.Max(1, rows);

        double baseH = cfg.LayoutMode switch
        {
            OverlayLayoutMode.MinimalStrip => 36.0,
            OverlayLayoutMode.CompactBar => 54.0,
            _ => 42.0 + rows * 24.0 + (cfg.ShowGraphs ? 34.0 : 0.0)
        };

        return (Math.Round(baseW * cfg.Scale, 1), Math.Round(baseH * cfg.Scale, 1));
    }

    public static PerformanceOverlayPlacementDip ComputePlacementDip(
        PerformanceOverlayConfig config,
        IReadOnlyList<MonitorInfoModel> monitors,
        double? actualWidthDip = null,
        double? actualHeightDip = null)
    {
        var (estW, estH) = EstimateSizeDip(config);
        double w = actualWidthDip is > 40 ? actualWidthDip.Value : estW;
        double h = actualHeightDip is > 24 ? actualHeightDip.Value : estH;

        if (monitors is null || monitors.Count == 0)
            return new PerformanceOverlayPlacementDip(16, 16, w, h, @"\\.\DISPLAY1", UsedMonitorFallback: true);

        MonitorInfoModel? target = null;
        bool usedFallback = false;
        if (!string.IsNullOrWhiteSpace(config.TargetMonitorDevice))
        {
            target = monitors.FirstOrDefault(m =>
                m.DeviceName.Equals(config.TargetMonitorDevice, StringComparison.OrdinalIgnoreCase));
            if (target is null) usedFallback = true;
        }
        target ??= monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

        double clampedW = Math.Min(w, Math.Max(140.0, target.WorkDipWidth - 16.0));
        double clampedH = Math.Min(h, Math.Max(32.0, target.WorkDipHeight - 16.0));

        double ox = config.OffsetXDip;
        double oy = config.OffsetYDip;

        double desiredLeft = config.Position switch
        {
            OverlayCornerPreset.TopLeft or OverlayCornerPreset.BottomLeft => target.WorkDipLeft + ox,
            _ => target.WorkDipLeft + target.WorkDipWidth - clampedW - ox
        };

        double desiredTop = config.Position switch
        {
            OverlayCornerPreset.TopLeft or OverlayCornerPreset.TopRight => target.WorkDipTop + oy,
            _ => target.WorkDipTop + target.WorkDipHeight - clampedH - oy
        };

        double minLeft = target.WorkDipLeft + 4.0;
        double maxLeft = target.WorkDipLeft + Math.Max(4.0, target.WorkDipWidth - clampedW - 4.0);
        double minTop = target.WorkDipTop + 4.0;
        double maxTop = target.WorkDipTop + Math.Max(4.0, target.WorkDipHeight - clampedH - 4.0);

        double finalLeft = Math.Clamp(desiredLeft, minLeft, maxLeft);
        double finalTop = Math.Clamp(desiredTop, minTop, maxTop);

        return new PerformanceOverlayPlacementDip(
            Math.Round(finalLeft, 1),
            Math.Round(finalTop, 1),
            Math.Round(clampedW, 1),
            Math.Round(clampedH, 1),
            target.DeviceName,
            usedFallback);
    }
}

public static class PerformanceOverlayFormatter
{
    public static string FormatTemperature(double? celsius, OverlayTempUnit unit, bool turkish)
    {
        if (!celsius.HasValue) return turkish ? "Yok" : "N/A";
        return unit == OverlayTempUnit.Fahrenheit
            ? string.Format(CultureInfo.InvariantCulture, "{0:F0}°F", celsius.Value * 9.0 / 5.0 + 32.0)
            : string.Format(CultureInfo.InvariantCulture, "{0:F0}°C", celsius.Value);
    }

    public static string FormatMemoryPair(double usedGiB, double totalGiB, OverlayMemoryUnit unit)
    {
        if (unit == OverlayMemoryUnit.MiB)
            return string.Format(CultureInfo.InvariantCulture, "{0:F0}/{1:F0} MiB", usedGiB * 1024.0, totalGiB * 1024.0);
        return string.Format(CultureInfo.InvariantCulture, "{0:F1}/{1:F1} GiB", usedGiB, totalGiB);
    }

    public static string FormatNetworkRate(double kbps, OverlayNetworkUnit unit) => unit switch
    {
        OverlayNetworkUnit.KBps => string.Format(CultureInfo.InvariantCulture, "{0:F0} KB/s", kbps),
        OverlayNetworkUnit.MBps => string.Format(CultureInfo.InvariantCulture, "{0:F2} MB/s", kbps / 1024.0),
        _ => kbps >= 1024.0
            ? string.Format(CultureInfo.InvariantCulture, "{0:F1} MB/s", kbps / 1024.0)
            : string.Format(CultureInfo.InvariantCulture, "{0:F0} KB/s", kbps)
    };

    public static string FormatFpsReading(PresentationTelemetryReading reading, bool turkish)
    {
        if (reading.Scope == FpsTelemetryScope.SupportedPresentationProvider && reading.Fps.HasValue)
        {
            string ft = reading.FrameTimeMs.HasValue
                ? string.Format(CultureInfo.InvariantCulture, " · {0:F1} ms", reading.FrameTimeMs.Value)
                : string.Empty;
            return string.Format(CultureInfo.InvariantCulture, "{0:F0} FPS{1} ({2})", reading.Fps.Value, ft, reading.ScopeLabel);
        }
        if (reading.Scope == FpsTelemetryScope.Ik4rusOverlayUiOnly && reading.Fps.HasValue)
        {
            return turkish
                ? string.Format(CultureInfo.InvariantCulture, "{0:F0} UI/s (Oyun FPS değil)", reading.Fps.Value)
                : string.Format(CultureInfo.InvariantCulture, "{0:F0} UI/s (Not Game FPS)", reading.Fps.Value);
        }
        return turkish ? "Desteklenmiyor (N/A)" : "Unavailable (N/A)";
    }
}

/// <summary>
/// V3.0 Performance Overlay Service (Feature #15):
/// - Strictly opt-in OFF default &amp; lazy: holds ZERO telemetry subscriptions and ZERO overlay window when disabled.
/// - Consumes the single shared SharedTelemetryService (SystemMonitorService) — zero duplicate sensor polling!
/// - Distinguishes real supported presentation telemetry from unavailable/UI-only scope; NEVER fabricates Game FPS.
/// - Honors PerformanceService &amp; Gaming Mode user choices (Suspend / ThrottleLowOverhead / KeepActive) and ALWAYS suspends on Screen-Off/Locked.
/// - Supports optional reversible click-through, monitor fallback, mixed-DPI &amp; negative-origin placement, and bounded rolling history.
/// </summary>
public sealed class PerformanceOverlayService : IIk4rusService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly SharedTelemetryService _sharedTelemetry;
    private readonly Func<IReadOnlyList<MonitorInfoModel>> _monitorProvider;
    private readonly PerformanceService? _performance;
    private IPresentationTelemetryProvider _presentationProvider;

    private PerformanceOverlayConfig _config = new();
    private PerformanceOverlayStatus _status = PerformanceOverlayStatus.Off;
    private SystemTelemetrySnapshot? _latestTelemetry;
    private PresentationTelemetryReading _latestPresentation = PresentationTelemetryReading.CreateUnavailable();
    private readonly Queue<double> _cpuHistory = new();
    private readonly Queue<double> _gpuHistory = new();
    private readonly Queue<double> _ramHistory = new();
    private string _lastReason = "Off";

    private IDisposable? _telemetrySub;
    private int _subscribedIntervalMs;
    private bool _subscribedGamingOptIn;
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;
    private bool _disposed;

    public string ServiceId => "PerformanceOverlayService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount =>
        (SnapshotUpdated?.GetInvocationList().Length ?? 0) +
        (ConfigChanged?.GetInvocationList().Length ?? 0);
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled { get { lock (_gate) return _config.Enabled; } }
    public bool IsOverlayVisible { get { lock (_gate) return _status is PerformanceOverlayStatus.Active or PerformanceOverlayStatus.ActiveGamingThrottled; } }
    public bool HasActiveTelemetrySubscription { get { lock (_gate) return _telemetrySub is not null; } }
    public PerformanceOverlayStatus CurrentStatus { get { lock (_gate) return _status; } }

    public event Action<PerformanceOverlaySnapshot>? SnapshotUpdated;
    public event Action? ConfigChanged;

    public PerformanceOverlayService(
        string dataDirectory,
        SharedTelemetryService sharedTelemetry,
        Func<IReadOnlyList<MonitorInfoModel>> monitorProvider,
        PerformanceService? performance = null,
        IPresentationTelemetryProvider? presentationProvider = null,
        bool enabled = false)
    {
        _storePath = Path.Combine(dataDirectory, "performance_overlay.json");
        _sharedTelemetry = sharedTelemetry;
        _monitorProvider = monitorProvider;
        _performance = performance;
        _presentationProvider = presentationProvider ?? new UnavailablePresentationTelemetryProvider();

        Load();
        if (enabled && !_config.Enabled)
            _config.Enabled = true;

        if (_performance is not null)
            _performance.PolicyChanged += OnPerformancePolicyChanged;

        ReconcileLifecycle(emitSnapshot: false);
    }

    public void SetPresentationTelemetryProvider(IPresentationTelemetryProvider? provider)
    {
        lock (_gate)
            _presentationProvider = provider ?? new UnavailablePresentationTelemetryProvider();
    }

    public PerformanceOverlayConfig GetConfig()
    {
        lock (_gate) return _config.Clone();
    }

    public PerformanceOverlaySnapshot GetSnapshot()
    {
        lock (_gate) return BuildSnapshotLocked();
    }

    public void UpdateConfig(PerformanceOverlayConfig updated)
    {
        if (updated is null) return;
        lock (_gate)
        {
            if (_disposed) return;
            _config = updated.Normalize();
            TrimHistoriesLocked(_config.HistoryCapacity);
            SaveLocked();
        }

        ConfigChanged?.Invoke();
        ReconcileLifecycle(emitSnapshot: true);
    }

    public void SetEnabled(bool enabled)
    {
        var cfg = GetConfig();
        if (cfg.Enabled == enabled) return;
        cfg.Enabled = enabled;
        UpdateConfig(cfg);
    }

    public void ToggleEnabled() => SetEnabled(!IsEnabled);

    public void SetClickThrough(bool clickThrough)
    {
        var cfg = GetConfig();
        if (cfg.ClickThrough == clickThrough) return;
        cfg.ClickThrough = clickThrough;
        UpdateConfig(cfg);
    }

    /// <summary>
    /// Explicit reversible user recovery action guaranteeing click-through can always be turned off.
    /// </summary>
    public void RestoreInteractiveInput() => SetClickThrough(false);

    /// <summary>
    /// Recomputes monitor placement with automatic primary fallback when displays connect/disconnect/change DPI.
    /// </summary>
    public PerformanceOverlaySnapshot HandleMonitorTopologyChanged(IReadOnlyList<MonitorInfoModel>? currentMonitors = null)
    {
        PerformanceOverlaySnapshot snap;
        lock (_gate)
        {
            snap = BuildSnapshotLocked(currentMonitors);
        }
        SnapshotUpdated?.Invoke(snap);
        return snap;
    }

    /// <summary>
    /// Directly ingests a telemetry snapshot (primarily from SharedTelemetryService or synthetic fixture tests).
    /// </summary>
    public PerformanceOverlaySnapshot IngestTelemetrySample(SystemTelemetrySnapshot telemetry)
    {
        PerformanceOverlaySnapshot? toEmit = null;
        lock (_gate)
        {
            if (_disposed || !_config.Enabled || _status is PerformanceOverlayStatus.Off or PerformanceOverlayStatus.SuspendedGaming or PerformanceOverlayStatus.SuspendedScreenOff)
                return BuildSnapshotLocked();

            _latestTelemetry = telemetry;
            _latestPresentation = _config.ShowFpsTelemetry
                ? SafeSamplePresentation()
                : PresentationTelemetryReading.CreateUnavailable("FPS display disabled");

            int cap = _config.HistoryCapacity;
            EnqueueBounded(_cpuHistory, telemetry.CpuPercent, cap);
            EnqueueBounded(_gpuHistory, telemetry.GpuPercent ?? 0.0, cap);
            EnqueueBounded(_ramHistory, telemetry.RamPercent, cap);

            toEmit = BuildSnapshotLocked();
        }

        if (toEmit is not null) SnapshotUpdated?.Invoke(toEmit);
        return toEmit ?? GetSnapshot();
    }

    private void OnPerformancePolicyChanged(PerformancePolicySnapshot _)
    {
        if (_disposed) return;
        ReconcileLifecycle(emitSnapshot: true);
    }

    private void ReconcileLifecycle(bool emitSnapshot)
    {
        IDisposable? toDispose = null;
        bool needSubscribe = false;
        int desiredIntervalMs = 1000;
        bool desiredGamingOptIn = false;
        PerformanceOverlaySnapshot snap;

        lock (_gate)
        {
            if (_disposed) return;

            var policy = _performance?.CurrentPolicy;
            bool screenOff = policy?.IsScreenOffOrLocked ?? false;
            bool gaming = policy?.IsGamingSuppressionActive ?? false;

            if (!_config.Enabled)
            {
                _status = PerformanceOverlayStatus.Off;
                _lastReason = "DisabledByUser";
                _state = ServiceLifecycleState.Stopped;
                toDispose = DetachSubscriptionLocked();
                ClearHistoriesLocked();
            }
            else if (screenOff)
            {
                _status = PerformanceOverlayStatus.SuspendedScreenOff;
                _lastReason = "SuspendedScreenOff";
                _state = ServiceLifecycleState.Paused;
                toDispose = DetachSubscriptionLocked();
            }
            else if (gaming && _config.GamingModeBehavior == OverlayGamingModeBehavior.SuspendOverlay)
            {
                _status = PerformanceOverlayStatus.SuspendedGaming;
                _lastReason = "SuspendedByGamingModePolicy";
                _state = ServiceLifecycleState.Paused;
                toDispose = DetachSubscriptionLocked();
            }
            else
            {
                bool throttled = gaming && _config.GamingModeBehavior == OverlayGamingModeBehavior.ThrottleLowOverhead;
                _status = throttled ? PerformanceOverlayStatus.ActiveGamingThrottled : PerformanceOverlayStatus.Active;
                _lastReason = throttled ? "ActiveGamingThrottled" : "Active";
                _state = ServiceLifecycleState.Running;

                desiredIntervalMs = throttled
                    ? Math.Max(2000, _config.RefreshIntervalMs)
                    : _config.RefreshIntervalMs;
                desiredGamingOptIn = _config.GamingModeBehavior != OverlayGamingModeBehavior.SuspendOverlay;

                if (_telemetrySub is null || _subscribedIntervalMs != desiredIntervalMs || _subscribedGamingOptIn != desiredGamingOptIn)
                {
                    toDispose = DetachSubscriptionLocked();
                    needSubscribe = true;
                }
            }

            snap = BuildSnapshotLocked();
        }

        toDispose?.Dispose();

        if (needSubscribe)
        {
            IDisposable? newSub = null;
            try
            {
                newSub = _sharedTelemetry.Subscribe(
                    "performance-overlay",
                    sample => IngestTelemetrySample(sample),
                    preferredInterval: TimeSpan.FromMilliseconds(desiredIntervalMs),
                    emitLatestImmediately: true,
                    allowDuringGamingSuppression: desiredGamingOptIn);
            }
            catch (ObjectDisposedException)
            {
                newSub = null;
            }

            bool disposeImmediately = false;
            lock (_gate)
            {
                if (_disposed || !_config.Enabled || _status is PerformanceOverlayStatus.Off or PerformanceOverlayStatus.SuspendedGaming or PerformanceOverlayStatus.SuspendedScreenOff)
                {
                    disposeImmediately = true;
                }
                else
                {
                    _telemetrySub = newSub;
                    _subscribedIntervalMs = desiredIntervalMs;
                    _subscribedGamingOptIn = desiredGamingOptIn;
                    snap = BuildSnapshotLocked();
                }
            }
            if (disposeImmediately) newSub?.Dispose();
        }

        if (emitSnapshot)
            SnapshotUpdated?.Invoke(snap);
    }

    private IDisposable? DetachSubscriptionLocked()
    {
        var old = _telemetrySub;
        _telemetrySub = null;
        _subscribedIntervalMs = 0;
        _subscribedGamingOptIn = false;
        return old;
    }

    private PresentationTelemetryReading SafeSamplePresentation()
    {
        try { return _presentationProvider.Sample(); }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
            return PresentationTelemetryReading.CreateUnavailable("Presentation probe error");
        }
    }

    private PerformanceOverlaySnapshot BuildSnapshotLocked(IReadOnlyList<MonitorInfoModel>? monitorsOverride = null)
    {
        var monitors = monitorsOverride ?? _monitorProvider();
        var placement = PerformanceOverlayGeometry.ComputePlacementDip(_config, monitors);
        bool visible = _status is PerformanceOverlayStatus.Active or PerformanceOverlayStatus.ActiveGamingThrottled;
        bool graphsSuppressed = _status == PerformanceOverlayStatus.ActiveGamingThrottled || !_config.ShowGraphs;
        int effRefresh = _status == PerformanceOverlayStatus.ActiveGamingThrottled
            ? Math.Max(2000, _config.RefreshIntervalMs)
            : _config.RefreshIntervalMs;

        return new PerformanceOverlaySnapshot(
            Status: _status,
            IsOverlayVisible: visible,
            IsClickThrough: _config.ClickThrough,
            GraphsSuppressed: graphsSuppressed,
            EffectiveRefreshMs: effRefresh,
            Config: _config.Clone(),
            Placement: placement,
            Telemetry: _latestTelemetry,
            PresentationTelemetry: _latestPresentation,
            CpuHistory: _cpuHistory.ToArray(),
            GpuHistory: _gpuHistory.ToArray(),
            RamHistory: _ramHistory.ToArray(),
            Reason: _lastReason);
    }

    private static void EnqueueBounded(Queue<double> queue, double value, int maxCapacity)
    {
        while (queue.Count >= maxCapacity)
            queue.Dequeue();
        queue.Enqueue(value);
    }

    private void TrimHistoriesLocked(int cap)
    {
        while (_cpuHistory.Count > cap) _cpuHistory.Dequeue();
        while (_gpuHistory.Count > cap) _gpuHistory.Dequeue();
        while (_ramHistory.Count > cap) _ramHistory.Dequeue();
    }

    private void ClearHistoriesLocked()
    {
        _cpuHistory.Clear();
        _gpuHistory.Clear();
        _ramHistory.Clear();
        _latestTelemetry = null;
        _latestPresentation = PresentationTelemetryReading.CreateUnavailable();
    }

    private void Load()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<PerformanceOverlayConfig>(_storePath, JsonOpts);
            if (res.Value is not null)
                _config = res.Value.Normalize();
        }
    }

    private void SaveLocked()
    {
        try { AtomicJsonStore.SaveAtomic(_storePath, _config, JsonOpts); }
        catch (Exception ex) { FaultCount++; LastError = ex.Message; }
    }

    public void Start() => SetEnabled(true);
    public void Stop() => SetEnabled(false);
    public void Pause()
    {
        IDisposable? sub;
        lock (_gate)
        {
            sub = DetachSubscriptionLocked();
            _state = ServiceLifecycleState.Paused;
        }
        sub?.Dispose();
    }
    public void Resume() => ReconcileLifecycle(emitSnapshot: true);

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_performance is not null)
            _performance.PolicyChanged -= OnPerformancePolicyChanged;

        IDisposable? sub;
        lock (_gate)
        {
            sub = DetachSubscriptionLocked();
            ClearHistoriesLocked();
            _status = PerformanceOverlayStatus.Off;
            _state = ServiceLifecycleState.Disposed;
        }
        sub?.Dispose();
    }
}
