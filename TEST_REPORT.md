# IK4RUS Desktop V3.0 — Automated Test Report

**Branch:** `dev/v3.0`
**Base Commit:** `d63b7e6ef9bb84b749b8b792f92e379e7d81d796` (`main`, V2.0-DEV.6)
**Prior Checkpoints:** `53afcc5` (`V3.0-DEV.1`) -> `71a7b0e` (`V3.0-DEV.2`) -> `61dde59` (`V3.0-DEV.3`) -> `058a584` (`V3.0-DEV.4`)
**Target Version:** `V3.0-DEV.5` (Development Preview — NOT a stable release)

## 1. Regression History
- **V2.0-DEV.6 Baseline:** `160 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.1 Checkpoint:** `168 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.2 Checkpoint:** `173 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.3 Checkpoint:** `179 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.4 Checkpoint:** `185 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.5 Current:** **`191 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (`0 Warnings, 0 Errors`)
  - `UNAVAILABLE (2)`: `GlobalHotkeyService` (`RegisterHotKey` blocked by sandbox Win32 error 5; parser verified), `DedicatedVRAM Accuracy` (PDH counter restricted in environment).
  - `UNVERIFIED (1)`: `WasapiLoopbackService` (endpoint opened cleanly, no active audio playing during headless run).

## 2. V3.0-DEV.5 Final Verification Runs

### Build Verification (Release, deterministic sanitized `PathMap`)
- `dotnet build src\IK4RUS.Desktop\IK4RUS.Desktop.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tests\IK4RUS.Desktop.Tests\IK4RUS.Desktop.Tests.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tools\IK4RUS.Verify\IK4RUS.Verify.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**

### Full V2 + V3 Automated Verification Suite (`IK4RUS.Desktop.Tests.exe`)
- **Result:** **`191 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (160 baseline V2 + 8 DEV.1 + 5 DEV.2 + 6 DEV.3 + 6 DEV.4 + 6 new DEV.5 checks; 0 regressions)
- **Preserved V3.0-DEV.1..DEV.4 Passing Checks (25):** `V3.0.1a`..`V3.0.21`.
- **New V3.0-DEV.5 Passing Checks (6 — 100% synthetic/fixture/offscreen ONLY; zero real desktop capture, input hooks, user state mutation, or live OS changes):**
  26. `V3.0.22 AutomationStudioValidationImportRuleVersionAndDesktopAuth` — verifies strict OFF default, starter templates disabled, validator rejection of arbitrary shells/scripts/URLs/UNC/bounds, explicit per-rule version-bound desktop authorization & TR/EN impact descriptions, automatic revocation on rule edit (`RuleVersion` increment), and strict JSON import validation (rejecting wrong schema, forbidden tokens, >64 KB payloads, and forcing imported rules disabled & unauthorized).
  27. `V3.0.23 AutomationStudioTriggersConditionsGuardsSuppressionUndoAndCancel` — verifies typed local triggers/conditions/time-window evaluation, dry-run preview without adapter execution, self-generated event suppression (`ActivateProfile` -> immediate `ProfileChanged` suppressed), cooldown, LIFO guarded reversible undo, pre-cancelled `CancellationToken`, CRUD duplicate/reorder/delete, and non-sensitive history persistence across reload using `MockAutomationActionAdapter`.
  28. `V3.0.24 PerformanceOverlaySharedTelemetryFpsHonestyUnitsAndHistory` — verifies strict OFF default & zero telemetry subscriptions when disabled, single shared `SharedTelemetryService` subscription, honest FPS scope distinction (`Unavailable` default, `Ik4rusOverlayUiOnly` explicitly labeled `Not Game FPS`, scoped `SupportedPresentationProvider`), invariant-culture temperature/memory/network unit formatters, bounded rolling history cap (`HistoryCapacity = 15`), and clean unsubscribe on disable.
  29. `V3.0.25 PerformanceOverlayMultiMonitorDpiGamingModeAndClickThrough` — verifies negative-origin 150%-DPI portrait clamping, automatic primary monitor fallback on disconnect, Gaming Mode policy choices (`SuspendOverlay`, `ThrottleLowOverhead` suppressing graphs & >=2000ms refresh while shielding non-gaming subscribers, `KeepActive`), unconditional Screen-Off/Locked suspend, reversible click-through (`SetClickThrough` -> `RestoreInteractiveInput`), non-activating `PerformanceOverlayWindow`, and Dark (`Pistachio`) & Light (`Porcelain`) offscreen `RenderTargetBitmap` renders.
  30. `V3.0.26 Dev1ToDev4IntegrationDefectFixesVerification` — verifies concrete DEV.1–4 integration fixes: `SettingsWindow.LoadFromCurrentSettings()` reuses the existing `UniversalPreviewStudioView` (zero handler leak), `WindowPeekService` invokes `PeekChanged` outside `lock (_gate)` under policy suppression (re-entrancy safe), `GlobalHotkeyService.DetectBindingConflicts` catches `WindowPeek` (`Alt+Shift+K`) collisions, and `SystemMonitorView(SharedTelemetryService)` shares one telemetry hub cleanly with `PerformanceOverlayService`.
  31. `V3.0.27 Dev5SettingsStudiosOffDefaultsLazyHubTrEnCommandSpaceAndVisuals` — verifies strict OFF defaults & lazy `Ik4rusServiceHub` for Automation Studio & Performance Overlay, preserved 16-tab `SettingsWindow`, TR/EN Settings search, live TR/EN switching, interactive `AutomationStudioView` dry-run preview, Command Space TR/EN routes (`> automation studio`, `> otomasyon`, `> automation undo`, `> performance overlay`, `> performans katmani`, `> overlay interactive`), and Dark/Light offscreen renders.

### Pure Headless Non-UI Suite (`IK4RUS.Desktop.Tests.exe --headless-nonui`)
- **Result:** **`10 PASS, 0 FAIL, 0 UNAVAILABLE, 8 UNVERIFIED`** (deferred live/GUI/endurance items explicitly marked `UNVERIFIED`, never claimed passing).
- **Controlled Headless Performance Measurements (zero foreground windows, zero working-set trimming, zero forced GC):**
  - `P16.1` 1,000 Search Queries: **`P50 = 0.349 ms` | `P95 = 0.576 ms` | `P99 = 0.694 ms` | `Max = 4.532 ms`** (target `P95 < 10.0 ms`).
  - `P16.2` Adaptive Scheduler Wakeups: `SlowWidgetDelay = 5000 ms`, `AllHiddenDelay = -1` (0 wakeups/s), `Gaming/ScreenOff = Paused`.
  - `P16.3` 3,600 Audio Spectrum Frames (60s @ 60 FPS × 3 consumers): **`Total = 399.92 ms` (`0.1111 ms/frame`) | `Alloc = 640 B/frame`**.
  - `P17.1` Headless Stress (Core 2000 + Theme/Profile/Widget 500 + Layout/Shelf/Clip/Mon 100 + WS 50 + Media 200): **`Elapsed = 8,111.6 ms`**.

## 3. Items Not Verifiable Headlessly
See [LIVE_TEST_PENDING.md](LIVE_TEST_PENDING.md) for all live interactive Windows session checks (16/16 V3 modules + baseline live OS hardware/hotkey/audio checks) required before any stability claim.
