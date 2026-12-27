using System.Collections.Specialized;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Shelf;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Shelf;

/// <summary>
/// Edge-docked multi-shelf temporary/pinned file staging drawer (Alt+Shift+S).
/// Supports multiple named shelves, drag-in (files, folders, images, text, URLs), multi-select (Click/Ctrl/Shift),
/// batch FileDrop drag-out across monitors/browsers/apps, configurable size/edge/anchor, smooth animations,
/// and strict reference-only file safety (never moves/deletes originals).
/// </summary>
public partial class ShelfWindow : Window
{
    private readonly ShelfService _service;
    private readonly MonitorService _monitorService;
    private string _edge = "Right";
    private string _sizePreset = "Normal";
    private string _verticalAnchor = "Center";
    private Point _dragStart;
    private ShelfItem? _dragCandidate;
    private ShelfItem? _selectionAnchor;
    private bool _isOpen;

    public bool IsShelfOpen => _isOpen;
    public ShelfService Service => _service;
    public string ConfiguredEdge => _edge;
    public string ConfiguredSizePreset => _sizePreset;
    public string ConfiguredVerticalAnchor => _verticalAnchor;

    public ShelfWindow(ShelfService service, MonitorService monitorService)
    {
        InitializeComponent();
        _service = service;
        _monitorService = monitorService;

        ShelfItemsList.ItemsSource = _service.Items;
        ShelfTabsList.ItemsSource = _service.Shelves;
        _service.Items.CollectionChanged += OnItemsChanged;
        _service.ShelvesChanged += SyncShelfHeaderAndTabs;
        _service.ActiveShelfChanged += OnActiveShelfChanged;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: false);
        };

        LocalizationService.Instance.LanguageChanged += RefreshLocalizedLabels;
        RefreshLocalizedLabels();
        SyncEmptyState();
        SyncShelfHeaderAndTabs();
    }

    public void Configure(
        string edge,
        double panelOpacity,
        string? sizePreset = null,
        string? verticalAnchor = null)
    {
        _edge = string.Equals(edge, "Left", StringComparison.OrdinalIgnoreCase) ? "Left" : "Right";
        ShelfRoot.Opacity = Math.Clamp(panelOpacity, 0.75, 1.0);

        if (!string.IsNullOrWhiteSpace(sizePreset))
            _sizePreset = sizePreset;
        if (!string.IsNullOrWhiteSpace(verticalAnchor))
            _verticalAnchor = verticalAnchor;

        ApplySizePreset();
        if (_isOpen) PositionOnMonitor(_monitorService.ResolveTargetMonitor("Cursor", string.Empty));
    }

    public void Toggle(MonitorInfoModel? preferredMonitor = null)
    {
        if (_isOpen) CloseShelf();
        else OpenShelf(preferredMonitor ?? _monitorService.ResolveTargetMonitor("Cursor", string.Empty));
    }

    public void OpenShelf(MonitorInfoModel monitor)
    {
        _isOpen = true;
        _service.RefreshExistenceStatus();
        ApplySizePreset();
        PositionOnMonitor(monitor);
        SyncShelfHeaderAndTabs();

        if (MotionEngine.UserReduceMotion)
        {
            ShelfSlideTransform.X = 0;
            Opacity = 1.0;
            Show();
            Activate();
            return;
        }

        double offset = _edge == "Left" ? -24.0 : 24.0;
        ShelfSlideTransform.X = offset;
        Opacity = 0;
        Show();
        Activate();
        MotionEngine.AnimateOpacity(this, 1.0, DesignTokens.ContentMs);

        var slideAnim = new DoubleAnimation(offset, 0.0, TimeSpan.FromMilliseconds(DesignTokens.ContentMs * MotionEngine.AnimationSpeedScale))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        ShelfSlideTransform.BeginAnimation(TranslateTransform.XProperty, slideAnim);
    }

    public void CloseShelf()
    {
        if (!_isOpen) return;
        _isOpen = false;
        Hide();
    }

    public void PrepareForCapture(MonitorInfoModel monitor)
    {
        ApplySizePreset();
        PositionOnMonitor(monitor);
        SyncEmptyState();
        SyncShelfHeaderAndTabs();
        ShelfSlideTransform.X = 0;
        Opacity = 1.0;
    }

    public static (double WidthDip, double HeightDip) ResolveDimensionsForPreset(string preset) =>
        preset?.Trim().ToLowerInvariant() switch
        {
            "compact" => (284.0, 440.0),
            "large" => (390.0, 640.0),
            _ => (332.0, 540.0)
        };

    public static (int X, int Y, int W, int H) ComputePhysicalBounds(
        MonitorInfoModel monitor,
        string edge,
        string verticalAnchor,
        double widthDip,
        double heightDip)
    {
        int wPx = (int)Math.Round(widthDip * monitor.ScaleX);
        int hPx = Math.Min(monitor.WorkHeight - 16, (int)Math.Round(heightDip * monitor.ScaleY));
        int xPx = string.Equals(edge, "Left", StringComparison.OrdinalIgnoreCase)
            ? monitor.WorkLeft + 6
            : monitor.WorkLeft + Math.Max(0, monitor.WorkWidth - wPx - 6);

        int yPx = verticalAnchor?.Trim().ToLowerInvariant() switch
        {
            "top" => monitor.WorkTop + 12,
            "bottom" => monitor.WorkTop + Math.Max(12, monitor.WorkHeight - hPx - 12),
            _ => monitor.WorkTop + Math.Max(0, (monitor.WorkHeight - hPx) / 2)
        };
        return (xPx, yPx, wPx, hPx);
    }

    private void ApplySizePreset()
    {
        var (w, h) = ResolveDimensionsForPreset(_sizePreset);
        Width = w;
        Height = h;
    }

    private void PositionOnMonitor(MonitorInfoModel monitor)
    {
        var (xPx, yPx, wPx, hPx) = ComputePhysicalBounds(monitor, _edge, _verticalAnchor, Width, Height);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.MoveWindowPhysicalPixels(hwnd, xPx, yPx, wPx, hPx, resize: true, activate: false);
        }
        else
        {
            Left = _edge == "Left" ? monitor.WorkDipLeft + 6 : monitor.WorkDipLeft + Math.Max(0, monitor.WorkDipWidth - Width - 6);
            Top = _verticalAnchor.Equals("Top", StringComparison.OrdinalIgnoreCase)
                ? monitor.WorkDipTop + 12
                : _verticalAnchor.Equals("Bottom", StringComparison.OrdinalIgnoreCase)
                    ? monitor.WorkDipTop + Math.Max(12, monitor.WorkDipHeight - Height - 12)
                    : monitor.WorkDipTop + Math.Max(0, (monitor.WorkDipHeight - Height) / 2.0);
        }
    }

    private void RefreshLocalizedLabels()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        BtnSelectAll.Content = tr ? "Tümü" : "All";
        BtnClearShelf.Content = tr ? "Temizle" : "Clear";
        BtnPinShelf.ToolTip = tr ? "Aktif rafı sabitle (kalıcı / geçici)" : "Pin active shelf (pinned / temporary)";
        BtnAddShelf.ToolTip = tr ? "Yeni raf oluştur" : "Create new shelf";
        BtnRemoveShelf.ToolTip = tr ? "Aktif rafı kapat (dosyalar silinmez)" : "Close active shelf (files untouched)";
        EmptyTitleText.Text = tr ? "Dosya, klasör, metin veya URL bırak" : "Drop files, folders, text, or URLs";
        EmptySubText.Text = tr
            ? "Yalnızca referans tutulur · Orijinal dosyalar taşınmaz veya silinmez"
            : "Reference-only staging · Original files are never moved or deleted";
        UpdateFooterStatus();
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncEmptyState();
        UpdateFooterStatus();
    }

    private void OnActiveShelfChanged(ShelfCollection shelf)
    {
        _selectionAnchor = null;
        SyncEmptyState();
        SyncShelfHeaderAndTabs();
    }

    private void SyncShelfHeaderAndTabs()
    {
        bool pinned = _service.ActiveShelf.IsPinnedShelf;
        BtnPinShelf.Foreground = pinned
            ? (Brush)FindResource("AccentBrush")
            : (Brush)FindResource("SecondaryBrush");
        BtnRemoveShelf.IsEnabled = _service.Shelves.Count > 1;
        BtnAddShelf.IsEnabled = _service.Shelves.Count < ShelfService.MaxShelves;
        UpdateFooterStatus();
    }

    private void SyncEmptyState()
    {
        int count = _service.Items.Count;
        ShelfCountBadge.Text = count.ToString();
        EmptyDropCue.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateFooterStatus()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        int sel = _service.Items.Count(i => i.IsSelected);
        string shelfKind = _service.ActiveShelf.IsPinnedShelf
            ? (tr ? "Sabit Raf" : "Pinned Shelf")
            : (tr ? "Geçici Raf" : "Temp Shelf");
        if (sel > 1)
        {
            FooterHintText.Text = tr
                ? $"{sel} öğe seçili · Toplu sürükle (FileDrop kopya)"
                : $"{sel} selected · Batch drag out (FileDrop copy)";
        }
        else
        {
            FooterHintText.Text = tr
                ? $"{shelfKind} · Sürükleyerek başka uygulamaya bırak"
                : $"{shelfKind} · Drag out to Explorer, browser, or apps";
        }
    }

    // --- Drag-In & Batch Drag-Out ---

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) ||
            e.Data.GetDataPresent(DataFormats.UnicodeText) ||
            e.Data.GetDataPresent(DataFormats.Text))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _service.AddPaths(files);
            e.Handled = true;
            return;
        }

        if (e.Data.GetDataPresent(DataFormats.UnicodeText) && e.Data.GetData(DataFormats.UnicodeText) is string text)
        {
            _service.AddTextOrUrl(text);
            e.Handled = true;
        }
    }

    private void ShelfItem_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ShelfItem item }) return;
        _dragStart = e.GetPosition(this);
        _dragCandidate = item;

        if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift && _selectionAnchor is not null)
        {
            _service.SelectRange(_selectionAnchor, item);
        }
        else if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            item.IsSelected = !item.IsSelected;
            _selectionAnchor = item;
        }
        else if (!item.IsSelected)
        {
            _service.SelectAll(false);
            item.IsSelected = true;
            _selectionAnchor = item;
        }
        UpdateFooterStatus();
    }

    private void ShelfItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is null) return;
        Point cur = e.GetPosition(this);
        if (Math.Abs(cur.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(cur.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var targets = _service.GetDragTargets(_dragCandidate);
        _dragCandidate = null;
        var data = _service.CreateDragDataObject(targets);
        if (data is not null)
        {
            // Strictly Copy/Link — never DragDropEffects.Move so original files stay untouched
            DragDrop.DoDragDrop(this, data, DragDropEffects.Copy | DragDropEffects.Link);
        }
    }

    private void BtnShelfTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ShelfCollection shelf })
            _service.SwitchShelf(shelf.Id);
    }

    private void BtnAddShelf_Click(object sender, RoutedEventArgs e)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        string name = tr ? $"Raf {_service.Shelves.Count + 1}" : $"Shelf {_service.Shelves.Count + 1}";
        _service.CreateShelf(name, isPinnedShelf: false, activate: true);
    }

    private void BtnPinActiveShelf_Click(object sender, RoutedEventArgs e)
    {
        _service.ToggleShelfPinned(_service.ActiveShelfId);
    }

    private void BtnRemoveActiveShelf_Click(object sender, RoutedEventArgs e)
    {
        _service.RemoveShelf(_service.ActiveShelfId);
    }

    private void BtnPinItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: ShelfItem item }) _service.TogglePin(item.Id);
    }

    private void BtnRemoveItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: ShelfItem item }) _service.RemoveItem(item.Id);
    }

    private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
    {
        bool anyUnselected = _service.Items.Any(i => !i.IsSelected);
        _service.SelectAll(anyUnselected);
        UpdateFooterStatus();
    }

    private void BtnClearShelf_Click(object sender, RoutedEventArgs e)
    {
        _service.Clear(includePinned: false);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseShelf();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseShelf();
        }
        else if (e.Key == Key.A && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            _service.SelectAll(true);
            UpdateFooterStatus();
        }
        else if (e.Key == Key.Delete)
        {
            e.Handled = true;
            var toRemove = _service.Items.Where(i => i.IsSelected).Select(i => i.Id).ToList();
            foreach (string id in toRemove) _service.RemoveItem(id);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _service.Items.CollectionChanged -= OnItemsChanged;
        _service.ShelvesChanged -= SyncShelfHeaderAndTabs;
        _service.ActiveShelfChanged -= OnActiveShelfChanged;
        LocalizationService.Instance.LanguageChanged -= RefreshLocalizedLabels;
        base.OnClosed(e);
    }
}
