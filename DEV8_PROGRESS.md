# IK4RUS Desktop V3.0-DEV.8 — Progress & Release Summary

> **Status:** `V3.0-DEV.8 DEVELOPMENT PREVIEW READY (AUTOMATED SUITE 204 PASS / 0 FAIL; LIVE INTERACTIVE WINDOWS VALIDATION PENDING)` — **Development Preview, NOT Stable.**
> **Branch:** `dev/v3.0` | **DEV.7 Baseline:** `df598af` (preserved untouched) | **Prior WIP Commit:** `a4c4eb8` | **Git Stage / Push:** Intentionally left unstaged for PM audit & commit.

## 1. Release Build & Automated Verification Results

- **Desktop Release Build (`src/IK4RUS.Desktop/IK4RUS.Desktop.csproj -c Release --no-restore`):** `PASS` (`0 Warnings, 0 Errors`, version `3.0.0-dev.8`).
- **Test Project Release Build (`tests/IK4RUS.Desktop.Tests/IK4RUS.Desktop.Tests.csproj -c Release --no-restore`):** `PASS` (`0 Warnings, 0 Errors`).
- **Verifier Tool Release Build (`tools/IK4RUS.Verify/IK4RUS.Verify.csproj -c Release --no-restore`):** `PASS` (`0 Warnings, 0 Errors`, version `3.0.0-dev.8`).
- **Full Automated Verification Suite (`IK4RUS.Desktop.Tests.exe`):** **`204 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (`0` regressions; baseline 194 PASS + 10 DEV.8 tests `V3.0.31`–`V3.0.40`).
  - `[PASS]` **`V3.0.13`** `DynamicCore3InterruptibleTransitionsRichNotificationsAndQuickControls` *(reproducible close-time lifecycle defect fixed in `DynamicCoreWindow.xaml.cs` with `_isClosingOrClosed` guards; zero test weakening)*.
  - `[PASS]` `V3.0.31` `ShortcutChordNormalizationLayoutAndAltGrSemantics`
  - `[PASS]` `V3.0.32` `ShortcutCatalogConflictEvaluatorAlternativesAndOsProbe`
  - `[PASS]` `V3.0.33` `SharedMouseTriggerArbitrationAndNativeInputPreservation`
  - `[PASS]` `V3.0.34` `ShortcutAppRulesGamingModeAndStrictJsonPortability`
  - `[PASS]` `V3.0.35` `ShortcutManagerStudioUiExplicitRecordingAndSettingsIntegration`
  - `[PASS]` `V3.0.36` `RuntimePerAppAndGamingHotkeyReleaseRestoreCoordinator`
  - `[PASS]` `V3.0.37` `TransactionalSettingsApplyRollbackClearedPersistenceAndStrictDiNonGlobal`
  - `[PASS]` `V3.0.38` `RealPointerCoordinatorRuntimeArbitrationNativeDragAndAppSuppression`
  - `[PASS]` `V3.0.39` `RuntimeHookFailureOccupiedRestoreAndPerAppProfileBinding` *(failed `SetWinEventHook` safe fallback, occupied `1409` restore failure reporting + retry, independent per-app Enable/Disable & Smart Profile binding)*
  - `[PASS]` `V3.0.40` `EditableActionableLocalBindingsPerScopeDuplicatesAndLocalizationUiAudit` *(15 editable local bindings, per-scope duplicate & fixed-nav protection, full default conflict & `AppLocalConflictsUnknown` audit, lazy-init, TR/EN live UI & Settings search)*
  - `[UNAVAILABLE]` `GlobalHotkeyService`: Win32 error `5 (ERROR_ACCESS_DENIED)` in sandbox (binding parser verified; live OS table requires interactive desktop session).
  - `[UNAVAILABLE]` `V0.2.5 DedicatedVRAM Accuracy`: PDH Dedicated Usage counter inaccessible in sandbox (7.96 GiB capacity verified on LUID).
  - `[UNVERIFIED]` `P3 WasapiLoopbackService`: WASAPI endpoint opened cleanly (`48000Hz/2ch`), no active audio playing (`Packets=0, PeakRMS=0.0000`).
- **Pure Headless Non-UI Suite (`--headless-nonui`):** **`10 PASS, 0 FAIL, 0 UNAVAILABLE, 8 UNVERIFIED`** *(8 expected deferred live-PC GUI/endurance gates)*.

## 2. Implemented & Verified Scope

1. **V3.0.13 Lifecycle Fix (`DynamicCoreWindow.xaml.cs`):**
   - Added `_isClosingOrClosed` lifecycle guard in `OnClosing`, `OnClosed`, `Window_Deactivated`, `ShowWithoutActivating`, `OnStateMachineChanged`, `ApplyVisualState`, `OnTrackChangeToastRequested`, and `Tick`, preventing `Window_Deactivated` -> `CollapseManual()` from re-entering `Show()` during `Close()`.
2. **Central Editable Shortcuts (13 Global + 15 Actionable Local + Customizable Non-Global Triggers):**
   - All 13 DEV.7 global hotkeys editable, clearable, disableable, and resettable with 0 silent mutations to existing user defaults.
   - Centralized **15 editable actionable module-local shortcuts** across 4 focused scopes (`CommandSpace` Favorite/CopyPath/OpenFolder, `Clipboard` PlainPaste/SendToShelf, `AppSwitcher` MoveMonitor/ToggleMaximize/Minimize/PinPip/CloseWindow, `DesktopCanvas` Duplicate/Group/Ungroup/DistributeH/DistributeV) via `LocalShortcutRuntime`, with per-scope duplicate blocking and fixed navigation/typing key protection.
   - Fixed standard accessibility/dialog-navigation keys (9 groups: `Esc`, `Enter`, `Tab`, `Arrows`, standard `Ctrl+Z/Y/C/V/A/Del`, `Space` preview) explicitly retained non-editable and labeled `[FIXED]`.
   - Non-global bindings (Explorer Quick Preview toggle, Quick Wheel, Mouse Gestures, Smart Corners, Spotlight Cursor, Dynamic Core 4 mouse actions incl. `None`) support independent enable/disable, parameter editing, `Disable All Pointer Triggers`, and `Reset Non-Global Defaults`.
3. **Runtime Hotkey Release/Restore, Hook Failure, Occupied Restore & Per-App Profile Binding (`RuntimeShortcutSuppressionCoordinator.cs`, `ShortcutAppRulesAndPortability.cs`, `GlobalHotkeyService.cs`, `App.xaml.cs`):**
   - Event-driven `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` (zero polling, zero global keyboard hook, zero hook when idle).
   - Safe degradation when `SetWinEventHook` fails (`IsForegroundHookFailed`, never strands hotkeys suspended).
   - Honest failure tracking & notification when `RestoreSlot` encounters occupied `1409` (`SlotRestoreFailed`, `FailedRestoreSlotIds`, `RetryFailedRestores()`).
   - Independent per-app rule **Enable/Disable**, **Pointer Trigger Suppression**, and **Smart Profile Binding** (`BoundProfileId` integrated with `ProfileService.TryActivateAutomatic` / `RestoreAfterAutomaticTrigger`).
4. **Transactional Rollback, Strict DI Portability, Pointer Arbitration & Live TR/EN Studio UI (`ShortcutTransactionCoordinator.cs`, `SharedPointerCoordinator.cs`, `ShortcutManagerStudioView.cs`, `SettingsWindow.xaml.cs`):**
   - Atomic snapshot & rollback across global, editable local, non-global, and per-app rules (preserving lazy-init of `ShortcutAppRules` & pointer services) plus strict DI Dry-Run JSON import/export.
   - `SharedPointerCoordinator` preserves native middle/right drags (`HoldMoveCancelDip = 18 DIP`), multi-button drag/drop cancel, unmodified `XButton`, and per-app pointer suppression.
   - Full live TR/EN `ApplyLocalizedTexts()` in `ShortcutManagerStudioView` and expanded Settings search indexing.

## 3. Pending Live Interactive Windows 11 Validation (Honest Boundary)
Live interactive desktop validation remains pending in [LIVE_TEST_PENDING.md](LIVE_TEST_PENDING.md) (#17–#19): live `RegisterHotKey` probing outside sandbox, real third-party app focus handoff, physical TR-Q / TR-F AltGr typing, and real physical mouse drag/click testing. Do **not** treat `V3.0-DEV.8` as Stable.

## 4. Packaging Hygiene
- `V3.0-DEV.8` Release portable folder (`dist/IK4RUS-Desktop-V3.0-DEV.8-win-x64`), Portable ZIP, clean Source ZIP, and SHA256 manifest prepared cleanly with zero `.pdb`, zero user data, zero credentials, and zero other projects.
- All `V3.0-DEV.1`..`V3.0-DEV.7` archives and directories remain 100% untouched (verified via SHA256).
