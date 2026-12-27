using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Shell.SettingsUi;

/// <summary>
/// IK4RUS Theme Studio (V0.3):
/// - 2-column theme gallery with miniature Dynamic Core + miniature music visualizer + palette dots + active badge.
/// - Hover live temporary preview (260 ms smooth transition) with automatic revert on mouse leave.
/// - Full keyboard navigation across theme cards.
/// - Dynamic Themes controls (Album Sync scope + Wallpaper Sync + monitor follow).
/// - Custom Theme Editor with HEX/RGB color picker, border/glow/opacity/corner-radius sliders,
///   WCAG contrast warnings, save, duplicate, rename, delete, reset, and strict JSON import/export.
/// </summary>
public partial class ThemeStudioView : UserControl
{
    private sealed record ScopeOption(AlbumSyncScope Scope, string Display)
    {
        public override string ToString() => Display;
    }

    private ThemeDefinition _editingTheme = BuiltInThemes.Default.CloneAsCustom("custom-studio", "My Studio Theme");
    private readonly ThemePaletteHistory _paletteHistory = new(maxDepth: 40);
    private readonly List<string> _colorHistoryHex = ["#B5F5A2", "#82CAFF", "#C4A7FF", "#FFAC62", "#FF6577", "#00F5D4"];
    private long _lastSliderHistoryTickMs;
    private ProfileService? _profileService;
    private string _activeColorRole = "PrimaryAccent";
    private bool _syncingEditor;
    private bool _syncingDynamicControls;

    public IReadOnlyList<string> ColorHistoryHex => _colorHistoryHex;
    public int EditorUndoDepth => _paletteHistory.UndoCount;
    public int EditorRedoDepth => _paletteHistory.RedoCount;

    public event Action<string>? ThemeAppliedNotification;

    public int RenderedThemeCardCount => ThemeCardsPanel.Children.Count;
    public Visibility ProfileOverrideBannerVisibility => ProfileThemeOverrideBanner.Visibility;
    public string ProfileOverrideBannerText => ProfileThemeOverrideText.Text;

    private sealed record ComboOption<TKey>(TKey Key, string Value)
    {
        public override string ToString() => Value;
    }

    public ThemeStudioView()
    {
        InitializeComponent();
        FontFamilyCombo.ItemsSource = new[] { "Inter", "Segoe UI Variable", "Segoe UI", "JetBrains Mono", "Consolas" };
        IconStyleCombo.ItemsSource = new[] { "Outline", "Bold", "Minimal" };
        AnimStyleCombo.ItemsSource = new[] { "Snappy", "Balanced", "Fluid", "Reduced" };
        DayHourCombo.ItemsSource = Enumerable.Range(4, 9).Select(h => new ComboOption<int>(h, $"{h:D2}:00")).ToList();
        NightHourCombo.ItemsSource = Enumerable.Range(15, 9).Select(h => new ComboOption<int>(h, $"{h:D2}:00")).ToList();

        LocalizationService.Instance.LanguageChanged += RefreshLocalizedUi;
        ThemeManager.Instance.ThemeChanged += OnThemeChangedExternal;
        ThemeCardsPanel.MouseLeave += (_, _) => ThemeManager.Instance.ClearPreview(transitionMs: 220);
        PreviewKeyDown += ThemeStudioView_PreviewKeyDown;

        RefreshLocalizedUi();
        LoadFromManager();
    }

    public void AttachProfileService(ProfileService? profiles)
    {
        if (_profileService is not null)
            _profileService.ProfileChanged -= OnSmartProfileChanged;
        _profileService = profiles;
        if (_profileService is not null)
            _profileService.ProfileChanged += OnSmartProfileChanged;
        UpdateProfileOverrideIndicator();
    }

    private void OnSmartProfileChanged(SmartProfileDefinition profile, bool _)
    {
        Dispatcher.BeginInvoke(UpdateProfileOverrideIndicator);
    }

    public void UpdateProfileOverrideIndicator()
    {
        if (ProfileThemeOverrideBanner is null || ProfileThemeOverrideText is null) return;
        var active = _profileService?.ActiveProfile;
        if (active is null || string.IsNullOrWhiteSpace(active.ThemeId))
        {
            ProfileThemeOverrideBanner.Visibility = Visibility.Collapsed;
            ProfileThemeOverrideText.Text = string.Empty;
            return;
        }

        bool tr = LocalizationService.Instance.IsTurkish;
        string profName = tr ? active.NameTr : active.NameEn;
        var themeDef = ThemeManager.Instance.Repository.GetAllThemes()
            .FirstOrDefault(t => t.Id.Equals(active.ThemeId, StringComparison.OrdinalIgnoreCase));
        string themeName = themeDef?.GetDisplayName(tr) ?? active.ThemeId;
        bool isCurrentMatch = string.Equals(ThemeManager.Instance.SelectedTheme.Id, active.ThemeId, StringComparison.OrdinalIgnoreCase);

        ProfileThemeOverrideText.Text = tr
            ? (isCurrentMatch
                ? $"Aktif Profil Teması: {profName} ({themeName}) · Profil değiştiğinde tema otomatik güncellenir"
                : $"Aktif Profil ({profName}) varsayılan teması: {themeName} · Şu an manuel tema seçili")
            : (isCurrentMatch
                ? $"Active Profile Theme: {profName} ({themeName}) · Theme updates automatically when switching profiles"
                : $"Active Profile ({profName}) linked theme: {themeName} · Manual theme override active");
        ProfileThemeOverrideBanner.Visibility = Visibility.Visible;
        AutomationProperties.SetName(ProfileThemeOverrideBanner, ProfileThemeOverrideText.Text);
    }

    public void DetachStaticHandlers()
    {
        LocalizationService.Instance.LanguageChanged -= RefreshLocalizedUi;
        ThemeManager.Instance.ThemeChanged -= OnThemeChangedExternal;
        if (_profileService is not null)
            _profileService.ProfileChanged -= OnSmartProfileChanged;
    }

    public void LoadFromManager()
    {
        _syncingDynamicControls = true;
        try
        {
            var mgr = ThemeManager.Instance;
            RefreshScopeOptions(mgr.AlbumSyncScope);
            WallpaperSyncCheck.IsChecked = mgr.WallpaperSyncEnabled;
            WallpaperFollowMonitorCheck.IsChecked = mgr.WallpaperFollowCoreMonitor;
            WindowsAccentSyncCheck.IsChecked = mgr.WindowsAccentSyncEnabled;
            TimeBasedThemeCheck.IsChecked = mgr.TimeBasedThemeEnabled;
            RefreshDayNightThemeCombos();
            OledBlackCheck.IsChecked = mgr.OledPureBlackMode;
            GradientAccentCheck.IsChecked = mgr.UseGradientAccent;
            FontFamilyCombo.SelectedItem = mgr.FontFamilyName;
            if (FontFamilyCombo.SelectedIndex < 0) FontFamilyCombo.SelectedIndex = 0;
            IconStyleCombo.SelectedItem = mgr.IconStyle;
            if (IconStyleCombo.SelectedIndex < 0) IconStyleCombo.SelectedIndex = 0;
            AnimStyleCombo.SelectedItem = mgr.AnimationStyle;
            if (AnimStyleCombo.SelectedIndex < 0) AnimStyleCombo.SelectedIndex = 1;
            FontScaleSlider.Value = Math.Round(mgr.FontScale * 100.0);
            ShadowIntSlider.Value = Math.Round(mgr.ShadowIntensity * 100.0);
            GlassIntSlider.Value = Math.Round(mgr.GlassIntensity * 100.0);
            UpdateStudio2SliderTexts();
            RebuildMonitorOverrideSelectors();
            UpdateProfileOverrideIndicator();
            LoadThemeIntoEditor(mgr.SelectedTheme);
            RebuildGalleryCards();
        }
        finally
        {
            _syncingDynamicControls = false;
        }
    }

    public void SwitchToEditorMode()
    {
        GalleryPanel.Visibility = Visibility.Collapsed;
        EditorPanel.Visibility = Visibility.Visible;
        BtnTabGallery.Style = (Style)FindResource("SurfaceButtonStyle");
        BtnTabEditor.Style = (Style)FindResource("AccentButtonStyle");
        LoadThemeIntoEditor(ThemeManager.Instance.SelectedTheme);
    }

    public void SwitchToGalleryMode()
    {
        ThemeManager.Instance.ClearPreview(240);
        EditorPanel.Visibility = Visibility.Collapsed;
        GalleryPanel.Visibility = Visibility.Visible;
        BtnTabGallery.Style = (Style)FindResource("AccentButtonStyle");
        BtnTabEditor.Style = (Style)FindResource("SurfaceButtonStyle");
        RebuildGalleryCards();
    }

    public void RefreshLocalizedUi()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        BtnTabGallery.Content = tr ? "Tema Galerisi" : "Theme Gallery";
        BtnTabEditor.Content = tr ? "Özel Tema Editörü" : "Custom Theme Editor";
        BtnImportJson.Content = tr ? ".iktheme İçe Aktar" : "Import .iktheme";
        BtnExportJson.Content = tr ? "Dışa Aktar" : "Export";
        LblStudio2Title.Text = tr ? "Theme Studio 2.0 · Yüzey, Tipografi & Hareket" : "Theme Studio 2.0 · Surface, Typography & Motion";
        OledBlackCheck.Content = tr ? "OLED Saf Siyah (#000000)" : "OLED Pure Black (#000000)";
        GradientAccentCheck.Content = tr ? "Gradient Vurgu Renkleri" : "Gradient Accent Colors";
        LblFontFamily.Text = tr ? "Yazı Tipi" : "Font Family";
        LblIconStyle.Text = tr ? "İkon Stili" : "Icon Style";
        LblAnimStyle.Text = tr ? "Animasyon Stili" : "Animation Style";
        LblFontScale.Text = tr ? "Yazı ölçeği" : "Font scale";
        LblShadowInt.Text = tr ? "Gölge yoğunluğu" : "Shadow intensity";
        LblGlassInt.Text = tr ? "Cam yoğunluğu" : "Glass intensity";
        BtnResetDefault.Content = tr ? "Varsayılan" : "Reset Default";
        LblDynamicSection.Text = tr ? "Dinamik Temalar" : "Dynamic Themes";
        LblAlbumSyncDesc.Text = tr
            ? "Müzik çalarken albüm kapağından canlı renk uyumu (~800 ms geçiş)"
            : "Extracts live colors from active album art (~800 ms smooth transition)";
        LblWallpaperSyncDesc.Text = tr
            ? "Windows masaüstü duvar kâğıdından yerel renk çıkarır (ekran görüntüsü almaz)"
            : "Extracts local colors from Windows desktop wallpaper (zero screen capture)";
        WallpaperFollowMonitorCheck.Content = tr
            ? "Dynamic Core monitörünün duvar kâğıdını kullan"
            : "Use wallpaper from Dynamic Core's monitor";
        BtnRefreshWallpaper.Content = tr ? "Şimdi Yenile" : "Refresh Now";
        if (LblWinAccentTitle is not null)
        {
            LblWinAccentTitle.Text = tr ? "Windows Vurgu Rengi Senkronizasyonu" : "Windows Accent Color Sync";
            LblWinAccentDesc.Text = tr
                ? "Windows DWM vurgu rengini salt okunur olarak okur ve WCAG kontrastlı palet üretir"
                : "Reads Windows DWM accent color read-only and derives a WCAG-checked palette";
            LblTimeThemeTitle.Text = tr ? "Zaman Bazlı Otomatik Tema (Gündüz / Gece)" : "Time-of-Day Auto Theme (Day / Night)";
            UpdateTimeScheduleLabels();
        }
        AutomationProperties.SetName(BtnTabGallery, (string)BtnTabGallery.Content);
        AutomationProperties.SetName(BtnTabEditor, (string)BtnTabEditor.Content);
        AutomationProperties.SetName(BtnImportJson, (string)BtnImportJson.Content);
        AutomationProperties.SetName(BtnExportJson, (string)BtnExportJson.Content);
        AutomationProperties.SetName(BtnResetDefault, (string)BtnResetDefault.Content);
        AutomationProperties.SetName(AlbumSyncScopeCombo, tr ? "Album Sync kapsamı" : "Album Sync scope");
        AutomationProperties.SetName(WallpaperSyncCheck, tr ? "Wallpaper Sync etkinleştir" : "Enable Wallpaper Sync");
        AutomationProperties.SetName(WallpaperFollowMonitorCheck, (string)WallpaperFollowMonitorCheck.Content);
        AutomationProperties.SetName(BtnRefreshWallpaper, (string)BtnRefreshWallpaper.Content);
        AutomationProperties.SetName(WindowsAccentSyncCheck, tr ? "Windows vurgu rengi senkronizasyonu" : "Windows accent color sync");
        AutomationProperties.SetName(TimeBasedThemeCheck, tr ? "Zaman bazlı otomatik tema" : "Time-of-day automatic theme");
        AutomationProperties.SetName(DayThemeCombo, tr ? "Gündüz teması" : "Day theme");
        AutomationProperties.SetName(DayHourCombo, tr ? "Gündüz başlangıç saati" : "Day start hour");
        AutomationProperties.SetName(NightThemeCombo, tr ? "Gece teması" : "Night theme");
        AutomationProperties.SetName(NightHourCombo, tr ? "Gece başlangıç saati" : "Night start hour");
        AutomationProperties.SetName(FontFamilyCombo, LblFontFamily.Text);
        AutomationProperties.SetName(IconStyleCombo, LblIconStyle.Text);
        AutomationProperties.SetName(AnimStyleCombo, LblAnimStyle.Text);
        AutomationProperties.SetName(FontScaleSlider, LblFontScale.Text);
        AutomationProperties.SetName(ShadowIntSlider, LblShadowInt.Text);
        AutomationProperties.SetName(GlassIntSlider, LblGlassInt.Text);
        UpdateProfileOverrideIndicator();
        LblGalleryHint.Text = tr
            ? "Üzerine gelerek canlı önizle · Tıklayarak uygula · Klavye ile gezin"
            : "Hover for live preview · Click to apply · Navigate with keyboard";
        LblEditorName.Text = tr ? "Tema adı" : "Theme name";
        if (BtnEditorUndo is not null) BtnEditorUndo.Content = tr ? "↶ Geri Al" : "↶ Undo";
        if (BtnEditorRedo is not null) BtnEditorRedo.Content = tr ? "↷ Yinele" : "↷ Redo";
        if (FavoritesOnlyCheck is not null) FavoritesOnlyCheck.Content = tr ? "★ Yalnızca Favoriler" : "★ Favorites Only";
        if (LblPerMonitorTitle is not null) LblPerMonitorTitle.Text = tr ? "Monitör Bazlı Widget Teması" : "Per-Monitor Widget Theme";
        if (LblColorHistory is not null) LblColorHistory.Text = tr ? "Renk geçmişi:" : "Color history:";
        if (LblEditorBlur is not null) LblEditorBlur.Text = tr ? "Bulanıklık / Cam" : "Blur / Glass";
        if (LblEditorShadow is not null) LblEditorShadow.Text = tr ? "Gölge yoğunluğu" : "Shadow intensity";
        BtnEditorDuplicate.Content = tr ? "Çoğalt" : "Duplicate";
        BtnEditorRename.Content = tr ? "Adlandır" : "Rename";
        BtnEditorDelete.Content = tr ? "Sil" : "Delete";
        LblRolePick.Text = tr ? "Düzenlenecek renk rolü" : "Color role to edit";
        LblRoleBg.Text = tr ? "Arka Plan" : "Background";
        LblRoleSurface.Text = tr ? "Panel" : "Surface";
        LblRolePrimary.Text = tr ? "Vurgu 1" : "Primary";
        LblRoleSecondary.Text = tr ? "Vurgu 2" : "Secondary";
        LblRoleText.Text = tr ? "Metin" : "Text";
        if (LblRoleBorder is not null) LblRoleBorder.Text = tr ? "Kenarlık" : "Border";
        LblBorderInt.Text = tr ? "Kenarlık yoğunluğu" : "Border intensity";
        LblGlowInt.Text = tr ? "Parlama yoğunluğu" : "Glow intensity";
        LblEditorOpacity.Text = tr ? "Panel opaklığı" : "Panel opacity";
        LblCornerRadius.Text = tr ? "Köşe yuvarlaklığı" : "Corner radius";
        LivePreviewCheck.Content = tr ? "Canlı önizleme" : "Live preview";
        BtnEditorCancelPreview.Content = tr ? "Önizlemeyi Geri Al" : "Revert Preview";
        BtnEditorSave.Content = tr ? "Özel Tema Olarak Kaydet" : "Save Custom Theme";

        RefreshScopeOptions(ThemeManager.Instance.AlbumSyncScope);
        RebuildGalleryCards();
        UpdateContrastReadout();
    }

    private void RefreshScopeOptions(AlbumSyncScope selected)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var opts = new ScopeOption[]
        {
            new(AlbumSyncScope.Off, tr ? "Kapalı" : "Off"),
            new(AlbumSyncScope.MusicPlayerOnly, tr ? "Yalnızca müzik oynatıcı" : "Music player only"),
            new(AlbumSyncScope.DynamicCore, "Dynamic Core"),
            new(AlbumSyncScope.WholeApp, tr ? "Tüm uygulama" : "Whole app")
        };
        AlbumSyncScopeCombo.ItemsSource = opts;
        AlbumSyncScopeCombo.SelectedItem = opts.FirstOrDefault(o => o.Scope == selected) ?? opts[0];
    }

    private void OnThemeChangedExternal(ThemeDefinition theme, ActiveThemeSource source)
    {
        Dispatcher.BeginInvoke(() =>
        {
            UpdateProfileOverrideIndicator();
            RebuildGalleryCards();
        });
    }

    private void RebuildGalleryCards()
    {
        ThemeCardsPanel.Children.Clear();
        var mgr = ThemeManager.Instance;
        bool favOnly = FavoritesOnlyCheck?.IsChecked == true;
        var all = mgr.Repository.GetAllThemes()
            .Where(t => !favOnly || mgr.IsFavoriteTheme(t.Id))
            .OrderByDescending(t => mgr.IsFavoriteTheme(t.Id))
            .ToList();
        bool tr = LocalizationService.Instance.IsTurkish;
        string activeId = mgr.SelectedTheme.Id;

        ActiveThemeCountLabel.Text = tr ? $"{all.Count} tema" : $"{all.Count} themes";

        foreach (var theme in all)
        {
            ThemeCardsPanel.Children.Add(BuildThemeCard(theme, string.Equals(theme.Id, activeId, StringComparison.OrdinalIgnoreCase), tr));
        }
    }

    private void FavoritesOnlyCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_syncingDynamicControls) RebuildGalleryCards();
    }

    private void RebuildMonitorOverrideSelectors()
    {
        if (MonitorOverridesPanel is null) return;
        MonitorOverridesPanel.Children.Clear();
        var mgr = ThemeManager.Instance;
        bool tr = LocalizationService.Instance.IsTurkish;
        var themes = mgr.Repository.GetAllThemes();
        var monitors = new Core.Monitors.MonitorService().GetMonitors();

        var options = new List<ComboOption<string>>
        {
            new(string.Empty, tr ? "(Uygulama Varsayılanı)" : "(App Default)")
        };
        foreach (var t in themes)
            options.Add(new ComboOption<string>(t.Id, t.GetDisplayName(tr)));

        foreach (var mon in monitors)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });

            var lbl = new TextBlock
            {
                Text = $"{mon.FriendlyName} ({mon.PixelWidth}×{mon.PixelHeight})",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");

            string device = mon.DeviceName;
            var combo = new ComboBox
            {
                Style = (Style)FindResource("SurfaceComboBoxStyle"),
                ItemsSource = options,
                DisplayMemberPath = "Value",
                SelectedValuePath = "Key",
                SelectedValue = mgr.GetMonitorThemeOverride(device) ?? string.Empty
            };
            combo.SelectionChanged += (_, _) =>
            {
                if (_syncingDynamicControls) return;
                if (combo.SelectedItem is ComboOption<string> kv)
                    mgr.SetMonitorThemeOverride(device, string.IsNullOrWhiteSpace(kv.Key) ? null : kv.Key, persist: true);
            };
            Grid.SetColumn(combo, 1);

            row.Children.Add(lbl);
            row.Children.Add(combo);
            MonitorOverridesPanel.Children.Add(row);
        }
    }

    /// <summary>
    /// Builds a rich, interactive miniature preview card for a theme (mini Dynamic Core + mini visualizer + palette dots).
    /// Supports mouse hover temporary preview/revert, click selection, and full keyboard focus + Enter/Space activation.
    /// </summary>
    private UIElement BuildThemeCard(ThemeDefinition theme, bool isActive, bool isTurkish)
    {
        var p = theme.Palette.Resolve();

        Brush bgBrush = Frozen(p.Background);
        Brush surfBrush = Frozen(p.Surface);
        Brush elevBrush = Frozen(p.ElevatedSurface);
        Brush priBrush = Frozen(p.PrimaryAccent);
        Brush secBrush = Frozen(p.SecondaryAccent);
        Brush txtBrush = Frozen(p.PrimaryText);
        Brush subTxtBrush = Frozen(p.SecondaryText);
        Brush vizBrush = Frozen(p.Visualizer);
        Brush borderBrush = isActive ? priBrush : Frozen(ThemeColorMath.WithAlpha(p.Border, 0xCC));

        var card = new Border
        {
            Width = 272,
            Margin = new Thickness(4, 0, 4, 8),
            Padding = new Thickness(12, 11, 12, 10),
            CornerRadius = new CornerRadius(13),
            Background = surfBrush,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1.5),
            Cursor = Cursors.Hand,
            Focusable = true,
            FocusVisualStyle = null,
            Tag = theme
        };

        var root = new StackPanel();

        // 1. Miniature Application Canvas (Background + Miniature Dynamic Core + Miniature Visualizer + Surface Bars)
        var previewCanvas = new Border
        {
            Height = 76,
            CornerRadius = new CornerRadius(9),
            Background = bgBrush,
            BorderBrush = Frozen(ThemeColorMath.WithAlpha(p.Border, 0x70)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 7, 8, 7),
            Margin = new Thickness(0, 0, 0, 9)
        };

        var previewStack = new StackPanel();

        // Miniature Dynamic Core Capsule
        var miniCore = new Border
        {
            Width = 148,
            Height = 22,
            CornerRadius = new CornerRadius(10),
            Background = surfBrush,
            BorderBrush = Frozen(ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x55)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var miniCoreGrid = new Grid();
        miniCoreGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        miniCoreGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        miniCoreGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var miniLogoDot = new Ellipse { Width = 6, Height = 6, Fill = priBrush, VerticalAlignment = VerticalAlignment.Center };
        var miniClock = new TextBlock
        {
            Text = "18:30",
            FontFamily = (FontFamily)FindResource("FontMono"),
            FontSize = 9.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = txtBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(miniClock, 1);

        // Miniature 5-bar Music Visualizer inside mini Dynamic Core
        var miniViz = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        double[] barHeights = [5, 10, 13, 8, 11];
        for (int b = 0; b < barHeights.Length; b++)
        {
            miniViz.Children.Add(new Border
            {
                Width = 2.2,
                Height = barHeights[b],
                CornerRadius = new CornerRadius(1),
                Margin = new Thickness(1.2, 0, 0, 0),
                Background = b % 2 == 0 ? vizBrush : secBrush,
                VerticalAlignment = VerticalAlignment.Bottom
            });
        }
        Grid.SetColumn(miniViz, 2);

        miniCoreGrid.Children.Add(miniLogoDot);
        miniCoreGrid.Children.Add(miniClock);
        miniCoreGrid.Children.Add(miniViz);
        miniCore.Child = miniCoreGrid;
        previewStack.Children.Add(miniCore);

        // Miniature Panel Strip (Simulated Command Space / Progress + Elevated Surface)
        var miniPanel = new Border
        {
            Height = 28,
            CornerRadius = new CornerRadius(7),
            Background = elevBrush,
            Padding = new Thickness(8, 5, 8, 5)
        };
        var miniPanelGrid = new Grid();
        miniPanelGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        miniPanelGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var miniLines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        miniLines.Children.Add(new Border { Width = 86, Height = 4, CornerRadius = new CornerRadius(2), Background = txtBrush, HorizontalAlignment = HorizontalAlignment.Left, Opacity = 0.85, Margin = new Thickness(0, 0, 0, 4) });
        var progTrack = new Grid { Width = 112, Height = 3, HorizontalAlignment = HorizontalAlignment.Left };
        progTrack.Children.Add(new Border { CornerRadius = new CornerRadius(1.5), Background = Frozen(ThemeColorMath.WithAlpha(p.PrimaryText, 0x22)) });
        progTrack.Children.Add(new Border { Width = 72, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, Background = priBrush });
        miniLines.Children.Add(progTrack);

        var miniChip = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 2, 6, 2),
            Background = Frozen(ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x26)),
            BorderBrush = Frozen(ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x55)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "UI",
                FontFamily = (FontFamily)FindResource("FontMono"),
                FontSize = 8.5,
                Foreground = priBrush
            }
        };
        Grid.SetColumn(miniChip, 1);

        miniPanelGrid.Children.Add(miniLines);
        miniPanelGrid.Children.Add(miniChip);
        miniPanel.Child = miniPanelGrid;
        previewStack.Children.Add(miniPanel);

        previewCanvas.Child = previewStack;
        root.Children.Add(previewCanvas);

        // 2. Footer: Theme Name + Active Badge + Color Palette Dots
        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var titleTb = new TextBlock
        {
            Text = theme.GetDisplayName(isTurkish),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = txtBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 128
        };
        titleTb.SetResourceReference(TextBlock.FontFamilyProperty, "FontPrimary");
        titleRow.Children.Add(titleTb);

        if (isActive)
        {
            var activeTb = new TextBlock
            {
                Text = isTurkish ? "Aktif" : "Active",
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = priBrush
            };
            activeTb.SetResourceReference(TextBlock.FontFamilyProperty, "FontPrimary");
            titleRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(5),
                Background = Frozen(ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x26)),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = activeTb
            });
        }
        else if (!theme.IsBuiltIn)
        {
            var customTb = new TextBlock
            {
                Text = isTurkish ? "· Özel" : "· Custom",
                FontSize = 10,
                Foreground = subTxtBrush,
                Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            customTb.SetResourceReference(TextBlock.FontFamilyProperty, "FontPrimary");
            titleRow.Children.Add(customTb);
        }

        // Color Palette Dots + Favorite Star Toggle
        var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        bool isFav = ThemeManager.Instance.IsFavoriteTheme(theme.Id);
        var favBtn = new Button
        {
            Content = isFav ? "★" : "☆",
            Width = 22,
            Height = 20,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 4, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = isFav ? priBrush : subTxtBrush,
            FontSize = 12,
            Cursor = Cursors.Hand,
            ToolTip = isTurkish ? "Favori temalara ekle / çıkar" : "Toggle favorite theme"
        };
        favBtn.Click += (_, ev) =>
        {
            ev.Handled = true;
            ThemeManager.Instance.ToggleFavoriteTheme(theme.Id, persist: true);
            RebuildGalleryCards();
        };
        dots.Children.Add(favBtn);
        foreach (var dotColor in new[] { p.PrimaryAccent, p.SecondaryAccent, p.ElevatedSurface, p.Background })
        {
            dots.Children.Add(new Ellipse
            {
                Width = 9,
                Height = 9,
                Fill = Frozen(dotColor),
                Stroke = Frozen(ThemeColorMath.WithAlpha(p.PrimaryText, 0x30)),
                StrokeThickness = 0.8,
                Margin = new Thickness(3, 0, 0, 0)
            });
        }
        Grid.SetColumn(dots, 1);

        footer.Children.Add(titleRow);
        footer.Children.Add(dots);
        root.Children.Add(footer);

        card.Child = root;
        card.ToolTip = theme.GetDescription(isTurkish);
        string cardA11y = $"{theme.GetDisplayName(isTurkish)}{(isActive ? (isTurkish ? " (Aktif)" : " (Active)") : "")} - {theme.GetDescription(isTurkish)}";
        AutomationProperties.SetName(card, cardA11y);
        AutomationProperties.SetName(favBtn, isTurkish
            ? $"{theme.GetDisplayName(true)} favori durumu"
            : $"Toggle favorite for {theme.GetDisplayName(false)}");

        // Hover live temporary preview & automatic revert
        card.MouseEnter += (_, _) =>
        {
            card.BorderBrush = priBrush;
            ThemeManager.Instance.BeginPreview(theme, transitionMs: 280);
        };
        card.MouseLeave += (_, _) =>
        {
            if (!isActive) card.BorderBrush = borderBrush;
            ThemeManager.Instance.ClearPreview(transitionMs: 260);
        };
        card.MouseLeftButtonUp += (_, _) => SelectCardTheme(theme);

        // Full keyboard navigation + preview on focus
        card.GotKeyboardFocus += (_, _) =>
        {
            card.BorderBrush = priBrush;
            ThemeManager.Instance.BeginPreview(theme, transitionMs: 260);
        };
        card.LostKeyboardFocus += (_, _) =>
        {
            if (!isActive) card.BorderBrush = borderBrush;
            ThemeManager.Instance.ClearPreview(transitionMs: 240);
        };
        card.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                SelectCardTheme(theme);
            }
        };

        return card;
    }

    private void SelectCardTheme(ThemeDefinition theme)
    {
        ThemeManager.Instance.SelectTheme(theme.Id, persist: true, transitionMs: 300);
        LoadThemeIntoEditor(theme);
        RebuildGalleryCards();
        bool tr = LocalizationService.Instance.IsTurkish;
        string msg = tr ? $"Tema · {theme.GetDisplayName(true)}" : $"Theme · {theme.GetDisplayName(false)}";
        ThemeAppliedNotification?.Invoke(msg);
    }

    // --- Custom Theme Editor Logic ---

    private void LoadThemeIntoEditor(ThemeDefinition source)
    {
        _syncingEditor = true;
        try
        {
            _editingTheme = source.IsBuiltIn
                ? source.CloneAsCustom($"custom-{source.Id}", $"{source.Name} Custom")
                : new ThemeDefinition
                {
                    SchemaVersion = source.SchemaVersion,
                    Id = source.Id,
                    Name = source.Name,
                    DisplayNameTr = source.DisplayNameTr,
                    DisplayNameEn = source.DisplayNameEn,
                    DescriptionTr = source.DescriptionTr,
                    DescriptionEn = source.DescriptionEn,
                    IsBuiltIn = false,
                    Palette = source.Palette.Clone()
                };

            EditorNameBox.Text = _editingTheme.Name;
            BtnEditorDelete.IsEnabled = !source.IsBuiltIn;
            BtnEditorRename.IsEnabled = !source.IsBuiltIn;

            BorderIntensitySlider.Value = Math.Round(_editingTheme.Palette.BorderIntensity * 100.0);
            GlowIntensitySlider.Value = Math.Round(_editingTheme.Palette.GlowIntensity * 100.0);
            EditorOpacitySlider.Value = Math.Round(_editingTheme.Palette.PanelOpacity * 100.0);
            CornerRadiusSlider.Value = Math.Round(_editingTheme.Palette.CornerRadius);
            if (EditorGlassSlider is not null) EditorGlassSlider.Value = Math.Round(_editingTheme.Palette.GlassIntensity * 100.0);
            if (EditorShadowSlider is not null) EditorShadowSlider.Value = Math.Round(_editingTheme.Palette.ShadowIntensity * 100.0);

            _paletteHistory.Clear();
            UpdateMaterialSliderTexts();
            RefreshRoleSwatches();
            RebuildColorHistorySwatches();
            SyncColorInputsFromRole(_activeColorRole);
            UpdateContrastReadout();
            UpdateUndoRedoButtons();
        }
        finally
        {
            _syncingEditor = false;
        }
    }

    private void UpdateUndoRedoButtons()
    {
        if (BtnEditorUndo is not null) BtnEditorUndo.IsEnabled = _paletteHistory.CanUndo;
        if (BtnEditorRedo is not null) BtnEditorRedo.IsEnabled = _paletteHistory.CanRedo;
    }

    public bool TryEditorUndo()
    {
        if (!_paletteHistory.CanUndo) return false;
        var prev = _paletteHistory.Undo(_editingTheme.Palette);
        if (prev is null) return false;
        _editingTheme.Palette = prev;
        SyncEditorControlsFromPalette();
        return true;
    }

    public bool TryEditorRedo()
    {
        if (!_paletteHistory.CanRedo) return false;
        var next = _paletteHistory.Redo(_editingTheme.Palette);
        if (next is null) return false;
        _editingTheme.Palette = next;
        SyncEditorControlsFromPalette();
        return true;
    }

    private void SyncEditorControlsFromPalette()
    {
        _syncingEditor = true;
        try
        {
            BorderIntensitySlider.Value = Math.Round(_editingTheme.Palette.BorderIntensity * 100.0);
            GlowIntensitySlider.Value = Math.Round(_editingTheme.Palette.GlowIntensity * 100.0);
            EditorOpacitySlider.Value = Math.Round(_editingTheme.Palette.PanelOpacity * 100.0);
            CornerRadiusSlider.Value = Math.Round(_editingTheme.Palette.CornerRadius);
            if (EditorGlassSlider is not null) EditorGlassSlider.Value = Math.Round(_editingTheme.Palette.GlassIntensity * 100.0);
            if (EditorShadowSlider is not null) EditorShadowSlider.Value = Math.Round(_editingTheme.Palette.ShadowIntensity * 100.0);
            UpdateMaterialSliderTexts();
        }
        finally
        {
            _syncingEditor = false;
        }
        SyncColorInputsFromRole(_activeColorRole);
        RefreshRoleSwatches();
        UpdateContrastReadout();
        UpdateUndoRedoButtons();
        if (LivePreviewCheck.IsChecked == true)
            ThemeManager.Instance.BeginPreview(_editingTheme.Palette, transitionMs: 120);
    }

    private void RecordSliderUndoIfNewGesture()
    {
        long now = Environment.TickCount64;
        if (now - _lastSliderHistoryTickMs > 450)
        {
            _paletteHistory.RecordSnapshot(_editingTheme.Palette);
            UpdateUndoRedoButtons();
        }
        _lastSliderHistoryTickMs = now;
    }

    public void RecordColorInHistory(Color c)
    {
        string hex = ThemeColorMath.ToHexRgb(c);
        _colorHistoryHex.RemoveAll(h => h.Equals(hex, StringComparison.OrdinalIgnoreCase));
        _colorHistoryHex.Insert(0, hex);
        if (_colorHistoryHex.Count > 12) _colorHistoryHex.RemoveAt(_colorHistoryHex.Count - 1);
        RebuildColorHistorySwatches();
    }

    private void RebuildColorHistorySwatches()
    {
        if (ColorHistoryPanel is null) return;
        ColorHistoryPanel.Children.Clear();
        foreach (string hex in _colorHistoryHex)
        {
            if (!ThemeColorMath.TryParseHex(hex, out Color col)) continue;
            string hexCopy = hex;
            var swatchBtn = new Button
            {
                Width = 18,
                Height = 18,
                Margin = new Thickness(0, 0, 4, 2),
                Padding = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = hexCopy,
                Background = Frozen(col),
                BorderThickness = new Thickness(1)
            };
            swatchBtn.SetResourceReference(Control.BorderBrushProperty, "HairlineBrush");
            swatchBtn.Click += (_, _) => ApplyColorToActiveRoleWithHistory(col);
            ColorHistoryPanel.Children.Add(swatchBtn);
        }
    }

    public void ApplyColorToActiveRoleWithHistory(Color c)
    {
        _paletteHistory.RecordSnapshot(_editingTheme.Palette);
        UpdateUndoRedoButtons();
        SetRoleColor(_activeColorRole, c);
        RecordColorInHistory(c);
        SyncColorInputsFromRole(_activeColorRole);
    }

    private void BtnEditorUndo_Click(object sender, RoutedEventArgs e) => TryEditorUndo();
    private void BtnEditorRedo_Click(object sender, RoutedEventArgs e) => TryEditorRedo();

    private void RefreshRoleSwatches()
    {
        var p = _editingTheme.Palette.Resolve();
        SwatchRoleBg.Background = Frozen(p.Background);
        SwatchRoleSurface.Background = Frozen(p.Surface);
        SwatchRolePrimary.Background = Frozen(p.PrimaryAccent);
        SwatchRoleSecondary.Background = Frozen(p.SecondaryAccent);
        SwatchRoleText.Background = Frozen(p.PrimaryText);
        if (SwatchRoleBorder is not null) SwatchRoleBorder.Background = Frozen(p.Border);
    }

    private Color GetRoleColor(string role)
    {
        var p = _editingTheme.Palette.Resolve();
        return role switch
        {
            "Background" => p.Background,
            "Surface" => p.Surface,
            "SecondaryAccent" => p.SecondaryAccent,
            "PrimaryText" => p.PrimaryText,
            "Border" => p.Border,
            _ => p.PrimaryAccent
        };
    }

    private void SetRoleColor(string role, Color c)
    {
        string hex = ThemeColorMath.ToHexRgb(c);
        var pal = _editingTheme.Palette;
        switch (role)
        {
            case "Background": pal.Background = hex; break;
            case "Surface":
                pal.Surface = hex;
                pal.ElevatedSurface = ThemeColorMath.ToHexRgb(ThemeColorMath.Lighten(c, 0.065));
                pal.HoverSurface = ThemeColorMath.ToHexRgb(ThemeColorMath.Lighten(c, 0.11));
                pal.PressedSurface = ThemeColorMath.ToHexRgb(ThemeColorMath.Darken(c, 0.18));
                pal.Divider = ThemeColorMath.ToHexRgb(ThemeColorMath.Lighten(c, 0.06));
                break;
            case "SecondaryAccent": pal.SecondaryAccent = hex; break;
            case "PrimaryText":
                pal.PrimaryText = hex;
                pal.SecondaryText = ThemeColorMath.ToHexRgb(ThemeColorMath.EnsureMinimumContrast(ThemeColorMath.Darken(c, 0.25), pal.Resolve().Surface, 4.5));
                break;
            case "Border":
                pal.Border = hex;
                pal.Divider = ThemeColorMath.ToHexRgb(ThemeColorMath.Darken(c, 0.18));
                break;
            default:
                pal.PrimaryAccent = hex;
                pal.Progress = hex;
                pal.Visualizer = hex;
                pal.SelectedSurface = ThemeColorMath.ToHexArgb(ThemeColorMath.WithAlpha(c, 0x24));
                pal.Glow = ThemeColorMath.ToHexArgb(ThemeColorMath.WithAlpha(c, 0x48));
                break;
        }

        RefreshRoleSwatches();
        UpdateContrastReadout();
        if (LivePreviewCheck.IsChecked == true)
        {
            ThemeManager.Instance.BeginPreview(_editingTheme.Palette, transitionMs: 120);
        }
    }

    private void SyncColorInputsFromRole(string role)
    {
        _syncingEditor = true;
        try
        {
            Color c = GetRoleColor(role);
            ActiveColorPreview.Background = Frozen(c);
            EditorHexBox.Text = ThemeColorMath.ToHexRgb(c);
            UpdateHslReadout(c);
            SliderR.Value = c.R;
            SliderG.Value = c.G;
            SliderB.Value = c.B;
            ValR.Text = c.R.ToString();
            ValG.Text = c.G.ToString();
            ValB.Text = c.B.ToString();
            var (h, s, l) = ThemeColorMath.RgbToHsl(c);
            if (SliderH is not null)
            {
                SliderH.Value = Math.Round(h);
                SliderS.Value = Math.Round(s * 100.0);
                SliderL.Value = Math.Round(l * 100.0);
                ValH.Text = $"{Math.Round(h):F0}°";
                ValS.Text = $"{Math.Round(s * 100.0):F0}%";
                ValL.Text = $"{Math.Round(l * 100.0):F0}%";
            }
        }
        finally
        {
            _syncingEditor = false;
        }
    }

    private void UpdateHslReadout(Color c)
    {
        if (EditorHslReadout is null) return;
        var (h, s, l) = ThemeColorMath.RgbToHsl(c);
        EditorHslReadout.Text = $"hsl({Math.Round(h):F0}°, {Math.Round(s * 100):F0}%, {Math.Round(l * 100):F0}%)";
    }

    private void UpdateMaterialSliderTexts()
    {
        BorderIntensityVal.Text = $"{Math.Round(BorderIntensitySlider.Value):F0}%";
        GlowIntensityVal.Text = $"{Math.Round(GlowIntensitySlider.Value):F0}%";
        EditorOpacityVal.Text = $"{Math.Round(EditorOpacitySlider.Value):F0}%";
        CornerRadiusVal.Text = $"{Math.Round(CornerRadiusSlider.Value):F0}px";
        if (EditorGlassVal is not null && EditorGlassSlider is not null)
            EditorGlassVal.Text = $"{Math.Round(EditorGlassSlider.Value):F0}%";
        if (EditorShadowVal is not null && EditorShadowSlider is not null)
            EditorShadowVal.Text = $"{Math.Round(EditorShadowSlider.Value):F0}%";
    }

    private void UpdateContrastReadout()
    {
        if (ContrastStatusText is null) return;
        var report = _editingTheme.EvaluateContrast();
        bool tr = LocalizationService.Instance.IsTurkish;
        if (report.PassesNormalTextWcag)
        {
            ContrastStatusText.Foreground = (Brush)FindResource("SuccessBrush");
            ContrastStatusText.Text = tr
                ? $"WCAG Kontrast Geçti ✓ · Metin/ArkaPlan {report.PrimaryTextOnBg:F1}:1 · Metin/Yüzey {report.PrimaryTextOnSurface:F1}:1 · Vurgu {report.AccentOnSurface:F1}:1"
                : $"WCAG Contrast Passed ✓ · Text/Bg {report.PrimaryTextOnBg:F1}:1 · Text/Surface {report.PrimaryTextOnSurface:F1}:1 · Accent {report.AccentOnSurface:F1}:1";
        }
        else
        {
            ContrastStatusText.Foreground = (Brush)FindResource("WarnBrush");
            ContrastStatusText.Text = (tr ? "Kontrast Uyarısı: " : "Contrast Warning: ") + string.Join(" · ", report.Warnings);
        }
    }

    private void ShowStatus(string message, bool isError = false)
    {
        StudioStatusBanner.Visibility = Visibility.Visible;
        StudioStatusText.Text = message;
        StudioStatusText.Foreground = (Brush)FindResource(isError ? "ErrorBrush" : "TextBrush");
    }

    // --- Event Handlers ---

    private void BtnTabGallery_Click(object sender, RoutedEventArgs e) => SwitchToGalleryMode();
    public void OpenEditorTabForCapture() => SwitchToEditorMode();

    private void BtnTabEditor_Click(object sender, RoutedEventArgs e) => SwitchToEditorMode();

    private void RoleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string role })
        {
            _activeColorRole = role;
            SyncColorInputsFromRole(role);
        }
    }

    private void ThemeStudioView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (EditorPanel.Visibility != Visibility.Visible) return;
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;

        if (e.Key == Key.Z && TryEditorUndo())
        {
            e.Handled = true;
        }
        else if (e.Key == Key.Y && TryEditorRedo())
        {
            e.Handled = true;
        }
    }

    private void BtnColorModeRgb_Click(object sender, RoutedEventArgs e)
    {
        RgbSlidersPanel.Visibility = Visibility.Visible;
        HslSlidersPanel.Visibility = Visibility.Collapsed;
        BtnColorModeRgb.Style = (Style)FindResource("AccentButtonStyle");
        BtnColorModeHsl.Style = (Style)FindResource("SurfaceButtonStyle");
    }

    private void BtnColorModeHsl_Click(object sender, RoutedEventArgs e)
    {
        RgbSlidersPanel.Visibility = Visibility.Collapsed;
        HslSlidersPanel.Visibility = Visibility.Visible;
        BtnColorModeHsl.Style = (Style)FindResource("AccentButtonStyle");
        BtnColorModeRgb.Style = (Style)FindResource("SurfaceButtonStyle");
    }

    private void EditorHexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingEditor) return;
        if (ThemeColorMath.TryParseFlexibleColor(EditorHexBox.Text, out Color c))
        {
            _paletteHistory.RecordSnapshot(_editingTheme.Palette);
            UpdateUndoRedoButtons();
            _syncingEditor = true;
            try
            {
                ActiveColorPreview.Background = Frozen(c);
                UpdateHslReadout(c);
                SliderR.Value = c.R; SliderG.Value = c.G; SliderB.Value = c.B;
                ValR.Text = c.R.ToString(); ValG.Text = c.G.ToString(); ValB.Text = c.B.ToString();
                var (h, s, l) = ThemeColorMath.RgbToHsl(c);
                if (SliderH is not null)
                {
                    SliderH.Value = Math.Round(h); SliderS.Value = Math.Round(s * 100.0); SliderL.Value = Math.Round(l * 100.0);
                    ValH.Text = $"{Math.Round(h):F0}°"; ValS.Text = $"{Math.Round(s * 100.0):F0}%"; ValL.Text = $"{Math.Round(l * 100.0):F0}%";
                }
            }
            finally { _syncingEditor = false; }
            SetRoleColor(_activeColorRole, c);
            RecordColorInHistory(c);
        }
    }

    private void RgbSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingEditor || ValR is null) return;
        RecordSliderUndoIfNewGesture();
        byte r = (byte)Math.Clamp(Math.Round(SliderR.Value), 0, 255);
        byte g = (byte)Math.Clamp(Math.Round(SliderG.Value), 0, 255);
        byte b = (byte)Math.Clamp(Math.Round(SliderB.Value), 0, 255);
        Color c = Color.FromRgb(r, g, b);

        _syncingEditor = true;
        try
        {
            ValR.Text = r.ToString(); ValG.Text = g.ToString(); ValB.Text = b.ToString();
            ActiveColorPreview.Background = Frozen(c);
            EditorHexBox.Text = ThemeColorMath.ToHexRgb(c);
            UpdateHslReadout(c);
            var (h, s, l) = ThemeColorMath.RgbToHsl(c);
            if (SliderH is not null)
            {
                SliderH.Value = Math.Round(h); SliderS.Value = Math.Round(s * 100.0); SliderL.Value = Math.Round(l * 100.0);
                ValH.Text = $"{Math.Round(h):F0}°"; ValS.Text = $"{Math.Round(s * 100.0):F0}%"; ValL.Text = $"{Math.Round(l * 100.0):F0}%";
            }
        }
        finally { _syncingEditor = false; }
        SetRoleColor(_activeColorRole, c);
        RecordColorInHistory(c);
    }

    private void HslSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingEditor || ValH is null) return;
        RecordSliderUndoIfNewGesture();
        double h = Math.Clamp(SliderH.Value, 0.0, 360.0);
        double s = Math.Clamp(SliderS.Value / 100.0, 0.0, 1.0);
        double l = Math.Clamp(SliderL.Value / 100.0, 0.0, 1.0);
        Color c = ThemeColorMath.HslToRgb(h, s, l);

        _syncingEditor = true;
        try
        {
            ValH.Text = $"{Math.Round(h):F0}°"; ValS.Text = $"{Math.Round(s * 100.0):F0}%"; ValL.Text = $"{Math.Round(l * 100.0):F0}%";
            SliderR.Value = c.R; SliderG.Value = c.G; SliderB.Value = c.B;
            ValR.Text = c.R.ToString(); ValG.Text = c.G.ToString(); ValB.Text = c.B.ToString();
            ActiveColorPreview.Background = Frozen(c);
            EditorHexBox.Text = ThemeColorMath.ToHexRgb(c);
            UpdateHslReadout(c);
        }
        finally { _syncingEditor = false; }
        SetRoleColor(_activeColorRole, c);
        RecordColorInHistory(c);
    }

    private void MaterialSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingEditor || !IsLoaded || BorderIntensityVal is null || GlowIntensitySlider is null ||
            EditorOpacitySlider is null || CornerRadiusSlider is null || LivePreviewCheck is null)
            return;
        RecordSliderUndoIfNewGesture();
        _editingTheme.Palette.BorderIntensity = BorderIntensitySlider.Value / 100.0;
        _editingTheme.Palette.GlowIntensity = GlowIntensitySlider.Value / 100.0;
        _editingTheme.Palette.PanelOpacity = EditorOpacitySlider.Value / 100.0;
        _editingTheme.Palette.CornerRadius = CornerRadiusSlider.Value;
        if (EditorGlassSlider is not null) _editingTheme.Palette.GlassIntensity = EditorGlassSlider.Value / 100.0;
        if (EditorShadowSlider is not null) _editingTheme.Palette.ShadowIntensity = EditorShadowSlider.Value / 100.0;
        UpdateMaterialSliderTexts();
        if (LivePreviewCheck.IsChecked == true)
        {
            ThemeManager.Instance.BeginPreview(_editingTheme.Palette, transitionMs: 100);
        }
    }

    private void LivePreviewCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingEditor) return;
        if (LivePreviewCheck.IsChecked == true)
            ThemeManager.Instance.BeginPreview(_editingTheme.Palette, transitionMs: 220);
        else
            ThemeManager.Instance.ClearPreview(220);
    }

    private void BtnEditorCancelPreview_Click(object sender, RoutedEventArgs e)
    {
        ThemeManager.Instance.ClearPreview(240);
        LoadThemeIntoEditor(ThemeManager.Instance.SelectedTheme);
    }

    private void BtnEditorSave_Click(object sender, RoutedEventArgs e)
    {
        string name = string.IsNullOrWhiteSpace(EditorNameBox.Text) ? "Custom Theme" : EditorNameBox.Text.Trim();
        _editingTheme.Name = name;
        _editingTheme.DisplayNameTr = name;
        _editingTheme.DisplayNameEn = name;
        _editingTheme.Id = ThemeJsonValidator.SanitizeId(name, "custom-theme");

        try
        {
            var saved = ThemeManager.Instance.Repository.SaveCustomTheme(_editingTheme);
            ThemeManager.Instance.SelectTheme(saved.Id, persist: true, transitionMs: 280);
            LoadThemeIntoEditor(saved);
            RebuildGalleryCards();
            ShowStatus(LocalizationService.Instance.IsTurkish
                ? $"Özel tema kaydedildi ve uygulandı: {saved.Name}"
                : $"Custom theme saved and applied: {saved.Name}");
            ThemeAppliedNotification?.Invoke($"Tema · {saved.Name}");
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, isError: true);
        }
    }

    private void BtnEditorDuplicate_Click(object sender, RoutedEventArgs e)
    {
        var mgr = ThemeManager.Instance;
        string baseName = string.IsNullOrWhiteSpace(EditorNameBox.Text) ? mgr.SelectedTheme.Name : EditorNameBox.Text.Trim();
        var dup = mgr.Repository.DuplicateTheme(mgr.SelectedTheme.Id, $"{baseName} Copy");
        mgr.SelectTheme(dup.Id, persist: true, transitionMs: 260);
        LoadThemeIntoEditor(dup);
        RebuildGalleryCards();
        ShowStatus(LocalizationService.Instance.IsTurkish ? $"Tema çoğaltıldı: {dup.Name}" : $"Theme duplicated: {dup.Name}");
    }

    private void BtnEditorRename_Click(object sender, RoutedEventArgs e)
    {
        var mgr = ThemeManager.Instance;
        if (mgr.SelectedTheme.IsBuiltIn) return;
        string newName = EditorNameBox.Text.Trim();
        if (mgr.Repository.RenameCustomTheme(mgr.SelectedTheme.Id, newName))
        {
            RebuildGalleryCards();
            ShowStatus(LocalizationService.Instance.IsTurkish ? $"Tema yeniden adlandırıldı: {newName}" : $"Theme renamed: {newName}");
        }
    }

    private void BtnEditorDelete_Click(object sender, RoutedEventArgs e)
    {
        var mgr = ThemeManager.Instance;
        if (mgr.SelectedTheme.IsBuiltIn) return;
        string removedName = mgr.SelectedTheme.Name;
        if (mgr.Repository.DeleteCustomTheme(mgr.SelectedTheme.Id))
        {
            mgr.SelectTheme(BuiltInThemes.DefaultThemeId, persist: true, transitionMs: 280);
            LoadThemeIntoEditor(BuiltInThemes.Default);
            RebuildGalleryCards();
            ShowStatus(LocalizationService.Instance.IsTurkish ? $"Özel tema silindi: {removedName}" : $"Custom theme deleted: {removedName}");
        }
    }

    private void BtnResetDefault_Click(object sender, RoutedEventArgs e)
    {
        ThemeManager.Instance.ClearPreview(0);
        ThemeManager.Instance.SelectTheme(BuiltInThemes.DefaultThemeId, persist: true, transitionMs: 300);
        LoadThemeIntoEditor(BuiltInThemes.Default);
        RebuildGalleryCards();
        ShowStatus(LocalizationService.Instance.IsTurkish ? "Varsayılan Pistachio temasına dönüldü." : "Reset to default Pistachio theme.");
    }

    private void BtnImportJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "IK4RUS Theme Package (*.iktheme;*.json)|*.iktheme;*.json",
            Title = LocalizationService.Instance.IsTurkish ? "Tema Paketi İçe Aktar (.iktheme)" : "Import Theme Package (.iktheme)"
        };
        if (dlg.ShowDialog() != true) return;

        var res = ThemeManager.Instance.Repository.ImportFromFile(dlg.FileName);
        if (res.IsValid && res.SanitizedTheme is not null)
        {
            ThemeManager.Instance.SelectTheme(res.SanitizedTheme.Id, persist: true, transitionMs: 300);
            RebuildGalleryCards();
            ShowStatus(LocalizationService.Instance.IsTurkish
                ? $"Tema içe aktarıldı: {res.SanitizedTheme.Name}"
                : $"Theme imported: {res.SanitizedTheme.Name}");
        }
        else
        {
            ShowStatus(res.ErrorMessage, isError: true);
        }
    }

    private void BtnExportJson_Click(object sender, RoutedEventArgs e)
    {
        var current = ThemeManager.Instance.SelectedTheme;
        var dlg = new SaveFileDialog
        {
            Filter = "IK4RUS Theme Package (*.iktheme)|*.iktheme|JSON (*.json)|*.json",
            FileName = $"{current.Id}.iktheme",
            Title = LocalizationService.Instance.IsTurkish ? "Tema Paketi Dışa Aktar (.iktheme)" : "Export Theme Package (.iktheme)"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            ThemeManager.Instance.Repository.ExportToFile(current.Id, dlg.FileName);
            ShowStatus(LocalizationService.Instance.IsTurkish
                ? $"Tema dışa aktarıldı: {System.IO.Path.GetFileName(dlg.FileName)}"
                : $"Theme exported: {System.IO.Path.GetFileName(dlg.FileName)}");
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, isError: true);
        }
    }

    private void AlbumSyncScopeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingDynamicControls) return;
        if (AlbumSyncScopeCombo.SelectedItem is ScopeOption opt)
        {
            ThemeManager.Instance.ConfigureAlbumSync(opt.Scope, persist: true);
        }
    }

    private async void WallpaperSyncCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingDynamicControls) return;
        bool enabled = WallpaperSyncCheck.IsChecked == true;
        bool follow = WallpaperFollowMonitorCheck.IsChecked == true;
        await ThemeManager.Instance.ConfigureWallpaperSyncAsync(enabled, follow, persist: true);
        if (enabled)
        {
            string? wp = ThemeManager.Instance.LastWallpaperPath;
            ShowStatus(!string.IsNullOrEmpty(wp)
                ? (LocalizationService.Instance.IsTurkish ? $"Duvar kâğıdı senkronize edildi: {System.IO.Path.GetFileName(wp)}" : $"Synced wallpaper: {System.IO.Path.GetFileName(wp)}")
                : (LocalizationService.Instance.IsTurkish ? "Masaüstü duvar kâğıdı yolu okunamadı; seçili tema korunuyor." : "Could not read desktop wallpaper path; keeping selected theme."),
                isError: string.IsNullOrEmpty(wp));
        }
    }

    private async void BtnRefreshWallpaper_Click(object sender, RoutedEventArgs e)
    {
        bool ok = await ThemeManager.Instance.RefreshWallpaperSyncAsync(transitionMs: 360);
        ShowStatus(ok
            ? (LocalizationService.Instance.IsTurkish ? "Duvar kâğıdı renkleri güncellendi." : "Wallpaper colors refreshed.")
            : (LocalizationService.Instance.IsTurkish ? "Wallpaper Sync kapalı veya duvar kâğıdı erişilemiyor." : "Wallpaper Sync is off or wallpaper is inaccessible."),
            isError: !ok);
    }

    private void RefreshDayNightThemeCombos()
    {
        if (DayThemeCombo is null || NightThemeCombo is null) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        var items = ThemeManager.Instance.Repository.GetAllThemes()
            .Select(t => new ComboOption<string>(t.Id, t.GetDisplayName(tr)))
            .ToList();
        DayThemeCombo.ItemsSource = items;
        NightThemeCombo.ItemsSource = items;
        DayThemeCombo.SelectedValue = ThemeManager.Instance.DayThemeId;
        NightThemeCombo.SelectedValue = ThemeManager.Instance.NightThemeId;
        if (DayHourCombo is not null) DayHourCombo.SelectedValue = ThemeManager.Instance.DayStartHour;
        if (NightHourCombo is not null) NightHourCombo.SelectedValue = ThemeManager.Instance.NightStartHour;
        UpdateTimeScheduleLabels();
    }

    private void UpdateTimeScheduleLabels()
    {
        if (LblTimeThemeDesc is null) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        int dayH = DayHourCombo?.SelectedValue is int dh ? dh : ThemeManager.Instance.DayStartHour;
        int nightH = NightHourCombo?.SelectedValue is int nh ? nh : ThemeManager.Instance.NightStartHour;
        LblTimeThemeDesc.Text = tr
            ? $"{dayH:D2}:00 gündüz / {nightH:D2}:00 gece temaları arasında otomatik geçiş yapar"
            : $"Automatically switches between Day ({dayH:D2}:00) and Night ({nightH:D2}:00) themes";
        LblDayTheme.Text = tr ? "Gündüz Teması" : "Day Theme";
        LblNightTheme.Text = tr ? "Gece Teması" : "Night Theme";
        if (LblDayHour is not null) LblDayHour.Text = tr ? "Saat" : "Hour";
        if (LblNightHour is not null) LblNightHour.Text = tr ? "Saat" : "Hour";
    }

    public void ApplyTimeBasedSchedule(bool enabled, string? dayThemeId, string? nightThemeId, int dayStartHour, int nightStartHour)
    {
        _syncingDynamicControls = true;
        try
        {
            TimeBasedThemeCheck.IsChecked = enabled;
            if (!string.IsNullOrWhiteSpace(dayThemeId)) DayThemeCombo.SelectedValue = dayThemeId;
            if (!string.IsNullOrWhiteSpace(nightThemeId)) NightThemeCombo.SelectedValue = nightThemeId;
            DayHourCombo.SelectedValue = Math.Clamp(dayStartHour, 4, 12);
            NightHourCombo.SelectedValue = Math.Clamp(nightStartHour, 15, 23);
            UpdateTimeScheduleLabels();
        }
        finally
        {
            _syncingDynamicControls = false;
        }
        ThemeManager.Instance.ConfigureTimeBasedTheme(
            enabled,
            DayThemeCombo.SelectedValue as string,
            NightThemeCombo.SelectedValue as string,
            DayHourCombo.SelectedValue is int dh ? dh : ThemeManager.Instance.DayStartHour,
            NightHourCombo.SelectedValue is int nh ? nh : ThemeManager.Instance.NightStartHour,
            persist: true);
    }

    private void WindowsAccentSyncCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingDynamicControls) return;
        bool enabled = WindowsAccentSyncCheck.IsChecked == true;
        bool ok = ThemeManager.Instance.ConfigureWindowsAccentSync(enabled, persist: true);
        if (enabled)
        {
            ShowStatus(ok
                ? (LocalizationService.Instance.IsTurkish ? "Windows vurgu rengi senkronize edildi." : "Synced Windows DWM accent color.")
                : (LocalizationService.Instance.IsTurkish ? "Windows vurgu rengi okunamadı; seçili tema korunuyor." : "Could not read Windows accent color; keeping selected theme."),
                isError: !ok);
        }
    }

    private void TimeBasedTheme_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingDynamicControls || !IsInitialized) return;
        bool enabled = TimeBasedThemeCheck.IsChecked == true;
        string? dayId = DayThemeCombo.SelectedValue as string;
        string? nightId = NightThemeCombo.SelectedValue as string;
        int dayH = DayHourCombo?.SelectedValue is int dh ? dh : ThemeManager.Instance.DayStartHour;
        int nightH = NightHourCombo?.SelectedValue is int nh ? nh : ThemeManager.Instance.NightStartHour;
        UpdateTimeScheduleLabels();
        ThemeManager.Instance.ConfigureTimeBasedTheme(enabled, dayId, nightId, dayH, nightH, persist: true);
    }

    private void UpdateStudio2SliderTexts()
    {
        if (FontScaleVal is not null) FontScaleVal.Text = $"{Math.Round(FontScaleSlider.Value):F0}%";
        if (ShadowIntVal is not null) ShadowIntVal.Text = $"{Math.Round(ShadowIntSlider.Value):F0}%";
        if (GlassIntVal is not null) GlassIntVal.Text = $"{Math.Round(GlassIntSlider.Value):F0}%";
    }

    public void ApplyStudio2Inputs(
        bool oledPureBlack,
        bool gradientAccent,
        string fontFamily,
        double fontScale,
        string iconStyle,
        double shadowIntensity,
        double glassIntensity,
        string animationStyle,
        int transitionMs = 140)
    {
        _syncingDynamicControls = true;
        try
        {
            OledBlackCheck.IsChecked = oledPureBlack;
            GradientAccentCheck.IsChecked = gradientAccent;
            FontFamilyCombo.SelectedItem = fontFamily;
            FontScaleSlider.Value = Math.Round(Math.Clamp(fontScale, 0.85, 1.25) * 100.0);
            IconStyleCombo.SelectedItem = iconStyle;
            ShadowIntSlider.Value = Math.Round(Math.Clamp(shadowIntensity, 0.0, 1.0) * 100.0);
            GlassIntSlider.Value = Math.Round(Math.Clamp(glassIntensity, 0.0, 1.0) * 100.0);
            AnimStyleCombo.SelectedItem = animationStyle;
            UpdateStudio2SliderTexts();
        }
        finally
        {
            _syncingDynamicControls = false;
        }
        PushStudio2ToManager(transitionMs);
    }

    private void Studio2Pref_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingDynamicControls || !IsInitialized) return;
        PushStudio2ToManager();
    }

    private void Studio2Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingDynamicControls || !IsInitialized) return;
        UpdateStudio2SliderTexts();
        PushStudio2ToManager();
    }

    private void PushStudio2ToManager(int transitionMs = 140)
    {
        ThemeManager.Instance.ConfigureStudio2Preferences(
            oledPureBlack: OledBlackCheck.IsChecked == true,
            useGradientAccent: GradientAccentCheck.IsChecked == true,
            fontFamily: FontFamilyCombo.SelectedItem as string ?? "Inter",
            fontScale: FontScaleSlider.Value / 100.0,
            iconStyle: IconStyleCombo.SelectedItem as string ?? "Outline",
            shadowIntensity: ShadowIntSlider.Value / 100.0,
            glassIntensity: GlassIntSlider.Value / 100.0,
            animationStyle: AnimStyleCombo.SelectedItem as string ?? "Balanced",
            persist: true,
            transitionMs: transitionMs);
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
