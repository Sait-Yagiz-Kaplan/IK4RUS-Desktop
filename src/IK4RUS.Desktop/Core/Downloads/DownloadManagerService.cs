using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Shelf;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Shell.DynamicCore;

namespace IK4RUS.Desktop.Core.Downloads;

public enum DownloadItemStatus
{
    DownloadingTemp,
    Stabilizing,
    Completed,
    Missing
}

public enum DownloadCategory
{
    Archives,
    Documents,
    Images,
    Installers,
    Media,
    Code,
    Other
}

public sealed class DownloadHistoryEntry : INotifyPropertyChanged
{
    private DownloadItemStatus _status;
    private long _sizeBytes;
    private DateTime _completedUtc;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string FullPath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string DirectoryPath { get; init; } = string.Empty;
    public string Extension { get; init; } = string.Empty;
    public DownloadCategory Category { get; init; }
    public DateTime DetectedUtc { get; init; } = DateTime.UtcNow;

    public DownloadItemStatus Status
    {
        get => _status;
        set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusLabel));
            OnPropertyChanged(nameof(IsCompleted));
        }
    }

    public long SizeBytes
    {
        get => _sizeBytes;
        set
        {
            if (_sizeBytes == value) return;
            _sizeBytes = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SizeLabel));
        }
    }

    public DateTime CompletedUtc
    {
        get => _completedUtc;
        set
        {
            if (_completedUtc == value) return;
            _completedUtc = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TimeLabel));
        }
    }

    public bool IsCompleted => Status == DownloadItemStatus.Completed;
    public bool IsZipArchive => string.Equals(Extension, ".zip", StringComparison.OrdinalIgnoreCase);
    public string SizeLabel => ShelfItem.FormatBytes(SizeBytes);
    public string TimeLabel => CompletedUtc.ToLocalTime().ToString("dd.MM HH:mm");

    public string StatusLabel
    {
        get
        {
            bool tr = LocalizationService.Instance.IsTurkish;
            return Status switch
            {
                DownloadItemStatus.DownloadingTemp => tr ? "İndiriliyor (geçici)" : "Downloading (temp)",
                DownloadItemStatus.Stabilizing => tr ? "Doğrulanıyor..." : "Stabilizing...",
                DownloadItemStatus.Completed => tr ? "Tamamlandı" : "Completed",
                _ => tr ? "Dosya yok" : "Missing"
            };
        }
    }

    public string CategoryLabel
    {
        get
        {
            bool tr = LocalizationService.Instance.IsTurkish;
            return Category switch
            {
                DownloadCategory.Archives => tr ? "Arşiv" : "Archive",
                DownloadCategory.Documents => tr ? "Belge" : "Doc",
                DownloadCategory.Images => tr ? "Görsel" : "Image",
                DownloadCategory.Installers => tr ? "Kurulum" : "Installer",
                DownloadCategory.Media => tr ? "Medya" : "Media",
                DownloadCategory.Code => tr ? "Kod" : "Code",
                _ => tr ? "Diğer" : "Other"
            };
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// Event-driven Smart Download Manager for IK4RUS Desktop V2.0.
/// Safety &amp; engineering guarantees:
/// - Resolves actual Windows Downloads Known Folder via SHGetKnownFolderPath + optional extra directories.
/// - Pure FileSystemWatcher event-driven (zero background polling when idle).
/// - Tracks browser temp artifacts (.crdownload, .part, .tmp, .opdownload, .partial, .!ut, .!qB, .aria2, .filepart)
///   with honest real byte size (NEVER fabricates fake percentages!).
/// - Confirms file completion via debounced size+timestamp+share-read stability check and deduplicates notifications.
/// - NEVER moves, renames, deletes, or executes downloaded files automatically.
/// - ZIP extraction happens ONLY on explicit user action through SafeZipExtractor.
/// </summary>
public sealed class DownloadManagerService : IIk4rusService
{
    public const int MaxHistoryItems = 300;
    public const int DefaultStabilityDelayMs = 450;

    private static readonly HashSet<string> TempDownloadExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".crdownload", ".part", ".tmp", ".opdownload", ".download",
        ".partial", ".!ut", ".!qb", ".aria2", ".filepart", ".unconfirmed"
    };

    private static readonly HashSet<string> ArchiveExts = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".7z", ".rar", ".tar", ".gz", ".xz", ".bz2" };
    private static readonly HashSet<string> DocumentExts = new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md", ".csv", ".rtf", ".odt" };
    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".svg", ".ico", ".avif" };
    private static readonly HashSet<string> InstallerExts = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".cab" };
    private static readonly HashSet<string> MediaExts = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mkv", ".webm", ".mov", ".avi", ".mp3", ".flac", ".wav", ".ogg", ".m4a" };
    private static readonly HashSet<string> CodeExts = new(StringComparer.OrdinalIgnoreCase) { ".cs", ".json", ".xml", ".yaml", ".yml", ".js", ".ts", ".py", ".cpp", ".h", ".rs", ".go", ".html", ".css", ".sql", ".ps1", ".sh" };

    private readonly object _gate = new();
    private readonly string _historyPath;
    private readonly NotificationService? _notifications;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _pendingStabilizers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _notifiedSignatures = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<DownloadHistoryEntry> _entries = [];
    private readonly List<string> _watchedDirectories = [];
    private readonly int _stabilityDelayMs;

    private ServiceLifecycleState _state = ServiceLifecycleState.Uninitialized;
    private long _faultCount;
    private string? _lastError;
    private DateTime? _lastActivityUtc;

    public string ServiceId => "DownloadManagerService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => _watchers.Count;
    public long FaultCount => Interlocked.Read(ref _faultCount);
    public string? LastError => _lastError;
    public IReadOnlyList<string> WatchedDirectories { get { lock (_gate) return [.. _watchedDirectories]; } }

    public event Action? HistoryChanged;
    public event Action<DownloadHistoryEntry>? DownloadCompleted;

    public DownloadManagerService(
        string dataDirectory,
        NotificationService? notifications = null,
        int stabilityDelayMs = DefaultStabilityDelayMs)
    {
        _historyPath = Path.Combine(dataDirectory, "downloads_history.json");
        _notifications = notifications;
        _stabilityDelayMs = Math.Clamp(stabilityDelayMs, 40, 5000);
        LoadHistory();
    }

    public static bool IsTemporaryDownloadFile(string pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName)) return true;
        string name = Path.GetFileName(pathOrName);
        if (string.IsNullOrWhiteSpace(name)) return true;
        if (name.StartsWith("Unconfirmed ", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase))
            return true;
        if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase))
            return true;
        if (name.StartsWith("~$", StringComparison.Ordinal))
            return true;

        string ext = Path.GetExtension(name);
        return TempDownloadExtensions.Contains(ext);
    }

    public static DownloadCategory ClassifyCategory(string pathOrExt)
    {
        string ext = pathOrExt.StartsWith('.') ? pathOrExt : Path.GetExtension(pathOrExt);
        if (ArchiveExts.Contains(ext)) return DownloadCategory.Archives;
        if (DocumentExts.Contains(ext)) return DownloadCategory.Documents;
        if (ImageExts.Contains(ext)) return DownloadCategory.Images;
        if (InstallerExts.Contains(ext)) return DownloadCategory.Installers;
        if (MediaExts.Contains(ext)) return DownloadCategory.Media;
        if (CodeExts.Contains(ext)) return DownloadCategory.Code;
        return DownloadCategory.Other;
    }

    public void ConfigureWatchedDirectories(bool includeKnownDownloadsFolder, IEnumerable<string>? extraDirectories = null)
    {
        var dirs = new List<string>();
        if (includeKnownDownloadsFolder)
        {
            string? known = KnownFolderResolver.TryGetDownloadsFolderPath();
            if (!string.IsNullOrWhiteSpace(known) && Directory.Exists(known))
                dirs.Add(known);
        }

        if (extraDirectories is not null)
        {
            foreach (string raw in extraDirectories)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                try
                {
                    string full = Path.GetFullPath(raw.Trim());
                    if (Directory.Exists(full) && !dirs.Contains(full, StringComparer.OrdinalIgnoreCase))
                        dirs.Add(full);
                }
                catch { }
            }
        }

        lock (_gate)
        {
            _watchedDirectories.Clear();
            _watchedDirectories.AddRange(dirs);
        }

        if (_state == ServiceLifecycleState.Running)
        {
            RebuildWatchers();
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_state is ServiceLifecycleState.Running or ServiceLifecycleState.Disposed) return;
            _state = ServiceLifecycleState.Running;
        }
        RebuildWatchers();
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_state is ServiceLifecycleState.Stopped or ServiceLifecycleState.Disposed) return;
            _state = ServiceLifecycleState.Stopped;
            DisposeWatchersLocked();
        }
        CancelAllPendingStabilizers();
    }

    public void Pause() => Stop();
    public void Resume() => Start();

    public IReadOnlyList<DownloadHistoryEntry> Query(
        string? search = null,
        string dateFilter = "All",
        string categoryFilter = "All",
        string sizeFilter = "All",
        DateTime? nowUtc = null)
    {
        DateTime reference = nowUtc ?? DateTime.UtcNow;
        string folded = LocalizationService.FoldTurkish((search ?? string.Empty).Trim());

        List<DownloadHistoryEntry> snapshot;
        lock (_gate) snapshot = [.. _entries];

        IEnumerable<DownloadHistoryEntry> seq = snapshot;

        seq = dateFilter switch
        {
            "Today" => seq.Where(e => e.CompletedUtc.ToLocalTime().Date == reference.ToLocalTime().Date),
            "7Days" or "Last7Days" => seq.Where(e => (reference - e.CompletedUtc).TotalDays <= 7.0),
            "30Days" or "Last30Days" => seq.Where(e => (reference - e.CompletedUtc).TotalDays <= 30.0),
            _ => seq
        };

        if (!string.Equals(categoryFilter, "All", StringComparison.OrdinalIgnoreCase) &&
            Enum.TryParse<DownloadCategory>(categoryFilter, ignoreCase: true, out var cat))
        {
            seq = seq.Where(e => e.Category == cat);
        }

        seq = sizeFilter switch
        {
            "Small" => seq.Where(e => e.SizeBytes < 1024L * 1024),
            "Medium" => seq.Where(e => e.SizeBytes >= 1024L * 1024 && e.SizeBytes <= 50L * 1024 * 1024),
            "Large" => seq.Where(e => e.SizeBytes > 50L * 1024 * 1024),
            _ => seq
        };

        if (!string.IsNullOrEmpty(folded))
        {
            seq = seq.Where(e =>
                LocalizationService.FoldTurkish($"{e.FileName} {e.DirectoryPath} {e.Extension} {e.CategoryLabel}")
                    .Contains(folded, StringComparison.Ordinal));
        }

        return seq.OrderByDescending(e => e.CompletedUtc).ToList();
    }

    public int RefreshExistenceStatus()
    {
        int missingCount = 0;
        lock (_gate)
        {
            foreach (var entry in _entries)
            {
                if (entry.Status == DownloadItemStatus.Completed && !File.Exists(entry.FullPath))
                {
                    entry.Status = DownloadItemStatus.Missing;
                    missingCount++;
                }
            }
        }
        if (missingCount > 0) HistoryChanged?.Invoke();
        return missingCount;
    }

    public bool RemoveFromHistory(string entryId)
    {
        bool removed;
        lock (_gate)
        {
            removed = _entries.RemoveAll(e => e.Id == entryId) > 0;
            if (removed) SaveHistoryLocked();
        }
        if (removed) HistoryChanged?.Invoke();
        return removed;
    }

    public int ClearHistory()
    {
        int count;
        lock (_gate)
        {
            count = _entries.Count;
            _entries.Clear();
            _notifiedSignatures.Clear();
            SaveHistoryLocked();
        }
        if (count > 0) HistoryChanged?.Invoke();
        return count;
    }

    // --- Explicit User Actions ONLY (never automatic) ---

    public bool OpenFileExplicit(DownloadHistoryEntry entry)
    {
        if (entry is null || !File.Exists(entry.FullPath)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(entry.FullPath) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            RecordFault(ex);
            return false;
        }
    }

    public bool RevealInExplorerExplicit(DownloadHistoryEntry entry)
    {
        if (entry is null || !File.Exists(entry.FullPath)) return false;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{entry.FullPath}\"") { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            RecordFault(ex);
            return false;
        }
    }

    public bool SendToShelfExplicit(DownloadHistoryEntry entry, ShelfService shelfService, string? targetShelfId = null)
    {
        if (entry is null || shelfService is null || !File.Exists(entry.FullPath)) return false;
        return shelfService.AddPaths([entry.FullPath], targetShelfId: targetShelfId) > 0;
    }

    public Task<SafeZipExtractResult> ExtractZipExplicitAsync(
        DownloadHistoryEntry entry,
        string? destinationDir = null,
        SafeZipExtractOptions? options = null,
        CancellationToken ct = default)
    {
        if (entry is null || !entry.IsZipArchive)
            return Task.FromResult(new SafeZipExtractResult(false, string.Empty, 0, 0, 0, "NotZip", "Seçilen dosya ZIP arşivi değil."));

        return Task.Run(() => SafeZipExtractor.ExtractArchive(entry.FullPath, destinationDir, options, ct), ct);
    }

    private void RebuildWatchers()
    {
        lock (_gate)
        {
            DisposeWatchersLocked();
            foreach (string dir in _watchedDirectories)
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    var fsw = new FileSystemWatcher(dir)
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                        InternalBufferSize = 32 * 1024,
                        EnableRaisingEvents = true
                    };
                    fsw.Created += OnFileEvent;
                    fsw.Changed += OnFileEvent;
                    fsw.Renamed += OnFileRenamed;
                    fsw.Error += OnWatcherError;
                    _watchers.Add(fsw);
                }
                catch (Exception ex)
                {
                    RecordFault(ex);
                }
            }
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        if (_state != ServiceLifecycleState.Running || string.IsNullOrWhiteSpace(e.FullPath)) return;
        HandleFileSystemSignal(e.FullPath, previousTempPath: null);
    }

    private void OnFileRenamed(object sender, RenamedEventArgs e)
    {
        if (_state != ServiceLifecycleState.Running || string.IsNullOrWhiteSpace(e.FullPath)) return;
        HandleFileSystemSignal(e.FullPath, previousTempPath: e.OldFullPath);
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        RecordFault(e.GetException());
    }

    /// <summary>
    /// Processes a detected filesystem signal (both from live FileSystemWatcher and controlled tests).
    /// </summary>
    internal void HandleFileSystemSignal(string fullPath, string? previousTempPath)
    {
        _lastActivityUtc = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(previousTempPath) && IsTemporaryDownloadFile(previousTempPath))
        {
            // Remove temporary placeholder record once browser renames it to its final filename
            lock (_gate)
            {
                _entries.RemoveAll(x => string.Equals(x.FullPath, previousTempPath, StringComparison.OrdinalIgnoreCase) &&
                                        x.Status == DownloadItemStatus.DownloadingTemp);
            }
        }

        if (Directory.Exists(fullPath)) return;

        if (IsTemporaryDownloadFile(fullPath))
        {
            // Ignore desktop.ini / thumbs.db / Office lock files; track real browser temp extensions with real bytes only
            string ext = Path.GetExtension(fullPath);
            if (!TempDownloadExtensions.Contains(ext)) return;

            UpsertTemporaryEntry(fullPath);
            return;
        }

        ScheduleStabilityVerification(fullPath);
    }

    private void UpsertTemporaryEntry(string fullPath)
    {
        long size = 0;
        try { if (File.Exists(fullPath)) size = new FileInfo(fullPath).Length; } catch { }

        lock (_gate)
        {
            var existing = _entries.FirstOrDefault(e => string.Equals(e.FullPath, fullPath, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.SizeBytes = size;
                existing.Status = DownloadItemStatus.DownloadingTemp;
            }
            else
            {
                _entries.Insert(0, new DownloadHistoryEntry
                {
                    FullPath = fullPath,
                    FileName = Path.GetFileName(fullPath),
                    DirectoryPath = Path.GetDirectoryName(fullPath) ?? string.Empty,
                    Extension = Path.GetExtension(fullPath),
                    Category = DownloadCategory.Other,
                    Status = DownloadItemStatus.DownloadingTemp,
                    SizeBytes = size,
                    DetectedUtc = DateTime.UtcNow,
                    CompletedUtc = DateTime.UtcNow
                });
                TrimHistoryLocked();
            }
        }
        HistoryChanged?.Invoke();
    }

    private void ScheduleStabilityVerification(string fullPath)
    {
        var newCts = new CancellationTokenSource();
        var oldCts = _pendingStabilizers.AddOrUpdate(fullPath, newCts, (_, prev) =>
        {
            try { prev.Cancel(); prev.Dispose(); } catch { }
            return newCts;
        });
        if (!ReferenceEquals(oldCts, newCts))
        {
            try { oldCts.Cancel(); oldCts.Dispose(); } catch { }
        }

        _ = VerifyFileStabilityAsync(fullPath, newCts);
    }

    private async Task VerifyFileStabilityAsync(string fullPath, CancellationTokenSource cts)
    {
        try
        {
            var token = cts.Token;
            await Task.Delay(_stabilityDelayMs, token).ConfigureAwait(false);

            long prevSize = -1;
            DateTime prevWrite = DateTime.MinValue;

            for (int attempt = 0; attempt < 6; attempt++)
            {
                token.ThrowIfCancellationRequested();
                if (!File.Exists(fullPath)) return;

                FileInfo fi;
                try
                {
                    fi = new FileInfo(fullPath);
                    if (!fi.Exists) return;
                }
                catch
                {
                    await Task.Delay(_stabilityDelayMs, token).ConfigureAwait(false);
                    continue;
                }

                bool canOpenForRead = false;
                try
                {
                    // Probe that writer has flushed/closed exclusive write handle
                    using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    canOpenForRead = true;
                }
                catch (IOException)
                {
                    canOpenForRead = false;
                }

                if (canOpenForRead && fi.Length == prevSize && fi.LastWriteTimeUtc == prevWrite)
                {
                    CommitCompletedFile(fullPath, fi.Length, fi.LastWriteTimeUtc);
                    return;
                }

                prevSize = fi.Length;
                prevWrite = fi.LastWriteTimeUtc;
                await Task.Delay(_stabilityDelayMs, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer event on same path
        }
        catch (Exception ex)
        {
            RecordFault(ex);
        }
        finally
        {
            if (_pendingStabilizers.TryGetValue(fullPath, out var cur) && ReferenceEquals(cur, cts))
            {
                _pendingStabilizers.TryRemove(fullPath, out _);
            }
            cts.Dispose();
        }
    }

    private void CommitCompletedFile(string fullPath, long sizeBytes, DateTime lastWriteUtc)
    {
        string dedupeSig = $"{sizeBytes}|{lastWriteUtc.Ticks}";
        if (_notifiedSignatures.TryGetValue(fullPath, out string? existingSig) &&
            string.Equals(existingSig, dedupeSig, StringComparison.Ordinal))
        {
            return; // Already committed & notified for this exact file state
        }
        _notifiedSignatures[fullPath] = dedupeSig;

        // Bound dedupe cache
        if (_notifiedSignatures.Count > MaxHistoryItems * 2)
            _notifiedSignatures.Clear();

        DownloadHistoryEntry committed;
        lock (_gate)
        {
            var existing = _entries.FirstOrDefault(e => string.Equals(e.FullPath, fullPath, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.SizeBytes = sizeBytes;
                existing.Status = DownloadItemStatus.Completed;
                existing.CompletedUtc = DateTime.UtcNow;
                _entries.Remove(existing);
                _entries.Insert(0, existing);
                committed = existing;
            }
            else
            {
                string ext = Path.GetExtension(fullPath);
                committed = new DownloadHistoryEntry
                {
                    FullPath = fullPath,
                    FileName = Path.GetFileName(fullPath),
                    DirectoryPath = Path.GetDirectoryName(fullPath) ?? string.Empty,
                    Extension = ext,
                    Category = ClassifyCategory(ext),
                    Status = DownloadItemStatus.Completed,
                    SizeBytes = sizeBytes,
                    DetectedUtc = DateTime.UtcNow,
                    CompletedUtc = DateTime.UtcNow
                };
                _entries.Insert(0, committed);
                TrimHistoryLocked();
            }
            SaveHistoryLocked();
        }

        DownloadCompleted?.Invoke(committed);
        HistoryChanged?.Invoke();

        bool tr = LocalizationService.Instance.IsTurkish;
        string msg = tr
            ? $"İndirme tamamlandı · {committed.FileName} ({committed.SizeLabel})"
            : $"Download complete · {committed.FileName} ({committed.SizeLabel})";
        _notifications?.Publish(msg, CoreNotificationKind.General, CoreNotificationPriority.Normal);
    }

    private void TrimHistoryLocked()
    {
        while (_entries.Count > MaxHistoryItems)
            _entries.RemoveAt(_entries.Count - 1);
    }

    private void LoadHistory()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<List<PersistedDownloadDto>>(_historyPath, maxBytes: 1024 * 1024);
            if (res.Value is null) return;
            _entries.Clear();
            foreach (var d in res.Value.Take(MaxHistoryItems))
            {
                if (string.IsNullOrWhiteSpace(d.FullPath)) continue;
                Enum.TryParse<DownloadCategory>(d.Category, true, out var cat);
                bool exists = File.Exists(d.FullPath);
                _entries.Add(new DownloadHistoryEntry
                {
                    Id = string.IsNullOrWhiteSpace(d.Id) ? Guid.NewGuid().ToString("N") : d.Id,
                    FullPath = d.FullPath,
                    FileName = string.IsNullOrWhiteSpace(d.FileName) ? Path.GetFileName(d.FullPath) : d.FileName,
                    DirectoryPath = d.DirectoryPath ?? (Path.GetDirectoryName(d.FullPath) ?? string.Empty),
                    Extension = d.Extension ?? Path.GetExtension(d.FullPath),
                    Category = cat,
                    Status = exists ? DownloadItemStatus.Completed : DownloadItemStatus.Missing,
                    SizeBytes = d.SizeBytes,
                    DetectedUtc = d.DetectedUtc == default ? DateTime.UtcNow : d.DetectedUtc,
                    CompletedUtc = d.CompletedUtc == default ? DateTime.UtcNow : d.CompletedUtc
                });
            }
        }
    }

    private void SaveHistoryLocked()
    {
        try
        {
            var dto = _entries
                .Where(e => e.Status is DownloadItemStatus.Completed or DownloadItemStatus.Missing)
                .Take(MaxHistoryItems)
                .Select(e => new PersistedDownloadDto
                {
                    Id = e.Id,
                    FullPath = e.FullPath,
                    FileName = e.FileName,
                    DirectoryPath = e.DirectoryPath,
                    Extension = e.Extension,
                    Category = e.Category.ToString(),
                    SizeBytes = e.SizeBytes,
                    DetectedUtc = e.DetectedUtc,
                    CompletedUtc = e.CompletedUtc
                }).ToList();
            AtomicJsonStore.SaveAtomic(_historyPath, dto);
        }
        catch { }
    }

    private void DisposeWatchersLocked()
    {
        foreach (var w in _watchers)
        {
            try
            {
                w.EnableRaisingEvents = false;
                w.Created -= OnFileEvent;
                w.Changed -= OnFileEvent;
                w.Renamed -= OnFileRenamed;
                w.Error -= OnWatcherError;
                w.Dispose();
            }
            catch { }
        }
        _watchers.Clear();
    }

    private void CancelAllPendingStabilizers()
    {
        foreach (var kv in _pendingStabilizers)
        {
            if (_pendingStabilizers.TryRemove(kv.Key, out var cts))
            {
                try { cts.Cancel(); cts.Dispose(); } catch { }
            }
        }
    }

    private void RecordFault(Exception ex)
    {
        Interlocked.Increment(ref _faultCount);
        _lastError = ex.Message;
    }

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, _lastError, _lastActivityUtc);

    public void Dispose()
    {
        Stop();
        lock (_gate)
        {
            _state = ServiceLifecycleState.Disposed;
        }
    }

    private sealed class PersistedDownloadDto
    {
        public string Id { get; set; } = string.Empty;
        public string FullPath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string DirectoryPath { get; set; } = string.Empty;
        public string Extension { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public DateTime DetectedUtc { get; set; }
        public DateTime CompletedUtc { get; set; }
    }
}
