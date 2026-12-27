using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Notifications;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Shell.DynamicCore;

namespace IK4RUS.Desktop.Shell.Notifications;

public partial class NotificationHubWindow : Window
{
    private readonly NotificationHubService _hubService;
    private readonly MonitorService _monitorService;
    private NotificationHubFilter _activeFilter = NotificationHubFilter.All;
    private bool _groupBySource;
    private bool _prefsDrawerOpen;
    private bool _isOpen;

    public Func<string, (bool Success, string Message)>? InternalCommandRouter { get; set; }
    public event Action<string>? StatusNotificationRequested;

    public bool IsHubOpen => _isOpen;

    public NotificationHubWindow(NotificationHubService hubService, MonitorService monitorService)
    {
        _hubService = hubService;
        _monitorService = monitorService;
        InitializeComponent();

        _hubService.HubChanged += OnHubChanged;
        LocalizationService.Instance.LanguageChanged += RefreshLocalizedTexts;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: false);
        };

        RefreshLocalizedTexts();
        RefreshView();
    }

    public void ApplyPanelOpacity(double opacity)
    {
        HubRoot.Opacity = Math.Clamp(opacity, 0.72, 1.0);
    }

    public void Toggle(MonitorInfoModel? monitor = null)
    {
        if (_isOpen) CloseHub();
        else OpenHub(monitor ?? _monitorService.ResolveTargetMonitor("Cursor", string.Empty));
    }

    public void OpenHub(MonitorInfoModel monitor)
    {
        _isOpen = true;
        RefreshView();

        Left = Math.Round(monitor.WorkDipLeft + (monitor.WorkDipWidth - Width) / 2.0);
        Top = Math.Round(monitor.WorkDipTop + Math.Max(48, (monitor.WorkDipHeight - Height) / 2.4));

        if (!IsVisible) Show();
        Activate();
        MotionEngine.AnimatePanelOpen(HubInner, translateYStart: -6, durationMs: 190);
    }

    public void CloseHub()
    {
        if (!_isOpen && !IsVisible) return;
        _isOpen = false;
        MotionEngine.AnimatePanelClose(HubInner, () =>
        {
            if (!_isOpen) Hide();
        }, translateYEnd: -4, durationMs: 140);
    }

    /// <summary>
    /// Deterministic offscreen setup for synthetic dark/light PNG visual verification.
    /// </summary>
    public void PrepareForCapture(bool groupBySource = true, bool showSourcePrefs = false, NotificationHubFilter filter = NotificationHubFilter.All)
    {
        _groupBySource = groupBySource;
        _prefsDrawerOpen = showSourcePrefs;
        _activeFilter = filter;
        SourcePrefsHost.Visibility = showSourcePrefs ? Visibility.Visible : Visibility.Collapsed;
        RefreshLocalizedTexts();
        RefreshView();
        HubInner.Opacity = 1.0;
        HubInner.RenderTransform = Transform.Identity;
    }

    private void OnHubChanged()
    {
        Dispatcher.BeginInvoke(RefreshView);
    }

    private void RefreshLocalizedTexts()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        Title = tr ? "IK4RUS Bildirim Merkezi" : "IK4RUS Notification Hub";
        TitleText.Text = tr ? "Bildirim Merkezi" : "Notification Hub";
        SearchPlaceholder.Text = tr ? "Bildirimlerde, kaynaklarda ara..." : "Search notifications, sources...";
        FilterAllBtn.Content = tr ? "Tümü" : "All";
        FilterUnreadBtn.Content = tr ? "Okunmamış" : "Unread";
        FilterPinnedBtn.Content = tr ? "Sabitli" : "Pinned";
        FilterQuietBtn.Content = tr ? "Sessiz Kuyruk" : "Quiet Queue";
        BtnGroupToggle.Content = _groupBySource ? (tr ? "Gruplu ✓" : "Grouped ✓") : (tr ? "Grupla" : "Group");
        BtnPrefsToggle.Content = tr ? "Kaynaklar" : "Sources";
        BtnMarkAllRead.Content = tr ? "Tümünü Oku" : "Mark Read";
        BtnClearAll.Content = tr ? "Temizle" : "Clear";
        BtnWinNotifSettings.Content = tr ? "Win Ayarları" : "Win Settings";
        BtnWinBridgeConsent.Content = tr ? "İzin İste" : "Request Consent";
        BtnReleaseQuiet.Content = tr ? "Sessiz Kuyruğu İşle" : "Release Quiet Queue";
        LblSourcePrefsTitle.Text = tr
            ? "Kaynak Bazlı Bildirim Tercihleri (Etkin · Dynamic Core · Sessiz Mod İstisnası)"
            : "Per-Source Preferences (Enabled · Dynamic Core · Quiet Bypass)";
        EmptyStateText.Text = tr ? "Gösterilecek bildirim yok" : "No notifications to display";
        UpdateFilterButtonStyles();
    }

    private void UpdateFilterButtonStyles()
    {
        var accent = (Style)FindResource("AccentButtonStyle");
        var ghost = (Style)FindResource("GhostButtonStyle");
        FilterAllBtn.Style = _activeFilter == NotificationHubFilter.All ? accent : ghost;
        FilterUnreadBtn.Style = _activeFilter == NotificationHubFilter.Unread ? accent : ghost;
        FilterPinnedBtn.Style = _activeFilter == NotificationHubFilter.Pinned ? accent : ghost;
        FilterQuietBtn.Style = _activeFilter == NotificationHubFilter.QuietQueued ? accent : ghost;
        BtnGroupToggle.Style = _groupBySource ? accent : ghost;
        BtnPrefsToggle.Style = _prefsDrawerOpen ? accent : ghost;
    }

    public void RefreshView()
    {
        if (!IsInitialized) return;
        bool tr = LocalizationService.Instance.IsTurkish;

        int unread = _hubService.UnreadCount;
        int quietCount = _hubService.QuietQueuedCount;
        bool quietOn = _hubService.IsQuietModeActive;
        var cfg = _hubService.Config;

        UnreadBadgeText.Text = unread.ToString();
        QuietQueueBadgeBorder.Visibility = quietCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        QuietQueueBadgeText.Text = tr ? $"Sessiz: {quietCount}" : $"Quiet: {quietCount}";
        BtnReleaseQuiet.Visibility = quietCount > 0 ? Visibility.Visible : Visibility.Collapsed;

        BtnQuietToggle.Content = quietOn ? (tr ? "Sessiz: AÇIK" : "Quiet: ON") : (tr ? "Sessiz" : "Quiet");
        BtnQuietToggle.Style = (Style)FindResource(quietOn ? "AccentButtonStyle" : "SurfaceButtonStyle");

        // Honest Windows UserNotificationListener bridge status
        var bridge = _hubService.GetWindowsBridgeStatus();
        WinBridgeTitleText.Text = tr
            ? $"Windows Bildirim Köprüsü · {FormatBridgeBadge(bridge.State, true)}"
            : $"Windows Notification Bridge · {FormatBridgeBadge(bridge.State, false)}";
        WinBridgeStatusText.Text = tr ? bridge.DiagnosticTr : bridge.DiagnosticEn;
        BtnWinBridgeConsent.Visibility = bridge.HasPackageIdentity && cfg.EnableWindowsBridge && !bridge.IsConsentGranted
            ? Visibility.Visible
            : Visibility.Collapsed;

        FooterStatusText.Text = tr
            ? $"Yerel saklama: {cfg.RetentionDays} gün · Maks {cfg.MaxItems} öğe · Toplam {_hubService.TotalCount}"
            : $"Local retention: {cfg.RetentionDays}d · Cap {cfg.MaxItems} · Total {_hubService.TotalCount}";

        // Rebuild entries (flat or grouped)
        EntriesStack.Children.Clear();
        string query = SearchBox.Text ?? string.Empty;

        if (_groupBySource)
        {
            var groups = _hubService.QueryGrouped(query, _activeFilter);
            EmptyStatePanel.Visibility = groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var grp in groups)
            {
                EntriesStack.Children.Add(BuildGroupHeader(grp, tr));
                foreach (var entry in grp.Items)
                    EntriesStack.Children.Add(BuildEntryCard(entry, tr));
            }
        }
        else
        {
            var items = _hubService.Query(query, _activeFilter);
            EmptyStatePanel.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var entry in items)
                EntriesStack.Children.Add(BuildEntryCard(entry, tr));
        }

        if (_prefsDrawerOpen) RebuildSourcePreferencesDrawer(tr);
        UpdateFilterButtonStyles();
    }

    private UIElement BuildGroupHeader(NotificationHubGroup group, bool tr)
    {
        var dock = new DockPanel { Margin = new Thickness(2, 8, 2, 4) };
        dock.Children.Add(new TextBlock
        {
            Text = group.SourceApp.ToUpperInvariant(),
            FontFamily = (FontFamily)FindResource("FontPrimary"),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("AccentBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        var countText = new TextBlock
        {
            Text = group.UnreadCount > 0
                ? (tr ? $"{group.TotalCount} öğe · {group.UnreadCount} okunmamış" : $"{group.TotalCount} items · {group.UnreadCount} unread")
                : (tr ? $"{group.TotalCount} öğe" : $"{group.TotalCount} items"),
            FontFamily = (FontFamily)FindResource("FontMono"),
            FontSize = 9.5,
            Foreground = (Brush)FindResource("InactiveBrush"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(countText, Dock.Right);
        dock.Children.Add(countText);
        return dock;
    }

    private UIElement BuildEntryCard(NotificationHubEntry entry, bool tr)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(11),
            Background = (Brush)FindResource(entry.IsRead ? "SubtleTileSurfaceBrush" : "ElevatedBrush"),
            BorderBrush = (Brush)FindResource(entry.IsPinned ? "AccentBrush" : "HairlineSubtleBrush"),
            BorderThickness = new Thickness(entry.IsPinned ? 1.1 : 1),
            Padding = new Thickness(11, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 6)
        };

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };

        // Top metadata row: unread dot + source + quiet badge + timestamp
        var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
        if (!entry.IsRead)
        {
            meta.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = (Brush)FindResource("AccentBrush"),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        meta.Children.Add(new TextBlock
        {
            Text = entry.SourceApp,
            FontFamily = (FontFamily)FindResource("FontPrimary"),
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource(entry.IsRead ? "SecondaryBrush" : "AccentBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        if (entry.IsSilentQueued)
        {
            var qPill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Background = (Brush)FindResource("RecessedBrush"),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(6, 0, 0, 0),
                Child = new TextBlock
                {
                    Text = tr ? "Sessiz Kuyruk" : "Quiet Queue",
                    FontSize = 9,
                    Foreground = (Brush)FindResource("WarnBrush")
                }
            };
            meta.Children.Add(qPill);
        }
        meta.Children.Add(new TextBlock
        {
            Text = " · " + entry.TimestampUtc.ToLocalTime().ToString("HH:mm"),
            FontFamily = (FontFamily)FindResource("FontMono"),
            FontSize = 9.5,
            Foreground = (Brush)FindResource("InactiveBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        left.Children.Add(meta);

        left.Children.Add(new TextBlock
        {
            Text = entry.Message,
            FontFamily = (FontFamily)FindResource("FontPrimary"),
            FontSize = 12,
            FontWeight = entry.IsRead ? FontWeights.Normal : FontWeights.Medium,
            Foreground = (Brush)FindResource(entry.IsRead ? "SecondaryBrush" : "TextBrush"),
            TextWrapping = TextWrapping.Wrap
        });

        root.Children.Add(left);

        // Right action buttons: Activate (if lawful target), Pin, Read/Unread, Remove
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        var ghost = (Style)FindResource("GhostButtonStyle");
        string entryId = entry.Id;

        if (!string.IsNullOrWhiteSpace(entry.ActionTarget))
        {
            var openBtn = new Button
            {
                Style = ghost,
                Content = "↗",
                ToolTip = tr ? "İlgili modülü / hedefi aç" : "Open linked module / target",
                FontSize = 11,
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 2, 0)
            };
            openBtn.Click += (_, _) =>
            {
                var (ok, msg) = _hubService.TryActivateEntry(entry, InternalCommandRouter);
                if (ok) CloseHub();
                else if (!string.IsNullOrWhiteSpace(msg)) StatusNotificationRequested?.Invoke(msg);
            };
            actions.Children.Add(openBtn);
        }

        var pinBtn = new Button
        {
            Style = ghost,
            Content = entry.IsPinned ? "★" : "☆",
            ToolTip = tr ? "Sabitle / Kaldır" : "Pin / Unpin",
            Foreground = (Brush)FindResource(entry.IsPinned ? "AccentBrush" : "SecondaryBrush"),
            FontSize = 11.5,
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 2, 0)
        };
        pinBtn.Click += (_, _) => _hubService.TogglePin(entryId);
        actions.Children.Add(pinBtn);

        var readBtn = new Button
        {
            Style = ghost,
            Content = entry.IsRead ? "○" : "✓",
            ToolTip = entry.IsRead ? (tr ? "Okunmadı işaretle" : "Mark unread") : (tr ? "Okundu işaretle" : "Mark read"),
            FontSize = 10.5,
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 2, 0)
        };
        readBtn.Click += (_, _) => _hubService.MarkRead(entryId, !entry.IsRead);
        actions.Children.Add(readBtn);

        var delBtn = new Button
        {
            Style = ghost,
            Content = "×",
            ToolTip = tr ? "Kaldır" : "Remove",
            FontSize = 12,
            Width = 24,
            Height = 24,
            Padding = new Thickness(0)
        };
        delBtn.Click += (_, _) => _hubService.Remove(entryId);
        actions.Children.Add(delBtn);

        Grid.SetColumn(actions, 1);
        root.Children.Add(actions);

        card.Child = root;
        return card;
    }

    private void RebuildSourcePreferencesDrawer(bool tr)
    {
        SourcePrefsList.Children.Clear();
        var prefs = _hubService.GetAllSourcePreferences();
        if (prefs.Count == 0)
        {
            SourcePrefsList.Children.Add(new TextBlock
            {
                Text = tr ? "Henüz kayıtlı bildirim kaynağı yok." : "No notification sources recorded yet.",
                FontSize = 11,
                Foreground = (Brush)FindResource("InactiveBrush")
            });
            return;
        }

        foreach (var pref in prefs)
        {
            string src = pref.SourceApp;
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = src,
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = (Brush)FindResource("TextBrush"),
                VerticalAlignment = VerticalAlignment.Center
            });

            var cbEnabled = new CheckBox
            {
                Content = tr ? "Açık" : "On",
                IsChecked = pref.Enabled,
                Foreground = (Brush)FindResource("SecondaryBrush"),
                FontSize = 10,
                Margin = new Thickness(6, 0, 6, 0)
            };
            cbEnabled.Checked += (_, _) => _hubService.SetSourcePreference(src, enabled: true);
            cbEnabled.Unchecked += (_, _) => _hubService.SetSourcePreference(src, enabled: false);
            Grid.SetColumn(cbEnabled, 1);
            row.Children.Add(cbEnabled);

            var cbCore = new CheckBox
            {
                Content = "Core",
                IsChecked = pref.ShowInDynamicCore,
                Foreground = (Brush)FindResource("SecondaryBrush"),
                FontSize = 10,
                Margin = new Thickness(4, 0, 6, 0)
            };
            cbCore.Checked += (_, _) => _hubService.SetSourcePreference(src, showInDynamicCore: true);
            cbCore.Unchecked += (_, _) => _hubService.SetSourcePreference(src, showInDynamicCore: false);
            Grid.SetColumn(cbCore, 2);
            row.Children.Add(cbCore);

            var cbQuiet = new CheckBox
            {
                Content = tr ? "Sessizde Göster" : "Bypass Quiet",
                IsChecked = pref.AllowDuringQuietMode,
                Foreground = (Brush)FindResource("SecondaryBrush"),
                FontSize = 10
            };
            cbQuiet.Checked += (_, _) => _hubService.SetSourcePreference(src, allowDuringQuietMode: true);
            cbQuiet.Unchecked += (_, _) => _hubService.SetSourcePreference(src, allowDuringQuietMode: false);
            Grid.SetColumn(cbQuiet, 3);
            row.Children.Add(cbQuiet);

            SourcePrefsList.Children.Add(row);
        }
    }

    private static string FormatBridgeBadge(WindowsNotificationBridgeState state, bool tr) => state switch
    {
        WindowsNotificationBridgeState.DisabledOptIn => tr ? "Kapalı (İsteğe Bağlı)" : "Disabled (Opt-In)",
        WindowsNotificationBridgeState.UnavailableUnpackaged => tr ? "Paketsiz Win32 (LIVE_TEST_PENDING)" : "Unpackaged Win32 (LIVE_TEST_PENDING)",
        WindowsNotificationBridgeState.PermissionNotRequested => tr ? "Onay Bekliyor" : "Consent Pending",
        WindowsNotificationBridgeState.Allowed => tr ? "İzinli" : "Allowed",
        WindowsNotificationBridgeState.ConsentDenied => tr ? "Reddedildi" : "Denied",
        WindowsNotificationBridgeState.UnsupportedOs => tr ? "Desteklenmiyor" : "Unsupported OS",
        _ => tr ? "Hata" : "Error"
    };

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        RefreshView();
    }

    private void FilterBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<NotificationHubFilter>(tag, out var parsed))
        {
            _activeFilter = parsed;
            RefreshView();
        }
    }

    private void BtnGroupToggle_Click(object sender, RoutedEventArgs e)
    {
        _groupBySource = !_groupBySource;
        RefreshLocalizedTexts();
        RefreshView();
    }

    private void BtnPrefsToggle_Click(object sender, RoutedEventArgs e)
    {
        _prefsDrawerOpen = !_prefsDrawerOpen;
        SourcePrefsHost.Visibility = _prefsDrawerOpen ? Visibility.Visible : Visibility.Collapsed;
        RefreshView();
    }

    private void BtnQuietToggle_Click(object sender, RoutedEventArgs e)
    {
        _hubService.SetManualQuietMode(!_hubService.Config.ManualQuietMode);
    }

    private void BtnMarkAllRead_Click(object sender, RoutedEventArgs e)
    {
        _hubService.MarkAllRead();
    }

    private void BtnClearAll_Click(object sender, RoutedEventArgs e)
    {
        _hubService.ClearAll(keepPinned: true);
    }

    private void BtnReleaseQuiet_Click(object sender, RoutedEventArgs e)
    {
        _hubService.ReleaseQuietQueue();
    }

    private async void BtnWinBridgeConsent_Click(object sender, RoutedEventArgs e)
    {
        await _hubService.RequestWindowsBridgeConsentAsync();
        RefreshView();
    }

    private void BtnWinNotifSettings_Click(object sender, RoutedEventArgs e)
    {
        SystemQuickControlsService.OpenWindowsSettingsUri("ms-settings:notifications");
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseHub();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseHub();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _hubService.HubChanged -= OnHubChanged;
        LocalizationService.Instance.LanguageChanged -= RefreshLocalizedTexts;
        base.OnClosed(e);
    }
}
