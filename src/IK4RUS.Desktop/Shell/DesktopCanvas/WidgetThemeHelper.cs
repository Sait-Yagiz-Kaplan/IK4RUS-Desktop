using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.DesktopCanvas;

/// <summary>
/// Semantic theme brush bundle resolved from any ThemePalette (including per-widget overrides and Porcelain light theme).
/// Eliminates hardcoded Brushes.White / Brushes.LightGray / Pistachio RGB constants inside built-in widgets.
/// </summary>
internal sealed class WidgetThemeBrushes
{
    public SolidColorBrush PrimaryText { get; }
    public SolidColorBrush SecondaryText { get; }
    public SolidColorBrush MutedText { get; }
    public SolidColorBrush Surface { get; }
    public SolidColorBrush ElevatedSurface { get; }
    public SolidColorBrush HoverSurface { get; }
    public SolidColorBrush PressedSurface { get; }
    public SolidColorBrush SelectedSurface { get; }
    public SolidColorBrush Border { get; }
    public SolidColorBrush Divider { get; }
    public Brush Accent { get; }
    public SolidColorBrush SecondaryAccent { get; }
    public SolidColorBrush Success { get; }
    public SolidColorBrush Warning { get; }
    public SolidColorBrush Error { get; }
    public bool IsLight { get; }

    public WidgetThemeBrushes(ThemePalette palette, Brush? accentOverride = null)
    {
        var r = palette.Resolve();
        IsLight = r.IsLightTheme;
        PrimaryText = Freeze(r.PrimaryText);
        SecondaryText = Freeze(r.SecondaryText);
        MutedText = Freeze(r.MutedText);
        Surface = Freeze(r.Surface);
        ElevatedSurface = Freeze(r.ElevatedSurface);
        HoverSurface = Freeze(r.HoverSurface);
        PressedSurface = Freeze(r.PressedSurface);
        SelectedSurface = Freeze(r.SelectedSurface);
        Border = Freeze(r.Border);
        Divider = Freeze(r.Divider);
        Accent = accentOverride ?? Freeze(r.PrimaryAccent);
        SecondaryAccent = Freeze(r.SecondaryAccent);
        Success = Freeze(r.Success);
        Warning = Freeze(r.Warning);
        Error = Freeze(r.Error);
    }

    public static WidgetThemeBrushes Current(Brush? accentOverride = null) =>
        new(ThemeManager.Instance.SelectedTheme.Palette, accentOverride);

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}

internal static class WidgetUiFactory
{
    public static readonly FontFamily MonoFont =
        Application.Current?.TryFindResource("FontMono") as FontFamily
        ?? new FontFamily("pack://application:,,,/Assets/Fonts/#JetBrains Mono, JetBrains Mono, Cascadia Mono, Consolas");
    public static readonly FontFamily PrimaryFont =
        Application.Current?.TryFindResource("FontPrimary") as FontFamily
        ?? new FontFamily("pack://application:,,,/Assets/Fonts/#Inter, Inter, Segoe UI Variable Text, Segoe UI");

    public static bool IsTr => LocalizationService.Instance.IsTurkish;

    public static string L(string tr, string en) => IsTr ? tr : en;

    public static Button MakeMiniButton(string text, string? tooltip = null, double fontSize = 10.5)
    {
        var btn = new Button
        {
            Content = text,
            ToolTip = tooltip,
            FontSize = fontSize,
            FontWeight = FontWeights.Medium,
            Padding = new Thickness(7, 3, 7, 3),
            Margin = new Thickness(0, 0, 4, 0),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            FocusVisualStyle = null
        };
        if (Application.Current?.TryFindResource("SurfaceButtonStyle") is Style style)
            btn.Style = style;
        return btn;
    }

    public static Button MakeAccentButton(string text, string? tooltip = null, double fontSize = 10.5)
    {
        var btn = new Button
        {
            Content = text,
            ToolTip = tooltip,
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(0, 0, 4, 0),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            FocusVisualStyle = null
        };
        if (Application.Current?.TryFindResource("AccentButtonStyle") is Style style)
            btn.Style = style;
        return btn;
    }

    public static void StyleButton(Button btn, WidgetThemeBrushes t, bool isActive = false, bool isDanger = false)
    {
        if (isDanger)
        {
            var dangerBg = new SolidColorBrush(Color.FromArgb(t.IsLight ? (byte)36 : (byte)46, t.Error.Color.R, t.Error.Color.G, t.Error.Color.B));
            dangerBg.Freeze();
            btn.Background = dangerBg;
            btn.Foreground = t.Error;
            btn.BorderBrush = t.Error;
        }
        else if (isActive)
        {
            btn.Background = t.SelectedSurface;
            btn.Foreground = t.Accent;
            btn.BorderBrush = t.Accent;
        }
        else
        {
            btn.Background = t.ElevatedSurface;
            btn.Foreground = t.PrimaryText;
            btn.BorderBrush = t.Border;
        }
    }

    public static TextBox MakeInputBox(string placeholderTooltip, double fontSize = 11.5)
    {
        var tb = new TextBox
        {
            FontSize = fontSize,
            Padding = new Thickness(6, 3, 6, 3),
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = placeholderTooltip
        };
        if (Application.Current?.TryFindResource("SurfaceTextBoxStyle") is Style style)
            tb.Style = style;
        return tb;
    }

    /// <summary>
    /// Wraps a TextBox with a theme-aware non-hit-testable placeholder TextBlock that hides automatically while text is entered.
    /// </summary>
    public static Grid WrapWithPlaceholder(TextBox tb, string placeholder, Thickness? margin = null)
    {
        var host = new Grid { Margin = margin ?? tb.Margin };
        tb.Margin = new Thickness(0);
        var ph = new TextBlock
        {
            Text = placeholder,
            FontSize = tb.FontSize,
            Margin = new Thickness(10, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = 0.72,
            Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed
        };
        ph.SetResourceReference(TextBlock.ForegroundProperty, "InactiveBrush");
        tb.TextChanged += (_, _) => ph.Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
        host.Children.Add(tb);
        host.Children.Add(ph);
        return host;
    }

    public static void StyleInputBox(TextBox tb, WidgetThemeBrushes t)
    {
        tb.Background = t.ElevatedSurface;
        tb.Foreground = t.PrimaryText;
        tb.CaretBrush = t.Accent;
        tb.BorderBrush = t.Border;
    }

    public static void StyleComboBox(ComboBox cb, WidgetThemeBrushes t)
    {
        if (Application.Current?.TryFindResource("SurfaceComboBoxStyle") is Style style && cb.Style is null)
            cb.Style = style;
        cb.Background = t.ElevatedSurface;
        cb.Foreground = t.PrimaryText;
        cb.BorderBrush = t.Border;
    }

    public static void StyleProgressBar(ProgressBar pb, WidgetThemeBrushes t, Brush? foregroundOverride = null)
    {
        pb.Background = t.ElevatedSurface;
        pb.Foreground = foregroundOverride ?? t.Accent;
        pb.BorderBrush = Brushes.Transparent;
        pb.BorderThickness = new Thickness(0);
    }

    public static void StyleSlider(Slider slider, WidgetThemeBrushes t)
    {
        if (Application.Current?.TryFindResource("ThinSliderStyle") is Style style && slider.Style is null)
            slider.Style = style;
        slider.Foreground = t.Accent;
        slider.Background = t.ElevatedSurface;
    }

    public static Geometry ResolveIconGeometry(string iconKey)
    {
        if (Application.Current?.TryFindResource(iconKey) is Geometry g)
            return g;
        if (Application.Current?.TryFindResource("IconFolder") is Geometry fallback)
            return fallback;
        return Geometry.Parse("M 2,4 L 6,4 L 7.5,5.6 L 14,5.6 L 14,12.8 L 2,12.8 Z");
    }

    public static Path MakeVectorIcon(string iconKey, double size = 14, Brush? stroke = null, bool filled = false)
    {
        var p = new Path
        {
            Data = ResolveIconGeometry(iconKey),
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            StrokeThickness = filled ? 0 : 1.35,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        if (filled) p.Fill = stroke ?? Brushes.Gray;
        else p.Stroke = stroke ?? Brushes.Gray;
        return p;
    }

    public static Color ParseHex(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return fallback; }
    }

    /// <summary>
    /// Recursively applies IK4RUS Design System styles (SurfaceButtonStyle, SurfaceComboBoxStyle,
    /// SurfaceTextBoxStyle, ThinSliderStyle, and themed ListBox resources) to code-constructed Studio views
    /// so dark and light themes render cohesively without unstyled classic Win32 white chrome.
    /// </summary>
    public static void ApplyStudioControlStyles(DependencyObject root, Button? primaryAccentButton = null)
    {
        if (Application.Current is null) return;
        var btnStyle = Application.Current.TryFindResource("SurfaceButtonStyle") as Style;
        var accentBtnStyle = Application.Current.TryFindResource("AccentButtonStyle") as Style;
        var comboStyle = Application.Current.TryFindResource("SurfaceComboBoxStyle") as Style;
        var tbStyle = Application.Current.TryFindResource("SurfaceTextBoxStyle") as Style;
        var sliderStyle = Application.Current.TryFindResource("ThinSliderStyle") as Style;

        void Walk(DependencyObject node)
        {
            switch (node)
            {
                case Button b when b.Style is null:
                    b.Style = ReferenceEquals(b, primaryAccentButton) && accentBtnStyle is not null
                        ? accentBtnStyle
                        : btnStyle;
                    break;
                case ComboBox cb when cb.Style is null && comboStyle is not null:
                    cb.Style = comboStyle;
                    break;
                case TextBox tb when tb.Style is null && tbStyle is not null:
                    tb.Style = tbStyle;
                    break;
                case Slider sl when sl.Style is null && sliderStyle is not null:
                    sl.Style = sliderStyle;
                    break;
                case ScrollViewer sv:
                    DesignSystem.Controls.SmoothScrollBehavior.SetIsEnabled(sv, true);
                    break;
                case ListBox lb:
                    lb.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
                    lb.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                    lb.SetResourceReference(Control.BorderBrushProperty, "HairlineSubtleBrush");
                    lb.BorderThickness = new Thickness(1);
                    lb.Padding = new Thickness(4);
                    break;
            }

            foreach (object child in LogicalTreeHelper.GetChildren(node))
            {
                if (child is DependencyObject dep)
                    Walk(dep);
            }
        }

        Walk(root);
    }
}
