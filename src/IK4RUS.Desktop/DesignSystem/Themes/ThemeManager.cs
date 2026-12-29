using System.Windows;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.DesignSystem.Themes;

public enum AlbumSyncScope
{
    Off,
    MusicPlayerOnly,
    DynamicCore,
    WholeApp
}

public enum ActiveThemeSource
{
    SelectedTheme,
    WindowsAccentSync,
    WallpaperSync,
    AmbientLighting,
    AlbumSync,
    TemporaryPreview
}

/// <summary>
/// Central V0.3 Theme Manager.
/// Orchestrates built-in & custom themes, Theme Studio hover/live preview, Album Sync,
/// Wallpaper Sync, and smooth transitions while strictly enforcing the priority stack:
///   1. TemporaryPreview (hover / live custom editor)
///   2. AlbumSync (when playing with artwork)
///   3. WallpaperSync (when enabled)
///   4. SelectedTheme (persisted user theme; Pistachio default)
/// </summary>
public sealed class ThemeManager : IDisposable
{
    private static ThemeManager? _instance;
    public static ThemeManager Instance => _instance ??= new ThemeManager();

    private readonly ThemeService _themeService = new();
    private readonly ThemeTransitionService _transitionService = new();
    private readonly ColorExtractionService _colorExtractor = new();

    private ThemeRepository? _repository;
    private SettingsStore? _settingsStore;

    private ThemeDefinition _selectedTheme = BuiltInThemes.Default;
    private ResolvedThemePalette _currentAppliedPalette = BuiltInThemes.Default.Palette.Resolve();

    private ResolvedThemePalette? _previewPalette;
    private ResolvedThemePalette? _albumSyncPalette;
    private ResolvedThemePalette? _ambientLightingPalette;
    private ResolvedThemePalette? _wallpaperSyncPalette;
    private ResolvedThemePalette? _windowsAccentPalette;

    private AlbumSyncScope _albumSyncScope = AlbumSyncScope.Off;
    private bool _wallpaperSyncEnabled;
    private bool _wallpaperFollowCoreMonitor = true;
    private bool _windowsAccentSyncEnabled;
    private bool _timeBasedThemeEnabled;
    private string _dayThemeId = "porcelain";
    private string _nightThemeId = "pistachio";
    private int _dayStartHour = 7;
    private int _nightStartHour = 20;
    private bool _oledPureBlackMode;
    private bool _useGradientAccent;
    private string _fontFamilyName = "Inter";
    private double _fontScale = 1.0;
    private string _iconStyle = "Outline";
    private double _shadowIntensity = 0.62;
    private double _glassIntensity = 0.55;
    private string _animationStyle = "Balanced";
    private readonly HashSet<string> _favoriteThemeIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _monitorThemeOverrides = new(StringComparer.OrdinalIgnoreCase);
    private string? _lastWallpaperPath;
    private long _albumExtractGeneration;
    private CancellationTokenSource? _albumExtractCts;
    private CancellationTokenSource? _wallpaperExtractCts;

    public ThemeRepository Repository => _repository ??= new ThemeRepository(
        _settingsStore?.DataDirectory ?? System.IO.Path.Combine(AppContext.BaseDirectory, "data"));

    public ColorExtractionService ColorExtractor => _colorExtractor;
    public ThemeDefinition SelectedTheme => _selectedTheme;
    public ResolvedThemePalette CurrentPalette => _currentAppliedPalette;
    public AlbumSyncScope AlbumSyncScope => _albumSyncScope;
    public bool WallpaperSyncEnabled => _wallpaperSyncEnabled;
    public bool WallpaperFollowCoreMonitor => _wallpaperFollowCoreMonitor;
    public bool WindowsAccentSyncEnabled => _windowsAccentSyncEnabled;
    public bool TimeBasedThemeEnabled => _timeBasedThemeEnabled;
    public string DayThemeId => _dayThemeId;
    public string NightThemeId => _nightThemeId;
    public int DayStartHour => _dayStartHour;
    public int NightStartHour => _nightStartHour;
    public bool OledPureBlackMode => _oledPureBlackMode;
    public bool UseGradientAccent => _useGradientAccent;
    public string FontFamilyName => _fontFamilyName;
    public double FontScale => _fontScale;
    public string IconStyle => _iconStyle;
    public double ShadowIntensity => _shadowIntensity;
    public double GlassIntensity => _glassIntensity;
    public string AnimationStyle => _animationStyle;
    public ActiveThemeSource ActiveWholeAppSource { get; private set; } = ActiveThemeSource.SelectedTheme;

    /// <summary>
    /// Palette specifically effective for Dynamic Core / Music Player (reflects scoped Album Sync even when WholeApp stays on SelectedTheme).
    /// </summary>
    public ResolvedThemePalette EffectiveDynamicCorePalette => ResolveEffectiveCorePalette();

    public event Action<ThemeDefinition, ActiveThemeSource>? ThemeChanged;
    public event Action<ResolvedThemePalette, ActiveThemeSource>? PaletteApplied;
    public event Action<ResolvedThemePalette?, AlbumSyncScope>? DynamicCoreAlbumPaletteChanged;
    public event Action? FavoritesOrOverridesChanged;

    public IReadOnlyCollection<string> FavoriteThemeIds => _favoriteThemeIds;
    public IReadOnlyDictionary<string, string> MonitorThemeOverrides => _monitorThemeOverrides;

    public bool IsFavoriteTheme(string themeId) =>
        !string.IsNullOrWhiteSpace(themeId) && _favoriteThemeIds.Contains(themeId.Trim());

    public bool ToggleFavoriteTheme(string themeId, bool persist = true)
    {
        if (string.IsNullOrWhiteSpace(themeId)) return false;
        string key = themeId.Trim();
        bool added = _favoriteThemeIds.Add(key);
        if (!added) _favoriteThemeIds.Remove(key);

        if (persist && _settingsStore is not null)
        {
            _settingsStore.Update(s => s.FavoriteThemeIds = _favoriteThemeIds.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList());
        }
        FavoritesOrOverridesChanged?.Invoke();
        return added;
    }

    public string? GetMonitorThemeOverride(string? monitorDeviceName)
    {
        if (string.IsNullOrWhiteSpace(monitorDeviceName)) return null;
        return _monitorThemeOverrides.TryGetValue(monitorDeviceName.Trim(), out string? id) && !string.IsNullOrWhiteSpace(id)
            ? id
            : null;
    }

    public void SetMonitorThemeOverride(string monitorDeviceName, string? themeId, bool persist = true)
    {
        if (string.IsNullOrWhiteSpace(monitorDeviceName)) return;
        string dev = monitorDeviceName.Trim();
        if (string.IsNullOrWhiteSpace(themeId))
            _monitorThemeOverrides.Remove(dev);
        else
            _monitorThemeOverrides[dev] = themeId.Trim();

        if (persist && _settingsStore is not null)
        {
            _settingsStore.Update(s => s.MonitorThemeOverrides = new Dictionary<string, string>(_monitorThemeOverrides, StringComparer.OrdinalIgnoreCase));
        }
        FavoritesOrOverridesChanged?.Invoke();
    }

    /// <summary>
    /// Resolves effective ThemePalette with strict precedence:
    /// 1) Per-widget ThemeOverrideId -> 2) Per-monitor ThemeOverride -> 3) Selected app theme.
    /// </summary>
    public ThemePalette ResolvePaletteForWidget(string? widgetThemeOverrideId, string? monitorDeviceName)
    {
        if (!string.IsNullOrWhiteSpace(widgetThemeOverrideId))
        {
            var widgetTheme = Repository.ResolveOrFallback(widgetThemeOverrideId);
            if (widgetTheme is not null) return widgetTheme.Palette;
        }
        string? monThemeId = GetMonitorThemeOverride(monitorDeviceName);
        if (!string.IsNullOrWhiteSpace(monThemeId))
        {
            var monTheme = Repository.ResolveOrFallback(monThemeId);
            if (monTheme is not null) return monTheme.Palette;
        }
        return SelectedTheme.Palette;
    }

    public void Initialize(SettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
        _repository = new ThemeRepository(settingsStore.DataDirectory);

        var s = settingsStore.Current;
        _albumSyncScope = ParseAlbumSyncScope(s.AlbumSyncScope, s.UseAlbumAccentColor);
        _wallpaperSyncEnabled = s.EnableWallpaperSync;
        _wallpaperFollowCoreMonitor = s.WallpaperSyncFollowCoreMonitor;
        _windowsAccentSyncEnabled = s.EnableWindowsAccentSync;
        _timeBasedThemeEnabled = s.EnableTimeBasedTheme;
        _dayThemeId = string.IsNullOrWhiteSpace(s.TimeBasedDayThemeId) ? "porcelain" : s.TimeBasedDayThemeId;
        _nightThemeId = string.IsNullOrWhiteSpace(s.TimeBasedNightThemeId) ? "pistachio" : s.TimeBasedNightThemeId;
        _dayStartHour = Math.Clamp(s.TimeBasedDayStartHour, 4, 12);
        _nightStartHour = Math.Clamp(s.TimeBasedNightStartHour, 15, 23);
        _oledPureBlackMode = s.OledPureBlackMode;
        _useGradientAccent = s.UseGradientAccent;
        _fontFamilyName = string.IsNullOrWhiteSpace(s.ThemeFontFamily) ? "Inter" : s.ThemeFontFamily;
        _fontScale = Math.Clamp(s.ThemeFontScale <= 0 ? 1.0 : s.ThemeFontScale, 0.85, 1.25);
        _iconStyle = string.IsNullOrWhiteSpace(s.ThemeIconStyle) ? "Outline" : s.ThemeIconStyle;
        _shadowIntensity = Math.Clamp(s.ShadowIntensityPercent / 100.0, 0.0, 1.0);
        _glassIntensity = Math.Clamp(s.ThemeGlassIntensityPercent / 100.0, 0.0, 1.0);
        _animationStyle = string.IsNullOrWhiteSpace(s.ThemeAnimationStyle) ? "Balanced" : s.ThemeAnimationStyle;

        _favoriteThemeIds.Clear();
        if (s.FavoriteThemeIds is not null)
            foreach (string id in s.FavoriteThemeIds)
                if (!string.IsNullOrWhiteSpace(id)) _favoriteThemeIds.Add(id.Trim());

        _monitorThemeOverrides.Clear();
        if (s.MonitorThemeOverrides is not null)
            foreach (var kv in s.MonitorThemeOverrides)
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    _monitorThemeOverrides[kv.Key.Trim()] = kv.Value.Trim();

        string themeId = ResolveThemeIdFromSettings(s);
        if (_timeBasedThemeEnabled)
        {
            themeId = ResolveScheduledThemeId(TimeOnly.FromDateTime(DateTime.Now));
        }
        _selectedTheme = _repository.ResolveOrFallback(themeId);
        if (_windowsAccentSyncEnabled)
        {
            var winColor = ColorExtractionService.TryReadWindowsAccentColor();
            _windowsAccentPalette = winColor.HasValue
                ? ColorExtractionService.BuildPaletteFromAccentColor(winColor.Value).Resolve()
                : null;
        }
        ApplyResolvedImmediate(ResolveEffectiveWholeAppPalette(out var source), source);
    }

    public bool ConfigureWindowsAccentSync(bool enabled, bool persist = true, System.Windows.Media.Color? explicitTestAccent = null, int transitionMs = 320)
    {
        _windowsAccentSyncEnabled = enabled;
        if (persist && _settingsStore is not null)
            _settingsStore.Update(s => s.EnableWindowsAccentSync = enabled);

        if (!enabled)
        {
            _windowsAccentPalette = null;
            RecomputeAndApply(transitionMs);
            return true;
        }

        var accent = explicitTestAccent ?? ColorExtractionService.TryReadWindowsAccentColor();
        if (!accent.HasValue)
        {
            _windowsAccentPalette = null;
            RecomputeAndApply(transitionMs);
            return false;
        }

        _windowsAccentPalette = ColorExtractionService.BuildPaletteFromAccentColor(accent.Value).Resolve();
        RecomputeAndApply(transitionMs);
        return true;
    }

    public void ConfigureTimeBasedTheme(
        bool enabled,
        string? dayThemeId = null,
        string? nightThemeId = null,
        int? dayStartHour = null,
        int? nightStartHour = null,
        bool persist = true,
        TimeOnly? evaluateAt = null)
    {
        _timeBasedThemeEnabled = enabled;
        if (!string.IsNullOrWhiteSpace(dayThemeId)) _dayThemeId = dayThemeId.Trim();
        if (!string.IsNullOrWhiteSpace(nightThemeId)) _nightThemeId = nightThemeId.Trim();
        if (dayStartHour.HasValue) _dayStartHour = Math.Clamp(dayStartHour.Value, 4, 12);
        if (nightStartHour.HasValue) _nightStartHour = Math.Clamp(nightStartHour.Value, 15, 23);

        if (persist && _settingsStore is not null)
        {
            _settingsStore.Update(s =>
            {
                s.EnableTimeBasedTheme = _timeBasedThemeEnabled;
                s.TimeBasedDayThemeId = _dayThemeId;
                s.TimeBasedNightThemeId = _nightThemeId;
                s.TimeBasedDayStartHour = _dayStartHour;
                s.TimeBasedNightStartHour = _nightStartHour;
            });
        }

        if (_timeBasedThemeEnabled)
            EvaluateTimeBasedTheme(evaluateAt ?? TimeOnly.FromDateTime(DateTime.Now), transitionMs: 320);
    }

    public string ResolveScheduledThemeId(TimeOnly localTime)
    {
        bool isDay = localTime.Hour >= _dayStartHour && localTime.Hour < _nightStartHour;
        return isDay ? _dayThemeId : _nightThemeId;
    }

    public string? EvaluateTimeBasedTheme(TimeOnly? localTime = null, int transitionMs = 450)
    {
        if (!_timeBasedThemeEnabled) return null;
        string desiredId = ResolveScheduledThemeId(localTime ?? TimeOnly.FromDateTime(DateTime.Now));
        if (string.Equals(_selectedTheme.Id, desiredId, StringComparison.OrdinalIgnoreCase))
            return null;
        var applied = SelectTheme(desiredId, persist: false, transitionMs: transitionMs);
        return applied.Id;
    }

    public void ConfigureStudio2Preferences(
        bool? oledPureBlack = null,
        bool? useGradientAccent = null,
        string? fontFamily = null,
        double? fontScale = null,
        string? iconStyle = null,
        double? shadowIntensity = null,
        double? glassIntensity = null,
        string? animationStyle = null,
        bool persist = true,
        int transitionMs = 180)
    {
        if (oledPureBlack.HasValue) _oledPureBlackMode = oledPureBlack.Value;
        if (useGradientAccent.HasValue) _useGradientAccent = useGradientAccent.Value;
        if (!string.IsNullOrWhiteSpace(fontFamily)) _fontFamilyName = fontFamily.Trim();
        if (fontScale.HasValue) _fontScale = Math.Clamp(fontScale.Value, 0.85, 1.25);
        if (!string.IsNullOrWhiteSpace(iconStyle)) _iconStyle = iconStyle.Trim();
        if (shadowIntensity.HasValue) _shadowIntensity = Math.Clamp(shadowIntensity.Value, 0.0, 1.0);
        if (glassIntensity.HasValue) _glassIntensity = Math.Clamp(glassIntensity.Value, 0.0, 1.0);
        if (!string.IsNullOrWhiteSpace(animationStyle)) _animationStyle = animationStyle.Trim();

        if (persist && _settingsStore is not null)
        {
            _settingsStore.Update(s =>
            {
                s.OledPureBlackMode = _oledPureBlackMode;
                s.UseGradientAccent = _useGradientAccent;
                s.ThemeFontFamily = _fontFamilyName;
                s.ThemeFontScale = _fontScale;
                s.ThemeIconStyle = _iconStyle;
                s.ShadowIntensityPercent = (int)Math.Round(_shadowIntensity * 100.0);
                s.ThemeGlassIntensityPercent = (int)Math.Round(_glassIntensity * 100.0);
                s.ThemeAnimationStyle = _animationStyle;
            });
        }

        RecomputeAndApply(transitionMs);
    }

    private ResolvedThemePalette ApplyStudio2Overrides(ResolvedThemePalette basePalette, bool preservePaletteMaterial = false)
    {
        bool oled = (_oledPureBlackMode || basePalette.OledPureBlackMode) && !basePalette.IsLightTheme;
        return basePalette with
        {
            Background = oled ? System.Windows.Media.Color.FromRgb(0x00, 0x00, 0x00) : basePalette.Background,
            Surface = oled ? System.Windows.Media.Color.FromRgb(0x05, 0x05, 0x05) : basePalette.Surface,
            ElevatedSurface = oled ? System.Windows.Media.Color.FromRgb(0x0E, 0x0E, 0x0E) : basePalette.ElevatedSurface,
            HoverSurface = oled ? System.Windows.Media.Color.FromRgb(0x16, 0x16, 0x16) : basePalette.HoverSurface,
            PressedSurface = oled ? System.Windows.Media.Color.FromRgb(0x00, 0x00, 0x00) : basePalette.PressedSurface,
            OledPureBlackMode = oled,
            UseGradientAccent = _useGradientAccent || basePalette.UseGradientAccent,
            FontFamilyName = _fontFamilyName,
            FontScale = _fontScale,
            IconStyle = _iconStyle,
            ShadowIntensity = preservePaletteMaterial ? basePalette.ShadowIntensity : _shadowIntensity,
            GlassIntensity = preservePaletteMaterial ? basePalette.GlassIntensity : _glassIntensity,
            AnimationStyle = _animationStyle
        };
    }

    public static AlbumSyncScope ParseAlbumSyncScope(string? raw, bool legacyUseAlbumColor = true)
    {
        if (!string.IsNullOrWhiteSpace(raw) && Enum.TryParse<AlbumSyncScope>(raw, true, out var parsed))
            return parsed;
        return legacyUseAlbumColor ? AlbumSyncScope.MusicPlayerOnly : AlbumSyncScope.Off;
    }

    private static string ResolveThemeIdFromSettings(AppSettings s)
    {
        if (!string.IsNullOrWhiteSpace(s.SelectedThemeId))
            return s.SelectedThemeId;

        // Smooth backward-compatible mapping from V0.2 AccentPreset -> V0.3 ThemeId
        return s.AccentPreset?.Trim().ToLowerInvariant() switch
        {
            "iceblue" => "glacier",
            "amber" => "solar",
            "monochrome" => "monochrome",
            "lavender" => "amethyst",
            _ => BuiltInThemes.DefaultThemeId
        };
    }

    /// <summary>
    /// Permanently selects a theme by ID, persists it to settings, and transitions smoothly (250-400 ms).
    /// </summary>
    public ThemeDefinition SelectTheme(string themeId, bool persist = true, int transitionMs = 300)
    {
        var theme = Repository.ResolveOrFallback(themeId);
        _selectedTheme = theme;
        _previewPalette = null;

        if (persist && _settingsStore is not null)
        {
            _settingsStore.Update(s =>
            {
                s.SelectedThemeId = theme.Id;
                s.AccentPreset = theme.IsBuiltIn ? theme.DisplayNameEn : "Custom";
                s.CustomAccentHex = theme.Palette.PrimaryAccent;
            });
        }

        RecomputeAndApply(transitionMs);
        ThemeChanged?.Invoke(_selectedTheme, ActiveWholeAppSource);
        return theme;
    }

    /// <summary>
    /// Applies a temporary live preview (e.g. Theme Studio card hover or custom editor slider drag).
    /// Highest priority in the stack; calling ClearPreview reverts seamlessly to the active base/dynamic theme.
    /// </summary>
    public void BeginPreview(ThemePalette palette, int transitionMs = 260)
    {
        _previewPalette = palette.Resolve();
        RecomputeAndApply(transitionMs);
    }

    public void BeginPreview(ThemeDefinition theme, int transitionMs = 260) =>
        BeginPreview(theme.Palette, transitionMs);

    public void ClearPreview(int transitionMs = 260)
    {
        if (_previewPalette is null) return;
        _previewPalette = null;
        RecomputeAndApply(transitionMs);
    }

    /// <summary>
    /// Configures Album Sync scope (Off / MusicPlayerOnly / DynamicCore / WholeApp).
    /// </summary>
    public void ConfigureAlbumSync(AlbumSyncScope scope, bool persist = true)
    {
        _albumSyncScope = scope;
        if (persist && _settingsStore is not null)
        {
            _settingsStore.Update(s =>
            {
                s.AlbumSyncScope = scope.ToString();
                s.UseAlbumAccentColor = scope != AlbumSyncScope.Off;
            });
        }

        if (scope == AlbumSyncScope.Off)
        {
            _albumSyncPalette = null;
        }

        RecomputeAndApply(320);
        DynamicCoreAlbumPaletteChanged?.Invoke(_albumSyncPalette, _albumSyncScope);
    }

    /// <summary>
    /// Updates Album Sync asynchronously off the UI thread when media track or playback state changes.
    /// Uses a strict monotonic generation guard so slower async results from a previous track can NEVER
    /// overwrite a newer track's palette or override a pause/stop revert.
    /// </summary>
    public async Task UpdateAlbumArtworkAsync(BitmapSource? artwork, string? artworkHash, bool isPlaying)
    {
        long gen = Interlocked.Increment(ref _albumExtractGeneration);
        _albumExtractCts?.Cancel();
        _albumExtractCts?.Dispose();
        _albumExtractCts = null;

        if (_albumSyncScope == AlbumSyncScope.Off || !isPlaying || artwork is null)
        {
            if (_albumSyncPalette is not null)
            {
                _albumSyncPalette = null;
                DispatchSafe(() =>
                {
                    if (Volatile.Read(ref _albumExtractGeneration) != gen) return;
                    RecomputeAndApply(600);
                    DynamicCoreAlbumPaletteChanged?.Invoke(null, _albumSyncScope);
                });
            }
            return;
        }

        _albumExtractCts = new CancellationTokenSource();
        var ct = _albumExtractCts.Token;
        try
        {
            var profile = await _colorExtractor.ExtractFromBitmapAsync(artwork, artworkHash, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested || Volatile.Read(ref _albumExtractGeneration) != gen) return;

            var derived = profile?.DerivedPalette.Resolve();
            DispatchSafe(() =>
            {
                if (ct.IsCancellationRequested || Volatile.Read(ref _albumExtractGeneration) != gen) return;
                _albumSyncPalette = derived;
                _ = ResolveEffectiveWholeAppPalette(out var source);
                ActiveWholeAppSource = source;
                if (_albumSyncScope == AlbumSyncScope.WholeApp)
                    RecomputeAndApply(800);
                DynamicCoreAlbumPaletteChanged?.Invoke(_albumSyncPalette, _albumSyncScope);
            });
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Configures Wallpaper Sync (read-only Windows wallpaper extraction; supports multi-monitor).
    /// </summary>
    public async Task ConfigureWallpaperSyncAsync(bool enabled, bool followCoreMonitor, int monitorIndex = 0, string? monitorDevice = null, bool persist = true)
    {
        _wallpaperSyncEnabled = enabled;
        _wallpaperFollowCoreMonitor = followCoreMonitor;

        if (persist && _settingsStore is not null)
        {
            _settingsStore.Update(s =>
            {
                s.EnableWallpaperSync = enabled;
                s.WallpaperSyncFollowCoreMonitor = followCoreMonitor;
            });
        }

        if (!enabled)
        {
            _wallpaperSyncPalette = null;
            _lastWallpaperPath = null;
            RecomputeAndApply(320);
            return;
        }

        await RefreshWallpaperSyncAsync(monitorDevice, monitorIndex, transitionMs: 420);
    }

    public async Task<bool> RefreshWallpaperSyncAsync(string? monitorDevice = null, int monitorIndex = 0, int transitionMs = 450, string? explicitTestImagePath = null)
    {
        if (!_wallpaperSyncEnabled && string.IsNullOrWhiteSpace(explicitTestImagePath))
            return false;

        string? path = !string.IsNullOrWhiteSpace(explicitTestImagePath)
            ? explicitTestImagePath
            : ColorExtractionService.ResolveWindowsWallpaperPath(monitorDevice, monitorIndex);

        if (string.IsNullOrWhiteSpace(path))
        {
            _wallpaperSyncPalette = null;
            RecomputeAndApply(320);
            return false;
        }

        _wallpaperExtractCts?.Cancel();
        _wallpaperExtractCts?.Dispose();
        _wallpaperExtractCts = new CancellationTokenSource();
        var ct = _wallpaperExtractCts.Token;

        try
        {
            var profile = await _colorExtractor.ExtractFromImageFileAsync(path, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested || profile is null) return false;

            _lastWallpaperPath = path;
            _wallpaperSyncPalette = profile.DerivedPalette.Resolve();
            _ = ResolveEffectiveWholeAppPalette(out var source);
            ActiveWholeAppSource = source;

            DispatchSafe(() => RecomputeAndApply(transitionMs));
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static void DispatchSafe(Action action)
    {
        var disp = Application.Current?.Dispatcher;
        if (disp is null || disp.HasShutdownStarted || disp.CheckAccess())
        {
            action();
        }
        else
        {
            _ = disp.BeginInvoke(action);
        }
    }

    public string? LastWallpaperPath => _lastWallpaperPath;

    /// <summary>
    /// Applies or clears a transient opt-in Ambient Lighting palette (Feature #13).
    /// Passing null cleanly reverts to the user's underlying theme/sync priority stack.
    /// </summary>
    public void ApplyAmbientLightingPalette(ResolvedThemePalette? palette, int transitionMs = 360)
    {
        if (_ambientLightingPalette is null && palette is null) return;
        _ambientLightingPalette = palette;
        DispatchSafe(() => RecomputeAndApply(transitionMs));
    }

    public ResolvedThemePalette ResolveEffectiveWholeAppPalette(out ActiveThemeSource source)
    {
        // Priority 1: Temporary Preview (Theme Studio hover / editor — preserve editor's Glass & Shadow sliders)
        if (_previewPalette is not null)
        {
            source = ActiveThemeSource.TemporaryPreview;
            return ApplyStudio2Overrides(_previewPalette, preservePaletteMaterial: true);
        }

        // Priority 2: Album Sync (only when WholeApp scope is selected)
        if (_albumSyncScope == AlbumSyncScope.WholeApp && _albumSyncPalette is not null)
        {
            source = ActiveThemeSource.AlbumSync;
            return ApplyStudio2Overrides(_albumSyncPalette);
        }

        // Priority 3: Explicit opt-in Ambient Lighting session (transient only)
        if (_ambientLightingPalette is not null)
        {
            source = ActiveThemeSource.AmbientLighting;
            return ApplyStudio2Overrides(_ambientLightingPalette);
        }

        // Priority 4: Wallpaper Sync
        if (_wallpaperSyncEnabled && _wallpaperSyncPalette is not null)
        {
            source = ActiveThemeSource.WallpaperSync;
            return ApplyStudio2Overrides(_wallpaperSyncPalette);
        }

        // Priority 5: Windows Accent Sync (read-only DWM accent)
        if (_windowsAccentSyncEnabled && _windowsAccentPalette is not null)
        {
            source = ActiveThemeSource.WindowsAccentSync;
            return ApplyStudio2Overrides(_windowsAccentPalette);
        }

        // Priority 6: User's Selected Theme (preserve custom theme's saved Glass & Shadow material settings)
        source = ActiveThemeSource.SelectedTheme;
        return ApplyStudio2Overrides(_selectedTheme.Palette.Resolve(), preservePaletteMaterial: !_selectedTheme.IsBuiltIn);
    }

    private ResolvedThemePalette ResolveEffectiveCorePalette()
    {
        if (_previewPalette is not null) return _previewPalette;
        if (_albumSyncScope != AlbumSyncScope.Off && _albumSyncPalette is not null) return _albumSyncPalette;
        if (_ambientLightingPalette is not null) return _ambientLightingPalette;
        if (_wallpaperSyncEnabled && _wallpaperSyncPalette is not null) return _wallpaperSyncPalette;
        return _selectedTheme.Palette.Resolve();
    }

    private void RecomputeAndApply(int transitionMs)
    {
        var target = ResolveEffectiveWholeAppPalette(out var source);
        ActiveWholeAppSource = source;

        _transitionService.Transition(
            from: _currentAppliedPalette,
            to: target,
            requestedDurationMs: transitionMs,
            applyStep: step =>
            {
                _currentAppliedPalette = step;
                _themeService.ApplyToCurrentApplication(step);
                PaletteApplied?.Invoke(step, source);
            });
    }

    private void ApplyResolvedImmediate(ResolvedThemePalette palette, ActiveThemeSource source)
    {
        _transitionService.Stop();
        ActiveWholeAppSource = source;
        _currentAppliedPalette = palette;
        _themeService.ApplyToCurrentApplication(palette);
        PaletteApplied?.Invoke(palette, source);
    }

    public void ApplyToResourceDictionary(ResourceDictionary dict, ThemeDefinition theme)
    {
        _themeService.ApplyPaletteToResources(dict, theme.Palette.Resolve());
    }

    public void Dispose()
    {
        _albumExtractCts?.Cancel();
        _albumExtractCts?.Dispose();
        _wallpaperExtractCts?.Cancel();
        _wallpaperExtractCts?.Dispose();
        _transitionService.Dispose();
    }
}
