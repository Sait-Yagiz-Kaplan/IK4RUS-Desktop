using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using IK4RUS.Desktop.Core.Lyrics;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Shell.Lyrics;

/// <summary>
/// Surface 3 — Larger Album-Palette Lyrics Overlay Window.
/// Dynamically derives contrast-checked ambient tint from active track artwork,
/// renders clickable-to-seek synced LRC lines, plain fallback, manual offset controls, and .lrc import.
/// </summary>
public partial class LyricsOverlayWindow : Window
{
    private readonly LyricsEngineService _lyrics;
    private readonly MediaSessionService _media;
    private readonly MonitorService _monitorService;
    private readonly DispatcherTimer _syncTimer;
    private IDisposable? _lyricsSub;
    private IDisposable? _mediaSub;
    private LyricsStateSnapshot _latestLyrics = LyricsStateSnapshot.Empty();
    private MediaPlaybackSnapshot _latestMedia = MediaPlaybackSnapshot.Empty;
    private string _renderedDocKey = string.Empty;
    private int _renderedLineCount;
    private Brush _activeLineBrush;
    private Brush _inactiveLineBrush;
    private bool _isOpen;

    public bool IsOverlayOpen => _isOpen;

    public LyricsOverlayWindow(
        LyricsEngineService lyrics,
        MediaSessionService media,
        MonitorService monitorService)
    {
        InitializeComponent();
        _lyrics = lyrics;
        _media = media;
        _monitorService = monitorService;

        _activeLineBrush = TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen;
        _inactiveLineBrush = TryFindResource("SecondaryBrush") as Brush ?? Brushes.Gray;

        _syncTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(220)
        };
        _syncTimer.Tick += (_, _) =>
        {
            if (_isOpen && _latestMedia.IsPlaying && _latestLyrics.Status == LyricsStatusCode.ReadySynced)
            {
                _lyrics.RefreshPosition(DateTime.UtcNow, forceEmit: false);
            }
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: false);
        };

        LocalizationService.Instance.LanguageChanged += RefreshLocalizedLabels;
        RefreshLocalizedLabels();
    }

    public void Toggle(MonitorInfoModel? targetMonitor = null)
    {
        if (_isOpen && IsVisible) CloseOverlay();
        else OpenOverlay(targetMonitor ?? _monitorService.ResolveTargetMonitor("Cursor", string.Empty));
    }

    public void OpenOverlay(MonitorInfoModel monitor)
    {
        _isOpen = true;
        EnsureSubscribed();

        Left = monitor.WorkDipLeft + Math.Max(20, (monitor.WorkDipWidth - Width) / 2.0);
        Top = monitor.WorkDipTop + Math.Max(40, (monitor.WorkDipHeight - Height) / 2.0);

        if (!IsVisible) Show();
        Activate();
        _syncTimer.Start();
        RenderMedia(_media.Current);
        RenderLyrics(_lyrics.Current);
    }

    public void CloseOverlay()
    {
        _isOpen = false;
        _syncTimer.Stop();
        Unsubscribe();
        Hide();
    }

    public void ApplyPanelOpacity(double opacity)
    {
        OverlayRoot.Opacity = Math.Clamp(opacity, 0.78, 1.0);
    }

    private void EnsureSubscribed()
    {
        _mediaSub ??= _media.Subscribe("lyrics-overlay", snap =>
        {
            if (Dispatcher.CheckAccess()) RenderMedia(snap);
            else Dispatcher.BeginInvoke(() => RenderMedia(snap));
        });
        _lyricsSub ??= _lyrics.Subscribe("lyrics-overlay", snap =>
        {
            if (Dispatcher.CheckAccess()) RenderLyrics(snap);
            else Dispatcher.BeginInvoke(() => RenderLyrics(snap));
        });
    }

    private void Unsubscribe()
    {
        _lyricsSub?.Dispose();
        _lyricsSub = null;
        _mediaSub?.Dispose();
        _mediaSub = null;
    }

    private void RenderMedia(MediaPlaybackSnapshot snap)
    {
        _latestMedia = snap;
        AlbumArtImage.Source = snap.AlbumArt;

        var surfaceColor = (TryFindResource("OverlaySurfaceBrush") as SolidColorBrush)?.Color ?? Color.FromRgb(16, 20, 18);
        if (snap.DominantAccentColor.HasValue)
        {
            var raw = snap.DominantAccentColor.Value;
            var wash = new LinearGradientBrush(
                Color.FromArgb(0x88, raw.R, raw.G, raw.B),
                Color.FromArgb(0x00, raw.R, raw.G, raw.B),
                new Point(0.5, 0),
                new Point(0.5, 1));
            wash.Freeze();
            AlbumPaletteWash.Background = wash;

            var contrastSafe = ThemeColorMath.EnsureMinimumContrast(raw, surfaceColor, minRatio: 4.8);
            var b = new SolidColorBrush(contrastSafe);
            b.Freeze();
            _activeLineBrush = b;
            SourceBadgeText.Foreground = b;
        }
        else
        {
            AlbumPaletteWash.Background = Brushes.Transparent;
            _activeLineBrush = TryFindResource("AccentBrush") as Brush ?? Brushes.LightGreen;
            SourceBadgeText.Foreground = _activeLineBrush;
        }

        _inactiveLineBrush = TryFindResource("SecondaryBrush") as Brush ?? Brushes.Gray;
        HighlightActiveLine(_latestLyrics.ActiveLineIndex);
    }

    private void RenderLyrics(LyricsStateSnapshot snap)
    {
        _latestLyrics = snap;
        bool tr = LocalizationService.Instance.IsTurkish;

        TrackTitleText.Text = snap.HasTrack ? snap.Title : (tr ? "Şarkı Sözleri" : "Lyrics");
        TrackArtistText.Text = snap.HasTrack
            ? (string.IsNullOrWhiteSpace(snap.Album) ? snap.Artist : $"{snap.Artist} · {snap.Album}")
            : (tr ? "Aktif medya oturumu bekleniyor" : "Waiting for active media session");

        int eff = snap.EffectiveOffsetMs;
        BtnOffsetReset.Content = eff == 0 ? "0 ms" : $"{(eff > 0 ? "+" : string.Empty)}{eff} ms";

        if (snap.Status == LyricsStatusCode.ReadySynced)
        {
            SourceBadgeText.Text = string.IsNullOrWhiteSpace(snap.Document.SourceLabel) ? "SYNCED LRC" : snap.Document.SourceLabel.ToUpperInvariant();
            SyncedLinesList.Visibility = Visibility.Visible;
            PlainLyricsViewer.Visibility = Visibility.Collapsed;
            EmptyStatusPanel.Visibility = Visibility.Collapsed;

            string docIdentity = $"{snap.CacheKey}|{snap.Document.Source}|{snap.Document.SyncedLines.Count}";
            if (!string.Equals(docIdentity, _renderedDocKey, StringComparison.Ordinal) || _renderedLineCount != snap.Document.SyncedLines.Count)
            {
                _renderedDocKey = docIdentity;
                _renderedLineCount = snap.Document.SyncedLines.Count;
                RebuildSyncedLinesList(snap.Document.SyncedLines);
            }

            HighlightActiveLine(snap.ActiveLineIndex);
            return;
        }

        if (snap.Status == LyricsStatusCode.ReadyPlain)
        {
            SourceBadgeText.Text = tr ? "DÜZ METİN" : "PLAIN LYRICS";
            SyncedLinesList.Visibility = Visibility.Collapsed;
            PlainLyricsViewer.Visibility = Visibility.Visible;
            EmptyStatusPanel.Visibility = Visibility.Collapsed;
            PlainLyricsText.Text = string.Join(Environment.NewLine, snap.Document.PlainLines);
            return;
        }

        SyncedLinesList.Visibility = Visibility.Collapsed;
        PlainLyricsViewer.Visibility = Visibility.Collapsed;
        EmptyStatusPanel.Visibility = Visibility.Visible;

        switch (snap.Status)
        {
            case LyricsStatusCode.Instrumental:
                SourceBadgeText.Text = "INSTRUMENTAL";
                EmptyStatusTitle.Text = tr ? "Enstrümantal Parça" : "Instrumental Track";
                EmptyStatusSub.Text = tr ? "Bu parça için söz bulunmuyor." : "This track is marked as instrumental.";
                break;
            case LyricsStatusCode.Loading:
                SourceBadgeText.Text = "LRCLIB";
                EmptyStatusTitle.Text = tr ? "Şarkı sözleri aranıyor..." : "Looking up lyrics...";
                EmptyStatusSub.Text = string.Empty;
                break;
            case LyricsStatusCode.OptInDisabled:
                SourceBadgeText.Text = tr ? "ÇEVRİMDIŞI" : "OFFLINE";
                EmptyStatusTitle.Text = tr ? "Çevrimiçi LRCLIB araması kapalı" : "Online LRCLIB lookup is disabled";
                EmptyStatusSub.Text = tr
                    ? "Gizlilik gereği şarkı bilgileri otomatik gönderilmez. Aşağıdan yerel .lrc içe aktarabilir veya Ayarlar'dan LRCLIB'i isteğe bağlı açabilirsiniz."
                    : "Track metadata is never sent automatically. Import a local .lrc file below or opt in to LRCLIB in Settings.";
                break;
            case LyricsStatusCode.NotFound:
                SourceBadgeText.Text = "NOT FOUND";
                EmptyStatusTitle.Text = tr ? "Şarkı sözü bulunamadı" : "No lyrics found";
                EmptyStatusSub.Text = tr
                    ? "Bu parça için eşleşen kayıt bulunamadı. Yerel .lrc dosyası içe aktarabilirsiniz."
                    : "No matching record found for this track. You can import a local .lrc file.";
                break;
            case LyricsStatusCode.NetworkError:
                SourceBadgeText.Text = "ERROR";
                EmptyStatusTitle.Text = tr ? "Bağlantı hatası" : "Connection error";
                EmptyStatusSub.Text = snap.ErrorDetail ?? (tr ? "LRCLIB servisine ulaşılamadı." : "Could not reach LRCLIB.");
                break;
            default:
                SourceBadgeText.Text = tr ? "HAZIR" : "IDLE";
                EmptyStatusTitle.Text = tr ? "Aktif medya yok" : "No active media";
                EmptyStatusSub.Text = tr
                    ? "Bir parça oynatıldığında senkronize şarkı sözleri burada görüntülenir."
                    : "Synced lyrics will appear here when media is playing.";
                break;
        }
    }

    private void RebuildSyncedLinesList(IReadOnlyList<LyricLine> lines)
    {
        SyncedLinesList.Items.Clear();
        foreach (var line in lines)
        {
            var tb = new TextBlock
            {
                Text = line.Text,
                FontFamily = TryFindResource("FontPrimary") as FontFamily ?? new FontFamily("Segoe UI"),
                FontSize = 14,
                Foreground = _inactiveLineBrush,
                TextWrapping = TextWrapping.Wrap,
                Tag = line.Timestamp,
                Opacity = 0.72
            };
            SyncedLinesList.Items.Add(tb);
        }
    }

    private void HighlightActiveLine(int activeIdx)
    {
        for (int i = 0; i < SyncedLinesList.Items.Count; i++)
        {
            if (SyncedLinesList.Items[i] is not TextBlock tb) continue;
            bool isActive = i == activeIdx;
            tb.FontSize = isActive ? 18 : 14;
            tb.FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal;
            tb.Foreground = isActive ? _activeLineBrush : _inactiveLineBrush;
            tb.Opacity = isActive ? 1.0 : (Math.Abs(i - activeIdx) == 1 ? 0.80 : 0.50);
        }

        if (activeIdx >= 0 && activeIdx < SyncedLinesList.Items.Count)
        {
            SyncedLinesList.ScrollIntoView(SyncedLinesList.Items[activeIdx]);
        }
    }

    private void SyncedLinesList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_latestMedia.HasActiveSession || !_latestMedia.CanSeek) return;
        if (SyncedLinesList.SelectedItem is TextBlock { Tag: TimeSpan ts })
        {
            var seekTarget = ts - TimeSpan.FromMilliseconds(_latestLyrics.EffectiveOffsetMs);
            if (seekTarget < TimeSpan.Zero) seekTarget = TimeSpan.Zero;
            _ = _media.SeekAsync(seekTarget);
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void BtnPinTop_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        BtnPinTop.Opacity = Topmost ? 1.0 : 0.45;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseOverlay();
    private void BtnOffsetMinus_Click(object sender, RoutedEventArgs e) => _lyrics.AdjustPerTrackOffsetMs(-250);
    private void BtnOffsetReset_Click(object sender, RoutedEventArgs e) => _lyrics.ResetPerTrackOffset();
    private void BtnOffsetPlus_Click(object sender, RoutedEventArgs e) => _lyrics.AdjustPerTrackOffsetMs(+250);

    private void BtnImportLrc_Click(object sender, RoutedEventArgs e)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var dlg = new OpenFileDialog
        {
            Filter = "LRC Lyrics (*.lrc;*.txt)|*.lrc;*.txt|All files (*.*)|*.*",
            Title = tr ? "Yerel .lrc Dosyası İçe Aktar" : "Import Local .lrc File"
        };
        if (dlg.ShowDialog() == true)
        {
            _lyrics.ImportManualLrcFile(dlg.FileName);
        }
    }

    private void RefreshLocalizedLabels()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        BtnImportLrc.Content = tr ? ".LRC İçe Aktar" : "Import .LRC";
        BtnPinTop.ToolTip = tr ? "Her zaman üstte" : "Always on top";
        if (_isOpen) RenderLyrics(_lyrics.Current);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseOverlay();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _syncTimer.Stop();
        Unsubscribe();
        LocalizationService.Instance.LanguageChanged -= RefreshLocalizedLabels;
        base.OnClosed(e);
    }
}
