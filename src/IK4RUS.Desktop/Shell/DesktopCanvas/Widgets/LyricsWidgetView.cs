using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Lyrics;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.DesignSystem.Themes;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Shell.DesktopCanvas;

// ==================== 19 — LYRICS WIDGET (SYNCED LRC + PLAIN FALLBACK + OFFSET + .LRC IMPORT) ====================
internal sealed class LyricsWidgetView : IWidgetView
{
    private readonly Grid _root = new();
    private readonly TextBlock _headerTitle = new() { FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _statusBadge = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 9.5 };
    private readonly TextBlock _prevLine = new() { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.62, Margin = new Thickness(0, 2, 0, 2) };
    private readonly TextBlock _currLine = new() { FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBlock _nextLine = new() { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.62, Margin = new Thickness(0, 2, 0, 2) };
    private readonly ScrollViewer _plainScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
    private readonly TextBlock _plainText = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _syncedStack = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _offsetMinusBtn;
    private readonly TextBlock _offsetLabel = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 9.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
    private readonly Button _offsetPlusBtn;
    private readonly Button _importBtn;
    private readonly Button _overlayBtn;

    private readonly Ik4rusServiceHub _hub;
    private readonly IDisposable _sub;
    private readonly IDisposable _tickSub;
    private readonly string _id;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();
    private LyricsStateSnapshot _latest = LyricsStateSnapshot.Empty();

    public string InstanceId => _id;
    public string WidgetTypeId => "lyrics";
    public FrameworkElement RootElement => _root;
    public string ActiveLineDisplayed => _currLine.Text;
    public string StatusBadgeDisplayed => _statusBadge.Text;

    public event Action? OpenOverlayRequested;

    public LyricsWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _hub = hub;

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Top row: Track title + source/status badge
        var topRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(_statusBadge, Dock.Right);
        _statusBadge.Margin = new Thickness(8, 0, 0, 0);
        _statusBadge.VerticalAlignment = VerticalAlignment.Center;
        topRow.Children.Add(_statusBadge);
        topRow.Children.Add(_headerTitle);
        Grid.SetRow(topRow, 0);
        _root.Children.Add(topRow);

        // Center: Synced 3-line stack OR scrollable plain text
        _syncedStack.Children.Add(_prevLine);
        _syncedStack.Children.Add(_currLine);
        _syncedStack.Children.Add(_nextLine);
        _plainScroll.Content = _plainText;

        var centerHost = new Grid();
        centerHost.Children.Add(_syncedStack);
        centerHost.Children.Add(_plainScroll);
        Grid.SetRow(centerHost, 1);
        _root.Children.Add(centerHost);

        // Bottom controls: Offset -250 / 0ms / +250, Import .lrc, Open Overlay
        var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 6, 0, 0) };
        var offsetPanel = new StackPanel { Orientation = Orientation.Horizontal };
        _offsetMinusBtn = WidgetUiFactory.MakeMiniButton("-250", WidgetUiFactory.L("Şarkı sözünü 250ms geciktir", "Delay lyrics by 250ms"), 9.5);
        _offsetMinusBtn.Click += (_, _) => _hub.Lyrics.AdjustPerTrackOffsetMs(-250);
        _offsetPlusBtn = WidgetUiFactory.MakeMiniButton("+250", WidgetUiFactory.L("Şarkı sözünü 250ms öne al", "Advance lyrics by 250ms"), 9.5);
        _offsetPlusBtn.Click += (_, _) => _hub.Lyrics.AdjustPerTrackOffsetMs(+250);
        _offsetLabel.Cursor = Cursors.Hand;
        _offsetLabel.ToolTip = WidgetUiFactory.L("Sıfırlamak için tıklayın", "Click to reset offset");
        _offsetLabel.MouseLeftButtonUp += (_, _) => _hub.Lyrics.ResetPerTrackOffset();
        offsetPanel.Children.Add(_offsetMinusBtn);
        offsetPanel.Children.Add(_offsetLabel);
        offsetPanel.Children.Add(_offsetPlusBtn);

        var actionPanel = new StackPanel { Orientation = Orientation.Horizontal };
        _importBtn = WidgetUiFactory.MakeMiniButton(".LRC", WidgetUiFactory.L("Yerel .lrc dosyası içe aktar", "Import local .lrc file"), 9.5);
        _importBtn.Margin = new Thickness(0, 0, 4, 0);
        _importBtn.Click += (_, _) => PromptImportLrc();
        _overlayBtn = WidgetUiFactory.MakeAccentButton("↗", WidgetUiFactory.L("Büyük Şarkı Sözü Katmanını Aç", "Open Lyrics Overlay"), 10);
        _overlayBtn.Click += (_, _) => OpenOverlayRequested?.Invoke();
        actionPanel.Children.Add(_importBtn);
        actionPanel.Children.Add(_overlayBtn);

        DockPanel.SetDock(offsetPanel, Dock.Left);
        DockPanel.SetDock(actionPanel, Dock.Right);
        footer.Children.Add(offsetPanel);
        footer.Children.Add(actionPanel);
        Grid.SetRow(footer, 2);
        _root.Children.Add(footer);

        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        _sub = hub.Lyrics.Subscribe(_id, snap =>
        {
            if (_root.Dispatcher.CheckAccess()) RenderState(snap);
            else _root.Dispatcher.BeginInvoke(() => RenderState(snap));
        });
        _tickSub = hub.WidgetRenderScheduler.Schedule(_id + ":sync", 250, () =>
        {
            if (_hub.Media.Current.IsPlaying && _latest.Status == LyricsStatusCode.ReadySynced)
                _hub.Lyrics.RefreshPosition(DateTime.UtcNow, forceEmit: false);
        }, config.IsVisible);
    }

    private void PromptImportLrc()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "LRC Lyrics (*.lrc;*.txt)|*.lrc;*.txt|All files (*.*)|*.*",
            Title = WidgetUiFactory.L("Yerel .lrc Dosyası İçe Aktar", "Import Local .lrc File")
        };
        if (dlg.ShowDialog() == true)
        {
            _hub.Lyrics.ImportManualLrcFile(dlg.FileName);
        }
    }

    private void RenderState(LyricsStateSnapshot snap)
    {
        _latest = snap;
        _headerTitle.Text = snap.HasTrack
            ? (string.IsNullOrWhiteSpace(snap.Artist) ? snap.Title : $"{snap.Title} · {snap.Artist}")
            : WidgetUiFactory.L("Şarkı Sözleri", "Lyrics");

        int eff = snap.EffectiveOffsetMs;
        _offsetLabel.Text = eff == 0 ? "0ms" : $"{(eff > 0 ? "+" : string.Empty)}{eff}ms";

        switch (snap.Status)
        {
            case LyricsStatusCode.ReadySynced:
                _syncedStack.Visibility = Visibility.Visible;
                _plainScroll.Visibility = Visibility.Collapsed;
                _statusBadge.Text = string.IsNullOrWhiteSpace(snap.Document.SourceLabel) ? "LRC" : snap.Document.SourceLabel;
                _prevLine.Text = snap.PreviousLineText;
                _currLine.Text = string.IsNullOrWhiteSpace(snap.CurrentLineText) ? "···" : snap.CurrentLineText;
                _nextLine.Text = snap.NextLineText;
                break;

            case LyricsStatusCode.ReadyPlain:
                _syncedStack.Visibility = Visibility.Collapsed;
                _plainScroll.Visibility = Visibility.Visible;
                _statusBadge.Text = WidgetUiFactory.L("DÜZ METİN", "PLAIN");
                _plainText.Text = string.Join(Environment.NewLine, snap.Document.PlainLines);
                break;

            case LyricsStatusCode.Instrumental:
                _syncedStack.Visibility = Visibility.Visible;
                _plainScroll.Visibility = Visibility.Collapsed;
                _statusBadge.Text = "INST";
                _prevLine.Text = string.Empty;
                _currLine.Text = WidgetUiFactory.L("Enstrümantal parça", "Instrumental track");
                _nextLine.Text = string.Empty;
                break;

            case LyricsStatusCode.Loading:
                _syncedStack.Visibility = Visibility.Visible;
                _plainScroll.Visibility = Visibility.Collapsed;
                _statusBadge.Text = "LRCLIB";
                _prevLine.Text = string.Empty;
                _currLine.Text = WidgetUiFactory.L("Şarkı sözleri aranıyor...", "Looking up lyrics...");
                _nextLine.Text = string.Empty;
                break;

            case LyricsStatusCode.OptInDisabled:
                _syncedStack.Visibility = Visibility.Visible;
                _plainScroll.Visibility = Visibility.Collapsed;
                _statusBadge.Text = WidgetUiFactory.L("ÇEVRİMDIŞI", "OFFLINE");
                _prevLine.Text = string.Empty;
                _currLine.Text = WidgetUiFactory.L("Çevrimiçi arama kapalı (isteğe bağlı)", "Online lookup is off (opt-in)");
                _nextLine.Text = WidgetUiFactory.L("Yerel .lrc içe aktarabilir veya Ayarlar'dan LRCLIB açabilirsiniz", "Import local .lrc or enable LRCLIB in Settings");
                break;

            case LyricsStatusCode.NotFound:
                _syncedStack.Visibility = Visibility.Visible;
                _plainScroll.Visibility = Visibility.Collapsed;
                _statusBadge.Text = "404";
                _prevLine.Text = string.Empty;
                _currLine.Text = WidgetUiFactory.L("Şarkı sözü bulunamadı", "No lyrics found");
                _nextLine.Text = WidgetUiFactory.L(".LRC düğmesiyle manuel ekleyebilirsiniz", "Use .LRC button to import manually");
                break;

            case LyricsStatusCode.NetworkError:
                _syncedStack.Visibility = Visibility.Visible;
                _plainScroll.Visibility = Visibility.Collapsed;
                _statusBadge.Text = "ERR";
                _prevLine.Text = string.Empty;
                _currLine.Text = WidgetUiFactory.L("LRCLIB erişilemedi", "LRCLIB unreachable");
                _nextLine.Text = snap.ErrorDetail ?? string.Empty;
                break;

            default:
                _syncedStack.Visibility = Visibility.Visible;
                _plainScroll.Visibility = Visibility.Collapsed;
                _statusBadge.Text = WidgetUiFactory.L("HAZIR", "IDLE");
                _prevLine.Text = string.Empty;
                _currLine.Text = WidgetUiFactory.L("Medya oynatıldığında sözler görünür", "Lyrics appear when media plays");
                _nextLine.Text = string.Empty;
                break;
        }
    }

    public void ApplyConfig(WidgetInstanceConfig config)
    {
        double scale = Math.Clamp(config.FontSizeScale, 0.75, 1.8);
        _currLine.FontSize = 14.5 * scale;
        _prevLine.FontSize = 11.5 * scale;
        _nextLine.FontSize = 11.5 * scale;
    }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _headerTitle.Foreground = _theme.SecondaryText;
        _statusBadge.Foreground = _theme.Accent;
        _prevLine.Foreground = _theme.MutedText;
        _currLine.Foreground = _theme.PrimaryText;
        _nextLine.Foreground = _theme.MutedText;
        _plainText.Foreground = _theme.PrimaryText;
        _offsetLabel.Foreground = _theme.SecondaryText;
        WidgetUiFactory.StyleButton(_offsetMinusBtn, _theme);
        WidgetUiFactory.StyleButton(_offsetPlusBtn, _theme);
        WidgetUiFactory.StyleButton(_importBtn, _theme);
        WidgetUiFactory.StyleButton(_overlayBtn, _theme, isActive: true);
    }

    public void Pause() { }
    public void Resume() => RenderState(_hub.Lyrics.Current);

    public void Dispose()
    {
        _sub.Dispose();
        _tickSub.Dispose();
    }
}
