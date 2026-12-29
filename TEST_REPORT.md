# IK4RUS Desktop V3.0 — Automated Test Report

**Branch:** `dev/v3.0`
**Base Commit:** `d63b7e6ef9bb84b749b8b792f92e379e7d81d796` (`main`, V2.0-DEV.6)
**Prior Checkpoints:** `53afcc5` (`V3.0-DEV.1`) -> `71a7b0e` (`V3.0-DEV.2`) -> `61dde59` (`V3.0-DEV.3`) -> `058a584` (`V3.0-DEV.4`) -> `83bfc2a` (`V3.0-DEV.5`) -> `2e8b4d4` (`V3.0-DEV.6`) -> `df598af` (`V3.0-DEV.7`)
**Target Version:** `V3.0-DEV.8` (Development Preview — Live Interactive Windows Validation Pending — NOT a stable release)

## 1. Regression History
- **V2.0-DEV.6 Baseline:** `160 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.1 Checkpoint:** `168 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.2 Checkpoint:** `173 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.3 Checkpoint:** `179 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.4 Checkpoint:** `185 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.5 Checkpoint:** `191 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.6 Checkpoint:** `192 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.7 Checkpoint:** `194 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.8 Current:** **`204 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (`0 Warnings, 0 Errors`)
  - `UNAVAILABLE (2)`: `GlobalHotkeyService` (`RegisterHotKey` blocked by sandbox Win32 error 5 / `ERROR_ACCESS_DENIED`; binding parser verified; live OS table requires interactive desktop session), `V0.2.5 DedicatedVRAM Accuracy` (PDH Dedicated Usage counter restricted in sandbox; 7.96 GiB capacity verified on LUID; live counter not claimed PASS).
  - `UNVERIFIED (1)`: `P3 WasapiLoopbackService` (WASAPI endpoint `48000Hz/2ch` opened cleanly, no active audio playing during headless run — `Packets=0, PeakRMS=0.0000`).

## 2. V3.0-DEV.8 Verification Runs

### Build Verification (Release, deterministic sanitized `PathMap`)
- `dotnet build src\IK4RUS.Desktop\IK4RUS.Desktop.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tests\IK4RUS.Desktop.Tests\IK4RUS.Desktop.Tests.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tools\IK4RUS.Verify\IK4RUS.Verify.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**

### Full V2 + V3 Automated Verification Suite (`IK4RUS.Desktop.Tests.exe`)
- **Result:** **`204 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (160 baseline V2 + 34 DEV.1–DEV.7 + 10 DEV.8 checks; 0 regressions; pre-existing `V3.0.13` `DynamicCoreWindow` close-time lifecycle defect fixed and passing without test weakening).
- **Preserved V3.0-DEV.1..DEV.7 Passing Checks (34):** `V3.0.1a`..`V3.0.30` (including `V3.0.13 DynamicCore3InterruptibleTransitionsRichNotificationsAndQuickControls` passing cleanly with `_isClosingOrClosed` lifecycle guard).
- **New V3.0-DEV.8 Targeted Shortcut & Compatibility Checks (10 — synthetic/injected fixtures + safe transient disposable OS probe ONLY):**
  35. `V3.0.31 ShortcutChordNormalizationLayoutAndAltGrSemantics` — canonical modifier normalization, lone-modifier rejection, TR-Q/TR-F/EN KLID classification, AltGr (`Ctrl+Alt`) symbol overlap (`@`), OEM drift, and single-key global guard.
  36. `V3.0.32 ShortcutCatalogConflictEvaluatorAlternativesAndOsProbe` — full 13 global + Explorer + pointer + local catalog, reordered duplicate & hard-reserved Windows combo refusal, severity precedence (`Conflict > Unavailable > Risky > Clean`), mock & disposable `Win32DisposableHotkeyProbe` (honest Win32 error 5 in sandbox), and non-mutating safe alternatives.
  37. `V3.0.33 SharedMouseTriggerArbitrationAndNativeInputPreservation` — Quick Wheel / Gesture / Smart Corners / Spotlight conflict analysis + `SharedPointerCoordinator` quick right-click, quick middle-click, left drag, wheel, and XButton pass-through.
  38. `V3.0.34 ShortcutAppRulesGamingModeAndStrictJsonPortability` — strict OFF defaults, opt-in VS Code preset & Gaming Mode suppression persistence, strict data-only JSON export/dry-run/approve, and script-token / reserved-combo (even disabled) / duplicate rejection.
  39. `V3.0.35 ShortcutManagerStudioUiExplicitRecordingAndSettingsIntegration` — SettingsWindow hosting, focus-only explicit chord recording gate, JSON export, reset defaults, and TR/EN + Dark/Light compatibility.
  40. `V3.0.36 RuntimePerAppAndGamingHotkeyReleaseRestoreCoordinator` — zero-hook default, `EVENT_SYSTEM_FOREGROUND` own-slot release/restore via fake registrar & real `GlobalHotkeyService` self-owned `SuspendSlot`/`RestoreSlot` + disposable probe.
  41. `V3.0.37 TransactionalSettingsApplyRollbackClearedPersistenceAndStrictDiNonGlobal` — cleared-slot restart survival (`ClearedGlobalShortcutIds`), automatic & explicit rollback across settings + pointer services, strict DI global+non-global JSON export/dry-run/import, and SettingsWindow `Esc`/Save guards.
  42. `V3.0.38 RealPointerCoordinatorRuntimeArbitrationNativeDragAndAppSuppression` — middle-drag cancel (`HoldMoveCancelDip`), multi-button left-drag+right-cancel guard, shared Quick Wheel vs Gesture arbitration, modified XButton pass-through, and per-app `SuspendPointerTriggers` suppression.
  43. `V3.0.39 RuntimeHookFailureOccupiedRestoreAndPerAppProfileBinding` — failed `SetWinEventHook` safe fallback (never strands slots suspended; Gaming Mode still works), occupied `1409` restore failure reporting (`SlotRestoreFailed`, `FailedRestoreSlotIds`) + `RetryFailedRestores()` recovery, independent per-app rule Enable/Disable without deletion, Smart Profile binding (`BoundProfileId`), and unsafe `BoundProfileId` JSON rejection.
  44. `V3.0.40 EditableActionableLocalBindingsPerScopeDuplicatesAndLocalizationUiAudit` — all 15 centralized editable actionable module-local bindings (`LocalShortcutRuntime`), per-scope duplicate prevention & cross-scope reuse, fixed navigation/typing key protection, full 13-slot default conflict & `AppLocalConflictsUnknown` audit, lazy-init preservation (`HasCreatedShortcutAppRules == false`), non-global disable-all/reset, TR/EN live switching without broken text, and Settings search keywords.

### Pure Headless Non-UI Suite (`IK4RUS.Desktop.Tests.exe --headless-nonui`)
- **Result:** **`10 PASS, 0 FAIL, 0 UNAVAILABLE, 8 UNVERIFIED`** (deferred live/GUI/endurance items explicitly marked `UNVERIFIED`, never claimed passing).
- **Controlled Headless Workload Timings (DEV.8 Release run — zero foreground windows, zero working-set trimming, zero forced GC):**
  - `P16.1` 1,000 Search Queries: **`P50 = 0.238 ms` | `P95 = 0.375 ms` | `P99 = 0.464 ms` | `Max = 3.254 ms`** (target `P95 < 10.0 ms`).
  - `P16.2` Adaptive Scheduler Wakeups: `SlowWidgetDelay = 5000 ms`, `AllHiddenDelay = -1` (0 wakeups/s), `Gaming/ScreenOff = Paused`.
  - `P16.3` 3,600 Audio Spectrum Frames (60s @ 60 FPS × 3 consumers): **`Total = 315.22 ms` (`0.0876 ms/frame`) | `Alloc = 640 B/frame`**.
  - `P17.1` Headless Stress (Core 2000 + Theme/Profile/Widget 500 + Layout/Shelf/Clip/Mon 100 + WS 50 + Media 200): **`Elapsed = 7,198.8 ms`**.

## 3. Items Not Verifiable Headlessly
See [LIVE_TEST_PENDING.md](LIVE_TEST_PENDING.md) for all live interactive Windows 11 desktop checks (16/16 V3 modules + DEV.8 live `RegisterHotKey` / TR-Q & TR-F AltGr / physical mouse checks + baseline hardware/audio checks) required before any stability claim.
