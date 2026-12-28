# Changelog — IK4RUS Desktop

## V3.0-DEV.1 (Development Preview — Unreleased)
- **Baseline:** Derived cleanly from `main` (`V2.0-DEV.6`, 160 baseline PASS checks preserved).
- **Desktop Layout Memory (Feature #1):** Integrated and overhauled from `origin/dev/v3-session-layouts` (`ea1bb80`) into lazy/shared `DesktopLayoutMemoryService` with 3 quick slots + named persisted layouts, monitor fallback, mixed-DPI & negative-origin work-area clamping, Normal + Maximized + `rcNormalPosition` restorable geometry, bounded Undo stack with partial-failure retention, strict reused-handle rejection, 1-to-1 multiple-same-app window matching, injectable `IWindowLayoutBackend`, and opt-in `EnableDesktopLayoutMemory` toggle.
- **Desktop Spaces Foundation (Feature #10):** Added `DesktopSpacesService` binding independent widget layouts, themes, workspaces, and optional window layouts with atomic JSON persistence, fault-isolated switching, switchback undo, UI controls in Workspaces/Settings, and opt-in `EnableDesktopSpaces` toggle.
- **Workspace Memory Foundation (Feature #5):** Added `WorkspaceMemoryService` capturing restart-safe workspace snapshots (never storing transient HWNDs), strict allowlist blocking shells/scripts/traversal, explicit user restore permission gate, dry-run preview, injectable startup adapter (zero real startup changes during dev), UI integration, and opt-in `EnableWorkspaceMemory` toggle.
- **Quick Wheel & Shared Mouse Gestures Foundation (Features #16 & #8):** Added shared `MouseGestureEngine` (8-direction DPI-normalized gesture recognition, excluded apps/fullscreen guard, conflict detection) and `QuickWheelService` + `QuickWheelOverlayWindow` (4/6/8/12 radial wedges, center cancel, release-to-invoke, nested submenus with depth guard, app-specific profiles, multi-monitor/mixed-DPI clamping, safe action boundaries without keylogging, visual WPF editor/preview in Settings, opt-in OFF defaults).
- **Docs & Verification:** Added `V3_SCOPE_MATRIX.md`, `LIVE_TEST_PENDING.md`, `TEST_REPORT.md`, `PROGRESS.md`, and comprehensive synthetic/headless V3 automated tests.

## V2.0-DEV.6
- Development preview baseline on `main` (`d63b7e6ef9bb84b749b8b792f92e379e7d81d796`).
