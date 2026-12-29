# IK4RUS Desktop V3.0 — Live Windows Tests Pending

This document records all checks that **cannot** be honestly executed in an unattended/headless environment and **must** be verified manually in an interactive Windows 11 desktop session before claiming feature completion or stability.

> Policy: Never simulate live OS acceptance as passing. Controlled synthetic/headless tests prove core logic, safety boundaries, geometry math, persistence, injected trajectories, synthetic frame fixtures, and offscreen WPF rendering — NOT real user desktop interaction.

## Carried Over from V2.0-DEV.6 Baseline
- [ ] **Global Hotkeys (`RegisterHotKey`)**: Normal interactive session registration/unregistration and conflict handling (sandbox returns Win32 error 5).
- [ ] **WASAPI Loopback Live Audio**: Active playback packet reception & real RMS spectrum reactivity.
- [ ] **Dedicated VRAM PDH Counter**: Live adapter dedicated VRAM usage readout outside restricted container.
- [ ] **Windows Notification Listener Consent**: Packaged identity & user notification permission flow.
- [ ] **Hardware H.264/AAC Encoding & Live Mic/System Capture**: Real multi-minute recording and Instant Replay with actual audio streams.

## V3.0-DEV.1 Live Verification Items

### 1. Desktop Layout Memory (Feature #1)
- [ ] Save and restore real normal + maximized windows across 2–3 physical monitors (including portrait / negative-origin displays and mixed DPI 100%/125%/150%).
- [ ] Disconnect or reconnect a monitor (or trigger device renumbering) and verify monitor fallback clamping and taskbar clearance.
- [ ] Verify maximized window restore -> normal geometry -> Undo back to maximized on exact original monitor.
- [ ] Verify elevated (UIPI-protected) windows fail gracefully without false-positive undo corruption or focus stealing.
- [ ] Verify multiple real windows of the same app (e.g., 2 browser windows + 2 editors) match 1-to-1 without touching unrelated open windows.
- [ ] Verify zero visual drift across repeated Save -> Restore -> Undo cycles (DWM invisible border consistency).

### 2. Desktop Spaces (Feature #10)
- [ ] Interactive switching between two Desktop Spaces changing Theme + isolated Widget Layout + Workspace + optional Window Layout smoothly without flicker or focus theft.
- [ ] Verify explicit **Rollback Switch** restores previous Theme, Widget Layout, and Window Layout Undo cleanly.
- [ ] Verify disabling `EnableDesktopSpaces` leaves all existing V2 Desktop Canvas/Theme/Workspace behavior untouched.

### 3. Workspace Memory (Feature #5)
- [ ] Opt-in startup registration test on a real interactive user session (`V3WorkspaceSuiteView` startup toggle -> `Win32WorkspaceStartupAdapter`: verify reversible HKCU Run `--workspace-restore-prompt` entry creation & removal; **NEVER executed during dev/tests**).
- [ ] Launch `IK4RUS.Desktop.exe --workspace-restore-prompt` in a live session (both cold primary start and secondary launch forwarding to an already-running primary instance) -> confirm Settings opens to the startup restore preview banner ONLY with zero automatic app launches or window moves.
- [ ] Explicit post-reboot preview with per-app checkboxes + `Approve & Restore Selected` (and test `Decline` / `Cancel`) -> verify real allowlisted app relaunch (`Win32SafeWorkspaceLauncher`), retry matching, and multi-monitor window layout placement without touching unrelated open windows.

## V3.0-DEV.2 Live Verification Items (Shared Pointer Coordinator Suite)

### 4. Shared Pointer Coordinator (`WH_MOUSE_LL` Mouse-Only Hook)
- [ ] Verify zero `WH_MOUSE_LL` hook is installed at startup when all 4 pointer features (`QuickWheel`, `MouseGestures`, `SmartCorners`, `SpotlightCursor`) are OFF.
- [ ] Enable 1..4 pointer features in Settings and confirm smooth zero-lag desktop cursor movement, normal left-click/drag/scroll, and normal quick right-click context menus remain completely unaffected.
- [ ] Disable all 4 pointer features and exit app; confirm clean immediate unhook with zero lingering latency or leaked handles.
- [ ] Confirm fullscreen exclusive/borderless games and Gaming Mode profile suppress and unhook pointer hooks reliably.

### 5. Quick Wheel (#16) & Mouse Gestures (#8) Live Session
- [ ] Hold configured trigger (e.g. Middle button hold or Alt+Right-click) -> verify Quick Wheel appears centered at real cursor across primary, negative-origin portrait, and mixed-DPI monitors with smooth interruptible scale/fade animation and frosted surface.
- [ ] Move into wedge -> release to execute real IK4RUS action, media control, HTTPS URL, allowlisted folder/app, and validated `SafeHotkey` (`SendInput` on a target editor window); return to center -> release to cancel cleanly.
- [ ] Enter nested Media submenu -> right-click back (confirm zero stray Windows context menu pops) and invoke nested wedge cleanly; verify nested child wedges edited in Settings Quick Wheel Studio (including depth-2/3 submenus, 4/6/8/12 wedge counts, and custom icons) appear and route cleanly in the live overlay.
- [ ] Switch foreground to VS Code / custom app profile -> verify automatic app-specific profile selection.
- [ ] Draw live Mouse Gestures (`U`, `D`, `L`, `R`, `U-R` -> Quick Wheel) and test Settings capture pad; confirm no stray context menu appears after a recognized `RightButtonHold` gesture.

### 6. Smart Corners (#3) Live Session
- [ ] Dwell cursor in outer corners of each physical monitor (including negative-origin portrait and high-DPI monitors) and verify assigned actions fire after configured dwell time.
- [ ] Slide cursor across shared inner seam between adjacent monitors near top/bottom corners and confirm shared-seam guard prevents accidental triggers.
- [ ] Rest cursor inside a triggered corner and confirm hysteresis prevents repeat firing until cursor leaves the corner zone.
- [ ] Drag a window or text selection into a corner and confirm button-held drag yields without firing.

### 7. Spotlight Cursor (#9) Live Session
- [ ] Shake mouse rapidly on primary and secondary/mixed-DPI monitors and verify crisp non-activating click-through overlay (`Ring`, `Halo`, `SpotlightDim`) tracks the cursor smoothly without stealing focus or blocking clicks.
- [ ] Confirm normal fast multi-monitor panning, careful positioning, scrolling, and slider dragging never cause accidental Spotlight triggers.
- [ ] Confirm Spotlight auto-hides cleanly after configured display duration and hides immediately if disabled.

## V3.0-DEV.3 Live Verification Items

### 8. Gaming Mode (Feature #4)
- [ ] Launch a real fullscreen D3D / borderless game (and a non-game fullscreen browser/video player) in a live interactive session and verify Gaming Mode activates for the game while ignoring excluded non-game fullscreen apps.
- [ ] Verify `SharedPointerCoordinator` actually unhooks `WH_MOUSE_LL`, Visualizer/Dynamic Wallpaper/Ambient Lighting pause, and Dynamic Core hides while the game is focused, with zero process memory inspection or anti-cheat warnings.
- [ ] Alt+Tab briefly (under exit grace period) and then exit the game cleanly -> confirm exact pre-gaming Performance mode, notification filter, pointer hooks, wallpaper, and visualizer all restore automatically.

### 9. Dynamic Core 3.0 (Feature #6)
- [ ] Rapidly hover, click expand, trigger volume wheel, and fire interactive notifications on a live monitor -> verify smooth interruptible morphs with zero stuck/overlapping layers or click interception.
- [ ] Hover over a live interactive notification -> verify auto-dismiss pauses while hovered, clicking the action button executes the `ik4rus://` route cleanly, and moving cursor away resumes auto-dismiss.
- [ ] Open Expanded Core and click each Quick Interaction Control chip (Spaces, Gaming Mode, Wallpaper, Notifications) in both Dark (Pistachio) and Light (Porcelain) themes.

### 10. Dynamic Wallpaper (Feature #2)
- [ ] Enable explicit opt-in on a selected monitor in Wallpaper Studio with `DynamicProcedural` (`AuroraFlow`, `SolarHorizon`, `AmbientParticles`, `TopographicWave`, `WeatherAtmosphere`) -> verify lightweight smooth animation behind desktop icons (`DesktopLayerHost`), proper FPS cap, cursor reactivity, instant pause on fullscreen/Gaming/lock, static single frame under Reduced Motion, and clean restoration of native Windows wallpaper on Restore or app exit.

### 11. Ambient Lighting (Feature #13)
- [ ] Verify Ambient Lighting stays completely OFF at startup with zero screen sampling.
- [ ] Enable `EnableAmbientLighting`, select a target monitor, and click explicit **Start Capture Session** -> verify unmistakable `● LIVE CAPTURE` badge in Settings and `AMBIENT · ...` live indicator pill with Stop button on Dynamic Core, and smooth low-rate palette shifts matching non-personal test colors on the target monitor.
- [ ] Open a DRM/protected window (e.g., `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` or protected media player) or an elevated window intersecting the target monitor -> verify Ambient Lighting immediately fails closed, skips capture, increments skip count, and clears transient palette. Note honest platform limit: hardware/HDCP-only video overlays that do not set WDA flags cannot be universally queried via Win32 GDI/DWM APIs — stop Ambient Lighting manually during hardware-DRM playback.
- [ ] Enter Gaming Mode / fullscreen / lock screen / click Stop -> verify immediate resource cleanup and smooth revert to the user's selected theme.

## V3.0-DEV.4 Live Verification Items

### 12. Window Peek (Feature #7)
- [ ] Verify Window Peek remains strictly OFF at startup with zero DWM thumbnails or hotkey registered.
- [ ] Enable Window Peek in Settings (`Workspaces` tab), hover over a running app tile on the Standalone Dock (after hover dwell) and press `Alt+Shift+K` to cycle open windows -> verify crisp live DWM thumbnail preview appears **without stealing focus** from the active window, clamped cleanly across primary, negative-origin portrait, and mixed-DPI monitors.
- [ ] Peek a DRM/WDA-protected or elevated window -> verify Window Peek refuses live DWM thumbnail binding and displays the honest protected-window notice with zero fallback capture.
- [ ] Close the peeked window, disconnect a monitor, or enter Gaming Mode / fullscreen -> verify the peek overlay hides immediately and unregisters its DWM thumbnail handle cleanly.

### 13. Universal Preview (Feature #12)
- [ ] *Honest scope note:* Triggers inside File Explorer windows (`CabinetWClass`/`ExploreWClass`) only — does not intercept `Space` directly on Windows Desktop icons (`Progman`/`WorkerW`).
- [ ] Select files in live Windows 11 File Explorer and press `Space` to preview local PNG/JPG/TIFF/ICO, multi-page PDF, CSV/TSV, ZIP, JSON/XML/HTML/SVG, WAV/MP3/MP4, and unknown/executable files -> verify Space toggles preview cleanly, audio/video does NOT auto-play, blocked executables disable `Open Default`, and `Close` releases file locks immediately.
- [ ] Rename a file (`F2`), type inside Explorer's Search box / Address bar, and type inside Notepad/VS Code/Browser -> verify `Space` is **never** consumed or intercepted in any text input or non-Explorer context.

### 14. Smart Folders (Feature #11)
- [ ] Verify Smart Folders defaults strictly OFF with zero authorized folders (never scans user's `Downloads`, `Desktop`, or `Documents` automatically).
- [ ] Choose a dedicated non-personal test folder in Settings (`Shelf` tab), edit/add a rule, click **Preview Plan** -> verify concrete `Source -> Destination` entries, click **Approve & Move** -> verify files move cleanly without overwriting existing files or deleting anything, and click **Undo Last Batch** -> verify files restore cleanly (and refuse undo if a moved file was edited or the original path is now occupied).
- [ ] Enable opt-in folder watching on the test folder and drop a new file into it -> verify ONLY a preview notification fires (zero automatic file movement without approval).

## V3.0-DEV.5 Live Verification Items

### 15. Automation Studio (Feature #14)
- [ ] Verify Automation Studio defaults strictly OFF with zero background event subscriptions or timers at startup.
- [ ] Enable Automation Studio in Settings (`Advanced` tab), create/edit/reorder a safe local rule (e.g., Pomodoro Work -> Quiet Notifications + Notification), verify **Dry-Run Preview** matches live conditions without mutating state, execute **Run Now**, and verify **Undo Last Run** cleanly reverts prior state.
- [ ] Create a rule containing a desktop-affecting step (`SwitchDesktopSpace`, `RestoreApprovedLayout`, or `TogglePerformanceOverlay`) -> verify execution is blocked until the user checks the explicit version-bound desktop authorization box after reviewing the impact summary, verify editing the rule revokes authorization automatically, and verify JSON import always loads disabled and unauthorized.
- [ ] Verify live shared-service triggers (Profile switch, Pomodoro phase change, Media playback state change, Monitor topology change, safe foreground process change, Downloads extension event) honor cooldown/debounce/time-window and self-generated event suppression with zero oscillation loops.

### 16. Performance Overlay (Feature #15)
- [ ] Verify Performance Overlay defaults strictly OFF with zero overlay window and zero `SharedTelemetryService` subscription at startup.
- [ ] Enable Performance Overlay in Settings (`Performance` tab) or via Command Space (`> performance overlay`) -> verify real hardware CPU, CPU GHz, GPU %, GPU Temp (where supported), RAM, Dedicated VRAM, Disk, Network, and own-process metrics update smoothly alongside Control Center System Monitor using a **single** shared `SystemMonitorService` stream (zero double polling).
- [ ] Verify FPS telemetry honestly displays `Unavailable (N/A)` when no supported non-intrusive presentation telemetry provider is active (never presenting WPF UI frame callbacks as game FPS, zero game injection/hooks/drivers/admin).
- [ ] Test corner placement, scale, opacity, graph history, units (°C/°F, GiB/MiB), negative-origin portrait & mixed-DPI clamping, and monitor disconnect fallback to the primary display.
- [ ] Enable optional click-through (`WS_EX_TRANSPARENT`), confirm clicks pass cleanly to underlying windows without stealing focus, and verify explicit reversible recovery via Settings **Restore Interactive** or Command Space `> overlay interactive`.
- [ ] Test all three Gaming Mode policies (`SuspendOverlay`, `ThrottleLowOverhead`, `KeepActive`) plus Lock/Screen-Off suspension -> confirm `SuspendOverlay` hides & unsubscribes telemetry, `ThrottleLowOverhead` suppresses graphs & throttles refresh >= 2000ms, and Screen-Off/Lock unconditionally suspends telemetry.

## V3.0-DEV.8 Live Verification Items (Central Shortcut Management & Compatibility)

### 17. Live Win32 `RegisterHotKey` Probing, Runtime Release/Restore & External Apps
- [ ] Run **Probe OS (`RegisterHotKey`)** inside Settings -> Shortcuts in an interactive Windows 11 desktop session outside the sandbox (sandbox returns Win32 error `5 / ERROR_ACCESS_DENIED`) -> confirm `Available` vs `Occupied (1409)` distinction against real running apps (e.g. PowerToys Run on `Alt+Space`, NVIDIA/AMD overlays, Discord, Steam).
- [ ] Enable an opt-in per-app rule (e.g. VS Code `code.exe` preset with `global.clipboard` released and optional `BoundProfileId = developer`) -> focus VS Code, confirm `Alt+V` opens VS Code's native View menu (not IK4RUS Clipboard) and `developer` profile activates automatically (unless manually overridden); switch focus away -> confirm `Alt+V` re-registers cleanly in IK4RUS and prior automatic profile restores.
- [ ] Simulate an external app claiming a released hotkey while IK4RUS has it suspended -> confirm `SlotRestoreFailed` surfaces an honest TR/EN notification instead of silently failing.
- [ ] Toggle a per-app rule OFF/ON independently in Settings -> confirm suppressed hotkeys immediately restore when disabled and re-suppress when re-enabled without deleting the rule.

### 18. Live Turkish Q / Turkish F AltGr Typing & Editable Module-Local Shortcuts
- [ ] On a live Windows 11 session set to **TR-Q (`0000041F`)** and **TR-F (`0001041F`)**, verify AltGr typing (`@`, `€`, `₺`, `{`, `[`, `]`, `}`, `\`, `|`, `~`) works reliably in Notepad / VS Code / Browser while IK4RUS global hotkeys are active, and verify `ShortcutManagerStudioView` detects the active KLID accurately.
- [ ] Record and rebind global and editable module-local shortcuts (`CommandSpace` Favorite/CopyPath/OpenFolder, `Clipboard` PlainPaste/SendToShelf, `AppSwitcher` window actions, `DesktopCanvas` group/duplicate/distribute) using physical keyboard input -> confirm `Esc` cancels recording without closing Settings, rebindings trigger cleanly only when the respective IK4RUS window is focused, and fixed dialog-navigation keys (`Esc`, `Enter`, `Tab`, `Arrows`) remain intact.

### 19. Live Physical Pointer Arbitration & Native Input Preservation
- [ ] With Quick Wheel, Mouse Gestures, Smart Corners, and Spotlight Cursor enabled in a real desktop session, test quick right-click context menus, quick middle-click browser tab open/close, middle-button drag/pan in CAD/browser, left-drag + right-click cancel, browser Back/Forward (`XButton1`/`XButton2`), and per-app `SuspendPointerTriggers` (e.g. Steam preset) to confirm native pointer inputs pass through unconsumed.
