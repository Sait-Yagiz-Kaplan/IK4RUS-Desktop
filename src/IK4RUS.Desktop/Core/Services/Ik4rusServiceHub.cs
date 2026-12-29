using IK4RUS.Desktop.Core.Ambient;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.Automation;
using IK4RUS.Desktop.Core.Capture;
using IK4RUS.Desktop.Core.Corners;
using IK4RUS.Desktop.Core.Downloads;
using IK4RUS.Desktop.Core.Gaming;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Lyrics;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Notifications;
using IK4RUS.Desktop.Core.Pip;
using IK4RUS.Desktop.Core.Profiles;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Recorder;
using IK4RUS.Desktop.Core.SmartFolders;
using IK4RUS.Desktop.Core.Spaces;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Core.Wallpaper;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Core.Workspaces;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Core.Services;

/// <summary>
/// Central lazy-initialized composition root uniting ALL 16 V1.0 centralized services (Section 4):
/// 01. WidgetHostService
/// 02. WidgetRegistry
/// 03. WidgetLayoutService
/// 04. WidgetRenderScheduler
/// 05. DesktopIntegrationService
/// 06. SharedTelemetryService
/// 07. MediaSessionService
/// 08. SharedAudioSpectrumService
/// 09. WeatherService
/// 10. CalendarService
/// 11. FocusService
/// 12. ProfileService
/// 13. WallpaperService
/// 14. ThemeManager / ThemeService
/// 15. NotificationService
/// 16. PerformanceService
/// Guarantees lazy instantiation, unified health inspection, and deterministic reverse-order disposal.
/// </summary>
public sealed class Ik4rusServiceHub : IDisposable
{
    private readonly SettingsStore _settingsStore;
    private readonly MonitorService _monitorService;
    private readonly IWorkspaceStartupAdapter? _workspaceStartupAdapter;
    private readonly IWorkspaceMemoryLauncher? _workspaceLauncher;
    private readonly IWindowLayoutBackend? _workspaceLayoutBackend;
    private readonly bool _useLiveWin32WorkspaceLayoutBackend;
    private IWindowLayoutBackend? _resolvedWorkspaceLayoutBackend;
    private readonly List<IIk4rusService> _createdServices = [];
    private readonly object _gate = new();
    private bool _disposed;

    private PerformanceService? _performance;
    private NotificationService? _notifications;
    private DesktopIntegrationService? _desktopIntegration;
    private WidgetRegistry? _widgetRegistry;
    private WidgetLayoutService? _widgetLayout;
    private WidgetRenderScheduler? _widgetRenderScheduler;
    private WidgetHostService? _widgetHost;
    private SharedTelemetryService? _telemetry;
    private MediaSessionService? _media;
    private SharedAudioSpectrumService? _spectrum;
    private WeatherService? _weather;
    private CalendarService? _calendar;
    private FocusService? _focus;
    private ProfileService? _profiles;
    private WallpaperService? _wallpapers;
    private VisualizerPresetService? _visualizerPresets;
    private TaskListService? _tasks;
    private StickyNotesService? _stickyNotes;
    private CountdownStore? _countdowns;
    private AppDockStore? _appDock;
    private QuickFoldersStore? _quickFolders;
    private TimerWidgetManager? _timers;
    private WindowsAudioControlService? _audioControl;
    private bool _ownsAudioControl;
    private FocusOrchestrator? _focusOrchestrator;
    private SmartProfileAutomationEngine? _profileAutomation;
    private WallpaperStudioController? _wallpaperStudio;
    private LyricsEngineService? _lyrics;
    private DownloadManagerService? _downloads;
    private AudioFocusService? _audioFocus;
    private NotificationHubService? _notificationHub;
    private WindowTrackerService? _windowTracker;
    private UniversalPipService? _universalPip;
    private ScreenCaptureService? _screenCapture;
    private ScreenRecorderService? _screenRecorder;
    private DesktopLayoutMemoryService? _desktopLayoutMemory;
    private DesktopSpacesService? _desktopSpaces;
    private WorkspaceMemoryService? _workspaceMemory;
    private MouseGestureService? _mouseGestures;
    private QuickWheelService? _quickWheel;
    private SmartCornersService? _smartCorners;
    private SpotlightCursorService? _spotlightCursor;
    private GamingModeService? _gamingMode;
    private AmbientLightingService? _ambientLighting;
    private WindowPeekService? _windowPeek;
    private SmartFoldersService? _smartFolders;
    private AutomationStudioService? _automationStudio;
    private PerformanceOverlayService? _performanceOverlay;
    private ShortcutAppRulesService? _shortcutAppRules;

    public SettingsStore SettingsStore => _settingsStore;
    public MonitorService MonitorService => _monitorService;
    public ThemeManager ThemeManager => ThemeManager.Instance;

    public PerformanceService Performance => GetOrCreate(ref _performance, () => new PerformanceService());
    public NotificationService Notifications => GetOrCreate(ref _notifications, () => new NotificationService());
    public DesktopIntegrationService DesktopIntegration => GetOrCreate(ref _desktopIntegration, () => new DesktopIntegrationService(_monitorService));
    public WidgetRegistry WidgetRegistry => GetOrCreate(ref _widgetRegistry, () => new WidgetRegistry());
    public WidgetLayoutService WidgetLayout => GetOrCreate(ref _widgetLayout, () => new WidgetLayoutService(_settingsStore.DataDirectory));
    public WidgetRenderScheduler WidgetRenderScheduler => GetOrCreate(ref _widgetRenderScheduler, () => new WidgetRenderScheduler(Performance));
    public WidgetHostService WidgetHost => GetOrCreate(ref _widgetHost, () => new WidgetHostService(WidgetRegistry, WidgetLayout, WidgetRenderScheduler));
    public SharedTelemetryService Telemetry => GetOrCreate(ref _telemetry, () => new SharedTelemetryService(Performance));
    public MediaSessionService Media => GetOrCreate(ref _media, () => new MediaSessionService());
    public SharedAudioSpectrumService AudioSpectrum => GetOrCreate(ref _spectrum, () => new SharedAudioSpectrumService(Performance));
    public WeatherService Weather => GetOrCreate(ref _weather, () => new WeatherService(_settingsStore.DataDirectory)
    {
        NetworkEnabled = _settingsStore.Current.EnableNetworkWeather
    });
    public CalendarService Calendar => GetOrCreate(ref _calendar, () => new CalendarService(_settingsStore.DataDirectory));
    public FocusService Focus => GetOrCreate(ref _focus, () => new FocusService(_settingsStore.DataDirectory));
    public ProfileService Profiles => GetOrCreate(ref _profiles, () => new ProfileService(_settingsStore.DataDirectory, Performance, Notifications));
    public WallpaperService Wallpapers => GetOrCreate(ref _wallpapers, () => new WallpaperService(_settingsStore.DataDirectory, Performance));
    public VisualizerPresetService VisualizerPresets => GetOrCreate(ref _visualizerPresets, () => new VisualizerPresetService(_settingsStore.DataDirectory));
    public TaskListService Tasks => _tasks ??= new TaskListService(_settingsStore.DataDirectory);
    public StickyNotesService StickyNotes => _stickyNotes ??= new StickyNotesService(_settingsStore.DataDirectory);
    public CountdownStore Countdowns => _countdowns ??= new CountdownStore(_settingsStore.DataDirectory);
    public AppDockStore AppDock => _appDock ??= new AppDockStore(_settingsStore.DataDirectory);
    public QuickFoldersStore QuickFolders => _quickFolders ??= new QuickFoldersStore(_settingsStore.DataDirectory);
    public TimerWidgetManager Timers => _timers ??= new TimerWidgetManager(_settingsStore.DataDirectory);
    public WindowsAudioControlService AudioControl
    {
        get
        {
            if (_audioControl is not null) return _audioControl;
            lock (_gate)
            {
                if (_audioControl is null)
                {
                    _audioControl = new WindowsAudioControlService();
                    _audioControl.Start();
                    _ownsAudioControl = true;
                }
                return _audioControl;
            }
        }
    }
    public FocusOrchestrator FocusOrchestrator => _focusOrchestrator ??= new FocusOrchestrator(Focus, Profiles, Notifications, Tasks);
    public SmartProfileAutomationEngine ProfileAutomation => _profileAutomation ??= new SmartProfileAutomationEngine(Profiles, _settingsStore.DataDirectory);
    public WallpaperStudioController WallpaperStudio => _wallpaperStudio ??= new WallpaperStudioController(Wallpapers, Performance, _settingsStore.DataDirectory);
    public LyricsEngineService Lyrics => GetOrCreate(ref _lyrics, () =>
    {
        var svc = new LyricsEngineService(Media, _settingsStore.DataDirectory, maxDiskCacheEntries: _settingsStore.Current.LyricsCacheMaxEntries);
        svc.Configure(_settingsStore.Current.EnableLrclibOnlineLookup, _settingsStore.Current.LyricsGlobalOffsetMs, _settingsStore.Current.LyricsCacheMaxEntries);
        return svc;
    });
    public DownloadManagerService Downloads => GetOrCreate(ref _downloads, () => new DownloadManagerService(_settingsStore.DataDirectory, Notifications));
    public AudioFocusService AudioFocus => GetOrCreate(ref _audioFocus, () => new AudioFocusService(new CoreAudioSessionBackend(AudioControl), _settingsStore.DataDirectory, Notifications));
    public NotificationHubService NotificationHub => GetOrCreate(ref _notificationHub, () => new NotificationHubService(Notifications, _settingsStore.DataDirectory, Performance));
    public WindowTrackerService WindowTracker => GetOrCreate(ref _windowTracker, () => new WindowTrackerService(_monitorService));
    public UniversalPipService UniversalPip => GetOrCreate(ref _universalPip, () => new UniversalPipService(WindowTracker, _monitorService));
    public ScreenCaptureService ScreenCapture => GetOrCreate(ref _screenCapture, () => new ScreenCaptureService(_monitorService, null, WindowTracker));
    public ScreenRecorderService ScreenRecorder => GetOrCreate(ref _screenRecorder, () => new ScreenRecorderService(_monitorService, Notifications));

    // V3.0 Lazy-Initialized Shared Services (strictly opt-in; zero background work when disabled)
    public DesktopLayoutMemoryService DesktopLayoutMemory => GetOrCreate(ref _desktopLayoutMemory, () =>
        new DesktopLayoutMemoryService(
            _settingsStore.DataDirectory,
            new Win32WindowLayoutBackend(WindowTracker, _monitorService),
            () => _monitorService.GetMonitors().Select(LayoutMonitorInfo.FromMonitorInfoModel).ToList(),
            enabled: _settingsStore.Current.EnableDesktopLayoutMemory));

    public DesktopSpacesService DesktopSpaces => GetOrCreate(ref _desktopSpaces, () =>
        new DesktopSpacesService(_settingsStore.DataDirectory, enabled: _settingsStore.Current.EnableDesktopSpaces));

    public WorkspaceMemoryService WorkspaceMemory => GetOrCreate(ref _workspaceMemory, () =>
    {
        var svc = new WorkspaceMemoryService(
            _settingsStore.DataDirectory,
            startupAdapter: _workspaceStartupAdapter,
            launcher: _workspaceLauncher,
            enabled: _settingsStore.Current.EnableWorkspaceMemory);
        svc.Configure(
            enabled: _settingsStore.Current.EnableWorkspaceMemory,
            requireExplicitConfirmation: _settingsStore.Current.WorkspaceMemoryRequireExplicitConfirm,
            autoPromptOnStartup: _settingsStore.Current.WorkspaceMemoryAutoPromptStartup);
        return svc;
    });

    /// <summary>
    /// Optional window layout backend for Workspace Memory UI preview &amp; restore.
    /// In production (App.xaml.cs) uses Win32WindowLayoutBackend lazily on user action;
    /// in automated tests stays null unless a synthetic fake backend is explicitly injected.
    /// </summary>
    public IWindowLayoutBackend? WorkspaceLayoutBackend =>
        _workspaceLayoutBackend ?? (_useLiveWin32WorkspaceLayoutBackend
            ? (_resolvedWorkspaceLayoutBackend ??= new Win32WindowLayoutBackend(WindowTracker, _monitorService))
            : null);

    public MouseGestureService MouseGestures => GetOrCreate(ref _mouseGestures, () =>
        new MouseGestureService(_settingsStore.DataDirectory, enabled: _settingsStore.Current.EnableMouseGestures));

    public QuickWheelService QuickWheel => GetOrCreate(ref _quickWheel, () =>
        new QuickWheelService(_settingsStore.DataDirectory, enabled: _settingsStore.Current.EnableQuickWheel));

    public SmartCornersService SmartCorners => GetOrCreate(ref _smartCorners, () =>
        new SmartCornersService(_settingsStore.DataDirectory, enabled: _settingsStore.Current.EnableSmartCorners));

    public SpotlightCursorService SpotlightCursor => GetOrCreate(ref _spotlightCursor, () =>
        new SpotlightCursorService(_settingsStore.DataDirectory, enabled: _settingsStore.Current.EnableSpotlightCursor));

    public GamingModeService GamingMode => GetOrCreate(ref _gamingMode, () =>
        new GamingModeService(
            _settingsStore.DataDirectory,
            Performance,
            Notifications,
            enabled: _settingsStore.Current.EnableGamingMode));

    public AmbientLightingService AmbientLighting => GetOrCreate(ref _ambientLighting, () =>
        new AmbientLightingService(
            _settingsStore.DataDirectory,
            () => _monitorService.GetMonitors(),
            sampler: null,
            performance: Performance,
            enabled: _settingsStore.Current.EnableAmbientLighting));

    public WindowPeekService WindowPeek => GetOrCreate(ref _windowPeek, () =>
        new WindowPeekService(
            _settingsStore.DataDirectory,
            WindowTracker,
            () => _monitorService.GetMonitors(),
            performance: Performance,
            enabled: _settingsStore.Current.EnableWindowPeek));

    public SmartFoldersService SmartFolders => GetOrCreate(ref _smartFolders, () =>
        new SmartFoldersService(
            _settingsStore.DataDirectory,
            enabled: _settingsStore.Current.EnableSmartFolders));

    public AutomationStudioService AutomationStudio => GetOrCreate(ref _automationStudio, () =>
        new AutomationStudioService(
            _settingsStore.DataDirectory,
            actionAdapter: null,
            enabled: _settingsStore.Current.EnableAutomationStudio));

    public PerformanceOverlayService PerformanceOverlay => GetOrCreate(ref _performanceOverlay, () =>
        new PerformanceOverlayService(
            _settingsStore.DataDirectory,
            Telemetry,
            () => _monitorService.GetMonitors(),
            performance: Performance,
            presentationProvider: null,
            enabled: _settingsStore.Current.EnablePerformanceOverlay));

    public ShortcutAppRulesService ShortcutAppRules
    {
        get
        {
            if (_shortcutAppRules is not null) return _shortcutAppRules;
            lock (_gate)
            {
                if (_shortcutAppRules is null)
                {
                    _shortcutAppRules = new ShortcutAppRulesService(_settingsStore.DataDirectory);
                    if (_settingsStore.Current.SuppressGlobalHotkeysInGamingMode && !_shortcutAppRules.SuppressGlobalHotkeysInGamingMode)
                        _shortcutAppRules.SetSuppressGlobalHotkeysInGamingMode(true);
                }
                return _shortcutAppRules;
            }
        }
    }

    public bool HasCreatedShortcutAppRules => _shortcutAppRules is not null;

    public bool HasCreatedPointerServices =>
        _quickWheel is not null || _mouseGestures is not null || _smartCorners is not null || _spotlightCursor is not null;
    public bool HasCreatedGamingMode => _gamingMode is not null;
    public bool HasCreatedAmbientLighting => _ambientLighting is not null;
    public bool HasCreatedWindowPeek => _windowPeek is not null;
    public bool HasCreatedSmartFolders => _smartFolders is not null;
    public bool HasCreatedAutomationStudio => _automationStudio is not null;
    public bool HasCreatedPerformanceOverlay => _performanceOverlay is not null;

    /// <summary>
    /// Safe non-allocating Audio Focus status accessor so Control Center queries never
    /// lazily initialize CoreAudio COM when Audio Focus is disabled.
    /// </summary>
    public AudioFocusStatus? TryGetAudioFocusStatus() => _audioFocus?.GetStatus();
    public AudioFocusConfig? TryGetAudioFocusConfig() => _audioFocus?.Config;
    public int NotificationHubUnreadCount => _notificationHub?.UnreadCount ?? 0;
    public bool NotificationHubQuietActive => _notificationHub?.IsQuietModeActive ?? false;

    public Ik4rusServiceHub(
        SettingsStore settingsStore,
        MonitorService monitorService,
        WindowsAudioControlService? sharedAudioControl = null,
        IWorkspaceStartupAdapter? workspaceStartupAdapter = null,
        IWorkspaceMemoryLauncher? workspaceLauncher = null,
        IWindowLayoutBackend? workspaceLayoutBackend = null,
        bool useLiveWin32WorkspaceLayoutBackend = false)
    {
        _settingsStore = settingsStore;
        _monitorService = monitorService;
        _workspaceStartupAdapter = workspaceStartupAdapter;
        _workspaceLauncher = workspaceLauncher;
        _workspaceLayoutBackend = workspaceLayoutBackend;
        _useLiveWin32WorkspaceLayoutBackend = useLiveWin32WorkspaceLayoutBackend;
        if (sharedAudioControl is not null)
        {
            _audioControl = sharedAudioControl;
            _ownsAudioControl = false;
        }
    }

    public int InitializedServiceCount
    {
        get { lock (_gate) return _createdServices.Count; }
    }

    public IReadOnlyList<ServiceHealthSnapshot> GetHealthReport()
    {
        lock (_gate)
        {
            return _createdServices.Select(s => s.GetHealthSnapshot()).ToList();
        }
    }

    private T GetOrCreate<T>(ref T? field, Func<T> factory) where T : class, IIk4rusService
    {
        if (field is not null) return field;
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(Ik4rusServiceHub));
            if (field is not null) return field;
            var created = factory();
            field = created;
            _createdServices.Add(created);
            return created;
        }
    }

    public void Dispose()
    {
        List<IIk4rusService> toDispose;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            toDispose = [.. _createdServices];
            _createdServices.Clear();
        }

        _focusOrchestrator?.Dispose();
        _focusOrchestrator = null;
        _wallpaperStudio?.Dispose();
        _wallpaperStudio = null;
        if (_ownsAudioControl && _audioControl is not null)
        {
            FaultIsolator.RunSafe("WindowsAudioControlService", () => _audioControl.Dispose());
            _audioControl = null;
        }
        // Dispose in reverse creation order so dependents stop before foundational services
        for (int i = toDispose.Count - 1; i >= 0; i--)
        {
            FaultIsolator.RunSafe(toDispose[i].ServiceId, () => toDispose[i].Dispose());
        }
    }
}
