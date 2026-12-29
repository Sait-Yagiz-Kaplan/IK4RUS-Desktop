using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core;
using IK4RUS.Desktop.Core.Backdrop;
using IK4RUS.Desktop.Core.Capture;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Onboarding;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Core.WindowsIntegration;
using IK4RUS.Desktop.DesignSystem;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;
using IK4RUS.Desktop.Shell.Focus;
using IK4RUS.Desktop.Shell.Onboarding;
using IK4RUS.Desktop.Shell.Profiles;
using IK4RUS.Desktop.Shell.Ambient;
using IK4RUS.Desktop.Shell.Automation;
using IK4RUS.Desktop.Shell.Gaming;
using IK4RUS.Desktop.Shell.Performance;
using IK4RUS.Desktop.Shell.QuickPreview;
using IK4RUS.Desktop.Shell.QuickWheel;
using IK4RUS.Desktop.Shell.SmartFolders;
using IK4RUS.Desktop.Shell.Spaces;
using IK4RUS.Desktop.Shell.VisualizerStudio;
using IK4RUS.Desktop.Shell.Wallpaper;
using IK4RUS.Desktop.Shell.Windows;

namespace IK4RUS.Desktop.Shell.SettingsUi;

public partial class SettingsWindow : Window
{
    private static readonly string[] ModifierOptions = ["Alt", "Ctrl+Alt", "Alt+Shift", "Ctrl+Shift", "Win+Shift"];
    private static readonly string[] KeyOptions = ["Space", "C", "Q", "K", "P", "R", "M", "S", "V", "W", "OemTilde"];
    private static readonly int[] FpsOptions = [15, 30, 60];

    private sealed record NamedOption(string Value, string Display) { public override string ToString() => Display; }
    private sealed record LanguageOption(string Code, string Display) { public override string ToString() => Display; }
    private sealed record PlacementOption(string Value, string Display) { public override string ToString() => Display; }
    private sealed class CoreSlotItem
    {
        public string Id { get; init; } = string.Empty;
        public string DisplayLabel { get; init; } = string.Empty;
        public bool IsEnabled { get; set; }
    }
    private sealed class UserAliasItem
    {
        public string Key { get; init; } = string.Empty;
        public string Target { get; init; } = string.Empty;
    }

    private sealed record MonitorDetailRow(
        MonitorInfoModel Monitor,
        string FriendlyName,
        string SecondaryMeta,
        string GeometryMono,
        Visibility CoreBadgeVisibility);

    private sealed record SettingsSearchEntry(string Tag, RadioButton Button, string Keywords);

    private readonly SettingsStore _settingsStore;
    private readonly MonitorService _monitorService;
    private readonly GlobalHotkeyService _hotkeyService;
    private readonly AppIndexer? _appIndexer;
    private readonly Func<DwmBackdropStatus?>? _dwmStatusProvider;
    private readonly Ik4rusServiceHub? _serviceHub;
    private VisualizerStudioView? _visualizerStudioView;
    private FocusStudioView? _focusStudioView;
    private SmartProfilesView? _smartProfilesView;
    private WallpaperStudioView? _wallpaperStudioView;
    private V3WorkspaceSuiteView? _v3WorkspaceSuiteView;
    private QuickWheelStudioView? _quickWheelStudioView;
    private GamingModeStudioView? _gamingModeStudioView;
    private AmbientLightingStudioView? _ambientLightingStudioView;
    private WindowPeekStudioView? _windowPeekStudioView;
    private UniversalPreviewStudioView? _universalPreviewStudioView;
    private SmartFoldersStudioView? _smartFoldersStudioView;
    private AutomationStudioView? _automationStudioView;
    private PerformanceOverlayStudioView? _performanceOverlayStudioView;
    private ShortcutManagerStudioView? _shortcutManagerStudioView;

    public V3WorkspaceSuiteView? V3WorkspaceSuite => _v3WorkspaceSuiteView;
    public QuickWheelStudioView? QuickWheelStudio => _quickWheelStudioView;
    public GamingModeStudioView? GamingModeStudio => _gamingModeStudioView;
    public AmbientLightingStudioView? AmbientLightingStudio => _ambientLightingStudioView;
    public WallpaperStudioView? WallpaperStudio => _wallpaperStudioView;
    public WindowPeekStudioView? WindowPeekStudio => _windowPeekStudioView;
    public UniversalPreviewStudioView? UniversalPreviewStudio => _universalPreviewStudioView;
    public SmartFoldersStudioView? SmartFoldersStudio => _smartFoldersStudioView;
    public AutomationStudioView? AutomationStudio => _automationStudioView;
    public PerformanceOverlayStudioView? PerformanceOverlayStudio => _performanceOverlayStudioView;
    public ShortcutManagerStudioView? ShortcutManagerStudio => _shortcutManagerStudioView;
    private readonly ObservableCollection<CustomCommandEntry> _customCommands = [];
    private readonly ObservableCollection<CoreSlotItem> _coreSlots = [];
    private readonly ObservableCollection<UserAliasItem> _userAliases = [];
    private readonly List<SettingsSearchEntry> _searchIndex = [];

    private IReadOnlyList<MonitorInfoModel> _monitors = [];
    private string _selectedMonitorDevice = string.Empty;
    private string _selectedAccentPreset = "Pistachio";
    private bool _loading;
    private bool _legacyHotkeyCombosDirty;

    public event Action? SettingsApplied;
    public event Action? ReindexRequested;
    public event Action<MonitorInfoModel>? CoreMonitorSelected;
    public event Action<string>? NotificationRequested;
    public event Action? LiveBackdropPreviewRequested;
    public event Action? OpenNotificationHubRequested;
    public event Action? OpenAppSwitcherRequested;
    public event Action? OpenCaptureStudioRequested;
    public event Action? OpenRecorderStudioRequested;
    public event Action? OpenDownloadsRequested;
    public event Action? OpenLyricsOverlayRequested;

    public Func<MonitorInfoModel?>? ActiveMonitorProvider { get; set; }

    public SettingsWindow(
        SettingsStore settingsStore,
        MonitorService monitorService,
        GlobalHotkeyService hotkeyService,
        AppIndexer? appIndexer = null,
        Func<DwmBackdropStatus?>? dwmStatusProvider = null,
        Ik4rusServiceHub? serviceHub = null)
    {
        InitializeComponent();

        _settingsStore = settingsStore;
        _monitorService = monitorService;
        _hotkeyService = hotkeyService;
        _appIndexer = appIndexer;
        _dwmStatusProvider = dwmStatusProvider;
        _serviceHub = serviceHub;

        foreach (var combo in new[] { CmdModCombo, RepoModCombo, CcModCombo, ShelfModCombo, ClipModCombo, WsModCombo })
            combo.ItemsSource = ModifierOptions;
        foreach (var combo in new[] { CmdKeyCombo, RepoKeyCombo, CcKeyCombo, ShelfKeyCombo, ClipKeyCombo, WsKeyCombo })
            combo.ItemsSource = KeyOptions;

        VisualizerFpsCombo.ItemsSource = FpsOptions;
        CustomCommandsList.ItemsSource = _customCommands;
        CoreExtendedSlotsList.ItemsSource = _coreSlots;
        UserAliasesList.ItemsSource = _userAliases;

        CoreDisplayModeCombo.ItemsSource = new NamedOption[]
        {
            new("Minimal", "Minimal"),
            new("Classic", "Klasik / Classic"),
            new("Extended", "Genişletilmiş / Extended"),
            new("Floating", "Yüzer / Floating"),
            new("Auto", "Otomatik / Auto")
        };

        CoreWheelActionCombo.ItemsSource = new NamedOption[]
        {
            new("Volume", "Ses Düzeyi / Volume"),
            new("CycleMode", "Mod Değiştir / Cycle Mode"),
            new("None", "Kapalı / Off")
        };

        CoreMiddleActionCombo.ItemsSource = new NamedOption[]
        {
            new("PlayPauseOrMute", "Oynat-Duraklat / Sessiz"),
            new("Mute", "Sesi Kapat / Mute"),
            new("ControlCenter", "Denetim Merkezi"),
            new("None", "Kapalı / Off")
        };

        CoreDoubleClickActionCombo.ItemsSource = new NamedOption[]
        {
            new("CommandSpace", "Command Space"),
            new("ControlCenter", "Denetim Merkezi"),
            new("Settings", "Ayarlar / Settings"),
            new("None", "Kapalı / Off")
        };

        CoreRightClickActionCombo.ItemsSource = new NamedOption[]
        {
            new("ContextMenu", "Bağlam Menüsü / Menu"),
            new("ControlCenter", "Denetim Merkezi"),
            new("Settings", "Ayarlar / Settings")
        };

        LanguageCombo.ItemsSource = new LanguageOption[]
        {
            new("tr", "Türkçe"),
            new("en", "English")
        };

        CoreSizePresetCombo.ItemsSource = new NamedOption[]
        {
            new("Small", "Küçük / Small"),
            new("Normal", "Normal"),
            new("Large", "Büyük / Large")
        };

        CoreAnchorCombo.ItemsSource = new NamedOption[]
        {
            new("TopLeft", "Üst Sol / Top Left"),
            new("TopCenter", "Üst Orta / Top Center"),
            new("TopRight", "Üst Sağ / Top Right")
        };

        ShelfEdgeCombo.ItemsSource = new NamedOption[]
        {
            new("Left", "Sol Kenar / Left"),
            new("Right", "Sağ Kenar / Right")
        };

        SwitcherGroupModeCombo.ItemsSource = new NamedOption[]
        {
            new("Mru", "Son Kullanılan (MRU)"),
            new("Monitor", "Monitöre Göre / By Monitor"),
            new("App", "Uygulamaya Göre / By App")
        };

        DockEdgeCombo.ItemsSource = new NamedOption[]
        {
            new("Bottom", "Alt Kenar / Bottom"),
            new("Top", "Üst Kenar / Top"),
            new("Left", "Sol Kenar / Left"),
            new("Right", "Sağ Kenar / Right")
        };

        DockMaterialCombo.ItemsSource = new NamedOption[]
        {
            new("Glass", "Glass"),
            new("Smoked", "Smoked"),
            new("Acrylic", "Acrylic")
        };

        ShelfSizePresetCombo.ItemsSource = new NamedOption[]
        {
            new("Compact", "Kompakt / Compact"),
            new("Normal", "Normal"),
            new("Large", "Geniş / Large")
        };

        ShelfAnchorCombo.ItemsSource = new NamedOption[]
        {
            new("Top", "Üst / Top"),
            new("Center", "Orta / Center"),
            new("Bottom", "Alt / Bottom")
        };

        ShelfOpenBehaviorCombo.ItemsSource = new NamedOption[]
        {
            new("EdgeDragAndHotkey", "Kenar Sürükleme + Kısayol"),
            new("CoreAndEdgeDrag", "Core + Kenar Sürükleme"),
            new("HotkeyOnly", "Yalnızca Kısayol (Alt+Shift+S)")
        };

        bool acrylicOk = ScreenBackdropBlurEngine.IsLiveAcrylicSupported;
        BackdropModeCombo.ItemsSource = new NamedOption[]
        {
            new("Off", "Kapalı"),
            new("Dim", "Dim (Karartma)"),
            new("Blur", "Blur (Statik Gaussian)"),
            new("BlurDim", "Blur + Dim (Önerilen)"),
            new("Acrylic", acrylicOk ? "Acrylic (Windows 11 DWM)" : "Acrylic (Desteklenmiyor)")
        };

        BackdropScopeCombo.ItemsSource = new NamedOption[]
        {
            new("ActiveMonitor", "Yalnızca Command Space monitörü"),
            new("AllMonitors", "Tüm monitörler")
        };

        var captureFormats = new List<NamedOption>
        {
            new("Png", "PNG"),
            new("Jpeg", "JPEG")
        };
        if (ImageFormatSupport.Probe().WebpSupported)
            captureFormats.Add(new("Webp", "WebP (WIC)"));
        CaptureFormatCombo.ItemsSource = captureFormats.ToArray();

        RecorderFpsCombo.ItemsSource = new NamedOption[]
        {
            new("30", "30 FPS"),
            new("60", "60 FPS")
        };

        ReplayDurationSettingsCombo.ItemsSource = new NamedOption[]
        {
            new("15", "15 sn"),
            new("30", "30 sn"),
            new("60", "60 sn"),
            new("120", "120 sn")
        };

        BuildSearchIndex();

        NavVersionText.Text = AppVersionInfo.ShortVersion;
        AboutVersionText.Text = $"{AppVersionInfo.DisplayVersion} ({AppVersionInfo.FullVersion})";
        ThemeStudio.ThemeAppliedNotification += msg => NotificationRequested?.Invoke(msg);

        _universalPreviewStudioView = new UniversalPreviewStudioView(_settingsStore);
        _universalPreviewStudioView.ConfigUpdated += () => SettingsApplied?.Invoke();
        UniversalPreviewStudioHost.Content = _universalPreviewStudioView;

        if (_serviceHub is not null)
        {
            ThemeStudio.AttachProfileService(_serviceHub.Profiles);
            // Gate studio live subscriptions on visibility so hidden SettingsWindow / inactive tabs
            // hold ZERO WASAPI loopback streams and ZERO 1 Hz scheduler wakeups.
            _visualizerStudioView = new VisualizerStudioView(_serviceHub, subscribeImmediately: false);
            _visualizerStudioView.PresetApplied += p =>
            {
                SettingsApplied?.Invoke();
                NotificationRequested?.Invoke($"Visualizer Studio · {p.Name}");
            };
            VisualizerStudioHost.Content = _visualizerStudioView;

            _focusStudioView = new FocusStudioView(_serviceHub, startTickImmediately: false);
            FocusStudioHost.Content = _focusStudioView;

            _smartProfilesView = new SmartProfilesView(_serviceHub);
            _smartProfilesView.ProfileActivatedUi += p =>
            {
                SettingsApplied?.Invoke();
                NotificationRequested?.Invoke($"Profil · {p.NameTr}");
            };
            SmartProfilesHost.Content = _smartProfilesView;

            _gamingModeStudioView = new GamingModeStudioView(_serviceHub.GamingMode);
            _gamingModeStudioView.ConfigUpdated += SyncV3SuiteToSettings;
            _gamingModeStudioView.NotificationRequested += msg => NotificationRequested?.Invoke(msg);
            GamingModeStudioHost.Content = _gamingModeStudioView;

            _wallpaperStudioView = new WallpaperStudioView(_serviceHub);
            _wallpaperStudioView.WallpaperApplied += cfg =>
            {
                _settingsStore.Update(s => s.EnableDynamicWallpaper = cfg.Kind == Core.Services.WallpaperKind.DynamicProcedural && cfg.UserExplicitlyEnabledLive);
                SettingsApplied?.Invoke();
                NotificationRequested?.Invoke($"Wallpaper Studio · {cfg.Kind}");
            };
            WallpaperStudioHost.Content = _wallpaperStudioView;

            _ambientLightingStudioView = new AmbientLightingStudioView(_serviceHub.AmbientLighting, _monitorService);
            _ambientLightingStudioView.ConfigUpdated += SyncV3SuiteToSettings;
            _ambientLightingStudioView.NotificationRequested += msg => NotificationRequested?.Invoke(msg);
            AmbientLightingStudioHost.Content = _ambientLightingStudioView;

            Func<IReadOnlyList<Core.Windows.LayoutMonitorInfo>>? wmMonitorProvider = _serviceHub.WorkspaceLayoutBackend is not null
                ? () => _monitorService.GetMonitors().Select(Core.Windows.LayoutMonitorInfo.FromMonitorInfoModel).ToList()
                : null;
            _v3WorkspaceSuiteView = new V3WorkspaceSuiteView(
                _serviceHub.DesktopLayoutMemory,
                _serviceHub.DesktopSpaces,
                _serviceHub.WorkspaceMemory,
                layoutBackend: _serviceHub.WorkspaceLayoutBackend,
                monitorProvider: wmMonitorProvider);
            _v3WorkspaceSuiteView.SettingsChanged += SyncV3SuiteToSettings;
            _v3WorkspaceSuiteView.NotificationRequested += msg => NotificationRequested?.Invoke(msg);
            _v3WorkspaceSuiteView.SwitchSpaceRequested += spaceId =>
            {
                var res = _serviceHub.DesktopSpaces.SwitchToSpace(
                    spaceId,
                    restoreWindowLayout: _serviceHub.DesktopLayoutMemory.IsEnabled,
                    applyTheme: themeId => IK4RUS.Desktop.DesignSystem.Themes.ThemeManager.Instance.SelectTheme(themeId, persist: true, transitionMs: 220),
                    applyWidgetLayout: layoutId => _serviceHub.WidgetLayout.SwitchLayout(layoutId),
                    applyWindowLayout: layoutId => _serviceHub.DesktopLayoutMemory.RestoreNamedLayout(layoutId),
                    ensureWidgetLayout: layoutId => _serviceHub.WidgetLayout.EnsureLayoutExists(layoutId));
                if (res.Success)
                {
                    _settingsStore.Update(s => s.ActiveDesktopSpaceId = res.ActiveSpaceId);
                    _v3WorkspaceSuiteView.Refresh();
                    SettingsApplied?.Invoke();
                    NotificationRequested?.Invoke(LocalizationService.Instance.IsTurkish
                        ? $"Masaüstü Alanı · {_serviceHub.DesktopSpaces.GetActiveSpace().Name}"
                        : $"Desktop Space · {_serviceHub.DesktopSpaces.GetActiveSpace().Name}");
                }
            };
            _v3WorkspaceSuiteView.PreviousSpaceRequested += () =>
            {
                var res = _serviceHub.DesktopSpaces.SwitchToPreviousSpace(
                    restoreWindowLayout: _serviceHub.DesktopLayoutMemory.IsEnabled,
                    applyTheme: themeId => IK4RUS.Desktop.DesignSystem.Themes.ThemeManager.Instance.SelectTheme(themeId, persist: true, transitionMs: 220),
                    applyWidgetLayout: layoutId => _serviceHub.WidgetLayout.SwitchLayout(layoutId),
                    applyWindowLayout: layoutId => _serviceHub.DesktopLayoutMemory.RestoreNamedLayout(layoutId),
                    ensureWidgetLayout: layoutId => _serviceHub.WidgetLayout.EnsureLayoutExists(layoutId));
                if (res.Success)
                {
                    _settingsStore.Update(s => s.ActiveDesktopSpaceId = res.ActiveSpaceId);
                    _v3WorkspaceSuiteView.Refresh();
                    SettingsApplied?.Invoke();
                }
            };
            _v3WorkspaceSuiteView.RollbackSpaceRequested += () =>
            {
                var res = _serviceHub.DesktopSpaces.RollbackLastSwitch(
                    applyTheme: themeId => IK4RUS.Desktop.DesignSystem.Themes.ThemeManager.Instance.SelectTheme(themeId, persist: true, transitionMs: 220),
                    applyWidgetLayout: layoutId =>
                    {
                        _serviceHub.WidgetLayout.EnsureLayoutExists(layoutId);
                        _serviceHub.WidgetLayout.SwitchLayout(layoutId);
                    },
                    undoWindowLayout: () => _serviceHub.DesktopLayoutMemory.UndoLastRestore());
                if (res.Success)
                {
                    _settingsStore.Update(s => s.ActiveDesktopSpaceId = res.ActiveSpaceId);
                    _v3WorkspaceSuiteView.Refresh();
                    SettingsApplied?.Invoke();
                    NotificationRequested?.Invoke(LocalizationService.Instance.IsTurkish
                        ? $"Alan geçişi geri alındı · {_serviceHub.DesktopSpaces.GetActiveSpace().Name}"
                        : $"Space switch rolled back · {_serviceHub.DesktopSpaces.GetActiveSpace().Name}");
                }
            };
            V3WorkspaceSuiteHost.Content = _v3WorkspaceSuiteView;

            _quickWheelStudioView = new QuickWheelStudioView(
                _serviceHub.QuickWheel,
                _serviceHub.MouseGestures,
                _serviceHub.SmartCorners,
                _serviceHub.SpotlightCursor,
                _monitorService);
            _quickWheelStudioView.ConfigUpdated += SyncV3SuiteToSettings;
            _quickWheelStudioView.NotificationRequested += msg => NotificationRequested?.Invoke(msg);
            QuickWheelStudioHost.Content = _quickWheelStudioView;

            _windowPeekStudioView = new WindowPeekStudioView(_serviceHub.WindowPeek);
            _windowPeekStudioView.ConfigUpdated += SyncV3SuiteToSettings;
            _windowPeekStudioView.NotificationRequested += msg => NotificationRequested?.Invoke(msg);
            WindowPeekStudioHost.Content = _windowPeekStudioView;

            _smartFoldersStudioView = new SmartFoldersStudioView(_serviceHub.SmartFolders);
            _smartFoldersStudioView.ConfigUpdated += SyncV3SuiteToSettings;
            _smartFoldersStudioView.NotificationRequested += msg => NotificationRequested?.Invoke(msg);
            SmartFoldersStudioHost.Content = _smartFoldersStudioView;

            _automationStudioView = new AutomationStudioView(_serviceHub.AutomationStudio);
            _automationStudioView.ConfigUpdated += SyncV3SuiteToSettings;
            _automationStudioView.NotificationRequested += msg => NotificationRequested?.Invoke(msg);
            AutomationStudioHost.Content = _automationStudioView;

            _performanceOverlayStudioView = new PerformanceOverlayStudioView(_serviceHub.PerformanceOverlay, _monitorService);
            _performanceOverlayStudioView.ConfigUpdated += SyncV3SuiteToSettings;
            _performanceOverlayStudioView.NotificationRequested += msg => NotificationRequested?.Invoke(msg);
            PerformanceOverlayStudioHost.Content = _performanceOverlayStudioView;
        }

        _shortcutManagerStudioView = new ShortcutManagerStudioView(_settingsStore, _serviceHub);
        _shortcutManagerStudioView.ShortcutsChanged += () =>
        {
            LoadFromCurrentSettings();
            SettingsApplied?.Invoke();
        };
        _shortcutManagerStudioView.NotificationRequested += msg => NotificationRequested?.Invoke(msg);
        ShortcutManagerStudioHost.Content = _shortcutManagerStudioView;

        LocalizationService.Instance.LanguageChanged += ApplyLocalizedTexts;
        ApplyLocalizedTexts();
        LoadFromCurrentSettings();
    }

    private void BuildSearchIndex()
    {
        _searchIndex.Clear();
        _searchIndex.AddRange(
        [
            new("general", NavGeneral, "genel general dil language web arama search google"),
            new("appearance", NavAppearance, "gorunum appearance vurgu accent opaklik opacity hiz animasyon dwm blur paralaks hareket dynamic wallpaper canli duvar kagidi prosedurel aurora ambient lighting ortam aydinlatma"),
            new("themes", NavThemes, "temalar themes studio pistachio amethyst glacier crimson solar sakura midas monochrome cyber mocha album wallpaper sync kontrast json"),
            new("core", NavCore, "dynamic core kapsul saat boyut kucuk buyuk konum ust sol sag hover oyun game mode tam ekran tekerlek ses bildirim notification hub sessiz kuyruk quiet winrt"),
            new("media", NavMedia, "medya media muzik music album sync gorsellestirici visualizer wasapi fps bant duraklatma audio focus ses odagi ducking oncelik haric discord lyrics sarki sozu lrclib lrc capture ekran goruntusu ocr recorder kayit video replay instant aac"),
            new("command_space", NavCommandSpace, "command space uygulamalar apps indeks ozel komutlar birim hesaplayici fuzzy"),
            new("shelf", NavShelf, "shelf raf dosya surukle kenar referans alt+shift+s downloads indirilenler zip smart folders akilli klasor klasorler duzenle kural rules undo geri al"),
            new("clipboard", NavClipboard, "clipboard pano gecmis dpapi sifreli gizli incognito parola haric tutma limit gun alt+v"),
            new("quick_preview", NavQuickPreview, "quick preview universal preview evrensel onizleme hizli onizleme explorer space pdf png mp4 csv zip klasor"),
            new("workspaces", NavWorkspaces, "workspaces calisma alani developer gaming study custom duzen coklu monitor alt+shift+w switcher dock pip dwm thumbnail window peek pencere onizleme layout hafiza spaces alan desktop space workspace memory"),
            new("monitors", NavMonitors, "monitorler monitors ekran dpi yerlesim dell viewsonic samsung"),
            new("shortcuts", NavShortcuts, "kisayollar shortcuts hotkey cakisma conflict alt ctrl shift altgr klavye keyboard layout duzen turkce kural rule gaming oyun profil profile import export json rollback geri al yerel local tus key quick wheel cark radyal mouse gesture fare hareket smart corners akilli koseler spotlight imlec shake salla"),
            new("privacy", NavPrivacy, "gizlilik privacy yerel local dpapi telemetri guvenlik"),
            new("performance", NavPerformance, "performans performance ram cpu bellek heap gdi handle cache onbellek ryzen rx6600 gaming mode oyun modu allowlist tam ekran fullscreen bastirma performance overlay performans katmani hud fps sensor"),
            new("advanced", NavAdvanced, "gelismis advanced ayar dosyasi json dwm tanilama tek ornek single instance automation studio otomasyon studyosu kural rules no-code"),
            new("about", NavAbout, "hakkinda about surum version font inter jetbrains mono")
        ]);
    }

    public int SectionCount => _searchIndex.Count;

    public IReadOnlyList<string> FilterSectionsByQuery(string query)
    {
        string folded = LocalizationService.FoldTurkish((query ?? string.Empty).Trim());
        var matched = new List<string>();
        foreach (var entry in _searchIndex)
        {
            bool visible = string.IsNullOrEmpty(folded) ||
                           LocalizationService.FoldTurkish(entry.Keywords).Contains(folded, StringComparison.Ordinal);
            entry.Button.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible) matched.Add(entry.Tag);
        }
        return matched;
    }

    public void SelectTab(string tag)
    {
        switch (tag)
        {
            case "appearance": NavAppearance.IsChecked = true; break;
            case "themes": NavThemes.IsChecked = true; break;
            case "core": NavCore.IsChecked = true; break;
            case "media": NavMedia.IsChecked = true; break;
            case "command_space":
            case "apps": NavCommandSpace.IsChecked = true; break;
            case "shelf": NavShelf.IsChecked = true; break;
            case "clipboard": NavClipboard.IsChecked = true; break;
            case "quick_preview": NavQuickPreview.IsChecked = true; break;
            case "workspaces": NavWorkspaces.IsChecked = true; break;
            case "monitors": NavMonitors.IsChecked = true; break;
            case "shortcuts": NavShortcuts.IsChecked = true; break;
            case "privacy": NavPrivacy.IsChecked = true; break;
            case "performance": NavPerformance.IsChecked = true; break;
            case "advanced": NavAdvanced.IsChecked = true; break;
            case "about": NavAbout.IsChecked = true; break;
            default: NavGeneral.IsChecked = true; break;
        }
    }

    public void ApplyLocalizedTexts()
    {
        var loc = LocalizationService.Instance;
        bool tr = loc.IsTurkish;
        Title = $"IK4RUS {loc.Get("set.title")}";
        SettingsSearchPlaceholder.Text = tr ? "Ayarlarda ara..." : "Search settings...";

        NavGeneralText.Text = loc.Get("nav.general");
        CatGeneralHeader.Text = tr ? "GENEL" : "GENERAL";
        CatPersonalizationHeader.Text = tr ? "KİŞİSELLEŞTİRME" : "PERSONALIZATION";
        CatDesktopHeader.Text = tr ? "MASAÜSTÜ" : "DESKTOP";
        CatToolsHeader.Text = tr ? "ARAÇLAR" : "TOOLS";
        CatProductivityHeader.Text = tr ? "ÜRETKENLİK" : "PRODUCTIVITY";
        CatMediaHeader.Text = tr ? "MEDYA" : "MEDIA";
        CatSystemHeader.Text = tr ? "SİSTEM" : "SYSTEM";
        NavAppearanceText.Text = loc.Get("nav.appearance");
        NavThemesText.Text = tr ? "Temalar" : "Themes";
        NavCoreText.Text = loc.Get("nav.dynamic_core");
        NavMediaText.Text = tr ? "Medya" : "Media";
        NavCommandSpaceText.Text = "Command Space";
        NavShelfText.Text = "Shelf";
        NavClipboardText.Text = "Clipboard";
        NavQuickPreviewText.Text = "Quick Preview";
        NavWorkspacesText.Text = "Workspaces";
        NavMonitorsText.Text = loc.Get("nav.monitors");
        NavShortcutsText.Text = loc.Get("nav.shortcuts");
        NavPrivacyText.Text = tr ? "Gizlilik" : "Privacy";
        NavPerformanceText.Text = tr ? "Performans" : "Performance";
        NavAdvancedText.Text = loc.Get("nav.advanced");
        NavAboutText.Text = loc.Get("nav.about");

        LblLangTitle.Text = loc.Get("set.general.lang");
        LblLangDesc.Text = loc.Get("set.general.lang_desc");
        LblWebTitle.Text = loc.Get("set.general.web");
        LblWebDesc.Text = loc.Get("set.general.web_desc");

        LblBlurTitle.Text = loc.Get("set.appearance.blur");
        LblBlurDesc.Text = loc.Get("set.appearance.blur_desc");
        LblMotionTitle.Text = loc.Get("set.appearance.motion");
        LblMotionDesc.Text = loc.Get("set.appearance.motion_desc");
        WinMotionStatusText.Text = MotionEngine.IsWindowsAnimationEnabled
            ? loc.Get("set.appearance.win_motion_on")
            : loc.Get("set.appearance.win_motion_off");
        LblParallaxTitle.Text = loc.Get("set.appearance.parallax");
        LblParallaxDesc.Text = loc.Get("set.appearance.parallax_desc");
        LblOpacityTitle.Text = loc.Get("set.appearance.opacity");
        LblSpeedTitle.Text = loc.Get("set.appearance.speed");
        TxtSwatchPistachio.Text = tr ? "Antep Fıstığı" : "Pistachio";
        TxtSwatchIceBlue.Text = tr ? "Buz Mavisi" : "Ice Blue";
        TxtSwatchAmber.Text = tr ? "Kehribar" : "Amber";
        TxtSwatchMonochrome.Text = tr ? "Monokrom" : "Monochrome";
        TxtSwatchLavender.Text = tr ? "Lavanta" : "Lavender";
        BtnApplyCustomAccent.Content = tr ? "Özel" : "Custom";

        LblShortcutCmd.Text = loc.Get("set.shortcuts.cmd");
        LblFallback.Text = loc.Get("set.shortcuts.fallback");
        LblShortcutRepo.Text = loc.Get("set.shortcuts.reposition");
        LblShortcutCc.Text = loc.Get("set.shortcuts.cc");

        LblShowCoreTitle.Text = loc.Get("set.core.show");
        LblShowCoreDesc.Text = loc.Get("set.core.show_desc");
        LblFullscreenDesc.Text = loc.Get("set.core.fullscreen_desc");
        LblFsBehaviorTitle.Text = loc.Get("set.core.fs_behavior");
        LblCoreWidthTitle.Text = loc.Get("set.core.width");
        LblExpandedWidthTitle.Text = loc.Get("set.core.expanded_width");
        LblTopOffsetTitle.Text = loc.Get("set.core.top_offset");
        LblAlbumColorTitle.Text = loc.Get("set.core.album_color");
        LblMusicClockTitle.Text = loc.Get("set.core.music_clock");
        LblVizModeTitle.Text = loc.Get("set.core.viz_mode");
        LblVizDensityTitle.Text = loc.Get("set.core.viz_density");
        LblVizFpsTitle.Text = loc.Get("set.core.viz_fps");
        LblVolStepTitle.Text = loc.Get("set.core.vol_step");
        LblNotifLenTitle.Text = loc.Get("set.core.notif_len");
        LblPauseIdleTitle.Text = loc.Get("set.core.pause_idle");
        BtnPrevResting.Content = loc.Get("set.core.preview_resting");
        BtnPrevHover.Content = loc.Get("set.core.preview_hover");
        BtnPrevNotif.Content = loc.Get("set.core.preview_notif");
        PrevHoverDate.Text = loc.FormatShortDate(DateTime.Now);
        PrevNotifText.Text = loc.Get("notif.settings_saved");

        LblMonitorsHint.Text = loc.Get("set.monitors.hint");
        LblIndexedTitle.Text = loc.Get("set.apps.indexed");
        BtnReindex.Content = loc.Get("set.apps.reindex");
        BtnClearRecent.Content = loc.Get("set.apps.clear_recent");
        LblCustomTitle.Text = loc.Get("set.apps.custom");
        LblCustomDesc.Text = loc.Get("set.apps.custom_desc");
        BtnAddCustom.Content = loc.Get("set.apps.add");

        LblConfigTitle.Text = loc.Get("set.advanced.config_path");
        BtnOpenFolder.Content = loc.Get("set.advanced.open_folder");
        BtnClearCache.Content = loc.Get("set.advanced.clear_cache");
        LblDwmDiagTitle.Text = loc.Get("set.advanced.dwm_diag");
        LblSingleInstanceNote.Text = loc.Get("set.advanced.single_instance");
        LblPrivacyNote.Text = loc.Get("set.advanced.privacy");

        LblAboutTagline.Text = loc.Get("set.about.tagline");
        LblAboutFonts.Text = loc.Get("set.about.fonts");
        LblAboutLocal.Text = loc.Get("set.about.local");

        BtnClose.Content = loc.Get("set.close");
        BtnSave.Content = loc.Get("set.save");

        LblLyricsCardTitle.Text = tr ? "Şarkı Sözleri Motoru (Lyrics Engine)" : "Lyrics Engine";
        LblLyricsCardDesc.Text = tr
            ? "Gerçek GSMTC takibi · İsteğe bağlı anahtarsız LRCLIB istemcisi (varsayılan KAPALI) · Yerel .lrc desteği"
            : "Real GSMTC tracking · Opt-in keyless LRCLIB client (default OFF) · Manual .lrc import";
        BtnOpenLyricsFromSettings.Content = tr ? "Sözleri Aç" : "Open Lyrics";
        LblEnableLyrics.Text = tr ? "Lyrics Engine modülünü etkinleştir" : "Enable Lyrics Engine module";
        LblShowLyricsCore.Text = tr ? "Dynamic Core üzerinde aktif söz satırını göster" : "Show active lyric line on Dynamic Core";
        LblEnableLrclib.Text = tr ? "Çevrimiçi LRCLIB sorgusuna izin ver (varsayılan KAPALI)" : "Allow online LRCLIB lookup (default OFF)";
        LblEnableLrclibDesc.Text = tr
            ? "Kapalıyken hiçbir ağ isteği gönderilmez; yalnızca manuel .lrc ve yerel önbellek kullanılır."
            : "When off, zero network requests are sent; only manual .lrc and local cache are used.";

        LblCaptureRecorderTitle.Text = tr ? "Ekran Yakalama, Kaydedici & Instant Replay" : "Screen Capture, Recorder & Instant Replay";
        LblCaptureRecorderDesc.Text = tr
            ? "Yalnızca açık kullanıcı tetiklemesi · Her zaman görünür kayıt göstergesi · Gizli kayıt asla yapılmaz"
            : "Explicit user trigger only · Persistent visible recording indicator · Never captures silently";
        LblEnableCapture.Text = tr ? "Screen Capture Studio etkin (Alt+Shift+X · kalıcı sansür + yerel OCR)" : "Enable Screen Capture Studio (Alt+Shift+X · permanent redaction + local OCR)";
        LblCaptureFormat.Text = tr ? "Varsayılan ekran görüntüsü biçimi & imleç" : "Default screenshot format & cursor";
        CaptureIncludeCursorCheck.Content = tr ? "İmleç" : "Cursor";
        LblEnableRecorder.Text = tr ? "Screen Recorder modülünü etkinleştir (Media Foundation H.264 + AAC)" : "Enable Screen Recorder module (Media Foundation H.264 + AAC)";
        LblRecorderHwFps.Text = tr ? "Donanım H.264 kodlama tercih et (AMD RX 6600 AMF / MFT) & FPS" : "Prefer hardware H.264 encoding (AMD RX 6600 AMF / MFT) & FPS";
        LblRecorderSysAudio.Text = tr ? "🔊 Sistem sesini dahil et (WASAPI Loopback · ayrı açık onay · varsayılan KAPALI)" : "🔊 Include system audio (WASAPI Loopback · separate opt-in · default OFF)";
        LblRecorderMicAudio.Text = tr ? "🎙 Mikrofonu dahil et (ayrı açık onay · varsayılan KAPALI)" : "🎙 Include microphone (separate opt-in · default OFF)";
        LblEnableReplay.Text = tr ? "Instant Replay (varsayılan KAPALI · Alt+Shift+F10 ile kaydet)" : "Instant Replay (default OFF · save with Alt+Shift+F10)";
        LblEnableReplayDesc.Text = tr
            ? "Yalnızca açık onayla döngü tamponu tutar; aktifken Dynamic Core & gösterge hapı her zaman görünür."
            : "Opt-in bounded rolling loop; Dynamic Core & indicator pill stay visible whenever active.";
        LblReplayDuration.Text = tr ? "Instant Replay penceresi (15 / 30 / 60 / 120 sn)" : "Instant Replay rolling window (15 / 30 / 60 / 120s)";
        LblReplayRamCap.Text = tr ? "Replay RAM sınırı" : "Replay RAM cap";
        LblReplayDiskCap.Text = tr ? "Replay geçici disk tampon sınırı" : "Replay temp disk spillover cap";

        LblDownloadsCardTitle.Text = tr ? "Smart Download Manager (Akıllı İndirme Yöneticisi)" : "Smart Download Manager";
        LblDownloadsCardDesc.Text = tr
            ? "Olay tabanlı FileSystemWatcher · Güvenli ZIP çıkarıcı · İzinsiz dosya taşıma/silme/çalıştırma yapmaz"
            : "Event-driven FileSystemWatcher · Safe ZIP extractor · Never auto-moves, deletes, or executes files";
        BtnOpenDownloadsFromSettings.Content = tr ? "İndirilenler" : "Downloads";
        LblEnableDownloads.Text = tr ? "Smart Download Manager modülünü etkinleştir" : "Enable Smart Download Manager module";
        LblWatchKnownDownloads.Text = tr ? "Windows İndirilenler (Known Folder) klasörünü olay tabanlı izle" : "Watch Windows Downloads Known Folder (event-driven)";
        LblV2ShortcutsHeader.Text = tr
            ? "V2.0 Modül Kısayolları (Çakışma Korumalı · Windows Alt+Tab Asla Engellenmez)"
            : "V2.0 Module Shortcuts (Conflict-Checked · Windows Alt+Tab Always Preserved)";
        LblV3WorkspacesHeader.Text = tr
            ? "V3.0 · Masaüstü Düzen Hafızası, Alanlar ve Çalışma Alanı Hafızası"
            : "V3.0 · Desktop Layout Memory, Desktop Spaces & Workspace Memory";
        LblV3QuickWheelHeader.Text = tr
            ? "V3.0 · Quick Wheel, Fare Hareketleri, Akıllı Köşeler ve Spotlight İmleç Stüdyosu"
            : "V3.0 · Quick Wheel, Mouse Gestures, Smart Corners & Spotlight Cursor Studio";

        RefreshPlacementOptions();
        RefreshV02Options();
        UpdatePageHeaderTitle();
        RenderMonitorGeometry();
    }

    private void RefreshV02Options()
    {
        var loc = LocalizationService.Instance;
        string? prevSpeed = (AnimSpeedCombo.SelectedItem as NamedOption)?.Value ?? _settingsStore.Current.AnimationSpeed;
        AnimSpeedCombo.ItemsSource = new NamedOption[]
        {
            new("Fast", loc.Get("set.appearance.speed_fast")),
            new("Normal", loc.Get("set.appearance.speed_normal")),
            new("Relaxed", loc.Get("set.appearance.speed_relaxed"))
        };
        SelectNamedOption(AnimSpeedCombo, prevSpeed);

        string? prevFs = (FullscreenBehaviorCombo.SelectedItem as NamedOption)?.Value ?? _settingsStore.Current.FullscreenBehavior;
        FullscreenBehaviorCombo.ItemsSource = new NamedOption[]
        {
            new("HideCompletely", loc.Get("set.core.fs_hide")),
            new("MediaNoticesOnly", loc.Get("set.core.fs_notices")),
            new("KeepVisible", loc.Get("set.core.fs_keep"))
        };
        SelectNamedOption(FullscreenBehaviorCombo, prevFs);

        string? prevViz = (VisualizerModeCombo.SelectedItem as NamedOption)?.Value ?? _settingsStore.Current.VisualizerMode;
        VisualizerModeCombo.ItemsSource = new NamedOption[]
        {
            new("Bars", loc.Get("set.core.viz_bars")),
            new("DotMatrix", loc.Get("set.core.viz_dots")),
            new("Waveform", loc.Get("set.core.viz_wave"))
        };
        SelectNamedOption(VisualizerModeCombo, prevViz);
    }

    private static void SelectNamedOption(ComboBox combo, string? value)
    {
        if (combo.ItemsSource is NamedOption[] opts)
        {
            combo.SelectedItem = opts.FirstOrDefault(o =>
                string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase)) ?? opts[0];
        }
    }

    public void LoadFromCurrentSettings()
    {
        _loading = true;
        try
        {
            var s = _settingsStore.Current;
            _monitors = _monitorService.GetMonitors();
            _selectedMonitorDevice = !string.IsNullOrWhiteSpace(s.PreferredMonitorDevice)
                ? s.PreferredMonitorDevice
                : (_monitors.FirstOrDefault(m => m.IsPrimary)?.DeviceName ?? string.Empty);

            if (LanguageCombo.ItemsSource is LanguageOption[] langs)
                LanguageCombo.SelectedItem = langs.FirstOrDefault(l => l.Code == s.Language) ?? langs[0];
            WebTemplateBox.Text = s.WebSearchTemplate;

            _selectedAccentPreset = s.AccentPreset;
            CustomAccentHexBox.Text = s.CustomAccentHex;
            UpdateAccentSwatchHighlights();
            PanelOpacitySlider.Value = Math.Round(Math.Clamp(s.PanelOpacity, 0.65, 1.0) * 100.0);
            SelectNamedOption(BackdropModeCombo, s.BackdropEffectMode);
            BackdropBlurSlider.Value = Math.Clamp(s.BackdropBlurRadius, 0.0, 40.0);
            BackdropDimSlider.Value = Math.Clamp(s.BackdropDimPercent, 0, 80);
            CmdOpenMsSlider.Value = Math.Clamp(s.CommandSpaceOpenDurationMs, 100, 500);
            CmdCloseMsSlider.Value = Math.Clamp(s.CommandSpaceCloseDurationMs, 100, 400);
            ShadowIntensitySlider.Value = Math.Clamp(s.ShadowIntensityPercent, 0, 100);
            BackdropThemeTintCheck.IsChecked = s.BackdropThemeTint;
            SelectNamedOption(BackdropScopeCombo, s.BackdropMonitorScope);
            UpdateBackdropControlStates();
            RefreshV02Options();
            SelectNamedOption(AnimSpeedCombo, s.AnimationSpeed);
            EnableDwmCheck.IsChecked = s.EnableDwmBackdrop;
            ReduceMotionCheck.IsChecked = s.ReduceMotion;
            EnableParallaxCheck.IsChecked = s.EnableParallax;
            UpdateDwmStatusDisplays(_dwmStatusProvider?.Invoke(), s.EnableDwmBackdrop);

            // Dynamic Core + Media
            ShowCoreCheck.IsChecked = s.ShowDynamicCore;
            SelectNamedOption(CoreSizePresetCombo, s.DynamicCoreSizePreset);
            SelectNamedOption(CoreAnchorCombo, s.DynamicCoreHorizontalAnchor);
            RefreshPlacementOptions();
            SelectPlacementValue(s.DynamicCorePlacement);
            SelectNamedOption(FullscreenBehaviorCombo, s.FullscreenBehavior);
            TopOffsetSlider.Value = s.DynamicCoreTopOffsetDip;
            CoreHoverDelaySlider.Value = s.DynamicCoreHoverDelayMs;
            CoreAutoHideCheck.IsChecked = s.DynamicCoreAutoHide;
            CoreGameModeCheck.IsChecked = s.DynamicCoreGameMode;
            CoreMiddleClickPlayCheck.IsChecked = s.DynamicCoreMiddleClickPlayPause;
            SelectNamedOption(CoreDisplayModeCombo, s.DynamicCoreDisplayMode);
            CoreClockSecondsCheck.IsChecked = s.DynamicCoreClockShowSeconds;
            CoreClockDateCheck.IsChecked = s.DynamicCoreClockShowDate;
            CoreGamingMoveOtherMonCheck.IsChecked = s.DynamicCoreGamingMoveOtherMonitor;
            SelectNamedOption(CoreWheelActionCombo, s.DynamicCoreWheelAction);
            SelectNamedOption(CoreMiddleActionCombo, s.DynamicCoreMiddleClickAction);
            SelectNamedOption(CoreDoubleClickActionCombo, s.DynamicCoreDoubleClickAction);
            SelectNamedOption(CoreRightClickActionCombo, s.DynamicCoreRightClickAction);
            LoadCoreSlotsCollection(s.DynamicCoreExtendedSlots);
            LoadUserAliasesCollection(s.CommandSpaceCustomAliases);
            VolumeStepSlider.Value = s.VolumeWheelStepPercent;
            NotifDurationSlider.Value = s.NotificationDurationMs;

            CoreWidthSlider.Value = s.MusicCompactWidthDip;
            ExpandedWidthSlider.Value = s.MusicExpandedWidthDip;
            UseAlbumColorCheck.IsChecked = s.UseAlbumAccentColor;
            ShowMusicClockCheck.IsChecked = s.ShowClockInMusicCompact;
            SelectNamedOption(VisualizerModeCombo, s.VisualizerMode);
            VizBandsSlider.Value = s.VisualizerExpandedBands;
            VisualizerFpsCombo.SelectedItem = s.VisualizerExpandedFps >= 60 ? 60 : 30;
            PauseIdleSlider.Value = s.PauseIdleDelaySeconds;

            // V2.0 Stage 2 — Audio Focus & Notification Hub
            EnableAudioFocusCheck.IsChecked = s.EnableAudioFocus;
            AudioFocusAutoDuckCheck.IsChecked = s.AudioFocusAutoDuck;
            AudioFocusRememberCheck.IsChecked = s.AudioFocusRememberVolumes;
            AudioFocusReductionSlider.Value = Math.Clamp(s.AudioFocusDuckReductionPercent, 10, 90);
            AudioFocusMinVolSlider.Value = Math.Clamp(s.AudioFocusMinDuckedVolumePercent, 0, 50);
            AudioFocusPriorityBox.Text = string.Join(", ", s.AudioFocusPriorityApps ?? []);
            AudioFocusExcludedBox.Text = string.Join(", ", s.AudioFocusExcludedApps ?? []);

            EnableNotifHubCheck.IsChecked = s.EnableNotificationHub;
            NotifHubQuietGamingCheck.IsChecked = s.NotificationHubQuietOnGaming;
            NotifHubQuietFocusCheck.IsChecked = s.NotificationHubQuietOnFocus;
            NotifHubRetentionSlider.Value = Math.Clamp(s.NotificationHubRetentionDays, 1, 90);
            NotifHubMaxItemsSlider.Value = Math.Clamp(s.NotificationHubMaxItems, 20, 1000);
            EnableWinNotifBridgeCheck.IsChecked = s.EnableWindowsNotificationBridge;
            _universalPreviewStudioView?.Refresh();

            if (_serviceHub is not null)
            {
                var bridge = _serviceHub.NotificationHub.GetWindowsBridgeStatus();
                NotifHubBridgeDiagText.Text = LocalizationService.Instance.IsTurkish ? bridge.DiagnosticTr : bridge.DiagnosticEn;
            }

            // V2.0 Stage 1 — Lyrics Engine & Smart Download Manager
            EnableLyricsModuleCheck.IsChecked = s.EnableLyricsModule;
            ShowLyricsInCoreCheck.IsChecked = s.ShowLyricsInDynamicCore;
            EnableLrclibOnlineCheck.IsChecked = s.EnableLrclibOnlineLookup;

            EnableDownloadsCheck.IsChecked = s.EnableSmartDownloadManager;
            DownloadsWatchKnownCheck.IsChecked = s.DownloadsWatchKnownFolder;

            // V2.0 Stage 4 — Screen Capture Studio, Screen Recorder & Instant Replay (strict OFF defaults preserved)
            EnableScreenCaptureCheck.IsChecked = s.EnableScreenCaptureStudio;
            SelectNamedOption(CaptureFormatCombo, s.CaptureDefaultFormat);
            CaptureIncludeCursorCheck.IsChecked = s.CaptureIncludeCursor;
            EnableScreenRecorderCheck.IsChecked = s.EnableScreenRecorder;
            RecorderHwEncodeCheck.IsChecked = s.RecorderPreferHardwareEncode;
            SelectNamedOption(RecorderFpsCombo, s.RecorderDefaultFps >= 60 ? "60" : "30");
            RecorderSysAudioCheck.IsChecked = s.RecorderIncludeSystemAudio;
            RecorderMicAudioCheck.IsChecked = s.RecorderIncludeMicrophone;
            EnableInstantReplayCheck.IsChecked = s.EnableInstantReplay;
            SelectNamedOption(ReplayDurationSettingsCombo, s.InstantReplayDurationSeconds.ToString());
            ReplayRamCapSlider.Value = Math.Clamp(s.InstantReplayMaxMemoryMb, 32, 512);
            ReplayDiskCapSlider.Value = Math.Clamp(s.InstantReplayMaxDiskMb, 64, 2048);

            // V0.3 / V2.0 Productivity Modules
            EnableShelfCheck.IsChecked = s.EnableShelfModule;
            SelectNamedOption(ShelfEdgeCombo, s.ShelfEdge);
            SelectNamedOption(ShelfSizePresetCombo, s.ShelfSizePreset);
            SelectNamedOption(ShelfAnchorCombo, s.ShelfVerticalAnchor);
            SelectNamedOption(ShelfOpenBehaviorCombo, s.ShelfOpenBehavior);
            ShelfAutoShowCheck.IsChecked = s.ShelfAutoShowOnEdgeDrag;
            ShelfPersistPinnedCheck.IsChecked = s.ShelfPersistPinnedShelves;
            ShelfPersistTempCheck.IsChecked = s.ShelfPersistTemporaryShelves;

            EnableClipboardCheck.IsChecked = s.EnableClipboardHistory;
            ClipboardPersistCheck.IsChecked = s.ClipboardPersistEncrypted;
            ClipboardIncognitoCheck.IsChecked = s.ClipboardIncognitoMode;
            ClipboardScreenSecretsCheck.IsChecked = s.ClipboardScreenSecrets;
            ClipboardMaxItemsSlider.Value = Math.Clamp(s.ClipboardMaxItems, 10, 500);
            ClipboardRetentionSlider.Value = Math.Clamp(s.ClipboardRetentionDays, 1, 90);
            ClipboardExcludedAppsBox.Text = string.Join(", ", s.ClipboardExcludedApps ?? []);

            EnableQuickPreviewCheck.IsChecked = s.EnableQuickPreview;
            EnableWorkspacesCheck.IsChecked = s.EnableWorkspacesModule;

            // V2.0 Stage 3 — App Switcher 2.0, Optional Standalone Dock (default OFF), Universal PiP
            EnableAppSwitcherCheck.IsChecked = s.EnableAppSwitcher;
            SelectNamedOption(SwitcherGroupModeCombo, s.AppSwitcherDefaultGroupMode);
            EnableStandaloneDockCheck.IsChecked = s.EnableStandaloneDock;
            SelectNamedOption(DockEdgeCombo, s.DockEdge);
            SelectNamedOption(DockMaterialCombo, s.DockMaterial);
            DockIconSizeSlider.Value = Math.Clamp(s.DockIconSizeDip, 32, 64);
            DockMagnificationCheck.IsChecked = s.DockMagnificationEnabled;
            DockAutoHideCheck.IsChecked = s.DockAutoHide;
            DockHideFullscreenCheck.IsChecked = s.DockHideInFullscreen;
            DockShowRunningCheck.IsChecked = s.DockShowRunningApps;
            EnableUniversalPipCheck.IsChecked = s.EnableUniversalPip;
            PipDefaultOpacitySlider.Value = Math.Clamp(Math.Round(s.PipDefaultOpacity * 100.0), 30, 100);
            PipAspectLockCheck.IsChecked = s.PipDefaultLockAspect;
            PipTopmostCheck.IsChecked = s.PipDefaultTopmost;
            PipSnapEdgesCheck.IsChecked = s.PipDefaultSnapToEdges;

            // All 6 Hotkeys
            SelectComboString(CmdModCombo, s.CommandSpaceModifiers, "Alt");
            SelectComboString(CmdKeyCombo, s.CommandSpaceKey, "Space");
            AllowFallbackCheck.IsChecked = s.AllowHotkeyFallback;
            SelectComboString(RepoModCombo, s.RepositionModifiers, "Alt+Shift");
            SelectComboString(RepoKeyCombo, s.RepositionKey, "R");
            SelectComboString(CcModCombo, s.ControlCenterModifiers, "Ctrl+Alt");
            SelectComboString(CcKeyCombo, s.ControlCenterKey, "Space");
            SelectComboString(ShelfModCombo, s.ShelfModifiers, "Alt+Shift");
            SelectComboString(ShelfKeyCombo, s.ShelfKey, "S");
            SelectComboString(ClipModCombo, s.ClipboardModifiers, "Alt");
            SelectComboString(ClipKeyCombo, s.ClipboardKey, "V");
            SelectComboString(WsModCombo, s.WorkspacesModifiers, "Alt+Shift");
            SelectComboString(WsKeyCombo, s.WorkspacesKey, "W");
            UpdateHotkeyStatusLabels();
            ValidateShortcutConflictsLive();
            _legacyHotkeyCombosDirty = false;

            UpdateSliderLabels();
            RenderMonitorGeometry();

            IndexedCountText.Text = (_appIndexer?.Count ?? 0).ToString();
            _customCommands.Clear();
            foreach (var cmd in s.CustomCommands)
            {
                _customCommands.Add(new CustomCommandEntry
                {
                    Name = cmd.Name,
                    Description = cmd.Description,
                    Target = cmd.Target,
                    Arguments = cmd.Arguments,
                    WorkingDirectory = cmd.WorkingDirectory
                });
            }

            ConfigPathText.Text = _settingsStore.SettingsPath;
            CacheStatsText.Text = $"{IconExtractor.CachedCount} / {IconExtractor.MaxCacheEntries}";
            RefreshPrivacyAndPerfMetrics();
            RefreshAboutDiagnostics();
            SaveNoticeText.Text = string.Empty;
        }
        finally
        {
            _loading = false;
        }
    }

    private static void SelectComboString(ComboBox combo, string? value, string fallback)
    {
        if (combo.ItemsSource is string[] list && value is not null && list.Contains(value))
            combo.SelectedItem = value;
        else
            combo.SelectedItem = fallback;
    }

    private IReadOnlyList<(string ActionA, string ActionB, string Binding)> ValidateShortcutConflictsLive()
    {
        var s = _settingsStore.Current;
        string GetMod(string current, ComboBox combo) => _legacyHotkeyCombosDirty ? (combo.SelectedItem as string ?? current) : current;
        string GetKey(string current, ComboBox combo) => _legacyHotkeyCombosDirty ? (combo.SelectedItem as string ?? current) : current;
        bool IsOn(string id, bool modOn) =>
            modOn &&
            !(s.DisabledGlobalShortcutIds?.Contains(id) == true) &&
            !(s.ClearedGlobalShortcutIds?.Contains(id) == true);

        var entries = new List<(string, HotkeyBinding, bool)>
        {
            ("Command Space", new HotkeyBinding(GetMod(s.CommandSpaceModifiers, CmdModCombo), GetKey(s.CommandSpaceKey, CmdKeyCombo)), IsOn("global.command_space", true)),
            ("Dynamic Core Monitör", new HotkeyBinding(GetMod(s.RepositionModifiers, RepoModCombo), GetKey(s.RepositionKey, RepoKeyCombo)), IsOn("global.reposition_core", s.ShowDynamicCore)),
            ("Denetim Merkezi", new HotkeyBinding(GetMod(s.ControlCenterModifiers, CcModCombo), GetKey(s.ControlCenterKey, CcKeyCombo)), IsOn("global.control_center", true)),
            ("Shelf", new HotkeyBinding(GetMod(s.ShelfModifiers, ShelfModCombo), GetKey(s.ShelfKey, ShelfKeyCombo)), IsOn("global.shelf", EnableShelfCheck.IsChecked == true)),
            ("Clipboard", new HotkeyBinding(GetMod(s.ClipboardModifiers, ClipModCombo), GetKey(s.ClipboardKey, ClipKeyCombo)), IsOn("global.clipboard", true)),
            ("Workspaces", new HotkeyBinding(GetMod(s.WorkspacesModifiers, WsModCombo), GetKey(s.WorkspacesKey, WsKeyCombo)), IsOn("global.workspaces", EnableWorkspacesCheck.IsChecked == true)),
            ("Desktop Canvas Edit", new HotkeyBinding(s.CanvasEditModifiers, s.CanvasEditKey), IsOn("global.canvas_edit", s.EnableDesktopCanvas)),
            ("App Switcher", new HotkeyBinding(s.AppSwitcherModifiers, s.AppSwitcherKey), IsOn("global.app_switcher", EnableAppSwitcherCheck.IsChecked == true)),
            ("Universal PiP", new HotkeyBinding(s.PipModifiers, s.PipKey), IsOn("global.universal_pip", EnableUniversalPipCheck.IsChecked == true)),
            ("Capture Studio", new HotkeyBinding(s.CaptureModifiers, s.CaptureKey), IsOn("global.capture_studio", EnableScreenCaptureCheck.IsChecked == true)),
            ("Instant Replay", new HotkeyBinding(s.InstantReplayModifiers, s.InstantReplayKey), IsOn("global.instant_replay", EnableScreenRecorderCheck.IsChecked == true && EnableInstantReplayCheck.IsChecked == true)),
            ("Notification Hub", new HotkeyBinding(s.NotificationHubModifiers, s.NotificationHubKey), IsOn("global.notification_hub", EnableNotifHubCheck.IsChecked == true)),
            ("Window Peek", new HotkeyBinding(s.WindowPeekModifiers, s.WindowPeekKey), IsOn("global.window_peek", s.EnableWindowPeek))
        };

        var conflicts = GlobalHotkeyService.DetectBindingConflicts(entries);
        if (conflicts.Count > 0)
        {
            HotkeyConflictBannerText.Text = "Kısayol çakışması tespit edildi: " +
                string.Join(" · ", conflicts.Select(c => $"{c.ActionA} ↔ {c.ActionB} ({c.Binding})"));
            HotkeyConflictBanner.Visibility = Visibility.Visible;
        }
        else
        {
            HotkeyConflictBanner.Visibility = Visibility.Collapsed;
        }
        return conflicts;
    }

    private void HotkeyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && IsLoaded)
        {
            _legacyHotkeyCombosDirty = true;
            ValidateShortcutConflictsLive();
        }
    }

    private void RefreshPrivacyAndPerfMetrics()
    {
        var s = _settingsStore.Current;
        PrivacyLiveSummary.Text =
            $"Clipboard Geçmişi: {(s.EnableClipboardHistory ? "Etkin" : "KAPALI (Varsayılan)")}  ·  " +
            $"DPAPI Kalıcılık: {(s.ClipboardPersistEncrypted ? "Açık" : "Kapalı")}  ·  " +
            $"LRCLIB Ağ: {(s.EnableLrclibOnlineLookup ? "Açık" : "KAPALI")}  ·  " +
            $"Instant Replay: {(s.EnableInstantReplay ? "Açık" : "KAPALI")}  ·  " +
            $"Kayıt Ses/Mik: {(s.RecorderIncludeSystemAudio ? "Sis+" : "")}{(s.RecorderIncludeMicrophone ? "Mik" : (!s.RecorderIncludeSystemAudio ? "KAPALI" : ""))}";

        try
        {
            using var proc = Process.GetCurrentProcess();
            proc.Refresh();
            double wsMb = proc.WorkingSet64 / (1024.0 * 1024.0);
            double privMb = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
            double heapMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
            uint gdi = NativeMethods.GetGuiResources(NativeMethods.GetCurrentProcess(), NativeMethods.GR_GDIOBJECTS);
            PerfMetricsText.Text =
                $"Working Set: {wsMb:F1} MiB   ·   Private Bytes: {privMb:F1} MiB   ·   Managed Heap: {heapMb:F1} MiB\n" +
                $"Threads: {proc.Threads.Count}   ·   Handles: {proc.HandleCount}   ·   GDI Objects: {gdi}   ·   PID: {proc.Id}";
        }
        catch { }
    }

    public void SetStatusPreview(string commandSpaceStatusText, string repositionStatusText, string? dwmSummary = null)
    {
        HotkeyStatusText.Text = commandSpaceStatusText;
        HotkeyStatusText.Foreground = (Brush)FindResource("AccentBrush");
        RepositionStatusText.Text = repositionStatusText;
        DwmCleanStatusText.Text = LocalizationService.Instance.Get("dwm.active_clean");
        if (!string.IsNullOrEmpty(dwmSummary)) DwmStatusReadout.Text = dwmSummary;
    }

    private void UpdateDwmStatusDisplays(DwmBackdropStatus? dwm, bool requested)
    {
        var loc = LocalizationService.Instance;
        DwmCleanStatusText.Text = !requested ? loc.Get("dwm.disabled_clean")
            : (dwm is { ApiAcceptedRealBlur: true } ? loc.Get("dwm.active_clean") : loc.Get("dwm.fallback_clean"));

        DwmStatusReadout.Text = dwm is not null
            ? $"{dwm.Summary} | IsLayered={dwm.IsLayeredWindow}, ExtendHR=0x{dwm.ExtendFrameHResult:X8}, SetHR=0x{dwm.BackdropSetHResult:X8}, Readback={dwm.BackdropReadbackValue}"
            : $"Windows build {Environment.OSVersion.Version.Build}";
    }

    private void RefreshPlacementOptions()
    {
        var loc = LocalizationService.Instance;
        string? prev = (PlacementCombo.SelectedItem as PlacementOption)?.Value ?? _settingsStore.Current.DynamicCorePlacement;
        PlacementCombo.ItemsSource = new PlacementOption[]
        {
            new("Primary", loc.Get("set.core.place_primary")),
            new("Cursor", loc.Get("set.core.place_cursor")),
            new("Specific", loc.Get("set.core.place_specific"))
        };
        SelectPlacementValue(prev);
    }

    private void SelectPlacementValue(string? value)
    {
        if (PlacementCombo.ItemsSource is PlacementOption[] opts)
            PlacementCombo.SelectedItem = opts.FirstOrDefault(o => string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase)) ?? opts[0];
    }

    private void RenderMonitorGeometry()
    {
        if (MonitorGeometryCanvas is null) return;
        MonitorGeometryCanvas.Children.Clear();

        if (_monitors.Count == 0) _monitors = _monitorService.GetMonitors();
        var loc = LocalizationService.Instance;

        string activeTargetDevice = string.Equals(_settingsStore.Current.DynamicCorePlacement, "Specific", StringComparison.OrdinalIgnoreCase) &&
                                    !string.IsNullOrEmpty(_selectedMonitorDevice)
            ? _selectedMonitorDevice
            : (_monitors.FirstOrDefault(m => m.IsPrimary)?.DeviceName ?? string.Empty);

        var projected = MonitorLayoutCalculator.Project(_monitors, 556, 234, padding: 20, activeTargetDevice);

        var gridDotBrush = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
        for (int gx = 16; gx < 550; gx += 20)
        {
            for (int gy = 16; gy < 228; gy += 20)
            {
                var dot = new System.Windows.Shapes.Ellipse { Width = 1.5, Height = 1.5, Fill = gridDotBrush, IsHitTestVisible = false };
                Canvas.SetLeft(dot, gx);
                Canvas.SetTop(dot, gy);
                MonitorGeometryCanvas.Children.Add(dot);
            }
        }

        Color liveAccent = ThemeEngine.ResolveAccentColor(_selectedAccentPreset, CustomAccentHexBox.Text, out _);
        var selectedMonBorder = new SolidColorBrush(Color.FromArgb(0x99, liveAccent.R, liveAccent.G, liveAccent.B));
        selectedMonBorder.Freeze();

        foreach (var rect in projected)
        {
            var m = rect.Monitor;
            bool isSelected = rect.IsSelectedCoreTarget;

            var tile = new Border
            {
                Width = rect.Width,
                Height = rect.Height,
                CornerRadius = new CornerRadius(12),
                Background = (Brush)FindResource(isSelected ? "AccentWashBrush" : "ElevatedBrush"),
                BorderBrush = isSelected ? selectedMonBorder : (Brush)FindResource("SpecularBorderBrush"),
                BorderThickness = new Thickness(isSelected ? 1.25 : 1),
                Cursor = Cursors.Hand,
                Tag = m,
                ToolTip = $"{m.FriendlyName} · {m.PixelWidth}×{m.PixelHeight} @ {m.DpiPercent}%"
            };

            var content = new Grid { Margin = new Thickness(8) };
            if (isSelected)
            {
                content.Children.Add(new Border
                {
                    Width = Math.Min(36, rect.Width * 0.42),
                    Height = 5,
                    CornerRadius = new CornerRadius(2.5),
                    Background = (Brush)FindResource("AccentBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 1, 0, 0)
                });
            }

            var labels = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var monNameTb = new TextBlock
            {
                Text = m.FriendlyName,
                FontSize = rect.Width < 105 ? 10 : 11.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = Math.Max(40, rect.Width - 14)
            };
            monNameTb.SetResourceReference(TextBlock.FontFamilyProperty, "FontPrimary");
            monNameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            labels.Children.Add(monNameTb);
            labels.Children.Add(new TextBlock
            {
                Text = $"{m.PixelWidth}×{m.PixelHeight}",
                FontFamily = (FontFamily)FindResource("FontMono"),
                FontSize = 9.5,
                Foreground = (Brush)FindResource(isSelected ? "AccentBrush" : "SecondaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0)
            });
            labels.Children.Add(new TextBlock
            {
                Text = m.IsPrimary ? $"{m.DpiPercent}% · {loc.Get("set.monitors.primary")}" : $"{m.DpiPercent}%",
                FontFamily = (FontFamily)FindResource("FontMono"),
                FontSize = 9,
                Foreground = (Brush)FindResource("InactiveBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0)
            });

            content.Children.Add(labels);
            tile.Child = content;
            tile.MouseLeftButtonUp += MonitorCanvasTile_Click;
            Canvas.SetLeft(tile, rect.Left);
            Canvas.SetTop(tile, rect.Top);
            MonitorGeometryCanvas.Children.Add(tile);
        }

        MonitorDetailsList.ItemsSource = _monitors.Select(m =>
        {
            bool isTarget = string.Equals(m.DeviceName, activeTargetDevice, StringComparison.OrdinalIgnoreCase);
            string orient = m.IsPortrait ? loc.Get("set.monitors.portrait") : loc.Get("set.monitors.landscape");
            string meta = m.IsPrimary ? $"{orient} · {loc.Get("set.monitors.primary")}" : orient;
            string geo = $"{m.PixelWidth}×{m.PixelHeight}  ·  {m.DpiPercent}%  ·  ({m.PixelLeft}, {m.PixelTop})";
            return new MonitorDetailRow(m, m.FriendlyName, meta, geo, isTarget ? Visibility.Visible : Visibility.Collapsed);
        }).ToList();
    }

    private void MonitorCanvasTile_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MonitorInfoModel m }) SelectCoreMonitor(m);
    }

    private void MonitorRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MonitorDetailRow row }) SelectCoreMonitor(row.Monitor);
    }

    private void SelectCoreMonitor(MonitorInfoModel monitor)
    {
        _selectedMonitorDevice = monitor.DeviceName;
        SelectPlacementValue("Specific");
        _settingsStore.Update(s =>
        {
            s.DynamicCorePlacement = "Specific";
            s.PreferredMonitorDevice = monitor.DeviceName;
        });
        RenderMonitorGeometry();
        CoreMonitorSelected?.Invoke(monitor);
        SettingsApplied?.Invoke();
        SaveNoticeText.Text = LocalizationService.Instance.Format("notif.monitor_switched", monitor.FriendlyName);
    }

    private void UpdateHotkeyStatusLabels()
    {
        var cmdStatus = _hotkeyService.CommandSpaceStatus;
        HotkeyStatusText.Text = cmdStatus.Message;
        HotkeyStatusText.Foreground = !cmdStatus.IsRegistered
            ? (Brush)FindResource("ErrorBrush")
            : cmdStatus.UsedFallback ? (Brush)FindResource("WarnBrush") : (Brush)FindResource("AccentBrush");

        RepositionStatusText.Text = _hotkeyService.RepositionStatus.Message;
        ControlCenterHotkeyStatusText.Text = _hotkeyService.ControlCenterStatus.Message;
        ShelfHotkeyStatusText.Text = _hotkeyService.ShelfStatus.Message;
        ClipboardHotkeyStatusText.Text = _hotkeyService.ClipboardStatus.Message;
        WorkspacesHotkeyStatusText.Text = _hotkeyService.WorkspacesStatus.Message;
        if (V2HotkeysSummaryText is not null)
        {
            static string Fmt(HotkeyRegistrationStatus st) =>
                st.IsRegistered ? st.Message : $"{st.Requested.DisplayLabel} ({st.Message})";
            V2HotkeysSummaryText.Text =
                $"App Switcher: {Fmt(_hotkeyService.AppSwitcherStatus)}\n" +
                $"Universal PiP: {Fmt(_hotkeyService.UniversalPipStatus)}\n" +
                $"Capture Studio: {Fmt(_hotkeyService.ScreenCaptureStatus)}\n" +
                $"Instant Replay: {Fmt(_hotkeyService.InstantReplaySaveStatus)}\n" +
                $"Notification Hub: {Fmt(_hotkeyService.NotificationHubStatus)}\n" +
                $"Window Peek: {Fmt(_hotkeyService.WindowPeekStatus)}";
        }
    }

    private void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string presetKey }) return;
        _selectedAccentPreset = presetKey;
        UpdateAccentSwatchHighlights();
        ThemeEngine.ApplyAccentToApplication(_selectedAccentPreset, CustomAccentHexBox.Text);
    }

    private void CustomAccentHexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (CustomSwatchPreview is null) return;
        if (ThemeEngine.TryParseHexColor(CustomAccentHexBox.Text, out Color c))
            CustomSwatchPreview.Background = new SolidColorBrush(c);
    }

    private void UpdateAccentSwatchHighlights()
    {
        var accentBrush = new SolidColorBrush(ThemeEngine.ResolveAccentColor(_selectedAccentPreset, CustomAccentHexBox.Text, out _));
        CustomSwatchPreview.Background = accentBrush;

        var buttons = new (Button Btn, string Key)[]
        {
            (SwatchPistachio, "Pistachio"),
            (SwatchIceBlue, "IceBlue"),
            (SwatchAmber, "Amber"),
            (SwatchMonochrome, "Monochrome"),
            (SwatchLavender, "Lavender")
        };

        var normalBorder = new SolidColorBrush(Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF));
        foreach (var (btn, key) in buttons)
            btn.BorderBrush = string.Equals(key, _selectedAccentPreset, StringComparison.OrdinalIgnoreCase) ? accentBrush : normalBorder;
    }

    private void SettingsSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IsLoaded)
        {
            UpdateSliderLabels();
            UpdateBackdropPreviewVisual();
        }
    }

    private void BackdropControl_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        UpdateBackdropControlStates();
    }

    private void UpdateBackdropControlStates()
    {
        if (BackdropModeCombo is null || BackdropBlurSlider is null) return;
        string mode = (BackdropModeCombo.SelectedItem as NamedOption)?.Value ?? "BlurDim";
        bool supportsBlurSlider = mode is "Blur" or "BlurDim";
        bool supportsDimSlider = mode is "Dim" or "BlurDim" or "Acrylic";
        bool acrylicSupported = ScreenBackdropBlurEngine.IsLiveAcrylicSupported;

        BackdropBlurSlider.IsEnabled = supportsBlurSlider;
        BackdropBlurRow.Opacity = supportsBlurSlider ? 1.0 : 0.48;
        if (!supportsBlurSlider)
        {
            BackdropBlurDisabledNote.Text = mode == "Acrylic"
                ? "Windows 11 DWM Acrylic sabit sistem bulanıklık yarıçapı kullanır."
                : "Seçili arka plan modu bulanıklık yarıçapı kullanmaz.";
            BackdropBlurDisabledNote.Visibility = Visibility.Visible;
        }
        else
        {
            BackdropBlurDisabledNote.Visibility = Visibility.Collapsed;
        }

        BackdropDimSlider.IsEnabled = supportsDimSlider;
        BackdropDimRow.Opacity = supportsDimSlider ? 1.0 : 0.48;
        if (!supportsDimSlider)
        {
            BackdropDimDisabledNote.Text = "Karartma yalnızca Dim, Blur + Dim veya Acrylic modunda uygulanır.";
            BackdropDimDisabledNote.Visibility = Visibility.Visible;
        }
        else
        {
            BackdropDimDisabledNote.Visibility = Visibility.Collapsed;
        }

        BackdropThemeTintCheck.IsEnabled = mode != "Off";
        BackdropScopeCombo.IsEnabled = mode != "Off";

        BackdropMethodHintText.Text = mode switch
        {
            "Off" => "Arka plan efekti kapalı · yalnızca Command Space paneli gösterilir.",
            "Dim" => "Yalnızca hafif tam ekran karartma · ekran yakalama kullanılmaz.",
            "Blur" => "Statik Gaussian Blur · açılışta hedef monitör geçici bellekte bulanıklaştırılır (diske yazılmaz, kapanışta serbest bırakılır).",
            "Acrylic" => acrylicSupported
                ? "Windows 11 canlı DWM Acrylic (DWMSBT_TRANSIENTWINDOW) · yarıçap işletim sistemi tarafından yönetilir."
                : "Bu sistemde canlı Acrylic desteklenmiyor · otomatik olarak Dim moduna dönülür.",
            _ => "Statik Gaussian Blur + Dim · açılışta hedef monitör geçici bellekte bulanıklaştırılır (diske yazılmaz, kapanışta serbest bırakılır)."
        };

        UpdateBackdropPreviewVisual();
    }

    private void UpdateBackdropPreviewVisual()
    {
        if (BackdropPreviewBlurEffect is null || BackdropPreviewDimRect is null) return;
        string mode = (BackdropModeCombo.SelectedItem as NamedOption)?.Value ?? "BlurDim";
        double radius = mode is "Blur" or "BlurDim" ? BackdropBlurSlider.Value : (mode == "Acrylic" ? 22.0 : 0.0);
        double dim = mode is "Dim" or "BlurDim" or "Acrylic" ? BackdropDimSlider.Value / 100.0 : 0.0;
        BackdropPreviewBlurEffect.Radius = radius;
        BackdropPreviewDimRect.Opacity = dim;
        BackdropPreviewTintRect.Opacity = (mode != "Off" && BackdropThemeTintCheck.IsChecked == true) ? 0.16 : 0.0;
        BackdropPreviewPanelPlate.Opacity = Math.Clamp(PanelOpacitySlider.Value / 100.0, 0.65, 1.0);
    }

    private void BackdropLivePreview_Click(object sender, RoutedEventArgs e)
    {
        SaveBackdropFieldsOnly();
        SettingsApplied?.Invoke();
        LiveBackdropPreviewRequested?.Invoke();
    }

    private void BackdropResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        _loading = true;
        try
        {
            SelectNamedOption(BackdropModeCombo, "BlurDim");
            BackdropBlurSlider.Value = 18;
            BackdropDimSlider.Value = 35;
            PanelOpacitySlider.Value = 90;
            CmdOpenMsSlider.Value = 220;
            CmdCloseMsSlider.Value = 170;
            ShadowIntensitySlider.Value = 62;
            BackdropThemeTintCheck.IsChecked = false;
            SelectNamedOption(BackdropScopeCombo, "ActiveMonitor");
            UpdateSliderLabels();
            UpdateBackdropControlStates();
        }
        finally
        {
            _loading = false;
        }
        SaveBackdropFieldsOnly();
        SettingsApplied?.Invoke();
        SaveNoticeText.Text = "Arka plan efektleri varsayılana döndürüldü";
    }

    private void SaveBackdropFieldsOnly()
    {
        _settingsStore.Update(s =>
        {
            s.BackdropEffectMode = (BackdropModeCombo.SelectedItem as NamedOption)?.Value ?? "BlurDim";
            s.BackdropBlurRadius = Math.Clamp(Math.Round(BackdropBlurSlider.Value), 0, 40);
            s.BackdropDimPercent = Math.Clamp((int)Math.Round(BackdropDimSlider.Value), 0, 80);
            s.PanelOpacity = Math.Clamp(PanelOpacitySlider.Value / 100.0, 0.65, 1.0);
            s.CommandSpaceOpenDurationMs = Math.Clamp((int)Math.Round(CmdOpenMsSlider.Value), 100, 500);
            s.CommandSpaceCloseDurationMs = Math.Clamp((int)Math.Round(CmdCloseMsSlider.Value), 100, 400);
            s.ShadowIntensityPercent = Math.Clamp((int)Math.Round(ShadowIntensitySlider.Value), 0, 100);
            s.BackdropThemeTint = BackdropThemeTintCheck.IsChecked == true;
            s.BackdropMonitorScope = (BackdropScopeCombo.SelectedItem as NamedOption)?.Value ?? "ActiveMonitor";
        });
    }

    private void UpdateSliderLabels()
    {
        if (PanelOpacityValueText is null) return;
        PanelOpacityValueText.Text = $"{(int)Math.Round(PanelOpacitySlider.Value)}%";
        if (BackdropBlurValueText is not null) BackdropBlurValueText.Text = $"{(int)Math.Round(BackdropBlurSlider.Value)}";
        if (BackdropDimValueText is not null) BackdropDimValueText.Text = $"{(int)Math.Round(BackdropDimSlider.Value)}%";
        if (CmdOpenMsValueText is not null) CmdOpenMsValueText.Text = $"{(int)Math.Round(CmdOpenMsSlider.Value)}ms";
        if (CmdCloseMsValueText is not null) CmdCloseMsValueText.Text = $"{(int)Math.Round(CmdCloseMsSlider.Value)}ms";
        if (ShadowIntensityValueText is not null) ShadowIntensityValueText.Text = $"{(int)Math.Round(ShadowIntensitySlider.Value)}%";
        CoreWidthValueText.Text = $"{(int)Math.Round(CoreWidthSlider.Value)}";
        ExpandedWidthValueText.Text = $"{(int)Math.Round(ExpandedWidthSlider.Value)}";
        TopOffsetValueText.Text = $"{(int)Math.Round(TopOffsetSlider.Value)}";
        CoreHoverDelayValueText.Text = $"{(int)Math.Round(CoreHoverDelaySlider.Value)}ms";
        VizBandsValueText.Text = $"{(int)Math.Round(VizBandsSlider.Value)}";
        VolumeStepValueText.Text = $"{(int)Math.Round(VolumeStepSlider.Value)}%";
        NotifDurationValueText.Text = $"{NotifDurationSlider.Value / 1000.0:F1}s";
        PauseIdleValueText.Text = $"{(int)Math.Round(PauseIdleSlider.Value)}s";
        ClipboardMaxItemsText.Text = $"{(int)Math.Round(ClipboardMaxItemsSlider.Value)}";
        ClipboardRetentionText.Text = $"{(int)Math.Round(ClipboardRetentionSlider.Value)}g";
        if (AudioFocusReductionText is not null) AudioFocusReductionText.Text = $"-{(int)Math.Round(AudioFocusReductionSlider.Value)}%";
        if (AudioFocusMinVolText is not null) AudioFocusMinVolText.Text = $"{(int)Math.Round(AudioFocusMinVolSlider.Value)}%";
        if (NotifHubRetentionText is not null) NotifHubRetentionText.Text = $"{(int)Math.Round(NotifHubRetentionSlider.Value)}g";
        if (NotifHubMaxItemsText is not null) NotifHubMaxItemsText.Text = $"{(int)Math.Round(NotifHubMaxItemsSlider.Value)}";
        if (DockIconSizeText is not null) DockIconSizeText.Text = $"{(int)Math.Round(DockIconSizeSlider.Value)}";
        if (PipDefaultOpacityText is not null) PipDefaultOpacityText.Text = $"{(int)Math.Round(PipDefaultOpacitySlider.Value)}%";
        if (ReplayRamCapText is not null) ReplayRamCapText.Text = $"{(int)Math.Round(ReplayRamCapSlider.Value)} MB";
        if (ReplayDiskCapText is not null) ReplayDiskCapText.Text = $"{(int)Math.Round(ReplayDiskCapSlider.Value)} MB";
    }

    private void SettingsSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SettingsSearchPlaceholder.Visibility = string.IsNullOrEmpty(SettingsSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        var matched = FilterSectionsByQuery(SettingsSearchBox.Text);
        if (matched.Count > 0)
        {
            // Auto-select first matching tab if current tab was filtered out
            var currentVisible = _searchIndex.Any(x => x.Button.IsChecked == true && x.Button.Visibility == Visibility.Visible);
            if (!currentVisible) SelectTab(matched[0]);
        }
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PagesHost is null || sender is not RadioButton { Tag: string tag }) return;

        PageGeneral.Visibility = tag == "general" ? Visibility.Visible : Visibility.Collapsed;
        PageAppearance.Visibility = tag == "appearance" ? Visibility.Visible : Visibility.Collapsed;
        PageThemes.Visibility = tag == "themes" ? Visibility.Visible : Visibility.Collapsed;
        PageCore.Visibility = tag == "core" ? Visibility.Visible : Visibility.Collapsed;
        PageMedia.Visibility = tag == "media" ? Visibility.Visible : Visibility.Collapsed;
        PageCommandSpace.Visibility = tag == "command_space" ? Visibility.Visible : Visibility.Collapsed;
        PageShelf.Visibility = tag == "shelf" ? Visibility.Visible : Visibility.Collapsed;
        PageClipboard.Visibility = tag == "clipboard" ? Visibility.Visible : Visibility.Collapsed;
        PageQuickPreview.Visibility = tag == "quick_preview" ? Visibility.Visible : Visibility.Collapsed;
        PageWorkspaces.Visibility = tag == "workspaces" ? Visibility.Visible : Visibility.Collapsed;
        PageMonitors.Visibility = tag == "monitors" ? Visibility.Visible : Visibility.Collapsed;
        PageShortcuts.Visibility = tag == "shortcuts" ? Visibility.Visible : Visibility.Collapsed;
        PagePrivacy.Visibility = tag == "privacy" ? Visibility.Visible : Visibility.Collapsed;
        PagePerformance.Visibility = tag == "performance" ? Visibility.Visible : Visibility.Collapsed;
        PageAdvanced.Visibility = tag == "advanced" ? Visibility.Visible : Visibility.Collapsed;
        PageAbout.Visibility = tag == "about" ? Visibility.Visible : Visibility.Collapsed;

        UpdatePageHeaderTitle();
        if (tag == "themes") ThemeStudio.LoadFromManager();
        if (tag == "monitors") RenderMonitorGeometry();
        if (tag == "performance" || tag == "privacy") RefreshPrivacyAndPerfMetrics();
        if (tag == "about") RefreshAboutDiagnostics();
        if (tag == "performance") CacheStatsText.Text = $"{IconExtractor.CachedCount} / {IconExtractor.MaxCacheEntries}";
        if (tag == "command_space") IndexedCountText.Text = (_appIndexer?.Count ?? 0).ToString();
        if (tag == "shortcuts") ValidateShortcutConflictsLive();
    }

    private void UpdatePageHeaderTitle()
    {
        if (PageTitleText is null) return;
        var loc = LocalizationService.Instance;
        bool tr = loc.IsTurkish;
        if (NavAppearance.IsChecked == true) PageTitleText.Text = loc.Get("nav.appearance");
        else if (NavThemes.IsChecked == true) PageTitleText.Text = tr ? "Temalar · Theme Studio" : "Themes · Theme Studio";
        else if (NavCore.IsChecked == true) PageTitleText.Text = loc.Get("nav.dynamic_core");
        else if (NavMedia.IsChecked == true) PageTitleText.Text = tr ? "Medya ve Görselleştirici" : "Media & Visualizer";
        else if (NavCommandSpace.IsChecked == true) PageTitleText.Text = "Command Space 2.0";
        else if (NavShelf.IsChecked == true) PageTitleText.Text = "IK4RUS Shelf";
        else if (NavClipboard.IsChecked == true) PageTitleText.Text = "IK4RUS Clipboard";
        else if (NavQuickPreview.IsChecked == true) PageTitleText.Text = "IK4RUS Quick Preview";
        else if (NavWorkspaces.IsChecked == true) PageTitleText.Text = "IK4RUS Workspaces";
        else if (NavMonitors.IsChecked == true) PageTitleText.Text = loc.Get("nav.monitors");
        else if (NavShortcuts.IsChecked == true) PageTitleText.Text = loc.Get("nav.shortcuts");
        else if (NavPrivacy.IsChecked == true) PageTitleText.Text = tr ? "Gizlilik" : "Privacy";
        else if (NavPerformance.IsChecked == true) PageTitleText.Text = tr ? "Performans" : "Performance";
        else if (NavAdvanced.IsChecked == true) PageTitleText.Text = loc.Get("nav.advanced");
        else if (NavAbout.IsChecked == true) PageTitleText.Text = loc.Get("nav.about");
        else PageTitleText.Text = loc.Get("nav.general");
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (LanguageCombo.SelectedItem is LanguageOption opt)
        {
            _settingsStore.Update(s => s.Language = opt.Code);
            LocalizationService.Instance.Language = opt.Code;
            SettingsApplied?.Invoke();
        }
    }

    private void PlacementCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) { }

    private void PreviewState_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode }) return;
        PrevResting.Visibility = mode == "resting" ? Visibility.Visible : Visibility.Collapsed;
        PrevHover.Visibility = mode == "hover" ? Visibility.Visible : Visibility.Collapsed;
        PrevNotif.Visibility = mode == "notif" ? Visibility.Visible : Visibility.Collapsed;
        double targetW = mode switch { "hover" => 310, "notif" => 260, _ => 194 };
        double targetH = mode == "resting" ? 36 : 39;
        MotionEngine.AnimateDimension(PreviewCapsule, WidthProperty, targetW, DesignTokens.CoreMorphMs, useSpring: true);
        MotionEngine.AnimateDimension(PreviewCapsule, HeightProperty, targetH, DesignTokens.CoreMorphMs, useSpring: true);
    }

    private void AddCustomCommand_Click(object sender, RoutedEventArgs e)
    {
        string name = (CmdNameBox.Text ?? string.Empty).Trim();
        string target = (CmdTargetBox.Text ?? string.Empty).Trim();
        string args = (CmdArgsBox.Text ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(target))
        {
            SaveNoticeText.Text = LocalizationService.Instance.Get("set.apps.need_fields");
            SaveNoticeText.Foreground = (Brush)FindResource("WarnBrush");
            return;
        }

        _customCommands.Add(new CustomCommandEntry
        {
            Name = name,
            Description = string.IsNullOrEmpty(args) ? target : $"{target} {args}",
            Target = target,
            Arguments = args
        });

        CmdNameBox.Text = string.Empty;
        CmdTargetBox.Text = string.Empty;
        CmdArgsBox.Text = string.Empty;
    }

    private void RemoveCustomCommand_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CustomCommandEntry entry }) _customCommands.Remove(entry);
    }

    private void LoadCoreSlotsCollection(IReadOnlyList<string>? enabledSlots)
    {
        _coreSlots.Clear();
        var catalog = new (string Id, string Label)[]
        {
            ("Clock", "Saat / Clock"),
            ("Media", "Medya / Media"),
            ("Pomodoro", "Pomodoro / Focus"),
            ("Timer", "Zamanlayıcı / Timer"),
            ("Calendar", "Takvim / Calendar"),
            ("Telemetry", "Sistem (CPU/GPU)"),
            ("Mic", "Mikrofon / Mic"),
            ("Transfer", "Aktarım / Transfer")
        };
        var active = enabledSlots is { Count: > 0 } ? enabledSlots : ["Clock", "Media", "Telemetry"];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in active)
        {
            var found = catalog.FirstOrDefault(c => c.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            string resolvedId = string.IsNullOrEmpty(found.Id) ? id : found.Id;
            string resolvedLabel = string.IsNullOrEmpty(found.Label) ? id : found.Label;
            if (seen.Add(resolvedId))
                _coreSlots.Add(new CoreSlotItem { Id = resolvedId, DisplayLabel = resolvedLabel, IsEnabled = true });
        }
        foreach (var c in catalog)
        {
            if (seen.Add(c.Id))
                _coreSlots.Add(new CoreSlotItem { Id = c.Id, DisplayLabel = c.Label, IsEnabled = false });
        }
    }

    private void LoadUserAliasesCollection(IReadOnlyDictionary<string, string>? aliases)
    {
        _userAliases.Clear();
        if (aliases is null) return;
        foreach (var kv in aliases.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            _userAliases.Add(new UserAliasItem { Key = kv.Key, Target = kv.Value });
    }

    private void CoreSlotMoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CoreSlotItem item }) return;
        int idx = _coreSlots.IndexOf(item);
        if (idx > 0) _coreSlots.Move(idx, idx - 1);
    }

    private void CoreSlotMoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CoreSlotItem item }) return;
        int idx = _coreSlots.IndexOf(item);
        if (idx >= 0 && idx < _coreSlots.Count - 1) _coreSlots.Move(idx, idx + 1);
    }

    private void AddUserAlias_Click(object sender, RoutedEventArgs e)
    {
        string key = (AliasKeyBox.Text ?? string.Empty).Trim().ToLowerInvariant();
        string target = (AliasTargetBox.Text ?? string.Empty).Trim();
        if (key.Length < 1 || key.Length > 24 || !key.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_') ||
            string.IsNullOrWhiteSpace(target) || target.IndexOfAny(['|', '&', ';', '`', '$', '\r', '\n']) >= 0)
        {
            SaveNoticeText.Text = "Geçersiz takma ad veya hedef (yalnızca güvenli hedef yolları/URI'ler)";
            SaveNoticeText.Foreground = (Brush)FindResource("WarnBrush");
            return;
        }
        var existing = _userAliases.FirstOrDefault(a => a.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) _userAliases.Remove(existing);
        _userAliases.Add(new UserAliasItem { Key = key, Target = target });
        AliasKeyBox.Text = string.Empty;
        AliasTargetBox.Text = string.Empty;
    }

    private void RemoveUserAlias_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: UserAliasItem item }) _userAliases.Remove(item);
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var conflicts = ValidateShortcutConflictsLive();
        if (conflicts.Count > 0)
        {
            SelectTab("shortcuts");
            SaveNoticeText.Text = "Kaydedilmedi · Kısayol çakışmasını düzeltin";
            SaveNoticeText.Foreground = (Brush)FindResource("ErrorBrush");
            return;
        }

        string lang = (LanguageCombo.SelectedItem as LanguageOption)?.Code ?? "tr";
        string placement = (PlacementCombo.SelectedItem as PlacementOption)?.Value ?? "Primary";

        _settingsStore.Update(s =>
        {
            s.Language = lang;
            s.WebSearchTemplate = string.IsNullOrWhiteSpace(WebTemplateBox.Text)
                ? "https://www.google.com/search?q={query}"
                : WebTemplateBox.Text.Trim();

            s.EnableDwmBackdrop = EnableDwmCheck.IsChecked == true;
            s.ReduceMotion = ReduceMotionCheck.IsChecked == true;
            s.EnableParallax = EnableParallaxCheck.IsChecked == true;
            s.AccentPreset = _selectedAccentPreset;
            s.CustomAccentHex = ThemeEngine.TryParseHexColor(CustomAccentHexBox.Text, out Color customC)
                ? $"#{customC.R:X2}{customC.G:X2}{customC.B:X2}"
                : s.CustomAccentHex;
            s.PanelOpacity = Math.Clamp(PanelOpacitySlider.Value / 100.0, 0.65, 1.0);
            s.BackdropEffectMode = (BackdropModeCombo.SelectedItem as NamedOption)?.Value ?? "BlurDim";
            s.BackdropBlurRadius = Math.Clamp(Math.Round(BackdropBlurSlider.Value), 0, 40);
            s.BackdropDimPercent = Math.Clamp((int)Math.Round(BackdropDimSlider.Value), 0, 80);
            s.CommandSpaceOpenDurationMs = Math.Clamp((int)Math.Round(CmdOpenMsSlider.Value), 100, 500);
            s.CommandSpaceCloseDurationMs = Math.Clamp((int)Math.Round(CmdCloseMsSlider.Value), 100, 400);
            s.ShadowIntensityPercent = Math.Clamp((int)Math.Round(ShadowIntensitySlider.Value), 0, 100);
            s.BackdropThemeTint = BackdropThemeTintCheck.IsChecked == true;
            s.BackdropMonitorScope = (BackdropScopeCombo.SelectedItem as NamedOption)?.Value ?? "ActiveMonitor";
            s.AnimationSpeed = (AnimSpeedCombo.SelectedItem as NamedOption)?.Value ?? "Normal";

            s.AllowHotkeyFallback = AllowFallbackCheck.IsChecked == true;
            if (_legacyHotkeyCombosDirty)
            {
                s.CommandSpaceModifiers = CmdModCombo.SelectedItem as string ?? s.CommandSpaceModifiers;
                s.CommandSpaceKey = CmdKeyCombo.SelectedItem as string ?? s.CommandSpaceKey;
                s.RepositionModifiers = RepoModCombo.SelectedItem as string ?? s.RepositionModifiers;
                s.RepositionKey = RepoKeyCombo.SelectedItem as string ?? s.RepositionKey;
                s.ControlCenterModifiers = CcModCombo.SelectedItem as string ?? s.ControlCenterModifiers;
                s.ControlCenterKey = CcKeyCombo.SelectedItem as string ?? s.ControlCenterKey;
                s.ShelfModifiers = ShelfModCombo.SelectedItem as string ?? s.ShelfModifiers;
                s.ShelfKey = ShelfKeyCombo.SelectedItem as string ?? s.ShelfKey;
                s.ClipboardModifiers = ClipModCombo.SelectedItem as string ?? s.ClipboardModifiers;
                s.ClipboardKey = ClipKeyCombo.SelectedItem as string ?? s.ClipboardKey;
                s.WorkspacesModifiers = WsModCombo.SelectedItem as string ?? s.WorkspacesModifiers;
                s.WorkspacesKey = WsKeyCombo.SelectedItem as string ?? s.WorkspacesKey;
                s.ClearedGlobalShortcutIds?.Remove("global.command_space");
                s.ClearedGlobalShortcutIds?.Remove("global.reposition_core");
                s.ClearedGlobalShortcutIds?.Remove("global.control_center");
                s.ClearedGlobalShortcutIds?.Remove("global.shelf");
                s.ClearedGlobalShortcutIds?.Remove("global.clipboard");
                s.ClearedGlobalShortcutIds?.Remove("global.workspaces");
                _legacyHotkeyCombosDirty = false;
            }

            s.ShowDynamicCore = ShowCoreCheck.IsChecked == true;
            s.DynamicCoreSizePreset = (CoreSizePresetCombo.SelectedItem as NamedOption)?.Value ?? "Normal";
            s.DynamicCoreHorizontalAnchor = (CoreAnchorCombo.SelectedItem as NamedOption)?.Value ?? "TopCenter";
            string fsVal = (FullscreenBehaviorCombo.SelectedItem as NamedOption)?.Value ?? "HideCompletely";
            s.FullscreenBehavior = fsVal;
            s.AutoHideOnFullscreen = !string.Equals(fsVal, "KeepVisible", StringComparison.OrdinalIgnoreCase);
            s.DynamicCorePlacement = placement;
            s.PreferredMonitorDevice = _selectedMonitorDevice;
            s.DynamicCoreTopOffsetDip = Math.Round(TopOffsetSlider.Value);
            s.DynamicCoreHoverDelayMs = (int)Math.Round(CoreHoverDelaySlider.Value);
            s.DynamicCoreAutoHide = CoreAutoHideCheck.IsChecked == true;
            s.DynamicCoreGameMode = CoreGameModeCheck.IsChecked == true;
            s.DynamicCoreMiddleClickPlayPause = CoreMiddleClickPlayCheck.IsChecked == true;
            s.DynamicCoreDisplayMode = (CoreDisplayModeCombo.SelectedItem as NamedOption)?.Value ?? "Classic";
            s.DynamicCoreClockShowSeconds = CoreClockSecondsCheck.IsChecked == true;
            s.DynamicCoreClockShowDate = CoreClockDateCheck.IsChecked == true;
            s.DynamicCoreGamingMoveOtherMonitor = CoreGamingMoveOtherMonCheck.IsChecked == true;
            s.DynamicCoreWheelAction = (CoreWheelActionCombo.SelectedItem as NamedOption)?.Value ?? "Volume";
            s.DynamicCoreMiddleClickAction = (CoreMiddleActionCombo.SelectedItem as NamedOption)?.Value ?? "PlayPauseOrMute";
            s.DynamicCoreDoubleClickAction = (CoreDoubleClickActionCombo.SelectedItem as NamedOption)?.Value ?? "CommandSpace";
            s.DynamicCoreRightClickAction = (CoreRightClickActionCombo.SelectedItem as NamedOption)?.Value ?? "ContextMenu";
            var orderedSlots = _coreSlots.Where(x => x.IsEnabled).Select(x => x.Id).ToList();
            s.DynamicCoreExtendedSlots = orderedSlots.Count > 0 ? orderedSlots : ["Clock", "Media", "Telemetry"];
            s.CommandSpaceCustomAliases = _userAliases.ToDictionary(x => x.Key, x => x.Target, StringComparer.OrdinalIgnoreCase);
            s.VolumeWheelStepPercent = (int)Math.Round(VolumeStepSlider.Value);
            s.NotificationDurationMs = (int)Math.Round(NotifDurationSlider.Value);

            s.MusicCompactWidthDip = Math.Round(CoreWidthSlider.Value);
            s.MusicExpandedWidthDip = Math.Round(ExpandedWidthSlider.Value);
            s.UseAlbumAccentColor = UseAlbumColorCheck.IsChecked == true;
            s.ShowClockInMusicCompact = ShowMusicClockCheck.IsChecked == true;
            s.VisualizerMode = (VisualizerModeCombo.SelectedItem as NamedOption)?.Value ?? "Bars";
            s.VisualizerExpandedBands = (int)Math.Round(VizBandsSlider.Value);
            s.VisualizerCompactBands = Math.Clamp((int)Math.Round(VizBandsSlider.Value / 2.5), 6, 10);
            s.VisualizerExpandedFps = VisualizerFpsCombo.SelectedItem is int fps && fps >= 60 ? 60 : 30;
            s.PauseIdleDelaySeconds = (int)Math.Round(PauseIdleSlider.Value);

            s.EnableAudioFocus = EnableAudioFocusCheck.IsChecked == true;
            s.AudioFocusAutoDuck = AudioFocusAutoDuckCheck.IsChecked == true;
            s.AudioFocusRememberVolumes = AudioFocusRememberCheck.IsChecked == true;
            s.AudioFocusDuckReductionPercent = Math.Clamp((int)Math.Round(AudioFocusReductionSlider.Value), 10, 90);
            s.AudioFocusMinDuckedVolumePercent = Math.Clamp((int)Math.Round(AudioFocusMinVolSlider.Value), 0, 50);
            s.AudioFocusPriorityApps = (AudioFocusPriorityBox.Text ?? string.Empty)
                .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            s.AudioFocusExcludedApps = (AudioFocusExcludedBox.Text ?? string.Empty)
                .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            s.EnableNotificationHub = EnableNotifHubCheck.IsChecked == true;
            s.NotificationHubQuietOnGaming = NotifHubQuietGamingCheck.IsChecked == true;
            s.NotificationHubQuietOnFocus = NotifHubQuietFocusCheck.IsChecked == true;
            s.NotificationHubRetentionDays = Math.Clamp((int)Math.Round(NotifHubRetentionSlider.Value), 1, 90);
            s.NotificationHubMaxItems = Math.Clamp((int)Math.Round(NotifHubMaxItemsSlider.Value), 20, 1000);
            s.EnableWindowsNotificationBridge = EnableWinNotifBridgeCheck.IsChecked == true;

            s.EnableLyricsModule = EnableLyricsModuleCheck.IsChecked == true;
            s.ShowLyricsInDynamicCore = ShowLyricsInCoreCheck.IsChecked == true;
            s.EnableLrclibOnlineLookup = EnableLrclibOnlineCheck.IsChecked == true;

            s.EnableSmartDownloadManager = EnableDownloadsCheck.IsChecked == true;
            s.DownloadsWatchKnownFolder = DownloadsWatchKnownCheck.IsChecked == true;

            s.EnableScreenCaptureStudio = EnableScreenCaptureCheck.IsChecked == true;
            s.CaptureDefaultFormat = (CaptureFormatCombo.SelectedItem as NamedOption)?.Value ?? "Png";
            s.CaptureIncludeCursor = CaptureIncludeCursorCheck.IsChecked == true;

            s.EnableScreenRecorder = EnableScreenRecorderCheck.IsChecked == true;
            s.RecorderPreferHardwareEncode = RecorderHwEncodeCheck.IsChecked == true;
            s.RecorderDefaultFps = int.TryParse((RecorderFpsCombo.SelectedItem as NamedOption)?.Value, out int rfps) ? rfps : 30;
            s.RecorderIncludeSystemAudio = RecorderSysAudioCheck.IsChecked == true;
            s.RecorderIncludeMicrophone = RecorderMicAudioCheck.IsChecked == true;
            s.EnableInstantReplay = EnableInstantReplayCheck.IsChecked == true;
            s.InstantReplayDurationSeconds = int.TryParse((ReplayDurationSettingsCombo.SelectedItem as NamedOption)?.Value, out int rsec) ? rsec : 30;
            s.InstantReplayMaxMemoryMb = Math.Clamp((int)Math.Round(ReplayRamCapSlider.Value), 32, 512);
            s.InstantReplayMaxDiskMb = Math.Clamp((int)Math.Round(ReplayDiskCapSlider.Value), 64, 2048);

            s.EnableShelfModule = EnableShelfCheck.IsChecked == true;
            s.ShelfEdge = (ShelfEdgeCombo.SelectedItem as NamedOption)?.Value ?? "Right";
            s.ShelfSizePreset = (ShelfSizePresetCombo.SelectedItem as NamedOption)?.Value ?? "Normal";
            s.ShelfVerticalAnchor = (ShelfAnchorCombo.SelectedItem as NamedOption)?.Value ?? "Center";
            s.ShelfOpenBehavior = (ShelfOpenBehaviorCombo.SelectedItem as NamedOption)?.Value ?? "EdgeDragAndHotkey";
            s.ShelfAutoShowOnEdgeDrag = ShelfAutoShowCheck.IsChecked == true;
            s.ShelfPersistPinnedShelves = ShelfPersistPinnedCheck.IsChecked == true;
            s.ShelfPersistTemporaryShelves = ShelfPersistTempCheck.IsChecked == true;

            s.EnableClipboardHistory = EnableClipboardCheck.IsChecked == true;
            s.ClipboardPersistEncrypted = ClipboardPersistCheck.IsChecked == true;
            s.ClipboardIncognitoMode = ClipboardIncognitoCheck.IsChecked == true;
            s.ClipboardScreenSecrets = ClipboardScreenSecretsCheck.IsChecked == true;
            s.ClipboardMaxItems = (int)Math.Round(ClipboardMaxItemsSlider.Value);
            s.ClipboardRetentionDays = (int)Math.Round(ClipboardRetentionSlider.Value);
            s.ClipboardExcludedApps = (ClipboardExcludedAppsBox.Text ?? string.Empty)
                .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            s.EnableQuickPreview = EnableQuickPreviewCheck.IsChecked == true;
            s.EnableWorkspacesModule = EnableWorkspacesCheck.IsChecked == true;

            // V2.0 Stage 3 — App Switcher 2.0, Optional Standalone Dock, Universal PiP
            s.EnableAppSwitcher = EnableAppSwitcherCheck.IsChecked == true;
            s.AppSwitcherDefaultGroupMode = (SwitcherGroupModeCombo.SelectedItem as NamedOption)?.Value ?? "Mru";
            s.EnableStandaloneDock = EnableStandaloneDockCheck.IsChecked == true;
            s.DockEdge = (DockEdgeCombo.SelectedItem as NamedOption)?.Value ?? "Bottom";
            s.DockMaterial = (DockMaterialCombo.SelectedItem as NamedOption)?.Value ?? "Glass";
            s.DockIconSizeDip = Math.Clamp((int)Math.Round(DockIconSizeSlider.Value), 32, 64);
            s.DockMagnificationEnabled = DockMagnificationCheck.IsChecked == true;
            s.DockAutoHide = DockAutoHideCheck.IsChecked == true;
            s.DockHideInFullscreen = DockHideFullscreenCheck.IsChecked == true;
            s.DockShowRunningApps = DockShowRunningCheck.IsChecked == true;
            s.EnableUniversalPip = EnableUniversalPipCheck.IsChecked == true;
            s.PipDefaultOpacity = Math.Clamp(PipDefaultOpacitySlider.Value / 100.0, 0.30, 1.0);
            s.PipDefaultLockAspect = PipAspectLockCheck.IsChecked == true;
            s.PipDefaultTopmost = PipTopmostCheck.IsChecked == true;
            s.PipDefaultSnapToEdges = PipSnapEdgesCheck.IsChecked == true;
            s.CustomCommands = _customCommands.ToList();
        });

        LocalizationService.Instance.Language = lang;
        SettingsApplied?.Invoke();
        _shortcutManagerStudioView?.RefreshAll();
        UpdateHotkeyStatusLabels();
        UpdateDwmStatusDisplays(_dwmStatusProvider?.Invoke(), EnableDwmCheck.IsChecked == true);
        RefreshPrivacyAndPerfMetrics();

        SaveNoticeText.Text = LocalizationService.Instance.Get("set.saved");
        SaveNoticeText.Foreground = (Brush)FindResource("AccentBrush");
    }

    private void BtnRefreshPerf_Click(object sender, RoutedEventArgs e) => RefreshPrivacyAndPerfMetrics();

    private void BtnAudioFocusRestoreNow_Click(object sender, RoutedEventArgs e)
    {
        if (_serviceHub is null) return;
        int restored = _serviceHub.AudioFocus.RestoreAllDuckedSessions();
        SaveNoticeText.Text = LocalizationService.Instance.IsTurkish
            ? $"Audio Focus · {restored} oturum geri yüklendi"
            : $"Audio Focus · {restored} session(s) restored";
        SaveNoticeText.Foreground = (Brush)FindResource("AccentBrush");
    }

    private void BtnOpenNotifHubFromSettings_Click(object sender, RoutedEventArgs e)
    {
        OpenNotificationHubRequested?.Invoke();
    }

    private void BtnOpenSwitcherFromSettings_Click(object sender, RoutedEventArgs e)
    {
        OpenAppSwitcherRequested?.Invoke();
    }

    private void BtnOpenCaptureFromSettings_Click(object sender, RoutedEventArgs e)
    {
        OpenCaptureStudioRequested?.Invoke();
    }

    private void BtnOpenRecorderFromSettings_Click(object sender, RoutedEventArgs e)
    {
        OpenRecorderStudioRequested?.Invoke();
    }

    private void BtnOpenDownloadsFromSettings_Click(object sender, RoutedEventArgs e)
    {
        OpenDownloadsRequested?.Invoke();
    }

    private void BtnOpenLyricsFromSettings_Click(object sender, RoutedEventArgs e)
    {
        OpenLyricsOverlayRequested?.Invoke();
    }

    public void RefreshAboutDiagnostics()
    {
        if (AboutBuildText is null) return;
        var activeMon = ActiveMonitorProvider?.Invoke() ?? _monitorService.GetPrimaryMonitor();
        AboutBuildText.Text = $"Build: {AppVersionInfo.BuildNumber}";
        AboutExePathText.Text = $"EXE:   {AppVersionInfo.ExecutablePath}";
        AboutPidUptimeText.Text = $"PID:   {AppVersionInfo.ProcessId}   ·   Çalışma süresi: {AppVersionInfo.FormatUptime(AppVersionInfo.Uptime)}";
        AboutMonitorText.Text = $"Aktif Monitör: {activeMon.FriendlyName} ({activeMon.PixelWidth}×{activeMon.PixelHeight} @ {activeMon.DpiPercent}%)";
        AboutHotkeysDiagText.Text =
            $"Command Space : {_hotkeyService.CommandSpaceStatus.Message}\n" +
            $"Control Center: {_hotkeyService.ControlCenterStatus.Message}\n" +
            $"Core Monitör  : {_hotkeyService.RepositionStatus.Message}\n" +
            $"Shelf         : {_hotkeyService.ShelfStatus.Message}\n" +
            $"Clipboard     : {_hotkeyService.ClipboardStatus.Message}\n" +
            $"Workspaces    : {_hotkeyService.WorkspacesStatus.Message}";
    }

    public string BuildDiagnosticsClipboardText()
    {
        RefreshAboutDiagnostics();
        var activeMon = ActiveMonitorProvider?.Invoke() ?? _monitorService.GetPrimaryMonitor();
        var dwm = _dwmStatusProvider?.Invoke();
        return
            $"=== IK4RUS Desktop Diagnostics ===\n" +
            $"Version       : {AppVersionInfo.DisplayVersion} ({AppVersionInfo.FullVersion})\n" +
            $"Build         : {AppVersionInfo.BuildNumber}\n" +
            $"Executable    : {AppVersionInfo.ExecutablePath}\n" +
            $"PID           : {AppVersionInfo.ProcessId}\n" +
            $"Uptime        : {AppVersionInfo.FormatUptime(AppVersionInfo.Uptime)}\n" +
            $"Active Monitor: {activeMon.FriendlyName} ({activeMon.PixelWidth}x{activeMon.PixelHeight} @ {activeMon.DpiPercent}%, Origin={activeMon.PixelLeft},{activeMon.PixelTop})\n" +
            $"Backdrop      : {dwm?.Summary ?? _settingsStore.Current.BackdropEffectMode}\n" +
            $"Settings Path : {_settingsStore.SettingsPath}\n" +
            $"Hotkeys:\n" +
            $"  Command Space : {_hotkeyService.CommandSpaceStatus.Message}\n" +
            $"  Control Center: {_hotkeyService.ControlCenterStatus.Message}\n" +
            $"  Core Monitor  : {_hotkeyService.RepositionStatus.Message}\n" +
            $"  Shelf         : {_hotkeyService.ShelfStatus.Message}\n" +
            $"  Clipboard     : {_hotkeyService.ClipboardStatus.Message}\n" +
            $"  Workspaces    : {_hotkeyService.WorkspacesStatus.Message}\n";
    }

    private void AboutRefreshDiag_Click(object sender, RoutedEventArgs e) => RefreshAboutDiagnostics();

    private void AboutCopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(BuildDiagnosticsClipboardText());
            SaveNoticeText.Text = "Tanılama bilgileri panoya kopyalandı";
            SaveNoticeText.Foreground = (Brush)FindResource("AccentBrush");
        }
        catch (Exception ex)
        {
            SaveNoticeText.Text = $"Kopyalanamadı: {ex.Message}";
            SaveNoticeText.Foreground = (Brush)FindResource("WarnBrush");
        }
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_settingsStore.DataDirectory);
            Process.Start(new ProcessStartInfo { FileName = _settingsStore.DataDirectory, UseShellExecute = true });
        }
        catch { }
    }

    private void ReindexApps_Click(object sender, RoutedEventArgs e) => ReindexRequested?.Invoke();

    private void ClearRecent_Click(object sender, RoutedEventArgs e)
    {
        _settingsStore.ClearRecentLaunches();
        SaveNoticeText.Text = LocalizationService.Instance.Get("set.saved");
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        IconExtractor.ClearCache();
        CacheStatsText.Text = $"0 / {IconExtractor.MaxCacheEntries}";
    }

    private void ExportSettingsJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "IK4RUS Settings (*.json)|*.json",
            FileName = "ik4rus-settings-backup.json"
        };
        if (dlg.ShowDialog() != true) return;
        File.WriteAllText(dlg.FileName, Settings2Catalog.ExportSettingsJson(_settingsStore.Current));
        SaveNoticeText.Text = LocalizationService.Instance.IsTurkish ? "Ayarlar dışa aktarıldı" : "Settings exported";
    }

    private void ImportSettingsJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "IK4RUS Settings (*.json)|*.json"
        };
        if (dlg.ShowDialog() != true) return;
        var (ok, parsed, msg) = Settings2Catalog.ValidateAndImportSettingsJson(File.ReadAllText(dlg.FileName));
        if (!ok || parsed is null)
        {
            SaveNoticeText.Text = msg;
            return;
        }
        _settingsStore.Update(s =>
        {
            s.Language = parsed.Language;
            s.SelectedThemeId = parsed.SelectedThemeId;
            s.PanelOpacity = parsed.PanelOpacity;
            s.PerformanceProfile = parsed.PerformanceProfile;
            s.DynamicCoreDisplayMode = parsed.DynamicCoreDisplayMode;
            s.CanvasGridStepDip = parsed.CanvasGridStepDip;
        });
        LoadFromCurrentSettings();
        SettingsApplied?.Invoke();
        SaveNoticeText.Text = LocalizationService.Instance.IsTurkish ? "Ayarlar içe aktarıldı" : "Settings imported";
    }

    private void ResetSettingsDefaults_Click(object sender, RoutedEventArgs e)
    {
        var fresh = Settings2Catalog.CreateResetToDefaultsPreservingUserLists(_settingsStore.Current, preserveFavoritesAndCommands: true);
        _settingsStore.Update(s =>
        {
            s.SelectedThemeId = fresh.SelectedThemeId;
            s.PanelOpacity = fresh.PanelOpacity;
            s.PerformanceProfile = fresh.PerformanceProfile;
            s.DynamicCoreDisplayMode = fresh.DynamicCoreDisplayMode;
            s.OledPureBlackMode = false;
            s.UseGradientAccent = false;
            s.ThemeFontFamily = "Inter";
            s.ThemeFontScale = 1.0;
        });
        LoadFromCurrentSettings();
        SettingsApplied?.Invoke();
        SaveNoticeText.Text = LocalizationService.Instance.IsTurkish ? "Varsayılan ayarlara dönüldü" : "Reset to defaults";
    }

    private void LaunchOnboardingWizard_Click(object sender, RoutedEventArgs e)
    {
        if (_serviceHub is null) return;
        var wizard = new FirstRunOnboardingWindow(_settingsStore, _serviceHub, _monitorService.GetMonitors()) { Owner = this };
        wizard.OnboardingFinished += _ =>
        {
            LoadFromCurrentSettings();
            SettingsApplied?.Invoke();
        };
        wizard.ShowDialog();
    }

    private void ApplyWinIntegrations_Click(object sender, RoutedEventArgs e)
    {
        var mgr = new WindowsShellIntegrationManager();
        string exe = AppVersionInfo.ExecutablePath;
        bool autostart = ChkAutostart.IsChecked == true;
        var opts = new ExplorerContextMenuOptions(
            ChkCtxShelf.IsChecked == true,
            ChkCtxPreview.IsChecked == true,
            ChkCtxWallpaper.IsChecked == true,
            ChkCtxTheme.IsChecked == true);
        mgr.SetAutostartEnabled(autostart, exe);
        mgr.ApplyExplorerContextMenus(opts, exe, LocalizationService.Instance.IsTurkish);
        _settingsStore.Update(s =>
        {
            s.StartWithWindows = autostart;
            s.EnableExplorerContextMenuShelf = opts.EnableAddToShelf;
            s.EnableExplorerContextMenuQuickPreview = opts.EnableQuickPreview;
            s.EnableExplorerContextMenuWallpaper = opts.EnableSetWallpaper;
            s.EnableExplorerContextMenuOpenTheme = opts.EnableOpenTheme;
        });
        SaveNoticeText.Text = LocalizationService.Instance.IsTurkish ? "Windows entegrasyonları güncellendi" : "Windows integrations updated";
    }

    private void RevertWinIntegrations_Click(object sender, RoutedEventArgs e)
    {
        var mgr = new WindowsShellIntegrationManager();
        mgr.SetAutostartEnabled(false, string.Empty);
        mgr.RemoveAllExplorerContextMenus();
        ChkAutostart.IsChecked = false;
        ChkCtxShelf.IsChecked = false;
        ChkCtxPreview.IsChecked = false;
        ChkCtxWallpaper.IsChecked = false;
        ChkCtxTheme.IsChecked = false;
        _settingsStore.Update(s =>
        {
            s.StartWithWindows = false;
            s.EnableExplorerContextMenuShelf = false;
            s.EnableExplorerContextMenuQuickPreview = false;
            s.EnableExplorerContextMenuWallpaper = false;
            s.EnableExplorerContextMenuOpenTheme = false;
        });
        SaveNoticeText.Text = LocalizationService.Instance.IsTurkish ? "Tüm HKCU entegrasyonları temizlendi" : "All HKCU integrations reverted";
    }

    public void ShowWorkspaceRestoreStartupPrompt()
    {
        SelectTab("workspaces");
        _v3WorkspaceSuiteView?.ShowStartupRestorePrompt();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_shortcutManagerStudioView?.CancelRecordingIfActive() == true)
            {
                e.Handled = true;
                return;
            }
            e.Handled = true;
            Hide();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Hide();

    private void SyncV3SuiteToSettings()
    {
        if (_serviceHub is null) return;
        _settingsStore.Update(s =>
        {
            s.EnableDesktopLayoutMemory = _serviceHub.DesktopLayoutMemory.IsEnabled;
            s.EnableDesktopSpaces = _serviceHub.DesktopSpaces.IsEnabled;
            s.ActiveDesktopSpaceId = _serviceHub.DesktopSpaces.ActiveSpaceId;
            s.EnableWorkspaceMemory = _serviceHub.WorkspaceMemory.IsEnabled;
            s.WorkspaceMemoryRequireExplicitConfirm = _serviceHub.WorkspaceMemory.RequireExplicitConfirmation;
            s.WorkspaceMemoryAutoPromptStartup = _serviceHub.WorkspaceMemory.AutoPromptOnStartup;
            s.EnableMouseGestures = _serviceHub.MouseGestures.IsEnabled;
            s.EnableQuickWheel = _serviceHub.QuickWheel.IsEnabled;
            s.QuickWheelWedgeCount = _serviceHub.QuickWheel.ResolveProfileForApp(null).WedgeCount;
            s.QuickWheelActivationTrigger = _serviceHub.QuickWheel.GetConfig().ActivationTrigger.ToString();
            s.EnableSmartCorners = _serviceHub.SmartCorners.IsEnabled;
            s.EnableSpotlightCursor = _serviceHub.SpotlightCursor.IsEnabled;
            if (_serviceHub.HasCreatedGamingMode)
            {
                var gmCfg = _serviceHub.GamingMode.GetConfig();
                s.EnableGamingMode = gmCfg.Enabled;
                s.GamingDetectionMode = gmCfg.DetectionMode.ToString();
            }
            if (_serviceHub.HasCreatedAmbientLighting)
            {
                var ambCfg = _serviceHub.AmbientLighting.GetConfig();
                s.EnableAmbientLighting = ambCfg.Enabled;
                s.AmbientLightingTargetMonitor = ambCfg.TargetMonitorDevice;
                s.AmbientLightingScope = ambCfg.Scope.ToString();
                s.AmbientLightingSampleRateHz = ambCfg.SampleRateHz;
            }
            if (_serviceHub.HasCreatedWindowPeek)
            {
                var peekCfg = _serviceHub.WindowPeek.GetConfig();
                s.EnableWindowPeek = peekCfg.Enabled;
                s.WindowPeekModifiers = peekCfg.ShortcutModifiers;
                s.WindowPeekKey = peekCfg.ShortcutKey;
            }
            if (_serviceHub.HasCreatedSmartFolders)
            {
                var sfCfg = _serviceHub.SmartFolders.GetConfig();
                s.EnableSmartFolders = sfCfg.Enabled;
                s.SmartFoldersEnableWatching = sfCfg.EnableEventWatching;
            }
            if (_serviceHub.HasCreatedAutomationStudio)
            {
                s.EnableAutomationStudio = _serviceHub.AutomationStudio.IsEnabled;
            }
            if (_serviceHub.HasCreatedPerformanceOverlay)
            {
                var poCfg = _serviceHub.PerformanceOverlay.GetConfig();
                s.EnablePerformanceOverlay = poCfg.Enabled;
                s.PerformanceOverlayClickThrough = poCfg.ClickThrough;
                s.PerformanceOverlayGamingBehavior = poCfg.GamingModeBehavior.ToString();
            }
        });
        SettingsApplied?.Invoke();
        _shortcutManagerStudioView?.RefreshAll();
    }

    protected override void OnClosed(EventArgs e)
    {
        LocalizationService.Instance.LanguageChanged -= ApplyLocalizedTexts;
        ThemeStudio.DetachStaticHandlers();
        _visualizerStudioView?.Dispose();
        _focusStudioView?.Dispose();
        _smartProfilesView?.Dispose();
        _gamingModeStudioView?.Dispose();
        _wallpaperStudioView?.Dispose();
        _ambientLightingStudioView?.Dispose();
        _v3WorkspaceSuiteView?.Dispose();
        _quickWheelStudioView?.Dispose();
        _windowPeekStudioView?.Dispose();
        _universalPreviewStudioView?.Dispose();
        _smartFoldersStudioView?.Dispose();
        _automationStudioView?.Dispose();
        _performanceOverlayStudioView?.Dispose();
        _shortcutManagerStudioView?.Dispose();
        base.OnClosed(e);
    }
}
