using System.Windows;
using System.Windows.Media;

namespace IK4RUS.Desktop.DesignSystem.Controls;

/// <summary>
/// Minimalist thin 45s vector sparkline graph for the expandable System Monitor.
/// Refined in V0.2.5 with subtle 50% reference line, crisp endpoint indicator dot,
/// and cached frozen pens/brushes for lower per-frame allocations.
/// </summary>
public sealed class SparklineGraphControl : FrameworkElement
{
    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(
        nameof(LineBrush), typeof(Brush), typeof(SparklineGraphControl),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(181, 245, 162)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(SparklineGraphControl),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush LineBrush
    {
        get => (Brush)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public double MaxValue
    {
        get => (double)GetValue(MaxValueProperty);
        set => SetValue(MaxValueProperty, value);
    }

    private double[] _samples = [];
    private Brush? _cachedBrush;
    private Pen? _cachedLinePen;
    private LinearGradientBrush? _cachedFillBrush;

    public SparklineGraphControl()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    public void UpdateSamples(IReadOnlyList<double> samples)
    {
        if (samples.Count == 0)
        {
            _samples = [];
        }
        else
        {
            if (_samples.Length != samples.Count)
                _samples = new double[samples.Count];
            for (int i = 0; i < samples.Count; i++) _samples[i] = samples[i];
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 2 || h <= 2) return;

        // Subtle studio reference guides (0% baseline + 50% mid guide)
        dc.DrawLine(MidGuidePen, new Point(0, Math.Round(h * 0.5)), new Point(w, Math.Round(h * 0.5)));
        dc.DrawLine(BaselinePen, new Point(0, h - 1), new Point(w, h - 1));

        if (_samples.Length < 2) return;

        var brush = LineBrush ?? Brushes.White;
        if (!ReferenceEquals(_cachedBrush, brush) || _cachedLinePen is null || _cachedFillBrush is null)
        {
            _cachedBrush = brush;
            Color baseColor = brush is SolidColorBrush scb ? scb.Color : Color.FromRgb(181, 245, 162);
            _cachedLinePen = new Pen(brush, 1.45)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            _cachedLinePen.Freeze();

            _cachedFillBrush = new LinearGradientBrush(
                Color.FromArgb(0x2E, baseColor.R, baseColor.G, baseColor.B),
                Color.FromArgb(0x03, baseColor.R, baseColor.G, baseColor.B),
                new Point(0.5, 0),
                new Point(0.5, 1));
            _cachedFillBrush.Freeze();
        }

        double max = Math.Max(1.0, MaxValue);
        var lineGeo = new StreamGeometry();
        var fillGeo = new StreamGeometry();
        Point lastPt = default;

        using (var lctx = lineGeo.Open())
        using (var fctx = fillGeo.Open())
        {
            int n = _samples.Length;
            for (int i = 0; i < n; i++)
            {
                double x = (i / (double)(n - 1)) * (w - 3.0) + 1.0;
                double norm = Math.Clamp(_samples[i] / max, 0.0, 1.0);
                double y = (h - 2.5) - norm * (h - 5.5);
                var pt = new Point(x, y);
                lastPt = pt;

                if (i == 0)
                {
                    lctx.BeginFigure(pt, false, false);
                    fctx.BeginFigure(new Point(x, h - 1), true, true);
                    fctx.LineTo(pt, false, false);
                }
                else
                {
                    lctx.LineTo(pt, true, true);
                    fctx.LineTo(pt, false, false);
                }
            }
            fctx.LineTo(new Point(lastPt.X, h - 1), false, false);
        }

        lineGeo.Freeze();
        fillGeo.Freeze();

        dc.DrawGeometry(_cachedFillBrush, null, fillGeo);
        dc.DrawGeometry(null, _cachedLinePen, lineGeo);
        dc.DrawEllipse(brush, null, lastPt, 2.0, 2.0);
    }

    private static readonly Pen BaselinePen = CreateFrozenPen(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF), dashed: false);
    private static readonly Pen MidGuidePen = CreateFrozenPen(Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF), dashed: true);

    private static Pen CreateFrozenPen(Color c, bool dashed)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        var p = new Pen(b, 1.0);
        if (dashed) p.DashStyle = new DashStyle([2.0, 3.0], 0);
        p.Freeze();
        return p;
    }
}
