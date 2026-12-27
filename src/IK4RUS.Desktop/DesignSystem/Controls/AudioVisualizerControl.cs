using System.Windows;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Audio;

namespace IK4RUS.Desktop.DesignSystem.Controls;

public enum VisualizerRenderMode
{
    DotMatrix,
    Bars,
    Waveform
}

/// <summary>
/// High-efficiency WPF vector audio visualizer control for Dynamic Core, Visualizer Widget, and Visualizer Studio (Section 8).
/// Supports ALL 8 Visualizer Studio styles:
/// 01 DotMatrix, 02 SpectrumBars, 03 Waveform, 04 CircularSpectrum,
/// 05 MirroredBars, 06 ParticleWave, 07 Oscilloscope, 08 MinimalLine.
/// Rests quietly flat (or hides completely when HideOnSilence=true) during silence — never fabricates fake motion.
/// Preserves 100% backwards compatibility with V0.2/V0.3.5 `VisualizerRenderMode`.
/// </summary>
public sealed class AudioVisualizerControl : FrameworkElement
{
    public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(
        nameof(Mode), typeof(VisualizerRenderMode), typeof(AudioVisualizerControl),
        new FrameworkPropertyMetadata(VisualizerRenderMode.Bars, FrameworkPropertyMetadataOptions.AffectsRender, OnLegacyModeChanged));

    public static readonly DependencyProperty StudioStyleProperty = DependencyProperty.Register(
        nameof(StudioStyle), typeof(VisualizerStyle), typeof(AudioVisualizerControl),
        new FrameworkPropertyMetadata(VisualizerStyle.SpectrumBars, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(AudioVisualizerControl),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(181, 245, 162)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DimBrushProperty = DependencyProperty.Register(
        nameof(DimBrush), typeof(Brush), typeof(AudioVisualizerControl),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromArgb(0x28, 0xF1, 0xF3, 0xEF)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(
        nameof(IsCompact), typeof(bool), typeof(AudioVisualizerControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BandCountProperty = DependencyProperty.Register(
        nameof(BandCount), typeof(int), typeof(AudioVisualizerControl),
        new FrameworkPropertyMetadata(20, FrameworkPropertyMetadataOptions.AffectsRender));

    public VisualizerRenderMode Mode
    {
        get => (VisualizerRenderMode)GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public VisualizerStyle StudioStyle
    {
        get => (VisualizerStyle)GetValue(StudioStyleProperty);
        set => SetValue(StudioStyleProperty, value);
    }

    public Brush AccentBrush
    {
        get => (Brush)GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public Brush DimBrush
    {
        get => (Brush)GetValue(DimBrushProperty);
        set => SetValue(DimBrushProperty, value);
    }

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public int BandCount
    {
        get => (int)GetValue(BandCountProperty);
        set => SetValue(BandCountProperty, value);
    }

    private readonly VisualizerSpectrumShaper _shaper = new();
    private VisualizerPreset? _activePreset;
    private float[] _bands = new float[24];
    private float[] _peaks = new float[24];
    private float[] _waveform = new float[64];
    private Point[] _wavePts = new Point[64];
    private bool _isSilent = true;

    private Pen? _cachedWavePen;
    private Brush? _cachedWaveBrush;
    private double _cachedWaveWidth;
    private Pen? _cachedQuietPen;
    private Brush? _cachedQuietBrush;
    private Brush? _cachedPresetBrush;
    private Brush? _cachedGlowBrush;
    private string? _cachedPresetBrushKey;

    private static readonly Pen BaseReferencePen = CreateFrozenPen(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF), 1.0);
    private static readonly Brush DimVeryFaintBrush = CreateFrozenBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
    private static readonly Brush DarkBackdropBrush = CreateFrozenBrush(Color.FromArgb(0xCC, 0x0B, 0x0E, 0x0C));

    public bool IsSilent => _isSilent;
    public VisualizerPreset? ActivePreset => _activePreset;

    public AudioVisualizerControl()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    private static void OnLegacyModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AudioVisualizerControl ctrl && ctrl._activePreset is null)
        {
            ctrl.StudioStyle = (VisualizerRenderMode)e.NewValue switch
            {
                VisualizerRenderMode.DotMatrix => VisualizerStyle.DotMatrix,
                VisualizerRenderMode.Waveform => VisualizerStyle.Waveform,
                _ => VisualizerStyle.SpectrumBars
            };
        }
    }

    /// <summary>
    /// Applies a full Visualizer Studio preset (style, DSP shaping, colors/gradient/glow, orientation, hide-on-silence).
    /// </summary>
    public void ApplyPreset(VisualizerPreset preset)
    {
        var copy = preset.Clone();
        copy.ClampAndSanitize();
        _activePreset = copy;
        StudioStyle = copy.Style;
        BandCount = copy.BarCount;
        _cachedPresetBrushKey = null;
        InvalidateVisual();
    }

    /// <summary>
    /// Supplies real analyzed spectrum bands (0..1) and waveform samples (-1..1).
    /// </summary>
    public void UpdateFrame(ReadOnlySpan<float> bands, ReadOnlySpan<float> waveform, bool isSilent)
    {
        if (_activePreset is not null)
        {
            bool effectiveSilent = _shaper.Process(bands, waveform, isSilent, _activePreset);
            var shaped = _shaper.ShapedBands;
            var peaks = _shaper.PeakCaps;
            var wave = _shaper.ShapedWaveform;

            if (_bands.Length != shaped.Length)
            {
                _bands = new float[shaped.Length];
                _peaks = new float[peaks.Length];
            }
            shaped.CopyTo(_bands);
            peaks.CopyTo(_peaks);

            if (_waveform.Length != wave.Length) _waveform = new float[wave.Length];
            wave.CopyTo(_waveform);
            _isSilent = effectiveSilent;
        }
        else
        {
            if (bands.Length > 0)
            {
                if (_bands.Length != bands.Length)
                {
                    _bands = new float[bands.Length];
                    _peaks = new float[bands.Length];
                }
                bands.CopyTo(_bands);
                for (int i = 0; i < _bands.Length; i++)
                    _peaks[i] = isSilent ? Math.Max(0f, _peaks[i] - 0.08f) : Math.Max(_bands[i], _peaks[i] - 0.03f);
            }

            if (waveform.Length > 0)
            {
                if (_waveform.Length != waveform.Length) _waveform = new float[waveform.Length];
                waveform.CopyTo(_waveform);
            }

            _isSilent = isSilent;
        }

        InvalidateVisual();
    }

    public void SetQuiet()
    {
        if (_isSilent) return;
        _shaper.Reset();
        Array.Clear(_bands);
        Array.Clear(_peaks);
        Array.Clear(_waveform);
        _isSilent = true;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 2 || h <= 2) return;

        var preset = _activePreset;
        if (preset is not null && !preset.TransparentBackground)
        {
            dc.DrawRoundedRectangle(DarkBackdropBrush, null, new Rect(0, 0, w, h), 8, 8);
        }

        if (_isSilent && preset is { HideOnSilence: true })
            return;

        int targetCount = IsCompact
            ? Math.Clamp(BandCount, 6, 10)
            : Math.Clamp(preset?.BarCount ?? BandCount, 6, 64);

        var accent = ResolveActiveBrush(preset);
        var glow = ResolveGlowBrush(preset, accent);
        var dim = DimBrush ?? Brushes.Gray;
        bool vertical = preset is { Orientation: VisualizerOrientation.Vertical } && !IsCompact;
        var style = preset?.Style ?? StudioStyle;

        if (vertical && style != VisualizerStyle.CircularSpectrum)
        {
            dc.PushTransform(new TranslateTransform(w, 0));
            dc.PushTransform(new RotateTransform(90));
            RenderStyle(dc, style, h, w, targetCount, accent, glow, dim, preset);
            dc.Pop();
            dc.Pop();
            return;
        }

        RenderStyle(dc, style, w, h, targetCount, accent, glow, dim, preset);
    }

    private void RenderStyle(
        DrawingContext dc,
        VisualizerStyle style,
        double w,
        double h,
        int count,
        Brush accent,
        Brush? glow,
        Brush dim,
        VisualizerPreset? preset)
    {
        switch (style)
        {
            case VisualizerStyle.DotMatrix:
                RenderDotMatrix(dc, w, h, count, accent, dim, preset);
                break;
            case VisualizerStyle.Waveform:
                RenderWaveform(dc, w, h, accent, glow, dim, preset);
                break;
            case VisualizerStyle.CircularSpectrum:
                RenderCircularSpectrum(dc, w, h, count, accent, glow, dim, preset);
                break;
            case VisualizerStyle.MirroredBars:
                RenderMirroredBars(dc, w, h, count, accent, glow, dim, preset);
                break;
            case VisualizerStyle.ParticleWave:
                RenderParticleWave(dc, w, h, count, accent, glow, dim, preset);
                break;
            case VisualizerStyle.Oscilloscope:
                RenderOscilloscope(dc, w, h, accent, glow, dim, preset);
                break;
            case VisualizerStyle.MinimalLine:
                RenderMinimalLine(dc, w, h, count, accent, dim, preset);
                break;
            default:
                RenderBars(dc, w, h, count, accent, glow, dim, preset);
                break;
        }
    }

    private Brush ResolveActiveBrush(VisualizerPreset? preset)
    {
        if (preset is null || preset.AlbumSync)
            return AccentBrush ?? Brushes.White;

        string key = $"{preset.PrimaryColorHex}|{preset.SecondaryColorHex}|{preset.UseGradient}|{preset.Orientation}";
        if (_cachedPresetBrush is not null && _cachedPresetBrushKey == key)
            return _cachedPresetBrush;

        Color c1 = ParseHexOrDefault(preset.PrimaryColorHex, Color.FromRgb(181, 245, 162));
        Color c2 = ParseHexOrDefault(preset.SecondaryColorHex, Color.FromRgb(99, 212, 158));

        Brush brush = preset.UseGradient
            ? new LinearGradientBrush(c1, c2, new Point(0, 1), new Point(1, 0))
            : new SolidColorBrush(c1);
        if (brush.CanFreeze) brush.Freeze();

        var glowColor = Color.FromArgb((byte)Math.Clamp(preset.GlowIntensity * 96, 0, 110), c1.R, c1.G, c1.B);
        var glowBrush = new SolidColorBrush(glowColor);
        glowBrush.Freeze();

        _cachedPresetBrush = brush;
        _cachedGlowBrush = glowBrush;
        _cachedPresetBrushKey = key;
        return brush;
    }

    private Brush? ResolveGlowBrush(VisualizerPreset? preset, Brush accent)
    {
        double intensity = preset?.GlowIntensity ?? 0.0;
        if (intensity <= 0.05 || _isSilent) return null;
        if (preset is not null && !preset.AlbumSync && _cachedGlowBrush is not null)
            return _cachedGlowBrush;
        if (accent is SolidColorBrush scb)
        {
            var c = scb.Color;
            var gb = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(intensity * 85, 10, 95), c.R, c.G, c.B));
            gb.Freeze();
            return gb;
        }
        return null;
    }

    private float SampleArray(float[] src, int index, int targetCount)
    {
        if (_isSilent || src.Length == 0) return 0f;
        if (src.Length == targetCount) return Math.Clamp(src[index], 0f, 1f);

        float pos = (index / (float)Math.Max(1, targetCount - 1)) * (src.Length - 1);
        int i0 = Math.Clamp((int)pos, 0, src.Length - 1);
        int i1 = Math.Clamp(i0 + 1, 0, src.Length - 1);
        float frac = pos - i0;
        return Math.Clamp(src[i0] * (1f - frac) + src[i1] * frac, 0f, 1f);
    }

    private void RenderBars(DrawingContext dc, double w, double h, int count, Brush accent, Brush? glow, Brush dim, VisualizerPreset? preset)
    {
        double gap = IsCompact ? 2.4 : (preset?.BarGap ?? 3.6);
        double maxBarW = IsCompact ? 3.2 : (preset?.BarWidth ?? 4.6);
        double rawWidth = (w - gap * (count - 1)) / count;
        double barWidth = Math.Clamp(rawWidth, 1.8, maxBarW);
        double step = count > 1 ? Math.Min((w - barWidth) / (count - 1), barWidth + gap) : 0;
        double totalW = count > 1 ? (count - 1) * step + barWidth : barWidth;
        double startX = (w - totalW) * 0.5;
        double radius = Math.Min(barWidth * 0.5, 2.2);
        double minBarH = IsCompact ? 2.6 : 3.0;

        for (int i = 0; i < count; i++)
        {
            float level = SampleArray(_bands, i, count);
            double barH = _isSilent ? minBarH : Math.Max(minBarH, level * (h - 4.0));
            double x = startX + i * step;
            double y = IsCompact ? (h - barH) * 0.5 : (h - barH);

            if (glow is not null && !_isSilent && level > 0.15f)
                dc.DrawRoundedRectangle(glow, null, new Rect(x - 1.2, y - 1.5, barWidth + 2.4, barH + 2.0), radius + 1, radius + 1);

            Brush b = (!_isSilent && level > 0.06f) ? accent : dim;
            dc.DrawRoundedRectangle(b, null, new Rect(x, y, barWidth, barH), radius, radius);

            if (!IsCompact && !_isSilent && (preset?.ShowPeakHold ?? true))
            {
                float peak = SampleArray(_peaks, i, count);
                if (peak > 0.08f)
                {
                    double py = Math.Max(1.0, h - peak * (h - 4.0) - 2.5);
                    dc.DrawRoundedRectangle(accent, null, new Rect(x, py, barWidth, 1.8), 1, 1);
                }
            }
        }
    }

    private void RenderMirroredBars(DrawingContext dc, double w, double h, int count, Brush accent, Brush? glow, Brush dim, VisualizerPreset? preset)
    {
        double gap = IsCompact ? 2.2 : (preset?.BarGap ?? 3.0);
        double maxBarW = IsCompact ? 3.0 : (preset?.BarWidth ?? 4.2);
        double barWidth = Math.Clamp((w - gap * (count - 1)) / count, 1.6, maxBarW);
        double step = count > 1 ? Math.Min((w - barWidth) / (count - 1), barWidth + gap) : 0;
        double totalW = count > 1 ? (count - 1) * step + barWidth : barWidth;
        double startX = (w - totalW) * 0.5;
        double midY = h * 0.5;
        double radius = Math.Min(barWidth * 0.5, 2.0);

        dc.DrawLine(BaseReferencePen, new Point(startX, midY), new Point(startX + totalW, midY));

        for (int i = 0; i < count; i++)
        {
            float level = SampleArray(_bands, i, count);
            double halfH = _isSilent ? 1.5 : Math.Max(2.0, level * (midY - 2.5));
            double x = startX + i * step;
            double y = midY - halfH;

            if (glow is not null && !_isSilent && level > 0.15f)
                dc.DrawRoundedRectangle(glow, null, new Rect(x - 1, y - 1, barWidth + 2, halfH * 2 + 2), radius + 1, radius + 1);

            Brush b = (!_isSilent && level > 0.06f) ? accent : dim;
            dc.DrawRoundedRectangle(b, null, new Rect(x, y, barWidth, halfH * 2), radius, radius);

            if (!IsCompact && !_isSilent && (preset?.ShowPeakHold ?? true))
            {
                float peak = SampleArray(_peaks, i, count);
                if (peak > 0.08f)
                {
                    double pHalf = Math.Min(midY - 1.5, peak * (midY - 2.5) + 1.5);
                    dc.DrawRoundedRectangle(accent, null, new Rect(x, Math.Max(0.5, midY - pHalf - 1.5), barWidth, 1.5), 0.75, 0.75);
                    dc.DrawRoundedRectangle(accent, null, new Rect(x, Math.Min(h - 2.0, midY + pHalf), barWidth, 1.5), 0.75, 0.75);
                }
            }
        }
    }

    private void RenderDotMatrix(DrawingContext dc, double w, double h, int cols, Brush accent, Brush dim, VisualizerPreset? preset)
    {
        int rows = IsCompact ? 5 : 8;
        double gapY = IsCompact ? 1.5 : 1.8;
        double maxDot = preset?.DotSize ?? (IsCompact ? 2.4 : 2.8);
        double dot = Math.Clamp((h - gapY * (rows - 1)) / rows, 1.6, maxDot);

        double maxSpanW = IsCompact ? w : (w - 8.0);
        double stepX = cols > 1
            ? Math.Clamp((maxSpanW - dot) / (cols - 1), dot + 1.6, IsCompact ? dot + 3.2 : 24.0)
            : 0;
        double totalW = cols > 1 ? (cols - 1) * stepX + dot : dot;
        double totalH = rows * dot + (rows - 1) * gapY;
        double startX = (w - totalW) * 0.5;
        double startY = (h - totalH) * 0.5;
        double r = dot * 0.5;

        for (int c = 0; c < cols; c++)
        {
            float level = SampleArray(_bands, c, cols);
            int litRows = _isSilent ? 1 : Math.Clamp((int)Math.Round(level * rows), 1, rows);
            double cx = startX + c * stepX + r;

            for (int row = 0; row < rows; row++)
            {
                int fromBottom = rows - 1 - row;
                bool isLit = !_isSilent && fromBottom < litRows;
                bool isBaseline = _isSilent && fromBottom == 0;
                double cy = startY + row * (dot + gapY) + r;

                Brush b = isLit ? accent : (isBaseline ? dim : DimVeryFaintBrush);
                dc.DrawEllipse(b, null, new Point(cx, cy), r, r);
            }
        }
    }

    private void RenderCircularSpectrum(DrawingContext dc, double w, double h, int count, Brush accent, Brush? glow, Brush dim, VisualizerPreset? preset)
    {
        double cx = w * 0.5;
        double cy = h * 0.5;
        double maxR = Math.Min(w, h) * 0.46;
        double baseR = Math.Max(6.0, maxR * 0.44);
        double maxBarLen = Math.Max(4.0, maxR - baseR);
        double strokeW = Math.Clamp(preset?.BarWidth ?? 2.6, 1.4, 5.0);

        var ringPen = GetOrBuildPen(dim, 1.1);
        dc.DrawEllipse(null, ringPen, new Point(cx, cy), baseR, baseR);

        var activePen = GetOrBuildPen(accent, strokeW);
        var glowPen = glow is not null ? GetOrBuildPen(glow, strokeW + 2.4) : null;

        for (int i = 0; i < count; i++)
        {
            float level = SampleArray(_bands, i, count);
            double angle = (i / (double)count) * Math.PI * 2.0 - Math.PI * 0.5;
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            double len = _isSilent ? 2.0 : Math.Max(2.5, level * maxBarLen);

            var p1 = new Point(cx + cos * baseR, cy + sin * baseR);
            var p2 = new Point(cx + cos * (baseR + len), cy + sin * (baseR + len));

            if (glowPen is not null && !_isSilent && level > 0.14f)
                dc.DrawLine(glowPen, p1, p2);
            dc.DrawLine((!_isSilent && level > 0.06f) ? activePen : ringPen, p1, p2);
        }
    }

    private void RenderParticleWave(DrawingContext dc, double w, double h, int count, Brush accent, Brush? glow, Brush dim, VisualizerPreset? preset)
    {
        double midY = h * 0.55;
        double dotR = Math.Clamp((preset?.DotSize ?? 3.0) * 0.6, 1.4, 5.0);
        dc.DrawLine(BaseReferencePen, new Point(2, midY), new Point(w - 2, midY));

        for (int i = 0; i < count; i++)
        {
            float level = SampleArray(_bands, i, count);
            float peak = SampleArray(_peaks, i, count);
            double x = count > 1 ? 6 + (i / (double)(count - 1)) * (w - 12) : w * 0.5;
            double y = _isSilent ? midY : midY - level * (h * 0.42);
            double r = _isSilent ? Math.Max(1.3, dotR * 0.7) : dotR * (0.75 + level * 0.75);

            if (glow is not null && !_isSilent && level > 0.12f)
                dc.DrawEllipse(glow, null, new Point(x, y), r * 1.9, r * 1.9);

            dc.DrawEllipse((!_isSilent && level > 0.05f) ? accent : dim, null, new Point(x, y), r, r);

            if (!_isSilent && peak > level + 0.06f)
            {
                double py = midY - peak * (h * 0.42);
                dc.DrawEllipse(dim, null, new Point(x, py), Math.Max(1.0, r * 0.55), Math.Max(1.0, r * 0.55));
            }
        }
    }

    private void RenderOscilloscope(DrawingContext dc, double w, double h, Brush accent, Brush? glow, Brush dim, VisualizerPreset? preset)
    {
        double midY = h * 0.5;
        // Subtle studio graticule lines
        dc.DrawLine(BaseReferencePen, new Point(2, midY), new Point(w - 2, midY));
        dc.DrawLine(BaseReferencePen, new Point(2, h * 0.25), new Point(w - 2, h * 0.25));
        dc.DrawLine(BaseReferencePen, new Point(2, h * 0.75), new Point(w - 2, h * 0.75));
        dc.DrawLine(BaseReferencePen, new Point(w * 0.5, 2), new Point(w * 0.5, h - 2));

        if (_isSilent || _waveform.Length < 2)
        {
            dc.DrawLine(GetOrBuildQuietPen(dim), new Point(2, midY), new Point(w - 2, midY));
            return;
        }

        // Trigger-stabilized zero-crossing alignment for crisp oscilloscope trace
        int start = 0;
        for (int i = 1; i < _waveform.Length / 2; i++)
        {
            if (_waveform[i - 1] <= 0f && _waveform[i] > 0f)
            {
                start = i;
                break;
            }
        }

        int n = _waveform.Length - start;
        var geo = new StreamGeometry();
        double amp = h * 0.44;
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(0, midY - Math.Clamp(_waveform[start], -1f, 1f) * amp), false, false);
            for (int i = 1; i < n; i++)
            {
                double x = (i / (double)Math.Max(1, n - 1)) * w;
                double y = midY - Math.Clamp(_waveform[start + i], -1f, 1f) * amp;
                ctx.LineTo(new Point(x, y), true, true);
            }
        }
        geo.Freeze();

        double sw = preset?.StrokeWidth ?? 1.6;
        if (glow is not null)
            dc.DrawGeometry(null, GetOrBuildPen(glow, sw + 2.6), geo);
        dc.DrawGeometry(null, GetOrBuildWavePen(accent, sw), geo);
    }

    private void RenderMinimalLine(DrawingContext dc, double w, double h, int count, Brush accent, Brush dim, VisualizerPreset? preset)
    {
        double baseY = h - 4.0;
        double sw = preset?.StrokeWidth ?? 1.4;
        if (_isSilent)
        {
            dc.DrawLine(GetOrBuildQuietPen(dim), new Point(2, baseY), new Point(w - 2, baseY));
            return;
        }

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            for (int i = 0; i < count; i++)
            {
                float level = SampleArray(_bands, i, count);
                double x = count > 1 ? 2 + (i / (double)(count - 1)) * (w - 4) : w * 0.5;
                double y = baseY - level * (h - 8.0);
                if (i == 0) ctx.BeginFigure(new Point(x, y), false, false);
                else ctx.LineTo(new Point(x, y), true, true);
            }
        }
        geo.Freeze();
        dc.DrawGeometry(null, GetOrBuildWavePen(accent, sw), geo);
    }

    private void RenderWaveform(DrawingContext dc, double w, double h, Brush accent, Brush? glow, Brush dim, VisualizerPreset? preset)
    {
        double midY = h * 0.5;
        dc.DrawLine(BaseReferencePen, new Point(1, midY), new Point(w - 1, midY));

        if (_isSilent || _waveform.Length < 2)
        {
            dc.DrawLine(GetOrBuildQuietPen(dim), new Point(1, midY), new Point(w - 1, midY));
            return;
        }

        int n = _waveform.Length;
        if (_wavePts.Length != n) _wavePts = new Point[n];
        double amp = h * 0.44;
        for (int i = 0; i < n; i++)
        {
            double x = (i / (double)(n - 1)) * w;
            double s = Math.Clamp(_waveform[i], -1.0f, 1.0f);
            _wavePts[i] = new Point(x, midY - s * amp);
        }

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(_wavePts[0], false, false);
            for (int i = 1; i < n - 1; i++)
            {
                var mid = new Point((_wavePts[i].X + _wavePts[i + 1].X) * 0.5, (_wavePts[i].Y + _wavePts[i + 1].Y) * 0.5);
                ctx.QuadraticBezierTo(_wavePts[i], mid, true, true);
            }
            ctx.LineTo(_wavePts[n - 1], true, true);
        }
        geo.Freeze();

        double sw = preset?.StrokeWidth ?? (IsCompact ? 1.5 : 1.85);
        if (glow is not null)
            dc.DrawGeometry(null, GetOrBuildPen(glow, sw + 2.5), geo);
        dc.DrawGeometry(null, GetOrBuildWavePen(accent, sw), geo);
    }

    private Pen GetOrBuildWavePen(Brush brush, double width)
    {
        if (_cachedWavePen is not null && ReferenceEquals(_cachedWaveBrush, brush) && Math.Abs(_cachedWaveWidth - width) < 0.05)
            return _cachedWavePen;

        _cachedWaveBrush = brush;
        _cachedWaveWidth = width;
        _cachedWavePen = new Pen(brush, width)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        if (_cachedWavePen.CanFreeze) _cachedWavePen.Freeze();
        return _cachedWavePen;
    }

    private Pen GetOrBuildQuietPen(Brush dim)
    {
        if (_cachedQuietPen is not null && ReferenceEquals(_cachedQuietBrush, dim))
            return _cachedQuietPen;
        _cachedQuietBrush = dim;
        _cachedQuietPen = new Pen(dim, 1.35) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (_cachedQuietPen.CanFreeze) _cachedQuietPen.Freeze();
        return _cachedQuietPen;
    }

    private static Pen GetOrBuildPen(Brush brush, double thickness)
    {
        var p = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (p.CanFreeze) p.Freeze();
        return p;
    }

    private static Color ParseHexOrDefault(string hex, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return fallback; }
    }

    private static Pen CreateFrozenPen(Color color, double thickness)
    {
        var p = new Pen(CreateFrozenBrush(color), thickness);
        p.Freeze();
        return p;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }
}
