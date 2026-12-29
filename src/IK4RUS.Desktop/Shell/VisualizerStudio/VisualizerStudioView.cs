using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.DesignSystem.Controls;
using IK4RUS.Desktop.Localization;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Shell.VisualizerStudio;

/// <summary>
/// Interactive WPF Visualizer Studio 2.0 control (Section 8).
/// Provides live preview backed by the single shared SharedAudioSpectrumService,
/// full tuning for all 8 styles & DSP/visual parameters (FFT size, frequency range,
/// sensitivity, bass boost, attack/release, smoothing, peak hold, bar count, colors, FPS),
/// preset save/delete, and `.ikpreset` import/export with live TR/EN localization.
/// </summary>
public sealed class VisualizerStudioView : UserControl, IDisposable
{
    private sealed record FreqRangeOption(string Id, string LabelTr, string LabelEn, float MinHz, float MaxHz)
    {
        public override string ToString() => LocalizationService.Instance.IsTurkish ? LabelTr : LabelEn;
    }

    private static readonly FreqRangeOption[] FreqRanges =
    [
        new("full", "Tam (36–15.5k Hz)", "Full (36–15.5k Hz)", 36f, 15500f),
        new("bass", "Bas Odak (20–600 Hz)", "Bass Focus (20–600 Hz)", 20f, 600f),
        new("vocal", "Vokal/Orta (120–6k Hz)", "Vocal/Mid (120–6k Hz)", 120f, 6000f),
        new("bright", "Parlak (250–18k Hz)", "Bright (250–18k Hz)", 250f, 18000f)
    ];

    private readonly Ik4rusServiceHub _hub;
    private readonly TextBlock _hdr;
    private readonly AudioVisualizerControl _preview;
    private readonly ComboBox _presetCombo;
    private readonly ComboBox _styleCombo;
    private readonly ComboBox _orientationCombo;
    private readonly ComboBox _fpsCombo;
    private readonly ComboBox _fftSizeCombo;
    private readonly ComboBox _freqRangeCombo;
    private readonly TextBox _nameBox;
    private readonly TextBox _primaryColorBox;
    private readonly TextBox _secondaryColorBox;
    private readonly Slider _barCountSlider;
    private readonly Slider _gainSlider;
    private readonly Slider _bassSlider;
    private readonly Slider _attackSlider;
    private readonly Slider _releaseSlider;
    private readonly Slider _smoothingSlider;
    private readonly Slider _glowSlider;
    private readonly TextBlock _barCountLbl;
    private readonly TextBlock _gainLbl;
    private readonly TextBlock _bassLbl;
    private readonly TextBlock _attackLbl;
    private readonly TextBlock _releaseLbl;
    private readonly TextBlock _smoothingLbl;
    private readonly TextBlock _glowLbl;
    private readonly CheckBox _peakHoldCheck;
    private readonly CheckBox _gradientCheck;
    private readonly CheckBox _albumSyncCheck;
    private readonly CheckBox _mirroredCheck;
    private readonly CheckBox _hideSilenceCheck;
    private readonly CheckBox _transparentCheck;
    private readonly Button _applyBtn;
    private readonly Button _saveCustomBtn;
    private readonly Button _deleteCustomBtn;
    private readonly Button _exportBtn;
    private readonly Button _importBtn;
    private readonly TextBlock _statusText;

    private IDisposable? _spectrumSub;
    private VisualizerPreset _working;
    private bool _loading;
    private bool _disposed;

    public AudioVisualizerControl LivePreviewControl => _preview;
    public VisualizerPreset WorkingPreset => _working.Clone();
    public bool IsPreviewSubscribed => _spectrumSub is not null;

    public event Action<VisualizerPreset>? PresetApplied;

    public VisualizerStudioView(Ik4rusServiceHub hub, bool subscribeImmediately = true)
    {
        _hub = hub;
        _working = hub.VisualizerPresets.ActivePreset;
        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "FontSizeBody");

        var root = new StackPanel { Margin = new Thickness(8) };

        _hdr = new TextBlock
        {
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _hdr.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _hdr.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        root.Children.Add(_hdr);

        _preview = new AudioVisualizerControl { Height = 104, HorizontalAlignment = HorizontalAlignment.Stretch };
        var previewBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 10),
            Child = _preview
        };
        previewBorder.SetResourceReference(Border.BackgroundProperty, "ElevatedSurfaceBrush");
        previewBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrushToken");
        root.Children.Add(previewBorder);

        // Preset & style selectors
        var topRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _presetCombo = new ComboBox { DisplayMemberPath = nameof(VisualizerPreset.Name) };
        _presetCombo.SelectionChanged += (_, _) =>
        {
            if (_loading || _presetCombo.SelectedItem is not VisualizerPreset selected) return;
            LoadPresetIntoControls(selected);
        };
        Grid.SetColumn(_presetCombo, 0);
        topRow.Children.Add(_presetCombo);

        _styleCombo = new ComboBox { ItemsSource = Enum.GetValues<VisualizerStyle>() };
        _styleCombo.SelectionChanged += (_, _) => CommitControlChanges();
        Grid.SetColumn(_styleCombo, 2);
        topRow.Children.Add(_styleCombo);
        root.Children.Add(topRow);

        _nameBox = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
        _nameBox.TextChanged += (_, _) => { if (!_loading) _working.Name = _nameBox.Text; };
        root.Children.Add(_nameBox);

        // Parameter sliders
        (_barCountLbl, _barCountSlider) = AddLabeledSlider(root, "Çubuk / Nokta Sayısı", 6, 64, 24);
        (_gainLbl, _gainSlider) = AddLabeledSlider(root, "Hassasiyet / Gain (0.25–3.0)", 0.25, 3.0, 1.0);
        (_bassLbl, _bassSlider) = AddLabeledSlider(root, "Bass Boost (0.5–2.5)", 0.5, 2.5, 1.15);
        (_attackLbl, _attackSlider) = AddLabeledSlider(root, "Attack (0.05–1.0)", 0.05, 1.0, 0.62);
        (_releaseLbl, _releaseSlider) = AddLabeledSlider(root, "Release (0.02–0.8)", 0.02, 0.8, 0.18);
        (_smoothingLbl, _smoothingSlider) = AddLabeledSlider(root, "Smoothing (0.0–0.95)", 0.0, 0.95, 0.35);
        (_glowLbl, _glowSlider) = AddLabeledSlider(root, "Glow Yoğunluğu", 0.0, 1.0, 0.28);

        // Orientation + FPS + FFT Size + Frequency Range row
        var metaRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 6), VerticalAlignment = VerticalAlignment.Center };
        _orientationCombo = new ComboBox { ItemsSource = Enum.GetValues<VisualizerOrientation>(), Width = 104, Margin = new Thickness(0, 0, 6, 4) };
        _orientationCombo.SelectionChanged += (_, _) => CommitControlChanges();
        _fpsCombo = new ComboBox { ItemsSource = new[] { 15, 30, 60 }, Width = 62, Margin = new Thickness(0, 0, 6, 4), ToolTip = "FPS" };
        _fpsCombo.SelectionChanged += (_, _) => CommitControlChanges();
        var fftLabel = new TextBlock { Text = "FFT:", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 4) };
        fftLabel.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        _fftSizeCombo = new ComboBox { ItemsSource = new[] { 512, 1024, 2048 }, Width = 72, Margin = new Thickness(0, 0, 6, 4), ToolTip = "FFT (512 / 1024 / 2048)" };
        _fftSizeCombo.SelectionChanged += (_, _) => CommitControlChanges();
        _freqRangeCombo = new ComboBox { ItemsSource = FreqRanges, Width = 152, Margin = new Thickness(0, 0, 6, 4) };
        _freqRangeCombo.SelectionChanged += (_, _) => CommitControlChanges();
        metaRow.Children.Add(_orientationCombo);
        metaRow.Children.Add(_fpsCombo);
        metaRow.Children.Add(fftLabel);
        metaRow.Children.Add(_fftSizeCombo);
        metaRow.Children.Add(_freqRangeCombo);
        root.Children.Add(metaRow);

        // Primary / Secondary color HEX row
        var colorRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Center };
        var c1Lbl = new TextBlock { Text = "HEX 1:", FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 2) };
        c1Lbl.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        _primaryColorBox = new TextBox { Width = 84, FontSize = 11, Margin = new Thickness(0, 0, 10, 2) };
        _primaryColorBox.SetResourceReference(TextBox.FontFamilyProperty, "FontMono");
        _primaryColorBox.TextChanged += (_, _) => { if (!_loading && VisualizerPreset.IsValidHex(_primaryColorBox.Text)) CommitControlChanges(); };
        var c2Lbl = new TextBlock { Text = "HEX 2:", FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 2) };
        c2Lbl.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        _secondaryColorBox = new TextBox { Width = 84, FontSize = 11, Margin = new Thickness(0, 0, 6, 2) };
        _secondaryColorBox.SetResourceReference(TextBox.FontFamilyProperty, "FontMono");
        _secondaryColorBox.TextChanged += (_, _) => { if (!_loading && VisualizerPreset.IsValidHex(_secondaryColorBox.Text)) CommitControlChanges(); };
        colorRow.Children.Add(c1Lbl);
        colorRow.Children.Add(_primaryColorBox);
        colorRow.Children.Add(c2Lbl);
        colorRow.Children.Add(_secondaryColorBox);
        root.Children.Add(colorRow);

        // Toggle options
        var toggles = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _peakHoldCheck = MakeCheck("Peak Hold", toggles);
        _gradientCheck = MakeCheck("Gradient", toggles);
        _albumSyncCheck = MakeCheck("Album Sync", toggles);
        _mirroredCheck = MakeCheck("Aynala", toggles);
        _hideSilenceCheck = MakeCheck("Sessizlikte Gizle", toggles);
        _transparentCheck = MakeCheck("Şeffaf Arka Plan", toggles);
        root.Children.Add(toggles);

        // Action buttons
        var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        _applyBtn = new Button { Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 4, 10, 4) };
        _applyBtn.Click += (_, _) => ApplyWorkingPreset();
        _saveCustomBtn = new Button { Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 4, 10, 4) };
        _saveCustomBtn.Click += (_, _) => SaveAsCustomPreset();
        _deleteCustomBtn = new Button { Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(9, 4, 9, 4) };
        _deleteCustomBtn.Click += (_, _) => DeleteCurrentCustomPreset();
        _exportBtn = new Button { Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(9, 4, 9, 4) };
        _exportBtn.Click += (_, _) => PromptExportPreset();
        _importBtn = new Button { Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(9, 4, 9, 4) };
        _importBtn.Click += (_, _) => PromptImportPreset();
        actions.Children.Add(_applyBtn);
        actions.Children.Add(_saveCustomBtn);
        actions.Children.Add(_deleteCustomBtn);
        actions.Children.Add(_exportBtn);
        actions.Children.Add(_importBtn);
        root.Children.Add(actions);

        _statusText = new TextBlock { FontSize = 11, Opacity = 0.85, TextWrapping = TextWrapping.Wrap };
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_statusText);

        Shell.DesktopCanvas.WidgetUiFactory.ApplyStudioControlStyles(root, primaryAccentButton: _applyBtn);
        Content = root;

        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        RefreshLocalizedUi();
        RefreshPresetList();
        LoadPresetIntoControls(_working);
        IsVisibleChanged += OnIsVisibleChanged;
        if (subscribeImmediately)
            AttachSpectrumSubscription();
    }

    private void OnLanguageChanged()
    {
        if (_disposed) return;
        Dispatcher.BeginInvoke(RefreshLocalizedUi);
    }

    public void RefreshLocalizedUi()
    {
        if (_disposed) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        _hdr.Text = tr ? "VISUALIZER STUDIO 2.0 · 8 GERÇEK WASAPI MODU" : "VISUALIZER STUDIO 2.0 · 8 REAL WASAPI MODES";
        _barCountLbl.Text = tr ? "Çubuk / Nokta Sayısı" : "Bar / Dot Count";
        _gainLbl.Text = tr ? "Hassasiyet / Gain (0.25–3.0)" : "Sensitivity / Gain (0.25–3.0)";
        _bassLbl.Text = tr ? "Bas Vurgusu (0.5–2.5)" : "Bass Boost (0.5–2.5)";
        _attackLbl.Text = tr ? "Saldırı / Attack (0.05–1.0)" : "Attack (0.05–1.0)";
        _releaseLbl.Text = tr ? "Bırakma / Release (0.02–0.8)" : "Release (0.02–0.8)";
        _smoothingLbl.Text = tr ? "Yumuşatma / Smoothing (0.0–0.95)" : "Smoothing (0.0–0.95)";
        _glowLbl.Text = tr ? "Parlama Yoğunluğu" : "Glow Intensity";
        _mirroredCheck.Content = tr ? "Aynala" : "Mirrored";
        _hideSilenceCheck.Content = tr ? "Sessizlikte Gizle" : "Hide on Silence";
        _transparentCheck.Content = tr ? "Şeffaf Arka Plan" : "Transparent Background";
        _applyBtn.Content = tr ? "Uygula" : "Apply";
        _saveCustomBtn.Content = tr ? "Yeni Preset Kaydet" : "Save Custom Preset";
        _deleteCustomBtn.Content = tr ? "Özel Preseti Sil" : "Delete Custom";
        _exportBtn.Content = tr ? "Dışa Aktar (.ikpreset)" : "Export (.ikpreset)";
        _importBtn.Content = tr ? "İçe Aktar" : "Import";
        _freqRangeCombo.Items.Refresh();

        AutomationProperties.SetName(_presetCombo, tr ? "Visualizer preseti" : "Visualizer preset");
        AutomationProperties.SetName(_styleCombo, tr ? "Visualizer stili" : "Visualizer style");
        AutomationProperties.SetName(_fftSizeCombo, tr ? "FFT boyutu" : "FFT size");
        AutomationProperties.SetName(_freqRangeCombo, tr ? "Frekans aralığı" : "Frequency range");
        AutomationProperties.SetName(_applyBtn, (string)_applyBtn.Content);
        AutomationProperties.SetName(_saveCustomBtn, (string)_saveCustomBtn.Content);
        AutomationProperties.SetName(_deleteCustomBtn, (string)_deleteCustomBtn.Content);
        AutomationProperties.SetName(_exportBtn, (string)_exportBtn.Content);
        AutomationProperties.SetName(_importBtn, (string)_importBtn.Content);
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_disposed) return;
        SetPreviewActive(IsVisible);
    }

    public void SetPreviewActive(bool active)
    {
        if (_disposed) return;
        if (active)
        {
            if (_spectrumSub is null)
                AttachSpectrumSubscription();
        }
        else if (_spectrumSub is not null)
        {
            _spectrumSub.Dispose();
            _spectrumSub = null;
            _preview.SetQuiet();
        }
    }

    public void SelectStyle(VisualizerStyle style)
    {
        _styleCombo.SelectedItem = style;
        CommitControlChanges();
    }

    public void SelectFftSize(int fftSize)
    {
        int normalized = fftSize <= 512 ? 512 : fftSize >= 2048 ? 2048 : 1024;
        _fftSizeCombo.SelectedItem = normalized;
        CommitControlChanges();
    }

    public void SetPeakHoldEnabled(bool enabled)
    {
        _peakHoldCheck.IsChecked = enabled;
        CommitControlChanges();
    }

    public void SetSensitivityAndBass(float sensitivity, float bassBoost)
    {
        _gainSlider.Value = Math.Clamp(sensitivity, 0.25, 3.0);
        _bassSlider.Value = Math.Clamp(bassBoost, 0.5, 2.5);
        CommitControlChanges();
    }

    public void SetAttackAndRelease(float attack, float release)
    {
        _attackSlider.Value = Math.Clamp(attack, 0.05, 1.0);
        _releaseSlider.Value = Math.Clamp(release, 0.02, 0.8);
        CommitControlChanges();
    }

    public bool DeleteCurrentCustomPreset()
    {
        if (_working.IsBuiltIn) return false;
        string removedName = _working.Name;
        bool ok = _hub.VisualizerPresets.DeletePreset(_working.Id);
        if (ok)
        {
            _working = _hub.VisualizerPresets.ActivePreset;
            RefreshPresetList(_working.Id);
            LoadPresetIntoControls(_working);
            bool tr = LocalizationService.Instance.IsTurkish;
            _statusText.Text = tr ? $"Özel preset silindi: {removedName}" : $"Custom preset deleted: {removedName}";
        }
        return ok;
    }

    public VisualizerPreset ApplyWorkingPreset()
    {
        CommitControlChanges();
        _working.ClampAndSanitize();
        var saved = _hub.VisualizerPresets.SavePreset(_working, setActive: true);
        _hub.AudioSpectrum.ConfigureAnalyzerDsp(saved.FftSize, saved.Gain, saved.BassSensitivity, saved.PeakDecay);
        _hub.SettingsStore.Update(s =>
        {
            s.ActiveVisualizerPresetId = saved.Id;
            s.VisualizerExpandedFps = saved.TargetFps;
            s.VisualizerFftSize = saved.FftSize;
            s.VisualizerSensitivity = saved.Gain;
            s.VisualizerBassBoost = saved.BassSensitivity;
            s.VisualizerPeakHoldEnabled = saved.ShowPeakHold;
            s.VisualizerMode = saved.Style switch
            {
                VisualizerStyle.DotMatrix => "DotMatrix",
                VisualizerStyle.Waveform or VisualizerStyle.Oscilloscope => "Waveform",
                _ => "Bars"
            };
        });
        bool tr = LocalizationService.Instance.IsTurkish;
        _statusText.Text = tr
            ? $"Aktif preset: {saved.Name} ({saved.Style}, FFT {saved.FftSize}, Peak {(saved.ShowPeakHold ? "Açık" : "Kapalı")}, {saved.TargetFps} FPS)"
            : $"Active preset: {saved.Name} ({saved.Style}, FFT {saved.FftSize}, Peak {(saved.ShowPeakHold ? "On" : "Off")}, {saved.TargetFps} FPS)";
        PresetApplied?.Invoke(saved);
        return saved;
    }

    public VisualizerPreset SaveAsCustomPreset(string? customName = null)
    {
        CommitControlChanges();
        var clone = _working.Clone(
            newId: "custom-" + Guid.NewGuid().ToString("N")[..8],
            newName: string.IsNullOrWhiteSpace(customName) ? $"{_working.Name} Custom" : customName,
            isBuiltIn: false);
        var saved = _hub.VisualizerPresets.SavePreset(clone, setActive: true);
        _working = saved.Clone();
        _hub.SettingsStore.Update(s =>
        {
            s.ActiveVisualizerPresetId = saved.Id;
            s.VisualizerExpandedFps = saved.TargetFps;
        });
        RefreshPresetList(saved.Id);
        LoadPresetIntoControls(_working);
        bool tr = LocalizationService.Instance.IsTurkish;
        _statusText.Text = tr ? $"Özel preset kaydedildi: {saved.Name}" : $"Custom preset saved: {saved.Name}";
        PresetApplied?.Invoke(saved);
        return saved;
    }

    private void PromptExportPreset()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "IK4RUS Visualizer Preset (*.ikpreset)|*.ikpreset",
            FileName = $"{_working.Id}.ikpreset",
            Title = LocalizationService.Instance.IsTurkish ? "Preseti Dışa Aktar (.ikpreset)" : "Export Preset (.ikpreset)"
        };
        if (dlg.ShowDialog() == true)
            ExportCurrentPresetToFile(dlg.FileName);
    }

    private void PromptImportPreset()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "IK4RUS Visualizer Preset (*.ikpreset;*.json)|*.ikpreset;*.json",
            Title = LocalizationService.Instance.IsTurkish ? "Preset İçe Aktar (.ikpreset)" : "Import Preset (.ikpreset)"
        };
        if (dlg.ShowDialog() == true)
            ImportPresetFromFile(dlg.FileName);
    }

    public string ExportCurrentPresetToFile(string filePath)
    {
        CommitControlChanges();
        string json = _hub.VisualizerPresets.ExportIkPresetJson(_working.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        File.WriteAllText(filePath, json);
        bool tr = LocalizationService.Instance.IsTurkish;
        _statusText.Text = tr ? $"Dışa aktarıldı: {Path.GetFileName(filePath)}" : $"Exported: {Path.GetFileName(filePath)}";
        return json;
    }

    public (bool Success, string Message) ImportPresetFromFile(string filePath)
    {
        var res = _hub.VisualizerPresets.ImportIkPresetFile(filePath, saveToLibrary: true);
        bool tr = LocalizationService.Instance.IsTurkish;
        if (res.Success && res.Preset is not null)
        {
            RefreshPresetList(res.Preset.Id);
            LoadPresetIntoControls(res.Preset);
            _statusText.Text = tr ? $"İçe aktarıldı: {res.Preset.Name}" : $"Imported: {res.Preset.Name}";
            return (true, res.Message);
        }
        _statusText.Text = res.Message;
        return (false, res.Message);
    }

    private void RefreshPresetList(string? selectId = null)
    {
        _loading = true;
        var all = _hub.VisualizerPresets.GetAllPresets();
        _presetCombo.ItemsSource = all;
        string target = selectId ?? _working.Id;
        _presetCombo.SelectedItem = all.FirstOrDefault(p => p.Id.Equals(target, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault();
        _loading = false;
    }

    private void LoadPresetIntoControls(VisualizerPreset preset)
    {
        _loading = true;
        _working = preset.Clone();
        _styleCombo.SelectedItem = _working.Style;
        _nameBox.Text = _working.Name;
        _barCountSlider.Value = _working.BarCount;
        _gainSlider.Value = _working.Gain;
        _bassSlider.Value = _working.BassSensitivity;
        _attackSlider.Value = _working.Attack;
        _releaseSlider.Value = _working.Release;
        _smoothingSlider.Value = _working.Smoothing;
        _glowSlider.Value = _working.GlowIntensity;
        _orientationCombo.SelectedItem = _working.Orientation;
        _fpsCombo.SelectedItem = _working.TargetFps;
        _fftSizeCombo.SelectedItem = _working.FftSize <= 512 ? 512 : _working.FftSize >= 2048 ? 2048 : 1024;
        _freqRangeCombo.SelectedItem = FreqRanges.OrderBy(r => Math.Abs(r.MinHz - _working.MinFrequencyHz) + Math.Abs(r.MaxHz - _working.MaxFrequencyHz)).First();
        _primaryColorBox.Text = _working.PrimaryColorHex;
        _secondaryColorBox.Text = _working.SecondaryColorHex;
        _peakHoldCheck.IsChecked = _working.ShowPeakHold;
        _gradientCheck.IsChecked = _working.UseGradient;
        _albumSyncCheck.IsChecked = _working.AlbumSync;
        _mirroredCheck.IsChecked = _working.Mirrored;
        _hideSilenceCheck.IsChecked = _working.HideOnSilence;
        _transparentCheck.IsChecked = _working.TransparentBackground;
        _deleteCustomBtn.IsEnabled = !_working.IsBuiltIn;
        _loading = false;

        _preview.ApplyPreset(_working);
    }

    private void CommitControlChanges()
    {
        if (_loading) return;
        if (_styleCombo.SelectedItem is VisualizerStyle st) _working.Style = st;
        if (_orientationCombo.SelectedItem is VisualizerOrientation ori) _working.Orientation = ori;
        if (_fpsCombo.SelectedItem is int fps) _working.TargetFps = fps;
        if (_fftSizeCombo.SelectedItem is int fft) _working.FftSize = fft;
        if (_freqRangeCombo.SelectedItem is FreqRangeOption fr)
        {
            _working.MinFrequencyHz = fr.MinHz;
            _working.MaxFrequencyHz = fr.MaxHz;
        }
        if (VisualizerPreset.IsValidHex(_primaryColorBox.Text)) _working.PrimaryColorHex = _primaryColorBox.Text.Trim().ToUpperInvariant();
        if (VisualizerPreset.IsValidHex(_secondaryColorBox.Text)) _working.SecondaryColorHex = _secondaryColorBox.Text.Trim().ToUpperInvariant();
        _working.BarCount = (int)Math.Round(_barCountSlider.Value);
        _working.Gain = (float)_gainSlider.Value;
        _working.BassSensitivity = (float)_bassSlider.Value;
        _working.Attack = (float)_attackSlider.Value;
        _working.Release = (float)_releaseSlider.Value;
        _working.Smoothing = (float)_smoothingSlider.Value;
        _working.GlowIntensity = _glowSlider.Value;
        _working.ShowPeakHold = _peakHoldCheck.IsChecked == true;
        _working.UseGradient = _gradientCheck.IsChecked == true;
        _working.AlbumSync = _albumSyncCheck.IsChecked == true;
        _working.Mirrored = _mirroredCheck.IsChecked == true;
        _working.HideOnSilence = _hideSilenceCheck.IsChecked == true;
        _working.TransparentBackground = _transparentCheck.IsChecked == true;
        _working.ClampAndSanitize();
        _hub.AudioSpectrum.ConfigureAnalyzerDsp(_working.FftSize, _working.Gain, _working.BassSensitivity, _working.PeakDecay);
        _preview.ApplyPreset(_working);
    }

    private void AttachSpectrumSubscription()
    {
        if (_disposed || _hub.AudioSpectrum.State == ServiceLifecycleState.Disposed) return;
        _spectrumSub?.Dispose();
        _spectrumSub = _hub.AudioSpectrum.Subscribe("visualizer-studio-preview", frame =>
        {
            if (_disposed) return;
            _preview.Dispatcher.BeginInvoke(() =>
            {
                if (!_disposed) _preview.UpdateFrame(frame.ExpandedBands, frame.Waveform, frame.IsSilent);
            });
        }, desiredFps: _working.TargetFps);
    }

    private (TextBlock Label, Slider Slider) AddLabeledSlider(Panel parent, string label, double min, double max, double val)
    {
        var tb = new TextBlock { Text = label, FontSize = 11 };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        parent.Children.Add(tb);
        var s = new Slider { Minimum = min, Maximum = max, Value = val, Margin = new Thickness(0, 0, 0, 5) };
        s.ValueChanged += (_, _) => CommitControlChanges();
        parent.Children.Add(s);
        return (tb, s);
    }

    private CheckBox MakeCheck(string text, Panel parent)
    {
        var cb = new CheckBox { Content = text, Margin = new Thickness(0, 0, 12, 4) };
        cb.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        cb.Checked += (_, _) => CommitControlChanges();
        cb.Unchecked += (_, _) => CommitControlChanges();
        parent.Children.Add(cb);
        return cb;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        IsVisibleChanged -= OnIsVisibleChanged;
        _spectrumSub?.Dispose();
        _spectrumSub = null;
        _preview.SetQuiet();
    }
}
