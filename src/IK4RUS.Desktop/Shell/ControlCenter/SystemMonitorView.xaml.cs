using System.Globalization;
using System.Windows.Controls;
using System.Windows.Threading;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.ControlCenter;

/// <summary>
/// Expandable System Monitor view hosted inside Control Center.
/// - Strictly starts polling ONLY when expanded &amp; visible, and stops completely when collapsed/closed.
/// - Supports sharing the centralized SharedTelemetryService (zero double polling with Widgets / Dynamic Core / Performance Overlay)
///   as well as direct SystemMonitorService injection for standalone tests.
/// - Supports full 0..100% (1-, 2-, and 3-digit) DotMatrix rendering without clipping.
/// - Displays true system-wide dedicated VRAM (used / total / available / %) or honest Unavailable.
/// - Moves technical missing-sensor explanations cleanly to tooltips.
/// </summary>
public partial class SystemMonitorView : UserControl, IDisposable
{
    private readonly SystemMonitorService? _service;
    private readonly SharedTelemetryService? _sharedTelemetry;
    private readonly DispatcherTimer? _pollTimer;
    private IDisposable? _sharedSub;
    private bool _isPolling;
    private bool _disposed;
    private double _lastVramRatio;
    private double _lastRamRatio;
    private double _lastDiskRatio;

    public bool IsPolling => _isPolling;
    public bool UsesSharedTelemetry => _sharedTelemetry is not null;
    public string DisplayedCpuMatrixText => CpuMatrix.Text;
    public string DisplayedGpuMatrixText => GpuMatrix.Text;
    public string DisplayedVramText => VramValueText.Text;

    public SystemMonitorView(SystemMonitorService service)
    {
        InitializeComponent();
        _service = service;

        VramTrackHost.SizeChanged += (_, _) => UpdateProgressBars();
        RamTrackHost.SizeChanged += (_, _) => UpdateProgressBars();
        DiskTrackHost.SizeChanged += (_, _) => UpdateProgressBars();

        _pollTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _pollTimer.Tick += (_, _) => SampleAndRender();

        LocalizationService.Instance.LanguageChanged += RefreshLocalizedLabels;
        RefreshLocalizedLabels();
    }

    public SystemMonitorView(SharedTelemetryService sharedTelemetry)
    {
        InitializeComponent();
        _sharedTelemetry = sharedTelemetry;

        VramTrackHost.SizeChanged += (_, _) => UpdateProgressBars();
        RamTrackHost.SizeChanged += (_, _) => UpdateProgressBars();
        DiskTrackHost.SizeChanged += (_, _) => UpdateProgressBars();

        LocalizationService.Instance.LanguageChanged += RefreshLocalizedLabels;
        RefreshLocalizedLabels();
    }

    public void RefreshLocalizedLabels()
    {
        var loc = LocalizationService.Instance;
        LblCpu.Text = loc.Get("cc.sysmon_cpu");
        LblGpu.Text = loc.Get("cc.sysmon_gpu");
        LblVram.Text = "VRAM";
        LblRam.Text = loc.Get("cc.sysmon_ram");
        LblDisk.Text = loc.Get("cc.sysmon_disk");
    }

    public void SetPollingActive(bool active)
    {
        if (_disposed || active == _isPolling) return;
        _isPolling = active;
        if (_sharedTelemetry is not null)
        {
            if (active)
            {
                if (_sharedTelemetry.State != ServiceLifecycleState.Disposed)
                {
                    _sharedSub ??= _sharedTelemetry.Subscribe(
                        "control-center-sysmon",
                        snap =>
                        {
                            if (!_disposed && !Dispatcher.HasShutdownStarted)
                                Dispatcher.BeginInvoke(() => { if (!_disposed) ApplySnapshot(snap); });
                        },
                        preferredInterval: TimeSpan.FromSeconds(1),
                        emitLatestImmediately: true);
                }
            }
            else
            {
                _sharedSub?.Dispose();
                _sharedSub = null;
            }
            return;
        }

        if (active)
        {
            SampleAndRender();
            _pollTimer?.Start();
        }
        else
        {
            _pollTimer?.Stop();
        }
    }

    /// <summary>
    /// Formats an integer percentage in [0, 100] cleanly for 1-, 2-, and 3-digit DotMatrix display (0, 1, 9, 10, 50, 99, 100).
    /// </summary>
    public static string FormatPercentMatrix(double rawPercent)
    {
        int clamped = Math.Clamp((int)Math.Round(rawPercent), 0, 100);
        return clamped.ToString(CultureInfo.InvariantCulture);
    }

    public void ApplySnapshot(SystemTelemetrySnapshot snap)
    {
        var loc = LocalizationService.Instance;
        string na = loc.Get("cc.sysmon_na");

        // Full 0..100% (1-, 2-, and 3-digit) DotMatrix display + optional real CPU frequency
        CpuMatrix.Text = FormatPercentMatrix(snap.CpuPercent);
        if (snap.CpuTempCelsius.HasValue)
        {
            CpuTempText.Text = snap.CpuCurrentMhz.HasValue
                ? $"{snap.CpuCurrentMhz.Value / 1000.0:F2} GHz · {snap.CpuTempCelsius.Value:F0}°C"
                : $"{snap.CpuTempCelsius.Value:F0}°C";
            CpuTempText.ToolTip = null;
        }
        else if (snap.CpuCurrentMhz.HasValue)
        {
            CpuTempText.Text = $"{snap.CpuCurrentMhz.Value / 1000.0:F2} GHz";
            CpuTempText.ToolTip = $"{loc.Get("cc.sysmon_sensor_note")} ({snap.CpuTempStatus})";
        }
        else
        {
            CpuTempText.Text = na;
            CpuTempText.ToolTip = $"{loc.Get("cc.sysmon_sensor_note")} ({snap.CpuTempStatus})";
        }
        CpuSparkline.UpdateSamples(snap.CpuHistory);

        if (snap.GpuPercent.HasValue)
        {
            GpuMatrix.Text = FormatPercentMatrix(snap.GpuPercent.Value);
            GpuPctUnit.Text = "%";
        }
        else
        {
            GpuMatrix.Text = "--";
            GpuPctUnit.Text = string.Empty;
        }

        if (snap.GpuTempCelsius.HasValue)
        {
            GpuTempText.Text = $"{snap.GpuTempCelsius.Value:F0}°C";
            GpuTempText.ToolTip = $"GPU ({snap.GpuTempStatus})";
        }
        else
        {
            GpuTempText.Text = na;
            GpuTempText.ToolTip = $"{loc.Get("cc.sysmon_sensor_note")} ({snap.GpuTempStatus})";
        }
        GpuSparkline.UpdateSamples(snap.GpuHistory);

        // Dedicated VRAM display: physical capacity, system-wide used, available (tooltip + inline), percentage
        if (snap.VramAvailable && snap.VramTotalGiB > 0 && snap.VramUsageAvailable)
        {
            _lastVramRatio = Math.Clamp(snap.VramUsedPercent / 100.0, 0.0, 1.0);
            int vramPctInt = Math.Clamp((int)Math.Round(snap.VramUsedPercent), 0, 100);
            VramValueText.Text = $"{snap.VramUsedGiB:F1}/{snap.VramTotalGiB:F1} GiB ({vramPctInt}%)";
            string sharedLine = snap.SharedVramTotalGiB > 0
                ? (snap.SharedVramUsageAvailable
                    ? $"\nShared GPU: {snap.SharedVramUsedGiB:F2} / {snap.SharedVramTotalGiB:F2} GiB"
                    : $"\nShared GPU: -- / {snap.SharedVramTotalGiB:F2} GiB")
                : string.Empty;
            VramRow.ToolTip = loc.IsTurkish
                ? $"Ayrılmış VRAM: {snap.VramUsedGiB:F2} GiB kullanılan / {snap.VramFreeGiB:F2} GiB kullanılabilir / {snap.VramTotalGiB:F2} GiB fiziksel ({vramPctInt}%){sharedLine}\nKaynak: {snap.VramStatus}"
                : $"Dedicated VRAM: {snap.VramUsedGiB:F2} GiB used / {snap.VramFreeGiB:F2} GiB available / {snap.VramTotalGiB:F2} GiB physical ({vramPctInt}%){sharedLine}\nSource: {snap.VramStatus}";
        }
        else if (snap.VramAvailable && snap.VramTotalGiB > 0)
        {
            _lastVramRatio = 0.0;
            VramValueText.Text = $"{na} / {snap.VramTotalGiB:F1} GiB";
            VramRow.ToolTip = loc.IsTurkish
                ? $"Fiziksel ayrılmış VRAM: {snap.VramTotalGiB:F2} GiB · Kullanım sayacı okunamadı ({snap.VramStatus})"
                : $"Physical dedicated VRAM: {snap.VramTotalGiB:F2} GiB · Usage counter unavailable ({snap.VramStatus})";
        }
        else
        {
            _lastVramRatio = 0.0;
            VramValueText.Text = na;
            VramRow.ToolTip = snap.VramStatus;
        }

        _lastRamRatio = Math.Clamp(snap.RamPercent / 100.0, 0.0, 1.0);
        _lastDiskRatio = Math.Clamp(snap.DiskUsedPercent / 100.0, 0.0, 1.0);

        int ramPctInt = Math.Clamp((int)Math.Round(snap.RamPercent), 0, 100);
        RamValueText.Text = $"{snap.RamUsedGiB:F1}/{snap.RamTotalGiB:F1} GiB ({ramPctInt}%)";
        string diskAct = snap.DiskActivityPercent.HasValue ? $" · {Math.Clamp((int)Math.Round(snap.DiskActivityPercent.Value), 0, 100)}%" : string.Empty;
        DiskValueText.Text = $"{snap.DiskLabel} {snap.DiskUsedGiB:F0}/{snap.DiskTotalGiB:F0} GiB{diskAct}";
        UpdateProgressBars();

        NetValueText.Text = $"↓ {FormatRate(snap.NetDownKBps)}   ↑ {FormatRate(snap.NetUpKBps)}";
        UptimeValueText.Text = FormatUptime(snap.Uptime, loc.IsTurkish);

        if (!string.IsNullOrWhiteSpace(snap.GpuName))
        {
            string availSuffix = snap.VramUsageAvailable && snap.VramTotalGiB > 0
                ? (loc.IsTurkish ? $" · {snap.VramFreeGiB:F1} GiB boş VRAM" : $" · {snap.VramFreeGiB:F1} GiB free VRAM")
                : string.Empty;
            GpuModelCaption.Text = snap.GpuName + availSuffix;
        }
        else
        {
            GpuModelCaption.Text = string.Empty;
        }
    }

    private void UpdateProgressBars()
    {
        double vramTrackW = VramTrackHost.ActualWidth > 20 ? VramTrackHost.ActualWidth : 120.0;
        double ramTrackW = RamTrackHost.ActualWidth > 20 ? RamTrackHost.ActualWidth : 120.0;
        double diskTrackW = DiskTrackHost.ActualWidth > 20 ? DiskTrackHost.ActualWidth : 120.0;
        VramBarFill.Width = Math.Round(vramTrackW * _lastVramRatio);
        RamBarFill.Width = Math.Round(ramTrackW * _lastRamRatio);
        DiskBarFill.Width = Math.Round(diskTrackW * _lastDiskRatio);
    }

    private void SampleAndRender()
    {
        if (_service is null) return;
        try
        {
            var snap = _service.SampleOnce();
            ApplySnapshot(snap);
        }
        catch { }
    }

    private static string FormatRate(double kbps)
    {
        if (kbps >= 1024.0) return $"{kbps / 1024.0:F1} MB/s";
        return $"{kbps:F0} KB/s";
    }

    private static string FormatUptime(TimeSpan up, bool tr)
    {
        if (up.Days > 0) return tr ? $"{up.Days}g {up.Hours:D2}:{up.Minutes:D2}" : $"{up.Days}d {up.Hours:D2}:{up.Minutes:D2}";
        return $"{up.Hours:D2}:{up.Minutes:D2}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _isPolling = false;
        _pollTimer?.Stop();
        _sharedSub?.Dispose();
        _sharedSub = null;
        LocalizationService.Instance.LanguageChanged -= RefreshLocalizedLabels;
    }
}
