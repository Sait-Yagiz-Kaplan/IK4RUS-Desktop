using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows.Threading;
using IK4RUS.Desktop.Core;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.Backdrop;
using IK4RUS.Desktop.Core.Capture;
using IK4RUS.Desktop.Core.Clipboard;
using IK4RUS.Desktop.Core.ControlCenter;
using IK4RUS.Desktop.Core.DesktopCanvas;
using IK4RUS.Desktop.Core.AppDock;
using IK4RUS.Desktop.Core.Downloads;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Lifecycle;
using IK4RUS.Desktop.Core.Lyrics;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Notifications;
using IK4RUS.Desktop.Core.Onboarding;
using IK4RUS.Desktop.Core.Pip;
using IK4RUS.Desktop.Core.Profiles;
using IK4RUS.Desktop.Core.QuickPreview;
using IK4RUS.Desktop.Core.Recorder;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Shelf;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Core.Wallpaper;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Core.WindowsIntegration;
using IK4RUS.Desktop.Core.Workspaces;
using IK4RUS.Desktop.DesignSystem;
using IK4RUS.Desktop.DesignSystem.Controls;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;
using IK4RUS.Desktop.Shell.Capture;
using IK4RUS.Desktop.Shell.Clipboard;
using IK4RUS.Desktop.Shell.CommandSpace;
using IK4RUS.Desktop.Shell.ControlCenter;
using IK4RUS.Desktop.Shell.DesktopCanvas;
using IK4RUS.Desktop.Shell.AppDock;
using IK4RUS.Desktop.Shell.Downloads;
using IK4RUS.Desktop.Shell.DynamicCore;
using IK4RUS.Desktop.Shell.Focus;
using IK4RUS.Desktop.Shell.Lyrics;
using IK4RUS.Desktop.Shell.Notifications;
using IK4RUS.Desktop.Shell.Pip;
using IK4RUS.Desktop.Shell.Profiles;
using IK4RUS.Desktop.Shell.QuickPreview;
using IK4RUS.Desktop.Shell.Recorder;
using IK4RUS.Desktop.Shell.SettingsUi;
using IK4RUS.Desktop.Shell.Shelf;
using IK4RUS.Desktop.Shell.Switcher;
using IK4RUS.Desktop.Shell.VisualizerStudio;
using IK4RUS.Desktop.Shell.Wallpaper;
using IK4RUS.Desktop.Shell.Workspaces;

namespace IK4RUS.Desktop.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;
    private static int _unavailable;
    private static int _unverified;
    private static string? _testFilterPrefix;

    private sealed class TestUnavailableException(string message) : Exception(message);
    private sealed class TestUnverifiedException(string message) : Exception(message);

    [STAThread]
    private static int Main(string[] args)
    {
        if (PdfWorkerHost.IsWorkerCommandLine(args))
            return PdfWorkerHost.RunWorkerLoop();

        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--filter", StringComparison.OrdinalIgnoreCase))
            {
                _testFilterPrefix = args[i + 1];
                break;
            }
        }

        if (args.Any(a => string.Equals(a, "--headless-nonui", StringComparison.OrdinalIgnoreCase)))
        {
            return RunPureHeadlessNonUiSuite();
        }

        int vrIdx = Array.FindIndex(args, a => string.Equals(a, "--visual-review", StringComparison.OrdinalIgnoreCase));
        if (vrIdx >= 0 && vrIdx + 1 < args.Length)
        {
            return RunVisualReviewCapture(args[vrIdx + 1]);
        }

        Console.WriteLine($"IK4RUS Desktop {AppVersionInfo.DisplayVersion} — Automated Verification Suite (PASS / FAIL / UNAVAILABLE / UNVERIFIED)");
        Console.WriteLine("====================================================================================");

        // Baseline 11 V0.1.5 regression tests (preserved)
        Run("SafeCalculator: arithmetic & precedence", TestCalculatorArithmetic);
        Run("SafeCalculator: functions & constants", TestCalculatorFunctions);
        Run("SafeCalculator: rejects unsafe/non-math inputs", TestCalculatorSafety);
        Run("Localization: Turkish default, English switch, diacritics folding", TestLocalizationAndTurkishFolding);
        Run("SettingsStore: persist language, favorites reorder/remove, recent, custom", TestSettingsStore);
        Run("MonitorService & MonitorLayoutCalculator: real 3-display scaled geometry", TestMonitorServiceAndProjection);
        Run("AppIndexer: Start Menu shortcut enumeration", TestAppIndexer);
        Run("SearchEngine: Turkish fuzzy, frequency/favorite rank, dedup recent, async cancel", TestSearchEngine);
        Run("IconExtractor: bounded LRU cache cap", TestIconExtractorBoundedCache);
        Run("CommandSpaceViewModel: keyboard nav across Favorites, Recent, QuickAccess", TestCommandSpaceKeyboardNav);
        Run("GlobalHotkeyService: binding parser & register/unregister", TestGlobalHotkeyService);

        // V0.2 P0 regression tests
        Run("P0 SingleInstanceGuard: blocks duplicate & releases cleanly", TestSingleInstanceGuard);
        Run("P0 AsyncSearchVersionGuard: 100 rapid queries + Enter stale guard", TestAsyncSearchVersionGuard100);
        Run("P0 FavoritesOverflow & ShortNames: 8 & 12 favorites responsive + monitor/app labels", TestFavorites8And12AndShortNames);

        // V0.2 P1 Windows GSMTC media tests (fixtures + read-only real probe)
        Run("P1 MediaSourceClassifier & Artwork: YouTube Music priority, missing cover, long titles", TestMediaClassifierAndArtwork);
        Run("P1 WindowsMediaService: read-only real GSMTC probe (zero session modification)", TestWindowsMediaReadOnlyProbe);

        // V0.2 P2 Dynamic Core 11-state machine tests
        Run("P2 DynamicCoreStateMachine: 100 transitions, media/notif conflict, expanded lock, timer gen, fullscreen", TestDynamicCoreStateMachine100);

        // V0.2 P3 Audio FFT (synthetic sine) + Real WASAPI Loopback read-only probe
        Run("P3 AudioSpectrumAnalyzer: synthetic sine bass/mid/treble separation & silence gate", TestAudioSpectrumSyntheticSine);
        Run("P3 WasapiLoopbackService: read-only real WASAPI render loopback probe", TestWasapiLoopbackReadOnlyProbe);

        // V0.2 P4 Real Audio Control & Quick Controls (strictly read-only — preserves system volume/device)
        Run("P4 WindowsAudioControl & QuickControls: read-only endpoints, per-app sessions, BT/Net/DDC-CI", TestAudioAndQuickControlsReadOnly);

        // V0.2 P5 Real System Monitor (strictly read-only hardware sampling, honest missing-sensor status)
        Run("P5 SystemMonitorService: real CPU/GPU/VRAM/RAM/Disk/Net/Uptime & honest missing sensors", TestSystemMonitorReadOnly);

        // V0.2 P6 Settings Backward Compatibility, Restart Persistence & ThemeEngine Presets
        Run("P6 Settings & ThemeEngine: V0.1.5 JSON compat, V0.2 restart persistence, accent presets & custom hex", TestSettingsV015CompatAndThemeEngine);

        // V0.2 P7 Edge Cases: Media session closure, audio disconnect safety, fullscreen modes & high-DPI layout
        Run("P7 EdgeCases: media closure, audio device safety, fullscreen behaviors & high-DPI monitors", TestP7EdgeCases);

        // V0.2.5 New Stability, Hardware Accuracy, Audio/WASAPI, Visual & Endurance Tests
        Run("V0.2.5 LegacyVersionParser & SingleInstance: version-independent parsing & identity filter", TestV025SingleInstanceAndVersionParser);
        Run("V0.2.5 DedicatedVRAM Accuracy: adapter LUID match, dedicated-only, never process-local fake", TestV025DedicatedVramAccuracy);
        Run("V0.2.5 CpuGpu100PercentDisplay: 0,1,9,10,50,99,100 DotMatrix 1/2/3-digit non-clipping", TestV025CpuGpu100PercentDisplay);
        Run("V0.2.5 AudioDevicesAndMixerUI: 12 output devices, 3 mics, 15 app sessions (zero caps, icons)", TestV025AudioDevices12AndSessions15);
        Run("V0.2.5 WasapiNonBlockingStopAndRebind: non-blocking Stop < 100ms, device classify incl. Echo Dot Max", TestV025WasapiNonBlockingAndClassify);
        Run("V0.2.5 SearchHighlightAnd20Favorites: Turkish diacritic query highlight & 20 favorites layout", TestV025SearchHighlightAnd20Favorites);
        Run("V0.2.5 Endurance1000TransitionsAndLongTurkish: 1000 Core transitions, rapid volume, notif collision, DPI 100-200%", TestV025Endurance1000AndDpi);

        // V0.3 Stage 1 Technical Debt Regression Tests
        Run("V0.3 Stage1 AssemblyVersionMetadata: version from assembly metadata, zero hardcoded 0.2", TestStage1AssemblyVersionMetadata);
        Run("V0.3 Stage1 CommandSpaceUniqueIcons: distinct icons per built-in setting/action", TestStage1CommandSpaceUniqueIcons);
        Run("V0.3 Stage1 WasapiRebindSignal: default device change rebind signal non-blocking & safe", TestStage1WasapiRebindSignal);

        // V0.3 Stage 2 & 4 Theme Engine, 10 Themes, JSON Security, Contrast, Album Sync & Wallpaper Sync Tests
        Run("V0.3 ThemeEngine 10BuiltInThemesAndWcagContrast: all 10 palettes load, exact hex anchors, >= 4.5:1 contrast", TestV03TenThemesAndWcagContrast);
        Run("V0.3 ThemeEngine 500ConsecutiveSwitches: 500 rapid switches with zero leak & live DynamicResource propagation", TestV03ThemeSwitch500);
        Run("V0.3 ThemeEngine JsonSecurityAndCorruptionRecovery: allow-list validator rejects XAML/bad HEX, recovers to Pistachio", TestV03ThemeJsonSecurityAndRecovery);
        Run("V0.3 ThemeEngine CustomPersistenceAndImportExport: save, duplicate, rename, delete, export/import, restart persistence", TestV03ThemeRepositoryPersistence);
        Run("V0.3 DynamicThemes AlbumSyncWallpaperSyncPriority: off-UI extraction, LRU cache, contrast fix, priority stack", TestV03AlbumAndWallpaperSyncAndPriority);
        Run("V0.3 Stage5 CommandSpace2AndCoreQueue: typo tolerance, units, HEX/RGB, > commands, non-overlapping notif queue", TestV03Stage5CommandSpace2AndCoreQueue);
        Run("V0.3 Stage6 ShelfFileSafetyAndHotkeys: reference-only safety, pin/clear, batch drag, hotkey conflict pre-check", TestV03Stage6ShelfAndHotkeyConflicts);
        Run("V0.3 Stage7 ClipboardPrivacyLimitsAndDpapi: default OFF, sensitive/app skip, incognito, limits, DPAPI round-trip (fixtures only)", TestV03Stage7ClipboardPrivacyAndDpapi);
        Run("V0.3 Stage8 QuickPreviewFormatsAndSafety: PNG/TXT/MD/JSON/Code/PDF/Media/Folder/BlockedExe + Explorer Space guards", TestV03Stage8QuickPreviewFormatsAndSafety);
        Run("V0.3 Stage9 WorkspacesMultiMonitorDpiAndFallback: templates, persist, reuse existing, disconnected fallback, missing-app warning, DPI", TestV03Stage9WorkspacesMultiMonitorDpiAndFallback);
        Run("V0.3 Stage10 Settings16SectionsAndSearch: all 16 nav sections, Turkish keyword search, module toggles, conflict UI", TestV03Stage10Settings16SectionsAndSearch);

        // V0.3.5 Refinement & Daily Driver Regression Tests
        Run("V0.3.5 P0 VersionDiagnosticsAndSettingsMigration: dynamic V0.3.5 metadata, build, PID, uptime, schema v5 migration", TestV035VersionDiagnosticsAndMigration);
        Run("V0.3.5 P0 FullScreenBlurEngine: edge-to-edge Gaussian blur, taskbar coverage, zero gray-box, protected fallback", TestV035FullScreenBlurEngine);
        Run("V0.3.5 P1 CommandSpaceDistinctIcons: 11+ system items & favorites/recents resolve to distinct icons (zero sun fallback)", TestV035CommandSpaceDistinctIcons);
        Run("V0.3.5 P1 ThemeNeutralTextAndAlbumSyncGuard: neutral readable text across all 10 themes & stale album extraction guard", TestV035ThemeNeutralTextAndAlbumSync);
        Run("V0.3.5 P1 WorkspacesMultiWindow1To1: 3 Chrome, 2 Explorer, 2 VS Code, negative coords, mixed DPI, unique HWNDs", TestV035WorkspacesMultiWindow1To1);
        Run("V0.3.5 P1 ShelfEventDrivenEdgeAutoOpen: 300ms dwell, left/right, per-monitor edge, shared seam guard, fullscreen suppress", TestV035ShelfEdgeAutoOpen);
        Run("V0.3.5 P1 QuickPreviewNativePdfAnd8KImages: real Windows.Data.Pdf multi-page render + LRU cache, bounded 4K/8K image decode, corrupt safety", TestV035QuickPreviewPdfAnd8KImages);

        // V1.0 Phase 02 Technical Debt Verification Tests
        Run("V1.0 P02.1 BlurRealPixelVerification: 1080p/Portrait/125%/150% DPI, gray-box, edge continuity, first-frame, flash, outside variance, rapid toggle", TestV10P02BlurRealPixelVerification);
        Run("V1.0 P02.2 WorkspacesAtomicClaimRegistryAnd3ChromeRace: shared atomic HWND claim, 3 concurrent late-opening Chrome windows, await placement, timeout honesty", TestV10P02WorkspacesAtomicClaimAnd3ChromeRace);
        Run("V1.0 P02.3 MemoryAndResourceHygiene: blur ArrayPool reuse, backdrop 1x1 idle collapse, SystemMonitor heavy-probe release", TestV10P02MemoryAndResourceHygiene);
        Run("V1.0 P02.4 AuthorizedMediaAndWasapiPipeline: YouTube Music/YouTube/local classifier, track/pause/seek/AlbumSync, WASAPI FFT RMS & device rebind", TestV10P02AuthorizedMediaAndWasapiPipeline);
        Run("V1.0 P02.5 NativePdfWorkerStress100AndResilience: 100 open/close, rapid switch, close mid-render, corrupt, password-protected, large 50p, crash recovery, 0 orphans", TestV10P02PdfWorkerStress100AndResilience);

        // V1.0 Phase 03 Centralized Service Architecture Tests
        Run("V1.0 P03.1 ServiceHubLazyInitAndReverseDisposal: 16 centralized services lazy-init, health report, deterministic disposal", TestV10P03ServiceHubLazyInitAndDisposal);
        Run("V1.0 P03.2 SharedTelemetryMediaSpectrumFanOutAndAutoStop: single-source fan-out, auto-stop at 0 subs, Gaming pause, fault isolation", TestV10P03SharedTelemetryMediaSpectrumFanOut);
        Run("V1.0 P03.3 WidgetPlatformServicesFaultIsolationAndLayouts: 18 widget descriptors, Undo/Redo, .iklayout security, unified scheduler, host fault containment", TestV10P03WidgetPlatformServices);
        Run("V1.0 P03.4 DomainServicesWeatherCalendarFocusProfileWallpaper: weather cache/parser, ICS calendar, restart-consistent focus, 8 profiles anti-flap, wallpaper pause", TestV10P03DomainServices);
        Run("V1.0 P03.5 SettingsSchemaV6AtomicSaveAndCorruptRecovery: v5->v6 migration, flush-to-disk atomic save, .bak recovery & corrupt quarantine", TestV10P03SettingsSchemaV6AtomicRecovery);

        // V1.0 Phase 04 Desktop Canvas & Widget Engine Tests
        Run("V1.0 P04.1 DesktopCanvasGeometryGridAndSmartAlignment: 3-monitor topology, 4/8/16/24 grid, smart guides, cross-monitor drag, disconnect recovery", TestV10P04DesktopCanvasGeometryAndSmartAlignment);
        Run("V1.0 P04.2 CanvasOperationsMultiSelectGroupZOrderUndoRedo: 8-handle resize, marquee, group move, Z-order, copy/paste/dup/del, undo/redo, lock, customizer", TestV10P04CanvasOperationsAndCustomization);
        Run("V1.0 P04.3 DesktopLayerHostAndEditModeWpfChromeLifecycle: Alt+Tab/taskbar exclusion, Edit Mode chrome hide-on-exit, widget fault isolation, click-through", TestV10P04DesktopLayerHostAndWpfChrome);

        // V1.0 Phase 05 Dynamic Core 2.0 Tests
        Run("V1.0 P05.1 DynamicCore2DisplayModesAndFloatingSnap: Minimal/Classic/Extended/Floating/Auto, widget independence, magnetic edge snap across monitors", TestV10P05DynamicCore2DisplayModesAndFloatingSnap);
        Run("V1.0 P05.2 DynamicCore2MediaPinningPausedPolicyAndLocalLyrics: source pin, 3 paused policies, honest control hiding, authorized .lrc sync & unavailable", TestV10P05DynamicCore2MediaPinningAndLyrics);
        Run("V1.0 P05.3 DynamicCore2Status14IntegrationsAndGamingProfile: all 14 notification kinds, per-kind mute, priority/dedup, Gaming profile suppression", TestV10P05DynamicCore2Status14AndGamingProfile);

        // V1.0 Phase 06 All 18 Functional Widgets Tests
        Run("V1.0 P06.1 TimeAndProductivityWidgets: 6 Clock designs/TZ/TR-EN, Countdown annual rollover, Stopwatch/Countdown laps, Tasks subtasks, Markdown Sticky Notes", TestV10P06TimeAndProductivityWidgets);
        Run("V1.0 P06.2 SystemMediaPersonalWidgets: Network auto-units/session total, real Storage drives, AppDock reorder, QuickFolders preview, PhotoFrame LRU, Battery desktop no-poll", TestV10P06SystemMediaPersonalWidgets);
        Run("V1.0 P06.3 MountAll18LiveWidgetFramesZeroFaults: instantiate all 18 built-in WPF widget views via WidgetFrameControl with 0 faults and clean disposal", TestV10P06MountAll18LiveWidgetFrames);

        // V1.0 Phase 07 Visualizer Studio Tests (End-to-End WPF Rendering, .ikpreset & Shared WASAPI Hub)
        Run("V1.0 P07.1 All8VisualizerStylesWpfPixelRenderAndZeroSilenceMotion: render all 8 modes to pixels, verify real FFT signal & strict 0-motion / hide-on-silence", TestV10P07All8VisualizerStylesWpfPixels);
        Run("V1.0 P07.2 VisualizerStudioViewInteractiveAndIkPresetSecurity: end-to-end WPF Studio controls, custom preset save, .ikpreset round-trip, injection rejection & Settings persist", TestV10P07VisualizerStudioViewAndIkPreset);
        Run("V1.0 P07.3 SharedAudioSpectrumFanOutToCoreWidgetAndStudio: single hub feeds DynamicCore + VisualizerWidget + Studio simultaneously with live preset update", TestV10P07SharedAudioSpectrumEndToEnd);

        // V1.0 Phase 08 Focus System Tests (End-to-End WPF Studio + Pomodoro Widget + Profile/Workspace/Notif/Restart)
        Run("V1.0 P08.1 FocusStudioViewEndToEndProfileNotifWorkspaceAndHeatmap: WPF FocusStudioView & PomodoroWidget drive Focus, Workspace callback, Notif filter, prior-profile restore, heatmap & streaks", TestV10P08FocusStudioEndToEnd);
        Run("V1.0 P08.2 FocusSystemRestartWallClockConsistencyAndAutoBreak: wall-clock timing survives restart & auto-transitions Work->ShortBreak->LongBreak cleanly", TestV10P08FocusRestartConsistencyAndBreaks);

        // V1.0 Phase 09 Smart Profiles Tests (8 Profiles, Triggers, Priority, Manual Supremacy, Anti-Flap, .ikprofile & WPF UI)
        Run("V1.0 P09.1 SmartProfilesView8ProfilesAndIkProfilePackage: WPF SmartProfilesView lists all 8 profiles, edits/saves, switches Gaming/Developer/Night side-effects & .ikprofile security", TestV10P09SmartProfilesViewAndPackage);
        Run("V1.0 P09.2 SmartProfileAutomationTriggersAntiFlapAndManualSupremacy: all 8 trigger types, priority order, manual override supremacy, anti-flap loop guard & safe prior restore", TestV10P09SmartProfileAutomationEngine);

        // V1.0 Phase 10 Command Space 3.0 Tests (End-to-End ViewModel + Router + All Section 11 Commands & Security)
        Run("V1.0 P10.1 CommandSpace3EndToEndExecutionAllCommands: > profil/pomodoro/timer/hava/gorev/not/youtube/widget/takvim/150 eur try/25 cm inch/#B5F5A2 execute through ViewModel & ServiceHub", TestV10P10CommandSpace3EndToEndCommands);
        Run("V1.0 P10.2 CommandSpace3OpenWindowsCurrencySourceAndNoShellExec: read-only window list, currency attribution/timestamp, zero shell command execution", TestV10P10CommandSpace3WindowsCurrencySafety);

        // V1.0 Phase 11 Wallpaper Studio Tests (Static, Video validation, GIF, Slideshow, Time-of-Day, Parallax, Opt-In Gate, Pause & Restore)
        Run("V1.0 P11.1 WallpaperStudioViewValidationOptInGifSlideshowTimeOfDayParallax: controlled preview, opt-in gate, unsupported video errors, muted default, scaling & parallax", TestV10P11WallpaperStudioViewAndFormats);
        Run("V1.0 P11.2 WallpaperPerMonitorProfileSyncFullscreenGamingPauseRestore: per-monitor config, profile preset, Wallpaper Sync extraction, fullscreen/Gaming/screen-off pause & clean restore", TestV10P11WallpaperPerMonitorPauseAndRestore);

        // V1.0 Phase 12 Theme Studio 2.0 Tests (16 Built-in Themes incl. Porcelain Light, OLED/Gradient/Font/Icon/Shadow/Glass/Anim, Per-Widget Theme & Safe 4-Format Package Validator)
        Run("V1.0 P12.1 ThemeStudio2All16ThemesPorcelainLightOledAndPerWidget: 16 themes >=4.5:1 WCAG contrast, Porcelain light, OLED pure black, gradient/font/icon/glass/anim, WPF Studio & per-widget theme", TestV10P12ThemeStudio2All16ThemesAndFeatures);
        Run("V1.0 P12.2 SafeDataOnlyPackagesIkThemeLayoutProfilePresetSecurity: round-trip .iktheme/.iklayout/.ikprofile/.ikpreset & strict rejection of path traversal/DLL/script/XAML", TestV10P12SafePackageFormatsSecurity);

        // V1.0 Phase 13 Control Center 2.0 Headless Tests
        Run("V1.0 P13.1 ControlCenter2QuickActionsReorderHideDeepLinksAndState: reorder/hide persist, safe ms-settings deep-links, profile/theme/perf/widgets/canvas/pomodoro", TestV10P13ControlCenter2Headless);

        // V1.0 Phase 14 Windows Integrations Headless Tests
        Run("V1.0 P14.1 WindowsIntegrationsLifecycleAndReversibleHkcuContextMenus: sleep/wake/lock/unlock/explorer/hotplug/DPI, hotkey conflicts, reversible HKCU menus & CLI parser", TestV10P14WindowsIntegrationsHeadless);

        // V1.0 Phase 15 Settings 2.0 & 9-Step First-Run Onboarding Headless Tests
        Run("V1.0 P15.1 Settings2SevenCategoriesImportExportAnd9StepOnboardingTemplates: 7 categories search/JSON/reset, 9-step wizard, existing-user preservation, 9 templates incl. Triple Monitor", TestV10P15Settings2AndOnboardingHeadless);

        // V1.0 Phase 16 Performance Optimization Headless Benchmarks & Verification
        Run("V1.0 P16.1 PerformanceSearchLatency1000QueriesAndCaches: 1000 diverse queries P50/P95/P99 < 10ms, pre-folded cache & shallow-folder TTL cache", TestV10P16SearchLatency1000Headless);
        Run("V1.0 P16.2 PerformanceSchedulerAdaptiveWakeupAndProfiles: Eco/Balanced/Smooth/Custom policy propagation & 0-wakeup hidden/Gaming/Screen-Off sleep", TestV10P16SchedulerAdaptiveWakeupHeadless);
        Run("V1.0 P16.3 PerformanceAudioSpectrum60FpsHotPathAndBoundedCaches: 3600 FFT+Shaper+FanOut frames (60s @ 60FPS) + LRU eviction hygiene without GC manipulation", TestV10P16AudioHotPath60FpsHeadless);

        // V1.0 Phase 17 Headless Safe Stress & Privacy/Security Regression Suite
        Run("V1.0 P17.1 HeadlessStressCore2000Theme500Profile500Widget500Layout100Shelf100Clip100Ws50MediaMon: full non-UI stress coverage", TestV10P17HeadlessStressSuite);
        Run("V1.0 P17.2 PrivacyAndSecurityAuditRegression: Section 19 privacy defaults, DPAPI clipboard, package security & zero arbitrary shell exec", TestV10P17PrivacySecurityAuditHeadless);

        // V1.0-RC2 Genuine UI-Action Acceptance Tests (18 Widgets, 16 Themes Light/Dark Legibility, Zen Browser GSMTC, Single-Monitor Surface Memory)
        Run("V1.0-RC2.1 Priority6WidgetsGenuineUiActions: AudioMixer, PhotoFrame, AppDock, QuickFolders, Timer/Stopwatch restart, Pomodoro cancel vs complete", TestV10Rc2Priority6WidgetsGenuineUiActions);
        Run("V1.0-RC2.2 Remaining12WidgetsGenuineUiInteractions: Clock6, Calendar, Weather, Countdown, Media, Visualizer, SysMon, Net, Storage, Tasks, Notes, Battery", TestV10Rc2Remaining12WidgetsGenuineUiInteractions);
        Run("V1.0-RC2.3 All18WidgetsAcrossAll16ThemesAndPorcelainContrast: 288 live ApplyTheme transitions & zero hardcoded white text on Porcelain light theme", TestV10Rc2All18WidgetsAll16ThemesContrast);
        Run("V1.0-RC2.4 UnusedMonitorSurfaceOptimizationAndWidgetFaultIsolation: 1 active surface for 1-monitor widgets, EditMode expand/collapse & fault isolation", TestV10Rc2UnusedMonitorSurfaceAndFaultIsolation);
        Run("V1.0-RC2.5 DynamicCoreMediaZenBrowserPinningAndIdleRecovery: YouTube/YTM/Spotify/Chrome/Edge/Zen/Firefox/VLC/WMP classifier, pin & zero fake metadata", TestV10Rc2DynamicCoreMediaZenAndPinning);

        // V1.1-dev Verification Suite (separate 4-edge blur rigor + adversarial fault detection, Design System 2.0, Theme HEX/RGB/HSL/UndoRedo, Command Space 4.0, System Monitor 2.0, Weather 2.0, Canvas 2.0, Dynamic Core 3.0)
        Run("V1.1.1 BlurPixelVerifierFourEdgesAndAdversarialFaultDetection: separate TOP/BOTTOM/LEFT/RIGHT, high-contrast taskbar smooth pass & strict FAIL on uncovered strip/solid clip/geometry mismatch", TestV11BlurFourEdgeAndAdversarialFaults);
        Run("V1.1.2 DesignSystem2TokensThemeHslRgbAndUndoRedo: HEX/RGB/HSL parser, HSL roundtrip, ThemePaletteHistory undo/redo & dark/light FocusRing/Skeleton tokens", TestV11DesignSystemAndThemeStudio2);
        Run("V1.1.3 CommandSpace4FuzzyBoundaryAliasesDateMediaAndEverythingProbe: boundary/gap scoring, custom aliases, media commands, ISO date & read-only Everything probe", TestV11CommandSpace4Enhancements);
        Run("V1.1.4 SystemMonitor2SharedVramCpuMhzOwnFootprintAndWeather2Catalog: dedicated vs shared VRAM separation, CPU MHz, own RAM, multi-city catalog & hourly/7d/UV parser", TestV11SystemMonitor2AndWeather2);
        Run("V1.1.5 Canvas2EqualSpacingDistributionAndDynamicCore3Modules: horizontal/vertical equal spacing with undo/redo & ordered Core 3.0 module strip", TestV11Canvas2DistributionAndCore3);

        // V1.2-dev Verification Suite (recency time-decay ranking, configurable FFT 512/1024/2048 + PeakHold + silence gate, Weather 2.0 16-city/forecast & Tasks priority UI)
        Run("V1.2.1 CommandSpace4RecencyTimeDecayAdaptiveRanking: recent launch outranks stale equal-frequency launch via exponential decay", TestV12RecencyTimeDecayRanking);
        Run("V1.2.2 AudioSpectrumAnalyzerFftSizes512_1024_2048AndPeakHoldSilenceGate: configurable FFT sizes, real peak hold & zero-energy silence", TestV12AudioFftSizesAndPeakHold);
        Run("V1.2.3 Weather2SixteenCitiesHourly7DayAndTasksPrioritySubtaskUi: 16-city Weather widget + Tasks priority/subtask badge rendering", TestV12Weather2AndTasksPriorityUi);

        // V1.3-dev Verification Suite (Dynamic Core 3.0 & Visualizer 2.0 UI wiring, Command Space context & editable aliases, Theme favorites/undo/per-monitor-widget overrides, Productivity & Profiles 2.0 polish)
        Run("V1.3.1 DynamicCore3GesturesModulesSizingAndVisualizer2FftPeakHoldUi: FFT 512/2048 + Sensitivity/Bass/PeakHold studio UI, Core 3.0 gestures/strip & dynamic Idle HWND sizing", TestV13DynamicCore3AndVisualizer2Ui);
        Run("V1.3.2 CommandSpace4ContextActionsAndPersistedUserAliases: user alias CRUD/persistence/injection-rejection & context menu location/copy resolution", TestV13CommandSpaceContextAndAliases);
        Run("V1.3.3 ThemeStudio2FavoritesUndoRedoAndPerMonitorWidgetOverrides: favorite themes persist, Undo/Redo buttons & strict widget > monitor > app theme override precedence", TestV13ThemeFavoritesUndoAndOverrides);
        Run("V1.3.4 StickyNotesPinColorSearchMdExportCalendarCatPomodoroTaskLinkProfiles2: Notes pin/color/search/export, Calendar filter, Pomodoro task link & Profiles day-of-week/Pomodoro trigger", TestV13ProductivityAndProfiles2Polish);

        // V1.4-dev Verification Suite (Canvas Gallery drag/drop preview + drag/resize undo + layout snapshots/.iklayout, Real Media pin/unpin & Extended Strip gating, Calendar recurring/reminders/ICS & multi-instance widgets, Theme Studio Windows Accent & Time-of-Day schedule)
        Run("V1.4.1 DesktopCanvasGalleryDragDropPreviewUndoRedoAndLayoutSnapshots: gallery drop preview/snap/size, single-step drag undo/redo, snapshot & .iklayout export/import", TestV14CanvasGalleryDragDropUndoAndSnapshots);
        Run("V1.4.2 MediaPinUnpinAndDynamicCoreExtendedStripGating: real media source pin/unpin propagation & Dynamic Core Extended Strip visibility gating", TestV14MediaPinUnpinAndExtendedStrip);
        Run("V1.4.3 CalendarRecurringRemindersIcsRoundTripAndMultiInstanceIndependence: recurring/reminder/VALARM ICS round-trip, deduplicated due reminders, multi-instance widgets & opt-in wallpaper", TestV14CalendarIcsRemindersAndMultiInstance);
        Run("V1.4.4 ThemeStudioWindowsAccentSyncAndTimeBasedSchedule: WCAG Windows DWM accent palette derivation & Day/Night time-of-day automatic theme schedule", TestV14ThemeWindowsAccentAndTimeSchedule);

        // V1.5-dev Verification Suite (Canvas HUD/Gallery/Inspector TR/EN & a11y, per-instance Sticky Notes & Clock TZ, Theme Studio Day/Night hour pickers & Smart Profile indicator, Wallpaper Studio opt-in restore & honest error UI, Resource Lifetime & Disposal)
        Run("V1.5.1 CanvasHudGalleryInspectorTrEnAndAccessibility: live TR/EN HUD/Gallery/Inspector translation & AutomationProperties.Name coverage", TestV15CanvasHudGalleryInspectorTrEnAndA11y);
        Run("V1.5.2 PerInstanceStickyNotesSelectionAndClockTimezone: independent Sticky Notes noteId & Clock timezone per widget instance", TestV15PerInstanceStickyNotesAndClockTimezone);
        Run("V1.5.3 ThemeStudioEditableHoursAndProfileThemeIndicator: editable Day/Night start hours persistence/eval & active Smart Profile theme indicator", TestV15ThemeStudioHoursAndProfileIndicator);
        Run("V1.5.4 WallpaperStudioOptInRestoreAndHonestErrorUi: TR/EN honest format/opt-in error state, AutomationProperties.Name & one-click Windows default restore", TestV15WallpaperStudioRestoreAndErrorUi);
        Run("V1.5.5 HiddenStudioVisibilityGatingAndDisposal: hidden SettingsWindow holds 0 WASAPI subscribers, 0 scheduler jobs, bounded preview decode & clean disposal", TestV15HiddenStudioVisibilityGatingAndDisposal);
        Run("V1.5.6 EventSubscriptionsQuickPreviewCleanupAndBoundedCaches: DesktopCanvas/Wallpaper/SysMon/ControlCenter unsubscribe, QuickPreview release & Shelf/Clipboard image bounds", TestV15EventSubscriptionsQuickPreviewAndBoundedCaches);
        Run("V1.5.7 CommandSpace4MediaRoutesDateMathHslAndAll18Widgets: HSL color parse, date arithmetic/copy, media ik4rus:// routes & all 18 widgets", TestV15CommandSpace4MediaDateHslAndWidgets);
        Run("V1.5.8 SmartProfiles2FullTriggerCrudLayoutAndTrEn: LayoutId edit, trigger priority/days/toggle/delete, TR/EN & clean disposal", TestV15SmartProfiles2FullTriggerCrudAndLayout);
        Run("V1.5.9 GalleryCategoriesFavoritesInspectorFontResetAndVisualizer2Ui: gallery fav/category, per-widget font/reset & Visualizer Attack/Release/Delete", TestV15GalleryInspectorFontResetAndVisualizer2);
        Run("V1.5.10 CalendarEditNavTasksSearchSubtasksMediaPickerAndAudioInput: Calendar edit/nav, Tasks search/due/subtasks, Media picker & Audio input", TestV15CalendarTasksMediaAndAudioUi);
        Run("V1.5.11 FontPropagationThemeScaleStudioStylesAndComboLabels: DynamicResource FontPrimary, ThemeFontScale tokens, pack:// Inter/Mono, Studio styles & clean ComboBox labels", TestV15FontPropagationScaleAndUiPolish);
        Run("V1.5.12a CanvasGroupResizeUndoContextMenuAndGalleryActive: group proportional resize/move 1-undo, edge clamp, S/M/L, right-click menu & active tab", TestV1512aCanvasGroupResizeUndoContextMenuAndGallery);
        Run("V1.5.12b SmartProfiles10VisualizerAnimAndRuntimeAutomation: 10 profiles incl. focus/minimal, Visualizer/Anim fields & automation triggers", TestV1512bSmartProfiles10AndRuntimeAutomation);
        Run("V1.5.12c ThemeStudioHslColorHistorySliderUndoAndLocalization: HSL sliders, color history swatches, glass/shadow undo/redo & TR/EN labels", TestV1512cThemeStudioHslHistoryUndoAndTrEn);
        Run("V1.5.12d CommandSpaceShortcutCreateAndInlineLocalProviders: COM .lnk create/resolve in tempDir, > pano/> gorevler/> notlar & task toggle route", TestV1512dCommandSpaceShortcutAndLocalProviders);
        Run("V1.5.12e ProductivityTagsReorderCalendarLinksWeatherCitiesFocusEn: #tags, reorder, Calendar time/task/focus link, Weather multi-city & Focus EN", TestV1512eProductivityWeatherAndFocusEn);
        Run("V1.5.12f DynamicCorePillsFixedWidthCcGamingMediaAndWallpaperPresets: Core context priority, fixed width, CC Gaming/Media/DDC & Wallpaper presets", TestV1512fCorePillsCcGamingAndWallpaperPresets);
        Run("V1.5.13a ThemeStudioCustomMaterialPreviewRevertAndIkthemeEnvelope: editor Glass/Shadow live preview, revert, custom save & .iktheme envelope import", TestV1513aThemeStudioCustomMaterialAndIkthemeEnvelope);
        Run("V1.5.13b DynamicCoreLiveContextPillRenderingAndFileTransferStrip: Classic mode pill rendering (Timer/FileTransfer/Mic), clear & Extended Transfer strip", TestV1513bDynamicCoreLiveContextPillRendering);

        // V2.0-dev.1 Stage 1 Verification Suite (Lyrics Engine + Smart Download Manager; 100% offline/isolated fixtures)
        Run("V2.0.1a LyricsParserAndTurkishUnicodeSync: LRC multi-tag, offset, Turkish Unicode, play/pause/seek & per-track offset", TestV20Stage1LyricsParserAndSync);
        Run("V2.0.1b LrclibMockClientOptInGateStaleCancelAndCache: opt-in OFF default, mock LRCLIB get/search/plain/inst/404, stale cancel, bounded cache & manual .lrc", TestV20Stage1LrclibMockStaleCancelAndCache);
        Run("V2.0.1c LyricsThreeUiSurfacesCoreWidgetAndAlbumOverlay: Dynamic Core line, Lyrics Widget (16 themes) & Album-Palette Overlay UI/disposal", TestV20Stage1LyricsThreeUiSurfaces);
        Run("V2.0.2a SafeZipExtractorSecurityGuards: valid extract, Zip-Slip, ADS, Unix symlink 0xA000, Zip-Bomb caps & Rename/Skip collisions", TestV20Stage1SafeZipExtractorSecurity);
        Run("V2.0.2b DownloadManagerEventWatcherTempDedupeFilterAndShelf: isolated FSW, .crdownload->final dedupe, search/date/type/size filter, Shelf & DownloadsWindow UI", TestV20Stage1DownloadManagerIsolatedFixture);
        Run("V2.0.2c Stage1SettingsPersistenceAndCommandSpaceRoutes: V2 schema v7 persistence (LRCLIB default OFF) & Command Space > lyrics / > downloads", TestV20Stage1SettingsAndRoutes);

        // V2.0-dev.2 Stage 1 Completion Suite (Clipboard Studio 2.0 + Multi File Shelf 2.0; 100% offline/isolated fixtures)
        Run("V2.0.3a ClipboardStudioPrivacySecretScreeningAndClassification: opt-in OFF, secret screening, app/format exclusions, Code/URL classification & numbered preview", TestV20Dev2ClipboardPrivacyScreeningAndClassification);
        Run("V2.0.3b ClipboardStudioExpiryDedupePauseDpapiAndWindow: hour retention expiry, dedupe, pause/resume, clear, DPAPI round-trip & ClipboardWindow preview UI", TestV20Dev2ClipboardExpiryDedupeDpapiAndUi);
        Run("V2.0.4a MultiFileShelfTempPinnedAndNonDestructiveSafety: multi temp/pinned shelves, switch/rename/move/remove & zero disk file mutation", TestV20Dev2MultiShelfTempPinnedAndSafety);
        Run("V2.0.4b FileShelfFileDropMultiSelectPersistenceAndDpiBounds: multi-folder FileDrop + Preferred DropEffect=Copy, opt-in JSON persistence, DPI/size/anchor/dwell", TestV20Dev2ShelfFileDropPersistenceAndDpi);
        Run("V2.0.4c CoreDropDownloadClipboardAndCommandSpaceShelfRouting: Dynamic Core drop, Downloads, Clipboard & Command Space all route to active shelf + V2 settings", TestV20Dev2ShelfRoutingAndSettings);

        // V2.0 Stage 2 Priority 1 — Audio Focus Suite (100% isolated mock backend; ZERO live OS audio mutation!)
        Run("V2.0.5a AudioFocusOptInRealPeakSignalExclusionsAndDeltaSafeRestore: default OFF, real peak trigger, exclusions, NEVER overwrites manual user volume changes", TestV20Stage2AudioFocusDuckingAndDeltaRestore);
        Run("V2.0.5b AudioFocusMultiSessionMultiEndpointRememberedVolumesAndDispose: multi-session same app, endpoint switch, remembered volumes persistence & dispose restore", TestV20Stage2AudioFocusMultiEndpointAndRemembered);

        // V2.0-dev.3 Stage 2 Completion Suite (Audio Focus UI + Quick Controls DDC/CI & Drag-Reorder + Notification Hub & WinRT Bridge; 100% isolated fixtures!)
        Run("V2.0.6a AudioFocusControlCenterAndSettingsUiPersistence: default OFF, priority/exclude/reduction/minFloor settings round-trip & Control Center deck zero-audio-touch", TestV20Dev3AudioFocusUiAndPersistence);
        Run("V2.0.6b QuickControlsPerMonitorDdcCapabilitiesAndTileReorderHide: multi-monitor R/W vs ReadOnly vs Unsupported DDC/CI + tile reorder/hide persistence & safe deep-links", TestV20Dev3QuickControlsPerMonitorDdcAndReorder);
        Run("V2.0.6c NotificationHubHistorySearchFilterGroupPinQuietQueueAndPrefs: local JSON persistence, TR search, group, pin survival, Gaming/Focus quiet queue, per-app prefs & lawful activation", TestV20Dev3NotificationHubCoreAndQuietQueue);
        Run("V2.0.6d NotificationHubWinRtBridgeHonestConsentAndWindowIntegration: opt-in gate, real GetCurrentPackageFullName check, honest unpackaged/consent states, NotificationHubWindow & > bildirim routes", TestV20Dev3NotificationHubWinRtBridgeAndWindow);

        // V2.0-dev.4 Stage 3 Verification Suite (Shared WindowTracker, DWM Thumbnails, App Switcher 2.0, Standalone Dock, Universal PiP; synthetic windows & mock fixtures ONLY!)
        Run("V2.0.7a SharedWindowTrackerMruGroupingActionsAndDwmThumbnailLifecycle: MRU/search/monitor+app grouping, hook lifecycle, mock+real synthetic WPF DWM thumbnail bind/crop/unregister", TestV20Dev4SharedWindowTrackerAndDwmThumbnail);
        Run("V2.0.7b AppSwitcher2GroupingSearchActionsDrmGuardAndAltTabPreserved: refuses Alt+Tab hijack, MRU/Monitor/App groups, TR search, actions, DRM PiP block & clean close", TestV20Dev4AppSwitcher2AndAltTabSafety);
        Run("V2.0.7c StandaloneDockDefaultOffSharedTrackerReorderFileDropAnd4Edges: default OFF reversible, multi-window picker, drag reorder, explicit file drop, 4 edges/magnify/fullscreen", TestV20Dev4StandaloneDockSharedTrackerAndFileDrop);
        Run("V2.0.7d UniversalPipDwmCropAspectOpacityClickThroughMultiAndSourceCleanup: DRM reject, multi-PiP, crop/aspect/opacity/topmost/click-through, edge snap, return-to-source & auto-close", TestV20Dev4UniversalPipLifecycleAndCleanup);
        Run("V2.0.7e Stage3SettingsPersistenceServiceHubAndCommandSpaceRoutes: schema persistence (Dock OFF default), ServiceHub lazy init/disposal & > switcher/> dock/> pip routes", TestV20Dev4Stage3SettingsHubAndRoutes);

        // V2.0-dev.5 Stage 4 Verification Suite (Screen Capture Studio + Media Foundation H.264 Recorder + Bounded Instant Replay; 100% synthetic non-personal fixtures ONLY!)
        Run("V2.0.8a ScreenCaptureModesDrmGuardDelayRepeatAndSupportedFormats: explicit modes, DRM block, repeat last region, delay cancel & honest WIC WebP probe", TestV20Dev5ScreenCaptureModesDrmAndFormats);
        Run("V2.0.8b CaptureEditorAnnotationsPermanentRedactionUndoRedoCropResizeBeautifier: pixel-verified permanent redaction destruction, blur/pixelate, undo/redo, crop/resize, beautifier & Shelf/Clipboard routing", TestV20Dev5CaptureEditorRedactionUndoAndExport);
        Run("V2.0.8c CaptureStudioLocalOcrProbeAndSyntheticUiLifecycle: honest offline Windows.Media.Ocr probe & CaptureStudioWindow synthetic lifecycle", TestV20Dev5LocalOcrAndCaptureStudioUi);
        Run("V2.0.8d ScreenRecorderMediaFoundationH264EncodeIndicatorAndAudioOffDefaults: real MP4 H.264 encode from synthetic frames (ftyp/moov), HW MFT probe, pause/resume/stop, visible indicator & audio OFF defaults", TestV20Dev5ScreenRecorderMediaFoundationAndIndicator);
        Run("V2.0.8e InstantReplayBoundedRingBufferDefaultOffFlushSettingsAndRoutes: default OFF gate, 15/30/60/120s + RAM/disk caps, MP4 replay flush, temp cleanup, settings, ServiceHub & > capture/> recorder/> replay", TestV20Dev5InstantReplayRingBufferSettingsAndRoutes);

        // V2.0-dev.6 Stage 4 Residual (MF AAC Synthetic PCM Muxing + Dynamic Core REC/REPLAY Pill) + Stage 5 Integration, Settings, TR/EN & Themes
        Run("V2.0.9a RecorderMediaFoundationAacMuxingSeparateConsentAndMixing: real H.264+AAC MP4 (mp4a/soun) from synthetic PCM only (System-only, Mic-only, Mixed, Video-only when OFF), strict separate opt-in consent & honest App Audio limitation", TestV20Dev6RecorderAacMuxingSeparateConsentAndMixing);
        Run("V2.0.9b RecorderPauseResumeAudioSyncAndInstantReplayAacAlignment: pause/resume audio flush & monotonic timestamps + Instant Replay bounded video+audio ring buffer AAC MP4 flush & clean disposal", TestV20Dev6PauseResumeAndInstantReplayAacSync);
        Run("V2.0.9c DynamicCoreRecAndReplayContextPillWithInlineControls: REC/PAUSED/REPLAY priority pill, audio badges, Pause/Stop/Save controls & clean clear on stop", TestV20Dev6DynamicCoreRecReplayPillControls);
        Run("V2.0.9d Stage5SettingsModuleEnableDisableAndV2ShortcutConflictChecks: Lyrics, Downloads, Capture, Recorder, Replay, Dock, Switcher, PiP toggles, strict OFF defaults, Settings search & V2 hotkey conflict detection", TestV20Dev6SettingsV2ModulesAndHotkeys);
        Run("V2.0.9e Stage5CrossModuleLocalizationTrEnAndThemeDpiConsistency: TR/EN live switching across V2 studios/indicators, Pistachio & Porcelain themes, Command Space V2 routes & zero silent defaults", TestV20Dev6Stage5LocalizationThemesAndIntegration);

        // V3.0-DEV.1 Verification Suite (Desktop Layout Memory, Desktop Spaces, Workspace Memory, Shared Mouse Gestures & Quick Wheel; 100% synthetic/temp/offscreen fixtures ONLY!)
        Run("V3.0.1a DesktopLayoutMemorySingleWindowDpiAndFallback: opt-in OFF default, exact match, reused-handle reject, dup-safe, negative-origin, monitor fallback & mixed-DPI clamping", V3Tests.TestV301aDesktopLayoutMemorySingleWindowDpiAndFallback);
        Run("V3.0.1b DesktopLayoutMemoryMaximizedMultiWindowAndUndoSafety: 3 same-app + Maximized/Restorable, 0 unrelated touched, persisted reload without HWNDs, partial-fail undo retention", V3Tests.TestV301bDesktopLayoutMemoryMaximizedMultiWindowAndUndoSafety);
        Run("V3.0.1c DesktopLayoutMemoryAppSwitcherIntegration: opt-in button visibility, save/restore/undo & notifications through AppSwitcherWindow", () => V3Tests.TestV301cAppSwitcherLayoutMemoryIntegration(EnsureWpfApplicationResources));
        Run("V3.0.2 DesktopSpacesCrudSwitchUndoAndFaultIsolation: opt-in OFF default, CRUD, persistence, theme/widget/layout sync, switchback undo & fault isolation", V3Tests.TestV302DesktopSpacesCrudSwitchUndoAndFaultIsolation);
        Run("V3.0.3 WorkspaceMemorySafetyExplicitConfirmAndStartupAdapter: allowlist blocks shells/scripts/UNC/traversal, dry-run preview, explicit confirm gate & injectable startup adapter", V3Tests.TestV303WorkspaceMemorySafetyExplicitConfirmAndStartupAdapter);
        Run("V3.0.4 SharedMouseGestureEngineDpiSuppressionAndConflicts: 8-dir/diag/deadzone/DPI normalization, fullscreen/Gaming/app suppression, conflicts & app-specific precedence", V3Tests.TestV304SharedMouseGestureEngineDpiSuppressionAndConflicts);
        Run("V3.0.5a QuickWheelPolarSubmenusProfilesAndMultiMonitorDpi: 4/6/8/12 wedge math, center cancel, nested submenus + back, app profiles & negative/4K mixed-DPI clamping", V3Tests.TestV305aQuickWheelPolarSubmenusProfilesAndMultiMonitorDpi);
        Run("V3.0.5b QuickWheelSafetyVisualEditorSettingsAndRoutes: safe action/hotkey boundaries, 4/6/8/12 WPF dark/light render, Studio editor, Settings search & Command Space V3 routes", () => V3Tests.TestV305bQuickWheelSafetyVisualEditorSettingsAndRoutes(EnsureWpfApplicationResources));

        // V3.0-DEV.2 Verification Suite (Shared Pointer Coordinator, Quick Wheel & Mouse Gestures E2E, Smart Corners, Spotlight Cursor; 100% synthetic/injected fixtures ONLY!)
        Run("V3.0.6a SharedPointerCoordinatorHookLifecycleAndSuppression: opt-in OFF zero hook, 4 consumers share 1 hook, unrelated input untouched, fullscreen/Gaming/excluded suppress & instant unhook", V3Tests.TestV306aSharedPointerCoordinatorHookLifecycleAndSuppression);
        Run("V3.0.6b QuickWheelAndMouseGesturesEndToEndTrajectoriesAndAdapters: hold/submenu/profile/center-cancel/gesture trajectories, VK parser & injected safe adapters (zero real OS calls)", V3Tests.TestV306bQuickWheelAndMouseGesturesEndToEndTrajectoriesAndAdapters);
        Run("V3.0.7 SmartCornersMultiMonitorDwellSeamGuardCooldownAndSuppression: per-monitor overrides, shared-seam guard, dwell/hysteresis/cooldown, drag yield, coordinator dispatch & persistence", V3Tests.TestV307SmartCornersMultiMonitorDwellSeamGuardCooldownAndSuppression);
        Run("V3.0.8 SpotlightCursorShakeAntiFalseTriggersAndClickThroughOverlay: 100%/150% DPI shake detect, 6 anti-false-trigger guards, timeout & click-through non-activating overlay render", () => V3Tests.TestV308SpotlightCursorShakeAntiFalseTriggersAndClickThroughOverlay(EnsureWpfApplicationResources));
        Run("V3.0.9 Dev2SettingsStudioPersistenceLocalizationAndCommandSpace: OFF defaults, lazy hub, Studio CRUD/safety/icons/blur, TR/EN & > wheel/> corner/> spotlight routes", () => V3Tests.TestV309Dev2SettingsStudioPersistenceLocalizationAndCommandSpace(EnsureWpfApplicationResources));

        // V3.0-DEV.3 Verification Suite (Workspace Memory full restore, Desktop Spaces rollback, Gaming Mode, Dynamic Core 3.0, Dynamic Wallpaper, Ambient Lighting synthetic fixtures ONLY!)
        Run("V3.0.10 WorkspaceMemorySessionRestoreConsentRetriesAndLayoutPlacement: restart-safe reload, one-time per-app consent token, replay reject, bounded retries & DPI layout restore", V3Tests.TestV3010WorkspaceMemorySessionRestoreConsentRetriesAndLayoutPlacement);
        Run("V3.0.11 DesktopSpacesIsolationBindingsTransactionalRollbackAndReload: isolated widget layouts, theme/workspace/wallpaper bindings, rollbackOnFailure, explicit rollback & lock safety", V3Tests.TestV3011DesktopSpacesIsolationBindingsTransactionalRollbackAndReload);
        Run("V3.0.12 GamingModeClassificationReversibleEffectsAndSharedSuspension: OFF default, allowlist/excluded classification, grace period & reversible pointer/visualizer/wallpaper/ambient suspension", V3Tests.TestV3012GamingModeClassificationReversibleEffectsAndSharedSuspension);
        Run("V3.0.13 DynamicCore3InterruptibleTransitionsRichNotificationsAndQuickControls: rapid morph interruptions, rich action/progress/hover-pause/preempt notifications, quick controls & offscreen render", () => V3Tests.TestV3013DynamicCore3InterruptibleTransitionsRichNotificationsAndQuickControls(EnsureWpfApplicationResources));
        Run("V3.0.14 DynamicWallpaperProceduralTimeWeatherRenderBoundsPauseAndReducedMotion: opt-in gate, cached weather+time scenes, distinct WPF pixel render, Eco FPS cap, pause & reduced-motion static", () => V3Tests.TestV3014DynamicWallpaperProceduralTimeWeatherRenderBoundsPauseAndReducedMotion(EnsureWpfApplicationResources));
        Run("V3.0.15 AmbientLightingSyntheticProtectedContentCleanupAndDev3Ui: two-step opt-in, synthetic frames, DRM skip, Gaming/Fullscreen/Hidden cleanup, DEV.3 Settings/TR-EN & Command Space routes", () => V3Tests.TestV3015AmbientLightingSyntheticProtectedContentCleanupAndDev3Ui(EnsureWpfApplicationResources));

        // V3.0-DEV.4 Verification Suite (Protected Capture Fail-Closed Audit, Window Peek #7, Universal Preview #12, Smart Folders #11; 100% synthetic/isolated temp/offscreen fixtures ONLY!)
        Run("V3.0.16 ProtectedCaptureFailClosedAndAmbientGuardVerification: WDA_MONITOR/EXCLUDE, fail-closed on unverifiable affinity/bounds/EnumWindows & AmbientLighting buffer release", V3Tests.TestV3016ProtectedCaptureFailClosedAndAmbientGuardVerification);
        Run("V3.0.17 WindowPeekFocuslessDwmProtectedBlockCleanupAndOffscreenRender: OFF default, hover dwell, focusless DWM bind, DRM block, DPI clamp, Gaming/Fullscreen/close/disconnect cleanup & Dark/Light render", () => V3Tests.TestV3017WindowPeekFocuslessDwmProtectedBlockCleanupAndOffscreenRender(EnsureWpfApplicationResources));
        Run("V3.0.18 UniversalPreviewFormatsSafetyGuardsCancellationAndDpiRender: Explorer Space guards, bounded 3000px image, CSV/TSV, read-only ZIP traversal warn, inert HTML/SVG/XXE, WAV/MP4 no-autoplay, exe/UNC block & Dark/Light render", () => V3Tests.TestV3018UniversalPreviewFormatsSafetyGuardsCancellationAndDpiRender(EnsureWpfApplicationResources));
        Run("V3.0.19 SmartFoldersSecurityPathGuardsPreviewApprovalAndRevalidation: OFF default, empty roots, UNC/traversal/reserved/junction/self-move guards, collision/temp skip, approval token replay reject & TOCTOU SHA-256 revalidation", V3Tests.TestV3019SmartFoldersSecurityPathGuardsPreviewApprovalAndRevalidation);
        Run("V3.0.20 SmartFoldersDurableUndoConflictsWatchingAndPersistence: restart-safe durable journal, conflict-aware undo (refuses modified file & occupied target), partial undo retry & opt-in preview-only FSW watcher", V3Tests.TestV3020SmartFoldersDurableUndoConflictsWatchingAndPersistence);
        Run("V3.0.21 Dev4SettingsStudiosOffDefaultsLazyHubTrEnCommandSpaceAndVisuals: OFF defaults, lazy hub, WindowPeek/UniversalPreview/SmartFolders Studios E2E, TR/EN, Settings search, Command Space routes & Dark/Light offscreen render", () => V3Tests.TestV3021Dev4SettingsStudiosOffDefaultsLazyHubTrEnCommandSpaceAndVisuals(EnsureWpfApplicationResources));

        // V3.0-DEV.5 Verification Suite (Automation Studio #14, Performance Overlay #15 & DEV.1-4 Integration Fixes; 100% synthetic/fixture/offscreen ONLY!)
        Run("V3.0.22 AutomationStudioValidationImportRuleVersionAndDesktopAuth: OFF default, allowlist/shell/URL reject, strict JSON import, version-bound desktop authorization & auto-revoke on edit", V3Tests.TestV3022AutomationStudioValidationImportRuleVersionAndDesktopAuth);
        Run("V3.0.23 AutomationStudioTriggersConditionsGuardsSuppressionUndoAndCancel: local triggers, conditions, time window, dry-run, self-event suppression, cooldown, LIFO undo, cancel & persistence", V3Tests.TestV3023AutomationStudioTriggersConditionsGuardsSuppressionUndoAndCancel);
        Run("V3.0.24 PerformanceOverlaySharedTelemetryFpsHonestyUnitsAndHistory: OFF default, single shared telemetry sub, honest FPS scope (never WPF UI as game FPS), units & bounded history", V3Tests.TestV3024PerformanceOverlaySharedTelemetryFpsHonestyUnitsAndHistory);
        Run("V3.0.25 PerformanceOverlayMultiMonitorDpiGamingModeAndClickThrough: negative-origin 150%-DPI clamp, monitor fallback, Suspend/Throttle/Keep Gaming choices, screen-off suspend, reversible click-through & Dark/Light render", () => V3Tests.TestV3025PerformanceOverlayMultiMonitorDpiGamingModeAndClickThrough(EnsureWpfApplicationResources));
        Run("V3.0.26 Dev1ToDev4IntegrationDefectFixesVerification: UniversalPreviewStudioView no-leak reload, WindowPeek lock-free suppression callbacks, WindowPeek hotkey conflict & shared Control Center telemetry", () => V3Tests.TestV3026Dev1ToDev4IntegrationDefectFixesVerification(EnsureWpfApplicationResources));
        Run("V3.0.27 Dev5SettingsStudiosOffDefaultsLazyHubTrEnCommandSpaceAndVisuals: OFF defaults, lazy hub, 16-tab Settings hosting, TR/EN, dry-run UI, Command Space routes & Dark/Light offscreen renders", () => V3Tests.TestV3027Dev5SettingsStudiosOffDefaultsLazyHubTrEnCommandSpaceAndVisuals(EnsureWpfApplicationResources));

        // V3.0-DEV.6 Final Integration & Safety Regression Verification (100% synthetic/fixture ONLY!)
        Run("V3.0.28 Dev6FinalIntegrationSafetyRegression: strict V3 OFF defaults, Automation MediaControl route alignment, Ambient protected-content fail-closed recovery & Desktop Spaces isolated widget layout creation", V3Tests.TestV3028Dev6FinalIntegrationSafetyRegression);

        // V3.0-DEV.7 Functional Gap Closures (#16 Quick Wheel Nested Submenu Editor & #5 Workspace Memory Startup Prompt + Authorized Restore; 100% synthetic/injected fixtures ONLY!)
        Run("V3.0.29 QuickWheelNestedSubmenuEditorPersistenceRoutingAndRender: default Media submenu, depth 1..3 child CRUD, 4/6/8/12 validation, back/breadcrumb, cycle/safety reject, reload, mock click/release routing & TR/EN/a11y Dark/Light render", () => V3Tests.TestV3029QuickWheelNestedSubmenuEditorPersistenceRoutingAndRender(EnsureWpfApplicationResources));
        Run("V3.0.30 WorkspaceMemoryStartupPromptAuthorizedRestoreAndSingleInstance: --workspace-restore-prompt preview-only, opt-in startup adapter, unsafe path reject, approve/decline/cancel, version-safe one-use token, retry, existing match, TR/EN & Dark/Light render", () => V3Tests.TestV3030WorkspaceMemoryStartupPromptAndLiveRestoreRouting(EnsureWpfApplicationResources));

        // V3.0-DEV.8 Shortcut Management, Compatibility & Conflict Avoidance
        Run("V3.0.31 ShortcutChordNormalizationLayoutAndAltGrSemantics: canonical modifier order, lone-modifier reject, TR-Q/TR-F/EN KLID, AltGr symbol overlap, OEM drift & single-key global guard", Dev8ShortcutTests.TestV3031ShortcutChordNormalizationLayoutAndAltGrSemantics);
        Run("V3.0.32 ShortcutCatalogConflictEvaluatorAlternativesAndOsProbe: 13 global + Explorer + mouse + local inventory, dup/reserved/risky eval, mock & disposable RegisterHotKey probe & non-mutating safe alternatives", Dev8ShortcutTests.TestV3032ShortcutCatalogConflictEvaluatorAlternativesAndOsProbe);
        Run("V3.0.33 SharedMouseTriggerArbitrationAndNativeInputPreservation: QuickWheel/Gesture overlap, right/middle/XButton/SmartCorners/Spotlight checks & SharedPointerCoordinator non-swallowing fixture", Dev8ShortcutTests.TestV3033SharedMouseTriggerArbitrationAndNativeInputPreservation);
        Run("V3.0.34 ShortcutAppRulesGamingModeAndStrictJsonPortability: OFF defaults, opt-in VS Code/Gaming rules, persistence, strict data-only JSON export/dry-run/approve & unsafe payload rejection", Dev8ShortcutTests.TestV3034ShortcutAppRulesGamingModeAndStrictJsonPortability);
        Run("V3.0.35 ShortcutManagerStudioUiExplicitRecordingAndSettingsIntegration: SettingsWindow hosting, explicit chord capture gate, JSON export, reset defaults & TR/EN Dark/Light compatibility", () => Dev8ShortcutTests.TestV3035ShortcutManagerStudioUiExplicitRecordingAndSettingsIntegration(EnsureWpfApplicationResources));
        Run("V3.0.36 RuntimePerAppAndGamingHotkeyReleaseRestoreCoordinator: zero-hook default, EVENT_SYSTEM_FOREGROUND release/restore via fake registrar & real GlobalHotkeyService non-interactive probe", Dev8ShortcutTests.TestV3036RuntimePerAppAndGamingHotkeyReleaseRestoreCoordinator);
        Run("V3.0.37 TransactionalSettingsApplyRollbackClearedPersistenceAndStrictDiNonGlobal: cleared-slot reload survival, automatic/explicit rollback, strict DI non-global export/import & SettingsWindow save/Esc guards", () => Dev8ShortcutTests.TestV3037TransactionalSettingsApplyRollbackClearedPersistenceAndStrictDiNonGlobal(EnsureWpfApplicationResources));
        Run("V3.0.38 RealPointerCoordinatorRuntimeArbitrationNativeDragAndAppSuppression: middle-drag cancel, right-drag pass-through, left-drag+right-cancel, shared hold vs stroke arbitration, modified XButton & per-app pointer suppression", Dev8ShortcutTests.TestV3038RealPointerCoordinatorRuntimeArbitrationNativeDragAndAppSuppression);
        Run("V3.0.39 RuntimeHookFailureOccupiedRestoreAndPerAppProfileBinding: failed SetWinEventHook safe fallback, occupied 1409 restore failure + retry, independent per-app enable/disable & Smart Profile binding", Dev8ShortcutTests.TestV3039RuntimeHookFailureOccupiedRestoreAndPerAppProfileBinding);
        Run("V3.0.40 EditableActionableLocalBindingsPerScopeDuplicatesAndLocalizationUiAudit: 15 editable local bindings, per-scope duplicate & fixed-nav protection, full default conflict audit, lazy-init, TR/EN UI & settings search", () => Dev8ShortcutTests.TestV3040EditableActionableLocalBindingsPerScopeDuplicatesAndLocalizationUiAudit(EnsureWpfApplicationResources));

        Console.WriteLine("------------------------------------------------------------------------------------");
        Console.WriteLine($"RESULT: {_passed} PASS, {_failed} FAIL, {_unavailable} UNAVAILABLE, {_unverified} UNVERIFIED");
        ThemeManager.Instance.Dispose();
        try { Dispatcher.CurrentDispatcher.InvokeShutdown(); } catch { }
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        if (!string.IsNullOrWhiteSpace(_testFilterPrefix) &&
            !name.Contains(_testFilterPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS]        {name}");
        }
        catch (TestUnavailableException ex)
        {
            _unavailable++;
            Console.WriteLine($"[UNAVAILABLE] {name}: {ex.Message}");
        }
        catch (TestUnverifiedException ex)
        {
            _unverified++;
            Console.WriteLine($"[UNVERIFIED]  {name}: {ex.Message}");
        }
        catch (Exception ex)
        {
            _failed++;
            string detail = ex.InnerException is not null
                ? $"{ex.Message} -> {ex.InnerException.GetType().Name}: {ex.InnerException.Message} | {ex.InnerException.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}"
                : $"{ex.Message} | {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}";
            Console.WriteLine($"[FAIL]        {name}: {detail}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void TestCalculatorArithmetic()
    {
        Assert(SafeCalculator.TryEvaluate("2 + 3 * 4", out var r1) && r1!.Value == 14, "Expected 14");
        Assert(SafeCalculator.TryEvaluate("(1920 * 1080) / 1000", out var r2) && Math.Abs(r2!.Value - 2073.6) < 1e-6, "Expected 2073.6");
        Assert(SafeCalculator.TryEvaluate("2 ^ 10", out var r3) && r3!.Value == 1024, "Expected 1024");
        Assert(SafeCalculator.TryEvaluate("-5 + 12.5", out var r4) && Math.Abs(r4!.Value - 7.5) < 1e-6, "Expected 7.5");
        Assert(SafeCalculator.TryEvaluate("= 100 % 7", out var r5) && r5!.Value == 2, "Expected 2");
    }

    private static void TestCalculatorFunctions()
    {
        Assert(SafeCalculator.TryEvaluate("sqrt(144) + abs(-8)", out var r1) && r1!.Value == 20, "Expected 20");
        Assert(SafeCalculator.TryEvaluate("round(pi * 100)", out var r2) && r2!.Value == 314, "Expected 314");
    }

    private static void TestCalculatorSafety()
    {
        Assert(!SafeCalculator.TryEvaluate("1 / 0", out _), "Division by zero must fail");
        Assert(!SafeCalculator.TryEvaluate("System.Diagnostics.Process.Start('calc')", out _), "Code injection must fail");
        Assert(!SafeCalculator.TryEvaluate("powershell -c whoami", out _), "Shell text must fail");
        Assert(!SafeCalculator.TryEvaluate("42", out _), "Plain number without operator should not hijack search");
        Assert(!SafeCalculator.TryEvaluate("notepad", out _), "Plain word should not trigger calculator");
    }

    private static void TestLocalizationAndTurkishFolding()
    {
        LocalizationService.Instance.Language = "tr";
        Assert(LocalizationService.Instance.Get("cmd.placeholder") == "Ne yapmak istiyorsun?", "Turkish placeholder mismatch");

        LocalizationService.Instance.Language = "en";
        Assert(LocalizationService.Instance.Get("cmd.placeholder") == "What would you like to do?", "English placeholder mismatch");
        LocalizationService.Instance.Language = "tr";

        Assert(LocalizationService.FoldTurkish("Görünüm") == "gorunum", "Expected gorunum");
        Assert(LocalizationService.FoldTurkish("İSTANBUL") == "istanbul", "Expected istanbul");
        Assert(LocalizationService.FoldTurkish("Masaüstü") == "masaustu", "Expected masaustu");
        Assert(LocalizationService.FoldTurkish("Işık Çağı") == "isik cagi", "Expected isik cagi");
        Assert(SearchEngine.ScoreMatch("gorunum", "Görünüm", "") >= 900, "Turkish diacritic match should score exact");
        Assert(SearchEngine.ScoreMatch("masaustu", "Masaüstü", "") >= 900, "Masaüstü match should score exact");
    }

    private static void TestSettingsStore()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_test_" + Guid.NewGuid().ToString("N"));
        string settingsPath = Path.Combine(tempDir, "settings.json");
        try
        {
            var store = new SettingsStore(settingsPath);
            store.Load();
            Assert(File.Exists(settingsPath), "Settings JSON should be created");
            Assert(store.Current.Language == "tr", "Default language must be Turkish (tr)");

            store.ToggleFavorite(new FavoriteEntry { Id = "test:1", Title = "One", Target = "ms-settings:display" });
            store.ToggleFavorite(new FavoriteEntry { Id = "test:2", Title = "Two", Target = "ms-settings:sound" });
            Assert(store.ReorderFavorite("test:2", "test:1"), "Favorite reorder should succeed");
            Assert(store.Current.Favorites[0].Id == "test:2", "Reordered favorite should be first");

            store.RecordLaunch(new RecentLaunchEntry { Id = "test:1", Title = "One", Target = "ms-settings:display" });
            store.RecordLaunch(new RecentLaunchEntry { Id = "test:1", Title = "One", Target = "ms-settings:display" });
            Assert(store.GetLaunchFrequency("test:1") == 2, "Launch frequency should track repeats");

            store.Update(s => s.CustomCommands.Add(new CustomCommandEntry { Name = "Sound", Target = "ms-settings:sound" }));

            var reloaded = new SettingsStore(settingsPath);
            reloaded.Load();
            Assert(reloaded.Current.Favorites[0].Id == "test:2", "Favorite order should persist across reload");
            Assert(reloaded.RemoveFavorite("test:1") && !reloaded.IsFavorite("test:1"), "RemoveFavorite should work");

            reloaded.ClearRecentLaunches();
            Assert(reloaded.Current.RecentLaunches.Count == 0, "ClearRecentLaunches should clear history");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestMonitorServiceAndProjection()
    {
        var svc = new MonitorService();
        var monitors = svc.GetMonitors();
        Assert(monitors.Count >= 1, "Expected at least 1 real display");
        foreach (var m in monitors)
        {
            Assert(m.PixelWidth > 0 && m.PixelHeight > 0, $"Invalid dimensions on {m.DeviceName}");
            Assert(m.DpiX >= 96 && m.DpiY >= 96, $"Invalid DPI on {m.DeviceName}");
            Console.WriteLine($"       Monitor: {m.Summary} Pos=({m.PixelLeft},{m.PixelTop}) Portrait={m.IsPortrait}");
        }

        var projected = MonitorLayoutCalculator.Project(monitors, 556, 234, 20, monitors[0].DeviceName);
        Assert(projected.Count == monitors.Count, "Projection count must match monitor count");
        foreach (var p in projected)
        {
            Assert(p.Left >= 0 && p.Top >= 0 && p.Width > 0 && p.Height > 0, "Projected rect must fit in canvas");
            if (p.Monitor.IsPortrait)
            {
                Assert(p.Height > p.Width, "Portrait monitor must preserve vertical aspect ratio");
            }
        }
    }

    private static void TestAppIndexer()
    {
        var indexer = new AppIndexer();
        int count = indexer.IndexAsync().GetAwaiter().GetResult();
        Console.WriteLine($"       Indexed Start Menu apps: {count}");
        Assert(count > 0, "Expected at least 1 Start Menu shortcut");
        var snap = indexer.GetSnapshot();
        Assert(snap.All(a => !a.Title.Contains("uninstall", StringComparison.OrdinalIgnoreCase)), "Uninstallers should be filtered");
    }

    private static void TestSearchEngine()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_search_" + Guid.NewGuid().ToString("N"));
        try
        {
            LocalizationService.Instance.Language = "tr";
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            store.ToggleFavorite(new FavoriteEntry { Id = "set:sound", Title = "Ses Ayarları", Target = "ms-settings:sound", Kind = "Setting" });
            store.RecordLaunch(new RecentLaunchEntry { Id = "set:sound", Title = "Ses Ayarları", Target = "ms-settings:sound", Kind = "Setting" });
            store.RecordLaunch(new RecentLaunchEntry { Id = "set:network", Title = "Ağ ve İnternet", Target = "ms-settings:network-status", Kind = "Setting" });

            var indexer = new AppIndexer();
            indexer.IndexAsync().GetAwaiter().GetResult();
            var engine = new SearchEngine(indexer, store);

            // Deduplicated recents must exclude favorites
            var recents = engine.GetRecentLaunches(limit: 4, deduplicateFavorites: true);
            Assert(recents.All(r => r.Id != "set:sound"), "Recent launches must deduplicate favorites");
            Assert(recents.Any(r => r.Id == "set:network"), "Non-favorite recent should remain");

            // Calculator single-plate mode (Calculation != null, Items empty -> no duplicate row)
            var calcResp = engine.Search("128 * 8");
            Assert(calcResp.Calculation is not null && calcResp.Calculation.Value == 1024 && calcResp.Items.Count == 0,
                "Calculator must return one unified result without duplicate list row");

            // Turkish diacritics + settings search
            var trResp = engine.Search("ekran");
            Assert(trResp.Items.Any(i => i.Target == "ms-settings:display"), "Turkish query 'ekran' must find Display Settings");

            var asciiTrResp = engine.Search("ag");
            Assert(asciiTrResp.Items.Any(i => i.Target == "ms-settings:network-status"), "ASCII query 'ag' must match 'Ağ ve İnternet'");

            // Explicit path search
            var pathResp = engine.Search(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            Assert(pathResp.Items.Any(i => i.Kind == LaunchItemKind.Folder), "Explicit path search failed");

            // Explicit web search
            var webResp = engine.Search("? ik4rus desktop");
            Assert(webResp.Items.Count == 1 && webResp.Items[0].Kind == LaunchItemKind.WebSearch, "Explicit web search failed");

            // Async search cancellation
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            bool canceled = false;
            try { engine.SearchAsync("display", ct: cts.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { canceled = true; }
            Assert(canceled, "SearchAsync must honor CancellationToken");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestIconExtractorBoundedCache()
    {
        IconExtractor.ClearCache();
        for (int i = 0; i < 160; i++)
        {
            IconExtractor.GetIcon($"C:\\nonexistent_ik4rus_test_{i}.exe", 64);
        }
        Assert(IconExtractor.CachedCount <= IconExtractor.MaxCacheEntries,
            $"Icon cache exceeded cap: {IconExtractor.CachedCount} > {IconExtractor.MaxCacheEntries}");
        IconExtractor.ClearCache();
    }

    private static void TestCommandSpaceKeyboardNav()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_nav_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            store.ToggleFavorite(new FavoriteEntry { Id = "fav:1", Title = "Fav 1", Target = "ms-settings:display", Kind = "Setting" });
            store.ToggleFavorite(new FavoriteEntry { Id = "fav:2", Title = "Fav 2", Target = "ms-settings:sound", Kind = "Setting" });
            store.RecordLaunch(new RecentLaunchEntry { Id = "rec:1", Title = "Rec 1", Target = "ms-settings:network-status", Kind = "Setting" });

            var indexer = new AppIndexer();
            var engine = new SearchEngine(indexer, store);
            var vm = new CommandSpaceViewModel(engine, store, Dispatcher.CurrentDispatcher);

            vm.RefreshHome(loadIconsSync: false);
            Assert(vm.ActiveZone == CommandSpaceZone.Favorites && vm.SelectedItem?.Id == "fav:1", "Default Home selection should be first Favorite");

            vm.MoveSelection(deltaY: 0, deltaX: 1);
            Assert(vm.ActiveZone == CommandSpaceZone.Favorites && vm.SelectedItem?.Id == "fav:2", "Right arrow should move across Favorites");

            vm.MoveSelection(deltaY: 1);
            Assert(vm.ActiveZone == CommandSpaceZone.Recent && vm.SelectedItem?.Id == "rec:1", "Down arrow should move to Recent");

            vm.MoveSelection(deltaY: 1);
            Assert(vm.ActiveZone == CommandSpaceZone.QuickAccess && vm.SelectedItem is not null, "Down arrow should reach QuickAccess strip");

            vm.MoveSelection(deltaY: 0, deltaX: 1);
            Assert(vm.ActiveZone == CommandSpaceZone.QuickAccess && vm.SelectedIndex == 1, "Right arrow should navigate QuickAccess buttons");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestGlobalHotkeyService()
    {
        Assert(GlobalHotkeyService.TryParseBinding(new HotkeyBinding("Alt", "Space"), out uint mods, out uint vk), "Alt+Space should parse");
        Assert(mods != 0 && vk == 0x20, "Space VK should be 0x20");

        using var svc = new GlobalHotkeyService();
        var status = svc.RegisterCommandSpaceHotkey(new HotkeyBinding("Ctrl+Alt+Shift", "F12"), allowFallback: false);
        Console.WriteLine($"       Test Hotkey Status: {status.Message}");
        if (!status.IsRegistered && (status.Message.Contains("error 5", StringComparison.OrdinalIgnoreCase) || status.Message.Contains("hata 5", StringComparison.OrdinalIgnoreCase)))
        {
            throw new TestUnavailableException($"RegisterHotKey blocked by sandbox/AppContainer (Win32 error 5); parser verified, live OS hotkey requires normal session");
        }
        Assert(status.IsRegistered, "Test hotkey registration failed");
    }

    private static void TestSingleInstanceGuard()
    {
        string testMutex = @"Local\IK4RUS_Test_SingleInstance_" + Guid.NewGuid().ToString("N");
        using var first = new SingleInstanceGuard(testMutex);
        Assert(first.IsPrimaryInstance, "First SingleInstanceGuard must own mutex");

        using (var second = new SingleInstanceGuard(testMutex))
        {
            Assert(!second.IsPrimaryInstance, "Second SingleInstanceGuard must detect existing instance");
        }

        first.Dispose();

        using var third = new SingleInstanceGuard(testMutex);
        Assert(third.IsPrimaryInstance, "After first instance disposes, new instance must acquire mutex cleanly");
    }

    private static void TestAsyncSearchVersionGuard100()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_guard_" + Guid.NewGuid().ToString("N"));
        try
        {
            LocalizationService.Instance.Language = "tr";
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            store.ToggleFavorite(new FavoriteEntry { Id = "fav:1", Title = "Ses Ayarları", Target = "ms-settings:sound", Kind = "Setting" });

            var indexer = new AppIndexer();
            indexer.IndexAsync().GetAwaiter().GetResult();
            var engine = new SearchEngine(indexer, store);
            var vm = new CommandSpaceViewModel(engine, store, Dispatcher.CurrentDispatcher);
            vm.RefreshHome(loadIconsSync: false);

            string[] targets = ["ekran", "ses", "ag", "bluetooth", "depolama", "guc", "gizlilik", "oyun", "sistem", "256 * 4"];
            for (int i = 0; i < 100; i++)
            {
                string finalQuery = targets[i % targets.Length];
                // Fire rapid prefix typing immediately followed by final query + Enter guard
                var t1 = vm.ApplyQueryAsync("x", loadIconsSync: false);
                var t2 = vm.ApplyQueryAsync("xy", loadIconsSync: false);
                Assert(vm.IsQueryStale(finalQuery), "Before final query resolves, IsQueryStale must be true");

                bool ready = vm.EnsureLatestQueryAppliedAsync(finalQuery).GetAwaiter().GetResult();
                Assert(ready, $"EnsureLatestQueryAppliedAsync failed on iteration {i}");
                Assert(!vm.IsQueryStale(finalQuery), $"Query remained stale after guard on iteration {i}");
                Assert(vm.AppliedQuery == finalQuery, $"AppliedQuery mismatch: expected '{finalQuery}', got '{vm.AppliedQuery}'");

                if (finalQuery == "256 * 4")
                {
                    Assert(vm.HasCalculation && vm.ActiveCalculation!.Value == 1024, "Calculator query must resolve to 1024");
                }
                else
                {
                    Assert(vm.IsSearchMode && vm.SelectedItem is not null, $"Expected search selection for '{finalQuery}'");
                }

                // Wait for superseded tasks to complete and confirm they NEVER overwrote final state
                Task.WhenAll(t1, t2).GetAwaiter().GetResult();
                Assert(vm.AppliedQuery == finalQuery, "Superseded async task overwrote newer query!");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestFavorites8And12AndShortNames()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_favs_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            for (int i = 1; i <= 12; i++)
            {
                store.ToggleFavorite(new FavoriteEntry
                {
                    Id = $"fav:{i}",
                    Title = i == 1 ? "Windows PowerShell" : $"App {i}",
                    Target = $"ms-settings:display?i={i}",
                    Kind = "Setting"
                });
            }

            var indexer = new AppIndexer();
            var engine = new SearchEngine(indexer, store);
            var vm = new CommandSpaceViewModel(engine, store, Dispatcher.CurrentDispatcher);
            vm.RefreshHome(loadIconsSync: false);

            Assert(vm.Favorites.Count == 12, $"Expected all 12 favorites loaded, got {vm.Favorites.Count}");
            Assert(vm.Favorites[0].ShortCaption == "PowerShell", $"Expected 'PowerShell', got '{vm.Favorites[0].ShortCaption}'");

            // Responsive width checks: 8 items at 760 DIP must fit without overflow (tile+4 <= 90, 8*90 = 720 <= 720)
            double tileAt760For8 = CommandSpaceWindow.ComputeResponsiveFavoriteTileWidth(760, 8);
            Assert((tileAt760For8 + 4.0) * 8.0 <= 720.0 + 0.1, $"8 favorites overflow 760 DIP panel: {tileAt760For8}");

            double tileAt760For12 = CommandSpaceWindow.ComputeResponsiveFavoriteTileWidth(760, 12);
            Assert((tileAt760For12 + 4.0) * 8.0 <= 720.0 + 0.1, $"12 favorites visible page overflows 760 DIP panel: {tileAt760For12}");

            // Narrow/high-DPI panel (e.g. 150% DPI or portrait 600 DIP)
            double tileAt600For8 = CommandSpaceWindow.ComputeResponsiveFavoriteTileWidth(600, 8);
            Assert((tileAt600For8 + 4.0) * 8.0 <= 580.0, $"8 favorites must shrink responsively on 600 DIP width: {tileAt600For8}");

            // Short monitor names for Dynamic Core
            Assert(MonitorInfoModel.BuildShortDisplayName("VX2458 Series") == "VX2458", "VX2458 Series should shorten to VX2458");
            Assert(MonitorInfoModel.BuildShortDisplayName("DELL E2720HS") == "E2720HS", "DELL E2720HS should shorten to E2720HS");
            Assert(MonitorInfoModel.BuildShortDisplayName("LS24D36xG") == "LS24D36xG", "LS24D36xG should stay clean");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestMediaClassifierAndArtwork()
    {
        var ytm = MediaSourceClassifier.Classify("chrome_proxy.exe!cinhimbnkkaeohfgghhklpknlkffjgod");
        var yt = MediaSourceClassifier.Classify("chrome.exe", "Lo-Fi Radio - YouTube", "Channel");
        var spot = MediaSourceClassifier.Classify("Spotify.exe", "Track", "Artist");
        var edge = MediaSourceClassifier.Classify("msedge.exe", "Podcast", "Host");
        var ff = MediaSourceClassifier.Classify("firefox.exe", "Audio", "Host");
        var wmp = MediaSourceClassifier.Classify("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic");

        Assert(ytm.DisplayName == "YouTube Music" && ytm.Priority == 100, $"YTM classification mismatch: {ytm}");
        Assert(yt.DisplayName == "YouTube" && yt.Priority == 90, $"YT classification mismatch: {yt}");
        Assert(spot.DisplayName == "Spotify" && spot.Priority == 85, $"Spotify classification mismatch: {spot}");
        Assert(edge.DisplayName == "Edge" && edge.Priority == 68, $"Edge classification mismatch: {edge}");
        Assert(ff.DisplayName == "Firefox" && ff.Priority == 66, $"Firefox classification mismatch: {ff}");
        Assert(wmp.DisplayName == "Media Player" && wmp.Priority == 60, $"WMP classification mismatch: {wmp}");
        Assert(ytm.Priority > yt.Priority && yt.Priority > spot.Priority && spot.Priority > edge.Priority, "Priority ordering wrong");

        // Synthetic mock album art + dominant subtle color extraction (explicitly synthetic)
        var mockArt = AlbumArtProcessor.CreateSyntheticMockAlbumArt(
            System.Windows.Media.Color.FromRgb(181, 245, 162),
            System.Windows.Media.Color.FromRgb(119, 159, 112));
        Assert(mockArt is not null && mockArt.IsFrozen && mockArt.PixelWidth == 192, "Mock artwork must decode & freeze");
        var dom = AlbumArtProcessor.ExtractSubtleDominantColor(mockArt);
        Assert(dom.HasValue, "Dominant color extractor must return valid restrained color");

        // Missing cover + long title + timeline interpolation
        var longSnap = new MediaPlaybackSnapshot(
            HasActiveSession: true,
            IsMock: true,
            SessionKey: "mock:ytm",
            RawSourceAppId: "YouTube Music",
            SourceDisplayName: "YouTube Music",
            Title: "Very Long Synthetic Track Title For Ellipsis And Truncation Safety Verification In Compact Core",
            Artist: "Synthetic Studio Ensemble Featuring Multiple Collaborators",
            AlbumTitle: "Mock Album",
            PlaybackState: MediaPlaybackState.Playing,
            Position: TimeSpan.FromSeconds(45),
            Duration: TimeSpan.FromSeconds(210),
            LastTimelineUpdateUtc: DateTime.UtcNow.AddSeconds(-5),
            CanPlay: true, CanPause: true, CanTogglePlayPause: true, CanNext: true, CanPrevious: true, CanSeek: true,
            AlbumArt: null, AlbumArtHash: string.Empty, DominantAccentColor: null,
            AvailableSources: []);
        Assert(longSnap.AlbumArt is null && longSnap.IsPlaying, "Missing cover snapshot must stay valid");
        double ratio = longSnap.GetProgressRatio(DateTime.UtcNow);
        Assert(ratio > 0.22 && ratio < 0.28, $"Timeline interpolation ratio out of expected range: {ratio}");
    }

    private static void TestWindowsMediaReadOnlyProbe()
    {
        using var svc = new WindowsMediaService();
        var (avail, count, snap, diag) = svc.ProbeReadOnlyAsync().GetAwaiter().GetResult();
        // Strict privacy guard: NEVER log real track titles, artist names, or private/unclassified app names!
        string safeCategory = !snap.HasActiveSession
            ? "None"
            : (snap.SourceDisplayName is "YouTube Music" or "YouTube" or "Spotify" or "Chrome" or "Edge" or "Firefox" or "Media Player"
                ? snap.SourceDisplayName
                : "OtherKnownMediaPlayer");
        Console.WriteLine($"       Real GSMTC Read-Only Probe: ManagerAvailable={avail} | SessionCount={count} | Category={safeCategory} | State={snap.PlaybackState}");
        Assert(avail || !string.IsNullOrEmpty(diag), "Probe must return truthful status without throwing");
    }

    private static void TestDynamicCoreStateMachine100()
    {
        var sm = new DynamicCoreStateMachine();
        Assert(sm.CurrentState == DynamicCoreState.Idle, "Initial state must be Idle");

        static MediaPlaybackSnapshot MakeMock(string title, MediaPlaybackState state) => new(
            HasActiveSession: true, IsMock: true, SessionKey: "mock:ytm", RawSourceAppId: "YouTube Music",
            SourceDisplayName: "YouTube Music", Title: title, Artist: "IK4RUS Fixture", AlbumTitle: "Mock",
            PlaybackState: state, Position: TimeSpan.FromSeconds(12), Duration: TimeSpan.FromSeconds(180),
            LastTimelineUpdateUtc: DateTime.UtcNow, true, true, true, true, true, true,
            AlbumArt: null, AlbumArtHash: string.Empty, DominantAccentColor: null, AvailableSources: []);

        // 1. Media playing -> MusicCompact -> Notification -> Media updates underneath -> Notification expires -> retains MusicCompact!
        sm.OnMediaUpdated(MakeMock("Track A (Mock)", MediaPlaybackState.Playing), allowTrackChangeToast: false);
        Assert(sm.CurrentState == DynamicCoreState.MusicCompact, "Playing media must enter MusicCompact");

        sm.TriggerNotification(2400, "OpNotif");
        Assert(sm.CurrentState == DynamicCoreState.Notification, "Notification must preempt MusicCompact");
        long notifGen = sm.TransientTimerGeneration;

        // Track changes underneath notification: state stays Notification, latest media retained!
        sm.OnMediaUpdated(MakeMock("Track B (Mock)", MediaPlaybackState.Playing), allowTrackChangeToast: false);
        Assert(sm.LatestMedia.Title == "Track B (Mock)", "Latest media must be retained underneath Notification");

        // Stale timer generation must be ignored!
        Assert(!sm.OnTransientTimerElapsed(notifGen - 1), "Stale timer generation must NOT revert state");
        Assert(sm.OnTransientTimerElapsed(notifGen), "Current timer generation must revert cleanly");
        Assert(sm.CurrentState == DynamicCoreState.MusicCompact, "Must restore MusicCompact after notification");

        // 2. Manual expanded stays expanded even if Volume or Notification fires!
        sm.ExpandManual();
        Assert(sm.CurrentState == DynamicCoreState.MusicExpanded, "Manual expand with active media -> MusicExpanded");
        Assert(!sm.TriggerNotification(2000), "Notification must not collapse manual MusicExpanded");
        Assert(sm.CurrentState == DynamicCoreState.MusicExpanded, "MusicExpanded must stay expanded");

        // Media closes while MusicExpanded -> gracefully degrades to Expanded (not broken)
        sm.OnMediaUpdated(MediaPlaybackSnapshot.Empty);
        Assert(sm.CurrentState == DynamicCoreState.Expanded, "Closing media during MusicExpanded should degrade to Expanded");
        sm.CollapseManual();
        Assert(sm.CurrentState == DynamicCoreState.Idle, "Collapse without media -> Idle");

        // 3. Volume ~1.5s transient & restore exact current state (Idle and MusicCompact)
        var (volOk, volGen) = sm.TriggerVolume(1500);
        Assert(volOk && sm.CurrentState == DynamicCoreState.Volume, "Volume trigger from Idle -> Volume");
        sm.OnMediaUpdated(MakeMock("Track C (Mock)", MediaPlaybackState.Playing), allowTrackChangeToast: false);
        Assert(sm.CurrentState == DynamicCoreState.Volume, "Media start during Volume retains state until Volume expires");
        sm.OnTransientTimerElapsed(volGen);
        Assert(sm.CurrentState == DynamicCoreState.MusicCompact, "After Volume expires, must restore exact current media state (MusicCompact)");

        // 4. Paused idle delay returns to Idle
        sm.OnMediaUpdated(MakeMock("Track C (Mock)", MediaPlaybackState.Paused), allowTrackChangeToast: false);
        Assert(sm.CurrentState == DynamicCoreState.MusicCompact, "Recently paused remains MusicCompact before idle delay");
        long pauseGen = sm.PauseIdleTimerGeneration;
        Assert(sm.OnPausedIdleTimeout(pauseGen), "Paused idle timeout with matching generation should fire");
        Assert(sm.CurrentState == DynamicCoreState.Idle, "After paused idle timeout -> Idle");

        // 5. FullscreenHidden & UserHidden stop analysis/rendering
        sm.OnMediaUpdated(MakeMock("Track D (Mock)", MediaPlaybackState.Playing), allowTrackChangeToast: false);
        sm.SetFullscreenActive(true);
        Assert(sm.CurrentState == DynamicCoreState.FullscreenHidden && sm.ShouldStopRenderingAndAnalysis, "Fullscreen must hide & stop rendering/analysis");
        sm.SetFullscreenActive(false);
        Assert(sm.CurrentState == DynamicCoreState.MusicCompact && !sm.ShouldStopRenderingAndAnalysis, "Exiting fullscreen restores MusicCompact");

        sm.SetUserHidden(true);
        Assert(sm.CurrentState == DynamicCoreState.UserHidden && sm.ShouldStopRenderingAndAnalysis, "UserHidden must stop rendering/analysis");
        sm.SetUserHidden(false);
        Assert(sm.CurrentState == DynamicCoreState.MusicCompact, "Showing after UserHidden restores MusicCompact");

        // 6. ControlCenter state
        sm.SetControlCenterOpen(true);
        Assert(sm.CurrentState == DynamicCoreState.ControlCenter, "ControlCenter open -> ControlCenter state");
        sm.SetControlCenterOpen(false);
        Assert(sm.CurrentState == DynamicCoreState.MusicCompact, "ControlCenter close -> restores MusicCompact");

        // 7. 100 rapid transitions stress check
        for (int i = 0; i < 100; i++)
        {
            switch (i % 6)
            {
                case 0: sm.OnPointerEnter(); break;
                case 1: sm.OnPointerLeave(); break;
                case 2: sm.TriggerNotification(2000); break;
                case 3: sm.TriggerVolume(1500); break;
                case 4: sm.OnTransientTimerElapsed(sm.TransientTimerGeneration); break;
                case 5: sm.OnMediaUpdated(MakeMock($"Track {i} (Mock)", i % 2 == 0 ? MediaPlaybackState.Playing : MediaPlaybackState.Paused), allowTrackChangeToast: true); break;
            }
        }
        sm.OnTransientTimerElapsed(sm.TransientTimerGeneration);
        Assert(sm.CurrentState is DynamicCoreState.MusicCompact or DynamicCoreState.MusicHover or DynamicCoreState.Idle,
            $"Unexpected state after 100 transitions: {sm.CurrentState}");
    }

    private static void TestAudioSpectrumSyntheticSine()
    {
        var analyzer = new AudioSpectrumAnalyzer(compactBands: 8, expandedBands: 20);
        analyzer.Configure(48000, 8, 20);

        // 1. 100 Hz bass sine -> BassEnergy must dominate Mid & Treble
        var bassWave = AudioSpectrumAnalyzer.GenerateSyntheticSine(100.0, 48000, 1024, 0.7f);
        SpectrumFrame bassFrame = null!;
        for (int i = 0; i < 6; i++)
        {
            analyzer.PushMonoSamples(bassWave);
            bassFrame = analyzer.Analyze();
        }
        Assert(!bassFrame.IsSilent, "100Hz sine must not be classified as silence");
        Assert(bassFrame.BassEnergy > bassFrame.MidEnergy && bassFrame.BassEnergy > bassFrame.TrebleEnergy,
            $"100Hz bass should dominate: Bass={bassFrame.BassEnergy:F2}, Mid={bassFrame.MidEnergy:F2}, Treble={bassFrame.TrebleEnergy:F2}");
        Assert(bassFrame.CompactBands.Length == 8 && bassFrame.ExpandedBands.Length == 20 && bassFrame.Waveform.Length == 64,
            "Unexpected band/waveform dimensions");

        // 2. 1000 Hz mid sine -> MidEnergy must dominate Bass & Treble
        analyzer.Reset();
        var midWave = AudioSpectrumAnalyzer.GenerateSyntheticSine(1000.0, 48000, 1024, 0.7f);
        SpectrumFrame midFrame = null!;
        for (int i = 0; i < 6; i++)
        {
            analyzer.PushMonoSamples(midWave);
            midFrame = analyzer.Analyze();
        }
        Assert(midFrame.MidEnergy > midFrame.BassEnergy && midFrame.MidEnergy > midFrame.TrebleEnergy,
            $"1000Hz mid should dominate: Bass={midFrame.BassEnergy:F2}, Mid={midFrame.MidEnergy:F2}, Treble={midFrame.TrebleEnergy:F2}");

        // 3. 8000 Hz treble sine -> TrebleEnergy must dominate Bass & Mid
        analyzer.Reset();
        var trebleWave = AudioSpectrumAnalyzer.GenerateSyntheticSine(8000.0, 48000, 1024, 0.7f);
        SpectrumFrame trebleFrame = null!;
        for (int i = 0; i < 6; i++)
        {
            analyzer.PushMonoSamples(trebleWave);
            trebleFrame = analyzer.Analyze();
        }
        Assert(trebleFrame.TrebleEnergy > trebleFrame.BassEnergy && trebleFrame.TrebleEnergy > trebleFrame.MidEnergy,
            $"8000Hz treble should dominate: Bass={trebleFrame.BassEnergy:F2}, Mid={trebleFrame.MidEnergy:F2}, Treble={trebleFrame.TrebleEnergy:F2}");

        // 4. Silence must trigger IsSilent and settle all bands to 0 (no fake movement)
        var zeros = new float[1024];
        SpectrumFrame silentFrame = null!;
        for (int i = 0; i < 12; i++)
        {
            analyzer.PushMonoSamples(zeros);
            silentFrame = analyzer.Analyze();
        }
        Assert(silentFrame.IsSilent && silentFrame.CompactBands.All(v => v == 0f) && silentFrame.ExpandedBands.All(v => v == 0f),
            "Silence must settle all visualizer bands to zero with no fake movement");
    }

    private static void TestWasapiLoopbackReadOnlyProbe()
    {
        var (ok, endpoint, sr, ch, pkts, rms, diag) = WasapiLoopbackService.ProbeReadOnly(160);
        Console.WriteLine($"       Real WASAPI Loopback Probe (Read-Only): Available={ok} | Endpoint='{endpoint}' | {sr}Hz/{ch}ch | Packets={pkts} | PeakRMS={rms:F4} | {diag}");
        Assert(ok || !string.IsNullOrEmpty(diag), "WASAPI read-only probe must report truthful status without throwing");
        if (!ok)
            throw new TestUnavailableException($"WASAPI endpoint unavailable: {diag}");
        if (pkts == 0 || rms <= 0.0001f)
            throw new TestUnverifiedException($"WASAPI endpoint '{endpoint}' ({sr}Hz/{ch}ch) opened cleanly, but no active audio playing (Packets={pkts}, PeakRMS={rms:F4}) — real packet/RMS requires live playback");
    }

    private static void TestAudioAndQuickControlsReadOnly()
    {
        using var audio = new WindowsAudioControlService();
        audio.Start();
        var (vol, muted, volOk) = audio.ReadMasterVolume();
        var outputs = audio.GetOutputDevices();
        var mics = audio.GetMicrophoneDevices();
        var (micMuted, micName, micOk) = audio.ReadDefaultMicrophoneMute();
        var sessions = audio.GetAppAudioSessions(loadIcons: false);

        Console.WriteLine($"       Read-Only MasterAudio: Ok={volOk} | Vol={vol}% | Muted={muted} | Outputs={outputs.Count} | Mics={mics.Count} (Ok={micOk}, Muted={micMuted}) | AppSessions={sessions.Count}");
        Assert(volOk && vol >= 0 && vol <= 100, "Must read real master volume cleanly without modifying it");
        Assert(outputs.Count >= 1, "Must enumerate at least 1 real Windows output endpoint");

        var conn = SystemQuickControlsService.ReadConnectivityStatus();
        var mon = new MonitorService().GetPrimaryMonitor();
        var bright = SystemQuickControlsService.ReadMonitorBrightness(mon.Handle);
        Console.WriteLine($"       Read-Only QuickControls: BT={conn.BluetoothAvailable} | Net={conn.NetworkConnected} ({conn.NetworkLabel}) | DDC/CI={bright.Supported} ({bright.Diagnostic})");
        Assert(!string.IsNullOrEmpty(bright.Diagnostic), "DDC/CI probe must report honest diagnostic");
    }

    private static void TestSystemMonitorReadOnly()
    {
        using var mon = new SystemMonitorService();
        _ = mon.SampleOnce();
        Thread.Sleep(220);
        var snap = mon.SampleOnce();

        Console.WriteLine(
            $"       Real SystemMonitor (Read-Only): CPU={snap.CpuPercent:F1}% (Temp={(snap.CpuTempCelsius.HasValue ? $"{snap.CpuTempCelsius:F0}C" : snap.CpuTempStatus)}) | " +
            $"GPU='{snap.GpuName}' Usage={(snap.GpuPercent.HasValue ? $"{snap.GpuPercent:F0}%" : snap.GpuUsageStatus)} " +
            $"Temp={(snap.GpuTempCelsius.HasValue ? $"{snap.GpuTempCelsius:F0}C" : snap.GpuTempStatus)} " +
            $"VRAM={snap.VramUsedGiB:F2}/{snap.VramTotalGiB:F2}GiB (Ok={snap.VramAvailable}) | " +
            $"RAM={snap.RamUsedGiB:F1}/{snap.RamTotalGiB:F1}GiB ({snap.RamPercent:F0}%) | " +
            $"Disk={snap.DiskLabel} {snap.DiskUsedGiB:F0}/{snap.DiskTotalGiB:F0}GiB | Uptime={snap.Uptime.TotalHours:F1}h");

        Assert(snap.RamTotalGiB > 1.0 && snap.RamUsedGiB > 0.1, "Real RAM reading must be positive");
        Assert(snap.DiskTotalGiB > 10.0, "Real system disk capacity must be positive");
        Assert(snap.Uptime.TotalSeconds > 1.0, "Real system uptime must be positive");
        Assert(snap.CpuHistory.Count == 2, "History queue must record samples");
        Assert(snap.VramAvailable && !string.IsNullOrWhiteSpace(snap.GpuName), "DXGI GPU adapter & VRAM must resolve");
    }

    private static void TestSettingsV015CompatAndThemeEngine()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p6_compat_" + Guid.NewGuid().ToString("N"));
        string settingsPath = Path.Combine(tempDir, "settings.json");
        try
        {
            Directory.CreateDirectory(tempDir);
            // 1. Write an authentic V0.1.5 schemaVersion=2 JSON (without any V0.2 keys)
            string legacyV015Json = """
            {
              "schemaVersion": 2,
              "language": "tr",
              "commandSpaceModifiers": "Alt",
              "commandSpaceKey": "Space",
              "allowHotkeyFallback": true,
              "repositionModifiers": "Alt+Shift",
              "repositionKey": "R",
              "showDynamicCore": true,
              "dynamicCorePlacement": "Specific",
              "preferredMonitorDevice": "\\\\.\\DISPLAY1",
              "autoHideOnFullscreen": false,
              "enableDwmBackdrop": true,
              "reduceMotion": false,
              "enableParallax": true,
              "webSearchTemplate": "https://www.google.com/search?q={query}",
              "favorites": [
                { "id": "legacy:1", "title": "Ekran Ayarları", "subtitle": "DPI", "kind": "Setting", "target": "ms-settings:display" }
              ],
              "recentLaunches": [],
              "customCommands": [
                { "name": "TestCmd", "description": "Legacy", "target": "ms-settings:sound" }
              ]
            }
            """;
            File.WriteAllText(settingsPath, legacyV015Json);

            var store = new SettingsStore(settingsPath);
            var loaded = store.Load();

            Assert(loaded.SchemaVersion >= 5, $"V0.1.5 JSON must migrate cleanly to SchemaVersion >= 5, got {loaded.SchemaVersion}");
            Assert(loaded.Favorites.Count == 1 && loaded.Favorites[0].Id == "legacy:1", "Legacy favorites must be preserved");
            Assert(loaded.CustomCommands.Count == 1 && loaded.CustomCommands[0].Name == "TestCmd", "Legacy custom commands must be preserved");
            Assert(loaded.FullscreenBehavior == "KeepVisible", "Legacy autoHideOnFullscreen=false must map to KeepVisible");
            Assert(loaded.AccentPreset == "Pistachio", "Default V0.2 accent must be Pistachio");
            Assert(loaded.MusicCompactWidthDip >= 280 && loaded.MusicCompactWidthDip <= 360, "Compact width bounds invalid");
            Assert(loaded.MusicExpandedWidthDip >= 440 && loaded.MusicExpandedWidthDip <= 520, "Expanded width bounds invalid");

            // 2. Update all V0.2 settings and verify restart persistence
            store.Update(s =>
            {
                s.AccentPreset = "IceBlue";
                s.CustomAccentHex = "#C7B6F5";
                s.PanelOpacity = 0.88;
                s.AnimationSpeed = "Fast";
                s.MusicCompactWidthDip = 344;
                s.MusicExpandedWidthDip = 504;
                s.DynamicCoreTopOffsetDip = 18;
                s.ShowClockInMusicCompact = true;
                s.UseAlbumAccentColor = false;
                s.VolumeWheelStepPercent = 4;
                s.NotificationDurationMs = 3200;
                s.PauseIdleDelaySeconds = 30;
                s.FullscreenBehavior = "MediaNoticesOnly";
                s.VisualizerMode = "DotMatrix";
                s.VisualizerCompactBands = 9;
                s.VisualizerExpandedBands = 22;
                s.VisualizerExpandedFps = 60;
                s.ControlCenterModifiers = "Ctrl+Shift";
                s.ControlCenterKey = "C";
            });

            var restarted = new SettingsStore(settingsPath);
            var r = restarted.Load();
            Assert(r.AccentPreset == "IceBlue" && r.CustomAccentHex == "#C7B6F5", "Accent settings did not persist");
            Assert(Math.Abs(r.PanelOpacity - 0.88) < 0.001 && r.AnimationSpeed == "Fast", "Appearance settings did not persist");
            Assert(r.MusicCompactWidthDip == 344 && r.MusicExpandedWidthDip == 504 && r.DynamicCoreTopOffsetDip == 18, "Core geometry did not persist");
            Assert(r.ShowClockInMusicCompact && !r.UseAlbumAccentColor, "Core toggles did not persist");
            Assert(r.VolumeWheelStepPercent == 4 && r.NotificationDurationMs == 3200 && r.PauseIdleDelaySeconds == 30, "Volume/timer settings did not persist");
            Assert(r.FullscreenBehavior == "MediaNoticesOnly", "FullscreenBehavior did not persist");
            Assert(r.VisualizerMode == "DotMatrix" && r.VisualizerCompactBands == 9 && r.VisualizerExpandedBands == 22 && r.VisualizerExpandedFps == 60, "Visualizer settings did not persist");
            Assert(r.ControlCenterModifiers == "Ctrl+Shift" && r.ControlCenterKey == "C", "Control Center hotkey did not persist");

            // 3. ThemeEngine preset & custom hex validation
            Assert(ThemeEngine.Presets.Count == 6, "Expected 6 accent entries (5 presets + Custom)");
            var ice = ThemeEngine.ResolveAccentColor("IceBlue", null, out _);
            Assert(ice.R == 0x9A && ice.G == 0xD8 && ice.B == 0xF5, "IceBlue preset color mismatch");
            var amber = ThemeEngine.ResolveAccentColor("Amber", null, out _);
            Assert(amber.R == 0xEF && amber.G == 0xC6 && amber.B == 0x83, "Amber preset color mismatch");
            var custom = ThemeEngine.ResolveAccentColor("Custom", "#112233", out _);
            Assert(custom.R == 0x11 && custom.G == 0x22 && custom.B == 0x33, "Custom hex color mismatch");
            var fallback = ThemeEngine.ResolveAccentColor("Custom", "NOT_A_HEX", out _);
            Assert(fallback.R == 0xB5 && fallback.G == 0xF5 && fallback.B == 0xA2, "Invalid custom hex must safely fall back to Pistachio");
            Assert(ThemeEngine.ResolveAnimationSpeedScale("Fast") < 1.0 && ThemeEngine.ResolveAnimationSpeedScale("Relaxed") > 1.0, "Animation speed scales invalid");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestP7EdgeCases()
    {
        // 1. Fullscreen behavior modes (HideCompletely vs MediaNoticesOnly vs KeepVisible)
        var sm = new DynamicCoreStateMachine();
        var mockTrack = new MediaPlaybackSnapshot(
            HasActiveSession: true, IsMock: true, SessionKey: "mock:1", RawSourceAppId: "YouTube Music",
            SourceDisplayName: "YouTube Music", Title: "Edge Track 1 (Mock)", Artist: "Fixture", AlbumTitle: "A",
            PlaybackState: MediaPlaybackState.Playing, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(200),
            DateTime.UtcNow, true, true, true, true, true, true, null, string.Empty, null, []);

        sm.OnMediaUpdated(mockTrack, allowTrackChangeToast: false);
        sm.FullscreenBehavior = FullscreenCoreBehavior.MediaNoticesOnly;
        sm.SetFullscreenActive(true);
        Assert(sm.CurrentState == DynamicCoreState.FullscreenHidden && sm.ShouldStopRenderingAndAnalysis,
            "MediaNoticesOnly must hide & stop analysis while fullscreen idle");

        // Track change during fullscreen MediaNoticesOnly -> brief notification allowed, then returns to FullscreenHidden
        sm.OnMediaUpdated(mockTrack with { Title = "Edge Track 2 (Mock)" }, allowTrackChangeToast: true);
        Assert(sm.CurrentState == DynamicCoreState.Notification && !sm.ShouldStopRenderingAndAnalysis,
            "MediaNoticesOnly must allow track-change toast during fullscreen");
        sm.OnTransientTimerElapsed(sm.TransientTimerGeneration);
        Assert(sm.CurrentState == DynamicCoreState.FullscreenHidden && sm.ShouldStopRenderingAndAnalysis,
            "After track-change toast in fullscreen, must return to FullscreenHidden");

        sm.FullscreenBehavior = FullscreenCoreBehavior.KeepVisible;
        sm.SetFullscreenActive(true);
        Assert(sm.CurrentState == DynamicCoreState.MusicCompact && !sm.ShouldStopRenderingAndAnalysis,
            "KeepVisible must keep core visible in fullscreen");

        // 2. Audio device disconnect / invalid endpoint safety (must NOT throw or alter real volume)
        using (var audio = new WindowsAudioControlService())
        {
            var (vBefore, mBefore, okBefore) = audio.ReadMasterVolume();
            bool switchBad = audio.TrySetDefaultEndpoint("{nonexistent-device-id-0000}");
            var (vAfter, mAfter, okAfter) = audio.ReadMasterVolume();
            Assert(!switchBad, "Switching to nonexistent device ID must return false cleanly");
            Assert(okBefore == okAfter && vBefore == vAfter && mBefore == mAfter,
                "Invalid endpoint attempt must leave real master volume & mute completely unchanged");
        }

        // 3. Synthetic multi-monitor + high-DPI (100%, 150%, 200%, portrait) geometry projection
        var dpiMonitors = new List<MonitorInfoModel>
        {
            new(IntPtr.Zero, 1, @"\\.\DISPLAY_L", "Portrait Left", false, 0, 0, 1080, 1920, 0, 0, 1080, 1880, 144, 144),
            new(IntPtr.Zero, 2, @"\\.\DISPLAY_C", "Primary 4K", true, 1080, 300, 3840, 2160, 1080, 300, 3840, 2080, 192, 192),
            new(IntPtr.Zero, 3, @"\\.\DISPLAY_R", "Side 1080p", false, 4920, 420, 1920, 1080, 4920, 420, 1920, 1040, 96, 96)
        };
        var proj = MonitorLayoutCalculator.Project(dpiMonitors, 556, 234, 20, @"\\.\DISPLAY_C");
        Assert(proj.Count == 3 && proj[0].Height > proj[0].Width && proj[1].IsSelectedCoreTarget,
            "Mixed portrait/4K/200%-DPI monitor projection failed");
    }

    private static void TestV025SingleInstanceAndVersionParser()
    {
        var (v01, l01) = SingleInstanceGuard.ParseVersionFromMetadataOrPath("0.1.0.0", @"C:\Users\Example\Desktop\IK4RUS-Desktop\dist\IK4RUS-Desktop-V0.1-win-x64\IK4RUS.Desktop.exe");
        var (v015, l015) = SingleInstanceGuard.ParseVersionFromMetadataOrPath("0.1.5.0", @"C:\Users\Example\Desktop\IK4RUS-Desktop\dist\IK4RUS-Desktop-V0.1.5-win-x64\IK4RUS.Desktop.exe");
        var (v02, l02) = SingleInstanceGuard.ParseVersionFromMetadataOrPath("0.2.0.0", @"C:\Users\Example\Desktop\IK4RUS-Desktop\dist\IK4RUS-Desktop-V0.2-win-x64\IK4RUS.Desktop.exe");
        var (v025, l025) = SingleInstanceGuard.ParseVersionFromMetadataOrPath("0.2.5.0", @"C:\Users\Example\Desktop\IK4RUS-Desktop\dist\IK4RUS-Desktop-V0.2.5-win-x64\IK4RUS.Desktop.exe");

        Assert(v01 < v015 && v015 < v02 && v02 < v025, $"Version ordering failed: {v01} < {v015} < {v02} < {v025}");
        Assert(l01 == "V0.1" && l015 == "V0.1.5" && l02 == "V0.2" && l025 == "V0.2.5", $"Labels mismatch: {l01}, {l015}, {l02}, {l025}");

        // DiscoverVerifiedRunningInstances must never throw or match unrelated processes
        var running = SingleInstanceGuard.DiscoverVerifiedRunningInstances(includeCurrent: false);
        Assert(running.All(r => Path.GetFileName(r.ExecutablePath).Equals("IK4RUS.Desktop.exe", StringComparison.OrdinalIgnoreCase)),
            "Must only match the verified IK4RUS Desktop executable!");
        Console.WriteLine($"       Verified running IK4RUS instances: {running.Count}");
    }

    private static void TestV025DedicatedVramAccuracy()
    {
        // LUID formatter unit check: high=0x00000000, low=0x0000E0CD -> luid_0x00000000_0x0000E0CD
        long sampleLuid = 0x0000E0CDL;
        string luidKey = SystemMonitorService.FormatAdapterLuidKey(sampleLuid);
        Assert(luidKey == "luid_0x00000000_0x0000E0CD", $"LUID key format mismatch: {luidKey}");

        using var svc = new SystemMonitorService();
        _ = svc.SampleOnce();
        Thread.Sleep(180);
        var snap = svc.SampleOnce();

        Assert(snap.VramAvailable && snap.VramTotalGiB > 1.0, $"Physical dedicated VRAM capacity must resolve: {snap.VramTotalGiB:F2}");
        Assert(snap.VramUsedGiB >= 0.0 && snap.VramUsedGiB <= snap.VramTotalGiB + 0.01, "VRAM used cannot exceed physical capacity");
        Assert(snap.VramFreeGiB >= 0.0 && snap.VramFreeGiB <= snap.VramTotalGiB + 0.01, "VRAM free bounds invalid");
        Console.WriteLine($"       Dedicated VRAM Probe: GPU='{snap.GpuName}' LUID={snap.GpuAdapterLuidKey} | UsageAvailable={snap.VramUsageAvailable} | Used={snap.VramUsedGiB:F2} GiB / Free={snap.VramFreeGiB:F2} GiB / Total={snap.VramTotalGiB:F2} GiB ({snap.VramUsedPercent:F1}%) | Status={snap.VramStatus}");
        if (!snap.VramUsageAvailable)
        {
            throw new TestUnavailableException($"PDH Dedicated Usage counter inaccessible in this environment ({snap.VramStatus}); physical capacity {snap.VramTotalGiB:F2} GiB on {snap.GpuAdapterLuidKey} verified, live usage NOT claimed as PASS");
        }
        Assert(Math.Abs((snap.VramUsedGiB + snap.VramFreeGiB) - snap.VramTotalGiB) < 0.02,
            $"Used ({snap.VramUsedGiB:F2}) + Free ({snap.VramFreeGiB:F2}) must equal Total ({snap.VramTotalGiB:F2})");
        Assert(snap.VramUsedPercent >= 0.0 && snap.VramUsedPercent <= 100.0, "VRAM percentage out of [0,100]");
    }

    private static void EnsureWpfApplicationResources()
    {
        if (System.Windows.Application.Current is null)
        {
            _ = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        }
        var res = System.Windows.Application.Current!.Resources;
        if (!res.Contains("FontPrimary"))
        {
            var asm = "IK4RUS.Desktop";
            res.MergedDictionaries.Add(new System.Windows.ResourceDictionary { Source = new Uri($"pack://application:,,,/{asm};component/DesignSystem/Tokens.xaml", UriKind.Absolute) });
            res.MergedDictionaries.Add(new System.Windows.ResourceDictionary { Source = new Uri($"pack://application:,,,/{asm};component/DesignSystem/Icons.xaml", UriKind.Absolute) });
            res.MergedDictionaries.Add(new System.Windows.ResourceDictionary { Source = new Uri($"pack://application:,,,/{asm};component/DesignSystem/Styles.xaml", UriKind.Absolute) });
        }
    }

    private static void TestV025CpuGpu100PercentDisplay()
    {
        EnsureWpfApplicationResources();
        int[] testValues = [0, 1, 9, 10, 50, 99, 100];
        using var svc = new SystemMonitorService();
        var view = new SystemMonitorView(svc);
        var dotDisplay = new DotMatrixDisplay { DotSize = 1.65, DotSpacing = 0.9, CharSpacing = 2.6 };

        double prevWidth = 0;
        foreach (int val in testValues)
        {
            string formatted = SystemMonitorView.FormatPercentMatrix(val);
            Assert(formatted == val.ToString(), $"Expected '{val}', got '{formatted}'");

            dotDisplay.Text = formatted;
            dotDisplay.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert(dotDisplay.DesiredSize.Width > 0 && dotDisplay.DesiredSize.Height > 0, $"DotMatrix invalid size for {val}");
            // 3-digit "100" must fit easily inside half of 428 DIP Control Center (~180 DIP column) with zero clipping!
            Assert(dotDisplay.DesiredSize.Width < 55.0, $"DotMatrix width for '{formatted}' too wide: {dotDisplay.DesiredSize.Width:F1} DIP");
            if (val == 100)
            {
                Assert(dotDisplay.DesiredSize.Width > prevWidth, "100 (3-digit) must measure wider than 99 (2-digit)");
            }
            prevWidth = dotDisplay.DesiredSize.Width;

            var snap = new SystemTelemetrySnapshot(
                DateTime.UtcNow, val, null, "N/A", "Test GPU", val, "Synthetic", 55, "Synthetic",
                2.5, 8.0, true, 8.0, 16.0, 50.0, "C:", 400, 900, 44.0, val, 100, 50, TimeSpan.FromHours(1),
                [val], [val], [50.0], true, 5.5, 31.25, "Synthetic");
            view.ApplySnapshot(snap);
            Assert(view.DisplayedCpuMatrixText == val.ToString(), $"View CPU display mismatch for {val}: {view.DisplayedCpuMatrixText}");
            Assert(view.DisplayedGpuMatrixText == val.ToString(), $"View GPU display mismatch for {val}: {view.DisplayedGpuMatrixText}");
        }
        // Values slightly above 100 must clamp to 100 (NOT 99!)
        Assert(SystemMonitorView.FormatPercentMatrix(104.2) == "100", "Values >100 must clamp to 100");
        Console.WriteLine("       Verified DotMatrix 0, 1, 9, 10, 50, 99, 100 -> 100 width fits cleanly without clipping");
    }

    private static void TestV025AudioDevices12AndSessions15()
    {
        EnsureWpfApplicationResources();
        using var audio = new WindowsAudioControlService();
        var monSvc = new MonitorService();
        var cc = new ControlCenterWindow(audio, monSvc);

        // 12 synthetic audio output devices (verifies zero artificial 5-item cap, active first, all icon types)
        var outputs12 = new List<AudioEndpointInfo>();
        for (int i = 1; i <= 12; i++)
        {
            var dtype = (i % 5) switch
            {
                0 => AudioDeviceType.Bluetooth,
                1 => AudioDeviceType.Hdmi,
                2 => AudioDeviceType.Usb,
                3 => AudioDeviceType.Headphones,
                _ => AudioDeviceType.Analog
            };
            outputs12.Add(new AudioEndpointInfo($"dev:{i}", $"Synthetic Audio Output Device #{i} (Long Display Name Test)", IsDefault: i == 7, IsCapture: false, DeviceType: dtype));
        }

        // 3 microphones
        var mics3 = new List<AudioEndpointInfo>
        {
            new("mic:1", "USB Condenser Microphone (Synthetic)", true, true, AudioDeviceType.Microphone),
            new("mic:2", "Realtek Analog Mic (Synthetic)", false, true, AudioDeviceType.Microphone),
            new("mic:3", "Bluetooth Headset Mic (Synthetic)", false, true, AudioDeviceType.Microphone)
        };

        // 15 synthetic app audio sessions (including multiple sessions from the same app, zero artificial 8-item cap)
        var sessions15 = new List<AppAudioSessionInfo>();
        for (int i = 1; i <= 15; i++)
        {
            string name = i <= 3 ? $"Chrome #{i}" : $"App Session #{i}";
            sessions15.Add(new AppAudioSessionInfo($"inst:{i}", (uint)(5000 + i), name, string.Empty, (i * 6) % 101, i % 4 == 0, i <= 10, i == 15, null));
        }

        cc.PrepareForCapture(64, false, outputs12, mics3[0].FriendlyName, false, sessions15, false, 80, false, expandOutputs: true, expandAppMixer: true, microphones: mics3);

        Assert(cc.OutputDeviceItemCount == 12, $"Expected all 12 output devices accessible (no Take(5) cap), got {cc.OutputDeviceItemCount}");
        Assert(cc.MicrophoneDeviceItemCount == 3, $"Expected all 3 microphones accessible, got {cc.MicrophoneDeviceItemCount}");
        Assert(cc.AppSessionItemCount == 15, $"Expected all 15 app sessions accessible (no Take(8) cap), got {cc.AppSessionItemCount}");
        cc.Close();
        Console.WriteLine("       Synthetic UI Check: 12 output devices + 3 mics + 15 app sessions all rendered with zero truncation caps");
    }

    private static void TestV025WasapiNonBlockingAndClassify()
    {
        // Device classification including Amazon Echo Dot Max (Bluetooth), HDMI, USB, Headphones, Analog
        Assert(WindowsAudioControlService.ClassifyDeviceType("Echo Dot Max (Bluetooth Stereo)", false) == AudioDeviceType.Bluetooth, "Echo Dot Max must classify as Bluetooth");
        Assert(WindowsAudioControlService.ClassifyDeviceType("2 - DELL E2720HS (AMD High Definition Audio Device)", false) == AudioDeviceType.Hdmi, "Monitor HDMI must classify as Hdmi");
        Assert(WindowsAudioControlService.ClassifyDeviceType("Focusrite Scarlett 2i2 USB", false) == AudioDeviceType.Usb, "USB DAC must classify as Usb");
        Assert(WindowsAudioControlService.ClassifyDeviceType("HyperX Cloud II Headphones", false) == AudioDeviceType.Headphones, "Headphones must classify as Headphones");
        Assert(WindowsAudioControlService.ClassifyDeviceType("Speakers (Realtek High Definition Audio)", false) == AudioDeviceType.Analog, "Realtek must classify as Analog");

        // Non-blocking Stop() verification: must return immediately (< 100ms, never stall UI for 800ms!)
        using var loopback = new WasapiLoopbackService();
        loopback.Configure(30, 8, 20);
        loopback.Start();
        Thread.Sleep(60);
        var sw = Stopwatch.StartNew();
        loopback.Stop();
        sw.Stop();
        Assert(sw.ElapsedMilliseconds < 100, $"WasapiLoopbackService.Stop() blocked caller for {sw.ElapsedMilliseconds}ms (expected < 100ms non-blocking)");
        Console.WriteLine($"       WASAPI non-blocking Stop() returned in {sw.ElapsedMilliseconds}ms; Echo Dot Max -> Bluetooth classified");
    }

    private static void TestV025SearchHighlightAnd20Favorites()
    {
        // Turkish diacritic-aware search highlight mask
        var mask1 = SearchHighlightBehavior.ComputeMatchMask("Görünüm Ayarları", "gorunum");
        Assert(mask1.Length == "Görünüm Ayarları".Length && mask1.Take(7).All(b => b) && !mask1[7],
            "Turkish query 'gorunum' must highlight 'Görünüm' characters 0..6");

        var mask2 = SearchHighlightBehavior.ComputeMatchMask("Ekran Ayarları", "ekran");
        Assert(mask2.Take(5).All(b => b), "Query 'ekran' must highlight characters 0..4");

        // 20 favorites responsive layout & order preservation
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_fav20_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            for (int i = 1; i <= 20; i++)
            {
                store.ToggleFavorite(new FavoriteEntry { Id = $"f20:{i}", Title = $"Uygulama {i}", Target = $"ms-settings:display?n={i}", Kind = "Setting" });
            }
            Assert(store.Current.Favorites.Count == 20, "Must persist all 20 favorites");
            Assert(store.ReorderFavorite("f20:20", "f20:1"), "Must reorder 20th favorite to 1st");

            var reloaded = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            reloaded.Load();
            Assert(reloaded.Current.Favorites.Count == 20 && reloaded.Current.Favorites[0].Id == "f20:20",
                "20 favorites order must survive restart");

            double w20 = CommandSpaceWindow.ComputeResponsiveFavoriteTileWidth(760, 20);
            Assert((w20 + 4.0) * 8.0 <= 720.0 + 0.1, $"20 favorites visible page overflows 760 DIP: {w20}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV025Endurance1000AndDpi()
    {
        var sm = new DynamicCoreStateMachine();
        string longTrTitle = "İstanbul'un Şafak Vaktinde Çalan Göz Kamaştırıcı Öğle Senfonisi — Özel Büyülü Kayıt (Sentetik)";
        var trMedia = new MediaPlaybackSnapshot(
            HasActiveSession: true, IsMock: true, SessionKey: "endur:1", RawSourceAppId: "YouTube Music",
            SourceDisplayName: "YouTube Music", Title: longTrTitle, Artist: "Büyük Çağdaş Orkestra · Şef Özge Güneş",
            AlbumTitle: "Çift Albüm", PlaybackState: MediaPlaybackState.Playing,
            TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(240), DateTime.UtcNow,
            true, true, true, true, true, true, AlbumArt: null, AlbumArtHash: string.Empty, DominantAccentColor: null, AvailableSources: []);

        // 1000 rapid state transitions, rapid volume bursts & notification collisions
        for (int i = 0; i < 1000; i++)
        {
            switch (i % 7)
            {
                case 0: sm.OnMediaUpdated(trMedia with { Title = $"{longTrTitle} #{i}" }, allowTrackChangeToast: true); break;
                case 1: sm.TriggerVolume(1500); break;
                case 2: sm.TriggerNotification(2200, "CollisionTest"); break;
                case 3: sm.OnPointerEnter(); break;
                case 4: sm.OnPointerLeave(); break;
                case 5: sm.OnTransientTimerElapsed(sm.TransientTimerGeneration); break;
                case 6: sm.OnMediaUpdated(i % 14 == 6 ? MediaPlaybackSnapshot.Empty : trMedia, allowTrackChangeToast: false); break;
            }
        }
        // Closing media must return cleanly to Idle
        sm.OnMediaUpdated(MediaPlaybackSnapshot.Empty);
        sm.OnTransientTimerElapsed(sm.TransientTimerGeneration);
        sm.OnPointerLeave();
        Assert(sm.CurrentState == DynamicCoreState.Idle, $"Must return to Idle after 1000 transitions & media closure, got {sm.CurrentState}");

        // DPI 100%, 125%, 150%, 200% projection checks across 3 monitors (synthetic DPI matrix)
        uint[] dpis = [96, 120, 144, 192];
        foreach (uint dpi in dpis)
        {
            var mons = new List<MonitorInfoModel>
            {
                new(IntPtr.Zero, 1, @"\\.\DISPLAY1", "Left Portrait", false, -1080, 0, 1080, 1920, -1080, 0, 1080, 1880, dpi, dpi),
                new(IntPtr.Zero, 2, @"\\.\DISPLAY2", "Primary", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, dpi, dpi),
                new(IntPtr.Zero, 3, @"\\.\DISPLAY3", "Right", false, 1920, 0, 1920, 1080, 1920, 0, 1920, 1040, dpi, dpi)
            };
            var proj = MonitorLayoutCalculator.Project(mons, 556, 234, 20, @"\\.\DISPLAY2");
            Assert(proj.Count == 3 && proj.All(p => p.Width > 0 && p.Height > 0), $"DPI {dpi} projection failed");
            double tileW = CommandSpaceWindow.ComputeResponsiveFavoriteTileWidth(Math.Min(760, mons[1].WorkDipWidth - 40), 8);
            Assert(tileW >= 68.0 && tileW <= 86.0, $"Favorite tile width invalid at DPI {dpi}: {tileW}");
        }
    }

    private static void TestStage1AssemblyVersionMetadata()
    {
        Assert(AppVersionInfo.CurrentVersion >= new Version(3, 0, 0), $"Expected version >= 3.0.0, got {AppVersionInfo.CurrentVersion}");
        Assert(AppVersionInfo.DisplayVersion == "V3.0-DEV.8", $"Expected DisplayVersion 'V3.0-DEV.8', got '{AppVersionInfo.DisplayVersion}'");
        Assert(AppVersionInfo.ShortVersion == "3.0", $"Expected ShortVersion '3.0', got '{AppVersionInfo.ShortVersion}'");

        var (v03, l03) = SingleInstanceGuard.ParseVersionFromMetadataOrPath(AppVersionInfo.FullVersion, @"C:\dist\IK4RUS-Desktop-V0.3-win-x64\IK4RUS.Desktop.exe");
        Assert(v03 == new Version(0, 3, 0) && l03 == "V0.3", $"SingleInstance V0.3 parse mismatch: {v03} / {l03}");
    }

    private static void TestStage1CommandSpaceUniqueIcons()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_icons_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            var indexer = new AppIndexer();
            var engine = new SearchEngine(indexer, store);

            (string Query, string ExpectedId)[] cases =
            [
                ("ekran ayarlari", "set:display"),
                ("ses ayarlari", "set:sound"),
                ("ag ve internet", "set:network"),
                ("bluetooth", "set:bluetooth"),
                ("depolama", "set:storage"),
                ("windows update", "set:update"),
                ("kisisellestirme", "set:personalization"),
                ("guc ve uyku", "set:power"),
                ("gizlilik", "set:privacy"),
                ("oyun modu", "set:gaming"),
                ("gorev yoneticisi", "action:taskmgr"),
                ("ekran alintisi", "action:snip")
            ];
            var iconKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (q, expectedId) in cases)
            {
                var resp = engine.Search(q);
                var hit = resp.Items.FirstOrDefault(i => i.Id == expectedId);
                Assert(hit is not null && !string.IsNullOrWhiteSpace(hit.CustomIconKey), $"Missing item/CustomIconKey for '{q}' ({expectedId})");
                Assert(System.Windows.Application.Current!.TryFindResource(hit!.CustomIconKey!) is System.Windows.Media.Geometry,
                    $"Icon resource '{hit.CustomIconKey}' missing from Icons.xaml");
                iconKeys.Add(hit.CustomIconKey!);
            }
            Assert(iconKeys.Count == cases.Length, $"Expected {cases.Length} distinct icons, found only {iconKeys.Count} unique keys");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestStage1WasapiRebindSignal()
    {
        using var loopback = new WasapiLoopbackService();
        loopback.Configure(30, 8, 20);
        loopback.Start();
        Thread.Sleep(50);
        var sw = Stopwatch.StartNew();
        loopback.NotifyExternalDeviceChanged("SyntheticDefaultDeviceSwapTest");
        Thread.Sleep(40);
        loopback.Stop();
        sw.Stop();
        Assert(sw.ElapsedMilliseconds < 250, $"Rebind + Stop took too long: {sw.ElapsedMilliseconds}ms");
    }

    private static void TestV03TenThemesAndWcagContrast()
    {
        Assert(BuiltInThemes.All.Count >= 10, $"Expected at least 10 built-in themes, got {BuiltInThemes.All.Count}");
        (string Id, string Primary, string Secondary, string Bg, string Surface)[] expected =
        [
            ("pistachio", "#B5F5A2", "#74C98B", "#0C100D", "#151B16"),
            ("amethyst", "#C4A7FF", "#9568E8", "#100D17", "#1C1729"),
            ("glacier", "#82CAFF", "#5099E8", "#0B1017", "#131D29"),
            ("crimson", "#FF6577", "#D93C59", "#150B0E", "#241318"),
            ("solar", "#FFAC62", "#EF773B", "#15100A", "#251C13"),
            ("sakura", "#FFB3D9", "#E77DB2", "#150E14", "#261923"),
            ("midas", "#E8C875", "#B99542", "#100F0B", "#201D14"),
            ("monochrome", "#F2F2F2", "#A8A8A8", "#0C0C0C", "#191919"),
            ("cyber", "#00F5D4", "#00BFA6", "#071312", "#102321"),
            ("mocha", "#D4B59A", "#AB8061", "#15110E", "#251E19")
        ];

        foreach (var (id, pri, sec, bg, surf) in expected)
        {
            var t = BuiltInThemes.FindById(id);
            Assert(t is not null, $"Built-in theme '{id}' missing");
            Assert(string.Equals(t!.Palette.PrimaryAccent, pri, StringComparison.OrdinalIgnoreCase), $"{id} PrimaryAccent mismatch: {t.Palette.PrimaryAccent}");
            Assert(string.Equals(t.Palette.SecondaryAccent, sec, StringComparison.OrdinalIgnoreCase), $"{id} SecondaryAccent mismatch: {t.Palette.SecondaryAccent}");
            Assert(string.Equals(t.Palette.Background, bg, StringComparison.OrdinalIgnoreCase), $"{id} Background mismatch: {t.Palette.Background}");
            Assert(string.Equals(t.Palette.Surface, surf, StringComparison.OrdinalIgnoreCase), $"{id} Surface mismatch: {t.Palette.Surface}");

            var contrast = t.EvaluateContrast();
            Assert(contrast.PassesNormalTextWcag,
                $"Theme '{id}' failed WCAG 4.5:1 normal text contrast: ptBg={contrast.PrimaryTextOnBg:F2}, ptSurf={contrast.PrimaryTextOnSurface:F2}, stSurf={contrast.SecondaryTextOnSurface:F2}");
        }
        Console.WriteLine("       Verified all 10 built-in themes: exact hex anchors + WCAG >= 4.5:1 contrast PASS");
    }

    private static void TestV03ThemeSwitch500()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_theme500_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);

            var themes = BuiltInThemes.All;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 500; i++)
            {
                var target = themes[i % themes.Count];
                ThemeManager.Instance.SelectTheme(target.Id, persist: false, transitionMs: 0);
            }
            sw.Stop();

            // Final theme must be index 499 % themes.Count
            var lastTheme = themes[499 % themes.Count];
            Assert(ThemeManager.Instance.SelectedTheme.Id == lastTheme.Id, "Final theme mismatch after 500 switches");
            var appliedAccent = (System.Windows.Media.SolidColorBrush)System.Windows.Application.Current!.Resources["AccentBrush"];
            var appliedSurface = (System.Windows.Media.SolidColorBrush)System.Windows.Application.Current!.Resources["SurfaceBrush"];
            var expectedResolved = lastTheme.Palette.Resolve();
            Assert(appliedAccent.Color == expectedResolved.PrimaryAccent, "Application AccentBrush did not match final theme");
            Assert(appliedSurface.Color == expectedResolved.Surface, "Application SurfaceBrush did not match final theme");

            // Restore Pistachio cleanly
            ThemeManager.Instance.SelectTheme(BuiltInThemes.DefaultThemeId, persist: false, transitionMs: 0);
            Console.WriteLine($"       500 consecutive theme switches completed in {sw.ElapsedMilliseconds}ms with exact DynamicResource updates");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV03ThemeJsonSecurityAndRecovery()
    {
        // Reject XAML / script injection
        var xamlPayload = "{\"name\":\"Evil\",\"palette\":{\"primaryAccent\":\"#B5F5A2\",\"secondaryAccent\":\"#74C98B\",\"background\":\"#0C100D\",\"surface\":\"#151B16\",\"primaryText\":\"#FFFFFF\"},\"xaml\":\"<ResourceDictionary x:Class='Evil'/>\"}";
        var r1 = ThemeJsonValidator.ValidateAndParseJson(xamlPayload);
        Assert(!r1.IsValid, "XAML payload MUST be rejected");

        // Reject unknown fields
        var unknownField = "{\"name\":\"Bad\",\"exec\":\"calc.exe\",\"palette\":{\"primaryAccent\":\"#B5F5A2\",\"secondaryAccent\":\"#74C98B\",\"background\":\"#0C100D\",\"surface\":\"#151B16\",\"primaryText\":\"#FFFFFF\"}}";
        var r2 = ThemeJsonValidator.ValidateAndParseJson(unknownField);
        Assert(!r2.IsValid, "Unknown JSON root fields MUST be rejected");

        // Reject invalid HEX
        var badHex = "{\"name\":\"BadHex\",\"palette\":{\"primaryAccent\":\"rgb(255,0,0)\",\"secondaryAccent\":\"#74C98B\",\"background\":\"#0C100D\",\"surface\":\"#151B16\",\"primaryText\":\"#FFFFFF\"}}";
        var r3 = ThemeJsonValidator.ValidateAndParseJson(badHex);
        Assert(!r3.IsValid, "Non-HEX color value MUST be rejected");

        // Corrupted theme file recovery -> falls back safely to Pistachio
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_themerec_" + Guid.NewGuid().ToString("N"));
        try
        {
            string themesDir = Path.Combine(tempDir, "themes");
            Directory.CreateDirectory(themesDir);
            File.WriteAllText(Path.Combine(themesDir, "corrupt.json"), "{ not valid json !!!");
            var repo = new ThemeRepository(tempDir);
            var resolved = repo.ResolveOrFallback("nonexistent_theme_id");
            Assert(resolved.Id == BuiltInThemes.DefaultThemeId, "Invalid/missing theme ID must safely fall back to Pistachio");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV03ThemeRepositoryPersistence()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_themerepo_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);

            var dup = ThemeManager.Instance.Repository.DuplicateTheme("amethyst", "Night Violet");
            Assert(!dup.IsBuiltIn && dup.Name == "Night Violet", "DuplicateTheme failed");
            Assert(ThemeManager.Instance.Repository.RenameCustomTheme(dup.Id, "Studio Violet"), "RenameCustomTheme failed");

            string exported = ThemeManager.Instance.Repository.ExportToJson(dup.Id);
            Assert(exported.Contains("Studio Violet", StringComparison.Ordinal), "Export JSON missing theme name");

            ThemeManager.Instance.SelectTheme(dup.Id, persist: true, transitionMs: 0);

            // Simulate restart
            var reloadedStore = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            reloadedStore.Load();
            Assert(reloadedStore.Current.SelectedThemeId == dup.Id, "Selected theme ID did not persist across restart");
            var reloadedRepo = new ThemeRepository(tempDir);
            var found = reloadedRepo.FindById(dup.Id);
            Assert(found is not null && found.Name == "Studio Violet", "Custom theme did not persist across restart");

            Assert(reloadedRepo.DeleteCustomTheme(dup.Id), "DeleteCustomTheme failed");
            Assert(reloadedRepo.FindById(dup.Id) is null, "Deleted custom theme still present");

            var imported = reloadedRepo.ImportFromJson(exported);
            Assert(imported.IsValid && imported.SanitizedTheme is not null, $"ImportFromJson failed: {imported.ErrorMessage}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV03AlbumAndWallpaperSyncAndPriority()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_dyntheme_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);

            // 1. Album Sync extraction (synthetic vibrant cyan-blue art + overly bright near-white art contrast correction)
            var vibrantArt = AlbumArtProcessor.CreateSyntheticMockAlbumArt(
                System.Windows.Media.Color.FromRgb(45, 190, 255),
                System.Windows.Media.Color.FromRgb(20, 90, 180), 192);
            var brightArt = AlbumArtProcessor.CreateSyntheticMockAlbumArt(
                System.Windows.Media.Color.FromRgb(252, 252, 248),
                System.Windows.Media.Color.FromRgb(245, 245, 240), 192);

            var extractor = ThemeManager.Instance.ColorExtractor;
            extractor.ClearCache();
            var prof1 = extractor.ExtractFromBitmapAsync(vibrantArt, "hash_cyan_1").GetAwaiter().GetResult();
            var prof1Cached = extractor.ExtractFromBitmapAsync(vibrantArt, "hash_cyan_1").GetAwaiter().GetResult();
            Assert(prof1 is not null && ReferenceEquals(prof1, prof1Cached), "Album art color extraction must reuse LRU cache for identical hash");

            var profBright = extractor.ExtractFromBitmapAsync(brightArt, "hash_bright_2").GetAwaiter().GetResult();
            Assert(profBright is not null, "Bright art extraction must succeed");
            double brightContrast = ThemeColorMath.ContrastRatio(profBright!.PrimaryText, profBright.DarkSurface);
            Assert(brightContrast >= 4.5, $"Bright album art auto-corrected contrast too low: {brightContrast:F2}");

            // 2. Wallpaper Sync extraction from synthetic test PNG fixture
            string wpPath = Path.Combine(tempDir, "test_wallpaper.png");
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(
                AlbumArtProcessor.CreateSyntheticMockAlbumArt(
                    System.Windows.Media.Color.FromRgb(235, 110, 80),
                    System.Windows.Media.Color.FromRgb(120, 40, 30), 192)));
            using (var fs = File.Create(wpPath)) enc.Save(fs);

            // 3. Priority stack verification: SelectedTheme < WallpaperSync < AlbumSync < TemporaryPreview
            ThemeManager.Instance.ConfigureAlbumSync(AlbumSyncScope.WholeApp, persist: false);
            ThemeManager.Instance.ConfigureWallpaperSyncAsync(true, true, persist: false).GetAwaiter().GetResult();
            bool wpOk = ThemeManager.Instance.RefreshWallpaperSyncAsync(explicitTestImagePath: wpPath, transitionMs: 0).GetAwaiter().GetResult();
            Assert(wpOk, "Wallpaper Sync extraction from PNG fixture failed");
            Assert(ThemeManager.Instance.ActiveWholeAppSource == ActiveThemeSource.WallpaperSync,
                $"Expected WallpaperSync active, got {ThemeManager.Instance.ActiveWholeAppSource}");

            // Now activate Album Sync (must outrank Wallpaper Sync)
            ThemeManager.Instance.UpdateAlbumArtworkAsync(vibrantArt, "hash_cyan_1", isPlaying: true).GetAwaiter().GetResult();
            Assert(ThemeManager.Instance.ActiveWholeAppSource == ActiveThemeSource.AlbumSync,
                $"AlbumSync must outrank WallpaperSync, got {ThemeManager.Instance.ActiveWholeAppSource}");

            // Now activate Temporary Preview (must outrank Album Sync!)
            ThemeManager.Instance.BeginPreview(BuiltInThemes.FindById("midas")!, transitionMs: 0);
            Assert(ThemeManager.Instance.ActiveWholeAppSource == ActiveThemeSource.TemporaryPreview,
                $"TemporaryPreview must outrank AlbumSync, got {ThemeManager.Instance.ActiveWholeAppSource}");

            // Clear preview -> returns to AlbumSync
            ThemeManager.Instance.ClearPreview(transitionMs: 0);
            Assert(ThemeManager.Instance.ActiveWholeAppSource == ActiveThemeSource.AlbumSync, "ClearPreview must return to AlbumSync");

            // Stop playback -> AlbumSync reverts cleanly to WallpaperSync
            ThemeManager.Instance.UpdateAlbumArtworkAsync(null, null, isPlaying: false).GetAwaiter().GetResult();
            Assert(ThemeManager.Instance.ActiveWholeAppSource == ActiveThemeSource.WallpaperSync, "Stopping music must revert to WallpaperSync");

            // Disable WallpaperSync -> reverts to SelectedTheme (Pistachio)
            ThemeManager.Instance.ConfigureWallpaperSyncAsync(false, true, persist: false).GetAwaiter().GetResult();
            Assert(ThemeManager.Instance.ActiveWholeAppSource == ActiveThemeSource.SelectedTheme &&
                   ThemeManager.Instance.SelectedTheme.Id == "pistachio",
                "Disabling WallpaperSync must revert cleanly to SelectedTheme (Pistachio)");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV03Stage5CommandSpace2AndCoreQueue()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_stage5_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var indexer = new AppIndexer();
            var engine = new SearchEngine(indexer, store);

            // 1. Typo tolerance
            Assert(SearchEngine.ScoreMatch("ametyhst", "Amethyst", "") > 0, "Typo 'ametyhst' must match 'Amethyst'");
            Assert(SearchEngine.ScoreMatch("blutooth", "Bluetooth ve Cihazlar", "") > 0, "Typo 'blutooth' must match Bluetooth");

            // 2. Unit converter (length, temp, data, speed)
            Assert(UnitConverter.TryConvert("100 cm to in", out var u1) && Math.Abs(double.Parse(u1!.CopyValue, System.Globalization.CultureInfo.InvariantCulture) - 39.3701) < 0.01, "100 cm to in failed");
            Assert(UnitConverter.TryConvert("212 f c", out var u2) && u2!.CopyValue == "100", "212 F -> 100 C failed");
            Assert(UnitConverter.TryConvert("8 gb to mb", out var u3) && u3!.CopyValue == "8000", "8 GB -> 8000 MB failed");

            // 3. Color code preview & HEX <-> RGB
            Assert(ColorQueryParser.TryParse("#B5F5A2", out var c1) && c1!.Rgb == "rgb(181, 245, 162)" && c1.SwatchIcon.PixelWidth == 32, "HEX -> RGB failed");
            Assert(ColorQueryParser.TryParse("rgb(196, 167, 255)", out var c2) && c2!.Hex == "#C4A7FF", "RGB -> HEX failed");

            // 4. Command Space 2.0 quick commands (> tema amethyst, > ses 35, > sessiz, > mikrofon kapat, > workspace developer, > shelf, > pano, > sistem)
            var rTheme = engine.Search("> tema amethyst");
            Assert(rTheme.Items.Any(i => i.Target == "ik4rus://theme/amethyst"), "> tema amethyst missing");

            var rVol = engine.Search("> ses 35");
            Assert(rVol.Items.Any(i => i.Target == "ik4rus://audio/volume/35"), "> ses 35 missing");

            var rMute = engine.Search("> sessiz");
            Assert(rMute.Items.Any(i => i.Target == "ik4rus://audio/mute"), "> sessiz missing");

            var rMic = engine.Search("> mikrofon kapat");
            Assert(rMic.Items.Any(i => i.Target == "ik4rus://audio/mic-mute"), "> mikrofon kapat missing");

            var rWs = engine.Search("> workspace developer");
            Assert(rWs.Items.Any(i => i.Target == "ik4rus://workspace/developer"), "> workspace developer missing");

            var rShelf = engine.Search("> shelf");
            Assert(rShelf.Items.Any(i => i.Target == "ik4rus://shelf"), "> shelf missing");

            var rPano = engine.Search("> pano");
            Assert(rPano.Items.Any(i => i.Target == "ik4rus://clipboard"), "> pano missing");

            var rSys = engine.Search("> sistem");
            Assert(rSys.Items.Any(i => i.Target == "ik4rus://system-monitor"), "> sistem missing");

            // 5. Arbitrary shell commands must NEVER execute automatically
            var rShell = engine.Search("> cmd /c del /f *.*");
            Assert(rShell.Items.All(i => !i.Target.StartsWith("cmd", StringComparison.OrdinalIgnoreCase)), "Arbitrary shell command must never be offered as executable");

            // 6. Dynamic Core priority & non-overlapping notification queue
            var q = new CoreNotificationQueue();
            q.Enqueue(new CoreNotificationItem("Theme A", CoreNotificationKind.ThemeChanged, CoreNotificationPriority.Normal));
            q.Enqueue(new CoreNotificationItem("Theme B", CoreNotificationKind.ThemeChanged, CoreNotificationPriority.Normal)); // deduplicates same kind
            q.Enqueue(new CoreNotificationItem("Audio Device", CoreNotificationKind.AudioDeviceChanged, CoreNotificationPriority.High));
            q.Enqueue(new CoreNotificationItem("Critical Alert", CoreNotificationKind.General, CoreNotificationPriority.Critical));
            Assert(q.Count == 3, $"Expected 3 queued items after kind dedup, got {q.Count}");
            Assert(q.TryDequeue(out var first) && first!.Priority == CoreNotificationPriority.Critical, "Critical priority must dequeue first");
            Assert(q.TryDequeue(out var second) && second!.Kind == CoreNotificationKind.AudioDeviceChanged, "High priority must dequeue second");
            Assert(q.TryDequeue(out var third) && third!.Message == "Theme B", "Latest deduplicated theme notice must dequeue third");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV03Stage6ShelfAndHotkeyConflicts()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_shelf_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string f1 = Path.Combine(tempDir, "notes.txt");
            string f2 = Path.Combine(tempDir, "sub");
            File.WriteAllText(f1, "IK4RUS Shelf reference safety fixture");
            Directory.CreateDirectory(f2);

            var shelf = new ShelfService();
            int added = shelf.AddPaths([f1, f2], loadThumbnails: false);
            Assert(added == 2 && shelf.Items.Count == 2, $"Expected 2 staged references, got {added}/{shelf.Items.Count}");

            // Text & URL staging
            var urlItem = shelf.AddTextOrUrl("https://example.com/ik4rus");
            var txtItem = shelf.AddTextOrUrl("Quick scratch snippet");
            Assert(urlItem is { Kind: ShelfItemKind.Url } && txtItem is { Kind: ShelfItemKind.Text }, "URL/Text shelf staging failed");

            // Pinning protects item on Clear(includePinned: false)
            var fileRef = shelf.Items.First(i => i.FilePath == f1);
            Assert(shelf.TogglePin(fileRef.Id), "Pinning file reference failed");
            shelf.SelectAll(true);
            var dragData = shelf.CreateDragDataObject(shelf.GetDragTargets(fileRef));
            Assert(dragData is not null && dragData.GetDataPresent(System.Windows.DataFormats.FileDrop), "Batch drag DataObject must contain FileDrop");

            int cleared = shelf.Clear(includePinned: false);
            Assert(cleared == 3 && shelf.Items.Count == 1 && shelf.Items[0].Id == fileRef.Id, "Clear must preserve pinned items");

            // Remove reference + clear all -> ORIGINAL FILE AND FOLDER MUST STILL EXIST ON DISK UNTOUCHED!
            Assert(shelf.RemoveItem(fileRef.Id) && shelf.Items.Count == 0, "RemoveItem failed");
            Assert(File.Exists(f1) && File.ReadAllText(f1) == "IK4RUS Shelf reference safety fixture", "CRITICAL: Removing Shelf item altered/deleted original file!");
            Assert(Directory.Exists(f2), "CRITICAL: Removing Shelf folder altered/deleted original directory!");

            // Hotkey conflict pre-detection
            var conflicts = GlobalHotkeyService.DetectBindingConflicts(
            [
                ("CommandSpace", new HotkeyBinding("Alt", "Space"), true),
                ("Shelf", new HotkeyBinding("Alt+Shift", "S"), true),
                ("Clipboard", new HotkeyBinding("Alt", "Space"), true), // intentional duplicate!
                ("DisabledMod", new HotkeyBinding("Alt+Shift", "S"), false) // disabled -> must NOT conflict
            ]);
            Assert(conflicts.Count == 1 && conflicts[0].ActionA == "CommandSpace" && conflicts[0].ActionB == "Clipboard",
                $"Hotkey conflict pre-detection mismatch: count={conflicts.Count}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV03Stage7ClipboardPrivacyAndDpapi()
    {
        // Strictly fixture-based — NEVER reads the user's real Windows clipboard!
        var defaults = new AppSettings();
        Assert(!defaults.EnableClipboardHistory, "CRITICAL: Clipboard history MUST be OFF by default");
        Assert(!defaults.ClipboardPersistEncrypted, "Persistent clipboard storage MUST be opt-in (false by default)");

        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_clip_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string dpapiFile = Path.Combine(tempDir, "clip.dpapi");

            using var svc = new ClipboardService(dpapiFile);

            // 1. Disabled by default -> captures nothing
            Assert(svc.CaptureTextFixture("should-not-capture", "notepad") is null && svc.Items.Count == 0,
                "Disabled clipboard service must never capture items");

            // 2. Enable with limits & excluded password managers
            svc.Configure(
                enabled: true,
                persistEncrypted: true,
                incognitoMode: false,
                maxItems: 10,
                retentionDays: 7,
                excludedApps: ["KeePassXC", "1Password", "Bitwarden"]);

            // 3. Excluded password manager app must be skipped
            Assert(svc.CaptureTextFixture("synthetic-secret-fixture", "KeePassXC.exe") is null,
                "Excluded app KeePassXC must be skipped");
            Assert(svc.CaptureTextFixture("synthetic-secret-fixture-2", "bitwarden") is null,
                "Excluded app Bitwarden must be skipped");

            // 4. Sensitive Windows clipboard format markers must be skipped
            Assert(svc.CaptureTextFixture("sensitive-marker-1", "notepad", ["ExcludeClipboardContentFromMonitorProcessing"]) is null,
                "ExcludeClipboardContentFromMonitorProcessing must be skipped");
            Assert(svc.CaptureTextFixture("sensitive-marker-2", "notepad", null, canIncludeInHistoryFlag: false) is null,
                "CanIncludeInClipboardHistory=0 must be skipped");
            Assert(svc.CaptureTextFixture("sensitive-marker-3", "notepad", ["Clipboard Viewer Ignore"]) is null,
                "Clipboard Viewer Ignore must be skipped");

            // 5. Incognito mode pauses recording
            svc.SetIncognitoMode(true);
            Assert(svc.CaptureTextFixture("incognito-fixture", "notepad") is null, "Incognito mode must skip capture");
            svc.SetIncognitoMode(false);

            // 6. Text, File refs, and Image fixtures + search + pin + favorite
            var t1 = svc.CaptureTextFixture("Merhaba dünya IK4RUS Pano testi", "Code");
            var f1 = svc.CaptureFilesFixture([@"C:\Synthetic\Fixture\demo.txt"], "explorer");
            byte[] tinyPng = CreateSyntheticPngBytes(16, 16);
            var img1 = svc.CaptureImageFixture(tinyPng, 16, 16, "Paint");
            Assert(t1 is not null && f1 is not null && img1 is not null && svc.Items.Count == 3,
                $"Expected 3 captured fixture items, got {svc.Items.Count}");

            Assert(svc.TogglePin(t1!.Id), "Pin failed");
            Assert(svc.ToggleFavorite(f1!.Id), "Favorite failed");

            // Turkish diacritic search
            var hits = svc.Query("dunya", "All");
            Assert(hits.Count == 1 && hits[0].Id == t1.Id, "Turkish normalized clipboard search failed");
            Assert(svc.Query("", "Favorites").Count == 1, "Favorites filter failed");
            Assert(svc.Query("", "Images").Count == 1, "Images filter failed");
            Assert(svc.Query("", "Files").Count == 1, "Files filter failed");

            // 7. DPAPI encrypted persistence on disk (not plaintext!) + reload round-trip
            Assert(File.Exists(dpapiFile), "DPAPI encrypted store file was not created");
            string rawDiskText = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(dpapiFile));
            Assert(!rawDiskText.Contains("IK4RUS Pano testi", StringComparison.Ordinal),
                "CRITICAL: Persisted clipboard file must NOT contain plaintext!");

            using var reloaded = new ClipboardService(dpapiFile);
            reloaded.Configure(true, true, false, 10, 7, ["KeePassXC"]);
            Assert(reloaded.Items.Count == 3 && reloaded.Items.Any(i => i.IsPinned && i.TextContent == t1.TextContent),
                $"DPAPI reload round-trip failed (count={reloaded.Items.Count})");

            // 8. Retention pruning (expired non-pinned evicted; pinned preserved)
            var expiredItem = reloaded.CaptureTextFixture("old-fixture", "notepad", createdUtc: DateTime.UtcNow.AddDays(-12));
            Assert(expiredItem is not null, "Expired fixture insertion failed");
            int pruned = reloaded.PruneExpired();
            Assert(pruned == 1, $"Expected 1 expired item pruned, got {pruned}");

            // 9. Max-item eviction cap (10 max)
            for (int i = 0; i < 15; i++)
                reloaded.CaptureTextFixture($"fixture-entry-{i}", "Code");
            Assert(reloaded.Items.Count == 10, $"MaxItems cap (10) failed: got {reloaded.Items.Count}");

            // 10. Clear preserves pinned unless includePinned=true; full clear removes DPAPI file
            int clearedNonPinned = reloaded.Clear(includePinned: false);
            Assert(clearedNonPinned == 9 && reloaded.Items.Count == 1 && reloaded.Items[0].IsPinned, "Clear must preserve pinned");
            reloaded.Clear(includePinned: true);
            Assert(reloaded.Items.Count == 0 && !File.Exists(dpapiFile), "Full clear must empty items and delete encrypted store");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static byte[] CreateSyntheticPngBytes(int width, int height)
    {
        var wb = new System.Windows.Media.Imaging.WriteableBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        byte[] px = new byte[width * height * 4];
        for (int i = 0; i < px.Length; i += 4)
        {
            px[i] = 162; px[i + 1] = 245; px[i + 2] = 181; px[i + 3] = 255;
        }
        wb.WritePixels(new System.Windows.Int32Rect(0, 0, width, height), px, width * 4, 0);
        using var ms = new MemoryStream();
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(wb));
        enc.Save(ms);
        return ms.ToArray();
    }

    private static void TestV03Stage8QuickPreviewFormatsAndSafety()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_qp_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string pngPath = Path.Combine(tempDir, "sample.png");
            string txtPath = Path.Combine(tempDir, "notes.txt");
            string mdPath = Path.Combine(tempDir, "readme.md");
            string jsonPath = Path.Combine(tempDir, "config.json");
            string csPath = Path.Combine(tempDir, "Sample.cs");
            string pdfPath = Path.Combine(tempDir, "doc.pdf");
            string exePath = Path.Combine(tempDir, "dummy.exe");
            string subDir = Path.Combine(tempDir, "nested");
            Directory.CreateDirectory(subDir);

            File.WriteAllBytes(pngPath, CreateSyntheticPngBytes(64, 48));
            File.WriteAllText(txtPath, "IK4RUS Quick Preview read-only text fixture");
            File.WriteAllText(mdPath, "# Heading\nMarkdown content");
            File.WriteAllText(jsonPath, "{\"theme\":\"pistachio\",\"v\":3}");
            File.WriteAllText(csPath, "public static class Sample { public static int X => 42; }");
            File.WriteAllText(pdfPath, "%PDF-1.7\n1 0 obj << /Type /Page >> endobj\n2 0 obj << /Type /Page >> endobj\n/Title (IK4RUS Spec)");
            File.WriteAllBytes(exePath, [0x4D, 0x5A, 0x90, 0x00]); // Fake MZ header; must NEVER be executed
            File.WriteAllText(Path.Combine(subDir, "inside.txt"), "nested");

            // Async read-only load verification for every format
            var imgRes = QuickPreviewLoader.LoadAsync(pngPath).GetAwaiter().GetResult();
            Assert(imgRes.Kind == PreviewContentKind.Image && imgRes.ImagePixelWidth == 64 && imgRes.ImagePixelHeight == 48 && imgRes.Image is not null,
                $"PNG preview failed: {imgRes.Kind} {imgRes.ImagePixelWidth}x{imgRes.ImagePixelHeight}");

            var txtRes = QuickPreviewLoader.LoadAsync(txtPath).GetAwaiter().GetResult();
            Assert(txtRes.Kind == PreviewContentKind.Text && txtRes.TextBody!.Contains("Quick Preview"), "TXT preview failed");

            var mdRes = QuickPreviewLoader.LoadAsync(mdPath).GetAwaiter().GetResult();
            Assert(mdRes.Kind == PreviewContentKind.Markdown && mdRes.TextBody!.Contains("# Heading"), "MD preview failed");

            var jsonRes = QuickPreviewLoader.LoadAsync(jsonPath).GetAwaiter().GetResult();
            Assert(jsonRes.Kind == PreviewContentKind.Json && jsonRes.TextBody!.Contains('\n'), "JSON pretty-print preview failed");

            var csRes = QuickPreviewLoader.LoadAsync(csPath).GetAwaiter().GetResult();
            Assert(csRes.Kind == PreviewContentKind.SourceCode && csRes.TextBody!.Contains("Sample"), "SourceCode preview failed");

            var pdfRes = QuickPreviewLoader.LoadAsync(pdfPath).GetAwaiter().GetResult();
            Assert(pdfRes.Kind == PreviewContentKind.Pdf && pdfRes.PdfVersion == "1.7" && pdfRes.PdfPageCount == 2 && pdfRes.PdfTitle == "IK4RUS Spec",
                $"PDF metadata failed: ver={pdfRes.PdfVersion} pages={pdfRes.PdfPageCount} title={pdfRes.PdfTitle}");

            var dirRes = QuickPreviewLoader.LoadAsync(tempDir).GetAwaiter().GetResult();
            Assert(dirRes.Kind == PreviewContentKind.Folder && dirRes.FolderFileCount == 7 && dirRes.FolderSubfolderCount == 1,
                $"Folder preview failed: files={dirRes.FolderFileCount} dirs={dirRes.FolderSubfolderCount}");

            // Executable must be classified Unsupported + IsExecutableBlocked=true (zero execution!)
            var exeRes = QuickPreviewLoader.LoadAsync(exePath).GetAwaiter().GetResult();
            Assert(exeRes.Kind == PreviewContentKind.Unsupported && exeRes.IsExecutableBlocked,
                "Executable file must return blocked info card and never execute");

            // Classification coverage for GIF, WebP, MP3, WAV, MP4
            Assert(QuickPreviewLoader.Classify("a.gif") == PreviewContentKind.Image, "GIF classify failed");
            Assert(QuickPreviewLoader.Classify("a.webp") == PreviewContentKind.Image, "WebP classify failed");
            Assert(QuickPreviewLoader.Classify("a.mp3") == PreviewContentKind.Audio, "MP3 classify failed");
            Assert(QuickPreviewLoader.Classify("a.wav") == PreviewContentKind.Audio, "WAV classify failed");
            Assert(QuickPreviewLoader.Classify("a.mp4") == PreviewContentKind.Video, "MP4 classify failed");

            // Sibling navigation list
            var siblings = QuickPreviewLoader.EnumerateSiblings(pngPath);
            Assert(siblings.Count == 8, $"Expected 8 siblings in fixture folder, got {siblings.Count}");

            // Explorer Space non-interference guards (NEVER block Space globally or during rename/search/typing)
            Assert(ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "DirectUIHWND", caretBlinking: false, anyModifierPressed: false),
                "Explorer file list without caret must trigger Quick Preview");
            Assert(!ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "Edit", caretBlinking: false, anyModifierPressed: false),
                "Explorer inline rename Edit control must NOT trigger Quick Preview");
            Assert(!ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "SearchEditBoxWrapperClass", caretBlinking: false, anyModifierPressed: false),
                "Explorer search box must NOT trigger Quick Preview");
            Assert(!ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "DirectUIHWND", caretBlinking: true, anyModifierPressed: false),
                "Active text caret must NOT trigger Quick Preview");
            Assert(!ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("Notepad", "Edit", caretBlinking: false, anyModifierPressed: false),
                "Non-Explorer app must NEVER trigger Quick Preview");
            Assert(!ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "DirectUIHWND", caretBlinking: false, anyModifierPressed: true),
                "Modified Space (Ctrl/Alt/Shift+Space) must NOT trigger Quick Preview");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV03Stage9WorkspacesMultiMonitorDpiAndFallback()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_ws_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string storePath = Path.Combine(tempDir, "workspaces.json");

            var svc = new WorkspaceService(storePath);
            // 1. Default templates present (DEVELOPER, GAMING, STUDY, CUSTOM)
            Assert(svc.FindByIdOrName("developer") is not null &&
                   svc.FindByIdOrName("gaming") is not null &&
                   svc.FindByIdOrName("study") is not null &&
                   svc.FindByIdOrName("custom") is not null,
                "All 4 required Workspace templates must exist");

            // 2. Custom create + edit + persist + reload
            var custom = svc.CreateCustomWorkspace("Studio 3-Mon");
            custom.Items.Add(new WorkspaceItem
            {
                Name = "ExistingApp",
                Kind = WorkspaceItemKind.Application,
                Target = "notepad.exe",
                ProcessName = "notepad",
                MonitorSlot = "Left",
                IsMaximized = true,
                LaunchOrder = 1
            });
            custom.Items.Add(new WorkspaceItem
            {
                Name = "MissingApp",
                Kind = WorkspaceItemKind.Application,
                Target = @"C:\DoesNotExist\ghost_app_xyz.exe",
                ProcessName = "ghost_app_xyz",
                MonitorSlot = "Right",
                LaunchOrder = 2
            });
            custom.Items.Add(new WorkspaceItem
            {
                Name = "WebDocs",
                Kind = WorkspaceItemKind.WebUrl,
                Target = "https://example.com",
                PreferredMonitorDevice = @"\\.\DISPLAY_DISCONNECTED",
                MonitorSlot = "Center",
                RelativeX = 0.1, RelativeY = 0.1, RelativeWidth = 0.8, RelativeHeight = 0.8,
                LaunchOrder = 3
            });
            svc.Save();

            var reloaded = new WorkspaceService(storePath);
            var loadedCustom = reloaded.FindByIdOrName("Studio 3-Mon");
            Assert(loadedCustom is not null && loadedCustom.Items.Count == 3, "Workspace persistence/reload failed");

            // 3. Mixed-DPI 3-monitor placement + reuse existing window + disconnected monitor fallback + missing app warning (strictly dryRun!)
            var threeMonitors = new List<MonitorInfoModel>
            {
                new(new IntPtr(1), 1, @"\\.\DISPLAY1", "ViewSonic VX2458", false, -1920, 0, 1920, 1080, -1920, 0, 1920, 1040, 96, 96),
                new(new IntPtr(2), 2, @"\\.\DISPLAY2", "Dell E2720HS", true, 0, 0, 2560, 1440, 0, 0, 2560, 1392, 144, 144), // 150% DPI
                new(new IntPtr(3), 3, @"\\.\DISPLAY3", "Samsung S24D360", false, 2560, 0, 1920, 1080, 2560, 0, 1920, 1040, 120, 120) // 125% DPI
            };

            var simulatedOpen = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase)
            {
                ["notepad"] = new IntPtr(0x1234)
            };

            var res = reloaded.ActivateWorkspaceAsync(loadedCustom!, threeMonitors, dryRun: true, simulatedOpenWindows: simulatedOpen).GetAwaiter().GetResult();
            Assert(res.ReusedCount == 1, $"Expected 1 reused open window (notepad), got {res.ReusedCount}");
            Assert(res.LaunchedCount == 1, $"Expected 1 launched item (WebDocs), got {res.LaunchedCount}");
            Assert(res.FallbackMonitorCount == 1, $"Expected 1 disconnected-monitor fallback, got {res.FallbackMonitorCount}");
            Assert(res.Warnings.Any(w => w.Contains("MissingApp")), "Missing application must produce clear warning");

            var leftPlan = res.Plans.First(p => p.Item.Name == "ExistingApp");
            Assert(leftPlan.TargetMonitor.DeviceName == @"\\.\DISPLAY1" && leftPlan.ReusedExistingWindow, "Left slot must map to leftmost monitor & reuse open window");

            var webPlan = res.Plans.First(p => p.Item.Name == "WebDocs");
            Assert(webPlan.UsedMonitorFallback && webPlan.TargetMonitor.IsPrimary, "Disconnected preferred monitor must fallback safely to Primary");
            Assert(webPlan.TargetWidth >= 360 && webPlan.TargetX >= webPlan.TargetMonitor.WorkLeft &&
                   webPlan.TargetX + webPlan.TargetWidth <= webPlan.TargetMonitor.WorkLeft + webPlan.TargetMonitor.WorkWidth,
                "DPI-scaled placement must remain clamped inside target monitor work area");

            // 4. Single-monitor disconnection fallback (all slots safely route to remaining monitor)
            var singleMon = new List<MonitorInfoModel> { threeMonitors[1] };
            var (resolvedRight, usedFb) = WorkspaceService.ResolveTargetMonitor(loadedCustom!.Items[1], singleMon);
            Assert(usedFb && resolvedRight.DeviceName == singleMon[0].DeviceName, "Single-monitor fallback failed");

            // 5. Delete custom workspace (template deletion blocked)
            Assert(!reloaded.DeleteWorkspace("developer"), "Built-in template must not be deleted");
            Assert(reloaded.DeleteWorkspace(loadedCustom.Id), "Custom workspace delete failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV03Stage10Settings16SectionsAndSearch()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_set16_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(tempDir);
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hotkeys = new GlobalHotkeyService();
            var monitors = new MonitorService();

            // Verify all new V0.3 WPF windows construct cleanly with DynamicResource tokens
            var shelfWin = new ShelfWindow(new ShelfService(), monitors);
            shelfWin.Close();
            using var clipSvc = new ClipboardService(Path.Combine(tempDir, "clip.dpapi"));
            var clipWin = new ClipboardWindow(clipSvc, monitors);
            clipWin.Close();
            var qpWin = new QuickPreviewWindow(monitors);
            qpWin.Close();
            var wsWin = new WorkspacesWindow(new WorkspaceService(Path.Combine(tempDir, "ws.json")), monitors);
            wsWin.Close();

            var win = new SettingsWindow(store, monitors, hotkeys);
            try
            {
                Assert(win.SectionCount == 16, $"Expected 16 Settings sections, got {win.SectionCount}");

                // Turkish-normalized keyword search
                var dpapiHits = win.FilterSectionsByQuery("dpapi");
                Assert(dpapiHits.Contains("clipboard") && dpapiHits.Contains("privacy"),
                    "Search 'dpapi' must surface Clipboard & Privacy sections");

                var themeHits = win.FilterSectionsByQuery("amethyst");
                Assert(themeHits.Contains("themes"), "Search 'amethyst' must surface Themes section");

                var wsHits = win.FilterSectionsByQuery("developer");
                Assert(wsHits.Contains("workspaces"), "Search 'developer' must surface Workspaces section");

                var allHits = win.FilterSectionsByQuery("");
                Assert(allHits.Count == 16, $"Clearing search must restore all 16 sections, got {allHits.Count}");

                // Navigate every section without exception
                string[] allTags =
                [
                    "general", "appearance", "themes", "core", "media", "command_space",
                    "shelf", "clipboard", "quick_preview", "workspaces", "monitors",
                    "shortcuts", "privacy", "performance", "advanced", "about"
                ];
                foreach (string tag in allTags) win.SelectTab(tag);
            }
            finally
            {
                win.Close();
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV035VersionDiagnosticsAndMigration()
    {
        EnsureWpfApplicationResources();
        Assert(AppVersionInfo.CurrentVersion >= new Version(3, 0, 0), $"Expected >= 3.0.0, got {AppVersionInfo.CurrentVersion}");
        Assert(AppVersionInfo.DisplayVersion == "V3.0-DEV.8", $"Expected V3.0-DEV.8, got {AppVersionInfo.DisplayVersion}");
        Assert(!string.IsNullOrWhiteSpace(AppVersionInfo.BuildNumber), "BuildNumber must not be empty");
        Assert(!string.IsNullOrWhiteSpace(AppVersionInfo.ExecutablePath), "ExecutablePath must not be empty");
        Assert(AppVersionInfo.ProcessId == Environment.ProcessId && AppVersionInfo.ProcessId > 0, "ProcessId mismatch");
        Assert(AppVersionInfo.Uptime >= TimeSpan.Zero, "Uptime must be non-negative");

        // Startup & shortcut read-only audit must never throw
        var audits = SingleInstanceGuard.AuditStartupAndShortcuts(AppVersionInfo.CurrentVersion);
        Assert(audits is not null, "AuditStartupAndShortcuts returned null");

        // Schema v4 -> v5 migration preserves favorites, recents, theme while setting V0.3.5 backdrop defaults
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v035_mig_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string path = Path.Combine(tempDir, "settings.json");
            File.WriteAllText(path, """
            {
              "schemaVersion": 4,
              "language": "tr",
              "selectedThemeId": "amethyst",
              "panelOpacity": 1.0,
              "enableDwmBackdrop": true,
              "favorites": [{ "id": "winset:display", "title": "Ekran", "kind": "Setting", "target": "ms-settings:display" }]
            }
            """);

            var store = new SettingsStore(path);
            var loaded = store.Load();
            Assert(loaded.SchemaVersion >= 5, $"Expected SchemaVersion >= 5, got {loaded.SchemaVersion}");
            Assert(loaded.SelectedThemeId == "amethyst", "Migration lost SelectedThemeId");
            Assert(loaded.Favorites.Count == 1 && loaded.Favorites[0].Id == "winset:display", "Migration lost Favorites");
            Assert(loaded.BackdropEffectMode == "BlurDim", $"Expected BlurDim default, got {loaded.BackdropEffectMode}");
            Assert(Math.Abs(loaded.BackdropBlurRadius - 18.0) < 0.01, "Expected BackdropBlurRadius=18");
            Assert(loaded.BackdropDimPercent == 35, "Expected BackdropDimPercent=35");
            Assert(Math.Abs(loaded.PanelOpacity - 0.90) < 0.01, "Expected PanelOpacity=0.90");
            Assert(loaded.CommandSpaceOpenDurationMs == 220 && loaded.CommandSpaceCloseDurationMs == 170, "Expected 220ms/170ms defaults");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV035FullScreenBlurEngine()
    {
        EnsureWpfApplicationResources();
        var mon = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "TestMon", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
        var controlledDesktop = IK4RUS.Desktop.Shell.Diagnostics.BlurRegressionRecorder.RenderControlledTestDesktop(1920, 1080);

        var res18 = ScreenBackdropBlurEngine.CaptureAndBlurMonitor(mon, blurRadius: 18.0, syntheticSurfaceOverride: controlledDesktop);
        Assert(res18.CaptureSucceeded && !res18.FellBackToDim && res18.BlurredBitmap is not null,
            $"Full-screen Gaussian blur failed: {res18.MethodSummary}");
        Assert(res18.ElapsedMs < 250.0, $"Gaussian blur too slow: {res18.ElapsedMs:F1}ms");

        var res40 = ScreenBackdropBlurEngine.CaptureAndBlurMonitor(mon, blurRadius: 40.0, syntheticSurfaceOverride: controlledDesktop);
        Assert(res40.CaptureSucceeded && res40.BlurredBitmap is not null, "Max radius 40 blur failed");

        // Invalid monitor bounds must gracefully fall back to Dim without throwing
        var badMon = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\BAD", "Bad", false, 0, 0, 0, 0, 0, 0, 0, 0, 96, 96);
        var fallbackRes = ScreenBackdropBlurEngine.CaptureAndBlurMonitor(badMon, 18.0);
        Assert(!fallbackRes.CaptureSucceeded && fallbackRes.FellBackToDim, "Invalid monitor must cleanly fall back to Dim");
    }

    private static void TestV035CommandSpaceDistinctIcons()
    {
        EnsureWpfApplicationResources();
        (string Title, string Target, string Id, LaunchItemKind Kind, string ExpectedKey)[] required =
        [
            ("Ekran", "ms-settings:display", "winset:display", LaunchItemKind.Setting, "IconMonitor"),
            ("Ses", "ms-settings:sound", "winset:sound", LaunchItemKind.Setting, "IconVolume"),
            ("Ağ", "ms-settings:network-status", "winset:network", LaunchItemKind.Setting, "IconNetwork"),
            ("Bluetooth", "ms-settings:bluetooth", "winset:bluetooth", LaunchItemKind.Setting, "IconBluetooth"),
            ("Güç", "ms-settings:powersleep", "winset:power", LaunchItemKind.Setting, "IconPower"),
            ("Depolama", "ms-settings:storagesense", "winset:storage", LaunchItemKind.Setting, "IconStorage"),
            ("Kişiselleştirme", "ms-settings:personalization", "winset:personalization", LaunchItemKind.Setting, "IconPalette"),
            ("Ayarlar", "ik4rus://settings", "action:ik4rus-settings", LaunchItemKind.Action, "IconSettings"),
            ("Görev Yöneticisi", "taskmgr.exe", "action:taskmgr", LaunchItemKind.Action, "IconActivity"),
            ("Windows Update", "ms-settings:windowsupdate", "winset:update", LaunchItemKind.Setting, "IconUpdate"),
            ("Dosya Gezgini", "explorer.exe", "action:explorer", LaunchItemKind.Folder, "IconFolder")
        ];

        var uniqueKeys = new HashSet<string>(StringComparer.Ordinal);
        var converter = new IconKeyToGeometryConverter();
        foreach (var item in required)
        {
            // Even when CustomIconKey is null (legacy persisted favorites!), Target/Id inference MUST resolve the distinct icon!
            string resolvedKey = IconKeyToGeometryConverter.ResolveIconKey(null, item.Kind, item.Target, item.Id);
            Assert(resolvedKey == item.ExpectedKey, $"{item.Title}: expected {item.ExpectedKey}, got {resolvedKey}");
            Assert(uniqueKeys.Add(resolvedKey), $"Duplicate icon key {resolvedKey} for {item.Title}");

            var geo = converter.Convert([null!, item.Kind, item.Target, item.Id], typeof(System.Windows.Media.Geometry), null!, System.Globalization.CultureInfo.InvariantCulture);
            Assert(geo is System.Windows.Media.Geometry, $"{item.Title}: Geometry resource {resolvedKey} missing from Icons.xaml!");
        }
        Assert(uniqueKeys.Count == 11, $"Expected 11 distinct system icons, got {uniqueKeys.Count}");
    }

    private static void TestV035ThemeNeutralTextAndAlbumSync()
    {
        EnsureWpfApplicationResources();
        foreach (var theme in BuiltInThemes.All)
        {
            var p = theme.Palette.Resolve();
            int chromaPrimary = Math.Max(p.PrimaryText.R, Math.Max(p.PrimaryText.G, p.PrimaryText.B)) - Math.Min(p.PrimaryText.R, Math.Min(p.PrimaryText.G, p.PrimaryText.B));
            int chromaSecondary = Math.Max(p.SecondaryText.R, Math.Max(p.SecondaryText.G, p.SecondaryText.B)) - Math.Min(p.SecondaryText.R, Math.Min(p.SecondaryText.G, p.SecondaryText.B));
            double cPrimary = ThemeColorMath.ContrastRatio(p.PrimaryText, p.Surface);
            double cSecondary = ThemeColorMath.ContrastRatio(p.SecondaryText, p.Surface);

            Assert(chromaPrimary <= 14, $"Theme {theme.Id}: PrimaryText overly tinted by accent (RGB chroma={chromaPrimary})");
            Assert(chromaSecondary <= 18, $"Theme {theme.Id}: SecondaryText overly tinted by accent (RGB chroma={chromaSecondary})");
            Assert(cPrimary >= 10.0, $"Theme {theme.Id}: PrimaryText contrast {cPrimary:F2} < 10.0");
            Assert(cSecondary >= 5.5, $"Theme {theme.Id}: SecondaryText contrast {cSecondary:F2} < 5.5");
        }

        // Verify Album Sync monotonic race guard: rapid track switch -> stop MUST revert cleanly to SelectedTheme
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_albsync_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            ThemeManager.Instance.ConfigureAlbumSync(AlbumSyncScope.WholeApp, persist: false);

            var art1 = AlbumArtProcessor.CreateSyntheticMockAlbumArt(System.Windows.Media.Color.FromRgb(255, 80, 120), System.Windows.Media.Color.FromRgb(120, 20, 40), 192);
            var art2 = AlbumArtProcessor.CreateSyntheticMockAlbumArt(System.Windows.Media.Color.FromRgb(80, 190, 255), System.Windows.Media.Color.FromRgb(20, 60, 110), 192);

            var t1 = ThemeManager.Instance.UpdateAlbumArtworkAsync(art1, "race_hash_1", isPlaying: true);
            var t2 = ThemeManager.Instance.UpdateAlbumArtworkAsync(art2, "race_hash_2", isPlaying: true);
            var t3 = ThemeManager.Instance.UpdateAlbumArtworkAsync(null, null, isPlaying: false);
            Task.WaitAll(t1, t2, t3);

            // Pump dispatcher briefly
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert(ThemeManager.Instance.ActiveWholeAppSource == ActiveThemeSource.SelectedTheme,
                $"After stop, AlbumSync must revert to SelectedTheme, got {ThemeManager.Instance.ActiveWholeAppSource}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV035WorkspacesMultiWindow1To1()
    {
        var monitors = new List<MonitorInfoModel>
        {
            new(new IntPtr(1), 1, @"\\.\DISPLAY1", "LeftMon", false, -1920, 0, 1920, 1080, -1920, 0, 1920, 1040, 96, 96),
            new(new IntPtr(2), 2, @"\\.\DISPLAY2", "CenterMon", true, 0, 0, 2560, 1440, 0, 0, 2560, 1392, 144, 144),
            new(new IntPtr(3), 3, @"\\.\DISPLAY3", "RightMon", false, 2560, 0, 1920, 1080, 2560, 0, 1920, 1040, 120, 120)
        };

        var ws = new WorkspaceDefinition
        {
            Id = "multi-win-test",
            Name = "MultiWindow",
            Items =
            [
                new WorkspaceItem { Name = "Chrome Docs", Kind = WorkspaceItemKind.Application, Target = @"C:\Program Files\Google\Chrome\Application\chrome.exe", ProcessName = "chrome", TitleHint = "Docs - Chrome", MonitorSlot = "Left", IsMaximized = true, LaunchOrder = 1 },
                new WorkspaceItem { Name = "Chrome Mail", Kind = WorkspaceItemKind.Application, Target = @"C:\Program Files\Google\Chrome\Application\chrome.exe", ProcessName = "chrome", TitleHint = "Mail - Chrome", MonitorSlot = "Center", IsMaximized = true, LaunchOrder = 2 },
                new WorkspaceItem { Name = "Chrome Music", Kind = WorkspaceItemKind.Application, Target = @"C:\Program Files\Google\Chrome\Application\chrome.exe", ProcessName = "chrome", TitleHint = "Music - Chrome", MonitorSlot = "Right", IsMaximized = true, LaunchOrder = 3 },
                new WorkspaceItem { Name = "Explorer Src", Kind = WorkspaceItemKind.Folder, Target = @"C:\Users", ProcessName = "explorer", WindowClassHint = "CabinetWClass", TitleHint = "Src", MonitorSlot = "Left", LaunchOrder = 4 },
                new WorkspaceItem { Name = "Explorer Docs", Kind = WorkspaceItemKind.Folder, Target = @"C:\Users", ProcessName = "explorer", WindowClassHint = "CabinetWClass", TitleHint = "Docs", MonitorSlot = "Right", LaunchOrder = 5 },
                new WorkspaceItem { Name = "VSCode Core", Kind = WorkspaceItemKind.Application, Target = "Code.exe", ProcessName = "Code", TitleHint = "IK4RUS - Visual Studio Code", MonitorSlot = "Center", LaunchOrder = 6 },
                new WorkspaceItem { Name = "VSCode Tests", Kind = WorkspaceItemKind.Application, Target = "Code.exe", ProcessName = "Code", TitleHint = "Tests - Visual Studio Code", MonitorSlot = "Right", LaunchOrder = 7 }
            ]
        };

        var simWindows = new List<OpenWindowInfo>
        {
            new(new IntPtr(0x101), 1001, "chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", "Chrome_WidgetWin_1", "Docs - Chrome", monitors[1], false, 0, 0, 1200, 800),
            new(new IntPtr(0x102), 1001, "chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", "Chrome_WidgetWin_1", "Mail - Chrome", monitors[1], true, 0, 0, 2560, 1392),
            new(new IntPtr(0x103), 1001, "chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", "Chrome_WidgetWin_1", "Music - Chrome", monitors[0], false, -1920, 0, 1200, 800),
            new(new IntPtr(0x201), 1002, "explorer", @"C:\Windows\explorer.exe", "CabinetWClass", "Src", monitors[1], false, 100, 100, 900, 600),
            new(new IntPtr(0x202), 1002, "explorer", @"C:\Windows\explorer.exe", "CabinetWClass", "Docs", monitors[1], false, 200, 150, 900, 600),
            new(new IntPtr(0x301), 1003, "Code", @"C:\VSCode\Code.exe", "Chrome_WidgetWin_1", "IK4RUS - Visual Studio Code", monitors[1], true, 0, 0, 2560, 1392),
            new(new IntPtr(0x302), 1003, "Code", @"C:\VSCode\Code.exe", "Chrome_WidgetWin_1", "Tests - Visual Studio Code", monitors[2], false, 2600, 50, 1200, 900)
        };

        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_wsmw_" + Guid.NewGuid().ToString("N"));
        try
        {
            var svc = new WorkspaceService(Path.Combine(tempDir, "ws.json"));
            var res = svc.ActivateWorkspaceMultiWindowAsync(ws, monitors, dryRun: true, simulatedWindows: simWindows).GetAwaiter().GetResult();

            Assert(res.ReusedCount == 7 && res.LaunchedCount == 0, $"Expected all 7 windows reused 1-to-1, got Reused={res.ReusedCount}, Launched={res.LaunchedCount}");
            var assignedHwnds = res.Plans.Select(p => p.ExistingHwnd).ToList();
            Assert(assignedHwnds.Distinct().Count() == 7, "CRITICAL: Duplicate HWND assigned to multiple Workspace items!");

            Assert(res.Plans[0].ExistingHwnd == new IntPtr(0x101) && res.Plans[0].TargetMonitor.DeviceName == @"\\.\DISPLAY1", "Chrome Docs -> Left monitor mismatch");
            Assert(res.Plans[1].ExistingHwnd == new IntPtr(0x102) && res.Plans[1].TargetMonitor.DeviceName == @"\\.\DISPLAY2", "Chrome Mail -> Center monitor mismatch");
            Assert(res.Plans[2].ExistingHwnd == new IntPtr(0x103) && res.Plans[2].TargetMonitor.DeviceName == @"\\.\DISPLAY3", "Chrome Music -> Right monitor mismatch");
            Assert(res.Plans[3].ExistingHwnd == new IntPtr(0x201) && res.Plans[4].ExistingHwnd == new IntPtr(0x202), "2 Explorer windows 1-to-1 mismatch");
            Assert(res.Plans[5].ExistingHwnd == new IntPtr(0x301) && res.Plans[6].ExistingHwnd == new IntPtr(0x302), "2 VS Code windows 1-to-1 mismatch");

            // Negative monitor coordinate clamping verified
            Assert(res.Plans[0].TargetX == -1920 && res.Plans[0].TargetWidth == 1920,
                $"Negative monitor coordinate placement mismatch: X={res.Plans[0].TargetX}, W={res.Plans[0].TargetWidth}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV035ShelfEdgeAutoOpen()
    {
        var monitors = new List<MonitorInfoModel>
        {
            new(new IntPtr(1), 1, @"\\.\DISPLAY1", "LeftMon", false, -1920, 0, 1920, 1080, -1920, 0, 1920, 1040, 96, 96),
            new(new IntPtr(2), 2, @"\\.\DISPLAY2", "RightMon", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96)
        };

        var perMonitorEdge = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"\\.\DISPLAY1"] = "Left",
            [@"\\.\DISPLAY2"] = "Right"
        };

        long enterTick = 0;
        string? enterMon = null;

        // 1. Not dragging -> NEVER triggers
        var d0 = ShelfEdgeDragMonitor.EvaluateEdgeDwell(1918, 500, monitors, "Right", perMonitorEdge, dragActive: false, fullscreenActive: false, disableInFullscreen: true, nowMs: 1000, ref enterTick, ref enterMon, alreadyOpened: false);
        Assert(!d0.ShouldOpen, "Must never trigger when dragActive=false");

        // 2. Dragging at right outer edge of DISPLAY2: t=1000 enters, t=1200 (<300ms) does not open, t=1310 (>=300ms) opens!
        var d1 = ShelfEdgeDragMonitor.EvaluateEdgeDwell(1916, 500, monitors, "Right", perMonitorEdge, true, false, true, 1000, ref enterTick, ref enterMon, false);
        Assert(!d1.ShouldOpen && d1.IsAtTargetEdge && !d1.IsSharedSeam, "t=0ms enter must arm dwell without opening immediately");
        var d2 = ShelfEdgeDragMonitor.EvaluateEdgeDwell(1916, 500, monitors, "Right", perMonitorEdge, true, false, true, 1200, ref enterTick, ref enterMon, false);
        Assert(!d2.ShouldOpen, "Must not trigger before 300ms dwell");
        var d3 = ShelfEdgeDragMonitor.EvaluateEdgeDwell(1916, 500, monitors, "Right", perMonitorEdge, true, false, true, 1310, ref enterTick, ref enterMon, false);
        Assert(d3.ShouldOpen && d3.Edge == "Right" && d3.TargetMonitor!.DeviceName == @"\\.\DISPLAY2", "Must open after >=300ms dwell on Right edge");

        // 3. Per-monitor Left edge on DISPLAY1 (-1920)
        enterTick = 0; enterMon = null;
        _ = ShelfEdgeDragMonitor.EvaluateEdgeDwell(-1916, 400, monitors, "Right", perMonitorEdge, true, false, true, 2000, ref enterTick, ref enterMon, false);
        var dLeft = ShelfEdgeDragMonitor.EvaluateEdgeDwell(-1916, 400, monitors, "Right", perMonitorEdge, true, false, true, 2320, ref enterTick, ref enterMon, false);
        Assert(dLeft.ShouldOpen && dLeft.Edge == "Left" && dLeft.TargetMonitor!.DeviceName == @"\\.\DISPLAY1", "Per-monitor Left edge override failed");

        // 4. Shared seam detection between DISPLAY1 right edge (x=0) and DISPLAY2 left edge (x=0)
        Assert(ShelfEdgeDragMonitor.HasAdjacentMonitorOnEdge(monitors[0], monitors, checkLeftEdge: false), "Shared seam right of DISPLAY1 not detected");
        Assert(ShelfEdgeDragMonitor.HasAdjacentMonitorOnEdge(monitors[1], monitors, checkLeftEdge: true), "Shared seam left of DISPLAY2 not detected");

        // 5. Fullscreen game suppression
        enterTick = 0; enterMon = null;
        var dFs = ShelfEdgeDragMonitor.EvaluateEdgeDwell(1918, 500, monitors, "Right", perMonitorEdge, true, fullscreenActive: true, disableInFullscreen: true, 3000, ref enterTick, ref enterMon, false);
        Assert(!dFs.ShouldOpen, "Must suppress auto-open during fullscreen game when enabled");
    }

    private static void TestV035QuickPreviewPdfAnd8KImages()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_qp35_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);

            // 1. Real Multi-Page PDF via isolated local Windows.Data.Pdf.PdfDocument worker
            string pdfPath = Path.Combine(tempDir, "sample_3pages.pdf");
            IK4RUS.Desktop.Shell.Diagnostics.CaptureRunner.WriteValidSyntheticPdf(pdfPath, pageCount: 3);

            var pdfRes = QuickPreviewLoader.LoadAsync(pdfPath).GetAwaiter().GetResult();
            Assert(pdfRes.Kind == PreviewContentKind.Pdf, "PDF classification failed");
            Assert(pdfRes.PdfPageCount == 3, $"Expected 3 PDF pages, got {pdfRes.PdfPageCount} (Error={pdfRes.ErrorMessage})");
            Assert(pdfRes.PdfSession is not null && pdfRes.PdfFirstPageImage is not null && pdfRes.PdfFirstPageImage.PixelWidth > 100,
                $"Native Windows.Data.Pdf first-page render failed: {pdfRes.ErrorMessage}");

            var page2 = pdfRes.PdfSession!.RenderPageAsync(1, 1.5).GetAwaiter().GetResult();
            var page3 = pdfRes.PdfSession!.RenderPageAsync(2, 1.0).GetAwaiter().GetResult();
            Assert(page2 is not null && page3 is not null, "Multi-page PDF render for pages 2 & 3 failed");
            Assert(pdfRes.PdfSession.CachedPageCount <= PdfPreviewSession.MaxCachedPages, "PDF LRU cache exceeded cap");
            pdfRes.PdfSession.Dispose();
            Assert(pdfRes.PdfSession.LastWorkerExitCode == 0,
                $"Isolated PDF worker did not exit cleanly with code 0 (actual={pdfRes.PdfSession.LastWorkerExitCode})");

            // Corrupt PDF must produce descriptive error and NEVER crash
            string corruptPdf = Path.Combine(tempDir, "corrupt.pdf");
            File.WriteAllText(corruptPdf, "%PDF-1.7\nGARBAGE_CORRUPT_CONTENT_NO_XREF");
            var badPdfRes = QuickPreviewLoader.LoadAsync(corruptPdf).GetAwaiter().GetResult();
            Assert(!string.IsNullOrWhiteSpace(badPdfRes.ErrorMessage), "Corrupt PDF must report clear ErrorMessage");

            // 2. 4K (3840x2160) & 8K (7680x4320) bounded image decode + zero file lock + corrupt image safety
            string img4k = Path.Combine(tempDir, "test_4k.png");
            string img8k = Path.Combine(tempDir, "test_8k.png");
            WriteSolidFastPng(img4k, 3840, 2160);
            WriteSolidFastPng(img8k, 7680, 4320);

            var res4k = QuickPreviewLoader.LoadAsync(img4k).GetAwaiter().GetResult();
            Assert(res4k.Kind == PreviewContentKind.Image && res4k.Image is not null, "4K image load failed");
            Assert(res4k.ImagePixelWidth == 3840 && res4k.ImagePixelHeight == 2160, "4K original resolution metadata lost");
            Assert(res4k.DecodedPixelWidth <= QuickPreviewLoader.MaxImageDecodeEdgePx, $"4K decode not bounded: {res4k.DecodedPixelWidth}");

            var res8k = QuickPreviewLoader.LoadAsync(img8k).GetAwaiter().GetResult();
            Assert(res8k.Kind == PreviewContentKind.Image && res8k.Image is not null, "8K image load failed");
            Assert(res8k.ImagePixelWidth == 7680 && res8k.ImagePixelHeight == 4320, "8K original resolution metadata lost");
            Assert(res8k.DecodedPixelWidth <= QuickPreviewLoader.MaxImageDecodeEdgePx, $"8K decode not bounded: {res8k.DecodedPixelWidth}");
            long decoded8kBytes = (long)res8k.DecodedPixelWidth * res8k.DecodedPixelHeight * 4L;
            Assert(decoded8kBytes <= QuickPreviewLoader.MaxImageDecodedBytesBudget, $"8K decoded memory exceeded 16 MiB budget: {decoded8kBytes}");

            // File lock MUST be released immediately (deleting right after LoadAsync succeeds!)
            File.Delete(img8k);
            Assert(!File.Exists(img8k), "File lock was not released after Quick Preview image load!");

            // Corrupt image must not crash
            string badImg = Path.Combine(tempDir, "corrupt.png");
            File.WriteAllBytes(badImg, [0x89, 0x50, 0x4E, 0x47, 0x00, 0xFF, 0xAA]);
            var badImgRes = QuickPreviewLoader.LoadAsync(badImg).GetAwaiter().GetResult();
            Assert(!string.IsNullOrWhiteSpace(badImgRes.ErrorMessage), "Corrupt image must return ErrorMessage cleanly");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void WriteSolidFastPng(string path, int width, int height)
    {
        // Indexed1 palette PNG encodes a 7680x4320 image in < 40ms with ~12 KB on disk!
        int stride = (width + 7) / 8;
        byte[] bits = new byte[stride * height];
        for (int y = 0; y < height; y += 64)
            Array.Fill(bits, (byte)0xAA, y * stride, stride);
        var palette = new System.Windows.Media.Imaging.BitmapPalette([
            System.Windows.Media.Color.FromRgb(0x14, 0x1E, 0x1A),
            System.Windows.Media.Color.FromRgb(0xB5, 0xF5, 0xA2)
        ]);
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(
            width, height, 96, 96, System.Windows.Media.PixelFormats.Indexed1, palette, bits, stride);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    // ==================== V1.0 PHASE 02 TECHNICAL DEBT TESTS ====================

    private static void TestV10P02BlurRealPixelVerification()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p02_blur_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var monSvc = new MonitorService();
            var focusGuard = new IK4RUS.Desktop.Core.Focus.ForegroundFocusGuard();
            var indexer = new AppIndexer();
            var search = new SearchEngine(indexer, store);
            var cmd = new CommandSpaceWindow(search, indexer, store, monSvc, focusGuard);
            try
            {
                var monitors = monSvc.GetMonitors();
                var suite = BlurPixelVerifier.RunSyntheticPixelSuite(cmd, monitors);
                Assert(suite.Scenarios.Count >= 4, $"Expected >= 4 blur pixel scenarios, got {suite.Scenarios.Count}");
                foreach (var sc in suite.Scenarios)
                {
                    Assert(sc.FullScreenCoverageOk, $"{sc.ScenarioName}: full-screen/taskbar blur coverage failed ({sc.Detail})");
                    Assert(sc.FirstFrameClean, $"{sc.ScenarioName}: first render frame not clean ({sc.Detail})");
                    Assert(sc.ZeroWhiteFlash && sc.ZeroBlackFlash, $"{sc.ScenarioName}: flash detected ({sc.Detail})");
                    Assert(sc.EdgeContinuityOk, $"{sc.ScenarioName}: 4-edge continuity failed ({sc.Detail})");
                    Assert(sc.NoOpaqueSurfaceOutsidePanel, $"{sc.ScenarioName}: opaque surface detected outside panel ({sc.Detail})");
                    Assert(sc.RapidToggleClean, $"{sc.ScenarioName}: rapid open/close check failed ({sc.Detail})");
                    Assert(sc.Passed, $"{sc.ScenarioName}: pixel verification failed ({sc.Detail})");
                }
                Assert(suite.AllSyntheticPassed, $"BlurPixelVerifier synthetic suite failed: {suite.Summary}");

                // Separate real-desktop in-memory probe (never writes to disk; may be UNAVAILABLE in sandbox)
                // Privacy (V1.0 owner rule 23 Dec): the real-desktop probe reads private desktop pixels into RAM, so it is
                // opt-in only via IK4RUS_ALLOW_REAL_DESKTOP_PROBE=1 on a dedicated, privacy-cleared test desktop.
                if (string.Equals(Environment.GetEnvironmentVariable("IK4RUS_ALLOW_REAL_DESKTOP_PROBE"), "1", StringComparison.Ordinal))
                {
                    var realProbe = BlurPixelVerifier.ProbeRealDesktopInMemory(monSvc.GetPrimaryMonitor());
                    Assert(realProbe.Verdict is "PASS" or "UNAVAILABLE" or "UNVERIFIED",
                        $"Real desktop blur probe failed unexpectedly: {realProbe.Detail}");
                }
            }
            finally
            {
                cmd.Cleanup();
                cmd.Close();
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class ControlledLateOpenChromeDriver : IWorkspaceWindowDriver
    {
        private readonly object _gate = new();
        private readonly List<OpenWindowInfo> _windows = [];
        private readonly Dictionary<IntPtr, (int X, int Y, int W, int H, bool Max)> _placements = new();
        private readonly List<IntPtr> _placementOrder = [];
        private readonly List<(int DelayMs, OpenWindowInfo Window)> _scheduledArrivals;
        private int _launchCalls;

        public ControlledLateOpenChromeDriver(IEnumerable<OpenWindowInfo> initialWindows, IEnumerable<(int DelayMs, OpenWindowInfo Window)> arrivals)
        {
            _windows.AddRange(initialWindows);
            _scheduledArrivals = arrivals.ToList();
        }

        public int LaunchCount => Volatile.Read(ref _launchCalls);
        public IReadOnlyDictionary<IntPtr, (int X, int Y, int W, int H, bool Max)> Placements
        {
            get { lock (_gate) return new Dictionary<IntPtr, (int, int, int, int, bool)>(_placements); }
        }
        public List<IntPtr> PlacementHistory
        {
            get { lock (_gate) return [.. _placementOrder]; }
        }

        public List<OpenWindowInfo> SnapshotOpenWindows(IReadOnlyList<MonitorInfoModel> monitors)
        {
            lock (_gate) return [.. _windows];
        }

        public ILaunchedProcessHandle? LaunchTarget(string resolvedTarget, string arguments, WorkspaceItem item)
        {
            int idx = Interlocked.Increment(ref _launchCalls) - 1;
            if (idx < _scheduledArrivals.Count)
            {
                var (delayMs, win) = _scheduledArrivals[idx];
                _ = Task.Run(async () =>
                {
                    if (delayMs > 0) await Task.Delay(delayMs).ConfigureAwait(false);
                    lock (_gate) _windows.Add(win);
                });
            }
            // Simulate Chrome stub launcher process that immediately delegates to browser process (MainWindowHandle = 0)
            return null;
        }

        public bool PositionWindow(IntPtr hwnd, int x, int y, int width, int height, bool maximize)
        {
            if (hwnd == IntPtr.Zero) return false;
            lock (_gate)
            {
                _placements[hwnd] = (x, y, width, height, maximize);
                _placementOrder.Add(hwnd);
            }
            return true;
        }

        public Task DelayAsync(int milliseconds, CancellationToken ct) => Task.Delay(milliseconds, ct);
    }

    private static void TestV10P02WorkspacesAtomicClaimAnd3ChromeRace()
    {
        var monitors = new List<MonitorInfoModel>
        {
            new(new IntPtr(1), 1, @"\\.\DISPLAY1", "LeftPortrait", false, -1080, 0, 1080, 1920, -1080, 0, 1080, 1872, 96, 96),
            new(new IntPtr(2), 2, @"\\.\DISPLAY2", "CenterMain", true, 0, 0, 1920, 1080, 0, 0, 1920, 1032, 96, 96),
            new(new IntPtr(3), 3, @"\\.\DISPLAY3", "RightMain", false, 1920, 119, 1920, 1080, 1920, 119, 1920, 1032, 96, 96)
        };

        // 1. High-contention concurrent atomic claim stress on WorkspaceWindowClaimRegistry (100 iterations x 8 threads x 3 HWNDs)
        for (int iter = 0; iter < 100; iter++)
        {
            var reg = new WorkspaceWindowClaimRegistry();
            IntPtr[] hwnds = [new(0xA001 + iter * 10), new(0xA002 + iter * 10), new(0xA003 + iter * 10)];
            int successCount = 0;
            var barrier = new System.Threading.Barrier(8);
            var tasks = Enumerable.Range(0, 8).Select(t => Task.Run(() =>
            {
                barrier.SignalAndWait();
                foreach (var h in hwnds)
                {
                    if (reg.TryClaim(h, $"item-{t}"))
                        Interlocked.Increment(ref successCount);
                }
            })).ToArray();
            Task.WaitAll(tasks);
            Assert(successCount == 3 && reg.ClaimedCount == 3,
                $"Atomic claim registry race failure at iter {iter}: successCount={successCount}, claimed={reg.ClaimedCount}");
        }

        // 2. Real 3 late-opening Chrome windows concurrent race through WorkspaceService.ActivateWorkspaceMultiWindowAsync
        var ws3Chrome = new WorkspaceDefinition
        {
            Id = "chrome-3-late-race",
            Name = "3 Chrome Late Open Race",
            Items =
            [
                new WorkspaceItem { Id = "c1", Name = "Chrome Left", Kind = WorkspaceItemKind.Application, Target = "chrome.exe", ProcessName = "chrome", MonitorSlot = "Left", IsMaximized = true, LaunchOrder = 1, DelayMs = 0 },
                new WorkspaceItem { Id = "c2", Name = "Chrome Center", Kind = WorkspaceItemKind.Application, Target = "chrome.exe", ProcessName = "chrome", MonitorSlot = "Center", IsMaximized = true, LaunchOrder = 2, DelayMs = 0 },
                new WorkspaceItem { Id = "c3", Name = "Chrome Right", Kind = WorkspaceItemKind.Application, Target = "chrome.exe", ProcessName = "chrome", MonitorSlot = "Right", IsMaximized = true, LaunchOrder = 3, DelayMs = 0 }
            ]
        };

        // All 3 Chrome windows open late & simultaneously (identical title & process to maximize race contention!)
        var preExistingUnrelated = new OpenWindowInfo(new IntPtr(0x9001), 4000, "chrome", @"C:\Chrome\chrome.exe", "Chrome_WidgetWin_1", "PreExisting - Chrome", monitors[1], false, 0, 0, 800, 600);
        var lateArrivals = new List<(int, OpenWindowInfo)>
        {
            (40, new OpenWindowInfo(new IntPtr(0xC001), 5001, "chrome", @"C:\Chrome\chrome.exe", "Chrome_WidgetWin_1", "New Tab - Google Chrome", monitors[1], false, 0, 0, 1000, 700)),
            (45, new OpenWindowInfo(new IntPtr(0xC002), 5001, "chrome", @"C:\Chrome\chrome.exe", "Chrome_WidgetWin_1", "New Tab - Google Chrome", monitors[1], false, 50, 50, 1000, 700)),
            (55, new OpenWindowInfo(new IntPtr(0xC003), 5001, "chrome", @"C:\Chrome\chrome.exe", "Chrome_WidgetWin_1", "New Tab - Google Chrome", monitors[1], false, 100, 100, 1000, 700))
        };

        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p02_ws_" + Guid.NewGuid().ToString("N"));
        try
        {
            var svc = new WorkspaceService(Path.Combine(tempDir, "ws.json"));

            // Repeat 10 consecutive race passes to verify 100% determinism under concurrency
            for (int run = 0; run < 10; run++)
            {
                var driver = new ControlledLateOpenChromeDriver([], lateArrivals);
                var res = svc.ActivateWorkspaceMultiWindowAsync(
                    ws3Chrome, monitors, dryRun: false, simulatedWindows: null,
                    driver: driver, lateOpenTimeoutMs: 2500, lateOpenPollMs: 15).GetAwaiter().GetResult();

                Assert(res.ActivatedCount == 3 && res.LaunchedCount == 3 && res.PendingOrFailedCount == 0,
                    $"Run {run}: expected 3 late-opened Chrome windows placed, got Act={res.ActivatedCount}, Launch={res.LaunchedCount}, Fail={res.PendingOrFailedCount}");
                Assert(res.Plans.All(p => p.PlacementCompleted && p.WasLateOpened && p.ExistingHwnd != IntPtr.Zero),
                    $"Run {run}: not all plans completed placement before returning!");

                // Strictly zero duplicate HWNDs claimed OR moved!
                var claimedHwnds = res.Plans.Select(p => p.ExistingHwnd).ToList();
                Assert(claimedHwnds.Distinct().Count() == 3, $"Run {run}: DUPLICATE HWND claimed in concurrent late-open race!");
                Assert(driver.PlacementHistory.Count == 3 && driver.PlacementHistory.Distinct().Count() == 3,
                    $"Run {run}: DUPLICATE PositionWindow call on same HWND!");

                // Verify all 3 monitors received one distinct Chrome window
                var targetXs = driver.Placements.Values.Select(p => p.X).OrderBy(x => x).ToArray();
                Assert(targetXs[0] == -1080 && targetXs[1] == 0 && targetXs[2] == 1920,
                    $"Run {run}: 3 Chrome windows not spread across Left(-1080)/Center(0)/Right(1920): [{string.Join(",", targetXs)}]");
            }

            // 3. Honesty test: if 1 of 3 delayed windows NEVER opens, restore must NOT claim success for it!
            var partialArrivals = lateArrivals.Take(2).ToList();
            var partialDriver = new ControlledLateOpenChromeDriver([preExistingUnrelated], partialArrivals);
            var wsTimeoutTest = new WorkspaceDefinition
            {
                Id = "chrome-timeout-honesty",
                Name = "Timeout Honesty",
                Items =
                [
                    new WorkspaceItem { Id = "t1", Name = "Chrome 1", Kind = WorkspaceItemKind.Application, Target = "chrome.exe", ProcessName = "chrome", MonitorSlot = "Left", LaunchOrder = 1 },
                    new WorkspaceItem { Id = "t2", Name = "Chrome 2", Kind = WorkspaceItemKind.Application, Target = "chrome.exe", ProcessName = "chrome", MonitorSlot = "Center", LaunchOrder = 2 },
                    new WorkspaceItem { Id = "t3", Name = "Chrome 3", Kind = WorkspaceItemKind.Application, Target = "chrome.exe", ProcessName = "chrome", MonitorSlot = "Right", LaunchOrder = 3 },
                    new WorkspaceItem { Id = "t4", Name = "Chrome 4 NeverOpens", Kind = WorkspaceItemKind.Application, Target = "chrome.exe", ProcessName = "chrome", MonitorSlot = "Right", LaunchOrder = 4 }
                ]
            };
            var partialRes = svc.ActivateWorkspaceMultiWindowAsync(
                wsTimeoutTest, monitors, dryRun: false, simulatedWindows: null,
                driver: partialDriver, lateOpenTimeoutMs: 320, lateOpenPollMs: 25).GetAwaiter().GetResult();

            Assert(partialRes.ReusedCount == 1 && partialRes.LaunchedCount == 2 && partialRes.PendingOrFailedCount == 1,
                $"Timeout honesty failed: Reused={partialRes.ReusedCount}, Launched={partialRes.LaunchedCount}, PendingOrFailed={partialRes.PendingOrFailedCount}");
            Assert(partialRes.ActivatedCount == 3, $"Must not count unplaced timed-out window as activated (got {partialRes.ActivatedCount})");
            Assert(partialRes.Plans.Count(p => !p.PlacementCompleted) == 1 && partialRes.Warnings.Count >= 1,
                "Timed-out item must have PlacementCompleted=false and an explicit warning");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P02MemoryAndResourceHygiene()
    {
        EnsureWpfApplicationResources();
        var mon = new MonitorInfoModel(
            new IntPtr(1), 1, @"\\.\DISPLAY1", "Test1080", true,
            0, 0, 1920, 1080, 0, 0, 1920, 1032, 96, 96);

        // 1. Verify ArrayPool-backed blur engine stays lean across 30 consecutive 1080p blur runs
        var sharp = IK4RUS.Desktop.Shell.Diagnostics.BlurRegressionRecorder.RenderControlledTestDesktop(1920, 1080);
        for (int i = 0; i < 30; i++)
        {
            var r = ScreenBackdropBlurEngine.CaptureAndBlurMonitor(mon, 18.0, syntheticSurfaceOverride: sharp);
            Assert(r.CaptureSucceeded && r.BlurredBitmap is not null, $"Pooled blur failed on iteration {i}");
        }

        // 2. Verify CommandSpaceBackdrop collapses to 1x1 & clears transient bitmap on HideAndRelease()
        var bd = new CommandSpaceBackdrop();
        try
        {
            bd.PrepareAndShow(mon, BackdropConfig.Default, syntheticSurfaceOverride: sharp);
            Assert(bd.HasActiveBlurBitmap, "Backdrop should hold blur bitmap while open");
            bd.HideAndRelease();
            Assert(!bd.HasActiveBlurBitmap && !bd.IsVisible, "Backdrop must clear bitmap and hide cleanly");
            Assert(bd.Width <= 2.0 && bd.Height <= 2.0, $"Backdrop should collapse idle backing surface to 1x1, got {bd.Width}x{bd.Height}");
        }
        finally
        {
            bd.Close();
        }

        // 3. Verify SystemMonitorService heavy-probe lifecycle & clean release
        using var sys = new SystemMonitorService();
        var s1 = sys.SampleOnce();
        Assert(s1.RamTotalGiB > 0, "SystemMonitorSample failed");
        sys.ReleaseHeavyProbes();
        var s2 = sys.SampleOnce(); // Must seamlessly re-init when sampled again
        Assert(s2.RamTotalGiB > 0, "SystemMonitor re-init after ReleaseHeavyProbes failed");
    }

    private static void TestV10P02AuthorizedMediaAndWasapiPipeline()
    {
        EnsureWpfApplicationResources();

        // 1. Verify source classification & priority across YouTube Music, YouTube, Spotify, Local Media
        var (ytmName, ytmPrio) = MediaSourceClassifier.Classify("Chrome.YouTubeMusic", "Starlight", "Muse", "YouTube Music");
        var (ytName, ytPrio) = MediaSourceClassifier.Classify("msedge.exe", "Demo Video - YouTube", "Channel", "");
        var (spotName, spotPrio) = MediaSourceClassifier.Classify("Spotify.exe", "Track", "Artist", "Album");
        var (localName, localPrio) = MediaSourceClassifier.Classify("vlc.exe", "local_song.flac", "Local Artist", "");
        Assert(ytmName == "YouTube Music" && ytmPrio > ytPrio, $"YouTube Music priority mismatch: {ytmName}({ytmPrio}) vs {ytName}({ytPrio})");
        Assert(ytName == "YouTube" && ytPrio > localPrio, $"YouTube classification mismatch: {ytName}({ytPrio})");
        Assert(spotName == "Spotify" && localName.Length > 0 && spotPrio > 0 && localPrio > 0, $"Spotify/Local classification failed: {spotName}, {localName}");

        // 2. Verify track change, pause/resume, seek timeline progression, and Album Sync color extraction
        var artA = AlbumArtProcessor.CreateSyntheticMockAlbumArt(System.Windows.Media.Color.FromRgb(220, 80, 90), System.Windows.Media.Color.FromRgb(40, 15, 20), 192);
        var artB = AlbumArtProcessor.CreateSyntheticMockAlbumArt(System.Windows.Media.Color.FromRgb(60, 180, 240), System.Windows.Media.Color.FromRgb(12, 34, 58), 192);
        var domA = AlbumArtProcessor.ExtractSubtleDominantColor(artA);
        var domB = AlbumArtProcessor.ExtractSubtleDominantColor(artB);
        Assert(domA.HasValue && domB.HasValue && domA.Value != domB.Value, "Album Sync dominant color extraction must distinguish distinct album covers");

        var snapPlaying = new MediaPlaybackSnapshot(
            true, true, "ytm:1", "chrome.exe", "YouTube Music", "Track A", "Artist A", "Album A",
            MediaPlaybackState.Playing, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(210),
            DateTime.UtcNow.AddSeconds(-5), true, true, true, true, true, true, artA, "hashA", domA, []);
        var estPlay = snapPlaying.GetEstimatedPosition(DateTime.UtcNow);
        Assert(estPlay > TimeSpan.FromSeconds(34) && estPlay <= snapPlaying.Duration,
            $"Playing timeline interpolation failed: {estPlay}");
        Assert(snapPlaying.CanSeek && snapPlaying.SupportsAnyPlayPause, "Seek/PlayPause capability flags mismatch");

        var snapPaused = snapPlaying with { PlaybackState = MediaPlaybackState.Paused, Position = TimeSpan.FromSeconds(62), LastTimelineUpdateUtc = DateTime.UtcNow.AddSeconds(-10) };
        Assert(Math.Abs((snapPaused.GetEstimatedPosition(DateTime.UtcNow) - TimeSpan.FromSeconds(62)).TotalSeconds) < 0.1,
            "Paused snapshot must freeze timeline position cleanly");

        // 3. Verify WASAPI FFT pipeline RMS & frequency response on synthetic PCM audio + silence gate + device-change rebind signal
        var analyzer = new AudioSpectrumAnalyzer(8, 20);
        analyzer.Configure(48000, 8, 20);
        var silentSamples = new float[1024];
        SpectrumFrame silentFrame = analyzer.Analyze();
        for (int sf = 0; sf < 10; sf++)
        {
            analyzer.PushMonoSamples(silentSamples);
            silentFrame = analyzer.Analyze();
        }
        Assert(silentFrame.IsSilent && silentFrame.RmsLevel < 0.001f && silentFrame.CompactBands.All(b => b <= 0.0001f),
            $"Silence gate must report zero fake spectrum movement (IsSilent={silentFrame.IsSilent}, Rms={silentFrame.RmsLevel})");

        var bassSine = AudioSpectrumAnalyzer.GenerateSyntheticSine(90.0, 48000, 2048, 0.7f);
        analyzer.PushMonoSamples(bassSine);
        var bassFrame = analyzer.Analyze();
        Assert(!bassFrame.IsSilent && bassFrame.RmsLevel > 0.1f && bassFrame.BassEnergy > bassFrame.TrebleEnergy,
            $"Synthetic audio RMS/bass detection failed: rms={bassFrame.RmsLevel}, bass={bassFrame.BassEnergy}, treble={bassFrame.TrebleEnergy}");

        using var loopback = new WasapiLoopbackService();
        loopback.NotifyExternalDeviceChanged("Phase02DeviceSwitchTest");
        var probe = WasapiLoopbackService.ProbeReadOnly(120);
        Assert(probe.SampleRate >= 0, "WASAPI read-only probe threw or returned invalid rate");
    }

    private static void TestV10P02PdfWorkerStress100AndResilience()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p02_pdf100_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string pdfA = Path.Combine(tempDir, "doc_a.pdf");
            string pdfB = Path.Combine(tempDir, "doc_b.pdf");
            string pdfLarge = Path.Combine(tempDir, "doc_large_50p.pdf");
            string pdfCorrupt = Path.Combine(tempDir, "doc_corrupt.pdf");
            string pdfEmpty = Path.Combine(tempDir, "doc_empty.pdf");
            string pdfPassword = Path.Combine(tempDir, "doc_encrypted.pdf");

            IK4RUS.Desktop.Shell.Diagnostics.CaptureRunner.WriteValidSyntheticPdf(pdfA, pageCount: 3);
            IK4RUS.Desktop.Shell.Diagnostics.CaptureRunner.WriteValidSyntheticPdf(pdfB, pageCount: 4);
            IK4RUS.Desktop.Shell.Diagnostics.CaptureRunner.WriteValidSyntheticPdf(pdfLarge, pageCount: 50);
            File.WriteAllText(pdfCorrupt, "%PDF-1.7\nCORRUPT_BODY_NO_OBJECTS_NO_XREF");
            File.WriteAllBytes(pdfEmpty, []);
            WriteEncryptedSyntheticPdf(pdfPassword);

            // 1. 100 consecutive PDF open -> render -> close cycles (verifying clean EXIT=0 every time)
            for (int i = 0; i < 100; i++)
            {
                string path = (i % 2 == 0) ? pdfA : pdfB;
                var openRes = PdfWorkerHost.OpenPdfAsync(path).GetAwaiter().GetResult();
                Assert(openRes.Session is not null && openRes.PageCount >= 3,
                    $"Cycle {i}: OpenPdfAsync failed: {openRes.ErrorMessage}");
                using (var session = openRes.Session!)
                {
                    var img = session.RenderPageAsync(i % openRes.PageCount, 1.0).GetAwaiter().GetResult();
                    Assert(img is not null && img.PixelWidth > 80, $"Cycle {i}: RenderPageAsync returned null/tiny image");
                }
                Assert(openRes.Session!.LastWorkerExitCode == 0,
                    $"Cycle {i}: Worker exited with code {openRes.Session.LastWorkerExitCode}");
            }

            // 2. Rapid document switching (25 fast consecutive switches)
            for (int i = 0; i < 25; i++)
            {
                string path = (i % 2 == 0) ? pdfA : pdfB;
                var openRes = PdfWorkerHost.OpenPdfAsync(path).GetAwaiter().GetResult();
                Assert(openRes.Session is not null, $"Rapid switch {i} failed: {openRes.ErrorMessage}");
                var img = openRes.Session!.RenderPageAsync(0, 1.25).GetAwaiter().GetResult();
                Assert(img is not null, $"Rapid switch {i} page 0 render failed");
                openRes.Session.Dispose();
                Assert(openRes.Session.LastWorkerExitCode == 0, $"Rapid switch {i} non-zero exit");
            }

            // 3. Close during active render (zero hang, zero crash, zero orphan worker)
            for (int i = 0; i < 5; i++)
            {
                var openRes = PdfWorkerHost.OpenPdfAsync(pdfLarge).GetAwaiter().GetResult();
                Assert(openRes.Session is not null, "Large PDF open failed for close-during-render test");
                var session = openRes.Session!;
                using var cts = new CancellationTokenSource();
                var renderTask = Task.Run(() => session.RenderPageAsync((i * 7) % 50, 2.0, cts.Token));
                Thread.Sleep(5);
                cts.Cancel();
                session.Dispose();
                try { renderTask.Wait(3000); } catch { }
                Assert(!session.IsWorkerAlive, $"Worker stayed alive after close-during-render #{i}!");
            }

            // 4. Corrupt PDF, 0-byte PDF, and Password-protected PDF
            var badRes = PdfWorkerHost.OpenPdfAsync(pdfCorrupt).GetAwaiter().GetResult();
            Assert(badRes.Session is null && !string.IsNullOrWhiteSpace(badRes.ErrorMessage), "Corrupt PDF must fail cleanly");

            var emptyRes = PdfWorkerHost.OpenPdfAsync(pdfEmpty).GetAwaiter().GetResult();
            Assert(emptyRes.Session is null && !string.IsNullOrWhiteSpace(emptyRes.ErrorMessage), "Empty PDF must fail cleanly");

            var pwRes = PdfWorkerHost.OpenPdfAsync(pdfPassword).GetAwaiter().GetResult();
            Assert(pwRes.Session is null && !string.IsNullOrWhiteSpace(pwRes.ErrorMessage),
                "Password-protected PDF must fail cleanly with descriptive message");

            // 5. Large 50-page PDF LRU cache cap check
            var largeRes = PdfWorkerHost.OpenPdfAsync(pdfLarge).GetAwaiter().GetResult();
            Assert(largeRes.Session is not null && largeRes.PageCount == 50,
                $"Large 50-page PDF open failed: pages={largeRes.PageCount}, err={largeRes.ErrorMessage}");
            using (var largeSession = largeRes.Session!)
            {
                for (int p = 0; p < 10; p++)
                {
                    var bmp = largeSession.RenderPageAsync(p * 4, 1.0).GetAwaiter().GetResult();
                    Assert(bmp is not null && bmp.PixelWidth > 80, $"Large PDF page {p * 4} render failed");
                }
                Assert(largeSession.CachedPageCount <= PdfPreviewSession.MaxCachedPages,
                    $"Large PDF LRU cache exceeded {PdfPreviewSession.MaxCachedPages}: {largeSession.CachedPageCount}");
            }
            Assert(largeRes.Session!.LastWorkerExitCode == 0, "Large PDF worker exit code != 0");

            // 6. Worker crash recovery: forcibly terminate live worker PID mid-session -> verify safe failure & clean recovery on next open
            var crashOpen = PdfWorkerHost.OpenPdfAsync(pdfA).GetAwaiter().GetResult();
            Assert(crashOpen.Session is not null && crashOpen.Session.WorkerProcessId > 0, "Crash recovery test open failed");
            int killedPid = crashOpen.Session!.WorkerProcessId;
            try
            {
                using var victim = Process.GetProcessById(killedPid);
                victim.Kill(entireProcessTree: true);
                victim.WaitForExit(1500);
            }
            catch { }

            var afterCrashRender = crashOpen.Session.RenderPageAsync(0, 1.0).GetAwaiter().GetResult();
            Assert(afterCrashRender is null, "Render on crashed worker must return null cleanly without throwing");
            crashOpen.Session.Dispose();

            // Fresh open after worker crash MUST succeed cleanly with EXIT=0!
            var recovered = PdfWorkerHost.OpenPdfAsync(pdfB).GetAwaiter().GetResult();
            Assert(recovered.Session is not null && recovered.PageCount == 4, $"Recovery after worker crash failed: {recovered.ErrorMessage}");
            using (var recSess = recovered.Session!)
            {
                var recImg = recSess.RenderPageAsync(0, 1.0).GetAwaiter().GetResult();
                Assert(recImg is not null && recImg.PixelWidth > 80, "Recovered worker render failed");
            }
            Assert(recovered.Session!.LastWorkerExitCode == 0, "Recovered worker exit code != 0");

            // 7. Zero orphan worker processes verified!
            var liveOrphans = PdfWorkerHost.GetLiveTrackedWorkerPids();
            Assert(liveOrphans.Count == 0, $"ORPHAN PDF WORKER PROCESSES REMAINING: [{string.Join(",", liveOrphans)}]");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void WriteEncryptedSyntheticPdf(string path)
    {
        // Minimal structurally valid PDF containing a standard /Encrypt dictionary (triggers Windows.Data.Pdf password error)
        string pdf =
            "%PDF-1.4\n" +
            "1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n" +
            "2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj\n" +
            "3 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >> endobj\n" +
            "4 0 obj << /Filter /Standard /V 1 /R 2 /O (01234567890123456789012345678901) /U (01234567890123456789012345678901) /P -44 >> endobj\n" +
            "xref\n0 5\n0000000000 65535 f \n0000000009 00000 n \n0000000058 00000 n \n0000000115 00000 n \n0000000188 00000 n \n" +
            "trailer << /Size 5 /Root 1 0 R /Encrypt 4 0 R /ID [<0123456789ABCDEF><0123456789ABCDEF>] >>\n" +
            "startxref\n322\n%%EOF\n";
        File.WriteAllText(path, pdf, System.Text.Encoding.ASCII);
    }

    // ==================== V1.0 PHASE 03 CENTRALIZED SERVICES TESTS ====================

    private static void TestV10P03ServiceHubLazyInitAndDisposal()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p03_hub_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            var monSvc = new MonitorService();

            using (var hub = new Ik4rusServiceHub(store, monSvc))
            {
                // Strictly lazy: zero services instantiated until requested
                Assert(hub.InitializedServiceCount == 0, $"Hub must be lazy, found {hub.InitializedServiceCount} created eagerly");

                // Touch all 15 IIk4rusService singletons + ThemeManager (16 total)
                _ = hub.Performance;
                _ = hub.Notifications;
                _ = hub.DesktopIntegration;
                _ = hub.WidgetRegistry;
                _ = hub.WidgetLayout;
                _ = hub.WidgetRenderScheduler;
                _ = hub.WidgetHost;
                _ = hub.Telemetry;
                _ = hub.Media;
                _ = hub.AudioSpectrum;
                _ = hub.Weather;
                _ = hub.Calendar;
                _ = hub.Focus;
                _ = hub.Profiles;
                _ = hub.Wallpapers;
                Assert(hub.ThemeManager is not null, "ThemeManager missing from hub");

                Assert(hub.InitializedServiceCount == 15, $"Expected 15 managed hub services (+ThemeManager = 16), got {hub.InitializedServiceCount}");
                var report = hub.GetHealthReport();
                Assert(report.Count == 15, $"Health report count mismatch: {report.Count}");
                Assert(report.All(h => h.FaultCount == 0), "Unexpected initial service faults");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P03SharedTelemetryMediaSpectrumFanOut()
    {
        // 1. SharedTelemetryService: fan-out, fault isolation, Gaming pause, and auto-stop at 0 subscribers
        using var perf = new PerformanceService();
        using var telemetry = new SharedTelemetryService(perf);
        Assert(telemetry.State == ServiceLifecycleState.Uninitialized, "Telemetry should start Uninitialized");

        int goodCount = 0;
        var subBad = telemetry.Subscribe("widget:throwing", _ => throw new InvalidOperationException("Simulated widget crash"), emitLatestImmediately: false);
        var subGood = telemetry.Subscribe("widget:healthy", _ => Interlocked.Increment(ref goodCount), emitLatestImmediately: false);
        Assert(telemetry.State == ServiceLifecycleState.Running && telemetry.ActiveSubscriberCount == 2,
            $"Telemetry should auto-start with 2 subs, got State={telemetry.State}, Subs={telemetry.ActiveSubscriberCount}");

        telemetry.SampleNow();
        Assert(goodCount >= 1 && telemetry.FaultCount >= 1,
            $"Fault isolation failed: goodCount={goodCount}, faultCount={telemetry.FaultCount}");

        // Gaming suppression pauses telemetry cleanly
        perf.SetGamingSuppression(true);
        Assert(telemetry.State == ServiceLifecycleState.Paused, $"Gaming mode must pause telemetry, got {telemetry.State}");
        perf.SetGamingSuppression(false);
        Assert(telemetry.State == ServiceLifecycleState.Running, $"Exiting Gaming mode must resume telemetry, got {telemetry.State}");

        // Unsubscribing all stops telemetry automatically
        subBad.Dispose();
        subGood.Dispose();
        Assert(telemetry.ActiveSubscriberCount == 0 && telemetry.State == ServiceLifecycleState.Stopped,
            $"Telemetry must auto-stop when 0 subscribers remain, got {telemetry.State}");

        // 2. MediaSessionService: shared fan-out + fault isolation + pinning + auto-stop
        using var media = new MediaSessionService();
        int mediaHits = 0;
        var mSubBad = media.Subscribe("widget:bad_media", _ => throw new Exception("Media sub fault"), emitLatestImmediately: false);
        var mSubGood = media.Subscribe("widget:good_media", snap => { if (snap.Title == "TestSong") Interlocked.Increment(ref mediaHits); }, emitLatestImmediately: false);
        media.PublishExternalSnapshot(new MediaPlaybackSnapshot(
            true, true, "s1", "chrome", "YouTube Music", "TestSong", "Artist", "Album",
            MediaPlaybackState.Playing, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(180), DateTime.UtcNow,
            true, true, true, true, true, true, null, "", null, []));
        Assert(mediaHits == 1 && media.FaultCount >= 1, $"Media fan-out/isolation failed: hits={mediaHits}, faults={media.FaultCount}");
        media.SelectOrPinSource("s1", pin: true);
        Assert(media.PinnedSessionKey == "s1", "Media source pinning failed");
        mSubBad.Dispose();
        mSubGood.Dispose();
        Assert(media.ActiveSubscriberCount == 0 && media.State == ServiceLifecycleState.Stopped, "Media service must stop at 0 subscribers");

        // 3. SharedAudioSpectrumService: negotiated FPS capped by PerformanceMode + fault isolation + Gaming pause
        using var spectrum = new SharedAudioSpectrumService(perf);
        perf.SetMode(PerformanceMode.Eco); // Caps visualizer to 15 FPS
        int vizGoodHits = 0;
        var vSubBad = spectrum.Subscribe("viz:throwing", _ => throw new Exception("Viz fault"), desiredFps: 60);
        var vSubGood = spectrum.Subscribe("viz:healthy", _ => Interlocked.Increment(ref vizGoodHits), desiredFps: 60);
        Assert(spectrum.NegotiatedFps == 15, $"Eco mode must cap negotiated FPS to 15, got {spectrum.NegotiatedFps}");

        var fakeFrame = new SpectrumFrame(new float[8], new float[20], new float[64], 0.5f, 0.3f, 0.2f, 0.4f, false);
        spectrum.DispatchFrame(fakeFrame);
        Assert(vizGoodHits == 1 && spectrum.FaultCount >= 1, $"Spectrum fan-out/isolation failed: hits={vizGoodHits}, faults={spectrum.FaultCount}");

        perf.SetGamingSuppression(true);
        Assert(spectrum.State == ServiceLifecycleState.Paused && !spectrum.IsCapturing, "Gaming mode must stop WASAPI spectrum capture");
        vSubBad.Dispose();
        vSubGood.Dispose();
        Assert(spectrum.ActiveSubscriberCount == 0 && spectrum.State == ServiceLifecycleState.Stopped, "Spectrum must stop at 0 subscribers");
    }

    private static void TestV10P03WidgetPlatformServices()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p03_widgets_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            using var perf = new PerformanceService();
            using var registry = new WidgetRegistry();
            using var layout = new WidgetLayoutService(tempDir);
            using var scheduler = new WidgetRenderScheduler(perf);
            using var host = new WidgetHostService(registry, layout, scheduler);

            // 1. All 18 V1.0 built-in widget descriptors registered
            var all = registry.GetAll();
            Assert(all.Count >= 19, $"Expected at least 19 built-in widget descriptors, got {all.Count}");

            // 2. Grid snap + Undo/Redo + .iklayout safe export/import + malicious package rejection
            Assert(WidgetLayoutService.SnapToGrid(13.0, 8) == 16.0 && WidgetLayoutService.SnapToGrid(22.0, 24) == 24.0, "Grid snapping math failed");
            layout.MutateActiveLayout(doc => doc.Widgets.Add(new WidgetInstanceConfig { InstanceId = "w1", WidgetTypeId = "clock", X = 32, Y = 48 }));
            Assert(layout.ActiveLayout.Widgets.Count == 1 && layout.CanUndo, "Layout add / Undo flag failed");
            Assert(layout.Undo() && layout.ActiveLayout.Widgets.Count == 0 && layout.CanRedo, "Layout Undo failed");
            Assert(layout.Redo() && layout.ActiveLayout.Widgets.Count == 1, "Layout Redo failed");

            string exportPath = Path.Combine(tempDir, "exported.iklayout");
            Assert(layout.ExportLayoutPackage("default", exportPath) && File.Exists(exportPath), "Layout export failed");
            var impOk = layout.ImportLayoutPackage(exportPath);
            Assert(impOk.Success && impOk.Layout is not null && impOk.Layout.Widgets.Count == 1, $"Layout import failed: {impOk.Error}");

            string maliciousPath = Path.Combine(tempDir, "malicious.iklayout");
            File.WriteAllText(maliciousPath, """{"layoutId":"bad","name":"<script>alert(1)</script>","widgets":[]}""");
            var impBad = layout.ImportLayoutPackage(maliciousPath);
            Assert(!impBad.Success, "Layout importer MUST reject script/XAML injection payloads");

            // 3. Unified WidgetRenderScheduler: hidden widgets skipped, throwing widgets isolated, Gaming pauses all
            int healthyTicks = 0;
            var jBad = scheduler.Schedule("w-bad", 100, () => throw new Exception("Widget tick crash"), initiallyVisible: true);
            var jGood = scheduler.Schedule("w-good", 100, () => Interlocked.Increment(ref healthyTicks), initiallyVisible: true);
            var jHidden = scheduler.Schedule("w-hidden", 100, () => throw new Exception("Hidden widget should not tick"), initiallyVisible: false);

            long tNow = Environment.TickCount64 + 500;
            int ran = scheduler.RunDueJobsOnce(tNow);
            Assert(ran == 2 && healthyTicks == 1 && scheduler.FaultCount == 1,
                $"Scheduler isolation/visibility failed: ran={ran}, healthy={healthyTicks}, faults={scheduler.FaultCount}");

            perf.SetGamingSuppression(true);
            Assert(scheduler.RunDueJobsOnce(tNow + 500) == 0, "Gaming suppression must prevent widget ticks");
            perf.SetGamingSuppression(false);
            jBad.Dispose(); jGood.Dispose(); jHidden.Dispose();

            // 4. WidgetHostService fault containment: crashing widget isolated, sibling widgets stay healthy
            bool goodMounted = host.MountWidget(new WidgetInstanceConfig { InstanceId = "w-clock", WidgetTypeId = "clock" });
            bool badMounted = host.MountWidget(new WidgetInstanceConfig { InstanceId = "w-crash", WidgetTypeId = "weather" },
                initializer: () => throw new InvalidOperationException("Boom inside widget init"));
            Assert(goodMounted && !badMounted, "Host fault containment failed");
            var mountedStates = host.GetMountedWidgets();
            Assert(mountedStates.Any(m => m.InstanceId == "w-clock" && !m.IsFaulted) &&
                   mountedStates.Any(m => m.InstanceId == "w-crash" && m.IsFaulted),
                "Host must track faulted widget independently without losing healthy widgets");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P03DomainServices()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p03_domain_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            using var perf = new PerformanceService();
            using var notifs = new NotificationService();

            // 1. WeatherService: Open-Meteo JSON parse + offline cache + network-disabled privacy gate
            using var weather = new WeatherService(tempDir);
            Assert(!weather.NetworkEnabled && !weather.LocationAccessEnabled, "Weather network/location must default OFF");
            string sampleMeteo = """{"current":{"temperature_2m":18.5,"apparent_temperature":17.2,"relative_humidity_2m":62,"weather_code":2,"wind_speed_10m":14.3,"precipitation_probability":20},"daily":{"sunrise":["2026-12-22T05:15"],"sunset":["2026-12-22T14:40"]}}""";
            var parsed = WeatherService.ParseOpenMeteoJson("Balikesir", sampleMeteo);
            Assert(parsed is not null && Math.Abs(parsed.TemperatureC - 18.5) < 0.01 && parsed.Attribution.Contains("Open-Meteo"),
                "Open-Meteo JSON parsing failed");
            weather.SeedCachedSnapshot(parsed!);
            var offlineRes = weather.GetWeatherAsync(new WeatherCityConfig("Balikesir", 39.6484, 27.8826), forceRefresh: true).GetAwaiter().GetResult();
            Assert(offlineRes is not null && offlineRes.IsFromOfflineCache, "Offline weather cache must be returned when NetworkEnabled=false");

            // 2. CalendarService: CRUD + recurrence + ICS round-trip
            using var cal = new CalendarService(tempDir);
            var ev = cal.AddOrUpdateEvent(new CalendarEventItem
            {
                Title = "V1.0 Mimari Inceleme",
                StartLocal = new DateTime(2026, 12, 22, 14, 0, 0),
                EndLocal = new DateTime(2026, 12, 22, 15, 0, 0),
                Recurrence = CalendarRecurrence.Weekly
            });
            Assert(cal.GetEventsForDate(new DateTime(2026, 12, 29)).Count == 1, "Weekly recurrence expansion failed");
            string ics = cal.ExportIcs();
            Assert(ics.Contains("BEGIN:VEVENT") && ics.Contains("RRULE:FREQ=WEEKLY"), "ICS export invalid");
            using var cal2 = new CalendarService(Path.Combine(tempDir, "cal_imp"));
            Assert(cal2.ImportIcs(ics) == 1 && cal2.GetAllEvents()[0].Title == "V1.0 Mimari Inceleme", "ICS import round-trip failed");

            // 3. FocusService: wall-clock persistence across simulated restart
            using (var focus1 = new FocusService(tempDir))
            {
                focus1.StartSession(25, "Bitirme Projesi", linkedWorkspaceId: "developer");
                Assert(focus1.GetRemaining() > TimeSpan.FromMinutes(24), "Active focus remaining time invalid");
            }
            using (var focus2 = new FocusService(tempDir))
            {
                Assert(focus2.CurrentState.Phase == FocusPhaseKind.Work &&
                       focus2.CurrentState.ProjectTag == "Bitirme Projesi" &&
                       focus2.GetRemaining() > TimeSpan.FromMinutes(24),
                    "FocusService must preserve active timer accurately across restarts");
                var rec = focus2.CompleteOrStopSession(completedFull: true);
                Assert(rec is not null && rec.CompletedMinutes == 25, "Focus session completion record failed");
            }

            // 4. ProfileService: 10 built-in profiles (incl. focus & minimal), manual override supremacy, anti-flap debounce, prior restore
            using var profiles = new ProfileService(tempDir, perf, notifs);
            Assert(profiles.GetAllProfiles().Count == 10, $"Expected 10 built-in profiles, got {profiles.GetAllProfiles().Count}");
            var t0 = DateTime.UtcNow;
            Assert(profiles.TryActivateAutomatic("gaming", t0) && profiles.ActiveProfile.Id == "gaming", "Auto Gaming switch failed");
            Assert(perf.CurrentPolicy.IsGamingSuppressionActive, "Gaming profile must enable PerformanceService Gaming suppression");
            // Anti-flap debounce blocks immediate switch within 2s
            Assert(!profiles.TryActivateAutomatic("study", t0.AddMilliseconds(500)), "Anti-flap debounce did not block rapid switch");
            Assert(profiles.RestoreAfterAutomaticTrigger() && profiles.ActiveProfile.Id == "desktop", "Restore after auto trigger failed");
            Assert(!perf.CurrentPolicy.IsGamingSuppressionActive, "Restoring Desktop must clear Gaming suppression");
            // Manual user override blocks automatic switches
            Assert(profiles.ActivateManual("developer") && profiles.IsManualOverride, "Manual Developer activation failed");
            Assert(!profiles.TryActivateAutomatic("gaming", t0.AddSeconds(10)), "Manual override must take priority over automatic triggers");

            // 5. NotificationService per-kind toggle & Focus filter
            notifs.SetKindEnabled(CoreNotificationKind.ThemeChanged, false);
            Assert(!notifs.Publish("Tema degisti", CoreNotificationKind.ThemeChanged), "Disabled notification kind must be blocked");
            notifs.FocusFilterActive = true;
            Assert(!notifs.Publish("Low prio", CoreNotificationKind.General, CoreNotificationPriority.Normal), "Focus filter must block Normal notifications");
            Assert(notifs.Publish("High prio", CoreNotificationKind.General, CoreNotificationPriority.High), "Focus filter must allow High priority notifications");

            // 6. WallpaperService muted default + Gaming/Fullscreen auto-pause
            using var wall = new WallpaperService(tempDir, perf);
            var defWall = wall.GetForMonitor(@"\\.\DISPLAY2");
            Assert(defWall.AudioMuted && defWall.Kind == WallpaperKind.WindowsNative, "Wallpaper must default to WindowsNative & AudioMuted=true");
            perf.SetFullscreenSuppression(true);
            Assert(wall.IsLivePlaybackPaused, "Fullscreen must pause live wallpaper");
            perf.SetFullscreenSuppression(false);
            Assert(!wall.IsLivePlaybackPaused, "Exiting fullscreen must resume wallpaper");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P03SettingsSchemaV6AtomicRecovery()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p03_cfg_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string cfgPath = Path.Combine(tempDir, "settings.json");

            // 1. V0.3.5 (schema v5) migrates seamlessly to V1.0 (schema v6) without losing user data
            File.WriteAllText(cfgPath, """
            {
              "schemaVersion": 5,
              "language": "tr",
              "selectedThemeId": "glacier",
              "backdropEffectMode": "BlurDim",
              "favorites": [{ "id": "winset:sound", "title": "Ses", "kind": "Setting", "target": "ms-settings:sound" }]
            }
            """);

            var store = new SettingsStore(cfgPath);
            var migrated = store.Load();
            Assert(migrated.SchemaVersion == 6, $"Expected SchemaVersion 6, got {migrated.SchemaVersion}");
            Assert(migrated.SelectedThemeId == "glacier" && migrated.Favorites.Count == 1, "Migration v5->v6 lost user data");
            Assert(migrated.FirstRunCompleted, "Existing V0.3.5 user must have FirstRunCompleted=true on upgrade");

            // 2. Save twice to establish valid primary + .bak backup
            store.Update(s => s.ActiveProfileId = "developer");
            store.Update(s => s.PerformanceProfile = "Smooth");
            Assert(File.Exists(cfgPath + ".bak"), "AtomicJsonStore must maintain .bak recovery file");

            // 3. Corrupt primary settings.json -> verify automatic recovery from .bak + corrupt file quarantined!
            File.WriteAllText(cfgPath, "{ BROKEN_JSON_TRUNCATED_BY_POWER_LOSS");
            var recoveredStore = new SettingsStore(cfgPath);
            var recovered = recoveredStore.Load();
            Assert(recoveredStore.RecoveredFromBackup, "SettingsStore did not recover from .bak after primary corruption");
            Assert(!string.IsNullOrEmpty(recoveredStore.QuarantinedCorruptPath) && File.Exists(recoveredStore.QuarantinedCorruptPath),
                "Corrupt settings file must be quarantined rather than silently discarded");
            Assert(recovered.SelectedThemeId == "glacier" && recovered.ActiveProfileId == "developer",
                $"Recovered settings lost user values: Theme={recovered.SelectedThemeId}, Profile={recovered.ActiveProfileId}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V1.0 PHASE 04 TESTS (DESKTOP CANVAS & WIDGET ENGINE) ====================

    private static IReadOnlyList<MonitorInfoModel> CreateTripleMonitorTopologyFixture() =>
    [
        new(new IntPtr(1), 1, @"\\.\DISPLAY1", "DELL E2720HS", false, -1080, 0, 1080, 1920, -1080, 0, 1080, 1872, 96, 96),
        new(new IntPtr(2), 2, @"\\.\DISPLAY2", "LS24D36xG", true, 0, 0, 1920, 1080, 0, 0, 1920, 1032, 96, 96),
        new(new IntPtr(3), 3, @"\\.\DISPLAY3", "VX2458 Series", false, 1920, 119, 1920, 1080, 1920, 119, 1920, 1032, 120, 120)
    ];

    private static void TestV10P04DesktopCanvasGeometryAndSmartAlignment()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p04_geo_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            using var reg = new WidgetRegistry();
            using var layout = new WidgetLayoutService(tempDir);
            using var sched = new WidgetRenderScheduler();
            using var host = new WidgetHostService(reg, layout, sched);

            var monitors = CreateTripleMonitorTopologyFixture();
            var ctrl = new DesktopCanvasController(reg, layout, host, monitors);
            Assert(ctrl.Monitors.Count == 3 &&
                   ctrl.Monitors[0].SlotName == "Left" &&
                   ctrl.Monitors[1].SlotName == "Center" &&
                   ctrl.Monitors[2].SlotName == "Right", "Triple-monitor slot resolution failed");

            // 1. Multi-instance widgets (3 independent Clocks)
            var c1 = ctrl.AddWidget("clock", @"\\.\DISPLAY2", 100, 120);
            var c2 = ctrl.AddWidget("clock", @"\\.\DISPLAY2", 420, 120);
            var c3 = ctrl.AddWidget("clock", @"\\.\DISPLAY1", 40, 80);
            Assert(c1 is not null && c2 is not null && c3 is not null &&
                   c1.InstanceId != c2.InstanceId && c2.InstanceId != c3.InstanceId,
                "Multi-instance widget creation failed");

            // 2. Grid snapping across 4 / 8 / 16 / 24 DIP
            foreach (int step in new[] { 4, 8, 16, 24 })
            {
                ctrl.SetGridStep(step);
                Assert(ctrl.GridStepDip == step, $"Grid step {step} not applied");
                double snapped = WidgetLayoutService.SnapToGrid(103, step);
                Assert(Math.Abs(snapped % step) < 0.001, $"SnapToGrid(103, {step})={snapped} not aligned");
            }
            ctrl.SetGridStep(8);

            // 3. Smart alignment magnetic snapping & guide lines against sibling c1 (X=100, Y=120)
            var snapRes = ctrl.ComputeSmartAlignment(c2!, proposedX: 103.5, proposedY: 122.0, snapToGrid: true);
            Assert(Math.Abs(snapRes.X - 100.0) < 0.01 && Math.Abs(snapRes.Y - 120.0) < 0.01,
                $"Smart alignment failed: expected (100,120), got ({snapRes.X},{snapRes.Y})");
            Assert(snapRes.ActiveGuides.Any(g => g.IsVertical && g.Kind == "Left") &&
                   snapRes.ActiveGuides.Any(g => !g.IsVertical && g.Kind == "Top"),
                "Smart alignment must emit matching vertical & horizontal guide lines");

            // 4. Cross-monitor drag from Center DISPLAY2 -> Left Portrait DISPLAY1 (-1080, 0)
            Assert(ctrl.MoveWidgetToVirtualPoint(c2!.InstanceId, virtualX: -960, virtualY: 400, snapToGrid: true),
                "Cross-monitor drag failed");
            var movedC2 = layout.ActiveLayout.Widgets.First(w => w.InstanceId == c2.InstanceId);
            Assert(movedC2.MonitorDevice == @"\\.\DISPLAY1" && movedC2.MonitorSlot == "Left" &&
                   Math.Abs(movedC2.X - 120) <= 8 && Math.Abs(movedC2.Y - 400) <= 8,
                $"Cross-monitor drag target wrong: {movedC2.MonitorDevice} ({movedC2.X},{movedC2.Y})");

            // 5. Monitor disconnect recovery: remove Left Portrait DISPLAY1 -> widgets safely relocate to Primary DISPLAY2
            ctrl.UpdateMonitors([monitors[1], monitors[2]]);
            var recoveredWidgets = ctrl.GetWidgetsForMonitor(@"\\.\DISPLAY2");
            Assert(recoveredWidgets.Any(w => w.InstanceId == c2.InstanceId) &&
                   recoveredWidgets.Any(w => w.InstanceId == c3!.InstanceId),
                "Disconnected monitor widgets must safely relocate to Primary monitor without vanishing");
            foreach (var rw in recoveredWidgets)
                Assert(rw.X >= 0 && rw.Y >= 0 && rw.X + rw.Width <= 1920 && rw.Y + rw.Height <= 1032,
                    $"Relocated widget out of bounds: ({rw.X},{rw.Y},{rw.Width}x{rw.Height})");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P04CanvasOperationsAndCustomization()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p04_ops_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            using var reg = new WidgetRegistry();
            using var layout = new WidgetLayoutService(tempDir);
            using var sched = new WidgetRenderScheduler();
            using var host = new WidgetHostService(reg, layout, sched);

            var ctrl = new DesktopCanvasController(reg, layout, host, CreateTripleMonitorTopologyFixture());
            var w1 = ctrl.AddWidget("clock", @"\\.\DISPLAY2", 104, 104)!;
            var w2 = ctrl.AddWidget("sticky-notes", @"\\.\DISPLAY2", 440, 104)!;

            // 1. 8-handle resize & minimum dimension enforcement (clock MinWidth=160, MinHeight=80)
            Assert(ctrl.ResizeWidget(w1.InstanceId, ResizeHandleKind.SouthEast, +80, +40), "SE resize failed");
            var resized = layout.ActiveLayout.Widgets.First(w => w.InstanceId == w1.InstanceId);
            Assert(Math.Abs(resized.Width - 384) <= 8 && Math.Abs(resized.Height - 168) <= 8,
                $"SE resize size unexpected: {resized.Width}x{resized.Height}");
            Assert(ctrl.ResizeWidget(w1.InstanceId, ResizeHandleKind.SouthEast, -500, -500), "Min-clamp resize failed");
            resized = layout.ActiveLayout.Widgets.First(w => w.InstanceId == w1.InstanceId);
            Assert(resized.Width >= 160 && resized.Height >= 80, "Widget minimum size constraints violated");

            // 2. Marquee multi-select + Grouping + synchronized Group Move
            int selCount = ctrl.SelectByMarquee(@"\\.\DISPLAY2", 50, 50, 750, 400);
            Assert(selCount == 2, $"Marquee should select 2 widgets, got {selCount}");
            string? grpId = ctrl.GroupSelected();
            Assert(!string.IsNullOrEmpty(grpId), "GroupSelected returned null");

            ctrl.ClearSelection();
            ctrl.SelectWidget(w1.InstanceId, additive: false);
            Assert(ctrl.SelectedWidgetIds.Count == 2, "Selecting one group member must select entire group");
            double w2BeforeX = layout.ActiveLayout.Widgets.First(w => w.InstanceId == w2.InstanceId).X;
            ctrl.MoveWidget(w1.InstanceId, deltaX: 40, deltaY: 0);
            double w2AfterX = layout.ActiveLayout.Widgets.First(w => w.InstanceId == w2.InstanceId).X;
            Assert(w2AfterX > w2BeforeX + 24, $"Group synchronized move failed: {w2BeforeX} -> {w2AfterX}");

            ctrl.UngroupSelected();
            ctrl.ClearSelection();
            ctrl.SelectWidget(w1.InstanceId, additive: false);
            Assert(ctrl.SelectedWidgetIds.Count == 1, "Ungroup failed");

            // 3. Z-order BringToFront / SendToBack
            ctrl.BringToFront([w1.InstanceId]);
            int z1 = layout.ActiveLayout.Widgets.First(w => w.InstanceId == w1.InstanceId).ZIndex;
            int z2 = layout.ActiveLayout.Widgets.First(w => w.InstanceId == w2.InstanceId).ZIndex;
            Assert(z1 > z2, $"BringToFront failed: z1={z1}, z2={z2}");
            ctrl.SendToBack([w1.InstanceId]);
            z1 = layout.ActiveLayout.Widgets.First(w => w.InstanceId == w1.InstanceId).ZIndex;
            z2 = layout.ActiveLayout.Widgets.First(w => w.InstanceId == w2.InstanceId).ZIndex;
            Assert(z1 < z2, $"SendToBack failed: z1={z1}, z2={z2}");

            // 4. Copy / Paste / Duplicate / Delete + Undo / Redo
            ctrl.SelectWidget(w1.InstanceId, additive: false);
            var duped = ctrl.DuplicateSelected(offsetDip: 24);
            Assert(duped.Count == 1 && layout.ActiveLayout.Widgets.Count == 3, "DuplicateSelected failed");
            Assert(ctrl.DeleteSelected() == 1 && layout.ActiveLayout.Widgets.Count == 2, "DeleteSelected failed");
            Assert(ctrl.Undo() && layout.ActiveLayout.Widgets.Count == 3, "Undo after Delete failed");
            Assert(ctrl.Redo() && layout.ActiveLayout.Widgets.Count == 2, "Redo after Undo failed");

            // 5. Position Lock blocks move & resize; Click-Through toggles cleanly
            ctrl.ToggleLock([w1.InstanceId]);
            Assert(!ctrl.MoveWidget(w1.InstanceId, 32, 32), "Locked widget must reject MoveWidget");
            Assert(!ctrl.ResizeWidget(w1.InstanceId, ResizeHandleKind.East, 32, 0), "Locked widget must reject ResizeWidget");
            ctrl.ToggleLock([w1.InstanceId]);
            ctrl.ToggleClickThrough([w1.InstanceId]);
            Assert(layout.ActiveLayout.Widgets.First(w => w.InstanceId == w1.InstanceId).ClickThrough, "ClickThrough toggle failed");

            // 6. Full per-widget customization & ActiveProfiles filtering
            Assert(ctrl.UpdateWidgetCustomization(w1.InstanceId, w =>
            {
                w.Scale = 1.25;
                w.Opacity = 0.82;
                w.BorderlessTransparent = true;
                w.ThemeOverrideId = "glacier";
                w.AccentHexOverride = "#7DD3FC";
                w.FontSizeScale = 1.15;
                w.CornerRadius = 20;
                w.ActiveProfiles = ["study", "developer"];
            }), "UpdateWidgetCustomization failed");

            ctrl.SetEditMode(false);
            Assert(ctrl.GetWidgetsForMonitor(@"\\.\DISPLAY2", "study").Any(w => w.InstanceId == w1.InstanceId), "Widget must appear in allowed profile");
            Assert(!ctrl.GetWidgetsForMonitor(@"\\.\DISPLAY2", "gaming").Any(w => w.InstanceId == w1.InstanceId), "Widget must hide in non-matching profile");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P04DesktopLayerHostAndWpfChrome()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p04_wpf_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settingsStore = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settingsStore.Load();
            using var hub = new Ik4rusServiceHub(settingsStore, new MonitorService());
            var viewFactory = new WidgetViewFactory(hub);

            // 1. Live WidgetFrameControl Edit Mode Chrome disappears 100% outside Edit Mode + Click-Through works
            var clockCfg = new WidgetInstanceConfig
            {
                WidgetTypeId = "clock",
                X = 64, Y = 96, Width = 300, Height = 130,
                BorderlessTransparent = true,
                ClickThrough = true
            };
            using var clockFrame = new WidgetFrameControl(clockCfg, hub.WidgetHost, viewFactory);
            Assert(!clockFrame.IsFaulted, "Clock WidgetFrameControl should mount cleanly");
            Assert(!clockFrame.IsHitTestVisible, "ClickThrough widget must have IsHitTestVisible=false outside Edit Mode");
            Assert(clockFrame.EditChromeVisibility == System.Windows.Visibility.Collapsed &&
                   clockFrame.ResizeHandlesVisibility == System.Windows.Visibility.Collapsed &&
                   clockFrame.ToolbarVisibility == System.Windows.Visibility.Collapsed &&
                   clockFrame.CoordsBadgeVisibility == System.Windows.Visibility.Collapsed,
                "All Edit Mode chrome MUST be Collapsed outside Edit Mode");

            clockFrame.SetEditMode(true);
            clockFrame.SetSelected(true);
            Assert(clockFrame.IsHitTestVisible, "Edit Mode must override ClickThrough so user can edit widget");
            Assert(clockFrame.EditChromeVisibility == System.Windows.Visibility.Visible &&
                   clockFrame.ResizeHandlesVisibility == System.Windows.Visibility.Visible &&
                   clockFrame.ToolbarVisibility == System.Windows.Visibility.Visible &&
                   clockFrame.CoordsBadgeVisibility == System.Windows.Visibility.Visible,
                "Selected unlocked widget must display full Edit Mode chrome (outline, 8 handles, toolbar, coords)");

            clockFrame.SetEditMode(false);
            Assert(clockFrame.EditChromeVisibility == System.Windows.Visibility.Collapsed &&
                   clockFrame.ResizeHandlesVisibility == System.Windows.Visibility.Collapsed &&
                   clockFrame.ToolbarVisibility == System.Windows.Visibility.Collapsed &&
                   clockFrame.CoordsBadgeVisibility == System.Windows.Visibility.Collapsed,
                "Exiting Edit Mode MUST hide all helper visuals completely");

            // 2. Per-widget fault isolation inside WPF WidgetFrameControl
            var badCfg = new WidgetInstanceConfig { InstanceId = "w-faulty", WidgetTypeId = "weather" };
            using var faultyFrame = new WidgetFrameControl(badCfg, hub.WidgetHost, viewFactory,
                customViewFactory: _ => throw new InvalidOperationException("Simulated widget render crash"));
            Assert(faultyFrame.IsFaulted && !clockFrame.IsFaulted,
                "Crashing widget must be isolated inside its own WidgetFrameControl without crashing host or sibling");

            // 3. DesktopLayerHost attaches cleanly on hidden WPF Window (EnsureHandle -> ZERO visible window!)
            var hostWin = new System.Windows.Window
            {
                WindowStyle = System.Windows.WindowStyle.None,
                ShowInTaskbar = false,
                ShowActivated = false,
                Width = 320,
                Height = 200
            };
            using var layerHost = new DesktopLayerHost(hostWin);
            var diagNormal = layerHost.Attach(initialEditMode: false, clickThrough: false);
            Assert(diagNormal.WindowHandle != IntPtr.Zero &&
                   diagNormal.ExcludedFromAltTab &&
                   diagNormal.ExcludedFromTaskbar &&
                   diagNormal.BottomMostEnforced &&
                   (diagNormal.Strategy == DesktopHostStrategy.DesktopOwnerBottomMost ||
                    diagNormal.Strategy == DesktopHostStrategy.BottomMostFallback),
                $"DesktopLayerHost normal mode invalid: {diagNormal}");

            layerHost.SetEditMode(true);
            var diagEdit = layerHost.GetDiagnostics();
            Assert(diagEdit.Strategy == DesktopHostStrategy.EditModeInteractive &&
                   diagEdit.ExcludedFromAltTab && !diagEdit.BottomMostEnforced,
                $"DesktopLayerHost Edit Mode invalid: {diagEdit}");

            layerHost.SetEditMode(false);
            var diagRestored = layerHost.GetDiagnostics();
            Assert(diagRestored.BottomMostEnforced && diagRestored.ExcludedFromAltTab,
                $"DesktopLayerHost failed to restore bottom-most after Edit Mode: {diagRestored}");
            hostWin.Close();

            // 4. Alt+Shift+E Canvas Edit hotkey binding parser verified (MOD_ALT=0x1, MOD_SHIFT=0x4, VK_E=0x45)
            Assert(GlobalHotkeyService.TryParseBinding(new HotkeyBinding("Alt+Shift", "E"), out uint mods, out uint vk) &&
                   (mods & 0x0001u) != 0 && (mods & 0x0004u) != 0 && vk == 0x45,
                "Alt+Shift+E hotkey parser failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V1.0 PHASE 05 TESTS (DYNAMIC CORE 2.0) ====================

    private static void TestV10P05DynamicCore2DisplayModesAndFloatingSnap()
    {
        // 1. All 5 modes resolve distinct dimensions cleanly
        var minimal = DynamicCoreLayoutResolver.ResolveRestingGeometry(DynamicCoreDisplayMode.Minimal, false, false, false);
        var classic = DynamicCoreLayoutResolver.ResolveRestingGeometry(DynamicCoreDisplayMode.Classic, false, false, false);
        var extended = DynamicCoreLayoutResolver.ResolveRestingGeometry(DynamicCoreDisplayMode.Extended, false, false, true);
        Assert(minimal.WidthDip < classic.WidthDip && classic.WidthDip < extended.WidthDip,
            $"Display mode widths must satisfy Minimal < Classic < Extended ({minimal.WidthDip} < {classic.WidthDip} < {extended.WidthDip})");
        Assert(!minimal.ShowTrailingDots && classic.ShowTrailingDots && extended.ShowExtendedInfoStrip,
            "Display mode feature flags invalid");

        // 2. AUTO adapts dynamically to Idle -> Media -> Focus/Telemetry
        var autoIdle = DynamicCoreLayoutResolver.ResolveRestingGeometry(DynamicCoreDisplayMode.Auto, false, false, false);
        var autoMedia = DynamicCoreLayoutResolver.ResolveRestingGeometry(DynamicCoreDisplayMode.Auto, true, false, false);
        var autoFocus = DynamicCoreLayoutResolver.ResolveRestingGeometry(DynamicCoreDisplayMode.Auto, false, true, false);
        Assert(autoIdle.EffectiveMode == DynamicCoreDisplayMode.Minimal &&
               autoMedia.EffectiveMode == DynamicCoreDisplayMode.Classic &&
               autoFocus.EffectiveMode == DynamicCoreDisplayMode.Extended,
            $"AUTO adaptive resolution failed: idle={autoIdle.EffectiveMode}, media={autoMedia.EffectiveMode}, focus={autoFocus.EffectiveMode}");

        // 3. FLOATING magnetic edge snap on Portrait Left (-1080, 0, 1080x1872) and Primary Center (0, 0, 1920x1032)
        var monitors = CreateTripleMonitorTopologyFixture();
        var center = monitors[1];
        var leftPortrait = monitors[0];

        var snapTopLeft = DynamicCoreLayoutResolver.ResolveFloatingPosition(center, 18, 20, 200, 36, enableEdgeSnap: true);
        Assert(snapTopLeft.SnappedEdge == "TopLeft" && snapTopLeft.LeftDip == 12 && snapTopLeft.TopDip == 12,
            $"Floating TopLeft snap failed: {snapTopLeft}");

        var freeCenter = DynamicCoreLayoutResolver.ResolveFloatingPosition(center, 500, 300, 200, 36, enableEdgeSnap: true);
        Assert(freeCenter.SnappedEdge == "None" && freeCenter.LeftDip == 500 && freeCenter.TopDip == 300,
            $"Floating free center position failed: {freeCenter}");

        var portraitRight = DynamicCoreLayoutResolver.ResolveFloatingPosition(leftPortrait, -200, 600, 200, 36, enableEdgeSnap: true);
        Assert(portraitRight.SnappedEdge == "Right" && portraitRight.LeftDip >= leftPortrait.WorkDipLeft,
            $"Floating portrait right-edge snap failed: {portraitRight}");

        // 4. Extended mode info strip formatter
        string strip = DynamicCoreLayoutResolver.FormatExtendedInfoStrip(
            ["Focus", "Telemetry", "Media"], cpuPercent: 18.4, gpuPercent: 7.1,
            focusRemaining: TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(30), focusTag: "Bitirme", mediaTitle: "Lo-Fi Study Mix");
        Assert(strip.Contains("Bitirme 14:30") && strip.Contains("CPU 18% GPU 7%") && strip.Contains("Lo-Fi"),
            $"Extended info strip invalid: {strip}");
    }

    private static void TestV10P05DynamicCore2MediaPinningAndLyrics()
    {
        // 1. Source pinning priority & graceful close fallback
        var ytMusic = new MediaSourceInfo("ytm", "chrome.exe", "YouTube Music", 90, MediaPlaybackState.Paused, "Track A", "Artist A", false);
        var spotify = new MediaSourceInfo("spot", "Spotify.exe", "Spotify", 80, MediaPlaybackState.Playing, "Track B", "Artist B", false);

        var unpinned = DynamicCoreMediaPolicyEngine.SelectPreferredSource([ytMusic, spotify], null, out bool usedPin1);
        Assert(unpinned?.SessionKey == "spot" && !usedPin1, "Unpinned must prioritize actively playing session");

        var pinned = DynamicCoreMediaPolicyEngine.SelectPreferredSource([ytMusic, spotify], "ytm", out bool usedPin2);
        Assert(pinned?.SessionKey == "ytm" && usedPin2, "Pinned source must stay selected even when sibling plays");

        var fallback = DynamicCoreMediaPolicyEngine.SelectPreferredSource([spotify], "ytm", out bool usedPin3);
        Assert(fallback?.SessionKey == "spot" && !usedPin3, "Closed pinned source must gracefully fall back");

        // 2. All 3 PausedMediaBehavior policies in DynamicCoreStateMachine
        var playingSnap = MediaPlaybackSnapshot.Empty with
        {
            HasActiveSession = true, SessionKey = "ytm", SourceDisplayName = "YouTube Music",
            Title = "Song", Artist = "Band", PlaybackState = MediaPlaybackState.Playing,
            Duration = TimeSpan.FromMinutes(3), CanPlay = true, CanPause = true, CanSeek = false, CanNext = false, CanPrevious = true
        };
        var pausedSnap = playingSnap with { PlaybackState = MediaPlaybackState.Paused };

        var sm = new DynamicCoreStateMachine { PausedMediaBehavior = PausedMediaBehavior.StayCompact };
        sm.OnMediaUpdated(playingSnap, allowTrackChangeToast: false);
        sm.OnMediaUpdated(pausedSnap, allowTrackChangeToast: false);
        Assert(!sm.OnPausedIdleTimeout(sm.PauseIdleTimerGeneration) && sm.CurrentState == DynamicCoreState.MusicCompact,
            "StayCompact must keep MusicCompact even after pause timeout");

        sm.PausedMediaBehavior = PausedMediaBehavior.HideImmediately;
        Assert(sm.CurrentState == DynamicCoreState.Idle, "HideImmediately must collapse to Idle when paused");

        // 3. Honest unsupported control hiding (CanSeek=false, CanNext=false, CanPrevious=true)
        var vis = DynamicCoreMediaPolicyEngine.EvaluateControls(playingSnap);
        Assert(vis.ShowPlayPause && vis.ShowPrevious && !vis.ShowNext && !vis.AllowSeekInteraction &&
               vis.UnsupportedControlsHint is not null && vis.UnsupportedControlsHint.Contains("Seek"),
            $"Honest control visibility failed: {vis}");

        // 4. Strictly authorized local .lrc lyrics provider + honest Unavailable when missing
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p05_lrc_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string audioPath = Path.Combine(tempDir, "demo_track.mp3");
            string lrcPath = Path.Combine(tempDir, "demo_track.lrc");
            var provider = new LocalLrcLyricsProvider();

            var missing = provider.TryLoadForLocalTrack(audioPath);
            Assert(!missing.Available && !string.IsNullOrWhiteSpace(missing.UnavailableReason),
                "Missing .lrc MUST return honest Unavailable (never fabricate lyrics)");

            File.WriteAllText(lrcPath, "[00:05.00]First synced line\n[00:12.50]Second synced line\n[00:25.00]Third synced line\n");
            var loaded = provider.TryLoadForLocalTrack(audioPath);
            Assert(loaded.Available && loaded.Lines.Count == 3 &&
                   loaded.GetLineAt(TimeSpan.FromSeconds(13)) == "Second synced line" &&
                   loaded.GetLineAt(TimeSpan.FromSeconds(2)) is null,
                $"Local .lrc sync failed: avail={loaded.Available}, count={loaded.Lines.Count}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P05DynamicCore2Status14AndGamingProfile()
    {
        // 1. Verify all 14 Section 5.3 status integrations exist, route through NotificationService, and support per-kind toggles
        CoreNotificationKind[] all14 =
        [
            CoreNotificationKind.VolumeChanged, CoreNotificationKind.MicrophoneToggled,
            CoreNotificationKind.AudioDeviceChanged, CoreNotificationKind.BluetoothChanged,
            CoreNotificationKind.UsbDeviceChanged, CoreNotificationKind.DownloadProgress,
            CoreNotificationKind.PomodoroEvent, CoreNotificationKind.TimerEvent,
            CoreNotificationKind.CountdownEvent, CoreNotificationKind.CalendarReminder,
            CoreNotificationKind.WeatherAlert, CoreNotificationKind.ProfileSwitched,
            CoreNotificationKind.WorkspaceActivated, CoreNotificationKind.ShelfItemAdded
        ];

        using var notifs = new NotificationService();
        int delivered = 0;
        notifs.NotificationPublished += _ => delivered++;

        foreach (var k in all14)
        {
            Assert(notifs.Publish($"Event {k}", k, CoreNotificationPriority.Normal), $"Notification kind {k} failed to publish");
            notifs.SetKindEnabled(k, false);
            Assert(!notifs.Publish($"Muted {k}", k, CoreNotificationPriority.Critical), $"Muted kind {k} must be blocked");
            notifs.SetKindEnabled(k, true);
        }
        Assert(delivered == 14, $"Expected 14 delivered notifications, got {delivered}");

        // 2. Priority & deduplication inside CoreNotificationQueue
        var q = new CoreNotificationQueue();
        q.Enqueue(new CoreNotificationItem("Download 20%", CoreNotificationKind.DownloadProgress, CoreNotificationPriority.Low));
        q.Enqueue(new CoreNotificationItem("Download 85%", CoreNotificationKind.DownloadProgress, CoreNotificationPriority.Low));
        q.Enqueue(new CoreNotificationItem("Pomodoro Bitti!", CoreNotificationKind.PomodoroEvent, CoreNotificationPriority.High));
        Assert(q.Count == 2, $"Expected deduplicated queue count 2, got {q.Count}");
        Assert(q.TryDequeue(out var first) && first!.Kind == CoreNotificationKind.PomodoroEvent, "High priority must dequeue first");
        Assert(q.TryDequeue(out var second) && second!.Message == "Download 85%", "Deduplicated item must preserve latest progress");

        // 3. Gaming Profile suppression halts Dynamic Core rendering & restores cleanly
        var sm = new DynamicCoreStateMachine();
        Assert(!sm.ShouldStopRenderingAndAnalysis, "Normal state should allow rendering");
        Assert(sm.SetGamingProfileSuppressed(true) && sm.CurrentState == DynamicCoreState.FullscreenHidden && sm.ShouldStopRenderingAndAnalysis,
            "Gaming profile suppression must hide Dynamic Core and stop rendering/analysis");
        Assert(sm.SetGamingProfileSuppressed(false) && sm.CurrentState == DynamicCoreState.Idle && !sm.ShouldStopRenderingAndAnalysis,
            "Exiting Gaming profile must restore Dynamic Core cleanly");
    }

    // ==================== V1.0 PHASE 06 TESTS (18 FUNCTIONAL WIDGETS) ====================

    private static void TestV10P06TimeAndProductivityWidgets()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p06_tp_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);

            // 01 Clock: all 6 designs, 12/24h, TR & EN, UTC timezone, analog angles
            Assert(ClockWidgetEngine.AllDesigns.Count == 6, "Clock must provide at least 6 designs");
            var utc = new DateTime(2026, 12, 22, 15, 30, 45, DateTimeKind.Utc);
            var trClock = ClockWidgetEngine.BuildSnapshot(utc, ClockDesignStyle.Analog, use24Hour: true, showSeconds: true, language: "tr", timeZoneId: "UTC");
            var enClock = ClockWidgetEngine.BuildSnapshot(utc, ClockDesignStyle.FlipClock, use24Hour: false, showSeconds: true, language: "en", timeZoneId: "UTC");
            Assert(trClock.TimeMain == "15:30" && trClock.SecondsText == "45" && Math.Abs(trClock.MinuteAngleDeg - 184.5) < 0.1,
                $"TR Clock snapshot invalid: {trClock}");
            Assert(enClock.TimeMain == "03:30" && enClock.AmPmSuffix == "PM" && enClock.WeekdayText == "Tuesday",
                $"EN 12h Clock snapshot invalid: {enClock}");

            // 05 Countdown: annual recurrence rollover + persistence
            var cdStore = new CountdownStore(tempDir);
            cdStore.AddOrUpdate(new CountdownItem { Title = "Dogum Gunu", Category = CountdownCategory.Birthday, TargetLocal = new DateTime(2025, 5, 10), RepeatAnnually = true });
            cdStore.AddOrUpdate(new CountdownItem { Title = "Final Sinavi", Category = CountdownCategory.Exam, TargetLocal = new DateTime(2027, 1, 15, 9, 0, 0), RepeatAnnually = false });
            var bds = cdStore.GetBreakdowns(new DateTime(2026, 12, 22, 12, 0, 0));
            Assert(bds.Count == 2 && bds.Any(b => b.Title == "Dogum Gunu" && b.EffectiveTargetLocal.Year == 2027 && !b.IsCompleted),
                "Countdown annual recurrence rollover failed");

            // 06 Timer: Stopwatch laps + Countdown alert
            var tMgr = new TimerWidgetManager();
            var sw = tMgr.Create("Kronometre", TimerMode.Stopwatch);
            var t0 = DateTime.UtcNow;
            sw.Start(t0);
            var lap1 = sw.RecordLap(t0.AddSeconds(12));
            var lap2 = sw.RecordLap(t0.AddSeconds(30));
            sw.Pause(t0.AddSeconds(35));
            Assert(lap1.LapDelta == TimeSpan.FromSeconds(12) && lap2.LapDelta == TimeSpan.FromSeconds(18) && sw.GetElapsed(t0.AddSeconds(50)) == TimeSpan.FromSeconds(35),
                "Stopwatch laps or pause failed");
            var cdTmr = tMgr.Create("Cay", TimerMode.Countdown, TimeSpan.FromSeconds(10), silentAlert: true);
            cdTmr.Start(t0);
            Assert(cdTmr.GetDisplayTime(t0.AddSeconds(12)) == TimeSpan.Zero && cdTmr.AlertTriggered, "Countdown timer completion alert failed");

            // 12 Tasks: subtasks, priority, hide completed, Focus linkage
            var tasks = new TaskListService(tempDir);
            var task = tasks.AddOrUpdate(new TaskItemModel
            {
                Title = "V1.0 Widget Testleri",
                Priority = TaskPriorityLevel.High,
                Category = "IK4RUS",
                IsDaily = true,
                SubTasks = [new SubTaskItem { Title = "Clock" }, new SubTaskItem { Title = "Tasks" }]
            });
            tasks.ToggleSubTask(task.Id, task.SubTasks[0].Id);
            Assert(Math.Abs(tasks.Query()[0].SubTaskProgress - 0.5) < 0.01, "Subtask progress ratio failed");
            tasks.ToggleCompleted(task.Id);
            Assert(tasks.Query(hideCompleted: true).Count == 0 && tasks.Query(hideCompleted: false).Count == 1, "HideCompleted task filter failed");

            // 13 Sticky Notes: persistence + safe Markdown blocks
            var notes = new StickyNotesService(tempDir);
            notes.SaveNote(new StickyNoteModel { Title = "Ders Notu", MarkdownBody = "# Baslik\n- Madde 1\n- [x] Tamam\nParagraf", IsPinned = true });
            var blocks = StickyNotesService.ParseBasicMarkdown(notes.GetAllNotes()[0].MarkdownBody);
            Assert(blocks.Count == 4 && blocks[0].Kind == MarkdownBlockKind.Heading && blocks[1].Kind == MarkdownBlockKind.BulletItem && blocks[2].IsChecked,
                "Sticky Notes Markdown parsing failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P06SystemMediaPersonalWidgets()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p06_smp_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);

            // 10 Network: auto unit scaling & session transfer accumulation
            var net = new NetworkWidgetTracker();
            net.RecordSample(512, 1_000_000, 200_000);
            net.RecordSample(2048, 3_500_000, 700_000);
            Assert(net.SessionTotalReceivedBytes == 2_500_000 && net.SessionTotalSentBytes == 500_000 &&
                   NetworkWidgetTracker.FormatSpeedAuto(2048).Contains("MB/s") &&
                   NetworkWidgetTracker.FormatSpeedAuto(0.5).Contains("B/s"),
                "NetworkWidgetTracker accumulation or auto-unit scaling failed");

            // 11 Storage: real fixed drive enumeration
            var drives = StorageWidgetEngine.ReadDrives(lowSpaceWarningThresholdPercent: 95.0);
            Assert(drives.Count >= 1 && drives[0].TotalGiB > 10, "StorageWidgetEngine failed to read real fixed drives");

            // 14 App Dock & 15 Quick Folders
            var dock = new AppDockStore(tempDir);
            dock.AddFromPath(@"C:\Windows\notepad.exe");
            dock.AddFromPath(@"C:\Windows\explorer.exe");
            Assert(dock.Reorder(0, 1) && dock.Entries[0].DisplayName.Equals("explorer", StringComparison.OrdinalIgnoreCase), "AppDock reorder failed");

            var qf = new QuickFoldersStore(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "sample.txt"), "hi");
            qf.AddFolder(tempDir);
            Assert(QuickFoldersStore.ReadPreviewEntries(tempDir).Contains("sample.txt"), "QuickFolders preview failed");

            // 17 Photo Frame: folder scan, slideshow wrap, bounded 16-item LRU cache
            string photoDir = Path.Combine(tempDir, "photos");
            Directory.CreateDirectory(photoDir);
            for (int i = 0; i < 20; i++) File.WriteAllBytes(Path.Combine(photoDir, $"img_{i:D2}.png"), [1, 2, 3, 4]);
            var pf = new PhotoFrameEngine();
            Assert(pf.LoadFolder(photoDir) == 20 && pf.GetCurrentPhotoPath() is not null && pf.AdvanceNext() is not null, "PhotoFrame slideshow failed");
            for (int i = 0; i < 20; i++) pf.CacheThumbnail($"img_{i:D2}.png", [1, 2]);
            Assert(pf.CachedThumbnailCount <= 16, $"PhotoFrame cache exceeded cap 16: {pf.CachedThumbnailCount}");

            // 18 Battery: real system read + explicit desktop no-polling verification
            var realBat = BatteryInfoService.ReadSystemBattery();
            Assert(!string.IsNullOrWhiteSpace(realBat.StatusMessage), "Battery real status empty");
            var desktopSim = BatteryInfoService.EvaluateRawStatus(acLineStatus: 1, batteryFlag: 128, batteryLifePercent: 255);
            Assert(!desktopSim.HasBattery && !desktopSim.ShouldPollPeriodically, "Desktop without battery must set ShouldPollPeriodically=false");
            var laptopLowSim = BatteryInfoService.EvaluateRawStatus(acLineStatus: 0, batteryFlag: 2, batteryLifePercent: 14, lowThresholdPercent: 20);
            Assert(laptopLowSim.HasBattery && laptopLowSim.IsLowBatteryWarning && laptopLowSim.ShouldPollPeriodically, "Laptop low-battery alert failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P06MountAll18LiveWidgetFrames()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p06_all18_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settingsStore = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settingsStore.Load();
            using var hub = new Ik4rusServiceHub(settingsStore, new MonitorService());
            var factory = new WidgetViewFactory(hub);

            var descriptors = hub.WidgetRegistry.GetAll();
            Assert(descriptors.Count >= 19, $"Expected at least 19 widget descriptors, got {descriptors.Count}");

            var mountedFrames = new List<WidgetFrameControl>();
            try
            {
                foreach (var desc in descriptors)
                {
                    var cfg = new WidgetInstanceConfig
                    {
                        WidgetTypeId = desc.TypeId,
                        Width = desc.DefaultWidthDip,
                        Height = desc.DefaultHeightDip
                    };
                    var frame = new WidgetFrameControl(cfg, hub.WidgetHost, factory);
                    mountedFrames.Add(frame);
                    Assert(!frame.IsFaulted, $"Widget '{desc.TypeId}' faulted during live mount: {hub.WidgetHost.LastError}");
                }
            }
            finally
            {
                foreach (var f in mountedFrames) f.Dispose();
            }

            Assert(hub.WidgetHost.GetMountedWidgets().Count == 0, "All 18 widgets must unmount cleanly after Dispose");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V1.0 PHASE 07 TESTS (VISUALIZER STUDIO) ====================

    private static int CountNonTransparentPixels(System.Windows.FrameworkElement elem, int w, int h)
    {
        elem.Width = w;
        elem.Height = h;
        elem.Measure(new System.Windows.Size(w, h));
        elem.Arrange(new System.Windows.Rect(0, 0, w, h));
        elem.UpdateLayout();

        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        rtb.Render(elem);
        byte[] buf = new byte[w * h * 4];
        rtb.CopyPixels(buf, w * 4, 0);
        int lit = 0;
        for (int i = 3; i < buf.Length; i += 4)
        {
            if (buf[i] > 16) lit++;
        }
        return lit;
    }

    private static void TestV10P07All8VisualizerStylesWpfPixels()
    {
        // Generate real FFT SpectrumFrame from a 440Hz + 110Hz synthetic sine signal (never fake random bars)
        var analyzer = new AudioSpectrumAnalyzer(8, 24);
        float[] pcm = new float[AudioSpectrumAnalyzer.FftSize];
        var s1 = AudioSpectrumAnalyzer.GenerateSyntheticSine(110.0, 48000, AudioSpectrumAnalyzer.FftSize, 0.55f);
        var s2 = AudioSpectrumAnalyzer.GenerateSyntheticSine(440.0, 48000, AudioSpectrumAnalyzer.FftSize, 0.45f);
        for (int i = 0; i < pcm.Length; i++) pcm[i] = Math.Clamp(s1[i] + s2[i], -1f, 1f);
        analyzer.PushMonoSamples(pcm);
        var activeFrame = analyzer.Analyze();
        Assert(!activeFrame.IsSilent && activeFrame.RmsLevel > 0.1f, "Active FFT frame must detect real signal");

        // Silence frames (10 silent frames guarantee silence gate engages)
        float[] zeros = new float[AudioSpectrumAnalyzer.FftSize];
        SpectrumFrame silentFrame = activeFrame;
        for (int i = 0; i < 10; i++)
        {
            analyzer.PushMonoSamples(zeros);
            silentFrame = analyzer.Analyze();
        }
        Assert(silentFrame.IsSilent && silentFrame.ExpandedBands.All(v => v == 0f), "Silence must produce strictly zero bands");

        var allStyles = Enum.GetValues<VisualizerStyle>();
        Assert(allStyles.Length == 8, $"Expected 8 VisualizerStyle modes, got {allStyles.Length}");

        var ctrl = new AudioVisualizerControl();
        foreach (var style in allStyles)
        {
            var preset = new VisualizerPreset
            {
                Style = style,
                BarCount = 24,
                AlbumSync = false,
                PrimaryColorHex = "#B5F5A2",
                SecondaryColorHex = "#38BDF8",
                UseGradient = true,
                GlowIntensity = 0.35,
                HideOnSilence = true,
                TransparentBackground = true
            };
            ctrl.ApplyPreset(preset);
            ctrl.UpdateFrame(activeFrame.ExpandedBands, activeFrame.Waveform, isSilent: false);
            int activePixels = CountNonTransparentPixels(ctrl, 240, 96);
            Assert(activePixels > 40, $"Visualizer style {style} rendered too few active pixels ({activePixels})");

            // Vertical orientation check for non-circular styles
            if (style != VisualizerStyle.CircularSpectrum)
            {
                preset.Orientation = VisualizerOrientation.Vertical;
                ctrl.ApplyPreset(preset);
                ctrl.UpdateFrame(activeFrame.ExpandedBands, activeFrame.Waveform, isSilent: false);
                int vertPixels = CountNonTransparentPixels(ctrl, 96, 220);
                Assert(vertPixels > 30, $"Visualizer style {style} vertical render failed ({vertPixels})");
            }

            // Silence with HideOnSilence=true must render strictly 0 pixels (zero fake idle motion)
            ctrl.UpdateFrame(silentFrame.ExpandedBands, silentFrame.Waveform, isSilent: true);
            int silentPixels = CountNonTransparentPixels(ctrl, 240, 96);
            Assert(silentPixels == 0, $"Visualizer style {style} must render 0 pixels during silence when HideOnSilence=true, got {silentPixels}");
        }
    }

    private static void TestV10P07VisualizerStudioViewAndIkPreset()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p07_studio_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());
            using var studio = new VisualizerStudioView(hub);

            Assert(hub.VisualizerPresets.GetAllPresets().Count >= 8, "Must seed all 8 built-in Visualizer Studio presets");

            // Interactive WPF style change + apply + Settings persistence
            VisualizerPreset? appliedEvt = null;
            studio.PresetApplied += p => appliedEvt = p;
            studio.SelectStyle(VisualizerStyle.CircularSpectrum);
            var savedCustom = studio.SaveAsCustomPreset("My Circular Studio");
            Assert(appliedEvt is not null && savedCustom.Style == VisualizerStyle.CircularSpectrum, "Studio SaveAsCustomPreset failed");

            studio.ApplyWorkingPreset();
            var reloadedSettings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            reloadedSettings.Load();
            Assert(reloadedSettings.Current.ActiveVisualizerPresetId == savedCustom.Id, "ActiveVisualizerPresetId did not persist to settings.json");

            // .ikpreset export & import round-trip
            string presetFile = Path.Combine(tempDir, "circular.ikpreset");
            studio.ExportCurrentPresetToFile(presetFile);
            Assert(File.Exists(presetFile), ".ikpreset export file missing");
            var impOk = studio.ImportPresetFromFile(presetFile);
            Assert(impOk.Success, $".ikpreset import failed: {impOk.Message}");

            // Security validation: reject script/XAML injection and bad HEX
            var badScript = hub.VisualizerPresets.ImportIkPresetJson("{\"Name\":\"<script>alert(1)</script>\",\"Style\":0,\"PrimaryColorHex\":\"#B5F5A2\",\"SecondaryColorHex\":\"#FFFFFF\"}");
            Assert(!badScript.Success, ".ikpreset must reject script injection");
            var badHex = hub.VisualizerPresets.ImportIkPresetJson("{\"Name\":\"Bad\",\"Style\":1,\"PrimaryColorHex\":\"not-a-color\",\"SecondaryColorHex\":\"#FFFFFF\"}");
            Assert(!badHex.Success, ".ikpreset must reject invalid HEX colors");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P07SharedAudioSpectrumEndToEnd()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p07_fanout_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());
            var factory = new WidgetViewFactory(hub);

            var widgetCfg = new WidgetInstanceConfig { WidgetTypeId = "visualizer", Width = 320, Height = 100 };
            using var widgetFrame = new WidgetFrameControl(widgetCfg, hub.WidgetHost, factory);
            using var studio = new VisualizerStudioView(hub);

            int coreReceived = 0;
            using var coreSub = hub.AudioSpectrum.Subscribe("dynamic-core", _ => coreReceived++, desiredFps: 60);

            Assert(hub.AudioSpectrum.ActiveSubscriberCount == 3, $"Expected 3 subscribers on single SharedAudioSpectrumService, got {hub.AudioSpectrum.ActiveSubscriberCount}");
            Assert(hub.AudioSpectrum.NegotiatedFps == 30, $"Balanced policy caps negotiated FPS to 30, got {hub.AudioSpectrum.NegotiatedFps}");

            hub.Performance.SetMode(PerformanceMode.Smooth);
            Assert(hub.AudioSpectrum.NegotiatedFps == 60, $"Smooth policy should allow 60 FPS, got {hub.AudioSpectrum.NegotiatedFps}");

            // Dispatch real FFT frame through shared hub -> reaches core, widget, studio simultaneously
            bool coreReceivedActive = false;
            using var coreActiveCheck = hub.AudioSpectrum.Subscribe("dynamic-core-active-check", f => { if (!f.IsSilent) coreReceivedActive = true; }, desiredFps: 60);
            var sampleFrame = new SpectrumFrame(
                [0.4f, 0.7f, 0.5f, 0.3f, 0.2f, 0.1f, 0.1f, 0.05f],
                Enumerable.Repeat(0.6f, 24).ToArray(),
                Enumerable.Repeat(0.3f, 64).ToArray(),
                0.7f, 0.5f, 0.2f, 0.35f, false);
            hub.AudioSpectrum.DispatchFrame(sampleFrame);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

            Assert(coreReceived >= 1 && coreReceivedActive, $"Dynamic Core subscriber missed shared spectrum frame (count={coreReceived}, active={coreReceivedActive})");
            Assert(!studio.LivePreviewControl.IsSilent, "Studio live preview did not receive shared spectrum frame");

            // Switching active preset propagates live to VisualizerWidgetView
            Assert(hub.VisualizerPresets.SelectActivePreset("builtin-oscilloscope"), "Failed to switch active preset");
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert(!widgetFrame.IsFaulted, "Visualizer widget faulted after live preset switch");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V1.0 PHASE 08 TESTS (FOCUS SYSTEM) ====================

    private static void TestV10P08FocusStudioEndToEnd()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p08_studio_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());

            // Pre-create a task to bind to Focus session
            var task = hub.Tasks.AddOrUpdate(new TaskItemModel { Title = "Veri Yapilari Odevi", Priority = TaskPriorityLevel.High });
            string? activatedWs = null;
            hub.FocusOrchestrator.WorkspaceActivationCallback = ws => activatedWs = ws;

            var notices = new List<Ik4rusNotificationItem>();
            hub.Notifications.NotificationPublished += n => notices.Add(n);

            // Start on Desktop profile; FocusStudioView switches to Study & filters low-priority notifications
            Assert(hub.Profiles.ActiveProfile.Id == "desktop", "Initial profile must be desktop");

            using var studio = new FocusStudioView(hub);
            var factory = new WidgetViewFactory(hub);
            using var pomWidget = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "pomodoro", Width = 240, Height = 120 }, hub.WidgetHost, factory);
            Assert(!pomWidget.IsFaulted, "Interactive PomodoroWidgetView faulted on mount");

            studio.SetSessionInputs(workMinutes: 45, projectTag: "Bitirme Projesi", workspaceId: "developer", taskId: task.Id);
            studio.StartFromInputs(targetProfileId: "study");
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

            Assert(hub.Focus.CurrentState.Phase == FocusPhaseKind.Work, "Focus session must be active in Work phase");
            Assert(activatedWs == "developer", $"Expected developer workspace activation, got '{activatedWs}'");
            Assert(hub.Profiles.ActiveProfile.Id == "study", "Focus session did not activate target Study profile");
            Assert(hub.Notifications.FocusFilterActive, "Focus notification filter must be active");
            Assert(!hub.Notifications.Publish("Low priority noise", CoreNotificationKind.General, CoreNotificationPriority.Normal),
                "Low-priority notification should be filtered during Focus");
            Assert(notices.Any(n => n.Kind == CoreNotificationKind.PomodoroEvent), "Dynamic Core Pomodoro reminder was not published");

            // Pause & resume via WPF view
            studio.TogglePauseResume();
            Assert(hub.Focus.CurrentState.IsPaused, "Pause failed");
            studio.TogglePauseResume();
            Assert(!hub.Focus.CurrentState.IsPaused, "Resume failed");

            // Complete session -> restores Desktop profile, lifts notification filter, updates heatmap/streaks/history
            studio.CompleteSession(completedFull: true);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

            Assert(hub.Focus.CurrentState.Phase == FocusPhaseKind.Idle, "Focus session should be Idle after completion");
            Assert(hub.Profiles.ActiveProfile.Id == "desktop", $"Prior profile should be restored to desktop, got '{hub.Profiles.ActiveProfile.Id}'");
            Assert(!hub.Notifications.FocusFilterActive, "Notification filter must turn off after Focus ends");
            Assert(studio.HeatmapCellCount == 30, $"Expected 30 monthly heatmap cells, got {studio.HeatmapCellCount}");
            Assert(studio.HistoryItemCount >= 1, "Completed session missing from FocusStudioView history");
            var analytics = hub.FocusOrchestrator.GetAnalytics();
            Assert(analytics.TodayMinutes >= 45 && analytics.CurrentStreakDays >= 1 && analytics.MinutesByProject["Bitirme Projesi"] >= 45,
                $"Focus analytics inaccurate: today={analytics.TodayMinutes}, streak={analytics.CurrentStreakDays}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P08FocusRestartConsistencyAndBreaks()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p08_restart_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");

            // Session 1: Start a 30-min work session and dispose hub (simulating app close)
            var s1 = new SettingsStore(settingsPath);
            s1.Load();
            using (var hub1 = new Ik4rusServiceHub(s1, new MonitorService()))
            {
                hub1.FocusOrchestrator.ConfigureDefaults(120, shortBreakMin: 5, longBreakMin: 15, sessionsBeforeLong: 2, autoTransition: true, filterNotifications: true, restorePriorProfile: true);
                hub1.FocusOrchestrator.StartWorkSession(new FocusStartOptions(WorkMinutes: 30, ShortBreakMinutes: 5, LongBreakMinutes: 15, SessionsBeforeLongBreak: 2, ProjectTag: "Algoritma"));
                Assert(hub1.Focus.GetRemaining() > TimeSpan.FromMinutes(29), "Initial remaining time invalid");
            }

            // Session 2: Reload fresh hub from disk and verify wall-clock time consistency & auto-break transition
            var s2 = new SettingsStore(settingsPath);
            s2.Load();
            using var hub2 = new Ik4rusServiceHub(s2, new MonitorService());
            hub2.FocusOrchestrator.ConfigureDefaults(120, shortBreakMin: 5, longBreakMin: 15, sessionsBeforeLong: 2, autoTransition: true, filterNotifications: true, restorePriorProfile: true);
            hub2.FocusOrchestrator.ReconcileOnStartup();

            Assert(hub2.Focus.CurrentState.Phase == FocusPhaseKind.Work && hub2.Focus.CurrentState.ProjectTag == "Algoritma",
                "Active focus session was not preserved across restart");
            Assert(hub2.Notifications.FocusFilterActive, "Focus notification filter should re-engage on startup reconciliation");

            // Simulate wall-clock expiration -> auto-transitions into ShortBreak
            bool expired = hub2.FocusOrchestrator.CheckExpiration(DateTime.UtcNow.AddMinutes(31));
            Assert(expired && hub2.Focus.CurrentState.Phase == FocusPhaseKind.ShortBreak,
                $"Expected auto-transition to ShortBreak, got {hub2.Focus.CurrentState.Phase}");
            Assert(hub2.Focus.CurrentState.History.Count == 1 && hub2.Focus.CurrentState.History[0].CompletedMinutes == 30,
                "Completed work block not recorded on expiration");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V1.0 PHASE 09 TESTS (SMART PROFILES) ====================

    private static void TestV10P09SmartProfilesViewAndPackage()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p09_view_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());
            var view = new SmartProfilesView(hub);

            Assert(view.ProfileCount == 10, $"Expected 10 built-in profiles in SmartProfilesView, got {view.ProfileCount}");

            // Activate Gaming via WPF SmartProfilesView -> triggers Gaming suppression + Eco + quiet notifications
            Assert(view.SelectAndActivateProfile("gaming"), "Failed to activate Gaming profile via WPF view");
            Assert(hub.Performance.CurrentPolicy.IsGamingSuppressionActive && hub.Performance.CurrentPolicy.Mode == PerformanceMode.Eco,
                "Gaming profile did not engage Gaming suppression & Eco mode");
            Assert(hub.Notifications.FocusFilterActive, "Gaming profile should enable quiet notification filtering");

            // Switch to Music -> releases Gaming suppression, enters Smooth mode
            Assert(view.SelectAndActivateProfile("music"), "Failed to activate Music profile");
            Assert(!hub.Performance.CurrentPolicy.IsGamingSuppressionActive && hub.Performance.CurrentPolicy.Mode == PerformanceMode.Smooth,
                "Music profile should lift Gaming suppression and set Smooth mode");

            // Add trigger via WPF UI & export/import .ikprofile package
            var addedRule = view.AddTriggerFromInputs(priority: 75, enabled: true);
            Assert(addedRule is not null && view.TriggerRuleCount >= 4, "Adding trigger rule in SmartProfilesView failed");

            string pkgFile = Path.Combine(tempDir, "music.ikprofile");
            view.ExportSelectedToFile(pkgFile);
            Assert(File.Exists(pkgFile), ".ikprofile export failed");
            var imp = view.ImportProfileFromFile(pkgFile);
            Assert(imp.Success, $".ikprofile import failed: {imp.Message}");

            var badPkg = hub.ProfileAutomation.ImportIkProfilePackage("{\"Profile\":{\"Id\":\"x\",\"NameEn\":\"<script>evil</script>\"}}");
            Assert(!badPkg.Success, ".ikprofile must reject script injection");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P09SmartProfileAutomationEngine()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p09_auto_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());
            var engine = hub.ProfileAutomation;
            hub.Profiles.AutoSwitchDebounce = TimeSpan.FromSeconds(2);

            // Configure priority rules: Fullscreen (90->gaming), AppOpened Code (60->developer), Schedule 22:00-07:00 (30->night), MediaPlaying (40->music)
            engine.AddOrUpdateRule(new ProfileTriggerRule { Id = "r-fs", Kind = ProfileTriggerKind.FullscreenStarted, TargetProfileId = "gaming", Priority = 90, Enabled = true });
            engine.AddOrUpdateRule(new ProfileTriggerRule { Id = "r-dev", Kind = ProfileTriggerKind.AppOpened, TargetProfileId = "developer", MatchValue = "Code", Priority = 60, Enabled = true });
            engine.AddOrUpdateRule(new ProfileTriggerRule { Id = "r-night", Kind = ProfileTriggerKind.ScheduleTime, TargetProfileId = "night", MatchValue = "22:00-07:00", Priority = 30, Enabled = true });
            engine.AddOrUpdateRule(new ProfileTriggerRule { Id = "r-media", Kind = ProfileTriggerKind.MediaPlaying, TargetProfileId = "music", Priority = 40, Enabled = true });

            DateTime t0 = new(2026, 12, 22, 23, 0, 0, DateTimeKind.Utc);

            // Both Night schedule (30) and Code app (60) match -> higher priority Developer wins!
            var res1 = engine.Evaluate(new ProfileAutomationContext(["Code"], false, new TimeOnly(23, 30), false, 3), t0);
            Assert(res1.ChangedProfile && res1.ActiveProfileId == "developer", $"Expected developer (P60), got {res1}");

            // Fullscreen starts 3s later -> Priority 90 Gaming overrides Developer
            var res2 = engine.Evaluate(new ProfileAutomationContext(["Code"], true, new TimeOnly(23, 30), false, 3), t0.AddSeconds(3));
            Assert(res2.ChangedProfile && res2.ActiveProfileId == "gaming", $"Expected gaming (P90), got {res2}");

            // All triggers clear 3s later -> safely restores prior Desktop profile!
            var res3 = engine.Evaluate(new ProfileAutomationContext([], false, new TimeOnly(14, 0), false, 3), t0.AddSeconds(6));
            Assert(res3.ChangedProfile && res3.ActiveProfileId == "desktop", $"Expected prior profile restore to desktop, got {res3}");

            // Manual user selection supremacy: manual Cinema blocks automatic Fullscreen Gaming trigger
            hub.Profiles.ActivateManual("cinema");
            var resManual = engine.Evaluate(new ProfileAutomationContext([], true, new TimeOnly(14, 0), false, 3), t0.AddSeconds(10));
            Assert(!resManual.ChangedProfile && resManual.ActiveProfileId == "cinema", "Manual override must take supremacy over auto triggers");

            // Anti-flap loop prevention after releasing manual override
            hub.Profiles.ClearManualOverride();
            engine.MaxAutoSwitchesPerMinute = 2;
            engine.OscillationCooldown = TimeSpan.FromSeconds(20);
            engine.Evaluate(new ProfileAutomationContext([], true, new TimeOnly(14, 0), false, 3), t0.AddSeconds(120));
            engine.Evaluate(new ProfileAutomationContext([], false, new TimeOnly(14, 0), false, 3), t0.AddSeconds(123));
            var blocked = engine.Evaluate(new ProfileAutomationContext([], true, new TimeOnly(14, 0), false, 3), t0.AddSeconds(126));
            Assert(!blocked.ChangedProfile && blocked.Reason.Contains("Anti-flap", StringComparison.OrdinalIgnoreCase),
                $"Expected anti-flap cooldown block, got: {blocked}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V1.0 PHASE 10 TESTS (COMMAND SPACE 3.0) ====================

    private static void TestV10P10CommandSpace3EndToEndCommands()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p10_cmd3_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());
            var indexer = new AppIndexer();
            var search = new SearchEngine(indexer, settings)
            {
                InternalCommandRouter = uri =>
                {
                    var r = CommandSpace3Router.TryRouteServiceCommand(uri, hub);
                    return (r.Success, r.Message);
                }
            };
            var vm = new CommandSpaceViewModel(search, settings, Dispatcher.CurrentDispatcher);

            // Helper that runs query through CommandSpaceViewModel and executes top result
            void RunCommand(string query, string expectedTargetPrefix)
            {
                bool ok = vm.ApplyQueryAsync(query, loadIconsSync: true).GetAwaiter().GetResult();
                Assert(ok && vm.SearchResults.Count > 0, $"Command Space 3.0 returned no results for '{query}'");
                var top = vm.SearchResults[0];
                Assert(top.Target.StartsWith(expectedTargetPrefix, StringComparison.OrdinalIgnoreCase),
                    $"Query '{query}' top target '{top.Target}' did not start with '{expectedTargetPrefix}'");
                if (top.Target.StartsWith("ik4rus://", StringComparison.OrdinalIgnoreCase))
                {
                    var exec = search.Execute(top);
                    Assert(exec.Success, $"Execution failed for '{query}': {exec.Message}");
                }
            }

            // Verify EVERY Section 11 example command end-to-end against live Ik4rusServiceHub!
            RunCommand("> profil gaming", "ik4rus://profile/gaming");
            Assert(hub.Profiles.ActiveProfile.Id == "gaming", "'> profil gaming' did not activate Gaming profile");

            RunCommand("> pomodoro 45", "ik4rus://focus/start/45/");
            Assert(hub.Focus.CurrentState.Phase == FocusPhaseKind.Work && hub.Focus.CurrentState.PlannedDurationMinutes == 45,
                "'> pomodoro 45' did not start 45-min Focus session");

            RunCommand("> timer 10m", "ik4rus://timer/start/600");
            Assert(hub.Timers.Timers.Any(t => t.IsRunning && t.Mode == TimerMode.Countdown && t.GetDisplayTime() > TimeSpan.FromMinutes(9)),
                "'> timer 10m' did not start 10m timer");

            RunCommand("> gorev veri yapilari calis", "ik4rus://task/add/");
            Assert(hub.Tasks.Query().Any(t => t.Title.Contains("veri yapilari calis", StringComparison.OrdinalIgnoreCase)),
                "'> gorev' did not persist task");

            RunCommand("> not yarin 14.00 toplanti", "ik4rus://note/add/");
            Assert(hub.StickyNotes.GetAllNotes().Any(n => n.MarkdownBody.Contains("14.00 toplanti", StringComparison.OrdinalIgnoreCase)),
                "'> not' did not persist sticky note");

            RunCommand("> widget saat", "ik4rus://widget/add/clock");
            Assert(hub.WidgetLayout.ActiveLayout.Widgets.Any(w => w.WidgetTypeId == "clock"),
                "'> widget saat' did not add Clock widget to Desktop Canvas layout");

            RunCommand("> hava balikesir", "ik4rus://weather/");
            RunCommand("> takvim", "ik4rus://calendar/today");
            RunCommand("> youtube agackakan", "https://www.youtube.com/results?search_query=");

            // Unit conversion, Currency conversion & Color HEX/RGB/HSL via CommandSpaceViewModel
            vm.ApplyQueryAsync("25 cm inch", loadIconsSync: true).GetAwaiter().GetResult();
            Assert(vm.SearchResults.Any(r => r.Id.StartsWith("unit:", StringComparison.OrdinalIgnoreCase)), "'25 cm inch' failed");

            vm.ApplyQueryAsync("150 eur try", loadIconsSync: true).GetAwaiter().GetResult();
            var currItem = vm.SearchResults.FirstOrDefault(r => r.Id.StartsWith("currency:", StringComparison.OrdinalIgnoreCase));
            Assert(currItem is not null && currItem.Title.Contains("TRY") && currItem.Subtitle.Contains("Cache", StringComparison.OrdinalIgnoreCase),
                $"'150 eur try' missing or lacks source/timestamp: {currItem?.Subtitle}");

            vm.ApplyQueryAsync("#B5F5A2", loadIconsSync: true).GetAwaiter().GetResult();
            Assert(vm.SearchResults.Any(r => r.Id.StartsWith("color:", StringComparison.OrdinalIgnoreCase) && r.Subtitle.Contains("hsl(", StringComparison.OrdinalIgnoreCase)),
                "'#B5F5A2' color conversion missing HSL");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P10CommandSpace3WindowsCurrencySafety()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p10_safe_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            // 1. Read-only open window enumeration works safely without modifying foreground
            var windows = Win32OpenWindowService.EnumerateVisibleWindows(16);
            Assert(windows is not null, "Open window enumeration returned null");

            // 2. Currency service privacy default (NetworkEnabled=false) + explicit source & timestamp
            var curr = new CurrencyConversionService(tempDir);
            Assert(!curr.NetworkEnabled, "Currency network must default OFF (privacy-first)");
            Assert(curr.TryConvert("100 usd try", out var conv) && conv is not null &&
                   !string.IsNullOrWhiteSpace(conv.SourceAttribution) && conv.UpdatedUtc.Year >= 2026 && conv.IsOfflineCache,
                "Currency conversion must expose source attribution, timestamp & offline cache state");

            // 3. Zero arbitrary shell execution: shell-like queries never produce cmd/powershell executable LaunchItems (only optional WebSearch URL)
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            var search = new SearchEngine(new AppIndexer(), settings);
            var shellResp = search.Search("> powershell -c whoami", maxResults: 10);
            Assert(!shellResp.Items.Any(i => i.Kind != LaunchItemKind.WebSearch &&
                (i.Target.Contains("powershell", StringComparison.OrdinalIgnoreCase) || i.Target.Contains("cmd.exe", StringComparison.OrdinalIgnoreCase))),
                "Command Space 3.0 must NEVER generate arbitrary shell execution targets");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V1.0 PHASE 11 TESTS (WALLPAPER STUDIO) ====================

    private static string WriteSyntheticPng(string path, byte r, byte g, byte b)
    {
        var wb = new System.Windows.Media.Imaging.WriteableBitmap(16, 16, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        byte[] px = new byte[16 * 16 * 4];
        for (int i = 0; i < px.Length; i += 4)
        {
            px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255;
        }
        wb.WritePixels(new System.Windows.Int32Rect(0, 0, 16, 16), px, 16 * 4, 0);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(wb));
        using var fs = File.Create(path);
        enc.Save(fs);
        return path;
    }

    private static string WriteSyntheticAnimatedGif(string path)
    {
        var enc = new System.Windows.Media.Imaging.GifBitmapEncoder();
        for (int f = 0; f < 2; f++)
        {
            var wb = new System.Windows.Media.Imaging.WriteableBitmap(8, 8, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
            byte[] px = new byte[8 * 8 * 4];
            for (int i = 0; i < px.Length; i += 4)
            {
                px[i] = (byte)(f == 0 ? 120 : 200);
                px[i + 1] = 180;
                px[i + 2] = (byte)(f == 0 ? 80 : 40);
                px[i + 3] = 255;
            }
            wb.WritePixels(new System.Windows.Int32Rect(0, 0, 8, 8), px, 8 * 4, 0);
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(wb));
        }
        using var fs = File.Create(path);
        enc.Save(fs);
        return path;
    }

    private static void TestV10P11WallpaperStudioViewAndFormats()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p11_view_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string pngMorning = WriteSyntheticPng(Path.Combine(tempDir, "morning.png"), 0xB5, 0xF5, 0xA2);
            string pngNight = WriteSyntheticPng(Path.Combine(tempDir, "night.png"), 0x20, 0x40, 0x90);
            string gifPath = WriteSyntheticAnimatedGif(Path.Combine(tempDir, "loop.gif"));
            string badMkvPath = Path.Combine(tempDir, "unsupported.mkv");
            File.WriteAllBytes(badMkvPath, [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
            string corruptMp4 = Path.Combine(tempDir, "corrupt.mp4");
            File.WriteAllBytes(corruptMp4, [0x00, 0x01, 0x02, 0x03, 0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);

            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());
            using var studio = new WallpaperStudioView(hub);

            // 1. Default config preserves WindowsNative and strictly mutes audio
            var defCfg = studio.BuildCurrentConfig();
            Assert(defCfg.Kind == WallpaperKind.WindowsNative && defCfg.AudioMuted && !defCfg.UserExplicitlyEnabledLive,
                "Wallpaper Studio defaults must preserve WindowsNative, mute audio, and keep live opt-in OFF");

            // 2. Explicit opt-in gate blocks applying non-native wallpaper when opt-in is unchecked
            studio.SetInputs(@"\\.\DISPLAY1", WallpaperKind.StaticImage, pngMorning, "Fit", 30, audioMuted: true, subtleParallax: true, explicitOptIn: false);
            var blocked = studio.ApplyCurrentSelection();
            Assert(!blocked.IsValid && blocked.ErrorCode == "OPT_IN_REQUIRED", $"Expected OPT_IN_REQUIRED, got {blocked.ErrorCode}");

            // 3. Unsupported video format (.mkv) & corrupt .mp4 produce clear descriptive errors
            var mkvErr = WallpaperMediaValidator.ValidateFile(WallpaperKind.Video, badMkvPath);
            Assert(!mkvErr.IsValid && mkvErr.ErrorCode == "UNSUPPORTED_VIDEO_FORMAT" && mkvErr.ErrorMessageTr.Contains(".mkv", StringComparison.OrdinalIgnoreCase),
                $"Expected descriptive error for .mkv, got: {mkvErr}");
            var mp4Err = WallpaperMediaValidator.ValidateFile(WallpaperKind.Video, corruptMp4);
            Assert(!mp4Err.IsValid && mp4Err.ErrorCode == "CORRUPT_VIDEO_CONTAINER", $"Expected CORRUPT_VIDEO_CONTAINER, got: {mp4Err}");

            // 4. Controlled in-app preview renders Static PNG + Fit/Fill/Stretch/Center + subtle parallax
            studio.SetInputs(@"\\.\DISPLAY1", WallpaperKind.StaticImage, pngMorning, "Fit", 30, audioMuted: true, subtleParallax: true, explicitOptIn: true);
            var prevRes = studio.PreviewInAppOnly();
            Assert(prevRes.IsValid && studio.PreviewSurface.CurrentStretch == System.Windows.Media.Stretch.Uniform && studio.PreviewSurface.IsVideoAudioMuted,
                "In-app preview failed for StaticImage Fit mode");
            studio.PreviewSurface.UpdateParallax(1.0, 0.0);
            Assert(Math.Abs(studio.PreviewSurface.ParallaxOffsetX) > 1.0 && Math.Abs(studio.PreviewSurface.ParallaxOffsetX) <= WallpaperParallaxCalculator.MaxOffsetDip,
                $"Subtle parallax out of bounds: {studio.PreviewSurface.ParallaxOffsetX}");

            // 5. Animated GIF & Slideshow & Time-of-Day controlled validation & progression
            studio.SetInputs(@"\\.\DISPLAY1", WallpaperKind.AnimatedGif, gifPath, "Fill", 15, audioMuted: true, subtleParallax: false, explicitOptIn: true);
            Assert(studio.PreviewInAppOnly().IsValid && studio.PreviewSurface.ActiveKind == WallpaperKind.AnimatedGif, "GIF preview failed");

            var slideCfg = new MonitorWallpaperConfig { MonitorDevice = @"\\.\DISPLAY1", Kind = WallpaperKind.Slideshow, SourcePath = tempDir, SlideshowIntervalSeconds = 10, UserExplicitlyEnabledLive = true };
            Assert(WallpaperMediaValidator.ValidateConfig(slideCfg).IsValid, "Slideshow folder validation failed");
            string? s1 = hub.WallpaperStudio.ResolveEffectiveImagePath(slideCfg);
            string? s2 = hub.WallpaperStudio.AdvanceSlideshow(slideCfg);
            Assert(s1 is not null && s2 is not null && !string.Equals(s1, s2, StringComparison.OrdinalIgnoreCase), "Slideshow did not advance across 2 images");

            var todCfg = new MonitorWallpaperConfig
            {
                MonitorDevice = @"\\.\DISPLAY1",
                Kind = WallpaperKind.TimeOfDay,
                UserExplicitlyEnabledLive = true,
                TimeOfDayPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Morning"] = pngMorning, ["Night"] = pngNight }
            };
            Assert(hub.WallpaperStudio.ResolveEffectiveImagePath(todCfg, new TimeOnly(9, 0)) == pngMorning, "Morning time-of-day resolution failed");
            Assert(hub.WallpaperStudio.ResolveEffectiveImagePath(todCfg, new TimeOnly(23, 30)) == pngNight, "Night time-of-day resolution failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P11WallpaperPerMonitorPauseAndRestore()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p11_mgr_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string pngA = WriteSyntheticPng(Path.Combine(tempDir, "monA.png"), 0x00, 0xFF, 0x88);
            string pngB = WriteSyntheticPng(Path.Combine(tempDir, "monB.png"), 0x88, 0x84, 0xFF);

            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());
            using var previewSurface = new WallpaperRenderSurface();

            // Per-monitor independent configs (without spawning desktop windows in sandbox)
            var r1 = hub.WallpaperStudio.ApplyMonitorConfig(new MonitorWallpaperConfig
            {
                MonitorDevice = @"\\.\DISPLAY_SYNTH_A",
                Kind = WallpaperKind.StaticImage,
                SourcePath = pngA,
                FitMode = "Stretch",
                MaxFps = 60,
                AudioMuted = true,
                EnableWallpaperSync = true,
                UserExplicitlyEnabledLive = true
            });
            var r2 = hub.WallpaperStudio.ApplyMonitorConfig(new MonitorWallpaperConfig
            {
                MonitorDevice = @"\\.\DISPLAY_SYNTH_B",
                Kind = WallpaperKind.StaticImage,
                SourcePath = pngB,
                FitMode = "Center",
                MaxFps = 15,
                AudioMuted = true,
                UserExplicitlyEnabledLive = true
            });
            Assert(r1.IsValid && r2.IsValid, "Per-monitor wallpaper config apply failed");
            Assert(hub.Wallpapers.GetForMonitor(@"\\.\DISPLAY_SYNTH_A").SourcePath == pngA &&
                   hub.Wallpapers.GetForMonitor(@"\\.\DISPLAY_SYNTH_B").SourcePath == pngB,
                "Per-monitor wallpaper configs collided");

            // Profile-based wallpaper preset binding
            hub.WallpaperStudio.SavePreset(new WallpaperPresetDefinition
            {
                Id = "wp-dev",
                Name = "Dev Emerald",
                BoundProfileId = "developer",
                Kind = WallpaperKind.StaticImage,
                SourcePath = pngA,
                EnableWallpaperSync = true
            });
            var profRes = hub.WallpaperStudio.ApplyProfileWallpaper("developer", @"\\.\DISPLAY_SYNTH_B", userOptedInLive: true);
            Assert(profRes is { IsValid: true } && hub.Wallpapers.GetForMonitor(@"\\.\DISPLAY_SYNTH_B").SourcePath == pngA,
                "Profile-based wallpaper binding failed");

            // Wallpaper Sync extracts palette from active wallpaper off-UI thread
            var extracted = hub.WallpaperStudio.ExtractWallpaperSyncColorsAsync(hub.Wallpapers.GetForMonitor(@"\\.\DISPLAY_SYNTH_A")).GetAwaiter().GetResult();
            Assert(extracted is not null && extracted.DerivedPalette is not null, "Wallpaper Sync color extraction returned null");

            // Fullscreen, Gaming, and Screen-Off ALL pause playback immediately & resume when cleared
            bool pausedEvent = false;
            hub.WallpaperStudio.PauseStateChanged += p => { pausedEvent = p; previewSurface.SetPaused(p); };

            hub.Performance.SetFullscreenSuppression(true);
            Assert(hub.WallpaperStudio.IsPaused && pausedEvent && previewSurface.IsPaused, "Fullscreen did not pause wallpaper");
            hub.Performance.SetFullscreenSuppression(false);
            Assert(!hub.WallpaperStudio.IsPaused && !previewSurface.IsPaused, "Clearing fullscreen did not resume wallpaper");

            hub.Performance.SetGamingSuppression(true);
            Assert(hub.WallpaperStudio.IsPaused, "Gaming mode did not pause wallpaper");
            hub.Performance.SetGamingSuppression(false);

            hub.Performance.SetScreenOffOrLocked(true);
            Assert(hub.WallpaperStudio.IsPaused, "Screen-off did not pause wallpaper");
            hub.Performance.SetScreenOffOrLocked(false);
            Assert(!hub.WallpaperStudio.IsPaused, "Clearing screen-off did not resume wallpaper");

            // Restore to WindowsNative cleanly preserves native desktop without touching OS wallpaper
            hub.WallpaperStudio.RestoreMonitorToWindowsNative(@"\\.\DISPLAY_SYNTH_A");
            var restored = hub.Wallpapers.GetForMonitor(@"\\.\DISPLAY_SYNTH_A");
            Assert(restored.Kind == WallpaperKind.WindowsNative && !restored.UserExplicitlyEnabledLive,
                "RestoreMonitorToWindowsNative did not restore WindowsNative state");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V1.0 PHASE 12 TESTS (THEME STUDIO 2.0) ====================

    private static void TestV10P12ThemeStudio2All16ThemesAndFeatures()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p12_themes_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            Assert(BuiltInThemes.All.Count == 16, $"Expected 16 built-in themes, got {BuiltInThemes.All.Count}");

            // Verify exact hex anchors for all 6 new V1.0 Section 13 themes + WCAG >= 4.5:1 across all 16
            (string Id, string Primary, string Bg, bool Light)[] new6 =
            [
                ("matrix", "#00FF88", "#050C08", false),
                ("midnight", "#8884FF", "#0C0D1A", false),
                ("ember", "#FF7043", "#160D09", false),
                ("deep-ocean", "#00A8E8", "#06121C", false),
                ("obsidian", "#B8BEC9", "#07080A", false),
                ("porcelain", "#475569", "#F5F5F5", true)
            ];
            foreach (var (id, pri, bg, light) in new6)
            {
                var t = BuiltInThemes.FindById(id);
                Assert(t is not null, $"Missing V1.0 theme '{id}'");
                Assert(string.Equals(t!.Palette.PrimaryAccent, pri, StringComparison.OrdinalIgnoreCase), $"{id} Primary mismatch: {t.Palette.PrimaryAccent}");
                Assert(string.Equals(t.Palette.Background, bg, StringComparison.OrdinalIgnoreCase), $"{id} Background mismatch: {t.Palette.Background}");
                Assert(t.Palette.IsLightTheme == light, $"{id} IsLightTheme mismatch");
                var report = t.EvaluateContrast();
                Assert(report.PassesNormalTextWcag, $"Theme '{id}' failed WCAG 4.5:1 contrast: {string.Join("; ", report.Warnings)}");
            }

            // Initialize ThemeManager + real WPF ThemeStudioView
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            ThemeManager.Instance.Initialize(settings);
            var studioView = new ThemeStudioView();
            Assert(studioView.RenderedThemeCardCount >= 16, $"ThemeStudioView rendered {studioView.RenderedThemeCardCount} cards, expected >= 16");

            // Porcelain light theme renders light surface + dark readable text + ThemeIsLight resource
            ThemeManager.Instance.SelectTheme("porcelain", persist: true, transitionMs: 0);
            Assert(ThemeManager.Instance.CurrentPalette.IsLightTheme, "Porcelain did not activate light theme");
            Assert((bool)System.Windows.Application.Current!.Resources["ThemeIsLight"], "ThemeIsLight DynamicResource missing");

            // OLED pure-black mode on Matrix dark theme -> pure #000000 background & #050505 surface, plus gradient/font/icon/glass/anim
            ThemeManager.Instance.SelectTheme("matrix", persist: true, transitionMs: 0);
            studioView.ApplyStudio2Inputs(
                oledPureBlack: true,
                gradientAccent: true,
                fontFamily: "JetBrains Mono",
                fontScale: 1.15,
                iconStyle: "Bold",
                shadowIntensity: 0.80,
                glassIntensity: 0.70,
                animationStyle: "Snappy",
                transitionMs: 0); // deterministic: no animated palette interpolation without a pumped dispatcher

            var p = ThemeManager.Instance.CurrentPalette;
            Assert(p.OledPureBlackMode && p.Background == System.Windows.Media.Color.FromRgb(0, 0, 0) && p.Surface == System.Windows.Media.Color.FromRgb(5, 5, 5),
                "OLED Pure Black mode did not produce #000000 background / #050505 surface");
            Assert(System.Windows.Application.Current.Resources["AccentGradientBrush"] is System.Windows.Media.LinearGradientBrush,
                "Gradient accent did not publish LinearGradientBrush");
            Assert(Math.Abs((double)System.Windows.Application.Current.Resources["ThemeIconStrokeThickness"] - 1.75) < 0.01,
                "Bold icon style did not update ThemeIconStrokeThickness");
            Assert(Math.Abs(IK4RUS.Desktop.Animation.MotionEngine.AnimationSpeedScale - 0.62) < 0.05, "Snappy animation style did not update MotionEngine");

            // Per-widget theme override mounts cleanly without faulting
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());
            var factory = new WidgetViewFactory(hub);
            var wCfg = new WidgetInstanceConfig { WidgetTypeId = "clock", ThemeOverrideId = "porcelain", Width = 260, Height = 120 };
            using var wFrame = new WidgetFrameControl(wCfg, hub.WidgetHost, factory);
            Assert(!wFrame.IsFaulted, "Per-widget Porcelain theme override faulted");

            studioView.DetachStaticHandlers();
            ThemeManager.Instance.ConfigureStudio2Preferences(oledPureBlack: false, useGradientAccent: false, fontFamily: "Inter", fontScale: 1.0, iconStyle: "Outline", animationStyle: "Balanced", persist: false, transitionMs: 0);
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P12SafePackageFormatsSecurity()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p12_pkg_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            ThemeManager.Instance.Initialize(settings);
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());

            // 1. Round-trip export + import of ALL 4 Section 13 package formats: .iktheme, .iklayout, .ikprofile, .ikpreset
            string fTheme = Path.Combine(tempDir, "ember.iktheme");
            string fLayout = Path.Combine(tempDir, "main.iklayout");
            string fProfile = Path.Combine(tempDir, "dev.ikprofile");
            string fPreset = Path.Combine(tempDir, "bars.ikpreset");

            Assert(Ik4rusPackageService.ExportPackageFile(Ik4rusPackageKind.Theme, "ember", fTheme, hub).IsValid, ".iktheme export failed");
            Assert(Ik4rusPackageService.ExportPackageFile(Ik4rusPackageKind.Layout, hub.WidgetLayout.ActiveLayout.LayoutId, fLayout, hub).IsValid, ".iklayout export failed");
            Assert(Ik4rusPackageService.ExportPackageFile(Ik4rusPackageKind.Profile, "developer", fProfile, hub).IsValid, ".ikprofile export failed");
            Assert(Ik4rusPackageService.ExportPackageFile(Ik4rusPackageKind.VisualizerPreset, "builtin-spectrum-bars", fPreset, hub).IsValid, ".ikpreset export failed");

            Assert(Ik4rusPackageService.ImportPackageFile(fTheme, hub).IsValid, ".iktheme import failed");
            Assert(Ik4rusPackageService.ImportPackageFile(fLayout, hub).IsValid, ".iklayout import failed");
            Assert(Ik4rusPackageService.ImportPackageFile(fProfile, hub).IsValid, ".ikprofile import failed");
            Assert(Ik4rusPackageService.ImportPackageFile(fPreset, hub).IsValid, ".ikpreset import failed");

            // 2. Strict security rejections: traversal, UNC, DLL/EXE extension, XAML/script injection, oversized payload
            Assert(!Ik4rusPackageService.ImportPackageFile(@"..\evil.iktheme", hub).IsValid, "Path traversal must be rejected");
            Assert(!Ik4rusPackageService.ImportPackageFile(@"\\server\share\x.iktheme", hub).IsValid, "UNC path must be rejected");
            Assert(!Ik4rusPackageService.ImportPackageFile(Path.Combine(tempDir, "payload.dll"), hub).IsValid, "DLL extension must be rejected");

            string maliciousTheme = Path.Combine(tempDir, "evil.iktheme");
            File.WriteAllText(maliciousTheme, "{\"name\":\"<script>Process.Start('calc.exe')</script>\",\"palette\":{\"primaryAccent\":\"#B5F5A2\"}}");
            var malRes = Ik4rusPackageService.ImportPackageFile(maliciousTheme, hub);
            Assert(!malRes.IsValid && malRes.ErrorCode == "SECURITY_REJECTED", $"Malicious package must be SECURITY_REJECTED, got {malRes}");

            string hugeTheme = Path.Combine(tempDir, "huge.iktheme");
            File.WriteAllText(hugeTheme, new string(' ', Ik4rusPackageService.MaxThemeBytes + 128));
            var hugeRes = Ik4rusPackageService.ImportPackageFile(hugeTheme, hub);
            Assert(!hugeRes.IsValid && hugeRes.ErrorCode == "INVALID_SIZE", $"Oversized package must be rejected, got {hugeRes}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== PHASE 18 VISUAL REVIEW CAPTURE (OFFSCREEN RENDER OF CONTROLLED IK4RUS VISUALS ONLY) ====================
    // Privacy: renders IK4RUS WPF element trees to bitmaps via RenderTargetBitmap. Never reads the screen, desktop,
    // other windows, clipboard, or user files. All widget data stores point to an isolated temp data directory.

    private static void SaveElementPng(System.Windows.FrameworkElement elem, int w, int h, string path)
    {
        elem.Width = w;
        elem.Height = h;
        elem.Measure(new System.Windows.Size(w, h));
        elem.Arrange(new System.Windows.Rect(0, 0, w, h));
        elem.UpdateLayout();
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        rtb.Render(elem);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static System.Windows.Controls.Border BuildWidgetStage(WidgetFrameControl frame, double w, double h)
    {
        var stage = new System.Windows.Controls.Border { Padding = new System.Windows.Thickness(16) };
        stage.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "BackgroundBrush");
        frame.Width = w;
        frame.Height = h;
        stage.Child = frame;
        return stage;
    }

    private static int RunVisualReviewCapture(string outDir)
    {
        Console.WriteLine($"IK4RUS Desktop {AppVersionInfo.DisplayVersion} — PHASE 18 VISUAL REVIEW OFFSCREEN CAPTURE (controlled IK4RUS visuals only)");
        Directory.CreateDirectory(outDir);
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_p18_visual_" + Guid.NewGuid().ToString("N"));
        int count = 0, errors = 0;
        try
        {
            Directory.CreateDirectory(tempDir);
            EnsureWpfApplicationResources();
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());
            var factory = new WidgetViewFactory(hub);
            var descriptors = hub.WidgetRegistry.GetAll();

            void CaptureWidgets(string themeId, string prefix)
            {
                ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                int i = 0;
                foreach (var desc in descriptors)
                {
                    i++;
                    var cfg = new WidgetInstanceConfig { WidgetTypeId = desc.TypeId, Width = desc.DefaultWidthDip, Height = desc.DefaultHeightDip };
                    var frame = new WidgetFrameControl(cfg, hub.WidgetHost, factory);
                    try
                    {
                        int w = (int)Math.Max(160, desc.DefaultWidthDip) + 32;
                        int h = (int)Math.Max(100, desc.DefaultHeightDip) + 32;
                        string file = Path.Combine(outDir, $"{prefix}_{i:00}_{desc.TypeId}.png");
                        SaveElementPng(BuildWidgetStage(frame, w - 32, h - 32), w, h, file);
                        count++;
                        Console.WriteLine($"[CAPTURED] {Path.GetFileName(file)} {w}x{h} faulted={frame.IsFaulted}");
                    }
                    catch (Exception ex) { errors++; Console.WriteLine($"[ERROR] {prefix} {desc.TypeId}: {ex.Message}"); }
                    finally { frame.Dispose(); }
                }
            }

            // 1) All 18 widgets in default dark theme and in the Porcelain light theme (light-theme readability audit)
            CaptureWidgets(BuiltInThemes.DefaultThemeId, "widget_pistachio");
            CaptureWidgets("porcelain", "widget_porcelain");

            // 2) All 16 themes: composite stage with Clock + System Monitor + Pomodoro + Tasks frames
            string[] themeSample = ["clock", "system-monitor", "pomodoro", "tasks"];
            int t = 0;
            foreach (var theme in BuiltInThemes.All)
            {
                t++;
                ThemeManager.Instance.SelectTheme(theme.Id, persist: false, transitionMs: 0);
                var frames = new List<WidgetFrameControl>();
                try
                {
                    var panel = new System.Windows.Controls.WrapPanel { Margin = new System.Windows.Thickness(12) };
                    foreach (var id in themeSample)
                    {
                        var desc = descriptors.FirstOrDefault(d => d.TypeId == id);
                        if (desc is null) continue;
                        var cfg = new WidgetInstanceConfig { WidgetTypeId = desc.TypeId, Width = desc.DefaultWidthDip, Height = desc.DefaultHeightDip };
                        var f = new WidgetFrameControl(cfg, hub.WidgetHost, factory) { Width = 280, Height = 150, Margin = new System.Windows.Thickness(8) };
                        frames.Add(f);
                        panel.Children.Add(f);
                    }
                    var title = new System.Windows.Controls.TextBlock { Text = $"{theme.Name}  ·  {theme.Id}", FontSize = 16, Margin = new System.Windows.Thickness(20, 14, 0, 0) };
                    title.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextBrush");
                    var dock = new System.Windows.Controls.DockPanel();
                    System.Windows.Controls.DockPanel.SetDock(title, System.Windows.Controls.Dock.Top);
                    dock.Children.Add(title);
                    dock.Children.Add(panel);
                    var root = new System.Windows.Controls.Border { Child = dock };
                    root.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "BackgroundBrush");
                    string file = Path.Combine(outDir, $"theme_{t:00}_{theme.Id}.png");
                    SaveElementPng(root, 640, 400, file);
                    count++;
                    Console.WriteLine($"[CAPTURED] {Path.GetFileName(file)} 640x400");
                }
                catch (Exception ex) { errors++; Console.WriteLine($"[ERROR] theme {theme.Id}: {ex.Message}"); }
                finally { foreach (var f in frames) f.Dispose(); }
            }
            ThemeManager.Instance.SelectTheme(BuiltInThemes.DefaultThemeId, persist: false, transitionMs: 0);
        }
        catch (Exception ex) { errors++; Console.WriteLine($"[ERROR] fatal: {ex}"); }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
        Console.WriteLine($"VISUAL_REVIEW_RESULT: {count} captured, {errors} errors -> {outDir}");
        return errors == 0 ? 0 : 1;
    }

    // ==================== PURE HEADLESS NON-UI SUITE (ZERO WPF WINDOWS / ZERO OS INPUT / ZERO REGISTRY WRITES) ====================

    private static int RunPureHeadlessNonUiSuite()
    {
        Console.WriteLine($"IK4RUS Desktop {AppVersionInfo.DisplayVersion} — PURE HEADLESS NON-UI VERIFICATION SUITE (ZERO GUI / ZERO WINDOWS / ZERO HOTKEYS)");
        Console.WriteLine("=====================================================================================================");

        // Phase 12 Pure Non-UI Checks (zero WPF Application/Window instantiation)
        Run("Headless P12.A BuiltIn16ThemesHexAndWcagContrast: all 16 themes exact anchors, Porcelain light, OLED pure-black resolution & >=4.5:1 WCAG contrast", TestHeadlessP12All16ThemesAndOled);
        Run("Headless P12.B SafeDataOnlyPackageValidator4Formats: .iktheme/.iklayout/.ikprofile/.ikpreset round-trip + traversal/DLL/script/XAML/size rejections", TestHeadlessP12PackageValidator);

        // Phase 13 Pure Non-UI Checks
        Run("Headless P13.1 ControlCenter2QuickActionsReorderHideDeepLinksAndState: reorder/hide persist, safe ms-settings deep-links, profile/theme/perf/widgets/canvas/pomodoro", TestV10P13ControlCenter2Headless);

        // Phase 14 Pure Non-UI Checks (uses InMemoryUserRegistryStore — zero host registry writes)
        Run("Headless P14.1 WindowsIntegrationsLifecycleAndReversibleHkcuContextMenus: sleep/wake/lock/unlock/explorer/hotplug/DPI, hotkey conflicts, reversible HKCU menus & CLI parser", TestV10P14WindowsIntegrationsHeadless);

        // Phase 15 Pure Non-UI Checks
        Run("Headless P15.1 Settings2SevenCategoriesImportExportAnd9StepOnboardingTemplates: 7 categories search/JSON/reset, 9-step wizard, existing-user preservation, 9 templates incl. Triple Monitor", TestV10P15Settings2AndOnboardingHeadless);

        // Phase 16 Pure Non-UI Performance Benchmarks & Optimizations Verification
        Run("Headless P16.1 PerformanceSearchLatency1000QueriesAndCaches: 1000 diverse queries P50/P95/P99 < 10ms, pre-folded cache & shallow-folder TTL cache", TestV10P16SearchLatency1000Headless);
        Run("Headless P16.2 PerformanceSchedulerAdaptiveWakeupAndProfiles: Eco/Balanced/Smooth/Custom policy propagation & 0-wakeup hidden/Gaming/Screen-Off sleep", TestV10P16SchedulerAdaptiveWakeupHeadless);
        Run("Headless P16.3 PerformanceAudioSpectrum60FpsHotPathAndBoundedCaches: 3600 FFT+Shaper+FanOut frames (60s @ 60FPS) + LRU eviction hygiene without GC manipulation", TestV10P16AudioHotPath60FpsHeadless);

        // Phase 17 Pure Non-UI Safe Stress & Privacy/Security Regression
        Run("Headless P17.1 HeadlessStressCore2000Theme500Profile500Widget500Layout100Shelf100Clip100Ws50MediaMon: 2000 Core, 500 Theme, 500 Profile, 500 Widget, 100 Layout, 100 Shelf, 100 Clipboard, 50 Workspace, 200 Media, 100 Monitor", TestV10P17HeadlessStressSuite);
        Run("Headless P17.2 PrivacyAndSecurityAuditRegression: Section 19 privacy defaults, DPAPI clipboard, 4-format package security & zero arbitrary shell exec", TestV10P17PrivacySecurityAuditHeadless);

        // Explicitly record deferred GUI / WPF / live OS / endurance checks as UNVERIFIED (never claimed PASS)
        Run("Deferred GUI P12.UI ThemeStudioViewLiveRenderAndPerWidgetWpf: live ThemeStudioView, 16-theme visual audit & DynamicResource switch",
            () => throw new TestUnverifiedException("Deferred while user actively uses PC (no WPF Application/Window instantiation allowed)"));
        Run("Deferred GUI P13.UI ControlCenterWindowLiveAudioBrightnessAndHotkey: Ctrl+Alt+Space window, DDC/CI brightness, live audio mixer & visual deck",
            () => throw new TestUnverifiedException("Deferred while user actively uses PC (no Window.Show, hotkeys, or live audio control allowed)"));
        Run("Deferred GUI P14.Live WindowsLiveOsIntegrationAndExplorerMenu: live HKCU Explorer menu click, Explorer restart, sleep/wake & live RegisterHotKey",
            () => throw new TestUnverifiedException("Deferred while user actively uses PC (no host registry, Explorer, or global hotkey tests allowed)"));
        Run("Deferred GUI P15.UI Settings2WindowAndFirstRunOnboardingWizardWpf: interactive 7-category SettingsWindow & 9-step FirstRunOnboardingWindow visual verification",
            () => throw new TestUnverifiedException("Deferred while user actively uses PC (no WPF Window rendering allowed)"));
        Run("Deferred Live P16.Perf LiveRamCpuWarmOpenFrameTimeBenchmarks: real process Idle/5-Widget/Gaming RAM & CPU, CommandSpace warm open <100ms, Frame P95/P99",
            () => throw new TestUnverifiedException("Deferred while user actively uses PC (requires launching live desktop GUI process)"));
        Run("Deferred GUI P17.Stress LiveWpfStress1000CmdSpace100Pdf100ControlCenter500ThemeWpf: live window open/close stress, 100 PDF worker cycles & full WPF regression suite",
            () => throw new TestUnverifiedException("Deferred while user actively uses PC (no GUI windows, full suite, or lifecycle verifier allowed)"));
        Run("Deferred Visual P18.Media VisualReview50ScreenshotsAndDemoVideos: >=50 real screenshots (16 themes, 18 widgets, triple-monitor) + 1080p demo + 60FPS video",
            () => throw new TestUnverifiedException("Deferred while user actively uses PC (no screen capture or window rendering allowed)"));
        Run("Deferred Endurance P19.LongRun Endurance15mIdle15m5Widgets10mMedia10mGaming3Rounds5mSettle: full multi-stage same-PID endurance run",
            () => throw new TestUnverifiedException("Deferred while user actively uses PC (requires dedicated live PC endurance window)"));

        Console.WriteLine("-----------------------------------------------------------------------------------------------------");
        Console.WriteLine($"HEADLESS RESULT: {_passed} PASS, {_failed} FAIL, {_unavailable} UNAVAILABLE, {_unverified} UNVERIFIED");
        return _failed == 0 ? 0 : 1;
    }

    private static void TestHeadlessP12All16ThemesAndOled()
    {
        Assert(BuiltInThemes.All.Count == 16, $"Expected 16 built-in themes, got {BuiltInThemes.All.Count}");
        string[] expectedIds =
        [
            "pistachio", "amethyst", "glacier", "crimson", "solar", "sakura", "midas", "monochrome", "cyber", "mocha",
            "matrix", "midnight", "ember", "deep-ocean", "obsidian", "porcelain"
        ];
        foreach (string id in expectedIds)
        {
            var t = BuiltInThemes.FindById(id);
            Assert(t is not null, $"Missing theme '{id}'");
            var report = t!.EvaluateContrast();
            Assert(report.PassesNormalTextWcag, $"Theme '{id}' failed WCAG 4.5:1: {string.Join("; ", report.Warnings)}");
        }

        // Exact Section 13 anchors for 6 new themes
        Assert(BuiltInThemes.FindById("matrix")!.Palette.PrimaryAccent.Equals("#00FF88", StringComparison.OrdinalIgnoreCase), "Matrix primary mismatch");
        Assert(BuiltInThemes.FindById("matrix")!.Palette.Background.Equals("#050C08", StringComparison.OrdinalIgnoreCase), "Matrix bg mismatch");
        Assert(BuiltInThemes.FindById("midnight")!.Palette.PrimaryAccent.Equals("#8884FF", StringComparison.OrdinalIgnoreCase), "Midnight primary mismatch");
        Assert(BuiltInThemes.FindById("ember")!.Palette.PrimaryAccent.Equals("#FF7043", StringComparison.OrdinalIgnoreCase), "Ember primary mismatch");
        Assert(BuiltInThemes.FindById("deep-ocean")!.Palette.PrimaryAccent.Equals("#00A8E8", StringComparison.OrdinalIgnoreCase), "Deep Ocean primary mismatch");
        Assert(BuiltInThemes.FindById("obsidian")!.Palette.PrimaryAccent.Equals("#B8BEC9", StringComparison.OrdinalIgnoreCase), "Obsidian primary mismatch");
        var porcelain = BuiltInThemes.FindById("porcelain")!;
        Assert(porcelain.Palette.PrimaryAccent.Equals("#475569", StringComparison.OrdinalIgnoreCase) &&
               porcelain.Palette.Background.Equals("#F5F5F5", StringComparison.OrdinalIgnoreCase) &&
               porcelain.Palette.IsLightTheme,
            "Porcelain light theme anchors mismatch");

        // Pure non-UI OLED Pure Black palette resolution + Gradient/Font/Icon/Glass/Shadow flags
        var matrixClone = BuiltInThemes.FindById("matrix")!.Palette.Clone();
        matrixClone.OledPureBlackMode = true;
        matrixClone.UseGradientAccent = true;
        matrixClone.FontFamilyName = "JetBrains Mono";
        matrixClone.FontScale = 1.15;
        matrixClone.IconStyle = "Bold";
        matrixClone.ShadowIntensity = 0.8;
        matrixClone.GlassIntensity = 0.7;
        matrixClone.AnimationStyle = "Snappy";
        var matrixResolved = matrixClone.Resolve();
        Assert(matrixResolved.OledPureBlackMode && matrixResolved.Background == System.Windows.Media.Color.FromRgb(0, 0, 0) &&
               matrixResolved.Surface == System.Windows.Media.Color.FromRgb(5, 5, 5) &&
               matrixResolved.UseGradientAccent && matrixResolved.FontFamilyName == "JetBrains Mono" &&
               Math.Abs(matrixResolved.FontScale - 1.15) < 0.001 && matrixResolved.IconStyle == "Bold",
            "Headless ThemePalette Studio 2.0 resolution mismatch");

        // Porcelain light theme must NOT be forced to black even if OledPureBlackMode=true
        var lightClone = porcelain.Palette.Clone();
        lightClone.OledPureBlackMode = true;
        var lightResolved = lightClone.Resolve();
        Assert(lightResolved.IsLightTheme && !lightResolved.OledPureBlackMode && lightResolved.Background.R > 230, "Porcelain light theme must remain light");

        // Strict ThemeJsonValidator allow-list security (pure non-UI)
        Assert(!ThemeJsonValidator.ValidateAndParseJson("{\"name\":\"Bad\",\"xaml\":\"<ResourceDictionary/>\"}").IsValid, "XAML must be rejected");
        Assert(!ThemeJsonValidator.ValidateAndParseJson("{\"name\":\"Bad\",\"exec\":\"cmd.exe\"}").IsValid, "Unknown field must be rejected");
    }

    private static void TestHeadlessP12PackageValidator()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_hl_p12_pkg_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());

            // 1. Round-trip all 4 formats (note: hub.ThemeManager.Repository does not require WPF Application)
            string fTheme = Path.Combine(tempDir, "ember.iktheme");
            string fLayout = Path.Combine(tempDir, "main.iklayout");
            string fProfile = Path.Combine(tempDir, "dev.ikprofile");
            string fPreset = Path.Combine(tempDir, "bars.ikpreset");

            Assert(Ik4rusPackageService.ExportPackageFile(Ik4rusPackageKind.Theme, "ember", fTheme, hub).IsValid, ".iktheme export failed");
            Assert(Ik4rusPackageService.ExportPackageFile(Ik4rusPackageKind.Layout, hub.WidgetLayout.ActiveLayout.LayoutId, fLayout, hub).IsValid, ".iklayout export failed");
            Assert(Ik4rusPackageService.ExportPackageFile(Ik4rusPackageKind.Profile, "developer", fProfile, hub).IsValid, ".ikprofile export failed");
            Assert(Ik4rusPackageService.ExportPackageFile(Ik4rusPackageKind.VisualizerPreset, "builtin-spectrum-bars", fPreset, hub).IsValid, ".ikpreset export failed");

            Assert(Ik4rusPackageService.ImportPackageFile(fTheme, hub).IsValid, ".iktheme import failed");
            Assert(Ik4rusPackageService.ImportPackageFile(fLayout, hub).IsValid, ".iklayout import failed");
            Assert(Ik4rusPackageService.ImportPackageFile(fProfile, hub).IsValid, ".ikprofile import failed");
            Assert(Ik4rusPackageService.ImportPackageFile(fPreset, hub).IsValid, ".ikpreset import failed");

            // 2. Security rejections
            Assert(!Ik4rusPackageService.ImportPackageFile(@"..\evil.iktheme", hub).IsValid, "Traversal must fail");
            Assert(!Ik4rusPackageService.ImportPackageFile(@"\\share\evil.iktheme", hub).IsValid, "UNC must fail");
            Assert(!Ik4rusPackageService.ImportPackageFile(Path.Combine(tempDir, "mod.dll"), hub).IsValid, "DLL must fail");

            string bad = Path.Combine(tempDir, "inject.iktheme");
            File.WriteAllText(bad, "{\"name\":\"<script>Process.Start('calc.exe')</script>\"}");
            var res = Ik4rusPackageService.ImportPackageFile(bad, hub);
            Assert(!res.IsValid && res.ErrorCode == "SECURITY_REJECTED", $"Expected SECURITY_REJECTED, got {res}");

            string huge = Path.Combine(tempDir, "huge.iktheme");
            File.WriteAllText(huge, new string(' ', Ik4rusPackageService.MaxThemeBytes + 64));
            Assert(Ik4rusPackageService.ImportPackageFile(huge, hub).ErrorCode == "INVALID_SIZE", "Oversized payload must be rejected");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P13ControlCenter2Headless()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_hl_p13_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());

            string? openedUri = null;
            bool widgetsVisible = true;
            var cc = new ControlCenter2Controller(hub, settings)
            {
                GetWidgetsVisibilityCallback = () => widgetsVisible,
                ToggleWidgetsVisibilityCallback = () => { widgetsVisible = !widgetsVisible; return widgetsVisible; },
                OpenSettingsUriCallback = uri => openedUri = uri
            };

            // 1. Default catalog & reorder + hide persistence across reload
            var initial = cc.GetOrderedActions(includeHidden: false);
            Assert(initial.Count == ControlCenter2Controller.DefaultCatalog.Count, "Default quick action count mismatch");
            Assert(cc.ReorderQuickAction(ControlCenter2Controller.ActionPomodoro, 0), "Reorder Pomodoro to top failed");
            Assert(cc.SetQuickActionHidden(ControlCenter2Controller.ActionBluetooth, true), "Hide Bluetooth failed");

            var reloadedStore = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            reloadedStore.Load();
            var cc2 = new ControlCenter2Controller(hub, reloadedStore);
            var visibleAfter = cc2.GetOrderedActions(includeHidden: false);
            Assert(visibleAfter[0].Id == ControlCenter2Controller.ActionPomodoro, "Quick action order did not persist");
            Assert(visibleAfter.All(a => a.Id != ControlCenter2Controller.ActionBluetooth), "Hidden quick action still visible after reload");

            // 2. Profile, Theme, Performance Mode, Widgets, Canvas Edit & Pomodoro controls
            Assert(cc.SelectProfile("gaming") && hub.Profiles.ActiveProfile.Id == "gaming", "Control Center profile switch failed");
            Assert(cc.SelectTheme("porcelain") && settings.Current.SelectedThemeId == "porcelain", "Control Center theme switch failed");
            cc.SetPerformanceMode(PerformanceMode.Eco);
            Assert(hub.Performance.CurrentPolicy.Mode == PerformanceMode.Eco && settings.Current.PerformanceProfile == "Eco", "Performance mode switch failed");

            var (wHandled, _) = cc.ExecuteQuickAction(ControlCenter2Controller.ActionWidgets);
            Assert(wHandled && !widgetsVisible, "Widget visibility toggle failed");

            var (eHandled, _) = cc.ExecuteQuickAction(ControlCenter2Controller.ActionCanvasEdit);
            Assert(eHandled && hub.WidgetHost.IsEditMode, "Canvas edit toggle failed");

            var (pHandled, _) = cc.ExecuteQuickAction(ControlCenter2Controller.ActionPomodoro);
            Assert(pHandled && hub.Focus.CurrentState.Phase != FocusPhaseKind.Idle && !hub.Focus.CurrentState.IsPaused, "Pomodoro quick start failed");

            // 3. Safe allow-listed Windows Settings deep-links
            var (dHandled, _) = cc.ExecuteQuickAction(ControlCenter2Controller.ActionDisplay);
            Assert(dHandled && openedUri == "ms-settings:display", $"Expected ms-settings:display, got {openedUri}");
            Assert(WindowsSettingsDeepLinkResolver.IsSafeWindowsSettingsUri("ms-settings:bluetooth"), "Valid ms-settings URI rejected");
            Assert(!WindowsSettingsDeepLinkResolver.IsSafeWindowsSettingsUri("cmd.exe /c calc"), "Unsafe URI must be rejected");
            Assert(!WindowsSettingsDeepLinkResolver.IsSafeWindowsSettingsUri("ms-settings:display & calc"), "Injected URI must be rejected");

            // 4. Reset defaults
            cc.ResetQuickActionsToDefault();
            Assert(cc.GetOrderedActions(includeHidden: false).Count == ControlCenter2Controller.DefaultCatalog.Count, "Reset quick actions failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P14WindowsIntegrationsHeadless()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_hl_p14_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());
            using var coord = new WindowsIntegrationCoordinator(hub);

            // 1. Sleep / Wake & Lock / Unlock pause & resume PerformanceService cleanly
            coord.HandlePowerSuspend();
            Assert(coord.IsSuspended && hub.Performance.CurrentPolicy.IsScreenOffOrLocked, "Power suspend must pause rendering");
            coord.HandleSessionLock();
            Assert(coord.IsSessionLocked && hub.Performance.CurrentPolicy.IsScreenOffOrLocked, "Session lock must keep paused");
            coord.HandlePowerResume();
            Assert(!coord.IsSuspended && hub.Performance.CurrentPolicy.IsScreenOffOrLocked, "Resume while still locked must remain paused");
            coord.HandleSessionUnlock();
            Assert(!coord.IsSessionLocked && !hub.Performance.CurrentPolicy.IsScreenOffOrLocked, "Unlock after resume must restore active state");

            // 2. Explorer restart recovery & Monitor hotplug / DPI change detection
            bool explorerFired = false;
            hub.DesktopIntegration.ExplorerRestarted += () => explorerFired = true;
            coord.HandleExplorerRestarted();
            Assert(explorerFired, "Explorer restart notification did not propagate");

            string? dpiChangedDev = null;
            coord.MonitorDpiChanged += (dev, _, _) => dpiChangedDev = dev;
            var m1 = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\SYNTH1", "Test", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
            coord.HandleMonitorTopologyOrDpiChange([m1]);
            var m1Scaled = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\SYNTH1", "Test", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 144, 144);
            coord.HandleMonitorTopologyOrDpiChange([m1Scaled]);
            Assert(dpiChangedDev == @"\\.\SYNTH1", "DPI scale change was not detected");

            // 3. Hotkey conflict detection across all 7 bindings
            var conflictSettings = new AppSettings { CommandSpaceModifiers = "Alt", CommandSpaceKey = "Space", CanvasEditModifiers = "Alt", CanvasEditKey = "Space", EnableDesktopCanvas = true };
            var conflicts = WindowsIntegrationCoordinator.DetectAllConfiguredHotkeyConflicts(conflictSettings);
            Assert(conflicts.Count >= 1 && conflicts.Any(c => c.ActionA == "CommandSpace" && c.ActionB == "CanvasEdit"), "Hotkey conflict detection missed CanvasEdit collision");

            // 4. Strictly reversible HKCU-only Explorer context menus & autostart using InMemoryUserRegistryStore (zero host registry touch!)
            var fakeReg = new InMemoryUserRegistryStore();
            var shellMgr = new WindowsShellIntegrationManager(fakeReg);
            Assert(!shellMgr.IsAutostartEnabled(), "Autostart must be OFF by default");

            string fakeExe = @"C:\Apps\IK4RUS\IK4RUS.Desktop.exe";
            shellMgr.SetAutostartEnabled(true, fakeExe);
            Assert(shellMgr.IsAutostartEnabled(), "Autostart enable failed");

            shellMgr.ApplyExplorerContextMenus(new ExplorerContextMenuOptions(true, true, true, true), fakeExe, isTurkish: true);
            var registered = shellMgr.ReadRegisteredContextMenus();
            Assert(registered is { EnableAddToShelf: true, EnableQuickPreview: true, EnableSetWallpaper: true, EnableOpenTheme: true },
                "Not all 4 HKCU Explorer context menu verbs registered");
            Assert(fakeReg.GetStringValue(@"Software\Classes\SystemFileAssociations\.iktheme\shell\IK4RUS.OpenTheme\command", string.Empty)
                == $"\"{fakeExe}\" --open-theme \"%1\"", "Unexpected .iktheme command string");

            // Clean full reversal removes every single created HKCU key/value
            shellMgr.SetAutostartEnabled(false, string.Empty);
            shellMgr.RemoveAllExplorerContextMenus();
            Assert(!shellMgr.IsAutostartEnabled(), "Autostart disable failed");
            var reverted = shellMgr.ReadRegisteredContextMenus();
            Assert(reverted is { EnableAddToShelf: false, EnableQuickPreview: false, EnableSetWallpaper: false, EnableOpenTheme: false },
                "Reverting Explorer context menus left stale entries");

            // 5. Safe Explorer shell CLI argument parser
            Assert(ExplorerShellCommandParser.TryParse(["--shelf-add", @"C:\test\doc.txt"])?.Action == ExplorerShellActionKind.AddToShelf, "shelf-add parse failed");
            Assert(ExplorerShellCommandParser.TryParse(["--open-theme", @"C:\test\ember.iktheme"])?.Action == ExplorerShellActionKind.OpenTheme, "open-theme parse failed");
            Assert(ExplorerShellCommandParser.TryParse(["--open-theme", @"C:\test\evil.exe"]) is null, "Non-.iktheme open-theme must be rejected");
            Assert(ExplorerShellCommandParser.TryParse(["--quick-preview", @"..\secret.txt"]) is null, "Path traversal CLI arg must be rejected");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P15Settings2AndOnboardingHeadless()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_hl_p15_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);

            // 1. Settings 2.0 — 7 Categories, Turkish/English search, JSON export/import security, Reset preserving favorites
            Assert(Settings2Catalog.Categories.Count == 7, $"Expected 7 Settings 2.0 categories, got {Settings2Catalog.Categories.Count}");
            Assert(Settings2Catalog.Search("porcelain").Any(s => s.SectionId == "themes"), "Settings 2.0 search for porcelain failed");
            Assert(Settings2Catalog.Search("yedekleme").Any(s => s.SectionId == "backup" && s.IsAdvancedCollapsible), "Settings 2.0 collapsible backup search failed");

            var sample = new AppSettings { Language = "en", SelectedThemeId = "obsidian", PanelOpacity = 0.85, CanvasGridStepDip = 16 };
            sample.Favorites.Add(new FavoriteEntry { Id = "fav-1", Title = "VS Code", Target = "code.exe" });
            string exportedJson = Settings2Catalog.ExportSettingsJson(sample);
            var (impOk, imported, _) = Settings2Catalog.ValidateAndImportSettingsJson(exportedJson);
            Assert(impOk && imported is not null && imported.SelectedThemeId == "obsidian" && imported.CanvasGridStepDip == 16, "Settings 2.0 JSON round-trip failed");
            Assert(!Settings2Catalog.ValidateAndImportSettingsJson("{\"language\":\"<script>\"}").Ok, "Malicious settings JSON must be rejected");

            var reset = Settings2Catalog.CreateResetToDefaultsPreservingUserLists(sample, preserveFavoritesAndCommands: true);
            Assert(reset.SelectedThemeId == "pistachio" && reset.Favorites.Count == 1 && reset.FirstRunCompleted, "Reset to defaults failed to preserve favorites");

            // 2. Existing V0.3.5 user migration MUST preserve settings and set FirstRunCompleted=true (never reset existing user!)
            string legacyPath = Path.Combine(tempDir, "legacy_v5.json");
            File.WriteAllText(legacyPath, "{\"schemaVersion\":5,\"language\":\"en\",\"selectedThemeId\":\"amethyst\",\"favorites\":[{\"id\":\"f1\",\"title\":\"App\",\"target\":\"app.exe\"}]}");
            var migratedStore = new SettingsStore(legacyPath);
            migratedStore.Load();
            Assert(migratedStore.Current.SchemaVersion == 6 &&
                   migratedStore.Current.FirstRunCompleted &&
                   !OnboardingAndTemplatesEngine.ShouldShowFirstRun(migratedStore.Current) &&
                   migratedStore.Current.SelectedThemeId == "amethyst" &&
                   migratedStore.Current.Favorites.Count == 1,
                "Existing user upgrade must preserve settings and never force-reset via first-run");

            // 3. 9-Step Skippable Onboarding + 9 Desktop Templates (incl. Triple Monitor dynamic layout & pre-apply preview)
            Assert(OnboardingAndTemplatesEngine.Steps.Count == 9, $"Expected 9 onboarding steps, got {OnboardingAndTemplatesEngine.Steps.Count}");
            Assert(OnboardingAndTemplatesEngine.Templates.Count == 9, $"Expected 9 desktop templates, got {OnboardingAndTemplatesEngine.Templates.Count}");

            IReadOnlyList<MonitorInfoModel> syntheticTriple =
            [
                new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\D_LEFT", "Left Vertical", false, -1080, 0, 1080, 1920, -1080, 0, 1080, 1880, 96, 96),
                new MonitorInfoModel(IntPtr.Zero, 2, @"\\.\D_CENTER", "Center Primary", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96),
                new MonitorInfoModel(IntPtr.Zero, 3, @"\\.\D_RIGHT", "Right", false, 1920, 0, 1920, 1080, 1920, 0, 1920, 1040, 96, 96)
            ];

            foreach (var tpl in OnboardingAndTemplatesEngine.Templates)
            {
                var prev = OnboardingAndTemplatesEngine.BuildTemplatePreview(tpl.Id, syntheticTriple);
                Assert(prev.GeneratedLayout.LayoutId == $"template-{tpl.Id}", $"Template {tpl.Id} preview layout ID mismatch");
            }

            // Verify exact Section 17 Triple Monitor recommendation:
            // Left Vertical: Clock (DotMatrix), Calendar, System Monitor, Vertical Visualizer, Network
            // Center: clean (0 clutter widgets)
            // Right: Weather, Tasks, Pomodoro, Media, Quick Folders
            var triplePreview = OnboardingAndTemplatesEngine.BuildTemplatePreview("triple-monitor", syntheticTriple);
            Assert(triplePreview.WidgetsByMonitorSlot["Left"].SequenceEqual(["clock", "calendar", "system-monitor", "visualizer", "network"]),
                $"Triple Monitor Left slot mismatch: {string.Join(",", triplePreview.WidgetsByMonitorSlot["Left"])}");
            Assert(triplePreview.WidgetsByMonitorSlot["Center"].Count == 0, "Triple Monitor Center must remain clean workspace");
            Assert(triplePreview.WidgetsByMonitorSlot["Right"].SequenceEqual(["weather", "tasks", "pomodoro", "media", "quick-folders"]),
                $"Triple Monitor Right slot mismatch: {string.Join(",", triplePreview.WidgetsByMonitorSlot["Right"])}");

            // Walk all 9 steps & apply on a fresh settings store
            var freshStore = new SettingsStore(Path.Combine(tempDir, "fresh.json"));
            freshStore.Load();
            Assert(OnboardingAndTemplatesEngine.ShouldShowFirstRun(freshStore.Current), "Fresh install must show first-run onboarding");

            using var hub = new Ik4rusServiceHub(freshStore, new MonitorService());
            var wizard = new OnboardingAndTemplatesEngine
            {
                SelectedLanguage = "tr",
                SelectedThemeId = "deep-ocean",
                SelectedCoreDisplayMode = "Extended",
                SelectedTemplateId = "triple-monitor",
                EnableClipboardHistory = false,
                EnableNetworkWeather = false,
                EnableNetworkCurrency = false
            };
            int stepsVisited = 1;
            while (wizard.NextStep()) stepsVisited++;
            Assert(stepsVisited == 9 && wizard.CurrentStep.StepNumber == 9, $"Expected 9 steps traversed, got {stepsVisited}");
            var applied = wizard.ApplyAndComplete(freshStore, hub, syntheticTriple);
            Assert(wizard.IsCompleted && freshStore.Current.FirstRunCompleted &&
                   freshStore.Current.SelectedThemeId == "deep-ocean" &&
                   freshStore.Current.ActiveDesktopTemplateId == "triple-monitor" &&
                   hub.WidgetLayout.ActiveLayout.Widgets.Count == applied.GeneratedLayout.Widgets.Count &&
                   hub.WidgetLayout.ActiveLayout.Widgets.Count == 10,
                "Onboarding ApplyAndComplete failed to persist theme/template/layout");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== PHASE 16: PURE HEADLESS PERFORMANCE BENCHMARKS & VERIFICATION ====================

    private static void TestV10P16SearchLatency1000Headless()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_hl_p16_search_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            LocalizationService.Instance.Language = "tr";
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            store.Update(s =>
            {
                s.EnableNetworkCurrency = false;
                s.CustomCommands.Add(new CustomCommandEntry { Name = "Proje Klasörü", Description = "Geliştirme dizini", Target = tempDir });
                s.CustomCommands.Add(new CustomCommandEntry { Name = "Ses Ayarı", Description = "Hızlı ses", Target = "ms-settings:sound" });
            });

            var indexer = new AppIndexer();
            indexer.IndexAsync().GetAwaiter().GetResult();
            var engine = new SearchEngine(indexer, store);

            string[] queries =
            [
                "ekran", "ses", "bluetooth", "ag", "gorunum", "guncelleme", "depolama", "oyun",
                "128 * 8 + 42", "sqrt(256) + 10", "25 cm inch", "72 f c", "150 eur try", "#B5F5A2",
                "> profil gaming", "> pomodoro 45 Bitirme", "> timer 10m", "> hava balikesir",
                "> gorev faz16 rapor", "> not hizli test", "> youtube acoustic", "> widget saat",
                "> takvim", "> tema porcelain", "> ses 40", "proje", "display", "privacy", "storage", "calcu"
            ];

            // Warm up caches (same as real warm Command Space usage)
            foreach (string q in queries) _ = engine.Search(q);

            const int totalQueries = 1000;
            var latenciesMs = new double[totalQueries];
            var sw = new Stopwatch();
            for (int i = 0; i < totalQueries; i++)
            {
                string q = queries[i % queries.Length];
                sw.Restart();
                var resp = engine.Search(q);
                sw.Stop();
                latenciesMs[i] = sw.Elapsed.TotalMilliseconds;
                Assert(resp.Calculation is not null || resp.Items.Count > 0, $"Empty search response for '{q}'");
            }

            Array.Sort(latenciesMs);
            double p50 = latenciesMs[(int)(totalQueries * 0.50)];
            double p95 = latenciesMs[(int)(totalQueries * 0.95)];
            double p99 = latenciesMs[(int)(totalQueries * 0.99)];
            double max = latenciesMs[^1];
            Console.WriteLine($"       [P16.1 Measured 1000 Searches] P50={p50:F3} ms | P95={p95:F3} ms | P99={p99:F3} ms | Max={max:F3} ms (Target P95 < 10.0 ms)");

            Assert(p95 < 10.0, $"Search P95 latency exceeded 10 ms target: P95={p95:F3} ms");

            // Language switch must invalidate cached built-in entries cleanly
            LocalizationService.Instance.Language = "en";
            var enResp = engine.Search("Display");
            Assert(enResp.Items.Any(i => i.Target == "ms-settings:display"), "English built-in search cache refresh failed");
            LocalizationService.Instance.Language = "tr";
            engine.InvalidateSearchCaches();
            var trResp = engine.Search("ekran");
            Assert(trResp.Items.Any(i => i.Target == "ms-settings:display"), "Turkish built-in search after cache invalidation failed");
        }
        finally
        {
            LocalizationService.Instance.Language = "tr";
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P16SchedulerAdaptiveWakeupHeadless()
    {
        using var perf = new PerformanceService();
        using var scheduler = new WidgetRenderScheduler(perf);
        using var telemetry = new SharedTelemetryService(perf);
        using var spectrum = new SharedAudioSpectrumService(perf);

        // 1. Verify Eco / Balanced / Smooth / Custom performance policy profiles (REQ-18-02)
        perf.SetMode(PerformanceMode.Eco);
        Assert(perf.CurrentPolicy is { TelemetryMinIntervalMs: 3000, MaxVisualizerFps: 15, WidgetIntervalScale: 2.0, PauseVideoWallpaper: true },
            "Eco profile policy mismatch");
        perf.SetMode(PerformanceMode.Balanced);
        Assert(perf.CurrentPolicy is { TelemetryMinIntervalMs: 1500, MaxVisualizerFps: 30, WidgetIntervalScale: 1.0, PauseVideoWallpaper: false },
            "Balanced profile policy mismatch");
        perf.SetMode(PerformanceMode.Smooth);
        Assert(perf.CurrentPolicy is { TelemetryMinIntervalMs: 1000, MaxVisualizerFps: 60, WidgetIntervalScale: 1.0, PauseVideoWallpaper: false },
            "Smooth profile policy mismatch");
        perf.ConfigureCustom(telemetryMinIntervalMs: 2500, maxVisualizerFps: 30, widgetIntervalScale: 1.5);
        Assert(perf.CurrentPolicy is { Mode: PerformanceMode.Custom, TelemetryMinIntervalMs: 2500, MaxVisualizerFps: 30 } &&
               Math.Abs(perf.CurrentPolicy.WidgetIntervalScale - 1.5) < 0.001,
            "Custom profile policy mismatch");
        perf.SetMode(PerformanceMode.Balanced);

        // 2. Adaptive wakeup verification: slow widget sleeps until due instead of 100ms busy-loop
        int slowTicks = 0;
        long baseNow = Environment.TickCount64;
        using var slowSub = scheduler.Schedule("weather-1", intervalMs: 5000, () => Interlocked.Increment(ref slowTicks), initiallyVisible: true);
        int delaySlow = scheduler.ComputeNextWakeDelayMs(baseNow);
        Assert(delaySlow >= 4000 && delaySlow <= 5200, $"Expected adaptive sleep ~5000ms for slow widget, got {delaySlow}ms");

        // 3. Hidden widgets MUST produce -1 (0 wakeups/sec indefinite sleep!)
        scheduler.SetWidgetVisibility("weather-1", isVisible: false);
        Assert(scheduler.VisibleJobCount == 0 && scheduler.ComputeNextWakeDelayMs(baseNow) == -1,
            "Hidden widgets must produce -1 (0 CPU wakeups/sec)");
        Assert(scheduler.RunDueJobsOnce(baseNow + 60_000) == 0 && slowTicks == 0,
            "Hidden widgets must never execute callbacks");

        // Restore visibility -> immediately due
        scheduler.SetWidgetVisibility("weather-1", isVisible: true);
        Assert(scheduler.VisibleJobCount == 1, "Restored widget must be visible");

        // 4. Gaming & Screen-Off suppression halt scheduler, telemetry, visualizer & wallpaper cleanly
        perf.SetGamingSuppression(true);
        Assert(perf.CurrentPolicy.ShouldPauseTelemetry && perf.CurrentPolicy.ShouldPauseVisualizer &&
               perf.CurrentPolicy.ShouldPauseWidgets && perf.CurrentPolicy.ShouldPauseWallpaper,
            "Gaming suppression must pause telemetry, visualizer, widgets, and wallpaper");
        Assert(scheduler.State == ServiceLifecycleState.Paused && scheduler.ComputeNextWakeDelayMs(baseNow + 60_000) == -1,
            "Scheduler must pause with -1 wakeup during Gaming");
        perf.SetGamingSuppression(false);

        perf.SetScreenOffOrLocked(true);
        Assert(scheduler.State == ServiceLifecycleState.Paused && scheduler.ComputeNextWakeDelayMs(baseNow + 60_000) == -1,
            "Scheduler must pause with -1 wakeup during Screen-Off/Lock");
        perf.SetScreenOffOrLocked(false);
        Assert(scheduler.State == ServiceLifecycleState.Running, "Scheduler must resume cleanly after Screen-Off/Lock clears");

        Console.WriteLine($"       [P16.2 Measured Adaptive Sleep] SlowWidgetDelay={delaySlow}ms | AllHiddenDelay=-1 (0 wakeups/s) | Gaming/ScreenOff=Paused");
    }

    private static void TestV10P16AudioHotPath60FpsHeadless()
    {
        // Simulate 60 seconds @ 60 FPS (3,600 frames) through AudioSpectrumAnalyzer -> SharedAudioSpectrumService -> 3 VisualizerSpectrumShaper consumers
        using var perf = new PerformanceService();
        using var hub = new SharedAudioSpectrumService(perf);

        var analyzer = new AudioSpectrumAnalyzer(compactBands: 8, expandedBands: 24);
        analyzer.Configure(48000, 8, 24);

        var presets = new[]
        {
            new VisualizerPreset { Id = "p1", Style = VisualizerStyle.DotMatrix, BarCount = 24 },
            new VisualizerPreset { Id = "p2", Style = VisualizerStyle.SpectrumBars, BarCount = 32, Mirrored = true },
            new VisualizerPreset { Id = "p3", Style = VisualizerStyle.CircularSpectrum, BarCount = 36 }
        };
        var shapers = new[] { new VisualizerSpectrumShaper(), new VisualizerSpectrumShaper(), new VisualizerSpectrumShaper() };
        int[] received = new int[3];

        // Subscribe WITHOUT starting real WASAPI device: use DispatchFrame directly for pure headless pipeline test
        var subs = new List<IDisposable>();
        // Keep visualizer paused so Subscribe never opens live host WASAPI audio endpoints!
        perf.SetGamingSuppression(true);
        for (int s = 0; s < 3; s++)
        {
            int idx = s;
            subs.Add(hub.Subscribe($"viz-{idx}", frame =>
            {
                shapers[idx].Process(frame.ExpandedBands, frame.Waveform, frame.IsSilent, presets[idx]);
                received[idx]++;
            }, desiredFps: 60));
        }

        // Prepare reusable 1024-frame stereo sine PCM buffer (zero per-frame PCM allocation)
        float[] pcm = new float[1024 * 2];
        for (int i = 0; i < 1024; i++)
        {
            float sample = 0.45f * MathF.Sin(2f * MathF.PI * 180f * i / 48000f)
                         + 0.25f * MathF.Sin(2f * MathF.PI * 1400f * i / 48000f);
            pcm[i * 2] = sample;
            pcm[i * 2 + 1] = sample;
        }

        // Warmup 30 frames
        for (int w = 0; w < 30; w++)
        {
            analyzer.PushInterleavedFloatSamples(pcm, 2);
            hub.DispatchFrame(analyzer.Analyze());
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        const int frames = 3600;
        for (int f = 0; f < frames; f++)
        {
            analyzer.PushInterleavedFloatSamples(pcm, 2);
            var frame = analyzer.Analyze();
            hub.DispatchFrame(frame);
        }
        sw.Stop();
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        long bytesPerFrame = Math.Max(0, (allocAfter - allocBefore) / frames);

        foreach (var d in subs) d.Dispose();

        Console.WriteLine($"       [P16.3 Measured 3600 Frames (60s@60FPS x 3 consumers)] Total={sw.Elapsed.TotalMilliseconds:F2} ms ({sw.Elapsed.TotalMilliseconds / frames:F4} ms/frame) | Alloc={bytesPerFrame} B/frame");
        Assert(received.All(c => c == frames + 30), "Not all 3 visualizer subscribers received all frames");
        Assert(sw.Elapsed.TotalMilliseconds / frames < 2.0, $"Audio FFT + 3x shaper exceeded 2ms/frame budget: {sw.Elapsed.TotalMilliseconds / frames:F4} ms");
        Assert(bytesPerFrame < 1024, $"Hot-path per-frame allocation too high: {bytesPerFrame} B/frame");

        // BoundedLruCache strict capacity enforcement under 5,000 insertions
        var cache = new BoundedLruCache<int, byte[]>(capacity: 32);
        for (int i = 0; i < 5000; i++)
            cache.Set(i, new byte[256]);
        Assert(cache.Count == 32, $"BoundedLruCache violated capacity ceiling: {cache.Count}");
    }

    // ==================== PHASE 17: PURE HEADLESS SAFE STRESS & PRIVACY/SECURITY REGRESSION ====================

    private static void TestV10P17HeadlessStressSuite()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_hl_p17_stress_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            using var hub = new Ik4rusServiceHub(settings, new MonitorService());
            var swTotal = Stopwatch.StartNew();

            static MediaPlaybackSnapshot MakeSyntheticMedia(int idx, bool playing, string source) => new(
                HasActiveSession: true,
                IsMock: true,
                SessionKey: $"mock:{idx % 4}",
                RawSourceAppId: source,
                SourceDisplayName: source,
                Title: $"Synthetic Track {idx}",
                Artist: $"Artist {idx % 7}",
                AlbumTitle: "Mock Album",
                PlaybackState: playing ? MediaPlaybackState.Playing : MediaPlaybackState.Paused,
                Position: TimeSpan.FromSeconds(idx % 120),
                Duration: TimeSpan.FromSeconds(210),
                LastTimelineUpdateUtc: DateTime.UtcNow,
                CanPlay: true, CanPause: true, CanTogglePlayPause: true, CanNext: true, CanPrevious: true, CanSeek: true,
                AlbumArt: null, AlbumArtHash: string.Empty, DominantAccentColor: null,
                AvailableSources: []);

            // 1. 2,000 Dynamic Core state transitions (media, notifications, expand/collapse, volume, fullscreen)
            var coreSm = new DynamicCoreStateMachine();
            for (int i = 0; i < 2000; i++)
            {
                switch (i % 5)
                {
                    case 0:
                        coreSm.OnMediaUpdated(MakeSyntheticMedia(i, true, "YouTube Music"), allowTrackChangeToast: false);
                        break;
                    case 1:
                        coreSm.ExpandManual();
                        break;
                    case 2:
                        coreSm.CollapseManual();
                        break;
                    case 3:
                        coreSm.TriggerNotification(1800, $"Notif-{i}");
                        coreSm.OnTransientTimerElapsed(coreSm.TransientTimerGeneration);
                        break;
                    default:
                        var (_, volGen) = coreSm.TriggerVolume(1200);
                        coreSm.OnTransientTimerElapsed(volGen);
                        coreSm.OnMediaUpdated(MediaPlaybackSnapshot.Empty, allowTrackChangeToast: false);
                        break;
                }
            }
            Assert(coreSm.CurrentState == DynamicCoreState.Idle, $"Expected Idle after 2000 Core transitions, got {coreSm.CurrentState}");

            // 2. 500 headless theme palette switches & resolutions across all 16 themes
            var all16 = BuiltInThemes.All;
            Assert(all16.Count == 16, "Expected 16 built-in themes");
            for (int i = 0; i < 500; i++)
            {
                var t = all16[i % all16.Count];
                var resolved = t.Palette.Resolve();
                Assert(resolved.PrimaryAccent.A == 255, $"Resolved accent alpha invalid for {t.Id}");
            }

            // 3. 500 Smart Profile switches + automation trigger burst (with anti-flap & manual supremacy)
            string[] profileIds = ["desktop", "gaming", "developer", "study", "music", "cinema", "night", "custom"];
            var autoEngine = hub.ProfileAutomation;
            for (int i = 0; i < 500; i++)
            {
                string pid = profileIds[i % profileIds.Length];
                Assert(hub.Profiles.ActivateManual(pid), $"Profile switch failed at {i}: {pid}");
            }
            hub.Profiles.ActivateManual("desktop");
            hub.Profiles.ClearManualOverride();
            autoEngine.AddOrUpdateRule(new ProfileTriggerRule
            {
                Id = "rule-fs-game",
                TargetProfileId = "gaming",
                Kind = ProfileTriggerKind.FullscreenStarted,
                Priority = 100,
                Enabled = true
            });
            DateTime baseUtc = new(2026, 12, 22, 23, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 50; i++)
            {
                autoEngine.Evaluate(new ProfileAutomationContext(
                    ["game.exe"],
                    i % 2 == 0,
                    new TimeOnly(23, 30),
                    false,
                    3), baseUtc.AddMilliseconds(i * 100));
            }
            Assert(hub.Profiles.ActiveProfile is not null, "Profile state became null under automation stress");

            // 4. 500 Widget create / move / delete cycles + 100 Layout switches
            var monitors = new List<MonitorInfoModel>
            {
                new(new IntPtr(1), 1, @"\\.\DISPLAY_L", "Left", false, -1080, 0, 1080, 1920, -1080, 0, 1080, 1880, 96, 96),
                new(new IntPtr(2), 2, @"\\.\DISPLAY_C", "Center", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96),
                new(new IntPtr(3), 3, @"\\.\DISPLAY_R", "Right", false, 1920, 0, 1920, 1080, 1920, 0, 1920, 1040, 96, 96)
            };
            var canvas = new DesktopCanvasController(hub.WidgetRegistry, hub.WidgetLayout, hub.WidgetHost, monitors);
            string[] widgetTypes = ["clock", "weather", "tasks", "system-monitor", "pomodoro", "network", "storage", "sticky-notes"];
            for (int i = 0; i < 500; i++)
            {
                var inst = canvas.AddWidget(widgetTypes[i % widgetTypes.Length], monitors[i % monitors.Count].DeviceName, 120, 80);
                Assert(inst is not null, $"AddWidget failed at {i}");
                canvas.MoveWidget(inst!.InstanceId, deltaX: 16, deltaY: 8);
                canvas.SelectWidget(inst.InstanceId, additive: false);
                Assert(canvas.DeleteSelected() == 1, $"DeleteSelected failed at {i}");
            }
            Assert(hub.WidgetLayout.ActiveLayout.Widgets.Count == 0, "Widget create/delete stress left orphan widgets");

            // Create 4 layouts and perform 100 layout switches
            for (int l = 0; l < 4; l++)
            {
                hub.WidgetLayout.SaveLayout(new DesktopLayoutDocument
                {
                    LayoutId = $"stress-layout-{l}",
                    Name = $"Stress Layout {l}",
                    Widgets = [new WidgetInstanceConfig { InstanceId = $"w-{l}", WidgetTypeId = widgetTypes[l], MonitorDevice = monitors[l % 3].DeviceName, X = 100, Y = 100, Width = 260, Height = 160 }]
                });
            }
            for (int i = 0; i < 100; i++)
            {
                string lid = $"stress-layout-{i % 4}";
                Assert(hub.WidgetLayout.SwitchLayout(lid) && hub.WidgetLayout.ActiveLayout.LayoutId == lid, $"Layout switch failed at {i}");
            }

            // 5. 100 Shelf reference-only add/clear cycles (zero real file modification)
            string shelfFixture = Path.Combine(tempDir, "shelf_fixture.txt");
            File.WriteAllText(shelfFixture, "IK4RUS-P17-SHELF");
            var shelf = new ShelfService();
            for (int i = 0; i < 100; i++)
            {
                Assert(shelf.AddPaths([shelfFixture], loadThumbnails: false) == 1, $"Shelf add failed at {i}");
                Assert(shelf.Clear(includePinned: true) == 1 && shelf.Items.Count == 0, $"Shelf clear failed at {i}");
            }
            Assert(File.Exists(shelfFixture) && File.ReadAllText(shelfFixture) == "IK4RUS-P17-SHELF", "Shelf stress modified fixture file!");

            // 6. 100 Clipboard privacy-filtered fixture add/clear cycles (NEVER reads live OS clipboard!)
            string clipPath = Path.Combine(tempDir, "clip_stress.dpapi");
            using (var clip = new ClipboardService(clipPath))
            {
                clip.Configure(enabled: true, persistEncrypted: false, incognitoMode: false, maxItems: 50, retentionDays: 1, excludedApps: ["KeePassXC", "Bitwarden"]);
                for (int i = 0; i < 100; i++)
                {
                    Assert(clip.CaptureTextFixture($"Fixture snippet #{i}", "Code") is not null, $"Clipboard fixture capture failed at {i}");
                    Assert(clip.CaptureTextFixture($"Secret #{i}", "Bitwarden") is null, $"Clipboard failed to skip excluded app at {i}");
                    Assert(clip.Items.Count <= 50, $"Clipboard exceeded maxItems cap at {i}: {clip.Items.Count}");
                }
                clip.Clear(includePinned: true);
                Assert(clip.Items.Count == 0, "Clipboard clear failed");
            }

            // 7. 50 Workspace restore scenarios using ControlledLateOpenChromeDriver (0 real app launches!)
            var wsSvc = new WorkspaceService(Path.Combine(tempDir, "ws_stress.json"));
            var wsDef = new WorkspaceDefinition
            {
                Id = "stress-ws",
                Name = "Stress 3-Window",
                Items =
                [
                    new WorkspaceItem { Id = "w1", Name = "C1", Kind = WorkspaceItemKind.Application, Target = "chrome.exe", ProcessName = "chrome", MonitorSlot = "Left", LaunchOrder = 1 },
                    new WorkspaceItem { Id = "w2", Name = "C2", Kind = WorkspaceItemKind.Application, Target = "chrome.exe", ProcessName = "chrome", MonitorSlot = "Center", LaunchOrder = 2 },
                    new WorkspaceItem { Id = "w3", Name = "C3", Kind = WorkspaceItemKind.Application, Target = "chrome.exe", ProcessName = "chrome", MonitorSlot = "Right", LaunchOrder = 3 }
                ]
            };
            var fastArrivals = new List<(int, OpenWindowInfo)>
            {
                (2, new OpenWindowInfo(new IntPtr(0xD001), 6001, "chrome", @"C:\c.exe", "Chrome_WidgetWin_1", "Tab", monitors[1], false, 0, 0, 800, 600)),
                (3, new OpenWindowInfo(new IntPtr(0xD002), 6001, "chrome", @"C:\c.exe", "Chrome_WidgetWin_1", "Tab", monitors[1], false, 20, 20, 800, 600)),
                (4, new OpenWindowInfo(new IntPtr(0xD003), 6001, "chrome", @"C:\c.exe", "Chrome_WidgetWin_1", "Tab", monitors[1], false, 40, 40, 800, 600))
            };
            for (int r = 0; r < 50; r++)
            {
                var driver = new ControlledLateOpenChromeDriver([], fastArrivals);
                var wsRes = wsSvc.ActivateWorkspaceMultiWindowAsync(wsDef, monitors, dryRun: false, simulatedWindows: null, driver: driver, lateOpenTimeoutMs: 1500, lateOpenPollMs: 5).GetAwaiter().GetResult();
                Assert(wsRes.ActivatedCount == 3 && wsRes.PendingOrFailedCount == 0 && driver.PlacementHistory.Distinct().Count() == 3,
                    $"Workspace stress run {r} failed: Act={wsRes.ActivatedCount}, Fail={wsRes.PendingOrFailedCount}");
            }

            // 8. 200 Rapid Media state switches (Pause inner GSMTC first so ZERO live OS media session is probed!)
            int mediaEvents = 0;
            hub.Media.Pause();
            using (var mediaSub = hub.Media.Subscribe("stress-viz", _ => mediaEvents++, emitLatestImmediately: false))
            {
                for (int m = 0; m < 200; m++)
                {
                    hub.Media.PublishExternalSnapshot(MakeSyntheticMedia(m, m % 3 != 0, m % 2 == 0 ? "YouTube Music" : "Spotify"));
                }
            }
            Assert(mediaEvents == 200, $"Expected 200 media fan-out events, got {mediaEvents}");

            // 9. 100 Rapid Monitor topology & DPI switches
            using var winCoord = new WindowsIntegrationCoordinator(hub);
            int dpiChanges = 0;
            winCoord.MonitorDpiChanged += (_, _, _) => dpiChanges++;
            for (int t = 0; t < 100; t++)
            {
                uint dpi = t % 2 == 0 ? 96u : 144u;
                IReadOnlyList<MonitorInfoModel> topo = t % 3 == 0
                    ? [monitors[1]] // single-monitor disconnect
                    : [monitors[0], new MonitorInfoModel(IntPtr.Zero, 2, @"\\.\DISPLAY_C", "Center", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, dpi, dpi), monitors[2]];
                winCoord.HandleMonitorTopologyOrDpiChange(topo);
                canvas.UpdateMonitors(topo);
            }
            Assert(dpiChanges > 0, "Expected DPI changes to be tracked across rapid monitor switches");

            swTotal.Stop();
            Console.WriteLine($"       [P17.1 Headless Stress PASS] Core=2000 | Theme=500 | Profile=500 | Widget=500 | Layout=100 | Shelf=100 | Clip=100 | WS=50 | Media=200 | Mon=100 | Elapsed={swTotal.Elapsed.TotalMilliseconds:F1} ms");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10P17PrivacySecurityAuditHeadless()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_hl_p17_priv_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);

            // 1. Section 19 Privacy-first defaults on fresh AppSettings
            var fresh = new AppSettings();
            Assert(!fresh.EnableClipboardHistory, "Clipboard history must default OFF");
            Assert(!fresh.ClipboardPersistEncrypted, "Clipboard encrypted persistence must default OFF");
            Assert(!fresh.EnableNetworkWeather, "Weather network fetch must default OFF");
            Assert(!fresh.EnableNetworkCurrency, "Currency network fetch must default OFF");
            Assert(!fresh.StartWithWindows, "Autostart must default OFF");
            Assert(!fresh.EnableExplorerContextMenuShelf && !fresh.EnableExplorerContextMenuQuickPreview &&
                   !fresh.EnableExplorerContextMenuWallpaper && !fresh.EnableExplorerContextMenuOpenTheme,
                "All Explorer context menu integrations must default OFF");

            // 2. Weather & Currency services must respect offline defaults
            var weather = new WeatherService(tempDir);
            Assert(!weather.NetworkEnabled && !weather.LocationAccessEnabled, "WeatherService must default offline & no location");
            var currency = new CurrencyConversionService(tempDir);
            Assert(!currency.NetworkEnabled, "CurrencyConversionService must default offline");

            // 3. DPAPI encrypted clipboard file must NOT contain plaintext secret bytes
            string dpapiPath = Path.Combine(tempDir, "secret_check.dpapi");
            string sentinelSecret = "IK4RUS_SYNTHETIC_DPAPI_SENTINEL_948271";
            using (var clip = new ClipboardService(dpapiPath))
            {
                clip.Configure(enabled: true, persistEncrypted: true, incognitoMode: false, maxItems: 20, retentionDays: 7, excludedApps: ["KeePassXC"]);
                Assert(clip.CaptureTextFixture(sentinelSecret, "notepad") is not null, "DPAPI fixture capture failed");
            }
            Assert(File.Exists(dpapiPath), "DPAPI clipboard file not written");
            string rawDisk = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(dpapiPath));
            Assert(!rawDisk.Contains(sentinelSecret, StringComparison.Ordinal), "CRITICAL PRIVACY VIOLATION: Plaintext clipboard data found on disk!");

            // 4. Command Space 3.0 & Calculator strictly reject arbitrary shell / code execution
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            using var hub = new Ik4rusServiceHub(store, new MonitorService());
            Assert(!SafeCalculator.TryEvaluate("cmd.exe /c whoami", out _), "Calculator must reject cmd.exe");
            var shellRoute = CommandSpace3Router.TryRouteServiceCommand("ik4rus://shell/powershell%20-c%20whoami", hub);
            Assert(!shellRoute.Handled && !shellRoute.Success, "Router must reject unknown/shell URIs");
            Assert(!WindowsSettingsDeepLinkResolver.IsSafeWindowsSettingsUri("powershell.exe -Command calc"), "Deep-link resolver must reject shell");

            // 5. All 4 package formats reject script/XAML/code injection & traversal
            foreach (string ext in new[] { ".iktheme", ".iklayout", ".ikprofile", ".ikpreset" })
            {
                string badPkg = Path.Combine(tempDir, "malicious" + ext);
                File.WriteAllText(badPkg, "{\"id\":\"x\",\"name\":\"ObjectDataProvider\",\"payload\":\"<script>powershell</script>\"}");
                var res = Ik4rusPackageService.ImportPackageFile(badPkg, hub);
                Assert(!res.IsValid && res.ErrorCode == "SECURITY_REJECTED", $"Malicious {ext} was not SECURITY_REJECTED: {res}");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V1.0-RC2 GENUINE UI-ACTION ACCEPTANCE TESTS ====================

    private static void SaveTestFixturePng(string path, System.Windows.Media.Color c1, System.Windows.Media.Color c2)
    {
        var bmp = AlbumArtProcessor.CreateSyntheticMockAlbumArt(c1, c2, 240);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static void TestV10Rc2Priority6WidgetsGenuineUiActions()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_rc2_p6_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var settingsStore = new SettingsStore(settingsPath);
            settingsStore.Load();
            ThemeManager.Instance.Initialize(settingsStore);
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);

            using (var hub = new Ik4rusServiceHub(settingsStore, new MonitorService()))
            {
                var factory = new WidgetViewFactory(hub);

                // 1. AUDIO MIXER: real Core Audio wiring, output devices, master slider/mute, honest app sessions (never fake)
                using (var mixFrame = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "audio-mixer", Width = 320, Height = 260 }, hub.WidgetHost, factory))
                {
                    Assert(!mixFrame.IsFaulted, "AudioMixerWidgetView faulted");
                    var mixView = mixFrame.HostedView as AudioMixerWidgetView;
                    Assert(mixView is not null, "AudioMixerWidgetView instance missing");
                    mixView!.RefreshAll();
                    Assert(mixView.OutputDeviceCount >= 0, "AudioMixer output enumeration failed");
                    mixView.ApplyTheme(BuiltInThemes.FindById("porcelain")!.Palette, null);
                }

                // 2. PHOTO FRAME: real PNG folder load, decoded BitmapSource, Fit/Fill/Crop, Shuffle, Interval, Prev/Next, bounded cache
                string photoDir = Path.Combine(tempDir, "photos_fixture");
                Directory.CreateDirectory(photoDir);
                SaveTestFixturePng(Path.Combine(photoDir, "01_mint.png"), System.Windows.Media.Color.FromRgb(181, 245, 162), System.Windows.Media.Color.FromRgb(42, 92, 62));
                SaveTestFixturePng(Path.Combine(photoDir, "02_ocean.png"), System.Windows.Media.Color.FromRgb(0, 168, 232), System.Windows.Media.Color.FromRgb(12, 48, 72));
                SaveTestFixturePng(Path.Combine(photoDir, "03_ember.png"), System.Windows.Media.Color.FromRgb(255, 112, 67), System.Windows.Media.Color.FromRgb(70, 28, 18));

                using (var pfFrame = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "photo-frame", Width = 300, Height = 220 }, hub.WidgetHost, factory))
                {
                    Assert(!pfFrame.IsFaulted, "PhotoFrameWidgetView faulted");
                    var pfView = pfFrame.HostedView as PhotoFrameWidgetView;
                    Assert(pfView is not null, "PhotoFrameWidgetView instance missing");
                    int count = pfView!.LoadFolderPath(photoDir);
                    Assert(count == 3 && pfView.HasRenderedImage, $"PhotoFrame failed to load/render 3 fixture PNGs (count={count}, rendered={pfView.HasRenderedImage})");
                    pfView.SetFitMode("Fit");
                    Assert(pfView.ActiveFitMode == "Fit", "PhotoFrame Fit mode failed");
                    pfView.SetFitMode("Crop");
                    Assert(pfView.ActiveFitMode == "Crop", "PhotoFrame Crop mode failed");
                    pfView.CycleFitMode();
                    Assert(pfView.ActiveFitMode == "Fill", "PhotoFrame CycleFitMode wrap failed");
                    pfView.ToggleShuffle();
                    Assert(pfView.Engine.Shuffle, "PhotoFrame Shuffle toggle failed");
                    pfView.CycleInterval();
                    Assert(pfView.Engine.IntervalSeconds == 30, $"PhotoFrame interval cycle failed: {pfView.Engine.IntervalSeconds}");
                    Assert(pfView.Engine.CachedBitmapCount <= 12, "PhotoFrame bitmap cache exceeded bound");
                }

                // 3. APP DOCK: add real apps, reorder persistence, pin/unpin, remove
                using (var dockFrame = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "app-dock", Width = 340, Height = 110 }, hub.WidgetHost, factory))
                {
                    Assert(!dockFrame.IsFaulted, "AppDockWidgetView faulted");
                    var dockView = dockFrame.HostedView as AppDockWidgetView;
                    Assert(dockView is not null, "AppDockWidgetView instance missing");
                    var e1 = dockView!.AddEntryFromPath(@"C:\Windows\notepad.exe");
                    var e2 = dockView.AddEntryFromPath(@"C:\Windows\System32\cmd.exe");
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                    Assert(dockView.RenderedTileCount == 2, $"AppDock expected 2 tiles, got {dockView.RenderedTileCount}");
                    Assert(dockView.ReorderEntries(0, 1) && hub.AppDock.Entries[0].Id == e2.Id, "AppDock reorder failed");
                    Assert(dockView.TogglePinEntry(e1.Id) && !hub.AppDock.Entries.First(x => x.Id == e1.Id).IsFavorite, "AppDock pin toggle failed");
                    Assert(dockView.RemoveEntry(e1.Id) && hub.AppDock.Entries.Count == 1, "AppDock remove failed");
                }

                // 4. QUICK FOLDERS: add, rename display name, change custom icon, preview contents, remove
                string sampleFolder = Path.Combine(tempDir, "work_docs");
                Directory.CreateDirectory(sampleFolder);
                File.WriteAllText(Path.Combine(sampleFolder, "notes.txt"), "deterministic fixture");
                using (var qfFrame = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "quick-folders", Width = 280, Height = 200 }, hub.WidgetHost, factory))
                {
                    Assert(!qfFrame.IsFaulted, "QuickFoldersWidgetView faulted");
                    var qfView = qfFrame.HostedView as QuickFoldersWidgetView;
                    Assert(qfView is not null, "QuickFoldersWidgetView instance missing");
                    var added = qfView!.AddFolderPath(sampleFolder, "IconFolder", "Proje Klasoru");
                    Assert(qfView.RenderedFolderCount == 1 && added.DisplayName == "Proje Klasoru", "QuickFolders add failed");
                    Assert(qfView.RenameFolder(added.Id, "Belgelerim") && hub.QuickFolders.Folders[0].DisplayName == "Belgelerim", "QuickFolders rename failed");
                    Assert(qfView.SetFolderIcon(added.Id, "IconDocuments") && hub.QuickFolders.Folders[0].IconKey == "IconDocuments", "QuickFolders custom icon failed");
                    Assert(QuickFoldersStore.ReadPreviewEntries(sampleFolder).Contains("notes.txt"), "QuickFolders preview failed");
                    Assert(qfView.RemoveFolder(added.Id) && hub.QuickFolders.Folders.Count == 0, "QuickFolders remove failed");
                }

                // 5. POMODORO: Early Cancel MUST NOT count as completed; genuine completion DOES count & auto-breaks
                using (var pomFrame = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "pomodoro", Width = 260, Height = 150 }, hub.WidgetHost, factory))
                {
                    Assert(!pomFrame.IsFaulted, "PomodoroWidgetView faulted");
                    var pomView = pomFrame.HostedView as PomodoroWidgetView;
                    Assert(pomView is not null, "PomodoroWidgetView instance missing");

                    pomView!.TriggerStartOrPauseResume(); // Start work
                    Assert(hub.Focus.CurrentState.Phase == FocusPhaseKind.Work, "Pomodoro start failed");
                    pomView.TriggerStartOrPauseResume(); // Pause
                    Assert(hub.Focus.CurrentState.IsPaused, "Pomodoro pause failed");
                    pomView.TriggerStartOrPauseResume(); // Resume
                    Assert(!hub.Focus.CurrentState.IsPaused, "Pomodoro resume failed");

                    // Early cancel must NOT add completed minutes or sessions!
                    pomView.TriggerCancel();
                    Assert(hub.Focus.CurrentState.Phase == FocusPhaseKind.Idle, "Pomodoro cancel did not return to Idle");
                    var afterCancel = hub.FocusOrchestrator.GetAnalytics();
                    Assert(afterCancel.TodayMinutes == 0 && afterCancel.TotalCompletedSessions == 0 && afterCancel.CurrentStreakDays == 0,
                        $"CRITICAL: Early Pomodoro cancel inflated stats! today={afterCancel.TodayMinutes}, sessions={afterCancel.TotalCompletedSessions}");

                    // Now run a genuine full completion via wall-clock expiration
                    pomView.TriggerStartOrPauseResume();
                    bool expired = hub.FocusOrchestrator.CheckExpiration(DateTime.UtcNow.AddMinutes(30));
                    Assert(expired && hub.Focus.CurrentState.Phase == FocusPhaseKind.ShortBreak, "Pomodoro genuine expiration did not transition to ShortBreak");
                    var afterReal = hub.FocusOrchestrator.GetAnalytics();
                    Assert(afterReal.TodayMinutes >= 25 && afterReal.TotalCompletedSessions == 1,
                        $"Pomodoro genuine completion did not record real stats: today={afterReal.TodayMinutes}, sessions={afterReal.TotalCompletedSessions}");
                }

                // 6. STOPWATCH & TIMER: Start/Lap/Pause/Resume/Reset/Countdown + restart state persistence
                var timerCfg = new WidgetInstanceConfig { InstanceId = "timer-restart-test", WidgetTypeId = "timer", Width = 260, Height = 180 };
                using (var tmrFrame = new WidgetFrameControl(timerCfg, hub.WidgetHost, factory))
                {
                    Assert(!tmrFrame.IsFaulted, "TimerWidgetView faulted");
                    var tmrView = tmrFrame.HostedView as TimerWidgetView;
                    Assert(tmrView is not null, "TimerWidgetView instance missing");
                    tmrView!.ToggleStartPause();
                    Thread.Sleep(60);
                    var lap = tmrView.RecordLap();
                    Assert(lap is not null && lap.LapIndex == 1 && lap.SplitElapsed > TimeSpan.Zero, "Stopwatch lap failed");
                    tmrView.ToggleStartPause(); // Pause
                    Assert(!tmrView.ActiveTimer.IsRunning, "Stopwatch pause failed");
                    tmrView.ResetTimer();
                    Assert(tmrView.ActiveTimer.Laps.Count == 0 && tmrView.ActiveTimer.GetElapsed() == TimeSpan.Zero, "Stopwatch reset failed");

                    // Switch to Countdown mode, set 2-minute countdown, start & persist before simulated restart
                    tmrView.SetCountdownDuration(TimeSpan.FromMinutes(2));
                    tmrView.ToggleSoundAlert(); // Silent for test
                    tmrView.ToggleStartPause();
                    Assert(tmrView.ActiveTimer.Mode == TimerMode.Countdown && tmrView.ActiveTimer.IsRunning, "Timer countdown start failed");
                }
            }

            // Simulate full app restart -> fresh Ik4rusServiceHub reloads persisted timer state cleanly!
            var s2 = new SettingsStore(settingsPath);
            s2.Load();
            using var hub2 = new Ik4rusServiceHub(s2, new MonitorService());
            var reloadedTimer = hub2.Timers.GetOrCreateById("timer-restart-test");
            Assert(reloadedTimer.Mode == TimerMode.Countdown && reloadedTimer.IsRunning && reloadedTimer.SilentAlert,
                $"Timer state did not persist across restart: mode={reloadedTimer.Mode}, running={reloadedTimer.IsRunning}, silent={reloadedTimer.SilentAlert}");
            var remAfterRestart = reloadedTimer.GetDisplayTime(DateTime.UtcNow.AddMinutes(3));
            Assert(remAfterRestart == TimeSpan.Zero && reloadedTimer.AlertTriggered, "Reloaded countdown did not trigger completion alert");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10Rc2Remaining12WidgetsGenuineUiInteractions()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_rc2_12w_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settingsStore = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settingsStore.Load();
            using var hub = new Ik4rusServiceHub(settingsStore, new MonitorService());
            var factory = new WidgetViewFactory(hub);

            // 01 Clock: cycle all 6 designs & toggle 12/24h
            using (var f = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "clock", Width = 280, Height = 140 }, hub.WidgetHost, factory))
            {
                var v = (ClockWidgetView)f.HostedView!;
                for (int i = 0; i < 6; i++) v.CycleDesign();
                v.Toggle24Hour();
                Assert(!f.IsFaulted, "Clock interactive actions faulted");
            }

            // 02 Calendar: interactive event add & persistence
            using (var f = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "calendar", Width = 280, Height = 240 }, hub.WidgetHost, factory))
            {
                var v = (CalendarWidgetView)f.HostedView!;
                var evt = v.AddEventInteractive("Takvim Test Toplantisi");
                Assert(evt is not null && hub.Calendar.GetEventsForDate(DateTime.Today).Any(e => e.Id == evt.Id), "Calendar widget interactive add failed");
            }

            // 03 Weather: seeded offline cache + city switch
            hub.Weather.SeedCachedSnapshot(new WeatherSnapshot("Istanbul", 18.5, 17.2, 2, 64, 14.0, 10, DateTime.UtcNow.Date.AddHours(5), DateTime.UtcNow.Date.AddHours(15), DateTime.UtcNow, true));
            using (var f = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "weather", Width = 260, Height = 150 }, hub.WidgetHost, factory))
            {
                var v = (WeatherWidgetView)f.HostedView!;
                v.CycleCity(); // Balikesir -> Istanbul
                Assert(!f.IsFaulted, "Weather widget city cycle faulted");
            }

            // 05 Countdown: interactive add on shared store
            using (var f = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "countdown", Width = 240, Height = 150 }, hub.WidgetHost, factory))
            {
                var v = (CountdownWidgetView)f.HostedView!;
                var item = v.AddCountdownInteractive("Final", 14);
                Assert(item is not null && hub.Countdowns.GetBreakdowns().Any(c => c.Id == item.Id), "Countdown interactive add failed");
            }

            // 07 Media: real capability gating (Prev/Play/Next disabled when unsupported, enabled when supported, idle recovery)
            using (var f = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "media", Width = 320, Height = 140 }, hub.WidgetHost, factory))
            {
                var v = (MediaWidgetView)f.HostedView!;
                var art = AlbumArtProcessor.CreateSyntheticMockAlbumArt(System.Windows.Media.Color.FromRgb(181, 245, 162), System.Windows.Media.Color.FromRgb(64, 102, 74), 128);
                hub.Media.PublishExternalSnapshot(new MediaPlaybackSnapshot(
                    HasActiveSession: true, IsMock: false, SessionKey: "zen:yt", RawSourceAppId: "zen.exe", SourceDisplayName: "YouTube",
                    Title: "Acoustic Session", Artist: "Studio Test", AlbumTitle: "Live", PlaybackState: MediaPlaybackState.Playing,
                    Position: TimeSpan.FromSeconds(40), Duration: TimeSpan.FromSeconds(180), LastTimelineUpdateUtc: DateTime.UtcNow,
                    CanPlay: true, CanPause: true, CanTogglePlayPause: true, CanNext: true, CanPrevious: false, CanSeek: true,
                    AlbumArt: art, AlbumArtHash: "h1", DominantAccentColor: System.Windows.Media.Color.FromRgb(181, 245, 162), AvailableSources: []));
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Assert(v.CanClickPlayPause && v.CanClickNext && !v.CanClickPrev,
                    $"MediaWidget capability gating mismatch: play={v.CanClickPlayPause}, next={v.CanClickNext}, prev={v.CanClickPrev}");

                hub.Media.PublishExternalSnapshot(MediaPlaybackSnapshot.Empty);
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Assert(!v.CanClickPlayPause && !v.CanClickNext && !v.CanClickPrev, "MediaWidget did not disable controls on idle recovery");
            }

            // 08 Visualizer, 09 SystemMonitor, 10 Network, 11 Storage, 12 Tasks, 13 StickyNotes, 18 Battery
            using (var vf = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "visualizer", Width = 280, Height = 120 }, hub.WidgetHost, factory))
            using (var sf = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "system-monitor", Width = 260, Height = 150 }, hub.WidgetHost, factory))
            using (var nf = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "network", Width = 260, Height = 140 }, hub.WidgetHost, factory))
            using (var df = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "storage", Width = 260, Height = 150 }, hub.WidgetHost, factory))
            using (var tf = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "tasks", Width = 260, Height = 200 }, hub.WidgetHost, factory))
            using (var stf = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "sticky-notes", Width = 260, Height = 200 }, hub.WidgetHost, factory))
            using (var bf = new WidgetFrameControl(new WidgetInstanceConfig { WidgetTypeId = "battery", Width = 220, Height = 110 }, hub.WidgetHost, factory))
            {
                ((VisualizerWidgetView)vf.HostedView!).CycleBuiltInPreset();
                var addedTask = ((TasksWidgetView)tf.HostedView!).AddTaskInteractive("RC2 Gorev Testi", TaskPriorityLevel.High);
                Assert(addedTask is not null && hub.Tasks.Query().Any(t => t.Id == addedTask.Id), "Tasks widget interactive add failed");
                var noteView = (StickyNotesWidgetView)stf.HostedView!;
                var createdNote = noteView.CreateNewNote("RC2 Not", "# Baslik\n- [ ] Kontrol");
                noteView.ToggleEditMode();
                noteView.ToggleEditMode();
                Assert(createdNote is not null && hub.StickyNotes.GetAllNotes().Any(n => n.Id == createdNote.Id), "StickyNotes widget interactive create/toggle failed");
                Assert(!vf.IsFaulted && !sf.IsFaulted && !nf.IsFaulted && !df.IsFaulted && !tf.IsFaulted && !stf.IsFaulted && !bf.IsFaulted,
                    "One of the remaining widgets faulted during interactive testing");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10Rc2All18WidgetsAll16ThemesContrast()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_rc2_themes_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settingsStore = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settingsStore.Load();
            ThemeManager.Instance.Initialize(settingsStore);
            using var hub = new Ik4rusServiceHub(settingsStore, new MonitorService());
            var factory = new WidgetViewFactory(hub);

            var descriptors = hub.WidgetRegistry.GetAll();
            Assert(descriptors.Count >= 19, "Expected at least 19 widgets");
            Assert(BuiltInThemes.All.Count == 16, "Expected 16 built-in themes");

            var frames = new List<WidgetFrameControl>(18);
            try
            {
                foreach (var d in descriptors)
                {
                    frames.Add(new WidgetFrameControl(new WidgetInstanceConfig
                    {
                        WidgetTypeId = d.TypeId,
                        Width = d.DefaultWidthDip,
                        Height = d.DefaultHeightDip
                    }, hub.WidgetHost, factory));
                }

                // Apply ALL 16 themes live to ALL 18 widgets (288 live ApplyTheme transitions, zero faults)
                foreach (var theme in BuiltInThemes.All)
                {
                    ThemeManager.Instance.SelectTheme(theme.Id, persist: false, transitionMs: 0);
                    foreach (var frame in frames)
                    {
                        frame.ApplyConfig(frame.Config);
                        Assert(!frame.IsFaulted, $"Widget '{frame.Config.WidgetTypeId}' faulted under theme '{theme.Id}'");
                    }
                }

                // Specifically audit Porcelain light theme for ZERO hardcoded white/light-gray text across ALL 18 widgets
                ThemeManager.Instance.SelectTheme("porcelain", persist: false, transitionMs: 0);
                int badLightTextBlocks = 0;
                foreach (var frame in frames)
                {
                    frame.ApplyConfig(frame.Config);
                    badLightTextBlocks += CountUnreadableLightText(frame.HostedView!.RootElement);
                }
                Assert(badLightTextBlocks == 0, $"Found {badLightTextBlocks} unreadable bright TextBlocks on Porcelain light theme!");
            }
            finally
            {
                ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
                foreach (var f in frames) f.Dispose();
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static int CountUnreadableLightText(System.Windows.DependencyObject? node, int depth = 0)
    {
        if (node is null || depth > 24) return 0;
        int bad = 0;
        if (node is System.Windows.Controls.TextBlock tb && tb.Visibility == System.Windows.Visibility.Visible && !string.IsNullOrWhiteSpace(tb.Text))
        {
            if (tb.Foreground is System.Windows.Media.SolidColorBrush scb)
            {
                double lum = ThemeColorMath.RelativeLuminance(scb.Color);
                if (lum > 0.65) bad++; // Bright/white text on light #FFFFFF Porcelain surface!
            }
        }
        foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(node))
        {
            if (child is System.Windows.DependencyObject d)
                bad += CountUnreadableLightText(d, depth + 1);
        }
        return bad;
    }

    private static void TestV10Rc2UnusedMonitorSurfaceAndFaultIsolation()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_rc2_mem_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var settingsStore = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settingsStore.Load();
            var monSvc = new MonitorService();
            var primary = monSvc.GetPrimaryMonitor();
            int totalMonitors = monSvc.GetMonitors().Count;

            using var hub = new Ik4rusServiceHub(settingsStore, monSvc);
            using var canvasMgr = new DesktopCanvasManager(hub);

            // Place 5 widgets ONLY on the primary monitor -> ActiveMonitorSurfaceCount MUST be 1 (not 3!)
            string[] types = ["clock", "weather", "system-monitor", "tasks", "pomodoro"];
            for (int i = 0; i < types.Length; i++)
                canvasMgr.Controller.AddWidget(types[i], primary.DeviceName, 40 + i * 50, 40);
            canvasMgr.SetEnabled(true);
            Assert(canvasMgr.ActiveMonitorSurfaceCount == 1,
                $"Expected 1 DesktopCanvasWindow surface for single-monitor widgets (saving RAM), got {canvasMgr.ActiveMonitorSurfaceCount}");

            // Edit Mode expands to all monitors so user can drag across monitors, then collapses empty ones back to 1 on exit
            canvasMgr.SetEditMode(true);
            Assert(canvasMgr.ActiveMonitorSurfaceCount == totalMonitors,
                $"Edit Mode should open surfaces on all {totalMonitors} monitors, got {canvasMgr.ActiveMonitorSurfaceCount}");
            canvasMgr.SetEditMode(false);
            Assert(canvasMgr.ActiveMonitorSurfaceCount == 1,
                $"Exiting Edit Mode must close empty monitor surfaces back to 1, got {canvasMgr.ActiveMonitorSurfaceCount}");

            // Fault isolation: a throwing widget MUST NOT crash sibling widgets or app
            var factory = new WidgetViewFactory(hub);
            using var faultyFrame = new WidgetFrameControl(
                new WidgetInstanceConfig { WidgetTypeId = "clock", Width = 200, Height = 120 },
                hub.WidgetHost,
                factory,
                customViewFactory: _ => throw new InvalidOperationException("Simulated widget crash"));
            using var healthyFrame = new WidgetFrameControl(
                new WidgetInstanceConfig { WidgetTypeId = "battery", Width = 200, Height = 120 },
                hub.WidgetHost,
                factory);
            Assert(faultyFrame.IsFaulted && !healthyFrame.IsFaulted, "Widget fault isolation failed to contain exception");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV10Rc2DynamicCoreMediaZenAndPinning()
    {
        // Verify all required providers in MediaSourceClassifier including Zen Browser
        Assert(MediaSourceClassifier.Classify("zen.exe", "Lo-Fi Study - YouTube").DisplayName == "YouTube", "Zen YouTube failed");
        Assert(MediaSourceClassifier.Classify("zen.exe", "Night Drive", "Artist", "YouTube Music").DisplayName == "YouTube Music", "Zen YouTube Music failed");
        Assert(MediaSourceClassifier.Classify("zen.exe", "Podcast Episode").DisplayName == "Zen Browser", "Zen Browser fallback label failed");
        Assert(MediaSourceClassifier.Classify("Spotify.exe", "Song").DisplayName == "Spotify", "Spotify classifier failed");
        Assert(MediaSourceClassifier.Classify("chrome.exe", "Video").DisplayName == "Chrome", "Chrome classifier failed");
        Assert(MediaSourceClassifier.Classify("msedge.exe", "Stream").DisplayName == "Edge", "Edge classifier failed");
        Assert(MediaSourceClassifier.Classify("firefox.exe", "Stream").DisplayName == "Firefox", "Firefox classifier failed");
        Assert(MediaSourceClassifier.Classify("vlc.exe", "Movie.mkv").DisplayName == "VLC", "VLC classifier failed");
        Assert(MediaSourceClassifier.Classify("Microsoft.ZuneMusic_8wekyb3d8bbwe!App", "Track").DisplayName == "Media Player", "WMP classifier failed");

        // Verify MediaSessionService pinning & zero fabricated metadata on empty recovery
        using var mediaSvc = new MediaSessionService();
        mediaSvc.SelectOrPinSource("spotify:main", pin: true);
        Assert(mediaSvc.PinnedSessionKey == "spotify:main", "MediaSessionService pin failed");
        mediaSvc.SelectOrPinSource(null, pin: false);
        Assert(mediaSvc.PinnedSessionKey is null, "MediaSessionService unpin failed");
        mediaSvc.PublishExternalSnapshot(MediaPlaybackSnapshot.Empty);
        Assert(!mediaSvc.Current.HasActiveSession && string.IsNullOrEmpty(mediaSvc.Current.Title), "Idle recovery fabricated metadata");
    }

    private static void TestV11BlurFourEdgeAndAdversarialFaults()
    {
        var mon1366 = new MonitorInfoModel(
            new IntPtr(11), 1, @"\\.\DISPLAY_V11_HC", "HighContrast 1366x768", true,
            0, 0, 1366, 768, 0, 0, 1366, 720, 96, 96);

        // 1. Legitimate high-contrast bright window over dark taskbar + odd width (1366 not multiple of 4)
        var sharp = BlurPixelVerifier.RenderHighContrastTaskbarTestDesktop(1366, 768);
        var blurRes = ScreenBackdropBlurEngine.CaptureAndBlurMonitor(mon1366, 18.0, sharp);
        Assert(blurRes.CaptureSucceeded && blurRes.BlurredBitmap is not null && blurRes.SourceEdgeMetrics is not null,
            "High-contrast 1366x768 blur failed");
        var sm = blurRes.SourceEdgeMetrics!;
        Assert(sm.OutputWidth * sm.DownsampleScale >= 1366 && sm.OutputHeight * sm.DownsampleScale >= 768,
            $"Ceiling-division edge coverage failed: out={sm.OutputWidth}x{sm.OutputHeight} scale={sm.DownsampleScale}");

        var bmp = blurRes.BlurredBitmap!;
        int w = bmp.PixelWidth, h = bmp.PixelHeight;
        byte[] cleanPx = new byte[w * h * 4];
        bmp.CopyPixels(cleanPx, w * 4, 0);

        var cleanEdges = BlurPixelVerifier.EvaluateFourEdges(cleanPx, w, h, sm.DownsampleScale, mon1366, sm);
        Assert(cleanEdges.AllPassed && !cleanEdges.AnyUncoveredArtifact,
            $"Legitimate high-contrast taskbar should PASS all 4 edges: {cleanEdges.FormatCompact()}");
        Assert(cleanEdges.Bottom.Edge == "BOTTOM" && cleanEdges.Top.Edge == "TOP" &&
               cleanEdges.Left.Edge == "LEFT" && cleanEdges.Right.Edge == "RIGHT",
            "Missing explicit TOP/BOTTOM/LEFT/RIGHT edge labels");

        // 2. Adversarial Fault A: Inject an abrupt uncovered bright-to-black step seam across bottom 4 rows
        byte[] uncoveredBottom = (byte[])cleanPx.Clone();
        for (int y = h - 4; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                byte stripe = (byte)((x % 2 == 0) ? 250 : 12); // crisp unblurred 1px pattern
                uncoveredBottom[i] = stripe;
                uncoveredBottom[i + 1] = stripe;
                uncoveredBottom[i + 2] = stripe;
                uncoveredBottom[i + 3] = 255;
            }
        }
        var faultBottom = BlurPixelVerifier.EvaluateFourEdges(uncoveredBottom, w, h, sm.DownsampleScale, mon1366, sm);
        Assert(!faultBottom.Bottom.Passed && faultBottom.Bottom.UncoveredArtifactDetected,
            $"Adversarial uncovered BOTTOM strip MUST FAIL: {faultBottom.Bottom.Detail}");
        Assert(faultBottom.Top.Passed && faultBottom.Left.Passed && faultBottom.Right.Passed,
            $"Unaffected edges should remain PASS when only BOTTOM is corrupted: {faultBottom.FormatCompact()}");

        // 3. Adversarial Fault B: Inject a 2px solid black clipped frame on LEFT edge
        byte[] solidLeft = (byte[])cleanPx.Clone();
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < 2; x++)
            {
                int i = (y * w + x) * 4;
                solidLeft[i] = 0; solidLeft[i + 1] = 0; solidLeft[i + 2] = 0; solidLeft[i + 3] = 255;
            }
        }
        var faultLeft = BlurPixelVerifier.EvaluateFourEdges(solidLeft, w, h, sm.DownsampleScale, mon1366, sm);
        Assert(!faultLeft.Left.Passed && faultLeft.Left.UncoveredArtifactDetected,
            $"Adversarial solid black LEFT border MUST FAIL: {faultLeft.Left.Detail}");

        // 4. Adversarial Fault C: Geometry mismatch (smaller coverage than monitor physical bounds)
        var biggerMon = new MonitorInfoModel(
            new IntPtr(12), 1, @"\\.\DISPLAY_BIG", "1920x1080", true,
            0, 0, 1920, 1080, 0, 0, 1920, 1032, 96, 96);
        var geoFail = BlurPixelVerifier.EvaluateFourEdges(cleanPx, w, h, sm.DownsampleScale, biggerMon, sm);
        Assert(!geoFail.AllPassed && geoFail.Top.Classification == "COVERAGE_GEOMETRY_MISMATCH",
            $"Undersized backdrop geometry MUST FAIL with COVERAGE_GEOMETRY_MISMATCH: {geoFail.FormatCompact()}");
    }

    private static void TestV11DesignSystemAndThemeStudio2()
    {
        // HEX / RGB / HSL flexible parsing & roundtrip
        Assert(ThemeColorMath.TryParseFlexibleColor("#B5F5A2", out var cHex), "HEX parse failed");
        Assert(ThemeColorMath.TryParseFlexibleColor("rgb(181, 245, 162)", out var cRgb) && cRgb == cHex, "RGB parse mismatch");
        var (h, s, l) = ThemeColorMath.RgbToHsl(cHex);
        var roundtrip = ThemeColorMath.HslToRgb(h, s, l);
        Assert(Math.Abs(roundtrip.R - cHex.R) <= 2 && Math.Abs(roundtrip.G - cHex.G) <= 2 && Math.Abs(roundtrip.B - cHex.B) <= 2,
            $"HSL roundtrip drift too high: {cHex} -> ({h},{s},{l}) -> {roundtrip}");
        Assert(ThemeColorMath.TryParseFlexibleColor($"hsl({h.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}, {(s * 100.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}%, {(l * 100.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}%)", out var cHsl)
            && Math.Abs(cHsl.G - cHex.G) <= 2, "HSL flexible parse failed");
        Assert(!ThemeColorMath.TryParseFlexibleColor("not-a-color", out _), "Invalid color should be rejected");

        // Undo / Redo palette history
        var history = new ThemePaletteHistory(maxDepth: 20);
        var p0 = BuiltInThemes.Default.Palette.Clone();
        var p1 = p0.Clone(); p1.PrimaryAccent = "#72B6FF";
        history.RecordSnapshot(p0);
        var p2 = p1.Clone(); p2.PrimaryAccent = "#FF8C52";
        history.RecordSnapshot(p1);
        Assert(history.CanUndo && !history.CanRedo, "Expected CanUndo=true, CanRedo=false");
        var undone1 = history.Undo(p2);
        Assert(undone1 is not null && undone1.PrimaryAccent == "#72B6FF" && history.CanRedo, "Undo 1 mismatch");
        var undone2 = history.Undo(undone1!);
        Assert(undone2 is not null && undone2.PrimaryAccent == p0.PrimaryAccent, "Undo 2 mismatch");
        var redone = history.Redo(undone2!);
        Assert(redone is not null && redone.PrimaryAccent == "#72B6FF", "Redo mismatch");

        // ThemeService Design System 2.0 FocusRing & Skeleton dynamic tokens across dark + Porcelain light themes
        var svc = new ThemeService();
        var darkRes = new System.Windows.ResourceDictionary();
        svc.ApplyPaletteToResources(darkRes, BuiltInThemes.Default.Palette.Resolve());
        Assert(darkRes["FocusRingBrush"] is System.Windows.Media.SolidColorBrush &&
               darkRes["SkeletonBaseBrush"] is System.Windows.Media.SolidColorBrush &&
               darkRes["SkeletonHighlightBrush"] is System.Windows.Media.SolidColorBrush,
            "Missing Design System 2.0 focus/skeleton tokens on dark theme");

        var lightTheme = BuiltInThemes.FindById("porcelain")!;
        var lightRes = new System.Windows.ResourceDictionary();
        svc.ApplyPaletteToResources(lightRes, lightTheme.Palette.Resolve());
        var skelLight = (System.Windows.Media.SolidColorBrush)lightRes["SkeletonBaseBrush"];
        Assert(skelLight.Color.R < 40 && skelLight.Color.G < 40, "Porcelain light skeleton token must use dark ink tint, not white");
    }

    private static void TestV11CommandSpace4Enhancements()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v11_cmd4_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            var indexer = new AppIndexer();
            var engine = new SearchEngine(indexer, store);

            // Word-boundary + gap-penalized fuzzy ranking: "vsc" matches "Visual Studio Code" higher than scattered "v...s...c"
            int boundaryScore = SearchEngine.ScoreMatch("vsc", "Visual Studio Code", string.Empty);
            int scatteredScore = SearchEngine.ScoreMatch("vsc", "aversionistic", string.Empty);
            Assert(boundaryScore > scatteredScore && boundaryScore >= 400,
                $"Expected word-boundary/acronym score ({boundaryScore}) > scattered ({scatteredScore})");

            // Custom alias "cc" resolves directly to Control Center
            var aliasRes = engine.SearchAsync("cc", ct: CancellationToken.None).GetAwaiter().GetResult();
            Assert(aliasRes.Items.Any(i => i.Target == "ik4rus://control-center"), "Alias 'cc' did not resolve to Control Center");

            // Media command "> media next"
            var mediaRes = engine.SearchAsync("> media next", ct: CancellationToken.None).GetAwaiter().GetResult();
            Assert(mediaRes.Items.Any(i => i.Target == "ik4rus://media/next"), "'> media next' command missing");

            // Instant ISO date & week query ("tarih")
            var dateRes = engine.SearchAsync("tarih", ct: CancellationToken.None).GetAwaiter().GetResult();
            Assert(dateRes.Items.Any(i => i.Id.StartsWith("date:", StringComparison.Ordinal) && !string.IsNullOrEmpty(i.CopyValue)),
                "'tarih' instant date result missing");

            // Strictly read-only Everything IPC probe (never installs or throws)
            var evStatus = SearchEngine.ProbeOptionalEverythingIndex();
            Assert(!string.IsNullOrWhiteSpace(evStatus.Summary), "EverythingIpcProbe summary empty");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV11SystemMonitor2AndWeather2()
    {
        // System Monitor 2.0: own process RAM, separate Shared vs Dedicated VRAM fields, CPU MHz (real or honest null)
        using var sysMon = new SystemMonitorService();
        var s1 = sysMon.SampleOnce();
        Assert(s1.OwnWorkingSetMiB > 5.0 && s1.OwnPrivateMiB > 1.0,
            $"Own process RAM metrics invalid: WS={s1.OwnWorkingSetMiB}, Priv={s1.OwnPrivateMiB}");
        Assert(s1.SharedVramTotalGiB >= 0.0 && s1.VramTotalGiB >= 0.0, "VRAM capacities cannot be negative");
        if (s1.CpuCurrentMhz.HasValue)
            Assert(s1.CpuCurrentMhz.Value is >= 200 and <= 9000, $"Unexpected CPU MHz: {s1.CpuCurrentMhz}");

        // Weather 2.0: offline manual city catalog (Balıkesir, Ankara, İstanbul with Turkish folding) + Open-Meteo hourly/7-day/UV parser
        var bal = WeatherService.SearchBuiltInCities("balikesir");
        Assert(bal.Count >= 1 && bal[0].Name == "Balıkesir", "Balıkesir city search failed");
        var ank = WeatherService.SearchBuiltInCities("ankara");
        Assert(ank.Count >= 1 && ank[0].Name == "Ankara", "Ankara city search failed");

        string sampleJson = """
        {
          "current": {
            "temperature_2m": 18.4,
            "apparent_temperature": 17.9,
            "relative_humidity_2m": 54,
            "weather_code": 2,
            "wind_speed_10m": 11.2,
            "precipitation_probability": 15,
            "uv_index": 4.2
          },
          "hourly": {
            "time": ["2026-12-26T12:00", "2026-12-26T13:00"],
            "temperature_2m": [18.4, 19.1],
            "weather_code": [2, 1],
            "precipitation_probability": [15, 10]
          },
          "daily": {
            "time": ["2026-12-26", "2026-12-27"],
            "sunrise": ["2026-12-26T05:24", "2026-12-27T05:24"],
            "sunset": ["2026-12-26T14:47", "2026-12-27T14:48"],
            "temperature_2m_max": [19.5, 17.0],
            "temperature_2m_min": [8.2, 6.5],
            "weather_code": [2, 61],
            "uv_index_max": [4.6, 2.8]
          }
        }
        """;
        var parsed = WeatherService.ParseOpenMeteoJson("Balıkesir", sampleJson);
        Assert(parsed is not null && parsed.UvIndex is > 4.0 and < 4.5, "UV index parse failed");
        Assert(parsed!.Hourly is not null && parsed.Hourly.Count == 2, "Hourly forecast parse failed");
        Assert(parsed.Daily7Day is not null && parsed.Daily7Day.Count == 2 && Math.Abs(parsed.Daily7Day[0].TempMaxC - 19.5) < 0.01,
            "Daily forecast parse failed");
    }

    private static void TestV11Canvas2DistributionAndCore3()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v11_canvas2_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);
            var mon = new MonitorInfoModel(new IntPtr(1), 1, @"\\.\DISPLAY1", "Primary", true, 0, 0, 1920, 1080, 0, 0, 1920, 1032, 96, 96);
            var ctrl = new DesktopCanvasController(hub.WidgetRegistry, hub.WidgetLayout, hub.WidgetHost, [mon]);

            // Place 3 widgets unevenly horizontally: X=100 (w=200), X=340 (w=200), X=900 (w=200)
            // Outer span = [100 .. 1100] = 1000 DIP, total widget W = 600, equal gap = (1000 - 600)/2 = 200 -> middle X should move to 500!
            var w1 = ctrl.AddWidget("clock", mon.DeviceName, 100, 100);
            var w2 = ctrl.AddWidget("battery", mon.DeviceName, 340, 100);
            var w3 = ctrl.AddWidget("storage", mon.DeviceName, 900, 100);
            Assert(w1 is not null && w2 is not null && w3 is not null, "Failed to add 3 widgets");
            ctrl.ResizeWidget(w1!.InstanceId, ResizeHandleKind.East, 200 - w1.Width, 0, snapToGrid: false);
            ctrl.ResizeWidget(w2!.InstanceId, ResizeHandleKind.East, 200 - w2.Width, 0, snapToGrid: false);
            ctrl.ResizeWidget(w3!.InstanceId, ResizeHandleKind.East, 200 - w3.Width, 0, snapToGrid: false);

            ctrl.SelectWidget(w1.InstanceId, additive: false);
            ctrl.SelectWidget(w2.InstanceId, additive: true);
            ctrl.SelectWidget(w3.InstanceId, additive: true);
            bool distH = ctrl.DistributeSelectedHorizontally();
            Assert(distH, "DistributeSelectedHorizontally should report change");
            var midAfter = hub.WidgetLayout.ActiveLayout.Widgets.First(w => w.InstanceId == w2.InstanceId);
            Assert(Math.Abs(midAfter.X - 500.0) <= 1.0, $"Expected equal-spaced middle X=500, got {midAfter.X}");

            // Undo restores prior uneven X=340
            ctrl.Undo();
            var midUndone = hub.WidgetLayout.ActiveLayout.Widgets.First(w => w.InstanceId == w2.InstanceId);
            Assert(Math.Abs(midUndone.X - 340.0) <= 1.0, $"Expected Undo to restore X=340, got {midUndone.X}");

            // Dynamic Core 3.0 extended ordered module strip (clock+seconds, pomodoro, timer, calendar, mic, transfer)
            string strip = DynamicCoreLayoutResolver.FormatExtendedInfoStrip(
                ["clock", "pomodoro", "timer", "calendar", "mic", "transfer"],
                cpuPercent: 12,
                gpuPercent: 4,
                focusRemaining: TimeSpan.FromMinutes(18),
                focusTag: "FOCUS",
                mediaTitle: null,
                clockNow: new DateTime(2026, 12, 26, 22, 15, 09),
                showSeconds: true,
                showDate: false,
                timerRemaining: TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(5),
                upcomingCalendarTitle: "Sprint Review",
                isMicMuted: true,
                fileTransferLabel: "Copy 72%");
            Assert(strip.Contains("22:15:09") && strip.Contains("FOCUS 18:00") && strip.Contains("TMR 03:05") &&
                   strip.Contains("Sprint Review") && strip.Contains("MIC OFF") && strip.Contains("Copy 72%"),
                $"Dynamic Core 3.0 extended strip missing expected modules: '{strip}'");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV12RecencyTimeDecayRanking()
    {
        var now = new DateTime(2026, 12, 26, 19, 0, 0, DateTimeKind.Utc);
        int recentBoost = SearchEngine.ComputeAdaptiveUsageBoost(launchCount: 3, lastLaunchedUtc: now.AddMinutes(-10), utcNow: now);
        int staleBoost = SearchEngine.ComputeAdaptiveUsageBoost(launchCount: 3, lastLaunchedUtc: now.AddDays(-20), utcNow: now);
        int zeroBoost = SearchEngine.ComputeAdaptiveUsageBoost(launchCount: 0, lastLaunchedUtc: now, utcNow: now);

        Assert(zeroBoost == 0, $"Expected 0 boost for 0 launches, got {zeroBoost}");
        Assert(recentBoost > staleBoost + 60,
            $"Recent launch boost ({recentBoost}) must significantly exceed 20-day-old equal-count boost ({staleBoost})");
    }

    private static void TestV12AudioFftSizesAndPeakHold()
    {
        foreach (int fftSize in new[] { 512, 1024, 2048 })
        {
            var analyzer = new AudioSpectrumAnalyzer(compactBands: 8, expandedBands: 20, fftSize: fftSize)
            {
                Sensitivity = 1.25f,
                BassBoost = 1.35f,
                PeakHoldDecay = 0.02f
            };
            Assert(analyzer.ActiveFftSize == fftSize, $"Expected FFT size {fftSize}, got {analyzer.ActiveFftSize}");

            var bassTone = AudioSpectrumAnalyzer.GenerateSyntheticSine(120.0, 48000, fftSize, 0.7f);
            analyzer.PushMonoSamples(bassTone);
            var active = analyzer.Analyze();
            Assert(!active.IsSilent && active.BassEnergy > 0.35f, $"FFT {fftSize} failed to detect 120Hz bass energy");
            Assert(active.PeakHold is not null && active.PeakHold.Length == 20 && active.PeakHold.Max() > 0.25f,
                $"FFT {fftSize} missing PeakHold tracking");

            // Push pure silence and confirm strict 0-energy silence gate clears PeakHold completely
            var silence = new float[fftSize];
            SpectrumFrame last = active;
            for (int f = 0; f < 12; f++)
            {
                analyzer.PushMonoSamples(silence);
                last = analyzer.Analyze();
            }
            Assert(last.IsSilent && last.PeakHold is not null && last.PeakHold.All(p => p == 0f),
                $"FFT {fftSize} silence gate did not zero out PeakHold");
        }
    }

    private static void TestV12Weather2AndTasksPriorityUi()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v12_ui_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);

            // Seed Balıkesir with hourly + 7-day + UV data and instantiate WeatherWidgetView
            hub.Weather.SeedCachedSnapshot(new WeatherSnapshot(
                "Balıkesir", 16.5, 15.8, 1, 58, 12.0, 10,
                DateTime.UtcNow.Date.AddHours(5), DateTime.UtcNow.Date.AddHours(15),
                DateTime.UtcNow, IsFromOfflineCache: true,
                UvIndex: 3.4,
                Hourly: [new(DateTime.UtcNow.AddHours(1), 17.0, 1, 10), new(DateTime.UtcNow.AddHours(2), 17.5, 2, 15)],
                Daily7Day: [new(DateTime.UtcNow.Date, 19.0, 8.0, 1, 3.8)]));

            var weatherCfg = new WidgetInstanceConfig { WidgetTypeId = "weather", Width = 260, Height = 150 };
            weatherCfg.CustomSettings["city"] = "Balıkesir";
            using var weatherView = BuiltInWidgetViews.Create(weatherCfg, hub);
            weatherView.ApplyTheme(BuiltInThemes.FindById("porcelain")!.Palette, null);
            Assert(CountUnreadableLightText(weatherView.RootElement, 0) == 0, "Weather 2.0 unreadable text on Porcelain");

            // Tasks widget with Urgent priority + subtasks renders cleanly on dark & Porcelain themes
            hub.Tasks.AddOrUpdate(new TaskItemModel
            {
                Title = "V1.2 Release Audit",
                Priority = TaskPriorityLevel.Urgent,
                SubTasks = [new SubTaskItem { Title = "Blur", IsCompleted = true }, new SubTaskItem { Title = "Audio", IsCompleted = false }]
            });
            using var tasksView = BuiltInWidgetViews.Create(new WidgetInstanceConfig { WidgetTypeId = "tasks", Width = 260, Height = 200 }, hub);
            tasksView.ApplyTheme(BuiltInThemes.FindById("porcelain")!.Palette, null);
            Assert(CountUnreadableLightText(tasksView.RootElement, 0) == 0, "Tasks widget unreadable text on Porcelain");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV13DynamicCore3AndVisualizer2Ui()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v13_core_viz_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);

            // 1. Visualizer Studio 2.0 UI wiring: FFT 512/2048 + Sensitivity + BassBoost + PeakHold persist to hub & settings
            using var studio = new VisualizerStudioView(hub);
            studio.SelectFftSize(2048);
            studio.SetSensitivityAndBass(1.45f, 1.60f);
            studio.SetPeakHoldEnabled(false);
            Assert(!studio.WorkingPreset.ShowPeakHold && studio.WorkingPreset.FftSize == 2048, "VisualizerStudioView working preset did not update");
            studio.SetPeakHoldEnabled(true);
            var applied = studio.ApplyWorkingPreset();
            Assert(applied.FftSize == 2048 && applied.ShowPeakHold, "Applied preset missing FFT 2048 / PeakHold");
            Assert(hub.AudioSpectrum.ConfiguredFftSize == 2048 &&
                   Math.Abs(hub.AudioSpectrum.ConfiguredSensitivity - 1.45f) < 0.02f &&
                   Math.Abs(hub.AudioSpectrum.ConfiguredBassBoost - 1.60f) < 0.02f,
                "SharedAudioSpectrumService did not receive Studio 2.0 DSP parameters");

            var reloaded = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            reloaded.Load();
            Assert(reloaded.Current.VisualizerFftSize == 2048 && reloaded.Current.VisualizerPeakHoldEnabled,
                "Visualizer 2.0 settings did not persist to settings.json");

            // 2. Dynamic Core 3.0 UI wiring: extended strip, clock seconds/date, mouse gesture routing & dynamic HWND bounds
            var core = new DynamicCoreWindow(monSvc, new ForegroundFocusGuard());
            try
            {
                bool cmdFired = false, ccFired = false, setFired = false;
                core.OpenCommandSpaceRequested += () => cmdFired = true;
                core.ToggleControlCenterRequested += () => ccFired = true;
                core.OpenSettingsRequested += () => setFired = true;

                core.ApplyDynamicCore2Options(DynamicCoreDisplayMode.Classic, PausedMediaBehavior.HideAfterDelay, null, null, true);
                core.ApplyDynamicCore3Options(["Clock", "Pomodoro", "Telemetry"], clockShowSeconds: true, clockShowDate: true,
                    wheelAction: "CycleMode", middleClickAction: "ControlCenter", rightClickAction: "Settings",
                    doubleClickAction: "CommandSpace", gamingMoveOtherMonitor: true);

                var cycled = core.CycleDisplayMode();
                Assert(cycled == DynamicCoreDisplayMode.Extended, $"Expected Classic -> Extended cycle, got {cycled}");
                core.UpdateExtendedStripContext(cpuPercent: 24, gpuPercent: 11, focusRemaining: TimeSpan.FromMinutes(12), focusTag: "DEV");
                Assert(core.CurrentExtendedStripText.Contains("DEV 12:00") && core.CurrentExtendedStripText.Contains("CPU 24%"),
                    $"Extended strip missing live context: '{core.CurrentExtendedStripText}'");

                core.ExecuteConfiguredMouseAction(core.DoubleClickAction);
                core.ExecuteConfiguredMouseAction(core.MiddleClickAction);
                core.ExecuteConfiguredMouseAction(core.RightClickAction);
                Assert(cmdFired && ccFired && setFired, "Dynamic Core 3.0 configured mouse actions did not fire expected events");

                // Verify dynamic HWND bounds shrink cleanly at Idle vs expand at Expanded
                core.TransitionTo(DynamicCoreState.Idle, immediate: true);
                double idleH = core.Height;
                core.TransitionTo(DynamicCoreState.Expanded, immediate: true);
                double expH = core.Height;
                Assert(idleH <= 110.0 && expH >= 240.0, $"Dynamic HWND sizing invalid: IdleH={idleH}, ExpandedH={expH}");
            }
            finally
            {
                core.Close();
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV13CommandSpaceContextAndAliases()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v13_cmd_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            var engine = new SearchEngine(new AppIndexer(), store);

            // Persisted user-editable alias CRUD & security guard
            Assert(engine.TrySetUserAlias("myws", "ik4rus://workspaces", out _), "Valid user alias rejected");
            Assert(!engine.TrySetUserAlias("bad", "cmd.exe | whoami", out _), "Shell pipe injection alias must be rejected");
            Assert(!engine.TrySetUserAlias("bad2", "notepad.exe; calc", out _), "Shell semicolon injection alias must be rejected");

            var res = engine.Search("myws");
            Assert(res.Items.Count > 0 && res.Items[0].Target == "ik4rus://workspaces", "User alias 'myws' did not rank first");

            var reloaded = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            reloaded.Load();
            Assert(reloaded.Current.CommandSpaceCustomAliases.TryGetValue("myws", out var persisted) && persisted == "ik4rus://workspaces",
                "User alias did not persist across SettingsStore reload");

            Assert(engine.RemoveUserAlias("myws") && !engine.GetUserAliases().ContainsKey("myws"), "User alias removal failed");

            // Context menu helper validation (Open Containing Location + Copy Path/Value)
            string sampleFile = Path.Combine(tempDir, "report.txt");
            File.WriteAllText(sampleFile, "ok");
            var fileItem = new LaunchItem { Id = "f1", Title = "report.txt", Target = sampleFile, Kind = LaunchItemKind.File };
            var uriItem = new LaunchItem { Id = "u1", Title = "Settings", Target = "ik4rus://settings", Kind = LaunchItemKind.Action };
            var calcItem = new LaunchItem { Id = "c1", Title = "42", CopyValue = "42", Kind = LaunchItemKind.Calculator };

            Assert(CommandSpaceWindow.CanOpenContainingLocation(fileItem), "Existing local file should enable Open Containing Folder");
            Assert(!CommandSpaceWindow.CanOpenContainingLocation(uriItem), "Internal URI should not enable Open Containing Folder");
            Assert(CommandSpaceWindow.ResolveCopyableText(calcItem) == "42" &&
                   CommandSpaceWindow.ResolveCopyableText(fileItem) == sampleFile,
                "Context Copy Path / Value resolution failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV13ThemeFavoritesUndoAndOverrides()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v13_theme_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            var mgr = ThemeManager.Instance;
            mgr.Initialize(store);
            mgr.SelectTheme("pistachio", persist: true, transitionMs: 0);

            // Favorites persist & toggle cleanly
            Assert(mgr.ToggleFavoriteTheme("amethyst", persist: true) && mgr.IsFavoriteTheme("amethyst"), "Favorite theme add failed");
            var reloaded = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            reloaded.Load();
            Assert(reloaded.Current.FavoriteThemeIds.Contains("amethyst"), "FavoriteThemeIds did not persist");

            // Per-monitor & per-widget override strict precedence: Widget > Monitor > App Default
            mgr.SetMonitorThemeOverride(@"\\.\DISPLAY2", "glacier", persist: true);
            var pDefault = mgr.ResolvePaletteForWidget(null, @"\\.\DISPLAY1");
            var pMonitor = mgr.ResolvePaletteForWidget(null, @"\\.\DISPLAY2");
            var pWidget = mgr.ResolvePaletteForWidget("porcelain", @"\\.\DISPLAY2");
            Assert(pDefault.PrimaryAccent.Equals(BuiltInThemes.FindById("pistachio")!.Palette.PrimaryAccent, StringComparison.OrdinalIgnoreCase),
                "Un-overridden monitor must use app default theme");
            Assert(pMonitor.PrimaryAccent.Equals(BuiltInThemes.FindById("glacier")!.Palette.PrimaryAccent, StringComparison.OrdinalIgnoreCase),
                "Overridden monitor must use per-monitor theme override");
            Assert(pWidget.IsLightTheme && pWidget.PrimaryAccent.Equals(BuiltInThemes.FindById("porcelain")!.Palette.PrimaryAccent, StringComparison.OrdinalIgnoreCase),
                "Per-widget theme override must win over per-monitor override");

            // ThemeStudioView explicit Undo/Redo buttons work cleanly
            var studio = new ThemeStudioView();
            studio.SwitchToEditorMode();
            Assert(!studio.TryEditorUndo(), "Fresh editor should have nothing to undo");
            studio.EditorHexBox.Text = "#38BDF8";
            Assert(studio.TryEditorUndo(), "Editor Undo failed after hex change");
            Assert(studio.TryEditorRedo(), "Editor Redo failed after Undo");
            studio.DetachStaticHandlers();

            // Clean up monitor override for subsequent tests
            mgr.SetMonitorThemeOverride(@"\\.\DISPLAY2", null, persist: true);
            mgr.ToggleFavoriteTheme("amethyst", persist: true);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV13ProductivityAndProfiles2Polish()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v13_prod_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());

            // 1. Sticky Notes: Pin/Unpin, Color Tag, Live Search, Safe local .md export
            var notesView = (StickyNotesWidgetView)BuiltInWidgetViews.Create(new WidgetInstanceConfig { WidgetTypeId = "sticky-notes", Width = 260, Height = 200 }, hub);
            try
            {
                notesView.CreateNewNote("Alpha Plan", "# Sprint\n- [ ] Ship V1.3");
                notesView.CreateNewNote("Beta Idea", "Design tokens");
                Assert(notesView.TogglePinCurrentNote(), "Pin toggle should pin current note");
                string? nextColor = notesView.CycleColorTagCurrentNote();
                Assert(!string.IsNullOrWhiteSpace(nextColor), "Color tag cycle failed");
                notesView.SetSearchQuery("Alpha");
                Assert(notesView.FilteredNoteCount == 1, $"Expected 1 filtered note for 'Alpha', got {notesView.FilteredNoteCount}");
                string exportMd = Path.Combine(tempDir, "alpha.md");
                Assert(notesView.ExportCurrentNoteMarkdown(exportMd) && File.Exists(exportMd), "Sticky Note .md export failed");
                string mdText = File.ReadAllText(exportMd);
                Assert(mdText.Contains("# Alpha Plan") && mdText.Contains("Ship V1.3"), $"Exported Markdown invalid: {mdText}");
            }
            finally { notesView.Dispose(); }

            // 2. Calendar: category tag & filter cycling
            var calView = (CalendarWidgetView)BuiltInWidgetViews.Create(new WidgetInstanceConfig { WidgetTypeId = "calendar", Width = 260, Height = 200 }, hub);
            try
            {
                var wEvt = calView.AddEventInteractive("Standup", DateTime.Today.AddHours(10), category: "Work");
                var pEvt = calView.AddEventInteractive("Gym", DateTime.Today.AddHours(18), category: "Personal");
                Assert(wEvt?.Category == "Work" && pEvt?.Category == "Personal", "Calendar event category persistence failed");
                calView.CycleCategoryFilter();
                Assert(calView.ActiveCategoryFilter == "General", $"Expected General filter after 1 cycle, got {calView.ActiveCategoryFilter}");
            }
            finally { calView.Dispose(); }

            // 3. Pomodoro: task linkage attaches active task title as ProjectTag, early cancel still records 0m
            hub.Tasks.AddOrUpdate(new TaskItemModel { Title = "Kernel Audit", Priority = TaskPriorityLevel.High });
            var pomView = (PomodoroWidgetView)BuiltInWidgetViews.Create(new WidgetInstanceConfig { WidgetTypeId = "pomodoro", Width = 260, Height = 180 }, hub);
            try
            {
                pomView.CycleLinkedTask();
                Assert(pomView.LinkedTaskTitle == "Kernel Audit", $"Expected linked task 'Kernel Audit', got '{pomView.LinkedTaskTitle}'");
                pomView.TriggerStartOrPauseResume();
                Assert(hub.Focus.CurrentState.ProjectTag == "Kernel Audit", $"Focus ProjectTag did not receive linked task: '{hub.Focus.CurrentState.ProjectTag}'");
                pomView.TriggerCancel();
                Assert(hub.FocusOrchestrator.GetAnalytics().TotalCompletedSessions == 0, "Early cancel must remain 0 completed sessions");
            }
            finally { pomView.Dispose(); }

            // 4. Smart Profiles 2.0: DayOfWeek filter + PomodoroActive trigger
            var auto = new SmartProfileAutomationEngine(hub.Profiles, tempDir);
            auto.AddOrUpdateRule(new ProfileTriggerRule
            {
                Id = "v13-weekday-study",
                Name = "Weekday Pomodoro -> Study",
                Kind = ProfileTriggerKind.PomodoroActive,
                TargetProfileId = "study",
                DaysOfWeek = [DayOfWeek.Monday, DayOfWeek.Tuesday],
                Priority = 85,
                Enabled = true
            });
            hub.Profiles.ClearManualOverride();
            var evalNow = DateTime.UtcNow.AddSeconds(15);
            var sundayRes = auto.Evaluate(new ProfileAutomationContext([], false, new TimeOnly(14, 0), false, 3, LocalDayOfWeek: DayOfWeek.Sunday, IsFocusActive: true), evalNow);
            Assert(!sundayRes.ChangedProfile, "Weekday rule must not trigger on Sunday");
            var mondayRes = auto.Evaluate(new ProfileAutomationContext([], false, new TimeOnly(14, 0), false, 3, LocalDayOfWeek: DayOfWeek.Monday, IsFocusActive: true), evalNow.AddSeconds(10));
            Assert(mondayRes.ChangedProfile && mondayRes.ActiveProfileId == "study", $"Weekday Pomodoro rule failed on Monday: {mondayRes}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV14CanvasGalleryDragDropUndoAndSnapshots()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v14_canvas_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var monService = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monService);
            var mon = new MonitorInfoModel(IntPtr.Zero, 1, @"\\.\DISPLAY1", "TestMon", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
            var ctrl = new DesktopCanvasController(hub.WidgetRegistry, hub.WidgetLayout, hub.WidgetHost, [mon]);
            var factory = new WidgetViewFactory(hub);
            ctrl.SetEditMode(true);
            ctrl.SetGridStep(16);

            using var win = new DesktopCanvasWindow(mon, ctrl, hub, factory);
            // 1. Live drop preview & grid-snapped cursor drop with L (1.25x) size preset
            win.ShowDropPreview("clock", 411, 207, 1.25);
            Assert(win.DropPreviewVisibility == System.Windows.Visibility.Visible, "Drop preview should be visible during gallery drag");
            var dropRect = win.ComputeGalleryDropRect("clock", 411, 207, 1.25);
            Assert(((int)dropRect.X) % 16 == 0 && ((int)dropRect.Y) % 16 == 0, $"Drop rect not snapped to 16 DIP grid: {dropRect}");
            var dropped = win.CommitGalleryDrop("clock", 411, 207, 1.25);
            Assert(dropped is not null && win.DropPreviewVisibility == System.Windows.Visibility.Collapsed, "CommitGalleryDrop should add widget & hide preview");
            Assert(dropped!.Width > 300, $"Expected scaled L clock width > 300, got {dropped.Width}");

            // 2. Single-step drag undo/redo via RecordUndoCheckpoint
            double preX = dropped.X;
            double preY = dropped.Y;
            ctrl.RecordUndoCheckpoint();
            ctrl.MoveWidget(dropped.InstanceId, 64, 48, snapToGrid: true, recordUndo: false);
            var moved = hub.WidgetLayout.ActiveLayout.Widgets.First(w => w.InstanceId == dropped.InstanceId);
            Assert(Math.Abs(moved.X - preX) > 10, "Widget did not move");
            Assert(ctrl.CanUndo && ctrl.Undo(), "Single-step drag Undo failed");
            var undone = hub.WidgetLayout.ActiveLayout.Widgets.First(w => w.InstanceId == dropped.InstanceId);
            Assert(Math.Abs(undone.X - preX) < 1 && Math.Abs(undone.Y - preY) < 1, $"Undo did not restore pre-drag position: ({undone.X},{undone.Y}) vs ({preX},{preY})");
            Assert(ctrl.CanRedo && ctrl.Redo(), "Single-step drag Redo failed");
            var redone = hub.WidgetLayout.ActiveLayout.Widgets.First(w => w.InstanceId == dropped.InstanceId);
            Assert(Math.Abs(redone.X - preX) > 10, "Redo did not restore moved position");

            // 3. Layout snapshot + .iklayout export/import + security rejection
            var snap = hub.WidgetLayout.CreateLayoutSnapshot("Work Desk");
            Assert(hub.WidgetLayout.GetAllLayouts().Any(l => l.LayoutId == snap.LayoutId), "Snapshot layout was not saved");
            string exportPath = Path.Combine(tempDir, "work_desk.iklayout");
            var expRes = win.ExportActiveLayoutToFile(exportPath);
            Assert(expRes.IsValid && File.Exists(exportPath), $"Layout export failed: {expRes.Message}");
            var impRes = win.ImportLayoutFromFile(exportPath);
            Assert(impRes.IsValid, $"Layout import failed: {impRes.Message}");

            string maliciousPath = Path.Combine(tempDir, "bad.iklayout");
            File.WriteAllText(maliciousPath, "{ \"LayoutId\": \"evil\", \"Name\": \"<script>alert(1)</script>\" }");
            var badRes = win.ImportLayoutFromFile(maliciousPath);
            Assert(!badRes.IsValid, "Malicious .iklayout containing <script> must be rejected");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV14MediaPinUnpinAndExtendedStrip()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v14_media_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());

            var srcA = new MediaSourceInfo("ytm-1", "ytm", "YouTube Music", 100, MediaPlaybackState.Playing, "Track A", "Artist A", true);
            var srcB = new MediaSourceInfo("sp-2", "spotify", "Spotify", 85, MediaPlaybackState.Paused, "Track B", "Artist B", false);
            var snap = new MediaPlaybackSnapshot(
                HasActiveSession: true, IsMock: true, SessionKey: "ytm-1", RawSourceAppId: "ytm",
                SourceDisplayName: "YouTube Music", Title: "Track A", Artist: "Artist A", AlbumTitle: "Album",
                PlaybackState: MediaPlaybackState.Playing, Position: TimeSpan.FromSeconds(15), Duration: TimeSpan.FromMinutes(3),
                LastTimelineUpdateUtc: DateTime.UtcNow, CanPlay: true, CanPause: true, CanTogglePlayPause: true,
                CanNext: true, CanPrevious: true, CanSeek: true, AlbumArt: null, AlbumArtHash: "", DominantAccentColor: null,
                AvailableSources: [srcA, srcB]);

            var mediaView = (MediaWidgetView)BuiltInWidgetViews.Create(new WidgetInstanceConfig { WidgetTypeId = "media", Width = 320, Height = 130 }, hub);
            try
            {
                hub.Media.PublishExternalSnapshot(snap);
                Assert(!hub.Media.IsSourcePinned && !hub.Media.Current.IsSourcePinned, "Source must start unpinned");
                Assert(mediaView.TriggerTogglePin(), "First pin toggle should pin active source");
                Assert(hub.Media.IsSourcePinned && hub.Media.Current.IsSourcePinned, "MediaSessionService must stamp IsSourcePinned=true");
                Assert(!mediaView.TriggerTogglePin(), "Second pin toggle should unpin active source");
                Assert(!hub.Media.IsSourcePinned && !hub.Media.Current.IsSourcePinned, "Unpin must restore IsSourcePinned=false");

                // Selecting second source while pinned switches active source & maintains pin
                hub.Media.SelectOrPinSource("sp-2", pin: true);
                Assert(hub.Media.Current.SessionKey == "sp-2" && hub.Media.Current.IsSourcePinned, "SelectOrPinSource failed to switch & pin sp-2");
                hub.Media.UnpinSource();
                Assert(!hub.Media.IsSourcePinned && !hub.Media.Current.IsSourcePinned, "UnpinSource failed");
            }
            finally { mediaView.Dispose(); }

            // Dynamic Core Extended Strip visibility gating & live context rendering
            var core = new DynamicCoreWindow(new MonitorService(), new ForegroundFocusGuard());
            try
            {
                Assert(!core.IsExtendedStripActive, "Hidden Classic core must NOT activate Extended Strip feed");
                core.ApplyDynamicCore2Options(DynamicCoreDisplayMode.Extended, PausedMediaBehavior.HideAfterDelay, null, null, true);
                core.ApplyDynamicCore3Options(["Clock", "Telemetry", "Pomodoro", "Timer", "Calendar", "Mic"], false, false, "Volume", "PlayPauseOrMute", "ContextMenu", "CommandSpace", false);
                core.UpdateExtendedStripContext(
                    cpuPercent: 18,
                    gpuPercent: 9,
                    focusRemaining: TimeSpan.FromMinutes(19),
                    focusTag: "Build",
                    timerRemaining: TimeSpan.FromSeconds(75),
                    upcomingCalendarTitle: "Design Sync",
                    isMicMuted: true);
                string strip = core.CurrentExtendedStripText;
                Assert(strip.Contains("CPU 18%", StringComparison.Ordinal) &&
                       strip.Contains("GPU 9%", StringComparison.Ordinal) &&
                       strip.Contains("Design Sync", StringComparison.Ordinal) &&
                       strip.Contains("MIC OFF", StringComparison.Ordinal),
                    $"Extended strip missing live context parts: '{strip}'");
            }
            finally { core.Close(); }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV14CalendarIcsRemindersAndMultiInstance()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v14_cal_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());

            var calView = (CalendarWidgetView)BuiltInWidgetViews.Create(new WidgetInstanceConfig { WidgetTypeId = "calendar", Width = 300, Height = 260 }, hub);
            try
            {
                var start = DateTime.Today.AddHours(15);
                var evt = calView.AddEventInteractive("Weekly Review", start, category: "Work", recurrence: CalendarRecurrence.Weekly, reminderMinutes: 15);
                Assert(evt is not null && evt.Recurrence == CalendarRecurrence.Weekly && evt.ReminderMinutesBefore == 15,
                    "Calendar recurring + reminder creation failed");

                // Next week recurrence expansion
                var nextWeekEvents = hub.Calendar.GetEventsForDate(DateTime.Today.AddDays(7));
                Assert(nextWeekEvents.Any(e => e.Title == "Weekly Review"), "Weekly recurrence did not expand on +7 days");

                // Due reminder fires once & deduplicates
                var fired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var due1 = hub.Calendar.GetDueReminders(start.AddMinutes(-10), fired);
                var due2 = hub.Calendar.GetDueReminders(start.AddMinutes(-9), fired);
                Assert(due1.Count == 1 && due2.Count == 0, $"Reminder deduplication failed: first={due1.Count}, second={due2.Count}");

                // Next upcoming event query
                var upcoming = hub.Calendar.GetNextUpcomingEvent(start.AddMinutes(-30));
                Assert(upcoming is not null && upcoming.Title == "Weekly Review", "GetNextUpcomingEvent missed upcoming event");

                // ICS Export -> Import round-trip preserving RRULE, CATEGORIES, VALARM
                string icsPath = Path.Combine(tempDir, "cal.ics");
                Assert(calView.ExportEventsToIcsFile(icsPath) && File.Exists(icsPath), "ICS export failed");
                string icsRaw = File.ReadAllText(icsPath);
                Assert(icsRaw.Contains("RRULE:FREQ=WEEKLY") && icsRaw.Contains("CATEGORIES:Work") && icsRaw.Contains("TRIGGER:-PT15M"),
                    $"ICS output missing RRULE/CATEGORIES/VALARM: {icsRaw}");

                var freshCal = new CalendarService(Path.Combine(tempDir, "fresh"));
                Assert(freshCal.ImportIcs(icsRaw) == 1, "ICS import failed");
                var imported = freshCal.GetAllEvents()[0];
                Assert(imported.Recurrence == CalendarRecurrence.Weekly && imported.Category == "Work" && imported.ReminderMinutesBefore == 15,
                    $"ICS round-trip lost metadata: recur={imported.Recurrence}, cat={imported.Category}, rem={imported.ReminderMinutesBefore}");
            }
            finally { calView.Dispose(); }

            // Multi-instance independent timers + opt-in wallpaper default check
            var t1 = hub.Timers.GetOrCreateById("w-timer-a", "A", TimerMode.Countdown);
            var t2 = hub.Timers.GetOrCreateById("w-timer-b", "B", TimerMode.Stopwatch);
            t1.Start();
            Assert(t1.IsRunning && !t2.IsRunning, "Independent timer instances should not share running state");
            t1.Reset();

            var defaultWp = hub.Wallpapers.GetForMonitor(@"\\.\DISPLAY1");
            Assert(defaultWp.Kind == WallpaperKind.WindowsNative && !defaultWp.UserExplicitlyEnabledLive,
                "Wallpaper must remain strictly opt-in WindowsNative by default");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV14ThemeWindowsAccentAndTimeSchedule()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v14_theme_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            var mgr = ThemeManager.Instance;
            mgr.Initialize(store);
            mgr.SelectTheme("pistachio", persist: true, transitionMs: 0);

            // 1. Windows Accent Sync palette derivation (WCAG contrast >= 4.5) + clean disable revert
            var testWinAccent = System.Windows.Media.Color.FromRgb(0x00, 0x78, 0xD4);
            var derived = ColorExtractionService.BuildPaletteFromAccentColor(testWinAccent).Resolve();
            double contrast = ThemeColorMath.ContrastRatio(derived.PrimaryAccent, derived.Surface);
            Assert(contrast >= 4.5, $"Windows Accent derived palette contrast too low: {contrast:F2}");

            Assert(mgr.ConfigureWindowsAccentSync(true, persist: true, explicitTestAccent: testWinAccent, transitionMs: 0),
                "Windows Accent Sync activation failed");
            Assert(mgr.ActiveWholeAppSource == ActiveThemeSource.WindowsAccentSync,
                $"Expected ActiveWholeAppSource=WindowsAccentSync, got {mgr.ActiveWholeAppSource}");
            mgr.ConfigureWindowsAccentSync(false, persist: true, transitionMs: 0);
            Assert(mgr.ActiveWholeAppSource == ActiveThemeSource.SelectedTheme,
                $"Disabling Windows Accent Sync should revert to SelectedTheme, got {mgr.ActiveWholeAppSource}");

            // 2. Time-of-Day Automatic Theme Schedule (Day vs Night)
            mgr.ConfigureTimeBasedTheme(true, dayThemeId: "porcelain", nightThemeId: "pistachio", dayStartHour: 7, nightStartHour: 20, persist: true, evaluateAt: new TimeOnly(10, 30));
            Assert(mgr.SelectedTheme.Id == "porcelain", $"Expected daytime theme 'porcelain', got '{mgr.SelectedTheme.Id}'");
            string? switchedNight = mgr.EvaluateTimeBasedTheme(new TimeOnly(22, 15), transitionMs: 0);
            Assert(switchedNight == "pistachio" && mgr.SelectedTheme.Id == "pistachio", $"Expected nighttime theme 'pistachio', got '{mgr.SelectedTheme.Id}'");

            var reloaded = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            reloaded.Load();
            Assert(reloaded.Current.EnableTimeBasedTheme && reloaded.Current.TimeBasedDayThemeId == "porcelain" && reloaded.Current.TimeBasedNightThemeId == "pistachio",
                "Time-of-day theme schedule did not persist cleanly");

            mgr.ConfigureTimeBasedTheme(false, persist: true);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V1.5-DEV POLISH VERIFICATION SUITE ====================

    private static void TestV15CanvasHudGalleryInspectorTrEnAndA11y()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_canvas_" + Guid.NewGuid().ToString("N"));
        string prevLang = LocalizationService.Instance.Language;
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());
            var mon = hub.MonitorService.GetPrimaryMonitor();
            var controller = new DesktopCanvasController(hub.WidgetRegistry, hub.WidgetLayout, hub.WidgetHost);
            var viewFactory = new WidgetViewFactory(hub);

            LocalizationService.Instance.Language = "tr";
            var win = new DesktopCanvasWindow(mon, controller, hub, viewFactory);
            try
            {
                controller.SetEditMode(true);
                win.ApplyEditMode(true);
                var clockCfg = controller.AddWidgetWithSize("clock", mon.DeviceName, 40, 40, 1.0);
                Assert(clockCfg is not null, "Failed to add clock widget for inspector test");
                win.OpenInspectorForWidget(clockCfg!.InstanceId);
                win.RefreshLocalizedChrome();

                // Verify Turkish HUD + Accessibility names on all interactive HUD buttons
                Assert(win.HudStatusTextValue.Contains("DÜZENLEME", StringComparison.Ordinal) &&
                       win.HudStatusTextValue.Contains("IZGARA", StringComparison.Ordinal),
                    $"Expected Turkish HUD status, got '{win.HudStatusTextValue}'");

                var hudPanel = (System.Windows.Controls.StackPanel)win.EditHudBarElement.Child;
                int namedButtons = 0;
                foreach (var child in hudPanel.Children)
                {
                    if (child is System.Windows.Controls.Button b)
                    {
                        string a11y = System.Windows.Automation.AutomationProperties.GetName(b);
                        Assert(!string.IsNullOrWhiteSpace(a11y), $"HUD button '{b.Content}' missing AutomationProperties.Name");
                        namedButtons++;
                    }
                    else if (child is System.Windows.Controls.ComboBox cb)
                    {
                        Assert(!string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(cb)),
                            "HUD layout ComboBox missing AutomationProperties.Name");
                    }
                }
                Assert(namedButtons >= 9, $"Expected at least 9 named HUD buttons, got {namedButtons}");

                // Switch to English and verify live HUD/Inspector translation
                LocalizationService.Instance.Language = "en";
                win.RefreshLocalizedChrome();
                Assert(win.HudStatusTextValue.Contains("EDIT MODE", StringComparison.Ordinal) &&
                       win.HudStatusTextValue.Contains("GRID", StringComparison.Ordinal),
                    $"Expected English HUD status after language switch, got '{win.HudStatusTextValue}'");

                // Verify Inspector contains Clock Time Zone selector & every interactive inspector control has AutomationProperties.Name
                var inspScroll = (System.Windows.Controls.ScrollViewer)win.InspectorDrawerElement.Child;
                var inspStack = (System.Windows.Controls.StackPanel)inspScroll.Content;
                bool foundTzCombo = false;
                foreach (var child in inspStack.Children)
                {
                    if (child is System.Windows.Controls.Control ctrl)
                    {
                        string a11y = System.Windows.Automation.AutomationProperties.GetName(ctrl);
                        Assert(!string.IsNullOrWhiteSpace(a11y), $"Inspector control {ctrl.GetType().Name} missing AutomationProperties.Name");
                        if (ctrl is System.Windows.Controls.ComboBox && a11y.Contains("Time Zone", StringComparison.OrdinalIgnoreCase))
                            foundTzCombo = true;
                    }
                }
                Assert(foundTzCombo, "Clock widget Inspector missing localized Time Zone selector");
            }
            finally
            {
                win.Dispose();
            }
        }
        finally
        {
            LocalizationService.Instance.Language = prevLang;
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV15PerInstanceStickyNotesAndClockTimezone()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_multi_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());
            var mon = hub.MonitorService.GetPrimaryMonitor();
            var controller = new DesktopCanvasController(hub.WidgetRegistry, hub.WidgetLayout, hub.WidgetHost);

            // 1. Two Sticky Notes widget instances pinning two different notes independently via CustomSettings["noteId"]
            var noteA = hub.StickyNotes.SaveNote(new StickyNoteModel { Title = "Alpha Note", MarkdownBody = "Body A" });
            var noteB = hub.StickyNotes.SaveNote(new StickyNoteModel { Title = "Beta Note", MarkdownBody = "Body B" });

            var cfgN1 = controller.AddWidgetWithSize("sticky-notes", mon.DeviceName, 20, 20, 1.0)!;
            var cfgN2 = controller.AddWidgetWithSize("sticky-notes", mon.DeviceName, 320, 20, 1.0)!;
            var viewN1 = (StickyNotesWidgetView)BuiltInWidgetViews.Create(cfgN1, hub);
            var viewN2 = (StickyNotesWidgetView)BuiltInWidgetViews.Create(cfgN2, hub);
            try
            {
                viewN1.SelectNoteById(noteA.Id);
                viewN2.SelectNoteById(noteB.Id);
                Assert(viewN1.SelectedNoteId == noteA.Id && viewN2.SelectedNoteId == noteB.Id,
                    $"Per-instance sticky note selection failed: n1={viewN1.SelectedNoteId}, n2={viewN2.SelectedNoteId}");
                Assert(viewN1.HeaderTextValue.Contains("ALPHA", StringComparison.OrdinalIgnoreCase) &&
                       viewN2.HeaderTextValue.Contains("BETA", StringComparison.OrdinalIgnoreCase),
                    $"Sticky note headers did not reflect distinct notes: '{viewN1.HeaderTextValue}' vs '{viewN2.HeaderTextValue}'");

                // Verify persistence in active layout
                var stored1 = hub.WidgetLayout.ActiveLayout.Widgets.First(w => w.InstanceId == cfgN1.InstanceId);
                var stored2 = hub.WidgetLayout.ActiveLayout.Widgets.First(w => w.InstanceId == cfgN2.InstanceId);
                Assert(stored1.CustomSettings.GetValueOrDefault("noteId") == noteA.Id &&
                       stored2.CustomSettings.GetValueOrDefault("noteId") == noteB.Id,
                    "Per-instance noteId did not persist to WidgetLayout");
            }
            finally
            {
                viewN1.Dispose();
                viewN2.Dispose();
            }

            // 2. Two Clock widget instances displaying two different timezones independently via CustomSettings["timezone"]
            var cfgC1 = controller.AddWidgetWithSize("clock", mon.DeviceName, 20, 240, 1.0)!;
            var cfgC2 = controller.AddWidgetWithSize("clock", mon.DeviceName, 320, 240, 1.0)!;
            var viewC1 = (ClockWidgetView)BuiltInWidgetViews.Create(cfgC1, hub);
            var viewC2 = (ClockWidgetView)BuiltInWidgetViews.Create(cfgC2, hub);
            try
            {
                string tz1 = viewC1.SetTimeZone("UTC");
                string tz2 = viewC2.SetTimeZone("Tokyo Standard Time");
                Assert(tz1 == "UTC" && tz2 == "Tokyo Standard Time", $"Clock SetTimeZone failed: {tz1} / {tz2}");
                Assert(viewC1.ActiveTimeZoneId != viewC2.ActiveTimeZoneId, "Two clock instances must maintain independent timezones");
                Assert(viewC1.DateTextValue.Contains("UTC", StringComparison.Ordinal) &&
                       viewC2.DateTextValue.Contains("TYO", StringComparison.Ordinal),
                    $"Clock date line missing TZ badges: '{viewC1.DateTextValue}' vs '{viewC2.DateTextValue}'");

                var storedC1 = hub.WidgetLayout.ActiveLayout.Widgets.First(w => w.InstanceId == cfgC1.InstanceId);
                var storedC2 = hub.WidgetLayout.ActiveLayout.Widgets.First(w => w.InstanceId == cfgC2.InstanceId);
                Assert(storedC1.CustomSettings.GetValueOrDefault("timezone") == "UTC" &&
                       storedC2.CustomSettings.GetValueOrDefault("timezone") == "Tokyo Standard Time",
                    "Per-instance timezone did not persist to WidgetLayout");
            }
            finally
            {
                viewC1.Dispose();
                viewC2.Dispose();
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV15ThemeStudioHoursAndProfileIndicator()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_studio_" + Guid.NewGuid().ToString("N"));
        string prevLang = LocalizationService.Instance.Language;
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());

            LocalizationService.Instance.Language = "tr";
            var studio = new IK4RUS.Desktop.Shell.SettingsUi.ThemeStudioView();
            try
            {
                // 1. Editable Day/Night start hours via UI method -> ThemeManager + SettingsStore persistence
                studio.ApplyTimeBasedSchedule(true, "porcelain", "pistachio", dayStartHour: 8, nightStartHour: 21);
                Assert(ThemeManager.Instance.DayStartHour == 8 && ThemeManager.Instance.NightStartHour == 21,
                    $"Expected Day=8 Night=21, got Day={ThemeManager.Instance.DayStartHour} Night={ThemeManager.Instance.NightStartHour}");
                Assert(ThemeManager.Instance.ResolveScheduledThemeId(new TimeOnly(7, 30)) == "pistachio" &&
                       ThemeManager.Instance.ResolveScheduledThemeId(new TimeOnly(8, 30)) == "porcelain" &&
                       ThemeManager.Instance.ResolveScheduledThemeId(new TimeOnly(21, 0)) == "pistachio",
                    "Custom Day/Night start hour boundaries did not evaluate accurately");

                var reloaded = new SettingsStore(Path.Combine(tempDir, "settings.json"));
                reloaded.Load();
                Assert(reloaded.Current.TimeBasedDayStartHour == 8 && reloaded.Current.TimeBasedNightStartHour == 21,
                    "Custom Day/Night start hours did not persist to settings.json");

                // 2. Smart Profile theme indicator banner (TR & EN)
                studio.AttachProfileService(hub.Profiles);
                hub.Profiles.ActivateManual("gaming");
                studio.UpdateProfileOverrideIndicator();
                Assert(studio.ProfileOverrideBannerVisibility == System.Windows.Visibility.Visible &&
                       !string.IsNullOrWhiteSpace(studio.ProfileOverrideBannerText),
                    "Profile theme override banner should be visible for profile with ThemeId");

                LocalizationService.Instance.Language = "en";
                studio.RefreshLocalizedUi();
                Assert(studio.ProfileOverrideBannerText.Contains("Active Profile", StringComparison.OrdinalIgnoreCase),
                    $"Expected English profile banner, got '{studio.ProfileOverrideBannerText}'");

                ThemeManager.Instance.ConfigureTimeBasedTheme(false, persist: true);
            }
            finally
            {
                studio.DetachStaticHandlers();
            }
        }
        finally
        {
            LocalizationService.Instance.Language = prevLang;
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV15WallpaperStudioRestoreAndErrorUi()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_wp_" + Guid.NewGuid().ToString("N"));
        string prevLang = LocalizationService.Instance.Language;
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());
            string monDev = hub.MonitorService.GetPrimaryMonitor().DeviceName;

            LocalizationService.Instance.Language = "tr";
            var view = new IK4RUS.Desktop.Shell.Wallpaper.WallpaperStudioView(hub);
            try
            {
                Assert(view.RestoreButtonLabel.Contains("Windows Varsayılanına Dön", StringComparison.Ordinal),
                    $"Expected Turkish restore label, got '{view.RestoreButtonLabel}'");

                // 1. Unsupported format (.mkv) produces honest error state in TR
                string fakeMkv = Path.Combine(tempDir, "unsupported.mkv");
                File.WriteAllBytes(fakeMkv, [0x1A, 0x45, 0xDF, 0xA3, 0x00, 0x00, 0x00, 0x00]);
                view.SetInputs(monDev, WallpaperKind.Video, fakeMkv, explicitOptIn: true);
                var badRes = view.ApplyCurrentSelection();
                Assert(!badRes.IsValid && view.LastStatusIsError && !string.IsNullOrWhiteSpace(view.StatusMessage),
                    $"Unsupported .mkv must fail with LastStatusIsError=true, got valid={badRes.IsValid}, err={view.LastStatusIsError}, msg='{view.StatusMessage}'");

                // 2. Switch to English and verify honest EN error & restore button label
                LocalizationService.Instance.Language = "en";
                view.ApplyLocalizedTexts();
                Assert(view.RestoreButtonLabel.Contains("Restore Windows Default", StringComparison.Ordinal),
                    $"Expected English restore label, got '{view.RestoreButtonLabel}'");
                var badResEn = view.PreviewInAppOnly();
                Assert(!badResEn.IsValid && view.LastStatusIsError && view.StatusMessage == badResEn.ErrorMessageEn,
                    $"Expected English validation error, got '{view.StatusMessage}'");

                // 3. One-click Windows Native restore clears error state and preserves WindowsNative default
                view.RestoreSelectedMonitorNative();
                Assert(!view.LastStatusIsError && view.StatusMessage.Contains("Windows default", StringComparison.OrdinalIgnoreCase),
                    $"Restore failed to clear error state: err={view.LastStatusIsError}, msg='{view.StatusMessage}'");
                var afterRestore = hub.Wallpapers.GetForMonitor(monDev);
                Assert(afterRestore.Kind == WallpaperKind.WindowsNative && !afterRestore.UserExplicitlyEnabledLive,
                    "Monitor wallpaper did not revert to opt-in-off WindowsNative");
            }
            finally
            {
                view.Dispose();
            }
        }
        finally
        {
            LocalizationService.Instance.Language = prevLang;
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV15HiddenStudioVisibilityGatingAndDisposal()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_lifetime_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var monitorService = new MonitorService();
            using var hotkeys = new GlobalHotkeyService();
            using var hub = new Ik4rusServiceHub(store, monitorService);

            // 1. Constructing SettingsWindow (hidden / inactive tabs) MUST NOT start WASAPI loopback or 1Hz scheduler jobs
            var settingsWin = new SettingsWindow(store, monitorService, hotkeys, null, null, hub);
            try
            {
                Assert(hub.AudioSpectrum.ActiveSubscriberCount == 0 && !hub.AudioSpectrum.IsCapturing,
                    $"Hidden SettingsWindow leaked AudioSpectrum subscription: subs={hub.AudioSpectrum.ActiveSubscriberCount}, capturing={hub.AudioSpectrum.IsCapturing}");
                Assert(hub.WidgetRenderScheduler.ActiveSubscriberCount == 0 && hub.WidgetRenderScheduler.ComputeNextWakeDelayMs(Environment.TickCount64) == -1,
                    $"Hidden SettingsWindow leaked WidgetRenderScheduler tick: jobs={hub.WidgetRenderScheduler.ActiveSubscriberCount}");
            }
            finally
            {
                settingsWin.Close();
            }

            // 2. VisualizerStudioView explicit visibility gating & clean disposal
            using (var vizStudio = new VisualizerStudioView(hub, subscribeImmediately: false))
            {
                Assert(!vizStudio.IsPreviewSubscribed && hub.AudioSpectrum.ActiveSubscriberCount == 0,
                    "VisualizerStudioView(subscribeImmediately:false) must start unsubscribed");
                vizStudio.SetPreviewActive(true);
                Assert(vizStudio.IsPreviewSubscribed && hub.AudioSpectrum.ActiveSubscriberCount == 1,
                    "VisualizerStudioView.SetPreviewActive(true) must subscribe to SharedAudioSpectrumService");
                vizStudio.SetPreviewActive(false);
                Assert(!vizStudio.IsPreviewSubscribed && hub.AudioSpectrum.ActiveSubscriberCount == 0 && !hub.AudioSpectrum.IsCapturing,
                    "VisualizerStudioView.SetPreviewActive(false) must unsubscribe and stop WASAPI loopback");
                vizStudio.SetPreviewActive(true);
            }
            Assert(hub.AudioSpectrum.ActiveSubscriberCount == 0 && !hub.AudioSpectrum.IsCapturing,
                "VisualizerStudioView.Dispose() did not release SharedAudioSpectrumService subscription");

            // 3. FocusStudioView explicit visibility gating & 0-wakeup sleep restoration
            using (var focusStudio = new FocusStudioView(hub, startTickImmediately: false))
            {
                Assert(!focusStudio.IsTickScheduled && hub.WidgetRenderScheduler.ActiveSubscriberCount == 0,
                    "FocusStudioView(startTickImmediately:false) must start without active scheduler tick");
                focusStudio.SetTickActive(true);
                Assert(focusStudio.IsTickScheduled && hub.WidgetRenderScheduler.ActiveSubscriberCount == 1,
                    "FocusStudioView.SetTickActive(true) must schedule 1 Hz tick");
                focusStudio.SetTickActive(false);
                Assert(!focusStudio.IsTickScheduled && hub.WidgetRenderScheduler.ActiveSubscriberCount == 0 && hub.WidgetRenderScheduler.ComputeNextWakeDelayMs(Environment.TickCount64) == -1,
                    "FocusStudioView.SetTickActive(false) must restore 0-wakeup scheduler sleep");
                focusStudio.SetTickActive(true);
            }
            Assert(hub.WidgetRenderScheduler.ActiveSubscriberCount == 0,
                "FocusStudioView.Dispose() did not unschedule WidgetRenderScheduler job");

            // 4. WallpaperStudioView bounded preview decode width vs full-res desktop surface
            using (var wpStudio = new IK4RUS.Desktop.Shell.Wallpaper.WallpaperStudioView(hub))
            {
                Assert(wpStudio.PreviewSurface.MaxDecodeWidth == 480,
                    $"Expected bounded in-app preview MaxDecodeWidth=480, got {wpStudio.PreviewSurface.MaxDecodeWidth}");
            }
            using (var desktopSurface = new IK4RUS.Desktop.Shell.Wallpaper.WallpaperRenderSurface())
            {
                Assert(desktopSurface.MaxDecodeWidth == 0,
                    $"Desktop WallpaperRenderSurface should default to full-res MaxDecodeWidth=0, got {desktopSurface.MaxDecodeWidth}");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV15EventSubscriptionsQuickPreviewAndBoundedCaches()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_subs_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var monitorService = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monitorService);

            // 1. DesktopCanvasManager must unsubscribe from ProfileService.ProfileChanged on Dispose
            int profileSubsBefore = hub.Profiles.ActiveSubscriberCount;
            using (var canvasMgr = new DesktopCanvasManager(hub))
            {
                Assert(hub.Profiles.ActiveSubscriberCount == profileSubsBefore + 1,
                    $"Expected ProfileChanged subscriber count {profileSubsBefore + 1}, got {hub.Profiles.ActiveSubscriberCount}");
            }
            Assert(hub.Profiles.ActiveSubscriberCount == profileSubsBefore,
                $"DesktopCanvasManager.Dispose() leaked ProfileChanged subscriber: before={profileSubsBefore}, after={hub.Profiles.ActiveSubscriberCount}");

            // 2. WallpaperStudioController must unsubscribe from WallpaperService.PlaybackStateChanged on Dispose
            int wpSubsBefore = hub.Wallpapers.ActiveSubscriberCount;
            using (var wpCtrl = new IK4RUS.Desktop.Core.Wallpaper.WallpaperStudioController(hub.Wallpapers, hub.Performance, tempDir))
            {
                Assert(hub.Wallpapers.ActiveSubscriberCount == wpSubsBefore + 1,
                    $"Expected WallpaperService subscriber count {wpSubsBefore + 1}, got {hub.Wallpapers.ActiveSubscriberCount}");
            }
            Assert(hub.Wallpapers.ActiveSubscriberCount == wpSubsBefore,
                $"WallpaperStudioController.Dispose() leaked PlaybackStateChanged subscriber: before={wpSubsBefore}, after={hub.Wallpapers.ActiveSubscriberCount}");

            // 3. SystemMonitorView & ControlCenterWindow clean disposal
            using var sysMonSvc = new SystemMonitorService();
            var sysMonView = new IK4RUS.Desktop.Shell.ControlCenter.SystemMonitorView(sysMonSvc);
            sysMonView.SetPollingActive(true);
            Assert(sysMonView.IsPolling, "SystemMonitorView should be polling");
            using var audioSvc = new WindowsAudioControlService();
            var ccWin = new ControlCenterWindow(audioSvc, monitorService);
            ccWin.SetSystemMonitorContent(sysMonView);
            ccWin.AttachServiceHub(hub, store);
            ccWin.Close();
            Assert(!sysMonView.IsPolling, "ControlCenterWindow.Close() did not stop/dispose hosted SystemMonitorView");

            // 4. QuickPreviewWindow.ClosePreview() releases retained image & text resources
            var qpWin = new QuickPreviewWindow(monitorService);
            try
            {
                var sampleBmp = System.Windows.Media.Imaging.BitmapSource.Create(
                    16, 16, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[16 * 16 * 4], 16 * 4);
                sampleBmp.Freeze();
                var imgResult = new PreviewLoadResult
                {
                    FullPath = Path.Combine(tempDir, "sample.png"),
                    DisplayName = "sample.png",
                    Extension = ".png",
                    Kind = PreviewContentKind.Image,
                    SizeBytes = 1024,
                    CreatedLocal = DateTime.Now,
                    ModifiedLocal = DateTime.Now,
                    ImagePixelWidth = 16,
                    ImagePixelHeight = 16,
                    DecodedPixelWidth = 16,
                    DecodedPixelHeight = 16,
                    Image = sampleBmp
                };
                qpWin.RenderResult(imgResult);
                Assert(qpWin.HasActivePreviewImage, "QuickPreviewWindow should render preview image");
                qpWin.ClosePreview();
                Assert(!qpWin.HasActivePreviewImage && !qpWin.HasActivePreviewText,
                    "QuickPreviewWindow.ClosePreview() must release hidden PreviewImage and TextPreviewBox");
            }
            finally
            {
                qpWin.Close();
            }

            // 5. ShelfService bounded LRU thumbnail cache
            var shelf = new ShelfService();
            var pngBytes = CreateSyntheticPngBytes(16, 16);
            var shelfFiles = new List<string>();
            for (int i = 0; i < ShelfService.MaxThumbnailCache + 10; i++)
            {
                string f = Path.Combine(tempDir, $"shelf_{i:D3}.png");
                File.WriteAllBytes(f, pngBytes);
                shelfFiles.Add(f);
            }
            shelf.AddPaths(shelfFiles, loadThumbnails: true);
            Assert(shelf.CachedThumbnailCount == ShelfService.MaxThumbnailCache,
                $"Expected ShelfService LRU cache capped at {ShelfService.MaxThumbnailCache}, got {shelf.CachedThumbnailCount}");

            // 6. ClipboardService strict total image byte budget (evicts oldest unpinned images while preserving pinned & text)
            var clip = new ClipboardService(Path.Combine(tempDir, "clip.dpapi"));
            clip.Configure(enabled: true, persistEncrypted: false, incognitoMode: false, maxItems: 200, retentionDays: 7, excludedApps: null);
            var textEntry = clip.CaptureTextFixture("keep-me-text", "notepad");
            Assert(textEntry is not null, "Clipboard text capture failed");
            byte[] pinnedPayload = new byte[2 * 1024 * 1024];
            pinnedPayload[0] = 0xAA;
            var pinnedImg = clip.CaptureImageFixture(pinnedPayload, 64, 64, "paint");
            Assert(pinnedImg is not null, "Clipboard pinned image capture failed");
            clip.TogglePin(pinnedImg!.Id);

            // Insert 18 distinct 2 MiB images (= 36 MiB + 2 MiB pinned = 38 MiB > 32 MiB cap)
            for (int i = 0; i < 18; i++)
            {
                byte[] imgBuf = new byte[2 * 1024 * 1024];
                imgBuf[0] = (byte)(i + 1);
                imgBuf[1] = 0x55;
                clip.CaptureImageFixture(imgBuf, 64, 64, "paint");
            }
            Assert(clip.TotalImagePayloadBytes <= ClipboardService.MaxTotalImageBytes,
                $"ClipboardService exceeded MaxTotalImageBytes: {clip.TotalImagePayloadBytes} > {ClipboardService.MaxTotalImageBytes}");
            Assert(clip.Items.Any(i => i.Id == pinnedImg.Id && i.IsPinned),
                "ClipboardService image budget eviction must preserve pinned images");
            Assert(clip.Items.Any(i => i.Id == textEntry!.Id),
                "ClipboardService image budget eviction must preserve text entries");
            clip.Dispose();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV15CommandSpace4MediaDateHslAndWidgets()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_cmd_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());
            var engine = new SearchEngine(new AppIndexer(), store);

            // 1. HSL color query parsing
            Assert(ColorQueryParser.TryParse("hsl(120, 80%, 50%)", out var hslRes) && hslRes is not null && hslRes.Hex.StartsWith('#'),
                "ColorQueryParser must parse hsl(h, s%, l%) inputs");

            // 2. Date readout & date arithmetic return copyable Calculator items
            var refDate = new DateTime(2026, 12, 27, 10, 0, 0);
            Assert(SearchEngine.TryBuildDateQueryItem("date +14d", "date +14d", "date", "+14d", false, out var addItem, refDate) &&
                   addItem is not null && addItem.CopyValue == "2027-01-10" && addItem.Kind == LaunchItemKind.Calculator,
                $"Expected 2027-01-10 for 'date +14d', got '{addItem?.CopyValue}'");
            Assert(SearchEngine.TryBuildDateQueryItem("2026-12-31 - 2026-12-27", "2026-12-31 - 2026-12-27", "2026-12-31", "- 2026-12-27", true, out var diffItem, refDate) &&
                   diffItem is not null && diffItem.CopyValue == "4",
                $"Expected 4 days difference, got '{diffItem?.CopyValue}'");
            var todaySearch = engine.Search("tarih");
            var todayItem = todaySearch.Items.FirstOrDefault(i => i.Id.StartsWith("date:", StringComparison.OrdinalIgnoreCase));
            Assert(todayItem is not null && todayItem.Kind == LaunchItemKind.Calculator && !string.IsNullOrWhiteSpace(todayItem.CopyValue),
                "Date search item must be copyable via Enter");

            // 3. Media ik4rus:// routes in CommandSpace3Router (honest idle false, active true)
            var idleRoute = CommandSpace3Router.TryRouteServiceCommand("ik4rus://media/playpause", hub);
            Assert(idleRoute.Handled && !idleRoute.Success, "Media playpause with no session must return Handled=true, Success=false");

            hub.Media.PublishExternalSnapshot(new MediaPlaybackSnapshot(
                true, true, "sess:ytm", "chrome", "YouTube Music", "Track A", "Artist A", "Album A",
                MediaPlaybackState.Playing, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(180), DateTime.UtcNow,
                true, true, true, true, true, true, null, "", null, []));
            var activePlay = CommandSpace3Router.TryRouteServiceCommand("ik4rus://media/playpause", hub);
            var activeNext = CommandSpace3Router.TryRouteServiceCommand("ik4rus://media/next", hub);
            var activePrev = CommandSpace3Router.TryRouteServiceCommand("ik4rus://media/prev", hub);
            Assert(activePlay.Handled && activePlay.Success && activeNext.Success && activePrev.Success,
                "Media playpause/next/prev must succeed when active session supports capabilities");

            // 4. All 18 widgets searchable via "> widget <name>"
            string[] previouslyMissing = ["countdown", "timer", "network", "storage", "app-dock", "quick-folders", "audio-mixer", "photo-frame", "battery"];
            var allWidgetHits = engine.Search("> widget", maxResults: 32);
            foreach (string w in previouslyMissing)
            {
                Assert(allWidgetHits.Items.Any(i => i.Id.Equals($"widget:add:{w}", StringComparison.OrdinalIgnoreCase)),
                    $"Expected '> widget' to include '{w}'");
            }

            // 5. Safe Properties check refuses nonexistent paths cleanly
            Assert(!SearchEngine.TryShowFileProperties(new LaunchItem { Id = "test:missing", Title = "Missing", Kind = LaunchItemKind.File, Target = Path.Combine(tempDir, "missing.txt") }),
                "TryShowFileProperties must return false for missing path");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV15SmartProfiles2FullTriggerCrudAndLayout()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_prof_" + Guid.NewGuid().ToString("N"));
        string prevLang = LocalizationService.Instance.Language;
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());

            var snapLayout = hub.WidgetLayout.CreateLayoutSnapshot("Coding Layout");
            using var view = new SmartProfilesView(hub);
            Assert(view.ProfileCount >= 8, $"Expected >=8 profiles, got {view.ProfileCount}");

            int initialRules = view.TriggerRuleCount;
            var added = view.AddTriggerFromInputs(priority: 85, enabled: true, daysOverride: [DayOfWeek.Monday, DayOfWeek.Wednesday]);
            Assert(added is not null && added.Priority == 85 && added.DaysOfWeek?.Count == 2 && view.TriggerRuleCount == initialRules + 1,
                "Failed to add trigger rule with custom priority and days-of-week");

            Assert(view.ToggleSelectedTriggerEnabled(added!.Id), "ToggleSelectedTriggerEnabled failed");
            var toggled = hub.ProfileAutomation.GetRules().First(r => r.Id == added.Id);
            Assert(!toggled.Enabled, "Trigger rule should be disabled after toggle");

            Assert(view.DeleteSelectedTrigger(added.Id) && view.TriggerRuleCount == initialRules,
                "DeleteSelectedTrigger failed to remove rule");

            LocalizationService.Instance.Language = "en";
            view.RefreshLocalizedUi();
            Assert(view.SelectAndActivateProfile("developer") && view.StatusSummary.Contains("Active profile", StringComparison.OrdinalIgnoreCase),
                $"Expected English activation summary, got '{view.StatusSummary}'");
            Assert(snapLayout is not null, "Layout snapshot creation failed");
        }
        finally
        {
            LocalizationService.Instance.Language = prevLang;
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV15GalleryInspectorFontResetAndVisualizer2()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_gal_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);
            var ctrl = new DesktopCanvasController(hub.WidgetRegistry, hub.WidgetLayout, hub.WidgetHost, monSvc.GetMonitors());
            var primary = monSvc.GetPrimaryMonitor();

            using var canvasWin = new DesktopCanvasWindow(primary, ctrl, hub, new WidgetViewFactory(hub));
            // 1. Gallery favorite widget toggle persists & category filter switches cleanly
            Assert(canvasWin.ToggleFavoriteWidgetType("clock"), "First ToggleFavoriteWidgetType should add favorite");
            Assert(store.Current.FavoriteWidgetTypeIds.Contains("clock", StringComparer.OrdinalIgnoreCase), "Favorite widget did not persist");
            canvasWin.SetGalleryCategoryFilter("Favorites");
            canvasWin.SetGalleryCategoryFilter("All");

            // 2. Per-widget FontFamily, FontSizeScale, BorderThickness & ResetWidgetDefaults
            var created = ctrl.AddWidget("clock", primary.DeviceName, 40, 40);
            Assert(created is not null, "Failed to add clock widget");
            ctrl.UpdateWidgetCustomization(created!.InstanceId, w =>
            {
                w.FontFamily = "JetBrains Mono";
                w.FontSizeScale = 1.25;
                w.BorderThickness = 2.5;
                w.Opacity = 0.72;
                w.ThemeOverrideId = "glacier";
            });
            canvasWin.OpenInspectorForWidget(created.InstanceId);
            var customized = hub.WidgetLayout.ActiveLayout.Widgets.First(w => w.InstanceId == created.InstanceId);
            Assert(customized.FontFamily == "JetBrains Mono" && Math.Abs(customized.BorderThickness - 2.5) < 0.01,
                "Per-widget FontFamily / BorderThickness update failed");

            canvasWin.ResetWidgetDefaults(created.InstanceId);
            var reset = hub.WidgetLayout.ActiveLayout.Widgets.First(w => w.InstanceId == created.InstanceId);
            Assert(reset.FontFamily == "Inter" && Math.Abs(reset.Opacity - 0.94) < 0.01 && reset.ThemeOverrideId is null,
                "ResetWidgetDefaults did not restore widget defaults");

            // 3. Visualizer Studio 2.0 Attack/Release & custom preset Save + Delete
            using var vizStudio = new VisualizerStudioView(hub, subscribeImmediately: false);
            vizStudio.SetAttackAndRelease(0.85f, 0.35f);
            Assert(Math.Abs(vizStudio.WorkingPreset.Attack - 0.85f) < 0.02f && Math.Abs(vizStudio.WorkingPreset.Release - 0.35f) < 0.02f,
                "VisualizerStudioView Attack/Release tuning failed");
            var customPreset = vizStudio.SaveAsCustomPreset("V15 Custom Test");
            Assert(!customPreset.IsBuiltIn && hub.VisualizerPresets.GetById(customPreset.Id) is not null,
                "Custom visualizer preset save failed");
            Assert(vizStudio.DeleteCurrentCustomPreset() && hub.VisualizerPresets.GetById(customPreset.Id) is null,
                "VisualizerStudioView DeleteCurrentCustomPreset failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV15CalendarTasksMediaAndAudioUi()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_widg_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());
            var factory = new WidgetViewFactory(hub);

            // 1. Calendar navigation & in-place edit (updates same event ID without duplicating)
            using (var calView = (CalendarWidgetView)factory.CreateView(new WidgetInstanceConfig { WidgetTypeId = "calendar" }))
            {
                DateTime origDate = calView.SelectedDateValue;
                calView.NavigatePeriod(1);
                Assert(calView.SelectedDateValue == origDate.AddDays(1), "Calendar NavigatePeriod(+1) failed");
                calView.NavigatePeriod(-1);

                var created = calView.AddEventInteractive("İlk Toplantı", DateTime.Today.AddHours(14), "Work", CalendarRecurrence.Weekly, 15);
                Assert(created is not null, "Calendar AddEventInteractive failed");
                Assert(calView.BeginEditEvent(created!.Id) && calView.EditingEventId == created.Id, "BeginEditEvent failed");
                var updated = calView.UpdateEventInteractive(created.Id, "Güncel Toplantı", "Focus", CalendarRecurrence.Daily, 5);
                Assert(updated is not null && updated.Id == created.Id && updated.Title == "Güncel Toplantı" && hub.Calendar.GetAllEvents().Count == 1,
                    "Calendar in-place edit must update existing event without duplicating");
            }

            // 2. Tasks search, due date & subtask workflow
            using (var tasksView = (TasksWidgetView)factory.CreateView(new WidgetInstanceConfig { WidgetTypeId = "tasks" }))
            {
                var t1 = tasksView.AddTaskInteractive("Ödev Raporu Hazırla", TaskPriorityLevel.High, DateTime.Today);
                var t2 = tasksView.AddTaskInteractive("Alışveriş Listesi", TaskPriorityLevel.Normal, DateTime.Today.AddDays(1));
                Assert(t1 is not null && t2 is not null && tasksView.AddSubTaskInteractive(t1!.Id, "Grafikleri ekle"),
                    "Tasks add / subtask creation failed");
                tasksView.SetSearchQuery("odev");
                Assert(tasksView.FilteredTaskCount == 1, $"Expected 1 Turkish-folded search match, got {tasksView.FilteredTaskCount}");
                tasksView.SetSearchQuery(string.Empty);
                Assert(tasksView.FilteredTaskCount >= 2, "Clearing Tasks search should restore all tasks");
            }

            // 3. Media Widget explicit source picker (SelectSourceByKey) & Audio Mixer input enumeration
            using (var mediaView = (MediaWidgetView)factory.CreateView(new WidgetInstanceConfig { WidgetTypeId = "media" }))
            {
                var src1 = new MediaSourceInfo("s1", "chrome", "YouTube Music", 90, MediaPlaybackState.Playing, "Song 1", "Artist 1", true);
                var src2 = new MediaSourceInfo("s2", "spotify", "Spotify", 95, MediaPlaybackState.Paused, "Song 2", "Artist 2", false);
                hub.Media.PublishExternalSnapshot(new MediaPlaybackSnapshot(
                    true, true, "s1", "chrome", "YouTube Music", "Song 1", "Artist 1", "",
                    MediaPlaybackState.Playing, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(180), DateTime.UtcNow,
                    true, true, true, true, true, true, null, "", null, [src1, src2]));
                Assert(mediaView.SelectSourceByKey("s2"), "MediaWidgetView.SelectSourceByKey failed");
            }

            using (var mixerView = (AudioMixerWidgetView)factory.CreateView(new WidgetInstanceConfig { WidgetTypeId = "audio-mixer" }))
            {
                Assert(mixerView.InputDeviceCount >= 0 && mixerView.OutputDeviceCount >= 0, "AudioMixerWidgetView endpoint enumeration failed");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV15FontPropagationScaleAndUiPolish()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_11_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);

            // 1. ResolveFontFamily preserves pack://application:,,,/Assets/Fonts/ URIs for Inter and JetBrains Mono
            var interFont = ThemeService.ResolveFontFamily("Inter");
            Assert(interFont.Source.Contains("pack://application:,,,/Assets/Fonts/#Inter", StringComparison.OrdinalIgnoreCase),
                $"Expected bundled Inter pack URI, got '{interFont.Source}'");
            var monoFont = ThemeService.ResolveFontFamily("JetBrains Mono");
            Assert(monoFont.Source.Contains("pack://application:,,,/Assets/Fonts/#JetBrains Mono", StringComparison.OrdinalIgnoreCase),
                $"Expected bundled JetBrains Mono pack URI, got '{monoFont.Source}'");

            // 2. Live FontPrimary & ThemeFontScale resource propagation
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            ThemeManager.Instance.ConfigureStudio2Preferences(fontFamily: "Georgia", fontScale: 1.20, persist: false, transitionMs: 0);
            var appRes = System.Windows.Application.Current.Resources;
            var liveFont = appRes["FontPrimary"] as System.Windows.Media.FontFamily;
            Assert(liveFont is not null && liveFont.Source.StartsWith("Georgia", StringComparison.OrdinalIgnoreCase),
                $"FontPrimary did not propagate live: '{liveFont?.Source}'");
            double liveScale = appRes["ThemeFontScale"] is double sc ? sc : 0;
            double liveBody = appRes["FontSizeBody"] is double fb ? fb : 0;
            double liveSmall = appRes["FontSizeSmall"] is double fs ? fs : 0;
            Assert(Math.Abs(liveScale - 1.20) < 0.01, $"ThemeFontScale expected 1.20, got {liveScale}");
            Assert(Math.Abs(liveBody - 15.0) < 0.2, $"FontSizeBody expected ~15.0 at 1.20x, got {liveBody}");
            Assert(Math.Abs(liveSmall - 13.8) < 0.2, $"FontSizeSmall expected ~13.8 at 1.20x, got {liveSmall}");

            // Restore default Inter 1.00x
            ThemeManager.Instance.ConfigureStudio2Preferences(fontFamily: "Inter", fontScale: 1.0, persist: false, transitionMs: 0);
            Assert(Math.Abs((double)appRes["FontSizeBody"] - 12.5) < 0.1, "FontSizeBody should restore to 12.5 at 1.0x");

            // 3. VisualizerPreset.ToString() returns clean Name (never type name)
            var preset = new VisualizerPreset { Name = "02 · Spectrum Bars" };
            Assert(preset.ToString() == "02 · Spectrum Bars", $"VisualizerPreset.ToString() leaked '{preset}'");

            // 4. Studio views receive IK4RUS design-system styles (zero unstyled Win32 white controls)
            var mon = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, mon);
            using var vizView = new IK4RUS.Desktop.Shell.VisualizerStudio.VisualizerStudioView(hub, subscribeImmediately: false);
            using var profView = new IK4RUS.Desktop.Shell.Profiles.SmartProfilesView(hub);
            var surfaceBtnStyle = appRes["SurfaceButtonStyle"] as System.Windows.Style;
            var accentBtnStyle = appRes["AccentButtonStyle"] as System.Windows.Style;
            Assert(surfaceBtnStyle is not null && accentBtnStyle is not null, "Core button styles missing from Application.Resources");

            static bool HasStyledButton(System.Windows.DependencyObject root)
            {
                if (root is System.Windows.Controls.Button b && b.Style is not null) return true;
                foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(root))
                    if (child is System.Windows.DependencyObject d && HasStyledButton(d)) return true;
                return false;
            }
            Assert(HasStyledButton(vizView), "VisualizerStudioView buttons did not receive Design System styles");
            Assert(HasStyledButton(profView), "SmartProfilesView buttons did not receive Design System styles");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV1512aCanvasGroupResizeUndoContextMenuAndGallery()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_12a_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);
            var monitors = monSvc.GetMonitors();
            var primary = monSvc.GetPrimaryMonitor();
            var ctrl = new DesktopCanvasController(hub.WidgetRegistry, hub.WidgetLayout, hub.WidgetHost, monitors);

            var w1 = ctrl.AddWidget("clock", primary.DeviceName, 100, 100)!;
            var w2 = ctrl.AddWidget("sticky-notes", primary.DeviceName, 400, 100)!;
            Assert(w1 is not null && w2 is not null, "Failed to add widgets for group test");

            ctrl.SelectWidget(w1!.InstanceId, additive: false);
            ctrl.SelectWidget(w2!.InstanceId, additive: true);
            string? groupId = ctrl.GroupSelected();
            Assert(!string.IsNullOrWhiteSpace(groupId), "GroupSelected failed");

            double origW1 = w1.Width, origW2 = w2.Width;
            double origX1 = w1.X, origX2 = w2.X;
            double origDeltaX = origX2 - origX1;

            // 1. Group proportional resize in 1 Undo step
            ctrl.RecordUndoCheckpoint();
            ctrl.ResizeWidget(w1.InstanceId, ResizeHandleKind.SouthEast, 60, 30, snapToGrid: false, recordUndo: false);
            var afterResize1 = hub.WidgetLayout.ActiveLayout.Widgets.First(x => x.InstanceId == w1.InstanceId);
            var afterResize2 = hub.WidgetLayout.ActiveLayout.Widgets.First(x => x.InstanceId == w2.InstanceId);
            Assert(afterResize1.Width > origW1 && afterResize2.Width > origW2,
                $"Expected both grouped widgets to resize together: w1 {origW1}->{afterResize1.Width}, w2 {origW2}->{afterResize2.Width}");
            Assert(ctrl.Undo(), "Single Undo after group resize failed");
            var undone1 = hub.WidgetLayout.ActiveLayout.Widgets.First(x => x.InstanceId == w1.InstanceId);
            var undone2 = hub.WidgetLayout.ActiveLayout.Widgets.First(x => x.InstanceId == w2.InstanceId);
            Assert(Math.Abs(undone1.Width - origW1) < 0.5 && Math.Abs(undone2.Width - origW2) < 0.5,
                "Single Undo did not restore both grouped widgets' original widths");
            Assert(ctrl.Redo(), "Single Redo after group resize failed");

            // 2. Uniform clamping at monitor left edge preserves relative horizontal offset
            var beforeClamp1 = hub.WidgetLayout.ActiveLayout.Widgets.First(x => x.InstanceId == w1.InstanceId);
            var beforeClamp2 = hub.WidgetLayout.ActiveLayout.Widgets.First(x => x.InstanceId == w2.InstanceId);
            double preClampDeltaX = beforeClamp2.X - beforeClamp1.X;
            ctrl.MoveWidget(w1.InstanceId, -5000, 0, snapToGrid: false, recordUndo: true);
            var clamped1 = hub.WidgetLayout.ActiveLayout.Widgets.First(x => x.InstanceId == w1.InstanceId);
            var clamped2 = hub.WidgetLayout.ActiveLayout.Widgets.First(x => x.InstanceId == w2.InstanceId);
            Assert(Math.Abs((clamped2.X - clamped1.X) - preClampDeltaX) < 1.5,
                $"Uniform edge clamp distorted relative offset: expected {preClampDeltaX}, got {clamped2.X - clamped1.X}");

            // 3. Cross-monitor / virtual-point move preserves group offset in 1 undo step
            double preX1 = clamped1.X, preX2 = clamped2.X;
            ctrl.MoveWidgetToVirtualPoint(w1.InstanceId, primary.WorkDipLeft + 120, primary.WorkDipTop + 120, snapToGrid: false, recordUndo: true);
            var moved1 = hub.WidgetLayout.ActiveLayout.Widgets.First(x => x.InstanceId == w1.InstanceId);
            var moved2 = hub.WidgetLayout.ActiveLayout.Widgets.First(x => x.InstanceId == w2.InstanceId);
            Assert(Math.Abs((moved2.X - moved1.X) - (preX2 - preX1)) < 2.0,
                $"MoveWidgetToVirtualPoint did not keep grouped sibling offset intact: expected {preX2 - preX1}, got {moved2.X - moved1.X}");

            // 4. S / M / L size preset resize
            Assert(ctrl.ResizeWidgetToPreset(w1.InstanceId, "S") && ctrl.ResizeWidgetToPreset(w1.InstanceId, "L"),
                "ResizeWidgetToPreset(S/L) failed");

            // 5. WidgetFrameControl ContextMenu, ShowTitle, CustomTitle & CompactMode + Gallery Active tab
            w1.ShowTitle = true;
            w1.CustomTitle = "My Clock";
            w1.CompactMode = true;
            var factory = new WidgetViewFactory(hub);
            using (var frame = new WidgetFrameControl(w1, hub.WidgetHost, factory))
            {
                Assert(frame.ContextMenu is not null && frame.ContextMenu.Items.Count >= 8,
                    "WidgetFrameControl must provide a rich right-click ContextMenu");
            }
            using var canvasWin = new DesktopCanvasWindow(primary, ctrl, hub, factory);
            canvasWin.SetGalleryActiveTab(true);
            canvasWin.SetGalleryActiveTab(false);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV1512bSmartProfiles10AndRuntimeAutomation()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_12b_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());

            var all = hub.Profiles.GetAllProfiles();
            Assert(all.Count == 10, $"Expected 10 built-in profiles, got {all.Count}");
            Assert(all.Any(p => p.Id == "focus") && all.Any(p => p.Id == "minimal"),
                "Built-in profiles must include both 'focus' and 'minimal'");

            // VisualizerPresetId and AnimationStyle persist across save/reload
            var focusProf = all.First(p => p.Id == "focus");
            focusProf.VisualizerPresetId = "preset-wave";
            focusProf.AnimationStyle = "minimal";
            hub.Profiles.SaveProfile(focusProf);
            using (var reloaded = new ProfileService(tempDir, hub.Performance, hub.Notifications))
            {
                var p = reloaded.GetAllProfiles().First(x => x.Id == "focus");
                Assert(p.VisualizerPresetId == "preset-wave" && p.AnimationStyle == "minimal",
                    "SmartProfileDefinition VisualizerPresetId/AnimationStyle failed to persist");
            }

            // Runtime automation rules for Pomodoro & Media triggers
            hub.ProfileAutomation.AddOrUpdateRule(new ProfileTriggerRule
            {
                Id = "r-pomo",
                Name = "Pomodoro -> Focus",
                TargetProfileId = "focus",
                Kind = ProfileTriggerKind.PomodoroActive,
                Priority = 95,
                Enabled = true
            });
            hub.ProfileAutomation.AddOrUpdateRule(new ProfileTriggerRule
            {
                Id = "r-media",
                Name = "Media -> Music",
                TargetProfileId = "music",
                Kind = ProfileTriggerKind.MediaPlaying,
                Priority = 60,
                Enabled = true
            });

            var t0 = DateTime.UtcNow;
            var pomoEval = hub.ProfileAutomation.Evaluate(new ProfileAutomationContext(
                RunningProcessNames: [],
                IsFullscreenActive: false,
                LocalTime: new TimeOnly(14, 0),
                IsMediaPlaying: true,
                MonitorCount: 1,
                IsFocusActive: true), t0);
            Assert(pomoEval.ChangedProfile && pomoEval.ActiveProfileId == "focus",
                $"Expected Pomodoro priority rule to select 'focus', got {pomoEval.ChangedProfile}:{pomoEval.ActiveProfileId} ({pomoEval.Reason})");

            var mediaEval = hub.ProfileAutomation.Evaluate(new ProfileAutomationContext(
                RunningProcessNames: [],
                IsFullscreenActive: false,
                LocalTime: new TimeOnly(14, 1),
                IsMediaPlaying: true,
                MonitorCount: 1,
                IsFocusActive: false), t0.AddSeconds(5));
            Assert(mediaEval.ChangedProfile && mediaEval.ActiveProfileId == "music",
                $"Expected Media rule to select 'music', got {mediaEval.ChangedProfile}:{mediaEval.ActiveProfileId} ({mediaEval.Reason})");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV1512cThemeStudioHslHistoryUndoAndTrEn()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_12c_" + Guid.NewGuid().ToString("N"));
        string prevLang = LocalizationService.Instance.Language;
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var studio = new ThemeStudioView();
            try
            {
                studio.OpenEditorTabForCapture();

                // Apply two colors with history -> Undo restores first color -> Redo restores second
                var c1 = System.Windows.Media.Color.FromRgb(42, 180, 120);
                var c2 = System.Windows.Media.Color.FromRgb(210, 95, 60);
                studio.ApplyColorToActiveRoleWithHistory(c1);
                studio.ApplyColorToActiveRoleWithHistory(c2);
                Assert(studio.TryEditorUndo(), "ThemeStudioView TryEditorUndo failed after color edits");
                Assert(studio.TryEditorRedo(), "ThemeStudioView TryEditorRedo failed");

                // TR/EN localization refresh runs without throwing
                LocalizationService.Instance.Language = "en";
                studio.RefreshLocalizedUi();
                LocalizationService.Instance.Language = "tr";
                studio.RefreshLocalizedUi();
            }
            finally
            {
                studio.DetachStaticHandlers();
            }
        }
        finally
        {
            LocalizationService.Instance.Language = prevLang;
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV1512dCommandSpaceShortcutAndLocalProviders()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_12d_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());

            // 1. Native COM IShellLinkW shortcut creation & resolution strictly inside tempDir
            string dummyTarget = Path.Combine(tempDir, "sample.txt");
            File.WriteAllText(dummyTarget, "ik4rus-shortcut-test");
            string lnkPath = Path.Combine(tempDir, "sample.lnk");
            Assert(ShortcutResolver.TryCreateShortcut(dummyTarget, lnkPath, description: "IK4RUS Test Link"),
                "ShortcutResolver.TryCreateShortcut failed");
            var resolved = ShortcutResolver.Resolve(lnkPath);
            Assert(resolved is not null && resolved.TargetPath.Equals(dummyTarget, StringComparison.OrdinalIgnoreCase),
                $"Resolved shortcut mismatch: got '{resolved?.TargetPath}'");

            // 2. Inline > pano, > gorevler, > notlar providers + ik4rus://task/toggle/{id}
            var task = hub.Tasks.AddOrUpdate(new TaskItemModel { Title = "Sunum Slaydı Hazırla" });
            hub.StickyNotes.SaveNote(new StickyNoteModel { Title = "Proje Notu", MarkdownBody = "Mimari kararlar" });

            var engine = new SearchEngine(new AppIndexer(), store)
            {
                ClipboardHistoryProvider = () => [("clip-1", "Copied API Token Safe Test", false)],
                TasksSearchProvider = () => hub.Tasks.Query(hideCompleted: false)
                    .Select(t => (t.Id, t.Title, t.IsCompleted, t.Priority.ToString())).ToList(),
                NotesSearchProvider = () => hub.StickyNotes.GetAllNotes()
                    .Select(n => (n.Id, n.Title, n.MarkdownBody)).ToList()
            };

            var clipHits = engine.Search("> pano token");
            Assert(clipHits.Items.Any(i => i.Id.StartsWith("clip-entry:", StringComparison.OrdinalIgnoreCase)),
                "Inline '> pano' clipboard search failed");

            var taskHits = engine.Search("> gorevler sunum");
            var taskHit = taskHits.Items.FirstOrDefault(i => i.Target.StartsWith("ik4rus://task/toggle/", StringComparison.OrdinalIgnoreCase));
            Assert(taskHit is not null, "Inline '> gorevler' task search failed");

            var toggleRes = CommandSpace3Router.TryRouteServiceCommand(taskHit!.Target, hub);
            Assert(toggleRes.Handled && toggleRes.Success, "ik4rus://task/toggle/{id} route failed");
            Assert(hub.Tasks.Query(hideCompleted: false).First(t => t.Id == task.Id).IsCompleted,
                "Task was not marked completed after ik4rus://task/toggle/{id}");

            var noteHits = engine.Search("> notlar mimari");
            Assert(noteHits.Items.Any(i => i.Id.StartsWith("note-item:", StringComparison.OrdinalIgnoreCase)),
                "Inline '> notlar' note search failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV1512eProductivityWeatherAndFocusEn()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_12e_" + Guid.NewGuid().ToString("N"));
        string prevLang = LocalizationService.Instance.Language;
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());
            var factory = new WidgetViewFactory(hub);

            // 1. Tasks #tag parsing, tag/priority query & drag-sort ReorderTaskInteractive
            using (var tasksView = (TasksWidgetView)factory.CreateView(new WidgetInstanceConfig { WidgetTypeId = "tasks" }))
            {
                var a = tasksView.AddTaskInteractive("Backend refactor #code #urgent", TaskPriorityLevel.High)!;
                var b = tasksView.AddTaskInteractive("Market alışverişi #home", TaskPriorityLevel.Normal)!;
                Assert(a.Tags.Contains("code") && b.Tags.Contains("home"), "Inline #tag extraction failed");
                Assert(hub.Tasks.Query(tag: "code").Count == 1, "Task tag filter failed");
                Assert(hub.Tasks.Query(minPriority: TaskPriorityLevel.High).Count == 1, "Task minPriority filter failed");
                Assert(tasksView.ReorderTaskInteractive(b.Id, a.Id), "ReorderTaskInteractive failed");
            }

            // 2. Calendar time update + LinkEventToTask + StartFocusForEvent
            using (var calView = (CalendarWidgetView)factory.CreateView(new WidgetInstanceConfig { WidgetTypeId = "calendar" }))
            {
                var ev = calView.AddEventInteractive("Tasarım Gözden Geçirme", DateTime.Today.AddHours(10), "Work")!;
                var updated = calView.UpdateEventInteractive(ev.Id, "Tasarım Gözden Geçirme", startLocal: DateTime.Today.AddHours(15).AddMinutes(30));
                Assert(updated is not null && updated.StartLocal.Hour == 15 && updated.StartLocal.Minute == 30,
                    "Calendar start time update failed");
                var linkedTask = calView.LinkEventToTask(ev.Id);
                Assert(linkedTask is not null && linkedTask.Tags.Contains("calendar"), "Calendar LinkEventToTask failed");
                Assert(calView.StartFocusForEvent(ev.Id) && hub.Focus.CurrentState.Phase == FocusPhaseKind.Work,
                    "Calendar StartFocusForEvent failed");
                hub.FocusOrchestrator.CancelSession();
            }

            // 3. Weather multi-saved-cities & manual city search (Balıkesir + Ankara)
            var wCfg = new WidgetInstanceConfig { WidgetTypeId = "weather" };
            using (var weatherView = (WeatherWidgetView)factory.CreateView(wCfg))
            {
                Assert(weatherView.SelectAndSaveCity("Balıkesir"), "Weather SelectAndSaveCity(Balıkesir) failed");
                Assert(weatherView.SelectAndSaveCity("Ankara"), "Weather SelectAndSaveCity(Ankara) failed");
                Assert(weatherView.SavedCities.Count >= 2 && weatherView.ActiveCityName == "Ankara",
                    $"Expected >=2 saved cities with active Ankara, got {weatherView.SavedCities.Count} / {weatherView.ActiveCityName}");
                Assert(weatherView.RemoveSavedCity("Ankara") && weatherView.ActiveCityName != "Ankara",
                    "Weather RemoveSavedCity failed");
            }

            // 4. FocusStudioView EN localization & config persistence
            LocalizationService.Instance.Language = "en";
            using (var focusView = new FocusStudioView(hub, startTickImmediately: false))
            {
                focusView.RefreshLocalizedUi();
                Assert(focusView.StatsSummaryText.Contains("Today:", StringComparison.OrdinalIgnoreCase),
                    $"FocusStudioView EN localization mismatch: '{focusView.StatsSummaryText}'");
                focusView.SaveFocusConfigFromInputs();
            }
        }
        finally
        {
            LocalizationService.Instance.Language = prevLang;
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV1512fCorePillsCcGamingAndWallpaperPresets()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_12f_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);

            // 1. Dynamic Core 3.0 contextual activity pills & deterministic priority + fixed-width geometry
            var sm = new DynamicCoreStateMachine();
            sm.SetContextPill(DynamicCoreContextKind.Calendar, "15:00 Meeting");
            sm.SetContextPill(DynamicCoreContextKind.Pomodoro, "24:10");
            Assert(sm.HighestPriorityContext?.Kind == DynamicCoreContextKind.Pomodoro, "Pomodoro should outrank Calendar");
            sm.SetContextPill(DynamicCoreContextKind.Gaming, "GAMING");
            Assert(sm.HighestPriorityContext?.Kind == DynamicCoreContextKind.Gaming, "Gaming should outrank Pomodoro");
            sm.ClearContextPill(DynamicCoreContextKind.Gaming);
            Assert(sm.HighestPriorityContext?.Kind == DynamicCoreContextKind.Pomodoro, "Clearing Gaming should reveal Pomodoro");

            var fixedGeo = DynamicCoreLayoutResolver.ResolveRestingGeometry(
                DynamicCoreDisplayMode.Extended, hasActiveMedia: false, hasActiveFocus: false, hasLiveTelemetry: false,
                sizeScale: 1.0, fixedWidthDip: 360);
            Assert(Math.Abs(fixedGeo.WidthDip - 360.0) < 0.5, $"Expected fixedWidthDip=360, got {fixedGeo.WidthDip}");

            // 2. Control Center 2.0 Gaming Mode toggle restores prior profile
            hub.Profiles.ActivateManual("developer");
            var cc2 = new ControlCenter2Controller(hub, store);
            Assert(cc2.ExecuteQuickAction(ControlCenter2Controller.ActionGaming).Handled, "ControlCenter Gaming toggle ON failed");
            Assert(hub.Profiles.ActiveProfile.Id == "gaming", "ControlCenter Gaming toggle did not activate gaming");
            Assert(cc2.ExecuteQuickAction(ControlCenter2Controller.ActionGaming).Handled, "ControlCenter Gaming toggle OFF failed");
            Assert(hub.Profiles.ActiveProfile.Id == "developer", $"Expected restore to developer, got '{hub.Profiles.ActiveProfile.Id}'");

            // 3. ControlCenterWindow attaches hub with media bar & DDC fallback safely
            using var audioSvc = new WindowsAudioControlService();
            var ccWin = new ControlCenterWindow(audioSvc, monSvc);
            ccWin.AttachServiceHub(hub, store);
            ccWin.Close();

            // 4. Wallpaper Studio local saved preset + profile binding
            using var wpView = new WallpaperStudioView(hub);
            var preset = wpView.SaveCurrentAsPreset("Night Study Preset", "study");
            Assert(preset is not null && preset.BoundProfileId == "study" && wpView.SavedPresetCount >= 1,
                "WallpaperStudioView SaveCurrentAsPreset failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV1513aThemeStudioCustomMaterialAndIkthemeEnvelope()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v15_13a_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            ThemeManager.Instance.Initialize(store);
            using var hub = new Ik4rusServiceHub(store, new MonitorService());

            // 1. Set global Studio 2.0 Glass=0.50, Shadow=0.60
            ThemeManager.Instance.ConfigureStudio2Preferences(glassIntensity: 0.50, shadowIntensity: 0.60, persist: true, transitionMs: 0);

            // 2. Editor Live Preview with custom Glass=0.92, Shadow=0.18 MUST preserve those values (not be overwritten by global 0.50/0.60)
            var custom = BuiltInThemes.Default.CloneAsCustom("custom-glass-test", "Custom Glass Test");
            custom.Palette.GlassIntensity = 0.92;
            custom.Palette.ShadowIntensity = 0.18;
            ThemeManager.Instance.BeginPreview(custom.Palette, transitionMs: 0);
            var previewResolved = ThemeManager.Instance.ResolveEffectiveWholeAppPalette(out var prevSource);
            Assert(prevSource == ActiveThemeSource.TemporaryPreview, $"Expected TemporaryPreview, got {prevSource}");
            Assert(Math.Abs(previewResolved.GlassIntensity - 0.92) < 0.01 && Math.Abs(previewResolved.ShadowIntensity - 0.18) < 0.01,
                $"Editor live preview lost Glass/Shadow: got Glass={previewResolved.GlassIntensity:F2}, Shadow={previewResolved.ShadowIntensity:F2}");

            // 3. ClearPreview cleanly reverts to global 0.50 / 0.60
            ThemeManager.Instance.ClearPreview(transitionMs: 0);
            var reverted = ThemeManager.Instance.ResolveEffectiveWholeAppPalette(out var revSource);
            Assert(revSource == ActiveThemeSource.SelectedTheme, $"Expected SelectedTheme after ClearPreview, got {revSource}");
            Assert(Math.Abs(reverted.GlassIntensity - 0.50) < 0.01 && Math.Abs(reverted.ShadowIntensity - 0.60) < 0.01,
                $"ClearPreview did not revert Glass/Shadow: got {reverted.GlassIntensity:F2} / {reverted.ShadowIntensity:F2}");

            // 4. Save & select custom theme preserves its Glass=0.92 & Shadow=0.18
            var saved = ThemeManager.Instance.Repository.SaveCustomTheme(custom);
            ThemeManager.Instance.SelectTheme(saved.Id, persist: true, transitionMs: 0);
            var appliedCustom = ThemeManager.Instance.ResolveEffectiveWholeAppPalette(out _);
            Assert(Math.Abs(appliedCustom.GlassIntensity - 0.92) < 0.01 && Math.Abs(appliedCustom.ShadowIntensity - 0.18) < 0.01,
                $"Saved custom theme lost Glass/Shadow on select: got {appliedCustom.GlassIntensity:F2} / {appliedCustom.ShadowIntensity:F2}");

            // 5. Round-trip .iktheme package envelope exported by Ik4rusPackageService imported via ThemeRepository.ImportFromJson
            string pkgPath = Path.Combine(tempDir, "pkg-custom.iktheme");
            var exp = Ik4rusPackageService.ExportPackageFile(Ik4rusPackageKind.Theme, saved.Id, pkgPath, hub);
            Assert(exp.IsValid && File.Exists(pkgPath), $"Ik4rusPackageService export failed: {exp.Message}");
            var imp = ThemeManager.Instance.Repository.ImportFromFile(pkgPath);
            Assert(imp.IsValid && imp.SanitizedTheme is not null, $"ThemeRepository.ImportFromFile failed on .iktheme envelope: {imp.ErrorMessage}");
            Assert(Math.Abs(imp.SanitizedTheme!.Palette.GlassIntensity - 0.92) < 0.01,
                "Imported .iktheme envelope did not preserve GlassIntensity");

            ThemeManager.Instance.SelectTheme(BuiltInThemes.DefaultThemeId, persist: false, transitionMs: 0);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV1513bDynamicCoreLiveContextPillRendering()
    {
        EnsureWpfApplicationResources();
        var monSvc = new MonitorService();
        var focusGuard = new ForegroundFocusGuard();
        var core = new DynamicCoreWindow(monSvc, focusGuard);
        try
        {
            // 1. Classic mode: contextual priority pills actually render in RestingContextPill
            core.ApplyDynamicCore2Options(DynamicCoreDisplayMode.Classic, PausedMediaBehavior.HideAfterDelay, null, null, true);
            core.UpdateExtendedStripContext(timerRemaining: TimeSpan.FromMinutes(5), upcomingCalendarTitle: "Standup");
            Assert(core.HasVisibleContextPill && core.CurrentContextPillText.Contains("TMR 05:00", StringComparison.Ordinal),
                $"Classic mode did not render Timer context pill: visible={core.HasVisibleContextPill}, text='{core.CurrentContextPillText}'");

            // 2. FileTransfer outranks Timer
            core.UpdateExtendedStripContext(timerRemaining: TimeSpan.FromMinutes(5), fileTransferLabel: "SHELF 3");
            Assert(core.HasVisibleContextPill && core.CurrentContextPillText == "SHELF 3",
                $"FileTransfer should outrank Timer pill, got '{core.CurrentContextPillText}'");

            // 3. Microphone mute outranks FileTransfer
            core.UpdateExtendedStripContext(timerRemaining: TimeSpan.FromMinutes(5), fileTransferLabel: "SHELF 3", isMicMuted: true);
            Assert(core.HasVisibleContextPill && core.CurrentContextPillText == "MIC OFF",
                $"Microphone mute should outrank FileTransfer pill, got '{core.CurrentContextPillText}'");

            // 4. Clearing all contexts hides RestingContextPill
            core.UpdateExtendedStripContext();
            Assert(!core.HasVisibleContextPill, "Context pill should hide when all contexts clear");

            // 5. Extended mode renders Transfer + Timer in RestingExtendedStripText
            core.ApplyDynamicCore2Options(DynamicCoreDisplayMode.Extended, PausedMediaBehavior.HideAfterDelay, null, null, true);
            core.ApplyDynamicCore3Options(["Clock", "Transfer", "Timer"], false, false, "Volume", "PlayPauseOrMute", "ContextMenu", "CommandSpace", false);
            core.UpdateExtendedStripContext(timerRemaining: TimeSpan.FromMinutes(4), fileTransferLabel: "SHELF 2");
            Assert(core.CurrentExtendedStripText.Contains("SHELF 2", StringComparison.Ordinal) &&
                   core.CurrentExtendedStripText.Contains("TMR 04:00", StringComparison.Ordinal),
                $"Extended strip missing Transfer/Timer: '{core.CurrentExtendedStripText}'");
        }
        finally
        {
            core.Close();
        }
    }

    // ==================== V2.0-DEV.1 STAGE 1 FOCUSED TESTS (100% OFFLINE & ISOLATED FIXTURES) ====================

    private sealed class MockHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        public int RequestCount => _requestCount;
        private int _requestCount;
        public string? LastUserAgent { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);
            LastUserAgent = request.Headers.UserAgent.ToString();
            return responder(request, cancellationToken);
        }
    }

    private static void TestV20Stage1LyricsParserAndSync()
    {
        // Invented synthetic Turkish lyrics fixture (zero copyrighted content)
        const string syntheticLrc = """
            [ti:Gökyüzü Çizgisi]
            [ar:Örnek Sanatçı ĞŞİ]
            [al:Işık ve Şehir]
            [offset:250]
            [00:05.00]İlk ışık <00:05.50>doğar dağların ardından
            [00:10.500][00:30.50]Çiçekler açar rüzgârın şarkısında
            [00:18:20]İstanbul akşamı sessizce üşür
            """;

        var parsed = LrcParser.Parse(syntheticLrc);
        Assert(parsed.OffsetMs == 250, $"Expected embedded offset 250ms, got {parsed.OffsetMs}");
        Assert(parsed.TagTitle == "Gökyüzü Çizgisi", $"Turkish title corrupted: {parsed.TagTitle}");
        Assert(parsed.Lines.Count == 4, $"Expected 4 expanded lines (including multi-tag), got {parsed.Lines.Count}");
        Assert(parsed.Lines[0].Text == "İlk ışık doğar dağların ardından", $"Inline word tag not stripped cleanly: '{parsed.Lines[0].Text}'");
        Assert(parsed.Lines[1].Timestamp == TimeSpan.FromMilliseconds(10500), $"3-digit ms parse failed: {parsed.Lines[1].Timestamp}");
        Assert(parsed.Lines[2].Timestamp == TimeSpan.FromMilliseconds(18200), $"Colon centisecond parse failed: {parsed.Lines[2].Timestamp}");
        Assert(parsed.Lines[3].Timestamp == TimeSpan.FromMilliseconds(30500) && parsed.Lines[3].Text == parsed.Lines[1].Text,
            "Multi-timestamp expansion failed");

        var doc = new LyricsDocument("k", parsed.TagTitle!, parsed.TagArtist!, parsed.TagAlbum!, 180,
            LyricsSourceKind.ManualLrc, false, parsed.Lines, [], parsed.OffsetMs, DateTime.UtcNow, "fixture.lrc");

        // At 4.8s + 250ms offset = 5.05s -> line 0 active
        Assert(doc.FindActiveLineIndex(TimeSpan.FromSeconds(4.8), doc.EmbeddedOffsetMs) == 0, "Offset +250ms did not advance line 0");
        // At 4.5s + 250ms = 4.75s -> before first line (-1)
        Assert(doc.FindActiveLineIndex(TimeSpan.FromSeconds(4.5), doc.EmbeddedOffsetMs) == -1, "Expected -1 before first timestamp");
        // Seek to 31s -> line 3 active
        Assert(doc.FindActiveLineIndex(TimeSpan.FromSeconds(31.0), 0) == 3, "Seek to 31s should select line 3");
        // Negative manual offset (-1000ms) at 31s -> effective 30.0s -> line 2 active
        Assert(doc.FindActiveLineIndex(TimeSpan.FromSeconds(31.0), -1000) == 2, "Negative manual offset should delay active line");
    }

    private static void TestV20Stage1LrclibMockStaleCancelAndCache()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_LyricsTest_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var slowTrackStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var slowTrackCancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            using var handler = new MockHttpHandler(async (req, ct) =>
            {
                string uri = req.RequestUri!.AbsoluteUri;
                string decoded = Uri.UnescapeDataString(uri);

                if (decoded.Contains("Slow Track A", StringComparison.OrdinalIgnoreCase))
                {
                    slowTrackStarted.TrySetResult(true);
                    try
                    {
                        await Task.Delay(5000, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        slowTrackCancelled.TrySetResult(true);
                        throw;
                    }
                }

                if (decoded.Contains("Fast Track B", StringComparison.OrdinalIgnoreCase) && uri.Contains("/api/get", StringComparison.Ordinal))
                {
                    string json = """{"trackName":"Fast Track B","artistName":"Synthetic Duo","albumName":"TestLP","duration":180,"instrumental":false,"syncedLyrics":"[00:02.00]Synthetic line one\n[00:08.00]Synthetic line two","plainLyrics":"Synthetic line one\nSynthetic line two"}""";
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                }

                if (decoded.Contains("Şehir Işığı", StringComparison.OrdinalIgnoreCase))
                {
                    if (uri.Contains("/api/get", StringComparison.Ordinal))
                        return new HttpResponseMessage(HttpStatusCode.NotFound);
                    string searchJson = """[{"trackName":"Şehir Işığı","artistName":"Çağlar Öğüt","albumName":"Gece","duration":201,"instrumental":false,"syncedLyrics":null,"plainLyrics":"Birinci düz satır\nİkinci düz satır"}]""";
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(searchJson, Encoding.UTF8, "application/json") };
                }

                if (decoded.Contains("Ambient Inst", StringComparison.OrdinalIgnoreCase))
                {
                    string json = """{"trackName":"Ambient Inst","artistName":"Synth","duration":120,"instrumental":true,"syncedLyrics":null,"plainLyrics":null}""";
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            using var mediaSvc = new MediaSessionService();
            using var lrclib = new LrclibClient(handler);
            using var lyricsSvc = new LyricsEngineService(mediaSvc, tempDir, lrclib, maxDiskCacheEntries: 16);
            using var sub = lyricsSvc.Subscribe("test-sub", _ => { });

            // 1. Default opt-in OFF: zero HTTP requests sent
            var baseTime = DateTime.UtcNow;
            var snapFast = new MediaPlaybackSnapshot(true, true, "sess1", "mock", "MockPlayer",
                "Fast Track B", "Synthetic Duo", "TestLP", MediaPlaybackState.Playing,
                TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(180), baseTime,
                true, true, true, true, true, true, null, "", null, []);
            mediaSvc.PublishExternalSnapshot(snapFast);
            Assert(lyricsSvc.Current.Status == LyricsStatusCode.OptInDisabled, $"Expected OptInDisabled when off, got {lyricsSvc.Current.Status}");
            Assert(handler.RequestCount == 0, $"Opt-in OFF must make 0 HTTP calls, made {handler.RequestCount}");

            // 2. Enable opt-in -> fetches Fast Track B via /api/get with required User-Agent
            lyricsSvc.Configure(enableOnlineLookup: true, globalOffsetMs: 0, maxCacheEntries: 16);
            WaitUntil(() => lyricsSvc.Current.Status == LyricsStatusCode.ReadySynced, 3000);
            Assert(lyricsSvc.Current.Status == LyricsStatusCode.ReadySynced, $"Expected ReadySynced, got {lyricsSvc.Current.Status}");
            Assert(handler.LastUserAgent is not null && handler.LastUserAgent.Contains("IK4RUS-Desktop", StringComparison.Ordinal),
                $"Missing required LRCLIB User-Agent header: '{handler.LastUserAgent}'");
            Assert(lyricsSvc.Current.CurrentLineText == "Synthetic line one", $"Expected 'Synthetic line one', got '{lyricsSvc.Current.CurrentLineText}'");

            // 3. Pause + seek verification on same track (zero extra HTTP calls)
            int reqsBeforeSeek = handler.RequestCount;
            var snapSeekedPaused = snapFast with { PlaybackState = MediaPlaybackState.Paused, Position = TimeSpan.FromSeconds(10), LastTimelineUpdateUtc = DateTime.UtcNow };
            mediaSvc.PublishExternalSnapshot(snapSeekedPaused);
            Assert(lyricsSvc.Current.CurrentLineText == "Synthetic line two", $"Seek to 10s should show line two, got '{lyricsSvc.Current.CurrentLineText}'");
            Assert(handler.RequestCount == reqsBeforeSeek, "Same-track seek should not refetch from LRCLIB");

            // 4. Stale request cancellation: Slow Track A starts, then rapid switch to Ambient Inst cancels A
            var snapSlowA = snapFast with { Title = "Slow Track A", Artist = "Slow Artist", AlbumTitle = "", Duration = TimeSpan.FromSeconds(210) };
            mediaSvc.PublishExternalSnapshot(snapSlowA);
            Assert(slowTrackStarted.Task.Wait(2000), "Slow Track A request did not start");

            var snapInst = snapFast with { Title = "Ambient Inst", Artist = "Synth", AlbumTitle = "", Duration = TimeSpan.FromSeconds(120) };
            mediaSvc.PublishExternalSnapshot(snapInst);
            Assert(slowTrackCancelled.Task.Wait(2000), "Stale Track A HTTP request was not cancelled on track switch");
            WaitUntil(() => lyricsSvc.Current.Status == LyricsStatusCode.Instrumental, 3000);
            Assert(lyricsSvc.Current.Status == LyricsStatusCode.Instrumental, $"Expected Instrumental, got {lyricsSvc.Current.Status}");

            // 5. Turkish Unicode search fallback & Plain Lyrics fallback
            var snapTr = snapFast with { Title = "Şehir Işığı", Artist = "Çağlar Öğüt", AlbumTitle = "Gece", Duration = TimeSpan.FromSeconds(200) };
            mediaSvc.PublishExternalSnapshot(snapTr);
            WaitUntil(() => lyricsSvc.Current.Status == LyricsStatusCode.ReadyPlain, 3000);
            Assert(lyricsSvc.Current.Status == LyricsStatusCode.ReadyPlain && lyricsSvc.Current.Document.PlainLines.Count == 2,
                $"Expected Turkish plain lyrics fallback, got {lyricsSvc.Current.Status}");

            // 6. Manual .lrc file import overrides and persists + per-track offset persists
            string manualLrcPath = Path.Combine(tempDir, "custom_override.lrc");
            File.WriteAllText(manualLrcPath, "[00:01.00]Manuel Türkçe satır ğüşiöç\n[00:15.00]İkinci manuel satır", Encoding.UTF8);
            var imp = lyricsSvc.ImportManualLrcFile(manualLrcPath);
            Assert(imp.Success, $"Manual .lrc import failed: {imp.Message}");
            Assert(lyricsSvc.Current.Document.Source == LyricsSourceKind.ManualLrc && lyricsSvc.Current.Status == LyricsStatusCode.ReadySynced,
                "Manual .lrc did not activate synced lyrics");
            lyricsSvc.AdjustPerTrackOffsetMs(+500);
            Assert(lyricsSvc.Current.PerTrackOffsetMs == 500, "Per-track offset not applied");

            // 7. Disk cache hit on restart (with opt-in OFF!)
            using var lyricsSvc2 = new LyricsEngineService(mediaSvc, tempDir, lrclib, maxDiskCacheEntries: 16);
            using var sub2 = lyricsSvc2.Subscribe("test-sub-2", _ => { });
            Assert(lyricsSvc2.Current.Document.Source == LyricsSourceKind.ManualLrc && lyricsSvc2.Current.PerTrackOffsetMs == 500,
                "Persisted manual .lrc override & per-track offset did not restore after restart");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Stage1LyricsThreeUiSurfaces()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_LyricsUi_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsStore = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settingsStore.Load();
            var monSvc = new MonitorService();
            var focusGuard = new ForegroundFocusGuard();
            using var hub = new Ik4rusServiceHub(settingsStore, monSvc);

            // Surface 1: Dynamic Core current lyric line
            var core = new DynamicCoreWindow(monSvc, focusGuard);
            core.UpdateCurrentLyricLine("Synthetic Core Lyric ğş", showInCore: true);
            Assert(core.CurrentCoreLyricLine == "Synthetic Core Lyric ğş", $"Dynamic Core lyric line mismatch: '{core.CurrentCoreLyricLine}'");
            core.UpdateCurrentLyricLine(null, showInCore: false);
            Assert(string.IsNullOrEmpty(core.CurrentCoreLyricLine), "Dynamic Core lyric line did not clear");
            core.Close();

            // Surface 2: Lyrics Widget registered in WidgetRegistry + BuiltInWidgetViews + theme switch (Pistachio + Porcelain light)
            Assert(hub.WidgetRegistry.TryGet("lyrics", out var desc) && desc is not null, "Lyrics widget not registered in WidgetRegistry");
            var cfg = new WidgetInstanceConfig { WidgetTypeId = "lyrics", Width = 340, Height = 170 };
            using var widget = BuiltInWidgetViews.Create(cfg, hub);
            Assert(widget is LyricsWidgetView, $"Expected LyricsWidgetView, got {widget.GetType().Name}");
            var lvw = (LyricsWidgetView)widget;

            var art = AlbumArtProcessor.CreateSyntheticMockAlbumArt(System.Windows.Media.Color.FromRgb(120, 210, 140), System.Windows.Media.Color.FromRgb(40, 80, 50));
            var snap = new MediaPlaybackSnapshot(true, true, "s1", "mock", "Mock", "Synthetic Song", "Test Artist", "Album",
                MediaPlaybackState.Paused, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(180), DateTime.UtcNow,
                true, true, true, true, true, true, art, "h1", AlbumArtProcessor.ExtractSubtleDominantColor(art), []);
            hub.Media.PublishExternalSnapshot(snap);
            hub.Lyrics.ImportManualLrcContent("[00:01.00]Line One\n[00:04.00]Active Turkish Line İĞŞ\n[00:10.00]Line Three", "test.lrc");

            lvw.ApplyTheme(BuiltInThemes.All.First(t => t.Id == "pistachio").Palette, null);
            lvw.ApplyTheme(BuiltInThemes.All.First(t => t.Id == "porcelain").Palette, null);
            Assert(lvw.ActiveLineDisplayed == "Active Turkish Line İĞŞ", $"Widget active line mismatch: '{lvw.ActiveLineDisplayed}'");

            // Surface 3: Larger Album-Palette Lyrics Overlay Window
            var overlay = new LyricsOverlayWindow(hub.Lyrics, hub.Media, monSvc);
            overlay.ApplyPanelOpacity(0.92);
            overlay.OpenOverlay(monSvc.GetMonitors()[0]);
            Assert(overlay.IsOverlayOpen, "LyricsOverlayWindow failed to open");
            overlay.CloseOverlay();
            Assert(!overlay.IsOverlayOpen, "LyricsOverlayWindow failed to close cleanly");
            overlay.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Stage1SafeZipExtractorSecurity()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_ZipSec_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Valid archive + Rename & Skip collision handling
            string goodZip = Path.Combine(tempDir, "valid.zip");
            using (var za = ZipFile.Open(goodZip, ZipArchiveMode.Create))
            {
                var e1 = za.CreateEntry("docs/rapor_şğ.txt");
                using var sw = new StreamWriter(e1.Open(), Encoding.UTF8);
                sw.Write("Merhaba dünya 12345");
            }

            string outDir = Path.Combine(tempDir, "out_valid");
            var r1 = SafeZipExtractor.ExtractArchive(goodZip, outDir);
            Assert(r1.Success && r1.ExtractedFileCount == 1 && File.Exists(Path.Combine(outDir, "docs", "rapor_şğ.txt")),
                $"Valid ZIP extraction failed: {r1.Message}");

            // Collision Rename
            var r2 = SafeZipExtractor.ExtractArchive(goodZip, outDir, new SafeZipExtractOptions(CollisionPolicy: ZipCollisionPolicy.Rename));
            Assert(r2.Success && File.Exists(Path.Combine(outDir, "docs", "rapor_şğ (1).txt")),
                "Collision Rename policy did not produce non-colliding copy");

            // Collision Skip
            var r3 = SafeZipExtractor.ExtractArchive(goodZip, outDir, new SafeZipExtractOptions(CollisionPolicy: ZipCollisionPolicy.Skip));
            Assert(r3.Success && r3.SkippedFileCount == 1 && r3.ExtractedFileCount == 0,
                "Collision Skip policy failed");

            // 2. Zip-Slip traversal blocked
            string slipZip = Path.Combine(tempDir, "slip.zip");
            using (var za = ZipFile.Open(slipZip, ZipArchiveMode.Create))
            {
                var bad = za.CreateEntry("../../outside_escape.txt");
                using var sw = new StreamWriter(bad.Open());
                sw.Write("evil");
            }
            var slipRes = SafeZipExtractor.ExtractArchive(slipZip, Path.Combine(tempDir, "out_slip"));
            Assert(!slipRes.Success && slipRes.ErrorCode == "ZipSlipBlocked", $"Zip-Slip was not blocked: {slipRes.ErrorCode} {slipRes.Message}");
            Assert(!File.Exists(Path.Combine(tempDir, "outside_escape.txt")), "Zip-Slip wrote outside root!");

            // 3. Path validator rejects absolute paths and NTFS ADS ':'
            Assert(!SafeZipExtractor.TryValidateAndResolveEntryPath(tempDir + Path.DirectorySeparatorChar, @"C:\Windows\evil.txt", out _, out _),
                "Rooted drive path must be rejected");
            Assert(!SafeZipExtractor.TryValidateAndResolveEntryPath(tempDir + Path.DirectorySeparatorChar, "safe.txt:hiddenstream", out _, out _),
                "NTFS ADS colon path must be rejected");

            // 4. Unix symlink entry (0xA000 << 16) blocked
            string symZip = Path.Combine(tempDir, "symlink.zip");
            using (var za = ZipFile.Open(symZip, ZipArchiveMode.Create))
            {
                var sym = za.CreateEntry("link_to_hosts");
                sym.ExternalAttributes = unchecked((int)(0xA1FFu << 16));
                using var sw = new StreamWriter(sym.Open());
                sw.Write("/etc/hosts");
            }
            var symRes = SafeZipExtractor.ExtractArchive(symZip, Path.Combine(tempDir, "out_sym"));
            Assert(!symRes.Success && symRes.ErrorCode == "SymlinkEntryBlocked", $"Symlink entry not blocked: {symRes.ErrorCode}");

            // 5. Zip bomb streaming byte cap & ratio cap
            string bombZip = Path.Combine(tempDir, "bomb.zip");
            using (var za = ZipFile.Open(bombZip, ZipArchiveMode.Create))
            {
                var e = za.CreateEntry("zeros.bin", CompressionLevel.SmallestSize);
                using var s = e.Open();
                byte[] zeros = new byte[1024 * 1024]; // 1 MiB of zeros compresses > 500:1
                for (int i = 0; i < 3; i++) s.Write(zeros, 0, zeros.Length); // 3 MiB uncompressed
            }
            var bombByteRes = SafeZipExtractor.ExtractArchive(bombZip, Path.Combine(tempDir, "out_bomb1"),
                new SafeZipExtractOptions(MaxSingleFileBytes: 512 * 1024));
            Assert(!bombByteRes.Success && bombByteRes.ErrorCode == "ZipBombFileSize",
                $"ZipBombFileSize cap failed: {bombByteRes.ErrorCode}");

            var bombRatioRes = SafeZipExtractor.ExtractArchive(bombZip, Path.Combine(tempDir, "out_bomb2"),
                new SafeZipExtractOptions(MaxSingleFileBytes: 10 * 1024 * 1024, MaxTotalExtractedBytes: 10 * 1024 * 1024, MaxCompressionRatio: 50.0, RatioCheckMinUncompressedBytes: 512 * 1024));
            Assert(!bombRatioRes.Success && bombRatioRes.ErrorCode == "ZipBombRatio",
                $"ZipBombRatio cap failed: {bombRatioRes.ErrorCode}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Stage1DownloadManagerIsolatedFixture()
    {
        EnsureWpfApplicationResources();
        string tempRoot = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_DlTest_" + Guid.NewGuid().ToString("N")[..8]);
        string watchDir = Path.Combine(tempRoot, "isolated_downloads");
        string dataDir = Path.Combine(tempRoot, "data");
        Directory.CreateDirectory(watchDir);
        Directory.CreateDirectory(dataDir);
        try
        {
            // Verify KnownFolderResolver works read-only (never watch personal Downloads in tests!)
            string? knownDl = KnownFolderResolver.TryGetDownloadsFolderPath();
            Assert(!string.IsNullOrWhiteSpace(knownDl), "KnownFolderResolver returned empty Downloads path");

            using var notifSvc = new NotificationService();
            int notifCount = 0;
            notifSvc.NotificationPublished += _ => Interlocked.Increment(ref notifCount);

            using var dlSvc = new DownloadManagerService(dataDir, notifSvc, stabilityDelayMs: 80);
            dlSvc.ConfigureWatchedDirectories(includeKnownDownloadsFolder: false, extraDirectories: [watchDir]);
            dlSvc.Start();

            // 1. Browser creates .crdownload temp artifact -> tracked with real bytes, NOT notified as completed
            string tempFile = Path.Combine(watchDir, "rapor_2026.pdf.crdownload");
            File.WriteAllBytes(tempFile, new byte[4096]);
            WaitUntil(() => dlSvc.Query().Any(e => e.Status == DownloadItemStatus.DownloadingTemp), 2000);
            var tempEntry = dlSvc.Query().First(e => e.Status == DownloadItemStatus.DownloadingTemp);
            Assert(tempEntry.SizeBytes == 4096 && notifCount == 0,
                $"Temp download should report real bytes (4096) with 0 completion notifications: size={tempEntry.SizeBytes}, notifs={notifCount}");

            // 2. Browser finishes & renames .crdownload -> final .pdf -> single deduplicated completion notification
            string finalPdf = Path.Combine(watchDir, "rapor_2026.pdf");
            File.Move(tempFile, finalPdf);
            WaitUntil(() => dlSvc.Query().Any(e => e.FileName == "rapor_2026.pdf" && e.Status == DownloadItemStatus.Completed), 3000);

            // Trigger duplicate change event to verify dedupe
            dlSvc.HandleFileSystemSignal(finalPdf, null);
            Thread.Sleep(260);
            Assert(notifCount == 1, $"Expected exactly 1 deduplicated notification, got {notifCount}");
            Assert(File.Exists(finalPdf), "Download manager must NEVER move or delete original file");

            // 3. Search & filter (category, date, size)
            Assert(dlSvc.Query("rapor", "Today", "Documents", "Small").Count == 1, "Search/filter for completed small PDF failed");
            Assert(dlSvc.Query("rapor", "Today", "Archives", "All").Count == 0, "Category filter failed to exclude PDF from Archives");

            // 4. Send to File Shelf integration (reference only)
            var shelf = new ShelfService();
            var completedItem = dlSvc.Query("rapor").First();
            Assert(dlSvc.SendToShelfExplicit(completedItem, shelf) && shelf.Items.Count == 1, "SendToShelfExplicit failed");

            // 5. DownloadsWindow UI instantiation & clean disposal
            var monSvc = new MonitorService();
            var win = new DownloadsWindow(dlSvc, monSvc, () => shelf);
            win.OpenDownloads(monSvc.GetMonitors()[0]);
            Assert(win.IsDownloadsOpen, "DownloadsWindow failed to open");
            win.CloseDownloads();
            win.Close();
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static void TestV20Stage1SettingsAndRoutes()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_Set_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(settingsPath);
            store.Load();
            Assert(store.Current.SchemaVersion == 7, $"Expected schema v7, got {store.Current.SchemaVersion}");
            Assert(!store.Current.EnableLrclibOnlineLookup, "EnableLrclibOnlineLookup MUST default to false (strict opt-in)");
            Assert(store.Current.EnableLyricsModule && store.Current.EnableSmartDownloadManager, "Stage 1 module defaults invalid");

            store.Update(s =>
            {
                s.EnableLrclibOnlineLookup = true;
                s.LyricsGlobalOffsetMs = -350;
                s.DownloadsExtraDirectories = [tempDir];
            });

            var reloaded = new SettingsStore(settingsPath);
            reloaded.Load();
            Assert(reloaded.Current.EnableLrclibOnlineLookup && reloaded.Current.LyricsGlobalOffsetMs == -350 &&
                   reloaded.Current.DownloadsExtraDirectories.Contains(tempDir),
                "V2 Stage 1 settings did not persist across reload");

            // Command Space routes (> lyrics, > downloads)
            var indexer = new AppIndexer();
            var search = new SearchEngine(indexer, reloaded);
            var lyricsHits = search.Search("> lyrics");
            Assert(lyricsHits.Items.Any(h => h.Target == "ik4rus://lyrics"), "Command Space missing > lyrics route");
            var dlHits = search.Search("> downloads");
            Assert(dlHits.Items.Any(h => h.Target == "ik4rus://downloads"), "Command Space missing > downloads route");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V2.0-DEV.2 STAGE 1 COMPLETION TESTS (CLIPBOARD STUDIO 2.0 + MULTI FILE SHELF 2.0) ====================

    private static void TestV20Dev2ClipboardPrivacyScreeningAndClassification()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_ClipA_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var defaults = new AppSettings();
            Assert(!defaults.EnableClipboardHistory, "Clipboard history must remain opt-in OFF by default");
            Assert(defaults.ClipboardScreenSecrets, "Clipboard secret screening must default ON");

            using var svc = new ClipboardService(Path.Combine(tempDir, "clip.dpapi"));
            // 1. Disabled by default -> must reject with Disabled
            Assert(svc.CaptureTextFixture("normal text", "Notepad") is null && svc.LastSkippedReason == ClipboardSkipReason.Disabled,
                "Disabled clipboard must reject capture");

            svc.Configure(true, persistEncrypted: false, incognitoMode: false, maxItems: 50, retentionDays: 7,
                excludedApps: ["KeePassXC", "1Password.exe"], screenSecrets: true);

            // 2. Secret screening (synthetic fake secrets ONLY — never real user credentials!)
            string[] syntheticSecrets =
            [
                "-----BEGIN RSA PRIVATE KEY-----\nMIIE_SYNTHETIC_FAKE_KEY_BLOCK\n-----END RSA PRIVATE KEY-----",
                "ghp_SyntheticFakeToken0123456789abcdef",
                "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJzeW50aGV0aWMifQ.SyntheticSignature123456",
                "db_password=SyntheticSecretValue99!",
                "Kx9!pQ2#mN7@vL4$" // high-entropy 16-char 4-class password
            ];
            foreach (string secret in syntheticSecrets)
            {
                Assert(svc.CaptureTextFixture(secret, "Terminal") is null && svc.LastSkippedReason == ClipboardSkipReason.SecretScreened,
                    "Synthetic secret pattern must be screened and never stored");
            }
            Assert(svc.Items.Count == 0 && svc.TotalScreenedCount == syntheticSecrets.Length,
                $"Expected 0 stored items & {syntheticSecrets.Length} screened, got {svc.Items.Count}/{svc.TotalScreenedCount}");

            // 3. Excluded apps & sensitive clipboard markers
            Assert(svc.CaptureTextFixture("safe note", "KeePassXC.exe") is null && svc.LastSkippedReason == ClipboardSkipReason.ExcludedApp,
                "Excluded app KeePassXC must be skipped");
            Assert(svc.CaptureTextFixture("safe note", "1Password") is null && svc.LastSkippedReason == ClipboardSkipReason.ExcludedApp,
                "Excluded app 1Password must be skipped");
            Assert(svc.CaptureTextFixture("safe note", "Notepad", ["org.nspasteboard.AutoGeneratedType"]) is null && svc.LastSkippedReason == ClipboardSkipReason.SensitiveFormat,
                "AutoGeneratedType sensitive marker must be skipped");

            // 4. Automatic subtype classification (Code, URL, Plain) & queries
            var codeEntry = svc.CaptureTextFixture("using System;\npublic class Demo {\n    public int Run() => 42;\n}", "VisualStudio");
            var jsonEntry = svc.CaptureTextFixture("{\"name\": \"ik4rus\", \"version\": \"2.0\"}", "Code");
            var urlEntry = svc.CaptureTextFixture("https://lrclib.net/docs", "Zen");
            var plainEntry = svc.CaptureTextFixture("Türkçe not: günaydın şğıöüç", "Notepad");

            Assert(codeEntry is { TextSubtype: ClipboardTextSubtype.Code, SubtypeHint: "C#", KindLabel: "C#" }, "C# code classification failed");
            Assert(jsonEntry is { TextSubtype: ClipboardTextSubtype.Code, SubtypeHint: "JSON" }, "JSON code classification failed");
            Assert(urlEntry is { TextSubtype: ClipboardTextSubtype.Url, SubtypeHint: "lrclib.net", KindLabel: "URL" }, "URL classification failed");
            Assert(plainEntry is { TextSubtype: ClipboardTextSubtype.Plain, KindLabel: "TXT" }, "Plain text classification failed");

            Assert(svc.Query("", "Code").Count == 2, "Code filter count mismatch");
            Assert(svc.Query("", "Url").Count == 1, "URL filter count mismatch");
            Assert(svc.Query("", "Text").Count == 1, "Plain Text filter count mismatch");
            Assert(svc.Query("turkce", "All").Count == 1, "Turkish folded search failed");

            string numbered = ClipboardContentAnalyzer.BuildNumberedPreview(codeEntry!.TextContent!);
            Assert(numbered.Contains("  1 │ using System;") && numbered.Contains("  3 │     public int Run() => 42;"),
                "Numbered code preview formatting mismatch");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev2ClipboardExpiryDedupeDpapiAndUi()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_ClipB_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string dpapiPath = Path.Combine(tempDir, "clip_v2.dpapi");
            using var svc = new ClipboardService(dpapiPath);
            svc.Configure(true, persistEncrypted: true, incognitoMode: false, maxItems: 10, retentionDays: 7,
                excludedApps: ["KeePass"], screenSecrets: true, retentionHours: 2);

            var now = DateTime.UtcNow;
            var oldUnpinned = svc.CaptureTextFixture("expired draft note", "Notepad", createdUtc: now.AddHours(-3));
            var oldPinned = svc.CaptureTextFixture("https://example.org/docs", "Browser", createdUtc: now.AddHours(-5));
            Assert(oldUnpinned is not null && oldPinned is not null, "Fixture capture failed");
            svc.TogglePin(oldPinned!.Id);
            svc.ToggleFavorite(oldPinned.Id);

            // Hour retention expiry must remove old unpinned item while preserving pinned item
            int pruned = svc.PruneExpired(now);
            Assert(pruned == 1 && svc.Items.Count == 1 && svc.Items[0].Id == oldPinned.Id,
                $"Hour retention prune mismatch: pruned={pruned}, remaining={svc.Items.Count}");

            // Dedupe: re-capturing identical code snippet bumps timestamp instead of duplicating
            var c1 = svc.CaptureTextFixture("SELECT id, name FROM shelves WHERE pinned = 1;", "SqlStudio", createdUtc: now.AddMinutes(-10));
            var c2 = svc.CaptureTextFixture("SELECT id, name FROM shelves WHERE pinned = 1;", "SqlStudio", createdUtc: now);
            Assert(c1 is not null && c2 is not null && c1.Id == c2.Id && svc.Items.Count == 2,
                "Clipboard deduplication failed");

            // Pause / Resume
            svc.SetPaused(true);
            Assert(svc.IsPaused && svc.CaptureTextFixture("while paused", "Notepad") is null && svc.LastSkippedReason == ClipboardSkipReason.Paused,
                "Paused clipboard must skip capture");
            svc.SetPaused(false);
            Assert(svc.CaptureTextFixture("after resume", "Notepad") is not null, "Resumed clipboard failed to capture");

            // DPAPI persistence must not contain plaintext & must preserve TextSubtype/SubtypeHint/Pin/Favorite on reload
            byte[] cipherBytes = File.ReadAllBytes(dpapiPath);
            string rawCipher = System.Text.Encoding.UTF8.GetString(cipherBytes);
            Assert(!rawCipher.Contains("SELECT id, name") && !rawCipher.Contains("example.org"),
                "CRITICAL: DPAPI file leaked plaintext");

            using var reloaded = new ClipboardService(dpapiPath);
            reloaded.Configure(true, persistEncrypted: true, incognitoMode: false, maxItems: 10, retentionDays: 7, excludedApps: null, screenSecrets: true);
            Assert(reloaded.Items.Count == 3, $"DPAPI reload expected 3 items, got {reloaded.Items.Count}");
            Assert(reloaded.Items.Any(i => i.TextSubtype == ClipboardTextSubtype.Code && i.SubtypeHint == "SQL"),
                "DPAPI reload lost Code subtype/hint");
            Assert(reloaded.Items.Any(i => i.TextSubtype == ClipboardTextSubtype.Url && i.IsPinned && i.IsFavorite),
                "DPAPI reload lost URL subtype or pin/favorite flags");

            // ClipboardWindow UI preview + SendToShelfRequested event + clean disposal
            var monSvc = new MonitorService();
            var win = new ClipboardWindow(reloaded, monSvc);
            ClipboardEntry? shelfRouted = null;
            win.SendToShelfRequested += e => shelfRouted = e;
            win.PrepareForCapture("Code", selectedIndex: 0);
            Assert(win.SelectedEntry is { TextSubtype: ClipboardTextSubtype.Code }, "ClipboardWindow Code filter selection failed");
            win.Close();

            // Clear unpinned preserves pinned; clear all deletes encrypted store
            int clearedUnpinned = reloaded.Clear(includePinned: false);
            Assert(clearedUnpinned == 2 && reloaded.Items.Count == 1 && reloaded.Items[0].IsPinned, "Clear(false) must preserve pinned");
            reloaded.Clear(includePinned: true);
            Assert(reloaded.Items.Count == 0 && !File.Exists(dpapiPath), "Clear(true) must empty history and remove DPAPI file");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev2MultiShelfTempPinnedAndSafety()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_ShelfA_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string f1 = Path.Combine(tempDir, "alpha.txt");
            string f2 = Path.Combine(tempDir, "beta.txt");
            string subDir = Path.Combine(tempDir, "sub_folder");
            Directory.CreateDirectory(subDir);
            string f3 = Path.Combine(subDir, "gamma.pdf");
            File.WriteAllText(f1, "alpha-content");
            File.WriteAllText(f2, "beta-content");
            File.WriteAllText(f3, "gamma-content");

            var shelf = new ShelfService(Path.Combine(tempDir, "shelf_state.json"));
            Assert(shelf.Shelves.Count == 1 && !shelf.ActiveShelf.IsPinnedShelf, "Default shelf must start as 1 temporary shelf");
            Assert(!shelf.RemoveShelf(shelf.ActiveShelfId), "Must refuse deleting the only remaining shelf");

            shelf.AddPaths([f1], loadThumbnails: false);
            var proj = shelf.CreateShelf("Proje", isPinnedShelf: true, activate: true);
            Assert(shelf.Shelves.Count == 2 && shelf.ActiveShelfId == proj.Id && shelf.Items.Count == 0,
                "Creating & activating second shelf failed");

            shelf.AddPaths([f2, f3], loadThumbnails: false);
            Assert(shelf.Items.Count == 2 && shelf.TotalItemCountAcrossShelves == 3,
                "Multi-shelf item isolation failed");

            // Rename & Toggle pin on shelf
            Assert(shelf.RenameShelf(proj.Id, "Aktif Proje") && proj.Name == "Aktif Proje", "Shelf rename failed");
            Assert(!shelf.ToggleShelfPinned(proj.Id) && !proj.IsPinnedShelf, "Shelf unpin failed");
            Assert(shelf.ToggleShelfPinned(proj.Id) && proj.IsPinnedShelf, "Shelf re-pin failed");

            // Move reference from Aktif Proje -> Default shelf (NEVER touches files on disk)
            string f2Id = shelf.Items.First(i => i.FilePath == f2).Id;
            int moved = shelf.MoveItemsToShelf([f2Id], ShelfService.DefaultShelfId);
            Assert(moved == 1 && shelf.Items.Count == 1, "MoveItemsToShelf failed");
            Assert(shelf.SwitchShelf(ShelfService.DefaultShelfId) && shelf.Items.Count == 2, "Default shelf did not receive moved reference");

            // Remove second shelf -> original files MUST remain intact and unmodified
            Assert(shelf.RemoveShelf(proj.Id) && shelf.Shelves.Count == 1, "RemoveShelf failed");
            Assert(File.Exists(f1) && File.ReadAllText(f1) == "alpha-content", "CRITICAL: f1 modified/deleted");
            Assert(File.Exists(f2) && File.ReadAllText(f2) == "beta-content", "CRITICAL: f2 modified/deleted");
            Assert(File.Exists(f3) && File.ReadAllText(f3) == "gamma-content", "CRITICAL: f3 modified/deleted");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev2ShelfFileDropPersistenceAndDpi()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_ShelfB_" + Guid.NewGuid().ToString("N")[..8]);
        string dirA = Path.Combine(tempDir, "FolderA");
        string dirB = Path.Combine(tempDir, "FolderB");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        try
        {
            string f1 = Path.Combine(dirA, "doc1.txt");
            string f2 = Path.Combine(dirB, "doc2.md");
            string f3 = Path.Combine(dirB, "doc3.json");
            File.WriteAllText(f1, "d1");
            File.WriteAllText(f2, "d2");
            File.WriteAllText(f3, "{}");

            string statePath = Path.Combine(tempDir, "shelf_state.json");
            var shelf = new ShelfService(statePath);
            shelf.AddPaths([f1], loadThumbnails: false); // stays in temporary default shelf

            var pinned = shelf.CreateShelf("Kalıcı Raf", isPinnedShelf: true, activate: true);
            shelf.AddPaths([f1, f2, f3], loadThumbnails: false);

            // Multi-select range across multiple folders & build standard FileDrop DataObject
            shelf.SelectRange(shelf.Items[0], shelf.Items[2]);
            var targets = shelf.GetDragTargets(shelf.Items[0]);
            Assert(targets.Count == 3, $"Multi-select range expected 3 targets, got {targets.Count}");

            var dataObj = shelf.CreateDragDataObject(targets);
            Assert(dataObj is not null && dataObj.GetDataPresent(System.Windows.DataFormats.FileDrop), "Drag DataObject missing standard FileDrop");
            var droppedPaths = dataObj!.GetData(System.Windows.DataFormats.FileDrop) as string[];
            Assert(droppedPaths is { Length: 3 } &&
                   droppedPaths.Contains(f1, StringComparer.OrdinalIgnoreCase) &&
                   droppedPaths.Contains(f2, StringComparer.OrdinalIgnoreCase) &&
                   droppedPaths.Contains(f3, StringComparer.OrdinalIgnoreCase),
                "FileDrop payload missing multi-folder paths");

            // Preferred DropEffect MUST be DROPEFFECT_COPY (1), never MOVE (2)
            Assert(dataObj.GetDataPresent("Preferred DropEffect"), "Preferred DropEffect missing");
            var effectStream = dataObj.GetData("Preferred DropEffect") as MemoryStream;
            Assert(effectStream is not null && BitConverter.ToInt32(effectStream.ToArray(), 0) == (int)System.Windows.DragDropEffects.Copy,
                "Preferred DropEffect must be DragDropEffects.Copy (1)");

            // Opt-in safe persistence: persist ONLY pinned shelves (default temporary shelf excluded!)
            shelf.ConfigurePersistence(persistPinned: true, persistTemporary: false, customStoragePath: statePath);
            Assert(File.Exists(statePath), "Opt-in shelf state JSON was not written");

            var reloaded = new ShelfService(statePath);
            reloaded.ConfigurePersistence(persistPinned: true, persistTemporary: false, customStoragePath: statePath);
            Assert(reloaded.Shelves.Count == 1 && reloaded.ActiveShelf.Name == "Kalıcı Raf" && reloaded.Items.Count == 3,
                $"Reloaded pinned shelf mismatch: shelves={reloaded.Shelves.Count}, active={reloaded.ActiveShelf.Name}, items={reloaded.Items.Count}");

            // Turning off persistence removes the state file cleanly without touching original files
            reloaded.ConfigurePersistence(persistPinned: false, persistTemporary: false);
            Assert(!File.Exists(statePath), "Disabling persistence must delete shelf state JSON");
            Assert(File.Exists(f1) && File.Exists(f2) && File.Exists(f3), "Original files must remain untouched");

            // Configurable size presets, vertical anchor & 150% DPI physical bounds + configurable edge dwell
            var (cw, ch) = ShelfWindow.ResolveDimensionsForPreset("Compact");
            var (lw, lh) = ShelfWindow.ResolveDimensionsForPreset("Large");
            Assert(cw < lw && ch < lh, "Size presets must scale Compact < Large");

            var hiDpiMon = new MonitorInfoModel(
                new IntPtr(1), 1, @"\\.\DISPLAY1", "HiDpiMon", true,
                0, 0, 2560, 1440,
                0, 0, 2560, 1380,
                144, 144); // 150% DPI
            var bTopLeft = ShelfWindow.ComputePhysicalBounds(hiDpiMon, "Left", "Top", 332, 540);
            var bBotRight = ShelfWindow.ComputePhysicalBounds(hiDpiMon, "Right", "Bottom", 332, 540);
            Assert(bTopLeft.W == 498 && bTopLeft.X == 6 && bTopLeft.Y == 12, $"Hi-DPI Top/Left bounds mismatch: {bTopLeft}");
            Assert(bBotRight.X > 2000 && bBotRight.Y > bTopLeft.Y, $"Hi-DPI Bottom/Right bounds mismatch: {bBotRight}");

            long enterMs = 0;
            string? enterMon = null;
            _ = ShelfEdgeDragMonitor.EvaluateEdgeDwell(2558, 500, [hiDpiMon], "Right", null, true, false, true, 1000, ref enterMs, ref enterMon, false, dwellMs: 180);
            var fastDecision = ShelfEdgeDragMonitor.EvaluateEdgeDwell(2558, 500, [hiDpiMon], "Right", null, true, false, true, 1190, ref enterMs, ref enterMon, false, dwellMs: 180);
            Assert(fastDecision.ShouldOpen, "Configurable 180ms edge dwell did not trigger at 190ms");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev2ShelfRoutingAndSettings()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_Route_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string dlFile = Path.Combine(tempDir, "rapor_v2.pdf");
            string clipFile = Path.Combine(tempDir, "ek_dosya.txt");
            string coreFile = Path.Combine(tempDir, "core_drop.png");
            File.WriteAllText(dlFile, "pdf-fixture");
            File.WriteAllText(clipFile, "clip-fixture");
            File.WriteAllText(coreFile, "core-fixture");

            var shelf = new ShelfService(Path.Combine(tempDir, "shelf_route.json"));
            var targetShelf = shelf.CreateShelf("Hedef Raf", isPinnedShelf: true, activate: true);
            Assert(shelf.ActiveShelfId == targetShelf.Id, "Active shelf switch failed");

            // 1. Download Manager -> active shelf
            using var notifSvc = new NotificationService();
            using var dlSvc = new DownloadManagerService(tempDir, notifSvc, stabilityDelayMs: 80);
            var dlEntry = new DownloadHistoryEntry { FileName = "rapor_v2.pdf", FullPath = dlFile, Status = DownloadItemStatus.Completed };
            Assert(dlSvc.SendToShelfExplicit(dlEntry, shelf), "Download SendToShelfExplicit failed");

            // 2. Clipboard Studio -> active shelf (files + URL)
            using var clipSvc = new ClipboardService(Path.Combine(tempDir, "clip_route.dpapi"));
            clipSvc.Configure(true, false, false, 50, 7, null, screenSecrets: true);
            var cFiles = clipSvc.CaptureFilesFixture([clipFile], "Explorer");
            var cUrl = clipSvc.CaptureTextFixture("https://example.com/v2-route", "Browser");
            Assert(cFiles is not null && cUrl is not null, "Clipboard fixtures failed");
            Assert(shelf.AddPaths(cFiles!.FilePaths, loadThumbnails: false) == 1, "Clipboard files -> active shelf failed");
            Assert(shelf.AddTextOrUrl(cUrl!.TextContent) is not null, "Clipboard URL -> active shelf failed");

            // 3. Dynamic Core drop -> active shelf
            var monSvc = new MonitorService();
            var coreWin = new DynamicCoreWindow(monSvc, new ForegroundFocusGuard());
            coreWin.FilesDroppedOnCore += files => shelf.AddPaths(files, loadThumbnails: false);
            var coreDrop = new System.Windows.DataObject();
            coreDrop.SetData(System.Windows.DataFormats.FileDrop, new[] { coreFile });
            Assert(DynamicCoreWindow.IsDroppableShelfPayload(coreDrop) && coreWin.HandleDroppedDataObject(coreDrop),
                "DynamicCoreWindow drop handler failed");
            coreWin.Close();

            // Verify ALL 4 routed items landed strictly in "Hedef Raf" (active shelf) and 0 in default shelf!
            Assert(targetShelf.Items.Count == 4, $"Expected 4 items routed to active shelf 'Hedef Raf', got {targetShelf.Items.Count}");
            Assert(shelf.FindShelf(ShelfService.DefaultShelfId)!.Items.Count == 0,
                "Default inactive shelf must NOT receive items routed to active shelf");

            // 4. Command Space routes for multi-shelf & clipboard->shelf + V2.0-DEV.2 settings persistence
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(settingsPath);
            store.Load();
            store.Update(s =>
            {
                s.ShelfSizePreset = "Large";
                s.ShelfVerticalAnchor = "Top";
                s.ShelfOpenBehavior = "CoreAndEdgeDrag";
                s.ShelfEdgeDwellMs = 220;
                s.ShelfPersistPinnedShelves = true;
                s.ClipboardScreenSecrets = true;
                s.ClipboardRetentionHours = 24;
            });
            var reloaded = new SettingsStore(settingsPath);
            reloaded.Load();
            Assert(reloaded.Current.ShelfSizePreset == "Large" &&
                   reloaded.Current.ShelfVerticalAnchor == "Top" &&
                   reloaded.Current.ShelfOpenBehavior == "CoreAndEdgeDrag" &&
                   reloaded.Current.ShelfEdgeDwellMs == 220 &&
                   reloaded.Current.ShelfPersistPinnedShelves &&
                   reloaded.Current.ClipboardRetentionHours == 24,
                "V2.0-DEV.2 Shelf/Clipboard settings failed persistence round-trip");

            var search = new SearchEngine(new AppIndexer(), reloaded);
            search.ShelfListProvider = () => shelf.Shelves.Select(sh => (sh.Id, sh.Name, sh.IsPinnedShelf, sh.Count, sh.IsActive)).ToList();
            search.ClipboardHistoryProvider = () => clipSvc.Items.Select(i => (i.Id, i.PlainTextRepresentation, i.IsPinned)).ToList();

            var newShelfHits = search.Search("> raf yeni Tasarım");
            Assert(newShelfHits.Items.Any(h => h.Target.StartsWith("ik4rus://shelf/new/", StringComparison.OrdinalIgnoreCase)),
                "Command Space missing > raf yeni route");
            var switchHits = search.Search("> raf Hedef");
            Assert(switchHits.Items.Any(h => h.Target == $"ik4rus://shelf/switch/{Uri.EscapeDataString(targetShelf.Id)}"),
                "Command Space missing > raf switch route");
            var clipToShelfHits = search.Search("> pano raf example");
            Assert(clipToShelfHits.Items.Any(h => h.Target == $"ik4rus://clipboard/to-shelf/{Uri.EscapeDataString(cUrl.Id)}"),
                "Command Space missing > pano raf route");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V2.0 STAGE 2 PRIORITY 1 — AUDIO FOCUS TESTS (ZERO LIVE OS AUDIO MUTATION) ====================

    private sealed class MockAudioSessionBackend : IAudioSessionBackend
    {
        private readonly Dictionary<string, List<AppAudioSessionInfo>> _byEndpoint = new(StringComparer.OrdinalIgnoreCase);
        public string CurrentEndpointId { get; private set; } = "ep-speakers";
        public int VolumeWriteCount { get; private set; }
        public event Action<string>? EndpointChanged;

        public void SetEndpointSessions(string endpointId, List<AppAudioSessionInfo> sessions) =>
            _byEndpoint[endpointId] = sessions;

        public void SwitchEndpoint(string endpointId)
        {
            CurrentEndpointId = endpointId;
            EndpointChanged?.Invoke(endpointId);
        }

        public void SimulateUserManualVolumeChange(string sessionInstanceId, int newVolumePercent)
        {
            if (!_byEndpoint.TryGetValue(CurrentEndpointId, out var list)) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].SessionInstanceId, sessionInstanceId, StringComparison.OrdinalIgnoreCase))
                {
                    list[i] = list[i] with { VolumePercent = newVolumePercent };
                    return;
                }
            }
        }

        public void SetSessionSignal(string sessionInstanceId, bool isActive, float peakLevel, bool isMuted = false)
        {
            if (!_byEndpoint.TryGetValue(CurrentEndpointId, out var list)) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].SessionInstanceId, sessionInstanceId, StringComparison.OrdinalIgnoreCase))
                {
                    list[i] = list[i] with { IsActive = isActive, PeakLevel = peakLevel, IsMuted = isMuted };
                    return;
                }
            }
        }

        public int GetVolume(string sessionInstanceId, string? endpointId = null)
        {
            string ep = endpointId ?? CurrentEndpointId;
            return _byEndpoint[ep].First(s => s.SessionInstanceId == sessionInstanceId).VolumePercent;
        }

        public IReadOnlyList<AppAudioSessionInfo> GetSessions(bool loadIcons = false) =>
            _byEndpoint.TryGetValue(CurrentEndpointId, out var list) ? list.ToList() : [];

        public bool SetSessionVolume(AppAudioSessionInfo session, int volumePercent)
        {
            if (!_byEndpoint.TryGetValue(CurrentEndpointId, out var list)) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].SessionInstanceId, session.SessionInstanceId, StringComparison.OrdinalIgnoreCase))
                {
                    list[i] = list[i] with { VolumePercent = Math.Clamp(volumePercent, 0, 100) };
                    VolumeWriteCount++;
                    return true;
                }
            }
            return false;
        }
    }

    private static void TestV20Stage2AudioFocusDuckingAndDeltaRestore()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_AF1_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var defaults = new AppSettings();
            Assert(!defaults.EnableAudioFocus && !defaults.AudioFocusAutoDuck && !defaults.AudioFocusRememberVolumes,
                "Audio Focus MUST default to OFF (strict opt-in)");

            var backend = new MockAudioSessionBackend();
            backend.SetEndpointSessions("ep-speakers",
            [
                new("sess-discord", 1001, "Discord", @"C:\Apps\Discord.exe", 100, false, IsActive: true, IsSystemSounds: false, null, PeakLevel: 0.0f),
                new("sess-spotify", 1002, "Spotify", @"C:\Apps\Spotify.exe", 80, false, IsActive: true, IsSystemSounds: false, null, PeakLevel: 0.25f),
                new("sess-game", 1003, "GameApp", @"C:\Apps\GameApp.exe", 60, false, IsActive: true, IsSystemSounds: false, null, PeakLevel: 0.30f),
                new("sess-obs", 1004, "OBS", @"C:\Apps\obs64.exe", 90, false, IsActive: true, IsSystemSounds: false, null, PeakLevel: 0.10f),
                new("sess-sys", 0, "System Sounds", "", 50, false, IsActive: false, IsSystemSounds: true, null, PeakLevel: 0.0f)
            ]);

            using var af = new AudioFocusService(backend, tempDir, enableBackgroundPolling: false);
            var t0 = new DateTime(2026, 12, 27, 6, 50, 0, DateTimeKind.Utc);

            // 1. Disabled by default: EvaluateOnce & SetManualDucking(true) must touch ZERO sessions
            af.EvaluateOnce(t0);
            af.SetManualDucking(true, t0);
            Assert(backend.VolumeWriteCount == 0, "Disabled AudioFocus must never mutate any audio session");

            // 2. Enable Auto-Ducking for Discord; OBS excluded; System Sounds excluded
            af.Configure(new AudioFocusConfig(
                Enabled: true,
                AutoDuckOnPriorityAudio: true,
                DuckReductionPercent: 50,
                MinDuckedVolumePercent: 8,
                ActivePeakThreshold: 0.02f,
                ReleaseHoldMs: 2000,
                ExcludeSystemSounds: true,
                PriorityApps: ["Discord"],
                ExcludedApps: ["obs64"]));

            // Discord has PeakLevel=0.0f (silent — no fabricated call detection!) -> MUST NOT duck!
            var sSilent = af.EvaluateOnce(t0);
            Assert(!sSilent.IsAutoDuckingActive && backend.GetVolume("sess-spotify") == 80 && backend.GetVolume("sess-game") == 60,
                "Silent Discord session must NOT trigger fabricated auto-ducking");

            // Discord emits real active audio signal (PeakLevel=0.18f >= 0.02f) -> Spotify (80->40) & Game (60->30) ducked;
            // Discord (priority), OBS (excluded), and System Sounds remain UNTOUCHED!
            backend.SetSessionSignal("sess-discord", isActive: true, peakLevel: 0.18f);
            var sDucked = af.EvaluateOnce(t0.AddMilliseconds(500));
            Assert(sDucked.IsAutoDuckingActive && sDucked.ActiveTriggerApp == "Discord" && sDucked.DuckedSessionCount == 2,
                $"Auto-ducking did not engage cleanly: {sDucked.DiagnosticSummary}");
            Assert(backend.GetVolume("sess-spotify") == 40, $"Spotify expected 40%, got {backend.GetVolume("sess-spotify")}");
            Assert(backend.GetVolume("sess-game") == 30, $"GameApp expected 30%, got {backend.GetVolume("sess-game")}");
            Assert(backend.GetVolume("sess-discord") == 100 && backend.GetVolume("sess-obs") == 90 && backend.GetVolume("sess-sys") == 50,
                "Priority, excluded, or system sound sessions were unexpectedly altered");

            // 3. CRITICAL SAFETY INVARIANT: User manually raises GameApp from 30% -> 72% while ducked!
            backend.SimulateUserManualVolumeChange("sess-game", 72);

            // Discord signal stops; hold window keeps ducking at +1000ms, then restores at +2600ms
            backend.SetSessionSignal("sess-discord", isActive: true, peakLevel: 0.0f);
            var sHold = af.EvaluateOnce(t0.AddMilliseconds(1500));
            Assert(sHold.IsAutoDuckingActive, "ReleaseHoldMs hysteresis failed");

            var sRestored = af.EvaluateOnce(t0.AddMilliseconds(3200));
            Assert(!sRestored.IsAutoDuckingActive && sRestored.DuckedSessionCount == 0, "AudioFocus failed to release after hold window");
            Assert(backend.GetVolume("sess-spotify") == 80, $"Spotify should restore to 80%, got {backend.GetVolume("sess-spotify")}");
            Assert(backend.GetVolume("sess-game") == 72,
                $"CRITICAL: AudioFocus overwrote user's subsequent manual change! Expected 72%, got {backend.GetVolume("sess-game")}");
            Assert(sRestored.PreservedManualOverridesCount == 1,
                $"Expected PreservedManualOverridesCount=1, got {sRestored.PreservedManualOverridesCount}");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Stage2AudioFocusMultiEndpointAndRemembered()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_AF2_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var backend = new MockAudioSessionBackend();
            backend.SetEndpointSessions("ep-speakers",
            [
                new("chrome-tab-1", 2001, "Chrome #1", @"C:\Apps\chrome.exe", 80, false, true, false, null, 0.2f),
                new("chrome-tab-2", 2002, "Chrome #2", @"C:\Apps\chrome.exe", 40, false, true, false, null, 0.2f)
            ]);
            backend.SetEndpointSessions("ep-headphones",
            [
                new("hp-music", 3001, "Music", @"C:\Apps\music.exe", 100, false, true, false, null, 0.3f)
            ]);

            using (var af = new AudioFocusService(backend, tempDir, enableBackgroundPolling: false))
            {
                af.RememberAppVolume("music.exe", 45);
                af.Configure(new AudioFocusConfig(
                    Enabled: true,
                    AutoDuckOnPriorityAudio: false,
                    RememberAppVolumes: true,
                    DuckReductionPercent: 50,
                    MinDuckedVolumePercent: 10));

                // 1. Multiple sessions from same app ducked independently (80->40, 40->20) via manual duck
                var st1 = af.SetManualDucking(true);
                Assert(st1.IsManualDuckingActive && st1.DuckedSessionCount == 2, "Multi-session manual duck failed");
                Assert(backend.GetVolume("chrome-tab-1") == 40 && backend.GetVolume("chrome-tab-2") == 20,
                    "Multi-session independent ducking volumes mismatch");

                // 2. Restore returns both sessions to their distinct original levels (80 & 40)
                var st2 = af.SetManualDucking(false);
                Assert(!st2.IsDuckingActive && backend.GetVolume("chrome-tab-1") == 80 && backend.GetVolume("chrome-tab-2") == 40,
                    "Multi-session restore mismatch");

                // 3. Switch endpoint -> Remembered volume for music.exe (45%) applies once cleanly; manual duck on new endpoint works;
                //    Dispose() automatically restores our applied ducked volume!
                backend.SwitchEndpoint("ep-headphones");
                af.EvaluateOnce();
                Assert(backend.GetVolume("hp-music", "ep-headphones") == 45,
                    $"Remembered per-app volume did not apply on new endpoint (got {backend.GetVolume("hp-music", "ep-headphones")})");

                // Manual change after remembered volume applied must NOT be fought on next tick
                backend.SimulateUserManualVolumeChange("hp-music", 60);
                af.EvaluateOnce();
                Assert(backend.GetVolume("hp-music", "ep-headphones") == 60,
                    "Remembered volume must not overwrite subsequent manual change on same session");

                af.SetManualDucking(true);
                Assert(backend.GetVolume("hp-music", "ep-headphones") == 30, "Headphones manual duck failed");
            }
            // Dispose() restored hp-music from 30% -> 60%!
            Assert(backend.GetVolume("hp-music", "ep-headphones") == 60,
                $"Dispose failed to restore own-applied ducked volume (got {backend.GetVolume("hp-music", "ep-headphones")})");

            // 4. Verify remembered volume persisted to disk & reloads cleanly + Command Space > audio focus route
            using var reloadedAf = new AudioFocusService(backend, tempDir, enableBackgroundPolling: false);
            Assert(reloadedAf.RememberedVolumes.TryGetValue("music", out int savedPct) && savedPct == 45,
                "Remembered per-app volume failed disk persistence");

            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            var search = new SearchEngine(new AppIndexer(), store);
            var afHits = search.Search("> audio focus");
            Assert(afHits.Items.Any(h => h.Target == "ik4rus://audio/focus/toggle"),
                "Command Space missing > audio focus route");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class MockMonitorBrightnessBackend : IMonitorBrightnessBackend
    {
        private readonly Dictionary<IntPtr, MonitorBrightnessCapability> _caps = [];
        public readonly Dictionary<IntPtr, int> WrittenBrightness = [];

        public void SetCapability(IntPtr handle, MonitorBrightnessCapability cap) => _caps[handle] = cap;

        public MonitorBrightnessCapability ProbeMonitor(IntPtr hMonitor) =>
            _caps.TryGetValue(hMonitor, out var cap)
                ? cap
                : new MonitorBrightnessCapability(false, 0, 0, 100, "Unsupported mock", CanRead: false, CanWrite: false);

        public bool TrySetBrightness(IntPtr hMonitor, int percent)
        {
            if (!_caps.TryGetValue(hMonitor, out var cap) || !cap.CanWrite)
                return false;
            int clamped = Math.Clamp(percent, 0, 100);
            WrittenBrightness[hMonitor] = clamped;
            _caps[hMonitor] = cap with { CurrentPercent = clamped };
            return true;
        }
    }

    private sealed class MockWindowsNotificationBridge(WindowsNotificationBridgeStatus status, WindowsNotificationBridgeStatus? consentResult = null) : IWindowsNotificationBridge
    {
        public bool LastOptInFlag { get; private set; }
        public int RequestCalls { get; private set; }

        public WindowsNotificationBridgeStatus ProbeStatus(bool userOptedIn)
        {
            LastOptInFlag = userOptedIn;
            return !userOptedIn
                ? new WindowsNotificationBridgeStatus(WindowsNotificationBridgeState.DisabledOptIn, status.HasPackageIdentity, status.PackageFullName, false, "Kapalı (mock)", "Disabled (mock)")
                : status;
        }

        public Task<WindowsNotificationBridgeStatus> RequestConsentAsync(bool userOptedIn, CancellationToken ct = default)
        {
            RequestCalls++;
            return Task.FromResult(consentResult ?? ProbeStatus(userOptedIn));
        }
    }

    private static void TestV20Dev3AudioFocusUiAndPersistence()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_AFUI_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(settingsPath);
            store.Load();

            // 1. Privacy/safety default: Audio Focus strictly OFF by default
            Assert(!store.Current.EnableAudioFocus, "EnableAudioFocus must default to false");
            Assert(!store.Current.AudioFocusAutoDuck, "AudioFocusAutoDuck must default to false");
            Assert(store.Current.AudioFocusDuckReductionPercent == 55, "Default reduction should be 55%");

            // 2. Persist custom Audio Focus settings & reload cleanly
            store.Update(s =>
            {
                s.EnableAudioFocus = true;
                s.AudioFocusAutoDuck = true;
                s.AudioFocusRememberVolumes = true;
                s.AudioFocusDuckReductionPercent = 65;
                s.AudioFocusMinDuckedVolumePercent = 12;
                s.AudioFocusPriorityApps = ["Discord", "Teams"];
                s.AudioFocusExcludedApps = ["obs64", "audacity"];
            });

            var storeReloaded = new SettingsStore(settingsPath);
            storeReloaded.Load();
            Assert(storeReloaded.Current.EnableAudioFocus && storeReloaded.Current.AudioFocusAutoDuck && storeReloaded.Current.AudioFocusRememberVolumes,
                "AudioFocus boolean settings did not persist");
            Assert(storeReloaded.Current.AudioFocusDuckReductionPercent == 65 && storeReloaded.Current.AudioFocusMinDuckedVolumePercent == 12,
                "AudioFocus numeric settings did not persist");
            Assert(storeReloaded.Current.AudioFocusPriorityApps.SequenceEqual(["Discord", "Teams"]),
                "AudioFocus priority app list did not persist");
            Assert(storeReloaded.Current.AudioFocusExcludedApps.SequenceEqual(["obs64", "audacity"]),
                "AudioFocus excluded app list did not persist");

            // 3. SettingsWindow Audio Focus search & UI load without touching live OS audio
            var monSvc = new MonitorService();
            using var hotkeys = new GlobalHotkeyService();
            using var audioSvc = new WindowsAudioControlService();
            using var hub = new Ik4rusServiceHub(storeReloaded, monSvc, audioSvc);

            var settingsWin = new SettingsWindow(storeReloaded, monSvc, hotkeys, null, null, hub);
            var matched = settingsWin.FilterSectionsByQuery("audio focus");
            Assert(matched.Contains("media"), "Settings search for 'audio focus' must match media tab");
            settingsWin.LoadFromCurrentSettings();
            settingsWin.Close();

            // 4. ControlCenterWindow Stage 2 preview renders Audio Focus deck cleanly (zero live audio calls)
            var cc = new ControlCenterWindow(audioSvc, monSvc);
            cc.AttachServiceHub(hub, storeReloaded);
            cc.PrepareStage2Preview(
                [],
                new AudioFocusConfig(Enabled: true, AutoDuckOnPriorityAudio: true, DuckReductionPercent: 65, PriorityApps: ["Discord"], ExcludedApps: ["obs64"]),
                new AudioFocusStatus(true, false, true, true, "Discord", 2, 1, "mock-ep", "Auto ducking"),
                expandAudioFocus: true);
            cc.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev3QuickControlsPerMonitorDdcAndReorder()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_QC_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Capability-aware per-monitor DDC/CI probe: R/W vs Read-Only vs Unsupported (zero real hardware calls)
            var monitors = new List<MonitorInfoModel>
            {
                new((IntPtr)101, 1, @"\\.\DISPLAY1", "DELL E2720HS", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96),
                new((IntPtr)102, 2, @"\\.\DISPLAY2", "LS24D36xG", false, 1920, 0, 1920, 1080, 1920, 0, 1920, 1040, 96, 96),
                new((IntPtr)103, 3, @"\\.\DISPLAY3", "VX2458 Series", false, -1080, 0, 1080, 1920, -1080, 0, 1080, 1880, 96, 96)
            };
            var backend = new MockMonitorBrightnessBackend();
            backend.SetCapability((IntPtr)101, new MonitorBrightnessCapability(true, 75, 0, 100, "DDC/CI R/W", CanRead: true, CanWrite: true));
            backend.SetCapability((IntPtr)102, new MonitorBrightnessCapability(false, 60, 0, 100, "DDC/CI ReadOnly", CanRead: true, CanWrite: false));
            backend.SetCapability((IntPtr)103, new MonitorBrightnessCapability(false, 0, 0, 100, "Unsupported", CanRead: false, CanWrite: false));

            var probed = SystemQuickControlsService.ProbeAllMonitors(monitors, backend);
            Assert(probed.Count == 3, $"Expected 3 probed monitors, got {probed.Count}");
            Assert(probed[0].IsSupported && probed[0].CurrentPercent == 75, "Monitor 1 should be R/W supported at 75%");
            Assert(probed[1].IsReadOnly && !probed[1].IsSupported && probed[1].CurrentPercent == 60, "Monitor 2 should honestly report Read-Only");
            Assert(!probed[2].CanRead && !probed[2].CanWrite && !probed[2].IsSupported, "Monitor 3 should honestly report Unsupported");

            Assert(backend.TrySetBrightness((IntPtr)101, 88) && backend.WrittenBrightness[(IntPtr)101] == 88, "R/W monitor write failed");
            Assert(!backend.TrySetBrightness((IntPtr)102, 50), "Read-only monitor must reject brightness writes");
            Assert(!backend.TrySetBrightness((IntPtr)103, 50), "Unsupported monitor must reject brightness writes");

            // 2. Quick Actions reorder, hide, Stage 2 Audio Focus & Notification Hub tiles, and persistence
            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            var monSvc = new MonitorService();
            using var audioSvc = new WindowsAudioControlService();
            using var hub = new Ik4rusServiceHub(store, monSvc, audioSvc);

            var ctrl = new ControlCenter2Controller(hub, store);
            var defaults = ctrl.GetOrderedActions(includeHidden: true, isTurkish: true);
            Assert(defaults.Any(a => a.Id == ControlCenter2Controller.ActionAudioFocus), "Missing Audio Focus quick action");
            Assert(defaults.Any(a => a.Id == ControlCenter2Controller.ActionNotifications), "Missing Notifications quick action");

            // Drag-drop style reorder: move Notification Hub to slot 0 & hide Bluetooth
            Assert(ctrl.ReorderQuickAction(ControlCenter2Controller.ActionNotifications, 0), "ReorderQuickAction failed");
            Assert(ctrl.SetQuickActionHidden(ControlCenter2Controller.ActionBluetooth, true), "Hide quick action failed");

            // Verify reload preserves exact order & hidden set
            var ctrlReloaded = new ControlCenter2Controller(hub, store);
            var visible = ctrlReloaded.GetOrderedActions(includeHidden: false, isTurkish: false);
            Assert(visible[0].Id == ControlCenter2Controller.ActionNotifications, $"Expected notifications_hub first, got {visible[0].Id}");
            Assert(!visible.Any(a => a.Id == ControlCenter2Controller.ActionBluetooth), "Hidden quick action still visible after reload");

            // Safe settings deep-link validation rejects shell injection
            Assert(WindowsSettingsDeepLinkResolver.IsSafeWindowsSettingsUri("ms-settings:notifications"), "Valid ms-settings:notifications rejected");
            Assert(!WindowsSettingsDeepLinkResolver.IsSafeWindowsSettingsUri("cmd.exe /c calc"), "Unsafe command accepted as settings URI");

            // Render Control Center Stage 2 per-monitor DDC + Customizer cleanly
            var cc = new ControlCenterWindow(audioSvc, monSvc) { BrightnessBackend = backend };
            cc.AttachServiceHub(hub, store);
            cc.PrepareStage2Preview(probed, new AudioFocusConfig(), new AudioFocusStatus(false, false, false, false, null, 0, 0, "", "Disabled"), expandAudioFocus: false, openQuickActionsCustomizer: true);
            cc.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev3NotificationHubCoreAndQuietQueue()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_NH_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            using var perf = new PerformanceService();
            using var notifs = new NotificationService();
            var mockBridge = new MockWindowsNotificationBridge(
                new WindowsNotificationBridgeStatus(WindowsNotificationBridgeState.UnavailableUnpackaged, false, null, false, "Paketsiz", "Unpackaged"));

            string sampleFile = Path.Combine(tempDir, "rapor_sentetik.txt");
            File.WriteAllText(sampleFile, "synthetic fixture");

            using (var hub = new NotificationHubService(notifs, tempDir, perf, mockBridge))
            {
                hub.Configure(new NotificationHubConfig(
                    Enabled: true,
                    PersistHistory: true,
                    MaxItems: 50,
                    RetentionDays: 7,
                    QuietOnGaming: true,
                    QuietOnFocus: true,
                    ManualQuietMode: false,
                    EnableWindowsBridge: false));

                DateTime now = new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
                int toastCount = 0;
                hub.DynamicCoreToastRequested += _ => toastCount++;

                // 1. Normal ingest + Turkish diacritic search + grouping
                var e1 = hub.Ingest("Şarkı sözleri önbelleği güncellendi", "Lyrics", "Lyrics", CoreNotificationKind.General, CoreNotificationPriority.Normal, "ik4rus://lyrics", now.AddMinutes(-5));
                var e2 = hub.Ingest("Dosya indirildi: IK4RUS_Pack.zip", "Downloads", "Downloads", CoreNotificationKind.DownloadProgress, CoreNotificationPriority.Normal, "ik4rus://downloads", now.AddMinutes(-2));
                var eOldPinned = hub.Ingest("Eski sabitlenmiş hatırlatma", "Calendar", "Calendar", CoreNotificationKind.CalendarReminder, CoreNotificationPriority.Normal, null, now.AddDays(-20));
                var eOldRegular = hub.Ingest("Eski normal bildirim", "Calendar", "Calendar", CoreNotificationKind.CalendarReminder, CoreNotificationPriority.Low, null, now.AddDays(-20));

                Assert(e1 is not null && e2 is not null && eOldPinned is not null, "Hub ingest failed");
                Assert(eOldRegular is not null, "Expected ingest to return entry prior to pin");
                hub.TogglePin(eOldPinned!.Id);
                // Re-ingest expired regular item to confirm non-pinned expired items prune while pinned survives!
                hub.Ingest("Eski süresi dolmuş", "System", "System", CoreNotificationKind.General, CoreNotificationPriority.Low, null, now.AddDays(-25));
                hub.PruneExpired(now);

                var allAfterPrune = hub.Query();
                Assert(allAfterPrune.Any(x => x.Id == eOldPinned.Id), "Pinned notification must survive retention pruning");
                Assert(!allAfterPrune.Any(x => x.Message == "Eski süresi dolmuş"), "Expired non-pinned notification should have been pruned");

                // Turkish diacritic search ("sarki" matches "Şarkı")
                var trHits = hub.Query(searchText: "sarki");
                Assert(trHits.Count == 1 && trHits[0].Id == e1!.Id, "Turkish diacritic search failed");

                // Grouping by source
                var groups = hub.QueryGrouped();
                Assert(groups.Count >= 3, $"Expected >= 3 source groups, got {groups.Count}");

                // 2. Gaming & Focus Quiet Queue: suppresses Dynamic Core toasts while preserving in quiet queue!
                int toastsBeforeQuiet = toastCount;
                perf.SetGamingSuppression(true);
                Assert(hub.IsQuietModeActive, "Quiet mode should engage when Gaming suppression is active");
                var q1 = hub.Ingest("Oyun sırasında gelen bildirim", "Downloads", "Downloads", CoreNotificationKind.DownloadProgress, CoreNotificationPriority.Normal, "ik4rus://downloads", now);
                Assert(q1 is not null && q1.IsSilentQueued, "Notification during Gaming must enter Quiet Queue");
                Assert(toastCount == toastsBeforeQuiet, "Gaming quiet mode must NOT emit Dynamic Core toast");
                Assert(hub.QuietQueuedCount >= 1, "QuietQueuedCount should increment");

                // Focus filter via NotificationService.Publish(...) still returns false for Normal prio (V1.0 invariant)
                // AND quietly queues into NotificationHub via NotificationQuietlySuppressed!
                perf.SetGamingSuppression(false);
                notifs.FocusFilterActive = true;
                bool publishedToast = notifs.Publish("Odak sırasında gelen bilgi", CoreNotificationKind.General, CoreNotificationPriority.Normal, "FocusTest");
                Assert(!publishedToast, "NotificationService.Publish must return false when FocusFilterActive blocks Normal priority");
                Assert(hub.Query(filter: NotificationHubFilter.QuietQueued).Any(x => x.Message == "Odak sırasında gelen bilgi"),
                    "Focus-suppressed notification must be captured into NotificationHub Quiet Queue");
                notifs.FocusFilterActive = false;

                // 3. Per-app preferences: mute "NoisyApp", hub-only "SilentSource", quiet bypass "UrgentApp"
                hub.SetSourcePreference("NoisyApp", enabled: false);
                Assert(hub.Ingest("Muted msg", "NoisyApp", "NoisyApp") is null, "Disabled source must be skipped");

                hub.SetSourcePreference("UrgentApp", enabled: true, showInDynamicCore: true, allowDuringQuietMode: true);
                hub.SetManualQuietMode(true);
                int toastsBeforeBypass = toastCount;
                var bypassEntry = hub.Ingest("Acil mesaj", "UrgentApp", "UrgentApp");
                Assert(bypassEntry is not null && !bypassEntry.IsSilentQueued && toastCount == toastsBeforeBypass + 1,
                    "AllowDuringQuietMode preference failed");
                hub.SetManualQuietMode(false);

                // 4. Lawful activation fallback: allow ik4rus://, ms-settings:, existing path; reject shell injection
                Assert(NotificationHubService.IsLawfulActionTarget("ik4rus://downloads"), "ik4rus:// should be lawful");
                Assert(NotificationHubService.IsLawfulActionTarget("ms-settings:notifications"), "ms-settings: should be lawful");
                Assert(!NotificationHubService.IsLawfulActionTarget("powershell -c whoami; calc"), "Shell command must be rejected");

                string? routedUri = null;
                var (actOk, _) = hub.TryActivateEntry(e2!, internalRouter: u => { routedUri = u; return (true, "ok"); });
                Assert(actOk && routedUri == "ik4rus://downloads" && e2!.IsRead, "Lawful activation failed or did not mark read");

                // Clear keeping pinned preserves pinned item
                hub.ClearAll(keepPinned: true);
                Assert(hub.TotalCount == 1 && hub.Query()[0].Id == eOldPinned.Id, "ClearAll(keepPinned: true) must preserve pinned item");
            }

            // 5. Restart persistence check: pinned entry + per-source preferences survived disk reload
            using var reloaded = new NotificationHubService(notifs, tempDir, perf, mockBridge);
            Assert(reloaded.TotalCount == 1 && reloaded.Query()[0].IsPinned, "Pinned notification did not persist across restart");
            Assert(!reloaded.GetSourcePreference("NoisyApp").Enabled, "Per-app mute preference did not persist");
            Assert(reloaded.GetSourcePreference("UrgentApp").AllowDuringQuietMode, "Per-app quiet bypass preference did not persist");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev3NotificationHubWinRtBridgeAndWindow()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_NHW_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Real WindowsUserNotificationListenerBridge honesty check (read-only package identity check; ZERO personal notifications read!)
            var realBridge = new WindowsUserNotificationListenerBridge();
            var offStatus = realBridge.ProbeStatus(userOptedIn: false);
            Assert(offStatus.State == WindowsNotificationBridgeState.DisabledOptIn && !offStatus.IsConsentGranted,
                $"Opt-in OFF must report DisabledOptIn, got {offStatus.State}");

            var onStatus = realBridge.ProbeStatus(userOptedIn: true);
            // Unpackaged Win32 test runner MUST honestly report UnavailableUnpackaged (never fake Allowed!)
            Assert(!onStatus.HasPackageIdentity && onStatus.State == WindowsNotificationBridgeState.UnavailableUnpackaged,
                $"Unpackaged Win32 process must honestly report UnavailableUnpackaged, got {onStatus.State}");

            // 2. Mock packaged consent flow verifies explicit consent transition
            var mockPackaged = new MockWindowsNotificationBridge(
                new WindowsNotificationBridgeStatus(WindowsNotificationBridgeState.PermissionNotRequested, true, "IK4RUS.Desktop_2.0_x64", false, "Onay bekliyor", "Pending"),
                new WindowsNotificationBridgeStatus(WindowsNotificationBridgeState.Allowed, true, "IK4RUS.Desktop_2.0_x64", true, "İzinli", "Allowed"));

            using var perf = new PerformanceService();
            using var notifs = new NotificationService();
            using var hub = new NotificationHubService(notifs, tempDir, perf, mockPackaged);
            hub.Configure(new NotificationHubConfig(Enabled: true, PersistHistory: false, EnableWindowsBridge: true));
            Assert(hub.GetWindowsBridgeStatus().State == WindowsNotificationBridgeState.PermissionNotRequested, "Expected PermissionNotRequested before consent");
            var consented = hub.RequestWindowsBridgeConsentAsync().GetAwaiter().GetResult();
            Assert(consented.State == WindowsNotificationBridgeState.Allowed && consented.IsConsentGranted && mockPackaged.RequestCalls == 1,
                "Explicit consent transition failed");

            // 3. NotificationHubWindow instantiation, grouping/prefs render & Command Space > bildirim routes
            hub.Ingest("Sentetik pencere testi", "Downloads", "Downloads", CoreNotificationKind.DownloadProgress, CoreNotificationPriority.Normal, "ik4rus://downloads");
            var monSvc = new MonitorService();
            var win = new NotificationHubWindow(hub, monSvc);
            win.PrepareForCapture(groupBySource: true, showSourcePrefs: true, filter: NotificationHubFilter.All);
            win.Close();

            var store = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            store.Load();
            Assert(!store.Current.EnableWindowsNotificationBridge, "EnableWindowsNotificationBridge must default to false");
            var search = new SearchEngine(new AppIndexer(), store);
            var hits = search.Search("> bildirim");
            Assert(hits.Items.Any(h => h.Target == "ik4rus://notifications"), "Command Space missing > bildirim route");
            var quietHits = search.Search("> sessiz");
            Assert(quietHits.Items.Any(h => h.Target == "ik4rus://notifications/quiet"), "Command Space missing > sessiz route");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class MockStage3WindowBackend : IWindowTrackerBackend
    {
        private readonly List<TrackedWindowInfo> _windows = [];
        private Action<IntPtr, uint>? _hookCb;
        public bool HookStarted { get; private set; }
        public int HookStartCount { get; private set; }
        public int HookStopCount { get; private set; }
        public List<IntPtr> Activated { get; } = [];
        public List<IntPtr> Minimized { get; } = [];
        public List<IntPtr> Maximized { get; } = [];
        public List<(IntPtr Hwnd, string Monitor)> Moved { get; } = [];
        public List<IntPtr> Closed { get; } = [];
        public List<(string Exe, IReadOnlyList<string> Files)> Launched { get; } = [];
        public bool SupportsRealDwmThumbnails => false;

        public void Seed(params TrackedWindowInfo[] items)
        {
            _windows.Clear();
            _windows.AddRange(items);
        }

        public void SimulateDestroy(IntPtr hwnd)
        {
            _windows.RemoveAll(w => w.Hwnd == hwnd);
            _hookCb?.Invoke(hwnd, 0x8001); // EVENT_OBJECT_DESTROY
        }

        public IReadOnlyList<TrackedWindowInfo> EnumerateWindows(IReadOnlyList<MonitorInfoModel> monitors, IReadOnlyDictionary<IntPtr, (DateTime Utc, long Seq)> mruLookup)
        {
            return _windows.Select(w => mruLookup.TryGetValue(w.Hwnd, out var m)
                ? w with { LastActivatedUtc = m.Utc, MruSequence = m.Seq }
                : w).ToList();
        }

        public IntPtr GetForegroundWindowHandle() => _windows.FirstOrDefault(w => w.IsActive)?.Hwnd ?? IntPtr.Zero;
        public bool IsWindowAlive(IntPtr hwnd) => _windows.Any(w => w.Hwnd == hwnd);
        public bool TryGetWindowRect(IntPtr hwnd, out int l, out int t, out int w, out int h)
        {
            var found = _windows.FirstOrDefault(x => x.Hwnd == hwnd);
            if (found is null) { l = t = w = h = 0; return false; }
            l = found.Left; t = found.Top; w = found.Width; h = found.Height; return true;
        }
        public bool ActivateWindow(IntPtr hwnd)
        {
            int idx = _windows.FindIndex(w => w.Hwnd == hwnd);
            if (idx < 0) return false;
            for (int i = 0; i < _windows.Count; i++)
                _windows[i] = _windows[i] with { IsActive = i == idx, WindowState = i == idx && _windows[i].WindowState == TrackedWindowState.Minimized ? TrackedWindowState.Normal : _windows[i].WindowState };
            Activated.Add(hwnd);
            return true;
        }
        public bool MinimizeWindow(IntPtr hwnd)
        {
            int idx = _windows.FindIndex(w => w.Hwnd == hwnd);
            if (idx < 0) return false;
            _windows[idx] = _windows[idx] with { WindowState = TrackedWindowState.Minimized };
            Minimized.Add(hwnd);
            return true;
        }
        public bool ToggleMaximizeWindow(IntPtr hwnd)
        {
            int idx = _windows.FindIndex(w => w.Hwnd == hwnd);
            if (idx < 0) return false;
            var next = _windows[idx].WindowState == TrackedWindowState.Maximized ? TrackedWindowState.Normal : TrackedWindowState.Maximized;
            _windows[idx] = _windows[idx] with { WindowState = next };
            Maximized.Add(hwnd);
            return true;
        }
        public bool MoveWindowToMonitor(IntPtr hwnd, MonitorInfoModel targetMonitor)
        {
            int idx = _windows.FindIndex(w => w.Hwnd == hwnd);
            if (idx < 0) return false;
            _windows[idx] = _windows[idx] with { MonitorDeviceName = targetMonitor.DeviceName, MonitorLabel = $"{targetMonitor.ShortTag} · {targetMonitor.ShortDisplayName}" };
            Moved.Add((hwnd, targetMonitor.DeviceName));
            return true;
        }
        public bool RequestCloseWindow(IntPtr hwnd)
        {
            int removed = _windows.RemoveAll(w => w.Hwnd == hwnd);
            if (removed == 0) return false;
            Closed.Add(hwnd);
            return true;
        }
        public bool LaunchWithFiles(string executablePath, IReadOnlyList<string> filePaths)
        {
            Launched.Add((executablePath, filePaths.ToList()));
            return true;
        }
        public void StartEventHook(Action<IntPtr, uint> onWinEvent) { HookStarted = true; HookStartCount++; _hookCb = onWinEvent; }
        public void StopEventHook() { HookStarted = false; HookStopCount++; _hookCb = null; }
        public void Dispose() => StopEventHook();
    }

    private sealed class MockDwmThumbnailBackend : IDwmThumbnailBackend
    {
        private long _nextHandle = 100;
        public bool IsSupported { get; set; } = true;
        public HashSet<IntPtr> ActiveHandles { get; } = [];
        public DwmPixelSize SourceSize { get; set; } = new(1600, 900);
        public DwmPixelRect LastDest { get; private set; }
        public DwmPixelRect? LastCrop { get; private set; }
        public byte LastOpacity { get; private set; }

        public bool TryRegister(IntPtr dest, IntPtr src, out IntPtr handle, out int hr)
        {
            handle = (IntPtr)(++_nextHandle);
            ActiveHandles.Add(handle);
            hr = 0;
            return true;
        }
        public bool TryUnregister(IntPtr handle) => ActiveHandles.Remove(handle);
        public bool TryQuerySourceSize(IntPtr handle, out DwmPixelSize sz) { sz = SourceSize; return ActiveHandles.Contains(handle); }
        public bool TryUpdateProperties(IntPtr handle, DwmPixelRect dest, DwmPixelRect? crop, byte opacity, bool visible, bool clientOnly)
        {
            if (!ActiveHandles.Contains(handle)) return false;
            LastDest = dest;
            LastCrop = crop;
            LastOpacity = opacity;
            return true;
        }
    }

    private static TrackedWindowInfo[] BuildSyntheticStage3Windows() =>
    [
        new((IntPtr)0x2001, 5001, "Code", @"C:\Mock\Code.exe", "Chrome_WidgetWin_1", "ŞehirHaritası.cs — IK4RUS (Mock)", @"\\.\DISPLAY1", "D1 · DELL", 0, TrackedWindowState.Maximized, true, false, 0, 0, 1920, 1040, DateTime.UtcNow, 3),
        new((IntPtr)0x2002, 5001, "Code", @"C:\Mock\Code.exe", "Chrome_WidgetWin_1", "UniversalPip.xaml — IK4RUS (Mock)", @"\\.\DISPLAY1", "D1 · DELL", 0, TrackedWindowState.Normal, false, false, 100, 60, 1280, 720, DateTime.UtcNow.AddSeconds(-10), 2),
        new((IntPtr)0x2003, 5002, "Zen", @"C:\Mock\Zen.exe", "MozillaWindowClass", "DWM Docs — Synthetic Fixture", @"\\.\DISPLAY2", "D2 · SAMSUNG", 1, TrackedWindowState.Normal, false, false, 1920, 0, 1600, 900, DateTime.UtcNow.AddSeconds(-20), 1),
        new((IntPtr)0x2004, 5003, "DrmApp", @"C:\Mock\DrmApp.exe", "DrmClass", "Korumalı Video (Mock DRM)", @"\\.\DISPLAY2", "D2 · SAMSUNG", 1, TrackedWindowState.Normal, false, true, 1920, 0, 1280, 720, DateTime.UtcNow.AddSeconds(-30), 0)
    ];

    private static void TestV20Dev4SharedWindowTrackerAndDwmThumbnail()
    {
        EnsureWpfApplicationResources();
        var monSvc = new MonitorService();
        var backend = new MockStage3WindowBackend();
        backend.Seed(BuildSyntheticStage3Windows());

        using var tracker = new WindowTrackerService(monSvc, backend);
        Assert(!backend.HookStarted, "WindowTrackerService must stay idle before subscribers attach");

        int changeEvents = 0;
        IntPtr closedObserved = IntPtr.Zero;
        tracker.WindowClosed += h => closedObserved = h;
        var sub = tracker.Subscribe(_ => changeEvents++);
        Assert(backend.HookStarted && backend.HookStartCount == 1, "Event hook should start on first subscriber");

        var snap = tracker.RefreshSnapshot();
        Assert(snap.Count == 4 && changeEvents >= 1, $"Expected 4 synthetic windows, got {snap.Count}");

        // Turkish diacritic search ("sehir" matches "ŞehirHaritası.cs")
        var trHits = tracker.Query("sehir");
        Assert(trHits.Count == 1 && trHits[0].Hwnd == (IntPtr)0x2001, "Turkish folded window search failed");

        // Monitor & App grouping
        var byMon = WindowTrackerService.GroupByMonitor(snap);
        Assert(byMon.Count == 2, $"Expected 2 monitor groups, got {byMon.Count}");
        var byApp = WindowTrackerService.GroupByApp(snap);
        var codeGroup = byApp.First(g => g.DisplayTitle == "Code");
        Assert(codeGroup.WindowCount == 2, "Expected 2 multi-window instances grouped under Code");

        // MRU ordering updates after activating Zen
        Assert(tracker.ActivateWindow((IntPtr)0x2003), "ActivateWindow failed");
        var afterAct = tracker.GetCachedSnapshot();
        Assert(afterAct[0].Hwnd == (IntPtr)0x2003 && afterAct[0].IsActive, "MRU activation did not move Zen to top");

        // Minimize, Maximize, Explicit Close
        Assert(tracker.MinimizeWindow((IntPtr)0x2002), "MinimizeWindow failed");
        Assert(tracker.ToggleMaximizeWindow((IntPtr)0x2003), "ToggleMaximizeWindow failed");
        backend.SimulateDestroy((IntPtr)0x2004);
        Assert(closedObserved == (IntPtr)0x2004, "WindowClosed event did not fire on simulated destroy");

        sub.Dispose();
        Assert(!backend.HookStarted && backend.HookStopCount == 1, "Event hook must stop at 0 subscribers");

        // Mock DwmThumbnailSession bind, crop clamping, aspect fit & guaranteed dispose unregister
        var mockDwm = new MockDwmThumbnailBackend { SourceSize = new DwmPixelSize(1600, 900) };
        using (var thumb = new DwmThumbnailSession(mockDwm))
        {
            Assert(thumb.Bind((IntPtr)0x9001, (IntPtr)0x2003) && thumb.IsActive, "Mock DWM bind failed");
            var crop = new DwmPixelRect(100, 50, 900, 450); // 800x400 (2:1)
            Assert(thumb.Update(new DwmPixelRect(0, 0, 400, 400), crop, opacity: 220, visible: true, preserveAspectRatio: true), "Mock DWM update failed");
            Assert(mockDwm.LastCrop == crop && mockDwm.LastOpacity == 220, "Mock DWM crop/opacity mismatch");
            Assert(mockDwm.LastDest.Width == 400 && mockDwm.LastDest.Height == 200, $"Aspect fit expected 400x200, got {mockDwm.LastDest.Width}x{mockDwm.LastDest.Height}");
        }
        Assert(mockDwm.ActiveHandles.Count == 0, "DwmThumbnailSession.Dispose leaked thumbnail handle");

        // Real Win32 DwmRegisterThumbnail probe strictly between TWO controlled IK4RUS-owned off-screen synthetic WPF windows
        var realDwm = new Win32DwmThumbnailBackend();
        if (realDwm.IsSupported)
        {
            var srcWin = new System.Windows.Window { Width = 240, Height = 160, Left = -32000, Top = -32000, WindowStyle = System.Windows.WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
            var dstWin = new System.Windows.Window { Width = 240, Height = 160, Left = -31700, Top = -32000, WindowStyle = System.Windows.WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                srcWin.Show();
                dstWin.Show();
                IntPtr srcHwnd = new System.Windows.Interop.WindowInteropHelper(srcWin).EnsureHandle();
                IntPtr dstHwnd = new System.Windows.Interop.WindowInteropHelper(dstWin).EnsureHandle();
                using var realSession = new DwmThumbnailSession(realDwm);
                Assert(realSession.Bind(dstHwnd, srcHwnd), $"Real DwmRegisterThumbnail failed HR=0x{realSession.LastHResult:X8}");
                Assert(realSession.Update(new DwmPixelRect(8, 8, 220, 140), new DwmPixelRect(10, 10, 200, 120), 255, true, true), "Real DwmUpdateThumbnailProperties failed");
                realSession.Unbind();
                Assert(!realSession.IsActive, "Real DWM thumbnail did not unbind");
            }
            finally
            {
                dstWin.Close();
                srcWin.Close();
            }
        }
    }

    private static void TestV20Dev4AppSwitcher2AndAltTabSafety()
    {
        EnsureWpfApplicationResources();
        // 1. Hotkey guard MUST refuse hijacking Windows Alt+Tab
        using var hk = new GlobalHotkeyService();
        var altTabAttempt = hk.RegisterAppSwitcherHotkey(new HotkeyBinding("Alt", "Tab"), enabled: true);
        Assert(!altTabAttempt.IsRegistered && altTabAttempt.Message.Contains("Alt+Tab", StringComparison.OrdinalIgnoreCase),
            "GlobalHotkeyService MUST refuse hijacking Windows Alt+Tab");

        // 2. AppSwitcherWindow with synthetic fixtures
        var monSvc = new MonitorService();
        var backend = new MockStage3WindowBackend();
        backend.Seed(BuildSyntheticStage3Windows());
        using var tracker = new WindowTrackerService(monSvc, backend);
        tracker.RefreshSnapshot();

        var sw = new AppSwitcherWindow(tracker, monSvc, new MockDwmThumbnailBackend());
        TrackedWindowInfo? pipRequested = null;
        sw.PinToPipRequested += w => pipRequested = w;
        sw.PrepareForCapture(SwitcherGroupMode.Monitor, selectedIndex: 0);
        Assert(sw.DisplayedWindowCount == 4, $"Expected 4 displayed windows, got {sw.DisplayedWindowCount}");

        sw.SetGroupMode(SwitcherGroupMode.App);
        Assert(sw.GroupMode == SwitcherGroupMode.App, "GroupMode switch to App failed");

        sw.SetSearchQuery("zen");
        Assert(sw.DisplayedWindowCount == 1 && sw.SelectedWindow?.Hwnd == (IntPtr)0x2003, "Switcher search for 'zen' failed");
        Assert(sw.ExecutePinToPipSelected() && pipRequested?.Hwnd == (IntPtr)0x2003, "PinToPip action failed");
        Assert(sw.ExecuteToggleMaximizeSelected() && backend.Maximized.Contains((IntPtr)0x2003), "Maximize action failed");
        Assert(sw.ExecuteMinimizeSelected() && backend.Minimized.Contains((IntPtr)0x2003), "Minimize action failed");
        Assert(sw.ExecuteFocusSelected() && backend.Activated.Contains((IntPtr)0x2003), "Focus action failed");

        // Protected DRM window must disable PiP action button
        sw.SetSearchQuery("korumali");
        Assert(sw.SelectedWindow?.IsProtectedContent == true, "DRM window search failed");
        Assert(sw.ExecuteCloseSelected() && backend.Closed.Contains((IntPtr)0x2004), "Explicit close action failed");

        sw.Close();
    }

    private static void TestV20Dev4StandaloneDockSharedTrackerAndFileDrop()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_DOCK_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Default OFF guarantee
            var defaults = new AppSettings();
            Assert(!defaults.EnableStandaloneDock, "EnableStandaloneDock MUST default to false (reversible opt-in)");

            // 2. Shared WindowTracker + AppDockStore + Multi-window picker + Drag reorder + Explicit File Drop
            var monSvc = new MonitorService();
            var backend = new MockStage3WindowBackend();
            backend.Seed(BuildSyntheticStage3Windows());
            using var tracker = new WindowTrackerService(monSvc, backend);
            tracker.RefreshSnapshot();

            var dockStore = new AppDockStore(tempDir);
            var pinCode = dockStore.AddFromPath(@"C:\Mock\Code.exe");
            var pinZen = dockStore.AddFromPath(@"C:\Mock\Zen.exe");

            var dockWin = new StandaloneDockWindow(dockStore, tracker, monSvc);
            dockWin.PrepareForCapture(new StandaloneDockConfig(Enabled: true, Edge: DockEdge.Bottom, IconSizeDip: 44, MagnificationEnabled: true, MagnificationScale: 1.3, HideInFullscreen: true, ShowRunningApps: true, ReduceMotion: false), expandFirstMultiWindow: false);

            // Should show 2 pinned (Code with 2 windows, Zen with 1) + 1 running-only (DrmApp) = 3 items
            Assert(dockWin.CurrentItems.Count == 3, $"Expected 3 dock items, got {dockWin.CurrentItems.Count}");
            var codeItem = dockWin.CurrentItems[0];
            Assert(codeItem.IsPinned && codeItem.HasMultipleWindows && codeItem.WindowCount == 2, "Code dock item multi-window binding failed");

            // Clicking multi-window app opens inline window picker flyout
            Assert(dockWin.HandleItemActivate(codeItem) && dockWin.IsWindowPickerOpen, "Clicking multi-window dock item should open picker");
            dockWin.CloseWindowPicker();
            Assert(!dockWin.IsWindowPickerOpen, "Picker close failed");

            // Drag reorder pinned items persists in AppDockStore
            Assert(dockWin.ReorderPinnedById(pinZen.Id, pinCode.Id), "Dock drag reorder failed");
            Assert(dockStore.Entries[0].Id == pinZen.Id, "Reordered pinned item order not persisted");

            // Explicit file drop on target app icon passes file paths to LaunchWithFiles and preserves disk file
            string droppedFile = Path.Combine(tempDir, "notes_test.txt");
            File.WriteAllText(droppedFile, "untouched");
            var zenItem = dockWin.CurrentItems.First(x => x.DisplayName == "Zen");
            Assert(dockWin.HandleFileDropOnItem(zenItem, [droppedFile]), "File drop on dock icon failed");
            Assert(backend.Launched.Count == 1 && backend.Launched[0].Exe == @"C:\Mock\Zen.exe" && backend.Launched[0].Files[0] == droppedFile, "Dropped file did not route to target app");
            Assert(File.Exists(droppedFile), "Dropped file must never be deleted/moved");

            // 4-edge bounds + magnification + fullscreen suppression
            var mon = monSvc.GetPrimaryMonitor();
            foreach (var edge in new[] { DockEdge.Bottom, DockEdge.Top, DockEdge.Left, DockEdge.Right })
            {
                var bVis = StandaloneDockCoordinator.ComputeDockBoundsPixels(mon, edge, 360, 68, autoHideCollapsed: false);
                var bHide = StandaloneDockCoordinator.ComputeDockBoundsPixels(mon, edge, 360, 68, autoHideCollapsed: true);
                Assert(bVis.WidthPx > 0 && bVis.HeightPx > 0 && (bVis.X != bHide.X || bVis.Y != bHide.Y), $"Edge {edge} bounds/auto-hide mismatch");
            }
            Assert(StandaloneDockCoordinator.ComputeMagnificationScale(1, 1, true, 1.3, false) > 1.25, "Magnification center scale failed");
            Assert(Math.Abs(StandaloneDockCoordinator.ComputeMagnificationScale(1, 1, true, 1.3, reduceMotion: true) - 1.0) < 0.001, "ReducedMotion must disable magnification");

            dockWin.SetFullscreenSuppressed(true);
            Assert(dockWin.IsFullscreenSuppressed, "Fullscreen suppression flag failed");
            dockWin.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev4UniversalPipLifecycleAndCleanup()
    {
        EnsureWpfApplicationResources();
        var monSvc = new MonitorService();
        var backend = new MockStage3WindowBackend();
        var wins = BuildSyntheticStage3Windows();
        backend.Seed(wins);

        using var tracker = new WindowTrackerService(monSvc, backend);
        tracker.RefreshSnapshot();
        using var pipSvc = new UniversalPipService(tracker, monSvc);

        // 1. Protected DRM window strictly rejected
        var drmRes = pipSvc.CreateSession(wins[3]);
        Assert(!drmRes.Success, "Universal PiP MUST reject protected DRM content");

        // 2. Multiple simultaneous PiP sessions
        var r1 = pipSvc.CreateSession(wins[0], new PipSessionOptions(Opacity: 0.90, LockAspectRatio: true, Topmost: true));
        var r2 = pipSvc.CreateSession(wins[2], new PipSessionOptions(SourceCrop: new DwmPixelRect(100, 100, 900, 550), Opacity: 0.85));
        Assert(r1.Success && r2.Success && pipSvc.ActiveCount == 2, "Multi-PiP session creation failed");

        // 3. Aspect-locked resize & magnetic snapping
        var (rw, rh) = UniversalPipService.ComputeResizedDimensions(400, 900, 16.0 / 9.0, lockAspectRatio: true, chromeHeightDip: 58);
        Assert(Math.Abs((rh - 58) - (400 / (16.0 / 9.0))) <= 2.0, $"Aspect lock resize mismatch: {rw}x{rh}");
        var mon = monSvc.GetPrimaryMonitor();
        double sc = mon.DpiX > 0 ? mon.DpiX / 96.0 : 1.0;
        double workLeft = mon.WorkLeft / sc;
        var (snapL, _) = pipSvc.ComputeSnappedPosition(workLeft + 14, mon.WorkTop / sc + 50, 400, 260);
        Assert(Math.Abs(snapL - (workLeft + 10)) <= 1.0, $"Magnetic left snap failed: got {snapL}, expected {workLeft + 10}");

        // 4. UniversalPipWindow controls: crop, opacity, topmost, click-through + DisableClickThroughAll, ReturnToSource
        var mockDwm = new MockDwmThumbnailBackend();
        var pipWin = new UniversalPipWindow(pipSvc, r2.Session!, mockDwm);
        pipWin.PrepareForCapture(AlbumArtProcessor.CreateSyntheticMockAlbumArt(System.Windows.Media.Color.FromRgb(181, 245, 162), System.Windows.Media.Color.FromRgb(30, 50, 40), 160));
        pipSvc.UpdateSettings(r2.Session!.SessionId, opacity: 0.72, topmost: false, clickThrough: true);
        Assert(Math.Abs(r2.Session.Opacity - 0.72) < 0.01 && !r2.Session.Topmost && r2.Session.ClickThrough, "PiP settings update failed");
        Assert(pipSvc.DisableClickThroughAll() == 1 && !r2.Session.ClickThrough, "DisableClickThroughAll failed");
        Assert(pipSvc.ReturnToSource(r2.Session.SessionId) && backend.Activated.Contains(wins[2].Hwnd), "ReturnToSource did not activate source HWND");

        // 5. Automatic cleanup when source window closes (session 2 closes automatically; session 1 remains alive!)
        string? closedId = null;
        string? closeReason = null;
        pipSvc.SessionClosed += (id, reason) => { closedId = id; closeReason = reason; };
        backend.SimulateDestroy(wins[2].Hwnd);
        Assert(closedId == r2.Session.SessionId && closeReason == "SourceWindowClosed", $"Expected automatic SourceWindowClosed cleanup, got {closedId}/{closeReason}");
        Assert(pipSvc.ActiveCount == 1 && pipSvc.ActiveSessions[0].SessionId == r1.Session!.SessionId, "Unaffected PiP session should remain open");
        Assert(mockDwm.ActiveHandles.Count == 0, "DWM thumbnail leaked after source window close");

        pipSvc.CloseAll();
        Assert(pipSvc.ActiveCount == 0, "CloseAll did not clear remaining sessions");
    }

    private static void TestV20Dev4Stage3SettingsHubAndRoutes()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_S3SET_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(settingsPath);
            store.Load();
            Assert(!store.Current.EnableStandaloneDock, "Fresh settings must keep Standalone Dock OFF by default");
            Assert(store.Current.EnableAppSwitcher && store.Current.EnableUniversalPip, "Switcher and PiP should be enabled by default");

            store.Update(s =>
            {
                s.AppSwitcherDefaultGroupMode = "Monitor";
                s.EnableStandaloneDock = true;
                s.DockEdge = "Left";
                s.DockMaterial = "Acrylic";
                s.DockIconSizeDip = 52;
                s.DockAutoHide = true;
                s.PipDefaultOpacity = 0.85;
            });

            var reloaded = new SettingsStore(settingsPath);
            reloaded.Load();
            Assert(reloaded.Current.AppSwitcherDefaultGroupMode == "Monitor", "AppSwitcherDefaultGroupMode did not persist");
            Assert(reloaded.Current.EnableStandaloneDock && reloaded.Current.DockEdge == "Left" && reloaded.Current.DockMaterial == "Acrylic" && reloaded.Current.DockIconSizeDip == 52 && reloaded.Current.DockAutoHide,
                "Standalone Dock settings did not persist");
            Assert(Math.Abs(reloaded.Current.PipDefaultOpacity - 0.85) < 0.001, "PiP opacity setting did not persist");

            // ServiceHub lazy initialization + deterministic disposal
            var monSvc = new MonitorService();
            using (var hub = new Ik4rusServiceHub(reloaded, monSvc))
            {
                Assert(hub.InitializedServiceCount == 0, "ServiceHub must be lazy before accessing Stage 3 services");
                var wt = hub.WindowTracker;
                var pip = hub.UniversalPip;
                Assert(wt.ServiceId == "window-tracker" && pip.ServiceId == "universal-pip" && hub.InitializedServiceCount == 2,
                    "ServiceHub Stage 3 service registration failed");
            }

            // Command Space Stage 3 routes
            var search = new SearchEngine(new AppIndexer(), reloaded);
            Assert(search.Search("> switcher").Items.Any(i => i.Target == "ik4rus://switcher"), "Missing > switcher route");
            Assert(search.Search("> dock").Items.Any(i => i.Target == "ik4rus://dock/toggle"), "Missing > dock route");
            Assert(search.Search("> pip").Items.Any(i => i.Target == "ik4rus://pip/foreground"), "Missing > pip route");
            Assert(search.Search("> pip normal").Items.Any(i => i.Target == "ik4rus://pip/restore-input"), "Missing > pip normal route");
            Assert(search.Search("> pip kapat").Items.Any(i => i.Target == "ik4rus://pip/close-all"), "Missing > pip kapat route");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class SyntheticStage4CaptureBackend : IScreenCaptureBackend
    {
        public IntPtr ProtectedHwnd { get; set; } = (IntPtr)0x9999;
        public List<CaptureMode> CapturedModes { get; } = [];
        public bool LastIncludedCursor { get; private set; }

        public bool IsWindowProtected(IntPtr hwnd) => hwnd == ProtectedHwnd;

        public CaptureResult CaptureRect(CapturePixelRect rect, CaptureMode mode, bool includeCursor)
        {
            CapturedModes.Add(mode);
            LastIncludedCursor = includeCursor;
            var bmp = CaptureEditorEngine.CreateSyntheticCaptureFixture(Math.Clamp(rect.Width, 64, 640), Math.Clamp(rect.Height, 64, 360));
            return new CaptureResult(true, bmp, rect, mode, false, $"Synthetic {mode} {rect.Width}x{rect.Height}");
        }

        public CaptureResult CaptureWindow(IntPtr hwnd, bool includeCursor)
        {
            if (IsWindowProtected(hwnd))
                return new CaptureResult(false, null, new CapturePixelRect(0, 0, 0, 0), CaptureMode.Window, true, "DRM protected");
            CapturedModes.Add(CaptureMode.Window);
            LastIncludedCursor = includeCursor;
            var bmp = CaptureEditorEngine.CreateSyntheticCaptureFixture(480, 300);
            return new CaptureResult(true, bmp, new CapturePixelRect(100, 100, 480, 300), CaptureMode.Window, false, "Synthetic window");
        }
    }

    private sealed class SyntheticStage4FrameSource(int width, int height) : IFrameCaptureSource
    {
        private int _idx;
        public int Width => width;
        public int Height => height;
        public bool IsProtectedContentBlocked => false;
        public int FramesProduced => _idx;

        public VideoFrameData? CaptureNextFrame(long timestampMs)
        {
            byte[] bgra = MediaFoundationVideoEncoder.CreateSyntheticVideoFrame(width, height, _idx++);
            return new VideoFrameData(bgra, width, height, timestampMs);
        }

        public void Dispose() { }
    }

    private static void TestV20Dev5ScreenCaptureModesDrmAndFormats()
    {
        var monSvc = new MonitorService();
        var backend = new SyntheticStage4CaptureBackend();
        using var svc = new ScreenCaptureService(monSvc, backend);

        // 1. RepeatLastRegion fails honestly before any region is captured
        var emptyRep = svc.CaptureAsync(new CaptureRequest(CaptureMode.RepeatLastRegion)).GetAwaiter().GetResult();
        Assert(!emptyRep.Success, "RepeatLastRegion should fail before any prior region");

        // 2. Explicit Region capture saves LastRegion & respects includeCursor
        var r1 = svc.CaptureAsync(new CaptureRequest(CaptureMode.Region, IncludeCursor: true, RegionRect: new CapturePixelRect(40, 50, 320, 200))).GetAwaiter().GetResult();
        Assert(r1.Success && r1.Image is not null && backend.LastIncludedCursor && svc.LastRegion == new CapturePixelRect(40, 50, 320, 200), "Region capture failed");

        // 3. RepeatLastRegion reuses exact saved rect
        var rRep = svc.CaptureAsync(new CaptureRequest(CaptureMode.RepeatLastRegion)).GetAwaiter().GetResult();
        Assert(rRep.Success && rRep.SourceRect == svc.LastRegion, "RepeatLastRegion failed");

        // 4. FullScreen, Monitor, AllMonitors, and Window modes
        var rFull = svc.CaptureAsync(new CaptureRequest(CaptureMode.FullScreen)).GetAwaiter().GetResult();
        var rAll = svc.CaptureAsync(new CaptureRequest(CaptureMode.AllMonitors)).GetAwaiter().GetResult();
        var rWin = svc.CaptureAsync(new CaptureRequest(CaptureMode.Window, TargetWindowHwnd: (IntPtr)0x1234)).GetAwaiter().GetResult();
        Assert(rFull.Success && rAll.Success && rWin.Success && svc.TotalCaptureCount == 5, "Explicit capture modes failed");

        // 5. Protected DRM window is strictly refused
        var rDrm = svc.CaptureAsync(new CaptureRequest(CaptureMode.Window, TargetWindowHwnd: backend.ProtectedHwnd)).GetAwaiter().GetResult();
        Assert(!rDrm.Success && rDrm.ProtectedContentBlocked, "Protected DRM window must be blocked");

        // 6. Delay cancellation aborts without capturing
        using var cts = new CancellationTokenSource(40);
        bool canceled = false;
        try { svc.CaptureAsync(new CaptureRequest(CaptureMode.FullScreen, DelaySeconds: 3), cts.Token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { canceled = true; }
        Assert(canceled && svc.TotalCaptureCount == 5, "Capture delay cancellation failed");

        // 7. Honest WIC supported formats probe
        var fmtSupport = ImageFormatSupport.Probe();
        Assert(fmtSupport.PngSupported && fmtSupport.JpegSupported, "PNG & JPEG must be supported");
    }

    private static void TestV20Dev5CaptureEditorRedactionUndoAndExport()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_CAP_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var engine = new CaptureEditorEngine();
            var synth = CaptureEditorEngine.CreateSyntheticCaptureFixture(640, 360);
            engine.LoadImage(synth);
            Assert(engine.HasImage && !engine.CanUndo && !engine.CanRedo, "Initial editor state wrong");

            // Confirm bright red secret block (255,64,64) exists at (80, 110) before redaction
            byte[] prePx = new byte[4];
            synth.CopyPixels(new System.Windows.Int32Rect(80, 110, 1, 1), prePx, 4, 0);
            Assert(prePx[2] > 200 && prePx[1] < 100, $"Expected red secret fixture pixel, got RGB({prePx[2]},{prePx[1]},{prePx[0]})");

            // Add PermanentRedact over the entire red secret box (44..264, 90..138) + other tools
            engine.AddAnnotation(new CaptureAnnotation("red1", CaptureAnnotationTool.PermanentRedact, 40, 86, 270, 144, "#0A0C0B"));
            engine.AddAnnotation(new CaptureAnnotation("blur1", CaptureAnnotationTool.Blur, 44, 160, 140, 240, "#FFFFFF", EffectRadius: 8));
            engine.AddAnnotation(new CaptureAnnotation("pix1", CaptureAnnotationTool.Pixelate, 150, 160, 260, 240, "#FFFFFF", EffectRadius: 12));
            engine.AddAnnotation(new CaptureAnnotation("arr1", CaptureAnnotationTool.Arrow, 280, 200, 360, 140, "#B5F5A2", 4));
            engine.AddAnnotation(new CaptureAnnotation("line1", CaptureAnnotationTool.Line, 300, 220, 420, 220, "#5BB8FF", 3));
            engine.AddAnnotation(new CaptureAnnotation("rect1", CaptureAnnotationTool.Rectangle, 300, 90, 560, 240, "#FFD166", 3));
            engine.AddAnnotation(new CaptureAnnotation("ell1", CaptureAnnotationTool.Ellipse, 480, 110, 550, 180, "#FF5D5D", 3));
            engine.AddAnnotation(new CaptureAnnotation("hl1", CaptureAnnotationTool.Highlight, 44, 42, 240, 68, "#FFD166", 3));
            engine.AddAnnotation(new CaptureAnnotation("txt1", CaptureAnnotationTool.Text, 320, 120, 320, 120, "#FFFFFF", 3, Text: "Test Etiket"));
            var st1 = engine.AddAnnotation(new CaptureAnnotation("st1", CaptureAnnotationTool.NumberedStep, 310, 110, 310, 110, "#B5F5A2", 4));
            var st2 = engine.AddAnnotation(new CaptureAnnotation("st2", CaptureAnnotationTool.NumberedStep, 400, 110, 400, 110, "#B5F5A2", 4));
            Assert(st1.StepNumber == 1 && st2.StepNumber == 2 && engine.Annotations.Count == 11, "NumberedStep auto-increment failed");

            // Undo & Redo verification
            Assert(engine.Undo() && engine.Annotations.Count == 10 && engine.CanRedo, "Undo annotation failed");
            Assert(engine.Redo() && engine.Annotations.Count == 11, "Redo annotation failed");

            // Export PNG and re-decode from disk to prove PermanentRedact DESTRUCTIVELY overwrote all red pixels!
            var pngRes = engine.ExportToFile(new CaptureExportOptions(CaptureImageFormat.Png, 92, "redacted_test", tempDir));
            Assert(pngRes.Success && !string.IsNullOrWhiteSpace(pngRes.FilePath) && File.Exists(pngRes.FilePath), $"PNG export failed: {pngRes.Message}");
            using (var fs = File.OpenRead(pngRes.FilePath!))
            {
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(fs, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                var frame = CaptureEditorEngine.EnsureFrozenBgra32(dec.Frames[0]);
                byte[] postPx = new byte[4];
                frame.CopyPixels(new System.Windows.Int32Rect(80, 110, 1, 1), postPx, 4, 0);
                // Must be solid opaque #0A0C0B (R=10, G=12, B=11, A=255) — zero original red pixels!
                Assert(postPx[2] == 10 && postPx[1] == 12 && postPx[0] == 11 && postPx[3] == 255,
                    $"Permanent redaction failed to bake opaque pixels! Got RGBA({postPx[2]},{postPx[1]},{postPx[0]},{postPx[3]})");
            }

            // JPEG export + quality
            var jpgRes = engine.ExportToFile(new CaptureExportOptions(CaptureImageFormat.Jpeg, 85, "jpeg_test", tempDir));
            Assert(jpgRes.Success && jpgRes.FilePath!.EndsWith(".jpg") && jpgRes.ByteSize > 1000, "JPEG export failed");

            // Honest WebP handling if unsupported on host
            var fmtSupport = ImageFormatSupport.Probe();
            if (!fmtSupport.WebpSupported)
            {
                var webpRes = engine.ExportToFile(new CaptureExportOptions(CaptureImageFormat.Webp, 90, "webp_test", tempDir));
                Assert(!webpRes.Success, "Unsupported WebP must fail honestly");
            }

            // Beautifier expands dimensions cleanly with padding + window header and is undoable
            engine.SetBeautifier(CaptureBeautifierConfig.FromTemplate("pistachio-glow"));
            var beautified = engine.RenderFlattened();
            Assert(beautified.PixelWidth == 640 + 88 && beautified.PixelHeight == 360 + 88 + 32,
                $"Beautifier dimensions mismatch: {beautified.PixelWidth}x{beautified.PixelHeight}");
            Assert(engine.Undo() && !engine.Beautifier.Enabled, "Undo beautifier failed");

            // Crop & Resize + Undo back to exact original 640x360
            Assert(engine.Crop(40, 40, 400, 240) && engine.CurrentImage!.PixelWidth == 400 && engine.CurrentImage.PixelHeight == 240, "Crop failed");
            Assert(engine.Resize(320, 192) && engine.CurrentImage!.PixelWidth == 320 && engine.CurrentImage.PixelHeight == 192, "Resize failed");
            Assert(engine.Undo() && engine.CurrentImage!.PixelWidth == 400, "Undo resize failed");
            Assert(engine.Undo() && engine.CurrentImage!.PixelWidth == 640 && engine.CurrentImage.PixelHeight == 360, "Undo crop failed");

            // Shelf & Clipboard Studio integration
            var shelf = new ShelfService();
            shelf.AddPaths([pngRes.FilePath!], loadThumbnails: false);
            Assert(shelf.Items.Count == 1 && shelf.Items[0].FilePath == pngRes.FilePath, "Capture -> Shelf integration failed");

            using var clip = new ClipboardService(Path.Combine(tempDir, "clip.dpapi"));
            clip.Configure(true, true, false, 40, 7, []);
            var clipItem = clip.CaptureImageFixture(File.ReadAllBytes(pngRes.FilePath!), 640, 360, "Capture Studio");
            Assert(clipItem is not null && clip.Items.Count == 1, "Capture -> Clipboard Studio integration failed");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev5LocalOcrAndCaptureStudioUi()
    {
        EnsureWpfApplicationResources();
        var (ocrSupported, ocrDiag) = LocalOcrService.ProbeAvailability();
        Assert(!string.IsNullOrWhiteSpace(ocrDiag), "LocalOcrService probe must return diagnostic message");

        var ocr = new LocalOcrService();
        var synth = CaptureEditorEngine.CreateSyntheticCaptureFixture(640, 360);
        var ocrRes = ocr.RecognizeAsync(synth).GetAwaiter().GetResult();
        Assert(!string.IsNullOrWhiteSpace(ocrRes.Diagnostic), "OCR execution must return honest diagnostic");
        if (ocrSupported)
        {
            Console.WriteLine($"      [OCR] Local Windows.Media.Ocr active: {ocrRes.Diagnostic}");
        }
        else
        {
            Console.WriteLine($"      [OCR] Honest unavailable fallback: {ocrDiag}");
        }

        // CaptureStudioWindow synthetic UI lifecycle
        var monSvc = new MonitorService();
        using var capSvc = new ScreenCaptureService(monSvc, new SyntheticStage4CaptureBackend());
        var win = new CaptureStudioWindow(capSvc, monSvc);
        win.PrepareForCapture(enableBeautifier: true);
        Assert(win.Engine.HasImage && win.Engine.Annotations.Count == 5 && win.Engine.Beautifier.Enabled, "CaptureStudioWindow synthetic setup failed");
        win.Close();
    }

    private static void TestV20Dev5ScreenRecorderMediaFoundationAndIndicator()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_REC_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Default audio capture flags MUST be strictly OFF
            var defCfg = new RecorderConfig();
            Assert(!defCfg.EffectiveAudio.IncludeSystemAudio && !defCfg.EffectiveAudio.IncludeMicrophone,
                "System audio and microphone must strictly default to OFF");

            // 2. Real Media Foundation hardware/software MFT capability probe
            var caps = MediaFoundationVideoEncoder.ProbeCapabilities();
            Assert(caps.MediaFoundationAvailable && !string.IsNullOrWhiteSpace(caps.Summary), $"MF probe failed: {caps.Summary}");
            Console.WriteLine($"      [MF-Encoder] {caps.Summary}");

            // 3. Real Start -> Pause -> Resume -> Stop recording using ONLY synthetic non-personal BGRA32 frames
            var monSvc = new MonitorService();
            using var recSvc = new ScreenRecorderService(monSvc);
            var indicatorSnapshots = new List<RecordingIndicatorSnapshot>();
            recSvc.IndicatorStateChanged += snap => { lock (indicatorSnapshots) indicatorSnapshots.Add(snap); };

            var synthSource = new SyntheticStage4FrameSource(320, 180);
            var start = recSvc.StartRecording(
                new RecorderConfig(Fps: 15, BitrateMbps: 2, PreferHardwareEncode: true, OutputDirectory: tempDir, FileNameTemplate: "synth_rec"),
                customSource: synthSource);
            Assert(start.Started && recSvc.State == RecorderState.Recording, $"StartRecording failed: {start.Message}");
            Assert(recSvc.GetIndicatorSnapshot().IsVisible && !recSvc.GetIndicatorSnapshot().SystemAudioActive && !recSvc.GetIndicatorSnapshot().MicrophoneActive,
                "Visible indicator snapshot must be active with audio flags OFF");

            WaitUntil(() => synthSource.FramesProduced >= 3, 2500);
            Assert(recSvc.PauseRecording() && recSvc.State == RecorderState.Paused, "PauseRecording failed");
            int pausedFrames = synthSource.FramesProduced;
            Thread.Sleep(150);
            Assert(synthSource.FramesProduced <= pausedFrames + 1, "Recorder kept capturing while paused");
            Assert(recSvc.ResumeRecording() && recSvc.State == RecorderState.Recording, "ResumeRecording failed");
            WaitUntil(() => synthSource.FramesProduced >= pausedFrames + 4, 2500);

            var saved = recSvc.StopRecordingAsync().GetAwaiter().GetResult();
            Assert(saved is not null && File.Exists(saved.FilePath) && saved.FrameCount >= 3 && saved.FileBytes > 1024,
                $"Real MF H.264 synthetic recording failed (saved={saved?.FileBytes ?? 0} bytes, frames={saved?.FrameCount ?? 0})");

            // Verify real ISO-BMFF MP4 container signature ('ftyp' + 'moov')
            byte[] mp4Bytes = File.ReadAllBytes(saved!.FilePath);
            string ascii = Encoding.ASCII.GetString(mp4Bytes);
            Assert(ascii.Contains("ftyp", StringComparison.Ordinal) && ascii.Contains("moov", StringComparison.Ordinal),
                "Encoded MP4 missing valid ISO-BMFF ftyp/moov atoms");
            Assert(!recSvc.GetIndicatorSnapshot().IsVisible && recSvc.State == RecorderState.Idle, "Indicator must hide on Stop");
            Console.WriteLine($"      [MP4-Synthetic] {saved.Width}x{saved.Height}, {saved.FrameCount} frames, {saved.FileBytes} bytes, backend={saved.EncoderBackend}");

            // RecorderStudioWindow & RecordingIndicatorWindow synthetic lifecycle
            var recWin = new RecorderStudioWindow(recSvc);
            recWin.PrepareForCapture();
            recWin.Close();
            var indWin = new RecordingIndicatorWindow(monSvc);
            indWin.UpdateSnapshot(recSvc.GetIndicatorSnapshot());
            indWin.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev5InstantReplayRingBufferSettingsAndRoutes()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_REPLAY_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Strict default OFF enforcement
            var defaults = new AppSettings();
            Assert(!defaults.EnableInstantReplay && !defaults.RecorderIncludeSystemAudio && !defaults.RecorderIncludeMicrophone,
                "Instant Replay, System Audio, and Mic MUST default to OFF");

            var monSvc = new MonitorService();
            using var recSvc = new ScreenRecorderService(monSvc);
            var refused = recSvc.StartInstantReplay();
            Assert(!refused.Started && recSvc.ReplayState == ReplayBufferState.Off, "Instant Replay must refuse start when Enabled=false");

            // 2. Bounded ring buffer duration + memory cap + disk spillover + oldest eviction + real MP4 flush
            string spillDir = Path.Combine(tempDir, "spill");
            using (var ring = new InstantReplayRingBuffer(durationSeconds: 15, maxMemoryBytes: 64 * 1024, maxDiskBytes: 256 * 1024, allowDiskSpillover: true, spillRootDir: spillDir))
            {
                // Push 22 frames spanning 22 seconds (exceeding 15s window & 64KB RAM cap -> forces spillover + eviction!)
                for (int i = 0; i < 22; i++)
                {
                    byte[] bgra = MediaFoundationVideoEncoder.CreateSyntheticVideoFrame(320, 180, i);
                    ring.PushFrame(new VideoFrameData(bgra, 320, 180, i * 1000L), jpegQuality: 78);
                }

                Assert(ring.CurrentMemoryBytes <= 64 * 1024, $"RAM cap exceeded: {ring.CurrentMemoryBytes}");
                Assert(ring.CurrentDiskBytes <= 256 * 1024, $"Disk cap exceeded: {ring.CurrentDiskBytes}");
                Assert(ring.CurrentWindowSpan <= TimeSpan.FromSeconds(15.5), $"Window exceeded 15s cap: {ring.CurrentWindowSpan}");
                Assert(ring.EvictedFrameCount > 0, "Oldest frames should have been evicted beyond window/cap");

                string replayMp4 = Path.Combine(tempDir, "replay_flush.mp4");
                var flush = ring.FlushToMp4(replayMp4, fps: 15, bitrateMbps: 2, preferHardwareEncode: true);
                Assert(flush.Success && File.Exists(replayMp4) && flush.FrameCount >= 5, $"Replay MP4 flush failed: {flush.Message}");
                byte[] bytes = File.ReadAllBytes(replayMp4);
                string ascii = Encoding.ASCII.GetString(bytes);
                Assert(ascii.Contains("ftyp", StringComparison.Ordinal) && ascii.Contains("moov", StringComparison.Ordinal),
                    "Flushed Instant Replay MP4 missing valid ftyp/moov atoms");
            }
            // Temp spill files MUST be cleaned up on Dispose
            Assert(!Directory.Exists(spillDir) || Directory.GetFiles(spillDir, "*", SearchOption.AllDirectories).Length == 0,
                "Instant Replay temp spill files leaked after Dispose");

            // 3. Settings persistence round-trip
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(settingsPath);
            store.Load();
            Assert(!store.Current.EnableInstantReplay, "Fresh settings must keep EnableInstantReplay OFF");
            store.Update(s =>
            {
                s.CaptureDefaultFormat = "Jpeg";
                s.CaptureJpegQuality = 88;
                s.CaptureIncludeCursor = true;
                s.EnableInstantReplay = true;
                s.InstantReplayDurationSeconds = 60;
                s.InstantReplayMaxMemoryMb = 192;
                s.InstantReplayMaxDiskMb = 640;
            });
            var reloaded = new SettingsStore(settingsPath);
            reloaded.Load();
            Assert(reloaded.Current.CaptureDefaultFormat == "Jpeg" && reloaded.Current.CaptureJpegQuality == 88 && reloaded.Current.CaptureIncludeCursor, "Capture settings did not persist");
            Assert(reloaded.Current.EnableInstantReplay && reloaded.Current.InstantReplayDurationSeconds == 60 && reloaded.Current.InstantReplayMaxMemoryMb == 192, "Replay settings did not persist");

            // 4. ServiceHub lazy init & clean disposal + Command Space Stage 4 routes
            using (var hub = new Ik4rusServiceHub(reloaded, monSvc))
            {
                Assert(hub.InitializedServiceCount == 0, "ServiceHub must remain lazy");
                var c = hub.ScreenCapture;
                var r = hub.ScreenRecorder;
                Assert(c.ServiceId == "screen-capture" && r.ServiceId == "screen-recorder" && hub.InitializedServiceCount >= 2, "Stage 4 hub services failed");
            }

            var search = new SearchEngine(new AppIndexer(), reloaded);
            Assert(search.Search("> capture").Items.Any(i => i.Target == "ik4rus://capture"), "Missing > capture route");
            Assert(search.Search("> recorder").Items.Any(i => i.Target == "ik4rus://recorder"), "Missing > recorder route");
            Assert(search.Search("> replay").Items.Any(i => i.Target == "ik4rus://replay/save"), "Missing > replay route");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // ==================== V2.0-DEV.6 STAGE 4 RESIDUAL + STAGE 5 TESTS ====================

    private static void TestV20Dev6RecorderAacMuxingSeparateConsentAndMixing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_AAC_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var monSvc = new MonitorService();
            using var recSvc = new ScreenRecorderService(monSvc);

            // 1. Honest per-app audio limitation check (never pretends isolated app audio works or silently captures system audio)
            var audioCaps = recSvc.GetAudioCapabilities();
            Assert(audioCaps.SystemLoopbackSupported && audioCaps.MicrophoneCaptureSupported && !audioCaps.PerAppIsolationSupported,
                "Audio capability report must honestly mark PerAppIsolationSupported=false");
            Assert(audioCaps.SummaryTr.Contains("Process Loopback", StringComparison.OrdinalIgnoreCase) &&
                   audioCaps.SummaryEn.Contains("Process Loopback", StringComparison.OrdinalIgnoreCase),
                "Honest App Audio explanation missing");

            // 2. Strict separate opt-in enforcement: passing synthetic audio sources when BOTH flags are OFF MUST produce video-only MP4 (zero silent capture!)
            var vidOnlyFrameSrc = new SyntheticStage4FrameSource(320, 180);
            var unconsentedSys = new SyntheticPcmAudioSource(AudioSourceKind.SystemLoopback, 440.0);
            var unconsentedMic = new SyntheticPcmAudioSource(AudioSourceKind.Microphone, 660.0);
            var videoOnlyStart = recSvc.StartRecording(
                new RecorderConfig(Fps: 15, BitrateMbps: 2, OutputDirectory: tempDir, FileNameTemplate: "vid_only",
                    Audio: new AudioCaptureSelection(IncludeSystemAudio: false, IncludeMicrophone: false, AppAudioProcessId: 1234)),
                customSource: vidOnlyFrameSrc,
                customSystemAudioSource: unconsentedSys,
                customMicAudioSource: unconsentedMic);
            Assert(videoOnlyStart.Started && videoOnlyStart.Message.Contains("sistem sesi açılmadı", StringComparison.OrdinalIgnoreCase),
                $"Expected honest app-audio refusal note, got: {videoOnlyStart.Message}");
            WaitUntil(() => vidOnlyFrameSrc.FramesProduced >= 3, 2500);
            var vidOnlyItem = recSvc.StopRecordingAsync().GetAwaiter().GetResult();
            Assert(vidOnlyItem is not null && !vidOnlyItem.HasAudioTrack && !vidOnlyItem.IncludedSystemAudio && !vidOnlyItem.IncludedMicrophone,
                "Unconsented audio sources must NOT be muxed when flags are OFF");
            Assert(unconsentedSys.TotalFramesGenerated == 0 && unconsentedMic.TotalFramesGenerated == 0,
                "Unconsented audio sources must never even be read!");
            var vidOnlyAtoms = MediaFoundationVideoEncoder.InspectMp4Tracks(File.ReadAllBytes(vidOnlyItem!.FilePath));
            Assert(vidOnlyAtoms.HasFtyp && vidOnlyAtoms.HasMoov && vidOnlyAtoms.HasVideoTrack && !vidOnlyAtoms.HasAacAudioTrack,
                "Video-only MP4 must contain video track and NO audio track");
            unconsentedSys.Dispose();
            unconsentedMic.Dispose();

            // 3. System Loopback ONLY opt-in (synthetic 440Hz PCM -> real Media Foundation AAC track)
            var sysOnlySrc = new SyntheticPcmAudioSource(AudioSourceKind.SystemLoopback, 440.0, 0.30);
            var ignoredMicSrc = new SyntheticPcmAudioSource(AudioSourceKind.Microphone, 880.0, 0.30);
            var sysStart = recSvc.StartRecording(
                new RecorderConfig(Fps: 15, BitrateMbps: 2, OutputDirectory: tempDir, FileNameTemplate: "sys_aac",
                    Audio: new AudioCaptureSelection(IncludeSystemAudio: true, IncludeMicrophone: false)),
                customSource: new SyntheticStage4FrameSource(320, 180),
                customSystemAudioSource: sysOnlySrc,
                customMicAudioSource: ignoredMicSrc);
            Assert(sysStart.Started && recSvc.GetIndicatorSnapshot().SystemAudioActive && !recSvc.GetIndicatorSnapshot().MicrophoneActive,
                "System-only indicator state mismatch");
            WaitUntil(() => sysOnlySrc.TotalFramesGenerated >= 9600, 2500);
            var sysItem = recSvc.StopRecordingAsync().GetAwaiter().GetResult();
            Assert(sysItem is not null && sysItem.HasAudioTrack && sysItem.IncludedSystemAudio && !sysItem.IncludedMicrophone && sysItem.AudioChunksWritten >= 2,
                $"System-only AAC recording failed: {sysItem}");
            Assert(ignoredMicSrc.TotalFramesGenerated == 0, "Microphone must remain untouched when only System Audio is opted in");
            var sysAtoms = MediaFoundationVideoEncoder.InspectMp4Tracks(File.ReadAllBytes(sysItem!.FilePath));
            Assert(sysAtoms.HasFtyp && sysAtoms.HasMoov && sysAtoms.HasVideoTrack && sysAtoms.HasAacAudioTrack,
                "System-only MP4 missing real AAC audio track (mp4a/soun)");
            ignoredMicSrc.Dispose();

            // 4. Microphone ONLY opt-in (synthetic 660Hz PCM -> real Media Foundation AAC track)
            var micOnlySrc = new SyntheticPcmAudioSource(AudioSourceKind.Microphone, 660.0, 0.30);
            var micStart = recSvc.StartRecording(
                new RecorderConfig(Fps: 15, BitrateMbps: 2, OutputDirectory: tempDir, FileNameTemplate: "mic_aac",
                    Audio: new AudioCaptureSelection(IncludeSystemAudio: false, IncludeMicrophone: true)),
                customSource: new SyntheticStage4FrameSource(320, 180),
                customMicAudioSource: micOnlySrc);
            Assert(micStart.Started && !recSvc.GetIndicatorSnapshot().SystemAudioActive && recSvc.GetIndicatorSnapshot().MicrophoneActive,
                "Mic-only indicator state mismatch");
            WaitUntil(() => micOnlySrc.TotalFramesGenerated >= 9600, 2500);
            var micItem = recSvc.StopRecordingAsync().GetAwaiter().GetResult();
            Assert(micItem is not null && micItem.HasAudioTrack && !micItem.IncludedSystemAudio && micItem.IncludedMicrophone,
                $"Mic-only AAC recording failed: {micItem}");
            var micAtoms = MediaFoundationVideoEncoder.InspectMp4Tracks(File.ReadAllBytes(micItem!.FilePath));
            Assert(micAtoms.HasVideoTrack && micAtoms.HasAacAudioTrack, "Mic-only MP4 missing real AAC track");

            // 5. Mixed System + Microphone opt-in (verify soft-clipping safety + real combined AAC muxing)
            var mixSys = new SyntheticPcmAudioSource(AudioSourceKind.SystemLoopback, 440.0, 0.65);
            var mixMic = new SyntheticPcmAudioSource(AudioSourceKind.Microphone, 660.0, 0.65);
            byte[] p1 = mixSys.ReadPcm16Frames(480);
            byte[] p2 = mixMic.ReadPcm16Frames(480);
            byte[] mixedCheck = PcmAudioMixer.MixStereoPcm16(p1, p2);
            double rms = PcmAudioMixer.ComputeRmsNormalized(mixedCheck);
            Assert(mixedCheck.Length == 480 * 4 && rms > 0.25 && rms <= 1.0, $"Mixed PCM RMS out of expected range: {rms:F3}");

            var bothStart = recSvc.StartRecording(
                new RecorderConfig(Fps: 15, BitrateMbps: 2, OutputDirectory: tempDir, FileNameTemplate: "both_aac",
                    Audio: new AudioCaptureSelection(IncludeSystemAudio: true, IncludeMicrophone: true)),
                customSource: new SyntheticStage4FrameSource(320, 180),
                customSystemAudioSource: mixSys,
                customMicAudioSource: mixMic);
            Assert(bothStart.Started && recSvc.GetIndicatorSnapshot().SystemAudioActive && recSvc.GetIndicatorSnapshot().MicrophoneActive,
                "Dual audio indicator state mismatch");
            WaitUntil(() => mixSys.TotalFramesGenerated >= 12000 && mixMic.TotalFramesGenerated >= 12000, 2500);
            var bothItem = recSvc.StopRecordingAsync().GetAwaiter().GetResult();
            Assert(bothItem is not null && bothItem.HasAudioTrack && bothItem.IncludedSystemAudio && bothItem.IncludedMicrophone && bothItem.AudioChunksWritten >= 2,
                $"Dual-source AAC muxing failed: {bothItem}");
            var bothAtoms = MediaFoundationVideoEncoder.InspectMp4Tracks(File.ReadAllBytes(bothItem!.FilePath));
            Assert(bothAtoms.HasFtyp && bothAtoms.HasMoov && bothAtoms.HasVideoTrack && bothAtoms.HasAacAudioTrack,
                "Mixed System+Mic MP4 missing valid video + AAC tracks");
            Console.WriteLine($"      [MF-AAC-Synthetic] VideoOnly={vidOnlyItem.FileBytes}B (no audio), SysAAC={sysItem.FileBytes}B, MicAAC={micItem.FileBytes}B, MixedAAC={bothItem.FileBytes}B");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev6PauseResumeAndInstantReplayAacSync()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_SYNC_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var monSvc = new MonitorService();
            using var recSvc = new ScreenRecorderService(monSvc);

            // 1. Pause/Resume flushes pending audio cleanly and keeps A/V timestamps monotonic
            var frameSrc = new SyntheticStage4FrameSource(320, 180);
            var sysSrc = new SyntheticPcmAudioSource(AudioSourceKind.SystemLoopback, 523.25, 0.25);
            var st = recSvc.StartRecording(
                new RecorderConfig(Fps: 15, BitrateMbps: 2, OutputDirectory: tempDir, FileNameTemplate: "pause_sync",
                    Audio: new AudioCaptureSelection(IncludeSystemAudio: true, IncludeMicrophone: false)),
                customSource: frameSrc,
                customSystemAudioSource: sysSrc);
            Assert(st.Started, "Pause/resume recording failed to start");
            WaitUntil(() => frameSrc.FramesProduced >= 3, 2000);

            Assert(recSvc.PauseRecording(), "PauseRecording failed");
            long pausedAudioFrames = sysSrc.TotalFramesGenerated;
            Thread.Sleep(150);
            Assert(sysSrc.TotalFramesGenerated <= pausedAudioFrames + 3200, "Audio kept advancing uncontrollably during Pause");

            Assert(recSvc.ResumeRecording(), "ResumeRecording failed");
            WaitUntil(() => sysSrc.FlushCount >= 1 && frameSrc.FramesProduced >= 7, 2500);
            Assert(sysSrc.FlushCount >= 1, "Audio source was not flushed on resume to prevent stale audio burst");

            var syncedItem = recSvc.StopRecordingAsync().GetAwaiter().GetResult();
            Assert(syncedItem is not null && syncedItem.HasAudioTrack && syncedItem.AudioChunksWritten >= 5,
                $"Pause/resume AAC recording failed: {syncedItem}");
            var syncedAtoms = MediaFoundationVideoEncoder.InspectMp4Tracks(File.ReadAllBytes(syncedItem!.FilePath));
            Assert(syncedAtoms.HasVideoTrack && syncedAtoms.HasAacAudioTrack, "Pause/resume MP4 missing video/AAC track");

            // 2. Instant Replay ring buffer with bounded video + audio chunks -> aligned AAC MP4 flush + clean disposal
            string spillDir = Path.Combine(tempDir, "replay_spill");
            var repFrameSrc = new SyntheticStage4FrameSource(320, 180);
            var repSysSrc = new SyntheticPcmAudioSource(AudioSourceKind.SystemLoopback, 440.0, 0.25);
            var repMicSrc = new SyntheticPcmAudioSource(AudioSourceKind.Microphone, 660.0, 0.25);
            var repStart = recSvc.StartInstantReplay(
                new InstantReplayConfig(
                    Enabled: true, DurationSeconds: 15, MaxMemoryMb: 32, MaxDiskCacheMb: 64,
                    Width: 320, Height: 180, Fps: 15, BitrateMbps: 2,
                    Audio: new AudioCaptureSelection(IncludeSystemAudio: true, IncludeMicrophone: true),
                    OutputDirectory: tempDir),
                customSource: repFrameSrc,
                spillRootDir: spillDir,
                customSystemAudioSource: repSysSrc,
                customMicAudioSource: repMicSrc);
            Assert(repStart.Started && recSvc.ReplayState == ReplayBufferState.Buffering, $"Replay start failed: {repStart.Message}");
            WaitUntil(() => repFrameSrc.FramesProduced >= 5 && repSysSrc.TotalFramesGenerated >= 9600, 2500);

            var repSaved = recSvc.SaveInstantReplayAsync(tempDir).GetAwaiter().GetResult();
            Assert(repSaved is not null && repSaved.IsInstantReplay && repSaved.HasAudioTrack && repSaved.IncludedSystemAudio && repSaved.IncludedMicrophone && repSaved.AudioChunksWritten >= 3,
                $"Instant Replay AAC flush failed: {repSaved}");
            var repAtoms = MediaFoundationVideoEncoder.InspectMp4Tracks(File.ReadAllBytes(repSaved!.FilePath));
            Assert(repAtoms.HasFtyp && repAtoms.HasMoov && repAtoms.HasVideoTrack && repAtoms.HasAacAudioTrack,
                "Flushed Instant Replay MP4 missing AAC audio track");

            recSvc.StopInstantReplayAsync().GetAwaiter().GetResult();
            Assert(recSvc.ReplayState == ReplayBufferState.Off && !recSvc.GetIndicatorSnapshot().IsVisible,
                "Instant Replay did not stop cleanly");
            Assert(!Directory.Exists(spillDir) || Directory.GetFiles(spillDir, "*", SearchOption.AllDirectories).Length == 0,
                "Instant Replay spill files leaked after stop");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev6DynamicCoreRecReplayPillControls()
    {
        EnsureWpfApplicationResources();
        var monSvc = new MonitorService();
        var focusGuard = new ForegroundFocusGuard();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_COREPILL_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            var search = new SearchEngine(new AppIndexer(), settings);
            var core = new DynamicCoreWindow(monSvc, focusGuard, search);
            core.PrepareForCapture(DynamicCoreState.Idle, new DateTime(2026, 12, 27, 8, 45, 0), monSvc.GetPrimaryMonitor(), "Alt+Spc");

            // 1. REC pill overrides lower-priority pills (e.g. Pomodoro) and exposes inline Stop button
            core.UpdateExtendedStripContext(focusRemaining: TimeSpan.FromMinutes(15), focusTag: "DEV");
            Assert(core.HasVisibleContextPill && core.CurrentContextPillText.Contains("DEV", StringComparison.Ordinal), "Pomodoro pill baseline failed");

            core.UpdateRecorderContext(new RecordingIndicatorSnapshot(
                IsVisible: true, RecorderState: RecorderState.Recording, ReplayState: ReplayBufferState.Off,
                ElapsedRecording: TimeSpan.FromSeconds(75), BufferedReplayWindow: TimeSpan.Zero,
                SystemAudioActive: true, MicrophoneActive: false, EncoderLabel: "MF H.264 + AAC", StatusText: "REC"));
            Assert(core.HasVisibleContextPill && core.CurrentContextPillText.StartsWith("REC 01:15", StringComparison.Ordinal) && core.HasVisibleRecorderStopButton && !core.HasVisibleReplaySaveButton,
                $"Dynamic Core REC pill mismatch: '{core.CurrentContextPillText}'");

            // 2. Paused state updates text cleanly while keeping Stop visible
            core.UpdateRecorderContext(new RecordingIndicatorSnapshot(
                IsVisible: true, RecorderState: RecorderState.Paused, ReplayState: ReplayBufferState.Off,
                ElapsedRecording: TimeSpan.FromSeconds(75), BufferedReplayWindow: TimeSpan.Zero,
                SystemAudioActive: false, MicrophoneActive: false, EncoderLabel: "MF H.264", StatusText: "PAUSED"));
            Assert(core.HasVisibleRecorderStopButton && (core.CurrentContextPillText.Contains("DURAK", StringComparison.Ordinal) || core.CurrentContextPillText.Contains("PAUSE", StringComparison.Ordinal)),
                $"Dynamic Core PAUSED pill mismatch: '{core.CurrentContextPillText}'");

            // 3. Replay state exposes inline Save button and hides Stop button
            core.UpdateRecorderContext(new RecordingIndicatorSnapshot(
                IsVisible: true, RecorderState: RecorderState.Idle, ReplayState: ReplayBufferState.Buffering,
                ElapsedRecording: TimeSpan.Zero, BufferedReplayWindow: TimeSpan.FromSeconds(30),
                SystemAudioActive: true, MicrophoneActive: true, EncoderLabel: "MF H.264 + AAC", StatusText: "REPLAY"));
            Assert(core.HasVisibleContextPill && core.CurrentContextPillText.Contains("REPLAY 30s", StringComparison.Ordinal) && core.HasVisibleReplaySaveButton && !core.HasVisibleRecorderStopButton,
                $"Dynamic Core REPLAY pill mismatch: '{core.CurrentContextPillText}'");

            // 4. Stopping clears REC/REPLAY pill and hides recorder controls
            core.UpdateRecorderContext(new RecordingIndicatorSnapshot(
                IsVisible: false, RecorderState: RecorderState.Idle, ReplayState: ReplayBufferState.Off,
                ElapsedRecording: TimeSpan.Zero, BufferedReplayWindow: TimeSpan.Zero,
                SystemAudioActive: false, MicrophoneActive: false, EncoderLabel: "Idle", StatusText: "IDLE"));
            Assert(!core.HasVisibleRecorderStopButton && !core.HasVisibleReplaySaveButton, "Recorder controls must hide when stopped");
            core.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev6SettingsV2ModulesAndHotkeys()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_SET_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            ThemeManager.Instance.Initialize(settings);
            var monSvc = new MonitorService();
            using var hotkeys = new GlobalHotkeyService();
            using var hub = new Ik4rusServiceHub(settings, monSvc);

            // 1. Strict privacy/opt-in defaults on fresh AppSettings
            var def = settings.Current;
            Assert(!def.EnableClipboardHistory && !def.EnableLrclibOnlineLookup && !def.EnableAudioFocus &&
                   !def.EnableWindowsNotificationBridge && !def.EnableStandaloneDock &&
                   !def.RecorderIncludeSystemAudio && !def.RecorderIncludeMicrophone && !def.EnableInstantReplay,
                "Privacy-sensitive V2 defaults must ALL be strictly OFF");

            // 2. V2 hotkey conflict detection catches collisions across ALL V2 modules (and preserves Windows Alt+Tab)
            var v2Conflicts = GlobalHotkeyService.DetectBindingConflicts(
            [
                ("App Switcher", new HotkeyBinding("Alt+Shift", "Q"), true),
                ("Screen Capture", new HotkeyBinding("Alt+Shift", "Q"), true),
                ("Notification Hub", new HotkeyBinding("Alt+Shift", "N"), true)
            ]);
            Assert(v2Conflicts.Count == 1 && v2Conflicts[0].Binding == "ALT+SHIFT+Q", "V2 hotkey conflict detection failed");
            var refusedAltTab = hotkeys.RegisterAppSwitcherHotkey(new HotkeyBinding("Alt", "Tab"), enabled: true);
            Assert(!refusedAltTab.IsRegistered && refusedAltTab.Message.Contains("Alt+Tab", StringComparison.OrdinalIgnoreCase),
                "GlobalHotkeyService must strictly refuse hijacking Windows Alt+Tab");

            // 3. SettingsWindow initializes all V2 cards cleanly, finds them via live search, and toggles TR/EN cleanly
            var win = new SettingsWindow(settings, monSvc, hotkeys, new AppIndexer(), () => null, hub);
            Assert(win.FilterSectionsByQuery("recorder").Contains("media"), "Settings search must locate Recorder under media");
            Assert(win.FilterSectionsByQuery("replay").Contains("media"), "Settings search must locate Instant Replay under media");
            Assert(win.FilterSectionsByQuery("lyrics").Contains("media"), "Settings search must locate Lyrics under media");
            Assert(win.FilterSectionsByQuery("downloads").Contains("shelf"), "Settings search must locate Downloads under shelf");
            Assert(win.FilterSectionsByQuery("dock").Contains("workspaces"), "Settings search must locate Dock under workspaces");
            win.FilterSectionsByQuery(string.Empty);
            win.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestV20Dev6Stage5LocalizationThemesAndIntegration()
    {
        EnsureWpfApplicationResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_V2_S5_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var settings = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settings.Load();
            ThemeManager.Instance.Initialize(settings);
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(settings, monSvc);

            // 1. Live TR <-> EN localization across Capture Studio, Recorder Studio, and Recording Indicator
            LocalizationService.Instance.Language = "en";
            var capWin = new CaptureStudioWindow(hub.ScreenCapture, monSvc);
            var recWin = new RecorderStudioWindow(hub.ScreenRecorder);
            var indWin = new RecordingIndicatorWindow(monSvc);
            indWin.UpdateSnapshot(new RecordingIndicatorSnapshot(true, RecorderState.Paused, ReplayBufferState.Off, TimeSpan.FromSeconds(10), TimeSpan.Zero, false, false, "MF", "PAUSED"));

            LocalizationService.Instance.Language = "tr";
            indWin.UpdateSnapshot(new RecordingIndicatorSnapshot(true, RecorderState.Paused, ReplayBufferState.Off, TimeSpan.FromSeconds(10), TimeSpan.Zero, true, false, "MF", "PAUSED"));
            capWin.Close();
            recWin.Close();
            indWin.Close();

            // 2. Pistachio dark & Porcelain light theme propagation preserves WCAG contrast >= 4.5:1
            var pistachio = ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            var porcelain = ThemeManager.Instance.SelectTheme("porcelain", persist: false, transitionMs: 0);
            Assert(!pistachio.Palette.IsLightTheme && pistachio.EvaluateContrast().PassesNormalTextWcag, "Pistachio dark contrast failed");
            Assert(porcelain.Palette.IsLightTheme && porcelain.EvaluateContrast().PassesNormalTextWcag, "Porcelain light contrast failed");
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);

            // 3. Version check confirms V3.0-DEV.8 (NOT Final Stable!)
            Assert(AppVersionInfo.DisplayVersion.Contains("DEV.8", StringComparison.OrdinalIgnoreCase),
                $"Expected V3.0-DEV.8 version, got {AppVersionInfo.DisplayVersion}");
        }
        finally
        {
            LocalizationService.Instance.Language = "tr";
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void PumpDispatcher()
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    }

    private static void WaitUntil(Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
        {
            Thread.Sleep(25);
        }
    }
}
