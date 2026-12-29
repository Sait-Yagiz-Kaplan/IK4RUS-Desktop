# IK4RUS Desktop V3.0-DEV.6 — Publish-Readiness & Security Audit Report

**Branch Audited:** `dev/v3.0` (`d63b7e6ef9bb84b749b8b792f92e379e7d81d796..HEAD`)
**Package Milestone:** `V3.0-DEV.6` (Development Preview — **NOT** a stable release)
**Audit Date:** 2026-12-29

---

## 1. Per-Commit History & Metadata Scan (`d63b7e6ef..83bfc2a`)

No commits were rewritten or altered during this audit. All 5 commits reachable on `dev/v3.0` beyond public `main` (`d63b7e6ef9bb84b749b8b792f92e379e7d81d796`) were scanned for commit metadata (author/committer name/email, subject), tracked paths, and changed text content:

| Commit | Milestone | Tree Files | Changed Files (Text/Bin) | Author/Committer Email | Real PII / Secret / Path Violations | Notes |
|---|---|---|---|---|---|---|
| `53afcc5` | `V3.0-DEV.1` | 228 | 28 (28 / 0) | GitHub noreply (`CLEAN`) | **0 real violations** | Synthetic test fixture hits only (`Example` path & fake token strings in `tests/IK4RUS.Desktop.Tests/Program.cs`) |
| `71a7b0e` | `V3.0-DEV.2` | 233 | 24 (24 / 0) | GitHub noreply (`CLEAN`) | **0 real violations** | Same synthetic test fixture hits only |
| `61dde59` | `V3.0-DEV.3` | 239 | 34 (34 / 0) | GitHub noreply (`CLEAN`) | **0 real violations** | Same synthetic test fixtures + Windows Public Documents synthetic path fixture in `V3Tests.cs` |
| `058a584` | `V3.0-DEV.4` | 245 | 30 (30 / 0) | GitHub noreply (`CLEAN`) | **0 real violations** | Same synthetic test fixtures only |
| `83bfc2a` | `V3.0-DEV.5` | 250 | 25 (25 / 0) | GitHub noreply (`CLEAN`) | **0 real violations** | Same synthetic test fixtures only |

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

## 3. Real-App Integration Fixes Verified in `V3.0-DEV.6`
1. **Automation Studio (#14) `MediaControl` live routing (`CommandSpace3Extensions.cs`):** Aligned `CommandSpace3Router` to accept canonical `"media/play-pause"` and `"media/previous"` routes emitted by `AppAutomationActionAdapter`.
2. **Ambient Lighting (#13) protected-content fail-closed recovery (`AmbientLightingService.cs`, `App.xaml.cs`):** Fixed sampling timer permanently stopping on the first protected-window skip while leaving the LIVE pill active; sampling continues failing closed while protected, clears palette/indicator, recovers cleanly once protected content closes, updates timer interval on rate change, and halts completely on Gaming/Fullscreen/Screen-Off/Hidden/Stop.
3. **Desktop Spaces (#10) isolated widget layouts (`WidgetPlatformServices.cs`, `App.xaml.cs`, `SettingsWindow.xaml.cs`):** Added `WidgetLayoutService.EnsureLayoutExists` and wired `ensureWidgetLayout` across all Space switch/previous/rollback entry points so `"space-work"` and newly created Space widget layouts activate cleanly.

---

## 4. Honest 16-Feature Status & Partial Boundaries
All **16/16 V3.0 modules** are implemented, opt-in OFF by default (except Universal Preview reusing V2's `EnableQuickPreview`), synthetically/offscreen verified (`192 PASS, 0 FAIL, 2 UNAVAILABLE, 1 UNVERIFIED`; Pure Headless Non-UI `10 PASS, 0 FAIL, 0 UNAVAILABLE, 8 UNVERIFIED`), and remain **`LIVE_TEST_PENDING`** until validated in an interactive Windows 11 desktop session:

- **#15 Performance Overlay:** Actual game FPS defaults honestly to `Unavailable (N/A)` (zero game injection/hooks/drivers/admin); WPF UI ticks are never presented as game FPS.
- **#5 Workspace Memory:** Core restart-safe engine, single-use consent tokens, dry-run preview, per-app checkboxes, and production adapters exist; live `--workspace-restore-prompt` startup handling and one-click live app-launch execution button are intentionally unwired in dev preview UI.
- **#16 Quick Wheel:** 4/6/8/12 wedges, custom triggers, release/center cancel, runtime nested submenus (with depth guard & right-click back, default Media submenu), app profiles, safe actions, and visual Studio editor work; editing nested submenu child wedges directly in Studio UI is not yet exposed.
- **#12 Universal Preview:** Triggers inside File Explorer windows (`CabinetWClass`/`ExploreWClass`) only — not direct desktop shell icons (`Progman`/`WorkerW`).
- **#13 Ambient Lighting:** Fails closed on WDA-protected/unverifiable windows; hardware/HDCP-only video overlays without WDA flags cannot be universally queried via GDI/DWM (manual stop required).
- **#2 Dynamic Wallpaper:** Non-destructive desktop-layer placement behind icons (`DesktopLayerHost`) requires live Explorer validation.

---

## 5. Publication-Readiness Verdict
- **Development Prerelease (`dev/v3.0`, `V3.0-DEV.6`) Verdict:** **READY FOR PM-AUTHORIZED DEVELOPMENT PRERELEASE** (NOT a stable release).
- **Blockers for Stable Release:** Interactive Windows 11 live validation of all 16 `LIVE_TEST_PENDING.md` items + baseline live hotkeys, WASAPI live audio, PDH VRAM, and live multi-monitor desktop checks.
- **Blockers for Development Prerelease:** None found in commit metadata, tracked source tree, licenses, or release packages (clean deterministic `PathMap`, `0` PDBs, `0` embedded user paths, `0` traversal entries).
