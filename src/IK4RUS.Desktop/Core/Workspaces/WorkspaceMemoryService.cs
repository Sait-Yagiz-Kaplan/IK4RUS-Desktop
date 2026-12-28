using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Windows;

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
    public double RelativeX { get; set; }
    public double RelativeY { get; set; }
    public double RelativeWidth { get; set; } = 0.7;
    public double RelativeHeight { get; set; } = 0.7;
    public TrackedWindowState WindowState { get; set; } = TrackedWindowState.Normal;
    public bool EnabledForRestore { get; set; } = true;
}

public sealed class WorkspaceMemorySnapshot
{
    public string Id { get; set; } = "wm-" + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public DateTime CapturedUtc { get; set; } = DateTime.UtcNow;
    public string? AssociatedSpaceId { get; set; }
    public List<RememberedWindowEntry> Entries { get; set; } = [];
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
    IReadOnlyList<WorkspaceMemoryRestoreItemPreview> Items);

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
/// Injectable launcher abstraction so Workspace Memory can be verified end-to-end headlessly
/// without ever spawning real user applications during automated tests.
/// </summary>
public interface IWorkspaceMemoryLauncher
{
    bool TryLaunchSafeApplication(string executablePath, out string? error);
    bool TryOpenSafeFolder(string folderPath, out string? error);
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
        "bash.exe", "wsl.exe", "conhost.exe"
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
        if (!entry.EnabledForRestore)
            return new(false, "DisabledByUser");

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

        if (entry.Kind == RememberedTargetKind.Folder)
        {
            return new(true, null);
        }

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

        return new(true, null);
    }
}

internal sealed class WorkspaceMemoryStoreDocument
{
    public int FormatVersion { get; set; } = 1;
    public bool RequireExplicitConfirmation { get; set; } = true;
    public bool AutoPromptOnStartup { get; set; } = false;
    public List<string> AllowedApps { get; set; } = [];
    public List<string> BlockedApps { get; set; } = [];
    public List<WorkspaceMemorySnapshot> Snapshots { get; set; } = [];
}

/// <summary>
/// V3.0 Workspace Memory foundation service (Feature #5):
/// - Captures restart-safe working arrangements (never stores transient HWNDs).
/// - Strict opt-in disabled-by-default switch, explicit confirmation gate before any launch,
///   allowlist/blocklist & shell/script rejection, dry-run preview, and injectable startup adapter.
/// - NEVER modifies real host startup settings unless explicitly triggered via a live OS adapter.
/// </summary>
public sealed class WorkspaceMemoryService : IIk4rusService
{
    public const int MaxSnapshots = 12;
    public const int MaxEntriesPerSnapshot = 24;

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
    private List<string> _allowedApps = [];
    private List<string> _blockedApps = [];

    private bool _isEnabled;
    private bool _requireExplicitConfirmation = true;
    private bool _autoPromptOnStartup;
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;

    public string ServiceId => "WorkspaceMemoryService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => 0;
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

    public WorkspaceMemoryRestorePreview PreviewRestore(
        string snapshotId,
        IEnumerable<LayoutWindowEntry> liveWindows)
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

        var liveList = liveWindows.ToList();
        var claimed = new HashSet<nint>();
        var items = new List<WorkspaceMemoryRestoreItemPreview>(snap.Entries.Count);
        int reusable = 0, launchable = 0, blocked = 0;

        foreach (var entry in snap.Entries)
        {
            var safety = WorkspaceMemorySafetyValidator.Validate(entry, allow, block);
            if (!safety.IsAllowed)
            {
                blocked++;
                items.Add(new(entry, false, false, false, safety.RejectionReason ?? "Blocked"));
                continue;
            }

            var existing = liveList.FirstOrDefault(lw =>
                !claimed.Contains(lw.Id.Handle) &&
                lw.Id.AppKey.Equals(entry.ExecutablePath, StringComparison.OrdinalIgnoreCase));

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
            snap.Id, snap.Name, _isEnabled, reqConfirm, reusable, launchable, blocked, items);
    }

    /// <summary>
    /// Restores a remembered workspace snapshot.
    /// Strict safety gates:
    /// - Refuses when disabled.
    /// - Refuses when explicit user confirmation is required and not granted.
    /// - Validates every target through WorkspaceMemorySafetyValidator before invoking launcher.
    /// - Reuses already-running windows instead of spawning duplicates.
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
                FormatVersion = 1,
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

    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}
