using System.Text.Json;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Core.Onboarding;

public sealed record Settings2CategoryGroup(
    string CategoryId,
    string TitleTr,
    string TitleEn,
    IReadOnlyList<Settings2SectionDescriptor> Sections);

public sealed record Settings2SectionDescriptor(
    string SectionId,
    string CategoryId,
    string TitleTr,
    string TitleEn,
    string MappedTabTag,
    string SearchKeywords,
    bool IsAdvancedCollapsible = false);

/// <summary>
/// Section 16 Settings 2.0 7-Category taxonomy, localized search index,
/// safe JSON export/import validator, and reset-to-defaults manager (REQ-16-01).
/// </summary>
public static class Settings2Catalog
{
    public const int MaxSettingsImportBytes = 512 * 1024;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static IReadOnlyList<Settings2CategoryGroup> Categories { get; } =
    [
        new("general", "GENEL", "GENERAL",
        [
            new("general", "general", "Genel", "General", "general", "genel general varsayilan default"),
            new("startup", "general", "Başlangıç", "Startup", "general", "baslangic startup autostart windows acilis"),
            new("language", "general", "Dil", "Language", "general", "dil language turkce english tr en"),
            new("shortcuts", "general", "Kısayollar", "Shortcuts", "shortcuts", "kisayollar shortcuts hotkey cakisma conflict alt ctrl shift")
        ]),
        new("personalization", "KİŞİSELLEŞTİRME", "PERSONALIZATION",
        [
            new("appearance", "personalization", "Görünüm", "Appearance", "appearance", "gorunum appearance opaklik blur cam backdrop golge"),
            new("themes", "personalization", "Temalar", "Themes", "themes", "temalar themes studio 16 porcelain matrix oled gradient iktheme"),
            new("wallpaper", "personalization", "Wallpaper Studio", "Wallpaper Studio", "appearance", "wallpaper duvar kagidi video gif parallax slideshow"),
            new("animations", "personalization", "Animasyonlar", "Animations", "appearance", "animasyonlar animations hareket motion hiz reduce")
        ]),
        new("desktop", "MASAÜSTÜ", "DESKTOP",
        [
            new("dynamic_core", "desktop", "Dynamic Core", "Dynamic Core", "core", "dynamic core kapsul minimal classic extended floating auto"),
            new("desktop_canvas", "desktop", "Desktop Canvas", "Desktop Canvas", "workspaces", "desktop canvas grid snap edit alt+shift+e duzen"),
            new("widget_library", "desktop", "Widget Kütüphanesi", "Widget Library", "workspaces", "widget kutuphanesi 18 clock calendar weather pomodoro"),
            new("monitors", "desktop", "Monitörler", "Monitors", "monitors", "monitorler monitors ekran dpi yerlesim sol orta sag"),
            new("profiles", "desktop", "Profiller", "Profiles", "workspaces", "profiller profiles smart gaming developer study music cinema night")
        ]),
        new("tools", "ARAÇLAR", "TOOLS",
        [
            new("command_space", "tools", "Command Space", "Command Space", "command_space", "command space arama search komut hesaplayici doviz"),
            new("control_center", "tools", "Control Center", "Control Center", "core", "control center hizli islemler ses mikrofon parlaklik"),
            new("shelf", "tools", "Shelf", "Shelf", "shelf", "shelf raf dosya surukle kenar alt+shift+s"),
            new("clipboard", "tools", "Clipboard", "Clipboard", "clipboard", "clipboard pano gecmis dpapi gizli alt+v"),
            new("quick_preview", "tools", "Quick Preview", "Quick Preview", "quick_preview", "quick preview onizleme pdf png space explorer"),
            new("workspaces", "tools", "Workspaces", "Workspaces", "workspaces", "workspaces calisma alani coklu monitor pencere")
        ]),
        new("productivity", "ÜRETKENLİK", "PRODUCTIVITY",
        [
            new("focus", "productivity", "Focus", "Focus", "workspaces", "focus pomodoro odaklanma seri heatmap hedef"),
            new("calendar", "productivity", "Takvim", "Calendar", "workspaces", "takvim calendar etkinlik ics hatirlatici"),
            new("tasks", "productivity", "Görevler", "Tasks", "workspaces", "gorevler tasks alt gorev oncelik"),
            new("notes", "productivity", "Notlar", "Notes", "workspaces", "notlar notes sticky markdown")
        ]),
        new("media", "MEDYA", "MEDIA",
        [
            new("media_controls", "media", "Medya Kontrolleri", "Media Controls", "media", "medya media gsmtc spotify youtube album sync"),
            new("visualizer_studio", "media", "Visualizer Studio", "Visualizer Studio", "media", "visualizer studio wasapi fft 8 preset ikpreset"),
            new("audio", "media", "Ses", "Audio", "media", "ses audio mikser cihaz mikrofon")
        ]),
        new("system", "SİSTEM", "SYSTEM",
        [
            new("performance", "system", "Performans", "Performance", "performance", "performans performance eco balanced smooth ram cpu"),
            new("privacy", "system", "Gizlilik", "Privacy", "privacy", "gizlilik privacy yerel telemetri ag izin"),
            new("backup", "system", "Yedekleme", "Backup", "advanced", "yedekleme backup export import disa aktar ice aktar", IsAdvancedCollapsible: true),
            new("diagnostics", "system", "Tanılama", "Diagnostics", "advanced", "tanilama diagnostics saglik health log", IsAdvancedCollapsible: true),
            new("advanced", "system", "Gelişmiş", "Advanced", "advanced", "gelismis advanced explorer menu context json", IsAdvancedCollapsible: true),
            new("about", "system", "Hakkında", "About", "about", "hakkinda about surum version lisans")
        ])
    ];

    public static IReadOnlyList<Settings2SectionDescriptor> Search(string query)
    {
        string folded = LocalizationService.FoldTurkish((query ?? string.Empty).Trim());
        var all = Categories.SelectMany(c => c.Sections);
        if (string.IsNullOrEmpty(folded)) return all.ToList();

        return all.Where(s =>
            LocalizationService.FoldTurkish(s.TitleTr).Contains(folded, StringComparison.Ordinal) ||
            LocalizationService.FoldTurkish(s.TitleEn).Contains(folded, StringComparison.Ordinal) ||
            LocalizationService.FoldTurkish(s.SearchKeywords).Contains(folded, StringComparison.Ordinal))
            .ToList();
    }

    public static string ExportSettingsJson(AppSettings settings) =>
        JsonSerializer.Serialize(settings, JsonOpts);

    public static (bool Ok, AppSettings? Settings, string Message) ValidateAndImportSettingsJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return (false, null, "Ayar içeriği boş.");
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxSettingsImportBytes)
            return (false, null, "Ayar dosyası boyut sınırını aşıyor.");

        string[] forbidden = ["<script", "x:Class", "ObjectDataProvider", "Process.Start", "powershell"];
        foreach (string f in forbidden)
        {
            if (json.Contains(f, StringComparison.OrdinalIgnoreCase))
                return (false, null, $"Güvenlik reddi: izin verilmeyen içerik ({f}).");
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
            if (parsed is null) return (false, null, "Geçersiz ayar JSON biçimi.");
            parsed.Language = LocalizationService.NormalizeLanguage(parsed.Language);
            parsed.SchemaVersion = 6;
            parsed.PanelOpacity = Math.Clamp(parsed.PanelOpacity, 0.65, 1.0);
            parsed.CanvasGridStepDip = parsed.CanvasGridStepDip is 4 or 8 or 16 or 24 ? parsed.CanvasGridStepDip : 8;
            return (true, parsed, "Ayarlar doğrulandı.");
        }
        catch (Exception ex)
        {
            return (false, null, $"Ayar JSON ayrıştırılamadı: {ex.Message}");
        }
    }

    public static AppSettings CreateResetToDefaultsPreservingUserLists(AppSettings current, bool preserveFavoritesAndCommands = true)
    {
        var fresh = new AppSettings { FirstRunCompleted = true };
        if (preserveFavoritesAndCommands)
        {
            fresh.Favorites = [.. current.Favorites];
            fresh.CustomCommands = [.. current.CustomCommands];
        }
        return fresh;
    }
}

public sealed record OnboardingStepInfo(
    int StepNumber,
    string Key,
    string TitleTr,
    string TitleEn,
    string SubtitleTr,
    string SubtitleEn);

public sealed record DesktopTemplateDescriptor(
    string Id,
    string NameTr,
    string NameEn,
    string DescriptionTr,
    string DescriptionEn,
    string RecommendedThemeId,
    string RecommendedProfileId,
    IReadOnlyList<string> PreviewWidgetSummaryTr,
    IReadOnlyList<string> PreviewWidgetSummaryEn);

public sealed record DesktopTemplatePreview(
    DesktopTemplateDescriptor Template,
    DesktopLayoutDocument GeneratedLayout,
    IReadOnlyDictionary<string, List<string>> WidgetsByMonitorSlot);

/// <summary>
/// Section 17 9-Step Skippable First-Run Onboarding state machine + 9 Desktop Templates
/// (Clean, Minimal, Productivity, Developer, Gaming, Music, Study, Triple Monitor, Blank)
/// with dynamic multi-monitor placement and pre-apply preview (REQ-17-01).
/// Never resets existing users' settings.
/// </summary>
public sealed class OnboardingAndTemplatesEngine
{
    public static IReadOnlyList<OnboardingStepInfo> Steps { get; } =
    [
        new(1, "welcome", "IK4RUS Karşılama", "Welcome to IK4RUS", "Kişisel Windows masaüstü ortamına hoş geldin.", "Welcome to your personal Windows desktop environment."),
        new(2, "language", "Dil Seçimi", "Language", "Türkçe veya English arayüz dilini seç.", "Choose Turkish or English interface language."),
        new(3, "theme", "Tema Seçimi", "Theme Selection", "16 özgün temadan birini seç (açık tema Porcelain dahil).", "Choose from 16 built-in themes including Porcelain light."),
        new(4, "monitors", "Monitör Algılama", "Monitor Detection", "Bağlı monitörlerin topolojisi ve DPI ölçekleri algılandı.", "Connected display topology and DPI scales detected."),
        new(5, "dynamic_core", "Dynamic Core Konumu", "Dynamic Core Placement", "Dynamic Core görünüm modunu ve hedef monitörünü belirle.", "Choose Dynamic Core display mode and target monitor."),
        new(6, "layout", "Masaüstü Düzeni", "Desktop Layout Template", "9 hazır masaüstü şablonundan birini önizle ve seç.", "Preview and pick from 9 curated desktop templates."),
        new(7, "privacy", "İsteğe Bağlı Özellikler & Gizlilik", "Optional Features & Privacy", "Pano geçmişi, ağ hava durumu ve döviz varsayılan kapalıdır.", "Clipboard history, network weather and currency are OFF by default."),
        new(8, "shortcuts", "Kısayollar", "Keyboard Shortcuts", "Alt+Space, Ctrl+Alt+Space ve Alt+Shift+E kısayollarını incele.", "Review Alt+Space, Ctrl+Alt+Space and Alt+Shift+E hotkeys."),
        new(9, "ready", "Hazır", "All Ready", "IK4RUS V1.0 tercihlerin kaydedildi. İstediğin zaman değiştirebilirsin.", "Your IK4RUS V1.0 preferences are ready. Change anytime in Settings.")
    ];

    public static IReadOnlyList<DesktopTemplateDescriptor> Templates { get; } =
    [
        new("clean", "Clean", "Clean", "Sade saat ve temiz çalışma alanı.", "Clean clock and uncluttered workspace.", "pistachio", "desktop",
            ["Merkez: Minimal Saat"], ["Center: Minimal Clock"]),
        new("minimal", "Minimal", "Minimal", "Yalnızca tek kompakt saat ve hava durumu.", "Just a compact clock and weather widget.", "obsidian", "desktop",
            ["Saat (Compact)", "Hava Durumu"], ["Clock (Compact)", "Weather"]),
        new("productivity", "Productivity", "Productivity", "Takvim, görevler, Pomodoro ve yapışkan notlar.", "Calendar, tasks, Pomodoro and sticky notes.", "glacier", "study",
            ["Saat", "Takvim", "Görevler", "Pomodoro", "Notlar"], ["Clock", "Calendar", "Tasks", "Pomodoro", "Sticky Notes"]),
        new("developer", "Developer", "Developer", "Sistem göstergeleri, ağ hızı, depolama ve hızlı klasörler.", "System telemetry, network speed, storage and quick folders.", "matrix", "developer",
            ["Sistem İzleyici", "Ağ", "Depolama", "Hızlı Klasörler", "Uygulama Dock"], ["System Monitor", "Network", "Storage", "Quick Folders", "App Dock"]),
        new("gaming", "Gaming", "Gaming", "Sıfır dikkat dağıtıcı, minimum kaynaklı oyun profili.", "Zero-distraction, ultra-low overhead gaming profile.", "crimson", "gaming",
            ["Widget'sız temiz masaüstü (Gaming profili)"], ["Widget-free clean desktop (Gaming profile)"]),
        new("music", "Music", "Music", "Büyük WASAPI görselleştirici, medya kartı ve ses mikseri.", "Large WASAPI visualizer, media card and audio mixer.", "amethyst", "music",
            ["Visualizer", "Medya", "Ses Mikseri", "Saat"], ["Visualizer", "Media", "Audio Mixer", "Clock"]),
        new("study", "Study", "Study", "Pomodoro, sınav geri sayımı, takvim, görevler ve notlar.", "Pomodoro, countdown, calendar, tasks and sticky notes.", "mocha", "study",
            ["Pomodoro", "Geri Sayım", "Takvim", "Görevler", "Notlar"], ["Pomodoro", "Countdown", "Calendar", "Tasks", "Sticky Notes"]),
        new("triple-monitor", "Triple Monitor", "Triple Monitor", "Sol dikey (Saat, Takvim, Sistem, Dikey Visualizer, Ağ), Orta temiz çalışma alanı, Sağ (Hava, Görevler, Pomodoro, Medya, Hızlı Klasörler).", "Left vertical (Clock, Calendar, System, Vertical Visualizer, Network), clean Center workspace, Right (Weather, Tasks, Pomodoro, Media, Quick Folders).", "pistachio", "developer",
            ["SOL DİKEY: Dot Matrix Saat, Takvim, Sistem, Dikey Visualizer, Ağ", "ORTA: Dynamic Core + temiz çalışma alanı", "SAĞ: Hava, Görevler, Pomodoro, Medya, Hızlı Klasörler"],
            ["LEFT VERTICAL: Dot Matrix Clock, Calendar, System, Vertical Visualizer, Network", "CENTER: Dynamic Core + clean workspace", "RIGHT: Weather, Tasks, Pomodoro, Media, Quick Folders"]),
        new("blank", "Blank", "Blank", "Tamamen boş Desktop Canvas — sıfırdan kendin tasarla.", "Completely empty Desktop Canvas — design from scratch.", "pistachio", "desktop",
            ["Boş tuval (0 widget)"], ["Blank canvas (0 widgets)"])
    ];

    public int CurrentStepIndex { get; private set; } // 0..8
    public OnboardingStepInfo CurrentStep => Steps[CurrentStepIndex];
    public bool IsCompleted { get; private set; }
    public bool WasSkipped { get; private set; }

    // Draft choices held until Finish (skipping leaves existing settings untouched)
    public string SelectedLanguage { get; set; } = "tr";
    public string SelectedThemeId { get; set; } = BuiltInThemes.DefaultThemeId;
    public string SelectedCoreDisplayMode { get; set; } = "Classic";
    public string SelectedCoreMonitorDevice { get; set; } = string.Empty;
    public string SelectedTemplateId { get; set; } = "clean";
    public bool EnableClipboardHistory { get; set; } = false;
    public bool EnableNetworkWeather { get; set; } = false;
    public bool EnableNetworkCurrency { get; set; } = false;

    public static bool ShouldShowFirstRun(AppSettings settings) => !settings.FirstRunCompleted;

    public bool NextStep()
    {
        if (CurrentStepIndex >= Steps.Count - 1) return false;
        CurrentStepIndex++;
        return true;
    }

    public bool PreviousStep()
    {
        if (CurrentStepIndex <= 0) return false;
        CurrentStepIndex--;
        return true;
    }

    public void JumpToStep(int oneBasedStep)
    {
        CurrentStepIndex = Math.Clamp(oneBasedStep - 1, 0, Steps.Count - 1);
    }

    /// <summary>
    /// Skips onboarding cleanly while strictly preserving all existing user settings.
    /// </summary>
    public void Skip(SettingsStore settingsStore)
    {
        WasSkipped = true;
        IsCompleted = true;
        settingsStore.Update(s => s.FirstRunCompleted = true);
    }

    /// <summary>
    /// Builds a complete pre-apply preview layout dynamically mapped to the real detected monitors.
    /// Never hardcodes screen coordinates; adapts gracefully to 1, 2, or 3+ monitors.
    /// </summary>
    public static DesktopTemplatePreview BuildTemplatePreview(string templateId, IReadOnlyList<MonitorInfoModel> monitors)
    {
        var desc = Templates.FirstOrDefault(t => t.Id.Equals(templateId, StringComparison.OrdinalIgnoreCase)) ?? Templates[0];
        var (leftMon, centerMon, rightMon) = ResolveMonitorSlots(monitors);

        var layout = new DesktopLayoutDocument
        {
            LayoutId = $"template-{desc.Id}",
            Name = desc.NameEn,
            GridStepDip = 8
        };

        var bySlot = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Left"] = [],
            ["Center"] = [],
            ["Right"] = []
        };

        void Add(string slot, MonitorInfoModel mon, string typeId, double x, double y, double w, double h, Dictionary<string, string>? props = null)
        {
            double maxX = Math.Max(16, mon.WorkDipWidth - w - 16);
            double maxY = Math.Max(48, mon.WorkDipHeight - h - 16);
            var cfg = new WidgetInstanceConfig
            {
                InstanceId = $"{desc.Id}-{typeId}-{layout.Widgets.Count + 1}",
                WidgetTypeId = typeId,
                MonitorDevice = mon.DeviceName,
                X = Math.Clamp(x, 16, maxX),
                Y = Math.Clamp(y, 48, maxY),
                Width = w,
                Height = h,
                CustomSettings = props ?? []
            };
            layout.Widgets.Add(cfg);
            bySlot[slot].Add(typeId);
        }

        switch (desc.Id)
        {
            case "blank":
            case "gaming":
                break;

            case "clean":
                Add("Center", centerMon, "clock", 40, 72, 300, 128, new() { ["design"] = "MinimalDigital" });
                break;

            case "minimal":
                Add("Center", centerMon, "clock", 40, 72, 240, 104, new() { ["design"] = "Compact" });
                Add("Center", centerMon, "weather", 40, 192, 240, 120);
                break;

            case "productivity":
                Add("Center", centerMon, "clock", 32, 64, 280, 116);
                Add("Center", centerMon, "calendar", 32, 196, 300, 260);
                Add("Right", rightMon, "tasks", 32, 64, 300, 240);
                Add("Right", rightMon, "pomodoro", 32, 320, 300, 180);
                Add("Right", rightMon, "sticky-notes", 348, 64, 260, 220);
                break;

            case "developer":
                Add("Left", leftMon, "system-monitor", 24, 64, 300, 220);
                Add("Left", leftMon, "network", 24, 300, 300, 150);
                Add("Left", leftMon, "storage", 24, 466, 300, 160);
                Add("Right", rightMon, "quick-folders", 32, 64, 280, 190);
                Add("Right", rightMon, "app-dock", 32, 270, 360, 88);
                break;

            case "music":
                Add("Center", centerMon, "visualizer", 48, 420, 480, 140, new() { ["transparent"] = "true" });
                Add("Center", centerMon, "media", 48, 220, 340, 180);
                Add("Center", centerMon, "audio-mixer", 404, 220, 280, 180);
                Add("Center", centerMon, "clock", 48, 64, 260, 116);
                break;

            case "study":
                Add("Center", centerMon, "pomodoro", 32, 64, 300, 184);
                Add("Center", centerMon, "countdown", 32, 264, 300, 150);
                Add("Right", rightMon, "calendar", 32, 64, 300, 250);
                Add("Right", rightMon, "tasks", 348, 64, 300, 250);
                Add("Right", rightMon, "sticky-notes", 32, 330, 300, 200);
                break;

            case "triple-monitor":
                // Exact Section 17 Triple Monitor recommendation:
                // LEFT VERTICAL: Large Dot Matrix clock, Calendar, System Monitor, Vertical Visualizer, Network
                Add("Left", leftMon, "clock", 28, 56, 320, 140, new() { ["design"] = "DotMatrix" });
                Add("Left", leftMon, "calendar", 28, 212, 320, 280);
                Add("Left", leftMon, "system-monitor", 28, 508, 320, 240);
                Add("Left", leftMon, "visualizer", 364, 56, 120, 692, new() { ["orientation"] = "Vertical", ["transparent"] = "true" });
                Add("Left", leftMon, "network", 28, 764, 456, 170);

                // CENTER: Dynamic Core + clean workspace (zero clutter widgets)

                // RIGHT: Weather, Tasks, Pomodoro, Media widget, Quick Folders
                Add("Right", rightMon, "weather", 32, 64, 300, 168);
                Add("Right", rightMon, "tasks", 32, 248, 300, 240);
                Add("Right", rightMon, "pomodoro", 348, 64, 300, 184);
                Add("Right", rightMon, "media", 348, 264, 300, 184);
                Add("Right", rightMon, "quick-folders", 32, 504, 616, 148);
                break;
        }

        return new DesktopTemplatePreview(desc, layout, bySlot);
    }

    /// <summary>
    /// Applies onboarding selections + chosen template to SettingsStore and Ik4rusServiceHub.
    /// Never wipes user favorites, recents, or custom commands.
    /// </summary>
    public DesktopTemplatePreview ApplyAndComplete(SettingsStore settingsStore, Ik4rusServiceHub hub, IReadOnlyList<MonitorInfoModel> monitors)
    {
        var preview = BuildTemplatePreview(SelectedTemplateId, monitors);
        string safeTheme = BuiltInThemes.FindById(SelectedThemeId)?.Id ?? BuiltInThemes.DefaultThemeId;

        settingsStore.Update(s =>
        {
            s.Language = LocalizationService.NormalizeLanguage(SelectedLanguage);
            s.SelectedThemeId = safeTheme;
            s.DynamicCoreDisplayMode = SelectedCoreDisplayMode;
            if (!string.IsNullOrWhiteSpace(SelectedCoreMonitorDevice))
                s.PreferredMonitorDevice = SelectedCoreMonitorDevice;
            s.ActiveDesktopTemplateId = preview.Template.Id;
            s.ActiveProfileId = preview.Template.RecommendedProfileId;
            s.ActiveLayoutId = preview.GeneratedLayout.LayoutId;
            s.EnableClipboardHistory = EnableClipboardHistory;
            s.EnableNetworkWeather = EnableNetworkWeather;
            s.EnableNetworkCurrency = EnableNetworkCurrency;
            s.FirstRunCompleted = true;
        });

        hub.WidgetLayout.SaveLayout(preview.GeneratedLayout);
        hub.WidgetLayout.SwitchLayout(preview.GeneratedLayout.LayoutId);
        hub.Profiles.ActivateManual(preview.Template.RecommendedProfileId);
        hub.Weather.NetworkEnabled = EnableNetworkWeather;

        IsCompleted = true;
        return preview;
    }

    private static (MonitorInfoModel Left, MonitorInfoModel Center, MonitorInfoModel Right) ResolveMonitorSlots(IReadOnlyList<MonitorInfoModel> monitors)
    {
        if (monitors is null || monitors.Count == 0)
        {
            var fallback = new MonitorInfoModel(
                IntPtr.Zero, 1, @"\\.\DISPLAY1", "Primary", true,
                0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
            return (fallback, fallback, fallback);
        }

        var ordered = monitors.OrderBy(m => m.PixelLeft).ToList();
        var center = ordered.FirstOrDefault(m => m.IsPrimary) ?? ordered[ordered.Count / 2];
        var left = ordered.FirstOrDefault(m => !ReferenceEquals(m, center) && m.IsPortrait)
            ?? ordered.FirstOrDefault(m => m.PixelLeft < center.PixelLeft)
            ?? ordered[0];
        var right = ordered.LastOrDefault(m => !ReferenceEquals(m, center) && !ReferenceEquals(m, left))
            ?? ordered.LastOrDefault(m => m.PixelLeft > center.PixelLeft)
            ?? ordered[^1];

        return (left, center, right);
    }
}
