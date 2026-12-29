using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.Corners;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.QuickWheel;

/// <summary>
/// Interactive V3.0 Pointer &amp; Gestures Studio hosted inside SettingsWindow:
/// - Quick Wheel (#16) Visual Editor &amp; Live Preview (4/6/8/12 wedges, submenus, app profiles, icons/labels/blur/accent/hold/animation)
/// - Shared Mouse Gestures (#8) Binding Editor &amp; Interactive Gesture Capture Pad (conflict-checked, zero keylogging)
/// - Smart Corners (#3) Per-Monitor Corner Assignments, Dwell/Cooldown &amp; Shared-Seam Guard
/// - Spotlight Cursor (#9) Shake Sensitivity, Radius, Duration, Style &amp; Appearance Controls
/// Fully TR/EN localized, theme-aware, and operates strictly on local config &amp; synthetic preview.
/// </summary>
public sealed class QuickWheelStudioView : UserControl
{
    private readonly QuickWheelService _wheelService;
    private readonly MouseGestureService _gestureService;
    private readonly SmartCornersService? _cornersService;
    private readonly SpotlightCursorService? _spotlightService;
    private readonly MonitorService? _monitorService;

    private readonly QuickWheelCanvasControl _previewCanvas = new();

    // Quick Wheel controls
    private readonly CheckBox _chkEnableWheel = new();
    private readonly CheckBox _chkEnableGestures = new();
    private readonly CheckBox _chkEnableCorners = new();
    private readonly CheckBox _chkEnableSpotlight = new();
    private readonly ComboBox _profileCombo = new();
    private readonly TextBox _newProfileProcessBox = new();
    private readonly Button _btnAddProfile = new();
    private readonly Button _btnDeleteProfile = new();
    private readonly ComboBox _wedgeCountCombo = new();
    private readonly ComboBox _triggerCombo = new();
    private readonly Slider _radiusSlider = new() { Minimum = 96, Maximum = 200, TickFrequency = 8, IsSnapToTickEnabled = true };
    private readonly Slider _opacitySlider = new() { Minimum = 0.65, Maximum = 1.0, TickFrequency = 0.05, IsSnapToTickEnabled = true };
    private readonly Slider _holdSlider = new() { Minimum = 80, Maximum = 500, TickFrequency = 20, IsSnapToTickEnabled = true };
    private readonly Slider _animSlider = new() { Minimum = 0, Maximum = 280, TickFrequency = 20, IsSnapToTickEnabled = true };
    private readonly CheckBox _chkShowIcons = new();
    private readonly CheckBox _chkShowLabels = new();
    private readonly CheckBox _chkEnableBlur = new();
    private readonly TextBox _accentHexBox = new();
    private readonly TextBlock _selectedWedgeHeader = new();
    private readonly TextBox _wedgeLabelBox = new();
    private readonly ComboBox _wedgeActionKindCombo = new();
    private readonly TextBox _wedgeTargetBox = new();
    private readonly Button _btnSaveWedge = new();
    private readonly TextBlock _statusText = new();

    // Mouse Gestures section
    private readonly TextBlock _gesturesHeader = new();
    private readonly ComboBox _gestureTriggerCombo = new();
    private readonly Border _gestureCapturePad = new();
    private readonly TextBlock _gesturePadLabel = new();
    private readonly List<GesturePoint> _padStrokePoints = [];
    private bool _padDrawing;
    private readonly TextBox _gesturePatternBox = new();
    private readonly ComboBox _gestureActionKindCombo = new();
    private readonly TextBox _gestureTargetBox = new();
    private readonly TextBox _gestureAppFilterBox = new();
    private readonly Button _btnAddGesture = new();
    private readonly TextBlock _gesturesSummaryText = new();

    // Smart Corners section
    private readonly TextBlock _cornersHeader = new();
    private readonly ComboBox _cornerMonitorCombo = new();
    private readonly ComboBox _cornerSlotCombo = new();
    private readonly ComboBox _cornerActionKindCombo = new();
    private readonly TextBox _cornerTargetBox = new();
    private readonly Button _btnSaveCorner = new();
    private readonly Slider _cornerDwellSlider = new() { Minimum = 120, Maximum = 900, TickFrequency = 20, IsSnapToTickEnabled = true };
    private readonly CheckBox _chkCornerSeamGuard = new();
    private readonly TextBlock _cornersStatusText = new();

    // Spotlight Cursor section
    private readonly TextBlock _spotlightHeader = new();
    private readonly ComboBox _spotlightSensitivityCombo = new();
    private readonly ComboBox _spotlightStyleCombo = new();
    private readonly Slider _spotlightRadiusSlider = new() { Minimum = 40, Maximum = 140, TickFrequency = 4, IsSnapToTickEnabled = true };
    private readonly Slider _spotlightDurationSlider = new() { Minimum = 800, Maximum = 5000, TickFrequency = 200, IsSnapToTickEnabled = true };
    private readonly TextBlock _spotlightStatusText = new();

    private QuickWheelProfile? _activeProfile;
    private int _selectedWedgeIndex;
    private bool _loading;

    public event Action? ConfigUpdated;
    public event Action<string>? NotificationRequested;

    public QuickWheelCanvasControl PreviewCanvas => _previewCanvas;
    public int SelectedWedgeIndex => _selectedWedgeIndex;

    public QuickWheelStudioView(
        QuickWheelService wheelService,
        MouseGestureService gestureService,
        SmartCornersService? cornersService = null,
        SpotlightCursorService? spotlightService = null,
        MonitorService? monitorService = null)
    {
        _wheelService = wheelService;
        _gestureService = gestureService;
        _cornersService = cornersService;
        _spotlightService = spotlightService;
        _monitorService = monitorService;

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

    public bool AddAppProfile(string processName, int wedgeCount = 6)
    {
        string proc = (processName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(proc)) return false;

        var profile = new QuickWheelProfile
        {
            Name = proc,
            MatchProcessName = proc,
            WedgeCount = QuickWheelGeometry.NormalizeWedgeCount(wedgeCount),
            Wedges = QuickWheelService.CreateDefaultGlobalProfile().Wedges.Take(QuickWheelGeometry.NormalizeWedgeCount(wedgeCount)).ToList()
        };
        var saved = _wheelService.SaveProfile(profile);
        LoadFromServices();
        var match = (_profileCombo.ItemsSource as IEnumerable<QuickWheelProfile>)?.FirstOrDefault(p => p.Id == saved.Id);
        if (match is not null) _profileCombo.SelectedItem = match;
        ConfigUpdated?.Invoke();
        return true;
    }

    public (bool Saved, string? ConflictId) ApplyGestureBinding(string pattern, string actionKind, string target, string? appFilter = null)
    {
        var binding = new MouseGestureBinding
        {
            Name = $"{pattern.Trim().ToUpperInvariant()} → {target.Trim()}",
            Pattern = pattern,
            ActionKind = actionKind,
            ActionTarget = target.Trim(),
            AppProcessFilter = (appFilter ?? string.Empty).Trim(),
            Enabled = true
        };
        var res = _gestureService.AddOrUpdateBinding(binding);
        bool tr = LocalizationService.Instance.IsTurkish;
        _statusText.Text = res.Saved
            ? (tr ? $"Hareket eklendi: {binding.Pattern}" : $"Gesture saved: {binding.Pattern}")
            : (tr ? $"Hareket reddedildi ({res.ConflictBindingId ?? "geçersiz"})" : $"Gesture rejected ({res.ConflictBindingId ?? "invalid"})");
        UpdateGesturesSummary();
        if (res.Saved) ConfigUpdated?.Invoke();
        return res;
    }

    public (bool Saved, string? Reason) ApplyCornerBinding(string? monitorDevice, ScreenCorner corner, QuickWheelActionKind kind, string target)
    {
        if (_cornersService is null) return (false, "ServiceUnavailable");
        var res = _cornersService.SetCornerBinding(monitorDevice, corner, kind, target, enabled: kind != QuickWheelActionKind.None);
        bool tr = LocalizationService.Instance.IsTurkish;
        _cornersStatusText.Text = res.Saved
            ? (tr ? $"Köşe güncellendi: {corner}" : $"Corner updated: {corner}")
            : (tr ? $"Güvenlik reddi: {res.RejectionReason}" : $"Safety rejected: {res.RejectionReason}");
        if (res.Saved) ConfigUpdated?.Invoke();
        return res;
    }

    private void BuildLayout()
    {
        var root = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };

        // Top opt-in switches row (strictly OFF by default)
        var switchesRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var chk in new[] { _chkEnableWheel, _chkEnableGestures, _chkEnableCorners, _chkEnableSpotlight })
        {
            chk.Margin = new Thickness(0, 0, 16, 4);
            chk.Checked += (_, _) => OnToggleChanged();
            chk.Unchecked += (_, _) => OnToggleChanged();
            switchesRow.Children.Add(chk);
        }
        if (_cornersService is null) _chkEnableCorners.Visibility = Visibility.Collapsed;
        if (_spotlightService is null) _chkEnableSpotlight.Visibility = Visibility.Collapsed;
        root.Children.Add(switchesRow);

        // Two-column Quick Wheel Visual Editor + Live Interactive Preview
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

        // Profile selector + App profile creation/delete
        var profileRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        profileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _profileCombo.SelectionChanged += (_, _) => OnProfileSelectionChanged();
        Grid.SetColumn(_profileCombo, 0);
        profileRow.Children.Add(_profileCombo);

        _newProfileProcessBox.ToolTip = "App process (e.g. Code, chrome)";
        Grid.SetColumn(_newProfileProcessBox, 2);
        profileRow.Children.Add(_newProfileProcessBox);

        _btnAddProfile.Padding = new Thickness(8, 3, 8, 3);
        _btnAddProfile.Click += (_, _) =>
        {
            if (AddAppProfile(_newProfileProcessBox.Text))
                _newProfileProcessBox.Text = string.Empty;
        };
        Grid.SetColumn(_btnAddProfile, 4);
        profileRow.Children.Add(_btnAddProfile);

        _btnDeleteProfile.Padding = new Thickness(8, 3, 8, 3);
        _btnDeleteProfile.Click += (_, _) =>
        {
            if (_activeProfile is not null && _wheelService.DeleteProfile(_activeProfile.Id))
            {
                LoadFromServices();
                ConfigUpdated?.Invoke();
            }
        };
        Grid.SetColumn(_btnDeleteProfile, 6);
        profileRow.Children.Add(_btnDeleteProfile);
        editor.Children.Add(profileRow);

        // Wedge count + Activation trigger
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

        // Visual toggles: Icons / Labels / Blur + Accent Hex
        var visualFlags = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var cb in new[] { _chkShowIcons, _chkShowLabels, _chkEnableBlur })
        {
            cb.Margin = new Thickness(0, 0, 12, 4);
            cb.Checked += (_, _) => OnAppearanceOrTriggerChanged();
            cb.Unchecked += (_, _) => OnAppearanceOrTriggerChanged();
            visualFlags.Children.Add(cb);
        }
        _accentHexBox.Width = 86;
        _accentHexBox.ToolTip = "#RRGGBB";
        _accentHexBox.LostFocus += (_, _) => OnAppearanceOrTriggerChanged();
        visualFlags.Children.Add(_accentHexBox);
        editor.Children.Add(visualFlags);

        _radiusSlider.Margin = new Thickness(0, 0, 0, 4);
        _radiusSlider.ValueChanged += (_, _) => OnAppearanceOrTriggerChanged();
        editor.Children.Add(_radiusSlider);

        _opacitySlider.Margin = new Thickness(0, 0, 0, 4);
        _opacitySlider.ValueChanged += (_, _) => OnAppearanceOrTriggerChanged();
        editor.Children.Add(_opacitySlider);

        var timingRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _holdSlider.ValueChanged += (_, _) => OnAppearanceOrTriggerChanged();
        _animSlider.ValueChanged += (_, _) => OnAppearanceOrTriggerChanged();
        Grid.SetColumn(_holdSlider, 0);
        Grid.SetColumn(_animSlider, 2);
        timingRow.Children.Add(_holdSlider);
        timingRow.Children.Add(_animSlider);
        editor.Children.Add(timingRow);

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
        _statusText.Margin = new Thickness(0, 6, 0, 4);
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        editor.Children.Add(_statusText);

        mainGrid.Children.Add(editor);
        root.Children.Add(mainGrid);

        // ==================== Shared Mouse Gestures (#8) Section ====================
        var gestureCard = CreateSectionCard();
        var gestureStack = new StackPanel();
        _gesturesHeader.FontWeight = FontWeights.SemiBold;
        _gesturesHeader.FontSize = 12;
        _gesturesHeader.Margin = new Thickness(0, 0, 0, 6);
        _gesturesHeader.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        gestureStack.Children.Add(_gesturesHeader);

        var gestureRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        gestureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        gestureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        gestureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Interactive local gesture capture pad (purely inside Settings UI, zero OS hook!)
        _gestureCapturePad.Height = 64;
        _gestureCapturePad.CornerRadius = new CornerRadius(10);
        _gestureCapturePad.BorderThickness = new Thickness(1);
        _gestureCapturePad.SetResourceReference(Border.BackgroundProperty, "RecessedBrush");
        _gestureCapturePad.SetResourceReference(Border.BorderBrushProperty, "HairlineSubtleBrush");
        _gesturePadLabel.FontSize = 10;
        _gesturePadLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _gesturePadLabel.VerticalAlignment = VerticalAlignment.Center;
        _gesturePadLabel.TextAlignment = TextAlignment.Center;
        _gesturePadLabel.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        _gestureCapturePad.Child = _gesturePadLabel;
        _gestureCapturePad.MouseLeftButtonDown += OnGesturePadDown;
        _gestureCapturePad.MouseMove += OnGesturePadMove;
        _gestureCapturePad.MouseLeftButtonUp += OnGesturePadUp;
        Grid.SetColumn(_gestureCapturePad, 0);
        gestureRow.Children.Add(_gestureCapturePad);

        var gestureFields = new StackPanel();
        var gfTop = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        gfTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        gfTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        gfTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.7, GridUnitType.Star) });
        gfTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        gfTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _gestureTriggerCombo.ItemsSource = Enum.GetValues<GestureActivationTrigger>();
        _gestureTriggerCombo.SelectionChanged += (_, _) =>
        {
            if (!_loading && _gestureTriggerCombo.SelectedItem is GestureActivationTrigger gt)
            {
                _gestureService.Configure(_gestureService.IsEnabled, trigger: gt);
                ConfigUpdated?.Invoke();
            }
        };
        Grid.SetColumn(_gestureTriggerCombo, 0);
        gfTop.Children.Add(_gestureTriggerCombo);

        _gesturePatternBox.Text = "D-R";
        Grid.SetColumn(_gesturePatternBox, 2);
        gfTop.Children.Add(_gesturePatternBox);

        _gestureActionKindCombo.ItemsSource = new[] { "Ik4rusAction", "MediaControl", "SwitchDesktopSpace", "RestoreLayoutSlot", "OpenQuickWheel", "SafeHotkey" };
        _gestureActionKindCombo.SelectedIndex = 0;
        Grid.SetColumn(_gestureActionKindCombo, 4);
        gfTop.Children.Add(_gestureActionKindCombo);
        gestureFields.Children.Add(gfTop);

        var gfBottom = new Grid();
        gfBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        gfBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        gfBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.8, GridUnitType.Star) });
        gfBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        gfBottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _gestureTargetBox.Text = "control-center";
        Grid.SetColumn(_gestureTargetBox, 0);
        gfBottom.Children.Add(_gestureTargetBox);

        _gestureAppFilterBox.ToolTip = "Optional process filter";
        Grid.SetColumn(_gestureAppFilterBox, 2);
        gfBottom.Children.Add(_gestureAppFilterBox);

        _btnAddGesture.Padding = new Thickness(10, 4, 10, 4);
        _btnAddGesture.Click += (_, _) =>
        {
            string kind = _gestureActionKindCombo.SelectedItem as string ?? "Ik4rusAction";
            ApplyGestureBinding(_gesturePatternBox.Text, kind, _gestureTargetBox.Text, _gestureAppFilterBox.Text);
        };
        Grid.SetColumn(_btnAddGesture, 4);
        gfBottom.Children.Add(_btnAddGesture);
        gestureFields.Children.Add(gfBottom);

        Grid.SetColumn(gestureFields, 2);
        gestureRow.Children.Add(gestureFields);
        gestureStack.Children.Add(gestureRow);

        _gesturesSummaryText.FontSize = 10.5;
        _gesturesSummaryText.TextWrapping = TextWrapping.Wrap;
        _gesturesSummaryText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        gestureStack.Children.Add(_gesturesSummaryText);

        gestureCard.Child = gestureStack;
        root.Children.Add(gestureCard);

        // ==================== Smart Corners (#3) Section ====================
        if (_cornersService is not null)
        {
            var cornersCard = CreateSectionCard();
            var cStack = new StackPanel();
            _cornersHeader.FontWeight = FontWeights.SemiBold;
            _cornersHeader.FontSize = 12;
            _cornersHeader.Margin = new Thickness(0, 0, 0, 6);
            _cornersHeader.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            cStack.Children.Add(_cornersHeader);

            var cRow1 = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            cRow1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _cornerMonitorCombo.SelectionChanged += (_, _) => PopulateCornerEditorFromSelection();
            Grid.SetColumn(_cornerMonitorCombo, 0);
            cRow1.Children.Add(_cornerMonitorCombo);

            _cornerSlotCombo.ItemsSource = Enum.GetValues<ScreenCorner>();
            _cornerSlotCombo.SelectedIndex = 0;
            _cornerSlotCombo.SelectionChanged += (_, _) => PopulateCornerEditorFromSelection();
            Grid.SetColumn(_cornerSlotCombo, 2);
            cRow1.Children.Add(_cornerSlotCombo);

            _cornerActionKindCombo.ItemsSource = new[]
            {
                QuickWheelActionKind.None,
                QuickWheelActionKind.Ik4rusAction,
                QuickWheelActionKind.MediaControl,
                QuickWheelActionKind.SwitchDesktopSpace,
                QuickWheelActionKind.RestoreLayoutSlot,
                QuickWheelActionKind.OpenUrl,
                QuickWheelActionKind.SafeHotkey
            };
            _cornerActionKindCombo.SelectedItem = QuickWheelActionKind.Ik4rusAction;
            Grid.SetColumn(_cornerActionKindCombo, 4);
            cRow1.Children.Add(_cornerActionKindCombo);

            Grid.SetColumn(_cornerTargetBox, 6);
            cRow1.Children.Add(_cornerTargetBox);

            _btnSaveCorner.Padding = new Thickness(10, 4, 10, 4);
            _btnSaveCorner.Click += (_, _) =>
            {
                string? monDev = (_cornerMonitorCombo.SelectedItem as string);
                if (monDev == "(Global)") monDev = string.Empty;
                var corner = _cornerSlotCombo.SelectedItem is ScreenCorner sc ? sc : ScreenCorner.TopLeft;
                var kind = _cornerActionKindCombo.SelectedItem is QuickWheelActionKind k ? k : QuickWheelActionKind.None;
                ApplyCornerBinding(monDev, corner, kind, _cornerTargetBox.Text);
            };
            Grid.SetColumn(_btnSaveCorner, 8);
            cRow1.Children.Add(_btnSaveCorner);
            cStack.Children.Add(cRow1);

            var cRow2 = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            _cornerDwellSlider.Width = 170;
            _cornerDwellSlider.Margin = new Thickness(0, 0, 14, 0);
            _cornerDwellSlider.ValueChanged += (_, _) => OnCornersConfigChanged();
            _chkCornerSeamGuard.Checked += (_, _) => OnCornersConfigChanged();
            _chkCornerSeamGuard.Unchecked += (_, _) => OnCornersConfigChanged();
            cRow2.Children.Add(_cornerDwellSlider);
            cRow2.Children.Add(_chkCornerSeamGuard);
            cStack.Children.Add(cRow2);

            _cornersStatusText.FontSize = 10.5;
            _cornersStatusText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            cStack.Children.Add(_cornersStatusText);

            cornersCard.Child = cStack;
            root.Children.Add(cornersCard);
        }

        // ==================== Spotlight Cursor (#9) Section ====================
        if (_spotlightService is not null)
        {
            var spotCard = CreateSectionCard();
            var sStack = new StackPanel();
            _spotlightHeader.FontWeight = FontWeights.SemiBold;
            _spotlightHeader.FontSize = 12;
            _spotlightHeader.Margin = new Thickness(0, 0, 0, 6);
            _spotlightHeader.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            sStack.Children.Add(_spotlightHeader);

            var sRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            sRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _spotlightSensitivityCombo.ItemsSource = Enum.GetValues<ShakeSensitivity>();
            _spotlightSensitivityCombo.SelectionChanged += (_, _) => OnSpotlightConfigChanged();
            Grid.SetColumn(_spotlightSensitivityCombo, 0);
            sRow.Children.Add(_spotlightSensitivityCombo);

            _spotlightStyleCombo.ItemsSource = Enum.GetValues<SpotlightCursorStyle>();
            _spotlightStyleCombo.SelectionChanged += (_, _) => OnSpotlightConfigChanged();
            Grid.SetColumn(_spotlightStyleCombo, 2);
            sRow.Children.Add(_spotlightStyleCombo);

            _spotlightRadiusSlider.ValueChanged += (_, _) => OnSpotlightConfigChanged();
            Grid.SetColumn(_spotlightRadiusSlider, 4);
            sRow.Children.Add(_spotlightRadiusSlider);

            _spotlightDurationSlider.ValueChanged += (_, _) => OnSpotlightConfigChanged();
            Grid.SetColumn(_spotlightDurationSlider, 6);
            sRow.Children.Add(_spotlightDurationSlider);
            sStack.Children.Add(sRow);

            _spotlightStatusText.FontSize = 10.5;
            _spotlightStatusText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            sStack.Children.Add(_spotlightStatusText);

            spotCard.Child = sStack;
            root.Children.Add(spotCard);
        }

        Content = root;
    }

    private static Border CreateSectionCard()
    {
        var b = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 10, 0, 0),
            BorderThickness = new Thickness(1)
        };
        b.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
        b.SetResourceReference(Border.BorderBrushProperty, "HairlineSubtleBrush");
        return b;
    }

    private void OnGesturePadDown(object sender, MouseButtonEventArgs e)
    {
        _padDrawing = true;
        _padStrokePoints.Clear();
        var pt = e.GetPosition(_gestureCapturePad);
        _padStrokePoints.Add(new GesturePoint(pt.X, pt.Y, Environment.TickCount64));
        _gestureCapturePad.CaptureMouse();
    }

    private void OnGesturePadMove(object sender, MouseEventArgs e)
    {
        if (!_padDrawing) return;
        var pt = e.GetPosition(_gestureCapturePad);
        _padStrokePoints.Add(new GesturePoint(pt.X, pt.Y, Environment.TickCount64));
    }

    private void OnGesturePadUp(object sender, MouseButtonEventArgs e)
    {
        if (!_padDrawing) return;
        _padDrawing = false;
        _gestureCapturePad.ReleaseMouseCapture();
        var rec = MouseGestureRecognizer.Recognize(_padStrokePoints, dpiScale: 1.0, minSegmentDistanceDip: 18.0);
        if (!rec.WasCancelledInDeadzone && !string.IsNullOrEmpty(rec.Pattern))
        {
            _gesturePatternBox.Text = rec.Pattern;
            _gesturePadLabel.Text = rec.Pattern;
        }
    }

    private void LoadFromServices()
    {
        _loading = true;
        try
        {
            ApplyLocalization();
            _chkEnableWheel.IsChecked = _wheelService.IsEnabled;
            _chkEnableGestures.IsChecked = _gestureService.IsEnabled;
            if (_cornersService is not null) _chkEnableCorners.IsChecked = _cornersService.IsEnabled;
            if (_spotlightService is not null) _chkEnableSpotlight.IsChecked = _spotlightService.IsEnabled;

            var cfg = _wheelService.GetConfig();
            _triggerCombo.SelectedItem = cfg.ActivationTrigger;
            _radiusSlider.Value = Math.Clamp(cfg.OuterRadiusDip, 96, 200);
            _opacitySlider.Value = Math.Clamp(cfg.Opacity, 0.65, 1.0);
            _holdSlider.Value = Math.Clamp(cfg.HoldThresholdMs, 80, 500);
            _animSlider.Value = Math.Clamp(cfg.AnimationDurationMs, 0, 280);
            _chkShowIcons.IsChecked = cfg.ShowIcons;
            _chkShowLabels.IsChecked = cfg.ShowLabels;
            _chkEnableBlur.IsChecked = cfg.EnableBlur;
            _accentHexBox.Text = cfg.AccentHex ?? string.Empty;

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

            _gestureTriggerCombo.SelectedItem = _gestureService.ActivationTrigger;

            if (_cornersService is not null)
            {
                var monItems = new List<string> { "(Global)" };
                if (_monitorService is not null)
                {
                    foreach (var m in _monitorService.GetMonitors())
                        monItems.Add(m.DeviceName);
                }
                _cornerMonitorCombo.ItemsSource = monItems;
                _cornerMonitorCombo.SelectedIndex = 0;

                var cCfg = _cornersService.GetConfig();
                _cornerDwellSlider.Value = Math.Clamp(cCfg.DwellMs, 120, 900);
                _chkCornerSeamGuard.IsChecked = cCfg.GuardSharedMonitorSeams;
                PopulateCornerEditorFromSelection();
            }

            if (_spotlightService is not null)
            {
                var sCfg = _spotlightService.GetConfig();
                _spotlightSensitivityCombo.SelectedItem = sCfg.Sensitivity;
                _spotlightStyleCombo.SelectedItem = sCfg.Style;
                _spotlightRadiusSlider.Value = Math.Clamp(sCfg.RadiusDip, 40, 140);
                _spotlightDurationSlider.Value = Math.Clamp(sCfg.DisplayDurationMs, 800, 5000);
                UpdateSpotlightStatus();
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
                UpdateSpotlightStatus();
            });
    }

    private void ApplyLocalization()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _chkEnableWheel.Content = tr ? "Quick Wheel Etkin" : "Enable Quick Wheel";
        _chkEnableGestures.Content = tr ? "Fare Hareketleri Etkin" : "Enable Mouse Gestures";
        _chkEnableCorners.Content = tr ? "Akıllı Köşeler Etkin" : "Enable Smart Corners";
        _chkEnableSpotlight.Content = tr ? "Spotlight İmleç Etkin" : "Enable Spotlight Cursor";
        _chkShowIcons.Content = tr ? "İkonlar" : "Icons";
        _chkShowLabels.Content = tr ? "Etiketler" : "Labels";
        _chkEnableBlur.Content = tr ? "Buzlu Cam" : "Frosted Glass";
        _btnAddProfile.Content = tr ? "+ Profil" : "+ Profile";
        _btnDeleteProfile.Content = tr ? "Sil" : "Del";
        _btnSaveWedge.Content = tr ? "Dilimi Kaydet" : "Save Wedge";

        _gesturesHeader.Text = tr ? "Paylaşımlı Fare Hareketleri (#8) · Çizim Yakalama ve Atamalar" : "Shared Mouse Gestures (#8) · Capture Pad & Bindings";
        _gesturePadLabel.Text = tr ? "Burada\nçizerek\nyakala" : "Draw\ngesture\nhere";
        _btnAddGesture.Content = tr ? "Hareket Ekle" : "Add Gesture";

        _cornersHeader.Text = tr ? "Akıllı Köşeler (#3) · Monitör Bazlı Köşe Atamaları" : "Smart Corners (#3) · Per-Monitor Corner Actions";
        _btnSaveCorner.Content = tr ? "Kaydet" : "Save";
        _chkCornerSeamGuard.Content = tr ? "Çoklu monitör ek yeri koruması" : "Guard shared monitor seams";

        _spotlightHeader.Text = tr ? "Spotlight İmleç (#9) · Sallayarak Vurgula (Tıklama Geçirgen)" : "Spotlight Cursor (#9) · Shake to Highlight (Click-Through)";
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

    private void PopulateCornerEditorFromSelection()
    {
        if (_cornersService is null) return;
        string? monDev = _cornerMonitorCombo.SelectedItem as string;
        if (monDev == "(Global)") monDev = string.Empty;
        var corner = _cornerSlotCombo.SelectedItem is ScreenCorner sc ? sc : ScreenCorner.TopLeft;
        var b = _cornersService.ResolveBinding(monDev, corner);
        _cornerActionKindCombo.SelectedItem = b?.ActionKind ?? QuickWheelActionKind.None;
        _cornerTargetBox.Text = b?.ActionTarget ?? string.Empty;
        bool tr = LocalizationService.Instance.IsTurkish;
        var cCfg = _cornersService.GetConfig();
        _cornersStatusText.Text = tr
            ? $"Bekleme: {cCfg.DwellMs} ms · Soğuma: {cCfg.CooldownMs} ms · Paylaşımlı işaretçi koordinatörü (ek kanca yok)."
            : $"Dwell: {cCfg.DwellMs} ms · Cooldown: {cCfg.CooldownMs} ms · Shares pointer coordinator (zero extra hook).";
    }

    private void UpdateSpotlightStatus()
    {
        if (_spotlightService is null) return;
        var sCfg = _spotlightService.GetConfig();
        bool tr = LocalizationService.Instance.IsTurkish;
        _spotlightStatusText.Text = tr
            ? $"Hassasiyet: {sCfg.Sensitivity} · Stil: {sCfg.Style} · Yarıçap: {sCfg.RadiusDip:F0} DIP · Süre: {sCfg.DisplayDurationMs} ms · Odak çalmaz, tıklama geçirgen."
            : $"Sensitivity: {sCfg.Sensitivity} · Style: {sCfg.Style} · Radius: {sCfg.RadiusDip:F0} DIP · Duration: {sCfg.DisplayDurationMs} ms · Non-activating click-through.";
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
            accentHexOverride: cfg.AccentHex,
            showIcons: cfg.ShowIcons,
            showLabels: cfg.ShowLabels,
            enableBlur: cfg.EnableBlur);
    }

    private void UpdateGesturesSummary()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var bindings = _gestureService.GetBindings();
        _gesturesSummaryText.Text = tr
            ? $"Paylaşımlı Motor: {bindings.Count} hareket · Tetik: {_gestureService.ActivationTrigger} · Tam ekran/Oyun Modunda duraklatılır · Tuş kaydı yok."
            : $"Shared Engine: {bindings.Count} bindings · Trigger: {_gestureService.ActivationTrigger} · Suppressed in Fullscreen/Gaming · Zero keylogging.";
    }

    private void OnToggleChanged()
    {
        if (_loading) return;
        _wheelService.SetEnabled(_chkEnableWheel.IsChecked == true);
        _gestureService.Configure(_chkEnableGestures.IsChecked == true);
        _cornersService?.SetEnabled(_chkEnableCorners.IsChecked == true);
        _spotlightService?.SetEnabled(_chkEnableSpotlight.IsChecked == true);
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
            c.HoldThresholdMs = (int)Math.Round(_holdSlider.Value);
            c.AnimationDurationMs = (int)Math.Round(_animSlider.Value);
            c.ShowIcons = _chkShowIcons.IsChecked != false;
            c.ShowLabels = _chkShowLabels.IsChecked != false;
            c.EnableBlur = _chkEnableBlur.IsChecked != false;
            c.AccentHex = string.IsNullOrWhiteSpace(_accentHexBox.Text) ? null : _accentHexBox.Text.Trim();
        });
        RefreshPreview();
        ConfigUpdated?.Invoke();
    }

    private void OnCornersConfigChanged()
    {
        if (_loading || _cornersService is null) return;
        _cornersService.UpdateConfig(c =>
        {
            c.DwellMs = (int)Math.Round(_cornerDwellSlider.Value);
            c.GuardSharedMonitorSeams = _chkCornerSeamGuard.IsChecked != false;
        });
        PopulateCornerEditorFromSelection();
        ConfigUpdated?.Invoke();
    }

    private void OnSpotlightConfigChanged()
    {
        if (_loading || _spotlightService is null) return;
        _spotlightService.UpdateConfig(c =>
        {
            if (_spotlightSensitivityCombo.SelectedItem is ShakeSensitivity sens)
                c.Sensitivity = sens;
            if (_spotlightStyleCombo.SelectedItem is SpotlightCursorStyle st)
                c.Style = st;
            c.RadiusDip = _spotlightRadiusSlider.Value;
            c.DisplayDurationMs = (int)Math.Round(_spotlightDurationSlider.Value);
        });
        UpdateSpotlightStatus();
        ConfigUpdated?.Invoke();
    }

    public void Dispose()
    {
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
