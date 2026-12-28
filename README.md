# IK4RUS Desktop

A native, customizable Windows desktop experience built with C#, .NET 8, WPF and Windows APIs. Runs alongside Explorer instead of replacing the Windows shell.

**Version: V2.0-DEV.6 (development preview, not a stable release).**

## V3 experiment — session layouts

Open App Switcher → Layouts (Düzenler). Save up to three sets of window positions and sizes across all monitors, including windows outside the current search. Slots live in this switcher instance only. Use Restore to request moves, then Undo to return the last batch. Existing slots can be overwritten. No new global shortcuts or background polling.

Only matching normal windows participate. Minimized, maximized, protected, missing and IK4RUS windows are skipped. No app is relaunched. Targets are clamped to the current work area by display device name. Windows can renumber devices after reconnects. Apps may reject or adjust asynchronous moves, particularly with different DPI or elevated permissions. The count reports accepted requests.

Run `dotnet run --project tests/LayoutMemoryChecks` for planner checks. On Windows, save two normal windows on separate monitors, swap them, restore and undo. Repeat with one window minimized and one screen disconnected. Verify focus, taskbar clearance and behavior at mixed DPI. This branch retains the V2 base version until release validation.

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

The DEV.6 build recorded 160 passing automated checks, zero failures, two unavailable checks and one unverified check. Controlled fixtures are not proof of live desktop behavior. Normal-session hotkeys, real media and device integration, notification permission, protected screen capture, actual microphone/system audio and hardware video encoding require live validation. Per-application recording audio is not implemented. Do not treat this preview as a stable release.

## Privacy

Local-first settings and storage. Clipboard history, online lyrics and recording/replay are opt-in. Screen and microphone recording require user initiation. No bundled user settings, clipboard history, credentials, recordings, private logs or local backups are included here.

Third-party attributions: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). See [OSS_PROVENANCE.md](OSS_PROVENANCE.md) for implementation provenance. The project's own source has no public license grant specified; third-party fonts retain their own licenses.
