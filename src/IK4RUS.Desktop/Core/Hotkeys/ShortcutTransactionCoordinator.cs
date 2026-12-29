using IK4RUS.Desktop.Core.Corners;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Core.Hotkeys;

public sealed record ShortcutApplyVerificationResult(bool Succeeded, string? Error = null)
{
    public static readonly ShortcutApplyVerificationResult Ok = new(true, null);
    public static ShortcutApplyVerificationResult Fail(string error) => new(false, error);
}

public sealed record ShortcutTransactionResult(
    bool Committed,
    bool RolledBack,
    string Description,
    string? Error = null);

public sealed class ShortcutSettingsSnapshot
{
    public required Dictionary<string, (string Modifiers, string Key)> GlobalBindings { get; init; }
    public required HashSet<string> DisabledGlobalShortcutIds { get; init; }
    public required HashSet<string> ClearedGlobalShortcutIds { get; init; }
    public required Dictionary<string, string> LocalShortcutOverrides { get; init; }
    public required HashSet<string> DisabledLocalShortcutIds { get; init; }
    public required HashSet<string> ClearedLocalShortcutIds { get; init; }
    public required bool SuppressGlobalHotkeysInGamingMode { get; init; }
    public required string ShortcutKeyboardLayoutPreference { get; init; }
    public required ShortcutNonGlobalBindingsDocument NonGlobalBindings { get; init; }
    public ShortcutAppRulesDocument? AppRulesSnapshot { get; init; }
}

/// <summary>
/// Transactional coordinator for shortcut edits, clear/disable toggles, resets, non-global trigger updates,
/// and strict Dry-Run profile imports.
///
/// Guarantees:
/// - Captures a complete reversible snapshot before every mutation.
/// - Automatically rolls back SettingsStore, ShortcutAppRulesService, WindowPeek/Pointer configs, and runtime
///   registrations if persistence throws or the runtime apply callback fails/throws.
/// - Retains the last committed pre-change snapshot for explicit user-initiated Rollback Last Change.
/// </summary>
public sealed class ShortcutTransactionCoordinator
{
    private readonly SettingsStore _settingsStore;
    private readonly IShortcutProfilePortabilityService _portability;
    private readonly Func<ShortcutAppRulesService?> _appRulesProvider;
    private readonly Func<bool> _hasCreatedAppRules;
    private readonly Func<ShortcutNonGlobalServicesContext> _nonGlobalServicesProvider;
    private readonly Func<WindowPeekService?> _windowPeekProvider;
    private readonly Func<ShortcutApplyVerificationResult>? _defaultRuntimeApply;

    private ShortcutSettingsSnapshot? _lastCommittedBeforeSnapshot;

    public bool CanRollbackLastTransaction => _lastCommittedBeforeSnapshot is not null;

    public ShortcutTransactionCoordinator(
        SettingsStore settingsStore,
        IShortcutProfilePortabilityService? portability = null,
        Func<ShortcutAppRulesService?>? appRulesProvider = null,
        Func<ShortcutNonGlobalServicesContext>? nonGlobalServicesProvider = null,
        Func<WindowPeekService?>? windowPeekProvider = null,
        Func<ShortcutApplyVerificationResult>? defaultRuntimeApply = null,
        Func<bool>? hasCreatedAppRules = null)
    {
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _portability = portability ?? ShortcutProfilePortabilityService.Default;
        _appRulesProvider = appRulesProvider ?? (() => null);
        _hasCreatedAppRules = hasCreatedAppRules ?? (() => true);
        _nonGlobalServicesProvider = nonGlobalServicesProvider ?? (() => new ShortcutNonGlobalServicesContext());
        _windowPeekProvider = windowPeekProvider ?? (() => null);
        _defaultRuntimeApply = defaultRuntimeApply;
    }

    public ShortcutSettingsSnapshot CaptureSnapshot()
    {
        var s = _settingsStore.Current;
        var globals = new Dictionary<string, (string Modifiers, string Key)>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in ShortcutCatalogFactory.GlobalSlots)
        {
            globals[slot.Id] = (slot.GetModifiers(s), slot.GetKey(s));
        }

        var ngSvc = _nonGlobalServicesProvider();
        return new ShortcutSettingsSnapshot
        {
            GlobalBindings = globals,
            DisabledGlobalShortcutIds = new HashSet<string>(s.DisabledGlobalShortcutIds ?? [], StringComparer.OrdinalIgnoreCase),
            ClearedGlobalShortcutIds = new HashSet<string>(s.ClearedGlobalShortcutIds ?? [], StringComparer.OrdinalIgnoreCase),
            LocalShortcutOverrides = new Dictionary<string, string>(s.LocalShortcutOverrides ?? [], StringComparer.OrdinalIgnoreCase),
            DisabledLocalShortcutIds = new HashSet<string>(s.DisabledLocalShortcutIds ?? [], StringComparer.OrdinalIgnoreCase),
            ClearedLocalShortcutIds = new HashSet<string>(s.ClearedLocalShortcutIds ?? [], StringComparer.OrdinalIgnoreCase),
            SuppressGlobalHotkeysInGamingMode = s.SuppressGlobalHotkeysInGamingMode,
            ShortcutKeyboardLayoutPreference = s.ShortcutKeyboardLayoutPreference ?? "AutoDetect",
            NonGlobalBindings = ShortcutProfilePortabilityService.CaptureNonGlobalBindings(s, ngSvc),
            AppRulesSnapshot = _hasCreatedAppRules() ? _appRulesProvider()?.GetDocumentSnapshot() : null
        };
    }

    public ShortcutTransactionResult Execute(
        string description,
        Action<AppSettings> settingsMutation,
        Action? postSettingsServiceMutation = null,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        var before = CaptureSnapshot();
        var runtimeApply = runtimeApplyOverride ?? _defaultRuntimeApply;

        try
        {
            _settingsStore.Update(settingsMutation);
            SyncWindowPeekShortcutFromSettings();
            postSettingsServiceMutation?.Invoke();

            if (runtimeApply is not null)
            {
                var verify = runtimeApply();
                if (!verify.Succeeded)
                {
                    RestoreSnapshotInternal(before, runtimeApply);
                    return new ShortcutTransactionResult(
                        Committed: false,
                        RolledBack: true,
                        Description: description,
                        Error: verify.Error ?? "RuntimeApplyRejected");
                }
            }

            _lastCommittedBeforeSnapshot = before;
            return new ShortcutTransactionResult(Committed: true, RolledBack: false, Description: description);
        }
        catch (Exception ex)
        {
            try
            {
                RestoreSnapshotInternal(before, runtimeApply);
            }
            catch { }

            return new ShortcutTransactionResult(
                Committed: false,
                RolledBack: true,
                Description: description,
                Error: ex.Message);
        }
    }

    public ShortcutTransactionResult ApplyGlobalSlotChord(
        string slotId,
        ShortcutChord chord,
        KeyboardLayoutFamily layout,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        var slot = ShortcutCatalogFactory.FindGlobalSlot(slotId);
        if (slot is null)
            return new(false, false, $"Apply {slotId}", $"Unknown shortcut slot '{slotId}'.");

        var catalog = ShortcutCatalogFactory.BuildCanonicalCatalog(_settingsStore.Current);
        var eval = ShortcutConflictEvaluator.EvaluateCandidate(slot.Id, chord, catalog, layout, osProbe: null);
        if (eval.Severity == ShortcutSeverity.Conflict)
        {
            string reason = eval.RiskNotes.FirstOrDefault()?.MessageEn ?? "Conflicting or Windows-reserved shortcut.";
            return new(false, false, $"Apply {slot.Id}", reason);
        }

        return Execute(
            $"Update {slot.Id} -> {(chord.IsEmpty ? "Cleared" : chord.DisplayLabel)}",
            s => ShortcutCatalogFactory.SetGlobalSlotBinding(s, slot.Id, chord),
            runtimeApplyOverride: runtimeApplyOverride);
    }

    public ShortcutTransactionResult ToggleGlobalSlotDisabled(
        string slotId,
        out bool isNowDisabled,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        isNowDisabled = false;
        var slot = ShortcutCatalogFactory.FindGlobalSlot(slotId);
        if (slot is null)
            return new(false, false, $"Toggle {slotId}", $"Unknown shortcut slot '{slotId}'.");

        bool targetDisabled = !(_settingsStore.Current.DisabledGlobalShortcutIds?.Contains(slot.Id) == true);
        var res = Execute(
            $"{(targetDisabled ? "Disable" : "Enable")} {slot.Id}",
            s =>
            {
                s.DisabledGlobalShortcutIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (targetDisabled) s.DisabledGlobalShortcutIds.Add(slot.Id);
                else s.DisabledGlobalShortcutIds.Remove(slot.Id);
            },
            runtimeApplyOverride: runtimeApplyOverride);

        isNowDisabled = res.Committed
            ? targetDisabled
            : (_settingsStore.Current.DisabledGlobalShortcutIds?.Contains(slot.Id) == true);
        return res;
    }

    public ShortcutTransactionResult ClearGlobalSlot(
        string slotId,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        var slot = ShortcutCatalogFactory.FindGlobalSlot(slotId);
        if (slot is null)
            return new(false, false, $"Clear {slotId}", $"Unknown shortcut slot '{slotId}'.");

        return Execute(
            $"Clear {slot.Id}",
            s => ShortcutCatalogFactory.ClearGlobalSlot(s, slot.Id),
            runtimeApplyOverride: runtimeApplyOverride);
    }

    public ShortcutTransactionResult ResetGlobalSlot(
        string slotId,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        var slot = ShortcutCatalogFactory.FindGlobalSlot(slotId);
        if (slot is null)
            return new(false, false, $"Reset {slotId}", $"Unknown shortcut slot '{slotId}'.");

        return Execute(
            $"Reset {slot.Id} to default",
            s => ShortcutCatalogFactory.ResetGlobalSlotToDefault(s, slot.Id),
            runtimeApplyOverride: runtimeApplyOverride);
    }

    public ShortcutTransactionResult ResetAllGlobalSlots(
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null) =>
        Execute(
            "Reset all global & editable local shortcuts to defaults",
            s =>
            {
                ShortcutCatalogFactory.ResetAllGlobalSlotsToDefaults(s);
                ShortcutCatalogFactory.ResetAllLocalSlotsToDefaults(s);
            },
            runtimeApplyOverride: runtimeApplyOverride);

    public ShortcutTransactionResult ApplyLocalSlotChord(
        string localSlotId,
        ShortcutChord chord,
        KeyboardLayoutFamily layout,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        var slot = ShortcutCatalogFactory.FindLocalSlot(localSlotId);
        if (slot is null)
            return new(false, false, $"Apply {localSlotId}", $"Unknown editable local slot '{localSlotId}'.");

        var catalog = ShortcutCatalogFactory.BuildCanonicalCatalog(_settingsStore.Current);
        var eval = ShortcutConflictEvaluator.EvaluateCandidate(slot.Id, chord, catalog, layout, osProbe: null);
        if (eval.Severity == ShortcutSeverity.Conflict)
        {
            string reason = eval.RiskNotes.FirstOrDefault()?.MessageEn ?? "Conflicting or reserved local shortcut.";
            return new(false, false, $"Apply {slot.Id}", reason);
        }

        return Execute(
            $"Update local {slot.Id} -> {(chord.IsEmpty ? "Cleared" : chord.DisplayLabel)}",
            s => ShortcutCatalogFactory.SetLocalSlotBinding(s, slot.Id, chord),
            runtimeApplyOverride: runtimeApplyOverride);
    }

    public ShortcutTransactionResult ToggleLocalSlotDisabled(
        string localSlotId,
        out bool isNowDisabled,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        isNowDisabled = false;
        var slot = ShortcutCatalogFactory.FindLocalSlot(localSlotId);
        if (slot is null)
            return new(false, false, $"Toggle {localSlotId}", $"Unknown editable local slot '{localSlotId}'.");

        bool targetDisabled = !(_settingsStore.Current.DisabledLocalShortcutIds?.Contains(slot.Id) == true);
        var res = Execute(
            $"{(targetDisabled ? "Disable" : "Enable")} local {slot.Id}",
            s =>
            {
                s.DisabledLocalShortcutIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (targetDisabled) s.DisabledLocalShortcutIds.Add(slot.Id);
                else s.DisabledLocalShortcutIds.Remove(slot.Id);
            },
            runtimeApplyOverride: runtimeApplyOverride);

        isNowDisabled = res.Committed
            ? targetDisabled
            : (_settingsStore.Current.DisabledLocalShortcutIds?.Contains(slot.Id) == true);
        return res;
    }

    public ShortcutTransactionResult ClearLocalSlot(
        string localSlotId,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        var slot = ShortcutCatalogFactory.FindLocalSlot(localSlotId);
        if (slot is null)
            return new(false, false, $"Clear {localSlotId}", $"Unknown editable local slot '{localSlotId}'.");

        return Execute(
            $"Clear local {slot.Id}",
            s => ShortcutCatalogFactory.ClearLocalSlot(s, slot.Id),
            runtimeApplyOverride: runtimeApplyOverride);
    }

    public ShortcutTransactionResult ResetLocalSlot(
        string localSlotId,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        var slot = ShortcutCatalogFactory.FindLocalSlot(localSlotId);
        if (slot is null)
            return new(false, false, $"Reset {localSlotId}", $"Unknown editable local slot '{localSlotId}'.");

        return Execute(
            $"Reset local {slot.Id} to default",
            s => ShortcutCatalogFactory.ResetLocalSlotToDefault(s, slot.Id),
            runtimeApplyOverride: runtimeApplyOverride);
    }

    public ShortcutTransactionResult UpsertAppRule(
        ShortcutAppRule rule,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        if (rule is null)
            return new(false, false, "Upsert app rule", "Null rule.");
        if (!ShortcutAppRulesService.IsValidProfileId(rule.BoundProfileId))
            return new(false, false, "Upsert app rule", $"Invalid BoundProfileId '{rule.BoundProfileId}'.");

        return Execute(
            $"Upsert app rule {rule.ProcessName}",
            _ => { },
            postSettingsServiceMutation: () =>
            {
                var svc = _appRulesProvider() ?? throw new InvalidOperationException("AppRulesServiceUnavailable");
                if (!svc.UpsertRule(rule))
                    throw new InvalidOperationException($"Could not save app rule for '{rule.ProcessName}'.");
            },
            runtimeApplyOverride: runtimeApplyOverride);
    }

    public ShortcutTransactionResult SetAppRuleEnabled(
        string ruleId,
        bool enabled,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null) =>
        Execute(
            $"{(enabled ? "Enable" : "Disable")} app rule {ruleId}",
            _ => { },
            postSettingsServiceMutation: () =>
            {
                var svc = _appRulesProvider() ?? throw new InvalidOperationException("AppRulesServiceUnavailable");
                svc.SetRuleEnabled(ruleId, enabled);
            },
            runtimeApplyOverride: runtimeApplyOverride);

    public ShortcutTransactionResult SetAppRulePointerSuppression(
        string ruleId,
        bool suspendPointer,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null) =>
        Execute(
            $"Set app rule pointer suppression {ruleId}={suspendPointer}",
            _ => { },
            postSettingsServiceMutation: () =>
            {
                var svc = _appRulesProvider() ?? throw new InvalidOperationException("AppRulesServiceUnavailable");
                svc.SetRulePointerSuppression(ruleId, suspendPointer);
            },
            runtimeApplyOverride: runtimeApplyOverride);

    public ShortcutTransactionResult SetAppRuleBoundProfile(
        string ruleId,
        string? profileId,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        if (!ShortcutAppRulesService.IsValidProfileId(profileId))
            return new(false, false, $"Bind profile {ruleId}", $"Invalid BoundProfileId '{profileId}'.");

        return Execute(
            $"Bind profile {ruleId} -> {profileId ?? "None"}",
            _ => { },
            postSettingsServiceMutation: () =>
            {
                var svc = _appRulesProvider() ?? throw new InvalidOperationException("AppRulesServiceUnavailable");
                svc.SetRuleBoundProfile(ruleId, profileId);
            },
            runtimeApplyOverride: runtimeApplyOverride);
    }

    public ShortcutTransactionResult RemoveAppRule(
        string ruleId,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null) =>
        Execute(
            $"Remove app rule {ruleId}",
            _ => { },
            postSettingsServiceMutation: () =>
            {
                var svc = _appRulesProvider() ?? throw new InvalidOperationException("AppRulesServiceUnavailable");
                svc.RemoveRule(ruleId);
            },
            runtimeApplyOverride: runtimeApplyOverride);

    public ShortcutTransactionResult SetGamingModeSuppression(
        bool suppress,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null) =>
        Execute(
            $"Set Gaming Mode hotkey suppression -> {suppress}",
            s => s.SuppressGlobalHotkeysInGamingMode = suppress,
            postSettingsServiceMutation: () => _appRulesProvider()?.SetSuppressGlobalHotkeysInGamingMode(suppress),
            runtimeApplyOverride: runtimeApplyOverride);

    public ShortcutTransactionResult ResetNonGlobalDefaults(
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null) =>
        ApplyNonGlobalBindings(new ShortcutNonGlobalBindingsDocument
        {
            EnableQuickPreview = true,
            EnableQuickWheel = false,
            QuickWheelActivationTrigger = nameof(GestureActivationTrigger.MiddleButtonHold),
            QuickWheelHoldThresholdMs = 180,
            QuickWheelSuppressInFullscreen = true,
            QuickWheelSuppressInGaming = true,
            EnableMouseGestures = false,
            MouseGesturesActivationTrigger = nameof(GestureActivationTrigger.RightButtonHold),
            MouseGesturesMinSegmentDistanceDip = 32.0,
            MouseGesturesCardinalOnly = false,
            MouseGesturesSuppressInFullscreen = true,
            MouseGesturesSuppressInGaming = true,
            EnableSmartCorners = false,
            SmartCornersDwellMs = 280,
            SmartCornersCooldownMs = 900,
            SmartCornersCornerSizeDip = 10,
            SmartCornersGuardSharedMonitorSeams = true,
            SmartCornersSuppressInFullscreen = true,
            SmartCornersSuppressInGaming = true,
            EnableSpotlightCursor = false,
            SpotlightCursorSensitivity = nameof(ShakeSensitivity.Normal),
            SpotlightCursorDisplayDurationMs = 2200,
            SpotlightCursorSuppressInFullscreen = true,
            SpotlightCursorSuppressInGaming = true,
            DynamicCoreWheelAction = "Volume",
            DynamicCoreMiddleClickAction = "PlayPauseOrMute",
            DynamicCoreRightClickAction = "ContextMenu",
            DynamicCoreDoubleClickAction = "CommandSpace"
        }, runtimeApplyOverride);

    public ShortcutTransactionResult ApplyNonGlobalBindings(
        ShortcutNonGlobalBindingsDocument bindings,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        if (bindings is null)
            return new(false, false, "Apply non-global bindings", "Null non-global bindings.");

        return Execute(
            "Update customizable non-global bindings",
            s => ShortcutProfilePortabilityService.ApplyNonGlobalBindings(bindings, s, _nonGlobalServicesProvider()),
            runtimeApplyOverride: runtimeApplyOverride);
    }

    public ShortcutTransactionResult ApplyApprovedImport(
        ShortcutProfileImportPlan plan,
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        if (plan is null || !plan.IsValid || plan.ValidatedDocument is null)
            return new(false, false, "Import shortcut profile", "Import plan is not valid or missing dry-run validation.");

        return Execute(
            "Apply approved shortcut profile import",
            s =>
            {
                bool applied = _portability.ApplyApprovedImport(plan, s, _appRulesProvider(), _nonGlobalServicesProvider());
                if (!applied)
                    throw new InvalidOperationException("Approved import could not be applied.");
            },
            runtimeApplyOverride: runtimeApplyOverride);
    }

    public ShortcutTransactionResult RollbackLastTransaction(
        Func<ShortcutApplyVerificationResult>? runtimeApplyOverride = null)
    {
        if (_lastCommittedBeforeSnapshot is null)
            return new(false, false, "Rollback last shortcut change", "No previous transaction snapshot available.");

        var target = _lastCommittedBeforeSnapshot;
        var current = CaptureSnapshot();
        var runtimeApply = runtimeApplyOverride ?? _defaultRuntimeApply;

        try
        {
            RestoreSnapshotInternal(target, runtimeApply);
            _lastCommittedBeforeSnapshot = current; // Allows toggling back if desired
            return new(Committed: true, RolledBack: true, Description: "Rolled back last shortcut change");
        }
        catch (Exception ex)
        {
            return new(Committed: false, RolledBack: false, Description: "Rollback last shortcut change", Error: ex.Message);
        }
    }

    private void RestoreSnapshotInternal(
        ShortcutSettingsSnapshot snapshot,
        Func<ShortcutApplyVerificationResult>? runtimeApply)
    {
        var ngSvc = _nonGlobalServicesProvider();
        _settingsStore.Update(s =>
        {
            s.DisabledGlobalShortcutIds = new HashSet<string>(snapshot.DisabledGlobalShortcutIds, StringComparer.OrdinalIgnoreCase);
            s.ClearedGlobalShortcutIds = new HashSet<string>(snapshot.ClearedGlobalShortcutIds, StringComparer.OrdinalIgnoreCase);
            s.LocalShortcutOverrides = new Dictionary<string, string>(snapshot.LocalShortcutOverrides, StringComparer.OrdinalIgnoreCase);
            s.DisabledLocalShortcutIds = new HashSet<string>(snapshot.DisabledLocalShortcutIds, StringComparer.OrdinalIgnoreCase);
            s.ClearedLocalShortcutIds = new HashSet<string>(snapshot.ClearedLocalShortcutIds, StringComparer.OrdinalIgnoreCase);
            s.SuppressGlobalHotkeysInGamingMode = snapshot.SuppressGlobalHotkeysInGamingMode;
            s.ShortcutKeyboardLayoutPreference = snapshot.ShortcutKeyboardLayoutPreference;

            foreach (var slot in ShortcutCatalogFactory.GlobalSlots)
            {
                if (snapshot.GlobalBindings.TryGetValue(slot.Id, out var pair))
                    slot.SetBinding(s, pair.Modifiers, pair.Key);
            }

            ShortcutProfilePortabilityService.ApplyNonGlobalBindings(snapshot.NonGlobalBindings, s, ngSvc);
        });

        SyncWindowPeekShortcutFromSettings();

        if (snapshot.AppRulesSnapshot is not null)
        {
            _appRulesProvider()?.ReplaceDocument(snapshot.AppRulesSnapshot);
        }
        else if (_hasCreatedAppRules())
        {
            _appRulesProvider()?.ReplaceDocument(new ShortcutAppRulesDocument
            {
                SuppressGlobalHotkeysInGamingMode = snapshot.SuppressGlobalHotkeysInGamingMode
            });
        }

        try { runtimeApply?.Invoke(); } catch { }
    }

    private void SyncWindowPeekShortcutFromSettings()
    {
        var peek = _windowPeekProvider();
        if (peek is null) return;
        var s = _settingsStore.Current;
        var cfg = peek.GetConfig();
        if (!string.Equals(cfg.ShortcutModifiers, s.WindowPeekModifiers, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(cfg.ShortcutKey, s.WindowPeekKey, StringComparison.OrdinalIgnoreCase))
        {
            cfg.ShortcutModifiers = s.WindowPeekModifiers;
            cfg.ShortcutKey = s.WindowPeekKey;
            peek.UpdateConfig(cfg);
        }
    }
}
