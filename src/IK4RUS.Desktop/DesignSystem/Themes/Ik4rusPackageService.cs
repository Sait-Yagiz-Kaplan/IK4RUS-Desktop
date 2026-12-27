using System.IO;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.Profiles;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.DesignSystem.Themes;

public enum Ik4rusPackageKind
{
    Unknown,
    Theme,           // .iktheme
    Layout,          // .iklayout
    Profile,         // .ikprofile
    VisualizerPreset // .ikpreset
}

public sealed record Ik4rusPackageValidationResult(
    bool IsValid,
    Ik4rusPackageKind Kind,
    string ErrorCode,
    string Message,
    string? ImportedId = null);

/// <summary>
/// Unified safe data-only package service for all 4 IK4RUS V1.0 package formats (Section 13 / REQ-13-03):
///   .iktheme   — Theme Studio 2.0 theme definition
///   .iklayout  — Desktop Canvas widget layout
///   .ikprofile — Smart Profile definition & triggers
///   .ikpreset  — Visualizer Studio preset
/// Enforces strict extension, file size, path traversal, executable extension, and XAML/script injection guards.
/// Strictly zero code, DLL, or script execution.
/// </summary>
public static class Ik4rusPackageService
{
    public const int MaxThemeBytes = 256 * 1024;
    public const int MaxProfileBytes = 256 * 1024;
    public const int MaxPresetBytes = 256 * 1024;
    public const int MaxLayoutBytes = 2 * 1024 * 1024;

    private static readonly string[] ForbiddenPayloadMarkers =
    [
        "<ResourceDictionary",
        "x:Class",
        "ObjectDataProvider",
        "MethodParameters",
        "<script",
        "javascript:",
        "powershell",
        "cmd.exe",
        "Assembly.Load",
        "Process.Start",
        ".dll\"",
        ".exe\"",
        ".ps1\"",
        ".bat\"",
        ".vbs\""
    ];

    public static Ik4rusPackageKind DetectKindFromPath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return Ik4rusPackageKind.Unknown;
        return Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".iktheme" => Ik4rusPackageKind.Theme,
            ".iklayout" => Ik4rusPackageKind.Layout,
            ".ikprofile" => Ik4rusPackageKind.Profile,
            ".ikpreset" => Ik4rusPackageKind.VisualizerPreset,
            _ => Ik4rusPackageKind.Unknown
        };
    }

    public static bool IsSafePackagePath(string? filePath, out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            reason = "Dosya yolu boş.";
            return false;
        }

        if (filePath.Contains("..", StringComparison.Ordinal) ||
            filePath.StartsWith(@"\\", StringComparison.Ordinal) ||
            filePath.IndexOfAny(['<', '>', '|', '"', '*', '?']) >= 0)
        {
            reason = "Güvenlik ihlali: geçersiz veya ağ/traversal yolu reddedildi.";
            return false;
        }

        if (DetectKindFromPath(filePath) == Ik4rusPackageKind.Unknown)
        {
            reason = "Desteklenmeyen paket uzantısı (yalnızca .iktheme, .iklayout, .ikprofile, .ikpreset).";
            return false;
        }

        return true;
    }

    public static Ik4rusPackageValidationResult ValidateRawPayload(Ik4rusPackageKind kind, string? json)
    {
        if (kind == Ik4rusPackageKind.Unknown)
            return new(false, kind, "UNKNOWN_KIND", "Desteklenmeyen paket türü.");

        if (string.IsNullOrWhiteSpace(json))
            return new(false, kind, "EMPTY_PAYLOAD", "Paket içeriği boş.");

        int maxBytes = kind == Ik4rusPackageKind.Layout ? MaxLayoutBytes : MaxThemeBytes;
        if (System.Text.Encoding.UTF8.GetByteCount(json) > maxBytes)
            return new(false, kind, "PAYLOAD_TOO_LARGE", $"Paket boyutu üst sınırı aşıyor ({maxBytes / 1024} KB).");

        foreach (string marker in ForbiddenPayloadMarkers)
        {
            if (json.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return new(false, kind, "SECURITY_REJECTED", $"Güvenlik ihlali: pakette izin verilmeyen içerik tespit edildi ({marker}).");
        }

        return new(true, kind, "OK", "Paket ön doğrulaması geçti.");
    }

    public static Ik4rusPackageValidationResult ImportPackageFile(string filePath, Ik4rusServiceHub hub)
    {
        if (!IsSafePackagePath(filePath, out string pathErr))
            return new(false, Ik4rusPackageKind.Unknown, "UNSAFE_PATH", pathErr);

        var kind = DetectKindFromPath(filePath);
        if (!File.Exists(filePath))
            return new(false, kind, "FILE_NOT_FOUND", "Paket dosyası bulunamadı.");

        var fi = new FileInfo(filePath);
        int maxBytes = kind == Ik4rusPackageKind.Layout ? MaxLayoutBytes : MaxThemeBytes;
        if (fi.Length == 0 || fi.Length > maxBytes)
            return new(false, kind, "INVALID_SIZE", $"Paket boyutu geçersiz ({fi.Length} bayt).");

        string json;
        try { json = File.ReadAllText(filePath); }
        catch (Exception ex) { return new(false, kind, "READ_ERROR", $"Paket okunamadı: {ex.Message}"); }

        var pre = ValidateRawPayload(kind, json);
        if (!pre.IsValid) return pre;

        switch (kind)
        {
            case Ik4rusPackageKind.Theme:
            {
                var res = hub.ThemeManager.Repository.ImportFromJson(json);
                return res.IsValid && res.SanitizedTheme is not null
                    ? new(true, kind, "OK", $"Tema içe aktarıldı: {res.SanitizedTheme.Name}", res.SanitizedTheme.Id)
                    : new(false, kind, "THEME_INVALID", res.ErrorMessage);
            }
            case Ik4rusPackageKind.Layout:
            {
                var (ok, layout, err) = hub.WidgetLayout.ImportLayoutPackage(filePath);
                return ok && layout is not null
                    ? new(true, kind, "OK", $"Düzen içe aktarıldı: {layout.Name}", layout.LayoutId)
                    : new(false, kind, "LAYOUT_INVALID", err ?? "Geçersiz .iklayout");
            }
            case Ik4rusPackageKind.Profile:
            {
                var res = hub.ProfileAutomation.ImportIkProfilePackage(json);
                return res.Success && res.Profile is not null
                    ? new(true, kind, "OK", $"Profil içe aktarıldı: {res.Profile.NameTr}", res.Profile.Id)
                    : new(false, kind, "PROFILE_INVALID", res.Message);
            }
            case Ik4rusPackageKind.VisualizerPreset:
            {
                var res = hub.VisualizerPresets.ImportIkPresetJson(json);
                return res.Success && res.Preset is not null
                    ? new(true, kind, "OK", $"Visualizer preset içe aktarıldı: {res.Preset.Name}", res.Preset.Id)
                    : new(false, kind, "PRESET_INVALID", res.Message);
            }
            default:
                return new(false, kind, "UNKNOWN_KIND", "Desteklenmeyen paket.");
        }
    }

    public static Ik4rusPackageValidationResult ExportPackageFile(Ik4rusPackageKind kind, string entityId, string destinationPath, Ik4rusServiceHub hub)
    {
        if (!IsSafePackagePath(destinationPath, out string pathErr))
            return new(false, kind, "UNSAFE_PATH", pathErr);
        if (DetectKindFromPath(destinationPath) != kind)
            return new(false, kind, "EXTENSION_MISMATCH", "Hedef dosya uzantısı paket türüyle eşleşmiyor.");

        string json;
        switch (kind)
        {
            case Ik4rusPackageKind.Theme:
                json = hub.ThemeManager.Repository.ExportToJson(entityId);
                break;
            case Ik4rusPackageKind.Layout:
                return hub.WidgetLayout.ExportLayoutPackage(entityId, destinationPath)
                    ? new(true, kind, "OK", $"Paket dışa aktarıldı: {Path.GetFileName(destinationPath)}", entityId)
                    : new(false, kind, "LAYOUT_NOT_FOUND", $"Düzen bulunamadı: {entityId}");
            case Ik4rusPackageKind.Profile:
            {
                var prof = hub.Profiles.GetAllProfiles().FirstOrDefault(p => p.Id.Equals(entityId, StringComparison.OrdinalIgnoreCase));
                if (prof is null)
                    return new(false, kind, "PROFILE_NOT_FOUND", $"Profil bulunamadı: {entityId}");
                json = SmartProfileAutomationEngine.ExportIkProfilePackage(prof, hub.ProfileAutomation.GetRules().Where(r => r.TargetProfileId.Equals(prof.Id, StringComparison.OrdinalIgnoreCase)));
                break;
            }
            case Ik4rusPackageKind.VisualizerPreset:
                json = hub.VisualizerPresets.ExportIkPresetJson(entityId);
                break;
            default:
                return new(false, kind, "UNKNOWN_KIND", "Desteklenmeyen paket türü.");
        }

        string? dir = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(destinationPath, json);
        return new(true, kind, "OK", $"Paket dışa aktarıldı: {Path.GetFileName(destinationPath)}", entityId);
    }
}
