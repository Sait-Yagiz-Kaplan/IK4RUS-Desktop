# IK4RUS Desktop V3.0 — Automated Test Report

**Branch:** `dev/v3.0`
**Base Commit:** `d63b7e6ef9bb84b749b8b792f92e379e7d81d796` (`main`, V2.0-DEV.6)
**Prior Checkpoint:** `53afcc5` (`V3.0-DEV.1`)
**Target Version:** `V3.0-DEV.2` (Development Preview — NOT a stable release)

## 1. Regression History
- **V2.0-DEV.6 Baseline:** `160 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.1 Checkpoint:** `168 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.2 Current:** **`173 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (`0 Warnings, 0 Errors`)
  - `UNAVAILABLE (2)`: `GlobalHotkeyService` (`RegisterHotKey` blocked by sandbox Win32 error 5; parser verified), `DedicatedVRAM Accuracy` (PDH counter restricted in environment).
  - `UNVERIFIED (1)`: `WasapiLoopbackService` (endpoint opened cleanly, no active audio playing during headless run).

## 2. V3.0-DEV.2 Final Verification Runs

### Build Verification
- `dotnet build src\IK4RUS.Desktop\IK4RUS.Desktop.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tests\IK4RUS.Desktop.Tests\IK4RUS.Desktop.Tests.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tools\IK4RUS.Verify\IK4RUS.Verify.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**

### Full V2 + V3 Automated Verification Suite (`IK4RUS.Desktop.Tests.exe`)
- **Result:** **`173 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (160 baseline V2 + 8 DEV.1 + 5 new DEV.2 checks; 0 regressions)
- **Preserved V3.0-DEV.1 Passing Checks (8):**
  1. `V3.0.1a DesktopLayoutMemorySingleWindowDpiAndFallback`
  2. `V3.0.1b DesktopLayoutMemoryMaximizedMultiWindowAndUndoSafety`
  3. `V3.0.1c DesktopLayoutMemoryAppSwitcherIntegration`
  4. `V3.0.2 DesktopSpacesCrudSwitchUndoAndFaultIsolation`
  5. `V3.0.3 WorkspaceMemorySafetyExplicitConfirmAndStartupAdapter`
  6. `V3.0.4 SharedMouseGestureEngineDpiSuppressionAndConflicts` (strengthened with safety rejection test)
  7. `V3.0.5a QuickWheelPolarSubmenusProfilesAndMultiMonitorDpi`
  8. `V3.0.5b QuickWheelSafetyVisualEditorSettingsAndRoutes`
- **New V3.0-DEV.2 Passing Checks (5):**
  9. `V3.0.6a SharedPointerCoordinatorHookLifecycleAndSuppression` — strict opt-in OFF default installs zero hooks & zero timers; all 4 pointer consumers (Quick Wheel, Mouse Gestures, Smart Corners, Spotlight Cursor) share exactly 1 hook; unrelated normal inputs (move, left click, wheel, short right-click) pass through untouched; Fullscreen, Gaming Mode, and excluded apps suppress cleanly; disabling all consumers immediately unhooks and cleans up.
  10. `V3.0.6b QuickWheelAndMouseGesturesEndToEndTrajectoriesAndAdapters` — synthetic mouse trajectories through `SharedPointerCoordinator` covering `MiddleButtonHold` timing, nested submenu navigation & right-click back (consuming both Down & Up to prevent stray context menus), VS Code app-specific profile auto-selection, `SafeHotkey` VK chord parsing (without OS `SendInput`), `Alt+RightClick` chord center cancel, Mouse Gesture `U` & `U-R` -> `OpenQuickWheel` handoff, and all safe action kinds routed via injected `RecordingPointerAdapters` while unsafe shell/URL/system-hotkey targets trigger zero adapter calls.
  11. `V3.0.7 SmartCornersMultiMonitorDwellSeamGuardCooldownAndSuppression` — 3-monitor geometry (negative-origin portrait + primary + 4K 150% DPI), per-monitor corner overrides, shared-seam guard blocking inner adjacent corners, dwell timing (`280 ms`), re-entry hysteresis preventing repeat firing while resting in corner, button-held drag yield, coordinator dispatch, safety rejection, and JSON persistence reload.
  12. `V3.0.8 SpotlightCursorShakeAntiFalseTriggersAndClickThroughOverlay` — positive DPI-normalized shake detection at 100% & 150% DPI, live cursor follow & timeout expiry, plus 6 negative anti-false-trigger guards (fast straight pan, micro-jitter, slow careful movement, smooth circle, button-held drag scrub, fullscreen suppression), and offscreen WPF render verification of `SpotlightCursorOverlayWindow` (`Ring`, `Halo`, `SpotlightDim` across dark/light themes, strictly non-activating & click-through).
  13. `V3.0.9 Dev2SettingsStudioPersistenceLocalizationAndCommandSpace` — strict OFF defaults for `EnableSmartCorners` & `EnableSpotlightCursor`, lazy ServiceHub verification, upgraded `QuickWheelStudioView` app-profile/gesture/corner/spotlight CRUD & safety checks, Settings search index (`smart corners`, `akilli kose`, `spotlight`, `imlec`), icon/label/blur preview render, TR/EN switching, and Command Space `> wheel`, `> corner`, `> spotlight` routes.

### Pure Headless Non-UI Suite (`IK4RUS.Desktop.Tests.exe --headless-nonui`)
- **Result:** **`10 PASS, 0 FAIL, 0 UNAVAILABLE, 8 UNVERIFIED`** (deferred live/GUI/endurance items explicitly marked `UNVERIFIED`, never claimed passing).

## 3. Items Not Verifiable Headlessly
See [LIVE_TEST_PENDING.md](LIVE_TEST_PENDING.md) for all live interactive Windows session checks required before any stability claim.
