# Changelog — IK4RUS Desktop

## V3.0-DEV.3 (Development Preview — Unreleased)
- **Workspace Memory (Feature #5 — Complete Safe Opt-In Session Restore):**
  - Extended restart-safe persistence with full multi-monitor/DPI/Normal/Maximized geometry (strictly zero HWNDs or PIDs on disk).
  - Added single-use expiring `WorkspaceRestoreConsentToken` with explicit per-app entry approval and replay rejection.
  - Added controlled bounded-retry window matching and DPI/monitor-fallback layout placement (`ExecuteRestoreSessionAsync`), plus safe production `Win32SafeWorkspaceLauncher` and opt-in `Win32WorkspaceStartupAdapter` (never invoked during dev/tests), and upgraded `V3WorkspaceSuiteView` with dry-run preview & per-app checkboxes.
- **Desktop Spaces (Feature #10 — Isolation & Rollback Hardening):**
  - Fixed lock-held event invocations in `DesktopSpacesService` (`CreateSpace`/`DuplicateSpace`) and `DesktopLayoutMemoryService` (`SaveNamedLayout`).
  - Added full binding coordination (`WorkspaceId`, `WallpaperPresetId`, isolated `WidgetLayoutService` creation), transactional `rollbackOnFailure`, explicit `RollbackLastSwitch`, and Space duplicate/delete/rollback controls in `V3WorkspaceSuiteView` + Command Space `> space rollback`.
- **Gaming Mode (Feature #4 — Complete Implementation):**
  - Added `GamingModeService`, `GamingModeClassifier`, read-only `Win32GamingForegroundProbe` (zero process memory inspection, zero anti-cheat interaction), configurable detection modes (`ManualOnly`, `AllowlistOnly`, `FullscreenAndAllowlist`), Game Allowlist & Excluded Non-Game Fullscreen lists, exit grace anti-flap hold, and reversible suspension across `PerformanceService`, `NotificationService`, `SharedPointerCoordinator` (unhooks `WH_MOUSE_LL` during gaming), `WallpaperService`, `AmbientLightingService`, and Dynamic Core.
  - Added `GamingModeStudioView` in Settings (opt-in OFF default, TR/EN) and Command Space `> gaming` toggle.
- **Dynamic Core 3.0 (Feature #6 — Interruptible Transitions, Rich Notifications & Quick Controls):**
  - Fixed stale-visible layer leak and outgoing hit-testing during rapid A->B->C state interruptions.
  - Added rich notifications with subtitle, safe `ik4rus://` interactive action button, dismiss button, optional progress bar, non-lossy priority preemption re-queueing, and hover-to-pause auto-dismiss.
  - Added extensible Quick Interaction Controls bar in Expanded Core and unmistakable `AMBIENT` live indicator pill with inline Stop control.
- **Dynamic Wallpaper (Feature #2 — Lightweight Animated Procedural Layer):**
  - Added `DynamicWallpaperEngine` and `DynamicWallpaperCanvas` with 5 lightweight procedural scenes (`AuroraFlow`, `SolarHorizon`, `AmbientParticles`, `TopographicWave`, `WeatherAtmosphere`), smooth 24h time-of-day + existing local cached `WeatherService` integration (zero new web service or account), subtle pointer interactivity, strict FPS cap (5..30, bounded by `PerformanceService`), instant pause (0 ticks/s) on Gaming/Fullscreen/Hidden, Reduced Motion static frame, strict opt-in OFF default, and `WallpaperStudioView` UI.
- **Ambient Lighting (Feature #13 — Explicit Opt-In Transient Palette Sampling):**
  - Added `AmbientLightingService`, `Win32DesktopAmbientSampler` (tiny `32x18` transient GDI downsample, `GetWindowDisplayAffinity` DRM guard, zero disk/clipboard/network export), two-step explicit opt-in (`Enabled` OFF default + explicit capture session consent), unmistakable LIVE indicators in Settings & Dynamic Core, EMA smoothing + `ThemeManager.ApplyAmbientLightingPalette` integration, bounded cleanup on Gaming/Fullscreen/Screen-Off/Hidden/Disabled/Dispose, and `AmbientLightingStudioView` (verified with synthetic frame fixtures only).
- **Verification:** Expanded automated suite to `179 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (+ Pure Headless Non-UI `10 PASS, 0 FAIL`), with `0 Warnings, 0 Errors`.

## V3.0-DEV.2 (Development Preview — Unreleased)
- **Shared Pointer Coordinator (`SharedPointerCoordinator` + `Win32MouseHookSource`):** Added a single opt-in, mouse-only (`WH_MOUSE_LL`) pointer coordinator shared across Quick Wheel (#16), Mouse Gestures (#8), Smart Corners (#3), and Spotlight Cursor (#9). Guarantees zero keylogging, zero hook/timer when disabled, fullscreen/Gaming/excluded process suppression, and non-interference with normal clicks, drags, and scrolling.
- **Quick Wheel (#16) & Mouse Gestures (#8) End-to-End Integration & Hardening:**
  - Added `ValidatedPointerActionExecutor` and injectable machine side-effect adapters (`IAppLaunchAdapter`, `IUrlOpenAdapter`, `ISafeHotkeySender`, `IMediaActionAdapter`, `IIk4rusCommandAdapter`) enforcing `QuickWheelActionSafetyValidator` at every execution boundary.
  - Fixed lock-held event callbacks in `QuickWheelService`, added physical-pixel mixed-DPI positioning and generation-guarded interruptible scale+opacity animations in `QuickWheelOverlayWindow`, implemented icon/label/blur/per-wedge accent rendering in `QuickWheelCanvasControl`, added safety validation to `MouseGestureService`, and fixed submenu back-click button-up consumption in `SharedPointerCoordinator`.
  - Upgraded `QuickWheelStudioView` in Settings with app-profile CRUD, icon/label/blur/accent/hold/animation controls, interactive Mouse Gesture capture pad & binding editor, and wired full App lifecycle + cleanup on disable/exit.
- **Smart Corners (Feature #3):** Added `SmartCornersService` & `SmartCornerGeometry` with per-monitor corner assignments (+ global fallback), dwell timing, cooldown/debounce, re-entry hysteresis arming, multi-monitor shared-seam guard, button-held drag yield, fullscreen/Gaming suppression, Settings UI, Command Space routes, TR/EN localization, and strict opt-in OFF default.
- **Spotlight Cursor (Feature #9):** Added `SpotlightCursorService`, DPI-normalized `CursorShakeDetector` (with anti-false-trigger guards against pans, jitter, slow movement, circles, and drags), and non-activating click-through `SpotlightCursorOverlayWindow` (`Ring`/`Halo`/`SpotlightDim` styles), plus Settings UI, Command Space routes, TR/EN localization, and strict opt-in OFF default.
- **Verification:** Expanded automated suite to `173 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (+ Pure Headless Non-UI `10 PASS, 0 FAIL`), with `0 Warnings, 0 Errors`.

## V3.0-DEV.1 (Development Preview — Unreleased)
- **Baseline:** Derived cleanly from `main` (`V2.0-DEV.6`, 160 baseline PASS checks preserved).
- **Desktop Layout Memory (Feature #1):** Integrated and overhauled from `origin/dev/v3-session-layouts` (`ea1bb80`) into lazy/shared `DesktopLayoutMemoryService` with 3 quick slots + named persisted layouts, monitor fallback, mixed-DPI & negative-origin work-area clamping, Normal + Maximized + `rcNormalPosition` restorable geometry, bounded Undo stack with partial-failure retention, strict reused-handle rejection, 1-to-1 multiple-same-app window matching, injectable `IWindowLayoutBackend`, and opt-in `EnableDesktopLayoutMemory` toggle.
- **Desktop Spaces Foundation (Feature #10):** Added `DesktopSpacesService` binding independent widget layouts, themes, workspaces, and optional window layouts with atomic JSON persistence, fault-isolated switching, switchback undo, UI controls in Workspaces/Settings, and opt-in `EnableDesktopSpaces` toggle.
- **Workspace Memory Foundation (Feature #5):** Added `WorkspaceMemoryService` capturing restart-safe workspace snapshots (never storing transient HWNDs), strict allowlist blocking shells/scripts/traversal, explicit user restore permission gate, dry-run preview, injectable startup adapter (zero real startup changes during dev), UI integration, and opt-in `EnableWorkspaceMemory` toggle.
- **Quick Wheel & Shared Mouse Gestures Foundation (Features #16 & #8):** Added shared `MouseGestureEngine` (8-direction DPI-normalized gesture recognition, excluded apps/fullscreen guard, conflict detection) and `QuickWheelService` + `QuickWheelOverlayWindow` (4/6/8/12 radial wedges, center cancel, release-to-invoke, nested submenus with depth guard, app-specific profiles, multi-monitor/mixed-DPI clamping, safe action boundaries without keylogging, visual WPF editor/preview in Settings, opt-in OFF defaults).
- **Docs & Verification:** Added `V3_SCOPE_MATRIX.md`, `LIVE_TEST_PENDING.md`, `TEST_REPORT.md`, `PROGRESS.md`, and comprehensive synthetic/headless V3 automated tests.

## V2.0-DEV.6
- Development preview baseline on `main` (`d63b7e6ef9bb84b749b8b792f92e379e7d81d796`).
