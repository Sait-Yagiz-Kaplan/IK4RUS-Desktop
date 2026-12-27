using System.IO;
using IK4RUS.Desktop.Core.Capture;

namespace IK4RUS.Desktop.Core.Recorder;

public enum RecordingTargetKind
{
    Monitor,
    Window,
    Region,
    AllMonitors
}

public enum VideoQualityPreset
{
    Balanced720p30,
    Crisp1080p30,
    Smooth1080p60,
    Custom
}

public enum RecorderState
{
    Idle,
    Recording,
    Paused,
    Finalizing,
    Error
}

public enum ReplayBufferState
{
    Off,
    Buffering,
    SavingReplay,
    Error
}

/// <summary>
/// Separate, explicit opt-in audio capture selection. Both System Audio and Microphone strictly default to FALSE.
/// Never falls back silently to system-wide audio if only AppAudioProcessId is requested.
/// </summary>
public sealed record AudioCaptureSelection(
    bool IncludeSystemAudio = false,
    bool IncludeMicrophone = false,
    string? SystemAudioDeviceName = null,
    string? MicrophoneDeviceName = null,
    int? AppAudioProcessId = null)
{
    public bool HasAnyExplicitAudio => IncludeSystemAudio || IncludeMicrophone;
}

/// <summary>
/// Honest capability report for audio capture paths (System Loopback, Microphone, and per-app isolation).
/// </summary>
public sealed record AudioCaptureCapabilityReport(
    bool SystemLoopbackSupported,
    bool MicrophoneCaptureSupported,
    bool PerAppIsolationSupported,
    string SummaryTr,
    string SummaryEn);

public sealed record RecorderConfig(
    RecordingTargetKind TargetKind = RecordingTargetKind.Monitor,
    string? TargetMonitorDevice = null,
    IntPtr TargetWindowHwnd = default,
    CapturePixelRect? RegionRect = null,
    VideoQualityPreset QualityPreset = VideoQualityPreset.Crisp1080p30,
    int Width = 1920,
    int Height = 1080,
    int Fps = 30,
    int BitrateMbps = 8,
    bool PreferHardwareEncode = true,
    AudioCaptureSelection? Audio = null,
    string? OutputDirectory = null,
    string FileNameTemplate = "IK4RUS_Rec_{timestamp}")
{
    public AudioCaptureSelection EffectiveAudio => Audio ?? new AudioCaptureSelection();

    public (int EffectiveWidth, int EffectiveHeight, int EffectiveFps, int EffectiveBitrateMbps) ResolveVideoParams()
    {
        (int w, int h, int fps, int mbps) = QualityPreset switch
        {
            VideoQualityPreset.Balanced720p30 => (1280, 720, 30, 5),
            VideoQualityPreset.Crisp1080p30 => (1920, 1080, 30, 8),
            VideoQualityPreset.Smooth1080p60 => (1920, 1080, 60, 14),
            _ => (Width, Height, Fps, BitrateMbps)
        };
        w = MakeEven(Math.Clamp(w, 160, 3840));
        h = MakeEven(Math.Clamp(h, 120, 2160));
        fps = Math.Clamp(fps, 10, 60);
        mbps = Math.Clamp(mbps, 1, 50);
        return (w, h, fps, mbps);
    }

    private static int MakeEven(int v) => (v & 1) == 0 ? v : v - 1;
}

/// <summary>
/// Instant Replay configuration. Strictly OFF by default (Enabled = false).
/// Bounded by configured duration (15/30/60/120s), memory cap, and optional disk cache cap.
/// </summary>
public sealed record InstantReplayConfig(
    bool Enabled = false,
    int DurationSeconds = 30,
    int MaxMemoryMb = 128,
    int MaxDiskCacheMb = 512,
    bool AllowDiskSpillover = true,
    int Width = 1280,
    int Height = 720,
    int Fps = 30,
    int BitrateMbps = 8,
    bool PreferHardwareEncode = true,
    AudioCaptureSelection? Audio = null,
    string? OutputDirectory = null)
{
    public static readonly int[] AllowedDurationsSeconds = [15, 30, 60, 120];

    public int ClampedDurationSeconds => AllowedDurationsSeconds.Contains(DurationSeconds)
        ? DurationSeconds
        : AllowedDurationsSeconds.OrderBy(d => Math.Abs(d - DurationSeconds)).First();

    public long MaxMemoryBytes => Math.Clamp(MaxMemoryMb, 16, 1024) * 1024L * 1024L;
    public long MaxDiskBytes => Math.Clamp(MaxDiskCacheMb, 32, 4096) * 1024L * 1024L;
    public AudioCaptureSelection EffectiveAudio => Audio ?? new AudioCaptureSelection();
}

public sealed record EncoderCapabilityReport(
    bool MediaFoundationAvailable,
    bool HardwareH264MftDetected,
    IReadOnlyList<string> HardwareEncoderNames,
    bool SoftwareH264Available,
    string Summary);

public sealed record RecordingIndicatorSnapshot(
    bool IsVisible,
    RecorderState RecorderState,
    ReplayBufferState ReplayState,
    TimeSpan ElapsedRecording,
    TimeSpan BufferedReplayWindow,
    bool SystemAudioActive,
    bool MicrophoneActive,
    string EncoderLabel,
    string StatusText);

public sealed record RecordingOutputItem(
    string Id,
    string FilePath,
    string DisplayName,
    bool IsInstantReplay,
    int Width,
    int Height,
    int Fps,
    int FrameCount,
    TimeSpan Duration,
    long FileBytes,
    string EncoderBackend,
    bool UsedHardwareTransforms,
    DateTime CreatedUtc,
    bool HasAudioTrack = false,
    bool IncludedSystemAudio = false,
    bool IncludedMicrophone = false,
    int AudioChunksWritten = 0);

public sealed record AudioPcmChunk(
    byte[] Pcm16Stereo,
    long TimestampMs,
    int SampleRate = 48000,
    int Channels = 2);

public enum AudioSourceKind
{
    SystemLoopback,
    Microphone
}

public interface IAudioPcmSource : IDisposable
{
    AudioSourceKind SourceKind { get; }
    int SampleRate { get; }
    int Channels { get; }
    bool IsActive { get; }
    string DeviceLabel { get; }
    byte[] ReadPcm16Frames(int frameCount);
    void FlushPending();
}

public sealed record VideoFrameData(
    byte[] BgraTopDown,
    int Width,
    int Height,
    long TimestampMs);

public interface IFrameCaptureSource : IDisposable
{
    int Width { get; }
    int Height { get; }
    bool IsProtectedContentBlocked { get; }
    VideoFrameData? CaptureNextFrame(long timestampMs);
}

public static class RecorderPathHelper
{
    public static string BuildSafeVideoPath(string? outputDir, string template, string defaultPrefix)
    {
        string dir = !string.IsNullOrWhiteSpace(outputDir)
            ? outputDir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "IK4RUS Recordings");
        Directory.CreateDirectory(dir);

        DateTime ts = DateTime.Now;
        string name = string.IsNullOrWhiteSpace(template) ? $"{defaultPrefix}_{{timestamp}}" : template;
        name = name
            .Replace("{timestamp}", ts.ToString("yyyyMMdd_HHmmss"), StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", ts.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase);
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        name = name.Trim().Trim('.');
        if (string.IsNullOrWhiteSpace(name))
            name = $"{defaultPrefix}_{ts:yyyyMMdd_HHmmss}";

        string candidate = Path.Combine(dir, name + ".mp4");
        int i = 1;
        while (File.Exists(candidate) && i < 1000)
        {
            candidate = Path.Combine(dir, $"{name}_{i}.mp4");
            i++;
        }
        return candidate;
    }
}
