using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using IK4RUS.Desktop.Core.Recorder;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Recorder;

public sealed record RecordingListRow(string FilePath, string DisplayName, string MetaSummary);

public partial class RecorderStudioWindow : Window
{
    private readonly ScreenRecorderService _recorder;
    private readonly ObservableCollection<RecordingListRow> _rows = [];
    private bool _suppressEvents;

    public event Action<string>? SendFileToShelfRequested;

    public RecorderStudioWindow(ScreenRecorderService recorder)
    {
        InitializeComponent();
        _recorder = recorder;
        RecordingsList.ItemsSource = _rows;

        var caps = _recorder.GetEncoderCapabilities();
        HardwareCapabilityText.Text = caps.Summary;
        EncoderBadgeText.Text = caps.HardwareH264MftDetected
            ? "Media Foundation H.264 · Donanım MFT hazır · Görünür gösterge"
            : "Media Foundation H.264 · Yazılım MFT yedek · Görünür gösterge";

        _recorder.IndicatorStateChanged += OnIndicatorStateChanged;
        _recorder.RecordingSaved += OnRecordingSaved;
        LocalizationService.Instance.LanguageChanged += ApplyLocalization;
        ApplyLocalization();
        RefreshHistory();
    }

    public void ApplyLocalization()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        var audioCaps = _recorder.GetAudioCapabilities();
        AudioSectionHeader.Text = tr
            ? "SES KAYNAKLARI (AYRI AÇIK SEÇİM — VARSAYILAN KAPALI · AAC 48kHz)"
            : "AUDIO SOURCES (SEPARATE EXPLICIT OPT-IN — DEFAULT OFF · AAC 48kHz)";
        SystemAudioCheck.Content = tr
            ? "🔊 Sistem Sesini Dahil Et (WASAPI Loopback · açık seçim)"
            : "🔊 Include System Audio (WASAPI Loopback · explicit opt-in)";
        MicAudioCheck.Content = tr
            ? "🎙 Mikrofonu Dahil Et (ayrı açık seçim)"
            : "🎙 Include Microphone (separate explicit opt-in)";
        AppAudioHonestNote.Text = tr ? audioCaps.SummaryTr : audioCaps.SummaryEn;
        BtnStartRec.Content = tr ? "● Kaydı Başlat" : "● Start Recording";
        BtnStopRec.Content = tr ? "■ Durdur" : "■ Stop";
        BtnSaveReplay.Content = tr ? "↺ Son Klibi Şimdi Kaydet (Instant Replay)" : "↺ Save Last Clip Now (Instant Replay)";
        BtnOpenFile.Content = tr ? "▶ Aç / Klasörde Göster" : "▶ Reveal in Explorer";
        BtnSendRecShelf.Content = tr ? "📥 File Shelf'e Gönder" : "📥 Send to File Shelf";
        ReplayOptInCheck.Content = tr
            ? "Instant Replay Tamponunu Etkinleştir (Alt+Shift+F10 ile kaydet)"
            : "Enable Instant Replay Buffer (Save with Alt+Shift+F10)";
        FooterStatusText.Text = tr
            ? "Hazır · Kişisel masaüstü, sistem sesi veya mikrofon yalnızca açık seçiminizle kaydedilir."
            : "Ready · Desktop video, system audio, and microphone require explicit opt-in.";
    }

    public void ApplySettingsSnapshot(bool preferHw, bool includeSystemAudio, bool includeMic, bool replayEnabled, int replaySeconds, int ramMb, int diskMb)
    {
        _suppressEvents = true;
        try
        {
            HwEncodeCheck.IsChecked = preferHw;
            SystemAudioCheck.IsChecked = includeSystemAudio;
            MicAudioCheck.IsChecked = includeMic;
            ReplayOptInCheck.IsChecked = replayEnabled;
            ReplayRamLimitText.Text = $"{ramMb} MB";
            ReplayDiskLimitText.Text = $"{diskMb} MB";
            for (int i = 0; i < ReplayDurationCombo.Items.Count; i++)
            {
                if (ReplayDurationCombo.Items[i] is ComboBoxItem cbi &&
                    int.TryParse(cbi.Tag?.ToString(), out int sec) && sec == replaySeconds)
                {
                    ReplayDurationCombo.SelectedIndex = i;
                    break;
                }
            }
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    /// <summary>
    /// Populates controlled synthetic preview rows for dark/light visual inspection (zero real recording).
    /// </summary>
    public void PrepareForCapture()
    {
        _rows.Clear();
        _rows.Add(new RecordingListRow(
            @"C:\Mock\IK4RUS_Rec_Synthetic_1080p.mp4",
            "IK4RUS_Rec_Synthetic_1080p.mp4",
            "1920×1080 @ 30 FPS · 00:18 · 14.2 MB · MF H.264 (Synthetic Fixture)"));
        _rows.Add(new RecordingListRow(
            @"C:\Mock\IK4RUS_Replay_30s_Fixture.mp4",
            "IK4RUS_Replay_30s_Fixture.mp4",
            "Instant Replay · 1280×720 @ 30 FPS · 00:30 · 9.6 MB · Sınırlı Tampon"));
        LiveStateText.Text = "HAZIR · 00:00";
        ReplayStatusBadge.Text = "KAPALI (Varsayılan)";
        FooterStatusText.Text = "Sentetik önizleme · Instant Replay varsayılan kapalı · Ses/Mik ayrı açık seçim";
    }

    private RecorderConfig BuildCurrentRecorderConfig()
    {
        string targetTag = (TargetCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Monitor";
        string qualTag = (QualityCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Crisp1080p30";
        _ = Enum.TryParse<RecordingTargetKind>(targetTag, out var target);
        _ = Enum.TryParse<VideoQualityPreset>(qualTag, out var quality);

        return new RecorderConfig(
            TargetKind: target,
            QualityPreset: quality,
            PreferHardwareEncode: HwEncodeCheck.IsChecked == true,
            Audio: new AudioCaptureSelection(
                IncludeSystemAudio: SystemAudioCheck.IsChecked == true,
                IncludeMicrophone: MicAudioCheck.IsChecked == true));
    }

    private int SelectedReplaySeconds() =>
        ReplayDurationCombo.SelectedItem is ComboBoxItem cbi && int.TryParse(cbi.Tag?.ToString(), out int s) ? s : 30;

    private void BtnStartRec_Click(object sender, RoutedEventArgs e)
    {
        var res = _recorder.StartRecording(BuildCurrentRecorderConfig());
        FooterStatusText.Text = res.Message;
    }

    private void BtnPauseRec_Click(object sender, RoutedEventArgs e)
    {
        if (_recorder.State == RecorderState.Recording) _recorder.PauseRecording();
        else if (_recorder.State == RecorderState.Paused) _recorder.ResumeRecording();
    }

    private async void BtnStopRec_Click(object sender, RoutedEventArgs e)
    {
        var saved = await _recorder.StopRecordingAsync();
        if (saved is not null)
            FooterStatusText.Text = $"Kaydedildi: {saved.DisplayName} ({saved.FileBytes / 1024.0:F0} KB)";
    }

    private async void ReplayOptInCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        bool enable = ReplayOptInCheck.IsChecked == true;
        var cfg = _recorder.ReplayConfig with
        {
            Enabled = enable,
            DurationSeconds = SelectedReplaySeconds(),
            PreferHardwareEncode = HwEncodeCheck.IsChecked == true,
            Audio = new AudioCaptureSelection(
                IncludeSystemAudio: SystemAudioCheck.IsChecked == true,
                IncludeMicrophone: MicAudioCheck.IsChecked == true)
        };
        _recorder.UpdateReplayConfig(cfg);
        if (enable)
        {
            var res = _recorder.StartInstantReplay(cfg);
            FooterStatusText.Text = res.Message;
        }
        else
        {
            await _recorder.StopInstantReplayAsync();
            FooterStatusText.Text = "Instant Replay kapatıldı ve geçici tampon temizlendi.";
        }
    }

    private async void BtnSaveReplay_Click(object sender, RoutedEventArgs e)
    {
        var saved = await _recorder.SaveInstantReplayAsync();
        FooterStatusText.Text = saved is not null
            ? $"Instant Replay kaydedildi: {saved.DisplayName}"
            : "Replay tamponu boş veya aktif değil.";
    }

    private void OnIndicatorStateChanged(RecordingIndicatorSnapshot snap)
    {
        Dispatcher.BeginInvoke(() =>
        {
            bool rec = snap.RecorderState is RecorderState.Recording or RecorderState.Paused;
            bool paused = snap.RecorderState == RecorderState.Paused;
            BtnStartRec.IsEnabled = !rec && snap.RecorderState != RecorderState.Finalizing;
            BtnPauseRec.IsEnabled = rec;
            BtnPauseRec.Content = paused ? "▶ Devam Et" : "⏸ Duraklat";
            BtnStopRec.IsEnabled = rec;

            bool replayOn = snap.ReplayState == ReplayBufferState.Buffering;
            BtnSaveReplay.IsEnabled = replayOn;
            ReplayStatusBadge.Text = replayOn ? $"AKTİF · {snap.BufferedReplayWindow.TotalSeconds:F0}s" : "KAPALI";

            LiveStateText.Text = rec
                ? $"{(paused ? "DURAK" : "REC")} · {(int)snap.ElapsedRecording.TotalMinutes:D2}:{snap.ElapsedRecording.Seconds:D2}"
                : (replayOn ? $"REPLAY · {snap.BufferedReplayWindow.TotalSeconds:F0}s" : "HAZIR · 00:00");
        });
    }

    private void OnRecordingSaved(RecordingOutputItem item)
    {
        Dispatcher.BeginInvoke(RefreshHistory);
    }

    private void RefreshHistory()
    {
        _rows.Clear();
        foreach (var h in _recorder.History)
        {
            string tag = h.IsInstantReplay ? "Replay · " : "";
            string audioTag = h.HasAudioTrack
                ? (h.IncludedSystemAudio, h.IncludedMicrophone) switch
                {
                    (true, true) => " · AAC 🔊+🎙",
                    (true, false) => " · AAC 🔊",
                    (false, true) => " · AAC 🎙",
                    _ => " · AAC"
                }
                : " · Video";
            string meta = $"{tag}{h.Width}×{h.Height} @ {h.Fps} FPS · {h.Duration.TotalSeconds:F1}s · {h.FileBytes / 1024.0:F0} KB{audioTag} · {h.EncoderBackend}";
            _rows.Add(new RecordingListRow(h.FilePath, h.DisplayName, meta));
        }
    }

    private void BtnOpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (RecordingsList.SelectedItem is RecordingListRow row && File.Exists(row.FilePath))
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{row.FilePath}\"") { UseShellExecute = true }); } catch { }
        }
    }

    private void BtnSendRecShelf_Click(object sender, RoutedEventArgs e)
    {
        if (RecordingsList.SelectedItem is RecordingListRow row && File.Exists(row.FilePath))
        {
            SendFileToShelfRequested?.Invoke(row.FilePath);
            FooterStatusText.Text = $"File Shelf'e gönderildi: {row.DisplayName}";
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Hide();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
    }

    protected override void OnClosed(EventArgs e)
    {
        _recorder.IndicatorStateChanged -= OnIndicatorStateChanged;
        _recorder.RecordingSaved -= OnRecordingSaved;
        LocalizationService.Instance.LanguageChanged -= ApplyLocalization;
        base.OnClosed(e);
    }
}
