# IK4RUS Desktop V3.0 — Automated Test Report

**Branch:** `dev/v3.0`
**Base Commit:** `d63b7e6ef9bb84b749b8b792f92e379e7d81d796` (`main`, V2.0-DEV.6)
**Supplemental Reference Reviewed:** `origin/dev/v3-session-layouts` (`ea1bb809d8b40540c4db681f5bce1c6d219f97f1`)
**Target Version:** `V3.0-DEV.1` (Development Preview — NOT a stable release)

## 1. Baseline Regression Run (Pre-V3 Changes)
- **Build:** `0 Warnings, 0 Errors`
- **Full Suite (`IK4RUS.Desktop.Tests.exe`):** `160 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`
  - `UNAVAILABLE (2)`: `GlobalHotkeyService` (`RegisterHotKey` blocked by sandbox Win32 error 5; parser verified), `DedicatedVRAM Accuracy` (PDH counter restricted in environment).
  - `UNVERIFIED (1)`: `WasapiLoopbackService` (endpoint opened cleanly, no active audio playing during headless run).

## 2. V3.0-DEV.1 Final Verification Runs

### Build Verification
- `dotnet build src\IK4RUS.Desktop\IK4RUS.Desktop.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> `0 Warnings, 0 Errors`
- `dotnet build tests\IK4RUS.Desktop.Tests\IK4RUS.Desktop.Tests.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> `0 Warnings, 0 Errors`
- `dotnet build tools\IK4RUS.Verify\IK4RUS.Verify.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> `0 Warnings, 0 Errors`

### Full V2 + V3 Automated Verification Suite (`IK4RUS.Desktop.Tests.exe`)
- **Result:** `168 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (160 baseline V2 checks preserved + 8 new V3.0-DEV.1 checks; 0 regressions)
- **New V3.0-DEV.1 Passing Checks:**
  1. `V3.0.1a DesktopLayoutMemorySingleWindowDpiAndFallback` — opt-in OFF default, exact match, reused-handle reject, duplicate-handle dedupe safety, negative-origin, disconnected monitor fallback & mixed-DPI clamping.
  2. `V3.0.1b DesktopLayoutMemoryMaximizedMultiWindowAndUndoSafety` — 3 same-app + Maximized/Restorable bounds, 0 unrelated windows touched, persisted reload without transient HWNDs/PIDs, partial-failure undo retention, minimized skip.
  3. `V3.0.1c DesktopLayoutMemoryAppSwitcherIntegration` — opt-in button visibility, save/restore/undo & notifications through `AppSwitcherWindow`.
  4. `V3.0.2 DesktopSpacesCrudSwitchUndoAndFaultIsolation` — opt-in OFF default, CRUD, persistence, theme/widget/layout coordination, switchback undo & fault isolation.
  5. `V3.0.3 WorkspaceMemorySafetyExplicitConfirmAndStartupAdapter` — allowlist blocking shells/scripts/UNC/traversal/metacharacters, dry-run preview, explicit confirmation gate & injectable in-memory startup adapter (zero host startup modification).
  6. `V3.0.4 SharedMouseGestureEngineDpiSuppressionAndConflicts` — 8-direction/diagonal/deadzone/DPI normalization, fullscreen/Gaming/app suppression, conflict detection & app-specific precedence.
  7. `V3.0.5a QuickWheelPolarSubmenusProfilesAndMultiMonitorDpi` — full 4/6/8/12 wedge polar hit-testing across all 30 sectors, center cancel, nested submenus + back navigation, app-specific profiles & negative-origin/4K mixed-DPI clamping.
  8. `V3.0.5b QuickWheelSafetyVisualEditorSettingsAndRoutes` — safe action/hotkey boundaries (rejecting `javascript:`, `file://`, shell exes, `Ctrl+Alt+Del`, `Win+L`, `Alt+Tab`, `Alt+F4`, keylogging strings), 4/6/8/12 WPF dark/light render, Studio editor, Settings 16-section preservation & search, Command Space V3 routes.

### Pure Headless Non-UI Suite (`IK4RUS.Desktop.Tests.exe --headless-nonui`)
- **Result:** `10 PASS, 0 FAIL, 0 UNAVAILABLE, 8 UNVERIFIED` (deferred live/GUI/endurance items explicitly marked `UNVERIFIED`, never claimed passing).

## 3. Items Not Verifiable Headlessly
See [LIVE_TEST_PENDING.md](LIVE_TEST_PENDING.md) for all live interactive Windows session checks required before any stability claim.
