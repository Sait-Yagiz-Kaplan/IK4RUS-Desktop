# IK4RUS Desktop V3.0-DEV.8 — Shortcut, Trigger & Conflict Matrix

> **Status:** `V3.0-DEV.8 DEVELOPMENT PREVIEW · AUTOMATED SUITE PASS (204 PASS, 0 FAIL) · LIVE INTERACTIVE WINDOWS VALIDATION PENDING` — **Not Stable.**
> **Honesty Boundary:** Win32 `RegisterHotKey` can only probe the Windows global hotkey table; third-party **app-local** shortcuts (inside VS Code, browsers, IDEs, games, or external `WH_KEYBOARD_LL` hooks) cannot be enumerated via Windows API and are always marked **App-Local Unknown** (`AppLocalConflictsUnknown = true`, never guaranteed safe). In sandboxed environments where `RegisterHotKey` returns Win32 error `5 (ERROR_ACCESS_DENIED)`, severity is reported honestly as **`Unavailable`** (precedence: `Conflict > Unavailable > Risky > Clean`).

## 1. Global Hotkeys Inventory (13 DEV.7 Slots — All Editable, Clearable, Disableable & Resettable)

All 13 DEV.7 default assignments are preserved untouched (`0` internal duplicates across defaults, `0` silent changes). Per-app rules (with independent Enable/Disable, Pointer Trigger Suppression, and Smart Profile Binding) and opt-in Gaming Mode suppression genuinely release affected own slots via `UnregisterHotKey` and restore them via `RegisterHotKey` on focus/mode change (`SetWinEventHook` `EVENT_SYSTEM_FOREGROUND`; zero polling, zero global keyboard hook, safe hook-failure fallback, and occupied `1409` restore failure reporting + retry).

| Slot ID | Module | Default Chord | Default Module State | Edit / Clear / Disable | Static Default Severity | Known Ecosystem / Layout Cautions |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `global.command_space` | Command Space | `Alt+Space` | Enabled | Editable / Clearable / Disableable | **Risky** | Windows window system menu; PowerToys Run / Command Palette default (`Alt+Space`). |
| `global.reposition_core` | Dynamic Core | `Alt+Shift+R` | Enabled | Editable / Clearable / Disableable | **Risky** | VS Code `Reveal in File Explorer` (`Alt+Shift+R`) and game overlays (covered by opt-in VS Code preset). |
| `global.control_center` | Control Center | `Ctrl+Alt+Space` | Enabled | Editable / Clearable / Disableable | **Risky** | `Ctrl+Alt` (AltGr equivalence caution on TR-Q / TR-F / international layouts); IME/PowerToys proximity. |
| `global.shelf` | IK4RUS Shelf | `Alt+Shift+S` | Enabled | Editable / Clearable / Disableable | **Risky** | In-game movement/sprint proximity (`Alt+Shift+S`) & Windows `Alt+Shift` input language toggle. |
| `global.clipboard` | IK4RUS Clipboard | `Alt+V` | Enabled | Editable / Clearable / Disableable | **Risky** | Standard `View` menu mnemonic in VS Code, Office, Chrome, and Win32 apps (covered by opt-in presets). |
| `global.workspaces` | Workspaces | `Alt+Shift+W` | Enabled | Editable / Clearable / Disableable | **Risky** | VS Code extensions (Emmet wrap) & in-game movement/sprint proximity (covered by opt-in VS Code preset). |
| `global.canvas_edit` | Desktop Canvas | `Alt+Shift+E` | Enabled | Editable / Clearable / Disableable | Clean | App-local unknown; no hard OS reservation. |
| `global.app_switcher` | App Switcher 2.0 | `Alt+Shift+Q` | Enabled | Editable / Clearable / Disableable | **Risky** | Preserves Windows `Alt+Tab` (never hijacked); minor proximity to Windows `Alt+Shift` layout toggle. |
| `global.universal_pip` | Universal PiP | `Alt+Shift+P` | Enabled | Editable / Clearable / Disableable | Clean | App-local unknown. |
| `global.capture_studio` | Capture Studio | `Alt+Shift+X` | Enabled | Editable / Clearable / Disableable | Clean | App-local unknown. |
| `global.instant_replay` | Instant Replay | `Alt+Shift+F10` | OFF by default | Editable / Clearable / Disableable | Clean *(inactive)* / **Risky** *(when active)* | Active only when Recorder + Instant Replay are both enabled; adjacent to Visual Studio smart tag & NVIDIA Instant Replay (`Alt+F10`). |
| `global.notification_hub` | Notification Hub | `Alt+Shift+N` | Enabled | Editable / Clearable / Disableable | Clean | App-local unknown. |
| `global.window_peek` | Window Peek | `Alt+Shift+K` | OFF by default | Editable / Clearable / Disableable | Clean | Synced cleanly with `WindowPeekService` config. |

## 2. Hard-Reserved Windows OS Combos (Refused Everywhere — Red `Conflict`)

Refused by `ShortcutConflictEvaluator`, `GlobalHotkeyService`, `ShortcutTransactionCoordinator`, and `ShortcutProfilePortabilityService.DryRunImport` (including when `Enabled=false` in imported JSON):
- `Alt+Tab`, `Alt+Shift+Tab`, `Ctrl+Alt+Delete`, `Ctrl+Shift+Escape`, `Alt+F4`, `Alt+Escape`, `Ctrl+Escape`
- `Win+L`, `Win+D`, `Win+E`, `Win+R`, `Win+V`, `Win+Tab`, `Win+G`, `Win+X`, `Win+I`, `Win+Space`, `Win+Shift+S`, `Win+Left/Right/Up/Down`, `PrintScreen`

## 3. Keyboard Layout & AltGr Compatibility (TR-Q / TR-F / EN-US)

- **Verified (`V3.0.31 PASS`):**
  - Read-only Win32 `GetKeyboardLayout` / `GetKeyboardLayoutName` KLID classification (`TurkishQ = 0000041F`, `TurkishF = 0001041F`, `EnglishUs = 00000409`).
  - `Ctrl+Alt+Q` on TR-Q and `Ctrl+Alt+F` on TR-F warn explicitly about `@` symbol AltGr collision (plus `€`, `₺`, `{`, `[`, `]`, `}`, `\`, `|`, `~`, etc.).
  - OEM punctuation keys (`OemOpenBrackets`, `Oem1`, `Oem7`, etc.) flag physical/logical layout drift across TR-Q, TR-F, and EN-US.
  - Single unmodified keys (outside `F1`–`F24`) are blocked as global typing hazards (`Conflict`).
- **Pending Live Validation:** Physical keyboard typing verification on live Windows 11 TR-Q and TR-F layouts (`LIVE_TEST_PENDING.md` #18).

## 4. Customizable Non-Global Triggers & Shared Pointer Arbitration

All customizable non-global triggers are editable in `ShortcutManagerStudioView` (including independent enable/disable checkboxes, `Disable All Pointer Triggers`, `Reset Non-Global Defaults`, and `None` option across all 4 Dynamic Core mouse actions), committed transactionally with rollback (`ShortcutTransactionCoordinator`), and strictly validated in DI JSON import/export (`ShortcutProfilePortabilityService`):

| Trigger ID | Module | Default Binding / Parameters | Default State | Customizable Controls | Native Input Preservation & Runtime Status |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `explorer.quick_preview` | Quick Preview | `Space` (File Explorer file views only) | Enabled | Enable / Disable toggle *(key `Space` is fixed Explorer-local)* | Passive observation only; excludes rename/search/edit/caret; **never swallows `Space`**. Risky if QuickLook or PowerToys Peek is installed (app-local unknown). |
| `mouse.quick_wheel` | Quick Wheel | `MiddleButtonHold` · `180 ms` hold · `SuppressInFullscreen=true`, `SuppressInGaming=true` | OFF by default | Enable/Disable, Trigger (`MiddleButtonHold`, `RightButtonHold`, `XButton1Hold`, `XButton2Hold`, `AltRightClick`, `CtrlMiddleClick`, `CustomHotkey`), Hold Delay (`80–600 ms`) | Quick clicks (`< HoldThresholdMs`), native drags (`>= 18 DIP` before hold threshold), left-drag+right-cancel, modified XButtons, and wheel pass through unconsumed (`V3.0.33`, `V3.0.38 PASS`). |
| `mouse.gestures` | Mouse Gestures | `RightButtonHold` · `32 dip` min segment · 5 patterns (`U`, `D`, `L`, `R`, `U-R`) | OFF by default | Enable/Disable, Trigger, Min Segment Sensitivity (`12–128 dip`), `CardinalOnly`, Pattern CRUD | Quick right-clicks and unrecognized right-drags pass through unconsumed; fast strokes (`>= MinSegmentDistanceDip` before `HoldThresholdMs`) beat Quick Wheel when sharing a trigger (`V3.0.38 PASS`). |
| `mouse.smart_corners` | Smart Corners | 4 Corners · `280 ms` dwell · `900 ms` cooldown · `10 dip` size · `GuardSharedMonitorSeams=true` | OFF by default | Enable/Disable, Dwell (`100–1500 ms`), Cooldown (`300–5000 ms`), Corner Size (`4–32 dip`), Shared Seam Guard, Corner Action bindings | Yields during button drag (`_pressedButtonsMask != 0`), guards shared multi-monitor seams, respects per-app `SuspendPointerTriggers` (`V3.0.7`, `V3.0.38 PASS`). |
| `mouse.spotlight_cursor` | Spotlight Cursor | Rapid Shake · `Normal` sensitivity · `2200 ms` duration | OFF by default | Enable/Disable, Sensitivity (`Low`, `Normal`, `High`), Display Duration (`800–6000 ms`) | Yields during button drag/press, click-through non-activating overlay, never consumes pointer input, respects per-app `SuspendPointerTriggers` (`V3.0.8`, `V3.0.38 PASS`). |
| `mouse.dynamic_core` | Dynamic Core Surface | Wheel: `Volume` · Middle: `PlayPauseOrMute` · Right: `ContextMenu` · 2xLeft: `CommandSpace` | Enabled (pill surface only) | All 4 surface mouse actions including `None` (`Volume`/`CycleMode`/`None`, `PlayPauseOrMute`/`Mute`/`ControlCenter`/`None`, `ContextMenu`/`ControlCenter`/`Settings`/`None`, `CommandSpace`/`ControlCenter`/`Settings`/`None`) | Strictly scoped to the Dynamic Core pill surface; never intercepts clicks outside the pill. |

## 5. Editable Actionable Module-Local Shortcuts (15 Centralized Bindings Across 4 Window Scopes)

All 15 actionable module-local commands below are centralized via `ShortcutCatalogFactory.EditableLocalSlots` and `LocalShortcutRuntime`, editable/clearable/disableable/resettable in `ShortcutManagerStudioView` (explicit Record mode only), persisted in `AppSettings` (`LocalShortcutOverrides` / `DisabledLocalShortcutIds` / `ClearedLocalShortcutIds`), included in transactional rollback and strict Dry-Run JSON import/export, and preserve 100% of DEV.7 defaults untouched.
- **Per-Scope Duplicate Prevention (`V3.0.40 PASS`):** Two enabled bindings in the **same** window `ScopeGroup` cannot share a chord (Red `Conflict`). Reusing a chord across **different** focused windows (e.g. `Ctrl+D` in `CommandSpace` and `Ctrl+D` in `DesktopCanvas`) is allowed cleanly.
- **Navigation / Typing Protection:** Refuses overwriting fixed navigation keys (`Esc`, `Tab`, `Arrows`, unmodified `Enter`) and bare unmodified typing letters.

| Slot ID | Window Scope | Default Chord | Action | Runtime Call Site |
| :--- | :--- | :--- | :--- | :--- |
| `local.command_space.favorite` | `CommandSpace` | `Ctrl+D` | Toggle Favorite | `Shell/CommandSpace/CommandSpaceWindow.xaml.cs` |
| `local.command_space.copy_path` | `CommandSpace` | `Ctrl+Shift+C` | Copy Path | `Shell/CommandSpace/CommandSpaceWindow.xaml.cs` |
| `local.command_space.open_folder` | `CommandSpace` | `Ctrl+Shift+O` | Open Containing Folder | `Shell/CommandSpace/CommandSpaceWindow.xaml.cs` |
| `local.clipboard.plain_paste` | `Clipboard` | `Ctrl+Enter` | Paste as Plain Text | `Shell/Clipboard/ClipboardWindow.xaml.cs` |
| `local.clipboard.send_to_shelf` | `Clipboard` | `Ctrl+Shift+S` | Send Selected to Shelf | `Shell/Clipboard/ClipboardWindow.xaml.cs` |
| `local.switcher.move_monitor` | `AppSwitcher` | `Ctrl+M` | Move Window to Next Monitor | `Shell/Switcher/AppSwitcherWindow.xaml.cs` |
| `local.switcher.toggle_maximize` | `AppSwitcher` | `Ctrl+Shift+M` | Toggle Maximize Window | `Shell/Switcher/AppSwitcherWindow.xaml.cs` |
| `local.switcher.minimize` | `AppSwitcher` | `Ctrl+N` | Minimize Window | `Shell/Switcher/AppSwitcherWindow.xaml.cs` |
| `local.switcher.pin_pip` | `AppSwitcher` | `Ctrl+P` | Pin Window to Universal PiP | `Shell/Switcher/AppSwitcherWindow.xaml.cs` |
| `local.switcher.close_window` | `AppSwitcher` | `Ctrl+W` | Close Selected Window | `Shell/Switcher/AppSwitcherWindow.xaml.cs` |
| `local.canvas.duplicate` | `DesktopCanvas` | `Ctrl+D` | Duplicate Selected Widget | `Shell/DesktopCanvas/DesktopCanvasWindow.cs` |
| `local.canvas.group` | `DesktopCanvas` | `Ctrl+G` | Group Selected Widgets | `Shell/DesktopCanvas/DesktopCanvasWindow.cs` |
| `local.canvas.ungroup` | `DesktopCanvas` | `Ctrl+Shift+G` | Ungroup Selected Widgets | `Shell/DesktopCanvas/DesktopCanvasWindow.cs` |
| `local.canvas.distribute_h` | `DesktopCanvas` | `Ctrl+Shift+H` | Distribute Horizontally | `Shell/DesktopCanvas/DesktopCanvasWindow.cs` |
| `local.canvas.distribute_v` | `DesktopCanvas` | `Ctrl+Shift+V` | Distribute Vertically | `Shell/DesktopCanvas/DesktopCanvasWindow.cs` |

## 6. Fixed Standard Accessibility / Dialog-Navigation Shortcuts (Explicitly Non-Editable `[FIXED]`)

The following 9 groups are intentionally retained **fixed** (`IsEditable = false`, explicitly labeled `[FIXED]` in UI and catalog) only where standard WPF/Windows dialog navigation, accessibility, or universal text/undo semantics require predictability:

| Catalog ID | Module / Window | Fixed Keys | Call Site | Constraint Rationale |
| :--- | :--- | :--- | :--- | :--- |
| `local.command_space.nav` | Command Space | `Esc`, `Enter`, `Tab`/`Shift+Tab`, `Arrows` | `Shell/CommandSpace/CommandSpaceWindow.xaml.cs` | Standard launcher navigation, execution, and dismiss contract. |
| `local.canvas.standard` | Desktop Canvas (Edit Mode) | `Esc`, `Del`, `Ctrl+Z`, `Ctrl+Y`, `Ctrl+C`, `Ctrl+V` | `Shell/DesktopCanvas/DesktopCanvasWindow.cs` | Standard undo/redo/clipboard/delete editor semantics while Edit Mode is active. |
| `local.switcher.nav` | App Switcher 2.0 | `Esc`, `Enter`, `Tab`/`Shift+Tab`, `Up`/`Down`, `Del` | `Shell/Switcher/AppSwitcherWindow.xaml.cs` | Standard keyboard list navigation & dismiss contract. |
| `local.clipboard.nav` | IK4RUS Clipboard | `Esc`, `Up`/`Down`, `Enter` | `Shell/Clipboard/ClipboardWindow.xaml.cs` | Standard list selection, paste, and dismiss while focused. |
| `local.shelf.nav` | IK4RUS Shelf | `Esc`, `Ctrl+A`, `Delete` | `Shell/Shelf/ShelfWindow.xaml.cs` | Standard select-all, remove reference, and close while focused. |
| `local.capture.edit` | Capture Studio | `Esc`, `Ctrl+Z`, `Ctrl+Y`, `Ctrl+S`, `Ctrl+C` | `Shell/Capture/CaptureStudioWindow.xaml.cs` | Standard annotation undo/redo/save/copy bindings while focused. |
| `local.quick_preview.nav` | Quick Preview Window | `Space`, `Esc`, `Left`/`Right`, `+`/`-`, `0` | `Shell/QuickPreview/QuickPreviewWindow.xaml.cs` | Standard preview close, sibling navigation, and zoom controls while focused. |
| `local.theme_studio.undo` | Theme Studio | `Ctrl+Z`, `Ctrl+Y`, `Enter`/`Space` | `Shell/SettingsUi/ThemeStudioView.xaml.cs` | Standard editor undo/redo and control activation inside Settings Theme Studio. |
| `local.windows.escape` | Overlay & Tool Windows | `Esc` | `Shell/*/Window_PreviewKeyDown` | Universal safe escape/dismiss across Settings *(yields while recording a shortcut chord)*, Dynamic Core, Control Center, Downloads, Lyrics, Notifications, PiP, Recorder, Region Selector, and Workspaces. |

## 7. OS Probe, Sandbox Honesty & Runtime Suppression Evidence

- **Disposable Win32 Probe (`Win32DisposableHotkeyProbe`):** Dedicated hidden `HwndSource`, isolated probe ID `0x49FE`, immediately calls `UnregisterHotKey` ONLY on its own successful registration.
- **Sandbox Verification (`V3.0.32`, `V3.0.36`, `V3.0.39`, `V3.0.40 PASS`; `GlobalHotkeyService UNAVAILABLE`):**
  - Inside the current sandbox environment, Win32 `RegisterHotKey` returns error `5 (ERROR_ACCESS_DENIED)`.
  - `ShortcutConflictEvaluator` surfaces `ShortcutSeverity.Unavailable` honestly (even when AltGr/layout `Risky` notes are also present) without claiming `Clean` or `Occupied`.
- **Runtime Per-App, Hook-Failure, Occupied-Restore & Gaming Suppression (`V3.0.36`, `V3.0.38`, `V3.0.39 PASS`):**
  - Default OFF: `0` app rules, `SuppressGlobalHotkeysInGamingMode = false`, `0` `SetWinEventHook` hooks installed.
  - Hook-start failure safe degradation: if `SetWinEventHook` fails, coordinator reports `IsForegroundHookFailed = true` and refuses to strand hotkeys suspended for per-app rules (Gaming Mode suppression still operates safely).
  - Occupied `1409` restore failure: if an external app claims a released key while IK4RUS has it suspended, `SlotRestoreFailed` fires (notifying user in TR/EN), `FailedRestoreSlotIds` tracks it, and `RetryFailedRestores()` re-registers cleanly once available.
  - Per-app rules support independent Enable/Disable, Pointer Trigger suppression (`SuspendPointerTriggers`), and optional Smart Profile binding (`BoundProfileId` integrated with `ProfileService.TryActivateAutomatic` / `RestoreAfterAutomaticTrigger`).
- **Interactive Live Windows 11 Verification Remaining:** See [LIVE_TEST_PENDING.md](LIVE_TEST_PENDING.md) items #17–#19.
