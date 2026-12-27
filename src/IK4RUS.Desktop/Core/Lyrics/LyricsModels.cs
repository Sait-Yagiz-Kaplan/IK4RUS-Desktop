using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace IK4RUS.Desktop.Core.Lyrics;

public enum LyricsSourceKind
{
    None,
    ManualLrc,
    LocalSidecarLrc,
    LocalCache,
    LrclibExact,
    LrclibSearch
}

public enum LyricsStatusCode
{
    Idle,
    Loading,
    ReadySynced,
    ReadyPlain,
    Instrumental,
    OptInDisabled,
    InvalidMetadata,
    NotFound,
    NetworkError,
    Cancelled
}

public sealed record LyricLine(TimeSpan Timestamp, string Text);

public sealed record LyricsTrackQuery(
    string TrackKey,
    string Title,
    string Artist,
    string Album,
    int DurationSeconds)
{
    public string NormalizedCacheKey =>
        BuildCacheKey(Title, Artist, Album, DurationSeconds);

    public static string BuildCacheKey(string? title, string? artist, string? album, int durationSeconds)
    {
        string t = NormalizeKeyPart(title);
        string a = NormalizeKeyPart(artist);
        string al = NormalizeKeyPart(album);
        // Bucket duration to nearest 2 seconds to match LRCLIB +-2s precision while preventing cache churn
        int bucket = durationSeconds > 0 ? (int)Math.Round(durationSeconds / 2.0) * 2 : 0;
        return $"{a}|{t}|{al}|{bucket}";
    }

    private static string NormalizeKeyPart(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        return value.Trim().Normalize(NormalizationForm.FormC).ToLower(CultureInfo.InvariantCulture);
    }
}

public sealed record LyricsDocument(
    string CacheKey,
    string Title,
    string Artist,
    string Album,
    int DurationSeconds,
    LyricsSourceKind Source,
    bool IsInstrumental,
    IReadOnlyList<LyricLine> SyncedLines,
    IReadOnlyList<string> PlainLines,
    int EmbeddedOffsetMs,
    DateTime FetchedUtc,
    string SourceLabel = "")
{
    public bool HasSyncedLines => SyncedLines.Count > 0;
    public bool HasPlainLines => PlainLines.Count > 0;
    public bool HasAnyLyrics => HasSyncedLines || HasPlainLines;

    public static LyricsDocument Empty(string cacheKey = "") => new(
        CacheKey: cacheKey,
        Title: string.Empty,
        Artist: string.Empty,
        Album: string.Empty,
        DurationSeconds: 0,
        Source: LyricsSourceKind.None,
        IsInstrumental: false,
        SyncedLines: [],
        PlainLines: [],
        EmbeddedOffsetMs: 0,
        FetchedUtc: DateTime.UtcNow,
        SourceLabel: string.Empty);

    /// <summary>
    /// Binary-search lookup of active synced lyric line index for the given playback position and offset.
    /// Positive offsetMs shifts lyrics earlier (adds to effective playback position); negative delays them.
    /// Returns -1 when before the first line or when no synced lines exist.
    /// </summary>
    public int FindActiveLineIndex(TimeSpan playbackPosition, int totalOffsetMs)
    {
        if (SyncedLines.Count == 0) return -1;
        TimeSpan effectivePos = playbackPosition + TimeSpan.FromMilliseconds(totalOffsetMs);
        if (effectivePos < SyncedLines[0].Timestamp) return -1;

        int lo = 0;
        int hi = SyncedLines.Count - 1;
        int ans = 0;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (SyncedLines[mid].Timestamp <= effectivePos)
            {
                ans = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return ans;
    }
}

public sealed record LyricsStateSnapshot(
    bool HasTrack,
    string TrackKey,
    string CacheKey,
    string Title,
    string Artist,
    string Album,
    int DurationSeconds,
    LyricsStatusCode Status,
    LyricsDocument Document,
    int ActiveLineIndex,
    string PreviousLineText,
    string CurrentLineText,
    string NextLineText,
    int GlobalOffsetMs,
    int PerTrackOffsetMs,
    bool IsOnlineLookupEnabled,
    string? ErrorDetail)
{
    public int EffectiveOffsetMs => Document.EmbeddedOffsetMs + GlobalOffsetMs + PerTrackOffsetMs;

    public static LyricsStateSnapshot Empty(bool onlineEnabled = false, int globalOffsetMs = 0) => new(
        HasTrack: false,
        TrackKey: string.Empty,
        CacheKey: string.Empty,
        Title: string.Empty,
        Artist: string.Empty,
        Album: string.Empty,
        DurationSeconds: 0,
        Status: LyricsStatusCode.Idle,
        Document: LyricsDocument.Empty(),
        ActiveLineIndex: -1,
        PreviousLineText: string.Empty,
        CurrentLineText: string.Empty,
        NextLineText: string.Empty,
        GlobalOffsetMs: globalOffsetMs,
        PerTrackOffsetMs: 0,
        IsOnlineLookupEnabled: onlineEnabled,
        ErrorDetail: null);
}

public sealed record ParsedLrcResult(
    IReadOnlyList<LyricLine> Lines,
    int OffsetMs,
    string? TagTitle,
    string? TagArtist,
    string? TagAlbum);

/// <summary>
/// Full LRC parser supporting standard [mm:ss.xx], [mm:ss.xxx], [mm:ss:xx], [hh:mm:ss.xx],
/// multi-timestamp lines, [offset:±ms], enhanced inline word tags (&lt;mm:ss.xx&gt;),
/// and full Turkish Unicode (UTF-8 FormC) text without data loss.
/// Architecture informed by MIT-licensed LyricsOnTheGo (The-MuffinDev/LyricsOnTheGo) &amp; LRCLIB docs.
/// </summary>
public static partial class LrcParser
{
    public const int MaxLrcBytes = 512 * 1024;
    public const int MaxLines = 4000;

    [GeneratedRegex(@"\[(?:(\d{1,2}):(\d{2}):(\d{2})\.(\d{1,3})|(\d{1,3}):(\d{2})(?:[\.:](\d{1,3}))?)\]", RegexOptions.Compiled)]
    private static partial Regex TimestampTagRegex();

    [GeneratedRegex(@"^\[(ti|ar|al|offset)\s*:\s*([^\]]*)\]$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MetadataTagRegex();

    [GeneratedRegex(@"<\d{1,2}:\d{2}(?:[\.:]\d{1,3})?>", RegexOptions.Compiled)]
    private static partial Regex InlineWordTagRegex();

    public static ParsedLrcResult Parse(string? rawContent)
    {
        if (string.IsNullOrWhiteSpace(rawContent))
            return new ParsedLrcResult([], 0, null, null, null);

        string normalized = rawContent.Normalize(NormalizationForm.FormC);
        var lines = new List<LyricLine>();
        int offsetMs = 0;
        string? ti = null;
        string? ar = null;
        string? al = null;

        foreach (string rawLine in normalized.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            var metaMatch = MetadataTagRegex().Match(trimmed);
            if (metaMatch.Success)
            {
                string key = metaMatch.Groups[1].Value.ToLowerInvariant();
                string val = metaMatch.Groups[2].Value.Trim();
                switch (key)
                {
                    case "ti": ti = val; break;
                    case "ar": ar = val; break;
                    case "al": al = val; break;
                    case "offset":
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedOffset))
                            offsetMs = Math.Clamp(parsedOffset, -30_000, 30_000);
                        break;
                }
                continue;
            }

            var matches = TimestampTagRegex().Matches(trimmed);
            if (matches.Count == 0) continue;

            string lyricText = TimestampTagRegex().Replace(trimmed, string.Empty);
            lyricText = InlineWordTagRegex().Replace(lyricText, string.Empty).Trim();
            if (string.IsNullOrEmpty(lyricText)) continue;

            foreach (Match m in matches)
            {
                if (lines.Count >= MaxLines) break;
                int hours;
                int mins;
                int secs;
                int ms = 0;
                if (m.Groups[1].Success)
                {
                    hours = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    mins = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    secs = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                    ms = ParseFractionMs(m.Groups[4].Value);
                }
                else
                {
                    hours = 0;
                    mins = int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture);
                    secs = int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture);
                    if (m.Groups[7].Success)
                        ms = ParseFractionMs(m.Groups[7].Value);
                }
                var ts = new TimeSpan(0, hours, mins, secs, ms);
                lines.Add(new LyricLine(ts, lyricText));
            }
        }

        lines.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
        return new ParsedLrcResult(lines, offsetMs, ti, ar, al);
    }

    private static int ParseFractionMs(string frac) => frac.Length switch
    {
        1 => int.Parse(frac, CultureInfo.InvariantCulture) * 100,
        2 => int.Parse(frac, CultureInfo.InvariantCulture) * 10,
        _ => int.Parse(frac[..3], CultureInfo.InvariantCulture)
    };

    public static IReadOnlyList<string> ParsePlainLines(string? rawPlain)
    {
        if (string.IsNullOrWhiteSpace(rawPlain)) return [];
        return rawPlain
            .Normalize(NormalizationForm.FormC)
            .Split(['\r', '\n'], StringSplitOptions.None)
            .Select(l => l.TrimEnd())
            .Take(MaxLines)
            .ToList();
    }
}
