using System.Collections.Concurrent;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.Media;

namespace IK4RUS.Desktop.Core.Services;

/// <summary>
/// Centralized shared Windows GSMTC media session hub (Section 4 & 5.2).
/// Single WindowsMediaService instance feeding Dynamic Core, Media Widget, and Smart Profiles:
/// - Zero duplicate GSMTC managers per widget
/// - Supports source selection & pinning
/// - Fault-isolated subscriber fan-out
/// - Lazy start / auto-stop when subscriber count drops to 0
/// </summary>
public sealed class MediaSessionService : IIk4rusService
{
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, (string SubscriberId, Action<MediaPlaybackSnapshot> Handler)> _subscribers = new(StringComparer.Ordinal);
    private readonly Func<WindowsMediaService> _mediaFactory;

    private WindowsMediaService? _inner;
    private ServiceLifecycleState _state = ServiceLifecycleState.Uninitialized;
    private long _faultCount;
    private string? _lastError;
    private DateTime? _lastActivityUtc;
    private string? _pinnedSessionKey;
    private MediaPlaybackSnapshot _latest = MediaPlaybackSnapshot.Empty;

    public string ServiceId => "MediaSessionService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => _subscribers.Count;
    public long FaultCount => Interlocked.Read(ref _faultCount);
    public string? LastError => _lastError;
    public MediaPlaybackSnapshot Current => _latest;
    public string? PinnedSessionKey => _pinnedSessionKey;
    public bool IsSourcePinned => !string.IsNullOrWhiteSpace(_pinnedSessionKey);

    public MediaSessionService(Func<WindowsMediaService>? mediaFactory = null)
    {
        _mediaFactory = mediaFactory ?? (() => new WindowsMediaService());
    }

    public IDisposable Subscribe(
        string subscriberId,
        Action<MediaPlaybackSnapshot> handler,
        bool emitLatestImmediately = true)
    {
        if (_state == ServiceLifecycleState.Disposed)
            throw new ObjectDisposedException(nameof(MediaSessionService));

        string key = $"{subscriberId}:{Guid.NewGuid():N}";
        _subscribers[key] = (subscriberId, handler);

        if (emitLatestImmediately)
        {
            FaultIsolator.RunSafe(subscriberId, () => handler(_latest), RecordFault);
        }

        if (_state is ServiceLifecycleState.Uninitialized or ServiceLifecycleState.Stopped)
            Start();

        return new SubscriptionToken(() =>
        {
            _subscribers.TryRemove(key, out _);
            if (_subscribers.IsEmpty)
                Stop();
        });
    }

    /// <summary>
    /// Allows controlled/synthetic snapshot injection for testing and offline previews without
    /// touching live user media sessions.
    /// </summary>
    public void PublishExternalSnapshot(MediaPlaybackSnapshot snapshot)
    {
        var stamped = StampPinState(snapshot);
        _latest = stamped;
        _lastActivityUtc = DateTime.UtcNow;
        FanOut(stamped);
    }

    public void SelectOrPinSource(string? sessionKey, bool pin = false)
    {
        _pinnedSessionKey = pin && !string.IsNullOrWhiteSpace(sessionKey) ? sessionKey : null;
        _inner?.SelectSource(sessionKey);

        if (_latest.HasActiveSession)
        {
            var updated = _latest;
            if (!string.IsNullOrWhiteSpace(sessionKey) &&
                !string.Equals(_latest.SessionKey, sessionKey, StringComparison.OrdinalIgnoreCase))
            {
                var target = _latest.AvailableSources.FirstOrDefault(s =>
                    string.Equals(s.SessionKey, sessionKey, StringComparison.OrdinalIgnoreCase));
                if (target is not null)
                {
                    var remapped = _latest.AvailableSources
                        .Select(s => s with { IsSelected = string.Equals(s.SessionKey, target.SessionKey, StringComparison.OrdinalIgnoreCase) })
                        .ToList();
                    updated = _latest with
                    {
                        SessionKey = target.SessionKey,
                        RawSourceAppId = target.RawAppId,
                        SourceDisplayName = target.DisplayName,
                        PlaybackState = target.PlaybackState,
                        Title = string.IsNullOrWhiteSpace(target.Title) ? _latest.Title : target.Title,
                        Artist = string.IsNullOrWhiteSpace(target.Artist) ? _latest.Artist : target.Artist,
                        AvailableSources = remapped
                    };
                }
            }
            var stamped = StampPinState(updated);
            _latest = stamped;
            FanOut(stamped);
        }
    }

    public void UnpinSource() => SelectOrPinSource(null, pin: false);

    public bool TogglePinCurrentSource()
    {
        if (!_latest.HasActiveSession || string.IsNullOrWhiteSpace(_latest.SessionKey))
        {
            if (_pinnedSessionKey is not null)
                UnpinSource();
            return false;
        }

        if (!string.IsNullOrWhiteSpace(_pinnedSessionKey) &&
            string.Equals(_pinnedSessionKey, _latest.SessionKey, StringComparison.OrdinalIgnoreCase))
        {
            UnpinSource();
            return false;
        }

        SelectOrPinSource(_latest.SessionKey, pin: true);
        return true;
    }

    private MediaPlaybackSnapshot StampPinState(MediaPlaybackSnapshot snapshot)
    {
        if (!snapshot.HasActiveSession)
            return snapshot.IsSourcePinned ? snapshot with { IsSourcePinned = false } : snapshot;

        if (!string.IsNullOrWhiteSpace(_pinnedSessionKey) &&
            snapshot.AvailableSources.Count > 0 &&
            !snapshot.AvailableSources.Any(s => string.Equals(s.SessionKey, _pinnedSessionKey, StringComparison.OrdinalIgnoreCase)))
        {
            _pinnedSessionKey = null;
        }

        bool pinned = !string.IsNullOrWhiteSpace(_pinnedSessionKey) &&
                      string.Equals(snapshot.SessionKey, _pinnedSessionKey, StringComparison.OrdinalIgnoreCase);
        return snapshot.IsSourcePinned == pinned ? snapshot : snapshot with { IsSourcePinned = pinned };
    }

    public Task<bool> TogglePlayPauseAsync() => _inner?.TogglePlayPauseAsync() ?? Task.FromResult(false);
    public Task<bool> NextTrackAsync() => _inner?.NextTrackAsync() ?? Task.FromResult(false);
    public Task<bool> PreviousTrackAsync() => _inner?.PreviousTrackAsync() ?? Task.FromResult(false);
    public Task<bool> SeekAsync(TimeSpan position) => _inner?.SeekAsync(position) ?? Task.FromResult(false);

    public void Start()
    {
        lock (_gate)
        {
            if (_state is ServiceLifecycleState.Disposed or ServiceLifecycleState.Running)
                return;

            if (_inner is null)
            {
                _inner = _mediaFactory();
                _inner.SnapshotChanged += OnInnerSnapshotChanged;
            }
            _inner.SetSuspended(false);
            _inner.Start();
            _state = ServiceLifecycleState.Running;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            _inner?.SetSuspended(true);
            _state = ServiceLifecycleState.Stopped;
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            _inner?.SetSuspended(true);
            _state = ServiceLifecycleState.Paused;
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            if (!_subscribers.IsEmpty)
            {
                _inner?.SetSuspended(false);
                _state = ServiceLifecycleState.Running;
            }
        }
    }

    public ServiceHealthSnapshot GetHealthSnapshot() => new(
        ServiceId, _state, _subscribers.Count, FaultCount, _lastError, _lastActivityUtc);

    private void OnInnerSnapshotChanged(MediaPlaybackSnapshot snapshot)
    {
        var stamped = StampPinState(snapshot);
        _latest = stamped;
        _lastActivityUtc = DateTime.UtcNow;
        FanOut(stamped);
    }

    private void FanOut(MediaPlaybackSnapshot snapshot)
    {
        // Zero-LINQ allocation fan-out directly over ConcurrentDictionary
        foreach (var kv in _subscribers)
        {
            var sub = kv.Value;
            FaultIsolator.RunSafe(sub.SubscriberId, () => sub.Handler(snapshot), RecordFault);
        }
    }

    private void RecordFault(string moduleId, Exception ex)
    {
        Interlocked.Increment(ref _faultCount);
        _lastError = $"{moduleId}: {ex.Message}";
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            _state = ServiceLifecycleState.Disposed;
            _subscribers.Clear();
            if (_inner is not null)
            {
                _inner.SnapshotChanged -= OnInnerSnapshotChanged;
                _inner.Dispose();
                _inner = null;
            }
        }
    }
}

/// <summary>
/// Centralized shared WASAPI loopback & FFT spectrum service (Section 4 & 8).
/// Guarantees ONE single WASAPI loopback capture feeds Dynamic Core and ALL Visualizer widgets:
/// - Zero per-widget WASAPI connections
/// - Negotiates highest requested FPS (15 / 30 / 60), capped by PerformanceService
/// - Automatically stops capture when subscriber count == 0 OR when Gaming / Screen-Off pauses it
/// - Strictly isolates throwing visualizer subscribers
/// </summary>
public sealed class SharedAudioSpectrumService : IIk4rusService
{
    private sealed record VizSubscriber(
        string SubscriberId,
        Action<SpectrumFrame> Handler,
        int DesiredFps);

    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, VizSubscriber> _subscribers = new(StringComparer.Ordinal);
    private readonly PerformanceService? _performanceService;
    private readonly Func<WasapiLoopbackService> _loopbackFactory;

    private WasapiLoopbackService? _loopback;
    private ServiceLifecycleState _state = ServiceLifecycleState.Uninitialized;
    private long _faultCount;
    private string? _lastError;
    private DateTime? _lastActivityUtc;
    private bool _paused;
    private int _compactBands = 8;
    private int _expandedBands = 20;
    private int _fftSize = AudioSpectrumAnalyzer.FftSize;
    private float _sensitivity = 1.0f;
    private float _bassBoost = 1.0f;
    private float _peakHoldDecay = 0.025f;

    public string ServiceId => "SharedAudioSpectrumService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => _subscribers.Count;
    public long FaultCount => Interlocked.Read(ref _faultCount);
    public string? LastError => _lastError;
    public int NegotiatedFps { get; private set; }
    public bool IsCapturing => _loopback?.IsCapturing ?? false;
    public int ConfiguredFftSize => _fftSize;
    public float ConfiguredSensitivity => _sensitivity;
    public float ConfiguredBassBoost => _bassBoost;
    public (string EndpointName, long TotalPackets, int SampleRate, int Channels, string LastDiagnostic) GetLoopbackDiagnostics()
    {
        var lb = _loopback;
        if (lb is null) return (string.Empty, 0, 0, 0, "NotStarted");
        return (lb.ActiveEndpointName, lb.TotalPacketsCaptured, lb.SampleRate, lb.Channels, lb.LastDiagnostic);
    }

    public SharedAudioSpectrumService(
        PerformanceService? performanceService = null,
        Func<WasapiLoopbackService>? loopbackFactory = null)
    {
        _performanceService = performanceService;
        _loopbackFactory = loopbackFactory ?? (() => new WasapiLoopbackService());

        if (_performanceService is not null)
            _performanceService.PolicyChanged += OnPolicyChanged;
    }

    public void ConfigureBands(int compactBands, int expandedBands)
    {
        _compactBands = Math.Clamp(compactBands, 6, 10);
        _expandedBands = Math.Clamp(expandedBands, 12, 64);
        ReconfigureCapture();
    }

    public void ConfigureAnalyzerDsp(int fftSize, float sensitivity, float bassBoost, float? peakHoldDecay = null)
    {
        lock (_gate)
        {
            _fftSize = fftSize <= 512 ? 512 : fftSize >= 2048 ? 2048 : 1024;
            _sensitivity = Math.Clamp(sensitivity, 0.25f, 3.0f);
            _bassBoost = Math.Clamp(bassBoost, 0.5f, 2.5f);
            if (peakHoldDecay.HasValue)
                _peakHoldDecay = Math.Clamp(peakHoldDecay.Value, 0.005f, 0.25f);
            _loopback?.ConfigureAnalyzerDsp(_fftSize, _sensitivity, _bassBoost, _peakHoldDecay);
        }
    }

    public void NotifyExternalDeviceChanged(string reason)
    {
        _loopback?.NotifyExternalDeviceChanged(reason);
    }

    public IDisposable Subscribe(
        string subscriberId,
        Action<SpectrumFrame> handler,
        int desiredFps = 30)
    {
        if (_state == ServiceLifecycleState.Disposed)
            throw new ObjectDisposedException(nameof(SharedAudioSpectrumService));

        int clampedFps = desiredFps >= 60 ? 60 : desiredFps >= 30 ? 30 : 15;
        string key = $"{subscriberId}:{Guid.NewGuid():N}";
        _subscribers[key] = new VizSubscriber(subscriberId, handler, clampedFps);

        ReconfigureCapture();

        return new SubscriptionToken(() =>
        {
            _subscribers.TryRemove(key, out _);
            ReconfigureCapture();
        });
    }

    /// <summary>
    /// Dispatches a synthetic SpectrumFrame through the exact same fault-isolated fan-out pipeline
    /// for testing and Visualizer Studio previews.
    /// </summary>
    public void DispatchFrame(SpectrumFrame frame)
    {
        _lastActivityUtc = DateTime.UtcNow;
        // 60 FPS hot-path: direct zero-LINQ allocation fan-out over ConcurrentDictionary
        foreach (var kv in _subscribers)
        {
            var sub = kv.Value;
            FaultIsolator.RunSafe(sub.SubscriberId, () => sub.Handler(frame), RecordFault);
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            if (_paused || (_performanceService?.CurrentPolicy.ShouldPauseVisualizer ?? false))
            {
                _state = ServiceLifecycleState.Paused;
                return;
            }

            if (_loopback is null)
            {
                _loopback = _loopbackFactory();
                _loopback.FrameReady += DispatchFrame;
            }

            int fps = ComputeNegotiatedFps();
            NegotiatedFps = fps;
            _loopback.Configure(fps, _compactBands, Math.Min(24, _expandedBands));
            _loopback.ConfigureAnalyzerDsp(_fftSize, _sensitivity, _bassBoost, _peakHoldDecay);
            if (!_loopback.IsCapturing)
                _loopback.Start();

            _state = ServiceLifecycleState.Running;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            if (_loopback is { IsCapturing: true })
                _loopback.Stop();
            NegotiatedFps = 0;
            _state = ServiceLifecycleState.Stopped;
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            _paused = true;
            if (_loopback is { IsCapturing: true })
                _loopback.Stop();
            NegotiatedFps = 0;
            _state = ServiceLifecycleState.Paused;
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            _paused = false;
        }
        ReconfigureCapture();
    }

    public ServiceHealthSnapshot GetHealthSnapshot() => new(
        ServiceId, _state, _subscribers.Count, FaultCount, _lastError, _lastActivityUtc);

    private void OnPolicyChanged(PerformancePolicySnapshot policy)
    {
        if (policy.ShouldPauseVisualizer)
            Pause();
        else
            Resume();
    }

    private void ReconfigureCapture()
    {
        bool shouldPause = _paused || (_performanceService?.CurrentPolicy.ShouldPauseVisualizer ?? false);
        if (_subscribers.IsEmpty)
        {
            Stop();
            return;
        }
        if (shouldPause)
        {
            Pause();
            return;
        }

        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            int fps = ComputeNegotiatedFps();
            NegotiatedFps = fps;
            if (_loopback is null)
            {
                _loopback = _loopbackFactory();
                _loopback.FrameReady += DispatchFrame;
            }
            _loopback.Configure(fps, _compactBands, Math.Min(24, _expandedBands));
            if (!_loopback.IsCapturing)
                _loopback.Start();
            _state = ServiceLifecycleState.Running;
        }
    }

    private int ComputeNegotiatedFps()
    {
        int maxRequested = 15;
        foreach (var sub in _subscribers.Values)
        {
            if (sub.DesiredFps > maxRequested) maxRequested = sub.DesiredFps;
        }
        int cap = _performanceService?.CurrentPolicy.MaxVisualizerFps ?? 60;
        return Math.Min(maxRequested, cap);
    }

    private void RecordFault(string moduleId, Exception ex)
    {
        Interlocked.Increment(ref _faultCount);
        _lastError = $"{moduleId}: {ex.Message}";
    }

    public void Dispose()
    {
        if (_state == ServiceLifecycleState.Disposed) return;
        if (_performanceService is not null)
            _performanceService.PolicyChanged -= OnPolicyChanged;

        lock (_gate)
        {
            _state = ServiceLifecycleState.Disposed;
            _subscribers.Clear();
            if (_loopback is not null)
            {
                _loopback.FrameReady -= DispatchFrame;
                _loopback.Dispose();
                _loopback = null;
            }
        }
    }
}
