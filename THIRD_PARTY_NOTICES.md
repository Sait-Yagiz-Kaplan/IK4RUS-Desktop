# Third-Party Notices & Attributions — IK4RUS Desktop V3.0-DEV.5

IK4RUS Desktop V3.0-DEV.5 is built natively on **.NET 8 / WPF / Windows 11 APIs** with **zero bundled third-party binaries**, **zero kernel drivers**, **zero DLL injection**, **zero game hooks**, and **zero Electron/browser runtimes**. No additional third-party packages or binaries were introduced in V3.0-DEV.1 through V3.0-DEV.5.

Full per-stage open-source license verification and honest provenance records are maintained in [`OSS_PROVENANCE.md`](OSS_PROVENANCE.md).

---

## 1. Bundled Open-Source Typefaces

### Inter
- **Files**: `Assets\Fonts\Inter-Regular.ttf`, `Inter-Medium.ttf`, `Inter-SemiBold.ttf`, `Inter-Bold.ttf`
- **License**: SIL Open Font License 1.1 (`Assets\Fonts\Inter-OFL.txt`, `Assets\Fonts\Inter-LICENSE.txt`)
- **Author**: Rasmus Andersson

### JetBrains Mono
- **Files**: `Assets\Fonts\JetBrainsMono-Regular.ttf`, `JetBrainsMono-Medium.ttf`
- **License**: SIL Open Font License 1.1 (`Assets\Fonts\JetBrainsMono-OFL.txt`)
- **Author**: JetBrains s.r.o.

---

## 2. Runtime & Platform Components
- **.NET 8 Runtime & WPF** — Microsoft Corporation (MIT License).
- **Windows 11 Native APIs** (`dwmapi.dll` incl. `DwmRegisterThumbnail`/`DwmUnregisterThumbnail`/`DwmUpdateThumbnailProperties`/`DwmQueryThumbnailSourceSize`, `dxva2.dll` incl. `GetMonitorCapabilities`/`GetMonitorBrightness`, `shell32.dll` `SHGetKnownFolderPath`, `kernel32.dll` `GetCurrentPackageFullName`, `mfplat.dll` & `mfreadwrite.dll` Media Foundation `IMFSinkWriter` H.264 + AAC Encoder MFT, `combase.dll` WinRT activation for GSMTC, `Windows.Media.Ocr.OcrEngine` & opt-in `UserNotificationListener`, `ole32.dll` WIC, `crypt32.dll` DPAPI, `powrprof.dll`, `pdh.dll`, `dxgi.dll`, Win32 `SetWinEventHook` / `GetWindowDisplayAffinity` / `WS_EX_TRANSPARENT` / `AddClipboardFormatListener` / `DataFormats.FileDrop` / `Preferred DropEffect`, WASAPI Core Audio COM loopback & opt-in microphone capture, `IAudioMeterInformation`, `Windows.Data.Pdf`) — Microsoft Corporation.

---

## 3. Architectural References & Honest License Compliance
- **No verbatim upstream third-party source code was copied or linked in Stages 1–5 (`V2.0-DEV.1`–`DEV.6`)**: All V2.0 modules (`Core/Lyrics/*`, `Core/Downloads/*`, `Core/Clipboard/*`, `Core/Shelf/*`, `Core/Audio/AudioFocusService.cs`, `Core/SystemInfo/SystemQuickControlsService.cs`, `Core/Notifications/*`, `Core/Windows/*`, `Core/Dock/*`, `Core/Pip/*`, `Core/Capture/*`, `Core/Recorder/*`, and Shell UI windows) are 100% original native C#/WPF/Win32/DWM/WinRT/Media Foundation implementations.
- **Evaluated Permissive References** (architectural & license review via authorized web search only; raw source blobs not fetched in offline sandbox):
  - **cairoshell/ManagedShell** (`https://github.com/cairoshell/ManagedShell`, **Apache-2.0 License**)
  - **Microsoft PowerToys** (`https://github.com/microsoft/PowerToys`, **MIT License**, `Copyright (c) Microsoft Corporation`, incl. Advanced Paste & Crop And Lock `ThumbnailCropAndLockWindow.cpp`)
  - **LyricsOnTheGo** (`https://github.com/The-MuffinDev/LyricsOnTheGo`, **MIT License**)
  - **Edge-Drop** (`https://github.com/Deepender25/Edge-Drop`, **Apache-2.0 License**, Electron/React/TS stack excluded)
  - **EarTrumpet** (`https://github.com/File-New-Project/EarTrumpet`, **MIT License**), **Twinkle Tray** (`https://github.com/xanderfrangos/twinkle-tray`, **MIT License**, Electron excluded), **ModernFlyouts** (`https://github.com/ModernFlyouts-Community/ModernFlyouts`, **MIT License**), **NAudio** (`https://github.com/naudio/NAudio`, **MIT License**)
  - **ScreenRecorderLib** (`https://github.com/sskodje/ScreenRecorderLib`, **MIT License**), **InstantReplay** (`https://github.com/ghostneverdies/InstantReplay`, **MIT License**), **Windows.UI.Composition-Win32-Samples** (`https://github.com/microsoft/Windows.UI.Composition-Win32-Samples`, **MIT License**), **ScreenToGif** (`https://github.com/NickeManarin/ScreenToGif`, **Ms-PL License**)
  - **Prior V1.5 MIT references** (documented in `OPEN_SOURCE_RESEARCH.md`): Flow Launcher, EverythingToolbar, WPF UI, FancyWM, YASB, Files Community, Fluent UI System Icons.
- **Zero code or binaries copied** from GPL-2.0 (`Rainmeter`, `ExplorerPatcher`), GPL-3.0 (`CopyQ`, `FluentFlyout`, `Lively Wallpaper`, `GlazeWM`, `AltSnap`, `ShareX`), AGPL-3.0 (`Seelen UI`), MPL-2.0 (`LibreHardwareMonitor`), or PolyForm-derived (`Komorebi`) repositories.

---

## 4. Optional External Data Sources (Strictly Opt-In, Disabled by Default)
IK4RUS Desktop performs **zero** unsolicited network requests by default. When explicitly enabled by the user:
- **LRCLIB (`https://lrclib.net`, docs `https://lrclib.net/docs`)**: Opt-in no-key synchronized/plain lyrics metadata lookup (`EnableLrclibOnlineLookup = false` by default). No copyrighted lyrics are bundled with IK4RUS Desktop, and zero live playback metadata is transmitted unless explicitly enabled by the user.
- **Open-Meteo (`https://open-meteo.com/`)**: Opt-in weather forecast data (`Weather data by Open-Meteo.com` attribution displayed in Weather widget).
- **Frankfurter / European Central Bank (`https://www.frankfurter.app/`)**: Opt-in live currency conversion reference rates.
