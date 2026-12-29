using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.ControlCenter;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Controls;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Shell.DynamicCore;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Shell.DesktopCanvas;

// ==================== 07 — MEDIA (REAL GSMTC ART, TRANSPORT CONTROLS, CLICKABLE SEEK, SOURCE SWITCH) ====================
internal sealed class MediaWidgetView : IWidgetView
{
    private readonly Grid _root = new();
    private readonly Border _artHost = new() { Width = 54, Height = 54, CornerRadius = new CornerRadius(9), ClipToBounds = true, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Image _artImage = new() { Stretch = Stretch.UniformToFill };
    private readonly System.Windows.Shapes.Path _artFallback;
    private readonly TextBlock _sourceBadge = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 9.5, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _pinSourceBtn;
    private readonly Button _sourceCycleBtn;
    private readonly TextBlock _title = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _artist = new() { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _progressTrack = new() { Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 6, 0, 2), Cursor = Cursors.Hand };
    private readonly Border _progressFill = new() { Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly TextBlock _timeText = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 9.5 };
    private readonly Button _prevBtn;
    private readonly Button _playPauseBtn;
    private readonly Button _nextBtn;

    private readonly Ik4rusServiceHub _hub;
    private readonly IDisposable _sub;
    private readonly IDisposable _tickSub;
    private readonly string _id;
    private MediaPlaybackSnapshot _latest = MediaPlaybackSnapshot.Empty;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "media";
    public FrameworkElement RootElement => _root;
    public bool CanClickPlayPause => _playPauseBtn.IsEnabled;
    public bool CanClickNext => _nextBtn.IsEnabled;
    public bool CanClickPrev => _prevBtn.IsEnabled;
    public bool IsCurrentSourcePinned => _latest.IsSourcePinned;
    public string SourceBadgeText => _sourceBadge.Text;

    public MediaWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _hub = hub;

        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _artFallback = WidgetUiFactory.MakeVectorIcon("IconMusic", 22, _theme.SecondaryText);
        var artGrid = new Grid();
        artGrid.Children.Add(_artFallback);
        artGrid.Children.Add(_artImage);
        _artHost.Child = artGrid;
        Grid.SetColumn(_artHost, 0);
        _root.Children.Add(_artHost);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        var srcRow = new DockPanel { LastChildFill = false };
        _pinSourceBtn = WidgetUiFactory.MakeMiniButton("📌", WidgetUiFactory.L("Aktif medya kaynağını sabitle / sabitlemeyi kaldır", "Pin / unpin active media source"), 9.5);
        _pinSourceBtn.Visibility = Visibility.Collapsed;
        _pinSourceBtn.Margin = new Thickness(3, 0, 0, 0);
        _pinSourceBtn.Click += (_, _) => TriggerTogglePin();
        _sourceCycleBtn = WidgetUiFactory.MakeMiniButton("⇄", WidgetUiFactory.L("Medya kaynağı seç / değiştir", "Select / switch media source"), 9.5);
        _sourceCycleBtn.Visibility = Visibility.Collapsed;
        _sourceCycleBtn.Click += (_, _) => OpenSourcePickerMenu();
        DockPanel.SetDock(_sourceBadge, Dock.Left);
        DockPanel.SetDock(_pinSourceBtn, Dock.Right);
        DockPanel.SetDock(_sourceCycleBtn, Dock.Right);
        srcRow.Children.Add(_sourceBadge);
        srcRow.Children.Add(_pinSourceBtn);
        srcRow.Children.Add(_sourceCycleBtn);

        _progressTrack.Child = _progressFill;
        _progressTrack.MouseLeftButtonUp += OnProgressTrackClick;

        var controlsRow = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 4, 0, 0) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        _prevBtn = WidgetUiFactory.MakeMiniButton(string.Empty, WidgetUiFactory.L("Önceki", "Previous"), 10);
        _prevBtn.Content = WidgetUiFactory.MakeVectorIcon("IconPrev", 11, _theme.PrimaryText, filled: true);
        _prevBtn.Click += (_, _) => _ = _hub.Media.PreviousTrackAsync();
        _playPauseBtn = WidgetUiFactory.MakeAccentButton(string.Empty, WidgetUiFactory.L("Oynat / Duraklat", "Play / Pause"), 10);
        _playPauseBtn.Content = WidgetUiFactory.MakeVectorIcon("IconPlay", 11, _theme.Accent, filled: true);
        _playPauseBtn.Click += (_, _) => _ = _hub.Media.TogglePlayPauseAsync();
        _nextBtn = WidgetUiFactory.MakeMiniButton(string.Empty, WidgetUiFactory.L("Sonraki", "Next"), 10);
        _nextBtn.Content = WidgetUiFactory.MakeVectorIcon("IconNext", 11, _theme.PrimaryText, filled: true);
        _nextBtn.Click += (_, _) => _ = _hub.Media.NextTrackAsync();
        btns.Children.Add(_prevBtn);
        btns.Children.Add(_playPauseBtn);
        btns.Children.Add(_nextBtn);

        DockPanel.SetDock(btns, Dock.Left);
        DockPanel.SetDock(_timeText, Dock.Right);
        _timeText.VerticalAlignment = VerticalAlignment.Center;
        controlsRow.Children.Add(btns);
        controlsRow.Children.Add(_timeText);

        right.Children.Add(srcRow);
        right.Children.Add(_title);
        right.Children.Add(_artist);
        right.Children.Add(_progressTrack);
        right.Children.Add(controlsRow);
        Grid.SetColumn(right, 1);
        _root.Children.Add(right);

        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        _sub = hub.Media.Subscribe(_id, snap => _root.Dispatcher.BeginInvoke(() => RenderSnapshot(snap)));
        _tickSub = hub.WidgetRenderScheduler.Schedule(_id + ":progress", 1000, () => _root.Dispatcher.BeginInvoke(UpdateProgressOnly), config.IsVisible);
    }

    public bool TriggerTogglePin() => _hub.Media.TogglePinCurrentSource();

    public bool SelectSourceByKey(string sessionKey)
    {
        if (string.IsNullOrWhiteSpace(sessionKey)) return false;
        _hub.Media.SelectOrPinSource(sessionKey, pin: _hub.Media.IsSourcePinned);
        return true;
    }

    private void OpenSourcePickerMenu()
    {
        var srcs = _latest.AvailableSources;
        if (srcs.Count <= 1) return;
        var menu = new ContextMenu();
        if (Application.Current?.TryFindResource("SmokedContextMenuStyle") is Style cmStyle)
            menu.Style = cmStyle;
        foreach (var src in srcs)
        {
            string key = src.SessionKey;
            string prefix = src.IsSelected ? "✓ " : "   ";
            string state = src.IsPlaying ? " ▶" : "";
            var mi = new MenuItem { Header = $"{prefix}{src.DisplayName}{state}" };
            if (Application.Current?.TryFindResource("SmokedMenuItemStyle") is Style miStyle)
                mi.Style = miStyle;
            mi.Click += (_, _) => SelectSourceByKey(key);
            menu.Items.Add(mi);
        }
        menu.PlacementTarget = _sourceCycleBtn;
        menu.IsOpen = true;
    }

    public void CycleSource()
    {
        var srcs = _latest.AvailableSources;
        if (srcs.Count <= 1) return;
        int cur = -1;
        for (int i = 0; i < srcs.Count; i++)
            if (srcs[i].IsSelected) { cur = i; break; }
        var next = srcs[(cur + 1) % srcs.Count];
        _hub.Media.SelectOrPinSource(next.SessionKey, pin: _hub.Media.IsSourcePinned);
    }

    private void OnProgressTrackClick(object sender, MouseButtonEventArgs e)
    {
        if (!_latest.HasActiveSession || !_latest.CanSeek || !_latest.HasDuration) return;
        double w = _progressTrack.ActualWidth;
        if (w <= 1) return;
        double ratio = Math.Clamp(e.GetPosition(_progressTrack).X / w, 0.0, 1.0);
        var target = TimeSpan.FromSeconds(_latest.Duration.TotalSeconds * ratio);
        _ = _hub.Media.SeekAsync(target);
    }

    private void RenderSnapshot(MediaPlaybackSnapshot snap)
    {
        _latest = snap;
        if (!snap.HasActiveSession)
        {
            _sourceBadge.Text = "GSMTC · " + WidgetUiFactory.L("HAZIR", "IDLE");
            _title.Text = WidgetUiFactory.L("Medya Bekleniyor", "Waiting for Media");
            _artist.Text = WidgetUiFactory.L("Aktif oynatma yok", "No active playback");
            _artImage.Source = null;
            _artFallback.Visibility = Visibility.Visible;
            _pinSourceBtn.Visibility = Visibility.Collapsed;
            _sourceCycleBtn.Visibility = Visibility.Collapsed;
            _prevBtn.IsEnabled = false;
            _playPauseBtn.IsEnabled = false;
            _nextBtn.IsEnabled = false;
            _playPauseBtn.Content = WidgetUiFactory.MakeVectorIcon("IconPlay", 11, _theme.Accent, filled: true);
            _progressFill.Width = 0;
            _timeText.Text = string.Empty;
            return;
        }

        _sourceBadge.Text = (snap.IsSourcePinned ? "📌 " : string.Empty) + snap.SourceDisplayName.ToUpperInvariant();
        _pinSourceBtn.Visibility = Visibility.Visible;
        _pinSourceBtn.ToolTip = snap.IsSourcePinned
            ? WidgetUiFactory.L("Kaynak sabitlendi — otomatik seçime dönmek için tıklayın", "Source pinned — click to unpin and return to auto priority")
            : WidgetUiFactory.L("Bu medya kaynağını sabitle", "Pin this media source");
        WidgetUiFactory.StyleButton(_pinSourceBtn, _theme, isActive: snap.IsSourcePinned);
        _sourceCycleBtn.Visibility = snap.AvailableSources.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _title.Text = !string.IsNullOrWhiteSpace(snap.Title) ? snap.Title : snap.SourceDisplayName;
        _artist.Text = !string.IsNullOrWhiteSpace(snap.Artist) ? snap.Artist : snap.AlbumTitle;

        _artImage.Source = snap.AlbumArt;
        _artFallback.Visibility = snap.AlbumArt is null ? Visibility.Visible : Visibility.Collapsed;

        // Enable transport controls strictly according to real GSMTC capabilities
        _prevBtn.IsEnabled = snap.CanPrevious;
        _playPauseBtn.IsEnabled = snap.SupportsAnyPlayPause;
        _nextBtn.IsEnabled = snap.CanNext;
        _playPauseBtn.Content = WidgetUiFactory.MakeVectorIcon(snap.IsPlaying ? "IconPause" : "IconPlay", 11, _theme.Accent, filled: true);
        _progressTrack.Cursor = snap.CanSeek && snap.HasDuration ? Cursors.Hand : Cursors.Arrow;

        if (snap.DominantAccentColor.HasValue)
        {
            var c = snap.DominantAccentColor.Value;
            var safeTextColor = ThemeColorMath.EnsureMinimumContrast(c, _theme.Surface.Color, minRatio: 4.5);
            var safeBarColor = ThemeColorMath.EnsureMinimumContrast(c, _theme.ElevatedSurface.Color, minRatio: 3.0);
            var textBrush = new SolidColorBrush(safeTextColor);
            textBrush.Freeze();
            var barBrush = new SolidColorBrush(safeBarColor);
            barBrush.Freeze();
            _progressFill.Background = barBrush;
            _sourceBadge.Foreground = textBrush;
        }
        else
        {
            _progressFill.Background = _theme.Accent;
            _sourceBadge.Foreground = _theme.Accent;
        }

        UpdateProgressOnly();
    }

    private void UpdateProgressOnly()
    {
        if (!_latest.HasActiveSession || !_latest.HasDuration)
        {
            _progressFill.Width = 0;
            _timeText.Text = string.Empty;
            return;
        }
        var now = DateTime.UtcNow;
        var pos = _latest.GetEstimatedPosition(now);
        var rem = _latest.Duration > pos ? _latest.Duration - pos : TimeSpan.Zero;
        double ratio = _latest.GetProgressRatio(now);
        double trackW = _progressTrack.ActualWidth > 10 ? _progressTrack.ActualWidth : 150;
        _progressFill.Width = Math.Round(trackW * ratio);
        _timeText.Text = $"{(int)pos.TotalMinutes}:{pos.Seconds:D2} / -{(int)rem.TotalMinutes}:{rem.Seconds:D2}";
    }

    public void ApplyConfig(WidgetInstanceConfig config) => _title.FontSize = 13 * config.FontSizeScale;

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _artHost.Background = _theme.ElevatedSurface;
        _artHost.BorderBrush = _theme.Border;
        _artHost.BorderThickness = new Thickness(1);
        _artFallback.Stroke = _theme.SecondaryText;
        _sourceBadge.Foreground = _theme.Accent;
        _title.Foreground = _theme.PrimaryText;
        _artist.Foreground = _theme.SecondaryText;
        _timeText.Foreground = _theme.MutedText;
        _progressTrack.Background = _theme.ElevatedSurface;
        _progressFill.Background = _theme.Accent;
        WidgetUiFactory.StyleButton(_prevBtn, _theme);
        WidgetUiFactory.StyleButton(_playPauseBtn, _theme, isActive: true);
        WidgetUiFactory.StyleButton(_nextBtn, _theme);
        WidgetUiFactory.StyleButton(_pinSourceBtn, _theme, isActive: _latest.IsSourcePinned);
        WidgetUiFactory.StyleButton(_sourceCycleBtn, _theme);
        _prevBtn.Content = WidgetUiFactory.MakeVectorIcon("IconPrev", 11, _theme.PrimaryText, filled: true);
        _playPauseBtn.Content = WidgetUiFactory.MakeVectorIcon(_latest.IsPlaying ? "IconPause" : "IconPlay", 11, _theme.Accent, filled: true);
        _nextBtn.Content = WidgetUiFactory.MakeVectorIcon("IconNext", 11, _theme.PrimaryText, filled: true);
        if (_latest.HasActiveSession) RenderSnapshot(_latest);
    }

    public void Pause() { }
    public void Resume() => RenderSnapshot(_hub.Media.Current);
    public void Dispose()
    {
        _sub.Dispose();
        _tickSub.Dispose();
    }
}


// ==================== 08 — VISUALIZER (SHARED WASAPI SPECTRUM + STYLE CYCLE + SILENCE GATE) ====================
internal sealed class VisualizerWidgetView : IWidgetView
{
    private readonly Grid _root = new();
    private readonly AudioVisualizerControl _viz = new() { Height = 80, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _styleChip;
    private readonly Ik4rusServiceHub _hub;
    private IDisposable? _sub;
    private bool _disposed;
    private WidgetInstanceConfig _cfg;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _cfg.InstanceId;
    public string WidgetTypeId => "visualizer";
    public FrameworkElement RootElement => _root;

    public VisualizerWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _cfg = config;
        _hub = hub;

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _styleChip = WidgetUiFactory.MakeMiniButton("DotMatrix", WidgetUiFactory.L("Görselleştirici stilini değiştir", "Switch visualizer style"), 9);
        _styleChip.HorizontalAlignment = HorizontalAlignment.Left;
        _styleChip.Margin = new Thickness(0, 0, 0, 4);
        _styleChip.Click += (_, _) => CycleBuiltInPreset();
        Grid.SetRow(_styleChip, 0);
        Grid.SetRow(_viz, 1);
        _root.Children.Add(_styleChip);
        _root.Children.Add(_viz);

        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        ApplyActivePreset();
        _hub.VisualizerPresets.ActivePresetChanged += OnActivePresetChanged;
    }

    public void CycleBuiltInPreset()
    {
        var all = _hub.VisualizerPresets.GetAllPresets();
        if (all.Count == 0) return;
        string curId = _cfg.CustomSettings.GetValueOrDefault("presetId") ?? _hub.VisualizerPresets.ActivePreset.Id;
        int idx = 0;
        for (int i = 0; i < all.Count; i++)
            if (all[i].Id.Equals(curId, StringComparison.OrdinalIgnoreCase)) { idx = (i + 1) % all.Count; break; }
        _hub.VisualizerPresets.SelectActivePreset(all[idx].Id);
        ApplyPresetAndResubscribe(all[idx]);
    }

    private void OnActivePresetChanged(VisualizerPreset preset)
    {
        if (_disposed) return;
        if (!_cfg.CustomSettings.ContainsKey("presetId"))
            _viz.Dispatcher.BeginInvoke(() => ApplyPresetAndResubscribe(preset));
    }

    private void ApplyActivePreset()
    {
        if (_disposed) return;
        string? customPresetId = _cfg.CustomSettings.GetValueOrDefault("presetId");
        var preset = _hub.VisualizerPresets.GetById(customPresetId) ?? _hub.VisualizerPresets.ActivePreset;
        if (string.Equals(_cfg.CustomSettings.GetValueOrDefault("orientation"), "vertical", StringComparison.OrdinalIgnoreCase))
            preset.Orientation = VisualizerOrientation.Vertical;
        ApplyPresetAndResubscribe(preset);
    }

    private void ApplyPresetAndResubscribe(VisualizerPreset preset)
    {
        if (_disposed || _hub.AudioSpectrum.State == ServiceLifecycleState.Disposed) return;
        _styleChip.Content = preset.Style.ToString();
        _viz.ApplyPreset(preset);
        _sub?.Dispose();
        _sub = _hub.AudioSpectrum.Subscribe(_cfg.InstanceId, frame =>
        {
            if (_disposed) return;
            _viz.Dispatcher.BeginInvoke(() => { if (!_disposed) _viz.UpdateFrame(frame.ExpandedBands, frame.Waveform, frame.IsSilent); });
        }, desiredFps: preset.TargetFps);
    }

    public void ApplyConfig(WidgetInstanceConfig config) { _cfg = config; ApplyActivePreset(); }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _viz.AccentBrush = _theme.Accent;
        WidgetUiFactory.StyleButton(_styleChip, _theme);
    }

    public void Pause() => _viz.SetQuiet();
    public void Resume() { }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hub.VisualizerPresets.ActivePresetChanged -= OnActivePresetChanged;
        _sub?.Dispose();
        _sub = null;
    }
}


// ==================== 16 — AUDIO MIXER (REAL CORE AUDIO MASTER + OUTPUT + MIC + PER-APP SESSIONS) ====================
internal sealed class AudioMixerWidgetView : IWidgetView
{
    private readonly Grid _root = new();
    private readonly DockPanel _headerRow = new() { LastChildFill = false, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _header = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _refreshBtn;
    private readonly Button _micBtn;
    private readonly Button _muteBtn;
    private readonly Slider _masterSlider = new() { Minimum = 0, Maximum = 100, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _masterPct = new() { FontFamily = WidgetUiFactory.MonoFont, FontSize = 11, Width = 36, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _outputCombo = new() { FontSize = 10.5, Margin = new Thickness(0, 4, 0, 3) };
    private readonly ComboBox _inputCombo = new() { FontSize = 10.5, Margin = new Thickness(0, 0, 0, 4), Visibility = Visibility.Collapsed };
    private readonly TextBlock _statusNote = new() { FontSize = 9.5, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 4) };
    private readonly StackPanel _sessionsPanel = new();

    private readonly WindowsAudioControlService _audio;
    private readonly IDisposable _refreshSub;
    private readonly string _id;
    private List<AudioEndpointInfo> _outputs = [];
    private List<AudioEndpointInfo> _inputs = [];
    private bool _suppressUiEvents;
    private WidgetThemeBrushes _theme = WidgetThemeBrushes.Current();

    public string InstanceId => _id;
    public string WidgetTypeId => "audio-mixer";
    public FrameworkElement RootElement => _root;
    public int MasterVolumeDisplay => (int)Math.Round(_masterSlider.Value);
    public int OutputDeviceCount => _outputs.Count;
    public int InputDeviceCount => _inputs.Count;
    public int RenderedSessionCount { get; private set; }

    public AudioMixerWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        _id = config.InstanceId;
        _audio = hub.AudioControl;

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _header.Text = WidgetUiFactory.L("SES MİKSERİ", "AUDIO MIXER");
        _refreshBtn = WidgetUiFactory.MakeMiniButton("↻", WidgetUiFactory.L("Oturumları yenile", "Refresh sessions"), 9.5);
        _refreshBtn.Click += (_, _) => RefreshAll();
        _micBtn = WidgetUiFactory.MakeMiniButton(WidgetUiFactory.L("Mik", "Mic"), WidgetUiFactory.L("Mikrofon sessize al", "Toggle microphone mute"), 9.5);
        _micBtn.Click += (_, _) =>
        {
            var (muted, ok) = _audio.ToggleDefaultMicrophoneMute();
            if (ok) UpdateMicButton(muted);
        };
        DockPanel.SetDock(_header, Dock.Left);
        DockPanel.SetDock(_refreshBtn, Dock.Right);
        DockPanel.SetDock(_micBtn, Dock.Right);
        _headerRow.Children.Add(_header);
        _headerRow.Children.Add(_refreshBtn);
        _headerRow.Children.Add(_micBtn);
        Grid.SetRow(_headerRow, 0);
        _root.Children.Add(_headerRow);

        // Master volume row
        var masterRow = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        _muteBtn = WidgetUiFactory.MakeMiniButton(string.Empty, WidgetUiFactory.L("Ana sesi kapat/aç", "Toggle master mute"), 10);
        _muteBtn.Content = WidgetUiFactory.MakeVectorIcon("IconVolume", 13, _theme.PrimaryText);
        _muteBtn.Click += (_, _) =>
        {
            var (muted, ok) = _audio.ToggleMasterMute();
            if (ok) SyncMasterUi(_audio.MasterVolumePercent, muted);
        };
        _masterSlider.ValueChanged += (_, e) =>
        {
            if (_suppressUiEvents) return;
            int val = (int)Math.Round(e.NewValue);
            _masterPct.Text = $"{val}%";
            _audio.SetMasterVolumePercent(val);
        };
        DockPanel.SetDock(_muteBtn, Dock.Left);
        DockPanel.SetDock(_masterPct, Dock.Right);
        masterRow.Children.Add(_muteBtn);
        masterRow.Children.Add(_masterPct);
        masterRow.Children.Add(_masterSlider);
        Grid.SetRow(masterRow, 1);
        _root.Children.Add(masterRow);

        // Output endpoint selector
        _outputCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressUiEvents) return;
            int idx = _outputCombo.SelectedIndex;
            if (idx < 0 || idx >= _outputs.Count) return;
            var target = _outputs[idx];
            if (target.IsDefault) return;
            if (!_audio.TrySetDefaultEndpoint(target.Id))
            {
                _statusNote.Text = WidgetUiFactory.L("Çıkış değiştirme desteklenmiyor · Windows Ses Ayarları kullanın", "Output switching unsupported · use Windows Sound Settings");
                _statusNote.Visibility = Visibility.Visible;
                try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); } catch { }
            }
            else
            {
                _statusNote.Visibility = Visibility.Collapsed;
                RefreshOutputs();
            }
        };
        Grid.SetRow(_outputCombo, 2);
        _root.Children.Add(_outputCombo);

        // Input (microphone) endpoint selector (visible when 2+ capture devices exist)
        _inputCombo.ToolTip = WidgetUiFactory.L("Giriş / Mikrofon cihazı", "Input / Microphone device");
        _inputCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressUiEvents) return;
            int idx = _inputCombo.SelectedIndex;
            if (idx < 0 || idx >= _inputs.Count) return;
            var target = _inputs[idx];
            if (target.IsDefault) return;
            if (!_audio.TrySetDefaultCaptureEndpoint(target.Id))
            {
                _statusNote.Text = WidgetUiFactory.L("Mikrofon değiştirme desteklenmiyor · Windows Ses Ayarları kullanın", "Input switching unsupported · use Windows Sound Settings");
                _statusNote.Visibility = Visibility.Visible;
                try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); } catch { }
            }
            else
            {
                _statusNote.Visibility = Visibility.Collapsed;
                RefreshInputs();
            }
        };
        Grid.SetRow(_inputCombo, 3);
        _root.Children.Add(_inputCombo);

        Grid.SetRow(_statusNote, 4);
        _root.Children.Add(_statusNote);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _sessionsPanel };
        Grid.SetRow(scroll, 5);
        _root.Children.Add(scroll);

        _audio.MasterVolumeChanged += OnMasterVolumeChanged;
        _audio.EndpointsChanged += OnEndpointsChanged;
        _audio.DefaultRenderDeviceChanged += OnDefaultRenderDeviceChanged;

        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
        RefreshAll();
        _refreshSub = hub.WidgetRenderScheduler.Schedule(_id + ":sessions", 4000, () => _root.Dispatcher.BeginInvoke(RefreshSessions), config.IsVisible);
    }

    private void OnMasterVolumeChanged(int pct, bool muted, bool _) => _root.Dispatcher.BeginInvoke(() => SyncMasterUi(pct, muted));
    private void OnEndpointsChanged() => _root.Dispatcher.BeginInvoke(RefreshAll);
    private void OnDefaultRenderDeviceChanged(string _) => _root.Dispatcher.BeginInvoke(RefreshAll);

    public void RefreshAll()
    {
        var (pct, muted, ok) = _audio.ReadMasterVolume();
        if (ok)
        {
            SyncMasterUi(pct, muted);
            _masterSlider.IsEnabled = true;
            _muteBtn.IsEnabled = true;
        }
        else
        {
            _masterPct.Text = "--";
            _masterSlider.IsEnabled = false;
            _muteBtn.IsEnabled = false;
            _statusNote.Text = WidgetUiFactory.L("Core Audio oturumu bu ortamda erişilemiyor", "Core Audio unavailable in this session");
            _statusNote.Visibility = Visibility.Visible;
        }

        var (micMuted, _, micOk) = _audio.ReadDefaultMicrophoneMute();
        _micBtn.IsEnabled = micOk;
        if (micOk) UpdateMicButton(micMuted);

        RefreshOutputs();
        RefreshInputs();
        RefreshSessions();
    }

    private void SyncMasterUi(int pct, bool muted)
    {
        _suppressUiEvents = true;
        _masterSlider.Value = Math.Clamp(pct, 0, 100);
        _masterPct.Text = muted ? "0%" : $"{pct}%";
        WidgetUiFactory.StyleButton(_muteBtn, _theme, isActive: !muted, isDanger: muted);
        _muteBtn.Content = WidgetUiFactory.MakeVectorIcon(muted ? "IconVolumeMute" : "IconVolume", 13, muted ? _theme.Error : _theme.Accent);
        _suppressUiEvents = false;
    }

    private void UpdateMicButton(bool muted)
    {
        _micBtn.Content = muted ? WidgetUiFactory.L("Mik×", "Mic×") : WidgetUiFactory.L("Mik", "Mic");
        WidgetUiFactory.StyleButton(_micBtn, _theme, isDanger: muted);
    }

    private void RefreshOutputs()
    {
        _suppressUiEvents = true;
        _outputs = _audio.GetOutputDevices();
        _outputCombo.Items.Clear();
        int defIdx = -1;
        for (int i = 0; i < _outputs.Count; i++)
        {
            _outputCombo.Items.Add(_outputs[i].FriendlyName);
            if (_outputs[i].IsDefault) defIdx = i;
        }
        _outputCombo.SelectedIndex = defIdx >= 0 ? defIdx : (_outputs.Count > 0 ? 0 : -1);
        _outputCombo.IsEnabled = _outputs.Count > 0;
        _suppressUiEvents = false;
    }

    private void RefreshInputs()
    {
        _suppressUiEvents = true;
        _inputs = _audio.GetMicrophoneDevices();
        _inputCombo.Items.Clear();
        int defIdx = -1;
        for (int i = 0; i < _inputs.Count; i++)
        {
            _inputCombo.Items.Add("🎤 " + _inputs[i].FriendlyName);
            if (_inputs[i].IsDefault) defIdx = i;
        }
        _inputCombo.SelectedIndex = defIdx >= 0 ? defIdx : (_inputs.Count > 0 ? 0 : -1);
        _inputCombo.Visibility = _inputs.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _suppressUiEvents = false;
    }

    private void RefreshSessions()
    {
        var sessions = _audio.GetAppAudioSessions(loadIcons: true);
        RenderedSessionCount = sessions.Count;
        _sessionsPanel.Children.Clear();

        if (sessions.Count == 0)
        {
            _sessionsPanel.Children.Add(new TextBlock
            {
                Text = WidgetUiFactory.L("Aktif uygulama sesi yok", "No active app audio sessions"),
                FontSize = 11,
                Foreground = _theme.MutedText,
                Margin = new Thickness(0, 2, 0, 0)
            });
            return;
        }

        foreach (var s in sessions.Take(6))
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };

            if (s.AppIcon is not null)
            {
                var img = new Image { Source = s.AppIcon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(img, Dock.Left);
                row.Children.Add(img);
            }

            var appMute = WidgetUiFactory.MakeMiniButton(string.Empty, s.DisplayName, 9.5);
            appMute.Content = WidgetUiFactory.MakeVectorIcon(s.IsMuted ? "IconVolumeMute" : "IconVolume", 11, s.IsMuted ? _theme.Error : _theme.PrimaryText);
            appMute.Padding = new Thickness(5, 2, 5, 2);
            WidgetUiFactory.StyleButton(appMute, _theme, isDanger: s.IsMuted);
            var sessionCopy = s;
            appMute.Click += (_, _) =>
            {
                if (_audio.ToggleAppSessionMute(sessionCopy.ProcessId, sessionCopy.IsSystemSounds, out bool newMuted, sessionCopy.SessionInstanceId))
                {
                    appMute.Content = WidgetUiFactory.MakeVectorIcon(newMuted ? "IconVolumeMute" : "IconVolume", 11, newMuted ? _theme.Error : _theme.PrimaryText);
                    WidgetUiFactory.StyleButton(appMute, _theme, isDanger: newMuted);
                }
            };
            DockPanel.SetDock(appMute, Dock.Right);

            var pctTxt = new TextBlock
            {
                Text = $"{s.VolumePercent}%",
                FontFamily = WidgetUiFactory.MonoFont,
                FontSize = 10,
                Width = 30,
                TextAlignment = TextAlignment.Right,
                Foreground = _theme.SecondaryText,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 4, 0)
            };
            DockPanel.SetDock(pctTxt, Dock.Right);

            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            mid.Children.Add(new TextBlock
            {
                Text = s.DisplayName,
                FontSize = 10.5,
                Foreground = _theme.PrimaryText,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var sl = new Slider { Minimum = 0, Maximum = 100, Value = s.VolumePercent, IsMoveToPointEnabled = true };
            WidgetUiFactory.StyleSlider(sl, _theme);
            sl.ValueChanged += (_, e) =>
            {
                int v = (int)Math.Round(e.NewValue);
                pctTxt.Text = $"{v}%";
                _audio.SetAppSessionVolume(sessionCopy.ProcessId, sessionCopy.IsSystemSounds, v, sessionCopy.SessionInstanceId);
            };
            mid.Children.Add(sl);

            // Real EarTrumpet-style per-session peak activity bar (strictly from IAudioMeterInformation, never faked)
            var peakTrack = new Border
            {
                Height = 2.5,
                CornerRadius = new CornerRadius(1.25),
                Background = _theme.ElevatedSurface,
                Margin = new Thickness(0, 1, 0, 0),
                ClipToBounds = true
            };
            var peakFill = new Border
            {
                Height = 2.5,
                CornerRadius = new CornerRadius(1.25),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = _theme.Accent,
                Width = Math.Round(Math.Clamp(s.PeakLevel, 0f, 1f) * 110.0)
            };
            peakTrack.Child = peakFill;
            mid.Children.Add(peakTrack);

            row.Children.Add(appMute);
            row.Children.Add(pctTxt);
            row.Children.Add(mid);
            _sessionsPanel.Children.Add(row);
        }
    }

    public void ApplyConfig(WidgetInstanceConfig config) { }

    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        _theme = new WidgetThemeBrushes(palette, accentOverride);
        _header.Foreground = _theme.Accent;
        _masterPct.Foreground = _theme.PrimaryText;
        _statusNote.Foreground = _theme.Warning;
        WidgetUiFactory.StyleSlider(_masterSlider, _theme);
        WidgetUiFactory.StyleComboBox(_outputCombo, _theme);
        WidgetUiFactory.StyleComboBox(_inputCombo, _theme);
        WidgetUiFactory.StyleButton(_refreshBtn, _theme);
        WidgetUiFactory.StyleButton(_micBtn, _theme);
        WidgetUiFactory.StyleButton(_muteBtn, _theme);
        RefreshSessions();
    }

    public void Pause() { }
    public void Resume() => RefreshAll();
    public void Dispose()
    {
        _audio.MasterVolumeChanged -= OnMasterVolumeChanged;
        _audio.EndpointsChanged -= OnEndpointsChanged;
        _audio.DefaultRenderDeviceChanged -= OnDefaultRenderDeviceChanged;
        _refreshSub.Dispose();
    }
}

