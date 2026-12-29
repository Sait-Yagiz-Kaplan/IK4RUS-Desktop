using System.IO;
using System.Windows;
using IK4RUS.Desktop.Core;
using IK4RUS.Desktop.Core.Corners;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Input;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Spaces;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Core.Workspaces;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;
using IK4RUS.Desktop.Shell.QuickWheel;
using IK4RUS.Desktop.Shell.SettingsUi;
using IK4RUS.Desktop.Shell.Spaces;
using IK4RUS.Desktop.Shell.Spotlight;
using IK4RUS.Desktop.Shell.Switcher;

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
}
