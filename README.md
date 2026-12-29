# IK4RUS Desktop

A native, customizable Windows desktop experience built with C#, .NET 8, WPF and Windows APIs. Runs alongside Explorer instead of replacing the Windows shell.

**Version: V3.0-DEV.8 (development preview — NOT a stable release).**

## Features

- Command Space app launcher, search, quick commands, unit/currency/color/date tools and calculator
- Dynamic Core 3.0 with interruptible transitions, media controls, rich interactive notifications, quick controls and live status indicators
- Desktop Canvas, widgets, Theme Studio (16 themes), and Smart Profiles
- Control Center, audio mixer, Audio Focus and real WASAPI audio visualizer
- Clipboard Studio (DPAPI opt-in), File Shelf, and Smart Download Manager
- Lyrics Engine (opt-in LRCLIB integration)
- App Switcher, optional Standalone Dock and live DWM Picture-in-Picture
- Screen Capture Studio with annotation, permanent redaction and local OCR
- Screen Recorder and Instant Replay (opt-in) with optional audio
- V3.0 opt-in modules (all 16 implemented & synthetically verified; new V3 modules disabled by default):
  - **#1 Desktop Layout Memory:** 3 quick slots + named persisted layouts, monitor fallback, mixed-DPI & negative-origin clamping, Normal/Maximized restorable bounds, bounded Undo
  - **#2 Dynamic Wallpaper:** lightweight animated procedural wallpaper layer (time-of-day + local cached weather, strict FPS cap, auto-pause, Reduced Motion static)
  - **#3 Smart Corners:** per-monitor corner actions, dwell delay, shared-seam guard, hysteresis & fullscreen/Gaming suppression
  - **#4 Gaming Mode:** safe read-only fullscreen/allowlist detection & reversible suspension/restore across pointer hooks, visualizer, wallpaper, ambient lighting & Dynamic Core
  - **#5 Workspace Memory:** restart-safe app/geometry restore, `--workspace-restore-prompt` startup preview prompt & opt-in startup control, version-safe dry-run preview, single-use per-app consent token, user-authorized live restoration with Approve/Decline/Cancel & strict allowlist
  - **#6 Dynamic Core 3.0:** smooth interruptible transitions, rich interactive notifications, quick controls & live status pills
  - **#7 Window Peek:** focusless non-activating live DWM thumbnail preview (`Alt+Shift+K` / Dock hover) with strict DRM/protected-window blocking
  - **#8 Mouse Gestures:** shared opt-in mouse-only coordinator (`WH_MOUSE_LL`, zero keylogging), 8-direction DPI-normalized recognizer & capture pad
  - **#9 Spotlight Cursor:** DPI-normalized shake detector & non-activating click-through cursor highlight overlay
  - **#10 Desktop Spaces:** independent widget/theme/workspace/wallpaper/layout space switching & transactional rollback
  - **#11 Smart Folders:** preview-first prioritized rules, single-use approval token, TOCTOU SHA-256 & reparse/symlink/traversal guards, zero deletion & durable conflict-aware undo
  - **#12 Universal Preview:** strengthened Explorer Space guard + bounded read-only local images, PDF, CSV/TSV, ZIP listing, inert XML/HTML/SVG/code & WAV/MP4 metadata (autoplay OFF)
  - **#13 Ambient Lighting:** two-step explicit opt-in low-rate transient `32×18` palette sampling with fail-closed DRM protection & unmistakable LIVE indicators
  - **#14 Automation Studio:** local no-code typed trigger/condition/action rules, strictly allowlisted IK4RUS actions, dry-run preview, version-bound desktop impact authorization, strict JSON import validation, loop/self-event/cooldown guards & reversible undo
  - **#15 Performance Overlay:** lightweight opt-in HUD sharing the single `SystemMonitorService` stream, configurable sensors/position/scale/opacity/refresh/history/units, reversible click-through, Gaming Mode policies & honest FPS scope (zero game injection/hooks/drivers)
  - **#16 Quick Wheel:** 4/6/8/12 radial wedges around cursor, nested submenus (with full nested submenu child wedge visual editor, breadcrumb/back & depth guard), app profiles & validated safe actions
- **V3.0-DEV.8 Central Shortcut Management, Compatibility & Conflict Avoidance:**
  - Unified searchable `ShortcutManagerStudioView` (`Settings -> Shortcuts`) covering all 13 global hotkeys, 15 editable actionable module-local shortcuts (per-scope duplicate checked), customizable non-global pointer/Explorer/Dynamic Core bindings, and explicitly labeled fixed accessibility/dialog-navigation keys
  - Layout & AltGr (`Ctrl+Alt`) compatibility evaluation (`TR-Q`, `TR-F`, `EN-US`), hard-reserved Windows combo refusal, honest `AppLocalConflictsUnknown` status, disposable `RegisterHotKey` OS probe, and non-mutating safe alternative suggestions
  - Event-driven runtime hotkey release/restore (`Win32ForegroundWindowChangeSource` `EVENT_SYSTEM_FOREGROUND`, zero polling, zero global keyboard hook), opt-in per-app rules with independent enable/disable, pointer suppression, and Smart Profile binding, opt-in Gaming Mode hotkey release/restore, transactional rollback, and strict DI Dry-Run JSON import/export (see [SHORTCUT_CONFLICT_REPORT.md](SHORTCUT_CONFLICT_REPORT.md))

## Build & Runtime

Windows 11 x64 and the **.NET 8 Desktop Runtime (win-x64)** are required to run the framework-dependent portable build; the **.NET 8 SDK with Windows Desktop components** is required to build from source.

```powershell
dotnet build IK4RUS.Desktop.sln -c Release
dotnet run --project src/IK4RUS.Desktop/IK4RUS.Desktop.csproj -c Release
```

To run the automated suite:

```powershell
dotnet run --project tests/IK4RUS.Desktop.Tests/IK4RUS.Desktop.Tests.csproj -c Release
```

## Controls, Default Hotkeys & How-To

- **Command Space:** `Alt+Space` (searchable quick commands: `> quick wheel`, `> smart corners`, `> spotlight`, `> spaces`, `> space rollback`, `> layout undo`, `> workspace memory`, `> gaming`, `> dynamic wallpaper`, `> ambient lighting`, `> ambient stop`, `> window peek`, `> universal preview`, `> smart folders`, `> smart folders undo`, `> automation studio`, `> automation undo`, `> performance overlay`, `> overlay interactive`)
- **Control Center:** `Ctrl+Alt+Space` · **App Switcher:** `Alt+Shift+Q` · **Window Peek:** `Alt+Shift+K` (opt-in) · **File Shelf:** `Alt+Shift+S` · **Clipboard:** `Alt+V` (opt-in) · **Workspaces:** `Alt+Shift+W` · **Desktop Canvas Edit:** `Alt+Shift+E` · **Universal PiP:** `Alt+Shift+P` · **Screen Capture:** `Alt+Shift+X` · **Instant Replay Save:** `Alt+Shift+F10` (opt-in) · **Notification Hub:** `Alt+Shift+N` · **Universal Preview:** `Space` in File Explorer windows (non-text contexts only)
- **Opt-In V3 Modules:** Open Settings via Tray / Dynamic Core / Command Space to enable individual modules (`Shortcuts` tab for Quick Wheel / Mouse Gestures / Smart Corners / Spotlight Cursor; `Workspaces` tab for Layout Memory / Desktop Spaces / Workspace Memory / Window Peek; `Appearance` tab for Dynamic Wallpaper / Ambient Lighting; `Shelf` tab for Smart Folders; `Quick Preview` tab for Universal Preview; `Performance` tab for Gaming Mode / Performance Overlay; `Advanced` tab for Automation Studio).

## Development status & honest restrictions

The `V3.0-DEV.8` development preview preserves the `V3.0-DEV.7` baseline (`194 PASS`) and reaches **`204 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (plus Pure Headless Non-UI **`10 PASS, 0 FAIL, 0 UNAVAILABLE, 8 UNVERIFIED`**) across all 16 V3.0 modules plus central shortcut management using controlled synthetic/isolated/offscreen fixtures (see `TEST_REPORT.md`, `SHORTCUT_CONFLICT_REPORT.md`, `V3_SCOPE_MATRIX.md`, `LIVE_TEST_PENDING.md`, and `PUBLISH_READINESS_AUDIT.md`). Controlled fixtures are **not** proof of live desktop behavior.

Known honest limitations & platform boundaries in `V3.0-DEV.8`:
- **All 16 V3.0 modules + V3.0-DEV.8 live hotkey/AltGr/mouse checks remain `LIVE_TEST_PENDING`** until verified in an interactive Windows 11 desktop session.
- **Third-Party App-Local Shortcuts:** Win32 `RegisterHotKey` can only probe the OS global hotkey table; app-local shortcuts inside VS Code, browsers, IDEs, games, or external `WH_KEYBOARD_LL` hooks cannot be enumerated via Windows API and are always surfaced honestly as **App-Local Unknown**.
- **Performance Overlay (#15) Game FPS:** Displays `Unavailable (N/A)` by default because IK4RUS performs zero game injection, hooks, drivers, or admin elevation; WPF UI ticks are never presented as game FPS.
- **Universal Preview (#12) Direct Desktop:** Triggers only inside Windows File Explorer windows (`CabinetWClass`/`ExploreWClass`), not directly on desktop shell icons (`Progman`/`WorkerW`).
- **Ambient Lighting (#13) Hardware DRM:** Fails closed on WDA-protected and unverifiable windows, but Windows GDI/DWM cannot universally detect hardware/HDCP-only video overlays without WDA flags — stop Ambient Lighting manually during hardware-DRM playback.
- **Dynamic Wallpaper (#2) Desktop Layer:** Non-destructive desktop-layer placement (`DesktopLayerHost`) behind desktop icons requires live Explorer session validation.

Do not treat this development preview as a stable release.

## Privacy

Local-first settings and storage. Clipboard history, online lyrics, Ambient Lighting, Smart Folders, Automation Studio, Performance Overlay, pointer hooks, and recording/replay are strictly opt-in (OFF by default). Screen and microphone recording require user initiation. No bundled user settings, clipboard history, credentials, recordings, private logs or local backups are included here.

Third-party attributions: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). See [OSS_PROVENANCE.md](OSS_PROVENANCE.md) for implementation provenance. The project's own source has no public license grant specified; third-party fonts retain their own licenses.
