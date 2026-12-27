using System.Runtime.InteropServices;
using IK4RUS.Desktop.Core.Audio;

namespace IK4RUS.Desktop.Core.Recorder;

/// <summary>
/// Deterministic, zero-device synthetic 48 kHz stereo PCM16 audio source for automated/headless tests.
/// NEVER opens real microphone, WASAPI loopback, or mutates OS volume.
/// </summary>
public sealed class SyntheticPcmAudioSource : IAudioPcmSource
{
    private readonly double _frequencyHz;
    private readonly double _amplitude;
    private long _sampleCursor;
    private bool _disposed;

    public AudioSourceKind SourceKind { get; }
    public int SampleRate => 48000;
    public int Channels => 2;
    public bool IsActive => !_disposed;
    public string DeviceLabel { get; }
    public long TotalFramesGenerated { get; private set; }
    public int FlushCount { get; private set; }

    public SyntheticPcmAudioSource(AudioSourceKind sourceKind, double frequencyHz = 440.0, double amplitude = 0.28, string? deviceLabel = null)
    {
        SourceKind = sourceKind;
        _frequencyHz = Math.Clamp(frequencyHz, 60.0, 8000.0);
        _amplitude = Math.Clamp(amplitude, 0.0, 0.9);
        DeviceLabel = deviceLabel ?? (sourceKind == AudioSourceKind.SystemLoopback
            ? "Synthetic System Loopback (Test Fixture)"
            : "Synthetic Microphone (Test Fixture)");
    }

    public byte[] ReadPcm16Frames(int frameCount)
    {
        if (_disposed || frameCount <= 0) return [];
        byte[] buffer = new byte[frameCount * 4]; // stereo 16-bit = 4 bytes/frame
        double phaseInc = 2.0 * Math.PI * _frequencyHz / SampleRate;

        for (int i = 0; i < frameCount; i++)
        {
            double s = Math.Sin((_sampleCursor + i) * phaseInc) * _amplitude;
            short sampleL = (short)Math.Clamp(Math.Round(s * short.MaxValue), short.MinValue, short.MaxValue);
            // Slight stereo differentiation for realistic L/R stereo verification
            short sampleR = (short)Math.Clamp(Math.Round(s * 0.92 * short.MaxValue), short.MinValue, short.MaxValue);
            int offset = i * 4;
            buffer[offset] = (byte)(sampleL & 0xFF);
            buffer[offset + 1] = (byte)((sampleL >> 8) & 0xFF);
            buffer[offset + 2] = (byte)(sampleR & 0xFF);
            buffer[offset + 3] = (byte)((sampleR >> 8) & 0xFF);
        }

        _sampleCursor += frameCount;
        TotalFramesGenerated += frameCount;
        return buffer;
    }

    public void FlushPending()
    {
        FlushCount++;
    }

    public void Dispose()
    {
        _disposed = true;
    }
}

/// <summary>
/// Pure PCM16 stereo mixer &amp; diagnostics utility for combining explicitly opted-in
/// System Loopback and Microphone streams without clipping or mutating OS volume.
/// </summary>
public static class PcmAudioMixer
{
    public const int TargetSampleRate = 48000;
    public const int TargetChannels = 2;
    public const int BytesPerFrame = 4; // 16-bit stereo

    public static AudioCaptureCapabilityReport GetCapabilities() => new(
        SystemLoopbackSupported: true,
        MicrophoneCaptureSupported: true,
        PerAppIsolationSupported: false,
        SummaryTr: "Sistem Sesi (WASAPI Loopback) ve Mikrofon ayrı açık seçimle AAC olarak kaydedilir. Tekil uygulama ses izolasyonu (Windows Process Loopback) henüz etkin değil; gizlice sistem sesine düşülmez.",
        SummaryEn: "System Audio (WASAPI Loopback) and Microphone are muxed to AAC with separate explicit opt-in. Isolated per-app audio (Windows Process Loopback) is not yet active and never silently falls back to full system audio.");

    /// <summary>
    /// Mixes optional System Loopback and Microphone 48 kHz stereo PCM16 buffers cleanly with
    /// saturation protection. If only one buffer is provided, returns it directly with zero distortion.
    /// </summary>
    public static byte[] MixStereoPcm16(byte[]? systemPcm, byte[]? micPcm, float systemGain = 1.0f, float micGain = 1.0f)
    {
        bool hasSys = systemPcm is { Length: > 0 };
        bool hasMic = micPcm is { Length: > 0 };
        if (!hasSys && !hasMic) return [];

        if (hasSys && !hasMic && Math.Abs(systemGain - 1.0f) < 0.001f)
            return systemPcm!;
        if (hasMic && !hasSys && Math.Abs(micGain - 1.0f) < 0.001f)
            return micPcm!;

        int byteLen = Math.Max(systemPcm?.Length ?? 0, micPcm?.Length ?? 0);
        byteLen &= ~3; // align to 4-byte stereo frames
        byte[] output = new byte[byteLen];

        int sampleCount = byteLen / 2;
        for (int s = 0; s < sampleCount; s++)
        {
            int idx = s * 2;
            float sum = 0f;
            if (hasSys && idx + 1 < systemPcm!.Length)
            {
                short v = (short)(systemPcm[idx] | (systemPcm[idx + 1] << 8));
                sum += v * systemGain;
            }
            if (hasMic && idx + 1 < micPcm!.Length)
            {
                short v = (short)(micPcm[idx] | (micPcm[idx + 1] << 8));
                sum += v * micGain;
            }

            // Soft limiter near full scale when both sources sum loudly
            if (sum > 28000f) sum = 28000f + (sum - 28000f) * 0.25f;
            else if (sum < -28000f) sum = -28000f + (sum + 28000f) * 0.25f;

            short clamped = (short)Math.Clamp((int)Math.Round(sum), short.MinValue, short.MaxValue);
            output[idx] = (byte)(clamped & 0xFF);
            output[idx + 1] = (byte)((clamped >> 8) & 0xFF);
        }
        return output;
    }

    public static double ComputeRmsNormalized(ReadOnlySpan<byte> pcm16)
    {
        int samples = pcm16.Length / 2;
        if (samples == 0) return 0.0;
        double sumSq = 0.0;
        for (int i = 0; i < samples; i++)
        {
            short v = (short)(pcm16[i * 2] | (pcm16[i * 2 + 1] << 8));
            double n = v / 32768.0;
            sumSq += n * n;
        }
        return Math.Sqrt(sumSq / samples);
    }

    /// <summary>
    /// Converts arbitrary interleaved float32 PCM (at srcRate/srcChannels) to 48 kHz stereo PCM16.
    /// </summary>
    public static byte[] ConvertFloatToStereo48kPcm16(ReadOnlySpan<float> interleaved, int srcChannels, int srcSampleRate)
    {
        if (interleaved.IsEmpty || srcChannels <= 0 || srcSampleRate <= 0) return [];
        int srcFrames = interleaved.Length / srcChannels;
        if (srcFrames <= 0) return [];

        int dstFrames = srcSampleRate == TargetSampleRate
            ? srcFrames
            : Math.Max(1, (int)Math.Round(srcFrames * (double)TargetSampleRate / srcSampleRate));

        byte[] outBytes = new byte[dstFrames * BytesPerFrame];
        double ratio = srcFrames > 1 && dstFrames > 1
            ? (double)(srcFrames - 1) / (dstFrames - 1)
            : 0.0;

        for (int df = 0; df < dstFrames; df++)
        {
            double pos = srcSampleRate == TargetSampleRate ? df : df * ratio;
            int idx0 = Math.Min(srcFrames - 1, (int)pos);
            int idx1 = Math.Min(srcFrames - 1, idx0 + 1);
            float frac = (float)(pos - idx0);

            float l0 = interleaved[idx0 * srcChannels];
            float r0 = srcChannels > 1 ? interleaved[idx0 * srcChannels + 1] : l0;
            float l1 = interleaved[idx1 * srcChannels];
            float r1 = srcChannels > 1 ? interleaved[idx1 * srcChannels + 1] : l1;

            float l = l0 + (l1 - l0) * frac;
            float r = r0 + (r1 - r0) * frac;

            short sl = (short)Math.Clamp((int)Math.Round(l * 32767f), short.MinValue, short.MaxValue);
            short sr = (short)Math.Clamp((int)Math.Round(r * 32767f), short.MinValue, short.MaxValue);

            int o = df * 4;
            outBytes[o] = (byte)(sl & 0xFF);
            outBytes[o + 1] = (byte)((sl >> 8) & 0xFF);
            outBytes[o + 2] = (byte)(sr & 0xFF);
            outBytes[o + 3] = (byte)((sr >> 8) & 0xFF);
        }
        return outBytes;
    }
}

/// <summary>
/// Live opt-in WASAPI capture source (either System Render Loopback OR Microphone Capture).
/// - Read-only capture: NEVER mutates Windows master volume, app volumes, or microphone mute state.
/// - Bounded internal ring queue (max ~1s PCM = 192 KB) prevents memory growth.
/// - NEVER instantiated unless user explicitly opts into System Audio or Microphone in a live session.
/// </summary>
internal sealed class WasapiLiveAudioSource : IAudioPcmSource
{
    private const int MaxBufferedBytes = PcmAudioMixer.TargetSampleRate * PcmAudioMixer.BytesPerFrame; // 1.0s cap (192 KB)

    private readonly object _queueGate = new();
    private readonly Queue<byte> _pcmQueue = new(MaxBufferedBytes / 2);
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _readerTask;
    private volatile bool _active;
    private bool _disposed;

    public AudioSourceKind SourceKind { get; }
    public int SampleRate => PcmAudioMixer.TargetSampleRate;
    public int Channels => PcmAudioMixer.TargetChannels;
    public bool IsActive => _active && !_disposed;
    public string DeviceLabel { get; private set; }

    public WasapiLiveAudioSource(AudioSourceKind sourceKind)
    {
        SourceKind = sourceKind;
        DeviceLabel = sourceKind == AudioSourceKind.SystemLoopback ? "WASAPI System Loopback" : "WASAPI Microphone";
        var ct = _cts.Token;
        _readerTask = Task.Run(() => CaptureWorker(ct), CancellationToken.None);
    }

    public byte[] ReadPcm16Frames(int frameCount)
    {
        if (frameCount <= 0) return [];
        int needBytes = frameCount * PcmAudioMixer.BytesPerFrame;
        byte[] result = new byte[needBytes];
        lock (_queueGate)
        {
            int take = Math.Min(needBytes, _pcmQueue.Count);
            for (int i = 0; i < take; i++)
                result[i] = _pcmQueue.Dequeue();
            // Remaining bytes stay 0 (digital silence) when WASAPI is silent — keeps A/V clock exact.
        }
        return result;
    }

    public void FlushPending()
    {
        lock (_queueGate)
            _pcmQueue.Clear();
    }

    private void EnqueuePcmBytes(byte[] data)
    {
        if (data.Length == 0) return;
        lock (_queueGate)
        {
            while (_pcmQueue.Count + data.Length > MaxBufferedBytes && _pcmQueue.Count > 0)
            {
                int drop = Math.Min(_pcmQueue.Count, Math.Max(PcmAudioMixer.BytesPerFrame, data.Length));
                for (int i = 0; i < drop; i++) _pcmQueue.Dequeue();
            }
            for (int i = 0; i < data.Length; i++)
                _pcmQueue.Enqueue(data[i]);
        }
    }

    private void CaptureWorker(CancellationToken ct)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IWasapiAudioClient? client = null;
        IWasapiCaptureClient? capture = null;
        IntPtr formatPtr = IntPtr.Zero;

        try
        {
            enumerator = CoreAudioGuids.CreateDeviceEnumerator();
            if (enumerator is null) return;

            EDataFlow flow = SourceKind == AudioSourceKind.SystemLoopback ? EDataFlow.eRender : EDataFlow.eCapture;
            ERole role = SourceKind == AudioSourceKind.SystemLoopback ? ERole.eMultimedia : ERole.eCommunications;
            int hr = enumerator.GetDefaultAudioEndpoint(flow, role, out device);
            if ((hr != 0 || device is null) && SourceKind == AudioSourceKind.Microphone)
                hr = enumerator.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eConsole, out device);
            if (hr != 0 || device is null) return;

            string friendly = CoreAudioGuids.GetDeviceFriendlyName(device);
            if (!string.IsNullOrWhiteSpace(friendly)) DeviceLabel = friendly;

            Guid clientIid = CoreAudioGuids.IidIAudioClient;
            if (device.Activate(ref clientIid, CoreAudioGuids.CLSCTX_ALL, IntPtr.Zero, out object clientObj) != 0 || clientObj is not IWasapiAudioClient ac)
                return;
            client = ac;

            if (client.GetMixFormat(out formatPtr) != 0 || formatPtr == IntPtr.Zero)
                return;
            var fmt = Marshal.PtrToStructure<WAVEFORMATEX>(formatPtr);

            uint flags = SourceKind == AudioSourceKind.SystemLoopback ? CoreAudioGuids.AUDCLNT_STREAMFLAGS_LOOPBACK : 0u;
            if (client.Initialize(CoreAudioGuids.AUDCLNT_SHAREMODE_SHARED, flags, 1_000_000, 0, formatPtr, IntPtr.Zero) != 0)
                return;

            Guid capIid = CoreAudioGuids.IidIAudioCaptureClient;
            if (client.GetService(ref capIid, out object capObj) != 0 || capObj is not IWasapiCaptureClient cap)
                return;
            capture = cap;

            if (client.Start() != 0) return;
            _active = true;

            float[] scratchF = new float[4096];
            short[] scratch16 = new short[4096];
            int srcChannels = Math.Max(1, (int)fmt.nChannels);
            int srcRate = Math.Max(8000, (int)fmt.nSamplesPerSec);

            while (!ct.IsCancellationRequested)
            {
                int pktHr = capture.GetNextPacketSize(out uint packetFrames);
                if (pktHr == CoreAudioGuids.AUDCLNT_E_DEVICE_INVALIDATED) break;

                while (pktHr == 0 && packetFrames > 0 && !ct.IsCancellationRequested)
                {
                    int bufHr = capture.GetBuffer(out IntPtr dataPtr, out uint numFrames, out uint bufFlags, out _, out _);
                    if (bufHr != 0) { pktHr = bufHr; break; }
                    try
                    {
                        bool silent = (bufFlags & CoreAudioGuids.AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                        int totalSamples = (int)numFrames * srcChannels;
                        if (silent || dataPtr == IntPtr.Zero || totalSamples <= 0)
                        {
                            int outFrames = Math.Max(1, (int)Math.Round(numFrames * (double)PcmAudioMixer.TargetSampleRate / srcRate));
                            EnqueuePcmBytes(new byte[outFrames * PcmAudioMixer.BytesPerFrame]);
                        }
                        else if (fmt.wBitsPerSample == 32 && (fmt.wFormatTag == 3 || fmt.wFormatTag == 0xFFFE))
                        {
                            if (scratchF.Length < totalSamples) scratchF = new float[totalSamples];
                            Marshal.Copy(dataPtr, scratchF, 0, totalSamples);
                            EnqueuePcmBytes(PcmAudioMixer.ConvertFloatToStereo48kPcm16(scratchF.AsSpan(0, totalSamples), srcChannels, srcRate));
                        }
                        else if (fmt.wBitsPerSample == 16)
                        {
                            if (scratch16.Length < totalSamples) scratch16 = new short[totalSamples];
                            if (scratchF.Length < totalSamples) scratchF = new float[totalSamples];
                            Marshal.Copy(dataPtr, scratch16, 0, totalSamples);
                            for (int i = 0; i < totalSamples; i++) scratchF[i] = scratch16[i] / 32768f;
                            EnqueuePcmBytes(PcmAudioMixer.ConvertFloatToStereo48kPcm16(scratchF.AsSpan(0, totalSamples), srcChannels, srcRate));
                        }
                    }
                    finally
                    {
                        capture.ReleaseBuffer(numFrames);
                    }
                    pktHr = capture.GetNextPacketSize(out packetFrames);
                }

                try { Task.Delay(10, ct).Wait(ct); }
                catch (OperationCanceledException) { break; }
            }

            try { client.Stop(); } catch { }
        }
        catch { }
        finally
        {
            _active = false;
            if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
            if (capture is not null) Marshal.ReleaseComObject(capture);
            if (client is not null) Marshal.ReleaseComObject(client);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _cts.Cancel(); } catch { }
        try { _readerTask.Wait(600); } catch { }
        _cts.Dispose();
        FlushPending();
    }
}
