using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Shell.DynamicCore;

namespace IK4RUS.Desktop.Core.Audio;

public interface IAudioSessionBackend
{
    string CurrentEndpointId { get; }
    IReadOnlyList<AppAudioSessionInfo> GetSessions(bool loadIcons = false);
    bool SetSessionVolume(AppAudioSessionInfo session, int volumePercent);
    event Action<string>? EndpointChanged;
}

public sealed class CoreAudioSessionBackend : IAudioSessionBackend
{
    private readonly WindowsAudioControlService _audio;

    public string CurrentEndpointId => string.IsNullOrWhiteSpace(_audio.DefaultOutputId) ? "default" : _audio.DefaultOutputId;

    public event Action<string>? EndpointChanged;

    public CoreAudioSessionBackend(WindowsAudioControlService audio)
    {
        _audio = audio;
        _audio.DefaultRenderDeviceChanged += id => EndpointChanged?.Invoke(id);
    }

    public IReadOnlyList<AppAudioSessionInfo> GetSessions(bool loadIcons = false) =>
        _audio.GetAppAudioSessions(loadIcons);

    public bool SetSessionVolume(AppAudioSessionInfo session, int volumePercent) =>
        _audio.SetAppSessionVolume(session.ProcessId, session.IsSystemSounds, volumePercent, session.SessionInstanceId);
}

public sealed record AudioFocusConfig(
    bool Enabled = false,
    bool AutoDuckOnPriorityAudio = false,
    bool RememberAppVolumes = false,
    int DuckReductionPercent = 55,
    int MinDuckedVolumePercent = 8,
    float ActivePeakThreshold = 0.015f,
    int ReleaseHoldMs = 2500,
    bool ExcludeSystemSounds = true,
    IReadOnlyList<string>? PriorityApps = null,
    IReadOnlyList<string>? ExcludedApps = null);

public sealed record DuckedSessionRecord(
    string TrackingKey,
    string EndpointId,
    string SessionInstanceId,
    uint ProcessId,
    bool IsSystemSounds,
    string DisplayName,
    int OriginalVolumePercent,
    int AppliedDuckedVolumePercent);

public sealed record AudioFocusStatus(
    bool IsEnabled,
    bool IsManualDuckingActive,
    bool IsAutoDuckingActive,
    bool IsDuckingActive,
    string? ActiveTriggerApp,
    int DuckedSessionCount,
    int PreservedManualOverridesCount,
    string EndpointId,
    string DiagnosticSummary);

/// <summary>
/// Stage 2 Audio Focus Engine for IK4RUS Desktop V2.0.
/// Safety & honesty guarantees:
/// 1) Strictly DISABLED by default (opt-in only). Zero background polling when disabled.
/// 2) Never fabricates voice-call detection: auto-ducking triggers ONLY on real active CoreAudio
///    session state + IAudioMeterInformation peak level >= threshold from a selected priority app.
/// 3) Delta-safe restoration: restores ONLY sessions whose current volume still matches IK4RUS's own
///    applied ducked level (±1% tolerance). Subsequent manual user volume changes are NEVER overwritten.
/// 4) Handles multiple sessions per app (keyed by EndpointId + SessionInstanceId) and endpoint switches cleanly.
/// </summary>
public sealed class AudioFocusService : IIk4rusService
{
    private readonly IAudioSessionBackend _backend;
    private readonly NotificationService? _notifications;
    private readonly string _rememberedVolumesPath;
    private readonly object _gate = new();

    private readonly Dictionary<string, DuckedSessionRecord> _duckedSessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _rememberedVolumes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _appliedRememberedSessions = new(StringComparer.OrdinalIgnoreCase);

    private AudioFocusConfig _config = new();
    private HashSet<string> _priorityApps = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _excludedApps = new(StringComparer.OrdinalIgnoreCase);

    private bool _manualDuckingActive;
    private bool _autoDuckingActive;
    private string? _activeTriggerApp;
    private DateTime _lastTriggerSignalUtc = DateTime.MinValue;
    private int _preservedManualOverridesCount;
    private string _lastEndpointId = string.Empty;
    private Timer? _pollTimer;
    private bool _disposed;
    private ServiceLifecycleState _state = ServiceLifecycleState.Uninitialized;
    private long _faultCount;
    private string? _lastError;
    private DateTime? _lastActivityUtc;

    public string ServiceId => "AudioFocusService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => StatusChanged?.GetInvocationList().Length ?? 0;
    public long FaultCount => Interlocked.Read(ref _faultCount);
    public string? LastError => _lastError;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _state = ServiceLifecycleState.Running;
            if (_enableBackgroundPolling && _config.Enabled && (_config.AutoDuckOnPriorityAudio || _config.RememberAppVolumes))
                StartTimerLocked();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_disposed) return;
            StopTimerLocked();
            _state = ServiceLifecycleState.Stopped;
        }
    }

    public void Pause() => Stop();
    public void Resume() => Start();

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, _lastError, _lastActivityUtc);

    public AudioFocusConfig Config
    {
        get { lock (_gate) return _config; }
    }

    public IReadOnlyDictionary<string, int> RememberedVolumes
    {
        get { lock (_gate) return new Dictionary<string, int>(_rememberedVolumes, StringComparer.OrdinalIgnoreCase); }
    }

    public IReadOnlyList<DuckedSessionRecord> DuckedSessions
    {
        get { lock (_gate) return _duckedSessions.Values.ToList(); }
    }

    public event Action<AudioFocusStatus>? StatusChanged;

    public AudioFocusService(
        IAudioSessionBackend backend,
        string dataDirectory,
        NotificationService? notifications = null,
        bool enableBackgroundPolling = true)
    {
        _backend = backend;
        _notifications = notifications;
        _rememberedVolumesPath = Path.Combine(dataDirectory, "audio_focus_volumes.json");
        _lastEndpointId = _backend.CurrentEndpointId;
        _backend.EndpointChanged += OnEndpointChanged;
        _enableBackgroundPolling = enableBackgroundPolling;

        LoadRememberedVolumes();
    }

    private readonly bool _enableBackgroundPolling;

    public void Configure(AudioFocusConfig config)
    {
        AudioFocusStatus status;
        bool shouldRestore = false;

        lock (_gate)
        {
            if (_disposed) return;

            _config = config with
            {
                DuckReductionPercent = Math.Clamp(config.DuckReductionPercent, 10, 90),
                MinDuckedVolumePercent = Math.Clamp(config.MinDuckedVolumePercent, 0, 50),
                ActivePeakThreshold = Math.Clamp(config.ActivePeakThreshold, 0.001f, 0.5f),
                ReleaseHoldMs = Math.Clamp(config.ReleaseHoldMs, 0, 15000)
            };

            _priorityApps = new HashSet<string>(
                (_config.PriorityApps ?? []).Select(NormalizeAppKey).Where(s => !string.IsNullOrEmpty(s)),
                StringComparer.OrdinalIgnoreCase);
            _excludedApps = new HashSet<string>(
                (_config.ExcludedApps ?? []).Select(NormalizeAppKey).Where(s => !string.IsNullOrEmpty(s)),
                StringComparer.OrdinalIgnoreCase);

            if (!_config.Enabled)
            {
                _manualDuckingActive = false;
                _autoDuckingActive = false;
                _activeTriggerApp = null;
                shouldRestore = _duckedSessions.Count > 0;
                StopTimerLocked();
            }
            else if (_enableBackgroundPolling && (_config.AutoDuckOnPriorityAudio || _config.RememberAppVolumes))
            {
                StartTimerLocked();
            }
            else
            {
                StopTimerLocked();
            }
        }

        if (shouldRestore)
            RestoreAllDuckedSessions();

        status = GetStatus();
        StatusChanged?.Invoke(status);
    }

    public AudioFocusStatus SetManualDucking(bool active, DateTime? nowUtc = null)
    {
        lock (_gate)
        {
            if (_disposed) return GetStatusLocked();
            if (active && !_config.Enabled)
                return GetStatusLocked(); // Strictly opt-in: must be enabled first

            _manualDuckingActive = active;
        }

        var status = EvaluateOnce(nowUtc);
        if (active && status.IsDuckingActive)
        {
            _notifications?.Publish(
                $"Audio Focus · -{_config.DuckReductionPercent}% ({status.DuckedSessionCount})",
                CoreNotificationKind.General,
                CoreNotificationPriority.Normal,
                ServiceId);
        }
        else if (!active && !status.IsDuckingActive)
        {
            _notifications?.Publish(
                "Audio Focus · Sesler geri yüklendi",
                CoreNotificationKind.General,
                CoreNotificationPriority.Low,
                ServiceId);
        }
        return status;
    }

    public AudioFocusStatus ToggleManualDucking(DateTime? nowUtc = null)
    {
        bool next;
        lock (_gate) next = !_manualDuckingActive;
        return SetManualDucking(next, nowUtc);
    }

    public void RememberAppVolume(string appNameOrExe, int volumePercent)
    {
        string key = NormalizeAppKey(appNameOrExe);
        if (string.IsNullOrEmpty(key)) return;
        int clamped = Math.Clamp(volumePercent, 0, 100);
        lock (_gate)
        {
            _rememberedVolumes[key] = clamped;
            SaveRememberedVolumesLocked();
        }
    }

    public bool ForgetAppVolume(string appNameOrExe)
    {
        string key = NormalizeAppKey(appNameOrExe);
        if (string.IsNullOrEmpty(key)) return false;
        lock (_gate)
        {
            bool removed = _rememberedVolumes.Remove(key);
            if (removed) SaveRememberedVolumesLocked();
            return removed;
        }
    }

    /// <summary>
    /// Deterministic single evaluation tick (called by background timer when enabled, or directly in unit tests).
    /// Applies remembered per-app volumes (once per new session), evaluates real active priority-app audio peak signals,
    /// applies delta-tracked ducking, and restores ONLY IK4RUS's own applied reductions when signal ends.
    /// </summary>
    public AudioFocusStatus EvaluateOnce(DateTime? nowUtc = null)
    {
        DateTime now = nowUtc ?? DateTime.UtcNow;
        IReadOnlyList<AppAudioSessionInfo> sessions;
        string endpointId;

        lock (_gate)
        {
            if (_disposed) return GetStatusLocked();
            if (!_config.Enabled)
                return GetStatusLocked();
            endpointId = _backend.CurrentEndpointId;
        }

        sessions = _backend.GetSessions(loadIcons: false);
        AudioFocusStatus status;

        lock (_gate)
        {
            if (!string.Equals(_lastEndpointId, endpointId, StringComparison.OrdinalIgnoreCase))
            {
                _lastEndpointId = endpointId;
                // Endpoint changed: clear stale records from previous endpoint so we don't misapply across endpoints
                PruneStaleEndpointRecordsLocked(endpointId);
            }

            // 1. Apply remembered volumes once per unseen session instance (never fights manual user adjustments)
            if (_config.RememberAppVolumes && _rememberedVolumes.Count > 0)
            {
                foreach (var s in sessions)
                {
                    if (s.IsSystemSounds) continue;
                    string trackKey = BuildTrackingKey(endpointId, s.SessionInstanceId);
                    if (_appliedRememberedSessions.Contains(trackKey)) continue;
                    string appKey = NormalizeSessionAppKey(s);
                    if (_rememberedVolumes.TryGetValue(appKey, out int rememberedPct))
                    {
                        _appliedRememberedSessions.Add(trackKey);
                        if (s.VolumePercent != rememberedPct)
                        {
                            _backend.SetSessionVolume(s, rememberedPct);
                        }
                    }
                }
            }

            // 2. Detect real non-fabricated active priority app signal (Active state + unmuted + IAudioMeterInformation peak >= threshold)
            string? triggerApp = null;
            if (_config.AutoDuckOnPriorityAudio && _priorityApps.Count > 0)
            {
                foreach (var s in sessions)
                {
                    if (!s.IsActive || s.IsMuted) continue;
                    if (s.PeakLevel < _config.ActivePeakThreshold) continue;
                    string appKey = NormalizeSessionAppKey(s);
                    if (_priorityApps.Contains(appKey))
                    {
                        triggerApp = s.DisplayName;
                        break;
                    }
                }

                if (triggerApp is not null)
                {
                    _lastTriggerSignalUtc = now;
                    _activeTriggerApp = triggerApp;
                    _autoDuckingActive = true;
                }
                else if (_autoDuckingActive)
                {
                    double elapsedMs = (now - _lastTriggerSignalUtc).TotalMilliseconds;
                    if (elapsedMs >= _config.ReleaseHoldMs)
                    {
                        _autoDuckingActive = false;
                        _activeTriggerApp = null;
                    }
                }
            }
            else
            {
                _autoDuckingActive = false;
                _activeTriggerApp = null;
            }

            bool shouldDuck = _manualDuckingActive || _autoDuckingActive;
            if (shouldDuck)
            {
                ApplyDuckingLocked(endpointId, sessions);
            }
            else if (_duckedSessions.Count > 0)
            {
                RestoreDuckedSessionsLocked(endpointId, sessions);
            }

            status = GetStatusLocked();
            _lastActivityUtc = now;
        }

        StatusChanged?.Invoke(status);
        return status;
    }

    public int RestoreAllDuckedSessions()
    {
        var sessions = _backend.GetSessions(loadIcons: false);
        string endpointId = _backend.CurrentEndpointId;
        int restored;
        AudioFocusStatus status;
        lock (_gate)
        {
            _manualDuckingActive = false;
            _autoDuckingActive = false;
            _activeTriggerApp = null;
            restored = RestoreDuckedSessionsLocked(endpointId, sessions);
            status = GetStatusLocked();
            _lastActivityUtc = DateTime.UtcNow;
        }
        StatusChanged?.Invoke(status);
        return restored;
    }

    public AudioFocusStatus GetStatus()
    {
        lock (_gate) return GetStatusLocked();
    }

    private void ApplyDuckingLocked(string endpointId, IReadOnlyList<AppAudioSessionInfo> sessions)
    {
        var liveKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var s in sessions)
        {
            string trackKey = BuildTrackingKey(endpointId, s.SessionInstanceId);
            liveKeys.Add(trackKey);

            if (s.IsSystemSounds && _config.ExcludeSystemSounds) continue;
            string appKey = NormalizeSessionAppKey(s);
            if (_excludedApps.Contains(appKey)) continue;
            if (_autoDuckingActive && _priorityApps.Contains(appKey)) continue;
            if (_duckedSessions.ContainsKey(trackKey)) continue; // Already ducked; do not compound-duck!

            int original = s.VolumePercent;
            int target = Math.Max(
                _config.MinDuckedVolumePercent,
                (int)Math.Round(original * (1.0 - _config.DuckReductionPercent / 100.0)));

            if (target >= original) continue;

            if (_backend.SetSessionVolume(s, target))
            {
                _duckedSessions[trackKey] = new DuckedSessionRecord(
                    trackKey,
                    endpointId,
                    s.SessionInstanceId,
                    s.ProcessId,
                    s.IsSystemSounds,
                    s.DisplayName,
                    original,
                    target);
            }
        }

        // Remove records for sessions that closed while ducked
        foreach (string key in _duckedSessions.Keys.Where(k => k.StartsWith(endpointId + "|", StringComparison.OrdinalIgnoreCase) && !liveKeys.Contains(k)).ToList())
        {
            _duckedSessions.Remove(key);
        }
    }

    private int RestoreDuckedSessionsLocked(string endpointId, IReadOnlyList<AppAudioSessionInfo> sessions)
    {
        var byKey = sessions.ToDictionary(s => BuildTrackingKey(endpointId, s.SessionInstanceId), StringComparer.OrdinalIgnoreCase);
        int restored = 0;

        foreach (var kv in _duckedSessions.ToList())
        {
            var rec = kv.Value;
            if (!string.Equals(rec.EndpointId, endpointId, StringComparison.OrdinalIgnoreCase))
            {
                _duckedSessions.Remove(kv.Key);
                continue;
            }

            if (byKey.TryGetValue(kv.Key, out var live))
            {
                // CRITICAL SAFETY INVARIANT: Only restore if session is still at our applied ducked volume (±1% tolerance).
                // If the user manually changed volume while ducked, NEVER overwrite their manual choice!
                if (Math.Abs(live.VolumePercent - rec.AppliedDuckedVolumePercent) <= 1)
                {
                    if (_backend.SetSessionVolume(live, rec.OriginalVolumePercent))
                        restored++;
                }
                else
                {
                    _preservedManualOverridesCount++;
                }
            }

            _duckedSessions.Remove(kv.Key);
        }

        return restored;
    }

    private void PruneStaleEndpointRecordsLocked(string currentEndpointId)
    {
        foreach (string key in _duckedSessions.Keys.Where(k => !k.StartsWith(currentEndpointId + "|", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _duckedSessions.Remove(key);
        }
    }

    private void OnEndpointChanged(string newEndpointId)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _lastEndpointId = newEndpointId;
            PruneStaleEndpointRecordsLocked(newEndpointId);
        }
        if (_config.Enabled)
        {
            try { EvaluateOnce(); } catch { }
        }
    }

    private void StartTimerLocked()
    {
        _pollTimer ??= new Timer(_ =>
        {
            try { EvaluateOnce(); }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                Interlocked.Increment(ref _faultCount);
            }
        }, null, 600, 600);
    }

    private void StopTimerLocked()
    {
        _pollTimer?.Dispose();
        _pollTimer = null;
    }

    private AudioFocusStatus GetStatusLocked()
    {
        bool ducking = _manualDuckingActive || _autoDuckingActive;
        string summary = !_config.Enabled
            ? "Disabled (opt-in)"
            : ducking
                ? (_manualDuckingActive
                    ? $"Manual ducking active (-{_config.DuckReductionPercent}%, {_duckedSessions.Count} session(s))"
                    : $"Auto ducking on active audio signal from {_activeTriggerApp} (-{_config.DuckReductionPercent}%, {_duckedSessions.Count} session(s))")
                : (_config.AutoDuckOnPriorityAudio
                    ? $"Armed · waiting for real active audio signal ({_priorityApps.Count} priority app(s))"
                    : "Enabled (manual mode)");

        return new AudioFocusStatus(
            IsEnabled: _config.Enabled,
            IsManualDuckingActive: _manualDuckingActive,
            IsAutoDuckingActive: _autoDuckingActive,
            IsDuckingActive: ducking,
            ActiveTriggerApp: _activeTriggerApp,
            DuckedSessionCount: _duckedSessions.Count,
            PreservedManualOverridesCount: _preservedManualOverridesCount,
            EndpointId: _lastEndpointId,
            DiagnosticSummary: summary);
    }

    public static string NormalizeAppKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        if (s.Contains('\\') || s.Contains('/'))
            s = Path.GetFileName(s);
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            s = s[..^4];
        // Strip disambiguation suffix " #2" from multi-session display names
        int hashIdx = s.IndexOf(" #", StringComparison.Ordinal);
        if (hashIdx > 0) s = s[..hashIdx];
        return s.Trim().ToLowerInvariant();
    }

    private static string NormalizeSessionAppKey(AppAudioSessionInfo session) =>
        !string.IsNullOrWhiteSpace(session.ExecutablePath)
            ? NormalizeAppKey(session.ExecutablePath)
            : NormalizeAppKey(session.DisplayName);

    private static string BuildTrackingKey(string endpointId, string sessionInstanceId) =>
        $"{endpointId}|{sessionInstanceId}";

    private void LoadRememberedVolumes()
    {
        try
        {
            if (!File.Exists(_rememberedVolumesPath)) return;
            var dict = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(_rememberedVolumesPath));
            if (dict is null) return;
            foreach (var kv in dict)
            {
                string key = NormalizeAppKey(kv.Key);
                if (!string.IsNullOrEmpty(key))
                    _rememberedVolumes[key] = Math.Clamp(kv.Value, 0, 100);
            }
        }
        catch { }
    }

    private void SaveRememberedVolumesLocked()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_rememberedVolumesPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = _rememberedVolumesPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_rememberedVolumes, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _rememberedVolumesPath, overwrite: true);
        }
        catch { }
    }

    public void Dispose()
    {
        bool hadDucked;
        lock (_gate)
        {
            if (_disposed) return;
            StopTimerLocked();
            hadDucked = _duckedSessions.Count > 0;
        }

        if (hadDucked)
        {
            try { RestoreAllDuckedSessions(); } catch { }
        }

        lock (_gate)
        {
            _disposed = true;
            _state = ServiceLifecycleState.Disposed;
            _backend.EndpointChanged -= OnEndpointChanged;
        }
    }
}
