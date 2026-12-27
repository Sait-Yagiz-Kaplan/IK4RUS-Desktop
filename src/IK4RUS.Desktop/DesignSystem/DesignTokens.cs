using System.Windows.Media;

namespace IK4RUS.Desktop.DesignSystem;

/// <summary>
/// Centralized design tokens for IK4RUS Desktop V0.1.5.
/// 90% matte obsidian neutral surfaces, pistachio accent reserved for active/selected states.
/// </summary>
public static class DesignTokens
{
    // Exact V0.1.5 Owner Palette
    public const string BgHex = "#080A09";
    public const string SurfaceHex = "#121513";
    public const string ElevatedHex = "#1B201D";
    public const string AccentHex = "#B5F5A2";
    public const string MutedAccentHex = "#779F70";
    public const string TextHex = "#F1F3EF";
    public const string SecondaryTextHex = "#A1AAA3";
    public const string InactiveHex = "#777F79";

    // Semantic status colors (restrained)
    public const string WarnHex = "#E5B567";
    public const string ErrorHex = "#DF7575";

    // Material tones (smoked translucent matte glass)
    public const string SmokedSurfaceHex = "#EB121513";
    public const string SmokedElevatedHex = "#E61B201D";
    public const string RecessedSurfaceHex = "#0E110F";

    public static Color BgColor => (Color)ColorConverter.ConvertFromString(BgHex);
    public static Color SurfaceColor => (Color)ColorConverter.ConvertFromString(SurfaceHex);
    public static Color ElevatedColor => (Color)ColorConverter.ConvertFromString(ElevatedHex);
    public static Color AccentColor => (Color)ColorConverter.ConvertFromString(AccentHex);
    public static Color MutedAccentColor => (Color)ColorConverter.ConvertFromString(MutedAccentHex);
    public static Color TextColor => (Color)ColorConverter.ConvertFromString(TextHex);
    public static Color SecondaryTextColor => (Color)ColorConverter.ConvertFromString(SecondaryTextHex);
    public static Color InactiveColor => (Color)ColorConverter.ConvertFromString(InactiveHex);
    public static Color WarnColor => (Color)ColorConverter.ConvertFromString(WarnHex);
    public static Color ErrorColor => (Color)ColorConverter.ConvertFromString(ErrorHex);

    // Spatial scale
    public const double SpaceXs = 4.0;
    public const double SpaceSm = 8.0;
    public const double SpaceMd = 16.0;
    public const double SpaceLg = 24.0;
    public const double SpaceXl = 32.0;

    // Motion durations (ms) — aligned to V0.3.5 spec
    public const int HoverMs = 130;       // 100–160ms
    public const int ContentMs = 195;     // 160–240ms
    public const int PanelOpenMs = 220;   // V0.3.5 default 220ms (100–500ms)
    public const int PanelCloseMs = 170;  // V0.3.5 default 170ms (100–400ms)
    public const int CoreMorphMs = 300;   // Smooth natural capsule morph
    public const int StaggerMs = 28;      // 25–40ms
    public const double ParallaxMaxDip = 2.5; // 2–3 DIP
}
