using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Core.Windows;

namespace IK4RUS.Desktop.Core.Capture;

public interface IScreenCaptureBackend
{
    bool IsWindowProtected(IntPtr hwnd);
    CaptureResult CaptureRect(CapturePixelRect rect, CaptureMode mode, bool includeCursor);
    CaptureResult CaptureWindow(IntPtr hwnd, bool includeCursor);
}

/// <summary>
/// Explicit user-triggered Win32/DWM safe screen capture backend.
/// - ZERO silent or background capture: runs ONLY when user triggers a capture action.
/// - Strictly checks GetWindowDisplayAffinity (WDA_MONITOR / WDA_EXCLUDEFROMCAPTURE) and refuses DRM/protected windows.
/// - Uses PrintWindow(PW_RENDERFULLCONTENT) for single-window capture and standard GDI BitBlt for monitor/region.
/// </summary>
public sealed class Win32SafeCaptureBackend : IScreenCaptureBackend
{
    private const uint WDA_NONE = 0x00000000;
    private const uint PW_RENDERFULLCONTENT = 0x00000002;
    private const uint CURSOR_SHOWING = 0x00000001;
    private const uint DI_NORMAL = 0x0003;

    public bool IsWindowProtected(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return false;
        try
        {
            if (GetWindowDisplayAffinity(hwnd, out uint affinity))
                return affinity != WDA_NONE;
            // Fail closed: if display affinity cannot be queried on a live window (e.g. elevated/PPL/UIPI),
            // treat as protected rather than silently permitting capture.
            return true;
        }
        catch
        {
            return true;
        }
    }

    public CaptureResult CaptureRect(CapturePixelRect rect, CaptureMode mode, bool includeCursor)
    {
        if (!rect.IsValid)
            return new CaptureResult(false, null, rect, mode, false, "Invalid capture region dimensions.");

        var prot = Ambient.Win32DesktopAmbientSampler.CheckRectForProtectedWindows(
            rect.X, rect.Y, rect.X + rect.Width, rect.Y + rect.Height);
        if (prot.ShouldBlockCapture)
            return new CaptureResult(false, null, rect, mode, true,
                $"Capture blocked by protected-content fail-closed guard ({prot.Reason}).");

        IntPtr hdcScreen = IntPtr.Zero;
        IntPtr hdcMem = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr hOld = IntPtr.Zero;
        try
        {
            hdcScreen = NativeMethods.GetDC(IntPtr.Zero);
            if (hdcScreen == IntPtr.Zero)
                return new CaptureResult(false, null, rect, mode, false, "Unable to acquire display DC.");

            hdcMem = NativeMethods.CreateCompatibleDC(hdcScreen);
            hBitmap = NativeMethods.CreateCompatibleBitmap(hdcScreen, rect.Width, rect.Height);
            if (hdcMem == IntPtr.Zero || hBitmap == IntPtr.Zero)
                return new CaptureResult(false, null, rect, mode, false, "Unable to allocate capture surface.");

            hOld = NativeMethods.SelectObject(hdcMem, hBitmap);
            if (!NativeMethods.BitBlt(hdcMem, 0, 0, rect.Width, rect.Height, hdcScreen, rect.X, rect.Y, NativeMethods.SRCCOPY))
                return new CaptureResult(false, null, rect, mode, false, $"BitBlt failed (Win32={Marshal.GetLastWin32Error()}).");

            if (includeCursor)
                DrawCursorOntoDc(hdcMem, rect.X, rect.Y);

            BitmapSource bmp = ExtractBitmapSource(hdcMem, hBitmap, rect.Width, rect.Height);
            return new CaptureResult(true, bmp, rect, mode, false, $"Captured {rect.Width}×{rect.Height} px.");
        }
        catch (Exception ex)
        {
            return new CaptureResult(false, null, rect, mode, false, $"Capture error: {ex.Message}");
        }
        finally
        {
            if (hdcMem != IntPtr.Zero && hOld != IntPtr.Zero) NativeMethods.SelectObject(hdcMem, hOld);
            if (hBitmap != IntPtr.Zero) NativeMethods.DeleteObject(hBitmap);
            if (hdcMem != IntPtr.Zero) NativeMethods.DeleteDC(hdcMem);
            if (hdcScreen != IntPtr.Zero) NativeMethods.ReleaseDC(IntPtr.Zero, hdcScreen);
        }
    }

    public CaptureResult CaptureWindow(IntPtr hwnd, bool includeCursor)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return new CaptureResult(false, null, new CapturePixelRect(0, 0, 0, 0), CaptureMode.Window, false, "Target window is no longer valid.");

        if (IsWindowProtected(hwnd))
            return new CaptureResult(false, null, new CapturePixelRect(0, 0, 0, 0), CaptureMode.Window, true,
                "Target window is marked DRM/protected (WDA) and cannot be captured.");

        NativeMethods.RECT rc;
        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out rc, Marshal.SizeOf<NativeMethods.RECT>()) != 0)
        {
            if (!NativeMethods.GetWindowRect(hwnd, out rc))
                return new CaptureResult(false, null, new CapturePixelRect(0, 0, 0, 0), CaptureMode.Window, false, "Unable to read target window bounds.");
        }

        int w = Math.Max(0, rc.Width);
        int h = Math.Max(0, rc.Height);
        var rect = new CapturePixelRect(rc.Left, rc.Top, w, h);
        if (!rect.IsValid)
            return new CaptureResult(false, null, rect, CaptureMode.Window, false, "Target window is minimized or zero-sized.");

        IntPtr hdcScreen = IntPtr.Zero;
        IntPtr hdcMem = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr hOld = IntPtr.Zero;
        try
        {
            hdcScreen = NativeMethods.GetDC(IntPtr.Zero);
            hdcMem = NativeMethods.CreateCompatibleDC(hdcScreen);
            hBitmap = NativeMethods.CreateCompatibleBitmap(hdcScreen, w, h);
            hOld = NativeMethods.SelectObject(hdcMem, hBitmap);

            bool ok = PrintWindow(hwnd, hdcMem, PW_RENDERFULLCONTENT);
            if (!ok)
            {
                ok = NativeMethods.BitBlt(hdcMem, 0, 0, w, h, hdcScreen, rc.Left, rc.Top, NativeMethods.SRCCOPY);
            }
            if (!ok)
                return new CaptureResult(false, null, rect, CaptureMode.Window, false, "Unable to render target window.");

            if (includeCursor)
                DrawCursorOntoDc(hdcMem, rc.Left, rc.Top);

            BitmapSource bmp = ExtractBitmapSource(hdcMem, hBitmap, w, h);
            return new CaptureResult(true, bmp, rect, CaptureMode.Window, false, $"Captured window ({w}×{h} px).");
        }
        catch (Exception ex)
        {
            return new CaptureResult(false, null, rect, CaptureMode.Window, false, $"Window capture error: {ex.Message}");
        }
        finally
        {
            if (hdcMem != IntPtr.Zero && hOld != IntPtr.Zero) NativeMethods.SelectObject(hdcMem, hOld);
            if (hBitmap != IntPtr.Zero) NativeMethods.DeleteObject(hBitmap);
            if (hdcMem != IntPtr.Zero) NativeMethods.DeleteDC(hdcMem);
            if (hdcScreen != IntPtr.Zero) NativeMethods.ReleaseDC(IntPtr.Zero, hdcScreen);
        }
    }

    private static BitmapSource ExtractBitmapSource(IntPtr hdcMem, IntPtr hBitmap, int width, int height)
    {
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        var bmi = new NativeMethods.BITMAPINFO
        {
            bmiHeader = new NativeMethods.BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height, // top-down BGRA
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            }
        };
        NativeMethods.GetDIBits(hdcMem, hBitmap, 0, (uint)height, pixels, ref bmi, NativeMethods.DIB_RGB_COLORS);
        // Ensure opaque alpha channel (GDI BitBlt leaves alpha 0 on some surfaces)
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;

        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bmp.Freeze();
        return bmp;
    }

    private static void DrawCursorOntoDc(IntPtr hdcMem, int originX, int originY)
    {
        try
        {
            var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
            if (!GetCursorInfo(ref ci) || (ci.flags & CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero)
                return;

            IntPtr hIcon = CopyIcon(ci.hCursor);
            if (hIcon == IntPtr.Zero) return;
            try
            {
                int hotX = 0, hotY = 0;
                if (GetIconInfo(hIcon, out ICONINFO ii))
                {
                    hotX = ii.xHotspot;
                    hotY = ii.yHotspot;
                    if (ii.hbmColor != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmColor);
                    if (ii.hbmMask != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmMask);
                }
                DrawIconEx(hdcMem, ci.ptScreenPos.X - originX - hotX, ci.ptScreenPos.Y - originY - hotY, hIcon, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
            }
            finally
            {
                NativeMethods.DestroyIcon(hIcon);
            }
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hCursor;
        public NativeMethods.POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(IntPtr hWnd, out uint pdwAffinity);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO pci);
    [DllImport("user32.dll")] private static extern IntPtr CopyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);
}

/// <summary>
/// Centralized explicit user-triggered Screen Capture service on Ik4rusServiceHub.
/// Never captures silently or on background timers; tracks LastRegion for Repeat-Last-Region workflow.
/// </summary>
public sealed class ScreenCaptureService : IIk4rusService
{
    private readonly MonitorService _monitorService;
    private readonly IScreenCaptureBackend _backend;
    private readonly WindowTrackerService? _windowTracker;
    private CapturePixelRect? _lastRegion;
    private int _captureCount;
    private bool _paused;
    private bool _disposed;
    private DateTime? _lastActivityUtc;

    public string ServiceId => "screen-capture";
    public ServiceLifecycleState State => _disposed
        ? ServiceLifecycleState.Disposed
        : _paused ? ServiceLifecycleState.Paused : ServiceLifecycleState.Running;
    public int ActiveSubscriberCount => CaptureCompleted?.GetInvocationList().Length ?? 0;
    public long FaultCount => 0;
    public string? LastError => null;
    public bool IsRunning => !_disposed && !_paused;
    public CapturePixelRect? LastRegion => _lastRegion;
    public int TotalCaptureCount => _captureCount;

    public void Start() => _paused = false;
    public void Stop() => _paused = true;
    public void Pause() => _paused = true;
    public void Resume() => _paused = false;

    public event Action<CaptureResult>? CaptureCompleted;

    public ScreenCaptureService(
        MonitorService monitorService,
        IScreenCaptureBackend? backend = null,
        WindowTrackerService? windowTracker = null)
    {
        _monitorService = monitorService;
        _backend = backend ?? new Win32SafeCaptureBackend();
        _windowTracker = windowTracker;
    }

    public async Task<CaptureResult> CaptureAsync(CaptureRequest request, CancellationToken ct = default)
    {
        if (_disposed)
            return new CaptureResult(false, null, new CapturePixelRect(0, 0, 0, 0), request.Mode, false, "Capture service disposed.");

        int delaySec = Math.Clamp(request.DelaySeconds, 0, 15);
        if (delaySec > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(delaySec), ct);
        }

        CaptureResult result = request.Mode switch
        {
            CaptureMode.Region => CaptureRegionCore(request.RegionRect, CaptureMode.Region, request.IncludeCursor),
            CaptureMode.RepeatLastRegion => _lastRegion is not null
                ? CaptureRegionCore(_lastRegion, CaptureMode.RepeatLastRegion, request.IncludeCursor)
                : new CaptureResult(false, null, new CapturePixelRect(0, 0, 0, 0), CaptureMode.RepeatLastRegion, false, "No previous capture region recorded."),
            CaptureMode.Window => CaptureWindowCore(request.TargetWindowHwnd, request.IncludeCursor),
            CaptureMode.Monitor => CaptureMonitorCore(request.TargetMonitorDevice, request.IncludeCursor),
            CaptureMode.AllMonitors => CaptureAllMonitorsCore(request.IncludeCursor),
            CaptureMode.FullScreen => CaptureMonitorCore(null, request.IncludeCursor),
            _ => new CaptureResult(false, null, new CapturePixelRect(0, 0, 0, 0), request.Mode, false, "Unsupported capture mode.")
        };

        if (result.Success)
        {
            _captureCount++;
            _lastActivityUtc = DateTime.UtcNow;
            if (request.Mode is CaptureMode.Region or CaptureMode.RepeatLastRegion && result.SourceRect.IsValid)
                _lastRegion = result.SourceRect;
            CaptureCompleted?.Invoke(result);
        }

        return result;
    }

    private CaptureResult CaptureRegionCore(CapturePixelRect? rect, CaptureMode mode, bool includeCursor)
    {
        if (rect is null || !rect.IsValid)
            return new CaptureResult(false, null, new CapturePixelRect(0, 0, 0, 0), mode, false, "Region selection is empty.");
        return _backend.CaptureRect(rect, mode, includeCursor);
    }

    private CaptureResult CaptureWindowCore(IntPtr targetHwnd, bool includeCursor)
    {
        IntPtr hwnd = targetHwnd;
        if (hwnd == IntPtr.Zero && _windowTracker is not null)
        {
            hwnd = _windowTracker.RefreshSnapshot().FirstOrDefault(w => w.IsActive)?.Hwnd ?? IntPtr.Zero;
        }
        return _backend.CaptureWindow(hwnd, includeCursor);
    }

    private CaptureResult CaptureMonitorCore(string? deviceName, bool includeCursor)
    {
        var monitors = _monitorService.GetMonitors();
        MonitorInfoModel mon = !string.IsNullOrWhiteSpace(deviceName)
            ? monitors.FirstOrDefault(m => string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase)) ?? _monitorService.GetPrimaryMonitor()
            : _monitorService.GetPrimaryMonitor();

        var rect = new CapturePixelRect(mon.PixelLeft, mon.PixelTop, mon.PixelWidth, mon.PixelHeight);
        return _backend.CaptureRect(rect, string.IsNullOrWhiteSpace(deviceName) ? CaptureMode.FullScreen : CaptureMode.Monitor, includeCursor);
    }

    private CaptureResult CaptureAllMonitorsCore(bool includeCursor)
    {
        var monitors = _monitorService.GetMonitors();
        if (monitors.Count == 0)
            return CaptureMonitorCore(null, includeCursor);

        int minL = monitors.Min(m => m.PixelLeft);
        int minT = monitors.Min(m => m.PixelTop);
        int maxR = monitors.Max(m => m.PixelLeft + m.PixelWidth);
        int maxB = monitors.Max(m => m.PixelTop + m.PixelHeight);
        return _backend.CaptureRect(new CapturePixelRect(minL, minT, maxR - minL, maxB - minT), CaptureMode.AllMonitors, includeCursor);
    }

    public ServiceHealthSnapshot GetHealthSnapshot() => new(
        ServiceId,
        State,
        ActiveSubscriberCount,
        FaultCount,
        LastError,
        _lastActivityUtc);

    public void Dispose()
    {
        _disposed = true;
        CaptureCompleted = null;
    }
}
