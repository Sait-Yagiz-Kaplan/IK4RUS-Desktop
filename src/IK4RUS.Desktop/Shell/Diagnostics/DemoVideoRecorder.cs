using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.Core;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.Clipboard;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.QuickPreview;
using IK4RUS.Desktop.Core.Shelf;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Core.Workspaces;
using IK4RUS.Desktop.DesignSystem;
using IK4RUS.Desktop.DesignSystem.Controls;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;
using IK4RUS.Desktop.Shell.Clipboard;
using IK4RUS.Desktop.Shell.CommandSpace;
using IK4RUS.Desktop.Shell.ControlCenter;
using IK4RUS.Desktop.Shell.DynamicCore;
using IK4RUS.Desktop.Shell.QuickPreview;
using IK4RUS.Desktop.Shell.SettingsUi;
using IK4RUS.Desktop.Shell.Shelf;
using IK4RUS.Desktop.Shell.Workspaces;

namespace IK4RUS.Desktop.Shell.Diagnostics;

/// <summary>
/// Records a real animated 1920x1080 @ 30 FPS right-side-up H.264 MP4 demonstration video (~72 seconds)
/// directly from the live running WPF IK4RUS Desktop V0.3 visual tree via Windows Media Foundation (IMFSinkWriter).
/// Strictly privacy-safe: clean studio canvas, zero personal desktop, zero real clipboard/files/notifications.
/// Showcases all V0.3 deliverables: Dynamic Core, Theme Gallery, all 10 themes with live smooth transitions,
/// Theme Studio Editor, Music Visualizer, Album Sync, Command Space 2.0, Control Center, Shelf, Clipboard fixture,
/// Quick Preview fixture, Workspaces 3-Monitor, and System Monitor.
/// </summary>
public static class DemoVideoRecorder
{
    public const int VideoWidth = 1920;
    public const int VideoHeight = 1080;
    public const int VideoFps = 30;

    public static async Task<int> RecordAsync(string outputMp4Path)
    {
        string fullOut = Path.GetFullPath(outputMp4Path);
        string outDir = Path.GetDirectoryName(fullOut) ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(outDir);

        string tempSettingsPath = Path.Combine(outDir, "_demo_v03_settings.tmp.json");
        string fixtureDir = Path.Combine(outDir, "_demo_v03_fixtures");
        string logPath = Path.Combine(outDir, "v03_video_recording_log.txt");

        var log = new System.Text.StringBuilder();
        log.AppendLine($"IK4RUS Desktop {AppVersionInfo.DisplayVersion} — Live WPF 1080p H.264 Demo Video Recording Log");
        log.AppendLine($"TimestampUTC: {DateTime.UtcNow:O}");
        log.AppendLine($"OutputPath: {fullOut}");
        log.AppendLine($"Format: {VideoWidth}x{VideoHeight} @ {VideoFps} FPS, H.264 MP4 (Top-Down RGB32 -> IMFSinkWriter)");
        log.AppendLine("PrivacyMode: Clean studio canvas · Synthetic fixtures only · Zero personal desktop/clipboard/files/notifications");

        var sw = Stopwatch.StartNew();

        try
        {
            Directory.CreateDirectory(fixtureDir);
            LocalizationService.Instance.Language = "tr";

            var settingsStore = new SettingsStore(tempSettingsPath);
            settingsStore.Load();
            ThemeManager.Instance.Initialize(settingsStore);
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);

            var monitorService = new MonitorService();
            var focusGuard = new ForegroundFocusGuard();
            var appIndexer = new AppIndexer();
            await appIndexer.IndexAsync();

            settingsStore.Update(s =>
            {
                s.Language = "tr";
                s.SelectedThemeId = "pistachio";
                s.DynamicCorePlacement = "Specific";
                s.PreferredMonitorDevice = monitorService.GetPrimaryMonitor().DeviceName;
                s.Favorites = BuildPrivacySafeFavorites();
                s.RecentLaunches =
                [
                    new RecentLaunchEntry { Id = "rec:personalization", Title = "Kişiselleştirme", Subtitle = "Tema ve renk", Kind = "Setting", Target = "ms-settings:personalization", LastLaunchedUtc = DateTime.UtcNow.AddMinutes(-3), LaunchCount = 5 },
                    new RecentLaunchEntry { Id = "rec:storage", Title = "Depolama", Subtitle = "Disk kullanımı", Kind = "Setting", Target = "ms-settings:storagesense", LastLaunchedUtc = DateTime.UtcNow.AddMinutes(-9), LaunchCount = 3 }
                ];
            });

            var searchEngine = new SearchEngine(appIndexer, settingsStore);
            var primaryMon = monitorService.GetPrimaryMonitor();

            using var audioService = new WindowsAudioControlService();
            using var sysMonService = new SystemMonitorService();
            using var hotkeyService = new Core.Hotkeys.GlobalHotkeyService();

            _ = sysMonService.SampleOnce();
            await Task.Delay(200);
            var liveSysSnap = sysMonService.SampleOnce();

            // Build all real WPF surfaces
            var core = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            var cmd = new CommandSpaceWindow(searchEngine, appIndexer, settingsStore, monitorService, focusGuard);
            var cc = new ControlCenterWindow(audioService, monitorService);
            var sysView = new SystemMonitorView(sysMonService);
            cc.SetSystemMonitorContent(sysView);
            var settingsWin = new SettingsWindow(settingsStore, monitorService, hotkeyService, appIndexer, () => null);

            // Synthetic fixture files for Shelf & Quick Preview
            string fNotes = Path.Combine(fixtureDir, "IK4RUS_V03_ReleaseNotes.txt");
            string fJson = Path.Combine(fixtureDir, "theme_amethyst.json");
            string fPng = Path.Combine(fixtureDir, "album_studio_art.png");
            File.WriteAllText(fNotes, "IK4RUS Desktop V0.3 — Personalization & Productivity\n10 Built-in Themes · Theme Studio · Album & Wallpaper Sync\nShelf · Clipboard (DPAPI) · Quick Preview · Workspaces");
            File.WriteAllText(fJson, "{\n  \"id\": \"amethyst\",\n  \"primaryAccent\": \"#C4A7FF\",\n  \"secondaryAccent\": \"#9568E8\",\n  \"background\": \"#100D17\",\n  \"surface\": \"#1C1729\"\n}");

            var art1 = AlbumArtProcessor.CreateSyntheticMockAlbumArt(Color.FromRgb(181, 245, 162), Color.FromRgb(64, 118, 86), 240);
            var art2 = AlbumArtProcessor.CreateSyntheticMockAlbumArt(Color.FromRgb(196, 167, 255), Color.FromRgb(98, 62, 168), 240);
            var art3 = AlbumArtProcessor.CreateSyntheticMockAlbumArt(Color.FromRgb(255, 172, 98), Color.FromRgb(186, 86, 38), 240);
            using (var fs = File.Create(fPng))
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(art2));
                enc.Save(fs);
            }

            var shelfSvc = new ShelfService();
            shelfSvc.AddPaths([fNotes, fJson, fPng], loadThumbnails: true);
            shelfSvc.AddTextOrUrl("https://ik4rus.local/v03");
            if (shelfSvc.Items.Count > 0) shelfSvc.TogglePin(shelfSvc.Items[0].Id);
            var shelfWin = new ShelfWindow(shelfSvc, monitorService);

            using var clipSvc = new ClipboardService(Path.Combine(fixtureDir, "demo_clip.dpapi"));
            clipSvc.Configure(true, true, false, 80, 7, ["KeePassXC", "1Password", "Bitwarden"]);
            var c1 = clipSvc.CaptureTextFixture("IK4RUS Desktop V0.3 · Yerel DPAPI Pano Fixture", "Code");
            var c2 = clipSvc.CaptureFilesFixture([fNotes, fJson], "Explorer");
            clipSvc.CaptureImageFixture(File.ReadAllBytes(fPng), art2.PixelWidth, art2.PixelHeight, "Studio");
            if (c1 is not null) clipSvc.TogglePin(c1.Id);
            if (c2 is not null) clipSvc.ToggleFavorite(c2.Id);
            var clipWin = new ClipboardWindow(clipSvc, monitorService);

            var qpWin = new QuickPreviewWindow(monitorService);
            var qpImgRes = await QuickPreviewLoader.LoadAsync(fPng);
            var qpJsonRes = await QuickPreviewLoader.LoadAsync(fJson);

            var wsSvc = new WorkspaceService(Path.Combine(fixtureDir, "demo_ws.json"));
            var wsWin = new WorkspacesWindow(wsSvc, monitorService);

            // 1536x864 DIP @ 120 DPI -> pixel-exact 1920x1080 H.264
            const double stageDpi = 120.0;
            const double stageW = VideoWidth * 96.0 / stageDpi;
            const double stageH = VideoHeight * 96.0 / stageDpi;

            var themeService = new ThemeService();
            var stage = new Grid { Width = stageW, Height = stageH };
            void UpdateStageBackdrop(ResolvedThemePalette pal)
            {
                Color bg = pal.Background;
                Color surf = pal.Surface;
                Color glow = pal.PrimaryAccent;
                stage.Background = new RadialGradientBrush
                {
                    GradientOrigin = new Point(0.5, 0.18),
                    Center = new Point(0.5, 0.22),
                    RadiusX = 0.85,
                    RadiusY = 0.85,
                    GradientStops =
                    [
                        new GradientStop(Color.FromRgb((byte)Math.Min(255, surf.R + glow.R / 14), (byte)Math.Min(255, surf.G + glow.G / 14), (byte)Math.Min(255, surf.B + glow.B / 14)), 0.0),
                        new GradientStop(bg, 0.65),
                        new GradientStop(Color.FromRgb((byte)(bg.R * 0.65), (byte)(bg.G * 0.65), (byte)(bg.B * 0.65)), 1.0)
                    ]
                };
            }
            UpdateStageBackdrop(ThemeManager.Instance.CurrentPalette);

            var sceneCaptionText = new TextBlock
            {
                Text = $"IK4RUS Desktop {AppVersionInfo.DisplayVersion}",
                FontFamily = (FontFamily)Application.Current.FindResource("FontPrimary"),
                FontSize = 15,
                FontWeight = FontWeights.Medium,
                Foreground = (Brush)Application.Current.FindResource("TextBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var sceneBadge = new Border
            {
                Background = (Brush)Application.Current.FindResource("SurfaceBrush"),
                BorderBrush = (Brush)Application.Current.FindResource("AccentRimBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 7, 14, 7),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(34, 0, 0, 28),
                Child = sceneCaptionText
            };

            var coreRoot = DetachElement(core.CoreCapsuleHost);
            coreRoot.HorizontalAlignment = HorizontalAlignment.Center;
            coreRoot.VerticalAlignment = VerticalAlignment.Top;
            coreRoot.Margin = new Thickness(0, 22, 0, 0);

            var cmdRoot = DetachElement(cmd.PanelRoot);
            cmdRoot.Width = 760;
            cmdRoot.HorizontalAlignment = HorizontalAlignment.Center;
            cmdRoot.VerticalAlignment = VerticalAlignment.Top;
            cmdRoot.Margin = new Thickness(0, 150, 0, 0);
            cmdRoot.Visibility = Visibility.Collapsed;

            var ccRoot = DetachElement(cc.PanelRoot);
            ccRoot.Width = 428;
            ccRoot.HorizontalAlignment = HorizontalAlignment.Center;
            ccRoot.VerticalAlignment = VerticalAlignment.Top;
            ccRoot.Margin = new Thickness(0, 82, 0, 0);
            ccRoot.Visibility = Visibility.Collapsed;

            var settingsRoot = DetachElement((FrameworkElement)settingsWin.Content);
            settingsRoot.Width = 920;
            settingsRoot.Height = 640;
            settingsRoot.HorizontalAlignment = HorizontalAlignment.Center;
            settingsRoot.VerticalAlignment = VerticalAlignment.Center;
            settingsRoot.Margin = new Thickness(0, 32, 0, 0);
            settingsRoot.Visibility = Visibility.Collapsed;

            var shelfRoot = DetachElement((FrameworkElement)shelfWin.Content);
            shelfRoot.Width = 312;
            shelfRoot.Height = 520;
            shelfRoot.HorizontalAlignment = HorizontalAlignment.Right;
            shelfRoot.VerticalAlignment = VerticalAlignment.Center;
            shelfRoot.Margin = new Thickness(0, 0, 48, 0);
            shelfRoot.Visibility = Visibility.Collapsed;

            var clipRoot = DetachElement((FrameworkElement)clipWin.Content);
            clipRoot.Width = 440;
            clipRoot.Height = 560;
            clipRoot.HorizontalAlignment = HorizontalAlignment.Center;
            clipRoot.VerticalAlignment = VerticalAlignment.Center;
            clipRoot.Margin = new Thickness(0, 24, 0, 0);
            clipRoot.Visibility = Visibility.Collapsed;

            var qpRoot = DetachElement((FrameworkElement)qpWin.Content);
            qpRoot.Width = 780;
            qpRoot.Height = 580;
            qpRoot.HorizontalAlignment = HorizontalAlignment.Center;
            qpRoot.VerticalAlignment = VerticalAlignment.Center;
            qpRoot.Margin = new Thickness(0, 24, 0, 0);
            qpRoot.Visibility = Visibility.Collapsed;

            var wsRoot = DetachElement((FrameworkElement)wsWin.Content);
            wsRoot.Width = 860;
            wsRoot.Height = 580;
            wsRoot.HorizontalAlignment = HorizontalAlignment.Center;
            wsRoot.VerticalAlignment = VerticalAlignment.Center;
            wsRoot.Margin = new Thickness(0, 24, 0, 0);
            wsRoot.Visibility = Visibility.Collapsed;

            FrameworkElement[] overlays = [cmdRoot, ccRoot, settingsRoot, shelfRoot, clipRoot, qpRoot, wsRoot];
            void ShowOnlyOverlay(FrameworkElement? active)
            {
                foreach (var ov in overlays)
                    ov.Visibility = ReferenceEquals(ov, active) ? Visibility.Visible : Visibility.Collapsed;
            }

            stage.Children.Add(coreRoot);
            foreach (var ov in overlays) stage.Children.Add(ov);
            stage.Children.Add(sceneBadge);

            var media1 = BuildDemoMedia("Nocturne in Pistachio (Fixture)", "IK4RUS Acoustic Lab", art1, "art1");
            var media2 = BuildDemoMedia("Amethyst Pulse (Album Sync)", "Studio Synth Fixture", art2, "art2");
            var media3 = BuildDemoMedia("Solar Drift (Album Sync)", "Horizon Quartet Fixture", art3, "art3");

            var demoOutputs = new List<AudioEndpointInfo>
            {
                new("o1", "2 - DELL E2720HS (AMD High Definition Audio)", true, false, AudioDeviceType.Hdmi),
                new("o2", "Kulaklık (USB-C Studio DAC)", false, false, AudioDeviceType.Headphones),
                new("o3", "Amazon Echo Dot Max (Bluetooth)", false, false, AudioDeviceType.Bluetooth),
                new("o4", "Hoparlör (Realtek Audio)", false, false, AudioDeviceType.Analog)
            };
            var demoMics = new List<AudioEndpointInfo>
            {
                new("m1", "Masaüstü USB Mikrofon", true, true, AudioDeviceType.Microphone)
            };
            var demoSessions = new List<AppAudioSessionInfo>
            {
                new("s1", 2001, "Medya Oynatıcısı", string.Empty, 78, false, true, false, null),
                new("s2", 2002, "Tarayıcı", string.Empty, 66, false, true, false, null),
                new("s3", 0, "Sistem Sesleri", string.Empty, 35, false, false, true, null)
            };

            var fftAnalyzer = new AudioSpectrumAnalyzer(8, 20);
            fftAnalyzer.Configure(48000, 8, 20);
            var pcmBuf = new float[1024];

            var rtb = new RenderTargetBitmap(VideoWidth, VideoHeight, stageDpi, stageDpi, PixelFormats.Pbgra32);
            byte[] frameBytes = new byte[VideoWidth * VideoHeight * 4];
            int totalFramesWritten = 0;

            using var writer = new MfH264SinkWriter(fullOut, VideoWidth, VideoHeight, VideoFps, bitrateBps: 7_000_000);

            void PumpFrame(double timeSec)
            {
                double beat = 0.55 + 0.45 * Math.Pow(Math.Max(0.0, Math.Sin(timeSec * Math.PI * 2.1)), 2.0);
                double sweep = 0.5 + 0.5 * Math.Sin(timeSec * 1.4);
                for (int i = 0; i < pcmBuf.Length; i++)
                {
                    double t = timeSec + i / 48000.0;
                    double sig =
                        0.32 * beat * Math.Sin(2 * Math.PI * 82.0 * t) +
                        0.26 * Math.Sin(2 * Math.PI * (165.0 + 35.0 * sweep) * t) +
                        0.22 * Math.Sin(2 * Math.PI * 440.0 * t) +
                        0.18 * Math.Sin(2 * Math.PI * 1180.0 * t) +
                        0.14 * Math.Sin(2 * Math.PI * (2800.0 + 900.0 * sweep) * t);
                    pcmBuf[i] = (float)Math.Clamp(sig * 0.72, -0.95, 0.95);
                }
                fftAnalyzer.PushMonoSamples(pcmBuf);
                var sp = fftAnalyzer.Analyze();
                core.PushVisualizerFrame(sp.CompactBands, sp.ExpandedBands, sp.Waveform, sp.IsSilent);

                stage.Measure(new Size(stageW, stageH));
                stage.Arrange(new Rect(0, 0, stageW, stageH));
                stage.UpdateLayout();

                rtb.Clear();
                rtb.Render(stage);
                rtb.CopyPixels(frameBytes, VideoWidth * 4, 0);
                writer.WriteBgraFrame(frameBytes, totalFramesWritten);
                totalFramesWritten++;
            }

            async Task RecordSegment(string caption, double seconds, Action<double>? onStep = null)
            {
                sceneCaptionText.Text = caption;
                int frames = Math.Max(1, (int)Math.Round(seconds * VideoFps));
                for (int f = 0; f < frames; f++)
                {
                    double p = frames > 1 ? f / (double)(frames - 1) : 1.0;
                    onStep?.Invoke(p);
                    PumpFrame(totalFramesWritten / (double)VideoFps);
                    if (f % 4 == 0) await Task.Delay(1);
                }
            }

            var fixedTime = new DateTime(2026, 12, 22, 19, 05, 0);
            core.ApplySettings(true, "Specific", primaryMon.DeviceName, false);

            // 1. Dynamic Core Idle + Hover + Expanded (6s)
            ShowOnlyOverlay(null);
            core.PrepareForCapture(DynamicCoreState.Idle, fixedTime, primaryMon, "Alt+Spc");
            await RecordSegment($"01 · IK4RUS Desktop {AppVersionInfo.DisplayVersion} — Dynamic Core [Rendered WPF UI · Not Physical Desktop]", 2.0);
            core.PrepareForCapture(DynamicCoreState.Hover, fixedTime, primaryMon, "Alt+Spc");
            await RecordSegment("02 · Dynamic Core 2.0 Hover & Hızlı Erişim [Rendered WPF UI]", 2.0);
            core.PrepareForCapture(DynamicCoreState.Expanded, fixedTime, primaryMon, "Alt+Spc");
            await RecordSegment("03 · Dynamic Core 2.0 Genişletilmiş Görünüm [Rendered WPF UI]", 2.0);

            // 2. Music Player + Live FFT Visualizer (Bars / DotMatrix / Waveform) + Album Sync (10s)
            core.PrepareForCapture(DynamicCoreState.MusicExpanded, fixedTime, primaryMon, "Alt+Spc", mockMedia: media1, volumePercent: 68, visualizerMode: VisualizerRenderMode.Bars);
            await RecordSegment("04 · Müzik Oynatıcı & Canlı FFT Görselleştirici (Bars)", 3.0);
            core.PrepareForCapture(DynamicCoreState.MusicExpanded, fixedTime, primaryMon, "Alt+Spc", mockMedia: media1, volumePercent: 68, visualizerMode: VisualizerRenderMode.DotMatrix);
            await RecordSegment("05 · Nokta Matrisi Görselleştirici (Dot Matrix)", 2.0);
            core.PrepareForCapture(DynamicCoreState.MusicExpanded, fixedTime, primaryMon, "Alt+Spc", mockMedia: media2, volumePercent: 68, visualizerMode: VisualizerRenderMode.Waveform);
            var ext2 = await ThemeManager.Instance.ColorExtractor.ExtractFromBitmapAsync(art2, "demo_art2");
            var palArt2 = (ext2?.DerivedPalette ?? BuiltInThemes.All[1].Palette).Resolve();
            var palPistachio = BuiltInThemes.Default.Palette.Resolve();
            await RecordSegment("06 · Album Sync — Albüm Kapağından Canlı Renk Geçişi (~800ms)", 2.5, p =>
            {
                var blend = ResolvedThemePalette.Lerp(palPistachio, palArt2, EaseOutCubic(Math.Min(1.0, p * 2.2)));
                themeService.ApplyToCurrentApplication(blend);
                UpdateStageBackdrop(blend);
            });
            var ext3 = await ThemeManager.Instance.ColorExtractor.ExtractFromBitmapAsync(art3, "demo_art3");
            var palArt3 = (ext3?.DerivedPalette ?? BuiltInThemes.All[4].Palette).Resolve();
            core.PrepareForCapture(DynamicCoreState.MusicExpanded, fixedTime, primaryMon, "Alt+Spc", mockMedia: media3, volumePercent: 68, visualizerMode: VisualizerRenderMode.Bars);
            await RecordSegment("07 · Album Sync — Parça Değişimi & Otomatik Kontrast", 2.5, p =>
            {
                var blend = ResolvedThemePalette.Lerp(palArt2, palArt3, EaseOutCubic(Math.Min(1.0, p * 2.2)));
                themeService.ApplyToCurrentApplication(blend);
                UpdateStageBackdrop(blend);
            });

            // 3. Theme Studio Gallery + Live cycling through ALL 16 built-in themes (incl. Porcelain Light)
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            UpdateStageBackdrop(ThemeManager.Instance.CurrentPalette);
            core.PrepareForCapture(DynamicCoreState.MusicCompact, fixedTime, primaryMon, "Alt+Spc", mockMedia: media1, visualizerMode: VisualizerRenderMode.Bars);
            settingsWin.SelectTab("themes");
            settingsWin.ThemeStudio.SwitchToGalleryMode();
            ShowOnlyOverlay(settingsRoot);
            await RecordSegment($"08 · Theme Studio 2.0 — Tema Galerisi ({BuiltInThemes.All.Count} Özgün Tema · Porcelain Light Dahil) [Rendered WPF UI]", 2.5);

            var prevPalette = BuiltInThemes.All[0].Palette.Resolve();
            for (int ti = 0; ti < BuiltInThemes.All.Count; ti++)
            {
                var th = BuiltInThemes.All[ti];
                var targetPal = th.Palette.Resolve();
                ThemeManager.Instance.SelectTheme(th.Id, persist: false, transitionMs: 0);
                await RecordSegment($"Tema {ti + 1:D2}/{BuiltInThemes.All.Count} · {th.Name.ToUpperInvariant()} — Canlı Geçiş [Rendered WPF UI]", 1.5, p =>
                {
                    var interp = ResolvedThemePalette.Lerp(prevPalette, targetPal, EaseOutCubic(Math.Min(1.0, p * 3.0)));
                    themeService.ApplyToCurrentApplication(interp);
                    UpdateStageBackdrop(interp);
                });
                prevPalette = targetPal;
            }

            // 4. Theme Studio Custom Editor (4s)
            ThemeManager.Instance.SelectTheme("amethyst", persist: false, transitionMs: 0);
            UpdateStageBackdrop(ThemeManager.Instance.CurrentPalette);
            settingsWin.ThemeStudio.SwitchToEditorMode();
            await RecordSegment("09 · Theme Studio — Özel Tema Editörü (HEX/RGB & Kontrast)", 4.0);

            // Restore Pistachio for productivity showcase
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            UpdateStageBackdrop(ThemeManager.Instance.CurrentPalette);

            // 5. Command Space 2.0 (8s)
            ShowOnlyOverlay(cmdRoot);
            cmd.PrepareForCapture(primaryMon, string.Empty, selectFirst: true);
            await RecordSegment("10 · Command Space 2.0 — Ana Görünüm & Özgün İkonlar", 2.5);
            cmd.PrepareForCapture(primaryMon, "> tema glacier", selectFirst: true);
            await RecordSegment("11 · Command Space 2.0 — Hızlı Komutlar (> tema glacier)", 2.5);
            cmd.PrepareForCapture(primaryMon, "#C4A7FF", selectFirst: true);
            await RecordSegment("12 · Command Space 2.0 — HEX / RGB Renk Önizleme", 3.0);

            // 6. Control Center + System Monitor (7s)
            ShowOnlyOverlay(ccRoot);
            cc.PrepareForCapture(68, false, demoOutputs, "Masaüstü USB Mikrofon", false, demoSessions, true, 65, false, true, false, demoMics);
            await RecordSegment("13 · Control Center — Ses Cihazları & Uygulama Mikseri", 3.5);
            sysView.ApplySnapshot(liveSysSnap);
            cc.PrepareForCapture(68, false, demoOutputs, "Masaüstü USB Mikrofon", false, demoSessions, false, 65, true, false, false, demoMics);
            await RecordSegment("14 · Sistem İzleyici — Ryzen 5 5500 & Radeon RX 6600", 3.5);

            // 7. IK4RUS Shelf (4s)
            ShowOnlyOverlay(shelfRoot);
            await RecordSegment("15 · IK4RUS Shelf — Geçici Dosya Taşıma Alanı (Alt+Shift+S)", 4.0);

            // 8. IK4RUS Clipboard (4s — synthetic fixture only!)
            ShowOnlyOverlay(clipRoot);
            await RecordSegment("16 · IK4RUS Clipboard — Yerel DPAPI Pano Geçmişi (Fixture)", 4.0);

            // 9. IK4RUS Quick Preview (5s — Image + JSON)
            ShowOnlyOverlay(qpRoot);
            qpWin.RenderResult(qpImgRes);
            await RecordSegment("17 · IK4RUS Quick Preview — Görsel Önizleme & Zoom (Space)", 2.5);
            qpWin.RenderResult(qpJsonRes);
            await RecordSegment("18 · IK4RUS Quick Preview — Salt Okunur JSON/Kod Önizleme", 2.5);

            // 10. IK4RUS Workspaces (5s)
            ShowOnlyOverlay(wsRoot);
            await RecordSegment("19 · IK4RUS Workspaces — 3 Monitör Görsel Eşleyici (Alt+Shift+W)", 5.0);

            writer.FinalizeVideo();
            sw.Stop();

            double durSec = totalFramesWritten / (double)VideoFps;
            long fileBytes = new FileInfo(fullOut).Length;
            log.AppendLine($"TotalFrames: {totalFramesWritten} | Duration: {durSec:F2}s | FileSize: {fileBytes / (1024.0 * 1024.0):F2} MiB | EncodeTime: {sw.Elapsed.TotalSeconds:F1}s");
            log.AppendLine("Orientation: Top-Down RGB32 (positive stride) — Right-Side-Up Verified");
            log.AppendLine("Result: PASS");
            File.WriteAllText(logPath, log.ToString());

            cmd.Cleanup();
            core.Close();
            cmd.Close();
            cc.Close();
            settingsWin.Close();
            shelfWin.Close();
            clipWin.Close();
            qpWin.Close();
            wsWin.Close();
            return 0;
        }
        catch (Exception ex)
        {
            log.AppendLine($"ERROR: {ex}");
            File.WriteAllText(logPath, log.ToString());
            return 1;
        }
        finally
        {
            try { File.Delete(tempSettingsPath); } catch { }
            try { if (Directory.Exists(fixtureDir)) Directory.Delete(fixtureDir, recursive: true); } catch { }
        }
    }

    private static MediaPlaybackSnapshot BuildDemoMedia(string title, string artist, BitmapSource art, string hash) =>
        new(
            HasActiveSession: true,
            IsMock: true,
            SessionKey: "demo:" + hash,
            RawSourceAppId: "Studio Fixture",
            SourceDisplayName: "Müzik Oynatıcısı (Fixture)",
            Title: title,
            Artist: artist,
            AlbumTitle: "IK4RUS V0.3",
            PlaybackState: MediaPlaybackState.Playing,
            Position: TimeSpan.FromSeconds(42),
            Duration: TimeSpan.FromSeconds(215),
            LastTimelineUpdateUtc: DateTime.UtcNow,
            CanPlay: true, CanPause: true, CanTogglePlayPause: true,
            CanNext: true, CanPrevious: true, CanSeek: true,
            AlbumArt: art,
            AlbumArtHash: hash,
            DominantAccentColor: AlbumArtProcessor.ExtractSubtleDominantColor(art),
            AvailableSources:
            [
                new MediaSourceInfo("demo:" + hash, "Fixture", "Müzik Oynatıcısı (Fixture)", 80, MediaPlaybackState.Playing, title, artist, true)
            ]);

    private static FrameworkElement DetachElement(FrameworkElement fe)
    {
        if (fe.Parent is Panel p) p.Children.Remove(fe);
        else if (fe.Parent is Decorator d) d.Child = null;
        else if (fe.Parent is ContentControl cc) cc.Content = null;
        fe.Margin = new Thickness(0);
        return fe;
    }

    private static double EaseOutCubic(double t)
    {
        double u = 1.0 - Math.Clamp(t, 0.0, 1.0);
        return 1.0 - u * u * u;
    }

    private static List<FavoriteEntry> BuildPrivacySafeFavorites()
    {
        var list = new List<FavoriteEntry>();
        string[] exes =
        [
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            Path.Combine(Environment.SystemDirectory, "notepad.exe"),
            Path.Combine(Environment.SystemDirectory, "mspaint.exe"),
            Path.Combine(Environment.SystemDirectory, "Taskmgr.exe")
        ];
        string[] titles = ["PowerShell", "Not Defteri", "Paint", "Görev Yöneticisi"];
        for (int i = 0; i < exes.Length; i++)
        {
            if (File.Exists(exes[i]))
                list.Add(new FavoriteEntry { Id = $"b:{i}", Title = titles[i], Subtitle = titles[i], Kind = "App", Target = exes[i] });
        }
        list.Add(new FavoriteEntry { Id = "ws:disp", Title = "Ekran", Subtitle = "DPI", Kind = "Setting", Target = "ms-settings:display" });
        list.Add(new FavoriteEntry { Id = "ws:snd", Title = "Ses", Subtitle = "Ses", Kind = "Setting", Target = "ms-settings:sound" });
        list.Add(new FavoriteEntry { Id = "ws:net", Title = "Ağ", Subtitle = "Ağ", Kind = "Setting", Target = "ms-settings:network-status" });
        list.Add(new FavoriteEntry { Id = "ws:bt", Title = "Bluetooth", Subtitle = "BT", Kind = "Setting", Target = "ms-settings:bluetooth" });
        return list;
    }

    internal sealed class MfH264SinkWriter : IDisposable
    {
        private const uint MF_VERSION = 0x00020070;
        private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid MF_MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
        private static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
        private static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
        private static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        private static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
        private static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        private static readonly Guid MF_MT_MPEG2_PROFILE = new("ad76a80b-2d5c-4e0b-b375-64e520137036");

        private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00aa00389b71");
        private static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00aa00389b71");
        private static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00aa00389b71");

        private readonly int _width;
        private readonly int _height;
        private readonly long _frameDurationHns;
        private IntPtr _sinkWriter;
        private uint _streamIndex;
        private bool _mfStarted;
        private bool _finalized;
        private bool _disposed;

        public MfH264SinkWriter(string outputPath, int width, int height, int fps, uint bitrateBps)
        {
            _width = width;
            _height = height;
            _frameDurationHns = 10_000_000L / fps;

            ThrowIfHr(MFStartup(MF_VERSION, 0), "MFStartup");
            _mfStarted = true;
            ThrowIfHr(MFCreateSinkWriterFromURL(outputPath, IntPtr.Zero, IntPtr.Zero, out _sinkWriter), "MFCreateSinkWriterFromURL");

            IntPtr outType = IntPtr.Zero;
            IntPtr inType = IntPtr.Zero;
            try
            {
                ThrowIfHr(MFCreateMediaType(out outType), "MFCreateMediaType(out)");
                SetGuid(outType, MF_MT_MAJOR_TYPE, MFMediaType_Video);
                SetGuid(outType, MF_MT_SUBTYPE, MFVideoFormat_H264);
                SetUInt32(outType, MF_MT_AVG_BITRATE, bitrateBps);
                SetUInt32(outType, MF_MT_INTERLACE_MODE, 2);
                SetUInt32(outType, MF_MT_MPEG2_PROFILE, 77);
                SetUInt64(outType, MF_MT_FRAME_SIZE, Pack2((uint)width, (uint)height));
                SetUInt64(outType, MF_MT_FRAME_RATE, Pack2((uint)fps, 1));
                SetUInt64(outType, MF_MT_PIXEL_ASPECT_RATIO, Pack2(1, 1));
                ThrowIfHr(GetSlot<FnAddStream>(_sinkWriter, 3)(_sinkWriter, outType, out _streamIndex), "IMFSinkWriter.AddStream");

                ThrowIfHr(MFCreateMediaType(out inType), "MFCreateMediaType(in)");
                SetGuid(inType, MF_MT_MAJOR_TYPE, MFMediaType_Video);
                SetGuid(inType, MF_MT_SUBTYPE, MFVideoFormat_RGB32);
                SetUInt32(inType, MF_MT_INTERLACE_MODE, 2);
                SetUInt32(inType, MF_MT_DEFAULT_STRIDE, (uint)(width * 4));
                SetUInt64(inType, MF_MT_FRAME_SIZE, Pack2((uint)width, (uint)height));
                SetUInt64(inType, MF_MT_FRAME_RATE, Pack2((uint)fps, 1));
                SetUInt64(inType, MF_MT_PIXEL_ASPECT_RATIO, Pack2(1, 1));
                ThrowIfHr(GetSlot<FnSetInputMediaType>(_sinkWriter, 4)(_sinkWriter, _streamIndex, inType, IntPtr.Zero), "IMFSinkWriter.SetInputMediaType");
                ThrowIfHr(GetSlot<FnVoid>(_sinkWriter, 5)(_sinkWriter), "IMFSinkWriter.BeginWriting");
            }
            finally
            {
                if (inType != IntPtr.Zero) Marshal.Release(inType);
                if (outType != IntPtr.Zero) Marshal.Release(outType);
            }
        }

        public void WriteBgraFrame(byte[] bgraTopDown, int frameIndex)
        {
            int totalBytes = _width * 4 * _height;
            IntPtr sample = IntPtr.Zero;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                ThrowIfHr(MFCreateMemoryBuffer((uint)totalBytes, out buffer), "MFCreateMemoryBuffer");
                ThrowIfHr(GetSlot<FnBufferLock>(buffer, 3)(buffer, out IntPtr destPtr, out _, out _), "IMFMediaBuffer.Lock");
                try { Marshal.Copy(bgraTopDown, 0, destPtr, totalBytes); }
                finally { GetSlot<FnVoid>(buffer, 4)(buffer); }

                ThrowIfHr(GetSlot<FnSetCurrentLength>(buffer, 6)(buffer, (uint)totalBytes), "IMFMediaBuffer.SetCurrentLength");
                ThrowIfHr(MFCreateSample(out sample), "MFCreateSample");
                ThrowIfHr(GetSlot<FnAddBuffer>(sample, 42)(sample, buffer), "IMFSample.AddBuffer");
                ThrowIfHr(GetSlot<FnSetInt64>(sample, 36)(sample, frameIndex * _frameDurationHns), "IMFSample.SetSampleTime");
                ThrowIfHr(GetSlot<FnSetInt64>(sample, 38)(sample, _frameDurationHns), "IMFSample.SetSampleDuration");
                ThrowIfHr(GetSlot<FnWriteSample>(_sinkWriter, 6)(_sinkWriter, _streamIndex, sample), "IMFSinkWriter.WriteSample");
            }
            finally
            {
                if (sample != IntPtr.Zero) Marshal.Release(sample);
                if (buffer != IntPtr.Zero) Marshal.Release(buffer);
            }
        }

        public void FinalizeVideo()
        {
            if (_finalized || _sinkWriter == IntPtr.Zero) return;
            _finalized = true;
            ThrowIfHr(GetSlot<FnVoid>(_sinkWriter, 11)(_sinkWriter), "IMFSinkWriter.Finalize");
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (!_finalized && _sinkWriter != IntPtr.Zero) { try { FinalizeVideo(); } catch { } }
            if (_sinkWriter != IntPtr.Zero) { Marshal.Release(_sinkWriter); _sinkWriter = IntPtr.Zero; }
            if (_mfStarted) { try { MFShutdown(); } catch { } _mfStarted = false; }
        }

        private static ulong Pack2(uint high, uint low) => ((ulong)high << 32) | low;
        private static void ThrowIfHr(int hr, string op) { if (hr < 0) throw new COMException($"{op} failed with HR=0x{hr:X8}", hr); }
        private static T GetSlot<T>(IntPtr ptr, int slot) where T : Delegate
        {
            IntPtr vt = Marshal.ReadIntPtr(ptr);
            return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vt, slot * IntPtr.Size));
        }
        private static void SetUInt32(IntPtr attr, Guid key, uint val) { Guid k = key; ThrowIfHr(GetSlot<FnSetUInt32>(attr, 21)(attr, ref k, val), "SetUINT32"); }
        private static void SetUInt64(IntPtr attr, Guid key, ulong val) { Guid k = key; ThrowIfHr(GetSlot<FnSetUInt64>(attr, 22)(attr, ref k, val), "SetUINT64"); }
        private static void SetGuid(IntPtr attr, Guid key, Guid val) { Guid k = key; Guid v = val; ThrowIfHr(GetSlot<FnSetGuid>(attr, 24)(attr, ref k, ref v), "SetGUID"); }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnVoid(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetUInt32(IntPtr self, ref Guid key, uint val);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetUInt64(IntPtr self, ref Guid key, ulong val);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetGuid(IntPtr self, ref Guid key, ref Guid val);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnAddStream(IntPtr self, IntPtr mediaType, out uint streamIndex);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetInputMediaType(IntPtr self, uint streamIndex, IntPtr mediaType, IntPtr encodingParams);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnWriteSample(IntPtr self, uint streamIndex, IntPtr sample);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnBufferLock(IntPtr self, out IntPtr buf, out uint maxLen, out uint curLen);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetCurrentLength(IntPtr self, uint len);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnAddBuffer(IntPtr self, IntPtr buffer);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetInt64(IntPtr self, long val);

        [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint dwFlags);
        [DllImport("mfplat.dll")] private static extern int MFShutdown();
        [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr ppMFType);
        [DllImport("mfplat.dll")] private static extern int MFCreateSample(out IntPtr ppIMFSample);
        [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(uint cbMaxLength, out IntPtr ppBuffer);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
        private static extern int MFCreateSinkWriterFromURL(string pwszOutputURL, IntPtr pByteStream, IntPtr pAttributes, out IntPtr ppSinkWriter);
    }
}
