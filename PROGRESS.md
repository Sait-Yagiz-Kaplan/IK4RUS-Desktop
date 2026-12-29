# IK4RUS Desktop V3.0 — Progress Log

## Baseline & Backup Proof
- Clean `main` verified untouched at `d63b7e6ef9bb84b749b8b792f92e379e7d81d796` (V2.0-DEV.6).
- Supplemental branch `origin/dev/v3-session-layouts` inspected at `ea1bb809d8b40540c4db681f5bce1c6d219f97f1`.
- Active development branch: `dev/v3.0`.
- Baseline regression verified: `160 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`).

## Forensic Review of `origin/dev/v3-session-layouts` (`ea1bb80`) — V3.0-DEV.1
Concrete defects found and resolved during integration into `DesktopLayoutMemoryService`:
1. `LayoutMemory.Plan` called `current.ToDictionary(e => e.Id)` (crash risk on duplicate live handles) and lacked persisted cross-session 1-to-1 matching -> replaced with safe deduplication + two-pass exact-live / deterministic cross-instance 1-to-1 matcher with strict reused-handle rejection and zero touching of unrelated windows.
2. Disconnected or renumbered monitors silently dropped windows -> added `ResolveTargetMonitor` fallback chain (`DeviceName -> MonitorIndex -> Primary`) with honest `UsedMonitorFallback` / `FallbackMonitorCount` reporting.
3. Zero DPI or work-area-normalized coordinate awareness -> added `SourceDpiX/Y`, `SourceWorkArea`, and relative ratios (`RelativeX/Y/Width/Height`) with mixed-DPI scaling and work-area clamping (including negative-origin portrait and smaller displays).
4. Maximized windows were skipped on both Save and Restore and normal restorable bounds were lost -> added `Normal` + `Maximized` capture/restore with `WINDOWPLACEMENT.rcNormalPosition` screen-coordinate conversion and clean un-maximize / place-then-maximize sequencing.
5. `SWP_ASYNCWINDOWPOS` masked UIPI/rejected moves and raw Win32 P/Invokes were embedded in UI code -> extracted `IWindowLayoutBackend` + `Win32WindowLayoutBackend` using synchronous `SetWindowPos` return checking and honest failure reporting.
6. Ephemeral single-window memory only with no opt-in switch, service hub lifecycle, or persistence -> moved into lazy/shared `DesktopLayoutMemoryService : IIk4rusService`, bounded 10-step undo stack with partial-failure retention, 3 quick slots + named persisted layouts (never writing HWNDs/PIDs to disk), and strict opt-in OFF default (`EnableDesktopLayoutMemory`).

## Forensic Code Review Fixes — V3.0-DEV.2
Concrete defects identified and fixed in DEV.1 code and DEV.2 integration:
1. **`QuickWheelService` Lock Re-Entrancy Risk:** `SaveProfile` and `ReleaseAndInvoke` invoked `ConfigChanged` / `SessionStateChanged` events *inside* `lock (_gate)` -> moved all event invocations strictly outside `_gate` to eliminate subscriber callback deadlock hazards.
2. **`QuickWheelOverlayWindow` Mixed-DPI & Stale Fade-Out Bugs:** Replaced DIP-only `Left`/`Top` positioning with physical-pixel `NativeMethods.MoveWindowPhysicalPixels` centering (accurate on negative-origin & 125%/150% DPI monitors) and added generation-guarded interruptible `HandoffBehavior.SnapshotAndReplace` scale+opacity animations so rapid close-then-reopen never gets hidden by a stale fade callback.
3. **`QuickWheelCanvasControl` Ignored Icon/Label/Blur/Accent Settings:** Wired `ShowIcons`, `ShowLabels`, `EnableBlur`, `wedge.IconKey` glyphs, and `wedge.AccentHexOverride` directly into radial wedge rendering.
4. **`MouseGestureService` Missing Action Safety Boundary:** Wired `MouseGestureService.AddOrUpdateBinding` through `QuickWheelActionSafetyValidator` so unsafe shell/URL/system-hotkey targets cannot be saved as mouse gestures either, and prevented redundant disk writes on no-op `Start()`/`Stop()`.
5. **`SharedPointerCoordinator` Orphaned Right-Button-Up on Submenu Back:** Tracked `_swallowedBackButton` so consuming `Right`/`XButton1` `ButtonDown` for submenu `NavigateBack()` also consumes its matching `ButtonUp`, preventing stray Windows context menus.
6. **Namespace Collision Prevention:** Placed Spotlight Cursor types in `IK4RUS.Desktop.Core.Spotlight` / `IK4RUS.Desktop.Shell.Spotlight` so `System.Windows.Input.Cursor` is never shadowed anywhere in WPF.

## V3.0-DEV.1 Completed Milestones (Preserved)
- [x] Baseline build, regression check (`160 PASS`), backup proof, and V3 scope/verification tracking docs.
- [x] Desktop Layout Memory overhaul, bug fixes, backend abstraction, App Switcher + Settings + Command Space integration, and full synthetic test coverage (`V3.0.1a/b/c`).
- [x] Desktop Spaces (`DesktopSpacesService`) & Workspace Memory (`WorkspaceMemoryService`) foundation (`V3.0.2`, `V3.0.3`).
- [x] Quick Wheel & Shared Mouse Gestures foundation (`V3.0.4`, `V3.0.5a/b`).
- [x] Built `V3.0-DEV.1` portable build & archives (`168 PASS`).

## V3.0-DEV.2 Completed Milestones
- [x] **Shared Pointer Coordinator (`SharedPointerCoordinator` + `Win32MouseHookSource`):** Single opt-in mouse-only `WH_MOUSE_LL` coordinator (zero keylogging, zero hook & zero timer when disabled, conditional active-only timer, fullscreen/Gaming/excluded suppression, hard non-swallowing guard for unrelated Move/Left/Wheel inputs).
- [x] **Validated Injected Action Execution Pipeline (`ValidatedPointerActionExecutor` + `Win32SafeAppAndUrlAdapter` + `Win32SafeHotkeySender`):** Unified safe action boundary for Quick Wheel, Mouse Gestures, and Smart Corners with injectable adapters (zero real app launches or input injection during dev/tests).
- [x] **Quick Wheel (#16) & Mouse Gestures (#8) Completion:** Fixed DEV.1 lock/DPI/animation/icon/validation defects; upgraded `QuickWheelStudioView` with app-profile CRUD, icon/label/blur/accent/hold/animation controls, interactive Mouse Gesture capture pad & binding editor, and full App/Command Space wiring.
- [x] **Smart Corners (#3):** Per-monitor corner actions (+ global fallback), dwell timing, cooldown/debounce, re-entry hysteresis arming, multi-monitor shared-seam guard, button-held drag yield, Settings UI, Command Space routes & JSON persistence (default OFF).
- [x] **Spotlight Cursor (#9):** DPI-normalized `CursorShakeDetector` with 6 anti-false-trigger guards, click-through non-activating `SpotlightCursorOverlayWindow` (`WS_EX_TRANSPARENT|WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE`) with `Ring`/`Halo`/`SpotlightDim` styles, Settings UI, Command Space routes & JSON persistence (default OFF).
- [x] Full regression + V3 verification suite passed: **`173 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** + Pure Headless Non-UI **`10 PASS, 0 FAIL`** (`0 Warnings, 0 Errors`).
- [x] Built `V3.0-DEV.2` portable build, portable archive, clean tracked source archive, and SHA256 manifest while preserving all `V3.0-DEV.1` archives untouched.

## Recommended Next Stage (V3.0-DEV.3)
1. **Gaming Mode (#4) & Dynamic Core 3.0 (#6) Deepening:** Enhanced real foreground game heuristics, automatic resource suspension/restore, and interruptible Dynamic Core state transition polish.
2. **Window Peek (#7) & Performance Overlay (#15):** Focusless DWM-permitted window peek trigger and honest hardware Performance HUD overlay (real sensors only).
3. **Smart Folders (#11) & Automation Studio (#14):** Safe opt-in preview+undo file categorization (zero deletes, traversal/symlink guards) and local allowlisted no-code automation studio with loop/cooldown guards.
4. **Live Windows Session Validation:** Execute the full `LIVE_TEST_PENDING.md` checklist on an interactive multi-monitor Windows 11 session before promoting beyond `DEV`.
