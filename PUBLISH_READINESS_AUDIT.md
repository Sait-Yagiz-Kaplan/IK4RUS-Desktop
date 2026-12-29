# IK4RUS Desktop V3.0-DEV.7 — Publish-Readiness & Security Audit Report

**Branch Audited:** `dev/v3.0` (`d63b7e6ef9bb84b749b8b792f92e379e7d81d796..HEAD` + `V3.0-DEV.7` delta)
**Package Milestone:** `V3.0-DEV.7` (Development Preview — **NOT** a stable release)
**Audit Date:** 2026-12-29

---

## 1. Per-Commit History & Metadata Scan (`d63b7e6ef..2e8b4d4` + `V3.0-DEV.7` Delta)

No commits were rewritten or altered during this audit. All 6 commits reachable on `dev/v3.0` beyond public `main` (`d63b7e6ef9bb84b749b8b792f92e379e7d81d796`) plus the `V3.0-DEV.7` working-tree delta were scanned for commit metadata (author/committer name/email, subject), tracked paths, and changed text content:

| Commit | Milestone | Tree Files | Changed Files (Text/Bin) | Author/Committer Email | Real PII / Secret / Path Violations | Notes |
|---|---|---|---|---|---|---|
| `53afcc5` | `V3.0-DEV.1` | 228 | 28 (28 / 0) | GitHub noreply (`CLEAN`) | **0 real violations** | Synthetic test fixture hits only (`Example` path & fake token strings in `tests/IK4RUS.Desktop.Tests/Program.cs`) |
| `71a7b0e` | `V3.0-DEV.2` | 233 | 24 (24 / 0) | GitHub noreply (`CLEAN`) | **0 real violations** | Same synthetic test fixture hits only |
| `61dde59` | `V3.0-DEV.3` | 239 | 34 (34 / 0) | GitHub noreply (`CLEAN`) | **0 real violations** | Same synthetic test fixtures + Windows Public Documents synthetic path fixture in `V3Tests.cs` |
| `058a584` | `V3.0-DEV.4` | 245 | 30 (30 / 0) | GitHub noreply (`CLEAN`) | **0 real violations** | Same synthetic test fixtures only |
| `83bfc2a` | `V3.0-DEV.5` | 250 | 25 (25 / 0) | GitHub noreply (`CLEAN`) | **0 real violations** | Same synthetic test fixtures only |
| `2e8b4d4` | `V3.0-DEV.6` | 251 | 15 (15 / 0) | GitHub noreply (`CLEAN`) | **0 real violations** | Same synthetic test fixtures only |
| `DEV.7 delta` | `V3.0-DEV.7` | 251 | 19 (19 / 0) | Pending commit / clean tree | **0 real violations** | Synthetic fixtures only (`C:\Users\Public\Documents`, `https://example.org/docs`, `C:\Apps\...`) |

### Full Working-Tree Scan (All Intended Final Tracked Files)
- **Real personal local user-profile paths:** `0`
- **Personal emails or real non-project personal names:** `0`
- **Real secrets, API keys, credentials, or private keys:** `0` (all pattern matches verified as explicitly synthetic test strings in `CaptureRunner.cs` and `tests/IK4RUS.Desktop.Tests/Program.cs`, plus generic doc comment in `KnownFolderResolver.cs`)
- **Unrelated project names, private screenshots, recordings, chat logs, clipboard dumps, user settings, `.log`, `.bak`, `.tmp`, `.pdb`:** `0`
- **Historic pre-existing V1/V2 informational note (already on public `main` `d63b7e6ef`, not introduced on `dev/v3.0`):** Generic hardware/monitor brand strings (e.g., `AMD RX 6600 AMF`, `Dell`/`ViewSonic`/`Samsung`) appear in legacy V1/V2 UI strings/search keywords — non-PII hardware descriptors.

---

## 2. Dependency, License & Provenance Audit
- **NuGet Package Dependencies:** `0` (`NuGet.Config` clears package sources; all `.csproj` files contain zero `<PackageReference>` entries).
- **Bundled Third-Party Assets:** `Inter` and `JetBrains Mono` fonts only, with SIL Open Font License 1.1 notices (`Inter-OFL.txt`, `Inter-LICENSE.txt`, `JetBrainsMono-OFL.txt`).
- **Source Provenance (`THIRD_PARTY_NOTICES.md`, `OSS_PROVENANCE.md`):** 100% original native C#/WPF/Win32/DWM/WinRT/Media Foundation code. Direct platform integrations are clearly separated from external open-source architectural inspiration; zero GPL/AGPL/MPL/copied upstream code. Stale reference to absent `OPEN_SOURCE_RESEARCH.md` removed.
- **Own-Source License Notice:** Project README accurately states that no public license grant is specified for the project's own source while third-party fonts retain SIL OFL 1.1.

---

## 3. Real-App Functional Gap Closures & Integration Fixes Verified (`V3.0-DEV.6` & `V3.0-DEV.7`)
- **`V3.0-DEV.7` Functional Gap Closures:**
  1. **Quick Wheel (#16) Nested Submenu Visual Editor (`QuickWheelService.cs`, `QuickWheelStudioView.cs`):** Full nested submenu child wedge creation, entry, editing, deletion, Back/Breadcrumb navigation, per-level `4/6/8/12` validation, icon selection, profile context reset, `MaxSubmenuDepth = 3` guard, cycle/ID-cycle and unsafe nested action rejection, persistence reload, and mock click/release routing (`V3.0.29`).
  2. **Workspace Memory (#5) Real Startup Prompt & User-Authorized Live Restoration (`WorkspaceMemoryService.cs`, `SingleInstanceGuard.cs`, `Ik4rusServiceHub.cs`, `V3WorkspaceSuiteView.cs`, `SettingsWindow.xaml.cs`, `App.xaml.cs`):** Real `--workspace-restore-prompt` runtime handling + single-instance forwarding (preview-only, zero auto-launch), explicit opt-in startup toggle in Settings (OFF default, real adapter only on intentional user action, executable path validator), and version-safe dry-run + per-app selection + single-use consent token live restore entry point (`Approve & Restore Selected`, `Decline`, `Cancel`) with bounded retry/cancellation and TR/EN result/partial/error/cancelled reporting (`V3.0.30`).
- **`V3.0-DEV.6` Integration Fixes (Preserved):**
  1. **Automation Studio (#14) `MediaControl` live routing (`CommandSpace3Extensions.cs`).**
  2. **Ambient Lighting (#13) protected-content fail-closed recovery (`AmbientLightingService.cs`, `App.xaml.cs`).**
  3. **Desktop Spaces (#10) isolated widget layouts (`WidgetPlatformServices.cs`, `App.xaml.cs`, `SettingsWindow.xaml.cs`).**

---

## 4. Honest 16-Feature Status & Remaining Genuine Platform Boundaries
All **16/16 V3.0 modules** are implemented, opt-in OFF by default (except Universal Preview reusing V2's `EnableQuickPreview`), synthetically/offscreen verified (**`194 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`**; Pure Headless Non-UI **`10 PASS, 0 FAIL, 0 UNAVAILABLE, 8 UNVERIFIED`**), and remain **`LIVE_TEST_PENDING`** until validated in an interactive Windows 11 desktop session:

- **#15 Performance Overlay:** Actual game FPS defaults honestly to `Unavailable (N/A)` (zero game injection/hooks/drivers/admin); WPF UI ticks are never presented as game FPS.
- **#12 Universal Preview:** Triggers inside File Explorer windows (`CabinetWClass`/`ExploreWClass`) only — not direct desktop shell icons (`Progman`/`WorkerW`).
- **#13 Ambient Lighting:** Fails closed on WDA-protected/unverifiable windows; hardware/HDCP-only video overlays without WDA flags cannot be universally queried via GDI/DWM (manual stop required).
- **#2 Dynamic Wallpaper:** Non-destructive desktop-layer placement behind icons (`DesktopLayerHost`) requires live Explorer validation.

---

## 5. Publication-Readiness Verdict
- **Development Prerelease (`dev/v3.0`, `V3.0-DEV.7`) Verdict:** **READY FOR PM-AUTHORIZED DEVELOPMENT PRERELEASE** (NOT a stable release).
- **Blockers for Stable Release:** Interactive Windows 11 live validation of all 16 `LIVE_TEST_PENDING.md` items + baseline live hotkeys, WASAPI live audio, PDH VRAM, and live multi-monitor desktop checks.
- **Blockers for Development Prerelease:** None found in commit metadata, tracked source tree, `V3.0-DEV.7` delta, licenses, or release packages (clean deterministic `PathMap`, `0` PDBs, `0` embedded user paths, `0` traversal entries).
