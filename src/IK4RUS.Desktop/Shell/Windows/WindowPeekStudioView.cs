using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Windows;

/// <summary>
/// Interactive Settings UI for V3.0 Window Peek (Feature #7).
/// Independent opt-in OFF default, hover delay &amp; size controls, Gaming/Fullscreen pause,
/// keyboard shortcut display, honest DRM/protected-window notice, full TR/EN &amp; accessibility.
/// </summary>
public sealed class WindowPeekStudioView : UserControl, IDisposable
{
    private readonly WindowPeekService _service;

    private readonly TextBlock _headerText = new();
    private readonly CheckBox _chkEnable = new();
    private readonly Slider _delaySlider = new();
    private readonly TextBlock _delayLabel = new();
    private readonly ComboBox _sizeCombo = new();
    private readonly CheckBox _chkMetadata = new();
    private readonly CheckBox _chkDockHover = new();
    private readonly CheckBox _chkPauseGaming = new();
    private readonly CheckBox _chkPauseFullscreen = new();
    private readonly TextBlock _statusText = new();

    private bool _loading;
    private bool _disposed;

    public event Action? ConfigUpdated;
    public event Action<string>? NotificationRequested;

    public string StatusSummary => _statusText.Text;

    public WindowPeekStudioView(WindowPeekService service)
    {
        _service = service;
        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "FontSizeBody");

        BuildLayout();
        _service.ConfigChanged += OnServiceChanged;
        _service.PeekChanged += OnPeekChanged;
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

        var row1 = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _delaySlider.Minimum = 80;
        _delaySlider.Maximum = 1000;
        _delaySlider.TickFrequency = 20;
        _delaySlider.IsSnapToTickEnabled = true;
        _delaySlider.Width = 120;
        _delaySlider.VerticalAlignment = VerticalAlignment.Center;
        _delaySlider.ValueChanged += (_, _) => ApplyUiToService();

        _delayLabel.FontSize = 11;
        _delayLabel.VerticalAlignment = VerticalAlignment.Center;
        _delayLabel.Margin = new Thickness(8, 0, 14, 0);
        _delayLabel.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");

        _sizeCombo.Width = 154;
        _sizeCombo.SelectionChanged += (_, _) => ApplyUiToService();

        row1.Children.Add(_delaySlider);
        row1.Children.Add(_delayLabel);
        row1.Children.Add(_sizeCombo);
        root.Children.Add(row1);

        var flags = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var chk in new[] { _chkMetadata, _chkDockHover, _chkPauseGaming, _chkPauseFullscreen })
        {
            chk.Margin = new Thickness(0, 0, 12, 4);
            chk.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
            chk.Checked += (_, _) => ApplyUiToService();
            chk.Unchecked += (_, _) => ApplyUiToService();
            flags.Children.Add(chk);
        }
        root.Children.Add(flags);

        _statusText.FontSize = 11;
        _statusText.TextWrapping = TextWrapping.Wrap;
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_statusText);

        Shell.DesktopCanvas.WidgetUiFactory.ApplyStudioControlStyles(root);
        Content = root;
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
                ? "V3.0 PENCERE ÖNİZLEME (WINDOW PEEK) · ODAKSIZ DWM CANLI KÜÇÜK RESİM"
                : "V3.0 WINDOW PEEK · FOCUSLESS LIVE DWM THUMBNAIL PREVIEW";

            _chkEnable.Content = tr
                ? $"Window Peek Etkin (Varsayılan kapalı · Kısayol: {cfg.ShortcutModifiers}+{cfg.ShortcutKey})"
                : $"Enable Window Peek (Default OFF · Shortcut: {cfg.ShortcutModifiers}+{cfg.ShortcutKey})";
            _chkEnable.IsChecked = cfg.Enabled;

            _delaySlider.Value = Math.Clamp(cfg.HoverDelayMs, 80, 1000);
            _delayLabel.Text = tr ? $"Bekleme: {cfg.HoverDelayMs} ms" : $"Hover delay: {cfg.HoverDelayMs} ms";

            string[] sizeLabels = tr
                ? ["Kompakt (280×176)", "Standart (360×224)", "Geniş (460×286)"]
                : ["Compact (280×176)", "Standard (360×224)", "Large (460×286)"];
            _sizeCombo.ItemsSource = sizeLabels;
            _sizeCombo.SelectedIndex = cfg.PreviewWidthDip <= 300 ? 0 : cfg.PreviewWidthDip >= 420 ? 2 : 1;

            _chkMetadata.Content = tr ? "Başlık ve monitör bilgisi" : "Show title & monitor metadata";
            _chkMetadata.IsChecked = cfg.ShowWindowMetadata;
            _chkDockHover.Content = tr ? "Dock üzerine gelince önizle" : "Preview on Dock hover";
            _chkDockHover.IsChecked = cfg.EnableHoverFromDock;
            _chkPauseGaming.Content = tr ? "Oyun Modunda gizle" : "Suppress in Gaming Mode";
            _chkPauseGaming.IsChecked = cfg.PauseOnGaming;
            _chkPauseFullscreen.Content = tr ? "Tam ekranda gizle" : "Suppress on fullscreen";
            _chkPauseFullscreen.IsChecked = cfg.PauseOnFullscreen;

            bool on = cfg.Enabled;
            _delaySlider.IsEnabled = on;
            _sizeCombo.IsEnabled = on;
            _chkMetadata.IsEnabled = on;
            _chkDockHover.IsEnabled = on;
            _chkPauseGaming.IsEnabled = on;
            _chkPauseFullscreen.IsEnabled = on;

            _statusText.Text = tr
                ? $"Durum: {(on ? snap.Status.ToString() : "Devre dışı")} · Yalnızca izinli DWM küçük resmi kullanılır; odak çalmaz; DRM/korumalı pencereler önizlenmez."
                : $"Status: {(on ? snap.Status.ToString() : "Disabled")} · Permitted live DWM thumbnails only; never steals focus; protected/DRM windows are never previewed.";

            AutomationProperties.SetName(_chkEnable, (string)_chkEnable.Content);
            AutomationProperties.SetName(_delaySlider, tr ? "Window Peek bekleme süresi" : "Window Peek hover delay");
            AutomationProperties.SetName(_sizeCombo, tr ? "Window Peek kart boyutu" : "Window Peek card size");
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
        cfg.HoverDelayMs = (int)Math.Round(_delaySlider.Value);
        (cfg.PreviewWidthDip, cfg.PreviewHeightDip) = _sizeCombo.SelectedIndex switch
        {
            0 => (280.0, 176.0),
            2 => (460.0, 286.0),
            _ => (360.0, 224.0)
        };
        cfg.ShowWindowMetadata = _chkMetadata.IsChecked == true;
        cfg.EnableHoverFromDock = _chkDockHover.IsChecked == true;
        cfg.PauseOnGaming = _chkPauseGaming.IsChecked == true;
        cfg.PauseOnFullscreen = _chkPauseFullscreen.IsChecked == true;

        _service.UpdateConfig(cfg);
        ConfigUpdated?.Invoke();
        bool tr = LocalizationService.Instance.IsTurkish;
        NotificationRequested?.Invoke(cfg.Enabled
            ? (tr ? "Window Peek etkinleştirildi" : "Window Peek enabled")
            : (tr ? "Window Peek kapatıldı" : "Window Peek disabled"));
        Refresh();
    }

    private void OnServiceChanged()
    {
        if (!_disposed && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(Refresh);
    }

    private void OnPeekChanged(WindowPeekSnapshot _)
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
        _service.PeekChanged -= OnPeekChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
