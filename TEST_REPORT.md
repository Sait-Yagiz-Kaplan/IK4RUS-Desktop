# IK4RUS Desktop V3.0 — Automated Test Report

**Branch:** `dev/v3.0`
**Base Commit:** `d63b7e6ef9bb84b749b8b792f92e379e7d81d796` (`main`, V2.0-DEV.6)
**Prior Checkpoints:** `53afcc5` (`V3.0-DEV.1`) -> `71a7b0e` (`V3.0-DEV.2`) -> `61dde59` (`V3.0-DEV.3`) -> `058a584` (`V3.0-DEV.4`) -> `83bfc2a` (`V3.0-DEV.5`) -> `2e8b4d4` (`V3.0-DEV.6`)
**Target Version:** `V3.0-DEV.7` (Development Preview — NOT a stable release)

## 1. Regression History
- **V2.0-DEV.6 Baseline:** `160 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.1 Checkpoint:** `168 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.2 Checkpoint:** `173 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.3 Checkpoint:** `179 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.4 Checkpoint:** `185 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.5 Checkpoint:** `191 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.6 Checkpoint:** `192 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED` (`0 Warnings, 0 Errors`)
- **V3.0-DEV.7 Current:** **`194 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (`0 Warnings, 0 Errors`)
  - `UNAVAILABLE (2)`: `GlobalHotkeyService` (`RegisterHotKey` blocked by sandbox Win32 error 5; parser verified), `DedicatedVRAM Accuracy` (PDH counter restricted in environment).
  - `UNVERIFIED (1)`: `WasapiLoopbackService` (endpoint opened cleanly, no active audio playing during headless run).

## 2. V3.0-DEV.7 Verification Runs

### Build Verification (Release, deterministic sanitized `PathMap`)
- `dotnet build src\IK4RUS.Desktop\IK4RUS.Desktop.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tests\IK4RUS.Desktop.Tests\IK4RUS.Desktop.Tests.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**
- `dotnet build tools\IK4RUS.Verify\IK4RUS.Verify.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 /nr:false` -> **`0 Warnings, 0 Errors`**

### Full V2 + V3 Automated Verification Suite (`IK4RUS.Desktop.Tests.exe`)
- **Result:** **`194 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`** (160 baseline V2 + 8 DEV.1 + 5 DEV.2 + 6 DEV.3 + 6 DEV.4 + 6 DEV.5 + 1 DEV.6 + 2 DEV.7 checks; 0 regressions)
- **Preserved V3.0-DEV.1..DEV.6 Passing Checks (32):** `V3.0.1a`..`V3.0.28` (including Dark `Pistachio` and Light `Porcelain` controlled offscreen WPF `RenderTargetBitmap` verification across Quick Wheel, Spotlight Cursor, Dynamic Core 3.0, Dynamic Wallpaper, Window Peek, Universal Preview, Smart Folders, Automation Studio, and Performance Overlay).
- **New V3.0-DEV.7 Targeted Functional Gap Checks (2 — 100% synthetic/injected fixtures ONLY):**
  33. `V3.0.29 QuickWheelNestedSubmenuEditorPersistenceRoutingAndRender` — verifies default Media submenu preservation, nested submenu entry/creation/editing/deletion across depths 1..3, strict `MaxSubmenuDepth = 3` guard, per-level `4/6/8/12` validation (rejecting 5/7), child label/icon/action editing, Back & Breadcrumb navigation, profile context reset, reference/ID cycle & unsafe nested action rejection, persistence reload, `SharedPointerCoordinator` mock click/release/right-click-back routing (zero OS hook), TR/EN, accessibility, and Dark/Light controlled render.
  34. `V3.0.30 WorkspaceMemoryStartupPromptAuthorizedRestoreAndSingleInstance` — verifies `--workspace-restore-prompt` runtime argument parsing & preview-only startup routing (zero auto-launch), `SingleInstanceGuard` isolation, `Win32WorkspaceStartupAdapter.ValidateStartupExecutablePath` unsafe target rejection, explicit opt-in startup control via injected fake adapter (zero OS registry touch), restart-safe persistence reload (zero HWNDs/PIDs), user Decline handling, version-safe stale preview rejection (`SnapshotVersionMismatch`), per-app selection + single-use consent token binding + Approve & Restore with bounded retry, existing window matching, zero unrelated window touch, TR/EN partial/cancelled status, mid-retry cancellation, and Dark/Light controlled render.

### Pure Headless Non-UI Suite (`IK4RUS.Desktop.Tests.exe --headless-nonui`) & Reused DEV.6 Isolated RAM/CPU Baseline
- **Result:** **`10 PASS, 0 FAIL, 0 UNAVAILABLE, 8 UNVERIFIED`** (deferred live/GUI/endurance items explicitly marked `UNVERIFIED`, never claimed passing).
- **Controlled Headless Workload Timings (DEV.7 Release run — zero foreground windows, zero working-set trimming, zero forced GC):**
  - `P16.1` 1,000 Search Queries: **`P50 = 0.243 ms` | `P95 = 0.379 ms` | `P99 = 0.587 ms` | `Max = 3.349 ms`** (target `P95 < 10.0 ms`).
  - `P16.2` Adaptive Scheduler Wakeups: `SlowWidgetDelay = 5000 ms`, `AllHiddenDelay = -1` (0 wakeups/s), `Gaming/ScreenOff = Paused`.
  - `P16.3` 3,600 Audio Spectrum Frames (60s @ 60 FPS × 3 consumers): **`Total = 363.70 ms` (`0.1010 ms/frame`) | `Alloc = 640 B/frame`**.
  - `P17.1` Headless Stress (Core 2000 + Theme/Profile/Widget 500 + Layout/Shelf/Clip/Mon 100 + WS 50 + Media 200): **`Elapsed = 7,324.8 ms`**.
- **Isolated-Process Headless RAM/CPU Measurement (carried forward from DEV.6; no background hot-path changes in DEV.7):**
  - **Workload:** Single isolated `IK4RUS.Desktop.Tests.exe --headless-nonui` console process executing all 10 non-UI headless checks (including P16.1 1,000 searches, P16.3 3,600 FFT frames, and P17.1 stress loop), sampled externally at 100 ms intervals (`79 samples`, `8,704.8 ms` wall time, 12 logical CPUs; zero forced GC, zero working-set trimming).
  - **Measured:** `TotalProcessorTime = 6,109.4 ms` (`70.2%` of 1 core / `5.85%` total CPU under active headless stress) | `Working Set: Avg 81.0 MiB, Peak 97.3 MiB` | `Private Bytes: Avg 30.1 MiB, Peak 36.5 MiB`.
  - **Scope Boundary:** Measures headless non-UI stress-test process overhead ONLY — does **not** represent live desktop idle RAM/CPU, live WPF/DWM GPU frame pacing, or game FPS.

## 3. Items Not Verifiable Headlessly
See [LIVE_TEST_PENDING.md](LIVE_TEST_PENDING.md) for all live interactive Windows session checks (16/16 V3 modules + baseline live OS hardware/hotkey/audio checks) required before any stability claim.
