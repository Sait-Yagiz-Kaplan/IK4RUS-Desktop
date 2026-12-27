using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using IK4RUS.Desktop.Animation;

namespace IK4RUS.Desktop.DesignSystem.Themes;

/// <summary>
/// Writes a ResolvedThemePalette into WPF Application.Current.Resources so every open window,
/// panel, button, slider, scrollbar, tooltip, graph, dot-matrix display, and visualizer updates
/// immediately in real time without restarting the application.
/// All created brushes and effects are frozen for minimal WPF rendering overhead.
/// </summary>
public sealed class ThemeService
{
    private readonly Dictionary<uint, SolidColorBrush> _brushCache = new();
    private Color? _lastShadowColor;
    private double _lastShadowIntensity = -1.0;
    private bool _lastIsLight;

    public void ApplyPaletteToResources(ResourceDictionary res, ResolvedThemePalette p)
    {
        if (res is null) return;

        // 1. Canonical V0.3 20 Color Roles
        res["ThemePrimaryAccentColor"] = p.PrimaryAccent;
        res["ThemeSecondaryAccentColor"] = p.SecondaryAccent;
        res["ThemeBackgroundColor"] = p.Background;
        res["ThemeSurfaceColor"] = p.Surface;
        res["ThemeElevatedSurfaceColor"] = p.ElevatedSurface;
        res["ThemeHoverSurfaceColor"] = p.HoverSurface;
        res["ThemePressedSurfaceColor"] = p.PressedSurface;
        res["ThemeSelectedSurfaceColor"] = p.SelectedSurface;
        res["ThemePrimaryTextColor"] = p.PrimaryText;
        res["ThemeSecondaryTextColor"] = p.SecondaryText;
        res["ThemeMutedTextColor"] = p.MutedText;
        res["ThemeBorderColor"] = p.Border;
        res["ThemeDividerColor"] = p.Divider;
        res["ThemeGlowColor"] = p.Glow;
        res["ThemeShadowColor"] = p.Shadow;
        res["ThemeProgressColor"] = p.Progress;
        res["ThemeVisualizerColor"] = p.Visualizer;
        res["ThemeSuccessColor"] = p.Success;
        res["ThemeWarningColor"] = p.Warning;
        res["ThemeErrorColor"] = p.Error;

        // 2. Canonical V0.3 20 Solid Brushes
        res["PrimaryAccentBrush"] = FrozenBrush(p.PrimaryAccent);
        res["SecondaryAccentBrush"] = FrozenBrush(p.SecondaryAccent);
        res["BackgroundBrush"] = FrozenBrush(p.Background);
        res["ThemeSurfaceBrush"] = FrozenBrush(p.Surface);
        res["ElevatedSurfaceBrush"] = FrozenBrush(p.ElevatedSurface);
        res["HoverSurfaceBrush"] = FrozenBrush(p.HoverSurface);
        res["PressedSurfaceBrush"] = FrozenBrush(p.PressedSurface);
        res["SelectedSurfaceBrush"] = FrozenBrush(p.SelectedSurface);
        res["PrimaryTextBrush"] = FrozenBrush(p.PrimaryText);
        res["SecondaryTextBrush"] = FrozenBrush(p.SecondaryText);
        res["MutedTextBrush"] = FrozenBrush(p.MutedText);
        res["BorderBrushToken"] = FrozenBrush(p.Border);
        res["DividerBrush"] = FrozenBrush(p.Divider);
        res["GlowBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(p.Glow, (byte)Math.Clamp(p.GlowIntensity * 140.0, 12, 160)));
        res["ShadowBrush"] = FrozenBrush(p.Shadow);
        res["ProgressBrush"] = FrozenBrush(p.Progress);
        res["VisualizerBrush"] = FrozenBrush(p.Visualizer);
        res["SuccessBrush"] = FrozenBrush(p.Success);
        res["WarningBrush"] = FrozenBrush(p.Warning);
        res["ErrorBrush"] = FrozenBrush(p.Error);

        // 3. Full Dynamic Legacy Token Aliases (so ALL existing V0.1.5 / V0.2 / V0.2.5 XAML surfaces respond instantaneously!)
        byte borderTopA = (byte)Math.Clamp(Math.Round(24 + p.BorderIntensity * 60), 16, 110);
        byte borderMidA = (byte)Math.Clamp(Math.Round(10 + p.BorderIntensity * 28), 8, 56);
        byte borderBotA = (byte)Math.Clamp(Math.Round(6 + p.BorderIntensity * 16), 4, 34);
        byte hairlineA = (byte)Math.Clamp(Math.Round(16 + p.BorderIntensity * 34), 12, 64);
        byte hairlineSubtleA = (byte)Math.Clamp(Math.Round(10 + p.BorderIntensity * 20), 8, 40);
        byte hairlineFaintA = (byte)Math.Clamp(Math.Round(6 + p.BorderIntensity * 14), 5, 28);

        Color borderTint = p.IsLightTheme
            ? ThemeColorMath.Blend(p.PrimaryAccent, Color.FromRgb(0x0F, 0x17, 0x2A), 0.72)
            : ThemeColorMath.Blend(p.PrimaryAccent, Colors.White, 0.16);
        Color recessed = p.IsLightTheme
            ? ThemeColorMath.Darken(p.Background, 0.045)
            : ThemeColorMath.Darken(p.Background, 0.14);

        res["ColorBg"] = p.Background;
        res["ColorSurface"] = p.Surface;
        res["ColorElevated"] = p.ElevatedSurface;
        res["ColorAccent"] = p.PrimaryAccent;
        res["ColorMutedAccent"] = p.SecondaryAccent;
        res["ColorText"] = p.PrimaryText;
        res["ColorSecondary"] = p.SecondaryText;
        res["ColorInactive"] = p.MutedText;
        res["ColorWarn"] = p.Warning;
        res["ColorError"] = p.Error;
        res["ColorRecessed"] = recessed;
        res["ColorSurfaceHover"] = p.HoverSurface;
        res["ColorHairline"] = ThemeColorMath.WithAlpha(borderTint, hairlineA);
        res["ColorHairlineSubtle"] = ThemeColorMath.WithAlpha(borderTint, hairlineSubtleA);
        res["ColorHairlineFaint"] = ThemeColorMath.WithAlpha(borderTint, hairlineFaintA);
        res["ColorAccentWash"] = ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x16);
        res["ColorAccentWashStrong"] = ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x26);
        res["ColorAccentWashHover"] = ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x38);
        res["ColorAccentRim"] = ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x38);
        res["ColorBackdropDim"] = ThemeColorMath.WithAlpha(p.Background, 0x8C);

        res["BgBrush"] = FrozenBrush(p.Background);
        res["SurfaceBrush"] = FrozenBrush(p.Surface);
        res["ElevatedBrush"] = FrozenBrush(p.ElevatedSurface);
        res["AccentBrush"] = FrozenBrush(p.PrimaryAccent);
        res["MutedAccentBrush"] = FrozenBrush(p.SecondaryAccent);
        res["TextBrush"] = FrozenBrush(p.PrimaryText);
        res["SecondaryBrush"] = FrozenBrush(p.SecondaryText);
        res["InactiveBrush"] = FrozenBrush(p.MutedText);
        res["WarnBrush"] = FrozenBrush(p.Warning);

        res["RecessedBrush"] = FrozenBrush(recessed);
        res["SurfaceHoverBrush"] = FrozenBrush(p.HoverSurface);
        res["HairlineBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(borderTint, hairlineA));
        res["HairlineSubtleBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(borderTint, hairlineSubtleA));
        res["HairlineFaintBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(borderTint, hairlineFaintA));
        res["AccentWashBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x16));
        res["AccentWashStrongBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x26));
        res["AccentWashHoverBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x38));
        res["AccentRimBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(p.PrimaryAccent, 0x38));
        res["BackdropDimBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(p.Background, 0x8C));

        // Design System 2.0 Focus Ring, Skeleton, DotMatrix Unlit & Progress Track Tokens (dark & light coherent)
        res["FocusRingBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(p.PrimaryAccent, p.IsLightTheme ? (byte)0xD8 : (byte)0xCC));
        Color skelTint = p.IsLightTheme ? Color.FromRgb(0x0F, 0x17, 0x2A) : Colors.White;
        res["SkeletonBaseBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(skelTint, p.IsLightTheme ? (byte)0x14 : (byte)0x18));
        res["SkeletonHighlightBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(skelTint, p.IsLightTheme ? (byte)0x24 : (byte)0x2C));
        res["DotMatrixUnlitBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(skelTint, p.IsLightTheme ? (byte)0x16 : (byte)0x10));
        res["SubtleTileSurfaceBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(skelTint, p.IsLightTheme ? (byte)0x0C : (byte)0x0B));
        res["ProgressTrackBrush"] = FrozenBrush(ThemeColorMath.WithAlpha(skelTint, p.IsLightTheme ? (byte)0x20 : (byte)0x1D));

        // 4. Layered Physical Smoked Surfaces & Capsules driven by Surface + Background + PanelOpacity + GlassIntensity + IsLightTheme
        double glassFactor = Math.Clamp(1.0 - p.GlassIntensity * 0.18, 0.78, 1.0);
        byte surfAlpha = (byte)Math.Clamp(Math.Round(p.PanelOpacity * glassFactor * 252.0), 178, 252);
        byte dwmAlpha = (byte)Math.Clamp(Math.Round(p.PanelOpacity * glassFactor * 222.0), 152, 232);

        Color topSurf = p.IsLightTheme ? ThemeColorMath.Lighten(p.Surface, 0.02) : ThemeColorMath.Lighten(p.Surface, 0.045);
        Color botSurf = p.IsLightTheme ? ThemeColorMath.Blend(p.Background, p.Surface, 0.45) : ThemeColorMath.Blend(p.Background, p.Surface, 0.65);

        // V1.0 Theme Studio 2.0 tokens: Gradient Accent, Light Flag, Font Family & Scale, Icon Stroke, Glass & Animation Style
        double fontScale = Math.Clamp(p.FontScale <= 0 ? 1.0 : p.FontScale, 0.85, 1.25);
        res["ThemeIsLight"] = p.IsLightTheme;
        res["ThemeOledPureBlack"] = p.OledPureBlackMode;
        res["ThemeUseGradientAccent"] = p.UseGradientAccent;
        res["ThemeFontScale"] = fontScale;
        res["FontSizeCaption"] = Math.Round(10.5 * fontScale, 1);
        res["FontSizeSmall"] = Math.Round(11.5 * fontScale, 1);
        res["FontSizeBody"] = Math.Round(12.5 * fontScale, 1);
        res["FontSizeSubtitle"] = Math.Round(14.0 * fontScale, 1);
        res["FontSizeTitle"] = Math.Round(16.0 * fontScale, 1);
        res["FontSizeHero"] = Math.Round(20.0 * fontScale, 1);
        res["ThemeGlassIntensity"] = p.GlassIntensity;
        res["ThemeShadowIntensity"] = p.ShadowIntensity;
        res["ThemeIconStyle"] = p.IconStyle;
        res["ThemeAnimationStyle"] = p.AnimationStyle;
        res["ThemeIconStrokeThickness"] = p.IconStyle switch
        {
            "Bold" => 1.75,
            "Minimal" => 1.05,
            _ => 1.35
        };

        if (p.UseGradientAccent)
        {
            var accentGrad = new LinearGradientBrush(p.PrimaryAccent, p.SecondaryAccent, new Point(0, 0), new Point(1, 1));
            accentGrad.Freeze();
            res["AccentGradientBrush"] = accentGrad;
        }
        else
        {
            res["AccentGradientBrush"] = FrozenBrush(p.PrimaryAccent);
        }

        var primaryFont = ResolveFontFamily(p.FontFamilyName);
        res["FontPrimary"] = primaryFont;
        res["FontDisplay"] = primaryFont;

        res["SmokedSurfaceBrush"] = FrozenVerticalGradient(
            ThemeColorMath.WithAlpha(topSurf, (byte)Math.Max(180, surfAlpha - 4)), 0.0,
            ThemeColorMath.WithAlpha(p.Surface, surfAlpha), 0.30,
            ThemeColorMath.WithAlpha(botSurf, (byte)Math.Min(252, surfAlpha + 2)), 1.0);

        res["SmokedGlassDwmBrush"] = FrozenVerticalGradient(
            ThemeColorMath.WithAlpha(topSurf, (byte)Math.Max(155, dwmAlpha - 8)), 0.0,
            ThemeColorMath.WithAlpha(p.Surface, dwmAlpha), 0.42,
            ThemeColorMath.WithAlpha(botSurf, (byte)Math.Min(232, dwmAlpha + 6)), 1.0);

        res["CoreCapsuleBrush"] = FrozenVerticalGradient(
            ThemeColorMath.WithAlpha(ThemeColorMath.Lighten(p.Surface, 0.055), surfAlpha), 0.0,
            ThemeColorMath.WithAlpha(p.Surface, (byte)Math.Min(252, surfAlpha + 2)), 0.45,
            ThemeColorMath.WithAlpha(p.Background, (byte)Math.Min(254, surfAlpha + 4)), 1.0);

        res["CoreCapsuleHoverBrush"] = FrozenVerticalGradient(
            ThemeColorMath.WithAlpha(p.HoverSurface, surfAlpha), 0.0,
            ThemeColorMath.WithAlpha(p.ElevatedSurface, (byte)Math.Min(252, surfAlpha + 2)), 0.45,
            ThemeColorMath.WithAlpha(p.Surface, (byte)Math.Min(254, surfAlpha + 4)), 1.0);

        // Specular rim & ambient sheens modulated by BorderIntensity & GlowIntensity
        res["SpecularBorderBrush"] = FrozenVerticalGradient(
            ThemeColorMath.WithAlpha(borderTint, borderTopA), 0.0,
            ThemeColorMath.WithAlpha(borderTint, borderMidA), 0.36,
            ThemeColorMath.WithAlpha(borderTint, borderBotA), 1.0);

        res["SpecularBorderHoverBrush"] = FrozenVerticalGradient(
            ThemeColorMath.WithAlpha(p.PrimaryAccent, (byte)Math.Clamp(borderTopA + 28, 36, 150)), 0.0,
            ThemeColorMath.WithAlpha(borderTint, (byte)Math.Clamp(borderMidA + 14, 18, 84)), 0.36,
            ThemeColorMath.WithAlpha(borderTint, (byte)Math.Clamp(borderBotA + 8, 10, 48)), 1.0);

        byte topSheenA = (byte)Math.Clamp(Math.Round(18 + p.GlowIntensity * 42), 10, 74);
        res["TopSheenBrush"] = FrozenHorizontalSheen(borderTint, (byte)(topSheenA * 0.7), topSheenA);

        byte glowSheenMid = (byte)Math.Clamp(Math.Round(40 + p.GlowIntensity * 115), 24, 165);
        byte glowSheenSide = (byte)Math.Clamp(Math.Round(glowSheenMid * 0.72), 16, 128);
        res["NotifSheenBrush"] = FrozenHorizontalSheen(p.PrimaryAccent, glowSheenSide, glowSheenMid);

        // Geometry & Drop Shadow tokens (reuse unchanged DropShadowEffects to minimize MIL reallocations)
        res["ThemeCornerRadius"] = new CornerRadius(Math.Clamp(p.CornerRadius, 8.0, 24.0));
        res["ThemeSmallCornerRadius"] = new CornerRadius(Math.Clamp(p.CornerRadius * 0.56, 5.0, 14.0));

        if (_lastShadowColor != p.Shadow || Math.Abs(_lastShadowIntensity - p.ShadowIntensity) > 0.02 || _lastIsLight != p.IsLightTheme || !res.Contains("OverlayShadow"))
        {
            _lastShadowColor = p.Shadow;
            _lastShadowIntensity = p.ShadowIntensity;
            _lastIsLight = p.IsLightTheme;
            double lightScale = p.IsLightTheme ? 0.45 : 1.0;
            double overlayOpacity = Math.Clamp(p.ShadowIntensity * 0.95 * lightScale, 0.0, 0.85);
            double coreOpacity = Math.Clamp(p.ShadowIntensity * 0.82 * lightScale, 0.0, 0.75);

            var overlayShadow = new DropShadowEffect
            {
                Color = p.Shadow,
                Direction = 270,
                ShadowDepth = 18,
                BlurRadius = 48,
                Opacity = overlayOpacity
            };
            overlayShadow.Freeze();
            res["OverlayShadow"] = overlayShadow;

            var coreShadow = new DropShadowEffect
            {
                Color = p.Shadow,
                Direction = 270,
                ShadowDepth = 8,
                BlurRadius = 26,
                Opacity = coreOpacity
            };
            coreShadow.Freeze();
            res["CoreShadow"] = coreShadow;
        }
    }

    public void ApplyToCurrentApplication(ResolvedThemePalette palette)
    {
        var app = Application.Current;
        if (app is null) return;
        ApplyPaletteToResources(app.Resources, palette);
        ApplyAnimationStyle(palette.AnimationStyle);
    }

    public static void ApplyAnimationStyle(string? style)
    {
        switch (style?.Trim())
        {
            case "Snappy":
                MotionEngine.UserReduceMotion = false;
                MotionEngine.AnimationSpeedScale = 0.62;
                break;
            case "Fluid":
                MotionEngine.UserReduceMotion = false;
                MotionEngine.AnimationSpeedScale = 1.32;
                break;
            case "Reduced":
                MotionEngine.UserReduceMotion = true;
                MotionEngine.AnimationSpeedScale = 0.5;
                break;
            default:
                MotionEngine.UserReduceMotion = false;
                MotionEngine.AnimationSpeedScale = 1.0;
                break;
        }
    }

    private SolidColorBrush FrozenBrush(Color c)
    {
        uint key = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        if (_brushCache.TryGetValue(key, out var cached))
            return cached;

        if (_brushCache.Count >= 256)
            _brushCache.Clear();

        var b = new SolidColorBrush(c);
        b.Freeze();
        _brushCache[key] = b;
        return b;
    }

    private static LinearGradientBrush FrozenVerticalGradient(Color c0, double o0, Color c1, double o1, Color c2, double o2)
    {
        var g = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
        g.GradientStops.Add(new GradientStop(c0, o0));
        g.GradientStops.Add(new GradientStop(c1, o1));
        g.GradientStops.Add(new GradientStop(c2, o2));
        g.Freeze();
        return g;
    }

    /// <summary>
    /// Resolves a theme or per-widget font family name into a WPF FontFamily,
    /// preserving project-local OFL pack:// URIs for bundled Inter and JetBrains Mono.
    /// </summary>
    public static FontFamily ResolveFontFamily(string? fontFamilyName)
    {
        string trimmed = string.IsNullOrWhiteSpace(fontFamilyName) ? "Inter" : fontFamilyName.Trim();
        if (trimmed.Equals("Inter", StringComparison.OrdinalIgnoreCase))
            return new FontFamily("pack://application:,,,/Assets/Fonts/#Inter, Segoe UI Variable Text, Segoe UI");
        if (trimmed.Equals("JetBrains Mono", StringComparison.OrdinalIgnoreCase))
            return new FontFamily("pack://application:,,,/Assets/Fonts/#JetBrains Mono, Cascadia Mono, Consolas");
        return new FontFamily($"{trimmed}, pack://application:,,,/Assets/Fonts/#Inter, Segoe UI");
    }

    private static LinearGradientBrush FrozenHorizontalSheen(Color c, byte sideAlpha, byte centerAlpha)
    {
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        g.GradientStops.Add(new GradientStop(ThemeColorMath.WithAlpha(c, 0), 0.0));
        g.GradientStops.Add(new GradientStop(ThemeColorMath.WithAlpha(c, sideAlpha), 0.30));
        g.GradientStops.Add(new GradientStop(ThemeColorMath.WithAlpha(c, centerAlpha), 0.50));
        g.GradientStops.Add(new GradientStop(ThemeColorMath.WithAlpha(c, sideAlpha), 0.70));
        g.GradientStops.Add(new GradientStop(ThemeColorMath.WithAlpha(c, 0), 1.0));
        g.Freeze();
        return g;
    }
}
