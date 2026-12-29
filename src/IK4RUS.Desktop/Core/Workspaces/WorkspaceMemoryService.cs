using System.Diagnostics;
using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Windows;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Core.Workspaces;

public enum RememberedTargetKind
{
    Application,
    Folder
}

/// <summary>
/// Persisted restart-safe entry for Workspace Memory (Feature #5).
/// NEVER stores transient Win32 HWNDs, PIDs, or arbitrary shell command strings.
/// </summary>
public sealed class RememberedWindowEntry
{
    public string Id { get; set; } = "rm-" + Guid.NewGuid().ToString("N")[..8];
    public string DisplayName { get; set; } = string.Empty;
    public RememberedTargetKind Kind { get; set; } = RememberedTargetKind.Application;
    public string ExecutablePath { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string WindowClass { get; set; } = string.Empty;
    public string TitleHint { get; set; } = string.Empty;
    public string MonitorDevice { get; set; } = string.Empty;
    public int MonitorIndex { get; set; }
    public bool WasOnPrimary { get; set; }
    public int SourceWorkX { get; set; }
    public int SourceWorkY { get; set; }
    public int SourceWorkW { get; set; }
    public int SourceWorkH { get; set; }
    public uint SourceDpiX { get; set; } = 96;
    public uint SourceDpiY { get; set; } = 96;
    public int NormalX { get; set; }
    public int NormalY { get; set; }
    public int NormalW { get; set; }
    public int NormalH { get; set; }
    public double RelativeX { get; set; }
    public double RelativeY { get; set; }
    public double RelativeWidth { get; set; } = 0.7;
    public double RelativeHeight { get; set; } = 0.7;
    public TrackedWindowState WindowState { get; set; } = TrackedWindowState.Normal;
    public bool EnabledForRestore { get; set; } = true;

    public LayoutWindowEntry ToLayoutWindowEntry() => new(
        Id: new LayoutWindowIdentity(0, 0, WindowClass ?? string.Empty, ExecutablePath ?? string.Empty),
        Title: TitleHint ?? DisplayName ?? string.Empty,
        MonitorDevice: MonitorDevice ?? string.Empty,
        MonitorIndex: MonitorIndex,
        WasOnPrimary: WasOnPrimary,
        SourceWorkArea: new LayoutArea(SourceWorkX, SourceWorkY, SourceWorkW, SourceWorkH),
        SourceDpiX: SourceDpiX > 0 ? SourceDpiX : 96u,
        SourceDpiY: SourceDpiY > 0 ? SourceDpiY : 96u,
        Bounds: new LayoutArea(NormalX, NormalY, NormalW, NormalH),
        RestorableBounds: new LayoutArea(NormalX, NormalY, NormalW, NormalH),
        WindowState: WindowState,
        RelativeX: RelativeX,
        RelativeY: RelativeY,
        RelativeWidth: RelativeWidth > 0 ? RelativeWidth : 0.7,
        RelativeHeight: RelativeHeight > 0 ? RelativeHeight : 0.7);
}

public sealed class WorkspaceMemorySnapshot
{
    public string Id { get; set; } = "wm-" + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public DateTime CapturedUtc { get; set; } = DateTime.UtcNow;
    public int SnapshotVersion { get; set; } = 1;
    public string? AssociatedSpaceId { get; set; }
    public List<RememberedWindowEntry> Entries { get; set; } = [];
}

public enum WorkspaceStartupPromptStatus
{
    NoArgument,
    Disabled,
    NoSnapshot,
    PromptReady
}

public sealed record WorkspaceStartupPromptOutcome(
    WorkspaceStartupPromptStatus Status,
    string? SnapshotId,
    WorkspaceMemoryRestorePreview? Preview,
    string Message);

/// <summary>
/// Runtime coordinator for `--workspace-restore-prompt` startup arguments and single-instance
/// forwarded restore prompts. Strictly preview/prompt ONLY — NEVER automatically launches apps
/// or moves windows without explicit per-app user approval and a single-use consent token.
/// </summary>
public static class WorkspaceMemoryStartupCoordinator
{
    public const string StartupPromptArgument = "--workspace-restore-prompt";

    public static bool HasStartupRestorePromptArgument(IEnumerable<string>? args)
    {
        if (args is null) return false;
        foreach (string arg in args)
        {
            if (string.Equals(arg?.Trim(), StartupPromptArgument, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static WorkspaceStartupPromptOutcome EvaluateStartupPrompt(
        WorkspaceMemoryService service,
        IEnumerable<string>? args,
        IEnumerable<LayoutWindowEntry>? liveWindows = null,
        Action<WorkspaceMemoryRestorePreview>? openPromptUi = null)
    {
        if (!HasStartupRestorePromptArgument(args))
            return new(WorkspaceStartupPromptStatus.NoArgument, null, null, "NoStartupPromptArgument");

        return EvaluatePromptInvocation(service, liveWindows, openPromptUi);
    }

    public static WorkspaceStartupPromptOutcome EvaluatePromptInvocation(
        WorkspaceMemoryService service,
        IEnumerable<LayoutWindowEntry>? liveWindows = null,
        Action<WorkspaceMemoryRestorePreview>? openPromptUi = null)
    {
        if (service is null || !service.IsEnabled)
            return new(WorkspaceStartupPromptStatus.Disabled, null, null, "WorkspaceMemoryDisabled");

        var latest = service.GetLatestSnapshot();
        if (latest is null || latest.Entries.Count == 0)
            return new(WorkspaceStartupPromptStatus.NoSnapshot, null, null, "NoSnapshotAvailable");

        // Strictly dry-run preview ONLY: zero launches, zero placements, zero consent tokens minted
        var preview = service.PreviewRestore(latest.Id, liveWindows ?? []);
        openPromptUi?.Invoke(preview);
        return new(WorkspaceStartupPromptStatus.PromptReady, latest.Id, preview, "PreviewPromptReady");
    }
}

public sealed record TargetSafetyCheckResult(bool IsAllowed, string? RejectionReason);

public sealed record WorkspaceMemoryRestoreItemPreview(
    RememberedWindowEntry Entry,
    bool IsAllowed,
    bool WillReuseExistingWindow,
    bool WillLaunchNew,
    string Reason);

public sealed record WorkspaceMemoryRestorePreview(
    string SnapshotId,
    string SnapshotName,
    bool ServiceEnabled,
    bool RequiresExplicitConfirmation,
    int ReusableCount,
    int LaunchableCount,
    int BlockedCount,
    IReadOnlyList<WorkspaceMemoryRestoreItemPreview> Items,
    int SnapshotVersion = 1);

public sealed record WorkspaceMemoryRestoreResult(
    bool Executed,
    bool Enabled,
    string SnapshotId,
    int ReusedCount,
    int LaunchedCount,
    int BlockedCount,
    int FailedCount,
    string Reason,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Single-use explicit user consent token minted from a restore preview.
/// Bound to a specific snapshot and explicit per-app entry IDs, with bounded TTL.
/// </summary>
public sealed class WorkspaceRestoreConsentToken
{
    public string TokenId { get; }
    public string SnapshotId { get; }
    public int SnapshotVersion { get; }
    public DateTime SnapshotCapturedUtc { get; }
    public IReadOnlySet<string> ApprovedEntryIds { get; }
    public DateTime IssuedUtc { get; }
    public DateTime ExpiresUtc { get; }
    public bool IsConsumed { get; internal set; }

    internal WorkspaceRestoreConsentToken(
        string snapshotId,
        int snapshotVersion,
        DateTime snapshotCapturedUtc,
        IEnumerable<string> approvedEntryIds,
        DateTime issuedUtc,
        TimeSpan ttl)
    {
        TokenId = "consent-" + Guid.NewGuid().ToString("N")[..12];
        SnapshotId = snapshotId;
        SnapshotVersion = snapshotVersion;
        SnapshotCapturedUtc = snapshotCapturedUtc;
        ApprovedEntryIds = new HashSet<string>(
            approvedEntryIds.Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.OrdinalIgnoreCase);
        IssuedUtc = issuedUtc;
        ExpiresUtc = issuedUtc + ttl;
    }

    public bool IsExpired(DateTime utcNow) => utcNow > ExpiresUtc;
}

public enum WorkspaceRestoreEntryOutcomeKind
{
    ReusedAndPlaced,
    ReusedAlreadyInPlace,
    LaunchedAndPlaced,
    LaunchedAlreadyInPlace,
    LaunchedWindowNotFound,
    BlockedBySafety,
    NotApprovedByUser,
    LaunchFailed,
    PlacementFailed
}

public sealed record WorkspaceRestoreEntryReport(
    string EntryId,
    string DisplayName,
    WorkspaceRestoreEntryOutcomeKind Outcome,
    string Reason,
    nint MatchedHandle,
    int AttemptsUsed);

public sealed record WorkspaceRestoreSessionOptions(
    int MaxRetryAttempts = 5,
    int RetryDelayMs = 300,
    bool RestoreWindowLayout = true);

public sealed record WorkspaceRestoreSessionResult(
    bool Executed,
    bool Enabled,
    string SnapshotId,
    int ReusedCount,
    int LaunchedCount,
    int PlacedCount,
    int UnmatchedAfterRetriesCount,
    int BlockedCount,
    int DeclinedCount,
    int FailedCount,
    int TotalRetryAttempts,
    string Reason,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<WorkspaceRestoreEntryReport> EntryReports);

/// <summary>
/// Injectable startup-registration adapter so dev/tests NEVER mutate the host OS startup registry.
/// </summary>
public interface IWorkspaceStartupAdapter
{
    bool IsRegistered { get; }
    bool TrySetStartupRestorePrompt(bool enable, out string message);
}

public sealed class InMemoryWorkspaceStartupAdapter : IWorkspaceStartupAdapter
{
    public bool IsRegistered { get; private set; }
    public int SetCallCount { get; private set; }

    public bool TrySetStartupRestorePrompt(bool enable, out string message)
    {
        SetCallCount++;
        IsRegistered = enable;
        message = enable ? "Startup restore prompt registered (in-memory)" : "Startup restore prompt removed (in-memory)";
        return true;
    }
}

/// <summary>
/// Live Windows HKCU Run startup prompt adapter — strictly opt-in and NEVER instantiated
/// or invoked automatically during dev/tests. Only adds/removes a safe prompt-only argument
/// (`--workspace-restore-prompt`), never silently auto-launching third-party apps on boot.
/// </summary>
public sealed class Win32WorkspaceStartupAdapter : IWorkspaceStartupAdapter
{
    private const string RunSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "IK4RUS.Desktop.WorkspaceRestorePrompt";
    private readonly string _executablePath;

    public Win32WorkspaceStartupAdapter(string? executablePath = null)
    {
        _executablePath = string.IsNullOrWhiteSpace(executablePath)
            ? AppVersionInfo.ExecutablePath
            : executablePath.Trim();
    }

    public bool IsRegistered
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunSubKeyPath, writable: false);
                return key?.GetValue(ValueName) is string s && !string.IsNullOrWhiteSpace(s);
            }
            catch
            {
                return false;
            }
        }
    }

    public static TargetSafetyCheckResult ValidateStartupExecutablePath(string? executablePath)
    {
        string trimmed = (executablePath ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return new(false, "EmptyStartupExecutable");

        var baseCheck = WorkspaceMemorySafetyValidator.Validate(new RememberedWindowEntry
        {
            Kind = RememberedTargetKind.Application,
            ExecutablePath = trimmed,
            ProcessName = Path.GetFileNameWithoutExtension(trimmed),
            EnabledForRestore = true
        });
        if (!baseCheck.IsAllowed)
            return baseCheck;

        return new(true, null);
    }

    public bool TrySetStartupRestorePrompt(bool enable, out string message)
    {
        if (enable)
        {
            var pathCheck = ValidateStartupExecutablePath(_executablePath);
            if (!pathCheck.IsAllowed)
            {
                message = $"UnsafeStartupExecutable({pathCheck.RejectionReason})";
                return false;
            }
            if (!File.Exists(_executablePath))
            {
                message = "Executable path not found";
                return false;
            }
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunSubKeyPath, writable: true);
            if (key is null)
            {
                message = "HKCU Run key unavailable";
                return false;
            }

            if (enable)
            {
                key.SetValue(ValueName, $"\"{_executablePath}\" {WorkspaceMemoryStartupCoordinator.StartupPromptArgument}", RegistryValueKind.String);
                message = "Opt-in startup restore prompt registered";
            }
            else
            {
                if (key.GetValue(ValueName) is not null)
                    key.DeleteValue(ValueName, throwOnMissingValue: false);
                message = "Startup restore prompt removed";
            }
            return true;
        }
        catch (Exception ex)
        {
            message = $"Startup config failed: {ex.Message}";
            return false;
        }
    }
}

/// <summary>
/// Injectable launcher abstraction so Workspace Memory can be verified end-to-end headlessly
/// without ever spawning real user applications during automated tests.
/// </summary>
public interface IWorkspaceMemoryLauncher
{
    bool TryLaunchSafeApplication(string executablePath, out string? error);
    bool TryOpenSafeFolder(string folderPath, out string? error);
}

/// <summary>
/// Production safe launcher for explicit user-confirmed live Workspace Memory restores.
/// Re-validates every target through WorkspaceMemorySafetyValidator immediately before launch,
/// uses UseShellExecute=false for .exe targets (zero shell interpolation), and never passes
/// arbitrary command-line arguments.
/// </summary>
public sealed class Win32SafeWorkspaceLauncher : IWorkspaceMemoryLauncher
{
    public bool TryLaunchSafeApplication(string executablePath, out string? error)
    {
        error = null;
        var check = WorkspaceMemorySafetyValidator.Validate(new RememberedWindowEntry
        {
            Kind = RememberedTargetKind.Application,
            ExecutablePath = executablePath,
            EnabledForRestore = true
        });
        if (!check.IsAllowed)
        {
            error = check.RejectionReason ?? "BlockedBySafety";
            return false;
        }

        if (!File.Exists(executablePath))
        {
            error = "ExecutableNotFound";
            return false;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = executablePath,
                WorkingDirectory = Path.GetDirectoryName(executablePath) ?? string.Empty,
                UseShellExecute = false
            };
            using var proc = Process.Start(psi);
            return proc is not null;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool TryOpenSafeFolder(string folderPath, out string? error)
    {
        error = null;
        var check = WorkspaceMemorySafetyValidator.Validate(new RememberedWindowEntry
        {
            Kind = RememberedTargetKind.Folder,
            ExecutablePath = folderPath,
            EnabledForRestore = true
        });
        if (!check.IsAllowed)
        {
            error = check.RejectionReason ?? "BlockedBySafety";
            return false;
        }

        if (!Directory.Exists(folderPath))
        {
            error = "FolderNotFound";
            return false;
        }

        try
        {
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            var psi = new ProcessStartInfo
            {
                FileName = explorer,
                UseShellExecute = false
            };
            psi.ArgumentList.Add(folderPath);
            using var proc = Process.Start(psi);
            return proc is not null;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

/// <summary>
/// Strict safety validator for Workspace Memory targets:
/// blocks shells, script interpreters, script file extensions, UNC paths, traversal,
/// and shell metacharacters so Workspace Memory can NEVER perform arbitrary command execution.
/// </summary>
public static class WorkspaceMemorySafetyValidator
{
    private static readonly HashSet<string> BlockedExecutableNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe",
        "mshta.exe", "rundll32.exe", "regsvr32.exe", "certutil.exe", "bitsadmin.exe",
        "msiexec.exe", "schtasks.exe", "net.exe", "net1.exe", "sc.exe", "reg.exe",
        "bash.exe", "wsl.exe", "conhost.exe", "wt.exe", "windowsterminal.exe"
    };

    private static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".vbs", ".vbe", ".js", ".jse",
        ".wsf", ".wsh", ".hta", ".scr", ".pif", ".reg", ".com", ".msi", ".dll", ".cpl"
    };

    private static readonly char[] ForbiddenChars = ['&', '|', ';', '>', '<', '`', '\r', '\n', '\0', '"'];

    public static TargetSafetyCheckResult Validate(
        RememberedWindowEntry entry,
        IReadOnlyCollection<string>? explicitAllowlist = null,
        IReadOnlyCollection<string>? explicitBlocklist = null)
    {
        if (entry is null)
            return new(false, "NullEntry");

        string raw = (entry.ExecutablePath ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(raw))
            return new(false, "EmptyTargetPath");

        if (raw.IndexOfAny(ForbiddenChars) >= 0)
            return new(false, "ForbiddenShellCharacter");

        if (raw.StartsWith(@"\\", StringComparison.Ordinal) || raw.StartsWith("//", StringComparison.Ordinal))
            return new(false, "UncNetworkPathBlocked");

        if (raw.Contains("..", StringComparison.Ordinal))
            return new(false, "PathTraversalBlocked");

        if (!Path.IsPathRooted(raw))
            return new(false, "RelativePathBlocked");

        string fileName = Path.GetFileName(raw);
        if (explicitBlocklist is { Count: > 0 } &&
            (explicitBlocklist.Contains(fileName, StringComparer.OrdinalIgnoreCase) ||
             explicitBlocklist.Contains(entry.ProcessName, StringComparer.OrdinalIgnoreCase)))
        {
            return new(false, "ExplicitlyBlockedByUser");
        }

        if (entry.Kind != RememberedTargetKind.Folder)
        {
            string ext = Path.GetExtension(raw);
            if (BlockedExtensions.Contains(ext))
                return new(false, $"BlockedScriptExtension({ext})");

            if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
                return new(false, "OnlyLocalExeAllowed");

            if (BlockedExecutableNames.Contains(fileName))
                return new(false, $"BlockedShellExecutable({fileName})");

            if (explicitAllowlist is { Count: > 0 })
            {
                bool listed = explicitAllowlist.Any(a =>
                    a.Equals(fileName, StringComparison.OrdinalIgnoreCase) ||
                    a.Equals(raw, StringComparison.OrdinalIgnoreCase) ||
                    a.Equals(entry.ProcessName, StringComparison.OrdinalIgnoreCase));
                if (!listed)
                    return new(false, "NotInUserAllowlist");
            }
        }

        if (!entry.EnabledForRestore)
            return new(false, "DisabledByUser");

        return new(true, null);
    }
}

internal sealed class WorkspaceMemoryStoreDocument
{
    public int FormatVersion { get; set; } = 2;
    public bool RequireExplicitConfirmation { get; set; } = true;
    public bool AutoPromptOnStartup { get; set; } = false;
    public List<string> AllowedApps { get; set; } = [];
    public List<string> BlockedApps { get; set; } = [];
    public List<WorkspaceMemorySnapshot> Snapshots { get; set; } = [];
}

/// <summary>
/// V3.0 Workspace Memory service (Feature #5):
/// - Captures restart-safe working arrangements (never stores transient HWNDs or PIDs).
/// - Strict opt-in disabled-by-default switch, single-use per-app explicit consent tokens,
///   allowlist/blocklist & shell/script rejection, dry-run preview, controlled retry window
///   matching + DPI/monitor-aware layout restore, and injectable startup adapter.
/// - NEVER modifies real host startup settings unless explicitly triggered via a live OS adapter.
/// </summary>
public sealed class WorkspaceMemoryService : IIk4rusService
{
    public const int MaxSnapshots = 12;
    public const int MaxEntriesPerSnapshot = 24;
    public const int MaxAllowedRetryAttempts = 10;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly IWorkspaceStartupAdapter _startupAdapter;
    private readonly IWorkspaceMemoryLauncher? _launcher;

    private readonly List<WorkspaceMemorySnapshot> _snapshots = [];
    private readonly Dictionary<string, WorkspaceRestoreConsentToken> _pendingConsents = new(StringComparer.Ordinal);
    private List<string> _allowedApps = [];
    private List<string> _blockedApps = [];

    private bool _isEnabled;
    private bool _requireExplicitConfirmation = true;
    private bool _autoPromptOnStartup;
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;

    public string ServiceId => "WorkspaceMemoryService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => SnapshotsChanged?.GetInvocationList().Length ?? 0;
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled => _isEnabled;
    public bool RequireExplicitConfirmation { get { lock (_gate) return _requireExplicitConfirmation; } }
    public bool AutoPromptOnStartup { get { lock (_gate) return _autoPromptOnStartup; } }
    public bool IsStartupAdapterRegistered => _startupAdapter.IsRegistered;

    public event Action? SnapshotsChanged;

    public WorkspaceMemoryService(
        string dataDirectory,
        IWorkspaceStartupAdapter? startupAdapter = null,
        IWorkspaceMemoryLauncher? launcher = null,
        bool enabled = false)
    {
        _storePath = Path.Combine(dataDirectory, "workspace_memory.json");
        _startupAdapter = startupAdapter ?? new InMemoryWorkspaceStartupAdapter();
        _launcher = launcher;
        _isEnabled = enabled;
        _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        Load();
    }

    public void Configure(
        bool enabled,
        bool requireExplicitConfirmation = true,
        bool autoPromptOnStartup = false,
        IEnumerable<string>? allowedApps = null,
        IEnumerable<string>? blockedApps = null)
    {
        lock (_gate)
        {
            _isEnabled = enabled;
            _requireExplicitConfirmation = requireExplicitConfirmation;
            _autoPromptOnStartup = enabled && autoPromptOnStartup;
            if (!enabled)
                _pendingConsents.Clear();
            if (allowedApps is not null)
                _allowedApps = allowedApps.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (blockedApps is not null)
                _blockedApps = blockedApps.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
            SaveLocked();
        }
        SnapshotsChanged?.Invoke();
    }

    public bool TryConfigureStartupPrompt(bool enable, out string message)
    {
        if (enable && !_isEnabled)
        {
            message = "Workspace Memory is disabled";
            return false;
        }

        bool ok = _startupAdapter.TrySetStartupRestorePrompt(enable, out message);
        if (ok)
        {
            lock (_gate)
            {
                _autoPromptOnStartup = enable;
                SaveLocked();
            }
            SnapshotsChanged?.Invoke();
        }
        return ok;
    }

    public IReadOnlyList<WorkspaceMemorySnapshot> GetSnapshots()
    {
        lock (_gate)
        {
            return _snapshots.OrderByDescending(s => s.CapturedUtc).ToList();
        }
    }

    public WorkspaceMemorySnapshot? GetLatestSnapshot()
    {
        lock (_gate)
        {
            return _snapshots.OrderByDescending(s => s.CapturedUtc).FirstOrDefault();
        }
    }

    public bool SetEntryEnabled(string snapshotId, string entryId, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(snapshotId) || string.IsNullOrWhiteSpace(entryId)) return false;
        bool updated = false;
        lock (_gate)
        {
            var snap = _snapshots.FirstOrDefault(s => s.Id.Equals(snapshotId, StringComparison.OrdinalIgnoreCase));
            var entry = snap?.Entries.FirstOrDefault(e => e.Id.Equals(entryId, StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
            {
                entry.EnabledForRestore = enabled;
                snap!.SnapshotVersion++;
                _pendingConsents.Clear();
                SaveLocked();
                updated = true;
            }
        }
        if (updated) SnapshotsChanged?.Invoke();
        return updated;
    }

    public WorkspaceMemorySnapshot? CaptureSnapshot(
        string name,
        IEnumerable<LayoutWindowEntry> currentWindows,
        string? associatedSpaceId = null)
    {
        if (!_isEnabled) return null;

        var entries = new List<RememberedWindowEntry>();
        foreach (var w in currentWindows)
        {
            if (entries.Count >= MaxEntriesPerSnapshot) break;
            if (w.WindowState == TrackedWindowState.Minimized) continue;
            if (string.IsNullOrWhiteSpace(w.Id.AppKey)) continue;

            bool isExplorer = w.Id.WindowClass.Equals("CabinetWClass", StringComparison.OrdinalIgnoreCase);
            string exePath = w.Id.AppKey;
            string procName = Path.GetFileNameWithoutExtension(exePath);

            var entry = new RememberedWindowEntry
            {
                DisplayName = string.IsNullOrWhiteSpace(w.Title) ? procName : w.Title,
                Kind = isExplorer ? RememberedTargetKind.Folder : RememberedTargetKind.Application,
                ExecutablePath = exePath,
                ProcessName = procName,
                WindowClass = w.Id.WindowClass,
                TitleHint = w.Title,
                MonitorDevice = w.MonitorDevice,
                MonitorIndex = w.MonitorIndex,
                WasOnPrimary = w.WasOnPrimary,
                SourceWorkX = w.SourceWorkArea.X,
                SourceWorkY = w.SourceWorkArea.Y,
                SourceWorkW = w.SourceWorkArea.Width,
                SourceWorkH = w.SourceWorkArea.Height,
                SourceDpiX = w.SourceDpiX > 0 ? w.SourceDpiX : 96u,
                SourceDpiY = w.SourceDpiY > 0 ? w.SourceDpiY : 96u,
                NormalX = w.RestorableBounds.X,
                NormalY = w.RestorableBounds.Y,
                NormalW = w.RestorableBounds.Width,
                NormalH = w.RestorableBounds.Height,
                RelativeX = w.RelativeX,
                RelativeY = w.RelativeY,
                RelativeWidth = w.RelativeWidth,
                RelativeHeight = w.RelativeHeight,
                WindowState = w.WindowState,
                EnabledForRestore = true
            };

            // Mark unsafe/shell items as disabled by default during capture for full honesty
            var safety = WorkspaceMemorySafetyValidator.Validate(entry);
            if (!safety.IsAllowed)
                entry.EnabledForRestore = false;

            entries.Add(entry);
        }

        if (entries.Count == 0) return null;

        var snap = new WorkspaceMemorySnapshot
        {
            Id = "wm-" + Guid.NewGuid().ToString("N")[..8],
            Name = string.IsNullOrWhiteSpace(name) ? $"Session {DateTime.Now:yyyy-MM-dd HH:mm}" : name.Trim(),
            CapturedUtc = DateTime.UtcNow,
            AssociatedSpaceId = associatedSpaceId,
            Entries = entries
        };

        lock (_gate)
        {
            _snapshots.Add(snap);
            while (_snapshots.Count > MaxSnapshots)
                _snapshots.RemoveAt(0);
            SaveLocked();
        }

        SnapshotsChanged?.Invoke();
        return snap;
    }

    public bool DeleteSnapshot(string snapshotId)
    {
        if (string.IsNullOrWhiteSpace(snapshotId)) return false;
        bool removed;
        lock (_gate)
        {
            removed = _snapshots.RemoveAll(s => s.Id.Equals(snapshotId, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) SaveLocked();
        }
        if (removed) SnapshotsChanged?.Invoke();
        return removed;
    }

    /// <summary>
    /// Issues a single-use explicit consent token for a specific snapshot and user-selected entry IDs.
    /// The token expires automatically and can NEVER be replayed after consumption.
    /// </summary>
    public WorkspaceRestoreConsentToken? CreateRestoreConsentToken(
        string snapshotId,
        IEnumerable<string>? approvedEntryIds = null,
        TimeSpan? ttl = null,
        DateTime? utcNow = null,
        int? expectedSnapshotVersion = null)
    {
        if (!_isEnabled || string.IsNullOrWhiteSpace(snapshotId)) return null;
        DateTime now = utcNow ?? DateTime.UtcNow;
        var effectiveTtl = ttl is { TotalSeconds: >= 1 } t && t <= TimeSpan.FromMinutes(15)
            ? t
            : TimeSpan.FromMinutes(5);

        lock (_gate)
        {
            var snap = _snapshots.FirstOrDefault(s => s.Id.Equals(snapshotId, StringComparison.OrdinalIgnoreCase));
            if (snap is null) return null;

            if (expectedSnapshotVersion.HasValue && snap.SnapshotVersion != expectedSnapshotVersion.Value)
                return null;

            // Prune stale tokens
            foreach (var staleKey in _pendingConsents.Where(kv => kv.Value.IsConsumed || kv.Value.IsExpired(now)).Select(kv => kv.Key).ToList())
                _pendingConsents.Remove(staleKey);

            var ids = approvedEntryIds is not null
                ? approvedEntryIds.ToList()
                : snap.Entries.Where(e => e.EnabledForRestore).Select(e => e.Id).ToList();

            var token = new WorkspaceRestoreConsentToken(snap.Id, snap.SnapshotVersion, snap.CapturedUtc, ids, now, effectiveTtl);
            _pendingConsents[token.TokenId] = token;
            return token;
        }
    }

    public void RevokePendingConsentTokens()
    {
        lock (_gate) _pendingConsents.Clear();
    }

    public WorkspaceMemoryRestorePreview PreviewRestore(
        string snapshotId,
        IEnumerable<LayoutWindowEntry> liveWindows,
        IReadOnlyCollection<string>? approvedEntryIds = null)
    {
        WorkspaceMemorySnapshot? snap;
        List<string> allow, block;
        bool reqConfirm;
        lock (_gate)
        {
            snap = _snapshots.FirstOrDefault(s => s.Id.Equals(snapshotId, StringComparison.OrdinalIgnoreCase));
            allow = [.. _allowedApps];
            block = [.. _blockedApps];
            reqConfirm = _requireExplicitConfirmation;
        }

        if (snap is null)
        {
            return new WorkspaceMemoryRestorePreview(
                snapshotId, string.Empty, _isEnabled, reqConfirm, 0, 0, 0, []);
        }

        var approvedSet = approvedEntryIds is not null
            ? new HashSet<string>(approvedEntryIds, StringComparer.OrdinalIgnoreCase)
            : null;

        var liveList = liveWindows.ToList();
        var claimed = new HashSet<nint>();
        var items = new List<WorkspaceMemoryRestoreItemPreview>(snap.Entries.Count);
        int reusable = 0, launchable = 0, blocked = 0;

        foreach (var entry in snap.Entries)
        {
            if (approvedSet is not null && !approvedSet.Contains(entry.Id))
            {
                blocked++;
                items.Add(new(entry, false, false, false, "NotApprovedByUser"));
                continue;
            }

            var safety = WorkspaceMemorySafetyValidator.Validate(entry, allow, block);
            if (!safety.IsAllowed)
            {
                blocked++;
                items.Add(new(entry, false, false, false, safety.RejectionReason ?? "Blocked"));
                continue;
            }

            var existing = FindBestMatchingLiveWindow(entry, liveList, claimed);
            if (existing is not null)
            {
                claimed.Add(existing.Id.Handle);
                reusable++;
                items.Add(new(entry, true, true, false, "ReuseExisting"));
            }
            else
            {
                launchable++;
                items.Add(new(entry, true, false, true, "SafeLaunchAllowed"));
            }
        }

        return new WorkspaceMemoryRestorePreview(
            snap.Id, snap.Name, _isEnabled, reqConfirm, reusable, launchable, blocked, items, snap.SnapshotVersion);
    }

    /// <summary>
    /// Backward-compatible synchronous restore entry point (kept for callers & DEV.1 tests).
    /// </summary>
    public WorkspaceMemoryRestoreResult ExecuteRestore(
        string snapshotId,
        IEnumerable<LayoutWindowEntry> liveWindows,
        bool explicitUserConfirmed)
    {
        if (!_isEnabled)
        {
            return new WorkspaceMemoryRestoreResult(
                false, false, snapshotId, 0, 0, 0, 0, "Disabled", ["Workspace Memory is disabled"]);
        }

        if (RequireExplicitConfirmation && !explicitUserConfirmed)
        {
            return new WorkspaceMemoryRestoreResult(
                false, true, snapshotId, 0, 0, 0, 0, "ExplicitConfirmationRequired",
                ["Explicit user restore confirmation is required before launching apps"]);
        }

        var preview = PreviewRestore(snapshotId, liveWindows);
        if (preview.Items.Count == 0)
        {
            return new WorkspaceMemoryRestoreResult(
                false, true, snapshotId, 0, 0, 0, 0, "SnapshotNotFoundOrEmpty", []);
        }

        int reused = 0, launched = 0, blocked = 0, failed = 0;
        var warnings = new List<string>();

        foreach (var item in preview.Items)
        {
            if (!item.IsAllowed)
            {
                blocked++;
                warnings.Add($"Blocked {item.Entry.DisplayName}: {item.Reason}");
                continue;
            }

            if (item.WillReuseExistingWindow)
            {
                reused++;
                continue;
            }

            if (_launcher is null)
            {
                failed++;
                warnings.Add($"No launcher configured for {item.Entry.DisplayName}");
                continue;
            }

            bool ok;
            string? err;
            if (item.Entry.Kind == RememberedTargetKind.Folder)
                ok = _launcher.TryOpenSafeFolder(item.Entry.ExecutablePath, out err);
            else
                ok = _launcher.TryLaunchSafeApplication(item.Entry.ExecutablePath, out err);

            if (ok) launched++;
            else
            {
                failed++;
                warnings.Add($"Launch failed ({item.Entry.DisplayName}): {err ?? "Unknown"}");
            }
        }

        return new WorkspaceMemoryRestoreResult(
            Executed: true,
            Enabled: true,
            SnapshotId: snapshotId,
            ReusedCount: reused,
            LaunchedCount: launched,
            BlockedCount: blocked,
            FailedCount: failed,
            Reason: "Completed",
            Warnings: warnings);
    }

    /// <summary>
    /// Full V3.0-DEV.3 safe opt-in session restore pipeline:
    /// 1. Validates service enabled + single-use per-app explicit consent token (consumed atomically).
    /// 2. Re-validates every approved target through WorkspaceMemorySafetyValidator.
    /// 3. Matches already-running windows 1-to-1 without stealing unrelated windows.
    /// 4. Launches missing approved apps via injected IWorkspaceMemoryLauncher.
    /// 5. Polls with controlled bounded retries for newly spawned windows to appear and match 1-to-1.
    /// 6. Applies DPI-scaled, monitor-fallback-safe window layout via DesktopLayoutMemoryService.PlanEntries
    ///    and IWindowLayoutBackend.ApplyWindowPlacement.
    /// </summary>
    public async Task<WorkspaceRestoreSessionResult> ExecuteRestoreSessionAsync(
        string snapshotId,
        WorkspaceRestoreConsentToken? consentToken,
        IWindowLayoutBackend? layoutBackend,
        Func<IReadOnlyList<LayoutMonitorInfo>>? monitorProvider,
        WorkspaceRestoreSessionOptions? options = null,
        Func<int, CancellationToken, Task>? delayAsync = null,
        DateTime? utcNow = null,
        CancellationToken ct = default)
    {
        if (!_isEnabled)
        {
            return new WorkspaceRestoreSessionResult(
                false, false, snapshotId, 0, 0, 0, 0, 0, 0, 0, 0,
                "Disabled", ["Workspace Memory is disabled"], []);
        }

        DateTime now = utcNow ?? DateTime.UtcNow;
        WorkspaceMemorySnapshot? snap;
        List<string> allow, block;
        bool reqConfirm;
        HashSet<string>? approvedIds = null;

        lock (_gate)
        {
            reqConfirm = _requireExplicitConfirmation;
            snap = _snapshots.FirstOrDefault(s => s.Id.Equals(snapshotId, StringComparison.OrdinalIgnoreCase));
            allow = [.. _allowedApps];
            block = [.. _blockedApps];

            if (snap is null)
            {
                return new WorkspaceRestoreSessionResult(
                    false, true, snapshotId, 0, 0, 0, 0, 0, 0, 0, 0,
                    "SnapshotNotFound", ["Snapshot not found"], []);
            }

            if (reqConfirm)
            {
                if (consentToken is null ||
                    !_pendingConsents.TryGetValue(consentToken.TokenId, out var stored) ||
                    !ReferenceEquals(stored, consentToken))
                {
                    return new WorkspaceRestoreSessionResult(
                        false, true, snapshotId, 0, 0, 0, 0, 0, 0, 0, 0,
                        "OneTimeConsentRequired", ["Valid single-use explicit consent token is required"], []);
                }

                if (stored.IsConsumed)
                {
                    return new WorkspaceRestoreSessionResult(
                        false, true, snapshotId, 0, 0, 0, 0, 0, 0, 0, 0,
                        "ConsentAlreadyConsumed", ["One-time consent token has already been used"], []);
                }

                if (stored.IsExpired(now))
                {
                    _pendingConsents.Remove(stored.TokenId);
                    return new WorkspaceRestoreSessionResult(
                        false, true, snapshotId, 0, 0, 0, 0, 0, 0, 0, 0,
                        "ConsentExpired", ["One-time consent token has expired"], []);
                }

                if (!stored.SnapshotId.Equals(snap.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return new WorkspaceRestoreSessionResult(
                        false, true, snapshotId, 0, 0, 0, 0, 0, 0, 0, 0,
                        "ConsentSnapshotMismatch", ["Consent token does not match requested snapshot"], []);
                }

                if (stored.SnapshotVersion != snap.SnapshotVersion || stored.SnapshotCapturedUtc != snap.CapturedUtc)
                {
                    stored.IsConsumed = true;
                    _pendingConsents.Remove(stored.TokenId);
                    return new WorkspaceRestoreSessionResult(
                        false, true, snapshotId, 0, 0, 0, 0, 0, 0, 0, 0,
                        "SnapshotVersionMismatch", ["Snapshot changed after preview; re-preview and confirm again"], []);
                }

                // Consume token atomically BEFORE any side effects so replay is impossible
                stored.IsConsumed = true;
                _pendingConsents.Remove(stored.TokenId);
                approvedIds = new HashSet<string>(stored.ApprovedEntryIds, StringComparer.OrdinalIgnoreCase);
            }
            else if (consentToken is not null && !consentToken.IsConsumed)
            {
                if (consentToken.SnapshotVersion != snap.SnapshotVersion || consentToken.SnapshotCapturedUtc != snap.CapturedUtc)
                {
                    consentToken.IsConsumed = true;
                    _pendingConsents.Remove(consentToken.TokenId);
                    return new WorkspaceRestoreSessionResult(
                        false, true, snapshotId, 0, 0, 0, 0, 0, 0, 0, 0,
                        "SnapshotVersionMismatch", ["Snapshot changed after preview; re-preview and confirm again"], []);
                }
                consentToken.IsConsumed = true;
                _pendingConsents.Remove(consentToken.TokenId);
                approvedIds = new HashSet<string>(consentToken.ApprovedEntryIds, StringComparer.OrdinalIgnoreCase);
            }
        }

        if (ct.IsCancellationRequested)
        {
            return new WorkspaceRestoreSessionResult(
                false, true, snap.Id, 0, 0, 0, 0, 0, 0, 0, 0,
                "Cancelled", ["Restore cancelled before launch"], []);
        }

        var opts = options ?? new WorkspaceRestoreSessionOptions();
        int maxRetries = Math.Clamp(opts.MaxRetryAttempts, 0, MaxAllowedRetryAttempts);
        int retryDelayMs = Math.Clamp(opts.RetryDelayMs, 0, 2000);
        var delayFn = delayAsync ?? ((ms, token) => ms <= 0 ? Task.CompletedTask : Task.Delay(ms, token));

        var monitors = monitorProvider?.Invoke() ?? [];
        var initialLive = layoutBackend is not null && monitors.Count > 0
            ? layoutBackend.CaptureLiveWindows(monitors).ToList()
            : [];

        var claimedHandles = new HashSet<nint>();
        var preLaunchUnclaimedHandles = new HashSet<nint>(initialLive.Select(w => w.Id.Handle));
        var warnings = new List<string>();
        var reports = new List<WorkspaceRestoreEntryReport>();

        // Track entries matched immediately (reused) vs entries launched and awaiting a new window
        var matchedReused = new List<(RememberedWindowEntry Entry, LayoutWindowEntry Live)>();
        var pendingLaunched = new List<RememberedWindowEntry>();

        int reusedCount = 0, launchedCount = 0, blockedCount = 0, declinedCount = 0, failedCount = 0;
        bool wasCancelled = false;

        foreach (var entry in snap.Entries)
        {
            if (ct.IsCancellationRequested)
            {
                wasCancelled = true;
                warnings.Add("Restore cancelled by user");
                break;
            }

            var safety = WorkspaceMemorySafetyValidator.Validate(entry, allow, block);
            if (!safety.IsAllowed && !string.Equals(safety.RejectionReason, "DisabledByUser", StringComparison.Ordinal))
            {
                blockedCount++;
                string reason = safety.RejectionReason ?? "Blocked";
                warnings.Add($"Blocked {entry.DisplayName}: {reason}");
                reports.Add(new(entry.Id, entry.DisplayName, WorkspaceRestoreEntryOutcomeKind.BlockedBySafety, reason, 0, 0));
                continue;
            }

            if (approvedIds is not null && !approvedIds.Contains(entry.Id))
            {
                declinedCount++;
                reports.Add(new(entry.Id, entry.DisplayName, WorkspaceRestoreEntryOutcomeKind.NotApprovedByUser, "DeclinedByUser", 0, 0));
                continue;
            }

            if (!safety.IsAllowed)
            {
                blockedCount++;
                string reason = safety.RejectionReason ?? "Blocked";
                warnings.Add($"Blocked {entry.DisplayName}: {reason}");
                reports.Add(new(entry.Id, entry.DisplayName, WorkspaceRestoreEntryOutcomeKind.BlockedBySafety, reason, 0, 0));
                continue;
            }

            var existing = FindBestMatchingLiveWindow(entry, initialLive, claimedHandles);
            if (existing is not null)
            {
                claimedHandles.Add(existing.Id.Handle);
                preLaunchUnclaimedHandles.Remove(existing.Id.Handle);
                reusedCount++;
                matchedReused.Add((entry, existing));
                continue;
            }

            if (_launcher is null)
            {
                failedCount++;
                warnings.Add($"No launcher configured for {entry.DisplayName}");
                reports.Add(new(entry.Id, entry.DisplayName, WorkspaceRestoreEntryOutcomeKind.LaunchFailed, "NoLauncherConfigured", 0, 0));
                continue;
            }

            bool ok;
            string? err;
            if (entry.Kind == RememberedTargetKind.Folder)
                ok = _launcher.TryOpenSafeFolder(entry.ExecutablePath, out err);
            else
                ok = _launcher.TryLaunchSafeApplication(entry.ExecutablePath, out err);

            if (ok)
            {
                launchedCount++;
                pendingLaunched.Add(entry);
            }
            else
            {
                failedCount++;
                string reason = err ?? "LaunchFailed";
                warnings.Add($"Launch failed ({entry.DisplayName}): {reason}");
                reports.Add(new(entry.Id, entry.DisplayName, WorkspaceRestoreEntryOutcomeKind.LaunchFailed, reason, 0, 0));
            }
        }

        // Controlled bounded retries for newly launched windows to appear and match 1-to-1
        var matchedLaunched = new List<(RememberedWindowEntry Entry, LayoutWindowEntry Live, int Attempt)>();
        int totalRetryAttempts = 0;

        if (!wasCancelled && pendingLaunched.Count > 0 && layoutBackend is not null && monitors.Count > 0)
        {
            var remaining = new List<RememberedWindowEntry>(pendingLaunched);
            for (int attempt = 1; attempt <= Math.Max(1, maxRetries); attempt++)
            {
                if (ct.IsCancellationRequested)
                {
                    wasCancelled = true;
                    warnings.Add("Restore cancelled by user during window retry");
                    break;
                }

                totalRetryAttempts = attempt;

                if (attempt > 1)
                {
                    try
                    {
                        await delayFn(retryDelayMs, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        wasCancelled = true;
                        warnings.Add("Restore cancelled by user during window retry");
                        break;
                    }
                }

                var currentLive = layoutBackend.CaptureLiveWindows(monitors);
                // Prefer genuinely new windows that did not exist before launch so unrelated pre-existing windows are never touched
                var newWindows = currentLive.Where(w =>
                    !claimedHandles.Contains(w.Id.Handle) &&
                    !preLaunchUnclaimedHandles.Contains(w.Id.Handle)).ToList();

                for (int i = remaining.Count - 1; i >= 0; i--)
                {
                    var entry = remaining[i];
                    var found = FindBestMatchingLiveWindow(entry, newWindows, claimedHandles);
                    if (found is not null)
                    {
                        claimedHandles.Add(found.Id.Handle);
                        matchedLaunched.Add((entry, found, attempt));
                        remaining.RemoveAt(i);
                    }
                }

                if (remaining.Count == 0)
                    break;
            }

            foreach (var unmatched in remaining)
            {
                string reason = wasCancelled ? "CancelledBeforeWindowMatched" : "WindowNotFoundAfterRetries";
                if (!wasCancelled)
                    warnings.Add($"Window did not appear within {totalRetryAttempts} retries: {unmatched.DisplayName}");
                reports.Add(new(unmatched.Id, unmatched.DisplayName, WorkspaceRestoreEntryOutcomeKind.LaunchedWindowNotFound, reason, 0, totalRetryAttempts));
            }
        }
        else if (pendingLaunched.Count > 0)
        {
            foreach (var unmatched in pendingLaunched)
            {
                reports.Add(new(unmatched.Id, unmatched.DisplayName, WorkspaceRestoreEntryOutcomeKind.LaunchedWindowNotFound, wasCancelled ? "CancelledBeforeWindowMatched" : "NoLayoutBackend", 0, 0));
            }
        }

        // Apply layout restoration for all matched windows (reused + newly launched) via DesktopLayoutMemoryService.PlanEntries
        int placedCount = 0;

        void ApplySingleEntryPlacement(RememberedWindowEntry entry, LayoutWindowEntry live, bool wasLaunched, int attempts)
        {
            if (ct.IsCancellationRequested)
            {
                wasCancelled = true;
                return;
            }

            if (!opts.RestoreWindowLayout || layoutBackend is null || monitors.Count == 0)
            {
                reports.Add(new(
                    entry.Id,
                    entry.DisplayName,
                    wasLaunched ? WorkspaceRestoreEntryOutcomeKind.LaunchedAlreadyInPlace : WorkspaceRestoreEntryOutcomeKind.ReusedAlreadyInPlace,
                    "LayoutRestoreDisabledOrNoBackend",
                    live.Id.Handle,
                    attempts));
                return;
            }

            var plan = DesktopLayoutMemoryService.PlanEntries(
                [entry.ToLayoutWindowEntry()],
                [live],
                monitors,
                allowCrossInstanceFallback: true);

            if (plan.Moves.Count == 0)
            {
                reports.Add(new(
                    entry.Id,
                    entry.DisplayName,
                    wasLaunched ? WorkspaceRestoreEntryOutcomeKind.LaunchedAlreadyInPlace : WorkspaceRestoreEntryOutcomeKind.ReusedAlreadyInPlace,
                    "AlreadyInTargetBounds",
                    live.Id.Handle,
                    attempts));
                return;
            }

            var move = plan.Moves[0];
            bool placed = layoutBackend.ApplyWindowPlacement(
                move.Before.Id,
                move.Target.RestorableBounds,
                move.Target.WindowState,
                out string? placeErr);

            if (placed)
            {
                placedCount++;
                reports.Add(new(
                    entry.Id,
                    entry.DisplayName,
                    wasLaunched ? WorkspaceRestoreEntryOutcomeKind.LaunchedAndPlaced : WorkspaceRestoreEntryOutcomeKind.ReusedAndPlaced,
                    move.UsedMonitorFallback ? $"Placed({move.FallbackReason})" : "Placed",
                    live.Id.Handle,
                    attempts));
            }
            else
            {
                failedCount++;
                string err = placeErr ?? "PlacementFailed";
                warnings.Add($"Placement failed ({entry.DisplayName}): {err}");
                reports.Add(new(
                    entry.Id,
                    entry.DisplayName,
                    WorkspaceRestoreEntryOutcomeKind.PlacementFailed,
                    err,
                    live.Id.Handle,
                    attempts));
            }
        }

        if (!wasCancelled)
        {
            foreach (var (entry, live) in matchedReused)
                ApplySingleEntryPlacement(entry, live, wasLaunched: false, attempts: 0);

            foreach (var (entry, live, attempt) in matchedLaunched)
                ApplySingleEntryPlacement(entry, live, wasLaunched: true, attempts: attempt);
        }

        int unmatchedAfterRetries = reports.Count(r => r.Outcome == WorkspaceRestoreEntryOutcomeKind.LaunchedWindowNotFound);

        return new WorkspaceRestoreSessionResult(
            Executed: !wasCancelled || reusedCount > 0 || launchedCount > 0 || placedCount > 0,
            Enabled: true,
            SnapshotId: snap.Id,
            ReusedCount: reusedCount,
            LaunchedCount: launchedCount,
            PlacedCount: placedCount,
            UnmatchedAfterRetriesCount: unmatchedAfterRetries,
            BlockedCount: blockedCount,
            DeclinedCount: declinedCount,
            FailedCount: failedCount,
            TotalRetryAttempts: totalRetryAttempts,
            Reason: wasCancelled ? "Cancelled" : "Completed",
            Warnings: warnings,
            EntryReports: reports);
    }

    private static LayoutWindowEntry? FindBestMatchingLiveWindow(
        RememberedWindowEntry entry,
        IReadOnlyList<LayoutWindowEntry> candidates,
        HashSet<nint> claimedHandles)
    {
        LayoutWindowEntry? best = null;
        int bestScore = 0;

        foreach (var lw in candidates)
        {
            if (claimedHandles.Contains(lw.Id.Handle)) continue;

            bool exactAppKey = !string.IsNullOrWhiteSpace(entry.ExecutablePath) &&
                               lw.Id.AppKey.Equals(entry.ExecutablePath, StringComparison.OrdinalIgnoreCase);
            bool sameProc = !string.IsNullOrWhiteSpace(entry.ProcessName) &&
                            Path.GetFileNameWithoutExtension(lw.Id.AppKey)
                                .Equals(entry.ProcessName, StringComparison.OrdinalIgnoreCase);

            if (!exactAppKey && !sameProc) continue;

            int score = exactAppKey ? 100 : 60;
            if (!string.IsNullOrWhiteSpace(entry.WindowClass) &&
                lw.Id.WindowClass.Equals(entry.WindowClass, StringComparison.OrdinalIgnoreCase))
            {
                score += 25;
            }
            if (!string.IsNullOrWhiteSpace(entry.TitleHint) &&
                lw.Title.Equals(entry.TitleHint, StringComparison.OrdinalIgnoreCase))
            {
                score += 15;
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = lw;
            }
        }

        return best;
    }

    private void Load()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<WorkspaceMemoryStoreDocument>(_storePath, JsonOpts);
            if (res.Value is null) return;
            _requireExplicitConfirmation = res.Value.RequireExplicitConfirmation;
            _autoPromptOnStartup = res.Value.AutoPromptOnStartup;
            _allowedApps = res.Value.AllowedApps ?? [];
            _blockedApps = res.Value.BlockedApps ?? [];
            _snapshots.Clear();
            foreach (var s in (res.Value.Snapshots ?? []).Take(MaxSnapshots))
            {
                if (!string.IsNullOrWhiteSpace(s.Id))
                {
                    s.Entries = (s.Entries ?? []).Take(MaxEntriesPerSnapshot).ToList();
                    _snapshots.Add(s);
                }
            }
        }
    }

    private void SaveLocked()
    {
        try
        {
            var doc = new WorkspaceMemoryStoreDocument
            {
                FormatVersion = 2,
                RequireExplicitConfirmation = _requireExplicitConfirmation,
                AutoPromptOnStartup = _autoPromptOnStartup,
                AllowedApps = [.. _allowedApps],
                BlockedApps = [.. _blockedApps],
                Snapshots = [.. _snapshots]
            };
            AtomicJsonStore.SaveAtomic(_storePath, doc, JsonOpts);
        }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
        }
    }

    public void Start() => Configure(true, _requireExplicitConfirmation, _autoPromptOnStartup);
    public void Stop() => Configure(false, _requireExplicitConfirmation, false);
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = _isEnabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose()
    {
        RevokePendingConsentTokens();
        _state = ServiceLifecycleState.Disposed;
    }
}
