using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Wallpaper;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Wallpaper;

/// <summary>
/// Interactive Wallpaper Studio UI hosted inside Settings (Section 12).
/// Supports Static, Video, Animated GIF, Slideshow, Time-of-Day, per-monitor selection,
/// Fill/Fit/Stretch/Center, FPS cap, audio mute (default ON), subtle parallax, Wallpaper Sync,
/// explicit live opt-in gate, controlled in-app preview, and instant Windows Native restore.
/// </summary>
public sealed class WallpaperStudioView : UserControl, IDisposable
{
    private readonly Ik4rusServiceHub _hub;
    private readonly ComboBox _monitorCombo;
    private readonly ComboBox _kindCombo;
    private readonly ComboBox _fitCombo;
    private readonly ComboBox _fpsCombo;
    private readonly TextBox _sourcePathBox;
    private readonly TextBox _morningBox;
    private readonly TextBox _afternoonBox;
    private readonly TextBox _eveningBox;
    private readonly TextBox _nightBox;
    private readonly StackPanel _timeOfDayPanel;
    private readonly StackPanel _dynamicPanel;
    private readonly ComboBox _dynamicSceneCombo;
    private readonly CheckBox _dynamicWeatherCacheCheck;
    private readonly ComboBox _dynamicWeatherCityCombo;
    private readonly CheckBox _dynamicInteractiveCheck;
    private readonly CheckBox _dynamicReducedMotionCheck;
    private readonly Button _btnDynamicPauseToggle;
    private readonly TextBlock _dynamicWeatherStatusText;
    private readonly CheckBox _audioMutedCheck;
    private readonly CheckBox _parallaxCheck;
    private readonly CheckBox _wallpaperSyncCheck;
    private readonly CheckBox _explicitOptInCheck;
    private readonly Slider _slideshowSecSlider;
    private readonly CheckBox _slideshowShuffleCheck;
    private readonly TextBox _presetNameBox;
    private readonly ComboBox _presetProfileCombo;
    private readonly Button _btnSavePreset;
    private readonly Button _btnApplyPreset;
    private readonly Button _btnDeletePreset;
    private readonly ListBox _presetsList;
    private readonly TextBlock _presetsHdr;
    private readonly TextBlock _titleTb;
    private readonly TextBlock _statusText;
    private readonly TextBlock _pauseBadgeText;
    private readonly Button _btnPreview;
    private readonly Button _btnApply;
    private readonly Button _btnRestore;
    private readonly WallpaperRenderSurface _previewSurface;

    private IReadOnlyList<MonitorInfoModel> _monitors = [];

    public event Action<MonitorWallpaperConfig>? WallpaperApplied;

    public WallpaperRenderSurface PreviewSurface => _previewSurface;
    public string StatusMessage => _statusText.Text;
    public bool LastStatusIsError { get; private set; }
    public string RestoreButtonLabel => _btnRestore.Content as string ?? string.Empty;

    public WallpaperStudioView(Ik4rusServiceHub hub)
    {
        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "FontSizeBody");
        _hub = hub;
        var root = new StackPanel();

        var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleTb = new TextBlock
        {
            Text = "Wallpaper Studio · Monitör Bazlı & Canlı Duvar Kâğıdı",
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold
        };
        _titleTb.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
        header.Children.Add(_titleTb);
        _pauseBadgeText = new TextBlock
        {
            Text = hub.WallpaperStudio.IsPaused ? "DURAKLATILDI (Tam Ekran/Oyun)" : "Hazır · Windows Duvar Kâğıdı Korunur",
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        _pauseBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        Grid.SetColumn(_pauseBadgeText, 1);
        header.Children.Add(_pauseBadgeText);
        root.Children.Add(header);

        // Controlled in-app live preview stage (bounded decode width prevents 4K full-res RAM retention in 96px preview)
        _previewSurface = new WallpaperRenderSurface(hub.Weather, () => hub.Performance.CurrentPolicy.MaxVisualizerFps) { Height = 96, MaxDecodeWidth = 480 };
        var previewHost = new Border
        {
            Height = 98,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Margin = new Thickness(0, 0, 0, 10),
            Child = _previewSurface
        };
        previewHost.SetResourceReference(Border.BackgroundProperty, "ElevatedSurfaceBrush");
        previewHost.SetResourceReference(Border.BorderBrushProperty, "BorderBrushToken");
        root.Children.Add(previewHost);

        // Monitor + Kind row
        var row1 = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _monitorCombo = new ComboBox { Width = 180, Margin = new Thickness(0, 0, 8, 4) };
        _monitorCombo.SelectionChanged += (_, _) => LoadSelectedMonitorConfig();
        _kindCombo = new ComboBox
        {
            Width = 150,
            Margin = new Thickness(0, 0, 8, 4),
            ItemsSource = new[]
            {
                WallpaperKind.WindowsNative,
                WallpaperKind.StaticImage,
                WallpaperKind.Video,
                WallpaperKind.AnimatedGif,
                WallpaperKind.Slideshow,
                WallpaperKind.TimeOfDay,
                WallpaperKind.DynamicProcedural
            }
        };
        _kindCombo.SelectionChanged += (_, _) => UpdateKindVisibility();
        _fitCombo = new ComboBox { Width = 96, Margin = new Thickness(0, 0, 8, 4), ItemsSource = new[] { "Fill", "Fit", "Stretch", "Center" }, SelectedIndex = 0 };
        _fpsCombo = new ComboBox { Width = 72, Margin = new Thickness(0, 0, 0, 4), ItemsSource = new[] { 10, 15, 24, 30, 60 }, SelectedItem = 24 };
        row1.Children.Add(_monitorCombo);
        row1.Children.Add(_kindCombo);
        row1.Children.Add(_fitCombo);
        row1.Children.Add(_fpsCombo);
        root.Children.Add(row1);

        // Source path input
        _sourcePathBox = new TextBox
        {
            Margin = new Thickness(0, 0, 0, 6),
            ToolTip = "Yerel görsel / GIF / video dosyası veya Slideshow klasör yolu"
        };
        root.Children.Add(_sourcePathBox);

        // Time-of-day slots (visible when Kind == TimeOfDay)
        _timeOfDayPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 6) };
        _morningBox = new TextBox { Margin = new Thickness(0, 0, 0, 4), ToolTip = "Sabah (06:00-12:00)" };
        _afternoonBox = new TextBox { Margin = new Thickness(0, 0, 0, 4), ToolTip = "Öğle (12:00-18:00)" };
        _eveningBox = new TextBox { Margin = new Thickness(0, 0, 0, 4), ToolTip = "Akşam (18:00-22:00)" };
        _nightBox = new TextBox { Margin = new Thickness(0, 0, 0, 4), ToolTip = "Gece (22:00-06:00)" };
        _timeOfDayPanel.Children.Add(_morningBox);
        _timeOfDayPanel.Children.Add(_afternoonBox);
        _timeOfDayPanel.Children.Add(_eveningBox);
        _timeOfDayPanel.Children.Add(_nightBox);
        root.Children.Add(_timeOfDayPanel);

        // V3.0 Dynamic Procedural Wallpaper panel (visible when Kind == DynamicProcedural)
        _dynamicPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 6) };
        var dynRow1 = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _dynamicSceneCombo = new ComboBox
        {
            Width = 152,
            Margin = new Thickness(0, 0, 8, 4),
            ItemsSource = DynamicWallpaperEngine.AvailableSceneIds,
            SelectedIndex = 0
        };
        _dynamicWeatherCityCombo = new ComboBox
        {
            Width = 128,
            Margin = new Thickness(0, 0, 8, 4),
            ItemsSource = WeatherService.BuiltInCityCatalog.Select(c => c.Name).ToList(),
            SelectedItem = "İstanbul"
        };
        _btnDynamicPauseToggle = new Button { Content = "Önizlemeyi Duraklat", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 0, 4) };
        _btnDynamicPauseToggle.Click += (_, _) =>
        {
            _previewSurface.SetPaused(!_previewSurface.IsPaused);
            ApplyLocalizedTexts();
        };
        dynRow1.Children.Add(_dynamicSceneCombo);
        dynRow1.Children.Add(_dynamicWeatherCityCombo);
        dynRow1.Children.Add(_btnDynamicPauseToggle);
        _dynamicPanel.Children.Add(dynRow1);

        var dynRow2 = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _dynamicWeatherCacheCheck = new CheckBox { Content = "Önbellek hava durumu uyumlu (ek ağ yok)", IsChecked = true, Margin = new Thickness(0, 0, 12, 4) };
        _dynamicWeatherCacheCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _dynamicInteractiveCheck = new CheckBox { Content = "İmleç etkileşimi", IsChecked = true, Margin = new Thickness(0, 0, 12, 4) };
        _dynamicInteractiveCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _dynamicReducedMotionCheck = new CheckBox { Content = "Azaltılmış hareket (statik kare)", IsChecked = false, Margin = new Thickness(0, 0, 0, 4) };
        _dynamicReducedMotionCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        dynRow2.Children.Add(_dynamicWeatherCacheCheck);
        dynRow2.Children.Add(_dynamicInteractiveCheck);
        dynRow2.Children.Add(_dynamicReducedMotionCheck);
        _dynamicPanel.Children.Add(dynRow2);

        _dynamicWeatherStatusText = new TextBlock { FontSize = 10.5, TextWrapping = TextWrapping.Wrap };
        _dynamicWeatherStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        _dynamicPanel.Children.Add(_dynamicWeatherStatusText);
        root.Children.Add(_dynamicPanel);

        // Options row
        var opts = new WrapPanel { Margin = new Thickness(0, 2, 0, 6) };
        _audioMutedCheck = new CheckBox { Content = "Ses kapalı (varsayılan)", IsChecked = true, Margin = new Thickness(0, 0, 12, 4) };
        _audioMutedCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _parallaxCheck = new CheckBox { Content = "Hafif paralaks", IsChecked = false, Margin = new Thickness(0, 0, 12, 4) };
        _parallaxCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _wallpaperSyncCheck = new CheckBox { Content = "Wallpaper Sync", IsChecked = false, Margin = new Thickness(0, 0, 12, 4) };
        _wallpaperSyncCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _slideshowShuffleCheck = new CheckBox { Content = "Karıştır", IsChecked = false, Margin = new Thickness(0, 0, 12, 4) };
        _slideshowShuffleCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _slideshowSecSlider = new Slider { Minimum = 5, Maximum = 300, Value = 60, Width = 96, VerticalAlignment = VerticalAlignment.Center };
        opts.Children.Add(_audioMutedCheck);
        opts.Children.Add(_parallaxCheck);
        opts.Children.Add(_wallpaperSyncCheck);
        opts.Children.Add(_slideshowShuffleCheck);
        opts.Children.Add(_slideshowSecSlider);
        root.Children.Add(opts);

        // Explicit opt-in gate (default OFF)
        _explicitOptInCheck = new CheckBox
        {
            Content = "Canlı / özel duvar kâğıdı katmanını etkinleştir (açık onay — mevcut Windows duvar kâğıdı korunur)",
            IsChecked = false,
            Margin = new Thickness(0, 2, 0, 8)
        };
        _explicitOptInCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryAccentBrush");
        root.Children.Add(_explicitOptInCheck);

        // Action buttons
        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _btnPreview = new Button { Content = "Önizle (Uygulama İçi)", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 4) };
        _btnPreview.Click += (_, _) => PreviewInAppOnly();
        _btnApply = new Button { Content = "Monitöre Uygula", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 4) };
        _btnApply.Click += (_, _) => ApplyCurrentSelection();
        _btnRestore = new Button { Content = "Windows Varsayılanına Dön", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 0, 4) };
        _btnRestore.Click += (_, _) => RestoreSelectedMonitorNative();
        actions.Children.Add(_btnPreview);
        actions.Children.Add(_btnApply);
        actions.Children.Add(_btnRestore);
        root.Children.Add(actions);

        _statusText = new TextBlock
        {
            Text = "Mevcut Windows duvar kâğıdı korunuyor.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap
        };
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_statusText);

        // Local Saved Presets & Profile Binding Gallery
        _presetsHdr = new TextBlock
        {
            Text = "YEREL GALERİ & PROFİL BAĞLAMA",
            FontSize = 10,
            Margin = new Thickness(0, 10, 0, 4)
        };
        _presetsHdr.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _presetsHdr.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_presetsHdr);

        var presetRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _presetNameBox = new TextBox { Width = 132, Margin = new Thickness(0, 0, 6, 4), ToolTip = "Preset adı / Preset name" };
        _presetProfileCombo = new ComboBox
        {
            Width = 118,
            Margin = new Thickness(0, 0, 6, 4),
            ItemsSource = new[] { "" }.Concat(hub.Profiles.GetAllProfiles().Select(p => p.Id)).ToList(),
            SelectedIndex = 0,
            ToolTip = "Bağlı profil / Linked profile"
        };
        _btnSavePreset = new Button { Content = "Preset Kaydet", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 4, 4) };
        _btnSavePreset.Click += (_, _) => SaveCurrentAsPreset();
        _btnApplyPreset = new Button { Content = "Yükle", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 4, 4) };
        _btnApplyPreset.Click += (_, _) => LoadSelectedPresetIntoEditor();
        _btnDeletePreset = new Button { Content = "Sil", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 0, 4) };
        _btnDeletePreset.Click += (_, _) => DeleteSelectedPreset();
        presetRow.Children.Add(_presetNameBox);
        presetRow.Children.Add(_presetProfileCombo);
        presetRow.Children.Add(_btnSavePreset);
        presetRow.Children.Add(_btnApplyPreset);
        presetRow.Children.Add(_btnDeletePreset);
        root.Children.Add(presetRow);

        _presetsList = new ListBox { MaxHeight = 76, DisplayMemberPath = nameof(WallpaperPresetDefinition.Name), Margin = new Thickness(0, 0, 0, 4) };
        root.Children.Add(_presetsList);

        Shell.DesktopCanvas.WidgetUiFactory.ApplyStudioControlStyles(root, primaryAccentButton: _btnApply);
        Content = root;

        _hub.WallpaperStudio.PauseStateChanged += OnPauseChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        IsVisibleChanged += OnIsVisibleChanged;
        ApplyLocalizedTexts();
        RefreshMonitors();
        RefreshPresetsList();
    }

    public int SavedPresetCount => _presetsList.Items.Count;

    public WallpaperPresetDefinition SaveCurrentAsPreset(string? overrideName = null, string? overrideProfileId = null)
    {
        var cfg = BuildCurrentConfig();
        string name = !string.IsNullOrWhiteSpace(overrideName) ? overrideName.Trim()
            : (!string.IsNullOrWhiteSpace(_presetNameBox.Text) ? _presetNameBox.Text.Trim() : $"Preset {DateTime.Now:HH:mm:ss}");
        string? prof = overrideProfileId ?? (_presetProfileCombo.SelectedItem as string);
        if (string.IsNullOrWhiteSpace(prof)) prof = null;

        var saved = _hub.WallpaperStudio.SavePreset(new WallpaperPresetDefinition
        {
            Name = name,
            BoundProfileId = prof,
            Kind = cfg.Kind,
            SourcePath = cfg.SourcePath,
            FitMode = cfg.FitMode,
            MaxFps = cfg.MaxFps,
            AudioMuted = cfg.AudioMuted,
            EnableSubtleParallax = cfg.EnableSubtleParallax,
            EnableWallpaperSync = cfg.EnableWallpaperSync,
            SlideshowIntervalSeconds = cfg.SlideshowIntervalSeconds,
            SlideshowShuffle = cfg.SlideshowShuffle,
            TimeOfDayPaths = new Dictionary<string, string>(cfg.TimeOfDayPaths, StringComparer.OrdinalIgnoreCase)
        });
        RefreshPresetsList();
        SetStatus(LocalizationService.Instance.IsTurkish ? $"Preset kaydedildi: {saved.Name}" : $"Preset saved: {saved.Name}", isError: false);
        return saved;
    }

    private void LoadSelectedPresetIntoEditor()
    {
        if (_presetsList.SelectedItem is not WallpaperPresetDefinition p) return;
        _kindCombo.SelectedItem = p.Kind;
        _sourcePathBox.Text = p.SourcePath;
        _fitCombo.SelectedItem = p.FitMode;
        _fpsCombo.SelectedItem = p.MaxFps is 15 or 30 or 60 ? p.MaxFps : 30;
        _audioMutedCheck.IsChecked = p.AudioMuted;
        _parallaxCheck.IsChecked = p.EnableSubtleParallax;
        _wallpaperSyncCheck.IsChecked = p.EnableWallpaperSync;
        _slideshowSecSlider.Value = Math.Clamp(p.SlideshowIntervalSeconds, 5, 300);
        _slideshowShuffleCheck.IsChecked = p.SlideshowShuffle;
        _presetNameBox.Text = p.Name;
        _presetProfileCombo.SelectedItem = p.BoundProfileId ?? "";
        UpdateKindVisibility();
    }

    private void DeleteSelectedPreset()
    {
        if (_presetsList.SelectedItem is not WallpaperPresetDefinition p) return;
        if (_hub.WallpaperStudio.DeletePreset(p.Id))
            RefreshPresetsList();
    }

    private void RefreshPresetsList()
    {
        _presetsList.ItemsSource = _hub.WallpaperStudio.GetPresets();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _previewSurface.SetPaused(!IsVisible || _hub.WallpaperStudio.IsPaused);
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(ApplyLocalizedTexts);

    public void ApplyLocalizedTexts()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _titleTb.Text = tr
            ? "Wallpaper Studio · Monitör Bazlı & Canlı Duvar Kâğıdı"
            : "Wallpaper Studio · Per-Monitor & Live Wallpaper";
        _pauseBadgeText.Text = _hub.WallpaperStudio.IsPaused
            ? (tr ? "DURAKLATILDI (Tam Ekran / Oyun)" : "PAUSED (Fullscreen / Gaming)")
            : (tr ? "Hazır · Windows Duvar Kâğıdı Korunur" : "Ready · Windows Wallpaper Preserved");
        _sourcePathBox.ToolTip = tr
            ? "Yerel görsel / GIF / video dosyası veya Slideshow klasör yolu"
            : "Local image / GIF / video file or Slideshow folder path";
        _morningBox.ToolTip = tr ? "Sabah (06:00-12:00)" : "Morning (06:00-12:00)";
        _afternoonBox.ToolTip = tr ? "Öğle (12:00-18:00)" : "Afternoon (12:00-18:00)";
        _eveningBox.ToolTip = tr ? "Akşam (18:00-22:00)" : "Evening (18:00-22:00)";
        _nightBox.ToolTip = tr ? "Gece (22:00-06:00)" : "Night (22:00-06:00)";
        _audioMutedCheck.Content = tr ? "Ses kapalı (varsayılan)" : "Audio muted (default)";
        _parallaxCheck.Content = tr ? "Hafif paralaks" : "Subtle parallax";
        _wallpaperSyncCheck.Content = "Wallpaper Sync";
        _slideshowShuffleCheck.Content = tr ? "Karıştır" : "Shuffle";
        _explicitOptInCheck.Content = tr
            ? "Canlı / özel duvar kâğıdı katmanını etkinleştir (açık onay — mevcut Windows duvar kâğıdı korunur)"
            : "Enable live / custom wallpaper layer (explicit opt-in — existing Windows wallpaper stays preserved)";
        _btnPreview.Content = tr ? "Önizle (Uygulama İçi)" : "Preview (In-App)";
        _btnApply.Content = tr ? "Monitöre Uygula" : "Apply to Monitor";
        _btnRestore.Content = tr ? "Windows Varsayılanına Dön" : "Restore Windows Default";

        _dynamicSceneCombo.ToolTip = tr ? "Dinamik prosedürel sahne" : "Dynamic procedural scene";
        _dynamicWeatherCityCombo.ToolTip = tr ? "Önbellek hava durumu şehri (ek web servisi kullanmaz)" : "Cached weather city (no extra web service)";
        _dynamicWeatherCacheCheck.Content = tr ? "Önbellek hava durumu uyumlu (ek ağ yok)" : "Cached weather aware (no extra network)";
        _dynamicInteractiveCheck.Content = tr ? "İmleç etkileşimi" : "Pointer interactive";
        _dynamicReducedMotionCheck.Content = tr ? "Azaltılmış hareket (statik kare)" : "Reduced motion (static frame)";
        _btnDynamicPauseToggle.Content = _previewSurface.IsPaused
            ? (tr ? "Önizlemeyi Sürdür" : "Resume Preview")
            : (tr ? "Önizlemeyi Duraklat" : "Pause Preview");
        string city = _dynamicWeatherCityCombo.SelectedItem as string ?? "İstanbul";
        var cachedWx = _hub.Weather.GetCached(city);
        _dynamicWeatherStatusText.Text = cachedWx is not null
            ? (tr ? $"Yerel önbellek hava durumu aktif: {cachedWx.CityName} · {cachedWx.TemperatureC:F0}°C (kod {cachedWx.WeatherCode})"
                  : $"Local cached weather active: {cachedWx.CityName} · {cachedWx.TemperatureC:F0}°C (code {cachedWx.WeatherCode})")
            : (tr ? "Yerel önbellekte hava durumu yok — yalnızca saat bazlı gökyüzü ve prosedürel katman kullanılır."
                  : "No local weather cache — using time-of-day sky and procedural layer only.");

        AutomationProperties.SetName(_dynamicSceneCombo, (string)_dynamicSceneCombo.ToolTip);
        AutomationProperties.SetName(_dynamicWeatherCityCombo, (string)_dynamicWeatherCityCombo.ToolTip);

        AutomationProperties.SetName(_monitorCombo, tr ? "Hedef monitör" : "Target monitor");
        AutomationProperties.SetName(_kindCombo, tr ? "Duvar kâğıdı türü" : "Wallpaper type");
        AutomationProperties.SetName(_fitCombo, tr ? "Sığdırma modu" : "Fit mode");
        AutomationProperties.SetName(_fpsCombo, tr ? "Maksimum FPS" : "Maximum FPS");
        AutomationProperties.SetName(_sourcePathBox, (string)_sourcePathBox.ToolTip);
        AutomationProperties.SetName(_audioMutedCheck, (string)_audioMutedCheck.Content);
        AutomationProperties.SetName(_parallaxCheck, (string)_parallaxCheck.Content);
        AutomationProperties.SetName(_wallpaperSyncCheck, "Wallpaper Sync");
        AutomationProperties.SetName(_slideshowShuffleCheck, (string)_slideshowShuffleCheck.Content);
        AutomationProperties.SetName(_slideshowSecSlider, tr ? "Slayt süresi (saniye)" : "Slideshow interval (seconds)");
        AutomationProperties.SetName(_explicitOptInCheck, (string)_explicitOptInCheck.Content);
        AutomationProperties.SetName(_btnPreview, (string)_btnPreview.Content);
        AutomationProperties.SetName(_btnApply, (string)_btnApply.Content);
        AutomationProperties.SetName(_btnRestore, (string)_btnRestore.Content);
    }

    private void SetStatus(string message, bool isError)
    {
        LastStatusIsError = isError;
        _statusText.Text = message;
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        AutomationProperties.SetName(_statusText, message);
    }

    public void RefreshMonitors()
    {
        _monitors = _hub.MonitorService.GetMonitors();
        _monitorCombo.ItemsSource = _monitors.Select(m => m.DeviceName).ToList();
        if (_monitors.Count > 0 && _monitorCombo.SelectedIndex < 0)
            _monitorCombo.SelectedIndex = 0;
        LoadSelectedMonitorConfig();
    }

    public MonitorWallpaperConfig BuildCurrentConfig()
    {
        string dev = _monitorCombo.SelectedItem as string ?? (_monitors.FirstOrDefault()?.DeviceName ?? @"\\.\DISPLAY1");
        var kind = _kindCombo.SelectedItem is WallpaperKind k ? k : WallpaperKind.WindowsNative;
        var cfg = new MonitorWallpaperConfig
        {
            MonitorDevice = dev,
            Kind = kind,
            SourcePath = (_sourcePathBox.Text ?? string.Empty).Trim(),
            FitMode = _fitCombo.SelectedItem as string ?? "Fill",
            MaxFps = _fpsCombo.SelectedItem is int fps ? fps : 30,
            AudioMuted = _audioMutedCheck.IsChecked != false,
            EnableSubtleParallax = _parallaxCheck.IsChecked == true,
            EnableWallpaperSync = _wallpaperSyncCheck.IsChecked == true,
            UserExplicitlyEnabledLive = _explicitOptInCheck.IsChecked == true,
            SlideshowIntervalSeconds = (int)Math.Round(_slideshowSecSlider.Value),
            SlideshowShuffle = _slideshowShuffleCheck.IsChecked == true,
            DynamicSceneId = _dynamicSceneCombo.SelectedItem as string ?? "AuroraFlow",
            DynamicUseWeatherCache = _dynamicWeatherCacheCheck.IsChecked == true,
            DynamicWeatherCity = _dynamicWeatherCityCombo.SelectedItem as string ?? "İstanbul",
            DynamicPointerInteractive = _dynamicInteractiveCheck.IsChecked == true,
            DynamicReducedMotionStatic = _dynamicReducedMotionCheck.IsChecked == true
        };
        if (!string.IsNullOrWhiteSpace(_morningBox.Text)) cfg.TimeOfDayPaths["Morning"] = _morningBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(_afternoonBox.Text)) cfg.TimeOfDayPaths["Afternoon"] = _afternoonBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(_eveningBox.Text)) cfg.TimeOfDayPaths["Evening"] = _eveningBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(_nightBox.Text)) cfg.TimeOfDayPaths["Night"] = _nightBox.Text.Trim();
        return cfg;
    }

    public void SetInputs(
        string monitorDevice,
        WallpaperKind kind,
        string sourcePath,
        string fitMode = "Fill",
        int maxFps = 30,
        bool audioMuted = true,
        bool subtleParallax = false,
        bool wallpaperSync = false,
        bool explicitOptIn = false)
    {
        _monitorCombo.SelectedItem = monitorDevice;
        _kindCombo.SelectedItem = kind;
        _sourcePathBox.Text = sourcePath;
        _fitCombo.SelectedItem = fitMode;
        _fpsCombo.SelectedItem = maxFps;
        _audioMutedCheck.IsChecked = audioMuted;
        _parallaxCheck.IsChecked = subtleParallax;
        _wallpaperSyncCheck.IsChecked = wallpaperSync;
        _explicitOptInCheck.IsChecked = explicitOptIn;
        UpdateKindVisibility();
    }

    public WallpaperValidationResult PreviewInAppOnly()
    {
        var cfg = BuildCurrentConfig();
        var res = _previewSurface.ApplyConfig(cfg, _hub.WallpaperStudio);
        SetStatus(res.GetMessage(LocalizationService.Instance.IsTurkish), isError: !res.IsValid);
        return res;
    }

    public WallpaperValidationResult ApplyCurrentSelection()
    {
        var cfg = BuildCurrentConfig();
        var res = _hub.WallpaperStudio.ApplyMonitorConfig(cfg);
        SetStatus(res.GetMessage(LocalizationService.Instance.IsTurkish), isError: !res.IsValid);
        if (res.IsValid)
        {
            _previewSurface.ApplyConfig(cfg, _hub.WallpaperStudio);
            WallpaperApplied?.Invoke(cfg);
        }
        return res;
    }

    public void RestoreSelectedMonitorNative()
    {
        string dev = _monitorCombo.SelectedItem as string ?? (_monitors.FirstOrDefault()?.DeviceName ?? @"\\.\DISPLAY1");
        _hub.WallpaperStudio.RestoreMonitorToWindowsNative(dev);
        _kindCombo.SelectedItem = WallpaperKind.WindowsNative;
        _explicitOptInCheck.IsChecked = false;
        _previewSurface.StopActivePlayback();
        bool tr = LocalizationService.Instance.IsTurkish;
        SetStatus(tr
            ? "Windows varsayılan duvar kâğıdı geri yüklendi."
            : "Restored Windows default wallpaper.", isError: false);
    }

    private void LoadSelectedMonitorConfig()
    {
        string dev = _monitorCombo.SelectedItem as string ?? string.Empty;
        if (string.IsNullOrEmpty(dev)) return;
        var cfg = _hub.Wallpapers.GetForMonitor(dev);
        _kindCombo.SelectedItem = cfg.Kind;
        _sourcePathBox.Text = cfg.SourcePath;
        _fitCombo.SelectedItem = cfg.FitMode;
        _fpsCombo.SelectedItem = cfg.MaxFps is 10 or 15 or 24 or 30 or 60 ? cfg.MaxFps : 24;
        _audioMutedCheck.IsChecked = cfg.AudioMuted;
        _parallaxCheck.IsChecked = cfg.EnableSubtleParallax;
        _wallpaperSyncCheck.IsChecked = cfg.EnableWallpaperSync;
        _explicitOptInCheck.IsChecked = cfg.UserExplicitlyEnabledLive;
        _slideshowSecSlider.Value = Math.Clamp(cfg.SlideshowIntervalSeconds, 5, 300);
        _slideshowShuffleCheck.IsChecked = cfg.SlideshowShuffle;
        _dynamicSceneCombo.SelectedItem = DynamicWallpaperEngine.AvailableSceneIds.FirstOrDefault(s => s.Equals(cfg.DynamicSceneId, StringComparison.OrdinalIgnoreCase)) ?? "AuroraFlow";
        _dynamicWeatherCacheCheck.IsChecked = cfg.DynamicUseWeatherCache;
        _dynamicWeatherCityCombo.SelectedItem = string.IsNullOrWhiteSpace(cfg.DynamicWeatherCity) ? "İstanbul" : cfg.DynamicWeatherCity;
        _dynamicInteractiveCheck.IsChecked = cfg.DynamicPointerInteractive;
        _dynamicReducedMotionCheck.IsChecked = cfg.DynamicReducedMotionStatic;
        _morningBox.Text = cfg.TimeOfDayPaths.GetValueOrDefault("Morning") ?? string.Empty;
        _afternoonBox.Text = cfg.TimeOfDayPaths.GetValueOrDefault("Afternoon") ?? string.Empty;
        _eveningBox.Text = cfg.TimeOfDayPaths.GetValueOrDefault("Evening") ?? string.Empty;
        _nightBox.Text = cfg.TimeOfDayPaths.GetValueOrDefault("Night") ?? string.Empty;
        UpdateKindVisibility();
    }

    private void UpdateKindVisibility()
    {
        bool tod = _kindCombo.SelectedItem is WallpaperKind.TimeOfDay;
        bool dyn = _kindCombo.SelectedItem is WallpaperKind.DynamicProcedural;
        _timeOfDayPanel.Visibility = tod ? Visibility.Visible : Visibility.Collapsed;
        _dynamicPanel.Visibility = dyn ? Visibility.Visible : Visibility.Collapsed;
        _sourcePathBox.Visibility = dyn ? Visibility.Collapsed : Visibility.Visible;
        ApplyLocalizedTexts();
    }

    private void OnPauseChanged(bool paused)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _previewSurface.SetPaused(paused);
            bool tr = LocalizationService.Instance.IsTurkish;
            _pauseBadgeText.Text = paused
                ? (tr ? "DURAKLATILDI (Tam Ekran / Oyun / Ekran Kapalı)" : "PAUSED (Fullscreen / Gaming / Display Off)")
                : (tr ? "Hazır · Windows Duvar Kâğıdı Korunur" : "Ready · Windows Wallpaper Preserved");
        });
    }

    public void Dispose()
    {
        IsVisibleChanged -= OnIsVisibleChanged;
        _hub.WallpaperStudio.PauseStateChanged -= OnPauseChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        _previewSurface.Dispose();
    }
}
