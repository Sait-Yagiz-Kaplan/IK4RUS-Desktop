using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IK4RUS.Desktop.Core.SmartFolders;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.SmartFolders;

/// <summary>
/// Genuine interactive Settings Studio UI for V3.0 Smart Folders (Feature #11).
/// - Strict opt-in OFF default; zero private folders added or scanned until user explicitly chooses one.
/// - Rule editor (Add / Toggle / Delete rules with Extensions, NameContains, TargetSubfolder, Priority).
/// - Two-step Dry-Run Preview (concrete Source -> Destination plan) -> Explicit Approval &amp; Commit -> Conflict-Aware Undo.
/// - Full TR/EN localization, theme DynamicResources, and keyboard/AutomationProperties accessibility.
/// </summary>
public sealed class SmartFoldersStudioView : UserControl, IDisposable
{
    private readonly SmartFoldersService _service;

    private readonly TextBlock _headerText = new();
    private readonly CheckBox _chkEnable = new();
    private readonly CheckBox _chkWatch = new();
    private readonly ComboBox _collisionCombo = new();

    // Authorized folder management
    private readonly TextBox _rootPathBox = new();
    private readonly Button _btnAddRoot = new();
    private readonly Button _btnRemoveRoot = new();
    private readonly ComboBox _rootsCombo = new();

    // Rule editor
    private readonly ListBox _rulesList = new();
    private readonly TextBox _ruleNameBox = new();
    private readonly TextBox _ruleExtBox = new();
    private readonly TextBox _ruleContainsBox = new();
    private readonly TextBox _ruleSubfolderBox = new();
    private readonly Button _btnAddRule = new();
    private readonly Button _btnDeleteRule = new();

    // Plan / Commit / Undo controls
    private readonly Button _btnPreview = new();
    private readonly Button _btnCommit = new();
    private readonly Button _btnUndo = new();
    private readonly ListBox _previewList = new();
    private readonly TextBlock _statusText = new();

    private SmartFolderPlan? _currentPlan;
    private bool _loading;
    private bool _disposed;

    public event Action? ConfigUpdated;
    public event Action<string>? NotificationRequested;

    public string StatusSummary => _statusText.Text;
    public int PreviewItemCount => _previewList.Items.Count;
    public SmartFolderPlan? CurrentPlan => _currentPlan;

    public SmartFoldersStudioView(SmartFoldersService service)
    {
        _service = service;
        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "FontSizeBody");

        BuildLayout();
        _service.ConfigChanged += OnServiceChanged;
        _service.JournalChanged += OnServiceChanged;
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

        var topFlags = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _chkEnable.Margin = new Thickness(0, 0, 12, 4);
        _chkEnable.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkEnable.Checked += (_, _) => ApplyFlagsToService();
        _chkEnable.Unchecked += (_, _) => ApplyFlagsToService();

        _chkWatch.Margin = new Thickness(0, 0, 12, 4);
        _chkWatch.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        _chkWatch.Checked += (_, _) => ApplyFlagsToService();
        _chkWatch.Unchecked += (_, _) => ApplyFlagsToService();

        _collisionCombo.Width = 175;
        _collisionCombo.SelectionChanged += (_, _) => ApplyFlagsToService();

        topFlags.Children.Add(_chkEnable);
        topFlags.Children.Add(_chkWatch);
        topFlags.Children.Add(_collisionCombo);
        root.Children.Add(topFlags);

        // Authorized roots row (empty by default)
        var rootRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _rootsCombo.Width = 210;
        _rootsCombo.Margin = new Thickness(0, 0, 6, 4);

        _rootPathBox.Width = 190;
        _rootPathBox.Margin = new Thickness(0, 0, 6, 4);

        _btnAddRoot.Padding = new Thickness(9, 4, 9, 4);
        _btnAddRoot.Margin = new Thickness(0, 0, 6, 4);
        _btnAddRoot.Click += (_, _) => AddRootFromBox();

        _btnRemoveRoot.Padding = new Thickness(9, 4, 9, 4);
        _btnRemoveRoot.Margin = new Thickness(0, 0, 0, 4);
        _btnRemoveRoot.Click += (_, _) => RemoveSelectedRoot();

        rootRow.Children.Add(_rootsCombo);
        rootRow.Children.Add(_rootPathBox);
        rootRow.Children.Add(_btnAddRoot);
        rootRow.Children.Add(_btnRemoveRoot);
        root.Children.Add(rootRow);

        // Rule list & inline rule editor
        _rulesList.Height = 96;
        _rulesList.Margin = new Thickness(0, 0, 0, 6);
        root.Children.Add(_rulesList);

        var ruleEditRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _ruleNameBox.Width = 104;
        _ruleNameBox.Margin = new Thickness(0, 0, 6, 4);
        _ruleExtBox.Width = 112;
        _ruleExtBox.Margin = new Thickness(0, 0, 6, 4);
        _ruleContainsBox.Width = 96;
        _ruleContainsBox.Margin = new Thickness(0, 0, 6, 4);
        _ruleSubfolderBox.Width = 104;
        _ruleSubfolderBox.Margin = new Thickness(0, 0, 6, 4);

        _btnAddRule.Padding = new Thickness(9, 4, 9, 4);
        _btnAddRule.Margin = new Thickness(0, 0, 6, 4);
        _btnAddRule.Click += (_, _) => AddRuleFromInputs();

        _btnDeleteRule.Padding = new Thickness(9, 4, 9, 4);
        _btnDeleteRule.Margin = new Thickness(0, 0, 0, 4);
        _btnDeleteRule.Click += (_, _) => DeleteSelectedRule();

        ruleEditRow.Children.Add(_ruleNameBox);
        ruleEditRow.Children.Add(_ruleExtBox);
        ruleEditRow.Children.Add(_ruleContainsBox);
        ruleEditRow.Children.Add(_ruleSubfolderBox);
        ruleEditRow.Children.Add(_btnAddRule);
        ruleEditRow.Children.Add(_btnDeleteRule);
        root.Children.Add(ruleEditRow);

        // Preview / Approve & Commit / Undo bar
        var actionRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        _btnPreview.Padding = new Thickness(10, 4, 10, 4);
        _btnPreview.Margin = new Thickness(0, 0, 6, 4);
        _btnPreview.Click += async (_, _) => await RunPreviewAsync();

        _btnCommit.Padding = new Thickness(10, 4, 10, 4);
        _btnCommit.Margin = new Thickness(0, 0, 6, 4);
        _btnCommit.Click += async (_, _) => await RunApproveAndCommitAsync();

        _btnUndo.Padding = new Thickness(10, 4, 10, 4);
        _btnUndo.Margin = new Thickness(0, 0, 0, 4);
        _btnUndo.Click += async (_, _) => await RunUndoLastBatchAsync();

        actionRow.Children.Add(_btnPreview);
        actionRow.Children.Add(_btnCommit);
        actionRow.Children.Add(_btnUndo);
        root.Children.Add(actionRow);

        // Concrete Source -> Destination preview list
        _previewList.Height = 110;
        _previewList.Margin = new Thickness(0, 0, 0, 6);
        _previewList.SetResourceReference(Control.FontFamilyProperty, "FontMono");
        _previewList.FontSize = 10.5;
        root.Children.Add(_previewList);

        _statusText.FontSize = 11;
        _statusText.TextWrapping = TextWrapping.Wrap;
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_statusText);

        Shell.DesktopCanvas.WidgetUiFactory.ApplyStudioControlStyles(root, primaryAccentButton: _btnCommit);
        Content = root;
    }

    public async Task<SmartFolderPlan?> RunPreviewAsync(string? overrideRoot = null)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        string? root = overrideRoot ?? await Dispatcher.InvokeAsync(() => _rootsCombo.SelectedItem as string);
        if (string.IsNullOrWhiteSpace(root))
        {
            await Dispatcher.InvokeAsync(() =>
                _statusText.Text = tr ? "Önizleme için önce yetkili bir klasör seçin." : "Select an explicitly authorized folder before previewing.");
            return null;
        }

        var plan = await _service.BuildPreviewPlanAsync(root).ConfigureAwait(false);
        await Dispatcher.InvokeAsync(() =>
        {
            _currentPlan = plan;
            RenderPlan(plan);
        });
        return plan;
    }

    public async Task<SmartFolderCommitResult?> RunApproveAndCommitAsync()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var plan = _currentPlan;
        if (plan is null || plan.ReadyCount == 0)
        {
            await Dispatcher.InvokeAsync(() =>
                _statusText.Text = tr ? "Onaylanacak hazır taşıma planı yok. Önce Önizle çalıştırın." : "No ready moves to approve. Run Preview first.");
            return null;
        }

        var token = _service.IssueApprovalToken(plan);
        var res = await _service.ExecuteApprovedPlanAsync(plan, token).ConfigureAwait(false);
        await Dispatcher.InvokeAsync(() =>
        {
            _currentPlan = null;
            _previewList.Items.Clear();
            foreach (var o in res.Outcomes)
                _previewList.Items.Add($"[{o.Status}] {Path.GetFileName(o.SourcePath)} -> {o.DestinationPath} ({o.Reason})");

            _statusText.Text = tr
                ? $"Taşıma tamamlandı: {res.MovedCount} taşındı · {res.FailedOrRefusedCount} reddedildi/hata · {res.SkippedCount} atlandı (Silme yapılmaz)."
                : $"Commit finished: {res.MovedCount} moved · {res.FailedOrRefusedCount} refused/failed · {res.SkippedCount} skipped (Zero deletion).";
            NotificationRequested?.Invoke(_statusText.Text);
            Refresh();
        });
        return res;
    }

    public async Task<SmartFolderUndoResult> RunUndoLastBatchAsync()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var res = await _service.UndoBatchAsync().ConfigureAwait(false);
        await Dispatcher.InvokeAsync(() =>
        {
            _previewList.Items.Clear();
            foreach (var o in res.Outcomes)
                _previewList.Items.Add($"[{o.Status}] {Path.GetFileName(o.MovedDestinationPath)} -> {o.OriginalSourcePath} ({o.Reason})");

            _statusText.Text = !res.FoundBatch
                ? (tr ? "Geri alınacak kayıtlı işlem bulunamadı." : "No undoable Smart Folders batch in journal.")
                : (tr
                    ? $"Geri alma: {res.UndoneCount} geri alındı · {res.ConflictOrFailedCount} çakışma/reddedildi."
                    : $"Undo: {res.UndoneCount} restored · {res.ConflictOrFailedCount} conflict/refused.");
            NotificationRequested?.Invoke(_statusText.Text);
            Refresh();
        });
        return res;
    }

    public void Refresh()
    {
        if (_disposed) return;
        _loading = true;
        try
        {
            var cfg = _service.GetConfig();
            var batches = _service.GetJournalBatches();
            bool tr = LocalizationService.Instance.IsTurkish;

            _headerText.Text = tr
                ? "V3.0 AKILLI KLASÖRLER (SMART FOLDERS) · ÖNİZLEMELİ, ONAYLI VE GERİ ALINABİLİR DÜZENLEME (SİLME YOK)"
                : "V3.0 SMART FOLDERS · PREVIEW-FIRST, EXPLICIT APPROVAL & CONFLICT-AWARE UNDO (NEVER DELETES)";

            _chkEnable.Content = tr ? "Akıllı Klasörler Etkin (Varsayılan kapalı)" : "Enable Smart Folders (Default OFF)";
            _chkEnable.IsChecked = cfg.Enabled;

            _chkWatch.Content = tr ? "Seçili klasörü izle (yalnızca önizleme)" : "Watch chosen folder (preview-only)";
            _chkWatch.IsChecked = cfg.EnableEventWatching;

            string[] collisionOpts = tr
                ? ["Çakışmada Atla (Güvenli)", "Sayı Ekiyle Yeniden Adlandır"]
                : ["Skip on Collision (Safe)", "Auto-Rename Suffix (No Overwrite)"];
            _collisionCombo.ItemsSource = collisionOpts;
            _collisionCombo.SelectedIndex = cfg.CollisionPolicy == SmartFolderCollisionPolicy.AutoRenameSuffix ? 1 : 0;

            string? prevRoot = _rootsCombo.SelectedItem as string;
            _rootsCombo.ItemsSource = cfg.AuthorizedRoots;
            _rootsCombo.SelectedItem = cfg.AuthorizedRoots.FirstOrDefault(r => r.Equals(prevRoot, StringComparison.OrdinalIgnoreCase))
                                      ?? cfg.AuthorizedRoots.FirstOrDefault();

            _rootPathBox.ToolTip = tr ? "Yetkili klasör yolu ekleyin" : "Enter authorized folder path";
            _btnAddRoot.Content = tr ? "Klasör Ekle" : "Add Folder";
            _btnRemoveRoot.Content = tr ? "Kaldır" : "Remove";

            _rulesList.Items.Clear();
            foreach (var r in cfg.Rules.OrderBy(x => x.Priority))
            {
                string exts = r.Extensions.Count > 0 ? string.Join(",", r.Extensions) : "*";
                _rulesList.Items.Add(new ListBoxItem
                {
                    Tag = r.Id,
                    Content = $"[P{r.Priority}] {(r.Enabled ? "●" : "○")} {r.Name} ({exts}) -> {r.TargetSubfolder}"
                });
            }

            _ruleNameBox.ToolTip = tr ? "Kural adı (örn. Faturalar)" : "Rule name (e.g. Invoices)";
            _ruleExtBox.ToolTip = tr ? "Uzantılar (örn. .pdf,.png)" : "Extensions (e.g. .pdf,.png)";
            _ruleContainsBox.ToolTip = tr ? "Ad içerir (isteğe bağlı)" : "Name contains (optional)";
            _ruleSubfolderBox.ToolTip = tr ? "Hedef alt klasör (örn. Faturalar)" : "Target subfolder (e.g. Invoices)";
            _btnAddRule.Content = tr ? "Kural Ekle" : "Add Rule";
            _btnDeleteRule.Content = tr ? "Kural Sil" : "Delete Rule";

            _btnPreview.Content = tr ? "Planı Önizle" : "Preview Plan";
            _btnCommit.Content = tr ? "Onayla ve Taşı" : "Approve & Move";
            _btnUndo.Content = tr ? "Son İşlemi Geri Al" : "Undo Last Batch";

            bool on = cfg.Enabled;
            _chkWatch.IsEnabled = on;
            _collisionCombo.IsEnabled = on;
            _rootsCombo.IsEnabled = on;
            _rootPathBox.IsEnabled = on;
            _btnAddRoot.IsEnabled = on;
            _btnRemoveRoot.IsEnabled = on && _rootsCombo.SelectedItem is not null;
            _btnAddRule.IsEnabled = on;
            _btnDeleteRule.IsEnabled = on;
            _btnPreview.IsEnabled = on && cfg.AuthorizedRoots.Count > 0;
            _btnCommit.IsEnabled = on && _currentPlan is { ReadyCount: > 0 };
            _btnUndo.IsEnabled = batches.Any(b => b.HasPendingUndoEntries);

            if (string.IsNullOrWhiteSpace(_statusText.Text) || _currentPlan is null)
            {
                int undoable = batches.Count(b => b.HasPendingUndoEntries);
                _statusText.Text = tr
                    ? $"Durum: {(on ? "Hazır (Önizleme varsayılan)" : "Devre dışı")} · Yetkili klasör: {cfg.AuthorizedRoots.Count} · Kural: {cfg.Rules.Count} · Geri alınabilir kayıt: {undoable} · Özel klasörler otomatik taranmaz, silme yapılmaz."
                    : $"Status: {(on ? "Ready (Preview-only default)" : "Disabled")} · Authorized folders: {cfg.AuthorizedRoots.Count} · Rules: {cfg.Rules.Count} · Undoable batches: {undoable} · Private folders are never scanned automatically; never deletes.";
            }

            AutomationProperties.SetName(_chkEnable, (string)_chkEnable.Content);
            AutomationProperties.SetName(_btnPreview, (string)_btnPreview.Content);
            AutomationProperties.SetName(_btnCommit, (string)_btnCommit.Content);
            AutomationProperties.SetName(_btnUndo, (string)_btnUndo.Content);
        }
        finally
        {
            _loading = false;
        }
    }

    private void RenderPlan(SmartFolderPlan plan)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _previewList.Items.Clear();
        foreach (var item in plan.Items)
        {
            string dst = string.IsNullOrWhiteSpace(item.DestinationPath) ? "(skip)" : Path.GetRelativePath(plan.RootDirectory, item.DestinationPath);
            _previewList.Items.Add($"[{item.Status}] {item.FileName} -> {dst} ({item.Reason})");
        }
        _statusText.Text = tr
            ? $"Önizleme hazır: {plan.ReadyCount} taşınacak · {plan.BlockedCount} güvenlik engeli · {plan.SkippedCount} atlandı. Taşımak için 'Onayla ve Taşı' tıklayın."
            : $"Preview ready: {plan.ReadyCount} ready to move · {plan.BlockedCount} security blocked · {plan.SkippedCount} skipped. Click 'Approve & Move' to commit.";
        _btnCommit.IsEnabled = _service.IsEnabled && plan.ReadyCount > 0;
    }

    private void ApplyFlagsToService()
    {
        if (_loading || _disposed) return;
        var cfg = _service.GetConfig();
        cfg.Enabled = _chkEnable.IsChecked == true;
        cfg.EnableEventWatching = _chkWatch.IsChecked == true;
        cfg.CollisionPolicy = _collisionCombo.SelectedIndex == 1
            ? SmartFolderCollisionPolicy.AutoRenameSuffix
            : SmartFolderCollisionPolicy.SkipOnCollision;
        _service.UpdateConfig(cfg);
        ConfigUpdated?.Invoke();
        Refresh();
    }

    private void AddRootFromBox()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var (ok, reason) = _service.AddAuthorizedRoot(_rootPathBox.Text);
        if (ok)
        {
            _rootPathBox.Text = string.Empty;
            ConfigUpdated?.Invoke();
            Refresh();
        }
        else
        {
            _statusText.Text = tr ? $"Klasör reddedildi: {reason}" : $"Folder rejected: {reason}";
        }
    }

    private void RemoveSelectedRoot()
    {
        if (_rootsCombo.SelectedItem is string root && _service.RemoveAuthorizedRoot(root))
        {
            _currentPlan = null;
            _previewList.Items.Clear();
            ConfigUpdated?.Invoke();
            Refresh();
        }
    }

    private void AddRuleFromInputs()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var exts = (_ruleExtBox.Text ?? string.Empty)
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
            .ToList();
        var rule = new SmartFolderRule
        {
            Name = string.IsNullOrWhiteSpace(_ruleNameBox.Text) ? "Custom" : _ruleNameBox.Text.Trim(),
            Extensions = exts,
            NameContains = _ruleContainsBox.Text?.Trim() ?? string.Empty,
            TargetSubfolder = _ruleSubfolderBox.Text?.Trim() ?? string.Empty,
            Priority = 60,
            Enabled = true
        };
        var (ok, reason) = _service.UpsertRule(rule);
        if (ok)
        {
            _ruleNameBox.Text = string.Empty;
            _ruleExtBox.Text = string.Empty;
            _ruleContainsBox.Text = string.Empty;
            _ruleSubfolderBox.Text = string.Empty;
            ConfigUpdated?.Invoke();
            Refresh();
        }
        else
        {
            _statusText.Text = tr ? $"Kural reddedildi: {reason}" : $"Rule rejected: {reason}";
        }
    }

    private void DeleteSelectedRule()
    {
        if (_rulesList.SelectedItem is ListBoxItem lbi && lbi.Tag is string id)
        {
            _service.DeleteRule(id);
            ConfigUpdated?.Invoke();
            Refresh();
        }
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
        _service.JournalChanged -= OnServiceChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
