using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.QuickWheel;

/// <summary>
/// Reusable WPF radial Quick Wheel canvas control supporting 4, 6, 8, and 12 wedges,
/// hover selection, center cancel zone, submenu back badge, icon + label rendering,
/// per-wedge accent overrides, smoked frosted surface toggle, and theme-aware DynamicResource brushes.
/// </summary>
public sealed class QuickWheelCanvasControl : Grid
{
    private readonly Canvas _canvas = new();
    private List<QuickWheelWedge> _wedges = [];
    private int _wedgeCount = 8;
    private double _outerRadiusDip = 142.0;
    private double _innerRadiusDip = 38.0;
    private int _hoveredIndex = -1;
    private bool _isSubmenu;
    private string _centerTitle = string.Empty;
    private string? _submenuTitle;
    private string? _accentHexOverride;
    private bool _showIcons = true;
    private bool _showLabels = true;
    private bool _enableFrostedSurface = true;

    public event Action<int>? WedgeClicked;
    public event Action<int>? WedgeHovered;
    public event Action? CenterClicked;

    public int RenderedWedgeCount => _wedgeCount;
    public int HoveredIndex => _hoveredIndex;
    public bool ShowsIcons => _showIcons;
    public bool ShowsLabels => _showLabels;

    public QuickWheelCanvasControl()
    {
        ClipToBounds = false;
        Children.Add(_canvas);
        MouseMove += OnCanvasMouseMove;
        MouseLeave += (_, _) => SetHoveredIndex(-1);
        MouseLeftButtonUp += OnCanvasMouseLeftButtonUp;
    }

    public void RenderWheel(
        IReadOnlyList<QuickWheelWedge> wedges,
        int wedgeCount,
        double outerRadiusDip = 142.0,
        double innerRadiusDip = 38.0,
        int hoveredIndex = -1,
        bool isSubmenu = false,
        double opacity = 0.94,
        string? accentHexOverride = null,
        bool showIcons = true,
        bool showLabels = true,
        bool enableBlur = true,
        string? submenuTitle = null)
    {
        _wedgeCount = QuickWheelGeometry.NormalizeWedgeCount(wedgeCount);
        _wedges = wedges.Take(_wedgeCount).ToList();
        _outerRadiusDip = Math.Clamp(outerRadiusDip, 96.0, 220.0);
        _innerRadiusDip = Math.Clamp(innerRadiusDip, 24.0, Math.Min(64.0, _outerRadiusDip * 0.45));
        _hoveredIndex = hoveredIndex;
        _isSubmenu = isSubmenu;
        _accentHexOverride = accentHexOverride;
        _showIcons = showIcons;
        _showLabels = showLabels;
        _enableFrostedSurface = enableBlur;
        _submenuTitle = submenuTitle;
        Opacity = Math.Clamp(opacity, 0.65, 1.0);

        double size = (_outerRadiusDip + 16.0) * 2.0;
        Width = size;
        Height = size;
        _canvas.Width = size;
        _canvas.Height = size;

        RebuildVisuals();
    }

    public void SetHoveredIndex(int index)
    {
        if (_hoveredIndex == index) return;
        _hoveredIndex = index;
        RebuildVisuals();
        WedgeHovered?.Invoke(index);
    }

    private void RebuildVisuals()
    {
        _canvas.Children.Clear();
        bool tr = LocalizationService.Instance.IsTurkish;
        double cx = _canvas.Width * 0.5;
        double cy = _canvas.Height * 0.5;
        double sectorDeg = 360.0 / _wedgeCount;
        double gapDeg = _wedgeCount >= 12 ? 1.4 : 2.2;

        Brush baseSurface = ResolveBrush("ElevatedBrush", Color.FromArgb(236, 24, 28, 34));
        Brush surfaceBrush = _enableFrostedSurface && baseSurface is SolidColorBrush scb
            ? new SolidColorBrush(Color.FromArgb((byte)Math.Min(232, Math.Max(188, (int)scb.Color.A)), scb.Color.R, scb.Color.G, scb.Color.B))
            : baseSurface;
        Brush borderBrush = ResolveBrush("HairlineSubtleBrush", Color.FromArgb(140, 255, 255, 255));
        Brush defaultAccentBrush = ResolveAccentBrush(_accentHexOverride);
        Brush defaultAccentWash = ResolveBrush("AccentWashBrush", Color.FromArgb(90, 181, 245, 162));
        Brush textBrush = ResolveBrush("TextBrush", Colors.White);
        Brush mutedBrush = ResolveBrush("MutedTextBrush", Color.FromRgb(176, 184, 196));

        // Subtle outer halo / frosted shadow ring
        var halo = new Ellipse
        {
            Width = (_outerRadiusDip + 7) * 2,
            Height = (_outerRadiusDip + 7) * 2,
            Fill = new SolidColorBrush(_enableFrostedSurface ? Color.FromArgb(44, 0, 0, 0) : Color.FromArgb(24, 0, 0, 0)),
            Stroke = _enableFrostedSurface ? borderBrush : null,
            StrokeThickness = _enableFrostedSurface ? 0.6 : 0,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(halo, cx - _outerRadiusDip - 7);
        Canvas.SetTop(halo, cy - _outerRadiusDip - 7);
        _canvas.Children.Add(halo);

        for (int i = 0; i < _wedgeCount; i++)
        {
            double centerDeg = i * sectorDeg; // 0 = North, clockwise
            double startDeg = centerDeg - sectorDeg * 0.5 + gapDeg * 0.5;
            double endDeg = centerDeg + sectorDeg * 0.5 - gapDeg * 0.5;

            bool isHovered = i == _hoveredIndex;
            var wedge = i < _wedges.Count ? _wedges[i] : null;
            bool hasAction = wedge is not null && wedge.ActionKind != QuickWheelActionKind.None;

            Brush wedgeAccent = !string.IsNullOrWhiteSpace(wedge?.AccentHexOverride)
                ? ResolveAccentBrush(wedge.AccentHexOverride)
                : defaultAccentBrush;
            Brush wedgeWash = isHovered
                ? (!string.IsNullOrWhiteSpace(wedge?.AccentHexOverride)
                    ? MakeWashFromBrush(wedgeAccent, defaultAccentWash)
                    : defaultAccentWash)
                : surfaceBrush;

            var geom = BuildAnnularSectorGeometry(cx, cy, _innerRadiusDip + 4, _outerRadiusDip, startDeg, endDeg);
            var path = new Path
            {
                Data = geom,
                Fill = wedgeWash,
                Stroke = isHovered ? wedgeAccent : borderBrush,
                StrokeThickness = isHovered ? 1.9 : 1.0,
                IsHitTestVisible = false
            };
            _canvas.Children.Add(path);

            double midR = (_innerRadiusDip + 4 + _outerRadiusDip) * 0.52;
            var centerPt = PolarToCartesian(cx, cy, midR, centerDeg);

            var stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            if (_showIcons)
            {
                string glyph = ResolveWedgeGlyph(wedge);
                var iconTb = new TextBlock
                {
                    Text = glyph,
                    FontSize = _wedgeCount >= 12 ? 11.5 : 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = isHovered ? wedgeAccent : (hasAction ? textBrush : mutedBrush),
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, _showLabels ? 1 : 0),
                    IsHitTestVisible = false
                };
                stack.Children.Add(iconTb);
            }

            if (_showLabels)
            {
                string rawLabel = wedge is not null
                    ? wedge.GetDisplayLabel(tr)
                    : (tr ? $"Boş {i + 1}" : $"Empty {i + 1}");
                int maxLen = _wedgeCount >= 12 ? 8 : 13;
                if (rawLabel.Length > maxLen)
                    rawLabel = rawLabel[..(maxLen - 1)].TrimEnd() + "…";

                var tb = new TextBlock
                {
                    Text = rawLabel,
                    FontSize = _wedgeCount >= 12 ? 9.0 : 10.2,
                    FontWeight = isHovered ? FontWeights.SemiBold : FontWeights.Medium,
                    Foreground = hasAction ? textBrush : mutedBrush,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    MaxWidth = _wedgeCount >= 12 ? 54 : 74,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    IsHitTestVisible = false
                };
                stack.Children.Add(tb);
            }

            stack.Measure(new Size(84, 44));
            Canvas.SetLeft(stack, centerPt.X - stack.DesiredSize.Width * 0.5);
            Canvas.SetTop(stack, centerPt.Y - stack.DesiredSize.Height * 0.5);
            _canvas.Children.Add(stack);
        }

        // Center cancel / back hub
        bool centerActive = _hoveredIndex < 0;
        var hub = new Ellipse
        {
            Width = _innerRadiusDip * 2,
            Height = _innerRadiusDip * 2,
            Fill = surfaceBrush,
            Stroke = centerActive ? defaultAccentBrush : borderBrush,
            StrokeThickness = centerActive ? 1.7 : 1.0,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(hub, cx - _innerRadiusDip);
        Canvas.SetTop(hub, cy - _innerRadiusDip);
        _canvas.Children.Add(hub);

        _centerTitle = _isSubmenu
            ? (centerActive
                ? (tr ? "← Geri" : "← Back")
                : (_hoveredIndex >= 0 && _hoveredIndex < _wedges.Count
                    ? _wedges[_hoveredIndex].GetDisplayLabel(tr)
                    : (_submenuTitle ?? (tr ? "← Geri" : "← Back"))))
            : (_hoveredIndex >= 0 && _hoveredIndex < _wedges.Count
                ? _wedges[_hoveredIndex].GetDisplayLabel(tr)
                : (tr ? "İptal" : "Cancel"));
        if (_centerTitle.Length > 10) _centerTitle = _centerTitle[..9] + "…";

        var centerText = new TextBlock
        {
            Text = _centerTitle,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = centerActive ? mutedBrush : defaultAccentBrush,
            TextAlignment = TextAlignment.Center,
            IsHitTestVisible = false
        };
        centerText.Measure(new Size(_innerRadiusDip * 1.9, 24));
        Canvas.SetLeft(centerText, cx - centerText.DesiredSize.Width * 0.5);
        Canvas.SetTop(centerText, cy - centerText.DesiredSize.Height * 0.5);
        _canvas.Children.Add(centerText);
    }

    public static string ResolveWedgeGlyph(QuickWheelWedge? wedge)
    {
        if (wedge is null || wedge.ActionKind == QuickWheelActionKind.None) return "·";
        if (wedge.ActionKind == QuickWheelActionKind.Submenu) return "▸";

        return (wedge.IconKey ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "iconsearch" => "⌕",
            "iconwindows" => "⊞",
            "iconmusic" => "♪",
            "iconnext" => "⏭",
            "iconprev" => "⏮",
            "iconvolume" => "♫",
            "iconcamera" => "◎",
            "iconsliders" => "≡",
            "iconfolder" => "▤",
            "iconworkspace" => "◈",
            "icontimer" => "◷",
            "iconcheck" => "✓",
            "iconundo" => "↶",
            "iconlink" => "↗",
            "iconkeyboard" => "⌘",
            "iconapp" => "◇",
            _ => wedge.ActionKind switch
            {
                QuickWheelActionKind.OpenUrl => "↗",
                QuickWheelActionKind.OpenFolder => "▤",
                QuickWheelActionKind.LaunchApp => "◇",
                QuickWheelActionKind.SafeHotkey => "⌘",
                QuickWheelActionKind.MediaControl => "♪",
                QuickWheelActionKind.SwitchDesktopSpace => "◈",
                QuickWheelActionKind.RestoreLayoutSlot => "⊞",
                _ => "✦"
            }
        };
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        var pt = e.GetPosition(_canvas);
        var hit = QuickWheelGeometry.ResolveHit(
            _canvas.Width * 0.5, _canvas.Height * 0.5,
            pt.X, pt.Y, _wedgeCount, _innerRadiusDip);
        SetHoveredIndex(hit.IsCenterCancel ? -1 : hit.WedgeIndex);
    }

    private void OnCanvasMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var pt = e.GetPosition(_canvas);
        var hit = QuickWheelGeometry.ResolveHit(
            _canvas.Width * 0.5, _canvas.Height * 0.5,
            pt.X, pt.Y, _wedgeCount, _innerRadiusDip);
        if (hit.IsCenterCancel)
            CenterClicked?.Invoke();
        else
            WedgeClicked?.Invoke(hit.WedgeIndex);
    }

    private static StreamGeometry BuildAnnularSectorGeometry(
        double cx, double cy, double innerR, double outerR, double startDeg, double endDeg)
    {
        var g = new StreamGeometry();
        using var ctx = g.Open();

        var pOuterStart = PolarToCartesian(cx, cy, outerR, startDeg);
        var pOuterEnd = PolarToCartesian(cx, cy, outerR, endDeg);
        var pInnerEnd = PolarToCartesian(cx, cy, innerR, endDeg);
        var pInnerStart = PolarToCartesian(cx, cy, innerR, startDeg);

        double sweep = ((endDeg - startDeg) % 360.0 + 360.0) % 360.0;
        bool largeArc = sweep > 180.0;

        ctx.BeginFigure(pOuterStart, isFilled: true, isClosed: true);
        ctx.ArcTo(pOuterEnd, new Size(outerR, outerR), 0, largeArc, SweepDirection.Clockwise, true, false);
        ctx.LineTo(pInnerEnd, true, false);
        ctx.ArcTo(pInnerStart, new Size(innerR, innerR), 0, largeArc, SweepDirection.Counterclockwise, true, false);
        g.Freeze();
        return g;
    }

    private static Point PolarToCartesian(double cx, double cy, double radius, double clockwiseFromNorthDeg)
    {
        double rad = (clockwiseFromNorthDeg - 90.0) * (Math.PI / 180.0);
        return new Point(cx + radius * Math.Cos(rad), cy + radius * Math.Sin(rad));
    }

    private Brush ResolveBrush(string key, Color fallback) =>
        TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);

    private Brush ResolveAccentBrush(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                if (ColorConverter.ConvertFromString(hex.Trim()) is Color c)
                    return new SolidColorBrush(c);
            }
            catch { }
        }
        return ResolveBrush("AccentBrush", Color.FromRgb(181, 245, 162));
    }

    private static Brush MakeWashFromBrush(Brush accent, Brush fallback)
    {
        if (accent is SolidColorBrush scb)
            return new SolidColorBrush(Color.FromArgb(88, scb.Color.R, scb.Color.G, scb.Color.B));
        return fallback;
    }
}
