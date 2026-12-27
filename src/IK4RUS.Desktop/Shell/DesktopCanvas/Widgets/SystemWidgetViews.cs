using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.ControlCenter;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Controls;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Shell.DynamicCore;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Shell.DesktopCanvas;

// ==================== 09 — SYSTEM MONITOR (CPU/GPU/RAM/VRAM/TEMP/UPTIME + MINI SPARKLINES + CHIPS) ====================
internal sealed class SystemMonitorWidgetView : IWidgetView
{
    private readonly StackPanel _root = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly DockPanel _headerRow = new() { LastChildFill = false };
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _toggleGpuBtn;
    private readonly TextBlock _body = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 11.5, Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap };
    private readonly SparklineGraphControl _cpuSpark = new() { Height = 26, MaxValue = 100.0, Margin = new Thickness(0, 2, 0, 2) };
    private readonly Queue<double> _cpuHistory = new(32);
    private readonly IDisposable _sub;
    private readonly string _id;
    private bool _showExtended = true;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "system-monitor";
    public FrameworkElement RootElement => _root;

    public SystemMonitorWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _header.Text = WidgetUiFactory.L("SİSTEM MONİTÖRÜ", "SYSTEM MONITOR");
        _toggleGpuBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Detay", "Details"), null, 9.5);
        _toggleGpuBtn.Click += (_, _) => { _showExtended = !_showExtended; WidgetUiFactory.StyleButton(_toggleGpuBtn, _theme, isActive: _showExtended); };

        DockPanel.SetDock(_header, Dock.Left);
        DockPanel.SetDock(_toggleGpuBtn, Dock.Right);
        _headerRow.Children.Add(_header);
        _headerRow.Children.Add(_toggleGpuBtn);

        _body.Text = "CPU --% · GPU --%\nRAM --/-- GiB";
        _root.Children.Add(_headerRow);
        _root.Children.Add(_body);
        _root.Children.Add(_cpuSpark);

        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        _sub = hub.Telemetry.Subscribe(_id, s => _root.Dispatcher.BeginInvoke(() =>
        {
            if (_cpuHistory.Count >= 32) _cpuHistory.Dequeue();
            _cpuHistory.Enqueue(Math.Clamp(s.CpuPercent, 0, 100));
            _cpuSpark.UpdateSamples(_cpuHistory.ToList());

            string cpuMhz = s.CpuCurrentMhz.HasValue ? $" ({s.CpuCurrentMhz.Value / 1000.0:F2}GHz)" : "";
            string gpu = s.GpuPercent.HasValue ? $"{s.GpuPercent.Value:F0}%" : "--";
            string temp = s.GpuTempCelsius.HasValue ? $" {s.GpuTempCelsius.Value:F0}°C" : "";
            string vram = s.VramUsageAvailable ? $"{s.VramUsedGiB:F1}/{s.VramTotalGiB:F1}G" : $"--/{s.VramTotalGiB:F1}G";
            string sharedVram = s.SharedVramTotalGiB > 0
                ? (s.SharedVramUsageAvailable ? $" · Shd {s.SharedVramUsedGiB:F1}/{s.SharedVramTotalGiB:F1}G" : $" · Shd --/{s.SharedVramTotalGiB:F1}G")
                : "";
            string diskAct = s.DiskActivityPercent.HasValue ? $" · Disk {Math.Clamp((int)Math.Round(s.DiskActivityPercent.Value), 0, 100)}%" : "";
            string ownMem = s.OwnWorkingSetMiB > 0 ? $" · IK4RUS {s.OwnWorkingSetMiB:F0}M" : "";
            _body.Text = _showExtended
                ? $"CPU {s.CpuPercent:F0}%{cpuMhz} · GPU {gpu}{temp}\nRAM {s.RamUsedGiB:F1}/{s.RamTotalGiB:F1}G · VRAM {vram}\nUp {s.Uptime.TotalHours:F1}h{sharedVram}{diskAct}{ownMem}"
                : $"CPU {s.CpuPercent:F0}% · RAM {s.RamUsedGiB:F1}/{s.RamTotalGiB:F1}G";
        }), TimeSpan.FromMilliseconds(config.RefreshIntervalMs));
    }

    public void ApplyConfig(WidgetInstanceConfig config) => _body.FontSize = 12 * config.FontSizeScale;

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        _body.Foreground = _theme.PrimaryText;
        _cpuSpark.LineBrush = _theme.Accent;
        WidgetUiFactory.StyleButton(_toggleGpuBtn, _theme, isActive: _showExtended);
    }

    public void Pause() { }
    public void Resume() { }
    public void Dispose() => _sub.Dispose();
}


// ==================== 10 — NETWORK (SPEEDS, ADAPTER SELECTOR, SESSION TOTALS, MINI GRAPH) ====================
internal sealed class NetworkWidgetView : IWidgetView
{
    private readonly StackPanel _root = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly DockPanel _topRow = new() { LastChildFill = false };
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _adapterCombo = new() { MaxWidth = 118, FontSize = 9.5, Padding = new Thickness(4, 1, 4, 1) };
    private readonly TextBlock _speeds = new() { Text = "↓ 0 B/s  ↑ 0 B/s", FontFamily = WidgetUiFactory.MonoFont, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2) };
    private readonly TextBlock _totals = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10 };
    private readonly SparklineGraphControl _graph = new() { Height = 24, MaxValue = 512.0, Margin = new Thickness(0, 4, 0, 0) };
    private readonly NetworkWidgetTracker _tracker = new();
    private readonly IDisposable _sub;
    private readonly string _id;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "network";
    public FrameworkElement RootElement => _root;

    public NetworkWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _header.Text = WidgetUiFactory.L("AĞ TRAFİĞİ", "NETWORK");

        var adapters = NetworkWidgetTracker.GetAvailableAdapters();
        foreach (var a in adapters) _adapterCombo.Items.Add(a.Name);
        if (_adapterCombo.Items.Count > 0) _adapterCombo.SelectedIndex = 0;
        _adapterCombo.SelectionChanged += (_, _) =>
        {
            if (_adapterCombo.SelectedIndex >= 0 && _adapterCombo.SelectedIndex < adapters.Count)
                _tracker.SelectedAdapterId = adapters[_adapterCombo.SelectedIndex].Id;
        };

        DockPanel.SetDock(_header, Dock.Left);
        DockPanel.SetDock(_adapterCombo, Dock.Right);
        _topRow.Children.Add(_header);
        if (_adapterCombo.Items.Count > 0) _topRow.Children.Add(_adapterCombo);

        _root.Children.Add(_topRow);
        _root.Children.Add(_speeds);
        _root.Children.Add(_totals);
        _root.Children.Add(_graph);

        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        _sub = hub.Telemetry.Subscribe(_id, s => _root.Dispatcher.BeginInvoke(() =>
        {
            var curAdapters = NetworkWidgetTracker.GetAvailableAdapters();
            var active = curAdapters.FirstOrDefault(a => a.Id == _tracker.SelectedAdapterId) ?? curAdapters.FirstOrDefault();
            if (active is not null)
                _tracker.RecordSample(s.NetDownKBps, active.BytesReceived, active.BytesSent);

            _speeds.Text = $"↓ {NetworkWidgetTracker.FormatSpeedAuto(s.NetDownKBps)}   ↑ {NetworkWidgetTracker.FormatSpeedAuto(s.NetUpKBps)}";
            _totals.Text = $"{WidgetUiFactory.L("Oturum", "Session")}: ↓ {NetworkWidgetTracker.FormatBytesAuto(_tracker.SessionTotalReceivedBytes)} · ↑ {NetworkWidgetTracker.FormatBytesAuto(_tracker.SessionTotalSentBytes)}";
            var hist = _tracker.DownHistoryKBps;
            if (hist.Count >= 2)
            {
                _graph.MaxValue = Math.Max(64.0, hist.Max() * 1.2);
                _graph.UpdateSamples(hist);
            }
        }), TimeSpan.FromSeconds(1));
    }

    public void ApplyConfig(WidgetInstanceConfig config) { }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        _speeds.Foreground = _theme.PrimaryText;
        _totals.Foreground = _theme.SecondaryText;
        _graph.LineBrush = _theme.Accent;
        WidgetUiFactory.StyleComboBox(_adapterCombo, _theme);
    }

    public void Pause() { }
    public void Resume() { }
    public void Dispose() => _sub.Dispose();
}


// ==================== 11 — STORAGE (ALL FIXED DRIVES, PROGRESS BARS, LOW-SPACE ALERT) ====================
internal sealed class StorageWidgetView : IWidgetView
{
    private readonly StackPanel _root = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold };
    private readonly StackPanel _drivesPanel = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly IDisposable _tickSub;
    private readonly string _id;
    private WidgetInstanceConfig _cfg;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "storage";
    public FrameworkElement RootElement => _root;

    public StorageWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _cfg = config;
        _header.Text = WidgetUiFactory.L("DEPOLAMA", "STORAGE");
        _root.Children.Add(_header);
        _root.Children.Add(_drivesPanel);
        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        Refresh();
        _tickSub = hub.WidgetRenderScheduler.Schedule(_id, 10000, () => _root.Dispatcher.BeginInvoke(Refresh), config.IsVisible);
    }

    private void Refresh()
    {
        double threshold = double.TryParse(_cfg.CustomSettings.GetValueOrDefault("lowSpacePercent"), out double th) ? th : 85.0;
        var drives = StorageWidgetEngine.ReadDrives(threshold);
        _drivesPanel.Children.Clear();
        if (drives.Count == 0)
        {
            _drivesPanel.Children.Add(new TextBlock { Text = WidgetUiFactory.L("Disk bulunamadı", "No drives found"), FontSize = 11.5, Foreground = _theme.MutedText });
            return;
        }
        foreach (var d in drives.Take(4))
        {
            var block = new StackPanel { Margin = new Thickness(0, 0, 0, 5) };
            var row = new DockPanel();
            var left = new TextBlock { Text = $"{d.Name} {d.VolumeLabel}".Trim(), FontFamily = WidgetUiFactory.MonoFont, FontSize = 11, Foreground = _theme.PrimaryText };
            var right = new TextBlock
            {
                Text = $"{d.FreeGiB:F0}G {WidgetUiFactory.L("boş", "free")} ({d.UsedPercent:F0}%){(d.IsLowSpaceWarning ? " !" : "")}",
                FontFamily = WidgetUiFactory.MonoFont,
                FontSize = 10.5,
                Foreground = d.IsLowSpaceWarning ? _theme.Warning : _theme.SecondaryText,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            DockPanel.SetDock(left, Dock.Left);
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(left);
            row.Children.Add(right);

            var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = d.UsedPercent, Height = 4, Margin = new Thickness(0, 2, 0, 0) };
            WidgetUiFactory.StyleProgressBar(bar, _theme, d.IsLowSpaceWarning ? _theme.Warning : _theme.Accent);

            block.Children.Add(row);
            block.Children.Add(bar);
            _drivesPanel.Children.Add(block);
        }
    }

    public void ApplyConfig(WidgetInstanceConfig config) { _cfg = config; Refresh(); }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        Refresh();
    }

    public void Pause() { }
    public void Resume() => Refresh();
    public void Dispose() => _tickSub.Dispose();
}


// ==================== 18 — BATTERY (HONEST DESKTOP NO-POLLING + VISUAL CHARGE BAR) ====================
internal sealed class BatteryWidgetView : IWidgetView
{
    private readonly StackPanel _root = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _status = new() { FontSize = 13, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 6, 0, 4) };
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 100, Height = 5, Visibility = Visibility.Collapsed };
    private readonly IDisposable? _tickSub;
    private readonly string _id;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "battery";
    public FrameworkElement RootElement => _root;

    public BatteryWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _header.Text = WidgetUiFactory.L("GÜÇ / PİL", "POWER / BATTERY");
        _root.Children.Add(_header);
        _root.Children.Add(_status);
        _root.Children.Add(_bar);

        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        var snap = RefreshStatus();

        // Zero unnecessary polling on desktop PCs without a battery
        if (snap.ShouldPollPeriodically)
        {
            _tickSub = hub.WidgetRenderScheduler.Schedule(_id, 30000, () => _root.Dispatcher.BeginInvoke(() => RefreshStatus()), config.IsVisible);
        }
    }

    private BatteryStatusSnapshot RefreshStatus()
    {
        var snap = BatteryInfoService.ReadSystemBattery();
        _status.Text = snap.StatusMessage;
        if (snap.HasBattery && snap.BatteryPercent.HasValue)
        {
            _bar.Visibility = Visibility.Visible;
            _bar.Value = snap.BatteryPercent.Value;
            WidgetUiFactory.StyleProgressBar(_bar, _theme, snap.IsLowBatteryWarning ? _theme.Warning : _theme.Accent);
        }
        else
        {
            _bar.Visibility = Visibility.Collapsed;
        }
        return snap;
    }

    public void ApplyConfig(WidgetInstanceConfig config) { }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        _status.Foreground = _theme.PrimaryText;
        WidgetUiFactory.StyleProgressBar(_bar, _theme);
    }

    public void Pause() { }
    public void Resume() => RefreshStatus();
    public void Dispose() => _tickSub?.Dispose();
}
