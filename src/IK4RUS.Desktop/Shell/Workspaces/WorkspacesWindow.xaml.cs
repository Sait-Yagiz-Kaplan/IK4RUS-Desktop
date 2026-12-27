using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Core.Workspaces;

namespace IK4RUS.Desktop.Shell.Workspaces;

public partial class WorkspacesWindow : Window
{
    private readonly WorkspaceService _service;
    private readonly MonitorService _monitorService;
    private System.Windows.Point _dragStartPoint;
    private WorkspaceItem? _dragCandidate;
    private bool _isOpen;

    public bool IsWorkspacesOpen => _isOpen;

    public event Action<string>? NotificationRequested;

    public WorkspacesWindow(WorkspaceService service, MonitorService monitorService)
    {
        InitializeComponent();
        _service = service;
        _monitorService = monitorService;

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: false);
        };

        WorkspaceList.ItemsSource = _service.Workspaces;
        if (_service.Workspaces.Count > 0)
            WorkspaceList.SelectedIndex = 0;

        RefreshMonitorPreview();
    }

    public void ApplyPanelOpacity(double opacity)
    {
        WorkspacesRoot.Opacity = Math.Clamp(opacity, 0.75, 1.0);
    }

    public void Toggle(MonitorInfoModel? targetMonitor = null)
    {
        if (_isOpen && IsVisible)
        {
            CloseWorkspaces();
        }
        else
        {
            OpenWorkspaces(targetMonitor ?? _monitorService.ResolveTargetMonitor("Cursor", string.Empty));
        }
    }

    public void OpenWorkspaces(MonitorInfoModel monitor)
    {
        _isOpen = true;
        RefreshMonitorPreview();
        RefreshSelectedWorkspace();

        Left = monitor.WorkDipLeft + (monitor.WorkDipWidth - Width) / 2.0;
        Top = monitor.WorkDipTop + (monitor.WorkDipHeight - Height) / 2.0;

        if (!IsVisible) Show();
        Activate();
    }

    public void CloseWorkspaces()
    {
        _isOpen = false;
        Hide();
    }

    public void RefreshMonitorPreview()
    {
        var monitors = _monitorService.GetMonitors().OrderBy(m => m.PixelLeft).ToList();
        MonitorSummaryBadge.Text = $"{monitors.Count} Monitör";

        if (monitors.Count >= 3)
        {
            LeftMonitorMeta.Text = $"{monitors[0].ShortDisplayName} · {monitors[0].ResolutionTag}";
            CenterMonitorMeta.Text = $"{monitors[1].ShortDisplayName} · {monitors[1].ResolutionTag}";
            RightMonitorMeta.Text = $"{monitors[^1].ShortDisplayName} · {monitors[^1].ResolutionTag}";
        }
        else if (monitors.Count == 2)
        {
            LeftMonitorMeta.Text = $"{monitors[0].ShortDisplayName} · {monitors[0].ResolutionTag}";
            CenterMonitorMeta.Text = "Fallback -> Primary";
            RightMonitorMeta.Text = $"{monitors[1].ShortDisplayName} · {monitors[1].ResolutionTag}";
        }
        else if (monitors.Count == 1)
        {
            LeftMonitorMeta.Text = "Fallback -> Primary";
            CenterMonitorMeta.Text = $"{monitors[0].ShortDisplayName} · {monitors[0].ResolutionTag}";
            RightMonitorMeta.Text = "Fallback -> Primary";
        }
    }

    private WorkspaceDefinition? SelectedWorkspace => WorkspaceList.SelectedItem as WorkspaceDefinition;

    private void RefreshSelectedWorkspace()
    {
        var ws = SelectedWorkspace;
        if (ws is null)
        {
            WorkspaceItemsList.ItemsSource = null;
            LeftMonitorItems.ItemsSource = null;
            CenterMonitorItems.ItemsSource = null;
            RightMonitorItems.ItemsSource = null;
            BtnDeleteWorkspace.IsEnabled = false;
            return;
        }

        BtnDeleteWorkspace.IsEnabled = !ws.IsTemplate;
        WorkspaceItemsList.ItemsSource = null;
        WorkspaceItemsList.ItemsSource = ws.Items;

        LeftMonitorItems.ItemsSource = ws.Items.Where(i => i.MonitorSlot == "Left").ToList();
        CenterMonitorItems.ItemsSource = ws.Items.Where(i => i.MonitorSlot != "Left" && i.MonitorSlot != "Right").ToList();
        RightMonitorItems.ItemsSource = ws.Items.Where(i => i.MonitorSlot == "Right").ToList();
    }

    private void WorkspaceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        WarningBanner.Visibility = Visibility.Collapsed;
        RefreshSelectedWorkspace();
    }

    private void BtnNewWorkspace_Click(object sender, RoutedEventArgs e)
    {
        var created = _service.CreateCustomWorkspace($"Workspace {_service.Workspaces.Count + 1}");
        WorkspaceList.SelectedItem = created;
        RefreshSelectedWorkspace();
    }

    private void BtnDeleteWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedWorkspace is { IsTemplate: false } ws)
        {
            _service.DeleteWorkspace(ws.Id);
            if (_service.Workspaces.Count > 0) WorkspaceList.SelectedIndex = 0;
            RefreshSelectedWorkspace();
        }
    }

    private void BtnCaptureCurrent_Click(object sender, RoutedEventArgs e)
    {
        var monitors = _monitorService.GetMonitors();
        var captured = _service.CaptureCurrentDesktopLayout($"Düzen {DateTime.Now:HH:mm}", monitors);
        WorkspaceList.SelectedItem = captured;
        RefreshSelectedWorkspace();
        NotificationRequested?.Invoke($"Workspace kaydedildi · {captured.Items.Count} pencere");
    }

    private async void BtnActivateWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedWorkspace is not { } ws) return;
        var monitors = _monitorService.GetMonitors();
        var result = await _service.ActivateWorkspaceAsync(ws, monitors, dryRun: false);

        if (result.Warnings.Count > 0)
        {
            WarningBannerText.Text = string.Join(" · ", result.Warnings);
            WarningBanner.Visibility = Visibility.Visible;
        }
        else
        {
            WarningBanner.Visibility = Visibility.Collapsed;
        }

        NotificationRequested?.Invoke($"Workspace · {ws.Name} ({result.ActivatedCount} etkin)");
    }

    private void BtnAddItem_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedWorkspace is not { } ws) return;
        string target = AddTargetBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(target)) return;

        WorkspaceItemKind kind = WorkspaceItemKind.Application;
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            kind = WorkspaceItemKind.WebUrl;
        }
        else if (Directory.Exists(target))
        {
            kind = WorkspaceItemKind.Folder;
        }

        string name = string.IsNullOrWhiteSpace(AddNameBox.Text)
            ? (kind == WorkspaceItemKind.WebUrl ? target : Path.GetFileNameWithoutExtension(target))
            : AddNameBox.Text.Trim();

        string slot = (AddSlotCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Center";

        ws.Items.Add(new WorkspaceItem
        {
            Name = string.IsNullOrWhiteSpace(name) ? target : name,
            Kind = kind,
            Target = target,
            ProcessName = kind == WorkspaceItemKind.Application ? Path.GetFileNameWithoutExtension(target) : string.Empty,
            MonitorSlot = slot,
            IsMaximized = true,
            LaunchOrder = ws.Items.Count + 1
        });

        _service.Save();
        AddNameBox.Clear();
        AddTargetBox.Clear();
        RefreshSelectedWorkspace();
    }

    private void BtnAssignLeft_Click(object sender, RoutedEventArgs e) => AssignSlot(sender, "Left");
    private void BtnAssignCenter_Click(object sender, RoutedEventArgs e) => AssignSlot(sender, "Center");
    private void BtnAssignRight_Click(object sender, RoutedEventArgs e) => AssignSlot(sender, "Right");

    private void AssignSlot(object sender, string slot)
    {
        if (sender is Button { Tag: WorkspaceItem item })
        {
            item.MonitorSlot = slot;
            item.PreferredMonitorDevice = string.Empty;
            _service.Save();
            RefreshSelectedWorkspace();
        }
    }

    private void BtnRemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedWorkspace is { } ws && sender is Button { Tag: WorkspaceItem item })
        {
            ws.Items.Remove(item);
            _service.Save();
            RefreshSelectedWorkspace();
        }
    }

    private void AppCard_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(this);
        _dragCandidate = (sender as FrameworkElement)?.DataContext as WorkspaceItem;
    }

    private void AppCard_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is null) return;
        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartPoint.X) < 6 && Math.Abs(pos.Y - _dragStartPoint.Y) < 6) return;

        var item = _dragCandidate;
        _dragCandidate = null;
        DragDrop.DoDragDrop(this, new System.Windows.DataObject("IK4RUS.WorkspaceItem", item), System.Windows.DragDropEffects.Move);
    }

    private void MonitorSlot_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent("IK4RUS.WorkspaceItem") ? System.Windows.DragDropEffects.Move : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void MonitorSlot_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (sender is Border { Tag: string slot } &&
            e.Data.GetData("IK4RUS.WorkspaceItem") is WorkspaceItem item)
        {
            item.MonitorSlot = slot;
            item.PreferredMonitorDevice = string.Empty;
            _service.Save();
            RefreshSelectedWorkspace();
        }
        e.Handled = true;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseWorkspaces();

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseWorkspaces();
            e.Handled = true;
        }
    }
}
