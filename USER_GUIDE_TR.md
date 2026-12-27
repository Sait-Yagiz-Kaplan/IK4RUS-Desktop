# IK4RUS Desktop — Kullanım Kılavuzu (V1.0-RC2 — Sürüm Adayı 2)

> **Durum Notu**: Bu belge **V1.0-RC2 (1.0.0-rc.2)** sürüm adayı için hazırlanmış Türkçe kullanım kılavuzudur. Taşınabilir paket (`dist\IK4RUS-Desktop-V1.0-RC2-win-x64\` / `IK4RUS-Desktop-V1.0-RC2-Portable.zip`) doğrudan çalıştırılabilir (.NET 8 Desktop Runtime gerektirir; bu bilgisayarda `8.0.31` doğrulandı). Önceki `V1.0-RC` ve `V0.3.5` sürümleri korunmuştur. Normal Windows oturumunda 6 global kısayol, canlı PDH VRAM ve GSMTC medya doğrulaması için taşınabilir klasördeki `IK4RUS-Verify.exe` aracını çalıştırabilirsiniz.

---

## 1. Hızlı Başlangıç
- **Doğrudan Çalıştırma**: `dist\IK4RUS-Desktop-V1.0-RC2-win-x64\IK4RUS.Desktop.exe`
- **Salt Okunur Sistem Doğrulaması**: `dist\IK4RUS-Desktop-V1.0-RC2-win-x64\IK4RUS-Verify.exe`
- Eski bir IK4RUS sürümü açıksa önce sistem tepsisinden kapatın veya `IK4RUS-Verify.exe --close-older` ile temiz şekilde kapatın. Ayarlarınız `%LocalAppData%\IK4RUS\Desktop\settings.json` konumunda otomatik yedekli (`.bak`) olarak korunur.

---

## 2. Temel Klavye Kısayolları (Varsayılan)

| Kısayol | İşlev |
|---|---|
| `Alt + Space` | **Command Space 3.0** — Uygulama, ayar, dosya, hesap makinesi, birim/döviz, renk ve `>` komutları |
| `Ctrl + Alt + Space` | **Control Center 2.0** — Ana ses, mikrofon, uygulama mikseri, profil, tema, performans ve hızlı işlemler |
| `Alt + Shift + E` | **Desktop Canvas Düzenleme Modu** — Widget sürükleme, 8 yönlü boyutlandırma, akıllı hizalama, kütüphane ve özelleştirme |
| `Alt + Shift + S` | **IK4RUS Shelf** — Geçici dosya/klasör/metin/URL rafı (orijinal dosyalara asla dokunmaz) |
| `Alt + V` | **IK4RUS Pano** — Yerel pano geçmişi (varsayılan KAPALI, isteğe bağlı DPAPI şifreli kayıt) |
| `Alt + Shift + W` | **IK4RUS Workspaces** — Çoklu monitör pencere düzenlerini tek tıkla geri yükleme |
| `Alt + Shift + R` | **Dynamic Core Konumlandırma** — Dynamic Core monitör / konum hızlı geçişi |

---

## 3. 18 Etkileşimli Masaüstü Widget'ı

1. **Saat**: 6 tasarım (`DotMatrix`, `MinimalDigital`, `Analog`, `FlipClock`, `Typography`, `Compact`), üstteki `Stil` ve `24h/12h` düğmeleriyle anında geçiş.
2. **Takvim**: `Gün / Hafta / Ay` görünüm geçişi, aylık takvimden gün seçimi, `+` ile hızlı etkinlik ekleme, `×` ile silme ve `.ics` desteği.
3. **Hava Durumu**: Çoklu şehir geçişi (`Şehir`), manuel yenileme (`↻`), Open-Meteo önbellek zaman damgası ve atıf (ağ isteği varsayılan kapalı).
4. **Pomodoro**: `25/5`, `50/10`, `90/20` şablonları, Başlat/Duraklat/Devam, Kısa/Uzun Mola ve dürüst **İptal** (erken iptal günlük hedefe veya tamamlanan oturum istatistiklerine eklenmez).
5. **Geri Sayım**: Çoklu hedef takibi, yıllık tekrar ve `+` ile hızlı hedef ekleme.
6. **Kronometre & Zamanlayıcı**: Kronometre ↔ Geri Sayım geçişi, Başlat/Duraklat/Devam/Sıfırla, Tur kayıtları, `1/5/10/15/30 dk` süre seçimi, Sesli/Sessiz uyarı, Dynamic Core bildirimi ve yeniden başlatmada süre koruması.
7. **Medya**: Dynamic Core ile tek paylaşımlı Windows GSMTC bağlantısı; albüm kapağı, yalnızca desteklenen oynatma kontrolleri, tıklanabilir ilerleme/seek, kaynak seçimi ve kontrast korumalı albüm rengi.
8. **Visualizer**: Tek paylaşımlı WASAPI loopback FFT motoru, 8 stil geçişi ve sessizlikte sıfır sahte hareket.
9. **Sistem İzleyici**: Canlı CPU/GPU/RAM/VRAM/Sıcaklık/Çalışma süresi ve canlı CPU mini grafiği (desteklenmeyen sensörler dürüstçe `--` gösterilir).
10. **Ağ**: Canlı indirme/yükleme hızları, adaptör seçici, oturum toplam veri ve canlı hız grafiği.
11. **Depolama**: Sabit diskler, kullanım çubukları ve düşük alan uyarısı.
12. **Görevler**: Etkileşimli onay kutuları, Enter ile hızlı görev ekleme, silme ve `Tümü / Aktif` filtresi.
13. **Yapışkan Notlar**: Doğrudan `Düzenle / Görünüm` geçişi, otomatik kayıt, çoklu not (`‹/›`) ve tıklanabilir Markdown onay kutuları.
14. **App Dock**: Gerçek uygulama ikonları, tıkla-başlat, sürükle-bırak ekleme ve sıralama, sağ tık menüsü (Başlat/Sabitle/Taşı/Kaldır), `+` ekleme ve çalışan uygulama göstergesi.
15. **Hızlı Klasörler**: Tek tıkla açma, sürükle-bırak ekleme, sağ tıkla ad/ikon değiştirme, katlanabilir klasör içerik önizlemesi ve kaldırma.
16. **Ses Mikseri**: Gerçek Windows Core Audio ana ses kaydırıcısı, sessize alma, mikrofon mute, çıkış cihazı seçimi (desteklenmiyorsa `ms-settings:sound` yönlendirmesi) ve gerçek uygulama ses oturumları.
17. **Fotoğraf Çerçevesi**: Yerel klasör seçimi, `Fit / Fill / Crop`, karıştırma (`Kar.`), `5s/15s/30s/60s` geçiş süresi, yumuşak crossfade ve sınırlı bellek önbelleği.
18. **Pil / Güç**: Gerçek Windows pil durumu; pilsiz masaüstü bilgisayarlarda gereksiz sorgu yapmaz.

---

## 4. Dynamic Core 2.0, 16 Tema & Command Space 3.0
- **Dynamic Core**: `Minimal`, `Classic`, `Extended`, `Floating` ve `Auto` modları; YouTube, YouTube Music, Spotify, Chrome, Edge, Zen Browser, Firefox, VLC ve Windows Media Player GSMTC desteği; tekerlek ile ses, orta tık oynat/duraklat, tam ekran ve Gaming profilinde otomatik gizleme.
- **16 Tema**: 10 koyu V0.3.5 teması + `Matrix`, `Midnight`, `Ember`, `Deep Ocean`, `Obsidian` ve tam açık tema `Porcelain` (tüm 18 widget'ta anlık canlı güncelleme ve >= 4.5:1 okunabilirlik).
- **Command Space Örnekleri**: `128 * 8`, `25 cm inch`, `150 eur try`, `#B5F5A2`, `> profil gaming`, `> pomodoro 45`, `> timer 10m`, `> tema porcelain`, `> görev rapor`, `> not toplantı`, `> widget saat`.

---

## 5. Gizlilik ve Güvenlik
- Telemetri yoktur; tüm veriler `%LocalAppData%\IK4RUS\Desktop` altında yerel tutulur.
- Pano geçmişi (DPAPI şifreli), ağ tabanlı Hava Durumu/Döviz, otomatik başlangıç ve Explorer sağ tık menüleri **varsayılan olarak KAPALIDIR**.
- `.iktheme`, `.iklayout`, `.ikprofile`, `.ikpreset` paketleri yalnızca doğrulanmış JSON verisi okur; asla kod veya betik çalıştırmaz.
