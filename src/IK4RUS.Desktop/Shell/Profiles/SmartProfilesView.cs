using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Profiles;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Localization;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Shell.Profiles;

/// <summary>
/// Interactive WPF Smart Profiles 2.0 Studio view (Section 10).
/// Lists all 8 built-in profiles + custom profiles, allows manual activation, override release,
/// profile settings editing (theme, layout, Dynamic Core mode, performance, workspace, notifications),
/// full automatic trigger rule CRUD (kind, match value, priority 1..100, day-of-week filter,
/// enable/disable toggle, delete), and `.ikprofile` import/export.
/// </summary>
public sealed class SmartProfilesView : UserControl, IDisposable
{
    private sealed record TriggerListItem(ProfileTriggerRule Rule, string Display)
    {
        public override string ToString() => Display;
    }

    private static readonly (DayOfWeek Day, string Tr, string En)[] OrderedDays =
    [
        (DayOfWeek.Monday, "Pzt", "Mon"),
        (DayOfWeek.Tuesday, "Sal", "Tue"),
        (DayOfWeek.Wednesday, "Çar", "Wed"),
        (DayOfWeek.Thursday, "Per", "Thu"),
        (DayOfWeek.Friday, "Cum", "Fri"),
        (DayOfWeek.Saturday, "Cmt", "Sat"),
        (DayOfWeek.Sunday, "Paz", "Sun")
    ];

    private readonly Ik4rusServiceHub _hub;
    private readonly TextBlock _titleHdr;
    private readonly ListBox _profilesList;
    private readonly Button _activateBtn;
    private readonly Button _clearOverrideBtn;
    private readonly Button _saveEditBtn;
    private readonly Button _exportBtn;
    private readonly Button _importBtn;
    private readonly ComboBox _themeCombo;
    private readonly ComboBox _layoutCombo;
    private readonly ComboBox _coreModeCombo;
    private readonly ComboBox _perfModeCombo;
    private readonly ComboBox _visualizerCombo;
    private readonly ComboBox _wallpaperPresetCombo;
    private readonly ComboBox _animStyleCombo;
    private readonly TextBox _workspaceBox;
    private readonly CheckBox _gamingSuppressCheck;
    private readonly CheckBox _quietNotifCheck;
    private readonly TextBlock _trgHdr;
    private readonly ComboBox _triggerKindCombo;
    private readonly TextBox _triggerMatchBox;
    private readonly ComboBox _triggerPriorityCombo;
    private readonly Dictionary<DayOfWeek, CheckBox> _dayChecks = new();
    private readonly Button _addTrgBtn;
    private readonly Button _toggleTrgBtn;
    private readonly Button _deleteTrgBtn;
    private readonly ListBox _triggersList;
    private readonly TextBlock _statusText;

    private SmartProfileDefinition? _selected;
    private bool _disposed;

    public int ProfileCount => _profilesList.Items.Count;
    public int TriggerRuleCount => _triggersList.Items.Count;
    public string StatusSummary => _statusText.Text;

    public event Action<SmartProfileDefinition>? ProfileActivatedUi;

    public SmartProfilesView(Ik4rusServiceHub hub)
    {
        _hub = hub;
        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "FontSizeBody");
        var root = new StackPanel { Margin = new Thickness(8) };

        _titleHdr = new TextBlock
        {
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _titleHdr.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _titleHdr.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        root.Children.Add(_titleHdr);

        _profilesList = new ListBox
        {
            MaxHeight = 124,
            DisplayMemberPath = nameof(SmartProfileDefinition.NameTr),
            Margin = new Thickness(0, 0, 0, 8)
        };
        _profilesList.SelectionChanged += (_, _) =>
        {
            if (_profilesList.SelectedItem is SmartProfileDefinition p) LoadSelectedProfile(p);
        };
        root.Children.Add(_profilesList);

        var actionsRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _activateBtn = new Button { Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 4) };
        _activateBtn.Click += (_, _) => ActivateSelectedProfile();

        _statusText = new TextBlock { FontSize = 11, Opacity = 0.85, TextWrapping = TextWrapping.Wrap };
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");

        _clearOverrideBtn = new Button { Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 4) };
        _clearOverrideBtn.Click += (_, _) =>
        {
            _hub.Profiles.ClearManualOverride();
            bool tr = LocalizationService.Instance.IsTurkish;
            _statusText.Text = tr
                ? "Manuel öncelik serbest bırakıldı (otomatik tetikleyiciler aktif)."
                : "Manual override cleared (automatic triggers active).";
        };
        _saveEditBtn = new Button { Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 4) };
        _saveEditBtn.Click += (_, _) => SaveSelectedProfileEdits();

        _exportBtn = new Button { Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 0, 6, 4) };
        _exportBtn.Click += (_, _) => PromptExportSelected();

        _importBtn = new Button { Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 0, 6, 4) };
        _importBtn.Click += (_, _) => PromptImportProfile();

        actionsRow.Children.Add(_activateBtn);
        actionsRow.Children.Add(_clearOverrideBtn);
        actionsRow.Children.Add(_saveEditBtn);
        actionsRow.Children.Add(_exportBtn);
        actionsRow.Children.Add(_importBtn);
        root.Children.Add(actionsRow);

        // Editor fields: Theme, Widget Layout, Dynamic Core Mode, Performance Mode, Visualizer, Wallpaper, Animation Style, Workspace ID
        var editGrid = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _themeCombo = new ComboBox { Width = 118, Margin = new Thickness(0, 0, 6, 4) };
        _layoutCombo = new ComboBox { Width = 118, Margin = new Thickness(0, 0, 6, 4) };
        _coreModeCombo = new ComboBox { Width = 98, ItemsSource = new[] { "Minimal", "Classic", "Extended", "Floating", "Auto" }, Margin = new Thickness(0, 0, 6, 4) };
        _perfModeCombo = new ComboBox { Width = 98, ItemsSource = Enum.GetValues<PerformanceMode>(), Margin = new Thickness(0, 0, 6, 4) };
        _visualizerCombo = new ComboBox { Width = 136, Margin = new Thickness(0, 0, 6, 4) };
        _wallpaperPresetCombo = new ComboBox { Width = 122, Margin = new Thickness(0, 0, 6, 4) };
        _animStyleCombo = new ComboBox { Width = 98, ItemsSource = new[] { "", "Snappy", "Balanced", "Fluid", "Reduced" }, Margin = new Thickness(0, 0, 6, 4) };
        _workspaceBox = new TextBox { Width = 104, Margin = new Thickness(0, 0, 6, 4) };
        editGrid.Children.Add(_themeCombo);
        editGrid.Children.Add(_layoutCombo);
        editGrid.Children.Add(_coreModeCombo);
        editGrid.Children.Add(_perfModeCombo);
        editGrid.Children.Add(_visualizerCombo);
        editGrid.Children.Add(_wallpaperPresetCombo);
        editGrid.Children.Add(_animStyleCombo);
        editGrid.Children.Add(_workspaceBox);
        root.Children.Add(editGrid);

        var flagsRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _gamingSuppressCheck = new CheckBox { Margin = new Thickness(0, 0, 12, 4) };
        _gamingSuppressCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _quietNotifCheck = new CheckBox { Margin = new Thickness(0, 0, 12, 4) };
        _quietNotifCheck.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        flagsRow.Children.Add(_gamingSuppressCheck);
        flagsRow.Children.Add(_quietNotifCheck);
        root.Children.Add(flagsRow);

        // Trigger rules section
        _trgHdr = new TextBlock { FontSize = 10 };
        _trgHdr.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _trgHdr.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_trgHdr);

        var trgRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        _triggerKindCombo = new ComboBox { Width = 148, ItemsSource = Enum.GetValues<ProfileTriggerKind>(), SelectedIndex = 0, Margin = new Thickness(0, 0, 6, 4) };
        _triggerMatchBox = new TextBox { Width = 118, Text = "Code", Margin = new Thickness(0, 0, 6, 4) };
        _triggerPriorityCombo = new ComboBox { Width = 68, ItemsSource = new[] { 90, 80, 70, 60, 50, 40, 20 }, SelectedItem = 60, Margin = new Thickness(0, 0, 6, 4) };
        _addTrgBtn = new Button { Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 4) };
        _addTrgBtn.Click += (_, _) => AddTriggerFromInputs();
        trgRow.Children.Add(_triggerKindCombo);
        trgRow.Children.Add(_triggerMatchBox);
        trgRow.Children.Add(_triggerPriorityCombo);
        trgRow.Children.Add(_addTrgBtn);
        root.Children.Add(trgRow);

        // Optional day-of-week filter row (unchecked all = every day)
        var daysRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (day, trLbl, _) in OrderedDays)
        {
            var cb = new CheckBox { Content = trLbl, FontSize = 10.5, Margin = new Thickness(0, 0, 8, 2) };
            cb.SetResourceReference(Control.ForegroundProperty, "SecondaryTextBrush");
            _dayChecks[day] = cb;
            daysRow.Children.Add(cb);
        }
        root.Children.Add(daysRow);

        _triggersList = new ListBox { MaxHeight = 96, Margin = new Thickness(0, 0, 0, 4) };
        root.Children.Add(_triggersList);

        var trgActionsRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _toggleTrgBtn = new Button { Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 2) };
        _toggleTrgBtn.Click += (_, _) => ToggleSelectedTriggerEnabled();
        _deleteTrgBtn = new Button { Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 2) };
        _deleteTrgBtn.Click += (_, _) => DeleteSelectedTrigger();
        trgActionsRow.Children.Add(_toggleTrgBtn);
        trgActionsRow.Children.Add(_deleteTrgBtn);
        root.Children.Add(trgActionsRow);

        root.Children.Add(_statusText);

        Shell.DesktopCanvas.WidgetUiFactory.ApplyStudioControlStyles(root, primaryAccentButton: _activateBtn);
        Content = root;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        RefreshLocalizedUi();
        RefreshLists();
    }

    private void OnLanguageChanged()
    {
        if (_disposed) return;
        Dispatcher.BeginInvoke(() =>
        {
            RefreshLocalizedUi();
            RefreshLists();
        });
    }

    public void RefreshLocalizedUi()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _titleHdr.Text = tr ? "SMART PROFILES · 8 HAZIR PROFİL & OTOMASYON" : "SMART PROFILES · 8 BUILT-IN PROFILES & AUTOMATION";
        _profilesList.DisplayMemberPath = tr ? nameof(SmartProfileDefinition.NameTr) : nameof(SmartProfileDefinition.NameEn);
        _activateBtn.Content = tr ? "Profili Etkinleştir" : "Activate Profile";
        _clearOverrideBtn.Content = tr ? "Otomatik Tetiklemeye İzin Ver" : "Allow Auto Triggers";
        _saveEditBtn.Content = tr ? "Profili Kaydet" : "Save Profile";
        _exportBtn.Content = tr ? "Dışa Aktar (.ikprofile)" : "Export (.ikprofile)";
        _importBtn.Content = tr ? "İçe Aktar" : "Import";
        _themeCombo.ToolTip = tr ? "Bağlı Tema" : "Linked Theme";
        _layoutCombo.ToolTip = tr ? "Bağlı Widget Düzeni" : "Linked Widget Layout";
        _coreModeCombo.ToolTip = tr ? "Dynamic Core Modu" : "Dynamic Core Mode";
        _perfModeCombo.ToolTip = tr ? "Performans Modu" : "Performance Mode";
        _visualizerCombo.ToolTip = tr ? "Bağlı Visualizer Preseti" : "Linked Visualizer Preset";
        _wallpaperPresetCombo.ToolTip = tr ? "Bağlı Duvar Kâğıdı Preseti" : "Linked Wallpaper Preset";
        _animStyleCombo.ToolTip = tr ? "Animasyon Stili (Snappy/Balanced/Fluid/Reduced)" : "Animation Style (Snappy/Balanced/Fluid/Reduced)";
        _workspaceBox.ToolTip = tr ? "Workspace ID (isteğe bağlı)" : "Workspace ID (optional)";
        _gamingSuppressCheck.Content = tr ? "Gaming Kaynak Bastırma" : "Gaming Resource Suppression";
        _quietNotifCheck.Content = tr ? "Düşük Öncelikli Bildirimleri Filtrele" : "Filter Low-Priority Notifications";
        _trgHdr.Text = tr ? "OTOMATİK TETİKLEYİCİLER (ÖNCELİK & GÜN FİLTRESİ)" : "AUTOMATIC TRIGGERS (PRIORITY & DAY FILTER)";
        _triggerKindCombo.ToolTip = tr ? "Tetikleyici türü" : "Trigger kind";
        _triggerMatchBox.ToolTip = tr ? "Eşleşme değeri (uygulama, HH:mm-HH:mm, monitör sayısı)" : "Match value (process, HH:mm-HH:mm, monitor count)";
        _triggerPriorityCombo.ToolTip = tr ? "Öncelik (yüksek kazanır)" : "Priority (higher wins)";
        _addTrgBtn.Content = tr ? "+ Kural Ekle" : "+ Add Rule";
        _toggleTrgBtn.Content = tr ? "Etkinleştir / Devre Dışı" : "Enable / Disable";
        _deleteTrgBtn.Content = tr ? "Kuralı Sil" : "Delete Rule";

        foreach (var (day, trLbl, enLbl) in OrderedDays)
        {
            if (_dayChecks.TryGetValue(day, out var cb))
            {
                cb.Content = tr ? trLbl : enLbl;
                AutomationProperties.SetName(cb, (string)cb.Content);
            }
        }

        AutomationProperties.SetName(_profilesList, tr ? "Profil listesi" : "Profile list");
        AutomationProperties.SetName(_activateBtn, (string)_activateBtn.Content);
        AutomationProperties.SetName(_clearOverrideBtn, (string)_clearOverrideBtn.Content);
        AutomationProperties.SetName(_saveEditBtn, (string)_saveEditBtn.Content);
        AutomationProperties.SetName(_exportBtn, (string)_exportBtn.Content);
        AutomationProperties.SetName(_importBtn, (string)_importBtn.Content);
        AutomationProperties.SetName(_themeCombo, (string)_themeCombo.ToolTip);
        AutomationProperties.SetName(_layoutCombo, (string)_layoutCombo.ToolTip);
        AutomationProperties.SetName(_coreModeCombo, (string)_coreModeCombo.ToolTip);
        AutomationProperties.SetName(_perfModeCombo, (string)_perfModeCombo.ToolTip);
        AutomationProperties.SetName(_visualizerCombo, (string)_visualizerCombo.ToolTip);
        AutomationProperties.SetName(_wallpaperPresetCombo, (string)_wallpaperPresetCombo.ToolTip);
        AutomationProperties.SetName(_animStyleCombo, (string)_animStyleCombo.ToolTip);
        AutomationProperties.SetName(_workspaceBox, (string)_workspaceBox.ToolTip);
        AutomationProperties.SetName(_triggerKindCombo, (string)_triggerKindCombo.ToolTip);
        AutomationProperties.SetName(_triggerMatchBox, (string)_triggerMatchBox.ToolTip);
        AutomationProperties.SetName(_triggerPriorityCombo, (string)_triggerPriorityCombo.ToolTip);
        AutomationProperties.SetName(_addTrgBtn, (string)_addTrgBtn.Content);
        AutomationProperties.SetName(_toggleTrgBtn, (string)_toggleTrgBtn.Content);
        AutomationProperties.SetName(_deleteTrgBtn, (string)_deleteTrgBtn.Content);
        AutomationProperties.SetName(_triggersList, tr ? "Tetikleyici kuralları" : "Trigger rules");
    }

    public bool SelectAndActivateProfile(string profileId)
    {
        var match = _hub.Profiles.GetAllProfiles().FirstOrDefault(p => p.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (match is null) return false;
        _profilesList.SelectedItem = match;
        LoadSelectedProfile(match);
        return ActivateSelectedProfile();
    }

    public bool ActivateSelectedProfile()
    {
        if (_selected is null) return false;
        bool ok = _hub.Profiles.ActivateManual(_selected.Id);
        if (ok)
        {
            bool tr = LocalizationService.Instance.IsTurkish;
            string name = tr ? _selected.NameTr : _selected.NameEn;
            _statusText.Text = tr
                ? $"Aktif profil: {name} ({_selected.ThemeId} · {_selected.PerformanceMode})"
                : $"Active profile: {name} ({_selected.ThemeId} · {_selected.PerformanceMode})";
            ProfileActivatedUi?.Invoke(_selected);
        }
        return ok;
    }

    public void SaveSelectedProfileEdits()
    {
        if (_selected is null) return;
        if (_themeCombo.SelectedItem is string th) _selected.ThemeId = th;
        if (_layoutCombo.SelectedItem is string lay && !string.IsNullOrWhiteSpace(lay)) _selected.LayoutId = lay;
        if (_coreModeCombo.SelectedItem is string cm) _selected.DynamicCoreMode = cm;
        if (_perfModeCombo.SelectedItem is PerformanceMode pm) _selected.PerformanceMode = pm;
        if (_visualizerCombo.SelectedItem is string vp) _selected.VisualizerPresetId = string.IsNullOrWhiteSpace(vp) ? null : vp;
        if (_wallpaperPresetCombo.SelectedItem is string wp) _selected.WallpaperPresetId = string.IsNullOrWhiteSpace(wp) ? null : wp;
        if (_animStyleCombo.SelectedItem is string anim) _selected.AnimationStyle = string.IsNullOrWhiteSpace(anim) ? null : anim;
        _selected.WorkspaceId = string.IsNullOrWhiteSpace(_workspaceBox.Text) ? null : _workspaceBox.Text.Trim();
        _selected.EnableGamingSuppression = _gamingSuppressCheck.IsChecked == true;
        _selected.FilterLowPriorityNotifications = _quietNotifCheck.IsChecked == true;
        _hub.Profiles.SaveProfile(_selected);
        bool tr = LocalizationService.Instance.IsTurkish;
        _statusText.Text = tr ? $"Kaydedildi: {_selected.NameTr}" : $"Saved: {_selected.NameEn}";
    }

    public ProfileTriggerRule? AddTriggerFromInputs(int? priority = null, bool enabled = true, List<DayOfWeek>? daysOverride = null)
    {
        if (_selected is null || _triggerKindCombo.SelectedItem is not ProfileTriggerKind kind) return null;
        int resolvedPriority = priority ?? (_triggerPriorityCombo.SelectedItem is int p ? p : 60);
        List<DayOfWeek>? days = daysOverride ?? _dayChecks.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
        if (days.Count == 0) days = null;

        bool tr = LocalizationService.Instance.IsTurkish;
        string targetName = tr ? _selected.NameTr : _selected.NameEn;
        var rule = _hub.ProfileAutomation.AddOrUpdateRule(new ProfileTriggerRule
        {
            Name = $"{kind}: {_triggerMatchBox.Text} -> {targetName}",
            Kind = kind,
            TargetProfileId = _selected.Id,
            MatchValue = _triggerMatchBox.Text?.Trim() ?? string.Empty,
            DaysOfWeek = days,
            Priority = Math.Clamp(resolvedPriority, 1, 100),
            Enabled = enabled
        });
        RefreshTriggerList(selectRuleId: rule.Id);
        _statusText.Text = tr ? $"Tetikleyici eklendi: {rule.Name}" : $"Trigger added: {rule.Name}";
        return rule;
    }

    public bool ToggleSelectedTriggerEnabled(string? explicitRuleId = null)
    {
        var rule = ResolveSelectedTrigger(explicitRuleId);
        if (rule is null) return false;
        rule.Enabled = !rule.Enabled;
        _hub.ProfileAutomation.AddOrUpdateRule(rule);
        RefreshTriggerList(selectRuleId: rule.Id);
        bool tr = LocalizationService.Instance.IsTurkish;
        _statusText.Text = tr
            ? $"Kural {(rule.Enabled ? "etkinleştirildi" : "devre dışı bırakıldı")}: {rule.Kind}"
            : $"Rule {(rule.Enabled ? "enabled" : "disabled")}: {rule.Kind}";
        return true;
    }

    public bool DeleteSelectedTrigger(string? explicitRuleId = null)
    {
        var rule = ResolveSelectedTrigger(explicitRuleId);
        if (rule is null) return false;
        bool ok = _hub.ProfileAutomation.DeleteRule(rule.Id);
        if (ok)
        {
            RefreshTriggerList();
            bool tr = LocalizationService.Instance.IsTurkish;
            _statusText.Text = tr ? $"Tetikleyici silindi: {rule.Kind}" : $"Trigger deleted: {rule.Kind}";
        }
        return ok;
    }

    private ProfileTriggerRule? ResolveSelectedTrigger(string? explicitRuleId)
    {
        if (!string.IsNullOrWhiteSpace(explicitRuleId))
            return _hub.ProfileAutomation.GetRules().FirstOrDefault(r => r.Id.Equals(explicitRuleId, StringComparison.OrdinalIgnoreCase));
        if (_triggersList.SelectedItem is TriggerListItem item)
            return item.Rule;
        return null;
    }

    private void PromptExportSelected()
    {
        var target = _selected ?? _hub.Profiles.ActiveProfile;
        var dlg = new SaveFileDialog
        {
            Filter = "IK4RUS Profile (*.ikprofile)|*.ikprofile",
            FileName = $"{target.Id}.ikprofile",
            Title = LocalizationService.Instance.IsTurkish ? "Profili Dışa Aktar (.ikprofile)" : "Export Profile (.ikprofile)"
        };
        if (dlg.ShowDialog() == true)
            ExportSelectedToFile(dlg.FileName);
    }

    private void PromptImportProfile()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "IK4RUS Profile (*.ikprofile;*.json)|*.ikprofile;*.json",
            Title = LocalizationService.Instance.IsTurkish ? "Profil İçe Aktar (.ikprofile)" : "Import Profile (.ikprofile)"
        };
        if (dlg.ShowDialog() == true)
            ImportProfileFromFile(dlg.FileName);
    }

    public string ExportSelectedToFile(string filePath)
    {
        var target = _selected ?? _hub.Profiles.ActiveProfile;
        string json = SmartProfileAutomationEngine.ExportIkProfilePackage(target, _hub.ProfileAutomation.GetRules());
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        File.WriteAllText(filePath, json);
        bool tr = LocalizationService.Instance.IsTurkish;
        _statusText.Text = tr
            ? $"Profil dışa aktarıldı: {Path.GetFileName(filePath)}"
            : $"Profile exported: {Path.GetFileName(filePath)}";
        return json;
    }

    public (bool Success, string Message) ImportProfileFromFile(string filePath)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        if (!File.Exists(filePath)) return (false, tr ? "Dosya yok" : "File not found");
        var res = _hub.ProfileAutomation.ImportIkProfilePackage(File.ReadAllText(filePath));
        RefreshLists();
        _statusText.Text = res.Success
            ? (tr ? $"Profil içe aktarıldı: {res.Profile?.NameTr}" : $"Profile imported: {res.Profile?.NameEn}")
            : res.Message;
        return (res.Success, res.Message);
    }

    private void RefreshLists()
    {
        var themeIds = DesignSystem.Themes.ThemeManager.Instance.Repository.GetAllThemes().Select(t => t.Id).ToArray();
        _themeCombo.ItemsSource = themeIds.Length > 0 ? themeIds : DesignSystem.Themes.BuiltInThemes.All.Select(t => t.Id).ToArray();
        var layoutIds = _hub.WidgetLayout.GetAllLayouts().Select(l => l.LayoutId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _layoutCombo.ItemsSource = layoutIds.Length > 0 ? layoutIds : ["default"];
        var vizIds = new[] { "" }.Concat(_hub.VisualizerPresets.GetAllPresets().Select(v => v.Id)).ToArray();
        _visualizerCombo.ItemsSource = vizIds;
        var wpIds = new[] { "" }.Concat(_hub.WallpaperStudio.GetPresets().Select(w => w.Id)).ToArray();
        _wallpaperPresetCombo.ItemsSource = wpIds;

        var all = _hub.Profiles.GetAllProfiles();
        _profilesList.ItemsSource = all;
        var active = all.FirstOrDefault(p => p.Id.Equals(_selected?.Id ?? _hub.Profiles.ActiveProfile.Id, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault();
        if (active is not null)
        {
            _profilesList.SelectedItem = active;
            LoadSelectedProfile(active);
        }
        RefreshTriggerList();
    }

    private void RefreshTriggerList(string? selectRuleId = null)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _triggersList.Items.Clear();
        TriggerListItem? toSelect = null;
        foreach (var r in _hub.ProfileAutomation.GetRules())
        {
            string daysStr = r.DaysOfWeek is { Count: > 0 }
                ? " · " + string.Join(",", r.DaysOfWeek.Select(d => OrderedDays.First(x => x.Day == d) is var m ? (tr ? m.Tr : m.En) : d.ToString()[..3]))
                : string.Empty;
            string label = $"[{(r.Enabled ? "ON" : "OFF")}] P{r.Priority} · {r.Kind} ({r.MatchValue}){daysStr} → {r.TargetProfileId}";
            var item = new TriggerListItem(r, label);
            _triggersList.Items.Add(item);
            if (!string.IsNullOrWhiteSpace(selectRuleId) && r.Id.Equals(selectRuleId, StringComparison.OrdinalIgnoreCase))
                toSelect = item;
        }
        if (toSelect is not null)
            _triggersList.SelectedItem = toSelect;
    }

    private void LoadSelectedProfile(SmartProfileDefinition p)
    {
        _selected = p;
        _themeCombo.SelectedItem = p.ThemeId;
        _layoutCombo.SelectedItem = string.IsNullOrWhiteSpace(p.LayoutId) ? "default" : p.LayoutId;
        _coreModeCombo.SelectedItem = p.DynamicCoreMode;
        _perfModeCombo.SelectedItem = p.PerformanceMode;
        _visualizerCombo.SelectedItem = p.VisualizerPresetId ?? "";
        _wallpaperPresetCombo.SelectedItem = p.WallpaperPresetId ?? "";
        _animStyleCombo.SelectedItem = p.AnimationStyle ?? "";
        _workspaceBox.Text = p.WorkspaceId ?? string.Empty;
        _gamingSuppressCheck.IsChecked = p.EnableGamingSuppression;
        _quietNotifCheck.IsChecked = p.FilterLowPriorityNotifications;
        bool tr = LocalizationService.Instance.IsTurkish;
        _statusText.Text = tr
            ? $"Seçili: {p.NameTr} · Tema={p.ThemeId} · Düzen={p.LayoutId} · Core={p.DynamicCoreMode}"
            : $"Selected: {p.NameEn} · Theme={p.ThemeId} · Layout={p.LayoutId} · Core={p.DynamicCoreMode}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
