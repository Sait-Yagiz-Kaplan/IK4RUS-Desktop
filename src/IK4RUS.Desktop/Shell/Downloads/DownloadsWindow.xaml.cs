using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using IK4RUS.Desktop.Core.Downloads;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Shelf;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Downloads;

public partial class DownloadsWindow : Window
{
    private readonly DownloadManagerService _service;
    private readonly MonitorService _monitorService;
    private readonly Func<ShelfService> _shelfProvider;
    private readonly Action _historyChangedHandler;

    private string _categoryFilter = "All";
    private string _dateFilter = "All";
    private string _sizeFilter = "All";
    private bool _isOpen;

    public bool IsDownloadsOpen => _isOpen;
    public event Action<string>? NotificationRequested;

    public DownloadsWindow(
        DownloadManagerService service,
        MonitorService monitorService,
        Func<ShelfService> shelfProvider)
    {
        InitializeComponent();
        _service = service;
        _monitorService = monitorService;
        _shelfProvider = shelfProvider;

        _historyChangedHandler = () => Dispatcher.BeginInvoke(RefreshView);
        _service.HistoryChanged += _historyChangedHandler;
        LocalizationService.Instance.LanguageChanged += RefreshLocalizedLabels;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: false);
        };

        RefreshLocalizedLabels();
        RefreshView();
    }

    public void ApplyPanelOpacity(double opacity)
    {
        DownloadsRoot.Opacity = Math.Clamp(opacity, 0.78, 1.0);
    }

    public void Toggle(MonitorInfoModel? monitor = null)
    {
        if (_isOpen && IsVisible) CloseDownloads();
        else OpenDownloads(monitor ?? _monitorService.ResolveTargetMonitor("Cursor", string.Empty));
    }

    public void OpenDownloads(MonitorInfoModel monitor)
    {
        _isOpen = true;
        _service.RefreshExistenceStatus();
        RefreshView();

        Left = monitor.WorkDipLeft + Math.Max(16, (monitor.WorkDipWidth - Width) / 2.0);
        Top = monitor.WorkDipTop + Math.Max(36, (monitor.WorkDipHeight - Height) / 2.2);

        if (!IsVisible) Show();
        Activate();
        SearchBox.Focus();
    }

    public void CloseDownloads()
    {
        _isOpen = false;
        Hide();
    }

    public void RefreshView()
    {
        var results = _service.Query(SearchBox.Text, _dateFilter, _categoryFilter, _sizeFilter);
        DownloadsList.ItemsSource = results;
        CountBadge.Text = results.Count.ToString();
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        DownloadsList.Visibility = results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyStatePanel.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool tr = LocalizationService.Instance.IsTurkish;
        var dirs = _service.WatchedDirectories;
        FooterStatusText.Text = dirs.Count > 0
            ? (tr ? $"İzlenen: {string.Join(" | ", dirs)}" : $"Watching: {string.Join(" | ", dirs)}")
            : (tr ? "İzleme devre dışı" : "Watching disabled");

        UpdateFilterHighlights();
    }

    private void RefreshLocalizedLabels()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        TitleText.Text = tr ? "Akıllı İndirmeler" : "Smart Downloads";
        BtnClearHistory.Content = tr ? "Geçmişi Temizle" : "Clear History";
        SearchPlaceholder.Text = tr ? "İndirilen dosyalarda ara..." : "Search downloads...";
        CatAll.Content = tr ? "Tümü" : "All";
        CatArchives.Content = tr ? "Arşiv" : "Archives";
        CatDocuments.Content = tr ? "Belge" : "Docs";
        CatImages.Content = tr ? "Görsel" : "Images";
        CatInstallers.Content = tr ? "Kurulum" : "Installers";
        CatMedia.Content = tr ? "Medya" : "Media";
        DateAll.Content = tr ? "Tüm Tarihler" : "Any Date";
        DateToday.Content = tr ? "Bugün" : "Today";
        Date7d.Content = tr ? "7 Gün" : "7 Days";
        SizeAll.Content = tr ? "Tüm Boyut" : "Any Size";
        EmptyTitleText.Text = tr ? "Henüz kaydedilen indirme yok" : "No downloads recorded yet";
        EmptySubText.Text = tr
            ? "İzlenen klasörlere tamamlanan indirmeler burada listelenir. Dosyalar asla otomatik taşınmaz veya silinmez."
            : "Completed downloads in watched folders appear here. Files are never moved, renamed, or deleted automatically.";
        RefreshView();
    }

    private void UpdateFilterHighlights()
    {
        var accent = (System.Windows.Media.Brush)FindResource("AccentBrush");
        var secondary = (System.Windows.Media.Brush)FindResource("SecondaryBrush");

        foreach (var btn in new[] { CatAll, CatArchives, CatDocuments, CatImages, CatInstallers, CatMedia })
            btn.Foreground = string.Equals(btn.Tag?.ToString(), _categoryFilter, StringComparison.OrdinalIgnoreCase) ? accent : secondary;

        foreach (var btn in new[] { DateAll, DateToday, Date7d })
            btn.Foreground = string.Equals(btn.Tag?.ToString(), _dateFilter, StringComparison.OrdinalIgnoreCase) ? accent : secondary;

        foreach (var btn in new[] { SizeAll, SizeLarge })
            btn.Foreground = string.Equals(btn.Tag?.ToString(), _sizeFilter, StringComparison.OrdinalIgnoreCase) ? accent : secondary;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshView();

    private void CategoryFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag }) { _categoryFilter = tag; RefreshView(); }
    }

    private void DateFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag }) { _dateFilter = tag; RefreshView(); }
    }

    private void SizeFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag }) { _sizeFilter = tag; RefreshView(); }
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        _service.RefreshExistenceStatus();
        RefreshView();
    }

    private void BtnClearHistory_Click(object sender, RoutedEventArgs e) => _service.ClearHistory();
    private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseDownloads();

    private void BtnOpen_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DownloadHistoryEntry entry }) _service.OpenFileExplicit(entry);
    }

    private void BtnReveal_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DownloadHistoryEntry entry }) _service.RevealInExplorerExplicit(entry);
    }

    private void BtnShelf_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DownloadHistoryEntry entry })
        {
            var shelf = _shelfProvider();
            bool ok = _service.SendToShelfExplicit(entry, shelf);
            bool tr = LocalizationService.Instance.IsTurkish;
            if (ok)
                NotificationRequested?.Invoke(tr
                    ? $"Raf [{shelf.ActiveShelf.Name}] · {entry.FileName}"
                    : $"Shelf [{shelf.ActiveShelf.Name}] · {entry.FileName}");
        }
    }

    private void BtnCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DownloadHistoryEntry entry })
        {
            try
            {
                System.Windows.Clipboard.SetText(entry.FullPath, TextDataFormat.UnicodeText);
                bool tr = LocalizationService.Instance.IsTurkish;
                NotificationRequested?.Invoke(tr ? "Dosya yolu kopyalandı" : "File path copied");
            }
            catch { }
        }
    }

    private async void BtnExtractZip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DownloadHistoryEntry entry }) return;
        var res = await _service.ExtractZipExplicitAsync(entry);
        bool tr = LocalizationService.Instance.IsTurkish;
        NotificationRequested?.Invoke(res.Success
            ? (tr ? $"ZIP çıkarıldı · {res.ExtractedFileCount} dosya" : $"ZIP extracted · {res.ExtractedFileCount} files")
            : res.Message);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseDownloads();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _service.HistoryChanged -= _historyChangedHandler;
        LocalizationService.Instance.LanguageChanged -= RefreshLocalizedLabels;
        base.OnClosed(e);
    }
}
