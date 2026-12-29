# IK4RUS Desktop V3.0 — Live Windows Tests Pending

This document records all checks that **cannot** be honestly executed in an unattended/headless environment and **must** be verified manually in an interactive Windows 11 desktop session before claiming feature completion or stability.

> Policy: Never simulate live OS acceptance as passing. Controlled synthetic/headless tests prove core logic, safety boundaries, geometry math, persistence, injected trajectories, and WPF rendering, NOT real user desktop interaction.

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
- [ ] Interactive switching between two Desktop Spaces changing Theme + Widget Layout + optional Window Layout smoothly without flicker or focus theft.
- [ ] Verify disabling `EnableDesktopSpaces` leaves all existing V2 Desktop Canvas/Theme/Workspace behavior untouched.

### 3. Workspace Memory Foundation (Feature #5)
- [ ] Opt-in startup registration test on a real user session (checking reversible HKCU Run entry creation & removal; **NEVER executed during dev**).
- [ ] Explicit post-reboot confirmation prompt flow and real allowlisted app relaunch + window placement.

## V3.0-DEV.2 Live Verification Items (Shared Pointer Coordinator Suite)

### 4. Shared Pointer Coordinator (`WH_MOUSE_LL` Mouse-Only Hook)
- [ ] Verify zero `WH_MOUSE_LL` hook is installed at startup when all 4 pointer features (`QuickWheel`, `MouseGestures`, `SmartCorners`, `SpotlightCursor`) are OFF.
- [ ] Enable 1..4 pointer features in Settings and confirm smooth zero-lag desktop cursor movement, normal left-click/drag/scroll, and normal quick right-click context menus remain completely unaffected.
- [ ] Disable all 4 pointer features and exit app; confirm clean immediate unhook with zero lingering latency or leaked handles.
- [ ] Confirm fullscreen exclusive/borderless games and Gaming Mode profile suppress Quick Wheel, Mouse Gestures, Smart Corners, and Spotlight Cursor reliably.

### 5. Quick Wheel (#16) & Mouse Gestures (#8) Live Session
- [ ] Hold configured trigger (e.g. Middle button hold or Alt+Right-click) -> verify Quick Wheel appears centered at real cursor across primary, negative-origin portrait, and mixed-DPI monitors with smooth interruptible scale/fade animation and frosted surface.
- [ ] Move into wedge -> release to execute real IK4RUS action, media control, HTTPS URL, allowlisted folder/app, and validated `SafeHotkey` (`SendInput` on a target editor window); return to center -> release to cancel cleanly.
- [ ] Enter nested Media submenu -> right-click back (confirm zero stray Windows context menu pops) and invoke nested wedge cleanly.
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
