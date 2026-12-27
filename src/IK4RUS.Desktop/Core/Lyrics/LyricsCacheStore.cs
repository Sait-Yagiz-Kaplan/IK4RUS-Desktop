using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Lyrics;

/// <summary>
/// Bounded local disk + memory LRU cache for Lyrics Engine.
/// Stores opt-in fetched lyrics, manual user-imported .lrc overrides, and per-track manual sync offsets.
/// Never bundles copyrighted lyrics and recovers gracefully from corrupt files.
/// </summary>
public sealed class LyricsCacheStore
{
    public const int DefaultMaxMemoryEntries = 64;
    public const int DefaultMaxDiskEntries = 120;
    public const long MaxDiskCacheBytes = 8 * 1024 * 1024; // 8 MiB ceiling

    private readonly object _gate = new();
    private readonly string _cacheDir;
    private readonly string _manualDir;
    private readonly string _offsetsPath;
    private readonly BoundedLruCache<string, LyricsDocument> _memoryCache;
    private readonly Dictionary<string, int> _perTrackOffsets = new(StringComparer.OrdinalIgnoreCase);
    private int _maxDiskEntries;

    public int MemoryCount => _memoryCache.Count;

    public LyricsCacheStore(string dataDirectory, int maxDiskEntries = DefaultMaxDiskEntries)
    {
        _cacheDir = Path.Combine(dataDirectory, "lyrics_cache");
        _manualDir = Path.Combine(dataDirectory, "lyrics_manual");
        _offsetsPath = Path.Combine(dataDirectory, "lyrics_offsets.json");
        _maxDiskEntries = Math.Clamp(maxDiskEntries, 16, 500);
        _memoryCache = new BoundedLruCache<string, LyricsDocument>(DefaultMaxMemoryEntries, StringComparer.OrdinalIgnoreCase);
        LoadOffsets();
    }

    public void ConfigureMaxDiskEntries(int maxEntries)
    {
        lock (_gate)
        {
            _maxDiskEntries = Math.Clamp(maxEntries, 16, 500);
            EnforceDiskBoundsLocked();
        }
    }

    public int GetPerTrackOffsetMs(string cacheKey)
    {
        if (string.IsNullOrWhiteSpace(cacheKey)) return 0;
        lock (_gate)
        {
            return _perTrackOffsets.TryGetValue(cacheKey, out int val) ? val : 0;
        }
    }

    public void SetPerTrackOffsetMs(string cacheKey, int offsetMs)
    {
        if (string.IsNullOrWhiteSpace(cacheKey)) return;
        int clamped = Math.Clamp(offsetMs, -15_000, 15_000);
        lock (_gate)
        {
            if (clamped == 0) _perTrackOffsets.Remove(cacheKey);
            else _perTrackOffsets[cacheKey] = clamped;
            SaveOffsetsLocked();
        }
    }

    /// <summary>
    /// Checks manual override first, then memory LRU, then local disk cache.
    /// </summary>
    public bool TryGet(string cacheKey, out LyricsDocument? document)
    {
        document = null;
        if (string.IsNullOrWhiteSpace(cacheKey)) return false;

        lock (_gate)
        {
            if (_memoryCache.TryGet(cacheKey, out var memDoc) && memDoc is not null)
            {
                document = memDoc;
                return true;
            }

            string hashName = ComputeSafeFileName(cacheKey) + ".json";
            string manualPath = Path.Combine(_manualDir, hashName);
            if (TryReadDocument(manualPath, out var manualDoc) && manualDoc is not null)
            {
                _memoryCache.Set(cacheKey, manualDoc);
                document = manualDoc;
                return true;
            }

            string cachePath = Path.Combine(_cacheDir, hashName);
            if (TryReadDocument(cachePath, out var diskDoc) && diskDoc is not null)
            {
                var tagged = diskDoc.Source == LyricsSourceKind.ManualLrc
                    ? diskDoc
                    : diskDoc with { Source = LyricsSourceKind.LocalCache };
                _memoryCache.Set(cacheKey, tagged);
                document = tagged;
                return true;
            }
        }
        return false;
    }

    public void PutCache(LyricsDocument document)
    {
        if (string.IsNullOrWhiteSpace(document.CacheKey)) return;
        lock (_gate)
        {
            _memoryCache.Set(document.CacheKey, document);
            try
            {
                Directory.CreateDirectory(_cacheDir);
                string path = Path.Combine(_cacheDir, ComputeSafeFileName(document.CacheKey) + ".json");
                WriteDocument(path, document);
                EnforceDiskBoundsLocked();
            }
            catch { }
        }
    }

    public void PutManualOverride(LyricsDocument document)
    {
        if (string.IsNullOrWhiteSpace(document.CacheKey)) return;
        lock (_gate)
        {
            _memoryCache.Set(document.CacheKey, document);
            try
            {
                Directory.CreateDirectory(_manualDir);
                string path = Path.Combine(_manualDir, ComputeSafeFileName(document.CacheKey) + ".json");
                WriteDocument(path, document);
            }
            catch { }
        }
    }

    public int ClearOnlineCache()
    {
        lock (_gate)
        {
            _memoryCache.Clear();
            int removed = 0;
            try
            {
                if (Directory.Exists(_cacheDir))
                {
                    foreach (string f in Directory.EnumerateFiles(_cacheDir, "*.json"))
                    {
                        try { File.Delete(f); removed++; } catch { }
                    }
                }
            }
            catch { }
            return removed;
        }
    }

    public int GetDiskCacheFileCount()
    {
        lock (_gate)
        {
            if (!Directory.Exists(_cacheDir)) return 0;
            try { return Directory.EnumerateFiles(_cacheDir, "*.json").Count(); }
            catch { return 0; }
        }
    }

    private void EnforceDiskBoundsLocked()
    {
        if (!Directory.Exists(_cacheDir)) return;
        try
        {
            var files = new DirectoryInfo(_cacheDir)
                .EnumerateFiles("*.json")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();

            long totalBytes = 0;
            for (int i = 0; i < files.Count; i++)
            {
                bool overCount = i >= _maxDiskEntries;
                bool overSize = (totalBytes + files[i].Length) > MaxDiskCacheBytes;
                if (overCount || overSize)
                {
                    try { files[i].Delete(); } catch { }
                }
                else
                {
                    totalBytes += files[i].Length;
                }
            }
        }
        catch { }
    }

    private void LoadOffsets()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<Dictionary<string, int>>(_offsetsPath, maxBytes: 256 * 1024);
            if (res.Value is not null)
            {
                foreach (var kv in res.Value)
                    _perTrackOffsets[kv.Key] = Math.Clamp(kv.Value, -15_000, 15_000);
            }
        }
    }

    private void SaveOffsetsLocked()
    {
        try
        {
            AtomicJsonStore.SaveAtomic(_offsetsPath, _perTrackOffsets);
        }
        catch { }
    }

    private static string ComputeSafeFileName(string cacheKey)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey));
        return Convert.ToHexString(hash)[..24].ToLowerInvariant();
    }

    private sealed class PersistedLyricsDto
    {
        public string CacheKey { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string Album { get; set; } = string.Empty;
        public int DurationSeconds { get; set; }
        public string Source { get; set; } = string.Empty;
        public bool IsInstrumental { get; set; }
        public int EmbeddedOffsetMs { get; set; }
        public DateTime FetchedUtc { get; set; }
        public string SourceLabel { get; set; } = string.Empty;
        public List<PersistedLineDto> SyncedLines { get; set; } = [];
        public List<string> PlainLines { get; set; } = [];
    }

    private sealed class PersistedLineDto
    {
        public long Ms { get; set; }
        public string Text { get; set; } = string.Empty;
    }

    private static void WriteDocument(string path, LyricsDocument doc)
    {
        var dto = new PersistedLyricsDto
        {
            CacheKey = doc.CacheKey,
            Title = doc.Title,
            Artist = doc.Artist,
            Album = doc.Album,
            DurationSeconds = doc.DurationSeconds,
            Source = doc.Source.ToString(),
            IsInstrumental = doc.IsInstrumental,
            EmbeddedOffsetMs = doc.EmbeddedOffsetMs,
            FetchedUtc = doc.FetchedUtc,
            SourceLabel = doc.SourceLabel,
            SyncedLines = doc.SyncedLines.Select(l => new PersistedLineDto { Ms = (long)l.Timestamp.TotalMilliseconds, Text = l.Text }).ToList(),
            PlainLines = doc.PlainLines.ToList()
        };
        AtomicJsonStore.SaveAtomic(path, dto);
    }

    private static bool TryReadDocument(string path, out LyricsDocument? doc)
    {
        doc = null;
        if (!File.Exists(path)) return false;
        var res = AtomicJsonStore.LoadWithRecovery<PersistedLyricsDto>(path, maxBytes: LrcParser.MaxLrcBytes * 2);
        var dto = res.Value;
        if (dto is null) return false;

        Enum.TryParse<LyricsSourceKind>(dto.Source, true, out var source);
        var lines = dto.SyncedLines
            .Select(l => new LyricLine(TimeSpan.FromMilliseconds(Math.Max(0, l.Ms)), l.Text ?? string.Empty))
            .OrderBy(l => l.Timestamp)
            .ToList();

        doc = new LyricsDocument(
            CacheKey: dto.CacheKey,
            Title: dto.Title,
            Artist: dto.Artist,
            Album: dto.Album,
            DurationSeconds: dto.DurationSeconds,
            Source: source,
            IsInstrumental: dto.IsInstrumental,
            SyncedLines: lines,
            PlainLines: dto.PlainLines ?? [],
            EmbeddedOffsetMs: dto.EmbeddedOffsetMs,
            FetchedUtc: dto.FetchedUtc,
            SourceLabel: dto.SourceLabel ?? string.Empty);
        return true;
    }
}
