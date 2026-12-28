using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.QuickWheel;

/// <summary>
/// Interactive visual editor & live preview for Quick Wheel (Feature #16) and shared
/// Mouse Gestures Engine (Feature #8). Hosted inside SettingsWindow; fully TR/EN localized
/// and theme-aware. Operates strictly on local config & synthetic preview (zero OS hooks).
/// </summary>
public sealed class QuickWheelStudioView : UserControl
{
    private readonly QuickWheelService _wheelService;
    private readonly MouseGestureService _gestureService;
    private readonly QuickWheelCanvasControl _previewCanvas = new();

    private readonly CheckBox _chkEnableWheel = new();
    private readonly CheckBox _chkEnableGestures = new();
    private readonly ComboBox _profileCombo = new();
    private readonly ComboBox _wedgeCountCombo = new();
    private readonly ComboBox _triggerCombo = new();
    private readonly Slider _radiusSlider = new() { Minimum = 96, Maximum = 200, TickFrequency = 8, IsSnapToTickEnabled = true };
    private readonly Slider _opacitySlider = new() { Minimum = 0.65, Maximum = 1.0, TickFrequency = 0.05, IsSnapToTickEnabled = true };
    private readonly TextBlock _selectedWedgeHeader = new();
    private readonly TextBox _wedgeLabelBox = new();
    private readonly ComboBox _wedgeActionKindCombo = new();
    private readonly TextBox _wedgeTargetBox = new();
    private readonly Button _btnSaveWedge = new();
    private readonly TextBlock _statusText = new();
    private readonly TextBlock _gesturesSummaryText = new();

    private QuickWheelProfile? _activeProfile;
    private int _selectedWedgeIndex;
    private bool _loading;

    public event Action? ConfigUpdated;
    public event Action<string>? NotificationRequested;

    public QuickWheelCanvasControl PreviewCanvas => _previewCanvas;
    public int SelectedWedgeIndex => _selectedWedgeIndex;

    public QuickWheelStudioView(QuickWheelService wheelService, MouseGestureService gestureService)
    {
        _wheelService = wheelService;
        _gestureService = gestureService;

        BuildLayout();
        LoadFromServices();
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    public void RefreshFromServices() => LoadFromServices();

    public void SelectWedgeForEdit(int index)
    {
        if (_activeProfile is null || index < 0 || index >= _activeProfile.WedgeCount) return;
        _selectedWedgeIndex = index;
        PopulateSelectedWedgeEditor();
        RefreshPreview();
    }

    public bool ApplyWedgeEdits(string label, QuickWheelActionKind kind, string target)
    {
        if (_activeProfile is null || _selectedWedgeIndex < 0 || _selectedWedgeIndex >= _activeProfile.Wedges.Count)
            return false;

        var candidate = _activeProfile.Wedges[_selectedWedgeIndex].DeepClone();
        bool tr = LocalizationService.Instance.IsTurkish;
        if (tr) candidate.LabelTr = label.Trim();
        else candidate.LabelEn = label.Trim();
        if (string.IsNullOrWhiteSpace(candidate.LabelEn)) candidate.LabelEn = candidate.LabelTr;
        if (string.IsNullOrWhiteSpace(candidate.LabelTr)) candidate.LabelTr = candidate.LabelEn;
        candidate.ActionKind = kind;
        candidate.ActionTarget = target.Trim();

        var safety = QuickWheelActionSafetyValidator.Validate(candidate);
        if (!safety.IsAllowed)
        {
            _statusText.Text = tr
                ? $"Güvenlik reddi: {safety.RejectionReason}"
                : $"Safety rejected: {safety.RejectionReason}";
            return false;
        }

        _activeProfile.Wedges[_selectedWedgeIndex] = candidate;
        _activeProfile = _wheelService.SaveProfile(_activeProfile);
        RefreshPreview();
        _statusText.Text = tr ? "Dilim güncellendi" : "Wedge updated";
        ConfigUpdated?.Invoke();
        NotificationRequested?.Invoke(_statusText.Text);
        return true;
    }

    private void BuildLayout()
    {
        var root = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };

        // Enable switches (opt-in OFF defaults)
        var switchesRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        _chkEnableWheel.Margin = new Thickness(0, 0, 18, 4);
        _chkEnableWheel.Checked += (_, _) => OnToggleChanged();
        _chkEnableWheel.Unchecked += (_, _) => OnToggleChanged();
        _chkEnableGestures.Margin = new Thickness(0, 0, 0, 4);
        _chkEnableGestures.Checked += (_, _) => OnToggleChanged();
        _chkEnableGestures.Unchecked += (_, _) => OnToggleChanged();
        switchesRow.Children.Add(_chkEnableWheel);
        switchesRow.Children.Add(_chkEnableGestures);
        root.Children.Add(switchesRow);

        // Two-column layout: Live Interactive Radial Preview (Left) + Controls & Wedge Editor (Right)
        var mainGrid = new Grid();
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var previewBorder = new Border
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top
        };
        previewBorder.SetResourceReference(Border.BackgroundProperty, "RecessedBrush");
        previewBorder.SetResourceReference(Border.BorderBrushProperty, "HairlineSubtleBrush");
        previewBorder.Child = _previewCanvas;
        Grid.SetColumn(previewBorder, 0);
        mainGrid.Children.Add(previewBorder);

        _previewCanvas.WedgeClicked += SelectWedgeForEdit;

        // Right editor panel
        var editor = new StackPanel();
        Grid.SetColumn(editor, 2);

        _profileCombo.Margin = new Thickness(0, 0, 0, 8);
        _profileCombo.SelectionChanged += (_, _) => OnProfileSelectionChanged();
        editor.Children.Add(_profileCombo);

        var rowCounts = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        rowCounts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowCounts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        rowCounts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });

        _wedgeCountCombo.ItemsSource = QuickWheelGeometry.SupportedWedgeCounts;
        _wedgeCountCombo.SelectionChanged += (_, _) => OnWedgeCountChanged();
        Grid.SetColumn(_wedgeCountCombo, 0);
        rowCounts.Children.Add(_wedgeCountCombo);

        _triggerCombo.ItemsSource = Enum.GetValues<GestureActivationTrigger>();
        _triggerCombo.SelectionChanged += (_, _) => OnAppearanceOrTriggerChanged();
        Grid.SetColumn(_triggerCombo, 2);
        rowCounts.Children.Add(_triggerCombo);
        editor.Children.Add(rowCounts);

        _radiusSlider.Margin = new Thickness(0, 0, 0, 6);
        _radiusSlider.ValueChanged += (_, _) => OnAppearanceOrTriggerChanged();
        editor.Children.Add(_radiusSlider);

        _opacitySlider.Margin = new Thickness(0, 0, 0, 10);
        _opacitySlider.ValueChanged += (_, _) => OnAppearanceOrTriggerChanged();
        editor.Children.Add(_opacitySlider);

        _selectedWedgeHeader.FontWeight = FontWeights.SemiBold;
        _selectedWedgeHeader.FontSize = 12;
        _selectedWedgeHeader.Margin = new Thickness(0, 0, 0, 6);
        _selectedWedgeHeader.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        editor.Children.Add(_selectedWedgeHeader);

        _wedgeLabelBox.Margin = new Thickness(0, 0, 0, 6);
        editor.Children.Add(_wedgeLabelBox);

        _wedgeActionKindCombo.ItemsSource = Enum.GetValues<QuickWheelActionKind>();
        _wedgeActionKindCombo.Margin = new Thickness(0, 0, 0, 6);
        editor.Children.Add(_wedgeActionKindCombo);

        _wedgeTargetBox.Margin = new Thickness(0, 0, 0, 8);
        editor.Children.Add(_wedgeTargetBox);

        _btnSaveWedge.Padding = new Thickness(12, 5, 12, 5);
        _btnSaveWedge.HorizontalAlignment = HorizontalAlignment.Left;
        _btnSaveWedge.Click += (_, _) =>
        {
            var kind = _wedgeActionKindCombo.SelectedItem is QuickWheelActionKind k ? k : QuickWheelActionKind.None;
            ApplyWedgeEdits(_wedgeLabelBox.Text, kind, _wedgeTargetBox.Text);
        };
        editor.Children.Add(_btnSaveWedge);

        _statusText.FontSize = 11;
        _statusText.Margin = new Thickness(0, 6, 0, 6);
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        editor.Children.Add(_statusText);

        _gesturesSummaryText.FontSize = 10.5;
        _gesturesSummaryText.TextWrapping = TextWrapping.Wrap;
        _gesturesSummaryText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        editor.Children.Add(_gesturesSummaryText);

        mainGrid.Children.Add(editor);
        root.Children.Add(mainGrid);
        Content = root;
    }

    private void LoadFromServices()
    {
        _loading = true;
        try
        {
            ApplyLocalization();
            _chkEnableWheel.IsChecked = _wheelService.IsEnabled;
            _chkEnableGestures.IsChecked = _gestureService.IsEnabled;

            var cfg = _wheelService.GetConfig();
            _triggerCombo.SelectedItem = cfg.ActivationTrigger;
            _radiusSlider.Value = Math.Clamp(cfg.OuterRadiusDip, 96, 200);
            _opacitySlider.Value = Math.Clamp(cfg.Opacity, 0.65, 1.0);

            var profiles = _wheelService.GetProfiles();
            _profileCombo.DisplayMemberPath = nameof(QuickWheelProfile.Name);
            _profileCombo.ItemsSource = profiles;
            _activeProfile = profiles.FirstOrDefault();
            _profileCombo.SelectedItem = _activeProfile;

            if (_activeProfile is not null)
            {
                _wedgeCountCombo.SelectedItem = _activeProfile.WedgeCount;
                _selectedWedgeIndex = Math.Clamp(_selectedWedgeIndex, 0, _activeProfile.WedgeCount - 1);
                PopulateSelectedWedgeEditor();
            }

            RefreshPreview();
            UpdateGesturesSummary();
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnLanguageChanged()
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(() =>
            {
                ApplyLocalization();
                PopulateSelectedWedgeEditor();
                RefreshPreview();
                UpdateGesturesSummary();
            });
    }

    private void ApplyLocalization()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _chkEnableWheel.Content = tr ? "Quick Wheel Etkin (İsteğe Bağlı)" : "Enable Quick Wheel (Opt-in)";
        _chkEnableGestures.Content = tr ? "Paylaşımlı Fare Hareketleri Etkin (İsteğe Bağlı)" : "Enable Shared Mouse Gestures (Opt-in)";
        _btnSaveWedge.Content = tr ? "Dilimi Kaydet" : "Save Wedge";
    }

    private void PopulateSelectedWedgeEditor()
    {
        if (_activeProfile is null || _selectedWedgeIndex < 0 || _selectedWedgeIndex >= _activeProfile.Wedges.Count)
            return;

        bool tr = LocalizationService.Instance.IsTurkish;
        var w = _activeProfile.Wedges[_selectedWedgeIndex];
        _selectedWedgeHeader.Text = tr
            ? $"Dilim #{_selectedWedgeIndex + 1} / {_activeProfile.WedgeCount} ({_activeProfile.Name})"
            : $"Wedge #{_selectedWedgeIndex + 1} / {_activeProfile.WedgeCount} ({_activeProfile.Name})";
        _wedgeLabelBox.Text = w.GetDisplayLabel(tr);
        _wedgeActionKindCombo.SelectedItem = w.ActionKind;
        _wedgeTargetBox.Text = w.ActionTarget;
    }

    private void RefreshPreview()
    {
        if (_activeProfile is null) return;
        var cfg = _wheelService.GetConfig();
        double previewRadius = Math.Min(134.0, cfg.OuterRadiusDip * 0.88);
        _previewCanvas.RenderWheel(
            _activeProfile.Wedges,
            _activeProfile.WedgeCount,
            previewRadius,
            cfg.InnerCancelRadiusDip * 0.88,
            _selectedWedgeIndex,
            isSubmenu: false,
            opacity: cfg.Opacity,
            accentHexOverride: cfg.AccentHex);
    }

    private void UpdateGesturesSummary()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var bindings = _gestureService.GetBindings();
        _gesturesSummaryText.Text = tr
            ? $"Paylaşımlı Hareket Motoru: {bindings.Count} kayıtlı hareket · Tam ekran ve Oyun Modunda otomatik duraklatılır · Tuş kaydı yok."
            : $"Shared Gesture Engine: {bindings.Count} bindings · Auto-suppressed in Fullscreen/Gaming · Zero keylogging.";
    }

    private void OnToggleChanged()
    {
        if (_loading) return;
        _wheelService.SetEnabled(_chkEnableWheel.IsChecked == true);
        _gestureService.Configure(_chkEnableGestures.IsChecked == true);
        ConfigUpdated?.Invoke();
    }

    private void OnProfileSelectionChanged()
    {
        if (_loading || _profileCombo.SelectedItem is not QuickWheelProfile p) return;
        _loading = true;
        try
        {
            _activeProfile = p.DeepClone();
            _wedgeCountCombo.SelectedItem = _activeProfile.WedgeCount;
            _selectedWedgeIndex = 0;
            PopulateSelectedWedgeEditor();
            RefreshPreview();
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnWedgeCountChanged()
    {
        if (_loading || _activeProfile is null || _wedgeCountCombo.SelectedItem is not int count) return;
        _activeProfile.WedgeCount = count;
        _activeProfile = _wheelService.SaveProfile(_activeProfile);
        _selectedWedgeIndex = Math.Clamp(_selectedWedgeIndex, 0, _activeProfile.WedgeCount - 1);
        PopulateSelectedWedgeEditor();
        RefreshPreview();
        ConfigUpdated?.Invoke();
    }

    private void OnAppearanceOrTriggerChanged()
    {
        if (_loading) return;
        _wheelService.UpdateConfig(c =>
        {
            if (_triggerCombo.SelectedItem is GestureActivationTrigger t)
                c.ActivationTrigger = t;
            c.OuterRadiusDip = _radiusSlider.Value;
            c.Opacity = _opacitySlider.Value;
        });
        RefreshPreview();
        ConfigUpdated?.Invoke();
    }

    public void Dispose()
    {
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
