using System.Windows;
using System.Windows.Controls;
using IK4RUS.Desktop.Core.Spaces;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Core.Workspaces;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Spaces;

/// <summary>
/// Integrated WPF management control for V3.0 Desktop Layout Memory (Feature #1),
/// Desktop Spaces (Feature #10), and Workspace Memory (Feature #5).
/// Exposes independent opt-in/disable toggles, real actions, and honest status summaries.
/// </summary>
public sealed class V3WorkspaceSuiteView : UserControl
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
    private readonly Button _btnNewSpace = new();
    private readonly Button _btnUndoLayout = new();
    private readonly TextBlock _summaryText = new();

    private bool _loading;

    public event Action? SettingsChanged;
    public event Action<string>? SwitchSpaceRequested;
    public event Action? PreviousSpaceRequested;
    public event Action<string>? NotificationRequested;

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
            _spacesCombo.SelectedItem = allSpaces.FirstOrDefault(s =>
                s.Id.Equals(_spaces.ActiveSpaceId, StringComparison.OrdinalIgnoreCase)) ?? allSpaces.FirstOrDefault();

            bool spacesOn = _spaces.IsEnabled;
            _spacesCombo.IsEnabled = spacesOn;
            _btnSwitchSpace.IsEnabled = spacesOn;
            _btnPrevSpace.IsEnabled = spacesOn && !string.IsNullOrEmpty(_spaces.PreviousSpaceId);
            _btnNewSpace.IsEnabled = spacesOn;
            _btnUndoLayout.IsEnabled = _layoutMemory.IsEnabled && _layoutMemory.UndoDepth > 0;

            bool tr = LocalizationService.Instance.IsTurkish;
            int totalQuick = _layoutMemory.GetQuickSlotCount(1) + _layoutMemory.GetQuickSlotCount(2) + _layoutMemory.GetQuickSlotCount(3);
            int namedCount = _layoutMemory.GetNamedLayouts().Count;
            int snapCount = _workspaceMemory.GetSnapshots().Count;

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
        _spacesCombo.Width = 170;
        _spacesCombo.Margin = new Thickness(0, 0, 8, 4);
        row.Children.Add(_spacesCombo);

        _btnSwitchSpace.Padding = new Thickness(10, 4, 10, 4);
        _btnSwitchSpace.Margin = new Thickness(0, 0, 6, 4);
        _btnSwitchSpace.Click += (_, _) =>
        {
            if (_spacesCombo.SelectedItem is DesktopSpaceDefinition sp)
                SwitchSpaceRequested?.Invoke(sp.Id);
        };
        row.Children.Add(_btnSwitchSpace);

        _btnPrevSpace.Padding = new Thickness(10, 4, 10, 4);
        _btnPrevSpace.Margin = new Thickness(0, 0, 6, 4);
        _btnPrevSpace.Click += (_, _) => PreviousSpaceRequested?.Invoke();
        row.Children.Add(_btnPrevSpace);

        _btnNewSpace.Padding = new Thickness(10, 4, 10, 4);
        _btnNewSpace.Margin = new Thickness(0, 0, 6, 4);
        _btnNewSpace.Click += (_, _) =>
        {
            bool tr = LocalizationService.Instance.IsTurkish;
            var created = _spaces.CreateSpace(tr ? $"Alan {_spaces.GetSpaces().Count + 1}" : $"Space {_spaces.GetSpaces().Count + 1}");
            Refresh();
            NotificationRequested?.Invoke(tr ? $"Yeni alan oluşturuldu: {created.Name}" : $"Created space: {created.Name}");
        };
        row.Children.Add(_btnNewSpace);

        _btnUndoLayout.Padding = new Thickness(10, 4, 10, 4);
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
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(Refresh);
    }

    private void ApplyLocalization()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _chkLayoutMemory.Content = tr ? "Masaüstü Düzen Hafızası Etkin (İsteğe Bağlı)" : "Enable Desktop Layout Memory (Opt-in)";
        _chkSpaces.Content = tr ? "Masaüstü Alanları (Desktop Spaces) Etkin (İsteğe Bağlı)" : "Enable Desktop Spaces (Opt-in)";
        _chkWorkspaceMemory.Content = tr ? "Çalışma Alanı Hafızası Etkin (İsteğe Bağlı)" : "Enable Workspace Memory (Opt-in)";
        _chkRequireConfirm.Content = tr ? "Uygulama başlatmadan önce açık kullanıcı onayı iste" : "Require explicit user confirmation before launching apps";
        _btnSwitchSpace.Content = tr ? "Alana Geç" : "Switch Space";
        _btnPrevSpace.Content = tr ? "Önceki Alan" : "Previous Space";
        _btnNewSpace.Content = tr ? "+ Yeni Alan" : "+ New Space";
        _btnUndoLayout.Content = tr ? "Son Düzeni Geri Al" : "Undo Layout";
    }

    public void Dispose()
    {
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
