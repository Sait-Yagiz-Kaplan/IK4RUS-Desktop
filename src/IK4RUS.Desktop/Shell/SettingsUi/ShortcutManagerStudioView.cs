using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Shell.SettingsUi;

/// <summary>
/// Central V3.0-DEV.8 Shortcut Manager Studio embedded in Settings -> Shortcuts.
/// Capabilities:
/// - Unified searchable & filterable catalog of ALL 13 global hotkeys, 15 editable actionable module-local shortcuts,
///   Explorer Quick Preview toggle, shared pointer/mouse triggers, Dynamic Core mouse actions, and explicitly labeled
///   fixed accessibility/dialog-navigation keys.
/// - Explicit in-app chord capture field (active ONLY while recording; zero global keyboard hook, zero keystroke logging/history).
/// - Red (Conflict) / Yellow (Risky) / Green (Clean) / Gray (Unavailable) evaluation including Windows reserved combos,
///   per-scope local duplicate prevention, TR-Q / TR-F / EN &amp; AltGr cautions, and disposable RegisterHotKey probing.
/// - Safe alternative suggestions with honest unknown app-local conflicts notice (never silently reassigns).
/// - Customizable non-global trigger enable/disable, sensitivity/delay, clear/disable-all &amp; reset controls.
/// - Opt-in per-app rules with independent enable/disable, pointer suppression, and Smart Profile binding,
///   plus Gaming Mode hotkey release/restore, transactional apply/rollback, and strict DI Dry-Run JSON import/export.
/// </summary>
public sealed class ShortcutManagerStudioView : UserControl, IDisposable
{
    private static readonly string[] BuiltInProfileChoices =
    [
        "None", "desktop", "developer", "gaming", "focus", "study", "night", "minimal", "presentation"
    ];

    private readonly SettingsStore _settingsStore;
    private readonly Ik4rusServiceHub? _serviceHub;
    private readonly IHotkeyAvailabilityProbe _probe;
    private readonly bool _ownsProbe;
    private readonly IShortcutProfilePortabilityService _portability;
    private readonly ShortcutTransactionCoordinator _transactions;

    private readonly TextBlock _headerText;
    private readonly TextBox _searchBox;
    private readonly ComboBox _categoryFilterCombo;
    private readonly ComboBox _layoutCombo;
    private readonly Button _resetAllBtn;
    private readonly Button _rollbackLastBtn;
    private readonly TextBlock _layoutInfoText;
    private readonly TextBlock _summaryBannerText;
    private readonly StackPanel _catalogListPanel;

    // Editor panel for selected editable global or actionable module-local shortcut
    private readonly TextBlock _editorTitleText;
    private readonly Border _captureBoxBorder;
    private readonly TextBox _captureBox;
    private readonly Button _recordToggleBtn;
    private readonly Button _applyChordBtn;
    private readonly Button _disableToggleBtn;
    private readonly Button _clearBtn;
    private readonly Button _probeBtn;
    private readonly Button _resetSingleBtn;
    private readonly TextBlock _editorFeedbackText;
    private readonly TextBlock _altHeaderText;
    private readonly WrapPanel _alternativesPanel;

    // Customizable Non-Global Bindings controls
    private readonly Border _nonGlobalCard;
    private readonly TextBlock _ngHeaderText;
    private readonly CheckBox _quickPreviewEnabledCheck;
    private readonly CheckBox _quickWheelEnabledCheck;
    private readonly CheckBox _mouseGesturesEnabledCheck;
    private readonly CheckBox _smartCornersEnabledCheck;
    private readonly CheckBox _spotlightEnabledCheck;
    private readonly ComboBox _qwTriggerCombo;
    private readonly ComboBox _qwHoldMsCombo;
    private readonly ComboBox _mgTriggerCombo;
    private readonly ComboBox _mgMinDipCombo;
    private readonly ComboBox _scDwellMsCombo;
    private readonly CheckBox _scSeamGuardCheck;
    private readonly ComboBox _spotSensCombo;
    private readonly ComboBox _coreWheelCombo;
    private readonly ComboBox _coreMiddleCombo;
    private readonly ComboBox _coreRightCombo;
    private readonly ComboBox _coreDoubleCombo;
    private readonly Button _applyNonGlobalBtn;
    private readonly Button _disableAllPointerBtn;
    private readonly Button _resetNonGlobalBtn;

    // Mouse arbitration, App Rules, and JSON Portability panels
    private readonly TextBlock _mouseHeaderText;
    private readonly StackPanel _mouseFindingsPanel;
    private readonly TextBlock _rulesHeaderText;
    private readonly CheckBox _gamingSuppressCheck;
    private readonly TextBlock _rulesRuntimeNote;
    private readonly TextBox _appRuleProcessBox;
    private readonly ComboBox _appRuleProfileCombo;
    private readonly CheckBox _appRuleDisableAllCheck;
    private readonly CheckBox _appRuleSuspendPointerCheck;
    private readonly Button _addRuleBtn;
    private readonly StackPanel _appRulesListPanel;
    private readonly TextBlock _jsonHeaderText;
    private readonly Button _exportJsonBtn;
    private readonly Button _dryRunBtn;
    private readonly Button _applyImportBtn;
    private readonly TextBox _profileJsonBox;
    private readonly TextBlock _importDryRunText;

    private string _selectedSlotId = "global.command_space";
    private bool _isRecordingChord;
    private ShortcutChord _stagedChord = ShortcutChord.Empty;
    private ShortcutProfileImportPlan? _pendingImportPlan;
    private bool _suppressUiEvents;
    private bool _disposed;

    public event Action? ShortcutsChanged;
    public event Action<string>? NotificationRequested;

    public bool IsRecordingChord => _isRecordingChord;
    public string SelectedSlotId => _selectedSlotId;
    public ShortcutChord StagedChord => _stagedChord;
    public ShortcutProfileImportPlan? PendingImportPlan => _pendingImportPlan;
    public ShortcutTransactionCoordinator TransactionCoordinator => _transactions;

    public ShortcutManagerStudioView(
        SettingsStore settingsStore,
        Ik4rusServiceHub? serviceHub = null,
        IHotkeyAvailabilityProbe? probe = null,
        IShortcutProfilePortabilityService? portabilityService = null,
        ShortcutTransactionCoordinator? transactionCoordinator = null)
    {
        _settingsStore = settingsStore;
        _serviceHub = serviceHub;
        _portability = portabilityService ?? ShortcutProfilePortabilityService.Default;
        if (probe is not null)
        {
            _probe = probe;
            _ownsProbe = false;
        }
        else
        {
            _probe = new Win32DisposableHotkeyProbe();
            _ownsProbe = true;
        }

        _transactions = transactionCoordinator ?? new ShortcutTransactionCoordinator(
            _settingsStore,
            _portability,
            appRulesProvider: () => _serviceHub?.ShortcutAppRules,
            nonGlobalServicesProvider: BuildNonGlobalServicesContext,
            windowPeekProvider: () => _serviceHub?.HasCreatedWindowPeek == true ? _serviceHub.WindowPeek : null,
            hasCreatedAppRules: () => _serviceHub?.HasCreatedShortcutAppRules == true);

        Unloaded += OnUnloaded;
        LocalizationService.Instance.LanguageChanged += ApplyLocalizedTexts;

        var root = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };

        // Header & Summary
        _headerText = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        };
        _headerText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        root.Children.Add(_headerText);

        _summaryBannerText = new TextBlock
        {
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _summaryBannerText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        root.Children.Add(_summaryBannerText);

        // Search + Filter + Layout bar
        var filterBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };

        _searchBox = new TextBox
        {
            Width = 195,
            Height = 28,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 8, 4)
        };
        _searchBox.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        _searchBox.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _searchBox.SetResourceReference(Control.BorderBrushProperty, "HairlineSubtleBrush");
        _searchBox.TextChanged += (_, _) => RefreshCatalog();
        filterBar.Children.Add(_searchBox);

        _categoryFilterCombo = new ComboBox
        {
            Width = 165,
            Height = 28,
            Margin = new Thickness(0, 0, 8, 4)
        };
        _categoryFilterCombo.SelectionChanged += (_, _) =>
        {
            if (!_suppressUiEvents) RefreshCatalog();
        };
        filterBar.Children.Add(_categoryFilterCombo);

        _layoutCombo = new ComboBox
        {
            Width = 135,
            Height = 28,
            Margin = new Thickness(0, 0, 8, 4),
            ItemsSource = new[] { "AutoDetect", "TurkishQ", "TurkishF", "EnglishUs" },
            SelectedItem = _settingsStore.Current.ShortcutKeyboardLayoutPreference ?? "AutoDetect"
        };
        if (_layoutCombo.SelectedIndex < 0) _layoutCombo.SelectedIndex = 0;
        _layoutCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressUiEvents) return;
            string pref = _layoutCombo.SelectedItem as string ?? "AutoDetect";
            _settingsStore.Update(s => s.ShortcutKeyboardLayoutPreference = pref);
            RefreshAll();
        };
        filterBar.Children.Add(_layoutCombo);

        _resetAllBtn = MakeActionButton(string.Empty);
        _resetAllBtn.Margin = new Thickness(0, 0, 6, 4);
        _resetAllBtn.Click += (_, _) => ResetAllDefaultsExplicit();
        filterBar.Children.Add(_resetAllBtn);

        _rollbackLastBtn = MakeActionButton(string.Empty);
        _rollbackLastBtn.Margin = new Thickness(0, 0, 0, 4);
        _rollbackLastBtn.IsEnabled = false;
        _rollbackLastBtn.Click += (_, _) => RollbackLastChangeExplicit();
        filterBar.Children.Add(_rollbackLastBtn);

        root.Children.Add(filterBar);

        _layoutInfoText = new TextBlock
        {
            FontSize = 10.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _layoutInfoText.SetResourceReference(TextBlock.ForegroundProperty, "InactiveBrush");
        root.Children.Add(_layoutInfoText);

        // Selected Shortcut Explicit Chord Editor Card (supports Global + Editable Actionable Local shortcuts)
        var editorCard = MakeCard();
        var editorStack = new StackPanel();
        _editorTitleText = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        _editorTitleText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        editorStack.Children.Add(_editorTitleText);

        var editorControls = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _captureBox = new TextBox
        {
            Width = 185,
            Height = 28,
            IsReadOnly = true,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(8, 3, 8, 3),
            FontFamily = new FontFamily("Consolas")
        };
        _captureBox.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        _captureBox.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _captureBox.SetResourceReference(Control.BorderBrushProperty, "HairlineSubtleBrush");
        _captureBox.PreviewKeyDown += CaptureBox_PreviewKeyDown;
        _captureBox.LostKeyboardFocus += (_, _) => StopChordRecording();

        _captureBoxBorder = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 6, 4),
            Child = _captureBox
        };
        _captureBoxBorder.SetResourceReference(Border.BorderBrushProperty, "HairlineSubtleBrush");
        editorControls.Children.Add(_captureBoxBorder);

        _recordToggleBtn = MakeActionButton(string.Empty);
        _recordToggleBtn.Click += (_, _) => ToggleChordRecording();
        editorControls.Children.Add(_recordToggleBtn);

        _applyChordBtn = MakeActionButton(string.Empty);
        _applyChordBtn.Click += (_, _) => ApplyStagedChordExplicit();
        editorControls.Children.Add(_applyChordBtn);

        _disableToggleBtn = MakeActionButton(string.Empty);
        _disableToggleBtn.Click += (_, _) => ToggleSelectedSlotDisabled();
        editorControls.Children.Add(_disableToggleBtn);

        _clearBtn = MakeActionButton(string.Empty);
        _clearBtn.Click += (_, _) => ClearSelectedSlotExplicit();
        editorControls.Children.Add(_clearBtn);

        _probeBtn = MakeActionButton(string.Empty);
        _probeBtn.Click += (_, _) => ProbeSelectedChordExplicit();
        editorControls.Children.Add(_probeBtn);

        _resetSingleBtn = MakeActionButton(string.Empty);
        _resetSingleBtn.Click += (_, _) => ResetSelectedSlotDefault();
        editorControls.Children.Add(_resetSingleBtn);

        editorStack.Children.Add(editorControls);

        _editorFeedbackText = new TextBlock
        {
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        };
        _editorFeedbackText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        editorStack.Children.Add(_editorFeedbackText);

        _altHeaderText = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 4)
        };
        _altHeaderText.SetResourceReference(TextBlock.ForegroundProperty, "InactiveBrush");
        editorStack.Children.Add(_altHeaderText);

        _alternativesPanel = new WrapPanel();
        editorStack.Children.Add(_alternativesPanel);

        editorCard.Child = editorStack;
        root.Children.Add(editorCard);

        // Scrollable Catalog List
        var catalogBorder = MakeCard();
        var scroll = new ScrollViewer
        {
            MaxHeight = 250,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        _catalogListPanel = new StackPanel();
        scroll.Content = _catalogListPanel;
        catalogBorder.Child = scroll;
        root.Children.Add(catalogBorder);

        // Customizable Non-Global Bindings (Explorer, Pointer Enable/Disable & Triggers, Sensitivity/Delay & Dynamic Core Surface)
        _nonGlobalCard = MakeCard();
        var ngStack = new StackPanel();
        _ngHeaderText = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        };
        _ngHeaderText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        ngStack.Children.Add(_ngHeaderText);

        _quickPreviewEnabledCheck = new CheckBox { Margin = new Thickness(0, 2, 0, 4) };
        _quickPreviewEnabledCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        ngStack.Children.Add(_quickPreviewEnabledCheck);

        var pointerEnableRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _quickWheelEnabledCheck = new CheckBox { Margin = new Thickness(0, 0, 12, 4) };
        _quickWheelEnabledCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _mouseGesturesEnabledCheck = new CheckBox { Margin = new Thickness(0, 0, 12, 4) };
        _mouseGesturesEnabledCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _smartCornersEnabledCheck = new CheckBox { Margin = new Thickness(0, 0, 12, 4) };
        _smartCornersEnabledCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _spotlightEnabledCheck = new CheckBox { Margin = new Thickness(0, 0, 12, 4) };
        _spotlightEnabledCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        pointerEnableRow.Children.Add(_quickWheelEnabledCheck);
        pointerEnableRow.Children.Add(_mouseGesturesEnabledCheck);
        pointerEnableRow.Children.Add(_smartCornersEnabledCheck);
        pointerEnableRow.Children.Add(_spotlightEnabledCheck);
        ngStack.Children.Add(pointerEnableRow);

        var pointerTriggers = Enum.GetNames<GestureActivationTrigger>();
        var ngRow1 = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _qwTriggerCombo = MakeCompactCombo(pointerTriggers, 138, "Quick Wheel Trigger");
        _qwHoldMsCombo = MakeCompactCombo(["100", "140", "180", "220", "280", "360", "500"], 76, "Quick Wheel Hold (ms)");
        _mgTriggerCombo = MakeCompactCombo(pointerTriggers, 138, "Mouse Gestures Trigger");
        _mgMinDipCombo = MakeCompactCombo(["16", "24", "32", "44", "64", "96"], 72, "Gesture Min Segment (DIP)");
        ngRow1.Children.Add(MakeLabeledControl("Quick Wheel:", _qwTriggerCombo));
        ngRow1.Children.Add(MakeLabeledControl("Hold ms:", _qwHoldMsCombo));
        ngRow1.Children.Add(MakeLabeledControl("Gestures:", _mgTriggerCombo));
        ngRow1.Children.Add(MakeLabeledControl("Min DIP:", _mgMinDipCombo));
        ngStack.Children.Add(ngRow1);

        var ngRow2 = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _scDwellMsCombo = MakeCompactCombo(["140", "180", "220", "280", "360", "500", "750"], 76, "Smart Corners Dwell (ms)");
        _scSeamGuardCheck = new CheckBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 4)
        };
        _scSeamGuardCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _spotSensCombo = MakeCompactCombo(Enum.GetNames<ShakeSensitivity>(), 92, "Spotlight Shake Sensitivity");
        ngRow2.Children.Add(MakeLabeledControl("Dwell ms:", _scDwellMsCombo));
        ngRow2.Children.Add(_scSeamGuardCheck);
        ngRow2.Children.Add(MakeLabeledControl("Spotlight:", _spotSensCombo));
        ngStack.Children.Add(ngRow2);

        var ngRow3 = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _coreWheelCombo = MakeCompactCombo(["Volume", "CycleMode", "None"], 104, "Core Wheel");
        _coreMiddleCombo = MakeCompactCombo(["PlayPauseOrMute", "Mute", "ControlCenter", "None"], 130, "Core Middle");
        _coreRightCombo = MakeCompactCombo(["ContextMenu", "ControlCenter", "Settings", "None"], 114, "Core Right");
        _coreDoubleCombo = MakeCompactCombo(["CommandSpace", "ControlCenter", "Settings", "None"], 124, "Core Double");
        ngRow3.Children.Add(MakeLabeledControl("Core Wheel:", _coreWheelCombo));
        ngRow3.Children.Add(MakeLabeledControl("Mid:", _coreMiddleCombo));
        ngRow3.Children.Add(MakeLabeledControl("Right:", _coreRightCombo));
        ngRow3.Children.Add(MakeLabeledControl("2xL:", _coreDoubleCombo));
        ngStack.Children.Add(ngRow3);

        var ngActionsRow = new WrapPanel();
        _applyNonGlobalBtn = MakeActionButton(string.Empty);
        _applyNonGlobalBtn.Click += (_, _) => ApplyNonGlobalBindingsFromUi();
        ngActionsRow.Children.Add(_applyNonGlobalBtn);

        _disableAllPointerBtn = MakeActionButton(string.Empty);
        _disableAllPointerBtn.Click += (_, _) => DisableAllPointerTriggersExplicit();
        ngActionsRow.Children.Add(_disableAllPointerBtn);

        _resetNonGlobalBtn = MakeActionButton(string.Empty);
        _resetNonGlobalBtn.Click += (_, _) => ResetNonGlobalDefaultsExplicit();
        ngActionsRow.Children.Add(_resetNonGlobalBtn);
        ngStack.Children.Add(ngActionsRow);

        _nonGlobalCard.Child = ngStack;
        root.Children.Add(_nonGlobalCard);

        // Shared Mouse Arbitration Card
        var mouseCard = MakeCard();
        var mouseStack = new StackPanel();
        _mouseHeaderText = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        };
        _mouseHeaderText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        mouseStack.Children.Add(_mouseHeaderText);
        _mouseFindingsPanel = new StackPanel();
        mouseStack.Children.Add(_mouseFindingsPanel);
        mouseCard.Child = mouseStack;
        root.Children.Add(mouseCard);

        // App-Specific Rules (independent Enable/Disable, Pointer Suppression, Bound Profile) & Gaming Mode Card
        var rulesCard = MakeCard();
        var rulesStack = new StackPanel();
        _rulesHeaderText = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        };
        _rulesHeaderText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        rulesStack.Children.Add(_rulesHeaderText);

        _gamingSuppressCheck = new CheckBox
        {
            Margin = new Thickness(0, 2, 0, 4),
            IsChecked = _settingsStore.Current.SuppressGlobalHotkeysInGamingMode
        };
        _gamingSuppressCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _gamingSuppressCheck.Checked += (_, _) => OnGamingSuppressToggled(true);
        _gamingSuppressCheck.Unchecked += (_, _) => OnGamingSuppressToggled(false);
        rulesStack.Children.Add(_gamingSuppressCheck);

        _rulesRuntimeNote = new TextBlock
        {
            FontSize = 10,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        };
        _rulesRuntimeNote.SetResourceReference(TextBlock.ForegroundProperty, "InactiveBrush");
        rulesStack.Children.Add(_rulesRuntimeNote);

        var ruleAddRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _appRuleProcessBox = new TextBox
        {
            Width = 135,
            Height = 26,
            Padding = new Thickness(6, 3, 6, 3),
            Margin = new Thickness(0, 0, 6, 4)
        };
        _appRuleProcessBox.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        _appRuleProcessBox.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _appRuleProcessBox.SetResourceReference(Control.BorderBrushProperty, "HairlineSubtleBrush");
        ruleAddRow.Children.Add(_appRuleProcessBox);

        _appRuleProfileCombo = MakeCompactCombo(BuiltInProfileChoices, 108, "Optional Smart Profile Binding");
        ruleAddRow.Children.Add(_appRuleProfileCombo);

        _appRuleDisableAllCheck = new CheckBox
        {
            IsChecked = true,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 4)
        };
        _appRuleDisableAllCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        ruleAddRow.Children.Add(_appRuleDisableAllCheck);

        _appRuleSuspendPointerCheck = new CheckBox
        {
            IsChecked = true,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 4)
        };
        _appRuleSuspendPointerCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        ruleAddRow.Children.Add(_appRuleSuspendPointerCheck);

        _addRuleBtn = MakeActionButton(string.Empty);
        _addRuleBtn.Click += (_, _) => AddCustomAppRuleFromBox();
        ruleAddRow.Children.Add(_addRuleBtn);

        foreach (var preset in ShortcutAppRulesService.GetRecommendedOptInPresets())
        {
            var captured = preset;
            var presetBtn = MakeActionButton($"+ {captured.ProcessName}");
            presetBtn.ToolTip = captured.Notes;
            presetBtn.Click += (_, _) =>
            {
                var res = _transactions.UpsertAppRule(captured);
                RefreshAll();
                if (res.Committed)
                {
                    ShortcutsChanged?.Invoke();
                    NotificationRequested?.Invoke(T($"Uygulama kuralı eklendi: {captured.ProcessName}", $"Added app rule: {captured.ProcessName}"));
                }
            };
            ruleAddRow.Children.Add(presetBtn);
        }
        rulesStack.Children.Add(ruleAddRow);

        _appRulesListPanel = new StackPanel();
        rulesStack.Children.Add(_appRulesListPanel);
        rulesCard.Child = rulesStack;
        root.Children.Add(rulesCard);

        // Strict JSON Profile Export / Dry-Run Import Card
        var jsonCard = MakeCard();
        var jsonStack = new StackPanel();
        _jsonHeaderText = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        };
        _jsonHeaderText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        jsonStack.Children.Add(_jsonHeaderText);

        var jsonBtns = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _exportJsonBtn = MakeActionButton(string.Empty);
        _exportJsonBtn.Click += (_, _) => ExportJsonToBox();
        jsonBtns.Children.Add(_exportJsonBtn);

        _dryRunBtn = MakeActionButton(string.Empty);
        _dryRunBtn.Click += (_, _) => RunImportDryRun();
        jsonBtns.Children.Add(_dryRunBtn);

        _applyImportBtn = MakeActionButton(string.Empty);
        _applyImportBtn.IsEnabled = false;
        _applyImportBtn.Click += (_, _) => ApplyApprovedImportExplicit();
        jsonBtns.Children.Add(_applyImportBtn);
        jsonStack.Children.Add(jsonBtns);

        _profileJsonBox = new TextBox
        {
            Height = 76,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10.5
        };
        _profileJsonBox.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        _profileJsonBox.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _profileJsonBox.SetResourceReference(Control.BorderBrushProperty, "HairlineSubtleBrush");
        jsonStack.Children.Add(_profileJsonBox);

        _importDryRunText = new TextBlock
        {
            FontSize = 10.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0)
        };
        _importDryRunText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        jsonStack.Children.Add(_importDryRunText);

        jsonCard.Child = jsonStack;
        root.Children.Add(jsonCard);

        Content = root;
        ApplyLocalizedTexts();
    }

    public void ApplyLocalizedTexts()
    {
        if (_disposed) return;

        _suppressUiEvents = true;
        try
        {
            _headerText.Text = T(
                "V3.0-DEV.8 · Merkezi Kısayol, Uyumluluk ve Çakışma Yöneticisi",
                "V3.0-DEV.8 · Central Shortcut, Compatibility & Conflict Manager");

            _searchBox.ToolTip = T("Kısayol, modül veya tuş ara...", "Search shortcuts, modules, or keys...");

            int prevCatIdx = _categoryFilterCombo.SelectedIndex >= 0 ? _categoryFilterCombo.SelectedIndex : 0;
            _categoryFilterCombo.ItemsSource = new[]
            {
                T("Tümü", "All"),
                T("Küresel (13)", "Global (13)"),
                T("Fare & İşaretçi", "Mouse & Pointer"),
                T("Modül İçi (Düzenlenebilir + Sabit)", "Module-Local (Editable + Fixed)"),
                T("Çakışma / Riskli", "Conflicts / Risky")
            };
            _categoryFilterCombo.SelectedIndex = Math.Clamp(prevCatIdx, 0, 4);

            _resetAllBtn.Content = T("Tümünü Varsayılana Sıfırla", "Reset All Defaults");
            _rollbackLastBtn.Content = T("Son Değişikliği Geri Al", "Rollback Last Change");

            _captureBox.ToolTip = T(
                "Yalnızca Kayıt açıkken tuş kombinasyonunu yakalar (Esc iptal eder).",
                "Captures a chord ONLY while Record is active (Esc cancels).");
            _recordToggleBtn.Content = _isRecordingChord
                ? T("Kaydı Durdur", "Stop Recording")
                : T("Tuş Kaydet", "Record Chord");
            _applyChordBtn.Content = T("Uygula", "Apply");
            _clearBtn.Content = T("Temizle", "Clear");
            _probeBtn.Content = T("OS Test (RegisterHotKey)", "Probe OS");
            _resetSingleBtn.Content = T("Varsayılan", "Default");
            _altHeaderText.Text = T(
                "Güvenli Alternatif Önerileri (otomatik atanmaz · harici uygulama içi kısayollar API ile bilinemez):",
                "Safe Alternative Suggestions (never auto-assigned · third-party app-local shortcuts unknown to OS API):");

            _ngHeaderText.Text = T(
                "Özelleştirilebilir Küresel-Dışı Tetikleyiciler (Explorer / Fare Aç-Kapat & Hassasiyet / Dynamic Core)",
                "Customizable Non-Global Bindings (Explorer / Pointer Enable-Disable & Sensitivity / Dynamic Core)");
            _quickPreviewEnabledCheck.Content = T(
                "Explorer Quick Preview (Space — yalnızca File Explorer dosya listesinde pasif; Space sabit, aç/kapat düzenlenebilir)",
                "Explorer Quick Preview (Space — passive inside File Explorer file lists only; Space fixed, enable/disable editable)");
            _quickWheelEnabledCheck.Content = T("Quick Wheel Etkin", "Quick Wheel On");
            _mouseGesturesEnabledCheck.Content = T("Mouse Gestures Etkin", "Mouse Gestures On");
            _smartCornersEnabledCheck.Content = T("Smart Corners Etkin", "Smart Corners On");
            _spotlightEnabledCheck.Content = T("Spotlight Cursor Etkin", "Spotlight Cursor On");
            _scSeamGuardCheck.Content = T("Ortak Kenar Koruması", "Shared Seam Guard");
            _applyNonGlobalBtn.Content = T("Fare & Modül Tetikleyicilerini Uygula", "Apply Non-Global Bindings");
            _disableAllPointerBtn.Content = T("Tüm Fare Tetikleyicilerini Kapat", "Disable All Pointer Triggers");
            _resetNonGlobalBtn.Content = T("Varsayılana Sıfırla", "Reset Non-Global Defaults");

            _mouseHeaderText.Text = T(
                "Paylaşımlı Fare Tetikleyici Çakışma & Koruma Analizi (Quick Wheel / Gestures / Corners / Spotlight)",
                "Shared Mouse Trigger Arbitration & Native Input Preservation");

            _rulesHeaderText.Text = T(
                "Uygulama Bazlı Kısayol Kuralları, Profil Bağlama & Gaming Mode",
                "App-Specific Rules, Profile Binding & Gaming Mode Compatibility");
            _gamingSuppressCheck.Content = T(
                "Gaming Mode aktifken IK4RUS küresel kısayollarını OS tablosundan serbest bırak ve çıkınca geri yükle (isteğe bağlı, varsayılan KAPALI)",
                "Release IK4RUS global hotkeys (UnregisterHotKey) while Gaming Mode is active and restore on exit (opt-in, OFF by default)");
            _rulesRuntimeNote.Text = T(
                "Çalışma zamanı garantisi: Etkin kuraldaki uygulama odaklandığında ilgili IK4RUS küresel kısayolları Win32 UnregisterHotKey ile serbest bırakılır, bağlı profil varsa otomatik devreye girer ve odak ayrılınca geri yüklenir (EVENT_SYSTEM_FOREGROUND; yoklama/klavye hook'u yok).",
                "Runtime guarantee: When a matching app gains focus, affected IK4RUS global hotkeys are genuinely unregistered via Win32 UnregisterHotKey, any bound Smart Profile activates automatically (respecting manual override), and slots restore on focus exit (EVENT_SYSTEM_FOREGROUND; zero polling/keyboard hook).");
            _appRuleProcessBox.ToolTip = T("Süreç adı (ör. code, chrome, discord, steam)", "Process name (e.g. code, chrome, discord, steam)");
            _appRuleDisableAllCheck.Content = T("Tüm Küresel Kısayolları Duraklat", "Disable All Globals");
            _appRuleSuspendPointerCheck.Content = T("Fareyi Duraklat", "Suspend Pointer");
            _addRuleBtn.Content = T("Kural Ekle", "Add Rule");

            _jsonHeaderText.Text = T(
                "Kısayol Profili JSON Dışa Aktar / Ön-Doğrulamalı İçe Aktar (Dry-Run)",
                "Shortcut Profile JSON Export / Dry-Run Validated Import");
            _exportJsonBtn.Content = T("JSON Dışa Aktar", "Export JSON");
            _dryRunBtn.Content = T("Dry-Run Doğrula", "Validate Dry-Run");
            _applyImportBtn.Content = T("Onayla ve İçe Aktar", "Approve & Apply Import");
        }
        finally
        {
            _suppressUiEvents = false;
        }

        RefreshAll();
    }

    public KeyboardLayoutFamily GetSelectedLayoutFamily() =>
        (_layoutCombo.SelectedItem as string) switch
        {
            "TurkishQ" => KeyboardLayoutFamily.TurkishQ,
            "TurkishF" => KeyboardLayoutFamily.TurkishF,
            "EnglishUs" => KeyboardLayoutFamily.EnglishUs,
            _ => KeyboardLayoutFamily.AutoDetect
        };

    public void SelectSlot(string slotId)
    {
        var globalSlot = ShortcutCatalogFactory.FindGlobalSlot(slotId);
        if (globalSlot is not null)
        {
            _selectedSlotId = globalSlot.Id;
            StopChordRecording();
            var s = _settingsStore.Current;
            ShortcutChord.TryParse(globalSlot.GetModifiers(s), globalSlot.GetKey(s), out _stagedChord);
            RefreshEditorPanel(probeNow: false);
            return;
        }

        var localSlot = ShortcutCatalogFactory.FindLocalSlot(slotId);
        if (localSlot is not null)
        {
            _selectedSlotId = localSlot.Id;
            StopChordRecording();
            _stagedChord = ShortcutCatalogFactory.ResolveLocalSlotChord(_settingsStore.Current, localSlot);
            RefreshEditorPanel(probeNow: false);
            return;
        }

        // Non-global customizable entry -> bring Non-Global card into view
        if (slotId.StartsWith("mouse.", StringComparison.OrdinalIgnoreCase) ||
            slotId.Equals("explorer.quick_preview", StringComparison.OrdinalIgnoreCase))
        {
            StopChordRecording();
            _nonGlobalCard.BringIntoView();
        }
    }

    public bool CancelRecordingIfActive()
    {
        if (!_isRecordingChord) return false;
        StopChordRecording();
        _editorFeedbackText.Text = T("Kayıt iptal edildi.", "Recording cancelled.");
        return true;
    }

    public bool TryStageCapturedChord(Key key, Key systemKey, ModifierKeys modifiers)
    {
        if (!_isRecordingChord) return false;
        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            CancelRecordingIfActive();
            return false;
        }

        if (!ShortcutChord.TryFromWpfKeyEvent(key, systemKey, modifiers, out var chord))
            return false;

        _stagedChord = chord;
        StopChordRecording();
        RefreshEditorPanel(probeNow: false);
        return true;
    }

    public void RefreshAll()
    {
        _suppressUiEvents = true;
        try
        {
            _gamingSuppressCheck.IsChecked = _settingsStore.Current.SuppressGlobalHotkeysInGamingMode;
            _rollbackLastBtn.IsEnabled = _transactions.CanRollbackLastTransaction;
            var detected = Win32KeyboardLayoutInfo.DetectCurrentLayout();
            var selected = GetSelectedLayoutFamily();
            _layoutInfoText.Text = T(
                $"Algılanan Klavye Düzeni: {detected.DisplayNameTr} ({detected.KlidHex}) · Analiz Modu: {selected} · Not: Windows'ta AltGr = Ctrl+Alt olduğundan TR-Q/TR-F çakışmaları sarı uyarıyla işaretlenir.",
                $"Detected Keyboard Layout: {detected.DisplayNameEn} ({detected.KlidHex}) · Evaluation Mode: {selected} · Note: Windows maps AltGr to Ctrl+Alt, flagged for TR-Q/TR-F safety.");
            SyncNonGlobalUiControlsFromCurrent();
        }
        finally
        {
            _suppressUiEvents = false;
        }

        SelectSlot(_selectedSlotId);
        RefreshCatalog();
        RefreshMouseArbitration();
        RefreshAppRules();
    }

    private void RefreshCatalog()
    {
        var catalog = BuildCurrentCatalog();
        var evaluated = ShortcutConflictEvaluator.EvaluateCatalog(catalog, GetSelectedLayoutFamily(), osProbe: null);

        int redCount = evaluated.Count(e => e.Severity == ShortcutSeverity.Conflict);
        int yellowCount = evaluated.Count(e => e.Severity == ShortcutSeverity.Risky);
        int globalActive = evaluated.Count(e => e.Descriptor.Scope == ShortcutScopeKind.GlobalHotkey && e.Descriptor.IsEnabled);
        int localEditable = evaluated.Count(e => e.Descriptor.Scope == ShortcutScopeKind.ModuleLocal && e.Descriptor.IsEditable);

        _summaryBannerText.Text = T(
            $"Toplam {evaluated.Count} kayıt · Etkin Küresel: {globalActive}/13 · Düzenlenebilir Modül-İçi: {localEditable} · Çakışma (Kırmızı): {redCount} · Risk/Uyarı (Sarı): {yellowCount} · Harici uygulama içi kısayollar OS API ile kesin sorgulanamaz.",
            $"Total {evaluated.Count} entries · Active Global: {globalActive}/13 · Editable Module-Local: {localEditable} · Conflicts (Red): {redCount} · Risky (Yellow): {yellowCount} · Third-party app-local shortcuts cannot be enumerated via OS API.");

        string query = LocalizationService.FoldTurkish(_searchBox.Text?.Trim() ?? string.Empty);
        int catIdx = _categoryFilterCombo.SelectedIndex;

        _catalogListPanel.Children.Clear();
        foreach (var eval in evaluated)
        {
            var d = eval.Descriptor;
            if (catIdx == 1 && d.Scope != ShortcutScopeKind.GlobalHotkey) continue;
            if (catIdx == 2 && d.Scope is not (ShortcutScopeKind.MousePointerTrigger or ShortcutScopeKind.ExplorerScoped)) continue;
            if (catIdx == 3 && d.Scope != ShortcutScopeKind.ModuleLocal) continue;
            if (catIdx == 4 && eval.Severity is not (ShortcutSeverity.Conflict or ShortcutSeverity.Risky)) continue;

            if (!string.IsNullOrEmpty(query))
            {
                string hay = LocalizationService.FoldTurkish($"{d.ModuleName} {d.TitleTr} {d.TitleEn} {d.CurrentChordText} {d.DefaultChordText} {d.Id}");
                if (!hay.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            }

            _catalogListPanel.Children.Add(BuildCatalogRow(eval));
        }
    }

    private UIElement BuildCatalogRow(ShortcutEvaluationResult eval)
    {
        var d = eval.Descriptor;
        var row = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(0, 0, 0, 4),
            BorderThickness = new Thickness(1)
        };
        row.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        row.SetResourceReference(Border.BorderBrushProperty,
            eval.Severity == ShortcutSeverity.Conflict ? "ErrorBrush" : "HairlineFaintBrush");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel();
        string title = LocalizationService.Instance.IsTurkish ? $"{d.ModuleName} — {d.TitleTr}" : $"{d.ModuleName} — {d.TitleEn}";
        if (!d.IsEditable && d.Scope == ShortcutScopeKind.ModuleLocal)
            title += T(" [SABİT]", " [FIXED]");
        var titleBlock = new TextBlock { Text = title, FontSize = 11.5, FontWeight = FontWeights.Medium };
        titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        left.Children.Add(titleBlock);

        string detail = eval.RiskNotes.Count > 0
            ? (LocalizationService.Instance.IsTurkish ? eval.RiskNotes[0].MessageTr : eval.RiskNotes[0].MessageEn)
            : (LocalizationService.Instance.IsTurkish ? d.ScopeNotesTr : d.ScopeNotesEn);
        var subBlock = new TextBlock { Text = detail, FontSize = 10, TextWrapping = TextWrapping.Wrap };
        subBlock.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        left.Children.Add(subBlock);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var badge = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(6, 0, 0, 0),
            Background = SeverityBadgeBrush(eval.Severity)
        };
        string chordText = string.IsNullOrWhiteSpace(d.CurrentChordText) ? T("BOŞ / KAPALI", "CLEARED / OFF") : d.CurrentChordText;
        if (!d.IsEnabled && (d.Scope is ShortcutScopeKind.GlobalHotkey or ShortcutScopeKind.ModuleLocal))
            chordText += T(" (Kapalı)", " (Off)");
        badge.Child = new TextBlock
        {
            Text = $"{SeverityTag(eval.Severity)} · {chordText}",
            FontSize = 10,
            FontFamily = new FontFamily("Consolas"),
            Foreground = Brushes.White
        };
        right.Children.Add(badge);

        if (d.IsEditable)
        {
            var editBtn = MakeActionButton(T("Seç", "Edit"));
            editBtn.Margin = new Thickness(6, 0, 0, 0);
            editBtn.Click += (_, _) => SelectSlot(d.Id);
            right.Children.Add(editBtn);
        }

        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        row.Child = grid;
        return row;
    }

    private void RefreshEditorPanel(bool probeNow)
    {
        var globalSlot = ShortcutCatalogFactory.FindGlobalSlot(_selectedSlotId);
        var localSlot = globalSlot is null ? ShortcutCatalogFactory.FindLocalSlot(_selectedSlotId) : null;
        if (globalSlot is null && localSlot is null) return;

        bool isGlobal = globalSlot is not null;
        bool isDisabled = isGlobal
            ? _settingsStore.Current.DisabledGlobalShortcutIds?.Contains(globalSlot!.Id) == true
            : _settingsStore.Current.DisabledLocalShortcutIds?.Contains(localSlot!.Id) == true;

        _editorTitleText.Text = isGlobal
            ? T($"Düzenlenen Küresel Kısayol: {globalSlot!.ModuleName} ({globalSlot.TitleTr}) · Varsayılan: {globalSlot.DefaultModifiers}+{globalSlot.DefaultKey}",
                $"Editing Global Shortcut: {globalSlot!.ModuleName} ({globalSlot.TitleEn}) · Default: {globalSlot.DefaultModifiers}+{globalSlot.DefaultKey}")
            : T($"Düzenlenen Modül-İçi Kısayol [{localSlot!.ScopeGroup}]: {localSlot.ModuleName} ({localSlot.TitleTr}) · Varsayılan: {localSlot.DefaultChord}",
                $"Editing Module-Local Shortcut [{localSlot!.ScopeGroup}]: {localSlot.ModuleName} ({localSlot.TitleEn}) · Default: {localSlot.DefaultChord}");

        _captureBox.Text = _isRecordingChord
            ? T("Tuş kombinasyonuna basın (Esc iptal)...", "Press shortcut chord (Esc to cancel)...")
            : (_stagedChord.IsEmpty ? T("(Boş / Atanmamış)", "(Cleared / Unassigned)") : _stagedChord.DisplayLabel);

        _disableToggleBtn.Content = isDisabled ? T("Etkinleştir", "Enable") : T("Devre Dışı Bırak", "Disable");
        _probeBtn.IsEnabled = isGlobal;
        _probeBtn.ToolTip = isGlobal
            ? T("Win32 RegisterHotKey ile tek seferlik güvenli test yap", "Run disposable Win32 RegisterHotKey probe")
            : T("Modül-içi kısayollar yalnızca ilgili pencere odaktayken çalışır; küresel OS kaydı açmaz.",
                "Module-local shortcuts only fire when focused; they never register globally in the OS.");

        var catalog = BuildCurrentCatalog();
        var eval = ShortcutConflictEvaluator.EvaluateCandidate(
            _selectedSlotId,
            _stagedChord,
            catalog,
            GetSelectedLayoutFamily(),
            isGlobal && probeNow ? _probe : null);

        var sb = new StringBuilder();
        sb.Append(T($"Durum: {SeverityTag(eval.Severity)}", $"Status: {SeverityTag(eval.Severity)}"));
        if (eval.OsProbeResult is not null)
        {
            sb.Append($" · RegisterHotKey: {eval.OsProbeResult.Outcome} (err={eval.OsProbeResult.Win32Error})");
        }
        foreach (var note in eval.RiskNotes)
        {
            sb.Append('\n').Append("• [").Append(note.Ecosystem).Append("] ")
              .Append(LocalizationService.Instance.IsTurkish ? note.MessageTr : note.MessageEn);
        }
        if (eval.RiskNotes.Count == 0 && !_stagedChord.IsEmpty)
        {
            sb.Append('\n').Append(isGlobal
                ? T("• IK4RUS ve bilinen Windows kurallarıyla çakışma yok (harici uygulama yerel kısayolları API ile doğrulanamaz).",
                    "• Clean against IK4RUS and known Windows rules (third-party app-local bindings unknown to OS API).")
                : T($"• {localSlot!.ScopeGroup} pencere kapsamında çakışma yok (yalnızca bu pencere odaktayken çalışır).",
                    $"• Clean within {localSlot!.ScopeGroup} window scope (active only while this window is focused)."));
        }

        _editorFeedbackText.Text = sb.ToString();
        _applyChordBtn.IsEnabled = eval.Severity != ShortcutSeverity.Conflict;

        // Safe alternatives (never auto-assigned!)
        _alternativesPanel.Children.Clear();
        if (isGlobal)
        {
            var alts = ShortcutConflictEvaluator.SuggestSafeAlternatives(
                globalSlot!.Id, catalog, GetSelectedLayoutFamily(), probeNow ? _probe : null, maxSuggestions: 5);
            foreach (var alt in alts)
            {
                var captured = alt;
                var btn = MakeActionButton(captured.Chord.DisplayLabel);
                btn.ToolTip = LocalizationService.Instance.IsTurkish ? captured.RationaleTr : captured.RationaleEn;
                btn.Click += (_, _) =>
                {
                    _stagedChord = captured.Chord;
                    StopChordRecording();
                    RefreshEditorPanel(probeNow: false);
                };
                _alternativesPanel.Children.Add(btn);
            }
        }
        else
        {
            string[] localCandidates = ["Ctrl+Shift+D", "Ctrl+Shift+K", "Ctrl+Shift+L", "Ctrl+Shift+E", "Alt+D", "Alt+K", "Ctrl+J", "Ctrl+L"];
            int added = 0;
            foreach (string spec in localCandidates)
            {
                if (added >= 5) break;
                if (!ShortcutChord.TryParseCombined(spec, out var cand) || cand.IsEmpty) continue;
                var candEval = ShortcutConflictEvaluator.EvaluateCandidate(_selectedSlotId, cand, catalog, GetSelectedLayoutFamily(), osProbe: null);
                if (candEval.Severity == ShortcutSeverity.Conflict) continue;
                var captured = cand;
                var btn = MakeActionButton(captured.DisplayLabel);
                btn.ToolTip = T($"{localSlot!.ScopeGroup} kapsamında boş modül-içi alternatif.", $"Free module-local alternative within {localSlot!.ScopeGroup} scope.");
                btn.Click += (_, _) =>
                {
                    _stagedChord = captured;
                    StopChordRecording();
                    RefreshEditorPanel(probeNow: false);
                };
                _alternativesPanel.Children.Add(btn);
                added++;
            }
        }
    }

    public void ToggleChordRecording()
    {
        if (_isRecordingChord)
        {
            StopChordRecording();
            RefreshEditorPanel(probeNow: false);
            return;
        }

        _isRecordingChord = true;
        _recordToggleBtn.Content = T("Kaydı Durdur", "Stop Recording");
        _captureBoxBorder.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        _captureBox.Text = T("Tuş kombinasyonuna basın (Esc iptal)...", "Press shortcut chord (Esc to cancel)...");
        _captureBox.Focus();
        Keyboard.Focus(_captureBox);
    }

    private void StopChordRecording()
    {
        _isRecordingChord = false;
        _recordToggleBtn.Content = T("Tuş Kaydet", "Record Chord");
        _captureBoxBorder.SetResourceReference(Border.BorderBrushProperty, "HairlineSubtleBrush");
    }

    private void CaptureBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_isRecordingChord) return;
        e.Handled = true;
        TryStageCapturedChord(e.Key, e.SystemKey, Keyboard.Modifiers);
    }

    public bool ApplyStagedChordExplicit()
    {
        var globalSlot = ShortcutCatalogFactory.FindGlobalSlot(_selectedSlotId);
        if (globalSlot is not null)
        {
            var res = _transactions.ApplyGlobalSlotChord(globalSlot.Id, _stagedChord, GetSelectedLayoutFamily());
            if (!res.Committed)
            {
                NotificationRequested?.Invoke(res.RolledBack
                    ? T($"Değişiklik geri alındı: {res.Error}", $"Change rolled back: {res.Error}")
                    : T($"Çakışan veya geçersiz kısayol uygulanamaz: {res.Error}", $"Cannot apply conflicting or invalid shortcut: {res.Error}"));
                RefreshAll();
                return false;
            }

            RefreshAll();
            ShortcutsChanged?.Invoke();
            NotificationRequested?.Invoke(T($"{globalSlot.ModuleName} kısayolu güncellendi: {(_stagedChord.IsEmpty ? "Boş" : _stagedChord.DisplayLabel)}",
                $"{globalSlot.ModuleName} shortcut updated: {(_stagedChord.IsEmpty ? "Cleared" : _stagedChord.DisplayLabel)}"));
            return true;
        }

        var localSlot = ShortcutCatalogFactory.FindLocalSlot(_selectedSlotId);
        if (localSlot is not null)
        {
            var res = _transactions.ApplyLocalSlotChord(localSlot.Id, _stagedChord, GetSelectedLayoutFamily());
            if (!res.Committed)
            {
                NotificationRequested?.Invoke(T($"Modül-içi kısayol uygulanamadı: {res.Error}", $"Cannot apply local shortcut: {res.Error}"));
                RefreshAll();
                return false;
            }

            RefreshAll();
            ShortcutsChanged?.Invoke();
            NotificationRequested?.Invoke(T($"{localSlot.ModuleName} ({localSlot.TitleTr}) güncellendi: {(_stagedChord.IsEmpty ? "Boş" : _stagedChord.DisplayLabel)}",
                $"{localSlot.ModuleName} ({localSlot.TitleEn}) updated: {(_stagedChord.IsEmpty ? "Cleared" : _stagedChord.DisplayLabel)}"));
            return true;
        }

        return false;
    }

    private void ToggleSelectedSlotDisabled()
    {
        var globalSlot = ShortcutCatalogFactory.FindGlobalSlot(_selectedSlotId);
        if (globalSlot is not null)
        {
            var res = _transactions.ToggleGlobalSlotDisabled(globalSlot.Id, out bool nowDisabled);
            RefreshAll();
            if (!res.Committed)
            {
                NotificationRequested?.Invoke(T($"İşlem geri alındı: {res.Error}", $"Rolled back: {res.Error}"));
                return;
            }
            ShortcutsChanged?.Invoke();
            NotificationRequested?.Invoke(nowDisabled
                ? T($"{globalSlot.ModuleName} kısayolu devre dışı bırakıldı.", $"{globalSlot.ModuleName} shortcut disabled.")
                : T($"{globalSlot.ModuleName} kısayolu etkinleştirildi.", $"{globalSlot.ModuleName} shortcut enabled."));
            return;
        }

        var localSlot = ShortcutCatalogFactory.FindLocalSlot(_selectedSlotId);
        if (localSlot is not null)
        {
            var res = _transactions.ToggleLocalSlotDisabled(localSlot.Id, out bool nowDisabled);
            RefreshAll();
            if (!res.Committed) return;
            ShortcutsChanged?.Invoke();
            NotificationRequested?.Invoke(nowDisabled
                ? T($"{localSlot.ModuleName} yerel kısayolu kapatıldı.", $"{localSlot.ModuleName} local shortcut disabled.")
                : T($"{localSlot.ModuleName} yerel kısayolu açıldı.", $"{localSlot.ModuleName} local shortcut enabled."));
        }
    }

    public bool ClearSelectedSlotExplicit()
    {
        var globalSlot = ShortcutCatalogFactory.FindGlobalSlot(_selectedSlotId);
        if (globalSlot is not null)
        {
            _stagedChord = ShortcutChord.Empty;
            var res = _transactions.ClearGlobalSlot(globalSlot.Id);
            RefreshAll();
            if (!res.Committed)
            {
                NotificationRequested?.Invoke(T($"Temizleme geri alındı: {res.Error}", $"Clear rolled back: {res.Error}"));
                return false;
            }
            ShortcutsChanged?.Invoke();
            NotificationRequested?.Invoke(T($"{globalSlot.ModuleName} kısayolu temizlendi.", $"{globalSlot.ModuleName} shortcut cleared."));
            return true;
        }

        var localSlot = ShortcutCatalogFactory.FindLocalSlot(_selectedSlotId);
        if (localSlot is not null)
        {
            _stagedChord = ShortcutChord.Empty;
            var res = _transactions.ClearLocalSlot(localSlot.Id);
            RefreshAll();
            if (!res.Committed) return false;
            ShortcutsChanged?.Invoke();
            NotificationRequested?.Invoke(T($"{localSlot.ModuleName} yerel kısayolu temizlendi.", $"{localSlot.ModuleName} local shortcut cleared."));
            return true;
        }

        return false;
    }

    private void ProbeSelectedChordExplicit()
    {
        RefreshEditorPanel(probeNow: true);
    }

    private void ResetSelectedSlotDefault()
    {
        var globalSlot = ShortcutCatalogFactory.FindGlobalSlot(_selectedSlotId);
        if (globalSlot is not null)
        {
            var res = _transactions.ResetGlobalSlot(globalSlot.Id);
            RefreshAll();
            if (!res.Committed) return;
            ShortcutsChanged?.Invoke();
            NotificationRequested?.Invoke(T($"{globalSlot.ModuleName} varsayılana döndürüldü.", $"{globalSlot.ModuleName} reset to default."));
            return;
        }

        var localSlot = ShortcutCatalogFactory.FindLocalSlot(_selectedSlotId);
        if (localSlot is not null)
        {
            var res = _transactions.ResetLocalSlot(localSlot.Id);
            RefreshAll();
            if (!res.Committed) return;
            ShortcutsChanged?.Invoke();
            NotificationRequested?.Invoke(T($"{localSlot.ModuleName} yerel kısayolu varsayılana döndürüldü.", $"{localSlot.ModuleName} local shortcut reset to default."));
        }
    }

    public void ResetAllDefaultsExplicit()
    {
        var res = _transactions.ResetAllGlobalSlots();
        RefreshAll();
        if (!res.Committed) return;
        ShortcutsChanged?.Invoke();
        NotificationRequested?.Invoke(T("Tüm küresel ve modül-içi kısayollar varsayılana döndürüldü.", "All global and editable local shortcuts reset to defaults."));
    }

    public bool RollbackLastChangeExplicit()
    {
        var res = _transactions.RollbackLastTransaction();
        RefreshAll();
        if (!res.Committed) return false;
        ShortcutsChanged?.Invoke();
        NotificationRequested?.Invoke(T("Son kısayol değişikliği geri alındı.", "Rolled back last shortcut change."));
        return true;
    }

    public bool ApplyNonGlobalBindingsFromUi()
    {
        var ng = new ShortcutNonGlobalBindingsDocument
        {
            EnableQuickPreview = _quickPreviewEnabledCheck.IsChecked == true,
            EnableQuickWheel = _quickWheelEnabledCheck.IsChecked == true,
            QuickWheelActivationTrigger = _qwTriggerCombo.SelectedItem as string,
            QuickWheelHoldThresholdMs = int.TryParse(_qwHoldMsCombo.SelectedItem as string, out int qwMs) ? qwMs : null,
            EnableMouseGestures = _mouseGesturesEnabledCheck.IsChecked == true,
            MouseGesturesActivationTrigger = _mgTriggerCombo.SelectedItem as string,
            MouseGesturesMinSegmentDistanceDip = double.TryParse(_mgMinDipCombo.SelectedItem as string, out double mgDip) ? mgDip : null,
            EnableSmartCorners = _smartCornersEnabledCheck.IsChecked == true,
            SmartCornersDwellMs = int.TryParse(_scDwellMsCombo.SelectedItem as string, out int scMs) ? scMs : null,
            SmartCornersGuardSharedMonitorSeams = _scSeamGuardCheck.IsChecked == true,
            EnableSpotlightCursor = _spotlightEnabledCheck.IsChecked == true,
            SpotlightCursorSensitivity = _spotSensCombo.SelectedItem as string,
            DynamicCoreWheelAction = _coreWheelCombo.SelectedItem as string,
            DynamicCoreMiddleClickAction = _coreMiddleCombo.SelectedItem as string,
            DynamicCoreRightClickAction = _coreRightCombo.SelectedItem as string,
            DynamicCoreDoubleClickAction = _coreDoubleCombo.SelectedItem as string
        };

        var res = _transactions.ApplyNonGlobalBindings(ng);
        RefreshAll();
        if (!res.Committed)
        {
            NotificationRequested?.Invoke(T($"Tetikleyici güncellemesi geri alındı: {res.Error}", $"Non-global update rolled back: {res.Error}"));
            return false;
        }
        ShortcutsChanged?.Invoke();
        NotificationRequested?.Invoke(T("Küresel-dışı tetikleyici ayarları güncellendi.", "Non-global trigger bindings updated."));
        return true;
    }

    public bool DisableAllPointerTriggersExplicit()
    {
        var res = _transactions.ApplyNonGlobalBindings(new ShortcutNonGlobalBindingsDocument
        {
            EnableQuickWheel = false,
            EnableMouseGestures = false,
            EnableSmartCorners = false,
            EnableSpotlightCursor = false
        });
        RefreshAll();
        if (!res.Committed) return false;
        ShortcutsChanged?.Invoke();
        NotificationRequested?.Invoke(T("Tüm fare tetikleyicileri kapatıldı.", "All pointer triggers disabled."));
        return true;
    }

    public bool ResetNonGlobalDefaultsExplicit()
    {
        var res = _transactions.ResetNonGlobalDefaults();
        RefreshAll();
        if (!res.Committed) return false;
        ShortcutsChanged?.Invoke();
        NotificationRequested?.Invoke(T("Küresel-dışı tetikleyiciler varsayılana döndürüldü.", "Non-global triggers reset to defaults."));
        return true;
    }

    private void SyncNonGlobalUiControlsFromCurrent()
    {
        var snap = ShortcutProfilePortabilityService.CaptureNonGlobalBindings(_settingsStore.Current, BuildNonGlobalServicesContext());
        _quickPreviewEnabledCheck.IsChecked = snap.EnableQuickPreview == true;
        _quickWheelEnabledCheck.IsChecked = snap.EnableQuickWheel == true;
        _mouseGesturesEnabledCheck.IsChecked = snap.EnableMouseGestures == true;
        _smartCornersEnabledCheck.IsChecked = snap.EnableSmartCorners == true;
        _spotlightEnabledCheck.IsChecked = snap.EnableSpotlightCursor == true;

        SelectOrFallback(_qwTriggerCombo, snap.QuickWheelActivationTrigger);
        SelectOrFallback(_qwHoldMsCombo, (snap.QuickWheelHoldThresholdMs ?? 180).ToString());
        SelectOrFallback(_mgTriggerCombo, snap.MouseGesturesActivationTrigger);
        SelectOrFallback(_mgMinDipCombo, ((int)Math.Round(snap.MouseGesturesMinSegmentDistanceDip ?? 32.0)).ToString());
        SelectOrFallback(_scDwellMsCombo, (snap.SmartCornersDwellMs ?? 280).ToString());
        _scSeamGuardCheck.IsChecked = snap.SmartCornersGuardSharedMonitorSeams ?? true;
        SelectOrFallback(_spotSensCombo, snap.SpotlightCursorSensitivity);
        SelectOrFallback(_coreWheelCombo, snap.DynamicCoreWheelAction);
        SelectOrFallback(_coreMiddleCombo, snap.DynamicCoreMiddleClickAction);
        SelectOrFallback(_coreRightCombo, snap.DynamicCoreRightClickAction);
        SelectOrFallback(_coreDoubleCombo, snap.DynamicCoreDoubleClickAction);
    }

    private static void SelectOrFallback(ComboBox combo, string? val)
    {
        if (val is not null && combo.Items.Contains(val))
            combo.SelectedItem = val;
        else if (combo.Items.Count > 0 && combo.SelectedIndex < 0)
            combo.SelectedIndex = 0;
    }

    private void RefreshMouseArbitration()
    {
        _mouseFindingsPanel.Children.Clear();
        var s = _settingsStore.Current;
        var ng = BuildNonGlobalServicesContext();
        var qwCfg = ng.QuickWheel?.GetConfig() ?? new Core.QuickWheel.QuickWheelConfig
        {
            ActivationTrigger = Enum.TryParse<GestureActivationTrigger>(s.QuickWheelActivationTrigger, true, out var t)
                ? t : GestureActivationTrigger.MiddleButtonHold
        };
        var mgTrigger = ng.MouseGestures?.ActivationTrigger ?? GestureActivationTrigger.RightButtonHold;
        double mgMin = ng.MouseGestures?.MinSegmentDistanceDip ?? 32.0;
        var scCfg = ng.SmartCorners?.GetConfig() ?? new Core.Corners.SmartCornersConfig();
        var scBindings = ng.SmartCorners?.GetBindings() ?? [];
        var spotCfg = ng.SpotlightCursor?.GetConfig() ?? new SpotlightCursorConfig();

        var findings = MouseTriggerConflictAnalyzer.Analyze(
            ng.QuickWheel?.IsEnabled ?? s.EnableQuickWheel,
            qwCfg,
            ng.MouseGestures?.IsEnabled ?? s.EnableMouseGestures,
            mgTrigger,
            mgMin,
            ng.SmartCorners?.IsEnabled ?? s.EnableSmartCorners,
            scCfg,
            scBindings,
            ng.SpotlightCursor?.IsEnabled ?? s.EnableSpotlightCursor,
            spotCfg);

        if (findings.Count == 0)
        {
            var clean = new TextBlock
            {
                FontSize = 10.5,
                Text = T("Paylaşımlı fare özelliklerinde aktif çakışma yok (tüm fare tetikleyicileri kapalı veya ayrıştırılmış).",
                         "No active conflicts in shared pointer subsystem (mouse triggers off or cleanly separated).")
            };
            clean.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            _mouseFindingsPanel.Children.Add(clean);
            return;
        }

        foreach (var f in findings)
        {
            var tb = new TextBlock
            {
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 3),
                Text = $"[{SeverityTag(f.Severity)}] {f.ModulesInvolved}: {(LocalizationService.Instance.IsTurkish ? f.DetailTr : f.DetailEn)}"
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, f.Severity == ShortcutSeverity.Conflict ? "ErrorBrush" : "SecondaryBrush");
            _mouseFindingsPanel.Children.Add(tb);
        }
    }

    private void OnGamingSuppressToggled(bool enabled)
    {
        if (_suppressUiEvents) return;
        _transactions.SetGamingModeSuppression(enabled);
        _rollbackLastBtn.IsEnabled = _transactions.CanRollbackLastTransaction;
        ShortcutsChanged?.Invoke();
    }

    private void AddCustomAppRuleFromBox()
    {
        string proc = (_appRuleProcessBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(proc) || _serviceHub is null) return;
        string boundProfile = ShortcutAppRulesService.NormalizeProfileId(_appRuleProfileCombo.SelectedItem as string);
        var res = _transactions.UpsertAppRule(new ShortcutAppRule
        {
            ProcessName = proc,
            DisplayName = proc,
            Enabled = true,
            DisableAllGlobalHotkeys = _appRuleDisableAllCheck.IsChecked == true,
            SuspendPointerTriggers = _appRuleSuspendPointerCheck.IsChecked == true,
            BoundProfileId = boundProfile
        });
        if (res.Committed)
        {
            _appRuleProcessBox.Text = string.Empty;
            RefreshAll();
            ShortcutsChanged?.Invoke();
        }
    }

    private void RefreshAppRules()
    {
        _appRulesListPanel.Children.Clear();
        if (_serviceHub is null || !_serviceHub.HasCreatedShortcutAppRules)
        {
            var emptyInit = new TextBlock
            {
                FontSize = 10.5,
                Text = T("Henüz uygulama bazlı devre dışı kuralı yok (mevcut kısayollarınız değişmeden korunur).",
                         "No app-specific disable rules configured yet (existing shortcuts remain unchanged).")
            };
            emptyInit.SetResourceReference(TextBlock.ForegroundProperty, "InactiveBrush");
            _appRulesListPanel.Children.Add(emptyInit);
            return;
        }

        var rules = _serviceHub.ShortcutAppRules.GetDocumentSnapshot().Rules;
        if (rules.Count == 0)
        {
            var empty = new TextBlock
            {
                FontSize = 10.5,
                Text = T("Henüz uygulama bazlı devre dışı kuralı yok (mevcut kısayollarınız değişmeden korunur).",
                         "No app-specific disable rules configured yet (existing shortcuts remain unchanged).")
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "InactiveBrush");
            _appRulesListPanel.Children.Add(empty);
            return;
        }

        foreach (var r in rules)
        {
            var captured = r;
            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 2, 0, 2)
            };
            rowBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            rowBorder.SetResourceReference(Border.BorderBrushProperty, "HairlineFaintBrush");

            var rowPanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            // Independent Enable/Disable toggle per rule
            var enabledCheck = new CheckBox
            {
                IsChecked = captured.Enabled,
                Content = $"{captured.ProcessName}.exe",
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 2)
            };
            enabledCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            enabledCheck.Click += (_, _) =>
            {
                _transactions.SetAppRuleEnabled(captured.Id, enabledCheck.IsChecked == true);
                RefreshAll();
                ShortcutsChanged?.Invoke();
            };
            rowPanel.Children.Add(enabledCheck);

            string scope = captured.DisableAllGlobalHotkeys
                ? T("Tüm küresel kapalı", "All globals disabled")
                : (captured.DisabledShortcutIds.Count > 0
                    ? string.Join(", ", captured.DisabledShortcutIds)
                    : T("Küresel kısayol dokunulmaz", "Globals untouched"));
            var scopeTxt = new TextBlock
            {
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 2),
                Text = scope
            };
            scopeTxt.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            rowPanel.Children.Add(scopeTxt);

            // Independent Pointer Triggers suppression toggle
            var ptrCheck = new CheckBox
            {
                IsChecked = captured.SuspendPointerTriggers,
                Content = T("Fare Duraklat", "Suspend Pointer"),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 2)
            };
            ptrCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            ptrCheck.Click += (_, _) =>
            {
                _transactions.SetAppRulePointerSuppression(captured.Id, ptrCheck.IsChecked == true);
                RefreshAll();
                ShortcutsChanged?.Invoke();
            };
            rowPanel.Children.Add(ptrCheck);

            // Independent Smart Profile binding ComboBox
            var profileCombo = MakeCompactCombo(BuiltInProfileChoices, 102, T("Bağlı Akıllı Profil", "Bound Smart Profile"));
            string currentProf = string.IsNullOrWhiteSpace(captured.BoundProfileId) ? "None" : captured.BoundProfileId;
            if (!profileCombo.Items.Contains(currentProf))
            {
                profileCombo.ItemsSource = BuiltInProfileChoices.Append(currentProf).ToArray();
            }
            profileCombo.SelectedItem = currentProf;
            profileCombo.SelectionChanged += (_, _) =>
            {
                string nextProf = ShortcutAppRulesService.NormalizeProfileId(profileCombo.SelectedItem as string);
                if (!string.Equals(nextProf, captured.BoundProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    _transactions.SetAppRuleBoundProfile(captured.Id, nextProf);
                    RefreshAll();
                    ShortcutsChanged?.Invoke();
                }
            };
            rowPanel.Children.Add(MakeLabeledControl(T("Profil:", "Profile:"), profileCombo));

            var delBtn = MakeActionButton(T("Kaldır", "Remove"));
            delBtn.Margin = new Thickness(4, 0, 0, 2);
            delBtn.Click += (_, _) =>
            {
                _transactions.RemoveAppRule(captured.Id);
                RefreshAll();
                ShortcutsChanged?.Invoke();
            };
            rowPanel.Children.Add(delBtn);

            rowBorder.Child = rowPanel;
            _appRulesListPanel.Children.Add(rowBorder);
        }
    }

    public string ExportJsonToBox()
    {
        var rulesSvc = _serviceHub?.HasCreatedShortcutAppRules == true ? _serviceHub.ShortcutAppRules : null;
        string json = _portability.ExportToJson(_settingsStore.Current, rulesSvc, BuildNonGlobalServicesContext());
        _profileJsonBox.Text = json;
        _importDryRunText.Text = T("Mevcut küresel/yerel kısayollar, küresel-dışı tetikleyiciler ve uygulama kuralları salt-veri JSON olarak dışa aktarıldı.",
                                   "Exported current global/local shortcuts, non-global triggers, and app rules as strict data-only JSON.");
        return json;
    }

    public ShortcutProfileImportPlan RunImportDryRun(string? overrideJson = null)
    {
        string json = overrideJson ?? _profileJsonBox.Text ?? string.Empty;
        var plan = _portability.DryRunImport(
            json,
            _settingsStore.Current,
            GetSelectedLayoutFamily(),
            osProbe: null,
            nonGlobalServices: BuildNonGlobalServicesContext());
        _pendingImportPlan = plan;
        _applyImportBtn.IsEnabled = plan.IsValid;

        var sb = new StringBuilder();
        if (!plan.IsValid)
        {
            sb.AppendLine(T("DRY-RUN REDDEDİLDİ (hiçbir ayar değiştirilmedi):", "DRY-RUN REJECTED (zero settings modified):"));
            foreach (var err in plan.Errors) sb.AppendLine("• " + err);
        }
        else
        {
            int changed = plan.Diffs.Count(d => d.ChangeKind != "Unchanged");
            sb.AppendLine(T($"DRY-RUN GEÇTİ · Değişecek: {changed}, Değişmeyecek: {plan.Diffs.Count - changed} · Uygulamak için 'Onayla ve İçe Aktar' düğmesine basın.",
                            $"DRY-RUN PASSED · Changes: {changed}, Unchanged: {plan.Diffs.Count - changed} · Click 'Approve & Apply Import' to commit."));
            foreach (var diff in plan.Diffs.Where(d => d.ChangeKind != "Unchanged"))
                sb.AppendLine($"• {diff.SlotId}: '{diff.CurrentChord}' -> '{diff.IncomingChord}' ({diff.ChangeKind})");
            foreach (var w in plan.Warnings)
                sb.AppendLine("! " + w);
        }

        _importDryRunText.Text = sb.ToString().TrimEnd();
        return plan;
    }

    public bool ApplyApprovedImportExplicit()
    {
        if (_pendingImportPlan is null || !_pendingImportPlan.IsValid) return false;
        var res = _transactions.ApplyApprovedImport(_pendingImportPlan);
        if (res.Committed)
        {
            _pendingImportPlan = null;
            _applyImportBtn.IsEnabled = false;
            RefreshAll();
            ShortcutsChanged?.Invoke();
            NotificationRequested?.Invoke(T("Doğrulanmış kısayol profili uygulandı.", "Approved shortcut profile applied."));
            return true;
        }
        RefreshAll();
        NotificationRequested?.Invoke(T($"İçe aktarma geri alındı: {res.Error}", $"Import rolled back: {res.Error}"));
        return false;
    }

    private ShortcutNonGlobalServicesContext BuildNonGlobalServicesContext() =>
        _serviceHub?.HasCreatedPointerServices == true
            ? new ShortcutNonGlobalServicesContext(
                _serviceHub.QuickWheel,
                _serviceHub.MouseGestures,
                _serviceHub.SmartCorners,
                _serviceHub.SpotlightCursor)
            : new ShortcutNonGlobalServicesContext();

    private IReadOnlyList<ShortcutDescriptor> BuildCurrentCatalog()
    {
        var ng = BuildNonGlobalServicesContext();
        return ShortcutCatalogFactory.BuildCanonicalCatalog(
            _settingsStore.Current,
            ng.QuickWheel,
            ng.MouseGestures,
            ng.SmartCorners,
            ng.SpotlightCursor);
    }

    private static ComboBox MakeCompactCombo(IEnumerable<string> items, double width, string tooltip)
    {
        var cb = new ComboBox
        {
            Width = width,
            Height = 26,
            Margin = new Thickness(0, 0, 8, 4),
            ItemsSource = items.ToArray(),
            ToolTip = tooltip
        };
        if (cb.Items.Count > 0) cb.SelectedIndex = 0;
        return cb;
    }

    private static StackPanel MakeLabeledControl(string label, UIElement control)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 2) };
        var tb = new TextBlock
        {
            Text = label,
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 4)
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        sp.Children.Add(tb);
        sp.Children.Add(control);
        return sp;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => StopChordRecording();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unloaded -= OnUnloaded;
        LocalizationService.Instance.LanguageChanged -= ApplyLocalizedTexts;
        StopChordRecording();
        if (_ownsProbe && _probe is IDisposable d) d.Dispose();
    }

    private static Border MakeCard()
    {
        var b = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 8)
        };
        b.SetResourceReference(Border.BackgroundProperty, "RecessedBrush");
        b.SetResourceReference(Border.BorderBrushProperty, "HairlineFaintBrush");
        return b;
    }

    private static Button MakeActionButton(string label)
    {
        var btn = new Button
        {
            Content = label,
            Height = 26,
            Padding = new Thickness(9, 2, 9, 2),
            Margin = new Thickness(0, 0, 6, 4),
            FontSize = 11,
            Cursor = Cursors.Hand
        };
        btn.SetResourceReference(Control.BackgroundProperty, "ElevatedBrush");
        btn.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        btn.SetResourceReference(Control.BorderBrushProperty, "HairlineSubtleBrush");
        return btn;
    }

    private static Brush SeverityBadgeBrush(ShortcutSeverity severity) => severity switch
    {
        ShortcutSeverity.Conflict => new SolidColorBrush(Color.FromRgb(185, 48, 48)),
        ShortcutSeverity.Risky => new SolidColorBrush(Color.FromRgb(176, 122, 24)),
        ShortcutSeverity.Unavailable => new SolidColorBrush(Color.FromRgb(95, 102, 114)),
        _ => new SolidColorBrush(Color.FromRgb(42, 134, 78))
    };

    private static string SeverityTag(ShortcutSeverity severity) => severity switch
    {
        ShortcutSeverity.Conflict => "CONFLICT",
        ShortcutSeverity.Risky => "RISKY",
        ShortcutSeverity.Unavailable => "UNAVAILABLE",
        _ => "CLEAN"
    };

    private static string T(string tr, string en) => LocalizationService.Instance.IsTurkish ? tr : en;
}
