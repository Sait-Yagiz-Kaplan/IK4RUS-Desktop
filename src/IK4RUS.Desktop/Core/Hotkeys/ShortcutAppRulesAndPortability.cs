using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.Gaming;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Core.Hotkeys;

public sealed class ShortcutAppRule
{
    public string Id { get; set; } = "sar-" + Guid.NewGuid().ToString("N")[..8];
    public string ProcessName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public bool DisableAllGlobalHotkeys { get; set; } = false;
    public List<string> DisabledShortcutIds { get; set; } = [];
    public bool SuspendPointerTriggers { get; set; } = false;
    public string Notes { get; set; } = string.Empty;

    public ShortcutAppRule DeepClone() => new()
    {
        Id = Id,
        ProcessName = ProcessName,
        DisplayName = DisplayName,
        Enabled = Enabled,
        DisableAllGlobalHotkeys = DisableAllGlobalHotkeys,
        DisabledShortcutIds = [.. DisabledShortcutIds],
        SuspendPointerTriggers = SuspendPointerTriggers,
        Notes = Notes
    };
}

public sealed class ShortcutAppRulesDocument
{
    public int FormatVersion { get; set; } = 1;
    public bool SuppressGlobalHotkeysInGamingMode { get; set; } = false; // Strictly opt-in OFF by default
    public List<ShortcutAppRule> Rules { get; set; } = [];
}

/// <summary>
/// Manages opt-in per-application shortcut disable rules and Gaming Mode global hotkey suppression.
/// Guarantees:
/// - Zero rules active by default (never silently changes existing user shortcut behavior).
/// - Built-in compatibility presets (VS Code, Browsers, Discord, Steam, PowerToys) are strictly opt-in templates.
/// - Atomic JSON persistence with recovery.
/// </summary>
public sealed class ShortcutAppRulesService
{
    public const int MaxRules = 64;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private ShortcutAppRulesDocument _doc = new();

    public event Action? RulesChanged;

    public ShortcutAppRulesService(string dataDirectory)
    {
        _storePath = Path.Combine(dataDirectory, "shortcut_rules.json");
        Load();
    }

    public bool SuppressGlobalHotkeysInGamingMode
    {
        get { lock (_gate) return _doc.SuppressGlobalHotkeysInGamingMode; }
    }

    public ShortcutAppRulesDocument GetDocumentSnapshot()
    {
        lock (_gate)
        {
            return new ShortcutAppRulesDocument
            {
                FormatVersion = _doc.FormatVersion,
                SuppressGlobalHotkeysInGamingMode = _doc.SuppressGlobalHotkeysInGamingMode,
                Rules = _doc.Rules.Select(r => r.DeepClone()).ToList()
            };
        }
    }

    public void SetSuppressGlobalHotkeysInGamingMode(bool suppress)
    {
        lock (_gate)
        {
            if (_doc.SuppressGlobalHotkeysInGamingMode == suppress) return;
            _doc.SuppressGlobalHotkeysInGamingMode = suppress;
            SaveLocked();
        }
        RulesChanged?.Invoke();
    }

    public bool UpsertRule(ShortcutAppRule rule)
    {
        if (rule is null) return false;
        string normProc = GamingModeClassifier.NormalizeProcessName(rule.ProcessName);
        if (string.IsNullOrWhiteSpace(normProc)) return false;

        lock (_gate)
        {
            var clean = rule.DeepClone();
            clean.ProcessName = normProc;
            clean.DisplayName = string.IsNullOrWhiteSpace(clean.DisplayName) ? normProc : clean.DisplayName.Trim();
            clean.DisabledShortcutIds = clean.DisabledShortcutIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            int idx = _doc.Rules.FindIndex(r => r.Id.Equals(clean.Id, StringComparison.OrdinalIgnoreCase) ||
                                                r.ProcessName.Equals(clean.ProcessName, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _doc.Rules[idx] = clean;
            }
            else
            {
                if (_doc.Rules.Count >= MaxRules) return false;
                _doc.Rules.Add(clean);
            }

            SaveLocked();
        }

        RulesChanged?.Invoke();
        return true;
    }

    public bool RemoveRule(string idOrProcess)
    {
        if (string.IsNullOrWhiteSpace(idOrProcess)) return false;
        string norm = GamingModeClassifier.NormalizeProcessName(idOrProcess);
        bool removed;
        lock (_gate)
        {
            removed = _doc.Rules.RemoveAll(r =>
                r.Id.Equals(idOrProcess, StringComparison.OrdinalIgnoreCase) ||
                r.ProcessName.Equals(norm, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) SaveLocked();
        }
        if (removed) RulesChanged?.Invoke();
        return removed;
    }

    public bool ShouldSuppressShortcut(string shortcutId, string? foregroundProcessName, bool isGamingModeActive, out string? reason)
    {
        reason = null;
        lock (_gate)
        {
            if (isGamingModeActive && _doc.SuppressGlobalHotkeysInGamingMode)
            {
                reason = "GamingModeActive";
                return true;
            }

            string normProc = GamingModeClassifier.NormalizeProcessName(foregroundProcessName);
            if (string.IsNullOrEmpty(normProc)) return false;

            var rule = _doc.Rules.FirstOrDefault(r =>
                r.Enabled && r.ProcessName.Equals(normProc, StringComparison.OrdinalIgnoreCase));
            if (rule is null) return false;

            if (rule.DisableAllGlobalHotkeys)
            {
                reason = $"AppRule({rule.ProcessName}:All)";
                return true;
            }

            if (rule.DisabledShortcutIds.Contains(shortcutId, StringComparer.OrdinalIgnoreCase))
            {
                reason = $"AppRule({rule.ProcessName}:{shortcutId})";
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Strictly opt-in recommended compatibility rule templates (never auto-applied without explicit user click).
    /// Based on documented common shortcut collisions — does NOT claim live inspection of installed external apps.
    /// </summary>
    public static IReadOnlyList<ShortcutAppRule> GetRecommendedOptInPresets() =>
    [
        new ShortcutAppRule
        {
            Id = "preset-vscode",
            ProcessName = "code",
            DisplayName = "VS Code (View / Explorer / Wrap safe)",
            Enabled = true,
            DisableAllGlobalHotkeys = false,
            DisabledShortcutIds = ["global.clipboard", "global.reposition_core", "global.workspaces"],
            SuspendPointerTriggers = false,
            Notes = "Avoids Alt+V (View menu), Alt+Shift+R (Reveal in Explorer), and Alt+Shift+W extension overlaps."
        },
        new ShortcutAppRule
        {
            Id = "preset-chrome",
            ProcessName = "chrome",
            DisplayName = "Google Chrome (Browser safe)",
            Enabled = true,
            DisableAllGlobalHotkeys = false,
            DisabledShortcutIds = ["global.clipboard"],
            SuspendPointerTriggers = false,
            Notes = "Preserves Alt+V menu and avoids browser mouse-button conflicts."
        },
        new ShortcutAppRule
        {
            Id = "preset-discord",
            ProcessName = "discord",
            DisplayName = "Discord (Voice & Overlay safe)",
            Enabled = true,
            DisableAllGlobalHotkeys = false,
            DisabledShortcutIds = ["global.instant_replay", "global.notification_hub"],
            SuspendPointerTriggers = false,
            Notes = "Reduces accidental triggers during voice/push-to-talk sessions."
        },
        new ShortcutAppRule
        {
            Id = "preset-steam",
            ProcessName = "steam",
            DisplayName = "Steam Client / Overlay safe",
            Enabled = true,
            DisableAllGlobalHotkeys = false,
            DisabledShortcutIds = ["global.app_switcher", "global.instant_replay"],
            SuspendPointerTriggers = true,
            Notes = "Suspends pointer triggers and overlay-adjacent shortcuts in Steam."
        },
        new ShortcutAppRule
        {
            Id = "preset-powertoys",
            ProcessName = "PowerToys",
            DisplayName = "Microsoft PowerToys (Alt+Space coexistence)",
            Enabled = true,
            DisableAllGlobalHotkeys = false,
            DisabledShortcutIds = ["global.command_space", "global.control_center"],
            SuspendPointerTriggers = false,
            Notes = "Avoids Alt+Space / Ctrl+Alt+Space overlap when PowerToys Run / Command Palette is foreground."
        }
    ];

    private void Load()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<ShortcutAppRulesDocument>(_storePath, JsonOpts);
            if (res.Value is not null)
            {
                _doc = res.Value;
                _doc.Rules ??= [];
            }
        }
    }

    private void SaveLocked()
    {
        try
        {
            AtomicJsonStore.SaveAtomic(_storePath, _doc, JsonOpts);
        }
        catch { }
    }
}

public sealed class ShortcutProfileDocument
{
    public const string CurrentSchema = "ik4rus.shortcuts.profile.v1";
    public string Schema { get; set; } = CurrentSchema;
    public int FormatVersion { get; set; } = 1;
    public DateTime ExportedUtc { get; set; } = DateTime.UtcNow;
    public Dictionary<string, ShortcutProfileEntry> GlobalShortcuts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool? SuppressGlobalHotkeysInGamingMode { get; set; }
    public List<ShortcutAppRule> AppRules { get; set; } = [];
}

public sealed class ShortcutProfileEntry
{
    public string Modifiers { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
}

public sealed record ShortcutImportDiffItem(
    string SlotId,
    string CurrentChord,
    string IncomingChord,
    bool CurrentEnabled,
    bool IncomingEnabled,
    string ChangeKind); // Unchanged | Changed | Disabled | Cleared

public sealed record ShortcutProfileImportPlan(
    bool IsValid,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<ShortcutImportDiffItem> Diffs,
    ShortcutProfileDocument? ValidatedDocument);

/// <summary>
/// Strict data-only JSON import/export with mandatory Dry-Run validation and zero silent overwrites.
/// Rejects executable payloads, oversized files, invalid chords, internal duplicates, and hard-reserved OS combos.
/// </summary>
public static class ShortcutProfilePortability
{
    public const int MaxImportBytes = 256 * 1024;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string ExportToJson(AppSettings settings, ShortcutAppRulesService? appRules = null)
    {
        var doc = new ShortcutProfileDocument
        {
            Schema = ShortcutProfileDocument.CurrentSchema,
            FormatVersion = 1,
            ExportedUtc = DateTime.UtcNow,
            SuppressGlobalHotkeysInGamingMode = appRules?.SuppressGlobalHotkeysInGamingMode ?? settings.SuppressGlobalHotkeysInGamingMode,
            AppRules = appRules?.GetDocumentSnapshot().Rules ?? []
        };

        foreach (var slot in ShortcutCatalogFactory.GlobalSlots)
        {
            bool disabledExplicit = settings.DisabledGlobalShortcutIds?.Contains(slot.Id) == true;
            doc.GlobalShortcuts[slot.Id] = new ShortcutProfileEntry
            {
                Modifiers = slot.GetModifiers(settings),
                Key = slot.GetKey(settings),
                Enabled = !disabledExplicit
            };
        }

        return JsonSerializer.Serialize(doc, JsonOpts);
    }

    /// <summary>
    /// Validates an incoming JSON profile and computes an exact diff WITHOUT mutating AppSettings or rules.
    /// </summary>
    public static ShortcutProfileImportPlan DryRunImport(
        string json,
        AppSettings currentSettings,
        KeyboardLayoutFamily layout = KeyboardLayoutFamily.AutoDetect,
        IHotkeyAvailabilityProbe? osProbe = null)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var diffs = new List<ShortcutImportDiffItem>();

        if (string.IsNullOrWhiteSpace(json))
            return new(false, ["Empty JSON payload."], warnings, diffs, null);

        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxImportBytes)
            return new(false, [$"Profile exceeds maximum safe size ({MaxImportBytes} bytes)."], warnings, diffs, null);

        // Reject obvious script/code injection markers in data-only profile
        if (json.Contains("<script", StringComparison.OrdinalIgnoreCase) ||
            json.Contains("powershell", StringComparison.OrdinalIgnoreCase) ||
            json.Contains("cmd.exe", StringComparison.OrdinalIgnoreCase))
        {
            return new(false, ["Rejected: profile contains disallowed executable/script token."], warnings, diffs, null);
        }

        ShortcutProfileDocument? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<ShortcutProfileDocument>(json, JsonOpts);
        }
        catch (Exception ex)
        {
            return new(false, [$"Invalid JSON syntax: {ex.Message}"], warnings, diffs, null);
        }

        if (parsed is null)
            return new(false, ["Could not parse shortcut profile document."], warnings, diffs, null);

        if (!string.Equals(parsed.Schema, ShortcutProfileDocument.CurrentSchema, StringComparison.Ordinal))
            errors.Add($"Unsupported schema '{parsed.Schema}'; expected '{ShortcutProfileDocument.CurrentSchema}'.");

        if (parsed.FormatVersion != 1)
            errors.Add($"Unsupported FormatVersion '{parsed.FormatVersion}'; expected 1.");

        parsed.GlobalShortcuts ??= new(StringComparer.OrdinalIgnoreCase);
        parsed.AppRules ??= [];

        if (parsed.AppRules.Count > ShortcutAppRulesService.MaxRules)
            errors.Add($"Too many AppRules ({parsed.AppRules.Count} > {ShortcutAppRulesService.MaxRules}).");

        // Validate every shortcut slot & detect internal duplicates in the incoming profile
        var cleanDoc = new ShortcutProfileDocument
        {
            Schema = ShortcutProfileDocument.CurrentSchema,
            FormatVersion = 1,
            ExportedUtc = parsed.ExportedUtc,
            SuppressGlobalHotkeysInGamingMode = parsed.SuppressGlobalHotkeysInGamingMode
        };

        var seenNormalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var kv in parsed.GlobalShortcuts)
        {
            var slot = ShortcutCatalogFactory.FindGlobalSlot(kv.Key);
            if (slot is null)
            {
                warnings.Add($"Unknown shortcut ID ignored: '{kv.Key}'.");
                continue;
            }

            var entry = kv.Value ?? new ShortcutProfileEntry();
            if (!ShortcutChord.TryParse(entry.Modifiers, entry.Key, out var chord))
            {
                errors.Add($"Invalid chord for '{slot.Id}': '{entry.Modifiers}+{entry.Key}'.");
                continue;
            }

            if (entry.Enabled && !chord.IsEmpty)
            {
                if (ShortcutConflictEvaluator.IsHardReservedWindowsCombo(chord))
                    errors.Add($"Refused Windows reserved shortcut for '{slot.Id}': {chord.DisplayLabel}.");

                var layoutNote = chord.AnalyzeLayoutSemantics(layout, isGlobalShortcut: true);
                if (layoutNote.IsSingleKeyGlobalRisk)
                    errors.Add($"Refused unsafe single-key global shortcut for '{slot.Id}': {chord.DisplayLabel}.");
                else if (layoutNote.HasCaution)
                    warnings.Add($"{slot.Id} ({chord.DisplayLabel}): {layoutNote.SummaryEn}");

                if (seenNormalized.TryGetValue(chord.NormalizedId, out string? otherId))
                    errors.Add($"Duplicate binding in profile: '{slot.Id}' and '{otherId}' both use {chord.DisplayLabel}.");
                else
                    seenNormalized[chord.NormalizedId] = slot.Id;

                if (osProbe is not null)
                {
                    var probe = osProbe.Probe(chord);
                    if (probe.Outcome == HotkeyProbeOutcome.Occupied)
                        warnings.Add($"{slot.Id} ({chord.DisplayLabel}): Currently occupied in OS RegisterHotKey table (1409).");
                    else if (probe.Outcome == HotkeyProbeOutcome.AccessDeniedOrSandbox)
                        warnings.Add($"{slot.Id} ({chord.DisplayLabel}): OS probe unavailable (Win32 error 5).");
                }
            }

            cleanDoc.GlobalShortcuts[slot.Id] = new ShortcutProfileEntry
            {
                Modifiers = chord.ModifiersString,
                Key = chord.CanonicalKey,
                Enabled = entry.Enabled
            };

            // Compute exact diff against currentSettings without modifying it
            ShortcutChord.TryParse(slot.GetModifiers(currentSettings), slot.GetKey(currentSettings), out var curChord);
            bool curEnabled = currentSettings.DisabledGlobalShortcutIds?.Contains(slot.Id) != true && !curChord.IsEmpty;
            bool incEnabled = entry.Enabled && !chord.IsEmpty;

            string changeKind;
            if (string.Equals(curChord.NormalizedId, chord.NormalizedId, StringComparison.OrdinalIgnoreCase) && curEnabled == incEnabled)
                changeKind = "Unchanged";
            else if (chord.IsEmpty)
                changeKind = "Cleared";
            else if (!incEnabled)
                changeKind = "Disabled";
            else
                changeKind = "Changed";

            diffs.Add(new ShortcutImportDiffItem(
                slot.Id,
                curChord.DisplayLabel,
                chord.DisplayLabel,
                curEnabled,
                incEnabled,
                changeKind));
        }

        // Validate app rules strictly (process names only; zero paths/arguments/commands)
        foreach (var r in parsed.AppRules)
        {
            if (r is null) continue;
            string proc = GamingModeClassifier.NormalizeProcessName(r.ProcessName);
            if (string.IsNullOrWhiteSpace(proc) || proc.Length > 64 || proc.Contains('/') || proc.Contains('\\') || proc.Contains(':'))
            {
                errors.Add($"Invalid AppRule process name: '{r.ProcessName}'.");
                continue;
            }
            var cloned = r.DeepClone();
            cloned.ProcessName = proc;
            cloned.DisabledShortcutIds = cloned.DisabledShortcutIds
                .Where(id => ShortcutCatalogFactory.FindGlobalSlot(id) is not null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            cleanDoc.AppRules.Add(cloned);
        }

        return new ShortcutProfileImportPlan(
            IsValid: errors.Count == 0,
            Errors: errors,
            Warnings: warnings,
            Diffs: diffs,
            ValidatedDocument: errors.Count == 0 ? cleanDoc : null);
    }

    /// <summary>
    /// Applies a previously validated Dry-Run import plan ONLY when explicitly approved by the user.
    /// </summary>
    public static bool ApplyApprovedImport(
        ShortcutProfileImportPlan plan,
        AppSettings targetSettings,
        ShortcutAppRulesService? targetAppRules = null)
    {
        if (plan is null || !plan.IsValid || plan.ValidatedDocument is null)
            return false;

        targetSettings.DisabledGlobalShortcutIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var kv in plan.ValidatedDocument.GlobalShortcuts)
        {
            var slot = ShortcutCatalogFactory.FindGlobalSlot(kv.Key);
            if (slot is null) continue;
            slot.SetBinding(targetSettings, kv.Value.Modifiers, kv.Value.Key);
            if (kv.Value.Enabled)
                targetSettings.DisabledGlobalShortcutIds.Remove(slot.Id);
            else
                targetSettings.DisabledGlobalShortcutIds.Add(slot.Id);
        }

        if (plan.ValidatedDocument.SuppressGlobalHotkeysInGamingMode.HasValue)
        {
            targetSettings.SuppressGlobalHotkeysInGamingMode = plan.ValidatedDocument.SuppressGlobalHotkeysInGamingMode.Value;
            targetAppRules?.SetSuppressGlobalHotkeysInGamingMode(plan.ValidatedDocument.SuppressGlobalHotkeysInGamingMode.Value);
        }

        if (targetAppRules is not null)
        {
            foreach (var rule in plan.ValidatedDocument.AppRules)
                targetAppRules.UpsertRule(rule);
        }

        return true;
    }
}
