using System.Globalization;
using System.Text;

namespace IK4RUS.Desktop.Localization;

/// <summary>
/// Lightweight local localization service with Turkish ("tr") default and English ("en") option,
/// plus Turkish-aware diacritic folding for fast case-insensitive fuzzy search.
/// </summary>
public sealed class LocalizationService
{
    private static readonly CultureInfo TrCulture = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly CultureInfo EnCulture = CultureInfo.GetCultureInfo("en-US");

    private string _language = "tr";

    public static LocalizationService Instance { get; } = new();

    public string Language
    {
        get => _language;
        set
        {
            string normalized = NormalizeLanguage(value);
            if (_language == normalized) return;
            _language = normalized;
            LanguageChanged?.Invoke();
        }
    }

    public bool IsTurkish => _language == "tr";
    public CultureInfo Culture => IsTurkish ? TrCulture : EnCulture;

    public event Action? LanguageChanged;

    public static string NormalizeLanguage(string? lang)
    {
        if (!string.IsNullOrWhiteSpace(lang) && lang.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase))
            return "en";
        return "tr";
    }

    public string Get(string key)
    {
        if (IsTurkish && Tr.TryGetValue(key, out string? trVal)) return trVal;
        if (En.TryGetValue(key, out string? enVal)) return enVal;
        return key;
    }

    public string Format(string key, params object[] args) =>
        string.Format(Culture, Get(key), args);

    public string FormatShortDate(DateTime dt)
    {
        // e.g. "22 Ara, Sal" or "Dec 22, Tue"
        return IsTurkish
            ? dt.ToString("d MMM, ddd", TrCulture)
            : dt.ToString("MMM d, ddd", EnCulture);
    }

    public string FormatFullDate(DateTime dt)
    {
        // e.g. "22 Aralık 2026, Salı" or "Tuesday, December 22, 2026"
        return IsTurkish
            ? dt.ToString("d MMMM yyyy, dddd", TrCulture)
            : dt.ToString("dddd, MMMM d, yyyy", EnCulture);
    }

    /// <summary>
    /// Folds Turkish diacritics (ı/İ/ğ/ü/ş/ö/ç) and standard Latin accents to lowercase ASCII
    /// so searches like "gorunum", "ayarlar", "masaustu", "istanbul" match accurately.
    /// </summary>
    public static string FoldTurkish(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            sb.Append(c switch
            {
                'İ' or 'I' or 'ı' or 'i' => 'i',
                'Ğ' or 'ğ' => 'g',
                'Ü' or 'ü' => 'u',
                'Ş' or 'ş' => 's',
                'Ö' or 'ö' => 'o',
                'Ç' or 'ç' => 'c',
                'Â' or 'â' => 'a',
                'Î' or 'î' => 'i',
                'Û' or 'û' => 'u',
                _ => char.ToLowerInvariant(c)
            });
        }
        return sb.ToString();
    }

    private static readonly Dictionary<string, string> Tr = new(StringComparer.Ordinal)
    {
        // Command Space
        ["cmd.placeholder"] = "Ne yapmak istiyorsun?",
        ["cmd.favorites"] = "Favoriler",
        ["cmd.recent"] = "Son kullanılanlar",
        ["cmd.no_results"] = "Eşleşen sonuç bulunamadı",
        ["cmd.calc.copy_hint"] = "Enter · Kopyala",
        ["cmd.web.title"] = "\"{0}\" için web'de ara",
        ["cmd.web.subtitle"] = "Varsayılan tarayıcıda açılır",
        ["cmd.fav.remove"] = "Favorilerden kaldır",
        ["cmd.fav.open"] = "Aç",
        ["cmd.fav.empty"] = "Henüz favori yok · Bir uygulamada Ctrl+D ile ekle",
        ["cmd.fav.prev_page"] = "Önceki favoriler",
        ["cmd.fav.next_page"] = "Sonraki favoriler",
        ["cmd.quick.desktop"] = "Masaüstü",
        ["cmd.quick.downloads"] = "İndirilenler",
        ["cmd.quick.documents"] = "Belgeler",
        ["cmd.quick.win_settings"] = "Windows Ayarları",
        ["cmd.quick.ik4rus_settings"] = "IK4RUS Ayarları",
        ["cmd.path.folder"] = "Klasörü aç",
        ["cmd.path.file"] = "Dosyayı aç",
        ["cmd.uri.settings"] = "Windows Ayarları bağlantısı",

        // Windows Settings Items (Turkish searchable titles + subtitles)
        ["winset.display.title"] = "Ekran Ayarları",
        ["winset.display.sub"] = "Çözünürlük, ölçek, çoklu monitör",
        ["winset.sound.title"] = "Ses Ayarları",
        ["winset.sound.sub"] = "Çıkış cihazları ve ses düzeyi",
        ["winset.network.title"] = "Ağ ve İnternet",
        ["winset.network.sub"] = "Ethernet, Wi-Fi, VPN",
        ["winset.bluetooth.title"] = "Bluetooth ve Cihazlar",
        ["winset.bluetooth.sub"] = "Klavye, fare ve aksesuarlar",
        ["winset.apps.title"] = "Yüklü Uygulamalar",
        ["winset.apps.sub"] = "Uygulamaları yönet",
        ["winset.storage.title"] = "Depolama",
        ["winset.storage.sub"] = "Disk kullanımı ve temizleme",
        ["winset.update.title"] = "Windows Update",
        ["winset.update.sub"] = "Sistem güncellemeleri",
        ["winset.personalization.title"] = "Kişiselleştirme",
        ["winset.personalization.sub"] = "Tema, renk ve görev çubuğu",
        ["winset.power.title"] = "Güç ve Uyku",
        ["winset.power.sub"] = "Güç modu ve ekran süresi",
        ["winset.privacy.title"] = "Gizlilik ve Güvenlik",
        ["winset.privacy.sub"] = "İzinler, kamera, mikrofon",
        ["winset.gaming.title"] = "Oyun Modu",
        ["winset.gaming.sub"] = "Oyun ve yakalama tercihleri",
        ["winset.about.title"] = "Sistem Hakkında",
        ["winset.about.sub"] = "Cihaz özellikleri ve Windows sürümü",
        ["winset.ik4rus.title"] = "IK4RUS Ayarları",
        ["winset.ik4rus.sub"] = "Görünüm, kısayollar, monitörler",
        ["winset.taskmgr.title"] = "Görev Yöneticisi",
        ["winset.taskmgr.sub"] = "Çalışan işlemler ve performans",
        ["winset.snip.title"] = "Ekran Alıntısı",
        ["winset.snip.sub"] = "Ekran görüntüsü yakala",

        // Dynamic Core
        ["core.open_cmd"] = "Command Space",
        ["core.control_center"] = "Denetim Merkezi",
        ["core.settings"] = "Ayarlar",
        ["core.switch_monitor"] = "Monitör Değiştir",
        ["core.favorites"] = "Favoriler",
        ["core.favorites_empty"] = "Command Space üzerinden favori ekleyebilirsin",
        ["core.hide"] = "Dynamic Core'u Gizle",
        ["core.show"] = "Dynamic Core'u Göster",
        ["core.exit"] = "IK4RUS'tan Çık",
        ["core.tooltip.cmd"] = "Command Space'i aç",
        ["core.tooltip.cc"] = "Denetim Merkezi",
        ["core.tooltip.settings"] = "Ayarlar",
        ["core.tooltip.expand"] = "Genişlet",
        ["core.media.no_artist"] = "Bilinmeyen sanatçı",
        ["core.media.paused"] = "Duraklatıldı",
        ["core.media.playing"] = "Çalıyor",
        ["core.media.switch_source"] = "Kaynak değiştir",
        ["core.media.track_changed"] = "Şimdi çalıyor",
        ["core.volume.muted"] = "Sessiz",

        // Real Operation Notifications
        ["notif.favorited"] = "Favorilere eklendi · {0}",
        ["notif.unfavorited"] = "Favorilerden kaldırıldı · {0}",
        ["notif.copied"] = "Kopyalandı · {0}",
        ["notif.settings_saved"] = "Ayarlar kaydedildi",
        ["notif.monitor_switched"] = "Monitör · {0}",
        ["notif.reindexed"] = "{0} uygulama yenilendi",
        ["notif.reordered"] = "Favori sırası güncellendi",
        ["notif.already_running"] = "IK4RUS zaten çalışıyor",
        ["notif.hotkey_conflict"] = "Kısayol çakışması · {0}",

        // Hotkey Status (Localized)
        ["hotkey.active"] = "Etkin ({0})",
        ["hotkey.fallback"] = "{0} kullanımda · yedek {1} etkin",
        ["hotkey.conflict"] = "{0} çakışması (hata {1}) · tepsi menüsünü veya başka kısayolu kullan",
        ["hotkey.not_init"] = "Hazırlanmadı",

        // Clean Non-Technical DWM Status (Appearance) & Diagnostic Label (Advanced)
        ["dwm.active_clean"] = "Akrilik arka plan etkin",
        ["dwm.fallback_clean"] = "Dumanlı mat yüzey etkin",
        ["dwm.disabled_clean"] = "Kapalı · dumanlı mat yüzey",
        ["set.advanced.dwm_diag"] = "DWM arka plan tanılaması",
        ["set.advanced.single_instance"] = "Tek örnek koruması: Etkin (sürümden bağımsız · eski sürümler güvenle kapatılır)",

        // Settings Navigation
        ["nav.general"] = "Genel",
        ["nav.appearance"] = "Görünüm",
        ["nav.shortcuts"] = "Kısayollar",
        ["nav.dynamic_core"] = "Dynamic Core",
        ["nav.monitors"] = "Monitörler",
        ["nav.apps"] = "Uygulamalar",
        ["nav.advanced"] = "Gelişmiş",
        ["nav.about"] = "Hakkında",

        // Settings Window
        ["set.title"] = "Ayarlar",
        ["set.save"] = "Kaydet",
        ["set.close"] = "Kapat",
        ["set.saved"] = "Değişiklikler kaydedildi",
        ["set.general.lang"] = "Dil",
        ["set.general.lang_desc"] = "Arayüz dili anında uygulanır",
        ["set.general.web"] = "Web arama adresi",
        ["set.general.web_desc"] = "{query} yerine arama metni yerleştirilir",
        ["set.appearance.blur"] = "Windows 11 DWM bulanıklığı",
        ["set.appearance.blur_desc"] = "Desteklenen sistemlerde gerçek akrilik arka plan ister",
        ["set.appearance.blur_status"] = "DWM Durumu",
        ["set.appearance.motion"] = "Hareketi azalt",
        ["set.appearance.motion_desc"] = "Windows erişilebilirlik tercihine ek olarak animasyonları kısaltır",
        ["set.appearance.parallax"] = "İnce fare paralaksı",
        ["set.appearance.parallax_desc"] = "Command Space açıldığında 2-3 DIP yumuşak derinlik tepkisi",
        ["set.appearance.win_motion_on"] = "Windows animasyonları: Açık",
        ["set.appearance.win_motion_off"] = "Windows animasyonları: Azaltılmış (saygı duyuluyor)",
        ["set.appearance.accent"] = "Vurgu rengi",
        ["set.appearance.accent_desc"] = "Aktif seçimler, görselleştirici ve nokta matrisi vurgusu",
        ["set.appearance.opacity"] = "Panel opaklığı",
        ["set.appearance.speed"] = "Animasyon hızı",
        ["set.appearance.speed_fast"] = "Hızlı",
        ["set.appearance.speed_normal"] = "Normal",
        ["set.appearance.speed_relaxed"] = "Yumuşak",
        ["set.shortcuts.cc"] = "Denetim Merkezi kısayolu",
        ["set.core.width"] = "Müzik kapsül genişliği",
        ["set.core.expanded_width"] = "Genişletilmiş müzik genişliği",
        ["set.core.top_offset"] = "Üst boşluk (DIP)",
        ["set.core.album_color"] = "Albüm kapağı renk uyumu",
        ["set.core.album_color_desc"] = "Müzik modunda kapaktan ince ve dengeli vurgu tonu üretir",
        ["set.core.music_clock"] = "Müzik modunda saati göster",
        ["set.core.viz_mode"] = "Ses görselleştirici türü",
        ["set.core.viz_bars"] = "İnce Çubuklar",
        ["set.core.viz_dots"] = "Nokta Matrisi",
        ["set.core.viz_wave"] = "Dalga Formu",
        ["set.core.viz_density"] = "Görselleştirici yoğunluğu",
        ["set.core.viz_fps"] = "Genişletilmiş FPS",
        ["set.core.vol_step"] = "Tekerlek ses adımı (%)",
        ["set.core.notif_len"] = "Bildirim süresi (sn)",
        ["set.core.pause_idle"] = "Duraklatma sonrası bekleme (sn)",
        ["set.core.fs_behavior"] = "Tam ekran davranışı",
        ["set.core.fs_hide"] = "Tamamen gizle",
        ["set.core.fs_notices"] = "Yalnızca parça bildirimi",
        ["set.core.fs_keep"] = "Görünür tut",
        ["set.shortcuts.cmd"] = "Command Space kısayolu",
        ["set.shortcuts.fallback"] = "Çakışma durumunda güvenli yedek kısayol ata",
        ["set.shortcuts.reposition"] = "Dynamic Core monitör değiştirme",
        ["set.core.show"] = "Dynamic Core'u göster",
        ["set.core.show_desc"] = "Seçili monitörün üstünde canlı saat ve hızlı erişim",
        ["set.core.fullscreen"] = "Tam ekran oyun ve uygulamalarda gizle",
        ["set.core.fullscreen_desc"] = "Oyun sırasında tamamen görünmez olur",
        ["set.core.placement"] = "Konumlandırma",
        ["set.core.place_primary"] = "Birincil monitör",
        ["set.core.place_cursor"] = "İmlecin bulunduğu monitör",
        ["set.core.place_specific"] = "Belirli monitör",
        ["set.core.preview"] = "Canlı önizleme",
        ["set.core.preview_resting"] = "Normal",
        ["set.core.preview_hover"] = "Üzerine gelindiğinde",
        ["set.core.preview_notif"] = "Bildirim",
        ["set.monitors.hint"] = "Dynamic Core için hedef monitörü seçmek üzere ekrana tıkla",
        ["set.monitors.primary"] = "Birincil",
        ["set.monitors.core_here"] = "Dynamic Core",
        ["set.monitors.portrait"] = "Dikey",
        ["set.monitors.landscape"] = "Yatay",
        ["set.apps.indexed"] = "İndekslenen uygulamalar",
        ["set.apps.reindex"] = "Uygulamaları Yenile",
        ["set.apps.custom"] = "Özel komutlar",
        ["set.apps.custom_desc"] = "Sadece tanımlı uygulama, klasör veya URI hedefleri açılır",
        ["set.apps.name"] = "Ad",
        ["set.apps.target"] = "Hedef yol veya URI",
        ["set.apps.args"] = "Parametre",
        ["set.apps.add"] = "Ekle",
        ["set.apps.remove"] = "Kaldır",
        ["set.apps.need_fields"] = "Ad ve hedef alanlarını doldur",
        ["set.apps.clear_recent"] = "Son kullanılanları temizle",
        ["set.advanced.config_path"] = "Ayar dosyası",
        ["set.advanced.open_folder"] = "Veri klasörünü aç",
        ["set.advanced.cache"] = "Simge önbelleği",
        ["set.advanced.clear_cache"] = "Önbelleği temizle",
        ["set.advanced.privacy"] = "Taşınabilir çalışma · Windows kabuğu, kayıt defteri ve otomatik başlatma değiştirilmez.",
        ["set.about.tagline"] = "Windows 11 için sakin, hassas ve yerel masaüstü katmanı.",
        ["set.about.fonts"] = "Tipografi: Inter & JetBrains Mono (SIL OFL, yerel paket) · Özel 5x7 nokta matrisi",
        ["set.about.local"] = "Veriler yalnızca yerel klasörde saklanır. Bulut veya telemetri yoktur.",

        // Tray
        ["tray.cmd"] = "Command Space ({0})",
        ["tray.cc"] = "Denetim Merkezi ({0})",
        ["tray.show_core"] = "Dynamic Core'u Göster",
        ["tray.next_monitor"] = "Dynamic Core Monitörünü Değiştir",
        ["tray.settings"] = "Ayarlar...",
        ["tray.reindex"] = "Uygulamaları Yenile",
        ["tray.exit"] = "Çıkış",

        // Control Center & System Monitor (P4 / P5)
        ["cc.title"] = "Denetim Merkezi",
        ["cc.master_volume"] = "Ana Ses",
        ["cc.output_devices"] = "Çıkış Cihazı",
        ["cc.mic"] = "Mikrofon",
        ["cc.mic_muted"] = "Sessiz",
        ["cc.mic_active"] = "Açık",
        ["cc.mic_none"] = "Mikrofon yok",
        ["cc.app_mixer"] = "Uygulama Sesleri",
        ["cc.app_mixer_empty"] = "Etkin uygulama ses oturumu yok",
        ["cc.brightness"] = "Ekran Parlaklığı",
        ["cc.brightness_fallback"] = "DDC/CI desteklenmiyor · Ekran Ayarları",
        ["cc.sound_settings"] = "Windows Ses Ayarları",
        ["cc.switch_unsupported"] = "Doğrudan geçiş desteklenmiyor · Ses Ayarları açıldı",
        ["cc.switched_device"] = "Ses çıkışı · {0}",
        ["cc.switched_mic"] = "Mikrofon · {0}",
        ["cc.bluetooth"] = "Bluetooth",
        ["cc.network"] = "Ağ",
        ["cc.display"] = "Ekran",
        ["cc.appearance"] = "Görünüm",
        ["cc.sysmon"] = "Sistem İzleyici",
        ["cc.sysmon_cpu"] = "İşlemci",
        ["cc.sysmon_gpu"] = "Grafik",
        ["cc.sysmon_ram"] = "Bellek",
        ["cc.sysmon_disk"] = "Disk",
        ["cc.sysmon_net"] = "Ağ",
        ["cc.sysmon_uptime"] = "Çalışma Süresi",
        ["cc.sysmon_na"] = "Erişilemiyor",
        ["cc.sysmon_sensor_note"] = "Bazı sıcaklık sensörleri yönetici veya çekirdek sürücüsü olmadan erişilemeyebilir.",

        // Desktop Canvas Edit HUD, Gallery & Inspector
        ["canvas.edit_mode"] = "DÜZENLEME",
        ["canvas.grid_short"] = "IZGARA",
        ["canvas.sel_short"] = "SEÇİLİ",
        ["canvas.add_widget"] = "+ Widget",
        ["canvas.add_widget_a11y"] = "Widget galerisini aç veya kapat",
        ["canvas.grid_btn"] = "Izgara {0}px",
        ["canvas.grid_tip"] = "Hizalama ızgarası adımı (4 / 8 / 16 / 24 DIP)",
        ["canvas.group"] = "Grupla",
        ["canvas.group_tip"] = "Seçili widget'ları grupla (Ctrl+G)",
        ["canvas.dist_h"] = "Yatay Dağıt",
        ["canvas.dist_h_tip"] = "Seçili widget'ları yatayda eşit dağıt (Ctrl+Shift+H)",
        ["canvas.dist_v"] = "Dikey Dağıt",
        ["canvas.dist_v_tip"] = "Seçili widget'ları dikeyde eşit dağıt (Ctrl+Shift+V)",
        ["canvas.undo"] = "↶ Geri Al",
        ["canvas.undo_tip"] = "Geri Al (Ctrl+Z)",
        ["canvas.redo"] = "↷ İleri Al",
        ["canvas.redo_tip"] = "İleri Al (Ctrl+Y)",
        ["canvas.snapshots_tip"] = "Düzen anlık görüntüleri",
        ["canvas.add_snap"] = "+ Anlık",
        ["canvas.add_snap_tip"] = "Yeni düzen anlık görüntüsü kaydet",
        ["canvas.snap_saved"] = "Düzen anlık görüntüsü kaydedildi · {0}",
        ["canvas.export"] = "Dışa Aktar",
        ["canvas.export_title"] = "Düzeni Dışa Aktar (.iklayout)",
        ["canvas.import"] = "İçe Aktar",
        ["canvas.import_title"] = "Düzen İçe Aktar (.iklayout)",
        ["canvas.done"] = "Bitti (Esc)",
        ["canvas.done_tip"] = "Düzenleme modundan çık (Esc)",
        ["canvas.gallery_title"] = "WİDGET GALERİSİ ({0})",
        ["canvas.size_label"] = "Boyut:",
        ["canvas.size_s_tip"] = "Küçük (0.85x)",
        ["canvas.size_m_tip"] = "Standart (1.0x)",
        ["canvas.size_l_tip"] = "Büyük (1.25x)",
        ["canvas.gallery_search"] = "Widget ara...",
        ["canvas.gallery_item_tip"] = "{0} · Tıkla veya tuvale sürükle",
        ["canvas.inspector_title"] = "ÖZELLEŞTİR · {0}",
        ["canvas.insp_borderless"] = "Çerçevesiz Şeffaf",
        ["canvas.insp_lock"] = "Konumu Kilitle",
        ["canvas.insp_clickthrough"] = "Tıklama Geçirgen",
        ["canvas.insp_opacity"] = "Opaklık",
        ["canvas.insp_scale"] = "Ölçek",
        ["canvas.insp_radius"] = "Köşe Yuvarlaklığı",
        ["canvas.insp_theme"] = "Tema Geçersiz Kılma",
        ["canvas.insp_theme_default"] = "(Varsayılan)",
        ["canvas.insp_note"] = "Gösterilecek Not",
        ["canvas.insp_note_auto"] = "(Otomatik · Son Not)",
        ["canvas.insp_timezone"] = "Saat Dilimi",
        ["canvas.insp_timezone_local"] = "(Yerel Saat Dilimi)",
        ["canvas.insp_close"] = "Denetçiyi Kapat"
    };

    private static readonly Dictionary<string, string> En = new(StringComparer.Ordinal)
    {
        // Command Space
        ["cmd.placeholder"] = "What would you like to do?",
        ["cmd.favorites"] = "Favorites",
        ["cmd.recent"] = "Recent",
        ["cmd.no_results"] = "No matching results",
        ["cmd.calc.copy_hint"] = "Enter · Copy",
        ["cmd.web.title"] = "Search web for \"{0}\"",
        ["cmd.web.subtitle"] = "Opens in your default browser",
        ["cmd.fav.remove"] = "Remove from favorites",
        ["cmd.fav.open"] = "Open",
        ["cmd.fav.empty"] = "No favorites yet · Press Ctrl+D on any result to pin",
        ["cmd.fav.prev_page"] = "Previous favorites",
        ["cmd.fav.next_page"] = "Next favorites",
        ["cmd.quick.desktop"] = "Desktop",
        ["cmd.quick.downloads"] = "Downloads",
        ["cmd.quick.documents"] = "Documents",
        ["cmd.quick.win_settings"] = "Windows Settings",
        ["cmd.quick.ik4rus_settings"] = "IK4RUS Settings",
        ["cmd.path.folder"] = "Open folder",
        ["cmd.path.file"] = "Open file",
        ["cmd.uri.settings"] = "Windows Settings URI",

        // Windows Settings Items
        ["winset.display.title"] = "Display Settings",
        ["winset.display.sub"] = "Resolution, scale, multiple monitors",
        ["winset.sound.title"] = "Sound Settings",
        ["winset.sound.sub"] = "Output devices and volume mixer",
        ["winset.network.title"] = "Network & Internet",
        ["winset.network.sub"] = "Ethernet, Wi-Fi, VPN",
        ["winset.bluetooth.title"] = "Bluetooth & Devices",
        ["winset.bluetooth.sub"] = "Keyboards, mice, accessories",
        ["winset.apps.title"] = "Installed Apps",
        ["winset.apps.sub"] = "Manage Windows applications",
        ["winset.storage.title"] = "Storage",
        ["winset.storage.sub"] = "Disk usage and cleanup",
        ["winset.update.title"] = "Windows Update",
        ["winset.update.sub"] = "System updates and history",
        ["winset.personalization.title"] = "Personalization",
        ["winset.personalization.sub"] = "Theme, color, taskbar",
        ["winset.power.title"] = "Power & Sleep",
        ["winset.power.sub"] = "Power mode and screen timers",
        ["winset.privacy.title"] = "Privacy & Security",
        ["winset.privacy.sub"] = "Permissions, camera, microphone",
        ["winset.gaming.title"] = "Game Mode",
        ["winset.gaming.sub"] = "Gaming and capture preferences",
        ["winset.about.title"] = "System About",
        ["winset.about.sub"] = "Device specs and Windows version",
        ["winset.ik4rus.title"] = "IK4RUS Settings",
        ["winset.ik4rus.sub"] = "Appearance, shortcuts, monitors",
        ["winset.taskmgr.title"] = "Task Manager",
        ["winset.taskmgr.sub"] = "Processes and performance",
        ["winset.snip.title"] = "Snipping Tool",
        ["winset.snip.sub"] = "Capture screen region",

        // Dynamic Core
        ["core.open_cmd"] = "Command Space",
        ["core.control_center"] = "Control Center",
        ["core.settings"] = "Settings",
        ["core.switch_monitor"] = "Switch Monitor",
        ["core.favorites"] = "Favorites",
        ["core.favorites_empty"] = "Pin favorites from Command Space",
        ["core.hide"] = "Hide Dynamic Core",
        ["core.show"] = "Show Dynamic Core",
        ["core.exit"] = "Exit IK4RUS",
        ["core.tooltip.cmd"] = "Open Command Space",
        ["core.tooltip.cc"] = "Control Center",
        ["core.tooltip.settings"] = "Settings",
        ["core.tooltip.expand"] = "Expand",
        ["core.media.no_artist"] = "Unknown artist",
        ["core.media.paused"] = "Paused",
        ["core.media.playing"] = "Playing",
        ["core.media.switch_source"] = "Switch source",
        ["core.media.track_changed"] = "Now playing",
        ["core.volume.muted"] = "Muted",

        // Real Operation Notifications
        ["notif.favorited"] = "Added to favorites · {0}",
        ["notif.unfavorited"] = "Removed from favorites · {0}",
        ["notif.copied"] = "Copied · {0}",
        ["notif.settings_saved"] = "Settings saved",
        ["notif.monitor_switched"] = "Monitor · {0}",
        ["notif.reindexed"] = "Refreshed {0} apps",
        ["notif.reordered"] = "Favorites reordered",
        ["notif.already_running"] = "IK4RUS is already running",
        ["notif.hotkey_conflict"] = "Shortcut conflict · {0}",

        // Hotkey Status (Localized)
        ["hotkey.active"] = "Active ({0})",
        ["hotkey.fallback"] = "{0} in use · fallback {1} active",
        ["hotkey.conflict"] = "Conflict registering {0} (error {1}) · use tray or choose another shortcut",
        ["hotkey.not_init"] = "Not initialized",

        // Clean Non-Technical DWM Status (Appearance) & Diagnostic Label (Advanced)
        ["dwm.active_clean"] = "Acrylic backdrop active",
        ["dwm.fallback_clean"] = "Smoked matte surface active",
        ["dwm.disabled_clean"] = "Off · smoked matte surface",
        ["set.advanced.dwm_diag"] = "DWM backdrop diagnostics",
        ["set.advanced.single_instance"] = "Single-instance guard: Active (version-independent · closes older instances cleanly)",

        // Settings Navigation
        ["nav.general"] = "General",
        ["nav.appearance"] = "Appearance",
        ["nav.shortcuts"] = "Shortcuts",
        ["nav.dynamic_core"] = "Dynamic Core",
        ["nav.monitors"] = "Monitors",
        ["nav.apps"] = "Apps",
        ["nav.advanced"] = "Advanced",
        ["nav.about"] = "About",

        // Settings Window
        ["set.title"] = "Settings",
        ["set.save"] = "Save",
        ["set.close"] = "Close",
        ["set.saved"] = "Changes saved",
        ["set.general.lang"] = "Language",
        ["set.general.lang_desc"] = "Interface language updates immediately",
        ["set.general.web"] = "Web search URL",
        ["set.general.web_desc"] = "{query} is replaced with your search text",
        ["set.appearance.blur"] = "Windows 11 DWM blur",
        ["set.appearance.blur_desc"] = "Requests hardware acrylic backdrop on supported systems",
        ["set.appearance.blur_status"] = "DWM Status",
        ["set.appearance.motion"] = "Reduce motion",
        ["set.appearance.motion_desc"] = "Shortens transitions in addition to Windows accessibility settings",
        ["set.appearance.parallax"] = "Subtle pointer parallax",
        ["set.appearance.parallax_desc"] = "Gentle 2-3 DIP spatial depth response in Command Space",
        ["set.appearance.win_motion_on"] = "Windows animations: Enabled",
        ["set.appearance.win_motion_off"] = "Windows animations: Reduced (honored)",
        ["set.appearance.accent"] = "Accent color",
        ["set.appearance.accent_desc"] = "Active selections, visualizer, and dot-matrix highlight",
        ["set.appearance.opacity"] = "Panel opacity",
        ["set.appearance.speed"] = "Animation speed",
        ["set.appearance.speed_fast"] = "Fast",
        ["set.appearance.speed_normal"] = "Normal",
        ["set.appearance.speed_relaxed"] = "Relaxed",
        ["set.shortcuts.cc"] = "Control Center shortcut",
        ["set.core.width"] = "Music capsule width",
        ["set.core.expanded_width"] = "Expanded music width",
        ["set.core.top_offset"] = "Top offset (DIP)",
        ["set.core.album_color"] = "Album cover color tint",
        ["set.core.album_color_desc"] = "Derives a subtle balanced accent rim from active artwork",
        ["set.core.music_clock"] = "Show clock in music compact mode",
        ["set.core.viz_mode"] = "Audio visualizer style",
        ["set.core.viz_bars"] = "Thin Bars",
        ["set.core.viz_dots"] = "Dot Matrix",
        ["set.core.viz_wave"] = "Waveform",
        ["set.core.viz_density"] = "Visualizer density",
        ["set.core.viz_fps"] = "Expanded FPS",
        ["set.core.vol_step"] = "Wheel volume step (%)",
        ["set.core.notif_len"] = "Notification duration (s)",
        ["set.core.pause_idle"] = "Paused return-to-idle delay (s)",
        ["set.core.fs_behavior"] = "Fullscreen behavior",
        ["set.core.fs_hide"] = "Hide completely",
        ["set.core.fs_notices"] = "Track notices only",
        ["set.core.fs_keep"] = "Keep visible",
        ["set.shortcuts.cmd"] = "Command Space shortcut",
        ["set.shortcuts.fallback"] = "Assign safe fallback shortcut on conflict",
        ["set.shortcuts.reposition"] = "Switch Dynamic Core monitor",
        ["set.core.show"] = "Show Dynamic Core",
        ["set.core.show_desc"] = "Live dot-matrix clock and quick controls at top of display",
        ["set.core.fullscreen"] = "Hide in fullscreen games & apps",
        ["set.core.fullscreen_desc"] = "Completely hidden while gaming or presenting",
        ["set.core.placement"] = "Placement",
        ["set.core.place_primary"] = "Primary monitor",
        ["set.core.place_cursor"] = "Cursor monitor",
        ["set.core.place_specific"] = "Specific monitor",
        ["set.core.preview"] = "Live preview",
        ["set.core.preview_resting"] = "Resting",
        ["set.core.preview_hover"] = "Hover",
        ["set.core.preview_notif"] = "Notification",
        ["set.monitors.hint"] = "Click a display to assign Dynamic Core to that monitor",
        ["set.monitors.primary"] = "Primary",
        ["set.monitors.core_here"] = "Dynamic Core",
        ["set.monitors.portrait"] = "Portrait",
        ["set.monitors.landscape"] = "Landscape",
        ["set.apps.indexed"] = "Indexed apps",
        ["set.apps.reindex"] = "Refresh Apps",
        ["set.apps.custom"] = "Custom commands",
        ["set.apps.custom_desc"] = "Only explicitly configured apps, folders, or URIs are launched",
        ["set.apps.name"] = "Name",
        ["set.apps.target"] = "Target path or URI",
        ["set.apps.args"] = "Args",
        ["set.apps.add"] = "Add",
        ["set.apps.remove"] = "Remove",
        ["set.apps.need_fields"] = "Enter both name and target",
        ["set.apps.clear_recent"] = "Clear recent items",
        ["set.advanced.config_path"] = "Configuration file",
        ["set.advanced.open_folder"] = "Open data folder",
        ["set.advanced.cache"] = "Icon cache",
        ["set.advanced.clear_cache"] = "Clear cache",
        ["set.advanced.privacy"] = "Portable execution · Windows shell, registry, and auto-start remain untouched.",
        ["set.about.tagline"] = "A quiet, tactile local desktop layer for Windows 11.",
        ["set.about.fonts"] = "Typography: Inter & JetBrains Mono (SIL OFL, bundled locally) · Custom 5x7 dot matrix",
        ["set.about.local"] = "All data stays strictly local. Zero cloud services or telemetry.",

        // Tray
        ["tray.cmd"] = "Command Space ({0})",
        ["tray.cc"] = "Control Center ({0})",
        ["tray.show_core"] = "Show Dynamic Core",
        ["tray.next_monitor"] = "Move Dynamic Core Monitor",
        ["tray.settings"] = "Settings...",
        ["tray.reindex"] = "Refresh Apps",
        ["tray.exit"] = "Exit",

        // Control Center & System Monitor (P4 / P5)
        ["cc.title"] = "Control Center",
        ["cc.master_volume"] = "Master Volume",
        ["cc.output_devices"] = "Output Device",
        ["cc.mic"] = "Microphone",
        ["cc.mic_muted"] = "Muted",
        ["cc.mic_active"] = "Active",
        ["cc.mic_none"] = "No microphone",
        ["cc.app_mixer"] = "App Mixer",
        ["cc.app_mixer_empty"] = "No active app audio sessions",
        ["cc.brightness"] = "Display Brightness",
        ["cc.brightness_fallback"] = "DDC/CI unsupported · Display Settings",
        ["cc.sound_settings"] = "Windows Sound Settings",
        ["cc.switch_unsupported"] = "Direct switch unsupported · Opened Sound Settings",
        ["cc.switched_device"] = "Audio output · {0}",
        ["cc.switched_mic"] = "Microphone · {0}",
        ["cc.bluetooth"] = "Bluetooth",
        ["cc.network"] = "Network",
        ["cc.display"] = "Display",
        ["cc.appearance"] = "Appearance",
        ["cc.sysmon"] = "System Monitor",
        ["cc.sysmon_cpu"] = "CPU",
        ["cc.sysmon_gpu"] = "GPU",
        ["cc.sysmon_ram"] = "RAM",
        ["cc.sysmon_disk"] = "Disk",
        ["cc.sysmon_net"] = "Network",
        ["cc.sysmon_uptime"] = "Uptime",
        ["cc.sysmon_na"] = "N/A",
        ["cc.sysmon_sensor_note"] = "Some thermal sensors require driver access and remain unavailable without elevation.",

        // Desktop Canvas Edit HUD, Gallery & Inspector
        ["canvas.edit_mode"] = "EDIT MODE",
        ["canvas.grid_short"] = "GRID",
        ["canvas.sel_short"] = "SEL",
        ["canvas.add_widget"] = "+ Widget",
        ["canvas.add_widget_a11y"] = "Toggle widget gallery drawer",
        ["canvas.grid_btn"] = "Grid {0}px",
        ["canvas.grid_tip"] = "Snap grid preset (4 / 8 / 16 / 24 DIP)",
        ["canvas.group"] = "Group",
        ["canvas.group_tip"] = "Group selected widgets (Ctrl+G)",
        ["canvas.dist_h"] = "Dist H",
        ["canvas.dist_h_tip"] = "Distribute selected widgets horizontally (Ctrl+Shift+H)",
        ["canvas.dist_v"] = "Dist V",
        ["canvas.dist_v_tip"] = "Distribute selected widgets vertically (Ctrl+Shift+V)",
        ["canvas.undo"] = "↶ Undo",
        ["canvas.undo_tip"] = "Undo (Ctrl+Z)",
        ["canvas.redo"] = "↷ Redo",
        ["canvas.redo_tip"] = "Redo (Ctrl+Y)",
        ["canvas.snapshots_tip"] = "Layout Snapshots",
        ["canvas.add_snap"] = "+ Snap",
        ["canvas.add_snap_tip"] = "Save new layout snapshot",
        ["canvas.snap_saved"] = "Layout snapshot saved · {0}",
        ["canvas.export"] = "Export",
        ["canvas.export_title"] = "Export Layout (.iklayout)",
        ["canvas.import"] = "Import",
        ["canvas.import_title"] = "Import Layout (.iklayout)",
        ["canvas.done"] = "Done (Esc)",
        ["canvas.done_tip"] = "Exit edit mode (Esc)",
        ["canvas.gallery_title"] = "WIDGET GALLERY ({0})",
        ["canvas.size_label"] = "Size:",
        ["canvas.size_s_tip"] = "Compact (0.85x)",
        ["canvas.size_m_tip"] = "Standard (1.0x)",
        ["canvas.size_l_tip"] = "Detailed (1.25x)",
        ["canvas.gallery_search"] = "Search widgets...",
        ["canvas.gallery_item_tip"] = "{0} · Click or drag to canvas",
        ["canvas.inspector_title"] = "CUSTOMIZE · {0}",
        ["canvas.insp_borderless"] = "Borderless Transparent",
        ["canvas.insp_lock"] = "Lock Position",
        ["canvas.insp_clickthrough"] = "Click-Through",
        ["canvas.insp_opacity"] = "Opacity",
        ["canvas.insp_scale"] = "Scale",
        ["canvas.insp_radius"] = "Corner Radius",
        ["canvas.insp_theme"] = "Theme Override",
        ["canvas.insp_theme_default"] = "(Default)",
        ["canvas.insp_note"] = "Displayed Note",
        ["canvas.insp_note_auto"] = "(Auto · Latest Note)",
        ["canvas.insp_timezone"] = "Time Zone",
        ["canvas.insp_timezone_local"] = "(Local Time Zone)",
        ["canvas.insp_close"] = "Close Inspector"
    };
}
