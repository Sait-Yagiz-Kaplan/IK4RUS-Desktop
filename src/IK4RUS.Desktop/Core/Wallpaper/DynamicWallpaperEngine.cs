using System.Windows.Media;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Wallpaper;

public enum DynamicWallpaperSceneKind
{
    AuroraFlow,
    SolarHorizon,
    AmbientParticles,
    TopographicWave,
    WeatherAtmosphere
}

public enum DynamicWeatherCondition
{
    Clear,
    PartlyCloudy,
    Cloudy,
    Fog,
    Rain,
    Snow,
    Storm
}

public sealed record DynamicWallpaperParameters(
    DynamicWallpaperSceneKind Scene,
    int MaxFps = 24,
    bool UseWeatherCache = true,
    string WeatherCity = "İstanbul",
    bool PointerInteractive = true,
    bool ReducedMotionStatic = false)
{
    public int ClampedFps => Math.Clamp(MaxFps <= 0 ? 24 : MaxFps, 5, 30);

    public static DynamicWallpaperSceneKind ParseScene(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && Enum.TryParse<DynamicWallpaperSceneKind>(raw.Trim(), ignoreCase: true, out var s)
            ? s
            : DynamicWallpaperSceneKind.AuroraFlow;

    public static DynamicWallpaperParameters FromConfig(MonitorWallpaperConfig cfg) => new(
        Scene: ParseScene(cfg.DynamicSceneId),
        MaxFps: Math.Clamp(cfg.MaxFps <= 0 ? 24 : cfg.MaxFps, 5, 30),
        UseWeatherCache: cfg.DynamicUseWeatherCache,
        WeatherCity: string.IsNullOrWhiteSpace(cfg.DynamicWeatherCity) ? "İstanbul" : cfg.DynamicWeatherCity.Trim(),
        PointerInteractive: cfg.DynamicPointerInteractive,
        ReducedMotionStatic: cfg.DynamicReducedMotionStatic);
}

public sealed record DynamicWallpaperFrameState(
    DynamicWallpaperSceneKind Scene,
    WallpaperTimeSlot TimeSlot,
    double HourOfDay,
    DynamicWeatherCondition Weather,
    bool UsedWeatherCache,
    string WeatherSourceSummary,
    double WindSpeedKmh,
    double PhaseSeconds,
    double PointerX,
    double PointerY,
    bool PointerInteractiveActive,
    bool IsReducedMotionStatic,
    Color SkyTop,
    Color SkyMiddle,
    Color SkyBottom,
    Color PrimaryGlow,
    Color SecondaryGlow,
    double StarIntensity,
    double CelestialX,
    double CelestialY,
    double WeatherIntensity);

/// <summary>
/// Pure, deterministic time-of-day & cached-weather procedural state engine for Dynamic Wallpaper (#2).
/// - Zero web requests and zero accounts: reads ONLY from existing WeatherService local cache when opted in.
/// - Smooth continuous 24h solar interpolation + real WMO weather code mapping.
/// - Bounded particle & geometry budget for lightweight CPU/GPU usage.
/// </summary>
public static class DynamicWallpaperEngine
{
    public const int MaxProceduralParticles = 40;
    public const int MaxProceduralRibbons = 4;

    public static IReadOnlyList<string> AvailableSceneIds { get; } =
    [
        nameof(DynamicWallpaperSceneKind.AuroraFlow),
        nameof(DynamicWallpaperSceneKind.SolarHorizon),
        nameof(DynamicWallpaperSceneKind.AmbientParticles),
        nameof(DynamicWallpaperSceneKind.TopographicWave),
        nameof(DynamicWallpaperSceneKind.WeatherAtmosphere)
    ];

    public static DynamicWeatherCondition MapWmoWeatherCode(int wmoCode) => wmoCode switch
    {
        <= 1 => DynamicWeatherCondition.Clear,
        2 => DynamicWeatherCondition.PartlyCloudy,
        3 => DynamicWeatherCondition.Cloudy,
        45 or 48 => DynamicWeatherCondition.Fog,
        >= 51 and <= 67 => DynamicWeatherCondition.Rain,
        >= 71 and <= 77 => DynamicWeatherCondition.Snow,
        >= 80 and <= 82 => DynamicWeatherCondition.Rain,
        85 or 86 => DynamicWeatherCondition.Snow,
        >= 95 => DynamicWeatherCondition.Storm,
        _ => DynamicWeatherCondition.PartlyCloudy
    };

    public static DynamicWallpaperFrameState EvaluateFrame(
        DynamicWallpaperParameters parameters,
        DateTime localTime,
        WeatherSnapshot? cachedWeather,
        double elapsedSeconds,
        double normalizedPointerX = 0.5,
        double normalizedPointerY = 0.5,
        bool globalReducedMotion = false)
    {
        double hour = Math.Clamp(localTime.Hour + localTime.Minute / 60.0 + localTime.Second / 3600.0, 0.0, 24.0);
        var slot = WallpaperStudioController.ResolveTimeSlot(TimeOnly.FromDateTime(localTime));

        bool hasCache = parameters.UseWeatherCache && cachedWeather is not null;
        DynamicWeatherCondition weather = hasCache
            ? MapWmoWeatherCode(cachedWeather!.WeatherCode)
            : DynamicWeatherCondition.Clear;
        double wind = hasCache ? Math.Clamp(cachedWeather!.WindSpeedKmh, 0.0, 120.0) : 8.0;
        string sourceSummary = hasCache
            ? $"{cachedWeather!.CityName} · {cachedWeather.TemperatureC:F0}°C ({weather})"
            : "Time-of-day only (no cached weather)";

        bool staticReduced = globalReducedMotion || parameters.ReducedMotionStatic;
        double phase = staticReduced ? 0.0 : Math.Max(0.0, elapsedSeconds);
        bool pointerActive = parameters.PointerInteractive && !staticReduced;
        double px = pointerActive ? Math.Clamp(normalizedPointerX, 0.0, 1.0) : 0.5;
        double py = pointerActive ? Math.Clamp(normalizedPointerY, 0.0, 1.0) : 0.5;

        var (skyTop, skyMid, skyBot, glow1, glow2) = ComputeTimePalette(hour, parameters.Scene);
        (skyTop, skyMid, skyBot, glow1, glow2) = ApplyWeatherTint(weather, skyTop, skyMid, skyBot, glow1, glow2);

        // Star intensity peaks at night (21:00..05:00), muted by heavy clouds/fog
        double rawStars = hour < 5.0 || hour >= 21.0
            ? 1.0
            : hour < 7.0
                ? Math.Clamp((7.0 - hour) / 2.0, 0.0, 1.0)
                : hour >= 19.0
                    ? Math.Clamp((hour - 19.0) / 2.0, 0.0, 1.0)
                    : 0.0;
        double cloudMask = weather switch
        {
            DynamicWeatherCondition.Clear => 1.0,
            DynamicWeatherCondition.PartlyCloudy => 0.65,
            DynamicWeatherCondition.Fog => 0.25,
            _ => 0.15
        };
        double starIntensity = Math.Clamp(rawStars * cloudMask, 0.0, 1.0);

        // Sun / moon arc across the upper sky
        double dayArc = Math.Clamp((hour - 6.0) / 12.0, 0.0, 1.0);
        bool isDay = hour >= 6.0 && hour < 19.5;
        double arcT = isDay ? dayArc : ((hour >= 19.5 ? hour - 19.5 : hour + 4.5) / 10.5);
        arcT = Math.Clamp(arcT, 0.0, 1.0);
        double celX = 0.14 + arcT * 0.72;
        double celY = 0.56 - Math.Sin(arcT * Math.PI) * 0.36;

        double weatherIntensity = weather switch
        {
            DynamicWeatherCondition.Clear => 0.0,
            DynamicWeatherCondition.PartlyCloudy => 0.35,
            DynamicWeatherCondition.Cloudy => 0.65,
            DynamicWeatherCondition.Fog => 0.75,
            DynamicWeatherCondition.Rain => 0.80,
            DynamicWeatherCondition.Snow => 0.75,
            DynamicWeatherCondition.Storm => 1.0,
            _ => 0.0
        };

        return new DynamicWallpaperFrameState(
            Scene: parameters.Scene,
            TimeSlot: slot,
            HourOfDay: hour,
            Weather: weather,
            UsedWeatherCache: hasCache,
            WeatherSourceSummary: sourceSummary,
            WindSpeedKmh: wind,
            PhaseSeconds: phase,
            PointerX: px,
            PointerY: py,
            PointerInteractiveActive: pointerActive,
            IsReducedMotionStatic: staticReduced,
            SkyTop: skyTop,
            SkyMiddle: skyMid,
            SkyBottom: skyBot,
            PrimaryGlow: glow1,
            SecondaryGlow: glow2,
            StarIntensity: starIntensity,
            CelestialX: celX,
            CelestialY: celY,
            WeatherIntensity: weatherIntensity);
    }

    private static (Color Top, Color Mid, Color Bot, Color Glow1, Color Glow2) ComputeTimePalette(
        double hour,
        DynamicWallpaperSceneKind scene)
    {
        // Keyframe palettes at 0h (Night), 6h (Dawn), 10h (Morning), 15h (Afternoon), 19h (Sunset), 22h (Late Night)
        var stops = new (double H, Color Top, Color Mid, Color Bot, Color G1, Color G2)[]
        {
            (0.0,  Color.FromRgb(8, 12, 22),   Color.FromRgb(14, 24, 38),  Color.FromRgb(18, 34, 44),  Color.FromRgb(132, 232, 168), Color.FromRgb(94, 178, 245)),
            (6.0,  Color.FromRgb(24, 32, 58),  Color.FromRgb(74, 58, 92),  Color.FromRgb(166, 98, 92), Color.FromRgb(255, 176, 122), Color.FromRgb(144, 198, 255)),
            (10.0, Color.FromRgb(26, 62, 108), Color.FromRgb(56, 110, 152),Color.FromRgb(112, 162, 186),Color.FromRgb(182, 245, 178), Color.FromRgb(138, 214, 255)),
            (15.0, Color.FromRgb(20, 52, 92),  Color.FromRgb(42, 92, 134), Color.FromRgb(84, 134, 158), Color.FromRgb(164, 240, 190), Color.FromRgb(246, 206, 128)),
            (19.0, Color.FromRgb(24, 22, 48),  Color.FromRgb(76, 44, 72),  Color.FromRgb(146, 72, 62), Color.FromRgb(255, 156, 108), Color.FromRgb(188, 132, 242)),
            (22.0, Color.FromRgb(10, 14, 26),  Color.FromRgb(16, 26, 42),  Color.FromRgb(22, 38, 48),  Color.FromRgb(148, 242, 174), Color.FromRgb(102, 184, 248)),
            (24.0, Color.FromRgb(8, 12, 22),   Color.FromRgb(14, 24, 38),  Color.FromRgb(18, 34, 44),  Color.FromRgb(132, 232, 168), Color.FromRgb(94, 178, 245))
        };

        int idx = 0;
        while (idx < stops.Length - 2 && hour >= stops[idx + 1].H)
            idx++;

        var a = stops[idx];
        var b = stops[idx + 1];
        double span = Math.Max(0.001, b.H - a.H);
        double t = Math.Clamp((hour - a.H) / span, 0.0, 1.0);

        Color top = Lerp(a.Top, b.Top, t);
        Color mid = Lerp(a.Mid, b.Mid, t);
        Color bot = Lerp(a.Bot, b.Bot, t);
        Color g1 = Lerp(a.G1, b.G1, t);
        Color g2 = Lerp(a.G2, b.G2, t);

        // Subtle scene personality adjustment while preserving time-of-day coherence
        return scene switch
        {
            DynamicWallpaperSceneKind.SolarHorizon => (top, mid, Lerp(bot, g1, 0.16), g1, g2),
            DynamicWallpaperSceneKind.TopographicWave => (Darken(top, 0.85), Darken(mid, 0.85), Darken(bot, 0.82), g1, g2),
            DynamicWallpaperSceneKind.AmbientParticles => (Darken(top, 0.78), Darken(mid, 0.80), Darken(bot, 0.85), g2, g1),
            _ => (top, mid, bot, g1, g2)
        };
    }

    private static (Color Top, Color Mid, Color Bot, Color G1, Color G2) ApplyWeatherTint(
        DynamicWeatherCondition weather,
        Color top, Color mid, Color bot, Color g1, Color g2)
    {
        return weather switch
        {
            DynamicWeatherCondition.PartlyCloudy =>
                (Lerp(top, Color.FromRgb(42, 52, 66), 0.18), Lerp(mid, Color.FromRgb(64, 76, 92), 0.16), bot, g1, g2),
            DynamicWeatherCondition.Cloudy =>
                (Lerp(top, Color.FromRgb(44, 52, 62), 0.42), Lerp(mid, Color.FromRgb(64, 74, 86), 0.38), Lerp(bot, Color.FromRgb(78, 88, 98), 0.32), Lerp(g1, Colors.LightSlateGray, 0.25), g2),
            DynamicWeatherCondition.Fog =>
                (Lerp(top, Color.FromRgb(76, 86, 94), 0.48), Lerp(mid, Color.FromRgb(96, 108, 116), 0.48), Lerp(bot, Color.FromRgb(116, 128, 134), 0.45), Lerp(g1, Colors.Gainsboro, 0.35), g2),
            DynamicWeatherCondition.Rain =>
                (Lerp(top, Color.FromRgb(16, 26, 40), 0.45), Lerp(mid, Color.FromRgb(26, 44, 62), 0.42), Lerp(bot, Color.FromRgb(36, 58, 76), 0.38), Color.FromRgb(118, 198, 246), Color.FromRgb(142, 232, 206)),
            DynamicWeatherCondition.Snow =>
                (Lerp(top, Color.FromRgb(32, 46, 68), 0.32), Lerp(mid, Color.FromRgb(62, 82, 104), 0.32), Lerp(bot, Color.FromRgb(108, 128, 146), 0.30), Color.FromRgb(198, 232, 255), Color.FromRgb(168, 214, 248)),
            DynamicWeatherCondition.Storm =>
                (Lerp(top, Color.FromRgb(12, 14, 28), 0.62), Lerp(mid, Color.FromRgb(24, 26, 46), 0.56), Lerp(bot, Color.FromRgb(34, 38, 58), 0.50), Color.FromRgb(158, 144, 255), Color.FromRgb(114, 196, 255)),
            _ => (top, mid, bot, g1, g2)
        };
    }

    private static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Clamp(Math.Round(a.R + (b.R - a.R) * t), 0, 255),
        (byte)Math.Clamp(Math.Round(a.G + (b.G - a.G) * t), 0, 255),
        (byte)Math.Clamp(Math.Round(a.B + (b.B - a.B) * t), 0, 255));

    private static Color Darken(Color c, double factor) => Color.FromRgb(
        (byte)Math.Clamp(Math.Round(c.R * factor), 0, 255),
        (byte)Math.Clamp(Math.Round(c.G * factor), 0, 255),
        (byte)Math.Clamp(Math.Round(c.B * factor), 0, 255));
}
