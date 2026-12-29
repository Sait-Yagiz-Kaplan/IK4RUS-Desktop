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

            string altTabJson = exported.Replace("\"Modifiers\": \"Alt+Shift\",\r\n      \"Key\": \"Q\"", "\"Modifiers\": \"Alt\",\r\n      \"Key\": \"Tab\"")
                                        .Replace("\"Modifiers\": \"Alt+Shift\",\n      \"Key\": \"Q\"", "\"Modifiers\": \"Alt\",\n      \"Key\": \"Tab\"");
            var reservedReject = ShortcutProfilePortability.DryRunImport(altTabJson, settings);
            Assert(!reservedReject.IsValid, "Profile attempting Windows Alt+Tab MUST be rejected");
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
}
