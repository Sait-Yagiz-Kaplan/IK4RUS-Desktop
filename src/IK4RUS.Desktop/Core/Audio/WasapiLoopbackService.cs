using System.Runtime.InteropServices;

namespace IK4RUS.Desktop.Core.Audio;

/// <summary>
/// Real Windows WASAPI render loopback capture service (system-wide output, NOT isolated per-song).
/// V0.2.5 improvements:
/// - Tracks live Windows default render device switches via IMMNotificationClient even when the old device remains connected
///   (HDMI -> Headphones -> Bluetooth / Echo Dot Max -> USB, sample rate changes, multi-channel configs).
/// - Cleanly stops & releases old COM audio client, flushes FFT/PCM buffers (zero stale audio bleed), detects new mix format,
///   and automatically restarts visualizer capture on the new default render endpoint.
/// - Non-blocking Stop(): NEVER blocks the WPF UI thread (eliminates up to 800ms frame stall on state transitions).
/// - Uses ONLY EDataFlow.eRender + AUDCLNT_STREAMFLAGS_LOOPBACK (never opens microphone/capture devices).
/// - Zero audio recording to disk or network; ephemeral in-memory FFT analysis with reusable scratch buffers.
/// </summary>
public sealed class WasapiLoopbackService : IDisposable
{
    private readonly AudioSpectrumAnalyzer _analyzer = new();
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _workerLifecycleGate = new(1, 1);

    private CancellationTokenSource? _cts;
    private Task? _captureTask;
    private ManualResetEventSlim? _rebindEvent;
    private long _sessionGeneration;
    private bool _running;
    private bool _disposed;

    private int _targetFps = 30;
    private int _compactBands = 8;
    private int _expandedBands = 20;
    private volatile bool _rebindRequested;
    private string _activeDeviceId = string.Empty;

    public bool IsCapturing => _running;
    public bool IsDeviceConnected { get; private set; }
    public string ActiveEndpointId => _activeDeviceId;
    public string ActiveEndpointName { get; private set; } = string.Empty;
    public int SampleRate { get; private set; }
    public int Channels { get; private set; }
    public int BitsPerSample { get; private set; }
    public int DeviceRebindCount { get; private set; }
    public long TotalPacketsCaptured { get; private set; }
    public string LastDiagnostic { get; private set; } = "Stopped";

    public event Action<SpectrumFrame>? FrameReady;
    public event Action<string, string, int, int>? DeviceRebound;

    public int ConfiguredFftSize => _analyzer.ActiveFftSize;
    public float ConfiguredSensitivity => _analyzer.Sensitivity;
    public float ConfiguredBassBoost => _analyzer.BassBoost;

    public void Configure(int targetFps, int compactBands, int expandedBands)
    {
        lock (_stateLock)
        {
            _targetFps = Math.Clamp(targetFps, 15, 60);
            _compactBands = Math.Clamp(compactBands, 6, 10);
            _expandedBands = Math.Clamp(expandedBands, 12, 24);
            _analyzer.Configure(SampleRate > 0 ? SampleRate : 48000, _compactBands, _expandedBands);
        }
    }

    public void ConfigureAnalyzerDsp(int fftSize, float sensitivity, float bassBoost, float? peakHoldDecay = null)
    {
        lock (_stateLock)
        {
            int normalizedFft = fftSize <= 512 ? 512 : fftSize >= 2048 ? 2048 : 1024;
            if (_analyzer.ActiveFftSize != normalizedFft)
                _analyzer.ConfigureFftSize(normalizedFft);
            _analyzer.Sensitivity = Math.Clamp(sensitivity, 0.25f, 3.0f);
            _analyzer.BassBoost = Math.Clamp(bassBoost, 0.5f, 2.5f);
            if (peakHoldDecay.HasValue)
                _analyzer.PeakHoldDecay = Math.Clamp(peakHoldDecay.Value, 0.005f, 0.25f);
        }
    }

    public void Start()
    {
        lock (_stateLock)
        {
            if (_disposed || _running) return;
            _running = true;
            long gen = Interlocked.Increment(ref _sessionGeneration);
            var cts = new CancellationTokenSource();
            var rebind = new ManualResetEventSlim(false);
            _cts = cts;
            _rebindEvent = rebind;
            _rebindRequested = false;

            var ct = cts.Token;
            _captureTask = Task.Run(() => CaptureLoopWithGate(gen, ct, rebind), CancellationToken.None);
        }
    }

    /// <summary>
    /// Non-blocking Stop: immediately cancels capture, bumps generation so no stale frames emit,
    /// wakes the background worker instantly, and lets COM cleanup complete off the UI thread.
    /// </summary>
    public void Stop()
    {
        CancellationTokenSource? cts;
        ManualResetEventSlim? rebind;
        lock (_stateLock)
        {
            if (!_running) return;
            _running = false;
            Interlocked.Increment(ref _sessionGeneration);
            cts = _cts;
            rebind = _rebindEvent;
            _cts = null;
            _rebindEvent = null;
        }

        try { cts?.Cancel(); } catch { }
        try { rebind?.Set(); } catch { }
        IsDeviceConnected = false;
        LastDiagnostic = "Stopping (non-blocking release)";
    }

    /// <summary>
    /// Requests an immediate device rebind (also invoked automatically by IMMNotificationClient).
    /// </summary>
    public void NotifyExternalDeviceChanged(string reason = "External notification")
    {
        _rebindRequested = true;
        LastDiagnostic = $"Rebind requested ({reason})";
        try { _rebindEvent?.Set(); } catch { }
    }

    /// <summary>
    /// Runs a strictly read-only short real WASAPI loopback probe without modifying system volume or default device.
    /// </summary>
    public static (bool LoopbackAvailable, string EndpointName, int SampleRate, int Channels, int PacketsRead, float PeakRms, string Diagnostic) ProbeReadOnly(int durationMs = 250)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IWasapiAudioClient? client = null;
        IWasapiCaptureClient? capture = null;
        IntPtr formatPtr = IntPtr.Zero;

        try
        {
            enumerator = CoreAudioGuids.CreateDeviceEnumerator();
            if (enumerator is null)
                return (false, string.Empty, 0, 0, 0, 0f, "IMMDeviceEnumerator unavailable");

            int hr = enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out device);
            if (hr != 0 || device is null)
                return (false, string.Empty, 0, 0, 0, 0f, $"No default render endpoint (HR=0x{hr:X8})");

            string endpointName = CoreAudioGuids.GetDeviceFriendlyName(device);
            Guid clientIid = CoreAudioGuids.IidIAudioClient;
            hr = device.Activate(ref clientIid, CoreAudioGuids.CLSCTX_ALL, IntPtr.Zero, out object clientObj);
            if (hr != 0 || clientObj is not IWasapiAudioClient audioClient)
                return (false, endpointName, 0, 0, 0, 0f, $"IAudioClient activation failed (HR=0x{hr:X8})");

            client = audioClient;
            hr = client.GetMixFormat(out formatPtr);
            if (hr != 0 || formatPtr == IntPtr.Zero)
                return (false, endpointName, 0, 0, 0, 0f, $"GetMixFormat failed (HR=0x{hr:X8})");

            var fmt = Marshal.PtrToStructure<WAVEFORMATEX>(formatPtr);
            hr = client.Initialize(
                CoreAudioGuids.AUDCLNT_SHAREMODE_SHARED,
                CoreAudioGuids.AUDCLNT_STREAMFLAGS_LOOPBACK,
                hnsBufferDuration: 1_000_000,
                hnsPeriodicity: 0,
                pFormat: formatPtr,
                audioSessionGuid: IntPtr.Zero);
            if (hr != 0)
                return (false, endpointName, (int)fmt.nSamplesPerSec, fmt.nChannels, 0, 0f, $"Loopback Initialize failed (HR=0x{hr:X8})");

            Guid capIid = CoreAudioGuids.IidIAudioCaptureClient;
            hr = client.GetService(ref capIid, out object capObj);
            if (hr != 0 || capObj is not IWasapiCaptureClient capClient)
                return (false, endpointName, (int)fmt.nSamplesPerSec, fmt.nChannels, 0, 0f, $"IAudioCaptureClient failed (HR=0x{hr:X8})");

            capture = capClient;
            hr = client.Start();
            if (hr != 0)
                return (false, endpointName, (int)fmt.nSamplesPerSec, fmt.nChannels, 0, 0f, $"IAudioClient.Start failed (HR=0x{hr:X8})");

            var analyzer = new AudioSpectrumAnalyzer();
            analyzer.Configure((int)fmt.nSamplesPerSec, 8, 20);
            float[] scratchF = new float[4096];
            short[] scratch16 = new short[4096];
            byte[] scratch24 = new byte[12288];
            int packets = 0;
            float maxRms = 0f;

            long endTick = Environment.TickCount64 + Math.Clamp(durationMs, 80, 2000);
            while (Environment.TickCount64 < endTick)
            {
                while (capture.GetNextPacketSize(out uint packetFrames) == 0 && packetFrames > 0)
                {
                    if (capture.GetBuffer(out IntPtr dataPtr, out uint numFrames, out uint flags, out _, out _) != 0)
                        break;

                    try
                    {
                        packets++;
                        bool isSilent = (flags & CoreAudioGuids.AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                        if (!isSilent && numFrames > 0 && dataPtr != IntPtr.Zero)
                        {
                            FeedBufferToAnalyzer(analyzer, dataPtr, (int)numFrames, fmt, ref scratchF, ref scratch16, ref scratch24);
                            var frame = analyzer.Analyze();
                            if (frame.RmsLevel > maxRms) maxRms = frame.RmsLevel;
                        }
                    }
                    finally
                    {
                        capture.ReleaseBuffer(numFrames);
                    }
                }
                Thread.Sleep(15);
            }

            client.Stop();
            return (true, endpointName, (int)fmt.nSamplesPerSec, fmt.nChannels, packets, maxRms,
                $"WASAPI loopback active on '{endpointName}' ({fmt.nSamplesPerSec}Hz/{fmt.nChannels}ch/{fmt.wBitsPerSample}bit), packets={packets}, peakRms={maxRms:F4}");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, 0, 0, 0, 0f, $"WASAPI probe exception: {ex.Message}");
        }
        finally
        {
            if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
            if (capture is not null) Marshal.ReleaseComObject(capture);
            if (client is not null) Marshal.ReleaseComObject(client);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    private void CaptureLoopWithGate(long myGen, CancellationToken ct, ManualResetEventSlim rebindEvent)
    {
        // Serialize COM audio client lifecycles so rapid Stop()->Start() never opens two overlapping clients
        _workerLifecycleGate.Wait();
        try
        {
            if (!ct.IsCancellationRequested && Volatile.Read(ref _sessionGeneration) == myGen)
            {
                CaptureLoop(myGen, ct, rebindEvent);
            }
        }
        finally
        {
            _analyzer.Reset();
            _activeDeviceId = string.Empty;
            IsDeviceConnected = false;
            try { rebindEvent.Dispose(); } catch { }
            _workerLifecycleGate.Release();
        }
    }

    private void CaptureLoop(long myGen, CancellationToken ct, ManualResetEventSlim rebindEvent)
    {
        float[] scratchF = new float[4096];
        short[] scratch16 = new short[4096];
        byte[] scratch24 = new byte[12288];

        IMMDeviceEnumerator? enumerator = null;
        LoopbackDeviceNotifySink? notifySink = null;

        try
        {
            enumerator = CoreAudioGuids.CreateDeviceEnumerator();
            if (enumerator is not null)
            {
                notifySink = new LoopbackDeviceNotifySink(this, rebindEvent);
                enumerator.RegisterEndpointNotificationCallback(notifySink);
            }

            bool hasBoundOnce = false;

            while (!ct.IsCancellationRequested && Volatile.Read(ref _sessionGeneration) == myGen)
            {
                _rebindRequested = false;
                rebindEvent.Reset();

                IMMDevice? device = null;
                IWasapiAudioClient? client = null;
                IWasapiCaptureClient? capture = null;
                IntPtr formatPtr = IntPtr.Zero;

                try
                {
                    if (enumerator is null)
                    {
                        enumerator = CoreAudioGuids.CreateDeviceEnumerator();
                        if (enumerator is not null && notifySink is null)
                        {
                            notifySink = new LoopbackDeviceNotifySink(this, rebindEvent);
                            enumerator.RegisterEndpointNotificationCallback(notifySink);
                        }
                    }

                    if (enumerator is null || enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out device) != 0 || device is null)
                    {
                        IsDeviceConnected = false;
                        _activeDeviceId = string.Empty;
                        _analyzer.Reset();
                        EmitResetSilentFrameIfActive(myGen);
                        LastDiagnostic = "No default audio output device";
                        WaitCancelableOrRebind(900, ct, rebindEvent);
                        continue;
                    }

                    device.GetId(out string devId);
                    _activeDeviceId = devId ?? string.Empty;
                    ActiveEndpointName = CoreAudioGuids.GetDeviceFriendlyName(device);

                    Guid clientIid = CoreAudioGuids.IidIAudioClient;
                    if (device.Activate(ref clientIid, CoreAudioGuids.CLSCTX_ALL, IntPtr.Zero, out object clientObj) != 0 || clientObj is not IWasapiAudioClient audioClient)
                    {
                        WaitCancelableOrRebind(800, ct, rebindEvent);
                        continue;
                    }
                    client = audioClient;

                    if (client.GetMixFormat(out formatPtr) != 0 || formatPtr == IntPtr.Zero)
                    {
                        WaitCancelableOrRebind(800, ct, rebindEvent);
                        continue;
                    }

                    var fmt = Marshal.PtrToStructure<WAVEFORMATEX>(formatPtr);
                    SampleRate = (int)fmt.nSamplesPerSec;
                    Channels = fmt.nChannels;
                    BitsPerSample = fmt.wBitsPerSample;

                    // Strictly flush old PCM & FFT state before starting on new/changed endpoint
                    _analyzer.Reset();
                    _analyzer.Configure(SampleRate, Volatile.Read(ref _compactBands), Volatile.Read(ref _expandedBands));

                    int hr = client.Initialize(
                        CoreAudioGuids.AUDCLNT_SHAREMODE_SHARED,
                        CoreAudioGuids.AUDCLNT_STREAMFLAGS_LOOPBACK,
                        hnsBufferDuration: 1_000_000,
                        hnsPeriodicity: 0,
                        pFormat: formatPtr,
                        audioSessionGuid: IntPtr.Zero);

                    if (hr != 0)
                    {
                        IsDeviceConnected = false;
                        LastDiagnostic = $"Loopback init HR=0x{hr:X8} on '{ActiveEndpointName}'";
                        WaitCancelableOrRebind(1000, ct, rebindEvent);
                        continue;
                    }

                    Guid capIid = CoreAudioGuids.IidIAudioCaptureClient;
                    if (client.GetService(ref capIid, out object capObj) != 0 || capObj is not IWasapiCaptureClient capClient)
                    {
                        WaitCancelableOrRebind(800, ct, rebindEvent);
                        continue;
                    }
                    capture = capClient;

                    if (client.Start() != 0)
                    {
                        WaitCancelableOrRebind(800, ct, rebindEvent);
                        continue;
                    }

                    IsDeviceConnected = true;
                    LastDiagnostic = $"Active ({ActiveEndpointName} · {SampleRate}Hz/{Channels}ch)";

                    if (hasBoundOnce)
                    {
                        DeviceRebindCount++;
                        DeviceRebound?.Invoke(_activeDeviceId, ActiveEndpointName, SampleRate, Channels);
                    }
                    hasBoundOnce = true;

                    long lastEmitTick = 0;
                    int consecutiveEmpty = 0;

                    while (!ct.IsCancellationRequested &&
                           Volatile.Read(ref _sessionGeneration) == myGen &&
                           !_rebindRequested)
                    {
                        int packetHr = capture.GetNextPacketSize(out uint packetFrames);
                        if (packetHr == CoreAudioGuids.AUDCLNT_E_DEVICE_INVALIDATED)
                        {
                            LastDiagnostic = "Device invalidated — rebinding to new default";
                            break;
                        }

                        bool receivedAudio = false;
                        while (packetHr == 0 && packetFrames > 0 && !_rebindRequested)
                        {
                            int bufHr = capture.GetBuffer(out IntPtr dataPtr, out uint numFrames, out uint flags, out _, out _);
                            if (bufHr == CoreAudioGuids.AUDCLNT_E_DEVICE_INVALIDATED)
                            {
                                packetHr = bufHr;
                                break;
                            }
                            if (bufHr != 0) break;

                            try
                            {
                                TotalPacketsCaptured++;
                                bool isSilent = (flags & CoreAudioGuids.AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                                if (!isSilent && numFrames > 0 && dataPtr != IntPtr.Zero)
                                {
                                    FeedBufferToAnalyzer(_analyzer, dataPtr, (int)numFrames, fmt, ref scratchF, ref scratch16, ref scratch24);
                                    receivedAudio = true;
                                }
                                else if (numFrames > 0)
                                {
                                    int zeros = (int)Math.Min(numFrames, SilenceBlock.Length);
                                    _analyzer.PushMonoSamples(SilenceBlock.AsSpan(0, zeros));
                                }
                            }
                            finally
                            {
                                capture.ReleaseBuffer(numFrames);
                            }

                            packetHr = capture.GetNextPacketSize(out packetFrames);
                        }

                        if (packetHr == CoreAudioGuids.AUDCLNT_E_DEVICE_INVALIDATED || _rebindRequested)
                            break;

                        if (receivedAudio)
                        {
                            consecutiveEmpty = 0;
                        }
                        else
                        {
                            consecutiveEmpty++;
                            if (consecutiveEmpty >= 4)
                            {
                                _analyzer.PushMonoSamples(SilenceBlock);
                            }
                        }

                        int fps = Volatile.Read(ref _targetFps);
                        int intervalMs = consecutiveEmpty > 20 ? 120 : Math.Max(15, 1000 / Math.Max(15, fps));
                        long nowTick = Environment.TickCount64;
                        if (nowTick - lastEmitTick >= intervalMs && Volatile.Read(ref _sessionGeneration) == myGen)
                        {
                            lastEmitTick = nowTick;
                            var frame = _analyzer.Analyze();
                            FrameReady?.Invoke(frame);
                        }

                        WaitCancelableOrRebind(Math.Min(intervalMs, 20), ct, rebindEvent);
                    }

                    // Clean shutdown of previous audio client & flush stale buffers before rebinding
                    try { client.Stop(); } catch { }
                    _analyzer.Reset();
                    if (_rebindRequested)
                    {
                        EmitResetSilentFrameIfActive(myGen);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    IsDeviceConnected = false;
                    _analyzer.Reset();
                    LastDiagnostic = $"Reconnecting ({ex.Message})";
                    WaitCancelableOrRebind(800, ct, rebindEvent);
                }
                finally
                {
                    if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
                    if (capture is not null) Marshal.ReleaseComObject(capture);
                    if (client is not null) Marshal.ReleaseComObject(client);
                    if (device is not null) Marshal.ReleaseComObject(device);
                }
            }
        }
        finally
        {
            if (enumerator is not null)
            {
                if (notifySink is not null)
                {
                    try { enumerator.UnregisterEndpointNotificationCallback(notifySink); } catch { }
                }
                Marshal.ReleaseComObject(enumerator);
            }
        }
    }

    private void EmitResetSilentFrameIfActive(long myGen)
    {
        if (Volatile.Read(ref _sessionGeneration) != myGen) return;
        var silentFrame = _analyzer.Analyze();
        FrameReady?.Invoke(silentFrame);
    }

    private static readonly float[] SilenceBlock = new float[256];

    private static void FeedBufferToAnalyzer(
        AudioSpectrumAnalyzer analyzer,
        IntPtr dataPtr,
        int frames,
        WAVEFORMATEX fmt,
        ref float[] scratchF,
        ref short[] scratch16,
        ref byte[] scratch24)
    {
        int channels = Math.Max(1, (int)fmt.nChannels);
        int totalSamples = frames * channels;
        if (totalSamples <= 0) return;

        // Shared-mode WASAPI mix format on Windows 10/11 is 32-bit IEEE float (tag=3 or WAVE_FORMAT_EXTENSIBLE=0xFFFE with 32 bits)
        if (fmt.wBitsPerSample == 32 && (fmt.wFormatTag == 3 || fmt.wFormatTag == 0xFFFE))
        {
            if (scratchF.Length < totalSamples) scratchF = new float[totalSamples];
            Marshal.Copy(dataPtr, scratchF, 0, totalSamples);
            analyzer.PushInterleavedFloatSamples(scratchF.AsSpan(0, totalSamples), channels);
        }
        else if (fmt.wBitsPerSample == 16)
        {
            if (scratch16.Length < totalSamples) scratch16 = new short[totalSamples];
            Marshal.Copy(dataPtr, scratch16, 0, totalSamples);
            if (scratchF.Length < totalSamples) scratchF = new float[totalSamples];
            for (int i = 0; i < totalSamples; i++)
                scratchF[i] = scratch16[i] / 32768.0f;
            analyzer.PushInterleavedFloatSamples(scratchF.AsSpan(0, totalSamples), channels);
        }
        else if (fmt.wBitsPerSample == 24)
        {
            int totalBytes = totalSamples * 3;
            if (scratch24.Length < totalBytes) scratch24 = new byte[totalBytes];
            Marshal.Copy(dataPtr, scratch24, 0, totalBytes);
            if (scratchF.Length < totalSamples) scratchF = new float[totalSamples];
            for (int i = 0; i < totalSamples; i++)
            {
                int bIdx = i * 3;
                int sample24 = scratch24[bIdx] | (scratch24[bIdx + 1] << 8) | ((sbyte)scratch24[bIdx + 2] << 16);
                scratchF[i] = sample24 / 8388608.0f;
            }
            analyzer.PushInterleavedFloatSamples(scratchF.AsSpan(0, totalSamples), channels);
        }
    }

    private static void WaitCancelableOrRebind(int ms, CancellationToken ct, ManualResetEventSlim rebindEvent)
    {
        if (ms <= 0 || ct.IsCancellationRequested) return;
        try
        {
            WaitHandle.WaitAny([ct.WaitHandle, rebindEvent.WaitHandle], ms);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Task? pending;
        lock (_stateLock)
        {
            pending = _captureTask;
        }
        Stop();
        try { pending?.Wait(350); } catch { }
        _workerLifecycleGate.Dispose();
    }

    private sealed class LoopbackDeviceNotifySink(WasapiLoopbackService owner, ManualResetEventSlim rebindEvent) : IMMNotificationClient
    {
        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string defaultDeviceId)
        {
            if (flow == EDataFlow.eRender && (role == ERole.eMultimedia || role == ERole.eConsole))
            {
                if (!string.Equals(owner._activeDeviceId, defaultDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    owner._rebindRequested = true;
                    owner.LastDiagnostic = "Default render device switched — rebinding";
                    try { rebindEvent.Set(); } catch { }
                }
            }
            return 0;
        }

        public int OnDeviceStateChanged(string deviceId, uint newState)
        {
            // Trigger immediate rebind if active device disconnected/disabled or a new device became active
            if (string.Equals(owner._activeDeviceId, deviceId, StringComparison.OrdinalIgnoreCase) &&
                newState != CoreAudioGuids.DEVICE_STATE_ACTIVE)
            {
                owner._rebindRequested = true;
                owner.LastDiagnostic = "Active output device disconnected — rebinding";
                try { rebindEvent.Set(); } catch { }
            }
            else if (!owner.IsDeviceConnected && newState == CoreAudioGuids.DEVICE_STATE_ACTIVE)
            {
                owner._rebindRequested = true;
                try { rebindEvent.Set(); } catch { }
            }
            return 0;
        }

        public int OnDeviceRemoved(string deviceId)
        {
            if (string.Equals(owner._activeDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                owner._rebindRequested = true;
                owner.LastDiagnostic = "Active output device removed — rebinding";
                try { rebindEvent.Set(); } catch { }
            }
            return 0;
        }

        public int OnDeviceAdded(string pwstrDeviceId)
        {
            if (!owner.IsDeviceConnected)
            {
                owner._rebindRequested = true;
                try { rebindEvent.Set(); } catch { }
            }
            return 0;
        }

        public int OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) => 0;
    }
}
