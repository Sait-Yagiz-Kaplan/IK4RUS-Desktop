using System.Windows;
using System.Windows.Media;
using IK4RUS.Desktop.DesignSystem.Themes;

namespace IK4RUS.Desktop.DesignSystem;

public sealed record AccentThemePreset(
    string Key,
    string DisplayTr,
    string DisplayEn,
    string AccentHex,
    string MutedHex);

/// <summary>
/// Backward-compatible V0.2 accent facade + V0.3 ThemeManager bridge.
/// Preserves all V0.2 APIs while delegating full 20-role theme application to ThemeManager.
/// </summary>
public static class ThemeEngine
{
    public static readonly IReadOnlyList<AccentThemePreset> Presets =
    [
        new("Pistachio", "Antep Fıstığı", "Pistachio", "#B5F5A2", "#779F70"),
        new("IceBlue", "Buz Mavisi", "Ice Blue", "#9AD8F5", "#6B95AB"),
        new("Amber", "Kehribar", "Amber", "#EFC683", "#A4885A"),
        new("Monochrome", "Monokrom", "Monochrome", "#DCE0DA", "#8B938D"),
        new("Lavender", "Lavanta", "Lavender", "#C7B6F5", "#8B7EAD"),
        new("Custom", "Özel Renk", "Custom", "#B5F5A2", "#779F70")
    ];

    public static Color ResolveAccentColor(string? presetKey, string? customHex, out Color mutedColor)
    {
        if (string.Equals(presetKey, "Custom", StringComparison.OrdinalIgnoreCase) &&
            TryParseHexColor(customHex, out Color custom))
        {
            mutedColor = DeriveMuted(custom);
            return custom;
        }

        var preset = Presets.FirstOrDefault(p => string.Equals(p.Key, presetKey, StringComparison.OrdinalIgnoreCase))
                     ?? Presets[0];

        Color accent = (Color)ColorConverter.ConvertFromString(preset.AccentHex);
        mutedColor = (Color)ColorConverter.ConvertFromString(preset.MutedHex);
        return accent;
    }

    public static bool TryParseHexColor(string? hex, out Color color)
    {
        color = DesignTokens.AccentColor;
        if (!ThemeColorMath.TryParseHex(hex, out Color parsed)) return false;
        color = Color.FromRgb(parsed.R, parsed.G, parsed.B);
        return true;
    }

    public static void ApplyAccentToApplication(string? presetKey, string? customHex)
    {
        // Map legacy V0.2 calls seamlessly through the V0.3 ThemeEngine if it matches a built-in V0.3 theme
        var builtIn = BuiltInThemes.FindById(presetKey);
        if (builtIn is not null)
        {
            ThemeManager.Instance.SelectTheme(builtIn.Id, persist: false, transitionMs: 0);
            return;
        }

        var app = Application.Current;
        if (app is null) return;

        Color accent = ResolveAccentColor(presetKey, customHex, out Color muted);
        var basePalette = ThemeManager.Instance.SelectedTheme.Palette.Clone();
        basePalette.PrimaryAccent = ThemeColorMath.ToHexRgb(accent);
        basePalette.SecondaryAccent = ThemeColorMath.ToHexRgb(muted);
        basePalette.Progress = basePalette.PrimaryAccent;
        basePalette.Visualizer = basePalette.PrimaryAccent;

        new ThemeService().ApplyPaletteToResources(app.Resources, basePalette.Resolve());
    }

    public static double ResolveAnimationSpeedScale(string? speedName) =>
        speedName?.Trim().ToLowerInvariant() switch
        {
            "fast" => 0.72,
            "relaxed" or "slow" => 1.32,
            _ => 1.0
        };

    private static Color DeriveMuted(Color c) =>
        Color.FromRgb(
            (byte)Math.Clamp(c.R * 0.66, 0, 255),
            (byte)Math.Clamp(c.G * 0.66, 0, 255),
            (byte)Math.Clamp(c.B * 0.66, 0, 255));
}
