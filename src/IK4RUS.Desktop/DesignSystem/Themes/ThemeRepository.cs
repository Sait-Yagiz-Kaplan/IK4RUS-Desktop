using System.IO;

namespace IK4RUS.Desktop.DesignSystem.Themes;

/// <summary>
/// Manages built-in (10) and user custom themes stored strictly as validated JSON files
/// inside &lt;DataDirectory&gt;\themes\. Handles save, duplicate, rename, delete, reset, import, and export.
/// </summary>
public sealed class ThemeRepository
{
    private readonly object _sync = new();
    private readonly List<ThemeDefinition> _customThemes = [];

    public string ThemesDirectory { get; }

    public ThemeRepository(string dataDirectory)
    {
        ThemesDirectory = Path.Combine(dataDirectory, "themes");
        LoadCustomThemes();
    }

    public IReadOnlyList<ThemeDefinition> GetAllThemes()
    {
        lock (_sync)
        {
            var list = new List<ThemeDefinition>(BuiltInThemes.All.Count + _customThemes.Count);
            list.AddRange(BuiltInThemes.All);
            list.AddRange(_customThemes);
            return list;
        }
    }

    public IReadOnlyList<ThemeDefinition> GetCustomThemes()
    {
        lock (_sync)
        {
            return _customThemes.ToList();
        }
    }

    public ThemeDefinition? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var builtIn = BuiltInThemes.FindById(id);
        if (builtIn is not null) return builtIn;

        lock (_sync)
        {
            return _customThemes.FirstOrDefault(t =>
                string.Equals(t.Id, id.Trim(), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.Name, id.Trim(), StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// Resolves a theme by ID or safely recovers to default Pistachio if missing/corrupted.
    /// </summary>
    public ThemeDefinition ResolveOrFallback(string? id) => FindById(id) ?? BuiltInThemes.Default;

    public void LoadCustomThemes()
    {
        lock (_sync)
        {
            _customThemes.Clear();
            if (!Directory.Exists(ThemesDirectory)) return;

            var files = Directory.EnumerateFiles(ThemesDirectory, "*.json")
                .Concat(Directory.EnumerateFiles(ThemesDirectory, "*.iktheme"));
            foreach (string file in files)
            {
                try
                {
                    string json = File.ReadAllText(file);
                    var validation = ThemeJsonValidator.ValidateAndParseJson(json);
                    if (validation.IsValid && validation.SanitizedTheme is not null)
                    {
                        var theme = validation.SanitizedTheme;
                        if (BuiltInThemes.FindById(theme.Id) is not null)
                            theme.Id = $"custom-{theme.Id}";
                        if (_customThemes.All(t => !string.Equals(t.Id, theme.Id, StringComparison.OrdinalIgnoreCase)))
                            _customThemes.Add(theme);
                    }
                }
                catch
                {
                    // Corrupted custom theme file is safely skipped without crashing the app
                }
            }
        }
    }

    public ThemeDefinition SaveCustomTheme(ThemeDefinition theme)
    {
        if (theme is null) throw new ArgumentNullException(nameof(theme));
        string json = ThemeJsonValidator.Serialize(theme);
        var check = ThemeJsonValidator.ValidateAndParseJson(json);
        if (!check.IsValid || check.SanitizedTheme is null)
            throw new InvalidOperationException(check.ErrorMessage);

        var clean = check.SanitizedTheme;
        if (BuiltInThemes.FindById(clean.Id) is not null)
            clean.Id = $"custom-{clean.Id}";

        lock (_sync)
        {
            Directory.CreateDirectory(ThemesDirectory);
            string path = GetThemeFilePath(clean.Id);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, ThemeJsonValidator.Serialize(clean));
            File.Move(tmp, path, overwrite: true);

            int idx = _customThemes.FindIndex(t => string.Equals(t.Id, clean.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _customThemes[idx] = clean;
            else _customThemes.Add(clean);
        }

        return clean;
    }

    public ThemeDefinition DuplicateTheme(string sourceId, string newName)
    {
        var source = ResolveOrFallback(sourceId);
        string baseId = ThemeJsonValidator.SanitizeId(newName, "custom-theme");
        string candidateId = baseId;
        int n = 2;
        while (FindById(candidateId) is not null)
        {
            candidateId = $"{baseId}-{n++}";
        }

        var copy = source.CloneAsCustom(candidateId, string.IsNullOrWhiteSpace(newName) ? $"{source.Name} Copy" : newName.Trim());
        return SaveCustomTheme(copy);
    }

    public bool RenameCustomTheme(string id, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return false;
        lock (_sync)
        {
            var theme = _customThemes.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
            if (theme is null || theme.IsBuiltIn) return false;

            string trimmed = newName.Trim();
            if (trimmed.Length > 40) trimmed = trimmed[..40];
            theme.Name = trimmed;
            theme.DisplayNameTr = trimmed;
            theme.DisplayNameEn = trimmed;
            SaveCustomTheme(theme);
            return true;
        }
    }

    public bool DeleteCustomTheme(string id)
    {
        lock (_sync)
        {
            int idx = _customThemes.FindIndex(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return false;
            var removed = _customThemes[idx];
            _customThemes.RemoveAt(idx);

            try
            {
                string path = GetThemeFilePath(removed.Id);
                if (File.Exists(path)) File.Delete(path);
            }
            catch { }
            return true;
        }
    }

    public ThemeValidationResult ImportFromJson(string json)
    {
        string normalizedJson = TryUnwrapThemePackageEnvelope(json) ?? json;
        var res = ThemeJsonValidator.ValidateAndParseJson(normalizedJson);
        if (!res.IsValid || res.SanitizedTheme is null)
            return res;

        var theme = res.SanitizedTheme;
        if (BuiltInThemes.FindById(theme.Id) is not null)
            theme.Id = $"imported-{theme.Id}";

        var saved = SaveCustomTheme(theme);
        return new(true, string.Empty, saved);
    }

    private static string? TryUnwrapThemePackageEnvelope(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > 32_768) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json, new System.Text.Json.JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
                MaxDepth = 8
            });
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty("kind", out var kindEl) &&
                !doc.RootElement.TryGetProperty("Kind", out kindEl))
                return null;
            if (!string.Equals(kindEl.GetString(), "theme", StringComparison.OrdinalIgnoreCase))
                return null;
            if ((doc.RootElement.TryGetProperty("payload", out var payloadEl) ||
                 doc.RootElement.TryGetProperty("Payload", out payloadEl)) &&
                payloadEl.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                return payloadEl.GetRawText();
            }
        }
        catch { }
        return null;
    }

    public ThemeValidationResult ImportFromFile(string filePath)
    {
        if (!File.Exists(filePath))
            return new(false, "Dosya bulunamadı", null);
        return ImportFromJson(File.ReadAllText(filePath));
    }

    public string ExportToJson(string id)
    {
        var theme = ResolveOrFallback(id);
        return ThemeJsonValidator.Serialize(theme);
    }

    public void ExportToFile(string id, string destinationPath)
    {
        string json = ExportToJson(id);
        string? dir = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(destinationPath, json);
    }

    private string GetThemeFilePath(string safeId) =>
        Path.Combine(ThemesDirectory, $"{ThemeJsonValidator.SanitizeId(safeId, "custom")}.json");
}
