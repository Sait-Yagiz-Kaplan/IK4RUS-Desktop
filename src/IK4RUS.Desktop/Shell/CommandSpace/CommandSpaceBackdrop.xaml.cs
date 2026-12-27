using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.Core.Backdrop;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Themes;

namespace IK4RUS.Desktop.Shell.CommandSpace;

/// <summary>
/// Full-screen edge-to-edge Command Space backdrop window (V0.3.5).
/// Covers the target monitor's full physical bounds (including taskbar) with zero rectangular artifacts:
/// - Blur / Blur+Dim: renders a transient in-memory Gaussian-blurred snapshot of ONLY the target monitor,
///   layered with simultaneous smooth dim and optional theme tint; immediately releases the bitmap on close.
/// - Dim: clean translucent dim without screen capture.
/// - Acrylic: requests real Windows 11 DWM Acrylic (DWMSBT_TRANSIENTWINDOW) when supported, falling back cleanly if unavailable.
/// - Synchronized with Command Space's exact open/close animation progress (0.0 .. 1.0) via SetAnimationProgress()
///   so backdrop and panel share ONE timeline with zero desync, zero gray box, and zero flash.
/// </summary>
public partial class CommandSpaceBackdrop : Window
{
    private IntPtr _hwnd = IntPtr.Zero;
    private byte _maxAlpha = 255;
    private byte _currentAlpha;
    private bool _usesAcrylicMode;
    private string _lastMethodSummary = "Idle";

    public event Action? DismissRequested;

    public IntPtr WindowHandle => _hwnd;
    public string LastMethodSummary => _lastMethodSummary;
    public bool HasActiveBlurBitmap => BlurSurfaceImage.Source is not null;
    public (int X, int Y, int Width, int Height) LastAppliedBoundsPx { get; private set; }

    public CommandSpaceBackdrop()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ApplyWindowStyles(layered: true);
            NativeMethods.ApplyFullScreenBackdropDwmAttributes(_hwnd);
            SetAlphaImmediate(0);
        };
        Closed += (_, _) => ClearTransientResources();
    }

    /// <summary>
    /// Prepares exact monitor geometry, transient blurred surface (if Blur/BlurDim), dim & theme tint layers
    /// BEFORE showing the window so frame 0 has zero flash and zero position jump.
    /// </summary>
    public void PrepareAndShow(
        MonitorInfoModel monitor,
        BackdropConfig config,
        BitmapSource? syntheticSurfaceOverride = null)
    {
        if (config.Mode == BackdropEffectMode.Off)
        {
            ClearTransientResources();
            if (IsVisible) Hide();
            _lastMethodSummary = "Off";
            return;
        }

        // Capture ONLY while backdrop itself is hidden so it never captures itself!
        bool wantsStaticBlur = config.Mode is BackdropEffectMode.Blur or BackdropEffectMode.BlurDim;
        BackdropBlurResult? blurRes = null;

        if (wantsStaticBlur)
        {
            if (IsVisible && _currentAlpha > 0)
            {
                // Already visible mid-reverse: reuse existing transient bitmap if already captured for smooth reversal
                if (BlurSurfaceImage.Source is null)
                {
                    SetAlphaImmediate(0);
                    blurRes = ScreenBackdropBlurEngine.CaptureAndBlurMonitor(monitor, config.BlurRadius, syntheticSurfaceOverride);
                }
            }
            else
            {
                blurRes = ScreenBackdropBlurEngine.CaptureAndBlurMonitor(monitor, config.BlurRadius, syntheticSurfaceOverride);
            }
        }

        bool applyAcrylic = config.Mode == BackdropEffectMode.Acrylic && ScreenBackdropBlurEngine.IsLiveAcrylicSupported;
        _usesAcrylicMode = applyAcrylic;

        // Configure visual layers
        if (wantsStaticBlur && (blurRes?.BlurredBitmap is not null || BlurSurfaceImage.Source is not null))
        {
            if (blurRes?.BlurredBitmap is not null)
                BlurSurfaceImage.Source = blurRes.BlurredBitmap;
            BlurSurfaceImage.Visibility = Visibility.Visible;
            Background = Brushes.Black;

            double dimOp = config.Mode == BackdropEffectMode.BlurDim
                ? Math.Clamp(config.DimPercent / 100.0, 0.0, 0.80)
                : 0.0;
            DimLayer.Opacity = dimOp;
            DimLayer.Visibility = dimOp > 0.001 ? Visibility.Visible : Visibility.Collapsed;
            _maxAlpha = 255;
            _lastMethodSummary = blurRes?.MethodSummary ?? _lastMethodSummary;
        }
        else if (applyAcrylic)
        {
            BlurSurfaceImage.Source = null;
            BlurSurfaceImage.Visibility = Visibility.Collapsed;
            double dimOp = Math.Clamp(config.DimPercent / 100.0, 0.05, 0.70);
            DimLayer.Opacity = dimOp;
            DimLayer.Visibility = Visibility.Visible;
            Background = Brushes.Transparent;
            _maxAlpha = 255;
            _lastMethodSummary = "Windows 11 DWM Acrylic (live)";
        }
        else
        {
            // Pure Dim mode OR safe fallback from blocked capture / unsupported Acrylic
            BlurSurfaceImage.Source = null;
            BlurSurfaceImage.Visibility = Visibility.Collapsed;
            DimLayer.Opacity = 1.0;
            DimLayer.Visibility = Visibility.Visible;
            Background = new SolidColorBrush(Color.FromRgb(0x06, 0x08, 0x07));
            int effectiveDim = config.Mode == BackdropEffectMode.Blur ? Math.Max(25, config.DimPercent) : config.DimPercent;
            _maxAlpha = (byte)Math.Clamp(Math.Round(effectiveDim * 2.55), 0, 210);
            _lastMethodSummary = blurRes?.MethodSummary ?? $"Dim ({effectiveDim}%)";
        }

        // Optional subtle theme-tinted backdrop highlight
        if (config.ThemeTint)
        {
            var accent = ThemeManager.Instance.CurrentPalette.PrimaryAccent;
            var tintBrush = new RadialGradientBrush
            {
                Center = new Point(0.5, 0.32),
                GradientOrigin = new Point(0.5, 0.32),
                RadiusX = 0.65,
                RadiusY = 0.55
            };
            tintBrush.GradientStops.Add(new GradientStop(ThemeColorMath.WithAlpha(accent, 0x26), 0.0));
            tintBrush.GradientStops.Add(new GradientStop(ThemeColorMath.WithAlpha(accent, 0x00), 1.0));
            tintBrush.Freeze();
            ThemeTintLayer.Fill = tintBrush;
            ThemeTintLayer.Opacity = 1.0;
        }
        else
        {
            ThemeTintLayer.Opacity = 0.0;
            ThemeTintLayer.Fill = null;
        }

        // Pre-position before Show() to prevent any frame-0 jump
        Left = monitor.DipLeft;
        Top = monitor.DipTop;
        Width = monitor.DipWidth;
        Height = monitor.DipHeight;

        if (!IsVisible)
        {
            Show();
            _hwnd = new WindowInteropHelper(this).Handle;
        }

        if (_hwnd != IntPtr.Zero)
        {
            if (_usesAcrylicMode)
            {
                ApplyWindowStyles(layered: false);
                NativeMethods.ApplyAndVerifyDwmBackdrop(_hwnd, enableAcrylicBackdrop: true, roundCorners: false);
            }
            else
            {
                ApplyWindowStyles(layered: true);
                NativeMethods.ApplyFullScreenBackdropDwmAttributes(_hwnd);
            }

            // Cover full physical monitor bounds including taskbar (rcMonitor, NOT rcWork!)
            LastAppliedBoundsPx = (monitor.PixelLeft, monitor.PixelTop, monitor.PixelWidth, monitor.PixelHeight);
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                monitor.PixelLeft,
                monitor.PixelTop,
                monitor.PixelWidth,
                monitor.PixelHeight,
                NativeMethods.SWP_NOACTIVATE);
        }
    }

    /// <summary>
    /// Updates backdrop opacity synchronously with Command Space's unified animation progress (0.0 -> 1.0).
    /// </summary>
    public void SetAnimationProgress(double progress01)
    {
        double clamped = Math.Clamp(progress01, 0.0, 1.0);
        if (_usesAcrylicMode)
        {
            Opacity = clamped;
            _currentAlpha = (byte)Math.Round(clamped * 255.0);
        }
        else
        {
            byte alpha = (byte)Math.Round(clamped * _maxAlpha);
            SetAlphaImmediate(alpha);
        }
    }

    /// <summary>
    /// Hides the backdrop, releases the transient in-memory blurred bitmap, and collapses the hidden
    /// layered HWND backing surface to 1x1 so DWM/WPF does not hold a full-screen 1080p surface at idle.
    /// </summary>
    public void HideAndRelease()
    {
        SetAlphaImmediate(0);
        if (IsVisible) Hide();
        ClearTransientResources();
        if (_hwnd != IntPtr.Zero)
        {
            Width = 1;
            Height = 1;
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                -32000, -32000, 1, 1,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOZORDER);
        }
    }

    public void ClearTransientResources()
    {
        BlurSurfaceImage.Source = null;
        BlurSurfaceImage.Visibility = Visibility.Collapsed;
        ThemeTintLayer.Fill = null;
        ThemeTintLayer.Opacity = 0.0;
    }

    private void ApplyWindowStyles(bool layered)
    {
        if (_hwnd == IntPtr.Zero) return;
        int ex = NativeMethods.GetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE);
        ex |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        if (layered) ex |= NativeMethods.WS_EX_LAYERED;
        else ex &= ~NativeMethods.WS_EX_LAYERED;
        NativeMethods.SetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE, ex);
    }

    private void SetAlphaImmediate(byte alpha)
    {
        _currentAlpha = alpha;
        if (_hwnd != IntPtr.Zero && !_usesAcrylicMode)
        {
            NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, alpha, NativeMethods.LWA_ALPHA);
        }
    }

    private void Backdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        DismissRequested?.Invoke();
    }
}
