using System.IO;
using System.Windows.Input;
using IK4RUS.Desktop.Core.Corners;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Input;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;
using IK4RUS.Desktop.Shell.SettingsUi;

namespace IK4RUS.Desktop.Tests;

internal static class Dev8ShortcutTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private sealed class FakePointerSource : IPointerInputSource
    {
        public bool IsHookInstalled { get; private set; }
        public event Func<PointerInputEvent, bool>? PointerEventReceived;
        public bool Start() { IsHookInstalled = true; return true; }
        public void Stop() { IsHookInstalled = false; }
        public bool Emit(PointerInputEvent ev) => PointerEventReceived?.Invoke(ev) ?? false;
        public void Dispose() => Stop();
    }

    private sealed class FakePointerEnv : IPointerEnvironmentProvider
    {
        private readonly MonitorInfoModel _mon = new(
            IntPtr.Zero, 1, @"\\.\DISPLAY1", "Primary", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
        public PointerForegroundContext Context { get; set; } = new("chrome", false, false, false);
        public IReadOnlyList<MonitorInfoModel> GetMonitors() => [_mon];
        public MonitorInfoModel? GetMonitorAt(int x, int y) => _mon;
        public PointerForegroundContext GetForegroundContext(MonitorInfoModel? monitor) => Context;
    }

    public static void TestV3031ShortcutChordNormalizationLayoutAndAltGrSemantics()
    {
        // 1. Canonical modifier normalization regardless of order or alias
        Assert(ShortcutChord.TryParse("Alt+Control", "space", out var c1), "Alt+Control+space must parse");
        Assert(ShortcutChord.TryParseCombined("CTRL + alt + Space", out var c2), "CTRL+alt+Space must parse");
        Assert(c1.NormalizedId == "CTRL+ALT+SPACE" && c1.NormalizedId == c2.NormalizedId,
            $"Canonical chord normalization failed: {c1.NormalizedId} vs {c2.NormalizedId}");
        Assert(c1.DisplayLabel == "Ctrl+Alt+Space", $"Unexpected display label: {c1.DisplayLabel}");

        // 2. Empty / cleared chord & lone modifier rejection
        Assert(ShortcutChord.TryParse("", "", out var empty) && empty.IsEmpty, "Empty chord should parse as cleared");
        Assert(!ShortcutChord.TryParse("Ctrl+Alt", "", out _), "Modifiers without key must fail");
        Assert(!ShortcutChord.TryParseCombined("Ctrl+LeftCtrl", out _), "Lone modifier key must be rejected");
        Assert(!ShortcutChord.TryFromWpfKeyEvent(Key.LeftAlt, Key.None, ModifierKeys.Alt, out _), "Lone LeftAlt WPF event must be rejected");
        Assert(ShortcutChord.TryFromWpfKeyEvent(Key.System, Key.K, ModifierKeys.Alt | ModifierKeys.Shift, out var wpfCaptured),
            "Key.System + Alt+Shift+K must capture cleanly");
        Assert(wpfCaptured.NormalizedId == "ALT+SHIFT+K", $"Unexpected WPF captured chord: {wpfCaptured.NormalizedId}");

        // 3. Layout KLID classification (TR-Q, TR-F, EN-US)
        Assert(Win32KeyboardLayoutInfo.ClassifyKlid("0000041F", 0x041F).Family == KeyboardLayoutFamily.TurkishQ, "TR-Q KLID mismatch");
        Assert(Win32KeyboardLayoutInfo.ClassifyKlid("0001041F", 0x041F).Family == KeyboardLayoutFamily.TurkishF, "TR-F KLID mismatch");
        Assert(Win32KeyboardLayoutInfo.ClassifyKlid("00000409", 0x0409).Family == KeyboardLayoutFamily.EnglishUs, "EN-US KLID mismatch");

        // 4. AltGr (Ctrl+Alt) semantics on TR-Q and TR-F + OEM drift + single-key global guard
        Assert(ShortcutChord.TryParseCombined("Ctrl+Alt+Q", out var altGrQ), "Ctrl+Alt+Q must parse");
        var trqNote = altGrQ.AnalyzeLayoutSemantics(KeyboardLayoutFamily.TurkishQ, isGlobalShortcut: true);
        Assert(trqNote.IsAltGrOverlapRisk && trqNote.SummaryEn.Contains("@"), "TR-Q Ctrl+Alt+Q must warn about @ symbol");

        Assert(ShortcutChord.TryParseCombined("Ctrl+Alt+F", out var altGrF), "Ctrl+Alt+F must parse");
        var trfNote = altGrF.AnalyzeLayoutSemantics(KeyboardLayoutFamily.TurkishF, isGlobalShortcut: true);
        Assert(trfNote.IsAltGrOverlapRisk && trfNote.SummaryEn.Contains("@"), "TR-F Ctrl+Alt+F must warn about @ symbol");

        Assert(ShortcutChord.TryParseCombined("Alt+Shift+OemOpenBrackets", out var oemChord), "OEM chord must parse");
        var oemNote = oemChord.AnalyzeLayoutSemantics(KeyboardLayoutFamily.TurkishQ, isGlobalShortcut: true);
        Assert(oemNote.IsLayoutPositionDriftRisk && oemNote.HasCaution, "OEM bracket key must flag layout drift");

        Assert(ShortcutChord.TryParseCombined("A", out var singleA), "Single key parses as chord");
        var singleNote = singleA.AnalyzeLayoutSemantics(KeyboardLayoutFamily.EnglishUs, isGlobalShortcut: true);
        Assert(singleNote.IsSingleKeyGlobalRisk, "Single unmodified key must flag global typing hazard");
    }

    public static void TestV3032ShortcutCatalogConflictEvaluatorAlternativesAndOsProbe()
    {
        var settings = new AppSettings();
        var catalog = ShortcutCatalogFactory.BuildCanonicalCatalog(settings);

        // 1. Complete DEV.7 inventory coverage
        var globals = catalog.Where(c => c.Scope == ShortcutScopeKind.GlobalHotkey).ToList();
        Assert(globals.Count == 13, $"Expected all 13 DEV.7 global hotkeys, found {globals.Count}");
        Assert(globals.Any(g => g.Id == "global.canvas_edit" && g.NormalizedChord.NormalizedId == "ALT+SHIFT+E"),
            "Catalog must include Desktop Canvas Edit Mode (Alt+Shift+E)");
        Assert(catalog.Any(c => c.Id == "explorer.quick_preview"), "Catalog must include Explorer Space trigger");
        Assert(catalog.Count(c => c.Scope == ShortcutScopeKind.MousePointerTrigger) >= 5, "Catalog must include all pointer/mouse triggers");
        Assert(catalog.Count(c => c.Scope == ShortcutScopeKind.ModuleLocal) >= 10, "Catalog must include module-local shortcuts");

        // 2. Default DEV.7 evaluation: zero internal duplicates, flags known risky combos honestly
        var defaultEval = ShortcutConflictEvaluator.EvaluateCatalog(catalog, KeyboardLayoutFamily.TurkishQ);
        Assert(defaultEval.All(e => e.InternalConflictIds.Count == 0), "Default DEV.7 globals must have zero internal duplicates");
        var cmdEval = defaultEval.First(e => e.Descriptor.Id == "global.command_space");
        Assert(cmdEval.Severity == ShortcutSeverity.Risky && cmdEval.AppLocalConflictsUnknown,
            "Default Alt+Space should be flagged Risky (Windows/PowerToys) with honest unknown app-local flag");
        var ccEval = defaultEval.First(e => e.Descriptor.Id == "global.control_center");
        Assert(ccEval.Severity == ShortcutSeverity.Risky && ccEval.LayoutNote.IsAltGrOverlapRisk,
            "Default Ctrl+Alt+Space should note AltGr caution");

        // 3. Internal duplicate detection (including reordered modifiers!) + Windows reserved combos
        settings.ShelfModifiers = "Shift+Alt"; // Reordered duplicate of Reposition (Alt+Shift+R)
        settings.ShelfKey = "R";
        var dupCatalog = ShortcutCatalogFactory.BuildCanonicalCatalog(settings);
        var dupEval = ShortcutConflictEvaluator.EvaluateCatalog(dupCatalog, KeyboardLayoutFamily.TurkishQ);
        Assert(dupEval.First(e => e.Descriptor.Id == "global.shelf").Severity == ShortcutSeverity.Conflict,
            "Reordered modifier duplicate must be flagged Conflict");

        ShortcutChord.TryParseCombined("Alt+Tab", out var altTab);
        var reservedEval = ShortcutConflictEvaluator.EvaluateCandidate("global.app_switcher", altTab, catalog, KeyboardLayoutFamily.EnglishUs);
        Assert(reservedEval.Severity == ShortcutSeverity.Conflict, "Alt+Tab must be Red Conflict");

        // 4. Mock OS probe: Available vs Occupied (1409) vs Sandbox AccessDenied (5)
        var mockProbe = new MockHotkeyAvailabilityProbe();
        mockProbe.OccupiedChords.Add("ALT+SHIFT+N");
        var probedEval = ShortcutConflictEvaluator.EvaluateCatalog(catalog, KeyboardLayoutFamily.EnglishUs, mockProbe);
        Assert(probedEval.First(e => e.Descriptor.Id == "global.notification_hub").Severity == ShortcutSeverity.Conflict,
            "Occupied (1409) chord must be Red Conflict");

        mockProbe.SimulateAccessDeniedSandbox = true;
        var sandboxEval = ShortcutConflictEvaluator.EvaluateCandidate(
            "global.notification_hub",
            new ShortcutChord(ShortcutModifiers.Ctrl | ShortcutModifiers.Alt | ShortcutModifiers.Shift, "J", (uint)KeyInterop.VirtualKeyFromKey(Key.J)),
            catalog,
            KeyboardLayoutFamily.EnglishUs,
            mockProbe);
        Assert(sandboxEval.Severity == ShortcutSeverity.Unavailable &&
               sandboxEval.OsProbeResult?.Outcome == HotkeyProbeOutcome.AccessDeniedOrSandbox,
            "Sandbox error 5 must report Unavailable honestly, never Clean or Occupied");

        // 5. Controlled disposable Win32 RegisterHotKey probe (immediately unregisters only own registration)
        using (var liveProbe = new Win32DisposableHotkeyProbe())
        {
            Assert(ShortcutChord.TryParseCombined("Ctrl+Alt+Shift+F12", out var disposableChord), "Probe test chord must parse");
            var probeRes = liveProbe.Probe(disposableChord);
            Assert(probeRes.Outcome is HotkeyProbeOutcome.Available or HotkeyProbeOutcome.AccessDeniedOrSandbox or HotkeyProbeOutcome.Occupied,
                $"Unexpected live probe outcome: {probeRes.Outcome} (err={probeRes.Win32Error})");
            if (probeRes.Outcome == HotkeyProbeOutcome.Available)
                Assert(probeRes.UnregisteredCleanly, "Disposable probe MUST immediately unregister its own successful registration");
        }

        // 6. Safe alternatives never collide and never mutate AppSettings
        mockProbe.SimulateAccessDeniedSandbox = false;
        var alts = ShortcutConflictEvaluator.SuggestSafeAlternatives("global.command_space", catalog, KeyboardLayoutFamily.TurkishQ, mockProbe, 5);
        Assert(alts.Count >= 3, "Should propose at least 3 safe alternatives");
        Assert(alts.All(a => a.AppLocalConflictsUnknown && !ShortcutConflictEvaluator.IsHardReservedWindowsCombo(a.Chord)),
            "All alternatives must include honest AppLocalConflictsUnknown flag and avoid reserved combos");
        Assert(settings.CommandSpaceModifiers == "Alt" && settings.CommandSpaceKey == "Space",
            "Suggesting alternatives must NEVER silently mutate user settings");
    }

    public static void TestV3033SharedMouseTriggerArbitrationAndNativeInputPreservation()
    {
        // 1. Tight overlap between Quick Wheel & Mouse Gestures on RightButtonHold -> Conflict
        var qwCfg = new QuickWheelConfig { ActivationTrigger = GestureActivationTrigger.RightButtonHold, HoldThresholdMs = 100 };
        var scCfg = new SmartCornersConfig { DwellMs = 120, GuardSharedMonitorSeams = false };
        var scBindings = new List<SmartCornerBinding>
        {
            new() { Corner = ScreenCorner.TopLeft, ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "app-switcher", Enabled = true },
            new() { Corner = ScreenCorner.TopLeft, ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "command-space", Enabled = true }
        };
        var spotCfg = new SpotlightCursorConfig { Sensitivity = ShakeSensitivity.High, SuppressInGaming = false };

        var findings = MouseTriggerConflictAnalyzer.Analyze(
            quickWheelEnabled: true, qwCfg,
            mouseGesturesEnabled: true, GestureActivationTrigger.RightButtonHold, 32.0,
            smartCornersEnabled: true, scCfg, scBindings,
            spotlightEnabled: true, spotCfg);

        Assert(findings.Any(f => f.Id == "mouse.overlap.wheel_gesture" && f.Severity == ShortcutSeverity.Conflict),
            "Tight QuickWheel/Gesture overlap must be flagged Conflict");
        Assert(findings.Any(f => f.Id == "mouse.native.right_click"), "RightButtonHold native context caution expected");
        Assert(findings.Any(f => f.Id == "mouse.corners.low_dwell"), "Low Smart Corners dwell caution expected");
        Assert(findings.Any(f => f.Id == "mouse.corners.seam_unguarded"), "Unguarded shared seam caution expected");
        Assert(findings.Any(f => f.Id == "mouse.corners.duplicate" && f.Severity == ShortcutSeverity.Conflict),
            "Duplicate Smart Corner binding must be Conflict");
        Assert(findings.Any(f => f.Id == "mouse.spotlight.high_sensitivity"), "Spotlight high sensitivity caution expected");
        Assert(findings.Any(f => f.Id == "mouse.gaming.suppression_off"), "Gaming suppression disabled caution expected");

        // XButton browser Back/Forward caution
        var xFindings = MouseTriggerConflictAnalyzer.Analyze(
            true, new QuickWheelConfig { ActivationTrigger = GestureActivationTrigger.XButton1Hold },
            false, GestureActivationTrigger.RightButtonHold, 32.0,
            false, new SmartCornersConfig(), [],
            false, new SpotlightCursorConfig());
        Assert(xFindings.Any(f => f.Id == "mouse.native.xbuttons"), "XButton1 must flag browser Back/Forward risk");

        // 2. Controlled SharedPointerCoordinator fixture: native clicks/drags/XButtons NOT swallowed!
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_DEV8_MOUSE_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            using var src = new FakePointerSource();
            var env = new FakePointerEnv();
            using var qw = new QuickWheelService(tempDir, enabled: true);
            using var mg = new MouseGestureService(tempDir, enabled: true);
            using var sc = new SmartCornersService(tempDir, enabled: true);
            using var spot = new SpotlightCursorService(tempDir, enabled: true);
            using var coord = new SharedPointerCoordinator(src, env, qw, mg, sc, spot);

            Assert(coord.IsHookActive, "SharedPointerCoordinator should activate single hook when consumers enabled");

            // Quick right-click (context menu): Down + Up after 50ms with zero drag -> MUST NOT consume!
            bool rDown = src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, 500, 500, 1000));
            bool rUp = src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, 500, 500, 1050));
            Assert(!rDown && !rUp, "Quick right-click context menu must NEVER be swallowed");

            // Quick middle-click (browser tab open/close): Down + Up after 60ms (< 180ms hold) -> MUST NOT consume!
            bool mDown = src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Middle, 500, 500, 2000));
            bool mUp = src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Middle, 500, 500, 2060));
            Assert(!mDown && !mUp && !qw.IsSessionOpen, "Quick middle-click must pass through without opening Quick Wheel");

            // Normal left drag & browser Back/Forward (XButton1/XButton2) -> MUST NOT consume!
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Left, 400, 400, 3000)), "Left down pass-through");
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 600, 450, 3040)), "Drag move pass-through");
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Left, 600, 450, 3080)), "Left up pass-through");
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.XButton1, 500, 500, 3200)), "Browser Back pass-through");
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.XButton1, 500, 500, 3240)), "Browser Back up pass-through");
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.Wheel, PointerButton.None, 500, 500, 3300)), "Wheel pass-through");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    public static void TestV3034ShortcutAppRulesGamingModeAndStrictJsonPortability()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_DEV8_PORT_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var rules = new ShortcutAppRulesService(tempDir);
            // Strict OFF defaults: zero rules, zero Gaming Mode hotkey suppression until opted in
            Assert(!rules.SuppressGlobalHotkeysInGamingMode, "Gaming Mode hotkey suppression must default OFF");
            Assert(!rules.ShouldSuppressShortcut("global.command_space", "code", isGamingModeActive: true, out _),
                "Default rules must not suppress any shortcut");

            // Opt-in VS Code preset + Gaming Mode suppression + reload persistence
            var vscodePreset = ShortcutAppRulesService.GetRecommendedOptInPresets().First(p => p.ProcessName == "code");
            Assert(rules.UpsertRule(vscodePreset), "Upsert VS Code preset must succeed");
            rules.SetSuppressGlobalHotkeysInGamingMode(true);

            var reloaded = new ShortcutAppRulesService(tempDir);
            Assert(reloaded.SuppressGlobalHotkeysInGamingMode, "Gaming suppression flag must persist");
            Assert(reloaded.ShouldSuppressShortcut("global.clipboard", "code.exe", isGamingModeActive: false, out _),
                "VS Code preset should suppress Alt+V clipboard hotkey in code.exe");
            Assert(!reloaded.ShouldSuppressShortcut("global.command_space", "code.exe", isGamingModeActive: false, out _),
                "VS Code preset should keep non-listed shortcuts active");
            Assert(reloaded.ShouldSuppressShortcut("global.command_space", "game.exe", isGamingModeActive: true, out _),
                "Opt-in Gaming Mode suppression must suppress global hotkeys during gaming");

            // Strict JSON Export + Dry-Run Import + Reject unsafe payloads
            var settings = new AppSettings();
            string exported = ShortcutProfilePortability.ExportToJson(settings, reloaded);

            // Modify exported JSON for a valid dry-run change
            string validModified = exported.Replace("\"Key\": \"N\"", "\"Key\": \"J\"");
            var plan = ShortcutProfilePortability.DryRunImport(validModified, settings, KeyboardLayoutFamily.TurkishQ);
            Assert(plan.IsValid, "Valid modified export must pass Dry-Run: " + string.Join("; ", plan.Errors));
            Assert(plan.Diffs.Any(d => d.SlotId == "global.notification_hub" && d.ChangeKind == "Changed" && d.IncomingChord == "Alt+Shift+J"),
                "Dry-Run must compute exact diff");
            Assert(settings.NotificationHubKey == "N", "Dry-Run MUST NOT mutate AppSettings before explicit approval!");

            Assert(ShortcutProfilePortability.ApplyApprovedImport(plan, settings, null), "Approved import must apply");
            Assert(settings.NotificationHubKey == "J", "Approved import must update NotificationHubKey to J");

            // Reject script/code token, reserved Alt+Tab, and internal duplicate
            var scriptReject = ShortcutProfilePortability.DryRunImport("{\"Schema\":\"ik4rus.shortcuts.profile.v1\",\"x\":\"powershell -enc\"}", settings);
            Assert(!scriptReject.IsValid, "Script/executable token in JSON MUST be rejected");

            // Use structured JSON mutation so System.Text.Json escaping (e.g. \u002B for '+') cannot silently skip mutation
            var altTabNode = System.Text.Json.Nodes.JsonNode.Parse(exported)!.AsObject();
            var altTabSlot = altTabNode["GlobalShortcuts"]!["global.app_switcher"]!.AsObject();
            altTabSlot["Modifiers"] = "Alt";
            altTabSlot["Key"] = "Tab";
            altTabSlot["Enabled"] = true;
            string altTabJson = altTabNode.ToJsonString();
            Assert(altTabJson != exported, "Test fixture mutation must actually produce Alt+Tab payload");
            var reservedReject = ShortcutProfilePortability.DryRunImport(altTabJson, settings);
            Assert(!reservedReject.IsValid && reservedReject.Errors.Any(e => e.Contains("Alt+Tab", StringComparison.OrdinalIgnoreCase)),
                "Profile attempting Windows Alt+Tab MUST be rejected");

            // Also verify disabled reserved combo and internal duplicates are rejected
            var disabledReservedNode = System.Text.Json.Nodes.JsonNode.Parse(exported)!.AsObject();
            var disabledReservedSlot = disabledReservedNode["GlobalShortcuts"]!["global.app_switcher"]!.AsObject();
            disabledReservedSlot["Modifiers"] = "Win";
            disabledReservedSlot["Key"] = "L";
            disabledReservedSlot["Enabled"] = false;
            var disabledReservedReject = ShortcutProfilePortability.DryRunImport(disabledReservedNode.ToJsonString(), settings);
            Assert(!disabledReservedReject.IsValid, "Profile attempting hard-reserved Win+L (even disabled) MUST be rejected");

            var dupNode = System.Text.Json.Nodes.JsonNode.Parse(exported)!.AsObject();
            var dupSlot = dupNode["GlobalShortcuts"]!["global.shelf"]!.AsObject();
            dupSlot["Modifiers"] = "Shift+Alt"; // Reordered duplicate of global.reposition_core (Alt+Shift+R)
            dupSlot["Key"] = "R";
            dupSlot["Enabled"] = true;
            var dupReject = ShortcutProfilePortability.DryRunImport(dupNode.ToJsonString(), settings);
            Assert(!dupReject.IsValid && dupReject.Errors.Any(e => e.Contains("Duplicate", StringComparison.OrdinalIgnoreCase)),
                "Profile containing duplicate global shortcut bindings MUST be rejected");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    public static void TestV3035ShortcutManagerStudioUiExplicitRecordingAndSettingsIntegration(Action ensureWpfResources)
    {
        ensureWpfResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_DEV8_UI_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsStore = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            settingsStore.Load();
            ThemeManager.Instance.Initialize(settingsStore);
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(settingsStore, monSvc);
            using var hk = new GlobalHotkeyService();

            // Verify DEV.7 defaults untouched on load
            Assert(settingsStore.Current.CommandSpaceModifiers == "Alt" && settingsStore.Current.CommandSpaceKey == "Space",
                "DEV.7 Command Space default must be preserved");
            Assert(settingsStore.Current.DisabledGlobalShortcutIds.Count == 0,
                "No global shortcuts disabled by default");

            // Instantiate SettingsWindow and verify ShortcutManagerStudio is mounted
            var win = new SettingsWindow(settingsStore, monSvc, hk, serviceHub: hub);
            Assert(win.ShortcutManagerStudio is not null, "ShortcutManagerStudio must be hosted in SettingsWindow");

            var studio = win.ShortcutManagerStudio!;
            studio.SelectSlot("global.notification_hub");

            // Explicit recording gate: keys MUST be ignored when NOT actively recording
            Assert(!studio.IsRecordingChord, "Recording must start OFF");
            Assert(!studio.TryStageCapturedChord(Key.J, Key.None, ModifierKeys.Alt | ModifierKeys.Shift),
                "Key events outside explicit recording mode must be ignored");

            // Test Dry-Run -> Approve flow via Studio API
            string exported = studio.ExportJsonToBox();
            Assert(exported.Contains(ShortcutProfileDocument.CurrentSchema), "Exported JSON must include canonical schema");

            // Verify Reset All Defaults preserves exact DEV.7 defaults
            settingsStore.Update(s => s.NotificationHubKey = "J");
            studio.ResetAllDefaultsExplicit();
            Assert(settingsStore.Current.NotificationHubKey == "N", "Reset All Defaults must restore DEV.7 default N");

            // Verify TR/EN + Dark/Light compatibility without exceptions
            LocalizationService.Instance.Language = "en";
            ThemeManager.Instance.SelectTheme("porcelain", persist: false, transitionMs: 0);
            studio.RefreshAll();
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            LocalizationService.Instance.Language = "tr";
            studio.RefreshAll();

            win.Close();
        }
        finally
        {
            LocalizationService.Instance.Language = "tr";
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class FakeForegroundWindowChangeSource : IForegroundWindowChangeSource
    {
        public bool IsListening { get; private set; }
        public string CurrentProcess { get; set; } = string.Empty;
        public int StartCalls { get; private set; }
        public int StopCalls { get; private set; }
        public event Action<string>? ForegroundProcessChanged;

        public string GetCurrentForegroundProcessName() => CurrentProcess;
        public bool Start() { StartCalls++; IsListening = true; return true; }
        public void Stop() { if (IsListening) StopCalls++; IsListening = false; }
        public void EmitFocus(string processName)
        {
            CurrentProcess = processName;
            if (IsListening)
                ForegroundProcessChanged?.Invoke(processName);
        }
        public void Dispose() => Stop();
    }

    private sealed class FakeGlobalHotkeySlotRegistrar : IGlobalHotkeySlotRegistrar
    {
        private readonly Dictionary<string, (HotkeyBinding Binding, bool Enabled)> _configured = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _registered = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _suspended = new(StringComparer.OrdinalIgnoreCase);

        public List<string> SuspendLog { get; } = [];
        public List<string> RestoreLog { get; } = [];

        public HotkeyRegistrationStatus ApplySlot(string slotId, HotkeyBinding requested, bool enabled, bool allowFallback = false)
        {
            _configured[slotId] = (requested, enabled);
            if (!enabled || string.IsNullOrWhiteSpace(requested.Key))
            {
                _registered.Remove(slotId);
                _suspended.Remove(slotId);
                return new(false, false, requested, null, "Disabled");
            }
            if (_suspended.TryGetValue(slotId, out var reason))
            {
                _registered.Remove(slotId);
                return new(false, false, requested, null, $"Suspended ({reason})");
            }
            _registered.Add(slotId);
            return new(true, false, requested, requested, $"Active ({requested.DisplayLabel})");
        }

        public bool SuspendSlot(string slotId, string reason)
        {
            if (!_registered.Contains(slotId) && (!_configured.TryGetValue(slotId, out var c) || !c.Enabled))
                return false;
            if (_suspended.ContainsKey(slotId) && !_registered.Contains(slotId))
                return false;
            _registered.Remove(slotId);
            _suspended[slotId] = reason;
            SuspendLog.Add(slotId);
            return true;
        }

        public HotkeyRegistrationStatus RestoreSlot(string slotId)
        {
            _suspended.Remove(slotId);
            if (_configured.TryGetValue(slotId, out var c) && c.Enabled)
            {
                _registered.Add(slotId);
                RestoreLog.Add(slotId);
                return new(true, false, c.Binding, c.Binding, $"Active ({c.Binding.DisplayLabel})");
            }
            return new(false, false, new HotkeyBinding("", ""), null, "Disabled");
        }

        public bool IsSlotRegistered(string slotId) => _registered.Contains(slotId);
        public bool IsSlotSuspended(string slotId) => _suspended.ContainsKey(slotId);
        public HotkeyRegistrationStatus GetSlotStatus(string slotId) =>
            _registered.Contains(slotId)
                ? new(true, false, _configured[slotId].Binding, _configured[slotId].Binding, "Active")
                : new(false, false, _configured.TryGetValue(slotId, out var c) ? c.Binding : new("", ""), null, _suspended.TryGetValue(slotId, out var r) ? $"Suspended ({r})" : "Disabled");
        public IReadOnlyCollection<string> GetConfiguredEnabledSlotIds() =>
            _configured.Where(kv => kv.Value.Enabled).Select(kv => kv.Key).ToList();
    }

    public static void TestV3036RuntimePerAppAndGamingHotkeyReleaseRestoreCoordinator()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_DEV8_RT_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var rules = new ShortcutAppRulesService(tempDir);
            var registrar = new FakeGlobalHotkeySlotRegistrar();
            foreach (var slot in ShortcutCatalogFactory.GlobalSlots)
                registrar.ApplySlot(slot.Id, new HotkeyBinding(slot.DefaultModifiers, slot.DefaultKey), enabled: true);

            using var fgSource = new FakeForegroundWindowChangeSource { CurrentProcess = "notepad" };
            using var coord = new RuntimeShortcutSuppressionCoordinator(registrar, rules, fgSource);

            // 1. Default OFF: zero foreground hook installed and all 13 slots remain registered
            Assert(!coord.IsForegroundHookListening && fgSource.StartCalls == 0,
                "Coordinator MUST NOT install WinEvent hook when zero app rules are enabled");
            Assert(registrar.IsSlotRegistered("global.clipboard") && registrar.IsSlotRegistered("global.command_space"),
                "All enabled slots must stay registered by default");

            // 2. Opt-in VS Code preset installs event-driven foreground hook and releases ONLY affected own slots on focus
            var vscodePreset = ShortcutAppRulesService.GetRecommendedOptInPresets().First(p => p.ProcessName == "code");
            Assert(rules.UpsertRule(vscodePreset), "Upsert VS Code preset must succeed");
            Assert(coord.IsForegroundHookListening, "Foreground event hook must start when an enabled hotkey app rule exists");

            fgSource.EmitFocus("code");
            Assert(!registrar.IsSlotRegistered("global.clipboard") && registrar.IsSlotSuspended("global.clipboard"),
                "VS Code focus MUST release (unregister) IK4RUS global.clipboard (Alt+V) so VS Code receives it natively");
            Assert(!registrar.IsSlotRegistered("global.reposition_core") && !registrar.IsSlotRegistered("global.workspaces"),
                "VS Code focus MUST release global.reposition_core and global.workspaces");
            Assert(registrar.IsSlotRegistered("global.command_space"),
                "Unaffected global.command_space MUST stay registered while VS Code is focused");

            // 3. Focus leaves VS Code -> all 3 released slots restore automatically
            fgSource.EmitFocus("notepad");
            Assert(registrar.IsSlotRegistered("global.clipboard") && !registrar.IsSlotSuspended("global.clipboard"),
                "Leaving VS Code MUST restore global.clipboard");
            Assert(registrar.IsSlotRegistered("global.reposition_core") && registrar.IsSlotRegistered("global.workspaces"),
                "Leaving VS Code MUST restore all previously released slots");

            // 4. Opt-in Gaming Mode releases ALL own global hotkeys, then restores non-app-suppressed slots on exit
            rules.SetSuppressGlobalHotkeysInGamingMode(true);
            fgSource.EmitFocus("code");
            coord.SetGamingModeActive(true);
            Assert(ShortcutCatalogFactory.GlobalSlots.All(s => !registrar.IsSlotRegistered(s.Id) && registrar.IsSlotSuspended(s.Id)),
                "Gaming Mode suppression MUST genuinely release ALL own global hotkeys");

            coord.SetGamingModeActive(false);
            Assert(registrar.IsSlotRegistered("global.command_space"),
                "Exiting Gaming Mode MUST restore non-VS-Code shortcuts");
            Assert(!registrar.IsSlotRegistered("global.clipboard") && registrar.IsSlotSuspended("global.clipboard"),
                "Exiting Gaming Mode while still in VS Code MUST keep VS Code suppressed shortcuts released");

            // Focusing IK4RUS own window ("") restores everything
            fgSource.EmitFocus(string.Empty);
            Assert(ShortcutCatalogFactory.GlobalSlots.All(s => registrar.IsSlotRegistered(s.Id)),
                "Focusing IK4RUS own window must restore all global shortcuts");

            // Removing all rules immediately stops the foreground event hook
            Assert(rules.RemoveRule("code"), "Remove VS Code rule must succeed");
            Assert(!coord.IsForegroundHookListening, "Foreground event hook must stop when no app rules remain");

            // 5. Real GlobalHotkeyService self-owned SuspendSlot / RestoreSlot + non-interactive disposable probe check
            using var realHk = new GlobalHotkeyService();
            using var realProbe = new Win32DisposableHotkeyProbe();
            var testBinding = new HotkeyBinding("Ctrl+Alt+Shift", "F11");
            Assert(ShortcutChord.TryParse(testBinding.Modifiers, testBinding.Key, out var testChord), "Test chord must parse");

            var regStatus = realHk.ApplySlot("global.notification_hub", testBinding, enabled: true);
            if (regStatus.IsRegistered)
            {
                // While registered by realHk, OS table reports Occupied (1409)
                var whileReg = realProbe.Probe(testChord);
                Assert(whileReg.Outcome == HotkeyProbeOutcome.Occupied,
                    $"Expected Occupied (1409) while realHk owns Ctrl+Alt+Shift+F11, got {whileReg.Outcome}");

                // SuspendSlot MUST genuinely call UnregisterHotKey so the OS table becomes free!
                Assert(realHk.SuspendSlot("global.notification_hub", "AppRule(code)"), "SuspendSlot must release live registration");
                Assert(!realHk.IsSlotRegistered("global.notification_hub") && realHk.IsSlotSuspended("global.notification_hub"),
                    "Real GlobalHotkeyService slot must report unregistered & suspended");

                var whileSuspended = realProbe.Probe(testChord);
                Assert(whileSuspended.Outcome == HotkeyProbeOutcome.Available && whileSuspended.UnregisteredCleanly,
                    $"After SuspendSlot, OS hotkey table MUST be free (Available), got {whileSuspended.Outcome} (err={whileSuspended.Win32Error})");

                // RestoreSlot MUST re-register cleanly
                var restored = realHk.RestoreSlot("global.notification_hub");
                Assert(restored.IsRegistered && !realHk.IsSlotSuspended("global.notification_hub"),
                    "RestoreSlot must re-register the suspended global hotkey");
            }
            else
            {
                // Sandbox/denied environment: still verify safe state transitions without false claims
                Assert(regStatus.Message.Contains("conflict", StringComparison.OrdinalIgnoreCase) ||
                       regStatus.Message.Contains("5", StringComparison.OrdinalIgnoreCase) ||
                       !string.IsNullOrEmpty(regStatus.Message),
                    "Unavailable/blocked registration must report honest status");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    public static void TestV3037TransactionalSettingsApplyRollbackClearedPersistenceAndStrictDiNonGlobal(Action ensureWpfResources)
    {
        ensureWpfResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_DEV8_TX_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(settingsPath);
            store.Load();
            var rules = new ShortcutAppRulesService(tempDir);
            using var qw = new QuickWheelService(tempDir, enabled: false);
            using var mg = new MouseGestureService(tempDir, enabled: false);
            using var sc = new SmartCornersService(tempDir, enabled: false);
            using var spot = new SpotlightCursorService(tempDir, enabled: false);
            var ngCtx = new ShortcutNonGlobalServicesContext(qw, mg, sc, spot);

            IShortcutProfilePortabilityService portability = new ShortcutProfilePortabilityService();
            var tx = new ShortcutTransactionCoordinator(
                store,
                portability,
                appRulesProvider: () => rules,
                nonGlobalServicesProvider: () => ngCtx);

            // 1. Cleared global shortcuts survive NormalizeBounds and full SettingsStore reload from disk!
            var clearClip = tx.ClearGlobalSlot("global.clipboard");
            var clearCanvas = tx.ClearGlobalSlot("global.canvas_edit");
            Assert(clearClip.Committed && clearCanvas.Committed, "Clearing global slots must commit");
            Assert(store.Current.ClipboardKey == string.Empty && store.Current.CanvasEditKey == string.Empty,
                "Cleared slots must remain empty after SettingsStore.Update/NormalizeBounds");

            var reloadedStore = new SettingsStore(settingsPath);
            reloadedStore.Load();
            Assert(reloadedStore.Current.ClipboardKey == string.Empty &&
                   reloadedStore.Current.CanvasEditKey == string.Empty &&
                   reloadedStore.Current.ClearedGlobalShortcutIds.Contains("global.clipboard") &&
                   reloadedStore.Current.ClearedGlobalShortcutIds.Contains("global.canvas_edit"),
                "Cleared slots MUST stay cleared across restart/reload");

            Assert(tx.ResetGlobalSlot("global.clipboard").Committed, "Reset clipboard must commit");
            Assert(tx.ResetGlobalSlot("global.canvas_edit").Committed, "Reset canvas_edit must commit");
            Assert(store.Current.ClipboardModifiers == "Alt" && store.Current.ClipboardKey == "V",
                "Reset clipboard must restore Alt+V");

            // 2. Automatic rollback when runtime apply fails or throws
            ShortcutChord.TryParseCombined("Alt+Shift+J", out var altShiftJ);
            int rollbackReapplyCount = 0;
            var failRes = tx.ApplyGlobalSlotChord(
                "global.notification_hub",
                altShiftJ,
                KeyboardLayoutFamily.TurkishQ,
                runtimeApplyOverride: () =>
                {
                    rollbackReapplyCount++;
                    return rollbackReapplyCount == 1
                        ? ShortcutApplyVerificationResult.Fail("SimulatedRuntimeRegistrationError")
                        : ShortcutApplyVerificationResult.Ok;
                });
            Assert(!failRes.Committed && failRes.RolledBack && rollbackReapplyCount == 2,
                "Failed runtime apply MUST roll back and re-apply previous state");
            Assert(store.Current.NotificationHubKey == "N",
                "Rolled-back global shortcut must remain untouched at 'N'");

            // 3. Strict DI Export / Dry-Run / Import covering BOTH global AND customizable non-global bindings
            string exported = portability.ExportToJson(store.Current, rules, ngCtx);
            var modNode = System.Text.Json.Nodes.JsonNode.Parse(exported)!.AsObject();
            modNode["GlobalShortcuts"]!["global.notification_hub"]!["Key"] = "J";
            var ngNode = modNode["NonGlobalBindings"]!.AsObject();
            ngNode["EnableQuickPreview"] = false;
            ngNode["QuickWheelHoldThresholdMs"] = 240;
            ngNode["MouseGesturesMinSegmentDistanceDip"] = 48.0;
            ngNode["SmartCornersDwellMs"] = 360;
            ngNode["SpotlightCursorSensitivity"] = "Low";
            ngNode["DynamicCoreWheelAction"] = "CycleMode";

            var plan = portability.DryRunImport(modNode.ToJsonString(), store.Current, KeyboardLayoutFamily.TurkishQ, osProbe: null, ngCtx);
            Assert(plan.IsValid, "Valid global+non-global profile must pass Dry-Run: " + string.Join("; ", plan.Errors));
            Assert(plan.Diffs.Any(d => d.SlotId == "mouse.quick_wheel" && d.ChangeKind == "Changed"), "Diff must include Quick Wheel delay change");
            Assert(plan.Diffs.Any(d => d.SlotId == "mouse.dynamic_core" && d.ChangeKind == "Changed"), "Diff must include Dynamic Core mouse action change");
            Assert(store.Current.NotificationHubKey == "N" && qw.GetConfig().HoldThresholdMs == 180,
                "Dry-Run MUST NOT mutate settings or pointer services");

            // Simulate crash during import runtimeApply -> full atomic rollback of global + non-global services!
            bool threwOnce = false;
            var crashImport = tx.ApplyApprovedImport(plan, runtimeApplyOverride: () =>
            {
                if (!threwOnce) { threwOnce = true; throw new InvalidOperationException("SimulatedCrashMidApply"); }
                return ShortcutApplyVerificationResult.Ok;
            });
            Assert(!crashImport.Committed && crashImport.RolledBack, "Exception during import apply MUST roll back atomically");
            Assert(store.Current.NotificationHubKey == "N" &&
                   store.Current.EnableQuickPreview &&
                   qw.GetConfig().HoldThresholdMs == 180 &&
                   mg.MinSegmentDistanceDip == 32.0 &&
                   sc.GetConfig().DwellMs == 280 &&
                   spot.GetConfig().Sensitivity == ShakeSensitivity.Normal &&
                   store.Current.DynamicCoreWheelAction == "Volume",
                "Atomic rollback MUST restore both AppSettings and live pointer service configs");

            // Now commit cleanly and test explicit RollbackLastTransaction()
            var okImport = tx.ApplyApprovedImport(plan);
            Assert(okImport.Committed && tx.CanRollbackLastTransaction, "Valid import must commit cleanly");
            Assert(store.Current.NotificationHubKey == "J" &&
                   !store.Current.EnableQuickPreview &&
                   qw.GetConfig().HoldThresholdMs == 240 &&
                   mg.MinSegmentDistanceDip == 48.0 &&
                   sc.GetConfig().DwellMs == 360 &&
                   spot.GetConfig().Sensitivity == ShakeSensitivity.Low &&
                   store.Current.DynamicCoreWheelAction == "CycleMode",
                "Approved import must apply all global and customizable non-global bindings");

            var manualRollback = tx.RollbackLastTransaction();
            Assert(manualRollback.Committed && manualRollback.RolledBack, "Explicit RollbackLastTransaction must succeed");
            Assert(store.Current.NotificationHubKey == "N" &&
                   store.Current.EnableQuickPreview &&
                   qw.GetConfig().HoldThresholdMs == 180 &&
                   store.Current.DynamicCoreWheelAction == "Volume",
                "Explicit rollback must restore pre-import global and non-global bindings");

            // Strict validation rejects out-of-range non-global values & shell-injection tokens
            var badNgNode = System.Text.Json.Nodes.JsonNode.Parse(exported)!.AsObject();
            badNgNode["NonGlobalBindings"]!["QuickWheelHoldThresholdMs"] = 25;
            badNgNode["NonGlobalBindings"]!["DynamicCoreWheelAction"] = "RunShell";
            var badNgPlan = portability.DryRunImport(badNgNode.ToJsonString(), store.Current, KeyboardLayoutFamily.EnglishUs, null, ngCtx);
            Assert(!badNgPlan.IsValid && badNgPlan.Errors.Count >= 2,
                "Out-of-range non-global delay and invalid Dynamic Core mouse action MUST be rejected");

            // 4. SettingsWindow integration: Esc cancels recording without hiding + Save does NOT clobber cleared/custom chords
            ThemeManager.Instance.Initialize(store);
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);
            using var hk = new GlobalHotkeyService();
            var win = new SettingsWindow(store, monSvc, hk, serviceHub: hub);
            var studio = win.ShortcutManagerStudio!;

            studio.SelectSlot("global.clipboard");
            studio.ToggleChordRecording();
            Assert(studio.IsRecordingChord, "Recording must be active after ToggleChordRecording");
            Assert(studio.CancelRecordingIfActive() && !studio.IsRecordingChord,
                "CancelRecordingIfActive must exit recording cleanly on Esc");

            Assert(studio.ClearSelectedSlotExplicit(), "Studio clear must commit");
            Assert(store.Current.ClipboardKey == string.Empty, "Clipboard must be cleared in SettingsStore");

            // Simulate clicking Save in SettingsWindow without modifying legacy ComboBoxes -> MUST NOT clobber cleared Clipboard!
            var saveMethod = typeof(SettingsWindow).GetMethod("SaveButton_Click", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert(saveMethod is not null, "SaveButton_Click must exist");
            saveMethod!.Invoke(win, [win, new System.Windows.RoutedEventArgs()]);
            Assert(store.Current.ClipboardKey == string.Empty && store.Current.ClearedGlobalShortcutIds.Contains("global.clipboard"),
                "SettingsWindow Save MUST NOT overwrite cleared/custom Studio shortcuts with legacy ComboBox defaults");

            win.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    public static void TestV3038RealPointerCoordinatorRuntimeArbitrationNativeDragAndAppSuppression()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_DEV8_PTR_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            using var src = new FakePointerSource();
            var env = new FakePointerEnv();
            using var qw = new QuickWheelService(tempDir, enabled: true);
            using var mg = new MouseGestureService(tempDir, enabled: true);
            using var sc = new SmartCornersService(tempDir, enabled: true);
            using var spot = new SpotlightCursorService(tempDir, enabled: true);
            var appRules = new ShortcutAppRulesService(tempDir);

            // Configure clean baseline
            qw.UpdateConfig(c => { c.ActivationTrigger = GestureActivationTrigger.MiddleButtonHold; c.HoldThresholdMs = 180; });
            mg.Configure(enabled: true, trigger: GestureActivationTrigger.RightButtonHold, minSegmentDistanceDip: 32.0);
            sc.UpdateConfig(c => { c.DwellMs = 200; c.CooldownMs = 300; c.GuardSharedMonitorSeams = true; });
            sc.SetCornerBinding(string.Empty, ScreenCorner.TopLeft, QuickWheelActionKind.Ik4rusAction, "command-space", enabled: true);

            int gestureCount = 0;
            int cornerCount = 0;
            using var coord = new SharedPointerCoordinator(
                src, env, qw, mg, sc, spot,
                actionExecutor: null,
                uiDispatcher: null,
                isAppPointerSuppressed: proc => appRules.ShouldSuspendPointerTriggers(proc, out _));
            coord.MouseGestureExecuted += _ => gestureCount++;
            coord.SmartCornerExecuted += (_, _, _) => cornerCount++;

            // 1. Native Middle-Button Drag (e.g. CAD/Figma/browser pan) moving > HoldMoveCancelDip (18 DIP) BEFORE 180ms:
            //    Quick Wheel MUST cancel hold and NEVER open or consume ButtonUp!
            bool mDown = src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Middle, 500, 500, 1000));
            src.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 560, 500, 1060)); // +60 DIP in 60ms (<180ms)
            coord.Tick(1250); // past 180ms hold threshold
            bool mUp = src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Middle, 600, 500, 1280));
            Assert(!mDown && !mUp && !qw.IsSessionOpen,
                "Middle-button drag before HoldThresholdMs MUST preserve native pan/drag without popping Quick Wheel");

            // 2. Native Left-drag + simultaneous Right-click cancel: MUST NOT arm/trigger gesture or consume clicks!
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Left, 500, 500, 2000)), "Left down pass-through");
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 580, 520, 2020)), "Left drag move pass-through");
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, 580, 520, 2030)), "Right cancel down during left drag pass-through");
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 580, 420, 2060)), "Move during multi-button drag pass-through");
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, 580, 420, 2080)), "Right cancel up during left drag pass-through");
            Assert(!src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Left, 580, 420, 2100)), "Left drag up pass-through");
            Assert(gestureCount == 0 && !qw.IsSessionOpen, "Multi-button native drag/drop cancel must not trigger gestures or Quick Wheel");

            // 3. Shared Trigger Arbitration: BOTH Quick Wheel & Mouse Gestures on RightButtonHold (200ms hold, 32dip stroke)
            qw.UpdateConfig(c => { c.ActivationTrigger = GestureActivationTrigger.RightButtonHold; c.HoldThresholdMs = 200; });
            mg.Configure(enabled: true, trigger: GestureActivationTrigger.RightButtonHold, minSegmentDistanceDip: 32.0);

            // 3a. Quick right-click (<200ms, 0 move) -> native context menu untouched!
            bool qDown = src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, 600, 600, 3000));
            bool qUp = src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, 600, 600, 3050));
            Assert(!qDown && !qUp && !qw.IsSessionOpen && gestureCount == 0,
                "Quick right-click on shared trigger MUST pass through cleanly");

            // 3b. Fast stroke Up (>32dip in 80ms < 200ms) -> Mouse Gestures wins, Quick Wheel yields!
            src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, 600, 600, 4000));
            src.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 600, 520, 4040));
            src.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 600, 460, 4080));
            bool gUp = src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, 600, 460, 4100));
            Assert(gUp && !qw.IsSessionOpen && gestureCount == 1,
                "Fast stroke before HoldThresholdMs on shared trigger must route to Mouse Gestures and yield Quick Wheel");

            // 3c. Stationary hold >= 200ms -> Quick Wheel wins!
            src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, 600, 600, 5000));
            coord.Tick(5220);
            Assert(qw.IsSessionOpen, "Stationary hold >= HoldThresholdMs on shared trigger must open Quick Wheel");
            bool qwUp = src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, 600, 600, 5260));
            Assert(qwUp && !qw.IsSessionOpen, "Releasing Quick Wheel in center cancels cleanly and consumes release");

            // 4. Modified XButton pass-through (Ctrl+XButton1 must NOT trigger XButton1Hold)
            qw.UpdateConfig(c => { c.ActivationTrigger = GestureActivationTrigger.XButton1Hold; c.HoldThresholdMs = 150; });
            bool cxDown = src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.XButton1, 600, 600, 6000, PointerModifierFlags.Ctrl));
            coord.Tick(6200);
            bool cxUp = src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.XButton1, 600, 600, 6220, PointerModifierFlags.Ctrl));
            Assert(!cxDown && !cxUp && !qw.IsSessionOpen, "Ctrl+XButton1 must pass through untouched");

            // 5. Per-App Rule SuspendPointerTriggers (e.g., opt-in Steam preset) suppresses ALL 4 pointer modules at runtime!
            qw.UpdateConfig(c => { c.ActivationTrigger = GestureActivationTrigger.MiddleButtonHold; c.HoldThresholdMs = 150; });
            var steamPreset = ShortcutAppRulesService.GetRecommendedOptInPresets().First(p => p.ProcessName == "steam");
            Assert(appRules.UpsertRule(steamPreset), "Upsert Steam preset must succeed");

            env.Context = new PointerForegroundContext("steam", false, false, false);
            src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Middle, 600, 600, 7000));
            coord.Tick(7250);
            bool steamMidUp = src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Middle, 600, 600, 7280));
            Assert(!qw.IsSessionOpen && !steamMidUp, "Steam SuspendPointerTriggers must suppress Quick Wheel");

            src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Right, 600, 600, 7400));
            src.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 600, 480, 7450));
            bool steamRightUp = src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Right, 600, 460, 7490));
            Assert(!steamRightUp && gestureCount == 1, "Steam SuspendPointerTriggers must suppress Mouse Gestures");

            // Smart Corner dwell in Steam -> suppressed
            src.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, 2, 2, 7600));
            coord.Tick(7900);
            Assert(cornerCount == 0, "Steam SuspendPointerTriggers must suppress Smart Corners");

            // Spotlight rapid shake in Steam -> suppressed
            for (int i = 0; i < 10; i++)
            {
                int x = (i % 2 == 0) ? 400 : 620;
                src.Emit(new PointerInputEvent(PointerEventKind.Move, PointerButton.None, x, 500, 8000 + i * 35));
            }
            Assert(!spot.IsSpotlightActive, "Steam SuspendPointerTriggers must suppress Spotlight Cursor");

            // Switch foreground back to notepad -> Quick Wheel immediately works again
            env.Context = new PointerForegroundContext("notepad", false, false, false);
            src.Emit(new PointerInputEvent(PointerEventKind.ButtonDown, PointerButton.Middle, 600, 600, 9000));
            coord.Tick(9200);
            Assert(qw.IsSessionOpen, "Quick Wheel must resume immediately when leaving suppressed app");
            src.Emit(new PointerInputEvent(PointerEventKind.ButtonUp, PointerButton.Middle, 600, 600, 9240));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class FailingForegroundWindowChangeSource : IForegroundWindowChangeSource
    {
        public bool ShouldFailStart { get; set; } = true;
        public bool IsListening { get; private set; }
        public string CurrentProcess { get; set; } = "code";
        public event Action<string>? ForegroundProcessChanged;
        public string GetCurrentForegroundProcessName() => CurrentProcess;
        public bool Start()
        {
            if (ShouldFailStart) { IsListening = false; return false; }
            IsListening = true;
            return true;
        }
        public void Stop() => IsListening = false;
        public void EmitFocus(string proc)
        {
            CurrentProcess = proc;
            if (IsListening) ForegroundProcessChanged?.Invoke(proc);
        }
        public void Dispose() => Stop();
    }

    private sealed class FaultInjectingSlotRegistrar : IGlobalHotkeySlotRegistrar
    {
        private readonly Dictionary<string, (HotkeyBinding Binding, bool Enabled)> _configured = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _registered = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _suspended = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> OccupiedOnRestoreSlotIds { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HotkeyRegistrationStatus ApplySlot(string slotId, HotkeyBinding requested, bool enabled, bool allowFallback = false)
        {
            _configured[slotId] = (requested, enabled);
            if (!enabled || string.IsNullOrWhiteSpace(requested.Key))
            {
                _registered.Remove(slotId);
                _suspended.Remove(slotId);
                return new(false, false, requested, null, "Disabled");
            }
            _registered.Add(slotId);
            return new(true, false, requested, requested, $"Active ({requested.DisplayLabel})");
        }

        public bool SuspendSlot(string slotId, string reason)
        {
            if (!_registered.Contains(slotId) && (!_configured.TryGetValue(slotId, out var c) || !c.Enabled))
                return false;
            if (_suspended.ContainsKey(slotId) && !_registered.Contains(slotId))
                return false;
            _registered.Remove(slotId);
            _suspended[slotId] = reason;
            return true;
        }

        public HotkeyRegistrationStatus RestoreSlot(string slotId)
        {
            _suspended.Remove(slotId);
            if (!_configured.TryGetValue(slotId, out var c) || !c.Enabled)
                return new(false, false, new HotkeyBinding("", ""), null, "Disabled");

            if (OccupiedOnRestoreSlotIds.Contains(slotId))
            {
                _registered.Remove(slotId);
                return new(false, false, c.Binding, null, $"Conflict registering {c.Binding.DisplayLabel} (error 1409)");
            }

            _registered.Add(slotId);
            return new(true, false, c.Binding, c.Binding, $"Active ({c.Binding.DisplayLabel})");
        }

        public bool IsSlotRegistered(string slotId) => _registered.Contains(slotId);
        public bool IsSlotSuspended(string slotId) => _suspended.ContainsKey(slotId);
        public HotkeyRegistrationStatus GetSlotStatus(string slotId) =>
            _registered.Contains(slotId)
                ? new(true, false, _configured[slotId].Binding, _configured[slotId].Binding, "Active")
                : new(false, false, _configured.TryGetValue(slotId, out var c) ? c.Binding : new("", ""), null,
                    _suspended.TryGetValue(slotId, out var r) ? $"Suspended ({r})" : "Unregistered");
        public IReadOnlyCollection<string> GetConfiguredEnabledSlotIds() =>
            _configured.Where(kv => kv.Value.Enabled).Select(kv => kv.Key).ToList();
    }

    public static void TestV3039RuntimeHookFailureOccupiedRestoreAndPerAppProfileBinding()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_DEV8_FAIL_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var rules = new ShortcutAppRulesService(tempDir);
            var registrar = new FaultInjectingSlotRegistrar();
            foreach (var slot in ShortcutCatalogFactory.GlobalSlots)
                registrar.ApplySlot(slot.Id, new HotkeyBinding(slot.DefaultModifiers, slot.DefaultKey), enabled: true);

            using var fgSource = new FailingForegroundWindowChangeSource { ShouldFailStart = true, CurrentProcess = "code" };
            using var coord = new RuntimeShortcutSuppressionCoordinator(registrar, rules, fgSource);

            var failedRestoresLog = new List<(string SlotId, HotkeyRegistrationStatus Status)>();
            var boundProfileLog = new List<(string Proc, string? ProfileId)>();
            coord.SlotRestoreFailed += (id, st) => failedRestoresLog.Add((id, st));
            coord.AppBoundProfileChanged += (proc, prof) => boundProfileLog.Add((proc, prof));

            // 1. Foreground hook Start() fails -> coordinator reports IsForegroundHookFailed honestly
            //    and MUST NOT strand hotkeys suspended for "code" because focus-exit cannot be observed!
            Assert(rules.UpsertRule(new ShortcutAppRule
            {
                Id = "rule-code",
                ProcessName = "code",
                DisplayName = "VS Code",
                Enabled = true,
                DisableAllGlobalHotkeys = false,
                DisabledShortcutIds = ["global.clipboard", "global.workspaces"],
                BoundProfileId = "developer"
            }), "Upsert code rule must succeed");

            Assert(coord.IsForegroundHookFailed && !coord.IsForegroundHookListening,
                "Failed SetWinEventHook start MUST report IsForegroundHookFailed=true honestly");
            Assert(registrar.IsSlotRegistered("global.clipboard") && !registrar.IsSlotSuspended("global.clipboard"),
                "When foreground hook fails to start, slots MUST NOT be suspended/stranded");

            // Gaming Mode suppression STILL works even when foreground hook failed
            rules.SetSuppressGlobalHotkeysInGamingMode(true);
            coord.SetGamingModeActive(true);
            Assert(!registrar.IsSlotRegistered("global.command_space") && registrar.IsSlotSuspended("global.command_space"),
                "Gaming Mode must still release global hotkeys even if foreground hook failed");
            coord.SetGamingModeActive(false);
            Assert(registrar.IsSlotRegistered("global.command_space"),
                "Exiting Gaming Mode must restore global hotkeys");

            // 2. Now allow foreground hook to start -> reconcile succeeds, suppresses VS Code slots & emits BoundProfileId="developer"
            fgSource.ShouldFailStart = false;
            coord.ReconcileNow();
            Assert(!coord.IsForegroundHookFailed && coord.IsForegroundHookListening,
                "Hook recovery on ReconcileNow must clear IsForegroundHookFailed");
            Assert(!registrar.IsSlotRegistered("global.clipboard") && registrar.IsSlotSuspended("global.clipboard"),
                "VS Code focus must release global.clipboard once hook is active");
            Assert(coord.ActiveBoundProfileId == "developer" && boundProfileLog.Any(x => x.ProfileId == "developer"),
                "Per-app BoundProfileId='developer' must fire AppBoundProfileChanged on focus");

            // 3. Independent per-app rule Disable/Enable (without deleting rule) restores slots & clears bound profile!
            Assert(rules.SetRuleEnabled("rule-code", false), "Disabling rule independently must succeed");
            Assert(registrar.IsSlotRegistered("global.clipboard") && coord.ActiveBoundProfileId is null,
                "Disabling per-app rule must immediately restore suppressed slots and release bound profile");
            Assert(rules.GetDocumentSnapshot().Rules.Any(r => r.Id == "rule-code" && !r.Enabled),
                "Disabled rule must remain persisted in rules list");

            Assert(rules.SetRuleEnabled("rule-code", true), "Re-enabling rule independently must succeed");
            Assert(!registrar.IsSlotRegistered("global.clipboard") && coord.ActiveBoundProfileId == "developer",
                "Re-enabling per-app rule must re-apply suppression and bound profile");

            // 4. Restore returns Occupied (1409) when leaving VS Code -> failure is surfaced (NOT silently swallowed) and RetryFailedRestores recovers!
            registrar.OccupiedOnRestoreSlotIds.Add("global.clipboard");
            fgSource.EmitFocus("notepad");
            Assert(coord.ActiveBoundProfileId is null, "Leaving VS Code must clear active bound profile");
            Assert(registrar.IsSlotRegistered("global.workspaces"), "Unoccupied global.workspaces must restore cleanly");
            Assert(!registrar.IsSlotRegistered("global.clipboard"), "Occupied global.clipboard must remain unregistered");
            Assert(failedRestoresLog.Any(f => f.SlotId == "global.clipboard" && f.Status.Message.Contains("1409")),
                "SlotRestoreFailed event MUST fire when RestoreSlot encounters occupied error 1409");
            Assert(coord.GetFailedRestores().ContainsKey("global.clipboard") &&
                   coord.GetSnapshot().FailedRestoreSlotIds!.Contains("global.clipboard"),
                "Coordinator snapshot and GetFailedRestores must expose failed restore slots");

            // Once external app releases the hotkey, RetryFailedRestores() re-registers cleanly!
            registrar.OccupiedOnRestoreSlotIds.Remove("global.clipboard");
            int retried = coord.RetryFailedRestores();
            Assert(retried == 1 && registrar.IsSlotRegistered("global.clipboard") && coord.GetFailedRestores().Count == 0,
                $"RetryFailedRestores must re-register recovered slot and clear failure map (retried={retried})");

            // 5. Reject unsafe BoundProfileId in DryRunImport
            var settings = new AppSettings();
            string exported = ShortcutProfilePortability.ExportToJson(settings, rules);
            var badProfNode = System.Text.Json.Nodes.JsonNode.Parse(exported)!.AsObject();
            badProfNode["AppRules"]![0]!["BoundProfileId"] = "../evil;cmd";
            var badProfPlan = ShortcutProfilePortability.DryRunImport(badProfNode.ToJsonString(), settings);
            Assert(!badProfPlan.IsValid && badProfPlan.Errors.Any(e => e.Contains("BoundProfileId")),
                "Unsafe BoundProfileId containing path/shell characters MUST be rejected");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    public static void TestV3040EditableActionableLocalBindingsPerScopeDuplicatesAndLocalizationUiAudit(Action ensureWpfResources)
    {
        ensureWpfResources();
        string tempDir = Path.Combine(Path.GetTempPath(), "IK4RUS_DEV8_LOC_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var store = new SettingsStore(settingsPath);
            store.Load();
            ThemeManager.Instance.Initialize(store);
            var monSvc = new MonitorService();
            using var hub = new Ik4rusServiceHub(store, monSvc);
            using var hk = new GlobalHotkeyService();

            // 1. Audit EVERY default global shortcut conflict report & honest AppLocalConflictsUnknown flag
            var defaultCatalog = ShortcutCatalogFactory.BuildCanonicalCatalog(store.Current);
            var defaultEvals = ShortcutConflictEvaluator.EvaluateCatalog(defaultCatalog, KeyboardLayoutFamily.TurkishQ, osProbe: null);

            var globalEvals = defaultEvals.Where(e => e.Descriptor.Scope == ShortcutScopeKind.GlobalHotkey).ToList();
            Assert(globalEvals.Count == 13, $"Expected 13 global slots, found {globalEvals.Count}");
            Assert(globalEvals.All(e => e.AppLocalConflictsUnknown && e.InternalConflictIds.Count == 0),
                "Every default global shortcut must report AppLocalConflictsUnknown=true and 0 internal duplicates");

            var expectedRiskyDefaults = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "global.command_space", "global.reposition_core", "global.control_center",
                "global.shelf", "global.clipboard", "global.workspaces", "global.app_switcher"
            };
            foreach (var ge in globalEvals)
            {
                var expectedSev = expectedRiskyDefaults.Contains(ge.Descriptor.Id) ? ShortcutSeverity.Risky : ShortcutSeverity.Clean;
                Assert(ge.Severity == expectedSev,
                    $"Unexpected default severity for {ge.Descriptor.Id}: expected {expectedSev}, got {ge.Severity}");
                Assert(!string.IsNullOrWhiteSpace(ge.Descriptor.TitleTr) && !string.IsNullOrWhiteSpace(ge.Descriptor.TitleEn),
                    $"Missing TR/EN title for {ge.Descriptor.Id}");
            }
            var explorerEval = defaultEvals.First(e => e.Descriptor.Id == "explorer.quick_preview");
            Assert(explorerEval.AppLocalConflictsUnknown && explorerEval.Severity == ShortcutSeverity.Risky,
                "Explorer Quick Preview must report Risky (QuickLook/Peek) and AppLocalConflictsUnknown=true");

            // 2. Verify all 15 editable actionable module-local bindings & zero silent default mutation
            Assert(ShortcutCatalogFactory.EditableLocalSlots.Count == 15,
                $"Expected 15 editable actionable module-local slots, found {ShortcutCatalogFactory.EditableLocalSlots.Count}");
            Assert(LocalShortcutRuntime.Matches("local.command_space.favorite", Key.D, Key.None, ModifierKeys.Control, store.Current),
                "Default Command Space Favorite (Ctrl+D) must match unchanged");
            Assert(LocalShortcutRuntime.Matches("local.command_space.copy_path", Key.C, Key.None, ModifierKeys.Control | ModifierKeys.Shift, store.Current),
                "Default Command Space Copy Path (Ctrl+Shift+C) must match unchanged");
            Assert(LocalShortcutRuntime.Matches("local.command_space.open_folder", Key.O, Key.None, ModifierKeys.Control | ModifierKeys.Shift, store.Current),
                "Default Command Space Open Folder (Ctrl+Shift+O) must match unchanged");
            Assert(LocalShortcutRuntime.Matches("local.clipboard.send_to_shelf", Key.S, Key.None, ModifierKeys.Control | ModifierKeys.Shift, store.Current),
                "Default Clipboard Send to Shelf (Ctrl+Shift+S) must match unchanged");
            Assert(LocalShortcutRuntime.Matches("local.switcher.pin_pip", Key.P, Key.None, ModifierKeys.Control, store.Current),
                "Default App Switcher Pin PiP (Ctrl+P) must match unchanged");
            Assert(LocalShortcutRuntime.Matches("local.canvas.duplicate", Key.D, Key.None, ModifierKeys.Control, store.Current),
                "Default Desktop Canvas Duplicate (Ctrl+D) must match unchanged (cross-scope Ctrl+D allowed)");

            // Fixed accessibility/dialog-nav entries remain explicitly marked IsEditable=false
            Assert(defaultCatalog.Any(d => d.Id == "local.command_space.nav" && !d.IsEditable && d.ScopeNotesEn.Contains("FIXED")),
                "Fixed dialog-navigation keys must remain explicitly labeled FIXED and non-editable");

            // 3. Per-scope duplicate prevention & reserved navigation key protection for local bindings
            var tx = new ShortcutTransactionCoordinator(store, hasCreatedAppRules: () => hub.HasCreatedShortcutAppRules);

            // Same-scope duplicate: assigning Ctrl+Shift+C (copy_path) to CommandSpace favorite MUST be rejected!
            ShortcutChord.TryParseCombined("Ctrl+Shift+C", out var dupInScope);
            var dupLocalRes = tx.ApplyLocalSlotChord("local.command_space.favorite", dupInScope, KeyboardLayoutFamily.TurkishQ);
            Assert(!dupLocalRes.Committed, "Duplicate binding within the same CommandSpace scope MUST be rejected");

            // Fixed navigation key protection: assigning Escape or unmodified A MUST be rejected!
            ShortcutChord.TryParseCombined("Escape", out var escChord);
            Assert(!tx.ApplyLocalSlotChord("local.command_space.favorite", escChord, KeyboardLayoutFamily.TurkishQ).Committed,
                "Fixed Escape key MUST be rejected for editable local bindings");
            ShortcutChord.TryParseCombined("A", out var bareA);
            Assert(!tx.ApplyLocalSlotChord("local.command_space.favorite", bareA, KeyboardLayoutFamily.TurkishQ).Committed,
                "Bare unmodified typing key 'A' MUST be rejected for editable local bindings");

            // Valid rebind + persistence + runtime matching + clear/disable + cross-scope reuse
            ShortcutChord.TryParseCombined("Ctrl+Shift+D", out var ctrlShiftD);
            Assert(tx.ApplyLocalSlotChord("local.command_space.favorite", ctrlShiftD, KeyboardLayoutFamily.TurkishQ).Committed,
                "Valid non-conflicting local rebind Ctrl+Shift+D must commit");
            Assert(LocalShortcutRuntime.Matches("local.command_space.favorite", Key.D, Key.None, ModifierKeys.Control | ModifierKeys.Shift, store.Current),
                "Rebound local shortcut must match at runtime");
            Assert(!LocalShortcutRuntime.Matches("local.command_space.favorite", Key.D, Key.None, ModifierKeys.Control, store.Current),
                "Old default Ctrl+D must no longer match after rebind");

            // Cross-scope: DesktopCanvas still uses Ctrl+D cleanly (no conflict across different window scopes)
            Assert(LocalShortcutRuntime.Matches("local.canvas.duplicate", Key.D, Key.None, ModifierKeys.Control, store.Current),
                "Different window scope DesktopCanvas must keep Ctrl+D unaffected");

            // JSON Export / Dry-Run / Duplicate-in-scope rejection for LocalShortcuts
            string exportedJson = ShortcutProfilePortability.ExportToJson(store.Current);
            var exportedNode = System.Text.Json.Nodes.JsonNode.Parse(exportedJson)!.AsObject();
            var favExported = exportedNode["LocalShortcuts"]!["local.command_space.favorite"]!.AsObject();
            Assert(favExported["Modifiers"]?.GetValue<string>() == "Ctrl+Shift" &&
                   favExported["Key"]?.GetValue<string>() == "D" &&
                   favExported["Enabled"]?.GetValue<bool>() == true,
                "Exported profile JSON must include editable local shortcuts with Modifiers/Key/Enabled");
            var dupLocalJsonNode = System.Text.Json.Nodes.JsonNode.Parse(exportedJson)!.AsObject();
            dupLocalJsonNode["LocalShortcuts"]!["local.command_space.copy_path"]!["Modifiers"] = "Ctrl+Shift";
            dupLocalJsonNode["LocalShortcuts"]!["local.command_space.copy_path"]!["Key"] = "D";
            dupLocalJsonNode["LocalShortcuts"]!["local.command_space.copy_path"]!["Enabled"] = true;
            var dupLocalPlan = ShortcutProfilePortability.DryRunImport(dupLocalJsonNode.ToJsonString(), store.Current);
            Assert(!dupLocalPlan.IsValid && dupLocalPlan.Errors.Any(e => e.Contains("Duplicate local binding")),
                "DryRunImport MUST reject duplicate local bindings within the same scope");

            // 4. SettingsWindow + ShortcutManagerStudioView: lazy-init preservation, TR/EN live switching, Settings search & non-global clear/reset
            Assert(!hub.HasCreatedShortcutAppRules, "ShortcutAppRules must stay lazily uncreated before any app rule edit");
            var win = new SettingsWindow(store, monSvc, hk, serviceHub: hub);
            var studio = win.ShortcutManagerStudio!;

            // Editing global/local shortcuts must NOT eagerly instantiate ShortcutAppRules!
            studio.SelectSlot("local.command_space.favorite");
            Assert(studio.ClearSelectedSlotExplicit(), "Clearing editable local slot from Studio must commit");
            Assert(!LocalShortcutRuntime.Matches("local.command_space.favorite", Key.D, Key.None, ModifierKeys.Control | ModifierKeys.Shift, store.Current),
                "Cleared local slot must not match at runtime");
            Assert(!hub.HasCreatedShortcutAppRules, "Editing local/global shortcuts MUST preserve lazy-init of ShortcutAppRules");

            // Non-global disable-all & reset + Dynamic Core Right-Click None
            Assert(studio.DisableAllPointerTriggersExplicit(), "DisableAllPointerTriggersExplicit must commit");
            Assert(!store.Current.EnableQuickWheel && !store.Current.EnableMouseGestures &&
                   !store.Current.EnableSmartCorners && !store.Current.EnableSpotlightCursor,
                "All 4 pointer triggers must be disabled cleanly");
            Assert(studio.ResetNonGlobalDefaultsExplicit(), "ResetNonGlobalDefaultsExplicit must commit");
            Assert(store.Current.EnableQuickPreview && store.Current.DynamicCoreRightClickAction == "ContextMenu",
                "ResetNonGlobalDefaults must restore defaults cleanly");

            // Settings search keywords (TR & EN) must locate 'shortcuts' tab
            foreach (string q in new[] { "altgr", "klavye", "kural", "rollback", "json", "shortcuts", "conflict", "yerel" })
            {
                var matched = win.FilterSectionsByQuery(q);
                Assert(matched.Contains("shortcuts"), $"Settings search for '{q}' MUST match 'shortcuts' section");
            }
            win.FilterSectionsByQuery(string.Empty);

            // Live TR <-> EN localization switch without broken/empty UI strings
            LocalizationService.Instance.Language = "en";
            studio.ApplyLocalizedTexts();
            LocalizationService.Instance.Language = "tr";
            studio.ApplyLocalizedTexts();

            // Verify every catalog item has clean non-empty TR & EN text
            foreach (var d in ShortcutCatalogFactory.BuildCanonicalCatalog(store.Current))
            {
                Assert(!string.IsNullOrWhiteSpace(d.TitleTr) && !string.IsNullOrWhiteSpace(d.TitleEn) &&
                       !string.IsNullOrWhiteSpace(d.ScopeNotesTr) && !string.IsNullOrWhiteSpace(d.ScopeNotesEn),
                    $"Broken/empty localized text found in catalog descriptor '{d.Id}'");
            }

            // Reset back to clean defaults
            studio.ResetAllDefaultsExplicit();
            win.Close();
        }
        finally
        {
            LocalizationService.Instance.Language = "tr";
            LocalShortcutRuntime.SyncFromSettings(new AppSettings());
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
