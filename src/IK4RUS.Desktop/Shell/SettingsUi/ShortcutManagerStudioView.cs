using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Shell.SettingsUi;

/// <summary>
/// Central V3.0-DEV.8 Shortcut Manager Studio embedded in Settings -> Shortcuts.
/// Capabilities:
/// - Unified searchable & filterable catalog of ALL 13 global hotkeys, Explorer Space, mouse triggers, and module-local keys.
/// - Explicit in-app chord capture field (active ONLY while recording; zero global keyboard hook, zero keystroke logging/history).
/// - Red (Conflict) / Yellow (Risky) / Green (Clean) / Gray (Unavailable) evaluation including Windows reserved combos,
///   TR-Q / TR-F / EN &amp; AltGr cautions, and disposable RegisterHotKey availability probing.
/// - Safe alternative suggestions with honest unknown app-local conflicts notice (never silently reassigns).
/// - Shared mouse arbitration summary, opt-in per-app disable rules &amp; Gaming Mode hotkey suppression,
///   explicit Reset Defaults, and strict Dry-Run JSON profile import/export.
/// </summary>
public sealed class ShortcutManagerStudioView : UserControl
{
    private readonly SettingsStore _settingsStore;
    private readonly Ik4rusServiceHub? _serviceHub;
    private readonly IHotkeyAvailabilityProbe _probe;
    private readonly bool _ownsProbe;

    private readonly TextBox _searchBox;
    private readonly ComboBox _categoryFilterCombo;
    private readonly ComboBox _layoutCombo;
    private readonly TextBlock _layoutInfoText;
    private readonly TextBlock _summaryBannerText;
    private readonly StackPanel _catalogListPanel;

    // Editor panel for selected editable global shortcut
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
    private readonly WrapPanel _alternativesPanel;

    // Mouse arbitration, App Rules, and JSON Portability panels
    private readonly StackPanel _mouseFindingsPanel;
    private readonly CheckBox _gamingSuppressCheck;
    private readonly TextBox _appRuleProcessBox;
    private readonly StackPanel _appRulesListPanel;
    private readonly TextBox _profileJsonBox;
    private readonly TextBlock _importDryRunText;
    private readonly Button _applyImportBtn;

    private string _selectedSlotId = "global.command_space";
    private bool _isRecordingChord;
    private ShortcutChord _stagedChord = ShortcutChord.Empty;
    private ShortcutProfileImportPlan? _pendingImportPlan;
    private bool _suppressUiEvents;

    public event Action? ShortcutsChanged;
    public event Action<string>? NotificationRequested;

    public bool IsRecordingChord => _isRecordingChord;
    public string SelectedSlotId => _selectedSlotId;
    public ShortcutChord StagedChord => _stagedChord;
    public ShortcutProfileImportPlan? PendingImportPlan => _pendingImportPlan;

    public ShortcutManagerStudioView(
        SettingsStore settingsStore,
        Ik4rusServiceHub? serviceHub = null,
        IHotkeyAvailabilityProbe? probe = null)
    {
        _settingsStore = settingsStore;
        _serviceHub = serviceHub;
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

        Unloaded += (_, _) =>
        {
            StopChordRecording();
            if (_ownsProbe && _probe is IDisposable d) d.Dispose();
        };

        var root = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };

        // Header & Summary
        var header = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4),
            Text = T("V3.0-DEV.8 · Merkezi Kısayol, Uyumluluk ve Çakışma Yöneticisi",
                     "V3.0-DEV.8 · Central Shortcut, Compatibility & Conflict Manager")
        };
        header.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        root.Children.Add(header);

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
            Margin = new Thickness(0, 0, 8, 4),
            ToolTip = T("Kısayol, modül veya tuş ara...", "Search shortcuts, modules, or keys...")
        };
        _searchBox.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        _searchBox.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _searchBox.SetResourceReference(Control.BorderBrushProperty, "HairlineSubtleBrush");
        _searchBox.TextChanged += (_, _) => RefreshCatalog();
        filterBar.Children.Add(_searchBox);

        _categoryFilterCombo = new ComboBox
        {
            Width = 155,
            Height = 28,
            Margin = new Thickness(0, 0, 8, 4),
            ItemsSource = new[]
            {
                T("Tümü", "All"),
                T("Küresel (13)", "Global (13)"),
                T("Fare & İşaretçi", "Mouse & Pointer"),
                T("Modül İçi", "Module-Local"),
                T("Çakışma / Riskli", "Conflicts / Risky")
            },
            SelectedIndex = 0
        };
        _categoryFilterCombo.SelectionChanged += (_, _) => RefreshCatalog();
        filterBar.Children.Add(_categoryFilterCombo);

        _layoutCombo = new ComboBox
        {
            Width = 140,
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

        var resetAllBtn = MakeActionButton(T("Tümünü Varsayılana Sıfırla", "Reset All Defaults"));
        resetAllBtn.Margin = new Thickness(0, 0, 0, 4);
        resetAllBtn.Click += (_, _) => ResetAllDefaultsExplicit();
        filterBar.Children.Add(resetAllBtn);

        root.Children.Add(filterBar);

        _layoutInfoText = new TextBlock
        {
            FontSize = 10.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _layoutInfoText.SetResourceReference(TextBlock.ForegroundProperty, "InactiveBrush");
        root.Children.Add(_layoutInfoText);

        // Selected Shortcut Explicit Chord Editor Card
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
            FontFamily = new FontFamily("Consolas"),
            ToolTip = T("Yalnızca Kayıt açıkken tuş kombinasyonunu yakalar (Esc iptal eder).",
                        "Captures a chord ONLY while Record is active (Esc cancels).")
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

        _recordToggleBtn = MakeActionButton(T("Tuş Kaydet", "Record Chord"));
        _recordToggleBtn.Click += (_, _) => ToggleChordRecording();
        editorControls.Children.Add(_recordToggleBtn);

        _applyChordBtn = MakeActionButton(T("Uygula", "Apply"));
        _applyChordBtn.Click += (_, _) => ApplyStagedChordExplicit();
        editorControls.Children.Add(_applyChordBtn);

        _disableToggleBtn = MakeActionButton(T("Devre Dışı Bırak", "Disable"));
        _disableToggleBtn.Click += (_, _) => ToggleSelectedSlotDisabled();
        editorControls.Children.Add(_disableToggleBtn);

        _clearBtn = MakeActionButton(T("Temizle", "Clear"));
        _clearBtn.Click += (_, _) => ClearSelectedSlotExplicit();
        editorControls.Children.Add(_clearBtn);

        _probeBtn = MakeActionButton(T("OS Test (RegisterHotKey)", "Probe OS"));
        _probeBtn.Click += (_, _) => ProbeSelectedChordExplicit();
        editorControls.Children.Add(_probeBtn);

        _resetSingleBtn = MakeActionButton(T("Varsayılan", "Default"));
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

        var altHeader = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 4),
            Text = T("Güvenli Alternatif Önerileri (otomatik atanmaz · harici uygulama içi kısayollar API ile bilinemez):",
                     "Safe Alternative Suggestions (never auto-assigned · third-party app-local shortcuts unknown to OS API):")
        };
        altHeader.SetResourceReference(TextBlock.ForegroundProperty, "InactiveBrush");
        editorStack.Children.Add(altHeader);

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

        // Shared Mouse Arbitration Card
        var mouseCard = MakeCard();
        var mouseStack = new StackPanel();
        var mouseHdr = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4),
            Text = T("Paylaşımlı Fare Tetikleyici Çakışma & Koruma Analizi (Quick Wheel / Gestures / Corners / Spotlight)",
                     "Shared Mouse Trigger Arbitration & Native Input Preservation")
        };
        mouseHdr.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        mouseStack.Children.Add(mouseHdr);
        _mouseFindingsPanel = new StackPanel();
        mouseStack.Children.Add(_mouseFindingsPanel);
        mouseCard.Child = mouseStack;
        root.Children.Add(mouseCard);

        // App-Specific Disable Rules & Gaming Mode Card
        var rulesCard = MakeCard();
        var rulesStack = new StackPanel();
        var rulesHdr = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4),
            Text = T("Uygulama Bazlı Kısayol Kuralları & Gaming Mode",
                     "App-Specific Disable Rules & Gaming Mode Compatibility")
        };
        rulesHdr.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        rulesStack.Children.Add(rulesHdr);

        _gamingSuppressCheck = new CheckBox
        {
            Content = T("Gaming Mode aktifken IK4RUS küresel kısayol tetiklemelerini duraklat (isteğe bağlı, varsayılan KAPALI)",
                        "Suspend IK4RUS global hotkey dispatch while Gaming Mode is active (opt-in, OFF by default)"),
            Margin = new Thickness(0, 2, 0, 6),
            IsChecked = _settingsStore.Current.SuppressGlobalHotkeysInGamingMode
        };
        _gamingSuppressCheck.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _gamingSuppressCheck.Checked += (_, _) => OnGamingSuppressToggled(true);
        _gamingSuppressCheck.Unchecked += (_, _) => OnGamingSuppressToggled(false);
        rulesStack.Children.Add(_gamingSuppressCheck);

        var ruleAddRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _appRuleProcessBox = new TextBox
        {
            Width = 150,
            Height = 26,
            Padding = new Thickness(6, 3, 6, 3),
            Margin = new Thickness(0, 0, 6, 4),
            ToolTip = T("Süreç adı (ör. code, chrome, discord, steam)", "Process name (e.g. code, chrome, discord, steam)")
        };
        _appRuleProcessBox.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        _appRuleProcessBox.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _appRuleProcessBox.SetResourceReference(Control.BorderBrushProperty, "HairlineSubtleBrush");
        ruleAddRow.Children.Add(_appRuleProcessBox);

        var addRuleBtn = MakeActionButton(T("Kural Ekle (Tümünü Duraklat)", "Add Rule (Disable All)"));
        addRuleBtn.Click += (_, _) => AddCustomAppRuleFromBox();
        ruleAddRow.Children.Add(addRuleBtn);

        foreach (var preset in ShortcutAppRulesService.GetRecommendedOptInPresets())
        {
            var captured = preset;
            var presetBtn = MakeActionButton($"+ {captured.ProcessName}");
            presetBtn.ToolTip = captured.Notes;
            presetBtn.Click += (_, _) =>
            {
                _serviceHub?.ShortcutAppRules.UpsertRule(captured);
                RefreshAppRules();
                NotificationRequested?.Invoke(T($"Uygulama kuralı eklendi: {captured.ProcessName}", $"Added app rule: {captured.ProcessName}"));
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
        var jsonHdr = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4),
            Text = T("Kısayol Profili JSON Dışa Aktar / Ön-Doğrulamalı İçe Aktar (Dry-Run)",
                     "Shortcut Profile JSON Export / Dry-Run Validated Import")
        };
        jsonHdr.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        jsonStack.Children.Add(jsonHdr);

        var jsonBtns = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var exportBtn = MakeActionButton(T("JSON Dışa Aktar", "Export JSON"));
        exportBtn.Click += (_, _) => ExportJsonToBox();
        jsonBtns.Children.Add(exportBtn);

        var dryRunBtn = MakeActionButton(T("Dry-Run Doğrula", "Validate Dry-Run"));
        dryRunBtn.Click += (_, _) => RunImportDryRun();
        jsonBtns.Children.Add(dryRunBtn);

        _applyImportBtn = MakeActionButton(T("Onayla ve İçe Aktar", "Approve & Apply Import"));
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
        var slot = ShortcutCatalogFactory.FindGlobalSlot(slotId);
        if (slot is null) return;
        _selectedSlotId = slot.Id;
        StopChordRecording();

        var s = _settingsStore.Current;
        ShortcutChord.TryParse(slot.GetModifiers(s), slot.GetKey(s), out _stagedChord);
        RefreshEditorPanel(probeNow: false);
    }

    public bool TryStageCapturedChord(Key key, Key systemKey, ModifierKeys modifiers)
    {
        if (!_isRecordingChord) return false;
        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            StopChordRecording();
            _editorFeedbackText.Text = T("Kayıt iptal edildi.", "Recording cancelled.");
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
            var detected = Win32KeyboardLayoutInfo.DetectCurrentLayout();
            var selected = GetSelectedLayoutFamily();
            _layoutInfoText.Text = T(
                $"Algılanan Klavye Düzeni: {detected.DisplayNameTr} ({detected.KlidHex}) · Analiz Modu: {selected} · Not: Windows'ta AltGr = Ctrl+Alt olduğundan TR-Q/TR-F çakışmaları sarı uyarıyla işaretlenir.",
                $"Detected Keyboard Layout: {detected.DisplayNameEn} ({detected.KlidHex}) · Evaluation Mode: {selected} · Note: Windows maps AltGr to Ctrl+Alt, flagged for TR-Q/TR-F safety.");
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

        _summaryBannerText.Text = T(
            $"Toplam {evaluated.Count} kayıt · Etkin Küresel: {globalActive}/13 · Çakışma (Kırmızı): {redCount} · Risk/Uyarı (Sarı): {yellowCount} · Harici uygulama içi kısayollar OS API ile kesin sorgulanamaz.",
            $"Total {evaluated.Count} entries · Active Global: {globalActive}/13 · Conflicts (Red): {redCount} · Risky (Yellow): {yellowCount} · Third-party app-local shortcuts cannot be enumerated via OS API.");

        string query = LocalizationService.FoldTurkish(_searchBox.Text?.Trim() ?? string.Empty);
        int catIdx = _categoryFilterCombo.SelectedIndex;

        _catalogListPanel.Children.Clear();
        foreach (var eval in evaluated)
        {
            var d = eval.Descriptor;
            if (catIdx == 1 && d.Scope != ShortcutScopeKind.GlobalHotkey) continue;
            if (catIdx == 2 && d.Scope != ShortcutScopeKind.MousePointerTrigger) continue;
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
        if (!d.IsEnabled && d.Scope == ShortcutScopeKind.GlobalHotkey) chordText += T(" (Kapalı)", " (Off)");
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
        var slot = ShortcutCatalogFactory.FindGlobalSlot(_selectedSlotId);
        if (slot is null) return;

        bool isDisabled = _settingsStore.Current.DisabledGlobalShortcutIds?.Contains(slot.Id) == true;
        _editorTitleText.Text = T(
            $"Düzenlenen Küresel Kısayol: {slot.ModuleName} ({slot.TitleTr}) · Varsayılan: {slot.DefaultModifiers}+{slot.DefaultKey}",
            $"Editing Global Shortcut: {slot.ModuleName} ({slot.TitleEn}) · Default: {slot.DefaultModifiers}+{slot.DefaultKey}");

        _captureBox.Text = _isRecordingChord
            ? T("Tuş kombinasyonuna basın (Esc iptal)...", "Press shortcut chord (Esc to cancel)...")
            : (_stagedChord.IsEmpty ? T("(Boş / Atanmamış)", "(Cleared / Unassigned)") : _stagedChord.DisplayLabel);

        _disableToggleBtn.Content = isDisabled ? T("Etkinleştir", "Enable") : T("Devre Dışı Bırak", "Disable");

        var catalog = BuildCurrentCatalog();
        var eval = ShortcutConflictEvaluator.EvaluateCandidate(
            slot.Id,
            _stagedChord,
            catalog,
            GetSelectedLayoutFamily(),
            probeNow ? _probe : null);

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
            sb.Append('\n').Append(T(
                "• IK4RUS ve bilinen Windows kurallarıyla çakışma yok (harici uygulama yerel kısayolları API ile doğrulanamaz).",
                "• Clean against IK4RUS and known Windows rules (third-party app-local bindings unknown to OS API)."));
        }

        _editorFeedbackText.Text = sb.ToString();
        _applyChordBtn.IsEnabled = eval.Severity != ShortcutSeverity.Conflict;

        // Safe alternatives (never auto-assigned!)
        _alternativesPanel.Children.Clear();
        var alts = ShortcutConflictEvaluator.SuggestSafeAlternatives(
            slot.Id, catalog, GetSelectedLayoutFamily(), probeNow ? _probe : null, maxSuggestions: 5);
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

    private void ToggleChordRecording()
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
        var slot = ShortcutCatalogFactory.FindGlobalSlot(_selectedSlotId);
        if (slot is null) return false;

        var eval = ShortcutConflictEvaluator.EvaluateCandidate(slot.Id, _stagedChord, BuildCurrentCatalog(), GetSelectedLayoutFamily(), null);
        if (eval.Severity == ShortcutSeverity.Conflict)
        {
            NotificationRequested?.Invoke(T("Çakışan veya Windows rezerve kısayol uygulanamaz.", "Cannot apply conflicting or Windows-reserved shortcut."));
            return false;
        }

        _settingsStore.Update(s =>
        {
            slot.SetBinding(s, _stagedChord.ModifiersString, _stagedChord.CanonicalKey);
            s.DisabledGlobalShortcutIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!_stagedChord.IsEmpty)
                s.DisabledGlobalShortcutIds.Remove(slot.Id);
        });

        RefreshAll();
        ShortcutsChanged?.Invoke();
        NotificationRequested?.Invoke(T($"{slot.ModuleName} kısayolu güncellendi: {(_stagedChord.IsEmpty ? "Boş" : _stagedChord.DisplayLabel)}",
            $"{slot.ModuleName} shortcut updated: {(_stagedChord.IsEmpty ? "Cleared" : _stagedChord.DisplayLabel)}"));
        return true;
    }

    private void ToggleSelectedSlotDisabled()
    {
        var slot = ShortcutCatalogFactory.FindGlobalSlot(_selectedSlotId);
        if (slot is null) return;
        bool nowDisabled = false;
        _settingsStore.Update(s =>
        {
            s.DisabledGlobalShortcutIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (s.DisabledGlobalShortcutIds.Contains(slot.Id))
            {
                s.DisabledGlobalShortcutIds.Remove(slot.Id);
                nowDisabled = false;
            }
            else
            {
                s.DisabledGlobalShortcutIds.Add(slot.Id);
                nowDisabled = true;
            }
        });
        RefreshAll();
        ShortcutsChanged?.Invoke();
        NotificationRequested?.Invoke(nowDisabled
            ? T($"{slot.ModuleName} kısayolu devre dışı bırakıldı.", $"{slot.ModuleName} shortcut disabled.")
            : T($"{slot.ModuleName} kısayolu etkinleştirildi.", $"{slot.ModuleName} shortcut enabled."));
    }

    private void ClearSelectedSlotExplicit()
    {
        var slot = ShortcutCatalogFactory.FindGlobalSlot(_selectedSlotId);
        if (slot is null) return;
        _stagedChord = ShortcutChord.Empty;
        _settingsStore.Update(s => slot.SetBinding(s, string.Empty, string.Empty));
        RefreshAll();
        ShortcutsChanged?.Invoke();
        NotificationRequested?.Invoke(T($"{slot.ModuleName} kısayolu temizlendi.", $"{slot.ModuleName} shortcut cleared."));
    }

    private void ProbeSelectedChordExplicit()
    {
        RefreshEditorPanel(probeNow: true);
    }

    private void ResetSelectedSlotDefault()
    {
        var slot = ShortcutCatalogFactory.FindGlobalSlot(_selectedSlotId);
        if (slot is null) return;
        _settingsStore.Update(s => ShortcutCatalogFactory.ResetGlobalSlotToDefault(s, slot.Id));
        RefreshAll();
        ShortcutsChanged?.Invoke();
        NotificationRequested?.Invoke(T($"{slot.ModuleName} varsayılana döndürüldü.", $"{slot.ModuleName} reset to default."));
    }

    public void ResetAllDefaultsExplicit()
    {
        _settingsStore.Update(ShortcutCatalogFactory.ResetAllGlobalSlotsToDefaults);
        RefreshAll();
        ShortcutsChanged?.Invoke();
        NotificationRequested?.Invoke(T("Tüm küresel kısayollar varsayılana döndürüldü.", "All global shortcuts reset to defaults."));
    }

    private void RefreshMouseArbitration()
    {
        _mouseFindingsPanel.Children.Clear();
        var s = _settingsStore.Current;
        var qwCfg = _serviceHub?.QuickWheel.GetConfig() ?? new();
        var mgTrigger = _serviceHub?.MouseGestures.ActivationTrigger ?? Core.Gestures.GestureActivationTrigger.RightButtonHold;
        double mgMin = _serviceHub?.MouseGestures.MinSegmentDistanceDip ?? 32.0;
        var scCfg = _serviceHub?.SmartCorners.GetConfig() ?? new();
        var scBindings = _serviceHub?.SmartCorners.GetBindings() ?? [];
        var spotCfg = _serviceHub?.SpotlightCursor.GetConfig() ?? new();

        var findings = MouseTriggerConflictAnalyzer.Analyze(
            _serviceHub?.QuickWheel.IsEnabled ?? s.EnableQuickWheel,
            qwCfg,
            _serviceHub?.MouseGestures.IsEnabled ?? s.EnableMouseGestures,
            mgTrigger,
            mgMin,
            _serviceHub?.SmartCorners.IsEnabled ?? s.EnableSmartCorners,
            scCfg,
            scBindings,
            _serviceHub?.SpotlightCursor.IsEnabled ?? s.EnableSpotlightCursor,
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
        _settingsStore.Update(s => s.SuppressGlobalHotkeysInGamingMode = enabled);
        _serviceHub?.ShortcutAppRules.SetSuppressGlobalHotkeysInGamingMode(enabled);
        ShortcutsChanged?.Invoke();
    }

    private void AddCustomAppRuleFromBox()
    {
        string proc = (_appRuleProcessBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(proc) || _serviceHub is null) return;
        if (_serviceHub.ShortcutAppRules.UpsertRule(new ShortcutAppRule
        {
            ProcessName = proc,
            DisplayName = proc,
            Enabled = true,
            DisableAllGlobalHotkeys = true,
            SuspendPointerTriggers = true
        }))
        {
            _appRuleProcessBox.Text = string.Empty;
            RefreshAppRules();
        }
    }

    private void RefreshAppRules()
    {
        _appRulesListPanel.Children.Clear();
        if (_serviceHub is null) return;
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
            var sp = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var delBtn = MakeActionButton(T("Kaldır", "Remove"));
            DockPanel.SetDock(delBtn, Dock.Right);
            delBtn.Click += (_, _) =>
            {
                _serviceHub.ShortcutAppRules.RemoveRule(captured.Id);
                RefreshAppRules();
            };
            sp.Children.Add(delBtn);

            string scope = captured.DisableAllGlobalHotkeys
                ? T("Tüm küresel kısayollar kapalı", "All global hotkeys disabled")
                : string.Join(", ", captured.DisabledShortcutIds);
            var txt = new TextBlock
            {
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Text = $"{captured.ProcessName}.exe · {scope}"
            };
            txt.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            sp.Children.Add(txt);
            _appRulesListPanel.Children.Add(sp);
        }
    }

    public string ExportJsonToBox()
    {
        string json = ShortcutProfilePortability.ExportToJson(_settingsStore.Current, _serviceHub?.ShortcutAppRules);
        _profileJsonBox.Text = json;
        _importDryRunText.Text = T("Mevcut kısayollar ve uygulama kuralları salt-veri JSON olarak dışa aktarıldı.",
                                   "Exported current shortcuts and app rules as strict data-only JSON.");
        return json;
    }

    public ShortcutProfileImportPlan RunImportDryRun(string? overrideJson = null)
    {
        string json = overrideJson ?? _profileJsonBox.Text ?? string.Empty;
        var plan = ShortcutProfilePortability.DryRunImport(json, _settingsStore.Current, GetSelectedLayoutFamily(), osProbe: null);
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
        bool ok = false;
        _settingsStore.Update(s => ok = ShortcutProfilePortability.ApplyApprovedImport(_pendingImportPlan, s, _serviceHub?.ShortcutAppRules));
        if (ok)
        {
            _pendingImportPlan = null;
            _applyImportBtn.IsEnabled = false;
            RefreshAll();
            ShortcutsChanged?.Invoke();
            NotificationRequested?.Invoke(T("Doğrulanmış kısayol profili uygulandı.", "Approved shortcut profile applied."));
        }
        return ok;
    }

    private IReadOnlyList<ShortcutDescriptor> BuildCurrentCatalog() =>
        ShortcutCatalogFactory.BuildCanonicalCatalog(
            _settingsStore.Current,
            _serviceHub?.HasCreatedPointerServices == true ? _serviceHub.QuickWheel : null,
            _serviceHub?.HasCreatedPointerServices == true ? _serviceHub.MouseGestures : null,
            _serviceHub?.HasCreatedPointerServices == true ? _serviceHub.SmartCorners : null,
            _serviceHub?.HasCreatedPointerServices == true ? _serviceHub.SpotlightCursor : null);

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
