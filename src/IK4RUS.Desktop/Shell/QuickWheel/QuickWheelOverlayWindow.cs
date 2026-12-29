using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Shell.QuickWheel;

/// <summary>
/// Topmost, transparent, non-activating Quick Wheel overlay window centered at the cursor
/// (positioned accurately in physical pixels across multi-monitor, negative-origin & mixed-DPI setups).
/// Uses interruptible scale+opacity transitions with generation guards so rapid open/close/submenu
/// transitions never get stuck hidden or flicker.
/// </summary>
public sealed class QuickWheelOverlayWindow : Window
{
    private readonly QuickWheelService _service;
    private readonly QuickWheelCanvasControl _wheel = new();
    private readonly ScaleTransform _scaleTransform = new(1.0, 1.0);
    private bool _reduceMotion;
    private int _animGeneration;
    private MonitorInfoModel? _activeMonitor;
    private int _lastSubmenuDepth;

    public QuickWheelCanvasControl WheelControl => _wheel;
    public int AnimationGeneration => _animGeneration;
    public event Action<QuickWheelInvokeResult>? ActionInvoked;

    public QuickWheelOverlayWindow(QuickWheelService service)
    {
        _service = service;

        Title = "IK4RUS Quick Wheel";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        _wheel.RenderTransformOrigin = new Point(0.5, 0.5);
        _wheel.RenderTransform = _scaleTransform;
        Content = _wheel;

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: true);
            PositionPhysicalPixelsIfReady();
        };

        _service.SessionStateChanged += OnSessionStateChanged;
    }

    public void Configure(bool reduceMotion) => _reduceMotion = reduceMotion;

    public void ShowForActiveSession(MonitorInfoModel monitor)
    {
        if (!_service.IsEnabled || !_service.IsSessionOpen) return;

        _activeMonitor = monitor;
        _lastSubmenuDepth = _service.SubmenuDepth;
        RefreshFromSession();
        var center = _service.SessionCenter;
        var cfg = _service.GetConfig();
        double halfDip = cfg.OuterRadiusDip + 16.0;

        Left = center.CenterDipX - halfDip;
        Top = center.CenterDipY - halfDip;

        int gen = Interlocked.Increment(ref _animGeneration);
        bool animate = !_reduceMotion && cfg.AnimationDurationMs > 0;

        if (!IsVisible)
        {
            Opacity = animate ? 0.0 : 1.0;
            _scaleTransform.ScaleX = animate ? 0.86 : 1.0;
            _scaleTransform.ScaleY = animate ? 0.86 : 1.0;
            Show();
            PositionPhysicalPixelsIfReady();
        }
        else
        {
            PositionPhysicalPixelsIfReady();
        }

        if (animate)
        {
            var dur = TimeSpan.FromMilliseconds(cfg.AnimationDurationMs);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            BeginAnimation(OpacityProperty, null);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            Opacity = 1.0;
            _scaleTransform.ScaleX = 1.0;
            _scaleTransform.ScaleY = 1.0;
        }
        _ = gen;
    }

    public void PrepareSyntheticPreview(QuickWheelProfile profile, QuickWheelConfig config, int hoveredIndex = -1, bool isSubmenu = false)
    {
        _wheel.RenderWheel(
            profile.Wedges,
            profile.WedgeCount,
            config.OuterRadiusDip,
            config.InnerCancelRadiusDip,
            hoveredIndex,
            isSubmenu,
            config.Opacity,
            config.AccentHex,
            config.ShowIcons,
            config.ShowLabels,
            config.EnableBlur);
    }

    public void HideOverlay(bool immediate = false)
    {
        int gen = Interlocked.Increment(ref _animGeneration);
        if (!IsVisible) return;

        var cfg = _service.GetConfig();
        if (immediate || _reduceMotion || cfg.AnimationDurationMs <= 0)
        {
            BeginAnimation(OpacityProperty, null);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            Opacity = 0.0;
            Hide();
            return;
        }

        var dur = TimeSpan.FromMilliseconds(Math.Max(60, cfg.AnimationDurationMs * 0.7));
        var fade = new DoubleAnimation(0.0, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) =>
        {
            if (_animGeneration == gen && !_service.IsSessionOpen && IsVisible)
                Hide();
        };
        BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.90, dur), HandoffBehavior.SnapshotAndReplace);
        _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.90, dur), HandoffBehavior.SnapshotAndReplace);
    }

    private void PositionPhysicalPixelsIfReady()
    {
        if (_activeMonitor is null) return;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var center = _service.SessionCenter;
        var cfg = _service.GetConfig();
        double scaleX = _activeMonitor.ScaleX > 0 ? _activeMonitor.ScaleX : 1.0;
        double scaleY = _activeMonitor.ScaleY > 0 ? _activeMonitor.ScaleY : 1.0;
        double sizeDip = (cfg.OuterRadiusDip + 16.0) * 2.0;
        int wPx = (int)Math.Round(sizeDip * scaleX);
        int hPx = (int)Math.Round(sizeDip * scaleY);
        int xPx = (int)Math.Round(center.CenterPxX - wPx * 0.5);
        int yPx = (int)Math.Round(center.CenterPxY - hPx * 0.5);

        NativeMethods.MoveWindowPhysicalPixels(hwnd, xPx, yPx, wPx, hPx, resize: false, activate: false);
    }

    private void OnSessionStateChanged()
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_service.IsSessionOpen)
            {
                HideOverlay();
                return;
            }

            int depth = _service.SubmenuDepth;
            bool depthChanged = depth != _lastSubmenuDepth;
            _lastSubmenuDepth = depth;
            RefreshFromSession();

            if (depthChanged && IsVisible && !_reduceMotion)
            {
                var cfg = _service.GetConfig();
                if (cfg.AnimationDurationMs > 0)
                {
                    var dur = TimeSpan.FromMilliseconds(Math.Max(70, cfg.AnimationDurationMs * 0.75));
                    var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    _scaleTransform.ScaleX = 0.92;
                    _scaleTransform.ScaleY = 0.92;
                    _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
                    _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
                }
            }
        });
    }

    private void RefreshFromSession()
    {
        var cfg = _service.GetConfig();
        var wedges = _service.GetCurrentSessionWedges();
        _wheel.RenderWheel(
            wedges,
            wedges.Count,
            cfg.OuterRadiusDip,
            cfg.InnerCancelRadiusDip,
            _service.HoveredWedgeIndex,
            _service.SubmenuDepth > 0,
            cfg.Opacity,
            cfg.AccentHex,
            cfg.ShowIcons,
            cfg.ShowLabels,
            cfg.EnableBlur,
            _service.CurrentSubmenuTitle);
    }

    public void NotifyInvoked(QuickWheelInvokeResult result) => ActionInvoked?.Invoke(result);

    protected override void OnClosed(EventArgs e)
    {
        _service.SessionStateChanged -= OnSessionStateChanged;
        base.OnClosed(e);
    }
}
