using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Backdrop;

public enum BackdropEffectMode
{
    Off,
    Dim,
    Blur,
    BlurDim,
    Acrylic
}

public sealed record BackdropConfig(
    BackdropEffectMode Mode,
    double BlurRadius,
    int DimPercent,
    bool ThemeTint,
    int OpenDurationMs,
    int CloseDurationMs,
    string MonitorScope)
{
    public static BackdropConfig Default { get; } = new(
        BackdropEffectMode.BlurDim,
        BlurRadius: 18.0,
        DimPercent: 35,
        ThemeTint: false,
        OpenDurationMs: 220,
        CloseDurationMs: 170,
        MonitorScope: "ActiveMonitor");

    public static BackdropEffectMode ParseMode(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "off" or "kapalı" or "kapali" => BackdropEffectMode.Off,
        "dim" => BackdropEffectMode.Dim,
        "blur" => BackdropEffectMode.Blur,
        "acrylic" => BackdropEffectMode.Acrylic,
        _ => BackdropEffectMode.BlurDim
    };
}

public sealed record BackdropEdgeSourceMetrics(
    int SourceWidth,
    int SourceHeight,
    int OutputWidth,
    int OutputHeight,
    int DownsampleScale,
    double TopSharpness,
    double BottomSharpness,
    double LeftSharpness,
    double RightSharpness);

public sealed record BackdropBlurResult(
    BitmapSource? BlurredBitmap,
    bool CaptureSucceeded,
    bool FellBackToDim,
    double ElapsedMs,
    string MethodSummary,
    BackdropEdgeSourceMetrics? SourceEdgeMetrics = null);

/// <summary>
/// Transient in-memory full-screen monitor blur engine for Command Space V0.3.5.
/// Guarantees:
/// - Captures at most ONE single frame of ONLY the target monitor right before overlay open.
/// - Applies a 4x area-downsampled 3-pass separable box blur (Gaussian approximation, O(N), ~2–4 ms).
/// - NEVER writes captured images to disk, NEVER transmits over network, NEVER polls per-frame.
/// - Immediately releases all Win32 GDI handles in finally blocks (zero GDI leaks).
/// - Respects protected content / capture restrictions and cleanly falls back to Dim mode if blocked.
/// - Supports a synthetic test surface override exclusively for automated privacy-safe visual regression tests.
/// </summary>
public static class ScreenBackdropBlurEngine
{
    public static bool IsLiveAcrylicSupported =>
        Environment.OSVersion.Version.Build >= 22621 &&
        NativeMethods.DwmIsCompositionEnabled(out bool enabled) == 0 && enabled;

    public static BackdropBlurResult CaptureAndBlurMonitor(
        MonitorInfoModel monitor,
        double blurRadius,
        BitmapSource? syntheticSurfaceOverride = null)
    {
        var sw = Stopwatch.StartNew();
        double clampedRadius = Math.Clamp(blurRadius, 0.0, 40.0);

        if (syntheticSurfaceOverride is not null)
        {
            var (blurred, edgeMetrics) = BlurBitmapSourceWithMetrics(syntheticSurfaceOverride, clampedRadius);
            sw.Stop();
            return new BackdropBlurResult(
                blurred,
                CaptureSucceeded: blurred is not null,
                FellBackToDim: blurred is null,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                MethodSummary: blurred is not null
                    ? $"Static Gaussian Blur (controlled test surface, r={clampedRadius:F0}, {sw.Elapsed.TotalMilliseconds:F1}ms)"
                    : "Fallback to Dim (synthetic blur failed)",
                SourceEdgeMetrics: edgeMetrics);
        }

        if (monitor.PixelWidth <= 0 || monitor.PixelHeight <= 0)
        {
            sw.Stop();
            return new BackdropBlurResult(null, false, true, sw.Elapsed.TotalMilliseconds, "Fallback to Dim (invalid monitor bounds)");
        }

        int rawLen = monitor.PixelWidth * monitor.PixelHeight * 4;
        byte[]? rentedRaw = ArrayPool<byte>.Shared.Rent(rawLen);
        try
        {
            bool captured = TryCaptureMonitorBgra(monitor.PixelLeft, monitor.PixelTop, monitor.PixelWidth, monitor.PixelHeight, rentedRaw);
            if (!captured)
            {
                sw.Stop();
                return new BackdropBlurResult(null, false, true, sw.Elapsed.TotalMilliseconds, "Fallback to Dim (screen capture unavailable or protected)");
            }

            // Respect protected/blank desktop surfaces (e.g. session lock or DRM block returning solid 0x00 frame)
            if (IsUniformBlankCapture(rentedRaw, rawLen))
            {
                sw.Stop();
                return new BackdropBlurResult(null, false, true, sw.Elapsed.TotalMilliseconds, "Fallback to Dim (protected or blank surface)");
            }

            var (resultBmp, edgeMetrics) = DownsampleAndGaussianBlurWithMetrics(rentedRaw, monitor.PixelWidth, monitor.PixelHeight, clampedRadius);
            sw.Stop();

            return new BackdropBlurResult(
                resultBmp,
                CaptureSucceeded: resultBmp is not null,
                FellBackToDim: resultBmp is null,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                MethodSummary: resultBmp is not null
                    ? $"Static Gaussian Blur (transient RAM, r={clampedRadius:F0}, {sw.Elapsed.TotalMilliseconds:F1}ms)"
                    : "Fallback to Dim (blur build failed)",
                SourceEdgeMetrics: edgeMetrics);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rentedRaw);
        }
    }

    public static BitmapSource? BlurBitmapSource(BitmapSource source, double blurRadius)
    {
        var (bmp, _) = BlurBitmapSourceWithMetrics(source, blurRadius);
        return bmp;
    }

    private static (BitmapSource? Bitmap, BackdropEdgeSourceMetrics? Metrics) BlurBitmapSourceWithMetrics(BitmapSource source, double blurRadius)
    {
        try
        {
            var formatted = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int w = formatted.PixelWidth;
            int h = formatted.PixelHeight;
            if (w <= 0 || h <= 0) return (null, null);

            int len = w * h * 4;
            byte[] bgra = ArrayPool<byte>.Shared.Rent(len);
            try
            {
                formatted.CopyPixels(bgra, w * 4, 0);
                return DownsampleAndGaussianBlurWithMetrics(bgra, w, h, Math.Clamp(blurRadius, 0.0, 40.0));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(bgra);
            }
        }
        catch
        {
            return (null, null);
        }
    }

    private static bool TryCaptureMonitorBgra(int x, int y, int width, int height, byte[] targetBuffer)
    {
        IntPtr screenDc = IntPtr.Zero;
        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;
        try
        {
            screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return false;

            memDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return false;

            hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
            if (hBitmap == IntPtr.Zero) return false;

            oldObj = NativeMethods.SelectObject(memDc, hBitmap);
            bool bltOk = NativeMethods.BitBlt(
                memDc, 0, 0, width, height,
                screenDc, x, y,
                NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT);
            if (!bltOk)
            {
                // Retry without CAPTUREBLT in restricted graphics configurations
                bltOk = NativeMethods.BitBlt(memDc, 0, 0, width, height, screenDc, x, y, NativeMethods.SRCCOPY);
                if (!bltOk) return false;
            }

            var bmi = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // Top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0 // BI_RGB
                }
            };

            int scanLines = NativeMethods.GetDIBits(memDc, hBitmap, 0, (uint)height, targetBuffer, ref bmi, NativeMethods.DIB_RGB_COLORS);
            return scanLines > 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (memDc != IntPtr.Zero && oldObj != IntPtr.Zero)
                NativeMethods.SelectObject(memDc, oldObj);
            if (hBitmap != IntPtr.Zero)
                NativeMethods.DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero)
                NativeMethods.DeleteDC(memDc);
            if (screenDc != IntPtr.Zero)
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static bool IsUniformBlankCapture(byte[] bgra, int length)
    {
        if (length < 16 || bgra.Length < length) return true;
        int step = Math.Max(4, (length / 4096) & ~3);
        for (int i = 0; i < length - 3; i += step)
        {
            if (bgra[i] != 0 || bgra[i + 1] != 0 || bgra[i + 2] != 0)
                return false;
        }
        return true;
    }

    /// <summary>
    /// 4x box-area downsample (ceiling-divided for exact right/bottom edge coverage on any resolution)
    /// + 3-pass separable O(N) sliding-window box blur (converges smoothly to Gaussian).
    /// Computes numeric-only transient source edge sharpness scalars strictly in RAM (zero pixels exposed/saved).
    /// Uses ArrayPool&lt;byte&gt; to eliminate ~9 MiB LOH allocations per Command Space open.
    /// Runs in ~2–4 ms on 1080p and returns a frozen Bgr32 BitmapSource ready for GPU hardware scaling.
    /// </summary>
    private static (BitmapSource? Bitmap, BackdropEdgeSourceMetrics? Metrics) DownsampleAndGaussianBlurWithMetrics(
        byte[] srcBgra, int srcW, int srcH, double blurRadius)
    {
        if (srcW <= 0 || srcH <= 0) return (null, null);

        int scale = blurRadius <= 1.0 ? 2 : 4;
        // Ceiling division guarantees 100% pixel coverage even on non-multiple-of-4 widths/heights (e.g. 1366x768)
        int dstW = Math.Max(16, (srcW + scale - 1) / scale);
        int dstH = Math.Max(16, (srcH + scale - 1) / scale);
        int dstBytes = dstW * dstH * 4;

        // Compute numeric-only source edge sharpness strictly in transient RAM (never persists any image)
        int edgeBandH = Math.Clamp(Math.Min(48, srcH / 8), 8, Math.Max(8, srcH - 2));
        int edgeBandW = Math.Clamp(Math.Min(64, srcW / 8), 8, Math.Max(8, srcW - 2));
        double srcTopSharp = MeasureRegionSharpnessFast(srcBgra, srcW, srcH, 8, 0, Math.Max(8, srcW - 16), edgeBandH, step: 2);
        double srcBottomSharp = MeasureRegionSharpnessFast(srcBgra, srcW, srcH, 8, Math.Max(0, srcH - edgeBandH), Math.Max(8, srcW - 16), edgeBandH, step: 2);
        double srcLeftSharp = MeasureRegionSharpnessFast(srcBgra, srcW, srcH, 0, 8, edgeBandW, Math.Max(8, srcH - 16), step: 2);
        double srcRightSharp = MeasureRegionSharpnessFast(srcBgra, srcW, srcH, Math.Max(0, srcW - edgeBandW), 8, edgeBandW, Math.Max(8, srcH - 16), step: 2);
        var metrics = new BackdropEdgeSourceMetrics(
            srcW, srcH, dstW, dstH, scale,
            srcTopSharp, srcBottomSharp, srcLeftSharp, srcRightSharp);

        byte[] bufA = ArrayPool<byte>.Shared.Rent(dstBytes);
        byte[] bufB = ArrayPool<byte>.Shared.Rent(dstBytes);
        try
        {
            // Area-averaged downsample covering full [0, srcW) x [0, srcH) to prevent shimmering/aliasing or right/bottom clipping
            for (int dy = 0; dy < dstH; dy++)
            {
                int sy0 = Math.Min(srcH - 1, dy * scale);
                int sy1 = Math.Min(srcH, sy0 + scale);
                int dstRow = dy * dstW * 4;
                for (int dx = 0; dx < dstW; dx++)
                {
                    int sx0 = Math.Min(srcW - 1, dx * scale);
                    int sx1 = Math.Min(srcW, sx0 + scale);
                    int sumB = 0, sumG = 0, sumR = 0, count = 0;
                    for (int sy = sy0; sy < sy1; sy++)
                    {
                        int srcRow = sy * srcW * 4;
                        for (int sx = sx0; sx < sx1; sx++)
                        {
                            int idx = srcRow + sx * 4;
                            sumB += srcBgra[idx];
                            sumG += srcBgra[idx + 1];
                            sumR += srcBgra[idx + 2];
                            count++;
                        }
                    }
                    int dIdx = dstRow + dx * 4;
                    if (count > 0)
                    {
                        bufA[dIdx] = (byte)(sumB / count);
                        bufA[dIdx + 1] = (byte)(sumG / count);
                        bufA[dIdx + 2] = (byte)(sumR / count);
                    }
                    bufA[dIdx + 3] = 255;
                }
            }

            if (blurRadius >= 0.5)
            {
                // Scale radius to downsampled space and apply 3-pass separable box blur (Gaussian approximation)
                int r = Math.Clamp((int)Math.Round((blurRadius / scale) * 1.45), 1, 24);
                int r1 = Math.Max(1, r);
                int r2 = Math.Max(1, r);
                int r3 = Math.Max(1, (int)Math.Round(r * 0.85));

                BoxBlurHorizontal(bufA, bufB, dstW, dstH, r1);
                BoxBlurVertical(bufB, bufA, dstW, dstH, r1);
                BoxBlurHorizontal(bufA, bufB, dstW, dstH, r2);
                BoxBlurVertical(bufB, bufA, dstW, dstH, r2);
                BoxBlurHorizontal(bufA, bufB, dstW, dstH, r3);
                BoxBlurVertical(bufB, bufA, dstW, dstH, r3);
            }

            var bmp = BitmapSource.Create(
                dstW, dstH,
                96.0, 96.0,
                PixelFormats.Bgr32,
                null,
                bufA,
                dstW * 4);
            bmp.Freeze();
            return (bmp, metrics);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bufA);
            ArrayPool<byte>.Shared.Return(bufB);
        }
    }

    private static double MeasureRegionSharpnessFast(byte[] bgra, int w, int h, int x, int y, int rw, int rh, int step)
    {
        x = Math.Clamp(x, 0, Math.Max(0, w - 2));
        y = Math.Clamp(y, 0, Math.Max(0, h - 2));
        rw = Math.Clamp(rw, 2, w - x);
        rh = Math.Clamp(rh, 2, h - y);
        int s = Math.Max(1, step);

        double sum = 0;
        int count = 0;
        for (int row = y; row < y + rh - 1; row += s)
        {
            int rowOff = row * w * 4;
            int nextRowOff = (row + 1) * w * 4;
            for (int col = x; col < x + rw - 1; col += s)
            {
                int i0 = rowOff + col * 4;
                int ix = i0 + 4;
                int iy = nextRowOff + col * 4;
                double l0 = 0.299 * bgra[i0 + 2] + 0.587 * bgra[i0 + 1] + 0.114 * bgra[i0];
                double lx = 0.299 * bgra[ix + 2] + 0.587 * bgra[ix + 1] + 0.114 * bgra[ix];
                double ly = 0.299 * bgra[iy + 2] + 0.587 * bgra[iy + 1] + 0.114 * bgra[iy];
                sum += Math.Abs(l0 - lx) + Math.Abs(l0 - ly);
                count++;
            }
        }
        return count > 0 ? sum / count : 0.0;
    }

    private static void BoxBlurHorizontal(byte[] src, byte[] dst, int w, int h, int radius)
    {
        int kernel = radius * 2 + 1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w * 4;
            int sumB = 0, sumG = 0, sumR = 0;

            // Initialize sliding window with edge clamping
            for (int k = -radius; k <= radius; k++)
            {
                int sx = Math.Clamp(k, 0, w - 1);
                int idx = row + sx * 4;
                sumB += src[idx];
                sumG += src[idx + 1];
                sumR += src[idx + 2];
            }

            for (int x = 0; x < w; x++)
            {
                int dIdx = row + x * 4;
                dst[dIdx] = (byte)(sumB / kernel);
                dst[dIdx + 1] = (byte)(sumG / kernel);
                dst[dIdx + 2] = (byte)(sumR / kernel);
                dst[dIdx + 3] = 255;

                int removeX = Math.Clamp(x - radius, 0, w - 1);
                int addX = Math.Clamp(x + radius + 1, 0, w - 1);
                int rIdx = row + removeX * 4;
                int aIdx = row + addX * 4;
                sumB += src[aIdx] - src[rIdx];
                sumG += src[aIdx + 1] - src[rIdx + 1];
                sumR += src[aIdx + 2] - src[rIdx + 2];
            }
        }
    }

    private static void BoxBlurVertical(byte[] src, byte[] dst, int w, int h, int radius)
    {
        int kernel = radius * 2 + 1;
        int stride = w * 4;
        for (int x = 0; x < w; x++)
        {
            int col = x * 4;
            int sumB = 0, sumG = 0, sumR = 0;

            for (int k = -radius; k <= radius; k++)
            {
                int sy = Math.Clamp(k, 0, h - 1);
                int idx = sy * stride + col;
                sumB += src[idx];
                sumG += src[idx + 1];
                sumR += src[idx + 2];
            }

            for (int y = 0; y < h; y++)
            {
                int dIdx = y * stride + col;
                dst[dIdx] = (byte)(sumB / kernel);
                dst[dIdx + 1] = (byte)(sumG / kernel);
                dst[dIdx + 2] = (byte)(sumR / kernel);
                dst[dIdx + 3] = 255;

                int removeY = Math.Clamp(y - radius, 0, h - 1);
                int addY = Math.Clamp(y + radius + 1, 0, h - 1);
                int rIdx = removeY * stride + col;
                int aIdx = addY * stride + col;
                sumB += src[aIdx] - src[rIdx];
                sumG += src[aIdx + 1] - src[rIdx + 1];
                sumR += src[aIdx + 2] - src[rIdx + 2];
            }
        }
    }
}
