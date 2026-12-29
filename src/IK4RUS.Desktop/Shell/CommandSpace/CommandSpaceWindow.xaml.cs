using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Backdrop;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Shell.CommandSpace;

public partial class CommandSpaceWindow : Window
{
    public const double BasePanelWidth = 760.0;
    public const double ShadowPadHorizontal = 72.0; // 36 left + 36 right
    public const int VisibleFavoriteSlots = 8;

    public static readonly DependencyProperty FavoriteTileWidthProperty = DependencyProperty.Register(
        nameof(FavoriteTileWidth),
        typeof(double),
        typeof(CommandSpaceWindow),
        new PropertyMetadata(86.0));

    public double FavoriteTileWidth
    {
        get => (double)GetValue(FavoriteTileWidthProperty);
        set => SetValue(FavoriteTileWidthProperty, value);
    }

    public static double ComputeResponsiveFavoriteTileWidth(double panelWidthDip, int favoriteCount)
    {
        double innerWidth = Math.Max(320.0, panelWidthDip - 40.0);
        int slots = Math.Clamp(favoriteCount <= 0 ? VisibleFavoriteSlots : Math.Min(favoriteCount, VisibleFavoriteSlots), 1, VisibleFavoriteSlots);
        if (favoriteCount > VisibleFavoriteSlots) slots = VisibleFavoriteSlots;
        double perSlot = innerWidth / slots;
        return Math.Round(Math.Clamp(perSlot - 4.0, 68.0, 86.0), 1);
    }

    private readonly SearchEngine _searchEngine;
    private readonly AppIndexer _appIndexer;
    private readonly SettingsStore _settingsStore;
    private readonly MonitorService _monitorService;
    private readonly ForegroundFocusGuard _focusGuard;
    private readonly List<CommandSpaceBackdrop> _backdrops = [];
    private readonly CommandSpaceViewModel _vm;

    private MonitorInfoModel? _activeMonitor;
    private DwmBackdropStatus _dwmStatus = new(true, Environment.OSVersion.Version.Build, true, 0, 0, 0, 0, 0, false, "Full-Screen Static Gaussian Blur + Dim (zero panel gray-box)");
    private bool _isOpen;
    private bool _suppressDeactivate;
    private bool _isShowingSearch;
    private bool _homeDirty = true;
    private bool _isPositioning;
    private int _lifecycleGeneration;
    private Point _dragStartPoint;
    private LaunchItem? _dragCandidate;
    private string _lastCalcFormatted = string.Empty;

    // Unified synchronized animation state for Panel + Backdrop(s)
    private bool _animating;
    private bool _animClosing;
    private bool _restoreFocusOnClose;
    private int _animGeneration;
    private double _animProgress;      // 0.0 (closed) .. 1.0 (open)
    private double _animStartProgress;
    private double _animTargetProgress;
    private long _animStartTicks;
    private double _animDurationMs = 220.0;

    public event Action? OpenSettingsRequested;
    public event Action<string>? OperationNotificationRequested;

    public bool IsCommandSpaceOpen => _isOpen;
    public DwmBackdropStatus DwmBackdropStatus => _dwmStatus;
    public CommandSpaceViewModel ViewModel => _vm;
    public int CurrentSearchResultCount => _vm.SearchResults.Count;
    public bool IsShowingCalculator => _vm.HasCalculation;
    public bool IsShowingSearch => _vm.IsSearchMode;
    public double CurrentAnimationProgress => _animProgress;
    public string LastBackdropMethodSummary => _backdrops.Count > 0 ? _backdrops[0].LastMethodSummary : "Off";

    public string SearchQuery
    {
        get => SearchBox.Text;
        set => SearchBox.Text = value;
    }

    public CommandSpaceWindow(
        SearchEngine searchEngine,
        AppIndexer appIndexer,
        SettingsStore settingsStore,
        MonitorService monitorService,
        ForegroundFocusGuard focusGuard)
    {
        InitializeComponent();

        _searchEngine = searchEngine;
        _appIndexer = appIndexer;
        _settingsStore = settingsStore;
        _monitorService = monitorService;
        _focusGuard = focusGuard;

        _vm = new CommandSpaceViewModel(searchEngine, settingsStore, Dispatcher);
        _vm.SelectionChanged += OnViewModelSelectionChanged;

        // Primary reusable backdrop window
        _backdrops.Add(CreateBackdropWindow());

        FavoritesList.ItemsSource = _vm.Favorites;
        RecentList.ItemsSource = _vm.Recent;
        QuickAccessList.ItemsSource = _vm.QuickAccess;
        ResultsList.ItemsSource = _vm.SearchResults;

        LocalizationService.Instance.LanguageChanged += OnEnvironmentChanged;
        _settingsStore.SettingsChanged += OnSettingsChanged;
        RefreshLocalizedLabels();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (PresentationSource.FromVisual(this) is HwndSource hs && hs.CompositionTarget is not null)
            {
                hs.CompositionTarget.BackgroundColor = Colors.Transparent;
            }
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: false);
        };

        SizeChanged += (_, _) =>
        {
            if (_isOpen && !_isPositioning && _activeMonitor is not null)
            {
                PositionOnMonitor(_activeMonitor);
            }
        };

        ApplyVisualAppearanceFromSettings();
    }

    private CommandSpaceBackdrop CreateBackdropWindow()
    {
        var bd = new CommandSpaceBackdrop();
        bd.DismissRequested += () => CloseOverlay(restoreFocus: true);
        return bd;
    }

    private BackdropConfig BuildCurrentBackdropConfig()
    {
        var s = _settingsStore.Current;
        return new BackdropConfig(
            Mode: BackdropConfig.ParseMode(s.BackdropEffectMode),
            BlurRadius: s.BackdropBlurRadius,
            DimPercent: s.BackdropDimPercent,
            ThemeTint: s.BackdropThemeTint,
            OpenDurationMs: s.CommandSpaceOpenDurationMs,
            CloseDurationMs: s.CommandSpaceCloseDurationMs,
            MonitorScope: s.BackdropMonitorScope);
    }

    private void OnSettingsChanged()
    {
        _homeDirty = true;
        ApplyVisualAppearanceFromSettings();
    }

    private void OnEnvironmentChanged()
    {
        _homeDirty = true;
        RefreshLocalizedLabels();
    }

    public void RefreshLocalizedLabels()
    {
        var loc = LocalizationService.Instance;
        PlaceholderText.Text = loc.Get("cmd.placeholder");
        FavoritesCaption.Text = loc.Get("cmd.favorites");
        FavoritesEmptyText.Text = loc.Get("cmd.fav.empty");
        FavPrevBtn.ToolTip = loc.Get("cmd.fav.prev_page");
        FavNextBtn.ToolTip = loc.Get("cmd.fav.next_page");
        RecentCaption.Text = loc.Get("cmd.recent");
        CalcCopyHintText.Text = loc.Get("cmd.calc.copy_hint");
        NoResultsText.Text = loc.Get("cmd.no_results");
    }

    public void ApplyVisualAppearanceFromSettings()
    {
        var s = _settingsStore.Current;
        ApplyPanelOpacity(s.PanelOpacity);
        ApplyShadowIntensity(s.ShadowIntensityPercent);
        RefreshDwmBackdrop();
    }

    public void RefreshDwmBackdrop()
    {
        var cfg = BuildCurrentBackdropConfig();
        string summary = cfg.Mode switch
        {
            BackdropEffectMode.Off => "Backdrop Off (panel only, zero gray-box)",
            BackdropEffectMode.Dim => $"Full-Screen Dim ({cfg.DimPercent}%)",
            BackdropEffectMode.Blur => $"Full-Screen Static Gaussian Blur (r={cfg.BlurRadius:F0}, transient RAM)",
            BackdropEffectMode.BlurDim => $"Full-Screen Static Gaussian Blur (r={cfg.BlurRadius:F0}) + Dim ({cfg.DimPercent}%)",
            BackdropEffectMode.Acrylic => ScreenBackdropBlurEngine.IsLiveAcrylicSupported
                ? "Full-Screen Windows 11 DWM Acrylic (live)"
                : "Acrylic unsupported -> Dim fallback",
            _ => "Full-Screen Blur + Dim"
        };
        _dwmStatus = new DwmBackdropStatus(
            Requested: cfg.Mode != BackdropEffectMode.Off,
            OsBuild: Environment.OSVersion.Version.Build,
            IsLayeredWindow: true,
            DarkModeHResult: 0,
            CornerPreferenceHResult: 0,
            ExtendFrameHResult: 0,
            BackdropSetHResult: 0,
            BackdropReadbackValue: cfg.Mode == BackdropEffectMode.Acrylic ? 3 : 0,
            ApiAcceptedRealBlur: cfg.Mode is BackdropEffectMode.Blur or BackdropEffectMode.BlurDim || (cfg.Mode == BackdropEffectMode.Acrylic && ScreenBackdropBlurEngine.IsLiveAcrylicSupported),
            Summary: summary);
    }

    public void ApplyPanelOpacity(double opacity)
    {
        PanelSurfacePlate.Opacity = Math.Clamp(opacity, 0.65, 1.0);
    }

    public void ApplyShadowIntensity(int percent)
    {
        double clamped = Math.Clamp(percent, 0, 100) / 100.0;
        PanelShadowHost.Opacity = clamped;
    }

    public void UpdateShortcutCue(string label)
    {
        ShortcutCueText.Text = string.IsNullOrWhiteSpace(label) ? "Esc" : label;
    }

    public void ToggleOverlay()
    {
        if (_isOpen)
            CloseOverlay(restoreFocus: true);
        else
            OpenOverlay();
    }

    public void OpenOverlay(BitmapSource? controlledTestBackdropOverride = null)
    {
        int gen = ++_lifecycleGeneration;
        _suppressDeactivate = true;
        _isOpen = true;

        bool wasFullyHidden = !IsVisible || _animProgress <= 0.01;
        if (wasFullyHidden)
        {
            _focusGuard.CapturePreviousForeground();
        }

        var monitor = _monitorService.GetCursorMonitor();
        _activeMonitor = monitor;
        var backdropCfg = BuildCurrentBackdropConfig();

        if (!string.IsNullOrEmpty(SearchBox.Text))
        {
            SearchBox.Text = string.Empty;
        }
        if (_homeDirty)
        {
            _vm.RefreshHome(loadIconsSync: false);
            _homeDirty = false;
        }
        else
        {
            _vm.SelectDefaultHomeItem();
        }
        SyncHomeEmptyStates();
        ShowHomeView(animate: false);
        ApplyVisualAppearanceFromSettings();

        // 1. Prepare backdrop(s) BEFORE showing either window (captures monitor cleanly while overlay is hidden)
        IReadOnlyList<MonitorInfoModel> targetMonitors =
            string.Equals(backdropCfg.MonitorScope, "AllMonitors", StringComparison.OrdinalIgnoreCase)
                ? _monitorService.GetMonitors()
                : [monitor];

        EnsureBackdropPoolCount(targetMonitors.Count);

        for (int i = 0; i < _backdrops.Count; i++)
        {
            if (i < targetMonitors.Count && backdropCfg.Mode != BackdropEffectMode.Off)
            {
                _backdrops[i].PrepareAndShow(targetMonitors[i], backdropCfg, controlledTestBackdropOverride);
                if (wasFullyHidden) _backdrops[i].SetAnimationProgress(0.0);
            }
            else
            {
                _backdrops[i].HideAndRelease();
            }
        }

        // 2. Measure and pre-position Command Space BEFORE Show() so frame 0 has ZERO flash / ZERO gray box / ZERO jump
        if (wasFullyHidden)
        {
            _animProgress = 0.0;
            ApplySynchronizedVisualState(0.0, isClosing: false);
        }

        PositionOnMonitor(monitor);

        if (!IsVisible)
        {
            Show();
        }

        // Re-apply physical pixel bounds & guarantee Command Space sits strictly ABOVE backdrop in Z-order
        PositionOnMonitor(monitor);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.BringToTopmost(hwnd, activate: true);
            NativeMethods.SetForegroundWindow(hwnd);
        }
        Activate();
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);

        // 3. Start ONE unified synchronized open animation for both backdrop(s) and panel
        double openMs = MotionEngine.IsReducedMotionActive
            ? Math.Min(65.0, backdropCfg.OpenDurationMs)
            : Math.Clamp(backdropCfg.OpenDurationMs * Math.Clamp(MotionEngine.AnimationSpeedScale, 0.4, 2.0), 80.0, 600.0);

        StartUnifiedTimeline(targetProgress: 1.0, durationMs: openMs, isClosing: false, restoreFocusOnClose: false, generation: gen);

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_lifecycleGeneration != gen || !_isOpen) return;
            _suppressDeactivate = false;
            SearchBox.Focus();
        });
    }

    public void CloseOverlay(bool restoreFocus)
    {
        if (!_isOpen && !IsVisible) return;

        int gen = ++_lifecycleGeneration;
        _isOpen = false;
        _vm.CancelPending();
        MotionEngine.AnimateParallax(ParallaxTransform, 0, 0);

        var cfg = BuildCurrentBackdropConfig();
        double closeMs = MotionEngine.IsReducedMotionActive
            ? Math.Min(55.0, cfg.CloseDurationMs)
            : Math.Clamp(cfg.CloseDurationMs * Math.Clamp(MotionEngine.AnimationSpeedScale, 0.4, 2.0), 60.0, 500.0);

        StartUnifiedTimeline(targetProgress: 0.0, durationMs: closeMs, isClosing: true, restoreFocusOnClose: restoreFocus, generation: gen);
    }

    private void EnsureBackdropPoolCount(int count)
    {
        int needed = Math.Max(1, count);
        while (_backdrops.Count < needed)
            _backdrops.Add(CreateBackdropWindow());
        while (_backdrops.Count > needed)
        {
            var extra = _backdrops[^1];
            _backdrops.RemoveAt(_backdrops.Count - 1);
            extra.HideAndRelease();
            extra.Close();
        }
    }

    private void StartUnifiedTimeline(double targetProgress, double durationMs, bool isClosing, bool restoreFocusOnClose, int generation)
    {
        _animStartProgress = _animProgress;
        _animTargetProgress = targetProgress;
        _animClosing = isClosing;
        _restoreFocusOnClose = restoreFocusOnClose;
        _animGeneration = generation;

        // Scale remaining duration proportionally when reversing mid-flight so speed stays physically consistent
        double travel = Math.Abs(_animTargetProgress - _animStartProgress);
        _animDurationMs = Math.Max(16.0, durationMs * Math.Max(0.25, travel));
        _animStartTicks = Stopwatch.GetTimestamp();

        if (!_animating)
        {
            _animating = true;
            CompositionTarget.Rendering += OnUnifiedAnimationTick;
        }
    }

    private void StopUnifiedTimeline()
    {
        if (_animating)
        {
            _animating = false;
            CompositionTarget.Rendering -= OnUnifiedAnimationTick;
        }
    }

    private void OnUnifiedAnimationTick(object? sender, EventArgs e)
    {
        double elapsedMs = (Stopwatch.GetTimestamp() - _animStartTicks) * 1000.0 / Stopwatch.Frequency;
        double t = Math.Clamp(elapsedMs / _animDurationMs, 0.0, 1.0);
        // EaseOutCubic: 1 - (1 - t)^3
        double eased = 1.0 - Math.Pow(1.0 - t, 3.0);
        double progress = _animStartProgress + (_animTargetProgress - _animStartProgress) * eased;

        _animProgress = progress;
        ApplySynchronizedVisualState(progress, _animClosing);

        if (t >= 1.0)
        {
            StopUnifiedTimeline();
            _animProgress = _animTargetProgress;
            ApplySynchronizedVisualState(_animTargetProgress, _animClosing);

            // Guard against rapid reopen races: old close completion must NEVER hide a newly reopened overlay!
            if (_animClosing && _animTargetProgress <= 0.001 && _lifecycleGeneration == _animGeneration && !_isOpen)
            {
                Hide();
                foreach (var bd in _backdrops) bd.HideAndRelease();
                if (_vm.SearchResults.Count > 0) _vm.SearchResults.Clear();
                if (_restoreFocusOnClose)
                {
                    _focusGuard.RestorePreviousForeground();
                }
            }
        }
    }

    /// <summary>
    /// Applies synchronized open/close kinematics to BOTH Command Space panel AND backdrop(s):
    /// - Open:  Scale 0.975 -> 1.0, TranslateY 10 -> 0 DIP, Opacity 0 -> 1
    /// - Close: Scale 1.0 -> 0.985, TranslateY 0 -> 6 DIP,  Opacity 1 -> 0
    /// Reduced motion skips scale/translate and performs a crisp opacity fade only.
    /// </summary>
    public void ApplySynchronizedVisualState(double progress01, bool isClosing)
    {
        double p = Math.Clamp(progress01, 0.0, 1.0);
        PanelContainer.Opacity = p;

        if (MotionEngine.IsReducedMotionActive)
        {
            PanelScaleTransform.ScaleX = 1.0;
            PanelScaleTransform.ScaleY = 1.0;
            PanelTranslateTransform.Y = 0.0;
        }
        else if (!isClosing)
        {
            double scale = 0.975 + 0.025 * p;
            double ty = 10.0 * (1.0 - p);
            PanelScaleTransform.ScaleX = scale;
            PanelScaleTransform.ScaleY = scale;
            PanelTranslateTransform.Y = ty;
        }
        else
        {
            double scale = 0.985 + 0.015 * p;
            double ty = 6.0 * (1.0 - p);
            PanelScaleTransform.ScaleX = scale;
            PanelScaleTransform.ScaleY = scale;
            PanelTranslateTransform.Y = ty;
        }

        foreach (var bd in _backdrops)
        {
            if (bd.IsVisible)
            {
                bd.SetAnimationProgress(p);
            }
        }
    }

    /// <summary>
    /// Deterministic offscreen setup for RenderTargetBitmap visual captures (never touches user's desktop).
    /// </summary>
    public void PrepareForCapture(MonitorInfoModel monitor, string query, bool selectFirst = true)
    {
        StopUnifiedTimeline();
        _suppressDeactivate = true;
        _activeMonitor = monitor;
        PanelSurfacePlate.Opacity = Math.Clamp(_settingsStore.Current.PanelOpacity, 0.65, 1.0);
        PanelShadowHost.Opacity = Math.Clamp(_settingsStore.Current.ShadowIntensityPercent, 0, 100) / 100.0;
        PanelRoot.Width = BasePanelWidth;
        Width = BasePanelWidth + ShadowPadHorizontal;

        _vm.RefreshHome(loadIconsSync: true);
        SyncHomeEmptyStates();

        SearchBox.Text = query;
        PlaceholderText.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;

        if (string.IsNullOrWhiteSpace(query))
        {
            ShowHomeView(animate: false);
        }
        else
        {
            _vm.ApplyQueryAsync(query, loadIconsSync: true).GetAwaiter().GetResult();
            ApplySearchVisualState(animate: false);
        }

        if (!selectFirst)
        {
            foreach (var i in _vm.Favorites) i.IsSelected = false;
            foreach (var i in _vm.Recent) i.IsSelected = false;
            foreach (var i in _vm.SearchResults) i.IsSelected = false;
        }

        _animProgress = 1.0;
        ApplySynchronizedVisualState(1.0, isClosing: false);
        ParallaxTransform.X = 0;
        ParallaxTransform.Y = 0;
    }

    public void Cleanup()
    {
        StopUnifiedTimeline();
        LocalizationService.Instance.LanguageChanged -= OnEnvironmentChanged;
        _settingsStore.SettingsChanged -= OnSettingsChanged;
        _vm.SelectionChanged -= OnViewModelSelectionChanged;
        _vm.CancelPending();
        foreach (var bd in _backdrops)
        {
            bd.HideAndRelease();
            bd.Close();
        }
        _backdrops.Clear();
    }

    private void PositionOnMonitor(MonitorInfoModel monitor)
    {
        if (_isPositioning) return;
        _isPositioning = true;
        try
        {
            double targetPanelWidth = Math.Min(BasePanelWidth, Math.Max(460.0, monitor.WorkDipWidth - 40.0));
            if (Math.Abs(PanelRoot.Width - targetPanelWidth) > 0.5)
                PanelRoot.Width = targetPanelWidth;

            double targetWindowWidth = targetPanelWidth + ShadowPadHorizontal;
            if (Math.Abs(Width - targetWindowWidth) > 0.5)
                Width = targetWindowWidth;

            UpdateFavoritesLayoutMetrics(targetPanelWidth);

            UpdateLayout();
            double dipHeight = ActualHeight > 0 ? ActualHeight : (DesiredSize.Height > 0 ? DesiredSize.Height : 420.0);

            int pxWidth = (int)Math.Round(targetWindowWidth * monitor.ScaleX);
            int pxHeight = (int)Math.Round(Math.Max(160, dipHeight) * monitor.ScaleY);
            int pxLeft = monitor.WorkLeft + (monitor.WorkWidth - pxWidth) / 2;
            double topRatio = monitor.IsPortrait ? 0.14 : 0.15;
            int pxTop = monitor.WorkTop + Math.Max((int)Math.Round(40 * monitor.ScaleY), (int)Math.Round(monitor.WorkHeight * topRatio));

            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.MoveWindowPhysicalPixels(hwnd, pxLeft, pxTop, pxWidth, pxHeight, resize: false, activate: false);
            }
            else
            {
                Left = Math.Round(monitor.WorkDipLeft + (monitor.WorkDipWidth - targetWindowWidth) / 2.0);
                Top = Math.Round(monitor.WorkDipTop + Math.Max(40.0, monitor.WorkDipHeight * topRatio));
            }
        }
        finally
        {
            _isPositioning = false;
        }
    }

    private void SyncHomeEmptyStates()
    {
        FavoritesEmptyText.Visibility = _vm.Favorites.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentBlock.Visibility = _vm.Recent.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        UpdateFavoritesLayoutMetrics(PanelRoot.Width > 100 ? PanelRoot.Width : BasePanelWidth);
    }

    private void UpdateFavoritesLayoutMetrics(double panelWidthDip)
    {
        int favCount = _vm.Favorites.Count;
        FavoriteTileWidth = ComputeResponsiveFavoriteTileWidth(panelWidthDip, favCount);
        FavoritesList.Tag = FavoriteTileWidth;
        bool overflow = favCount > VisibleFavoriteSlots;
        FavoritesList.HorizontalAlignment = overflow ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        FavoritesPagerPanel.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        if (!overflow)
        {
            FavoritesScrollViewer.ScrollToHorizontalOffset(0);
        }
        UpdateFavoritesPageIndicator();
    }

    private void UpdateFavoritesPageIndicator()
    {
        int favCount = _vm.Favorites.Count;
        if (favCount <= VisibleFavoriteSlots)
        {
            FavoritesPagerPanel.Visibility = Visibility.Collapsed;
            return;
        }

        double stride = FavoriteTileWidth + 4.0;
        double pageWidth = Math.Max(stride, FavoritesScrollViewer.ViewportWidth > 10 ? FavoritesScrollViewer.ViewportWidth : stride * VisibleFavoriteSlots);
        int totalPages = Math.Max(2, (int)Math.Ceiling((favCount * stride) / pageWidth));
        int currentPage = Math.Clamp((int)Math.Round(FavoritesScrollViewer.HorizontalOffset / pageWidth) + 1, 1, totalPages);
        FavoritesPageLabel.Text = $"{currentPage}/{totalPages}";
        FavPrevBtn.IsEnabled = FavoritesScrollViewer.HorizontalOffset > 2.0;
        FavNextBtn.IsEnabled = FavoritesScrollViewer.ScrollableWidth <= 0 || FavoritesScrollViewer.HorizontalOffset < FavoritesScrollViewer.ScrollableWidth - 2.0;
    }

    private void FavoritesPrevPage_Click(object sender, RoutedEventArgs e)
    {
        double step = Math.Max(FavoriteTileWidth + 4.0, FavoritesScrollViewer.ViewportWidth > 10 ? FavoritesScrollViewer.ViewportWidth : (FavoriteTileWidth + 4.0) * 4);
        FavoritesScrollViewer.ScrollToHorizontalOffset(Math.Max(0, FavoritesScrollViewer.HorizontalOffset - step));
        UpdateFavoritesPageIndicator();
    }

    private void FavoritesNextPage_Click(object sender, RoutedEventArgs e)
    {
        double step = Math.Max(FavoriteTileWidth + 4.0, FavoritesScrollViewer.ViewportWidth > 10 ? FavoritesScrollViewer.ViewportWidth : (FavoriteTileWidth + 4.0) * 4);
        FavoritesScrollViewer.ScrollToHorizontalOffset(Math.Min(FavoritesScrollViewer.ScrollableWidth, FavoritesScrollViewer.HorizontalOffset + step));
        UpdateFavoritesPageIndicator();
    }

    private void FavoritesScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (FavoritesScrollViewer.ScrollableWidth <= 1) return;
        e.Handled = true;
        double delta = e.Delta > 0 ? -(FavoriteTileWidth + 4.0) * 2 : (FavoriteTileWidth + 4.0) * 2;
        double next = Math.Clamp(FavoritesScrollViewer.HorizontalOffset + delta, 0, FavoritesScrollViewer.ScrollableWidth);
        FavoritesScrollViewer.ScrollToHorizontalOffset(next);
        UpdateFavoritesPageIndicator();
    }

    private void FavoritesScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        UpdateFavoritesPageIndicator();
    }

    private async void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string text = SearchBox.Text ?? string.Empty;
        PlaceholderText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Visible : Visibility.Collapsed;

        bool applied = await _vm.ApplyQueryAsync(text, loadIconsSync: false);
        if (!applied) return;

        if (!_vm.IsSearchMode)
        {
            SyncHomeEmptyStates();
            ShowHomeView(animate: true);
        }
        else
        {
            ApplySearchVisualState(animate: true);
        }
    }

    private void ShowHomeView(bool animate)
    {
        bool switching = _isShowingSearch;
        _isShowingSearch = false;
        HomeSection.Visibility = Visibility.Visible;
        CalculatorSection.Visibility = Visibility.Collapsed;
        SearchResultsSection.Visibility = Visibility.Collapsed;
        _lastCalcFormatted = string.Empty;

        if (animate && switching)
        {
            MotionEngine.AnimateContentReveal(HomeSection, fromY: 6.0, durationMs: DesignTokens.ContentMs);
        }
    }

    private void ApplySearchVisualState(bool animate)
    {
        bool switching = !_isShowingSearch;
        _isShowingSearch = true;
        HomeSection.Visibility = Visibility.Collapsed;

        if (_vm.HasCalculation && _vm.ActiveCalculation is { } calc)
        {
            SearchResultsSection.Visibility = Visibility.Collapsed;
            CalculatorSection.Visibility = Visibility.Visible;
            CalcExpressionText.Text = LocalizationService.Instance.IsTurkish ? "Sonuç" : "Result";

            bool valueChanged = _lastCalcFormatted != calc.FormattedValue;
            _lastCalcFormatted = calc.FormattedValue;
            CalcMatrixDisplay.Text = calc.FormattedValue;

            if (animate && (switching || valueChanged))
            {
                MotionEngine.AnimateContentReveal(CalcReadoutStack, fromY: 4.0, durationMs: 165);
            }
            return;
        }

        CalculatorSection.Visibility = Visibility.Collapsed;
        SearchResultsSection.Visibility = Visibility.Visible;
        ResultsList.Tag = _vm.AppliedQuery;
        NoResultsText.Visibility = _vm.SearchResults.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _lastCalcFormatted = string.Empty;

        if (animate && switching)
        {
            MotionEngine.AnimateContentReveal(SearchResultsSection, fromY: 6.0, durationMs: DesignTokens.ContentMs);
        }
    }

    private void OnViewModelSelectionChanged(LaunchItem? selected)
    {
        if (selected is null) return;

        if (!_vm.IsSearchMode && _vm.ActiveZone == CommandSpaceZone.Favorites)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (FavoritesList.ItemContainerGenerator.ContainerFromItem(selected) is FrameworkElement favContainer)
                    favContainer.BringIntoView();
            });
            return;
        }

        if (!_vm.IsSearchMode || _vm.HasCalculation) return;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (ResultsList.ItemContainerGenerator.ContainerFromItem(selected) is FrameworkElement container)
                container.BringIntoView();
        });
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(SearchBox.Text))
                SearchBox.Text = string.Empty;
            else
                CloseOverlay(restoreFocus: true);
            return;
        }

        if (e.Key == Key.Down) { e.Handled = true; _vm.MoveSelection(deltaY: 1); return; }
        if (e.Key == Key.Up) { e.Handled = true; _vm.MoveSelection(deltaY: -1); return; }
        if (!_vm.IsSearchMode && e.Key == Key.Right) { e.Handled = true; _vm.MoveSelection(deltaY: 0, deltaX: 1); return; }
        if (!_vm.IsSearchMode && e.Key == Key.Left) { e.Handled = true; _vm.MoveSelection(deltaY: 0, deltaX: -1); return; }

        if (e.Key == Key.Tab)
        {
            e.Handled = true;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            _vm.MoveSelection(deltaY: shift ? -1 : 1);
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            string currentText = SearchBox.Text ?? string.Empty;

            if (_vm.IsQueryStale(currentText))
            {
                bool ready = await _vm.EnsureLatestQueryAppliedAsync(currentText);
                if (!ready || !_isOpen) return;

                if (!_vm.IsSearchMode)
                {
                    SyncHomeEmptyStates();
                    ShowHomeView(animate: false);
                }
                else
                {
                    ApplySearchVisualState(animate: false);
                }
            }

            if (_vm.HasCalculation && _vm.ActiveCalculation is { } calc)
            {
                CopyCalculationResult(calc);
                return;
            }

            if (_vm.SelectedItem is { } selected)
            {
                ExecuteItem(selected);
            }
            return;
        }

        if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.command_space.favorite", e.Key, e.SystemKey, Keyboard.Modifiers, _settingsStore.Current))
        {
            e.Handled = true;
            if (_vm.SelectedItem is { } selected && selected.CanPin)
            {
                var (_, notif) = _vm.ToggleFavorite(selected);
                SyncHomeEmptyStates();
                if (!string.IsNullOrEmpty(notif))
                    OperationNotificationRequested?.Invoke(notif);
            }
            return;
        }

        if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.command_space.copy_path", e.Key, e.SystemKey, Keyboard.Modifiers, _settingsStore.Current))
        {
            if (_vm.SelectedItem is { } selected)
            {
                e.Handled = true;
                ExecuteContextCopyPath(selected);
            }
            return;
        }

        if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.command_space.open_folder", e.Key, e.SystemKey, Keyboard.Modifiers, _settingsStore.Current))
        {
            if (_vm.SelectedItem is { } selected)
            {
                e.Handled = true;
                ExecuteContextOpenLocation(selected);
            }
        }
    }

    private void CopyCalculationResult(CalculationResult calc)
    {
        try
        {
            string rawCopy = calc.FormattedValue.Replace(",", string.Empty);
            System.Windows.Clipboard.SetText(rawCopy);
            string notif = LocalizationService.Instance.Format("notif.copied", calc.FormattedValue);
            CloseOverlay(restoreFocus: true);
            OperationNotificationRequested?.Invoke(notif);
        }
        catch { }
    }

    private void ExecuteItem(LaunchItem item)
    {
        var (ok, msg) = _searchEngine.Execute(item, () => OpenSettingsRequested?.Invoke());
        if (ok)
        {
            CloseOverlay(restoreFocus: item.Kind == LaunchItemKind.Calculator);
            if (item.Kind == LaunchItemKind.Calculator && !string.IsNullOrEmpty(msg))
            {
                OperationNotificationRequested?.Invoke(LocalizationService.Instance.Format("notif.copied", msg));
            }
            else if (item.Target.StartsWith("ik4rus://", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(msg))
            {
                OperationNotificationRequested?.Invoke(msg);
            }
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (_suppressDeactivate || !_isOpen) return;
        CloseOverlay(restoreFocus: false);
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isOpen || !_settingsStore.Current.EnableParallax || MotionEngine.IsReducedMotionActive)
            return;

        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        Point p = e.GetPosition(this);
        double nx = (p.X / ActualWidth) * 2.0 - 1.0;
        double ny = (p.Y / ActualHeight) * 2.0 - 1.0;

        double tx = Math.Clamp(nx * DesignTokens.ParallaxMaxDip, -DesignTokens.ParallaxMaxDip, DesignTokens.ParallaxMaxDip);
        double ty = Math.Clamp(ny * (DesignTokens.ParallaxMaxDip * 0.75), -DesignTokens.ParallaxMaxDip, DesignTokens.ParallaxMaxDip);
        MotionEngine.AnimateParallax(ParallaxTransform, tx, ty);
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        MotionEngine.AnimateParallax(ParallaxTransform, 0, 0);
    }

    private void FavoriteTile_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LaunchItem item }) return;
        int hoveredIdx = _vm.Favorites.IndexOf(item);
        ApplyDockReaction(hoveredIdx);
    }

    private void FavoriteTile_MouseLeave(object sender, MouseEventArgs e)
    {
        ApplyDockReaction(-1);
    }

    private void ApplyDockReaction(int hoveredIndex)
    {
        for (int i = 0; i < FavoritesList.Items.Count; i++)
        {
            if (FavoritesList.ItemContainerGenerator.ContainerFromIndex(i) is not ContentPresenter cp) continue;
            if (VisualTreeHelper.GetChildrenCount(cp) == 0) continue;
            if (VisualTreeHelper.GetChild(cp, 0) is not UIElement tile) continue;

            if (hoveredIndex < 0)
                MotionEngine.AnimateTileHover(tile, 1.0, 0.0, DesignTokens.HoverMs);
            else if (i == hoveredIndex)
                MotionEngine.AnimateTileHover(tile, 1.07, -2.5, DesignTokens.HoverMs);
            else if (Math.Abs(i - hoveredIndex) == 1)
                MotionEngine.AnimateTileHover(tile, 1.025, -1.0, DesignTokens.HoverMs);
            else
                MotionEngine.AnimateTileHover(tile, 1.0, 0.0, DesignTokens.HoverMs);
        }
    }

    private void FavoriteTile_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(this);
        _dragCandidate = sender is FrameworkElement { DataContext: LaunchItem item } ? item : null;
    }

    private void FavoriteTile_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is null) return;

        Point pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartPoint.X) > 10 || Math.Abs(pos.Y - _dragStartPoint.Y) > 10)
        {
            var dragged = _dragCandidate;
            _dragCandidate = null;
            _suppressDeactivate = true;
            try
            {
                DragDrop.DoDragDrop((DependencyObject)sender, new DataObject("IK4RUS_FAV_ID", dragged.Id), DragDropEffects.Move);
            }
            finally
            {
                _suppressDeactivate = false;
            }
        }
    }

    private void FavoriteTile_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent("IK4RUS_FAV_ID") ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void FavoriteTile_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent("IK4RUS_FAV_ID")) return;
        string? draggedId = e.Data.GetData("IK4RUS_FAV_ID") as string;
        if (string.IsNullOrEmpty(draggedId)) return;

        if (sender is FrameworkElement { DataContext: LaunchItem target })
        {
            if (_vm.ReorderFavorite(draggedId, target.Id))
            {
                OperationNotificationRequested?.Invoke(LocalizationService.Instance.Get("notif.reordered"));
            }
        }
        e.Handled = true;
    }

    private void FavoriteTile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragCandidate = null;
        if (sender is FrameworkElement { DataContext: LaunchItem item })
            ExecuteItem(item);
    }

    private void FavoriteMenuOpen_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi) mi.Header = LocalizationService.Instance.Get("cmd.fav.open");
    }

    private void FavoriteMenuRemove_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi) mi.Header = LocalizationService.Instance.Get("cmd.fav.remove");
    }

    private void FavoriteContextOpen_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: LaunchItem item }) ExecuteItem(item);
    }

    private void FavoriteContextRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: LaunchItem item })
        {
            string notif = _vm.RemoveFavorite(item);
            SyncHomeEmptyStates();
            if (!string.IsNullOrEmpty(notif))
                OperationNotificationRequested?.Invoke(notif);
        }
    }

    private void ItemRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LaunchItem item })
            ExecuteItem(item);
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: LaunchItem item })
        {
            var (_, notif) = _vm.ToggleFavorite(item);
            SyncHomeEmptyStates();
            if (!string.IsNullOrEmpty(notif))
                OperationNotificationRequested?.Invoke(notif);
        }
    }

    public static bool CanOpenContainingLocation(LaunchItem? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Target)) return false;
        try
        {
            return System.IO.File.Exists(item.Target) || System.IO.Directory.Exists(item.Target);
        }
        catch { return false; }
    }

    public static string ResolveCopyableText(LaunchItem item) =>
        !string.IsNullOrWhiteSpace(item.CopyValue) ? item.CopyValue
        : !string.IsNullOrWhiteSpace(item.Target) ? item.Target
        : item.Title;

    public bool ExecuteContextCopyPath(LaunchItem item)
    {
        string text = ResolveCopyableText(item);
        if (string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            System.Windows.Clipboard.SetText(text);
            OperationNotificationRequested?.Invoke(LocalizationService.Instance.Format("notif.copied", text));
            return true;
        }
        catch { return false; }
    }

    public bool ExecuteContextOpenLocation(LaunchItem item)
    {
        if (!SearchEngine.TryOpenContainingLocation(item)) return false;
        CloseOverlay(restoreFocus: false);
        return true;
    }

    public bool ExecuteContextProperties(LaunchItem item)
    {
        if (!SearchEngine.TryShowFileProperties(item)) return false;
        CloseOverlay(restoreFocus: false);
        return true;
    }

    public bool ExecuteContextCreateShortcut(LaunchItem item, string? explicitDestinationLnkPath = null)
    {
        if (!CanOpenContainingLocation(item)) return false;
        string? dest = explicitDestinationLnkPath;
        if (string.IsNullOrWhiteSpace(dest))
        {
            bool tr = LocalizationService.Instance.IsTurkish;
            string safeBase = string.Concat((item.Title ?? "shortcut").Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = tr ? "Kısayol Oluştur (.lnk)" : "Create Shortcut (.lnk)",
                Filter = "Windows Shortcut (*.lnk)|*.lnk",
                FileName = $"{safeBase}.lnk"
            };
            _suppressDeactivate = true;
            try
            {
                if (dlg.ShowDialog() != true) return false;
                dest = dlg.FileName;
            }
            finally { _suppressDeactivate = false; }
        }

        bool ok = ShortcutResolver.TryCreateShortcut(item.Target, dest!, item.Arguments, item.WorkingDirectory, item.Title);
        if (ok)
        {
            OperationNotificationRequested?.Invoke(LocalizationService.Instance.IsTurkish
                ? $"Kısayol oluşturuldu · {System.IO.Path.GetFileName(dest)}"
                : $"Shortcut created · {System.IO.Path.GetFileName(dest)}");
        }
        return ok;
    }

    private void ResultContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu cm) return;
        var item = cm.DataContext as LaunchItem;
        bool tr = LocalizationService.Instance.IsTurkish;
        foreach (var child in cm.Items.OfType<MenuItem>())
        {
            string tag = child.Tag as string ?? string.Empty;
            switch (tag)
            {
                case "open":
                    child.Header = tr ? "Aç" : "Open";
                    break;
                case "location":
                    child.Header = tr ? "Bulunduğu Klasörü Aç" : "Open Containing Folder";
                    bool hasLoc = CanOpenContainingLocation(item);
                    child.IsEnabled = hasLoc;
                    child.Visibility = hasLoc ? Visibility.Visible : Visibility.Collapsed;
                    break;
                case "copy":
                    child.Header = tr ? "Yolu / Değeri Kopyala" : "Copy Path / Value";
                    child.IsEnabled = item is not null && !string.IsNullOrWhiteSpace(ResolveCopyableText(item));
                    break;
                case "properties":
                    child.Header = tr ? "Özellikler" : "Properties";
                    bool hasProp = CanOpenContainingLocation(item);
                    child.IsEnabled = hasProp;
                    child.Visibility = hasProp ? Visibility.Visible : Visibility.Collapsed;
                    break;
                case "shortcut":
                    child.Header = tr ? "Kısayol Oluştur (.lnk)..." : "Create Shortcut (.lnk)...";
                    bool canShortcut = CanOpenContainingLocation(item);
                    child.IsEnabled = canShortcut;
                    child.Visibility = canShortcut ? Visibility.Visible : Visibility.Collapsed;
                    break;
                case "pin":
                    bool pinned = item is not null && _settingsStore.IsFavorite(item.Id);
                    child.Header = pinned
                        ? (tr ? "Favorilerden Kaldır" : "Unpin from Favorites")
                        : (tr ? "Favorilere Sabitle" : "Pin to Favorites");
                    child.Visibility = item is { CanPin: true } ? Visibility.Visible : Visibility.Collapsed;
                    break;
            }
        }
    }

    private void ResultContextOpen_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: LaunchItem item }) ExecuteItem(item);
    }

    private void ResultContextOpenLocation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: LaunchItem item }) ExecuteContextOpenLocation(item);
    }

    private void ResultContextCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: LaunchItem item }) ExecuteContextCopyPath(item);
    }

    private void ResultContextProperties_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: LaunchItem item }) ExecuteContextProperties(item);
    }

    private void ResultContextCreateShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: LaunchItem item }) ExecuteContextCreateShortcut(item);
    }

    private void ResultContextTogglePin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: LaunchItem item } && item.CanPin)
        {
            var (_, notif) = _vm.ToggleFavorite(item);
            SyncHomeEmptyStates();
            if (!string.IsNullOrEmpty(notif))
                OperationNotificationRequested?.Invoke(notif);
        }
    }
}
