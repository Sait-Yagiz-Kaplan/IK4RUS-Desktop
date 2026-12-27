using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Recorder;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Recorder;

/// <summary>
/// Always-visible non-activating recording / Instant Replay indicator pill.
/// Guarantees transparent, unambiguous user awareness whenever screen recording or replay buffering is active,
/// displaying active audio/mic indicators and instant Pause / Stop / Save Replay controls.
/// </summary>
public sealed class RecordingIndicatorWindow : Window
{
    private readonly MonitorService _monitorService;
    private readonly Ellipse _dot;
    private readonly TextBlock _modeText;
    private readonly TextBlock _timerText;
    private readonly Border _audioBadge;
    private readonly TextBlock _audioText;
    private readonly Button _btnPauseResume;
    private readonly Button _btnStop;
    private readonly Button _btnSaveReplay;

    public event Action? PauseResumeClicked;
    public event Action? StopClicked;
    public event Action? SaveReplayClicked;

    public RecordingIndicatorWindow(MonitorService monitorService)
    {
        _monitorService = monitorService;
        Title = "IK4RUS Recording Indicator";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;

        _dot = new Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = new SolidColorBrush(Color.FromRgb(255, 76, 76)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0)
        };

        _modeText = new TextBlock
        {
            Text = "REC",
            FontWeight = FontWeights.Bold,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(255, 110, 110)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };

        _timerText = new TextBlock
        {
            Text = "00:00",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };

        _audioText = new TextBlock
        {
            Text = "Sessiz",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromRgb(200, 224, 210)),
            VerticalAlignment = VerticalAlignment.Center
        };
        _audioBadge = new Border
        {
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.FromArgb(44, 181, 245, 162)),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(0, 0, 8, 0),
            Child = _audioText
        };

        _btnPauseResume = MakeMiniButton("⏸");
        _btnPauseResume.Click += (_, _) => PauseResumeClicked?.Invoke();
        _btnStop = MakeMiniButton("■");
        _btnStop.Foreground = new SolidColorBrush(Color.FromRgb(255, 110, 110));
        _btnStop.Click += (_, _) => StopClicked?.Invoke();
        _btnSaveReplay = MakeMiniButton("↺ Kaydet");
        _btnSaveReplay.Visibility = Visibility.Collapsed;
        _btnSaveReplay.Click += (_, _) => SaveReplayClicked?.Invoke();

        var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(_dot);
        stack.Children.Add(_modeText);
        stack.Children.Add(_timerText);
        stack.Children.Add(_audioBadge);
        stack.Children.Add(_btnPauseResume);
        stack.Children.Add(_btnStop);
        stack.Children.Add(_btnSaveReplay);

        var pill = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(236, 16, 20, 18)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(140, 255, 92, 92)),
            BorderThickness = new Thickness(1.2),
            Padding = new Thickness(12, 6, 10, 6),
            Margin = new Thickness(6),
            Child = stack
        };
        pill.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Content = pill;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: true);
            PositionTopRight();
        };
    }

    public void UpdateSnapshot(RecordingIndicatorSnapshot snap)
    {
        bool isRec = snap.RecorderState is RecorderState.Recording or RecorderState.Paused;
        bool isReplay = snap.ReplayState is ReplayBufferState.Buffering or ReplayBufferState.SavingReplay;

        bool tr = LocalizationService.Instance.IsTurkish;
        if (isRec)
        {
            bool paused = snap.RecorderState == RecorderState.Paused;
            _dot.Fill = new SolidColorBrush(paused ? Color.FromRgb(255, 204, 82) : Color.FromRgb(255, 76, 76));
            _modeText.Text = paused ? (tr ? "DURAKLATILDI" : "PAUSED") : "REC";
            _modeText.Foreground = _dot.Fill;
            _timerText.Text = $"{(int)snap.ElapsedRecording.TotalMinutes:D2}:{snap.ElapsedRecording.Seconds:D2}";
            _btnPauseResume.Content = paused ? "▶" : "⏸";
            _btnPauseResume.Visibility = Visibility.Visible;
            _btnStop.Visibility = Visibility.Visible;
            _btnSaveReplay.Visibility = Visibility.Collapsed;
        }
        else if (isReplay)
        {
            _dot.Fill = new SolidColorBrush(Color.FromRgb(181, 245, 162));
            _modeText.Text = snap.ReplayState == ReplayBufferState.SavingReplay ? (tr ? "KAYDEDİLİYOR" : "SAVING") : "REPLAY";
            _modeText.Foreground = _dot.Fill;
            _timerText.Text = $"{snap.BufferedReplayWindow.TotalSeconds:F0}s";
            _btnPauseResume.Visibility = Visibility.Collapsed;
            _btnStop.Visibility = Visibility.Collapsed;
            _btnSaveReplay.Content = tr ? "↺ Kaydet" : "↺ Save";
            _btnSaveReplay.Visibility = Visibility.Visible;
        }

        string audioLabel = (snap.SystemAudioActive, snap.MicrophoneActive) switch
        {
            (true, true) => "🔊+🎙",
            (true, false) => tr ? "🔊 Sistem" : "🔊 System",
            (false, true) => tr ? "🎙 Mik" : "🎙 Mic",
            _ => tr ? "🔇 Ses Kapalı" : "🔇 Audio Off"
        };
        _audioText.Text = audioLabel;
    }

    private void PositionTopRight()
    {
        var mon = _monitorService.GetPrimaryMonitor();
        double sc = mon.DpiX > 0 ? mon.DpiX / 96.0 : 1.0;
        Left = (mon.WorkLeft + mon.WorkWidth) / sc - Math.Max(260, ActualWidth) - 18;
        Top = mon.WorkTop / sc + 16;
    }

    private static Button MakeMiniButton(string text) => new()
    {
        Content = text,
        FontSize = 11,
        Padding = new Thickness(7, 2, 7, 2),
        Margin = new Thickness(3, 0, 0, 0),
        Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
        Foreground = Brushes.White,
        BorderThickness = new Thickness(0),
        Cursor = Cursors.Hand
    };
}
