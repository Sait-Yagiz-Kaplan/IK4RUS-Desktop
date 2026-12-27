using System.Text.Json;

namespace IK4RUS.Desktop.DesignSystem.Themes;

public sealed record ContrastReport(
    double PrimaryTextOnBg,
    double PrimaryTextOnSurface,
    double SecondaryTextOnSurface,
    double AccentOnSurface,
    bool PassesNormalTextWcag,
    IReadOnlyList<string> Warnings);

public sealed record ThemeValidationResult(
    bool IsValid,
    string ErrorMessage,
    ThemeDefinition? SanitizedTheme);

/// <summary>
/// Data-only serializable theme definition (built-in or user custom).
/// Strictly prohibits executable fields or XAML payloads.
/// </summary>
public sealed class ThemeDefinition
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = "pistachio";
    public string Name { get; set; } = "Pistachio";
    public string DisplayNameTr { get; set; } = "Pistachio";
    public string DisplayNameEn { get; set; } = "Pistachio";
    public string DescriptionTr { get; set; } = string.Empty;
    public string DescriptionEn { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }
    public ThemePalette Palette { get; set; } = new();

    public string GetDisplayName(bool isTurkish) =>
        isTurkish
            ? (string.IsNullOrWhiteSpace(DisplayNameTr) ? Name : DisplayNameTr)
            : (string.IsNullOrWhiteSpace(DisplayNameEn) ? Name : DisplayNameEn);

    public string GetDescription(bool isTurkish) =>
        isTurkish ? DescriptionTr : DescriptionEn;

    public ThemeDefinition CloneAsCustom(string newId, string newName) => new()
    {
        SchemaVersion = SchemaVersion,
        Id = newId,
        Name = newName,
        DisplayNameTr = newName,
        DisplayNameEn = newName,
        DescriptionTr = DescriptionTr,
        DescriptionEn = DescriptionEn,
        IsBuiltIn = false,
        Palette = Palette.Clone()
    };

    public ContrastReport EvaluateContrast()
    {
        var p = Palette.Resolve();
        double ptBg = ThemeColorMath.ContrastRatio(p.PrimaryText, p.Background);
        double ptSurf = ThemeColorMath.ContrastRatio(p.PrimaryText, p.Surface);
        double stSurf = ThemeColorMath.ContrastRatio(p.SecondaryText, p.Surface);
        double acSurf = ThemeColorMath.ContrastRatio(p.PrimaryAccent, p.Surface);

        var warnings = new List<string>();
        if (ptBg < 4.5) warnings.Add($"Ana metin / Arka plan kontrastı düşük ({ptBg:F2}:1 < 4.5:1)");
        if (ptSurf < 4.5) warnings.Add($"Ana metin / Yüzey kontrastı düşük ({ptSurf:F2}:1 < 4.5:1)");
        if (stSurf < 4.5) warnings.Add($"İkincil metin / Yüzey kontrastı düşük ({stSurf:F2}:1 < 4.5:1)");
        if (acSurf < 3.0) warnings.Add($"Vurgu rengi / Yüzey ayrımı düşük ({acSurf:F2}:1 < 3.0:1)");

        return new ContrastReport(ptBg, ptSurf, stSurf, acSurf, ptBg >= 4.5 && ptSurf >= 4.5 && stSurf >= 4.5, warnings);
    }
}

/// <summary>
/// Strict allow-list JSON validator for imported and persisted theme files.
/// Rejects malformed JSON, non-hex color strings, XAML/script injection markers, and out-of-range numbers.
/// </summary>
public static class ThemeJsonValidator
{
    private const int MaxJsonLength = 32_768;

    private static readonly HashSet<string> AllowedRootKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "schemaVersion", "id", "name", "displayNameTr", "displayNameEn",
        "descriptionTr", "descriptionEn", "isBuiltIn", "palette"
    };

    private static readonly HashSet<string> AllowedPaletteKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "primaryAccent", "secondaryAccent", "background", "surface", "elevatedSurface",
        "hoverSurface", "pressedSurface", "selectedSurface", "primaryText", "secondaryText",
        "mutedText", "border", "divider", "glow", "shadow", "progress", "visualizer",
        "success", "warning", "error", "borderIntensity", "glowIntensity", "panelOpacity", "cornerRadius",
        "isLightTheme", "oledPureBlackMode", "useGradientAccent", "fontFamilyName", "fontScale",
        "iconStyle", "shadowIntensity", "glassIntensity", "animationStyle"
    };

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public static string Serialize(ThemeDefinition theme) =>
        JsonSerializer.Serialize(theme, SerializerOptions);

    public static ThemeValidationResult ValidateAndParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new(false, "Boş tema verisi", null);

        if (json.Length > MaxJsonLength)
            return new(false, "Tema dosyası çok büyük (> 32 KB)", null);

        // Explicitly reject XAML or script signatures before parsing
        if (json.Contains("<ResourceDictionary", StringComparison.OrdinalIgnoreCase) ||
            json.Contains("x:Class", StringComparison.OrdinalIgnoreCase) ||
            json.Contains("ObjectDataProvider", StringComparison.OrdinalIgnoreCase) ||
            json.Contains("<script", StringComparison.OrdinalIgnoreCase))
        {
            return new(false, "Güvenlik ihlali: Tema dosyası yalnızca renk ve görünüm verisi içerebilir", null);
        }

        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 6
            });

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return new(false, "Geçersiz JSON kök nesnesi", null);

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!AllowedRootKeys.Contains(prop.Name))
                    return new(false, $"Desteklenmeyen alan: '{prop.Name}'", null);
            }

            if (!doc.RootElement.TryGetProperty("palette", out var palEl) &&
                !doc.RootElement.TryGetProperty("Palette", out palEl))
            {
                return new(false, "Palette alanı eksik", null);
            }

            if (palEl.ValueKind != JsonValueKind.Object)
                return new(false, "Palette bir nesne olmalıdır", null);

            foreach (var prop in palEl.EnumerateObject())
            {
                if (!AllowedPaletteKeys.Contains(prop.Name))
                    return new(false, $"Desteklenmeyen palet alanı: '{prop.Name}'", null);
            }

            var parsed = JsonSerializer.Deserialize<ThemeDefinition>(json, SerializerOptions);
            if (parsed is null || parsed.Palette is null)
                return new(false, "Tema ayrıştırılamadı", null);

            // Validate required core hex colors strictly
            string[] requiredHex =
            [
                parsed.Palette.PrimaryAccent,
                parsed.Palette.SecondaryAccent,
                parsed.Palette.Background,
                parsed.Palette.Surface,
                parsed.Palette.PrimaryText
            ];
            foreach (string hex in requiredHex)
            {
                if (!ThemeColorMath.TryParseHex(hex, out _))
                    return new(false, $"Geçersiz HEX renk kodu: '{hex}'", null);
            }

            // Validate every optional color field if provided
            string[] allHex =
            [
                parsed.Palette.ElevatedSurface, parsed.Palette.HoverSurface, parsed.Palette.PressedSurface,
                parsed.Palette.SelectedSurface, parsed.Palette.SecondaryText, parsed.Palette.MutedText,
                parsed.Palette.Border, parsed.Palette.Divider, parsed.Palette.Glow, parsed.Palette.Shadow,
                parsed.Palette.Progress, parsed.Palette.Visualizer, parsed.Palette.Success,
                parsed.Palette.Warning, parsed.Palette.Error
            ];
            foreach (string hex in allHex)
            {
                if (!string.IsNullOrWhiteSpace(hex) && !ThemeColorMath.TryParseHex(hex, out _))
                    return new(false, $"Geçersiz palet HEX rengi: '{hex}'", null);
            }

            string cleanName = SanitizeText(parsed.Name, 40, "Custom Theme");
            string cleanId = SanitizeId(parsed.Id, cleanName);

            parsed.Id = cleanId;
            parsed.Name = cleanName;
            parsed.DisplayNameTr = SanitizeText(parsed.DisplayNameTr, 40, cleanName);
            parsed.DisplayNameEn = SanitizeText(parsed.DisplayNameEn, 40, cleanName);
            parsed.DescriptionTr = SanitizeText(parsed.DescriptionTr, 120, string.Empty);
            parsed.DescriptionEn = SanitizeText(parsed.DescriptionEn, 120, string.Empty);
            parsed.IsBuiltIn = false;
            parsed.SchemaVersion = 2;
            parsed.Palette.BorderIntensity = Math.Clamp(parsed.Palette.BorderIntensity, 0.0, 1.0);
            parsed.Palette.GlowIntensity = Math.Clamp(parsed.Palette.GlowIntensity, 0.0, 1.0);
            parsed.Palette.PanelOpacity = Math.Clamp(parsed.Palette.PanelOpacity <= 0 ? 0.96 : parsed.Palette.PanelOpacity, 0.75, 1.0);
            parsed.Palette.CornerRadius = Math.Clamp(parsed.Palette.CornerRadius <= 0 ? 16.0 : parsed.Palette.CornerRadius, 8.0, 24.0);
            parsed.Palette.FontFamilyName = SanitizeText(parsed.Palette.FontFamilyName, 40, "Inter");
            parsed.Palette.FontScale = Math.Clamp(parsed.Palette.FontScale <= 0 ? 1.0 : parsed.Palette.FontScale, 0.85, 1.25);
            parsed.Palette.IconStyle = parsed.Palette.IconStyle?.Trim() is "Bold" or "Minimal" ? parsed.Palette.IconStyle.Trim() : "Outline";
            parsed.Palette.ShadowIntensity = Math.Clamp(parsed.Palette.ShadowIntensity, 0.0, 1.0);
            parsed.Palette.GlassIntensity = Math.Clamp(parsed.Palette.GlassIntensity, 0.0, 1.0);
            parsed.Palette.AnimationStyle = parsed.Palette.AnimationStyle?.Trim() is "Snappy" or "Fluid" or "Reduced" ? parsed.Palette.AnimationStyle.Trim() : "Balanced";

            return new(true, string.Empty, parsed);
        }
        catch (Exception ex)
        {
            return new(false, $"JSON doğrulama hatası: {ex.Message}", null);
        }
    }

    public static string SanitizeId(string? raw, string fallbackName)
    {
        string source = string.IsNullOrWhiteSpace(raw) ? fallbackName : raw;
        var chars = source.Trim().ToLowerInvariant()
            .Select(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_' ? c : '-')
            .ToArray();
        string cleaned = new string(chars).Trim('-');
        while (cleaned.Contains("--", StringComparison.Ordinal))
            cleaned = cleaned.Replace("--", "-", StringComparison.Ordinal);
        if (cleaned.Length > 36) cleaned = cleaned[..36];
        return string.IsNullOrEmpty(cleaned) ? $"custom-{Guid.NewGuid().ToString("N")[..8]}" : cleaned;
    }

    private static string SanitizeText(string? raw, int maxLen, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string trimmed = raw.Trim().Replace("\r", " ").Replace("\n", " ");
        return trimmed.Length > maxLen ? trimmed[..maxLen] : trimmed;
    }
}
