using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.QuickPreview;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.QuickPreview;

public partial class QuickPreviewWindow : Window
{
    private readonly MonitorService _monitorService;
    private readonly DispatcherTimer _mediaTimer;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _pdfPageCts;
    private PdfPreviewSession? _activePdfSession;
    private UniversalPreviewOptions _options = UniversalPreviewOptions.Default;
    private int _pdfCurrentPage;
    private IReadOnlyList<string> _siblings = [];
    private int _currentIndex = -1;
    private string? _currentPath;
    private PreviewLoadResult? _lastResult;
    private double _zoom = 1.0;
    private bool _isPlayingMedia;
    private bool _updatingSlider;

    public bool IsPreviewOpen { get; private set; }
    internal bool HasActivePreviewImage => PreviewImage.Source is not null;
    internal bool HasActivePreviewText => !string.IsNullOrEmpty(TextPreviewBox.Text);
    internal bool IsMediaPlaying => _isPlayingMedia;
    internal bool IsOpenDefaultEnabled => BtnOpenDefault.IsEnabled;
    internal PreviewLoadResult? LastResult => _lastResult;

    public QuickPreviewWindow(MonitorService monitorService)
    {
        InitializeComponent();
        _monitorService = monitorService;

        _mediaTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _mediaTimer.Tick += MediaTimer_Tick;

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: false);
        };

        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        ApplyLocalization();
    }

    public void ConfigureOptions(UniversalPreviewOptions options)
    {
        _options = (options ?? UniversalPreviewOptions.Default).Normalize();
    }

    public void ApplyLocalization()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        Title = tr ? "IK4RUS Evrensel Önizleme" : "IK4RUS Universal Preview";
        LoadingLabel.Text = tr ? "Yükleniyor..." : "Loading...";
        BtnOpenDefault.Content = tr ? "Varsayılanla Aç" : "Open Default";
        BtnPrev.ToolTip = tr ? "Önceki dosya" : "Previous file";
        BtnNext.ToolTip = tr ? "Sonraki dosya" : "Next file";
        BtnPdfPrevPage.ToolTip = tr ? "Önceki sayfa" : "Previous page";
        BtnPdfNextPage.ToolTip = tr ? "Sonraki sayfa" : "Next page";
        BtnMediaStop.Content = tr ? "Durdur" : "Stop";
        BtnMediaPlayPause.Content = _isPlayingMedia
            ? (tr ? "Duraklat" : "Pause")
            : (tr ? "Oynat" : "Play");
        int capKb = Math.Max(64, _options.MaxTextPreviewBytes / 1024);
        TextTruncatedBanner.Text = tr
            ? $"Büyük dosya · ilk {capKb} KB salt okunur olarak gösteriliyor"
            : $"Large file · showing first {capKb} KB read-only";
        if (_activePdfSession is not null)
            UpdatePdfPageToolbar();
    }

    private void OnLanguageChanged()
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(ApplyLocalization);
    }

    public void PositionOnMonitorDpiSafe(MonitorInfoModel monitor)
    {
        double margin = 24.0;
        double maxW = Math.Max(MinWidth, monitor.WorkDipWidth - margin * 2);
        double maxH = Math.Max(MinHeight, monitor.WorkDipHeight - margin * 2);
        double targetW = Math.Clamp(Width > 0 ? Width : 780.0, MinWidth, maxW);
        double targetH = Math.Clamp(Height > 0 ? Height : 580.0, MinHeight, maxH);
        Width = targetW;
        Height = targetH;
        Left = monitor.WorkDipLeft + Math.Max(margin, (monitor.WorkDipWidth - targetW) / 2.0);
        Top = monitor.WorkDipTop + Math.Max(margin, (monitor.WorkDipHeight - targetH) / 2.0);
    }

    public void ApplyPanelOpacity(double opacity)
    {
        PreviewRoot.Opacity = Math.Clamp(opacity, 0.75, 1.0);
    }

    public async Task ToggleOrShowPathAsync(string path, MonitorInfoModel? monitor = null)
    {
        if (IsPreviewOpen && IsVisible && string.Equals(_currentPath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            ClosePreview();
            return;
        }

        await ShowPathAsync(path, monitor);
    }

    public async Task ShowPathAsync(string path, MonitorInfoModel? monitor = null)
    {
        string full = Path.GetFullPath(path);
        _siblings = QuickPreviewLoader.EnumerateSiblings(full);
        _currentIndex = -1;
        for (int i = 0; i < _siblings.Count; i++)
        {
            if (string.Equals(_siblings[i], full, StringComparison.OrdinalIgnoreCase))
            {
                _currentIndex = i;
                break;
            }
        }

        if (!IsVisible)
        {
            var m = monitor ?? _monitorService.ResolveTargetMonitor("Cursor", string.Empty);
            PositionOnMonitorDpiSafe(m);
            IsPreviewOpen = true;
            Show();
        }
        else
        {
            IsPreviewOpen = true;
        }

        Activate();
        await LoadCurrentAsync(full);
    }

    public void ClosePreview()
    {
        _loadCts?.Cancel();
        _pdfPageCts?.Cancel();
        DisposeActivePdfSession();
        StopMediaCleanly();
        ResetPanels();
        IsPreviewOpen = false;
        Hide();
    }

    protected override void OnClosed(EventArgs e)
    {
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _pdfPageCts?.Cancel();
        _pdfPageCts?.Dispose();
        DisposeActivePdfSession();
        StopMediaCleanly();
        base.OnClosed(e);
    }

    private void DisposeActivePdfSession()
    {
        _activePdfSession?.Dispose();
        _activePdfSession = null;
        _pdfCurrentPage = 0;
    }

    private async Task LoadCurrentAsync(string fullPath)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;

        _pdfPageCts?.Cancel();
        DisposeActivePdfSession();
        _currentPath = fullPath;
        StopMediaCleanly();
        ResetPanels();
        LoadingLabel.Visibility = Visibility.Visible;
        FileNameText.Text = Path.GetFileName(fullPath);
        SiblingCounterText.Text = _siblings.Count > 1 && _currentIndex >= 0
            ? $"{_currentIndex + 1} / {_siblings.Count}"
            : string.Empty;

        BtnPrev.IsEnabled = _siblings.Count > 1 && _currentIndex > 0;
        BtnNext.IsEnabled = _siblings.Count > 1 && _currentIndex >= 0 && _currentIndex < _siblings.Count - 1;

        try
        {
            var result = await QuickPreviewLoader.LoadAsync(fullPath, _options, token);
            if (token.IsCancellationRequested) return;
            RenderResult(result);
        }
        catch (OperationCanceledException) { }
    }

    public void RenderResult(PreviewLoadResult result)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        _lastResult = result;
        LoadingLabel.Visibility = Visibility.Collapsed;
        KindBadgeText.Text = result.KindTag;
        FileNameText.Text = result.DisplayName;
        BtnOpenDefault.IsEnabled = !result.IsExecutableBlocked && !result.IsNetworkPathBlocked;

        string resPart = string.IsNullOrEmpty(result.ResolutionLabel) ? string.Empty : $"{result.ResolutionLabel} · ";
        FooterMetaText.Text = tr
            ? $"{resPart}{result.SizeLabel} · Oluşturma {result.CreatedLocal:yyyy-MM-dd HH:mm} · Değiştirme {result.ModifiedLocal:yyyy-MM-dd HH:mm}"
            : $"{resPart}{result.SizeLabel} · Created {result.CreatedLocal:yyyy-MM-dd HH:mm} · Modified {result.ModifiedLocal:yyyy-MM-dd HH:mm}";

        if (!string.IsNullOrEmpty(result.ErrorMessage))
        {
            ShowInfoCard(result.DisplayName, result.KindTag, result.ErrorMessage, result.SafetyNote);
            return;
        }

        switch (result.Kind)
        {
            case PreviewContentKind.Image when result.Image is not null:
                _zoom = 1.0;
                ApplyZoom();
                PreviewImage.Source = result.Image;
                ZoomToolbar.Visibility = Visibility.Visible;
                ImageScrollViewer.Visibility = Visibility.Visible;
                break;

            case PreviewContentKind.Text:
            case PreviewContentKind.Markdown:
            case PreviewContentKind.Json:
            case PreviewContentKind.SourceCode:
            case PreviewContentKind.Table:
            case PreviewContentKind.Archive:
                bool useMono = result.Kind is PreviewContentKind.Json or PreviewContentKind.SourceCode or PreviewContentKind.Table or PreviewContentKind.Archive;
                TextPreviewBox.FontFamily = (System.Windows.Media.FontFamily)FindResource(useMono ? "FontMono" : "FontPrimary");
                TextPreviewBox.TextWrapping = result.Kind is PreviewContentKind.Table or PreviewContentKind.Archive
                    ? TextWrapping.NoWrap
                    : TextWrapping.Wrap;
                TextPreviewBox.Text = result.TextBody ?? string.Empty;
                bool showBanner = result.IsTextTruncated || result.TableTruncated || result.ArchiveTruncated || !string.IsNullOrWhiteSpace(result.SafetyNote);
                if (result.IsTextTruncated || result.TableTruncated || result.ArchiveTruncated)
                {
                    int capKb = Math.Max(64, _options.MaxTextPreviewBytes / 1024);
                    TextTruncatedBanner.Text = tr
                        ? $"Kısıtlı salt okunur görünüm (ilk {capKb} KB / üst sınır) · {result.SafetyNote}"
                        : $"Bounded read-only view (first {capKb} KB / cap) · {result.SafetyNote}";
                }
                else
                {
                    TextTruncatedBanner.Text = result.SafetyNote;
                }
                TextTruncatedBanner.Visibility = showBanner ? Visibility.Visible : Visibility.Collapsed;
                TextPreviewPanel.Visibility = Visibility.Visible;
                break;

            case PreviewContentKind.Audio:
            case PreviewContentKind.Video:
                if (result.MediaUri is not null)
                {
                    MediaPreviewPanel.Visibility = Visibility.Visible;
                    AudioCenterBadge.Visibility = result.Kind == PreviewContentKind.Audio ? Visibility.Visible : Visibility.Collapsed;
                    AudioTitleText.Text = string.IsNullOrWhiteSpace(result.MediaSummary)
                        ? result.DisplayName
                        : $"{result.DisplayName}\n{result.MediaSummary}";
                    // Strict safety: bind local URI with LoadedBehavior=Manual, NEVER auto-play!
                    MediaPlayer.Source = result.MediaUri;
                    MediaPlayer.Position = TimeSpan.Zero;
                    _isPlayingMedia = false;
                    BtnMediaPlayPause.Content = tr ? "Oynat" : "Play";
                }
                break;

            case PreviewContentKind.Pdf:
                if (result.PdfSession is not null && result.PdfFirstPageImage is not null)
                {
                    DisposeActivePdfSession();
                    _activePdfSession = result.PdfSession;
                    _pdfCurrentPage = 0;
                    _zoom = 1.0;
                    ApplyZoom();
                    PreviewImage.Source = result.PdfFirstPageImage;
                    PdfNavToolbar.Visibility = Visibility.Visible;
                    ZoomToolbar.Visibility = Visibility.Visible;
                    ImageScrollViewer.Visibility = Visibility.Visible;
                    UpdatePdfPageToolbar();
                }
                else
                {
                    result.PdfSession?.Dispose();
                    string pdfDetails = tr
                        ? $"PDF Sürümü: {result.PdfVersion}\nSayfa Sayısı: {(result.PdfPageCount > 0 ? result.PdfPageCount.ToString() : "Bilinmiyor")}\nBoyut: {result.SizeLabel}\n" +
                          (string.IsNullOrWhiteSpace(result.PdfTitle) ? string.Empty : $"Başlık: {result.PdfTitle}\n") + $"Yol: {result.FullPath}"
                        : $"PDF Version: {result.PdfVersion}\nPages: {(result.PdfPageCount > 0 ? result.PdfPageCount.ToString() : "Unknown")}\nSize: {result.SizeLabel}\n" +
                          (string.IsNullOrWhiteSpace(result.PdfTitle) ? string.Empty : $"Title: {result.PdfTitle}\n") + $"Path: {result.FullPath}";
                    ShowInfoCard(
                        result.DisplayName,
                        result.PdfIsPasswordProtected
                            ? (tr ? "Parola Korumalı PDF" : "Password-Protected PDF")
                            : (tr ? "PDF Belgesi (Salt Okunur)" : "PDF Document (Read-Only)"),
                        pdfDetails,
                        result.SafetyNote);
                }
                break;

            case PreviewContentKind.Folder:
                string listBody = result.FolderEntries.Count > 0
                    ? string.Join('\n', result.FolderEntries)
                    : (tr ? "(Boş klasör)" : "(Empty folder)");
                ShowInfoCard(result.DisplayName, $"{(tr ? "Klasör" : "Folder")} · {result.SizeLabel}", listBody, result.SafetyNote);
                break;

            default:
                string fallbackBody = tr
                    ? $"Biçim: {(string.IsNullOrEmpty(result.Extension) ? "Bilinmiyor" : result.Extension)}\nBoyut: {result.SizeLabel}\nYol: {result.FullPath}\nOluşturulma: {result.CreatedLocal:yyyy-MM-dd HH:mm:ss}\nDeğiştirilme: {result.ModifiedLocal:yyyy-MM-dd HH:mm:ss}"
                    : $"Format: {(string.IsNullOrEmpty(result.Extension) ? "Unknown" : result.Extension)}\nSize: {result.SizeLabel}\nPath: {result.FullPath}\nCreated: {result.CreatedLocal:yyyy-MM-dd HH:mm:ss}\nModified: {result.ModifiedLocal:yyyy-MM-dd HH:mm:ss}";
                ShowInfoCard(
                    result.DisplayName,
                    result.IsExecutableBlocked
                        ? (tr ? "Yürütülebilir Dosya (Engellendi)" : "Executable File (Blocked)")
                        : (tr ? "Desteklenmeyen Biçim (Bilgi Kartı)" : "Unsupported Format (Info Card)"),
                    fallbackBody,
                    result.SafetyNote);
                break;
        }
    }

    private void ShowInfoCard(string title, string subtitle, string body, string safety)
    {
        InfoCardTitle.Text = title;
        InfoCardSubtitle.Text = subtitle;
        InfoCardBody.Text = body;
        InfoCardSafety.Text = safety;
        InfoCardScroll.Visibility = Visibility.Visible;
    }

    private void ResetPanels()
    {
        PdfNavToolbar.Visibility = Visibility.Collapsed;
        ZoomToolbar.Visibility = Visibility.Collapsed;
        ImageScrollViewer.Visibility = Visibility.Collapsed;
        TextPreviewPanel.Visibility = Visibility.Collapsed;
        MediaPreviewPanel.Visibility = Visibility.Collapsed;
        InfoCardScroll.Visibility = Visibility.Collapsed;
        PreviewImage.Source = null;
        TextPreviewBox.Text = string.Empty;
    }

    private void UpdatePdfPageToolbar()
    {
        if (_activePdfSession is null) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        PdfPageIndicatorText.Text = tr
            ? $"Sayfa {_pdfCurrentPage + 1} / {_activePdfSession.PageCount}"
            : $"Page {_pdfCurrentPage + 1} / {_activePdfSession.PageCount}";
        BtnPdfPrevPage.IsEnabled = _pdfCurrentPage > 0;
        BtnPdfNextPage.IsEnabled = _pdfCurrentPage < _activePdfSession.PageCount - 1;
    }

    private async Task RenderActivePdfPageAsync(int pageIndex)
    {
        if (_activePdfSession is null) return;
        int clamped = Math.Clamp(pageIndex, 0, _activePdfSession.PageCount - 1);
        _pdfCurrentPage = clamped;
        UpdatePdfPageToolbar();

        _pdfPageCts?.Cancel();
        _pdfPageCts?.Dispose();
        _pdfPageCts = new CancellationTokenSource();
        var ct = _pdfPageCts.Token;

        try
        {
            double renderScale = Math.Clamp(_zoom, 1.0, 2.5);
            var bmp = await _activePdfSession.RenderPageAsync(clamped, renderScale, ct);
            if (!ct.IsCancellationRequested && bmp is not null)
            {
                PreviewImage.Source = bmp;
                ImageScrollViewer.ScrollToVerticalOffset(0);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async void BtnPdfPrevPage_Click(object sender, RoutedEventArgs e)
    {
        if (_activePdfSession is not null && _pdfCurrentPage > 0)
            await RenderActivePdfPageAsync(_pdfCurrentPage - 1);
    }

    private async void BtnPdfNextPage_Click(object sender, RoutedEventArgs e)
    {
        if (_activePdfSession is not null && _pdfCurrentPage < _activePdfSession.PageCount - 1)
            await RenderActivePdfPageAsync(_pdfCurrentPage + 1);
    }

    private void StopMediaCleanly()
    {
        _mediaTimer.Stop();
        _isPlayingMedia = false;
        try
        {
            MediaPlayer.Stop();
            MediaPlayer.Close();
            MediaPlayer.Source = null;
        }
        catch { }
    }

    private void ApplyZoom()
    {
        _zoom = Math.Clamp(_zoom, 0.25, 4.0);
        ImageZoomTransform.ScaleX = _zoom;
        ImageZoomTransform.ScaleY = _zoom;
        // Fit-to-viewport cleanly at <= 100% zoom; enable horizontal panning when zoomed in > 100%
        ImageScrollViewer.HorizontalScrollBarVisibility = _zoom <= 1.01
            ? System.Windows.Controls.ScrollBarVisibility.Disabled
            : System.Windows.Controls.ScrollBarVisibility.Auto;
        BtnZoomReset.Content = $"{Math.Round(_zoom * 100)}%";
    }

    private void BtnZoomIn_Click(object sender, RoutedEventArgs e) { _zoom += 0.25; ApplyZoom(); }
    private void BtnZoomOut_Click(object sender, RoutedEventArgs e) { _zoom -= 0.25; ApplyZoom(); }
    private void BtnZoomReset_Click(object sender, RoutedEventArgs e) { _zoom = 1.0; ApplyZoom(); }

    private async void ImageScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (ImageScrollViewer.Visibility != Visibility.Visible) return;

        // In PDF mode: Ctrl+Wheel zooms; plain Wheel navigates pages smoothly (or scrolls when zoomed in)
        if (_activePdfSession is not null)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            if (ctrl)
            {
                _zoom += e.Delta > 0 ? 0.15 : -0.15;
                ApplyZoom();
                e.Handled = true;
                await RenderActivePdfPageAsync(_pdfCurrentPage);
                return;
            }

            if (_zoom <= 1.05 || ImageScrollViewer.ScrollableHeight <= 4)
            {
                e.Handled = true;
                if (e.Delta < 0 && _pdfCurrentPage < _activePdfSession.PageCount - 1)
                    await RenderActivePdfPageAsync(_pdfCurrentPage + 1);
                else if (e.Delta > 0 && _pdfCurrentPage > 0)
                    await RenderActivePdfPageAsync(_pdfCurrentPage - 1);
            }
            return;
        }

        _zoom += e.Delta > 0 ? 0.15 : -0.15;
        ApplyZoom();
        e.Handled = true;
    }

    private async void BtnPrev_Click(object sender, RoutedEventArgs e) => await NavigateAsync(-1);
    private async void BtnNext_Click(object sender, RoutedEventArgs e) => await NavigateAsync(+1);

    private async Task NavigateAsync(int delta)
    {
        if (_siblings.Count <= 1 || _currentIndex < 0) return;
        int next = _currentIndex + delta;
        if (next < 0 || next >= _siblings.Count) return;
        _currentIndex = next;
        await LoadCurrentAsync(_siblings[_currentIndex]);
    }

    private void BtnOpenDefault_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_currentPath)) return;
        try
        {
            Process.Start(new ProcessStartInfo(_currentPath) { UseShellExecute = true });
            ClosePreview();
        }
        catch { }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => ClosePreview();

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void BtnMediaPlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlayingMedia)
        {
            MediaPlayer.Pause();
            _isPlayingMedia = false;
            _mediaTimer.Stop();
            BtnMediaPlayPause.Content = LocalizationService.Instance.IsTurkish ? "Oynat" : "Play";
        }
        else
        {
            MediaPlayer.Play();
            _isPlayingMedia = true;
            _mediaTimer.Start();
            BtnMediaPlayPause.Content = LocalizationService.Instance.IsTurkish ? "Duraklat" : "Pause";
        }
    }

    private void BtnMediaStop_Click(object sender, RoutedEventArgs e)
    {
        MediaPlayer.Stop();
        _isPlayingMedia = false;
        _mediaTimer.Stop();
        BtnMediaPlayPause.Content = LocalizationService.Instance.IsTurkish ? "Oynat" : "Play";
    }

    private void MediaPlayer_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (MediaPlayer.NaturalDuration.HasTimeSpan)
        {
            _updatingSlider = true;
            MediaScrubSlider.Maximum = MediaPlayer.NaturalDuration.TimeSpan.TotalSeconds;
            MediaScrubSlider.Value = 0;
            _updatingSlider = false;
            UpdateMediaTimeText();
        }
    }

    private void MediaPlayer_MediaEnded(object sender, RoutedEventArgs e)
    {
        _isPlayingMedia = false;
        _mediaTimer.Stop();
        BtnMediaPlayPause.Content = LocalizationService.Instance.IsTurkish ? "Oynat" : "Play";
    }

    private void MediaTimer_Tick(object? sender, EventArgs e)
    {
        if (!MediaPlayer.NaturalDuration.HasTimeSpan) return;
        _updatingSlider = true;
        MediaScrubSlider.Value = MediaPlayer.Position.TotalSeconds;
        _updatingSlider = false;
        UpdateMediaTimeText();
    }

    private void MediaScrubSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSlider || !MediaPlayer.NaturalDuration.HasTimeSpan) return;
        MediaPlayer.Position = TimeSpan.FromSeconds(e.NewValue);
        UpdateMediaTimeText();
    }

    private void UpdateMediaTimeText()
    {
        var cur = MediaPlayer.Position;
        var tot = MediaPlayer.NaturalDuration.HasTimeSpan ? MediaPlayer.NaturalDuration.TimeSpan : TimeSpan.Zero;
        MediaTimeText.Text = $"{cur:mm\\:ss} / {tot:mm\\:ss}";
    }

    private async void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Escape)
        {
            ClosePreview();
            e.Handled = true;
        }
        else if (e.Key == Key.Left)
        {
            await NavigateAsync(-1);
            e.Handled = true;
        }
        else if (e.Key == Key.Right)
        {
            await NavigateAsync(+1);
            e.Handled = true;
        }
        else if (ImageScrollViewer.Visibility == Visibility.Visible)
        {
            if (e.Key is Key.OemPlus or Key.Add) { _zoom += 0.25; ApplyZoom(); e.Handled = true; }
            else if (e.Key is Key.OemMinus or Key.Subtract) { _zoom -= 0.25; ApplyZoom(); e.Handled = true; }
            else if (e.Key is Key.D0 or Key.NumPad0) { _zoom = 1.0; ApplyZoom(); e.Handled = true; }
        }
    }
}
