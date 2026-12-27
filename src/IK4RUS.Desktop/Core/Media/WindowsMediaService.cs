using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IK4RUS.Desktop.Core.Media;

/// <summary>
/// Real Windows GSMTC media session service.
/// Prioritizes YouTube Music > YouTube > Spotify > Chrome/Edge/Firefox > Media Player > other sessions.
/// Strictly read-only unless user triggers an explicit transport command (Play/Pause/Next/Previous/Seek).
/// Never fabricates metadata when no Windows session is active.
/// </summary>
public sealed class WindowsMediaService : IDisposable
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _pollGate = new(1, 1);

    private IntPtr _managerPtr;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private string? _userSelectedSessionKey;
    private string _cachedArtTrackKey = string.Empty;
    private string _cachedArtHash = string.Empty;
    private BitmapSource? _cachedArtBitmap;
    private Color? _cachedArtAccent;
    private MediaPlaybackSnapshot _current = MediaPlaybackSnapshot.Empty;
    private bool _isSuspended;
    private bool _disposed;

    public MediaPlaybackSnapshot Current => _current;
    public bool IsAvailable { get; private set; }
    public string AvailabilityNote { get; private set; } = "Not initialized";

    public event Action<MediaPlaybackSnapshot>? SnapshotChanged;

    public void Start()
    {
        if (_disposed || _loopTask is not null) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _loopTask = Task.Run(() => PollLoopAsync(ct), ct);
    }

    public void SetSuspended(bool suspended)
    {
        _isSuspended = suspended;
    }

    public void SelectSource(string? sessionKey)
    {
        lock (_sync)
        {
            _userSelectedSessionKey = string.IsNullOrWhiteSpace(sessionKey) ? null : sessionKey;
        }
        _ = RefreshOnceAsync();
    }

    public async Task<bool> TogglePlayPauseAsync()
    {
        var snap = _current;
        if (!snap.HasActiveSession || snap.IsMock) return false;
        if (snap.CanTogglePlayPause)
            return await ExecuteCommandAsync(snap.SessionKey, MediaCommand.TogglePlayPause).ConfigureAwait(false);
        if (snap.IsPlaying && snap.CanPause)
            return await ExecuteCommandAsync(snap.SessionKey, MediaCommand.Pause).ConfigureAwait(false);
        if (!snap.IsPlaying && snap.CanPlay)
            return await ExecuteCommandAsync(snap.SessionKey, MediaCommand.Play).ConfigureAwait(false);
        return false;
    }

    public Task<bool> NextTrackAsync()
    {
        var snap = _current;
        if (!snap.HasActiveSession || snap.IsMock || !snap.CanNext) return Task.FromResult(false);
        return ExecuteCommandAsync(snap.SessionKey, MediaCommand.Next);
    }

    public Task<bool> PreviousTrackAsync()
    {
        var snap = _current;
        if (!snap.HasActiveSession || snap.IsMock || !snap.CanPrevious) return Task.FromResult(false);
        return ExecuteCommandAsync(snap.SessionKey, MediaCommand.Previous);
    }

    public Task<bool> SeekAsync(TimeSpan position)
    {
        var snap = _current;
        if (!snap.HasActiveSession || snap.IsMock || !snap.CanSeek) return Task.FromResult(false);
        return ExecuteCommandAsync(snap.SessionKey, MediaCommand.Seek, position);
    }

    /// <summary>
    /// Strictly read-only one-shot probe against live Windows GSMTC (for integration testing & diagnostics).
    /// Never modifies any running user media session.
    /// </summary>
    public async Task<(bool ManagerAvailable, int SessionCount, MediaPlaybackSnapshot Snapshot, string Diagnostic)> ProbeReadOnlyAsync(CancellationToken ct = default)
    {
        IntPtr mgr = await EnsureManagerAsync(ct).ConfigureAwait(false);
        if (mgr == IntPtr.Zero)
        {
            return (false, 0, MediaPlaybackSnapshot.Empty, "GSMTC SessionManager unavailable in this session/context");
        }

        var snapshot = await ReadSnapshotInternalAsync(mgr, ct).ConfigureAwait(false);
        int count = snapshot.AvailableSources.Count;
        string diag = count > 0
            ? $"GSMTC active: {count} session(s) detected; top source={snapshot.SourceDisplayName}, state={snapshot.PlaybackState}"
            : "GSMTC active: 0 active Windows media sessions currently registered";
        return (true, count, snapshot, diag);
    }

    public async Task RefreshOnceAsync(CancellationToken ct = default)
    {
        if (_disposed) return;
        if (!await _pollGate.WaitAsync(0, ct).ConfigureAwait(false)) return;
        try
        {
            IntPtr mgr = await EnsureManagerAsync(ct).ConfigureAwait(false);
            if (mgr == IntPtr.Zero)
            {
                PublishSnapshot(MediaPlaybackSnapshot.Empty);
                return;
            }

            var next = await ReadSnapshotInternalAsync(mgr, ct).ConfigureAwait(false);
            PublishSnapshot(next);
        }
        catch (OperationCanceledException) { }
        catch
        {
            // Keep service resilient if Windows media service restarts
        }
        finally
        {
            _pollGate.Release();
        }
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (!_isSuspended)
            {
                await RefreshOnceAsync(ct).ConfigureAwait(false);
            }

            int delayMs = _isSuspended
                ? 2500
                : _current.IsPlaying ? 900 : _current.HasActiveSession ? 1600 : 2200;

            try
            {
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<IntPtr> EnsureManagerAsync(CancellationToken ct)
    {
        if (_managerPtr != IntPtr.Zero) return _managerPtr;
        IntPtr ptr = await WinRtGsmtcInterop.RequestSessionManagerAsync(ct).ConfigureAwait(false);
        if (ptr != IntPtr.Zero)
        {
            _managerPtr = ptr;
            IsAvailable = true;
            AvailabilityNote = "Windows GSMTC active";
        }
        else
        {
            IsAvailable = false;
            AvailabilityNote = "Windows GSMTC unavailable";
        }
        return _managerPtr;
    }

    private async Task<MediaPlaybackSnapshot> ReadSnapshotInternalAsync(IntPtr mgr, CancellationToken ct)
    {
        var rawSessions = await WinRtGsmtcInterop.ReadAllSessionsAsync(mgr, ct).ConfigureAwait(false);
        try
        {
            if (rawSessions.Count == 0)
            {
                ClearArtCache();
                return MediaPlaybackSnapshot.Empty;
            }

            string? preferredKey;
            lock (_sync) preferredKey = _userSelectedSessionKey;

            var classified = new List<(WinRtGsmtcInterop.RawSessionData Raw, string Display, int BasePriority, MediaSourceInfo Info)>(rawSessions.Count);
            foreach (var raw in rawSessions)
            {
                var (display, basePrio) = MediaSourceClassifier.Classify(raw.RawAppId, raw.Title, raw.Artist, raw.AlbumTitle);
                var info = new MediaSourceInfo(
                    SessionKey: raw.SessionKey,
                    RawAppId: raw.RawAppId,
                    DisplayName: display,
                    BasePriority: basePrio,
                    PlaybackState: raw.PlaybackState,
                    Title: raw.Title,
                    Artist: raw.Artist,
                    IsSelected: false);
                classified.Add((raw, display, basePrio, info));
            }

            // Pick active session: explicit user choice if still present, else highest effective priority (YouTube Music > YouTube > Spotify > Browsers > Media Player > Other, Playing boosted)
            var chosen = classified.FirstOrDefault(c =>
                !string.IsNullOrEmpty(preferredKey) &&
                string.Equals(c.Raw.SessionKey, preferredKey, StringComparison.OrdinalIgnoreCase));

            if (chosen.Raw is null)
            {
                if (!string.IsNullOrEmpty(preferredKey))
                {
                    lock (_sync) _userSelectedSessionKey = null;
                }

                chosen = classified
                    .OrderByDescending(c => c.Info.EffectivePriority)
                    .ThenByDescending(c => c.Raw.IsCurrentSystemSession)
                    .ThenByDescending(c => !string.IsNullOrWhiteSpace(c.Raw.Title))
                    .First();
            }

            var sources = classified
                .OrderByDescending(c => c.Info.EffectivePriority)
                .Select(c => c.Info with { IsSelected = string.Equals(c.Raw.SessionKey, chosen.Raw.SessionKey, StringComparison.OrdinalIgnoreCase) })
                .ToList();

            string trackKey = $"{chosen.Raw.SessionKey}|{chosen.Raw.Title}|{chosen.Raw.Artist}";
            BitmapSource? art = null;
            string artHash = string.Empty;
            Color? dominant = null;

            if (string.Equals(trackKey, _cachedArtTrackKey, StringComparison.Ordinal) && _cachedArtBitmap is not null)
            {
                art = _cachedArtBitmap;
                artHash = _cachedArtHash;
                dominant = _cachedArtAccent;
            }
            else if (chosen.Raw.ThumbnailRefPtr != IntPtr.Zero)
            {
                byte[]? bytes = await WinRtGsmtcInterop.ReadThumbnailBytesAsync(chosen.Raw.ThumbnailRefPtr, ct).ConfigureAwait(false);
                if (bytes is { Length: > 0 })
                {
                    artHash = AlbumArtProcessor.ComputeHash(bytes);
                    art = AlbumArtProcessor.DecodeFrozenBitmap(bytes, decodeWidth: 192);
                    dominant = AlbumArtProcessor.ExtractSubtleDominantColor(art);
                    _cachedArtTrackKey = trackKey;
                    _cachedArtHash = artHash;
                    _cachedArtBitmap = art;
                    _cachedArtAccent = dominant;
                }
                else
                {
                    ClearArtCache();
                }
            }
            else
            {
                ClearArtCache();
            }

            return new MediaPlaybackSnapshot(
                HasActiveSession: true,
                IsMock: false,
                SessionKey: chosen.Raw.SessionKey,
                RawSourceAppId: chosen.Raw.RawAppId,
                SourceDisplayName: chosen.Display,
                Title: chosen.Raw.Title,
                Artist: chosen.Raw.Artist,
                AlbumTitle: chosen.Raw.AlbumTitle,
                PlaybackState: chosen.Raw.PlaybackState,
                Position: chosen.Raw.Position,
                Duration: chosen.Raw.Duration,
                LastTimelineUpdateUtc: chosen.Raw.LastUpdatedUtc,
                CanPlay: chosen.Raw.CanPlay,
                CanPause: chosen.Raw.CanPause,
                CanTogglePlayPause: chosen.Raw.CanTogglePlayPause,
                CanNext: chosen.Raw.CanNext,
                CanPrevious: chosen.Raw.CanPrevious,
                CanSeek: chosen.Raw.CanSeek,
                AlbumArt: art,
                AlbumArtHash: artHash,
                DominantAccentColor: dominant,
                AvailableSources: sources);
        }
        finally
        {
            foreach (var r in rawSessions)
            {
                WinRtGsmtcInterop.SafeRelease(r.ThumbnailRefPtr);
            }
        }
    }

    private async Task<bool> ExecuteCommandAsync(string sessionKey, MediaCommand command, TimeSpan? seekPos = null)
    {
        if (_disposed) return false;
        IntPtr mgr = await EnsureManagerAsync(CancellationToken.None).ConfigureAwait(false);
        if (mgr == IntPtr.Zero) return false;

        bool ok = await WinRtGsmtcInterop.ExecuteSessionCommandAsync(mgr, sessionKey, command, seekPos).ConfigureAwait(false);
        if (ok)
        {
            await Task.Delay(120).ConfigureAwait(false);
            await RefreshOnceAsync().ConfigureAwait(false);
        }
        return ok;
    }

    private void PublishSnapshot(MediaPlaybackSnapshot next)
    {
        bool changed = !SnapshotsEquivalent(_current, next);
        _current = next;
        if (changed)
        {
            SnapshotChanged?.Invoke(next);
        }
    }

    private static bool SnapshotsEquivalent(MediaPlaybackSnapshot a, MediaPlaybackSnapshot b)
    {
        if (a.HasActiveSession != b.HasActiveSession) return false;
        if (!a.HasActiveSession) return true;
        return a.SessionKey == b.SessionKey &&
               a.Title == b.Title &&
               a.Artist == b.Artist &&
               a.PlaybackState == b.PlaybackState &&
               a.AlbumArtHash == b.AlbumArtHash &&
               a.AvailableSources.Count == b.AvailableSources.Count &&
               Math.Abs((a.Position - b.Position).TotalSeconds) < 0.8 &&
               Math.Abs((a.Duration - b.Duration).TotalSeconds) < 0.5 &&
               a.CanNext == b.CanNext &&
               a.CanPrevious == b.CanPrevious &&
               a.CanSeek == b.CanSeek &&
               a.SupportsAnyPlayPause == b.SupportsAnyPlayPause;
    }

    private void ClearArtCache()
    {
        _cachedArtTrackKey = string.Empty;
        _cachedArtHash = string.Empty;
        _cachedArtBitmap = null;
        _cachedArtAccent = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _cts?.Cancel(); } catch { }
        try { _loopTask?.Wait(500); } catch { }
        _cts?.Dispose();
        _pollGate.Dispose();
        WinRtGsmtcInterop.SafeRelease(_managerPtr);
        _managerPtr = IntPtr.Zero;
        ClearArtCache();
    }
}
