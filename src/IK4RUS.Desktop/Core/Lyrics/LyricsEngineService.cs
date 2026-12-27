using System.Collections.Concurrent;
using System.IO;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Lyrics;

/// <summary>
/// Centralized, lazy-initialized Lyrics Engine for IK4RUS Desktop V2.0.
/// Feeds Dynamic Core, Lyrics Widget, and Album-Palette Lyrics Overlay from a single shared subscription
/// to MediaSessionService (real GSMTC metadata + timeline).
/// Guarantees:
/// - Opt-in online LRCLIB lookup (strictly OFF by default; zero unsolicited network calls).
/// - Cancels stale track requests atomically when tracks switch rapidly.
/// - Real position/pause/resume/seek sync with manual global + per-track offset support.
/// - Manual .lrc file import &amp; bounded local disk/memory cache.
/// - Zero fabricated lines; honest NotFound / OptInDisabled / Instrumental / Error reporting.
/// </summary>
public sealed class LyricsEngineService : IIk4rusService
{
    private readonly object _gate = new();
    private readonly MediaSessionService _mediaService;
    private readonly LyricsCacheStore _cache;
    private readonly ILrclibClient _lrclibClient;
    private readonly bool _ownsClient;
    private readonly ConcurrentDictionary<string, Action<LyricsStateSnapshot>> _subscribers = new(StringComparer.Ordinal);

    private IDisposable? _mediaSub;
    private CancellationTokenSource? _activeFetchCts;
    private long _requestGeneration;
    private MediaPlaybackSnapshot _latestMedia = MediaPlaybackSnapshot.Empty;
    private LyricsStateSnapshot _currentState = LyricsStateSnapshot.Empty();
    private string _activeCacheKey = string.Empty;
    private bool _onlineLookupEnabled;
    private int _globalOffsetMs;
    private ServiceLifecycleState _state = ServiceLifecycleState.Uninitialized;
    private long _faultCount;
    private string? _lastError;
    private DateTime? _lastActivityUtc;

    public string ServiceId => "LyricsEngineService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => _subscribers.Count;
    public long FaultCount => Interlocked.Read(ref _faultCount);
    public string? LastError => _lastError;
    public LyricsStateSnapshot Current => _currentState;
    public LyricsCacheStore Cache => _cache;
    public bool IsOnlineLookupEnabled => _onlineLookupEnabled;
    public int GlobalOffsetMs => _globalOffsetMs;

    public LyricsEngineService(
        MediaSessionService mediaService,
        string dataDirectory,
        ILrclibClient? lrclibClient = null,
        int maxDiskCacheEntries = LyricsCacheStore.DefaultMaxDiskEntries)
    {
        _mediaService = mediaService;
        _cache = new LyricsCacheStore(dataDirectory, maxDiskCacheEntries);
        _lrclibClient = lrclibClient ?? new LrclibClient();
        _ownsClient = lrclibClient is null;
    }

    public void Configure(bool enableOnlineLookup, int globalOffsetMs, int maxCacheEntries = LyricsCacheStore.DefaultMaxDiskEntries)
    {
        bool onlineChanged;
        lock (_gate)
        {
            onlineChanged = _onlineLookupEnabled != enableOnlineLookup;
            _onlineLookupEnabled = enableOnlineLookup;
            _globalOffsetMs = Math.Clamp(globalOffsetMs, -15_000, 15_000);
            _cache.ConfigureMaxDiskEntries(maxCacheEntries);
        }

        if (onlineChanged && enableOnlineLookup && _latestMedia.HasActiveSession)
        {
            _ = TriggerLookupForCurrentTrackAsync(forceRefresh: true);
        }
        else
        {
            RefreshPosition(DateTime.UtcNow, forceEmit: true);
        }
    }

    public IDisposable Subscribe(string subscriberId, Action<LyricsStateSnapshot> handler, bool emitImmediately = true)
    {
        if (_state == ServiceLifecycleState.Disposed)
            throw new ObjectDisposedException(nameof(LyricsEngineService));

        string key = $"{subscriberId}:{Guid.NewGuid():N}";
        _subscribers[key] = handler;

        if (_state is ServiceLifecycleState.Uninitialized or ServiceLifecycleState.Stopped)
            Start();

        if (emitImmediately)
            FaultIsolator.RunSafe(subscriberId, () => handler(_currentState), RecordFault);

        return new SubscriptionToken(() =>
        {
            _subscribers.TryRemove(key, out _);
            if (_subscribers.IsEmpty)
                Stop();
        });
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_state is ServiceLifecycleState.Running or ServiceLifecycleState.Disposed) return;
            _state = ServiceLifecycleState.Running;
            _mediaSub ??= _mediaService.Subscribe("lyrics-engine", OnMediaSnapshotUpdated, emitLatestImmediately: true);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? oldCts;
        IDisposable? oldSub;
        lock (_gate)
        {
            if (_state is ServiceLifecycleState.Stopped or ServiceLifecycleState.Disposed) return;
            _state = ServiceLifecycleState.Stopped;
            oldCts = _activeFetchCts;
            _activeFetchCts = null;
            oldSub = _mediaSub;
            _mediaSub = null;
        }
        oldCts?.Cancel();
        oldCts?.Dispose();
        oldSub?.Dispose();
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Running)
                _state = ServiceLifecycleState.Paused;
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Paused)
                _state = ServiceLifecycleState.Running;
        }
        RefreshPosition(DateTime.UtcNow, forceEmit: true);
    }

    /// <summary>
    /// Updates active lyric line based on current real playback position (handles playing, paused, and seek).
    /// Call from a lightweight 200-250ms UI tick only while a lyrics surface is visible and playing.
    /// </summary>
    public LyricsStateSnapshot RefreshPosition(DateTime? utcNow = null, bool forceEmit = false)
    {
        LyricsStateSnapshot? nextToEmit = null;
        lock (_gate)
        {
            if (!_currentState.HasTrack)
            {
                if (forceEmit)
                {
                    _currentState = LyricsStateSnapshot.Empty(_onlineLookupEnabled, _globalOffsetMs);
                    nextToEmit = _currentState;
                }
            }
            else
            {
                var doc = _currentState.Document;
                int perTrack = _cache.GetPerTrackOffsetMs(_currentState.CacheKey);
                int totalOffset = doc.EmbeddedOffsetMs + _globalOffsetMs + perTrack;
                int newIdx = -1;
                string prevLine = string.Empty;
                string currLine = string.Empty;
                string nextLine = string.Empty;

                if (doc.HasSyncedLines)
                {
                    TimeSpan pos = _latestMedia.GetEstimatedPosition(utcNow ?? DateTime.UtcNow);
                    newIdx = doc.FindActiveLineIndex(pos, totalOffset);
                    if (newIdx >= 0 && newIdx < doc.SyncedLines.Count)
                    {
                        currLine = doc.SyncedLines[newIdx].Text;
                        if (newIdx > 0) prevLine = doc.SyncedLines[newIdx - 1].Text;
                        if (newIdx + 1 < doc.SyncedLines.Count) nextLine = doc.SyncedLines[newIdx + 1].Text;
                    }
                    else if (doc.SyncedLines.Count > 0)
                    {
                        nextLine = doc.SyncedLines[0].Text;
                    }
                }

                bool changed = forceEmit ||
                               newIdx != _currentState.ActiveLineIndex ||
                               perTrack != _currentState.PerTrackOffsetMs ||
                               _globalOffsetMs != _currentState.GlobalOffsetMs ||
                               _onlineLookupEnabled != _currentState.IsOnlineLookupEnabled ||
                               !string.Equals(currLine, _currentState.CurrentLineText, StringComparison.Ordinal);

                if (changed)
                {
                    _currentState = _currentState with
                    {
                        ActiveLineIndex = newIdx,
                        PreviousLineText = prevLine,
                        CurrentLineText = currLine,
                        NextLineText = nextLine,
                        GlobalOffsetMs = _globalOffsetMs,
                        PerTrackOffsetMs = perTrack,
                        IsOnlineLookupEnabled = _onlineLookupEnabled
                    };
                    nextToEmit = _currentState;
                }
            }
        }

        if (nextToEmit is not null) FanOut(nextToEmit);
        return _currentState;
    }

    public void AdjustPerTrackOffsetMs(int deltaMs)
    {
        string key;
        int nextOffset;
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(_activeCacheKey)) return;
            key = _activeCacheKey;
            nextOffset = Math.Clamp(_cache.GetPerTrackOffsetMs(key) + deltaMs, -15_000, 15_000);
        }
        _cache.SetPerTrackOffsetMs(key, nextOffset);
        RefreshPosition(DateTime.UtcNow, forceEmit: true);
    }

    public void ResetPerTrackOffset()
    {
        string key;
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(_activeCacheKey)) return;
            key = _activeCacheKey;
        }
        _cache.SetPerTrackOffsetMs(key, 0);
        RefreshPosition(DateTime.UtcNow, forceEmit: true);
    }

    /// <summary>
    /// Explicitly imports a user-provided local .lrc file for the active track (or specified query).
    /// Persists as a manual local override and immediately syncs all 3 UI surfaces.
    /// </summary>
    public (bool Success, string Message) ImportManualLrcFile(string filePath, LyricsTrackQuery? explicitTarget = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return (false, "LRC dosyası bulunamadı");

        try
        {
            var fi = new FileInfo(filePath);
            if (fi.Length == 0 || fi.Length > LrcParser.MaxLrcBytes)
                return (false, "LRC dosyası boş veya boyut sınırını aşıyor (512 KB)");

            string content = File.ReadAllText(filePath);
            return ImportManualLrcContent(content, Path.GetFileName(filePath), explicitTarget);
        }
        catch (Exception ex)
        {
            return (false, $"LRC okunamadı: {ex.Message}");
        }
    }

    public (bool Success, string Message) ImportManualLrcContent(string lrcContent, string sourceLabel = "Manual .lrc", LyricsTrackQuery? explicitTarget = null)
    {
        var parsed = LrcParser.Parse(lrcContent);
        var plainFallback = parsed.Lines.Count == 0 ? LrcParser.ParsePlainLines(lrcContent) : [];
        if (parsed.Lines.Count == 0 && plainFallback.Count == 0)
            return (false, "Geçerli şarkı sözü satırı bulunamadı");

        LyricsTrackQuery target;
        lock (_gate)
        {
            target = explicitTarget ?? new LyricsTrackQuery(
                _latestMedia.TrackKey,
                _latestMedia.HasActiveSession ? _latestMedia.Title : (parsed.TagTitle ?? "Imported Track"),
                _latestMedia.HasActiveSession ? _latestMedia.Artist : (parsed.TagArtist ?? string.Empty),
                _latestMedia.HasActiveSession ? _latestMedia.AlbumTitle : (parsed.TagAlbum ?? string.Empty),
                _latestMedia.HasDuration ? (int)Math.Round(_latestMedia.Duration.TotalSeconds) : 0);
        }

        string cacheKey = target.NormalizedCacheKey;
        var doc = new LyricsDocument(
            CacheKey: cacheKey,
            Title: target.Title,
            Artist: target.Artist,
            Album: target.Album,
            DurationSeconds: target.DurationSeconds,
            Source: LyricsSourceKind.ManualLrc,
            IsInstrumental: false,
            SyncedLines: parsed.Lines,
            PlainLines: plainFallback,
            EmbeddedOffsetMs: parsed.OffsetMs,
            FetchedUtc: DateTime.UtcNow,
            SourceLabel: sourceLabel);

        _cache.PutManualOverride(doc);

        LyricsStateSnapshot toEmit;
        lock (_gate)
        {
            _activeCacheKey = cacheKey;
            _currentState = new LyricsStateSnapshot(
                HasTrack: true,
                TrackKey: target.TrackKey,
                CacheKey: cacheKey,
                Title: target.Title,
                Artist: target.Artist,
                Album: target.Album,
                DurationSeconds: target.DurationSeconds,
                Status: doc.HasSyncedLines ? LyricsStatusCode.ReadySynced : LyricsStatusCode.ReadyPlain,
                Document: doc,
                ActiveLineIndex: -1,
                PreviousLineText: string.Empty,
                CurrentLineText: string.Empty,
                NextLineText: doc.HasSyncedLines ? doc.SyncedLines[0].Text : string.Empty,
                GlobalOffsetMs: _globalOffsetMs,
                PerTrackOffsetMs: _cache.GetPerTrackOffsetMs(cacheKey),
                IsOnlineLookupEnabled: _onlineLookupEnabled,
                ErrorDetail: null);
            toEmit = _currentState;
        }

        FanOut(toEmit);
        RefreshPosition(DateTime.UtcNow, forceEmit: true);
        return (true, doc.HasSyncedLines
            ? $"İçe aktarıldı ({doc.SyncedLines.Count} senkron satır)"
            : $"Düz metin içe aktarıldı ({doc.PlainLines.Count} satır)");
    }

    public Task TriggerLookupForCurrentTrackAsync(bool forceRefresh = false)
    {
        MediaPlaybackSnapshot media;
        lock (_gate) media = _latestMedia;
        if (!media.HasActiveSession) return Task.CompletedTask;
        return StartTrackLookupAsync(media, forceRefresh);
    }

    private void OnMediaSnapshotUpdated(MediaPlaybackSnapshot snap)
    {
        bool trackChanged;
        lock (_gate)
        {
            string newCacheKey = snap.HasActiveSession
                ? LyricsTrackQuery.BuildCacheKey(snap.Title, snap.Artist, snap.AlbumTitle, (int)Math.Round(snap.Duration.TotalSeconds))
                : string.Empty;
            trackChanged = !string.Equals(newCacheKey, _activeCacheKey, StringComparison.OrdinalIgnoreCase);
            _latestMedia = snap;
        }

        if (!snap.HasActiveSession)
        {
            CancelActiveFetch();
            LyricsStateSnapshot empty;
            lock (_gate)
            {
                _activeCacheKey = string.Empty;
                _currentState = LyricsStateSnapshot.Empty(_onlineLookupEnabled, _globalOffsetMs);
                empty = _currentState;
            }
            FanOut(empty);
            return;
        }

        if (trackChanged)
        {
            _ = StartTrackLookupAsync(snap, forceRefresh: false);
        }
        else
        {
            // Timeline update (seek / play / pause) on same track -> instant sync without refetch
            RefreshPosition(DateTime.UtcNow, forceEmit: false);
        }
    }

    private async Task StartTrackLookupAsync(MediaPlaybackSnapshot snap, bool forceRefresh)
    {
        int durationSec = snap.HasDuration ? (int)Math.Round(snap.Duration.TotalSeconds) : 0;
        var query = new LyricsTrackQuery(snap.TrackKey, snap.Title, snap.Artist, snap.AlbumTitle, durationSec);
        string cacheKey = query.NormalizedCacheKey;

        long myGen;
        CancellationTokenSource myCts;
        CancellationTokenSource? prevCts;

        lock (_gate)
        {
            myGen = ++_requestGeneration;
            prevCts = _activeFetchCts;
            myCts = new CancellationTokenSource();
            _activeFetchCts = myCts;
            _activeCacheKey = cacheKey;
            _lastActivityUtc = DateTime.UtcNow;
        }

        prevCts?.Cancel();
        prevCts?.Dispose();

        // 1) Check manual override / bounded local cache first (zero network I/O)
        if (!forceRefresh && _cache.TryGet(cacheKey, out var cachedDoc) && cachedDoc is not null)
        {
            ApplyLoadedDocument(myGen, query, cachedDoc);
            return;
        }

        // 2) Metadata validation
        if (!LrclibClient.ValidateMetadata(query, out string? invalidReason))
        {
            ApplyStatus(myGen, query, LyricsStatusCode.InvalidMetadata, invalidReason);
            return;
        }

        // 3) Strict opt-in gate: never touch network unless user enabled LRCLIB
        bool onlineEnabled;
        lock (_gate) onlineEnabled = _onlineLookupEnabled;
        if (!onlineEnabled)
        {
            ApplyStatus(myGen, query, LyricsStatusCode.OptInDisabled, null);
            return;
        }

        // 4) Emit Loading state & execute cancellable LRCLIB request
        ApplyStatus(myGen, query, LyricsStatusCode.Loading, null);

        var result = await _lrclibClient.FetchAsync(query, myCts.Token).ConfigureAwait(false);

        // Stale request guard: discard if a newer track arrived while awaiting HTTP
        lock (_gate)
        {
            if (myGen != _requestGeneration || myCts.IsCancellationRequested)
                return;
        }

        if (result.Found && result.Document is not null)
        {
            _cache.PutCache(result.Document);
            ApplyLoadedDocument(myGen, query, result.Document);
        }
        else
        {
            ApplyStatus(myGen, query, result.Status, result.ErrorDetail);
        }
    }

    private void ApplyLoadedDocument(long generation, LyricsTrackQuery query, LyricsDocument doc)
    {
        LyricsStateSnapshot? toEmit = null;
        lock (_gate)
        {
            if (generation != _requestGeneration) return;
            var status = doc.IsInstrumental
                ? LyricsStatusCode.Instrumental
                : (doc.HasSyncedLines ? LyricsStatusCode.ReadySynced : LyricsStatusCode.ReadyPlain);

            _currentState = new LyricsStateSnapshot(
                HasTrack: true,
                TrackKey: query.TrackKey,
                CacheKey: query.NormalizedCacheKey,
                Title: query.Title,
                Artist: query.Artist,
                Album: query.Album,
                DurationSeconds: query.DurationSeconds,
                Status: status,
                Document: doc,
                ActiveLineIndex: -1,
                PreviousLineText: string.Empty,
                CurrentLineText: string.Empty,
                NextLineText: doc.HasSyncedLines ? doc.SyncedLines[0].Text : string.Empty,
                GlobalOffsetMs: _globalOffsetMs,
                PerTrackOffsetMs: _cache.GetPerTrackOffsetMs(query.NormalizedCacheKey),
                IsOnlineLookupEnabled: _onlineLookupEnabled,
                ErrorDetail: null);
            toEmit = _currentState;
        }

        if (toEmit is not null)
        {
            FanOut(toEmit);
            RefreshPosition(DateTime.UtcNow, forceEmit: true);
        }
    }

    private void ApplyStatus(long generation, LyricsTrackQuery query, LyricsStatusCode status, string? detail)
    {
        LyricsStateSnapshot? toEmit = null;
        lock (_gate)
        {
            if (generation != _requestGeneration) return;
            _currentState = new LyricsStateSnapshot(
                HasTrack: true,
                TrackKey: query.TrackKey,
                CacheKey: query.NormalizedCacheKey,
                Title: query.Title,
                Artist: query.Artist,
                Album: query.Album,
                DurationSeconds: query.DurationSeconds,
                Status: status,
                Document: LyricsDocument.Empty(query.NormalizedCacheKey),
                ActiveLineIndex: -1,
                PreviousLineText: string.Empty,
                CurrentLineText: string.Empty,
                NextLineText: string.Empty,
                GlobalOffsetMs: _globalOffsetMs,
                PerTrackOffsetMs: _cache.GetPerTrackOffsetMs(query.NormalizedCacheKey),
                IsOnlineLookupEnabled: _onlineLookupEnabled,
                ErrorDetail: detail);
            toEmit = _currentState;
        }

        if (toEmit is not null) FanOut(toEmit);
    }

    private void CancelActiveFetch()
    {
        CancellationTokenSource? old;
        lock (_gate)
        {
            _requestGeneration++;
            old = _activeFetchCts;
            _activeFetchCts = null;
        }
        old?.Cancel();
        old?.Dispose();
    }

    private void FanOut(LyricsStateSnapshot snapshot)
    {
        foreach (var kv in _subscribers)
        {
            FaultIsolator.RunSafe(kv.Key, () => kv.Value(snapshot), RecordFault);
        }
    }

    private void RecordFault(string source, Exception ex)
    {
        Interlocked.Increment(ref _faultCount);
        _lastError = $"{source}: {ex.Message}";
    }

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, _lastError, _lastActivityUtc);

    public void Dispose()
    {
        Stop();
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            _state = ServiceLifecycleState.Disposed;
        }
        _subscribers.Clear();
        if (_ownsClient) _lrclibClient.Dispose();
    }
}
