using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Switcher;

public enum SwitcherGroupMode
{
    Mru,
    Monitor,
    App
}

public partial class AppSwitcherWindow : Window
{
    private readonly WindowTrackerService _tracker;
    private readonly MonitorService _monitorService;
    private readonly DwmThumbnailSession _dwmThumbnail;
    private IDisposable? _trackerSub;
    private List<TrackedWindowInfo> _filteredWindows = [];
    private SwitcherGroupMode _groupMode = SwitcherGroupMode.Mru;
    private string? _monitorFilterDevice;
    private IntPtr _selectedHwnd = IntPtr.Zero;
    private bool _isCaptureMode;
    private bool _reduceMotion;

    public event Action<TrackedWindowInfo>? PinToPipRequested;
    public event Action<string>? StatusNotificationRequested;

    public SwitcherGroupMode GroupMode => _groupMode;
    public int DisplayedWindowCount => _filteredWindows.Count;
    public TrackedWindowInfo? SelectedWindow => _filteredWindows.FirstOrDefault(w => w.Hwnd == _selectedHwnd);
    public bool IsLiveDwmThumbnailBound => _dwmThumbnail.IsActive;

    public AppSwitcherWindow(
        WindowTrackerService tracker,
        MonitorService monitorService,
        IDwmThumbnailBackend? dwmBackend = null,
        DesktopLayoutMemoryService? layoutMemory = null)
    {
        InitializeComponent();
        _tracker = tracker;
        _monitorService = monitorService;
        _dwmThumbnail = new DwmThumbnailSession(dwmBackend);
        AttachLayoutMemory(layoutMemory);
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        ApplyLocalization();
    }

    public void Configure(double panelOpacity, bool reduceMotion)
    {
        _reduceMotion = reduceMotion;
        SwitcherRoot.Opacity = Math.Clamp(panelOpacity, 0.72, 1.0);
    }

    public void Toggle(MonitorInfoModel targetMonitor)
    {
        if (IsVisible)
        {
            HideSwitcher();
            return;
        }
        ShowOnMonitor(targetMonitor);
    }

    public void ShowOnMonitor(MonitorInfoModel targetMonitor)
    {
        _isCaptureMode = false;
        _trackerSub ??= _tracker.Subscribe(OnTrackerWindowsUpdated);
        _tracker.RefreshSnapshot();

        SearchBox.Text = string.Empty;
        _monitorFilterDevice = null;
        RebuildMonitorFilterChips();
        RebuildWindowList();

        PositionOnMonitor(targetMonitor);
        ApplyLocalization();

        Opacity = _reduceMotion ? 1.0 : 0.0;
        Show();
        Activate();
        SearchBox.Focus();

        if (!_reduceMotion)
        {
            var anim = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, anim);
        }

        UpdateLiveThumbnailForSelection();
    }

    public void HideSwitcher()
    {
        _dwmThumbnail.Unbind();
        _trackerSub?.Dispose();
        _trackerSub = null;
        if (IsVisible) Hide();
    }

    public void SetGroupMode(SwitcherGroupMode mode)
    {
        _groupMode = mode;
        UpdateGroupButtonStyles();
        RebuildWindowList();
    }

    public void SetMonitorFilter(string? monitorDevice)
    {
        _monitorFilterDevice = string.IsNullOrWhiteSpace(monitorDevice) ? null : monitorDevice;
        RebuildMonitorFilterChips();
        RebuildWindowList();
    }

    public void SetSearchQuery(string query)
    {
        SearchBox.Text = query;
    }

    public void SelectWindow(IntPtr hwnd)
    {
        _selectedHwnd = hwnd;
        RebuildWindowList();
        UpdateLiveThumbnailForSelection();
    }

    public bool ExecuteFocusSelected()
    {
        var sel = SelectedWindow;
        if (sel is null) return false;
        bool ok = _tracker.ActivateWindow(sel.Hwnd);
        if (ok && !_isCaptureMode) HideSwitcher();
        return ok;
    }

    public bool ExecuteMinimizeSelected()
    {
        var sel = SelectedWindow;
        if (sel is null) return false;
        bool ok = _tracker.MinimizeWindow(sel.Hwnd);
        if (ok) RebuildWindowList();
        return ok;
    }

    public bool ExecuteToggleMaximizeSelected()
    {
        var sel = SelectedWindow;
        if (sel is null) return false;
        bool ok = _tracker.ToggleMaximizeWindow(sel.Hwnd);
        if (ok) RebuildWindowList();
        return ok;
    }

    public bool ExecuteMoveToNextMonitorSelected()
    {
        var sel = SelectedWindow;
        if (sel is null) return false;
        bool ok = _tracker.MoveWindowToNextMonitor(sel.Hwnd);
        if (ok)
        {
            RebuildWindowList();
            StatusNotificationRequested?.Invoke(
                LocalizationService.Instance.IsTurkish
                    ? $"{sel.DisplayAppName} diğer monitöre taşındı"
                    : $"Moved {sel.DisplayAppName} to next monitor");
        }
        return ok;
    }

    public bool ExecuteCloseSelected()
    {
        var sel = SelectedWindow;
        if (sel is null) return false;
        bool ok = _tracker.RequestCloseWindow(sel.Hwnd);
        if (ok) RebuildWindowList();
        return ok;
    }

    public bool ExecutePinToPipSelected()
    {
        var sel = SelectedWindow;
        if (sel is null) return false;
        PinToPipRequested?.Invoke(sel);
        if (!_isCaptureMode) HideSwitcher();
        return true;
    }

    /// <summary>
    /// Controlled synthetic preview setup (NEVER enumerates or captures real user desktop windows).
    /// </summary>
    public void PrepareForCapture(SwitcherGroupMode mode = SwitcherGroupMode.Monitor, int selectedIndex = 0)
    {
        _isCaptureMode = true;
        _groupMode = mode;
        _monitorFilterDevice = null;
        ApplyLocalization();
        UpdateGroupButtonStyles();
        RebuildMonitorFilterChips();
        RebuildWindowList();
        if (_filteredWindows.Count > 0)
        {
            int idx = Math.Clamp(selectedIndex, 0, _filteredWindows.Count - 1);
            _selectedHwnd = _filteredWindows[idx].Hwnd;
            RebuildWindowList();
            UpdatePreviewPanel(_filteredWindows[idx]);
        }
    }

    private void OnTrackerWindowsUpdated(IReadOnlyList<TrackedWindowInfo> _)
    {
        if (!IsVisible || _isCaptureMode) return;
        Dispatcher.BeginInvoke(() =>
        {
            RebuildMonitorFilterChips();
            RebuildWindowList();
            UpdateLiveThumbnailForSelection();
        });
    }

    private void PositionOnMonitor(MonitorInfoModel mon)
    {
        double dpiScale = mon.DpiX / 96.0;
        if (dpiScale <= 0) dpiScale = 1.0;
        double workLeftDip = mon.WorkLeft / dpiScale;
        double workTopDip = mon.WorkTop / dpiScale;
        double workWidthDip = mon.WorkWidth / dpiScale;
        double workHeightDip = mon.WorkHeight / dpiScale;

        Left = workLeftDip + Math.Max(0, (workWidthDip - Width) / 2.0);
        Top = workTopDip + Math.Max(0, (workHeightDip - Height) / 2.0);
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(ApplyLocalization);

    private void ApplyLocalization()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        LayoutButton.Content = tr ? "Düzenler ▾" : "Layouts ▾";
        UpdateLayoutButtonVisibility();
        TitleText.Text = tr ? "Uygulama Değiştirici 2.0" : "App Switcher 2.0";
        AltTabSafeBadge.Text = tr ? "Windows Alt+Tab Korunur" : "Windows Alt+Tab Preserved";
        SearchPlaceholder.Text = tr
            ? "Açık pencerelerde, uygulamalarda, monitörlerde ara..."
            : "Search open windows, apps, monitors...";
        BtnGroupMru.Content = tr ? "Son Kullanılan (MRU)" : "Recent (MRU)";
        BtnGroupMonitor.Content = tr ? "Monitöre Göre" : "By Monitor";
        BtnGroupApp.Content = tr ? "Uygulamaya Göre" : "By App";
        BtnActionFocus.Content = tr ? "Odakla (Enter)" : "Focus (Enter)";
        BtnActionMoveMonitor.Content = tr ? "Diğer Monitöre Taşı" : "Move Monitor";
        BtnActionMinimize.Content = tr ? "Küçült" : "Minimize";
        BtnActionMaximize.Content = tr ? "Büyüt / Geri Al" : "Max / Restore";
        BtnActionPip.Content = "Universal PiP";
        BtnActionClose.Content = tr ? "Kapat" : "Close";
        FooterHintText.Text = tr
            ? "↑/↓ Gezin · Enter Odakla · Ctrl+M Monitör · Ctrl+N Küçült · Ctrl+P PiP · Del Kapat · Esc Çık"
            : "↑/↓ Navigate · Enter Focus · Ctrl+M Move Monitor · Ctrl+N Min · Ctrl+P PiP · Del Close · Esc Exit";
        UpdateGroupButtonStyles();
    }

    private void UpdateGroupButtonStyles()
    {
        var activeStyle = TryFindResource("SurfaceButtonStyle") as Style;
        var ghostStyle = TryFindResource("GhostButtonStyle") as Style;
        BtnGroupMru.Style = _groupMode == SwitcherGroupMode.Mru ? activeStyle : ghostStyle;
        BtnGroupMonitor.Style = _groupMode == SwitcherGroupMode.Monitor ? activeStyle : ghostStyle;
        BtnGroupApp.Style = _groupMode == SwitcherGroupMode.App ? activeStyle : ghostStyle;
    }

    private void RebuildMonitorFilterChips()
    {
        MonitorFilterBar.Children.Clear();
        bool tr = LocalizationService.Instance.IsTurkish;
        var allWindows = _tracker.GetCachedSnapshot();
        var monitors = allWindows
            .GroupBy(w => w.MonitorDeviceName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Min(x => x.MonitorIndex))
            .Select(g => (Device: g.Key, Label: g.First().MonitorLabel, Count: g.Count()))
            .ToList();

        if (monitors.Count <= 1) return;

        var allBtn = new Button
        {
            Content = tr ? $"Tümü ({allWindows.Count})" : $"All ({allWindows.Count})",
            FontSize = 10,
            Padding = new Thickness(7, 3, 7, 3),
            Margin = new Thickness(4, 0, 0, 0),
            Style = TryFindResource(_monitorFilterDevice is null ? "SurfaceButtonStyle" : "GhostButtonStyle") as Style
        };
        allBtn.Click += (_, _) => SetMonitorFilter(null);
        MonitorFilterBar.Children.Add(allBtn);

        foreach (var m in monitors)
        {
            string dev = m.Device;
            bool selected = string.Equals(_monitorFilterDevice, dev, StringComparison.OrdinalIgnoreCase);
            var btn = new Button
            {
                Content = $"{m.Label} ({m.Count})",
                FontSize = 10,
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(4, 0, 0, 0),
                Style = TryFindResource(selected ? "SurfaceButtonStyle" : "GhostButtonStyle") as Style
            };
            btn.Click += (_, _) => SetMonitorFilter(dev);
            MonitorFilterBar.Children.Add(btn);
        }
    }

    private void RebuildWindowList()
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        var snapshot = _tracker.GetCachedSnapshot();
        if (snapshot.Count == 0 && !_isCaptureMode) snapshot = _tracker.RefreshSnapshot();

        _filteredWindows = WindowTrackerService.FilterAndSort(snapshot, SearchBox.Text, _monitorFilterDevice).ToList();
        CountBadgeText.Text = _filteredWindows.Count.ToString();

        if (_filteredWindows.Count == 0)
        {
            _selectedHwnd = IntPtr.Zero;
        }
        else if (!_filteredWindows.Any(w => w.Hwnd == _selectedHwnd))
        {
            _selectedHwnd = _filteredWindows[0].Hwnd;
        }

        WindowListPanel.Children.Clear();
        bool tr = LocalizationService.Instance.IsTurkish;
        if (_filteredWindows.Count == 0)
        {
            WindowListPanel.Children.Add(new TextBlock
            {
                Text = tr ? "Eşleşen açık pencere bulunamadı." : "No matching open windows found.",
                FontSize = 12,
                Foreground = TryFindResource("MutedTextBrush") as Brush ?? Brushes.Gray,
                Margin = new Thickness(12, 18, 12, 18),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            UpdatePreviewPanel(null);
            return;
        }

        if (_groupMode == SwitcherGroupMode.Monitor)
        {
            foreach (var group in WindowTrackerService.GroupByMonitor(_filteredWindows))
            {
                WindowListPanel.Children.Add(MakeGroupHeader($"{group.DisplayTitle}  ·  {group.WindowCount}"));
                foreach (var win in group.Windows)
                    WindowListPanel.Children.Add(MakeWindowRow(win));
            }
        }
        else if (_groupMode == SwitcherGroupMode.App)
        {
            foreach (var group in WindowTrackerService.GroupByApp(_filteredWindows))
            {
                string suffix = group.WindowCount > 1
                    ? (tr ? $"{group.WindowCount} pencere" : $"{group.WindowCount} windows")
                    : (tr ? "1 pencere" : "1 window");
                WindowListPanel.Children.Add(MakeGroupHeader($"{group.DisplayTitle}  ·  {suffix}"));
                foreach (var win in group.Windows)
                    WindowListPanel.Children.Add(MakeWindowRow(win));
            }
        }
        else
        {
            foreach (var win in _filteredWindows)
                WindowListPanel.Children.Add(MakeWindowRow(win));
        }

        UpdatePreviewPanel(SelectedWindow);
    }

    private UIElement MakeGroupHeader(string label)
    {
        return new TextBlock
        {
            Text = label.ToUpperInvariant(),
            FontFamily = TryFindResource("FontMono") as FontFamily ?? new FontFamily("Consolas"),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen,
            Margin = new Thickness(8, 8, 8, 4)
        };
    }

    private UIElement MakeWindowRow(TrackedWindowInfo win)
    {
        bool isSelected = win.Hwnd == _selectedHwnd;
        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(2, 2, 2, 2),
            Padding = new Thickness(10, 7, 10, 7),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1),
            Background = isSelected
                ? (TryFindResource("AccentWashBrush") as Brush ?? Brushes.DarkSlateGray)
                : Brushes.Transparent,
            BorderBrush = isSelected
                ? (TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen)
                : Brushes.Transparent
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // App Icon (real cached shell icon or crisp monogram fallback)
        var iconHost = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(6),
            Background = TryFindResource("SurfaceBrush") as Brush ?? Brushes.Black,
            BorderBrush = TryFindResource("HairlineSubtleBrush") as Brush ?? Brushes.Gray,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };
        var img = new Image { Width = 18, Height = 18, Stretch = Stretch.Uniform };
        var fallbackLetter = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(win.DisplayAppName) ? "W" : win.DisplayAppName[..1].ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var iconGrid = new Grid();
        iconGrid.Children.Add(fallbackLetter);
        iconGrid.Children.Add(img);
        iconHost.Child = iconGrid;

        if (!string.IsNullOrWhiteSpace(win.ExecutablePath))
        {
            if (IconExtractor.TryGetCached(win.ExecutablePath, 48, out var cached) && cached is not null)
            {
                img.Source = cached;
                fallbackLetter.Visibility = Visibility.Collapsed;
            }
            else if (!_isCaptureMode)
            {
                _ = IconExtractor.GetIconAsync(win.ExecutablePath, 48).ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result is not null)
                    {
                        Dispatcher.BeginInvoke(() =>
                        {
                            img.Source = t.Result;
                            fallbackLetter.Visibility = Visibility.Collapsed;
                        });
                    }
                }, TaskScheduler.Default);
            }
        }
        Grid.SetColumn(iconHost, 0);
        grid.Children.Add(iconHost);

        // Title + App/Monitor subtitle
        var textStack = new StackPanel { Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(new TextBlock
        {
            Text = win.Title,
            FontFamily = TryFindResource("FontPrimary") as FontFamily,
            FontSize = 12,
            FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Medium,
            Foreground = TryFindResource("TextBrush") as Brush ?? Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        string stateTag = win.WindowState switch
        {
            TrackedWindowState.Minimized => LocalizationService.Instance.IsTurkish ? "Küçültüldü" : "Minimized",
            TrackedWindowState.Maximized => LocalizationService.Instance.IsTurkish ? "Tam Ekran" : "Maximized",
            _ => LocalizationService.Instance.IsTurkish ? "Normal" : "Normal"
        };
        string sub = $"{win.DisplayAppName} · {win.MonitorLabel} · {stateTag}";
        if (win.IsProtectedContent) sub += " · DRM";
        textStack.Children.Add(new TextBlock
        {
            Text = sub,
            FontFamily = TryFindResource("FontPrimary") as FontFamily,
            FontSize = 10.5,
            Foreground = TryFindResource("MutedTextBrush") as Brush ?? Brushes.Gray,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(textStack, 1);
        grid.Children.Add(textStack);

        // Active / State indicator pill
        if (win.IsActive)
        {
            var pill = new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = TryFindResource("AccentWashBrush") as Brush ?? Brushes.DarkGreen,
                Padding = new Thickness(6, 2, 6, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = LocalizationService.Instance.IsTurkish ? "Aktif" : "Active",
                    FontSize = 9.5,
                    FontFamily = TryFindResource("FontMono") as FontFamily,
                    Foreground = TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen
                }
            };
            Grid.SetColumn(pill, 2);
            grid.Children.Add(pill);
        }

        card.Child = grid;
        card.MouseLeftButtonDown += (_, e) =>
        {
            _selectedHwnd = win.Hwnd;
            RebuildWindowList();
            UpdateLiveThumbnailForSelection();
            if (e.ClickCount >= 2)
                ExecuteFocusSelected();
        };

        return card;
    }

    private void UpdatePreviewPanel(TrackedWindowInfo? win)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        bool hasSelection = win is not null;
        BtnActionFocus.IsEnabled = hasSelection;
        BtnActionMoveMonitor.IsEnabled = hasSelection;
        BtnActionMinimize.IsEnabled = hasSelection;
        BtnActionMaximize.IsEnabled = hasSelection;
        BtnActionPip.IsEnabled = hasSelection && !win!.IsProtectedContent;
        BtnActionClose.IsEnabled = hasSelection;

        if (win is null)
        {
            PreviewAppName.Text = "—";
            PreviewWindowTitle.Text = tr ? "Önizlemek için bir pencere seçin" : "Select a window to preview";
            PreviewMetaLine.Text = string.Empty;
            SyntheticPreviewImage.Visibility = Visibility.Collapsed;
            ThumbnailStatusOverlay.Visibility = Visibility.Visible;
            ThumbnailStatusBadge.Text = "DWM";
            ThumbnailStatusDetail.Text = tr ? "Pencere seçilmedi." : "No window selected.";
            DwmTelemetryText.Text = "DWM · Idle";
            _dwmThumbnail.Unbind();
            return;
        }

        PreviewAppName.Text = win.DisplayAppName;
        PreviewWindowTitle.Text = win.Title;
        PreviewMetaLine.Text = $"{win.MonitorLabel} · {win.Width}×{win.Height} · PID {win.ProcessId} · 0x{win.Hwnd.ToInt64():X}";

        if (win.IsProtectedContent)
        {
            _dwmThumbnail.Unbind();
            SyntheticPreviewImage.Visibility = Visibility.Collapsed;
            ThumbnailStatusOverlay.Visibility = Visibility.Visible;
            ThumbnailStatusBadge.Text = tr ? "Korumalı İçerik (DRM)" : "Protected Content (DRM)";
            ThumbnailStatusDetail.Text = tr
                ? "Bu pencere içerik koruma bayrağı (WDA) taşıyor; önizleme güvenli olarak devre dışı."
                : "Window carries display-affinity protection; thumbnail capture is safely disabled.";
            DwmTelemetryText.Text = "DWM · Blocked (Protected WDA)";
            return;
        }

        if (win.SyntheticPreview is not null)
        {
            _dwmThumbnail.Unbind();
            SyntheticPreviewImage.Source = win.SyntheticPreview;
            SyntheticPreviewImage.Visibility = Visibility.Visible;
            ThumbnailStatusOverlay.Visibility = Visibility.Collapsed;
            DwmTelemetryText.Text = tr ? "DWM · Sentetik Önizleme (Mock)" : "DWM · Synthetic Preview (Mock)";
            return;
        }

        SyntheticPreviewImage.Visibility = Visibility.Collapsed;
        ThumbnailStatusOverlay.Visibility = Visibility.Visible;
        ThumbnailStatusBadge.Text = tr ? "DWM Canlı Önizleme" : "DWM Live Thumbnail";
        ThumbnailStatusDetail.Text = win.WindowState == TrackedWindowState.Minimized
            ? (tr ? "Küçültülmüş pencere · DWM son bilinen kareyi gösterir." : "Minimized window · DWM shows last known frame.")
            : (tr ? "Canlı donanım hızlandırmalı DWM önizlemesi aktif." : "Live hardware-accelerated DWM thumbnail active.");
    }

    private void UpdateLiveThumbnailForSelection()
    {
        var sel = SelectedWindow;
        if (sel is null || sel.IsProtectedContent || sel.SyntheticPreview is not null || _isCaptureMode || !IsVisible)
        {
            _dwmThumbnail.Unbind();
            return;
        }

        IntPtr destHwnd = new WindowInteropHelper(this).Handle;
        if (destHwnd == IntPtr.Zero || sel.Hwnd == IntPtr.Zero || sel.Hwnd == destHwnd)
        {
            _dwmThumbnail.Unbind();
            return;
        }

        var rect = ComputeThumbnailViewportPixels();
        if (rect.IsEmpty) return;

        if (_dwmThumbnail.Bind(destHwnd, sel.Hwnd) &&
            _dwmThumbnail.Update(rect, sourceCrop: null, opacity: 255, visible: true, preserveAspectRatio: true))
        {
            ThumbnailStatusOverlay.Visibility = Visibility.Collapsed;
            var src = _dwmThumbnail.LastSourceSize;
            DwmTelemetryText.Text = $"DWM Live · {src.Width}×{src.Height} → {rect.Width}×{rect.Height}";
        }
        else
        {
            ThumbnailStatusOverlay.Visibility = Visibility.Visible;
            DwmTelemetryText.Text = $"DWM Fallback · HR=0x{_dwmThumbnail.LastHResult:X8}";
        }
    }

    private DwmPixelRect ComputeThumbnailViewportPixels()
    {
        if (ThumbnailViewport.ActualWidth <= 4 || ThumbnailViewport.ActualHeight <= 4)
            return default;
        var source = PresentationSource.FromVisual(this);
        double sx = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double sy = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
        var topLeft = ThumbnailViewport.TransformToAncestor(this).Transform(new Point(4, 4));
        int l = (int)Math.Round(topLeft.X * sx);
        int t = (int)Math.Round(topLeft.Y * sy);
        int r = (int)Math.Round((topLeft.X + ThumbnailViewport.ActualWidth - 8) * sx);
        int b = (int)Math.Round((topLeft.Y + ThumbnailViewport.ActualHeight - 8) * sy);
        return new DwmPixelRect(l, t, r, b);
    }

    private void ThumbnailViewport_LayoutUpdated(object? sender, EventArgs e)
    {
        if (IsVisible && !_isCaptureMode && _dwmThumbnail.IsActive)
            UpdateLiveThumbnailForSelection();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            HideSwitcher();
            return;
        }

        if (_filteredWindows.Count == 0) return;

        int idx = _filteredWindows.FindIndex(w => w.Hwnd == _selectedHwnd);
        if (idx < 0) idx = 0;

        if (e.Key == Key.Down || (e.Key == Key.Tab && (Keyboard.Modifiers & ModifierKeys.Shift) == 0))
        {
            e.Handled = true;
            SelectWindow(_filteredWindows[(idx + 1) % _filteredWindows.Count].Hwnd);
        }
        else if (e.Key == Key.Up || (e.Key == Key.Tab && (Keyboard.Modifiers & ModifierKeys.Shift) != 0))
        {
            e.Handled = true;
            SelectWindow(_filteredWindows[(idx - 1 + _filteredWindows.Count) % _filteredWindows.Count].Hwnd);
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ExecuteFocusSelected();
        }
        else if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.switcher.toggle_maximize", e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            e.Handled = true;
            ExecuteToggleMaximizeSelected();
        }
        else if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.switcher.move_monitor", e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            e.Handled = true;
            ExecuteMoveToNextMonitorSelected();
        }
        else if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.switcher.minimize", e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            e.Handled = true;
            ExecuteMinimizeSelected();
        }
        else if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.switcher.pin_pip", e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            e.Handled = true;
            ExecutePinToPipSelected();
        }
        else if (e.Key == Key.Delete || IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.switcher.close_window", e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            e.Handled = true;
            ExecuteCloseSelected();
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        RebuildWindowList();
        UpdateLiveThumbnailForSelection();
    }

    private void BtnGroupMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<SwitcherGroupMode>(tag, out var mode))
            SetGroupMode(mode);
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        _tracker.RefreshSnapshot();
        RebuildMonitorFilterChips();
        RebuildWindowList();
        UpdateLiveThumbnailForSelection();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => HideSwitcher();
    private void BtnActionFocus_Click(object sender, RoutedEventArgs e) => ExecuteFocusSelected();
    private void BtnActionMoveMonitor_Click(object sender, RoutedEventArgs e) => ExecuteMoveToNextMonitorSelected();
    private void BtnActionMinimize_Click(object sender, RoutedEventArgs e) => ExecuteMinimizeSelected();
    private void BtnActionMaximize_Click(object sender, RoutedEventArgs e) => ExecuteToggleMaximizeSelected();
    private void BtnActionPip_Click(object sender, RoutedEventArgs e) => ExecutePinToPipSelected();
    private void BtnActionClose_Click(object sender, RoutedEventArgs e) => ExecuteCloseSelected();

    protected override void OnClosed(EventArgs e)
    {
        AttachLayoutMemory(null);
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        _trackerSub?.Dispose();
        _trackerSub = null;
        _dwmThumbnail.Dispose();
        base.OnClosed(e);
    }
}
