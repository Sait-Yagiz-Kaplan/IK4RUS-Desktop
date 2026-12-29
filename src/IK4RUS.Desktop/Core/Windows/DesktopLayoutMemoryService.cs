using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Windows;

public readonly record struct LayoutArea(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsValid => Width > 0 && Height > 0;
}

public readonly record struct LayoutWindowIdentity(
    nint Handle,
    uint Pid,
    string WindowClass,
    string AppKey);

public sealed record LayoutMonitorInfo(
    string DeviceName,
    int MonitorIndex,
    bool IsPrimary,
    LayoutArea WorkArea,
    uint DpiX,
    uint DpiY)
{
    public double ScaleX => Math.Max(96u, DpiX) / 96.0;
    public double ScaleY => Math.Max(96u, DpiY) / 96.0;

    public static LayoutMonitorInfo FromMonitorInfoModel(MonitorInfoModel m) =>
        new(
            m.DeviceName,
            m.Index,
            m.IsPrimary,
            new LayoutArea(m.WorkLeft, m.WorkTop, m.WorkWidth, m.WorkHeight),
            m.DpiX > 0 ? m.DpiX : 96u,
            m.DpiY > 0 ? m.DpiY : 96u);
}

public sealed record LayoutWindowEntry(
    LayoutWindowIdentity Id,
    string Title,
    string MonitorDevice,
    int MonitorIndex,
    bool WasOnPrimary,
    LayoutArea SourceWorkArea,
    uint SourceDpiX,
    uint SourceDpiY,
    LayoutArea Bounds,
    LayoutArea RestorableBounds,
    TrackedWindowState WindowState,
    double RelativeX,
    double RelativeY,
    double RelativeWidth,
    double RelativeHeight)
{
    public static LayoutWindowEntry Create(
        LayoutWindowIdentity id,
        string title,
        LayoutMonitorInfo monitor,
        LayoutArea bounds,
        LayoutArea? restorableBounds = null,
        TrackedWindowState windowState = TrackedWindowState.Normal)
    {
        var normal = restorableBounds is { IsValid: true } rb ? rb : bounds;
        var work = monitor.WorkArea;
        double relX = work.Width > 0 ? Math.Clamp((normal.X - work.X) / (double)work.Width, 0.0, 0.98) : 0.0;
        double relY = work.Height > 0 ? Math.Clamp((normal.Y - work.Y) / (double)work.Height, 0.0, 0.98) : 0.0;
        double relW = work.Width > 0 ? Math.Clamp(normal.Width / (double)work.Width, 0.05, 1.0) : 1.0;
        double relH = work.Height > 0 ? Math.Clamp(normal.Height / (double)work.Height, 0.05, 1.0) : 1.0;

        return new LayoutWindowEntry(
            Id: id,
            Title: title ?? string.Empty,
            MonitorDevice: monitor.DeviceName,
            MonitorIndex: monitor.MonitorIndex,
            WasOnPrimary: monitor.IsPrimary,
            SourceWorkArea: work,
            SourceDpiX: monitor.DpiX > 0 ? monitor.DpiX : 96u,
            SourceDpiY: monitor.DpiY > 0 ? monitor.DpiY : 96u,
            Bounds: bounds,
            RestorableBounds: normal,
            WindowState: windowState,
            RelativeX: Math.Round(relX, 4),
            RelativeY: Math.Round(relY, 4),
            RelativeWidth: Math.Round(relW, 4),
            RelativeHeight: Math.Round(relH, 4));
    }
}

public sealed record LayoutMovePlan(
    LayoutWindowEntry Before,
    LayoutWindowEntry Target,
    bool MatchedByCrossInstanceFallback,
    bool UsedMonitorFallback,
    string? FallbackReason);

public sealed record LayoutPlanResult(
    IReadOnlyList<LayoutMovePlan> Moves,
    int SkippedMinimized,
    int SkippedMissing,
    int SkippedUnchanged,
    int SkippedReusedHandle,
    int FallbackMonitorCount);

public sealed record LayoutApplyResult(
    string TargetKey,
    bool Enabled,
    int AppliedCount,
    int PlannedCount,
    int FailedCount,
    int SkippedMinimized,
    int SkippedMissing,
    int SkippedReusedHandle,
    int FallbackMonitorCount,
    int UndoDepth,
    IReadOnlyList<string> FailureReasons);

/// <summary>
/// Persisted representation of a saved desktop layout.
/// NEVER stores transient Win32 HWNDs or PIDs on disk.
/// </summary>
public sealed class PersistedLayoutWindow
{
    public string AppKey { get; set; } = string.Empty;
    public string WindowClass { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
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
    public TrackedWindowState WindowState { get; set; } = TrackedWindowState.Normal;
    public double RelativeX { get; set; }
    public double RelativeY { get; set; }
    public double RelativeWidth { get; set; } = 1.0;
    public double RelativeHeight { get; set; } = 1.0;

    public LayoutWindowEntry ToEntry() => new(
        Id: new LayoutWindowIdentity(0, 0, WindowClass ?? string.Empty, AppKey ?? string.Empty),
        Title: Title ?? string.Empty,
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
        RelativeWidth: RelativeWidth > 0 ? RelativeWidth : 1.0,
        RelativeHeight: RelativeHeight > 0 ? RelativeHeight : 1.0);

    public static PersistedLayoutWindow FromEntry(LayoutWindowEntry e) => new()
    {
        AppKey = e.Id.AppKey,
        WindowClass = e.Id.WindowClass,
        Title = e.Title,
        MonitorDevice = e.MonitorDevice,
        MonitorIndex = e.MonitorIndex,
        WasOnPrimary = e.WasOnPrimary,
        SourceWorkX = e.SourceWorkArea.X,
        SourceWorkY = e.SourceWorkArea.Y,
        SourceWorkW = e.SourceWorkArea.Width,
        SourceWorkH = e.SourceWorkArea.Height,
        SourceDpiX = e.SourceDpiX,
        SourceDpiY = e.SourceDpiY,
        NormalX = e.RestorableBounds.X,
        NormalY = e.RestorableBounds.Y,
        NormalW = e.RestorableBounds.Width,
        NormalH = e.RestorableBounds.Height,
        WindowState = e.WindowState,
        RelativeX = e.RelativeX,
        RelativeY = e.RelativeY,
        RelativeWidth = e.RelativeWidth,
        RelativeHeight = e.RelativeHeight
    };
}

public sealed class NamedDesktopLayout
{
    public string Id { get; set; } = "dl-" + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public DateTime SavedUtc { get; set; } = DateTime.UtcNow;
    public List<PersistedLayoutWindow> Windows { get; set; } = [];
}

internal sealed class DesktopLayoutMemoryStoreDocument
{
    public int FormatVersion { get; set; } = 1;
    public Dictionary<int, List<PersistedLayoutWindow>> QuickSlots { get; set; } = new();
    public List<NamedDesktopLayout> NamedLayouts { get; set; } = [];
}

public interface IWindowLayoutBackend
{
    IReadOnlyList<LayoutWindowEntry> CaptureLiveWindows(IReadOnlyList<LayoutMonitorInfo> monitors);
    bool ApplyWindowPlacement(
        LayoutWindowIdentity identity,
        LayoutArea targetNormalBounds,
        TrackedWindowState targetState,
        out string? failureReason);
}

/// <summary>
/// Documented Win32 window placement backend for Desktop Layout Memory.
/// - Captures Normal and Maximized windows (plus accurate rcNormalPosition via GetWindowPlacement).
/// - Skips minimized, protected (DRM/affinity), synthetic, and own IK4RUS windows.
/// - Re-verifies HWND + PID before every move (prevents touching reused handles).
/// - Avoids SWP_ASYNCWINDOWPOS false positives so UIPI/rejected moves report honestly.
/// </summary>
public sealed class Win32WindowLayoutBackend : IWindowLayoutBackend
{
    private const int SW_SHOWMAXIMIZED = 3;
    private const int SW_RESTORE = 9;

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
    private static extern bool IsZoomed(IntPtr hWnd);

    private readonly WindowTrackerService _tracker;
    private readonly MonitorService _monitorService;

    public Win32WindowLayoutBackend(WindowTrackerService tracker, MonitorService monitorService)
    {
        _tracker = tracker;
        _monitorService = monitorService;
    }

    public IReadOnlyList<LayoutWindowEntry> CaptureLiveWindows(IReadOnlyList<LayoutMonitorInfo> monitors)
    {
        var monitorByDevice = monitors.ToDictionary(m => m.DeviceName, StringComparer.OrdinalIgnoreCase);
        var fullMonitors = _monitorService.GetMonitors()
            .ToDictionary(m => m.DeviceName, StringComparer.OrdinalIgnoreCase);
        var fallbackMon = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
        if (fallbackMon is null) return [];

        var snapshot = _tracker.RefreshSnapshot();
        var entries = new List<LayoutWindowEntry>(snapshot.Count);
        uint ownPid = (uint)Environment.ProcessId;

        foreach (var w in snapshot)
        {
            if (w.IsProtectedContent || w.SyntheticPreview is not null ||
                w.ProcessId == 0 || w.ProcessId == ownPid || w.Hwnd == IntPtr.Zero)
                continue;

            // Skip minimized windows during save so hidden/minimized state isn't disturbed
            if (w.WindowState == TrackedWindowState.Minimized)
                continue;

            if (w.Width <= 0 || w.Height <= 0)
                continue;

            if (!monitorByDevice.TryGetValue(w.MonitorDeviceName, out var mon))
                mon = fallbackMon;

            var bounds = new LayoutArea(w.Left, w.Top, w.Width, w.Height);
            var restorable = bounds;

            if (w.WindowState == TrackedWindowState.Maximized)
            {
                if (TryGetRestorableScreenBounds(w.Hwnd, fullMonitors.GetValueOrDefault(mon.DeviceName), out var wpBounds))
                    restorable = wpBounds;
                else
                    restorable = mon.WorkArea;
            }

            var id = new LayoutWindowIdentity(w.Hwnd, w.ProcessId, w.WindowClass, w.AppKey);
            entries.Add(LayoutWindowEntry.Create(id, w.Title, mon, bounds, restorable, w.WindowState));
        }

        return entries;
    }

    public bool ApplyWindowPlacement(
        LayoutWindowIdentity identity,
        LayoutArea targetNormalBounds,
        TrackedWindowState targetState,
        out string? failureReason)
    {
        failureReason = null;
        if (identity.Handle == IntPtr.Zero || !NativeMethods.IsWindow(identity.Handle))
        {
            failureReason = "WindowClosed";
            return false;
        }

        if (NativeMethods.GetWindowThreadProcessId(identity.Handle, out uint livePid) == 0 ||
            livePid != identity.Pid)
        {
            failureReason = "ReusedHandle";
            return false;
        }

        if (IsIconic(identity.Handle))
        {
            failureReason = "Minimized";
            return false;
        }

        if (!targetNormalBounds.IsValid)
        {
            failureReason = "InvalidBounds";
            return false;
        }

        bool currentlyMaximized = IsZoomed(identity.Handle);

        // Unmaximize first before moving normal bounds so SetWindowPos targets the correct monitor/size
        if (currentlyMaximized)
        {
            ShowWindow(identity.Handle, SW_RESTORE);
        }

        bool moved = NativeMethods.SetWindowPos(
            identity.Handle,
            IntPtr.Zero,
            targetNormalBounds.X,
            targetNormalBounds.Y,
            targetNormalBounds.Width,
            targetNormalBounds.Height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

        if (!moved)
        {
            int err = Marshal.GetLastWin32Error();
            failureReason = err == 5 ? "AccessDeniedUIPI" : $"SetWindowPosFailed({err})";
            return false;
        }

        if (targetState == TrackedWindowState.Maximized)
        {
            ShowWindow(identity.Handle, SW_SHOWMAXIMIZED);
        }

        return true;
    }

    private static bool TryGetRestorableScreenBounds(IntPtr hwnd, MonitorInfoModel? monitor, out LayoutArea bounds)
    {
        bounds = default;
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref wp)) return false;

        int offsetX = monitor is not null ? monitor.WorkLeft - monitor.PixelLeft : 0;
        int offsetY = monitor is not null ? monitor.WorkTop - monitor.PixelTop : 0;

        int x = wp.rcNormalPosition.Left + offsetX;
        int y = wp.rcNormalPosition.Top + offsetY;
        int w = wp.rcNormalPosition.Width;
        int h = wp.rcNormalPosition.Height;
        if (w <= 0 || h <= 0) return false;

        bounds = new LayoutArea(x, y, w, h);
        return true;
    }
}

/// <summary>
/// V3.0 Desktop Layout Memory service (Feature #1):
/// - Integrates and hardens the 3-slot session layout workflow from dev/v3-session-layouts
///   plus named persisted layouts (never storing transient HWNDs on disk).
/// - Strict independent opt-in/disable switch (zero background timers/polling when disabled or idle).
/// - Single-window and 1-to-1 multiple-same-app matching, strict reused-handle rejection,
///   monitor fallback, mixed-DPI & negative-origin work-area clamping, Normal+Maximized+restorable
///   geometry, and bounded Undo stack with partial-failure retention.
/// </summary>
public sealed class DesktopLayoutMemoryService : IIk4rusService
{
    public const int QuickSlotCount = 3;
    public const int MaxNamedLayouts = 24;
    public const int MaxWindowsPerLayout = 48;
    public const int MaxUndoDepth = 10;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly IWindowLayoutBackend? _backend;
    private readonly Func<IReadOnlyList<LayoutMonitorInfo>>? _monitorProvider;

    private readonly Dictionary<int, LayoutWindowEntry[]> _sessionSlots = new();
    private readonly Dictionary<string, NamedDesktopLayout> _namedLayouts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<LayoutWindowEntry[]> _undoStack = [];

    private bool _isEnabled;
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;

    public string ServiceId => "DesktopLayoutMemoryService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => 0;
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled => _isEnabled;
    public int UndoDepth { get { lock (_gate) return _undoStack.Count; } }

    public event Action? LayoutsChanged;

    public DesktopLayoutMemoryService(
        string dataDirectory,
        IWindowLayoutBackend? backend = null,
        Func<IReadOnlyList<LayoutMonitorInfo>>? monitorProvider = null,
        bool enabled = false)
    {
        _storePath = Path.Combine(dataDirectory, "desktop_layout_memory.json");
        _backend = backend;
        _monitorProvider = monitorProvider;
        _isEnabled = enabled;
        _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        LoadPersisted();
    }

    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            _isEnabled = enabled;
            _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        }
        LayoutsChanged?.Invoke();
    }

    public int GetQuickSlotCount(int slot)
    {
        if (slot is < 1 or > QuickSlotCount) return 0;
        lock (_gate)
        {
            return _sessionSlots.TryGetValue(slot, out var entries) ? entries.Length : 0;
        }
    }

    public IReadOnlyList<LayoutWindowEntry> GetQuickSlotEntries(int slot)
    {
        if (slot is < 1 or > QuickSlotCount) return [];
        lock (_gate)
        {
            return _sessionSlots.TryGetValue(slot, out var entries) ? entries.ToArray() : [];
        }
    }

    public IReadOnlyList<NamedDesktopLayout> GetNamedLayouts()
    {
        lock (_gate)
        {
            return _namedLayouts.Values
                .OrderByDescending(l => l.SavedUtc)
                .ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public NamedDesktopLayout? GetNamedLayout(string idOrName)
    {
        if (string.IsNullOrWhiteSpace(idOrName)) return null;
        string key = idOrName.Trim();
        lock (_gate)
        {
            if (_namedLayouts.TryGetValue(key, out var exact)) return exact;
            return _namedLayouts.Values.FirstOrDefault(l =>
                l.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
        }
    }

    public int SaveQuickSlot(int slot, IEnumerable<LayoutWindowEntry> current)
    {
        if (slot is < 1 or > QuickSlotCount)
            throw new ArgumentOutOfRangeException(nameof(slot), "Quick slot must be 1..3.");
        if (!_isEnabled) return 0;

        var filtered = NormalizeCaptureEntries(current);
        if (filtered.Length == 0) return 0; // Empty capture preserves existing slot safely

        lock (_gate)
        {
            _sessionSlots[slot] = filtered;
            SavePersistedLocked();
        }
        LayoutsChanged?.Invoke();
        return filtered.Length;
    }

    public int CaptureQuickSlot(int slot)
    {
        if (!_isEnabled || _backend is null || _monitorProvider is null) return 0;
        var monitors = _monitorProvider();
        if (monitors.Count == 0) return 0;
        var captured = _backend.CaptureLiveWindows(monitors);
        return SaveQuickSlot(slot, captured);
    }

    public NamedDesktopLayout? SaveNamedLayout(string name, IEnumerable<LayoutWindowEntry> current, string? existingId = null)
    {
        if (!_isEnabled) return null;
        var filtered = NormalizeCaptureEntries(current);
        if (filtered.Length == 0) return null;

        string cleanName = string.IsNullOrWhiteSpace(name)
            ? $"Layout {DateTime.Now:HH:mm}"
            : name.Trim();

        NamedDesktopLayout result;
        lock (_gate)
        {
            string id = !string.IsNullOrWhiteSpace(existingId)
                ? existingId.Trim()
                : "dl-" + Guid.NewGuid().ToString("N")[..8];

            if (!_namedLayouts.ContainsKey(id) && _namedLayouts.Count >= MaxNamedLayouts)
            {
                var oldest = _namedLayouts.Values.OrderBy(l => l.SavedUtc).FirstOrDefault();
                if (oldest is not null) _namedLayouts.Remove(oldest.Id);
            }

            var layout = new NamedDesktopLayout
            {
                Id = id,
                Name = cleanName,
                SavedUtc = DateTime.UtcNow,
                Windows = filtered.Select(PersistedLayoutWindow.FromEntry).ToList()
            };
            _namedLayouts[id] = layout;
            SavePersistedLocked();
            result = layout;
        }
        LayoutsChanged?.Invoke();
        return result;
    }

    public NamedDesktopLayout? CaptureNamedLayout(string name, string? existingId = null)
    {
        if (!_isEnabled || _backend is null || _monitorProvider is null) return null;
        var monitors = _monitorProvider();
        if (monitors.Count == 0) return null;
        return SaveNamedLayout(name, _backend.CaptureLiveWindows(monitors), existingId);
    }

    public bool DeleteNamedLayout(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        bool removed;
        lock (_gate)
        {
            removed = _namedLayouts.Remove(id.Trim());
            if (removed) SavePersistedLocked();
        }
        if (removed) LayoutsChanged?.Invoke();
        return removed;
    }

    public LayoutPlanResult PlanQuickSlot(
        int slot,
        IEnumerable<LayoutWindowEntry> liveWindows,
        IReadOnlyList<LayoutMonitorInfo> monitors,
        bool allowCrossInstanceFallback = false)
    {
        if (slot is < 1 or > QuickSlotCount)
            throw new ArgumentOutOfRangeException(nameof(slot));

        LayoutWindowEntry[] saved;
        lock (_gate)
        {
            saved = _sessionSlots.TryGetValue(slot, out var arr) ? arr.ToArray() : [];
        }

        // If slot was reloaded from disk, handles are 0 -> allow safe cross-instance 1-to-1 matching
        bool crossInstance = allowCrossInstanceFallback || (saved.Length > 0 && saved.All(s => s.Id.Handle == 0));
        return PlanEntries(saved, liveWindows, monitors, crossInstance);
    }

    public LayoutPlanResult PlanNamedLayout(
        string idOrName,
        IEnumerable<LayoutWindowEntry> liveWindows,
        IReadOnlyList<LayoutMonitorInfo> monitors)
    {
        var layout = GetNamedLayout(idOrName);
        if (layout is null) return new LayoutPlanResult([], 0, 0, 0, 0, 0);
        var saved = layout.Windows.Select(w => w.ToEntry()).ToArray();
        return PlanEntries(saved, liveWindows, monitors, allowCrossInstanceFallback: true);
    }

    public LayoutPlanResult PlanUndo(
        IEnumerable<LayoutWindowEntry> liveWindows,
        IReadOnlyList<LayoutMonitorInfo> monitors)
    {
        LayoutWindowEntry[] top;
        lock (_gate)
        {
            if (_undoStack.Count == 0) return new LayoutPlanResult([], 0, 0, 0, 0, 0);
            top = _undoStack[^1].ToArray();
        }
        // Undo MUST strictly match original live handles & PIDs (never touch reused handles or unrelated windows!)
        return PlanEntries(top, liveWindows, monitors, allowCrossInstanceFallback: false);
    }

    public LayoutApplyResult RestoreQuickSlot(int slot, bool allowCrossInstanceFallback = false)
    {
        if (!_isEnabled)
            return DisabledResult($"slot-{slot}");
        if (_backend is null || _monitorProvider is null)
            return EmptyResult($"slot-{slot}");

        var monitors = _monitorProvider();
        var live = _backend.CaptureLiveWindows(monitors);
        var plan = PlanQuickSlot(slot, live, monitors, allowCrossInstanceFallback);
        return ExecutePlan($"slot-{slot}", plan, isUndo: false);
    }

    public LayoutApplyResult RestoreNamedLayout(string idOrName)
    {
        if (!_isEnabled)
            return DisabledResult(idOrName);
        if (_backend is null || _monitorProvider is null)
            return EmptyResult(idOrName);

        var monitors = _monitorProvider();
        var live = _backend.CaptureLiveWindows(monitors);
        var plan = PlanNamedLayout(idOrName, live, monitors);
        return ExecutePlan(idOrName, plan, isUndo: false);
    }

    public LayoutApplyResult UndoLastRestore()
    {
        if (!_isEnabled)
            return DisabledResult("undo");
        if (_backend is null || _monitorProvider is null)
            return EmptyResult("undo");

        var monitors = _monitorProvider();
        var live = _backend.CaptureLiveWindows(monitors);
        var plan = PlanUndo(live, monitors);
        return ExecutePlan("undo", plan, isUndo: true);
    }

    /// <summary>
    /// Executes a computed move plan against the configured backend and updates the bounded Undo stack safely.
    /// </summary>
    public LayoutApplyResult ExecutePlan(string targetKey, LayoutPlanResult plan, bool isUndo)
    {
        if (!_isEnabled)
            return DisabledResult(targetKey);
        if (_backend is null)
            return EmptyResult(targetKey);

        var applied = new List<LayoutMovePlan>(plan.Moves.Count);
        var failed = new List<LayoutMovePlan>();
        var failureReasons = new List<string>();

        foreach (var move in plan.Moves)
        {
            bool ok = _backend.ApplyWindowPlacement(
                move.Before.Id,
                move.Target.RestorableBounds,
                move.Target.WindowState,
                out string? reason);

            if (ok)
            {
                applied.Add(move);
            }
            else
            {
                failed.Add(move);
                if (!string.IsNullOrWhiteSpace(reason))
                    failureReasons.Add(reason);
            }
        }

        RecordAppliedMoves(isUndo, applied, failed);
        LayoutsChanged?.Invoke();

        return new LayoutApplyResult(
            TargetKey: targetKey,
            Enabled: true,
            AppliedCount: applied.Count,
            PlannedCount: plan.Moves.Count,
            FailedCount: failed.Count,
            SkippedMinimized: plan.SkippedMinimized,
            SkippedMissing: plan.SkippedMissing,
            SkippedReusedHandle: plan.SkippedReusedHandle,
            FallbackMonitorCount: plan.FallbackMonitorCount,
            UndoDepth: UndoDepth,
            FailureReasons: failureReasons);
    }

    /// <summary>
    /// Updates the bounded undo stack after a restore or undo execution.
    /// Exposed internally so pure planner tests can also exercise undo retention directly.
    /// </summary>
    internal void RecordAppliedMoves(
        bool isUndo,
        IReadOnlyList<LayoutMovePlan> applied,
        IReadOnlyList<LayoutMovePlan>? failed = null)
    {
        lock (_gate)
        {
            if (isUndo)
            {
                if (_undoStack.Count == 0) return;

                if (failed is { Count: > 0 })
                {
                    // Retain ONLY entries whose undo move failed so user can safely retry
                    var failedHandles = failed.Select(m => m.Before.Id.Handle).ToHashSet();
                    var remaining = _undoStack[^1].Where(e => failedHandles.Contains(e.Id.Handle)).ToArray();
                    if (remaining.Length > 0)
                        _undoStack[^1] = remaining;
                    else
                        _undoStack.RemoveAt(_undoStack.Count - 1);
                }
                else if (applied.Count > 0)
                {
                    var appliedHandles = applied.Select(m => m.Before.Id.Handle).ToHashSet();
                    var remaining = _undoStack[^1].Where(e => !appliedHandles.Contains(e.Id.Handle)).ToArray();
                    if (remaining.Length > 0)
                        _undoStack[^1] = remaining;
                    else
                        _undoStack.RemoveAt(_undoStack.Count - 1);
                }
                else
                {
                    // Zero applied and zero failed (e.g., all windows already closed or unchanged)
                    // Only retain if explicitly failed; if nothing could be applied, keep until cleared or popped
                }
            }
            else if (applied.Count > 0)
            {
                var beforeBatch = applied.Select(m => m.Before).ToArray();
                _undoStack.Add(beforeBatch);
                while (_undoStack.Count > MaxUndoDepth)
                    _undoStack.RemoveAt(0);
            }
        }
    }

    /// <summary>
    /// Pure deterministic restore planner:
    /// - Safely deduplicates live windows (never throws on duplicate keys).
    /// - Rejects reused handles (same HWND with different PID/Class/App).
    /// - Supports 1-to-1 matching for multiple windows of the same app without touching unrelated windows.
    /// - Resolves disconnected/renumbered monitors via exact device -> index -> primary fallback.
    /// - Computes DPI-aware, work-area-clamped normal bounds and preserves Maximized/Normal state transitions.
    /// </summary>
    public static LayoutPlanResult PlanEntries(
        IReadOnlyList<LayoutWindowEntry> savedEntries,
        IEnumerable<LayoutWindowEntry> liveWindows,
        IReadOnlyList<LayoutMonitorInfo> monitors,
        bool allowCrossInstanceFallback)
    {
        if (savedEntries.Count == 0 || monitors.Count == 0)
            return new LayoutPlanResult([], 0, savedEntries.Count, 0, 0, 0);

        var validMonitors = monitors.Where(m => m.WorkArea.IsValid).ToList();
        if (validMonitors.Count == 0)
            return new LayoutPlanResult([], 0, savedEntries.Count, 0, 0, 0);

        // Deduplicate live windows safely by Handle (never crash with ToDictionary)
        var liveList = new List<LayoutWindowEntry>();
        var liveByHandle = new Dictionary<nint, LayoutWindowEntry>();
        foreach (var lw in liveWindows)
        {
            if (lw.Id.Handle == 0 || !lw.Bounds.IsValid) continue;
            if (liveByHandle.TryAdd(lw.Id.Handle, lw))
                liveList.Add(lw);
        }

        var claimedLiveHandles = new HashSet<nint>();
        var reusedHandles = new HashSet<nint>();
        var matchedPairs = new (LayoutWindowEntry Saved, LayoutWindowEntry Live, bool CrossInstance)?[savedEntries.Count];

        int skippedMinimized = 0;
        int skippedMissing = 0;
        int skippedUnchanged = 0;
        int skippedReusedHandle = 0;
        int fallbackMonitors = 0;

        // Pass 1: Strict exact live handle + PID + Class + App matching
        for (int i = 0; i < savedEntries.Count; i++)
        {
            var saved = savedEntries[i];
            if (saved.Id.Handle == 0) continue;

            if (liveByHandle.TryGetValue(saved.Id.Handle, out var candidate))
            {
                if (IsExactLiveMatch(saved.Id, candidate.Id))
                {
                    if (claimedLiveHandles.Add(candidate.Id.Handle))
                    {
                        matchedPairs[i] = (saved, candidate, false);
                    }
                }
                else
                {
                    // Handle was recycled by a different process/window — NEVER touch it!
                    reusedHandles.Add(saved.Id.Handle);
                    skippedReusedHandle++;
                }
            }
        }

        // Pass 2: Deterministic 1-to-1 fallback matching for persisted/reopened windows
        if (allowCrossInstanceFallback)
        {
            for (int i = 0; i < savedEntries.Count; i++)
            {
                if (matchedPairs[i].HasValue) continue;
                var saved = savedEntries[i];

                // If saved entry had a live handle that was reused by another process, do not steal it
                if (saved.Id.Handle != 0 && reusedHandles.Contains(saved.Id.Handle))
                    continue;

                var best = FindBestUnclaimedCrossInstanceMatch(saved, liveList, claimedLiveHandles, reusedHandles);
                if (best is not null && claimedLiveHandles.Add(best.Id.Handle))
                {
                    matchedPairs[i] = (saved, best, true);
                }
            }
        }

        var moves = new List<LayoutMovePlan>();

        for (int i = 0; i < savedEntries.Count; i++)
        {
            var pair = matchedPairs[i];
            if (!pair.HasValue)
            {
                // Avoid double-counting reused handle skips as missing
                if (!(savedEntries[i].Id.Handle != 0 && reusedHandles.Contains(savedEntries[i].Id.Handle)))
                    skippedMissing++;
                continue;
            }

            var (saved, before, isCrossInstance) = pair.Value;

            if (before.WindowState == TrackedWindowState.Minimized)
            {
                skippedMinimized++;
                continue;
            }

            var (targetMon, usedFallback, fallbackReason) = ResolveTargetMonitor(saved, validMonitors);
            if (usedFallback) fallbackMonitors++;

            var targetNormal = ComputeTargetNormalBounds(saved, targetMon, usedFallback);
            var targetState = saved.WindowState == TrackedWindowState.Maximized
                ? TrackedWindowState.Maximized
                : TrackedWindowState.Normal;
            var targetBounds = targetState == TrackedWindowState.Maximized
                ? targetMon.WorkArea
                : targetNormal;

            bool sameMonitor = string.Equals(before.MonitorDevice, targetMon.DeviceName, StringComparison.OrdinalIgnoreCase);
            bool alreadyMatches =
                before.WindowState == targetState &&
                sameMonitor &&
                (targetState == TrackedWindowState.Maximized
                    ? before.RestorableBounds == targetNormal
                    : before.Bounds == targetNormal);

            if (alreadyMatches)
            {
                skippedUnchanged++;
                continue;
            }

            var targetEntry = LayoutWindowEntry.Create(
                before.Id,
                before.Title,
                targetMon,
                targetBounds,
                targetNormal,
                targetState);

            moves.Add(new LayoutMovePlan(
                Before: before,
                Target: targetEntry,
                MatchedByCrossInstanceFallback: isCrossInstance,
                UsedMonitorFallback: usedFallback,
                FallbackReason: fallbackReason));
        }

        return new LayoutPlanResult(
            Moves: moves,
            SkippedMinimized: skippedMinimized,
            SkippedMissing: skippedMissing,
            SkippedUnchanged: skippedUnchanged,
            SkippedReusedHandle: skippedReusedHandle,
            FallbackMonitorCount: fallbackMonitors);
    }

    public static (LayoutMonitorInfo Monitor, bool UsedFallback, string? Reason) ResolveTargetMonitor(
        LayoutWindowEntry saved,
        IReadOnlyList<LayoutMonitorInfo> monitors)
    {
        if (!string.IsNullOrWhiteSpace(saved.MonitorDevice))
        {
            var exact = monitors.FirstOrDefault(m =>
                m.DeviceName.Equals(saved.MonitorDevice, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
                return (exact, false, null);
        }

        if (saved.MonitorIndex > 0)
        {
            var byIndex = monitors.FirstOrDefault(m => m.MonitorIndex == saved.MonitorIndex);
            if (byIndex is not null)
                return (byIndex, true, "MonitorIndexFallback");
        }

        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        return (primary, true, "PrimaryFallback");
    }

    public static LayoutArea ComputeTargetNormalBounds(
        LayoutWindowEntry saved,
        LayoutMonitorInfo targetMon,
        bool usedMonitorFallback)
    {
        var work = targetMon.WorkArea;
        var srcNormal = saved.RestorableBounds.IsValid ? saved.RestorableBounds : saved.Bounds;
        if (!srcNormal.IsValid)
            return work;

        uint srcDpiX = saved.SourceDpiX > 0 ? saved.SourceDpiX : 96u;
        uint srcDpiY = saved.SourceDpiY > 0 ? saved.SourceDpiY : 96u;
        uint dstDpiX = targetMon.DpiX > 0 ? targetMon.DpiX : 96u;
        uint dstDpiY = targetMon.DpiY > 0 ? targetMon.DpiY : 96u;

        bool sameMonitorGeometryAndDpi =
            !usedMonitorFallback &&
            saved.SourceWorkArea == work &&
            srcDpiX == dstDpiX &&
            srcDpiY == dstDpiY;

        int rawX, rawY, rawW, rawH;

        if (sameMonitorGeometryAndDpi)
        {
            rawX = srcNormal.X;
            rawY = srcNormal.Y;
            rawW = srcNormal.Width;
            rawH = srcNormal.Height;
        }
        else if (!usedMonitorFallback && saved.SourceWorkArea.IsValid && saved.SourceWorkArea.Width == work.Width && saved.SourceWorkArea.Height == work.Height)
        {
            // Same monitor dimensions, DPI changed -> scale dimensions by DPI ratio and keep relative offset
            double dpiRatioX = dstDpiX / (double)srcDpiX;
            double dpiRatioY = dstDpiY / (double)srcDpiY;
            rawW = (int)Math.Round(srcNormal.Width * dpiRatioX);
            rawH = (int)Math.Round(srcNormal.Height * dpiRatioY);
            rawX = work.X + (int)Math.Round(saved.RelativeX * work.Width);
            rawY = work.Y + (int)Math.Round(saved.RelativeY * work.Height);
        }
        else
        {
            // Monitor fallback or resolution/orientation change:
            // project position proportionally inside target work area and scale size with DPI ratio, clamped cleanly.
            double dpiRatioX = dstDpiX / (double)srcDpiX;
            double dpiRatioY = dstDpiY / (double)srcDpiY;
            int dpiScaledW = (int)Math.Round(srcNormal.Width * dpiRatioX);
            int dpiScaledH = (int)Math.Round(srcNormal.Height * dpiRatioY);
            int relScaledW = saved.RelativeWidth > 0 ? (int)Math.Round(saved.RelativeWidth * work.Width) : dpiScaledW;
            int relScaledH = saved.RelativeHeight > 0 ? (int)Math.Round(saved.RelativeHeight * work.Height) : dpiScaledH;

            // If target monitor is smaller than DPI-scaled size, fit proportionally; otherwise preserve DPI-consistent size
            rawW = dpiScaledW > work.Width ? Math.Min(relScaledW, work.Width) : dpiScaledW;
            rawH = dpiScaledH > work.Height ? Math.Min(relScaledH, work.Height) : dpiScaledH;

            rawX = work.X + (int)Math.Round(saved.RelativeX * work.Width);
            rawY = work.Y + (int)Math.Round(saved.RelativeY * work.Height);
        }

        int minW = Math.Min(work.Width, Math.Max(160, (int)Math.Round(240 * targetMon.ScaleX)));
        int minH = Math.Min(work.Height, Math.Max(120, (int)Math.Round(160 * targetMon.ScaleY)));

        int w = Math.Clamp(rawW, minW, work.Width);
        int h = Math.Clamp(rawH, minH, work.Height);
        int x = Math.Clamp(rawX, work.X, work.X + work.Width - w);
        int y = Math.Clamp(rawY, work.Y, work.Y + work.Height - h);

        return new LayoutArea(x, y, w, h);
    }

    private static bool IsExactLiveMatch(LayoutWindowIdentity saved, LayoutWindowIdentity live) =>
        saved.Handle == live.Handle &&
        saved.Pid == live.Pid &&
        string.Equals(saved.WindowClass, live.WindowClass, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(saved.AppKey, live.AppKey, StringComparison.OrdinalIgnoreCase);

    private static LayoutWindowEntry? FindBestUnclaimedCrossInstanceMatch(
        LayoutWindowEntry saved,
        IReadOnlyList<LayoutWindowEntry> liveList,
        HashSet<nint> claimedLiveHandles,
        HashSet<nint> reusedHandles)
    {
        if (string.IsNullOrWhiteSpace(saved.Id.AppKey))
            return null;

        LayoutWindowEntry? best = null;
        double bestScore = double.NegativeInfinity;

        foreach (var live in liveList)
        {
            if (claimedLiveHandles.Contains(live.Id.Handle) || reusedHandles.Contains(live.Id.Handle))
                continue;

            // Strict app + class gate: NEVER touch unrelated applications or mismatched window classes
            if (!string.Equals(saved.Id.AppKey, live.Id.AppKey, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrWhiteSpace(saved.Id.WindowClass) &&
                !string.IsNullOrWhiteSpace(live.Id.WindowClass) &&
                !string.Equals(saved.Id.WindowClass, live.Id.WindowClass, StringComparison.OrdinalIgnoreCase))
                continue;

            double score = 100.0;

            if (!string.IsNullOrWhiteSpace(saved.Title) && !string.IsNullOrWhiteSpace(live.Title))
            {
                if (string.Equals(saved.Title, live.Title, StringComparison.OrdinalIgnoreCase))
                    score += 1000.0;
                else if (live.Title.Contains(saved.Title, StringComparison.OrdinalIgnoreCase) ||
                         saved.Title.Contains(live.Title, StringComparison.OrdinalIgnoreCase))
                    score += 400.0;
            }

            if (string.Equals(saved.MonitorDevice, live.MonitorDevice, StringComparison.OrdinalIgnoreCase))
                score += 200.0;
            else if (saved.MonitorIndex == live.MonitorIndex)
                score += 100.0;

            if (saved.WindowState == live.WindowState)
                score += 25.0;

            // Tie-breaker: closer existing geometry center prefers the closest matching window among multiples
            double dx = (saved.RestorableBounds.X + saved.RestorableBounds.Width * 0.5) -
                        (live.RestorableBounds.X + live.RestorableBounds.Width * 0.5);
            double dy = (saved.RestorableBounds.Y + saved.RestorableBounds.Height * 0.5) -
                        (live.RestorableBounds.Y + live.RestorableBounds.Height * 0.5);
            double dist = Math.Sqrt(dx * dx + dy * dy);
            score -= Math.Min(90.0, dist / 100.0);

            if (score > bestScore)
            {
                bestScore = score;
                best = live;
            }
        }

        return best;
    }

    private static LayoutWindowEntry[] NormalizeCaptureEntries(IEnumerable<LayoutWindowEntry> current)
    {
        var list = new List<LayoutWindowEntry>();
        var seenHandles = new HashSet<nint>();

        foreach (var entry in current)
        {
            if (list.Count >= MaxWindowsPerLayout) break;
            if (!entry.Bounds.IsValid) continue;
            if (entry.WindowState == TrackedWindowState.Minimized) continue;
            if (entry.Id.Handle != 0 && !seenHandles.Add(entry.Id.Handle)) continue;
            list.Add(entry);
        }

        return list.ToArray();
    }

    private LayoutApplyResult DisabledResult(string key) =>
        new(key, Enabled: false, 0, 0, 0, 0, 0, 0, 0, UndoDepth, ["Disabled"]);

    private LayoutApplyResult EmptyResult(string key) =>
        new(key, Enabled: _isEnabled, 0, 0, 0, 0, 0, 0, 0, UndoDepth, []);

    private void LoadPersisted()
    {
        try
        {
            var res = AtomicJsonStore.LoadWithRecovery<DesktopLayoutMemoryStoreDocument>(_storePath, JsonOpts);
            if (res.Value is null) return;

            lock (_gate)
            {
                foreach (var kv in res.Value.QuickSlots ?? [])
                {
                    if (kv.Key is >= 1 and <= QuickSlotCount && kv.Value is { Count: > 0 })
                    {
                        _sessionSlots[kv.Key] = kv.Value
                            .Take(MaxWindowsPerLayout)
                            .Select(w => w.ToEntry())
                            .Where(e => e.RestorableBounds.IsValid)
                            .ToArray();
                    }
                }

                foreach (var named in res.Value.NamedLayouts ?? [])
                {
                    if (string.IsNullOrWhiteSpace(named.Id) || named.Windows is null) continue;
                    named.Windows = named.Windows.Take(MaxWindowsPerLayout).ToList();
                    _namedLayouts[named.Id] = named;
                }
            }
        }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
        }
    }

    private void SavePersistedLocked()
    {
        try
        {
            var doc = new DesktopLayoutMemoryStoreDocument
            {
                FormatVersion = 1,
                QuickSlots = _sessionSlots.ToDictionary(
                    kv => kv.Key,
                    kv => kv.Value.Select(PersistedLayoutWindow.FromEntry).ToList()),
                NamedLayouts = _namedLayouts.Values.OrderByDescending(l => l.SavedUtc).ToList()
            };
            AtomicJsonStore.SaveAtomic(_storePath, doc, JsonOpts);
        }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
        }
    }

    public void Start() => SetEnabled(true);
    public void Stop() => SetEnabled(false);
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = _isEnabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose()
    {
        lock (_gate)
        {
            _undoStack.Clear();
            _state = ServiceLifecycleState.Disposed;
        }
    }
}
