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
/// (clamped strictly inside the active monitor's work area across multi-monitor & mixed-DPI setups).
/// Supports offscreen synthetic rendering for automated verification without ever touching real user desktop.
/// </summary>
public sealed class QuickWheelOverlayWindow : Window
{
    private readonly QuickWheelService _service;
    private readonly QuickWheelCanvasControl _wheel = new();
    private bool _reduceMotion;

    public QuickWheelCanvasControl WheelControl => _wheel;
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
        Content = _wheel;

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: true);
        };

        _service.SessionStateChanged += OnSessionStateChanged;
    }

    public void Configure(bool reduceMotion) => _reduceMotion = reduceMotion;

    public void ShowForActiveSession(MonitorInfoModel monitor)
    {
        if (!_service.IsEnabled || !_service.IsSessionOpen) return;

        RefreshFromSession();
        var center = _service.SessionCenter;
        var cfg = _service.GetConfig();
        double halfDip = cfg.OuterRadiusDip + 16.0;

        Left = center.CenterDipX - halfDip;
        Top = center.CenterDipY - halfDip;

        if (!IsVisible)
        {
            Opacity = _reduceMotion || cfg.AnimationDurationMs <= 0 ? 1.0 : 0.0;
            Show();
            if (!_reduceMotion && cfg.AnimationDurationMs > 0)
            {
                var anim = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(cfg.AnimationDurationMs))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                BeginAnimation(OpacityProperty, anim);
            }
        }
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
            config.AccentHex);
    }

    public void HideOverlay()
    {
        if (IsVisible) Hide();
    }

    private void OnSessionStateChanged()
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_service.IsSessionOpen)
                HideOverlay();
            else
                RefreshFromSession();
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
            cfg.AccentHex);
    }

    public void NotifyInvoked(QuickWheelInvokeResult result) => ActionInvoked?.Invoke(result);

    protected override void OnClosed(EventArgs e)
    {
        _service.SessionStateChanged -= OnSessionStateChanged;
        base.OnClosed(e);
    }
}
