using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IK4RUS.Desktop.Core.Gaming;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Gaming;

/// <summary>
/// Interactive Settings UI for V3.0 Gaming Mode (Feature #4).
/// Strictly opt-in OFF default, configurable detection mode, manual activation/deactivation,
/// game allowlist & excluded fullscreen app lists, and reversible suspension toggles.
/// </summary>
public sealed class GamingModeStudioView : UserControl, IDisposable
{
    private readonly GamingModeService _service;

    private readonly TextBlock _headerText = new();
    private readonly CheckBox _chkEnable = new();
    private readonly ComboBox _modeCombo = new();
    private readonly Button _btnManualToggle = new();
    private readonly CheckBox _chkSuspendPointer = new();
    private readonly CheckBox _chkPauseVisualizer = new();
    private readonly CheckBox _chkPauseWallpaper = new();
    private readonly CheckBox _chkPauseAmbient = new();
    private readonly CheckBox _chkHideCore = new();
    private readonly CheckBox _chkQuietNotif = new();
    private readonly CheckBox _chkEcoPerf = new();
    private readonly TextBox _allowInput = new();
    private readonly Button _btnAddAllow = new();
    private readonly Button _btnRemoveAllow = new();
    private readonly ListBox _allowList = new();
    private readonly TextBox _excludeInput = new();
    private readonly Button _btnAddExclude = new();
    private readonly Button _btnRemoveExclude = new();
    private readonly ListBox _excludeList = new();
    private readonly TextBlock _statusText = new();

    private bool _loading;
    private bool _disposed;

    public event Action? ConfigUpdated;
    public event Action<string>? NotificationRequested;

    public string StatusSummary => _statusText.Text;

    public GamingModeStudioView(GamingModeService service)
    {
        _service = service;
        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "FontSizeBody");

        BuildLayout();
        _service.StateChanged += OnServiceStateChanged;
        _service.ConfigChanged += OnServiceConfigChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Refresh();
    }

    private void BuildLayout()
    {
        var root = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };

        _headerText.FontSize = 11;
        _headerText.Margin = new Thickness(0, 0, 0, 6);
        _headerText.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _headerText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        root.Children.Add(_headerText);

        var topRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _chkEnable.Margin = new Thickness(0, 0, 12, 4);
        _chkEnable.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkEnable.Checked += (_, _) => ApplyUiToService();
        _chkEnable.Unchecked += (_, _) => ApplyUiToService();

        _modeCombo.Width = 176;
        _modeCombo.Margin = new Thickness(0, 0, 8, 4);
        _modeCombo.ItemsSource = Enum.GetValues<GamingDetectionMode>();
        _modeCombo.SelectionChanged += (_, _) => ApplyUiToService();

        _btnManualToggle.Padding = new Thickness(10, 4, 10, 4);
        _btnManualToggle.Margin = new Thickness(0, 0, 0, 4);
        _btnManualToggle.Click += (_, _) =>
        {
            if (!_service.IsEnabled) return;
            var status = _service.IsGamingActive ? _service.DeactivateManual() : _service.ActivateManual();
            bool tr = LocalizationService.Instance.IsTurkish;
            NotificationRequested?.Invoke(status.IsGamingActive
                ? (tr ? "Oyun Modu manuel etkinleştirildi" : "Gaming Mode activated manually")
                : (tr ? "Oyun Modu kapatıldı (önceki durum geri yüklendi)" : "Gaming Mode deactivated (previous state restored)"));
            Refresh();
        };

        topRow.Children.Add(_chkEnable);
        topRow.Children.Add(_modeCombo);
        topRow.Children.Add(_btnManualToggle);
        root.Children.Add(topRow);

        var flags = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var cb in new[] { _chkSuspendPointer, _chkPauseVisualizer, _chkPauseWallpaper, _chkPauseAmbient, _chkHideCore, _chkQuietNotif, _chkEcoPerf })
        {
            cb.Margin = new Thickness(0, 0, 12, 4);
            cb.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
            cb.Checked += (_, _) => ApplyUiToService();
            cb.Unchecked += (_, _) => ApplyUiToService();
            flags.Children.Add(cb);
        }
        root.Children.Add(flags);

        // Allowlist row
        var allowRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _allowInput.Width = 160;
        _allowInput.Margin = new Thickness(0, 0, 6, 4);
        _btnAddAllow.Padding = new Thickness(8, 3, 8, 3);
        _btnAddAllow.Margin = new Thickness(0, 0, 4, 4);
        _btnAddAllow.Click += (_, _) =>
        {
            if (_service.AddAllowedGame(_allowInput.Text))
            {
                _allowInput.Text = string.Empty;
                ConfigUpdated?.Invoke();
                Refresh();
            }
        };
        _btnRemoveAllow.Padding = new Thickness(8, 3, 8, 3);
        _btnRemoveAllow.Click += (_, _) =>
        {
            if (_allowList.SelectedItem is string proc && _service.RemoveAllowedGame(proc))
            {
                ConfigUpdated?.Invoke();
                Refresh();
            }
        };
        allowRow.Children.Add(_allowInput);
        allowRow.Children.Add(_btnAddAllow);
        allowRow.Children.Add(_btnRemoveAllow);
        root.Children.Add(allowRow);

        _allowList.MaxHeight = 62;
        _allowList.Margin = new Thickness(0, 0, 0, 8);
        root.Children.Add(_allowList);

        // Excluded fullscreen apps row
        var exRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _excludeInput.Width = 160;
        _excludeInput.Margin = new Thickness(0, 0, 6, 4);
        _btnAddExclude.Padding = new Thickness(8, 3, 8, 3);
        _btnAddExclude.Margin = new Thickness(0, 0, 4, 4);
        _btnAddExclude.Click += (_, _) =>
        {
            if (_service.AddExcludedFullscreenApp(_excludeInput.Text))
            {
                _excludeInput.Text = string.Empty;
                ConfigUpdated?.Invoke();
                Refresh();
            }
        };
        _btnRemoveExclude.Padding = new Thickness(8, 3, 8, 3);
        _btnRemoveExclude.Click += (_, _) =>
        {
            if (_excludeList.SelectedItem is string proc && _service.RemoveExcludedFullscreenApp(proc))
            {
                ConfigUpdated?.Invoke();
                Refresh();
            }
        };
        exRow.Children.Add(_excludeInput);
        exRow.Children.Add(_btnAddExclude);
        exRow.Children.Add(_btnRemoveExclude);
        root.Children.Add(exRow);

        _excludeList.MaxHeight = 62;
        _excludeList.Margin = new Thickness(0, 0, 0, 6);
        root.Children.Add(_excludeList);

        _statusText.FontSize = 11;
        _statusText.TextWrapping = TextWrapping.Wrap;
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_statusText);

        Shell.DesktopCanvas.WidgetUiFactory.ApplyStudioControlStyles(root, primaryAccentButton: _btnManualToggle);
        Content = root;
    }

    public void Refresh()
    {
        if (_disposed) return;
        _loading = true;
        try
        {
            var cfg = _service.GetConfig();
            var st = _service.GetStatus();
            bool tr = LocalizationService.Instance.IsTurkish;

            _headerText.Text = tr
                ? "V3.0 OYUN MODU (GAMING MODE) · GÜVENLİ ÖN PLAN SINIFLANDIRMA & GERİ ALINABİLİR BASTIRMA"
                : "V3.0 GAMING MODE · SAFE FOREGROUND CLASSIFICATION & REVERSIBLE SUSPENSION";

            _chkEnable.Content = tr ? "Oyun Modu Etkin (İsteğe Bağlı)" : "Enable Gaming Mode (Opt-in)";
            _chkEnable.IsChecked = cfg.Enabled;
            _modeCombo.SelectedItem = cfg.DetectionMode;
            _modeCombo.IsEnabled = cfg.Enabled;

            _btnManualToggle.IsEnabled = cfg.Enabled;
            _btnManualToggle.Content = st.IsGamingActive
                ? (tr ? "Oyun Modunu Kapat (Geri Yükle)" : "Exit Gaming Mode (Restore)")
                : (tr ? "Oyun Modunu Manuel Başlat" : "Activate Gaming Mode Manually");

            _chkSuspendPointer.Content = tr ? "Fare kancasını duraklat" : "Suspend pointer hook";
            _chkSuspendPointer.IsChecked = cfg.SuspendPointerHooks;
            _chkPauseVisualizer.Content = tr ? "Visualizer duraklat" : "Pause visualizer";
            _chkPauseVisualizer.IsChecked = cfg.PauseAudioVisualizer;
            _chkPauseWallpaper.Content = tr ? "Canlı duvar kâğıdını duraklat" : "Pause dynamic wallpaper";
            _chkPauseWallpaper.IsChecked = cfg.PauseDynamicWallpaper;
            _chkPauseAmbient.Content = tr ? "Ortam aydınlatmasını duraklat" : "Pause ambient lighting";
            _chkPauseAmbient.IsChecked = cfg.PauseAmbientLighting;
            _chkHideCore.Content = tr ? "Dynamic Core gizle" : "Hide Dynamic Core";
            _chkHideCore.IsChecked = cfg.HideDynamicCore;
            _chkQuietNotif.Content = tr ? "Bildirimleri sessize al" : "Quiet notifications";
            _chkQuietNotif.IsChecked = cfg.QuietNotifications;
            _chkEcoPerf.Content = tr ? "Eco performans modu" : "Eco performance mode";
            _chkEcoPerf.IsChecked = cfg.SwitchToEcoPerformance;

            foreach (var cb in new[] { _chkSuspendPointer, _chkPauseVisualizer, _chkPauseWallpaper, _chkPauseAmbient, _chkHideCore, _chkQuietNotif, _chkEcoPerf })
                cb.IsEnabled = cfg.Enabled;

            _allowInput.ToolTip = tr ? "Oyun işlem adı ekle (örn. cs2, valorant)" : "Add game process name (e.g. cs2, valorant)";
            _btnAddAllow.Content = tr ? "+ Oyun Ekle" : "+ Add Game";
            _btnRemoveAllow.Content = tr ? "Kaldır" : "Remove";
            _allowList.ItemsSource = cfg.GameAllowlist;

            _excludeInput.ToolTip = tr ? "Tam ekran hariç tutulacak uygulama (örn. chrome, vlc)" : "Exclude non-game fullscreen app (e.g. chrome, vlc)";
            _btnAddExclude.Content = tr ? "+ Hariç Tut" : "+ Exclude App";
            _btnRemoveExclude.Content = tr ? "Kaldır" : "Remove";
            _excludeList.ItemsSource = cfg.ExcludedFullscreenProcesses;

            _statusText.Text = st.IsGamingActive
                ? (tr
                    ? $"AKTİF ({st.ActiveGameProcess ?? "Manuel"} · {st.Reason}) — Bellek incelemesi veya anti-cheat etkileşimi yoktur."
                    : $"ACTIVE ({st.ActiveGameProcess ?? "Manual"} · {st.Reason}) — Zero process memory inspection or anti-cheat interaction.")
                : (cfg.Enabled
                    ? (tr
                        ? $"Hazır · Mod: {cfg.DetectionMode} · Oyun listesi: {cfg.GameAllowlist.Count} · Hariç: {cfg.ExcludedFullscreenProcesses.Count}"
                        : $"Ready · Mode: {cfg.DetectionMode} · Allowlist: {cfg.GameAllowlist.Count} · Excluded: {cfg.ExcludedFullscreenProcesses.Count}")
                    : (tr ? "Devre dışı (varsayılan kapalı · sıfır arka plan yükü)." : "Disabled (default OFF · zero background work)."));

            AutomationProperties.SetName(_chkEnable, (string)_chkEnable.Content);
            AutomationProperties.SetName(_modeCombo, tr ? "Oyun algılama modu" : "Gaming detection mode");
            AutomationProperties.SetName(_btnManualToggle, (string)_btnManualToggle.Content);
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
        if (_modeCombo.SelectedItem is GamingDetectionMode mode)
            cfg.DetectionMode = mode;
        cfg.SuspendPointerHooks = _chkSuspendPointer.IsChecked == true;
        cfg.PauseAudioVisualizer = _chkPauseVisualizer.IsChecked == true;
        cfg.PauseDynamicWallpaper = _chkPauseWallpaper.IsChecked == true;
        cfg.PauseAmbientLighting = _chkPauseAmbient.IsChecked == true;
        cfg.HideDynamicCore = _chkHideCore.IsChecked == true;
        cfg.QuietNotifications = _chkQuietNotif.IsChecked == true;
        cfg.SwitchToEcoPerformance = _chkEcoPerf.IsChecked == true;
        _service.UpdateConfig(cfg);
        ConfigUpdated?.Invoke();
        Refresh();
    }

    private void OnServiceStateChanged(GamingModeStatusSnapshot _)
    {
        if (!_disposed && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(Refresh);
    }

    private void OnServiceConfigChanged()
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
        _service.StateChanged -= OnServiceStateChanged;
        _service.ConfigChanged -= OnServiceConfigChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
