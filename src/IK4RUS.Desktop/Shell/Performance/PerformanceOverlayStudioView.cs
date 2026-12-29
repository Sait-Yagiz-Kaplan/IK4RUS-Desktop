using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Performance;

/// <summary>
/// Interactive Settings Studio view for V3.0 Performance Overlay (Feature #15).
/// Independent opt-in OFF default, sensor selection, layout/position/monitor/scale/opacity/refresh/history/units,
/// reversible click-through with explicit recovery button, Gaming Mode policy choice, and honest FPS scope notice.
/// </summary>
public sealed class PerformanceOverlayStudioView : UserControl, IDisposable
{
    private readonly PerformanceOverlayService _service;
    private readonly MonitorService _monitorService;

    private readonly TextBlock _headerText = new();
    private readonly CheckBox _chkEnable = new();
    private readonly ComboBox _cmbLayout = new();
    private readonly ComboBox _cmbPosition = new();
    private readonly ComboBox _cmbMonitor = new();
    private readonly ComboBox _cmbRefresh = new();
    private readonly ComboBox _cmbGamingBehavior = new();

    private readonly Slider _sliderScale = new();
    private readonly TextBlock _lblScale = new();
    private readonly Slider _sliderOpacity = new();
    private readonly TextBlock _lblOpacity = new();
    private readonly Slider _sliderHistory = new();
    private readonly TextBlock _lblHistory = new();

    private readonly CheckBox _chkCpu = new();
    private readonly CheckBox _chkCpuFreq = new();
    private readonly CheckBox _chkGpu = new();
    private readonly CheckBox _chkGpuTemp = new();
    private readonly CheckBox _chkRam = new();
    private readonly CheckBox _chkVram = new();
    private readonly CheckBox _chkDisk = new();
    private readonly CheckBox _chkNetwork = new();
    private readonly CheckBox _chkOwnProcess = new();
    private readonly CheckBox _chkFps = new();
    private readonly CheckBox _chkGraphs = new();
    private readonly CheckBox _chkClickThrough = new();

    private readonly ComboBox _cmbTempUnit = new();
    private readonly ComboBox _cmbMemUnit = new();
    private readonly ComboBox _cmbNetUnit = new();
    private readonly Button _btnRestoreInteractive = new();

    private readonly TextBlock _honestyNoticeText = new();
    private readonly TextBlock _statusText = new();

    private IReadOnlyList<MonitorInfoModel> _monitors = [];
    private bool _loading;
    private bool _disposed;

    public event Action? ConfigUpdated;
    public event Action<string>? NotificationRequested;

    public string StatusSummary => _statusText.Text;
    public string HonestyNotice => _honestyNoticeText.Text;

    public PerformanceOverlayStudioView(PerformanceOverlayService service, MonitorService monitorService)
    {
        _service = service;
        _monitorService = monitorService;

        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "FontSizeBody");

        BuildLayout();
        _service.ConfigChanged += OnServiceChanged;
        _service.SnapshotUpdated += OnSnapshotUpdated;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Refresh();
    }

    private void BuildLayout()
    {
        var root = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };

        _headerText.FontSize = 11;
        _headerText.Margin = new Thickness(0, 0, 0, 6);
        _headerText.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _headerText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        root.Children.Add(_headerText);

        _chkEnable.Margin = new Thickness(0, 0, 0, 8);
        _chkEnable.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkEnable.Checked += (_, _) => ApplyUiToService();
        _chkEnable.Unchecked += (_, _) => ApplyUiToService();
        root.Children.Add(_chkEnable);

        var rowCombos = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _cmbLayout.ItemsSource = Enum.GetValues<OverlayLayoutMode>();
        _cmbPosition.ItemsSource = Enum.GetValues<OverlayCornerPreset>();
        _cmbRefresh.ItemsSource = new[] { 500, 1000, 2000, 3000, 5000 };
        _cmbGamingBehavior.ItemsSource = Enum.GetValues<OverlayGamingModeBehavior>();
        _cmbTempUnit.ItemsSource = Enum.GetValues<OverlayTempUnit>();
        _cmbMemUnit.ItemsSource = Enum.GetValues<OverlayMemoryUnit>();
        _cmbNetUnit.ItemsSource = Enum.GetValues<OverlayNetworkUnit>();

        foreach (var cmb in new[] { _cmbLayout, _cmbPosition, _cmbMonitor, _cmbRefresh, _cmbGamingBehavior })
        {
            cmb.MinWidth = 122;
            cmb.Margin = new Thickness(0, 0, 8, 4);
            cmb.SelectionChanged += (_, _) => ApplyUiToService();
            rowCombos.Children.Add(cmb);
        }
        root.Children.Add(rowCombos);

        var rowSliders = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        ConfigureSlider(_sliderScale, 0.75, 1.50, 0.05, 96);
        ConfigureSlider(_sliderOpacity, 0.45, 1.00, 0.05, 96);
        ConfigureSlider(_sliderHistory, 15, 120, 5, 96);

        AddSliderPair(rowSliders, _sliderScale, _lblScale);
        AddSliderPair(rowSliders, _sliderOpacity, _lblOpacity);
        AddSliderPair(rowSliders, _sliderHistory, _lblHistory);
        root.Children.Add(rowSliders);

        var sensorPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var chk in new[] { _chkCpu, _chkCpuFreq, _chkGpu, _chkGpuTemp, _chkRam, _chkVram, _chkDisk, _chkNetwork, _chkOwnProcess, _chkFps, _chkGraphs })
        {
            chk.Margin = new Thickness(0, 0, 12, 4);
            chk.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
            chk.Checked += (_, _) => ApplyUiToService();
            chk.Unchecked += (_, _) => ApplyUiToService();
            sensorPanel.Children.Add(chk);
        }
        root.Children.Add(sensorPanel);

        var unitAndClickRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var cmb in new[] { _cmbTempUnit, _cmbMemUnit, _cmbNetUnit })
        {
            cmb.MinWidth = 84;
            cmb.Margin = new Thickness(0, 0, 8, 4);
            cmb.SelectionChanged += (_, _) => ApplyUiToService();
            unitAndClickRow.Children.Add(cmb);
        }
        _chkClickThrough.Margin = new Thickness(4, 2, 10, 4);
        _chkClickThrough.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkClickThrough.Checked += (_, _) => ApplyUiToService();
        _chkClickThrough.Unchecked += (_, _) => ApplyUiToService();
        _btnRestoreInteractive.Padding = new Thickness(9, 3, 9, 3);
        _btnRestoreInteractive.Margin = new Thickness(0, 0, 0, 4);
        _btnRestoreInteractive.Click += (_, _) =>
        {
            _service.RestoreInteractiveInput();
            ConfigUpdated?.Invoke();
            Refresh();
        };
        unitAndClickRow.Children.Add(_chkClickThrough);
        unitAndClickRow.Children.Add(_btnRestoreInteractive);
        root.Children.Add(unitAndClickRow);

        _honestyNoticeText.FontSize = 11;
        _honestyNoticeText.TextWrapping = TextWrapping.Wrap;
        _honestyNoticeText.Margin = new Thickness(0, 0, 0, 6);
        _honestyNoticeText.SetResourceReference(TextBlock.ForegroundProperty, "InactiveBrush");
        root.Children.Add(_honestyNoticeText);

        _statusText.FontSize = 11;
        _statusText.TextWrapping = TextWrapping.Wrap;
        _statusText.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_statusText);

        Shell.DesktopCanvas.WidgetUiFactory.ApplyStudioControlStyles(root);
        Content = root;
    }

    private void ConfigureSlider(Slider slider, double min, double max, double tick, double width)
    {
        slider.Minimum = min;
        slider.Maximum = max;
        slider.TickFrequency = tick;
        slider.IsSnapToTickEnabled = true;
        slider.Width = width;
        slider.VerticalAlignment = VerticalAlignment.Center;
        slider.ValueChanged += (_, _) => ApplyUiToService();
    }

    private static void AddSliderPair(WrapPanel host, Slider slider, TextBlock label)
    {
        label.FontSize = 11;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(6, 0, 12, 4);
        label.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        host.Children.Add(slider);
        host.Children.Add(label);
    }

    public void Refresh()
    {
        if (_disposed) return;
        _loading = true;
        try
        {
            bool tr = LocalizationService.Instance.IsTurkish;
            var cfg = _service.GetConfig();
            var snap = _service.GetSnapshot();
            _monitors = _monitorService.GetMonitors();

            _headerText.Text = tr
                ? "V3.0 PERFORMANS KATMANI (PERFORMANCE OVERLAY) · ORTAK SENSÖR HUD"
                : "V3.0 PERFORMANCE OVERLAY · SHARED SENSOR HUD";

            _chkEnable.Content = tr
                ? "Performans Katmanı Etkin (Varsayılan KAPALI · Tek ortak SystemMonitorService akışı)"
                : "Enable Performance Overlay (Default OFF · Single shared SystemMonitorService stream)";
            _chkEnable.IsChecked = cfg.Enabled;

            _cmbLayout.SelectedItem = cfg.LayoutMode;
            _cmbPosition.SelectedItem = cfg.Position;
            _cmbRefresh.SelectedItem = new[] { 500, 1000, 2000, 3000, 5000 }
                .OrderBy(v => Math.Abs(v - cfg.RefreshIntervalMs)).First();
            _cmbGamingBehavior.SelectedItem = cfg.GamingModeBehavior;

            var monItems = new List<string> { tr ? "Birincil Monitör" : "Primary Monitor" };
            monItems.AddRange(_monitors.Select(m => m.DeviceName));
            _cmbMonitor.ItemsSource = monItems;
            int monIdx = string.IsNullOrWhiteSpace(cfg.TargetMonitorDevice)
                ? 0
                : Math.Max(0, monItems.FindIndex(x => x.Equals(cfg.TargetMonitorDevice, StringComparison.OrdinalIgnoreCase)));
            _cmbMonitor.SelectedIndex = monIdx;

            _sliderScale.Value = cfg.Scale;
            _lblScale.Text = tr ? $"Ölçek: {cfg.Scale:F2}x" : $"Scale: {cfg.Scale:F2}x";
            _sliderOpacity.Value = cfg.Opacity;
            _lblOpacity.Text = tr ? $"Opaklık: {(int)Math.Round(cfg.Opacity * 100)}%" : $"Opacity: {(int)Math.Round(cfg.Opacity * 100)}%";
            _sliderHistory.Value = cfg.HistoryCapacity;
            _lblHistory.Text = tr ? $"Geçmiş: {cfg.HistoryCapacity}" : $"History: {cfg.HistoryCapacity}";

            _chkCpu.Content = "CPU %"; _chkCpu.IsChecked = cfg.ShowCpu;
            _chkCpuFreq.Content = tr ? "CPU GHz" : "CPU Freq"; _chkCpuFreq.IsChecked = cfg.ShowCpuFreq;
            _chkGpu.Content = "GPU %"; _chkGpu.IsChecked = cfg.ShowGpu;
            _chkGpuTemp.Content = tr ? "GPU Sıcaklık" : "GPU Temp"; _chkGpuTemp.IsChecked = cfg.ShowGpuTemp;
            _chkRam.Content = "RAM"; _chkRam.IsChecked = cfg.ShowRam;
            _chkVram.Content = "VRAM"; _chkVram.IsChecked = cfg.ShowVram;
            _chkDisk.Content = tr ? "Disk" : "Disk"; _chkDisk.IsChecked = cfg.ShowDisk;
            _chkNetwork.Content = tr ? "Ağ" : "Network"; _chkNetwork.IsChecked = cfg.ShowNetwork;
            _chkOwnProcess.Content = tr ? "IK4RUS Süreç" : "App Metrics"; _chkOwnProcess.IsChecked = cfg.ShowOwnProcessMetrics;
            _chkFps.Content = "FPS"; _chkFps.IsChecked = cfg.ShowFpsTelemetry;
            _chkGraphs.Content = tr ? "Grafik" : "Graphs"; _chkGraphs.IsChecked = cfg.ShowGraphs;

            _cmbTempUnit.SelectedItem = cfg.TempUnit;
            _cmbMemUnit.SelectedItem = cfg.MemoryUnit;
            _cmbNetUnit.SelectedItem = cfg.NetworkUnit;

            _chkClickThrough.Content = tr ? "Tıklama geçirgen (isteğe bağlı)" : "Click-through (optional)";
            _chkClickThrough.IsChecked = cfg.ClickThrough;
            _btnRestoreInteractive.Content = tr ? "Etkileşimi Geri Al" : "Restore Interactive";
            _btnRestoreInteractive.IsEnabled = cfg.ClickThrough;

            _honestyNoticeText.Text = tr
                ? "FPS Dürüstlüğü: Oyun sürecine enjeksiyon, kanca (hook), sürücü veya yönetici izni kullanılmaz. Desteklenen sunum telemetrisi yoksa FPS açıkça 'Desteklenmiyor (N/A)' gösterilir; WPF UI kare hızı asla oyun FPS'i gibi sunulmaz."
                : "FPS Honesty: Zero game injection, hooks, drivers, or admin privileges. When no supported non-intrusive presentation telemetry is available, FPS explicitly shows 'Unavailable (N/A)' — WPF UI ticks are never presented as game FPS.";

            _statusText.Text = tr
                ? $"Durum: {snap.Status} · Monitör: {snap.Placement.ResolvedMonitorDevice}{(snap.Placement.UsedMonitorFallback ? " (yedek)" : "")} · Yenileme: {snap.EffectiveRefreshMs}ms · FPS Kapsamı: {snap.PresentationTelemetry.Scope}"
                : $"Status: {snap.Status} · Monitor: {snap.Placement.ResolvedMonitorDevice}{(snap.Placement.UsedMonitorFallback ? " (fallback)" : "")} · Refresh: {snap.EffectiveRefreshMs}ms · FPS Scope: {snap.PresentationTelemetry.Scope}";

            AutomationProperties.SetName(_chkEnable, (string)_chkEnable.Content);
            AutomationProperties.SetName(_btnRestoreInteractive, (string)_btnRestoreInteractive.Content);
        }
        finally
        {
            _loading = false;
        }
    }

    private void ApplyUiToService()
    {
        if (_loading || _disposed) return;
        var cfg = _service.GetConfig();
        cfg.Enabled = _chkEnable.IsChecked == true;
        if (_cmbLayout.SelectedItem is OverlayLayoutMode lm) cfg.LayoutMode = lm;
        if (_cmbPosition.SelectedItem is OverlayCornerPreset pos) cfg.Position = pos;
        if (_cmbRefresh.SelectedItem is int ms) cfg.RefreshIntervalMs = ms;
        if (_cmbGamingBehavior.SelectedItem is OverlayGamingModeBehavior gmb) cfg.GamingModeBehavior = gmb;
        cfg.TargetMonitorDevice = _cmbMonitor.SelectedIndex > 0 && _cmbMonitor.SelectedItem is string dev ? dev : string.Empty;

        cfg.Scale = _sliderScale.Value;
        cfg.Opacity = _sliderOpacity.Value;
        cfg.HistoryCapacity = (int)Math.Round(_sliderHistory.Value);

        cfg.ShowCpu = _chkCpu.IsChecked == true;
        cfg.ShowCpuFreq = _chkCpuFreq.IsChecked == true;
        cfg.ShowGpu = _chkGpu.IsChecked == true;
        cfg.ShowGpuTemp = _chkGpuTemp.IsChecked == true;
        cfg.ShowRam = _chkRam.IsChecked == true;
        cfg.ShowVram = _chkVram.IsChecked == true;
        cfg.ShowDisk = _chkDisk.IsChecked == true;
        cfg.ShowNetwork = _chkNetwork.IsChecked == true;
        cfg.ShowOwnProcessMetrics = _chkOwnProcess.IsChecked == true;
        cfg.ShowFpsTelemetry = _chkFps.IsChecked == true;
        cfg.ShowGraphs = _chkGraphs.IsChecked == true;
        cfg.ClickThrough = _chkClickThrough.IsChecked == true;

        if (_cmbTempUnit.SelectedItem is OverlayTempUnit tu) cfg.TempUnit = tu;
        if (_cmbMemUnit.SelectedItem is OverlayMemoryUnit mu) cfg.MemoryUnit = mu;
        if (_cmbNetUnit.SelectedItem is OverlayNetworkUnit nu) cfg.NetworkUnit = nu;

        _service.UpdateConfig(cfg);
        ConfigUpdated?.Invoke();
        bool tr = LocalizationService.Instance.IsTurkish;
        NotificationRequested?.Invoke(cfg.Enabled
            ? (tr ? "Performans Katmanı güncellendi" : "Performance Overlay updated")
            : (tr ? "Performans Katmanı kapatıldı" : "Performance Overlay disabled"));
        Refresh();
    }

    private void OnServiceChanged()
    {
        if (!_disposed && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(Refresh);
    }

    private void OnSnapshotUpdated(PerformanceOverlaySnapshot _)
    {
        if (!_disposed && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(Refresh);
    }

    private void OnLanguageChanged()
    {
        if (!_disposed && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(Refresh);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _service.ConfigChanged -= OnServiceChanged;
        _service.SnapshotUpdated -= OnSnapshotUpdated;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
