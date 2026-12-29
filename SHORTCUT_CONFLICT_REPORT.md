# IK4RUS Desktop V3.0-DEV.8 — Shortcut & Trigger Conflict Report (Checkpoint)

> **Status:** `IN-PROGRESS CHECKPOINT` — Reflects uncommitted DEV.8 first-pass inventory and targeted automated checks (`5 PASS / 2 FAIL` on `--filter V3.0.3`). **Not final DEV.8 / Not Stable.**
> **Honesty Boundary:** Win32 `RegisterHotKey` can only probe the Windows global hotkey table; third-party **app-local** shortcuts (e.g., inside VS Code, browsers, games, or `WH_KEYBOARD_LL` hooks) cannot be universally enumerated via Windows API and are explicitly marked as **App-Local Unknown**.

## 1. Global Hotkeys Inventory (13 DEV.7 Slots)

Default bindings are preserved untouched from V3.0-DEV.7 (`0` internal duplicates across defaults).

| Slot ID | Module | Default Chord | Default Module State | Evaluated Severity (Static Default) | Known Ecosystem / Layout Cautions |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `global.command_space` | Command Space | `Alt+Space` | Enabled | **Risky** | Windows window system menu; PowerToys Run default (`Alt+Space`). |
| `global.reposition_core` | Dynamic Core | `Alt+Shift+R` | Enabled | Clean | App-local unknown; no hard OS reservation. |
| `global.control_center` | Control Center | `Ctrl+Alt+Space` | Enabled | **Risky** | Uses `Ctrl+Alt` (AltGr equivalence note on TR-Q / TR-F layouts). |
| `global.shelf` | IK4RUS Shelf | `Alt+Shift+S` | Module toggle | Clean | App-local unknown. |
| `global.clipboard` | IK4RUS Clipboard | `Alt+V` | Enabled | Risky / App-local | Menu accelerator (`View`) in editors such as VS Code (covered by opt-in VS Code preset). |
| `global.workspaces` | Workspaces | `Alt+Shift+W` | Module toggle | Clean | App-local unknown. |
| `global.canvas_edit` | Desktop Canvas | `Alt+Shift+E` | Module toggle | Clean | Included in DEV.8 canonical catalog & conflict checks. |
| `global.app_switcher` | App Switcher 2.0 | `Alt+Shift+Q` | Module toggle | Clean | Preserves Windows `Alt+Tab` (never hijacked). |
| `global.universal_pip` | Universal PiP | `Alt+Shift+P` | Module toggle | Clean | App-local unknown. |
| `global.capture_studio` | Capture Studio | `Alt+Shift+X` | Module toggle | Clean | App-local unknown. |
| `global.instant_replay` | Instant Replay | `Alt+Shift+F10` | OFF by default | Clean | Active only when Recorder + Instant Replay are both enabled. |
| `global.notification_hub` | Notification Hub | `Alt+Shift+N` | Module toggle | Clean | App-local unknown. |
| `global.window_peek` | Window Peek | `Alt+Shift+K` | OFF by default | Clean | App-local unknown. |

## 2. Hard-Reserved Windows OS Combos (Refused / Red Conflict)

`ShortcutConflictEvaluator.HardReservedWindowsCombos` blocks/marks `Conflict` for core OS reservations:
- `Alt+Tab`, `Alt+Shift+Tab`, `Ctrl+Alt+Delete`, `Ctrl+Shift+Escape`, `Alt+F4`, `Alt+Escape`, `Ctrl+Escape`
- `Win+L`, `Win+D`, `Win+E`, `Win+R`, `Win+V`, `Win+Tab`, `Win+G`, `Win+X`, `Win+I`, `Win+Space`, `Win+Shift+S`, `Win+Left/Right/Up/Down`, `PrintScreen`

> **Checkpoint Defect (`V3.0.34 FAIL`):** Rejection of `Alt+Tab` inside `ShortcutProfilePortability.DryRunImport` failed in `V3.0.34` (likely test JSON indentation mismatch not replacing the chord, plus import validator needs direct verification). Marked **PARTIAL / UNVERIFIED** until fixed and re-tested.

## 3. Keyboard Layout & AltGr Compatibility (TR-Q / TR-F / EN-US)

- **Verified (`V3.0.31 PASS`):**
  - KLID classification distinguishes `TurkishQ` (`0000041F`), `TurkishF` (`0001041F`), and `EnglishUs` (`00000409`).
  - `Ctrl+Alt+Q` on TR-Q and `Ctrl+Alt+F` on TR-F warn about `@` symbol AltGr overlap.
  - OEM punctuation keys (e.g., `OemOpenBrackets`) flag physical position drift across layouts.
  - Single unmodified keys flag global typing hazard.
- **Unverified:** Live typing verification across physical TR-Q and TR-F layouts in an interactive Windows session.

## 4. Explorer-Scoped, Pointer/Mouse & Module-Local Triggers

- **Explorer-Scoped (`explorer.quick_preview`):** Passive `Space` observation strictly inside File Explorer file lists (excludes rename/search/text inputs, never consumes `Space`). Marked **Risky** when enabled due to potential overlap with QuickLook or PowerToys Peek (app-local hooks cannot be queried).
- **Shared Pointer / Mouse Triggers (`V3.0.33 PASS` on synthetic `SharedPointerCoordinator` fixture):**
  - Quick Wheel (`MiddleButtonHold`, 180ms), Mouse Gestures (`RightButtonHold`), Smart Corners (4 corners, 280ms dwell, shared-seam guard), Spotlight Cursor (rapid shake), and surface-scoped Dynamic Core mouse actions.
  - `MouseTriggerConflictAnalyzer` detects tight Quick Wheel / Mouse Gesture hold overlaps (`Conflict`), duplicate Smart Corner bindings (`Conflict`), right-click/XButton browser navigation cautions, low dwell / unguarded seam cautions, high Spotlight sensitivity, and disabled gaming suppression.
  - Synthetic fixture confirmed quick right-click, quick middle-click, left drag, `XButton1` (Back), and mouse wheel pass through without being swallowed.
- **Module-Local Shortcuts (12 documented groups):** Scoped strictly to focused IK4RUS windows (`Command Space`, `Desktop Canvas Edit Mode`, `App Switcher 2.0`, `Clipboard`, `Shelf`, `Capture Studio`, `Quick Preview`, `Theme Studio`, and modal `Esc` handlers); do not register globally.

## 5. OS Probe & Sandbox Honesty Status

- **Disposable Win32 Probe (`Win32DisposableHotkeyProbe`):** Registers on a dedicated hidden window using isolated ID `0x49FE` and immediately unregisters only its own successful registration.
- **Checkpoint Defect (`V3.0.32 FAIL`):** When `MockHotkeyAvailabilityProbe` simulates sandbox `Win32 error 5 (ERROR_ACCESS_DENIED)` on `Ctrl+Alt+Shift+J`, `EvaluateSingle` currently retains `Risky` (from `Ctrl+Alt` layout caution) instead of returning `Unavailable`. Needs precedence fix in the next pass.
- **Interactive OS Table Verification:** Pending live Windows 11 desktop session outside sandbox.

## 6. Opt-In Compatibility Controls (Default OFF)

- Per-app suppression rules (`ShortcutAppRulesService` -> `shortcut_rules.json`) start empty (`0` active rules by default); curated templates (e.g., VS Code) are strictly opt-in.
- Gaming Mode global hotkey suppression (`SuppressGlobalHotkeysInGamingMode`) defaults to `false` (OFF).
- Safe alternative suggestions (`SuggestSafeAlternatives`) never mutate `AppSettings` automatically.
