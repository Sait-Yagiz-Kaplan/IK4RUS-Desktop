using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Ambient;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Ambient;

/// <summary>
/// Interactive Settings UI for V3.0 Ambient Lighting (Feature #13).
/// Enforces strict two-step explicit opt-in (Enable toggle OFF by default + explicit Start Capture button),
/// monitor selection, clear LIVE indicator, scope/rate controls, and protected-content transparency.
/// </summary>
public sealed class AmbientLightingStudioView : UserControl, IDisposable
{
    private readonly AmbientLightingService _service;
    private readonly MonitorService _monitorService;

    private readonly TextBlock _headerText = new();
    private readonly Border _liveBadge = new();
    private readonly TextBlock _liveBadgeText = new();
    private readonly CheckBox _chkEnable = new();
    private readonly ComboBox _monitorCombo = new();
    private readonly ComboBox _scopeCombo = new();
    private readonly Slider _rateSlider = new();
    private readonly TextBlock _rateLabel = new();
    private readonly CheckBox _chkPauseGaming = new();
    private readonly CheckBox _chkPauseFullscreen = new();
    private readonly Button _btnStartStopCapture = new();
    private readonly Border _swatchAmbient = new();
    private readonly Border _swatchAccent = new();
    private readonly TextBlock _statusText = new();

    private bool _loading;
    private bool _disposed;

    public event Action? ConfigUpdated;
    public event Action<string>? NotificationRequested;

    public string StatusSummary => _statusText.Text;
    public bool IsLiveIndicatorVisible => _liveBadge.Visibility == Visibility.Visible;

    public AmbientLightingStudioView(AmbientLightingService service, MonitorService monitorService)
    {
        _service = service;
        _monitorService = monitorService;
        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "FontSizeBody");

        BuildLayout();
        _service.SnapshotUpdated += OnSnapshotUpdated;
        _service.ConfigChanged += OnConfigChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Refresh();
    }

    private void BuildLayout()
    {
        var root = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };

        var hdrRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        hdrRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hdrRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _headerText.FontSize = 11;
        _headerText.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _headerText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        hdrRow.Children.Add(_headerText);

        _liveBadge.CornerRadius = new CornerRadius(7);
        _liveBadge.Padding = new Thickness(8, 2, 8, 2);
        _liveBadge.BorderThickness = new Thickness(1);
        _liveBadge.SetResourceReference(Border.BackgroundProperty, "AccentWashBrush");
        _liveBadge.SetResourceReference(Border.BorderBrushProperty, "AccentRimBrush");
        _liveBadge.Visibility = Visibility.Collapsed;
        _liveBadgeText.FontSize = 10;
        _liveBadgeText.FontWeight = FontWeights.SemiBold;
        _liveBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        _liveBadge.Child = _liveBadgeText;
        Grid.SetColumn(_liveBadge, 1);
        hdrRow.Children.Add(_liveBadge);
        root.Children.Add(hdrRow);

        _chkEnable.Margin = new Thickness(0, 0, 0, 6);
        _chkEnable.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkEnable.Checked += (_, _) => ApplyUiToService();
        _chkEnable.Unchecked += (_, _) => ApplyUiToService();
        root.Children.Add(_chkEnable);

        var row1 = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _monitorCombo.Width = 176;
        _monitorCombo.Margin = new Thickness(0, 0, 8, 4);
        _monitorCombo.SelectionChanged += (_, _) => ApplyUiToService();

        _scopeCombo.Width = 148;
        _scopeCombo.Margin = new Thickness(0, 0, 8, 4);
        _scopeCombo.ItemsSource = Enum.GetValues<AmbientLightingScope>();
        _scopeCombo.SelectionChanged += (_, _) => ApplyUiToService();

        _rateSlider.Minimum = 0.5;
        _rateSlider.Maximum = 4.0;
        _rateSlider.TickFrequency = 0.5;
        _rateSlider.IsSnapToTickEnabled = true;
        _rateSlider.Width = 92;
        _rateSlider.VerticalAlignment = VerticalAlignment.Center;
        _rateSlider.ValueChanged += (_, _) => ApplyUiToService();

        _rateLabel.FontSize = 10.5;
        _rateLabel.VerticalAlignment = VerticalAlignment.Center;
        _rateLabel.Margin = new Thickness(6, 0, 0, 0);
        _rateLabel.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");

        row1.Children.Add(_monitorCombo);
        row1.Children.Add(_scopeCombo);
        row1.Children.Add(_rateSlider);
        row1.Children.Add(_rateLabel);
        root.Children.Add(row1);

        var flags = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _chkPauseGaming.Margin = new Thickness(0, 0, 12, 4);
        _chkPauseGaming.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkPauseGaming.Checked += (_, _) => ApplyUiToService();
        _chkPauseGaming.Unchecked += (_, _) => ApplyUiToService();

        _chkPauseFullscreen.Margin = new Thickness(0, 0, 12, 4);
        _chkPauseFullscreen.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkPauseFullscreen.Checked += (_, _) => ApplyUiToService();
        _chkPauseFullscreen.Unchecked += (_, _) => ApplyUiToService();

        flags.Children.Add(_chkPauseGaming);
        flags.Children.Add(_chkPauseFullscreen);
        root.Children.Add(flags);

        var actRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _btnStartStopCapture.Padding = new Thickness(10, 4, 10, 4);
        _btnStartStopCapture.Margin = new Thickness(0, 0, 10, 4);
        _btnStartStopCapture.Click += (_, _) => ToggleCaptureSession();

        _swatchAmbient.Width = 22;
        _swatchAmbient.Height = 22;
        _swatchAmbient.CornerRadius = new CornerRadius(6);
        _swatchAmbient.BorderThickness = new Thickness(1);
        _swatchAmbient.Margin = new Thickness(0, 0, 6, 4);
        _swatchAmbient.SetResourceReference(Border.BorderBrushProperty, "BorderBrushToken");

        _swatchAccent.Width = 22;
        _swatchAccent.Height = 22;
        _swatchAccent.CornerRadius = new CornerRadius(6);
        _swatchAccent.BorderThickness = new Thickness(1);
        _swatchAccent.Margin = new Thickness(0, 0, 0, 4);
        _swatchAccent.SetResourceReference(Border.BorderBrushProperty, "BorderBrushToken");

        actRow.Children.Add(_btnStartStopCapture);
        actRow.Children.Add(_swatchAmbient);
        actRow.Children.Add(_swatchAccent);
        root.Children.Add(actRow);

        _statusText.FontSize = 11;
        _statusText.TextWrapping = TextWrapping.Wrap;
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_statusText);

        Shell.DesktopCanvas.WidgetUiFactory.ApplyStudioControlStyles(root, primaryAccentButton: _btnStartStopCapture);
        Content = root;
    }

    public void ToggleCaptureSession()
    {
        if (!_service.IsEnabled) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        if (_service.IsCaptureSessionActive || _service.CurrentStatus != AmbientLightingStatus.Off)
        {
            _service.StopCaptureSession("StoppedFromSettings");
            NotificationRequested?.Invoke(tr ? "Ortam aydınlatması durduruldu" : "Ambient Lighting stopped");
        }
        else
        {
            string? mon = _monitorCombo.SelectedItem as string;
            _service.StartCaptureSession(mon, explicitUserConsent: true);
            NotificationRequested?.Invoke(tr ? "Ortam aydınlatması başlatıldı (geçici bellek, kayıt yok)" : "Ambient Lighting started (transient only, zero disk/network)");
        }
        Refresh();
    }

    public void Refresh()
    {
        if (_disposed) return;
        _loading = true;
        try
        {
            var cfg = _service.GetConfig();
            var snap = _service.GetSnapshot();
            bool tr = LocalizationService.Instance.IsTurkish;

            _headerText.Text = tr
                ? "V3.0 ORTAM AYDINLATMASI (AMBIENT LIGHTING) · AÇIK ONAYLI GEÇİCİ RENK ÖRNEKLEME"
                : "V3.0 AMBIENT LIGHTING · EXPLICIT OPT-IN TRANSIENT COLOR SAMPLING";

            var monitors = _monitorService.GetMonitors().Select(m => m.DeviceName).ToList();
            _monitorCombo.ItemsSource = monitors;
            _monitorCombo.SelectedItem = monitors.FirstOrDefault(m => m.Equals(cfg.TargetMonitorDevice, StringComparison.OrdinalIgnoreCase))
                                         ?? monitors.FirstOrDefault();

            _chkEnable.Content = tr
                ? "Ortam Aydınlatması Etkin (İsteğe Bağlı — Arka planda otomatik başlamaz)"
                : "Enable Ambient Lighting (Opt-in — Never starts automatically in background)";
            _chkEnable.IsChecked = cfg.Enabled;

            _scopeCombo.SelectedItem = cfg.Scope;
            _rateSlider.Value = Math.Clamp(cfg.SampleRateHz, 0.5, 4.0);
            _rateLabel.Text = $"{cfg.SampleRateHz:F1} Hz";

            _chkPauseGaming.Content = tr ? "Oyun Modunda duraklat" : "Pause in Gaming Mode";
            _chkPauseGaming.IsChecked = cfg.PauseOnGaming;
            _chkPauseFullscreen.Content = tr ? "Tam ekranda duraklat" : "Pause on fullscreen";
            _chkPauseFullscreen.IsChecked = cfg.PauseOnFullscreen;

            _monitorCombo.IsEnabled = cfg.Enabled;
            _scopeCombo.IsEnabled = cfg.Enabled;
            _rateSlider.IsEnabled = cfg.Enabled;
            _chkPauseGaming.IsEnabled = cfg.Enabled;
            _chkPauseFullscreen.IsEnabled = cfg.Enabled;
            _btnStartStopCapture.IsEnabled = cfg.Enabled;

            bool sessionRunning = snap.Status != AmbientLightingStatus.Off;
            _btnStartStopCapture.Content = sessionRunning
                ? (tr ? "Örneklemeyi Durdur" : "Stop Capture Session")
                : (tr ? "Açık Onay ile Başlat" : "Start Capture Session (Explicit)");

            _liveBadge.Visibility = snap.IsCaptureSessionActive ? Visibility.Visible : Visibility.Collapsed;
            _liveBadgeText.Text = tr ? "● CANLI ÖRNEKLEME" : "● LIVE CAPTURE";

            _swatchAmbient.Background = new SolidColorBrush(snap.SmoothedAmbientColor);
            _swatchAccent.Background = new SolidColorBrush(snap.DominantAccent);

            _statusText.Text = tr
                ? $"Durum: {snap.Status} ({snap.Reason}) · Örnek: {snap.SampleCount} · Korumalı/Doğrulanamayan Atlanan: {snap.ProtectedSkipCount} · Yalnızca geçici bellek (disk/ağ yok). WDA korumalı veya doğrulanamayan pencerelerde güvenli biçimde kapanır (fail-closed); donanım/HDCP katmanları için manuel durdurun."
                : $"Status: {snap.Status} ({snap.Reason}) · Samples: {snap.SampleCount} · Protected/Unverifiable Skipped: {snap.ProtectedSkipCount} · Transient memory only (zero disk/network). Fails closed on WDA-protected or unverifiable windows; stop manually for hardware/HDCP-only overlays.";

            AutomationProperties.SetName(_chkEnable, (string)_chkEnable.Content);
            AutomationProperties.SetName(_monitorCombo, tr ? "Hedef monitör" : "Target monitor");
            AutomationProperties.SetName(_scopeCombo, tr ? "Uygulama kapsamı" : "Palette scope");
            AutomationProperties.SetName(_btnStartStopCapture, (string)_btnStartStopCapture.Content);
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
        if (_monitorCombo.SelectedItem is string mon)
            cfg.TargetMonitorDevice = mon;
        if (_scopeCombo.SelectedItem is AmbientLightingScope scope)
            cfg.Scope = scope;
        cfg.SampleRateHz = Math.Clamp(_rateSlider.Value, 0.5, 4.0);
        cfg.PauseOnGaming = _chkPauseGaming.IsChecked == true;
        cfg.PauseOnFullscreen = _chkPauseFullscreen.IsChecked == true;
        _service.UpdateConfig(cfg);
        ConfigUpdated?.Invoke();
        Refresh();
    }

    private void OnSnapshotUpdated(AmbientLightingSnapshot _)
    {
        if (!_disposed && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(Refresh);
    }

    private void OnConfigChanged()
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
        _service.SnapshotUpdated -= OnSnapshotUpdated;
        _service.ConfigChanged -= OnConfigChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
