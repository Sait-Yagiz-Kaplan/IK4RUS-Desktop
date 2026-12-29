using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.Core;
using IK4RUS.Desktop.Core.Ambient;
using IK4RUS.Desktop.Core.Automation;
using IK4RUS.Desktop.Core.Corners;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Gaming;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Input;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.QuickPreview;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.SmartFolders;
using IK4RUS.Desktop.Core.Spaces;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Core.Wallpaper;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Core.Workspaces;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;
using IK4RUS.Desktop.Shell.Automation;
using IK4RUS.Desktop.Shell.ControlCenter;
using IK4RUS.Desktop.Shell.DynamicCore;
using IK4RUS.Desktop.Shell.Performance;
using IK4RUS.Desktop.Shell.QuickPreview;
using IK4RUS.Desktop.Shell.QuickWheel;
using IK4RUS.Desktop.Shell.SettingsUi;
using IK4RUS.Desktop.Shell.SmartFolders;
using IK4RUS.Desktop.Shell.Spaces;
using IK4RUS.Desktop.Shell.Spotlight;
using IK4RUS.Desktop.Shell.Switcher;
using IK4RUS.Desktop.Shell.Wallpaper;
using IK4RUS.Desktop.Shell.Windows;

namespace IK4RUS.Desktop.Tests;

internal static class V3Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private sealed class MockWindowLayoutBackend : IWindowLayoutBackend
    {
        public Dictionary<nint, LayoutWindowEntry> Windows { get; } = new();
        public HashSet<nint> FailNextHandles { get; } = [];
        public List<(LayoutWindowIdentity Id, LayoutArea Normal, TrackedWindowState State)> AppliedMoves { get; } = [];

        public void Put(LayoutWindowEntry entry) => Windows[entry.Id.Handle] = entry;

        public IReadOnlyList<LayoutWindowEntry> CaptureLiveWindows(IReadOnlyList<LayoutMonitorInfo> monitors) =>
            Windows.Values.ToList();

        public bool ApplyWindowPlacement(
            LayoutWindowIdentity identity,
            LayoutArea targetNormalBounds,
            TrackedWindowState targetState,
            out string? failureReason)
        {
            failureReason = null;
            if (!Windows.TryGetValue(identity.Handle, out var live))
            {
                failureReason = "WindowClosed";
                return false;
            }
            if (live.Id.Pid != identity.Pid)
            {
                failureReason = "ReusedHandle";
                return false;
            }
            if (live.WindowState == TrackedWindowState.Minimized)
            {
                failureReason = "Minimized";
                return false;
            }
            if (FailNextHandles.Remove(identity.Handle))
            {
                failureReason = "AccessDeniedUIPI";
                return false;
            }

            AppliedMoves.Add((identity, targetNormalBounds, targetState));
            Windows[identity.Handle] = live with
            {
                Bounds = targetNormalBounds,
                RestorableBounds = targetNormalBounds,
                WindowState = targetState
            };
            return true;
        }
    }

    private sealed class MockWorkspaceMemoryLauncher : IWorkspaceMemoryLauncher
    {
        public List<string> LaunchedApps { get; } = [];
        public List<string> OpenedFolders { get; } = [];

        public bool TryLaunchSafeApplication(string executablePath, out string? error)
        {
            error = null;
            LaunchedApps.Add(executablePath);
            return true;
        }

        public bool TryOpenSafeFolder(string folderPath, out string? error)
        {
            error = null;
            OpenedFolders.Add(folderPath);
            return true;
        }
    }

    private sealed class MockQuickWheelExecutor : IQuickWheelActionExecutor
    {
        public List<QuickWheelWedge> Executed { get; } = [];

        public bool Execute(QuickWheelWedge wedge, out string? error)
        {
            error = null;
            Executed.Add(wedge);
            return true;
        }
    }

    private sealed class MockSwitcherTrackerBackend : IWindowTrackerBackend
    {
        public List<TrackedWindowInfo> LiveWindows { get; } = [];
        public bool SupportsRealDwmThumbnails => false;
        public IReadOnlyList<TrackedWindowInfo> EnumerateWindows(IReadOnlyList<MonitorInfoModel> monitors, IReadOnlyDictionary<IntPtr, (DateTime Utc, long Seq)> mruLookup) => LiveWindows.ToList();
        public IntPtr GetForegroundWindowHandle() => LiveWindows.FirstOrDefault()?.Hwnd ?? IntPtr.Zero;
        public bool IsWindowAlive(IntPtr hwnd) => LiveWindows.Any(w => w.Hwnd == hwnd);
        public bool TryGetWindowRect(IntPtr hwnd, out int left, out int top, out int width, out int height)
        {
            var w = LiveWindows.FirstOrDefault(x => x.Hwnd == hwnd);
            if (w is null) { left = top = width = height = 0; return false; }
            left = w.Left; top = w.Top; width = w.Width; height = w.Height; return true;
        }
        public bool ActivateWindow(IntPtr hwnd) => IsWindowAlive(hwnd);
        public bool MinimizeWindow(IntPtr hwnd) => IsWindowAlive(hwnd);
        public bool ToggleMaximizeWindow(IntPtr hwnd) => IsWindowAlive(hwnd);
        public bool MoveWindowToMonitor(IntPtr hwnd, MonitorInfoModel targetMonitor) => IsWindowAlive(hwnd);
        public bool RequestCloseWindow(IntPtr hwnd) => IsWindowAlive(hwnd);
        public bool LaunchWithFiles(string executablePath, IReadOnlyList<string> filePaths) => false;
        public void StartEventHook(Action<IntPtr, uint> onWinEvent) { }
        public void StopEventHook() { }
        public void Dispose() { }
    }

    // ==================== V3.0.1a: Desktop Layout Memory — Single Window, Reused Handle, Monitor Fallback, Mixed DPI ====================

    public static void TestV301aDesktopLayoutMemorySingleWindowDpiAndFallback()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_layout1_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var monLeftPortrait = new LayoutMonitorInfo(@"\\.\DISPLAY1", 1, false, new LayoutArea(-1080, 0, 1080, 1880), 96, 96);
            var monPrimary = new LayoutMonitorInfo(@"\\.\DISPLAY2", 2, true, new LayoutArea(0, 0, 1920, 1040), 96, 96);
            var monRightHighDpi = new LayoutMonitorInfo(@"\\.\DISPLAY3", 3, false, new LayoutArea(1920, 0, 2560, 1400), 144, 144);
            var allMonitors = new[] { monLeftPortrait, monPrimary, monRightHighDpi };

            // 1. Strict opt-in OFF default blocks save/restore safely
            var svc = new DesktopLayoutMemoryService(tempDir, enabled: false);
            var id1 = new LayoutWindowIdentity(0x101, 420, "Chrome_WidgetWin_1", @"C:\Apps\Editor\editor.exe");
            var savedOnLeft = LayoutWindowEntry.Create(id1, "Notes.md", monLeftPortrait, new LayoutArea(-1020, 120, 960, 820));
            Assert(svc.SaveQuickSlot(1, [savedOnLeft]) == 0, "Disabled DesktopLayoutMemoryService must not save");

            // 2. Enable and save slot 1; empty capture must preserve existing slot
            svc.SetEnabled(true);
            Assert(svc.SaveQuickSlot(1, [savedOnLeft]) == 1, "SaveQuickSlot(1) expected 1");
            Assert(svc.SaveQuickSlot(1, []) == 0 && svc.GetQuickSlotCount(1) == 1, "Empty save must preserve slot 1");

            // 3. Unchanged window => 0 moves
            var unchanged = svc.PlanQuickSlot(1, [savedOnLeft], allMonitors);
            Assert(unchanged.Moves.Count == 0 && unchanged.SkippedUnchanged == 1, "Unchanged window should skip cleanly");

            // 4. Closed window => 0 moves, SkippedMissing == 1
            var closed = svc.PlanQuickSlot(1, [], allMonitors);
            Assert(closed.Moves.Count == 0 && closed.SkippedMissing == 1, "Closed window must report SkippedMissing");

            // 5. Reused handle (same HWND, different PID / different App) => strictly rejected!
            var reusedPid = LayoutWindowEntry.Create(id1 with { Pid = 999 }, "Other", monPrimary, new LayoutArea(100, 100, 800, 600));
            var reusedPlan = svc.PlanQuickSlot(1, [reusedPid], allMonitors);
            Assert(reusedPlan.Moves.Count == 0 && reusedPlan.SkippedReusedHandle == 1, "Reused handle with different PID MUST be rejected");

            // 6. Duplicate live handle in degenerate snapshot must NEVER throw ArgumentException (fixes ea1bb80 bug)
            var movedNow = LayoutWindowEntry.Create(id1, "Notes.md", monPrimary, new LayoutArea(200, 120, 800, 600));
            var dupPlan = svc.PlanQuickSlot(1, [movedNow, movedNow], allMonitors);
            Assert(dupPlan.Moves.Count == 1, "Duplicate live snapshot entry must deduplicate without crashing");
            Assert(dupPlan.Moves[0].Target.RestorableBounds == new LayoutArea(-1020, 120, 960, 820), "Exact negative-origin target bounds mismatch");

            // 7. Disconnected monitor fallback -> projects cleanly onto primary monitor work area
            var onlyPrimary = new[] { monPrimary };
            var fallbackPlan = svc.PlanQuickSlot(1, [movedNow], onlyPrimary);
            Assert(fallbackPlan.Moves.Count == 1, "Disconnected monitor must fallback instead of silently dropping");
            Assert(fallbackPlan.Moves[0].UsedMonitorFallback && fallbackPlan.FallbackMonitorCount == 1, "Fallback flag/count must be honest");
            var fb = fallbackPlan.Moves[0].Target.RestorableBounds;
            Assert(fb.X >= monPrimary.WorkArea.X && fb.Right <= monPrimary.WorkArea.Right &&
                   fb.Y >= monPrimary.WorkArea.Y && fb.Bottom <= monPrimary.WorkArea.Bottom,
                $"Fallback bounds {fb} escaped primary work area {monPrimary.WorkArea}");

            // 8. Mixed-DPI scaling: window saved on 144 DPI (150%) display restored onto 96 DPI (100%) smaller display
            var idHighDpi = new LayoutWindowIdentity(0x202, 550, "EditorClass", @"C:\Apps\Code\code.exe");
            var savedHighDpi = LayoutWindowEntry.Create(idHighDpi, "Main", monRightHighDpi, new LayoutArea(2040, 100, 1800, 1050));
            svc.SaveQuickSlot(2, [savedHighDpi]);
            var smallerPrimary = new LayoutMonitorInfo(@"\\.\DISPLAY2", 2, true, new LayoutArea(0, 0, 1280, 720), 96, 96);
            var liveAtOrigin = LayoutWindowEntry.Create(idHighDpi, "Main", smallerPrimary, new LayoutArea(20, 20, 600, 400));
            var dpiPlan = svc.PlanQuickSlot(2, [liveAtOrigin], [smallerPrimary]);
            Assert(dpiPlan.Moves.Count == 1, "Mixed-DPI fallback plan expected 1 move");
            var dpiTarget = dpiPlan.Moves[0].Target.RestorableBounds;
            Assert(dpiTarget.Width <= 1280 && dpiTarget.Height <= 720 && dpiTarget.X >= 0 && dpiTarget.Y >= 0 &&
                   dpiTarget.Right <= 1280 && dpiTarget.Bottom <= 720,
                $"Mixed-DPI clamped bounds invalid: {dpiTarget}");
            // 1800 * (96/144) = 1200 fits cleanly inside 1280!
            Assert(dpiTarget.Width == 1200, $"Expected DPI-scaled width 1200 (1800 * 96/144), got {dpiTarget.Width}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.1b: Maximized/Restorable, Multi-Same-App 1-to-1, Zero Unrelated Touched, Undo Safety ====================

    public static void TestV301bDesktopLayoutMemoryMaximizedMultiWindowAndUndoSafety()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_layout2_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var mon1 = new LayoutMonitorInfo(@"\\.\DISPLAY1", 1, true, new LayoutArea(0, 0, 1920, 1040), 96, 96);
            var mon2 = new LayoutMonitorInfo(@"\\.\DISPLAY2", 2, false, new LayoutArea(1920, 0, 1920, 1040), 96, 96);
            var monitors = new[] { mon1, mon2 };
            var backend = new MockWindowLayoutBackend();

            // 3 windows of SAME app (Code), 1 Maximized Browser with restorable bounds, and 2 UNRELATED windows
            var code1 = LayoutWindowEntry.Create(new LayoutWindowIdentity(0xA1, 1001, "Chrome_WidgetWin_1", @"C:\Apps\Code\Code.exe"),
                "IK4RUS-Desktop - VS Code", mon1, new LayoutArea(20, 20, 900, 980));
            var code2 = LayoutWindowEntry.Create(new LayoutWindowIdentity(0xA2, 1001, "Chrome_WidgetWin_1", @"C:\Apps\Code\Code.exe"),
                "Docs - VS Code", mon1, new LayoutArea(960, 20, 920, 980));
            var code3 = LayoutWindowEntry.Create(new LayoutWindowIdentity(0xA3, 1001, "Chrome_WidgetWin_1", @"C:\Apps\Code\Code.exe"),
                "Tests - VS Code", mon2, new LayoutArea(1960, 40, 1200, 900));
            var browserMax = LayoutWindowEntry.Create(new LayoutWindowIdentity(0xB1, 2002, "Chrome_WidgetWin_1", @"C:\Apps\Browser\msedge.exe"),
                "Docs Browser", mon2, mon2.WorkArea, restorableBounds: new LayoutArea(2020, 80, 1300, 820), windowState: TrackedWindowState.Maximized);

            var unrelatedCalc = LayoutWindowEntry.Create(new LayoutWindowIdentity(0xF1, 9001, "CalcFrame", @"C:\Windows\System32\calc.exe"),
                "Calculator", mon1, new LayoutArea(500, 300, 320, 480));
            var unrelatedPlayer = LayoutWindowEntry.Create(new LayoutWindowIdentity(0xF2, 9002, "PlayerFrame", @"C:\Apps\Player\player.exe"),
                "Music Player", mon2, new LayoutArea(2400, 200, 480, 360));

            foreach (var w in new[] { code1, code2, code3, browserMax }) backend.Put(w);

            var svc = new DesktopLayoutMemoryService(tempDir, backend, () => monitors, enabled: true);
            Assert(svc.CaptureQuickSlot(1) == 4, "CaptureQuickSlot(1) must capture all 4 (3 Normal + 1 Maximized)");
            var named = svc.SaveNamedLayout("Dev Triple", backend.CaptureLiveWindows(monitors));
            Assert(named is not null && named.Windows.Count == 4, "Named layout save failed");

            // Verify persisted JSON NEVER contains transient HWNDs/PIDs
            string rawJson = File.ReadAllText(Path.Combine(tempDir, "desktop_layout_memory.json"));
            Assert(!rawJson.Contains("1001", StringComparison.Ordinal) && !rawJson.Contains("2002", StringComparison.Ordinal),
                "Persisted layout JSON must NEVER store transient PIDs/HWNDs");

            // Scramble live windows: maximize code1, un-maximize browserMax onto mon1, move code2/code3, minimize none, add unrelated windows!
            backend.Put(code1 with { Bounds = mon1.WorkArea, RestorableBounds = new LayoutArea(400, 200, 700, 500), WindowState = TrackedWindowState.Maximized });
            backend.Put(code2 with { Bounds = new LayoutArea(100, 100, 600, 500), RestorableBounds = new LayoutArea(100, 100, 600, 500) });
            backend.Put(code3 with { Bounds = new LayoutArea(200, 200, 600, 500), RestorableBounds = new LayoutArea(200, 200, 600, 500), MonitorDevice = mon1.DeviceName, MonitorIndex = 1 });
            backend.Put(browserMax with { Bounds = new LayoutArea(150, 150, 900, 600), RestorableBounds = new LayoutArea(150, 150, 900, 600), MonitorDevice = mon1.DeviceName, MonitorIndex = 1, WindowState = TrackedWindowState.Normal });
            backend.Put(unrelatedCalc);
            backend.Put(unrelatedPlayer);

            // Simulate UIPI failure on code3 during restore to verify honest partial accounting
            backend.FailNextHandles.Add(0xA3);
            var restoreRes = svc.RestoreQuickSlot(1);
            Assert(restoreRes.PlannedCount == 4 && restoreRes.AppliedCount == 3 && restoreRes.FailedCount == 1,
                $"Expected 3/4 applied & 1 failed, got {restoreRes.AppliedCount}/{restoreRes.PlannedCount} failed={restoreRes.FailedCount}");
            Assert(svc.UndoDepth == 1, "Successful restore batch must push to undo stack");

            // Unrelated windows MUST NEVER be touched!
            Assert(!backend.AppliedMoves.Any(m => m.Id.Handle is 0xF1 or 0xF2), "Unrelated windows were touched!");
            // code1 must be un-maximized back to Normal (20,20,900,980); browserMax must be Maximized with restorable bounds on mon2!
            Assert(backend.Windows[0xA1].WindowState == TrackedWindowState.Normal && backend.Windows[0xA1].RestorableBounds == code1.RestorableBounds,
                "Maximized window was not cleanly restored back to Normal bounds");
            Assert(backend.Windows[0xB1].WindowState == TrackedWindowState.Maximized && backend.Windows[0xB1].RestorableBounds == browserMax.RestorableBounds,
                "Maximized target did not preserve Maximized state and RestorableBounds");

            // Undo partial failure retention: fail 0xA1 once during Undo -> 0xA1 stays in undo stack, 0xA2 & 0xB1 undo cleanly!
            backend.FailNextHandles.Add(0xA1);
            var undo1 = svc.UndoLastRestore();
            Assert(undo1.AppliedCount == 2 && undo1.FailedCount == 1 && svc.UndoDepth == 1,
                $"Partial undo failure must retain failed entry; got applied={undo1.AppliedCount} failed={undo1.FailedCount} depth={svc.UndoDepth}");
            Assert(backend.Windows[0xB1].WindowState == TrackedWindowState.Normal, "Undo must restore browserMax back to prior Normal state");

            // Retry Undo -> remaining 0xA1 succeeds and consumes undo batch cleanly (restoring prior Maximized state!)
            var undo2 = svc.UndoLastRestore();
            Assert(undo2.AppliedCount == 1 && undo2.FailedCount == 0 && svc.UndoDepth == 0, "Retry undo must consume remaining entry cleanly");
            Assert(backend.Windows[0xA1].WindowState == TrackedWindowState.Maximized, "Undo must restore prior Maximized state of code1");

            // Reload persisted service in fresh instance (simulating app restart with NEW HWNDs/PIDs for all 3 Code windows + Browser!)
            var restartedBackend = new MockWindowLayoutBackend();
            restartedBackend.Put(LayoutWindowEntry.Create(new LayoutWindowIdentity(0xC1, 5001, "Chrome_WidgetWin_1", @"C:\Apps\Code\Code.exe"),
                "IK4RUS-Desktop - VS Code", mon2, new LayoutArea(2100, 100, 700, 500)));
            restartedBackend.Put(LayoutWindowEntry.Create(new LayoutWindowIdentity(0xC2, 5001, "Chrome_WidgetWin_1", @"C:\Apps\Code\Code.exe"),
                "Docs - VS Code", mon2, new LayoutArea(2200, 150, 700, 500)));
            restartedBackend.Put(LayoutWindowEntry.Create(new LayoutWindowIdentity(0xC3, 5001, "Chrome_WidgetWin_1", @"C:\Apps\Code\Code.exe"),
                "Tests - VS Code", mon1, new LayoutArea(100, 100, 700, 500)));
            restartedBackend.Put(LayoutWindowEntry.Create(new LayoutWindowIdentity(0xD1, 5002, "Chrome_WidgetWin_1", @"C:\Apps\Browser\msedge.exe"),
                "Docs Browser", mon1, new LayoutArea(120, 120, 800, 600)));
            restartedBackend.Put(unrelatedCalc);

            var svcReloaded = new DesktopLayoutMemoryService(tempDir, restartedBackend, () => monitors, enabled: true);
            var namedRestore = svcReloaded.RestoreNamedLayout("Dev Triple");
            Assert(namedRestore.AppliedCount == 4 && namedRestore.FailedCount == 0,
                $"Reloaded named layout expected 4/4 matched 1-to-1, got {namedRestore.AppliedCount}/{namedRestore.PlannedCount}");
            Assert(!restartedBackend.AppliedMoves.Any(m => m.Id.Handle == 0xF1), "Unrelated window touched on named layout restore!");
            Assert(restartedBackend.Windows[0xC1].RestorableBounds == code1.RestorableBounds &&
                   restartedBackend.Windows[0xC2].RestorableBounds == code2.RestorableBounds &&
                   restartedBackend.Windows[0xC3].RestorableBounds == code3.RestorableBounds,
                "Multiple same-app windows did not match deterministically 1-to-1 by title");

            // Minimized window is safely skipped during restore
            restartedBackend.Put(restartedBackend.Windows[0xC1] with { WindowState = TrackedWindowState.Minimized });
            var minPlan = svcReloaded.PlanNamedLayout("Dev Triple", restartedBackend.CaptureLiveWindows(monitors), monitors);
            Assert(minPlan.SkippedMinimized == 1, "Minimized live window must be skipped honestly");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.1c: AppSwitcher Integration + Independent Opt-In Switch ====================

    public static void TestV301cAppSwitcherLayoutMemoryIntegration(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_switcher_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var mon1 = new LayoutMonitorInfo(@"\\.\DISPLAY1", 1, true, new LayoutArea(0, 0, 1920, 1040), 96, 96);
            var layoutBackend = new MockWindowLayoutBackend();
            layoutBackend.Put(LayoutWindowEntry.Create(new LayoutWindowIdentity(0x501, 700, "Notepad", @"C:\Windows\notepad.exe"),
                "Notes.txt", mon1, new LayoutArea(80, 80, 700, 500)));

            var layoutSvc = new DesktopLayoutMemoryService(tempDir, layoutBackend, () => [mon1], enabled: false);
            var monSvc = new MonitorService();
            var trackerBackend = new MockSwitcherTrackerBackend();
            using var tracker = new WindowTrackerService(monSvc, trackerBackend);
            var switcher = new AppSwitcherWindow(tracker, monSvc, dwmBackend: null, layoutMemory: layoutSvc);

            string? lastNote = null;
            switcher.StatusNotificationRequested += m => lastNote = m;

            // Disabled by default -> button collapsed & operations refuse safely
            Assert(switcher.LayoutButton.Visibility == Visibility.Collapsed, "LayoutButton must be collapsed when DesktopLayoutMemory is disabled");
            Assert(switcher.ExecuteLayoutSlotSave(1) == 0, "Disabled switcher layout save must return 0");

            // Enable -> button visible, save -> move -> restore -> undo works end-to-end
            layoutSvc.SetEnabled(true);
            switcher.UpdateLayoutButtonVisibility();
            Assert(switcher.LayoutButton.Visibility == Visibility.Visible, "LayoutButton must be visible when DesktopLayoutMemory is enabled");
            Assert(switcher.ExecuteLayoutSlotSave(1) == 1, "Switcher slot 1 save failed");

            layoutBackend.Put(layoutBackend.Windows[0x501] with { Bounds = new LayoutArea(400, 300, 600, 400), RestorableBounds = new LayoutArea(400, 300, 600, 400) });
            var res = switcher.ExecuteLayoutSlotRestore(1);
            Assert(res.AppliedCount == 1 && !string.IsNullOrWhiteSpace(lastNote), "Switcher slot 1 restore failed");
            var undoRes = switcher.ExecuteLayoutUndo();
            Assert(undoRes.AppliedCount == 1 && layoutBackend.Windows[0x501].RestorableBounds == new LayoutArea(400, 300, 600, 400),
                "Switcher layout undo failed");

            switcher.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.2: Desktop Spaces CRUD, Coordination, Undo & Fault Isolation ====================

    public static void TestV302DesktopSpacesCrudSwitchUndoAndFaultIsolation()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_spaces_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var svc = new DesktopSpacesService(tempDir, enabled: false);
            Assert(!svc.IsEnabled, "DesktopSpaces must default OFF");
            var disabledSwitch = svc.SwitchToSpace("work");
            Assert(!disabledSwitch.Success && !disabledSwitch.Enabled, "Disabled DesktopSpaces must refuse switch");

            svc.SetEnabled(true);
            var studio = svc.CreateSpace("Studio", themeId: "amethyst", widgetLayoutId: "layout-studio", windowLayoutId: "dl-studio", accentHex: "#C7A6FF");
            var dup = svc.DuplicateSpace(studio.Id, "Studio Alt");
            Assert(dup is not null && dup.Id != studio.Id, "DuplicateSpace failed");

            string? appliedTheme = null;
            string? appliedWidgetLayout = null;
            string? appliedWindowLayout = null;

            var swRes = svc.SwitchToSpace(
                studio.Id,
                restoreWindowLayout: true,
                applyTheme: t => appliedTheme = t,
                applyWidgetLayout: l => appliedWidgetLayout = l,
                applyWindowLayout: w => { appliedWindowLayout = w; return new LayoutApplyResult(w, true, 2, 2, 0, 0, 0, 0, 0, 1, []); });

            Assert(swRes.Success && swRes.ThemeApplied && swRes.WidgetLayoutApplied && swRes.WindowLayoutAppliedCount == 2,
                "SwitchToSpace did not coordinate all bindings");
            Assert(appliedTheme == "amethyst" && appliedWidgetLayout == "layout-studio" && appliedWindowLayout == "dl-studio",
                "Coordinated binding IDs mismatch");
            Assert(svc.PreviousSpaceId == "main", "PreviousSpaceId not recorded");

            // Fault isolation: throwing Theme callback must NOT prevent WidgetLayout or Space switch
            string? fallbackWidgetLayout = null;
            var faultRes = svc.SwitchToSpace(
                "work",
                applyTheme: _ => throw new InvalidOperationException("Simulated theme fault"),
                applyWidgetLayout: l => fallbackWidgetLayout = l);
            Assert(faultRes.Success && !faultRes.ThemeApplied && faultRes.WidgetLayoutApplied && faultRes.Warnings.Count == 1 && svc.FaultCount >= 1,
                "DesktopSpaces fault isolation failed");
            Assert(fallbackWidgetLayout == "space-work", "Widget layout should still apply on theme fault");

            // Switchback undo returns to studio
            var prevRes = svc.SwitchToPreviousSpace();
            Assert(prevRes.Success && prevRes.ActiveSpaceId == studio.Id, "SwitchToPreviousSpace failed");

            // Persistence round-trip & default space deletion guard
            Assert(!svc.DeleteSpace("main"), "Default main space must not be deletable");
            Assert(svc.DeleteSpace(dup!.Id), "Custom space deletion failed");

            var reloaded = new DesktopSpacesService(tempDir, enabled: true);
            Assert(reloaded.GetSpace(studio.Id) is not null && reloaded.ActiveSpaceId == studio.Id,
                "DesktopSpaces persistence round-trip failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.3: Workspace Memory Safety Allowlist, Explicit Confirm, Dry-Run & Startup Adapter ====================

    public static void TestV303WorkspaceMemorySafetyExplicitConfirmAndStartupAdapter()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_wsmem_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Validator blocks shells, scripts, UNC, traversal, metacharacters; allows normal local .exe & folder
            string[] unsafePaths =
            [
                @"C:\Windows\System32\cmd.exe",
                @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
                @"C:\Program Files\PowerShell\7\pwsh.exe",
                @"C:\Tools\script.bat",
                @"C:\Tools\run.ps1",
                @"C:\Tools\helper.vbs",
                @"\\fileserver\share\app.exe",
                @"C:\Apps\..\Windows\notepad.exe",
                @"C:\Apps\app.exe & calc.exe",
                @"relative\app.exe"
            ];
            foreach (string bad in unsafePaths)
            {
                var check = WorkspaceMemorySafetyValidator.Validate(new RememberedWindowEntry
                {
                    Kind = RememberedTargetKind.Application,
                    ExecutablePath = bad,
                    EnabledForRestore = true
                });
                Assert(!check.IsAllowed, $"WorkspaceMemorySafetyValidator MUST block unsafe target: {bad}");
            }

            var safeApp = WorkspaceMemorySafetyValidator.Validate(new RememberedWindowEntry
            {
                Kind = RememberedTargetKind.Application,
                ExecutablePath = @"C:\Apps\Editor\editor.exe",
                EnabledForRestore = true
            });
            Assert(safeApp.IsAllowed, "Legitimate local .exe should be allowed");

            // 2. Service opt-in OFF default & injectable startup adapter (ZERO host registry access!)
            var startupAdapter = new InMemoryWorkspaceStartupAdapter();
            var launcher = new MockWorkspaceMemoryLauncher();
            var svc = new WorkspaceMemoryService(tempDir, startupAdapter, launcher, enabled: false);
            Assert(!svc.IsEnabled && svc.RequireExplicitConfirmation, "WorkspaceMemory must default OFF + require explicit confirm");
            Assert(!svc.TryConfigureStartupPrompt(true, out _), "Disabled service must refuse startup prompt registration");

            svc.Configure(enabled: true, requireExplicitConfirmation: true, autoPromptOnStartup: false);
            Assert(svc.TryConfigureStartupPrompt(true, out _) && startupAdapter.IsRegistered && startupAdapter.SetCallCount == 1,
                "Injectable startup adapter registration failed");

            var mon = new LayoutMonitorInfo(@"\\.\DISPLAY1", 1, true, new LayoutArea(0, 0, 1920, 1040), 96, 96);
            var winEditor = LayoutWindowEntry.Create(new LayoutWindowIdentity(0x11, 100, "EditCls", @"C:\Apps\Editor\editor.exe"), "Main.cs", mon, new LayoutArea(50, 50, 800, 600));
            var winNotes = LayoutWindowEntry.Create(new LayoutWindowIdentity(0x12, 101, "NoteCls", @"C:\Apps\Notes\notes.exe"), "Todo", mon, new LayoutArea(900, 50, 600, 600));
            var winCmd = LayoutWindowEntry.Create(new LayoutWindowIdentity(0x13, 102, "ConsoleWindowClass", @"C:\Windows\System32\cmd.exe"), "Command Prompt", mon, new LayoutArea(100, 100, 700, 400));

            var snap = svc.CaptureSnapshot("Work Session", [winEditor, winNotes, winCmd]);
            Assert(snap is not null && snap.Entries.Count == 3, "CaptureSnapshot failed");
            Assert(!snap!.Entries.First(e => e.ExecutablePath.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase)).EnabledForRestore,
                "Shell target must be auto-disabled on capture");

            // Dry-run preview with winEditor already running, winNotes missing, winCmd blocked
            var preview = svc.PreviewRestore(snap.Id, [winEditor]);
            Assert(preview.ReusableCount == 1 && preview.LaunchableCount == 1 && preview.BlockedCount == 1,
                $"Preview counts mismatch: reuse={preview.ReusableCount} launch={preview.LaunchableCount} blocked={preview.BlockedCount}");

            // Refuses launch without explicit user confirmation!
            var denied = svc.ExecuteRestore(snap.Id, [winEditor], explicitUserConfirmed: false);
            Assert(!denied.Executed && denied.Reason == "ExplicitConfirmationRequired" && launcher.LaunchedApps.Count == 0,
                "WorkspaceMemory MUST NOT launch without explicit user confirmation");

            // Confirmed restore reuses winEditor, launches ONLY winNotes, blocks winCmd
            var ok = svc.ExecuteRestore(snap.Id, [winEditor], explicitUserConfirmed: true);
            Assert(ok.Executed && ok.ReusedCount == 1 && ok.LaunchedCount == 1 && ok.BlockedCount == 1,
                $"Confirmed restore mismatch: reuse={ok.ReusedCount} launch={ok.LaunchedCount} blocked={ok.BlockedCount}");
            Assert(launcher.LaunchedApps.Count == 1 && launcher.LaunchedApps[0].EndsWith("notes.exe", StringComparison.OrdinalIgnoreCase),
                "Launcher should have launched only notes.exe");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.4: Shared Mouse Gestures Engine ====================

    public static void TestV304SharedMouseGestureEngineDpiSuppressionAndConflicts()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_gestures_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Pure geometric 8-direction + diagonal + deadzone + DPI normalization
            var deadzone = MouseGestureRecognizer.Recognize([new(100, 100), new(110, 108)], dpiScale: 1.0, minSegmentDistanceDip: 32);
            Assert(deadzone.WasCancelledInDeadzone && deadzone.Pattern == string.Empty, "Short jitter must cancel in deadzone");

            var upRight = MouseGestureRecognizer.Recognize([new(100, 200), new(100, 120), new(180, 120)], dpiScale: 1.0, minSegmentDistanceDip: 32);
            Assert(!upRight.WasCancelledInDeadzone && upRight.Pattern == "U-R", $"Expected U-R, got '{upRight.Pattern}'");

            var diag = MouseGestureRecognizer.Recognize([new(100, 100), new(160, 160)], dpiScale: 1.0, minSegmentDistanceDip: 32, cardinalOnly: false);
            Assert(diag.Pattern == "DR", $"Expected diagonal DR, got '{diag.Pattern}'");

            // At 150% DPI (1.5x), a 40px move is only 26.7 DIP (< 32 DIP threshold) -> cancelled; 60px (40 DIP) -> recognized!
            var dpiTooShort = MouseGestureRecognizer.Recognize([new(0, 0), new(40, 0)], dpiScale: 1.5, minSegmentDistanceDip: 32);
            Assert(dpiTooShort.WasCancelledInDeadzone, "40px at 150% DPI must stay in 32 DIP deadzone");
            var dpiEnough = MouseGestureRecognizer.Recognize([new(0, 0), new(60, 0)], dpiScale: 1.5, minSegmentDistanceDip: 32);
            Assert(dpiEnough.Pattern == "R", "60px at 150% DPI must recognize 'R'");

            // 2. Service opt-in OFF default, suppression guards, conflicts, app-specific precedence
            var svc = new MouseGestureService(tempDir, enabled: false);
            Assert(svc.ShouldSuppress(false, false, "notepad"), "Disabled MouseGestureService must suppress");

            svc.Configure(enabled: true, suppressInFullscreen: true, suppressInGaming: true, excludedProcesses: ["gameclient"]);
            Assert(svc.ShouldSuppress(isFullscreen: true, isGamingActive: false, "notepad"), "Fullscreen must suppress gestures");
            Assert(svc.ShouldSuppress(isFullscreen: false, isGamingActive: true, "notepad"), "Gaming mode must suppress gestures");
            Assert(svc.ShouldSuppress(isFullscreen: false, isGamingActive: false, "gameclient"), "Excluded app must suppress gestures");
            Assert(!svc.ShouldSuppress(isFullscreen: false, isGamingActive: false, "Code"), "Normal app must allow gestures");

            // Conflict check: global "U" already seeded
            var dupGlobal = svc.AddOrUpdateBinding(new MouseGestureBinding { Name = "Dup", Pattern = "U", ActionKind = "Ik4rusAction", ActionTarget = "settings" });
            Assert(!dupGlobal.Saved && !string.IsNullOrEmpty(dupGlobal.ConflictBindingId), "Duplicate global gesture must be rejected");

            // Safety rejection: unsafe shell/unknown target must be rejected
            var unsafeGesture = svc.AddOrUpdateBinding(new MouseGestureBinding { Name = "BadShell", Pattern = "L-D", ActionKind = "LaunchApp", ActionTarget = @"C:\Windows\System32\cmd.exe" });
            Assert(!unsafeGesture.Saved && unsafeGesture.ConflictBindingId == "SafetyRejected", "Unsafe shell gesture target must be rejected");

            // App-specific "U" for "Code" allowed and takes precedence over global "U"
            var appSpecific = svc.AddOrUpdateBinding(new MouseGestureBinding { Name = "Code Up", Pattern = "U", AppProcessFilter = "Code", ActionKind = "Ik4rusAction", ActionTarget = "control-center" });
            Assert(appSpecific.Saved, "App-specific binding with same pattern should succeed");

            var (_, matchedCode) = svc.EvaluateStroke([new(100, 200), new(100, 100)], dpiScale: 1.0, foregroundProcessName: "Code");
            Assert(matchedCode?.ActionTarget == "control-center", "App-specific binding must take precedence");

            var (_, matchedGlobal) = svc.EvaluateStroke([new(100, 200), new(100, 100)], dpiScale: 1.0, foregroundProcessName: "notepad");
            Assert(matchedGlobal?.ActionTarget == "command-space", "Global fallback binding mismatch");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.5a: Quick Wheel Polar Math (4/6/8/12), Center Cancel, Submenus, Profiles & Multi-Mon DPI ====================

    public static void TestV305aQuickWheelPolarSubmenusProfilesAndMultiMonitorDpi()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_wheel1_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Polar hit-testing across EVERY wedge of all 4 supported wedge counts (4, 6, 8, 12)
            foreach (int count in QuickWheelGeometry.SupportedWedgeCounts)
            {
                var centerHit = QuickWheelGeometry.ResolveHit(500, 500, 510, 508, count, innerCancelRadiusPx: 38);
                Assert(centerHit.IsCenterCancel && centerHit.WedgeIndex == -1, $"Center deadzone failed for {count} wedges");

                double sectorDeg = 360.0 / count;
                for (int i = 0; i < count; i++)
                {
                    double deg = i * sectorDeg; // Clockwise from North (0 = Up, 90 = Right)
                    double rad = (deg - 90.0) * (Math.PI / 180.0);
                    double px = 500.0 + 100.0 * Math.Cos(rad);
                    double py = 500.0 + 100.0 * Math.Sin(rad);
                    var hit = QuickWheelGeometry.ResolveHit(500, 500, px, py, count, 38);
                    Assert(!hit.IsCenterCancel && hit.WedgeIndex == i,
                        $"Expected wedge {i} at {deg}° for {count}-wedge wheel, got {hit.WedgeIndex}");
                }
            }

            // 2. Multi-monitor + negative-origin portrait + mixed-DPI clamping
            var monPortraitNeg = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "Portrait Left", false, -1080, 0, 1080, 1920, -1080, 0, 1080, 1880, 96, 96);
            var mon4kHighDpi = new MonitorInfoModel(IntPtr.Zero, 2, @"\\.\DISPLAY2", "4K Primary", true, 0, 0, 3840, 2160, 0, 0, 3840, 2100, 144, 144);

            var clampedNegCorner = QuickWheelGeometry.ClampWheelCenterToMonitor(-1075, 5, monPortraitNeg, outerRadiusDip: 142);
            Assert(clampedNegCorner.WasClamped && clampedNegCorner.CenterPxX >= -1080 + 154 && clampedNegCorner.CenterPxY >= 154,
                $"Negative-origin portrait clamping failed: {clampedNegCorner}");

            var clamped4kBottomRight = QuickWheelGeometry.ClampWheelCenterToMonitor(3835, 2095, mon4kHighDpi, outerRadiusDip: 142);
            double expectedRadPx = (142 + 12) * 1.5; // 231 px at 150% DPI
            Assert(clamped4kBottomRight.WasClamped &&
                   clamped4kBottomRight.CenterPxX <= 3840 - expectedRadPx + 0.5 &&
                   clamped4kBottomRight.CenterPxY <= 2100 - expectedRadPx + 0.5,
                $"4K 150% DPI clamping failed: {clamped4kBottomRight}");

            // 3. Opt-in OFF default, app-specific profiles, center cancel, submenu push/pop, release-to-invoke
            var svc = new QuickWheelService(tempDir, enabled: false);
            var exec = new MockQuickWheelExecutor();
            Assert(!svc.OpenSessionAt(500, 500, mon4kHighDpi, "notepad"), "Disabled QuickWheel must not open");

            svc.SetEnabled(true);
            Assert(svc.ResolveProfileForApp("Code").Id == "app-vscode", "VS Code app-specific profile must match");
            Assert(svc.ResolveProfileForApp("unknownapp").Id == "global-default", "Unknown app must fallback to global profile");

            // Center cancel closes cleanly without invoking anything
            Assert(svc.OpenSessionAt(1000, 1000, mon4kHighDpi, "notepad"), "OpenSessionAt failed");
            svc.UpdatePointer(1005, 1005);
            var cancelRes = svc.ReleaseAndInvoke(exec, explicitUserGesture: true);
            Assert(cancelRes.Outcome == QuickWheelInvokeOutcome.CancelledInCenter && !svc.IsSessionOpen && exec.Executed.Count == 0,
                "Center release must cancel with 0 actions executed");

            // Nested submenu: wedge 2 (East) on global 8-wedge profile is Media submenu
            Assert(svc.OpenSessionAt(1000, 1000, mon4kHighDpi, "notepad"), "Reopen session failed");
            var c = svc.SessionCenter;
            svc.UpdatePointer(c.CenterPxX + 120, c.CenterPxY); // East -> wedge 2 (Media Submenu)
            var subRes = svc.ReleaseAndInvoke(exec, explicitUserGesture: true);
            Assert(subRes.Outcome == QuickWheelInvokeOutcome.OpenedSubmenu && svc.IsSessionOpen && svc.SubmenuDepth == 1,
                $"Expected submenu open, got {subRes.Outcome} depth={svc.SubmenuDepth}");

            // Invoke North wedge (index 0 = Play/Pause) inside submenu
            svc.UpdatePointer(c.CenterPxX, c.CenterPxY - 120);
            var mediaInvoke = svc.ReleaseAndInvoke(exec, explicitUserGesture: true);
            Assert(mediaInvoke.Outcome == QuickWheelInvokeOutcome.Invoked &&
                   mediaInvoke.Wedge?.ActionKind == QuickWheelActionKind.MediaControl &&
                   mediaInvoke.Wedge.ActionTarget == "play-pause" &&
                   exec.Executed.Count == 1 && !svc.IsSessionOpen,
                $"Submenu action invoke failed: {mediaInvoke.Outcome}");

            // NavigateBack pops submenu cleanly
            Assert(svc.OpenSessionAt(1000, 1000, mon4kHighDpi, "notepad"), "Open for back test failed");
            svc.UpdatePointer(c.CenterPxX + 120, c.CenterPxY);
            svc.ReleaseAndInvoke(exec, explicitUserGesture: true);
            Assert(svc.NavigateBack() && svc.SubmenuDepth == 0 && svc.IsSessionOpen, "NavigateBack must return to root");
            svc.CancelSession();
            Assert(!svc.IsSessionOpen, "CancelSession must close");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.5b: Quick Wheel Safety Boundaries, Visual Renderer, Studio Editor, Settings & Command Space ====================

    public static void TestV305bQuickWheelSafetyVisualEditorSettingsAndRoutes(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_wheel2_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Action safety boundaries (genuine safe actions only; no keylogging / shell / forbidden OS chords)
            Assert(QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge { ActionKind = QuickWheelActionKind.OpenUrl, ActionTarget = "https://example.com" }).IsAllowed, "HTTPS URL should be allowed");
            Assert(!QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge { ActionKind = QuickWheelActionKind.OpenUrl, ActionTarget = "javascript:alert(1)" }).IsAllowed, "javascript: URL must be blocked");
            Assert(!QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge { ActionKind = QuickWheelActionKind.OpenUrl, ActionTarget = "file:///C:/Windows/win.ini" }).IsAllowed, "file:// URL must be blocked");
            Assert(!QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge { ActionKind = QuickWheelActionKind.LaunchApp, ActionTarget = @"C:\Windows\System32\powershell.exe" }).IsAllowed, "Shell exe must be blocked");
            Assert(QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge { ActionKind = QuickWheelActionKind.SafeHotkey, ActionTarget = "Ctrl+Shift+P" }).IsAllowed, "Bounded Ctrl+Shift+P should be allowed");
            Assert(!QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge { ActionKind = QuickWheelActionKind.SafeHotkey, ActionTarget = "Ctrl+Alt+Del" }).IsAllowed, "Ctrl+Alt+Del must be forbidden");
            Assert(!QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge { ActionKind = QuickWheelActionKind.SafeHotkey, ActionTarget = "Win+L" }).IsAllowed, "Win+L must be forbidden");
            Assert(!QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge { ActionKind = QuickWheelActionKind.SafeHotkey, ActionTarget = "Alt+Tab" }).IsAllowed, "Alt+Tab must be forbidden");
            Assert(!QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge { ActionKind = QuickWheelActionKind.SafeHotkey, ActionTarget = "Alt+F4" }).IsAllowed, "Alt+F4 must be forbidden");
            Assert(!QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge { ActionKind = QuickWheelActionKind.SafeHotkey, ActionTarget = "type:secretpassword" }).IsAllowed, "Arbitrary typing/keylogging string must be blocked");

            // 2. Settings defaults (all new V3 modules strictly OFF by default, backward-compatible SchemaVersion 7) + ServiceHub lazy registration
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(settingsPath);
            store.Load();
            Assert(store.Current.SchemaVersion >= 7, $"Expected SchemaVersion >= 7, got {store.Current.SchemaVersion}");
            Assert(!store.Current.EnableDesktopLayoutMemory && !store.Current.EnableDesktopSpaces &&
                   !store.Current.EnableWorkspaceMemory && !store.Current.EnableMouseGestures && !store.Current.EnableQuickWheel,
                "All new V3.0 modules MUST default OFF (strict opt-in)");

            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);

            // 3. Visual renderer (4, 6, 8, 12 wedges across Pistachio Dark + Porcelain Light + TR/EN)
            var wheelCanvas = new QuickWheelCanvasControl();
            var profile = QuickWheelService.CreateDefaultGlobalProfile();
            foreach (string themeId in new[] { "pistachio", "porcelain" })
            {
                ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                foreach (int count in QuickWheelGeometry.SupportedWedgeCounts)
                {
                    wheelCanvas.RenderWheel(profile.Wedges, count, outerRadiusDip: 136, innerRadiusDip: 36, hoveredIndex: 0);
                    wheelCanvas.Measure(new Size(400, 400));
                    wheelCanvas.Arrange(new Rect(0, 0, 400, 400));
                    Assert(wheelCanvas.RenderedWedgeCount == count, $"Canvas wedge count mismatch for {count}");
                }
            }
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);

            // Synthetic overlay window preview (never shown foreground)
            var overlay = new QuickWheelOverlayWindow(hub.QuickWheel);
            overlay.PrepareSyntheticPreview(profile, hub.QuickWheel.GetConfig(), hoveredIndex: 1);
            Assert(overlay.WheelControl.RenderedWedgeCount == 8, "Overlay synthetic preview failed");
            overlay.Close();

            // 4. SettingsWindow V3 Studio Views (QuickWheelStudioView + V3WorkspaceSuiteView) & Search Index
            using var hk = new GlobalHotkeyService();
            var settingsWin = new SettingsWindow(store, monSvc, hk, serviceHub: hub);
            Assert(settingsWin.SectionCount == 16, $"SettingsWindow must preserve 16 sections, got {settingsWin.SectionCount}");
            Assert(settingsWin.FilterSectionsByQuery("quick wheel").Contains("shortcuts"), "Settings search must find Quick Wheel");
            Assert(settingsWin.FilterSectionsByQuery("spaces").Contains("workspaces"), "Settings search must find Desktop Spaces");
            Assert(settingsWin.FilterSectionsByQuery("layout").Contains("workspaces"), "Settings search must find Desktop Layout Memory");
            Assert(settingsWin.QuickWheelStudio is not null && settingsWin.V3WorkspaceSuite is not null, "V3 Studio controls not mounted in SettingsWindow");

            // Edit wedge safely via QuickWheelStudioView: reject unsafe URL, accept safe HTTPS URL
            settingsWin.QuickWheelStudio!.SelectWedgeForEdit(0);
            Assert(!settingsWin.QuickWheelStudio.ApplyWedgeEdits("Bad", QuickWheelActionKind.OpenUrl, "javascript:void(0)"),
                "Studio view must reject unsafe URL");
            Assert(settingsWin.QuickWheelStudio.ApplyWedgeEdits("Docs", QuickWheelActionKind.OpenUrl, "https://example.org"),
                "Studio view must accept safe HTTPS URL");

            // Switch TR <-> EN cleanly
            LocalizationService.Instance.Language = "en";
            settingsWin.V3WorkspaceSuite!.Refresh();
            settingsWin.QuickWheelStudio.RefreshFromServices();
            LocalizationService.Instance.Language = "tr";
            settingsWin.Close();

            // 5. Command Space V3 routes (> layout, > space, > wheel)
            var indexer = new AppIndexer();
            var search = new SearchEngine(indexer, store);
            var layoutRes = search.Search("> layout");
            var spaceRes = search.Search("> space");
            var wheelRes = search.Search("> wheel");
            Assert(layoutRes.Items.Any(r => r.Target == "ik4rus://layout/undo"), "Command Space > layout route missing");
            Assert(spaceRes.Items.Any(r => r.Target == "ik4rus://space/previous"), "Command Space > space route missing");
            Assert(wheelRes.Items.Any(r => r.Target == "ik4rus://settings/shortcuts"), "Command Space > wheel route missing");
        }
        finally
        {
            LocalizationService.Instance.Language = "tr";
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0-DEV.2 Synthetic Harness Helpers (ZERO OS Hooks / ZERO Real Launches) ====================

    private sealed class SyntheticPointerInputSource : IPointerInputSource
    {
        public bool IsHookInstalled { get; private set; }
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }
        public event Func<PointerInputEvent, bool>? PointerEventReceived;

        public bool Start()
        {
            if (IsHookInstalled) return true;
            IsHookInstalled = true;
            StartCount++;
            return true;
        }

        public void Stop()
        {
            if (!IsHookInstalled) return;
            IsHookInstalled = false;
            StopCount++;
        }

        public bool Emit(PointerInputEvent ev)
        {
            if (!IsHookInstalled || PointerEventReceived is null) return false;
            return PointerEventReceived.Invoke(ev);
        }

        public void Dispose() => Stop();
    }

    private sealed class SyntheticPointerEnvironment : IPointerEnvironmentProvider
    {
        public List<MonitorInfoModel> Monitors { get; } = [];
        public PointerForegroundContext Foreground { get; set; } = new("notepad", false, false, false);

        public IReadOnlyList<MonitorInfoModel> GetMonitors() => Monitors;

        public MonitorInfoModel? GetMonitorAt(int screenX, int screenY)
        {
            foreach (var m in Monitors)
            {
                if (screenX >= m.PixelLeft && screenX < m.PixelLeft + m.PixelWidth &&
                    screenY >= m.PixelTop && screenY < m.PixelTop + m.PixelHeight)
                    return m;
            }
            return Monitors.FirstOrDefault();
        }

        public PointerForegroundContext GetForegroundContext(MonitorInfoModel? monitor) => Foreground;
    }

    private sealed class RecordingPointerAdapters :
        IIk4rusCommandAdapter, IMediaActionAdapter, IAppLaunchAdapter, IUrlOpenAdapter, ISafeHotkeySender
    {
        public List<string> Ik4rusActions { get; } = [];
        public List<string> SwitchedSpaces { get; } = [];
        public List<string> RestoredLayouts { get; } = [];
        public List<string> MediaCommands { get; } = [];
        public List<string> LaunchedApps { get; } = [];
        public List<string> OpenedFolders { get; } = [];
        public List<string> OpenedUrls { get; } = [];
        public List<string> SentHotkeys { get; } = [];

        public int TotalCalls =>
            Ik4rusActions.Count + SwitchedSpaces.Count + RestoredLayouts.Count + MediaCommands.Count +
            LaunchedApps.Count + OpenedFolders.Count + OpenedUrls.Count + SentHotkeys.Count;

        public bool ExecuteIk4rusAction(string actionId, out string? error) { error = null; Ik4rusActions.Add(actionId); return true; }
        public bool SwitchDesktopSpace(string spaceId, out string? error) { error = null; SwitchedSpaces.Add(spaceId); return true; }
        public bool RestoreLayoutSlot(string slotTarget, out string? error) { error = null; RestoredLayouts.Add(slotTarget); return true; }
        public bool ExecuteMediaCommand(string mediaCommand, out string? error) { error = null; MediaCommands.Add(mediaCommand); return true; }
        public bool LaunchApplication(string executablePath, out string? error) { error = null; LaunchedApps.Add(executablePath); return true; }
        public bool OpenFolder(string folderPath, out string? error) { error = null; OpenedFolders.Add(folderPath); return true; }
        public bool OpenUrl(Uri safeHttpOrHttpsUri, out string? error) { error = null; OpenedUrls.Add(safeHttpOrHttpsUri.AbsoluteUri); return true; }
        public bool SendValidatedChord(string validatedChord, out string? error) { error = null; SentHotkeys.Add(validatedChord); return true; }
    }

    // ==================== V3.0.6a: SharedPointerCoordinator Lifecycle, Zero Idle Hook, Suppression & Non-Interference ====================

    public static void TestV306aSharedPointerCoordinatorHookLifecycleAndSuppression()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_coord1_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var mon = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "Primary", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
            var input = new SyntheticPointerInputSource();
            var env = new SyntheticPointerEnvironment { Monitors = { mon } };
            var adapters = new RecordingPointerAdapters();
            var executor = new ValidatedPointerActionExecutor(adapters, adapters, adapters, adapters, adapters);

            var wheel = new QuickWheelService(tempDir, enabled: false);
            var gestures = new MouseGestureService(tempDir, enabled: false);
            var corners = new SmartCornersService(tempDir, enabled: false);
            var spotlight = new SpotlightCursorService(tempDir, enabled: false);

            using var coord = new SharedPointerCoordinator(input, env, wheel, gestures, corners, spotlight, executor);

            // 1. All 4 OFF by default -> ZERO hook, ZERO timer!
            Assert(!coord.IsHookActive && input.StartCount == 0 && coord.ActiveConsumerCount == 0 && !coord.NeedsActiveTimer,
                "Disabled pointer suite must install ZERO hooks and ZERO timers");

            // 2. Enable Quick Wheel -> single hook installed
            wheel.SetEnabled(true);
            Assert(coord.IsHookActive && input.StartCount == 1 && coord.ActiveConsumerCount == 1,
                "Enabling Quick Wheel must start single shared hook");

            // 3. Enable Mouse Gestures, Smart Corners & Spotlight Cursor -> STILL single hook (no duplicates!)
            gestures.Configure(true);
            corners.SetEnabled(true);
            spotlight.SetEnabled(true);
            Assert(coord.IsHookActive && input.StartCount == 1 && coord.ActiveConsumerCount == 4,
                $"All 4 consumers must share 1 hook; got StartCount={input.StartCount} consumers={coord.ActiveConsumerCount}");

            // 4. Unrelated normal inputs MUST NEVER be consumed (left click, move, wheel, quick right-click)
            Assert(!input.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 500, 500, 1000)), "Normal move must not be consumed");
            Assert(!input.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Left, 500, 500, 1010)), "Left down must not be consumed");
            Assert(!input.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Left, 500, 500, 1050)), "Left up must not be consumed");
            Assert(!input.Emit(new PointerInputEvent(PointerEventKind.Wheel, PointerButton.None, 500, 500, 1060)), "Wheel must not be consumed");
            Assert(!input.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, 500, 500, 1100)), "Short right down must not be consumed");
            Assert(!input.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, 502, 501, 1140)), "Short right click must pass through untouched");

            // 5. Fullscreen, Gaming Mode & Excluded process MUST suppress all 4 consumers
            wheel.UpdateConfig(c => c.ExcludedProcesses = ["excludedgame"]);
            gestures.Configure(true, excludedProcesses: ["excludedgame"]);
            corners.UpdateConfig(c => c.ExcludedProcesses = ["excludedgame"]);
            spotlight.UpdateConfig(c => c.ExcludedProcesses = ["excludedgame"]);

            foreach (var blockedCtx in new[]
            {
                new PointerForegroundContext("notepad", IsFullscreen: true, IsGamingActive: false, IsOwnProcessWindow: false),
                new PointerForegroundContext("notepad", IsFullscreen: false, IsGamingActive: true, IsOwnProcessWindow: false),
                new PointerForegroundContext("excludedgame", IsFullscreen: false, IsGamingActive: false, IsOwnProcessWindow: false)
            })
            {
                env.Foreground = blockedCtx;
                input.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Middle, 800, 500, 2000));
                coord.Tick(2300);
                Assert(!wheel.IsSessionOpen, $"Quick Wheel should be suppressed for {blockedCtx}");
                input.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Middle, 800, 500, 2320));

                input.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 2, 2, 2400));
                coord.Tick(2800);
                Assert(adapters.TotalCalls == 0, $"Smart Corners should be suppressed for {blockedCtx}");
            }

            // 6. Disable all 4 -> immediate unhook and cleanup!
            wheel.SetEnabled(false);
            gestures.Configure(false);
            corners.SetEnabled(false);
            spotlight.SetEnabled(false);
            Assert(!coord.IsHookActive && input.StopCount == 1 && coord.ActiveConsumerCount == 0 && !coord.NeedsActiveTimer,
                "Disabling all consumers must immediately unhook and stop timers");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.6b: Quick Wheel & Mouse Gestures End-to-End Synthetic Trajectories & Adapters ====================

    public static void TestV306bQuickWheelAndMouseGesturesEndToEndTrajectoriesAndAdapters()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_coord2_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var mon = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "4K Primary", true, 0, 0, 3840, 2160, 0, 0, 3840, 2100, 144, 144);
            var input = new SyntheticPointerInputSource();
            var env = new SyntheticPointerEnvironment { Monitors = { mon }, Foreground = new("notepad", false, false, false) };
            var adapters = new RecordingPointerAdapters();
            var executor = new ValidatedPointerActionExecutor(adapters, adapters, adapters, adapters, adapters);

            var wheel = new QuickWheelService(tempDir, enabled: true);
            var gestures = new MouseGestureService(tempDir, enabled: true);
            var corners = new SmartCornersService(tempDir, enabled: false);
            var spotlight = new SpotlightCursorService(tempDir, enabled: false);

            int openedCount = 0;
            QuickWheelInvokeResult? lastWheelInvoke = null;
            MouseGestureExecutionEvent? lastGestureExec = null;

            using var coord = new SharedPointerCoordinator(input, env, wheel, gestures, corners, spotlight, executor);
            coord.QuickWheelSessionOpened += _ => openedCount++;
            coord.QuickWheelActionInvoked += r => lastWheelInvoke = r;
            coord.MouseGestureExecuted += g => lastGestureExec = g;

            // 1. Quick Wheel MiddleButtonHold -> East submenu (Media) -> release opens submenu -> move North (play-pause) -> click executes!
            input.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Middle, 1200, 900, 1000));
            coord.Tick(1100); // < 180ms hold threshold
            Assert(!wheel.IsSessionOpen, "Quick Wheel must not open before HoldThresholdMs");
            coord.Tick(1200); // >= 180ms
            Assert(wheel.IsSessionOpen && openedCount == 1, "Quick Wheel must open once hold threshold elapses");

            var c = wheel.SessionCenter;
            input.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, (int)c.CenterPxX + 150, (int)c.CenterPxY, 1230));
            bool consumedSub = input.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Middle, (int)c.CenterPxX + 150, (int)c.CenterPxY, 1260));
            Assert(consumedSub && lastWheelInvoke?.Outcome == QuickWheelInvokeOutcome.OpenedSubmenu && wheel.IsSessionOpen && wheel.SubmenuDepth == 1,
                "Releasing on submenu wedge must open nested submenu and consume trigger release");

            input.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, (int)c.CenterPxX, (int)c.CenterPxY - 150, 1300));
            input.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Left, (int)c.CenterPxX, (int)c.CenterPxY - 150, 1320));
            input.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Left, (int)c.CenterPxX, (int)c.CenterPxY - 150, 1340));
            Assert(!wheel.IsSessionOpen && lastWheelInvoke?.Outcome == QuickWheelInvokeOutcome.Invoked &&
                   adapters.MediaCommands.Contains("play-pause"),
                "Selecting Play/Pause inside submenu must route to IMediaActionAdapter and close wheel");

            // 2. App-specific profile (Code -> Ctrl+Shift+P SafeHotkey) + VK parser verification (ZERO OS SendInput!)
            env.Foreground = new("Code", false, false, false);
            input.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Middle, 1400, 900, 2000));
            coord.Tick(2220);
            Assert(wheel.IsSessionOpen && wheel.ActiveProfileName == "VS Code", "App-specific VS Code profile must activate");
            var c2 = wheel.SessionCenter;
            input.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, (int)c2.CenterPxX, (int)c2.CenterPxY - 140, 2260));
            input.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Middle, (int)c2.CenterPxX, (int)c2.CenterPxY - 140, 2290));
            Assert(adapters.SentHotkeys.Contains("Ctrl+Shift+P"), "SafeHotkey wedge must route to ISafeHotkeySender");
            Assert(Win32SafeHotkeySender.TryParseChordVirtualKeys("Ctrl+Shift+P", out var mods, out ushort vk) &&
                   mods.SequenceEqual([(ushort)0x11, (ushort)0x10]) && vk == 'P',
                "Win32SafeHotkeySender VK parser mismatch for Ctrl+Shift+P");
            Assert(!Win32SafeHotkeySender.TryParseChordVirtualKeys("Ctrl+Alt+Del", out _, out _),
                "Win32SafeHotkeySender must reject forbidden Ctrl+Alt+Del");

            // 3. Center cancel via Alt+RightClick chord trigger
            wheel.UpdateConfig(cfg => cfg.ActivationTrigger = GestureActivationTrigger.AltRightClick);
            bool chordDown = input.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, 1500, 900, 3000, PointerModifierFlags.Alt));
            Assert(chordDown && wheel.IsSessionOpen, "Alt+RightClick chord must open Quick Wheel immediately");
            input.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, 1505, 902, 3050));
            Assert(!wheel.IsSessionOpen && lastWheelInvoke?.Outcome == QuickWheelInvokeOutcome.CancelledInCenter,
                "Center release must cancel cleanly");

            // 4. Mouse Gesture stroke trajectory (RightButtonHold -> Up "U" -> command-space)
            env.Foreground = new("notepad", false, false, false);
            input.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, 1000, 900, 4000));
            input.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 1000, 820, 4030));
            input.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 1000, 740, 4060));
            bool gestureConsumed = input.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, 1000, 720, 4090));
            Assert(gestureConsumed && lastGestureExec is { Executed: true, Recognition.Pattern: "U" } &&
                   adapters.Ik4rusActions.Contains("command-space"),
                "Mouse gesture 'U' must execute command-space and consume trigger release");

            // 5. Mouse Gesture "U-R" -> OpenQuickWheel cross-feature handoff + Right-click submenu back consumes both Down and Up!
            input.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, 1000, 900, 5000));
            input.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 1000, 780, 5040));
            input.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 1140, 780, 5080));
            input.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, 1180, 780, 5110));
            Assert(wheel.IsSessionOpen && lastGestureExec is { Executed: true, Recognition.Pattern: "U-R" },
                "Gesture 'U-R' must open Quick Wheel seamlessly");

            // Open submenu then right-click back: BOTH ButtonDown and ButtonUp must be consumed so no stray context menu pops!
            var cSub = wheel.SessionCenter;
            input.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, (int)cSub.CenterPxX + 150, (int)cSub.CenterPxY, 5140));
            input.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Left, (int)cSub.CenterPxX + 150, (int)cSub.CenterPxY, 5150));
            input.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Left, (int)cSub.CenterPxX + 150, (int)cSub.CenterPxY, 5170));
            Assert(wheel.SubmenuDepth == 1, "Expected submenu depth 1 before back-click test");
            bool backDownConsumed = input.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, (int)cSub.CenterPxX, (int)cSub.CenterPxY, 5200));
            bool backUpConsumed = input.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, (int)cSub.CenterPxX, (int)cSub.CenterPxY, 5230));
            Assert(backDownConsumed && backUpConsumed && wheel.IsSessionOpen && wheel.SubmenuDepth == 0,
                "Right-click back in submenu must pop to root and consume BOTH ButtonDown and ButtonUp");
            wheel.CancelSession();

            // 6. ValidatedPointerActionExecutor covers all safe action kinds & blocks unsafe targets
            Assert(executor.ExecuteAction(QuickWheelActionKind.OpenUrl, "https://example.org", out _) && adapters.OpenedUrls.Count == 1, "HTTPS URL failed");
            Assert(executor.ExecuteAction(QuickWheelActionKind.LaunchApp, @"C:\Apps\Safe\tool.exe", out _) && adapters.LaunchedApps.Count == 1, "Safe app failed");
            Assert(executor.ExecuteAction(QuickWheelActionKind.OpenFolder, @"C:\Projects\Docs", out _) && adapters.OpenedFolders.Count == 1, "Safe folder failed");
            Assert(executor.ExecuteAction(QuickWheelActionKind.SwitchDesktopSpace, "work", out _) && adapters.SwitchedSpaces.Contains("work"), "SwitchDesktopSpace failed");
            Assert(executor.ExecuteAction(QuickWheelActionKind.RestoreLayoutSlot, "2", out _) && adapters.RestoredLayouts.Contains("2"), "RestoreLayoutSlot failed");

            int callsBeforeUnsafe = adapters.TotalCalls;
            Assert(!executor.ExecuteAction(QuickWheelActionKind.LaunchApp, @"C:\Windows\System32\powershell.exe", out _), "PowerShell must be blocked");
            Assert(!executor.ExecuteAction(QuickWheelActionKind.OpenUrl, "javascript:alert(1)", out _), "javascript: must be blocked");
            Assert(!executor.ExecuteAction(QuickWheelActionKind.SafeHotkey, "Win+L", out _), "Win+L must be blocked");
            Assert(adapters.TotalCalls == callsBeforeUnsafe, "Unsafe actions must NEVER invoke any adapter");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.7: Smart Corners — Multi-Monitor Per-Corner Dwell, Shared-Seam Guard, Hysteresis & Cooldown ====================

    public static void TestV307SmartCornersMultiMonitorDwellSeamGuardCooldownAndSuppression()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_corners_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var monLeft = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "Left Portrait", false, -1080, 0, 1080, 1920, -1080, 0, 1080, 1880, 96, 96);
            var monMid = new MonitorInfoModel(IntPtr.Zero, 2, @"\\.\DISPLAY2", "Primary", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
            var monRight4k = new MonitorInfoModel(IntPtr.Zero, 3, @"\\.\DISPLAY3", "Right 4K", false, 1920, 0, 3840, 2160, 1920, 0, 3840, 2100, 144, 144);
            var monitors = new[] { monLeft, monMid, monRight4k };

            var svc = new SmartCornersService(tempDir, enabled: false);
            Assert(svc.ProcessPointerSample(-1078, 2, 1000, monitors) is null, "Disabled SmartCorners must not trigger");

            // Safety validation: shell exe rejected
            var badBind = svc.SetCornerBinding(@"\\.\DISPLAY1", ScreenCorner.TopLeft, QuickWheelActionKind.LaunchApp, @"C:\Windows\System32\cmd.exe");
            Assert(!badBind.Saved, "SmartCorners must reject unsafe shell target");

            // Per-monitor override on DISPLAY1 TopLeft -> "workspaces", DISPLAY3 TopRight -> "capture"
            Assert(svc.SetCornerBinding(@"\\.\DISPLAY1", ScreenCorner.TopLeft, QuickWheelActionKind.Ik4rusAction, "workspaces").Saved, "DISPLAY1 TopLeft override failed");
            Assert(svc.SetCornerBinding(@"\\.\DISPLAY3", ScreenCorner.TopRight, QuickWheelActionKind.Ik4rusAction, "capture").Saved, "DISPLAY3 TopRight override failed");
            svc.UpdateConfig(c => { c.DwellMs = 280; c.CooldownMs = 800; c.CornerSizeDip = 10; c.GuardSharedMonitorSeams = true; });
            svc.SetEnabled(true);

            // 1. Shared seam guard: DISPLAY2 TopLeft (0,0) touches DISPLAY1 right edge -> MUST be blocked!
            var seamHit = SmartCornerGeometry.DetectCorner(2, 2, monitors, cornerSizeDip: 10, guardSharedSeams: true);
            Assert(seamHit.BlockedBySharedSeam && seamHit.Corner is null, "Shared-seam corner between DISPLAY1 and DISPLAY2 must be guarded");

            // 2. Outer corner DISPLAY1 TopLeft (-1078, 2): dwell timing check
            Assert(svc.ProcessPointerSample(-1078, 2, 1000, monitors) is null && svc.HasPendingDwell, "Entering corner starts dwell");
            Assert(svc.EvaluateDwell(1200) is null, "Must not fire before 280ms dwell");
            var fired1 = svc.EvaluateDwell(1290);
            Assert(fired1 is not null && fired1.Corner == ScreenCorner.TopLeft && fired1.Binding.ActionTarget == "workspaces",
                "DISPLAY1 TopLeft per-monitor override must fire after dwell");

            // 3. Re-entry hysteresis: resting inside corner past cooldown MUST NOT repeat-fire!
            Assert(svc.ProcessPointerSample(-1078, 2, 3000, monitors) is null, "Resting in disarmed corner must not repeat-fire");
            Assert(svc.EvaluateDwell(3500) is null, "EvaluateDwell must not fire while disarmed");

            // Leave hysteresis exit zone, then re-enter -> triggers cleanly again!
            Assert(svc.ProcessPointerSample(-900, 200, 3600, monitors) is null, "Leaving hysteresis zone rearms corner");
            Assert(svc.ProcessPointerSample(-1078, 2, 3700, monitors) is null, "Re-enter starts new dwell");
            var fired2 = svc.EvaluateDwell(4000);
            Assert(fired2 is not null && fired2.Binding.ActionTarget == "workspaces", "Re-armed corner must fire cleanly");

            // 4. Button-held drag yields completely
            Assert(svc.ProcessPointerSample(5755, 4, 5000, monitors, anyButtonDown: true) is null && !svc.HasPendingDwell,
                "Button-held drag into corner must yield");

            // 5. High-DPI 4K outer corner DISPLAY3 TopRight (5755, 4) through SharedPointerCoordinator
            var input = new SyntheticPointerInputSource();
            var env = new SyntheticPointerEnvironment { Monitors = { monLeft, monMid, monRight4k } };
            var adapters = new RecordingPointerAdapters();
            var executor = new ValidatedPointerActionExecutor(adapters, adapters, adapters, adapters, adapters);
            var wheel = new QuickWheelService(tempDir, enabled: false);
            var gestures = new MouseGestureService(tempDir, enabled: false);
            var spotlight = new SpotlightCursorService(tempDir, enabled: false);
            using var coord = new SharedPointerCoordinator(input, env, wheel, gestures, svc, spotlight, executor);

            input.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 5755, 4, 6000));
            coord.Tick(6300);
            Assert(adapters.Ik4rusActions.Contains("capture"), "Coordinator must dispatch DISPLAY3 TopRight Smart Corner action");

            // 6. Persistence round-trip
            var reloaded = new SmartCornersService(tempDir, enabled: true);
            Assert(reloaded.ResolveBinding(@"\\.\DISPLAY1", ScreenCorner.TopLeft)?.ActionTarget == "workspaces",
                "SmartCorners per-monitor binding did not persist");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.8: Spotlight Cursor — Shake Math, Anti-False-Triggers & Click-Through Overlay ====================

    public static void TestV308SpotlightCursorShakeAntiFalseTriggersAndClickThroughOverlay(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_spotlight_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var mon100 = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "1080p", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
            var mon150 = new MonitorInfoModel(IntPtr.Zero, 2, @"\\.\DISPLAY2", "4K 150%", false, 1920, 0, 3840, 2160, 1920, 0, 3840, 2100, 144, 144);

            var svc = new SpotlightCursorService(tempDir, enabled: false);
            int activated = 0;
            int moved = 0;
            int deactivated = 0;
            svc.SpotlightActivated += (_, _, _) => activated++;
            svc.SpotlightPositionUpdated += (_, _, _) => moved++;
            svc.SpotlightDeactivated += () => deactivated++;

            // Disabled by default -> never activates
            svc.ProcessPointerSample(500, 500, 1000, mon100);
            Assert(!svc.IsSpotlightActive && activated == 0, "Disabled SpotlightCursor must not activate");

            svc.SetEnabled(true);
            svc.UpdateConfig(c => { c.Sensitivity = ShakeSensitivity.Normal; c.DisplayDurationMs = 1800; });

            // NEGATIVE 1: Fast straight pan across 2 monitors -> MUST NOT trigger!
            for (int i = 0; i <= 12; i++)
                svc.ProcessPointerSample(100 + i * 200, 500, 1000 + i * 20, mon100);
            Assert(!svc.IsSpotlightActive && activated == 0, "Fast straight pan must NOT false-trigger spotlight");

            // NEGATIVE 2: Rapid micro-jitter (+/- 8 DIP) -> MUST NOT trigger!
            for (int i = 0; i < 12; i++)
                svc.ProcessPointerSample(600 + (i % 2 == 0 ? -8 : 8), 500, 2000 + i * 25, mon100);
            Assert(!svc.IsSpotlightActive && activated == 0, "Small micro-jitter must NOT false-trigger spotlight");

            // NEGATIVE 3: Slow careful back-and-forth positioning over 1800ms -> MUST NOT trigger!
            int[] slowXs = [500, 560, 495, 560, 495, 560];
            for (int i = 0; i < slowXs.Length; i++)
                svc.ProcessPointerSample(slowXs[i], 500, 3000 + i * 320, mon100);
            Assert(!svc.IsSpotlightActive && activated == 0, "Slow careful movement must NOT false-trigger spotlight");

            // NEGATIVE 4: Single smooth circle (radius 90 DIP) -> MUST NOT trigger!
            for (int i = 0; i <= 12; i++)
            {
                double a = i * (2.0 * Math.PI / 12.0);
                svc.ProcessPointerSample((int)(700 + 90 * Math.Cos(a)), (int)(500 + 90 * Math.Sin(a)), 6000 + i * 30, mon100);
            }
            Assert(!svc.IsSpotlightActive && activated == 0, "Single smooth circle must NOT false-trigger spotlight");

            // NEGATIVE 5: Vigorous left-right scrub WITH button held (dragging slider) -> MUST YIELD!
            int[] shakeXs = [500, 620, 480, 630, 470, 620];
            for (int i = 0; i < shakeXs.Length; i++)
                svc.ProcessPointerSample(shakeXs[i], 500, 7000 + i * 45, mon100, anyButtonDown: true);
            Assert(!svc.IsSpotlightActive && activated == 0, "Button-held drag scrub must NOT trigger spotlight");

            // NEGATIVE 6: Fullscreen / Gaming suppression -> MUST NOT trigger!
            for (int i = 0; i < shakeXs.Length; i++)
                svc.ProcessPointerSample(shakeXs[i], 500, 8000 + i * 45, mon100, isFullscreen: true);
            Assert(!svc.IsSpotlightActive && activated == 0, "Fullscreen must suppress spotlight shake");

            // POSITIVE 1: Intentional rapid shake at 100% DPI -> TRIGGERS, tracks cursor, and auto-expires!
            for (int i = 0; i < shakeXs.Length; i++)
                svc.ProcessPointerSample(shakeXs[i], 500, 9000 + i * 45, mon100);
            Assert(svc.IsSpotlightActive && activated == 1, "Intentional rapid shake at 100% DPI must activate spotlight");

            svc.ProcessPointerSample(660, 520, 9400, mon100);
            Assert(moved >= 1 && svc.CurrentCursorPx == (660, 520), "Active spotlight must follow cursor moves");

            Assert(!svc.EvaluateTimeout(10500) && svc.IsSpotlightActive, "Spotlight must stay active before DisplayDurationMs");
            Assert(svc.EvaluateTimeout(11500) && !svc.IsSpotlightActive && deactivated == 1, "Spotlight must auto-deactivate after DisplayDurationMs");

            // POSITIVE 2: Intentional shake at 150% DPI (4K high-DPI scaled pixels: 150px = 100 DIP) -> TRIGGERS!
            int[] shake4kXs = [2400, 2580, 2370, 2595, 2360, 2585];
            for (int i = 0; i < shake4kXs.Length; i++)
                svc.ProcessPointerSample(shake4kXs[i], 900, 13000 + i * 45, mon150);
            Assert(svc.IsSpotlightActive && activated == 2, "DPI-normalized rapid shake on 150% 4K monitor must activate spotlight");

            // Disabling while active must deactivate cleanly
            svc.SetEnabled(false);
            Assert(!svc.IsSpotlightActive && deactivated == 2, "Disabling SpotlightCursor must immediately deactivate overlay");

            // Click-through non-activating WPF overlay render across all 3 styles & Dark/Light themes (never shown foreground)
            var overlay = new SpotlightCursorOverlayWindow(svc);
            Assert(!overlay.ShowActivated && !overlay.ShowInTaskbar && !overlay.IsHitTestVisible,
                "Spotlight overlay must be strictly non-activating, hidden from taskbar, and click-through");
            foreach (string themeId in new[] { "pistachio", "porcelain" })
            {
                ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                foreach (SpotlightCursorStyle style in Enum.GetValues<SpotlightCursorStyle>())
                {
                    var cfg = svc.GetConfig();
                    cfg.Style = style;
                    cfg.RadiusDip = 80;
                    overlay.PrepareSyntheticPreview(cfg);
                    overlay.VisualCanvas.Measure(new Size(300, 300));
                    overlay.VisualCanvas.Arrange(new Rect(0, 0, 300, 300));
                    Assert(overlay.RenderedStyle == style && overlay.VisualCanvas.Children.Count >= 2,
                        $"Spotlight synthetic preview failed for {themeId}/{style}");
                }
            }
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            overlay.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.9: DEV.2 Settings Studio, Icons/Blur Preview, Persistence, Localization & Command Space ====================

    public static void TestV309Dev2SettingsStudioPersistenceLocalizationAndCommandSpace(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_dev2ui_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(settingsPath);
            store.Load();
            Assert(!store.Current.EnableQuickWheel && !store.Current.EnableMouseGestures &&
                   !store.Current.EnableSmartCorners && !store.Current.EnableSpotlightCursor,
                "All 4 V3 pointer features MUST default OFF");

            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);
            Assert(!hub.HasCreatedPointerServices, "Pointer services must remain lazy until accessed or enabled");

            using var hk = new GlobalHotkeyService();
            var settingsWin = new SettingsWindow(store, monSvc, hk, serviceHub: hub);
            Assert(settingsWin.SectionCount == 16, "SettingsWindow must keep 16 sections");

            // Search index covers Smart Corners & Spotlight Cursor in TR & EN
            Assert(settingsWin.FilterSectionsByQuery("smart corners").Contains("shortcuts"), "Settings search must find smart corners");
            Assert(settingsWin.FilterSectionsByQuery("akilli kose").Contains("shortcuts"), "Settings search must find akilli kose");
            Assert(settingsWin.FilterSectionsByQuery("spotlight").Contains("shortcuts"), "Settings search must find spotlight");
            Assert(settingsWin.FilterSectionsByQuery("imlec").Contains("shortcuts"), "Settings search must find imlec");

            var studio = settingsWin.QuickWheelStudio!;
            Assert(studio.AddAppProfile("firefox", 6), "Adding custom app profile in Studio failed");
            Assert(hub.QuickWheel.ResolveProfileForApp("firefox").MatchProcessName == "firefox", "Custom app profile not resolved");

            // Mouse gesture binding via Studio: accept valid, reject unsafe & conflict
            Assert(studio.ApplyGestureBinding("D-R", "Ik4rusAction", "control-center").Saved, "Valid Studio gesture binding failed");
            Assert(!studio.ApplyGestureBinding("D-R", "Ik4rusAction", "settings").Saved, "Conflicting Studio gesture binding must fail");
            Assert(!studio.ApplyGestureBinding("L-U", "LaunchApp", @"C:\Windows\System32\cmd.exe").Saved, "Unsafe Studio gesture binding must fail");

            // Smart Corner binding via Studio: accept valid, reject unsafe
            Assert(studio.ApplyCornerBinding(string.Empty, ScreenCorner.BottomRight, QuickWheelActionKind.Ik4rusAction, "quick-wheel").Saved,
                "Valid Smart Corner Studio binding failed");
            Assert(!studio.ApplyCornerBinding(string.Empty, ScreenCorner.BottomLeft, QuickWheelActionKind.OpenUrl, "javascript:alert(1)").Saved,
                "Unsafe Smart Corner Studio binding must fail");

            // QuickWheelCanvasControl icon + label + frosted blur render check across 4/6/8/12 wedges
            var overlay = new QuickWheelOverlayWindow(hub.QuickWheel);
            var cfg = hub.QuickWheel.GetConfig();
            cfg.ShowIcons = true;
            cfg.ShowLabels = true;
            cfg.EnableBlur = true;
            overlay.PrepareSyntheticPreview(hub.QuickWheel.ResolveProfileForApp(null), cfg, hoveredIndex: 2, isSubmenu: false);
            Assert(overlay.WheelControl.ShowsIcons && overlay.WheelControl.ShowsLabels && overlay.WheelControl.RenderedWedgeCount == 8,
                "QuickWheel overlay icon/label synthetic render check failed");
            overlay.Close();

            // Live TR <-> EN localization switch
            LocalizationService.Instance.Language = "en";
            studio.RefreshFromServices();
            LocalizationService.Instance.Language = "tr";
            studio.RefreshFromServices();
            settingsWin.Close();

            // Command Space DEV.2 routes
            var indexer = new AppIndexer();
            var search = new SearchEngine(indexer, store);
            Assert(search.Search("> wheel").Items.Any(r => r.Target == "ik4rus://quick-wheel/open"), "Command Space > wheel open route missing");
            Assert(search.Search("> corner").Items.Any(r => r.Target == "ik4rus://settings/shortcuts"), "Command Space > corner route missing");
            Assert(search.Search("> spotlight").Items.Any(r => r.Target == "ik4rus://spotlight/trigger"), "Command Space > spotlight route missing");
        }
        finally
        {
            LocalizationService.Instance.Language = "tr";
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0-DEV.3 VERIFICATION SUITE (Features #5, #10, #4, #6, #2, #13) ====================

    private sealed class DelayedWindowSpawningBackend : IWindowLayoutBackend
    {
        public List<LayoutWindowEntry> LiveWindows { get; } = [];
        public Dictionary<int, List<LayoutWindowEntry>> SpawnOnCaptureCall { get; } = new();
        public List<(LayoutWindowIdentity Id, LayoutArea Normal, TrackedWindowState State)> AppliedPlacements { get; } = [];
        public int CaptureCalls { get; private set; }

        public IReadOnlyList<LayoutWindowEntry> CaptureLiveWindows(IReadOnlyList<LayoutMonitorInfo> monitors)
        {
            CaptureCalls++;
            if (SpawnOnCaptureCall.TryGetValue(CaptureCalls, out var spawned))
            {
                LiveWindows.AddRange(spawned);
                SpawnOnCaptureCall.Remove(CaptureCalls);
            }
            return LiveWindows.ToList();
        }

        public bool ApplyWindowPlacement(
            LayoutWindowIdentity identity,
            LayoutArea targetNormalBounds,
            TrackedWindowState targetState,
            out string? failureReason)
        {
            failureReason = null;
            AppliedPlacements.Add((identity, targetNormalBounds, targetState));
            int idx = LiveWindows.FindIndex(w => w.Id.Handle == identity.Handle);
            if (idx >= 0)
            {
                var cur = LiveWindows[idx];
                LiveWindows[idx] = cur with { Bounds = targetNormalBounds, RestorableBounds = targetNormalBounds, WindowState = targetState };
            }
            return true;
        }
    }

    private sealed class SyntheticAmbientFrameSampler : IAmbientFrameSampler
    {
        public AmbientFrameSample NextSample { get; set; } = new(false, false, null, 0, 0, "Unconfigured");
        public int SampleCallCount { get; private set; }
        public int ReleaseCallCount { get; private set; }

        public static byte[] CreateSolidBgra(int w, int h, byte r, byte g, byte b)
        {
            var buf = new byte[w * h * 4];
            for (int i = 0; i < buf.Length; i += 4)
            {
                buf[i] = b;
                buf[i + 1] = g;
                buf[i + 2] = r;
                buf[i + 3] = 255;
            }
            return buf;
        }

        public AmbientFrameSample SampleDownsampledFrame(MonitorInfoModel monitor, int targetWidth, int targetHeight)
        {
            SampleCallCount++;
            return NextSample;
        }

        public void ReleaseResources() => ReleaseCallCount++;
        public void Dispose() => ReleaseResources();
    }

    // ==================== V3.0.10: Workspace Memory Full Session Restore, One-Time Per-App Consent, Retries & Layout ====================

    public static void TestV3010WorkspaceMemorySessionRestoreConsentRetriesAndLayoutPlacement()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_wm_sess_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var primary = new LayoutMonitorInfo(@"\\.\DISPLAY1", 1, true, new LayoutArea(0, 0, 1920, 1040), 96, 96);
            var side = new LayoutMonitorInfo(@"\\.\DISPLAY2", 2, false, new LayoutArea(1920, 0, 1920, 1040), 144, 144);
            var monitors = new[] { primary, side };

            var startup = new InMemoryWorkspaceStartupAdapter();
            var launcher = new MockWorkspaceMemoryLauncher();
            var svc = new WorkspaceMemoryService(tempDir, startup, launcher, enabled: true);

            // Capture snapshot with 4 entries: 2 safe apps, 1 safe app to decline per-app, 1 unsafe shell
            var capWinA = LayoutWindowEntry.Create(
                new LayoutWindowIdentity(1001, 2001, "Chrome_WidgetWin_1", @"C:\Program Files\Code\Code.exe"),
                "Project — VS Code", primary, new LayoutArea(40, 40, 960, 900));
            var capWinB = LayoutWindowEntry.Create(
                new LayoutWindowIdentity(1002, 2002, "Notepad", @"C:\Windows\System32\notepad.exe"),
                "Design Notes", side, new LayoutArea(1980, 60, 800, 720), windowState: TrackedWindowState.Maximized);
            var capWinC = LayoutWindowEntry.Create(
                new LayoutWindowIdentity(1003, 2003, "CabinetWClass", @"C:\Users\Public\Documents"),
                "Documents", primary, new LayoutArea(1020, 40, 700, 600));
            var capWinUnsafe = LayoutWindowEntry.Create(
                new LayoutWindowIdentity(1004, 2004, "ConsoleWindowClass", @"C:\Windows\System32\powershell.exe"),
                "PowerShell", primary, new LayoutArea(100, 100, 640, 480));

            var snap = svc.CaptureSnapshot("Workstation Dev", [capWinA, capWinB, capWinC, capWinUnsafe]);
            Assert(snap is not null && snap.Entries.Count == 4, "Snapshot should capture 4 entries");
            Assert(!snap!.Entries[3].EnabledForRestore, "Unsafe shell entry must be disabled by default on capture");

            // Verify zero HWNDs/PIDs persisted on disk and full restart-safe reload
            string diskJson = File.ReadAllText(Path.Combine(tempDir, "workspace_memory.json"));
            Assert(!diskJson.Contains("1001", StringComparison.Ordinal) && !diskJson.Contains("2001", StringComparison.Ordinal),
                "Workspace Memory persistence must NEVER store transient HWNDs or PIDs");

            var reloaded = new WorkspaceMemoryService(tempDir, startup, launcher, enabled: true);
            var snapReloaded = reloaded.GetLatestSnapshot();
            Assert(snapReloaded is not null && snapReloaded.Entries.Count == 4, "Reloaded snapshot must preserve all entries");

            var entryA = snapReloaded!.Entries[0];
            var entryB = snapReloaded.Entries[1];
            var entryC = snapReloaded.Entries[2];
            var entryUnsafe = snapReloaded.Entries[3];
            entryUnsafe.EnabledForRestore = true; // Simulate tampered enable — safety validator MUST still block it!

            var backend = new DelayedWindowSpawningBackend();
            // Pre-existing reused app A (at shifted bounds so layout restore must move it back!) + unrelated window that MUST NOT be touched
            var liveA = LayoutWindowEntry.Create(
                new LayoutWindowIdentity(5001, 8001, "Chrome_WidgetWin_1", @"C:\Program Files\Code\Code.exe"),
                "Project — VS Code", primary, new LayoutArea(500, 300, 700, 500));
            var unrelated = LayoutWindowEntry.Create(
                new LayoutWindowIdentity(5999, 8999, "CalcFrame", @"C:\Apps\Calculator.exe"),
                "Calculator", primary, new LayoutArea(20, 20, 400, 500));
            backend.LiveWindows.Add(liveA);
            backend.LiveWindows.Add(unrelated);

            // Launched app B's new window will appear on capture attempt #4 (initial capture #1 + retry attempts #2,#3,#4)
            var spawnedB = LayoutWindowEntry.Create(
                new LayoutWindowIdentity(6002, 9002, "Notepad", @"C:\Windows\System32\notepad.exe"),
                "Design Notes", primary, new LayoutArea(100, 100, 500, 400));
            backend.SpawnOnCaptureCall[4] = [spawnedB];

            // 1. Missing consent token -> refused, zero launches
            DateTime t0 = new(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
            var noConsent = reloaded.ExecuteRestoreSessionAsync(
                snapReloaded.Id, null, backend, () => monitors,
                new WorkspaceRestoreSessionOptions(MaxRetryAttempts: 5, RetryDelayMs: 0),
                utcNow: t0).GetAwaiter().GetResult();
            Assert(!noConsent.Executed && noConsent.Reason == "OneTimeConsentRequired" && launcher.LaunchedApps.Count == 0,
                "Restore session MUST refuse without one-time consent token");

            // 2. Expired token -> refused, zero launches
            var expiredToken = reloaded.CreateRestoreConsentToken(snapReloaded.Id, [entryA.Id, entryB.Id], TimeSpan.FromSeconds(5), utcNow: t0);
            var expiredRes = reloaded.ExecuteRestoreSessionAsync(
                snapReloaded.Id, expiredToken, backend, () => monitors,
                new WorkspaceRestoreSessionOptions(MaxRetryAttempts: 5, RetryDelayMs: 0),
                utcNow: t0.AddSeconds(30)).GetAwaiter().GetResult();
            Assert(!expiredRes.Executed && expiredRes.Reason == "ConsentExpired" && launcher.LaunchedApps.Count == 0,
                "Expired one-time consent token must be rejected");

            // 3. Valid per-app consent token: approve A, B, and unsafe D; explicitly DECLINE C!
            var validToken = reloaded.CreateRestoreConsentToken(
                snapReloaded.Id,
                approvedEntryIds: [entryA.Id, entryB.Id, entryUnsafe.Id],
                ttl: TimeSpan.FromMinutes(3),
                utcNow: t0);
            Assert(validToken is not null && !validToken.IsConsumed, "Valid consent token must be minted");

            int delayCalls = 0;
            var res = reloaded.ExecuteRestoreSessionAsync(
                snapReloaded.Id,
                validToken,
                backend,
                () => monitors,
                new WorkspaceRestoreSessionOptions(MaxRetryAttempts: 5, RetryDelayMs: 10, RestoreWindowLayout: true),
                delayAsync: (_, _) => { delayCalls++; return Task.CompletedTask; },
                utcNow: t0.AddSeconds(1)).GetAwaiter().GetResult();

            Assert(res.Executed && res.Reason == "Completed", $"Session restore failed: {res.Reason}");
            Assert(res.ReusedCount == 1, $"Expected 1 reused window (Code.exe), got {res.ReusedCount}");
            Assert(res.LaunchedCount == 1 && launcher.LaunchedApps.SequenceEqual([@"C:\Windows\System32\notepad.exe"]),
                "Only safe approved missing app (notepad.exe) must be launched");
            Assert(res.DeclinedCount == 1 && launcher.OpenedFolders.Count == 0, "Declined folder C must not be launched");
            Assert(res.BlockedCount == 1, "Unsafe powershell.exe must be blocked by safety validator even if approved");
            Assert(res.PlacedCount == 2, $"Both reused app A and newly spawned app B must be placed, got {res.PlacedCount}");
            Assert(res.TotalRetryAttempts == 3 && delayCalls == 2, $"Expected 3 retry attempts (2 delays), got {res.TotalRetryAttempts}/{delayCalls}");
            Assert(backend.AppliedPlacements.All(p => p.Id.Handle != unrelated.Id.Handle),
                "Unrelated pre-existing window must NEVER be touched");
            Assert(backend.AppliedPlacements.Any(p => p.Id.Handle == spawnedB.Id.Handle && p.State == TrackedWindowState.Maximized),
                "Newly launched window B must restore its Maximized state on side monitor");

            // 4. Replay exact same consumed token -> strictly rejected!
            var replay = reloaded.ExecuteRestoreSessionAsync(
                snapReloaded.Id, validToken, backend, () => monitors,
                new WorkspaceRestoreSessionOptions(MaxRetryAttempts: 2, RetryDelayMs: 0),
                utcNow: t0.AddSeconds(2)).GetAwaiter().GetResult();
            Assert(!replay.Executed && (replay.Reason is "ConsentAlreadyConsumed" or "OneTimeConsentRequired"),
                $"Consumed one-time consent token must NEVER be replayable (got {replay.Reason})");
            Assert(launcher.LaunchedApps.Count == 1, "Replay attempt must trigger zero launches");
            Assert(startup.SetCallCount == 0 && !startup.IsRegistered, "Host startup must remain untouched");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.11: Desktop Spaces Isolation, Bindings, Transactional Rollback & Lock Safety ====================

    public static void TestV3011DesktopSpacesIsolationBindingsTransactionalRollbackAndReload()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_spaces_v2_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var spaces = new DesktopSpacesService(tempDir, enabled: true);
            var widgetLayouts = new WidgetLayoutService(tempDir);

            // Lock re-entrancy check: subscriber calling GetSpaces() during CreateSpace & DuplicateSpace must never deadlock
            int spacesChangedCount = 0;
            spaces.SpacesChanged += () =>
            {
                spacesChangedCount++;
                _ = spaces.GetSpaces();
            };

            var studioSpace = spaces.CreateSpace(
                "Studio",
                themeId: "amethyst",
                widgetLayoutId: "space-studio-widgets",
                workspaceId: "ws-studio",
                windowLayoutId: "dl-studio",
                accentHex: "#B68CFF",
                wallpaperPresetId: "wp-aurora");
            var dupSpace = spaces.DuplicateSpace(studioSpace.Id, "Studio Alt");
            Assert(dupSpace is not null && spacesChangedCount >= 2, "CreateSpace & DuplicateSpace must fire events cleanly outside lock");

            // Verify persistence across reload
            var reloaded = new DesktopSpacesService(tempDir, enabled: true);
            var loadedStudio = reloaded.GetSpace(studioSpace.Id);
            Assert(loadedStudio is not null && loadedStudio.WorkspaceId == "ws-studio" && loadedStudio.WallpaperPresetId == "wp-aurora",
                "Space WorkspaceId & WallpaperPresetId must persist cleanly across reload");

            // Verify isolated widget layout coordination + full switch + explicit rollback
            string activeTheme = "pistachio";
            string activeWorkspace = "ws-main";
            string activeWallpaper = "wp-native";
            int windowUndoCalls = 0;

            var sw1 = reloaded.SwitchToSpace(
                studioSpace.Id,
                restoreWindowLayout: true,
                applyTheme: t => activeTheme = t,
                ensureWidgetLayout: lid =>
                {
                    if (!widgetLayouts.GetAllLayouts().Any(l => l.LayoutId.Equals(lid, StringComparison.OrdinalIgnoreCase)))
                        widgetLayouts.SaveLayout(new DesktopLayoutDocument { LayoutId = lid, Name = lid });
                },
                applyWidgetLayout: lid => widgetLayouts.SwitchLayout(lid),
                applyWorkspace: ws => activeWorkspace = ws,
                applyWallpaperPreset: wp => activeWallpaper = wp,
                applyWindowLayout: _ => new LayoutApplyResult("dl-studio", true, 2, 2, 0, 0, 0, 0, 0, 1, []));

            Assert(sw1.Success && sw1.ThemeApplied && sw1.WidgetLayoutApplied && sw1.WorkspaceApplied && sw1.WallpaperPresetApplied && sw1.WindowLayoutAppliedCount == 2,
                "Full Desktop Space switch must coordinate theme, isolated widget layout, workspace, wallpaper preset & window layout");
            Assert(activeTheme == "amethyst" && activeWorkspace == "ws-studio" && activeWallpaper == "wp-aurora",
                "Target Space bindings were not applied");
            Assert(widgetLayouts.ActiveLayout.LayoutId == "space-studio-widgets", "Isolated widget layout should be active");
            Assert(reloaded.CanRollbackLastSwitch, "Rollback snapshot must be captured after switch");

            // Explicit RollbackLastSwitch restores prior space + theme + widget layout + calls window layout undo
            var rb = reloaded.RollbackLastSwitch(
                applyTheme: t => activeTheme = t,
                applyWidgetLayout: lid => widgetLayouts.SwitchLayout(lid),
                applyWorkspace: ws => activeWorkspace = ws,
                applyWallpaperPreset: wp => activeWallpaper = wp,
                undoWindowLayout: () => { windowUndoCalls++; return new LayoutApplyResult("undo", true, 2, 2, 0, 0, 0, 0, 0, 0, []); });

            Assert(rb.Success && rb.RolledBack && rb.ActiveSpaceId == "main" && activeTheme == "pistachio" &&
                   widgetLayouts.ActiveLayout.LayoutId == "default" && windowUndoCalls == 1,
                "Explicit RollbackLastSwitch must revert space, theme, widget layout & window layout cleanly");

            // Transactional rollbackOnFailure: mid-switch exception rolls back earlier applied theme & keeps activeSpaceId unchanged!
            var failedSwitch = reloaded.SwitchToSpace(
                studioSpace.Id,
                restoreWindowLayout: false,
                applyTheme: t => activeTheme = t,
                applyWidgetLayout: _ => throw new InvalidOperationException("SimulatedWidgetLayoutFailure"),
                rollbackOnFailure: true);

            Assert(!failedSwitch.Success && failedSwitch.RolledBack && reloaded.ActiveSpaceId == "main" && activeTheme == "pistachio",
                "Transactional rollbackOnFailure must revert already-applied theme and active space when a later binding throws");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.12: Gaming Mode Classification, Reversible Effects & Shared Service Suspension ====================

    public static void TestV3012GamingModeClassificationReversibleEffectsAndSharedSuspension()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_gaming_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            using var perf = new PerformanceService();
            perf.SetMode(PerformanceMode.Smooth);
            using var notif = new NotificationService();
            notif.FocusFilterActive = false;
            using var wpSvc = new WallpaperService(tempDir, perf);

            var monPrimary = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "Primary", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);

            // Shared Pointer Coordinator with 1 active consumer -> hook starts installed
            var hookSrc = new SyntheticPointerInputSource();
            var env = new SyntheticPointerEnvironment();
            env.Monitors.Add(monPrimary);
            using var qw = new QuickWheelService(tempDir, enabled: true);
            using var mg = new MouseGestureService(tempDir, enabled: false);
            using var sc = new SmartCornersService(tempDir, enabled: false);
            using var sp = new SpotlightCursorService(tempDir, enabled: false);
            using var coord = new SharedPointerCoordinator(hookSrc, env, qw, mg, sc, sp);
            Assert(coord.IsHookActive, "Pointer hook should be active before Gaming Mode");

            // Ambient Lighting active before Gaming Mode -> must pause during Gaming Mode and resume after!
            var ambSampler = new SyntheticAmbientFrameSampler
            {
                NextSample = new AmbientFrameSample(true, false, SyntheticAmbientFrameSampler.CreateSolidBgra(32, 18, 80, 140, 220), 32, 18, "OK")
            };
            using var ambient = new AmbientLightingService(tempDir, () => [monPrimary], ambSampler, perf, enabled: true);
            ambient.StartCaptureSession(monPrimary.DeviceName, explicitUserConsent: true);
            Assert(ambient.IsCaptureSessionActive, "Ambient Lighting should be active before Gaming Mode");

            using var gaming = new GamingModeService(tempDir, perf, notif, enabled: false);
            gaming.StateChanged += st => coord.SetGamingSuspended(st.PointerHooksSuspended);

            // 1. Strictly OFF by default: evaluating a fullscreen D3D game does NOTHING
            DateTime t0 = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
            var offRes = gaming.EvaluateForeground(new GamingForegroundSnapshot("cs2", "SDL_app", true, true, false), t0);
            Assert(!offRes.IsGamingActive && !perf.CurrentPolicy.IsGamingSuppressionActive && coord.IsHookActive,
                "Disabled GamingMode must never activate or mutate services");

            // 2. Enable Gaming Mode & verify excluded non-game fullscreen apps (Chrome, VLC, Explorer) are IGNORED
            gaming.SetEnabled(true);
            var chromeFs = gaming.EvaluateForeground(new GamingForegroundSnapshot("chrome", "Chrome_WidgetWin_1", false, true, false), t0);
            Assert(!chromeFs.IsGamingActive && chromeFs.Reason == GamingClassificationReason.ExcludedNonGameFullscreen,
                "Excluded fullscreen browser must not trigger Gaming Mode");
            var desktopShell = gaming.EvaluateForeground(new GamingForegroundSnapshot("explorer", "Progman", false, true, false), t0);
            Assert(!desktopShell.IsGamingActive && desktopShell.Reason == GamingClassificationReason.ShellDesktopIgnored,
                "Desktop shell Progman must not trigger Gaming Mode");

            // 3. Real allowlisted game triggers even in windowed mode & suspends shared visibility-aware services!
            Assert(gaming.AddAllowedGame("eldenring.exe"), "Adding allowlisted game failed");
            var gameStart = gaming.EvaluateForeground(new GamingForegroundSnapshot("eldenring", "ELDEN RING", false, false, false), t0.AddSeconds(1));
            Assert(gameStart.IsGamingActive && gameStart.Reason == GamingClassificationReason.AllowlistedProcess,
                "Allowlisted game must activate Gaming Mode");
            Assert(perf.CurrentPolicy.Mode == PerformanceMode.Eco &&
                   perf.CurrentPolicy.ShouldPauseVisualizer &&
                   perf.CurrentPolicy.ShouldPauseWallpaper &&
                   perf.CurrentPolicy.ShouldPauseAmbientLighting,
                "Gaming Mode must switch PerformanceService to Eco and pause visualizer/wallpaper/ambient");
            Assert(notif.FocusFilterActive, "Gaming Mode must enable quiet notification filter");
            Assert(!coord.IsHookActive && coord.IsGamingSuspended, "Gaming Mode must suspend/unhook SharedPointerCoordinator");
            Assert(wpSvc.IsLivePlaybackPaused, "WallpaperService must pause during Gaming Mode");
            Assert(ambient.CurrentStatus == AmbientLightingStatus.PausedGaming && ambSampler.ReleaseCallCount >= 1,
                "AmbientLightingService must pause and release transient resources during Gaming Mode");

            // 4. Brief Alt+Tab within ExitGraceMs holds Gaming Mode (anti-flap)
            var altTab = gaming.EvaluateForeground(new GamingForegroundSnapshot("notepad", "Notepad", false, false, false), t0.AddSeconds(2));
            Assert(altTab.IsGamingActive && altTab.Reason == GamingClassificationReason.GracePeriodHold,
                "Brief Alt+Tab within exit grace period must hold Gaming Mode");

            // 5. After ExitGraceMs expires -> exits Gaming Mode and REVERSIBLY restores exact prior state!
            var exited = gaming.EvaluateForeground(new GamingForegroundSnapshot("notepad", "Notepad", false, false, false), t0.AddSeconds(6));
            Assert(!exited.IsGamingActive && perf.CurrentPolicy.Mode == PerformanceMode.Smooth && !perf.CurrentPolicy.IsGamingSuppressionActive,
                "Exiting Gaming Mode must restore exact prior PerformanceMode.Smooth");
            Assert(!notif.FocusFilterActive, "Exiting Gaming Mode must restore prior NotificationService.FocusFilterActive");
            Assert(coord.IsHookActive && !coord.IsGamingSuspended, "Exiting Gaming Mode must restore SharedPointerCoordinator hook");
            Assert(!wpSvc.IsLivePlaybackPaused, "Exiting Gaming Mode must resume WallpaperService");
            Assert(ambient.CurrentStatus == AmbientLightingStatus.Active, "Exiting Gaming Mode must resume AmbientLightingService");

            // 6. Manual override & ManualOnly mode check
            var cfg = gaming.GetConfig();
            cfg.DetectionMode = GamingDetectionMode.ManualOnly;
            gaming.UpdateConfig(cfg);
            Assert(!gaming.EvaluateForeground(new GamingForegroundSnapshot("eldenring", "ELDEN RING", true, true, false), t0.AddSeconds(10)).IsGamingActive,
                "ManualOnly mode must ignore automatic foreground games");
            Assert(gaming.ActivateManual(t0.AddSeconds(11)).IsGamingActive && !coord.IsHookActive,
                "Manual Gaming Mode activation must work in ManualOnly mode");
            Assert(!gaming.DeactivateManual().IsGamingActive && coord.IsHookActive,
                "Manual Gaming Mode deactivation must cleanly restore pointer hooks and state");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.13: Dynamic Core 3.0 Interruptible Transitions, Rich Notifications & Quick Controls ====================

    public static void TestV3013DynamicCore3InterruptibleTransitionsRichNotificationsAndQuickControls(Action ensureWpf)
    {
        ensureWpf();
        var monSvc = new MonitorService();
        var guard = new ForegroundFocusGuard();
        var win = new DynamicCoreWindow(monSvc, guard);
        try
        {
            var mon = monSvc.GetPrimaryMonitor();
            win.MoveToMonitor(mon);

            // 1. Extensible Quick Interaction Controls registration, safety check & invocation
            string? invokedQuickUri = null;
            win.QuickControlInvoked += uri => invokedQuickUri = uri;

            Assert(!win.RegisterOrUpdateQuickControl(new DynamicCoreQuickControl
            {
                Id = "bad", LabelTr = "Bad", LabelEn = "Bad", ActionUri = "cmd.exe /c calc"
            }), "Unsafe non-ik4rus:// quick control URI must be rejected");

            Assert(win.RegisterOrUpdateQuickControl(new DynamicCoreQuickControl
            {
                Id = "gaming", LabelTr = "Oyun Modu", LabelEn = "Gaming Mode", ActionUri = "ik4rus://gaming/toggle", IsActive = true, Order = 1
            }), "Valid quick control should register");
            Assert(win.RegisterOrUpdateQuickControl(new DynamicCoreQuickControl
            {
                Id = "spaces", LabelTr = "Alanlar", LabelEn = "Spaces", ActionUri = "ik4rus://settings/workspaces", Order = 2
            }), "Second quick control should register");
            Assert(win.QuickControlCount == 2, "Expected 2 registered quick controls");
            Assert(win.InvokeQuickControl("gaming") && invokedQuickUri == "ik4rus://gaming/toggle",
                "Invoking quick control must emit safe ActionUri");

            // 2. Rapid interruptible state transitions (A -> B -> C -> D -> A) without stuck/leaked hit-testable layers
            win.TransitionTo(DynamicCoreState.Hover, immediate: false);
            int gen1 = win.ActiveMorphGeneration;
            win.TransitionTo(DynamicCoreState.Expanded, immediate: false);
            win.ShowRichNotification(new CoreNotificationItem(
                "Workspace Ready", CoreNotificationKind.WorkspaceActivated, CoreNotificationPriority.Normal, 2400,
                Subtitle: "2 windows restored", ActionLabel: "Undo", ActionUri: "ik4rus://layout/undo", ProgressRatio: 0.75));
            win.UpdateVolumeDisplay(72, isMuted: false, showTransientOsd: true);
            win.TransitionTo(DynamicCoreState.Idle, immediate: false);
            Assert(win.ActiveMorphGeneration > gen1 && win.InterruptedTransitionCount >= 2,
                $"Expected interruptible transition tracking (gen={win.ActiveMorphGeneration}, interrupted={win.InterruptedTransitionCount})");

            // 3. Rich interactive notification action + non-lossy priority preemption + hover-to-pause
            string? invokedNotifUri = null;
            win.NotificationActionRequested += uri => invokedNotifUri = uri;

            var normalNotif = new CoreNotificationItem(
                "Layout Saved", CoreNotificationKind.General, CoreNotificationPriority.Normal, 2600,
                Subtitle: "Slot 1", ActionLabel: "Undo", ActionUri: "ik4rus://layout/undo", ProgressRatio: 0.5);
            Assert(normalNotif.HasSafeAction, "Valid ik4rus:// notification action must be allowed");
            Assert(!new CoreNotificationItem("Bad", ActionLabel: "Run", ActionUri: "powershell.exe").HasSafeAction,
                "Unsafe shell notification action must be rejected");

            win.ShowRichNotification(normalNotif);
            Assert(win.CurrentState == DynamicCoreState.Notification && win.HasVisibleNotificationAction,
                "Rich notification must enter Notification state with visible action button");

            // Hover-to-pause blocks transient timeout while pointer is over notification
            win.StateMachine.OnPointerEnter();
            Assert(win.StateMachine.IsNotificationAutoDismissPaused, "Hovering notification must pause auto-dismiss");
            Assert(!win.StateMachine.OnTransientTimerElapsed(win.StateMachine.TransientTimerGeneration),
                "Paused notification must not auto-dismiss on timer tick");
            win.StateMachine.OnPointerLeave();
            Assert(!win.StateMachine.IsNotificationAutoDismissPaused, "Pointer leave must resume auto-dismiss");

            // Critical preemption re-queues normalNotif so nothing is silently dropped
            win.ShowRichNotification(new CoreNotificationItem(
                "Protected Content Skipped", CoreNotificationKind.ThemeChanged, CoreNotificationPriority.Critical, 3000,
                ActionLabel: "Stop", ActionUri: "ik4rus://ambient/stop"));
            Assert(win.QueuedNotificationCount == 1, "Preempted normal notification must be re-queued non-lossily");

            // Triggering active notification action invokes safe URI and advances to restored normal notification!
            Assert(win.TriggerActiveNotificationAction() && invokedNotifUri == "ik4rus://ambient/stop",
                "Triggering notification action must emit safe URI");
            Assert(win.CurrentState == DynamicCoreState.Notification && win.QueuedNotificationCount == 0,
                "Dismissing preempting notification must display re-queued normal notification");

            // 4. Controlled offscreen RenderTargetBitmap render in Dark (Pistachio) & Light (Porcelain) themes
            foreach (string themeId in new[] { "pistachio", "porcelain" })
            {
                ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                win.PrepareForCapture(DynamicCoreState.Expanded, new DateTime(2026, 12, 29, 14, 30, 0), mon, "Alt+Spc");
                win.UpdateAmbientLightingContext(true, "DISPLAY1", immediate: true);
                win.Measure(new Size(520, 340));
                win.Arrange(new Rect(0, 0, 520, 340));
                win.UpdateLayout();

                var rtb = new RenderTargetBitmap(520, 340, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(win);
                byte[] px = new byte[520 * 340 * 4];
                rtb.CopyPixels(px, 520 * 4, 0);
                bool hasNonZero = px.Any(b => b != 0);
                Assert(hasNonZero, $"DynamicCoreWindow offscreen render produced blank frame in {themeId}");
            }
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
        }
        finally
        {
            win.Close();
        }
    }

    // ==================== V3.0.14: Dynamic Wallpaper Procedural Layer, Time/Weather Cache, Render, Pause & Reduced Motion ====================

    public static void TestV3014DynamicWallpaperProceduralTimeWeatherRenderBoundsPauseAndReducedMotion(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_dynwp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            using var perf = new PerformanceService();
            using var wpSvc = new WallpaperService(tempDir, perf);
            using var ctrl = new WallpaperStudioController(wpSvc, perf, tempDir);
            using var weather = new WeatherService(tempDir) { NetworkEnabled = false }; // Strictly ZERO network!

            // 1. Strict opt-in OFF gate: applying DynamicProcedural without UserExplicitlyEnabledLive MUST be rejected
            var blockedCfg = new MonitorWallpaperConfig
            {
                MonitorDevice = @"\\.\DISPLAY1",
                Kind = WallpaperKind.DynamicProcedural,
                DynamicSceneId = "AuroraFlow",
                UserExplicitlyEnabledLive = false
            };
            var optInCheck = ctrl.ApplyMonitorConfig(blockedCfg);
            Assert(!optInCheck.IsValid && optInCheck.ErrorCode == "OPT_IN_REQUIRED",
                "Dynamic Wallpaper must require explicit opt-in before activating");

            // 2. Time-of-day + existing local WeatherService cache awareness (zero new web service)
            var snowWeather = new WeatherSnapshot(
                "İstanbul", -1.5, -5.0, WeatherCode: 73, HumidityPercent: 84, WindSpeedKmh: 28.0,
                PrecipitationProbabilityPercent: 90, null, null, DateTime.UtcNow, IsFromOfflineCache: true);
            weather.SeedCachedSnapshot(snowWeather);

            var noonClear = DynamicWallpaperEngine.EvaluateFrame(
                new DynamicWallpaperParameters(DynamicWallpaperSceneKind.SolarHorizon, MaxFps: 24, UseWeatherCache: false),
                new DateTime(2026, 12, 29, 13, 0, 0), null, 2.5, 0.25, 0.30, globalReducedMotion: false);
            var nightSnow = DynamicWallpaperEngine.EvaluateFrame(
                new DynamicWallpaperParameters(DynamicWallpaperSceneKind.WeatherAtmosphere, MaxFps: 24, UseWeatherCache: true, WeatherCity: "İstanbul"),
                new DateTime(2026, 12, 29, 23, 30, 0), weather.GetCached("İstanbul"), 2.5, 0.75, 0.70, globalReducedMotion: false);

            Assert(!noonClear.UsedWeatherCache && noonClear.Weather == DynamicWeatherCondition.Clear && noonClear.StarIntensity == 0.0,
                "Noon time-only evaluation must be Clear with zero stars");
            Assert(nightSnow.UsedWeatherCache && nightSnow.Weather == DynamicWeatherCondition.Snow && nightSnow.SkyTop != noonClear.SkyTop,
                "Midnight cached-snow evaluation must reflect Snow weather and distinct night palette");
            Assert(DynamicWallpaperEngine.MapWmoWeatherCode(61) == DynamicWeatherCondition.Rain &&
                   DynamicWallpaperEngine.MapWmoWeatherCode(95) == DynamicWeatherCondition.Storm &&
                   DynamicWallpaperEngine.MapWmoWeatherCode(45) == DynamicWeatherCondition.Fog,
                "WMO weather code mapper mismatch");

            // 3. Actual WPF DynamicWallpaperCanvas offscreen RenderTargetBitmap pixel verification
            static byte[] RenderCanvas(DynamicWallpaperCanvas c)
            {
                c.Width = 320;
                c.Height = 180;
                c.Measure(new Size(320, 180));
                c.Arrange(new Rect(0, 0, 320, 180));
                c.UpdateLayout();
                var rtb = new RenderTargetBitmap(320, 180, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(c);
                byte[] buf = new byte[320 * 180 * 4];
                rtb.CopyPixels(buf, 320 * 4, 0);
                return buf;
            }

            using var canvas = new DynamicWallpaperCanvas(weather, () => perf.CurrentPolicy.MaxVisualizerFps);
            canvas.RenderDeterministicFrame(
                new DynamicWallpaperParameters(DynamicWallpaperSceneKind.AuroraFlow, MaxFps: 24, UseWeatherCache: false, PointerInteractive: true),
                new DateTime(2026, 12, 29, 12, 0, 0), null, 1.0, pointerX: 0.15, pointerY: 0.20, reducedMotion: false);
            byte[] dayPixels = RenderCanvas(canvas);

            canvas.RenderDeterministicFrame(
                new DynamicWallpaperParameters(DynamicWallpaperSceneKind.WeatherAtmosphere, MaxFps: 24, UseWeatherCache: true, PointerInteractive: true),
                new DateTime(2026, 12, 29, 23, 0, 0), snowWeather, 3.0, pointerX: 0.85, pointerY: 0.80, reducedMotion: false);
            byte[] nightSnowPixels = RenderCanvas(canvas);

            Assert(dayPixels.Any(b => b != 0) && nightSnowPixels.Any(b => b != 0), "Dynamic wallpaper renders must produce non-blank pixels");
            Assert(!dayPixels.SequenceEqual(nightSnowPixels), "Day Clear and Night Snow dynamic wallpaper renders must be visibly distinct");

            // 4. Bounds, FPS cap, Pause (Gaming/Fullscreen -> 0 ticks) & Reduced Motion static mode
            perf.SetMode(PerformanceMode.Eco); // MaxVisualizerFps = 15
            canvas.Configure(new DynamicWallpaperParameters(DynamicWallpaperSceneKind.TopographicWave, MaxFps: 60), activate: true);
            Assert(canvas.EffectiveFps == 15, $"Eco performance policy must cap dynamic wallpaper FPS to 15 (got {canvas.EffectiveFps})");

            canvas.SetPaused(true);
            Assert(!canvas.IsTimerRunning, "Paused dynamic wallpaper must stop its timer completely (0 ticks/sec)");

            canvas.SetPaused(false);
            canvas.Configure(new DynamicWallpaperParameters(DynamicWallpaperSceneKind.AmbientParticles, MaxFps: 24, ReducedMotionStatic: true), activate: true);
            Assert(!canvas.IsTimerRunning && canvas.CurrentFrame.IsReducedMotionStatic && !canvas.CurrentFrame.PointerInteractiveActive,
                "ReducedMotionStatic must keep timer stopped and disable pointer movement");

            // Surface integration check (in-app WallpaperRenderSurface)
            using var surface = new WallpaperRenderSurface(weather, () => perf.CurrentPolicy.MaxVisualizerFps);
            var validCfg = blockedCfg.Clone();
            validCfg.UserExplicitlyEnabledLive = true;
            var res = surface.ApplyConfig(validCfg, ctrl);
            Assert(res.IsValid && surface.ActiveMediaPath == "dynamic://AuroraFlow", "WallpaperRenderSurface must accept DynamicProcedural");
            surface.SetPaused(true);
            Assert(surface.IsPaused && !surface.DynamicCanvas.IsTimerRunning, "Pausing WallpaperRenderSurface must pause DynamicWallpaperCanvas");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.15: Ambient Lighting (Synthetic Fixtures Only) + DEV.3 Settings, Localization & Routes ====================

    public static void TestV3015AmbientLightingSyntheticProtectedContentCleanupAndDev3Ui(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_amb_dev3_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var mon1 = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "Primary", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);

            using var perf = new PerformanceService();
            var sampler = new SyntheticAmbientFrameSampler();
            using var amb = new AmbientLightingService(tempDir, () => [mon1], sampler, perf, enabled: false);

            bool lastIndicator = false;
            int indicatorEvents = 0;
            amb.ActiveIndicatorChanged += (active, _) => { lastIndicator = active; indicatorEvents++; };

            // 1. Strict two-step opt-in: disabled by default -> Start refused; enabled without explicit consent -> Start refused!
            Assert(!amb.IsEnabled && !amb.IsCaptureSessionActive, "Ambient Lighting MUST default OFF");
            Assert(!amb.StartCaptureSession(mon1.DeviceName, explicitUserConsent: true).IsCaptureSessionActive && sampler.SampleCallCount == 0,
                "Disabled Ambient Lighting must refuse capture start");

            amb.SetEnabled(true);
            Assert(!amb.StartCaptureSession(mon1.DeviceName, explicitUserConsent: false).IsCaptureSessionActive && sampler.SampleCallCount == 0,
                "Ambient Lighting must refuse start without explicit user consent");

            // 2. Explicit user capture start -> live indicator ON, synthetic frames smoothed & applied to ThemeManager!
            var started = amb.StartCaptureSession(mon1.DeviceName, explicitUserConsent: true);
            Assert(started.IsCaptureSessionActive && lastIndicator && indicatorEvents >= 1,
                "Explicitly started Ambient Lighting must activate capture session and raise active indicator");

            sampler.NextSample = new AmbientFrameSample(true, false, SyntheticAmbientFrameSampler.CreateSolidBgra(32, 18, 220, 60, 75), 32, 18, "OK");
            var s1 = amb.SampleOnce();
            Assert(s1.Status == AmbientLightingStatus.Active && s1.SampleCount == 1 && s1.DerivedPalette is not null,
                "Synthetic crimson frame must produce valid WCAG-checked palette");
            ThemeManager.Instance.ApplyAmbientLightingPalette(s1.DerivedPalette, transitionMs: 0);
            Assert(ThemeManager.Instance.ActiveWholeAppSource == ActiveThemeSource.AmbientLighting,
                "ThemeManager must reflect AmbientLighting as active source when applied");

            // 3. Protected DRM content frame -> MUST skip immediately, release resources & clear palette!
            int releasesBeforeDrm = sampler.ReleaseCallCount;
            sampler.NextSample = new AmbientFrameSample(false, ProtectedContentDetected: true, null, 0, 0, "ProtectedWindowVisibleOnMonitor");
            var drmSnap = amb.SampleOnce();
            Assert(drmSnap.Status == AmbientLightingStatus.ProtectedContentSkipped &&
                   drmSnap.ProtectedSkipCount == 1 &&
                   drmSnap.DerivedPalette is null &&
                   sampler.ReleaseCallCount > releasesBeforeDrm,
                "Protected content must skip sampling, release transient buffer, and clear derived palette");

            // 4. Bounded resource cleanup on Gaming Mode, Fullscreen, Hidden, and Stop!
            sampler.NextSample = new AmbientFrameSample(true, false, SyntheticAmbientFrameSampler.CreateSolidBgra(32, 18, 40, 180, 220), 32, 18, "OK");
            Assert(amb.SampleOnce().Status == AmbientLightingStatus.Active, "Should resume cleanly once protected window is gone");

            int samplesBeforeGaming = sampler.SampleCallCount;
            perf.SetGamingSuppression(true);
            Assert(amb.CurrentStatus == AmbientLightingStatus.PausedGaming && !lastIndicator, "Gaming suppression must pause Ambient Lighting & turn off live indicator");
            amb.SampleOnce();
            Assert(sampler.SampleCallCount == samplesBeforeGaming, "Paused Ambient Lighting must execute ZERO sampler calls");

            perf.SetGamingSuppression(false);
            perf.SetFullscreenSuppression(true);
            Assert(amb.CurrentStatus == AmbientLightingStatus.PausedFullscreen, "Fullscreen suppression must pause Ambient Lighting");
            perf.SetFullscreenSuppression(false);

            amb.SetHostHidden(true);
            Assert(amb.CurrentStatus == AmbientLightingStatus.PausedHidden, "Hidden host must pause Ambient Lighting");
            amb.SetHostHidden(false);

            amb.StopCaptureSession("TestComplete");
            ThemeManager.Instance.ApplyAmbientLightingPalette(null, transitionMs: 0);
            Assert(amb.CurrentStatus == AmbientLightingStatus.Off && !lastIndicator &&
                   ThemeManager.Instance.ActiveWholeAppSource == ActiveThemeSource.SelectedTheme,
                "Stopping Ambient Lighting must clean up and revert ThemeManager to SelectedTheme");

            // 5. DEV.3 Settings UI, Strict OFF defaults, Lazy Hub, Search Index, TR/EN & Command Space routes
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(settingsPath);
            store.Load();
            Assert(!store.Current.EnableGamingMode && !store.Current.EnableDynamicWallpaper && !store.Current.EnableAmbientLighting,
                "All DEV.3 features (Gaming Mode, Dynamic Wallpaper, Ambient Lighting) MUST default OFF");

            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);
            Assert(!hub.HasCreatedGamingMode && !hub.HasCreatedAmbientLighting,
                "GamingMode & AmbientLighting services must remain lazy until accessed or enabled");

            using var hk = new GlobalHotkeyService();
            var settingsWin = new SettingsWindow(store, monSvc, hk, serviceHub: hub);
            Assert(settingsWin.GamingModeStudio is not null && settingsWin.AmbientLightingStudio is not null && settingsWin.WallpaperStudio is not null,
                "SettingsWindow must host GamingModeStudio, AmbientLightingStudio, and WallpaperStudio");

            Assert(settingsWin.FilterSectionsByQuery("gaming mode").Contains("performance"), "Settings search must find gaming mode");
            Assert(settingsWin.FilterSectionsByQuery("oyun modu").Contains("performance"), "Settings search must find oyun modu");
            Assert(settingsWin.FilterSectionsByQuery("dynamic wallpaper").Contains("appearance"), "Settings search must find dynamic wallpaper");
            Assert(settingsWin.FilterSectionsByQuery("ambient lighting").Contains("appearance"), "Settings search must find ambient lighting");
            Assert(settingsWin.FilterSectionsByQuery("ortam aydinlatma").Contains("appearance"), "Settings search must find ortam aydinlatma");

            // TR <-> EN live switch across new DEV.3 studios
            LocalizationService.Instance.Language = "en";
            settingsWin.GamingModeStudio!.Refresh();
            settingsWin.AmbientLightingStudio!.Refresh();
            settingsWin.V3WorkspaceSuite!.Refresh();
            Assert(settingsWin.GamingModeStudio.StatusSummary.Contains("Disabled", StringComparison.OrdinalIgnoreCase), "GamingModeStudio EN status mismatch");
            LocalizationService.Instance.Language = "tr";
            settingsWin.GamingModeStudio.Refresh();
            settingsWin.AmbientLightingStudio.Refresh();
            settingsWin.V3WorkspaceSuite.Refresh();
            Assert(settingsWin.GamingModeStudio.StatusSummary.Contains("Devre dışı", StringComparison.OrdinalIgnoreCase), "GamingModeStudio TR status mismatch");
            settingsWin.Close();

            // Command Space DEV.3 routes
            var indexer = new AppIndexer();
            var search = new SearchEngine(indexer, store);
            Assert(search.Search("> gaming").Items.Any(r => r.Target == "ik4rus://gaming/toggle"), "Command Space > gaming route missing");
            Assert(search.Search("> dynamic wallpaper").Items.Any(r => r.Target == "ik4rus://settings/appearance"), "Command Space > dynamic wallpaper route missing");
            Assert(search.Search("> ambient").Items.Any(r => r.Target == "ik4rus://ambient/stop"), "Command Space > ambient stop route missing");
            Assert(search.Search("> space rollback").Items.Any(r => r.Target == "ik4rus://space/rollback"), "Command Space > space rollback route missing");
            Assert(search.Search("> workspace memory").Items.Any(r => r.Target == "ik4rus://settings/workspaces"), "Command Space > workspace memory route missing");
        }
        finally
        {
            LocalizationService.Instance.Language = "tr";
            ThemeManager.Instance.ApplyAmbientLightingPalette(null, transitionMs: 0);
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0-DEV.4 Helpers ====================

    private sealed class SyntheticWindowTrackerBackend : IWindowTrackerBackend
    {
        public bool SupportsRealDwmThumbnails { get; set; } = true;
        public List<TrackedWindowInfo> Windows { get; } = [];
        public IntPtr ForegroundHwnd { get; set; }
        public int ActivationCount { get; private set; }
        private Action<IntPtr, uint>? _eventCallback;

        public IReadOnlyList<TrackedWindowInfo> EnumerateWindows(
            IReadOnlyList<MonitorInfoModel> monitors,
            IReadOnlyDictionary<IntPtr, (DateTime Utc, long Seq)> mruLookup) => Windows.ToList();

        public IntPtr GetForegroundWindowHandle() => ForegroundHwnd;
        public bool IsWindowAlive(IntPtr hwnd) => Windows.Any(w => w.Hwnd == hwnd);
        public bool TryGetWindowRect(IntPtr hwnd, out int left, out int top, out int width, out int height)
        {
            var w = Windows.FirstOrDefault(x => x.Hwnd == hwnd);
            if (w is null) { left = top = width = height = 0; return false; }
            left = w.Left; top = w.Top; width = w.Width; height = w.Height;
            return true;
        }
        public bool ActivateWindow(IntPtr hwnd) { ActivationCount++; ForegroundHwnd = hwnd; return IsWindowAlive(hwnd); }
        public bool MinimizeWindow(IntPtr hwnd) => IsWindowAlive(hwnd);
        public bool ToggleMaximizeWindow(IntPtr hwnd) => IsWindowAlive(hwnd);
        public bool MoveWindowToMonitor(IntPtr hwnd, MonitorInfoModel targetMonitor) => IsWindowAlive(hwnd);
        public bool RequestCloseWindow(IntPtr hwnd) => IsWindowAlive(hwnd);
        public bool LaunchWithFiles(string executablePath, IReadOnlyList<string> filePaths) => false;
        public void StartEventHook(Action<IntPtr, uint> onWinEvent) => _eventCallback = onWinEvent;
        public void StopEventHook() => _eventCallback = null;
        public void SimulateWindowClosed(IntPtr hwnd)
        {
            Windows.RemoveAll(w => w.Hwnd == hwnd);
            _eventCallback?.Invoke(hwnd, 0x8001); // EVENT_OBJECT_DESTROY
        }
        public void Dispose() => StopEventHook();
    }

    private sealed class SyntheticDwmThumbnailBackend : IDwmThumbnailBackend
    {
        public bool IsSupported { get; set; } = true;
        public bool RefuseRegistration { get; set; }
        public int RegisterCalls { get; private set; }
        public int UnregisterCalls { get; private set; }
        public int UpdateCalls { get; private set; }
        public List<IntPtr> RegisteredSources { get; } = [];
        public HashSet<IntPtr> ActiveHandles { get; } = [];
        private long _nextHandle = 0x5000;

        public bool TryRegister(IntPtr destinationHwnd, IntPtr sourceHwnd, out IntPtr thumbnailHandle, out int hResult)
        {
            RegisterCalls++;
            RegisteredSources.Add(sourceHwnd);
            if (!IsSupported || RefuseRegistration)
            {
                thumbnailHandle = IntPtr.Zero;
                hResult = unchecked((int)0x80070005); // E_ACCESSDENIED
                return false;
            }
            thumbnailHandle = (IntPtr)(++_nextHandle);
            ActiveHandles.Add(thumbnailHandle);
            hResult = 0;
            return true;
        }

        public bool TryUnregister(IntPtr thumbnailHandle)
        {
            UnregisterCalls++;
            ActiveHandles.Remove(thumbnailHandle);
            return true;
        }

        public bool TryQuerySourceSize(IntPtr thumbnailHandle, out DwmPixelSize sourceSize)
        {
            sourceSize = new DwmPixelSize(1600, 900);
            return ActiveHandles.Contains(thumbnailHandle);
        }

        public bool TryUpdateProperties(
            IntPtr thumbnailHandle,
            DwmPixelRect destinationRect,
            DwmPixelRect? sourceCropRect,
            byte opacity,
            bool visible,
            bool sourceClientAreaOnly)
        {
            UpdateCalls++;
            return ActiveHandles.Contains(thumbnailHandle);
        }
    }

    private static T AwaitOnDispatcher<T>(Task<T> task)
    {
        if (task.IsCompleted) return task.GetAwaiter().GetResult();
        var frame = new System.Windows.Threading.DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        return task.GetAwaiter().GetResult();
    }

    private static byte[] RenderFrameworkElementOffscreen(FrameworkElement element, int width, int height)
    {
        element.Width = width;
        element.Height = height;
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(element);
        byte[] buf = new byte[width * height * 4];
        rtb.CopyPixels(buf, width * 4, 0);
        return buf;
    }

    // ==================== V3.0.16: DEV.3 Protected Capture Fail-Closed Verification ====================

    public static void TestV3016ProtectedCaptureFailClosedAndAmbientGuardVerification()
    {
        // 1. Clean normal visible intersecting window -> allowed
        var clearRes = Win32DesktopAmbientSampler.EvaluateProtectedWindowCheck(
            enumSucceeded: true,
            entries:
            [
                new ProtectedWindowProbeEntry(true, false, false, false, true, true, true, 0x00000000)
            ]);
        Assert(!clearRes.ShouldBlockCapture && clearRes.Reason == "Clear",
            "Normal visible window with WDA_NONE must pass clear check");

        // 2. WDA_EXCLUDEFROMCAPTURE (0x11) and WDA_MONITOR (0x01) -> blocked
        var wdaExcl = Win32DesktopAmbientSampler.EvaluateProtectedWindowCheck(
            enumSucceeded: true,
            entries: [new ProtectedWindowProbeEntry(true, false, false, false, true, true, true, 0x00000011)]);
        Assert(wdaExcl.ShouldBlockCapture && wdaExcl.Reason == "ProtectedWindowVisibleOnMonitor",
            "WDA_EXCLUDEFROMCAPTURE must block capture");

        var wdaMon = Win32DesktopAmbientSampler.EvaluateProtectedWindowCheck(
            enumSucceeded: true,
            entries: [new ProtectedWindowProbeEntry(true, false, false, false, true, true, true, 0x00000001)]);
        Assert(wdaMon.ShouldBlockCapture && wdaMon.Reason == "ProtectedWindowVisibleOnMonitor",
            "WDA_MONITOR must block capture");

        // 3. Fail-closed on unverifiable affinity (e.g. elevated/PPL/UIPI access denied) for intersecting window!
        var unverifiedAff = Win32DesktopAmbientSampler.EvaluateProtectedWindowCheck(
            enumSucceeded: true,
            entries: [new ProtectedWindowProbeEntry(true, false, false, false, true, true, AffinityQueried: false, 0)]);
        Assert(unverifiedAff.ShouldBlockCapture && unverifiedAff.Reason == "ProtectedAffinityUnverifiable_FailClosed",
            "Unverifiable display affinity on an intersecting window MUST fail closed");

        // 4. Fail-closed on unverifiable window bounds for visible non-cloaked window!
        var unverifiedBounds = Win32DesktopAmbientSampler.EvaluateProtectedWindowCheck(
            enumSucceeded: true,
            entries: [new ProtectedWindowProbeEntry(true, false, false, false, BoundsQueried: false, false, true, 0)]);
        Assert(unverifiedBounds.ShouldBlockCapture && unverifiedBounds.Reason == "WindowBoundsUnverifiable_FailClosed",
            "Unverifiable bounds on a visible non-cloaked window MUST fail closed");

        // 5. Fail-closed on EnumWindows failure!
        var enumFailed = Win32DesktopAmbientSampler.EvaluateProtectedWindowCheck(enumSucceeded: false, entries: []);
        Assert(enumFailed.ShouldBlockCapture && enumFailed.Reason == "WindowEnumerationFailed_FailClosed",
            "EnumWindows failure MUST fail closed");

        // 6. Ignored windows (cloaked, minimized, off-monitor, own shell chrome) must NOT trigger false positive blocks
        var ignoredEntries = Win32DesktopAmbientSampler.EvaluateProtectedWindowCheck(
            enumSucceeded: true,
            entries:
            [
                new ProtectedWindowProbeEntry(true, false, IsCloaked: true, false, false, true, false, 0x11),
                new ProtectedWindowProbeEntry(true, IsMinimized: true, false, false, false, true, false, 0x11),
                new ProtectedWindowProbeEntry(true, false, false, false, true, IntersectsTargetRect: false, false, 0x11),
                new ProtectedWindowProbeEntry(true, false, false, IsOwnProcessOrShellChrome: true, true, true, false, 0x11)
            ]);
        Assert(!ignoredEntries.ShouldBlockCapture, "Cloaked/minimized/off-monitor/shell windows must not trigger false positive blocks");

        // 7. AmbientLightingService propagates fail-closed reason and releases transient buffer
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_fc_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var mon1 = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "Primary", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
            var sampler = new SyntheticAmbientFrameSampler();
            using var amb = new AmbientLightingService(tempDir, () => [mon1], sampler, enabled: true);
            amb.StartCaptureSession(mon1.DeviceName, explicitUserConsent: true);
            sampler.NextSample = new AmbientFrameSample(false, ProtectedContentDetected: true, null, 0, 0, "ProtectedAffinityUnverifiable_FailClosed");
            var snap = amb.SampleOnce();
            Assert(snap.Status == AmbientLightingStatus.ProtectedContentSkipped &&
                   snap.Reason == "ProtectedAffinityUnverifiable_FailClosed" &&
                   snap.DerivedPalette is null &&
                   sampler.ReleaseCallCount > 0,
                "AmbientLightingService must honor fail-closed sample, clear palette, and release buffer");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.17: Module #7 Window Peek (Focusless DWM, Protected Block, Cleanup & Offscreen Render) ====================

    public static void TestV3017WindowPeekFocuslessDwmProtectedBlockCleanupAndOffscreenRender(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_peek_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var monPrimary = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "Primary 1080p", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
            var monLeftPortrait = new MonitorInfoModel(IntPtr.Zero, 2, @"\\.\DISPLAY2", "Left Portrait 150%", false, -1080, 0, 1080, 1920, -1080, 0, 1080, 1860, 144, 144);
            var activeMonitors = new List<MonitorInfoModel> { monPrimary, monLeftPortrait };

            var trackerBackend = new SyntheticWindowTrackerBackend();
            IntPtr hwndCode = (IntPtr)0x1001;
            IntPtr hwndDrm = (IntPtr)0x1002;
            IntPtr hwndNotes = (IntPtr)0x1003;

            trackerBackend.Windows.AddRange(
            [
                new TrackedWindowInfo(hwndCode, 101, "Code", @"C:\Apps\Code.exe", "Chrome_WidgetWin_1", "Program.cs — VS Code",
                    monPrimary.DeviceName, "M1 · Primary", 0, TrackedWindowState.Normal, true, IsProtectedContent: false, 100, 100, 1200, 800, DateTime.UtcNow, 30),
                new TrackedWindowInfo(hwndDrm, 102, "ProtectedPlayer", @"C:\Apps\Player.exe", "PlayerWnd", "Protected Stream (DRM)",
                    monPrimary.DeviceName, "M1 · Primary", 0, TrackedWindowState.Normal, false, IsProtectedContent: true, 200, 120, 1280, 720, DateTime.UtcNow, 20),
                new TrackedWindowInfo(hwndNotes, 103, "Notes", @"C:\Apps\Notes.exe", "NotesWnd", "Architecture Notes",
                    monLeftPortrait.DeviceName, "M2 · Portrait", 1, TrackedWindowState.Minimized, false, IsProtectedContent: false, -980, 80, 900, 1200, DateTime.UtcNow, 10)
            ]);
            trackerBackend.ForegroundHwnd = hwndCode;

            var monSvc = new MonitorService();
            using var tracker = new WindowTrackerService(monSvc, trackerBackend);
            using var perf = new PerformanceService();
            using var peek = new WindowPeekService(tempDir, tracker, () => activeMonitors, perf, enabled: false);

            var dwmBackend = new SyntheticDwmThumbnailBackend();
            using var overlay = new WindowPeekOverlayWindow(dwmBackend);
            IntPtr fakeDestHwnd = (IntPtr)0x9001;

            // 1. Strict opt-in OFF default + non-activating window properties
            Assert(!peek.IsEnabled && peek.CurrentStatus == WindowPeekStatus.Off, "Window Peek MUST default OFF");
            Assert(!overlay.ShowActivated && !overlay.Focusable && !overlay.IsHitTestVisible,
                "WindowPeekOverlayWindow MUST be focusless, non-activating, and non-stealing");
            var offSnap = peek.RequestHoverPeek(hwndCode, 600, 1000, nowMs: 1000);
            Assert(!offSnap.IsOverlayVisible && dwmBackend.RegisterCalls == 0, "Disabled Window Peek must refuse hover peek");

            // 2. Enable & explicit hover dwell gating (260ms default)
            peek.SetEnabled(true);
            var hoverPending = peek.RequestHoverPeek(hwndCode, 600, 1000, nowMs: 2000);
            Assert(hoverPending.Status == WindowPeekStatus.PendingHover && !hoverPending.IsOverlayVisible,
                "Hover before dwell threshold must stay PendingHover");

            var stillPending = peek.TickHover(nowMs: 2200);
            Assert(stillPending.Status == WindowPeekStatus.PendingHover, "Hover at 200ms (< 260ms) must not activate prematurely");

            var liveSnap = peek.TickHover(nowMs: 2300);
            Assert(liveSnap.Status == WindowPeekStatus.ActiveLiveDwm && liveSnap.IsDwmLivePermitted && liveSnap.TargetWindow?.Hwnd == hwndCode,
                "Hover after dwell must activate live DWM peek");
            Assert(trackerBackend.ActivationCount == 0, "Window Peek MUST NEVER activate or steal focus from any window");

            overlay.ApplySnapshot(liveSnap, peek.GetConfig(), showWindowOnDesktop: false, overrideDestinationHwnd: fakeDestHwnd);
            Assert(overlay.IsLiveDwmBound && overlay.BoundSourceHwnd == hwndCode && dwmBackend.ActiveHandles.Count == 1,
                "Permitted window must bind single DwmThumbnailSession cleanly");

            // 3. Protected/DRM window MUST NEVER register DWM thumbnail — unbinds previous and shows honest blocked card!
            var drmSnap = peek.ShowExplicitPeek(hwndDrm, 640, 1000, WindowPeekTriggerKind.KeyboardShortcut);
            Assert(drmSnap.Status == WindowPeekStatus.ProtectedBlocked && !drmSnap.IsDwmLivePermitted && drmSnap.IsOverlayVisible,
                "Protected/DRM window must transition to ProtectedBlocked");
            overlay.ApplySnapshot(drmSnap, peek.GetConfig(), showWindowOnDesktop: false, overrideDestinationHwnd: fakeDestHwnd);
            Assert(!overlay.IsLiveDwmBound && dwmBackend.ActiveHandles.Count == 0 &&
                   !dwmBackend.RegisteredSources.Contains(hwndDrm) && overlay.IsProtectedCardVisible,
                "Protected/DRM window MUST NEVER call DwmRegisterThumbnail and must show honest blocked card");

            // 4. Keyboard cycle across windows + DPI-safe clamping on negative-origin 150%-DPI portrait monitor
            var cycled = peek.CyclePeek(1, anchorScreenX: -20, anchorScreenY: 30);
            Assert(cycled.TargetWindow?.Hwnd == hwndNotes && cycled.Status == WindowPeekStatus.ActiveLiveDwm && cycled.Placement.HasValue,
                "CyclePeek must advance cleanly to next tracked window");
            var place = cycled.Placement!.Value;
            Assert(place.MonitorDevice == monLeftPortrait.DeviceName &&
                   place.LeftDip >= monLeftPortrait.WorkDipLeft &&
                   place.LeftDip + place.WidthDip <= monLeftPortrait.WorkDipLeft + monLeftPortrait.WorkDipWidth &&
                   place.TopDip >= monLeftPortrait.WorkDipTop &&
                   place.TopDip + place.HeightDip <= monLeftPortrait.WorkDipTop + monLeftPortrait.WorkDipHeight,
                $"Window Peek placement must stay clamped inside negative-origin 150% DPI monitor (got {place})");

            // 5. Offscreen Dark (Pistachio) & Light (Porcelain) RenderTargetBitmap verification
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            overlay.ApplySnapshot(drmSnap, peek.GetConfig(), showWindowOnDesktop: false, overrideDestinationHwnd: fakeDestHwnd);
            byte[] darkPixels = RenderFrameworkElementOffscreen((FrameworkElement)overlay.Content, 360, 224);

            ThemeManager.Instance.SelectTheme("porcelain", persist: false, transitionMs: 0);
            overlay.ApplySnapshot(drmSnap, peek.GetConfig(), showWindowOnDesktop: false, overrideDestinationHwnd: fakeDestHwnd);
            byte[] lightPixels = RenderFrameworkElementOffscreen((FrameworkElement)overlay.Content, 360, 224);
            Assert(darkPixels.Any(b => b != 0) && lightPixels.Any(b => b != 0) && !darkPixels.SequenceEqual(lightPixels),
                "WindowPeekOverlayWindow must render distinct non-blank Dark and Light theme frames");

            // 6. Cleanup on Gaming Mode, Fullscreen, Target Close, and Monitor Disconnect
            var codeAgain = peek.ShowExplicitPeek(hwndCode, 600, 1000);
            overlay.ApplySnapshot(codeAgain, peek.GetConfig(), showWindowOnDesktop: false, overrideDestinationHwnd: fakeDestHwnd);
            Assert(overlay.IsLiveDwmBound, "Expected active DWM binding before Gaming suppression");

            perf.SetGamingSuppression(true);
            Assert(peek.CurrentStatus == WindowPeekStatus.SuppressedGaming && !peek.IsOverlayVisible,
                "Gaming Mode must suppress active Window Peek immediately");
            overlay.ApplySnapshot(peek.GetSnapshot(), peek.GetConfig(), showWindowOnDesktop: false);
            Assert(!overlay.IsLiveDwmBound && dwmBackend.ActiveHandles.Count == 0,
                "Gaming suppression must unbind DWM thumbnail handle cleanly");
            perf.SetGamingSuppression(false);

            perf.SetFullscreenSuppression(true);
            Assert(peek.CurrentStatus == WindowPeekStatus.SuppressedFullscreen, "Fullscreen must suppress Window Peek");
            perf.SetFullscreenSuppression(false);

            // Target close cleanup
            var notesSnap = peek.ShowExplicitPeek(hwndNotes, -500, 900);
            Assert(notesSnap.IsOverlayVisible, "Expected notes peek active before close test");
            trackerBackend.SimulateWindowClosed(hwndNotes);
            Assert(!peek.IsOverlayVisible, "Closing peeked target window must dismiss Window Peek immediately");

            // Monitor disconnect cleanup
            var onPortrait = peek.ShowExplicitPeek(hwndCode, -500, 900);
            Assert(onPortrait.Placement?.MonitorDevice == monLeftPortrait.DeviceName, "Expected placement on secondary monitor");
            activeMonitors.Remove(monLeftPortrait);
            peek.HandleMonitorTopologyChanged(activeMonitors);
            Assert(!peek.IsOverlayVisible, "Disconnecting the monitor hosting active peek must dismiss cleanly");

            // DWM unavailable -> honest card, zero fallback capture
            dwmBackend.RefuseRegistration = true;
            var codeLive = peek.ShowExplicitPeek(hwndCode, 600, 1000);
            overlay.ApplySnapshot(codeLive, peek.GetConfig(), showWindowOnDesktop: false, overrideDestinationHwnd: fakeDestHwnd);
            Assert(!overlay.IsLiveDwmBound && overlay.IsProtectedCardVisible,
                "Refused DWM registration must display honest unavailable notice with zero fallback capture");
        }
        finally
        {
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.18: Module #12 Universal Preview (Safe Formats, Explorer Guard, Cancellation & DPI) ====================

    public static void TestV3018UniversalPreviewFormatsSafetyGuardsCancellationAndDpiRender(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_uprev_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. V2 Explorer Space Guard strengthened verification (never consume Space in rename/search/text/non-Explorer)
            Assert(ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "DirectUIHWND", false, false),
                "Normal Explorer file selection must allow Space preview");
            Assert(!ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "Edit", false, false),
                "Explorer rename Edit box must NEVER trigger Space preview");
            Assert(!ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "AutoSuggestBox", false, false),
                "Explorer AutoSuggestBox search must NEVER trigger Space preview");
            Assert(!ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "DirectUIHWND", caretBlinking: true, false),
                "Blinking text caret must NEVER trigger Space preview");
            Assert(!ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "DirectUIHWND", false, anyModifierPressed: true),
                "Modifier + Space must NEVER trigger Space preview");
            Assert(!ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("Notepad", "Edit", false, false),
                "Non-Explorer foreground app must NEVER trigger Space preview");

            using var monitor = new ExplorerQuickPreviewMonitor();
            Assert(!monitor.IsHookActive, "Disabled ExplorerQuickPreviewMonitor must hold ZERO keyboard hooks");

            // 2. Create synthetic local fixtures (image, oversized image, CSV, TSV, ZIP w/ traversal entry, HTML/SVG/XXE XML, WAV, MP4, blocked exe, binary)
            string csvPath = Path.Combine(tempDir, "metrics.csv");
            File.WriteAllText(csvPath, "Name,Score,Note\n\"Alpha, One\",98,Pass\nBeta,87,OK\n");

            string tsvPath = Path.Combine(tempDir, "items.tsv");
            File.WriteAllText(tsvPath, "ColA\tColB\n10\t20\n");

            string zipPath = Path.Combine(tempDir, "bundle.zip");
            using (var zfs = new FileStream(zipPath, FileMode.Create))
            using (var za = new ZipArchive(zfs, ZipArchiveMode.Create))
            {
                using (var sw = new StreamWriter(za.CreateEntry("docs/readme.txt").Open())) sw.Write("hello");
                using (var sw = new StreamWriter(za.CreateEntry("../escape.txt").Open())) sw.Write("bad");
            }

            string htmlPath = Path.Combine(tempDir, "page.html");
            File.WriteAllText(htmlPath, "<html><body><script>alert('never')</script><p>Static</p></body></html>");

            string svgPath = Path.Combine(tempDir, "icon.svg");
            File.WriteAllText(svgPath, "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>evil()</script><circle r=\"10\"/></svg>");

            string xxeXmlPath = Path.Combine(tempDir, "xxe.xml");
            File.WriteAllText(xxeXmlPath, "<?xml version=\"1.0\"?><!DOCTYPE foo [<!ENTITY ext SYSTEM \"http://127.0.0.1/secret\">]><root>&ext;</root>");

            // Synthetic 3000x2000 PNG to prove bounded decode (<= 2048px, <= 16 MiB, zero file lock!)
            string bigImgPath = Path.Combine(tempDir, "big_synthetic.png");
            {
                var wb = new WriteableBitmap(3000, 2000, 96, 96, PixelFormats.Bgra32, null);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(wb));
                using var fs = File.Create(bigImgPath);
                enc.Save(fs);
            }

            // Synthetic 1-second silent PCM WAV header (44 bytes header + 8000 bytes silence)
            string wavPath = Path.Combine(tempDir, "tone.wav");
            {
                using var bw = new BinaryWriter(File.Create(wavPath));
                int dataLen = 8000;
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataLen);
                bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                bw.Write(16); // PCM chunk
                bw.Write((ushort)1); // PCM
                bw.Write((ushort)1); // Mono
                bw.Write(8000u); // 8kHz
                bw.Write(8000u); // ByteRate
                bw.Write((ushort)1); // BlockAlign
                bw.Write((ushort)8); // BitsPerSample
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataLen);
                bw.Write(new byte[dataLen]);
            }

            // Synthetic ISO BMFF MP4 header
            string mp4Path = Path.Combine(tempDir, "clip.mp4");
            File.WriteAllBytes(mp4Path, [0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m', 0, 0, 0, 0, (byte)'m', (byte)'p', (byte)'4', (byte)'2', 0, 0, 0, 0]);

            // Blocked executable & macro files
            string exePath = Path.Combine(tempDir, "installer.exe");
            File.WriteAllBytes(exePath, [0x4D, 0x5A, 0x90, 0x00]);
            string docmPath = Path.Combine(tempDir, "macro.docm");
            File.WriteAllBytes(docmPath, [0x50, 0x4B, 0x03, 0x04]);

            // Binary masquerading as .txt + unknown extension
            string binTxtPath = Path.Combine(tempDir, "fake_text.txt");
            File.WriteAllBytes(binTxtPath, [0x01, 0x00, 0x02, 0x00, 0xFF, 0xFE]);
            string unknownPath = Path.Combine(tempDir, "mystery.qzx");
            File.WriteAllBytes(unknownPath, [0xDE, 0xAD, 0xBE, 0xEF]);

            // 3. Load & assert every format safely
            var csvRes = QuickPreviewLoader.LoadAsync(csvPath).GetAwaiter().GetResult();
            Assert(csvRes.Kind == PreviewContentKind.Table && csvRes.TableRowCount == 3 && csvRes.TableColumnCount == 3 &&
                   csvRes.TextBody!.Contains("Alpha, One", StringComparison.Ordinal),
                "CSV must load cleanly as bounded Table with RFC-4180 quote handling");

            var tsvRes = QuickPreviewLoader.LoadAsync(tsvPath).GetAwaiter().GetResult();
            Assert(tsvRes.Kind == PreviewContentKind.Table && tsvRes.TableRowCount == 2 && tsvRes.TableColumnCount == 2,
                "TSV must load cleanly as bounded Table");

            var zipRes = QuickPreviewLoader.LoadAsync(zipPath).GetAwaiter().GetResult();
            Assert(zipRes.Kind == PreviewContentKind.Archive && zipRes.ArchiveEntryCount == 2 &&
                   zipRes.ArchiveHasSuspiciousPaths && !File.Exists(Path.Combine(tempDir, "escape.txt")) &&
                   !Directory.Exists(Path.Combine(tempDir, "docs")),
                "ZIP preview must inspect read-only, flag path traversal, and extract ZERO files");

            var htmlRes = QuickPreviewLoader.LoadAsync(htmlPath).GetAwaiter().GetResult();
            Assert(htmlRes.Kind == PreviewContentKind.SourceCode && htmlRes.TextBody!.Contains("<script>", StringComparison.Ordinal),
                "HTML must load strictly as inert plain source text (zero active HTML/JS execution)");

            var svgRes = QuickPreviewLoader.LoadAsync(svgPath).GetAwaiter().GetResult();
            Assert(svgRes.Kind == PreviewContentKind.SourceCode, "SVG must load strictly as inert source text");

            var xxeRes = QuickPreviewLoader.LoadAsync(xxeXmlPath).GetAwaiter().GetResult();
            Assert(xxeRes.Kind == PreviewContentKind.SourceCode && xxeRes.ErrorMessage is null,
                "XML with DTD/XXE must never resolve external entities and must degrade safely to raw source");

            var imgRes = QuickPreviewLoader.LoadAsync(bigImgPath).GetAwaiter().GetResult();
            Assert(imgRes.Kind == PreviewContentKind.Image && imgRes.Image is not null &&
                   imgRes.ImagePixelWidth == 3000 && imgRes.ImagePixelHeight == 2000 &&
                   imgRes.DecodedPixelWidth <= QuickPreviewLoader.MaxImageDecodeEdgePx &&
                   (long)imgRes.DecodedPixelWidth * imgRes.DecodedPixelHeight * 4L <= QuickPreviewLoader.MaxImageDecodedBytesBudget,
                "Oversized image must decode within <= 2048px and <= 16 MiB budget");
            // Prove zero file lock on image after decode
            using (var lockCheck = new FileStream(bigImgPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }

            var wavRes = QuickPreviewLoader.LoadAsync(wavPath).GetAwaiter().GetResult();
            Assert(wavRes.Kind == PreviewContentKind.Audio && wavRes.MediaSummary!.Contains("8000 Hz", StringComparison.Ordinal),
                "WAV must extract safe local header metadata without playback");

            var mp4Res = QuickPreviewLoader.LoadAsync(mp4Path).GetAwaiter().GetResult();
            Assert(mp4Res.Kind == PreviewContentKind.Video && mp4Res.MediaSummary!.Contains("isom", StringComparison.Ordinal),
                "MP4 must extract safe local ftyp metadata without playback");

            var exeRes = QuickPreviewLoader.LoadAsync(exePath).GetAwaiter().GetResult();
            var docmRes = QuickPreviewLoader.LoadAsync(docmPath).GetAwaiter().GetResult();
            Assert(exeRes.Kind == PreviewContentKind.Unsupported && exeRes.IsExecutableBlocked &&
                   docmRes.Kind == PreviewContentKind.Unsupported && docmRes.IsExecutableBlocked,
                "Executables & macro-enabled files must be blocked strictly");

            var binTxtRes = QuickPreviewLoader.LoadAsync(binTxtPath).GetAwaiter().GetResult();
            Assert(binTxtRes.Kind == PreviewContentKind.Unsupported, "Binary NUL-byte .txt must degrade gracefully to Unsupported");

            var unkRes = QuickPreviewLoader.LoadAsync(unknownPath).GetAwaiter().GetResult();
            Assert(unkRes.Kind == PreviewContentKind.Unsupported && unkRes.ErrorMessage is null,
                "Unknown format must render graceful Unsupported metadata card");

            // Network/UNC strictly blocked!
            var uncRes = QuickPreviewLoader.LoadAsync(@"\\server\share\secret.txt").GetAwaiter().GetResult();
            var httpRes = QuickPreviewLoader.LoadAsync("https://example.com/payload.png").GetAwaiter().GetResult();
            Assert(uncRes.IsNetworkPathBlocked && httpRes.IsNetworkPathBlocked,
                "UNC and HTTP/HTTPS paths MUST be strictly blocked without network fetch");

            // Async cancellation honored cleanly
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                bool canceled = false;
                try { QuickPreviewLoader.LoadAsync(csvPath, cts.Token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { canceled = true; }
                Assert(canceled, "Cancelled LoadAsync must honor CancellationToken");
            }

            // 4. QuickPreviewWindow UI checks: ZERO autoplay on media, blocked exe disables OpenDefault, DPI-safe positioning, cleanup & offscreen render
            var monSvc = new MonitorService();
            var win = new QuickPreviewWindow(monSvc);
            try
            {
                win.RenderResult(wavRes);
                Assert(!win.IsMediaPlaying, "Media preview MUST NEVER auto-play on load");

                win.RenderResult(exeRes);
                Assert(!win.IsOpenDefaultEnabled, "Blocked executable preview MUST disable Open Default button");

                win.RenderResult(csvRes);
                Assert(win.HasActivePreviewText && win.IsOpenDefaultEnabled, "CSV preview must render text and permit Open Default");

                var smallPortrait = new MonitorInfoModel(IntPtr.Zero, 2, @"\\.\DISPLAY2", "Small 150%", false, -1080, 0, 1080, 1920, -1080, 0, 1080, 1860, 144, 144);
                win.PositionOnMonitorDpiSafe(smallPortrait);
                Assert(win.Width <= smallPortrait.WorkDipWidth && win.Left >= smallPortrait.WorkDipLeft,
                    "QuickPreviewWindow DPI-safe positioning must clamp within narrow high-DPI portrait monitor");

                // Offscreen dark & light render verification
                ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
                byte[] darkBytes = RenderFrameworkElementOffscreen((FrameworkElement)win.Content, 780, 580);
                ThemeManager.Instance.SelectTheme("porcelain", persist: false, transitionMs: 0);
                byte[] lightBytes = RenderFrameworkElementOffscreen((FrameworkElement)win.Content, 780, 580);
                Assert(darkBytes.Any(b => b != 0) && lightBytes.Any(b => b != 0) && !darkBytes.SequenceEqual(lightBytes),
                    "QuickPreviewWindow must render distinct non-blank Dark and Light frames");

                win.ClosePreview();
                Assert(!win.HasActivePreviewImage && !win.HasActivePreviewText && !win.IsPreviewOpen,
                    "ClosePreview must release image/text resources cleanly");
            }
            finally
            {
                win.Close();
            }
        }
        finally
        {
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.19: Module #11 Smart Folders (Security Guards, Preview, Approval & TOCTOU Revalidation) ====================

    public static void TestV3019SmartFoldersSecurityPathGuardsPreviewApprovalAndRevalidation()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), "ik4rus_v3_sf1_" + Guid.NewGuid().ToString("N"));
        string dataDir = Path.Combine(tempBase, "data");
        string sandboxRoot = Path.Combine(tempBase, "authorized_folder");
        string outsideDir = Path.Combine(tempBase, "outside_folder");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(sandboxRoot);
        Directory.CreateDirectory(outsideDir);

        try
        {
            using var sf = new SmartFoldersService(dataDir, enabled: false);

            // 1. Strict opt-in OFF default & EMPTY authorized roots (NEVER auto-scans Downloads/private folders!)
            Assert(!sf.IsEnabled && sf.GetConfig().AuthorizedRoots.Count == 0 && sf.GetConfig().PreviewOnlyDefault,
                "Smart Folders MUST default OFF with empty AuthorizedRoots and PreviewOnlyDefault=true");

            // 2. Path Guard security blocks (UNC, drive root, traversal, reserved names, prefix escape, self-move)
            Assert(!SmartFolderPathGuard.ValidateAuthorizedRoot(@"\\server\share\docs").Valid, "UNC root must be blocked");
            Assert(!SmartFolderPathGuard.ValidateAuthorizedRoot(@"C:\").Valid, "Drive root must be blocked");
            Assert(!SmartFolderPathGuard.ValidateTargetSubfolder(@"..\outside").Valid, "Traversal subfolder must be blocked");
            Assert(!SmartFolderPathGuard.ValidateTargetSubfolder(@"C:\Windows\Temp").Valid, "Rooted subfolder must be blocked");
            Assert(!SmartFolderPathGuard.ValidateTargetSubfolder("CON").Valid, "Reserved device name CON must be blocked");
            Assert(!SmartFolderPathGuard.ValidateTargetSubfolder("NUL.txt").Valid, "Reserved device name NUL must be blocked");
            Assert(!SmartFolderPathGuard.ValidateTargetSubfolder("bad. ").Valid, "Trailing space/dot subfolder must be blocked");
            Assert(!SmartFolderPathGuard.IsStrictlyWithinRoot(sandboxRoot + "Evil\\a.png", sandboxRoot),
                "Sibling prefix folder must NEVER pass root-containment check");
            Assert(!SmartFolderPathGuard.ValidateMoveEndpoints(sandboxRoot, Path.Combine(sandboxRoot, "a.png"), Path.Combine(sandboxRoot, "a.png")).Valid,
                "Self-move must be blocked");

            // Rule upsert rejects traversal subfolder
            Assert(!sf.UpsertRule(new SmartFolderRule { Name = "Evil", TargetSubfolder = @"..\outside", Extensions = [".png"] }).Saved,
                "UpsertRule must reject traversal target subfolder");

            // Unauthorized root rejected
            var unauthPlan = sf.BuildPreviewPlanAsync(sandboxRoot).GetAwaiter().GetResult();
            Assert(unauthPlan.Summary == "RootNotAuthorized" && unauthPlan.Items.Count == 0,
                "Unauthorized folder must not be scanned");

            // Authorize ONLY our isolated synthetic temp folder & enable module
            var (added, _) = sf.AddAuthorizedRoot(sandboxRoot);
            Assert(added, "Valid local temp fixture root must be accepted");
            sf.SetEnabled(true);

            // 3. Populate controlled synthetic fixture files
            string imgFile = Path.Combine(sandboxRoot, "photo.png");
            string pdfFile = Path.Combine(sandboxRoot, "invoice.pdf");
            string raceModifyFile = Path.Combine(sandboxRoot, "mutable.txt");
            string raceCollideFile = Path.Combine(sandboxRoot, "collide_later.txt");
            string existingCollisionFile = Path.Combine(sandboxRoot, "already.pdf");
            string tempDlFile = Path.Combine(sandboxRoot, "movie.mp4.crdownload");
            string unmatchedFile = Path.Combine(sandboxRoot, "notes.unknownext");
            string hiddenFile = Path.Combine(sandboxRoot, "secret_hidden.txt");

            byte[] imgBytes = [1, 2, 3, 4, 5, 6, 7, 8];
            byte[] pdfBytes = Encoding.UTF8.GetBytes("%PDF-1.4 synthetic invoice");
            File.WriteAllBytes(imgFile, imgBytes);
            File.WriteAllBytes(pdfFile, pdfBytes);
            File.WriteAllText(raceModifyFile, "original-v1");
            File.WriteAllText(raceCollideFile, "fresh-doc");
            File.WriteAllText(existingCollisionFile, "new-copy");
            File.WriteAllText(tempDlFile, "in-progress-download");
            File.WriteAllText(unmatchedFile, "keep-in-place");
            File.WriteAllText(hiddenFile, "hidden-data");
            File.SetAttributes(hiddenFile, FileAttributes.Hidden);

            // Pre-create collision target in Documents\already.pdf
            string docsDir = Path.Combine(sandboxRoot, "Documents");
            Directory.CreateDirectory(docsDir);
            string existingDest = Path.Combine(docsDir, "already.pdf");
            File.WriteAllText(existingDest, "EXISTING-PRECIOUS-DATA");

            // Optional junction/reparse point defense test inside sandboxRoot (using NTFS junction if permitted)
            string junctionPath = Path.Combine(sandboxRoot, "JunctionTarget");
            bool junctionCreated = false;
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionPath}\" \"{outsideDir}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using var p = System.Diagnostics.Process.Start(psi);
                p?.WaitForExit(3000);
                junctionCreated = Directory.Exists(junctionPath) && SmartFolderPathGuard.IsReparsePointOrSymlink(junctionPath);
            }
            catch { }

            if (junctionCreated)
            {
                Assert(!SmartFolderPathGuard.ValidateMoveEndpoints(sandboxRoot, imgFile, Path.Combine(junctionPath, "photo.png")).Valid,
                    "Move into an NTFS junction/reparse target MUST be blocked!");
            }

            // 4. Dry-run preview moves ZERO files and classifies honestly
            var plan = sf.BuildPreviewPlanAsync(sandboxRoot).GetAwaiter().GetResult();
            Assert(File.Exists(imgFile) && File.Exists(pdfFile), "Preview MUST NOT move any files");
            Assert(plan.Items.Any(i => i.FileName == "photo.png" && i.Status == SmartFolderPlanItemStatus.Ready && i.CategorySubfolder == "Images"),
                "photo.png must be planned for Images");
            Assert(plan.Items.Any(i => i.FileName == "invoice.pdf" && i.Status == SmartFolderPlanItemStatus.Ready && i.CategorySubfolder == "Documents"),
                "invoice.pdf must be planned for Documents");
            Assert(plan.Items.Any(i => i.FileName == "already.pdf" && i.Status == SmartFolderPlanItemStatus.SkippedCollision),
                "Existing destination collision must be skipped safely");
            Assert(plan.Items.Any(i => i.FileName == "movie.mp4.crdownload" && i.Status == SmartFolderPlanItemStatus.SkippedTempOrSystem),
                "In-progress .crdownload must be skipped to avoid misclassification");
            Assert(plan.Items.Any(i => i.FileName == "secret_hidden.txt" && i.Status == SmartFolderPlanItemStatus.SkippedHiddenOrSystem),
                "Hidden file must be skipped by default");
            Assert(plan.Items.Any(i => i.FileName == "notes.unknownext" && i.Status == SmartFolderPlanItemStatus.SkippedNoRule),
                "Unmatched extension must be skipped");

            // 5. Commit without explicit approval token MUST be refused!
            var noTokenRes = sf.ExecuteApprovedPlanAsync(plan, approvalToken: null).GetAwaiter().GetResult();
            Assert(!noTokenRes.Accepted && noTokenRes.MovedCount == 0, "Commit without approval token must be refused");

            // 6. Simulate TOCTOU races right BEFORE approved commit!
            File.WriteAllText(raceModifyFile, "tampered-after-preview-plan!!");
            string destCollideLater = Path.Combine(docsDir, "collide_later.txt");
            File.WriteAllText(destCollideLater, "APPEARED-BEFORE-COMMIT");

            var token = sf.IssueApprovalToken(plan);
            var commitRes = sf.ExecuteApprovedPlanAsync(plan, token).GetAwaiter().GetResult();
            Assert(commitRes.Accepted && commitRes.MovedCount == 2 && commitRes.FailedOrRefusedCount == 2,
                $"Expected partial commit (2 moved, 2 TOCTOU-refused), got moved={commitRes.MovedCount} failed={commitRes.FailedOrRefusedCount}");

            // Replay of same token MUST be rejected!
            var replayRes = sf.ExecuteApprovedPlanAsync(plan, token).GetAwaiter().GetResult();
            Assert(!replayRes.Accepted && replayRes.Message == "ApprovalTokenAlreadyConsumed",
                "Replaying a consumed approval token MUST be rejected");

            // Verify exact data preservation and ZERO overwrite/deletion!
            string movedImg = Path.Combine(sandboxRoot, "Images", "photo.png");
            string movedPdf = Path.Combine(sandboxRoot, "Documents", "invoice.pdf");
            Assert(File.Exists(movedImg) && File.ReadAllBytes(movedImg).SequenceEqual(imgBytes), "Moved image must preserve exact bytes");
            Assert(File.Exists(movedPdf) && File.ReadAllBytes(movedPdf).SequenceEqual(pdfBytes), "Moved PDF must preserve exact bytes");
            Assert(File.Exists(raceModifyFile) && File.ReadAllText(raceModifyFile) == "tampered-after-preview-plan!!",
                "Modified-since-plan file must stay untouched at source");
            Assert(File.Exists(raceCollideFile) && File.ReadAllText(destCollideLater) == "APPEARED-BEFORE-COMMIT",
                "Late-colliding destination must NEVER be overwritten");
            Assert(File.ReadAllText(existingDest) == "EXISTING-PRECIOUS-DATA",
                "Pre-existing destination file must NEVER be overwritten");
            Assert(File.Exists(tempDlFile) && File.Exists(unmatchedFile), "Skipped files must remain untouched");
        }
        finally
        {
            try
            {
                string hiddenPath = Path.Combine(sandboxRoot, "secret_hidden.txt");
                if (File.Exists(hiddenPath)) File.SetAttributes(hiddenPath, FileAttributes.Normal);
            }
            catch { }
            try
            {
                string junc = Path.Combine(sandboxRoot, "JunctionTarget");
                if (Directory.Exists(junc)) Directory.Delete(junc, recursive: false);
            }
            catch { }
            if (Directory.Exists(tempBase)) Directory.Delete(tempBase, recursive: true);
        }
    }

    // ==================== V3.0.20: Module #11 Smart Folders (Durable Conflict-Aware Undo & Opt-In Preview-Only Watching) ====================

    public static void TestV3020SmartFoldersDurableUndoConflictsWatchingAndPersistence()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), "ik4rus_v3_sf2_" + Guid.NewGuid().ToString("N"));
        string dataDir = Path.Combine(tempBase, "data");
        string sandboxRoot = Path.Combine(tempBase, "watched_root");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(sandboxRoot);

        try
        {
            string f1 = Path.Combine(sandboxRoot, "a.png");
            string f2 = Path.Combine(sandboxRoot, "b.pdf");
            string f3 = Path.Combine(sandboxRoot, "c.zip");
            File.WriteAllText(f1, "payload-A");
            File.WriteAllText(f2, "payload-B");
            File.WriteAllText(f3, "payload-C");

            string batchId;
            using (var sf1 = new SmartFoldersService(dataDir, enabled: true))
            {
                Assert(sf1.AddAuthorizedRoot(sandboxRoot).Added, "Must authorize temp fixture root");
                var plan = sf1.BuildPreviewPlanAsync(sandboxRoot).GetAwaiter().GetResult();
                Assert(plan.ReadyCount == 3, $"Expected 3 ready files, got {plan.ReadyCount}");
                var tok = sf1.IssueApprovalToken(plan);
                var commit = sf1.ExecuteApprovedPlanAsync(plan, tok).GetAwaiter().GetResult();
                Assert(commit.Accepted && commit.MovedCount == 3 && !string.IsNullOrEmpty(commit.BatchId),
                    "Expected 3 files committed cleanly");
                batchId = commit.BatchId!;
            }

            // Reload fresh SmartFoldersService instance -> verify durable undo journal survived restart!
            using var sf2 = new SmartFoldersService(dataDir, enabled: true);
            Assert(sf2.GetJournalBatches().Any(b => b.BatchId == batchId && b.Entries.Count == 3),
                "Durable journal batch must reload cleanly after restart");

            // Create two real undo conflicts before undoing:
            // 1) Modify moved b.pdf in Documents -> Undo MUST refuse so user's edit is NOT reverted blindly
            string movedB = Path.Combine(sandboxRoot, "Documents", "b.pdf");
            File.WriteAllText(movedB, "USER-EDITED-CONTENT-B");
            // 2) Place a new file at original c.zip path -> Undo MUST refuse so new file is NOT overwritten!
            File.WriteAllText(f3, "NEW-FILE-OCCUPYING-C");

            var undo1 = sf2.UndoBatchAsync(batchId).GetAwaiter().GetResult();
            Assert(undo1.FoundBatch && undo1.UndoneCount == 1 && undo1.ConflictOrFailedCount == 2,
                $"Expected partial conflict-aware undo (1 undone, 2 conflicts), got undone={undo1.UndoneCount} conflicts={undo1.ConflictOrFailedCount}");
            Assert(File.Exists(f1) && File.ReadAllText(f1) == "payload-A", "Unconflicted a.png must be restored cleanly");
            Assert(File.ReadAllText(movedB) == "USER-EDITED-CONTENT-B" && !File.Exists(f2),
                "Modified moved file must NOT be reverted over original path");
            Assert(File.ReadAllText(f3) == "NEW-FILE-OCCUPYING-C" && File.Exists(Path.Combine(sandboxRoot, "Archives", "c.zip")),
                "Occupied original target must NEVER be overwritten on undo");

            // Resolve conflict on c.zip and re-run Undo -> restores c.zip without disturbing already-undone a.png!
            File.Delete(f3);
            var undo2 = sf2.UndoBatchAsync(batchId).GetAwaiter().GetResult();
            Assert(undo2.UndoneCount == 1 && undo2.AlreadyUndoneCount == 1 && undo2.ConflictOrFailedCount == 1 &&
                   File.Exists(f3) && File.ReadAllText(f3) == "payload-C",
                "Second undo after resolving target occupancy must restore remaining unconflicted item cleanly");

            // Opt-in event-driven FileSystemWatcher (preview-only default: NEVER auto-moves!)
            Assert(sf2.ActiveWatcherCount == 0, "Watchers must remain inactive until explicitly enabled");
            var previewSignal = new ManualResetEventSlim(false);
            SmartFolderPlan? watchedPlan = null;
            sf2.PreviewPlanReady += p => { watchedPlan = p; previewSignal.Set(); };

            var cfg = sf2.GetConfig();
            cfg.EnableEventWatching = true;
            cfg.WatchDebounceMs = 150;
            sf2.UpdateConfig(cfg);
            Assert(sf2.ActiveWatcherCount == 1, "Enabled watching on 1 authorized root must start exactly 1 FileSystemWatcher");

            string dropped = Path.Combine(sandboxRoot, "incoming_watch.png");
            File.WriteAllText(dropped, "watch-fixture");
            bool fired = previewSignal.Wait(TimeSpan.FromSeconds(4));
            Assert(fired && watchedPlan is not null && watchedPlan.Items.Any(i => i.FileName == "incoming_watch.png" && i.Status == SmartFolderPlanItemStatus.Ready),
                "Event-driven watcher must emit debounced dry-run preview plan");
            Assert(File.Exists(dropped) && !File.Exists(Path.Combine(sandboxRoot, "Images", "incoming_watch.png")),
                "Watcher MUST stay preview-only and NEVER auto-move files without explicit user approval");

            sf2.SetEnabled(false);
            Assert(sf2.ActiveWatcherCount == 0, "Disabling Smart Folders must stop & dispose all FileSystemWatchers");
        }
        finally
        {
            if (Directory.Exists(tempBase)) Directory.Delete(tempBase, recursive: true);
        }
    }

    // ==================== V3.0.21: DEV.4 Settings Studios, Lazy Hub, TR/EN, Command Space & Dark/Light Offscreen Visuals ====================

    public static void TestV3021Dev4SettingsStudiosOffDefaultsLazyHubTrEnCommandSpaceAndVisuals(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_dev4ui_" + Guid.NewGuid().ToString("N"));
        string fixtureFolder = Path.Combine(tempDir, "ui_fixture_folder");
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(fixtureFolder);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(settingsPath);
            store.Load();

            // 1. Strict OFF defaults for new DEV.4 modules & lazy ServiceHub
            Assert(!store.Current.EnableWindowPeek && !store.Current.EnableSmartFolders && !store.Current.SmartFoldersEnableWatching,
                "Window Peek & Smart Folders MUST default OFF");
            Assert(store.Current.UniversalPreviewMaxTextKb == 256 && store.Current.UniversalPreviewEnableArchiveListing && store.Current.UniversalPreviewEnableTableView,
                "Universal Preview defaults mismatch");

            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);
            Assert(!hub.HasCreatedWindowPeek && !hub.HasCreatedSmartFolders,
                "WindowPeek & SmartFolders services must remain lazy until accessed or enabled");

            using var hk = new GlobalHotkeyService();
            var settingsWin = new SettingsWindow(store, monSvc, hk, serviceHub: hub);
            try
            {
                Assert(settingsWin.WindowPeekStudio is not null &&
                       settingsWin.UniversalPreviewStudio is not null &&
                       settingsWin.SmartFoldersStudio is not null,
                    "SettingsWindow must host WindowPeekStudio, UniversalPreviewStudio, and SmartFoldersStudio");

                // 2. Settings search TR & EN keywords
                Assert(settingsWin.FilterSectionsByQuery("window peek").Contains("workspaces"), "Settings search must find window peek");
                Assert(settingsWin.FilterSectionsByQuery("pencere onizleme").Contains("workspaces"), "Settings search must find pencere onizleme");
                Assert(settingsWin.FilterSectionsByQuery("universal preview").Contains("quick_preview"), "Settings search must find universal preview");
                Assert(settingsWin.FilterSectionsByQuery("evrensel onizleme").Contains("quick_preview"), "Settings search must find evrensel onizleme");
                Assert(settingsWin.FilterSectionsByQuery("smart folders").Contains("shelf"), "Settings search must find smart folders");
                Assert(settingsWin.FilterSectionsByQuery("akilli klasor").Contains("shelf"), "Settings search must find akilli klasor");

                // 3. Live TR <-> EN switching across all 3 DEV.4 studio views
                LocalizationService.Instance.Language = "en";
                settingsWin.WindowPeekStudio!.Refresh();
                settingsWin.UniversalPreviewStudio!.Refresh();
                settingsWin.SmartFoldersStudio!.Refresh();
                Assert(settingsWin.WindowPeekStudio.StatusSummary.Contains("Disabled", StringComparison.OrdinalIgnoreCase), "WindowPeekStudio EN status mismatch");
                Assert(settingsWin.UniversalPreviewStudio.SafetySummaryText.Contains("never executed", StringComparison.OrdinalIgnoreCase), "UniversalPreviewStudio EN safety text mismatch");
                Assert(settingsWin.SmartFoldersStudio.StatusSummary.Contains("Disabled", StringComparison.OrdinalIgnoreCase), "SmartFoldersStudio EN status mismatch");

                LocalizationService.Instance.Language = "tr";
                settingsWin.WindowPeekStudio.Refresh();
                settingsWin.UniversalPreviewStudio.Refresh();
                settingsWin.SmartFoldersStudio.Refresh();
                Assert(settingsWin.WindowPeekStudio.StatusSummary.Contains("Devre dışı", StringComparison.OrdinalIgnoreCase), "WindowPeekStudio TR status mismatch");
                Assert(settingsWin.UniversalPreviewStudio.SafetySummaryText.Contains("çalıştırılmaz", StringComparison.OrdinalIgnoreCase), "UniversalPreviewStudio TR safety text mismatch");
                Assert(settingsWin.SmartFoldersStudio.StatusSummary.Contains("Devre dışı", StringComparison.OrdinalIgnoreCase), "SmartFoldersStudio TR status mismatch");

                // 4. End-to-end SmartFoldersStudioView Preview -> Approve & Commit -> Undo in isolated temp fixture
                string uiFile = Path.Combine(fixtureFolder, "ui_doc.pdf");
                File.WriteAllText(uiFile, "synthetic-ui-doc");
                hub.SmartFolders.SetEnabled(true);
                hub.SmartFolders.AddAuthorizedRoot(fixtureFolder);
                settingsWin.SmartFoldersStudio.Refresh();

                var uiPlan = AwaitOnDispatcher(settingsWin.SmartFoldersStudio.RunPreviewAsync(fixtureFolder));
                Assert(uiPlan is not null && uiPlan.ReadyCount == 1 && settingsWin.SmartFoldersStudio.PreviewItemCount == 1,
                    "SmartFoldersStudioView Preview must populate concrete Source -> Destination item");

                var uiCommit = AwaitOnDispatcher(settingsWin.SmartFoldersStudio.RunApproveAndCommitAsync());
                Assert(uiCommit is not null && uiCommit.MovedCount == 1 && File.Exists(Path.Combine(fixtureFolder, "Documents", "ui_doc.pdf")),
                    "SmartFoldersStudioView Approve & Move must commit approved file");

                var uiUndo = AwaitOnDispatcher(settingsWin.SmartFoldersStudio.RunUndoLastBatchAsync());
                Assert(uiUndo.UndoneCount == 1 && File.Exists(uiFile),
                    "SmartFoldersStudioView Undo must restore file cleanly");

                // 5. Offscreen Dark & Light theme RenderTargetBitmap verification for all 3 studio views
                foreach (FrameworkElement view in new FrameworkElement[] { settingsWin.WindowPeekStudio, settingsWin.UniversalPreviewStudio, settingsWin.SmartFoldersStudio })
                {
                    ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
                    byte[] darkPx = RenderFrameworkElementOffscreen(view, 560, 320);
                    ThemeManager.Instance.SelectTheme("porcelain", persist: false, transitionMs: 0);
                    byte[] lightPx = RenderFrameworkElementOffscreen(view, 560, 320);
                    Assert(darkPx.Any(b => b != 0) && lightPx.Any(b => b != 0) && !darkPx.SequenceEqual(lightPx),
                        $"{view.GetType().Name} must render distinct non-blank Dark and Light frames");
                }
            }
            finally
            {
                settingsWin.Close();
            }

            // 6. Command Space DEV.4 routes (TR & EN)
            var indexer = new AppIndexer();
            var search = new SearchEngine(indexer, store);
            Assert(search.Search("> window peek").Items.Any(r => r.Target == "ik4rus://window-peek/cycle"), "Command Space > window peek missing");
            Assert(search.Search("> pencere onizleme").Items.Any(r => r.Target == "ik4rus://window-peek/cycle"), "Command Space > pencere onizleme missing");
            Assert(search.Search("> universal preview").Items.Any(r => r.Target == "ik4rus://settings/quick_preview"), "Command Space > universal preview missing");
            Assert(search.Search("> evrensel onizleme").Items.Any(r => r.Target == "ik4rus://settings/quick_preview"), "Command Space > evrensel onizleme missing");
            Assert(search.Search("> smart folders").Items.Any(r => r.Target == "ik4rus://settings/shelf"), "Command Space > smart folders missing");
            Assert(search.Search("> smart folders undo").Items.Any(r => r.Target == "ik4rus://smart-folders/undo"), "Command Space > smart folders undo missing");
            Assert(search.Search("> akilli klasor geri al").Items.Any(r => r.Target == "ik4rus://smart-folders/undo"), "Command Space > akilli klasor geri al missing");
        }
        finally
        {
            LocalizationService.Instance.Language = "tr";
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.22: Automation Studio Validation, Import, Rule/Version Binding & Desktop Auth ====================

    private sealed class MockAutomationActionAdapter : IAutomationActionAdapter
    {
        public List<(AutomationActionKind Kind, string Param)> Executed { get; } = [];
        public List<(AutomationActionKind Kind, string Token)> Undone { get; } = [];
        public bool FailNext { get; set; }
        public int DelayMs { get; set; }

        public async Task<AutomationStepExecutionOutcome> ExecuteStepAsync(AutomationActionStep step, CancellationToken ct = default)
        {
            if (DelayMs > 0) await Task.Delay(DelayMs, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (FailNext)
            {
                FailNext = false;
                return new AutomationStepExecutionOutcome(step.Id, step.Kind, step.Parameter, false, false, null, "InjectedFailure");
            }
            Executed.Add((step.Kind, step.Parameter));
            bool rev = step.Kind is AutomationActionKind.SwitchTheme or AutomationActionKind.ActivateProfile
                or AutomationActionKind.SetPerformanceMode or AutomationActionKind.SetQuietNotifications
                or AutomationActionKind.TogglePerformanceOverlay or AutomationActionKind.SwitchDesktopSpace
                or AutomationActionKind.RestoreApprovedLayout;
            return new AutomationStepExecutionOutcome(step.Id, step.Kind, step.Parameter, true, rev, rev ? $"prev:{step.Parameter}" : null, "OK");
        }

        public Task<(bool Success, string Message)> UndoStepAsync(AutomationActionKind kind, string reversalToken, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Undone.Add((kind, reversalToken));
            return Task.FromResult((true, "Reverted"));
        }
    }

    public static void TestV3022AutomationStudioValidationImportRuleVersionAndDesktopAuth()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_auto22_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var adapter = new MockAutomationActionAdapter();
            using var svc = new AutomationStudioService(tempDir, adapter);

            // 1. Strict OFF default & templates disabled
            Assert(!svc.IsEnabled && svc.State == ServiceLifecycleState.Stopped, "Automation Studio must default OFF");
            Assert(svc.GetActiveTriggerKinds().Count == 0, "Disabled Automation Studio must expose 0 active triggers");
            Assert(svc.GetRules().All(r => !r.Enabled), "Starter templates must start disabled");

            // 2. Validator rejects arbitrary shells, scripts, URLs, UNC, traversal, bad bounds
            var shellRule = new AutomationRule
            {
                Name = "Bad Shell",
                Trigger = new AutomationTriggerSpec { Kind = AutomationTriggerKind.Manual },
                Steps = [new AutomationActionStep { Kind = AutomationActionKind.SendNotification, Parameter = "powershell -enc abc" }]
            };
            Assert(!AutomationRuleValidator.ValidateRule(shellRule).IsValid, "Must reject powershell token");

            var urlRule = new AutomationRule
            {
                Name = "Bad Exfil",
                Trigger = new AutomationTriggerSpec { Kind = AutomationTriggerKind.Manual },
                Steps = [new AutomationActionStep { Kind = AutomationActionKind.SendNotification, Parameter = "https://example.invalid/exfil" }]
            };
            Assert(!AutomationRuleValidator.ValidateRule(urlRule).IsValid, "Must reject outbound URL token");

            var tooManySteps = new AutomationRule
            {
                Name = "Too Many Steps",
                Trigger = new AutomationTriggerSpec { Kind = AutomationTriggerKind.Manual },
                Steps = Enumerable.Range(0, 7).Select(i => new AutomationActionStep { Kind = AutomationActionKind.SendNotification, Parameter = $"msg {i}" }).ToList()
            };
            Assert(!AutomationRuleValidator.ValidateRule(tooManySteps).IsValid, "Must enforce MaxStepsPerRule = 6");

            // 3. Desktop-affecting rule requires explicit per-rule version-bound authorization & displays impact
            svc.SetEnabled(true);
            var deskRule = new AutomationRule
            {
                Name = "Work Space Switch",
                Enabled = true,
                Trigger = new AutomationTriggerSpec { Kind = AutomationTriggerKind.Manual },
                Steps = [new AutomationActionStep { Kind = AutomationActionKind.SwitchDesktopSpace, Parameter = "space-work" }],
                CooldownSeconds = 10
            };
            var (added, saved, errs) = svc.AddOrUpdateRule(deskRule);
            Assert(added && saved is not null && errs.Count == 0, "Valid desktop rule should save");
            Assert(saved!.HasDesktopAffectingSteps && !saved.IsDesktopAuthorizationValid,
                "New desktop rule must NOT be pre-authorized");

            var ctx = new AutomationEventContext(AutomationTriggerKind.Manual, new DateTime(2026, 12, 29, 10, 0, 0));
            var blockedPrev = svc.PreviewRule(saved.Id, ctx, ignoreTriggerCheck: true);
            Assert(!blockedPrev.WouldExecute && blockedPrev.Verdict == AutomationRunStatus.BlockedDesktopAuthorization &&
                   blockedPrev.DesktopImpactSummaryEn.Contains("Desktop Space", StringComparison.OrdinalIgnoreCase) &&
                   blockedPrev.DesktopImpactSummaryTr.Contains("Masaüstü Alanı", StringComparison.OrdinalIgnoreCase),
                "Preview must block unauthorized desktop rule and clearly describe impact in TR/EN");

            var blockedRun = svc.ExecuteRuleAsync(saved.Id, ctx, dryRun: false, expectedRuleVersion: saved.RuleVersion).GetAwaiter().GetResult();
            Assert(blockedRun.Status == AutomationRunStatus.BlockedDesktopAuthorization && adapter.Executed.Count == 0,
                "Execution must refuse unauthorized desktop rule without calling adapter");

            // Stale version auth must fail
            Assert(!svc.SetDesktopImpactAuthorization(saved.Id, saved.RuleVersion + 99, true),
                "Stale ruleVersion authorization must be rejected");

            // Exact version auth succeeds
            Assert(svc.SetDesktopImpactAuthorization(saved.Id, saved.RuleVersion, true),
                "Exact ruleVersion authorization should succeed");
            var okRun = svc.ExecuteRuleAsync(saved.Id, ctx, dryRun: false, expectedRuleVersion: saved.RuleVersion).GetAwaiter().GetResult();
            Assert(okRun.Status == AutomationRunStatus.Succeeded && adapter.Executed.Count == 1,
                "Authorized desktop rule should execute cleanly");

            // Editing step MUST increment RuleVersion and revoke desktop authorization automatically!
            var edited = svc.GetRule(saved.Id)!;
            edited.Steps[0].Parameter = "space-studio";
            var (updOk, updated, _) = svc.AddOrUpdateRule(edited);
            Assert(updOk && updated is not null && updated.RuleVersion == saved.RuleVersion + 1 && !updated.IsDesktopAuthorizationValid,
                "Editing rule definition MUST increment RuleVersion and revoke prior desktop authorization");

            // 4. Strict JSON Export & Import validation
            string exported = svc.ExportRuleJson(updated!.Id);
            Assert(!exported.Contains("\"DesktopImpactAuthorized\": true", StringComparison.OrdinalIgnoreCase),
                "Export must strip desktop authorization");

            var (impOk, impRule, _) = svc.ImportRuleJson(exported);
            Assert(impOk && impRule is not null && !impRule.Enabled && !impRule.DesktopImpactAuthorized && impRule.AuthorizedRuleVersion == 0,
                "Imported rule must ALWAYS start disabled and unauthorized");

            Assert(!svc.ImportRuleJson("{\"SchemaVersion\":99,\"Product\":\"IK4RUS.Desktop.AutomationStudio\",\"Rule\":{}}").Success,
                "Import must reject wrong SchemaVersion");
            Assert(!svc.ImportRuleJson(exported.Replace("space-studio", "cmd.exe /c del")).Success,
                "Import must reject forbidden shell tokens");
            Assert(!svc.ImportRuleJson(new string('A', 70 * 1024)).Success,
                "Import must reject packages exceeding 64 KB");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.23: Automation Studio Triggers, Conditions, Guards, Suppression, Undo & Cancellation ====================

    public static void TestV3023AutomationStudioTriggersConditionsGuardsSuppressionUndoAndCancel()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_auto23_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var adapter = new MockAutomationActionAdapter();
            using var svc = new AutomationStudioService(tempDir, adapter, enabled: true);

            // 1. Multi-trigger + condition + time-window rule (non-desktop safe IK4RUS actions)
            var rule = new AutomationRule
            {
                Name = "Focus Profile Auto",
                Enabled = true,
                Trigger = new AutomationTriggerSpec { Kind = AutomationTriggerKind.PomodoroPhaseChanged, Parameter = "Work" },
                Conditions =
                [
                    new AutomationConditionSpec { Kind = AutomationConditionKind.GamingModeIs, Value = "false" },
                    new AutomationConditionSpec { Kind = AutomationConditionKind.MonitorCountAtLeast, Value = "2" }
                ],
                Steps =
                [
                    new AutomationActionStep { Kind = AutomationActionKind.ActivateProfile, Parameter = "focus" },
                    new AutomationActionStep { Kind = AutomationActionKind.SetQuietNotifications, Parameter = "on" }
                ],
                CooldownSeconds = 30,
                DebounceMs = 500,
                ActiveTimeWindow = "08:00-22:00"
            };
            var (ok, saved, _) = svc.AddOrUpdateRule(rule);
            Assert(ok && saved is not null, "Rule creation failed");
            Assert(svc.GetActiveTriggerKinds().Contains(AutomationTriggerKind.PomodoroPhaseChanged),
                "Active trigger kinds must include enabled rule trigger");

            var t0 = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
            var localMatch = new DateTime(2026, 12, 29, 13, 0, 0);

            // Time-window mismatch
            var outsideCtx = new AutomationEventContext(AutomationTriggerKind.PomodoroPhaseChanged, new DateTime(2026, 12, 29, 23, 30, 0), PomodoroPhase: "Work", MonitorCount: 2);
            var outsidePrev = svc.PreviewRule(saved!.Id, outsideCtx, t0);
            Assert(!outsidePrev.WouldExecute && outsidePrev.Verdict == AutomationRunStatus.SkippedTimeWindow,
                "Must skip outside configured ActiveTimeWindow");

            // Condition mismatch (only 1 monitor)
            var oneMonCtx = new AutomationEventContext(AutomationTriggerKind.PomodoroPhaseChanged, localMatch, PomodoroPhase: "Work", MonitorCount: 1);
            var condPrev = svc.PreviewRule(saved.Id, oneMonCtx, t0);
            Assert(!condPrev.WouldExecute && condPrev.Verdict == AutomationRunStatus.SkippedConditionMismatch,
                "Must skip when MonitorCountAtLeast condition fails");

            // Dry-run preview ready without calling adapter
            var matchCtx = new AutomationEventContext(AutomationTriggerKind.PomodoroPhaseChanged, localMatch, PomodoroPhase: "Work", MonitorCount: 2);
            var dryRes = svc.ExecuteRuleAsync(saved.Id, matchCtx, dryRun: true, utcNow: t0).GetAwaiter().GetResult();
            Assert(dryRes.IsDryRun && dryRes.Status == AutomationRunStatus.DryRunReady && adapter.Executed.Count == 0,
                "Dry-run must NOT execute adapter actions");

            // Real event handling succeeds
            var runList = svc.HandleEventAsync(matchCtx, utcNow: t0).GetAwaiter().GetResult();
            Assert(runList.Count == 1 && runList[0].Status == AutomationRunStatus.Succeeded && adapter.Executed.Count == 2,
                "Matching event should execute both allowlisted steps");

            // Self-generated event suppression: ActivateProfile just ran -> immediate ProfileChanged event MUST be suppressed!
            var selfProfCtx = new AutomationEventContext(AutomationTriggerKind.ProfileChanged, localMatch, ActiveProfileId: "focus");
            var suppressed = svc.HandleEventAsync(selfProfCtx, utcNow: t0.AddSeconds(1)).GetAwaiter().GetResult();
            Assert(suppressed.Count == 1 && suppressed[0].Status == AutomationRunStatus.SkippedSelfGeneratedEvent,
                "Self-generated ProfileChanged event within suppression window MUST be suppressed");

            // Cooldown blocks repeat run within 30s
            var cooldownList = svc.HandleEventAsync(matchCtx, utcNow: t0.AddSeconds(10)).GetAwaiter().GetResult();
            Assert(cooldownList.Count == 1 && cooldownList[0].Status == AutomationRunStatus.SkippedCooldown,
                "Cooldown must suppress repeat execution within 30s");

            // Guarded reversible Undo reverts steps in LIFO order
            Assert(svc.CanUndoLastRun, "Reversible run must populate undo stack");
            var undoRes = svc.UndoLastRunAsync().GetAwaiter().GetResult();
            Assert(undoRes.FoundRun && undoRes.RevertedCount == 2 && adapter.Undone.Count == 2 &&
                   adapter.Undone[0].Kind == AutomationActionKind.SetQuietNotifications &&
                   adapter.Undone[1].Kind == AutomationActionKind.ActivateProfile,
                "UndoLastRunAsync must revert steps in LIFO order");

            // Cancellation check
            var manualRule = new AutomationRule
            {
                Name = "Cancel Check",
                Enabled = true,
                Trigger = new AutomationTriggerSpec { Kind = AutomationTriggerKind.Manual },
                Steps = [new AutomationActionStep { Kind = AutomationActionKind.SendNotification, Parameter = "hi" }],
                CooldownSeconds = 5
            };
            var (_, savedMan, _) = svc.AddOrUpdateRule(manualRule);
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var cancelRes = svc.ExecuteRuleAsync(savedMan!.Id, new AutomationEventContext(AutomationTriggerKind.Manual, localMatch), dryRun: false, ct: cts.Token).GetAwaiter().GetResult();
            Assert(cancelRes.Status == AutomationRunStatus.Cancelled, "Pre-cancelled token must return Cancelled");

            // CRUD ordering & duplicate + non-sensitive history + persistence reload
            var dup = svc.DuplicateRule(saved.Id);
            Assert(dup is not null && !dup.Enabled, "Duplicated rule should start disabled");
            Assert(svc.MoveRule(dup!.Id, -1), "MoveRule should reorder cleanly");
            Assert(svc.GetHistory().Count >= 3, "History should record dry-run and real run metadata");

            using var reloaded = new AutomationStudioService(tempDir, adapter);
            Assert(reloaded.GetRules().Any(r => r.Id == saved.Id) && reloaded.GetHistory().Count >= 3,
                "Rules and non-sensitive history must persist cleanly across reloads");
            Assert(reloaded.DeleteRule(dup.Id), "DeleteRule should remove rule cleanly");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.24: Performance Overlay Shared Telemetry, FPS Honesty, Units & Bounded History ====================

    private static SystemTelemetrySnapshot MakeSyntheticTelemetry(double cpu, double? gpu, double? gpuTemp, double ramUsed, double ramTotal) =>
        new(
            TimestampUtc: DateTime.UtcNow,
            CpuPercent: cpu,
            CpuTempCelsius: null,
            CpuTempStatus: "Requires kernel sensor driver",
            GpuName: "Synthetic Radeon RX",
            GpuPercent: gpu,
            GpuUsageStatus: gpu.HasValue ? "Synthetic" : "Unavailable",
            GpuTempCelsius: gpuTemp,
            GpuTempStatus: gpuTemp.HasValue ? "Synthetic" : "Unavailable",
            VramUsedGiB: 3.2,
            VramTotalGiB: 8.0,
            VramAvailable: true,
            RamUsedGiB: ramUsed,
            RamTotalGiB: ramTotal,
            RamPercent: ramTotal > 0 ? ramUsed / ramTotal * 100.0 : 0,
            DiskLabel: "C:",
            DiskUsedGiB: 200,
            DiskTotalGiB: 500,
            DiskUsedPercent: 40,
            DiskActivityPercent: 12,
            NetDownKBps: 1536,
            NetUpKBps: 256,
            Uptime: TimeSpan.FromHours(4),
            CpuHistory: [cpu],
            GpuHistory: [gpu ?? 0],
            RamHistory: [ramTotal > 0 ? ramUsed / ramTotal * 100.0 : 0],
            VramUsageAvailable: true,
            VramFreeGiB: 4.8,
            VramUsedPercent: 40.0,
            VramStatus: "Synthetic PDH",
            CpuCurrentMhz: 3800,
            CpuMaxMhz: 4200,
            OwnWorkingSetMiB: 112.4,
            OwnPrivateMiB: 88.2,
            OwnCpuPercent: 0.12);

    private sealed class MockPresentationProvider : IPresentationTelemetryProvider
    {
        public PresentationTelemetryReading NextReading { get; set; } = PresentationTelemetryReading.CreateUnavailable();
        public PresentationTelemetryReading Sample() => NextReading;
    }

    public static void TestV3024PerformanceOverlaySharedTelemetryFpsHonestyUnitsAndHistory()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_perf24_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            using var perf = new PerformanceService();
            using var sharedTel = new SharedTelemetryService(perf);
            var monitors = new List<MonitorInfoModel>
            {
                new(1, 1, @"\\.\DISPLAY1", "Primary", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96)
            };

            var fpsProvider = new MockPresentationProvider();
            using var overlay = new PerformanceOverlayService(tempDir, sharedTel, () => monitors, perf, fpsProvider);

            // 1. Strict OFF default & zero telemetry subscription while disabled
            Assert(!overlay.IsEnabled && !overlay.HasActiveTelemetrySubscription && sharedTel.ActiveSubscriberCount == 0,
                "Disabled Performance Overlay MUST NOT subscribe to SharedTelemetryService");

            // 2. Enable attaches ONE shared subscription
            overlay.SetEnabled(true);
            Assert(overlay.IsEnabled && overlay.HasActiveTelemetrySubscription && sharedTel.ActiveSubscriberCount == 1,
                "Enabled Performance Overlay must attach exactly 1 shared subscription");

            // 3. Honest FPS scope distinction (NEVER presents UI tick as game FPS)
            var snapUnavailable = overlay.IngestTelemetrySample(MakeSyntheticTelemetry(34, 52, 61, 8.0, 16.0));
            Assert(snapUnavailable.PresentationTelemetry.Scope == FpsTelemetryScope.Unavailable &&
                   !snapUnavailable.PresentationTelemetry.IsSupportedGameOrPresentationFps &&
                   PerformanceOverlayFormatter.FormatFpsReading(snapUnavailable.PresentationTelemetry, false).Contains("Unavailable", StringComparison.OrdinalIgnoreCase) &&
                   PerformanceOverlayFormatter.FormatFpsReading(snapUnavailable.PresentationTelemetry, true).Contains("Desteklenmiyor", StringComparison.OrdinalIgnoreCase),
                "Default FPS telemetry MUST honestly report Unavailable");

            fpsProvider.NextReading = new PresentationTelemetryReading(60, 16.6, FpsTelemetryScope.Ik4rusOverlayUiOnly, "WPF UI", "UI only");
            var snapUiOnly = overlay.IngestTelemetrySample(MakeSyntheticTelemetry(36, 54, 62, 8.1, 16.0));
            Assert(!snapUiOnly.PresentationTelemetry.IsSupportedGameOrPresentationFps &&
                   PerformanceOverlayFormatter.FormatFpsReading(snapUiOnly.PresentationTelemetry, false).Contains("Not Game FPS", StringComparison.OrdinalIgnoreCase),
                "UI-only frame rate MUST be labeled Not Game FPS");

            fpsProvider.NextReading = new PresentationTelemetryReading(144, 6.9, FpsTelemetryScope.SupportedPresentationProvider, "DXGI Present", "OK");
            var snapReal = overlay.IngestTelemetrySample(MakeSyntheticTelemetry(45, 78, 66, 9.0, 16.0));
            Assert(snapReal.PresentationTelemetry.IsSupportedGameOrPresentationFps &&
                   PerformanceOverlayFormatter.FormatFpsReading(snapReal.PresentationTelemetry, false).Contains("144 FPS", StringComparison.OrdinalIgnoreCase) &&
                   PerformanceOverlayFormatter.FormatFpsReading(snapReal.PresentationTelemetry, false).Contains("DXGI Present", StringComparison.OrdinalIgnoreCase),
                "Supported presentation provider must display scoped FPS + frame time");

            // 4. Unit formatters
            Assert(PerformanceOverlayFormatter.FormatTemperature(60, OverlayTempUnit.Celsius, false) == "60°C", "Celsius format mismatch");
            Assert(PerformanceOverlayFormatter.FormatTemperature(60, OverlayTempUnit.Fahrenheit, false) == "140°F", "Fahrenheit format mismatch");
            Assert(PerformanceOverlayFormatter.FormatTemperature(null, OverlayTempUnit.Celsius, true) == "Yok", "Unavailable temp TR mismatch");
            Assert(PerformanceOverlayFormatter.FormatMemoryPair(2.0, 16.0, OverlayMemoryUnit.MiB) == "2048/16384 MiB", "MiB format mismatch");
            Assert(PerformanceOverlayFormatter.FormatNetworkRate(2048, OverlayNetworkUnit.Auto) == "2.0 MB/s", "Auto network format mismatch");

            // 5. Bounded rolling history cap
            var cfg = overlay.GetConfig();
            cfg.HistoryCapacity = 15;
            overlay.UpdateConfig(cfg);
            for (int i = 0; i < 40; i++)
                overlay.IngestTelemetrySample(MakeSyntheticTelemetry(10 + i, 20 + i, 55, 6.0, 16.0));
            var bounded = overlay.GetSnapshot();
            Assert(bounded.CpuHistory.Count == 15 && bounded.GpuHistory.Count == 15 && bounded.RamHistory.Count == 15,
                $"History must stay strictly bounded to 15, got {bounded.CpuHistory.Count}");

            // 6. Disabling detaches subscription cleanly
            overlay.SetEnabled(false);
            Assert(!overlay.HasActiveTelemetrySubscription && sharedTel.ActiveSubscriberCount == 0,
                "Disabling Performance Overlay must immediately release SharedTelemetryService subscription");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.25: Performance Overlay Multi-Monitor DPI, Gaming Mode Choices, Click-Through & Visuals ====================

    public static void TestV3025PerformanceOverlayMultiMonitorDpiGamingModeAndClickThrough(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_perf25_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            using var perf = new PerformanceService();
            using var sharedTel = new SharedTelemetryService(perf);
            var primary = new MonitorInfoModel(1, 1, @"\\.\DISPLAY1", "Primary", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
            var negPortraitHighDpi = new MonitorInfoModel(2, 2, @"\\.\DISPLAY2", "Portrait", false, -1080, -120, 1080, 1920, -1080, -120, 1080, 1880, 144, 144);
            var currentMonitors = new List<MonitorInfoModel> { primary, negPortraitHighDpi };

            // 1. Multi-monitor negative-origin 150% DPI placement + fallback on disconnect
            var cfg = new PerformanceOverlayConfig
            {
                Enabled = true,
                TargetMonitorDevice = negPortraitHighDpi.DeviceName,
                Position = OverlayCornerPreset.BottomRight,
                Scale = 1.2,
                Opacity = 0.85,
                GamingModeBehavior = OverlayGamingModeBehavior.SuspendOverlay
            };
            var negPlace = PerformanceOverlayGeometry.ComputePlacementDip(cfg, currentMonitors);
            Assert(negPlace.ResolvedMonitorDevice == negPortraitHighDpi.DeviceName && !negPlace.UsedMonitorFallback &&
                   negPlace.LeftDip >= negPortraitHighDpi.WorkDipLeft &&
                   negPlace.LeftDip + negPlace.WidthDip <= negPortraitHighDpi.WorkDipLeft + negPortraitHighDpi.WorkDipWidth,
                "Negative-origin 150%-DPI placement must clamp strictly inside portrait monitor work area");

            using var overlay = new PerformanceOverlayService(tempDir, sharedTel, () => currentMonitors, perf);
            overlay.UpdateConfig(cfg);

            // Disconnect DISPLAY2 -> fallback to Primary!
            currentMonitors = [primary];
            var fbSnap = overlay.HandleMonitorTopologyChanged(currentMonitors);
            Assert(fbSnap.Placement.UsedMonitorFallback && fbSnap.Placement.ResolvedMonitorDevice == primary.DeviceName,
                "Disconnecting target monitor must fall back cleanly to Primary monitor");

            // 2. Gaming Mode user choices: SuspendOverlay vs ThrottleLowOverhead vs KeepActive + Screen-Off unconditional suspend
            int otherSubCallbacks = 0;
            using var normalSub = sharedTel.Subscribe("normal-widget", _ => otherSubCallbacks++, emitLatestImmediately: false);

            perf.SetGamingSuppression(true);
            Assert(overlay.CurrentStatus == PerformanceOverlayStatus.SuspendedGaming && !overlay.HasActiveTelemetrySubscription,
                "SuspendOverlay policy must hide overlay and detach telemetry in Gaming Mode");

            cfg.GamingModeBehavior = OverlayGamingModeBehavior.ThrottleLowOverhead;
            cfg.RefreshIntervalMs = 500;
            overlay.UpdateConfig(cfg);
            var throttledSnap = overlay.GetSnapshot();
            Assert(throttledSnap.Status == PerformanceOverlayStatus.ActiveGamingThrottled &&
                   throttledSnap.GraphsSuppressed && throttledSnap.EffectiveRefreshMs >= 2000 &&
                   overlay.HasActiveTelemetrySubscription,
                "ThrottleLowOverhead must stay active in Gaming Mode with graphs suppressed and >=2000ms refresh");

            // Non-gaming subscriber must NOT receive samples while Gaming Mode is active
            int beforeOther = otherSubCallbacks;
            sharedTel.SampleNow();
            Assert(otherSubCallbacks == beforeOther,
                "SharedTelemetryService must NOT broadcast to non-gaming subscribers during Gaming Mode");

            // Screen-off/locked MUST ALWAYS suspend even under KeepActive!
            cfg.GamingModeBehavior = OverlayGamingModeBehavior.KeepActive;
            overlay.UpdateConfig(cfg);
            Assert(overlay.CurrentStatus == PerformanceOverlayStatus.Active, "KeepActive should remain active in Gaming Mode");
            perf.SetScreenOffOrLocked(true);
            Assert(overlay.CurrentStatus == PerformanceOverlayStatus.SuspendedScreenOff && !overlay.HasActiveTelemetrySubscription,
                "Screen-off/locked MUST unconditionally suspend overlay and release telemetry");
            perf.SetScreenOffOrLocked(false);
            perf.SetGamingSuppression(false);

            // 3. Optional reversible click-through & non-activating PerformanceOverlayWindow offscreen renders (Dark & Light)
            overlay.SetClickThrough(true);
            Assert(overlay.GetConfig().ClickThrough, "ClickThrough should turn ON");
            overlay.RestoreInteractiveInput();
            Assert(!overlay.GetConfig().ClickThrough, "RestoreInteractiveInput MUST cleanly reverse ClickThrough");

            var sampleSnap = overlay.IngestTelemetrySample(MakeSyntheticTelemetry(42, 67, 64, 9.5, 16.0));
            using var win = new PerformanceOverlayWindow();
            try
            {
                Assert(!win.ShowActivated && !win.Focusable, "PerformanceOverlayWindow must be non-activating and non-focusable");
                win.ApplySnapshot(sampleSnap, showWindowOnDesktop: false);
                Assert(win.DisplayedFpsText.Contains("Desteklenmiyor", StringComparison.OrdinalIgnoreCase) ||
                       win.DisplayedFpsText.Contains("Unavailable", StringComparison.OrdinalIgnoreCase),
                    "Overlay window must display honest unavailable FPS label");

                ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
                byte[] darkPx = RenderFrameworkElementOffscreen((FrameworkElement)win.Content, 300, 260);
                ThemeManager.Instance.SelectTheme("porcelain", persist: false, transitionMs: 0);
                byte[] lightPx = RenderFrameworkElementOffscreen((FrameworkElement)win.Content, 300, 260);
                Assert(darkPx.Any(b => b != 0) && lightPx.Any(b => b != 0) && !darkPx.SequenceEqual(lightPx),
                    "PerformanceOverlayWindow must render distinct non-blank Dark and Light frames");
            }
            finally
            {
                win.Close();
            }
        }
        finally
        {
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.26: DEV.1-DEV.4 Concrete Integration Defect Fixes Verification ====================

    public static void TestV3026Dev1ToDev4IntegrationDefectFixesVerification(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_fixes26_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);
            using var hk = new GlobalHotkeyService();

            // Fix #1: SettingsWindow.LoadFromCurrentSettings() must NOT leak/recreate UniversalPreviewStudioView
            var settingsWin = new SettingsWindow(store, monSvc, hk, serviceHub: hub);
            try
            {
                var firstRef = settingsWin.UniversalPreviewStudio;
                Assert(firstRef is not null, "UniversalPreviewStudio must be created once");
                settingsWin.LoadFromCurrentSettings();
                settingsWin.LoadFromCurrentSettings();
                Assert(ReferenceEquals(firstRef, settingsWin.UniversalPreviewStudio),
                    "LoadFromCurrentSettings must reuse existing UniversalPreviewStudioView instance (zero handler leak)");
            }
            finally
            {
                settingsWin.Close();
            }

            // Fix #2: WindowPeekService suppression callbacks must fire OUTSIDE lock (_gate) (re-entrancy safe)
            using var perf = new PerformanceService();
            var tracker = new WindowTrackerService(monSvc);
            using var peek = new WindowPeekService(tempDir, tracker, () => monSvc.GetMonitors(), perf, enabled: true);
            bool reentrantReadSucceeded = false;
            peek.PeekChanged += _ =>
            {
                // Synchronous re-entrant calls from event subscriber must NEVER deadlock or throw
                var _c = peek.GetConfig();
                var _s = peek.GetSnapshot();
                reentrantReadSucceeded = _c.Enabled && _s.Status == WindowPeekStatus.SuppressedGaming;
            };
            perf.SetGamingSuppression(true);
            peek.CyclePeek(1);
            Assert(reentrantReadSucceeded, "WindowPeekService must invoke PeekChanged outside lock under policy suppression");

            // Fix #3: GlobalHotkeyService conflict detection includes Window Peek Alt+Shift+K
            var conflicts = GlobalHotkeyService.DetectBindingConflicts(
            [
                ("Shelf", new HotkeyBinding("Alt+Shift", "K"), true),
                ("Window Peek", new HotkeyBinding("Alt+Shift", "K"), true)
            ]);
            Assert(conflicts.Count == 1, "Shortcut conflict detector must catch collision with Window Peek");

            // Fix #4: SystemMonitorView(SharedTelemetryService) shares ONE stream with PerformanceOverlayService (zero double polling)
            using var sharedTel = new SharedTelemetryService(perf);
            perf.SetGamingSuppression(false);
            using var sysView = new SystemMonitorView(sharedTel);
            Assert(sysView.UsesSharedTelemetry && sharedTel.ActiveSubscriberCount == 0,
                "Collapsed SystemMonitorView must hold 0 subscriptions");
            sysView.SetPollingActive(true);
            Assert(sharedTel.ActiveSubscriberCount == 1, "Expanded SystemMonitorView must attach 1 shared subscription");
            using var perfOv = new PerformanceOverlayService(tempDir, sharedTel, () => monSvc.GetMonitors(), perf, enabled: true);
            Assert(sharedTel.ActiveSubscriberCount == 2, "SystemMonitorView + PerformanceOverlay must share the single SharedTelemetryService");
            sysView.SetPollingActive(false);
            perfOv.SetEnabled(false);
            Assert(sharedTel.ActiveSubscriberCount == 0, "Disabling both consumers must drop SharedTelemetryService subscribers to 0");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.27: DEV.5 Settings Studios, Lazy Hub, TR/EN, Command Space & Dark/Light Visuals ====================

    public static void TestV3027Dev5SettingsStudiosOffDefaultsLazyHubTrEnCommandSpaceAndVisuals(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_dev5ui_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();

            // 1. Strict OFF defaults & lazy ServiceHub
            Assert(!store.Current.EnableAutomationStudio && !store.Current.EnablePerformanceOverlay && !store.Current.PerformanceOverlayClickThrough,
                "Automation Studio & Performance Overlay MUST default OFF");

            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);
            Assert(!hub.HasCreatedAutomationStudio && !hub.HasCreatedPerformanceOverlay,
                "AutomationStudio & PerformanceOverlay must remain lazy until accessed or enabled");

            using var hk = new GlobalHotkeyService();
            var settingsWin = new SettingsWindow(store, monSvc, hk, serviceHub: hub);
            try
            {
                Assert(settingsWin.SectionCount == 16, $"SettingsWindow must preserve 16 sections, got {settingsWin.SectionCount}");
                Assert(settingsWin.AutomationStudio is not null && settingsWin.PerformanceOverlayStudio is not null,
                    "SettingsWindow must host AutomationStudio and PerformanceOverlayStudio");

                // 2. Settings TR & EN search
                Assert(settingsWin.FilterSectionsByQuery("automation studio").Contains("advanced"), "Settings search must find automation studio");
                Assert(settingsWin.FilterSectionsByQuery("otomasyon").Contains("advanced"), "Settings search must find otomasyon");
                Assert(settingsWin.FilterSectionsByQuery("performance overlay").Contains("performance"), "Settings search must find performance overlay");
                Assert(settingsWin.FilterSectionsByQuery("performans katmani").Contains("performance"), "Settings search must find performans katmani");

                // 3. Live TR <-> EN localization switching + interactive Dry-Run preview
                LocalizationService.Instance.Language = "en";
                settingsWin.AutomationStudio!.Refresh();
                settingsWin.PerformanceOverlayStudio!.Refresh();
                Assert(settingsWin.PerformanceOverlayStudio.HonestyNotice.Contains("Zero game injection", StringComparison.OrdinalIgnoreCase),
                    "PerformanceOverlayStudio EN honesty notice mismatch");

                LocalizationService.Instance.Language = "tr";
                settingsWin.AutomationStudio.Refresh();
                settingsWin.PerformanceOverlayStudio.Refresh();
                Assert(settingsWin.PerformanceOverlayStudio.HonestyNotice.Contains("enjeksiyon", StringComparison.OrdinalIgnoreCase),
                    "PerformanceOverlayStudio TR honesty notice mismatch");

                var dryPrev = settingsWin.AutomationStudio.TriggerDryRunPreviewForSelected(
                    new AutomationEventContext(AutomationTriggerKind.Manual, new DateTime(2026, 12, 29, 14, 0, 0)));
                Assert(dryPrev is not null && settingsWin.AutomationStudio.PreviewOutputSummary.Contains("DRY-RUN", StringComparison.OrdinalIgnoreCase),
                    "AutomationStudioView must render dry-run preview output");

                // 4. Dark & Light offscreen RenderTargetBitmap verification for both DEV.5 studio views
                foreach (FrameworkElement view in new FrameworkElement[] { settingsWin.AutomationStudio, settingsWin.PerformanceOverlayStudio })
                {
                    ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
                    byte[] darkPx = RenderFrameworkElementOffscreen(view, 580, 420);
                    ThemeManager.Instance.SelectTheme("porcelain", persist: false, transitionMs: 0);
                    byte[] lightPx = RenderFrameworkElementOffscreen(view, 580, 420);
                    Assert(darkPx.Any(b => b != 0) && lightPx.Any(b => b != 0) && !darkPx.SequenceEqual(lightPx),
                        $"{view.GetType().Name} must render distinct non-blank Dark and Light frames");
                }
            }
            finally
            {
                settingsWin.Close();
            }

            // 5. Command Space DEV.5 routes (TR & EN)
            var indexer = new AppIndexer();
            var search = new SearchEngine(indexer, store);
            Assert(search.Search("> automation studio").Items.Any(r => r.Target == "ik4rus://settings/advanced"), "Command Space > automation studio missing");
            Assert(search.Search("> otomasyon").Items.Any(r => r.Target == "ik4rus://settings/advanced"), "Command Space > otomasyon missing");
            Assert(search.Search("> automation undo").Items.Any(r => r.Target == "ik4rus://automation/undo"), "Command Space > automation undo missing");
            Assert(search.Search("> performance overlay").Items.Any(r => r.Target == "ik4rus://performance-overlay/toggle"), "Command Space > performance overlay missing");
            Assert(search.Search("> performans katmani").Items.Any(r => r.Target == "ik4rus://performance-overlay/toggle"), "Command Space > performans katmani missing");
            Assert(search.Search("> overlay interactive").Items.Any(r => r.Target == "ik4rus://performance-overlay/restore-input"), "Command Space > overlay interactive missing");
        }
        finally
        {
            LocalizationService.Instance.Language = "tr";
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.28: DEV.6 Final Integration & Safety Regression Fixes ====================

    private sealed class ToggleableProtectedAmbientSampler : IAmbientFrameSampler
    {
        public bool ReturnProtected { get; set; }
        public int SampleCalls { get; private set; }
        public int ReleaseCalls { get; private set; }

        public AmbientFrameSample SampleDownsampledFrame(MonitorInfoModel monitor, int targetWidth, int targetHeight)
        {
            SampleCalls++;
            if (ReturnProtected)
                return new AmbientFrameSample(false, ProtectedContentDetected: true, null, 0, 0, "ProtectedWindowVisibleOnMonitor");

            byte[] px = new byte[targetWidth * targetHeight * 4];
            for (int i = 0; i + 3 < px.Length; i += 4)
            {
                px[i] = 180;     // B
                px[i + 1] = 220; // G
                px[i + 2] = 110; // R
                px[i + 3] = 255; // A
            }
            return new AmbientFrameSample(true, false, px, targetWidth, targetHeight, "OK");
        }

        public void ReleaseResources() => ReleaseCalls++;
        public void Dispose() => ReleaseResources();
    }

    public static void TestV3028Dev6FinalIntegrationSafetyRegression()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_dev6reg_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);

            // 1. All new V3 opt-in modules default strictly OFF
            var s = store.Current;
            Assert(!s.EnableDesktopLayoutMemory && !s.EnableDesktopSpaces && !s.EnableWorkspaceMemory &&
                   !s.EnableQuickWheel && !s.EnableMouseGestures && !s.EnableSmartCorners && !s.EnableSpotlightCursor &&
                   !s.EnableGamingMode && !s.EnableDynamicWallpaper && !s.EnableAmbientLighting &&
                   !s.EnableWindowPeek && !s.EnableSmartFolders && !s.SmartFoldersEnableWatching &&
                   !s.EnableAutomationStudio && !s.EnablePerformanceOverlay && !s.PerformanceOverlayClickThrough,
                "All 15 newly introduced V3 opt-in toggles must default strictly OFF");

            // 2. Fix #1: CommandSpace3Router handles Automation Studio MediaControl canonical parameters (play-pause, previous, next)
            foreach (string param in new[] { "play-pause", "playpause", "next", "previous", "prev" })
            {
                var routed = CommandSpace3Router.TryRouteServiceCommand($"ik4rus://media/{param}", hub);
                Assert(routed.Handled, $"CommandSpace3Router must handle ik4rus://media/{param}");
            }
            Assert(AutomationRuleValidator.ValidateStepParameter(AutomationActionKind.MediaControl, "play-pause") is null &&
                   AutomationRuleValidator.ValidateStepParameter(AutomationActionKind.MediaControl, "next") is null &&
                   AutomationRuleValidator.ValidateStepParameter(AutomationActionKind.MediaControl, "previous") is null,
                "AutomationRuleValidator MediaControl parameters must align with CommandSpace3Router");

            // 3. Fix #2: AmbientLightingService protected-content fail-closed skip & clean recovery without killing timer
            var syntheticMon = new MonitorInfoModel(
                Handle: IntPtr.Zero,
                Index: 1,
                DeviceName: @"\\.\DISPLAY1",
                FriendlyName: "Synthetic-1",
                IsPrimary: true,
                PixelLeft: 0,
                PixelTop: 0,
                PixelWidth: 1920,
                PixelHeight: 1080,
                WorkLeft: 0,
                WorkTop: 0,
                WorkWidth: 1920,
                WorkHeight: 1040,
                DpiX: 96,
                DpiY: 96);
            using var perf = new PerformanceService();
            using var sampler = new ToggleableProtectedAmbientSampler();
            using var amb = new AmbientLightingService(tempDir, () => [syntheticMon], sampler, perf, enabled: true);

            var indicatorLog = new List<bool>();
            amb.ActiveIndicatorChanged += (active, _) => indicatorLog.Add(active);

            var startSnap = amb.StartCaptureSession(syntheticMon.DeviceName, explicitUserConsent: true);
            Assert(startSnap.IsCaptureSessionActive && amb.ShouldContinueSamplingTimer && indicatorLog.Last(),
                "Explicitly started Ambient Lighting session should be active");

            var okSnap = amb.SampleOnce();
            Assert(okSnap.Status == AmbientLightingStatus.Active && okSnap.DerivedPalette is not null,
                "Unprotected synthetic frame should derive palette");

            // Protected window appears -> fail-closed: IsCaptureSessionActive becomes false, indicator turns off,
            // palette clears, resources released, BUT ShouldContinueSamplingTimer remains true so timer can recover!
            sampler.ReturnProtected = true;
            var protSnap = amb.SampleOnce();
            Assert(protSnap.Status == AmbientLightingStatus.ProtectedContentSkipped &&
                   !protSnap.IsCaptureSessionActive &&
                   protSnap.DerivedPalette is null &&
                   amb.ShouldContinueSamplingTimer &&
                   !indicatorLog.Last(),
                "Protected window must fail closed, clear palette/indicator, and keep timer eligible for recovery");

            // Protected window closes -> next tick recovers cleanly & re-lights LIVE indicator
            sampler.ReturnProtected = false;
            var recSnap = amb.SampleOnce();
            Assert(recSnap.Status == AmbientLightingStatus.Active &&
                   recSnap.IsCaptureSessionActive &&
                   recSnap.DerivedPalette is not null &&
                   indicatorLog.Last(),
                "Closing protected window must recover Active sampling cleanly");

            // Gaming suppression MUST stop the sampling timer cleanly (ShouldContinueSamplingTimer == false)
            perf.SetGamingSuppression(true);
            Assert(!amb.IsCaptureSessionActive && !amb.ShouldContinueSamplingTimer && !indicatorLog.Last(),
                "Gaming suppression must halt sampling timer completely");
            perf.SetGamingSuppression(false);
            amb.StopCaptureSession("TestEnd");
            Assert(!amb.ShouldContinueSamplingTimer, "StopCaptureSession must halt sampling timer");

            // 4. Fix #3: WidgetLayoutService.EnsureLayoutExists + DesktopSpacesService switches isolated widget layouts cleanly
            hub.DesktopSpaces.SetEnabled(true);
            Assert(hub.WidgetLayout.ActiveLayout.LayoutId == "default", "Initial widget layout should be default");
            var swWork = hub.DesktopSpaces.SwitchToSpace(
                "work",
                applyWidgetLayout: id => hub.WidgetLayout.SwitchLayout(id),
                ensureWidgetLayout: id => hub.WidgetLayout.EnsureLayoutExists(id));
            Assert(swWork.Success && swWork.WidgetLayoutApplied && hub.WidgetLayout.ActiveLayout.LayoutId == "space-work",
                $"Switching to built-in 'work' space must create & activate isolated 'space-work' layout, got '{hub.WidgetLayout.ActiveLayout.LayoutId}'");

            var created = hub.DesktopSpaces.CreateSpace("Studio");
            var swStudio = hub.DesktopSpaces.SwitchToSpace(
                created.Id,
                applyWidgetLayout: id => hub.WidgetLayout.SwitchLayout(id),
                ensureWidgetLayout: id => hub.WidgetLayout.EnsureLayoutExists(id));
            Assert(swStudio.Success && hub.WidgetLayout.ActiveLayout.LayoutId == created.WidgetLayoutId,
                "Switching to newly created space must activate its isolated widget layout");

            var rb = hub.DesktopSpaces.RollbackLastSwitch(
                applyWidgetLayout: id =>
                {
                    hub.WidgetLayout.EnsureLayoutExists(id);
                    hub.WidgetLayout.SwitchLayout(id);
                });
            Assert(rb.Success && hub.WidgetLayout.ActiveLayout.LayoutId == "space-work",
                "Rollback must restore previous space's isolated widget layout");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.29 (#16): Quick Wheel Nested Submenu Child Wedge Editor, Persistence, Safety & Mock Routing ====================

    public static void TestV3029QuickWheelNestedSubmenuEditorPersistenceRoutingAndRender(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_dev7_qw_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            LocalizationService.Instance.Language = "tr";
            var wheelSvc = new QuickWheelService(tempDir, enabled: false);
            var gestureSvc = new MouseGestureService(tempDir, enabled: false);
            var studio = new QuickWheelStudioView(wheelSvc, gestureSvc);

            // 1. Default global profile & Media submenu preserved at root wedge #2
            Assert(studio.CurrentSubmenuDepth == 0 && studio.CurrentLevelWedgeCount == 8,
                $"Expected root depth 0 / 8 wedges, got depth={studio.CurrentSubmenuDepth} count={studio.CurrentLevelWedgeCount}");
            Assert(studio.EnterSubmenuAtWedge(2), "Must enter default Media submenu at root wedge #2");
            Assert(studio.CurrentSubmenuDepth == 1 && studio.CurrentLevelWedgeCount == 4,
                $"Default Media submenu must be depth 1 with 4 wedges, got depth={studio.CurrentSubmenuDepth} count={studio.CurrentLevelWedgeCount}");
            Assert(studio.PreviewCanvas.RenderedWedgeCount == 4, "Preview canvas must render 4 submenu child wedges");
            Assert(studio.CurrentBreadcrumbText.Contains("Medya", StringComparison.OrdinalIgnoreCase),
                $"Breadcrumb must display Media submenu context: '{studio.CurrentBreadcrumbText}'");

            var defaultMediaChildren = studio.GetCurrentLevelWedgesSnapshot();
            Assert(defaultMediaChildren[0].ActionTarget == "play-pause" &&
                   defaultMediaChildren[1].ActionTarget == "next" &&
                   defaultMediaChildren[2].ActionTarget == "mute" &&
                   defaultMediaChildren[3].ActionTarget == "previous",
                "Default Media submenu 4 child actions must be preserved");

            // 2. 4/6/8/12 validation at submenu level: reject 5/7, accept 6 -> add child wedge & edit label/icon/action
            Assert(!studio.SetCurrentLevelWedgeCount(5) && !studio.SetCurrentLevelWedgeCount(7),
                "Unsupported submenu wedge counts (5, 7) must be rejected");
            Assert(studio.SetCurrentLevelWedgeCount(6) && studio.CurrentLevelWedgeCount == 6 && studio.PreviewCanvas.RenderedWedgeCount == 6,
                "Submenu wedge count change to 6 must update model and preview");

            int newSlot = studio.SelectOrExpandEmptyChildSlot();
            Assert(newSlot == 4, $"Expected first empty child slot at index 4, got {newSlot}");

            // Reject unsafe actions inside nested submenu
            Assert(!studio.ApplyWedgeEdits("BadShell", QuickWheelActionKind.LaunchApp, @"C:\Windows\System32\powershell.exe", "IconApp"),
                "Nested child wedge must reject shell executable");
            Assert(!studio.ApplyWedgeEdits("BadUrl", QuickWheelActionKind.OpenUrl, "javascript:alert(1)", "IconLink"),
                "Nested child wedge must reject javascript: URL");
            Assert(!studio.ApplyWedgeEdits("BadKey", QuickWheelActionKind.SafeHotkey, "Win+L", "IconKeyboard"),
                "Nested child wedge must reject Win+L");

            // Save safe child wedge with custom label + icon
            Assert(studio.ApplyWedgeEdits("Ses Artır", QuickWheelActionKind.MediaControl, "volume-up", "IconVolume"),
                "Safe child wedge edit must succeed");
            var editedChild = studio.GetSelectedWedgeSnapshot();
            Assert(editedChild is not null && editedChild.LabelTr == "Ses Artır" &&
                   editedChild.IconKey == "IconVolume" && editedChild.ActionTarget == "volume-up",
                "Edited child wedge label, icon, and target must match");

            // 3. Nested depth-2 & depth-3 submenus + strict MaxSubmenuDepth (3) guard
            studio.SelectWedgeForEdit(5);
            Assert(studio.CreateNestedSubmenuOnSelectedWedge("Araçlar ▸", "IconSliders", childWedgeCount: 4, enterImmediately: true),
                "Depth-2 nested submenu creation & entry must succeed");
            Assert(studio.CurrentSubmenuDepth == 2 && studio.CurrentLevelWedgeCount == 4,
                $"Expected depth 2 with 4 wedges, got depth={studio.CurrentSubmenuDepth} count={studio.CurrentLevelWedgeCount}");
            Assert(studio.ApplyWedgeEdits("Dokümanlar", QuickWheelActionKind.OpenUrl, "https://example.org/docs", "IconLink"),
                "Depth-2 child wedge safe HTTPS URL edit must succeed");

            // Create depth-3 submenu on slot 1 of depth-2
            studio.SelectWedgeForEdit(1);
            Assert(studio.CreateNestedSubmenuOnSelectedWedge("Derin ▸", "IconWorkspace", childWedgeCount: 4, enterImmediately: true),
                "Depth-3 nested submenu creation & entry must succeed");
            Assert(studio.CurrentSubmenuDepth == 3, $"Expected depth 3, got {studio.CurrentSubmenuDepth}");
            Assert(studio.ApplyWedgeEdits("Ayarlar", QuickWheelActionKind.Ik4rusAction, "settings", "IconSliders"),
                "Depth-3 leaf action edit must succeed");

            // At depth 3 (MaxSubmenuDepth), creating another nested submenu MUST be rejected!
            studio.SelectWedgeForEdit(2);
            Assert(!studio.CreateNestedSubmenuOnSelectedWedge("TooDeep", "IconSpark", childWedgeCount: 4, enterImmediately: true),
                "Submenu creation beyond MaxSubmenuDepth (3) must be blocked");
            Assert(!studio.ApplyWedgeEdits("TooDeep", QuickWheelActionKind.Submenu, string.Empty, "IconSpark"),
                "Setting ActionKind=Submenu at MaxSubmenuDepth must be blocked");

            // Delete/clear a child wedge cleanly
            studio.SelectWedgeForEdit(0);
            Assert(studio.ClearSelectedWedge(), "Clearing depth-3 child wedge must succeed");
            var cleared = studio.GetSelectedWedgeSnapshot();
            Assert(cleared is not null && cleared.ActionKind == QuickWheelActionKind.None && string.IsNullOrEmpty(cleared.ActionTarget),
                "Cleared child wedge must reset to ActionKind.None");

            // Re-populate slot 0 so persistence & routing tests verify depth-3 action too
            Assert(studio.ApplyWedgeEdits("Ayarlar", QuickWheelActionKind.Ik4rusAction, "settings", "IconSliders"),
                "Re-editing cleared depth-3 child slot must succeed");

            // 4. Back navigation, breadcrumb jump & profile context switch reset
            Assert(studio.NavigateSubmenuBack() && studio.CurrentSubmenuDepth == 2, "Back must return from depth 3 to 2");
            Assert(studio.NavigateSubmenuBack() && studio.CurrentSubmenuDepth == 1, "Back must return from depth 2 to 1");
            studio.NavigateToSubmenuDepth(0);
            Assert(studio.CurrentSubmenuDepth == 0 && studio.CurrentLevelWedgeCount == 8, "Breadcrumb jump to depth 0 must return to root");

            Assert(studio.SelectProfileById("app-vscode") && studio.CurrentSubmenuDepth == 0 && studio.CurrentLevelWedgeCount == 6,
                "Switching to VS Code profile must reset submenu depth and display 6 wedges");
            Assert(studio.SelectProfileById("global-default") && studio.CurrentLevelWedgeCount == 8,
                "Switching back to Global profile must restore 8-wedge root context");

            // 5. Malformed cycle & ID-cycle prevention in validator and TrySaveProfile
            var cyclicProfile = wheelSvc.ResolveProfileForApp(null);
            var cyclicWedge = new QuickWheelWedge
            {
                Id = "cyc-1",
                LabelTr = "Cycle",
                LabelEn = "Cycle",
                ActionKind = QuickWheelActionKind.Submenu
            };
            cyclicWedge.SubmenuWedges.Add(cyclicWedge);
            cyclicProfile.Wedges[0] = cyclicWedge;
            Assert(!QuickWheelActionSafetyValidator.ValidateProfileTree(cyclicProfile).IsAllowed,
                "ValidateProfileTree must reject self-referential submenu cycle");
            Assert(!wheelSvc.TrySaveProfile(cyclicProfile, out _, out string? cycErr) && !string.IsNullOrEmpty(cycErr),
                "TrySaveProfile must reject cyclic submenu without corrupting disk");

            var idCycleProfile = wheelSvc.ResolveProfileForApp(null);
            idCycleProfile.Wedges[0] = new QuickWheelWedge
            {
                Id = "dup-ancestor",
                LabelTr = "Parent",
                LabelEn = "Parent",
                ActionKind = QuickWheelActionKind.Submenu,
                SubmenuWedges =
                [
                    new QuickWheelWedge { Id = "dup-ancestor", LabelTr = "Child", LabelEn = "Child", ActionKind = QuickWheelActionKind.None },
                    QuickWheelService.CreateEmptyWedge(2),
                    QuickWheelService.CreateEmptyWedge(3),
                    QuickWheelService.CreateEmptyWedge(4)
                ]
            };
            Assert(!wheelSvc.TrySaveProfile(idCycleProfile, out _, out _),
                "TrySaveProfile must reject ancestor-descendant ID cycle");

            // 6. Persistence reload from disk preserves full 3-level nested tree
            var reloadedSvc = new QuickWheelService(tempDir, enabled: true);
            var reloadedStudio = new QuickWheelStudioView(reloadedSvc, gestureSvc);
            Assert(reloadedStudio.EnterSubmenuAtWedge(2) && reloadedStudio.CurrentLevelWedgeCount == 6,
                "Reloaded Media submenu must retain 6 child wedges");
            var reloadedChildren = reloadedStudio.GetCurrentLevelWedgesSnapshot();
            Assert(reloadedChildren[4].ActionTarget == "volume-up" && reloadedChildren[4].IconKey == "IconVolume",
                "Reloaded depth-1 child wedge must persist label/icon/action");
            Assert(reloadedStudio.EnterSubmenuAtWedge(5) && reloadedStudio.CurrentSubmenuDepth == 2,
                "Reloaded depth-2 submenu must open cleanly");
            Assert(reloadedStudio.GetCurrentLevelWedgesSnapshot()[0].ActionTarget == "https://example.org/docs",
                "Reloaded depth-2 child HTTPS URL must persist");
            Assert(reloadedStudio.EnterSubmenuAtWedge(1) && reloadedStudio.CurrentSubmenuDepth == 3,
                "Reloaded depth-3 submenu must open cleanly");
            Assert(reloadedStudio.GetCurrentLevelWedgesSnapshot()[0].ActionTarget == "settings",
                "Reloaded depth-3 child action must persist");

            // 7. Runtime child click/release routing through SharedPointerCoordinator with safe synthetic mocks (ZERO OS hook)
            var mon = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "1080p", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
            var hookSrc = new SyntheticPointerInputSource();
            var env = new SyntheticPointerEnvironment { Monitors = { mon }, Foreground = new("notepad", false, false, false) };
            var adapters = new RecordingPointerAdapters();
            var executor = new ValidatedPointerActionExecutor(adapters, adapters, adapters, adapters, adapters);
            var corners = new SmartCornersService(tempDir, enabled: false);
            var spotlight = new SpotlightCursorService(tempDir, enabled: false);

            using (var coord = new SharedPointerCoordinator(hookSrc, env, reloadedSvc, gestureSvc, corners, spotlight, executor))
            {
                // Hold middle button at (960,540) to open root wheel
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Middle, 960, 540, 1000));
                coord.Tick(1250);
                Assert(reloadedSvc.IsSessionOpen && reloadedSvc.SubmenuDepth == 0, "Root wheel must open via synthetic hold");

                // Move East (wedge 2 of 8 = Media submenu) & release middle button -> enters depth 1
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 1080, 540, 1280));
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Middle, 1080, 540, 1300));
                Assert(reloadedSvc.IsSessionOpen && reloadedSvc.SubmenuDepth == 1, "Releasing on Media wedge must open depth-1 submenu");

                // In 6-wedge Media submenu, wedge 5 is at 300 deg (North-West: dx = -104, dy = -60) -> click/release opens depth-2 submenu!
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 856, 480, 1350));
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Left, 856, 480, 1360));
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Left, 856, 480, 1380));
                Assert(reloadedSvc.IsSessionOpen && reloadedSvc.SubmenuDepth == 2, "Clicking depth-2 submenu child wedge must open depth 2");

                // Right-click navigates back from depth 2 -> depth 1, then re-enter depth 2
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, 960, 540, 1400));
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, 960, 540, 1410));
                Assert(reloadedSvc.IsSessionOpen && reloadedSvc.SubmenuDepth == 1, "Right-click must navigate back to depth 1");

                // Re-enter depth 2 (wedge 5 of 6)
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 856, 480, 1430));
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Left, 856, 480, 1440));
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Left, 856, 480, 1450));
                Assert(reloadedSvc.SubmenuDepth == 2, "Re-entering depth 2 must succeed");

                // Click North (wedge 0 of 4 = https://example.org/docs) -> routes through mock URL adapter!
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 960, 420, 1470));
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Left, 960, 420, 1480));
                hookSrc.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Left, 960, 420, 1490));
                Assert(!reloadedSvc.IsSessionOpen && adapters.OpenedUrls.Contains("https://example.org/docs"),
                    "Clicking depth-2 child wedge must execute safe URL action through mock adapter");
            }

            // 8. TR/EN localization, Accessibility & Controlled Dark/Light offscreen render while nested
            foreach (string lang in new[] { "tr", "en" })
            {
                LocalizationService.Instance.Language = lang;
                reloadedStudio.RefreshFromServices();
                Assert(!string.IsNullOrWhiteSpace(reloadedStudio.CurrentBreadcrumbText), $"Breadcrumb empty in {lang}");
            }
            foreach (string themeId in new[] { "pistachio", "porcelain" })
            {
                ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                reloadedStudio.Measure(new Size(860, 620));
                reloadedStudio.Arrange(new Rect(0, 0, 860, 620));
                reloadedStudio.UpdateLayout();
                Assert(reloadedStudio.ActualWidth > 0 && reloadedStudio.PreviewCanvas.ActualWidth > 0,
                    $"QuickWheelStudioView failed offscreen render in {themeId}");
            }
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            reloadedStudio.Dispose();
            studio.Dispose();
        }
        finally
        {
            LocalizationService.Instance.Language = "tr";
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V3.0.30 (#5): Workspace Memory Startup Prompt, Opt-In Adapter, Live Restore UI & Single-Instance ====================

    public static void TestV3030WorkspaceMemoryStartupPromptAndLiveRestoreRouting(Action ensureWpf)
    {
        ensureWpf();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v3_dev7_wm_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            LocalizationService.Instance.Language = "tr";
            var primary = new LayoutMonitorInfo(@"\\.\DISPLAY1", 1, true, new LayoutArea(0, 0, 1920, 1040), 96, 96);
            var side = new LayoutMonitorInfo(@"\\.\DISPLAY2", 2, false, new LayoutArea(1920, 0, 1920, 1040), 120, 120);
            var monitors = new[] { primary, side };

            // 1. Startup argument parser & Win32WorkspaceStartupAdapter executable validator (zero OS registry access!)
            Assert(WorkspaceMemoryStartupCoordinator.HasStartupRestorePromptArgument(["--workspace-restore-prompt"]),
                "Exact --workspace-restore-prompt arg must match");
            Assert(WorkspaceMemoryStartupCoordinator.HasStartupRestorePromptArgument(["--other", "--WORKSPACE-RESTORE-PROMPT"]),
                "Case-insensitive --workspace-restore-prompt arg must match");
            Assert(!WorkspaceMemoryStartupCoordinator.HasStartupRestorePromptArgument(["--smoke-seconds", "5"]),
                "Unrelated args must not trigger workspace restore prompt");

            foreach (string unsafeExe in new[]
            {
                "",
                @"C:\Windows\System32\cmd.exe",
                @"C:\Windows\System32\powershell.exe",
                @"\\fileserver\share\app.exe",
                @"C:\Apps\..\evil.exe",
                @"C:\Apps\startup.ps1",
                @"C:\Apps\IK4RUS.Desktop.exe & calc.exe"
            })
            {
                Assert(!Win32WorkspaceStartupAdapter.ValidateStartupExecutablePath(unsafeExe).IsAllowed,
                    $"Startup executable validator must reject unsafe path: '{unsafeExe}'");
            }
            Assert(Win32WorkspaceStartupAdapter.ValidateStartupExecutablePath(@"C:\Apps\IK4RUS\IK4RUS.Desktop.exe").IsAllowed,
                "Safe rooted .exe path must pass startup executable validator");

            // 2. Single-instance guard mutex + workspace restore prompt message registration (isolated test mutex)
            string testMutex = @"Local\IK4RUS_Dev7_Test_" + Guid.NewGuid().ToString("N");
            using (var gPrimary = new IK4RUS.Desktop.Core.Lifecycle.SingleInstanceGuard(testMutex))
            {
                using var gSecondary = new IK4RUS.Desktop.Core.Lifecycle.SingleInstanceGuard(testMutex);
                Assert(gPrimary.IsPrimaryInstance && !gSecondary.IsPrimaryInstance,
                    "SingleInstanceGuard must enforce primary vs secondary instance");
            }

            // 3. Seed restart-safe persisted snapshot on disk (never stores HWNDs/PIDs)
            var seedStartup = new InMemoryWorkspaceStartupAdapter();
            var seedLauncher = new MockWorkspaceMemoryLauncher();
            using (var seedSvc = new WorkspaceMemoryService(tempDir, seedStartup, seedLauncher, enabled: true))
            {
                var snap = seedSvc.CaptureSnapshot("Dev7 Session",
                [
                    LayoutWindowEntry.Create(new LayoutWindowIdentity(1111, 2111, "Chrome_WidgetWin_1", @"C:\Program Files\Code\Code.exe"),
                        "Repo — VS Code", primary, new LayoutArea(60, 60, 1100, 820)),
                    LayoutWindowEntry.Create(new LayoutWindowIdentity(1112, 2112, "Notepad", @"C:\Windows\System32\notepad.exe"),
                        "Scratch Notes", side, new LayoutArea(1980, 40, 800, 620), windowState: TrackedWindowState.Maximized),
                    LayoutWindowEntry.Create(new LayoutWindowIdentity(1113, 2113, "CabinetWClass", @"C:\Users\Public\Documents"),
                        "Public Docs", primary, new LayoutArea(300, 200, 700, 500)),
                    LayoutWindowEntry.Create(new LayoutWindowIdentity(1114, 2114, "ConsoleWindowClass", @"C:\Windows\System32\powershell.exe"),
                        "Shell", primary, new LayoutArea(100, 100, 600, 400))
                ]);
                Assert(snap is not null && snap.Entries.Count == 4, "Seed snapshot must capture 4 entries");
            }
            string rawJson = File.ReadAllText(Path.Combine(tempDir, "workspace_memory.json"));
            Assert(!rawJson.Contains("1111", StringComparison.Ordinal) && !rawJson.Contains("2111", StringComparison.Ordinal),
                "Persisted workspace_memory.json must never contain HWNDs or PIDs");

            // 4. Reload through SettingsStore + Ik4rusServiceHub + SettingsWindow + V3WorkspaceSuiteView using INJECTED fakes ONLY
            var settingsStore = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settingsStore.Load();
            Assert(!settingsStore.Current.EnableWorkspaceMemory && !settingsStore.Current.WorkspaceMemoryAutoPromptStartup,
                "Workspace Memory and Startup Restore Prompt must default strictly OFF");

            var fakeStartup = new InMemoryWorkspaceStartupAdapter();
            var fakeLauncher = new MockWorkspaceMemoryLauncher();
            var fakeBackend = new DelayedWindowSpawningBackend();

            // Pre-existing reused app A (shifted position) + unrelated Calculator window
            var liveA = LayoutWindowEntry.Create(
                new LayoutWindowIdentity(5101, 8101, "Chrome_WidgetWin_1", @"C:\Program Files\Code\Code.exe"),
                "Repo — VS Code", primary, new LayoutArea(420, 240, 720, 520));
            var unrelated = LayoutWindowEntry.Create(
                new LayoutWindowIdentity(5998, 8998, "CalcFrame", @"C:\Apps\Calculator.exe"),
                "Calculator", primary, new LayoutArea(10, 10, 360, 460));
            fakeBackend.LiveWindows.Add(liveA);
            fakeBackend.LiveWindows.Add(unrelated);

            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(
                settingsStore,
                monSvc,
                workspaceStartupAdapter: fakeStartup,
                workspaceLauncher: fakeLauncher,
                workspaceLayoutBackend: fakeBackend);

            // When disabled, --workspace-restore-prompt MUST NOT enable or launch anything
            var disabledOutcome = WorkspaceMemoryStartupCoordinator.EvaluateStartupPrompt(
                hub.WorkspaceMemory, ["--workspace-restore-prompt"]);
            Assert(disabledOutcome.Status == WorkspaceStartupPromptStatus.Disabled &&
                   fakeLauncher.LaunchedApps.Count == 0 && fakeStartup.SetCallCount == 0,
                "Startup prompt must be ignored when Workspace Memory is disabled");

            // Enable Workspace Memory cleanly (still zero startup adapter mutation!)
            hub.WorkspaceMemory.Configure(enabled: true, requireExplicitConfirmation: true, autoPromptOnStartup: false);
            Assert(fakeStartup.SetCallCount == 0 && !fakeStartup.IsRegistered,
                "Enabling Workspace Memory alone must NOT modify startup registration");

            var suiteView = new V3WorkspaceSuiteView(
                hub.DesktopLayoutMemory,
                hub.DesktopSpaces,
                hub.WorkspaceMemory,
                layoutBackend: fakeBackend,
                monitorProvider: () => monitors,
                retryDelayAsync: (_, _) => Task.CompletedTask,
                restoreOptions: new WorkspaceRestoreSessionOptions(MaxRetryAttempts: 4, RetryDelayMs: 1, RestoreWindowLayout: true));

            // 5. Intentional opt-in startup control in Settings UI -> invokes injected startup adapter ONLY on explicit action
            Assert(suiteView.TrySetStartupRestorePrompt(true) && fakeStartup.SetCallCount == 1 && fakeStartup.IsRegistered,
                "Intentional user opt-in must register startup prompt through injected adapter");
            Assert(suiteView.TrySetStartupRestorePrompt(false) && fakeStartup.SetCallCount == 2 && !fakeStartup.IsRegistered,
                "Intentional user opt-out must unregister startup prompt cleanly");

            // 6. Real --workspace-restore-prompt routing -> opens preview/prompt ONLY, ZERO launches, ZERO placements
            int promptUiOpened = 0;
            var startupOutcome = WorkspaceMemoryStartupCoordinator.EvaluateStartupPrompt(
                hub.WorkspaceMemory,
                ["--workspace-restore-prompt"],
                liveWindows: fakeBackend.LiveWindows,
                openPromptUi: _ =>
                {
                    promptUiOpened++;
                    suiteView.ShowStartupRestorePrompt(fakeBackend.LiveWindows);
                });
            Assert(startupOutcome.Status == WorkspaceStartupPromptStatus.PromptReady &&
                   promptUiOpened == 1 &&
                   suiteView.IsStartupPromptActive &&
                   suiteView.CanExecuteRestore &&
                   fakeLauncher.LaunchedApps.Count == 0 &&
                   fakeLauncher.OpenedFolders.Count == 0 &&
                   fakeBackend.AppliedPlacements.Count == 0,
                "Startup prompt arg must show preview ONLY and NEVER auto-launch or move windows");

            // 7. User declines startup prompt -> honored, zero launches, tokens revoked
            int declinedEvents = 0;
            suiteView.RestoreDeclined += () => declinedEvents++;
            suiteView.DeclineRestorePrompt();
            Assert(declinedEvents == 1 && !suiteView.IsStartupPromptActive && !suiteView.CanExecuteRestore &&
                   fakeLauncher.LaunchedApps.Count == 0 && fakeLauncher.OpenedFolders.Count == 0,
                "Declining startup prompt must cancel cleanly with zero launches");

            // 8. Version-safe dry-run check: mutating snapshot externally after preview invalidates restore
            var previewForStale = suiteView.ShowStartupRestorePrompt(fakeBackend.LiveWindows);
            Assert(previewForStale is not null, "Preview must load");
            var snapReloaded = hub.WorkspaceMemory.GetLatestSnapshot()!;
            hub.WorkspaceMemory.SetEntryEnabled(snapReloaded.Id, snapReloaded.Entries[0].Id, false);
            hub.WorkspaceMemory.SetEntryEnabled(snapReloaded.Id, snapReloaded.Entries[0].Id, true);
            var staleResult = suiteView.ExecuteApprovedRestoreAsync().GetAwaiter().GetResult();
            Assert(!staleResult.Executed && staleResult.Reason == "SnapshotVersionMismatch" &&
                   fakeLauncher.LaunchedApps.Count == 0,
                $"Stale preview must be rejected with SnapshotVersionMismatch, got {staleResult.Reason}");

            // 9. Per-app selection + Approve & Restore + existing window match + bounded retry + partial status + one-use enforcement
            var previewFresh = suiteView.ShowStartupRestorePrompt(fakeBackend.LiveWindows);
            Assert(previewFresh is not null && previewFresh.ReusableCount == 1 && previewFresh.LaunchableCount == 2 && previewFresh.BlockedCount == 1,
                $"Unexpected preview counts: reuse={previewFresh?.ReusableCount} launch={previewFresh?.LaunchableCount} blocked={previewFresh?.BlockedCount}");

            // Explicitly uncheck Folder C (entry index 2) so user decline is honored per-app!
            string folderEntryId = snapReloaded.Entries[2].Id;
            Assert(suiteView.SetPreviewEntryApproval(folderEntryId, false), "Must uncheck Folder C in UI");

            // Spawn Notepad B on retry capture call (fakeBackend.CaptureCalls will advance during ExecuteRestoreSessionAsync)
            int baseCalls = fakeBackend.CaptureCalls;
            var spawnedB = LayoutWindowEntry.Create(
                new LayoutWindowIdentity(6202, 9202, "Notepad", @"C:\Windows\System32\notepad.exe"),
                "Scratch Notes", primary, new LayoutArea(120, 120, 500, 400));
            fakeBackend.SpawnOnCaptureCall[baseCalls + 3] = [spawnedB];

            var liveResult = suiteView.ExecuteApprovedRestoreAsync().GetAwaiter().GetResult();
            Assert(liveResult.Executed && liveResult.Reason == "Completed", $"Authorized restore failed: {liveResult.Reason}");
            Assert(liveResult.ReusedCount == 1 && liveResult.LaunchedCount == 1 && liveResult.PlacedCount == 2,
                $"Expected 1 reused, 1 launched, 2 placed; got reuse={liveResult.ReusedCount} launch={liveResult.LaunchedCount} placed={liveResult.PlacedCount}");
            Assert(liveResult.DeclinedCount == 1 && liveResult.BlockedCount == 1,
                $"Expected 1 declined (Folder C) and 1 blocked (powershell.exe); got declined={liveResult.DeclinedCount} blocked={liveResult.BlockedCount}");
            Assert(fakeLauncher.LaunchedApps.SequenceEqual([@"C:\Windows\System32\notepad.exe"]) && fakeLauncher.OpenedFolders.Count == 0,
                "Only approved safe app (notepad.exe) must launch; declined folder & unsafe shell must not launch");
            Assert(fakeBackend.AppliedPlacements.All(p => p.Id.Handle != unrelated.Id.Handle),
                "Unrelated Calculator window must NEVER be touched");
            Assert(suiteView.WorkspaceRestoreResultText.Contains("Kısmi", StringComparison.OrdinalIgnoreCase),
                $"TR partial status expected, got: '{suiteView.WorkspaceRestoreResultText}'");

            // One-use enforcement: pressing restore again without a new preview must be refused with zero new launches
            var repeatAttempt = suiteView.ExecuteApprovedRestoreAsync().GetAwaiter().GetResult();
            Assert(!repeatAttempt.Executed && repeatAttempt.Reason == "PreviewRequiredBeforeRestore" && fakeLauncher.LaunchedApps.Count == 1,
                "Consumed preview/token must require a fresh preview before any subsequent restore");

            // 10. Bounded retry cancellation through CancelActiveRestore()
            var cancelBackend = new DelayedWindowSpawningBackend();
            var cancelLauncher = new MockWorkspaceMemoryLauncher();
            using var cancelSvc = new WorkspaceMemoryService(tempDir, new InMemoryWorkspaceStartupAdapter(), cancelLauncher, enabled: true);
            var cancelCtsView = new V3WorkspaceSuiteView(
                hub.DesktopLayoutMemory,
                hub.DesktopSpaces,
                cancelSvc,
                layoutBackend: cancelBackend,
                monitorProvider: () => monitors,
                retryDelayAsync: async (_, ct) => await Task.Delay(500, ct),
                restoreOptions: new WorkspaceRestoreSessionOptions(MaxRetryAttempts: 5, RetryDelayMs: 500, RestoreWindowLayout: true));

            LocalizationService.Instance.Language = "en";
            cancelCtsView.ShowStartupRestorePrompt([]);
            var restoreTask = cancelCtsView.ExecuteApprovedRestoreAsync();
            cancelCtsView.CancelActiveRestore();
            var frame = new System.Windows.Threading.DispatcherFrame();
            restoreTask.ContinueWith(_ => cancelCtsView.Dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            var cancelResult = restoreTask.GetAwaiter().GetResult();
            Assert(cancelResult.Reason == "Cancelled", $"Expected Cancelled result, got {cancelResult.Reason}");
            Assert(cancelCtsView.WorkspaceRestoreResultText.Contains("Cancelled", StringComparison.OrdinalIgnoreCase),
                $"EN cancelled status expected, got: '{cancelCtsView.WorkspaceRestoreResultText}'");

            // 11. SettingsWindow hosting + TR/EN + Controlled Dark/Light offscreen render
            using var hk = new GlobalHotkeyService();
            var settingsWin = new SettingsWindow(settingsStore, monSvc, hk, serviceHub: hub);
            settingsWin.ShowWorkspaceRestoreStartupPrompt();
            Assert(settingsWin.V3WorkspaceSuite is not null && settingsWin.V3WorkspaceSuite.IsStartupPromptActive,
                "SettingsWindow.ShowWorkspaceRestoreStartupPrompt must activate startup prompt UI without launching apps");

            foreach (string themeId in new[] { "pistachio", "porcelain" })
            {
                ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                suiteView.ShowStartupRestorePrompt(fakeBackend.LiveWindows);
                suiteView.Measure(new Size(820, 560));
                suiteView.Arrange(new Rect(0, 0, 820, 560));
                suiteView.UpdateLayout();
                Assert(suiteView.ActualWidth > 0 && suiteView.ActualHeight > 0,
                    $"V3WorkspaceSuiteView failed offscreen render in {themeId}");
            }

            settingsWin.Close();
            cancelCtsView.Dispose();
            suiteView.Dispose();
        }
        finally
        {
            LocalizationService.Instance.Language = "tr";
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
