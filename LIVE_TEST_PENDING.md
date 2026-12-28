# IK4RUS Desktop V3.0 — Live Windows Tests Pending

This document records all checks that **cannot** be honestly executed in an unattended/headless environment and **must** be verified manually in an interactive Windows 11 desktop session before claiming feature completion or stability.

> Policy: Never simulate live OS acceptance as passing. Controlled synthetic/headless tests prove core logic, safety boundaries, geometry math, persistence, and WPF rendering, NOT real user desktop interaction.

## Carried Over from V2.0-DEV.6 Baseline
- [ ] **Global Hotkeys (`RegisterHotKey`)**: Normal interactive session registration/unregistration and conflict handling (sandbox returns Win32 error 5).
- [ ] **WASAPI Loopback Live Audio**: Active playback packet reception & real RMS spectrum reactivity.
- [ ] **Dedicated VRAM PDH Counter**: Live adapter dedicated VRAM usage readout outside restricted container.
- [ ] **Windows Notification Listener Consent**: Packaged identity & user notification permission flow.
- [ ] **Hardware H.264/AAC Encoding & Live Mic/System Capture**: Real multi-minute recording and Instant Replay with actual audio streams.

## V3.0-DEV.1 New Live Verification Items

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

### 4. Quick Wheel & Shared Mouse Gestures (Features #16 & #8)
- [ ] Real low-level mouse/gesture activation trigger (e.g., middle-button hold or configured chord) without interfering with normal drag/scroll/games.
- [ ] Visual Quick Wheel appearing centered at real cursor across primary, negative-origin, portrait, and mixed-DPI monitors with smooth animation and blur.
- [ ] Pointer move -> wedge highlight -> release to invoke action, and return-to-center -> release to cancel.
- [ ] Nested submenu navigation and active-foreground-app profile auto-selection on real Windows apps.
- [ ] Safe hotkey action invocation on a real target window and confirmation that excluded/fullscreen games suppress gestures.
