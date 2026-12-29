# IK4RUS Desktop V3.0-DEV.8 — Progress Checkpoint

> **Status:** `IN-PROGRESS CHECKPOINT` — **NOT final V3.0-DEV.8 and NOT Stable.**
> **Branch:** `dev/v3.0` | **Baseline Commit:** `df598af` (V3.0-DEV.7 untouched) | **Remote Push:** None

## 1. Checkpoint Build & Targeted Verification Results

- **Desktop Release Build (`src/IK4RUS.Desktop`):** `PASS` (`0 Warnings, 0 Errors`).
- **Test Project Release Build (`tests/IK4RUS.Desktop.Tests`):** `PASS` (`0 Warnings, 0 Errors`) after fixing only the `CS7036` constructor signature mismatch in `tests/IK4RUS.Desktop.Tests/Dev8ShortcutTests.cs` (`MonitorInfoModel` missing `Handle`, `Index`, `FriendlyName`, and `uint DpiX/DpiY`). No test assertions were loosened.
- **Targeted Verification Run (`--filter V3.0.3`):** **`5 PASS, 2 FAIL, 0 UNAVAILABLE, 0 UNVERIFIED`**
  - `[PASS]` `V3.0.3` WorkspaceMemorySafetyExplicitConfirmAndStartupAdapter (regression)
  - `[PASS]` `V3.0.30` WorkspaceMemoryStartupPromptAuthorizedRestoreAndSingleInstance (regression)
  - `[PASS]` `V3.0.31` ShortcutChordNormalizationLayoutAndAltGrSemantics
  - `[FAIL]` `V3.0.32` ShortcutCatalogConflictEvaluatorAlternativesAndOsProbe — failed on sandbox probe severity expectation (`Sandbox error 5 must report Unavailable honestly, never Clean or Occupied`)
  - `[PASS]` `V3.0.33` SharedMouseTriggerArbitrationAndNativeInputPreservation
  - `[FAIL]` `V3.0.34` ShortcutAppRulesGamingModeAndStrictJsonPortability — failed on `Profile attempting Windows Alt+Tab MUST be rejected`
  - `[PASS]` `V3.0.35` ShortcutManagerStudioUiExplicitRecordingAndSettingsIntegration
- **Full Regression Suite (`194+` tests), Pure Headless Non-UI Suite, Packaging & Live Windows Validation:** **UNVERIFIED / NOT RUN** in this checkpoint pass.

## 2. Implemented vs. PARTIAL / Missing / Unverified Status

### Implemented (First Pass, Uncommitted)
- **Canonical Chord & Layout Analysis (`ShortcutChord.cs`):** Deterministic `Ctrl+Alt+Shift+Win+Key` normalization, lone-modifier rejection, WPF key capture helper, read-only `GetKeyboardLayout`/`GetKeyboardLayoutName` KLID classification (`TR-Q`, `TR-F`, `EN-US`), AltGr (`Ctrl+Alt`) symbol caution, OEM drift caution, single-key global guard (`V3.0.31 PASS`).
- **Unified Shortcut Catalog & Conflict Engine (`ShortcutCatalogAndConflictEngine.cs`):** Inventories all 13 DEV.7 global `RegisterHotKey` slots (including Desktop Canvas Edit `Alt+Shift+E`), Explorer-scoped `Space`, shared mouse/pointer triggers, and module-local shortcuts; internal duplicate detection, hard-reserved Windows combo table, known ecosystem cautions, non-mutating safe alternative suggestions, and `MouseTriggerConflictAnalyzer` (`V3.0.33 PASS`).
- **Controlled Disposable OS Probe (`HotkeyProbeService.cs`):** `IHotkeyAvailabilityProbe`, `Win32DisposableHotkeyProbe` (dedicated hidden window, isolated probe ID `0x49FE`, immediate self-only `UnregisterHotKey`), and `MockHotkeyAvailabilityProbe` distinguishing `Available`, `Occupied (1409)`, and `AccessDeniedOrSandbox (5)`.
- **Opt-In App Rules & Strict JSON Portability (`ShortcutAppRulesAndPortability.cs`):** OFF-by-default per-app shortcut suppression rules (`shortcut_rules.json`), opt-in Gaming Mode global hotkey suppression flag, strict data-only JSON export/dry-run/approve workflow.
- **Runtime & Settings Studio Integration (`App.xaml.cs`, `GlobalHotkeyService.cs`, `Ik4rusServiceHub.cs`, `AppSettings.cs`, `SettingsWindow.xaml`, `SettingsWindow.xaml.cs`, `ShortcutManagerStudioView.cs`):** Per-slot enable/disable (`DisabledGlobalShortcutIds`), opt-in app-rule & Gaming Mode dispatch guard in `App.xaml.cs`, `ShortcutManagerStudioView` embedded in Settings with explicit recording gate, JSON export, reset defaults, and TR/EN Dark/Light refresh (`V3.0.35 PASS`).

### PARTIAL / Failing / Missing / Unverified
- **PARTIAL — `V3.0.32` Sandbox Probe Severity Precedence (`ShortcutCatalogAndConflictEngine.cs`):** In `ShortcutConflictEvaluator.EvaluateSingle`, when a chord triggers a `Risky` layout note (e.g., `Ctrl+Alt+Shift+J` triggering AltGr caution) AND the OS probe returns `AccessDeniedOrSandbox (5)`, `severity` remains `Risky` instead of surfacing `Unavailable` because `Unavailable` is currently applied only when `severity == ShortcutSeverity.Clean`. Needs careful severity-precedence review in the next pass without weakening honesty guarantees.
- **PARTIAL — `V3.0.34` Reserved-Combo JSON Import Test Fixture (`Dev8ShortcutTests.cs` / `ShortcutAppRulesAndPortability.cs`):** The test builds `altTabJson` via raw string replacement assuming 6-space indentation (`"      \"Key\": \"Q\""`), which may not match `System.Text.Json` `WriteIndented` 2-space nested indentation (resulting in no actual `Alt+Tab` substitution in the test payload) — verify both the JSON test mutation AND `DryRunImport`'s reserved-combo rejection path in the next pass.
- **UNVERIFIED — Full Regression & Cross-Feature Checks:** Full `IK4RUS.Desktop.Tests` suite (all V0/V1/V2/V3 tests), `--headless-nonui` suite, offscreen visual/contrast verification of `ShortcutManagerStudioView` in Dark/Light themes, Command Space search routes for Shortcut Manager (if planned), and Settings keyword search coverage are not yet verified.
- **UNVERIFIED — Interactive Live Windows Session:** Real multi-monitor `RegisterHotKey` collisions with live third-party apps (PowerToys, Discord, Steam, QuickLook, browsers), live TR-Q/TR-F AltGr typing, and live shared pointer arbitration remain pending interactive Windows testing.
- **NOT DONE — Versioning, Release Notes & Packaging:** Version metadata still reports `V3.0-DEV.7` intentionally; no DEV.8 release package or commit has been created.

## 3. Exact Changed & New File List (vs. `df598af`)

### Modified Tracked Files (7)
1. `src/IK4RUS.Desktop/App.xaml.cs`
2. `src/IK4RUS.Desktop/Core/Hotkeys/GlobalHotkeyService.cs`
3. `src/IK4RUS.Desktop/Core/Services/Ik4rusServiceHub.cs`
4. `src/IK4RUS.Desktop/Settings/AppSettings.cs`
5. `src/IK4RUS.Desktop/Shell/SettingsUi/SettingsWindow.xaml`
6. `src/IK4RUS.Desktop/Shell/SettingsUi/SettingsWindow.xaml.cs`
7. `tests/IK4RUS.Desktop.Tests/Program.cs`

### Untracked / New Files (8, including checkpoint docs)
1. `src/IK4RUS.Desktop/Core/Hotkeys/HotkeyProbeService.cs`
2. `src/IK4RUS.Desktop/Core/Hotkeys/ShortcutAppRulesAndPortability.cs`
3. `src/IK4RUS.Desktop/Core/Hotkeys/ShortcutCatalogAndConflictEngine.cs`
4. `src/IK4RUS.Desktop/Core/Hotkeys/ShortcutChord.cs`
5. `src/IK4RUS.Desktop/Shell/SettingsUi/ShortcutManagerStudioView.cs`
6. `tests/IK4RUS.Desktop.Tests/Dev8ShortcutTests.cs`
7. `DEV8_PROGRESS.md`
8. `SHORTCUT_CONFLICT_REPORT.md`

*Prior DEV.7 artifacts (`PROGRESS.md`, `TEST_REPORT.md`, `LIVE_TEST_PENDING.md`, `PUBLISH_READINESS_AUDIT.md`, and prior DEV.1–DEV.7 archives) were NOT modified.*

## 4. Next Work After Quota Reset

1. **Resolve the 2 Failing DEV.8 Tests (`V3.0.32` & `V3.0.34`):**
   - Inspect `EvaluateSingle` probe-unavailable vs. layout-risk precedence so sandbox/denied probes (`Win32 error 5`) are never masked as `Clean` or misleadingly hidden without dropping AltGr notes.
   - Verify `ShortcutProfilePortability.DryRunImport` rejects hard-reserved combos (`Alt+Tab`, `Win+L`, etc.) and fix the JSON mutation in `V3.0.34` (using structured JSON or exact matching) so the test genuinely sends `Alt+Tab` and confirms rejection.
2. **Audit DEV.8 Implementation Completeness & Disposal Hygiene:**
   - Verify `ShortcutManagerStudioView` disposal/event-unsubscription, `DisabledGlobalShortcutIds` round-trip persistence, live re-registration on edit/reset/import, and zero silent mutation of DEV.7 defaults.
3. **Run Full Verification Suites:**
   - Run full `IK4RUS.Desktop.Tests` Release suite (`0 FAIL`) and `--headless-nonui` suite.
4. **Finalize DEV.8 Docs & Optional Packaging (Only When All Checks Pass):**
   - Update `SHORTCUT_CONFLICT_REPORT.md`, `PROGRESS.md`, `TEST_REPORT.md`, `LIVE_TEST_PENDING.md`, and version metadata only after full verification passes.
