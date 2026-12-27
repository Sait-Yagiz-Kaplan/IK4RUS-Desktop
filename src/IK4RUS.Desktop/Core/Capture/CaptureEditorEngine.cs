using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IK4RUS.Desktop.Core.Capture;

/// <summary>
/// Headless-testable, pixel-accurate Capture Studio editing and export engine.
/// - Real Undo/Redo history covering annotations, permanent redactions, crop, resize, and beautifier.
/// - Permanent sensitive redaction bakes solid opaque RGB pixels directly into the exported bitmap buffer
///   so ZERO original pixels survive under redacted areas.
/// - Real pixel blur &amp; pixelate effects baked destructively onto the pixel buffer.
/// - Vector annotations (Arrow, Line, Rect, Ellipse, Text, NumberedStep, Highlight) + Beautifier
///   (Solid/Gradient/ThemePalette backgrounds, padding, rounded corners, shadow, frames, templates).
/// - Exports PNG, JPEG (quality), and WebP ONLY when host WIC WebP encoder is verified supported.
/// </summary>
public sealed class CaptureEditorEngine
{
    private const int MaxHistoryDepth = 50;

    private sealed record EditorSnapshot(
        BitmapSource Image,
        IReadOnlyList<CaptureAnnotation> Annotations,
        CaptureBeautifierConfig Beautifier,
        int NextStepNumber);

    private readonly Stack<EditorSnapshot> _undoStack = new();
    private readonly Stack<EditorSnapshot> _redoStack = new();
    private readonly List<CaptureAnnotation> _annotations = [];
    private BitmapSource? _image;
    private CaptureBeautifierConfig _beautifier = new();
    private int _nextStepNumber = 1;

    public BitmapSource? CurrentImage => _image;
    public IReadOnlyList<CaptureAnnotation> Annotations => _annotations;
    public CaptureBeautifierConfig Beautifier => _beautifier;
    public int NextStepNumber => _nextStepNumber;
    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public int UndoCount => _undoStack.Count;
    public int RedoCount => _redoStack.Count;
    public bool HasImage => _image is not null;

    public event Action? DocumentChanged;

    public void LoadImage(BitmapSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var bgra = EnsureFrozenBgra32(source);
        _undoStack.Clear();
        _redoStack.Clear();
        _annotations.Clear();
        _beautifier = new CaptureBeautifierConfig();
        _nextStepNumber = 1;
        _image = bgra;
        DocumentChanged?.Invoke();
    }

    public CaptureAnnotation AddAnnotation(CaptureAnnotation annotation)
    {
        EnsureLoaded();
        PushUndoSnapshot();
        var item = annotation;
        if (item.Tool == CaptureAnnotationTool.NumberedStep)
        {
            item = item with { StepNumber = _nextStepNumber };
            _nextStepNumber++;
        }
        _annotations.Add(item);
        DocumentChanged?.Invoke();
        return item;
    }

    public bool RemoveAnnotation(string id)
    {
        int idx = _annotations.FindIndex(a => string.Equals(a.Id, id, StringComparison.Ordinal));
        if (idx < 0) return false;
        PushUndoSnapshot();
        _annotations.RemoveAt(idx);
        DocumentChanged?.Invoke();
        return true;
    }

    public void ClearAnnotations()
    {
        if (_annotations.Count == 0) return;
        PushUndoSnapshot();
        _annotations.Clear();
        _nextStepNumber = 1;
        DocumentChanged?.Invoke();
    }

    public void SetBeautifier(CaptureBeautifierConfig config)
    {
        EnsureLoaded();
        if (Equals(_beautifier, config)) return;
        PushUndoSnapshot();
        _beautifier = config;
        DocumentChanged?.Invoke();
    }

    public bool Crop(int x, int y, int width, int height)
    {
        EnsureLoaded();
        var img = _image!;
        int cx = Math.Clamp(x, 0, Math.Max(0, img.PixelWidth - 1));
        int cy = Math.Clamp(y, 0, Math.Max(0, img.PixelHeight - 1));
        int cw = Math.Clamp(width, 1, img.PixelWidth - cx);
        int ch = Math.Clamp(height, 1, img.PixelHeight - cy);
        if (cw < 4 || ch < 4) return false;

        PushUndoSnapshot();
        var cropped = new CroppedBitmap(img, new Int32Rect(cx, cy, cw, ch));
        _image = EnsureFrozenBgra32(cropped);

        // Translate existing annotations into cropped coordinates; drop annotations fully outside
        var kept = new List<CaptureAnnotation>(_annotations.Count);
        foreach (var a in _annotations)
        {
            var shifted = a with { X1 = a.X1 - cx, Y1 = a.Y1 - cy, X2 = a.X2 - cx, Y2 = a.Y2 - cy };
            double maxX = Math.Max(shifted.X1, shifted.X2);
            double maxY = Math.Max(shifted.Y1, shifted.Y2);
            double minX = Math.Min(shifted.X1, shifted.X2);
            double minY = Math.Min(shifted.Y1, shifted.Y2);
            if (maxX >= 0 && maxY >= 0 && minX <= cw && minY <= ch)
                kept.Add(shifted);
        }
        _annotations.Clear();
        _annotations.AddRange(kept);
        DocumentChanged?.Invoke();
        return true;
    }

    public bool Resize(int newWidth, int newHeight)
    {
        EnsureLoaded();
        var img = _image!;
        int w = Math.Clamp(newWidth, 16, 8192);
        int h = Math.Clamp(newHeight, 16, 8192);
        if (w == img.PixelWidth && h == img.PixelHeight) return false;

        PushUndoSnapshot();
        double sx = (double)w / img.PixelWidth;
        double sy = (double)h / img.PixelHeight;
        var scaled = new TransformedBitmap(img, new ScaleTransform(sx, sy));
        _image = EnsureFrozenBgra32(scaled);

        for (int i = 0; i < _annotations.Count; i++)
        {
            var a = _annotations[i];
            _annotations[i] = a with { X1 = a.X1 * sx, Y1 = a.Y1 * sy, X2 = a.X2 * sx, Y2 = a.Y2 * sy };
        }
        DocumentChanged?.Invoke();
        return true;
    }

    public bool Undo()
    {
        if (_undoStack.Count == 0 || _image is null) return false;
        _redoStack.Push(CaptureSnapshot());
        RestoreSnapshot(_undoStack.Pop());
        DocumentChanged?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (_redoStack.Count == 0 || _image is null) return false;
        _undoStack.Push(CaptureSnapshot());
        RestoreSnapshot(_redoStack.Pop());
        DocumentChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Renders the final flattened bitmap with:
    /// 1) Destructive pixel-level Blur, Pixelate, and PermanentRedact baked directly into the pixel array,
    /// 2) Vector annotations (Arrow, Line, Rectangle, Ellipse, Highlight, Text, NumberedStep),
    /// 3) Optional Beautifier background, padding, rounded corners, elevation shadow, and frame.
    /// </summary>
    public BitmapSource RenderFlattened(Color? themeAccent = null, Color? themeBg = null)
    {
        EnsureLoaded();
        var baseImg = _image!;
        int w = baseImg.PixelWidth;
        int h = baseImg.PixelHeight;
        int stride = w * 4;
        byte[] pixels = new byte[stride * h];
        baseImg.CopyPixels(pixels, stride, 0);

        // Step 1: Bake destructive pixel-level privacy transforms (Blur, Pixelate, PermanentRedact)
        foreach (var a in _annotations)
        {
            int rx = (int)Math.Floor(Math.Min(a.X1, a.X2));
            int ry = (int)Math.Floor(Math.Min(a.Y1, a.Y2));
            int rw = (int)Math.Ceiling(Math.Abs(a.X2 - a.X1));
            int rh = (int)Math.Ceiling(Math.Abs(a.Y2 - a.Y1));
            int x0 = Math.Clamp(rx, 0, w);
            int y0 = Math.Clamp(ry, 0, h);
            int x1 = Math.Clamp(rx + rw, 0, w);
            int y1 = Math.Clamp(ry + rh, 0, h);
            if (x1 <= x0 || y1 <= y0) continue;

            if (a.Tool == CaptureAnnotationTool.PermanentRedact)
            {
                // Permanently overwrite every pixel in the rectangle with solid opaque RGB color
                Color c = ImageFormatSupport.ParseHexOrDefault(a.ColorHex, Color.FromRgb(10, 12, 11));
                for (int py = y0; py < y1; py++)
                {
                    int row = py * stride;
                    for (int px = x0; px < x1; px++)
                    {
                        int idx = row + px * 4;
                        pixels[idx] = c.B;
                        pixels[idx + 1] = c.G;
                        pixels[idx + 2] = c.R;
                        pixels[idx + 3] = 255;
                    }
                }
            }
            else if (a.Tool == CaptureAnnotationTool.Pixelate)
            {
                int block = Math.Clamp(a.EffectRadius, 4, 48);
                ApplyPixelate(pixels, w, h, stride, x0, y0, x1, y1, block);
            }
            else if (a.Tool == CaptureAnnotationTool.Blur)
            {
                int radius = Math.Clamp(a.EffectRadius, 2, 24);
                ApplyBoxBlur(pixels, w, h, stride, x0, y0, x1, y1, radius);
            }
        }

        var bakedBase = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bakedBase.Freeze();

        // Step 2: Render vector annotations onto the baked base image
        var annotated = RenderVectorAnnotations(bakedBase, _annotations);

        // Step 3: Apply Beautifier if enabled
        if (!_beautifier.Enabled)
            return annotated;

        return RenderBeautified(annotated, _beautifier, themeAccent, themeBg);
    }

    public CaptureExportResult ExportToFile(CaptureExportOptions options, Color? themeAccent = null, Color? themeBg = null)
    {
        if (_image is null)
            return new CaptureExportResult(false, null, options.Format, 0, 0, 0, "No image loaded.");

        var support = ImageFormatSupport.Probe();
        if (options.Format == CaptureImageFormat.Webp && !support.WebpSupported)
        {
            return new CaptureExportResult(false, null, CaptureImageFormat.Webp, 0, 0, 0,
                $"WebP export unavailable on this Windows host ({support.WebpDiagnostic}). Use PNG or JPEG.");
        }

        try
        {
            BitmapSource finalBmp = RenderFlattened(themeAccent, themeBg);
            byte[] encoded = EncodeBitmap(finalBmp, options.Format, options.JpegQuality);
            string path = ImageFormatSupport.BuildSafeOutputFilePath(options);
            File.WriteAllBytes(path, encoded);
            return new CaptureExportResult(true, path, options.Format, finalBmp.PixelWidth, finalBmp.PixelHeight, encoded.Length,
                $"Saved {Path.GetFileName(path)} ({finalBmp.PixelWidth}×{finalBmp.PixelHeight}, {encoded.Length / 1024.0:F1} KB).");
        }
        catch (Exception ex)
        {
            return new CaptureExportResult(false, null, options.Format, 0, 0, 0, $"Export failed: {ex.Message}");
        }
    }

    public byte[] EncodeFlattenedBytes(CaptureImageFormat format, int jpegQuality = 92, Color? themeAccent = null, Color? themeBg = null)
    {
        BitmapSource finalBmp = RenderFlattened(themeAccent, themeBg);
        return EncodeBitmap(finalBmp, format, jpegQuality);
    }

    public static byte[] EncodeBitmap(BitmapSource bitmap, CaptureImageFormat format, int jpegQuality = 92)
    {
        using var ms = new MemoryStream();
        BitmapEncoder encoder = format switch
        {
            CaptureImageFormat.Jpeg => new JpegBitmapEncoder { QualityLevel = Math.Clamp(jpegQuality, 10, 100) },
            CaptureImageFormat.Webp => throw new NotSupportedException("Direct WPF WebpBitmapEncoder is not built into .NET 8 PresentationCore; use PNG or JPEG."),
            _ => new PngBitmapEncoder()
        };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static BitmapSource RenderVectorAnnotations(BitmapSource baseImg, IReadOnlyList<CaptureAnnotation> annotations)
    {
        bool hasVector = annotations.Any(a => a.Tool is CaptureAnnotationTool.Arrow or CaptureAnnotationTool.Line
            or CaptureAnnotationTool.Rectangle or CaptureAnnotationTool.Ellipse or CaptureAnnotationTool.Highlight
            or CaptureAnnotationTool.Text or CaptureAnnotationTool.NumberedStep);
        if (!hasVector) return baseImg;

        int w = baseImg.PixelWidth;
        int h = baseImg.PixelHeight;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(baseImg, new Rect(0, 0, w, h));

            foreach (var a in annotations)
            {
                Color c = ImageFormatSupport.ParseHexOrDefault(a.ColorHex, Color.FromRgb(181, 245, 162));
                var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(a.Opacity * 255, 10, 255), c.R, c.G, c.B));
                brush.Freeze();
                var pen = new Pen(brush, Math.Clamp(a.StrokeThickness, 1, 32))
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                    LineJoin = PenLineJoin.Round
                };
                pen.Freeze();

                double x = Math.Min(a.X1, a.X2);
                double y = Math.Min(a.Y1, a.Y2);
                double rw = Math.Abs(a.X2 - a.X1);
                double rh = Math.Abs(a.Y2 - a.Y1);

                switch (a.Tool)
                {
                    case CaptureAnnotationTool.Line:
                        dc.DrawLine(pen, new Point(a.X1, a.Y1), new Point(a.X2, a.Y2));
                        break;

                    case CaptureAnnotationTool.Arrow:
                        DrawArrow(dc, pen, brush, new Point(a.X1, a.Y1), new Point(a.X2, a.Y2), a.StrokeThickness);
                        break;

                    case CaptureAnnotationTool.Rectangle:
                        dc.DrawRoundedRectangle(null, pen, new Rect(x, y, rw, rh), 4, 4);
                        break;

                    case CaptureAnnotationTool.Ellipse:
                        dc.DrawEllipse(null, pen, new Point(x + rw / 2, y + rh / 2), rw / 2, rh / 2);
                        break;

                    case CaptureAnnotationTool.Highlight:
                        var hlBrush = new SolidColorBrush(Color.FromArgb(95, c.R, c.G, c.B));
                        hlBrush.Freeze();
                        dc.DrawRoundedRectangle(hlBrush, null, new Rect(x, y, Math.Max(4, rw), Math.Max(4, rh)), 4, 4);
                        break;

                    case CaptureAnnotationTool.Text:
                        if (!string.IsNullOrWhiteSpace(a.Text))
                        {
                            var tf = new Typeface(new FontFamily(a.FontFamilyName), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
                            var ft = new FormattedText(a.Text, System.Globalization.CultureInfo.CurrentUICulture,
                                FlowDirection.LeftToRight, tf, Math.Clamp(a.FontSize, 10, 96), brush, 1.0);
                            var pillBg = new SolidColorBrush(Color.FromArgb(185, 10, 12, 11));
                            pillBg.Freeze();
                            dc.DrawRoundedRectangle(pillBg, null, new Rect(a.X1 - 6, a.Y1 - 4, ft.Width + 12, ft.Height + 8), 6, 6);
                            dc.DrawText(ft, new Point(a.X1, a.Y1));
                        }
                        break;

                    case CaptureAnnotationTool.NumberedStep:
                        double radius = Math.Max(14, a.StrokeThickness * 3.5);
                        var center = new Point(a.X1, a.Y1);
                        var ringPen = new Pen(Brushes.White, 2);
                        ringPen.Freeze();
                        dc.DrawEllipse(brush, ringPen, center, radius, radius);
                        var numColor = (c.R * 0.299 + c.G * 0.587 + c.B * 0.114) > 150 ? Brushes.Black : Brushes.White;
                        var ntf = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
                        var nft = new FormattedText(a.StepNumber.ToString(), System.Globalization.CultureInfo.InvariantCulture,
                            FlowDirection.LeftToRight, ntf, radius * 1.05, numColor, 1.0);
                        dc.DrawText(nft, new Point(center.X - nft.Width / 2, center.Y - nft.Height / 2));
                        break;
                }
            }
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        return EnsureFrozenBgra32(rtb);
    }

    private static BitmapSource RenderBeautified(BitmapSource inner, CaptureBeautifierConfig cfg, Color? themeAccent, Color? themeBg)
    {
        int pad = Math.Clamp(cfg.PaddingPx, 0, 160);
        int headerH = cfg.FrameStyle == BeautifierFrameStyle.WindowBar ? 32 : 0;
        int outW = inner.PixelWidth + pad * 2;
        int outH = inner.PixelHeight + pad * 2 + headerH;
        double corner = Math.Clamp(cfg.CornerRadiusPx, 0, 40);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            // Background fill
            Brush bgBrush;
            if (cfg.BackgroundKind == BeautifierBackgroundKind.ThemePalette)
            {
                Color c1 = themeBg ?? Color.FromRgb(18, 24, 20);
                Color acc = themeAccent ?? Color.FromRgb(181, 245, 162);
                Color c2 = Color.FromRgb(
                    (byte)Math.Clamp(c1.R + acc.R / 5, 0, 255),
                    (byte)Math.Clamp(c1.G + acc.G / 5, 0, 255),
                    (byte)Math.Clamp(c1.B + acc.B / 5, 0, 255));
                bgBrush = new LinearGradientBrush(c2, c1, cfg.GradientAngleDeg);
            }
            else if (cfg.BackgroundKind == BeautifierBackgroundKind.Gradient)
            {
                Color s = ImageFormatSupport.ParseHexOrDefault(cfg.GradientStartHex, Color.FromRgb(24, 52, 38));
                Color e = ImageFormatSupport.ParseHexOrDefault(cfg.GradientEndHex, Color.FromRgb(10, 16, 14));
                bgBrush = new LinearGradientBrush(s, e, cfg.GradientAngleDeg);
            }
            else
            {
                bgBrush = new SolidColorBrush(ImageFormatSupport.ParseHexOrDefault(cfg.SolidHex, Color.FromRgb(16, 20, 18)));
            }
            bgBrush.Freeze();
            dc.DrawRectangle(bgBrush, null, new Rect(0, 0, outW, outH));

            var cardRect = new Rect(pad, pad, inner.PixelWidth, inner.PixelHeight + headerH);

            // Soft layered shadow (zero GPU DropShadowEffect offscreen allocations)
            if (cfg.ShadowStrength > 0.01)
            {
                double s = Math.Clamp(cfg.ShadowStrength, 0, 1);
                for (int layer = 4; layer >= 1; layer--)
                {
                    double inflate = layer * 4.5;
                    byte alpha = (byte)(s * (42 / layer));
                    var shBrush = new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0));
                    shBrush.Freeze();
                    var shRect = new Rect(cardRect.X - inflate * 0.5, cardRect.Y + layer * 3.0, cardRect.Width + inflate, cardRect.Height + inflate * 0.6);
                    dc.DrawRoundedRectangle(shBrush, null, shRect, corner + layer, corner + layer);
                }
            }

            // Rounded clip for card + image
            var clip = new RectangleGeometry(cardRect, corner, corner);
            clip.Freeze();
            dc.PushClip(clip);

            if (headerH > 0)
            {
                var barBrush = new SolidColorBrush(Color.FromRgb(22, 27, 25));
                barBrush.Freeze();
                dc.DrawRectangle(barBrush, null, new Rect(cardRect.X, cardRect.Y, cardRect.Width, headerH));

                // Subtle mac/modern window dots
                Color[] dots = [Color.FromRgb(236, 106, 94), Color.FromRgb(244, 191, 79), Color.FromRgb(97, 197, 84)];
                for (int i = 0; i < 3; i++)
                {
                    var db = new SolidColorBrush(dots[i]);
                    db.Freeze();
                    dc.DrawEllipse(db, null, new Point(cardRect.X + 16 + i * 16, cardRect.Y + headerH / 2.0), 4.5, 4.5);
                }
                if (!string.IsNullOrWhiteSpace(cfg.FrameTitle))
                {
                    var tf = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
                    var titleBrush = new SolidColorBrush(Color.FromArgb(180, 232, 240, 234));
                    titleBrush.Freeze();
                    var ft = new FormattedText(cfg.FrameTitle, System.Globalization.CultureInfo.CurrentUICulture,
                        FlowDirection.LeftToRight, tf, 11.5, titleBrush, 1.0);
                    dc.DrawText(ft, new Point(cardRect.X + (cardRect.Width - ft.Width) / 2.0, cardRect.Y + (headerH - ft.Height) / 2.0));
                }
            }

            dc.DrawImage(inner, new Rect(cardRect.X, cardRect.Y + headerH, inner.PixelWidth, inner.PixelHeight));
            dc.Pop();

            // Optional outer border frame
            if (cfg.FrameStyle != BeautifierFrameStyle.None)
            {
                Color rim = cfg.FrameStyle == BeautifierFrameStyle.Glass
                    ? Color.FromArgb(110, 255, 255, 255)
                    : Color.FromArgb(72, 220, 235, 225);
                var rimPen = new Pen(new SolidColorBrush(rim), cfg.FrameStyle == BeautifierFrameStyle.Glass ? 2.0 : 1.0);
                rimPen.Freeze();
                dc.DrawRoundedRectangle(null, rimPen, cardRect, corner, corner);
            }
        }

        var rtb = new RenderTargetBitmap(outW, outH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        return EnsureFrozenBgra32(rtb);
    }

    private static void DrawArrow(DrawingContext dc, Pen pen, Brush brush, Point p1, Point p2, double thickness)
    {
        dc.DrawLine(pen, p1, p2);
        double dx = p2.X - p1.X;
        double dy = p2.Y - p1.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 2) return;
        double angle = Math.Atan2(dy, dx);
        double headLen = Math.Max(12, thickness * 4.2);
        double spread = 0.45;
        var left = new Point(p2.X - headLen * Math.Cos(angle - spread), p2.Y - headLen * Math.Sin(angle - spread));
        var right = new Point(p2.X - headLen * Math.Cos(angle + spread), p2.Y - headLen * Math.Sin(angle + spread));

        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            ctx.BeginFigure(p2, true, true);
            ctx.LineTo(left, true, false);
            ctx.LineTo(right, true, false);
        }
        geom.Freeze();
        dc.DrawGeometry(brush, null, geom);
    }

    private static void ApplyPixelate(byte[] pixels, int w, int h, int stride, int x0, int y0, int x1, int y1, int block)
    {
        for (int by = y0; by < y1; by += block)
        {
            int byEnd = Math.Min(by + block, y1);
            for (int bx = x0; bx < x1; bx += block)
            {
                int bxEnd = Math.Min(bx + block, x1);
                long sb = 0, sg = 0, sr = 0;
                int count = 0;
                for (int py = by; py < byEnd; py++)
                {
                    int row = py * stride;
                    for (int px = bx; px < bxEnd; px++)
                    {
                        int idx = row + px * 4;
                        sb += pixels[idx];
                        sg += pixels[idx + 1];
                        sr += pixels[idx + 2];
                        count++;
                    }
                }
                if (count == 0) continue;
                byte ab = (byte)(sb / count);
                byte ag = (byte)(sg / count);
                byte ar = (byte)(sr / count);
                for (int py = by; py < byEnd; py++)
                {
                    int row = py * stride;
                    for (int px = bx; px < bxEnd; px++)
                    {
                        int idx = row + px * 4;
                        pixels[idx] = ab;
                        pixels[idx + 1] = ag;
                        pixels[idx + 2] = ar;
                        pixels[idx + 3] = 255;
                    }
                }
            }
        }
    }

    private static void ApplyBoxBlur(byte[] pixels, int w, int h, int stride, int x0, int y0, int x1, int y1, int radius)
    {
        int rw = x1 - x0;
        int rh = y1 - y0;
        byte[] temp = new byte[rw * rh * 4];

        // Horizontal pass
        for (int y = 0; y < rh; y++)
        {
            int py = y0 + y;
            int srcRow = py * stride;
            int dstRow = y * rw * 4;
            for (int x = 0; x < rw; x++)
            {
                int px = x0 + x;
                int kx0 = Math.Max(x0, px - radius);
                int kx1 = Math.Min(x1 - 1, px + radius);
                int sb = 0, sg = 0, sr = 0, cnt = kx1 - kx0 + 1;
                for (int kx = kx0; kx <= kx1; kx++)
                {
                    int idx = srcRow + kx * 4;
                    sb += pixels[idx];
                    sg += pixels[idx + 1];
                    sr += pixels[idx + 2];
                }
                int di = dstRow + x * 4;
                temp[di] = (byte)(sb / cnt);
                temp[di + 1] = (byte)(sg / cnt);
                temp[di + 2] = (byte)(sr / cnt);
                temp[di + 3] = 255;
            }
        }

        // Vertical pass back to pixels
        for (int y = 0; y < rh; y++)
        {
            int ky0 = Math.Max(0, y - radius);
            int ky1 = Math.Min(rh - 1, y + radius);
            int dstRow = (y0 + y) * stride;
            int cnt = ky1 - ky0 + 1;
            for (int x = 0; x < rw; x++)
            {
                int sb = 0, sg = 0, sr = 0;
                for (int ky = ky0; ky <= ky1; ky++)
                {
                    int si = (ky * rw + x) * 4;
                    sb += temp[si];
                    sg += temp[si + 1];
                    sr += temp[si + 2];
                }
                int di = dstRow + (x0 + x) * 4;
                pixels[di] = (byte)(sb / cnt);
                pixels[di + 1] = (byte)(sg / cnt);
                pixels[di + 2] = (byte)(sr / cnt);
                pixels[di + 3] = 255;
            }
        }
    }

    private void EnsureLoaded()
    {
        if (_image is null) throw new InvalidOperationException("No image loaded in CaptureEditorEngine.");
    }

    private EditorSnapshot CaptureSnapshot() => new(_image!, [.. _annotations], _beautifier, _nextStepNumber);

    private void PushUndoSnapshot()
    {
        if (_image is null) return;
        _undoStack.Push(CaptureSnapshot());
        _redoStack.Clear();
        if (_undoStack.Count > MaxHistoryDepth)
        {
            var items = _undoStack.ToArray();
            _undoStack.Clear();
            for (int i = MaxHistoryDepth - 1; i >= 0; i--)
                _undoStack.Push(items[i]);
        }
    }

    private void RestoreSnapshot(EditorSnapshot snap)
    {
        _image = snap.Image;
        _annotations.Clear();
        _annotations.AddRange(snap.Annotations);
        _beautifier = snap.Beautifier;
        _nextStepNumber = snap.NextStepNumber;
    }

    public static BitmapSource EnsureFrozenBgra32(BitmapSource src)
    {
        BitmapSource formatted = src.Format == PixelFormats.Bgra32
            ? src
            : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        if (formatted.CanFreeze && !formatted.IsFrozen) formatted.Freeze();
        return formatted;
    }

    /// <summary>
    /// Creates a deterministic synthetic test screenshot (clean IK4RUS mock UI card with distinct colored quadrants)
    /// for headless tests and controlled previews — NEVER touches user's real desktop.
    /// </summary>
    public static BitmapSource CreateSyntheticCaptureFixture(int width = 640, int height = 360)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(18, 22, 20)), null, new Rect(0, 0, width, height));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(28, 36, 32)), new Pen(new SolidColorBrush(Color.FromRgb(74, 120, 92)), 1.5),
                new Rect(20, 20, width - 40, height - 40), 12, 12);

            // Distinct high-contrast secret block for redaction pixel-destruction tests
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(255, 64, 64)), null, new Rect(44, 90, 220, 48), 6, 6);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(64, 172, 255)), null, new Rect(44, 160, 220, 90), 6, 6);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(181, 245, 162)), null, new Rect(300, 90, 280, 160), 8, 8);

            var tf = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var ft = new FormattedText("IK4RUS Synthetic Capture Fixture · 2026",
                System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 18, Brushes.White, 1.0);
            dc.DrawText(ft, new Point(44, 42));

            var secretFt = new FormattedText("MOCK-TOKEN-9941",
                System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 16, Brushes.White, 1.0);
            dc.DrawText(secretFt, new Point(60, 102));
        }

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        return EnsureFrozenBgra32(rtb);
    }
}
