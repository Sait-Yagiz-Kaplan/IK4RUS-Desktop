# IK4RUS Desktop V3.0 — Progress Log

## Baseline & Backup Proof
- Clean `main` verified untouched at `d63b7e6ef9bb84b749b8b792f92e379e7d81d796` (V2.0-DEV.6).
- Supplemental branch `origin/dev/v3-session-layouts` inspected at `ea1bb809d8b40540c4db681f5bce1c6d219f97f1`.
- Active development branch: `dev/v3.0`.
- Baseline regression verified: `160 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`).

## Forensic Review of `origin/dev/v3-session-layouts` (`ea1bb80`)
Concrete defects found and resolved during integration into `DesktopLayoutMemoryService`:
1. `LayoutMemory.Plan` called `current.ToDictionary(e => e.Id)` (crash risk on duplicate live handles) and lacked persisted cross-session 1-to-1 matching -> replaced with safe deduplication + two-pass exact-live / deterministic cross-instance 1-to-1 matcher with strict reused-handle rejection and zero touching of unrelated windows.
2. Disconnected or renumbered monitors silently dropped windows -> added `ResolveTargetMonitor` fallback chain (`DeviceName -> MonitorIndex -> Primary`) with honest `UsedMonitorFallback` / `FallbackMonitorCount` reporting.
3. Zero DPI or work-area-normalized coordinate awareness -> added `SourceDpiX/Y`, `SourceWorkArea`, and relative ratios (`RelativeX/Y/Width/Height`) with mixed-DPI scaling and work-area clamping (including negative-origin portrait and smaller displays).
4. Maximized windows were skipped on both Save and Restore and normal restorable bounds were lost -> added `Normal` + `Maximized` capture/restore with `WINDOWPLACEMENT.rcNormalPosition` screen-coordinate conversion and clean un-maximize / place-then-maximize sequencing.
5. `SWP_ASYNCWINDOWPOS` masked UIPI/rejected moves and raw Win32 P/Invokes were embedded in UI code -> extracted `IWindowLayoutBackend` + `Win32WindowLayoutBackend` using synchronous `SetWindowPos` return checking and honest failure reporting.
6. Ephemeral single-window memory only with no opt-in switch, service hub lifecycle, or persistence -> moved into lazy/shared `DesktopLayoutMemoryService : IIk4rusService`, bounded 10-step undo stack with partial-failure retention, 3 quick slots + named persisted layouts (never writing HWNDs/PIDs to disk), and strict opt-in OFF default (`EnableDesktopLayoutMemory`).

## V3.0-DEV.1 Completed Milestones
- [x] Baseline build, regression check (`160 PASS`), backup proof, and V3 scope/verification tracking docs.
- [x] Desktop Layout Memory overhaul, bug fixes, backend abstraction, App Switcher + Settings + Command Space integration, and full synthetic test coverage (`V3.0.1a/b/c`).
- [x] Desktop Spaces (`DesktopSpacesService`) & Workspace Memory (`WorkspaceMemoryService`) foundation with strict opt-in OFF defaults, safe allowlists, explicit restore permission gate, zero real startup modification, Settings UI (`V3WorkspaceSuiteView`), Command Space routes, and tests (`V3.0.2`, `V3.0.3`).
- [x] Quick Wheel (Priority #16) & Shared Mouse Gestures Engine (Priority #8) foundation: `MouseGestureEngine`, `QuickWheelService` (4/6/8/12 wedges, polar hit-test, center cancel, nested submenus + depth guard, app profiles, multi-monitor/mixed-DPI clamping, safe action/hotkey boundaries), `QuickWheelCanvasControl`, `QuickWheelOverlayWindow`, `QuickWheelStudioView`, Settings/Command Space integration, and tests (`V3.0.4`, `V3.0.5a/b`).
- [x] Full regression + V3 verification suite passed: `168 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` + Pure Headless Non-UI `10 PASS, 0 FAIL`.
- [x] Built `V3.0-DEV.1` portable build (`dist/IK4RUS-Desktop-V3.0-DEV.1-win-x64`), portable archive, and clean tracked source archive.

## Recommended Next Stage (V3.0-DEV.2)
1. **Quick Wheel & Mouse Gestures Live Input Hook Layer (Opt-in):** Wire a bounded, lazy `WH_MOUSE_LL` / explicit trigger coordinator (zero keylogging, instant unhook when disabled/Gaming/fullscreen) to drive `QuickWheelOverlayWindow` & `MouseGestureService` interactively, then execute the Quick Wheel live checklist in `LIVE_TEST_PENDING.md`.
2. **Smart Corners (#3) & Spotlight Cursor (#9):** Share the same opt-in event-driven pointer coordinator (zero duplicate hooks, strictly OFF by default).
3. **Gaming Mode (#4) & Dynamic Core 3.0 (#6) Polish:** Enhance real foreground game heuristics and smooth interruptible state transitions.
4. **Live Windows Session Validation:** Run the full `LIVE_TEST_PENDING.md` checklist on an interactive multi-monitor Windows 11 session before promoting beyond `DEV`.
