using IK4RUS.Desktop.Core.Corners;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Spotlight;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Core.Hotkeys;

public enum ShortcutScopeKind
{
    GlobalHotkey,
    ExplorerScoped,
    MousePointerTrigger,
    ModuleLocal
}

public enum ShortcutCategory
{
    CoreAndShell,
    Productivity,
    MediaAndCapture,
    WindowsAndWorkspaces,
    PointerAndMouse,
    ModuleLocalNavigation
}

public enum ShortcutSeverity
{
    Clean,
    Risky,
    Conflict,
    Unavailable
}

public sealed record ShortcutDescriptor(
    string Id,
    string ModuleName,
    string TitleTr,
    string TitleEn,
    ShortcutCategory Category,
    ShortcutScopeKind Scope,
    bool IsEditable,
    bool IsEnabled,
    string DefaultChordText,
    string CurrentChordText,
    ShortcutChord NormalizedChord,
    string CallSiteHint,
    string ScopeNotesTr,
    string ScopeNotesEn);

public sealed record ShortcutRiskNote(
    ShortcutSeverity Severity,
    string Ecosystem,
    string MessageTr,
    string MessageEn);

public sealed record ShortcutAlternativeSuggestion(
    ShortcutChord Chord,
    HotkeyProbeOutcome ProbeOutcome,
    bool AppLocalConflictsUnknown,
    string RationaleTr,
    string RationaleEn);

public sealed record ShortcutEvaluationResult(
    ShortcutDescriptor Descriptor,
    ShortcutSeverity Severity,
    IReadOnlyList<string> InternalConflictIds,
    IReadOnlyList<ShortcutRiskNote> RiskNotes,
    LayoutCompatibilityNote LayoutNote,
    HotkeyProbeResult? OsProbeResult,
    bool AppLocalConflictsUnknown);

public sealed record MouseArbitrationFinding(
    string Id,
    ShortcutSeverity Severity,
    string ModulesInvolved,
    string TriggerSummary,
    string DetailTr,
    string DetailEn);

/// <summary>
/// Canonical shared catalog of EVERY DEV.7 shortcut, mouse trigger, Explorer trigger, and module-local binding,
/// plus conflict/risk evaluator, Windows/app compatibility database, safe alternative suggester,
/// and shared mouse trigger arbitration analyzer.
/// </summary>
public static class ShortcutCatalogFactory
{
    public sealed record GlobalShortcutSlot(
        string Id,
        string ModuleName,
        string TitleTr,
        string TitleEn,
        ShortcutCategory Category,
        string DefaultModifiers,
        string DefaultKey,
        string CallSiteHint,
        Func<AppSettings, string> GetModifiers,
        Func<AppSettings, string> GetKey,
        Action<AppSettings, string, string> SetBinding,
        Func<AppSettings, bool> IsModuleEnabled);

    public static IReadOnlyList<GlobalShortcutSlot> GlobalSlots { get; } =
    [
        new("global.command_space", "Command Space", "Command Space Aç/Kapat", "Toggle Command Space",
            ShortcutCategory.CoreAndShell, "Alt", "Space", "App.xaml.cs / GlobalHotkeyService.CommandSpaceHotkeyId",
            s => s.CommandSpaceModifiers, s => s.CommandSpaceKey,
            (s, m, k) => { s.CommandSpaceModifiers = m; s.CommandSpaceKey = k; },
            _ => true),

        new("global.reposition_core", "Dynamic Core", "Dynamic Core Monitör Değiştir", "Cycle Dynamic Core Monitor",
            ShortcutCategory.CoreAndShell, "Alt+Shift", "R", "App.xaml.cs / GlobalHotkeyService.RepositionCoreHotkeyId",
            s => s.RepositionModifiers, s => s.RepositionKey,
            (s, m, k) => { s.RepositionModifiers = m; s.RepositionKey = k; },
            s => s.ShowDynamicCore),

        new("global.control_center", "Control Center", "Denetim Merkezi Aç/Kapat", "Toggle Control Center",
            ShortcutCategory.CoreAndShell, "Ctrl+Alt", "Space", "App.xaml.cs / GlobalHotkeyService.ControlCenterHotkeyId",
            s => s.ControlCenterModifiers, s => s.ControlCenterKey,
            (s, m, k) => { s.ControlCenterModifiers = m; s.ControlCenterKey = k; },
            _ => true),

        new("global.shelf", "IK4RUS Shelf", "Shelf Rafını Aç/Kapat", "Toggle IK4RUS Shelf",
            ShortcutCategory.Productivity, "Alt+Shift", "S", "App.xaml.cs / GlobalHotkeyService.ShelfHotkeyId",
            s => s.ShelfModifiers, s => s.ShelfKey,
            (s, m, k) => { s.ShelfModifiers = m; s.ShelfKey = k; },
            s => s.EnableShelfModule),

        new("global.clipboard", "IK4RUS Clipboard", "Pano Geçmişini Aç/Kapat", "Toggle Clipboard Window",
            ShortcutCategory.Productivity, "Alt", "V", "App.xaml.cs / GlobalHotkeyService.ClipboardHotkeyId",
            s => s.ClipboardModifiers, s => s.ClipboardKey,
            (s, m, k) => { s.ClipboardModifiers = m; s.ClipboardKey = k; },
            _ => true),

        new("global.workspaces", "Workspaces", "Çalışma Alanlarını Aç/Kapat", "Toggle Workspaces",
            ShortcutCategory.WindowsAndWorkspaces, "Alt+Shift", "W", "App.xaml.cs / GlobalHotkeyService.WorkspacesHotkeyId",
            s => s.WorkspacesModifiers, s => s.WorkspacesKey,
            (s, m, k) => { s.WorkspacesModifiers = m; s.WorkspacesKey = k; },
            s => s.EnableWorkspacesModule),

        new("global.canvas_edit", "Desktop Canvas", "Masaüstü Widget Düzenleme Modu", "Toggle Desktop Canvas Edit Mode",
            ShortcutCategory.WindowsAndWorkspaces, "Alt+Shift", "E", "App.xaml.cs / GlobalHotkeyService.CanvasEditHotkeyId",
            s => s.CanvasEditModifiers, s => s.CanvasEditKey,
            (s, m, k) => { s.CanvasEditModifiers = m; s.CanvasEditKey = k; },
            s => s.EnableDesktopCanvas),

        new("global.app_switcher", "App Switcher 2.0", "App Switcher 2.0 Aç/Kapat", "Toggle App Switcher 2.0",
            ShortcutCategory.WindowsAndWorkspaces, "Alt+Shift", "Q", "App.xaml.cs / GlobalHotkeyService.AppSwitcherHotkeyId",
            s => s.AppSwitcherModifiers, s => s.AppSwitcherKey,
            (s, m, k) => { s.AppSwitcherModifiers = m; s.AppSwitcherKey = k; },
            s => s.EnableAppSwitcher),

        new("global.universal_pip", "Universal PiP", "Universal PiP Başlat", "Launch Universal PiP",
            ShortcutCategory.WindowsAndWorkspaces, "Alt+Shift", "P", "App.xaml.cs / GlobalHotkeyService.UniversalPipHotkeyId",
            s => s.PipModifiers, s => s.PipKey,
            (s, m, k) => { s.PipModifiers = m; s.PipKey = k; },
            s => s.EnableUniversalPip),

        new("global.capture_studio", "Capture Studio", "Ekran Yakalama Stüdyosu", "Open Screen Capture Studio",
            ShortcutCategory.MediaAndCapture, "Alt+Shift", "X", "App.xaml.cs / GlobalHotkeyService.ScreenCaptureHotkeyId",
            s => s.CaptureModifiers, s => s.CaptureKey,
            (s, m, k) => { s.CaptureModifiers = m; s.CaptureKey = k; },
            s => s.EnableScreenCaptureStudio),

        new("global.instant_replay", "Instant Replay", "Anlık Tekrar Kaydet", "Save Instant Replay Clip",
            ShortcutCategory.MediaAndCapture, "Alt+Shift", "F10", "App.xaml.cs / GlobalHotkeyService.InstantReplaySaveHotkeyId",
            s => s.InstantReplayModifiers, s => s.InstantReplayKey,
            (s, m, k) => { s.InstantReplayModifiers = m; s.InstantReplayKey = k; },
            s => s.EnableScreenRecorder && s.EnableInstantReplay),

        new("global.notification_hub", "Notification Hub", "Bildirim Merkezi Aç/Kapat", "Toggle Notification Hub",
            ShortcutCategory.CoreAndShell, "Alt+Shift", "N", "App.xaml.cs / GlobalHotkeyService.NotificationHubHotkeyId",
            s => s.NotificationHubModifiers, s => s.NotificationHubKey,
            (s, m, k) => { s.NotificationHubModifiers = m; s.NotificationHubKey = k; },
            s => s.EnableNotificationHub),

        new("global.window_peek", "Window Peek", "Window Peek Döngüsü", "Cycle Window Peek",
            ShortcutCategory.WindowsAndWorkspaces, "Alt+Shift", "K", "App.xaml.cs / GlobalHotkeyService.WindowPeekHotkeyId",
            s => s.WindowPeekModifiers, s => s.WindowPeekKey,
            (s, m, k) => { s.WindowPeekModifiers = m; s.WindowPeekKey = k; },
            s => s.EnableWindowPeek)
    ];

    public static GlobalShortcutSlot? FindGlobalSlot(string id) =>
        GlobalSlots.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static bool IsGlobalShortcutEnabled(AppSettings settings, GlobalShortcutSlot slot)
    {
        if (!slot.IsModuleEnabled(settings)) return false;
        if (settings.DisabledGlobalShortcutIds is not null &&
            settings.DisabledGlobalShortcutIds.Contains(slot.Id))
            return false;
        string mods = slot.GetModifiers(settings);
        string key = slot.GetKey(settings);
        return !string.IsNullOrWhiteSpace(key) || !string.IsNullOrWhiteSpace(mods);
    }

    public static void ResetGlobalSlotToDefault(AppSettings settings, string slotId)
    {
        var slot = FindGlobalSlot(slotId);
        if (slot is null) return;
        slot.SetBinding(settings, slot.DefaultModifiers, slot.DefaultKey);
        settings.DisabledGlobalShortcutIds?.Remove(slot.Id);
    }

    public static void ResetAllGlobalSlotsToDefaults(AppSettings settings)
    {
        foreach (var slot in GlobalSlots)
        {
            slot.SetBinding(settings, slot.DefaultModifiers, slot.DefaultKey);
        }
        settings.DisabledGlobalShortcutIds?.Clear();
    }

    public static IReadOnlyList<ShortcutDescriptor> BuildCanonicalCatalog(
        AppSettings settings,
        QuickWheelService? quickWheel = null,
        MouseGestureService? mouseGestures = null,
        SmartCornersService? smartCorners = null,
        SpotlightCursorService? spotlightCursor = null)
    {
        var list = new List<ShortcutDescriptor>(48);

        // 1. All 13 Win32 RegisterHotKey global shortcuts
        foreach (var slot in GlobalSlots)
        {
            string mods = slot.GetModifiers(settings);
            string key = slot.GetKey(settings);
            bool parsed = ShortcutChord.TryParse(mods, key, out var chord);
            string currentText = parsed && !chord.IsEmpty
                ? chord.DisplayLabel
                : (string.IsNullOrWhiteSpace(key) ? string.Empty : $"{mods}+{key}".Trim('+'));

            bool enabled = IsGlobalShortcutEnabled(settings, slot) && !chord.IsEmpty;
            list.Add(new ShortcutDescriptor(
                Id: slot.Id,
                ModuleName: slot.ModuleName,
                TitleTr: slot.TitleTr,
                TitleEn: slot.TitleEn,
                Category: slot.Category,
                Scope: ShortcutScopeKind.GlobalHotkey,
                IsEditable: true,
                IsEnabled: enabled,
                DefaultChordText: $"{slot.DefaultModifiers}+{slot.DefaultKey}",
                CurrentChordText: currentText,
                NormalizedChord: parsed ? chord : ShortcutChord.Empty,
                CallSiteHint: slot.CallSiteHint,
                ScopeNotesTr: "Win32 RegisterHotKey ile küresel çalışır.",
                ScopeNotesEn: "Global via Win32 RegisterHotKey."));
        }

        // 2. Explorer-scoped Quick Preview trigger
        ShortcutChord.TryParse("", "Space", out var spaceChord);
        list.Add(new ShortcutDescriptor(
            Id: "explorer.quick_preview",
            ModuleName: "Quick Preview",
            TitleTr: "Explorer Seçili Dosya Önizleme",
            TitleEn: "Explorer Selected File Quick Preview",
            Category: ShortcutCategory.Productivity,
            Scope: ShortcutScopeKind.ExplorerScoped,
            IsEditable: false,
            IsEnabled: settings.EnableQuickPreview,
            DefaultChordText: "Space (Explorer)",
            CurrentChordText: "Space (Explorer)",
            NormalizedChord: spaceChord,
            CallSiteHint: "Core/QuickPreview/QuickPreviewService.cs (ExplorerQuickPreviewMonitor WH_KEYBOARD_LL)",
            ScopeNotesTr: "Yalnızca File Explorer (CabinetWClass/ExploreWClass) dosya listesinde, metin girişi dışındayken pasif dinler; Space tuşunu asla yutmaz.",
            ScopeNotesEn: "Passively observes Space only inside File Explorer file views (never in rename/search/text controls and never swallows Space)."));

        // 3. Shared Pointer & Mouse triggers (4 V3 features + Dynamic Core mouse controls)
        string qwTrigger = quickWheel?.GetConfig().ActivationTrigger.ToString() ?? settings.QuickWheelActivationTrigger;
        list.Add(new ShortcutDescriptor(
            Id: "mouse.quick_wheel",
            ModuleName: "Quick Wheel",
            TitleTr: "Quick Wheel Radyal Menü Tetikleyici",
            TitleEn: "Quick Wheel Radial Menu Trigger",
            Category: ShortcutCategory.PointerAndMouse,
            Scope: ShortcutScopeKind.MousePointerTrigger,
            IsEditable: false,
            IsEnabled: quickWheel?.IsEnabled ?? settings.EnableQuickWheel,
            DefaultChordText: "MiddleButtonHold (180ms)",
            CurrentChordText: $"{qwTrigger} ({quickWheel?.GetConfig().HoldThresholdMs ?? 180}ms)",
            NormalizedChord: ShortcutChord.Empty,
            CallSiteHint: "Core/Input/SharedPointerCoordinator.cs + Core/QuickWheel/QuickWheelService.cs",
            ScopeNotesTr: "Paylaşımlı WH_MOUSE_LL fare koordinatörü (varsayılan KAPALI); tam ekran ve Gaming Mode'da duraklatılır.",
            ScopeNotesEn: "Shared WH_MOUSE_LL pointer coordinator (OFF by default); suppressed in fullscreen and Gaming Mode."));

        string mgTrigger = mouseGestures?.ActivationTrigger.ToString() ?? nameof(GestureActivationTrigger.RightButtonHold);
        int mgCount = mouseGestures?.GetBindings().Count(b => b.Enabled) ?? 5;
        list.Add(new ShortcutDescriptor(
            Id: "mouse.gestures",
            ModuleName: "Mouse Gestures",
            TitleTr: $"Fare Hareketleri ({mgCount} desen: U, D, L, R, U-R)",
            TitleEn: $"Mouse Gestures ({mgCount} patterns: U, D, L, R, U-R)",
            Category: ShortcutCategory.PointerAndMouse,
            Scope: ShortcutScopeKind.MousePointerTrigger,
            IsEditable: false,
            IsEnabled: mouseGestures?.IsEnabled ?? settings.EnableMouseGestures,
            DefaultChordText: "RightButtonHold (U/D/L/R/U-R)",
            CurrentChordText: $"{mgTrigger} ({mgCount} active)",
            NormalizedChord: ShortcutChord.Empty,
            CallSiteHint: "Core/Input/SharedPointerCoordinator.cs + Core/Gestures/MouseGestureEngine.cs",
            ScopeNotesTr: "Hızlı sağ tık bağlam menüsünü korur; yalnızca eşik üstü çizimlerde eşleşen hareket çalışır.",
            ScopeNotesEn: "Preserves quick right-click context menus; only fires on recognized strokes above min segment threshold."));

        int scDwell = smartCorners?.GetConfig().DwellMs ?? 280;
        list.Add(new ShortcutDescriptor(
            Id: "mouse.smart_corners",
            ModuleName: "Smart Corners",
            TitleTr: "Akıllı Köşeler (TL/TR/BL/BR Bekleme)",
            TitleEn: "Smart Corners (TL/TR/BL/BR Dwell)",
            Category: ShortcutCategory.PointerAndMouse,
            Scope: ShortcutScopeKind.MousePointerTrigger,
            IsEditable: false,
            IsEnabled: smartCorners?.IsEnabled ?? settings.EnableSmartCorners,
            DefaultChordText: "4 Corners (280ms dwell, seam-guard)",
            CurrentChordText: $"4 Corners ({scDwell}ms dwell)",
            NormalizedChord: ShortcutChord.Empty,
            CallSiteHint: "Core/Input/SharedPointerCoordinator.cs + Core/Corners/SmartCornersService.cs",
            ScopeNotesTr: "Sürükleme sırasında devre dışı kalır ve çoklu monitör ortak kenar korumasına sahiptir.",
            ScopeNotesEn: "Yields during drag operations and guards shared multi-monitor seams."));

        string spotSens = spotlightCursor?.GetConfig().Sensitivity.ToString() ?? nameof(ShakeSensitivity.Normal);
        list.Add(new ShortcutDescriptor(
            Id: "mouse.spotlight_cursor",
            ModuleName: "Spotlight Cursor",
            TitleTr: "İmleç Vurgulama (Hızlı Fare Sallama)",
            TitleEn: "Spotlight Cursor (Rapid Mouse Shake)",
            Category: ShortcutCategory.PointerAndMouse,
            Scope: ShortcutScopeKind.MousePointerTrigger,
            IsEditable: false,
            IsEnabled: spotlightCursor?.IsEnabled ?? settings.EnableSpotlightCursor,
            DefaultChordText: "Rapid Shake (Normal)",
            CurrentChordText: $"Rapid Shake ({spotSens})",
            NormalizedChord: ShortcutChord.Empty,
            CallSiteHint: "Core/Input/SharedPointerCoordinator.cs + Core/Cursor/SpotlightCursorService.cs",
            ScopeNotesTr: "Tıklama/sürükleme sırasında tetiklenmez; hiçbir fare girişini yutmaz.",
            ScopeNotesEn: "Never triggers while dragging/holding buttons and never consumes pointer inputs."));

        list.Add(new ShortcutDescriptor(
            Id: "mouse.dynamic_core",
            ModuleName: "Dynamic Core",
            TitleTr: "Dynamic Core Fare Eylemleri (Tekerlek/Orta/Sağ/Çift Tık)",
            TitleEn: "Dynamic Core Mouse Actions (Wheel/Middle/Right/Double-Click)",
            Category: ShortcutCategory.PointerAndMouse,
            Scope: ShortcutScopeKind.MousePointerTrigger,
            IsEditable: false,
            IsEnabled: settings.ShowDynamicCore,
            DefaultChordText: "Wheel:Volume · Mid:PlayPause · R:Menu · 2xL:CmdSpace",
            CurrentChordText: $"Wheel:{settings.DynamicCoreWheelAction} · Mid:{settings.DynamicCoreMiddleClickAction} · R:{settings.DynamicCoreRightClickAction} · 2xL:{settings.DynamicCoreDoubleClickAction}",
            NormalizedChord: ShortcutChord.Empty,
            CallSiteHint: "Shell/DynamicCore/DynamicCoreWindow.xaml.cs",
            ScopeNotesTr: "Yalnızca Dynamic Core yüzeyi üzerindeyken çalışır; sistem genelini etkilemez.",
            ScopeNotesEn: "Scoped strictly to the Dynamic Core pill surface; never intercepts clicks outside it."));

        // 4. Module-Local / Window-Local Shortcuts (read-only documented catalog)
        AddModuleLocal(list, "local.command_space.nav", "Command Space", "Gezinme & Çalıştırma", "Navigation & Execute",
            "Esc · Enter · Tab/Shift+Tab · Arrows", "Shell/CommandSpace/CommandSpaceWindow.xaml.cs:741");
        AddModuleLocal(list, "local.command_space.favorite", "Command Space", "Favoriye Ekle / Çıkar", "Toggle Favorite",
            "Ctrl+D", "Shell/CommandSpace/CommandSpaceWindow.xaml.cs:800");
        AddModuleLocal(list, "local.command_space.copy_path", "Command Space", "Yolu Kopyala", "Copy Path",
            "Ctrl+Shift+C", "Shell/CommandSpace/CommandSpaceWindow.xaml.cs:813");
        AddModuleLocal(list, "local.command_space.open_folder", "Command Space", "Klasörde Aç", "Open Containing Folder",
            "Ctrl+Shift+O", "Shell/CommandSpace/CommandSpaceWindow.xaml.cs:823");

        AddModuleLocal(list, "local.canvas.edit", "Desktop Canvas (Edit Mode)", "Widget Düzenleme Kısayolları", "Widget Editing Shortcuts",
            "Esc · Del · Ctrl+Z/Y/C/V/D/G · Ctrl+Shift+G/H/V", "Shell/DesktopCanvas/DesktopCanvasWindow.cs:755");

        AddModuleLocal(list, "local.switcher.nav", "App Switcher 2.0", "Pencere Seçme & İşlemler", "Window Navigation & Actions",
            "Esc · Enter · Tab/Shift+Tab · Up/Down · Ctrl+M/N/P/W · Del", "Shell/Switcher/AppSwitcherWindow.xaml.cs:651");

        AddModuleLocal(list, "local.clipboard.nav", "IK4RUS Clipboard", "Pano Seçimi, Düz Metin & Snippet", "Select, Plain Paste & Snippet",
            "Esc · Up/Down · Enter · Ctrl+Enter · Ctrl+Shift+S", "Shell/Clipboard/ClipboardWindow.xaml.cs:375");

        AddModuleLocal(list, "local.shelf.nav", "IK4RUS Shelf", "Tümünü Seç, Kaldır, Kapat", "Select All, Remove, Close",
            "Esc · Ctrl+A · Delete", "Shell/Shelf/ShelfWindow.xaml.cs:383");

        AddModuleLocal(list, "local.capture.edit", "Capture Studio", "Geri Al, Yinele, Kaydet, Kopyala", "Undo, Redo, Save, Copy",
            "Esc · Ctrl+Z · Ctrl+Y · Ctrl+S · Ctrl+C", "Shell/Capture/CaptureStudioWindow.xaml.cs:523");

        AddModuleLocal(list, "local.quick_preview.nav", "Quick Preview Window", "Kapat, Gezin, Yakınlaştır", "Close, Navigate, Zoom",
            "Space · Esc · Left/Right · +/- · 0", "Shell/QuickPreview/QuickPreviewWindow.xaml.cs:571");

        AddModuleLocal(list, "local.theme_studio.undo", "Theme Studio", "Tema Düzenleyici Geri Al / Yinele", "Theme Editor Undo / Redo",
            "Ctrl+Z · Ctrl+Y · Enter/Space", "Shell/SettingsUi/ThemeStudioView.xaml.cs:984");

        AddModuleLocal(list, "local.windows.escape", "Overlay & Tool Windows", "Pencereyi Kapat / Daralt", "Close / Collapse Window",
            "Esc (Settings, Core, ControlCenter, Downloads, Lyrics, Notifications, PiP, Recorder, RegionSelector, Workspaces)",
            "Shell/*/Window_PreviewKeyDown");

        return list;
    }

    private static void AddModuleLocal(
        List<ShortcutDescriptor> list,
        string id,
        string module,
        string titleTr,
        string titleEn,
        string keys,
        string callSite)
    {
        list.Add(new ShortcutDescriptor(
            Id: id,
            ModuleName: module,
            TitleTr: titleTr,
            TitleEn: titleEn,
            Category: ShortcutCategory.ModuleLocalNavigation,
            Scope: ShortcutScopeKind.ModuleLocal,
            IsEditable: false,
            IsEnabled: true,
            DefaultChordText: keys,
            CurrentChordText: keys,
            NormalizedChord: ShortcutChord.Empty,
            CallSiteHint: callSite,
            ScopeNotesTr: "Yalnızca ilgili IK4RUS penceresi odaktayken çalışır; küresel kısayollarla çakışmaz.",
            ScopeNotesEn: "Active only while this IK4RUS window has focus; does not register globally."));
    }
}

/// <summary>
/// Evaluates internal IK4RUS conflicts, Windows reserved combos, known third-party ecosystem risks,
/// keyboard layout (TR-Q / TR-F / EN / AltGr) semantics, and optional live RegisterHotKey availability probes.
/// </summary>
public static class ShortcutConflictEvaluator
{
    private sealed record KnownComboRule(
        ShortcutSeverity Severity,
        string Ecosystem,
        string MessageTr,
        string MessageEn);

    // Hard-reserved Windows OS combinations that IK4RUS MUST refuse or mark Conflict (Red)
    private static readonly Dictionary<string, KnownComboRule> HardReservedWindowsCombos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ALT+TAB"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows pencere değiştirici (Alt+Tab) korunur ve asla ele geçirilmez.", "Windows task switcher (Alt+Tab) is always preserved and refused."),
        ["ALT+SHIFT+TAB"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows ters pencere değiştirici (Alt+Shift+Tab) korunur.", "Windows reverse task switcher (Alt+Shift+Tab) is reserved."),
        ["CTRL+ALT+DELETE"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Güvenli Dikkat Dizisi (SAS) çekirdek düzeyinde rezervedir.", "Windows Secure Attention Sequence (SAS) is kernel-reserved."),
        ["CTRL+SHIFT+ESCAPE"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Görev Yöneticisi (Ctrl+Shift+Esc) sistem kısayoludur.", "Windows Task Manager (Ctrl+Shift+Esc) is system-reserved."),
        ["ALT+F4"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows aktif pencereyi kapatma (Alt+F4) rezervedir.", "Windows close active window (Alt+F4) is reserved."),
        ["ALT+ESCAPE"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows pencere döngüsü (Alt+Esc) sistem rezervedir.", "Windows window cycle (Alt+Esc) is system-reserved."),
        ["CTRL+ESCAPE"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Başlat menüsü (Ctrl+Esc) sistem rezervedir.", "Windows Start menu (Ctrl+Esc) is system-reserved."),
        ["WIN+L"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows oturum kilitleme (Win+L) sistem rezervedir.", "Windows lock workstation (Win+L) is system-reserved."),
        ["WIN+D"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Masaüstünü Göster (Win+D) sistem rezervedir.", "Windows Show Desktop (Win+D) is system-reserved."),
        ["WIN+E"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Dosya Gezgini (Win+E) sistem rezervedir.", "Windows File Explorer (Win+E) is system-reserved."),
        ["WIN+R"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Çalıştır (Win+R) sistem rezervedir.", "Windows Run dialog (Win+R) is system-reserved."),
        ["WIN+V"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Pano Geçmişi (Win+V) sistem rezervedir.", "Windows Clipboard History (Win+V) is system-reserved."),
        ["WIN+TAB"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Görev Görünümü (Win+Tab) sistem rezervedir.", "Windows Task View (Win+Tab) is system-reserved."),
        ["WIN+G"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Game Bar (Win+G) sistem rezervedir.", "Windows Game Bar (Win+G) is system-reserved."),
        ["WIN+X"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Hızlı Bağlantı Menüsü (Win+X) sistem rezervedir.", "Windows Quick Link menu (Win+X) is system-reserved."),
        ["WIN+I"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Ayarlar (Win+I) sistem rezervedir.", "Windows Settings (Win+I) is system-reserved."),
        ["WIN+SPACE"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows klavye düzeni değiştirme (Win+Space) sistem rezervedir.", "Windows input language switch (Win+Space) is system-reserved."),
        ["WIN+SHIFT+S"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Ekran Alıntısı Aracı (Win+Shift+S) sistem rezervedir.", "Windows Snipping Tool (Win+Shift+S) is system-reserved."),
        ["WIN+LEFT"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Snap (Win+Sol) sistem rezervedir.", "Windows Snap (Win+Left) is system-reserved."),
        ["WIN+RIGHT"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Snap (Win+Sağ) sistem rezervedir.", "Windows Snap (Win+Right) is system-reserved."),
        ["WIN+UP"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Snap (Win+Yukarı) sistem rezervedir.", "Windows Snap (Win+Up) is system-reserved."),
        ["WIN+DOWN"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows Snap (Win+Aşağı) sistem rezervedir.", "Windows Snap (Win+Down) is system-reserved."),
        ["PRINTSCREEN"] = new(ShortcutSeverity.Conflict, "Windows OS", "Windows PrintScreen ekran yakalama kısayoludur.", "Windows PrintScreen capture shortcut.")
    };

    // Known high-collision OS & common ecosystem risks (Yellow Risky — NOT falsely claiming live external app scan!)
    private static readonly Dictionary<string, KnownComboRule[]> KnownEcosystemRisks = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ALT+SPACE"] =
        [
            new(ShortcutSeverity.Risky, "Windows / PowerToys",
                "Windows pencere sistem menüsü (Alt+Space) ve PowerToys Run / Command Palette ile sık çakışır.",
                "Commonly collides with Windows window system menu (Alt+Space) and PowerToys Run / Command Palette.")
        ],
        ["CTRL+ALT+SPACE"] =
        [
            new(ShortcutSeverity.Risky, "Windows IME / PowerToys / JetBrains",
                "Windows IME/AltGr+Space, bazı PowerToys ve IDE komutlarıyla çakışabilir.",
                "May collide with Windows IME/AltGr+Space and some PowerToys or IDE bindings.")
        ],
        ["ALT+V"] =
        [
            new(ShortcutSeverity.Risky, "VS Code / Office / Win32 Apps",
                "VS Code, Office ve klasik Win32 uygulamalarında 'View / Görünüm' menü anımsatıcısıdır (Alt+V).",
                "Standard 'View' menu mnemonic (Alt+V) in VS Code, Office, and classic Win32 apps.")
        ],
        ["ALT+F"] =
        [
            new(ShortcutSeverity.Risky, "Win32 / VS Code / Browsers",
                "Standart 'File / Dosya' menü anımsatıcısıdır.",
                "Standard 'File' menu mnemonic across desktop apps.")
        ],
        ["ALT+E"] =
        [
            new(ShortcutSeverity.Risky, "Win32 / VS Code / Browsers",
                "Standart 'Edit / Düzenle' menü anımsatıcısıdır.",
                "Standard 'Edit' menu mnemonic across desktop apps.")
        ],
        ["ALT+D"] =
        [
            new(ShortcutSeverity.Risky, "Browsers / File Explorer",
                "Chrome, Edge, Firefox ve Dosya Gezgini'nde adres çubuğuna odaklanır.",
                "Focuses the address bar in Chrome, Edge, Firefox, and File Explorer.")
        ],
        ["ALT+Z"] =
        [
            new(ShortcutSeverity.Risky, "NVIDIA GeForce / VS Code",
                "NVIDIA Overlay (Alt+Z) ve VS Code Word Wrap (Alt+Z) ile çakışır.",
                "Collides with NVIDIA Overlay (Alt+Z) and VS Code Word Wrap (Alt+Z).")
        ],
        ["ALT+R"] =
        [
            new(ShortcutSeverity.Risky, "AMD Adrenalin / NVIDIA / VS Code",
                "AMD Adrenalin / NVIDIA performans katmanı (Alt+R) ile çakışabilir.",
                "Commonly used by AMD Adrenalin / NVIDIA performance overlay (Alt+R).")
        ],
        ["ALT+SHIFT+F"] =
        [
            new(ShortcutSeverity.Risky, "VS Code",
                "VS Code varsayılan 'Format Document' kısayoludur.",
                "VS Code default 'Format Document' shortcut.")
        ],
        ["ALT+SHIFT+O"] =
        [
            new(ShortcutSeverity.Risky, "VS Code",
                "VS Code varsayılan 'Organize Imports' kısayoludur.",
                "VS Code default 'Organize Imports' shortcut.")
        ],
        ["ALT+SHIFT+I"] =
        [
            new(ShortcutSeverity.Risky, "Chrome / Edge / VS Code",
                "Tarayıcılarda geri bildirim ve VS Code çoklu imleç (Add Cursor to Line Ends) kısayoludur.",
                "Used by Chrome/Edge feedback dialog and VS Code 'Add Cursor to Line Ends'.")
        ],
        ["ALT+SHIFT+A"] =
        [
            new(ShortcutSeverity.Risky, "VS Code",
                "VS Code blok yorum satırı (Toggle Block Comment) kısayoludur.",
                "VS Code 'Toggle Block Comment' shortcut.")
        ],
        ["ALT+SHIFT+R"] =
        [
            new(ShortcutSeverity.Risky, "VS Code / Games",
                "VS Code 'Reveal in File Explorer' (Alt+Shift+R) ve bazı oyun katmanlarıyla çakışabilir.",
                "May collide with VS Code 'Reveal in File Explorer' (Alt+Shift+R) or game overlays.")
        ],
        ["ALT+SHIFT+W"] =
        [
            new(ShortcutSeverity.Risky, "VS Code Extensions / Games",
                "Bazı VS Code eklentileri (Emmet wrap) ve oyun içi sprint/yürüme tuşlarıyla (Alt+Shift+W) çakışabilir; oyunlarda Gaming Mode önerilir.",
                "May collide with VS Code extensions and in-game movement/sprint combos (Alt+Shift+W); Gaming Mode recommended.")
        ],
        ["ALT+SHIFT+S"] =
        [
            new(ShortcutSeverity.Risky, "Games / Editors",
                "Oyunlarda Alt+Shift+S (hareket/eğilme) çakışabilir; Windows dil çubuğu (Alt+Shift) ile yakın temas.",
                "Can overlap with in-game movement (Alt+Shift+S) and Windows Alt+Shift input language switch.")
        ],
        ["ALT+SHIFT+Q"] =
        [
            new(ShortcutSeverity.Risky, "Games / Windows Alt+Shift",
                "Windows klavye dili geçişi (Alt+Shift) etkinse nadir etkileşim olabilir; oyunlarda Gaming Mode önerilir.",
                "Minor proximity to Windows Alt+Shift layout toggle; Gaming Mode recommended for full-screen games.")
        ],
        ["ALT+SHIFT+F10"] =
        [
            new(ShortcutSeverity.Risky, "NVIDIA ShadowPlay / Visual Studio",
                "Visual Studio akıllı etiket/eylem (Alt+Shift+F10) ve NVIDIA Instant Replay (Alt+F10) ile yakındır.",
                "Used by Visual Studio smart tag menu (Alt+Shift+F10) and adjacent to NVIDIA Instant Replay (Alt+F10).")
        ],
        ["SHIFT+TAB"] =
        [
            new(ShortcutSeverity.Risky, "Steam Overlay / UI Navigation",
                "Steam Oyun İçi Arayüzü (Shift+Tab) ve standart geri sekme gezinmesidir.",
                "Steam In-Game Overlay (Shift+Tab) and standard reverse Tab navigation.")
        ],
        ["CTRL+SHIFT+M"] =
        [
            new(ShortcutSeverity.Risky, "Discord / VS Code / Browsers",
                "Discord mikrofon sessize alma, VS Code Problems paneli ve Chrome profil değiştiricisidir.",
                "Used by Discord toggle mute, VS Code Problems panel, and Chrome profile switcher.")
        ],
        ["CTRL+SHIFT+D"] =
        [
            new(ShortcutSeverity.Risky, "Discord / Browsers / VS Code",
                "Discord sağırlaştırma (Deafen), tarayıcı tüm sekmeleri yer imine ekleme ve VS Code Run/Debug kısayoludur.",
                "Used by Discord toggle deafen, browser bookmark-all-tabs, and VS Code Run/Debug.")
        ],
        ["WIN+SHIFT+T"] =
        [
            new(ShortcutSeverity.Risky, "PowerToys",
                "PowerToys Text Extractor (Win+Shift+T) ile çakışır.",
                "Collides with PowerToys Text Extractor (Win+Shift+T).")
        ],
        ["WIN+SHIFT+C"] =
        [
            new(ShortcutSeverity.Risky, "PowerToys",
                "PowerToys Color Picker (Win+Shift+C) ile çakışır.",
                "Collides with PowerToys Color Picker (Win+Shift+C).")
        ]
    };

    public static bool IsHardReservedWindowsCombo(ShortcutChord chord) =>
        !chord.IsEmpty && HardReservedWindowsCombos.ContainsKey(chord.NormalizedId);

    public static IReadOnlyList<ShortcutEvaluationResult> EvaluateCatalog(
        IReadOnlyList<ShortcutDescriptor> catalog,
        KeyboardLayoutFamily layout = KeyboardLayoutFamily.AutoDetect,
        IHotkeyAvailabilityProbe? osProbe = null)
    {
        // Build internal collision map across enabled global hotkeys using canonical NormalizedId
        var byNorm = new Dictionary<string, List<ShortcutDescriptor>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in catalog)
        {
            if (item.Scope != ShortcutScopeKind.GlobalHotkey || !item.IsEnabled || item.NormalizedChord.IsEmpty)
                continue;

            if (!byNorm.TryGetValue(item.NormalizedChord.NormalizedId, out var bucket))
            {
                bucket = [];
                byNorm[item.NormalizedChord.NormalizedId] = bucket;
            }
            bucket.Add(item);
        }

        var results = new List<ShortcutEvaluationResult>(catalog.Count);

        foreach (var item in catalog)
        {
            results.Add(EvaluateSingle(item, byNorm, layout, osProbe));
        }

        return results;
    }

    public static ShortcutEvaluationResult EvaluateCandidate(
        string targetSlotId,
        ShortcutChord candidate,
        IReadOnlyList<ShortcutDescriptor> currentCatalog,
        KeyboardLayoutFamily layout = KeyboardLayoutFamily.AutoDetect,
        IHotkeyAvailabilityProbe? osProbe = null)
    {
        var baseDesc = currentCatalog.FirstOrDefault(d => d.Id.Equals(targetSlotId, StringComparison.OrdinalIgnoreCase))
            ?? new ShortcutDescriptor(
                targetSlotId, "Custom", targetSlotId, targetSlotId,
                ShortcutCategory.CoreAndShell, ShortcutScopeKind.GlobalHotkey,
                true, !candidate.IsEmpty, string.Empty, candidate.DisplayLabel, candidate,
                string.Empty, string.Empty, string.Empty);

        var tempDesc = baseDesc with
        {
            IsEnabled = !candidate.IsEmpty,
            CurrentChordText = candidate.DisplayLabel,
            NormalizedChord = candidate
        };

        var byNorm = new Dictionary<string, List<ShortcutDescriptor>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in currentCatalog)
        {
            if (item.Scope != ShortcutScopeKind.GlobalHotkey) continue;
            var effective = item.Id.Equals(targetSlotId, StringComparison.OrdinalIgnoreCase) ? tempDesc : item;
            if (!effective.IsEnabled || effective.NormalizedChord.IsEmpty) continue;

            if (!byNorm.TryGetValue(effective.NormalizedChord.NormalizedId, out var bucket))
            {
                bucket = [];
                byNorm[effective.NormalizedChord.NormalizedId] = bucket;
            }
            bucket.Add(effective);
        }

        return EvaluateSingle(tempDesc, byNorm, layout, osProbe);
    }

    private static ShortcutEvaluationResult EvaluateSingle(
        ShortcutDescriptor item,
        Dictionary<string, List<ShortcutDescriptor>> globalByNorm,
        KeyboardLayoutFamily layout,
        IHotkeyAvailabilityProbe? osProbe)
    {
        var internalConflicts = new List<string>();
        var riskNotes = new List<ShortcutRiskNote>();
        var severity = ShortcutSeverity.Clean;
        HotkeyProbeResult? probeResult = null;

        if (item.Scope == ShortcutScopeKind.ExplorerScoped)
        {
            riskNotes.Add(new(
                ShortcutSeverity.Risky,
                "Windows File Explorer",
                "QuickLook veya PowerToys Peek yüklüyse Explorer içinde Space önizlemesi ile çakışabilir (harici uygulama yerel bağlamları API ile kesin doğrulanamaz).",
                "May overlap with QuickLook or PowerToys Peek in File Explorer if installed (app-local hooks cannot be universally queried via OS API)."));
            return new ShortcutEvaluationResult(
                item,
                item.IsEnabled ? ShortcutSeverity.Risky : ShortcutSeverity.Clean,
                internalConflicts,
                riskNotes,
                new LayoutCompatibilityNote(false, false, false, false, string.Empty, string.Empty),
                null,
                AppLocalConflictsUnknown: true);
        }

        if (item.Scope != ShortcutScopeKind.GlobalHotkey || !item.IsEnabled || item.NormalizedChord.IsEmpty)
        {
            return new ShortcutEvaluationResult(
                item,
                ShortcutSeverity.Clean,
                internalConflicts,
                riskNotes,
                new LayoutCompatibilityNote(false, false, false, false, string.Empty, string.Empty),
                null,
                AppLocalConflictsUnknown: true);
        }

        var chord = item.NormalizedChord;
        var layoutNote = chord.AnalyzeLayoutSemantics(layout, isGlobalShortcut: true);

        // 1. Internal IK4RUS duplicate check
        if (globalByNorm.TryGetValue(chord.NormalizedId, out var siblings) && siblings.Count > 1)
        {
            foreach (var sib in siblings)
            {
                if (!sib.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase))
                    internalConflicts.Add(sib.Id);
            }
            if (internalConflicts.Count > 0)
            {
                severity = ShortcutSeverity.Conflict;
                riskNotes.Add(new(
                    ShortcutSeverity.Conflict,
                    "IK4RUS Internal",
                    $"IK4RUS içinde birden fazla modüle atanmış: {string.Join(", ", internalConflicts)}.",
                    $"Assigned to multiple enabled IK4RUS actions: {string.Join(", ", internalConflicts)}."));
            }
        }

        // 2. Hard-reserved Windows OS combinations
        if (HardReservedWindowsCombos.TryGetValue(chord.NormalizedId, out var reservedRule))
        {
            severity = ShortcutSeverity.Conflict;
            riskNotes.Add(new(reservedRule.Severity, reservedRule.Ecosystem, reservedRule.MessageTr, reservedRule.MessageEn));
        }

        // 3. Single-key global shortcut guard
        if (layoutNote.IsSingleKeyGlobalRisk)
        {
            severity = ShortcutSeverity.Conflict;
            riskNotes.Add(new(ShortcutSeverity.Conflict, "Keyboard Safety", layoutNote.SummaryTr, layoutNote.SummaryEn));
        }
        else if (layoutNote.HasCaution)
        {
            if (severity == ShortcutSeverity.Clean) severity = ShortcutSeverity.Risky;
            riskNotes.Add(new(ShortcutSeverity.Risky, "Keyboard Layout / AltGr", layoutNote.SummaryTr, layoutNote.SummaryEn));
        }

        // 4. Known OS / third-party ecosystem risks
        if (KnownEcosystemRisks.TryGetValue(chord.NormalizedId, out var ecoRules))
        {
            foreach (var r in ecoRules)
            {
                if (r.Severity == ShortcutSeverity.Conflict) severity = ShortcutSeverity.Conflict;
                else if (severity == ShortcutSeverity.Clean) severity = ShortcutSeverity.Risky;
                riskNotes.Add(new(r.Severity, r.Ecosystem, r.MessageTr, r.MessageEn));
            }
        }

        // 5. Optional live/disposable Win32 RegisterHotKey probe
        if (osProbe is not null)
        {
            probeResult = osProbe.Probe(chord);
            if (probeResult.Outcome == HotkeyProbeOutcome.Occupied)
            {
                severity = ShortcutSeverity.Conflict;
                riskNotes.Add(new(
                    ShortcutSeverity.Conflict,
                    "Win32 RegisterHotKey",
                    $"Windows küresel kısayol tablosunda dolu (Win32 hata {probeResult.Win32Error}).",
                    $"Occupied in Windows global hotkey table (Win32 error {probeResult.Win32Error})."));
            }
            else if (probeResult.Outcome is HotkeyProbeOutcome.AccessDeniedOrSandbox or HotkeyProbeOutcome.Unavailable)
            {
                if (severity == ShortcutSeverity.Clean)
                    severity = ShortcutSeverity.Unavailable;
                riskNotes.Add(new(
                    ShortcutSeverity.Unavailable,
                    "Win32 RegisterHotKey",
                    $"OS RegisterHotKey doğrulaması bu ortamda kullanılamıyor (Win32 hata {probeResult.Win32Error}); etkileşimli Windows oturumunda doğrulanmalıdır.",
                    $"OS RegisterHotKey probe unavailable in this environment (Win32 error {probeResult.Win32Error}); requires interactive Windows verification."));
            }
        }

        return new ShortcutEvaluationResult(
            item,
            severity,
            internalConflicts,
            riskNotes,
            layoutNote,
            probeResult,
            AppLocalConflictsUnknown: true);
    }

    /// <summary>
    /// Suggests ranked non-conflicting alternative chords for a global shortcut without ever silently reassigning.
    /// Avoids all currently used IK4RUS chords, hard-reserved Windows combos, and AltGr-colliding TR-Q/TR-F keys.
    /// </summary>
    public static IReadOnlyList<ShortcutAlternativeSuggestion> SuggestSafeAlternatives(
        string targetSlotId,
        IReadOnlyList<ShortcutDescriptor> currentCatalog,
        KeyboardLayoutFamily layout = KeyboardLayoutFamily.AutoDetect,
        IHotkeyAvailabilityProbe? osProbe = null,
        int maxSuggestions = 5)
    {
        var usedNormalized = currentCatalog
            .Where(d => d.Scope == ShortcutScopeKind.GlobalHotkey && d.IsEnabled && !d.NormalizedChord.IsEmpty &&
                        !d.Id.Equals(targetSlotId, StringComparison.OrdinalIgnoreCase))
            .Select(d => d.NormalizedChord.NormalizedId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Preferred ergonomic, low-collision keys across TR-Q, TR-F, and EN-US (avoiding OEM drift keys)
        string[] candidateSpecs =
        [
            "Ctrl+Alt+Shift+Space",
            "Alt+Shift+Space",
            "Ctrl+Shift+Space",
            "Ctrl+Alt+Shift+K",
            "Ctrl+Alt+Shift+P",
            "Ctrl+Alt+Shift+M",
            "Ctrl+Alt+Shift+J",
            "Ctrl+Alt+Shift+L",
            "Ctrl+Alt+Shift+H",
            "Ctrl+Alt+Shift+B",
            "Alt+Shift+J",
            "Alt+Shift+L",
            "Alt+Shift+H",
            "Alt+Shift+B",
            "Alt+Shift+G",
            "Alt+Shift+U",
            "Alt+Shift+Y",
            "Ctrl+Shift+F9",
            "Ctrl+Shift+F10",
            "Ctrl+Shift+F11",
            "Ctrl+Alt+Shift+F9",
            "Ctrl+Alt+Shift+F10"
        ];

        var suggestions = new List<ShortcutAlternativeSuggestion>(maxSuggestions);

        foreach (string spec in candidateSpecs)
        {
            if (suggestions.Count >= maxSuggestions) break;
            if (!ShortcutChord.TryParseCombined(spec, out var chord) || chord.IsEmpty) continue;
            if (usedNormalized.Contains(chord.NormalizedId)) continue;
            if (IsHardReservedWindowsCombo(chord)) continue;
            if (KnownEcosystemRisks.ContainsKey(chord.NormalizedId)) continue;

            var layoutNote = chord.AnalyzeLayoutSemantics(layout, isGlobalShortcut: true);
            if (layoutNote.IsSingleKeyGlobalRisk || layoutNote.IsLayoutPositionDriftRisk) continue;
            // For TR layouts, avoid bare Ctrl+Alt without Shift (AltGr overlap)
            if (chord.IsCtrlAltPair && !chord.HasShift) continue;

            HotkeyProbeOutcome probeOutcome = HotkeyProbeOutcome.Unavailable;
            if (osProbe is not null)
            {
                var probe = osProbe.Probe(chord);
                probeOutcome = probe.Outcome;
                if (probe.Outcome == HotkeyProbeOutcome.Occupied || probe.Outcome == HotkeyProbeOutcome.InvalidChord)
                    continue;
            }

            string trReason = probeOutcome == HotkeyProbeOutcome.Available
                ? "IK4RUS içinde boş, Windows/AltGr güvenli, OS RegisterHotKey boş (uygulama içi yerel kısayollar API ile bilinemez)."
                : "IK4RUS içinde boş, Windows/AltGr güvenli (OS RegisterHotKey canlı doğrulama beklemede; uygulama içi yerel kısayollar bilinemez).";

            string enReason = probeOutcome == HotkeyProbeOutcome.Available
                ? "Free inside IK4RUS, Windows/AltGr safe, OS RegisterHotKey free (third-party app-local bindings cannot be guaranteed by API)."
                : "Free inside IK4RUS, Windows/AltGr safe (live OS probe pending/unavailable; third-party app-local bindings unknown).";

            suggestions.Add(new ShortcutAlternativeSuggestion(
                chord,
                probeOutcome,
                AppLocalConflictsUnknown: true,
                trReason,
                enReason));
        }

        return suggestions;
    }
}

/// <summary>
/// Analyzes the shared mouse/pointer subsystem (Quick Wheel, Mouse Gestures, Smart Corners, Spotlight Cursor)
/// for trigger overlap, arbitration margins, and preservation of native right-click / middle-click / drag / browser Back-Forward.
/// </summary>
public static class MouseTriggerConflictAnalyzer
{
    public static IReadOnlyList<MouseArbitrationFinding> Analyze(
        bool quickWheelEnabled,
        QuickWheelConfig quickWheelConfig,
        bool mouseGesturesEnabled,
        GestureActivationTrigger mouseGestureTrigger,
        double mouseGestureMinSegmentDip,
        bool smartCornersEnabled,
        SmartCornersConfig smartCornersConfig,
        IReadOnlyList<SmartCornerBinding> smartCornerBindings,
        bool spotlightEnabled,
        SpotlightCursorConfig spotlightConfig)
    {
        var findings = new List<MouseArbitrationFinding>();

        // 1. Direct trigger overlap between Quick Wheel and Mouse Gestures
        if (quickWheelEnabled && mouseGesturesEnabled &&
            quickWheelConfig.ActivationTrigger == mouseGestureTrigger &&
            quickWheelConfig.ActivationTrigger != GestureActivationTrigger.CustomHotkey)
        {
            bool tightMargin = quickWheelConfig.HoldThresholdMs < 140;
            findings.Add(new MouseArbitrationFinding(
                "mouse.overlap.wheel_gesture",
                tightMargin ? ShortcutSeverity.Conflict : ShortcutSeverity.Risky,
                "Quick Wheel ↔ Mouse Gestures",
                quickWheelConfig.ActivationTrigger.ToString(),
                tightMargin
                    ? $"Quick Wheel ve Mouse Gestures aynı tetikleyiciyi ({quickWheelConfig.ActivationTrigger}) paylaşıyor ve HoldThresholdMs={quickWheelConfig.HoldThresholdMs}ms çok kısa; hızlı çizimler yanlışlıkla Quick Wheel açabilir (>=160ms önerilir veya ayrı düğme seçin)."
                    : $"Quick Wheel ve Mouse Gestures aynı tetikleyiciyi ({quickWheelConfig.ActivationTrigger}) paylaşıyor. SharedPointerCoordinator, {quickWheelConfig.HoldThresholdMs}ms dolmadan >={mouseGestureMinSegmentDip:F0}dip hızlı çizimi Hareket'e, sabit basılı tutmayı Quick Wheel'e yönlendirir.",
                tightMargin
                    ? $"Quick Wheel and Mouse Gestures share {quickWheelConfig.ActivationTrigger} with a tight HoldThresholdMs={quickWheelConfig.HoldThresholdMs}ms; fast strokes may trigger Quick Wheel prematurely (recommend >=160ms or separate triggers)."
                    : $"Quick Wheel and Mouse Gestures share {quickWheelConfig.ActivationTrigger}. SharedPointerCoordinator arbitrates: fast stroke >={mouseGestureMinSegmentDip:F0}dip before {quickWheelConfig.HoldThresholdMs}ms -> Gesture; stationary hold -> Quick Wheel."));
        }

        // 2. Native right-click context menu & right-drag preservation check
        if ((quickWheelEnabled && quickWheelConfig.ActivationTrigger == GestureActivationTrigger.RightButtonHold) ||
            (mouseGesturesEnabled && mouseGestureTrigger == GestureActivationTrigger.RightButtonHold))
        {
            findings.Add(new MouseArbitrationFinding(
                "mouse.native.right_click",
                ShortcutSeverity.Risky,
                "RightButtonHold ↔ Native Context Menu / Right-Drag",
                "RightButtonHold",
                "Hızlı sağ tık bağlam menüsü korunur; ancak CAD/3D/oyunlarda sağ tuşla kamera sürükleme ile çakışabilir. Hariç tutulan uygulamalar listesini veya Gaming Mode'u kullanın.",
                "Quick right-click context menus remain preserved, but right-button drag in 3D/CAD/games can collide. Use Excluded Processes or Gaming Mode."));
        }

        // 3. Native middle-click tab-open / close / autoscroll preservation check
        if ((quickWheelEnabled && quickWheelConfig.ActivationTrigger == GestureActivationTrigger.MiddleButtonHold) ||
            (mouseGesturesEnabled && mouseGestureTrigger == GestureActivationTrigger.MiddleButtonHold))
        {
            bool tooShort = quickWheelEnabled && quickWheelConfig.HoldThresholdMs < 140;
            findings.Add(new MouseArbitrationFinding(
                "mouse.native.middle_click",
                tooShort ? ShortcutSeverity.Conflict : ShortcutSeverity.Risky,
                "MiddleButtonHold ↔ Browser Middle-Click / Autoscroll",
                $"MiddleButtonHold ({quickWheelConfig.HoldThresholdMs}ms)",
                tooShort
                    ? $"HoldThresholdMs={quickWheelConfig.HoldThresholdMs}ms çok kısa; tarayıcıda orta tık ile sekme açma/kapatma yanlışlıkla Quick Wheel açabilir (>=160ms önerilir)."
                    : $"Kısa orta tık (<{quickWheelConfig.HoldThresholdMs}ms) tarayıcı sekme açma/kapatmaya iletilir; uzun orta tık kaydırma (autoscroll) ile çakışma durumunda Alt+RightClick veya XButton kullanın.",
                tooShort
                    ? $"HoldThresholdMs={quickWheelConfig.HoldThresholdMs}ms is too short and may intercept quick middle-click tab actions (recommend >=160ms)."
                    : $"Quick middle-click (<{quickWheelConfig.HoldThresholdMs}ms) passes through for browser tabs; if middle-hold autoscroll conflicts, use Alt+RightClick or another trigger."));
        }

        // 4. Browser Back / Forward (XButton1 / XButton2) preservation check
        bool usesXButton =
            (quickWheelEnabled && quickWheelConfig.ActivationTrigger is GestureActivationTrigger.XButton1Hold or GestureActivationTrigger.XButton2Hold) ||
            (mouseGesturesEnabled && mouseGestureTrigger is GestureActivationTrigger.XButton1Hold or GestureActivationTrigger.XButton2Hold);
        if (usesXButton)
        {
            findings.Add(new MouseArbitrationFinding(
                "mouse.native.xbuttons",
                ShortcutSeverity.Risky,
                "XButton1/XButton2 ↔ Browser Back/Forward",
                "XButton1Hold / XButton2Hold",
                "Yan fare tuşları (XButton1/XButton2) tarayıcı ve Dosya Gezgini'nde Geri/İleri olarak kullanılır; çakışmayı önlemek için tarayıcıları hariç tutabilir veya bekleme süresini artırabilirsiniz.",
                "Side mouse buttons (XButton1/XButton2) navigate Back/Forward in browsers and File Explorer; exclude browsers or raise hold threshold to avoid accidental interception."));
        }

        // 5. Smart Corners dwell / seam guard / duplicate corner bindings
        if (smartCornersEnabled)
        {
            if (smartCornersConfig.DwellMs < 180)
            {
                findings.Add(new MouseArbitrationFinding(
                    "mouse.corners.low_dwell",
                    ShortcutSeverity.Risky,
                    "Smart Corners",
                    $"DwellMs={smartCornersConfig.DwellMs}ms",
                    $"Köşe bekleme süresi ({smartCornersConfig.DwellMs}ms) kısa; pencere kapatma (X) veya Başlat menüsüne giderken yanlış tetiklenme olabilir (>=220ms önerilir).",
                    $"Corner dwell time ({smartCornersConfig.DwellMs}ms) is short and may trigger accidentally near Start or Close buttons (recommend >=220ms)."));
            }

            if (!smartCornersConfig.GuardSharedMonitorSeams)
            {
                findings.Add(new MouseArbitrationFinding(
                    "mouse.corners.seam_unguarded",
                    ShortcutSeverity.Risky,
                    "Smart Corners (Multi-Monitor)",
                    "GuardSharedMonitorSeams=false",
                    "Çoklu monitör ortak kenar koruması kapalı; ekranlar arası geçişte köşe aksiyonu yanlışlıkla tetiklenebilir.",
                    "Shared monitor seam guard is disabled; moving across adjacent monitors near corners may trigger accidentally."));
            }

            var dupCorners = smartCornerBindings
                .Where(b => b.Enabled && b.ActionKind != QuickWheelActionKind.None)
                .GroupBy(b => $"{b.MonitorDevice.Trim().ToUpperInvariant()}::{b.Corner}")
                .Where(g => g.Count() > 1)
                .ToList();
            if (dupCorners.Count > 0)
            {
                findings.Add(new MouseArbitrationFinding(
                    "mouse.corners.duplicate",
                    ShortcutSeverity.Conflict,
                    "Smart Corners",
                    string.Join(", ", dupCorners.Select(g => g.Key)),
                    "Aynı monitör ve köşeye birden fazla etkin Smart Corner eylemi atanmış.",
                    "Multiple enabled Smart Corner actions are assigned to the same monitor corner."));
            }
        }

        // 6. Spotlight Cursor sensitivity check
        if (spotlightEnabled && spotlightConfig.Sensitivity == ShakeSensitivity.High)
        {
            findings.Add(new MouseArbitrationFinding(
                "mouse.spotlight.high_sensitivity",
                ShortcutSeverity.Risky,
                "Spotlight Cursor",
                "Sensitivity=High",
                "Yüksek sallama hassasiyeti hızlı fare hareketlerinde yanlış pozitif üretebilir; oyun/çizim uygulamalarını hariç tutun veya Normal hassasiyet seçin.",
                "High shake sensitivity may produce false triggers during rapid pointer motion; exclude drawing/gaming apps or use Normal sensitivity."));
        }

        // 7. Suppress-in-gaming safety reminder when any pointer feature ignores Gaming Mode
        if ((quickWheelEnabled && !quickWheelConfig.SuppressInGaming) ||
            (smartCornersEnabled && !smartCornersConfig.SuppressInGaming) ||
            (spotlightEnabled && !spotlightConfig.SuppressInGaming))
        {
            findings.Add(new MouseArbitrationFinding(
                "mouse.gaming.suppression_off",
                ShortcutSeverity.Risky,
                "Pointer Subsystem ↔ Gaming Mode",
                "SuppressInGaming=false",
                "Bir veya daha fazla fare özelliği Gaming Mode duraklatmasını devre dışı bırakmış; oyunlarda fare girişi çakışabilir.",
                "One or more pointer features have SuppressInGaming disabled; mouse triggers may interfere during games."));
        }

        return findings;
    }
}
