using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Core.Workspaces;

public enum WorkspaceItemKind
{
    Application,
    Folder,
    WebUrl
}

/// <summary>
/// Ephemeral runtime snapshot of a currently open visible top-level window.
/// Hwnd is NEVER persisted across sessions — used strictly during a single activation pass for 1-to-1 matching.
/// </summary>
public sealed record OpenWindowInfo(
    IntPtr Hwnd,
    uint ProcessId,
    string ProcessName,
    string ExecutablePath,
    string WindowClass,
    string Title,
    MonitorInfoModel? Monitor,
    bool IsMaximized,
    int Left,
    int Top,
    int Width,
    int Height);

public sealed class WorkspaceItem : INotifyPropertyChanged
{
    private string _monitorSlot = "Center"; // Left | Center | Right
    private bool _isMaximized = true;
    private int _launchOrder = 1;
    private int _delayMs;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public WorkspaceItemKind Kind { get; set; } = WorkspaceItemKind.Application;
    public string Target { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string PreferredMonitorDevice { get; set; } = string.Empty;

    // V0.3.5 multi-window disambiguation hints (never stores transient HWNDs!)
    public string WindowClassHint { get; set; } = string.Empty;
    public string TitleHint { get; set; } = string.Empty;

    public string MonitorSlot
    {
        get => _monitorSlot;
        set
        {
            if (_monitorSlot == value) return;
            _monitorSlot = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MonitorSlotLabel));
        }
    }

    // DPI-independent normalized coordinates within the target monitor's work area (0.0..1.0)
    public double RelativeX { get; set; }
    public double RelativeY { get; set; }
    public double RelativeWidth { get; set; } = 1.0;
    public double RelativeHeight { get; set; } = 1.0;

    public bool IsMaximized
    {
        get => _isMaximized;
        set
        {
            if (_isMaximized == value) return;
            _isMaximized = value;
            OnPropertyChanged();
        }
    }

    public int LaunchOrder
    {
        get => _launchOrder;
        set
        {
            if (_launchOrder == value) return;
            _launchOrder = Math.Max(1, value);
            OnPropertyChanged();
        }
    }

    public int DelayMs
    {
        get => _delayMs;
        set
        {
            if (_delayMs == value) return;
            _delayMs = Math.Clamp(value, 0, 10000);
            OnPropertyChanged();
        }
    }

    public string KindTag => Kind switch
    {
        WorkspaceItemKind.Folder => "DIR",
        WorkspaceItemKind.WebUrl => "WEB",
        _ => "APP"
    };

    public string MonitorSlotLabel => MonitorSlot switch
    {
        "Left" => LocalizationService.Instance.IsTurkish ? "Sol Monitör" : "Left Monitor",
        "Right" => LocalizationService.Instance.IsTurkish ? "Sağ Monitör" : "Right Monitor",
        _ => LocalizationService.Instance.IsTurkish ? "Orta Monitör" : "Center Monitor"
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class WorkspaceDefinition : INotifyPropertyChanged
{
    private string _name = string.Empty;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            OnPropertyChanged();
        }
    }

    public string Description { get; set; } = string.Empty;
    public bool IsTemplate { get; set; }
    public List<WorkspaceItem> Items { get; set; } = [];

    public string SummaryLine => $"{Items.Count} öğe";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record WorkspacePlacementPlan(
    WorkspaceItem Item,
    MonitorInfoModel TargetMonitor,
    bool UsedMonitorFallback,
    int TargetX,
    int TargetY,
    int TargetWidth,
    int TargetHeight,
    bool ReusedExistingWindow,
    IntPtr ExistingHwnd,
    bool TargetFound,
    string? Warning,
    bool WasAmbiguousMatch = false,
    bool PlacementCompleted = true,
    bool WasLateOpened = false);

public sealed record WorkspaceActivationResult(
    string WorkspaceId,
    string WorkspaceName,
    int ActivatedCount,
    int ReusedCount,
    int LaunchedCount,
    int FallbackMonitorCount,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<WorkspacePlacementPlan> Plans,
    int PendingOrFailedCount = 0,
    IReadOnlyDictionary<IntPtr, string>? ClaimedHwnds = null);

/// <summary>
/// Thread-safe, restore-scoped atomic HWND claim registry.
/// Guarantees that across both existing-window matching and concurrent late-opening
/// async tasks, the exact same HWND can NEVER be claimed or moved by two Workspace items.
/// </summary>
public sealed class WorkspaceWindowClaimRegistry
{
    private readonly ConcurrentDictionary<IntPtr, string> _claims = new();

    public bool TryClaim(IntPtr hwnd, string itemId)
    {
        if (hwnd == IntPtr.Zero || string.IsNullOrWhiteSpace(itemId))
            return false;
        return _claims.TryAdd(hwnd, itemId);
    }

    public bool IsClaimed(IntPtr hwnd) => hwnd != IntPtr.Zero && _claims.ContainsKey(hwnd);

    public bool TryGetOwner(IntPtr hwnd, out string itemId)
    {
        if (hwnd != IntPtr.Zero && _claims.TryGetValue(hwnd, out string? owner))
        {
            itemId = owner;
            return true;
        }
        itemId = string.Empty;
        return false;
    }

    public int ClaimedCount => _claims.Count;

    public IReadOnlyDictionary<IntPtr, string> SnapshotClaims() =>
        new Dictionary<IntPtr, string>(_claims);
}

/// <summary>
/// Lightweight handle representing a launched process for late-window polling.
/// </summary>
public interface ILaunchedProcessHandle : IDisposable
{
    bool HasExited { get; }
    IntPtr TryGetMainWindowHandle();
}

/// <summary>
/// Driver abstraction over Win32 window enumeration, launching, and placement so production
/// restore and controlled multi-window race tests execute the exact same atomic restore engine.
/// </summary>
public interface IWorkspaceWindowDriver
{
    List<OpenWindowInfo> SnapshotOpenWindows(IReadOnlyList<MonitorInfoModel> monitors);
    ILaunchedProcessHandle? LaunchTarget(string resolvedTarget, string arguments, WorkspaceItem item);
    bool PositionWindow(IntPtr hwnd, int x, int y, int width, int height, bool maximize);
    Task DelayAsync(int milliseconds, CancellationToken ct);
}

internal sealed class Win32LaunchedProcessHandle(Process? process) : ILaunchedProcessHandle
{
    private readonly Process? _process = process;

    public bool HasExited
    {
        get
        {
            if (_process is null) return true;
            try { return _process.HasExited; } catch { return true; }
        }
    }

    public IntPtr TryGetMainWindowHandle()
    {
        if (_process is null) return IntPtr.Zero;
        try
        {
            if (_process.HasExited) return IntPtr.Zero;
            _process.Refresh();
            return _process.MainWindowHandle;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        try { _process?.Dispose(); } catch { }
    }
}

internal sealed class Win32WorkspaceWindowDriver : IWorkspaceWindowDriver
{
    public static Win32WorkspaceWindowDriver Instance { get; } = new();

    public List<OpenWindowInfo> SnapshotOpenWindows(IReadOnlyList<MonitorInfoModel> monitors) =>
        WorkspaceService.SnapshotOpenTopLevelWindows(monitors);

    public ILaunchedProcessHandle? LaunchTarget(string resolvedTarget, string arguments, WorkspaceItem item)
    {
        var psi = new ProcessStartInfo(resolvedTarget)
        {
            Arguments = arguments,
            UseShellExecute = true
        };
        var proc = Process.Start(psi);
        return proc is null ? null : new Win32LaunchedProcessHandle(proc);
    }

    public bool PositionWindow(IntPtr hwnd, int x, int y, int width, int height, bool maximize) =>
        WorkspaceService.PositionWindowNative(hwnd, x, y, width, height, maximize);

    public Task DelayAsync(int milliseconds, CancellationToken ct) =>
        Task.Delay(milliseconds, ct);
}

/// <summary>
/// Multi-monitor, multi-window, DPI-aware Workspace manager for IK4RUS Desktop V0.3.5.
/// Architecture & safety guarantees:
/// - Supports MULTIPLE open windows of the same application (e.g., 3 Chrome windows, 2 Explorer windows, 2 VS Code windows).
/// - Strict 1-to-1 HWND claiming during restore: the same HWND is NEVER assigned to two Workspace items.
/// - Never persists transient HWNDs across sessions; matches via ExecutablePath, ProcessName, WindowClassHint, TitleHint, and monitor proximity.
/// - Reports explicit informational notes on ambiguous matches.
/// - NEVER closes any of the user's existing open applications.
/// - Handles negative monitor coordinates, mixed DPI, maximized restore, disconnected-monitor fallback, and late-opening apps.
/// </summary>
public sealed class WorkspaceService
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int SW_RESTORE = 9;
    private const int SW_SHOWMAXIMIZED = 3;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> IgnoredCaptureProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "IK4RUS.Desktop", "TextInputHost", "ApplicationFrameHost", "ShellExperienceHost",
        "StartMenuExperienceHost", "SearchHost", "SystemSettings", "LockApp"
    };

    private static readonly HashSet<string> IgnoredShellWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "DV2ControlHost", "Windows.UI.Core.CoreWindow"
    };

    private readonly string _storePath;

    public ObservableCollection<WorkspaceDefinition> Workspaces { get; } = [];

    public WorkspaceService(string? customStorePath = null)
    {
        _storePath = customStorePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IK4RUS", "Desktop", "workspaces.json");
        Load();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public NativeMethods.POINT ptMinPosition;
        public NativeMethods.POINT ptMaxPosition;
        public NativeMethods.RECT rcNormalPosition;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    public static List<WorkspaceDefinition> CreateDefaultTemplates() =>
    [
        new WorkspaceDefinition
        {
            Id = "developer",
            Name = "DEVELOPER",
            Description = "Sol: Tarayıcı · Orta: IDE · Sağ: Terminal",
            IsTemplate = true,
            Items =
            [
                new WorkspaceItem { Name = "Tarayıcı (Edge)", Kind = WorkspaceItemKind.Application, Target = "msedge.exe", ProcessName = "msedge", MonitorSlot = "Left", IsMaximized = true, LaunchOrder = 1, DelayMs = 0 },
                new WorkspaceItem { Name = "IDE (VS Code)", Kind = WorkspaceItemKind.Application, Target = "Code.exe", ProcessName = "Code", MonitorSlot = "Center", IsMaximized = true, LaunchOrder = 2, DelayMs = 150 },
                new WorkspaceItem { Name = "Terminal", Kind = WorkspaceItemKind.Application, Target = "wt.exe", ProcessName = "WindowsTerminal", MonitorSlot = "Right", IsMaximized = true, LaunchOrder = 3, DelayMs = 150 }
            ]
        },
        new WorkspaceDefinition
        {
            Id = "gaming",
            Name = "GAMING",
            Description = "Sol: Discord · Orta: Oyun · Sağ: Müzik",
            IsTemplate = true,
            Items =
            [
                new WorkspaceItem { Name = "Discord", Kind = WorkspaceItemKind.Application, Target = "Discord.exe", ProcessName = "Discord", MonitorSlot = "Left", IsMaximized = true, LaunchOrder = 1, DelayMs = 0 },
                new WorkspaceItem { Name = "Steam / Oyun", Kind = WorkspaceItemKind.Application, Target = "steam.exe", ProcessName = "steam", MonitorSlot = "Center", IsMaximized = true, LaunchOrder = 2, DelayMs = 200 },
                new WorkspaceItem { Name = "YouTube Music", Kind = WorkspaceItemKind.WebUrl, Target = "https://music.youtube.com", ProcessName = "msedge", MonitorSlot = "Right", IsMaximized = true, LaunchOrder = 3, DelayMs = 150 }
            ]
        },
        new WorkspaceDefinition
        {
            Id = "study",
            Name = "STUDY",
            Description = "Sol: PDF · Orta: Çalışma · Sağ: Notlar",
            IsTemplate = true,
            Items =
            [
                new WorkspaceItem { Name = "PDF Okuyucu", Kind = WorkspaceItemKind.Application, Target = "msedge.exe", ProcessName = "msedge", MonitorSlot = "Left", IsMaximized = true, LaunchOrder = 1, DelayMs = 0 },
                new WorkspaceItem { Name = "Çalışma Klasörü", Kind = WorkspaceItemKind.Folder, Target = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), ProcessName = "explorer", WindowClassHint = "CabinetWClass", MonitorSlot = "Center", IsMaximized = false, RelativeX = 0.08, RelativeY = 0.08, RelativeWidth = 0.84, RelativeHeight = 0.84, LaunchOrder = 2, DelayMs = 100 },
                new WorkspaceItem { Name = "Not Defteri", Kind = WorkspaceItemKind.Application, Target = "notepad.exe", ProcessName = "notepad", MonitorSlot = "Right", IsMaximized = false, RelativeX = 0.05, RelativeY = 0.05, RelativeWidth = 0.90, RelativeHeight = 0.90, LaunchOrder = 3, DelayMs = 100 }
            ]
        },
        new WorkspaceDefinition
        {
            Id = "custom",
            Name = "CUSTOM",
            Description = "Tamamen kullanıcı tarafından düzenlenebilir masaüstü düzeni",
            IsTemplate = false,
            Items = []
        }
    ];

    public void Load()
    {
        Workspaces.Clear();
        List<WorkspaceDefinition>? loaded = null;
        if (File.Exists(_storePath))
        {
            try
            {
                string json = File.ReadAllText(_storePath);
                loaded = JsonSerializer.Deserialize<List<WorkspaceDefinition>>(json, JsonOpts);
            }
            catch { }
        }

        if (loaded is { Count: > 0 })
        {
            foreach (var ws in loaded) Workspaces.Add(ws);
        }
        else
        {
            foreach (var tpl in CreateDefaultTemplates()) Workspaces.Add(tpl);
        }
    }

    public void Save()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_storePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(Workspaces.ToList(), JsonOpts);
            File.WriteAllText(_storePath, json);
        }
        catch { }
    }

    public WorkspaceDefinition? FindByIdOrName(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        string trimmed = key.Trim();
        return Workspaces.FirstOrDefault(w =>
            w.Id.Equals(trimmed, StringComparison.OrdinalIgnoreCase) ||
            w.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public WorkspaceDefinition CreateCustomWorkspace(string name, string description = "")
    {
        var ws = new WorkspaceDefinition
        {
            Id = "ws-" + Guid.NewGuid().ToString("N")[..8],
            Name = string.IsNullOrWhiteSpace(name) ? "Yeni Workspace" : name.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? "Özel çoklu monitör düzeni" : description.Trim(),
            IsTemplate = false,
            Items = []
        };
        Workspaces.Add(ws);
        Save();
        return ws;
    }

    public bool DeleteWorkspace(string id)
    {
        var ws = Workspaces.FirstOrDefault(w => w.Id == id);
        if (ws is null || ws.IsTemplate) return false;
        Workspaces.Remove(ws);
        Save();
        return true;
    }

    public static (MonitorInfoModel Monitor, bool UsedFallback) ResolveTargetMonitor(
        WorkspaceItem item,
        IReadOnlyList<MonitorInfoModel> monitors)
    {
        if (monitors.Count == 0)
            throw new InvalidOperationException("No monitors available.");

        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

        if (!string.IsNullOrWhiteSpace(item.PreferredMonitorDevice))
        {
            var exact = monitors.FirstOrDefault(m =>
                m.DeviceName.Equals(item.PreferredMonitorDevice, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
                return (exact, false);
            return (primary, true);
        }

        var ordered = monitors.OrderBy(m => m.PixelLeft).ThenBy(m => m.PixelTop).ToList();
        if (ordered.Count == 1)
        {
            bool fallback = !item.MonitorSlot.Equals("Center", StringComparison.OrdinalIgnoreCase);
            return (ordered[0], fallback);
        }

        if (ordered.Count == 2)
        {
            return item.MonitorSlot switch
            {
                "Left" => (ordered[0], false),
                "Right" => (ordered[1], false),
                _ => (primary, true)
            };
        }

        int mid = ordered.Count / 2;
        return item.MonitorSlot switch
        {
            "Left" => (ordered[0], false),
            "Right" => (ordered[^1], false),
            _ => (ordered[mid], false)
        };
    }

    /// <summary>
    /// Computes clamped DPI-aware physical-pixel target window rectangle inside the target monitor's work area,
    /// properly supporting negative monitor coordinates (e.g. Left = -1920) and mixed DPI scales.
    /// </summary>
    public static (int X, int Y, int Width, int Height) ComputePlacementRectPx(WorkspaceItem item, MonitorInfoModel monitor)
    {
        double rx = Math.Clamp(item.RelativeX, 0.0, 0.90);
        double ry = Math.Clamp(item.RelativeY, 0.0, 0.90);
        double rw = Math.Clamp(item.RelativeWidth <= 0 ? 1.0 : item.RelativeWidth, 0.15, 1.0 - rx);
        double rh = Math.Clamp(item.RelativeHeight <= 0 ? 1.0 : item.RelativeHeight, 0.15, 1.0 - ry);

        int minW = Math.Min(monitor.WorkWidth, Math.Max(320, (int)Math.Round(360 * monitor.ScaleX)));
        int minH = Math.Min(monitor.WorkHeight, Math.Max(220, (int)Math.Round(240 * monitor.ScaleY)));

        int x = monitor.WorkLeft + (int)Math.Round(monitor.WorkWidth * rx);
        int y = monitor.WorkTop + (int)Math.Round(monitor.WorkHeight * ry);
        int w = Math.Max(minW, (int)Math.Round(monitor.WorkWidth * rw));
        int h = Math.Max(minH, (int)Math.Round(monitor.WorkHeight * rh));

        int workRight = monitor.WorkLeft + monitor.WorkWidth;
        int workBottom = monitor.WorkTop + monitor.WorkHeight;

        if (x < monitor.WorkLeft) x = monitor.WorkLeft;
        if (y < monitor.WorkTop) y = monitor.WorkTop;
        if (x + w > workRight) w = Math.Max(minW, workRight - x);
        if (y + h > workBottom) h = Math.Max(minH, workBottom - y);
        return (x, y, w, h);
    }

    /// <summary>
    /// Read-only snapshot of ALL visible user top-level windows across all monitors (including multiple
    /// windows of the same app and real File Explorer CabinetWClass windows). Never stores transient HWNDs.
    /// </summary>
    public WorkspaceDefinition CaptureCurrentDesktopLayout(string workspaceName, IReadOnlyList<MonitorInfoModel> monitors)
    {
        var openWindows = SnapshotOpenTopLevelWindows(monitors);
        var orderedMonitors = monitors.OrderBy(m => m.PixelLeft).ToList();
        var items = new List<WorkspaceItem>();
        int order = 1;

        foreach (var win in openWindows)
        {
            if (items.Count >= 24) break;
            var mon = win.Monitor ?? orderedMonitors.FirstOrDefault(m => m.IsPrimary) ?? orderedMonitors[0];
            string slot = ResolveSlotForMonitor(orderedMonitors, mon);

            double relX = mon.WorkWidth > 0 ? Math.Clamp((win.Left - mon.WorkLeft) / (double)mon.WorkWidth, 0.0, 0.9) : 0;
            double relY = mon.WorkHeight > 0 ? Math.Clamp((win.Top - mon.WorkTop) / (double)mon.WorkHeight, 0.0, 0.9) : 0;
            double relW = mon.WorkWidth > 0 ? Math.Clamp(win.Width / (double)mon.WorkWidth, 0.15, 1.0) : 1.0;
            double relH = mon.WorkHeight > 0 ? Math.Clamp(win.Height / (double)mon.WorkHeight, 0.15, 1.0) : 1.0;

            bool isExplorerFolder = win.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
                                    win.WindowClass.Equals("CabinetWClass", StringComparison.OrdinalIgnoreCase);

            items.Add(new WorkspaceItem
            {
                Name = win.Title,
                Kind = isExplorerFolder ? WorkspaceItemKind.Folder : WorkspaceItemKind.Application,
                Target = win.ExecutablePath,
                ProcessName = win.ProcessName,
                WindowClassHint = win.WindowClass,
                TitleHint = win.Title,
                PreferredMonitorDevice = mon.DeviceName,
                MonitorSlot = slot,
                RelativeX = Math.Round(relX, 3),
                RelativeY = Math.Round(relY, 3),
                RelativeWidth = Math.Round(relW, 3),
                RelativeHeight = Math.Round(relH, 3),
                IsMaximized = win.IsMaximized,
                LaunchOrder = order++,
                DelayMs = 100
            });
        }

        var ws = new WorkspaceDefinition
        {
            Id = "saved-" + Guid.NewGuid().ToString("N")[..8],
            Name = string.IsNullOrWhiteSpace(workspaceName) ? $"Masaüstü {DateTime.Now:HH:mm}" : workspaceName.Trim(),
            Description = $"{items.Count} pencere · {DateTime.Now:dd.MM.yyyy HH:mm}",
            IsTemplate = false,
            Items = items
        };
        Workspaces.Add(ws);
        Save();
        return ws;
    }

    /// <summary>
    /// Backward-compatible overload accepting legacy process->hwnd dictionary (converted into OpenWindowInfo list).
    /// </summary>
    public Task<WorkspaceActivationResult> ActivateWorkspaceAsync(
        WorkspaceDefinition workspace,
        IReadOnlyList<MonitorInfoModel> monitors,
        bool dryRun = false,
        IReadOnlyDictionary<string, IntPtr>? simulatedOpenWindows = null,
        CancellationToken ct = default)
    {
        IReadOnlyList<OpenWindowInfo>? converted = null;
        if (simulatedOpenWindows is not null)
        {
            var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
            converted = simulatedOpenWindows
                .Select(kv => new OpenWindowInfo(
                    kv.Value, 0, kv.Key, kv.Key + ".exe", string.Empty, kv.Key, primary, false,
                    primary?.WorkLeft ?? 0, primary?.WorkTop ?? 0, primary?.WorkWidth ?? 1280, primary?.WorkHeight ?? 720))
                .ToList();
        }
        return ActivateWorkspaceMultiWindowAsync(workspace, monitors, dryRun, converted, ct);
    }

    /// <summary>
    /// Full V1.0 multi-window 1-to-1 matching Workspace activation with shared atomic HWND claiming:
    /// - Uses ONE shared WorkspaceWindowClaimRegistry across existing reuse AND all concurrent late-opening tasks.
    /// - Atomic TryClaim guarantees the exact same HWND can NEVER be assigned or moved twice.
    /// - Awaits delayed window launches and placement completion before reporting success.
    /// - Never closes user applications.
    /// </summary>
    public Task<WorkspaceActivationResult> ActivateWorkspaceMultiWindowAsync(
        WorkspaceDefinition workspace,
        IReadOnlyList<MonitorInfoModel> monitors,
        bool dryRun = false,
        IReadOnlyList<OpenWindowInfo>? simulatedWindows = null,
        CancellationToken ct = default) =>
        ActivateWorkspaceMultiWindowAsync(
            workspace,
            monitors,
            dryRun,
            simulatedWindows,
            driver: null,
            lateOpenTimeoutMs: 8000,
            lateOpenPollMs: 250,
            ct: ct);

    public async Task<WorkspaceActivationResult> ActivateWorkspaceMultiWindowAsync(
        WorkspaceDefinition workspace,
        IReadOnlyList<MonitorInfoModel> monitors,
        bool dryRun,
        IReadOnlyList<OpenWindowInfo>? simulatedWindows,
        IWorkspaceWindowDriver? driver,
        int lateOpenTimeoutMs = 8000,
        int lateOpenPollMs = 250,
        CancellationToken ct = default)
    {
        var activeDriver = driver ?? Win32WorkspaceWindowDriver.Instance;
        var orderedItems = workspace.Items.OrderBy(i => i.LaunchOrder).ToList();
        var planSlots = new WorkspacePlacementPlan?[orderedItems.Count];
        var warningsLock = new object();
        var warnings = new List<string>();
        int reused = 0, launched = 0, fallbacks = 0, pendingOrFailed = 0;

        void AddWarning(string msg)
        {
            lock (warningsLock) warnings.Add(msg);
        }

        var openWindows = simulatedWindows is not null
            ? simulatedWindows.ToList()
            : activeDriver.SnapshotOpenWindows(monitors);

        // Shared atomic claim registry for the ENTIRE restore operation (sync reuse + concurrent late-open tasks).
        var claimRegistry = new WorkspaceWindowClaimRegistry();

        // Snapshot of HWNDs already present before launching any new windows (shared baseline).
        var preLaunchHwnds = new ConcurrentDictionary<IntPtr, byte>();
        foreach (var w in openWindows)
        {
            if (w.Hwnd != IntPtr.Zero)
                preLaunchHwnds.TryAdd(w.Hwnd, 0);
        }

        var latePlacementTasks = new List<Task>();
        int effectiveTimeoutMs = Math.Clamp(lateOpenTimeoutMs, 250, 30000);
        int effectivePollMs = Math.Clamp(lateOpenPollMs, 10, 1000);

        for (int idx = 0; idx < orderedItems.Count; idx++)
        {
            ct.ThrowIfCancellationRequested();
            int slotIndex = idx;
            var item = orderedItems[slotIndex];

            var (targetMonitor, usedFallback) = ResolveTargetMonitor(item, monitors);
            if (usedFallback) fallbacks++;

            var (tx, ty, tw, th) = ComputePlacementRectPx(item, targetMonitor);

            OpenWindowInfo? matched = null;
            bool ambiguous = false;
            IntPtr existingHwnd = IntPtr.Zero;
            bool hasExisting = false;

            // Atomically claim the best unclaimed existing window; retry if a concurrent claim intervened
            while (true)
            {
                matched = MatchBestUnclaimedWindow(item, openWindows, claimRegistry, targetMonitor, out ambiguous);
                if (matched is null || matched.Hwnd == IntPtr.Zero)
                    break;
                if (claimRegistry.TryClaim(matched.Hwnd, item.Id))
                {
                    existingHwnd = matched.Hwnd;
                    hasExisting = true;
                    break;
                }
            }

            // When using an injected test driver without simulated dryRun, allow synthetic targets to launch cleanly
            bool targetExists = driver is not null
                ? !string.IsNullOrWhiteSpace(item.Target)
                : VerifyTargetExists(item, out _, out _);
            string? resolvedTarget = null;
            string? missingReason = null;
            if (driver is not null)
            {
                resolvedTarget = item.Target;
                if (!targetExists) missingReason = "Boş hedef";
            }
            else
            {
                targetExists = VerifyTargetExists(item, out resolvedTarget, out missingReason);
            }

            var itemWarnings = new List<string>();

            if (usedFallback)
            {
                string fbWarn = LocalizationService.Instance.IsTurkish
                    ? $"{item.Name}: hedeflenen monitör bağlı değil, {targetMonitor.ShortDisplayName} üzerine yönlendirildi."
                    : $"{item.Name}: target monitor disconnected, routed safely to {targetMonitor.ShortDisplayName}.";
                AddWarning(fbWarn);
                itemWarnings.Add(fbWarn);
            }

            if (hasExisting && ambiguous)
            {
                string ambWarn = LocalizationService.Instance.IsTurkish
                    ? $"{item.Name}: aynı uygulamanın birden fazla benzer penceresi bulundu; sıradaki eşleşmemiş pencere ({matched!.Title}) birebir atandı."
                    : $"{item.Name}: multiple similar windows found; assigned next unclaimed window ({matched!.Title}) 1-to-1.";
                AddWarning(ambWarn);
                itemWarnings.Add(ambWarn);
            }

            if (!hasExisting && !targetExists)
            {
                string missingMsg = LocalizationService.Instance.IsTurkish
                    ? $"{item.Name} bulunamadı ({missingReason ?? item.Target})."
                    : $"{item.Name} not found ({missingReason ?? item.Target}).";
                AddWarning(missingMsg);
                pendingOrFailed++;
                planSlots[slotIndex] = new WorkspacePlacementPlan(
                    item, targetMonitor, usedFallback, tx, ty, tw, th,
                    ReusedExistingWindow: false, ExistingHwnd: IntPtr.Zero, TargetFound: false,
                    Warning: missingMsg, WasAmbiguousMatch: false, PlacementCompleted: false, WasLateOpened: false);
                continue;
            }

            string? combinedWarn = itemWarnings.Count > 0 ? string.Join(" | ", itemWarnings) : null;

            if (dryRun)
            {
                planSlots[slotIndex] = new WorkspacePlacementPlan(
                    item, targetMonitor, usedFallback, tx, ty, tw, th,
                    ReusedExistingWindow: hasExisting, ExistingHwnd: existingHwnd, TargetFound: true,
                    Warning: combinedWarn, WasAmbiguousMatch: ambiguous, PlacementCompleted: true, WasLateOpened: false);
                if (hasExisting) reused++; else launched++;
                continue;
            }

            if (item.DelayMs > 0)
                await activeDriver.DelayAsync(item.DelayMs, ct).ConfigureAwait(false);

            if (hasExisting)
            {
                bool positioned = activeDriver.PositionWindow(existingHwnd, tx, ty, tw, th, item.IsMaximized);
                if (positioned)
                {
                    reused++;
                }
                else
                {
                    pendingOrFailed++;
                    string posFail = $"{item.Name}: pencere yerleştirilemedi (HWND=0x{existingHwnd.ToInt64():X}).";
                    AddWarning(posFail);
                    combinedWarn = string.IsNullOrEmpty(combinedWarn) ? posFail : $"{combinedWarn} | {posFail}";
                }

                planSlots[slotIndex] = new WorkspacePlacementPlan(
                    item, targetMonitor, usedFallback, tx, ty, tw, th,
                    ReusedExistingWindow: true, ExistingHwnd: existingHwnd, TargetFound: true,
                    Warning: combinedWarn, WasAmbiguousMatch: ambiguous, PlacementCompleted: positioned, WasLateOpened: false);
            }
            else if (resolvedTarget is not null)
            {
                try
                {
                    // Refresh baseline before launch to avoid claiming unrelated pre-existing windows
                    foreach (var w in activeDriver.SnapshotOpenWindows(monitors))
                    {
                        if (w.Hwnd != IntPtr.Zero && !claimRegistry.IsClaimed(w.Hwnd))
                            preLaunchHwnds.TryAdd(w.Hwnd, 0);
                    }

                    var launchedProc = activeDriver.LaunchTarget(resolvedTarget, item.Arguments ?? string.Empty, item);
                    string expectedProc = ResolveProcessKey(item);

                    // Tracked late-opening wait task sharing the EXACT SAME atomic claimRegistry.
                    // Restore does NOT report success until placement completes or times out!
                    latePlacementTasks.Add(Task.Run(async () =>
                    {
                        IntPtr claimedLateHwnd = IntPtr.Zero;
                        bool placedOk = false;
                        string? lateWarning = combinedWarn;
                        try
                        {
                            var sw = Stopwatch.StartNew();
                            while (sw.ElapsedMilliseconds <= effectiveTimeoutMs)
                            {
                                ct.ThrowIfCancellationRequested();

                                // 1. Direct process main window handle check (atomically claimed)
                                if (launchedProc is not null && !launchedProc.HasExited)
                                {
                                    IntPtr mainHwnd = launchedProc.TryGetMainWindowHandle();
                                    if (mainHwnd != IntPtr.Zero &&
                                        !preLaunchHwnds.ContainsKey(mainHwnd) &&
                                        claimRegistry.TryClaim(mainHwnd, item.Id))
                                    {
                                        claimedLateHwnd = mainHwnd;
                                        break;
                                    }
                                }

                                // 2. Newly opened top-level windows matching this app (handles multi-process launchers like Chrome/VS Code/Explorer)
                                var nowWins = activeDriver.SnapshotOpenWindows(monitors);
                                var candidateList = nowWins
                                    .Where(w => w.Hwnd != IntPtr.Zero &&
                                                !preLaunchHwnds.ContainsKey(w.Hwnd) &&
                                                !claimRegistry.IsClaimed(w.Hwnd))
                                    .ToList();

                                if (candidateList.Count > 0)
                                {
                                    var bestNew = MatchBestUnclaimedWindow(item, candidateList, claimRegistry, targetMonitor, out _);
                                    if (bestNew is null && !string.IsNullOrEmpty(expectedProc))
                                    {
                                        bestNew = candidateList.FirstOrDefault(w =>
                                            w.ProcessName.Equals(expectedProc, StringComparison.OrdinalIgnoreCase));
                                    }

                                    if (bestNew is not null && claimRegistry.TryClaim(bestNew.Hwnd, item.Id))
                                    {
                                        claimedLateHwnd = bestNew.Hwnd;
                                        break;
                                    }
                                }

                                await activeDriver.DelayAsync(effectivePollMs, ct).ConfigureAwait(false);
                            }

                            if (claimedLateHwnd != IntPtr.Zero)
                            {
                                placedOk = activeDriver.PositionWindow(claimedLateHwnd, tx, ty, tw, th, item.IsMaximized);
                                if (!placedOk)
                                {
                                    string posWarn = $"{item.Name}: açılan pencere konumlandırılamadı (HWND=0x{claimedLateHwnd.ToInt64():X}).";
                                    AddWarning(posWarn);
                                    lateWarning = string.IsNullOrEmpty(lateWarning) ? posWarn : $"{lateWarning} | {posWarn}";
                                }
                            }
                            else
                            {
                                string timeoutWarn = LocalizationService.Instance.IsTurkish
                                    ? $"{item.Name}: pencere {effectiveTimeoutMs}ms içinde açılmadı; yerleştirme tamamlanamadı."
                                    : $"{item.Name}: window did not appear within {effectiveTimeoutMs}ms; placement not completed.";
                                AddWarning(timeoutWarn);
                                lateWarning = string.IsNullOrEmpty(lateWarning) ? timeoutWarn : $"{lateWarning} | {timeoutWarn}";
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            string err = $"{item.Name}: {ex.Message}";
                            AddWarning(err);
                            lateWarning = string.IsNullOrEmpty(lateWarning) ? err : $"{lateWarning} | {err}";
                        }
                        finally
                        {
                            launchedProc?.Dispose();
                        }

                        if (placedOk)
                            Interlocked.Increment(ref launched);
                        else
                            Interlocked.Increment(ref pendingOrFailed);

                        planSlots[slotIndex] = new WorkspacePlacementPlan(
                            item, targetMonitor, usedFallback, tx, ty, tw, th,
                            ReusedExistingWindow: false, ExistingHwnd: claimedLateHwnd, TargetFound: true,
                            Warning: lateWarning, WasAmbiguousMatch: false, PlacementCompleted: placedOk, WasLateOpened: true);
                    }, ct));
                }
                catch (Exception ex)
                {
                    pendingOrFailed++;
                    string err = $"{item.Name}: {ex.Message}";
                    AddWarning(err);
                    planSlots[slotIndex] = new WorkspacePlacementPlan(
                        item, targetMonitor, usedFallback, tx, ty, tw, th,
                        ReusedExistingWindow: false, ExistingHwnd: IntPtr.Zero, TargetFound: true,
                        Warning: err, WasAmbiguousMatch: false, PlacementCompleted: false, WasLateOpened: true);
                }
            }
        }

        // Wait for ALL delayed window openings & placements to complete before reporting restore results!
        if (latePlacementTasks.Count > 0)
        {
            await Task.WhenAll(latePlacementTasks).ConfigureAwait(false);
        }

        var finalPlans = planSlots.Where(p => p is not null).Select(p => p!).ToList();

        return new WorkspaceActivationResult(
            workspace.Id,
            workspace.Name,
            ActivatedCount: reused + launched,
            ReusedCount: reused,
            LaunchedCount: launched,
            FallbackMonitorCount: fallbacks,
            Warnings: warnings,
            Plans: finalPlans,
            PendingOrFailedCount: pendingOrFailed,
            ClaimedHwnds: claimRegistry.SnapshotClaims());
    }

    /// <summary>
    /// Backward-compatible overload using a HashSet of claimed HWNDs.
    /// </summary>
    public static OpenWindowInfo? MatchBestUnclaimedWindow(
        WorkspaceItem item,
        IReadOnlyList<OpenWindowInfo> openWindows,
        HashSet<IntPtr> claimedHwnds,
        MonitorInfoModel targetMonitor,
        out bool isAmbiguous) =>
        MatchBestUnclaimedWindowInternal(item, openWindows, hwnd => claimedHwnds.Contains(hwnd), targetMonitor, out isAmbiguous);

    /// <summary>
    /// Scores all UNCLAIMED open windows against a shared atomic WorkspaceWindowClaimRegistry.
    /// </summary>
    public static OpenWindowInfo? MatchBestUnclaimedWindow(
        WorkspaceItem item,
        IReadOnlyList<OpenWindowInfo> openWindows,
        WorkspaceWindowClaimRegistry claimRegistry,
        MonitorInfoModel targetMonitor,
        out bool isAmbiguous) =>
        MatchBestUnclaimedWindowInternal(item, openWindows, claimRegistry.IsClaimed, targetMonitor, out isAmbiguous);

    private static OpenWindowInfo? MatchBestUnclaimedWindowInternal(
        WorkspaceItem item,
        IReadOnlyList<OpenWindowInfo> openWindows,
        Func<IntPtr, bool> isClaimed,
        MonitorInfoModel targetMonitor,
        out bool isAmbiguous)
    {
        isAmbiguous = false;
        string expectedProc = ResolveProcessKey(item);
        string expectedExe = item.Kind == WorkspaceItemKind.Application && !string.IsNullOrWhiteSpace(item.Target)
            ? item.Target.Trim()
            : string.Empty;
        string expectedExeName = !string.IsNullOrEmpty(expectedExe) ? Path.GetFileName(expectedExe) : string.Empty;

        var scored = new List<(int Score, bool HasTitleOrClassDistinction, OpenWindowInfo Win)>();

        foreach (var win in openWindows)
        {
            if (win.Hwnd == IntPtr.Zero || isClaimed(win.Hwnd))
                continue;

            int score = 0;
            bool exactExeMatch = !string.IsNullOrEmpty(expectedExe) &&
                                 !string.IsNullOrEmpty(win.ExecutablePath) &&
                                 string.Equals(win.ExecutablePath, expectedExe, StringComparison.OrdinalIgnoreCase);

            bool exeFileMatch = !string.IsNullOrEmpty(expectedExeName) &&
                                !string.IsNullOrEmpty(win.ExecutablePath) &&
                                string.Equals(Path.GetFileName(win.ExecutablePath), expectedExeName, StringComparison.OrdinalIgnoreCase);

            bool procMatch = !string.IsNullOrEmpty(expectedProc) &&
                             string.Equals(win.ProcessName, expectedProc, StringComparison.OrdinalIgnoreCase);

            bool explorerFolderMatch = item.Kind == WorkspaceItemKind.Folder &&
                                       win.WindowClass.Equals("CabinetWClass", StringComparison.OrdinalIgnoreCase);

            if (!exactExeMatch && !exeFileMatch && !procMatch && !explorerFolderMatch)
                continue;

            if (exactExeMatch) score += 500;
            else if (exeFileMatch) score += 380;
            else if (procMatch) score += 300;
            else if (explorerFolderMatch) score += 260;

            bool distinct = false;

            // Window class hint
            if (!string.IsNullOrWhiteSpace(item.WindowClassHint) &&
                string.Equals(win.WindowClass, item.WindowClassHint, StringComparison.OrdinalIgnoreCase))
            {
                score += 180;
            }

            // Title hint (exact or partial match — distinguishes VS Code repos, Explorer folders, Chrome profiles)
            string titleHint = !string.IsNullOrWhiteSpace(item.TitleHint) ? item.TitleHint.Trim() : string.Empty;
            if (!string.IsNullOrEmpty(titleHint) && !string.IsNullOrWhiteSpace(win.Title))
            {
                if (string.Equals(win.Title, titleHint, StringComparison.OrdinalIgnoreCase))
                {
                    score += 240;
                    distinct = true;
                }
                else if (win.Title.Contains(titleHint, StringComparison.OrdinalIgnoreCase) ||
                         titleHint.Contains(win.Title, StringComparison.OrdinalIgnoreCase))
                {
                    score += 120;
                    distinct = true;
                }
            }
            else if (item.Kind == WorkspaceItemKind.Folder && !string.IsNullOrWhiteSpace(item.Target) && !string.IsNullOrWhiteSpace(win.Title))
            {
                string folderLeaf = Path.GetFileName(item.Target.TrimEnd(Path.DirectorySeparatorChar));
                if (!string.IsNullOrEmpty(folderLeaf) && win.Title.Contains(folderLeaf, StringComparison.OrdinalIgnoreCase))
                {
                    score += 180;
                    distinct = true;
                }
            }

            // Prefer window already living on the target monitor (minimizes jarring cross-monitor shuffling)
            if (win.Monitor is not null &&
                string.Equals(win.Monitor.DeviceName, targetMonitor.DeviceName, StringComparison.OrdinalIgnoreCase))
            {
                score += 60;
            }

            scored.Add((score, distinct, win));
        }

        if (scored.Count == 0) return null;

        scored.Sort((a, b) =>
        {
            int cmp = b.Score.CompareTo(a.Score);
            return cmp != 0 ? cmp : a.Win.Hwnd.ToInt64().CompareTo(b.Win.Hwnd.ToInt64());
        });

        var best = scored[0];
        if (scored.Count > 1 && !best.HasTitleOrClassDistinction && scored[1].Score == best.Score)
        {
            isAmbiguous = true;
        }
        return best.Win;
    }

    public static bool VerifyTargetExists(WorkspaceItem item, out string? resolvedPath, out string? reason)
    {
        resolvedPath = null;
        reason = null;

        if (string.IsNullOrWhiteSpace(item.Target))
        {
            reason = "Boş hedef";
            return false;
        }

        if (item.Kind == WorkspaceItemKind.WebUrl)
        {
            if (Uri.TryCreate(item.Target.Trim(), UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                resolvedPath = uri.ToString();
                return true;
            }
            reason = "Geçersiz URL";
            return false;
        }

        if (item.Kind == WorkspaceItemKind.Folder)
        {
            if (Directory.Exists(item.Target))
            {
                resolvedPath = item.Target;
                return true;
            }
            reason = "Klasör bulunamadı";
            return false;
        }

        if (File.Exists(item.Target))
        {
            resolvedPath = item.Target;
            return true;
        }

        string fileName = Path.GetFileName(item.Target);
        string? fromPath = FindExecutableOnPath(fileName);
        if (fromPath is not null)
        {
            resolvedPath = fromPath;
            return true;
        }

        reason = $"Uygulama kurulu değil: {fileName}";
        return false;
    }

    private static string? FindExecutableOnPath(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;

        var dirs = new List<string>();
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
            dirs.AddRange(pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.System));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps"));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application"));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application"));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application"));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Microsoft VS Code"));

        foreach (string dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    internal static bool PositionWindowNative(IntPtr hwnd, int x, int y, int width, int height, bool maximize)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return false;
        // Always restore first so maximized or minimized windows relocate cleanly to target monitor
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        ShowWindow(hwnd, SW_RESTORE);
        NativeMethods.MoveWindowPhysicalPixels(hwnd, x, y, width, height, resize: true, activate: false);
        if (maximize) ShowWindow(hwnd, SW_SHOWMAXIMIZED);
        return true;
    }

    /// <summary>
    /// Captures ALL visible top-level user windows (preserving every distinct window of Chrome, VS Code, Explorer, etc.).
    /// </summary>
    public static List<OpenWindowInfo> SnapshotOpenTopLevelWindows(IReadOnlyList<MonitorInfoModel> monitors)
    {
        var list = new List<OpenWindowInfo>();
        var orderedMonitors = monitors.OrderBy(m => m.PixelLeft).ToList();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd)) return true;
            if (GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero) return true;

            int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return true;

            var clsSb = new StringBuilder(128);
            int clsLen = NativeMethods.GetClassName(hwnd, clsSb, clsSb.Capacity);
            string winClass = clsLen > 0 ? clsSb.ToString(0, clsLen) : string.Empty;
            if (IgnoredShellWindowClasses.Contains(winClass)) return true;

            var titleSb = new StringBuilder(256);
            int titleLen = NativeMethods.GetWindowText(hwnd, titleSb, titleSb.Capacity);
            if (titleLen <= 0) return true;
            string title = titleSb.ToString(0, titleLen).Trim();

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == (uint)Environment.ProcessId) return true;

            string exePath = QueryProcessPathSafe(pid);
            string procName = string.IsNullOrEmpty(exePath) ? string.Empty : Path.GetFileNameWithoutExtension(exePath);
            if (string.IsNullOrEmpty(procName) || IgnoredCaptureProcesses.Contains(procName))
                return true;

            // Only include explorer.exe when it is a real File Explorer folder window (CabinetWClass)
            if (procName.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
                !winClass.Equals("CabinetWClass", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!NativeMethods.GetWindowRect(hwnd, out var rect)) return true;
            if (rect.Width < 120 || rect.Height < 80) return true;

            int cx = rect.Left + rect.Width / 2;
            int cy = rect.Top + rect.Height / 2;
            MonitorInfoModel? mon = orderedMonitors.Count > 0 ? FindMonitorContainingPoint(orderedMonitors, cx, cy) : null;

            var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            bool isMax = GetWindowPlacement(hwnd, ref placement) && placement.showCmd == SW_SHOWMAXIMIZED;

            list.Add(new OpenWindowInfo(
                hwnd, pid, procName, exePath, winClass, title, mon, isMax,
                rect.Left, rect.Top, rect.Width, rect.Height));
            return true;
        }, IntPtr.Zero);

        return list;
    }

    private static string ResolveProcessKey(WorkspaceItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.ProcessName)) return item.ProcessName.Trim();
        if (item.Kind == WorkspaceItemKind.Folder) return "explorer";
        if (item.Kind == WorkspaceItemKind.Application && !string.IsNullOrWhiteSpace(item.Target))
            return Path.GetFileNameWithoutExtension(item.Target);
        return string.Empty;
    }

    private static MonitorInfoModel FindMonitorContainingPoint(List<MonitorInfoModel> ordered, int px, int py)
    {
        foreach (var m in ordered)
        {
            if (px >= m.PixelLeft && px < m.PixelLeft + m.PixelWidth &&
                py >= m.PixelTop && py < m.PixelTop + m.PixelHeight)
                return m;
        }
        return ordered.FirstOrDefault(m => m.IsPrimary) ?? ordered[0];
    }

    private static string ResolveSlotForMonitor(List<MonitorInfoModel> ordered, MonitorInfoModel monitor)
    {
        if (ordered.Count <= 1) return "Center";
        int idx = ordered.FindIndex(m => m.DeviceName == monitor.DeviceName);
        if (idx <= 0) return "Left";
        if (idx >= ordered.Count - 1) return "Right";
        return "Center";
    }

    private static string QueryProcessPathSafe(uint pid)
    {
        IntPtr hProc = NativeMethods.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero) return string.Empty;
        try
        {
            var sb = new StringBuilder(512);
            uint size = (uint)sb.Capacity;
            return NativeMethods.QueryFullProcessImageName(hProc, 0, sb, ref size) ? sb.ToString(0, (int)size) : string.Empty;
        }
        catch { return string.Empty; }
        finally { NativeMethods.CloseHandle(hProc); }
    }
}
