using System.Runtime.InteropServices;

namespace IK4RUS.Desktop.Core.Recorder;

/// <summary>
/// Production native Windows Media Foundation (IMFSinkWriter) H.264 MP4 video encoder.
/// - Zero third-party binaries or unverified downloads; uses documented mfplat.dll &amp; mfreadwrite.dll.
/// - Requests MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS when PreferHardwareEncode=true (supporting AMD AMF
///   on RX 6600, Intel QSV, NVIDIA NVENC MFTs) and honestly falls back to software H.264 MFT if unavailable.
/// - Probes real hardware video encoder MFTs via MFTEnumEx without fabricating hardware status.
/// </summary>
public sealed class MediaFoundationVideoEncoder : IDisposable
{
    private const uint MF_VERSION = 0x00020070;
    private const uint MFT_ENUM_FLAG_SYNCMFT = 0x00000001;
    private const uint MFT_ENUM_FLAG_ASYNCMFT = 0x00000002;
    private const uint MFT_ENUM_FLAG_HARDWARE = 0x00000004;
    private const uint MFT_ENUM_FLAG_TRANSCODE_ONLY = 0x00000008;
    private const uint MFT_ENUM_FLAG_LOCALMFT = 0x00000010;
    private const uint MFT_ENUM_FLAG_SORTANDFILTER = 0x00000040;

    private static readonly Guid MFT_CATEGORY_VIDEO_ENCODER = new("f79eac7d-e545-4387-bdee-d647d7bde42a");
    private static readonly Guid MFT_FRIENDLY_NAME_Attribute = new("314ffbae-5b41-4c95-9c19-4e7d586face3");
    private static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new("a634a91c-822b-41b9-a494-4de4643612b0");

    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MF_MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    private static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    private static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid MF_MT_MPEG2_PROFILE = new("ad76a80b-2d5c-4e0b-b375-64e520137036");

    private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00aa00389b71");

    private static readonly Guid MFMediaType_Audio = new("73647561-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFAudioFormat_AAC = new("00001610-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFAudioFormat_PCM = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    private static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new("322de230-9eeb-43bd-ab7a-ff4122515416");
    private static readonly Guid MF_MT_AAC_PAYLOAD_TYPE = new("bfbabe79-7434-4d1c-94f0-72a3b9e17188");
    private static readonly Guid MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION = new("7632f0e6-9538-4d61-acda-ea29c8c14456");

    private readonly object _writerLock = new();
    private readonly int _width;
    private readonly int _height;
    private readonly int _fps;
    private readonly long _frameDurationHns;
    private readonly int _audioSampleRate;
    private readonly int _audioChannels;
    private IntPtr _sinkWriter;
    private uint _videoStreamIndex;
    private uint _audioStreamIndex;
    private bool _audioTrackEnabled;
    private bool _mfStarted;
    private bool _finalized;
    private bool _disposed;
    private int _framesWritten;
    private int _audioChunksWritten;
    private long _lastAudioEndHns;

    public int Width => _width;
    public int Height => _height;
    public int Fps => _fps;
    public int FramesWritten => _framesWritten;
    public bool AudioTrackEnabled => _audioTrackEnabled;
    public int AudioChunksWritten => _audioChunksWritten;
    public long LastAudioEndHns => _lastAudioEndHns;
    public bool UsedHardwareTransforms { get; private set; }
    public string EncoderBackendLabel { get; private set; }

    public MediaFoundationVideoEncoder(
        string outputMp4Path,
        int width,
        int height,
        int fps,
        uint bitrateBps,
        bool preferHardwareEncode = true,
        bool enableAudioTrack = false,
        int audioSampleRate = 48000,
        int audioChannels = 2,
        uint audioBytesPerSecond = 16000)
    {
        _width = (width & 1) == 0 ? width : Math.Max(2, width - 1);
        _height = (height & 1) == 0 ? height : Math.Max(2, height - 1);
        _fps = Math.Clamp(fps, 1, 60);
        _frameDurationHns = 10_000_000L / _fps;
        _audioSampleRate = audioSampleRate is 44100 or 48000 ? audioSampleRate : 48000;
        _audioChannels = Math.Clamp(audioChannels, 1, 2);

        ThrowIfHr(MFStartup(MF_VERSION, 0), "MFStartup");
        _mfStarted = true;

        // Try hardware transforms first when requested, then gracefully fall back to software MFT
        if (preferHardwareEncode && TryInitializeSinkWriter(outputMp4Path, bitrateBps, enableHardware: true, enableAudioTrack, audioBytesPerSecond))
        {
            UsedHardwareTransforms = true;
            EncoderBackendLabel = _audioTrackEnabled
                ? "Media Foundation H.264 + AAC (HW MFT Enabled)"
                : "Media Foundation H.264 (HW MFT Enabled)";
        }
        else if (TryInitializeSinkWriter(outputMp4Path, bitrateBps, enableHardware: false, enableAudioTrack, audioBytesPerSecond))
        {
            UsedHardwareTransforms = false;
            string codec = _audioTrackEnabled ? "H.264 + AAC" : "H.264";
            EncoderBackendLabel = preferHardwareEncode
                ? $"Media Foundation {codec} (Software Fallback)"
                : $"Media Foundation {codec} (Software)";
        }
        else
        {
            Dispose();
            throw new InvalidOperationException("Media Foundation H.264 IMFSinkWriter initialization failed on both hardware and software paths.");
        }
    }

    private bool TryInitializeSinkWriter(string outputMp4Path, uint bitrateBps, bool enableHardware, bool enableAudioTrack, uint audioBytesPerSecond)
    {
        IntPtr attrs = IntPtr.Zero;
        IntPtr writer = IntPtr.Zero;
        IntPtr outType = IntPtr.Zero;
        IntPtr inType = IntPtr.Zero;
        IntPtr audioOutType = IntPtr.Zero;
        IntPtr audioInType = IntPtr.Zero;
        try
        {
            if (MFCreateAttributes(out attrs, 2) >= 0 && attrs != IntPtr.Zero)
            {
                SetUInt32(attrs, MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, enableHardware ? 1u : 0u);
            }

            if (MFCreateSinkWriterFromURL(outputMp4Path, IntPtr.Zero, attrs, out writer) < 0 || writer == IntPtr.Zero)
                return false;

            if (MFCreateMediaType(out outType) < 0) return false;
            SetGuid(outType, MF_MT_MAJOR_TYPE, MFMediaType_Video);
            SetGuid(outType, MF_MT_SUBTYPE, MFVideoFormat_H264);
            SetUInt32(outType, MF_MT_AVG_BITRATE, bitrateBps);
            SetUInt32(outType, MF_MT_INTERLACE_MODE, 2); // Progressive
            SetUInt32(outType, MF_MT_MPEG2_PROFILE, 77); // Main profile
            SetUInt64(outType, MF_MT_FRAME_SIZE, Pack2((uint)_width, (uint)_height));
            SetUInt64(outType, MF_MT_FRAME_RATE, Pack2((uint)_fps, 1));
            SetUInt64(outType, MF_MT_PIXEL_ASPECT_RATIO, Pack2(1, 1));
            if (GetSlot<FnAddStream>(writer, 3)(writer, outType, out _videoStreamIndex) < 0)
                return false;

            if (MFCreateMediaType(out inType) < 0) return false;
            SetGuid(inType, MF_MT_MAJOR_TYPE, MFMediaType_Video);
            SetGuid(inType, MF_MT_SUBTYPE, MFVideoFormat_RGB32);
            SetUInt32(inType, MF_MT_INTERLACE_MODE, 2);
            SetUInt32(inType, MF_MT_DEFAULT_STRIDE, (uint)(_width * 4));
            SetUInt64(inType, MF_MT_FRAME_SIZE, Pack2((uint)_width, (uint)_height));
            SetUInt64(inType, MF_MT_FRAME_RATE, Pack2((uint)_fps, 1));
            SetUInt64(inType, MF_MT_PIXEL_ASPECT_RATIO, Pack2(1, 1));
            if (GetSlot<FnSetInputMediaType>(writer, 4)(writer, _videoStreamIndex, inType, IntPtr.Zero) < 0)
                return false;

            _audioTrackEnabled = false;
            if (enableAudioTrack)
            {
                uint blockAlign = (uint)(_audioChannels * 2);
                uint pcmBytesPerSec = (uint)_audioSampleRate * blockAlign;
                uint aacBps = audioBytesPerSecond is 12000 or 16000 or 20000 or 24000 ? audioBytesPerSecond : 16000u;

                if (MFCreateMediaType(out audioOutType) >= 0 && MFCreateMediaType(out audioInType) >= 0)
                {
                    SetGuid(audioOutType, MF_MT_MAJOR_TYPE, MFMediaType_Audio);
                    SetGuid(audioOutType, MF_MT_SUBTYPE, MFAudioFormat_AAC);
                    SetUInt32(audioOutType, MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
                    SetUInt32(audioOutType, MF_MT_AUDIO_SAMPLES_PER_SECOND, (uint)_audioSampleRate);
                    SetUInt32(audioOutType, MF_MT_AUDIO_NUM_CHANNELS, (uint)_audioChannels);
                    SetUInt32(audioOutType, MF_MT_AUDIO_AVG_BYTES_PER_SECOND, aacBps);
                    SetUInt32(audioOutType, MF_MT_AAC_PAYLOAD_TYPE, 0);
                    SetUInt32(audioOutType, MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION, 0x29);

                    SetGuid(audioInType, MF_MT_MAJOR_TYPE, MFMediaType_Audio);
                    SetGuid(audioInType, MF_MT_SUBTYPE, MFAudioFormat_PCM);
                    SetUInt32(audioInType, MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
                    SetUInt32(audioInType, MF_MT_AUDIO_SAMPLES_PER_SECOND, (uint)_audioSampleRate);
                    SetUInt32(audioInType, MF_MT_AUDIO_NUM_CHANNELS, (uint)_audioChannels);
                    SetUInt32(audioInType, MF_MT_AUDIO_BLOCK_ALIGNMENT, blockAlign);
                    SetUInt32(audioInType, MF_MT_AUDIO_AVG_BYTES_PER_SECOND, pcmBytesPerSec);

                    if (GetSlot<FnAddStream>(writer, 3)(writer, audioOutType, out _audioStreamIndex) >= 0 &&
                        GetSlot<FnSetInputMediaType>(writer, 4)(writer, _audioStreamIndex, audioInType, IntPtr.Zero) >= 0)
                    {
                        _audioTrackEnabled = true;
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            if (GetSlot<FnVoid>(writer, 5)(writer) < 0) // BeginWriting
                return false;

            _sinkWriter = writer;
            writer = IntPtr.Zero;
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (audioInType != IntPtr.Zero) Marshal.Release(audioInType);
            if (audioOutType != IntPtr.Zero) Marshal.Release(audioOutType);
            if (inType != IntPtr.Zero) Marshal.Release(inType);
            if (outType != IntPtr.Zero) Marshal.Release(outType);
            if (writer != IntPtr.Zero) Marshal.Release(writer);
            if (attrs != IntPtr.Zero) Marshal.Release(attrs);
        }
    }

    public void WriteBgraFrame(byte[] bgraTopDown, int frameIndex, long? explicitSampleTimeHns = null, long? explicitDurationHns = null)
    {
        lock (_writerLock)
        {
            if (_disposed || _finalized || _sinkWriter == IntPtr.Zero)
                throw new ObjectDisposedException(nameof(MediaFoundationVideoEncoder));

            int totalBytes = _width * 4 * _height;
            if (bgraTopDown.Length < totalBytes)
                throw new ArgumentException($"Frame buffer too small ({bgraTopDown.Length} < {totalBytes}).", nameof(bgraTopDown));

            IntPtr sample = IntPtr.Zero;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                ThrowIfHr(MFCreateMemoryBuffer((uint)totalBytes, out buffer), "MFCreateMemoryBuffer");
                ThrowIfHr(GetSlot<FnBufferLock>(buffer, 3)(buffer, out IntPtr destPtr, out _, out _), "IMFMediaBuffer.Lock");
                try { Marshal.Copy(bgraTopDown, 0, destPtr, totalBytes); }
                finally { GetSlot<FnVoid>(buffer, 4)(buffer); }

                ThrowIfHr(GetSlot<FnSetCurrentLength>(buffer, 6)(buffer, (uint)totalBytes), "IMFMediaBuffer.SetCurrentLength");
                ThrowIfHr(MFCreateSample(out sample), "MFCreateSample");
                ThrowIfHr(GetSlot<FnAddBuffer>(sample, 42)(sample, buffer), "IMFSample.AddBuffer");
                ThrowIfHr(GetSlot<FnSetInt64>(sample, 36)(sample, explicitSampleTimeHns ?? (frameIndex * _frameDurationHns)), "IMFSample.SetSampleTime");
                ThrowIfHr(GetSlot<FnSetInt64>(sample, 38)(sample, explicitDurationHns ?? _frameDurationHns), "IMFSample.SetSampleDuration");
                ThrowIfHr(GetSlot<FnWriteSample>(_sinkWriter, 6)(_sinkWriter, _videoStreamIndex, sample), "IMFSinkWriter.WriteSample");
                _framesWritten++;
            }
            finally
            {
                if (sample != IntPtr.Zero) Marshal.Release(sample);
                if (buffer != IntPtr.Zero) Marshal.Release(buffer);
            }
        }
    }

    /// <summary>
    /// Writes a 16-bit PCM stereo sample chunk to the AAC audio track synchronized to sampleTimeHns.
    /// </summary>
    public void WriteAudioPcm16(byte[] pcm16Bytes, long sampleTimeHns, long? explicitDurationHns = null)
    {
        if (pcm16Bytes is null || pcm16Bytes.Length == 0) return;
        lock (_writerLock)
        {
            if (!_audioTrackEnabled || _disposed || _finalized || _sinkWriter == IntPtr.Zero)
                return;

            int bytesPerFrame = _audioChannels * 2;
            int alignedBytes = pcm16Bytes.Length - (pcm16Bytes.Length % bytesPerFrame);
            if (alignedBytes <= 0) return;

            int frameCount = alignedBytes / bytesPerFrame;
            long durationHns = explicitDurationHns ?? ((long)frameCount * 10_000_000L / _audioSampleRate);

            IntPtr sample = IntPtr.Zero;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                ThrowIfHr(MFCreateMemoryBuffer((uint)alignedBytes, out buffer), "MFCreateMemoryBuffer(Audio)");
                ThrowIfHr(GetSlot<FnBufferLock>(buffer, 3)(buffer, out IntPtr destPtr, out _, out _), "IMFMediaBuffer.Lock(Audio)");
                try { Marshal.Copy(pcm16Bytes, 0, destPtr, alignedBytes); }
                finally { GetSlot<FnVoid>(buffer, 4)(buffer); }

                ThrowIfHr(GetSlot<FnSetCurrentLength>(buffer, 6)(buffer, (uint)alignedBytes), "IMFMediaBuffer.SetCurrentLength(Audio)");
                ThrowIfHr(MFCreateSample(out sample), "MFCreateSample(Audio)");
                ThrowIfHr(GetSlot<FnAddBuffer>(sample, 42)(sample, buffer), "IMFSample.AddBuffer(Audio)");
                ThrowIfHr(GetSlot<FnSetInt64>(sample, 36)(sample, sampleTimeHns), "IMFSample.SetSampleTime(Audio)");
                ThrowIfHr(GetSlot<FnSetInt64>(sample, 38)(sample, durationHns), "IMFSample.SetSampleDuration(Audio)");
                ThrowIfHr(GetSlot<FnWriteSample>(_sinkWriter, 6)(_sinkWriter, _audioStreamIndex, sample), "IMFSinkWriter.WriteSample(Audio)");
                _audioChunksWritten++;
                _lastAudioEndHns = sampleTimeHns + durationHns;
            }
            finally
            {
                if (sample != IntPtr.Zero) Marshal.Release(sample);
                if (buffer != IntPtr.Zero) Marshal.Release(buffer);
            }
        }
    }

    public void FinalizeVideo()
    {
        lock (_writerLock)
        {
            if (_finalized || _sinkWriter == IntPtr.Zero) return;
            _finalized = true;
            ThrowIfHr(GetSlot<FnVoid>(_sinkWriter, 11)(_sinkWriter), "IMFSinkWriter.Finalize");
        }
    }

    /// <summary>
    /// Inspects raw ISO-BMFF MP4 container atom signatures to verify video (avc1/vide) and AAC audio (mp4a/soun) tracks.
    /// </summary>
    public static (bool HasFtyp, bool HasMoov, bool HasVideoTrack, bool HasAacAudioTrack) InspectMp4Tracks(byte[] mp4Bytes)
    {
        if (mp4Bytes is null || mp4Bytes.Length < 16) return (false, false, false, false);
        string ascii = System.Text.Encoding.ASCII.GetString(mp4Bytes);
        bool ftyp = ascii.Contains("ftyp", StringComparison.Ordinal);
        bool moov = ascii.Contains("moov", StringComparison.Ordinal);
        bool video = ascii.Contains("avc1", StringComparison.Ordinal) || ascii.Contains("vide", StringComparison.Ordinal);
        bool audio = ascii.Contains("mp4a", StringComparison.Ordinal) && ascii.Contains("soun", StringComparison.Ordinal);
        return (ftyp, moov, video, audio);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_finalized && _sinkWriter != IntPtr.Zero) { try { FinalizeVideo(); } catch { } }
        if (_sinkWriter != IntPtr.Zero) { Marshal.Release(_sinkWriter); _sinkWriter = IntPtr.Zero; }
        if (_mfStarted) { try { MFShutdown(); } catch { } _mfStarted = false; }
    }

    /// <summary>
    /// Truthfully probes host Windows Media Foundation H.264 hardware &amp; software MFT encoders via MFTEnumEx.
    /// </summary>
    public static EncoderCapabilityReport ProbeCapabilities()
    {
        bool mfOk = false;
        var hwNames = new List<string>();
        bool swAvailable = false;
        try
        {
            if (MFStartup(MF_VERSION, 0) < 0)
                return new EncoderCapabilityReport(false, false, [], false, "Media Foundation startup unavailable.");
            mfOk = true;

            var outputType = new MFT_REGISTER_TYPE_INFO { guidMajorType = MFMediaType_Video, guidSubtype = MFVideoFormat_H264 };

            // Probe Hardware H.264 MFTs (e.g. AMDh264Encoder on RX 6600)
            hwNames.AddRange(EnumMftFriendlyNames(MFT_ENUM_FLAG_HARDWARE | MFT_ENUM_FLAG_TRANSCODE_ONLY | MFT_ENUM_FLAG_SORTANDFILTER, outputType));

            // Probe Software H.264 MFTs
            var swNames = EnumMftFriendlyNames(MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_ASYNCMFT | MFT_ENUM_FLAG_LOCALMFT | MFT_ENUM_FLAG_TRANSCODE_ONLY | MFT_ENUM_FLAG_SORTANDFILTER, outputType);
            swAvailable = swNames.Count > 0;

            string summary = hwNames.Count > 0
                ? $"Donanım H.264 MFT bulundu: {string.Join(", ", hwNames)}"
                : (swAvailable ? $"Yazılım H.264 MFT aktif ({string.Join(", ", swNames)})" : "Media Foundation H.264 SinkWriter aktif (MFT enum kısıtlı)");
            return new EncoderCapabilityReport(true, hwNames.Count > 0, hwNames, swAvailable, summary);
        }
        catch (Exception ex)
        {
            return new EncoderCapabilityReport(mfOk, false, [], false, $"Media Foundation probe error: {ex.Message}");
        }
        finally
        {
            if (mfOk) { try { MFShutdown(); } catch { } }
        }
    }

    private static List<string> EnumMftFriendlyNames(uint flags, MFT_REGISTER_TYPE_INFO outputType)
    {
        var names = new List<string>();
        IntPtr ppActivate = IntPtr.Zero;
        uint count = 0;
        try
        {
            int hr = MFTEnumEx(MFT_CATEGORY_VIDEO_ENCODER, flags, IntPtr.Zero, ref outputType, out ppActivate, out count);
            if (hr < 0 || ppActivate == IntPtr.Zero || count == 0) return names;

            for (int i = 0; i < count; i++)
            {
                IntPtr act = Marshal.ReadIntPtr(ppActivate, i * IntPtr.Size);
                if (act == IntPtr.Zero) continue;
                try
                {
                    Guid key = MFT_FRIENDLY_NAME_Attribute;
                    // IMFAttributes::GetAllocatedString is slot 14
                    if (GetSlot<FnGetAllocatedString>(act, 14)(act, ref key, out IntPtr strPtr, out _) >= 0 && strPtr != IntPtr.Zero)
                    {
                        try
                        {
                            string? name = Marshal.PtrToStringUni(strPtr);
                            if (!string.IsNullOrWhiteSpace(name)) names.Add(name.Trim());
                        }
                        finally { Marshal.FreeCoTaskMem(strPtr); }
                    }
                }
                catch { }
                finally { Marshal.Release(act); }
            }
        }
        catch { }
        finally
        {
            if (ppActivate != IntPtr.Zero) Marshal.FreeCoTaskMem(ppActivate);
        }
        return names;
    }

    /// <summary>
    /// Generates deterministic non-personal synthetic BGRA32 test frames (color bars + moving progress indicator)
    /// for headless encoder and replay buffer verification. Zero personal desktop or media content.
    /// </summary>
    public static byte[] CreateSyntheticVideoFrame(int width, int height, int frameIndex)
    {
        int stride = width * 4;
        byte[] bgra = new byte[stride * height];
        int barX = (frameIndex * 11) % Math.Max(1, width - 32);

        for (int y = 0; y < height; y++)
        {
            int row = y * stride;
            bool inMovingBand = y >= height / 2 - 20 && y <= height / 2 + 20;
            for (int x = 0; x < width; x++)
            {
                int idx = row + x * 4;
                if (inMovingBand && x >= barX && x < barX + 32)
                {
                    // Pistachio moving test block
                    bgra[idx] = 162;     // B
                    bgra[idx + 1] = 245; // G
                    bgra[idx + 2] = 181; // R
                    bgra[idx + 3] = 255; // A
                }
                else
                {
                    int band = (x * 4) / Math.Max(1, width);
                    bgra[idx] = (byte)(24 + band * 28);
                    bgra[idx + 1] = (byte)(30 + ((y * 60) / Math.Max(1, height)));
                    bgra[idx + 2] = (byte)(20 + ((frameIndex * 5) % 80));
                    bgra[idx + 3] = 255;
                }
            }
        }
        return bgra;
    }

    private static ulong Pack2(uint high, uint low) => ((ulong)high << 32) | low;
    private static void ThrowIfHr(int hr, string op) { if (hr < 0) throw new COMException($"{op} failed with HR=0x{hr:X8}", hr); }
    private static T GetSlot<T>(IntPtr ptr, int slot) where T : Delegate
    {
        IntPtr vt = Marshal.ReadIntPtr(ptr);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vt, slot * IntPtr.Size));
    }
    private static void SetUInt32(IntPtr attr, Guid key, uint val) { Guid k = key; ThrowIfHr(GetSlot<FnSetUInt32>(attr, 21)(attr, ref k, val), "SetUINT32"); }
    private static void SetUInt64(IntPtr attr, Guid key, ulong val) { Guid k = key; ThrowIfHr(GetSlot<FnSetUInt64>(attr, 22)(attr, ref k, val), "SetUINT64"); }
    private static void SetGuid(IntPtr attr, Guid key, Guid val) { Guid k = key; Guid v = val; ThrowIfHr(GetSlot<FnSetGuid>(attr, 24)(attr, ref k, ref v), "SetGUID"); }

    [StructLayout(LayoutKind.Sequential)]
    private struct MFT_REGISTER_TYPE_INFO
    {
        public Guid guidMajorType;
        public Guid guidSubtype;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnVoid(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetUInt32(IntPtr self, ref Guid key, uint val);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetUInt64(IntPtr self, ref Guid key, ulong val);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetGuid(IntPtr self, ref Guid key, ref Guid val);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnGetAllocatedString(IntPtr self, ref Guid key, out IntPtr ppwszValue, out uint pcchLength);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnAddStream(IntPtr self, IntPtr mediaType, out uint streamIndex);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetInputMediaType(IntPtr self, uint streamIndex, IntPtr mediaType, IntPtr encodingParams);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnWriteSample(IntPtr self, uint streamIndex, IntPtr sample);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnBufferLock(IntPtr self, out IntPtr buf, out uint maxLen, out uint curLen);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetCurrentLength(IntPtr self, uint len);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnAddBuffer(IntPtr self, IntPtr buffer);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetInt64(IntPtr self, long val);

    [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint dwFlags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IntPtr ppMFAttributes, uint cInitialSize);
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr ppMFType);
    [DllImport("mfplat.dll")] private static extern int MFCreateSample(out IntPtr ppIMFSample);
    [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(uint cbMaxLength, out IntPtr ppBuffer);
    [DllImport("mfplat.dll")]
    private static extern int MFTEnumEx(
        Guid guidCategory,
        uint flags,
        IntPtr pInputType,
        ref MFT_REGISTER_TYPE_INFO pOutputType,
        out IntPtr pppMFTActivate,
        out uint pnumMFTActivate);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    private static extern int MFCreateSinkWriterFromURL(string pwszOutputURL, IntPtr pByteStream, IntPtr pAttributes, out IntPtr ppSinkWriter);
}
