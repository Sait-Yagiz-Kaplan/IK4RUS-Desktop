using System.Windows.Media;

namespace IK4RUS.Desktop.DesignSystem.Themes;

/// <summary>
/// Full 20-role color palette + material parameters for an IK4RUS Desktop V0.3 theme.
/// All colors are stored as validated HEX strings (#RRGGBB or #AARRGGBB) so theme JSON
/// remains strictly data-only (zero executable code or XAML).
/// </summary>
public sealed class ThemePalette
{
    public string PrimaryAccent { get; set; } = "#B5F5A2";
    public string SecondaryAccent { get; set; } = "#74C98B";
    public string Background { get; set; } = "#0C100D";
    public string Surface { get; set; } = "#151B16";
    public string ElevatedSurface { get; set; } = "#1E2620";
    public string HoverSurface { get; set; } = "#242E26";
    public string PressedSurface { get; set; } = "#111612";
    public string SelectedSurface { get; set; } = "#20B5F5A2";
    public string PrimaryText { get; set; } = "#F2F6F3";
    public string SecondaryText { get; set; } = "#A8B5AC";
    public string MutedText { get; set; } = "#7C8A80";
    public string Border { get; set; } = "#2A362D";
    public string Divider { get; set; } = "#1C241E";
    public string Glow { get; set; } = "#44B5F5A2";
    public string Shadow { get; set; } = "#000000";
    public string Progress { get; set; } = "#B5F5A2";
    public string Visualizer { get; set; } = "#B5F5A2";
    public string Success { get; set; } = "#78DF9B";
    public string Warning { get; set; } = "#E8BA6A";
    public string Error { get; set; } = "#E57373";

    // Material & geometry tuning (Theme Studio 1.0 + 2.0)
    public double BorderIntensity { get; set; } = 0.55; // 0.0 .. 1.0
    public double GlowIntensity { get; set; } = 0.35;   // 0.0 .. 1.0
    public double PanelOpacity { get; set; } = 0.96;    // 0.75 .. 1.0
    public double CornerRadius { get; set; } = 16.0;    // 8.0 .. 24.0
    public bool IsLightTheme { get; set; }
    public bool OledPureBlackMode { get; set; }
    public bool UseGradientAccent { get; set; }
    public string FontFamilyName { get; set; } = "Inter";
    public double FontScale { get; set; } = 1.0;        // 0.85 .. 1.25
    public string IconStyle { get; set; } = "Outline";  // Outline | Bold | Minimal
    public double ShadowIntensity { get; set; } = 0.62; // 0.0 .. 1.0
    public double GlassIntensity { get; set; } = 0.55;  // 0.0 .. 1.0
    public string AnimationStyle { get; set; } = "Balanced"; // Snappy | Balanced | Fluid | Reduced

    public ThemePalette Clone() => new()
    {
        PrimaryAccent = PrimaryAccent,
        SecondaryAccent = SecondaryAccent,
        Background = Background,
        Surface = Surface,
        ElevatedSurface = ElevatedSurface,
        HoverSurface = HoverSurface,
        PressedSurface = PressedSurface,
        SelectedSurface = SelectedSurface,
        PrimaryText = PrimaryText,
        SecondaryText = SecondaryText,
        MutedText = MutedText,
        Border = Border,
        Divider = Divider,
        Glow = Glow,
        Shadow = Shadow,
        Progress = Progress,
        Visualizer = Visualizer,
        Success = Success,
        Warning = Warning,
        Error = Error,
        BorderIntensity = BorderIntensity,
        GlowIntensity = GlowIntensity,
        PanelOpacity = PanelOpacity,
        CornerRadius = CornerRadius,
        IsLightTheme = IsLightTheme,
        OledPureBlackMode = OledPureBlackMode,
        UseGradientAccent = UseGradientAccent,
        FontFamilyName = FontFamilyName,
        FontScale = FontScale,
        IconStyle = IconStyle,
        ShadowIntensity = ShadowIntensity,
        GlassIntensity = GlassIntensity,
        AnimationStyle = AnimationStyle
    };

    public ResolvedThemePalette Resolve()
    {
        bool oled = OledPureBlackMode && !IsLightTheme;
        Color bg = oled ? Color.FromRgb(0x00, 0x00, 0x00) : ThemeColorMath.ParseHexOrFallback(Background, Color.FromRgb(0x0C, 0x10, 0x0D));
        Color surf = oled ? Color.FromRgb(0x05, 0x05, 0x05) : ThemeColorMath.ParseHexOrFallback(Surface, Color.FromRgb(0x15, 0x1B, 0x16));
        Color elev = oled ? Color.FromRgb(0x0E, 0x0E, 0x0E) : ThemeColorMath.ParseHexOrFallback(ElevatedSurface, Color.FromRgb(0x1E, 0x26, 0x20));
        Color hover = oled ? Color.FromRgb(0x16, 0x16, 0x16) : ThemeColorMath.ParseHexOrFallback(HoverSurface, Color.FromRgb(0x24, 0x2E, 0x26));
        Color pressed = oled ? Color.FromRgb(0x00, 0x00, 0x00) : ThemeColorMath.ParseHexOrFallback(PressedSurface, Color.FromRgb(0x11, 0x16, 0x12));

        return new(
            PrimaryAccent: ThemeColorMath.ParseHexOrFallback(PrimaryAccent, Color.FromRgb(0xB5, 0xF5, 0xA2)),
            SecondaryAccent: ThemeColorMath.ParseHexOrFallback(SecondaryAccent, Color.FromRgb(0x74, 0xC9, 0x8B)),
            Background: bg,
            Surface: surf,
            ElevatedSurface: elev,
            HoverSurface: hover,
            PressedSurface: pressed,
            SelectedSurface: ThemeColorMath.ParseHexOrFallback(SelectedSurface, Color.FromArgb(0x22, 0xB5, 0xF5, 0xA2)),
            PrimaryText: ThemeColorMath.ParseHexOrFallback(PrimaryText, IsLightTheme ? Color.FromRgb(0x14, 0x18, 0x1F) : Color.FromRgb(0xF2, 0xF6, 0xF3)),
            SecondaryText: ThemeColorMath.ParseHexOrFallback(SecondaryText, IsLightTheme ? Color.FromRgb(0x47, 0x4E, 0x57) : Color.FromRgb(0xA8, 0xB5, 0xAC)),
            MutedText: ThemeColorMath.ParseHexOrFallback(MutedText, IsLightTheme ? Color.FromRgb(0x5B, 0x63, 0x6E) : Color.FromRgb(0x7C, 0x8A, 0x80)),
            Border: ThemeColorMath.ParseHexOrFallback(Border, Color.FromRgb(0x2A, 0x36, 0x2D)),
            Divider: ThemeColorMath.ParseHexOrFallback(Divider, Color.FromRgb(0x1C, 0x24, 0x1E)),
            Glow: ThemeColorMath.ParseHexOrFallback(Glow, Color.FromArgb(0x44, 0xB5, 0xF5, 0xA2)),
            Shadow: ThemeColorMath.ParseHexOrFallback(Shadow, Color.FromRgb(0x00, 0x00, 0x00)),
            Progress: ThemeColorMath.ParseHexOrFallback(Progress, Color.FromRgb(0xB5, 0xF5, 0xA2)),
            Visualizer: ThemeColorMath.ParseHexOrFallback(Visualizer, Color.FromRgb(0xB5, 0xF5, 0xA2)),
            Success: ThemeColorMath.ParseHexOrFallback(Success, Color.FromRgb(0x78, 0xDF, 0x9B)),
            Warning: ThemeColorMath.ParseHexOrFallback(Warning, Color.FromRgb(0xE8, 0xBA, 0x6A)),
            Error: ThemeColorMath.ParseHexOrFallback(Error, Color.FromRgb(0xE5, 0x73, 0x73)),
            BorderIntensity: Math.Clamp(BorderIntensity, 0.0, 1.0),
            GlowIntensity: Math.Clamp(GlowIntensity, 0.0, 1.0),
            PanelOpacity: Math.Clamp(PanelOpacity, 0.75, 1.0),
            CornerRadius: Math.Clamp(CornerRadius, 8.0, 24.0),
            IsLightTheme: IsLightTheme,
            OledPureBlackMode: oled,
            UseGradientAccent: UseGradientAccent,
            FontFamilyName: string.IsNullOrWhiteSpace(FontFamilyName) ? "Inter" : FontFamilyName.Trim(),
            FontScale: Math.Clamp(FontScale <= 0 ? 1.0 : FontScale, 0.85, 1.25),
            IconStyle: string.IsNullOrWhiteSpace(IconStyle) ? "Outline" : IconStyle.Trim(),
            ShadowIntensity: Math.Clamp(ShadowIntensity, 0.0, 1.0),
            GlassIntensity: Math.Clamp(GlassIntensity, 0.0, 1.0),
            AnimationStyle: string.IsNullOrWhiteSpace(AnimationStyle) ? "Balanced" : AnimationStyle.Trim());
    }
}

public sealed record ResolvedThemePalette(
    Color PrimaryAccent,
    Color SecondaryAccent,
    Color Background,
    Color Surface,
    Color ElevatedSurface,
    Color HoverSurface,
    Color PressedSurface,
    Color SelectedSurface,
    Color PrimaryText,
    Color SecondaryText,
    Color MutedText,
    Color Border,
    Color Divider,
    Color Glow,
    Color Shadow,
    Color Progress,
    Color Visualizer,
    Color Success,
    Color Warning,
    Color Error,
    double BorderIntensity,
    double GlowIntensity,
    double PanelOpacity,
    double CornerRadius,
    bool IsLightTheme = false,
    bool OledPureBlackMode = false,
    bool UseGradientAccent = false,
    string FontFamilyName = "Inter",
    double FontScale = 1.0,
    string IconStyle = "Outline",
    double ShadowIntensity = 0.62,
    double GlassIntensity = 0.55,
    string AnimationStyle = "Balanced")
{
    public static ResolvedThemePalette Lerp(ResolvedThemePalette a, ResolvedThemePalette b, double t)
    {
        double k = Math.Clamp(t, 0.0, 1.0);
        return new ResolvedThemePalette(
            ThemeColorMath.Lerp(a.PrimaryAccent, b.PrimaryAccent, k),
            ThemeColorMath.Lerp(a.SecondaryAccent, b.SecondaryAccent, k),
            ThemeColorMath.Lerp(a.Background, b.Background, k),
            ThemeColorMath.Lerp(a.Surface, b.Surface, k),
            ThemeColorMath.Lerp(a.ElevatedSurface, b.ElevatedSurface, k),
            ThemeColorMath.Lerp(a.HoverSurface, b.HoverSurface, k),
            ThemeColorMath.Lerp(a.PressedSurface, b.PressedSurface, k),
            ThemeColorMath.Lerp(a.SelectedSurface, b.SelectedSurface, k),
            ThemeColorMath.Lerp(a.PrimaryText, b.PrimaryText, k),
            ThemeColorMath.Lerp(a.SecondaryText, b.SecondaryText, k),
            ThemeColorMath.Lerp(a.MutedText, b.MutedText, k),
            ThemeColorMath.Lerp(a.Border, b.Border, k),
            ThemeColorMath.Lerp(a.Divider, b.Divider, k),
            ThemeColorMath.Lerp(a.Glow, b.Glow, k),
            ThemeColorMath.Lerp(a.Shadow, b.Shadow, k),
            ThemeColorMath.Lerp(a.Progress, b.Progress, k),
            ThemeColorMath.Lerp(a.Visualizer, b.Visualizer, k),
            ThemeColorMath.Lerp(a.Success, b.Success, k),
            ThemeColorMath.Lerp(a.Warning, b.Warning, k),
            ThemeColorMath.Lerp(a.Error, b.Error, k),
            a.BorderIntensity + (b.BorderIntensity - a.BorderIntensity) * k,
            a.GlowIntensity + (b.GlowIntensity - a.GlowIntensity) * k,
            a.PanelOpacity + (b.PanelOpacity - a.PanelOpacity) * k,
            a.CornerRadius + (b.CornerRadius - a.CornerRadius) * k,
            k >= 0.5 ? b.IsLightTheme : a.IsLightTheme,
            k >= 0.5 ? b.OledPureBlackMode : a.OledPureBlackMode,
            k >= 0.5 ? b.UseGradientAccent : a.UseGradientAccent,
            k >= 0.5 ? b.FontFamilyName : a.FontFamilyName,
            a.FontScale + (b.FontScale - a.FontScale) * k,
            k >= 0.5 ? b.IconStyle : a.IconStyle,
            a.ShadowIntensity + (b.ShadowIntensity - a.ShadowIntensity) * k,
            a.GlassIntensity + (b.GlassIntensity - a.GlassIntensity) * k,
            k >= 0.5 ? b.AnimationStyle : a.AnimationStyle);
    }

    public ThemePalette ToHexPalette() => new()
    {
        PrimaryAccent = ThemeColorMath.ToHexRgb(PrimaryAccent),
        SecondaryAccent = ThemeColorMath.ToHexRgb(SecondaryAccent),
        Background = ThemeColorMath.ToHexRgb(Background),
        Surface = ThemeColorMath.ToHexRgb(Surface),
        ElevatedSurface = ThemeColorMath.ToHexRgb(ElevatedSurface),
        HoverSurface = ThemeColorMath.ToHexRgb(HoverSurface),
        PressedSurface = ThemeColorMath.ToHexRgb(PressedSurface),
        SelectedSurface = ThemeColorMath.ToHexArgb(SelectedSurface),
        PrimaryText = ThemeColorMath.ToHexRgb(PrimaryText),
        SecondaryText = ThemeColorMath.ToHexRgb(SecondaryText),
        MutedText = ThemeColorMath.ToHexRgb(MutedText),
        Border = ThemeColorMath.ToHexRgb(Border),
        Divider = ThemeColorMath.ToHexRgb(Divider),
        Glow = ThemeColorMath.ToHexArgb(Glow),
        Shadow = ThemeColorMath.ToHexRgb(Shadow),
        Progress = ThemeColorMath.ToHexRgb(Progress),
        Visualizer = ThemeColorMath.ToHexRgb(Visualizer),
        Success = ThemeColorMath.ToHexRgb(Success),
        Warning = ThemeColorMath.ToHexRgb(Warning),
        Error = ThemeColorMath.ToHexRgb(Error),
        BorderIntensity = BorderIntensity,
        GlowIntensity = GlowIntensity,
        PanelOpacity = PanelOpacity,
        CornerRadius = CornerRadius,
        IsLightTheme = IsLightTheme,
        OledPureBlackMode = OledPureBlackMode,
        UseGradientAccent = UseGradientAccent,
        FontFamilyName = FontFamilyName,
        FontScale = FontScale,
        IconStyle = IconStyle,
        ShadowIntensity = ShadowIntensity,
        GlassIntensity = GlassIntensity,
        AnimationStyle = AnimationStyle
    };
}

/// <summary>
/// WCAG 2.1 contrast calculation, sRGB/HSL conversions, safe HEX parsing, and palette derivation helpers.
/// </summary>
public static class ThemeColorMath
{
    public static bool TryParseHex(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        string s = hex.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (s.Length != 7 && s.Length != 9) return false;
        for (int i = 1; i < s.Length; i++)
        {
            char c = s[i];
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!ok) return false;
        }
        try
        {
            if (ColorConverter.ConvertFromString(s) is Color parsed)
            {
                color = parsed;
                return true;
            }
        }
        catch { }
        return false;
    }

    public static Color ParseHexOrFallback(string? hex, Color fallback) =>
        TryParseHex(hex, out var c) ? c : fallback;

    public static string ToHexRgb(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    public static string ToHexArgb(Color c) => c.A == 255 ? ToHexRgb(c) : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
        (byte)Math.Clamp(Math.Round(a.A + (b.A - a.A) * t), 0, 255),
        (byte)Math.Clamp(Math.Round(a.R + (b.R - a.R) * t), 0, 255),
        (byte)Math.Clamp(Math.Round(a.G + (b.G - a.G) * t), 0, 255),
        (byte)Math.Clamp(Math.Round(a.B + (b.B - a.B) * t), 0, 255));

    public static Color Blend(Color fg, Color bg, double amount) => Lerp(bg, fg, amount);

    public static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    public static Color Lighten(Color c, double amount) => Blend(Colors.White, c, Math.Clamp(amount, 0, 1));
    public static Color Darken(Color c, double amount) => Blend(Colors.Black, c, Math.Clamp(amount, 0, 1));

    /// <summary>
    /// WCAG 2.1 relative luminance for sRGB color (ignoring alpha; opaque channel values).
    /// </summary>
    public static double RelativeLuminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    /// <summary>
    /// WCAG 2.1 contrast ratio between foreground and background (range 1.0 .. 21.0).
    /// Target >= 4.5 for normal text.
    /// </summary>
    public static double ContrastRatio(Color fg, Color bg)
    {
        double l1 = RelativeLuminance(fg);
        double l2 = RelativeLuminance(bg);
        double hi = Math.Max(l1, l2);
        double lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    public static Color EnsureMinimumContrast(Color fg, Color bg, double minRatio = 4.5)
    {
        if (ContrastRatio(fg, bg) >= minRatio) return fg;
        double bgLum = RelativeLuminance(bg);
        Color target = bgLum < 0.35 ? Color.FromRgb(0xF5, 0xF7, 0xF5) : Color.FromRgb(0x10, 0x12, 0x11);
        for (int step = 1; step <= 20; step++)
        {
            Color candidate = Lerp(fg, target, step / 20.0);
            if (ContrastRatio(candidate, bg) >= minRatio)
                return candidate;
        }
        return target;
    }

    public static (double H, double S, double L) RgbToHsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2.0;
        double h = 0, s = 0;

        if (Math.Abs(max - min) > 1e-6)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (Math.Abs(max - r) < 1e-6) h = (g - b) / d + (g < b ? 6.0 : 0.0);
            else if (Math.Abs(max - g) < 1e-6) h = (b - r) / d + 2.0;
            else h = (r - g) / d + 4.0;
            h /= 6.0;
        }
        return (h * 360.0, s, l);
    }

    public static Color HslToRgb(double hDeg, double s, double l)
    {
        double h = ((hDeg % 360.0) + 360.0) % 360.0 / 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        l = Math.Clamp(l, 0.0, 1.0);

        if (s < 1e-6)
        {
            byte gray = (byte)Math.Round(l * 255.0);
            return Color.FromRgb(gray, gray, gray);
        }

        double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
        double p = 2.0 * l - q;

        static double Hue2Rgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 1.0 / 2.0) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }

        return Color.FromRgb(
            (byte)Math.Clamp(Math.Round(Hue2Rgb(p, q, h + 1.0 / 3.0) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(Hue2Rgb(p, q, h) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(Hue2Rgb(p, q, h - 1.0 / 3.0) * 255.0), 0, 255));
    }

    /// <summary>
    /// Builds a full cohesive 20-role dark matte ThemePalette from 4 core anchor colors
    /// (PrimaryAccent, SecondaryAccent, Background, Surface) while enforcing >= 4.5:1 text contrast.
    /// </summary>
    public static ThemePalette BuildCohesivePalette(
        string primaryHex,
        string secondaryHex,
        string backgroundHex,
        string surfaceHex,
        string? primaryTextHex = null,
        string? secondaryTextHex = null,
        string? mutedTextHex = null,
        double borderIntensity = 0.55,
        double glowIntensity = 0.35,
        double panelOpacity = 0.96,
        double cornerRadius = 16.0)
    {
        Color primary = ParseHexOrFallback(primaryHex, Color.FromRgb(0xB5, 0xF5, 0xA2));
        Color secondary = ParseHexOrFallback(secondaryHex, Color.FromRgb(0x74, 0xC9, 0x8B));
        Color bg = ParseHexOrFallback(backgroundHex, Color.FromRgb(0x0C, 0x10, 0x0D));
        Color surface = ParseHexOrFallback(surfaceHex, Color.FromRgb(0x15, 0x1B, 0x16));

        Color elevated = Lighten(surface, 0.065);
        Color hover = Lighten(surface, 0.11);
        Color pressed = Darken(surface, 0.18);
        Color selected = WithAlpha(primary, 0x22);

        Color primaryText = primaryTextHex is not null
            ? ParseHexOrFallback(primaryTextHex, Color.FromRgb(0xF5, 0xF6, 0xF7))
            : Blend(primary, Color.FromRgb(0xF5, 0xF6, 0xF7), 0.02);
        primaryText = EnsureMinimumContrast(primaryText, surface, 10.0);

        Color secondaryText = secondaryTextHex is not null
            ? ParseHexOrFallback(secondaryTextHex, Color.FromRgb(0xBD, 0xBF, 0xC2))
            : Blend(primary, Color.FromRgb(0xBD, 0xBF, 0xC2), 0.025);
        secondaryText = EnsureMinimumContrast(secondaryText, surface, 5.5);

        Color mutedText = mutedTextHex is not null
            ? ParseHexOrFallback(mutedTextHex, Color.FromRgb(0x92, 0x95, 0x99))
            : Blend(secondary, Color.FromRgb(0x92, 0x95, 0x99), 0.025);
        mutedText = EnsureMinimumContrast(mutedText, bg, 4.6);

        Color border = Blend(primary, Lighten(surface, 0.16), 0.16);
        Color divider = Lighten(surface, 0.06);
        Color glow = WithAlpha(primary, 0x48);

        return new ThemePalette
        {
            PrimaryAccent = ToHexRgb(primary),
            SecondaryAccent = ToHexRgb(secondary),
            Background = ToHexRgb(bg),
            Surface = ToHexRgb(surface),
            ElevatedSurface = ToHexRgb(elevated),
            HoverSurface = ToHexRgb(hover),
            PressedSurface = ToHexRgb(pressed),
            SelectedSurface = ToHexArgb(selected),
            PrimaryText = ToHexRgb(primaryText),
            SecondaryText = ToHexRgb(secondaryText),
            MutedText = ToHexRgb(mutedText),
            Border = ToHexRgb(border),
            Divider = ToHexRgb(divider),
            Glow = ToHexArgb(glow),
            Shadow = "#000000",
            Progress = ToHexRgb(primary),
            Visualizer = ToHexRgb(primary),
            Success = "#78DF9B",
            Warning = "#EAB865",
            Error = "#EB6F75",
            BorderIntensity = borderIntensity,
            GlowIntensity = glowIntensity,
            PanelOpacity = panelOpacity,
            CornerRadius = cornerRadius,
            IsLightTheme = false
        };
    }

    /// <summary>
    /// Builds a full cohesive 20-role light ThemePalette (e.g. Porcelain) enforcing neutral dark text
    /// with WCAG >= 4.5:1 (primary >= 10:1, secondary >= 5.5:1) and subtle architectural hairlines.
    /// </summary>
    public static ThemePalette BuildCohesiveLightPalette(
        string primaryHex,
        string secondaryHex,
        string backgroundHex,
        string surfaceHex,
        double borderIntensity = 0.45,
        double glowIntensity = 0.20,
        double panelOpacity = 0.96,
        double cornerRadius = 16.0)
    {
        Color primary = ParseHexOrFallback(primaryHex, Color.FromRgb(0x47, 0x55, 0x69));
        Color secondary = ParseHexOrFallback(secondaryHex, Color.FromRgb(0x64, 0x74, 0x8B));
        Color bg = ParseHexOrFallback(backgroundHex, Color.FromRgb(0xF5, 0xF5, 0xF5));
        Color surface = ParseHexOrFallback(surfaceHex, Color.FromRgb(0xFF, 0xFF, 0xFF));

        Color elevated = Color.FromRgb(0xFA, 0xFA, 0xFB);
        Color hover = Darken(surface, 0.055);
        Color pressed = Darken(surface, 0.11);
        Color selected = WithAlpha(primary, 0x22);

        Color primaryText = EnsureMinimumContrast(Color.FromRgb(0x16, 0x1A, 0x20), surface, 10.5);
        Color secondaryText = EnsureMinimumContrast(Color.FromRgb(0x4A, 0x50, 0x58), surface, 5.8);
        Color mutedText = EnsureMinimumContrast(Color.FromRgb(0x5A, 0x61, 0x6A), bg, 4.8);

        Color border = Blend(primary, Color.FromRgb(0xD5, 0xD9, 0xDF), 0.18);
        Color divider = Color.FromRgb(0xE4, 0xE7, 0xEC);
        Color glow = WithAlpha(primary, 0x30);

        return new ThemePalette
        {
            PrimaryAccent = ToHexRgb(primary),
            SecondaryAccent = ToHexRgb(secondary),
            Background = ToHexRgb(bg),
            Surface = ToHexRgb(surface),
            ElevatedSurface = ToHexRgb(elevated),
            HoverSurface = ToHexRgb(hover),
            PressedSurface = ToHexRgb(pressed),
            SelectedSurface = ToHexArgb(selected),
            PrimaryText = ToHexRgb(primaryText),
            SecondaryText = ToHexRgb(secondaryText),
            MutedText = ToHexRgb(mutedText),
            Border = ToHexRgb(border),
            Divider = ToHexRgb(divider),
            Glow = ToHexArgb(glow),
            Shadow = "#1E293B",
            Progress = ToHexRgb(primary),
            Visualizer = ToHexRgb(primary),
            Success = "#16803C",
            Warning = "#B45309",
            Error = "#B91C1C",
            BorderIntensity = borderIntensity,
            GlowIntensity = glowIntensity,
            PanelOpacity = panelOpacity,
            CornerRadius = cornerRadius,
            IsLightTheme = true,
            ShadowIntensity = 0.28,
            GlassIntensity = 0.45
        };
    }

    /// <summary>
    /// Parses HEX (#RRGGBB / #AARRGGBB), rgb(r, g, b), or hsl(h, s%, l%) color strings safely for Theme Studio 2.0.
    /// </summary>
    public static bool TryParseFlexibleColor(string? input, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(input)) return false;
        string s = input.Trim();

        if (s.StartsWith('#'))
        {
            return TryParseHex(s, out color);
        }

        if (s.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && s.EndsWith(')'))
        {
            var parts = s[4..^1].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3 &&
                int.TryParse(parts[0], out int r) &&
                int.TryParse(parts[1], out int g) &&
                int.TryParse(parts[2], out int b))
            {
                color = Color.FromRgb((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255));
                return true;
            }
            return false;
        }

        if (s.StartsWith("hsl(", StringComparison.OrdinalIgnoreCase) && s.EndsWith(')'))
        {
            var parts = s[4..^1].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3 &&
                double.TryParse(parts[0].TrimEnd('°'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double h) &&
                double.TryParse(parts[1].TrimEnd('%'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sat) &&
                double.TryParse(parts[2].TrimEnd('%'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double lig))
            {
                double s01 = sat > 1.0 ? sat / 100.0 : sat;
                double l01 = lig > 1.0 ? lig / 100.0 : lig;
                color = HslToRgb(h, s01, l01);
                return true;
            }
            return false;
        }

        return false;
    }
}

/// <summary>
/// Bounded undo/redo history stack for Theme Studio 2.0 live palette editing.
/// </summary>
public sealed class ThemePaletteHistory
{
    private readonly int _maxDepth;
    private readonly List<ThemePalette> _undo = [];
    private readonly List<ThemePalette> _redo = [];

    public ThemePaletteHistory(int maxDepth = 40)
    {
        _maxDepth = Math.Clamp(maxDepth, 5, 100);
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    public void RecordSnapshot(ThemePalette beforeEdit)
    {
        _undo.Add(beforeEdit.Clone());
        if (_undo.Count > _maxDepth) _undo.RemoveAt(0);
        _redo.Clear();
    }

    public ThemePalette? Undo(ThemePalette current)
    {
        if (_undo.Count == 0) return null;
        var prev = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(current.Clone());
        return prev.Clone();
    }

    public ThemePalette? Redo(ThemePalette current)
    {
        if (_redo.Count == 0) return null;
        var next = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(current.Clone());
        return next.Clone();
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
