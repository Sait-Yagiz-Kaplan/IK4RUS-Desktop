using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace IK4RUS.Desktop.DesignSystem.Themes;

public sealed record ExtractedColorProfile(
    string CacheKey,
    Color DominantAccent,
    Color SecondaryAccent,
    Color DarkBackground,
    Color DarkSurface,
    Color PrimaryText,
    Color VisualizerColor,
    ThemePalette DerivedPalette);

/// <summary>
/// Off-UI-thread color extraction for Album Sync (from album artwork BitmapSource) and
/// Wallpaper Sync (from Windows desktop wallpaper file paths — strictly read-only, zero screen capture,
/// zero network). Includes bounded LRU cache (max 48 entries) and automatic WCAG readability correction.
/// </summary>
public sealed class ColorExtractionService
{
    public const int MaxCacheEntries = 48;

    private readonly object _cacheLock = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, ExtractedColorProfile Profile)>> _cacheMap = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Key, ExtractedColorProfile Profile)> _lru = new();

    public int CachedCount
    {
        get { lock (_cacheLock) return _cacheMap.Count; }
    }

    public void ClearCache()
    {
        lock (_cacheLock)
        {
            _cacheMap.Clear();
            _lru.Clear();
        }
    }

    /// <summary>
    /// Extracts a cohesive readable dark palette from album artwork off the UI thread.
    /// Caches results by artwork hash so the same cover is never analyzed twice.
    /// </summary>
    public async Task<ExtractedColorProfile?> ExtractFromBitmapAsync(
        BitmapSource? artwork,
        string? artworkHash,
        CancellationToken ct = default)
    {
        if (artwork is null || artwork.PixelWidth <= 0 || artwork.PixelHeight <= 0)
            return null;

        string key = !string.IsNullOrWhiteSpace(artworkHash)
            ? "art:" + artworkHash
            : $"art:{artwork.PixelWidth}x{artwork.PixelHeight}:{artwork.GetHashCode()}";

        if (TryGetCached(key, out var cached))
            return cached;

        // Snapshot small downsampled BGRA pixels synchronously if needed, then analyze strictly off UI thread
        byte[]? pixels;
        int width, height;
        try
        {
            (pixels, width, height) = CopyPixelsDownsampled(artwork, maxDim: 48);
        }
        catch
        {
            return null;
        }

        if (pixels is null || width <= 0 || height <= 0) return null;

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var profile = AnalyzePixelsToProfile(key, pixels, width, height);
            PutCache(key, profile);
            return profile;
        }, ct);
    }

    /// <summary>
    /// Extracts a cohesive dark theme palette from a Windows wallpaper file path off the UI thread.
    /// Never takes screenshots; reads the configured wallpaper file directly (read-only).
    /// </summary>
    public async Task<ExtractedColorProfile?> ExtractFromImageFileAsync(
        string? imagePath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            return null;

        DateTime mtime;
        try { mtime = File.GetLastWriteTimeUtc(imagePath); }
        catch { return null; }

        string key = $"wp:{imagePath.ToLowerInvariant()}:{mtime.Ticks}";
        if (TryGetCached(key, out var cached))
            return cached;

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var fs = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 64;
                bmp.StreamSource = fs;
                bmp.EndInit();
                bmp.Freeze();

                var (pixels, w, h) = CopyPixelsDownsampled(bmp, maxDim: 64);
                if (pixels is null || w <= 0 || h <= 0) return null;

                ct.ThrowIfCancellationRequested();
                var profile = AnalyzePixelsToProfile(key, pixels, w, h);
                PutCache(key, profile);
                return profile;
            }
            catch
            {
                return null;
            }
        }, ct);
    }

    /// <summary>
    /// Resolves the current Windows desktop wallpaper path for a specific monitor (multi-monitor aware
    /// via IDesktopWallpaper COM) with safe read-only Registry fallback. Zero screen capture.
    /// </summary>
    public static string? ResolveWindowsWallpaperPath(string? monitorDeviceName = null, int monitorIndex = 0)
    {
        // 1. Try Windows 8/10/11 IDesktopWallpaper COM for exact per-monitor wallpaper path
        string? comPath = TryGetMonitorWallpaperViaCom(monitorIndex);
        if (!string.IsNullOrWhiteSpace(comPath) && File.Exists(comPath))
            return comPath;

        // 2. Fallback: HKCU\Control Panel\Desktop\WallPaper (read-only)
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: false);
            string? regPath = key?.GetValue("WallPaper") as string;
            if (!string.IsNullOrWhiteSpace(regPath) && File.Exists(regPath))
                return regPath;
        }
        catch { }

        // 3. Fallback: Windows TranscodedWallpaper file in %APPDATA%\Microsoft\Windows\Themes
        try
        {
            string themesDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Windows", "Themes");
            string transcoded = Path.Combine(themesDir, "TranscodedWallpaper");
            if (File.Exists(transcoded)) return transcoded;
        }
        catch { }

        return null;
    }

    /// <summary>
    /// Pure pixel quantization + hue-bucket analysis producing a high-contrast, restrained dark palette.
    /// Automatically corrects overly bright, neon, or washed-out source colors so text stays >= 4.5:1.
    /// </summary>
    public static ExtractedColorProfile AnalyzePixelsToProfile(string cacheKey, byte[] bgraPixels, int width, int height)
    {
        const int HueBuckets = 24;
        var bucketWeight = new double[HueBuckets];
        var bucketR = new double[HueBuckets];
        var bucketG = new double[HueBuckets];
        var bucketB = new double[HueBuckets];

        double totalR = 0, totalG = 0, totalB = 0, totalWeight = 0;

        int stride = width * 4;
        for (int y = 0; y < height; y++)
        {
            int row = y * stride;
            for (int x = 0; x < width; x++)
            {
                int idx = row + x * 4;
                if (idx + 3 >= bgraPixels.Length) break;

                byte b = bgraPixels[idx];
                byte g = bgraPixels[idx + 1];
                byte r = bgraPixels[idx + 2];
                byte a = bgraPixels[idx + 3];
                if (a < 40) continue;

                var c = Color.FromRgb(r, g, b);
                var (h, s, l) = ThemeColorMath.RgbToHsl(c);

                totalR += r;
                totalG += g;
                totalB += b;
                totalWeight += 1.0;

                // Weight vivid, mid-luminance colors higher so dark/white borders don't wash out the accent
                if (l < 0.08 || l > 0.94) continue;
                double chromaWeight = (0.15 + s * 1.45) * (1.0 - Math.Abs(l - 0.52));
                if (chromaWeight <= 0.01) continue;

                int bucket = Math.Clamp((int)(h / (360.0 / HueBuckets)), 0, HueBuckets - 1);
                bucketWeight[bucket] += chromaWeight;
                bucketR[bucket] += r * chromaWeight;
                bucketG[bucket] += g * chromaWeight;
                bucketB[bucket] += b * chromaWeight;
            }
        }

        // Pick strongest dominant hue bucket
        int bestBucket = -1;
        double bestWeight = 0;
        for (int i = 0; i < HueBuckets; i++)
        {
            if (bucketWeight[i] > bestWeight)
            {
                bestWeight = bucketWeight[i];
                bestBucket = i;
            }
        }

        // Pick distinct secondary hue bucket (>= 3 buckets away for pleasing harmony)
        int secondBucket = -1;
        double secondWeight = 0;
        for (int i = 0; i < HueBuckets; i++)
        {
            if (bestBucket >= 0)
            {
                int dist = Math.Min(Math.Abs(i - bestBucket), HueBuckets - Math.Abs(i - bestBucket));
                if (dist < 3) continue;
            }
            if (bucketWeight[i] > secondWeight)
            {
                secondWeight = bucketWeight[i];
                secondBucket = i;
            }
        }

        Color rawPrimary;
        if (bestBucket >= 0 && bestWeight > 0)
        {
            rawPrimary = Color.FromRgb(
                (byte)Math.Clamp(bucketR[bestBucket] / bestWeight, 0, 255),
                (byte)Math.Clamp(bucketG[bestBucket] / bestWeight, 0, 255),
                (byte)Math.Clamp(bucketB[bestBucket] / bestWeight, 0, 255));
        }
        else if (totalWeight > 0)
        {
            rawPrimary = Color.FromRgb(
                (byte)Math.Clamp(totalR / totalWeight, 0, 255),
                (byte)Math.Clamp(totalG / totalWeight, 0, 255),
                (byte)Math.Clamp(totalB / totalWeight, 0, 255));
        }
        else
        {
            rawPrimary = Color.FromRgb(0xB5, 0xF5, 0xA2);
        }

        // Refine primary accent into premium, readable dark-UI luminance & controlled saturation
        var (pH, pS, pL) = ThemeColorMath.RgbToHsl(rawPrimary);
        double tunedS = pS < 0.10 ? pS : Math.Clamp(pS, 0.36, 0.78);
        double tunedL = Math.Clamp(pL, 0.62, 0.78); // Always readable on dark surfaces, never blown-out white
        Color dominantAccent = ThemeColorMath.HslToRgb(pH, tunedS, tunedL);

        Color secondaryAccent;
        if (secondBucket >= 0 && secondWeight > bestWeight * 0.22)
        {
            var rawSec = Color.FromRgb(
                (byte)Math.Clamp(bucketR[secondBucket] / secondWeight, 0, 255),
                (byte)Math.Clamp(bucketG[secondBucket] / secondWeight, 0, 255),
                (byte)Math.Clamp(bucketB[secondBucket] / secondWeight, 0, 255));
            var (sH, sS, _) = ThemeColorMath.RgbToHsl(rawSec);
            secondaryAccent = ThemeColorMath.HslToRgb(sH, Math.Clamp(sS, 0.30, 0.66), 0.56);
        }
        else
        {
            secondaryAccent = ThemeColorMath.HslToRgb((pH + 18.0) % 360.0, Math.Clamp(tunedS * 0.85, 0.22, 0.62), 0.55);
        }

        // Derive dark obsidian-tinted background & surface strictly anchored in low luminance (6%..12%)
        double tintSat = Math.Clamp(tunedS * 0.34, 0.04, 0.26);
        Color darkBg = ThemeColorMath.HslToRgb(pH, tintSat, 0.055);
        Color darkSurface = ThemeColorMath.HslToRgb(pH, tintSat * 1.15, 0.105);

        // Enforce WCAG contrast for accent & text
        dominantAccent = ThemeColorMath.EnsureMinimumContrast(dominantAccent, darkSurface, 4.5);
        Color visualizerColor = ThemeColorMath.HslToRgb(pH, Math.Clamp(tunedS * 1.08, 0.35, 0.86), 0.72);
        visualizerColor = ThemeColorMath.EnsureMinimumContrast(visualizerColor, darkSurface, 4.5);

        var palette = ThemeColorMath.BuildCohesivePalette(
            primaryHex: ThemeColorMath.ToHexRgb(dominantAccent),
            secondaryHex: ThemeColorMath.ToHexRgb(secondaryAccent),
            backgroundHex: ThemeColorMath.ToHexRgb(darkBg),
            surfaceHex: ThemeColorMath.ToHexRgb(darkSurface));
        palette.Visualizer = ThemeColorMath.ToHexRgb(visualizerColor);
        palette.Progress = ThemeColorMath.ToHexRgb(dominantAccent);

        var resolved = palette.Resolve();
        return new ExtractedColorProfile(
            CacheKey: cacheKey,
            DominantAccent: resolved.PrimaryAccent,
            SecondaryAccent: resolved.SecondaryAccent,
            DarkBackground: resolved.Background,
            DarkSurface: resolved.Surface,
            PrimaryText: resolved.PrimaryText,
            VisualizerColor: resolved.Visualizer,
            DerivedPalette: palette);
    }

    /// <summary>
    /// Strictly read-only Windows DWM accent color probe from HKCU (zero writes, zero admin, safe fallback).
    /// </summary>
    public static Color? TryReadWindowsAccentColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM", writable: false);
            if (key is null) return null;

            // AccentColor is stored as ABGR DWORD; ColorizationColor is stored as ARGB DWORD
            if (key.GetValue("AccentColor") is int abgr)
            {
                uint u = unchecked((uint)abgr);
                byte r = (byte)(u & 0xFF);
                byte g = (byte)((u >> 8) & 0xFF);
                byte b = (byte)((u >> 16) & 0xFF);
                return Color.FromRgb(r, g, b);
            }

            if (key.GetValue("ColorizationColor") is int argb)
            {
                uint u = unchecked((uint)argb);
                byte r = (byte)((u >> 16) & 0xFF);
                byte g = (byte)((u >> 8) & 0xFF);
                byte b = (byte)(u & 0xFF);
                return Color.FromRgb(r, g, b);
            }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Builds a WCAG-checked dark theme palette from any seed accent color (such as the user's Windows DWM accent).
    /// </summary>
    public static ThemePalette BuildPaletteFromAccentColor(Color rawAccent)
    {
        var (pH, pS, pL) = ThemeColorMath.RgbToHsl(rawAccent);
        double tunedS = pS < 0.10 ? pS : Math.Clamp(pS, 0.36, 0.78);
        double tunedL = Math.Clamp(pL, 0.62, 0.78);
        Color dominantAccent = ThemeColorMath.HslToRgb(pH, tunedS, tunedL);
        Color secondaryAccent = ThemeColorMath.HslToRgb((pH + 18.0) % 360.0, Math.Clamp(tunedS * 0.85, 0.22, 0.62), 0.55);

        double tintSat = Math.Clamp(tunedS * 0.30, 0.04, 0.24);
        Color darkBg = ThemeColorMath.HslToRgb(pH, tintSat, 0.055);
        Color darkSurface = ThemeColorMath.HslToRgb(pH, tintSat * 1.15, 0.105);

        dominantAccent = ThemeColorMath.EnsureMinimumContrast(dominantAccent, darkSurface, 4.5);
        Color visualizerColor = ThemeColorMath.EnsureMinimumContrast(
            ThemeColorMath.HslToRgb(pH, Math.Clamp(tunedS * 1.08, 0.35, 0.86), 0.72),
            darkSurface,
            4.5);

        var palette = ThemeColorMath.BuildCohesivePalette(
            primaryHex: ThemeColorMath.ToHexRgb(dominantAccent),
            secondaryHex: ThemeColorMath.ToHexRgb(secondaryAccent),
            backgroundHex: ThemeColorMath.ToHexRgb(darkBg),
            surfaceHex: ThemeColorMath.ToHexRgb(darkSurface));
        palette.Visualizer = ThemeColorMath.ToHexRgb(visualizerColor);
        palette.Progress = ThemeColorMath.ToHexRgb(dominantAccent);
        return palette;
    }

    private bool TryGetCached(string key, out ExtractedColorProfile profile)
    {
        lock (_cacheLock)
        {
            if (_cacheMap.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                profile = node.Value.Profile;
                return true;
            }
        }
        profile = null!;
        return false;
    }

    private void PutCache(string key, ExtractedColorProfile profile)
    {
        lock (_cacheLock)
        {
            if (_cacheMap.TryGetValue(key, out var existing))
            {
                _lru.Remove(existing);
                _cacheMap.Remove(key);
            }

            var node = new LinkedListNode<(string, ExtractedColorProfile)>((key, profile));
            _lru.AddFirst(node);
            _cacheMap[key] = node;

            while (_cacheMap.Count > MaxCacheEntries && _lru.Last is not null)
            {
                var victim = _lru.Last;
                _lru.RemoveLast();
                _cacheMap.Remove(victim.Value.Key);
            }
        }
    }

    private static (byte[]? Pixels, int Width, int Height) CopyPixelsDownsampled(BitmapSource src, int maxDim)
    {
        BitmapSource source = src;
        if (src.PixelWidth > maxDim || src.PixelHeight > maxDim)
        {
            double scale = Math.Min(maxDim / (double)src.PixelWidth, maxDim / (double)src.PixelHeight);
            var scaled = new TransformedBitmap(src, new ScaleTransform(scale, scale));
            scaled.Freeze();
            source = scaled;
        }

        if (source.Format != PixelFormats.Bgra32 && source.Format != PixelFormats.Pbgra32)
        {
            var conv = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            conv.Freeze();
            source = conv;
        }

        int w = source.PixelWidth;
        int h = source.PixelHeight;
        if (w <= 0 || h <= 0) return (null, 0, 0);

        byte[] buf = new byte[w * h * 4];
        source.CopyPixels(buf, w * 4, 0);
        return (buf, w, h);
    }

    // --- Read-only COM IDesktopWallpaper interop for multi-monitor Windows 11 wallpapers ---
    private static readonly Guid ClsidDesktopWallpaper = new("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD");
    private static readonly Guid IidDesktopWallpaper = new("B92B56A9-8B55-4E14-9A89-0199BBB6F93B");

    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID);
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint monitorIndex);
        uint GetMonitorDevicePathCount();
    }

    private static string? TryGetMonitorWallpaperViaCom(int preferredMonitorIndex)
    {
        object? comObj = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidDesktopWallpaper, throwOnError: false);
            if (type is null) return null;
            comObj = Activator.CreateInstance(type);
            if (comObj is not IDesktopWallpaper wp) return null;

            uint count = wp.GetMonitorDevicePathCount();
            if (count > 0)
            {
                uint idx = (uint)Math.Clamp(preferredMonitorIndex, 0, (int)count - 1);
                string monId = wp.GetMonitorDevicePathAt(idx);
                string path = wp.GetWallpaper(monId);
                if (!string.IsNullOrWhiteSpace(path)) return path;
            }

            return wp.GetWallpaper(null);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (comObj is not null)
            {
                try { Marshal.FinalReleaseComObject(comObj); } catch { }
            }
        }
    }
}
