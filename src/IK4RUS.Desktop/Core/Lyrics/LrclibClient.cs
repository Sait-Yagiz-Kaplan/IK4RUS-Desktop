using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Core.Lyrics;

public sealed record LrclibLookupResult(
    bool Found,
    LyricsStatusCode Status,
    LyricsDocument? Document,
    string? ErrorDetail);

public interface ILrclibClient : IDisposable
{
    Task<LrclibLookupResult> FetchAsync(LyricsTrackQuery query, CancellationToken ct);
}

/// <summary>
/// Configurable, opt-in, no-key LRCLIB HTTP client strictly adhering to https://lrclib.net/docs:
/// - Sends required descriptive User-Agent header.
/// - Queries GET /api/get (track_name, artist_name, album_name, duration) first for exact +-2s match.
/// - Falls back to GET /api/search with validated metadata matching (Turkish Unicode safe, no fabricated lines).
/// - Accepts custom HttpMessageHandler so automated tests run 100% offline with synthetic mock responses.
/// </summary>
public sealed partial class LrclibClient : ILrclibClient
{
    public const string DefaultBaseUrl = "https://lrclib.net";
    public const string DefaultUserAgent = "IK4RUS-Desktop/2.0 (https://ik4rus.local)";
    private const int DurationToleranceSearchSeconds = 5;

    private static readonly string[] IgnoredPlaceholderTitles =
    [
        "advertisement", "reklam", "unknown", "unknown title", "bilinmeyen", "untitled", "loading", "connecting"
    ];

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _baseUrl;
    private bool _disposed;

    [GeneratedRegex(@"\s*[\(\[](?:official\s+(?:music\s+)?video|official\s+audio|lyric\s+video|audio|hd|4k|hq|remastered(?:\s+\d{4})?|explicit|clean|live)[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TrackNoiseRegex();

    public LrclibClient(HttpMessageHandler? handler = null, string? baseUrl = null, TimeSpan? timeout = null)
    {
        _baseUrl = (baseUrl ?? DefaultBaseUrl).TrimEnd('/');
        _http = handler is not null ? new HttpClient(handler, disposeHandler: false) : new HttpClient();
        _ownsHttp = true;
        _http.Timeout = timeout ?? TimeSpan.FromSeconds(8);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
    }

    public static bool ValidateMetadata(LyricsTrackQuery query, out string? reason)
    {
        string title = (query.Title ?? string.Empty).Trim();
        if (title.Length < 2)
        {
            reason = "Parça başlığı eksik veya çok kısa";
            return false;
        }
        foreach (string placeholder in IgnoredPlaceholderTitles)
        {
            if (title.Equals(placeholder, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Geçersiz medya başlığı";
                return false;
            }
        }
        reason = null;
        return true;
    }

    public static string StripNoiseForFallbackSearch(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return string.Empty;
        string cleaned = TrackNoiseRegex().Replace(title, string.Empty).Trim();
        return cleaned.Length >= 2 ? cleaned : title.Trim();
    }

    public async Task<LrclibLookupResult> FetchAsync(LyricsTrackQuery query, CancellationToken ct)
    {
        if (_disposed)
            return new LrclibLookupResult(false, LyricsStatusCode.Cancelled, null, "Client disposed");

        if (!ValidateMetadata(query, out string? invalidReason))
            return new LrclibLookupResult(false, LyricsStatusCode.InvalidMetadata, null, invalidReason);

        string title = query.Title.Trim().Normalize(NormalizationForm.FormC);
        string artist = query.Artist.Trim().Normalize(NormalizationForm.FormC);
        string album = query.Album.Trim().Normalize(NormalizationForm.FormC);

        try
        {
            // 1) Primary exact lookup: GET /api/get (requires track_name + artist_name per LRCLIB docs)
            if (!string.IsNullOrWhiteSpace(artist))
            {
                var exactResult = await TryGetExactAsync(query, title, artist, album, ct).ConfigureAwait(false);
                if (exactResult is not null)
                    return exactResult;
            }

            // 2) Secondary search lookup: GET /api/search with validated Turkish/Unicode scoring
            var searchResult = await TrySearchAsync(query, title, artist, album, ct).ConfigureAwait(false);
            if (searchResult is not null)
                return searchResult;

            // 3) Clean-title fallback if the title contained "[Official Video]" etc.
            string cleanedTitle = StripNoiseForFallbackSearch(title);
            if (!string.Equals(cleanedTitle, title, StringComparison.Ordinal))
            {
                var cleanedSearch = await TrySearchAsync(query, cleanedTitle, artist, album, ct).ConfigureAwait(false);
                if (cleanedSearch is not null)
                    return cleanedSearch;
            }

            return new LrclibLookupResult(false, LyricsStatusCode.NotFound, null, null);
        }
        catch (OperationCanceledException)
        {
            return new LrclibLookupResult(false, LyricsStatusCode.Cancelled, null, null);
        }
        catch (Exception ex)
        {
            return new LrclibLookupResult(false, LyricsStatusCode.NetworkError, null, ex.Message);
        }
    }

    private async Task<LrclibLookupResult?> TryGetExactAsync(
        LyricsTrackQuery query,
        string title,
        string artist,
        string album,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.Append(_baseUrl).Append("/api/get?track_name=").Append(Uri.EscapeDataString(title));
        sb.Append("&artist_name=").Append(Uri.EscapeDataString(artist));
        if (!string.IsNullOrWhiteSpace(album))
            sb.Append("&album_name=").Append(Uri.EscapeDataString(album));
        if (query.DurationSeconds > 0)
            sb.Append("&duration=").Append(query.DurationSeconds.ToString(CultureInfo.InvariantCulture));

        using var req = new HttpRequestMessage(HttpMethod.Get, sb.ToString());
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if (resp.StatusCode == HttpStatusCode.NotFound)
            return null;

        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"LRCLIB /api/get HTTP {(int)resp.StatusCode}");

        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var record = ParseRecord(doc.RootElement);
        return record is null ? null : BuildResultFromRecord(query, record, LyricsSourceKind.LrclibExact);
    }

    private async Task<LrclibLookupResult?> TrySearchAsync(
        LyricsTrackQuery query,
        string title,
        string artist,
        string album,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.Append(_baseUrl).Append("/api/search?track_name=").Append(Uri.EscapeDataString(title));
        if (!string.IsNullOrWhiteSpace(artist))
            sb.Append("&artist_name=").Append(Uri.EscapeDataString(artist));
        if (!string.IsNullOrWhiteSpace(album))
            sb.Append("&album_name=").Append(Uri.EscapeDataString(album));

        using var req = new HttpRequestMessage(HttpMethod.Get, sb.ToString());
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if (resp.StatusCode == HttpStatusCode.NotFound)
            return null;

        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"LRCLIB /api/search HTTP {(int)resp.StatusCode}");

        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return null;

        LrclibRecord? best = null;
        int bestScore = int.MinValue;

        foreach (var el in doc.RootElement.EnumerateArray())
        {
            var rec = ParseRecord(el);
            if (rec is null) continue;
            int score = ScoreCandidate(rec, title, artist, album, query.DurationSeconds);
            if (score > bestScore)
            {
                bestScore = score;
                best = rec;
            }
        }

        // Strict threshold: never accept mismatched tracks
        if (best is null || bestScore < 40)
            return null;

        return BuildResultFromRecord(query, best, LyricsSourceKind.LrclibSearch);
    }

    private static int ScoreCandidate(LrclibRecord rec, string title, string artist, string album, int durationSeconds)
    {
        string qTitle = LocalizationService.FoldTurkish(title.Trim());
        string rTitle = LocalizationService.FoldTurkish(rec.TrackName.Trim());
        if (string.IsNullOrEmpty(rTitle)) return -1000;

        int score = 0;
        if (rTitle == qTitle) score += 60;
        else if (rTitle.Contains(qTitle, StringComparison.Ordinal) || qTitle.Contains(rTitle, StringComparison.Ordinal)) score += 35;
        else return -1000;

        if (!string.IsNullOrWhiteSpace(artist))
        {
            string qArtist = LocalizationService.FoldTurkish(artist.Trim());
            string rArtist = LocalizationService.FoldTurkish(rec.ArtistName.Trim());
            if (rArtist == qArtist) score += 45;
            else if (rArtist.Contains(qArtist, StringComparison.Ordinal) || qArtist.Contains(rArtist, StringComparison.Ordinal)) score += 25;
            else return -500;
        }

        if (!string.IsNullOrWhiteSpace(album) && !string.IsNullOrWhiteSpace(rec.AlbumName))
        {
            string qAlbum = LocalizationService.FoldTurkish(album.Trim());
            string rAlbum = LocalizationService.FoldTurkish(rec.AlbumName.Trim());
            if (rAlbum == qAlbum) score += 12;
        }

        if (durationSeconds > 0 && rec.DurationSeconds > 0)
        {
            int diff = Math.Abs(durationSeconds - rec.DurationSeconds);
            if (diff <= 2) score += 20;
            else if (diff <= DurationToleranceSearchSeconds) score += 8;
            else if (diff > 15) return -500;
        }

        if (!string.IsNullOrWhiteSpace(rec.SyncedLyrics)) score += 15;
        else if (!string.IsNullOrWhiteSpace(rec.PlainLyrics)) score += 5;
        else if (rec.Instrumental) score += 3;
        else return -500;

        return score;
    }

    private static LrclibLookupResult BuildResultFromRecord(LyricsTrackQuery query, LrclibRecord rec, LyricsSourceKind source)
    {
        if (rec.Instrumental)
        {
            var instDoc = new LyricsDocument(
                CacheKey: query.NormalizedCacheKey,
                Title: string.IsNullOrWhiteSpace(rec.TrackName) ? query.Title : rec.TrackName,
                Artist: string.IsNullOrWhiteSpace(rec.ArtistName) ? query.Artist : rec.ArtistName,
                Album: string.IsNullOrWhiteSpace(rec.AlbumName) ? query.Album : rec.AlbumName,
                DurationSeconds: rec.DurationSeconds > 0 ? rec.DurationSeconds : query.DurationSeconds,
                Source: source,
                IsInstrumental: true,
                SyncedLines: [],
                PlainLines: [],
                EmbeddedOffsetMs: 0,
                FetchedUtc: DateTime.UtcNow,
                SourceLabel: "LRCLIB (Instrumental)");
            return new LrclibLookupResult(true, LyricsStatusCode.Instrumental, instDoc, null);
        }

        var parsedSynced = LrcParser.Parse(rec.SyncedLyrics);
        var plainLines = LrcParser.ParsePlainLines(rec.PlainLyrics);

        if (parsedSynced.Lines.Count == 0 && plainLines.Count == 0)
            return new LrclibLookupResult(false, LyricsStatusCode.NotFound, null, null);

        var lyricsDoc = new LyricsDocument(
            CacheKey: query.NormalizedCacheKey,
            Title: string.IsNullOrWhiteSpace(rec.TrackName) ? query.Title : rec.TrackName,
            Artist: string.IsNullOrWhiteSpace(rec.ArtistName) ? query.Artist : rec.ArtistName,
            Album: string.IsNullOrWhiteSpace(rec.AlbumName) ? query.Album : rec.AlbumName,
            DurationSeconds: rec.DurationSeconds > 0 ? rec.DurationSeconds : query.DurationSeconds,
            Source: source,
            IsInstrumental: false,
            SyncedLines: parsedSynced.Lines,
            PlainLines: plainLines,
            EmbeddedOffsetMs: parsedSynced.OffsetMs,
            FetchedUtc: DateTime.UtcNow,
            SourceLabel: source == LyricsSourceKind.LrclibExact ? "LRCLIB" : "LRCLIB Search");

        return new LrclibLookupResult(
            true,
            lyricsDoc.HasSyncedLines ? LyricsStatusCode.ReadySynced : LyricsStatusCode.ReadyPlain,
            lyricsDoc,
            null);
    }

    private sealed record LrclibRecord(
        string TrackName,
        string ArtistName,
        string AlbumName,
        int DurationSeconds,
        bool Instrumental,
        string? SyncedLyrics,
        string? PlainLyrics);

    private static LrclibRecord? ParseRecord(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        string track = GetStringProp(el, "trackName", "track_name");
        string artist = GetStringProp(el, "artistName", "artist_name");
        string album = GetStringProp(el, "albumName", "album_name");
        int duration = GetIntProp(el, "duration");
        bool instrumental = GetBoolProp(el, "instrumental");
        string? synced = GetNullableStringProp(el, "syncedLyrics", "synced_lyrics");
        string? plain = GetNullableStringProp(el, "plainLyrics", "plain_lyrics");
        return new LrclibRecord(track, artist, album, duration, instrumental, synced, plain);
    }

    private static string GetStringProp(JsonElement el, params string[] names) =>
        GetNullableStringProp(el, names) ?? string.Empty;

    private static string? GetNullableStringProp(JsonElement el, params string[] names)
    {
        foreach (string name in names)
        {
            if (el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
                return prop.GetString();
        }
        return null;
    }

    private static int GetIntProp(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop)) return 0;
        if (prop.ValueKind == JsonValueKind.Number)
        {
            if (prop.TryGetInt32(out int i)) return i;
            if (prop.TryGetDouble(out double d)) return (int)Math.Round(d);
        }
        return 0;
    }

    private static bool GetBoolProp(JsonElement el, string name) =>
        el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.True;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsHttp) _http.Dispose();
    }
}
