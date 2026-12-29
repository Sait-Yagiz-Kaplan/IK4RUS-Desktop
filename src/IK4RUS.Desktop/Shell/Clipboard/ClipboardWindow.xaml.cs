using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Clipboard;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Clipboard;

public partial class ClipboardWindow : Window
{
    private readonly ClipboardService _service;
    private readonly MonitorService _monitorService;
    private readonly Action _stateChangedHandler;
    private string _activeFilter = "All";
    private bool _isOpen;

    public bool IsClipboardOpen => _isOpen;
    public ClipboardEntry? SelectedEntry => HistoryList.SelectedItem as ClipboardEntry;

    public event Action? EnableClipboardRequested;
    public event Action<string>? NotificationRequested;
    public event Action<ClipboardEntry>? SendToShelfRequested;

    public ClipboardWindow(ClipboardService service, MonitorService monitorService)
    {
        InitializeComponent();
        _service = service;
        _monitorService = monitorService;

        _stateChangedHandler = () => Dispatcher.BeginInvoke(RefreshView);
        _service.StateChanged += _stateChangedHandler;
        LocalizationService.Instance.LanguageChanged += RefreshLocalizedLabels;

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: false);
        };

        RefreshLocalizedLabels();
        RefreshView();
    }

    public void ApplyPanelOpacity(double opacity)
    {
        ClipboardRoot.Opacity = Math.Clamp(opacity, 0.75, 1.0);
    }

    public void Toggle(MonitorInfoModel? targetMonitor = null)
    {
        if (_isOpen && IsVisible)
        {
            CloseClipboard();
        }
        else
        {
            OpenClipboard(targetMonitor ?? _monitorService.ResolveTargetMonitor("Cursor", string.Empty));
        }
    }

    public void OpenClipboard(MonitorInfoModel monitor)
    {
        _isOpen = true;
        RefreshView();

        Left = monitor.WorkDipLeft + Math.Max(12, (monitor.WorkDipWidth - Width) / 2.0);
        Top = monitor.WorkDipTop + Math.Max(32, (monitor.WorkDipHeight - Height) / 2.2);

        if (!IsVisible) Show();
        Activate();
        SearchBox.Focus();
    }

    public void CloseClipboard()
    {
        _isOpen = false;
        Hide();
    }

    public void PrepareForCapture(string? initialFilter = null, int selectedIndex = 0)
    {
        if (!string.IsNullOrWhiteSpace(initialFilter))
            _activeFilter = initialFilter;
        RefreshLocalizedLabels();
        RefreshView();
        if (HistoryList.Items.Count > 0)
        {
            HistoryList.SelectedIndex = Math.Clamp(selectedIndex, 0, HistoryList.Items.Count - 1);
            UpdatePreviewPane(HistoryList.SelectedItem as ClipboardEntry);
        }
    }

    public void RefreshView()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        string? prevId = (HistoryList.SelectedItem as ClipboardEntry)?.Id;

        var filtered = _service.Query(SearchBox.Text, _activeFilter);
        HistoryList.ItemsSource = filtered;
        CountBadge.Text = _service.Items.Count.ToString();

        if (_service.TotalScreenedCount > 0)
        {
            ScreenedPill.Visibility = Visibility.Visible;
            ScreenedBadgeText.Text = tr
                ? $"{_service.TotalScreenedCount} gizli engellendi"
                : $"{_service.TotalScreenedCount} screened";
        }
        else
        {
            ScreenedPill.Visibility = Visibility.Collapsed;
        }

        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        bool enabled = _service.IsEnabled;
        DisabledGatePanel.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        StudioSplitGrid.Visibility = enabled && filtered.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyStatePanel.Visibility = enabled && filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        BtnIncognito.Content = _service.IsIncognitoMode
            ? (tr ? "Duraklatıldı" : "Paused")
            : (tr ? "Duraklat" : "Pause");
        BtnIncognito.Foreground = _service.IsIncognitoMode
            ? (Brush)FindResource("AccentBrush")
            : (Brush)FindResource("SecondaryBrush");

        string dpapiTag = _service.PersistEncrypted
            ? (tr ? "DPAPI şifreli" : "DPAPI encrypted")
            : (tr ? "Yalnızca bellek" : "Memory-only");
        string screenTag = _service.ScreenSecrets
            ? (tr ? "Gizli tarama açık" : "Secret guard on")
            : (tr ? "Gizli tarama kapalı" : "Secret guard off");
        FooterStatusText.Text = tr
            ? $"{dpapiTag} · {screenTag} · Enter kopyala · Ctrl+Enter düz metin · Ctrl+Shift+S raf"
            : $"{dpapiTag} · {screenTag} · Enter copy · Ctrl+Enter plain · Ctrl+Shift+S shelf";

        UpdateFilterButtonHighlight();

        if (filtered.Count > 0)
        {
            var match = prevId is not null ? filtered.FirstOrDefault(e => e.Id == prevId) : null;
            HistoryList.SelectedItem = match ?? filtered[0];
        }
        UpdatePreviewPane(HistoryList.SelectedItem as ClipboardEntry);
    }

    private void UpdatePreviewPane(ClipboardEntry? entry)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        if (entry is null)
        {
            PreviewKindBadge.Text = "—";
            PreviewMetaText.Text = tr ? "Önizlemek için bir öğe seçin" : "Select an entry to inspect";
            PreviewTextBox.Visibility = Visibility.Visible;
            PreviewImageContainer.Visibility = Visibility.Collapsed;
            PreviewTextBox.Text = string.Empty;
            BtnPreviewCopy.IsEnabled = false;
            BtnPreviewPlain.IsEnabled = false;
            BtnPreviewSendToShelf.IsEnabled = false;
            return;
        }

        BtnPreviewCopy.IsEnabled = true;
        BtnPreviewPlain.IsEnabled = true;
        BtnPreviewSendToShelf.IsEnabled = entry.Kind is ClipboardItemKind.Files or ClipboardItemKind.Text;

        PreviewKindBadge.Text = entry.KindLabel;
        string time = entry.CreatedUtc.ToLocalTime().ToString("dd.MM HH:mm:ss");
        string app = string.IsNullOrWhiteSpace(entry.SourceApp) ? (tr ? "Yerel" : "Local") : entry.SourceApp;

        if (entry.Kind == ClipboardItemKind.Image)
        {
            PreviewTextBox.Visibility = Visibility.Collapsed;
            PreviewImageContainer.Visibility = Visibility.Visible;
            PreviewFullImage.Source = entry.FullPreviewImage ?? entry.PreviewImage;
            PreviewMetaText.Text = $"{app} · {entry.ImageWidth}×{entry.ImageHeight} · {time}";
            return;
        }

        PreviewTextBox.Visibility = Visibility.Visible;
        PreviewImageContainer.Visibility = Visibility.Collapsed;
        PreviewFullImage.Source = null;

        if (entry.Kind == ClipboardItemKind.Files)
        {
            PreviewTextBox.FontFamily = (FontFamily)FindResource("FontMono");
            PreviewTextBox.TextWrapping = TextWrapping.NoWrap;
            var lines = entry.FilePaths.Select(p =>
            {
                bool exists = File.Exists(p) || Directory.Exists(p);
                return exists ? $"• {p}" : $"• [eksik] {p}";
            });
            PreviewTextBox.Text = string.Join(Environment.NewLine, lines);
            PreviewMetaText.Text = tr
                ? $"{app} · {entry.FilePaths.Count} dosya referansı · {time}"
                : $"{app} · {entry.FilePaths.Count} file ref(s) · {time}";
            return;
        }

        string text = entry.TextContent ?? string.Empty;
        if (entry.TextSubtype == ClipboardTextSubtype.Code)
        {
            PreviewTextBox.FontFamily = (FontFamily)FindResource("FontMono");
            PreviewTextBox.TextWrapping = TextWrapping.NoWrap;
            PreviewTextBox.Text = ClipboardContentAnalyzer.BuildNumberedPreview(text);
            string lang = string.IsNullOrEmpty(entry.SubtypeHint) ? "CODE" : entry.SubtypeHint;
            PreviewMetaText.Text = tr
                ? $"{app} · {lang} · {entry.LineCount} satır · {text.Length} kar. · {time}"
                : $"{app} · {lang} · {entry.LineCount} lines · {text.Length} chars · {time}";
        }
        else if (entry.TextSubtype == ClipboardTextSubtype.Url)
        {
            PreviewTextBox.FontFamily = (FontFamily)FindResource("FontMono");
            PreviewTextBox.TextWrapping = TextWrapping.Wrap;
            PreviewTextBox.Text = $"{entry.SubtypeHint}\n\n{text}";
            PreviewMetaText.Text = $"{app} · URL · {entry.SubtypeHint} · {time}";
        }
        else
        {
            PreviewTextBox.FontFamily = (FontFamily)FindResource("FontPrimary");
            PreviewTextBox.TextWrapping = TextWrapping.Wrap;
            PreviewTextBox.Text = text.Length > 16_000 ? text[..16_000] + "\n…" : text;
            PreviewMetaText.Text = tr
                ? $"{app} · {text.Length} kar. · {entry.LineCount} satır · {time}"
                : $"{app} · {text.Length} chars · {entry.LineCount} lines · {time}";
        }
    }

    private void RefreshLocalizedLabels()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        TitleText.Text = tr ? "Pano Stüdyosu" : "Clipboard Studio";
        BtnClearHistory.Content = tr ? "Temizle" : "Clear";
        SearchPlaceholder.Text = tr ? "Pano geçmişinde ara (metin, kod, URL, dosya)..." : "Search clipboard (text, code, URL, files)...";
        FilterAll.Content = tr ? "Tümü" : "All";
        FilterPinned.Content = tr ? "Sabit" : "Pinned";
        FilterFavorites.Content = tr ? "Favori" : "Favorites";
        FilterText.Content = tr ? "Metin" : "Text";
        FilterCode.Content = tr ? "Kod" : "Code";
        FilterUrl.Content = "URL";
        FilterImages.Content = tr ? "Görsel" : "Images";
        FilterFiles.Content = tr ? "Dosya" : "Files";
        BtnPreviewCopy.Content = tr ? "Kopyala" : "Copy";
        BtnPreviewPlain.Content = tr ? "Düz Metin" : "Plain Text";
        BtnPreviewSendToShelf.Content = tr ? "Rafa Gönder" : "Send to Shelf";
        DisabledTitleText.Text = tr ? "Pano geçmişi gizlilik için kapalı" : "Clipboard history is off for privacy";
        DisabledSubText.Text = tr
            ? "Siz etkinleştirene kadar hiçbir pano içeriği kaydedilmez. Parola yöneticileri, hassas biçimler ve bilinen anahtar/parola kalıpları otomatik hariç tutulur."
            : "Nothing is recorded until you enable it. Password managers, sensitive formats, and known secret/token patterns are excluded automatically.";
        BtnEnableHistory.Content = tr ? "Yerel Pano Geçmişini Etkinleştir" : "Enable Local Clipboard History";
        EmptyTitleText.Text = tr ? "Henüz kayıtlı pano öğesi yok" : "No clipboard items yet";
        EmptySubText.Text = tr
            ? "Kopyaladığınız metin, kod, URL, görsel ve dosya referansları yalnızca yerel olarak burada listelenir."
            : "Copied text, code, URLs, images, and file references appear locally here.";
        RefreshView();
    }

    private void UpdateFilterButtonHighlight()
    {
        Button[] buttons = [FilterAll, FilterPinned, FilterFavorites, FilterText, FilterCode, FilterUrl, FilterImages, FilterFiles];
        foreach (var btn in buttons)
        {
            bool active = string.Equals(btn.Tag?.ToString(), _activeFilter, StringComparison.OrdinalIgnoreCase);
            btn.Foreground = active
                ? (Brush)FindResource("AccentBrush")
                : (Brush)FindResource("SecondaryBrush");
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshView();

    private void HistoryList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdatePreviewPane(HistoryList.SelectedItem as ClipboardEntry);

    private void FilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag })
        {
            _activeFilter = tag;
            RefreshView();
        }
    }

    private void BtnIncognito_Click(object sender, RoutedEventArgs e) =>
        _service.SetIncognitoMode(!_service.IsIncognitoMode);

    private void BtnClearHistory_Click(object sender, RoutedEventArgs e) =>
        _service.Clear(includePinned: false);

    private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseClipboard();

    private void BtnEnableHistory_Click(object sender, RoutedEventArgs e)
    {
        EnableClipboardRequested?.Invoke();
        RefreshView();
    }

    private void HistoryList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (HistoryList.SelectedItem is ClipboardEntry entry)
            CopyEntry(entry, plainTextOnly: false);
    }

    private void BtnCopyItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: ClipboardEntry entry })
            CopyEntry(entry, plainTextOnly: false);
    }

    private void BtnPreviewCopy_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is ClipboardEntry entry)
            CopyEntry(entry, plainTextOnly: false);
    }

    private void BtnPreviewPlain_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is ClipboardEntry entry)
            CopyEntry(entry, plainTextOnly: true);
    }

    private void BtnPreviewSendToShelf_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is ClipboardEntry entry)
            SendToShelfRequested?.Invoke(entry);
    }

    private void BtnFavorite_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: ClipboardEntry entry })
            _service.ToggleFavorite(entry.Id);
    }

    private void BtnPin_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: ClipboardEntry entry })
            _service.TogglePin(entry.Id);
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: ClipboardEntry entry })
            _service.RemoveItem(entry.Id);
    }

    private void CopyEntry(ClipboardEntry entry, bool plainTextOnly)
    {
        if (_service.CopyToSystemClipboard(entry, plainTextOnly))
        {
            bool tr = LocalizationService.Instance.IsTurkish;
            NotificationRequested?.Invoke(plainTextOnly
                ? (tr ? "Pano · Düz metin kopyalandı" : "Clipboard · Plain text copied")
                : (tr ? "Pano · Öğe kopyalandı" : "Clipboard · Item copied"));
            CloseClipboard();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseClipboard();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Down && HistoryList.Items.Count > 0)
        {
            HistoryList.SelectedIndex = Math.Min(HistoryList.Items.Count - 1, HistoryList.SelectedIndex + 1);
            HistoryList.ScrollIntoView(HistoryList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && HistoryList.Items.Count > 0)
        {
            HistoryList.SelectedIndex = Math.Max(0, HistoryList.SelectedIndex - 1);
            HistoryList.ScrollIntoView(HistoryList.SelectedItem);
            e.Handled = true;
        }
        else if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.clipboard.plain_paste", e.Key, e.SystemKey, Keyboard.Modifiers) &&
                 HistoryList.SelectedItem is ClipboardEntry plainSelected)
        {
            CopyEntry(plainSelected, plainTextOnly: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && HistoryList.SelectedItem is ClipboardEntry selected)
        {
            CopyEntry(selected, plainTextOnly: false);
            e.Handled = true;
        }
        else if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.clipboard.send_to_shelf", e.Key, e.SystemKey, Keyboard.Modifiers) &&
                 HistoryList.SelectedItem is ClipboardEntry shelfSelected)
        {
            SendToShelfRequested?.Invoke(shelfSelected);
            e.Handled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _service.StateChanged -= _stateChangedHandler;
        LocalizationService.Instance.LanguageChanged -= RefreshLocalizedLabels;
        base.OnClosed(e);
    }
}
