namespace IK4RUS.Desktop.Core.Audio;

public sealed record SpectrumFrame(
    float[] CompactBands,
    float[] ExpandedBands,
    float[] Waveform,
    float BassEnergy,
    float MidEnergy,
    float TrebleEnergy,
    float RmsLevel,
    bool IsSilent,
    float[]? PeakHold = null);

/// <summary>
/// Pure-managed zero-allocation-per-frame FFT spectrum analyzer for real WASAPI loopback PCM audio.
/// - Configurable power-of-2 Hann-windowed Cooley-Tukey radix-2 FFT (512 / 1024 / 2048, default 1024)
/// - Logarithmic frequency band mapping (36 Hz .. 15.5 kHz) with configurable Sensitivity &amp; BassBoost
/// - Bass / Mid / Treble energy breakdown + real per-band PeakHold with smooth decay
/// - Attack / Release smoothing + dynamic peak normalization + strict 0-energy silence gate
/// - Double-buffered output arrays so steady-state frame analysis performs ZERO heap allocations per frame.
/// - Never writes or transmits audio samples; strictly in-memory ephemeral analysis.
/// </summary>
public sealed class AudioSpectrumAnalyzer
{
    public const int FftSize = 1024;
    private const float SilenceRmsThreshold = 0.0008f;

    private int _fftSize = FftSize;
    private int _halfFft = FftSize / 2;
    private float[] _ringBuffer = new float[FftSize];
    private float[] _hannWindow = new float[FftSize];
    private float[] _real = new float[FftSize];
    private float[] _imag = new float[FftSize];
    private float[] _magnitudes = new float[FftSize / 2];
    private readonly float[] _waveform = new float[64];

    // Double-buffered output slots (prevents per-frame Clone() GC pressure while remaining safe for 1-frame UI read)
    private float[][] _compactPool = new float[2][];
    private float[][] _expandedPool = new float[2][];
    private float[][] _peakHoldPool = new float[2][];
    private float[][] _waveformPool = [new float[64], new float[64]];
    private int _poolSlot;

    private float[] _compactSmoothed;
    private float[] _expandedSmoothed;
    private float[] _peakHold;
    private int _ringWritePos;
    private int _sampleRate = 48000;
    private float _dynamicPeak = 0.12f;
    private int _silentFrameStreak;

    public int ActiveFftSize => _fftSize;
    public int CompactBandCount { get; private set; }
    public int ExpandedBandCount { get; private set; }
    public float AttackFactor { get; set; } = 0.58f;
    public float ReleaseFactor { get; set; } = 0.16f;
    public float Sensitivity { get; set; } = 1.0f;
    public float BassBoost { get; set; } = 1.0f;
    public float PeakHoldDecay { get; set; } = 0.025f;

    public AudioSpectrumAnalyzer(int compactBands = 8, int expandedBands = 20, int fftSize = FftSize)
    {
        CompactBandCount = Math.Clamp(compactBands, 6, 10);
        ExpandedBandCount = Math.Clamp(expandedBands, 12, 24);
        _compactSmoothed = new float[CompactBandCount];
        _expandedSmoothed = new float[ExpandedBandCount];
        _peakHold = new float[ExpandedBandCount];
        _compactPool[0] = new float[CompactBandCount];
        _compactPool[1] = new float[CompactBandCount];
        _expandedPool[0] = new float[ExpandedBandCount];
        _expandedPool[1] = new float[ExpandedBandCount];
        _peakHoldPool[0] = new float[ExpandedBandCount];
        _peakHoldPool[1] = new float[ExpandedBandCount];

        ConfigureFftSize(fftSize);
    }

    public void ConfigureFftSize(int fftSize)
    {
        int normalized = fftSize switch
        {
            <= 512 => 512,
            >= 2048 => 2048,
            _ => 1024
        };
        _fftSize = normalized;
        _halfFft = normalized / 2;
        _ringBuffer = new float[normalized];
        _hannWindow = new float[normalized];
        _real = new float[normalized];
        _imag = new float[normalized];
        _magnitudes = new float[_halfFft];
        _ringWritePos = 0;

        for (int i = 0; i < normalized; i++)
        {
            _hannWindow[i] = 0.5f * (1.0f - MathF.Cos(2.0f * MathF.PI * i / (normalized - 1)));
        }
    }

    public void Configure(int sampleRate, int compactBands, int expandedBands)
    {
        _sampleRate = Math.Clamp(sampleRate, 8000, 192000);
        int cb = Math.Clamp(compactBands, 6, 10);
        int eb = Math.Clamp(expandedBands, 12, 24);
        if (cb != CompactBandCount)
        {
            CompactBandCount = cb;
            _compactSmoothed = new float[cb];
            _compactPool[0] = new float[cb];
            _compactPool[1] = new float[cb];
        }
        if (eb != ExpandedBandCount)
        {
            ExpandedBandCount = eb;
            _expandedSmoothed = new float[eb];
            _peakHold = new float[eb];
            _expandedPool[0] = new float[eb];
            _expandedPool[1] = new float[eb];
            _peakHoldPool[0] = new float[eb];
            _peakHoldPool[1] = new float[eb];
        }
    }

    public void Reset()
    {
        Array.Clear(_ringBuffer);
        Array.Clear(_compactSmoothed);
        Array.Clear(_expandedSmoothed);
        Array.Clear(_peakHold);
        Array.Clear(_waveform);
        Array.Clear(_compactPool[0]);
        Array.Clear(_compactPool[1]);
        Array.Clear(_expandedPool[0]);
        Array.Clear(_expandedPool[1]);
        Array.Clear(_peakHoldPool[0]);
        Array.Clear(_peakHoldPool[1]);
        Array.Clear(_waveformPool[0]);
        Array.Clear(_waveformPool[1]);
        _ringWritePos = 0;
        _dynamicPeak = 0.12f;
        _silentFrameStreak = 0;
    }

    /// <summary>
    /// Feeds interleaved floating-point PCM samples (mono, stereo, or multi-channel 5.1/7.1 mixdown) into the ring buffer.
    /// </summary>
    public void PushInterleavedFloatSamples(ReadOnlySpan<float> interleaved, int channels)
    {
        if (interleaved.IsEmpty || channels <= 0) return;
        int frames = interleaved.Length / channels;
        float invCh = 1.0f / channels;
        int mask = _fftSize - 1;

        for (int f = 0; f < frames; f++)
        {
            float sum = 0f;
            int offset = f * channels;
            for (int c = 0; c < channels; c++)
            {
                sum += interleaved[offset + c];
            }
            _ringBuffer[_ringWritePos] = sum * invCh;
            _ringWritePos = (_ringWritePos + 1) & mask;
        }
    }

    /// <summary>
    /// Feeds mono samples directly (useful for synthetic known sine wave verification).
    /// </summary>
    public void PushMonoSamples(ReadOnlySpan<float> mono)
    {
        int mask = _fftSize - 1;
        for (int i = 0; i < mono.Length; i++)
        {
            _ringBuffer[_ringWritePos] = mono[i];
            _ringWritePos = (_ringWritePos + 1) & mask;
        }
    }

    /// <summary>
    /// Runs Hann-windowed FFT, logarithmic band aggregation, dynamic normalization, smoothing, peak hold, and silence detection.
    /// </summary>
    public SpectrumFrame Analyze()
    {
        int n = _fftSize;
        int mask = n - 1;
        double sumSq = 0.0;
        for (int i = 0; i < n; i++)
        {
            float s = _ringBuffer[(_ringWritePos + i) & mask];
            sumSq += s * s;
            _real[i] = s * _hannWindow[i];
            _imag[i] = 0f;
        }

        float rms = MathF.Sqrt((float)(sumSq / n));
        bool currentlySilent = rms < SilenceRmsThreshold;

        int waveStep = Math.Max(1, n / 128);
        int waveStart = (_ringWritePos - (64 * waveStep) + n) & mask;
        for (int i = 0; i < 64; i++)
        {
            float s = _ringBuffer[(waveStart + i * waveStep) & mask];
            _waveform[i] = currentlySilent ? 0f : Math.Clamp(s * 2.2f, -1f, 1f);
        }

        if (currentlySilent)
        {
            _silentFrameStreak++;
            DecayArray(_compactSmoothed, 0.72f);
            DecayArray(_expandedSmoothed, 0.72f);
            DecayArray(_peakHold, 0.72f);
            bool fullySilent = _silentFrameStreak >= 8;
            if (fullySilent)
            {
                Array.Clear(_compactSmoothed);
                Array.Clear(_expandedSmoothed);
                Array.Clear(_peakHold);
            }

            return BuildPooledFrame(0f, 0f, 0f, rms, fullySilent);
        }

        _silentFrameStreak = 0;

        ComputeFft(_real, _imag);

        float scale = 2.0f / n;
        float frameMaxMag = 0f;
        for (int i = 1; i < _halfFft; i++)
        {
            float mag = MathF.Sqrt(_real[i] * _real[i] + _imag[i] * _imag[i]) * scale;
            _magnitudes[i] = mag;
            if (mag > frameMaxMag) frameMaxMag = mag;
        }
        _magnitudes[0] = 0f;

        if (frameMaxMag > _dynamicPeak)
            _dynamicPeak = _dynamicPeak * 0.45f + frameMaxMag * 0.55f;
        else
            _dynamicPeak = Math.Max(0.035f, _dynamicPeak * 0.985f + frameMaxMag * 0.015f);

        float normDiv = Math.Max(0.035f, _dynamicPeak);

        float bass = ComputeRangeEnergy(20f, 250f, normDiv);
        float mid = ComputeRangeEnergy(250f, 2500f, normDiv);
        float treble = ComputeRangeEnergy(2500f, 14000f, normDiv);

        MapLogBands(_compactSmoothed, normDiv);
        MapLogBands(_expandedSmoothed, normDiv);

        float peakDecay = Math.Clamp(PeakHoldDecay, 0.005f, 0.25f);
        for (int i = 0; i < _expandedSmoothed.Length; i++)
        {
            float cur = _expandedSmoothed[i];
            if (cur >= _peakHold[i]) _peakHold[i] = cur;
            else _peakHold[i] = Math.Max(cur, _peakHold[i] - peakDecay);
        }

        return BuildPooledFrame(bass, mid, treble, rms, isSilent: false);
    }

    private SpectrumFrame BuildPooledFrame(float bass, float mid, float treble, float rms, bool isSilent)
    {
        int slot = _poolSlot;
        _poolSlot ^= 1;

        var cOut = _compactPool[slot];
        var eOut = _expandedPool[slot];
        var pOut = _peakHoldPool[slot];
        var wOut = _waveformPool[slot];

        Array.Copy(_compactSmoothed, cOut, cOut.Length);
        Array.Copy(_expandedSmoothed, eOut, eOut.Length);
        Array.Copy(_peakHold, pOut, pOut.Length);
        Array.Copy(_waveform, wOut, wOut.Length);

        return new SpectrumFrame(cOut, eOut, wOut, bass, mid, treble, rms, isSilent, pOut);
    }

    private float ComputeRangeEnergy(float minHz, float maxHz, float normDiv)
    {
        float binHz = _sampleRate / (float)_fftSize;
        int startBin = Math.Clamp((int)MathF.Floor(minHz / binHz), 1, _halfFft - 1);
        int endBin = Math.Clamp((int)MathF.Ceiling(maxHz / binHz), startBin, _halfFft - 1);

        float peak = 0f;
        float sum = 0f;
        int count = 0;
        for (int b = startBin; b <= endBin; b++)
        {
            float v = _magnitudes[b];
            if (v > peak) peak = v;
            sum += v;
            count++;
        }

        float blended = count > 0 ? (peak * 0.65f + (sum / count) * 0.35f) : 0f;
        return Math.Clamp(MathF.Pow(blended / normDiv, 0.72f), 0f, 1f);
    }

    private void MapLogBands(float[] targetSmoothed, float normDiv)
    {
        int count = targetSmoothed.Length;
        float minFreq = 36f;
        float maxFreq = Math.Min(15500f, _sampleRate * 0.45f);
        float binHz = _sampleRate / (float)_fftSize;
        float logMin = MathF.Log(minFreq);
        float logMax = MathF.Log(maxFreq);
        float sens = Math.Clamp(Sensitivity, 0.25f, 3.0f);
        float bassB = Math.Clamp(BassBoost, 0.5f, 2.5f);

        for (int i = 0; i < count; i++)
        {
            float f0 = MathF.Exp(logMin + (logMax - logMin) * (i / (float)count));
            float f1 = MathF.Exp(logMin + (logMax - logMin) * ((i + 1) / (float)count));

            int b0 = Math.Clamp((int)MathF.Floor(f0 / binHz), 1, _halfFft - 1);
            int b1 = Math.Clamp((int)MathF.Ceiling(f1 / binHz), b0, _halfFft - 1);

            float peak = 0f;
            float avg = 0f;
            int n = 0;
            for (int b = b0; b <= b1; b++)
            {
                float v = _magnitudes[b];
                if (v > peak) peak = v;
                avg += v;
                n++;
            }

            float raw = n > 0 ? (peak * 0.7f + (avg / n) * 0.3f) : 0f;
            float bandBass = i < Math.Max(2, count / 4) ? bassB : 1.0f;
            float tilt = (1.0f + (i / (float)Math.Max(1, count - 1)) * 0.35f) * sens * bandBass;
            float normalized = Math.Clamp(MathF.Pow((raw * tilt) / normDiv, 0.68f), 0f, 1f);

            float prev = targetSmoothed[i];
            float alpha = normalized > prev ? AttackFactor : ReleaseFactor;
            targetSmoothed[i] = prev + (normalized - prev) * alpha;
        }
    }

    private static void DecayArray(float[] arr, float factor)
    {
        for (int i = 0; i < arr.Length; i++)
        {
            arr[i] *= factor;
            if (arr[i] < 0.008f) arr[i] = 0f;
        }
    }

    private static void ComputeFft(float[] real, float[] imag)
    {
        int n = real.Length;
        int bits = (int)MathF.Log2(n);

        for (int i = 0; i < n; i++)
        {
            int j = ReverseBits(i, bits);
            if (j > i)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            float angle = -2.0f * MathF.PI / len;
            float wLenR = MathF.Cos(angle);
            float wLenI = MathF.Sin(angle);

            int half = len >> 1;
            for (int i = 0; i < n; i += len)
            {
                float wr = 1.0f;
                float wi = 0.0f;
                for (int j = 0; j < half; j++)
                {
                    int u = i + j;
                    int v = u + half;
                    float tr = real[v] * wr - imag[v] * wi;
                    float ti = real[v] * wi + imag[v] * wr;

                    real[v] = real[u] - tr;
                    imag[v] = imag[u] - ti;
                    real[u] += tr;
                    imag[u] += ti;

                    float nextWr = wr * wLenR - wi * wLenI;
                    wi = wr * wLenI + wi * wLenR;
                    wr = nextWr;
                }
            }
        }
    }

    private static int ReverseBits(int x, int bits)
    {
        int result = 0;
        for (int i = 0; i < bits; i++)
        {
            result = (result << 1) | (x & 1);
            x >>= 1;
        }
        return result;
    }

    /// <summary>
    /// Generates a deterministic synthetic sine wave sample buffer for FFT unit tests & offline mock captures.
    /// </summary>
    public static float[] GenerateSyntheticSine(double frequencyHz, int sampleRate = 48000, int sampleCount = FftSize, float amplitude = 0.6f)
    {
        var buf = new float[sampleCount];
        double step = 2.0 * Math.PI * frequencyHz / sampleRate;
        for (int i = 0; i < sampleCount; i++)
        {
            buf[i] = (float)(Math.Sin(step * i) * amplitude);
        }
        return buf;
    }
}
