# IK4RUS Desktop

A native, customizable Windows desktop experience built with C#, .NET 8, WPF and Windows APIs. Runs alongside Explorer instead of replacing the Windows shell.

**Version: V3.0-DEV.5 (development preview — NOT a stable release).**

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
  - **#5 Workspace Memory:** restart-safe app/geometry restore, dry-run preview, single-use per-app consent token & strict allowlist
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
  - **#16 Quick Wheel:** 4/6/8/12 radial wedges around cursor, nested submenus, app profiles, validated safe actions & visual Studio editor

## Build

Windows 11 x64 and the .NET 8 SDK with Windows Desktop components are required.

```powershell
dotnet build IK4RUS.Desktop.sln -c Release
dotnet run --project src/IK4RUS.Desktop/IK4RUS.Desktop.csproj -c Release
```

To run the automated suite:

```powershell
dotnet run --project tests/IK4RUS.Desktop.Tests/IK4RUS.Desktop.Tests.csproj -c Release
```

## Development status

The `V3.0-DEV.5` development preview preserves the `V2.0-DEV.6` baseline (`160 PASS`) and reaches **`191 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (plus Pure Headless Non-UI **`10 PASS, 0 FAIL, 8 UNVERIFIED`**) across all 16 V3.0 modules using controlled synthetic/isolated/offscreen fixtures (see `TEST_REPORT.md`, `V3_SCOPE_MATRIX.md`, and `LIVE_TEST_PENDING.md`). Controlled fixtures are **not** proof of live desktop behavior. Normal-session hotkeys, live mouse/cursor hooks, multi-monitor window placement, startup opt-in registration, real hardware VRAM/FPS/media/device integration, notification permission, protected screen capture, actual microphone/system audio, and hardware video encoding require live interactive Windows validation. Do not treat this preview as a stable release.

## Privacy

Local-first settings and storage. Clipboard history, online lyrics, Ambient Lighting, Smart Folders, Automation Studio, Performance Overlay, pointer hooks, and recording/replay are strictly opt-in (OFF by default). Screen and microphone recording require user initiation. No bundled user settings, clipboard history, credentials, recordings, private logs or local backups are included here.

Third-party attributions: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). See [OSS_PROVENANCE.md](OSS_PROVENANCE.md) for implementation provenance. The project's own source has no public license grant specified; third-party fonts retain their own licenses.
