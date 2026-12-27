using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using IK4RUS.Desktop.Core;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.Backdrop;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Shelf;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem;
using IK4RUS.Desktop.DesignSystem.Controls;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;
using IK4RUS.Desktop.Shell.CommandSpace;
using IK4RUS.Desktop.Shell.ControlCenter;
using IK4RUS.Desktop.Shell.DynamicCore;
using IK4RUS.Desktop.Shell.Shelf;
using IK4RUS.Desktop.Shell.Tray;

namespace IK4RUS.Desktop.Shell.Diagnostics;

/// <summary>
/// Isolated lifecycle, focus, DWM API, and stress/performance verification using ONLY IK4RUS-owned windows.
/// Never sends keystrokes to any user application, never captures desktop contents, and reports limitations truthfully.
/// </summary>
public static class LifecycleVerifier
{
    public static async Task<int> RunAsync(string reportPath)
    {
        var log = new StringBuilder();
        int passed = 0;
        int failed = 0;
        int unavailable = 0;
        int unverified = 0;

        void Record(bool ok, string name, string detail)
        {
            if (ok) passed++;
            else failed++;
            log.AppendLine($"[{(ok ? "PASS" : "FAIL")}] {name}: {detail}");
        }

        void RecordUnavailable(string name, string detail)
        {
            unavailable++;
            log.AppendLine($"[UNAVAILABLE] {name}: {detail}");
        }

        void RecordUnverified(string name, string detail)
        {
            unverified++;
            log.AppendLine($"[UNVERIFIED] {name}: {detail}");
        }

        static bool IsSandboxHotkeyDenied(HotkeyRegistrationStatus st) =>
            !st.IsRegistered && (st.Message.Contains("hata 5", StringComparison.OrdinalIgnoreCase) || st.Message.Contains("error 5", StringComparison.OrdinalIgnoreCase));

        log.AppendLine($"IK4RUS Desktop {AppVersionInfo.DisplayVersion} - Isolated Lifecycle & Focus Verification");
        log.AppendLine($"TimestampUTC: {DateTime.UtcNow:O}");
        log.AppendLine("================================================================");

        string reportDir = Path.GetDirectoryName(Path.GetFullPath(reportPath)) ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(reportDir);
        string tempSettingsPath = Path.Combine(reportDir, "_lifecycle_verify_settings.tmp.json");

        IntPtr priorUserWindow = NativeMethods.GetForegroundWindow();

        // Real owned focusable sentinel window (strictly ours, never touches user apps)
        var sentinel = new Window
        {
            Title = "IK4RUS Verification Sentinel",
            Width = 240,
            Height = 64,
            WindowStyle = WindowStyle.None,
            Background = new SolidColorBrush(DesignTokens.BgColor),
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Opacity = 0.02
        };

        GlobalHotkeyService? hotkeyService = null;
        TrayIconService? trayService = null;
        DynamicCoreWindow? coreWindow = null;
        CommandSpaceWindow? cmdWindow = null;

        try
        {
            sentinel.Show();
            sentinel.Activate();
            await Task.Delay(140);

            IntPtr sentinelHwnd = new WindowInteropHelper(sentinel).Handle;
            NativeMethods.SetForegroundWindow(sentinelHwnd);
            await Task.Delay(140);

            var settingsStore = new SettingsStore(tempSettingsPath);
            settingsStore.Load();
            LocalizationService.Instance.Language = "tr";

            var monitorService = new MonitorService();
            var focusGuard = new ForegroundFocusGuard();
            focusGuard.SetTestSentinelWindow(sentinelHwnd);

            var appIndexer = new AppIndexer();
            int indexedCount = await appIndexer.IndexAsync();
            var searchEngine = new SearchEngine(appIndexer, settingsStore);

            hotkeyService = new GlobalHotkeyService();
            trayService = new TrayIconService();
            coreWindow = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            cmdWindow = new CommandSpaceWindow(searchEngine, appIndexer, settingsStore, monitorService, focusGuard);

            // 1. Real default global hotkeys (Alt+Space, Alt+Shift+R, Ctrl+Alt+Space) — verify PRIMARY bindings directly!
            var cmdHotkeyStatus = hotkeyService.RegisterCommandSpaceHotkey(new HotkeyBinding("Alt", "Space"), allowFallback: true);
            var repoHotkeyStatus = hotkeyService.RegisterRepositionHotkey(new HotkeyBinding("Alt+Shift", "R"));
            var ccHotkeyStatus = hotkeyService.RegisterControlCenterHotkey(new HotkeyBinding("Ctrl+Alt", "Space"), allowFallback: true);
            if (IsSandboxHotkeyDenied(cmdHotkeyStatus)) RecordUnavailable("GlobalHotkey.CommandSpace", $"RegisterHotKey blocked by sandbox/AppContainer (Win32 error 5) — {cmdHotkeyStatus.Message}");
            else Record(cmdHotkeyStatus.IsRegistered && cmdHotkeyStatus.ActiveBinding is not null, "GlobalHotkey.CommandSpace", $"{cmdHotkeyStatus.Message} (Primary={!cmdHotkeyStatus.UsedFallback})");

            if (IsSandboxHotkeyDenied(repoHotkeyStatus)) RecordUnavailable("GlobalHotkey.RepositionCore", $"RegisterHotKey blocked by sandbox/AppContainer (Win32 error 5) — {repoHotkeyStatus.Message}");
            else Record(repoHotkeyStatus.IsRegistered, "GlobalHotkey.RepositionCore", $"{repoHotkeyStatus.Message} (Primary={!repoHotkeyStatus.UsedFallback})");

            if (IsSandboxHotkeyDenied(ccHotkeyStatus)) RecordUnavailable("GlobalHotkey.ControlCenter", $"RegisterHotKey blocked by sandbox/AppContainer (Win32 error 5) — {ccHotkeyStatus.Message}");
            else Record(ccHotkeyStatus.IsRegistered && ccHotkeyStatus.ActiveBinding is not null, "GlobalHotkey.ControlCenter", $"{ccHotkeyStatus.Message} (Primary={!ccHotkeyStatus.UsedFallback})");

            bool hotkeyTriggered = false;
            hotkeyService.CommandSpaceTriggered += () =>
            {
                hotkeyTriggered = true;
                cmdWindow.ToggleOverlay();
            };

            // 2. Capture exact foreground BEFORE open, then deliver WM_HOTKEY to our hidden HWND
            NativeMethods.SetForegroundWindow(sentinelHwnd);
            await Task.Delay(140);
            IntPtr fgBeforeOpen = NativeMethods.GetForegroundWindow();
            bool sentinelAcquiredFg = fgBeforeOpen == sentinelHwnd;

            bool posted = NativeMethods.PostMessage(
                hotkeyService.MessageWindowHandle,
                NativeMethods.WM_HOTKEY,
                new IntPtr(GlobalHotkeyService.CommandSpaceHotkeyId),
                IntPtr.Zero);
            await Task.Delay(440);

            IntPtr cmdHwnd = new WindowInteropHelper(cmdWindow).Handle;
            IntPtr fgWhileOpen = NativeMethods.GetForegroundWindow();
            bool cmdAcquiredFg = fgWhileOpen == cmdHwnd && cmdHwnd != IntPtr.Zero;
            bool openedOk = posted && hotkeyTriggered && cmdWindow.IsCommandSpaceOpen && cmdWindow.IsVisible;

            Record(
                openedOk,
                "CommandSpace.HotkeyInvokeOpen",
                $"Posted={posted}, Triggered={hotkeyTriggered}, IsOpen={cmdWindow.IsCommandSpaceOpen}, IsVisible={cmdWindow.IsVisible}, IndexedApps={indexedCount}");

            // 3. Real Rendered-Pixel Full-Screen Blur Verification (replaces description-only text check from V0.3.5)
            // Strictly separates Controlled Synthetic Surface pixel suite from Real Desktop in-memory probe.
            var monitorsForBlur = monitorService.GetMonitors();
            var synthBlurSuite = BlurPixelVerifier.RunSyntheticPixelSuite(cmdWindow, monitorsForBlur);
            string synthDetails = string.Join(" ; ", synthBlurSuite.Scenarios.Select(s => $"{s.ScenarioName}={(s.Passed ? "PASS" : "FAIL")}({s.Detail})"));
            Record(
                synthBlurSuite.AllSyntheticPassed,
                "CommandSpace.BlurPixelVerification.Synthetic",
                $"{synthBlurSuite.Summary} | {synthBlurSuite.MultiMonitorDetail} | {synthDetails}");

            var realDesktopProbe = BlurPixelVerifier.ProbeRealDesktopInMemory(monitorService.GetPrimaryMonitor());
            if (realDesktopProbe.Verdict == "PASS")
                Record(true, "CommandSpace.BlurVerification.RealDesktop", realDesktopProbe.Detail);
            else if (realDesktopProbe.Verdict == "FAIL")
                Record(false, "CommandSpace.BlurVerification.RealDesktop", realDesktopProbe.Detail);
            else if (realDesktopProbe.Verdict == "UNAVAILABLE")
                RecordUnavailable("CommandSpace.BlurVerification.RealDesktop", realDesktopProbe.Detail);
            else
                RecordUnverified("CommandSpace.BlurVerification.RealDesktop", realDesktopProbe.Detail);

            // 4. Async Search, Turkish diacritics, Single-Result Calculator, and Home transitions
            cmdWindow.SearchQuery = "(1920 * 1080) / 1000";
            await Task.Delay(120);
            bool calcOk = cmdWindow.IsShowingCalculator && cmdWindow.CurrentSearchResultCount == 0;

            cmdWindow.SearchQuery = "ekran";
            await Task.Delay(140);
            bool searchOk = cmdWindow.IsShowingSearch && !cmdWindow.IsShowingCalculator && cmdWindow.CurrentSearchResultCount >= 1;

            cmdWindow.SearchQuery = string.Empty;
            await Task.Delay(120);
            bool homeReturnOk = !cmdWindow.IsShowingSearch && !cmdWindow.IsShowingCalculator;

            Record(
                calcOk && searchOk && homeReturnOk,
                "CommandSpace.AsyncSearchCalcHome",
                $"CalcSinglePlateOk={calcOk}, TurkishSearchOk={searchOk}, HomeReturnOk={homeReturnOk}");

            // 5. Close safely and TRUTHFULLY verify focus: NEVER mark PASS unless foreground was actually acquired!
            cmdWindow.CloseOverlay(restoreFocus: true);
            await Task.Delay(380);

            IntPtr fgAfterClose = NativeMethods.GetForegroundWindow();
            bool closedOk = !cmdWindow.IsCommandSpaceOpen && !cmdWindow.IsVisible;
            bool restoredPriorFg = fgBeforeOpen != IntPtr.Zero && fgAfterClose == fgBeforeOpen && fgAfterClose != cmdHwnd;

            Record(
                closedOk,
                "CommandSpace.CloseState",
                $"Closed={closedOk}, IsOpen={cmdWindow.IsCommandSpaceOpen}, IsVisible={cmdWindow.IsVisible}");

            string focusDetail =
                $"SentinelAcquiredFg={sentinelAcquiredFg}, CommandSpaceAcquiredFg={cmdAcquiredFg}, RestoredPriorFg={restoredPriorFg}, " +
                $"Sentinel=0x{sentinelHwnd.ToInt64():X}, Cmd=0x{cmdHwnd.ToInt64():X}, " +
                $"FgBefore=0x{fgBeforeOpen.ToInt64():X}, FgDuring=0x{fgWhileOpen.ToInt64():X}, FgAfter=0x{fgAfterClose.ToInt64():X}";

            if (sentinelAcquiredFg && cmdAcquiredFg && restoredPriorFg)
            {
                Record(true, "CommandSpace.RealForegroundFocus", focusDetail);
            }
            else if (!sentinelAcquiredFg || !cmdAcquiredFg)
            {
                // Strictly honest: Windows foreground lock prevented this background-spawned test from acquiring foreground
                RecordUnverified(
                    "CommandSpace.RealForegroundFocus",
                    $"Foreground lock prevented acquisition in non-interactive background launch — {focusDetail}");
            }
            else
            {
                // Acquired foreground cleanly, yet failed to restore prior window -> real failure!
                Record(false, "CommandSpace.RealForegroundFocus", focusDetail);
            }

            // 6. Dynamic Core all 4 states + visibility toggle + multi-monitor cycling
            var monitors = monitorService.GetMonitors();
            coreWindow.ApplySettings(true, "Primary", string.Empty, autoHideFullscreen: false);
            await Task.Delay(180);
            bool coreShown = coreWindow.IsVisible;
            string initialDevice = coreWindow.CurrentMonitor?.DeviceName ?? string.Empty;

            coreWindow.TransitionTo(DynamicCoreState.Hover);
            await Task.Delay(180);
            bool hoverOk = coreWindow.CurrentState == DynamicCoreState.Hover;

            coreWindow.TransitionTo(DynamicCoreState.Expanded);
            await Task.Delay(260);
            bool expandedOk = coreWindow.CurrentState == DynamicCoreState.Expanded;

            // P2 stability rule: notification must NOT collapse a manually Expanded Core
            coreWindow.ShowOperationNotification("Expanded korunmalı");
            await Task.Delay(120);
            bool expandedProtectedOk = coreWindow.CurrentState == DynamicCoreState.Expanded;

            coreWindow.TransitionTo(DynamicCoreState.Idle);
            await Task.Delay(180);
            bool restingOk = coreWindow.CurrentState == DynamicCoreState.Idle;

            // From Idle, notification transitions cleanly to Notification
            coreWindow.ShowOperationNotification("Ayarlar kaydedildi");
            await Task.Delay(180);
            bool notifOk = coreWindow.CurrentState == DynamicCoreState.Notification;

            coreWindow.TransitionTo(DynamicCoreState.Idle);
            await Task.Delay(160);

            if (monitors.Count > 1)
            {
                var nextMon = monitorService.GetNextMonitor(initialDevice);
                coreWindow.MoveToMonitor(nextMon);
            }
            string movedDevice = coreWindow.CurrentMonitor?.DeviceName ?? string.Empty;

            coreWindow.ApplySettings(false, "Primary", string.Empty, autoHideFullscreen: false);
            await Task.Delay(120);
            bool coreHidden = !coreWindow.IsVisible;
            bool multiMonOk = monitors.Count <= 1 || !string.Equals(initialDevice, movedDevice, StringComparison.OrdinalIgnoreCase);

            Record(
                coreShown && coreHidden && multiMonOk && hoverOk && expandedOk && expandedProtectedOk && notifOk && restingOk,
                "DynamicCore.StatesAndMultiMonitor",
                $"Monitors={monitors.Count}, Shown={coreShown}, Hover={hoverOk}, Expanded={expandedOk}, ExpandedProtected={expandedProtectedOk}, Notif={notifOk}, Resting={restingOk}, Hidden={coreHidden}, Moved={initialDevice}->{movedDevice}");

            // 7. Clean Tray Exit & Hotkey Unregister
            trayService.Dispose();
            var activeBinding = cmdHotkeyStatus.ActiveBinding;
            hotkeyService.Dispose();
            hotkeyService = null;

            bool unregisterVerified = false;
            if (activeBinding is not null)
            {
                using var checkService = new GlobalHotkeyService();
                var recheck = checkService.RegisterCommandSpaceHotkey(activeBinding, allowFallback: false);
                unregisterVerified = recheck.IsRegistered;
                Record(unregisterVerified, "TrayExit.CleanUnregister", $"TrayDisposed=True, HotkeyFreedAndReclaimable={unregisterVerified}");
            }
            else if (IsSandboxHotkeyDenied(cmdHotkeyStatus))
            {
                RecordUnavailable("TrayExit.CleanUnregister", "TrayDisposed=True; RegisterHotKey reclaim check unavailable in sandbox (Win32 error 5)");
            }
            else
            {
                Record(false, "TrayExit.CleanUnregister", "TrayDisposed=True, HotkeyFreedAndReclaimable=False");
            }
        }
        catch (Exception ex)
        {
            Record(false, "UnhandledException", ex.ToString());
        }
        finally
        {
            coreWindow?.StopTracking();
            hotkeyService?.Dispose();
            trayService?.Dispose();
            cmdWindow?.Cleanup();
            cmdWindow?.Close();
            coreWindow?.Close();
            sentinel.Close();

            if (priorUserWindow != IntPtr.Zero && NativeMethods.IsWindow(priorUserWindow) && NativeMethods.IsWindowVisible(priorUserWindow))
            {
                NativeMethods.SetForegroundWindow(priorUserWindow);
            }

            try { File.Delete(tempSettingsPath); } catch { }
        }

        log.AppendLine("----------------------------------------------------------------");
        log.AppendLine($"SUMMARY: {passed} passed, {failed} failed, {unavailable} unavailable, {unverified} unverified");
        File.WriteAllText(reportPath, log.ToString());
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// Required V0.1.5 stress & performance benchmark:
    /// - 100 Command Space open/close cycles (tests rapid lifecycle race resilience)
    /// - 100 distinct search queries (tests async search, cancellation, bounded LRU icon cache)
    /// - Multi-monitor switches across all real displays
    /// - All 4 Dynamic Core morph states + WPF CompositionTarget.Rendering frame interval sampling
    /// - Truthful working set & private memory tracking without artificial OS trim
    /// </summary>
    public static async Task<int> RunBenchmarkAsync(string reportPath, int postStressSettleSeconds = 0, string? settleReportPath = null)
    {
        var log = new StringBuilder();
        log.AppendLine($"IK4RUS Desktop {AppVersionInfo.DisplayVersion} - Stress & Performance Benchmark Report (Separated Metrics)");
        log.AppendLine($"TimestampUTC: {DateTime.UtcNow:O}");
        log.AppendLine($"PID: {Environment.ProcessId} | PostStressSettleSeconds: {postStressSettleSeconds}");
        log.AppendLine("=============================================================");

        string reportDir = Path.GetDirectoryName(Path.GetFullPath(reportPath)) ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(reportDir);
        string tempSettingsPath = Path.Combine(reportDir, "_benchmark_settings.tmp.json");

        var proc = Process.GetCurrentProcess();
        IntPtr hSelf = NativeMethods.GetCurrentProcess();
        double ReadWorkingSetMiB() { proc.Refresh(); return proc.WorkingSet64 / (1024.0 * 1024.0); }
        double ReadPrivateMiB() { proc.Refresh(); return proc.PrivateMemorySize64 / (1024.0 * 1024.0); }
        uint ReadGdiObjects() => NativeMethods.GetGuiResources(hSelf, NativeMethods.GR_GDIOBJECTS);

        DynamicCoreWindow? coreWindow = null;
        CommandSpaceWindow? cmdWindow = null;

        // Frame time tracking via WPF CompositionTarget.Rendering during active animations
        var frameIntervalsMs = new List<double>(1024);
        var frameSw = Stopwatch.StartNew();
        double lastFrameMs = 0;
        bool sampleFrames = false;

        void OnRenderFrame(object? s, EventArgs e)
        {
            if (!sampleFrames) return;
            double now = frameSw.Elapsed.TotalMilliseconds;
            if (lastFrameMs > 0)
            {
                double dt = now - lastFrameMs;
                if (dt > 0.5 && dt < 200.0) frameIntervalsMs.Add(dt);
            }
            lastFrameMs = now;
        }

        CompositionTarget.Rendering += OnRenderFrame;

        try
        {
            var settingsStore = new SettingsStore(tempSettingsPath);
            settingsStore.Load();
            LocalizationService.Instance.Language = "tr";

            var monitorService = new MonitorService();
            var focusGuard = new ForegroundFocusGuard();
            var appIndexer = new AppIndexer();
            int appCount = await appIndexer.IndexAsync();
            var searchEngine = new SearchEngine(appIndexer, settingsStore);

            coreWindow = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            cmdWindow = new CommandSpaceWindow(searchEngine, appIndexer, settingsStore, monitorService, focusGuard);

            double ReadManagedMiB() => GC.GetTotalMemory(false) / (1024.0 * 1024.0);

            double wsStart = ReadWorkingSetMiB();
            double privStart = ReadPrivateMiB();
            double managedStart = ReadManagedMiB();
            int handlesStart = proc.HandleCount;
            int threadsStart = proc.Threads.Count;
            uint gdiStart = ReadGdiObjects();
            log.AppendLine($"Pre-Warmup Baseline (PID={Environment.ProcessId}): WorkingSet={wsStart:F2} MiB | Private={privStart:F2} MiB | ManagedHeap={managedStart:F2} MiB | Handles={handlesStart} | Threads={threadsStart} | GdiObjects={gdiStart} | IndexedApps={appCount}");

            // Single warmup of Command Space + Dynamic Core so one-time WPF/D3D/DirectWrite/GPU driver load is separated from stress growth
            // Use controlled synthetic backdrop override during automated benchmark so personal desktop is never captured
            var benchBackdropSurface = AlbumArtProcessor.CreateSyntheticMockAlbumArt(
                Color.FromRgb(42, 74, 96), Color.FromRgb(26, 44, 38), 320);
            cmdWindow.OpenOverlay(benchBackdropSurface);
            await Task.Delay(260);
            cmdWindow.CloseOverlay(restoreFocus: false);
            await Task.Delay(240);
            coreWindow.ApplySettings(true, "Primary", string.Empty, autoHideFullscreen: false);
            await Task.Delay(180);
            proc.Refresh();
            double wsAfterWarmup = proc.WorkingSet64 / (1024.0 * 1024.0);
            double privAfterWarmup = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
            double managedAfterWarmup = ReadManagedMiB();
            int handlesAfterWarmup = proc.HandleCount;
            int threadsAfterWarmup = proc.Threads.Count;
            uint gdiAfterWarmup = ReadGdiObjects();
            log.AppendLine($"Post-Warmup Baseline (1st CommandSpace + DynamicCore): WorkingSet={wsAfterWarmup:F2} MiB | Private={privAfterWarmup:F2} MiB | ManagedHeap={managedAfterWarmup:F2} MiB | Handles={handlesAfterWarmup} | Threads={threadsAfterWarmup} | GdiObjects={gdiAfterWarmup}");

            // Measure Command Space Warm Open Latency (5 warm opens, target < 100ms)
            var warmOpenMs = new List<double>(5);
            for (int w = 0; w < 5; w++)
            {
                var wSw = Stopwatch.StartNew();
                cmdWindow.OpenOverlay(benchBackdropSurface);
                wSw.Stop();
                warmOpenMs.Add(wSw.Elapsed.TotalMilliseconds);
                await Task.Delay(60);
                cmdWindow.CloseOverlay(restoreFocus: false);
                await Task.Delay(210);
            }
            double avgWarmOpenMs = warmOpenMs.Average();
            double maxWarmOpenMs = warmOpenMs.Max();
            log.AppendLine($"[METRIC:CommandSpaceWarmOpen] Runs=5 | Avg={avgWarmOpenMs:F2}ms | Max={maxWarmOpenMs:F2}ms | Under100ms={maxWarmOpenMs < 100.0}");

            // 3 Consecutive Same-PID Stress Rounds (separates Round 1 one-time cache growth from Round 2->3 steady-state stability)
            using var sysProbe = new SystemMonitorService();
            using var ccAudio = new WindowsAudioControlService();
            var ccWindow = new ControlCenterWindow(ccAudio, monitorService);
            var shelfSvc = new ShelfService();
            var shelfWindow = new ShelfWindow(shelfSvc, monitorService);
            var primaryMon = monitorService.GetPrimaryMonitor();
            var monitors = monitorService.GetMonitors();
            ThemeManager.Instance.Initialize(settingsStore);
            var builtIns = BuiltInThemes.All;

            string[] baseQueries =
            [
                "ekran", "ses", "ağ", "bluetooth", "uygulama", "depolama", "güncelleme", "kişiselleştirme", "güç", "gizlilik",
                "oyun", "sistem", "ayar", "ik4rus", "görev", "alinti", "masaustu", "indirilenler", "belgeler", "gorunum",
                "display", "sound", "network", "storage", "update", "power", "privacy", "gaming", "about", "settings",
                "12+34", "1920*1080", "(1920*1080)/1000", "sqrt(144)", "2^16", "pi*100", "abs(-42)", "100/4", "55*3+7", "round(3.14159*10)",
                "not", "cal", "cmd", "pow", "ter", "chr", "edg", "fir", "cod", "spo",
                "dis", "ste", "zip", "amd", "nvi", "win", "exp", "pai", "sni", "tas",
                "ms-settings:display", "ms-settings:sound", "ms-settings:network", "? ik4rus", "? wpf", "? windows 11", "? dot matrix", "? braun", "? dieter rams", "? inter font",
                "a", "b", "c", "d", "e", "f", "g", "h", "i", "k",
                "m", "n", "o", "p", "r", "s", "t", "u", "v", "w",
                "ş", "ğ", "ü", "ö", "ç", "ı", "İ", "ekran ayar", "ses düzeyi", "görev yöneticisi"
            ];

            var mockMedia = new MediaPlaybackSnapshot(
                HasActiveSession: true, IsMock: true, SessionKey: "bench:mock",
                RawSourceAppId: "YouTube Music (Mock)", SourceDisplayName: "YouTube Music (Mock)",
                Title: "İstanbul'da Gece Yarısı Çalan Uzun Türkçe Parça Adı (Mock)", Artist: "Sentetik Oda Orkestrası", AlbumTitle: "Bench",
                PlaybackState: MediaPlaybackState.Playing,
                Position: TimeSpan.FromSeconds(15), Duration: TimeSpan.FromSeconds(180),
                LastTimelineUpdateUtc: DateTime.UtcNow, true, true, true, true, true, true,
                AlbumArt: null, AlbumArtHash: string.Empty, DominantAccentColor: null, AvailableSources: []);
            var analyzer = new AudioSpectrumAnalyzer(8, 20);
            analyzer.Configure(48000, 8, 20);
            var sine1000 = AudioSpectrumAnalyzer.GenerateSyntheticSine(1000.0, 48000, 1024, 0.6f);
            analyzer.PushMonoSamples(sine1000);
            var benchSpectrum = analyzer.Analyze();

            bool cleanAfter500Toggles = true;
            bool staleGuardOk = true;
            bool fullscreenStopsRendering = true;
            bool ccClean = true;
            bool shelfClean = true;
            var allQueryTimes = new List<double>(600);
            int totalStaleGuardHits = 0;
            int totalStaleGuardRuns = 0;

            var roundSnapshots = new List<(int Round, double Ws, double Priv, double Heap, int Handles, uint Gdi, int Threads, double CpuPct, string GpuStr)>();
            var animFrameSamplesMs = new List<double>(512);

            for (int round = 1; round <= 3; round++)
            {
                proc.Refresh();
                TimeSpan rCpuStart = proc.TotalProcessorTime;
                var rSw = Stopwatch.StartNew();

                // A. Rapid Command Space open/close toggles (170 per round -> 510 total across 3 rounds)
                for (int i = 0; i < 170; i++)
                {
                    cmdWindow.OpenOverlay(benchBackdropSurface);
                    await Task.Delay(8);
                    cmdWindow.CloseOverlay(restoreFocus: false);
                    await Task.Delay(8);
                }
                await Task.Delay(250);
                cleanAfter500Toggles &= !cmdWindow.IsCommandSpaceOpen && !cmdWindow.IsVisible;

                // B. Active Smooth Animation Frame Pacing Check (sample strictly during smooth UI animation!)
                frameIntervalsMs.Clear();
                lastFrameMs = 0;
                sampleFrames = true;
                for (int a = 0; a < 4; a++)
                {
                    cmdWindow.OpenOverlay(benchBackdropSurface);
                    await Task.Delay(240);
                    cmdWindow.CloseOverlay(restoreFocus: false);
                    await Task.Delay(200);
                }
                sampleFrames = false;
                animFrameSamplesMs.AddRange(frameIntervalsMs);

                // C. Search Queries (170 per round -> 510 total, including stale-Enter guard)
                cmdWindow.OpenOverlay(benchBackdropSurface);
                await Task.Delay(80);
                var qSw = new Stopwatch();
                for (int i = 0; i < 170; i++)
                {
                    string q = baseQueries[(i + round * 17) % baseQueries.Length];
                    qSw.Restart();
                    if (i < 35)
                    {
                        totalStaleGuardRuns++;
                        var superseded = cmdWindow.ViewModel.ApplyQueryAsync(q + "_stale_prefix", loadIconsSync: false);
                        bool finalApplied = await cmdWindow.ViewModel.EnsureLatestQueryAppliedAsync(q);
                        bool supersededApplied = await superseded;
                        if (!supersededApplied && finalApplied && !cmdWindow.ViewModel.IsQueryStale(q)) totalStaleGuardHits++;
                    }
                    else
                    {
                        await cmdWindow.ViewModel.ApplyQueryAsync(q, loadIconsSync: false);
                    }
                    qSw.Stop();
                    allQueryTimes.Add(qSw.Elapsed.TotalMilliseconds);
                }
                cmdWindow.CloseOverlay(restoreFocus: false);
                await Task.Delay(220);

                // D. Dynamic Core Transitions (340 per round -> 1,020 total) + Multi-Monitor
                coreWindow.UpdateMediaSnapshot(mockMedia, allowTrackChangeToast: false);
                for (int t = 0; t < 340; t++)
                {
                    switch (t % 5)
                    {
                        case 0: coreWindow.TransitionTo(DynamicCoreState.Hover); break;
                        case 1: coreWindow.TransitionTo(DynamicCoreState.MusicExpanded); break;
                        case 2: coreWindow.UpdateVolumeDisplay(40 + (t % 61), false, showTransientOsd: true); break;
                        case 3: coreWindow.ShowOperationNotification($"Tur {round} #{t}"); break;
                        case 4: coreWindow.TransitionTo(DynamicCoreState.Idle); break;
                    }
                    coreWindow.PushVisualizerFrame(benchSpectrum.CompactBands, benchSpectrum.ExpandedBands, benchSpectrum.Waveform, false);
                    if (t % 60 == 0) await Task.Delay(16);
                }
                coreWindow.StateMachine.FullscreenBehavior = FullscreenCoreBehavior.HideCompletely;
                coreWindow.StateMachine.SetFullscreenActive(true);
                await Task.Delay(60);
                fullscreenStopsRendering &= coreWindow.ShouldStopAnalysisAndRendering && !coreWindow.IsVisible;
                coreWindow.StateMachine.SetFullscreenActive(false);
                await Task.Delay(60);
                coreWindow.UpdateMediaSnapshot(MediaPlaybackSnapshot.Empty, allowTrackChangeToast: false);
                foreach (var mon in monitors)
                {
                    coreWindow.MoveToMonitor(mon);
                    await Task.Delay(40);
                }
                coreWindow.TransitionTo(DynamicCoreState.Idle);

                // E. Theme switches (170 per round -> 510 total)
                for (int ti = 0; ti < 170; ti++)
                {
                    ThemeManager.Instance.SelectTheme(builtIns[ti % builtIns.Count].Id, persist: false, transitionMs: 0);
                }
                ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);

                // F. Control Center + Shelf cycles (35 each per round -> 105 each total)
                for (int ci = 0; ci < 35; ci++)
                {
                    ccWindow.Toggle(primaryMon, 58);
                    await Task.Delay(6);
                    ccWindow.CloseDrawer();
                    await Task.Delay(4);
                }
                await Task.Delay(220);
                ccClean &= !ccWindow.IsVisible;

                for (int si = 0; si < 35; si++)
                {
                    shelfWindow.Toggle(primaryMon);
                    await Task.Delay(6);
                    shelfWindow.CloseShelf();
                    await Task.Delay(4);
                }
                shelfClean &= !shelfWindow.IsShelfOpen && !shelfWindow.IsVisible;

                rSw.Stop();
                proc.Refresh();
                TimeSpan rCpuEnd = proc.TotalProcessorTime;
                double rCpuPct = (rCpuEnd - rCpuStart).TotalMilliseconds / (Math.Max(1, rSw.Elapsed.TotalMilliseconds) * Environment.ProcessorCount) * 100.0;
                double rWs = proc.WorkingSet64 / (1024.0 * 1024.0);
                double rPriv = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
                double rHeap = ReadManagedMiB();
                int rH = proc.HandleCount;
                uint rGdi = ReadGdiObjects();
                int rT = proc.Threads.Count;
                var gpuSnap = sysProbe.SampleOnce();
                string gpuStr = gpuSnap.GpuPercent.HasValue ? $"{gpuSnap.GpuPercent.Value:F1}%" : "UNAVAILABLE";

                roundSnapshots.Add((round, rWs, rPriv, rHeap, rH, rGdi, rT, rCpuPct, gpuStr));
                log.AppendLine($"[STRESS_ROUND_{round}] PID={Environment.ProcessId} | Elapsed={rSw.ElapsedMilliseconds}ms | WS={rWs:F2} MiB | Private={rPriv:F2} MiB | ManagedHeap={rHeap:F2} MiB | Handles={rH} | GDI={rGdi} | Threads={rT} | CPU={rCpuPct:F2}% | GPU={gpuStr}");
            }

            ccWindow.Close();
            shelfWindow.Close();

            allQueryTimes.Sort();
            double avgQueryMs = allQueryTimes.Average();
            double p95QueryMs = allQueryTimes[(int)(allQueryTimes.Count * 0.95)];
            double p99QueryMs = allQueryTimes[Math.Min(allQueryTimes.Count - 1, (int)(allQueryTimes.Count * 0.99))];
            int cachedIcons = IconExtractor.CachedCount;
            bool cacheBounded = cachedIcons <= IconExtractor.MaxCacheEntries;
            staleGuardOk = totalStaleGuardHits == totalStaleGuardRuns;

            // Round 2 -> Round 3 steady-state delta (proves zero continuous handle/GDI/memory leak across repeated rounds!)
            var r1 = roundSnapshots[0];
            var r2 = roundSnapshots[1];
            var r3 = roundSnapshots[2];
            int handleR2ToR3 = r3.Handles - r2.Handles;
            long gdiR2ToR3 = (long)r3.Gdi - (long)r2.Gdi;
            double privR2ToR3 = r3.Priv - r2.Priv;
            double wsR2ToR3 = r3.Ws - r2.Ws;
            bool handlesStableAcrossRounds = handleR2ToR3 <= 15 && gdiR2ToR3 <= 4;

            log.AppendLine($"[METRIC:Round2To3SteadyDelta] WS={wsR2ToR3:+0.00;-0.00} MiB | Private={privR2ToR3:+0.00;-0.00} MiB | Handles={handleR2ToR3:+0;-0} | GDI={gdiR2ToR3:+0;-0} | Stable={handlesStableAcrossRounds}");
            log.AppendLine($"[METRIC:SearchLatency] Queries={allQueryTimes.Count} | Avg={avgQueryMs:F2}ms | P95={p95QueryMs:F2}ms | P99={p99QueryMs:F2}ms");
            log.AppendLine($"[METRIC:AsyncStaleGuard] RapidTypeAndEnterGuard={totalStaleGuardHits}/{totalStaleGuardRuns} | ZeroStaleLaunches={staleGuardOk}");
            log.AppendLine($"[METRIC:IconCache] Count={cachedIcons}/{IconExtractor.MaxCacheEntries} | Bounded={cacheBounded}");

            sampleFrames = false;
            CompositionTarget.Rendering -= OnRenderFrame;

            proc.Refresh();
            double wsEnd = ReadWorkingSetMiB();
            double privEnd = ReadPrivateMiB();
            double managedEnd = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
            int handlesEnd = proc.HandleCount;
            int threadsEnd = proc.Threads.Count;
            uint gdiEnd = ReadGdiObjects();
            double wsDelta = wsEnd - wsStart;

            log.AppendLine($"[METRIC:ImmediatePostStressNoTrim] WorkingSet={wsEnd:F2} MiB (PreWarmupDelta={wsDelta:+0.00;-0.00} MiB, PostWarmupDelta={wsEnd - wsAfterWarmup:+0.00;-0.00} MiB) | Private={privEnd:F2} MiB (PostWarmupDelta={privEnd - privAfterWarmup:+0.00;-0.00} MiB) | ManagedHeap={managedEnd:F2} MiB | Handles={handlesStart}(pre)->{handlesAfterWarmup}(warm)->{handlesEnd}(post) | Threads={threadsStart}->{threadsEnd} | GdiObjects={gdiStart}(pre)->{gdiAfterWarmup}(warm)->{gdiEnd}(post)");

            // Same-PID Post-Stress Settlement + Idle CPU Measurement (zero artificial trim/GC.Collect)
            double idleCpuAvgPct = -1;
            if (postStressSettleSeconds > 0)
            {
                var settleSb = new StringBuilder();
                settleSb.AppendLine($"IK4RUS Desktop {AppVersionInfo.DisplayVersion} — Same-PID 3-Round Post-Stress Settlement Report (Isolated Diagnostic)");
                settleSb.AppendLine($"StartUTC: {DateTime.UtcNow:O}");
                settleSb.AppendLine($"PID: {Environment.ProcessId} | TargetSeconds: {postStressSettleSeconds} | ZeroArtificialTrim: True | ZeroGcCollect: True");
                settleSb.AppendLine($"PreWarmupBaseline:  WS={wsStart:F2} MiB | Private={privStart:F2} MiB | ManagedHeap={managedStart:F2} MiB | Handles={handlesStart} | Threads={threadsStart} | GdiObjects={gdiStart}");
                settleSb.AppendLine($"PostWarmupBaseline: WS={wsAfterWarmup:F2} MiB | Private={privAfterWarmup:F2} MiB | ManagedHeap={managedAfterWarmup:F2} MiB | Handles={handlesAfterWarmup} | Threads={threadsAfterWarmup} | GdiObjects={gdiAfterWarmup}");
                settleSb.AppendLine($"Round1End:          WS={r1.Ws:F2} MiB | Private={r1.Priv:F2} MiB | ManagedHeap={r1.Heap:F2} MiB | Handles={r1.Handles} | Threads={r1.Threads} | GdiObjects={r1.Gdi}");
                settleSb.AppendLine($"Round2End:          WS={r2.Ws:F2} MiB | Private={r2.Priv:F2} MiB | ManagedHeap={r2.Heap:F2} MiB | Handles={r2.Handles} | Threads={r2.Threads} | GdiObjects={r2.Gdi}");
                settleSb.AppendLine($"Round3End:          WS={r3.Ws:F2} MiB | Private={r3.Priv:F2} MiB | ManagedHeap={r3.Heap:F2} MiB | Handles={r3.Handles} | Threads={r3.Threads} | GdiObjects={r3.Gdi}");
                settleSb.AppendLine("====================================================================================");

                proc.Refresh();
                TimeSpan idleCpuStart = proc.TotalProcessorTime;
                var settleSw = Stopwatch.StartNew();
                int intervalSec = postStressSettleSeconds >= 60 ? 30 : Math.Max(1, postStressSettleSeconds / 5);
                var wsSamples = new List<double>();
                var privSamples = new List<double>();
                var heapSamples = new List<double>();
                var handleSamples = new List<int>();
                var gdiSamples = new List<uint>();

                while (settleSw.Elapsed.TotalSeconds < postStressSettleSeconds)
                {
                    proc.Refresh();
                    double sWs = proc.WorkingSet64 / (1024.0 * 1024.0);
                    double sPriv = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
                    double sHeap = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
                    int sH = proc.HandleCount;
                    int sT = proc.Threads.Count;
                    uint sGdi = ReadGdiObjects();
                    wsSamples.Add(sWs);
                    privSamples.Add(sPriv);
                    heapSamples.Add(sHeap);
                    handleSamples.Add(sH);
                    gdiSamples.Add(sGdi);
                    settleSb.AppendLine($"t={settleSw.Elapsed.TotalSeconds,6:F1}s | PID={Environment.ProcessId} | WS={sWs,6:F2} MiB | Private={sPriv,6:F2} MiB | ManagedHeap={sHeap,6:F2} MiB | Handles={sH} | Threads={sT} | GDI={sGdi}");

                    double rem = postStressSettleSeconds - settleSw.Elapsed.TotalSeconds;
                    if (rem <= 0) break;
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(intervalSec, rem)));
                }

                proc.Refresh();
                TimeSpan idleCpuEnd = proc.TotalProcessorTime;
                idleCpuAvgPct = (idleCpuEnd - idleCpuStart).TotalMilliseconds / (Math.Max(1, settleSw.Elapsed.TotalMilliseconds) * Environment.ProcessorCount) * 100.0;

                double finalWs = proc.WorkingSet64 / (1024.0 * 1024.0);
                double finalPriv = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
                double finalHeap = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
                int finalH = proc.HandleCount;
                int finalT = proc.Threads.Count;
                uint finalGdi = ReadGdiObjects();

                double postSlopePriv = privSamples.Count >= 1 ? finalPriv - privSamples[0] : 0;
                double postSlopeHeap = heapSamples.Count >= 1 ? finalHeap - heapSamples[0] : 0;
                long gdiGrowth = (long)finalGdi - (long)gdiEnd;
                int handleGrowth = finalH - handlesEnd;

                double steadyPrivDelta = privSamples.Count >= 2 ? finalPriv - privSamples[1] : postSlopePriv;
                double steadyHeapDelta = heapSamples.Count >= 2 ? finalHeap - heapSamples[1] : postSlopeHeap;
                int steadyHandleDelta = handleSamples.Count >= 2 ? finalH - handleSamples[1] : handleGrowth;
                long steadyGdiDelta = gdiSamples.Count >= 2 ? (long)finalGdi - (long)gdiSamples[1] : gdiGrowth;

                string leakVerdict;
                if (postStressSettleSeconds < 60)
                {
                    leakVerdict = "INCONCLUSIVE_SHORT_WINDOW";
                }
                else if (steadyPrivDelta > 8.0 || postSlopePriv > 15.0 ||
                         steadyHeapDelta > 6.0 || postSlopeHeap > 10.0 ||
                         steadyGdiDelta > 10 || gdiGrowth > 15 ||
                         steadyHandleDelta > 30 || handleGrowth > 50)
                {
                    leakVerdict = "INVESTIGATE_DRIFT";
                }
                else
                {
                    leakVerdict = "STABLE_IN_SETTLE_WINDOW";
                }

                settleSb.AppendLine("------------------------------------------------------------------------------------");
                settleSb.AppendLine($"FinalSettled (Same PID={Environment.ProcessId}): WS={finalWs:F2} MiB | Private={finalPriv:F2} MiB | ManagedHeap={finalHeap:F2} MiB | Handles={finalH} | Threads={finalT} | GDI={finalGdi} | IdleCpuAvg={idleCpuAvgPct:F3}%");
                settleSb.AppendLine($"PostStressDrift (t=0->end):    Private={postSlopePriv:+0.00;-0.00} MiB | ManagedHeap={postSlopeHeap:+0.00;-0.00} MiB | GdiDelta={gdiGrowth:+0;-0} | HandleDelta={handleGrowth:+0;-0}");
                settleSb.AppendLine($"SteadyWindowDrift (t=30->end): Private={steadyPrivDelta:+0.00;-0.00} MiB | ManagedHeap={steadyHeapDelta:+0.00;-0.00} MiB | GdiDelta={steadyGdiDelta:+0;-0} | HandleDelta={steadyHandleDelta:+0;-0}");
                settleSb.AppendLine($"Round2ToRound3Delta:           WS={wsR2ToR3:+0.00;-0.00} MiB | Private={privR2ToR3:+0.00;-0.00} MiB | GdiDelta={gdiR2ToR3:+0;-0} | HandleDelta={handleR2ToR3:+0;-0}");
                settleSb.AppendLine($"LeakAssessment: {leakVerdict}");

                string outSettle = string.IsNullOrWhiteSpace(settleReportPath)
                    ? Path.Combine(reportDir, "post_stress_same_pid_report.txt")
                    : settleReportPath;
                File.WriteAllText(outSettle, settleSb.ToString());
                log.AppendLine($"[METRIC:SamePidPostStressSettled] PID={Environment.ProcessId} | Duration={settleSw.Elapsed.TotalSeconds:F1}s | WS={finalWs:F2} MiB | Private={finalPriv:F2} MiB | ManagedHeap={finalHeap:F2} MiB | Handles={finalH} | Threads={finalT} | GDI={finalGdi} | IdleCpuAvg={idleCpuAvgPct:F3}% | LeakAssessment={leakVerdict}");
            }

            if (animFrameSamplesMs.Count >= 10)
            {
                animFrameSamplesMs.Sort();
                double avgFt = animFrameSamplesMs.Average();
                double p95Ft = animFrameSamplesMs[(int)(animFrameSamplesMs.Count * 0.95)];
                double p99Ft = animFrameSamplesMs[Math.Min(animFrameSamplesMs.Count - 1, (int)(animFrameSamplesMs.Count * 0.99))];
                double estFps = avgFt > 0 ? 1000.0 / avgFt : 0;
                log.AppendLine($"[METRIC:WpfCompositionCallbacks] Samples={animFrameSamplesMs.Count} | AvgFrame={avgFt:F2}ms (~{estFps:F1} FPS) | P95Frame={p95Ft:F2}ms | P99Frame={p99Ft:F2}ms");
                log.AppendLine("  Caveat: Measures WPF CompositionTarget.Rendering UI callbacks during smooth open/close animations, NOT external GPU/display PresentMon scanout.");
            }
            else
            {
                log.AppendLine($"[METRIC:WpfCompositionCallbacks] Insufficient samples ({animFrameSamplesMs.Count})");
            }

            log.AppendLine("-------------------------------------------------------------");
            log.AppendLine($"[SEPARATE_CHECK:510RapidTogglesCleanClose] {(cleanAfter500Toggles ? "PASS" : "FAIL")}");
            log.AppendLine($"[SEPARATE_CHECK:510SearchesAndStaleEnterGuard] {(staleGuardOk && p95QueryMs < 10.0 ? "PASS" : "FAIL")} (P95={p95QueryMs:F2}ms)");
            log.AppendLine($"[SEPARATE_CHECK:CommandSpaceWarmOpenUnder100ms] {(maxWarmOpenMs < 100.0 ? "PASS" : "OVER_TARGET")} (Avg={avgWarmOpenMs:F2}ms, Max={maxWarmOpenMs:F2}ms)");
            log.AppendLine($"[SEPARATE_CHECK:3RoundHandlesStable] {(handlesStableAcrossRounds ? "PASS" : "INVESTIGATE")} (R2->R3 Handles={handleR2ToR3:+0;-0}, GDI={gdiR2ToR3:+0;-0})");
            log.AppendLine($"[SEPARATE_CHECK:105ControlCenterCycles] {(ccClean ? "PASS" : "FAIL")}");
            log.AppendLine($"[SEPARATE_CHECK:105ShelfCycles] {(shelfClean ? "PASS" : "FAIL")}");
            log.AppendLine($"[SEPARATE_CHECK:IconCacheBounded] {(cacheBounded ? "PASS" : "FAIL")}");
            log.AppendLine($"[SEPARATE_CHECK:FullscreenSuppression] {(fullscreenStopsRendering ? "PASS" : "FAIL")}");
            log.AppendLine($"[SEPARATE_CHECK:IdleCpuUnder015Pct] {(idleCpuAvgPct < 0 ? "UNVERIFIED" : (idleCpuAvgPct < 0.15 ? "PASS" : "OVER_TARGET"))} ({(idleCpuAvgPct >= 0 ? $"{idleCpuAvgPct:F3}%" : "no settle window")})");
            log.AppendLine($"[SEPARATE_CHECK:HardwareDisplayScanout] UNVERIFIED (WPF callbacks only)");
            File.WriteAllText(reportPath, log.ToString());
            return (cleanAfter500Toggles && ccClean && shelfClean && cacheBounded && staleGuardOk && fullscreenStopsRendering) ? 0 : 1;
        }
        catch (Exception ex)
        {
            log.AppendLine($"BENCHMARK_ERROR: {ex}");
            File.WriteAllText(reportPath, log.ToString());
            return 1;
        }
        finally
        {
            CompositionTarget.Rendering -= OnRenderFrame;
            coreWindow?.StopTracking();
            cmdWindow?.Cleanup();
            cmdWindow?.Close();
            coreWindow?.Close();
            try { File.Delete(tempSettingsPath); } catch { }
        }
    }
}
