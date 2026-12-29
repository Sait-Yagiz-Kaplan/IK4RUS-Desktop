using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Shell.Spotlight;

/// <summary>
/// Non-activating, 100% click-through (WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)
/// Spotlight Cursor overlay window (Feature #9).
/// Follows the cursor in physical pixels across multi-monitor & mixed-DPI setups without ever
/// stealing focus or blocking mouse input. Supports offscreen synthetic preview rendering.
/// </summary>
public sealed class SpotlightCursorOverlayWindow : Window
{
    private readonly SpotlightCursorService _service;
    private readonly Canvas _canvas = new() { IsHitTestVisible = false };
    private readonly ScaleTransform _pulseScale = new(1.0, 1.0);
    private bool _reduceMotion;
    private int _animGeneration;
    private int _lastPxX;
    private int _lastPxY;
    private MonitorInfoModel? _lastMonitor;

    public Canvas VisualCanvas => _canvas;
    public SpotlightCursorStyle RenderedStyle { get; private set; } = SpotlightCursorStyle.Halo;
    public double RenderedRadiusDip { get; private set; } = 74.0;
    public bool IsClickThroughConfigured { get; private set; }

    public SpotlightCursorOverlayWindow(SpotlightCursorService service)
    {
        _service = service;

        Title = "IK4RUS Spotlight Cursor";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        _canvas.RenderTransformOrigin = new Point(0.5, 0.5);
        _canvas.RenderTransform = _pulseScale;
        Content = _canvas;

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyClickThroughOverlayStyle(hwnd);
            IsClickThroughConfigured = true;
            PositionAtPhysicalCursorIfReady();
        };

        _service.SpotlightActivated += OnSpotlightActivated;
        _service.SpotlightPositionUpdated += OnSpotlightPositionUpdated;
        _service.SpotlightDeactivated += OnSpotlightDeactivated;
        _service.ConfigChanged += OnConfigChanged;
    }

    public void Configure(bool reduceMotion) => _reduceMotion = reduceMotion;

    public void PrepareSyntheticPreview(SpotlightCursorConfig config)
    {
        RebuildVisuals(config);
    }

    public void HideOverlay(bool immediate = false)
    {
        int gen = Interlocked.Increment(ref _animGeneration);
        if (!IsVisible) return;

        if (immediate || _reduceMotion)
        {
            BeginAnimation(OpacityProperty, null);
            _pulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _pulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            Opacity = 0.0;
            Hide();
            return;
        }

        var dur = TimeSpan.FromMilliseconds(160);
        var fade = new DoubleAnimation(0.0, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) =>
        {
            if (_animGeneration == gen && !_service.IsSpotlightActive && IsVisible)
                Hide();
        };
        BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        _pulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.85, dur), HandoffBehavior.SnapshotAndReplace);
        _pulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.85, dur), HandoffBehavior.SnapshotAndReplace);
    }

    private void OnSpotlightActivated(int pxX, int pxY, MonitorInfoModel monitor)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_service.IsEnabled || !_service.IsSpotlightActive) return;
            _lastPxX = pxX;
            _lastPxY = pxY;
            _lastMonitor = monitor;

            var cfg = _service.GetConfig();
            RebuildVisuals(cfg);
            PositionDipFallback(pxX, pxY, monitor, cfg);

            int gen = Interlocked.Increment(ref _animGeneration);
            _ = gen;

            if (!IsVisible)
            {
                Opacity = _reduceMotion ? cfg.Opacity : 0.0;
                _pulseScale.ScaleX = _reduceMotion ? 1.0 : 0.72;
                _pulseScale.ScaleY = _reduceMotion ? 1.0 : 0.72;
                Show();
                PositionAtPhysicalCursorIfReady();
            }
            else
            {
                PositionAtPhysicalCursorIfReady();
            }

            if (!_reduceMotion)
            {
                var dur = TimeSpan.FromMilliseconds(150);
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                BeginAnimation(OpacityProperty, new DoubleAnimation(cfg.Opacity, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
                _pulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
                _pulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
            }
            else
            {
                BeginAnimation(OpacityProperty, null);
                Opacity = cfg.Opacity;
                _pulseScale.ScaleX = 1.0;
                _pulseScale.ScaleY = 1.0;
            }
        });
    }

    private void OnSpotlightPositionUpdated(int pxX, int pxY, MonitorInfoModel monitor)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_service.IsSpotlightActive) return;
            _lastPxX = pxX;
            _lastPxY = pxY;
            _lastMonitor = monitor;
            PositionAtPhysicalCursorIfReady();
        });
    }

    private void OnSpotlightDeactivated()
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() => HideOverlay(immediate: false));
    }

    private void OnConfigChanged()
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_service.IsEnabled)
                HideOverlay(immediate: true);
            else if (IsVisible)
                RebuildVisuals(_service.GetConfig());
        });
    }

    private void RebuildVisuals(SpotlightCursorConfig cfg)
    {
        _canvas.Children.Clear();
        double r = Math.Clamp(cfg.RadiusDip, 36.0, 160.0);
        RenderedRadiusDip = r;
        RenderedStyle = cfg.Style;

        double pad = 16.0;
        double size = (r + pad) * 2.0;
        double cx = size * 0.5;
        double cy = size * 0.5;
        Width = size;
        Height = size;
        _canvas.Width = size;
        _canvas.Height = size;

        Color accent = ResolveAccentColor(cfg.AccentHex);

        if (cfg.Style == SpotlightCursorStyle.SpotlightDim)
        {
            var outerGlow = new Ellipse
            {
                Width = r * 2.0 + 18,
                Height = r * 2.0 + 18,
                Fill = new RadialGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(14, accent.R, accent.G, accent.B), 0.0),
                    new GradientStop(Color.FromArgb(46, accent.R, accent.G, accent.B), 0.72),
                    new GradientStop(Color.FromArgb(170, 8, 10, 14), 0.90),
                    new GradientStop(Color.FromArgb(0, 8, 10, 14), 1.0)
                }),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(outerGlow, cx - (r + 9));
            Canvas.SetTop(outerGlow, cy - (r + 9));
            _canvas.Children.Add(outerGlow);
        }
        else if (cfg.Style == SpotlightCursorStyle.Halo)
        {
            var halo = new Ellipse
            {
                Width = r * 2.0 + 14,
                Height = r * 2.0 + 14,
                Fill = new RadialGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(20, accent.R, accent.G, accent.B), 0.0),
                    new GradientStop(Color.FromArgb(95, accent.R, accent.G, accent.B), 0.68),
                    new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 1.0)
                }),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(halo, cx - (r + 7));
            Canvas.SetTop(halo, cy - (r + 7));
            _canvas.Children.Add(halo);
        }

        // Crisp high-visibility primary ring
        var ring = new Ellipse
        {
            Width = r * 1.56,
            Height = r * 1.56,
            Stroke = new SolidColorBrush(Color.FromArgb(235, accent.R, accent.G, accent.B)),
            StrokeThickness = cfg.Style == SpotlightCursorStyle.Ring ? 3.5 : 2.6,
            Fill = Brushes.Transparent,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(ring, cx - ring.Width * 0.5);
        Canvas.SetTop(ring, cy - ring.Height * 0.5);
        _canvas.Children.Add(ring);

        // Subtle inner contrast ring for bright/light wallpapers
        var contrastRing = new Ellipse
        {
            Width = ring.Width - 6,
            Height = ring.Height - 6,
            Stroke = new SolidColorBrush(Color.FromArgb(110, 14, 18, 24)),
            StrokeThickness = 1.2,
            Fill = Brushes.Transparent,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(contrastRing, cx - contrastRing.Width * 0.5);
        Canvas.SetTop(contrastRing, cy - contrastRing.Height * 0.5);
        _canvas.Children.Add(contrastRing);

        if (cfg.ShowCenterReticle)
        {
            var centerDot = new Ellipse
            {
                Width = 10,
                Height = 10,
                Fill = new SolidColorBrush(Color.FromArgb(215, accent.R, accent.G, accent.B)),
                Stroke = new SolidColorBrush(Color.FromArgb(180, 14, 18, 24)),
                StrokeThickness = 1.2,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(centerDot, cx - 5);
            Canvas.SetTop(centerDot, cy - 5);
            _canvas.Children.Add(centerDot);
        }
    }

    private void PositionDipFallback(int pxX, int pxY, MonitorInfoModel monitor, SpotlightCursorConfig cfg)
    {
        double scaleX = monitor.ScaleX > 0 ? monitor.ScaleX : 1.0;
        double scaleY = monitor.ScaleY > 0 ? monitor.ScaleY : 1.0;
        double halfDip = Math.Clamp(cfg.RadiusDip, 36.0, 160.0) + 16.0;
        Left = (pxX / scaleX) - halfDip;
        Top = (pxY / scaleY) - halfDip;
    }

    private void PositionAtPhysicalCursorIfReady()
    {
        if (_lastMonitor is null) return;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var cfg = _service.GetConfig();
        double scaleX = _lastMonitor.ScaleX > 0 ? _lastMonitor.ScaleX : 1.0;
        double scaleY = _lastMonitor.ScaleY > 0 ? _lastMonitor.ScaleY : 1.0;
        double sizeDip = (Math.Clamp(cfg.RadiusDip, 36.0, 160.0) + 16.0) * 2.0;
        int wPx = (int)Math.Round(sizeDip * scaleX);
        int hPx = (int)Math.Round(sizeDip * scaleY);
        int xPx = (int)Math.Round(_lastPxX - wPx * 0.5);
        int yPx = (int)Math.Round(_lastPxY - hPx * 0.5);

        NativeMethods.MoveWindowPhysicalPixels(hwnd, xPx, yPx, wPx, hPx, resize: false, activate: false);
    }

    private Color ResolveAccentColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                if (ColorConverter.ConvertFromString(hex.Trim()) is Color c)
                    return c;
            }
            catch { }
        }
        if (TryFindResource("AccentBrush") is SolidColorBrush scb)
            return scb.Color;
        return Color.FromRgb(181, 245, 162);
    }

    protected override void OnClosed(EventArgs e)
    {
        _service.SpotlightActivated -= OnSpotlightActivated;
        _service.SpotlightPositionUpdated -= OnSpotlightPositionUpdated;
        _service.SpotlightDeactivated -= OnSpotlightDeactivated;
        _service.ConfigChanged -= OnConfigChanged;
        base.OnClosed(e);
    }
}
