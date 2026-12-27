using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.ControlCenter;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Controls;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Shell.DynamicCore;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Shell.DesktopCanvas;

// ==================== 03 — WEATHER (MANUAL CITY SEARCH, MULTI SAVED CITIES, ICONS, OFFLINE CACHE + ATTRIBUTION) ====================
internal sealed class WeatherWidgetView : IWidgetView
{
    private readonly StackPanel _root = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly DockPanel _topBar = new() { LastChildFill = false };
    private readonly TextBlock _city = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _modeBtn;
    private readonly Button _searchToggleBtn;
    private readonly Button _cityCycleBtn;
    private readonly Button _refreshBtn;
    private readonly StackPanel _citySearchPanel = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 2) };
    private readonly TextBox _citySearchBox;
    private readonly WrapPanel _cityResultsPanel = new() { Margin = new Thickness(0, 3, 0, 0) };
    private readonly WrapPanel _savedCitiesBar = new() { Margin = new Thickness(0, 3, 0, 2) };
    private readonly StackPanel _tempRow = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock _weatherIcon = new() { FontSize = 22, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _temp = new() { FontSize = 26, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _condition = new() { FontSize = 11.5, FontWeight = FontWeights.Medium };
    private readonly TextBlock _meta = new() { FontSize = 10.5, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly WeatherService _weather;
    private readonly Ik4rusServiceHub _hub;
    private WidgetInstanceConfig _cfg;
    private int _forecastViewMode; // 0 = Now, 1 = Hourly, 2 = 7-Day
    private WeatherSnapshot? _lastSnapshot;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _cfg.InstanceId;
    public string WidgetTypeId => "weather";
    public FrameworkElement RootElement => _root;
    public IReadOnlyList<string> SavedCities => ParseSavedCities();
    public string ActiveCityName => _cfg.CustomSettings.GetValueOrDefault("city") ?? WeatherService.BuiltInCityCatalog[0].Name;

    public WeatherWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _cfg = config;
        _hub = hub;
        _weather = hub.Weather;

        _modeBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Anlık", "Now"), WidgetUiFactory.L("Görünüm: Anlık / Saatlik / 7 Gün", "View: Now / Hourly / 7-Day"), 9.0);
        _modeBtn.Click += (_, _) => { _forecastViewMode = (_forecastViewMode + 1) % 3; UpdateForecastModeButton(); if (_lastSnapshot is not null) Render(_lastSnapshot); };
        _searchToggleBtn = WidgetUiFactory.MakeMiniButton("⌕", WidgetUiFactory.L("Şehir ara / kaydet", "Search & save cities"), 10);
        _searchToggleBtn.Click += (_, _) =>
        {
            _citySearchPanel.Visibility = _citySearchPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (_citySearchPanel.Visibility == Visibility.Visible) { RefreshCitySearchResults(); _citySearchBox?.Focus(); }
        };
        _cityCycleBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Şehir", "City"), WidgetUiFactory.L("Kayıtlı/katalog şehir değiştir", "Switch city"), 9.5);
        _cityCycleBtn.Click += (_, _) => CycleCity();
        _refreshBtn = WidgetUiFactory.MakeMiniButton("↻", WidgetUiFactory.L("Yenile", "Refresh"), 10);
        _refreshBtn.Click += (_, _) => _ = RefreshFromServiceAsync(force: true);

        DockPanel.SetDock(_city, Dock.Left);
        DockPanel.SetDock(_refreshBtn, Dock.Right);
        DockPanel.SetDock(_cityCycleBtn, Dock.Right);
        DockPanel.SetDock(_searchToggleBtn, Dock.Right);
        DockPanel.SetDock(_modeBtn, Dock.Right);
        _topBar.Children.Add(_city);
        _topBar.Children.Add(_refreshBtn);
        _topBar.Children.Add(_cityCycleBtn);
        _topBar.Children.Add(_searchToggleBtn);
        _topBar.Children.Add(_modeBtn);

        string searchPh = WidgetUiFactory.L("Şehir ara (Balıkesir, Ankara...)", "Search city (Balıkesir, Ankara...)");
        _citySearchBox = WidgetUiFactory.MakeInputBox(searchPh, 10.5);
        _citySearchBox.TextChanged += (_, _) => RefreshCitySearchResults();
        _citySearchPanel.Children.Add(WidgetUiFactory.WrapWithPlaceholder(_citySearchBox, searchPh));
        _citySearchPanel.Children.Add(_cityResultsPanel);

        _tempRow.Children.Add(_weatherIcon);
        _tempRow.Children.Add(_temp);

        _root.Children.Add(_topBar);
        _root.Children.Add(_citySearchPanel);
        _root.Children.Add(_savedCitiesBar);
        _root.Children.Add(_tempRow);
        _root.Children.Add(_condition);
        _root.Children.Add(_meta);

        _weather.WeatherUpdated += OnUpdated;
        LocalizationService.Instance.LanguageChanged += OnLangChanged;
        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        RebuildSavedCitiesBar();
        RefreshCached();
    }

    private void OnLangChanged() => _root.Dispatcher.BeginInvoke(RefreshCached);

    private List<string> ParseSavedCities()
    {
        string raw = _cfg.CustomSettings.GetValueOrDefault("savedCities") ?? string.Empty;
        var list = raw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        string active = ActiveCityName;
        if (!list.Any(c => LocalizationService.FoldTurkish(c) == LocalizationService.FoldTurkish(active)))
            list.Insert(0, active);
        return list;
    }

    private void PersistSavedCities(List<string> cities, string activeCity)
    {
        _cfg.CustomSettings["city"] = activeCity;
        _cfg.CustomSettings["savedCities"] = string.Join('|', cities.Take(6));
        var stored = _hub.WidgetLayout.ActiveLayout.Widgets.FirstOrDefault(w => w.InstanceId.Equals(_cfg.InstanceId, StringComparison.OrdinalIgnoreCase));
        if (stored is not null)
        {
            stored.CustomSettings["city"] = activeCity;
            stored.CustomSettings["savedCities"] = _cfg.CustomSettings["savedCities"];
            _hub.WidgetLayout.SaveLayout(_hub.WidgetLayout.ActiveLayout);
        }
    }

    public bool SelectAndSaveCity(string cityName)
    {
        var match = WeatherService.SearchBuiltInCities(cityName).FirstOrDefault();
        if (match is null) return false;
        var saved = ParseSavedCities();
        if (!saved.Any(c => LocalizationService.FoldTurkish(c) == LocalizationService.FoldTurkish(match.Name)))
            saved.Add(match.Name);
        PersistSavedCities(saved, match.Name);
        RebuildSavedCitiesBar();
        RefreshCached();
        if (_weather.NetworkEnabled) _ = RefreshFromServiceAsync(force: false);
        return true;
    }

    public bool RemoveSavedCity(string cityName)
    {
        var saved = ParseSavedCities();
        if (saved.Count <= 1) return false;
        int removed = saved.RemoveAll(c => LocalizationService.FoldTurkish(c) == LocalizationService.FoldTurkish(cityName));
        if (removed == 0) return false;
        string nextActive = saved.Any(c => LocalizationService.FoldTurkish(c) == LocalizationService.FoldTurkish(ActiveCityName))
            ? ActiveCityName
            : saved[0];
        PersistSavedCities(saved, nextActive);
        RebuildSavedCitiesBar();
        RefreshCached();
        return true;
    }

    private void RefreshCitySearchResults()
    {
        _cityResultsPanel.Children.Clear();
        var matches = WeatherService.SearchBuiltInCities(_citySearchBox.Text).Take(6);
        foreach (var c in matches)
        {
            string cityName = c.Name;
            var btn = WidgetUiFactory.MakeMiniButton("+ " + cityName, null, 9.5);
            WidgetUiFactory.StyleButton(btn, _theme);
            btn.Margin = new Thickness(0, 0, 3, 2);
            btn.Click += (_, _) =>
            {
                SelectAndSaveCity(cityName);
                _citySearchPanel.Visibility = Visibility.Collapsed;
            };
            _cityResultsPanel.Children.Add(btn);
        }
    }

    private void RebuildSavedCitiesBar()
    {
        _savedCitiesBar.Children.Clear();
        var saved = ParseSavedCities();
        if (saved.Count <= 1)
        {
            _savedCitiesBar.Visibility = Visibility.Collapsed;
            return;
        }
        _savedCitiesBar.Visibility = Visibility.Visible;
        foreach (string c in saved)
        {
            string cityName = c;
            bool isActive = LocalizationService.FoldTurkish(cityName) == LocalizationService.FoldTurkish(ActiveCityName);
            var chip = WidgetUiFactory.MakeMiniButton(cityName, WidgetUiFactory.L("Şehri seç (sağ tık: kaldır)", "Select city (right-click: remove)"), 9);
            chip.Padding = new Thickness(5, 1, 5, 1);
            chip.Margin = new Thickness(0, 0, 3, 2);
            WidgetUiFactory.StyleButton(chip, _theme, isActive: isActive);
            chip.Click += (_, _) => SelectAndSaveCity(cityName);
            chip.MouseRightButtonUp += (_, e) => { e.Handled = true; RemoveSavedCity(cityName); };
            _savedCitiesBar.Children.Add(chip);
        }
    }

    private void UpdateForecastModeButton()
    {
        _modeBtn.Content = _forecastViewMode switch
        {
            1 => WidgetUiFactory.L("Saatlik", "Hourly"),
            2 => WidgetUiFactory.L("7 Gün", "7-Day"),
            _ => WidgetUiFactory.L("Anlık", "Now")
        };
        WidgetUiFactory.StyleButton(_modeBtn, _theme, isActive: _forecastViewMode > 0);
    }

    public void CycleCity()
    {
        var saved = ParseSavedCities();
        if (saved.Count > 1)
        {
            int curIdx = saved.FindIndex(c => LocalizationService.FoldTurkish(c) == LocalizationService.FoldTurkish(ActiveCityName));
            SelectAndSaveCity(saved[(curIdx + 1) % saved.Count]);
            return;
        }
        var cities = WeatherService.BuiltInCityCatalog;
        string current = ActiveCityName;
        int idx = -1;
        for (int i = 0; i < cities.Count; i++)
        {
            if (LocalizationService.FoldTurkish(cities[i].Name) == LocalizationService.FoldTurkish(current))
            {
                idx = i;
                break;
            }
        }
        var next = cities[(idx + 1) % cities.Count];
        PersistSavedCities([next.Name], next.Name);
        RebuildSavedCitiesBar();
        RefreshCached();
        if (_weather.NetworkEnabled) _ = RefreshFromServiceAsync(force: false);
    }

    public async Task RefreshFromServiceAsync(bool force)
    {
        var cities = WeatherService.BuiltInCityCatalog;
        string cityName = ActiveCityName;
        var cityCfg = cities.FirstOrDefault(c => LocalizationService.FoldTurkish(c.Name) == LocalizationService.FoldTurkish(cityName)) ?? cities[0];
        var snap = await _weather.GetWeatherAsync(cityCfg, forceRefresh: force);
        await _root.Dispatcher.InvokeAsync(() =>
        {
            if (snap is not null) Render(snap);
            else RefreshCached();
        });
    }

    private void OnUpdated(WeatherSnapshot snap)
    {
        if (LocalizationService.FoldTurkish(snap.CityName) == LocalizationService.FoldTurkish(ActiveCityName))
            _root.Dispatcher.BeginInvoke(() => Render(snap));
    }

    private void RefreshCached()
    {
        string cityName = ActiveCityName;
        var cached = _weather.GetCached(cityName);
        if (cached is not null) Render(cached);
        else
        {
            _city.Text = cityName.ToUpperInvariant();
            _weatherIcon.Text = "☁";
            _temp.Text = "--°C";
            _condition.Text = _weather.NetworkEnabled
                ? WidgetUiFactory.L("Güncellenmeye hazır", "Ready to refresh")
                : WidgetUiFactory.L("Çevrimdışı (Ağ kapalı)", "Offline (Network disabled)");
            _meta.Text = WeatherService.AttributionText;
        }
    }

    private void Render(WeatherSnapshot s)
    {
        _lastSnapshot = s;
        string cacheTag = s.IsFromOfflineCache ? $" · {s.UpdatedUtc.ToLocalTime():HH:mm}" : "";
        _city.Text = $"{s.CityName.ToUpperInvariant()}{cacheTag}";
        _weatherIcon.Text = ResolveWeatherGlyph(s.WeatherCode);
        _temp.Text = $"{s.TemperatureC:F1}°C";
        _condition.Text = DecodeWmoCode(s.WeatherCode);

        if (_forecastViewMode == 1 && s.Hourly is { Count: > 0 })
        {
            string hourlyLine = string.Join(" · ", s.Hourly.Take(4).Select(h => $"{h.TimeUtc.ToLocalTime():HH:mm} {h.TemperatureC:F0}°"));
            _meta.Text = $"{hourlyLine}\n{s.Attribution}";
            return;
        }
        if (_forecastViewMode == 2 && s.Daily7Day is { Count: > 0 })
        {
            string dailyLine = string.Join(" · ", s.Daily7Day.Take(4).Select(d => $"{d.DateUtc.ToLocalTime():ddd} {d.TempMinC:F0}/{d.TempMaxC:F0}°"));
            _meta.Text = $"{dailyLine}\n{s.Attribution}";
            return;
        }

        string uv = s.UvIndex.HasValue ? $" · UV {s.UvIndex.Value:F1}" : string.Empty;
        string sun = s.SunriseUtc.HasValue && s.SunsetUtc.HasValue
            ? $" · ☀ {s.SunriseUtc.Value.ToLocalTime():HH:mm}/{s.SunsetUtc.Value.ToLocalTime():HH:mm}"
            : string.Empty;
        _meta.Text = WidgetUiFactory.IsTr
            ? $"Hissedilen {s.FeelsLikeC:F0}° · Nem %{s.HumidityPercent} · Rüzgar {s.WindSpeedKmh:F0} km/s · Yağış %{s.PrecipitationProbabilityPercent}{uv}{sun}\n{s.Attribution}"
            : $"Feels {s.FeelsLikeC:F0}° · Hum {s.HumidityPercent}% · Wind {s.WindSpeedKmh:F0} km/h · Precip {s.PrecipitationProbabilityPercent}%{uv}{sun}\n{s.Attribution}";
    }

    private static string ResolveWeatherGlyph(int code) => code switch
    {
        0 => "☀",
        1 or 2 or 3 => "⛅",
        45 or 48 => "〰",
        51 or 53 or 55 or 61 or 63 or 65 => "☂",
        71 or 73 or 75 => "❄",
        95 or 96 or 99 => "⚡",
        _ => "☁"
    };

    private static string DecodeWmoCode(int code) => code switch
    {
        0 => WidgetUiFactory.L("Açık", "Clear"),
        1 or 2 or 3 => WidgetUiFactory.L("Parçalı Bulutlu", "Partly Cloudy"),
        45 or 48 => WidgetUiFactory.L("Sisli", "Foggy"),
        51 or 53 or 55 or 61 or 63 or 65 => WidgetUiFactory.L("Yağmurlu", "Rain"),
        71 or 73 or 75 => WidgetUiFactory.L("Karlı", "Snow"),
        95 or 96 or 99 => WidgetUiFactory.L("Fırtınalı", "Thunderstorm"),
        _ => WidgetUiFactory.L("Bulutlu", "Cloudy")
    };

    public void ApplyConfig(WidgetInstanceConfig config) { _cfg = config; RebuildSavedCitiesBar(); RefreshCached(); }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _city.Foreground = _theme.Accent;
        _weatherIcon.Foreground = _theme.Accent;
        _temp.Foreground = _theme.PrimaryText;
        _condition.Foreground = _theme.PrimaryText;
        _meta.Foreground = _theme.SecondaryText;
        WidgetUiFactory.StyleInputBox(_citySearchBox, _theme);
        WidgetUiFactory.StyleButton(_modeBtn, _theme, isActive: _forecastViewMode > 0);
        WidgetUiFactory.StyleButton(_searchToggleBtn, _theme);
        WidgetUiFactory.StyleButton(_cityCycleBtn, _theme);
        WidgetUiFactory.StyleButton(_refreshBtn, _theme);
        RebuildSavedCitiesBar();
    }

    public void Pause() { }
    public void Resume() => RefreshCached();
    public void Dispose()
    {
        _weather.WeatherUpdated -= OnUpdated;
        LocalizationService.Instance.LanguageChanged -= OnLangChanged;
    }
}


// ==================== 14 — APP DOCK (REAL ICONS, LAUNCH, DRAG-DROP ADD/REORDER, CONTEXT MENU, RUNNING DOT) ====================
internal sealed class AppDockWidgetView : IWidgetView
{
    private const string DragFormatKey = "IK4RUS.AppDock.Index";

    private readonly Grid _root = new() { AllowDrop = true };
    private readonly DockPanel _headerRow = new() { LastChildFill = false, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 9.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _addBtn;
    private readonly WrapPanel _itemsPanel = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly AppDockStore _store;
    private readonly IDisposable _runningSub;
    private readonly string _id;
    private readonly Dictionary<string, Ellipse> _runningDots = new(StringComparer.OrdinalIgnoreCase);

    private Point _dragOrigin;
    private int _dragSourceIndex = -1;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "app-dock";
    public FrameworkElement RootElement => _root;
    public int RenderedTileCount => _itemsPanel.Children.Count;

    public AppDockWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _store = hub.AppDock;

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _header.Text = "APP DOCK";
        _addBtn = WidgetUiFactory.MakeMiniButton("+", WidgetUiFactory.L("Uygulama ekle (.exe / .lnk)", "Add application (.exe / .lnk)"), 10);
        _addBtn.Click += (_, _) => BrowseAndAddApp();
        DockPanel.SetDock(_header, Dock.Left);
        DockPanel.SetDock(_addBtn, Dock.Right);
        _headerRow.Children.Add(_header);
        _headerRow.Children.Add(_addBtn);
        Grid.SetRow(_headerRow, 0);
        _root.Children.Add(_headerRow);

        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _itemsPanel };
        Grid.SetRow(scroll, 1);
        _root.Children.Add(scroll);

        _root.DragOver += OnRootDragOver;
        _root.Drop += OnRootDrop;
        _store.EntriesChanged += OnEntriesChanged;

        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        RebuildTiles();
        _runningSub = hub.WidgetRenderScheduler.Schedule(_id + ":running", 5000, () => _root.Dispatcher.BeginInvoke(RefreshRunningIndicators), config.IsVisible);
    }

    public AppDockEntry AddEntryFromPath(string path) => _store.AddFromPath(path);
    public bool ReorderEntries(int fromIndex, int toIndex) => _store.Reorder(fromIndex, toIndex);
    public bool RemoveEntry(string id) => _store.Remove(id);
    public bool TogglePinEntry(string id) => _store.ToggleFavorite(id);

    private void BrowseAndAddApp()
    {
        var dlg = new OpenFileDialog
        {
            Title = WidgetUiFactory.L("Uygulama seç", "Select application"),
            Filter = "Applications (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FileName))
            _store.AddFromPath(dlg.FileName);
    }

    private void OnRootDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DragFormatKey))
            e.Effects = DragDropEffects.Copy | DragDropEffects.Move;
        else
            e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private void OnRootDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (string f in files.Take(12))
            {
                if (File.Exists(f)) _store.AddFromPath(f);
            }
            e.Handled = true;
        }
    }

    private void OnEntriesChanged() => _root.Dispatcher.BeginInvoke(RebuildTiles);

    private void RebuildTiles()
    {
        _itemsPanel.Children.Clear();
        _runningDots.Clear();

        var entries = _store.Entries;
        if (entries.Count == 0)
        {
            _itemsPanel.Children.Add(new TextBlock
            {
                Text = WidgetUiFactory.L("Uygulama sürükleyin veya + ile ekleyin", "Drop apps here or click + to add"),
                FontSize = 11.5,
                Foreground = _theme.MutedText
            });
            return;
        }

        for (int i = 0; i < entries.Count; i++)
        {
            int idx = i;
            var entry = entries[i];
            var scale = new ScaleTransform(1.0, 1.0);
            var tile = new Border
            {
                Width = 58,
                Padding = new Thickness(4, 5, 4, 4),
                Margin = new Thickness(0, 0, 6, 4),
                CornerRadius = new CornerRadius(10),
                Background = _theme.ElevatedSurface,
                BorderBrush = entry.IsFavorite ? _theme.Accent : _theme.Border,
                BorderThickness = new Thickness(entry.IsFavorite ? 1.2 : 1.0),
                Cursor = Cursors.Hand,
                AllowDrop = true,
                ToolTip = $"{entry.DisplayName}\n{entry.TargetPath}",
                RenderTransform = scale,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };

            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };

            // Real original application icon extracted asynchronously via IconExtractor
            var iconHost = new Grid { Width = 28, Height = 28, Margin = new Thickness(0, 0, 0, 3) };
            var fallbackIcon = WidgetUiFactory.MakeVectorIcon("IconApp", 20, _theme.SecondaryText);
            var img = new Image { Width = 28, Height = 28, Stretch = Stretch.Uniform };
            iconHost.Children.Add(fallbackIcon);
            iconHost.Children.Add(img);
            LoadIconAsync(entry.TargetPath, img, fallbackIcon);

            var label = new TextBlock
            {
                Text = entry.DisplayName,
                FontSize = 9.5,
                Foreground = _theme.PrimaryText,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 50
            };

            var runDot = new Ellipse
            {
                Width = 4.5,
                Height = 4.5,
                Fill = _theme.Accent,
                Margin = new Thickness(0, 2, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Visibility = AppDockStore.IsEntryRunning(entry) ? Visibility.Visible : Visibility.Hidden
            };
            _runningDots[entry.Id] = runDot;

            stack.Children.Add(iconHost);
            stack.Children.Add(label);
            stack.Children.Add(runDot);
            tile.Child = stack;

            // Hover zoom
            tile.MouseEnter += (_, _) =>
            {
                tile.Background = _theme.HoverSurface;
                if (!MotionEngine.IsReducedMotionActive) { scale.ScaleX = 1.07; scale.ScaleY = 1.07; }
            };
            tile.MouseLeave += (_, _) =>
            {
                tile.Background = _theme.ElevatedSurface;
                scale.ScaleX = 1.0; scale.ScaleY = 1.0;
            };

            // Click to launch + Drag-and-Drop reorder
            tile.MouseLeftButtonDown += (_, e) => { _dragOrigin = e.GetPosition(_root); _dragSourceIndex = idx; };
            tile.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || _dragSourceIndex != idx) return;
                var pos = e.GetPosition(_root);
                if (Math.Abs(pos.X - _dragOrigin.X) > 6 || Math.Abs(pos.Y - _dragOrigin.Y) > 6)
                {
                    var data = new DataObject(DragFormatKey, idx);
                    DragDrop.DoDragDrop(tile, data, DragDropEffects.Move);
                    _dragSourceIndex = -1;
                }
            };
            tile.MouseLeftButtonUp += (_, _) =>
            {
                if (_dragSourceIndex == idx)
                {
                    _dragSourceIndex = -1;
                    AppDockStore.LaunchEntry(entry);
                }
            };
            tile.Drop += (_, e) =>
            {
                if (e.Data.GetDataPresent(DragFormatKey) && e.Data.GetData(DragFormatKey) is int fromIdx && fromIdx != idx)
                {
                    _store.Reorder(fromIdx, idx);
                    e.Handled = true;
                }
            };

            // Context menu: Launch, Pin/Unpin, Move Left/Right, Remove
            var menu = new ContextMenu();
            var mOpen = new MenuItem { Header = WidgetUiFactory.L("Başlat", "Launch") };
            mOpen.Click += (_, _) => AppDockStore.LaunchEntry(entry);
            var mPin = new MenuItem { Header = entry.IsFavorite ? WidgetUiFactory.L("Sabitlemeyi Kaldır", "Unpin") : WidgetUiFactory.L("Sabitle", "Pin") };
            mPin.Click += (_, _) => _store.ToggleFavorite(entry.Id);
            var mLeft = new MenuItem { Header = WidgetUiFactory.L("Sola Taşı", "Move Left"), IsEnabled = idx > 0 };
            mLeft.Click += (_, _) => _store.Reorder(idx, idx - 1);
            var mRight = new MenuItem { Header = WidgetUiFactory.L("Sağa Taşı", "Move Right"), IsEnabled = idx < entries.Count - 1 };
            mRight.Click += (_, _) => _store.Reorder(idx, idx + 1);
            var mRemove = new MenuItem { Header = WidgetUiFactory.L("Kaldır", "Remove") };
            mRemove.Click += (_, _) => _store.Remove(entry.Id);
            menu.Items.Add(mOpen);
            menu.Items.Add(mPin);
            menu.Items.Add(new Separator());
            menu.Items.Add(mLeft);
            menu.Items.Add(mRight);
            menu.Items.Add(new Separator());
            menu.Items.Add(mRemove);
            tile.ContextMenu = menu;

            _itemsPanel.Children.Add(tile);
        }
    }

    private void LoadIconAsync(string path, Image target, UIElement fallback)
    {
        if (IconExtractor.TryGetCached(path, 64, out var cached) && cached is not null)
        {
            target.Source = cached;
            fallback.Visibility = Visibility.Collapsed;
            return;
        }
        _ = IconExtractor.GetIconAsync(path, 64).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result is not null)
            {
                _root.Dispatcher.BeginInvoke(() =>
                {
                    target.Source = t.Result;
                    fallback.Visibility = Visibility.Collapsed;
                });
            }
        }, TaskScheduler.Default);
    }

    private void RefreshRunningIndicators()
    {
        foreach (var entry in _store.Entries)
        {
            if (_runningDots.TryGetValue(entry.Id, out var dot))
                dot.Visibility = AppDockStore.IsEntryRunning(entry) ? Visibility.Visible : Visibility.Hidden;
        }
    }

    public void ApplyConfig(WidgetInstanceConfig config)
    {
        bool vertical = string.Equals(config.CustomSettings.GetValueOrDefault("orientation"), "vertical", StringComparison.OrdinalIgnoreCase);
        _itemsPanel.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
    }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        WidgetUiFactory.StyleButton(_addBtn, _theme);
        RebuildTiles();
    }

    public void Pause() { }
    public void Resume() => RefreshRunningIndicators();
    public void Dispose()
    {
        _store.EntriesChanged -= OnEntriesChanged;
        _runningSub.Dispose();
    }
}


// ==================== 15 — QUICK FOLDERS (OPEN, ADD/REMOVE, DRAG-DROP, RENAME, CUSTOM ICON, PREVIEW) ====================
internal sealed class QuickFoldersWidgetView : IWidgetView
{
    private readonly Grid _root = new() { AllowDrop = true };
    private readonly DockPanel _headerRow = new() { LastChildFill = false, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _addBtn;
    private readonly StackPanel _renameRow = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBox _renameBox;
    private readonly Button _renameSaveBtn;
    private readonly StackPanel _list = new();
    private readonly QuickFoldersStore _store;
    private readonly string _id;

    private string? _renamingFolderId;
    private string? _previewFolderId;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "quick-folders";
    public FrameworkElement RootElement => _root;
    public int RenderedFolderCount => _store.Folders.Count;

    public QuickFoldersWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _store = hub.QuickFolders;

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _header.Text = WidgetUiFactory.L("HIZLI KLASÖRLER", "QUICK FOLDERS");
        _addBtn = WidgetUiFactory.MakeMiniButton("+", WidgetUiFactory.L("Klasör ekle", "Add folder"), 10);
        _addBtn.Click += (_, _) => BrowseAndAddFolder();
        DockPanel.SetDock(_header, Dock.Left);
        DockPanel.SetDock(_addBtn, Dock.Right);
        _headerRow.Children.Add(_header);
        _headerRow.Children.Add(_addBtn);
        Grid.SetRow(_headerRow, 0);
        _root.Children.Add(_headerRow);

        _renameBox = WidgetUiFactory.MakeInputBox(WidgetUiFactory.L("Yeni klasör adı", "New display name"), 11);
        _renameBox.Width = 140;
        _renameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitRename(); };
        _renameSaveBtn = WidgetUiFactory.MakeAccentButton(WidgetUiFactory.L("Kaydet", "Save"), null, 9.5);
        _renameSaveBtn.Margin = new Thickness(4, 0, 0, 0);
        _renameSaveBtn.Click += (_, _) => CommitRename();
        _renameRow.Children.Add(_renameBox);
        _renameRow.Children.Add(_renameSaveBtn);
        Grid.SetRow(_renameRow, 1);
        _root.Children.Add(_renameRow);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list };
        Grid.SetRow(scroll, 2);
        _root.Children.Add(scroll);

        _root.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        _root.Drop += (_, e) =>
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            {
                foreach (string p in paths.Take(10))
                {
                    if (Directory.Exists(p)) _store.AddFolder(p);
                }
                e.Handled = true;
            }
        };

        _store.FoldersChanged += OnFoldersChanged;
        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        RebuildList();
    }

    public QuickFolderEntry AddFolderPath(string path, string? iconKey = null, string? displayName = null) =>
        _store.AddFolder(path, iconKey, displayName);
    public bool RenameFolder(string id, string newName) => _store.Rename(id, newName);
    public bool SetFolderIcon(string id, string iconKey) => _store.SetIcon(id, iconKey);
    public bool RemoveFolder(string id) => _store.Remove(id);

    private void BrowseAndAddFolder()
    {
        var dlg = new OpenFolderDialog { Title = WidgetUiFactory.L("Klasör seç", "Select folder") };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            _store.AddFolder(dlg.FolderName);
    }

    private void CommitRename()
    {
        if (!string.IsNullOrWhiteSpace(_renamingFolderId) && !string.IsNullOrWhiteSpace(_renameBox.Text))
            _store.Rename(_renamingFolderId, _renameBox.Text);
        _renamingFolderId = null;
        _renameRow.Visibility = Visibility.Collapsed;
    }

    private void OnFoldersChanged() => _root.Dispatcher.BeginInvoke(RebuildList);

    private void RebuildList()
    {
        _list.Children.Clear();
        var folders = _store.Folders;
        if (folders.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = WidgetUiFactory.L("Klasör sürükleyin veya + ile ekleyin", "Drop folders here or click +"),
                FontSize = 11.5,
                Foreground = _theme.MutedText
            });
            return;
        }

        foreach (var f in folders.Take(10))
        {
            var container = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = _theme.ElevatedSurface,
                BorderBrush = _theme.Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 5, 7, 5),
                Cursor = Cursors.Hand,
                ToolTip = f.FolderPath
            };

            var row = new DockPanel();
            var icon = WidgetUiFactory.MakeVectorIcon(f.IconKey, 14, _theme.Accent);
            icon.Margin = new Thickness(0, 0, 7, 0);
            DockPanel.SetDock(icon, Dock.Left);

            var previewBtn = WidgetUiFactory.MakeMiniButton(_previewFolderId == f.Id ? "▾" : "▸", WidgetUiFactory.L("İçeriği önizle", "Preview contents"), 9.5);
            previewBtn.Padding = new Thickness(4, 0, 4, 0);
            WidgetUiFactory.StyleButton(previewBtn, _theme, isActive: _previewFolderId == f.Id);
            previewBtn.Click += (_, e) =>
            {
                e.Handled = true;
                _previewFolderId = _previewFolderId == f.Id ? null : f.Id;
                RebuildList();
            };
            DockPanel.SetDock(previewBtn, Dock.Right);

            var nameTxt = new TextBlock
            {
                Text = f.DisplayName,
                FontSize = 11.5,
                Foreground = _theme.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            row.Children.Add(icon);
            row.Children.Add(previewBtn);
            row.Children.Add(nameTxt);
            card.Child = row;

            card.MouseEnter += (_, _) => card.Background = _theme.HoverSurface;
            card.MouseLeave += (_, _) => card.Background = _theme.ElevatedSurface;
            card.MouseLeftButtonUp += (_, _) => QuickFoldersStore.OpenFolder(f);

            // Context menu: Open, Preview, Rename, Cycle Icon, Remove
            var menu = new ContextMenu();
            var mOpen = new MenuItem { Header = WidgetUiFactory.L("Klasörü Aç", "Open Folder") };
            mOpen.Click += (_, _) => QuickFoldersStore.OpenFolder(f);
            var mRename = new MenuItem { Header = WidgetUiFactory.L("Adı Değiştir", "Rename") };
            mRename.Click += (_, _) =>
            {
                _renamingFolderId = f.Id;
                _renameBox.Text = f.DisplayName;
                _renameRow.Visibility = Visibility.Visible;
                _renameBox.Focus();
            };
            var mIcon = new MenuItem { Header = WidgetUiFactory.L("İkon Değiştir", "Cycle Icon") };
            mIcon.Click += (_, _) =>
            {
                var keys = QuickFoldersStore.AvailableIconKeys;
                int idx = 0;
                for (int k = 0; k < keys.Count; k++)
                    if (keys[k].Equals(f.IconKey, StringComparison.OrdinalIgnoreCase)) { idx = (k + 1) % keys.Count; break; }
                _store.SetIcon(f.Id, keys[idx]);
            };
            var mRemove = new MenuItem { Header = WidgetUiFactory.L("Kaldır", "Remove") };
            mRemove.Click += (_, _) => _store.Remove(f.Id);
            menu.Items.Add(mOpen);
            menu.Items.Add(mRename);
            menu.Items.Add(mIcon);
            menu.Items.Add(new Separator());
            menu.Items.Add(mRemove);
            card.ContextMenu = menu;

            container.Children.Add(card);

            if (_previewFolderId == f.Id)
            {
                var entries = QuickFoldersStore.ReadPreviewEntries(f.FolderPath, 6);
                var previewText = entries.Count == 0
                    ? WidgetUiFactory.L("  (Boş veya erişilemiyor)", "  (Empty or inaccessible)")
                    : string.Join("\n", entries.Select(n => "  • " + n));
                container.Children.Add(new TextBlock
                {
                    Text = previewText,
                    FontSize = 10,
                    Foreground = _theme.SecondaryText,
                    Margin = new Thickness(4, 2, 0, 2),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }

            _list.Children.Add(container);
        }
    }

    public void ApplyConfig(WidgetInstanceConfig config) { }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        WidgetUiFactory.StyleButton(_addBtn, _theme);
        WidgetUiFactory.StyleButton(_renameSaveBtn, _theme, isActive: true);
        WidgetUiFactory.StyleInputBox(_renameBox, _theme);
        RebuildList();
    }

    public void Pause() { }
    public void Resume() => RebuildList();
    public void Dispose() => _store.FoldersChanged -= OnFoldersChanged;
}


// ==================== 17 — PHOTO FRAME (FOLDER PICKER, SLIDESHOW, SHUFFLE, FIT/FILL/CROP, CROSSFADE, LRU CACHE) ====================
internal sealed class PhotoFrameWidgetView : IWidgetView
{
    private static readonly int[] IntervalsSec = [5, 15, 30, 60];
    private static readonly string[] FitModes = ["Fill", "Fit", "Crop"];

    private readonly Grid _root = new();
    private readonly Border _frameClip = new() { CornerRadius = new CornerRadius(10), ClipToBounds = true };
    private readonly Image _imgBack = new() { Stretch = Stretch.UniformToFill, Opacity = 0.0 };
    private readonly Image _imgFront = new() { Stretch = Stretch.UniformToFill, Opacity = 1.0 };
    private readonly ScaleTransform _cropScaleBack = new(1.0, 1.0);
    private readonly ScaleTransform _cropScaleFront = new(1.0, 1.0);
    private readonly StackPanel _emptyState = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _emptyText = new() { FontSize = 11.5, TextAlignment = TextAlignment.Center, Margin = new Thickness(8, 0, 8, 6) };
    private readonly Button _emptyPickBtn;
    private readonly Border _controlsOverlay = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(4), VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Button _prevBtn;
    private readonly Button _playPauseBtn;
    private readonly Button _nextBtn;
    private readonly Button _fitBtn;
    private readonly Button _shuffleBtn;
    private readonly Button _intervalBtn;
    private readonly Button _folderBtn;
    private readonly TextBlock _counterText = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 9.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };

    private readonly PhotoFrameEngine _engine = new();
    private readonly Ik4rusServiceHub _hub;
    private IDisposable? _slideshowSub;
    private WidgetInstanceConfig _cfg;
    private bool _slideshowPlaying = true;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _cfg.InstanceId;
    public string WidgetTypeId => "photo-frame";
    public FrameworkElement RootElement => _root;
    public PhotoFrameEngine Engine => _engine;
    public bool HasRenderedImage => _imgFront.Source is not null;
    public string ActiveFitMode => _engine.FitMode;

    public PhotoFrameWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _cfg = config;
        _hub = hub;

        _imgBack.RenderTransform = _cropScaleBack;
        _imgBack.RenderTransformOrigin = new Point(0.5, 0.5);
        _imgFront.RenderTransform = _cropScaleFront;
        _imgFront.RenderTransformOrigin = new Point(0.5, 0.5);

        _emptyText.Text = WidgetUiFactory.L("Fotoğraf Çerçevesi\nYerel klasör seçin", "Photo Frame\nSelect a local folder");
        _emptyPickBtn = WidgetUiFactory.MakeAccentButton(WidgetUiFactory.L("Klasör Seç", "Choose Folder"), null, 10.5);
        _emptyPickBtn.Click += (_, _) => BrowseAndLoadFolder();
        _emptyState.Children.Add(_emptyText);
        _emptyState.Children.Add(_emptyPickBtn);

        var stage = new Grid();
        stage.Children.Add(_imgBack);
        stage.Children.Add(_imgFront);
        stage.Children.Add(_emptyState);
        _frameClip.Child = stage;
        _root.Children.Add(_frameClip);

        var bar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        _prevBtn = WidgetUiFactory.MakeMiniButton("‹", WidgetUiFactory.L("Önceki", "Previous"), 10);
        _prevBtn.Click += (_, _) => ShowPhoto(_engine.AdvancePrevious(), animate: true);
        _playPauseBtn = WidgetUiFactory.MakeMiniButton(string.Empty, WidgetUiFactory.L("Slayt duraklat/başlat", "Pause/Play slideshow"), 9.5);
        _playPauseBtn.Content = WidgetUiFactory.MakeVectorIcon("IconPause", 10, _theme.PrimaryText, filled: true);
        _playPauseBtn.Click += (_, _) => ToggleSlideshow();
        _nextBtn = WidgetUiFactory.MakeMiniButton("›", WidgetUiFactory.L("Sonraki", "Next"), 10);
        _nextBtn.Click += (_, _) => ShowPhoto(_engine.AdvanceNext(), animate: true);
        _fitBtn = WidgetUiFactory.MakeMiniButton("Fill", WidgetUiFactory.L("Fit / Fill / Crop", "Fit / Fill / Crop"), 9);
        _fitBtn.Click += (_, _) => CycleFitMode();
        _shuffleBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Kar.", "Shuf"), WidgetUiFactory.L("Karıştır", "Shuffle"), 9);
        _shuffleBtn.Click += (_, _) => ToggleShuffle();
        _intervalBtn = WidgetUiFactory.MakeMiniButton("15s", WidgetUiFactory.L("Geçiş süresi", "Slideshow interval"), 9);
        _intervalBtn.Click += (_, _) => CycleInterval();
        _folderBtn = WidgetUiFactory.MakeMiniButton(string.Empty, WidgetUiFactory.L("Klasör değiştir", "Change folder"), 9);
        _folderBtn.Content = WidgetUiFactory.MakeVectorIcon("IconFolder", 11, _theme.PrimaryText);
        _folderBtn.Click += (_, _) => BrowseAndLoadFolder();

        bar.Children.Add(_prevBtn);
        bar.Children.Add(_playPauseBtn);
        bar.Children.Add(_nextBtn);
        bar.Children.Add(_fitBtn);
        bar.Children.Add(_shuffleBtn);
        bar.Children.Add(_intervalBtn);
        bar.Children.Add(_folderBtn);
        bar.Children.Add(_counterText);
        _controlsOverlay.Child = bar;
        _root.Children.Add(_controlsOverlay);

        RestoreFromConfig();
        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
    }

    public int LoadFolderPath(string folderPath, bool persist = true)
    {
        int count = _engine.LoadFolder(folderPath);
        if (persist) SaveSetting("folderPath", folderPath);
        ShowPhoto(_engine.GetCurrentPhotoPath(), animate: false);
        RescheduleSlideshow();
        return count;
    }

    public void CycleFitMode()
    {
        int idx = Array.IndexOf(FitModes, _engine.FitMode);
        SetFitMode(FitModes[(idx + 1) % FitModes.Length]);
    }

    public void SetFitMode(string fitMode)
    {
        _engine.FitMode = FitModes.Contains(fitMode, StringComparer.OrdinalIgnoreCase) ? fitMode : "Fill";
        SaveSetting("fitMode", _engine.FitMode);
        ApplyFitModeVisual();
    }

    public void ToggleShuffle()
    {
        _engine.SetShuffle(!_engine.Shuffle);
        SaveSetting("shuffle", _engine.Shuffle ? "true" : "false");
        WidgetUiFactory.StyleButton(_shuffleBtn, _theme, isActive: _engine.Shuffle);
        ShowPhoto(_engine.GetCurrentPhotoPath(), animate: false);
    }

    public void CycleInterval()
    {
        int idx = Array.IndexOf(IntervalsSec, _engine.IntervalSeconds);
        _engine.IntervalSeconds = IntervalsSec[(idx + 1) % IntervalsSec.Length];
        SaveSetting("intervalSeconds", _engine.IntervalSeconds.ToString(CultureInfo.InvariantCulture));
        _intervalBtn.Content = $"{_engine.IntervalSeconds}s";
        RescheduleSlideshow();
    }

    public void ToggleSlideshow()
    {
        _slideshowPlaying = !_slideshowPlaying;
        _playPauseBtn.Content = WidgetUiFactory.MakeVectorIcon(_slideshowPlaying ? "IconPause" : "IconPlay", 10, _theme.PrimaryText, filled: true);
        RescheduleSlideshow();
    }

    private void BrowseAndLoadFolder()
    {
        var dlg = new OpenFolderDialog { Title = WidgetUiFactory.L("Fotoğraf klasörü seçin", "Select photos folder") };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            LoadFolderPath(dlg.FolderName);
    }

    private void RestoreFromConfig()
    {
        _engine.Shuffle = string.Equals(_cfg.CustomSettings.GetValueOrDefault("shuffle"), "true", StringComparison.OrdinalIgnoreCase);
        _engine.FitMode = _cfg.CustomSettings.GetValueOrDefault("fitMode") ?? "Fill";
        if (int.TryParse(_cfg.CustomSettings.GetValueOrDefault("intervalSeconds"), out int sec) && sec >= 3)
            _engine.IntervalSeconds = Math.Clamp(sec, 3, 600);
        _intervalBtn.Content = $"{_engine.IntervalSeconds}s";
        ApplyFitModeVisual();

        string? folder = _cfg.CustomSettings.GetValueOrDefault("folderPath");
        if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            LoadFolderPath(folder, persist: false);
        else
            ShowPhoto(null, animate: false);
    }

    private void ApplyFitModeVisual()
    {
        _fitBtn.Content = _engine.FitMode;
        Stretch st = _engine.FitMode.Equals("Fit", StringComparison.OrdinalIgnoreCase)
            ? Stretch.Uniform
            : Stretch.UniformToFill;
        double zoom = _engine.FitMode.Equals("Crop", StringComparison.OrdinalIgnoreCase) ? 1.18 : 1.0;

        _imgFront.Stretch = st;
        _imgBack.Stretch = st;
        _cropScaleFront.ScaleX = zoom;
        _cropScaleFront.ScaleY = zoom;
        _cropScaleBack.ScaleX = zoom;
        _cropScaleBack.ScaleY = zoom;
    }

    private void ShowPhoto(string? path, bool animate)
    {
        BitmapSource? nextBmp = _engine.LoadDecodedPhoto(path, maxDecodeWidth: 640);
        if (nextBmp is null)
        {
            _imgFront.Source = null;
            _imgBack.Source = null;
            _emptyState.Visibility = Visibility.Visible;
            _counterText.Text = "0/0";
            return;
        }

        _emptyState.Visibility = Visibility.Collapsed;
        _counterText.Text = $"{_engine.CurrentIndex + 1}/{_engine.PhotoCount}";

        if (animate && _imgFront.Source is not null && !MotionEngine.IsReducedMotionActive)
        {
            _imgBack.Source = _imgFront.Source;
            _imgBack.Opacity = 1.0;
            _imgFront.Source = nextBmp;
            _imgFront.Opacity = 0.0;
            var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            _imgFront.BeginAnimation(UIElement.OpacityProperty, fadeIn);
        }
        else
        {
            _imgFront.BeginAnimation(UIElement.OpacityProperty, null);
            _imgFront.Opacity = 1.0;
            _imgFront.Source = nextBmp;
            _imgBack.Source = null;
            _imgBack.Opacity = 0.0;
        }
    }

    private void RescheduleSlideshow()
    {
        _slideshowSub?.Dispose();
        _slideshowSub = null;
        if (!_slideshowPlaying || _engine.PhotoCount <= 1) return;
        _slideshowSub = _hub.WidgetRenderScheduler.Schedule(
            _cfg.InstanceId + ":slide",
            Math.Max(3000, _engine.IntervalSeconds * 1000),
            () => _root.Dispatcher.BeginInvoke(() => ShowPhoto(_engine.AdvanceNext(), animate: true)),
            _cfg.IsVisible);
    }

    private void SaveSetting(string key, string value)
    {
        _cfg.CustomSettings[key] = value;
        var stored = _hub.WidgetLayout.ActiveLayout.Widgets.FirstOrDefault(w => w.InstanceId.Equals(_cfg.InstanceId, StringComparison.OrdinalIgnoreCase));
        if (stored is not null)
        {
            stored.CustomSettings[key] = value;
            _hub.WidgetLayout.SaveLayout(_hub.WidgetLayout.ActiveLayout);
        }
    }

    public void ApplyConfig(WidgetInstanceConfig config)
    {
        _cfg = config;
        RestoreFromConfig();
    }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _frameClip.Background = _theme.ElevatedSurface;
        _frameClip.BorderBrush = _theme.Border;
        _frameClip.BorderThickness = new Thickness(1);
        _emptyText.Foreground = _theme.SecondaryText;
        _counterText.Foreground = _theme.SecondaryText;
        var overlayBg = _theme.Surface.Color;
        _controlsOverlay.Background = new SolidColorBrush(Color.FromArgb(205, overlayBg.R, overlayBg.G, overlayBg.B));
        _controlsOverlay.BorderBrush = _theme.Border;
        _controlsOverlay.BorderThickness = new Thickness(1);
        WidgetUiFactory.StyleButton(_emptyPickBtn, _theme, isActive: true);
        WidgetUiFactory.StyleButton(_prevBtn, _theme);
        WidgetUiFactory.StyleButton(_playPauseBtn, _theme);
        _playPauseBtn.Content = WidgetUiFactory.MakeVectorIcon(_slideshowPlaying ? "IconPause" : "IconPlay", 10, _theme.PrimaryText, filled: true);
        WidgetUiFactory.StyleButton(_nextBtn, _theme);
        WidgetUiFactory.StyleButton(_fitBtn, _theme);
        WidgetUiFactory.StyleButton(_shuffleBtn, _theme, isActive: _engine.Shuffle);
        WidgetUiFactory.StyleButton(_intervalBtn, _theme);
        WidgetUiFactory.StyleButton(_folderBtn, _theme);
        _folderBtn.Content = WidgetUiFactory.MakeVectorIcon("IconFolder", 11, _theme.PrimaryText);
    }

    public void Pause()
    {
        _slideshowSub?.Dispose();
        _slideshowSub = null;
    }

    public void Resume() => RescheduleSlideshow();

    public void Dispose()
    {
        _slideshowSub?.Dispose();
        _slideshowSub = null;
        _imgFront.Source = null;
        _imgBack.Source = null;
        _engine.ClearCaches();
    }
}

