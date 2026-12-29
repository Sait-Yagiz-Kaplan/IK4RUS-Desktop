using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using IK4RUS.Desktop.Core.Downloads;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.SmartFolders;

public enum SmartFolderCollisionPolicy
{
    SkipOnCollision,
    AutoRenameSuffix
}

public enum SmartFolderPlanItemStatus
{
    Ready,
    SkippedNoRule,
    SkippedTempOrSystem,
    SkippedHiddenOrSystem,
    SkippedCollision,
    SkippedSelfMove,
    BlockedReparsePoint,
    BlockedUnsafePath
}

public enum SmartFolderCommitItemStatus
{
    Moved,
    SkippedNotApproved,
    SkippedNotReady,
    RefusedUnsafeOrReparse,
    RefusedSourceMissing,
    RefusedSourceModified,
    RefusedDestinationOccupied,
    FailedIo
}

public enum SmartFolderUndoItemStatus
{
    Undone,
    AlreadyUndone,
    RefusedUnsafeOrReparse,
    RefusedMovedFileMissing,
    RefusedFileModified,
    RefusedOriginalTargetOccupied,
    FailedIo
}

public sealed class SmartFolderRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public int Priority { get; set; } = 100;
    public string TargetSubfolder { get; set; } = string.Empty;
    public List<string> Extensions { get; set; } = [];
    public string NameContains { get; set; } = string.Empty;
    public string NamePrefix { get; set; } = string.Empty;
    public long? MinSizeBytes { get; set; }
    public long? MaxSizeBytes { get; set; }

    public SmartFolderRule Clone() => new()
    {
        Id = Id,
        Name = Name,
        Enabled = Enabled,
        Priority = Priority,
        TargetSubfolder = TargetSubfolder,
        Extensions = [.. Extensions],
        NameContains = NameContains,
        NamePrefix = NamePrefix,
        MinSizeBytes = MinSizeBytes,
        MaxSizeBytes = MaxSizeBytes
    };
}

public sealed class SmartFoldersConfig
{
    public bool Enabled { get; set; } = false; // Strict opt-in OFF default
    public bool PreviewOnlyDefault { get; set; } = true; // Watching ONLY builds previews; NEVER auto-moves
    public bool EnableEventWatching { get; set; } = false; // Opt-in FileSystemWatcher OFF default
    public int WatchDebounceMs { get; set; } = 400; // Bounded 150..3000 ms
    public bool SkipHiddenAndSystemFiles { get; set; } = true;
    public SmartFolderCollisionPolicy CollisionPolicy { get; set; } = SmartFolderCollisionPolicy.SkipOnCollision;
    public List<string> AuthorizedRoots { get; set; } = []; // STRICTLY EMPTY default — never scans Downloads/Desktop/Documents!
    public List<SmartFolderRule> Rules { get; set; } = [];

    public SmartFoldersConfig Clone() => new()
    {
        Enabled = Enabled,
        PreviewOnlyDefault = PreviewOnlyDefault,
        EnableEventWatching = EnableEventWatching,
        WatchDebounceMs = WatchDebounceMs,
        SkipHiddenAndSystemFiles = SkipHiddenAndSystemFiles,
        CollisionPolicy = CollisionPolicy,
        AuthorizedRoots = [.. AuthorizedRoots],
        Rules = Rules.Select(r => r.Clone()).ToList()
    };
}

public sealed record SmartFolderPlanItem(
    string ItemId,
    string SourcePath,
    string DestinationPath,
    string FileName,
    string? MatchedRuleId,
    string? MatchedRuleName,
    string CategorySubfolder,
    long SourceSizeBytes,
    DateTime SourceLastWriteUtc,
    string SourceSha256,
    SmartFolderPlanItemStatus Status,
    string Reason);

public sealed record SmartFolderPlan(
    string PlanId,
    string RootDirectory,
    DateTime CreatedUtc,
    DateTime ExpiresUtc,
    bool ScanTruncated,
    IReadOnlyList<SmartFolderPlanItem> Items,
    string Summary)
{
    public int ReadyCount => Items.Count(i => i.Status == SmartFolderPlanItemStatus.Ready);
    public int BlockedCount => Items.Count(i => i.Status is SmartFolderPlanItemStatus.BlockedReparsePoint or SmartFolderPlanItemStatus.BlockedUnsafePath);
    public int SkippedCount => Items.Count - ReadyCount - BlockedCount;
}

public sealed class SmartFolderApprovalToken
{
    private int _consumed;

    public string TokenId { get; } = Guid.NewGuid().ToString("N");
    public string PlanId { get; }
    public string RootDirectory { get; }
    public IReadOnlySet<string> ApprovedItemIds { get; }
    public DateTime IssuedUtc { get; }
    public DateTime ExpiresUtc { get; }
    public bool IsConsumed => Volatile.Read(ref _consumed) != 0;

    internal SmartFolderApprovalToken(string planId, string rootDirectory, IEnumerable<string> approvedItemIds, DateTime issuedUtc, DateTime expiresUtc)
    {
        PlanId = planId;
        RootDirectory = rootDirectory;
        ApprovedItemIds = new HashSet<string>(approvedItemIds, StringComparer.OrdinalIgnoreCase);
        IssuedUtc = issuedUtc;
        ExpiresUtc = expiresUtc;
    }

    internal bool TryConsume() => Interlocked.CompareExchange(ref _consumed, 1, 0) == 0;
}

public sealed record SmartFolderCommitItemOutcome(
    string ItemId,
    string SourcePath,
    string DestinationPath,
    SmartFolderCommitItemStatus Status,
    string Reason);

public sealed record SmartFolderCommitResult(
    bool Accepted,
    string? BatchId,
    string PlanId,
    string RootDirectory,
    int MovedCount,
    int SkippedCount,
    int FailedOrRefusedCount,
    IReadOnlyList<SmartFolderCommitItemOutcome> Outcomes,
    string Message);

public sealed class SmartFolderJournalEntry
{
    public string EntryId { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string OriginalSourcePath { get; set; } = string.Empty;
    public string MovedDestinationPath { get; set; } = string.Empty;
    public string MatchedRuleName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime LastWriteUtc { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public bool IsUndone { get; set; }
    public DateTime? UndoneUtc { get; set; }
    public string LastStatus { get; set; } = "Moved";

    public SmartFolderJournalEntry Clone() => new()
    {
        EntryId = EntryId,
        OriginalSourcePath = OriginalSourcePath,
        MovedDestinationPath = MovedDestinationPath,
        MatchedRuleName = MatchedRuleName,
        SizeBytes = SizeBytes,
        LastWriteUtc = LastWriteUtc,
        Sha256 = Sha256,
        IsUndone = IsUndone,
        UndoneUtc = UndoneUtc,
        LastStatus = LastStatus
    };
}

public sealed class SmartFolderJournalBatch
{
    public string BatchId { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string PlanId { get; set; } = string.Empty;
    public string RootDirectory { get; set; } = string.Empty;
    public DateTime CommittedUtc { get; set; } = DateTime.UtcNow;
    public List<SmartFolderJournalEntry> Entries { get; set; } = [];

    public bool HasPendingUndoEntries => Entries.Any(e => !e.IsUndone);

    public SmartFolderJournalBatch Clone() => new()
    {
        BatchId = BatchId,
        PlanId = PlanId,
        RootDirectory = RootDirectory,
        CommittedUtc = CommittedUtc,
        Entries = Entries.Select(e => e.Clone()).ToList()
    };
}

public sealed class SmartFolderJournalStore
{
    public List<SmartFolderJournalBatch> Batches { get; set; } = [];
}

public sealed record SmartFolderUndoItemOutcome(
    string EntryId,
    string MovedDestinationPath,
    string OriginalSourcePath,
    SmartFolderUndoItemStatus Status,
    string Reason);

public sealed record SmartFolderUndoResult(
    bool FoundBatch,
    string? BatchId,
    int UndoneCount,
    int ConflictOrFailedCount,
    int AlreadyUndoneCount,
    IReadOnlyList<SmartFolderUndoItemOutcome> Outcomes,
    string Message);

/// <summary>
/// Strict path, traversal, UNC, reserved-name, reparse-point, symlink, junction, and root-containment guard
/// for V3.0 Smart Folders (Feature #11).
/// </summary>
public static class SmartFolderPathGuard
{
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static bool IsUncOrDevicePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;
        string p = path.Trim();
        return p.StartsWith("\\\\", StringComparison.Ordinal) ||
               p.StartsWith("//", StringComparison.Ordinal) ||
               p.Contains('\0');
    }

    public static (bool Valid, string CanonicalRoot, string Reason) ValidateAuthorizedRoot(string? rawRoot)
    {
        if (string.IsNullOrWhiteSpace(rawRoot))
            return (false, string.Empty, "RootPathEmpty");
        if (IsUncOrDevicePath(rawRoot))
            return (false, string.Empty, "UncOrDevicePathBlocked");

        string full;
        try { full = Path.GetFullPath(rawRoot.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch { return (false, string.Empty, "InvalidRootPath"); }

        if (IsUncOrDevicePath(full) || full.Length < 3 || full[1] != ':')
            return (false, string.Empty, "NonLocalRootBlocked");

        // Refuse filesystem drive roots (e.g. C:\) to prevent accidental top-level system-drive organization
        if (full.Length <= 3)
            return (false, string.Empty, "DriveRootBlocked");

        if (!Directory.Exists(full))
            return (false, string.Empty, "RootDirectoryNotFound");

        if (IsReparsePointOrSymlink(full))
            return (false, string.Empty, "RootIsReparsePointOrSymlink");

        // Verify no ancestor of root is a reparse point/junction if possible
        if (HasReparsePointInPath(full, stopAtRoot: null))
            return (false, string.Empty, "RootAncestorIsReparsePoint");

        return (true, full, "OK");
    }

    public static (bool Valid, string NormalizedRelative, string Reason) ValidateTargetSubfolder(string? rawSubfolder)
    {
        if (string.IsNullOrWhiteSpace(rawSubfolder))
            return (false, string.Empty, "EmptySubfolder");

        string trimmed = rawSubfolder.Trim();
        if (IsUncOrDevicePath(trimmed) || Path.IsPathRooted(trimmed) || trimmed.Contains(':'))
            return (false, string.Empty, "RootedOrUncSubfolderBlocked");

        var rawSegments = trimmed.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (rawSegments.Length == 0 || rawSegments.Length > 4)
            return (false, string.Empty, "InvalidSubfolderDepth");

        var invalidChars = Path.GetInvalidFileNameChars();
        var clean = new List<string>(rawSegments.Length);
        foreach (string seg in rawSegments)
        {
            string s = seg.Trim();
            if (string.IsNullOrEmpty(s) || s == "." || s == ".." || s.Contains("..", StringComparison.Ordinal))
                return (false, string.Empty, "PathTraversalBlocked");
            if (s.EndsWith('.') || s.EndsWith(' '))
                return (false, string.Empty, "TrailingDotOrSpaceBlocked");
            if (s.IndexOfAny(invalidChars) >= 0)
                return (false, string.Empty, "InvalidPathCharacters");
            string baseName = Path.GetFileNameWithoutExtension(s);
            if (ReservedDeviceNames.Contains(s) || ReservedDeviceNames.Contains(baseName))
                return (false, string.Empty, "ReservedDeviceNameBlocked");
            clean.Add(s);
        }

        return (true, Path.Combine(clean.ToArray()), "OK");
    }

    public static bool IsStrictlyWithinRoot(string candidateFullPath, string canonicalRoot)
    {
        if (string.IsNullOrWhiteSpace(candidateFullPath) || string.IsNullOrWhiteSpace(canonicalRoot))
            return false;
        if (IsUncOrDevicePath(candidateFullPath) || IsUncOrDevicePath(canonicalRoot))
            return false;

        string rootNorm = Path.GetFullPath(canonicalRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string candNorm = Path.GetFullPath(candidateFullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (candNorm.Equals(rootNorm, StringComparison.OrdinalIgnoreCase))
            return false;

        string prefix = rootNorm + Path.DirectorySeparatorChar;
        return candNorm.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsReparsePointOrSymlink(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0) return true;
                var fi = new FileInfo(path);
                if (!string.IsNullOrWhiteSpace(fi.LinkTarget)) return true;
            }
            else if (Directory.Exists(path))
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0) return true;
                var di = new DirectoryInfo(path);
                if (!string.IsNullOrWhiteSpace(di.LinkTarget)) return true;
            }
        }
        catch
        {
            // Fail closed if attributes cannot be inspected!
            return true;
        }
        return false;
    }

    /// <summary>
    /// Checks every existing path segment from `path` upward to `stopAtRoot` (or drive root if null)
    /// for reparse points / symlinks / junctions.
    /// </summary>
    public static bool HasReparsePointInPath(string path, string? stopAtRoot)
    {
        try
        {
            string cur = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string? rootNorm = string.IsNullOrWhiteSpace(stopAtRoot)
                ? null
                : Path.GetFullPath(stopAtRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            while (!string.IsNullOrEmpty(cur))
            {
                if (File.Exists(cur) || Directory.Exists(cur))
                {
                    if (IsReparsePointOrSymlink(cur))
                        return true;
                }

                if (rootNorm is not null && cur.Equals(rootNorm, StringComparison.OrdinalIgnoreCase))
                    break;

                string? parent = Path.GetDirectoryName(cur);
                if (string.IsNullOrEmpty(parent) || parent.Equals(cur, StringComparison.OrdinalIgnoreCase))
                    break;
                cur = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                // Don't inspect bare drive root like "C:"
                if (cur.Length <= 2 && cur.EndsWith(':'))
                    break;
            }
            return false;
        }
        catch
        {
            return true; // Fail closed!
        }
    }

    public static (bool Valid, string DestinationPath, string Reason) ValidateMoveEndpoints(
        string canonicalRoot,
        string sourceFullPath,
        string destinationFullPath)
    {
        if (IsUncOrDevicePath(sourceFullPath) || IsUncOrDevicePath(destinationFullPath))
            return (false, string.Empty, "UncOrDevicePathBlocked");

        string srcNorm;
        string dstNorm;
        try
        {
            srcNorm = Path.GetFullPath(sourceFullPath);
            dstNorm = Path.GetFullPath(destinationFullPath);
        }
        catch
        {
            return (false, string.Empty, "InvalidPathFormat");
        }

        if (!IsStrictlyWithinRoot(srcNorm, canonicalRoot) || !IsStrictlyWithinRoot(dstNorm, canonicalRoot))
            return (false, string.Empty, "EscapesAllowedRoot");

        if (srcNorm.Equals(dstNorm, StringComparison.OrdinalIgnoreCase))
            return (false, string.Empty, "SelfMoveBlocked");

        if (HasReparsePointInPath(srcNorm, canonicalRoot))
            return (false, string.Empty, "SourceReparsePointBlocked");

        if (HasReparsePointInPath(dstNorm, canonicalRoot))
            return (false, string.Empty, "DestinationReparsePointBlocked");

        return (true, dstNorm, "OK");
    }

    public static string ComputeFileSha256(string filePath, CancellationToken ct = default)
    {
        using var sha = SHA256.Create();
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        byte[] buffer = new byte[65536];
        int read;
        while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            sha.TransformBlock(buffer, 0, read, null, 0);
        }
        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash ?? []);
    }
}

/// <summary>
/// V3.0 Smart Folders service (Feature #11):
/// - Strict opt-in OFF default, empty authorized roots by default (NEVER scans Downloads or private folders).
/// - User-defined rules with priority ordering, dry-run preview showing exact source -> destination plans,
///   single-use expiring approval token, full per-file TOCTOU revalidation before every committed move.
/// - ZERO deletion anywhere: never deletes or overwrites files.
/// - Durable bounded undo journal with SHA-256 content-integrity &amp; target-occupancy conflict refusal.
/// - Safe opt-in event-driven FileSystemWatcher with bounded debounce that ONLY produces preview plans.
/// </summary>
public sealed class SmartFoldersService : IIk4rusService
{
    public const int MaxScanFiles = 2000;
    public const int MaxJournalBatches = 50;
    public const int MaxJournalTotalEntries = 2000;
    public const int MaxAutoRenameAttempts = 100;
    public static readonly TimeSpan PlanValidityWindow = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _configPath;
    private readonly string _journalPath;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _debounceTokens = new(StringComparer.OrdinalIgnoreCase);

    private SmartFoldersConfig _config = new();
    private SmartFolderJournalStore _journal = new();
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;
    private bool _disposed;

    public string ServiceId => "SmartFoldersService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => (ConfigChanged?.GetInvocationList().Length ?? 0) + (PreviewPlanReady?.GetInvocationList().Length ?? 0) + (JournalChanged?.GetInvocationList().Length ?? 0);
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled { get { lock (_gate) return _config.Enabled; } }
    public int ActiveWatcherCount { get { lock (_gate) return _watchers.Count; } }

    public event Action? ConfigChanged;
    public event Action<SmartFolderPlan>? PreviewPlanReady;
    public event Action? JournalChanged;

    public SmartFoldersService(string dataDirectory, bool enabled = false)
    {
        _configPath = Path.Combine(dataDirectory, "smart_folders.json");
        _journalPath = Path.Combine(dataDirectory, "smart_folders_journal.json");

        Load();
        if (_config.Rules.Count == 0)
            _config.Rules = CreateDefaultTemplateRules();

        if (enabled && !_config.Enabled)
            _config.Enabled = true;

        _state = _config.Enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
    }

    public static List<SmartFolderRule> CreateDefaultTemplateRules() =>
    [
        new()
        {
            Id = "rule-images",
            Name = "Images",
            Enabled = true,
            Priority = 10,
            TargetSubfolder = "Images",
            Extensions = [".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".tif", ".tiff", ".svg"]
        },
        new()
        {
            Id = "rule-docs",
            Name = "Documents",
            Enabled = true,
            Priority = 20,
            TargetSubfolder = "Documents",
            Extensions = [".pdf", ".txt", ".md", ".csv", ".tsv", ".docx", ".xlsx", ".pptx", ".rtf", ".odt"]
        },
        new()
        {
            Id = "rule-archives",
            Name = "Archives",
            Enabled = true,
            Priority = 30,
            TargetSubfolder = "Archives",
            Extensions = [".zip", ".7z", ".rar", ".tar", ".gz"]
        },
        new()
        {
            Id = "rule-media",
            Name = "Media",
            Enabled = true,
            Priority = 40,
            TargetSubfolder = "Media",
            Extensions = [".mp3", ".wav", ".flac", ".m4a", ".ogg", ".mp4", ".mkv", ".webm", ".mov"]
        },
        new()
        {
            Id = "rule-code",
            Name = "Code",
            Enabled = true,
            Priority = 50,
            TargetSubfolder = "Code",
            Extensions = [".cs", ".json", ".xml", ".yaml", ".yml", ".py", ".js", ".ts", ".html", ".css", ".sql"]
        }
    ];

    public SmartFoldersConfig GetConfig()
    {
        lock (_gate) return _config.Clone();
    }

    public IReadOnlyList<SmartFolderJournalBatch> GetJournalBatches()
    {
        lock (_gate) return _journal.Batches.Select(b => b.Clone()).ToList();
    }

    public void UpdateConfig(SmartFoldersConfig updated)
    {
        if (updated is null) return;
        lock (_gate)
        {
            var clean = updated.Clone();
            clean.WatchDebounceMs = Math.Clamp(clean.WatchDebounceMs <= 0 ? 400 : clean.WatchDebounceMs, 150, 3000);
            clean.PreviewOnlyDefault = true; // Enforce preview-only watching invariant
            clean.AuthorizedRoots = clean.AuthorizedRoots
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => r.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            clean.Rules = clean.Rules
                .Where(r => r is not null && !string.IsNullOrWhiteSpace(r.Name))
                .Select(NormalizeRule)
                .ToList();

            _config = clean;
            _state = _config.Enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
            SaveConfigLocked();
        }

        ReconcileWatchers();
        ConfigChanged?.Invoke();
    }

    public void SetEnabled(bool enabled)
    {
        var cfg = GetConfig();
        if (cfg.Enabled == enabled) return;
        cfg.Enabled = enabled;
        UpdateConfig(cfg);
    }

    public (bool Added, string Reason) AddAuthorizedRoot(string folderPath)
    {
        var check = SmartFolderPathGuard.ValidateAuthorizedRoot(folderPath);
        if (!check.Valid) return (false, check.Reason);

        var cfg = GetConfig();
        if (!cfg.AuthorizedRoots.Any(r => r.Equals(check.CanonicalRoot, StringComparison.OrdinalIgnoreCase)))
        {
            cfg.AuthorizedRoots.Add(check.CanonicalRoot);
            UpdateConfig(cfg);
        }
        return (true, "OK");
    }

    public bool RemoveAuthorizedRoot(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return false;
        var cfg = GetConfig();
        int removed = cfg.AuthorizedRoots.RemoveAll(r => r.Equals(folderPath.Trim(), StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            UpdateConfig(cfg);
            return true;
        }
        return false;
    }

    public (bool Saved, string Reason) UpsertRule(SmartFolderRule rule)
    {
        if (rule is null || string.IsNullOrWhiteSpace(rule.Name))
            return (false, "RuleNameRequired");

        var subCheck = SmartFolderPathGuard.ValidateTargetSubfolder(rule.TargetSubfolder);
        if (!subCheck.Valid)
            return (false, subCheck.Reason);

        var normalized = NormalizeRule(rule);
        normalized.TargetSubfolder = subCheck.NormalizedRelative;

        var cfg = GetConfig();
        int idx = cfg.Rules.FindIndex(r => r.Id.Equals(normalized.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) cfg.Rules[idx] = normalized;
        else cfg.Rules.Add(normalized);
        UpdateConfig(cfg);
        return (true, "OK");
    }

    public bool DeleteRule(string ruleId)
    {
        if (string.IsNullOrWhiteSpace(ruleId)) return false;
        var cfg = GetConfig();
        int removed = cfg.Rules.RemoveAll(r => r.Id.Equals(ruleId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            UpdateConfig(cfg);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Builds a read-only dry-run preview plan for an explicitly authorized folder.
    /// Moves ZERO files. Computes SHA-256 fingerprints and flags collisions, reparse points,
    /// unsafe rule targets, and temp/system files honestly.
    /// </summary>
    public Task<SmartFolderPlan> BuildPreviewPlanAsync(string rootDirectory, CancellationToken ct = default) =>
        Task.Run(() => BuildPreviewPlanCore(rootDirectory, ct), ct);

    private SmartFolderPlan BuildPreviewPlanCore(string rootDirectory, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var now = DateTime.UtcNow;
        string planId = Guid.NewGuid().ToString("N")[..12];

        SmartFoldersConfig cfg;
        lock (_gate) cfg = _config.Clone();

        var rootCheck = SmartFolderPathGuard.ValidateAuthorizedRoot(rootDirectory);
        if (!rootCheck.Valid)
        {
            return new SmartFolderPlan(planId, rootDirectory ?? string.Empty, now, now.Add(PlanValidityWindow), false, [],
                $"Root rejected ({rootCheck.Reason})");
        }

        string canonicalRoot = rootCheck.CanonicalRoot;
        bool isAuthorized = cfg.AuthorizedRoots.Any(r =>
            r.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
             .Equals(canonicalRoot, StringComparison.OrdinalIgnoreCase));
        if (!isAuthorized)
        {
            return new SmartFolderPlan(planId, canonicalRoot, now, now.Add(PlanValidityWindow), false, [],
                "RootNotAuthorized");
        }

        var activeRules = cfg.Rules
            .Where(r => r.Enabled)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var items = new List<SmartFolderPlanItem>();
        var plannedDestinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool truncated = false;
        int seen = 0;

        foreach (string filePath in Directory.EnumerateFiles(canonicalRoot, "*", SearchOption.TopDirectoryOnly))
        {
            ct.ThrowIfCancellationRequested();
            seen++;
            if (seen > MaxScanFiles)
            {
                truncated = true;
                break;
            }

            string fileName = Path.GetFileName(filePath);
            string itemId = Guid.NewGuid().ToString("N")[..10];

            // 1. Reparse point / symlink guard on source file
            if (SmartFolderPathGuard.IsReparsePointOrSymlink(filePath))
            {
                items.Add(new SmartFolderPlanItem(itemId, filePath, string.Empty, fileName, null, null, string.Empty,
                    0, DateTime.MinValue, string.Empty, SmartFolderPlanItemStatus.BlockedReparsePoint, "SourceIsReparsePointOrSymlink"));
                continue;
            }

            FileInfo fi;
            try { fi = new FileInfo(filePath); }
            catch
            {
                items.Add(new SmartFolderPlanItem(itemId, filePath, string.Empty, fileName, null, null, string.Empty,
                    0, DateTime.MinValue, string.Empty, SmartFolderPlanItemStatus.BlockedUnsafePath, "UnableToInspectFile"));
                continue;
            }

            // 2. Prevent misclassification of temp/in-progress downloads & hidden/system files
            if (DownloadManagerService.IsTemporaryDownloadFile(fileName))
            {
                items.Add(new SmartFolderPlanItem(itemId, fi.FullName, string.Empty, fileName, null, null, string.Empty,
                    fi.Length, fi.LastWriteTimeUtc, string.Empty, SmartFolderPlanItemStatus.SkippedTempOrSystem, "TemporaryOrSystemFile"));
                continue;
            }

            if (cfg.SkipHiddenAndSystemFiles && ((fi.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0))
            {
                items.Add(new SmartFolderPlanItem(itemId, fi.FullName, string.Empty, fileName, null, null, string.Empty,
                    fi.Length, fi.LastWriteTimeUtc, string.Empty, SmartFolderPlanItemStatus.SkippedHiddenOrSystem, "HiddenOrSystemFile"));
                continue;
            }

            // 3. Match first enabled rule by priority
            var matched = activeRules.FirstOrDefault(r => RuleMatchesFile(r, fi));
            if (matched is null)
            {
                items.Add(new SmartFolderPlanItem(itemId, fi.FullName, string.Empty, fileName, null, null, string.Empty,
                    fi.Length, fi.LastWriteTimeUtc, string.Empty, SmartFolderPlanItemStatus.SkippedNoRule, "NoMatchingRule"));
                continue;
            }

            // 4. Validate target subfolder strictly
            var subCheck = SmartFolderPathGuard.ValidateTargetSubfolder(matched.TargetSubfolder);
            if (!subCheck.Valid)
            {
                items.Add(new SmartFolderPlanItem(itemId, fi.FullName, string.Empty, fileName, matched.Id, matched.Name, matched.TargetSubfolder,
                    fi.Length, fi.LastWriteTimeUtc, string.Empty, SmartFolderPlanItemStatus.BlockedUnsafePath, subCheck.Reason));
                continue;
            }

            string targetDir = Path.Combine(canonicalRoot, subCheck.NormalizedRelative);
            string candidateDest = Path.Combine(targetDir, fileName);

            // 5. Endpoint & reparse validation
            var epCheck = SmartFolderPathGuard.ValidateMoveEndpoints(canonicalRoot, fi.FullName, candidateDest);
            if (!epCheck.Valid)
            {
                var st = epCheck.Reason.Contains("Reparse", StringComparison.OrdinalIgnoreCase)
                    ? SmartFolderPlanItemStatus.BlockedReparsePoint
                    : epCheck.Reason == "SelfMoveBlocked"
                        ? SmartFolderPlanItemStatus.SkippedSelfMove
                        : SmartFolderPlanItemStatus.BlockedUnsafePath;
                items.Add(new SmartFolderPlanItem(itemId, fi.FullName, candidateDest, fileName, matched.Id, matched.Name, subCheck.NormalizedRelative,
                    fi.Length, fi.LastWriteTimeUtc, string.Empty, st, epCheck.Reason));
                continue;
            }

            // 6. Collision check (both against disk AND against earlier planned items in this same batch!)
            string resolvedDest = epCheck.DestinationPath;
            bool existsOnDisk = File.Exists(resolvedDest) || Directory.Exists(resolvedDest);
            bool collidesInBatch = plannedDestinations.Contains(resolvedDest);
            if (existsOnDisk || collidesInBatch)
            {
                if (cfg.CollisionPolicy == SmartFolderCollisionPolicy.SkipOnCollision)
                {
                    items.Add(new SmartFolderPlanItem(itemId, fi.FullName, resolvedDest, fileName, matched.Id, matched.Name, subCheck.NormalizedRelative,
                        fi.Length, fi.LastWriteTimeUtc, string.Empty, SmartFolderPlanItemStatus.SkippedCollision, "DestinationAlreadyExists"));
                    continue;
                }

                string? renamed = TryFindUniqueRenamedPath(targetDir, fileName, plannedDestinations);
                if (renamed is null)
                {
                    items.Add(new SmartFolderPlanItem(itemId, fi.FullName, resolvedDest, fileName, matched.Id, matched.Name, subCheck.NormalizedRelative,
                        fi.Length, fi.LastWriteTimeUtc, string.Empty, SmartFolderPlanItemStatus.SkippedCollision, "AutoRenameCapExceeded"));
                    continue;
                }
                resolvedDest = renamed;
            }

            // 7. Compute content hash for pre-commit TOCTOU revalidation and undo integrity verification
            string hash;
            try { hash = SmartFolderPathGuard.ComputeFileSha256(fi.FullName, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                items.Add(new SmartFolderPlanItem(itemId, fi.FullName, resolvedDest, fileName, matched.Id, matched.Name, subCheck.NormalizedRelative,
                    fi.Length, fi.LastWriteTimeUtc, string.Empty, SmartFolderPlanItemStatus.BlockedUnsafePath, $"HashReadFailed:{ex.Message}"));
                continue;
            }

            plannedDestinations.Add(resolvedDest);
            items.Add(new SmartFolderPlanItem(
                ItemId: itemId,
                SourcePath: fi.FullName,
                DestinationPath: resolvedDest,
                FileName: fileName,
                MatchedRuleId: matched.Id,
                MatchedRuleName: matched.Name,
                CategorySubfolder: subCheck.NormalizedRelative,
                SourceSizeBytes: fi.Length,
                SourceLastWriteUtc: fi.LastWriteTimeUtc,
                SourceSha256: hash,
                Status: SmartFolderPlanItemStatus.Ready,
                Reason: "Ready"));
        }

        int ready = items.Count(i => i.Status == SmartFolderPlanItemStatus.Ready);
        int blocked = items.Count(i => i.Status is SmartFolderPlanItemStatus.BlockedReparsePoint or SmartFolderPlanItemStatus.BlockedUnsafePath);
        string summary = $"Ready: {ready}, Blocked: {blocked}, Skipped: {items.Count - ready - blocked}";

        return new SmartFolderPlan(planId, canonicalRoot, now, now.Add(PlanValidityWindow), truncated, items, summary);
    }

    /// <summary>
    /// Issues a single-use, expiring explicit user approval token bound to a specific preview plan
    /// and specific selected Ready item IDs.
    /// </summary>
    public SmartFolderApprovalToken IssueApprovalToken(SmartFolderPlan plan, IEnumerable<string>? selectedItemIds = null)
    {
        var readyIds = plan.Items
            .Where(i => i.Status == SmartFolderPlanItemStatus.Ready)
            .Select(i => i.ItemId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        IEnumerable<string> chosen = selectedItemIds is null
            ? readyIds
            : selectedItemIds.Where(id => readyIds.Contains(id));

        var now = DateTime.UtcNow;
        var exp = plan.ExpiresUtc > now ? plan.ExpiresUtc : now.AddMinutes(5);
        return new SmartFolderApprovalToken(plan.PlanId, plan.RootDirectory, chosen, now, exp);
    }

    /// <summary>
    /// Executes ONLY explicitly approved items from a preview plan, revalidating EVERY path,
    /// reparse point, root containment, file SHA-256 fingerprint, and destination non-existence
    /// immediately before each move. NEVER overwrites or deletes. Records every succeeded move
    /// in the durable bounded undo journal.
    /// </summary>
    public Task<SmartFolderCommitResult> ExecuteApprovedPlanAsync(
        SmartFolderPlan plan,
        SmartFolderApprovalToken? approvalToken,
        CancellationToken ct = default) =>
        Task.Run(() => ExecuteApprovedPlanCore(plan, approvalToken, ct), ct);

    private SmartFolderCommitResult ExecuteApprovedPlanCore(
        SmartFolderPlan plan,
        SmartFolderApprovalToken? approvalToken,
        CancellationToken ct)
    {
        if (plan is null)
            return new SmartFolderCommitResult(false, null, string.Empty, string.Empty, 0, 0, 0, [], "PlanMissing");

        bool enabled;
        bool rootAuthorized;
        lock (_gate)
        {
            enabled = _config.Enabled;
            rootAuthorized = _config.AuthorizedRoots.Any(r =>
                r.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                 .Equals(plan.RootDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase));
        }

        if (!enabled)
            return new SmartFolderCommitResult(false, null, plan.PlanId, plan.RootDirectory, 0, 0, 0, [], "SmartFoldersDisabled");

        if (!rootAuthorized)
            return new SmartFolderCommitResult(false, null, plan.PlanId, plan.RootDirectory, 0, 0, 0, [], "RootNotAuthorized");

        if (approvalToken is null)
            return new SmartFolderCommitResult(false, null, plan.PlanId, plan.RootDirectory, 0, 0, 0, [], "ExplicitApprovalTokenRequired");

        if (!approvalToken.PlanId.Equals(plan.PlanId, StringComparison.Ordinal))
            return new SmartFolderCommitResult(false, null, plan.PlanId, plan.RootDirectory, 0, 0, 0, [], "ApprovalTokenPlanMismatch");

        var now = DateTime.UtcNow;
        if (now > approvalToken.ExpiresUtc || now > plan.ExpiresUtc)
            return new SmartFolderCommitResult(false, null, plan.PlanId, plan.RootDirectory, 0, 0, 0, [], "ApprovalTokenExpired");

        if (!approvalToken.TryConsume())
            return new SmartFolderCommitResult(false, null, plan.PlanId, plan.RootDirectory, 0, 0, 0, [], "ApprovalTokenAlreadyConsumed");

        if (approvalToken.ApprovedItemIds.Count == 0)
            return new SmartFolderCommitResult(false, null, plan.PlanId, plan.RootDirectory, 0, 0, 0, [], "NoApprovedItems");

        // Revalidate root right before execution
        var rootCheck = SmartFolderPathGuard.ValidateAuthorizedRoot(plan.RootDirectory);
        if (!rootCheck.Valid)
            return new SmartFolderCommitResult(false, null, plan.PlanId, plan.RootDirectory, 0, 0, 0, [], $"RootRevalidationFailed:{rootCheck.Reason}");

        string canonicalRoot = rootCheck.CanonicalRoot;
        var batch = new SmartFolderJournalBatch
        {
            PlanId = plan.PlanId,
            RootDirectory = canonicalRoot,
            CommittedUtc = DateTime.UtcNow
        };

        var outcomes = new List<SmartFolderCommitItemOutcome>(plan.Items.Count);
        int moved = 0, skipped = 0, failed = 0;

        foreach (var item in plan.Items)
        {
            ct.ThrowIfCancellationRequested();

            if (item.Status != SmartFolderPlanItemStatus.Ready)
            {
                skipped++;
                outcomes.Add(new(item.ItemId, item.SourcePath, item.DestinationPath, SmartFolderCommitItemStatus.SkippedNotReady, item.Reason));
                continue;
            }

            if (!approvalToken.ApprovedItemIds.Contains(item.ItemId))
            {
                skipped++;
                outcomes.Add(new(item.ItemId, item.SourcePath, item.DestinationPath, SmartFolderCommitItemStatus.SkippedNotApproved, "NotSelectedByUser"));
                continue;
            }

            // TOCTOU Revalidation 1: Endpoints, root containment, and reparse points/symlinks/junctions
            var epCheck = SmartFolderPathGuard.ValidateMoveEndpoints(canonicalRoot, item.SourcePath, item.DestinationPath);
            if (!epCheck.Valid)
            {
                failed++;
                outcomes.Add(new(item.ItemId, item.SourcePath, item.DestinationPath, SmartFolderCommitItemStatus.RefusedUnsafeOrReparse, epCheck.Reason));
                continue;
            }

            // TOCTOU Revalidation 2: Source still exists and is NOT a symlink/reparse point
            if (!File.Exists(item.SourcePath))
            {
                failed++;
                outcomes.Add(new(item.ItemId, item.SourcePath, item.DestinationPath, SmartFolderCommitItemStatus.RefusedSourceMissing, "SourceMissingBeforeMove"));
                continue;
            }

            // TOCTOU Revalidation 3: Source file size, mtime, and SHA-256 unchanged since preview plan!
            try
            {
                var fi = new FileInfo(item.SourcePath);
                if (fi.Length != item.SourceSizeBytes || fi.LastWriteTimeUtc != item.SourceLastWriteUtc)
                {
                    failed++;
                    outcomes.Add(new(item.ItemId, item.SourcePath, item.DestinationPath, SmartFolderCommitItemStatus.RefusedSourceModified, "SourceMetadataChangedSincePlan"));
                    continue;
                }
                string liveHash = SmartFolderPathGuard.ComputeFileSha256(item.SourcePath, ct);
                if (!liveHash.Equals(item.SourceSha256, StringComparison.OrdinalIgnoreCase))
                {
                    failed++;
                    outcomes.Add(new(item.ItemId, item.SourcePath, item.DestinationPath, SmartFolderCommitItemStatus.RefusedSourceModified, "SourceHashChangedSincePlan"));
                    continue;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                failed++;
                outcomes.Add(new(item.ItemId, item.SourcePath, item.DestinationPath, SmartFolderCommitItemStatus.FailedIo, $"SourceReadError:{ex.Message}"));
                continue;
            }

            // TOCTOU Revalidation 4: Destination still unoccupied!
            if (File.Exists(epCheck.DestinationPath) || Directory.Exists(epCheck.DestinationPath))
            {
                failed++;
                outcomes.Add(new(item.ItemId, item.SourcePath, epCheck.DestinationPath, SmartFolderCommitItemStatus.RefusedDestinationOccupied, "DestinationAppearedBeforeMove"));
                continue;
            }

            // Create target subfolder safely (checking every segment is non-reparse inside canonicalRoot)
            string? destDir = Path.GetDirectoryName(epCheck.DestinationPath);
            if (string.IsNullOrWhiteSpace(destDir) || !EnsureSafeDirectoryWithinRoot(canonicalRoot, destDir))
            {
                failed++;
                outcomes.Add(new(item.ItemId, item.SourcePath, epCheck.DestinationPath, SmartFolderCommitItemStatus.RefusedUnsafeOrReparse, "TargetDirectorySafetyFailed"));
                continue;
            }

            // Non-overwriting move (NEVER deletes or overwrites!)
            try
            {
                File.Move(item.SourcePath, epCheck.DestinationPath, overwrite: false);
                moved++;
                batch.Entries.Add(new SmartFolderJournalEntry
                {
                    OriginalSourcePath = item.SourcePath,
                    MovedDestinationPath = epCheck.DestinationPath,
                    MatchedRuleName = item.MatchedRuleName ?? string.Empty,
                    SizeBytes = item.SourceSizeBytes,
                    LastWriteUtc = item.SourceLastWriteUtc,
                    Sha256 = item.SourceSha256,
                    IsUndone = false,
                    LastStatus = "Moved"
                });
                outcomes.Add(new(item.ItemId, item.SourcePath, epCheck.DestinationPath, SmartFolderCommitItemStatus.Moved, "Moved"));
            }
            catch (Exception ex)
            {
                failed++;
                outcomes.Add(new(item.ItemId, item.SourcePath, epCheck.DestinationPath, SmartFolderCommitItemStatus.FailedIo, ex.Message));
            }
        }

        string? persistedBatchId = null;
        if (batch.Entries.Count > 0)
        {
            persistedBatchId = batch.BatchId;
            lock (_gate)
            {
                _journal.Batches.Insert(0, batch);
                TrimJournalLocked();
                SaveJournalLocked();
            }
            JournalChanged?.Invoke();
        }

        string msg = failed == 0
            ? $"Committed {moved} file(s) safely."
            : $"Partial commit: {moved} moved, {failed} refused/failed, {skipped} skipped.";

        return new SmartFolderCommitResult(true, persistedBatchId, plan.PlanId, canonicalRoot, moved, skipped, failed, outcomes, msg);
    }

    /// <summary>
    /// Durable, conflict-aware undo for the latest (or specified) committed batch.
    /// Refuses to overwrite an occupied original path OR revert a file whose content changed after moving.
    /// Reports partial undo outcomes honestly and keeps unresolved entries in the journal.
    /// </summary>
    public Task<SmartFolderUndoResult> UndoBatchAsync(string? batchId = null, CancellationToken ct = default) =>
        Task.Run(() => UndoBatchCore(batchId, ct), ct);

    private SmartFolderUndoResult UndoBatchCore(string? batchId, CancellationToken ct)
    {
        SmartFolderJournalBatch? targetBatch;
        lock (_gate)
        {
            targetBatch = !string.IsNullOrWhiteSpace(batchId)
                ? _journal.Batches.FirstOrDefault(b => b.BatchId.Equals(batchId.Trim(), StringComparison.OrdinalIgnoreCase))?.Clone()
                : _journal.Batches.FirstOrDefault(b => b.HasPendingUndoEntries)?.Clone();
        }

        if (targetBatch is null)
            return new SmartFolderUndoResult(false, null, 0, 0, 0, [], "NoUndoableBatchFound");

        var rootCheck = SmartFolderPathGuard.ValidateAuthorizedRoot(targetBatch.RootDirectory);
        if (!rootCheck.Valid)
            return new SmartFolderUndoResult(true, targetBatch.BatchId, 0, targetBatch.Entries.Count, 0, [], $"UndoRootInvalid:{rootCheck.Reason}");

        string canonicalRoot = rootCheck.CanonicalRoot;
        var outcomes = new List<SmartFolderUndoItemOutcome>(targetBatch.Entries.Count);
        var updatedStates = new Dictionary<string, (bool Undone, string Status)>(StringComparer.OrdinalIgnoreCase);
        int undone = 0, conflicts = 0, already = 0;

        // Undo in LIFO reverse order
        for (int i = targetBatch.Entries.Count - 1; i >= 0; i--)
        {
            ct.ThrowIfCancellationRequested();
            var entry = targetBatch.Entries[i];

            if (entry.IsUndone)
            {
                already++;
                outcomes.Add(new(entry.EntryId, entry.MovedDestinationPath, entry.OriginalSourcePath, SmartFolderUndoItemStatus.AlreadyUndone, "AlreadyUndone"));
                continue;
            }

            // 1. Revalidate paths & reparse points inside allowed root
            var epCheck = SmartFolderPathGuard.ValidateMoveEndpoints(canonicalRoot, entry.MovedDestinationPath, entry.OriginalSourcePath);
            if (!epCheck.Valid)
            {
                conflicts++;
                updatedStates[entry.EntryId] = (false, $"UndoRefused:{epCheck.Reason}");
                outcomes.Add(new(entry.EntryId, entry.MovedDestinationPath, entry.OriginalSourcePath, SmartFolderUndoItemStatus.RefusedUnsafeOrReparse, epCheck.Reason));
                continue;
            }

            // 2. Verify moved file still exists
            if (!File.Exists(entry.MovedDestinationPath))
            {
                conflicts++;
                updatedStates[entry.EntryId] = (false, "UndoRefusedMissing");
                outcomes.Add(new(entry.EntryId, entry.MovedDestinationPath, entry.OriginalSourcePath, SmartFolderUndoItemStatus.RefusedMovedFileMissing, "MovedFileMissing"));
                continue;
            }

            // 3. Conflict-aware check: verify file content has NOT changed since it was moved!
            try
            {
                var fi = new FileInfo(entry.MovedDestinationPath);
                string liveHash = SmartFolderPathGuard.ComputeFileSha256(entry.MovedDestinationPath, ct);
                if (fi.Length != entry.SizeBytes || !liveHash.Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    conflicts++;
                    updatedStates[entry.EntryId] = (false, "UndoRefusedFileModified");
                    outcomes.Add(new(entry.EntryId, entry.MovedDestinationPath, entry.OriginalSourcePath, SmartFolderUndoItemStatus.RefusedFileModified, "MovedFileModifiedSinceCommit"));
                    continue;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                conflicts++;
                updatedStates[entry.EntryId] = (false, $"UndoReadError:{ex.Message}");
                outcomes.Add(new(entry.EntryId, entry.MovedDestinationPath, entry.OriginalSourcePath, SmartFolderUndoItemStatus.FailedIo, ex.Message));
                continue;
            }

            // 4. Conflict-aware check: original target path MUST NOT be occupied (NEVER overwrite!)
            if (File.Exists(entry.OriginalSourcePath) || Directory.Exists(entry.OriginalSourcePath))
            {
                conflicts++;
                updatedStates[entry.EntryId] = (false, "UndoRefusedTargetOccupied");
                outcomes.Add(new(entry.EntryId, entry.MovedDestinationPath, entry.OriginalSourcePath, SmartFolderUndoItemStatus.RefusedOriginalTargetOccupied, "OriginalTargetOccupied"));
                continue;
            }

            // 5. Safe non-overwriting reverse move
            try
            {
                File.Move(entry.MovedDestinationPath, entry.OriginalSourcePath, overwrite: false);
                undone++;
                updatedStates[entry.EntryId] = (true, "Undone");
                outcomes.Add(new(entry.EntryId, entry.MovedDestinationPath, entry.OriginalSourcePath, SmartFolderUndoItemStatus.Undone, "Undone"));
            }
            catch (Exception ex)
            {
                conflicts++;
                updatedStates[entry.EntryId] = (false, $"UndoIoFailed:{ex.Message}");
                outcomes.Add(new(entry.EntryId, entry.MovedDestinationPath, entry.OriginalSourcePath, SmartFolderUndoItemStatus.FailedIo, ex.Message));
            }
        }

        // Persist updated journal states atomically
        lock (_gate)
        {
            var persisted = _journal.Batches.FirstOrDefault(b => b.BatchId.Equals(targetBatch.BatchId, StringComparison.OrdinalIgnoreCase));
            if (persisted is not null)
            {
                foreach (var e in persisted.Entries)
                {
                    if (updatedStates.TryGetValue(e.EntryId, out var st))
                    {
                        e.IsUndone = st.Undone;
                        e.LastStatus = st.Status;
                        if (st.Undone) e.UndoneUtc = DateTime.UtcNow;
                    }
                }
                SaveJournalLocked();
            }
        }
        JournalChanged?.Invoke();

        string msg = conflicts == 0
            ? $"Undone {undone} file(s) cleanly."
            : $"Partial undo: {undone} undone, {conflicts} conflict/refused.";

        return new SmartFolderUndoResult(true, targetBatch.BatchId, undone, conflicts, already, outcomes, msg);
    }

    /// <summary>
    /// Event-driven opt-in watching for explicitly user-chosen authorized folders ONLY.
    /// Preview-only: watcher triggers bounded debounced BuildPreviewPlanAsync and NEVER commits moves.
    /// </summary>
    public void ReconcileWatchers()
    {
        StopWatchers();

        SmartFoldersConfig cfg;
        lock (_gate)
        {
            if (_disposed || !_config.Enabled || !_config.EnableEventWatching || _config.AuthorizedRoots.Count == 0)
                return;
            cfg = _config.Clone();
        }

        foreach (string rawRoot in cfg.AuthorizedRoots)
        {
            var check = SmartFolderPathGuard.ValidateAuthorizedRoot(rawRoot);
            if (!check.Valid) continue;

            try
            {
                var fsw = new FileSystemWatcher(check.CanonicalRoot)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };
                string capturedRoot = check.CanonicalRoot;
                int debounceMs = cfg.WatchDebounceMs;

                FileSystemEventHandler onFs = (_, _) => ScheduleDebouncedPreview(capturedRoot, debounceMs);
                RenamedEventHandler onRen = (_, _) => ScheduleDebouncedPreview(capturedRoot, debounceMs);

                fsw.Created += onFs;
                fsw.Changed += onFs;
                fsw.Renamed += onRen;

                lock (_gate)
                {
                    if (_disposed) { fsw.Dispose(); return; }
                    _watchers.Add(fsw);
                }
            }
            catch (Exception ex)
            {
                FaultCount++;
                LastError = ex.Message;
            }
        }
    }

    public void StopWatchers()
    {
        List<FileSystemWatcher> toDispose;
        lock (_gate)
        {
            toDispose = [.. _watchers];
            _watchers.Clear();
        }
        foreach (var kv in _debounceTokens)
        {
            try { kv.Value.Cancel(); kv.Value.Dispose(); } catch { }
        }
        _debounceTokens.Clear();

        foreach (var w in toDispose)
        {
            try
            {
                w.EnableRaisingEvents = false;
                w.Dispose();
            }
            catch { }
        }
    }

    private void ScheduleDebouncedPreview(string canonicalRoot, int debounceMs)
    {
        if (_disposed || !IsEnabled) return;
        var nextCts = new CancellationTokenSource();
        var prev = _debounceTokens.AddOrUpdate(canonicalRoot, nextCts, (_, old) =>
        {
            try { old.Cancel(); old.Dispose(); } catch { }
            return nextCts;
        });
        if (!ReferenceEquals(prev, nextCts)) return;

        var token = nextCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(debounceMs, token).ConfigureAwait(false);
                if (token.IsCancellationRequested || _disposed || !IsEnabled) return;
                // Strictly preview-only! NEVER executes any move from watcher events!
                var plan = await BuildPreviewPlanAsync(canonicalRoot, token).ConfigureAwait(false);
                if (!token.IsCancellationRequested)
                    PreviewPlanReady?.Invoke(plan);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                FaultCount++;
                LastError = ex.Message;
            }
        }, CancellationToken.None);
    }

    private static bool RuleMatchesFile(SmartFolderRule rule, FileInfo fi)
    {
        if (!rule.Enabled) return false;

        bool hasAnyCriteria = rule.Extensions.Count > 0 ||
                              !string.IsNullOrWhiteSpace(rule.NameContains) ||
                              !string.IsNullOrWhiteSpace(rule.NamePrefix) ||
                              rule.MinSizeBytes.HasValue ||
                              rule.MaxSizeBytes.HasValue;
        if (!hasAnyCriteria) return false;

        if (rule.Extensions.Count > 0)
        {
            string ext = fi.Extension;
            bool extMatch = rule.Extensions.Any(e =>
                ext.Equals(e.StartsWith('.') ? e : "." + e, StringComparison.OrdinalIgnoreCase));
            if (!extMatch) return false;
        }

        string baseName = Path.GetFileNameWithoutExtension(fi.Name);
        if (!string.IsNullOrWhiteSpace(rule.NamePrefix) &&
            !fi.Name.StartsWith(rule.NamePrefix.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrWhiteSpace(rule.NameContains) &&
            !fi.Name.Contains(rule.NameContains.Trim(), StringComparison.OrdinalIgnoreCase) &&
            !baseName.Contains(rule.NameContains.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        if (rule.MinSizeBytes.HasValue && fi.Length < rule.MinSizeBytes.Value) return false;
        if (rule.MaxSizeBytes.HasValue && fi.Length > rule.MaxSizeBytes.Value) return false;

        return true;
    }

    private static string? TryFindUniqueRenamedPath(string targetDir, string fileName, HashSet<string> batchDestinations)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int n = 2; n <= MaxAutoRenameAttempts + 1; n++)
        {
            string candidate = Path.Combine(targetDir, $"{stem} ({n}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate) && !batchDestinations.Contains(candidate))
                return candidate;
        }
        return null;
    }

    private static bool EnsureSafeDirectoryWithinRoot(string canonicalRoot, string targetDir)
    {
        string targetNorm = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!SmartFolderPathGuard.IsStrictlyWithinRoot(targetNorm, canonicalRoot))
            return false;

        string relative = Path.GetRelativePath(canonicalRoot, targetNorm);
        var parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        string cur = canonicalRoot;
        foreach (string part in parts)
        {
            if (part == "." || part == "..") return false;
            cur = Path.Combine(cur, part);
            if (Directory.Exists(cur))
            {
                if (SmartFolderPathGuard.IsReparsePointOrSymlink(cur))
                    return false;
            }
            else if (File.Exists(cur))
            {
                return false;
            }
            else
            {
                Directory.CreateDirectory(cur);
                if (SmartFolderPathGuard.IsReparsePointOrSymlink(cur))
                    return false;
            }
        }
        return true;
    }

    private static SmartFolderRule NormalizeRule(SmartFolderRule r)
    {
        var c = r.Clone();
        if (string.IsNullOrWhiteSpace(c.Id)) c.Id = Guid.NewGuid().ToString("N")[..10];
        c.Name = c.Name.Trim();
        c.Priority = Math.Clamp(c.Priority, 1, 9999);
        c.Extensions = c.Extensions
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e.Trim().StartsWith('.') ? e.Trim().ToLowerInvariant() : "." + e.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        c.NameContains = c.NameContains?.Trim() ?? string.Empty;
        c.NamePrefix = c.NamePrefix?.Trim() ?? string.Empty;
        return c;
    }

    private void TrimJournalLocked()
    {
        while (_journal.Batches.Count > MaxJournalBatches)
            _journal.Batches.RemoveAt(_journal.Batches.Count - 1);

        int total = _journal.Batches.Sum(b => b.Entries.Count);
        while (total > MaxJournalTotalEntries && _journal.Batches.Count > 1)
        {
            var oldest = _journal.Batches[^1];
            total -= oldest.Entries.Count;
            _journal.Batches.RemoveAt(_journal.Batches.Count - 1);
        }
    }

    private void Load()
    {
        lock (_gate)
        {
            var cfgRes = AtomicJsonStore.LoadWithRecovery<SmartFoldersConfig>(_configPath, JsonOpts);
            if (cfgRes.Value is not null)
                _config = cfgRes.Value;

            var jRes = AtomicJsonStore.LoadWithRecovery<SmartFolderJournalStore>(_journalPath, JsonOpts);
            if (jRes.Value is not null)
                _journal = jRes.Value;
        }
    }

    private void SaveConfigLocked()
    {
        try { AtomicJsonStore.SaveAtomic(_configPath, _config, JsonOpts); }
        catch (Exception ex) { FaultCount++; LastError = ex.Message; }
    }

    private void SaveJournalLocked()
    {
        try { AtomicJsonStore.SaveAtomic(_journalPath, _journal, JsonOpts); }
        catch (Exception ex) { FaultCount++; LastError = ex.Message; }
    }

    public void Start() => SetEnabled(true);
    public void Stop() => StopWatchers();
    public void Pause() => StopWatchers();
    public void Resume() => ReconcileWatchers();

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopWatchers();
        _state = ServiceLifecycleState.Disposed;
    }
}
