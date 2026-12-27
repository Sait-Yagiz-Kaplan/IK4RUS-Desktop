using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.Core.Capture;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Shell.DynamicCore;

namespace IK4RUS.Desktop.Core.Recorder;

/// <summary>
/// Live Win32 frame source for explicit user-triggered recording (respects DRM WDA protection).
/// Never instantiated or invoked automatically in headless tests.
/// </summary>
internal sealed class Win32FrameCaptureSource : IFrameCaptureSource
{
    private readonly Win32SafeCaptureBackend _backend = new();
    private readonly RecordingTargetKind _targetKind;
    private readonly CapturePixelRect _rect;
    private readonly IntPtr _hwnd;
    private readonly int _targetWidth;
    private readonly int _targetHeight;

    public int Width => _targetWidth;
    public int Height => _targetHeight;
    public bool IsProtectedContentBlocked { get; private set; }

    public Win32FrameCaptureSource(RecordingTargetKind kind, CapturePixelRect rect, IntPtr hwnd, int targetWidth, int targetHeight)
    {
        _targetKind = kind;
        _rect = rect;
        _hwnd = hwnd;
        _targetWidth = (targetWidth & 1) == 0 ? targetWidth : Math.Max(2, targetWidth - 1);
        _targetHeight = (targetHeight & 1) == 0 ? targetHeight : Math.Max(2, targetHeight - 1);
    }

    public VideoFrameData? CaptureNextFrame(long timestampMs)
    {
        if (_targetKind == RecordingTargetKind.Window && _backend.IsWindowProtected(_hwnd))
        {
            IsProtectedContentBlocked = true;
            return null;
        }

        var res = _targetKind == RecordingTargetKind.Window
            ? _backend.CaptureWindow(_hwnd, includeCursor: true)
            : _backend.CaptureRect(_rect, CaptureMode.Region, includeCursor: true);

        if (!res.Success || res.Image is null)
        {
            if (res.ProtectedContentBlocked) IsProtectedContentBlocked = true;
            return null;
        }

        BitmapSource src = res.Image;
        if (src.PixelWidth != _targetWidth || src.PixelHeight != _targetHeight)
        {
            src = new TransformedBitmap(src, new ScaleTransform((double)_targetWidth / src.PixelWidth, (double)_targetHeight / src.PixelHeight));
        }
        if (src.Format != PixelFormats.Bgra32)
            src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);

        byte[] bgra = new byte[_targetWidth * 4 * _targetHeight];
        src.CopyPixels(bgra, _targetWidth * 4, 0);
        return new VideoFrameData(bgra, _targetWidth, _targetHeight, timestampMs);
    }

    public void Dispose() { }
}

/// <summary>
/// Centralized Screen Recorder &amp; Instant Replay service on Ik4rusServiceHub.
/// - ZERO silent or background recording: both Recording and Instant Replay require explicit user opt-in.
/// - Instant Replay defaults strictly OFF; bounded RAM + optional bounded temp disk spillover.
/// - Always publishes visible RecordingIndicatorSnapshot state whenever recording OR replay buffering is active.
/// - Separate explicit System Audio and Microphone toggles (both OFF by default).
/// </summary>
public sealed class ScreenRecorderService : IIk4rusService
{
    private readonly MonitorService _monitorService;
    private readonly NotificationService? _notifications;
    private readonly object _gate = new();
    private readonly List<RecordingOutputItem> _history = [];

    private RecorderConfig _recorderConfig = new();
    private InstantReplayConfig _replayConfig = new(); // Enabled = false strict default
    private RecorderState _recorderState = RecorderState.Idle;
    private ReplayBufferState _replayState = ReplayBufferState.Off;
    private EncoderCapabilityReport? _cachedCaps;

    // Active recording state
    private CancellationTokenSource? _recCts;
    private Task? _recLoopTask;
    private readonly ManualResetEventSlim _pauseGate = new(true);
    private readonly Stopwatch _activeRecWatch = new();
    private string? _activeOutputPath;
    private string _activeEncoderLabel = "Idle";
    private bool _activeUsedHw;
    private int _activeFramesWritten;
    private volatile bool _audioFlushOnResumeRequested;
    private RecordingOutputItem? _lastCompletedOutput;

    // Active Instant Replay state (OFF by default)
    private CancellationTokenSource? _replayCts;
    private Task? _replayLoopTask;
    private InstantReplayRingBuffer? _replayBuffer;

    private bool _disposed;
    private long _faultCount;
    private string? _lastError;
    private DateTime? _lastActivityUtc;

    public string ServiceId => "screen-recorder";
    ServiceLifecycleState IIk4rusService.State => _disposed
        ? ServiceLifecycleState.Disposed
        : _recorderState == RecorderState.Paused
            ? ServiceLifecycleState.Paused
            : IsRecordingOrBuffering
                ? ServiceLifecycleState.Running
                : ServiceLifecycleState.Stopped;
    public int ActiveSubscriberCount => (IndicatorStateChanged?.GetInvocationList().Length ?? 0) + (RecordingSaved?.GetInvocationList().Length ?? 0);
    public long FaultCount => _faultCount;
    public string? LastError => _lastError;
    public bool IsRunning => !_disposed && IsRecordingOrBuffering;
    public RecorderState State => _recorderState;
    public ReplayBufferState ReplayState => _replayState;

    public void Start() { }
    public void Stop() { try { StopRecordingAsync().Wait(1500); } catch { } try { StopInstantReplayAsync().Wait(1500); } catch { } }
    public void Pause() => PauseRecording();
    public void Resume() => ResumeRecording();
    public RecorderConfig RecorderConfig => _recorderConfig;
    public InstantReplayConfig ReplayConfig => _replayConfig;
    public IReadOnlyList<RecordingOutputItem> History { get { lock (_gate) return [.. _history]; } }
    public bool IsRecordingOrBuffering => _recorderState is RecorderState.Recording or RecorderState.Paused || _replayState is ReplayBufferState.Buffering or ReplayBufferState.SavingReplay;

    public event Action<RecordingIndicatorSnapshot>? IndicatorStateChanged;
    public event Action<RecordingOutputItem>? RecordingSaved;

    public ScreenRecorderService(MonitorService monitorService, NotificationService? notifications = null)
    {
        _monitorService = monitorService;
        _notifications = notifications;
    }

    public EncoderCapabilityReport GetEncoderCapabilities() => _cachedCaps ??= MediaFoundationVideoEncoder.ProbeCapabilities();
    public AudioCaptureCapabilityReport GetAudioCapabilities() => PcmAudioMixer.GetCapabilities();

    public void UpdateRecorderConfig(RecorderConfig config)
    {
        _recorderConfig = config;
        PublishIndicator("Yapılandırma güncellendi");
    }

    public void UpdateReplayConfig(InstantReplayConfig config)
    {
        _replayConfig = config;
        _replayBuffer?.UpdateLimits(config.ClampedDurationSeconds, config.MaxMemoryBytes, config.MaxDiskBytes, config.AllowDiskSpillover);
        PublishIndicator(config.Enabled ? "Instant Replay hazır" : "Instant Replay kapalı");
    }

    /// <summary>
    /// Starts an explicit user-triggered screen recording session.
    /// Pass synthetic IFrameCaptureSource / IAudioPcmSource in automated tests so personal desktop/audio/mic are NEVER captured.
    /// Enforces separate explicit opt-in consent per audio source (IncludeSystemAudio &amp; IncludeMicrophone strictly default OFF).
    /// </summary>
    public (bool Started, string Message) StartRecording(
        RecorderConfig? overrideConfig = null,
        IFrameCaptureSource? customSource = null,
        IAudioPcmSource? customSystemAudioSource = null,
        IAudioPcmSource? customMicAudioSource = null)
    {
        if (_disposed) return (false, "Recorder service disposed.");
        if (_recorderState is RecorderState.Recording or RecorderState.Paused or RecorderState.Finalizing)
            return (false, "A recording session is already active.");

        if (overrideConfig is not null) _recorderConfig = overrideConfig;
        var (w, h, fps, mbps) = _recorderConfig.ResolveVideoParams();
        var audioSel = _recorderConfig.EffectiveAudio;

        IFrameCaptureSource source;
        bool isSyntheticRun = customSource is not null;
        if (customSource is not null)
        {
            source = customSource;
            w = source.Width;
            h = source.Height;
        }
        else
        {
            var mon = ResolveTargetMonitor(_recorderConfig.TargetMonitorDevice);
            CapturePixelRect rect = _recorderConfig.TargetKind switch
            {
                RecordingTargetKind.Region when _recorderConfig.RegionRect is { IsValid: true } r => r,
                RecordingTargetKind.AllMonitors => ResolveAllMonitorsRect(),
                _ => new CapturePixelRect(mon.PixelLeft, mon.PixelTop, mon.PixelWidth, mon.PixelHeight)
            };
            source = new Win32FrameCaptureSource(_recorderConfig.TargetKind, rect, _recorderConfig.TargetWindowHwnd, w, h);
        }

        // Separate explicit opt-in gate per capture source: NEVER open or consume a source unless explicitly opted in.
        IAudioPcmSource? sysAudio = audioSel.IncludeSystemAudio
            ? (customSystemAudioSource ?? (!isSyntheticRun ? new WasapiLiveAudioSource(AudioSourceKind.SystemLoopback) : null))
            : null;
        IAudioPcmSource? micAudio = audioSel.IncludeMicrophone
            ? (customMicAudioSource ?? (!isSyntheticRun ? new WasapiLiveAudioSource(AudioSourceKind.Microphone) : null))
            : null;

        string appAudioNote = audioSel.AppAudioProcessId.HasValue && !audioSel.IncludeSystemAudio
            ? " (Tekil uygulama ses izolasyonu desteklenmiyor; gizlice sistem sesi açılmadı)"
            : string.Empty;

        string outPath = RecorderPathHelper.BuildSafeVideoPath(_recorderConfig.OutputDirectory, _recorderConfig.FileNameTemplate, "IK4RUS_Rec");
        _activeOutputPath = outPath;
        _activeFramesWritten = 0;
        _audioFlushOnResumeRequested = false;
        _lastCompletedOutput = null;
        _activeRecWatch.Reset();
        _activeRecWatch.Start();
        _pauseGate.Set();
        _recorderState = RecorderState.Recording;

        _recCts = new CancellationTokenSource();
        var ct = _recCts.Token;
        uint bitrateBps = (uint)(mbps * 1_000_000);
        bool preferHw = _recorderConfig.PreferHardwareEncode;
        bool sysOptIn = sysAudio is not null;
        bool micOptIn = micAudio is not null;

        _recLoopTask = Task.Run(() => RunRecordingLoop(source, sysAudio, micAudio, sysOptIn, micOptIn, outPath, w, h, fps, bitrateBps, preferHw, ct));
        PublishIndicator("Kayıt başladı");
        _notifications?.Publish("Ekran kaydı başladı · Görünür gösterge aktif", CoreNotificationKind.General, CoreNotificationPriority.High, "screen-recorder");
        string audioTag = (sysOptIn, micOptIn) switch
        {
            (true, true) => " + Sistem + Mik (AAC)",
            (true, false) => " + Sistem Sesi (AAC)",
            (false, true) => " + Mikrofon (AAC)",
            _ => " (Ses Kapalı)"
        };
        return (true, $"Recording started ({w}×{h} @ {fps} FPS{audioTag}).{appAudioNote}");
    }

    public bool PauseRecording()
    {
        if (_recorderState != RecorderState.Recording) return false;
        _pauseGate.Reset();
        _activeRecWatch.Stop();
        _recorderState = RecorderState.Paused;
        PublishIndicator("Kayıt duraklatıldı");
        return true;
    }

    public bool ResumeRecording()
    {
        if (_recorderState != RecorderState.Paused) return false;
        _audioFlushOnResumeRequested = true;
        _activeRecWatch.Start();
        _recorderState = RecorderState.Recording;
        _pauseGate.Set();
        PublishIndicator("Kayıt devam ediyor");
        return true;
    }

    public async Task<RecordingOutputItem?> StopRecordingAsync()
    {
        if (_recorderState is not (RecorderState.Recording or RecorderState.Paused))
            return null;

        _recorderState = RecorderState.Finalizing;
        _activeRecWatch.Stop();
        _pauseGate.Set();
        PublishIndicator("Video sonlandırılıyor...");

        try { _recCts?.Cancel(); } catch { }
        if (_recLoopTask is not null)
        {
            try { await _recLoopTask.ConfigureAwait(false); } catch { }
        }
        _recCts?.Dispose();
        _recCts = null;
        _recLoopTask = null;

        _recorderState = RecorderState.Idle;
        PublishIndicator("Kayıt tamamlandı");
        return _lastCompletedOutput;
    }

    /// <summary>
    /// Starts bounded Instant Replay rolling buffer ONLY after explicit user opt-in.
    /// Audio sources require separate explicit IncludeSystemAudio / IncludeMicrophone opt-in flags.
    /// </summary>
    public (bool Started, string Message) StartInstantReplay(
        InstantReplayConfig? overrideConfig = null,
        IFrameCaptureSource? customSource = null,
        string? spillRootDir = null,
        IAudioPcmSource? customSystemAudioSource = null,
        IAudioPcmSource? customMicAudioSource = null)
    {
        if (_disposed) return (false, "Recorder service disposed.");
        if (overrideConfig is not null) _replayConfig = overrideConfig;
        if (!_replayConfig.Enabled)
            return (false, "Instant Replay is strictly opt-in (EnableInstantReplay=false). Enable explicitly first.");
        if (_replayState == ReplayBufferState.Buffering)
            return (true, "Instant Replay buffer already active.");

        bool isSyntheticRun = customSource is not null;
        int w = customSource?.Width ?? _replayConfig.Width;
        int h = customSource?.Height ?? _replayConfig.Height;
        IFrameCaptureSource source = customSource ?? CreateLiveReplaySource(w, h);

        var audioSel = _replayConfig.EffectiveAudio;
        IAudioPcmSource? sysAudio = audioSel.IncludeSystemAudio
            ? (customSystemAudioSource ?? (!isSyntheticRun ? new WasapiLiveAudioSource(AudioSourceKind.SystemLoopback) : null))
            : null;
        IAudioPcmSource? micAudio = audioSel.IncludeMicrophone
            ? (customMicAudioSource ?? (!isSyntheticRun ? new WasapiLiveAudioSource(AudioSourceKind.Microphone) : null))
            : null;

        _replayBuffer?.Dispose();
        _replayBuffer = new InstantReplayRingBuffer(
            _replayConfig.ClampedDurationSeconds,
            _replayConfig.MaxMemoryBytes,
            _replayConfig.MaxDiskBytes,
            _replayConfig.AllowDiskSpillover,
            spillRootDir);

        _replayState = ReplayBufferState.Buffering;
        _replayCts = new CancellationTokenSource();
        var ct = _replayCts.Token;
        int fps = Math.Clamp(_replayConfig.Fps, 10, 60);

        _replayLoopTask = Task.Run(() => RunReplayBufferLoop(source, sysAudio, micAudio, fps, ct));
        PublishIndicator($"Instant Replay aktif ({_replayConfig.ClampedDurationSeconds} sn)");
        return (true, $"Instant Replay buffering started ({_replayConfig.ClampedDurationSeconds}s bounded window).");
    }

    public async Task StopInstantReplayAsync()
    {
        if (_replayState == ReplayBufferState.Off) return;
        try { _replayCts?.Cancel(); } catch { }
        if (_replayLoopTask is not null)
        {
            try { await _replayLoopTask.ConfigureAwait(false); } catch { }
        }
        _replayCts?.Dispose();
        _replayCts = null;
        _replayLoopTask = null;
        _replayBuffer?.Dispose();
        _replayBuffer = null;
        _replayState = ReplayBufferState.Off;
        PublishIndicator("Instant Replay durduruldu");
    }

    public async Task<RecordingOutputItem?> SaveInstantReplayAsync(string? outputDirectoryOverride = null)
    {
        if (_replayBuffer is null || _replayState != ReplayBufferState.Buffering)
            return null;

        _replayState = ReplayBufferState.SavingReplay;
        PublishIndicator("Instant Replay kaydediliyor...");
        try
        {
            string outPath = RecorderPathHelper.BuildSafeVideoPath(
                outputDirectoryOverride ?? _replayConfig.OutputDirectory,
                "IK4RUS_Replay_{timestamp}",
                "IK4RUS_Replay");

            var flush = await Task.Run(() => _replayBuffer.FlushToMp4(
                outPath,
                Math.Clamp(_replayConfig.Fps, 10, 60),
                _replayConfig.BitrateMbps,
                _replayConfig.PreferHardwareEncode)).ConfigureAwait(false);

            if (!flush.Success || !File.Exists(outPath))
                return null;

            var audioSel = _replayConfig.EffectiveAudio;
            var item = new RecordingOutputItem(
                Guid.NewGuid().ToString("N")[..10],
                outPath,
                Path.GetFileName(outPath),
                IsInstantReplay: true,
                _replayConfig.Width,
                _replayConfig.Height,
                _replayConfig.Fps,
                flush.FrameCount,
                flush.Duration,
                new FileInfo(outPath).Length,
                flush.EncoderLabel,
                flush.UsedHardware,
                DateTime.UtcNow,
                HasAudioTrack: flush.HasAudioTrack,
                IncludedSystemAudio: flush.HasAudioTrack && audioSel.IncludeSystemAudio,
                IncludedMicrophone: flush.HasAudioTrack && audioSel.IncludeMicrophone,
                AudioChunksWritten: flush.AudioChunksWritten);

            RecordOutputItem(item);
            _notifications?.Publish($"Instant Replay kaydedildi · {item.DisplayName}", CoreNotificationKind.General, CoreNotificationPriority.High, "screen-recorder");
            return item;
        }
        finally
        {
            if (_replayState == ReplayBufferState.SavingReplay)
                _replayState = ReplayBufferState.Buffering;
            PublishIndicator($"Instant Replay aktif ({_replayConfig.ClampedDurationSeconds} sn)");
        }
    }

    public RecordingIndicatorSnapshot GetIndicatorSnapshot()
    {
        var audio = _recorderState is RecorderState.Recording or RecorderState.Paused
            ? _recorderConfig.EffectiveAudio
            : _replayConfig.EffectiveAudio;
        return new RecordingIndicatorSnapshot(
            IsVisible: IsRecordingOrBuffering,
            RecorderState: _recorderState,
            ReplayState: _replayState,
            ElapsedRecording: _activeRecWatch.Elapsed,
            BufferedReplayWindow: _replayBuffer?.CurrentWindowSpan ?? TimeSpan.Zero,
            SystemAudioActive: IsRecordingOrBuffering && audio.IncludeSystemAudio,
            MicrophoneActive: IsRecordingOrBuffering && audio.IncludeMicrophone,
            EncoderLabel: _activeEncoderLabel,
            StatusText: _recorderState == RecorderState.Recording ? "REC" : _recorderState == RecorderState.Paused ? "PAUSED" : _replayState == ReplayBufferState.Buffering ? "REPLAY" : "IDLE");
    }

    private void RunRecordingLoop(
        IFrameCaptureSource source,
        IAudioPcmSource? sysAudio,
        IAudioPcmSource? micAudio,
        bool sysOptIn,
        bool micOptIn,
        string outPath,
        int w,
        int h,
        int fps,
        uint bitrateBps,
        bool preferHw,
        CancellationToken ct)
    {
        int intervalMs = Math.Max(15, 1000 / Math.Max(1, fps));
        int frameIndex = 0;
        bool enableAudioTrack = sysAudio is not null || micAudio is not null;
        int audioFramesPerVideoFrame = Math.Max(480, PcmAudioMixer.TargetSampleRate / Math.Max(1, fps));
        long audioSampleCursor = 0;
        bool actualAudioEnabled = false;
        int actualAudioChunks = 0;
        try
        {
            using (source)
            using (sysAudio)
            using (micAudio)
            using (var encoder = new MediaFoundationVideoEncoder(outPath, w, h, fps, bitrateBps, preferHw, enableAudioTrack: enableAudioTrack))
            {
                _activeEncoderLabel = encoder.EncoderBackendLabel;
                _activeUsedHw = encoder.UsedHardwareTransforms;
                actualAudioEnabled = encoder.AudioTrackEnabled;
                PublishIndicator("Kayıt aktif");

                var pace = Stopwatch.StartNew();
                while (!ct.IsCancellationRequested)
                {
                    try { _pauseGate.Wait(ct); }
                    catch (OperationCanceledException) { break; }

                    // Flush any stale audio buffered while paused so A/V stays synchronized on resume
                    if (_audioFlushOnResumeRequested)
                    {
                        _audioFlushOnResumeRequested = false;
                        sysAudio?.FlushPending();
                        micAudio?.FlushPending();
                    }

                    long frameStart = pace.ElapsedMilliseconds;
                    var frame = source.CaptureNextFrame(_activeRecWatch.ElapsedMilliseconds);
                    if (frame is not null)
                    {
                        encoder.WriteBgraFrame(frame.BgraTopDown, frameIndex++);
                        _activeFramesWritten = frameIndex;

                        if (encoder.AudioTrackEnabled)
                        {
                            byte[]? sysPcm = sysAudio?.ReadPcm16Frames(audioFramesPerVideoFrame);
                            byte[]? micPcm = micAudio?.ReadPcm16Frames(audioFramesPerVideoFrame);
                            byte[] mixed = PcmAudioMixer.MixStereoPcm16(sysPcm, micPcm);
                            if (mixed.Length > 0)
                            {
                                long audioSampleTimeHns = audioSampleCursor * 10_000_000L / PcmAudioMixer.TargetSampleRate;
                                encoder.WriteAudioPcm16(mixed, audioSampleTimeHns);
                                audioSampleCursor += mixed.Length / PcmAudioMixer.BytesPerFrame;
                            }
                        }

                        if (frameIndex % Math.Max(1, fps / 2) == 0)
                            PublishIndicator("Kayıt aktif");
                    }

                    int spent = (int)(pace.ElapsedMilliseconds - frameStart);
                    int sleep = intervalMs - spent;
                    if (sleep > 1 && !ct.IsCancellationRequested)
                    {
                        try { Task.Delay(sleep, ct).Wait(ct); }
                        catch (OperationCanceledException) { break; }
                    }
                }
                encoder.FinalizeVideo();
                actualAudioChunks = encoder.AudioChunksWritten;
            }

            if (File.Exists(outPath) && _activeFramesWritten > 0)
            {
                var item = new RecordingOutputItem(
                    Guid.NewGuid().ToString("N")[..10],
                    outPath,
                    Path.GetFileName(outPath),
                    IsInstantReplay: false,
                    w, h, fps,
                    _activeFramesWritten,
                    _activeRecWatch.Elapsed,
                    new FileInfo(outPath).Length,
                    _activeEncoderLabel,
                    _activeUsedHw,
                    DateTime.UtcNow,
                    HasAudioTrack: actualAudioEnabled,
                    IncludedSystemAudio: actualAudioEnabled && sysOptIn,
                    IncludedMicrophone: actualAudioEnabled && micOptIn,
                    AudioChunksWritten: actualAudioChunks);
                _lastCompletedOutput = item;
                RecordOutputItem(item);
            }
        }
        catch (Exception ex)
        {
            _faultCount++;
            _lastError = ex.Message;
            _recorderState = RecorderState.Error;
            PublishIndicator($"Kayıt hatası: {ex.Message}");
        }
    }

    private void RunReplayBufferLoop(IFrameCaptureSource source, IAudioPcmSource? sysAudio, IAudioPcmSource? micAudio, int fps, CancellationToken ct)
    {
        int intervalMs = Math.Max(20, 1000 / Math.Max(1, fps));
        int audioFramesPerVideoFrame = Math.Max(480, PcmAudioMixer.TargetSampleRate / Math.Max(1, fps));
        var watch = Stopwatch.StartNew();
        try
        {
            using (source)
            using (sysAudio)
            using (micAudio)
            {
                while (!ct.IsCancellationRequested)
                {
                    long t0 = watch.ElapsedMilliseconds;
                    var frame = source.CaptureNextFrame(t0);
                    if (frame is not null)
                    {
                        _replayBuffer?.PushFrame(frame);
                        if (sysAudio is not null || micAudio is not null)
                        {
                            byte[]? sysPcm = sysAudio?.ReadPcm16Frames(audioFramesPerVideoFrame);
                            byte[]? micPcm = micAudio?.ReadPcm16Frames(audioFramesPerVideoFrame);
                            byte[] mixed = PcmAudioMixer.MixStereoPcm16(sysPcm, micPcm);
                            if (mixed.Length > 0)
                                _replayBuffer?.PushAudioChunk(new AudioPcmChunk(mixed, t0));
                        }
                    }

                    int sleep = intervalMs - (int)(watch.ElapsedMilliseconds - t0);
                    if (sleep > 1 && !ct.IsCancellationRequested)
                    {
                        try { Task.Delay(sleep, ct).Wait(ct); }
                        catch (OperationCanceledException) { break; }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _faultCount++;
            _lastError = ex.Message;
            _replayState = ReplayBufferState.Error;
            PublishIndicator($"Replay hatası: {ex.Message}");
        }
    }

    private void RecordOutputItem(RecordingOutputItem item)
    {
        _lastActivityUtc = DateTime.UtcNow;
        lock (_gate)
        {
            _history.Insert(0, item);
            if (_history.Count > 50) _history.RemoveRange(50, _history.Count - 50);
        }
        RecordingSaved?.Invoke(item);
    }

    private IFrameCaptureSource CreateLiveReplaySource(int w, int h)
    {
        var mon = _monitorService.GetPrimaryMonitor();
        var rect = new CapturePixelRect(mon.PixelLeft, mon.PixelTop, mon.PixelWidth, mon.PixelHeight);
        return new Win32FrameCaptureSource(RecordingTargetKind.Monitor, rect, IntPtr.Zero, w, h);
    }

    private MonitorInfoModel ResolveTargetMonitor(string? device)
    {
        var all = _monitorService.GetMonitors();
        if (!string.IsNullOrWhiteSpace(device))
        {
            var found = all.FirstOrDefault(m => string.Equals(m.DeviceName, device, StringComparison.OrdinalIgnoreCase));
            if (found is not null) return found;
        }
        return _monitorService.GetPrimaryMonitor();
    }

    private CapturePixelRect ResolveAllMonitorsRect()
    {
        var all = _monitorService.GetMonitors();
        if (all.Count == 0)
        {
            var p = _monitorService.GetPrimaryMonitor();
            return new CapturePixelRect(p.PixelLeft, p.PixelTop, p.PixelWidth, p.PixelHeight);
        }
        int l = all.Min(m => m.PixelLeft);
        int t = all.Min(m => m.PixelTop);
        int r = all.Max(m => m.PixelLeft + m.PixelWidth);
        int b = all.Max(m => m.PixelTop + m.PixelHeight);
        return new CapturePixelRect(l, t, r - l, b - t);
    }

    private void PublishIndicator(string status)
    {
        var snap = GetIndicatorSnapshot() with { StatusText = status };
        IndicatorStateChanged?.Invoke(snap);
    }

    public ServiceHealthSnapshot GetHealthSnapshot() => new(
        ServiceId,
        ((IIk4rusService)this).State,
        ActiveSubscriberCount,
        FaultCount,
        LastError,
        _lastActivityUtc);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { StopRecordingAsync().Wait(2000); } catch { }
        try { StopInstantReplayAsync().Wait(2000); } catch { }
        _pauseGate.Dispose();
        IndicatorStateChanged = null;
        RecordingSaved = null;
    }
}
