using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IK4RUS.Desktop.Core.Recorder;

/// <summary>
/// Real bounded Instant Replay ring buffer supporting 15/30/60/120s rolling windows,
/// strict memory cap (in-RAM ring) + optional bounded temp disk spillover, automatic oldest-frame
/// eviction, deterministic cleanup on Clear/Dispose, and direct H.264 MP4 flush via MediaFoundationVideoEncoder.
/// </summary>
public sealed class InstantReplayRingBuffer : IDisposable
{
    private sealed class BufferedFrameEntry
    {
        public required long TimestampMs { get; init; }
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required int PayloadBytes { get; init; }
        public byte[]? MemoryJpeg { get; set; }
        public string? DiskFilePath { get; set; }
    }

    private readonly object _gate = new();
    private readonly Queue<BufferedFrameEntry> _frames = new();
    private readonly Queue<AudioPcmChunk> _audioChunks = new();
    private readonly string _spillDir;
    private long _durationWindowMs;
    private long _maxMemoryBytes;
    private long _maxDiskBytes;
    private bool _allowDiskSpillover;
    private long _currentMemoryBytes;
    private long _currentAudioMemoryBytes;
    private long _currentDiskBytes;
    private long _evictedFrameCount;
    private long _nextDiskSeq;
    private bool _disposed;

    public int BufferedFrameCount { get { lock (_gate) return _frames.Count; } }
    public int BufferedAudioChunkCount { get { lock (_gate) return _audioChunks.Count; } }
    public long CurrentMemoryBytes { get { lock (_gate) return _currentMemoryBytes + _currentAudioMemoryBytes; } }
    public long CurrentDiskBytes { get { lock (_gate) return _currentDiskBytes; } }
    public long EvictedFrameCount { get { lock (_gate) return _evictedFrameCount; } }
    public TimeSpan CurrentWindowSpan
    {
        get
        {
            lock (_gate)
            {
                if (_frames.Count < 2) return TimeSpan.Zero;
                long oldest = _frames.Peek().TimestampMs;
                long newest = _frames.Last().TimestampMs;
                return TimeSpan.FromMilliseconds(Math.Max(0, newest - oldest));
            }
        }
    }

    public InstantReplayRingBuffer(int durationSeconds, long maxMemoryBytes, long maxDiskBytes, bool allowDiskSpillover, string? spillRootDir = null)
    {
        _durationWindowMs = Math.Clamp(durationSeconds, 1, 120) * 1000L;
        _maxMemoryBytes = Math.Max(64 * 1024, maxMemoryBytes);
        _maxDiskBytes = Math.Max(64 * 1024, maxDiskBytes);
        _allowDiskSpillover = allowDiskSpillover;
        string root = !string.IsNullOrWhiteSpace(spillRootDir) ? spillRootDir : Path.Combine(Path.GetTempPath(), "IK4RUS_ReplaySpill");
        _spillDir = Path.Combine(root, Guid.NewGuid().ToString("N")[..10]);
    }

    public void UpdateLimits(int durationSeconds, long maxMemoryBytes, long maxDiskBytes, bool allowDiskSpillover)
    {
        lock (_gate)
        {
            _durationWindowMs = Math.Clamp(durationSeconds, 1, 120) * 1000L;
            _maxMemoryBytes = Math.Max(64 * 1024, maxMemoryBytes);
            _maxDiskBytes = Math.Max(64 * 1024, maxDiskBytes);
            _allowDiskSpillover = allowDiskSpillover;
            EnforceBoundsLocked(_frames.Count > 0 ? _frames.Last().TimestampMs : 0);
        }
    }

    public void PushFrame(VideoFrameData frame, int jpegQuality = 80)
    {
        if (_disposed) return;
        byte[] jpeg = CompressBgraToJpeg(frame.BgraTopDown, frame.Width, frame.Height, jpegQuality);

        lock (_gate)
        {
            if (_disposed) return;
            var entry = new BufferedFrameEntry
            {
                TimestampMs = frame.TimestampMs,
                Width = frame.Width,
                Height = frame.Height,
                PayloadBytes = jpeg.Length
            };

            if (_currentMemoryBytes + jpeg.Length <= _maxMemoryBytes)
            {
                entry.MemoryJpeg = jpeg;
                _currentMemoryBytes += jpeg.Length;
            }
            else if (_allowDiskSpillover && jpeg.Length <= _maxDiskBytes)
            {
                Directory.CreateDirectory(_spillDir);
                string file = Path.Combine(_spillDir, $"f_{++_nextDiskSeq:D8}.jpg");
                File.WriteAllBytes(file, jpeg);
                entry.DiskFilePath = file;
                _currentDiskBytes += jpeg.Length;
            }
            else
            {
                // Make room in memory by evicting oldest frames first
                while (_frames.Count > 0 && _currentMemoryBytes + jpeg.Length > _maxMemoryBytes)
                    DequeueOldestLocked();

                if (jpeg.Length <= _maxMemoryBytes)
                {
                    entry.MemoryJpeg = jpeg;
                    _currentMemoryBytes += jpeg.Length;
                }
                else
                {
                    return; // Single frame exceeds configured cap
                }
            }

            _frames.Enqueue(entry);
            EnforceBoundsLocked(frame.TimestampMs);
        }
    }

    public void PushAudioChunk(AudioPcmChunk chunk)
    {
        if (_disposed || chunk.Pcm16Stereo.Length == 0) return;
        lock (_gate)
        {
            if (_disposed) return;
            _audioChunks.Enqueue(chunk);
            _currentAudioMemoryBytes += chunk.Pcm16Stereo.Length;
            EnforceBoundsLocked(chunk.TimestampMs);
        }
    }

    public (bool Success, int FrameCount, TimeSpan Duration, string EncoderLabel, bool UsedHardware, string Message, bool HasAudioTrack, int AudioChunksWritten) FlushToMp4(
        string outputMp4Path, int fps, int bitrateMbps, bool preferHardwareEncode)
    {
        List<(long Ts, int W, int H, byte[] Jpeg)> snapshot;
        List<AudioPcmChunk> audioSnapshot;
        lock (_gate)
        {
            if (_frames.Count == 0)
                return (false, 0, TimeSpan.Zero, "None", false, "Replay buffer is empty.", false, 0);

            snapshot = new List<(long, int, int, byte[])>(_frames.Count);
            foreach (var f in _frames)
            {
                byte[]? bytes = f.MemoryJpeg;
                if (bytes is null && !string.IsNullOrWhiteSpace(f.DiskFilePath) && File.Exists(f.DiskFilePath))
                    bytes = File.ReadAllBytes(f.DiskFilePath);
                if (bytes is not null)
                    snapshot.Add((f.TimestampMs, f.Width, f.Height, bytes));
            }
            audioSnapshot = [.. _audioChunks];
        }

        if (snapshot.Count == 0)
            return (false, 0, TimeSpan.Zero, "None", false, "No readable replay frames.", false, 0);

        int w = snapshot[0].W;
        int h = snapshot[0].H;
        uint bitrateBps = (uint)(Math.Clamp(bitrateMbps, 1, 50) * 1_000_000);
        long firstTs = snapshot[0].Ts;
        long lastTs = snapshot[^1].Ts;

        // Keep only audio chunks aligned within the flushed video window [firstTs - 50ms .. lastTs + 50ms]
        var alignedAudio = audioSnapshot
            .Where(a => a.TimestampMs >= firstTs - 50 && a.TimestampMs <= lastTs + 100 && a.Pcm16Stereo.Length > 0)
            .ToList();
        bool enableAudio = alignedAudio.Count > 0;

        using var encoder = new MediaFoundationVideoEncoder(outputMp4Path, w, h, fps, bitrateBps, preferHardwareEncode, enableAudioTrack: enableAudio);
        for (int i = 0; i < snapshot.Count; i++)
        {
            byte[] bgra = DecodeJpegToBgra(snapshot[i].Jpeg, encoder.Width, encoder.Height);
            encoder.WriteBgraFrame(bgra, i);
        }

        if (encoder.AudioTrackEnabled && alignedAudio.Count > 0)
        {
            long audioSampleCursor = 0;
            foreach (var chunk in alignedAudio)
            {
                long sampleTimeHns = audioSampleCursor * 10_000_000L / PcmAudioMixer.TargetSampleRate;
                encoder.WriteAudioPcm16(chunk.Pcm16Stereo, sampleTimeHns);
                audioSampleCursor += chunk.Pcm16Stereo.Length / PcmAudioMixer.BytesPerFrame;
            }
        }
        encoder.FinalizeVideo();

        TimeSpan dur = snapshot.Count > 1 && lastTs > firstTs
            ? TimeSpan.FromMilliseconds(lastTs - firstTs)
            : TimeSpan.FromSeconds(snapshot.Count / (double)Math.Max(1, fps));

        return (true, snapshot.Count, dur, encoder.EncoderBackendLabel, encoder.UsedHardwareTransforms,
            $"Saved Instant Replay ({snapshot.Count} frames, {dur.TotalSeconds:F1}s{(encoder.AudioTrackEnabled ? ", AAC" : "")}).",
            encoder.AudioTrackEnabled,
            encoder.AudioChunksWritten);
    }

    public void Clear()
    {
        lock (_gate)
        {
            while (_frames.Count > 0)
                DequeueOldestLocked(countAsEviction: false);
            _audioChunks.Clear();
            _currentMemoryBytes = 0;
            _currentAudioMemoryBytes = 0;
            _currentDiskBytes = 0;
        }
        CleanupSpillDirectory();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Clear();
    }

    private void EnforceBoundsLocked(long latestTimestampMs)
    {
        while (_frames.Count > 1 && (latestTimestampMs - _frames.Peek().TimestampMs) > _durationWindowMs)
            DequeueOldestLocked();

        while (_frames.Count > 1 && (_currentMemoryBytes + _currentAudioMemoryBytes) > _maxMemoryBytes)
            DequeueOldestLocked();

        while (_frames.Count > 1 && _currentDiskBytes > _maxDiskBytes)
            DequeueOldestLocked();

        // Keep audio buffer aligned to the video window & strictly bounded inside memory cap
        long minAudioTs = _frames.Count > 0 ? _frames.Peek().TimestampMs - 50 : latestTimestampMs - _durationWindowMs;
        while (_audioChunks.Count > 0 && (_audioChunks.Peek().TimestampMs < minAudioTs || (_currentMemoryBytes + _currentAudioMemoryBytes) > _maxMemoryBytes))
        {
            var oldAudio = _audioChunks.Dequeue();
            _currentAudioMemoryBytes = Math.Max(0, _currentAudioMemoryBytes - oldAudio.Pcm16Stereo.Length);
        }
    }

    private void DequeueOldestLocked(bool countAsEviction = true)
    {
        if (_frames.Count == 0) return;
        var old = _frames.Dequeue();
        if (old.MemoryJpeg is not null)
        {
            _currentMemoryBytes = Math.Max(0, _currentMemoryBytes - old.PayloadBytes);
            old.MemoryJpeg = null;
        }
        if (!string.IsNullOrWhiteSpace(old.DiskFilePath))
        {
            _currentDiskBytes = Math.Max(0, _currentDiskBytes - old.PayloadBytes);
            try { if (File.Exists(old.DiskFilePath)) File.Delete(old.DiskFilePath); } catch { }
            old.DiskFilePath = null;
        }
        if (countAsEviction) _evictedFrameCount++;
    }

    private void CleanupSpillDirectory()
    {
        try
        {
            if (Directory.Exists(_spillDir))
                Directory.Delete(_spillDir, recursive: true);
        }
        catch { }
    }

    private static byte[] CompressBgraToJpeg(byte[] bgra, int width, int height, int quality)
    {
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);
        bmp.Freeze();
        var enc = new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 40, 95) };
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    private static byte[] DecodeJpegToBgra(byte[] jpeg, int targetWidth, int targetHeight)
    {
        using var ms = new MemoryStream(jpeg);
        var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        BitmapSource src = dec.Frames[0];
        if (src.PixelWidth != targetWidth || src.PixelHeight != targetHeight)
        {
            src = new TransformedBitmap(src, new ScaleTransform((double)targetWidth / src.PixelWidth, (double)targetHeight / src.PixelHeight));
        }
        if (src.Format != PixelFormats.Bgra32)
            src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);

        byte[] bgra = new byte[targetWidth * 4 * targetHeight];
        src.CopyPixels(bgra, targetWidth * 4, 0);
        return bgra;
    }
}
