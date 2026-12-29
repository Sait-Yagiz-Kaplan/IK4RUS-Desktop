using System.Collections.Concurrent;
using IK4RUS.Desktop.Core.SystemInfo;

namespace IK4RUS.Desktop.Core.Services;

/// <summary>
/// Centralized shared hardware telemetry hub (Section 4).
/// Guarantees that ALL widgets (System Monitor, Network, Storage) and Control Center share
/// ONE single SystemMonitorService polling stream:
/// - Lazy initialization & auto-start when first subscriber attaches
/// - Automatic polling stop & heavy ADL2/PDH probe release when subscriber count reaches 0
/// - Adaptive polling interval honoring PerformanceService (Eco / Balanced / Smooth / Gaming Pause)
/// - Per-subscriber fault isolation so one failing widget never affects sibling subscribers
/// </summary>
public sealed class SharedTelemetryService : IIk4rusService
{
    private sealed record SubscriberEntry(
        string SubscriberId,
        Action<SystemTelemetrySnapshot> Handler,
        TimeSpan PreferredInterval,
        bool AllowDuringGamingSuppression);

    private readonly object _lifecycleGate = new();
    private readonly ConcurrentDictionary<string, SubscriberEntry> _subscribers = new(StringComparer.Ordinal);
    private readonly Func<SystemMonitorService> _monitorFactory;
    private readonly PerformanceService? _performanceService;

    private SystemMonitorService? _monitor;
    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private ServiceLifecycleState _state = ServiceLifecycleState.Uninitialized;
    private long _faultCount;
    private string? _lastError;
    private DateTime? _lastActivityUtc;
    private bool _paused;

    public string ServiceId => "SharedTelemetryService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => _subscribers.Count;
    public long FaultCount => Interlocked.Read(ref _faultCount);
    public string? LastError => _lastError;
    public SystemTelemetrySnapshot? LatestSnapshot { get; private set; }
    public long TotalSamplesCollected { get; private set; }

    public SharedTelemetryService(
        PerformanceService? performanceService = null,
        Func<SystemMonitorService>? monitorFactory = null)
    {
        _performanceService = performanceService;
        _monitorFactory = monitorFactory ?? (() => new SystemMonitorService());

        if (_performanceService is not null)
        {
            _performanceService.PolicyChanged += OnPerformancePolicyChanged;
        }
    }

    public IDisposable Subscribe(
        string subscriberId,
        Action<SystemTelemetrySnapshot> handler,
        TimeSpan? preferredInterval = null,
        bool emitLatestImmediately = true,
        bool allowDuringGamingSuppression = false)
    {
        if (_state == ServiceLifecycleState.Disposed)
            throw new ObjectDisposedException(nameof(SharedTelemetryService));

        string key = $"{subscriberId}:{Guid.NewGuid():N}";
        TimeSpan interval = preferredInterval.HasValue
            ? TimeSpan.FromMilliseconds(Math.Clamp(preferredInterval.Value.TotalMilliseconds, 500, 10000))
            : TimeSpan.FromSeconds(1);

        var entry = new SubscriberEntry(subscriberId, handler, interval, allowDuringGamingSuppression);
        _subscribers[key] = entry;

        if (emitLatestImmediately && LatestSnapshot is { } latest)
        {
            FaultIsolator.RunSafe(subscriberId, () => handler(latest), RecordSubscriberFault);
        }

        EvaluateAutoLifecycle();

        return new SubscriptionToken(() =>
        {
            _subscribers.TryRemove(key, out _);
            EvaluateAutoLifecycle();
        });
    }

    public SystemTelemetrySnapshot SampleNow()
    {
        lock (_lifecycleGate)
        {
            if (_state == ServiceLifecycleState.Disposed)
                throw new ObjectDisposedException(nameof(SharedTelemetryService));
            _monitor ??= _monitorFactory();
        }

        var snap = _monitor.SampleOnce();
        LatestSnapshot = snap;
        TotalSamplesCollected++;
        _lastActivityUtc = DateTime.UtcNow;
        BroadcastSnapshot(snap);
        return snap;
    }

    public void Start()
    {
        lock (_lifecycleGate)
        {
            if (_state is ServiceLifecycleState.Disposed or ServiceLifecycleState.Running)
                return;
            if (_paused)
            {
                _state = ServiceLifecycleState.Paused;
                return;
            }

            _monitor ??= _monitorFactory();
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _state = ServiceLifecycleState.Running;
            _pollTask = Task.Run(() => PollLoopAsync(ct), ct);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_lifecycleGate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            cts = _cts;
            _cts = null;
            _pollTask = null;
            _state = ServiceLifecycleState.Stopped;
            _monitor?.ReleaseHeavyProbes();
        }

        try { cts?.Cancel(); } catch { }
        try { cts?.Dispose(); } catch { }
    }

    public void Pause()
    {
        CancellationTokenSource? cts;
        lock (_lifecycleGate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            _paused = true;
            cts = _cts;
            _cts = null;
            _pollTask = null;
            _state = ServiceLifecycleState.Paused;
            _monitor?.ReleaseHeavyProbes();
        }

        try { cts?.Cancel(); } catch { }
        try { cts?.Dispose(); } catch { }
    }

    public void Resume()
    {
        lock (_lifecycleGate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            _paused = false;
        }
        EvaluateAutoLifecycle();
    }

    public ServiceHealthSnapshot GetHealthSnapshot() => new(
        ServiceId, _state, _subscribers.Count, FaultCount, _lastError, _lastActivityUtc);

    private void OnPerformancePolicyChanged(PerformancePolicySnapshot policy)
    {
        if (ShouldPauseForCurrentPolicy(policy))
            Pause();
        else
            Resume();
    }

    private bool ShouldPauseForCurrentPolicy(PerformancePolicySnapshot? policy)
    {
        if (policy is null) return false;
        // Screen-off / locked ALWAYS pauses all hardware telemetry unconditionally
        if (policy.IsScreenOffOrLocked) return true;
        if (!policy.IsGamingSuppressionActive) return false;

        // During Gaming Mode, pause unless at least one subscriber explicitly opted into gaming visibility
        foreach (var sub in _subscribers.Values)
        {
            if (sub.AllowDuringGamingSuppression)
                return false;
        }
        return true;
    }

    private void EvaluateAutoLifecycle()
    {
        var policy = _performanceService?.CurrentPolicy;
        bool shouldPauseByPolicy = ShouldPauseForCurrentPolicy(policy);
        if (_subscribers.IsEmpty)
        {
            Stop();
        }
        else if (shouldPauseByPolicy)
        {
            Pause();
        }
        else
        {
            lock (_lifecycleGate)
            {
                if (_state == ServiceLifecycleState.Disposed) return;
                if (_paused && !shouldPauseByPolicy && (policy?.IsGamingSuppressionActive == true))
                    _paused = false;
            }
            if (_paused)
                Pause();
            else
                Start();
        }
    }

    private TimeSpan ComputeEffectiveInterval()
    {
        bool gamingActive = _performanceService?.CurrentPolicy.IsGamingSuppressionActive ?? false;
        double fastestMs = 5000.0;
        bool foundEligible = false;
        foreach (var sub in _subscribers.Values)
        {
            if (gamingActive && !sub.AllowDuringGamingSuppression) continue;
            foundEligible = true;
            if (sub.PreferredInterval.TotalMilliseconds < fastestMs)
                fastestMs = sub.PreferredInterval.TotalMilliseconds;
        }
        if (!foundEligible) fastestMs = 3000.0;

        int floorMs = _performanceService?.CurrentPolicy.TelemetryMinIntervalMs ?? 1000;
        if (gamingActive)
        {
            // Honor explicit user overlay refresh rate (min 500ms) rather than Eco's 3000ms floor when gaming-opted-in
            floorMs = 500;
        }
        return TimeSpan.FromMilliseconds(Math.Max(floorMs, fastestMs));
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_subscribers.IsEmpty && _monitor is not null)
                {
                    var snap = _monitor.SampleOnce();
                    LatestSnapshot = snap;
                    TotalSamplesCollected++;
                    _lastActivityUtc = DateTime.UtcNow;
                    BroadcastSnapshot(snap);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _faultCount);
                _lastError = ex.Message;
            }

            try
            {
                await Task.Delay(ComputeEffectiveInterval(), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void BroadcastSnapshot(SystemTelemetrySnapshot snap)
    {
        bool gamingActive = _performanceService?.CurrentPolicy.IsGamingSuppressionActive ?? false;
        // Zero-LINQ allocation fan-out directly over ConcurrentDictionary
        foreach (var kv in _subscribers)
        {
            var sub = kv.Value;
            if (gamingActive && !sub.AllowDuringGamingSuppression)
                continue;
            FaultIsolator.RunSafe(sub.SubscriberId, () => sub.Handler(snap), RecordSubscriberFault);
        }
    }

    private void RecordSubscriberFault(string moduleId, Exception ex)
    {
        Interlocked.Increment(ref _faultCount);
        _lastError = $"{moduleId}: {ex.Message}";
    }

    public void Dispose()
    {
        if (_state == ServiceLifecycleState.Disposed) return;
        if (_performanceService is not null)
            _performanceService.PolicyChanged -= OnPerformancePolicyChanged;

        Stop();
        lock (_lifecycleGate)
        {
            _state = ServiceLifecycleState.Disposed;
            _subscribers.Clear();
            _monitor?.Dispose();
            _monitor = null;
        }
    }
}
