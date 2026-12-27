using System.Windows;
using System.Windows.Media;

namespace IK4RUS.Desktop.DesignSystem.Controls;

/// <summary>
/// Custom zero-dependency 5x7 dot-matrix vector display control.
/// Reserved strictly for Dynamic Core live clock and Command Space calculator readout.
/// </summary>
public sealed class DotMatrixDisplay : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(DotMatrixDisplay),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DotSizeProperty = DependencyProperty.Register(
        nameof(DotSize), typeof(double), typeof(DotMatrixDisplay),
        new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DotSpacingProperty = DependencyProperty.Register(
        nameof(DotSpacing), typeof(double), typeof(DotMatrixDisplay),
        new FrameworkPropertyMetadata(1.1, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CharSpacingProperty = DependencyProperty.Register(
        nameof(CharSpacing), typeof(double), typeof(DotMatrixDisplay),
        new FrameworkPropertyMetadata(4.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LitBrushProperty = DependencyProperty.Register(
        nameof(LitBrush), typeof(Brush), typeof(DotMatrixDisplay),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnlitBrushProperty = DependencyProperty.Register(
        nameof(UnlitBrush), typeof(Brush), typeof(DotMatrixDisplay),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ColonBrushProperty = DependencyProperty.Register(
        nameof(ColonBrush), typeof(Brush), typeof(DotMatrixDisplay),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RoundDotsProperty = DependencyProperty.Register(
        nameof(RoundDots), typeof(bool), typeof(DotMatrixDisplay),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public double DotSize
    {
        get => (double)GetValue(DotSizeProperty);
        set => SetValue(DotSizeProperty, value);
    }

    public double DotSpacing
    {
        get => (double)GetValue(DotSpacingProperty);
        set => SetValue(DotSpacingProperty, value);
    }

    public double CharSpacing
    {
        get => (double)GetValue(CharSpacingProperty);
        set => SetValue(CharSpacingProperty, value);
    }

    public Brush LitBrush
    {
        get => (Brush)GetValue(LitBrushProperty);
        set => SetValue(LitBrushProperty, value);
    }

    public Brush? UnlitBrush
    {
        get => (Brush?)GetValue(UnlitBrushProperty);
        set => SetValue(UnlitBrushProperty, value);
    }

    public Brush? ColonBrush
    {
        get => (Brush?)GetValue(ColonBrushProperty);
        set => SetValue(ColonBrushProperty, value);
    }

    public bool RoundDots
    {
        get => (bool)GetValue(RoundDotsProperty);
        set => SetValue(RoundDotsProperty, value);
    }

    // 5x7 refined geometric dot glyphs (5 bits per row, 7 rows)
    private static readonly Dictionary<char, byte[]> Glyphs = new()
    {
        ['0'] = [0b01110, 0b10001, 0b10011, 0b10101, 0b11001, 0b10001, 0b01110],
        ['1'] = [0b00100, 0b01100, 0b00100, 0b00100, 0b00100, 0b00100, 0b01110],
        ['2'] = [0b01110, 0b10001, 0b00001, 0b00110, 0b01000, 0b10000, 0b11111],
        ['3'] = [0b01110, 0b10001, 0b00001, 0b00110, 0b00001, 0b10001, 0b01110],
        ['4'] = [0b00010, 0b00110, 0b01010, 0b10010, 0b11111, 0b00010, 0b00010],
        ['5'] = [0b11111, 0b10000, 0b11110, 0b00001, 0b00001, 0b10001, 0b01110],
        ['6'] = [0b01110, 0b10000, 0b11110, 0b10001, 0b10001, 0b10001, 0b01110],
        ['7'] = [0b11111, 0b00001, 0b00010, 0b00100, 0b01000, 0b01000, 0b01000],
        ['8'] = [0b01110, 0b10001, 0b10001, 0b01110, 0b10001, 0b10001, 0b01110],
        ['9'] = [0b01110, 0b10001, 0b10001, 0b01111, 0b00001, 0b00010, 0b01100],
        [':'] = [0b00000, 0b00000, 0b00100, 0b00000, 0b00100, 0b00000, 0b00000],
        ['.'] = [0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b00110, 0b00110],
        [','] = [0b00000, 0b00000, 0b00000, 0b00000, 0b00100, 0b00100, 0b01000],
        ['-'] = [0b00000, 0b00000, 0b00000, 0b11111, 0b00000, 0b00000, 0b00000],
        ['+'] = [0b00000, 0b00100, 0b00100, 0b11111, 0b00100, 0b00100, 0b00000],
        ['='] = [0b00000, 0b00000, 0b11111, 0b00000, 0b11111, 0b00000, 0b00000],
        ['E'] = [0b11111, 0b10000, 0b10000, 0b11110, 0b10000, 0b10000, 0b11111],
        [' '] = [0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b00000]
    };

    private static int GetGlyphCols(char c) => c is ':' ? 1 : (c is '.' or ',' ? 2 : 5);

    protected override Size MeasureOverride(Size availableSize)
    {
        var text = (Text ?? string.Empty).ToUpperInvariant();
        if (text.Length == 0) return new Size(0, 0);

        double step = DotSize + DotSpacing;
        double totalWidth = 0;

        for (int i = 0; i < text.Length; i++)
        {
            int cols = GetGlyphCols(text[i]);
            totalWidth += cols * step - DotSpacing;
            if (i < text.Length - 1) totalWidth += CharSpacing;
        }

        double height = 7 * step - DotSpacing;
        return new Size(Math.Max(0, totalWidth), Math.Max(0, height));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var text = (Text ?? string.Empty).ToUpperInvariant();
        if (text.Length == 0) return;

        double size = DotSize;
        double step = size + DotSpacing;
        double radius = size * 0.5;
        var litBrush = LitBrush ?? Brushes.White;
        var unlitBrush = UnlitBrush;
        var colonBrush = ColonBrush ?? litBrush;
        bool round = RoundDots;

        double offsetX = 0;
        for (int idx = 0; idx < text.Length; idx++)
        {
            char ch = text[idx];
            if (!Glyphs.TryGetValue(ch, out var rows))
            {
                rows = Glyphs[' '];
            }

            int startCol = ch == ':' ? 2 : (ch is '.' or ',' ? 2 : 0);
            int endCol = ch == ':' ? 3 : (ch is '.' or ',' ? 4 : 5);
            var activeBrush = ch == ':' ? colonBrush : litBrush;

            for (int r = 0; r < 7; r++)
            {
                byte rowBits = rows[r];
                double y = r * step;

                for (int c = startCol; c < endCol; c++)
                {
                    bool lit = ((rowBits >> (4 - c)) & 1) == 1;
                    var brush = lit ? activeBrush : unlitBrush;
                    if (brush is null) continue;

                    double x = offsetX + (c - startCol) * step;
                    if (round)
                    {
                        dc.DrawEllipse(brush, null, new Point(x + radius, y + radius), radius, radius);
                    }
                    else
                    {
                        dc.DrawRoundedRectangle(brush, null, new Rect(x, y, size, size), size * 0.25, size * 0.25);
                    }
                }
            }

            int cols = endCol - startCol;
            offsetX += cols * step - DotSpacing + CharSpacing;
        }
    }
}
