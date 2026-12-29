using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.AppDock;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.AppDock;

/// <summary>
/// Optional standalone IK4RUS Dock evolved from AppDockWidgetView.
/// Strictly disabled by default, fully reversible, shares `WindowTrackerService` & `AppDockStore`,
/// supports 4 screen edges, multi-monitor placement, magnification, auto-hide, fullscreen suppression,
/// drag reorder of pinned items, multi-window selection flyout, and explicit file drop onto app icons.
/// NEVER replaces, hides, or kills Windows Explorer/taskbar.
/// </summary>
public partial class StandaloneDockWindow : Window
{
    private const string DragPinnedItemFormat = "IK4RUS_DOCK_PINNED_ID";

    private readonly AppDockStore _store;
    private readonly WindowTrackerService _tracker;
    private readonly MonitorService _monitorService;
    private StandaloneDockConfig _config = new();
    private IDisposable? _trackerSub;
    private List<DockItemViewModel> _items = [];
    private int? _hoveredIndex;
    private string? _expandedPickerItemId;
    private bool _autoHideCollapsed;
    private bool _fullscreenSuppressed;
    private bool _isCaptureMode;
    private Point _dragStartPoint;
    private string? _draggingPinnedId;

    public event Action<TrackedWindowInfo>? PinToPipRequested;
    public event Action? OpenSettingsRequested;
    public event Action? OpenAppSwitcherRequested;
    public event Action<string>? StatusNotificationRequested;
    public event Action<IntPtr, int, int>? WindowPeekHoverRequested;
    public event Action? WindowPeekHoverEnded;

    public StandaloneDockConfig Config => _config;
    public IReadOnlyList<DockItemViewModel> CurrentItems => _items;
    public bool IsFullscreenSuppressed => _fullscreenSuppressed;
    public bool IsAutoHideCollapsed => _autoHideCollapsed;
    public bool IsWindowPickerOpen => WindowPickerFlyout.Visibility == Visibility.Visible;

    public StandaloneDockWindow(
        AppDockStore store,
        WindowTrackerService tracker,
        MonitorService monitorService)
    {
        InitializeComponent();
        _store = store;
        _tracker = tracker;
        _monitorService = monitorService;

        _store.EntriesChanged += OnStoreEntriesChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        SourceInitialized += OnSourceInitialized;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: true);
    }

    public void ApplyConfig(StandaloneDockConfig config)
    {
        _config = config.Normalize();
        DockItemsPanel.Orientation = _config.Edge is DockEdge.Left or DockEdge.Right
            ? Orientation.Vertical
            : Orientation.Horizontal;

        ApplyMaterialVisual();

        if (!_config.Enabled)
        {
            HideDock();
            return;
        }

        _autoHideCollapsed = _config.AutoHide;
        EnsureStarted();
        RebuildItems();
        if (!_fullscreenSuppressed && !_isCaptureMode)
        {
            if (!IsVisible) Show();
            RepositionToEdge();
        }
    }

    public void SetFullscreenSuppressed(bool isFullscreen)
    {
        _fullscreenSuppressed = _config.HideInFullscreen && isFullscreen;
        if (_isCaptureMode || !_config.Enabled) return;

        if (_fullscreenSuppressed)
        {
            if (IsVisible) Hide();
        }
        else
        {
            if (!IsVisible) Show();
            RepositionToEdge();
        }
    }

    public void HideDock()
    {
        _trackerSub?.Dispose();
        _trackerSub = null;
        WindowPickerFlyout.Visibility = Visibility.Collapsed;
        _expandedPickerItemId = null;
        if (IsVisible) Hide();
    }

    private void EnsureStarted()
    {
        if (_isCaptureMode) return;
        _trackerSub ??= _tracker.Subscribe(OnTrackerWindowsChanged);
        _tracker.RefreshSnapshot();
    }

    private void ApplyMaterialVisual()
    {
        DockShell.Opacity = _config.Opacity;
        DockShell.CornerRadius = new CornerRadius(_config.Material == DockMaterialStyle.Smoked ? 14 : 18);
        if (_config.Material == DockMaterialStyle.Acrylic)
        {
            DockShell.BorderThickness = new Thickness(1.2);
        }
        else
        {
            DockShell.BorderThickness = new Thickness(1);
        }
    }

    private void OnStoreEntriesChanged()
    {
        if (!_config.Enabled && !_isCaptureMode) return;
        Dispatcher.BeginInvoke(() =>
        {
            RebuildItems();
            if (IsVisible && !_isCaptureMode) RepositionToEdge();
        });
    }

    private void OnTrackerWindowsChanged(IReadOnlyList<TrackedWindowInfo> _)
    {
        if (!_config.Enabled || _isCaptureMode) return;
        Dispatcher.BeginInvoke(() =>
        {
            RebuildItems();
            if (IsVisible) RepositionToEdge();
        });
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(RebuildItems);

    public void RebuildItems()
    {
        var pinned = _store.Entries;
        var running = _tracker.GetCachedSnapshot();
        _items = StandaloneDockCoordinator.BuildDockItems(pinned, running, _config.ShowRunningApps).ToList();

        DockItemsPanel.Children.Clear();
        bool isVertical = _config.Edge is DockEdge.Left or DockEdge.Right;
        bool addedRunningSeparator = false;

        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            if (!item.IsPinned && !addedRunningSeparator && _items.Any(x => x.IsPinned))
            {
                addedRunningSeparator = true;
                DockItemsPanel.Children.Add(MakeDivider(isVertical));
            }
            DockItemsPanel.Children.Add(MakeDockButton(item, i, isVertical));
        }

        // Trailing quick switcher & settings utility button
        if (_items.Count > 0)
            DockItemsPanel.Children.Add(MakeDivider(isVertical));

        DockItemsPanel.Children.Add(MakeUtilityButton(
            glyph: "⧉",
            tooltip: LocalizationService.Instance.IsTurkish ? "Uygulama Değiştirici 2.0" : "App Switcher 2.0",
            onClick: () => OpenAppSwitcherRequested?.Invoke()));

        if (!string.IsNullOrWhiteSpace(_expandedPickerItemId))
        {
            var expanded = _items.FirstOrDefault(x => x.ItemId == _expandedPickerItemId && x.RunningWindows.Count > 0);
            if (expanded is not null) ShowWindowPicker(expanded);
            else CloseWindowPicker();
        }
    }

    private UIElement MakeDivider(bool isVertical)
    {
        return new Border
        {
            Width = isVertical ? Math.Max(22, _config.IconSizeDip * 0.6) : 1,
            Height = isVertical ? 1 : Math.Max(22, _config.IconSizeDip * 0.6),
            Background = TryFindResource("HairlineSubtleBrush") as Brush ?? Brushes.Gray,
            Margin = isVertical ? new Thickness(0, 5, 0, 5) : new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Opacity = 0.75
        };
    }

    private UIElement MakeUtilityButton(string glyph, string tooltip, Action onClick)
    {
        double size = Math.Max(30, _config.IconSizeDip * 0.78);
        var btn = new Button
        {
            Content = glyph,
            ToolTip = tooltip,
            Width = size,
            Height = size,
            FontSize = 14,
            Padding = new Thickness(0),
            Margin = new Thickness(3),
            Style = TryFindResource("GhostButtonStyle") as Style
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private UIElement MakeDockButton(DockItemViewModel item, int index, bool isVertical)
    {
        double baseSize = _config.IconSizeDip;
        double magScale = StandaloneDockCoordinator.ComputeMagnificationScale(
            index, _hoveredIndex, _config.MagnificationEnabled, _config.MagnificationScale, _config.ReduceMotion);

        var outer = new StackPanel
        {
            Orientation = isVertical ? Orientation.Horizontal : Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3),
            Tag = item
        };

        var tile = new Border
        {
            Width = baseSize,
            Height = baseSize,
            CornerRadius = new CornerRadius(Math.Round(baseSize * 0.27)),
            Background = item.IsActive
                ? (TryFindResource("AccentWashBrush") as Brush ?? Brushes.DarkGreen)
                : (TryFindResource("ElevatedBrush") as Brush ?? Brushes.DimGray),
            BorderBrush = item.IsActive
                ? (TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen)
                : (TryFindResource("HairlineSubtleBrush") as Brush ?? Brushes.Gray),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            AllowDrop = true,
            ToolTip = BuildItemTooltip(item),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(magScale, magScale)
        };

        var tileGrid = new Grid();
        var iconImg = new Image
        {
            Width = Math.Round(baseSize * 0.62),
            Height = Math.Round(baseSize * 0.62),
            Stretch = Stretch.Uniform
        };
        var monogram = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(item.DisplayName) ? "A" : item.DisplayName[..1].ToUpperInvariant(),
            FontFamily = TryFindResource("FontPrimary") as FontFamily,
            FontSize = Math.Round(baseSize * 0.36),
            FontWeight = FontWeights.SemiBold,
            Foreground = TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        tileGrid.Children.Add(monogram);
        tileGrid.Children.Add(iconImg);

        // Multi-window count pill badge
        if (item.WindowCount > 1)
        {
            var badge = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -3, -3, 0),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(4, 0, 4, 0),
                Background = TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen,
                Child = new TextBlock
                {
                    Text = item.WindowCount.ToString(),
                    FontSize = 9,
                    FontWeight = FontWeights.Bold,
                    FontFamily = TryFindResource("FontMono") as FontFamily,
                    Foreground = TryFindResource("BackgroundBrush") as Brush ?? Brushes.Black
                }
            };
            tileGrid.Children.Add(badge);
        }

        tile.Child = tileGrid;

        // Async high-res shell icon lookup
        if (!string.IsNullOrWhiteSpace(item.TargetPath))
        {
            if (IconExtractor.TryGetCached(item.TargetPath, 64, out var cached) && cached is not null)
            {
                iconImg.Source = cached;
                monogram.Visibility = Visibility.Collapsed;
            }
            else if (!_isCaptureMode)
            {
                _ = IconExtractor.GetIconAsync(item.TargetPath, 64).ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result is not null)
                    {
                        Dispatcher.BeginInvoke(() =>
                        {
                            iconImg.Source = t.Result;
                            monogram.Visibility = Visibility.Collapsed;
                        });
                    }
                }, TaskScheduler.Default);
            }
        }

        // Running / Active indicator dot
        var dot = new Ellipse
        {
            Width = item.IsActive ? 7 : 5,
            Height = item.IsActive ? 7 : 5,
            Margin = isVertical ? new Thickness(4, 0, 0, 0) : new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Fill = item.IsActive
                ? (TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen)
                : (TryFindResource("SecondaryTextBrush") as Brush ?? Brushes.LightGray),
            Visibility = item.IsRunning ? Visibility.Visible : Visibility.Hidden
        };

        // Interactions
        int capturedIndex = index;
        tile.MouseEnter += (_, _) =>
        {
            _hoveredIndex = capturedIndex;
            UpdateMagnificationVisuals();
            if (item.RunningWindows.Count > 0 && !_isCaptureMode)
            {
                try
                {
                    var pt = tile.PointToScreen(new Point(tile.ActualWidth / 2.0, tile.ActualHeight / 2.0));
                    WindowPeekHoverRequested?.Invoke(item.RunningWindows[0].Hwnd, (int)Math.Round(pt.X), (int)Math.Round(pt.Y));
                }
                catch { }
            }
        };
        tile.MouseLeave += (_, _) =>
        {
            if (_hoveredIndex == capturedIndex)
            {
                _hoveredIndex = null;
                UpdateMagnificationVisuals();
            }
            WindowPeekHoverEnded?.Invoke();
        };

        tile.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _dragStartPoint = e.GetPosition(this);
            _draggingPinnedId = item.PinnedEntryId;
        };

        tile.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || string.IsNullOrWhiteSpace(_draggingPinnedId))
                return;
            var pos = e.GetPosition(this);
            if (Math.Abs(pos.X - _dragStartPoint.X) > SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(pos.Y - _dragStartPoint.Y) > SystemParameters.MinimumVerticalDragDistance)
            {
                var data = new DataObject(DragPinnedItemFormat, _draggingPinnedId);
                _draggingPinnedId = null;
                try { DragDrop.DoDragDrop(tile, data, DragDropEffects.Move); } catch { }
            }
        };

        tile.MouseLeftButtonUp += (_, _) => HandleItemActivate(item);

        // Explicit File Drop onto target app icon + Pinned Item Reorder Drop
        tile.DragOver += (_, e) =>
        {
            if (e.Data.GetDataPresent(DragPinnedItemFormat) && item.IsPinned)
            {
                e.Effects = DragDropEffects.Move;
                e.Handled = true;
            }
            else if (e.Data.GetDataPresent(DataFormats.FileDrop) && !string.IsNullOrWhiteSpace(item.TargetPath))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        };

        tile.Drop += (_, e) =>
        {
            if (e.Data.GetDataPresent(DragPinnedItemFormat) && item.IsPinned && item.PinnedEntryId is not null)
            {
                string? sourceId = e.Data.GetData(DragPinnedItemFormat) as string;
                if (!string.IsNullOrWhiteSpace(sourceId) && sourceId != item.PinnedEntryId)
                {
                    ReorderPinnedById(sourceId, item.PinnedEntryId);
                }
                e.Handled = true;
                return;
            }

            if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
                e.Data.GetData(DataFormats.FileDrop) is string[] droppedFiles &&
                droppedFiles.Length > 0)
            {
                HandleFileDropOnItem(item, droppedFiles);
                e.Handled = true;
            }
        };

        tile.ContextMenu = BuildItemContextMenu(item);

        outer.Children.Add(tile);
        outer.Children.Add(dot);
        return outer;
    }

    private static string BuildItemTooltip(DockItemViewModel item)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        if (item.WindowCount > 1)
            return tr ? $"{item.DisplayName} ({item.WindowCount} pencere)" : $"{item.DisplayName} ({item.WindowCount} windows)";
        if (item.WindowCount == 1)
            return $"{item.DisplayName} — {item.RunningWindows[0].Title}";
        return item.DisplayName;
    }

    private ContextMenu BuildItemContextMenu(DockItemViewModel item)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var menu = new ContextMenu();

        var mFocus = new MenuItem { Header = item.IsRunning ? (tr ? "Pencereye Odaklan" : "Focus Window") : (tr ? "Uygulamayı Başlat" : "Launch App") };
        mFocus.Click += (_, _) => HandleItemActivate(item);
        menu.Items.Add(mFocus);

        if (item.RunningWindows.Count > 0)
        {
            var primaryWin = item.RunningWindows[0];
            if (item.HasMultipleWindows)
            {
                var mPick = new MenuItem { Header = tr ? $"Pencereleri Seç ({item.WindowCount})" : $"Select Window ({item.WindowCount})" };
                mPick.Click += (_, _) => ShowWindowPicker(item);
                menu.Items.Add(mPick);
            }

            var mMove = new MenuItem { Header = tr ? "Diğer Monitöre Taşı" : "Move to Next Monitor" };
            mMove.Click += (_, _) => _tracker.MoveWindowToNextMonitor(primaryWin.Hwnd);
            menu.Items.Add(mMove);

            if (!primaryWin.IsProtectedContent)
            {
                var mPip = new MenuItem { Header = "Universal PiP" };
                mPip.Click += (_, _) => PinToPipRequested?.Invoke(primaryWin);
                menu.Items.Add(mPip);
            }

            var mMin = new MenuItem { Header = tr ? "Küçült" : "Minimize" };
            mMin.Click += (_, _) => _tracker.MinimizeWindow(primaryWin.Hwnd);
            menu.Items.Add(mMin);

            var mClose = new MenuItem { Header = tr ? "Pencereyi Kapat" : "Close Window" };
            mClose.Click += (_, _) => _tracker.RequestCloseWindow(primaryWin.Hwnd);
            menu.Items.Add(mClose);
        }

        menu.Items.Add(new Separator());

        if (item.IsPinned && item.PinnedEntryId is not null)
        {
            var mUnpin = new MenuItem { Header = tr ? "Dock'tan Kaldır" : "Unpin from Dock" };
            mUnpin.Click += (_, _) => _store.Remove(item.PinnedEntryId);
            menu.Items.Add(mUnpin);
        }
        else if (!string.IsNullOrWhiteSpace(item.TargetPath))
        {
            var mPin = new MenuItem { Header = tr ? "Dock'a Sabitle" : "Pin to Dock" };
            mPin.Click += (_, _) => _store.AddFromPath(item.TargetPath);
            menu.Items.Add(mPin);
        }

        var mSettings = new MenuItem { Header = tr ? "Dock Ayarları..." : "Dock Settings..." };
        mSettings.Click += (_, _) => OpenSettingsRequested?.Invoke();
        menu.Items.Add(mSettings);

        return menu;
    }

    public bool HandleItemActivate(DockItemViewModel item)
    {
        if (item.WindowCount > 1)
        {
            if (_expandedPickerItemId == item.ItemId && IsWindowPickerOpen)
                CloseWindowPicker();
            else
                ShowWindowPicker(item);
            return true;
        }

        CloseWindowPicker();
        if (item.WindowCount == 1)
        {
            return _tracker.ActivateWindow(item.RunningWindows[0].Hwnd);
        }

        if (!string.IsNullOrWhiteSpace(item.TargetPath))
        {
            return _tracker.LaunchWithFiles(item.TargetPath, []);
        }

        return false;
    }

    public bool HandleFileDropOnItem(DockItemViewModel item, IReadOnlyList<string> filePaths)
    {
        if (string.IsNullOrWhiteSpace(item.TargetPath) || filePaths.Count == 0)
            return false;

        bool ok = _tracker.LaunchWithFiles(item.TargetPath, filePaths);
        if (ok)
        {
            StatusNotificationRequested?.Invoke(
                LocalizationService.Instance.IsTurkish
                    ? $"{filePaths.Count} dosya {item.DisplayName} ile açıldı"
                    : $"Opened {filePaths.Count} file(s) with {item.DisplayName}");
        }
        return ok;
    }

    public bool ReorderPinnedById(string sourceId, string targetId)
    {
        var list = _store.Entries;
        int fromIdx = -1, toIdx = -1;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Id.Equals(sourceId, StringComparison.OrdinalIgnoreCase)) fromIdx = i;
            if (list[i].Id.Equals(targetId, StringComparison.OrdinalIgnoreCase)) toIdx = i;
        }
        return fromIdx >= 0 && toIdx >= 0 && _store.Reorder(fromIdx, toIdx);
    }

    public void ShowWindowPicker(DockItemViewModel item)
    {
        _expandedPickerItemId = item.ItemId;
        bool tr = LocalizationService.Instance.IsTurkish;
        PickerHeaderText.Text = $"{item.DisplayName} · {item.WindowCount} " + (tr ? "pencere" : "windows");
        PickerItemsPanel.Children.Clear();

        foreach (var win in item.RunningWindows)
        {
            var capturedWin = win;
            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = TryFindResource("ElevatedBrush") as Brush ?? Brushes.DimGray,
                BorderBrush = win.IsActive
                    ? (TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen)
                    : (TryFindResource("HairlineSubtleBrush") as Brush ?? Brushes.Gray),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 5, 6, 5),
                Margin = new Thickness(0, 2, 0, 2),
                Cursor = Cursors.Hand
            };

            var dock = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(actions, Dock.Right);

            if (!capturedWin.IsProtectedContent)
            {
                var pipBtn = new Button
                {
                    Content = "PiP",
                    FontSize = 9.5,
                    Padding = new Thickness(5, 2, 5, 2),
                    Margin = new Thickness(3, 0, 0, 0),
                    Style = TryFindResource("GhostButtonStyle") as Style
                };
                pipBtn.Click += (_, e) => { e.Handled = true; CloseWindowPicker(); PinToPipRequested?.Invoke(capturedWin); };
                actions.Children.Add(pipBtn);
            }

            var closeBtn = new Button
            {
                Content = "✕",
                FontSize = 9.5,
                Padding = new Thickness(5, 2, 5, 2),
                Margin = new Thickness(3, 0, 0, 0),
                Style = TryFindResource("GhostButtonStyle") as Style
            };
            closeBtn.Click += (_, e) => { e.Handled = true; _tracker.RequestCloseWindow(capturedWin.Hwnd); };
            actions.Children.Add(closeBtn);

            var txtStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            txtStack.Children.Add(new TextBlock
            {
                Text = capturedWin.Title,
                FontSize = 11.5,
                FontWeight = capturedWin.IsActive ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = TryFindResource("TextBrush") as Brush ?? Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 270
            });
            txtStack.Children.Add(new TextBlock
            {
                Text = $"{capturedWin.MonitorLabel} · {capturedWin.WindowState}",
                FontSize = 9.5,
                Foreground = TryFindResource("MutedTextBrush") as Brush ?? Brushes.Gray
            });

            dock.Children.Add(actions);
            dock.Children.Add(txtStack);
            rowBorder.Child = dock;
            rowBorder.MouseLeftButtonUp += (_, _) =>
            {
                _tracker.ActivateWindow(capturedWin.Hwnd);
                CloseWindowPicker();
            };

            PickerItemsPanel.Children.Add(rowBorder);
        }

        WindowPickerFlyout.Visibility = Visibility.Visible;
        if (IsVisible && !_isCaptureMode) RepositionToEdge();
    }

    public void CloseWindowPicker()
    {
        _expandedPickerItemId = null;
        WindowPickerFlyout.Visibility = Visibility.Collapsed;
        if (IsVisible && !_isCaptureMode) RepositionToEdge();
    }

    private void UpdateMagnificationVisuals()
    {
        int itemIdx = 0;
        foreach (UIElement child in DockItemsPanel.Children)
        {
            if (child is StackPanel sp && sp.Tag is DockItemViewModel)
            {
                double scale = StandaloneDockCoordinator.ComputeMagnificationScale(
                    itemIdx, _hoveredIndex, _config.MagnificationEnabled, _config.MagnificationScale, _config.ReduceMotion);
                if (sp.Children.Count > 0 && sp.Children[0] is Border tile && tile.RenderTransform is ScaleTransform st)
                {
                    if (_config.ReduceMotion)
                    {
                        st.ScaleX = scale;
                        st.ScaleY = scale;
                    }
                    else
                    {
                        var anim = new DoubleAnimation(scale, TimeSpan.FromMilliseconds(110))
                        {
                            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
                        };
                        st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                        st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
                    }
                }
                itemIdx++;
            }
        }
    }

    private void RepositionToEdge()
    {
        UpdateLayout();
        var mon = ResolveTargetMonitor();
        double wDip = Math.Max(120, ActualWidth > 0 ? ActualWidth : DesiredSize.Width);
        double hDip = Math.Max(64, ActualHeight > 0 ? ActualHeight : DesiredSize.Height);
        var (x, y, wPx, hPx) = StandaloneDockCoordinator.ComputeDockBoundsPixels(
            mon, _config.Edge, wDip, hDip, _autoHideCollapsed);

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.MoveWindowPhysicalPixels(hwnd, x, y, wPx, hPx, resize: false, activate: false);
        }
    }

    private MonitorInfoModel ResolveTargetMonitor()
    {
        if (!string.IsNullOrWhiteSpace(_config.MonitorDevice))
        {
            var found = _monitorService.GetMonitors().FirstOrDefault(m =>
                string.Equals(m.DeviceName, _config.MonitorDevice, StringComparison.OrdinalIgnoreCase));
            if (found is not null) return found;
        }
        return _monitorService.GetPrimaryMonitor();
    }

    /// <summary>
    /// Controlled synthetic preview setup (no real OS taskbar or user desktop mutation).
    /// </summary>
    public void PrepareForCapture(StandaloneDockConfig config, bool expandFirstMultiWindow = true)
    {
        _isCaptureMode = true;
        _config = config.Normalize();
        DockItemsPanel.Orientation = _config.Edge is DockEdge.Left or DockEdge.Right
            ? Orientation.Vertical
            : Orientation.Horizontal;
        ApplyMaterialVisual();
        RebuildItems();
        if (expandFirstMultiWindow)
        {
            var multi = _items.FirstOrDefault(x => x.HasMultipleWindows);
            if (multi is not null) ShowWindowPicker(multi);
        }
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_config.AutoHide && _autoHideCollapsed)
        {
            _autoHideCollapsed = false;
            RepositionToEdge();
        }
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        _hoveredIndex = null;
        UpdateMagnificationVisuals();
        if (_config.AutoHide && !_autoHideCollapsed && !IsWindowPickerOpen)
        {
            _autoHideCollapsed = true;
            RepositionToEdge();
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        // Dropping .exe or .lnk onto the dock pill background pins the app to the dock
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            int added = 0;
            foreach (string f in files.Take(6))
            {
                string ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
                if (ext is ".exe" or ".lnk" or ".appref-ms")
                {
                    _store.AddFromPath(f);
                    added++;
                }
            }
            if (added > 0)
            {
                StatusNotificationRequested?.Invoke(
                    LocalizationService.Instance.IsTurkish
                        ? $"{added} uygulama Dock'a sabitlendi"
                        : $"Pinned {added} app(s) to Dock");
            }
            e.Handled = true;
        }
    }

    private void BtnClosePicker_Click(object sender, RoutedEventArgs e) => CloseWindowPicker();

    protected override void OnClosed(EventArgs e)
    {
        _store.EntriesChanged -= OnStoreEntriesChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        _trackerSub?.Dispose();
        _trackerSub = null;
        base.OnClosed(e);
    }
}
