using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Audio;

/// <summary>
/// All 8 required V1.0 Visualizer Studio modes (Section 8).
/// </summary>
public enum VisualizerStyle
{
    DotMatrix,
    SpectrumBars,
    Waveform,
    CircularSpectrum,
    MirroredBars,
    ParticleWave,
    Oscilloscope,
    MinimalLine
}

public enum VisualizerOrientation
{
    Horizontal,
    Vertical
}

/// <summary>
/// Complete data-only Visualizer Studio preset (`.ikpreset` format, Section 8 & 13).
/// Contains strictly validated numeric/color/enum parameters; never executes scripts or XAML.
/// </summary>
public sealed class VisualizerPreset
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = "preset-" + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Spectrum Bars";
    public bool IsBuiltIn { get; set; }
    public VisualizerStyle Style { get; set; } = VisualizerStyle.SpectrumBars;

    // Signal / FFT shaping parameters
    public int FftSize { get; set; } = 1024;                 // 512 | 1024 | 2048
    public float MinFrequencyHz { get; set; } = 36f;         // 20..2000
    public float MaxFrequencyHz { get; set; } = 15500f;      // 2000..20000
    public float BassSensitivity { get; set; } = 1.15f;      // 0.25..3.0
    public float Gain { get; set; } = 1.0f;                  // 0.25..3.0
    public float Smoothing { get; set; } = 0.35f;            // 0.0..0.95
    public float PeakDecay { get; set; } = 0.035f;           // 0.005..0.25
    public bool ShowPeakHold { get; set; } = true;
    public float Attack { get; set; } = 0.62f;               // 0.05..1.0
    public float Release { get; set; } = 0.18f;              // 0.02..0.8

    // Visual geometry & aesthetics
    public int BarCount { get; set; } = 24;                  // 6..64
    public double BarWidth { get; set; } = 3.6;              // 1.5..18
    public double BarGap { get; set; } = 3.0;                // 1.0..16
    public double DotSize { get; set; } = 2.6;               // 1.4..8.0
    public double HeightScale { get; set; } = 1.0;           // 0.3..1.5
    public double StrokeWidth { get; set; } = 1.85;          // 0.8..6.0
    public string PrimaryColorHex { get; set; } = "#B5F5A2";
    public string SecondaryColorHex { get; set; } = "#63D49E";
    public bool UseGradient { get; set; } = true;
    public double GlowIntensity { get; set; } = 0.28;        // 0.0..1.0
    public bool AlbumSync { get; set; } = true;
    public VisualizerOrientation Orientation { get; set; } = VisualizerOrientation.Horizontal;
    public bool Mirrored { get; set; } = false;
    public int TargetFps { get; set; } = 30;                 // 15 | 30 | 60
    public bool HideOnSilence { get; set; } = false;
    public bool TransparentBackground { get; set; } = true;

    public override string ToString() => Name;

    public VisualizerPreset Clone(string? newId = null, string? newName = null, bool? isBuiltIn = null)
    {
        return new VisualizerPreset
        {
            SchemaVersion = SchemaVersion,
            Id = newId ?? Id,
            Name = newName ?? Name,
            IsBuiltIn = isBuiltIn ?? IsBuiltIn,
            Style = Style,
            FftSize = FftSize,
            MinFrequencyHz = MinFrequencyHz,
            MaxFrequencyHz = MaxFrequencyHz,
            BassSensitivity = BassSensitivity,
            Gain = Gain,
            Smoothing = Smoothing,
            PeakDecay = PeakDecay,
            ShowPeakHold = ShowPeakHold,
            Attack = Attack,
            Release = Release,
            BarCount = BarCount,
            BarWidth = BarWidth,
            BarGap = BarGap,
            DotSize = DotSize,
            HeightScale = HeightScale,
            StrokeWidth = StrokeWidth,
            PrimaryColorHex = PrimaryColorHex,
            SecondaryColorHex = SecondaryColorHex,
            UseGradient = UseGradient,
            GlowIntensity = GlowIntensity,
            AlbumSync = AlbumSync,
            Orientation = Orientation,
            Mirrored = Mirrored,
            TargetFps = TargetFps,
            HideOnSilence = HideOnSilence,
            TransparentBackground = TransparentBackground
        };
    }

    public void ClampAndSanitize()
    {
        SchemaVersion = 1;
        Id = string.IsNullOrWhiteSpace(Id) ? "preset-" + Guid.NewGuid().ToString("N")[..8] : Id.Trim();
        Name = string.IsNullOrWhiteSpace(Name) ? Style.ToString() : Name.Trim();
        if (Name.Length > 64) Name = Name[..64];

        FftSize = FftSize <= 512 ? 512 : FftSize >= 2048 ? 2048 : 1024;
        MinFrequencyHz = Math.Clamp(MinFrequencyHz, 20f, 2000f);
        MaxFrequencyHz = Math.Clamp(MaxFrequencyHz, Math.Max(MinFrequencyHz + 500f, 2000f), 20000f);
        BassSensitivity = Math.Clamp(BassSensitivity, 0.25f, 3.0f);
        Gain = Math.Clamp(Gain, 0.25f, 3.0f);
        Smoothing = Math.Clamp(Smoothing, 0.0f, 0.95f);
        PeakDecay = Math.Clamp(PeakDecay, 0.005f, 0.25f);
        Attack = Math.Clamp(Attack, 0.05f, 1.0f);
        Release = Math.Clamp(Release, 0.02f, 0.8f);
        BarCount = Math.Clamp(BarCount, 6, 64);
        BarWidth = Math.Clamp(BarWidth, 1.5, 18.0);
        BarGap = Math.Clamp(BarGap, 1.0, 16.0);
        DotSize = Math.Clamp(DotSize, 1.4, 8.0);
        HeightScale = Math.Clamp(HeightScale, 0.3, 1.5);
        StrokeWidth = Math.Clamp(StrokeWidth, 0.8, 6.0);
        GlowIntensity = Math.Clamp(GlowIntensity, 0.0, 1.0);
        TargetFps = TargetFps >= 60 ? 60 : TargetFps >= 30 ? 30 : 15;
        PrimaryColorHex = IsValidHex(PrimaryColorHex) ? PrimaryColorHex.Trim().ToUpperInvariant() : "#B5F5A2";
        SecondaryColorHex = IsValidHex(SecondaryColorHex) ? SecondaryColorHex.Trim().ToUpperInvariant() : "#63D49E";
    }

    public static bool IsValidHex(string? hex) =>
        !string.IsNullOrWhiteSpace(hex) &&
        Regex.IsMatch(hex.Trim(), "^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$");
}

/// <summary>
/// Per-instance real-time spectrum shaper applying VisualizerPreset DSP parameters
/// (frequency range mapping, bass sensitivity, gain, attack/release, smoothing, peak decay, mirroring).
/// Strictly outputs ZERO energy during silence — never fabricates idle motion (Section 8).
/// </summary>
public sealed class VisualizerSpectrumShaper
{
    private float[] _bands = [];
    private float[] _peaks = [];
    private float[] _wave = [];

    public ReadOnlySpan<float> ShapedBands => _bands;
    public ReadOnlySpan<float> PeakCaps => _peaks;
    public ReadOnlySpan<float> ShapedWaveform => _wave;

    public void Reset()
    {
        Array.Clear(_bands);
        Array.Clear(_peaks);
        Array.Clear(_wave);
    }

    public bool Process(
        ReadOnlySpan<float> rawBands,
        ReadOnlySpan<float> rawWaveform,
        bool isSilent,
        VisualizerPreset preset)
    {
        int count = Math.Clamp(preset.BarCount, 6, 64);
        if (_bands.Length != count)
        {
            _bands = new float[count];
            _peaks = new float[count];
        }
        int waveLen = Math.Max(2, rawWaveform.Length > 0 ? rawWaveform.Length : 64);
        if (_wave.Length != waveLen)
            _wave = new float[waveLen];

        if (isSilent || rawBands.IsEmpty)
        {
            // Strictly zero fake motion during silence: decay peaks cleanly to zero and clamp bands to zero
            Array.Clear(_bands);
            Array.Clear(_wave);
            for (int i = 0; i < _peaks.Length; i++)
            {
                _peaks[i] = Math.Max(0f, _peaks[i] - preset.PeakDecay * 2.5f);
                if (_peaks[i] < 0.005f) _peaks[i] = 0f;
            }
            return true;
        }

        // Frequency range sub-window mapping over the logarithmic spectrum [36 Hz .. 15500 Hz]
        const float fullLogMin = 3.583519f; // ln(36)
        const float fullLogMax = 9.648595f; // ln(15500)
        float subStart = Math.Clamp((MathF.Log(Math.Max(20f, preset.MinFrequencyHz)) - fullLogMin) / (fullLogMax - fullLogMin), 0f, 0.85f);
        float subEnd = Math.Clamp((MathF.Log(Math.Max(preset.MinFrequencyHz + 200f, preset.MaxFrequencyHz)) - fullLogMin) / (fullLogMax - fullLogMin), subStart + 0.1f, 1.0f);

        float attack = Math.Clamp(preset.Attack * (1f - preset.Smoothing * 0.55f), 0.05f, 1.0f);
        float release = Math.Clamp(preset.Release * (1f - preset.Smoothing * 0.65f), 0.02f, 0.85f);
        float gain = preset.Gain;
        float bassBoost = preset.BassSensitivity;

        for (int i = 0; i < count; i++)
        {
            float normIdx = count > 1 ? i / (float)(count - 1) : 0f;
            float srcNorm = preset.Mirrored
                ? MathF.Abs(normIdx * 2f - 1f)
                : normIdx;

            float freqPos = subStart + srcNorm * (subEnd - subStart);
            float fIdx = freqPos * (rawBands.Length - 1);
            int i0 = Math.Clamp((int)fIdx, 0, rawBands.Length - 1);
            int i1 = Math.Clamp(i0 + 1, 0, rawBands.Length - 1);
            float frac = fIdx - i0;
            float sample = rawBands[i0] * (1f - frac) + rawBands[i1] * frac;

            // Bass emphasis fades smoothly across the lower 30% of spectrum
            float bassWeight = srcNorm < 0.30f
                ? 1f + (bassBoost - 1f) * (1f - srcNorm / 0.30f)
                : 1f;

            float target = Math.Clamp(sample * gain * bassWeight * (float)preset.HeightScale, 0f, 1f);
            float prev = _bands[i];
            float alpha = target > prev ? attack : release;
            float next = prev + (target - prev) * alpha;
            if (next < 0.004f) next = 0f;
            _bands[i] = next;

            if (next >= _peaks[i])
                _peaks[i] = next;
            else
                _peaks[i] = Math.Max(0f, _peaks[i] - preset.PeakDecay);
        }

        if (!rawWaveform.IsEmpty)
        {
            float wGain = Math.Clamp(gain * (float)preset.HeightScale, 0.25f, 2.5f);
            for (int i = 0; i < Math.Min(_wave.Length, rawWaveform.Length); i++)
            {
                float target = Math.Clamp(rawWaveform[i] * wGain, -1f, 1f);
                _wave[i] = _wave[i] * (preset.Smoothing * 0.5f) + target * (1f - preset.Smoothing * 0.5f);
            }
        }

        return false;
    }
}

/// <summary>
/// Centralized Visualizer Studio preset repository supporting all 8 built-in styles,
/// user preset CRUD, active preset persistence, and strict data-only `.ikpreset` import/export (Section 8 & 13).
/// </summary>
public sealed class VisualizerPresetService : IIk4rusService
{
    public const int MaxPresetFileBytes = 64 * 1024;
    private static readonly string[] ForbiddenTokens = ["<script", "xaml", "x:Class", "ObjectDataProvider", "Process.Start", "powershell", "cmd.exe"];

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly Dictionary<string, VisualizerPreset> _presets = new(StringComparer.OrdinalIgnoreCase);
    private string _activePresetId = "builtin-spectrum-bars";
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;

    public string ServiceId => "VisualizerPresetService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => ActivePresetChanged?.GetInvocationList().Length ?? 0;
    public long FaultCount => 0;
    public string? LastError => null;

    public event Action<VisualizerPreset>? ActivePresetChanged;
    public event Action? PresetsChanged;

    public VisualizerPreset ActivePreset
    {
        get
        {
            lock (_gate)
                return _presets.TryGetValue(_activePresetId, out var p) ? p.Clone() : _presets.Values.First().Clone();
        }
    }

    public VisualizerPresetService(string dataDirectory)
    {
        _storePath = Path.Combine(dataDirectory, "visualizer_presets.json");
        SeedBuiltInPresets();
        LoadPersisted();
    }

    public IReadOnlyList<VisualizerPreset> GetAllPresets()
    {
        lock (_gate)
            return _presets.Values.OrderByDescending(p => p.IsBuiltIn).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(p => p.Clone()).ToList();
    }

    public VisualizerPreset? GetById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (_gate)
            return _presets.TryGetValue(id, out var p) ? p.Clone() : null;
    }

    public bool SelectActivePreset(string presetId)
    {
        VisualizerPreset chosen;
        lock (_gate)
        {
            if (!_presets.TryGetValue(presetId, out var found)) return false;
            _activePresetId = found.Id;
            chosen = found.Clone();
            PersistLocked();
        }
        ActivePresetChanged?.Invoke(chosen);
        return true;
    }

    public VisualizerPreset SavePreset(VisualizerPreset preset, bool setActive = false)
    {
        var copy = preset.Clone();
        copy.ClampAndSanitize();
        lock (_gate)
        {
            _presets[copy.Id] = copy;
            if (setActive) _activePresetId = copy.Id;
            PersistLocked();
        }
        PresetsChanged?.Invoke();
        if (setActive) ActivePresetChanged?.Invoke(copy.Clone());
        return copy.Clone();
    }

    public bool DeletePreset(string id)
    {
        bool removed = false;
        lock (_gate)
        {
            if (_presets.TryGetValue(id, out var p) && !p.IsBuiltIn)
            {
                removed = _presets.Remove(id);
                if (removed && string.Equals(_activePresetId, id, StringComparison.OrdinalIgnoreCase))
                    _activePresetId = "builtin-spectrum-bars";
                if (removed) PersistLocked();
            }
        }
        if (removed) PresetsChanged?.Invoke();
        return removed;
    }

    public string ExportIkPresetJson(string presetId)
    {
        var preset = GetById(presetId) ?? ActivePreset;
        preset.IsBuiltIn = false;
        return JsonSerializer.Serialize(preset, new JsonSerializerOptions { WriteIndented = true });
    }

    public (bool Success, VisualizerPreset? Preset, string Message) ImportIkPresetJson(string json, bool saveToLibrary = true)
    {
        if (string.IsNullOrWhiteSpace(json))
            return (false, null, "Boş preset içeriği.");
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxPresetFileBytes)
            return (false, null, "Preset dosya boyutu sınırı aşıldı (64 KB).");

        foreach (string bad in ForbiddenTokens)
        {
            if (json.Contains(bad, StringComparison.OrdinalIgnoreCase))
                return (false, null, $"Güvenlik reddi: yasaklı içerik ({bad}).");
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<VisualizerPreset>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (parsed is null) return (false, null, "Geçersiz JSON.");
            if (!Enum.IsDefined(typeof(VisualizerStyle), parsed.Style))
                return (false, null, "Desteklenmeyen visualizer stili.");
            if (!VisualizerPreset.IsValidHex(parsed.PrimaryColorHex) || !VisualizerPreset.IsValidHex(parsed.SecondaryColorHex))
                return (false, null, "Geçersiz renk HEX formatı.");

            parsed.IsBuiltIn = false;
            if (parsed.Id.StartsWith("builtin-", StringComparison.OrdinalIgnoreCase))
                parsed.Id = "custom-" + Guid.NewGuid().ToString("N")[..8];
            parsed.ClampAndSanitize();

            if (saveToLibrary)
                SavePreset(parsed, setActive: false);

            return (true, parsed, "OK");
        }
        catch (Exception ex)
        {
            return (false, null, $"JSON ayrıştırma hatası: {ex.Message}");
        }
    }

    public (bool Success, VisualizerPreset? Preset, string Message) ImportIkPresetFile(string filePath, bool saveToLibrary = true)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return (false, null, "Dosya bulunamadı.");
        var info = new FileInfo(filePath);
        if (info.Length > MaxPresetFileBytes)
            return (false, null, "Dosya boyutu 64 KB sınırını aşıyor.");
        return ImportIkPresetJson(File.ReadAllText(filePath), saveToLibrary);
    }

    private void SeedBuiltInPresets()
    {
        VisualizerPreset[] builtIns =
        [
            new() { Id = "builtin-dot-matrix", Name = "01 · Dot Matrix", IsBuiltIn = true, Style = VisualizerStyle.DotMatrix, BarCount = 16, DotSize = 2.8, PrimaryColorHex = "#B5F5A2", SecondaryColorHex = "#57D89E", GlowIntensity = 0.25 },
            new() { Id = "builtin-spectrum-bars", Name = "02 · Spectrum Bars", IsBuiltIn = true, Style = VisualizerStyle.SpectrumBars, BarCount = 24, BarWidth = 3.6, BarGap = 3.0, PrimaryColorHex = "#B5F5A2", SecondaryColorHex = "#63D49E", GlowIntensity = 0.22 },
            new() { Id = "builtin-waveform", Name = "03 · Waveform", IsBuiltIn = true, Style = VisualizerStyle.Waveform, BarCount = 32, StrokeWidth = 2.0, PrimaryColorHex = "#8AD8FF", SecondaryColorHex = "#B5F5A2", GlowIntensity = 0.30 },
            new() { Id = "builtin-circular", Name = "04 · Circular Spectrum", IsBuiltIn = true, Style = VisualizerStyle.CircularSpectrum, BarCount = 32, BarWidth = 2.8, PrimaryColorHex = "#C084FC", SecondaryColorHex = "#60A5FA", GlowIntensity = 0.35 },
            new() { Id = "builtin-mirrored-bars", Name = "05 · Mirrored Bars", IsBuiltIn = true, Style = VisualizerStyle.MirroredBars, BarCount = 24, BarWidth = 3.4, BarGap = 2.8, Mirrored = true, PrimaryColorHex = "#FB7185", SecondaryColorHex = "#FBBF24", GlowIntensity = 0.28 },
            new() { Id = "builtin-particle-wave", Name = "06 · Particle Wave", IsBuiltIn = true, Style = VisualizerStyle.ParticleWave, BarCount = 28, DotSize = 3.2, PrimaryColorHex = "#34D399", SecondaryColorHex = "#38BDF8", GlowIntensity = 0.32 },
            new() { Id = "builtin-oscilloscope", Name = "07 · Oscilloscope", IsBuiltIn = true, Style = VisualizerStyle.Oscilloscope, BarCount = 32, StrokeWidth = 1.6, PrimaryColorHex = "#00FF88", SecondaryColorHex = "#38BDF8", GlowIntensity = 0.36 },
            new() { Id = "builtin-minimal-line", Name = "08 · Minimal Line", IsBuiltIn = true, Style = VisualizerStyle.MinimalLine, BarCount = 20, StrokeWidth = 1.4, PrimaryColorHex = "#E5E7EB", SecondaryColorHex = "#B5F5A2", GlowIntensity = 0.12 }
        ];

        foreach (var p in builtIns)
        {
            p.ClampAndSanitize();
            _presets[p.Id] = p;
        }
    }

    private sealed class PresetStoreEnvelope
    {
        public string ActivePresetId { get; set; } = "builtin-spectrum-bars";
        public List<VisualizerPreset> CustomPresets { get; set; } = [];
    }

    private void LoadPersisted()
    {
        var loaded = AtomicJsonStore.LoadWithRecovery<PresetStoreEnvelope>(_storePath);
        if (loaded.Value is null) return;
        foreach (var p in loaded.Value.CustomPresets ?? [])
        {
            p.IsBuiltIn = false;
            p.ClampAndSanitize();
            _presets[p.Id] = p;
        }
        if (!string.IsNullOrWhiteSpace(loaded.Value.ActivePresetId) && _presets.ContainsKey(loaded.Value.ActivePresetId))
            _activePresetId = loaded.Value.ActivePresetId;
    }

    private void PersistLocked()
    {
        var env = new PresetStoreEnvelope
        {
            ActivePresetId = _activePresetId,
            CustomPresets = _presets.Values.Where(p => !p.IsBuiltIn).ToList()
        };
        AtomicJsonStore.SaveAtomic(_storePath, env);
    }

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() => _state = ServiceLifecycleState.Stopped;
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, ActiveSubscriberCount, 0, null, null);
    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}
