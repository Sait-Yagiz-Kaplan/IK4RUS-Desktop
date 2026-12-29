using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.DesktopCanvas;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Wallpaper;

namespace IK4RUS.Desktop.Shell.Wallpaper;

/// <summary>
/// Controlled, reusable WPF wallpaper renderer supporting Static, Animated GIF, Slideshow,
/// Time-of-Day, and local Video (always muted by default), with Fill/Fit/Stretch/Center scaling,
/// subtle parallax, FPS limiting, and instant pause/resume on fullscreen/Gaming/screen-off.
/// Used both inside the in-app Wallpaper Studio preview and inside optional desktop-layer hosts.
/// </summary>
public sealed class WallpaperRenderSurface : Grid, IDisposable
{
    private readonly Image _imageLayer;
    private readonly MediaElement _videoLayer;
    private readonly DynamicWallpaperCanvas _dynamicLayer;
    private readonly TranslateTransform _parallaxTransform;
    private readonly ScaleTransform _overscanTransform;
    private readonly DispatcherTimer _slideshowTimer;
    private readonly DispatcherTimer _gifTimer;

    private MonitorWallpaperConfig _config = new();
    private BitmapFrame[]? _gifFrames;
    private int _gifFrameIndex;
    private bool _isPaused;
    private bool _disposed;
    private string? _activeMediaPath;

    public WallpaperKind ActiveKind => _config.Kind;
    public bool IsPaused => _isPaused;
    public bool IsVideoAudioMuted => _videoLayer.IsMuted;
    public Stretch CurrentStretch => _imageLayer.Stretch;
    public string? ActiveMediaPath => _activeMediaPath;
    public double ParallaxOffsetX => _parallaxTransform.X;
    public double ParallaxOffsetY => _parallaxTransform.Y;
    public DynamicWallpaperCanvas DynamicCanvas => _dynamicLayer;

    /// <summary>
    /// Optional decode width cap for compact in-app previews (0 = full native resolution for desktop hosts).
    /// </summary>
    public int MaxDecodeWidth { get; set; }

    public WallpaperRenderSurface(WeatherService? weatherService = null, Func<int>? fpsCapResolver = null)
    {
        ClipToBounds = true;
        Background = Brushes.Transparent;

        _parallaxTransform = new TranslateTransform(0, 0);
        _overscanTransform = new ScaleTransform(1.0, 1.0);
        var tg = new TransformGroup();
        tg.Children.Add(_overscanTransform);
        tg.Children.Add(_parallaxTransform);

        _dynamicLayer = new DynamicWallpaperCanvas(weatherService, fpsCapResolver)
        {
            Visibility = Visibility.Collapsed
        };

        _imageLayer = new Image
        {
            Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = tg,
            Visibility = Visibility.Collapsed
        };

        _videoLayer = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Manual,
            Stretch = Stretch.UniformToFill,
            IsMuted = true, // Strictly muted by default (Section 12)
            Volume = 0.0,
            ScrubbingEnabled = true,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = tg,
            Visibility = Visibility.Collapsed
        };
        _videoLayer.MediaEnded += (_, _) =>
        {
            if (!_disposed && !_isPaused && _config.Kind == WallpaperKind.Video)
            {
                _videoLayer.Position = TimeSpan.Zero;
                _videoLayer.Play();
            }
        };

        Children.Add(_dynamicLayer);
        Children.Add(_imageLayer);
        Children.Add(_videoLayer);

        _slideshowTimer = new DispatcherTimer(DispatcherPriority.Background);
        _gifTimer = new DispatcherTimer(DispatcherPriority.Render);
        _gifTimer.Tick += OnGifTick;
    }

    public WallpaperValidationResult ApplyConfig(MonitorWallpaperConfig config, WallpaperStudioController? controller = null, TimeOnly? localTime = null)
    {
        StopActivePlayback();
        _config = config.Clone();

        var stretch = WallpaperMediaValidator.ParseFitMode(_config.FitMode);
        _imageLayer.Stretch = stretch;
        _videoLayer.Stretch = stretch;
        _videoLayer.IsMuted = _config.AudioMuted;
        _videoLayer.Volume = _config.AudioMuted ? 0.0 : 0.35;

        double scale = _config.EnableSubtleParallax && !MotionEngine.IsReducedMotionActive ? WallpaperParallaxCalculator.OverscanScale : 1.0;
        _overscanTransform.ScaleX = scale;
        _overscanTransform.ScaleY = scale;
        _parallaxTransform.X = 0;
        _parallaxTransform.Y = 0;

        if (_config.Kind == WallpaperKind.WindowsNative)
        {
            _activeMediaPath = null;
            return new WallpaperValidationResult(true, WallpaperKind.WindowsNative, "OK",
                "Mevcut Windows duvar kâğıdı korunuyor.", "Existing Windows wallpaper preserved.");
        }

        var check = WallpaperMediaValidator.ValidateConfig(_config);
        if (!check.IsValid)
            return check;

        switch (_config.Kind)
        {
            case WallpaperKind.StaticImage:
                LoadStaticImage(_config.SourcePath);
                break;

            case WallpaperKind.TimeOfDay:
                string? todPath = controller is not null
                    ? controller.ResolveEffectiveImagePath(_config, localTime)
                    : _config.TimeOfDayPaths.Values.FirstOrDefault(File.Exists);
                if (!string.IsNullOrWhiteSpace(todPath))
                    LoadStaticImage(todPath);
                break;

            case WallpaperKind.Slideshow:
                string? firstSlide = controller is not null
                    ? controller.ResolveEffectiveImagePath(_config)
                    : WallpaperMediaValidator.EnumerateSlideshowImages(_config.SourcePath).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(firstSlide))
                    LoadStaticImage(firstSlide);
                _slideshowTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(_config.SlideshowIntervalSeconds, 5, 86400));
                _slideshowTimer.Tick -= OnSlideshowTick;
                _slideshowTimer.Tag = controller;
                _slideshowTimer.Tick += OnSlideshowTick;
                if (!_isPaused) _slideshowTimer.Start();
                break;

            case WallpaperKind.AnimatedGif:
                LoadAnimatedGif(_config.SourcePath, controller?.EffectiveFpsCap(_config) ?? _config.MaxFps);
                break;

            case WallpaperKind.Video:
                LoadVideo(_config.SourcePath);
                break;

            case WallpaperKind.DynamicProcedural:
                _imageLayer.Visibility = Visibility.Collapsed;
                _videoLayer.Visibility = Visibility.Collapsed;
                _dynamicLayer.Visibility = Visibility.Visible;
                _dynamicLayer.SetPaused(_isPaused);
                _dynamicLayer.Configure(DynamicWallpaperParameters.FromConfig(_config), activate: true);
                _activeMediaPath = $"dynamic://{_config.DynamicSceneId}";
                break;
        }

        return check;
    }

    public void SetPaused(bool paused)
    {
        if (_isPaused == paused) return;
        _isPaused = paused;

        if (_isPaused)
        {
            _gifTimer.Stop();
            _slideshowTimer.Stop();
            _dynamicLayer.SetPaused(true);
            if (_config.Kind == WallpaperKind.Video)
            {
                try { _videoLayer.Pause(); } catch { }
            }
            _parallaxTransform.X = 0;
            _parallaxTransform.Y = 0;
        }
        else
        {
            if (_config.Kind == WallpaperKind.DynamicProcedural)
                _dynamicLayer.SetPaused(false);
            else if (_config.Kind == WallpaperKind.AnimatedGif && _gifFrames is { Length: > 1 })
                _gifTimer.Start();
            else if (_config.Kind == WallpaperKind.Slideshow)
                _slideshowTimer.Start();
            else if (_config.Kind == WallpaperKind.Video && _videoLayer.Source is not null)
            {
                try { _videoLayer.Play(); } catch { }
            }
        }
    }

    public void UpdateParallax(double normalizedCursorX, double normalizedCursorY)
    {
        if (_config.Kind == WallpaperKind.DynamicProcedural)
            _dynamicLayer.SetPointerNormalized(normalizedCursorX, normalizedCursorY);

        var (ox, oy) = WallpaperParallaxCalculator.ComputeOffset(
            normalizedCursorX, normalizedCursorY,
            _config.EnableSubtleParallax, _isPaused, MotionEngine.IsReducedMotionActive);
        _parallaxTransform.X = ox;
        _parallaxTransform.Y = oy;
    }

    private void LoadStaticImage(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            if (MaxDecodeWidth > 0)
                bmp.DecodePixelWidth = MaxDecodeWidth;
            bmp.StreamSource = fs;
            bmp.EndInit();
            bmp.Freeze();

            _imageLayer.Source = bmp;
            _imageLayer.Visibility = Visibility.Visible;
            _videoLayer.Visibility = Visibility.Collapsed;
            _activeMediaPath = path;
        }
        catch { }
    }

    private void LoadAnimatedGif(string path, int maxFps)
    {
        if (!File.Exists(path)) return;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var decoder = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            _gifFrames = decoder.Frames.ToArray();
            foreach (var f in _gifFrames)
                if (f.CanFreeze) f.Freeze();

            _gifFrameIndex = 0;
            if (_gifFrames.Length > 0)
            {
                _imageLayer.Source = _gifFrames[0];
                _imageLayer.Visibility = Visibility.Visible;
                _videoLayer.Visibility = Visibility.Collapsed;
                _activeMediaPath = path;
            }

            int clampedFps = Math.Clamp(maxFps <= 0 ? 15 : maxFps, 10, 60);
            _gifTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(16, 1000.0 / clampedFps));
            if (_gifFrames.Length > 1 && !_isPaused)
                _gifTimer.Start();
        }
        catch { }
    }

    private void LoadVideo(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            _imageLayer.Visibility = Visibility.Collapsed;
            _videoLayer.Visibility = Visibility.Visible;
            _videoLayer.IsMuted = _config.AudioMuted;
            _videoLayer.Volume = _config.AudioMuted ? 0.0 : 0.35;
            _videoLayer.Source = new Uri(Path.GetFullPath(path), UriKind.Absolute);
            _activeMediaPath = path;
            if (!_isPaused)
                _videoLayer.Play();
        }
        catch { }
    }

    private void OnGifTick(object? sender, EventArgs e)
    {
        if (_disposed || _isPaused || _gifFrames is null || _gifFrames.Length == 0) return;
        _gifFrameIndex = (_gifFrameIndex + 1) % _gifFrames.Length;
        _imageLayer.Source = _gifFrames[_gifFrameIndex];
    }

    private void OnSlideshowTick(object? sender, EventArgs e)
    {
        if (_disposed || _isPaused || _config.Kind != WallpaperKind.Slideshow) return;
        if (_slideshowTimer.Tag is WallpaperStudioController ctrl)
        {
            string? next = ctrl.AdvanceSlideshow(_config);
            if (!string.IsNullOrWhiteSpace(next))
                LoadStaticImage(next);
        }
    }

    public void StopActivePlayback()
    {
        _gifTimer.Stop();
        _slideshowTimer.Stop();
        _dynamicLayer.Stop();
        _dynamicLayer.Visibility = Visibility.Collapsed;
        _gifFrames = null;
        _imageLayer.Source = null;
        _imageLayer.Visibility = Visibility.Collapsed;
        try
        {
            _videoLayer.Stop();
            _videoLayer.Close();
            _videoLayer.Source = null;
        }
        catch { }
        _videoLayer.Visibility = Visibility.Collapsed;
        _activeMediaPath = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopActivePlayback();
        _dynamicLayer.Dispose();
    }
}

/// <summary>
/// Safe desktop-layer wallpaper host window (one per explicitly opted-in monitor).
/// Hosted non-destructively behind apps via DesktopLayerHost (click-through, Alt+Tab/Taskbar excluded,
/// Explorer restart safe) so Windows' native wallpaper is preserved and restored cleanly on exit.
/// </summary>
public sealed class WallpaperSurfaceWindow : Window, IDisposable
{
    private readonly DesktopLayerHost _layerHost;
    private readonly WallpaperRenderSurface _surface;
    private bool _disposed;

    public string MonitorDevice { get; }
    public WallpaperRenderSurface Surface => _surface;
    public DesktopHostDiagnostics HostDiagnostics => _layerHost.GetDiagnostics();

    public WallpaperSurfaceWindow(MonitorInfoModel monitor, WeatherService? weatherService = null, Func<int>? fpsCapResolver = null)
    {
        MonitorDevice = monitor.DeviceName;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = false;
        Background = Brushes.Black;

        Left = monitor.DipLeft;
        Top = monitor.DipTop;
        Width = Math.Max(320, monitor.DipWidth);
        Height = Math.Max(240, monitor.DipHeight);

        _surface = new WallpaperRenderSurface(weatherService, fpsCapResolver);
        Content = _surface;
        _layerHost = new DesktopLayerHost(this);
        SourceInitialized += (_, _) => _layerHost.Attach(initialEditMode: false, clickThrough: true);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _surface.Dispose();
        _layerHost.Dispose();
        try { Close(); } catch { }
    }
}

/// <summary>
/// Per-monitor Wallpaper Studio host manager.
/// Strictly refuses to spawn desktop wallpaper surfaces unless the user explicitly opted in
/// (UserExplicitlyEnabledLive == true and Kind != WindowsNative), and cleanly restores the
/// desktop on exit by closing all overlay surfaces without modifying Windows' native wallpaper.
/// </summary>
public sealed class WallpaperHostManager : IDisposable
{
    private readonly WallpaperStudioController _controller;
    private readonly MonitorService _monitorService;
    private readonly WeatherService? _weatherService;
    private readonly Dictionary<string, WallpaperSurfaceWindow> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public int ActiveSurfaceCount => _hosts.Count;

    public WallpaperHostManager(WallpaperStudioController controller, MonitorService monitorService, WeatherService? weatherService = null)
    {
        _controller = controller;
        _monitorService = monitorService;
        _weatherService = weatherService;
        _controller.MonitorWallpaperApplied += OnMonitorWallpaperApplied;
        _controller.PauseStateChanged += OnPauseStateChanged;
    }

    private void OnMonitorWallpaperApplied(string monitorDevice, MonitorWallpaperConfig config)
    {
        if (_disposed) return;
        if (!WallpaperStudioController.CanActivateSurface(config))
        {
            CloseHostForMonitor(monitorDevice);
            return;
        }

        var mon = _monitorService.GetMonitors().FirstOrDefault(m => m.DeviceName.Equals(monitorDevice, StringComparison.OrdinalIgnoreCase));
        if (mon is null) return;

        if (!_hosts.TryGetValue(monitorDevice, out var host))
        {
            host = new WallpaperSurfaceWindow(mon, _weatherService, () => _controller.EffectiveFpsCap(config));
            _hosts[monitorDevice] = host;
            host.Show();
        }
        host.Surface.SetPaused(_controller.IsPaused);
        host.Surface.ApplyConfig(config, _controller);
    }

    private void OnPauseStateChanged(bool paused)
    {
        foreach (var host in _hosts.Values)
            host.Surface.SetPaused(paused);
    }

    public void CloseHostForMonitor(string monitorDevice)
    {
        if (_hosts.Remove(monitorDevice, out var host))
            host.Dispose();
    }

    public void RestoreAllToWindowsNative()
    {
        foreach (var key in _hosts.Keys.ToList())
            CloseHostForMonitor(key);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _controller.MonitorWallpaperApplied -= OnMonitorWallpaperApplied;
        _controller.PauseStateChanged -= OnPauseStateChanged;
        RestoreAllToWindowsNative();
    }
}
