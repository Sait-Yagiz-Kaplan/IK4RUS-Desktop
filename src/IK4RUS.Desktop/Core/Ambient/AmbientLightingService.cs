using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Themes;

namespace IK4RUS.Desktop.Core.Ambient;

public enum AmbientLightingStatus
{
    Off,
    Active,
    PausedGaming,
    PausedFullscreen,
    PausedScreenOff,
    PausedHidden,
    ProtectedContentSkipped
}

public enum AmbientLightingScope
{
    DynamicCore,
    WholeApp,
    AccentPreviewOnly
}

public sealed class AmbientLightingConfig
{
    public bool Enabled { get; set; } = false; // Strict opt-in OFF default
    public string TargetMonitorDevice { get; set; } = string.Empty;
    public AmbientLightingScope Scope { get; set; } = AmbientLightingScope.DynamicCore;
    public double SampleRateHz { get; set; } = 2.0; // Low-rate bounded 0.5..4.0 Hz
    public double SmoothingFactor { get; set; } = 0.35; // 0.1..0.9 EMA smoothing
    public int DownsampleWidth { get; set; } = 32;  // Tiny transient downsample only (16..64)
    public int DownsampleHeight { get; set; } = 18; // Tiny transient downsample only (9..36)
    public bool PauseOnGaming { get; set; } = true;
    public bool PauseOnFullscreen { get; set; } = true;

    public AmbientLightingConfig Clone() => new()
    {
        Enabled = Enabled,
        TargetMonitorDevice = TargetMonitorDevice,
        Scope = Scope,
        SampleRateHz = SampleRateHz,
        SmoothingFactor = SmoothingFactor,
        DownsampleWidth = DownsampleWidth,
        DownsampleHeight = DownsampleHeight,
        PauseOnGaming = PauseOnGaming,
        PauseOnFullscreen = PauseOnFullscreen
    };
}

public sealed record AmbientFrameSample(
    bool Success,
    bool ProtectedContentDetected,
    byte[]? BgraPixels,
    int Width,
    int Height,
    string? Reason = null);

public sealed record AmbientLightingSnapshot(
    AmbientLightingStatus Status,
    bool IsCaptureSessionActive,
    string? TargetMonitorDevice,
    Color SmoothedAmbientColor,
    Color DominantAccent,
    Color SecondaryAccent,
    ResolvedThemePalette? DerivedPalette,
    long SampleCount,
    long ProtectedSkipCount,
    string Reason);

public interface IAmbientFrameSampler : IDisposable
{
    AmbientFrameSample SampleDownsampledFrame(MonitorInfoModel monitor, int targetWidth, int targetHeight);
    void ReleaseResources();
}

public readonly record struct ProtectedWindowProbeEntry(
    bool IsVisible,
    bool IsMinimized,
    bool IsCloaked,
    bool IsOwnProcessOrShellChrome,
    bool BoundsQueried,
    bool IntersectsTargetRect,
    bool AffinityQueried,
    uint DisplayAffinity);

public readonly record struct ProtectedContentCheckResult(
    bool ShouldBlockCapture,
    string Reason);

/// <summary>
/// Permitted Windows GDI/DWM low-resolution transient sampler for live interactive sessions ONLY.
/// - NEVER instantiated or invoked in automated tests or without explicit user capture start.
/// - Checks GetWindowDisplayAffinity across visible, non-cloaked top-level windows intersecting the target monitor.
/// - FAILS CLOSED: refuses sampling if any intersecting window has WDA_MONITOR/WDA_EXCLUDEFROMCAPTURE,
///   OR if EnumWindows / GetWindowRect / GetWindowDisplayAffinity cannot reliably verify an intersecting window
///   (e.g., elevated/PPL/access-denied windows).
/// - Honest platform limit: Windows GDI/DWM cannot universally inspect hardware-only HDCP/PlayReady/Widevine
///   video overlays that do not set WDA flags; users should stop Ambient Lighting during DRM playback.
/// - Samples ONLY a tiny downsampled 32x18 transient DIB in memory and zeroes/releases GDI handles immediately.
/// - Zero disk export, zero clipboard, zero network.
/// </summary>
public sealed class Win32DesktopAmbientSampler : IAmbientFrameSampler
{
    private const uint WDA_NONE = 0x00000000;
    private const int HALFTONE = 4;
    private const uint BI_RGB = 0;
    private const uint DIB_RGB_COLORS = 0;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowDisplayAffinity(IntPtr hWnd, out uint dwAffinity);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(
        IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
        IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, uint rop);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        IntPtr hdc, IntPtr hbm, uint start, uint cLines,
        [Out] byte[] lpvBits, ref BITMAPINFO lpbmi, uint usage);

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
    }

    private byte[]? _transientBuffer;

    public AmbientFrameSample SampleDownsampledFrame(MonitorInfoModel monitor, int targetWidth, int targetHeight)
    {
        int w = Math.Clamp(targetWidth, 16, 64);
        int h = Math.Clamp(targetHeight, 9, 36);

        // 1. Respect DRM / protected content windows strictly BEFORE touching display pixels (fail-closed)
        var protectionCheck = CheckRectForProtectedWindows(
            monitor.PixelLeft, monitor.PixelTop,
            monitor.PixelLeft + monitor.PixelWidth,
            monitor.PixelTop + monitor.PixelHeight);
        if (protectionCheck.ShouldBlockCapture)
        {
            ClearTransientBuffer();
            return new AmbientFrameSample(false, ProtectedContentDetected: true, null, 0, 0, protectionCheck.Reason);
        }

        IntPtr hdcScreen = IntPtr.Zero;
        IntPtr hdcMem = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr hOld = IntPtr.Zero;

        try
        {
            hdcScreen = NativeMethods.GetDC(IntPtr.Zero);
            if (hdcScreen == IntPtr.Zero)
                return new AmbientFrameSample(false, false, null, 0, 0, "DisplayDcUnavailable");

            hdcMem = NativeMethods.CreateCompatibleDC(hdcScreen);
            hBitmap = NativeMethods.CreateCompatibleBitmap(hdcScreen, w, h);
            if (hdcMem == IntPtr.Zero || hBitmap == IntPtr.Zero)
                return new AmbientFrameSample(false, false, null, 0, 0, "CompatibleSurfaceFailed");

            hOld = NativeMethods.SelectObject(hdcMem, hBitmap);
            SetStretchBltMode(hdcMem, HALFTONE);

            bool ok = StretchBlt(
                hdcMem, 0, 0, w, h,
                hdcScreen, monitor.PixelLeft, monitor.PixelTop, monitor.PixelWidth, monitor.PixelHeight,
                NativeMethods.SRCCOPY);

            if (!ok)
                return new AmbientFrameSample(false, false, null, 0, 0, "StretchBltFailed");

            int needed = w * h * 4;
            if (_transientBuffer is null || _transientBuffer.Length != needed)
                _transientBuffer = new byte[needed];

            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = w,
                    biHeight = -h, // top-down BGRA
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BI_RGB
                }
            };

            int scanlines = GetDIBits(hdcMem, hBitmap, 0, (uint)h, _transientBuffer, ref bmi, DIB_RGB_COLORS);
            if (scanlines <= 0)
                return new AmbientFrameSample(false, false, null, 0, 0, "GetDIBitsFailed");

            return new AmbientFrameSample(true, false, _transientBuffer, w, h, "OK");
        }
        catch (Exception ex)
        {
            return new AmbientFrameSample(false, false, null, 0, 0, ex.Message);
        }
        finally
        {
            if (hdcMem != IntPtr.Zero && hOld != IntPtr.Zero) NativeMethods.SelectObject(hdcMem, hOld);
            if (hBitmap != IntPtr.Zero) NativeMethods.DeleteObject(hBitmap);
            if (hdcMem != IntPtr.Zero) NativeMethods.DeleteDC(hdcMem);
            if (hdcScreen != IntPtr.Zero) NativeMethods.ReleaseDC(IntPtr.Zero, hdcScreen);
        }
    }

    /// <summary>
    /// Pure deterministic fail-closed evaluator for protected-content window inspection.
    /// Blocks capture if enumeration fails, bounds cannot be verified for a visible non-cloaked window,
    /// affinity cannot be queried (e.g. elevated/PPL/access denied) for an intersecting window,
    /// or any intersecting window advertises non-zero DisplayAffinity (WDA_MONITOR / WDA_EXCLUDEFROMCAPTURE).
    /// </summary>
    public static ProtectedContentCheckResult EvaluateProtectedWindowCheck(
        bool enumSucceeded,
        IReadOnlyList<ProtectedWindowProbeEntry> entries)
    {
        if (!enumSucceeded)
            return new ProtectedContentCheckResult(true, "WindowEnumerationFailed_FailClosed");

        foreach (var entry in entries)
        {
            if (!entry.IsVisible || entry.IsMinimized || entry.IsCloaked || entry.IsOwnProcessOrShellChrome)
                continue;

            if (!entry.BoundsQueried)
                return new ProtectedContentCheckResult(true, "WindowBoundsUnverifiable_FailClosed");

            if (!entry.IntersectsTargetRect)
                continue;

            if (!entry.AffinityQueried)
                return new ProtectedContentCheckResult(true, "ProtectedAffinityUnverifiable_FailClosed");

            if (entry.DisplayAffinity != WDA_NONE)
                return new ProtectedContentCheckResult(true, "ProtectedWindowVisibleOnMonitor");
        }

        return new ProtectedContentCheckResult(false, "Clear");
    }

    public static ProtectedContentCheckResult CheckRectForProtectedWindows(int left, int top, int right, int bottom)
    {
        var entries = new List<ProtectedWindowProbeEntry>(32);
        uint ownPid = (uint)Environment.ProcessId;
        var classBuf = new System.Text.StringBuilder(128);
        bool earlyBlock = false;
        string earlyReason = string.Empty;

        bool enumOk = EnumWindows((hwnd, _) =>
        {
            if (earlyBlock) return false;

            bool visible = NativeMethods.IsWindowVisible(hwnd);
            if (!visible) return true;
            bool minimized = IsIconic(hwnd);
            if (minimized) return true;

            bool cloaked = NativeMethods.DwmGetWindowAttribute(
                hwnd, NativeMethods.DWMWA_CLOAKED, out int cloakedVal, sizeof(int)) == 0 && cloakedVal != 0;
            if (cloaked) return true;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            bool isOwnOrShell = pid == ownPid;
            if (!isOwnOrShell)
            {
                classBuf.Clear();
                int len = NativeMethods.GetClassName(hwnd, classBuf, classBuf.Capacity);
                string cls = len > 0 ? classBuf.ToString() : string.Empty;
                if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                    or "EdgeUiInputTopWndClass")
                {
                    isOwnOrShell = true;
                }
            }
            if (isOwnOrShell) return true;

            bool boundsOk = NativeMethods.GetWindowRect(hwnd, out var rc);
            if (!boundsOk)
            {
                earlyBlock = true;
                earlyReason = "WindowBoundsUnverifiable_FailClosed";
                return false;
            }

            bool intersects = rc.Right > left && rc.Left < right &&
                              rc.Bottom > top && rc.Top < bottom &&
                              rc.Width > 0 && rc.Height > 0;
            if (!intersects) return true;

            bool affinityOk = false;
            uint affinity = WDA_NONE;
            try
            {
                affinityOk = GetWindowDisplayAffinity(hwnd, out affinity);
            }
            catch
            {
                affinityOk = false;
            }

            entries.Add(new ProtectedWindowProbeEntry(
                IsVisible: true,
                IsMinimized: false,
                IsCloaked: false,
                IsOwnProcessOrShellChrome: false,
                BoundsQueried: true,
                IntersectsTargetRect: true,
                AffinityQueried: affinityOk,
                DisplayAffinity: affinity));

            if (!affinityOk)
            {
                earlyBlock = true;
                earlyReason = "ProtectedAffinityUnverifiable_FailClosed";
                return false;
            }
            if (affinity != WDA_NONE)
            {
                earlyBlock = true;
                earlyReason = "ProtectedWindowVisibleOnMonitor";
                return false;
            }

            return true;
        }, IntPtr.Zero);

        if (earlyBlock)
            return new ProtectedContentCheckResult(true, earlyReason);

        return EvaluateProtectedWindowCheck(enumOk, entries);
    }

    public void ReleaseResources() => ClearTransientBuffer();

    private void ClearTransientBuffer()
    {
        if (_transientBuffer is not null)
        {
            Array.Clear(_transientBuffer, 0, _transientBuffer.Length);
            _transientBuffer = null;
        }
    }

    public void Dispose() => ReleaseResources();
}

/// <summary>
/// V3.0 Ambient Lighting service (Feature #13):
/// - Strict two-step opt-in: disabled by default (`Enabled = false`), AND requires explicit user
///   capture start (`StartCaptureSession(..., explicitUserConsent: true)`). Never captures in background.
/// - Transient-only low-resolution downsampled memory analysis (zero disk/export/network).
/// - Respects DRM/protected content windows immediately (skips capture & clears buffer).
/// - Temporal EMA smoothing + WCAG-checked palette derivation via ColorExtractionService.
/// - Bounded resource cleanup on Gaming Mode, Fullscreen, Screen-Off, Hidden, Disable, or Dispose.
/// </summary>
public sealed class AmbientLightingService : IIk4rusService
{
    private const int DeadbandRgbDelta = 4;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly PerformanceService? _performance;
    private readonly IAmbientFrameSampler _sampler;
    private readonly Func<IReadOnlyList<MonitorInfoModel>> _monitorProvider;

    private AmbientLightingConfig _config = new();
    private AmbientLightingStatus _status = AmbientLightingStatus.Off;
    private bool _sessionRequested;
    private bool _pausedByHidden;
    private string? _activeMonitorDevice;
    private Color _smoothedAmbient = Color.FromRgb(18, 22, 26);
    private bool _hasSmoothedSample;
    private Color _lastDominantAccent = Color.FromRgb(0xB5, 0xF5, 0xA2);
    private Color _lastSecondaryAccent = Color.FromRgb(0x7C, 0xC6, 0xFF);
    private ResolvedThemePalette? _lastDerivedPalette;
    private long _sampleCount;
    private long _protectedSkipCount;
    private string _lastReason = "Off";
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;
    private bool _disposed;

    public string ServiceId => "AmbientLightingService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => (SnapshotUpdated?.GetInvocationList().Length ?? 0) + (ActiveIndicatorChanged?.GetInvocationList().Length ?? 0);
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled { get { lock (_gate) return _config.Enabled; } }
    public bool IsCaptureSessionActive { get { lock (_gate) return _sessionRequested && _status == AmbientLightingStatus.Active; } }
    public bool ShouldContinueSamplingTimer { get { lock (_gate) return _sessionRequested && _status is AmbientLightingStatus.Active or AmbientLightingStatus.ProtectedContentSkipped; } }
    public AmbientLightingStatus CurrentStatus { get { lock (_gate) return _status; } }
    public TimeSpan SampleInterval { get { lock (_gate) return TimeSpan.FromMilliseconds(Math.Round(1000.0 / Math.Clamp(_config.SampleRateHz, 0.5, 4.0))); } }

    public event Action<AmbientLightingSnapshot>? SnapshotUpdated;
    public event Action<bool, string?>? ActiveIndicatorChanged;
    public event Action? ConfigChanged;

    public AmbientLightingService(
        string dataDirectory,
        Func<IReadOnlyList<MonitorInfoModel>> monitorProvider,
        IAmbientFrameSampler? sampler = null,
        PerformanceService? performance = null,
        bool enabled = false)
    {
        _storePath = Path.Combine(dataDirectory, "ambient_lighting.json");
        _monitorProvider = monitorProvider;
        _sampler = sampler ?? new Win32DesktopAmbientSampler();
        _performance = performance;

        Load();
        if (enabled && !_config.Enabled)
            _config.Enabled = true;

        if (_performance is not null)
            _performance.PolicyChanged += OnPerformancePolicyChanged;

        _state = _config.Enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
    }

    public AmbientLightingConfig GetConfig()
    {
        lock (_gate) return _config.Clone();
    }

    public AmbientLightingSnapshot GetSnapshot()
    {
        lock (_gate) return BuildSnapshotLocked();
    }

    public void UpdateConfig(AmbientLightingConfig updated)
    {
        if (updated is null) return;
        AmbientLightingSnapshot? snapToEmit = null;
        bool indicatorChanged = false;
        bool indicatorActive = false;
        string? indicatorMon = null;

        lock (_gate)
        {
            var clean = updated.Clone();
            clean.SampleRateHz = Math.Clamp(clean.SampleRateHz <= 0 ? 2.0 : clean.SampleRateHz, 0.5, 4.0);
            clean.SmoothingFactor = Math.Clamp(clean.SmoothingFactor <= 0 ? 0.35 : clean.SmoothingFactor, 0.1, 0.9);
            clean.DownsampleWidth = Math.Clamp(clean.DownsampleWidth <= 0 ? 32 : clean.DownsampleWidth, 16, 64);
            clean.DownsampleHeight = Math.Clamp(clean.DownsampleHeight <= 0 ? 18 : clean.DownsampleHeight, 9, 36);

            bool wasActive = _status == AmbientLightingStatus.Active;
            _config = clean;
            _state = _config.Enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;

            if (!_config.Enabled && _sessionRequested)
            {
                StopSessionLocked("DisabledByUser");
                snapToEmit = BuildSnapshotLocked();
                indicatorChanged = wasActive;
            }
            else if (_sessionRequested)
            {
                ReevaluatePolicyStateLocked();
                snapToEmit = BuildSnapshotLocked();
                bool nowActive = _status == AmbientLightingStatus.Active;
                if (wasActive != nowActive)
                {
                    indicatorChanged = true;
                    indicatorActive = nowActive;
                    indicatorMon = _activeMonitorDevice;
                }
            }

            SaveLocked();
        }

        ConfigChanged?.Invoke();
        if (indicatorChanged) ActiveIndicatorChanged?.Invoke(indicatorActive, indicatorMon);
        if (snapToEmit is not null) SnapshotUpdated?.Invoke(snapToEmit);
    }

    public void SetEnabled(bool enabled)
    {
        var cfg = GetConfig();
        if (cfg.Enabled == enabled) return;
        cfg.Enabled = enabled;
        UpdateConfig(cfg);
    }

    /// <summary>
    /// Starts an explicit user-authorized Ambient Lighting capture session for a chosen monitor.
    /// Strict safety: refuses if feature is disabled or explicitUserConsent is false.
    /// </summary>
    public AmbientLightingSnapshot StartCaptureSession(string? monitorDevice, bool explicitUserConsent)
    {
        AmbientLightingSnapshot snap;
        bool indicatorOn = false;
        string? monLabel = null;

        lock (_gate)
        {
            if (!_config.Enabled)
            {
                _lastReason = "AmbientLightingDisabled";
                return BuildSnapshotLocked();
            }

            if (!explicitUserConsent)
            {
                _lastReason = "ExplicitUserConsentRequired";
                return BuildSnapshotLocked();
            }

            var monitors = _monitorProvider();
            var target = !string.IsNullOrWhiteSpace(monitorDevice)
                ? monitors.FirstOrDefault(m => m.DeviceName.Equals(monitorDevice.Trim(), StringComparison.OrdinalIgnoreCase))
                : monitors.FirstOrDefault(m => m.DeviceName.Equals(_config.TargetMonitorDevice, StringComparison.OrdinalIgnoreCase))
                  ?? monitors.FirstOrDefault(m => m.IsPrimary)
                  ?? monitors.FirstOrDefault();

            if (target is null)
            {
                _lastReason = "MonitorNotFound";
                return BuildSnapshotLocked();
            }

            _config.TargetMonitorDevice = target.DeviceName;
            _activeMonitorDevice = target.DeviceName;
            _sessionRequested = true;
            _hasSmoothedSample = false;
            ReevaluatePolicyStateLocked();
            SaveLocked();

            snap = BuildSnapshotLocked();
            indicatorOn = _status == AmbientLightingStatus.Active;
            monLabel = target.ShortDisplayName;
        }

        ActiveIndicatorChanged?.Invoke(indicatorOn, indicatorOn ? monLabel : null);
        SnapshotUpdated?.Invoke(snap);
        return snap;
    }

    public AmbientLightingSnapshot StopCaptureSession(string reason = "StoppedByUser")
    {
        AmbientLightingSnapshot snap;
        lock (_gate)
        {
            StopSessionLocked(reason);
            snap = BuildSnapshotLocked();
        }
        ActiveIndicatorChanged?.Invoke(false, null);
        SnapshotUpdated?.Invoke(snap);
        return snap;
    }

    public void SetHostHidden(bool hidden)
    {
        AmbientLightingSnapshot? snap = null;
        bool indicatorChanged = false;
        bool nowActive = false;
        string? monDevice = null;

        lock (_gate)
        {
            if (_pausedByHidden == hidden) return;
            _pausedByHidden = hidden;
            if (!_sessionRequested) return;

            bool wasActive = _status == AmbientLightingStatus.Active;
            ReevaluatePolicyStateLocked();
            nowActive = _status == AmbientLightingStatus.Active;
            indicatorChanged = wasActive != nowActive;
            monDevice = _activeMonitorDevice;
            snap = BuildSnapshotLocked();
        }

        if (indicatorChanged) ActiveIndicatorChanged?.Invoke(nowActive, nowActive ? monDevice : null);
        if (snap is not null) SnapshotUpdated?.Invoke(snap);
    }

    /// <summary>
    /// Executes a single bounded low-rate sample tick when capture session is Active.
    /// Zero work and zero sampler calls when Off or Paused.
    /// </summary>
    public AmbientLightingSnapshot SampleOnce()
    {
        MonitorInfoModel? targetMonitor = null;
        int w, h;
        bool wasActiveBeforeSample;
        lock (_gate)
        {
            if (!_config.Enabled || !_sessionRequested)
                return BuildSnapshotLocked();

            wasActiveBeforeSample = _status == AmbientLightingStatus.Active;
            ReevaluatePolicyStateLocked();
            if (_status != AmbientLightingStatus.Active)
                return BuildSnapshotLocked();

            var monitors = _monitorProvider();
            targetMonitor = monitors.FirstOrDefault(m =>
                m.DeviceName.Equals(_activeMonitorDevice, StringComparison.OrdinalIgnoreCase))
                ?? monitors.FirstOrDefault(m => m.IsPrimary)
                ?? monitors.FirstOrDefault();

            if (targetMonitor is null)
            {
                _lastReason = "MonitorDisconnected";
                return BuildSnapshotLocked();
            }

            w = _config.DownsampleWidth;
            h = _config.DownsampleHeight;
        }

        AmbientFrameSample sample;
        try
        {
            sample = _sampler.SampleDownsampledFrame(targetMonitor, w, h);
        }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
            return GetSnapshot();
        }

        AmbientLightingSnapshot snapshot;
        bool shouldEmit = false;
        bool indicatorChanged = false;
        bool indicatorNowActive = false;
        string? indicatorMonLabel = null;

        lock (_gate)
        {
            if (!_sessionRequested || !_config.Enabled)
            {
                _sampler.ReleaseResources();
                return BuildSnapshotLocked();
            }

            if (sample.ProtectedContentDetected)
            {
                _protectedSkipCount++;
                _status = AmbientLightingStatus.ProtectedContentSkipped;
                _lastDerivedPalette = null;
                _lastReason = sample.Reason ?? "ProtectedContentDetected";
                _sampler.ReleaseResources();
                if (wasActiveBeforeSample)
                {
                    indicatorChanged = true;
                    indicatorNowActive = false;
                }
                snapshot = BuildSnapshotLocked();
                shouldEmit = true;
            }
            else if (!sample.Success || sample.BgraPixels is null || sample.Width <= 0 || sample.Height <= 0)
            {
                _lastReason = sample.Reason ?? "SampleFailed";
                snapshot = BuildSnapshotLocked();
            }
            else
            {
                _status = AmbientLightingStatus.Active;
                if (!wasActiveBeforeSample)
                {
                    indicatorChanged = true;
                    indicatorNowActive = true;
                    indicatorMonLabel = targetMonitor.ShortDisplayName;
                }
                var avg = ComputeAverageColor(sample.BgraPixels, sample.Width, sample.Height);
                var profile = ColorExtractionService.AnalyzePixelsToProfile(
                    $"ambient:{targetMonitor.DeviceName}",
                    sample.BgraPixels,
                    sample.Width,
                    sample.Height);

                // Smooth ambient RGB with EMA + deadband to prevent jitter
                Color smoothed;
                if (!_hasSmoothedSample)
                {
                    smoothed = avg;
                    _hasSmoothedSample = true;
                }
                else
                {
                    double alpha = _config.SmoothingFactor;
                    byte nr = (byte)Math.Clamp(Math.Round(_smoothedAmbient.R + (avg.R - _smoothedAmbient.R) * alpha), 0, 255);
                    byte ng = (byte)Math.Clamp(Math.Round(_smoothedAmbient.G + (avg.G - _smoothedAmbient.G) * alpha), 0, 255);
                    byte nb = (byte)Math.Clamp(Math.Round(_smoothedAmbient.B + (avg.B - _smoothedAmbient.B) * alpha), 0, 255);
                    smoothed = Color.FromRgb(nr, ng, nb);
                }

                int maxDelta = Math.Max(
                    Math.Abs(smoothed.R - _smoothedAmbient.R),
                    Math.Max(Math.Abs(smoothed.G - _smoothedAmbient.G), Math.Abs(smoothed.B - _smoothedAmbient.B)));

                _sampleCount++;
                if (_sampleCount == 1 || maxDelta >= DeadbandRgbDelta || _lastDerivedPalette is null)
                {
                    _smoothedAmbient = smoothed;
                    _lastDominantAccent = profile.DominantAccent;
                    _lastSecondaryAccent = profile.SecondaryAccent;
                    _lastDerivedPalette = profile.DerivedPalette.Resolve();
                    shouldEmit = true;
                }
                _lastReason = "Sampled";
                snapshot = BuildSnapshotLocked();
            }
        }

        if (indicatorChanged)
            ActiveIndicatorChanged?.Invoke(indicatorNowActive, indicatorNowActive ? indicatorMonLabel : null);
        if (shouldEmit)
            SnapshotUpdated?.Invoke(snapshot);

        return snapshot;
    }

    private void OnPerformancePolicyChanged(PerformancePolicySnapshot policy)
    {
        AmbientLightingSnapshot? snap = null;
        bool indicatorChanged = false;
        bool nowActive = false;
        string? monLabel = null;

        lock (_gate)
        {
            if (!_sessionRequested) return;
            bool wasActive = _status == AmbientLightingStatus.Active;
            ReevaluatePolicyStateLocked();
            nowActive = _status == AmbientLightingStatus.Active;
            indicatorChanged = wasActive != nowActive;
            monLabel = _activeMonitorDevice;
            snap = BuildSnapshotLocked();
        }

        if (indicatorChanged) ActiveIndicatorChanged?.Invoke(nowActive, nowActive ? monLabel : null);
        if (snap is not null) SnapshotUpdated?.Invoke(snap);
    }

    private void ReevaluatePolicyStateLocked()
    {
        if (!_config.Enabled || !_sessionRequested)
        {
            _status = AmbientLightingStatus.Off;
            _sampler.ReleaseResources();
            return;
        }

        var policy = _performance?.CurrentPolicy;
        if (policy is not null)
        {
            if (policy.IsScreenOffOrLocked)
            {
                _status = AmbientLightingStatus.PausedScreenOff;
                _lastReason = "PausedScreenOff";
                _sampler.ReleaseResources();
                return;
            }
            if (_config.PauseOnGaming && policy.IsGamingSuppressionActive)
            {
                _status = AmbientLightingStatus.PausedGaming;
                _lastReason = "PausedGaming";
                _sampler.ReleaseResources();
                return;
            }
            if (_config.PauseOnFullscreen && policy.IsFullscreenSuppressionActive)
            {
                _status = AmbientLightingStatus.PausedFullscreen;
                _lastReason = "PausedFullscreen";
                _sampler.ReleaseResources();
                return;
            }
        }

        if (_pausedByHidden)
        {
            _status = AmbientLightingStatus.PausedHidden;
            _lastReason = "PausedHidden";
            _sampler.ReleaseResources();
            return;
        }

        _status = AmbientLightingStatus.Active;
        _lastReason = "Active";
    }

    private void StopSessionLocked(string reason)
    {
        _sessionRequested = false;
        _status = AmbientLightingStatus.Off;
        _lastDerivedPalette = null;
        _hasSmoothedSample = false;
        _lastReason = reason;
        _sampler.ReleaseResources();
    }

    private AmbientLightingSnapshot BuildSnapshotLocked() => new(
        Status: _status,
        IsCaptureSessionActive: _sessionRequested && _status == AmbientLightingStatus.Active,
        TargetMonitorDevice: _activeMonitorDevice ?? _config.TargetMonitorDevice,
        SmoothedAmbientColor: _smoothedAmbient,
        DominantAccent: _lastDominantAccent,
        SecondaryAccent: _lastSecondaryAccent,
        DerivedPalette: _status == AmbientLightingStatus.Active ? _lastDerivedPalette : null,
        SampleCount: _sampleCount,
        ProtectedSkipCount: _protectedSkipCount,
        Reason: _lastReason);

    private static Color ComputeAverageColor(byte[] bgra, int width, int height)
    {
        long r = 0, g = 0, b = 0, count = 0;
        int len = Math.Min(bgra.Length, width * height * 4);
        for (int i = 0; i + 3 < len; i += 4)
        {
            b += bgra[i];
            g += bgra[i + 1];
            r += bgra[i + 2];
            count++;
        }
        if (count == 0) return Color.FromRgb(18, 22, 26);
        return Color.FromRgb((byte)(r / count), (byte)(g / count), (byte)(b / count));
    }

    private void Load()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<AmbientLightingConfig>(_storePath, JsonOpts);
            if (res.Value is not null)
            {
                _config = res.Value;
                _config.SampleRateHz = Math.Clamp(_config.SampleRateHz <= 0 ? 2.0 : _config.SampleRateHz, 0.5, 4.0);
                _config.SmoothingFactor = Math.Clamp(_config.SmoothingFactor <= 0 ? 0.35 : _config.SmoothingFactor, 0.1, 0.9);
                _config.DownsampleWidth = Math.Clamp(_config.DownsampleWidth <= 0 ? 32 : _config.DownsampleWidth, 16, 64);
                _config.DownsampleHeight = Math.Clamp(_config.DownsampleHeight <= 0 ? 18 : _config.DownsampleHeight, 9, 36);
            }
        }
    }

    private void SaveLocked()
    {
        try
        {
            AtomicJsonStore.SaveAtomic(_storePath, _config, JsonOpts);
        }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
        }
    }

    public void Start() => SetEnabled(true);
    public void Stop() => StopCaptureSession("ServiceStopped");
    public void Pause() => SetHostHidden(true);
    public void Resume() => SetHostHidden(false);

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_performance is not null)
            _performance.PolicyChanged -= OnPerformancePolicyChanged;
        StopCaptureSession("Disposed");
        _sampler.Dispose();
        _state = ServiceLifecycleState.Disposed;
    }
}
