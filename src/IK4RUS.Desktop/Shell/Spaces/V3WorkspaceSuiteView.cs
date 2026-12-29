using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using IK4RUS.Desktop.Core.Spaces;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Core.Workspaces;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Spaces;

/// <summary>
/// Integrated WPF management control for V3.0 Desktop Layout Memory (Feature #1),
/// Desktop Spaces (Feature #10), and Workspace Memory (Feature #5).
/// Exposes independent opt-in/disable toggles, Space CRUD & rollback, Workspace Memory
/// dry-run preview with explicit per-app consent & single-use safe restore, and honest status summaries.
/// </summary>
public sealed class V3WorkspaceSuiteView : UserControl, IDisposable
{
    private readonly DesktopLayoutMemoryService _layoutMemory;
    private readonly DesktopSpacesService _spaces;
    private readonly WorkspaceMemoryService _workspaceMemory;

    private readonly CheckBox _chkLayoutMemory = new();
    private readonly CheckBox _chkSpaces = new();
    private readonly CheckBox _chkWorkspaceMemory = new();
    private readonly CheckBox _chkRequireConfirm = new();
    private readonly ComboBox _spacesCombo = new();
    private readonly Button _btnSwitchSpace = new();
    private readonly Button _btnPrevSpace = new();
    private readonly Button _btnRollbackSpace = new();
    private readonly Button _btnNewSpace = new();
    private readonly Button _btnDuplicateSpace = new();
    private readonly Button _btnDeleteSpace = new();
    private readonly Button _btnUndoLayout = new();

    // Workspace Memory (#5) preview & per-app consent controls
    private readonly TextBlock _wmHeader = new();
    private readonly ComboBox _snapshotCombo = new();
    private readonly Button _btnPreviewSnapshot = new();
    private readonly Button _btnDeleteSnapshot = new();
    private readonly StackPanel _wmPreviewItemsPanel = new();
    private readonly Dictionary<string, CheckBox> _entryApprovalChecks = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBlock _wmPreviewStatus = new();

    private readonly TextBlock _summaryText = new();

    private bool _loading;
    private bool _disposed;

    public event Action? SettingsChanged;
    public event Action<string>? SwitchSpaceRequested;
    public event Action? PreviousSpaceRequested;
    public event Action? RollbackSpaceRequested;
    public event Action<string>? NotificationRequested;

    public string SummaryText => _summaryText.Text;
    public string WorkspacePreviewStatusText => _wmPreviewStatus.Text;

    public V3WorkspaceSuiteView(
        DesktopLayoutMemoryService layoutMemory,
        DesktopSpacesService spaces,
        WorkspaceMemoryService workspaceMemory)
    {
        _layoutMemory = layoutMemory;
        _spaces = spaces;
        _workspaceMemory = workspaceMemory;

        BuildLayout();
        Refresh();
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    public void Refresh()
    {
        if (_disposed) return;
        _loading = true;
        try
        {
            ApplyLocalization();
            _chkLayoutMemory.IsChecked = _layoutMemory.IsEnabled;
            _chkSpaces.IsChecked = _spaces.IsEnabled;
            _chkWorkspaceMemory.IsChecked = _workspaceMemory.IsEnabled;
            _chkRequireConfirm.IsChecked = _workspaceMemory.RequireExplicitConfirmation;
            _chkRequireConfirm.IsEnabled = _workspaceMemory.IsEnabled;

            var allSpaces = _spaces.GetSpaces();
            _spacesCombo.DisplayMemberPath = nameof(DesktopSpaceDefinition.Name);
            _spacesCombo.ItemsSource = allSpaces;
            var selectedSpace = allSpaces.FirstOrDefault(s =>
                s.Id.Equals(_spaces.ActiveSpaceId, StringComparison.OrdinalIgnoreCase)) ?? allSpaces.FirstOrDefault();
            _spacesCombo.SelectedItem = selectedSpace;

            bool spacesOn = _spaces.IsEnabled;
            _spacesCombo.IsEnabled = spacesOn;
            _btnSwitchSpace.IsEnabled = spacesOn;
            _btnPrevSpace.IsEnabled = spacesOn && !string.IsNullOrEmpty(_spaces.PreviousSpaceId);
            _btnRollbackSpace.IsEnabled = spacesOn && _spaces.CanRollbackLastSwitch;
            _btnNewSpace.IsEnabled = spacesOn;
            _btnDuplicateSpace.IsEnabled = spacesOn && selectedSpace is not null;
            _btnDeleteSpace.IsEnabled = spacesOn && selectedSpace is { IsDefault: false };
            _btnUndoLayout.IsEnabled = _layoutMemory.IsEnabled && _layoutMemory.UndoDepth > 0;

            // Workspace Memory snapshots list
            var snaps = _workspaceMemory.GetSnapshots();
            string? prevSelectedSnapId = (_snapshotCombo.SelectedItem as WorkspaceMemorySnapshot)?.Id;
            _snapshotCombo.DisplayMemberPath = nameof(WorkspaceMemorySnapshot.Name);
            _snapshotCombo.ItemsSource = snaps;
            _snapshotCombo.SelectedItem = snaps.FirstOrDefault(s => s.Id.Equals(prevSelectedSnapId, StringComparison.OrdinalIgnoreCase))
                                       ?? snaps.FirstOrDefault();

            bool wmOn = _workspaceMemory.IsEnabled;
            _snapshotCombo.IsEnabled = wmOn && snaps.Count > 0;
            _btnPreviewSnapshot.IsEnabled = wmOn && snaps.Count > 0;
            _btnDeleteSnapshot.IsEnabled = wmOn && snaps.Count > 0;

            bool tr = LocalizationService.Instance.IsTurkish;
            int totalQuick = _layoutMemory.GetQuickSlotCount(1) + _layoutMemory.GetQuickSlotCount(2) + _layoutMemory.GetQuickSlotCount(3);
            int namedCount = _layoutMemory.GetNamedLayouts().Count;
            int snapCount = snaps.Count;

            _summaryText.Text = tr
                ? $"Düzen Hafızası: {totalQuick} hızlı slot penceresi · {namedCount} kayıtlı düzen · Geri Al: {_layoutMemory.UndoDepth} | " +
                  $"Alanlar: {allSpaces.Count} (Aktif: {_spaces.GetActiveSpace().Name}) | " +
                  $"Çalışma Alanı Hafızası: {snapCount} anlık görüntü (açık onay zorunlu)"
                : $"Layout Memory: {totalQuick} quick-slot windows · {namedCount} named layouts · Undo: {_layoutMemory.UndoDepth} | " +
                  $"Spaces: {allSpaces.Count} (Active: {_spaces.GetActiveSpace().Name}) | " +
                  $"Workspace Memory: {snapCount} snapshots (explicit confirm required)";
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>
    /// Populates the in-app dry-run restore preview list with per-app consent checkboxes.
    /// Zero apps are launched during preview.
    /// </summary>
    public WorkspaceMemoryRestorePreview? RefreshWorkspaceMemoryPreview(IEnumerable<LayoutWindowEntry>? liveWindowsOverride = null)
    {
        _wmPreviewItemsPanel.Children.Clear();
        _entryApprovalChecks.Clear();
        bool tr = LocalizationService.Instance.IsTurkish;

        if (!_workspaceMemory.IsEnabled)
        {
            _wmPreviewStatus.Text = tr ? "Çalışma Alanı Hafızası kapalı." : "Workspace Memory is disabled.";
            return null;
        }

        if (_snapshotCombo.SelectedItem is not WorkspaceMemorySnapshot snap)
        {
            _wmPreviewStatus.Text = tr ? "Önizlenecek oturum anlık görüntüsü yok." : "No workspace snapshot available to preview.";
            return null;
        }

        var preview = _workspaceMemory.PreviewRestore(snap.Id, liveWindowsOverride ?? []);
        foreach (var item in preview.Items)
        {
            var cb = new CheckBox
            {
                IsChecked = item.IsAllowed && item.Entry.EnabledForRestore,
                IsEnabled = item.IsAllowed,
                Margin = new Thickness(0, 2, 0, 2),
                Content = $"{item.Entry.DisplayName} [{item.Reason}]"
            };
            cb.SetResourceReference(Control.ForegroundProperty, item.IsAllowed ? "PrimaryTextBrush" : "SecondaryTextBrush");
            string entryId = item.Entry.Id;
            cb.Checked += (_, _) => _workspaceMemory.SetEntryEnabled(snap.Id, entryId, true);
            cb.Unchecked += (_, _) => _workspaceMemory.SetEntryEnabled(snap.Id, entryId, false);
            _entryApprovalChecks[entryId] = cb;
            _wmPreviewItemsPanel.Children.Add(cb);
        }

        _wmPreviewStatus.Text = tr
            ? $"Önizleme ({snap.Name}): {preview.ReusableCount} mevcut pencere · {preview.LaunchableCount} güvenli başlatılabilir · {preview.BlockedCount} engelli (tek kullanımlık onay gerektirir)."
            : $"Preview ({snap.Name}): {preview.ReusableCount} reusable · {preview.LaunchableCount} safe-launchable · {preview.BlockedCount} blocked (one-time explicit consent required).";

        return preview;
    }

    public IReadOnlyList<string> GetApprovedPreviewEntryIds() =>
        _entryApprovalChecks.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();

    private void BuildLayout()
    {
        var root = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };

        _chkLayoutMemory.Margin = new Thickness(0, 0, 0, 6);
        _chkLayoutMemory.Checked += (_, _) => OnTogglesChanged();
        _chkLayoutMemory.Unchecked += (_, _) => OnTogglesChanged();
        root.Children.Add(_chkLayoutMemory);

        _chkSpaces.Margin = new Thickness(0, 0, 0, 6);
        _chkSpaces.Checked += (_, _) => OnTogglesChanged();
        _chkSpaces.Unchecked += (_, _) => OnTogglesChanged();
        root.Children.Add(_chkSpaces);

        _chkWorkspaceMemory.Margin = new Thickness(0, 0, 0, 4);
        _chkWorkspaceMemory.Checked += (_, _) => OnTogglesChanged();
        _chkWorkspaceMemory.Unchecked += (_, _) => OnTogglesChanged();
        root.Children.Add(_chkWorkspaceMemory);

        _chkRequireConfirm.Margin = new Thickness(18, 0, 0, 10);
        _chkRequireConfirm.Checked += (_, _) => OnTogglesChanged();
        _chkRequireConfirm.Unchecked += (_, _) => OnTogglesChanged();
        root.Children.Add(_chkRequireConfirm);

        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _spacesCombo.Width = 156;
        _spacesCombo.Margin = new Thickness(0, 0, 8, 4);
        _spacesCombo.SelectionChanged += (_, _) =>
        {
            if (!_loading && _spacesCombo.SelectedItem is DesktopSpaceDefinition sel)
            {
                _btnDeleteSpace.IsEnabled = _spaces.IsEnabled && !sel.IsDefault;
                _btnDuplicateSpace.IsEnabled = _spaces.IsEnabled;
            }
        };
        row.Children.Add(_spacesCombo);

        _btnSwitchSpace.Padding = new Thickness(9, 4, 9, 4);
        _btnSwitchSpace.Margin = new Thickness(0, 0, 6, 4);
        _btnSwitchSpace.Click += (_, _) =>
        {
            if (_spacesCombo.SelectedItem is DesktopSpaceDefinition sp)
                SwitchSpaceRequested?.Invoke(sp.Id);
        };
        row.Children.Add(_btnSwitchSpace);

        _btnPrevSpace.Padding = new Thickness(9, 4, 9, 4);
        _btnPrevSpace.Margin = new Thickness(0, 0, 6, 4);
        _btnPrevSpace.Click += (_, _) => PreviousSpaceRequested?.Invoke();
        row.Children.Add(_btnPrevSpace);

        _btnRollbackSpace.Padding = new Thickness(9, 4, 9, 4);
        _btnRollbackSpace.Margin = new Thickness(0, 0, 6, 4);
        _btnRollbackSpace.Click += (_, _) => RollbackSpaceRequested?.Invoke();
        row.Children.Add(_btnRollbackSpace);

        _btnNewSpace.Padding = new Thickness(9, 4, 9, 4);
        _btnNewSpace.Margin = new Thickness(0, 0, 6, 4);
        _btnNewSpace.Click += (_, _) =>
        {
            bool tr = LocalizationService.Instance.IsTurkish;
            var created = _spaces.CreateSpace(tr ? $"Alan {_spaces.GetSpaces().Count + 1}" : $"Space {_spaces.GetSpaces().Count + 1}");
            Refresh();
            NotificationRequested?.Invoke(tr ? $"Yeni alan oluşturuldu: {created.Name}" : $"Created space: {created.Name}");
        };
        row.Children.Add(_btnNewSpace);

        _btnDuplicateSpace.Padding = new Thickness(9, 4, 9, 4);
        _btnDuplicateSpace.Margin = new Thickness(0, 0, 6, 4);
        _btnDuplicateSpace.Click += (_, _) =>
        {
            if (_spacesCombo.SelectedItem is DesktopSpaceDefinition sp)
            {
                var dup = _spaces.DuplicateSpace(sp.Id);
                if (dup is not null)
                {
                    Refresh();
                    bool tr = LocalizationService.Instance.IsTurkish;
                    NotificationRequested?.Invoke(tr ? $"Alan kopyalandı: {dup.Name}" : $"Duplicated space: {dup.Name}");
                }
            }
        };
        row.Children.Add(_btnDuplicateSpace);

        _btnDeleteSpace.Padding = new Thickness(9, 4, 9, 4);
        _btnDeleteSpace.Margin = new Thickness(0, 0, 6, 4);
        _btnDeleteSpace.Click += (_, _) =>
        {
            if (_spacesCombo.SelectedItem is DesktopSpaceDefinition sp && _spaces.DeleteSpace(sp.Id))
            {
                Refresh();
                bool tr = LocalizationService.Instance.IsTurkish;
                NotificationRequested?.Invoke(tr ? $"Alan silindi: {sp.Name}" : $"Deleted space: {sp.Name}");
            }
        };
        row.Children.Add(_btnDeleteSpace);

        _btnUndoLayout.Padding = new Thickness(9, 4, 9, 4);
        _btnUndoLayout.Margin = new Thickness(0, 0, 0, 4);
        _btnUndoLayout.Click += (_, _) =>
        {
            var res = _layoutMemory.UndoLastRestore();
            Refresh();
            bool tr = LocalizationService.Instance.IsTurkish;
            NotificationRequested?.Invoke(tr
                ? $"Düzen geri alındı · {res.AppliedCount}/{res.PlannedCount}"
                : $"Layout undo · {res.AppliedCount}/{res.PlannedCount}");
        };
        row.Children.Add(_btnUndoLayout);
        root.Children.Add(row);

        // Workspace Memory (#5) Dry-Run Preview & Per-App Approval Panel
        _wmHeader.FontSize = 10;
        _wmHeader.Margin = new Thickness(0, 4, 0, 4);
        _wmHeader.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _wmHeader.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_wmHeader);

        var wmRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _snapshotCombo.Width = 176;
        _snapshotCombo.Margin = new Thickness(0, 0, 6, 4);
        wmRow.Children.Add(_snapshotCombo);

        _btnPreviewSnapshot.Padding = new Thickness(9, 3, 9, 3);
        _btnPreviewSnapshot.Margin = new Thickness(0, 0, 6, 4);
        _btnPreviewSnapshot.Click += (_, _) => RefreshWorkspaceMemoryPreview();
        wmRow.Children.Add(_btnPreviewSnapshot);

        _btnDeleteSnapshot.Padding = new Thickness(9, 3, 9, 3);
        _btnDeleteSnapshot.Margin = new Thickness(0, 0, 0, 4);
        _btnDeleteSnapshot.Click += (_, _) =>
        {
            if (_snapshotCombo.SelectedItem is WorkspaceMemorySnapshot snap && _workspaceMemory.DeleteSnapshot(snap.Id))
            {
                _wmPreviewItemsPanel.Children.Clear();
                _entryApprovalChecks.Clear();
                Refresh();
            }
        };
        wmRow.Children.Add(_btnDeleteSnapshot);
        root.Children.Add(wmRow);

        _wmPreviewItemsPanel.Margin = new Thickness(4, 2, 0, 4);
        root.Children.Add(_wmPreviewItemsPanel);

        _wmPreviewStatus.FontSize = 10.5;
        _wmPreviewStatus.TextWrapping = TextWrapping.Wrap;
        _wmPreviewStatus.Margin = new Thickness(0, 0, 0, 6);
        _wmPreviewStatus.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        root.Children.Add(_wmPreviewStatus);

        _summaryText.FontSize = 11;
        _summaryText.TextWrapping = TextWrapping.Wrap;
        _summaryText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        root.Children.Add(_summaryText);

        Content = root;
    }

    private void OnTogglesChanged()
    {
        if (_loading) return;
        _layoutMemory.SetEnabled(_chkLayoutMemory.IsChecked == true);
        _spaces.SetEnabled(_chkSpaces.IsChecked == true);
        _workspaceMemory.Configure(
            enabled: _chkWorkspaceMemory.IsChecked == true,
            requireExplicitConfirmation: _chkRequireConfirm.IsChecked != false,
            autoPromptOnStartup: _workspaceMemory.AutoPromptOnStartup);
        Refresh();
        SettingsChanged?.Invoke();
    }

    private void OnLanguageChanged()
    {
        if (!_disposed && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(Refresh);
    }

    private void ApplyLocalization()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _chkLayoutMemory.Content = tr ? "Masaüstü Düzen Hafızası Etkin (İsteğe Bağlı)" : "Enable Desktop Layout Memory (Opt-in)";
        _chkSpaces.Content = tr ? "Masaüstü Alanları (Desktop Spaces) Etkin (İsteğe Bağlı)" : "Enable Desktop Spaces (Opt-in)";
        _chkWorkspaceMemory.Content = tr ? "Çalışma Alanı Hafızası Etkin (İsteğe Bağlı)" : "Enable Workspace Memory (Opt-in)";
        _chkRequireConfirm.Content = tr ? "Uygulama başlatmadan önce tek kullanımlık ve uygulama bazlı onay iste" : "Require one-time & per-app explicit consent before launching apps";
        _btnSwitchSpace.Content = tr ? "Alana Geç" : "Switch Space";
        _btnPrevSpace.Content = tr ? "Önceki Alan" : "Previous Space";
        _btnRollbackSpace.Content = tr ? "Geçişi Geri Al" : "Rollback Switch";
        _btnNewSpace.Content = tr ? "+ Yeni Alan" : "+ New Space";
        _btnDuplicateSpace.Content = tr ? "Kopyala" : "Duplicate";
        _btnDeleteSpace.Content = tr ? "Sil" : "Delete";
        _btnUndoLayout.Content = tr ? "Son Düzeni Geri Al" : "Undo Layout";

        _wmHeader.Text = tr
            ? "ÇALIŞMA ALANI HAFIZASI · ÖNİZLEME & UYGULAMA BAZLI ONAY"
            : "WORKSPACE MEMORY · DRY-RUN PREVIEW & PER-APP CONSENT";
        _btnPreviewSnapshot.Content = tr ? "Geri Yüklemeyi Önizle" : "Preview Restore";
        _btnDeleteSnapshot.Content = tr ? "Anlık Görüntüyü Sil" : "Delete Snapshot";

        AutomationProperties.SetName(_btnRollbackSpace, (string)_btnRollbackSpace.Content);
        AutomationProperties.SetName(_btnPreviewSnapshot, (string)_btnPreviewSnapshot.Content);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
