using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Wallpaper;

namespace IK4RUS.Desktop.Shell.Wallpaper;

/// <summary>
/// Lightweight procedural WPF wallpaper renderer (Feature #2 — Dynamic Wallpaper).
/// - Renders directly with DrawingContext (zero WebView2, zero external media, bounded 40 particles).
/// - Time-of-day + cached-weather reactive.
/// - Strict FPS cap (5..30 FPS), instant pause (0 ticks/sec) when Gaming/Fullscreen/Hidden/Paused,
///   and crisp static frame rendering when Reduced Motion is active.
/// </summary>
public sealed class DynamicWallpaperCanvas : FrameworkElement, IDisposable
{
    private readonly DispatcherTimer _frameTimer;
    private readonly WeatherService? _weatherService;
    private readonly Func<int>? _fpsCapResolver;

    private DynamicWallpaperParameters _parameters = new(DynamicWallpaperSceneKind.AuroraFlow);
    private DynamicWallpaperFrameState _currentFrame;
    private WeatherSnapshot? _overrideWeather;
    private DateTime? _fixedLocalTime;
    private double _elapsedSeconds;
    private double _pointerX = 0.5;
    private double _pointerY = 0.5;
    private bool _isActive;
    private bool _isPaused;
    private bool _disposed;
    private int _renderedFrameCount;

    public DynamicWallpaperFrameState CurrentFrame => _currentFrame;
    public bool IsTimerRunning => _frameTimer.IsEnabled;
    public bool IsPaused => _isPaused;
    public bool IsActive => _isActive;
    public int RenderedFrameCount => _renderedFrameCount;
    public int EffectiveFps { get; private set; } = 24;

    public DynamicWallpaperCanvas(WeatherService? weatherService = null, Func<int>? fpsCapResolver = null)
    {
        _weatherService = weatherService;
        _fpsCapResolver = fpsCapResolver;
        ClipToBounds = true;

        _frameTimer = new DispatcherTimer(DispatcherPriority.Render);
        _frameTimer.Tick += OnFrameTick;

        _currentFrame = DynamicWallpaperEngine.EvaluateFrame(
            _parameters, DateTime.Now, null, 0.0, 0.5, 0.5, MotionEngine.IsReducedMotionActive);

        IsVisibleChanged += (_, _) => UpdateTimerState();
    }

    public void Configure(DynamicWallpaperParameters parameters, bool activate = true)
    {
        _parameters = parameters;
        _isActive = activate;
        RecomputeEffectiveFps();
        EvaluateAndInvalidate();
        UpdateTimerState();
    }

    public void SetPaused(bool paused)
    {
        if (_isPaused == paused) return;
        _isPaused = paused;
        if (_isPaused)
        {
            _pointerX = 0.5;
            _pointerY = 0.5;
        }
        UpdateTimerState();
    }

    public void SetPointerNormalized(double nx, double ny)
    {
        if (_isPaused || !_parameters.PointerInteractive || MotionEngine.IsReducedMotionActive || _parameters.ReducedMotionStatic)
            return;
        _pointerX = Math.Clamp(nx, 0.0, 1.0);
        _pointerY = Math.Clamp(ny, 0.0, 1.0);
        if (!_frameTimer.IsEnabled)
            EvaluateAndInvalidate();
    }

    /// <summary>
    /// Deterministic rendering hook for synthetic offscreen RenderTargetBitmap tests (zero live timers or OS calls).
    /// </summary>
    public DynamicWallpaperFrameState RenderDeterministicFrame(
        DynamicWallpaperParameters parameters,
        DateTime fixedLocalTime,
        WeatherSnapshot? syntheticWeather,
        double elapsedSeconds,
        double pointerX = 0.5,
        double pointerY = 0.5,
        bool reducedMotion = false)
    {
        _frameTimer.Stop();
        _parameters = parameters;
        _fixedLocalTime = fixedLocalTime;
        _overrideWeather = syntheticWeather;
        _elapsedSeconds = Math.Max(0.0, elapsedSeconds);
        _pointerX = Math.Clamp(pointerX, 0.0, 1.0);
        _pointerY = Math.Clamp(pointerY, 0.0, 1.0);

        _currentFrame = DynamicWallpaperEngine.EvaluateFrame(
            _parameters,
            fixedLocalTime,
            syntheticWeather,
            _elapsedSeconds,
            _pointerX,
            _pointerY,
            reducedMotion);
        InvalidateVisual();
        return _currentFrame;
    }

    public void Stop()
    {
        _isActive = false;
        _frameTimer.Stop();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (ActualWidth > 4 && ActualHeight > 4)
        {
            var pt = e.GetPosition(this);
            SetPointerNormalized(pt.X / ActualWidth, pt.Y / ActualHeight);
        }
    }

    private void OnFrameTick(object? sender, EventArgs e)
    {
        if (_disposed || !_isActive || _isPaused)
        {
            _frameTimer.Stop();
            return;
        }

        if (MotionEngine.IsReducedMotionActive || _parameters.ReducedMotionStatic)
        {
            _frameTimer.Stop();
            EvaluateAndInvalidate();
            return;
        }

        _elapsedSeconds += _frameTimer.Interval.TotalSeconds;
        EvaluateAndInvalidate();
    }

    private void RecomputeEffectiveFps()
    {
        int cap = _fpsCapResolver?.Invoke() ?? 30;
        EffectiveFps = Math.Clamp(Math.Min(_parameters.ClampedFps, Math.Max(5, cap)), 5, 30);
        _frameTimer.Interval = TimeSpan.FromMilliseconds(Math.Round(1000.0 / EffectiveFps));
    }

    private void UpdateTimerState()
    {
        if (_disposed)
        {
            _frameTimer.Stop();
            return;
        }

        bool staticReduced = MotionEngine.IsReducedMotionActive || _parameters.ReducedMotionStatic;
        bool shouldTick = _isActive && !_isPaused && !staticReduced && IsVisible;

        if (shouldTick)
        {
            RecomputeEffectiveFps();
            if (!_frameTimer.IsEnabled)
                _frameTimer.Start();
        }
        else
        {
            if (_frameTimer.IsEnabled)
                _frameTimer.Stop();
        }
    }

    private void EvaluateAndInvalidate()
    {
        var weather = _overrideWeather ?? (_parameters.UseWeatherCache ? _weatherService?.GetCached(_parameters.WeatherCity) : null);
        _currentFrame = DynamicWallpaperEngine.EvaluateFrame(
            _parameters,
            _fixedLocalTime ?? DateTime.Now,
            weather,
            _elapsedSeconds,
            _pointerX,
            _pointerY,
            MotionEngine.IsReducedMotionActive);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth > 1 ? ActualWidth : Width;
        double h = ActualHeight > 1 ? ActualHeight : Height;
        if (double.IsNaN(w) || double.IsNaN(h) || w <= 1 || h <= 1) return;

        var f = _currentFrame;
        var bounds = new Rect(0, 0, w, h);

        // 1. Base time+weather sky gradient
        var skyBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0.0),
            EndPoint = new Point(0.5, 1.0)
        };
        skyBrush.GradientStops.Add(new GradientStop(f.SkyTop, 0.0));
        skyBrush.GradientStops.Add(new GradientStop(f.SkyMiddle, 0.52));
        skyBrush.GradientStops.Add(new GradientStop(f.SkyBottom, 1.0));
        skyBrush.Freeze();
        dc.DrawRectangle(skyBrush, null, bounds);

        // 2. Subtle celestial glow (sun/moon halo)
        double cx = f.CelestialX * w + (f.PointerX - 0.5) * w * 0.03;
        double cy = f.CelestialY * h + (f.PointerY - 0.5) * h * 0.03;
        double haloR = Math.Max(w, h) * 0.34;
        var celestialBrush = new RadialGradientBrush(
            Color.FromArgb(95, f.PrimaryGlow.R, f.PrimaryGlow.G, f.PrimaryGlow.B),
            Color.FromArgb(0, f.PrimaryGlow.R, f.PrimaryGlow.G, f.PrimaryGlow.B));
        celestialBrush.Freeze();
        dc.DrawEllipse(celestialBrush, null, new Point(cx, cy), haloR, haloR * 0.72);

        // 3. Night starfield (bounded, deterministic positions)
        if (f.StarIntensity > 0.05)
        {
            int starCount = Math.Min(DynamicWallpaperEngine.MaxProceduralParticles, 28);
            for (int i = 0; i < starCount; i++)
            {
                double sx = Hash01(i * 17 + 3) * w;
                double sy = Hash01(i * 31 + 7) * h * 0.62;
                double twinkle = 0.65 + 0.35 * Math.Sin(f.PhaseSeconds * (1.2 + Hash01(i) * 1.5) + i);
                byte alpha = (byte)Math.Clamp(f.StarIntensity * twinkle * 185, 0, 220);
                double r = 0.7 + Hash01(i * 13) * 1.1;
                var starBrush = new SolidColorBrush(Color.FromArgb(alpha, 238, 245, 255));
                starBrush.Freeze();
                dc.DrawEllipse(starBrush, null, new Point(sx, sy), r, r);
            }
        }

        // 4. Scene-specific lightweight procedural geometry
        switch (f.Scene)
        {
            case DynamicWallpaperSceneKind.AuroraFlow:
                DrawAuroraRibbons(dc, w, h, f);
                break;
            case DynamicWallpaperSceneKind.SolarHorizon:
                DrawSolarHorizon(dc, w, h, f, cx, cy);
                break;
            case DynamicWallpaperSceneKind.TopographicWave:
                DrawTopographicWaves(dc, w, h, f);
                break;
            case DynamicWallpaperSceneKind.AmbientParticles:
                DrawAmbientParticles(dc, w, h, f);
                break;
            case DynamicWallpaperSceneKind.WeatherAtmosphere:
                DrawAuroraRibbons(dc, w, h, f, opacityScale: 0.55);
                break;
        }

        // 5. Weather atmospheric overlay (clouds, fog, rain streaks, snow flakes, storm pulse)
        DrawWeatherOverlay(dc, w, h, f);

        // 6. Subtle pointer-interactive ambient sheen (zero when paused or reduced motion)
        if (f.PointerInteractiveActive)
        {
            double px = f.PointerX * w;
            double py = f.PointerY * h;
            double pr = Math.Min(w, h) * 0.36;
            var pointerGlow = new RadialGradientBrush(
                Color.FromArgb(46, f.PrimaryGlow.R, f.PrimaryGlow.G, f.PrimaryGlow.B),
                Color.FromArgb(0, f.PrimaryGlow.R, f.PrimaryGlow.G, f.PrimaryGlow.B));
            pointerGlow.Freeze();
            dc.DrawEllipse(pointerGlow, null, new Point(px, py), pr, pr);
        }

        _renderedFrameCount++;
    }

    private static void DrawAuroraRibbons(DrawingContext dc, double w, double h, DynamicWallpaperFrameState f, double opacityScale = 1.0)
    {
        for (int band = 0; band < DynamicWallpaperEngine.MaxProceduralRibbons; band++)
        {
            double baseY = h * (0.24 + band * 0.14);
            double amp = h * (0.045 + band * 0.015);
            double speed = (0.35 + band * 0.16) * (1.0 + f.WindSpeedKmh * 0.006);
            double pointerBend = (f.PointerY - 0.5) * h * 0.06;

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                const int segs = 18;
                for (int s = 0; s <= segs; s++)
                {
                    double nx = s / (double)segs;
                    double x = nx * w;
                    double wave = Math.Sin(nx * Math.PI * (2.2 + band * 0.5) + f.PhaseSeconds * speed + band * 1.4) * amp;
                    double y = baseY + wave + pointerBend * Math.Sin(nx * Math.PI);
                    if (s == 0) ctx.BeginFigure(new Point(x, y), isFilled: true, isClosed: true);
                    else ctx.LineTo(new Point(x, y), isStroked: false, isSmoothJoin: true);
                }
                ctx.LineTo(new Point(w, h), false, false);
                ctx.LineTo(new Point(0, h), false, false);
            }
            geo.Freeze();

            Color col = band % 2 == 0 ? f.PrimaryGlow : f.SecondaryGlow;
            byte aTop = (byte)Math.Clamp((48 - band * 8) * opacityScale, 10, 72);
            var ribbonBrush = new LinearGradientBrush(
                Color.FromArgb(aTop, col.R, col.G, col.B),
                Color.FromArgb(0, col.R, col.G, col.B),
                new Point(0.5, 0),
                new Point(0.5, 1));
            ribbonBrush.Freeze();
            dc.DrawGeometry(ribbonBrush, null, geo);
        }
    }

    private static void DrawSolarHorizon(DrawingContext dc, double w, double h, DynamicWallpaperFrameState f, double cx, double cy)
    {
        double discR = Math.Min(w, h) * 0.095;
        var discBrush = new RadialGradientBrush(
            Color.FromArgb(205, f.PrimaryGlow.R, f.PrimaryGlow.G, f.PrimaryGlow.B),
            Color.FromArgb(30, f.SecondaryGlow.R, f.SecondaryGlow.G, f.SecondaryGlow.B));
        discBrush.Freeze();
        dc.DrawEllipse(discBrush, null, new Point(cx, cy), discR, discR);

        // Layered minimalist horizon hills
        for (int layer = 0; layer < 3; layer++)
        {
            double horizonY = h * (0.64 + layer * 0.11);
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                const int segs = 16;
                for (int s = 0; s <= segs; s++)
                {
                    double nx = s / (double)segs;
                    double ridge = Math.Sin(nx * Math.PI * (1.8 + layer) + layer * 1.1 + f.PhaseSeconds * (0.08 + layer * 0.03)) * h * (0.045 - layer * 0.01);
                    double pxShift = (f.PointerX - 0.5) * (layer + 1) * 10.0;
                    var pt = new Point(nx * w + pxShift, horizonY + ridge);
                    if (s == 0) ctx.BeginFigure(new Point(0, pt.Y), true, true);
                    else ctx.LineTo(pt, false, true);
                }
                ctx.LineTo(new Point(w, h), false, false);
                ctx.LineTo(new Point(0, h), false, false);
            }
            geo.Freeze();
            byte alpha = (byte)(92 + layer * 38);
            var hillBrush = new SolidColorBrush(Color.FromArgb(alpha, (byte)(f.SkyTop.R * 0.6), (byte)(f.SkyTop.G * 0.65), (byte)(f.SkyTop.B * 0.75)));
            hillBrush.Freeze();
            dc.DrawGeometry(hillBrush, null, geo);
        }
    }

    private static void DrawTopographicWaves(DrawingContext dc, double w, double h, DynamicWallpaperFrameState f)
    {
        for (int line = 0; line < 8; line++)
        {
            double baseY = h * (0.16 + line * 0.10);
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                const int segs = 22;
                for (int s = 0; s <= segs; s++)
                {
                    double nx = s / (double)segs;
                    double y = baseY
                        + Math.Sin(nx * Math.PI * 3.0 + f.PhaseSeconds * 0.45 + line * 0.55) * h * 0.028
                        + Math.Cos(nx * Math.PI * 1.5 - f.PhaseSeconds * 0.25 + line) * h * 0.016;
                    var pt = new Point(nx * w, y);
                    if (s == 0) ctx.BeginFigure(pt, isFilled: false, isClosed: false);
                    else ctx.LineTo(pt, isStroked: true, isSmoothJoin: true);
                }
            }
            geo.Freeze();
            Color col = line % 2 == 0 ? f.PrimaryGlow : f.SecondaryGlow;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(72, col.R, col.G, col.B)), 1.25);
            pen.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }
    }

    private static void DrawAmbientParticles(DrawingContext dc, double w, double h, DynamicWallpaperFrameState f)
    {
        int count = DynamicWallpaperEngine.MaxProceduralParticles;
        for (int i = 0; i < count; i++)
        {
            double seedX = Hash01(i * 23 + 11);
            double seedY = Hash01(i * 41 + 5);
            double speed = 0.015 + Hash01(i * 7 + 2) * 0.03;
            double x = ((seedX + f.PhaseSeconds * speed * 0.35 + (f.PointerX - 0.5) * 0.05) % 1.0 + 1.0) % 1.0 * w;
            double y = ((seedY - f.PhaseSeconds * speed) % 1.0 + 1.0) % 1.0 * h;
            double r = 2.0 + Hash01(i * 19) * 6.5;
            Color col = i % 2 == 0 ? f.PrimaryGlow : f.SecondaryGlow;
            byte a = (byte)(36 + Hash01(i * 29) * 70);
            var brush = new SolidColorBrush(Color.FromArgb(a, col.R, col.G, col.B));
            brush.Freeze();
            dc.DrawEllipse(brush, null, new Point(x, y), r, r);
        }
    }

    private static void DrawWeatherOverlay(DrawingContext dc, double w, double h, DynamicWallpaperFrameState f)
    {
        if (f.Weather == DynamicWeatherCondition.Clear) return;

        // Soft drifting cloud / fog wisps
        if (f.Weather is DynamicWeatherCondition.PartlyCloudy or DynamicWeatherCondition.Cloudy or DynamicWeatherCondition.Fog or DynamicWeatherCondition.Storm)
        {
            int cloudCount = f.Weather == DynamicWeatherCondition.PartlyCloudy ? 4 : 7;
            byte cloudAlpha = f.Weather == DynamicWeatherCondition.Fog ? (byte)54 : (byte)36;
            double driftSpeed = 0.012 * (1.0 + f.WindSpeedKmh * 0.025);
            for (int i = 0; i < cloudCount; i++)
            {
                double cx = ((Hash01(i * 37 + 9) + f.PhaseSeconds * driftSpeed) % 1.3 - 0.15) * w;
                double cy = (0.14 + Hash01(i * 53 + 2) * 0.42) * h;
                double rx = w * (0.18 + Hash01(i * 11) * 0.16);
                double ry = h * (0.07 + Hash01(i * 17) * 0.06);
                var cloudBrush = new RadialGradientBrush(
                    Color.FromArgb(cloudAlpha, 224, 232, 242),
                    Color.FromArgb(0, 224, 232, 242));
                cloudBrush.Freeze();
                dc.DrawEllipse(cloudBrush, null, new Point(cx, cy), rx, ry);
            }
        }

        // Bounded rain streaks
        if (f.Weather is DynamicWeatherCondition.Rain or DynamicWeatherCondition.Storm)
        {
            int drops = Math.Min(DynamicWallpaperEngine.MaxProceduralParticles, f.Weather == DynamicWeatherCondition.Storm ? 38 : 28);
            double slant = 4.0 + f.WindSpeedKmh * 0.14;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(88, 178, 222, 252)), 1.0);
            pen.Freeze();
            for (int i = 0; i < drops; i++)
            {
                double sx = Hash01(i * 29 + 3);
                double sy = (Hash01(i * 13 + 7) + f.PhaseSeconds * (0.55 + Hash01(i) * 0.35)) % 1.0;
                double x = sx * w;
                double y = sy * h;
                dc.DrawLine(pen, new Point(x, y), new Point(x - slant, y + 14.0));
            }
        }

        // Bounded snow flakes
        if (f.Weather == DynamicWeatherCondition.Snow)
        {
            int flakes = Math.Min(DynamicWallpaperEngine.MaxProceduralParticles, 32);
            var snowBrush = new SolidColorBrush(Color.FromArgb(148, 236, 246, 255));
            snowBrush.Freeze();
            for (int i = 0; i < flakes; i++)
            {
                double sx = Hash01(i * 19 + 5) + Math.Sin(f.PhaseSeconds * 0.8 + i) * 0.02;
                double sy = (Hash01(i * 31 + 11) + f.PhaseSeconds * (0.08 + Hash01(i) * 0.07)) % 1.0;
                double r = 1.4 + Hash01(i * 7) * 2.2;
                dc.DrawEllipse(snowBrush, null, new Point(((sx % 1.0) + 1.0) % 1.0 * w, sy * h), r, r);
            }
        }
    }

    private static double Hash01(int seed)
    {
        unchecked
        {
            uint x = (uint)seed * 747796405u + 2891336453u;
            x = ((x >> ((int)(x >> 28) + 4)) ^ x) * 277803737u;
            x = (x >> 22) ^ x;
            return (x & 0xFFFF) / 65535.0;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _frameTimer.Stop();
        _frameTimer.Tick -= OnFrameTick;
    }
}
