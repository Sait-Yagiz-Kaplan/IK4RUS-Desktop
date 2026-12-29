using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Performance;

/// <summary>
/// Lightweight non-activating Performance Overlay window (Feature #15).
/// - Strict WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW; ShowActivated = false; Focusable = false.
/// - Optional WS_EX_TRANSPARENT click-through toggled cleanly and reversibly.
/// - Displays real shared SystemMonitorService telemetry &amp; honest FPS scope (never fabricates Game FPS).
/// - Supports headless offscreen ApplySnapshot(..., showWindowOnDesktop: false) rendering checks.
/// </summary>
public sealed class PerformanceOverlayWindow : Window, IDisposable
{
    private readonly Border _cardRoot = new();
    private readonly ScaleTransform _scaleTransform = new(1.0, 1.0);
    private readonly TextBlock _headerTitle = new();
    private readonly TextBlock _modeBadge = new();
    private readonly StackPanel _metricsStack = new();
    private readonly Polyline _cpuSparkline = new();
    private readonly Polyline _gpuSparkline = new();
    private readonly Border _graphHost = new();
    private readonly TextBlock _fpsLine = new();

    private PerformanceOverlaySnapshot? _lastSnapshot;
    private bool _isClickThroughApplied;
    private bool _disposed;

    public bool IsClickThroughApplied => _isClickThroughApplied;
    public string DisplayedFpsText => _fpsLine.Text;
    public int DisplayedMetricRowCount => _metricsStack.Children.Count;
    public bool IsGraphVisible => _graphHost.Visibility == Visibility.Visible;

    public PerformanceOverlayWindow()
    {
        Title = "IK4RUS Performance Overlay";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;

        BuildVisualTree();

        SourceInitialized += (_, _) =>
        {
            ApplyWindowExStyles(_isClickThroughApplied);
        };

        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    private void BuildVisualTree()
    {
        var outer = new Grid { Margin = new Thickness(4), LayoutTransform = _scaleTransform };

        _cardRoot.CornerRadius = new CornerRadius(11);
        _cardRoot.BorderThickness = new Thickness(1);
        _cardRoot.Padding = new Thickness(10, 8, 10, 8);
        _cardRoot.MinWidth = 220;
        _cardRoot.SetResourceReference(Border.BackgroundProperty, "SmokedSurfaceBrush");
        _cardRoot.SetResourceReference(Border.BorderBrushProperty, "SpecularBorderBrush");

        var stack = new StackPanel();

        var hdr = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _headerTitle.FontSize = 10;
        _headerTitle.FontWeight = FontWeights.SemiBold;
        _headerTitle.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _headerTitle.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        Grid.SetColumn(_headerTitle, 0);
        hdr.Children.Add(_headerTitle);

        _modeBadge.FontSize = 9;
        _modeBadge.Margin = new Thickness(8, 0, 0, 0);
        _modeBadge.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _modeBadge.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        Grid.SetColumn(_modeBadge, 1);
        hdr.Children.Add(_modeBadge);

        stack.Children.Add(hdr);
        stack.Children.Add(_metricsStack);

        _fpsLine.FontSize = 10.5;
        _fpsLine.Margin = new Thickness(0, 4, 0, 0);
        _fpsLine.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _fpsLine.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        stack.Children.Add(_fpsLine);

        _graphHost.Height = 30;
        _graphHost.Margin = new Thickness(0, 6, 0, 0);
        _graphHost.CornerRadius = new CornerRadius(6);
        _graphHost.BorderThickness = new Thickness(1);
        _graphHost.Padding = new Thickness(3);
        _graphHost.SetResourceReference(Border.BackgroundProperty, "RecessedBrush");
        _graphHost.SetResourceReference(Border.BorderBrushProperty, "HairlineFaintBrush");

        var graphGrid = new Grid();
        _cpuSparkline.StrokeThickness = 1.4;
        _cpuSparkline.SetResourceReference(Shape.StrokeProperty, "PrimaryAccentBrush");
        _gpuSparkline.StrokeThickness = 1.2;
        _gpuSparkline.Opacity = 0.72;
        _gpuSparkline.SetResourceReference(Shape.StrokeProperty, "SecondaryTextBrush");
        graphGrid.Children.Add(_gpuSparkline);
        graphGrid.Children.Add(_cpuSparkline);
        _graphHost.Child = graphGrid;
        stack.Children.Add(_graphHost);

        _cardRoot.Child = stack;
        outer.Children.Add(_cardRoot);
        Content = outer;
    }

    public void ApplySnapshot(PerformanceOverlaySnapshot snapshot, bool showWindowOnDesktop = false)
    {
        if (_disposed) return;
        _lastSnapshot = snapshot;

        if (!snapshot.IsOverlayVisible)
        {
            HideOverlay();
            return;
        }

        bool tr = LocalizationService.Instance.IsTurkish;
        var cfg = snapshot.Config;
        var tel = snapshot.Telemetry;

        _scaleTransform.ScaleX = cfg.Scale;
        _scaleTransform.ScaleY = cfg.Scale;
        _cardRoot.Opacity = cfg.Opacity;
        _cardRoot.MinWidth = cfg.LayoutMode == OverlayLayoutMode.CompactBar ? 330 : 220;

        _headerTitle.Text = tr ? "IK4RUS PERFORMANS" : "IK4RUS PERFORMANCE";
        _modeBadge.Text = snapshot.Status == PerformanceOverlayStatus.ActiveGamingThrottled
            ? (tr ? "OYUN · DÜŞÜK YÜK" : "GAMING · LOW")
            : (cfg.ClickThrough ? (tr ? "TIKLAMA GEÇİRGEN" : "CLICK-THROUGH") : $"{snapshot.EffectiveRefreshMs}ms");

        _metricsStack.Children.Clear();
        bool compact = cfg.LayoutMode is OverlayLayoutMode.CompactBar or OverlayLayoutMode.MinimalStrip;
        _metricsStack.Orientation = compact ? Orientation.Horizontal : Orientation.Vertical;

        if (tel is null)
        {
            AddRow("STATUS", tr ? "Örnek bekleniyor..." : "Waiting for sample...", compact);
        }
        else
        {
            if (cfg.ShowCpu)
            {
                string freq = cfg.ShowCpuFreq && tel.CpuCurrentMhz.HasValue
                    ? $" · {tel.CpuCurrentMhz.Value / 1000.0:F2} GHz"
                    : string.Empty;
                AddRow("CPU", $"{tel.CpuPercent:F0}%{freq}", compact);
            }

            if (cfg.ShowGpu)
            {
                string gPct = tel.GpuPercent.HasValue ? $"{tel.GpuPercent.Value:F0}%" : (tr ? "Yok" : "N/A");
                string gTemp = cfg.ShowGpuTemp
                    ? $" · {PerformanceOverlayFormatter.FormatTemperature(tel.GpuTempCelsius, cfg.TempUnit, tr)}"
                    : string.Empty;
                AddRow("GPU", $"{gPct}{gTemp}", compact);
            }

            if (cfg.ShowRam)
            {
                AddRow("RAM", $"{PerformanceOverlayFormatter.FormatMemoryPair(tel.RamUsedGiB, tel.RamTotalGiB, cfg.MemoryUnit)} ({tel.RamPercent:F0}%)", compact);
            }

            if (cfg.ShowVram)
            {
                string vramVal = tel.VramAvailable && tel.VramTotalGiB > 0
                    ? (tel.VramUsageAvailable
                        ? PerformanceOverlayFormatter.FormatMemoryPair(tel.VramUsedGiB, tel.VramTotalGiB, cfg.MemoryUnit)
                        : $"{(tr ? "Yok" : "N/A")} / {tel.VramTotalGiB:F1} GiB")
                    : (tr ? "Yok" : "N/A");
                AddRow("VRAM", vramVal, compact);
            }

            if (cfg.ShowDisk && cfg.LayoutMode == OverlayLayoutMode.DetailedCard)
            {
                string dVal = tel.DiskActivityPercent.HasValue
                    ? $"{tel.DiskLabel} {tel.DiskActivityPercent.Value:F0}%"
                    : $"{tel.DiskLabel} {tel.DiskUsedPercent:F0}%";
                AddRow("DISK", dVal, compact);
            }

            if (cfg.ShowNetwork && cfg.LayoutMode == OverlayLayoutMode.DetailedCard)
            {
                string net = $"↓{PerformanceOverlayFormatter.FormatNetworkRate(tel.NetDownKBps, cfg.NetworkUnit)} ↑{PerformanceOverlayFormatter.FormatNetworkRate(tel.NetUpKBps, cfg.NetworkUnit)}";
                AddRow("NET", net, compact);
            }

            if (cfg.ShowOwnProcessMetrics && cfg.LayoutMode == OverlayLayoutMode.DetailedCard)
            {
                AddRow("APP", $"IK4RUS {tel.OwnWorkingSetMiB:F0} MiB · {tel.OwnCpuPercent:F1}%", compact);
            }
        }

        if (cfg.ShowFpsTelemetry)
        {
            _fpsLine.Visibility = Visibility.Visible;
            _fpsLine.Text = $"FPS · {PerformanceOverlayFormatter.FormatFpsReading(snapshot.PresentationTelemetry, tr)}";
        }
        else
        {
            _fpsLine.Visibility = Visibility.Collapsed;
            _fpsLine.Text = string.Empty;
        }

        bool showGraph = cfg.LayoutMode == OverlayLayoutMode.DetailedCard && !snapshot.GraphsSuppressed;
        _graphHost.Visibility = showGraph ? Visibility.Visible : Visibility.Collapsed;
        if (showGraph)
        {
            RenderSparkline(_cpuSparkline, snapshot.CpuHistory, width: 204, height: 22);
            RenderSparkline(_gpuSparkline, snapshot.GpuHistory, width: 204, height: 22);
        }

        Left = snapshot.Placement.LeftDip;
        Top = snapshot.Placement.TopDip;

        IsHitTestVisible = !cfg.ClickThrough;
        _isClickThroughApplied = cfg.ClickThrough;
        ApplyWindowExStyles(cfg.ClickThrough);

        if (showWindowOnDesktop && !IsVisible)
            Show();
    }

    public void HideOverlay()
    {
        if (IsVisible) Hide();
    }

    private void AddRow(string label, string value, bool compact)
    {
        if (compact)
        {
            var pill = new TextBlock
            {
                Text = $"{label} {value}",
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 10, 0)
            };
            pill.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
            pill.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
            _metricsStack.Children.Add(pill);
            return;
        }

        var row = new Grid { Margin = new Thickness(0, 1.5, 0, 1.5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var lbl = new TextBlock { Text = label, FontSize = 10.5 };
        lbl.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        Grid.SetColumn(lbl, 0);

        var val = new TextBlock { Text = value, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right };
        val.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        val.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
        Grid.SetColumn(val, 1);

        row.Children.Add(lbl);
        row.Children.Add(val);
        _metricsStack.Children.Add(row);
    }

    private static void RenderSparkline(Polyline line, IReadOnlyList<double> samples, double width, double height)
    {
        var pts = new PointCollection();
        if (samples is { Count: >= 2 })
        {
            double stepX = width / Math.Max(1, samples.Count - 1);
            for (int i = 0; i < samples.Count; i++)
            {
                double clamped = Math.Clamp(samples[i], 0.0, 100.0);
                double x = i * stepX;
                double y = height - (clamped / 100.0) * height;
                pts.Add(new Point(x, y));
            }
        }
        line.Points = pts;
    }

    private void ApplyWindowExStyles(bool clickThrough)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: true);
        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        int nextStyle = clickThrough
            ? (exStyle | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW)
            : ((exStyle & ~NativeMethods.WS_EX_TRANSPARENT) | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW);
        if (nextStyle != exStyle)
            NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, nextStyle);
    }

    private void OnLanguageChanged()
    {
        if (!_disposed && _lastSnapshot is not null && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(() => ApplySnapshot(_lastSnapshot, showWindowOnDesktop: IsVisible));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        HideOverlay();
    }
}
