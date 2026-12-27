using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Onboarding;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Shell.Onboarding;

/// <summary>
/// Interactive 9-step skippable First-Run Onboarding wizard (Section 17 / REQ-17-01):
/// Steps: 1 Welcome, 2 Language, 3 Theme (16 themes), 4 Monitor Detection,
/// 5 Dynamic Core Placement, 6 Desktop Layout Template (9 templates + pre-apply preview),
/// 7 Optional Features & Privacy, 8 Shortcuts, 9 Ready.
/// Never resets existing users' settings when skipped or re-opened.
/// </summary>
public sealed class FirstRunOnboardingWindow : Window
{
    private readonly OnboardingAndTemplatesEngine _engine = new();
    private readonly SettingsStore _settingsStore;
    private readonly Ik4rusServiceHub _serviceHub;
    private readonly IReadOnlyList<MonitorInfoModel> _monitors;

    private readonly TextBlock _stepCounterText;
    private readonly TextBlock _titleText;
    private readonly TextBlock _subtitleText;
    private readonly ContentControl _stepBodyHost;
    private readonly Button _backButton;
    private readonly Button _skipButton;
    private readonly Button _nextButton;

    public event Action<DesktopTemplatePreview?>? OnboardingFinished;

    public FirstRunOnboardingWindow(
        SettingsStore settingsStore,
        Ik4rusServiceHub serviceHub,
        IReadOnlyList<MonitorInfoModel> monitors)
    {
        _settingsStore = settingsStore;
        _serviceHub = serviceHub;
        _monitors = monitors;

        _engine.SelectedLanguage = settingsStore.Current.Language;
        _engine.SelectedThemeId = settingsStore.Current.SelectedThemeId;
        _engine.SelectedCoreDisplayMode = settingsStore.Current.DynamicCoreDisplayMode;
        _engine.SelectedTemplateId = monitors.Count >= 3 ? "triple-monitor" : "clean";
        _engine.EnableClipboardHistory = settingsStore.Current.EnableClipboardHistory;
        _engine.EnableNetworkWeather = settingsStore.Current.EnableNetworkWeather;
        _engine.EnableNetworkCurrency = settingsStore.Current.EnableNetworkCurrency;

        Title = "IK4RUS Desktop V1.0";
        Width = 680;
        Height = 520;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var rootBorder = new Border
        {
            Margin = new Thickness(16),
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(24, 20, 24, 18)
        };
        rootBorder.SetResourceReference(Border.BackgroundProperty, "SmokedSurfaceBrush");
        rootBorder.SetResourceReference(Border.BorderBrushProperty, "SpecularBorderBrush");

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        header.MouseLeftButtonDown += (_, e) => { if (e.ChangedButton == MouseButton.Left) try { DragMove(); } catch { } };

        _stepCounterText = new TextBlock { FontSize = 11, Margin = new Thickness(0, 0, 0, 4) };
        _stepCounterText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");

        _titleText = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold };
        _titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

        _subtitleText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        _subtitleText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");

        header.Children.Add(_stepCounterText);
        header.Children.Add(_titleText);
        header.Children.Add(_subtitleText);
        grid.Children.Add(header);

        _stepBodyHost = new ContentControl { Margin = new Thickness(0, 4, 0, 14) };
        Grid.SetRow(_stepBodyHost, 1);
        grid.Children.Add(_stepBodyHost);

        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _skipButton = new Button { Padding = new Thickness(12, 7, 12, 7) };
        _skipButton.SetResourceReference(FrameworkElement.StyleProperty, "GhostButtonStyle");
        _skipButton.Click += (_, _) =>
        {
            _engine.Skip(_settingsStore);
            OnboardingFinished?.Invoke(null);
            Close();
        };
        footer.Children.Add(_skipButton);

        _backButton = new Button { Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
        _backButton.SetResourceReference(FrameworkElement.StyleProperty, "SurfaceButtonStyle");
        _backButton.Click += (_, _) => { if (_engine.PreviousStep()) RenderCurrentStep(); };
        Grid.SetColumn(_backButton, 2);
        footer.Children.Add(_backButton);

        _nextButton = new Button { Padding = new Thickness(16, 7, 16, 7) };
        _nextButton.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        _nextButton.Click += (_, _) =>
        {
            if (_engine.CurrentStepIndex < OnboardingAndTemplatesEngine.Steps.Count - 1)
            {
                _engine.NextStep();
                RenderCurrentStep();
            }
            else
            {
                var applied = _engine.ApplyAndComplete(_settingsStore, _serviceHub, _monitors);
                LocalizationService.Instance.Language = _engine.SelectedLanguage;
                ThemeManager.Instance.SelectTheme(_engine.SelectedThemeId, persist: true, transitionMs: 220);
                OnboardingFinished?.Invoke(applied);
                Close();
            }
        };
        Grid.SetColumn(_nextButton, 3);
        footer.Children.Add(_nextButton);

        Grid.SetRow(footer, 2);
        grid.Children.Add(footer);

        rootBorder.Child = grid;
        Content = rootBorder;

        RenderCurrentStep();
    }

    private void RenderCurrentStep()
    {
        bool tr = _engine.SelectedLanguage == "tr";
        var step = _engine.CurrentStep;
        _stepCounterText.Text = tr
            ? $"ADIM {step.StepNumber} / {OnboardingAndTemplatesEngine.Steps.Count}"
            : $"STEP {step.StepNumber} / {OnboardingAndTemplatesEngine.Steps.Count}";
        _titleText.Text = tr ? step.TitleTr : step.TitleEn;
        _subtitleText.Text = tr ? step.SubtitleTr : step.SubtitleEn;

        _skipButton.Content = tr ? "Atla" : "Skip";
        _backButton.Content = tr ? "Geri" : "Back";
        _backButton.Visibility = _engine.CurrentStepIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
        _nextButton.Content = _engine.CurrentStepIndex == OnboardingAndTemplatesEngine.Steps.Count - 1
            ? (tr ? "Tamamla" : "Finish")
            : (tr ? "İleri" : "Next");

        _stepBodyHost.Content = BuildStepContent(step.StepNumber, tr);
    }

    private UIElement BuildStepContent(int stepNumber, bool tr)
    {
        var panel = new StackPanel();
        switch (stepNumber)
        {
            case 1:
                panel.Children.Add(MakeInfoText(tr
                    ? "IK4RUS Desktop V1.0 — Dynamic Core 2.0, Desktop Canvas (18 widget), Visualizer Studio, Focus System, Smart Profiles, Command Space 3.0 ve Theme Studio 2.0 tek hafif Windows uygulamasında."
                    : "IK4RUS Desktop V1.0 — Dynamic Core 2.0, Desktop Canvas (18 widgets), Visualizer Studio, Focus System, Smart Profiles, Command Space 3.0 and Theme Studio 2.0 in one native Windows app."));
                break;

            case 2:
            {
                var trRb = new RadioButton { Content = "Türkçe (Varsayılan)", IsChecked = _engine.SelectedLanguage == "tr", Margin = new Thickness(0, 6, 0, 8) };
                var enRb = new RadioButton { Content = "English", IsChecked = _engine.SelectedLanguage == "en", Margin = new Thickness(0, 0, 0, 8) };
                trRb.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                enRb.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                trRb.Checked += (_, _) => { _engine.SelectedLanguage = "tr"; RenderCurrentStep(); };
                enRb.Checked += (_, _) => { _engine.SelectedLanguage = "en"; RenderCurrentStep(); };
                panel.Children.Add(trRb);
                panel.Children.Add(enRb);
                break;
            }

            case 3:
            {
                var combo = new ComboBox { Margin = new Thickness(0, 6, 0, 8) };
                combo.SetResourceReference(FrameworkElement.StyleProperty, "SurfaceComboBoxStyle");
                combo.ItemsSource = BuiltInThemes.All.Select(t => t.Id).ToList();
                combo.SelectedItem = _engine.SelectedThemeId;
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is string tid)
                    {
                        _engine.SelectedThemeId = tid;
                        ThemeManager.Instance.SelectTheme(tid, persist: false, transitionMs: 180);
                    }
                };
                panel.Children.Add(combo);
                panel.Children.Add(MakeInfoText(tr ? "16 tema (Porcelain açık tema dahil) · WCAG >= 4.5:1 kontrast." : "16 themes including Porcelain light · WCAG >= 4.5:1 contrast."));
                break;
            }

            case 4:
                foreach (var m in _monitors)
                {
                    panel.Children.Add(MakeInfoText($"• {m.ShortDisplayName} — {m.PixelWidth}×{m.PixelHeight} @ {(int)Math.Round(m.ScaleX * 100)}% {(m.IsPrimary ? "(Primary)" : m.IsPortrait ? "(Portrait)" : "")}"));
                }
                break;

            case 5:
            {
                var modeCombo = new ComboBox { Margin = new Thickness(0, 6, 0, 8) };
                modeCombo.SetResourceReference(FrameworkElement.StyleProperty, "SurfaceComboBoxStyle");
                modeCombo.ItemsSource = new[] { "Minimal", "Classic", "Extended", "Floating", "Auto" };
                modeCombo.SelectedItem = _engine.SelectedCoreDisplayMode;
                modeCombo.SelectionChanged += (_, _) =>
                {
                    if (modeCombo.SelectedItem is string mode) _engine.SelectedCoreDisplayMode = mode;
                };
                panel.Children.Add(modeCombo);
                break;
            }

            case 6:
            {
                var tplCombo = new ComboBox { Margin = new Thickness(0, 4, 0, 10) };
                tplCombo.SetResourceReference(FrameworkElement.StyleProperty, "SurfaceComboBoxStyle");
                tplCombo.ItemsSource = OnboardingAndTemplatesEngine.Templates.Select(t => t.Id).ToList();
                tplCombo.SelectedItem = _engine.SelectedTemplateId;
                var previewText = MakeInfoText(string.Empty);
                void UpdatePreview()
                {
                    var prev = OnboardingAndTemplatesEngine.BuildTemplatePreview(_engine.SelectedTemplateId, _monitors);
                    var lines = tr ? prev.Template.PreviewWidgetSummaryTr : prev.Template.PreviewWidgetSummaryEn;
                    previewText.Text = $"{(tr ? prev.Template.DescriptionTr : prev.Template.DescriptionEn)}\n\n" +
                                       $"{(tr ? "Önizleme" : "Preview")} ({prev.GeneratedLayout.Widgets.Count} widget):\n• " +
                                       string.Join("\n• ", lines);
                }
                tplCombo.SelectionChanged += (_, _) =>
                {
                    if (tplCombo.SelectedItem is string id)
                    {
                        _engine.SelectedTemplateId = id;
                        UpdatePreview();
                    }
                };
                UpdatePreview();
                panel.Children.Add(tplCombo);
                panel.Children.Add(previewText);
                break;
            }

            case 7:
            {
                var cbClip = new CheckBox { Content = tr ? "Pano geçmişini etkinleştir (varsayılan kapalı)" : "Enable Clipboard History (OFF by default)", IsChecked = _engine.EnableClipboardHistory, Margin = new Thickness(0, 6, 0, 8) };
                var cbWeather = new CheckBox { Content = tr ? "Open-Meteo hava durumu ağ verisi (varsayılan kapalı)" : "Enable Open-Meteo weather network fetch (OFF by default)", IsChecked = _engine.EnableNetworkWeather, Margin = new Thickness(0, 0, 0, 8) };
                var cbCurr = new CheckBox { Content = tr ? "Canlı döviz kuru güncellemesi (varsayılan kapalı)" : "Enable live currency rate updates (OFF by default)", IsChecked = _engine.EnableNetworkCurrency, Margin = new Thickness(0, 0, 0, 8) };
                foreach (var cb in new[] { cbClip, cbWeather, cbCurr })
                    cb.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                cbClip.Checked += (_, _) => _engine.EnableClipboardHistory = true;
                cbClip.Unchecked += (_, _) => _engine.EnableClipboardHistory = false;
                cbWeather.Checked += (_, _) => _engine.EnableNetworkWeather = true;
                cbWeather.Unchecked += (_, _) => _engine.EnableNetworkWeather = false;
                cbCurr.Checked += (_, _) => _engine.EnableNetworkCurrency = true;
                cbCurr.Unchecked += (_, _) => _engine.EnableNetworkCurrency = false;
                panel.Children.Add(cbClip);
                panel.Children.Add(cbWeather);
                panel.Children.Add(cbCurr);
                break;
            }

            case 8:
                panel.Children.Add(MakeInfoText("• Alt + Space — Command Space 3.0\n• Ctrl + Alt + Space — Control Center 2.0\n• Alt + Shift + E — Desktop Canvas Edit Mode\n• Alt + Shift + S — Shelf\n• Alt + Shift + W — Workspaces\n• Alt + Shift + R — Dynamic Core Monitor Switch"));
                break;

            default:
                panel.Children.Add(MakeInfoText(tr
                    ? $"Dil: {_engine.SelectedLanguage.ToUpperInvariant()} · Tema: {_engine.SelectedThemeId} · Şablon: {_engine.SelectedTemplateId}\nTamamla düğmesine basarak masaüstü ortamını başlat."
                    : $"Language: {_engine.SelectedLanguage.ToUpperInvariant()} · Theme: {_engine.SelectedThemeId} · Template: {_engine.SelectedTemplateId}\nClick Finish to launch your desktop environment."));
                break;
        }

        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
    }

    private static TextBlock MakeInfoText(string text)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 6)
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        return tb;
    }
}
