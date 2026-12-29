using System.IO;
using System.Windows;
using System.Windows.Threading;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core;
using IK4RUS.Desktop.Core.Ambient;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.Automation;
using IK4RUS.Desktop.Core.Capture;
using IK4RUS.Desktop.Core.Clipboard;
using IK4RUS.Desktop.Core.Corners;
using IK4RUS.Desktop.Core.Gaming;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.Core.AppDock;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Input;
using IK4RUS.Desktop.Core.Lifecycle;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Notifications;
using IK4RUS.Desktop.Core.Onboarding;
using IK4RUS.Desktop.Core.Pip;
using IK4RUS.Desktop.Core.QuickPreview;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Recorder;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Shelf;
using IK4RUS.Desktop.Core.SystemInfo;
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
using IK4RUS.Desktop.Shell.Spotlight;
using IK4RUS.Desktop.Shell.DesktopCanvas;
using IK4RUS.Desktop.Shell.Diagnostics;
using IK4RUS.Desktop.Shell.AppDock;
using IK4RUS.Desktop.Shell.Downloads;
using IK4RUS.Desktop.Shell.DynamicCore;
using IK4RUS.Desktop.Shell.Lyrics;
using IK4RUS.Desktop.Shell.Notifications;
using IK4RUS.Desktop.Shell.Onboarding;
using IK4RUS.Desktop.Shell.Performance;
using IK4RUS.Desktop.Shell.Pip;
using IK4RUS.Desktop.Shell.QuickPreview;
using IK4RUS.Desktop.Shell.QuickWheel;
using IK4RUS.Desktop.Shell.Recorder;
using IK4RUS.Desktop.Shell.SettingsUi;
using IK4RUS.Desktop.Shell.Shelf;
using IK4RUS.Desktop.Shell.Switcher;
using IK4RUS.Desktop.Shell.Tray;
using IK4RUS.Desktop.Shell.Wallpaper;
using IK4RUS.Desktop.Shell.Windows;
using IK4RUS.Desktop.Shell.Workspaces;

namespace IK4RUS.Desktop;

public partial class App : System.Windows.Application
{
    public static Version CurrentVersion => AppVersionInfo.CurrentVersion;

    private SettingsStore? _settingsStore;
    private MonitorService? _monitorService;
    private Ik4rusServiceHub? _serviceHub;
    private ForegroundFocusGuard? _focusGuard;

    public Ik4rusServiceHub? Services => _serviceHub;
    private GlobalHotkeyService? _hotkeyService;
    private AppIndexer? _appIndexer;
    private SearchEngine? _searchEngine;
    private IDisposable? _dynamicCoreMediaSub;
    private IDisposable? _dynamicCoreSpectrumSub;
    private IDisposable? _dynamicCoreLyricsSub;
    private DispatcherTimer? _coreLyricsTickTimer;
    private WindowsAudioControlService? _audioControlService;
    private SystemMonitorService? _systemMonitorService;
    private TrayIconService? _trayService;
    private DynamicCoreWindow? _dynamicCoreWindow;

    // Lazy-initialized secondary Shell windows (keeps idle RAM & D3D surface footprint low)
    private CommandSpaceWindow? _commandSpaceWindow;
    private ControlCenterWindow? _controlCenterWindow;
    private SystemMonitorView? _systemMonitorView;
    private SettingsWindow? _settingsWindow;
    private ShelfService? _shelfService;
    private ShelfWindow? _shelfWindow;
    private ShelfEdgeDragMonitor? _shelfEdgeDragMonitor;
    private ClipboardService? _clipboardService;
    private ClipboardWindow? _clipboardWindow;
    private ExplorerQuickPreviewMonitor? _quickPreviewMonitor;
    private QuickPreviewWindow? _quickPreviewWindow;
    private WorkspaceService? _workspaceService;
    private WorkspacesWindow? _workspacesWindow;
    private DesktopCanvasManager? _desktopCanvasManager;
    private LyricsOverlayWindow? _lyricsOverlayWindow;
    private DownloadsWindow? _downloadsWindow;
    private NotificationHubWindow? _notificationHubWindow;
    private AppSwitcherWindow? _appSwitcherWindow;
    private StandaloneDockWindow? _standaloneDockWindow;
    private readonly Dictionary<string, UniversalPipWindow> _pipWindows = new(StringComparer.OrdinalIgnoreCase);
    private CaptureStudioWindow? _captureStudioWindow;
    private RecorderStudioWindow? _recorderStudioWindow;
    private RecordingIndicatorWindow? _recordingIndicatorWindow;
    private WallpaperHostManager? _wallpaperHostManager;
    private WindowsIntegrationCoordinator? _windowsIntegration;
    private SingleInstanceGuard? _singleInstanceGuard;

    // V3.0-DEV.2 Shared opt-in pointer suite (ZERO hooks or overlays created while all 4 modules are OFF)
    private SharedPointerCoordinator? _pointerCoordinator;
    private QuickWheelOverlayWindow? _quickWheelOverlayWindow;
    private SpotlightCursorOverlayWindow? _spotlightCursorOverlayWindow;

    // V3.0-DEV.8 Event-driven runtime global hotkey suppression coordinator (releases own Win32 hotkeys on focus/gaming change; zero polling/keyboard hook)
    private RuntimeShortcutSuppressionCoordinator? _shortcutSuppressionCoordinator;

    // V3.0-DEV.3 Opt-in Gaming Mode foreground monitor & Ambient Lighting low-rate sampler timer (ZERO timers while OFF)
    private DispatcherTimer? _gamingModeMonitorTimer;
    private Win32GamingForegroundProbe? _gamingForegroundProbe;
    private DispatcherTimer? _ambientSampleTimer;
    private bool _gamingEventsWired;
    private bool _ambientEventsWired;

    // V3.0-DEV.4 Opt-in Window Peek overlay & hover dwell timer + Smart Folders event hook (ZERO timers/overlays while OFF)
    private WindowPeekOverlayWindow? _windowPeekOverlayWindow;
    private DispatcherTimer? _windowPeekHoverTimer;
    private bool _windowPeekEventsWired;
    private bool _smartFoldersEventsWired;

    // V3.0-DEV.5 Opt-in Automation Studio & Performance Overlay (ZERO timers/overlays/subscriptions while OFF)
    private PerformanceOverlayWindow? _performanceOverlayWindow;
    private bool _performanceOverlayEventsWired;
    private bool _automationAdapterWired;
    private bool _automationSharedEventsWired;
    private IDisposable? _automationMediaSub;
    private DispatcherTimer? _automationScheduleTimer;
    private DispatcherTimer? _automationForegroundTimer;
    private string _automationLastForegroundProc = string.Empty;
    private bool _automationLastMediaPlaying;
    private string _automationLastMinuteKey = string.Empty;
    private bool _topologyIntegrationWired;

    // Idle heavy-probe release timer (releases native ADL2/PDH handles after 60s of System Monitor inactivity)
    private DispatcherTimer? _sysMonIdleReleaseTimer;

    // Live visible-only 1 Hz Dynamic Core Extended Strip feed (zero work when hidden/non-Extended/Gaming)
    private DispatcherTimer? _extendedStripTimer;
    private IDisposable? _extendedStripTelemetrySub;
    private double? _latestStripCpu;
    private double? _latestStripGpu;

    // Lightweight 30s background timer for Calendar reminders & Time-of-Day Theme schedule
    private DispatcherTimer? _periodicScheduleTimer;
    private readonly HashSet<string> _firedCalendarReminders = new(StringComparer.OrdinalIgnoreCase);

    // Lightweight 5s runtime Smart Profile automatic trigger evaluator (zero process enumeration when no rules enabled)
    private DispatcherTimer? _profileTriggerTimer;
    private HashSet<string> _lastRunningProcessNames = new(StringComparer.OrdinalIgnoreCase);
    private int _lastTriggerMonitorCount = -1;

    // Coalesced visualizer frame dispatch (prevents Dispatcher queue backlog during rapid morphs)
    private SpectrumFrame? _pendingVizFrame;
    private int _vizDispatchQueued;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Diagnostic UI-only RenderTargetBitmap capture mode (never captures user's desktop)
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--capture", StringComparison.OrdinalIgnoreCase))
        {
            string outDir = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "captures");
            try
            {
                await CaptureRunner.RunCaptureAsync(outDir);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "capture_error.txt"), ex.ToString());
                Shutdown(1);
            }
            return;
        }

        // V1.0-RC2/Stable visual acceptance capture: all 18 upgraded widgets (dark Pistachio + light Porcelain) & all 16 themes
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--capture-widgets", StringComparison.OrdinalIgnoreCase))
        {
            string outDir = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "captures_widgets");
            try
            {
                await CaptureRunner.RunCaptureWidgetsAndThemesAsync(outDir);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "capture_widgets_error.txt"), ex.ToString());
                Shutdown(1);
            }
            return;
        }

        // V1.5 controlled dark/light UI polish review capture (Studio views + upgraded widgets + font propagation)
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--capture-v15-ui", StringComparison.OrdinalIgnoreCase))
        {
            string outDir = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "captures_v15_ui");
            try
            {
                await CaptureRunner.RunCaptureV15UiAsync(outDir);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "capture_v15_ui_error.txt"), ex.ToString());
                Shutdown(1);
            }
            return;
        }

        // V2.0 Stage 1 controlled synthetic dark/light UI preview capture (Clipboard Studio 2.0 + Multi File Shelf 2.0)
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--capture-v20-stage1-ui", StringComparison.OrdinalIgnoreCase))
        {
            string outDir = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "captures_v20_stage1_ui");
            try
            {
                await CaptureRunner.RunCaptureV20Stage1UiAsync(outDir);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "capture_v20_stage1_error.txt"), ex.ToString());
                Shutdown(1);
            }
            return;
        }

        // V2.0 Stage 2 controlled synthetic dark/light UI preview capture (Control Center Audio Focus + Per-Monitor DDC/CI + Notification Hub)
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--capture-v20-stage2-ui", StringComparison.OrdinalIgnoreCase))
        {
            string outDir = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "captures_v20_stage2_ui");
            try
            {
                await CaptureRunner.RunCaptureV20Stage2UiAsync(outDir);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "capture_v20_stage2_error.txt"), ex.ToString());
                Shutdown(1);
            }
            return;
        }

        // V2.0 Stage 3 controlled synthetic dark/light UI preview capture (App Switcher 2.0 + Standalone Dock + Universal PiP)
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--capture-v20-stage3-ui", StringComparison.OrdinalIgnoreCase))
        {
            string outDir = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "captures_v20_stage3_ui");
            try
            {
                await CaptureRunner.RunCaptureV20Stage3UiAsync(outDir);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "capture_v20_stage3_error.txt"), ex.ToString());
                Shutdown(1);
            }
            return;
        }

        // V2.0 Stage 4 controlled synthetic dark/light UI preview capture (Capture Studio + Recorder Studio + Recording Indicator)
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--capture-v20-stage4-ui", StringComparison.OrdinalIgnoreCase))
        {
            string outDir = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "captures_v20_stage4_ui");
            try
            {
                await CaptureRunner.RunCaptureV20Stage4UiAsync(outDir);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "capture_v20_stage4_error.txt"), ex.ToString());
                Shutdown(1);
            }
            return;
        }

        // V2.0 Stage 5 controlled synthetic dark/light UI preview capture (Dynamic Core REC/REPLAY pill + Recorder AAC + Settings V2 modules)
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--capture-v20-stage5-ui", StringComparison.OrdinalIgnoreCase))
        {
            string outDir = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "captures_v20_stage5_ui");
            try
            {
                await CaptureRunner.RunCaptureV20Stage5UiAsync(outDir);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "capture_v20_stage5_error.txt"), ex.ToString());
                Shutdown(1);
            }
            return;
        }

        // Isolated lifecycle + focus + single-instance verification using ONLY IK4RUS-owned windows
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--verify-lifecycle", StringComparison.OrdinalIgnoreCase))
        {
            string reportPath = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "lifecycle_verification.txt");
            int code = await LifecycleVerifier.RunAsync(reportPath);
            Shutdown(code);
            return;
        }

        // Stress & performance benchmark mode (500 toggles, 500 searches, 1000 Core transitions, frame pacing, memory breakdown, optional same-PID post-stress settle)
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--benchmark", StringComparison.OrdinalIgnoreCase))
        {
            string reportPath = e.Args.Length >= 2 && !e.Args[1].StartsWith("--", StringComparison.Ordinal)
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "benchmark_report.txt");
            int settleSeconds = ParseIntArg(e.Args, "--settle-seconds", maxVal: 600);
            string? settleReportPath = ParseStringArg(e.Args, "--settle-report");
            int code = await LifecycleVerifier.RunBenchmarkAsync(reportPath, settleSeconds, settleReportPath);
            Shutdown(code);
            return;
        }

        // Owner-authorized shortened Phase 19 real timed measurement (5 x 2m = 10 min actual measurements)
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--phase19-short-endurance", StringComparison.OrdinalIgnoreCase))
        {
            string reportPath = e.Args.Length >= 2 && !e.Args[1].StartsWith("--", StringComparison.Ordinal)
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "phase19_short_endurance.txt");
            int segSeconds = ParseIntArg(e.Args, "--segment-seconds", maxVal: 900);
            if (segSeconds <= 0) segSeconds = 120;
            int code = await Phase19EnduranceRunner.RunAsync(reportPath, segSeconds);
            Shutdown(code);
            return;
        }

        // Real animated WPF showcase video recorder (clean studio canvas, zero personal desktop/notifications/mic)
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--record-demo", StringComparison.OrdinalIgnoreCase))
        {
            string mp4Path = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "ik4rus_v035_demo.mp4");
            int code = await DemoVideoRecorder.RecordAsync(mp4Path);
            Shutdown(code);
            return;
        }

        // Dedicated 60 FPS Command Space full-screen blur open/close regression video + frame-by-frame inspector
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--record-blur-video", StringComparison.OrdinalIgnoreCase))
        {
            string mp4Path = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "ik4rus_v035_blur_60fps.mp4");
            string framesDir = e.Args.Length >= 3
                ? e.Args[2]
                : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(mp4Path)) ?? AppContext.BaseDirectory, "blur_frames");
            int code = await BlurRegressionRecorder.RecordAsync(mp4Path, framesDir);
            Shutdown(code);
            return;
        }

        // Gracefully close verified older IK4RUS Desktop versions (V0.1 / V0.1.5 / V0.2 / V0.2.5 / V0.3) before claiming mutex & hotkeys.
        // Strictly verified by executable path & product metadata; never force-kills or touches unrelated apps.
        var legacyReports = SingleInstanceGuard.ShutdownVerifiedOlderInstances(CurrentVersion, waitPerProcessMs: 3500);
        var stuckLegacy = legacyReports.Where(r => !r.ExitedCleanly).ToList();
        if (legacyReports.Count > 0)
        {
            await Task.Delay(220);
        }

        // Enforce version-independent single instance; secondary launch wakes existing Command Space
        // (or forwards --workspace-restore-prompt preview prompt ONLY) and exits cleanly
        bool hasWorkspaceRestorePromptArg = WorkspaceMemoryStartupCoordinator.HasStartupRestorePromptArgument(e.Args);
        _singleInstanceGuard = new SingleInstanceGuard();
        if (!_singleInstanceGuard.IsPrimaryInstance)
        {
            if (hasWorkspaceRestorePromptArg)
                _singleInstanceGuard.NotifyExistingInstanceForWorkspaceRestorePrompt();
            else
                _singleInstanceGuard.NotifyExistingInstance();
            _singleInstanceGuard.Dispose();
            Shutdown(0);
            return;
        }

        _singleInstanceGuard.SecondaryLaunchReceived += () =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                var cmd = EnsureCommandSpaceWindow();
                if (!cmd.IsCommandSpaceOpen)
                    cmd.OpenOverlay();
                else
                    cmd.Activate();
            });
        };
        _singleInstanceGuard.WorkspaceRestorePromptReceived += () =>
        {
            Dispatcher.BeginInvoke(HandleWorkspaceRestorePromptInvocation);
        };
        _singleInstanceGuard.GracefulShutdownRequested += () => Dispatcher.BeginInvoke(ShutdownCleanly);
        _singleInstanceGuard.StartListening();

        // Initialize lightweight core services
        _settingsStore = new SettingsStore();
        _settingsStore.Load();

        LocalizationService.Instance.Language = _settingsStore.Current.Language;
        ThemeManager.Instance.Initialize(_settingsStore);
        MotionEngine.UserReduceMotion = _settingsStore.Current.ReduceMotion;
        MotionEngine.AnimationSpeedScale = ThemeEngine.ResolveAnimationSpeedScale(_settingsStore.Current.AnimationSpeed);

        _monitorService = new MonitorService();
        _audioControlService = new WindowsAudioControlService();
        // Production live startup & launcher adapters are strictly opt-in and perform zero registry/process mutations
        // until an explicit user toggle or one-time per-app confirmed restore action.
        _serviceHub = new Ik4rusServiceHub(
            _settingsStore,
            _monitorService,
            _audioControlService,
            workspaceStartupAdapter: new Win32WorkspaceStartupAdapter(),
            workspaceLauncher: new Win32SafeWorkspaceLauncher(),
            useLiveWin32WorkspaceLayoutBackend: true);
        _focusGuard = new ForegroundFocusGuard();
        _hotkeyService = new GlobalHotkeyService();
        _appIndexer = new AppIndexer();
        _searchEngine = new SearchEngine(_appIndexer, _settingsStore);
        _searchEngine.InternalCommandRouter = RouteInternalCommand;
        _searchEngine.ClipboardHistoryProvider = () => _clipboardService is not null && _settingsStore.Current.EnableClipboardHistory
            ? _clipboardService.Items
                .Where(c => !string.IsNullOrWhiteSpace(c.PlainTextRepresentation))
                .Select(c => (c.Id, c.PlainTextRepresentation, c.IsPinned)).ToList()
            : [];
        _searchEngine.ShelfListProvider = () =>
        {
            if (_shelfService is null)
            {
                string defaultName = LocalizationService.Instance.IsTurkish ? "Hızlı Raf" : "Quick Shelf";
                return [(ShelfService.DefaultShelfId, defaultName, false, 0, true)];
            }
            return _shelfService.Shelves
                .Select(sh => (sh.Id, sh.Name, sh.IsPinnedShelf, sh.Count, sh.IsActive))
                .ToList();
        };
        _searchEngine.TasksSearchProvider = () => _serviceHub.Tasks.Query(hideCompleted: false)
            .Select(t => (t.Id, t.Title, t.IsCompleted, t.Priority.ToString())).ToList();
        _searchEngine.NotesSearchProvider = () => _serviceHub.StickyNotes.GetAllNotes()
            .Select(n => (n.Id, n.Title, n.MarkdownBody)).ToList();

        // Background Start Menu indexing (only metadata; icons extracted lazily on demand)
        _ = _appIndexer.IndexAsync();

        // Only Dynamic Core is created eagerly at startup; Command Space, Control Center, System Monitor,
        // Settings, and WASAPI Loopback are lazily created on first use to keep idle RAM lean.
        _dynamicCoreWindow = new DynamicCoreWindow(_monitorService, _focusGuard, _searchEngine);

        // Wire Dynamic Core navigation & commands
        _dynamicCoreWindow.OpenCommandSpaceRequested += ToggleCommandSpace;
        _dynamicCoreWindow.ToggleControlCenterRequested += ToggleControlCenter;
        _dynamicCoreWindow.NextMonitorRequested += CycleDynamicCoreMonitor;
        _dynamicCoreWindow.OpenSettingsRequested += () => OpenSettings();
        _dynamicCoreWindow.HideCoreRequested += ToggleDynamicCoreVisibility;
        _dynamicCoreWindow.ExitRequested += ShutdownCleanly;
        _dynamicCoreWindow.RecorderPauseResumeRequested += () =>
        {
            if (_serviceHub is null) return;
            var r = _serviceHub.ScreenRecorder;
            if (r.State == RecorderState.Recording) r.PauseRecording();
            else if (r.State == RecorderState.Paused) r.ResumeRecording();
        };
        _dynamicCoreWindow.RecorderStopRequested += () =>
        {
            if (_serviceHub is not null) _ = _serviceHub.ScreenRecorder.StopRecordingAsync();
        };
        _dynamicCoreWindow.ReplaySaveRequested += () => _ = SaveInstantReplayFromShortcutAsync();
        _dynamicCoreWindow.OpenRecorderRequested += OpenRecorderStudio;
        _serviceHub.ScreenRecorder.IndicatorStateChanged += OnRecorderIndicatorChanged;
        _dynamicCoreWindow.FloatingPositionChanged += (x, y) =>
        {
            _settingsStore?.Update(st =>
            {
                st.DynamicCoreFloatingLeftDip = x;
                st.DynamicCoreFloatingTopDip = y;
            });
        };
        _dynamicCoreWindow.DisplayModeCycled += mode =>
        {
            _settingsStore?.Update(st => st.DynamicCoreDisplayMode = mode.ToString());
            _dynamicCoreWindow.ShowOperationNotification($"Dynamic Core · {mode}");
            SyncExtendedStripContextFeed();
        };
        _serviceHub.Performance.PolicyChanged += policy =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _dynamicCoreWindow?.SetGamingProfileSuppressed(policy.IsGamingSuppressionActive);
                SyncExtendedStripContextFeed();
            });
        };
        _serviceHub.Notifications.NotificationPublished += item =>
        {
            Dispatcher.BeginInvoke(() => _dynamicCoreWindow?.ShowOperationNotification(item.Message, item.Kind, item.Priority));
        };
        _serviceHub.Profiles.ProfileChanged += (profile, _) =>
        {
            Dispatcher.BeginInvoke(() => ApplySmartProfile(profile));
        };
        _wallpaperHostManager = new WallpaperHostManager(_serviceHub.WallpaperStudio, _monitorService, _serviceHub.Weather);
        _dynamicCoreWindow.NotificationActionRequested += uri => RouteInternalCommand(uri);
        _dynamicCoreWindow.QuickControlInvoked += uri => RouteInternalCommand(uri);
        _dynamicCoreWindow.AmbientStopRequested += () => RouteInternalCommand("ik4rus://ambient/stop");
        RegisterDefaultDynamicCoreQuickControls();
        _windowsIntegration = new WindowsIntegrationCoordinator(_serviceHub);
        _windowsIntegration.AttachSystemEvents();
        _serviceHub.FocusOrchestrator.WorkspaceActivationCallback = wsId =>
        {
            RouteInternalCommand($"ik4rus://workspace/{wsId}");
        };
        _serviceHub.FocusOrchestrator.ConfigureDefaults(
            _settingsStore.Current.FocusDailyGoalMinutes,
            _settingsStore.Current.FocusShortBreakMinutes,
            _settingsStore.Current.FocusLongBreakMinutes,
            _settingsStore.Current.FocusSessionsBeforeLongBreak,
            _settingsStore.Current.FocusAutoTransition,
            _settingsStore.Current.FocusFilterNotifications,
            _settingsStore.Current.FocusRestorePriorProfile);
        _serviceHub.FocusOrchestrator.ReconcileOnStartup();

        // Wire Dynamic Core media transport actions -> single shared MediaSessionService (real Windows GSMTC)
        _dynamicCoreWindow.MediaPlayPauseRequested += () => _ = _serviceHub.Media.TogglePlayPauseAsync();
        _dynamicCoreWindow.MediaNextRequested += () => _ = _serviceHub.Media.NextTrackAsync();
        _dynamicCoreWindow.MediaPrevRequested += () => _ = _serviceHub.Media.PreviousTrackAsync();
        _dynamicCoreWindow.MediaSeekRequested += pos => _ = _serviceHub.Media.SeekAsync(pos);
        _dynamicCoreWindow.MediaSourceSelected += key =>
        {
            bool keepPinned = _serviceHub.Media.IsSourcePinned;
            _serviceHub.Media.SelectOrPinSource(key, pin: keepPinned);
            if (keepPinned)
                _settingsStore?.Update(st => st.DynamicCorePinnedMediaSource = _serviceHub.Media.PinnedSessionKey);
        };
        _dynamicCoreWindow.MediaPinToggleRequested += () =>
        {
            bool pinned = _serviceHub.Media.TogglePinCurrentSource();
            _settingsStore?.Update(st => st.DynamicCorePinnedMediaSource = pinned ? _serviceHub.Media.PinnedSessionKey : null);
            string msg = pinned
                ? (LocalizationService.Instance.IsTurkish ? "Medya kaynağı sabitlendi" : "Media source pinned")
                : (LocalizationService.Instance.IsTurkish ? "Medya sabitlemesi kaldırıldı" : "Media source unpinned");
            _dynamicCoreWindow.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.Low);
        };
        _dynamicCoreWindow.LyricsOverlayRequested += ToggleLyricsOverlay;
        _dynamicCoreWindow.FilesDroppedOnCore += files =>
        {
            if (_settingsStore is null || !_settingsStore.Current.EnableShelfModule) return;
            var sw = EnsureShelfWindow();
            int added = _shelfService!.AddPaths(files);
            if (added > 0 && !sw.IsShelfOpen &&
                !string.Equals(_settingsStore.Current.ShelfOpenBehavior, "HotkeyOnly", StringComparison.OrdinalIgnoreCase))
            {
                sw.OpenShelf(_dynamicCoreWindow.CurrentMonitor ?? _monitorService!.GetPrimaryMonitor());
            }
        };
        _dynamicCoreWindow.TextDroppedOnCore += text =>
        {
            if (_settingsStore is null || !_settingsStore.Current.EnableShelfModule) return;
            var sw = EnsureShelfWindow();
            var item = _shelfService!.AddTextOrUrl(text);
            if (item is not null && !sw.IsShelfOpen &&
                !string.Equals(_settingsStore.Current.ShelfOpenBehavior, "HotkeyOnly", StringComparison.OrdinalIgnoreCase))
            {
                sw.OpenShelf(_dynamicCoreWindow.CurrentMonitor ?? _monitorService!.GetPrimaryMonitor());
            }
        };
        if (!string.IsNullOrWhiteSpace(_settingsStore.Current.DynamicCorePinnedMediaSource))
        {
            _serviceHub.Media.SelectOrPinSource(_settingsStore.Current.DynamicCorePinnedMediaSource, pin: true);
        }

        // Wire Dynamic Core wheel volume & middle-click mute -> real Core Audio endpoint
        _dynamicCoreWindow.VolumeWheelStepRequested += deltaSteps =>
        {
            int step = _settingsStore?.Current.VolumeWheelStepPercent ?? 2;
            var (newPct, muted, ok) = _audioControlService.StepMasterVolume(deltaSteps * step);
            if (ok)
            {
                _dynamicCoreWindow.UpdateVolumeDisplay(newPct, muted, showTransientOsd: true);
                _controlCenterWindow?.SyncMasterVolumeExternal(newPct, muted);
            }
        };
        _dynamicCoreWindow.VolumeMuteToggleRequested += () =>
        {
            var (muted, ok) = _audioControlService.ToggleMasterMute();
            if (ok)
            {
                _dynamicCoreWindow.UpdateVolumeDisplay(_audioControlService.MasterVolumePercent, muted, showTransientOsd: true);
                _controlCenterWindow?.SyncMasterVolumeExternal(_audioControlService.MasterVolumePercent, muted);
            }
        };

        // Pause/stop all audio loopback, media polling & extended strip feed when Core is hidden/fullscreen
        _dynamicCoreWindow.RenderingSuppressionChanged += suppressed =>
        {
            if (suppressed && (_serviceHub.Media.ActiveSubscriberCount <= 1 || _serviceHub.Performance.CurrentPolicy.IsGamingSuppressionActive))
                _serviceHub.Media.Pause();
            else if (!suppressed)
                _serviceHub.Media.Resume();
            SyncLoopbackActiveState();
            SyncExtendedStripContextFeed();
        };

        _dynamicCoreWindow.StateMachine.StateChanged += _ =>
        {
            SyncLoopbackActiveState();
            SyncExtendedStripContextFeed();
        };

        // Wire single shared GSMTC media service -> Dynamic Core + adaptive loopback gating + Album Sync (off UI thread)
        _dynamicCoreMediaSub = _serviceHub.Media.Subscribe("dynamic-core", snap =>
        {
            _ = ThemeManager.Instance.UpdateAlbumArtworkAsync(snap.AlbumArt, snap.AlbumArtHash, snap.IsPlaying);
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                _dynamicCoreWindow?.UpdateMediaSnapshot(snap);
                SyncLoopbackActiveState();
            });
        }, emitLatestImmediately: false);

        // Wire scoped Album Sync palette updates directly into Dynamic Core (MusicPlayerOnly / DynamicCore scopes)
        ThemeManager.Instance.DynamicCoreAlbumPaletteChanged += (albumPalette, scope) =>
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                _dynamicCoreWindow?.ApplyScopedAlbumPalette(albumPalette, scope);
            });
        };

        // Wire real Windows external/keyboard endpoint volume changes -> Dynamic Core transient Volume OSD
        _audioControlService.MasterVolumeChanged += (pct, muted, isExternal) =>
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                _dynamicCoreWindow?.UpdateVolumeDisplay(pct, muted, showTransientOsd: isExternal);
                _controlCenterWindow?.SyncMasterVolumeExternal(pct, muted);
            });
        };

        // Belt-and-suspenders notification so default output switch also wakes Shared WASAPI loopback & notifies Dynamic Core
        _audioControlService.DefaultRenderDeviceChanged += deviceName =>
        {
            _serviceHub?.AudioSpectrum.NotifyExternalDeviceChanged("CoreAudioDefaultRenderChanged");
            if (!string.IsNullOrWhiteSpace(deviceName))
            {
                Dispatcher.BeginInvoke(() => _dynamicCoreWindow?.ShowOperationNotification(
                    LocalizationService.Instance.Format("cc.switched_device", deviceName),
                    CoreNotificationKind.AudioDeviceChanged,
                    CoreNotificationPriority.High));
            }
        };

        // Tray service
        _trayService = new TrayIconService();
        _trayService.ToggleCommandSpaceRequested += ToggleCommandSpace;
        _trayService.ToggleControlCenterRequested += ToggleControlCenter;
        _trayService.ToggleDynamicCoreRequested += ToggleDynamicCoreVisibility;
        _trayService.CycleMonitorRequested += CycleDynamicCoreMonitor;
        _trayService.OpenSettingsRequested += () => OpenSettings();
        _trayService.ReindexAppsRequested += ReindexAppsWithNotification;
        _trayService.ExitRequested += ShutdownCleanly;

        // Global Hotkeys (guarded by opt-in App Rules & Gaming Mode hotkey suppression)
        _hotkeyService.CommandSpaceTriggered += () => DispatchGlobalShortcut("global.command_space", ToggleCommandSpace);
        _hotkeyService.RepositionCoreTriggered += () => DispatchGlobalShortcut("global.reposition_core", CycleDynamicCoreMonitor);
        _hotkeyService.ControlCenterTriggered += () => DispatchGlobalShortcut("global.control_center", ToggleControlCenter);
        _hotkeyService.ShelfTriggered += () => DispatchGlobalShortcut("global.shelf", ToggleShelf);
        _hotkeyService.ClipboardTriggered += () => DispatchGlobalShortcut("global.clipboard", ToggleClipboard);
        _hotkeyService.WorkspacesTriggered += () => DispatchGlobalShortcut("global.workspaces", ToggleWorkspaces);
        _hotkeyService.CanvasEditTriggered += () => DispatchGlobalShortcut("global.canvas_edit", ToggleDesktopCanvasEditMode);
        _hotkeyService.AppSwitcherTriggered += () => DispatchGlobalShortcut("global.app_switcher", ToggleAppSwitcher);
        _hotkeyService.UniversalPipTriggered += () => DispatchGlobalShortcut("global.universal_pip", LaunchUniversalPipForForeground);
        _hotkeyService.ScreenCaptureTriggered += () => DispatchGlobalShortcut("global.capture_studio", OpenCaptureStudio);
        _hotkeyService.InstantReplaySaveTriggered += () => DispatchGlobalShortcut("global.instant_replay", () => _ = SaveInstantReplayFromShortcutAsync());
        _hotkeyService.NotificationHubTriggered += () => DispatchGlobalShortcut("global.notification_hub", ToggleNotificationHub);
        _hotkeyService.WindowPeekTriggered += () => DispatchGlobalShortcut("global.window_peek", CycleWindowPeekFromShortcut);

        ApplyAllSettings(notifySaved: false, notifyHotkeyConflicts: true);

        // Handle optional user-initiated Explorer context menu CLI actions (--shelf-add, --quick-preview, --set-wallpaper, --open-theme)
        // or opt-in Workspace Memory startup restore preview prompt (--workspace-restore-prompt: strictly preview ONLY, zero auto-launch)
        var shellCmd = ExplorerShellCommandParser.TryParse(e.Args);
        if (shellCmd is not null)
        {
            HandleExplorerShellCommand(shellCmd);
        }
        else if (hasWorkspaceRestorePromptArg)
        {
            HandleWorkspaceRestorePromptStartup(e.Args);
        }
        else if (OnboardingAndTemplatesEngine.ShouldShowFirstRun(_settingsStore.Current) &&
                 !e.Args.Any(a => a.StartsWith("--smoke", StringComparison.OrdinalIgnoreCase)))
        {
            var onboarding = new FirstRunOnboardingWindow(_settingsStore, _serviceHub, _monitorService.GetMonitors());
            onboarding.OnboardingFinished += _ => ApplyAllSettings(notifySaved: false);
            onboarding.Show();
        }

        if (stuckLegacy.Count > 0)
        {
            string details = string.Join("\n", stuckLegacy.Select(r => $"• {r.VersionLabel} (PID {r.ProcessId}): {r.ExecutablePath}"));
            _dynamicCoreWindow.ShowOperationNotification(
                $"Eski IK4RUS sürümü kapatılamadı ({stuckLegacy[0].VersionLabel}, PID {stuckLegacy[0].ProcessId})",
                CoreNotificationKind.General,
                CoreNotificationPriority.High);
            _ = Dispatcher.BeginInvoke(() =>
                MessageBox.Show(
                    $"Doğrulanmış eski IK4RUS Desktop sürümü normal kapatma çağrısıyla sonlandırılamadı (zorla sonlandırma uygulanmadı):\n\n{details}\n\nKısayol çakışmasını önlemek için eski sürümü sistem tepsisinden kapatın.",
                    "IK4RUS Desktop — Eski Sürüm Uyarısı",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning));
        }

        // Start real background audio control, media monitoring, and Dynamic Core tracking
        _audioControlService.Start();
        var (initVol, initMuted, initOk) = _audioControlService.ReadMasterVolume();
        if (initOk) _dynamicCoreWindow.UpdateVolumeDisplay(initVol, initMuted, showTransientOsd: false);

        _dynamicCoreWindow.StartTracking();
        _serviceHub.Media.Start();
        SyncExtendedStripContextFeed();
        StartPeriodicScheduleTimer();
        StartProfileAutomationRuntime();

        // Optional timed non-disruptive smoke/idle test mode: --smoke-seconds N (supports up to 1200s for 15-min idle test)
        int smokeSeconds = ParseSmokeSeconds(e.Args);
        if (smokeSeconds > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(smokeSeconds));
            ShutdownCleanly();
        }
    }

    private CommandSpaceWindow EnsureCommandSpaceWindow()
    {
        if (_commandSpaceWindow is not null) return _commandSpaceWindow;

        _commandSpaceWindow = new CommandSpaceWindow(_searchEngine!, _appIndexer!, _settingsStore!, _monitorService!, _focusGuard!);
        _commandSpaceWindow.OpenSettingsRequested += () => OpenSettings();
        _commandSpaceWindow.OperationNotificationRequested += msg => _dynamicCoreWindow?.ShowOperationNotification(msg);
        _commandSpaceWindow.ApplyPanelOpacity(_settingsStore!.Current.PanelOpacity);
        _commandSpaceWindow.UpdateShortcutCue("Esc");
        return _commandSpaceWindow;
    }

    private ControlCenterWindow EnsureControlCenterWindow()
    {
        if (_controlCenterWindow is not null) return _controlCenterWindow;

        // Share centralized SharedTelemetryService when hub is available so Control Center, Widgets,
        // Dynamic Core strip, and Performance Overlay share ONE single SystemMonitorService (zero double polling).
        if (_serviceHub is not null)
        {
            _systemMonitorView ??= new SystemMonitorView(_serviceHub.Telemetry);
        }
        else
        {
            _systemMonitorService ??= new SystemMonitorService();
            _systemMonitorView ??= new SystemMonitorView(_systemMonitorService);
        }
        _controlCenterWindow = new ControlCenterWindow(_audioControlService!, _monitorService!);
        _controlCenterWindow.SetSystemMonitorContent(_systemMonitorView);
        _controlCenterWindow.ApplyPanelOpacity(_settingsStore!.Current.PanelOpacity);
        if (_serviceHub is not null)
        {
            _controlCenterWindow.AttachServiceHub(
                _serviceHub,
                _settingsStore!,
                toggleWidgetsVisibility: () =>
                {
                    bool next = !_settingsStore!.Current.DesktopWidgetsVisible;
                    _settingsStore.Update(st => st.DesktopWidgetsVisible = next);
                    _desktopCanvasManager?.SetEnabled(next && _settingsStore.Current.EnableDesktopCanvas);
                    return next;
                },
                getWidgetsVisibility: () => _settingsStore!.Current.DesktopWidgetsVisible,
                toggleCanvasEdit: () => _desktopCanvasManager?.ToggleEditMode());
        }

        _sysMonIdleReleaseTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(60)
        };
        _sysMonIdleReleaseTimer.Tick += (_, _) =>
        {
            _sysMonIdleReleaseTimer.Stop();
            if (_systemMonitorView is { IsPolling: false })
            {
                _systemMonitorService?.ReleaseHeavyProbes();
            }
        };

        _controlCenterWindow.VisibilityStateChanged += open => _dynamicCoreWindow?.SetControlCenterActive(open);
        _controlCenterWindow.SystemMonitorExpandedChanged += active =>
        {
            _systemMonitorView?.SetPollingActive(active);
            if (active)
                _sysMonIdleReleaseTimer.Stop();
            else
                _sysMonIdleReleaseTimer.Start();
        };
        _controlCenterWindow.OpenAppearanceSettingsRequested += () => OpenSettings("appearance");
        _controlCenterWindow.OpenAudioFocusSettingsRequested += () => OpenSettings("media");
        _controlCenterWindow.OpenNotificationHubRequested += ToggleNotificationHub;
        _controlCenterWindow.NotificationRequested += msg => _dynamicCoreWindow?.ShowOperationNotification(msg);
        return _controlCenterWindow;
    }

    /// <summary>
    /// Coalesces incoming WASAPI FFT frames so at most one Dispatcher callback is pending at a time,
    /// eliminating Dispatcher queue buildup and smoothing WPF frame pacing.
    /// </summary>
    private void OnLoopbackFrameReady(SpectrumFrame frame)
    {
        Volatile.Write(ref _pendingVizFrame, frame);
        if (Interlocked.Exchange(ref _vizDispatchQueued, 1) != 0)
            return;

        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            Interlocked.Exchange(ref _vizDispatchQueued, 0);
            var latest = Volatile.Read(ref _pendingVizFrame);
            if (latest is not null)
            {
                _dynamicCoreWindow?.PushVisualizerFrame(latest.CompactBands, latest.ExpandedBands, latest.Waveform, latest.IsSilent);
            }
        });
    }

    private void ToggleCommandSpace()
    {
        EnsureCommandSpaceWindow().ToggleOverlay();
    }

    private void EnsureDynamicCoreLyricsSync(bool showInCore)
    {
        if (_serviceHub is null || _dynamicCoreWindow is null) return;
        if (!showInCore)
        {
            StopDynamicCoreLyricsSync();
            return;
        }

        _dynamicCoreLyricsSub ??= _serviceHub.Lyrics.Subscribe("dynamic-core-lyrics", snap =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                bool show = _settingsStore?.Current.ShowLyricsInDynamicCore ?? true;
                string? line = snap.Status == Core.Lyrics.LyricsStatusCode.ReadySynced
                    ? snap.CurrentLineText
                    : null;
                _dynamicCoreWindow?.UpdateCurrentLyricLine(line, show);
            });
        });

        if (_coreLyricsTickTimer is null)
        {
            _coreLyricsTickTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _coreLyricsTickTimer.Tick += (_, _) =>
            {
                if (_serviceHub is null || _dynamicCoreWindow is null) return;
                if (_dynamicCoreWindow.ShouldStopAnalysisAndRendering) return;
                if (_serviceHub.Media.Current.IsPlaying &&
                    _serviceHub.Lyrics.Current.Status == Core.Lyrics.LyricsStatusCode.ReadySynced)
                {
                    _serviceHub.Lyrics.RefreshPosition(DateTime.UtcNow, forceEmit: false);
                }
            };
        }
        if (!_coreLyricsTickTimer.IsEnabled) _coreLyricsTickTimer.Start();
    }

    private void StopDynamicCoreLyricsSync()
    {
        _coreLyricsTickTimer?.Stop();
        _dynamicCoreLyricsSub?.Dispose();
        _dynamicCoreLyricsSub = null;
        _dynamicCoreWindow?.UpdateCurrentLyricLine(null, showInCore: false);
    }

    private void ToggleLyricsOverlay()
    {
        if (_serviceHub is null || _monitorService is null || _settingsStore is null) return;
        if (_lyricsOverlayWindow is null)
        {
            _lyricsOverlayWindow = new LyricsOverlayWindow(_serviceHub.Lyrics, _serviceHub.Media, _monitorService);
            _lyricsOverlayWindow.ApplyPanelOpacity(_settingsStore.Current.PanelOpacity);
        }
        _lyricsOverlayWindow.Toggle();
    }

    private void ToggleDownloadsWindow()
    {
        if (_serviceHub is null || _monitorService is null || _settingsStore is null) return;
        if (_downloadsWindow is null)
        {
            _downloadsWindow = new DownloadsWindow(_serviceHub.Downloads, _monitorService, () => EnsureShelfWindow().Service);
            _downloadsWindow.ApplyPanelOpacity(_settingsStore.Current.PanelOpacity);
            _downloadsWindow.NotificationRequested += msg => _dynamicCoreWindow?.ShowOperationNotification(msg);
        }
        _downloadsWindow.Toggle();
    }

    private void ToggleNotificationHub()
    {
        if (_serviceHub is null || _monitorService is null || _settingsStore is null) return;
        if (_notificationHubWindow is null)
        {
            _notificationHubWindow = new NotificationHubWindow(_serviceHub.NotificationHub, _monitorService)
            {
                InternalCommandRouter = RouteInternalCommand
            };
            _notificationHubWindow.ApplyPanelOpacity(_settingsStore.Current.PanelOpacity);
            _notificationHubWindow.StatusNotificationRequested += msg => _dynamicCoreWindow?.ShowOperationNotification(msg);
        }
        _notificationHubWindow.Toggle(_monitorService.ResolveTargetMonitor("Cursor", string.Empty));
    }

    private void ToggleAppSwitcher()
    {
        if (_serviceHub is null || _monitorService is null || _settingsStore is null) return;
        var s = _settingsStore.Current;
        if (!s.EnableAppSwitcher) return;
        if (_appSwitcherWindow is null)
        {
            _appSwitcherWindow = new AppSwitcherWindow(
                _serviceHub.WindowTracker,
                _monitorService,
                layoutMemory: _serviceHub.DesktopLayoutMemory);
            _appSwitcherWindow.PinToPipRequested += LaunchUniversalPipForWindow;
            _appSwitcherWindow.StatusNotificationRequested += msg => _dynamicCoreWindow?.ShowOperationNotification(msg);
            if (Enum.TryParse<SwitcherGroupMode>(s.AppSwitcherDefaultGroupMode, true, out var gm))
                _appSwitcherWindow.SetGroupMode(gm);
        }
        else
        {
            _appSwitcherWindow.UpdateLayoutButtonVisibility();
        }
        _appSwitcherWindow.Configure(s.PanelOpacity, s.ReduceMotion);
        _appSwitcherWindow.Toggle(_monitorService.ResolveTargetMonitor("Cursor", string.Empty));
    }

    private void LaunchUniversalPipForForeground()
    {
        if (_serviceHub is null || _settingsStore is null || !_settingsStore.Current.EnableUniversalPip) return;
        var windows = _serviceHub.WindowTracker.RefreshSnapshot();
        var active = windows.FirstOrDefault(w => w.IsActive) ?? windows.FirstOrDefault();
        if (active is null)
        {
            _dynamicCoreWindow?.ShowOperationNotification(
                LocalizationService.Instance.IsTurkish ? "Universal PiP · Uygun pencere bulunamadı" : "Universal PiP · No eligible window found");
            return;
        }
        LaunchUniversalPipForWindow(active);
    }

    private void LaunchUniversalPipForWindow(TrackedWindowInfo target)
    {
        if (_serviceHub is null || _settingsStore is null || !_settingsStore.Current.EnableUniversalPip) return;
        var s = _settingsStore.Current;
        var res = _serviceHub.UniversalPip.CreateSession(target, new PipSessionOptions(
            LockAspectRatio: s.PipDefaultLockAspect,
            Opacity: s.PipDefaultOpacity,
            Topmost: s.PipDefaultTopmost,
            SnapToEdges: s.PipDefaultSnapToEdges));

        if (!res.Success || res.Session is null)
        {
            _dynamicCoreWindow?.ShowOperationNotification($"Universal PiP · {res.Message}");
            return;
        }

        var pipWin = new UniversalPipWindow(_serviceHub.UniversalPip, res.Session);
        pipWin.StatusNotificationRequested += msg => _dynamicCoreWindow?.ShowOperationNotification(msg);
        pipWin.Closed += (_, _) => _pipWindows.Remove(res.Session.SessionId);
        _pipWindows[res.Session.SessionId] = pipWin;

        var mon = _monitorService?.GetPrimaryMonitor();
        if (mon is not null)
        {
            double scale = mon.DpiX > 0 ? mon.DpiX / 96.0 : 1.0;
            int offset = (_pipWindows.Count - 1) * 28;
            pipWin.Left = (mon.WorkLeft + mon.WorkWidth) / scale - pipWin.Width - 20 - offset;
            pipWin.Top = (mon.WorkTop + mon.WorkHeight) / scale - pipWin.Height - 20 - offset;
        }
        pipWin.Show();
        pipWin.BindAndRefreshThumbnail();
    }

    private void ApplyStandaloneDockSettings(AppSettings s)
    {
        if (_serviceHub is null || _monitorService is null) return;
        var cfg = new StandaloneDockConfig(
            Enabled: s.EnableStandaloneDock,
            Edge: StandaloneDockCoordinator.ParseEdge(s.DockEdge),
            MonitorDevice: s.DockMonitorDevice,
            IconSizeDip: s.DockIconSizeDip,
            MagnificationEnabled: s.DockMagnificationEnabled,
            MagnificationScale: s.DockMagnificationScale,
            AutoHide: s.DockAutoHide,
            HideInFullscreen: s.DockHideInFullscreen,
            Material: StandaloneDockCoordinator.ParseMaterial(s.DockMaterial),
            Opacity: s.DockOpacity,
            ShowRunningApps: s.DockShowRunningApps,
            ReduceMotion: s.ReduceMotion);

        if (!cfg.Enabled)
        {
            _standaloneDockWindow?.ApplyConfig(cfg);
            return;
        }

        if (_standaloneDockWindow is null)
        {
            _standaloneDockWindow = new StandaloneDockWindow(_serviceHub.AppDock, _serviceHub.WindowTracker, _monitorService);
            _standaloneDockWindow.PinToPipRequested += LaunchUniversalPipForWindow;
            _standaloneDockWindow.OpenSettingsRequested += () => OpenSettings("workspaces");
            _standaloneDockWindow.OpenAppSwitcherRequested += ToggleAppSwitcher;
            _standaloneDockWindow.StatusNotificationRequested += msg => _dynamicCoreWindow?.ShowOperationNotification(msg);
            _standaloneDockWindow.WindowPeekHoverRequested += (hwnd, x, y) => HandleDockWindowPeekHover(hwnd, x, y);
            _standaloneDockWindow.WindowPeekHoverEnded += HandleDockWindowPeekHoverEnd;
        }
        _standaloneDockWindow.ApplyConfig(cfg);
    }

    private void OpenCaptureStudio()
    {
        if (_serviceHub is null || _monitorService is null || _settingsStore is null) return;
        var s = _settingsStore.Current;
        if (!s.EnableScreenCaptureStudio) return;

        if (_captureStudioWindow is null)
        {
            _captureStudioWindow = new CaptureStudioWindow(_serviceHub.ScreenCapture, _monitorService);
            _captureStudioWindow.SendFileToShelfRequested += filePath =>
            {
                EnsureShelfWindow().Service.AddPaths([filePath], loadThumbnails: true);
                _dynamicCoreWindow?.ShowOperationNotification($"File Shelf · {Path.GetFileName(filePath)}");
            };
            _captureStudioWindow.SendImageToClipboardStudioRequested += (pngBytes, w, h) =>
            {
                if (_clipboardService is not null && _settingsStore.Current.EnableClipboardHistory)
                    _clipboardService.CaptureImageFixture(pngBytes, w, h, "IK4RUS Capture Studio");
            };
            _captureStudioWindow.CoreTransientPreviewRequested += (label, _) =>
            {
                _dynamicCoreWindow?.ShowOperationNotification(label, CoreNotificationKind.General, CoreNotificationPriority.High);
            };
        }

        _captureStudioWindow.ConfigureDefaults(s.CaptureOutputDirectory, s.CaptureDefaultFormat, s.CaptureJpegQuality, s.CaptureIncludeCursor);
        _captureStudioWindow.Show();
        _captureStudioWindow.Activate();
    }

    private void OpenRecorderStudio()
    {
        if (_serviceHub is null || _monitorService is null || _settingsStore is null) return;
        var s = _settingsStore.Current;
        if (!s.EnableScreenRecorder) return;

        var rec = _serviceHub.ScreenRecorder;
        if (_recorderStudioWindow is null)
        {
            _recorderStudioWindow = new RecorderStudioWindow(rec);
            _recorderStudioWindow.SendFileToShelfRequested += filePath =>
            {
                EnsureShelfWindow().Service.AddPaths([filePath], loadThumbnails: true);
                _dynamicCoreWindow?.ShowOperationNotification($"File Shelf · {Path.GetFileName(filePath)}");
            };
        }

        _recorderStudioWindow.ApplySettingsSnapshot(
            s.RecorderPreferHardwareEncode,
            s.RecorderIncludeSystemAudio,
            s.RecorderIncludeMicrophone,
            s.EnableInstantReplay,
            s.InstantReplayDurationSeconds,
            s.InstantReplayMaxMemoryMb,
            s.InstantReplayMaxDiskMb);
        _recorderStudioWindow.Show();
        _recorderStudioWindow.Activate();
    }

    private void OnRecorderIndicatorChanged(RecordingIndicatorSnapshot snap)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_monitorService is null || _serviceHub is null) return;
            _dynamicCoreWindow?.UpdateRecorderContext(snap);
            if (snap.IsVisible)
            {
                if (_recordingIndicatorWindow is null)
                {
                    _recordingIndicatorWindow = new RecordingIndicatorWindow(_monitorService);
                    _recordingIndicatorWindow.PauseResumeClicked += () =>
                    {
                        var r = _serviceHub.ScreenRecorder;
                        if (r.State == RecorderState.Recording) r.PauseRecording();
                        else if (r.State == RecorderState.Paused) r.ResumeRecording();
                    };
                    _recordingIndicatorWindow.StopClicked += () => _ = _serviceHub.ScreenRecorder.StopRecordingAsync();
                    _recordingIndicatorWindow.SaveReplayClicked += () => _ = SaveInstantReplayFromShortcutAsync();
                }
                _recordingIndicatorWindow.UpdateSnapshot(snap);
                if (!_recordingIndicatorWindow.IsVisible) _recordingIndicatorWindow.Show();
            }
            else if (_recordingIndicatorWindow is { IsVisible: true })
            {
                _recordingIndicatorWindow.Hide();
            }
        });
    }

    private async Task SaveInstantReplayFromShortcutAsync()
    {
        if (_serviceHub is null) return;
        var saved = await _serviceHub.ScreenRecorder.SaveInstantReplayAsync();
        if (saved is not null)
        {
            _dynamicCoreWindow?.ShowOperationNotification($"Instant Replay · {saved.DisplayName}", CoreNotificationKind.General, CoreNotificationPriority.High);
        }
        else
        {
            _dynamicCoreWindow?.ShowOperationNotification("Instant Replay kapalı (önce Recorder'dan etkinleştirin)");
        }
    }

    /// <summary>
    /// Strictly gates SharedAudioSpectrumService subscription for Dynamic Core so ONE single WASAPI loopback
    /// feeds Dynamic Core AND all Visualizer widgets, with ZERO audio buffers or FFT CPU work when idle/paused/fullscreen.
    /// </summary>
    private void SyncLoopbackActiveState()
    {
        if (_dynamicCoreWindow is null || _settingsStore is null || _serviceHub is null) return;

        var state = _dynamicCoreWindow.CurrentState;
        bool shouldCapture = !_dynamicCoreWindow.ShouldStopAnalysisAndRendering &&
                             _dynamicCoreWindow.StateMachine.LatestMedia.IsPlaying &&
                             state is DynamicCoreState.MusicCompact or DynamicCoreState.MusicExpanded;

        if (shouldCapture)
        {
            var s = _settingsStore.Current;
            int fps = state == DynamicCoreState.MusicExpanded ? s.VisualizerExpandedFps : 30;
            _serviceHub.AudioSpectrum.ConfigureBands(s.VisualizerCompactBands, s.VisualizerExpandedBands);
            if (_dynamicCoreSpectrumSub is null)
            {
                _dynamicCoreSpectrumSub = _serviceHub.AudioSpectrum.Subscribe("dynamic-core", OnLoopbackFrameReady, fps);
            }
        }
        else if (_dynamicCoreSpectrumSub is not null)
        {
            _dynamicCoreSpectrumSub.Dispose();
            _dynamicCoreSpectrumSub = null;
        }
    }

    /// <summary>
    /// Strictly gates the 1 Hz Dynamic Core contextual feed (Timer, Pomodoro, Calendar, Mic, FileTransfer)
    /// whenever Dynamic Core is visible and NOT suppressed by Gaming/Fullscreen.
    /// CPU/GPU telemetry is ONLY subscribed if Extended/Auto strip is active AND includes "Telemetry".
    /// </summary>
    private void SyncExtendedStripContextFeed()
    {
        if (_dynamicCoreWindow is null || _serviceHub is null) return;

        bool gamingSuppressed = _serviceHub.Performance.CurrentPolicy.IsGamingSuppressionActive;
        bool shouldRun = _dynamicCoreWindow.IsCoreContextFeedEligible && !gamingSuppressed;

        if (!shouldRun)
        {
            _extendedStripTimer?.Stop();
            _extendedStripTelemetrySub?.Dispose();
            _extendedStripTelemetrySub = null;
            return;
        }

        bool needsTelemetry = _dynamicCoreWindow.IsExtendedStripActive &&
            _dynamicCoreWindow.ExtendedSlots.Any(s =>
                string.Equals(s, "Telemetry", StringComparison.OrdinalIgnoreCase));
        if (needsTelemetry && _extendedStripTelemetrySub is null)
        {
            _extendedStripTelemetrySub = _serviceHub.Telemetry.Subscribe("dynamic-core-strip", snap =>
            {
                _latestStripCpu = snap.CpuPercent;
                _latestStripGpu = snap.GpuPercent;
            }, preferredInterval: TimeSpan.FromMilliseconds(1500), emitLatestImmediately: true);
        }
        else if (!needsTelemetry && _extendedStripTelemetrySub is not null)
        {
            _extendedStripTelemetrySub.Dispose();
            _extendedStripTelemetrySub = null;
            _latestStripCpu = null;
            _latestStripGpu = null;
        }

        if (_extendedStripTimer is null)
        {
            _extendedStripTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _extendedStripTimer.Tick += (_, _) => PushLiveExtendedStripContext();
        }
        if (!_extendedStripTimer.IsEnabled)
        {
            PushLiveExtendedStripContext();
            _extendedStripTimer.Start();
        }
    }

    private void PushLiveExtendedStripContext()
    {
        if (_dynamicCoreWindow is null || _serviceHub is null) return;
        if (!_dynamicCoreWindow.IsCoreContextFeedEligible || _serviceHub.Performance.CurrentPolicy.IsGamingSuppressionActive)
        {
            SyncExtendedStripContextFeed();
            return;
        }

        var focusState = _serviceHub.Focus.CurrentState;
        TimeSpan? focusRem = focusState.Phase != FocusPhaseKind.Idle ? _serviceHub.Focus.GetRemaining() : null;
        string? focusTag = focusState.Phase != FocusPhaseKind.Idle ? focusState.ProjectTag : null;

        TimeSpan? timerRem = null;
        foreach (var t in _serviceHub.Timers.Timers)
        {
            if (t.IsRunning)
            {
                timerRem = t.GetDisplayTime();
                break;
            }
        }

        var nextEvt = _serviceHub.Calendar.GetNextUpcomingEvent(DateTime.Now);
        bool micMuted = _audioControlService?.ReadDefaultMicrophoneMute().IsMuted ?? false;
        string? transferLabel = _shelfService is { Items.Count: > 0 } shelf
            ? $"SHELF {shelf.Items.Count}"
            : null;

        _dynamicCoreWindow.UpdateExtendedStripContext(
            cpuPercent: _latestStripCpu,
            gpuPercent: _latestStripGpu,
            focusRemaining: focusRem,
            focusTag: focusTag,
            timerRemaining: timerRem,
            upcomingCalendarTitle: nextEvt?.Title,
            isMicMuted: micMuted,
            fileTransferLabel: transferLabel);
    }

    private void StartPeriodicScheduleTimer()
    {
        if (_periodicScheduleTimer is not null) return;
        _periodicScheduleTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _periodicScheduleTimer.Tick += (_, _) => EvaluatePeriodicSchedules();
        _periodicScheduleTimer.Start();
        EvaluatePeriodicSchedules();
    }

    private void EvaluatePeriodicSchedules()
    {
        if (_serviceHub is null) return;

        // 1. Evaluate Calendar reminders (deduplicated per occurrence key)
        var due = _serviceHub.Calendar.GetDueReminders(DateTime.Now, _firedCalendarReminders);
        foreach (var (evt, _, minsLeft) in due)
        {
            string msg = minsLeft <= 0
                ? (LocalizationService.Instance.IsTurkish ? $"Takvim · {evt.Title} şimdi başlıyor" : $"Calendar · {evt.Title} starting now")
                : (LocalizationService.Instance.IsTurkish ? $"Takvim · {evt.Title} ({minsLeft} dk)" : $"Calendar · {evt.Title} (in {minsLeft}m)");
            _serviceHub.Notifications.Publish(msg, CoreNotificationKind.CalendarReminder, CoreNotificationPriority.High, "CalendarService");
        }
        if (_firedCalendarReminders.Count > 256)
            _firedCalendarReminders.Clear();

        // 2. Evaluate Time-of-Day Automatic Theme Schedule
        ThemeManager.Instance.EvaluateTimeBasedTheme();
    }

    private void StartProfileAutomationRuntime()
    {
        if (_profileTriggerTimer is not null) return;
        _profileTriggerTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _profileTriggerTimer.Tick += (_, _) => EvaluateSmartProfileTriggersRuntime();
        _profileTriggerTimer.Start();

        if (_serviceHub is not null)
        {
            _serviceHub.Focus.StateChanged += _ => Dispatcher.BeginInvoke(() => EvaluateSmartProfileTriggersRuntime());
            _serviceHub.DesktopIntegration.TopologyChanged += _ => Dispatcher.BeginInvoke(() => EvaluateSmartProfileTriggersRuntime(topologyJustChanged: true));
        }
    }

    private void EvaluateSmartProfileTriggersRuntime(bool topologyJustChanged = false)
    {
        if (_serviceHub is null) return;
        var rules = _serviceHub.ProfileAutomation.GetRules();
        bool anyEnabled = rules.Any(r => r.Enabled);
        if (!anyEnabled) return;

        bool needsProcessScan = rules.Any(r => r.Enabled && r.Kind is Core.Profiles.ProfileTriggerKind.AppOpened or Core.Profiles.ProfileTriggerKind.AppClosed);
        HashSet<string> currentProcs = [];
        if (needsProcessScan)
        {
            try
            {
                foreach (var proc in System.Diagnostics.Process.GetProcesses())
                {
                    try { currentProcs.Add(proc.ProcessName); }
                    finally { proc.Dispose(); }
                }
            }
            catch { }
        }

        int monCount = _monitorService?.GetMonitors().Count ?? 1;
        bool topoChanged = topologyJustChanged || (_lastTriggerMonitorCount > 0 && _lastTriggerMonitorCount != monCount);
        _lastTriggerMonitorCount = monCount;

        bool isFullscreen = _dynamicCoreWindow?.StateMachine.IsFullscreenActive ?? false;
        bool isMediaPlaying = _serviceHub.Media.Current.IsPlaying;
        bool isFocusActive = _serviceHub.Focus.CurrentState.Phase == FocusPhaseKind.Work && !_serviceHub.Focus.CurrentState.IsPaused;

        var ctx = new Core.Profiles.ProfileAutomationContext(
            RunningProcessNames: currentProcs,
            IsFullscreenActive: isFullscreen,
            LocalTime: TimeOnly.FromDateTime(DateTime.Now),
            IsMediaPlaying: isMediaPlaying,
            MonitorCount: monCount,
            MonitorTopologyJustChanged: topoChanged,
            PreviouslyRunningProcessNames: _lastRunningProcessNames,
            LocalDayOfWeek: DateTime.Now.DayOfWeek,
            IsFocusActive: isFocusActive);

        var result = _serviceHub.ProfileAutomation.Evaluate(ctx);
        if (needsProcessScan) _lastRunningProcessNames = currentProcs;

        if (result.ChangedProfile)
        {
            var active = _serviceHub.Profiles.ActiveProfile;
            string name = LocalizationService.Instance.IsTurkish ? active.NameTr : active.NameEn;
            _serviceHub.Notifications.Publish($"Profil · {name}", CoreNotificationKind.ProfileSwitched, CoreNotificationPriority.Normal, "ProfileAutomation");
        }
    }

    private ShelfWindow EnsureShelfWindow()
    {
        if (_shelfWindow is not null) return _shelfWindow;

        var s = _settingsStore!.Current;
        _shelfService ??= new ShelfService();
        _shelfService.ConfigurePersistence(s.ShelfPersistPinnedShelves, s.ShelfPersistTemporaryShelves);
        _shelfService.ItemsAddedToShelf += (shelf, count) =>
        {
            _shelfEdgeDragMonitor?.NotifyItemDroppedOnShelf();
            string msg = LocalizationService.Instance.IsTurkish
                ? $"Shelf [{shelf.Name}] · +{count} öğe eklendi"
                : $"Shelf [{shelf.Name}] · +{count} item(s) staged";
            _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.ShelfItemAdded, CoreNotificationPriority.Normal);
            PushLiveExtendedStripContext();
        };
        _shelfWindow = new ShelfWindow(_shelfService, _monitorService!);
        _shelfWindow.Configure(s.ShelfEdge, s.PanelOpacity, s.ShelfSizePreset, s.ShelfVerticalAnchor);
        return _shelfWindow;
    }

    private void ToggleShelf()
    {
        if (_settingsStore is null || _monitorService is null || !_settingsStore.Current.EnableShelfModule)
            return;

        var s = _settingsStore.Current;
        var mon = _monitorService.ResolveTargetMonitor("Cursor", string.Empty);
        string edge = s.ShelfEdgeByMonitor.TryGetValue(mon.DeviceName, out var perMon) && !string.IsNullOrWhiteSpace(perMon)
            ? perMon
            : s.ShelfEdge;
        var sw = EnsureShelfWindow();
        sw.Configure(edge, s.PanelOpacity, s.ShelfSizePreset, s.ShelfVerticalAnchor);
        sw.Toggle(mon);
    }

    private bool RouteClipboardEntryToActiveShelf(ClipboardEntry entry)
    {
        if (_settingsStore is null || !_settingsStore.Current.EnableShelfModule) return false;
        EnsureShelfWindow();
        if (_shelfService is null) return false;

        if (entry.Kind == ClipboardItemKind.Files && entry.FilePaths.Count > 0)
            return _shelfService.AddPaths(entry.FilePaths) > 0;
        if (entry.Kind == ClipboardItemKind.Text && !string.IsNullOrWhiteSpace(entry.TextContent))
            return _shelfService.AddTextOrUrl(entry.TextContent) is not null;
        return false;
    }

    private ClipboardService EnsureClipboardService()
    {
        if (_clipboardService is not null) return _clipboardService;
        _clipboardService = new ClipboardService();
        return _clipboardService;
    }

    private void ToggleClipboard()
    {
        if (_settingsStore is null || _monitorService is null) return;

        var svc = EnsureClipboardService();
        if (_clipboardWindow is null)
        {
            _clipboardWindow = new ClipboardWindow(svc, _monitorService);
            _clipboardWindow.ApplyPanelOpacity(_settingsStore.Current.PanelOpacity);
            _clipboardWindow.EnableClipboardRequested += () =>
            {
                _settingsStore.Update(st => st.EnableClipboardHistory = true);
                ApplyAllSettings(notifySaved: false);
            };
            _clipboardWindow.NotificationRequested += msg =>
                _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.Normal);
            _clipboardWindow.SendToShelfRequested += entry =>
            {
                RouteClipboardEntryToActiveShelf(entry);
            };
        }

        _clipboardWindow.Toggle(_monitorService.ResolveTargetMonitor("Cursor", string.Empty));
    }

    private async Task ToggleQuickPreviewPathAsync(string path)
    {
        if (_monitorService is null || _settingsStore is null || !_settingsStore.Current.EnableQuickPreview)
            return;

        if (_quickPreviewWindow is null)
        {
            _quickPreviewWindow = new QuickPreviewWindow(_monitorService);
            _quickPreviewWindow.ApplyPanelOpacity(_settingsStore.Current.PanelOpacity);
        }

        _quickPreviewWindow.ConfigureOptions(BuildUniversalPreviewOptions(_settingsStore.Current));
        await _quickPreviewWindow.ToggleOrShowPathAsync(path, _monitorService.ResolveTargetMonitor("Cursor", string.Empty));
    }

    private static UniversalPreviewOptions BuildUniversalPreviewOptions(AppSettings s) => new(
        MaxTextPreviewBytes: Math.Clamp(s.UniversalPreviewMaxTextKb <= 0 ? 256 : s.UniversalPreviewMaxTextKb, 64, 1024) * 1024,
        EnableArchiveListing: s.UniversalPreviewEnableArchiveListing,
        EnableTableView: s.UniversalPreviewEnableTableView,
        AutoPlayMedia: false);

    private WorkspaceService EnsureWorkspaceService() => _workspaceService ??= new WorkspaceService();

    private void ToggleWorkspaces()
    {
        if (_settingsStore is null || _monitorService is null || !_settingsStore.Current.EnableWorkspacesModule)
            return;

        if (_workspacesWindow is null)
        {
            _workspacesWindow = new WorkspacesWindow(EnsureWorkspaceService(), _monitorService);
            _workspacesWindow.ApplyPanelOpacity(_settingsStore.Current.PanelOpacity);
            _workspacesWindow.NotificationRequested += msg =>
                _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.WorkspaceActivated, CoreNotificationPriority.High);
        }

        _workspacesWindow.Toggle(_monitorService.ResolveTargetMonitor("Cursor", string.Empty));
    }

    private DesktopCanvasManager? EnsureDesktopCanvasManager()
    {
        if (_serviceHub is null) return null;
        return _desktopCanvasManager ??= new DesktopCanvasManager(_serviceHub);
    }

    private void ToggleDesktopCanvasEditMode()
    {
        if (_settingsStore is null || !_settingsStore.Current.EnableDesktopCanvas)
            return;
        var mgr = EnsureDesktopCanvasManager();
        mgr?.ToggleEditMode();
    }

    private void ToggleControlCenter()
    {
        if (_dynamicCoreWindow is null || _monitorService is null || _settingsStore is null)
            return;

        var cc = EnsureControlCenterWindow();
        var monitor = _dynamicCoreWindow.CurrentMonitor ?? _monitorService.GetPrimaryMonitor();
        double topOffset = _settingsStore.Current.DynamicCoreTopOffsetDip + 46.0;
        cc.Toggle(monitor, topOffset);
    }

    private void ApplyAllSettings(bool notifySaved, bool notifyHotkeyConflicts = false)
    {
        if (_settingsStore is null || _hotkeyService is null || _dynamicCoreWindow is null || _trayService is null)
            return;

        var s = _settingsStore.Current;
        LocalizationService.Instance.Language = s.Language;
        ThemeManager.Instance.SelectTheme(s.SelectedThemeId, persist: false, transitionMs: 280);
        ThemeManager.Instance.ConfigureAlbumSync(ThemeManager.ParseAlbumSyncScope(s.AlbumSyncScope, s.UseAlbumAccentColor), persist: false);
        if (s.EnableWallpaperSync)
        {
            int monIdx = Math.Max(0, (_dynamicCoreWindow.CurrentMonitor?.Index ?? 1) - 1);
            _ = ThemeManager.Instance.ConfigureWallpaperSyncAsync(true, s.WallpaperSyncFollowCoreMonitor, monIdx, _dynamicCoreWindow.CurrentMonitor?.DeviceName, persist: false);
        }
        else if (ThemeManager.Instance.WallpaperSyncEnabled)
        {
            _ = ThemeManager.Instance.ConfigureWallpaperSyncAsync(false, s.WallpaperSyncFollowCoreMonitor, persist: false);
        }
        if (s.EnableWindowsAccentSync != ThemeManager.Instance.WindowsAccentSyncEnabled)
            ThemeManager.Instance.ConfigureWindowsAccentSync(s.EnableWindowsAccentSync, persist: false);
        if (s.EnableTimeBasedTheme != ThemeManager.Instance.TimeBasedThemeEnabled ||
            !string.Equals(s.TimeBasedDayThemeId, ThemeManager.Instance.DayThemeId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(s.TimeBasedNightThemeId, ThemeManager.Instance.NightThemeId, StringComparison.OrdinalIgnoreCase))
        {
            ThemeManager.Instance.ConfigureTimeBasedTheme(
                s.EnableTimeBasedTheme,
                s.TimeBasedDayThemeId,
                s.TimeBasedNightThemeId,
                s.TimeBasedDayStartHour,
                s.TimeBasedNightStartHour,
                persist: false);
        }
        MotionEngine.UserReduceMotion = s.ReduceMotion;
        MotionEngine.AnimationSpeedScale = ThemeEngine.ResolveAnimationSpeedScale(s.AnimationSpeed);

        bool IsSlotActive(string slotId, bool moduleEnabled) =>
            moduleEnabled &&
            !(s.DisabledGlobalShortcutIds?.Contains(slotId) == true) &&
            !(s.ClearedGlobalShortcutIds?.Contains(slotId) == true);

        var cmdStatus = _hotkeyService.RegisterCommandSpaceHotkey(
            new HotkeyBinding(s.CommandSpaceModifiers, s.CommandSpaceKey),
            allowFallback: s.AllowHotkeyFallback,
            enabled: IsSlotActive("global.command_space", true));

        var repoStatus = _hotkeyService.RegisterRepositionHotkey(
            new HotkeyBinding(s.RepositionModifiers, s.RepositionKey),
            allowFallback: true,
            enabled: IsSlotActive("global.reposition_core", s.ShowDynamicCore));

        var ccStatus = _hotkeyService.RegisterControlCenterHotkey(
            new HotkeyBinding(s.ControlCenterModifiers, s.ControlCenterKey),
            allowFallback: s.AllowHotkeyFallback,
            enabled: IsSlotActive("global.control_center", true));

        var shelfStatus = _hotkeyService.RegisterShelfHotkey(
            new HotkeyBinding(s.ShelfModifiers, s.ShelfKey),
            enabled: IsSlotActive("global.shelf", s.EnableShelfModule));

        var clipStatus = _hotkeyService.RegisterClipboardHotkey(
            new HotkeyBinding(s.ClipboardModifiers, s.ClipboardKey),
            enabled: IsSlotActive("global.clipboard", true));

        if (s.EnableClipboardHistory || _clipboardService is not null)
        {
            EnsureClipboardService().Configure(
                enabled: s.EnableClipboardHistory,
                persistEncrypted: s.ClipboardPersistEncrypted,
                incognitoMode: s.ClipboardIncognitoMode,
                maxItems: s.ClipboardMaxItems,
                retentionDays: s.ClipboardRetentionDays,
                excludedApps: s.ClipboardExcludedApps,
                screenSecrets: s.ClipboardScreenSecrets,
                retentionHours: s.ClipboardRetentionHours);
        }
        _clipboardWindow?.ApplyPanelOpacity(s.PanelOpacity);

        // Quick Preview (Explorer Space) — zero background hook when disabled
        if (s.EnableQuickPreview)
        {
            if (_quickPreviewMonitor is null)
            {
                _quickPreviewMonitor = new ExplorerQuickPreviewMonitor();
                _quickPreviewMonitor.ExplorerItemSpaceTriggered += selectedPath =>
                {
                    Dispatcher.BeginInvoke(() => _ = ToggleQuickPreviewPathAsync(selectedPath));
                };
            }
            _quickPreviewMonitor.SetEnabled(true);
        }
        else
        {
            _quickPreviewMonitor?.SetEnabled(false);
            if (_quickPreviewWindow is { IsPreviewOpen: true }) _quickPreviewWindow.ClosePreview();
        }
        _quickPreviewWindow?.ApplyPanelOpacity(s.PanelOpacity);
        _quickPreviewWindow?.ConfigureOptions(BuildUniversalPreviewOptions(s));

        var wsStatus = _hotkeyService.RegisterWorkspacesHotkey(
            new HotkeyBinding(s.WorkspacesModifiers, s.WorkspacesKey),
            enabled: IsSlotActive("global.workspaces", s.EnableWorkspacesModule));
        _hotkeyService.RegisterCanvasEditHotkey(
            new HotkeyBinding(s.CanvasEditModifiers, s.CanvasEditKey),
            enabled: IsSlotActive("global.canvas_edit", s.EnableDesktopCanvas));
        _hotkeyService.RegisterAppSwitcherHotkey(
            new HotkeyBinding(s.AppSwitcherModifiers, s.AppSwitcherKey),
            enabled: IsSlotActive("global.app_switcher", s.EnableAppSwitcher));
        _hotkeyService.RegisterUniversalPipHotkey(
            new HotkeyBinding(s.PipModifiers, s.PipKey),
            enabled: IsSlotActive("global.universal_pip", s.EnableUniversalPip));
        _hotkeyService.RegisterScreenCaptureHotkey(
            new HotkeyBinding(s.CaptureModifiers, s.CaptureKey),
            enabled: IsSlotActive("global.capture_studio", s.EnableScreenCaptureStudio));
        _hotkeyService.RegisterInstantReplaySaveHotkey(
            new HotkeyBinding(s.InstantReplayModifiers, s.InstantReplayKey),
            enabled: IsSlotActive("global.instant_replay", s.EnableScreenRecorder && s.EnableInstantReplay));
        _hotkeyService.RegisterNotificationHubHotkey(
            new HotkeyBinding(s.NotificationHubModifiers, s.NotificationHubKey),
            enabled: IsSlotActive("global.notification_hub", s.EnableNotificationHub));
        _hotkeyService.RegisterWindowPeekHotkey(
            new HotkeyBinding(s.WindowPeekModifiers, s.WindowPeekKey),
            enabled: IsSlotActive("global.window_peek", s.EnableWindowPeek));
        if (s.EnableDesktopCanvas && (_desktopCanvasManager is not null || (_serviceHub?.WidgetLayout.ActiveLayout.Widgets.Count ?? 0) > 0))
        {
            EnsureDesktopCanvasManager()?.SetEnabled(true);
        }
        else if (!s.EnableDesktopCanvas)
        {
            _desktopCanvasManager?.SetEnabled(false);
        }

        // Dynamic Core 2.0 & 3.0 modes, modules, clock toggles, mouse actions, paused media policy & per-kind notification toggles
        _dynamicCoreWindow.ApplyDynamicCore2Options(
            DynamicCoreLayoutResolver.ParseMode(s.DynamicCoreDisplayMode),
            DynamicCoreLayoutResolver.ParsePausedPolicy(s.DynamicCorePausedMediaPolicy),
            s.DynamicCoreFloatingLeftDip,
            s.DynamicCoreFloatingTopDip,
            s.DynamicCoreFloatingEdgeSnap);
        _dynamicCoreWindow.ApplyDynamicCore3Options(
            s.DynamicCoreExtendedSlots,
            s.DynamicCoreClockShowSeconds,
            s.DynamicCoreClockShowDate,
            s.DynamicCoreWheelAction,
            s.DynamicCoreMiddleClickAction,
            s.DynamicCoreRightClickAction,
            s.DynamicCoreDoubleClickAction,
            s.DynamicCoreGamingMoveOtherMonitor);
        _serviceHub?.AudioSpectrum.ConfigureAnalyzerDsp(
            s.VisualizerFftSize,
            s.VisualizerSensitivity,
            s.VisualizerBassBoost);
        if (_serviceHub is not null)
        {
            var disabledSet = s.DisabledNotificationKinds?.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            foreach (CoreNotificationKind kind in Enum.GetValues<CoreNotificationKind>())
                _serviceHub.Notifications.SetKindEnabled(kind, !disabledSet.Contains(kind.ToString()));
            _serviceHub.FocusOrchestrator.ConfigureDefaults(
                s.FocusDailyGoalMinutes,
                s.FocusShortBreakMinutes,
                s.FocusLongBreakMinutes,
                s.FocusSessionsBeforeLongBreak,
                s.FocusAutoTransition,
                s.FocusFilterNotifications,
                s.FocusRestorePriorProfile);

            // V2.0 Stage 1 — Lyrics Engine configuration & Dynamic Core surface sync
            if (s.EnableLyricsModule)
            {
                _serviceHub.Lyrics.Configure(s.EnableLrclibOnlineLookup, s.LyricsGlobalOffsetMs, s.LyricsCacheMaxEntries);
                EnsureDynamicCoreLyricsSync(s.ShowLyricsInDynamicCore);
            }
            else
            {
                StopDynamicCoreLyricsSync();
                _lyricsOverlayWindow?.CloseOverlay();
            }
            _lyricsOverlayWindow?.ApplyPanelOpacity(s.PanelOpacity);

            // V2.0 Stage 1 — Smart Download Manager configuration (strictly event-driven, zero auto-move/delete)
            if (s.EnableSmartDownloadManager)
            {
                _serviceHub.Downloads.ConfigureWatchedDirectories(s.DownloadsWatchKnownFolder, s.DownloadsExtraDirectories);
                _serviceHub.Downloads.Start();
            }
            else
            {
                _serviceHub.Downloads.Stop();
                _downloadsWindow?.CloseDownloads();
            }
            _downloadsWindow?.ApplyPanelOpacity(s.PanelOpacity);

            // V2.0 Stage 2 — Audio Focus (strictly opt-in; default disabled, zero polling when OFF)
            if (s.EnableAudioFocus || _serviceHub.TryGetAudioFocusConfig()?.Enabled == true)
            {
                _serviceHub.AudioFocus.Configure(new AudioFocusConfig(
                    Enabled: s.EnableAudioFocus,
                    AutoDuckOnPriorityAudio: s.AudioFocusAutoDuck,
                    RememberAppVolumes: s.AudioFocusRememberVolumes,
                    DuckReductionPercent: s.AudioFocusDuckReductionPercent,
                    MinDuckedVolumePercent: s.AudioFocusMinDuckedVolumePercent,
                    PriorityApps: s.AudioFocusPriorityApps,
                    ExcludedApps: s.AudioFocusExcludedApps));
            }

            // V2.0 Stage 2 — Notification Hub (local hub + quiet queue + opt-in WinRT bridge status)
            _serviceHub.NotificationHub.Configure(new NotificationHubConfig(
                Enabled: s.EnableNotificationHub,
                PersistHistory: s.NotificationHubPersistHistory,
                MaxItems: s.NotificationHubMaxItems,
                RetentionDays: s.NotificationHubRetentionDays,
                QuietOnGaming: s.NotificationHubQuietOnGaming,
                QuietOnFocus: s.NotificationHubQuietOnFocus,
                ManualQuietMode: s.NotificationHubManualQuietMode,
                EnableWindowsBridge: s.EnableWindowsNotificationBridge));
            _notificationHubWindow?.ApplyPanelOpacity(s.PanelOpacity);

            // V2.0 Stage 3 — App Switcher 2.0, Optional Standalone Dock (default OFF), Universal PiP
            _appSwitcherWindow?.Configure(s.PanelOpacity, s.ReduceMotion);
            if (!s.EnableAppSwitcher && _appSwitcherWindow is { IsVisible: true })
                _appSwitcherWindow.HideSwitcher();
            if (!s.EnableUniversalPip && _pipWindows.Count > 0)
                _serviceHub.UniversalPip.CloseAll("ModuleDisabled");
            ApplyStandaloneDockSettings(s);

            // V2.0 Stage 4 — Screen Capture Studio & Screen Recorder / Instant Replay
            if (!s.EnableScreenCaptureStudio && _captureStudioWindow is { IsVisible: true })
                _captureStudioWindow.Hide();
            var recSvc = _serviceHub.ScreenRecorder;
            recSvc.UpdateRecorderConfig(recSvc.RecorderConfig with
            {
                Fps = s.RecorderDefaultFps,
                BitrateMbps = s.RecorderDefaultBitrateMbps,
                PreferHardwareEncode = s.RecorderPreferHardwareEncode,
                OutputDirectory = string.IsNullOrWhiteSpace(s.RecorderOutputDirectory) ? null : s.RecorderOutputDirectory,
                Audio = new AudioCaptureSelection(
                    IncludeSystemAudio: s.RecorderIncludeSystemAudio,
                    IncludeMicrophone: s.RecorderIncludeMicrophone)
            });
            recSvc.UpdateReplayConfig(recSvc.ReplayConfig with
            {
                Enabled = s.EnableScreenRecorder && s.EnableInstantReplay,
                DurationSeconds = s.InstantReplayDurationSeconds,
                MaxMemoryMb = s.InstantReplayMaxMemoryMb,
                MaxDiskCacheMb = s.InstantReplayMaxDiskMb,
                PreferHardwareEncode = s.RecorderPreferHardwareEncode,
                OutputDirectory = string.IsNullOrWhiteSpace(s.RecorderOutputDirectory) ? null : s.RecorderOutputDirectory,
                Audio = new AudioCaptureSelection(
                    IncludeSystemAudio: s.RecorderIncludeSystemAudio,
                    IncludeMicrophone: s.RecorderIncludeMicrophone)
            });
            if (!s.EnableScreenRecorder)
            {
                if (recSvc.State is RecorderState.Recording or RecorderState.Paused)
                    _ = recSvc.StopRecordingAsync();
                if (recSvc.ReplayState != ReplayBufferState.Off)
                    _ = recSvc.StopInstantReplayAsync();
                if (_recorderStudioWindow is { IsVisible: true })
                    _recorderStudioWindow.Hide();
            }
            else if (!s.EnableInstantReplay && recSvc.ReplayState != ReplayBufferState.Off)
            {
                _ = recSvc.StopInstantReplayAsync();
            }

            // V3.0-DEV.2 Shared Pointer Suite (Quick Wheel #16, Mouse Gestures #8, Smart Corners #3, Spotlight Cursor #9)
            ConfigureV3PointerSuite(s);

            // V3.0-DEV.3 Gaming Mode (#4) & Ambient Lighting (#13) — strict opt-in OFF default (zero timers when disabled)
            ConfigureV3Dev3Services(s);

            // V3.0-DEV.4 Window Peek (#7) & Smart Folders (#11) — strict opt-in OFF default (zero timers/watchers when disabled)
            ConfigureV3Dev4Services(s);

            // V3.0-DEV.5 Automation Studio (#14) & Performance Overlay (#15) — strict opt-in OFF default (lazy, zero polling when disabled)
            ConfigureV3Dev5Services(s);

            // V3.0-DEV.8 Event-driven runtime per-app & Gaming Mode global hotkey release/restore coordinator
            ConfigureV3Dev8ShortcutSuppression(s);
        }
        _workspacesWindow?.ApplyPanelOpacity(s.PanelOpacity);
        if (!s.EnableWorkspacesModule && _workspacesWindow is { IsWorkspacesOpen: true })
            _workspacesWindow.CloseWorkspaces();

        _shelfService?.ConfigurePersistence(s.ShelfPersistPinnedShelves, s.ShelfPersistTemporaryShelves);
        _shelfWindow?.Configure(s.ShelfEdge, s.PanelOpacity, s.ShelfSizePreset, s.ShelfVerticalAnchor);
        if (!s.EnableShelfModule && _shelfWindow is { IsShelfOpen: true })
            _shelfWindow.CloseShelf();

        // Event-driven Shelf edge-drag auto-open (zero polling at rest; zero hook when disabled or HotkeyOnly)
        bool enableEdgeAutoOpen = s.EnableShelfModule &&
                                  s.ShelfAutoShowOnEdgeDrag &&
                                  !string.Equals(s.ShelfOpenBehavior, "HotkeyOnly", StringComparison.OrdinalIgnoreCase);
        if (enableEdgeAutoOpen)
        {
            if (_shelfEdgeDragMonitor is null)
            {
                _shelfEdgeDragMonitor = new ShelfEdgeDragMonitor(_monitorService!, _focusGuard!, Dispatcher);
                _shelfEdgeDragMonitor.AutoOpenTriggered += (mon, edge) =>
                {
                    var cur = _settingsStore.Current;
                    var sw = EnsureShelfWindow();
                    sw.Configure(edge, cur.PanelOpacity, cur.ShelfSizePreset, cur.ShelfVerticalAnchor);
                    if (!sw.IsShelfOpen) sw.OpenShelf(mon);
                };
                _shelfEdgeDragMonitor.AutoCancelHideRequested += () =>
                {
                    if (_shelfWindow is { IsShelfOpen: true })
                        _shelfWindow.CloseShelf();
                };
            }
            _shelfEdgeDragMonitor.Configure(true, s.ShelfEdge, s.ShelfEdgeByMonitor, s.ShelfDisableAutoOpenInFullscreen, s.ShelfEdgeDwellMs);
        }
        else
        {
            _shelfEdgeDragMonitor?.Configure(false, s.ShelfEdge, s.ShelfEdgeByMonitor, s.ShelfDisableAutoOpenInFullscreen, s.ShelfEdgeDwellMs);
        }

        var fsBehavior = Enum.TryParse<FullscreenCoreBehavior>(s.FullscreenBehavior, true, out var parsedFs)
            ? parsedFs
            : (s.AutoHideOnFullscreen ? FullscreenCoreBehavior.HideCompletely : FullscreenCoreBehavior.KeepVisible);

        var vizMode = Enum.TryParse<VisualizerRenderMode>(s.VisualizerMode, true, out var parsedViz)
            ? parsedViz
            : VisualizerRenderMode.Bars;

        _dynamicCoreWindow.UpdateHotkeyStatus(cmdStatus);
        _dynamicCoreWindow.ApplySettings(
            visible: s.ShowDynamicCore,
            placementMode: s.DynamicCorePlacement,
            preferredDevice: s.PreferredMonitorDevice,
            autoHideFullscreen: fsBehavior != FullscreenCoreBehavior.KeepVisible,
            fullscreenBehavior: fsBehavior,
            musicCompactWidth: s.MusicCompactWidthDip,
            musicExpandedWidth: s.MusicExpandedWidthDip,
            topOffsetDip: s.DynamicCoreTopOffsetDip,
            panelOpacity: s.PanelOpacity,
            useAlbumColor: s.UseAlbumAccentColor,
            showClockInMusic: s.ShowClockInMusicCompact,
            pauseIdleSeconds: s.PauseIdleDelaySeconds,
            notifDurationMs: s.NotificationDurationMs,
            visualizerMode: vizMode,
            compactBands: s.VisualizerCompactBands,
            expandedBands: s.VisualizerExpandedBands,
            sizePreset: s.DynamicCoreSizePreset,
            horizontalAnchor: s.DynamicCoreHorizontalAnchor,
            hoverDelayMs: s.DynamicCoreHoverDelayMs,
            autoHideAtRest: s.DynamicCoreAutoHide,
            gameMode: s.DynamicCoreGameMode,
            middleClickPlayPause: s.DynamicCoreMiddleClickPlayPause);

        if (_serviceHub is not null && !string.IsNullOrWhiteSpace(s.ActiveVisualizerPresetId))
        {
            var preset = _serviceHub.VisualizerPresets.GetById(s.ActiveVisualizerPresetId) ?? _serviceHub.VisualizerPresets.ActivePreset;
            _dynamicCoreWindow.ApplyVisualizerPreset(preset);
        }

        if (_commandSpaceWindow is not null)
        {
            _commandSpaceWindow.ApplyVisualAppearanceFromSettings();
            _commandSpaceWindow.UpdateShortcutCue("Esc");
        }
        _controlCenterWindow?.ApplyPanelOpacity(s.PanelOpacity);

        bool anyConflict = cmdStatus.UsedFallback || !cmdStatus.IsRegistered ||
                           repoStatus.UsedFallback || !repoStatus.IsRegistered ||
                           ccStatus.UsedFallback || !ccStatus.IsRegistered ||
                           (s.EnableShelfModule && !shelfStatus.IsRegistered) ||
                           !clipStatus.IsRegistered ||
                           (s.EnableWorkspacesModule && !wsStatus.IsRegistered);

        string hotkeyLabel = cmdStatus.ActiveBinding?.DisplayLabel ?? "Tray";
        string ccHotkeyLabel = ccStatus.ActiveBinding?.DisplayLabel ?? "Core";
        _trayService.UpdateState(hotkeyLabel, s.ShowDynamicCore, anyConflict, ccHotkeyLabel);

        SyncLoopbackActiveState();
        SyncExtendedStripContextFeed();

        if (notifySaved)
        {
            _dynamicCoreWindow.ShowOperationNotification(LocalizationService.Instance.Get("notif.settings_saved"));
        }
        else if (notifyHotkeyConflicts && anyConflict)
        {
            string firstMsg = (!cmdStatus.IsRegistered || cmdStatus.UsedFallback) ? cmdStatus.Message
                : (!ccStatus.IsRegistered || ccStatus.UsedFallback) ? ccStatus.Message
                : (!repoStatus.IsRegistered || repoStatus.UsedFallback) ? repoStatus.Message
                : (s.EnableShelfModule && !shelfStatus.IsRegistered) ? shelfStatus.Message
                : !clipStatus.IsRegistered ? clipStatus.Message
                : wsStatus.Message;
            _dynamicCoreWindow.ShowOperationNotification(
                LocalizationService.Instance.Format("notif.hotkey_conflict", firstMsg),
                CoreNotificationKind.General,
                CoreNotificationPriority.High);
        }
    }

    private async void ReindexAppsWithNotification()
    {
        if (_appIndexer is null) return;
        int count = await _appIndexer.IndexAsync();
        _dynamicCoreWindow?.ShowOperationNotification(LocalizationService.Instance.Format("notif.reindexed", count));
    }

    private void ToggleDynamicCoreVisibility()
    {
        if (_settingsStore is null) return;
        _settingsStore.Update(s => s.ShowDynamicCore = !s.ShowDynamicCore);
        ApplyAllSettings(notifySaved: false);
    }

    private void CycleDynamicCoreMonitor()
    {
        if (_monitorService is null || _settingsStore is null || _dynamicCoreWindow is null) return;
        string? currentDevice = _dynamicCoreWindow.CurrentMonitor?.DeviceName ?? _settingsStore.Current.PreferredMonitorDevice;
        var next = _monitorService.GetNextMonitor(currentDevice);

        _settingsStore.Update(s =>
        {
            s.DynamicCorePlacement = "Specific";
            s.PreferredMonitorDevice = next.DeviceName;
        });

        _dynamicCoreWindow.MoveToMonitor(next);
        ApplyAllSettings(notifySaved: false);
        if (_settingsStore.Current.EnableWallpaperSync && _settingsStore.Current.WallpaperSyncFollowCoreMonitor)
        {
            _ = ThemeManager.Instance.RefreshWallpaperSyncAsync(next.DeviceName, Math.Max(0, next.Index - 1));
        }
        _dynamicCoreWindow.ShowOperationNotification(LocalizationService.Instance.Format("notif.monitor_switched", next.ShortDisplayName));
    }

    private (bool Success, string Message) RouteInternalCommand(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri) || !uri.StartsWith("ik4rus://", StringComparison.OrdinalIgnoreCase))
            return (false, string.Empty);

        string path = uri["ik4rus://".Length..].Trim('/').ToLowerInvariant();
        var loc = LocalizationService.Instance;

        if (path == "settings/themes")
        {
            OpenSettings("themes");
            return (true, string.Empty);
        }

        if (path == "settings/workspaces")
        {
            OpenSettings("workspaces");
            return (true, string.Empty);
        }

        if (path == "workspace-memory/prompt")
        {
            HandleWorkspaceRestorePromptInvocation();
            return (true, loc.IsTurkish ? "Çalışma Alanı Hafızası önizlemesi açıldı" : "Workspace Memory restore preview opened");
        }

        if (path == "settings/shortcuts")
        {
            OpenSettings("shortcuts");
            return (true, string.Empty);
        }

        if (path == "settings/quick_preview")
        {
            OpenSettings("quick_preview");
            return (true, string.Empty);
        }

        if (path == "settings/shelf")
        {
            OpenSettings("shelf");
            return (true, string.Empty);
        }

        if (path == "settings/performance")
        {
            OpenSettings("performance");
            return (true, string.Empty);
        }

        if (path == "settings/advanced")
        {
            OpenSettings("advanced");
            return (true, string.Empty);
        }

        if (path == "automation/undo" && _serviceHub is not null && _settingsStore is not null)
        {
            if (!_serviceHub.HasCreatedAutomationStudio && !_settingsStore.Current.EnableAutomationStudio)
            {
                OpenSettings("advanced");
                return (true, loc.IsTurkish ? "Otomasyon Stüdyosu kapalı — ayarlar açıldı" : "Automation Studio disabled — opened settings");
            }
            var undoRes = _serviceHub.AutomationStudio.UndoLastRunAsync().GetAwaiter().GetResult();
            string msg = undoRes.FoundRun
                ? (loc.IsTurkish ? $"Otomasyon geri alındı ({undoRes.RevertedCount} adım)" : $"Automation undone ({undoRes.RevertedCount} step(s))")
                : (loc.IsTurkish ? "Geri alınacak otomasyon çalıştırması yok" : "No reversible automation run to undo");
            _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.Normal);
            return (undoRes.FoundRun, msg);
        }

        if (path == "performance-overlay/toggle" && _serviceHub is not null && _settingsStore is not null)
        {
            bool nextOn = !_settingsStore.Current.EnablePerformanceOverlay;
            _settingsStore.Update(st => st.EnablePerformanceOverlay = nextOn);
            _serviceHub.PerformanceOverlay.SetEnabled(nextOn);
            ConfigureV3Dev5Services(_settingsStore.Current);
            string msg = nextOn
                ? (loc.IsTurkish ? "Performans Katmanı açıldı" : "Performance Overlay enabled")
                : (loc.IsTurkish ? "Performans Katmanı kapatıldı" : "Performance Overlay disabled");
            _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.Normal);
            return (true, msg);
        }

        if (path == "performance-overlay/restore-input" && _serviceHub is not null && _settingsStore is not null)
        {
            _settingsStore.Update(st => st.PerformanceOverlayClickThrough = false);
            if (_serviceHub.HasCreatedPerformanceOverlay)
                _serviceHub.PerformanceOverlay.RestoreInteractiveInput();
            string msg = loc.IsTurkish
                ? "Performans Katmanı · Etkileşimli mod geri yüklendi"
                : "Performance Overlay · Interactive input restored";
            _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.Normal);
            return (true, msg);
        }

        if (path == "window-peek/cycle" && _serviceHub is not null && _settingsStore is not null)
        {
            if (!_settingsStore.Current.EnableWindowPeek)
            {
                OpenSettings("workspaces");
                return (true, loc.IsTurkish ? "Window Peek kapalı — ayarlar açıldı" : "Window Peek disabled — opened settings");
            }
            CycleWindowPeekFromShortcut();
            return (true, string.Empty);
        }

        if (path == "smart-folders/undo" && _serviceHub is not null && _settingsStore is not null)
        {
            if (!_settingsStore.Current.EnableSmartFolders)
            {
                OpenSettings("shelf");
                return (true, loc.IsTurkish ? "Akıllı Klasörler kapalı — ayarlar açıldı" : "Smart Folders disabled — opened settings");
            }
            var undoRes = _serviceHub.SmartFolders.UndoBatchAsync().GetAwaiter().GetResult();
            string msg = !undoRes.FoundBatch
                ? (loc.IsTurkish ? "Geri alınacak Akıllı Klasörler işlemi yok" : "No Smart Folders batch to undo")
                : (loc.IsTurkish
                    ? $"Akıllı Klasörler geri alma: {undoRes.UndoneCount} geri alındı · {undoRes.ConflictOrFailedCount} çakışma"
                    : $"Smart Folders undo: {undoRes.UndoneCount} restored · {undoRes.ConflictOrFailedCount} conflict(s)");
            _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.Normal);
            return (undoRes.FoundBatch, msg);
        }

        if (path == "quick-wheel/open" && _serviceHub is not null && _settingsStore is not null)
        {
            if (!_settingsStore.Current.EnableQuickWheel)
            {
                OpenSettings("shortcuts");
                return (true, loc.IsTurkish ? "Quick Wheel kapalı — ayarlar açıldı" : "Quick Wheel disabled — opened settings");
            }
            ConfigureV3PointerSuite(_settingsStore.Current);
            NativeMethods.GetCursorPos(out var pt);
            bool opened = _pointerCoordinator?.OpenQuickWheelExplicit(pt.X, pt.Y, Environment.TickCount64) == true;
            return (opened, opened ? string.Empty : (loc.IsTurkish ? "Quick Wheel şu an bastırıldı" : "Quick Wheel suppressed"));
        }

        if (path == "spotlight/trigger" && _serviceHub is not null && _settingsStore is not null)
        {
            if (!_settingsStore.Current.EnableSpotlightCursor)
            {
                OpenSettings("shortcuts");
                return (true, loc.IsTurkish ? "Spotlight İmleç kapalı — ayarlar açıldı" : "Spotlight Cursor disabled — opened settings");
            }
            ConfigureV3PointerSuite(_settingsStore.Current);
            NativeMethods.GetCursorPos(out var pt);
            var mon = _monitorService?.GetCursorMonitor() ?? _monitorService?.GetPrimaryMonitor();
            if (mon is not null)
            {
                bool okSpot = _serviceHub.SpotlightCursor.TriggerExplicitSpotlight(pt.X, pt.Y, mon, Environment.TickCount64);
                return (okSpot, string.Empty);
            }
            return (false, "Monitor unavailable");
        }

        if (path == "layout/undo" && _serviceHub is not null)
        {
            var res = _serviceHub.DesktopLayoutMemory.UndoLastRestore();
            string msg = !res.Enabled
                ? (loc.IsTurkish ? "Masaüstü Düzen Hafızası kapalı" : "Desktop Layout Memory is disabled")
                : (loc.IsTurkish ? $"Düzen geri alındı · {res.AppliedCount}/{res.PlannedCount}" : $"Layout undo · {res.AppliedCount}/{res.PlannedCount}");
            _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.Normal);
            return (res.Enabled, msg);
        }

        if (path == "space/rollback" && _serviceHub is not null && _settingsStore is not null)
        {
            var res = _serviceHub.DesktopSpaces.RollbackLastSwitch(
                applyTheme: themeId => ThemeManager.Instance.SelectTheme(themeId, persist: true, transitionMs: 220),
                applyWidgetLayout: layoutId =>
                {
                    _serviceHub.WidgetLayout.EnsureLayoutExists(layoutId);
                    _serviceHub.WidgetLayout.SwitchLayout(layoutId);
                },
                undoWindowLayout: () => _serviceHub.DesktopLayoutMemory.UndoLastRestore());
            if (res.Success)
            {
                _settingsStore.Update(st => st.ActiveDesktopSpaceId = res.ActiveSpaceId);
                string msg = loc.IsTurkish
                    ? $"Alan geçişi geri alındı · {_serviceHub.DesktopSpaces.GetActiveSpace().Name}"
                    : $"Space rollback · {_serviceHub.DesktopSpaces.GetActiveSpace().Name}";
                _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.Normal);
                return (true, msg);
            }
            return (false, res.Warnings.FirstOrDefault() ?? "No switch to roll back");
        }

        if (path == "gaming/toggle" && _serviceHub is not null && _settingsStore is not null)
        {
            if (!_settingsStore.Current.EnableGamingMode)
            {
                OpenSettings("performance");
                return (true, loc.IsTurkish ? "Oyun Modu kapalı — ayarlar açıldı" : "Gaming Mode disabled — opened settings");
            }
            var status = _serviceHub.GamingMode.IsGamingActive
                ? _serviceHub.GamingMode.DeactivateManual()
                : _serviceHub.GamingMode.ActivateManual();
            string msg = status.IsGamingActive
                ? (loc.IsTurkish ? "Oyun Modu etkinleştirildi" : "Gaming Mode activated")
                : (loc.IsTurkish ? "Oyun Modu kapatıldı (önceki durum geri yüklendi)" : "Gaming Mode deactivated (previous state restored)");
            _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.ProfileSwitched, CoreNotificationPriority.Normal);
            return (true, msg);
        }

        if (path == "ambient/stop" && _serviceHub is not null)
        {
            if (_serviceHub.HasCreatedAmbientLighting)
            {
                _serviceHub.AmbientLighting.StopCaptureSession("StoppedByCommand");
                _ambientSampleTimer?.Stop();
                ThemeManager.Instance.ApplyAmbientLightingPalette(null);
                _dynamicCoreWindow?.UpdateAmbientLightingContext(false);
                _dynamicCoreWindow?.ApplyScopedAlbumPalette(null, AlbumSyncScope.Off);
                string msg = loc.IsTurkish ? "Ortam aydınlatması durduruldu" : "Ambient Lighting stopped";
                _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.ThemeChanged, CoreNotificationPriority.Normal);
                return (true, msg);
            }
            return (true, loc.IsTurkish ? "Ortam aydınlatması zaten kapalı" : "Ambient Lighting is already off");
        }

        if (path == "space/previous" && _serviceHub is not null && _settingsStore is not null)
        {
            var res = _serviceHub.DesktopSpaces.SwitchToPreviousSpace(
                restoreWindowLayout: _serviceHub.DesktopLayoutMemory.IsEnabled,
                applyTheme: themeId => ThemeManager.Instance.SelectTheme(themeId, persist: true, transitionMs: 220),
                applyWidgetLayout: layoutId => _serviceHub.WidgetLayout.SwitchLayout(layoutId),
                applyWindowLayout: layoutId => _serviceHub.DesktopLayoutMemory.RestoreNamedLayout(layoutId),
                ensureWidgetLayout: layoutId => _serviceHub.WidgetLayout.EnsureLayoutExists(layoutId));
            if (res.Success)
            {
                _settingsStore.Update(st => st.ActiveDesktopSpaceId = res.ActiveSpaceId);
                string msg = loc.IsTurkish
                    ? $"Masaüstü Alanı · {_serviceHub.DesktopSpaces.GetActiveSpace().Name}"
                    : $"Desktop Space · {_serviceHub.DesktopSpaces.GetActiveSpace().Name}";
                _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.Normal);
                return (true, msg);
            }
            return (false, res.Warnings.FirstOrDefault() ?? "Desktop Spaces unavailable");
        }

        if (path.StartsWith("theme/", StringComparison.Ordinal))
        {
            string themeId = path["theme/".Length..];
            var applied = ThemeManager.Instance.SelectTheme(themeId, persist: true, transitionMs: 300);
            string msg = loc.IsTurkish ? $"Tema · {applied.GetDisplayName(true)}" : $"Theme · {applied.GetDisplayName(false)}";
            _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.ThemeChanged, CoreNotificationPriority.Normal);
            return (true, string.Empty);
        }

        if (path.StartsWith("audio/volume/", StringComparison.Ordinal) &&
            int.TryParse(path["audio/volume/".Length..], out int pct) &&
            _audioControlService is not null)
        {
            int clamped = Math.Clamp(pct, 0, 100);
            if (_audioControlService.SetMasterVolumePercent(clamped))
            {
                _dynamicCoreWindow?.UpdateVolumeDisplay(clamped, _audioControlService.IsMasterMuted, showTransientOsd: true);
                _controlCenterWindow?.SyncMasterVolumeExternal(clamped, _audioControlService.IsMasterMuted);
                return (true, string.Empty);
            }
            return (false, "Audio unavailable");
        }

        if (path == "audio/mute" && _audioControlService is not null)
        {
            var (muted, ok) = _audioControlService.ToggleMasterMute();
            if (ok)
            {
                _dynamicCoreWindow?.UpdateVolumeDisplay(_audioControlService.MasterVolumePercent, muted, showTransientOsd: true);
                _controlCenterWindow?.SyncMasterVolumeExternal(_audioControlService.MasterVolumePercent, muted);
                return (true, string.Empty);
            }
            return (false, "Audio unavailable");
        }

        if ((path == "audio/focus/toggle" || path == "audio/focus/duck" || path == "audio/focus/restore") && _serviceHub is not null && _settingsStore is not null)
        {
            if (path == "audio/focus/restore")
            {
                int restored = _serviceHub.AudioFocus.RestoreAllDuckedSessions();
                return (true, loc.IsTurkish ? $"Audio Focus · {restored} oturum geri yüklendi" : $"Audio Focus · {restored} session(s) restored");
            }

            if (!_settingsStore.Current.EnableAudioFocus)
            {
                _settingsStore.Update(st => st.EnableAudioFocus = true);
                ApplyAllSettings(notifySaved: false);
            }
            var stAfter = path == "audio/focus/duck"
                ? _serviceHub.AudioFocus.SetManualDucking(true)
                : _serviceHub.AudioFocus.ToggleManualDucking();
            string msg = stAfter.IsDuckingActive
                ? (loc.IsTurkish ? $"Audio Focus · -{_settingsStore.Current.AudioFocusDuckReductionPercent}% ({stAfter.DuckedSessionCount})" : $"Audio Focus · -{_settingsStore.Current.AudioFocusDuckReductionPercent}% ({stAfter.DuckedSessionCount})")
                : (loc.IsTurkish ? "Audio Focus · Normal sesler" : "Audio Focus · Restored");
            _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.Normal);
            return (true, msg);
        }

        if ((path == "audio/mic-mute" || path == "audio/mic-unmute") && _audioControlService is not null)
        {
            bool targetMute = path == "audio/mic-mute";
            bool ok = _audioControlService.SetDefaultMicrophoneMute(targetMute);
            if (ok)
            {
                string msg = targetMute
                    ? (loc.IsTurkish ? "Mikrofon kapatıldı" : "Microphone muted")
                    : (loc.IsTurkish ? "Mikrofon açıldı" : "Microphone unmuted");
                _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.MicrophoneToggled, CoreNotificationPriority.High);
                PushLiveExtendedStripContext();
                return (true, string.Empty);
            }
            return (false, "Microphone unavailable");
        }

        if (path == "system-monitor" || path == "control-center")
        {
            ToggleControlCenter();
            return (true, string.Empty);
        }

        if (path == "shelf")
        {
            ToggleShelf();
            return (true, string.Empty);
        }

        if (path.StartsWith("shelf/switch/", StringComparison.Ordinal))
        {
            string targetId = Uri.UnescapeDataString(uri["ik4rus://shelf/switch/".Length..]);
            var sw = EnsureShelfWindow();
            if (_shelfService is not null && _shelfService.SwitchShelf(targetId))
            {
                if (!sw.IsShelfOpen) sw.OpenShelf(_monitorService!.ResolveTargetMonitor("Cursor", string.Empty));
                string msg = loc.IsTurkish ? $"Aktif Raf · {_shelfService.ActiveShelf.Name}" : $"Active Shelf · {_shelfService.ActiveShelf.Name}";
                _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.ShelfItemAdded, CoreNotificationPriority.Normal);
                return (true, msg);
            }
            return (false, "Shelf not found");
        }

        if (path.StartsWith("shelf/new/", StringComparison.Ordinal))
        {
            string newName = Uri.UnescapeDataString(uri["ik4rus://shelf/new/".Length..]).Trim();
            var sw = EnsureShelfWindow();
            if (_shelfService is not null && !string.IsNullOrWhiteSpace(newName))
            {
                var created = _shelfService.CreateShelf(newName, isPinnedShelf: false, activate: true);
                if (!sw.IsShelfOpen) sw.OpenShelf(_monitorService!.ResolveTargetMonitor("Cursor", string.Empty));
                string msg = loc.IsTurkish ? $"Yeni Raf · {created.Name}" : $"New Shelf · {created.Name}";
                _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.ShelfItemAdded, CoreNotificationPriority.Normal);
                return (true, msg);
            }
            return (false, "Invalid shelf name");
        }

        if (path == "clipboard")
        {
            ToggleClipboard();
            return (true, string.Empty);
        }

        if (path.StartsWith("clipboard/to-shelf/", StringComparison.Ordinal))
        {
            string clipId = Uri.UnescapeDataString(uri["ik4rus://clipboard/to-shelf/".Length..]);
            var entry = _clipboardService?.Items.FirstOrDefault(i => string.Equals(i.Id, clipId, StringComparison.OrdinalIgnoreCase));
            if (entry is not null && RouteClipboardEntryToActiveShelf(entry))
                return (true, "Sent to active shelf");
            return (false, "Clipboard item unavailable");
        }

        if (path == "lyrics" || path == "sarki-sozu")
        {
            ToggleLyricsOverlay();
            return (true, string.Empty);
        }

        if (path == "downloads" || path == "indirilenler")
        {
            ToggleDownloadsWindow();
            return (true, string.Empty);
        }

        if (path == "notifications" || path == "bildirimler")
        {
            ToggleNotificationHub();
            return (true, string.Empty);
        }

        if (path == "notifications/quiet" && _serviceHub is not null && _settingsStore is not null)
        {
            bool next = !_serviceHub.NotificationHub.Config.ManualQuietMode;
            _serviceHub.NotificationHub.SetManualQuietMode(next);
            _settingsStore.Update(st => st.NotificationHubManualQuietMode = next);
            string msg = next
                ? (loc.IsTurkish ? "Bildirimler · Sessiz Mod AÇIK" : "Notifications · Quiet Mode ON")
                : (loc.IsTurkish ? "Bildirimler · Sessiz Mod KAPALI" : "Notifications · Quiet Mode OFF");
            _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.High);
            return (true, msg);
        }

        if (path == "switcher" || path == "app-switcher")
        {
            ToggleAppSwitcher();
            return (true, string.Empty);
        }

        if (path == "dock/toggle" && _settingsStore is not null)
        {
            bool nextDock = !_settingsStore.Current.EnableStandaloneDock;
            _settingsStore.Update(st => st.EnableStandaloneDock = nextDock);
            ApplyStandaloneDockSettings(_settingsStore.Current);
            string msg = nextDock
                ? (loc.IsTurkish ? "IK4RUS Dock etkinleştirildi" : "IK4RUS Standalone Dock enabled")
                : (loc.IsTurkish ? "IK4RUS Dock gizlendi (varsayılan kapalı)" : "IK4RUS Standalone Dock disabled");
            _dynamicCoreWindow?.ShowOperationNotification(msg);
            return (true, msg);
        }

        if (path == "pip/foreground")
        {
            LaunchUniversalPipForForeground();
            return (true, string.Empty);
        }

        if (path == "pip/restore-input" && _serviceHub is not null)
        {
            int count = _serviceHub.UniversalPip.DisableClickThroughAll();
            string msg = loc.IsTurkish
                ? $"Universal PiP · {count} pencere tekrar tıklanabilir"
                : $"Universal PiP · Restored input on {count} window(s)";
            _dynamicCoreWindow?.ShowOperationNotification(msg);
            return (true, msg);
        }

        if (path == "pip/close-all" && _serviceHub is not null)
        {
            _serviceHub.UniversalPip.CloseAll("CommandSpace");
            return (true, "Closed all PiP windows");
        }

        if (path == "capture" || path == "screen-capture")
        {
            OpenCaptureStudio();
            return (true, string.Empty);
        }

        if (path == "recorder" || path == "screen-recorder")
        {
            OpenRecorderStudio();
            return (true, string.Empty);
        }

        if (path == "replay/save")
        {
            _ = SaveInstantReplayFromShortcutAsync();
            return (true, string.Empty);
        }

        if (path == "workspaces" || path == "workspace")
        {
            ToggleWorkspaces();
            return (true, string.Empty);
        }

        if (path.StartsWith("workspace/", StringComparison.Ordinal))
        {
            string wsKey = path["workspace/".Length..];
            var wsSvc = EnsureWorkspaceService();
            var ws = wsSvc.FindByIdOrName(wsKey);
            if (ws is not null && _monitorService is not null)
            {
                _ = Task.Run(async () =>
                {
                    var res = await wsSvc.ActivateWorkspaceAsync(ws, _monitorService.GetMonitors(), dryRun: false);
                    _ = Dispatcher.BeginInvoke(() => _dynamicCoreWindow?.ShowOperationNotification(
                        $"Workspace · {ws.Name} ({res.ActivatedCount})",
                        CoreNotificationKind.WorkspaceActivated,
                        CoreNotificationPriority.High));
                });
                return (true, string.Empty);
            }
            ToggleWorkspaces();
            return (true, string.Empty);
        }

        // Command Space 3.0 centralized service commands (profiles, focus, timer, task, note, widget, weather, calendar, window switch)
        if (_serviceHub is not null)
        {
            var routed = CommandSpace3Router.TryRouteServiceCommand(
                uri,
                _serviceHub,
                addWidgetCallback: typeId =>
                {
                    var mgr = EnsureDesktopCanvasManager();
                    var mon = _dynamicCoreWindow?.CurrentMonitor ?? _monitorService?.GetPrimaryMonitor();
                    if (mgr is not null && mon is not null)
                    {
                        mgr.Controller.AddWidget(typeId, mon.DeviceName, 72, 72);
                        mgr.EnsureSurfacesIfNeeded();
                    }
                },
                openSettingsTabCallback: tab => OpenSettings(tab));
            if (routed.Handled)
                return (routed.Success, routed.Message);
        }

        return (false, string.Empty);
    }

    private void ApplySmartProfile(SmartProfileDefinition profile)
    {
        if (_settingsStore is null) return;
        _settingsStore.Update(s =>
        {
            s.ActiveProfileId = profile.Id;
            if (!string.IsNullOrWhiteSpace(profile.ThemeId)) s.SelectedThemeId = profile.ThemeId;
            if (!string.IsNullOrWhiteSpace(profile.DynamicCoreMode)) s.DynamicCoreDisplayMode = profile.DynamicCoreMode;
            s.PerformanceProfile = profile.PerformanceMode.ToString();
            if (!string.IsNullOrWhiteSpace(profile.LayoutId)) s.ActiveLayoutId = profile.LayoutId;
            if (!string.IsNullOrWhiteSpace(profile.VisualizerPresetId)) s.ActiveVisualizerPresetId = profile.VisualizerPresetId;
            if (!string.IsNullOrWhiteSpace(profile.AnimationStyle)) s.ThemeAnimationStyle = profile.AnimationStyle;
        });
        ThemeManager.Instance.SelectTheme(profile.ThemeId, persist: false, transitionMs: 260);
        if (!string.IsNullOrWhiteSpace(profile.AnimationStyle))
        {
            ThemeManager.Instance.ConfigureStudio2Preferences(animationStyle: profile.AnimationStyle, persist: false, transitionMs: 120);
        }
        if (_serviceHub is not null && !string.IsNullOrWhiteSpace(profile.VisualizerPresetId))
        {
            if (_serviceHub.VisualizerPresets.SelectActivePreset(profile.VisualizerPresetId))
                _dynamicCoreWindow?.ApplyVisualizerPreset(_serviceHub.VisualizerPresets.ActivePreset);
        }
        _dynamicCoreWindow?.ApplyDynamicCore2Options(
            DynamicCoreLayoutResolver.ParseMode(profile.DynamicCoreMode),
            DynamicCoreLayoutResolver.ParsePausedPolicy(_settingsStore.Current.DynamicCorePausedMediaPolicy),
            _settingsStore.Current.DynamicCoreFloatingLeftDip,
            _settingsStore.Current.DynamicCoreFloatingTopDip,
            _settingsStore.Current.DynamicCoreFloatingEdgeSnap);
        _dynamicCoreWindow?.SetGamingProfileSuppressed(profile.EnableGamingSuppression);
        if (!string.IsNullOrWhiteSpace(profile.LayoutId))
            _serviceHub?.WidgetLayout.SwitchLayout(profile.LayoutId);
        if (_serviceHub is not null && _monitorService is not null)
        {
            var mon = _dynamicCoreWindow?.CurrentMonitor ?? _monitorService.GetPrimaryMonitor();
            var existingWp = _serviceHub.Wallpapers.GetForMonitor(mon.DeviceName);
            if (existingWp.UserExplicitlyEnabledLive)
            {
                if (!string.IsNullOrWhiteSpace(profile.WallpaperPresetId))
                {
                    var preset = _serviceHub.WallpaperStudio.GetPresets().FirstOrDefault(p => p.Id.Equals(profile.WallpaperPresetId, StringComparison.OrdinalIgnoreCase));
                    if (preset is not null)
                    {
                        _serviceHub.WallpaperStudio.ApplyMonitorConfig(new MonitorWallpaperConfig
                        {
                            MonitorDevice = mon.DeviceName,
                            Kind = preset.Kind,
                            SourcePath = preset.SourcePath,
                            FitMode = preset.FitMode,
                            MaxFps = preset.MaxFps,
                            AudioMuted = preset.AudioMuted,
                            EnableSubtleParallax = preset.EnableSubtleParallax,
                            EnableWallpaperSync = preset.EnableWallpaperSync,
                            SlideshowIntervalSeconds = preset.SlideshowIntervalSeconds,
                            SlideshowShuffle = preset.SlideshowShuffle,
                            TimeOfDayPaths = new Dictionary<string, string>(preset.TimeOfDayPaths ?? [], StringComparer.OrdinalIgnoreCase),
                            UserExplicitlyEnabledLive = true
                        });
                    }
                }
                else
                {
                    _serviceHub.WallpaperStudio.ApplyProfileWallpaper(profile.Id, mon.DeviceName, userOptedInLive: true);
                }
            }
        }
    }

    private void OpenSettings(string? initialTab = null)
    {
        if (_settingsStore is null || _monitorService is null || _hotkeyService is null || _appIndexer is null)
            return;

        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(
                _settingsStore,
                _monitorService,
                _hotkeyService,
                _appIndexer,
                () => _commandSpaceWindow?.DwmBackdropStatus,
                _serviceHub)
            {
                ActiveMonitorProvider = () => _dynamicCoreWindow?.CurrentMonitor ?? _monitorService.GetPrimaryMonitor()
            };
            _settingsWindow.SettingsApplied += () => ApplyAllSettings(notifySaved: true);
            _settingsWindow.LiveBackdropPreviewRequested += () =>
            {
                var cmd = EnsureCommandSpaceWindow();
                cmd.ApplyVisualAppearanceFromSettings();
                if (!cmd.IsCommandSpaceOpen) cmd.OpenOverlay();
            };
            _settingsWindow.ReindexRequested += ReindexAppsWithNotification;
            _settingsWindow.NotificationRequested += msg => _dynamicCoreWindow?.ShowOperationNotification(msg);
            _settingsWindow.OpenNotificationHubRequested += ToggleNotificationHub;
            _settingsWindow.OpenAppSwitcherRequested += ToggleAppSwitcher;
            _settingsWindow.OpenCaptureStudioRequested += OpenCaptureStudio;
            _settingsWindow.OpenRecorderStudioRequested += OpenRecorderStudio;
            _settingsWindow.OpenDownloadsRequested += ToggleDownloadsWindow;
            _settingsWindow.OpenLyricsOverlayRequested += ToggleLyricsOverlay;
            _settingsWindow.CoreMonitorSelected += monitor =>
            {
                _dynamicCoreWindow?.MoveToMonitor(monitor);
                _dynamicCoreWindow?.ShowOperationNotification(LocalizationService.Instance.Format("notif.monitor_switched", monitor.ShortDisplayName));
            };
            _settingsWindow.Closing += (_, args) =>
            {
                if (!Dispatcher.HasShutdownStarted)
                {
                    args.Cancel = true;
                    _settingsWindow.Hide();
                }
            };
        }

        _settingsWindow.LoadFromCurrentSettings();
        if (!string.IsNullOrEmpty(initialTab)) _settingsWindow.SelectTab(initialTab);
        if (!_settingsWindow.IsVisible) _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void HandleWorkspaceRestorePromptStartup(string[] args)
    {
        if (_serviceHub is null) return;
        WorkspaceMemoryStartupCoordinator.EvaluateStartupPrompt(
            _serviceHub.WorkspaceMemory,
            args,
            liveWindows: null,
            openPromptUi: _ =>
            {
                OpenSettings("workspaces");
                _settingsWindow?.ShowWorkspaceRestoreStartupPrompt();
            });
    }

    private void HandleWorkspaceRestorePromptInvocation()
    {
        if (_serviceHub is null) return;
        WorkspaceMemoryStartupCoordinator.EvaluatePromptInvocation(
            _serviceHub.WorkspaceMemory,
            liveWindows: null,
            openPromptUi: _ =>
            {
                OpenSettings("workspaces");
                _settingsWindow?.ShowWorkspaceRestoreStartupPrompt();
            });
    }

    private void HandleExplorerShellCommand(ExplorerShellCommand cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd.TargetPath)) return;
        switch (cmd.Action)
        {
            case ExplorerShellActionKind.AddToShelf:
                var sw = EnsureShelfWindow();
                _shelfService?.AddPaths([cmd.TargetPath]);
                if (!sw.IsShelfOpen) sw.OpenShelf(_monitorService!.GetPrimaryMonitor());
                break;

            case ExplorerShellActionKind.QuickPreview:
                if (_settingsStore?.Current.EnableQuickPreview == true)
                {
                    _ = ToggleQuickPreviewPathAsync(cmd.TargetPath);
                }
                break;

            case ExplorerShellActionKind.SetWallpaper:
                if (_serviceHub is not null)
                {
                    var mon = _monitorService!.GetPrimaryMonitor();
                    var kind = Path.GetExtension(cmd.TargetPath).Equals(".gif", StringComparison.OrdinalIgnoreCase)
                        ? Core.Services.WallpaperKind.AnimatedGif
                        : Path.GetExtension(cmd.TargetPath).ToLowerInvariant() is ".mp4" or ".wmv" or ".mov" or ".avi" or ".m4v"
                            ? Core.Services.WallpaperKind.Video
                            : Core.Services.WallpaperKind.StaticImage;
                    var res = _serviceHub.WallpaperStudio.ApplyMonitorConfig(new Core.Services.MonitorWallpaperConfig
                    {
                        MonitorDevice = mon.DeviceName,
                        Kind = kind,
                        SourcePath = cmd.TargetPath,
                        AudioMuted = true,
                        UserExplicitlyEnabledLive = true
                    });
                    if (res.IsValid) _dynamicCoreWindow?.ShowOperationNotification($"Wallpaper · {Path.GetFileName(cmd.TargetPath)}");
                    else _dynamicCoreWindow?.ShowOperationNotification(res.ErrorMessageTr);
                }
                break;

            case ExplorerShellActionKind.OpenTheme:
                if (_serviceHub is not null)
                {
                    var imp = Ik4rusPackageService.ImportPackageFile(cmd.TargetPath, _serviceHub);
                    if (imp.IsValid && !string.IsNullOrWhiteSpace(imp.ImportedId))
                    {
                        ThemeManager.Instance.SelectTheme(imp.ImportedId, persist: true, transitionMs: 220);
                        _dynamicCoreWindow?.ShowOperationNotification(imp.Message, CoreNotificationKind.ThemeChanged);
                    }
                    else
                    {
                        _dynamicCoreWindow?.ShowOperationNotification(imp.Message);
                    }
                }
                break;
        }
    }

    private void ConfigureV3PointerSuite(AppSettings s)
    {
        if (_serviceHub is null || _monitorService is null || _focusGuard is null) return;

        bool anyPointerFeature = s.EnableQuickWheel || s.EnableMouseGestures || s.EnableSmartCorners || s.EnableSpotlightCursor;

        if (!anyPointerFeature)
        {
            if (_serviceHub.HasCreatedPointerServices)
            {
                _serviceHub.QuickWheel.SetEnabled(false);
                _serviceHub.MouseGestures.Configure(false);
                _serviceHub.SmartCorners.SetEnabled(false);
                _serviceHub.SpotlightCursor.SetEnabled(false);
            }
            _pointerCoordinator?.Stop();
            _quickWheelOverlayWindow?.HideOverlay(immediate: true);
            _spotlightCursorOverlayWindow?.HideOverlay(immediate: true);
            return;
        }

        _serviceHub.QuickWheel.SetEnabled(s.EnableQuickWheel);
        _serviceHub.MouseGestures.Configure(s.EnableMouseGestures);
        _serviceHub.SmartCorners.SetEnabled(s.EnableSmartCorners);
        _serviceHub.SpotlightCursor.SetEnabled(s.EnableSpotlightCursor);

        if (s.EnableQuickWheel)
        {
            _quickWheelOverlayWindow ??= new QuickWheelOverlayWindow(_serviceHub.QuickWheel);
            _quickWheelOverlayWindow.Configure(s.ReduceMotion);
        }
        else
        {
            _quickWheelOverlayWindow?.HideOverlay(immediate: true);
        }

        if (s.EnableSpotlightCursor)
        {
            _spotlightCursorOverlayWindow ??= new SpotlightCursorOverlayWindow(_serviceHub.SpotlightCursor);
            _spotlightCursorOverlayWindow.Configure(s.ReduceMotion);
        }
        else
        {
            _spotlightCursorOverlayWindow?.HideOverlay(immediate: true);
        }

        if (_pointerCoordinator is null)
        {
            var env = new Win32PointerEnvironmentProvider(
                _monitorService,
                _focusGuard,
                () => string.Equals(_serviceHub.Profiles.ActiveProfile.Id, "gaming", StringComparison.OrdinalIgnoreCase) ||
                      (_serviceHub.HasCreatedGamingMode && _serviceHub.GamingMode.IsGamingActive));
            var bridge = new AppPointerActionBridge(this);
            var safeAppUrl = new Win32SafeAppAndUrlAdapter();
            var executor = new ValidatedPointerActionExecutor(
                ik4rusAdapter: bridge,
                mediaAdapter: bridge,
                appLauncher: safeAppUrl,
                urlOpener: safeAppUrl,
                hotkeySender: new Win32SafeHotkeySender());

            _pointerCoordinator = new SharedPointerCoordinator(
                new Win32MouseHookSource(),
                env,
                _serviceHub.QuickWheel,
                _serviceHub.MouseGestures,
                _serviceHub.SmartCorners,
                _serviceHub.SpotlightCursor,
                executor,
                Dispatcher,
                isAppPointerSuppressed: proc =>
                    _serviceHub.HasCreatedShortcutAppRules &&
                    _serviceHub.ShortcutAppRules.ShouldSuspendPointerTriggers(proc, out _));

            _pointerCoordinator.QuickWheelSessionOpened += mon =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_serviceHub?.QuickWheel.IsEnabled == true)
                    {
                        _quickWheelOverlayWindow ??= new QuickWheelOverlayWindow(_serviceHub.QuickWheel);
                        _quickWheelOverlayWindow.Configure(_settingsStore?.Current.ReduceMotion ?? false);
                        _quickWheelOverlayWindow.ShowForActiveSession(mon);
                    }
                });
            };

            _pointerCoordinator.QuickWheelActionInvoked += res =>
            {
                if (res.Outcome is QuickWheelInvokeOutcome.BlockedBySafety or QuickWheelInvokeOutcome.ExecutionFailed)
                {
                    Dispatcher.BeginInvoke(() =>
                        _dynamicCoreWindow?.ShowOperationNotification($"Quick Wheel · {res.Reason}", CoreNotificationKind.General, CoreNotificationPriority.Normal));
                }
            };
        }

        _pointerCoordinator.RefreshHookState();
    }

    private void RegisterDefaultDynamicCoreQuickControls()
    {
        if (_dynamicCoreWindow is null) return;
        _dynamicCoreWindow.RegisterOrUpdateQuickControl(new DynamicCoreQuickControl
        {
            Id = "spaces",
            LabelTr = "Alanlar",
            LabelEn = "Spaces",
            ActionUri = "ik4rus://settings/workspaces",
            Order = 1
        });
        _dynamicCoreWindow.RegisterOrUpdateQuickControl(new DynamicCoreQuickControl
        {
            Id = "gaming",
            LabelTr = "Oyun Modu",
            LabelEn = "Gaming Mode",
            ActionUri = "ik4rus://gaming/toggle",
            Order = 2
        });
        _dynamicCoreWindow.RegisterOrUpdateQuickControl(new DynamicCoreQuickControl
        {
            Id = "wallpaper",
            LabelTr = "Duvar Kâğıdı",
            LabelEn = "Wallpaper",
            ActionUri = "ik4rus://settings/appearance",
            Order = 3
        });
        _dynamicCoreWindow.RegisterOrUpdateQuickControl(new DynamicCoreQuickControl
        {
            Id = "notifications",
            LabelTr = "Bildirimler",
            LabelEn = "Notifications",
            ActionUri = "ik4rus://notifications",
            Order = 4
        });
    }

    private void ConfigureV3Dev3Services(AppSettings s)
    {
        if (_serviceHub is null || _monitorService is null || _focusGuard is null) return;

        // 1. Gaming Mode (#4): zero foreground polling when disabled or ManualOnly
        if (s.EnableGamingMode)
        {
            var gm = _serviceHub.GamingMode;
            if (!_gamingEventsWired)
            {
                _gamingEventsWired = true;
                gm.StateChanged += st =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        _pointerCoordinator?.SetGamingSuspended(st.PointerHooksSuspended);
                        _shortcutSuppressionCoordinator?.SetGamingModeActive(st.IsGamingActive);
                        _dynamicCoreWindow?.SetGamingProfileSuppressed(st.DynamicCoreHidden);
                        _dynamicCoreWindow?.RegisterOrUpdateQuickControl(new DynamicCoreQuickControl
                        {
                            Id = "gaming",
                            LabelTr = st.IsGamingActive ? "Oyun Modu (Aktif)" : "Oyun Modu",
                            LabelEn = st.IsGamingActive ? "Gaming (Active)" : "Gaming Mode",
                            ActionUri = "ik4rus://gaming/toggle",
                            IsActive = st.IsGamingActive,
                            Order = 2
                        });
                        SyncLoopbackActiveState();
                        SyncExtendedStripContextFeed();
                    });
                };
            }

            gm.SetEnabled(true);
            var gmCfg = gm.GetConfig();
            bool needsForegroundMonitor = gmCfg.DetectionMode != GamingDetectionMode.ManualOnly;
            if (needsForegroundMonitor)
            {
                _gamingForegroundProbe ??= new Win32GamingForegroundProbe(_monitorService, _focusGuard);
                if (_gamingModeMonitorTimer is null)
                {
                    _gamingModeMonitorTimer = new DispatcherTimer(DispatcherPriority.Background)
                    {
                        Interval = TimeSpan.FromSeconds(2)
                    };
                    _gamingModeMonitorTimer.Tick += (_, _) =>
                    {
                        if (_serviceHub?.HasCreatedGamingMode == true && _serviceHub.GamingMode.IsEnabled && _gamingForegroundProbe is not null)
                        {
                            _serviceHub.GamingMode.EvaluateForeground(_gamingForegroundProbe.ProbeForeground());
                        }
                    };
                }
                if (!_gamingModeMonitorTimer.IsEnabled)
                    _gamingModeMonitorTimer.Start();
            }
            else
            {
                _gamingModeMonitorTimer?.Stop();
            }
        }
        else
        {
            _gamingModeMonitorTimer?.Stop();
            if (_serviceHub.HasCreatedGamingMode)
            {
                _serviceHub.GamingMode.SetEnabled(false);
                _pointerCoordinator?.SetGamingSuspended(false);
                _shortcutSuppressionCoordinator?.SetGamingModeActive(false);
            }
        }

        // 2. Ambient Lighting (#13): NEVER auto-starts capture! Only wires indicator/timer when user explicitly started a session.
        if (s.EnableAmbientLighting || _serviceHub.HasCreatedAmbientLighting)
        {
            var amb = _serviceHub.AmbientLighting;
            if (!_ambientEventsWired)
            {
                _ambientEventsWired = true;
                amb.ActiveIndicatorChanged += (active, monLabel) =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        _dynamicCoreWindow?.UpdateAmbientLightingContext(active, monLabel);
                        if (active)
                        {
                            if (_ambientSampleTimer is null)
                            {
                                _ambientSampleTimer = new DispatcherTimer(DispatcherPriority.Background)
                                {
                                    Interval = amb.SampleInterval
                                };
                                _ambientSampleTimer.Tick += (_, _) =>
                                {
                                    if (_serviceHub?.HasCreatedAmbientLighting == true && _serviceHub.AmbientLighting.ShouldContinueSamplingTimer)
                                        _serviceHub.AmbientLighting.SampleOnce();
                                    else
                                        _ambientSampleTimer?.Stop();
                                };
                            }
                            _ambientSampleTimer.Interval = amb.SampleInterval;
                            if (!_ambientSampleTimer.IsEnabled)
                                _ambientSampleTimer.Start();
                        }
                        else
                        {
                            if (!amb.ShouldContinueSamplingTimer)
                                _ambientSampleTimer?.Stop();
                            ThemeManager.Instance.ApplyAmbientLightingPalette(null);
                            if (amb.GetConfig().Scope == AmbientLightingScope.DynamicCore)
                                _dynamicCoreWindow?.ApplyScopedAlbumPalette(null, AlbumSyncScope.Off);
                        }
                    });
                };
                amb.SnapshotUpdated += snap =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var scope = amb.GetConfig().Scope;
                        if (snap.Status == AmbientLightingStatus.Active && snap.DerivedPalette is not null)
                        {
                            if (scope == AmbientLightingScope.WholeApp)
                                ThemeManager.Instance.ApplyAmbientLightingPalette(snap.DerivedPalette, transitionMs: 360);
                            else if (scope == AmbientLightingScope.DynamicCore)
                                _dynamicCoreWindow?.ApplyScopedAlbumPalette(snap.DerivedPalette, AlbumSyncScope.DynamicCore);
                        }
                        else
                        {
                            ThemeManager.Instance.ApplyAmbientLightingPalette(null, transitionMs: 260);
                            if (scope == AmbientLightingScope.DynamicCore)
                                _dynamicCoreWindow?.ApplyScopedAlbumPalette(null, AlbumSyncScope.Off);
                        }
                    });
                };
            }

            if (!s.EnableAmbientLighting)
            {
                _ambientSampleTimer?.Stop();
                amb.SetEnabled(false);
                ThemeManager.Instance.ApplyAmbientLightingPalette(null);
                _dynamicCoreWindow?.UpdateAmbientLightingContext(false);
            }
            else
            {
                if (!amb.IsEnabled)
                {
                    // Sync persisted opt-in enablement ONLY — NEVER auto-start capture without explicit StartCaptureSession consent!
                    amb.SetEnabled(true);
                }
                if (_ambientSampleTimer is not null)
                    _ambientSampleTimer.Interval = amb.SampleInterval;
            }
        }
    }

    private sealed class AppPointerActionBridge(App app) : IIk4rusCommandAdapter, IMediaActionAdapter
    {
        public bool ExecuteIk4rusAction(string actionId, out string? error)
        {
            error = null;
            string id = (actionId ?? string.Empty).Trim().ToLowerInvariant();
            app.Dispatcher.BeginInvoke(() =>
            {
                switch (id)
                {
                    case "command-space": app.ToggleCommandSpace(); break;
                    case "control-center": app.ToggleControlCenter(); break;
                    case "app-switcher": app.ToggleAppSwitcher(); break;
                    case "workspaces": app.ToggleWorkspaces(); break;
                    case "settings": app.OpenSettings(); break;
                    case "shelf": app.ToggleShelf(); break;
                    case "clipboard": app.ToggleClipboard(); break;
                    case "downloads": app.ToggleDownloadsWindow(); break;
                    case "notifications": app.ToggleNotificationHub(); break;
                    case "capture": app.OpenCaptureStudio(); break;
                    case "recorder": app.OpenRecorderStudio(); break;
                    case "replay-save": app.RouteInternalCommand("ik4rus://replay/save"); break;
                    case "pip": app.RouteInternalCommand("ik4rus://pip/foreground"); break;
                    case "lyrics": app.ToggleLyricsOverlay(); break;
                    case "focus-toggle": app._serviceHub?.FocusOrchestrator.StartWorkSession(new FocusStartOptions(WorkMinutes: 25)); break;
                    case "desktop-widgets-toggle": app.ToggleDesktopCanvasEditMode(); break;
                    case "layout-undo": app.RouteInternalCommand("ik4rus://layout/undo"); break;
                    case "space-previous": app.RouteInternalCommand("ik4rus://space/previous"); break;
                    case "quick-wheel": app.RouteInternalCommand("ik4rus://quick-wheel/open"); break;
                    case "spotlight-cursor": app.RouteInternalCommand("ik4rus://spotlight/trigger"); break;
                }
            });
            return true;
        }

        public bool SwitchDesktopSpace(string spaceId, out string? error)
        {
            error = null;
            if (app._serviceHub is null || app._settingsStore is null)
            {
                error = "HubUnavailable";
                return false;
            }
            app.Dispatcher.BeginInvoke(() =>
            {
                var res = app._serviceHub.DesktopSpaces.SwitchToSpace(
                    spaceId,
                    restoreWindowLayout: app._serviceHub.DesktopLayoutMemory.IsEnabled,
                    applyTheme: themeId => ThemeManager.Instance.SelectTheme(themeId, persist: true, transitionMs: 220),
                    applyWidgetLayout: layoutId => app._serviceHub.WidgetLayout.SwitchLayout(layoutId),
                    applyWindowLayout: layoutId => app._serviceHub.DesktopLayoutMemory.RestoreNamedLayout(layoutId),
                    ensureWidgetLayout: layoutId => app._serviceHub.WidgetLayout.EnsureLayoutExists(layoutId));
                if (res.Success)
                {
                    app._settingsStore.Update(st => st.ActiveDesktopSpaceId = res.ActiveSpaceId);
                    app._dynamicCoreWindow?.ShowOperationNotification($"Space · {app._serviceHub.DesktopSpaces.GetActiveSpace().Name}");
                }
            });
            return true;
        }

        public bool RestoreLayoutSlot(string slotTarget, out string? error)
        {
            error = null;
            if (app._serviceHub is null || !app._serviceHub.DesktopLayoutMemory.IsEnabled)
            {
                error = "DesktopLayoutMemoryDisabled";
                return false;
            }
            app.Dispatcher.BeginInvoke(() =>
            {
                if (int.TryParse(slotTarget, out int slot) && slot is >= 1 and <= 3)
                    app._serviceHub.DesktopLayoutMemory.RestoreQuickSlot(slot);
                else
                    app._serviceHub.DesktopLayoutMemory.RestoreNamedLayout(slotTarget);
            });
            return true;
        }

        public bool ExecuteMediaCommand(string mediaCommand, out string? error)
        {
            error = null;
            string cmd = (mediaCommand ?? string.Empty).Trim().ToLowerInvariant();
            app.Dispatcher.BeginInvoke(() =>
            {
                switch (cmd)
                {
                    case "play-pause": _ = app._serviceHub?.Media.TogglePlayPauseAsync(); break;
                    case "next": _ = app._serviceHub?.Media.NextTrackAsync(); break;
                    case "previous": _ = app._serviceHub?.Media.PreviousTrackAsync(); break;
                    case "mute": app.RouteInternalCommand("ik4rus://audio/mute"); break;
                    case "volume-up":
                        if (app._audioControlService is not null)
                            app.RouteInternalCommand($"ik4rus://audio/volume/{Math.Min(100, app._audioControlService.MasterVolumePercent + 5)}");
                        break;
                    case "volume-down":
                        if (app._audioControlService is not null)
                            app.RouteInternalCommand($"ik4rus://audio/volume/{Math.Max(0, app._audioControlService.MasterVolumePercent - 5)}");
                        break;
                }
            });
            return true;
        }
    }

    private void ConfigureV3Dev4Services(AppSettings s)
    {
        if (_serviceHub is null) return;

        // Window Peek (#7): lazy — zero overlay/timer/subscription when OFF
        if (s.EnableWindowPeek)
        {
            var peekSvc = _serviceHub.WindowPeek;
            if (!peekSvc.IsEnabled) peekSvc.SetEnabled(true);
            if (!_windowPeekEventsWired)
            {
                _windowPeekEventsWired = true;
                peekSvc.PeekChanged += OnWindowPeekSnapshotChanged;
            }
            _windowPeekOverlayWindow?.ApplyPanelOpacity(s.PanelOpacity);
        }
        else
        {
            _windowPeekHoverTimer?.Stop();
            if (_serviceHub.HasCreatedWindowPeek)
                _serviceHub.WindowPeek.SetEnabled(false);
            _windowPeekOverlayWindow?.HideOverlay();
        }

        // Smart Folders (#11): lazy — zero FileSystemWatchers when OFF or watching disabled
        if (s.EnableSmartFolders)
        {
            var sf = _serviceHub.SmartFolders;
            var cfg = sf.GetConfig();
            if (!cfg.Enabled || cfg.EnableEventWatching != s.SmartFoldersEnableWatching)
            {
                cfg.Enabled = true;
                cfg.EnableEventWatching = s.SmartFoldersEnableWatching;
                sf.UpdateConfig(cfg);
            }
            if (!_smartFoldersEventsWired)
            {
                _smartFoldersEventsWired = true;
                sf.PreviewPlanReady += plan =>
                {
                    if (plan.ReadyCount <= 0) return;
                    Dispatcher.BeginInvoke(() =>
                    {
                        bool tr = LocalizationService.Instance.IsTurkish;
                        string msg = tr
                            ? $"Akıllı Klasörler önizleme hazır ({plan.ReadyCount} dosya) · onay bekleniyor"
                            : $"Smart Folders preview ready ({plan.ReadyCount} files) · approval required";
                        _dynamicCoreWindow?.ShowOperationNotification(msg, CoreNotificationKind.General, CoreNotificationPriority.Normal);
                    });
                };
            }
        }
        else if (_serviceHub.HasCreatedSmartFolders)
        {
            _serviceHub.SmartFolders.SetEnabled(false);
        }

        EnsureTopologyIntegrationWired();
    }

    private void EnsureTopologyIntegrationWired()
    {
        if (_serviceHub is null || _monitorService is null || _topologyIntegrationWired) return;
        _topologyIntegrationWired = true;
        _serviceHub.DesktopIntegration.TopologyChanged += topo =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_serviceHub is null || _monitorService is null) return;
                var monitors = _monitorService.GetMonitors();
                if (_serviceHub.HasCreatedWindowPeek)
                    _serviceHub.WindowPeek.HandleMonitorTopologyChanged(monitors);
                if (_serviceHub.HasCreatedPerformanceOverlay)
                    _serviceHub.PerformanceOverlay.HandleMonitorTopologyChanged(monitors);
                if (_serviceHub.HasCreatedAutomationStudio && _serviceHub.AutomationStudio.IsEnabled &&
                    _serviceHub.AutomationStudio.GetActiveTriggerKinds().Contains(AutomationTriggerKind.MonitorTopologyChanged))
                {
                    _ = _serviceHub.AutomationStudio.HandleEventAsync(BuildAutomationContext(AutomationTriggerKind.MonitorTopologyChanged));
                }
            });
        };
    }

    private void ConfigureV3Dev5Services(AppSettings s)
    {
        if (_serviceHub is null) return;

        // 1. Performance Overlay (#15): strict opt-in OFF default; zero overlay window or telemetry sub when OFF
        if (s.EnablePerformanceOverlay)
        {
            var ov = _serviceHub.PerformanceOverlay;
            if (!_performanceOverlayEventsWired)
            {
                _performanceOverlayEventsWired = true;
                ov.SnapshotUpdated += OnPerformanceOverlaySnapshotUpdated;
            }
            if (!ov.IsEnabled) ov.SetEnabled(true);
            OnPerformanceOverlaySnapshotUpdated(ov.GetSnapshot());
        }
        else
        {
            if (_serviceHub.HasCreatedPerformanceOverlay)
                _serviceHub.PerformanceOverlay.SetEnabled(false);
            _performanceOverlayWindow?.HideOverlay();
        }

        // 2. Automation Studio (#14): strict opt-in OFF default; lazy event providers ONLY for active rule triggers
        if (s.EnableAutomationStudio)
        {
            var auto = _serviceHub.AutomationStudio;
            if (!_automationAdapterWired)
            {
                _automationAdapterWired = true;
                auto.AttachActionAdapter(new AppAutomationActionAdapter(this));
                auto.ConfigChanged += () => Dispatcher.BeginInvoke(ReconcileAutomationEventProviders);
            }
            if (!auto.IsEnabled) auto.SetEnabled(true);
            ReconcileAutomationEventProviders();
        }
        else
        {
            StopAutomationEventProviders();
            if (_serviceHub.HasCreatedAutomationStudio)
                _serviceHub.AutomationStudio.SetEnabled(false);
        }
    }

    private void OnPerformanceOverlaySnapshotUpdated(PerformanceOverlaySnapshot snap)
    {
        if (_serviceHub is null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!snap.IsOverlayVisible)
            {
                _performanceOverlayWindow?.HideOverlay();
                return;
            }
            _performanceOverlayWindow ??= new PerformanceOverlayWindow();
            _performanceOverlayWindow.ApplySnapshot(snap, showWindowOnDesktop: true);
        });
    }

    private void ReconcileAutomationEventProviders()
    {
        if (_serviceHub is null || !_serviceHub.HasCreatedAutomationStudio || !_serviceHub.AutomationStudio.IsEnabled)
        {
            StopAutomationEventProviders();
            return;
        }

        var needed = _serviceHub.AutomationStudio.GetActiveTriggerKinds();
        if (needed.Count == 0)
        {
            StopAutomationEventProviders();
            return;
        }

        if (!_automationSharedEventsWired)
        {
            _automationSharedEventsWired = true;
            _serviceHub.Profiles.ProfileChanged += (profile, isManual) =>
            {
                if (_serviceHub?.HasCreatedAutomationStudio == true && _serviceHub.AutomationStudio.IsEnabled &&
                    _serviceHub.AutomationStudio.GetActiveTriggerKinds().Contains(AutomationTriggerKind.ProfileChanged))
                {
                    _ = _serviceHub.AutomationStudio.HandleEventAsync(BuildAutomationContext(AutomationTriggerKind.ProfileChanged));
                }
            };
            _serviceHub.Focus.StateChanged += st =>
            {
                if (_serviceHub?.HasCreatedAutomationStudio == true && _serviceHub.AutomationStudio.IsEnabled &&
                    _serviceHub.AutomationStudio.GetActiveTriggerKinds().Contains(AutomationTriggerKind.PomodoroPhaseChanged))
                {
                    _ = _serviceHub.AutomationStudio.HandleEventAsync(BuildAutomationContext(AutomationTriggerKind.PomodoroPhaseChanged));
                }
            };
            _serviceHub.Downloads.DownloadCompleted += item =>
            {
                if (_serviceHub?.HasCreatedAutomationStudio == true && _serviceHub.AutomationStudio.IsEnabled &&
                    _serviceHub.AutomationStudio.GetActiveTriggerKinds().Contains(AutomationTriggerKind.DownloadDetected))
                {
                    string ext = Path.GetExtension(item.FileName ?? string.Empty);
                    var ctx = BuildAutomationContext(AutomationTriggerKind.DownloadDetected) with { DownloadExtension = ext };
                    _ = _serviceHub.AutomationStudio.HandleEventAsync(ctx);
                }
            };
        }

        if (needed.Contains(AutomationTriggerKind.MediaPlaybackChanged))
        {
            _automationMediaSub ??= _serviceHub.Media.Subscribe("automation-studio-media", snap =>
            {
                if (snap.IsPlaying == _automationLastMediaPlaying) return;
                _automationLastMediaPlaying = snap.IsPlaying;
                if (_serviceHub?.HasCreatedAutomationStudio == true && _serviceHub.AutomationStudio.IsEnabled)
                {
                    _ = _serviceHub.AutomationStudio.HandleEventAsync(BuildAutomationContext(AutomationTriggerKind.MediaPlaybackChanged));
                }
            }, emitLatestImmediately: false);
        }
        else
        {
            _automationMediaSub?.Dispose();
            _automationMediaSub = null;
        }

        if (needed.Contains(AutomationTriggerKind.TimeSchedule) || needed.Contains(AutomationTriggerKind.CalendarEventDue))
        {
            if (_automationScheduleTimer is null)
            {
                _automationScheduleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
                _automationScheduleTimer.Tick += (_, _) => TickAutomationSchedule();
            }
            if (!_automationScheduleTimer.IsEnabled) _automationScheduleTimer.Start();
        }
        else
        {
            _automationScheduleTimer?.Stop();
        }

        if (needed.Contains(AutomationTriggerKind.ForegroundAppChanged) && _monitorService is not null && _focusGuard is not null)
        {
            _gamingForegroundProbe ??= new Win32GamingForegroundProbe(_monitorService, _focusGuard);
            if (_automationForegroundTimer is null)
            {
                _automationForegroundTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
                _automationForegroundTimer.Tick += (_, _) =>
                {
                    if (_serviceHub?.HasCreatedAutomationStudio != true || !_serviceHub.AutomationStudio.IsEnabled || _gamingForegroundProbe is null)
                        return;
                    var fg = _gamingForegroundProbe.ProbeForeground();
                    if (fg.IsOwnProcess || string.IsNullOrWhiteSpace(fg.ProcessName)) return;
                    if (string.Equals(fg.ProcessName, _automationLastForegroundProc, StringComparison.OrdinalIgnoreCase)) return;
                    _automationLastForegroundProc = fg.ProcessName;
                    var ctx = BuildAutomationContext(AutomationTriggerKind.ForegroundAppChanged) with
                    {
                        ForegroundProcessName = fg.ProcessName,
                        IsForegroundFullscreen = fg.IsExclusiveD3DFullscreen || fg.IsBorderlessFullscreen
                    };
                    _ = _serviceHub.AutomationStudio.HandleEventAsync(ctx);
                };
            }
            if (!_automationForegroundTimer.IsEnabled) _automationForegroundTimer.Start();
        }
        else
        {
            _automationForegroundTimer?.Stop();
        }
    }

    private void TickAutomationSchedule()
    {
        if (_serviceHub?.HasCreatedAutomationStudio != true || !_serviceHub.AutomationStudio.IsEnabled) return;
        var now = DateTime.Now;
        string minuteKey = $"{now:yyyyMMddHHmm}";
        if (minuteKey == _automationLastMinuteKey) return;
        _automationLastMinuteKey = minuteKey;

        var needed = _serviceHub.AutomationStudio.GetActiveTriggerKinds();
        if (needed.Contains(AutomationTriggerKind.TimeSchedule))
            _ = _serviceHub.AutomationStudio.HandleEventAsync(BuildAutomationContext(AutomationTriggerKind.TimeSchedule));
        if (needed.Contains(AutomationTriggerKind.CalendarEventDue))
        {
            var next = _serviceHub.Calendar.GetNextUpcomingEvent(now);
            if (next is not null && Math.Abs((now.Date.Add(next.StartLocal.TimeOfDay) - now).TotalMinutes) <= 1.0)
            {
                var ctx = BuildAutomationContext(AutomationTriggerKind.CalendarEventDue) with { CalendarCategory = next.Category };
                _ = _serviceHub.AutomationStudio.HandleEventAsync(ctx);
            }
        }
    }

    private void StopAutomationEventProviders()
    {
        _automationMediaSub?.Dispose();
        _automationMediaSub = null;
        _automationScheduleTimer?.Stop();
        _automationForegroundTimer?.Stop();
    }

    private AutomationEventContext BuildAutomationContext(AutomationTriggerKind triggerKind)
    {
        string profile = _serviceHub?.Profiles.ActiveProfile.Id ?? "desktop";
        bool mediaPlaying = _serviceHub?.Media.Current.IsPlaying ?? false;
        string focusPhase = _serviceHub?.Focus.CurrentState.Phase.ToString() ?? "Idle";
        bool gaming = _serviceHub is { HasCreatedGamingMode: true } && _serviceHub.GamingMode.IsGamingActive;
        int monCount = _monitorService?.GetMonitors().Count ?? 1;
        return new AutomationEventContext(
            TriggerKind: triggerKind,
            LocalNow: DateTime.Now,
            ActiveProfileId: profile,
            IsMediaPlaying: mediaPlaying,
            PomodoroPhase: focusPhase,
            IsGamingModeActive: gaming,
            MonitorCount: monCount,
            ForegroundProcessName: _automationLastForegroundProc);
    }

    private sealed class AppAutomationActionAdapter(App app) : IAutomationActionAdapter
    {
        public async Task<AutomationStepExecutionOutcome> ExecuteStepAsync(AutomationActionStep step, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (app._serviceHub is null || app._settingsStore is null)
                return new(step.Id, step.Kind, step.Parameter, false, false, null, "ServiceHubUnavailable");

            return await app.Dispatcher.InvokeAsync(() =>
            {
                var hub = app._serviceHub!;
                string p = (step.Parameter ?? string.Empty).Trim();
                switch (step.Kind)
                {
                    case AutomationActionKind.SwitchTheme:
                        string prevTheme = app._settingsStore!.Current.SelectedThemeId;
                        ThemeManager.Instance.SelectTheme(p, persist: true, transitionMs: 220);
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, true, true, prevTheme, $"Theme -> {p}");

                    case AutomationActionKind.ActivateProfile:
                        string prevProfile = hub.Profiles.ActiveProfile.Id;
                        bool pOk = hub.Profiles.ActivateManual(p);
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, pOk, pOk, prevProfile, pOk ? $"Profile -> {p}" : "ProfileNotFound");

                    case AutomationActionKind.SendNotification:
                        bool nOk = hub.Notifications.Publish(p, CoreNotificationKind.General, CoreNotificationPriority.Normal, "AutomationStudio");
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, nOk, false, null, nOk ? "Notified" : "Filtered");

                    case AutomationActionKind.StartFocusSession:
                        int mins = int.TryParse(p, out int m) ? Math.Clamp(m, 1, 180) : 25;
                        hub.FocusOrchestrator.StartWorkSession(new FocusStartOptions(WorkMinutes: mins, ProjectTag: "Automation"));
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, true, true, "stop-focus", $"Focus {mins}m");

                    case AutomationActionKind.StopFocusSession:
                        hub.FocusOrchestrator.CancelSession();
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, true, false, null, "FocusStopped");

                    case AutomationActionKind.StartCountdownTimer:
                        int secs = int.TryParse(p, out int s) ? Math.Clamp(s, 5, 86400) : 60;
                        var tmr = hub.Timers.Create($"Auto {secs}s", Core.Widgets.TimerMode.Countdown, TimeSpan.FromSeconds(secs));
                        tmr.Start();
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, true, false, null, $"Timer {secs}s");

                    case AutomationActionKind.SetPerformanceMode:
                        string prevMode = hub.Performance.CurrentPolicy.Mode.ToString();
                        if (!Enum.TryParse<PerformanceMode>(p, ignoreCase: true, out var pm))
                            return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, false, false, null, "InvalidPerformanceMode");
                        hub.Performance.SetMode(pm);
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, true, true, prevMode, $"Perf -> {pm}");

                    case AutomationActionKind.SetQuietNotifications:
                        bool prevQuiet = hub.NotificationHub.Config.ManualQuietMode;
                        bool nextQuiet = p.Equals("on", StringComparison.OrdinalIgnoreCase) || p.Equals("true", StringComparison.OrdinalIgnoreCase);
                        hub.NotificationHub.SetManualQuietMode(nextQuiet);
                        app._settingsStore!.Update(st => st.NotificationHubManualQuietMode = nextQuiet);
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, true, true, prevQuiet.ToString(), $"Quiet -> {nextQuiet}");

                    case AutomationActionKind.MediaControl:
                        var (mOk, mMsg) = app.RouteInternalCommand($"ik4rus://media/{p.ToLowerInvariant()}");
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, mOk, false, null, mMsg);

                    case AutomationActionKind.TogglePerformanceOverlay:
                        bool prevOv = app._settingsStore!.Current.EnablePerformanceOverlay;
                        bool nextOv = p.Equals("show", StringComparison.OrdinalIgnoreCase) ? true
                            : p.Equals("hide", StringComparison.OrdinalIgnoreCase) ? false
                            : !prevOv;
                        app._settingsStore.Update(st => st.EnablePerformanceOverlay = nextOv);
                        hub.PerformanceOverlay.SetEnabled(nextOv);
                        app.ConfigureV3Dev5Services(app._settingsStore.Current);
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, true, true, prevOv.ToString(), $"Overlay -> {nextOv}");

                    case AutomationActionKind.SwitchDesktopSpace:
                        if (!hub.DesktopSpaces.IsEnabled)
                            return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, false, false, null, "DesktopSpacesDisabled");
                        var spRes = hub.DesktopSpaces.SwitchToSpace(
                            p,
                            restoreWindowLayout: hub.DesktopLayoutMemory.IsEnabled,
                            applyTheme: t => ThemeManager.Instance.SelectTheme(t, persist: true, transitionMs: 220),
                            applyWidgetLayout: w => hub.WidgetLayout.SwitchLayout(w),
                            applyWindowLayout: l => hub.DesktopLayoutMemory.RestoreNamedLayout(l),
                            ensureWidgetLayout: w => hub.WidgetLayout.EnsureLayoutExists(w));
                        if (spRes.Success)
                            app._settingsStore!.Update(st => st.ActiveDesktopSpaceId = spRes.ActiveSpaceId);
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, spRes.Success, spRes.Success, "rollback-space", spRes.Success ? $"Space -> {spRes.ActiveSpaceId}" : "SpaceFailed");

                    case AutomationActionKind.RestoreApprovedLayout:
                        if (!hub.DesktopLayoutMemory.IsEnabled)
                            return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, false, false, null, "DesktopLayoutMemoryDisabled");
                        var layRes = int.TryParse(p, out int slot) && slot is >= 1 and <= 3
                            ? hub.DesktopLayoutMemory.RestoreQuickSlot(slot)
                            : hub.DesktopLayoutMemory.RestoreNamedLayout(p);
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, layRes.AppliedCount > 0, layRes.AppliedCount > 0, "undo-layout", $"Applied {layRes.AppliedCount}");

                    default:
                        return new AutomationStepExecutionOutcome(step.Id, step.Kind, p, false, false, null, "NotAllowlisted");
                }
            }).Task.ConfigureAwait(false);
        }

        public async Task<(bool Success, string Message)> UndoStepAsync(AutomationActionKind kind, string reversalToken, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (app._serviceHub is null || app._settingsStore is null)
                return (false, "ServiceHubUnavailable");

            return await app.Dispatcher.InvokeAsync<(bool, string)>(() =>
            {
                var hub = app._serviceHub!;
                switch (kind)
                {
                    case AutomationActionKind.SwitchTheme:
                        ThemeManager.Instance.SelectTheme(reversalToken, persist: true, transitionMs: 220);
                        return (true, $"Theme restored: {reversalToken}");
                    case AutomationActionKind.ActivateProfile:
                        return (hub.Profiles.ActivateManual(reversalToken), $"Profile restored: {reversalToken}");
                    case AutomationActionKind.StartFocusSession:
                        hub.FocusOrchestrator.CancelSession();
                        return (true, "Focus stopped");
                    case AutomationActionKind.SetPerformanceMode:
                        if (Enum.TryParse<PerformanceMode>(reversalToken, true, out var pm))
                        {
                            hub.Performance.SetMode(pm);
                            return (true, $"Perf restored: {pm}");
                        }
                        return (false, "InvalidToken");
                    case AutomationActionKind.SetQuietNotifications:
                        if (bool.TryParse(reversalToken, out bool q))
                        {
                            hub.NotificationHub.SetManualQuietMode(q);
                            app._settingsStore!.Update(st => st.NotificationHubManualQuietMode = q);
                            return (true, $"Quiet restored: {q}");
                        }
                        return (false, "InvalidToken");
                    case AutomationActionKind.TogglePerformanceOverlay:
                        if (bool.TryParse(reversalToken, out bool ov))
                        {
                            app._settingsStore!.Update(st => st.EnablePerformanceOverlay = ov);
                            hub.PerformanceOverlay.SetEnabled(ov);
                            app.ConfigureV3Dev5Services(app._settingsStore.Current);
                            return (true, $"Overlay restored: {ov}");
                        }
                        return (false, "InvalidToken");
                    case AutomationActionKind.SwitchDesktopSpace:
                        var rb = hub.DesktopSpaces.RollbackLastSwitch(
                            applyTheme: t => ThemeManager.Instance.SelectTheme(t, persist: true, transitionMs: 220),
                            applyWidgetLayout: w =>
                            {
                                hub.WidgetLayout.EnsureLayoutExists(w);
                                hub.WidgetLayout.SwitchLayout(w);
                            },
                            undoWindowLayout: () => hub.DesktopLayoutMemory.UndoLastRestore());
                        if (rb.Success)
                            app._settingsStore!.Update(st => st.ActiveDesktopSpaceId = rb.ActiveSpaceId);
                        return (rb.Success, rb.Success ? "Space rolled back" : "RollbackFailed");
                    case AutomationActionKind.RestoreApprovedLayout:
                        var u = hub.DesktopLayoutMemory.UndoLastRestore();
                        return (u.AppliedCount > 0, $"Layout undo: {u.AppliedCount}");
                    default:
                        return (false, "NotReversible");
                }
            }).Task.ConfigureAwait(false);
        }
    }

    private void ConfigureV3Dev8ShortcutSuppression(AppSettings s)
    {
        if (_serviceHub is null || _hotkeyService is null || _settingsStore is null) return;

        bool hasSavedRulesFile = File.Exists(Path.Combine(_settingsStore.DataDirectory, "shortcut_rules.json"));
        bool needsCoordinator = _shortcutSuppressionCoordinator is not null ||
                                _serviceHub.HasCreatedShortcutAppRules ||
                                s.SuppressGlobalHotkeysInGamingMode ||
                                hasSavedRulesFile;
        if (!needsCoordinator) return;

        var rules = _serviceHub.ShortcutAppRules;
        rules.SetSuppressGlobalHotkeysInGamingMode(s.SuppressGlobalHotkeysInGamingMode);

        if (_shortcutSuppressionCoordinator is null)
        {
            _shortcutSuppressionCoordinator = new RuntimeShortcutSuppressionCoordinator(
                _hotkeyService,
                rules,
                foregroundSource: null,
                marshalToUiThread: action =>
                {
                    if (Dispatcher.HasShutdownStarted) return;
                    if (Dispatcher.CheckAccess()) action();
                    else Dispatcher.BeginInvoke(action);
                });
            _shortcutSuppressionCoordinator.SlotRestoreFailed += (slotId, status) =>
            {
                bool tr = LocalizationService.Instance.IsTurkish;
                string msg = tr
                    ? $"Kısayol geri yüklenemedi ({status.Requested.DisplayLabel}) · başka uygulama kullanıyor olabilir"
                    : $"Could not restore shortcut ({status.Requested.DisplayLabel}) · may be occupied by another app";
                _dynamicCoreWindow?.ShowOperationNotification(msg);
            };
            _shortcutSuppressionCoordinator.AppBoundProfileChanged += (_, boundProfileId) =>
            {
                if (_serviceHub is null) return;
                if (!string.IsNullOrWhiteSpace(boundProfileId))
                    _serviceHub.Profiles.TryActivateAutomatic(boundProfileId, DateTime.UtcNow, allowLowerPriorityTransition: true);
                else
                    _serviceHub.Profiles.RestoreAfterAutomaticTrigger();
            };
        }

        bool gamingActive = _serviceHub.HasCreatedGamingMode && _serviceHub.GamingMode.IsGamingActive;
        _shortcutSuppressionCoordinator.SetGamingModeActive(gamingActive);
        _shortcutSuppressionCoordinator.ReconcileNow();
    }

    private void DispatchGlobalShortcut(string shortcutId, Action handler)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (ShouldSuppressGlobalShortcut(shortcutId))
                return;
            handler();
        });
    }

    private bool ShouldSuppressGlobalShortcut(string shortcutId)
    {
        if (_serviceHub is null) return false;
        bool gamingActive = _serviceHub.HasCreatedGamingMode && _serviceHub.GamingMode.IsGamingActive;
        bool suppressOnGaming = _settingsStore?.Current.SuppressGlobalHotkeysInGamingMode == true;

        if (!_serviceHub.HasCreatedShortcutAppRules && !suppressOnGaming)
            return false;

        string fgProc = string.Empty;
        try
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
                if (pid != 0 && pid != (uint)Environment.ProcessId)
                {
                    using var p = System.Diagnostics.Process.GetProcessById((int)pid);
                    fgProc = p.ProcessName;
                }
            }
        }
        catch { }

        return _serviceHub.ShortcutAppRules.ShouldSuppressShortcut(shortcutId, fgProc, gamingActive, out _);
    }

    private void CycleWindowPeekFromShortcut()
    {
        if (_serviceHub is null || _settingsStore is null || !_settingsStore.Current.EnableWindowPeek) return;
        NativeMethods.GetCursorPos(out var pt);
        _serviceHub.WindowPeek.CyclePeek(1, pt.X, pt.Y, WindowPeekTriggerKind.KeyboardShortcut);
    }

    private void HandleDockWindowPeekHover(IntPtr hwnd, int anchorX, int anchorY)
    {
        if (_serviceHub is null || _settingsStore is null || !_settingsStore.Current.EnableWindowPeek) return;
        var peekSvc = _serviceHub.WindowPeek;
        var cfg = peekSvc.GetConfig();
        if (!cfg.Enabled || !cfg.EnableHoverFromDock) return;

        peekSvc.RequestHoverPeek(hwnd, anchorX, anchorY, Environment.TickCount64);
        if (_windowPeekHoverTimer is null)
        {
            _windowPeekHoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _windowPeekHoverTimer.Tick += (_, _) =>
            {
                if (_serviceHub is null || !_serviceHub.HasCreatedWindowPeek) { _windowPeekHoverTimer.Stop(); return; }
                var snap = _serviceHub.WindowPeek.TickHover(Environment.TickCount64);
                if (snap.Status != WindowPeekStatus.PendingHover)
                    _windowPeekHoverTimer.Stop();
            };
        }
        _windowPeekHoverTimer.Start();
    }

    private void HandleDockWindowPeekHoverEnd()
    {
        _windowPeekHoverTimer?.Stop();
        if (_serviceHub is { HasCreatedWindowPeek: true })
        {
            _serviceHub.WindowPeek.CancelPendingHover();
            _serviceHub.WindowPeek.HidePeek("DockHoverEnded");
        }
    }

    private void OnWindowPeekSnapshotChanged(WindowPeekSnapshot snap)
    {
        if (_serviceHub is null || _settingsStore is null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!snap.IsOverlayVisible)
            {
                _windowPeekOverlayWindow?.HideOverlay();
                return;
            }
            if (_windowPeekOverlayWindow is null)
            {
                _windowPeekOverlayWindow = new WindowPeekOverlayWindow();
                _windowPeekOverlayWindow.ApplyPanelOpacity(_settingsStore.Current.PanelOpacity);
            }
            _windowPeekOverlayWindow.ApplySnapshot(snap, _serviceHub.WindowPeek.GetConfig(), showWindowOnDesktop: true);
        });
    }

    private void ShutdownCleanly()
    {
        _pointerCoordinator?.Dispose();
        _pointerCoordinator = null;
        _quickWheelOverlayWindow?.Close();
        _quickWheelOverlayWindow = null;
        _spotlightCursorOverlayWindow?.Close();
        _spotlightCursorOverlayWindow = null;
        _windowsIntegration?.Dispose();
        _windowsIntegration = null;
        _sysMonIdleReleaseTimer?.Stop();
        _extendedStripTimer?.Stop();
        _extendedStripTelemetrySub?.Dispose();
        _extendedStripTelemetrySub = null;
        _periodicScheduleTimer?.Stop();
        _profileTriggerTimer?.Stop();
        _gamingModeMonitorTimer?.Stop();
        _ambientSampleTimer?.Stop();
        _windowPeekHoverTimer?.Stop();
        _windowPeekOverlayWindow?.Dispose();
        _windowPeekOverlayWindow?.Close();
        _windowPeekOverlayWindow = null;
        StopAutomationEventProviders();
        _performanceOverlayWindow?.Dispose();
        _performanceOverlayWindow?.Close();
        _performanceOverlayWindow = null;
        _systemMonitorView?.SetPollingActive(false);
        _systemMonitorView?.Dispose();
        _systemMonitorView = null;
        _dynamicCoreMediaSub?.Dispose();
        _dynamicCoreMediaSub = null;
        _dynamicCoreSpectrumSub?.Dispose();
        _dynamicCoreSpectrumSub = null;
        StopDynamicCoreLyricsSync();
        _lyricsOverlayWindow?.Close();
        _downloadsWindow?.Close();
        _notificationHubWindow?.Close();
        _appSwitcherWindow?.Close();
        _standaloneDockWindow?.Close();
        _captureStudioWindow?.Close();
        _recorderStudioWindow?.Close();
        _recordingIndicatorWindow?.Close();
        foreach (var pip in _pipWindows.Values.ToList()) { try { pip.Close(); } catch { } }
        _pipWindows.Clear();
        _audioControlService?.Dispose();
        _systemMonitorService?.Dispose();
        _dynamicCoreWindow?.StopTracking();
        _shortcutSuppressionCoordinator?.Dispose();
        _shortcutSuppressionCoordinator = null;
        _hotkeyService?.Dispose();
        _trayService?.Dispose();
        _controlCenterWindow?.Close();
        _commandSpaceWindow?.Cleanup();
        _commandSpaceWindow?.Close();
        _dynamicCoreWindow?.Close();
        _shelfEdgeDragMonitor?.Dispose();
        _shelfWindow?.Close();
        _clipboardWindow?.Close();
        _clipboardService?.Dispose();
        _quickPreviewMonitor?.Dispose();
        _quickPreviewWindow?.Close();
        _workspacesWindow?.Close();
        _wallpaperHostManager?.Dispose();
        _wallpaperHostManager = null;
        _desktopCanvasManager?.Dispose();
        _settingsWindow?.Close();
        _serviceHub?.Dispose();
        _singleInstanceGuard?.Dispose();
        ThemeManager.Instance.Dispose();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pointerCoordinator?.Dispose();
        _pointerCoordinator = null;
        _quickWheelOverlayWindow?.Close();
        _quickWheelOverlayWindow = null;
        _spotlightCursorOverlayWindow?.Close();
        _spotlightCursorOverlayWindow = null;
        _sysMonIdleReleaseTimer?.Stop();
        _extendedStripTimer?.Stop();
        _extendedStripTelemetrySub?.Dispose();
        _extendedStripTelemetrySub = null;
        _periodicScheduleTimer?.Stop();
        _profileTriggerTimer?.Stop();
        _gamingModeMonitorTimer?.Stop();
        _ambientSampleTimer?.Stop();
        _windowPeekHoverTimer?.Stop();
        _windowPeekOverlayWindow?.Dispose();
        _windowPeekOverlayWindow?.Close();
        _windowPeekOverlayWindow = null;
        StopAutomationEventProviders();
        _performanceOverlayWindow?.Dispose();
        _performanceOverlayWindow?.Close();
        _performanceOverlayWindow = null;
        _dynamicCoreMediaSub?.Dispose();
        _dynamicCoreMediaSub = null;
        _dynamicCoreSpectrumSub?.Dispose();
        _dynamicCoreSpectrumSub = null;
        StopDynamicCoreLyricsSync();
        _lyricsOverlayWindow?.Close();
        _downloadsWindow?.Close();
        _notificationHubWindow?.Close();
        _appSwitcherWindow?.Close();
        _standaloneDockWindow?.Close();
        _captureStudioWindow?.Close();
        _recorderStudioWindow?.Close();
        _recordingIndicatorWindow?.Close();
        foreach (var pip in _pipWindows.Values.ToList()) { try { pip.Close(); } catch { } }
        _pipWindows.Clear();
        _audioControlService?.Dispose();
        _systemMonitorView?.Dispose();
        _systemMonitorView = null;
        _systemMonitorService?.Dispose();
        _shortcutSuppressionCoordinator?.Dispose();
        _shortcutSuppressionCoordinator = null;
        _hotkeyService?.Dispose();
        _trayService?.Dispose();
        _shelfEdgeDragMonitor?.Dispose();
        _clipboardService?.Dispose();
        _quickPreviewMonitor?.Dispose();
        _wallpaperHostManager?.Dispose();
        _wallpaperHostManager = null;
        _windowsIntegration?.Dispose();
        _windowsIntegration = null;
        _desktopCanvasManager?.Dispose();
        _serviceHub?.Dispose();
        _singleInstanceGuard?.Dispose();
        ThemeManager.Instance.Dispose();
        base.OnExit(e);
    }

    private static int ParseSmokeSeconds(string[] args) => ParseIntArg(args, "--smoke-seconds", maxVal: 1200);

    private static int ParseIntArg(string[] args, string flag, int maxVal)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(args[i + 1], out int val) && val > 0)
            {
                return Math.Min(val, maxVal);
            }
        }
        return 0;
    }

    private static string? ParseStringArg(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(args[i + 1]))
                return args[i + 1];
        }
        return null;
    }
}
