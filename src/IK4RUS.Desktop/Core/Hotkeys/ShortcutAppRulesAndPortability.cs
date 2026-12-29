using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.Corners;
using IK4RUS.Desktop.Core.Gaming;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Spotlight;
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
    public string BoundProfileId { get; set; } = string.Empty;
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
        BoundProfileId = BoundProfileId,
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
            clean.BoundProfileId = NormalizeProfileId(clean.BoundProfileId);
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

    public bool ToggleRuleEnabled(string idOrProcess, out bool isNowEnabled)
    {
        isNowEnabled = false;
        if (string.IsNullOrWhiteSpace(idOrProcess)) return false;
        string norm = GamingModeClassifier.NormalizeProcessName(idOrProcess);
        bool updated = false;
        lock (_gate)
        {
            var r = _doc.Rules.FirstOrDefault(x =>
                x.Id.Equals(idOrProcess, StringComparison.OrdinalIgnoreCase) ||
                x.ProcessName.Equals(norm, StringComparison.OrdinalIgnoreCase));
            if (r is not null)
            {
                r.Enabled = !r.Enabled;
                isNowEnabled = r.Enabled;
                SaveLocked();
                updated = true;
            }
        }
        if (updated) RulesChanged?.Invoke();
        return updated;
    }

    public bool SetRuleEnabled(string idOrProcess, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(idOrProcess)) return false;
        string norm = GamingModeClassifier.NormalizeProcessName(idOrProcess);
        bool updated = false;
        lock (_gate)
        {
            var r = _doc.Rules.FirstOrDefault(x =>
                x.Id.Equals(idOrProcess, StringComparison.OrdinalIgnoreCase) ||
                x.ProcessName.Equals(norm, StringComparison.OrdinalIgnoreCase));
            if (r is not null && r.Enabled != enabled)
            {
                r.Enabled = enabled;
                SaveLocked();
                updated = true;
            }
        }
        if (updated) RulesChanged?.Invoke();
        return updated;
    }

    public bool SetRulePointerSuppression(string idOrProcess, bool suspendPointer)
    {
        if (string.IsNullOrWhiteSpace(idOrProcess)) return false;
        string norm = GamingModeClassifier.NormalizeProcessName(idOrProcess);
        bool updated = false;
        lock (_gate)
        {
            var r = _doc.Rules.FirstOrDefault(x =>
                x.Id.Equals(idOrProcess, StringComparison.OrdinalIgnoreCase) ||
                x.ProcessName.Equals(norm, StringComparison.OrdinalIgnoreCase));
            if (r is not null && r.SuspendPointerTriggers != suspendPointer)
            {
                r.SuspendPointerTriggers = suspendPointer;
                SaveLocked();
                updated = true;
            }
        }
        if (updated) RulesChanged?.Invoke();
        return updated;
    }

    public bool SetRuleBoundProfile(string idOrProcess, string? profileId)
    {
        if (string.IsNullOrWhiteSpace(idOrProcess)) return false;
        string norm = GamingModeClassifier.NormalizeProcessName(idOrProcess);
        string cleanProfile = NormalizeProfileId(profileId);
        bool updated = false;
        lock (_gate)
        {
            var r = _doc.Rules.FirstOrDefault(x =>
                x.Id.Equals(idOrProcess, StringComparison.OrdinalIgnoreCase) ||
                x.ProcessName.Equals(norm, StringComparison.OrdinalIgnoreCase));
            if (r is not null && !string.Equals(r.BoundProfileId, cleanProfile, StringComparison.OrdinalIgnoreCase))
            {
                r.BoundProfileId = cleanProfile;
                SaveLocked();
                updated = true;
            }
        }
        if (updated) RulesChanged?.Invoke();
        return updated;
    }

    public bool HasAnyEnabledAppRule()
    {
        lock (_gate) return _doc.Rules.Any(r => r.Enabled);
    }

    public bool HasAnyEnabledHotkeyAppRule()
    {
        lock (_gate)
            return _doc.Rules.Any(r => r.Enabled && (r.DisableAllGlobalHotkeys || r.DisabledShortcutIds.Count > 0));
    }

    public bool HasAnyEnabledForegroundAppRule()
    {
        lock (_gate)
            return _doc.Rules.Any(r => r.Enabled &&
                (r.DisableAllGlobalHotkeys || r.DisabledShortcutIds.Count > 0 || !string.IsNullOrWhiteSpace(r.BoundProfileId)));
    }

    public bool TryGetBoundProfileId(string? foregroundProcessName, out string? profileId)
    {
        profileId = null;
        string normProc = GamingModeClassifier.NormalizeProcessName(foregroundProcessName);
        if (string.IsNullOrEmpty(normProc)) return false;
        lock (_gate)
        {
            var rule = _doc.Rules.FirstOrDefault(r =>
                r.Enabled &&
                !string.IsNullOrWhiteSpace(r.BoundProfileId) &&
                r.ProcessName.Equals(normProc, StringComparison.OrdinalIgnoreCase));
            if (rule is null) return false;
            profileId = rule.BoundProfileId;
            return true;
        }
    }

    public static string NormalizeProfileId(string? raw)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) ||
            trimmed.Equals("None", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Yok", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        return trimmed;
    }

    public static bool IsValidProfileId(string? raw)
    {
        string clean = NormalizeProfileId(raw);
        if (string.IsNullOrEmpty(clean)) return true;
        if (clean.Length > 48) return false;
        foreach (char ch in clean)
        {
            if (!(char.IsLetterOrDigit(ch) || ch is '-' or '_'))
                return false;
        }
        return true;
    }

    public bool ShouldSuspendPointerTriggers(string? foregroundProcessName, out string? reason)
    {
        reason = null;
        string normProc = GamingModeClassifier.NormalizeProcessName(foregroundProcessName);
        if (string.IsNullOrEmpty(normProc)) return false;

        lock (_gate)
        {
            var rule = _doc.Rules.FirstOrDefault(r =>
                r.Enabled && r.SuspendPointerTriggers &&
                r.ProcessName.Equals(normProc, StringComparison.OrdinalIgnoreCase));
            if (rule is null) return false;
            reason = $"AppRule({rule.ProcessName}:Pointer)";
            return true;
        }
    }

    public void ReplaceDocument(ShortcutAppRulesDocument document)
    {
        if (document is null) return;
        lock (_gate)
        {
            _doc = new ShortcutAppRulesDocument
            {
                FormatVersion = document.FormatVersion <= 0 ? 1 : document.FormatVersion,
                SuppressGlobalHotkeysInGamingMode = document.SuppressGlobalHotkeysInGamingMode,
                Rules = (document.Rules ?? [])
                    .Where(r => r is not null && !string.IsNullOrWhiteSpace(r.ProcessName))
                    .Take(MaxRules)
                    .Select(r =>
                    {
                        var c = r.DeepClone();
                        c.ProcessName = GamingModeClassifier.NormalizeProcessName(c.ProcessName);
                        return c;
                    })
                    .ToList()
            };
            SaveLocked();
        }
        RulesChanged?.Invoke();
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

public sealed class ShortcutNonGlobalBindingsDocument
{
    public bool? EnableQuickPreview { get; set; }

    public bool? EnableQuickWheel { get; set; }
    public string? QuickWheelActivationTrigger { get; set; }
    public int? QuickWheelHoldThresholdMs { get; set; }
    public bool? QuickWheelSuppressInFullscreen { get; set; }
    public bool? QuickWheelSuppressInGaming { get; set; }

    public bool? EnableMouseGestures { get; set; }
    public string? MouseGesturesActivationTrigger { get; set; }
    public double? MouseGesturesMinSegmentDistanceDip { get; set; }
    public bool? MouseGesturesCardinalOnly { get; set; }
    public bool? MouseGesturesSuppressInFullscreen { get; set; }
    public bool? MouseGesturesSuppressInGaming { get; set; }

    public bool? EnableSmartCorners { get; set; }
    public int? SmartCornersDwellMs { get; set; }
    public int? SmartCornersCooldownMs { get; set; }
    public int? SmartCornersCornerSizeDip { get; set; }
    public bool? SmartCornersGuardSharedMonitorSeams { get; set; }
    public bool? SmartCornersSuppressInFullscreen { get; set; }
    public bool? SmartCornersSuppressInGaming { get; set; }

    public bool? EnableSpotlightCursor { get; set; }
    public string? SpotlightCursorSensitivity { get; set; }
    public int? SpotlightCursorDisplayDurationMs { get; set; }
    public bool? SpotlightCursorSuppressInFullscreen { get; set; }
    public bool? SpotlightCursorSuppressInGaming { get; set; }

    public string? DynamicCoreWheelAction { get; set; }
    public string? DynamicCoreMiddleClickAction { get; set; }
    public string? DynamicCoreRightClickAction { get; set; }
    public string? DynamicCoreDoubleClickAction { get; set; }

    public ShortcutNonGlobalBindingsDocument DeepClone() => new()
    {
        EnableQuickPreview = EnableQuickPreview,
        EnableQuickWheel = EnableQuickWheel,
        QuickWheelActivationTrigger = QuickWheelActivationTrigger,
        QuickWheelHoldThresholdMs = QuickWheelHoldThresholdMs,
        QuickWheelSuppressInFullscreen = QuickWheelSuppressInFullscreen,
        QuickWheelSuppressInGaming = QuickWheelSuppressInGaming,
        EnableMouseGestures = EnableMouseGestures,
        MouseGesturesActivationTrigger = MouseGesturesActivationTrigger,
        MouseGesturesMinSegmentDistanceDip = MouseGesturesMinSegmentDistanceDip,
        MouseGesturesCardinalOnly = MouseGesturesCardinalOnly,
        MouseGesturesSuppressInFullscreen = MouseGesturesSuppressInFullscreen,
        MouseGesturesSuppressInGaming = MouseGesturesSuppressInGaming,
        EnableSmartCorners = EnableSmartCorners,
        SmartCornersDwellMs = SmartCornersDwellMs,
        SmartCornersCooldownMs = SmartCornersCooldownMs,
        SmartCornersCornerSizeDip = SmartCornersCornerSizeDip,
        SmartCornersGuardSharedMonitorSeams = SmartCornersGuardSharedMonitorSeams,
        SmartCornersSuppressInFullscreen = SmartCornersSuppressInFullscreen,
        SmartCornersSuppressInGaming = SmartCornersSuppressInGaming,
        EnableSpotlightCursor = EnableSpotlightCursor,
        SpotlightCursorSensitivity = SpotlightCursorSensitivity,
        SpotlightCursorDisplayDurationMs = SpotlightCursorDisplayDurationMs,
        SpotlightCursorSuppressInFullscreen = SpotlightCursorSuppressInFullscreen,
        SpotlightCursorSuppressInGaming = SpotlightCursorSuppressInGaming,
        DynamicCoreWheelAction = DynamicCoreWheelAction,
        DynamicCoreMiddleClickAction = DynamicCoreMiddleClickAction,
        DynamicCoreRightClickAction = DynamicCoreRightClickAction,
        DynamicCoreDoubleClickAction = DynamicCoreDoubleClickAction
    };
}

public sealed class ShortcutProfileDocument
{
    public const string CurrentSchema = "ik4rus.shortcuts.profile.v1";
    public string Schema { get; set; } = CurrentSchema;
    public int FormatVersion { get; set; } = 1;
    public DateTime ExportedUtc { get; set; } = DateTime.UtcNow;
    public Dictionary<string, ShortcutProfileEntry> GlobalShortcuts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ShortcutProfileEntry>? LocalShortcuts { get; set; }
    public bool? SuppressGlobalHotkeysInGamingMode { get; set; }
    public List<ShortcutAppRule> AppRules { get; set; } = [];
    public ShortcutNonGlobalBindingsDocument? NonGlobalBindings { get; set; }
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

public sealed record ShortcutNonGlobalServicesContext(
    QuickWheelService? QuickWheel = null,
    MouseGestureService? MouseGestures = null,
    SmartCornersService? SmartCorners = null,
    SpotlightCursorService? SpotlightCursor = null);

/// <summary>
/// Injectable DI contract for strict data-only shortcut profile export, dry-run validation, and approved import.
/// </summary>
public interface IShortcutProfilePortabilityService
{
    string ExportToJson(
        AppSettings settings,
        ShortcutAppRulesService? appRules = null,
        ShortcutNonGlobalServicesContext? nonGlobalServices = null);

    ShortcutProfileImportPlan DryRunImport(
        string json,
        AppSettings currentSettings,
        KeyboardLayoutFamily layout = KeyboardLayoutFamily.AutoDetect,
        IHotkeyAvailabilityProbe? osProbe = null,
        ShortcutNonGlobalServicesContext? nonGlobalServices = null);

    bool ApplyApprovedImport(
        ShortcutProfileImportPlan plan,
        AppSettings targetSettings,
        ShortcutAppRulesService? targetAppRules = null,
        ShortcutNonGlobalServicesContext? nonGlobalServices = null);
}

/// <summary>
/// Concrete DI implementation of strict data-only JSON import/export with mandatory Dry-Run validation.
/// Rejects executable payloads, oversized files, invalid chords, internal duplicates, hard-reserved OS combos,
/// and invalid non-global pointer/trigger values without mutating any state during Dry-Run.
/// </summary>
public sealed class ShortcutProfilePortabilityService : IShortcutProfilePortabilityService
{
    public const int MaxImportBytes = 256 * 1024;

    private static readonly string[] DisallowedPayloadTokens =
    [
        "<script", "powershell", "pwsh", "cmd.exe", "mshta", "wscript", "cscript",
        "rundll32", "regsvr32", "javascript:", "vbscript:"
    ];

    private static readonly HashSet<string> ValidCoreWheelActions = new(StringComparer.OrdinalIgnoreCase)
    { "Volume", "CycleMode", "None" };
    private static readonly HashSet<string> ValidCoreMiddleActions = new(StringComparer.OrdinalIgnoreCase)
    { "PlayPauseOrMute", "Mute", "ControlCenter", "None" };
    private static readonly HashSet<string> ValidCoreRightActions = new(StringComparer.OrdinalIgnoreCase)
    { "ContextMenu", "ControlCenter", "Settings", "None" };
    private static readonly HashSet<string> ValidCoreDoubleActions = new(StringComparer.OrdinalIgnoreCase)
    { "CommandSpace", "ControlCenter", "Settings", "None" };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static ShortcutProfilePortabilityService Default { get; } = new();

    public string ExportToJson(
        AppSettings settings,
        ShortcutAppRulesService? appRules = null,
        ShortcutNonGlobalServicesContext? nonGlobalServices = null)
    {
        var doc = new ShortcutProfileDocument
        {
            Schema = ShortcutProfileDocument.CurrentSchema,
            FormatVersion = 1,
            ExportedUtc = DateTime.UtcNow,
            SuppressGlobalHotkeysInGamingMode = appRules?.SuppressGlobalHotkeysInGamingMode ?? settings.SuppressGlobalHotkeysInGamingMode,
            AppRules = appRules?.GetDocumentSnapshot().Rules ?? [],
            NonGlobalBindings = CaptureNonGlobalBindings(settings, nonGlobalServices)
        };

        foreach (var slot in ShortcutCatalogFactory.GlobalSlots)
        {
            bool disabledExplicit = settings.DisabledGlobalShortcutIds?.Contains(slot.Id) == true;
            bool clearedExplicit = settings.ClearedGlobalShortcutIds?.Contains(slot.Id) == true;
            doc.GlobalShortcuts[slot.Id] = new ShortcutProfileEntry
            {
                Modifiers = clearedExplicit ? string.Empty : slot.GetModifiers(settings),
                Key = clearedExplicit ? string.Empty : slot.GetKey(settings),
                Enabled = !disabledExplicit && !clearedExplicit
            };
        }

        doc.LocalShortcuts = new Dictionary<string, ShortcutProfileEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var localSlot in ShortcutCatalogFactory.EditableLocalSlots)
        {
            bool disabledExplicit = settings.DisabledLocalShortcutIds?.Contains(localSlot.Id) == true;
            bool clearedExplicit = settings.ClearedLocalShortcutIds?.Contains(localSlot.Id) == true;
            var chord = ShortcutCatalogFactory.ResolveLocalSlotChord(settings, localSlot);
            doc.LocalShortcuts[localSlot.Id] = new ShortcutProfileEntry
            {
                Modifiers = clearedExplicit ? string.Empty : chord.ModifiersString,
                Key = clearedExplicit ? string.Empty : chord.CanonicalKey,
                Enabled = !disabledExplicit && !clearedExplicit && !chord.IsEmpty
            };
        }

        return JsonSerializer.Serialize(doc, JsonOpts);
    }

    public static ShortcutNonGlobalBindingsDocument CaptureNonGlobalBindings(
        AppSettings settings,
        ShortcutNonGlobalServicesContext? svc = null)
    {
        var qwCfg = svc?.QuickWheel?.GetConfig();
        var scCfg = svc?.SmartCorners?.GetConfig();
        var spotCfg = svc?.SpotlightCursor?.GetConfig();

        return new ShortcutNonGlobalBindingsDocument
        {
            EnableQuickPreview = settings.EnableQuickPreview,

            EnableQuickWheel = svc?.QuickWheel?.IsEnabled ?? settings.EnableQuickWheel,
            QuickWheelActivationTrigger = qwCfg?.ActivationTrigger.ToString() ?? settings.QuickWheelActivationTrigger,
            QuickWheelHoldThresholdMs = qwCfg?.HoldThresholdMs ?? 180,
            QuickWheelSuppressInFullscreen = qwCfg?.SuppressInFullscreen ?? true,
            QuickWheelSuppressInGaming = qwCfg?.SuppressInGaming ?? true,

            EnableMouseGestures = svc?.MouseGestures?.IsEnabled ?? settings.EnableMouseGestures,
            MouseGesturesActivationTrigger = svc?.MouseGestures?.ActivationTrigger.ToString() ?? nameof(GestureActivationTrigger.RightButtonHold),
            MouseGesturesMinSegmentDistanceDip = svc?.MouseGestures?.MinSegmentDistanceDip ?? 32.0,
            MouseGesturesCardinalOnly = svc?.MouseGestures?.CardinalOnly ?? false,
            MouseGesturesSuppressInFullscreen = svc?.MouseGestures?.SuppressInFullscreen ?? true,
            MouseGesturesSuppressInGaming = svc?.MouseGestures?.SuppressInGaming ?? true,

            EnableSmartCorners = svc?.SmartCorners?.IsEnabled ?? settings.EnableSmartCorners,
            SmartCornersDwellMs = scCfg?.DwellMs ?? 280,
            SmartCornersCooldownMs = scCfg?.CooldownMs ?? 900,
            SmartCornersCornerSizeDip = scCfg?.CornerSizeDip ?? 10,
            SmartCornersGuardSharedMonitorSeams = scCfg?.GuardSharedMonitorSeams ?? true,
            SmartCornersSuppressInFullscreen = scCfg?.SuppressInFullscreen ?? true,
            SmartCornersSuppressInGaming = scCfg?.SuppressInGaming ?? true,

            EnableSpotlightCursor = svc?.SpotlightCursor?.IsEnabled ?? settings.EnableSpotlightCursor,
            SpotlightCursorSensitivity = spotCfg?.Sensitivity.ToString() ?? nameof(ShakeSensitivity.Normal),
            SpotlightCursorDisplayDurationMs = spotCfg?.DisplayDurationMs ?? 2200,
            SpotlightCursorSuppressInFullscreen = spotCfg?.SuppressInFullscreen ?? true,
            SpotlightCursorSuppressInGaming = spotCfg?.SuppressInGaming ?? true,

            DynamicCoreWheelAction = settings.DynamicCoreWheelAction,
            DynamicCoreMiddleClickAction = settings.DynamicCoreMiddleClickAction,
            DynamicCoreRightClickAction = settings.DynamicCoreRightClickAction,
            DynamicCoreDoubleClickAction = settings.DynamicCoreDoubleClickAction
        };
    }

    public ShortcutProfileImportPlan DryRunImport(
        string json,
        AppSettings currentSettings,
        KeyboardLayoutFamily layout = KeyboardLayoutFamily.AutoDetect,
        IHotkeyAvailabilityProbe? osProbe = null,
        ShortcutNonGlobalServicesContext? nonGlobalServices = null)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var diffs = new List<ShortcutImportDiffItem>();

        if (string.IsNullOrWhiteSpace(json))
            return new(false, ["Empty JSON payload."], warnings, diffs, null);

        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxImportBytes)
            return new(false, [$"Profile exceeds maximum safe size ({MaxImportBytes} bytes)."], warnings, diffs, null);

        foreach (string token in DisallowedPayloadTokens)
        {
            if (json.Contains(token, StringComparison.OrdinalIgnoreCase))
                return new(false, [$"Rejected: profile contains disallowed executable/script token '{token}'."], warnings, diffs, null);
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

            if (!chord.IsEmpty && ShortcutConflictEvaluator.IsHardReservedWindowsCombo(chord))
                errors.Add($"Refused Windows reserved shortcut for '{slot.Id}': {chord.DisplayLabel}.");

            if (entry.Enabled && !chord.IsEmpty)
            {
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
                Enabled = entry.Enabled && !chord.IsEmpty
            };

            ShortcutChord.TryParse(slot.GetModifiers(currentSettings), slot.GetKey(currentSettings), out var curChord);
            bool curEnabled = currentSettings.DisabledGlobalShortcutIds?.Contains(slot.Id) != true &&
                              currentSettings.ClearedGlobalShortcutIds?.Contains(slot.Id) != true &&
                              !curChord.IsEmpty;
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

        // Validate editable module-local shortcuts (per-scope duplicate & fixed-nav safety)
        if (parsed.LocalShortcuts is not null)
        {
            cleanDoc.LocalShortcuts = new Dictionary<string, ShortcutProfileEntry>(StringComparer.OrdinalIgnoreCase);
            var seenLocalByScope = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in parsed.LocalShortcuts)
            {
                var localSlot = ShortcutCatalogFactory.FindLocalSlot(kv.Key);
                if (localSlot is null)
                {
                    warnings.Add($"Unknown local shortcut ID ignored: '{kv.Key}'.");
                    continue;
                }

                var entry = kv.Value ?? new ShortcutProfileEntry();
                if (!ShortcutChord.TryParse(entry.Modifiers, entry.Key, out var chord))
                {
                    errors.Add($"Invalid local chord for '{localSlot.Id}': '{entry.Modifiers}+{entry.Key}'.");
                    continue;
                }

                if (!chord.IsEmpty && ShortcutConflictEvaluator.IsReservedLocalNavigationKey(chord))
                    errors.Add($"Refused fixed navigation key for local shortcut '{localSlot.Id}': {chord.DisplayLabel}.");

                if (entry.Enabled && !chord.IsEmpty)
                {
                    bool isFn = chord.CanonicalKey.Length >= 2 && chord.CanonicalKey[0] == 'F' &&
                                int.TryParse(chord.CanonicalKey[1..], out int fn) && fn is >= 1 and <= 24;
                    if (!chord.HasPrimaryGlobalModifier && !isFn)
                        errors.Add($"Refused unsafe single-key local shortcut '{localSlot.Id}': {chord.DisplayLabel}.");

                    string scopeKey = $"{localSlot.ScopeGroup}::{chord.NormalizedId}";
                    if (seenLocalByScope.TryGetValue(scopeKey, out string? otherLocal))
                        errors.Add($"Duplicate local binding in scope '{localSlot.ScopeGroup}': '{localSlot.Id}' and '{otherLocal}' both use {chord.DisplayLabel}.");
                    else
                        seenLocalByScope[scopeKey] = localSlot.Id;
                }

                cleanDoc.LocalShortcuts[localSlot.Id] = new ShortcutProfileEntry
                {
                    Modifiers = chord.ModifiersString,
                    Key = chord.CanonicalKey,
                    Enabled = entry.Enabled && !chord.IsEmpty
                };

                var curLocalChord = ShortcutCatalogFactory.ResolveLocalSlotChord(currentSettings, localSlot);
                bool curLocalEnabled = ShortcutCatalogFactory.IsLocalShortcutEnabled(currentSettings, localSlot);
                bool incLocalEnabled = entry.Enabled && !chord.IsEmpty;
                string changeKind = string.Equals(curLocalChord.NormalizedId, chord.NormalizedId, StringComparison.OrdinalIgnoreCase) && curLocalEnabled == incLocalEnabled
                    ? "Unchanged"
                    : chord.IsEmpty ? "Cleared" : (!incLocalEnabled ? "Disabled" : "Changed");

                diffs.Add(new ShortcutImportDiffItem(
                    localSlot.Id,
                    curLocalChord.DisplayLabel,
                    chord.DisplayLabel,
                    curLocalEnabled,
                    incLocalEnabled,
                    changeKind));
            }
        }

        // Validate customizable non-global bindings strictly when present
        if (parsed.NonGlobalBindings is not null)
        {
            cleanDoc.NonGlobalBindings = ValidateNonGlobalBindings(
                parsed.NonGlobalBindings,
                CaptureNonGlobalBindings(currentSettings, nonGlobalServices),
                errors,
                diffs);
        }

        // Validate app rules strictly (process names only; zero paths/arguments/commands)
        foreach (var r in parsed.AppRules)
        {
            if (r is null) continue;
            string rawProc = (r.ProcessName ?? string.Empty).Trim();
            if (rawProc.Contains('/') || rawProc.Contains('\\') || rawProc.Contains(':') || rawProc.Contains(' ') || rawProc.Contains(".."))
            {
                errors.Add($"Invalid AppRule process name: '{r.ProcessName}'.");
                continue;
            }
            string proc = GamingModeClassifier.NormalizeProcessName(rawProc);
            if (string.IsNullOrWhiteSpace(proc) || proc.Length > 64)
            {
                errors.Add($"Invalid AppRule process name: '{r.ProcessName}'.");
                continue;
            }
            if (!ShortcutAppRulesService.IsValidProfileId(r.BoundProfileId))
            {
                errors.Add($"Invalid AppRule BoundProfileId for '{proc}': '{r.BoundProfileId}'.");
                continue;
            }
            var cloned = r.DeepClone();
            cloned.ProcessName = proc;
            cloned.BoundProfileId = ShortcutAppRulesService.NormalizeProfileId(cloned.BoundProfileId);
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

    private static ShortcutNonGlobalBindingsDocument ValidateNonGlobalBindings(
        ShortcutNonGlobalBindingsDocument incoming,
        ShortcutNonGlobalBindingsDocument current,
        List<string> errors,
        List<ShortcutImportDiffItem> diffs)
    {
        var clean = incoming.DeepClone();

        if (!string.IsNullOrWhiteSpace(clean.QuickWheelActivationTrigger) &&
            !Enum.TryParse<GestureActivationTrigger>(clean.QuickWheelActivationTrigger, ignoreCase: true, out _))
            errors.Add($"Invalid QuickWheelActivationTrigger: '{clean.QuickWheelActivationTrigger}'.");

        if (clean.QuickWheelHoldThresholdMs is < 80 or > 600)
            errors.Add($"QuickWheelHoldThresholdMs out of safe range (80..600): {clean.QuickWheelHoldThresholdMs}.");

        if (!string.IsNullOrWhiteSpace(clean.MouseGesturesActivationTrigger) &&
            !Enum.TryParse<GestureActivationTrigger>(clean.MouseGesturesActivationTrigger, ignoreCase: true, out _))
            errors.Add($"Invalid MouseGesturesActivationTrigger: '{clean.MouseGesturesActivationTrigger}'.");

        if (clean.MouseGesturesMinSegmentDistanceDip is < 12.0 or > 128.0)
            errors.Add($"MouseGesturesMinSegmentDistanceDip out of safe range (12..128): {clean.MouseGesturesMinSegmentDistanceDip}.");

        if (clean.SmartCornersDwellMs is < 100 or > 1500)
            errors.Add($"SmartCornersDwellMs out of safe range (100..1500): {clean.SmartCornersDwellMs}.");

        if (clean.SmartCornersCooldownMs is < 300 or > 5000)
            errors.Add($"SmartCornersCooldownMs out of safe range (300..5000): {clean.SmartCornersCooldownMs}.");

        if (clean.SmartCornersCornerSizeDip is < 4 or > 32)
            errors.Add($"SmartCornersCornerSizeDip out of safe range (4..32): {clean.SmartCornersCornerSizeDip}.");

        if (!string.IsNullOrWhiteSpace(clean.SpotlightCursorSensitivity) &&
            !Enum.TryParse<ShakeSensitivity>(clean.SpotlightCursorSensitivity, ignoreCase: true, out _))
            errors.Add($"Invalid SpotlightCursorSensitivity: '{clean.SpotlightCursorSensitivity}'.");

        if (clean.SpotlightCursorDisplayDurationMs is < 800 or > 6000)
            errors.Add($"SpotlightCursorDisplayDurationMs out of safe range (800..6000): {clean.SpotlightCursorDisplayDurationMs}.");

        if (!string.IsNullOrWhiteSpace(clean.DynamicCoreWheelAction) && !ValidCoreWheelActions.Contains(clean.DynamicCoreWheelAction))
            errors.Add($"Invalid DynamicCoreWheelAction: '{clean.DynamicCoreWheelAction}'.");

        if (!string.IsNullOrWhiteSpace(clean.DynamicCoreMiddleClickAction) && !ValidCoreMiddleActions.Contains(clean.DynamicCoreMiddleClickAction))
            errors.Add($"Invalid DynamicCoreMiddleClickAction: '{clean.DynamicCoreMiddleClickAction}'.");

        if (!string.IsNullOrWhiteSpace(clean.DynamicCoreRightClickAction) && !ValidCoreRightActions.Contains(clean.DynamicCoreRightClickAction))
            errors.Add($"Invalid DynamicCoreRightClickAction: '{clean.DynamicCoreRightClickAction}'.");

        if (!string.IsNullOrWhiteSpace(clean.DynamicCoreDoubleClickAction) && !ValidCoreDoubleActions.Contains(clean.DynamicCoreDoubleClickAction))
            errors.Add($"Invalid DynamicCoreDoubleClickAction: '{clean.DynamicCoreDoubleClickAction}'.");

        void AddNonGlobalDiff(string id, string curVal, string? incVal, bool curOn, bool? incOn)
        {
            string effectiveInc = incVal ?? curVal;
            bool effectiveOn = incOn ?? curOn;
            bool same = string.Equals(curVal, effectiveInc, StringComparison.OrdinalIgnoreCase) && curOn == effectiveOn;
            diffs.Add(new ShortcutImportDiffItem(
                id, curVal, effectiveInc, curOn, effectiveOn, same ? "Unchanged" : "Changed"));
        }

        if (clean.EnableQuickPreview.HasValue)
            AddNonGlobalDiff("explorer.quick_preview", "Space (Explorer)", "Space (Explorer)", current.EnableQuickPreview == true, clean.EnableQuickPreview);

        if (clean.EnableQuickWheel.HasValue || clean.QuickWheelActivationTrigger is not null || clean.QuickWheelHoldThresholdMs.HasValue)
        {
            string curQw = $"{current.QuickWheelActivationTrigger} ({current.QuickWheelHoldThresholdMs}ms)";
            string incQw = $"{clean.QuickWheelActivationTrigger ?? current.QuickWheelActivationTrigger} ({clean.QuickWheelHoldThresholdMs ?? current.QuickWheelHoldThresholdMs}ms)";
            AddNonGlobalDiff("mouse.quick_wheel", curQw, incQw, current.EnableQuickWheel == true, clean.EnableQuickWheel);
        }

        if (clean.EnableMouseGestures.HasValue || clean.MouseGesturesActivationTrigger is not null || clean.MouseGesturesMinSegmentDistanceDip.HasValue)
        {
            string curMg = $"{current.MouseGesturesActivationTrigger} ({current.MouseGesturesMinSegmentDistanceDip:F0}dip)";
            string incMg = $"{clean.MouseGesturesActivationTrigger ?? current.MouseGesturesActivationTrigger} ({(clean.MouseGesturesMinSegmentDistanceDip ?? current.MouseGesturesMinSegmentDistanceDip):F0}dip)";
            AddNonGlobalDiff("mouse.gestures", curMg, incMg, current.EnableMouseGestures == true, clean.EnableMouseGestures);
        }

        if (clean.EnableSmartCorners.HasValue || clean.SmartCornersDwellMs.HasValue || clean.SmartCornersGuardSharedMonitorSeams.HasValue)
        {
            string curSc = $"{current.SmartCornersDwellMs}ms (SeamGuard={current.SmartCornersGuardSharedMonitorSeams})";
            string incSc = $"{clean.SmartCornersDwellMs ?? current.SmartCornersDwellMs}ms (SeamGuard={clean.SmartCornersGuardSharedMonitorSeams ?? current.SmartCornersGuardSharedMonitorSeams})";
            AddNonGlobalDiff("mouse.smart_corners", curSc, incSc, current.EnableSmartCorners == true, clean.EnableSmartCorners);
        }

        if (clean.EnableSpotlightCursor.HasValue || clean.SpotlightCursorSensitivity is not null)
        {
            string curSp = $"{current.SpotlightCursorSensitivity} ({current.SpotlightCursorDisplayDurationMs}ms)";
            string incSp = $"{clean.SpotlightCursorSensitivity ?? current.SpotlightCursorSensitivity} ({clean.SpotlightCursorDisplayDurationMs ?? current.SpotlightCursorDisplayDurationMs}ms)";
            AddNonGlobalDiff("mouse.spotlight_cursor", curSp, incSp, current.EnableSpotlightCursor == true, clean.EnableSpotlightCursor);
        }

        if (clean.DynamicCoreWheelAction is not null || clean.DynamicCoreMiddleClickAction is not null ||
            clean.DynamicCoreRightClickAction is not null || clean.DynamicCoreDoubleClickAction is not null)
        {
            string curDc = $"{current.DynamicCoreWheelAction}/{current.DynamicCoreMiddleClickAction}/{current.DynamicCoreRightClickAction}/{current.DynamicCoreDoubleClickAction}";
            string incDc = $"{clean.DynamicCoreWheelAction ?? current.DynamicCoreWheelAction}/{clean.DynamicCoreMiddleClickAction ?? current.DynamicCoreMiddleClickAction}/{clean.DynamicCoreRightClickAction ?? current.DynamicCoreRightClickAction}/{clean.DynamicCoreDoubleClickAction ?? current.DynamicCoreDoubleClickAction}";
            AddNonGlobalDiff("mouse.dynamic_core", curDc, incDc, true, true);
        }

        return clean;
    }

    public bool ApplyApprovedImport(
        ShortcutProfileImportPlan plan,
        AppSettings targetSettings,
        ShortcutAppRulesService? targetAppRules = null,
        ShortcutNonGlobalServicesContext? nonGlobalServices = null)
    {
        if (plan is null || !plan.IsValid || plan.ValidatedDocument is null)
            return false;

        targetSettings.DisabledGlobalShortcutIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        targetSettings.ClearedGlobalShortcutIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var kv in plan.ValidatedDocument.GlobalShortcuts)
        {
            var slot = ShortcutCatalogFactory.FindGlobalSlot(kv.Key);
            if (slot is null) continue;
            slot.SetBinding(targetSettings, kv.Value.Modifiers, kv.Value.Key);

            if (string.IsNullOrWhiteSpace(kv.Value.Key))
            {
                targetSettings.ClearedGlobalShortcutIds.Add(slot.Id);
                targetSettings.DisabledGlobalShortcutIds.Remove(slot.Id);
            }
            else
            {
                targetSettings.ClearedGlobalShortcutIds.Remove(slot.Id);
                if (kv.Value.Enabled)
                    targetSettings.DisabledGlobalShortcutIds.Remove(slot.Id);
                else
                    targetSettings.DisabledGlobalShortcutIds.Add(slot.Id);
            }
        }

        if (plan.ValidatedDocument.LocalShortcuts is not null)
        {
            targetSettings.LocalShortcutOverrides ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            targetSettings.DisabledLocalShortcutIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            targetSettings.ClearedLocalShortcutIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in plan.ValidatedDocument.LocalShortcuts)
            {
                var localSlot = ShortcutCatalogFactory.FindLocalSlot(kv.Key);
                if (localSlot is null) continue;
                ShortcutChord.TryParse(kv.Value.Modifiers, kv.Value.Key, out var chord);
                ShortcutCatalogFactory.SetLocalSlotBinding(targetSettings, localSlot.Id, chord);
                if (!chord.IsEmpty && !kv.Value.Enabled)
                    targetSettings.DisabledLocalShortcutIds.Add(localSlot.Id);
            }
        }

        if (plan.ValidatedDocument.NonGlobalBindings is not null)
        {
            ApplyNonGlobalBindings(plan.ValidatedDocument.NonGlobalBindings, targetSettings, nonGlobalServices);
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

    public static void ApplyNonGlobalBindings(
        ShortcutNonGlobalBindingsDocument ng,
        AppSettings targetSettings,
        ShortcutNonGlobalServicesContext? svc = null)
    {
        if (ng.EnableQuickPreview.HasValue)
            targetSettings.EnableQuickPreview = ng.EnableQuickPreview.Value;

        if (ng.EnableQuickWheel.HasValue)
        {
            targetSettings.EnableQuickWheel = ng.EnableQuickWheel.Value;
            svc?.QuickWheel?.SetEnabled(ng.EnableQuickWheel.Value);
        }
        if (!string.IsNullOrWhiteSpace(ng.QuickWheelActivationTrigger) &&
            Enum.TryParse<GestureActivationTrigger>(ng.QuickWheelActivationTrigger, ignoreCase: true, out var qwTrig))
        {
            targetSettings.QuickWheelActivationTrigger = qwTrig.ToString();
            svc?.QuickWheel?.UpdateConfig(c =>
            {
                c.ActivationTrigger = qwTrig;
                if (ng.QuickWheelHoldThresholdMs.HasValue) c.HoldThresholdMs = Math.Clamp(ng.QuickWheelHoldThresholdMs.Value, 80, 600);
                if (ng.QuickWheelSuppressInFullscreen.HasValue) c.SuppressInFullscreen = ng.QuickWheelSuppressInFullscreen.Value;
                if (ng.QuickWheelSuppressInGaming.HasValue) c.SuppressInGaming = ng.QuickWheelSuppressInGaming.Value;
            });
        }
        else if (svc?.QuickWheel is not null && (ng.QuickWheelHoldThresholdMs.HasValue || ng.QuickWheelSuppressInFullscreen.HasValue || ng.QuickWheelSuppressInGaming.HasValue))
        {
            svc.QuickWheel.UpdateConfig(c =>
            {
                if (ng.QuickWheelHoldThresholdMs.HasValue) c.HoldThresholdMs = Math.Clamp(ng.QuickWheelHoldThresholdMs.Value, 80, 600);
                if (ng.QuickWheelSuppressInFullscreen.HasValue) c.SuppressInFullscreen = ng.QuickWheelSuppressInFullscreen.Value;
                if (ng.QuickWheelSuppressInGaming.HasValue) c.SuppressInGaming = ng.QuickWheelSuppressInGaming.Value;
            });
        }

        if (ng.EnableMouseGestures.HasValue)
            targetSettings.EnableMouseGestures = ng.EnableMouseGestures.Value;
        if (svc?.MouseGestures is not null &&
            (ng.EnableMouseGestures.HasValue || ng.MouseGesturesActivationTrigger is not null ||
             ng.MouseGesturesMinSegmentDistanceDip.HasValue || ng.MouseGesturesCardinalOnly.HasValue ||
             ng.MouseGesturesSuppressInFullscreen.HasValue || ng.MouseGesturesSuppressInGaming.HasValue))
        {
            GestureActivationTrigger? mgTrig = !string.IsNullOrWhiteSpace(ng.MouseGesturesActivationTrigger) &&
                Enum.TryParse<GestureActivationTrigger>(ng.MouseGesturesActivationTrigger, ignoreCase: true, out var parsedMg)
                ? parsedMg : null;
            svc.MouseGestures.Configure(
                enabled: ng.EnableMouseGestures ?? svc.MouseGestures.IsEnabled,
                trigger: mgTrig,
                minSegmentDistanceDip: ng.MouseGesturesMinSegmentDistanceDip,
                cardinalOnly: ng.MouseGesturesCardinalOnly,
                suppressInFullscreen: ng.MouseGesturesSuppressInFullscreen,
                suppressInGaming: ng.MouseGesturesSuppressInGaming);
        }

        if (ng.EnableSmartCorners.HasValue)
        {
            targetSettings.EnableSmartCorners = ng.EnableSmartCorners.Value;
            svc?.SmartCorners?.SetEnabled(ng.EnableSmartCorners.Value);
        }
        if (svc?.SmartCorners is not null &&
            (ng.SmartCornersDwellMs.HasValue || ng.SmartCornersCooldownMs.HasValue || ng.SmartCornersCornerSizeDip.HasValue ||
             ng.SmartCornersGuardSharedMonitorSeams.HasValue || ng.SmartCornersSuppressInFullscreen.HasValue || ng.SmartCornersSuppressInGaming.HasValue))
        {
            svc.SmartCorners.UpdateConfig(c =>
            {
                if (ng.SmartCornersDwellMs.HasValue) c.DwellMs = Math.Clamp(ng.SmartCornersDwellMs.Value, 100, 1500);
                if (ng.SmartCornersCooldownMs.HasValue) c.CooldownMs = Math.Clamp(ng.SmartCornersCooldownMs.Value, 300, 5000);
                if (ng.SmartCornersCornerSizeDip.HasValue) c.CornerSizeDip = Math.Clamp(ng.SmartCornersCornerSizeDip.Value, 4, 32);
                if (ng.SmartCornersGuardSharedMonitorSeams.HasValue) c.GuardSharedMonitorSeams = ng.SmartCornersGuardSharedMonitorSeams.Value;
                if (ng.SmartCornersSuppressInFullscreen.HasValue) c.SuppressInFullscreen = ng.SmartCornersSuppressInFullscreen.Value;
                if (ng.SmartCornersSuppressInGaming.HasValue) c.SuppressInGaming = ng.SmartCornersSuppressInGaming.Value;
            });
        }

        if (ng.EnableSpotlightCursor.HasValue)
        {
            targetSettings.EnableSpotlightCursor = ng.EnableSpotlightCursor.Value;
            svc?.SpotlightCursor?.SetEnabled(ng.EnableSpotlightCursor.Value);
        }
        if (svc?.SpotlightCursor is not null &&
            (ng.SpotlightCursorSensitivity is not null || ng.SpotlightCursorDisplayDurationMs.HasValue ||
             ng.SpotlightCursorSuppressInFullscreen.HasValue || ng.SpotlightCursorSuppressInGaming.HasValue))
        {
            svc.SpotlightCursor.UpdateConfig(c =>
            {
                if (!string.IsNullOrWhiteSpace(ng.SpotlightCursorSensitivity) &&
                    Enum.TryParse<ShakeSensitivity>(ng.SpotlightCursorSensitivity, ignoreCase: true, out var parsedSens))
                    c.Sensitivity = parsedSens;
                if (ng.SpotlightCursorDisplayDurationMs.HasValue) c.DisplayDurationMs = Math.Clamp(ng.SpotlightCursorDisplayDurationMs.Value, 800, 6000);
                if (ng.SpotlightCursorSuppressInFullscreen.HasValue) c.SuppressInFullscreen = ng.SpotlightCursorSuppressInFullscreen.Value;
                if (ng.SpotlightCursorSuppressInGaming.HasValue) c.SuppressInGaming = ng.SpotlightCursorSuppressInGaming.Value;
            });
        }

        if (!string.IsNullOrWhiteSpace(ng.DynamicCoreWheelAction))
            targetSettings.DynamicCoreWheelAction = ng.DynamicCoreWheelAction;
        if (!string.IsNullOrWhiteSpace(ng.DynamicCoreMiddleClickAction))
            targetSettings.DynamicCoreMiddleClickAction = ng.DynamicCoreMiddleClickAction;
        if (!string.IsNullOrWhiteSpace(ng.DynamicCoreRightClickAction))
            targetSettings.DynamicCoreRightClickAction = ng.DynamicCoreRightClickAction;
        if (!string.IsNullOrWhiteSpace(ng.DynamicCoreDoubleClickAction))
            targetSettings.DynamicCoreDoubleClickAction = ng.DynamicCoreDoubleClickAction;
    }
}

/// <summary>
/// Static facade delegating to ShortcutProfilePortabilityService.Default for backward compatibility.
/// Prefer injecting IShortcutProfilePortabilityService for DI consumers.
/// </summary>
public static class ShortcutProfilePortability
{
    public const int MaxImportBytes = ShortcutProfilePortabilityService.MaxImportBytes;

    public static string ExportToJson(
        AppSettings settings,
        ShortcutAppRulesService? appRules = null,
        ShortcutNonGlobalServicesContext? nonGlobalServices = null) =>
        ShortcutProfilePortabilityService.Default.ExportToJson(settings, appRules, nonGlobalServices);

    public static ShortcutProfileImportPlan DryRunImport(
        string json,
        AppSettings currentSettings,
        KeyboardLayoutFamily layout = KeyboardLayoutFamily.AutoDetect,
        IHotkeyAvailabilityProbe? osProbe = null,
        ShortcutNonGlobalServicesContext? nonGlobalServices = null) =>
        ShortcutProfilePortabilityService.Default.DryRunImport(json, currentSettings, layout, osProbe, nonGlobalServices);

    public static bool ApplyApprovedImport(
        ShortcutProfileImportPlan plan,
        AppSettings targetSettings,
        ShortcutAppRulesService? targetAppRules = null,
        ShortcutNonGlobalServicesContext? nonGlobalServices = null) =>
        ShortcutProfilePortabilityService.Default.ApplyApprovedImport(plan, targetSettings, targetAppRules, nonGlobalServices);
}
