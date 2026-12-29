using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IK4RUS.Desktop.Core.Automation;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Automation;

/// <summary>
/// Integrated no-code rule editor UI for V3.0 Automation Studio (Feature #14).
/// Supports module &amp; per-rule enable toggles (OFF default), full rule CRUD &amp; ordering,
/// typed trigger/condition/action step editing, explicit per-rule desktop impact authorization,
/// dry-run preview, safe execution, reversible undo, strict JSON import/export, and non-sensitive history.
/// </summary>
public sealed class AutomationStudioView : UserControl, IDisposable
{
    private readonly AutomationStudioService _service;
    private readonly Func<AutomationEventContext>? _contextProvider;

    private readonly TextBlock _headerText = new();
    private readonly TextBlock _safetyNoticeText = new();
    private readonly CheckBox _chkEnableModule = new();

    private readonly ListBox _rulesList = new();
    private readonly Button _btnAddRule = new();
    private readonly Button _btnDupRule = new();
    private readonly Button _btnDelRule = new();
    private readonly Button _btnMoveUp = new();
    private readonly Button _btnMoveDown = new();

    private readonly CheckBox _chkRuleEnabled = new();
    private readonly TextBox _txtRuleName = new();
    private readonly ComboBox _cmbTriggerKind = new();
    private readonly TextBox _txtTriggerParam = new();
    private readonly TextBox _txtCooldown = new();
    private readonly TextBox _txtTimeWindow = new();

    private readonly ListBox _conditionsList = new();
    private readonly ComboBox _cmbCondKind = new();
    private readonly TextBox _txtCondValue = new();
    private readonly Button _btnAddCond = new();
    private readonly Button _btnRemoveCond = new();

    private readonly ListBox _stepsList = new();
    private readonly ComboBox _cmbStepKind = new();
    private readonly TextBox _txtStepParam = new();
    private readonly Button _btnAddStep = new();
    private readonly Button _btnRemoveStep = new();
    private readonly Button _btnStepUp = new();
    private readonly Button _btnStepDown = new();

    private readonly Border _desktopAuthBanner = new();
    private readonly TextBlock _desktopImpactText = new();
    private readonly CheckBox _chkDesktopAuth = new();

    private readonly Button _btnSaveRule = new();
    private readonly Button _btnPreview = new();
    private readonly Button _btnRunNow = new();
    private readonly Button _btnUndoRun = new();
    private readonly Button _btnExportJson = new();
    private readonly Button _btnImportJson = new();
    private readonly TextBox _txtJsonExchange = new();

    private readonly TextBlock _previewOutputText = new();
    private readonly ListBox _historyList = new();

    private AutomationRule? _editingRule;
    private bool _loading;
    private bool _disposed;

    public event Action? ConfigUpdated;
    public event Action<string>? NotificationRequested;

    public string PreviewOutputSummary => _previewOutputText.Text;
    public int DisplayedRuleCount => _rulesList.Items.Count;
    public int DisplayedHistoryCount => _historyList.Items.Count;

    public AutomationStudioView(
        AutomationStudioService service,
        Func<AutomationEventContext>? contextProvider = null)
    {
        _service = service;
        _contextProvider = contextProvider;

        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "FontSizeBody");

        BuildLayout();
        _service.ConfigChanged += OnServiceChanged;
        _service.HistoryChanged += OnServiceChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Refresh();
    }

    private void BuildLayout()
    {
        var root = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };

        _headerText.FontSize = 11;
        _headerText.Margin = new Thickness(0, 0, 0, 4);
        _headerText.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _headerText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        root.Children.Add(_headerText);

        _safetyNoticeText.FontSize = 11;
        _safetyNoticeText.TextWrapping = TextWrapping.Wrap;
        _safetyNoticeText.Margin = new Thickness(0, 0, 0, 8);
        _safetyNoticeText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_safetyNoticeText);

        _chkEnableModule.Margin = new Thickness(0, 0, 0, 10);
        _chkEnableModule.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkEnableModule.Checked += (_, _) => OnModuleToggleChanged();
        _chkEnableModule.Unchecked += (_, _) => OnModuleToggleChanged();
        root.Children.Add(_chkEnableModule);

        // Rule list + CRUD controls
        var listToolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var btn in new[] { _btnAddRule, _btnDupRule, _btnDelRule, _btnMoveUp, _btnMoveDown })
        {
            btn.Margin = new Thickness(0, 0, 6, 4);
            btn.Padding = new Thickness(9, 4, 9, 4);
            listToolbar.Children.Add(btn);
        }
        _btnAddRule.Click += (_, _) => CreateNewRule();
        _btnDupRule.Click += (_, _) => DuplicateSelectedRule();
        _btnDelRule.Click += (_, _) => DeleteSelectedRule();
        _btnMoveUp.Click += (_, _) => MoveSelectedRule(-1);
        _btnMoveDown.Click += (_, _) => MoveSelectedRule(1);
        root.Children.Add(listToolbar);

        _rulesList.Height = 110;
        _rulesList.Margin = new Thickness(0, 0, 0, 10);
        _rulesList.SelectionChanged += (_, _) => LoadSelectedRuleIntoEditor();
        root.Children.Add(_rulesList);

        // Editor card
        var editorCard = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 10)
        };
        editorCard.SetResourceReference(Border.BackgroundProperty, "SurfaceCardBrush");
        editorCard.SetResourceReference(Border.BorderBrushProperty, "HairlineSubtleBrush");

        var ed = new StackPanel();
        var topRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _chkRuleEnabled.VerticalAlignment = VerticalAlignment.Center;
        _chkRuleEnabled.Margin = new Thickness(0, 0, 12, 4);
        _chkRuleEnabled.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _txtRuleName.Width = 210;
        _txtRuleName.Margin = new Thickness(0, 0, 8, 4);
        topRow.Children.Add(_chkRuleEnabled);
        topRow.Children.Add(_txtRuleName);
        ed.Children.Add(topRow);

        var trigRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _cmbTriggerKind.ItemsSource = Enum.GetValues<AutomationTriggerKind>();
        _cmbTriggerKind.Width = 175;
        _cmbTriggerKind.Margin = new Thickness(0, 0, 6, 4);
        _txtTriggerParam.Width = 110;
        _txtTriggerParam.Margin = new Thickness(0, 0, 6, 4);
        _txtCooldown.Width = 62;
        _txtCooldown.Margin = new Thickness(0, 0, 6, 4);
        _txtTimeWindow.Width = 96;
        _txtTimeWindow.Margin = new Thickness(0, 0, 0, 4);
        trigRow.Children.Add(_cmbTriggerKind);
        trigRow.Children.Add(_txtTriggerParam);
        trigRow.Children.Add(_txtCooldown);
        trigRow.Children.Add(_txtTimeWindow);
        ed.Children.Add(trigRow);

        // Conditions editor
        var condBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _cmbCondKind.ItemsSource = Enum.GetValues<AutomationConditionKind>();
        _cmbCondKind.SelectedIndex = 0;
        _cmbCondKind.Width = 170;
        _cmbCondKind.Margin = new Thickness(0, 0, 6, 4);
        _txtCondValue.Width = 110;
        _txtCondValue.Margin = new Thickness(0, 0, 6, 4);
        _btnAddCond.Margin = new Thickness(0, 0, 6, 4);
        _btnAddCond.Padding = new Thickness(8, 3, 8, 3);
        _btnRemoveCond.Margin = new Thickness(0, 0, 0, 4);
        _btnRemoveCond.Padding = new Thickness(8, 3, 8, 3);
        _btnAddCond.Click += (_, _) => AddConditionToDraft();
        _btnRemoveCond.Click += (_, _) => RemoveSelectedConditionFromDraft();
        condBar.Children.Add(_cmbCondKind);
        condBar.Children.Add(_txtCondValue);
        condBar.Children.Add(_btnAddCond);
        condBar.Children.Add(_btnRemoveCond);
        ed.Children.Add(condBar);

        _conditionsList.Height = 64;
        _conditionsList.Margin = new Thickness(0, 0, 0, 8);
        ed.Children.Add(_conditionsList);

        // Action steps editor
        var stepBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _cmbStepKind.ItemsSource = Enum.GetValues<AutomationActionKind>();
        _cmbStepKind.SelectedIndex = 0;
        _cmbStepKind.Width = 175;
        _cmbStepKind.Margin = new Thickness(0, 0, 6, 4);
        _txtStepParam.Width = 120;
        _txtStepParam.Margin = new Thickness(0, 0, 6, 4);
        foreach (var b in new[] { _btnAddStep, _btnRemoveStep, _btnStepUp, _btnStepDown })
        {
            b.Margin = new Thickness(0, 0, 5, 4);
            b.Padding = new Thickness(7, 3, 7, 3);
            stepBar.Children.Add(b);
        }
        _btnAddStep.Click += (_, _) => AddStepToDraft();
        _btnRemoveStep.Click += (_, _) => RemoveSelectedStepFromDraft();
        _btnStepUp.Click += (_, _) => MoveSelectedStepInDraft(-1);
        _btnStepDown.Click += (_, _) => MoveSelectedStepInDraft(1);
        stepBar.Children.Insert(0, _txtStepParam);
        stepBar.Children.Insert(0, _cmbStepKind);
        ed.Children.Add(stepBar);

        _stepsList.Height = 76;
        _stepsList.Margin = new Thickness(0, 0, 0, 8);
        ed.Children.Add(_stepsList);

        // Explicit per-rule desktop authorization card
        _desktopAuthBanner.CornerRadius = new CornerRadius(8);
        _desktopAuthBanner.BorderThickness = new Thickness(1);
        _desktopAuthBanner.Padding = new Thickness(8);
        _desktopAuthBanner.Margin = new Thickness(0, 0, 0, 8);
        _desktopAuthBanner.SetResourceReference(Border.BackgroundProperty, "RecessedBrush");
        _desktopAuthBanner.SetResourceReference(Border.BorderBrushProperty, "HairlineSubtleBrush");

        var authStack = new StackPanel();
        _desktopImpactText.FontSize = 11;
        _desktopImpactText.TextWrapping = TextWrapping.Wrap;
        _desktopImpactText.Margin = new Thickness(0, 0, 0, 4);
        _desktopImpactText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        _chkDesktopAuth.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkDesktopAuth.Checked += (_, _) => OnDesktopAuthCheckboxChanged(true);
        _chkDesktopAuth.Unchecked += (_, _) => OnDesktopAuthCheckboxChanged(false);
        authStack.Children.Add(_desktopImpactText);
        authStack.Children.Add(_chkDesktopAuth);
        _desktopAuthBanner.Child = authStack;
        ed.Children.Add(_desktopAuthBanner);

        // Primary actions: Save, Dry-Run Preview, Run, Undo
        var actionRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var b in new[] { _btnSaveRule, _btnPreview, _btnRunNow, _btnUndoRun, _btnExportJson, _btnImportJson })
        {
            b.Margin = new Thickness(0, 0, 6, 4);
            b.Padding = new Thickness(10, 4, 10, 4);
            actionRow.Children.Add(b);
        }
        _btnSaveRule.Click += (_, _) => SaveDraftRule();
        _btnPreview.Click += (_, _) => RunDryRunPreview();
        _btnRunNow.Click += async (_, _) => await RunSelectedRuleNowAsync();
        _btnUndoRun.Click += async (_, _) => await UndoLastRunAsync();
        _btnExportJson.Click += (_, _) => ExportSelectedRuleJson();
        _btnImportJson.Click += (_, _) => ImportRuleFromTextBox();
        ed.Children.Add(actionRow);

        _txtJsonExchange.Height = 46;
        _txtJsonExchange.AcceptsReturn = true;
        _txtJsonExchange.TextWrapping = TextWrapping.Wrap;
        _txtJsonExchange.FontSize = 10.5;
        _txtJsonExchange.Margin = new Thickness(0, 0, 0, 6);
        _txtJsonExchange.SetResourceReference(TextBox.FontFamilyProperty, "FontMono");
        ed.Children.Add(_txtJsonExchange);

        _previewOutputText.FontSize = 11;
        _previewOutputText.TextWrapping = TextWrapping.Wrap;
        _previewOutputText.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _previewOutputText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        ed.Children.Add(_previewOutputText);

        editorCard.Child = ed;
        root.Children.Add(editorCard);

        // Non-sensitive History list
        _historyList.Height = 96;
        root.Children.Add(_historyList);

        Shell.DesktopCanvas.WidgetUiFactory.ApplyStudioControlStyles(root);
        Content = root;
    }

    public void Refresh()
    {
        if (_disposed) return;
        _loading = true;
        try
        {
            bool tr = LocalizationService.Instance.IsTurkish;
            var cfg = _service.GetConfig();

            _headerText.Text = tr
                ? "V3.0 OTOMASYON STÜDYOSU (AUTOMATION STUDIO) · YEREL KODSUZ KURAL MOTORU"
                : "V3.0 AUTOMATION STUDIO · LOCAL NO-CODE RULE ENGINE";

            _safetyNoticeText.Text = tr
                ? "Yalnızca izinli IK4RUS eylemleri · Kabuk/betik/dosya silme/ağ aktarımı KESİNLİKLE engellidir · Masaüstünü etkileyen kurallar sürüm bazlı açık kullanıcı onayı gerektirir."
                : "Allowlisted IK4RUS actions only · Arbitrary shells, scripts, file deletion, and outbound data transfer are strictly blocked · Desktop-affecting rules require explicit version-bound approval.";

            _chkEnableModule.Content = tr
                ? "Otomasyon Stüdyosu Etkin (Varsayılan KAPALI · Kapalıyken sıfır olay aboneliği)"
                : "Enable Automation Studio (Default OFF · Zero event subscriptions when disabled)";
            _chkEnableModule.IsChecked = cfg.Enabled;

            _btnAddRule.Content = tr ? "+ Kural" : "+ Rule";
            _btnDupRule.Content = tr ? "Çoğalt" : "Duplicate";
            _btnDelRule.Content = tr ? "Sil" : "Delete";
            _btnMoveUp.Content = "↑";
            _btnMoveDown.Content = "↓";

            _chkRuleEnabled.Content = tr ? "Kural Etkin" : "Rule Enabled";
            _btnAddCond.Content = tr ? "+ Koşul" : "+ Condition";
            _btnRemoveCond.Content = tr ? "Kaldır" : "Remove";
            _btnAddStep.Content = tr ? "+ Adım" : "+ Step";
            _btnRemoveStep.Content = tr ? "Kaldır" : "Remove";
            _btnStepUp.Content = "↑";
            _btnStepDown.Content = "↓";

            _btnSaveRule.Content = tr ? "Kuralı Kaydet" : "Save Rule";
            _btnPreview.Content = tr ? "Önizle (Dry-Run)" : "Dry-Run Preview";
            _btnRunNow.Content = tr ? "Şimdi Çalıştır" : "Run Now";
            _btnUndoRun.Content = tr ? "Son Çalıştırmayı Geri Al" : "Undo Last Run";
            _btnExportJson.Content = tr ? "JSON Dışa Aktar" : "Export JSON";
            _btnImportJson.Content = tr ? "JSON İçe Aktar" : "Import JSON";
            _btnUndoRun.IsEnabled = _service.CanUndoLastRun;

            string? prevSelectedId = _editingRule?.Id;
            var rules = _service.GetRules();
            _rulesList.Items.Clear();
            int selIdx = -1;
            for (int i = 0; i < rules.Count; i++)
            {
                var r = rules[i];
                string stateBadge = r.Enabled ? (tr ? "AÇIK" : "ON") : (tr ? "KAPALI" : "OFF");
                string deskTag = r.HasDesktopAffectingSteps
                    ? (r.IsDesktopAuthorizationValid ? " · [DESK OK]" : " · [DESK AUTH REQ]")
                    : string.Empty;
                _rulesList.Items.Add(new ListBoxItem
                {
                    Tag = r.Id,
                    Content = $"[{stateBadge}] {r.Name} (v{r.RuleVersion}) · {r.Trigger.Kind} -> {r.Steps.Count} step(s){deskTag}"
                });
                if (prevSelectedId is not null && r.Id.Equals(prevSelectedId, StringComparison.OrdinalIgnoreCase))
                    selIdx = i;
            }

            if (selIdx < 0 && _rulesList.Items.Count > 0) selIdx = 0;
            _rulesList.SelectedIndex = selIdx;

            RefreshHistoryList(tr);
            AutomationProperties.SetName(_chkEnableModule, (string)_chkEnableModule.Content);
            AutomationProperties.SetName(_btnPreview, (string)_btnPreview.Content);
            AutomationProperties.SetName(_btnRunNow, (string)_btnRunNow.Content);
        }
        finally
        {
            _loading = false;
        }

        LoadSelectedRuleIntoEditor();
    }

    public AutomationPreviewResult? TriggerDryRunPreviewForSelected(AutomationEventContext? overrideCtx = null)
    {
        if (_editingRule is null) return null;
        var ctx = overrideCtx ?? BuildCurrentContext(AutomationTriggerKind.Manual);
        var prev = _service.PreviewRule(_editingRule.Id, ctx, ignoreTriggerCheck: ctx.TriggerKind == AutomationTriggerKind.Manual);
        _previewOutputText.Text = $"[DRY-RUN v{prev.RuleVersion}] {prev.Verdict} · {prev.Summary}";
        return prev;
    }

    private void LoadSelectedRuleIntoEditor()
    {
        if (_loading || _disposed) return;
        _loading = true;
        try
        {
            string? id = (_rulesList.SelectedItem as ListBoxItem)?.Tag as string;
            _editingRule = id is not null ? _service.GetRule(id) : null;
            if (_editingRule is null) return;

            _chkRuleEnabled.IsChecked = _editingRule.Enabled;
            _txtRuleName.Text = _editingRule.Name;
            _cmbTriggerKind.SelectedItem = _editingRule.Trigger.Kind;
            _txtTriggerParam.Text = _editingRule.Trigger.Parameter;
            _txtCooldown.Text = _editingRule.CooldownSeconds.ToString();
            _txtTimeWindow.Text = _editingRule.ActiveTimeWindow;

            RefreshDraftCollections();
            RefreshDesktopAuthPanel();
        }
        finally
        {
            _loading = false;
        }
    }

    private void RefreshDraftCollections()
    {
        _conditionsList.Items.Clear();
        _stepsList.Items.Clear();
        if (_editingRule is null) return;

        foreach (var c in _editingRule.Conditions)
            _conditionsList.Items.Add(new ListBoxItem { Tag = c.Id, Content = $"{c.Kind} = {c.Value}" });

        for (int i = 0; i < _editingRule.Steps.Count; i++)
        {
            var s = _editingRule.Steps[i];
            string impact = AutomationRuleValidator.RequiresDesktopAuthorization(s.Kind) ? "[DESKTOP]" : "[IK4RUS]";
            _stepsList.Items.Add(new ListBoxItem { Tag = s.Id, Content = $"{i + 1}. {impact} {s.Kind} ({s.Parameter})" });
        }
    }

    private void RefreshDesktopAuthPanel()
    {
        if (_editingRule is null) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        _desktopImpactText.Text = AutomationRuleValidator.DescribeDesktopImpact(_editingRule, tr);
        bool needsDesktop = _editingRule.HasDesktopAffectingSteps;
        _chkDesktopAuth.IsEnabled = needsDesktop;
        _chkDesktopAuth.Content = needsDesktop
            ? (tr
                ? $"Bu kural sürümü (v{_editingRule.RuleVersion}) için masaüstü etkisini açıkça onaylıyorum"
                : $"I explicitly authorize desktop impact for this rule version (v{_editingRule.RuleVersion})")
            : (tr ? "Masaüstü etkisi yok (ek onay gerekmez)" : "No desktop impact (no extra approval needed)");
        _chkDesktopAuth.IsChecked = needsDesktop && _editingRule.IsDesktopAuthorizationValid;
    }

    private void RefreshHistoryList(bool tr)
    {
        _historyList.Items.Clear();
        foreach (var h in _service.GetHistory().Take(25))
        {
            string mode = h.IsDryRun ? "DRY" : "RUN";
            _historyList.Items.Add(
                $"[{mode}] {h.TimestampUtc.ToLocalTime():HH:mm:ss} · {h.RuleName} (v{h.RuleVersion}) · {h.Status} · {h.Summary}");
        }
        if (_historyList.Items.Count == 0)
        {
            _historyList.Items.Add(tr ? "Henüz otomasyon çalışma kaydı yok." : "No automation runs recorded yet.");
        }
    }

    private void OnModuleToggleChanged()
    {
        if (_loading || _disposed) return;
        bool enabled = _chkEnableModule.IsChecked == true;
        _service.SetEnabled(enabled);
        ConfigUpdated?.Invoke();
        bool tr = LocalizationService.Instance.IsTurkish;
        NotificationRequested?.Invoke(enabled
            ? (tr ? "Otomasyon Stüdyosu etkinleştirildi" : "Automation Studio enabled")
            : (tr ? "Otomasyon Stüdyosu kapatıldı" : "Automation Studio disabled"));
    }

    private void CreateNewRule()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var draft = new AutomationRule
        {
            Name = tr ? "Yeni Otomasyon Kuralı" : "New Automation Rule",
            Enabled = false,
            Trigger = new AutomationTriggerSpec { Kind = AutomationTriggerKind.Manual },
            Steps = [new AutomationActionStep { Kind = AutomationActionKind.SendNotification, Parameter = tr ? "Kural çalıştı" : "Rule executed" }],
            CooldownSeconds = 30
        };
        var (ok, saved, errs) = _service.AddOrUpdateRule(draft);
        if (ok && saved is not null)
        {
            _editingRule = saved;
            ConfigUpdated?.Invoke();
            Refresh();
        }
        else
        {
            _previewOutputText.Text = string.Join("; ", errs);
        }
    }

    private void DuplicateSelectedRule()
    {
        if (_editingRule is null) return;
        var copy = _service.DuplicateRule(_editingRule.Id);
        if (copy is not null)
        {
            _editingRule = copy;
            ConfigUpdated?.Invoke();
            Refresh();
        }
    }

    private void DeleteSelectedRule()
    {
        if (_editingRule is null) return;
        if (_service.DeleteRule(_editingRule.Id))
        {
            _editingRule = null;
            ConfigUpdated?.Invoke();
            Refresh();
        }
    }

    private void MoveSelectedRule(int delta)
    {
        if (_editingRule is null) return;
        if (_service.MoveRule(_editingRule.Id, delta))
        {
            ConfigUpdated?.Invoke();
            Refresh();
        }
    }

    private void AddConditionToDraft()
    {
        if (_editingRule is null) return;
        var kind = _cmbCondKind.SelectedItem is AutomationConditionKind k ? k : AutomationConditionKind.ActiveProfileIs;
        _editingRule.Conditions.Add(new AutomationConditionSpec { Kind = kind, Value = (_txtCondValue.Text ?? string.Empty).Trim() });
        _txtCondValue.Text = string.Empty;
        RefreshDraftCollections();
    }

    private void RemoveSelectedConditionFromDraft()
    {
        if (_editingRule is null || _conditionsList.SelectedIndex < 0) return;
        if (_conditionsList.SelectedIndex < _editingRule.Conditions.Count)
        {
            _editingRule.Conditions.RemoveAt(_conditionsList.SelectedIndex);
            RefreshDraftCollections();
        }
    }

    private void AddStepToDraft()
    {
        if (_editingRule is null) return;
        var kind = _cmbStepKind.SelectedItem is AutomationActionKind k ? k : AutomationActionKind.SendNotification;
        _editingRule.Steps.Add(new AutomationActionStep { Kind = kind, Parameter = (_txtStepParam.Text ?? string.Empty).Trim() });
        _txtStepParam.Text = string.Empty;
        RefreshDraftCollections();
        RefreshDesktopAuthPanel();
    }

    private void RemoveSelectedStepFromDraft()
    {
        if (_editingRule is null || _stepsList.SelectedIndex < 0) return;
        if (_stepsList.SelectedIndex < _editingRule.Steps.Count)
        {
            _editingRule.Steps.RemoveAt(_stepsList.SelectedIndex);
            RefreshDraftCollections();
            RefreshDesktopAuthPanel();
        }
    }

    private void MoveSelectedStepInDraft(int delta)
    {
        if (_editingRule is null) return;
        int idx = _stepsList.SelectedIndex;
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= _editingRule.Steps.Count) return;
        (_editingRule.Steps[idx], _editingRule.Steps[target]) = (_editingRule.Steps[target], _editingRule.Steps[idx]);
        RefreshDraftCollections();
        _stepsList.SelectedIndex = target;
    }

    private void OnDesktopAuthCheckboxChanged(bool authorized)
    {
        if (_loading || _disposed || _editingRule is null) return;
        if (_service.SetDesktopImpactAuthorization(_editingRule.Id, _editingRule.RuleVersion, authorized))
        {
            _editingRule = _service.GetRule(_editingRule.Id);
            ConfigUpdated?.Invoke();
            RefreshDesktopAuthPanel();
        }
    }

    private void SaveDraftRule()
    {
        if (_editingRule is null) return;
        _editingRule.Name = (_txtRuleName.Text ?? string.Empty).Trim();
        _editingRule.Enabled = _chkRuleEnabled.IsChecked == true;
        _editingRule.Trigger = new AutomationTriggerSpec
        {
            Kind = _cmbTriggerKind.SelectedItem is AutomationTriggerKind tk ? tk : AutomationTriggerKind.Manual,
            Parameter = (_txtTriggerParam.Text ?? string.Empty).Trim()
        };
        _editingRule.CooldownSeconds = int.TryParse(_txtCooldown.Text, out int cd) ? cd : 30;
        _editingRule.ActiveTimeWindow = (_txtTimeWindow.Text ?? string.Empty).Trim();

        var (ok, saved, errs) = _service.AddOrUpdateRule(_editingRule);
        if (ok && saved is not null)
        {
            _editingRule = saved;
            _previewOutputText.Text = $"Saved '{saved.Name}' (v{saved.RuleVersion}).";
            ConfigUpdated?.Invoke();
            Refresh();
        }
        else
        {
            _previewOutputText.Text = "Validation error: " + string.Join("; ", errs);
        }
    }

    private void RunDryRunPreview()
    {
        TriggerDryRunPreviewForSelected();
    }

    private async Task RunSelectedRuleNowAsync()
    {
        if (_editingRule is null) return;
        var ctx = BuildCurrentContext(AutomationTriggerKind.Manual);
        var res = await _service.ExecuteRuleAsync(_editingRule.Id, ctx, dryRun: false, expectedRuleVersion: _editingRule.RuleVersion);
        await Dispatcher.InvokeAsync(() =>
        {
            _previewOutputText.Text = $"[RUN v{res.RuleVersion}] {res.Status} · {res.Summary}";
            _btnUndoRun.IsEnabled = _service.CanUndoLastRun;
            RefreshHistoryList(LocalizationService.Instance.IsTurkish);
        });
    }

    private async Task UndoLastRunAsync()
    {
        var undo = await _service.UndoLastRunAsync();
        await Dispatcher.InvokeAsync(() =>
        {
            _previewOutputText.Text = $"[UNDO] {undo.Summary}";
            _btnUndoRun.IsEnabled = _service.CanUndoLastRun;
        });
    }

    private void ExportSelectedRuleJson()
    {
        if (_editingRule is null) return;
        try
        {
            _txtJsonExchange.Text = _service.ExportRuleJson(_editingRule.Id);
            _previewOutputText.Text = $"Exported '{_editingRule.Name}' JSON (authorization stripped for safety).";
        }
        catch (Exception ex)
        {
            _previewOutputText.Text = ex.Message;
        }
    }

    private void ImportRuleFromTextBox()
    {
        var (ok, rule, msg) = _service.ImportRuleJson(_txtJsonExchange.Text ?? string.Empty);
        _previewOutputText.Text = ok && rule is not null
            ? $"Imported '{rule.Name}' (disabled & unauthorized until reviewed)."
            : $"Import rejected: {msg}";
        if (ok && rule is not null)
        {
            _editingRule = rule;
            ConfigUpdated?.Invoke();
            Refresh();
        }
    }

    private AutomationEventContext BuildCurrentContext(AutomationTriggerKind triggerKind)
    {
        if (_contextProvider is not null)
        {
            var baseCtx = _contextProvider();
            return baseCtx with { TriggerKind = triggerKind };
        }
        return new AutomationEventContext(triggerKind, DateTime.Now);
    }

    private void OnServiceChanged()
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
        _service.HistoryChanged -= OnServiceChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
