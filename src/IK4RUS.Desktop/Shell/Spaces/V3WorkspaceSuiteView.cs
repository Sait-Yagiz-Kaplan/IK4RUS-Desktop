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
    private readonly IWindowLayoutBackend? _layoutBackend;
    private readonly Func<IReadOnlyList<LayoutMonitorInfo>>? _monitorProvider;
    private readonly Func<int, CancellationToken, Task>? _retryDelayAsync;
    private readonly WorkspaceRestoreSessionOptions _restoreOptions;

    private readonly CheckBox _chkLayoutMemory = new();
    private readonly CheckBox _chkSpaces = new();
    private readonly CheckBox _chkWorkspaceMemory = new();
    private readonly CheckBox _chkRequireConfirm = new();
    private readonly CheckBox _chkStartupRestorePrompt = new();
    private readonly TextBlock _wmStartupStatus = new();
    private readonly ComboBox _spacesCombo = new();
    private readonly Button _btnSwitchSpace = new();
    private readonly Button _btnPrevSpace = new();
    private readonly Button _btnRollbackSpace = new();
    private readonly Button _btnNewSpace = new();
    private readonly Button _btnDuplicateSpace = new();
    private readonly Button _btnDeleteSpace = new();
    private readonly Button _btnUndoLayout = new();

    // Workspace Memory (#5) preview, startup prompt & user-authorized live restore controls
    private readonly TextBlock _wmHeader = new();
    private readonly Border _wmStartupPromptBanner = new();
    private readonly TextBlock _wmStartupPromptText = new();
    private readonly ComboBox _snapshotCombo = new();
    private readonly Button _btnPreviewSnapshot = new();
    private readonly Button _btnExecuteRestore = new();
    private readonly Button _btnDeclineRestore = new();
    private readonly Button _btnCancelRestore = new();
    private readonly Button _btnDeleteSnapshot = new();
    private readonly StackPanel _wmPreviewItemsPanel = new();
    private readonly Dictionary<string, CheckBox> _entryApprovalChecks = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBlock _wmPreviewStatus = new();
    private readonly TextBlock _wmRestoreResultStatus = new();

    private readonly TextBlock _summaryText = new();

    private bool _loading;
    private bool _disposed;
    private bool _isStartupPromptActive;
    private bool _isRestoreRunning;
    private string? _previewedSnapshotId;
    private int _previewedSnapshotVersion;
    private WorkspaceMemoryRestorePreview? _activePreview;
    private WorkspaceRestoreSessionResult? _lastRestoreResult;
    private CancellationTokenSource? _restoreCts;

    public event Action? SettingsChanged;
    public event Action<string>? SwitchSpaceRequested;
    public event Action? PreviousSpaceRequested;
    public event Action? RollbackSpaceRequested;
    public event Action<string>? NotificationRequested;
    public event Action<WorkspaceRestoreSessionResult>? RestoreCompleted;
    public event Action? RestoreDeclined;

    public string SummaryText => _summaryText.Text;
    public string WorkspacePreviewStatusText => _wmPreviewStatus.Text;
    public string WorkspaceRestoreResultText => _wmRestoreResultStatus.Text;
    public string WorkspaceStartupStatusText => _wmStartupStatus.Text;
    public bool IsStartupPromptActive => _isStartupPromptActive;
    public bool IsRestoreRunning => _isRestoreRunning;
    public bool CanExecuteRestore => _btnExecuteRestore.IsEnabled;
    public WorkspaceRestoreSessionResult? LastRestoreResult => _lastRestoreResult;

    public V3WorkspaceSuiteView(
        DesktopLayoutMemoryService layoutMemory,
        DesktopSpacesService spaces,
        WorkspaceMemoryService workspaceMemory,
        IWindowLayoutBackend? layoutBackend = null,
        Func<IReadOnlyList<LayoutMonitorInfo>>? monitorProvider = null,
        Func<int, CancellationToken, Task>? retryDelayAsync = null,
        WorkspaceRestoreSessionOptions? restoreOptions = null)
    {
        _layoutMemory = layoutMemory;
        _spaces = spaces;
        _workspaceMemory = workspaceMemory;
        _layoutBackend = layoutBackend;
        _monitorProvider = monitorProvider;
        _retryDelayAsync = retryDelayAsync;
        _restoreOptions = restoreOptions ?? new WorkspaceRestoreSessionOptions(MaxRetryAttempts: 5, RetryDelayMs: 300, RestoreWindowLayout: true);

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
            _chkStartupRestorePrompt.IsChecked = _workspaceMemory.AutoPromptOnStartup && _workspaceMemory.IsEnabled;
            _chkStartupRestorePrompt.IsEnabled = _workspaceMemory.IsEnabled && !_isRestoreRunning;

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
            _snapshotCombo.IsEnabled = wmOn && snaps.Count > 0 && !_isRestoreRunning;
            _btnPreviewSnapshot.IsEnabled = wmOn && snaps.Count > 0 && !_isRestoreRunning;
            _btnDeleteSnapshot.IsEnabled = wmOn && snaps.Count > 0 && !_isRestoreRunning;
            UpdateRestoreActionButtonsState();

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
        _activePreview = null;
        _previewedSnapshotId = null;
        _previewedSnapshotVersion = 0;
        _workspaceMemory.RevokePendingConsentTokens();
        bool tr = LocalizationService.Instance.IsTurkish;

        if (!_workspaceMemory.IsEnabled)
        {
            _wmPreviewStatus.Text = tr ? "Çalışma Alanı Hafızası kapalı." : "Workspace Memory is disabled.";
            UpdateRestoreActionButtonsState();
            return null;
        }

        if (_snapshotCombo.SelectedItem is not WorkspaceMemorySnapshot snap)
        {
            _wmPreviewStatus.Text = tr ? "Önizlenecek oturum anlık görüntüsü yok." : "No workspace snapshot available to preview.";
            UpdateRestoreActionButtonsState();
            return null;
        }

        IEnumerable<LayoutWindowEntry> liveWindows;
        if (liveWindowsOverride is not null)
        {
            liveWindows = liveWindowsOverride;
        }
        else if (_layoutBackend is not null && _monitorProvider is not null)
        {
            var mons = _monitorProvider();
            liveWindows = mons.Count > 0 ? _layoutBackend.CaptureLiveWindows(mons) : [];
        }
        else
        {
            liveWindows = [];
        }

        var preview = _workspaceMemory.PreviewRestore(snap.Id, liveWindows);
        _activePreview = preview;
        _previewedSnapshotId = snap.Id;
        _previewedSnapshotVersion = preview.SnapshotVersion;

        foreach (var item in preview.Items)
        {
            string badge = item.IsAllowed
                ? (item.WillReuseExistingWindow
                    ? (tr ? "Mevcut pencere" : "Reuse window")
                    : (tr ? "Güvenli başlat" : "Safe launch"))
                : (tr ? $"Engelli: {item.Reason}" : $"Blocked: {item.Reason}");

            var cb = new CheckBox
            {
                IsChecked = item.IsAllowed && item.Entry.EnabledForRestore,
                IsEnabled = item.IsAllowed && !_isRestoreRunning,
                Margin = new Thickness(0, 2, 0, 2),
                Content = $"{item.Entry.DisplayName} [{badge}]"
            };
            cb.SetResourceReference(Control.ForegroundProperty, item.IsAllowed ? "TextBrush" : "MutedTextBrush");
            AutomationProperties.SetName(cb, (string)cb.Content);
            string entryId = item.Entry.Id;
            cb.Checked += (_, _) => OnPreviewEntrySelectionChanged(snap.Id, entryId, true);
            cb.Unchecked += (_, _) => OnPreviewEntrySelectionChanged(snap.Id, entryId, false);
            _entryApprovalChecks[entryId] = cb;
            _wmPreviewItemsPanel.Children.Add(cb);
        }

        _wmPreviewStatus.Text = tr
            ? $"Önizleme ({snap.Name} · v{preview.SnapshotVersion}): {preview.ReusableCount} mevcut pencere · {preview.LaunchableCount} güvenli başlatılabilir · {preview.BlockedCount} engelli (tek kullanımlık onay gerektirir)."
            : $"Preview ({snap.Name} · v{preview.SnapshotVersion}): {preview.ReusableCount} reusable · {preview.LaunchableCount} safe-launchable · {preview.BlockedCount} blocked (one-time explicit consent required).";

        UpdateRestoreActionButtonsState();
        return preview;
    }

    /// <summary>
    /// Opens the startup restore prompt banner and renders a dry-run preview of the latest snapshot.
    /// Strictly preview-only — NEVER launches any application or moves any window automatically.
    /// </summary>
    public WorkspaceMemoryRestorePreview? ShowStartupRestorePrompt(IEnumerable<LayoutWindowEntry>? liveWindowsOverride = null)
    {
        Refresh();
        bool tr = LocalizationService.Instance.IsTurkish;

        if (!_workspaceMemory.IsEnabled)
        {
            _isStartupPromptActive = false;
            _wmStartupPromptBanner.Visibility = Visibility.Collapsed;
            _wmPreviewStatus.Text = tr
                ? "Başlangıç geri yükleme istemi atlandı: Çalışma Alanı Hafızası kapalı."
                : "Startup restore prompt skipped: Workspace Memory is disabled.";
            UpdateRestoreActionButtonsState();
            return null;
        }

        var latest = _workspaceMemory.GetLatestSnapshot();
        if (latest is null)
        {
            _isStartupPromptActive = false;
            _wmStartupPromptBanner.Visibility = Visibility.Collapsed;
            _wmPreviewStatus.Text = tr
                ? "Başlangıç geri yükleme istemi: Kayıtlı oturum anlık görüntüsü bulunamadı."
                : "Startup restore prompt: No saved workspace snapshot available.";
            UpdateRestoreActionButtonsState();
            return null;
        }

        if (_snapshotCombo.ItemsSource is IEnumerable<WorkspaceMemorySnapshot> snaps)
        {
            var match = snaps.FirstOrDefault(s => s.Id.Equals(latest.Id, StringComparison.OrdinalIgnoreCase));
            if (match is not null) _snapshotCombo.SelectedItem = match;
        }

        _isStartupPromptActive = true;
        _wmStartupPromptBanner.Visibility = Visibility.Visible;
        ApplyLocalization();
        return RefreshWorkspaceMemoryPreview(liveWindowsOverride);
    }

    /// <summary>
    /// Explicit intentional user action to toggle the opt-in startup restore prompt adapter.
    /// Never called automatically during load/refresh.
    /// </summary>
    public bool TrySetStartupRestorePrompt(bool enable)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        bool ok = _workspaceMemory.TryConfigureStartupPrompt(enable, out string msg);
        _wmStartupStatus.Text = ok
            ? (enable
                ? (tr ? "Başlangıç geri yükleme önizlemesi etkinleştirildi (otomatik uygulama başlatmaz)." : "Startup restore preview prompt enabled (never auto-launches apps).")
                : (tr ? "Başlangıç geri yükleme önizlemesi kapatıldı." : "Startup restore preview prompt disabled."))
            : (tr ? $"Başlangıç ayarı uygulanamadı: {msg}" : $"Startup setting failed: {msg}");

        bool prevLoading = _loading;
        _loading = true;
        try
        {
            _chkStartupRestorePrompt.IsChecked = _workspaceMemory.AutoPromptOnStartup && _workspaceMemory.IsEnabled;
        }
        finally
        {
            _loading = prevLoading;
        }

        if (ok)
        {
            SettingsChanged?.Invoke();
            NotificationRequested?.Invoke(_wmStartupStatus.Text);
        }
        return ok;
    }

    public bool SetPreviewEntryApproval(string entryId, bool approved)
    {
        if (!_entryApprovalChecks.TryGetValue(entryId, out var cb) || !cb.IsEnabled)
            return false;
        cb.IsChecked = approved;
        return true;
    }

    /// <summary>
    /// Executes a user-authorized live restore strictly bound to the current dry-run preview's
    /// snapshot, version, and explicitly checked per-app IDs via a single-use consent token.
    /// </summary>
    public async Task<WorkspaceRestoreSessionResult> ExecuteApprovedRestoreAsync(CancellationToken externalCt = default)
    {
        bool tr = LocalizationService.Instance.IsTurkish;

        if (!_workspaceMemory.IsEnabled)
        {
            var disabled = new WorkspaceRestoreSessionResult(false, false, string.Empty, 0, 0, 0, 0, 0, 0, 0, 0, "Disabled", ["Workspace Memory is disabled"], []);
            ApplyRestoreResultUi(disabled);
            return disabled;
        }

        if (_isRestoreRunning)
        {
            var busy = new WorkspaceRestoreSessionResult(false, true, _previewedSnapshotId ?? string.Empty, 0, 0, 0, 0, 0, 0, 0, 0, "RestoreAlreadyInProgress", ["Restore already in progress"], []);
            ApplyRestoreResultUi(busy);
            return busy;
        }

        if (_activePreview is null || string.IsNullOrWhiteSpace(_previewedSnapshotId) ||
            _snapshotCombo.SelectedItem is not WorkspaceMemorySnapshot selectedSnap ||
            !selectedSnap.Id.Equals(_previewedSnapshotId, StringComparison.OrdinalIgnoreCase))
        {
            var stale = new WorkspaceRestoreSessionResult(false, true, string.Empty, 0, 0, 0, 0, 0, 0, 0, 0, "PreviewRequiredBeforeRestore", ["Preview required before restore"], []);
            ApplyRestoreResultUi(stale);
            return stale;
        }

        var approvedIds = GetApprovedPreviewEntryIds();
        if (approvedIds.Count == 0)
        {
            var noneSelected = new WorkspaceRestoreSessionResult(false, true, selectedSnap.Id, 0, 0, 0, 0, 0, selectedSnap.Entries.Count, 0, 0, "NoEntriesApproved", ["No applications selected for restore"], []);
            ApplyRestoreResultUi(noneSelected);
            return noneSelected;
        }

        var token = _workspaceMemory.CreateRestoreConsentToken(
            selectedSnap.Id,
            approvedEntryIds: approvedIds,
            expectedSnapshotVersion: _previewedSnapshotVersion);

        if (token is null)
        {
            var versionMismatch = new WorkspaceRestoreSessionResult(
                false, true, selectedSnap.Id, 0, 0, 0, 0, 0, 0, 0, 0,
                "SnapshotVersionMismatch", ["Snapshot changed since preview; please preview again"], []);
            ApplyRestoreResultUi(versionMismatch);
            return versionMismatch;
        }

        _isRestoreRunning = true;
        _restoreCts?.Dispose();
        _restoreCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        UpdateRestoreActionButtonsState();
        _wmRestoreResultStatus.Text = tr
            ? $"Geri yükleme çalışıyor ({approvedIds.Count} seçili öğe)..."
            : $"Restoring workspace ({approvedIds.Count} selected item(s))...";

        try
        {
            var result = await _workspaceMemory.ExecuteRestoreSessionAsync(
                selectedSnap.Id,
                token,
                _layoutBackend,
                _monitorProvider,
                _restoreOptions,
                _retryDelayAsync,
                ct: _restoreCts.Token);

            void FinalizeOnUi()
            {
                // Invalidate consumed preview so a fresh explicit preview/approval is required for any repeat run
                _activePreview = null;
                _previewedSnapshotId = null;
                _previewedSnapshotVersion = 0;
                _isStartupPromptActive = false;
                _wmStartupPromptBanner.Visibility = Visibility.Collapsed;

                ApplyRestoreResultUi(result);
                RestoreCompleted?.Invoke(result);
                NotificationRequested?.Invoke(_wmRestoreResultStatus.Text);
            }

            if (Dispatcher.CheckAccess()) FinalizeOnUi();
            else await Dispatcher.InvokeAsync(FinalizeOnUi);

            return result;
        }
        finally
        {
            void ResetStateOnUi()
            {
                _isRestoreRunning = false;
                _restoreCts?.Dispose();
                _restoreCts = null;
                UpdateRestoreActionButtonsState();
            }

            if (Dispatcher.CheckAccess()) ResetStateOnUi();
            else if (!Dispatcher.HasShutdownStarted) Dispatcher.Invoke(ResetStateOnUi);
            else
            {
                _isRestoreRunning = false;
                _restoreCts?.Dispose();
                _restoreCts = null;
            }
        }
    }

    public void DeclineRestorePrompt()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _workspaceMemory.RevokePendingConsentTokens();
        _activePreview = null;
        _previewedSnapshotId = null;
        _previewedSnapshotVersion = 0;
        _isStartupPromptActive = false;
        _wmStartupPromptBanner.Visibility = Visibility.Collapsed;
        _wmPreviewItemsPanel.Children.Clear();
        _entryApprovalChecks.Clear();
        _wmPreviewStatus.Text = tr
            ? "Geri yükleme reddedildi — hiçbir uygulama başlatılmadı."
            : "Restore declined — no applications were launched.";
        _wmRestoreResultStatus.Text = _wmPreviewStatus.Text;
        UpdateRestoreActionButtonsState();
        RestoreDeclined?.Invoke();
        NotificationRequested?.Invoke(_wmPreviewStatus.Text);
    }

    public void CancelActiveRestore()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        if (_isRestoreRunning && _restoreCts is not null && !_restoreCts.IsCancellationRequested)
        {
            _restoreCts.Cancel();
            _wmRestoreResultStatus.Text = tr
                ? "Geri yükleme iptal ediliyor..."
                : "Cancelling restore...";
        }
        else if (_isStartupPromptActive || _activePreview is not null)
        {
            DeclineRestorePrompt();
        }
    }

    private void OnPreviewEntrySelectionChanged(string snapshotId, string entryId, bool enabled)
    {
        if (_loading) return;
        if (_workspaceMemory.SetEntryEnabled(snapshotId, entryId, enabled))
        {
            // Keep preview version synchronized with the user's own explicit per-app checkbox toggle
            var updatedSnap = _workspaceMemory.GetSnapshots()
                .FirstOrDefault(s => s.Id.Equals(snapshotId, StringComparison.OrdinalIgnoreCase));
            if (updatedSnap is not null && string.Equals(_previewedSnapshotId, snapshotId, StringComparison.OrdinalIgnoreCase))
            {
                _previewedSnapshotVersion = updatedSnap.SnapshotVersion;
            }
        }
        UpdateRestoreActionButtonsState();
    }

    private void ApplyRestoreResultUi(WorkspaceRestoreSessionResult result)
    {
        _lastRestoreResult = result;
        bool tr = LocalizationService.Instance.IsTurkish;

        if (result.Reason == "Cancelled")
        {
            _wmRestoreResultStatus.Text = tr
                ? $"İptal edildi · Yeniden kullanılan: {result.ReusedCount}, Başlatılan: {result.LaunchedCount}, Yerleştirilen: {result.PlacedCount}"
                : $"Cancelled · Reused: {result.ReusedCount}, Launched: {result.LaunchedCount}, Placed: {result.PlacedCount}";
            return;
        }

        if (!result.Executed)
        {
            _wmRestoreResultStatus.Text = tr
                ? $"Geri yükleme engellendi/hata ({result.Reason}): {result.Warnings.FirstOrDefault() ?? string.Empty}"
                : $"Restore refused/error ({result.Reason}): {result.Warnings.FirstOrDefault() ?? string.Empty}";
            return;
        }

        bool isPartial = result.FailedCount > 0 || result.BlockedCount > 0 || result.UnmatchedAfterRetriesCount > 0 || result.DeclinedCount > 0;
        string warningSuffix = result.Warnings.Count > 0 ? $" · {result.Warnings[0]}" : string.Empty;

        if (isPartial)
        {
            _wmRestoreResultStatus.Text = tr
                ? $"Kısmi geri yükleme · Mevcut: {result.ReusedCount}, Başlatılan: {result.LaunchedCount}, Yerleştirilen: {result.PlacedCount}, Reddedilen: {result.DeclinedCount}, Engelli: {result.BlockedCount}, Eşleşmeyen: {result.UnmatchedAfterRetriesCount}, Hata: {result.FailedCount}{warningSuffix}"
                : $"Partial restore · Reused: {result.ReusedCount}, Launched: {result.LaunchedCount}, Placed: {result.PlacedCount}, Declined: {result.DeclinedCount}, Blocked: {result.BlockedCount}, Unmatched: {result.UnmatchedAfterRetriesCount}, Failed: {result.FailedCount}{warningSuffix}";
        }
        else
        {
            _wmRestoreResultStatus.Text = tr
                ? $"Geri yükleme tamamlandı · Mevcut: {result.ReusedCount}, Başlatılan: {result.LaunchedCount}, Yerleştirilen: {result.PlacedCount}"
                : $"Restore completed · Reused: {result.ReusedCount}, Launched: {result.LaunchedCount}, Placed: {result.PlacedCount}";
        }
    }

    private void UpdateRestoreActionButtonsState()
    {
        bool wmOn = _workspaceMemory.IsEnabled;
        bool hasPreview = _activePreview is not null && !string.IsNullOrWhiteSpace(_previewedSnapshotId);
        bool hasApproved = _entryApprovalChecks.Values.Any(cb => cb.IsEnabled && cb.IsChecked == true);

        _btnExecuteRestore.IsEnabled = wmOn && hasPreview && hasApproved && !_isRestoreRunning;
        _btnDeclineRestore.IsEnabled = !_isRestoreRunning && (hasPreview || _isStartupPromptActive);
        _btnCancelRestore.IsEnabled = _isRestoreRunning || _isStartupPromptActive;
        _btnPreviewSnapshot.IsEnabled = wmOn && _snapshotCombo.Items.Count > 0 && !_isRestoreRunning;
        _btnDeleteSnapshot.IsEnabled = wmOn && _snapshotCombo.Items.Count > 0 && !_isRestoreRunning;
        _snapshotCombo.IsEnabled = wmOn && _snapshotCombo.Items.Count > 0 && !_isRestoreRunning;
        _chkStartupRestorePrompt.IsEnabled = wmOn && !_isRestoreRunning;
    }

    public IReadOnlyList<string> GetApprovedPreviewEntryIds() =>
        _entryApprovalChecks.Where(kv => kv.Value.IsEnabled && kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();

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

        _chkRequireConfirm.Margin = new Thickness(18, 0, 0, 4);
        _chkRequireConfirm.Checked += (_, _) => OnTogglesChanged();
        _chkRequireConfirm.Unchecked += (_, _) => OnTogglesChanged();
        root.Children.Add(_chkRequireConfirm);

        _chkStartupRestorePrompt.Margin = new Thickness(18, 0, 0, 2);
        _chkStartupRestorePrompt.Click += (_, _) =>
        {
            if (!_loading)
                TrySetStartupRestorePrompt(_chkStartupRestorePrompt.IsChecked == true);
        };
        root.Children.Add(_chkStartupRestorePrompt);

        _wmStartupStatus.FontSize = 10.5;
        _wmStartupStatus.TextWrapping = TextWrapping.Wrap;
        _wmStartupStatus.Margin = new Thickness(18, 0, 0, 10);
        _wmStartupStatus.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        root.Children.Add(_wmStartupStatus);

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

        // Workspace Memory (#5) Dry-Run Preview, Startup Prompt & User-Authorized Live Restore Panel
        _wmHeader.FontSize = 10;
        _wmHeader.Margin = new Thickness(0, 4, 0, 4);
        _wmHeader.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _wmHeader.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        root.Children.Add(_wmHeader);

        _wmStartupPromptBanner.CornerRadius = new CornerRadius(8);
        _wmStartupPromptBanner.Padding = new Thickness(10, 6, 10, 6);
        _wmStartupPromptBanner.Margin = new Thickness(0, 0, 0, 6);
        _wmStartupPromptBanner.BorderThickness = new Thickness(1);
        _wmStartupPromptBanner.Visibility = Visibility.Collapsed;
        _wmStartupPromptBanner.SetResourceReference(Border.BackgroundProperty, "RecessedBrush");
        _wmStartupPromptBanner.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        _wmStartupPromptText.FontSize = 11;
        _wmStartupPromptText.FontWeight = FontWeights.SemiBold;
        _wmStartupPromptText.TextWrapping = TextWrapping.Wrap;
        _wmStartupPromptText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _wmStartupPromptBanner.Child = _wmStartupPromptText;
        root.Children.Add(_wmStartupPromptBanner);

        var wmRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _snapshotCombo.Width = 176;
        _snapshotCombo.Margin = new Thickness(0, 0, 6, 4);
        _snapshotCombo.SelectionChanged += (_, _) =>
        {
            if (!_loading)
            {
                _activePreview = null;
                _previewedSnapshotId = null;
                _previewedSnapshotVersion = 0;
                _wmPreviewItemsPanel.Children.Clear();
                _entryApprovalChecks.Clear();
                _workspaceMemory.RevokePendingConsentTokens();
                UpdateRestoreActionButtonsState();
            }
        };
        wmRow.Children.Add(_snapshotCombo);

        _btnPreviewSnapshot.Padding = new Thickness(9, 3, 9, 3);
        _btnPreviewSnapshot.Margin = new Thickness(0, 0, 6, 4);
        _btnPreviewSnapshot.Click += (_, _) => RefreshWorkspaceMemoryPreview();
        wmRow.Children.Add(_btnPreviewSnapshot);

        _btnExecuteRestore.Padding = new Thickness(9, 3, 9, 3);
        _btnExecuteRestore.Margin = new Thickness(0, 0, 6, 4);
        _btnExecuteRestore.Click += async (_, _) => await ExecuteApprovedRestoreAsync();
        wmRow.Children.Add(_btnExecuteRestore);

        _btnDeclineRestore.Padding = new Thickness(9, 3, 9, 3);
        _btnDeclineRestore.Margin = new Thickness(0, 0, 6, 4);
        _btnDeclineRestore.Click += (_, _) => DeclineRestorePrompt();
        wmRow.Children.Add(_btnDeclineRestore);

        _btnCancelRestore.Padding = new Thickness(9, 3, 9, 3);
        _btnCancelRestore.Margin = new Thickness(0, 0, 6, 4);
        _btnCancelRestore.Click += (_, _) => CancelActiveRestore();
        wmRow.Children.Add(_btnCancelRestore);

        _btnDeleteSnapshot.Padding = new Thickness(9, 3, 9, 3);
        _btnDeleteSnapshot.Margin = new Thickness(0, 0, 0, 4);
        _btnDeleteSnapshot.Click += (_, _) =>
        {
            if (_snapshotCombo.SelectedItem is WorkspaceMemorySnapshot snap && _workspaceMemory.DeleteSnapshot(snap.Id))
            {
                _activePreview = null;
                _previewedSnapshotId = null;
                _previewedSnapshotVersion = 0;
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
        _wmPreviewStatus.Margin = new Thickness(0, 0, 0, 4);
        _wmPreviewStatus.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        root.Children.Add(_wmPreviewStatus);

        _wmRestoreResultStatus.FontSize = 10.5;
        _wmRestoreResultStatus.FontWeight = FontWeights.Medium;
        _wmRestoreResultStatus.TextWrapping = TextWrapping.Wrap;
        _wmRestoreResultStatus.Margin = new Thickness(0, 0, 0, 6);
        _wmRestoreResultStatus.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        root.Children.Add(_wmRestoreResultStatus);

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
        bool wmEnabled = _chkWorkspaceMemory.IsChecked == true;
        if (!wmEnabled && (_workspaceMemory.AutoPromptOnStartup || _workspaceMemory.IsStartupAdapterRegistered))
        {
            _workspaceMemory.TryConfigureStartupPrompt(false, out _);
        }
        _workspaceMemory.Configure(
            enabled: wmEnabled,
            requireExplicitConfirmation: _chkRequireConfirm.IsChecked != false,
            autoPromptOnStartup: wmEnabled && _workspaceMemory.AutoPromptOnStartup);
        if (!wmEnabled)
        {
            _activePreview = null;
            _previewedSnapshotId = null;
            _previewedSnapshotVersion = 0;
            _isStartupPromptActive = false;
            _wmStartupPromptBanner.Visibility = Visibility.Collapsed;
            _wmPreviewItemsPanel.Children.Clear();
            _entryApprovalChecks.Clear();
        }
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
        _chkStartupRestorePrompt.Content = tr
            ? "Windows açılışında geri yükleme önizlemesi sor (--workspace-restore-prompt · otomatik başlatmaz)"
            : "Prompt workspace restore preview on Windows startup (--workspace-restore-prompt · never auto-launches)";
        _wmStartupPromptText.Text = tr
            ? "Başlangıç geri yükleme önizlemesi hazır. Onayınız olmadan hiçbir uygulama başlatılmaz veya pencere taşınmaz."
            : "Startup restore preview is ready. No applications will launch or windows move without your explicit approval.";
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
        _btnExecuteRestore.Content = tr ? "Seçilenleri Onayla ve Geri Yükle" : "Approve & Restore Selected";
        _btnDeclineRestore.Content = tr ? "Reddet" : "Decline";
        _btnCancelRestore.Content = tr ? "İptal Et" : "Cancel";
        _btnDeleteSnapshot.Content = tr ? "Anlık Görüntüyü Sil" : "Delete Snapshot";

        AutomationProperties.SetName(_btnRollbackSpace, (string)_btnRollbackSpace.Content);
        AutomationProperties.SetName(_btnPreviewSnapshot, (string)_btnPreviewSnapshot.Content);
        AutomationProperties.SetName(_btnExecuteRestore, (string)_btnExecuteRestore.Content);
        AutomationProperties.SetName(_btnDeclineRestore, (string)_btnDeclineRestore.Content);
        AutomationProperties.SetName(_btnCancelRestore, (string)_btnCancelRestore.Content);
        AutomationProperties.SetName(_chkStartupRestorePrompt, (string)_chkStartupRestorePrompt.Content);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _restoreCts?.Cancel();
        _restoreCts?.Dispose();
        _restoreCts = null;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
