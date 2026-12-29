using System.IO;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.DesignSystem.Themes;

namespace IK4RUS.Desktop.Core.Wallpaper;

public enum WallpaperTimeSlot
{
    Morning,   // 06:00 - 11:59
    Afternoon, // 12:00 - 17:59
    Evening,   // 18:00 - 21:59
    Night      // 22:00 - 05:59
}

public sealed record WallpaperValidationResult(
    bool IsValid,
    WallpaperKind DetectedKind,
    string ErrorCode,
    string ErrorMessageTr,
    string ErrorMessageEn)
{
    public string GetMessage(bool turkish) => turkish ? ErrorMessageTr : ErrorMessageEn;
}

public sealed class WallpaperPresetDefinition
{
    public string Id { get; set; } = "wp-" + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string? BoundProfileId { get; set; }
    public WallpaperKind Kind { get; set; } = WallpaperKind.WindowsNative;
    public string SourcePath { get; set; } = string.Empty;
    public string FitMode { get; set; } = "Fill";
    public int MaxFps { get; set; } = 30;
    public bool AudioMuted { get; set; } = true;
    public bool EnableSubtleParallax { get; set; }
    public bool EnableWallpaperSync { get; set; }
    public int SlideshowIntervalSeconds { get; set; } = 60;
    public bool SlideshowShuffle { get; set; }
    public Dictionary<string, string> TimeOfDayPaths { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Strict local media validator for Wallpaper Studio (Section 12).
/// Validates file existence, non-empty size, extension, and container/image magic bytes
/// so unsupported video formats (e.g. .mkv/.webm/corrupt files) produce clear, honest errors.
/// </summary>
public static class WallpaperMediaValidator
{
    public static readonly HashSet<string> SupportedStaticExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".webp"
    };

    public static readonly HashSet<string> SupportedGifExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".gif"
    };

    // Windows Media Foundation / WPF MediaElement natively supported local containers
    public static readonly HashSet<string> SupportedVideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".wmv", ".mov", ".avi", ".m4v"
    };

    public static WallpaperValidationResult ValidateConfig(MonitorWallpaperConfig config)
    {
        if (config.Kind == WallpaperKind.WindowsNative)
        {
            return new WallpaperValidationResult(true, WallpaperKind.WindowsNative, "OK",
                "Mevcut Windows duvar kâğıdı korunuyor.",
                "Existing Windows wallpaper preserved.");
        }

        if (config.Kind == WallpaperKind.DynamicProcedural)
        {
            bool validScene = DynamicWallpaperEngine.AvailableSceneIds.Contains(
                config.DynamicSceneId ?? string.Empty, StringComparer.OrdinalIgnoreCase);
            if (!validScene)
            {
                return new WallpaperValidationResult(false, WallpaperKind.DynamicProcedural, "UNKNOWN_DYNAMIC_SCENE",
                    "Bilinmeyen dinamik duvar kâğıdı sahnesi.",
                    "Unknown dynamic procedural wallpaper scene.");
            }
            return new WallpaperValidationResult(true, WallpaperKind.DynamicProcedural, "OK",
                "Dinamik prosedürel duvar kâğıdı doğrulandı (saat ve önbellek hava durumu uyumlu).",
                "Dynamic procedural wallpaper validated (time & cached-weather aware).");
        }

        if (config.Kind == WallpaperKind.TimeOfDay)
        {
            if (config.TimeOfDayPaths is null || config.TimeOfDayPaths.Count == 0)
            {
                return new WallpaperValidationResult(false, WallpaperKind.TimeOfDay, "EMPTY_SCHEDULE",
                    "Saat bazlı duvar kâğıdı için en az bir zaman dilimi görseli seçin.",
                    "Select at least one time-of-day image.");
            }

            foreach (var kv in config.TimeOfDayPaths)
            {
                if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                var check = ValidateFile(WallpaperKind.StaticImage, kv.Value);
                if (!check.IsValid) return check;
            }
            return new WallpaperValidationResult(true, WallpaperKind.TimeOfDay, "OK",
                "Saat bazlı duvar kâğıdı doğrulandı.",
                "Time-of-day wallpaper validated.");
        }

        if (config.Kind == WallpaperKind.Slideshow)
            return ValidateSlideshowFolder(config.SourcePath);

        return ValidateFile(config.Kind, config.SourcePath);
    }

    public static WallpaperValidationResult ValidateSlideshowFolder(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return new WallpaperValidationResult(false, WallpaperKind.Slideshow, "FOLDER_NOT_FOUND",
                "Slideshow klasörü bulunamadı.",
                "Slideshow folder not found.");
        }

        var images = EnumerateSlideshowImages(folderPath);
        if (images.Count == 0)
        {
            return new WallpaperValidationResult(false, WallpaperKind.Slideshow, "FOLDER_EMPTY",
                "Seçilen klasörde desteklenen görsel (PNG/JPG/BMP/WebP) bulunamadı.",
                "No supported images (PNG/JPG/BMP/WebP) found in the selected folder.");
        }

        return new WallpaperValidationResult(true, WallpaperKind.Slideshow, "OK",
            $"{images.Count} görsel doğrulandı.",
            $"{images.Count} images validated.");
    }

    public static IReadOnlyList<string> EnumerateSlideshowImages(string folderPath, int maxFiles = 256)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return [];

        try
        {
            return Directory.EnumerateFiles(folderPath, "*.*", SearchOption.TopDirectoryOnly)
                .Where(f => SupportedStaticExtensions.Contains(Path.GetExtension(f)))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Take(maxFiles)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public static WallpaperValidationResult ValidateFile(WallpaperKind requestedKind, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new WallpaperValidationResult(false, requestedKind, "PATH_EMPTY",
                "Lütfen geçerli bir yerel dosya yolu seçin.",
                "Please select a valid local file path.");
        }

        if (!File.Exists(path))
        {
            return new WallpaperValidationResult(false, requestedKind, "FILE_NOT_FOUND",
                $"Dosya bulunamadı: {Path.GetFileName(path)}",
                $"File not found: {Path.GetFileName(path)}");
        }

        FileInfo fi;
        try { fi = new FileInfo(path); }
        catch
        {
            return new WallpaperValidationResult(false, requestedKind, "ACCESS_ERROR",
                "Dosya bilgisi okunamadı.",
                "Could not inspect file metadata.");
        }

        if (fi.Length < 12)
        {
            return new WallpaperValidationResult(false, requestedKind, "FILE_CORRUPT",
                "Dosya boş veya bozuk görünüyor.",
                "File appears empty or corrupt.");
        }

        string ext = fi.Extension.ToLowerInvariant();
        byte[] header = new byte[16];
        int read;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            read = fs.Read(header, 0, header.Length);
        }
        catch
        {
            return new WallpaperValidationResult(false, requestedKind, "READ_ERROR",
                "Dosya okuma izni alınamadı.",
                "Unable to read file.");
        }

        if (read < 8)
        {
            return new WallpaperValidationResult(false, requestedKind, "FILE_CORRUPT",
                "Dosya başlığı eksik veya bozuk.",
                "File header is truncated or corrupt.");
        }

        switch (requestedKind)
        {
            case WallpaperKind.StaticImage:
                if (!SupportedStaticExtensions.Contains(ext))
                {
                    return new WallpaperValidationResult(false, requestedKind, "UNSUPPORTED_IMAGE_FORMAT",
                        $"Desteklenmeyen görsel biçimi ({ext}). Desteklenenler: PNG, JPG, JPEG, BMP, WebP.",
                        $"Unsupported image format ({ext}). Supported: PNG, JPG, JPEG, BMP, WebP.");
                }
                if (!HasValidImageSignature(header, ext))
                {
                    return new WallpaperValidationResult(false, requestedKind, "INVALID_IMAGE_HEADER",
                        $"Görsel dosyası geçersiz veya bozuk ({fi.Name}).",
                        $"Image file is invalid or corrupt ({fi.Name}).");
                }
                return new WallpaperValidationResult(true, WallpaperKind.StaticImage, "OK", "Görsel doğrulandı.", "Image validated.");

            case WallpaperKind.AnimatedGif:
                if (!SupportedGifExtensions.Contains(ext) || !HasGifSignature(header))
                {
                    return new WallpaperValidationResult(false, requestedKind, "UNSUPPORTED_GIF_FORMAT",
                        $"Geçerli bir GIF dosyası değil ({fi.Name}). Yalnızca GIF87a/GIF89a desteklenir.",
                        $"Not a valid GIF file ({fi.Name}). Only GIF87a/GIF89a is supported.");
                }
                return new WallpaperValidationResult(true, WallpaperKind.AnimatedGif, "OK", "GIF doğrulandı.", "GIF validated.");

            case WallpaperKind.Video:
                if (!SupportedVideoExtensions.Contains(ext))
                {
                    return new WallpaperValidationResult(false, requestedKind, "UNSUPPORTED_VIDEO_FORMAT",
                        $"Desteklenmeyen video biçimi ({ext}). Windows Media Foundation uyumlu MP4, WMV, MOV, AVI veya M4V kullanın.",
                        $"Unsupported video format ({ext}). Use Windows Media Foundation compatible MP4, WMV, MOV, AVI, or M4V.");
                }
                if (!HasValidVideoSignature(header, ext))
                {
                    return new WallpaperValidationResult(false, requestedKind, "CORRUPT_VIDEO_CONTAINER",
                        $"Video kapsayıcısı geçersiz veya desteklenmeyen kodlayıcı içeriyor ({fi.Name}).",
                        $"Video container header is invalid or unsupported ({fi.Name}).");
                }
                return new WallpaperValidationResult(true, WallpaperKind.Video, "OK", "Video doğrulandı.", "Video validated.");

            default:
                return new WallpaperValidationResult(true, requestedKind, "OK", "Doğrulandı.", "Validated.");
        }
    }

    private static bool HasGifSignature(byte[] h) =>
        h[0] == (byte)'G' && h[1] == (byte)'I' && h[2] == (byte)'F' && h[3] == (byte)'8' && (h[4] == (byte)'7' || h[4] == (byte)'9') && h[5] == (byte)'a';

    private static bool HasValidImageSignature(byte[] h, string ext)
    {
        return ext switch
        {
            ".png" => h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47,
            ".jpg" or ".jpeg" => h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF,
            ".bmp" => h[0] == (byte)'B' && h[1] == (byte)'M',
            ".webp" => h[0] == (byte)'R' && h[1] == (byte)'I' && h[2] == (byte)'F' && h[3] == (byte)'F' &&
                       h[8] == (byte)'W' && h[9] == (byte)'E' && h[10] == (byte)'B' && h[11] == (byte)'P',
            _ => false
        };
    }

    private static bool HasValidVideoSignature(byte[] h, string ext)
    {
        return ext switch
        {
            ".mp4" or ".m4v" or ".mov" =>
                (h[4] == (byte)'f' && h[5] == (byte)'t' && h[6] == (byte)'y' && h[7] == (byte)'p') ||
                (h[4] == (byte)'m' && h[5] == (byte)'o' && h[6] == (byte)'o' && h[7] == (byte)'v') ||
                (h[4] == (byte)'w' && h[5] == (byte)'i' && h[6] == (byte)'d' && h[7] == (byte)'e'),
            ".avi" => h[0] == (byte)'R' && h[1] == (byte)'I' && h[2] == (byte)'F' && h[3] == (byte)'F' &&
                      h[8] == (byte)'A' && h[9] == (byte)'V' && h[10] == (byte)'I',
            ".wmv" => h[0] == 0x30 && h[1] == 0x26 && h[2] == 0xB2 && h[3] == 0x75,
            _ => false
        };
    }

    public static Stretch ParseFitMode(string? fitMode) =>
        (fitMode ?? "Fill").Trim().ToLowerInvariant() switch
        {
            "fit" => Stretch.Uniform,
            "stretch" => Stretch.Fill,
            "center" => Stretch.None,
            _ => Stretch.UniformToFill
        };
}

/// <summary>
/// Pure subtle parallax offset calculator (max ±8 DIP, strictly zero when disabled, paused, or ReduceMotion).
/// </summary>
public static class WallpaperParallaxCalculator
{
    public const double MaxOffsetDip = 8.0;
    public const double OverscanScale = 1.03;

    public static (double OffsetX, double OffsetY) ComputeOffset(
        double normalizedCursorX,
        double normalizedCursorY,
        bool enabled,
        bool isPaused,
        bool reduceMotion)
    {
        if (!enabled || isPaused || reduceMotion)
            return (0.0, 0.0);

        double nx = Math.Clamp(normalizedCursorX, 0.0, 1.0) * 2.0 - 1.0; // -1..+1
        double ny = Math.Clamp(normalizedCursorY, 0.0, 1.0) * 2.0 - 1.0;
        return (-nx * MaxOffsetDip, -ny * MaxOffsetDip);
    }
}

/// <summary>
/// Centralized Wallpaper Studio controller uniting per-monitor configs, slideshow progression,
/// time-of-day scheduling, profile-based presets, Wallpaper Sync extraction, explicit live opt-in,
/// native Windows wallpaper preservation, and fullscreen/Gaming/screen-off pause (Section 12).
/// </summary>
public sealed class WallpaperStudioController : IDisposable
{
    private readonly object _gate = new();
    private readonly WallpaperService _wallpaperService;
    private readonly PerformanceService _performanceService;
    private readonly string _presetsPath;
    private readonly List<WallpaperPresetDefinition> _presets = [];
    private readonly Dictionary<string, int> _slideshowIndices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _nativeWallpaperSnapshot = new(StringComparer.OrdinalIgnoreCase);
    private readonly ColorExtractionService _colorExtractor = new();
    private bool _disposed;

    public WallpaperService Service => _wallpaperService;
    public bool IsPaused => _wallpaperService.IsLivePlaybackPaused || _performanceService.CurrentPolicy.ShouldPauseWallpaper;
    public int EffectiveFpsCap(MonitorWallpaperConfig cfg) =>
        Math.Clamp(Math.Min(cfg.MaxFps <= 0 ? 30 : cfg.MaxFps, Math.Max(10, _performanceService.CurrentPolicy.MaxVisualizerFps)), 10, 60);

    public event Action<string, MonitorWallpaperConfig>? MonitorWallpaperApplied;
    public event Action<string, ExtractedColorProfile>? WallpaperSyncColorExtracted;
    public event Action<bool>? PauseStateChanged;

    public WallpaperStudioController(WallpaperService wallpaperService, PerformanceService performanceService, string dataDirectory)
    {
        _wallpaperService = wallpaperService;
        _performanceService = performanceService;
        _presetsPath = Path.Combine(dataDirectory, "wallpaper_presets.json");

        var loaded = AtomicJsonStore.LoadWithRecovery<List<WallpaperPresetDefinition>>(_presetsPath);
        if (loaded.Value is not null)
            _presets.AddRange(loaded.Value);

        _wallpaperService.PlaybackStateChanged += OnWallpaperPlaybackStateChanged;
    }

    private void OnWallpaperPlaybackStateChanged(bool paused) => PauseStateChanged?.Invoke(paused);

    /// <summary>
    /// Records the user's current native Windows wallpaper path (read-only) so IK4RUS preserves it
    /// and never overwrites OS wallpaper settings without explicit user action.
    /// </summary>
    public string? SnapshotNativeWindowsWallpaper(string monitorDevice, int monitorIndex = 0)
    {
        string? nativePath = ColorExtractionService.ResolveWindowsWallpaperPath(monitorDevice, monitorIndex);
        lock (_gate) _nativeWallpaperSnapshot[monitorDevice] = nativePath;
        return nativePath;
    }

    public string? GetPreservedNativeWallpaperPath(string monitorDevice)
    {
        lock (_gate)
            return _nativeWallpaperSnapshot.TryGetValue(monitorDevice, out var p) ? p : null;
    }

    /// <summary>
    /// Enforces Section 12 explicit opt-in rule: animated/live wallpapers (Video, AnimatedGif, Slideshow)
    /// MUST NOT activate unless the user explicitly enabled live wallpaper for that monitor.
    /// </summary>
    public static bool CanActivateSurface(MonitorWallpaperConfig config)
    {
        if (config.Kind == WallpaperKind.WindowsNative)
            return false;

        if (config.Kind is WallpaperKind.Video or WallpaperKind.AnimatedGif or WallpaperKind.Slideshow or WallpaperKind.DynamicProcedural)
            return config.UserExplicitlyEnabledLive;

        // Static / TimeOfDay also require explicit selection (non-WindowsNative + valid path)
        return config.UserExplicitlyEnabledLive;
    }

    public WallpaperValidationResult ApplyMonitorConfig(MonitorWallpaperConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.MonitorDevice))
        {
            return new WallpaperValidationResult(false, config.Kind, "NO_MONITOR",
                "Hedef monitör belirtilmedi.",
                "Target monitor not specified.");
        }

        // Preserve read-only native Windows wallpaper snapshot before any override
        lock (_gate)
        {
            if (!_nativeWallpaperSnapshot.ContainsKey(config.MonitorDevice))
                _nativeWallpaperSnapshot[config.MonitorDevice] = ColorExtractionService.ResolveWindowsWallpaperPath(config.MonitorDevice);
        }

        // Enforce live opt-in check for non-native wallpapers
        if (config.Kind != WallpaperKind.WindowsNative && !config.UserExplicitlyEnabledLive)
        {
            return new WallpaperValidationResult(false, config.Kind, "OPT_IN_REQUIRED",
                "Duvar kâğıdı katmanını etkinleştirmek için açık kullanıcı onayı gereklidir (mevcut Windows duvar kâğıdı korunur).",
                "Explicit user opt-in is required before activating wallpaper overlay (native Windows wallpaper remains preserved).");
        }

        var validation = WallpaperMediaValidator.ValidateConfig(config);
        if (!validation.IsValid)
            return validation;

        _wallpaperService.SetMonitorWallpaper(config);
        MonitorWallpaperApplied?.Invoke(config.MonitorDevice, config.Clone());
        return validation;
    }

    public void RestoreMonitorToWindowsNative(string monitorDevice)
    {
        if (string.IsNullOrWhiteSpace(monitorDevice)) return;
        _wallpaperService.RestoreWindowsNative(monitorDevice);
        MonitorWallpaperApplied?.Invoke(monitorDevice, _wallpaperService.GetForMonitor(monitorDevice));
    }

    public static WallpaperTimeSlot ResolveTimeSlot(TimeOnly localTime)
    {
        int hour = localTime.Hour;
        if (hour >= 6 && hour < 12) return WallpaperTimeSlot.Morning;
        if (hour >= 12 && hour < 18) return WallpaperTimeSlot.Afternoon;
        if (hour >= 18 && hour < 22) return WallpaperTimeSlot.Evening;
        return WallpaperTimeSlot.Night;
    }

    public string? ResolveEffectiveImagePath(MonitorWallpaperConfig config, TimeOnly? localTime = null)
    {
        if (config.Kind == WallpaperKind.WindowsNative)
            return GetPreservedNativeWallpaperPath(config.MonitorDevice);

        if (config.Kind == WallpaperKind.StaticImage || config.Kind == WallpaperKind.AnimatedGif || config.Kind == WallpaperKind.Video)
            return config.SourcePath;

        if (config.Kind == WallpaperKind.TimeOfDay)
        {
            var slot = ResolveTimeSlot(localTime ?? TimeOnly.FromDateTime(DateTime.Now));
            if (config.TimeOfDayPaths.TryGetValue(slot.ToString(), out var path) && File.Exists(path))
                return path;
            return config.TimeOfDayPaths.Values.FirstOrDefault(File.Exists);
        }

        if (config.Kind == WallpaperKind.Slideshow)
        {
            var imgs = WallpaperMediaValidator.EnumerateSlideshowImages(config.SourcePath);
            if (imgs.Count == 0) return null;
            lock (_gate)
            {
                int idx = _slideshowIndices.TryGetValue(config.MonitorDevice, out int cur) ? cur % imgs.Count : 0;
                return imgs[idx];
            }
        }

        return null;
    }

    public string? AdvanceSlideshow(MonitorWallpaperConfig config, Random? rng = null)
    {
        if (config.Kind != WallpaperKind.Slideshow) return null;
        var imgs = WallpaperMediaValidator.EnumerateSlideshowImages(config.SourcePath);
        if (imgs.Count == 0) return null;

        lock (_gate)
        {
            int cur = _slideshowIndices.TryGetValue(config.MonitorDevice, out int prev) ? prev : 0;
            int next = config.SlideshowShuffle && imgs.Count > 1
                ? (rng ?? Random.Shared).Next(imgs.Count)
                : (cur + 1) % imgs.Count;
            if (config.SlideshowShuffle && imgs.Count > 1 && next == cur)
                next = (cur + 1) % imgs.Count;
            _slideshowIndices[config.MonitorDevice] = next;
            return imgs[next];
        }
    }

    public async Task<ExtractedColorProfile?> ExtractWallpaperSyncColorsAsync(MonitorWallpaperConfig config, CancellationToken ct = default)
    {
        if (!config.EnableWallpaperSync) return null;
        string? imgPath = ResolveEffectiveImagePath(config);
        if (string.IsNullOrWhiteSpace(imgPath) || !File.Exists(imgPath)) return null;
        string ext = Path.GetExtension(imgPath).ToLowerInvariant();
        if (!WallpaperMediaValidator.SupportedStaticExtensions.Contains(ext) && ext != ".gif")
            return null;

        var profile = await _colorExtractor.ExtractFromImageFileAsync(imgPath, ct);
        if (profile is not null)
            WallpaperSyncColorExtracted?.Invoke(config.MonitorDevice, profile);
        return profile;
    }

    // ==================== PRESETS & PROFILE BINDING ====================

    public IReadOnlyList<WallpaperPresetDefinition> GetPresets()
    {
        lock (_gate) return _presets.ToList();
    }

    public WallpaperPresetDefinition SavePreset(WallpaperPresetDefinition preset)
    {
        if (string.IsNullOrWhiteSpace(preset.Id))
            preset.Id = "wp-" + Guid.NewGuid().ToString("N")[..8];
        if (string.IsNullOrWhiteSpace(preset.Name))
            preset.Name = preset.Id;
        preset.MaxFps = Math.Clamp(preset.MaxFps <= 0 ? 30 : preset.MaxFps, 10, 60);

        lock (_gate)
        {
            int idx = _presets.FindIndex(p => p.Id.Equals(preset.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _presets[idx] = preset;
            else _presets.Add(preset);
            AtomicJsonStore.SaveAtomic(_presetsPath, _presets);
        }
        return preset;
    }

    public bool DeletePreset(string presetId)
    {
        lock (_gate)
        {
            bool removed = _presets.RemoveAll(p => p.Id.Equals(presetId, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) AtomicJsonStore.SaveAtomic(_presetsPath, _presets);
            return removed;
        }
    }

    public WallpaperValidationResult? ApplyProfileWallpaper(string profileId, string targetMonitorDevice, bool userOptedInLive)
    {
        WallpaperPresetDefinition? preset;
        lock (_gate)
        {
            preset = _presets.FirstOrDefault(p =>
                string.Equals(p.BoundProfileId, profileId, StringComparison.OrdinalIgnoreCase));
        }
        if (preset is null) return null;

        var cfg = new MonitorWallpaperConfig
        {
            MonitorDevice = targetMonitorDevice,
            Kind = preset.Kind,
            SourcePath = preset.SourcePath,
            FitMode = preset.FitMode,
            MaxFps = preset.MaxFps,
            AudioMuted = preset.AudioMuted,
            EnableSubtleParallax = preset.EnableSubtleParallax,
            EnableWallpaperSync = preset.EnableWallpaperSync,
            SlideshowIntervalSeconds = preset.SlideshowIntervalSeconds,
            SlideshowShuffle = preset.SlideshowShuffle,
            TimeOfDayPaths = new Dictionary<string, string>(preset.TimeOfDayPaths ?? [], StringComparer.OrdinalIgnoreCase),
            UserExplicitlyEnabledLive = userOptedInLive
        };

        return ApplyMonitorConfig(cfg);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _wallpaperService.PlaybackStateChanged -= OnWallpaperPlaybackStateChanged;
        _colorExtractor.ClearCache();
    }
}
