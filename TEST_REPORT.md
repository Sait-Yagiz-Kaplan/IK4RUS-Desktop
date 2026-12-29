# IK4RUS Desktop V3.0 — Automated Test Report

**Branch:** `dev/v3.0`
**Base Commit:** `d63b7e6ef9bb84b749b8b792f92e379e7d81d796` (`main`, V2.0-DEV.6)
**Prior Checkpoints:** `53afcc5` (`V3.0-DEV.1`) -> `71a7b0e` (`V3.0-DEV.2`)
**Target Version:** `V3.0-DEV.3` (Development Preview — NOT a stable release)

## 1. Regression History
- **V2.0-DEV.6 Baseline:** `160 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.1 Checkpoint:** `168 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.2 Checkpoint:** `173 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.3 Current:** **`179 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (`0 Warnings, 0 Errors`)
  - `UNAVAILABLE (2)`: `GlobalHotkeyService` (`RegisterHotKey` blocked by sandbox Win32 error 5; parser verified), `DedicatedVRAM Accuracy` (PDH counter restricted in environment).
  - `UNVERIFIED (1)`: `WasapiLoopbackService` (endpoint opened cleanly, no active audio playing during headless run).

## 2. V3.0-DEV.3 Final Verification Runs

### Build Verification
- `dotnet build src\IK4RUS.Desktop\IK4RUS.Desktop.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tests\IK4RUS.Desktop.Tests\IK4RUS.Desktop.Tests.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tools\IK4RUS.Verify\IK4RUS.Verify.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**

### Full V2 + V3 Automated Verification Suite (`IK4RUS.Desktop.Tests.exe`)
- **Result:** **`179 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (160 baseline V2 + 8 DEV.1 + 5 DEV.2 + 6 new DEV.3 checks; 0 regressions)
- **Preserved V3.0-DEV.1 + DEV.2 Passing Checks (13):** `V3.0.1a`, `V3.0.1b`, `V3.0.1c`, `V3.0.2`, `V3.0.3`, `V3.0.4`, `V3.0.5a`, `V3.0.5b`, `V3.0.6a`, `V3.0.6b`, `V3.0.7`, `V3.0.8`, `V3.0.9`.
- **New V3.0-DEV.3 Passing Checks (6 — 100% synthetic/injected fixtures; zero real desktop capture, input hooks, app launches, or OS startup mutation):**
  14. `V3.0.10 WorkspaceMemorySessionRestoreConsentRetriesAndLayoutPlacement` — verifies restart-safe snapshot persistence (zero HWNDs/PIDs on disk), dry-run preview, single-use expiring per-app consent token (missing/expired/replay tokens rejected with zero launches), per-app user decline honored, unsafe shell (`powershell.exe`) blocked even if enabled, controlled bounded retries matching a delayed newly spawned window 1-to-1 while leaving unrelated pre-existing windows untouched, and DPI/monitor-aware layout placement (including Maximized state) via injected test adapters.
  15. `V3.0.11 DesktopSpacesIsolationBindingsTransactionalRollbackAndReload` — verifies lock-safe `SpacesChanged` event notifications during `CreateSpace`/`DuplicateSpace`, persistence of `ThemeId`/`WidgetLayoutId`/`WorkspaceId`/`WallpaperPresetId`/`WindowLayoutId`, isolated `WidgetLayoutService` coordination, explicit `RollbackLastSwitch` (reverting theme, widget layout, workspace, wallpaper preset, and window layout undo), and transactional `rollbackOnFailure` reverting earlier applied bindings when a later binding throws.
  16. `V3.0.12 GamingModeClassificationReversibleEffectsAndSharedSuspension` — verifies strict opt-in OFF default, safe foreground classification ignoring excluded non-game fullscreen apps (`chrome`, `explorer`/`Progman`), detecting user-allowlisted games (`eldenring`) even windowed, exit grace anti-flap period, reversible suspension of `PerformanceService` (Smooth -> Eco -> Smooth), `NotificationService`, `SharedPointerCoordinator` (actually unhooking `WH_MOUSE_LL` during gaming and restoring hook on exit), `WallpaperService`, and `AmbientLightingService`, plus `ManualOnly` mode and manual activation/deactivation.
  17. `V3.0.13 DynamicCore3InterruptibleTransitionsRichNotificationsAndQuickControls` — verifies extensible `DynamicCoreQuickControl` registration/safety/invocation, rapid A->B->C->D->A interruptible state transitions without stale hit-testable layers, rich notifications (`Subtitle`, safe `ik4rus://` action button, unsafe URI rejection, progress bar, non-lossy priority preemption re-queueing, hover-to-pause auto-dismiss), and controlled offscreen `RenderTargetBitmap` verification in Dark (Pistachio) & Light (Porcelain) themes.
  18. `V3.0.14 DynamicWallpaperProceduralTimeWeatherRenderBoundsPauseAndReducedMotion` — verifies strict opt-in OFF gate (`OPT_IN_REQUIRED`), time-of-day + existing local `WeatherService` cache awareness (zero network requests), WMO weather code mapping, offscreen `RenderTargetBitmap` pixel verification confirming distinct non-blank renders across Day Clear and Night Snow scenes, Eco FPS cap (`15`), pause timer shutdown (`0 ticks/s`), Reduced Motion static frame, and `WallpaperRenderSurface` integration.
  19. `V3.0.15 AmbientLightingSyntheticProtectedContentCleanupAndDev3Ui` — verifies two-step explicit opt-in (`Enabled` OFF default + explicit consent gate), synthetic BGRA frame sampling + EMA smoothing + `ThemeManager` integration, immediate DRM/protected content skip + buffer release + palette clear, bounded resource cleanup on Gaming Mode / Fullscreen / Hidden / Stop, strict OFF defaults and lazy ServiceHub instantiation for DEV.3 services, Settings UI (`GamingModeStudio`, `AmbientLightingStudio`, `WallpaperStudio`, `V3WorkspaceSuite`), Settings search, TR/EN switching, and Command Space `> gaming`, `> dynamic wallpaper`, `> ambient`, `> space rollback`, `> workspace memory` routes.

### Pure Headless Non-UI Suite (`IK4RUS.Desktop.Tests.exe --headless-nonui`)
- **Result:** **`10 PASS, 0 FAIL, 0 UNAVAILABLE, 8 UNVERIFIED`** (deferred live/GUI/endurance items explicitly marked `UNVERIFIED`, never claimed passing).

## 3. Items Not Verifiable Headlessly
See [LIVE_TEST_PENDING.md](LIVE_TEST_PENDING.md) for all live interactive Windows session checks required before any stability claim.
