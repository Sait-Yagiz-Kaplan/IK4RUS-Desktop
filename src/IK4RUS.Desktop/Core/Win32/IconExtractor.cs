using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IK4RUS.Desktop.Core.Win32;

/// <summary>
/// High-resolution, asynchronous, bounded-LRU Windows Shell icon extractor.
/// Resolves .lnk IconLocation + TargetPath first, uses documented COM IShellItemImageFactory::GetImage
/// and ExtractIconEx for razor-sharp 64-96px icons, and rejects generic white blank document sheets
/// so the UI always displays either a genuine high-res app icon or a clean smoked monochrome fallback.
/// </summary>
public static class IconExtractor
{
    public const int MaxCacheEntries = 96;

    private readonly record struct CacheKey(string Path, int Size);

    private sealed class LruNode
    {
        public required CacheKey Key { get; init; }
        public ImageSource? Value { get; set; }
    }

    private sealed class ExtractionRequest
    {
        public required CacheKey Key { get; init; }
        public required TaskCompletionSource<ImageSource?> Tcs { get; init; }
        public CancellationToken CancellationToken { get; init; }
    }

    private static readonly object CacheLock = new();
    private static readonly Dictionary<CacheKey, LinkedListNode<LruNode>> CacheMap = new();
    private static readonly LinkedList<LruNode> CacheOrder = new();

    private static readonly BlockingCollection<ExtractionRequest> WorkerQueue = new(boundedCapacity: 256);
    private static readonly Thread StaWorkerThread;

    static IconExtractor()
    {
        StaWorkerThread = new Thread(WorkerLoop)
        {
            Name = "IK4RUS.IconExtractor.STA",
            IsBackground = true
        };
        StaWorkerThread.SetApartmentState(ApartmentState.STA);
        StaWorkerThread.Start();
    }

    public static int CachedCount
    {
        get
        {
            lock (CacheLock) return CacheMap.Count;
        }
    }

    public static void ClearCache()
    {
        lock (CacheLock)
        {
            CacheMap.Clear();
            CacheOrder.Clear();
        }
    }

    public static bool TryGetCached(string? filePath, int pixelSize, out ImageSource? icon)
    {
        icon = null;
        if (string.IsNullOrWhiteSpace(filePath)) return true;

        var key = new CacheKey(filePath.ToLowerInvariant(), pixelSize);
        lock (CacheLock)
        {
            if (CacheMap.TryGetValue(key, out var node))
            {
                CacheOrder.Remove(node);
                CacheOrder.AddFirst(node);
                icon = node.Value.Value;
                return true;
            }
        }
        return false;
    }

    public static Task<ImageSource?> GetIconAsync(string? filePath, int pixelSize = 64, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return Task.FromResult<ImageSource?>(null);

        if (TryGetCached(filePath, pixelSize, out var cached))
            return Task.FromResult(cached);

        if (ct.IsCancellationRequested)
            return Task.FromCanceled<ImageSource?>(ct);

        var key = new CacheKey(filePath.ToLowerInvariant(), pixelSize);
        var tcs = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var req = new ExtractionRequest { Key = key, Tcs = tcs, CancellationToken = ct };

        if (!WorkerQueue.TryAdd(req))
            return Task.FromResult<ImageSource?>(null);

        return tcs.Task;
    }

    public static ImageSource? GetIcon(string? filePath, int pixelSize = 64)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        if (TryGetCached(filePath, pixelSize, out var cached)) return cached;

        try
        {
            return GetIconAsync(filePath, pixelSize).GetAwaiter().GetResult();
        }
        catch
        {
            return null;
        }
    }

    private static void WorkerLoop()
    {
        foreach (var req in WorkerQueue.GetConsumingEnumerable())
        {
            if (req.CancellationToken.IsCancellationRequested)
            {
                req.Tcs.TrySetCanceled(req.CancellationToken);
                continue;
            }

            if (TryGetCached(req.Key.Path, req.Key.Size, out var alreadyCached))
            {
                req.Tcs.TrySetResult(alreadyCached);
                continue;
            }

            ImageSource? extracted = null;
            try
            {
                extracted = ExtractIconOnSta(req.Key.Path, req.Key.Size);
            }
            catch
            {
                extracted = null;
            }

            PutCache(req.Key, extracted);
            req.Tcs.TrySetResult(extracted);
        }
    }

    private static void PutCache(CacheKey key, ImageSource? value)
    {
        lock (CacheLock)
        {
            if (CacheMap.TryGetValue(key, out var existing))
            {
                existing.Value.Value = value;
                CacheOrder.Remove(existing);
                CacheOrder.AddFirst(existing);
                return;
            }

            var node = new LinkedListNode<LruNode>(new LruNode { Key = key, Value = value });
            CacheOrder.AddFirst(node);
            CacheMap[key] = node;

            while (CacheMap.Count > MaxCacheEntries && CacheOrder.Last is { } oldest)
            {
                CacheMap.Remove(oldest.Value.Key);
                CacheOrder.RemoveLast();
            }
        }
    }

    private static ImageSource? ExtractIconOnSta(string rawPath, int pixelSize)
    {
        // 1. If shortcut (.lnk), prefer explicit IconLocation or resolved TargetPath first
        if (rawPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var resolved = ShortcutResolver.Resolve(rawPath);
            if (resolved is not null)
            {
                // 1a. Explicit icon location (.ico / .exe / .dll with index)
                if (!string.IsNullOrWhiteSpace(resolved.IconLocation) && File.Exists(resolved.IconLocation))
                {
                    if (resolved.IconIndex != 0)
                    {
                        var indexed = TryExtractByIndex(resolved.IconLocation, resolved.IconIndex, pixelSize);
                        if (indexed is not null && !IsGenericWhiteDocumentSheet(indexed)) return indexed;
                    }

                    var fromIconLoc = TryExtractViaShellItemImageFactory(resolved.IconLocation, pixelSize);
                    if (fromIconLoc is not null && !IsGenericWhiteDocumentSheet(fromIconLoc)) return fromIconLoc;
                }

                // 1b. Resolved target executable
                if (!string.IsNullOrWhiteSpace(resolved.TargetPath) && File.Exists(resolved.TargetPath))
                {
                    var fromTarget = TryExtractViaShellItemImageFactory(resolved.TargetPath, pixelSize);
                    if (fromTarget is not null && !IsGenericWhiteDocumentSheet(fromTarget)) return fromTarget;

                    var fromAssoc = TryExtractAssociated(resolved.TargetPath, pixelSize);
                    if (fromAssoc is not null && !IsGenericWhiteDocumentSheet(fromAssoc)) return fromAssoc;
                }
            }

            // 1c. Shell item directly on .lnk (handles UWP / Windows Store / virtual shell targets)
            if (File.Exists(rawPath))
            {
                var fromLnk = TryExtractViaShellItemImageFactory(rawPath, pixelSize);
                if (fromLnk is not null && !IsGenericWhiteDocumentSheet(fromLnk)) return fromLnk;
            }

            return null;
        }

        // 2. Direct file / folder path
        if (!File.Exists(rawPath) && !Directory.Exists(rawPath))
            return null;

        var directImg = TryExtractViaShellItemImageFactory(rawPath, pixelSize);
        if (directImg is not null && !IsGenericWhiteDocumentSheet(directImg))
            return directImg;

        string ext = Path.GetExtension(rawPath).ToLowerInvariant();
        if (ext is ".exe" or ".ico" or ".cpl" or ".msc")
        {
            var assoc = TryExtractAssociated(rawPath, pixelSize);
            if (assoc is not null && !IsGenericWhiteDocumentSheet(assoc))
                return assoc;
        }

        return null;
    }

    private static BitmapSource? TryExtractByIndex(string filePath, int iconIndex, int pixelSize)
    {
        IntPtr[] large = new IntPtr[1];
        try
        {
            uint count = ExtractIconEx(filePath, iconIndex, large, null, 1);
            if (count == 0 || large[0] == IntPtr.Zero) return null;

            var bmp = Imaging.CreateBitmapSourceFromHIcon(
                large[0],
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(pixelSize, pixelSize));
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (large[0] != IntPtr.Zero) NativeMethods.DestroyIcon(large[0]);
        }
    }

    private static BitmapSource? TryExtractAssociated(string filePath, int pixelSize)
    {
        try
        {
            using Icon? icon = Icon.ExtractAssociatedIcon(filePath);
            if (icon is null || icon.Handle == IntPtr.Zero) return null;

            var bmp = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(pixelSize, pixelSize));
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource? TryExtractViaShellItemImageFactory(string path, int pixelSize)
    {
        IShellItemImageFactory? factory = null;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory);
            if (hr != 0 || factory is null) return null;

            var size = new SIZE { cx = pixelSize, cy = pixelSize };
            // SIIGBF_ICONONLY (0x04) | SIIGBF_BIGGERSIZEOK (0x01)
            hr = factory.GetImage(size, 0x04 | 0x01, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
            {
                hr = factory.GetImage(size, 0x01, out hBitmap);
                if (hr != 0 || hBitmap == IntPtr.Zero) return null;
            }

            var bmp = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(pixelSize, pixelSize));
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) NativeMethods.DeleteObject(hBitmap);
            if (factory is not null && Marshal.IsComObject(factory))
                Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>
    /// Detects Windows' generic monochrome white blank-document icon (returned when a .lnk target is missing
    /// or inaccessible) so IK4RUS never shows blinding blank paper rectangles in dark mode.
    /// </summary>
    private static bool IsGenericWhiteDocumentSheet(BitmapSource bmp)
    {
        try
        {
            int w = bmp.PixelWidth;
            int h = bmp.PixelHeight;
            if (w <= 0 || h <= 0) return true;

            var formatted = bmp.Format == PixelFormats.Bgra32
                ? bmp
                : new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);

            int stride = w * 4;
            byte[] pixels = new byte[stride * h];
            formatted.CopyPixels(pixels, stride, 0);

            int opaque = 0;
            int nearWhiteGray = 0;
            int colorful = 0;

            for (int y = 0; y < h; y += 2)
            {
                int row = y * stride;
                for (int x = 0; x < w; x += 2)
                {
                    int idx = row + x * 4;
                    byte b = pixels[idx];
                    byte g = pixels[idx + 1];
                    byte r = pixels[idx + 2];
                    byte a = pixels[idx + 3];
                    if (a < 180) continue;

                    opaque++;
                    int max = Math.Max(r, Math.Max(g, b));
                    int min = Math.Min(r, Math.Min(g, b));
                    int sat = max - min;

                    if (sat > 18) colorful++;
                    if (min >= 232 && sat <= 12) nearWhiteGray++;
                }
            }

            if (opaque == 0) return true;
            double whiteRatio = (double)nearWhiteGray / opaque;
            double colorRatio = (double)colorful / opaque;
            // Windows blank document sheet is ~82%+ flat near-white with ~0% chroma
            return whiteRatio > 0.78 && colorRatio < 0.02;
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        out IShellItemImageFactory? ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(
        string lpszFile,
        int nIconIndex,
        IntPtr[]? phiconLarge,
        IntPtr[]? phiconSmall,
        uint nIcons);
}
