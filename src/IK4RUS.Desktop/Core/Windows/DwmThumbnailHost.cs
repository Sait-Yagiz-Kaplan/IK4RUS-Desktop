using System.Runtime.InteropServices;

namespace IK4RUS.Desktop.Core.Windows;

public readonly record struct DwmPixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

public readonly record struct DwmPixelSize(int Width, int Height)
{
    public bool IsValid => Width > 0 && Height > 0;
}

public interface IDwmThumbnailBackend
{
    bool IsSupported { get; }
    bool TryRegister(IntPtr destinationHwnd, IntPtr sourceHwnd, out IntPtr thumbnailHandle, out int hResult);
    bool TryUnregister(IntPtr thumbnailHandle);
    bool TryQuerySourceSize(IntPtr thumbnailHandle, out DwmPixelSize sourceSize);
    bool TryUpdateProperties(
        IntPtr thumbnailHandle,
        DwmPixelRect destinationRect,
        DwmPixelRect? sourceCropRect,
        byte opacity,
        bool visible,
        bool sourceClientAreaOnly);
}

/// <summary>
/// Documented native Windows DWM Live Thumbnail API wrapper (`dwmapi.dll`):
/// DwmRegisterThumbnail, DwmUnregisterThumbnail, DwmQueryThumbnailSourceSize, DwmUpdateThumbnailProperties.
/// Used by App Switcher 2.0, IK4RUS Dock hover previews, and Universal PiP safe thumbnail mode.
/// </summary>
public sealed class Win32DwmThumbnailBackend : IDwmThumbnailBackend
{
    private const uint DWM_TNP_RECTDESTINATION = 0x00000001;
    private const uint DWM_TNP_RECTSOURCE = 0x00000002;
    private const uint DWM_TNP_OPACITY = 0x00000004;
    private const uint DWM_TNP_VISIBLE = 0x00000008;
    private const uint DWM_TNP_SOURCECLIENTAREAONLY = 0x00000010;

    [StructLayout(LayoutKind.Sequential)]
    private struct PSIZE
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint dwFlags;
        public RECT rcDestination;
        public RECT rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fSourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmRegisterThumbnail(IntPtr hwndDestination, IntPtr hwndSource, out IntPtr phThumbnailId);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUnregisterThumbnail(IntPtr hThumbnailId);

    [DllImport("dwmapi.dll")]
    private static extern int DwmQueryThumbnailSourceSize(IntPtr hThumbnailId, out PSIZE pSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUpdateThumbnailProperties(IntPtr hThumbnailId, ref DWM_THUMBNAIL_PROPERTIES ptnProperties);

    [DllImport("dwmapi.dll")]
    private static extern int DwmIsCompositionEnabled(out bool pfEnabled);

    public bool IsSupported
    {
        get
        {
            try { return DwmIsCompositionEnabled(out bool enabled) == 0 && enabled; }
            catch { return false; }
        }
    }

    public bool TryRegister(IntPtr destinationHwnd, IntPtr sourceHwnd, out IntPtr thumbnailHandle, out int hResult)
    {
        thumbnailHandle = IntPtr.Zero;
        if (destinationHwnd == IntPtr.Zero || sourceHwnd == IntPtr.Zero || destinationHwnd == sourceHwnd)
        {
            hResult = unchecked((int)0x80070057); // E_INVALIDARG
            return false;
        }
        try
        {
            hResult = DwmRegisterThumbnail(destinationHwnd, sourceHwnd, out thumbnailHandle);
            return hResult == 0 && thumbnailHandle != IntPtr.Zero;
        }
        catch
        {
            hResult = -1;
            thumbnailHandle = IntPtr.Zero;
            return false;
        }
    }

    public bool TryUnregister(IntPtr thumbnailHandle)
    {
        if (thumbnailHandle == IntPtr.Zero) return true;
        try { return DwmUnregisterThumbnail(thumbnailHandle) == 0; }
        catch { return false; }
    }

    public bool TryQuerySourceSize(IntPtr thumbnailHandle, out DwmPixelSize sourceSize)
    {
        sourceSize = default;
        if (thumbnailHandle == IntPtr.Zero) return false;
        try
        {
            if (DwmQueryThumbnailSourceSize(thumbnailHandle, out var sz) == 0 && sz.x > 0 && sz.y > 0)
            {
                sourceSize = new DwmPixelSize(sz.x, sz.y);
                return true;
            }
            return false;
        }
        catch { return false; }
    }

    public bool TryUpdateProperties(
        IntPtr thumbnailHandle,
        DwmPixelRect destinationRect,
        DwmPixelRect? sourceCropRect,
        byte opacity,
        bool visible,
        bool sourceClientAreaOnly)
    {
        if (thumbnailHandle == IntPtr.Zero) return false;

        var props = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_OPACITY | DWM_TNP_VISIBLE | DWM_TNP_SOURCECLIENTAREAONLY,
            rcDestination = new RECT
            {
                left = destinationRect.Left,
                top = destinationRect.Top,
                right = destinationRect.Right,
                bottom = destinationRect.Bottom
            },
            opacity = opacity,
            fVisible = visible,
            fSourceClientAreaOnly = sourceClientAreaOnly
        };

        if (sourceCropRect.HasValue && !sourceCropRect.Value.IsEmpty)
        {
            props.dwFlags |= DWM_TNP_RECTSOURCE;
            props.rcSource = new RECT
            {
                left = sourceCropRect.Value.Left,
                top = sourceCropRect.Value.Top,
                right = sourceCropRect.Value.Right,
                bottom = sourceCropRect.Value.Bottom
            };
        }

        try { return DwmUpdateThumbnailProperties(thumbnailHandle, ref props) == 0; }
        catch { return false; }
    }
}

/// <summary>
/// Deterministic lifecycle owner for a single DWM live thumbnail binding.
/// Computes aspect-preserving destination rectangles, supports optional crop rectangles,
/// and guarantees cleanup on rebind or disposal.
/// </summary>
public sealed class DwmThumbnailSession : IDisposable
{
    private readonly IDwmThumbnailBackend _backend;
    private IntPtr _thumbHandle;
    private IntPtr _destHwnd;
    private IntPtr _sourceHwnd;
    private bool _disposed;

    public bool IsActive => _thumbHandle != IntPtr.Zero && !_disposed;
    public IntPtr SourceHwnd => _sourceHwnd;
    public IntPtr DestinationHwnd => _destHwnd;
    public IntPtr ThumbnailHandle => _thumbHandle;
    public int LastHResult { get; private set; }
    public DwmPixelSize LastSourceSize { get; private set; }
    public DwmPixelRect LastDestinationRect { get; private set; }
    public DwmPixelRect? LastSourceCropRect { get; private set; }

    public DwmThumbnailSession(IDwmThumbnailBackend? backend = null)
    {
        _backend = backend ?? new Win32DwmThumbnailBackend();
    }

    public bool Bind(IntPtr destinationHwnd, IntPtr sourceHwnd)
    {
        if (_disposed) return false;
        if (_thumbHandle != IntPtr.Zero && _destHwnd == destinationHwnd && _sourceHwnd == sourceHwnd)
            return true;

        Unbind();

        if (!_backend.IsSupported)
        {
            LastHResult = unchecked((int)0x80263001); // DWM_E_COMPOSITIONDISABLED
            return false;
        }

        bool ok = _backend.TryRegister(destinationHwnd, sourceHwnd, out var handle, out int hr);
        LastHResult = hr;
        if (!ok) return false;

        _thumbHandle = handle;
        _destHwnd = destinationHwnd;
        _sourceHwnd = sourceHwnd;
        _backend.TryQuerySourceSize(_thumbHandle, out var sz);
        LastSourceSize = sz;
        return true;
    }

    public bool Update(
        DwmPixelRect destinationBounds,
        DwmPixelRect? sourceCrop = null,
        byte opacity = 255,
        bool visible = true,
        bool preserveAspectRatio = true,
        bool sourceClientAreaOnly = false)
    {
        if (!IsActive) return false;
        if (_backend.TryQuerySourceSize(_thumbHandle, out var sz) && sz.IsValid)
            LastSourceSize = sz;

        DwmPixelRect? clampedCrop = ClampCrop(sourceCrop, LastSourceSize);
        var srcDims = clampedCrop.HasValue
            ? new DwmPixelSize(clampedCrop.Value.Width, clampedCrop.Value.Height)
            : LastSourceSize;

        var dest = preserveAspectRatio && srcDims.IsValid && !destinationBounds.IsEmpty
            ? FitAspectRect(destinationBounds, srcDims)
            : destinationBounds;

        LastDestinationRect = dest;
        LastSourceCropRect = clampedCrop;
        return _backend.TryUpdateProperties(_thumbHandle, dest, clampedCrop, opacity, visible, sourceClientAreaOnly);
    }

    public static DwmPixelRect? ClampCrop(DwmPixelRect? crop, DwmPixelSize sourceSize)
    {
        if (!crop.HasValue || crop.Value.IsEmpty) return null;
        var c = crop.Value;
        int l = Math.Max(0, c.Left);
        int t = Math.Max(0, c.Top);
        int r = sourceSize.IsValid ? Math.Min(sourceSize.Width, Math.Max(l + 16, c.Right)) : c.Right;
        int b = sourceSize.IsValid ? Math.Min(sourceSize.Height, Math.Max(t + 16, c.Bottom)) : c.Bottom;
        if (r - l < 16 || b - t < 16) return null;
        return new DwmPixelRect(l, t, r, b);
    }

    public static DwmPixelRect FitAspectRect(DwmPixelRect container, DwmPixelSize content)
    {
        if (container.IsEmpty || !content.IsValid) return container;
        double scaleX = (double)container.Width / content.Width;
        double scaleY = (double)container.Height / content.Height;
        double scale = Math.Min(scaleX, scaleY);
        int fitW = Math.Max(1, (int)Math.Round(content.Width * scale));
        int fitH = Math.Max(1, (int)Math.Round(content.Height * scale));
        int offsetX = container.Left + (container.Width - fitW) / 2;
        int offsetY = container.Top + (container.Height - fitH) / 2;
        return new DwmPixelRect(offsetX, offsetY, offsetX + fitW, offsetY + fitH);
    }

    public void Unbind()
    {
        if (_thumbHandle != IntPtr.Zero)
        {
            _backend.TryUnregister(_thumbHandle);
            _thumbHandle = IntPtr.Zero;
        }
        _sourceHwnd = IntPtr.Zero;
        _destHwnd = IntPtr.Zero;
        LastSourceCropRect = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unbind();
    }
}
