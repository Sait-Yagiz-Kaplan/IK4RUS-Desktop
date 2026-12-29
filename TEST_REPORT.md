# IK4RUS Desktop V3.0 — Automated Test Report

**Branch:** `dev/v3.0`
**Base Commit:** `d63b7e6ef9bb84b749b8b792f92e379e7d81d796` (`main`, V2.0-DEV.6)
**Prior Checkpoints:** `53afcc5` (`V3.0-DEV.1`) -> `71a7b0e` (`V3.0-DEV.2`) -> `61dde59` (`V3.0-DEV.3`)
**Target Version:** `V3.0-DEV.4` (Development Preview — NOT a stable release)

## 1. Regression History
- **V2.0-DEV.6 Baseline:** `160 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.1 Checkpoint:** `168 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.2 Checkpoint:** `173 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.3 Checkpoint:** `179 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.4 Current:** **`185 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (`0 Warnings, 0 Errors`)
  - `UNAVAILABLE (2)`: `GlobalHotkeyService` (`RegisterHotKey` blocked by sandbox Win32 error 5; parser verified), `DedicatedVRAM Accuracy` (PDH counter restricted in environment).
  - `UNVERIFIED (1)`: `WasapiLoopbackService` (endpoint opened cleanly, no active audio playing during headless run).

## 2. V3.0-DEV.4 Final Verification Runs

### Build Verification
- `dotnet build src\IK4RUS.Desktop\IK4RUS.Desktop.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tests\IK4RUS.Desktop.Tests\IK4RUS.Desktop.Tests.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tools\IK4RUS.Verify\IK4RUS.Verify.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**

### Full V2 + V3 Automated Verification Suite (`IK4RUS.Desktop.Tests.exe`)
- **Result:** **`185 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (160 baseline V2 + 8 DEV.1 + 5 DEV.2 + 6 DEV.3 + 6 new DEV.4 checks; 0 regressions)
- **Preserved V3.0-DEV.1..DEV.3 Passing Checks (19):** `V3.0.1a`..`V3.0.15`.
- **New V3.0-DEV.4 Passing Checks (6 — 100% synthetic/isolated temp/offscreen fixtures; zero real desktop capture, input hooks, private folder scans, or live OS changes):**
  20. `V3.0.16 ProtectedCaptureFailClosedAndAmbientGuardVerification` — verifies `Win32DesktopAmbientSampler.EvaluateProtectedWindowCheck` fails closed on `WDA_MONITOR`, `WDA_EXCLUDEFROMCAPTURE`, unverifiable display affinity (`ProtectedAffinityUnverifiable_FailClosed`), unverifiable bounds (`WindowBoundsUnverifiable_FailClosed`), and `EnumWindows` failure (`WindowEnumerationFailed_FailClosed`), while avoiding false positives on cloaked/minimized/off-monitor/shell windows and verifying `AmbientLightingService` buffer release.
  21. `V3.0.17 WindowPeekFocuslessDwmProtectedBlockCleanupAndOffscreenRender` — verifies strict OFF default, focusless non-activating `WindowPeekOverlayWindow` (`ShowActivated=false`, `Focusable=false`, `IsHitTestVisible=false`), explicit hover dwell gating, live permitted `DwmThumbnailSession` binding, strict DRM/protected-window refusal (0 `DwmRegisterThumbnail` calls for protected HWND), DWM unavailable honest card (zero fallback capture), keyboard cycle, negative-origin 150%-DPI clamping, cleanup on Gaming Mode / Fullscreen / target close / monitor disconnect, and Dark (`Pistachio`) & Light (`Porcelain`) offscreen `RenderTargetBitmap` renders.
  22. `V3.0.18 UniversalPreviewFormatsSafetyGuardsCancellationAndDpiRender` — verifies strengthened V2 Explorer Space guards (rename, search, `AutoSuggestBox`, caret blinking, modifiers, non-Explorer rejected; 0 hooks when disabled), bounded 3000×2000 image decode (`<=2048px`, `<=16 MiB`, zero file lock), CSV/TSV table view, read-only ZIP listing flagging `../` traversal with zero extraction, inert HTML/SVG/XXE XML source rendering, WAV/MP4 metadata with zero auto-playback (`IsMediaPlaying=false`), blocked executables/macros disabling Open Default, UNC/HTTP network block, async cancellation, high-DPI portrait clamping, cleanup on close, and Dark/Light offscreen renders.
  23. `V3.0.19 SmartFoldersSecurityPathGuardsPreviewApprovalAndRevalidation` — verifies strict OFF default, empty `AuthorizedRoots` (never scans Downloads/private folders), `SmartFolderPathGuard` blocking UNC/drive-root/traversal/rooted/reserved-names/prefix-escape/self-move/NTFS junction reparse targets, temp-download/hidden/unmatched misclassification prevention, collision protection, single-use approval token & replay rejection, and per-file TOCTOU SHA-256 + destination occupancy revalidation with honest partial commit reporting and bit-for-bit data preservation (zero deletion).
  24. `V3.0.20 SmartFoldersDurableUndoConflictsWatchingAndPersistence` — verifies restart-safe durable undo journal reload, conflict-aware undo refusing modified moved files (`RefusedFileModified`) and occupied original paths (`RefusedOriginalTargetOccupied`), honest partial undo & subsequent clean retry after resolving target occupancy, and opt-in event-driven `FileSystemWatcher` emitting bounded debounced preview plans while NEVER auto-moving files, plus zero watchers on disable/dispose.
  25. `V3.0.21 Dev4SettingsStudiosOffDefaultsLazyHubTrEnCommandSpaceAndVisuals` — verifies strict OFF defaults for Window Peek & Smart Folders, lazy `Ik4rusServiceHub` instantiation, `SettingsWindow` hosting of `WindowPeekStudio`, `UniversalPreviewStudio`, and `SmartFoldersStudio`, Settings TR/EN search, live TR/EN switching, end-to-end `SmartFoldersStudioView` Preview -> Approve & Commit -> Undo in isolated temp fixture, Command Space TR/EN routes (`> window peek`, `> pencere onizleme`, `> universal preview`, `> evrensel onizleme`, `> smart folders`, `> smart folders undo`, `> akilli klasor geri al`), and Dark/Light offscreen renders for all 3 studio views.

### Pure Headless Non-UI Suite (`IK4RUS.Desktop.Tests.exe --headless-nonui`)
- **Result:** **`10 PASS, 0 FAIL, 0 UNAVAILABLE, 8 UNVERIFIED`** (deferred live/GUI/endurance items explicitly marked `UNVERIFIED`, never claimed passing).

## 3. Items Not Verifiable Headlessly
See [LIVE_TEST_PENDING.md](LIVE_TEST_PENDING.md) for all live interactive Windows session checks required before any stability claim.
