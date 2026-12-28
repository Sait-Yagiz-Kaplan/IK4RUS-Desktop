# IK4RUS Desktop

A native, customizable Windows desktop experience built with C#, .NET 8, WPF and Windows APIs. Runs alongside Explorer instead of replacing the Windows shell.

**Version: V3.0-DEV.1 (development preview, not a stable release).**

## Features

- Command Space app launcher, search, quick commands and calculator
- Dynamic Core with media controls, context-aware status and notifications
- Desktop Canvas, widgets, Theme Studio, and Smart Profiles
- Control Center, audio mixer, Audio Focus and real audio visualizer
- Clipboard Studio, File Shelf, and Smart Download Manager
- Lyrics Engine (optional LRCLIB integration)
- App Switcher, customizable Dock and live window Picture-in-Picture
- Screen Capture Studio with annotation, redaction and local OCR
- Screen Recorder and Instant Replay with optional audio
- V3.0 opt-in modules (disabled by default):
  - Desktop Layout Memory (3 quick slots + named persisted layouts, monitor fallback, mixed-DPI clamping, Normal/Maximized restorable bounds, bounded Undo)
  - Desktop Spaces (independent widget/theme/window space coordination & switchback undo)
  - Workspace Memory foundation (restart-safe snapshot capture, strict shell/script allowlist, explicit user restore confirmation, zero automatic startup mutation)
  - Quick Wheel (4/6/8/12 radial wedges, center cancel, nested submenus, app profiles, visual editor & preview) & Shared Mouse Gestures engine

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

The V3.0-DEV.1 development preview preserves the V2.0-DEV.6 baseline (160 PASS) and adds automated synthetic/headless verification for Desktop Layout Memory, Desktop Spaces, Workspace Memory, Shared Mouse Gestures, and Quick Wheel (see `TEST_REPORT.md`, `V3_SCOPE_MATRIX.md`, and `LIVE_TEST_PENDING.md`). Controlled fixtures are not proof of live desktop behavior. Normal-session hotkeys, live mouse/cursor gestures, multi-monitor window placement, startup opt-in registration, real media/device integration, notification permission, protected screen capture, actual microphone/system audio, and hardware video encoding require live validation. Do not treat this preview as a stable release.

## Privacy

Local-first settings and storage. Clipboard history, online lyrics and recording/replay are opt-in. Screen and microphone recording require user initiation. No bundled user settings, clipboard history, credentials, recordings, private logs or local backups are included here.

Third-party attributions: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). See [OSS_PROVENANCE.md](OSS_PROVENANCE.md) for implementation provenance. The project's own source has no public license grant specified; third-party fonts retain their own licenses.
