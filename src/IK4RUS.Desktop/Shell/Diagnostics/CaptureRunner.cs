using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.Capture;
using IK4RUS.Desktop.Core.Clipboard;
using IK4RUS.Desktop.Core.AppDock;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Notifications;
using IK4RUS.Desktop.Core.Pip;
using IK4RUS.Desktop.Core.QuickPreview;
using IK4RUS.Desktop.Core.Recorder;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Shelf;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Core.Workspaces;
using IK4RUS.Desktop.DesignSystem;
using IK4RUS.Desktop.DesignSystem.Controls;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;
using IK4RUS.Desktop.Shell.Capture;
using IK4RUS.Desktop.Shell.Clipboard;
using IK4RUS.Desktop.Shell.CommandSpace;
using IK4RUS.Desktop.Shell.ControlCenter;
using IK4RUS.Desktop.Shell.DesktopCanvas;
using IK4RUS.Desktop.Shell.AppDock;
using IK4RUS.Desktop.Shell.DynamicCore;
using IK4RUS.Desktop.Shell.Notifications;
using IK4RUS.Desktop.Shell.Pip;
using IK4RUS.Desktop.Shell.QuickPreview;
using IK4RUS.Desktop.Shell.Recorder;
using IK4RUS.Desktop.Shell.SettingsUi;
using IK4RUS.Desktop.Shell.Shelf;
using IK4RUS.Desktop.Shell.Switcher;
using IK4RUS.Desktop.Shell.Workspaces;

namespace IK4RUS.Desktop.Shell.Diagnostics;

/// <summary>
/// Renders ONLY our own IK4RUS V0.2 UI surfaces directly to PNG using WPF RenderTargetBitmap
/// on a clean #080A09 dark studio canvas.
/// Strictly privacy-safe: never captures user's desktop, never exposes user's real media/sessions/private apps.
/// All media, audio mixer, and visualizer previews use explicitly labeled synthetic mock fixtures.
/// Outputs all 15 required V0.2 labeled captures.
/// </summary>
public static class CaptureRunner
{
    public static async Task RunCaptureAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        LocalizationService.Instance.Language = "tr";
        ThemeEngine.ApplyAccentToApplication("Pistachio", "#B5F5A2");

        string tempSettingsPath = Path.Combine(outputDir, "_capture_settings.tmp.json");
        var settingsStore = new SettingsStore(tempSettingsPath);
        settingsStore.Load();

        var monitorService = new MonitorService();
        var focusGuard = new ForegroundFocusGuard();
        var appIndexer = new AppIndexer();
        await appIndexer.IndexAsync();

        var apps = appIndexer.GetSnapshot();
        var safeFavs = BuildPrivacySafeFavorites(apps, 8);
        var safeRecents = BuildPrivacySafeRecents();

        settingsStore.Update(s =>
        {
            s.Language = "tr";
            s.AccentPreset = "Pistachio";
            s.DynamicCorePlacement = "Specific";
            s.PreferredMonitorDevice = monitorService.GetPrimaryMonitor().DeviceName;
            s.Favorites = safeFavs;
            s.RecentLaunches = safeRecents;
            s.CustomCommands =
            [
                new CustomCommandEntry
                {
                    Name = "Ekran Ayarları",
                    Description = "Windows ekran ve DPI ayarları",
                    Target = "ms-settings:display"
                }
            ];
        });

        var searchEngine = new SearchEngine(appIndexer, settingsStore);
        var primaryMonitor = monitorService.GetPrimaryMonitor();
        var fixedTime = new DateTime(2026, 12, 22, 14, 55, 42);

        // Synthetic mock album art & deterministic FFT spectrum/waveform fixtures (explicitly mock)
        var mockArtMain = AlbumArtProcessor.CreateSyntheticMockAlbumArt(
            Color.FromRgb(181, 245, 162),
            Color.FromRgb(74, 118, 92));
        var mockArtTrack2 = AlbumArtProcessor.CreateSyntheticMockAlbumArt(
            Color.FromRgb(154, 216, 245),
            Color.FromRgb(72, 108, 134));
        var dominantMain = AlbumArtProcessor.ExtractSubtleDominantColor(mockArtMain);
        var dominantTrack2 = AlbumArtProcessor.ExtractSubtleDominantColor(mockArtTrack2);

        var (mockCompactBands, mockExpandedBands, mockWave) = GenerateSyntheticAudioFrame();

        var mockSources = new List<MediaSourceInfo>
        {
            new("mock:ytm", "YouTube Music (Mock)", "YouTube Music (Mock)", 100, MediaPlaybackState.Playing, "Nocturne in Graphite (Mock)", "IK4RUS Acoustic Lab", true),
            new("mock:player", "Media Player (Mock)", "Media Player (Mock)", 60, MediaPlaybackState.Paused, "Quiet Room Study (Mock)", "Studio Fixture", false)
        };

        var mockMediaPrimary = new MediaPlaybackSnapshot(
            HasActiveSession: true,
            IsMock: true,
            SessionKey: "mock:ytm",
            RawSourceAppId: "YouTube Music (Mock)",
            SourceDisplayName: "YouTube Music (Mock)",
            Title: "Nocturne in Graphite (Mock)",
            Artist: "IK4RUS Acoustic Lab · Synthetic Fixture",
            AlbumTitle: "Matte Sessions",
            PlaybackState: MediaPlaybackState.Playing,
            Position: TimeSpan.FromSeconds(86),
            Duration: TimeSpan.FromSeconds(224),
            LastTimelineUpdateUtc: DateTime.UtcNow,
            CanPlay: true, CanPause: true, CanTogglePlayPause: true,
            CanNext: true, CanPrevious: true, CanSeek: true,
            AlbumArt: mockArtMain,
            AlbumArtHash: "mock_art_main_v02",
            DominantAccentColor: dominantMain,
            AvailableSources: mockSources);

        var mockMediaNext = mockMediaPrimary with
        {
            Title = "Kinetic Horizon (Mock)",
            Artist = "Monolith Quartet · Synthetic Fixture",
            Position = TimeSpan.FromSeconds(4),
            Duration = TimeSpan.FromSeconds(198),
            AlbumArt = mockArtTrack2,
            AlbumArtHash = "mock_art_next_v02",
            DominantAccentColor = dominantTrack2
        };

        // 01. Idle
        {
            var core = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            core.PrepareForCapture(DynamicCoreState.Idle, fixedTime, primaryMonitor, "Alt+Spc");
            RenderElementToPng(core.CoreCapsuleHost, Path.Combine(outputDir, "01_idle.png"), 340, 106);
        }

        // 02. Music Compact
        {
            var core = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            core.PrepareForCapture(
                DynamicCoreState.MusicCompact, fixedTime, primaryMonitor, "Alt+Spc",
                mockMedia: mockMediaPrimary,
                visualizerMode: VisualizerRenderMode.Bars,
                syntheticBands: mockCompactBands,
                syntheticWave: mockWave);
            RenderElementToPng(core.CoreCapsuleHost, Path.Combine(outputDir, "02_music_compact.png"), 420, 114);
        }

        // 03. Music Hover
        {
            var core = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            core.PrepareForCapture(
                DynamicCoreState.MusicHover, fixedTime, primaryMonitor, "Alt+Spc",
                mockMedia: mockMediaPrimary);
            RenderElementToPng(core.CoreCapsuleHost, Path.Combine(outputDir, "03_music_hover.png"), 480, 122);
        }

        // 04. Music Expanded
        {
            var core = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            core.PrepareForCapture(
                DynamicCoreState.MusicExpanded, fixedTime, primaryMonitor, "Alt+Spc",
                mockMedia: mockMediaPrimary,
                volumePercent: 64,
                visualizerMode: VisualizerRenderMode.Bars,
                syntheticBands: mockExpandedBands,
                syntheticWave: mockWave);
            RenderElementToPng(core.CoreCapsuleHost, Path.Combine(outputDir, "04_music_expanded.png"), 560, 348);
        }

        // 05. Track Change Notification
        {
            var core = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            core.PrepareForCapture(
                DynamicCoreState.Notification, fixedTime, primaryMonitor, "Alt+Spc",
                notificationMessage: mockMediaNext.Title,
                notificationSubtitle: mockMediaNext.Artist,
                mockMedia: mockMediaNext);
            RenderElementToPng(core.CoreCapsuleHost, Path.Combine(outputDir, "05_track_change.png"), 450, 118);
        }

        // 06. Volume Transient OSD
        {
            var core = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            core.PrepareForCapture(
                DynamicCoreState.Volume, fixedTime, primaryMonitor, "Alt+Spc",
                volumePercent: 64, isMuted: false);
            RenderElementToPng(core.CoreCapsuleHost, Path.Combine(outputDir, "06_volume.png"), 350, 110);
        }

        // 07. Visualizer — Dot Matrix
        {
            var core = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            core.PrepareForCapture(
                DynamicCoreState.MusicExpanded, fixedTime, primaryMonitor, "Alt+Spc",
                mockMedia: mockMediaPrimary,
                volumePercent: 64,
                visualizerMode: VisualizerRenderMode.DotMatrix,
                syntheticBands: mockExpandedBands,
                syntheticWave: mockWave);
            RenderElementToPng(core.CoreCapsuleHost, Path.Combine(outputDir, "07_dot_matrix.png"), 560, 348);
        }

        // 08. Visualizer — Bars
        {
            var core = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            core.PrepareForCapture(
                DynamicCoreState.MusicExpanded, fixedTime, primaryMonitor, "Alt+Spc",
                mockMedia: mockMediaPrimary,
                volumePercent: 64,
                visualizerMode: VisualizerRenderMode.Bars,
                syntheticBands: mockExpandedBands,
                syntheticWave: mockWave);
            RenderElementToPng(core.CoreCapsuleHost, Path.Combine(outputDir, "08_bars.png"), 560, 348);
        }

        // 09. Visualizer — Wave
        {
            var core = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            core.PrepareForCapture(
                DynamicCoreState.MusicExpanded, fixedTime, primaryMonitor, "Alt+Spc",
                mockMedia: mockMediaPrimary,
                volumePercent: 64,
                visualizerMode: VisualizerRenderMode.Waveform,
                syntheticBands: mockExpandedBands,
                syntheticWave: mockWave);
            RenderElementToPng(core.CoreCapsuleHost, Path.Combine(outputDir, "09_wave.png"), 560, 348);
        }

        // Synthetic fixtures for Control Center (10+ devices to prove zero artificial cap), App Mixer, and System Monitor
        var mockOutputs = new List<AudioEndpointInfo>
        {
            new("out:1", "Hoparlör (Studio DAC · USB · Mock)", true, false, AudioDeviceType.Usb),
            new("out:2", "Kulaklık (Studio Monitor · Mock)", false, false, AudioDeviceType.Headphones),
            new("out:3", "Amazon Echo Dot Max (Bluetooth · Mock)", false, false, AudioDeviceType.Bluetooth),
            new("out:4", "DELL E2720HS (HDMI · Mock)", false, false, AudioDeviceType.Hdmi),
            new("out:5", "Realtek Analog Hoparlör (Mock)", false, false, AudioDeviceType.Analog),
            new("out:6", "LS24D36xG (HDMI · Mock)", false, false, AudioDeviceType.Hdmi),
            new("out:7", "VX2458 Series (HDMI · Mock)", false, false, AudioDeviceType.Hdmi)
        };
        var mockMics = new List<AudioEndpointInfo>
        {
            new("mic:1", "Masaüstü USB Mikrofon (Mock)", true, true, AudioDeviceType.Microphone),
            new("mic:2", "Realtek Hat Girişi Mikrofon (Mock)", false, true, AudioDeviceType.Microphone)
        };

        var mockAppSessionsBrief = new List<AppAudioSessionInfo>
        {
            new("sess:1", 1001, "Tarayıcı (Mock)", string.Empty, 78, false, true, false, null),
            new("sess:2", 1002, "Müzik Çalar (Mock)", string.Empty, 64, false, true, false, null)
        };

        var mockAppSessionsFull = new List<AppAudioSessionInfo>
        {
            new("sess:1", 1001, "Tarayıcı (Mock)", string.Empty, 82, false, true, false, null),
            new("sess:2", 1002, "Müzik Çalar (Mock)", string.Empty, 64, false, true, false, null),
            new("sess:3", 1003, "Sesli İletişim (Mock)", string.Empty, 48, false, true, false, null),
            new("sess:sys", 0, "Sistem Sesleri", string.Empty, 35, true, false, true, null)
        };

        using var audioService = new WindowsAudioControlService();
        using var sysMonService = new SystemMonitorService();

        // 10. Control Center (expanded 7 output devices + mic selector)
        {
            var cc = new ControlCenterWindow(audioService, monitorService);
            var sysView = new SystemMonitorView(sysMonService);
            cc.SetSystemMonitorContent(sysView);
            cc.PrepareForCapture(
                volumePercent: 64, muted: false,
                outputs: mockOutputs,
                micName: "Masaüstü USB Mikrofon (Mock)", micMuted: false,
                appSessions: mockAppSessionsBrief,
                showBrightness: true, brightnessPercent: 65,
                expandSystemMonitor: false,
                expandOutputs: true,
                expandAppMixer: false,
                microphones: mockMics);
            RenderElementToPng(cc.PanelRoot, Path.Combine(outputDir, "10_control_center.png"), 540, 660, fixedChildWidth: 428);
        }

        // 11. App Mixer (Control Center with full multi-app session mixer)
        {
            var cc = new ControlCenterWindow(audioService, monitorService);
            var sysView = new SystemMonitorView(sysMonService);
            cc.SetSystemMonitorContent(sysView);
            cc.PrepareForCapture(
                volumePercent: 64, muted: false,
                outputs: mockOutputs,
                micName: "Masaüstü USB Mikrofon (Mock)", micMuted: true,
                appSessions: mockAppSessionsFull,
                showBrightness: false, brightnessPercent: 65,
                expandSystemMonitor: false,
                expandOutputs: false,
                expandAppMixer: true,
                microphones: mockMics);
            RenderElementToPng(cc.PanelRoot, Path.Combine(outputDir, "11_app_mixer.png"), 540, 560, fixedChildWidth: 428);
        }

        // 12. System Monitor (Control Center with expanded System Monitor — real read-only probe + VRAM bar)
        {
            _ = sysMonService.SampleOnce();
            await Task.Delay(200);
            var realSnap = sysMonService.SampleOnce();

            var cpuHist = BuildTrendFromSample(realSnap.CpuPercent, 24, variance: 4.5);
            var gpuHist = realSnap.GpuPercent.HasValue
                ? BuildTrendFromSample(realSnap.GpuPercent.Value, 24, variance: 3.5)
                : new List<double>();
            var displaySnap = realSnap with
            {
                CpuHistory = cpuHist,
                GpuHistory = gpuHist
            };

            var cc = new ControlCenterWindow(audioService, monitorService);
            var sysView = new SystemMonitorView(sysMonService);
            sysView.ApplySnapshot(displaySnap);
            cc.SetSystemMonitorContent(sysView);
            cc.PrepareForCapture(
                volumePercent: 64, muted: false,
                outputs: mockOutputs,
                micName: "Masaüstü USB Mikrofon (Mock)", micMuted: false,
                appSessions: mockAppSessionsBrief,
                showBrightness: false, brightnessPercent: 65,
                expandSystemMonitor: true,
                expandOutputs: false,
                expandAppMixer: false,
                microphones: mockMics);
            RenderElementToPng(cc.PanelRoot, Path.Combine(outputDir, "12_system_monitor.png"), 540, 680, fixedChildWidth: 428);
        }

        // 16. System Monitor 100% CPU & GPU 3-Digit Verification Capture (explicitly verifies zero clipping at 100%)
        {
            var snap100 = new SystemTelemetrySnapshot(
                TimestampUtc: DateTime.UtcNow,
                CpuPercent: 100.0,
                CpuTempCelsius: null,
                CpuTempStatus: "Requires kernel sensor driver",
                GpuName: "AMD Radeon RX 6600 (100% Visual Test)",
                GpuPercent: 100.0,
                GpuUsageStatus: "Synthetic 100% Test",
                GpuTempCelsius: 68.0,
                GpuTempStatus: "Synthetic",
                VramUsedGiB: 6.4,
                VramTotalGiB: 8.0,
                VramAvailable: true,
                RamUsedGiB: 12.4,
                RamTotalGiB: 16.0,
                RamPercent: 78.0,
                DiskLabel: "C:",
                DiskUsedGiB: 497,
                DiskTotalGiB: 930,
                DiskUsedPercent: 53.0,
                DiskActivityPercent: 100.0,
                NetDownKBps: 14500,
                NetUpKBps: 2100,
                Uptime: TimeSpan.FromHours(14.5),
                CpuHistory: BuildTrendFromSample(96.0, 24, variance: 3.5),
                GpuHistory: BuildTrendFromSample(98.0, 24, variance: 2.0),
                RamHistory: BuildTrendFromSample(78.0, 24, variance: 1.0),
                VramUsageAvailable: true,
                VramFreeGiB: 1.6,
                VramUsedPercent: 80.0,
                VramStatus: "Synthetic 100% Fixture");

            var cc = new ControlCenterWindow(audioService, monitorService);
            var sysView = new SystemMonitorView(sysMonService);
            sysView.ApplySnapshot(snap100);
            cc.SetSystemMonitorContent(sysView);
            cc.PrepareForCapture(
                volumePercent: 100, muted: false,
                outputs: mockOutputs,
                micName: "Masaüstü USB Mikrofon (Mock)", micMuted: false,
                appSessions: [],
                showBrightness: false, brightnessPercent: 65,
                expandSystemMonitor: true,
                expandOutputs: false,
                expandAppMixer: false,
                microphones: mockMics);
            RenderElementToPng(cc.PanelRoot, Path.Combine(outputDir, "16_system_monitor_100pct.png"), 540, 680, fixedChildWidth: 428);
        }

        // 17. Command Space Search with Subtle Query Character Highlight
        {
            var cmdSearch = new CommandSpaceWindow(searchEngine, appIndexer, settingsStore, monitorService, focusGuard);
            cmdSearch.PrepareForCapture(primaryMonitor, "ekran", selectFirst: true);
            RenderElementToPng(cmdSearch.PanelRoot, Path.Combine(outputDir, "17_command_space_search_highlight.png"), 840, 520, fixedChildWidth: 760);
            cmdSearch.Cleanup();
        }

        // 13. Personalization (Settings -> Appearance with V0.3.5 Backdrop Effects + Live Preview)
        using var hotkeyService = new GlobalHotkeyService();
        {
            ThemeManager.Instance.Initialize(settingsStore);
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            var settingsWin = new SettingsWindow(settingsStore, monitorService, hotkeyService, appIndexer, () => null);
            settingsWin.SelectTab("appearance");
            settingsWin.SetStatusPreview(
                "Etkin (ALT+SPACE)",
                "Etkin (ALT+SHIFT+R)",
                "Full-Screen Static Gaussian Blur (r=18) + Dim (35%)");
            RenderElementToPng(settingsWin.Content as UIElement ?? settingsWin, Path.Combine(outputDir, "13_personalization.png"), 960, 680, fixedChildWidth: 920, fixedChildHeight: 640);
        }

        // 14. Command Space (Home with 8 distinct system icons + recents + quick access, strictly privacy-safe)
        {
            var cmdHome = new CommandSpaceWindow(searchEngine, appIndexer, settingsStore, monitorService, focusGuard);
            cmdHome.PrepareForCapture(primaryMonitor, string.Empty, selectFirst: true);
            RenderElementToPng(cmdHome.PanelRoot, Path.Combine(outputDir, "14_command_space.png"), 840, 620, fixedChildWidth: 760);
            cmdHome.Cleanup();
        }

        // 15. Settings (Dynamic Core & Visualizer Configuration)
        ThemeManager.Instance.Initialize(settingsStore);
        ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
        {
            var settingsCore = new SettingsWindow(settingsStore, monitorService, hotkeyService, appIndexer, () => null);
            settingsCore.SelectTab("core");
            RenderElementToPng(settingsCore.Content as UIElement ?? settingsCore, Path.Combine(outputDir, "15_settings.png"), 960, 680, fixedChildWidth: 920, fixedChildHeight: 640);
        }

        // 18..27. Individual captures of ALL 10 built-in V0.3 themes (Dynamic Core Music + Command Space in each theme)
        int themeNum = 18;
        foreach (var theme in BuiltInThemes.All)
        {
            ThemeManager.Instance.SelectTheme(theme.Id, persist: false, transitionMs: 0);
            var tCore = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            tCore.PrepareForCapture(
                DynamicCoreState.MusicCompact, fixedTime, primaryMonitor, "Alt+Spc",
                mockMedia: mockMediaPrimary,
                visualizerMode: VisualizerRenderMode.Bars,
                syntheticBands: mockCompactBands,
                syntheticWave: mockWave);
            var tCmd = new CommandSpaceWindow(searchEngine, appIndexer, settingsStore, monitorService, focusGuard);
            tCmd.PrepareForCapture(primaryMonitor, string.Empty, selectFirst: true);

            var stack = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };
            var coreEl = DetachForComposite(tCore.CoreCapsuleHost);
            coreEl.HorizontalAlignment = HorizontalAlignment.Center;
            coreEl.Margin = new Thickness(0, 0, 0, 14);
            var cmdEl = DetachForComposite(tCmd.PanelRoot);
            cmdEl.Width = 760;
            stack.Children.Add(coreEl);
            stack.Children.Add(cmdEl);

            RenderElementToPng(stack, Path.Combine(outputDir, $"{themeNum:D2}_theme_{theme.Id}.png"), 860, 660, bgOverride: ThemeColorMath.ParseHexOrFallback(theme.Palette.Background, DesignTokens.BgColor));
            tCmd.Cleanup();
            themeNum++;
        }

        // Restore Pistachio default for remaining V0.3 feature screenshots
        ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);

        // 28. Theme Studio — Gallery View (10 themes + miniature Dynamic Core & visualizer cards)
        {
            var setThemes = new SettingsWindow(settingsStore, monitorService, hotkeyService, appIndexer, () => null);
            setThemes.SelectTab("themes");
            RenderElementToPng(setThemes.Content as UIElement ?? setThemes, Path.Combine(outputDir, "28_theme_studio_gallery.png"), 960, 680, fixedChildWidth: 920, fixedChildHeight: 640);
        }

        // 29. Theme Studio — Custom Theme Editor View
        {
            var setEditor = new SettingsWindow(settingsStore, monitorService, hotkeyService, appIndexer, () => null);
            setEditor.SelectTab("themes");
            setEditor.ThemeStudio.SwitchToEditorMode();
            RenderElementToPng(setEditor.Content as UIElement ?? setEditor, Path.Combine(outputDir, "29_theme_studio_editor.png"), 960, 680, fixedChildWidth: 920, fixedChildHeight: 640);
        }

        // 30. IK4RUS Shelf (Synthetic staged references — zero personal files)
        {
            string fixtureDir = Path.Combine(outputDir, "_v03_fixture_files");
            Directory.CreateDirectory(fixtureDir);
            string fTxt = Path.Combine(fixtureDir, "IK4RUS_V03_Notes.txt");
            string fJson = Path.Combine(fixtureDir, "theme_export.json");
            File.WriteAllText(fTxt, "IK4RUS Desktop V0.3 — Synthetic Shelf & Quick Preview fixture");
            File.WriteAllText(fJson, "{\n  \"name\": \"Pistachio\",\n  \"primaryAccent\": \"#B5F5A2\",\n  \"contrast\": \"15.2:1\"\n}");

            var shelfSvc = new ShelfService();
            shelfSvc.AddPaths([fTxt, fJson], loadThumbnails: false);
            shelfSvc.AddTextOrUrl("https://ik4rus.local/docs/v03");
            shelfSvc.AddTextOrUrl("Quick staging snippet · Alt+Shift+S");
            if (shelfSvc.Items.Count > 0) shelfSvc.TogglePin(shelfSvc.Items[0].Id);

            var shelfWin = new ShelfWindow(shelfSvc, monitorService);
            RenderElementToPng(shelfWin.Content as UIElement ?? shelfWin, Path.Combine(outputDir, "30_shelf.png"), 380, 560, fixedChildWidth: 312, fixedChildHeight: 520);

            // 31. IK4RUS Clipboard — Default Privacy OFF Gate
            using var clipOffSvc = new ClipboardService(Path.Combine(fixtureDir, "clip_off.dpapi"));
            var clipOffWin = new ClipboardWindow(clipOffSvc, monitorService);
            RenderElementToPng(clipOffWin.Content as UIElement ?? clipOffWin, Path.Combine(outputDir, "31_clipboard_privacy_off.png"), 500, 600, fixedChildWidth: 440, fixedChildHeight: 560);

            // 32. IK4RUS Clipboard — Synthetic Fixtures (Text, Image, File ref, Pinned, Favorite — NEVER real user clipboard)
            using var clipSvc = new ClipboardService(Path.Combine(fixtureDir, "clip_fx.dpapi"));
            clipSvc.Configure(true, true, false, 80, 7, ["KeePassXC", "1Password", "Bitwarden"]);
            var ce1 = clipSvc.CaptureTextFixture("IK4RUS Desktop V0.3 — Yerel DPAPI Pano Fixture", "Visual Studio Code");
            var ce2 = clipSvc.CaptureFilesFixture([fTxt, fJson], "Explorer");
            using (var ms = new MemoryStream())
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(mockArtMain));
                enc.Save(ms);
                clipSvc.CaptureImageFixture(ms.ToArray(), mockArtMain.PixelWidth, mockArtMain.PixelHeight, "Studio Fixture");
            }
            if (ce1 is not null) clipSvc.TogglePin(ce1.Id);
            if (ce2 is not null) clipSvc.ToggleFavorite(ce2.Id);
            var clipWin = new ClipboardWindow(clipSvc, monitorService);
            RenderElementToPng(clipWin.Content as UIElement ?? clipWin, Path.Combine(outputDir, "32_clipboard_fixtures.png"), 500, 600, fixedChildWidth: 440, fixedChildHeight: 560);

            // 33. IK4RUS Quick Preview — Synthetic Image with Resolution & Zoom
            string fPng = Path.Combine(fixtureDir, "studio_preview.png");
            using (var fs = File.Create(fPng))
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(mockArtMain));
                enc.Save(fs);
            }
            var qpImg = new QuickPreviewWindow(monitorService);
            var imgLoaded = await QuickPreviewLoader.LoadAsync(fPng);
            qpImg.RenderResult(imgLoaded);
            RenderElementToPng(qpImg.Content as UIElement ?? qpImg, Path.Combine(outputDir, "33_quick_preview_image.png"), 820, 620, fixedChildWidth: 780, fixedChildHeight: 580);

            // 34. IK4RUS Quick Preview — Synthetic JSON/Code Read-Only Viewer
            var qpJson = new QuickPreviewWindow(monitorService);
            var jsonLoaded = await QuickPreviewLoader.LoadAsync(fJson);
            qpJson.RenderResult(jsonLoaded);
            RenderElementToPng(qpJson.Content as UIElement ?? qpJson, Path.Combine(outputDir, "34_quick_preview_json.png"), 820, 620, fixedChildWidth: 780, fixedChildHeight: 580);

            // 35. IK4RUS Workspaces — 3-Monitor Visual Mapper (DEVELOPER template)
            var wsSvc = new WorkspaceService(Path.Combine(fixtureDir, "workspaces.json"));
            var wsWin = new WorkspacesWindow(wsSvc, monitorService);
            RenderElementToPng(wsWin.Content as UIElement ?? wsWin, Path.Combine(outputDir, "35_workspaces_3monitor.png"), 900, 620, fixedChildWidth: 860, fixedChildHeight: 580);

            try { Directory.Delete(fixtureDir, recursive: true); } catch { }
        }

        // 36. Command Space 2.0 — Color Swatch & Quick Command Query
        {
            var cmd2 = new CommandSpaceWindow(searchEngine, appIndexer, settingsStore, monitorService, focusGuard);
            cmd2.PrepareForCapture(primaryMonitor, "#C4A7FF", selectFirst: true);
            RenderElementToPng(cmd2.PanelRoot, Path.Combine(outputDir, "36_command_space_2_color.png"), 840, 520, fixedChildWidth: 760);
            cmd2.Cleanup();
        }

        // 37. Settings 16-Section Navigation — Shortcuts & Conflict Guard
        {
            var setShort = new SettingsWindow(settingsStore, monitorService, hotkeyService, appIndexer, () => null);
            setShort.SelectTab("shortcuts");
            RenderElementToPng(setShort.Content as UIElement ?? setShort, Path.Combine(outputDir, "37_settings_shortcuts_16nav.png"), 960, 680, fixedChildWidth: 920, fixedChildHeight: 640);
        }

        // 38. V0.3.5 Settings -> About Expanded Runtime Diagnostics
        {
            var setAbout = new SettingsWindow(settingsStore, monitorService, hotkeyService, appIndexer, () => null)
            {
                ActiveMonitorProvider = () => primaryMonitor
            };
            setAbout.SelectTab("about");
            RenderElementToPng(setAbout.Content as UIElement ?? setAbout, Path.Combine(outputDir, "38_settings_about_diagnostics.png"), 960, 680, fixedChildWidth: 920, fixedChildHeight: 640);
        }

        // 39. V0.3.5 Command Space — All Distinct System Icons Verified (Ekran, Ses, Ağ, Bluetooth, Güç, Depolama, Kişiselleştirme, Görev Yöneticisi)
        {
            var iconStore = new SettingsStore(Path.Combine(outputDir, "_icons_verify.tmp.json"));
            iconStore.Load();
            iconStore.Update(s =>
            {
                s.Favorites =
                [
                    new() { Id = "winset:display", Title = "Ekran", Kind = "Setting", Target = "ms-settings:display", CustomIconKey = "IconMonitor" },
                    new() { Id = "winset:sound", Title = "Ses", Kind = "Setting", Target = "ms-settings:sound", CustomIconKey = "IconVolume" },
                    new() { Id = "winset:network", Title = "Ağ", Kind = "Setting", Target = "ms-settings:network-status", CustomIconKey = "IconNetwork" },
                    new() { Id = "winset:bluetooth", Title = "Bluetooth", Kind = "Setting", Target = "ms-settings:bluetooth", CustomIconKey = "IconBluetooth" },
                    new() { Id = "winset:power", Title = "Güç", Kind = "Setting", Target = "ms-settings:powersleep", CustomIconKey = "IconPower" },
                    new() { Id = "winset:storage", Title = "Depolama", Kind = "Setting", Target = "ms-settings:storagesense", CustomIconKey = "IconStorage" },
                    new() { Id = "winset:personalization", Title = "Kişiselleştirme", Kind = "Setting", Target = "ms-settings:personalization", CustomIconKey = "IconPalette" },
                    new() { Id = "action:taskmgr", Title = "Görev Yöneticisi", Kind = "Action", Target = "taskmgr.exe", CustomIconKey = "IconActivity" }
                ];
                s.RecentLaunches =
                [
                    new() { Id = "rec:update", Title = "Windows Update", Kind = "Setting", Target = "ms-settings:windowsupdate", CustomIconKey = "IconUpdate" },
                    new() { Id = "rec:explorer", Title = "Dosya Gezgini", Kind = "Folder", Target = "explorer.exe", CustomIconKey = "IconFolder" },
                    new() { Id = "action:ik4rus-settings", Title = "IK4RUS Ayarları", Kind = "Action", Target = "ik4rus://settings", CustomIconKey = "IconSettings" }
                ];
            });
            var iconEngine = new SearchEngine(appIndexer, iconStore);
            var cmdIcons = new CommandSpaceWindow(iconEngine, appIndexer, iconStore, monitorService, focusGuard);
            cmdIcons.PrepareForCapture(primaryMonitor, string.Empty, selectFirst: true);
            RenderElementToPng(cmdIcons.PanelRoot, Path.Combine(outputDir, "39_command_space_distinct_icons.png"), 840, 620, fixedChildWidth: 760);
            cmdIcons.Cleanup();
            try { File.Delete(Path.Combine(outputDir, "_icons_verify.tmp.json")); } catch { }
        }

        // 40. V0.3.5 Quick Preview — Real Rendered Multi-Page PDF (Windows.Data.Pdf native rasterization)
        {
            string pdfFixture = Path.Combine(outputDir, "_v035_sample.pdf");
            WriteValidSyntheticPdf(pdfFixture, pageCount: 3);
            var qpPdf = new QuickPreviewWindow(monitorService);
            var pdfLoaded = await QuickPreviewLoader.LoadAsync(pdfFixture);
            qpPdf.RenderResult(pdfLoaded);
            RenderElementToPng(qpPdf.Content as UIElement ?? qpPdf, Path.Combine(outputDir, "40_quick_preview_pdf_rendered.png"), 820, 620, fixedChildWidth: 780, fixedChildHeight: 580);
            qpPdf.ClosePreview();
            qpPdf.Close();
            try { File.Delete(pdfFixture); } catch { }
        }

        // Cleanly close all unshown diagnostic windows constructed for RenderTargetBitmap capture
        // so WPF Application.Shutdown does not tear down detached-content windows inside WndProc.
        if (Application.Current is not null)
        {
            foreach (Window w in Application.Current.Windows.Cast<Window>().ToList())
            {
                try
                {
                    if (w is DynamicCoreWindow dc) dc.StopTracking();
                    if (w is CommandSpaceWindow cs) cs.Cleanup();
                    w.Close();
                }
                catch { }
            }
        }

        try { File.Delete(tempSettingsPath); } catch { }
    }

    /// <summary>
    /// Builds a standards-compliant multi-page PDF 1.4 fixture with exact xref offsets so Windows.Data.Pdf
    /// renders genuine visual pages cleanly without relying on any personal documents.
    /// </summary>
    public static void WriteValidSyntheticPdf(string filePath, int pageCount = 3)
    {
        pageCount = Math.Clamp(pageCount, 1, 200);
        using var ms = new MemoryStream();
        void WriteAscii(string s)
        {
            byte[] b = System.Text.Encoding.ASCII.GetBytes(s);
            ms.Write(b, 0, b.Length);
        }

        var offsets = new List<long> { 0 }; // obj 0 free
        WriteAscii("%PDF-1.4\n");

        int catalogId = 1;
        int pagesId = 2;
        int fontId = 3;
        int firstPageId = 4;

        // Obj 1: Catalog
        offsets.Add(ms.Position);
        WriteAscii($"{catalogId} 0 obj\n<< /Type /Catalog /Pages {pagesId} 0 R >>\nendobj\n");

        // Obj 2: Pages
        var kids = new List<string>();
        for (int i = 0; i < pageCount; i++) kids.Add($"{firstPageId + i * 2} 0 R");
        offsets.Add(ms.Position);
        WriteAscii($"{pagesId} 0 obj\n<< /Type /Pages /Kids [ {string.Join(" ", kids)} ] /Count {pageCount} >>\nendobj\n");

        // Obj 3: Helvetica Font
        offsets.Add(ms.Position);
        WriteAscii($"{fontId} 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n");

        for (int i = 0; i < pageCount; i++)
        {
            int pageObj = firstPageId + i * 2;
            int contentObj = pageObj + 1;
            string streamContent =
                $"0.06 0.08 0.07 rg 0 0 612 792 re f\n" +
                $"0.71 0.96 0.64 rg 48 700 516 44 re f\n" +
                $"0.06 0.08 0.07 rg BT /F1 20 Tf 64 715 Td (IK4RUS Desktop V0.3.5 - PDF Page {i + 1} of {pageCount}) Tj ET\n" +
                $"0.94 0.95 0.96 rg BT /F1 14 Tf 52 640 Td (Native Windows.Data.Pdf Multi-Page Render Test) Tj ET\n" +
                $"0.72 0.76 0.78 rg BT /F1 12 Tf 52 610 Td (Read-only rendering, zoom, wheel navigation, bounded LRU cache.) Tj ET\n";

            offsets.Add(ms.Position);
            WriteAscii($"{pageObj} 0 obj\n<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 {fontId} 0 R >> >> /Contents {contentObj} 0 R >>\nendobj\n");

            offsets.Add(ms.Position);
            WriteAscii($"{contentObj} 0 obj\n<< /Length {streamContent.Length} >>\nstream\n{streamContent}endstream\nendobj\n");
        }

        long xrefPos = ms.Position;
        WriteAscii($"xref\n0 {offsets.Count}\n");
        WriteAscii("0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
            WriteAscii($"{offsets[i]:D10} 00000 n \n");

        WriteAscii($"trailer\n<< /Size {offsets.Count} /Root {catalogId} 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
        File.WriteAllBytes(filePath, ms.ToArray());
    }

    private static FrameworkElement DetachForComposite(FrameworkElement fe)
    {
        if (fe.Parent is Panel p) p.Children.Remove(fe);
        else if (fe.Parent is Decorator d) d.Child = null;
        else if (fe.Parent is ContentControl cc) cc.Content = null;
        return fe;
    }

    private static (float[] Compact, float[] Expanded, float[] Wave) GenerateSyntheticAudioFrame()
    {
        var analyzer = new AudioSpectrumAnalyzer(compactBands: 8, expandedBands: 20);
        analyzer.Configure(48000, 8, 20);

        // Rich deterministic multi-harmonic synthetic fixture spanning bass, mids, and treble for authentic FFT distribution
        double[] freqs = [65, 110, 175, 260, 390, 580, 880, 1320, 1950, 2900, 4400, 6800, 9600];
        double[] amps = [0.22, 0.28, 0.24, 0.20, 0.22, 0.18, 0.20, 0.17, 0.14, 0.11, 0.09, 0.06, 0.04];
        var samples = new float[1024];
        for (int i = 0; i < samples.Length; i++)
        {
            double t = i / 48000.0;
            double v = 0;
            for (int f = 0; f < freqs.Length; f++)
            {
                v += amps[f] * Math.Sin(2.0 * Math.PI * freqs[f] * t + f * 0.73);
            }
            samples[i] = (float)Math.Clamp(v * 0.62, -0.95, 0.95);
        }

        SpectrumFrame frame = null!;
        for (int k = 0; k < 5; k++)
        {
            analyzer.PushMonoSamples(samples);
            frame = analyzer.Analyze();
        }

        return (frame.CompactBands, frame.ExpandedBands, frame.Waveform);
    }

    private static List<double> BuildTrendFromSample(double anchor, int count, double variance)
    {
        var list = new List<double>(count);
        for (int i = 0; i < count; i++)
        {
            double wave = Math.Sin(i * 0.45) * variance + Math.Cos(i * 0.22) * (variance * 0.5);
            list.Add(Math.Clamp(anchor + wave, 1.0, 99.0));
        }
        list[^1] = Math.Clamp(anchor, 0.0, 100.0);
        return list;
    }

    /// <summary>
    /// Selects ONLY standard Windows built-in utilities & Windows Settings targets so screenshots
    /// never leak private user-installed applications or personal files.
    /// </summary>
    private static List<FavoriteEntry> BuildPrivacySafeFavorites(IReadOnlyList<LaunchItem> indexedApps, int count)
    {
        var result = new List<FavoriteEntry>();
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // First include standard Windows PowerShell or Notepad/Paint with real OS executable icons if present
        string[] builtInExePaths =
        [
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            Path.Combine(Environment.SystemDirectory, "notepad.exe"),
            Path.Combine(Environment.SystemDirectory, "mspaint.exe"),
            Path.Combine(Environment.SystemDirectory, "Taskmgr.exe")
        ];
        string[] builtInTitles = ["PowerShell", "Not Defteri", "Paint", "Görev Yöneticisi"];

        for (int i = 0; i < builtInExePaths.Length && result.Count < count; i++)
        {
            if (File.Exists(builtInExePaths[i]))
            {
                string id = $"builtin:{i}";
                usedIds.Add(id);
                result.Add(new FavoriteEntry
                {
                    Id = id,
                    Title = builtInTitles[i],
                    Subtitle = builtInTitles[i],
                    Kind = "App",
                    Target = builtInExePaths[i]
                });
            }
        }

        var fallbackBuiltIns = new FavoriteEntry[]
        {
            new() { Id = "winset:display", Title = "Ekran", Subtitle = "Çözünürlük ve DPI", Kind = "Setting", Target = "ms-settings:display" },
            new() { Id = "winset:sound", Title = "Ses", Subtitle = "Çıkış ve ses düzeyi", Kind = "Setting", Target = "ms-settings:sound" },
            new() { Id = "winset:network", Title = "Ağ", Subtitle = "Ethernet ve Wi-Fi", Kind = "Setting", Target = "ms-settings:network-status" },
            new() { Id = "winset:bluetooth", Title = "Bluetooth", Subtitle = "Kablosuz cihazlar", Kind = "Setting", Target = "ms-settings:bluetooth" },
            new() { Id = "winset:power", Title = "Güç", Subtitle = "Enerji modu", Kind = "Setting", Target = "ms-settings:powersleep" },
            new() { Id = "winset:privacy", Title = "Gizlilik", Subtitle = "İzinler ve güvenlik", Kind = "Setting", Target = "ms-settings:privacy" },
            new() { Id = "winset:gaming", Title = "Oyun Modu", Subtitle = "Oyun tercihleri", Kind = "Setting", Target = "ms-settings:gaming-gamemode" },
            new() { Id = "winset:about", Title = "Sistem", Subtitle = "Cihaz özellikleri", Kind = "Setting", Target = "ms-settings:about" }
        };

        foreach (var fb in fallbackBuiltIns)
        {
            if (result.Count >= count) break;
            if (usedIds.Add(fb.Id)) result.Add(fb);
        }

        return result;
    }

    private static List<RecentLaunchEntry> BuildPrivacySafeRecents() =>
    [
        new() { Id = "rec:personalization", Title = "Kişiselleştirme", Subtitle = "Tema, renk ve görev çubuğu", Kind = "Setting", Target = "ms-settings:personalization", LastLaunchedUtc = DateTime.UtcNow.AddMinutes(-4), LaunchCount = 6 },
        new() { Id = "rec:storage", Title = "Depolama", Subtitle = "Disk kullanımı ve temizleme", Kind = "Setting", Target = "ms-settings:storagesense", LastLaunchedUtc = DateTime.UtcNow.AddMinutes(-12), LaunchCount = 4 },
        new() { Id = "rec:update", Title = "Windows Update", Subtitle = "Sistem güncellemeleri", Kind = "Setting", Target = "ms-settings:windowsupdate", LastLaunchedUtc = DateTime.UtcNow.AddMinutes(-24), LaunchCount = 3 }
    ];

    private static void RenderElementToPng(UIElement element, string filePath, int width, int height, double? fixedChildWidth = null, double? fixedChildHeight = null, Color? bgOverride = null)
    {
        if (element is FrameworkElement fe)
        {
            if (fe.Parent is Panel parentPanel)
                parentPanel.Children.Remove(fe);
            else if (fe.Parent is Decorator parentDec)
                parentDec.Child = null;
            else if (fe.Parent is ContentControl parentCc)
                parentCc.Content = null;

            fe.Margin = new Thickness(0);
            fe.HorizontalAlignment = HorizontalAlignment.Center;
            fe.VerticalAlignment = VerticalAlignment.Center;
            if (fixedChildWidth.HasValue)
                fe.Width = fixedChildWidth.Value;
            if (fixedChildHeight.HasValue)
                fe.Height = fixedChildHeight.Value;
        }

        var host = new Grid
        {
            Width = width,
            Height = height,
            Background = new SolidColorBrush(bgOverride ?? DesignTokens.BgColor)
        };

        host.Children.Add(element);
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();

        const double dpi = 144.0; // Crisp 1.5x HiDPI render
        int pxW = (int)Math.Round(width * dpi / 96.0);
        int pxH = (int)Math.Round(height * dpi / 96.0);

        var rtb = new RenderTargetBitmap(pxW, pxH, dpi, dpi, PixelFormats.Pbgra32);
        rtb.Render(host);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        using var stream = File.Create(filePath);
        encoder.Save(stream);
    }

    /// <summary>
    /// Controlled visual acceptance capture for V1.0-RC2 / V1.0 Stable:
    /// Captures ALL 18 upgraded interactive widgets in BOTH Pistachio (dark) and Porcelain (light)
    /// themes (36 PNGs) + ALL 16 built-in themes (16 PNGs) using strictly deterministic non-private fixtures.
    /// Zero personal desktop/files/media exposed.
    /// </summary>
    public static async Task RunCaptureWidgetsAndThemesAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        LocalizationService.Instance.Language = "tr";

        string tempDir = Path.Combine(outputDir, "_tmp_capture_widgets_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");
        string photoDir = Path.Combine(tempDir, "fixture_photos");
        string sampleFolder = Path.Combine(tempDir, "Proje_Belgeleri");
        Directory.CreateDirectory(photoDir);
        Directory.CreateDirectory(sampleFolder);
        File.WriteAllText(Path.Combine(sampleFolder, "V1_Rapor.md"), "fixture");
        File.WriteAllText(Path.Combine(sampleFolder, "Tasarim.json"), "{}");

        // Deterministic geometric PNGs for Photo Frame fixture (zero personal photos)
        void WriteFixturePng(string path, Color c1, Color c2)
        {
            var bmp = AlbumArtProcessor.CreateSyntheticMockAlbumArt(c1, c2, 320);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(path);
            enc.Save(fs);
        }
        WriteFixturePng(Path.Combine(photoDir, "01_mint.png"), Color.FromRgb(181, 245, 162), Color.FromRgb(32, 74, 52));
        WriteFixturePng(Path.Combine(photoDir, "02_ocean.png"), Color.FromRgb(0, 168, 232), Color.FromRgb(10, 42, 68));

        try
        {
            var settingsStore = new SettingsStore(settingsPath);
            settingsStore.Load();
            ThemeManager.Instance.Initialize(settingsStore);
            var monitorService = new MonitorService();
            var primary = monitorService.GetPrimaryMonitor();
            var focusGuard = new ForegroundFocusGuard();
            var appIndexer = new AppIndexer();
            await appIndexer.IndexAsync();
            var searchEngine = new SearchEngine(appIndexer, settingsStore);

            using var hub = new Ik4rusServiceHub(settingsStore, monitorService);

            // Seed clean deterministic fixtures (no personal data)
            hub.Calendar.AddOrUpdateEvent(new CalendarEventItem { Title = "Tasarım Gözden Geçirme", StartLocal = DateTime.Today.AddHours(14), EndLocal = DateTime.Today.AddHours(15) });
            hub.Calendar.AddOrUpdateEvent(new CalendarEventItem { Title = "V1.0 Performans Kontrolü", StartLocal = DateTime.Today.AddHours(17), EndLocal = DateTime.Today.AddHours(18) });
            hub.Weather.SeedCachedSnapshot(new WeatherSnapshot("Balikesir", 19.4, 18.6, 2, 58, 12.4, 15, DateTime.UtcNow.Date.AddHours(5), DateTime.UtcNow.Date.AddHours(15), DateTime.UtcNow, IsFromOfflineCache: true));
            hub.Countdowns.AddOrUpdate(new CountdownItem { Title = "V1.0 Final Teslimi", Category = CountdownCategory.Custom, TargetLocal = DateTime.Now.AddDays(12) });
            hub.Tasks.AddOrUpdate(new TaskItemModel { Title = "18 widget fonksiyonel doğrulama", Priority = TaskPriorityLevel.High });
            hub.Tasks.AddOrUpdate(new TaskItemModel { Title = "16 tema kontrast kontrolü", IsCompleted = true });
            hub.StickyNotes.SaveNote(new StickyNoteModel { Title = "Çalışma Notu", MarkdownBody = "# Odak Listesi\n- [x] Yedek doğrulandı\n- [ ] Son paketleme", IsPinned = true });
            hub.AppDock.AddFromPath(@"C:\Windows\notepad.exe");
            hub.AppDock.AddFromPath(@"C:\Windows\System32\cmd.exe");
            hub.QuickFolders.AddFolder(sampleFolder, "IconDocuments", "Proje Belgeleri");

            var mockArt = AlbumArtProcessor.CreateSyntheticMockAlbumArt(Color.FromRgb(181, 245, 162), Color.FromRgb(56, 112, 82), 192);
            var (_, expandedBands, wave) = GenerateSyntheticAudioFrame();
            var mockMedia = new MediaPlaybackSnapshot(
                HasActiveSession: true, IsMock: true, SessionKey: "mock:ytm", RawSourceAppId: "YouTube Music (Mock)",
                SourceDisplayName: "YouTube Music (Mock)", Title: "Nocturne in Graphite (Mock)", Artist: "IK4RUS Acoustic Lab",
                AlbumTitle: "Matte Sessions", PlaybackState: MediaPlaybackState.Playing,
                Position: TimeSpan.FromSeconds(86), Duration: TimeSpan.FromSeconds(224), LastTimelineUpdateUtc: DateTime.UtcNow,
                CanPlay: true, CanPause: true, CanTogglePlayPause: true, CanNext: true, CanPrevious: true, CanSeek: true,
                AlbumArt: mockArt, AlbumArtHash: "rc2_mock_art", DominantAccentColor: Color.FromRgb(181, 245, 162), AvailableSources: []);
            hub.Media.PublishExternalSnapshot(mockMedia);

            var factory = new WidgetViewFactory(hub);
            var descriptors = hub.WidgetRegistry.GetAll();
            string[] reviewThemes = ["pistachio", "porcelain"];

            foreach (string themeId in reviewThemes)
            {
                var def = ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                var bg = def.Palette.Resolve().Background;

                int idx = 1;
                foreach (var desc in descriptors)
                {
                    var cfg = new WidgetInstanceConfig
                    {
                        WidgetTypeId = desc.TypeId,
                        Width = Math.Max(desc.DefaultWidthDip, 260),
                        Height = Math.Max(desc.DefaultHeightDip, 150)
                    };
                    if (desc.TypeId == "photo-frame") cfg.CustomSettings["folderPath"] = photoDir;

                    using var frame = new WidgetFrameControl(cfg, hub.WidgetHost, factory);
                    if (desc.TypeId == "visualizer")
                    {
                        hub.AudioSpectrum.DispatchFrame(new SpectrumFrame(
                            [0.5f, 0.7f, 0.6f, 0.4f, 0.3f, 0.25f, 0.2f, 0.1f],
                            expandedBands, wave, 0.7f, 0.5f, 0.2f, 0.32f, false));
                    }
                    else if (desc.TypeId == "media")
                    {
                        hub.Media.PublishExternalSnapshot(mockMedia);
                    }
                    else if (desc.TypeId is "system-monitor" or "network")
                    {
                        await Task.Delay(550);
                    }
                    await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);

                    string fileName = $"widget_{idx:D2}_{desc.TypeId}_{themeId}.png";
                    RenderElementToPng(frame, Path.Combine(outputDir, fileName),
                        (int)cfg.Width + 44, (int)cfg.Height + 44,
                        fixedChildWidth: cfg.Width, fixedChildHeight: cfg.Height,
                        bgOverride: bg);
                    idx++;
                }
            }

            // All 16 built-in themes (Dynamic Core + Command Space preview)
            var fixedTime = new DateTime(2026, 12, 26, 20, 30, 0);
            int tNum = 1;
            foreach (var theme in BuiltInThemes.All)
            {
                var applied = ThemeManager.Instance.SelectTheme(theme.Id, persist: false, transitionMs: 0);
                var bg = applied.Palette.Resolve().Background;
                var core = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
                core.PrepareForCapture(DynamicCoreState.MusicCompact, fixedTime, primary, "Alt+Spc", mockMedia: mockMedia);
                var cmd = new CommandSpaceWindow(searchEngine, appIndexer, settingsStore, monitorService, focusGuard);
                cmd.PrepareForCapture(primary, string.Empty);

                var stack = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (core.CoreCapsuleHost.Parent is Panel p1) p1.Children.Remove(core.CoreCapsuleHost);
                if (cmd.PanelContainer.Parent is Panel p2) p2.Children.Remove(cmd.PanelContainer);
                core.CoreCapsuleHost.Margin = new Thickness(0, 0, 0, 14);
                stack.Children.Add(core.CoreCapsuleHost);
                stack.Children.Add(cmd.PanelContainer);

                RenderElementToPng(stack, Path.Combine(outputDir, $"theme_{tNum:D2}_{theme.Id}.png"), 860, 540, bgOverride: bg);
                cmd.Cleanup();
                tNum++;
            }

            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            File.WriteAllText(Path.Combine(outputDir, "capture_manifest.txt"),
                $"Captured: {DateTimeOffset.Now:O}\nType: Controlled WPF Studio Renders (Zero private desktop/media)\nWidgets: 18 x 2 themes (pistachio + porcelain) = 36 PNGs\nThemes: 16 PNGs\nTotal: 52 PNGs\n");
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Controlled V1.5 UI polish capture (dark Pistachio + light Porcelain):
    /// Captures ThemeStudioView (Gallery + Editor), VisualizerStudioView, SmartProfilesView,
    /// polished upgraded widgets (SystemMonitor, Tasks, AudioMixer, StickyNotes),
    /// and a live FontFamily + ThemeFontScale propagation verification shot.
    /// Zero personal desktop capture, zero personal files/media.
    /// </summary>
    public static async Task RunCaptureV15UiAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        LocalizationService.Instance.Language = "tr";

        string tempDir = Path.Combine(outputDir, "_tmp_capture_v15_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            var settingsStore = new SettingsStore(settingsPath);
            settingsStore.Load();
            ThemeManager.Instance.Initialize(settingsStore);
            var monitorService = new MonitorService();
            using var hub = new Ik4rusServiceHub(settingsStore, monitorService);

            // Seed deterministic non-private fixtures
            hub.Tasks.AddOrUpdate(new TaskItemModel { Title = "Font & ölçek doğrulaması", Priority = TaskPriorityLevel.High });
            hub.Tasks.AddOrUpdate(new TaskItemModel { Title = "Porcelain kontrast kontrolü", IsCompleted = true });
            hub.StickyNotes.SaveNote(new StickyNoteModel { Title = "V1.5 Kontrol", MarkdownBody = "# Odak\n- [x] FontPrimary DynamicResource\n- [ ] Son ekran görüntüleri", IsPinned = true });
            var (_, expandedBands, wave) = GenerateSyntheticAudioFrame();

            string[] reviewThemes = ["pistachio", "porcelain"];
            int count = 0;

            foreach (string themeId in reviewThemes)
            {
                var def = ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                var bg = def.Palette.Resolve().Background;

                // 1. Theme Studio Gallery + Dynamic + Studio 2.0
                var themeGallery = new ThemeStudioView();
                themeGallery.AttachProfileService(hub.Profiles);
                var tgWrap = new Border { Background = new SolidColorBrush(bg), Padding = new Thickness(16), Child = themeGallery };
                RenderElementToPng(tgWrap, Path.Combine(outputDir, $"v15_01_theme_studio_gallery_{themeId}.png"), 720, 820, 720, 820, bgOverride: bg);
                count++;

                // 2. Theme Studio Editor (6 roles incl. Border + HSL readout)
                var themeEditor = new ThemeStudioView();
                themeEditor.AttachProfileService(hub.Profiles);
                themeEditor.OpenEditorTabForCapture();
                var teWrap = new Border { Background = new SolidColorBrush(bg), Padding = new Thickness(16), Child = themeEditor };
                RenderElementToPng(teWrap, Path.Combine(outputDir, $"v15_02_theme_studio_editor_{themeId}.png"), 720, 760, 720, 760, bgOverride: bg);
                count++;

                // 3. Visualizer Studio 2.0
                using var vizStudio = new Shell.VisualizerStudio.VisualizerStudioView(hub, subscribeImmediately: false);
                vizStudio.LivePreviewControl.UpdateFrame(expandedBands, wave, false);
                var vsWrap = new Border { Background = new SolidColorBrush(bg), Padding = new Thickness(14), Child = vizStudio };
                RenderElementToPng(vsWrap, Path.Combine(outputDir, $"v15_03_visualizer_studio_{themeId}.png"), 720, 760, 720, 760, bgOverride: bg);
                count++;

                // 4. Smart Profiles 2.0
                using var profilesView = new Shell.Profiles.SmartProfilesView(hub);
                var spWrap = new Border { Background = new SolidColorBrush(bg), Padding = new Thickness(14), Child = profilesView };
                RenderElementToPng(spWrap, Path.Combine(outputDir, $"v15_04_smart_profiles_{themeId}.png"), 720, 680, 720, 680, bgOverride: bg);
                count++;

                // 5. Polished Widgets 2x2 Showcase (System Monitor, Tasks, Audio Mixer, Sticky Notes)
                var factory = new WidgetViewFactory(hub);
                var grid = new Grid { Margin = new Thickness(14) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(220) });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(260) });

                var cfgSys = new WidgetInstanceConfig { WidgetTypeId = "system-monitor", Width = 310, Height = 196 };
                var cfgAudio = new WidgetInstanceConfig { WidgetTypeId = "audio-mixer", Width = 310, Height = 196 };
                var cfgTasks = new WidgetInstanceConfig { WidgetTypeId = "tasks", Width = 310, Height = 236 };
                var cfgNotes = new WidgetInstanceConfig { WidgetTypeId = "sticky-notes", Width = 310, Height = 236 };

                using var fSys = new WidgetFrameControl(cfgSys, hub.WidgetHost, factory);
                using var fAudio = new WidgetFrameControl(cfgAudio, hub.WidgetHost, factory);
                using var fTasks = new WidgetFrameControl(cfgTasks, hub.WidgetHost, factory);
                using var fNotes = new WidgetFrameControl(cfgNotes, hub.WidgetHost, factory);

                await Task.Delay(500);
                await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);

                Grid.SetRow(fSys, 0); Grid.SetColumn(fSys, 0);
                Grid.SetRow(fAudio, 0); Grid.SetColumn(fAudio, 1);
                Grid.SetRow(fTasks, 1); Grid.SetColumn(fTasks, 0);
                Grid.SetRow(fNotes, 1); Grid.SetColumn(fNotes, 1);
                grid.Children.Add(fSys);
                grid.Children.Add(fAudio);
                grid.Children.Add(fTasks);
                grid.Children.Add(fNotes);

                RenderElementToPng(grid, Path.Combine(outputDir, $"v15_05_widgets_polish_{themeId}.png"), 700, 520, bgOverride: bg);
                count++;
            }

            // 6. Live Font Family + ThemeFontScale Propagation Proof (Georgia 1.20x vs Inter 1.00x)
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            ThemeManager.Instance.ConfigureStudio2Preferences(fontFamily: "Georgia", fontScale: 1.20, persist: false, transitionMs: 0);
            var scaledStudio = new ThemeStudioView();
            scaledStudio.AttachProfileService(hub.Profiles);
            var darkBg = ThemeManager.Instance.SelectedTheme.Palette.Resolve().Background;
            var scaledWrap = new Border { Background = new SolidColorBrush(darkBg), Padding = new Thickness(16), Child = scaledStudio };
            RenderElementToPng(scaledWrap, Path.Combine(outputDir, "v15_06_font_propagation_georgia_120_dark.png"), 720, 620, 720, 620, bgOverride: darkBg);
            count++;

            ThemeManager.Instance.ConfigureStudio2Preferences(fontFamily: "Inter", fontScale: 1.0, persist: false, transitionMs: 0);
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            File.WriteAllText(Path.Combine(outputDir, "capture_v15_manifest.txt"),
                $"Captured: {DateTimeOffset.Now:O}\nType: Controlled V1.5 UI Polish Captures (Zero private desktop/media)\nTotal PNGs: {count}\n");
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Controlled V2.0-DEV.2 Stage 1 UI preview capture (Clipboard Studio 2.0 + Multi File Shelf 2.0)
    /// across Dark Pistachio & Light Porcelain using 100% synthetic test fixtures (zero personal clipboard/files/desktop).
    /// </summary>
    public static Task RunCaptureV20Stage1UiAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v20_s1_cap_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var settingsStore = new SettingsStore(settingsPath);
            settingsStore.Load();
            LocalizationService.Instance.Language = "tr";
            ThemeManager.Instance.Initialize(settingsStore);

            var monitorService = new MonitorService();
            var primary = monitorService.GetPrimaryMonitor();

            // Synthetic files for reference-only shelf fixtures
            string folderA = Path.Combine(tempDir, "ProjeDosyalari");
            string folderB = Path.Combine(tempDir, "TasarimVarliklari");
            Directory.CreateDirectory(folderA);
            Directory.CreateDirectory(folderB);
            string fDoc = Path.Combine(folderA, "Mimari_Ozet_V2.pdf");
            string fZip = Path.Combine(folderA, "IK4RUS_AssetPack.zip");
            string fCode = Path.Combine(folderA, "ShelfRouter.cs");
            string fImg = Path.Combine(folderB, "pistachio_swatch.png");
            File.WriteAllBytes(fDoc, new byte[48_120]);
            File.WriteAllBytes(fZip, new byte[245_760]);
            File.WriteAllText(fCode, "// Synthetic test fixture\npublic sealed class ShelfRouter { }\n");
            var mockArt = AlbumArtProcessor.CreateSyntheticMockAlbumArt(Color.FromRgb(181, 245, 162), Color.FromRgb(42, 82, 58), 160);
            using (var fs = File.Create(fImg))
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(mockArt));
                enc.Save(fs);
            }

            // Synthetic Clipboard Studio fixture (NEVER touches live OS clipboard)
            using var clipSvc = new ClipboardService(Path.Combine(tempDir, "clip_cap.dpapi"));
            clipSvc.Configure(enabled: true, persistEncrypted: false, incognitoMode: false, maxItems: 80, retentionDays: 7, excludedApps: ["KeePassXC"], screenSecrets: true);
            clipSvc.CaptureTextFixture("ghp_SyntheticBlockedToken1234567890ABCDEF", "Terminal"); // intentionally screened
            var c1 = clipSvc.CaptureTextFixture(
                "using IK4RUS.Desktop.Core.Shelf;\n\npublic sealed class ShelfDispatch\n{\n    public int RouteFiles(ShelfService shelf, string[] paths)\n    {\n        return shelf.AddPaths(paths);\n    }\n}",
                "VisualStudio");
            if (c1 is not null) { clipSvc.TogglePin(c1.Id); clipSvc.ToggleFavorite(c1.Id); }
            clipSvc.CaptureTextFixture("https://lrclib.net/docs", "Zen");
            clipSvc.CaptureTextFixture("IK4RUS V2.0 Türkçe karakter ve uzun metin önizleme testi: şğıöüç ŞĞİÖÜÇ — yalnızca yerel bellek ve isteğe bağlı DPAPI.", "Notepad");
            clipSvc.CaptureFilesFixture([fDoc, fZip], "Explorer");

            // Synthetic Multi File Shelf fixture (3 shelves: temp + pinned + temp)
            var shelfSvc = new ShelfService(Path.Combine(tempDir, "shelf_cap.json"));
            shelfSvc.AddPaths([fDoc], loadThumbnails: false);
            var projShelf = shelfSvc.CreateShelf("Proje", isPinnedShelf: true, activate: true);
            shelfSvc.AddPaths([fDoc, fZip, fImg, fCode], loadThumbnails: true);
            shelfSvc.AddTextOrUrl("https://github.com/microsoft/PowerToys");
            shelfSvc.TogglePin(shelfSvc.Items[0].Id);
            shelfSvc.Items[0].IsSelected = true;
            shelfSvc.Items[1].IsSelected = true;
            shelfSvc.CreateShelf("Tasarım", isPinnedShelf: false, activate: false);
            shelfSvc.SwitchShelf(projShelf.Id);

            int count = 0;
            foreach (string themeId in new[] { "pistachio", "porcelain" })
            {
                var def = ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                var bg = def.Palette.Resolve().Background;

                var clipWin = new ClipboardWindow(clipSvc, monitorService);
                clipWin.PrepareForCapture("All", selectedIndex: 0);
                RenderElementToPng(clipWin.Content as UIElement ?? clipWin, Path.Combine(outputDir, $"v20_stage1_clipboard_studio_{themeId}.png"), 780, 600, fixedChildWidth: 740, fixedChildHeight: 560, bgOverride: bg);
                clipWin.Close();
                count++;

                var shelfWin = new ShelfWindow(shelfSvc, monitorService);
                shelfWin.Configure("Right", 0.96, "Normal", "Center");
                shelfWin.PrepareForCapture(primary);
                RenderElementToPng(shelfWin.Content as UIElement ?? shelfWin, Path.Combine(outputDir, $"v20_stage1_file_shelf_multi_{themeId}.png"), 380, 580, fixedChildWidth: 332, fixedChildHeight: 540, bgOverride: bg);
                shelfWin.Close();
                count++;
            }

            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            File.WriteAllText(Path.Combine(outputDir, "capture_v20_stage1_manifest.txt"),
                $"Captured: {DateTimeOffset.Now:O}\nType: Controlled V2.0-DEV.2 Stage 1 Synthetic Previews (Clipboard Studio 2.0 + Multi File Shelf 2.0)\nPrivacy: Zero personal clipboard, zero live desktop/screen capture, synthetic temp fixtures only.\nTotal PNGs: {count}\n");
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Controlled V2.0-DEV.3 Stage 2 UI preview capture (Control Center with Audio Focus Deck +
    /// Capability-Aware Per-Monitor DDC/CI + Quick Actions Customizer + Notification Hub)
    /// across Dark Pistachio & Light Porcelain using 100% synthetic fixtures (zero real audio/notifications/monitors mutated).
    /// </summary>
    public static Task RunCaptureV20Stage2UiAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v20_s2_cap_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var settingsStore = new SettingsStore(settingsPath);
            settingsStore.Load();
            LocalizationService.Instance.Language = "tr";
            ThemeManager.Instance.Initialize(settingsStore);

            var monitorService = new MonitorService();
            using var audioSvc = new WindowsAudioControlService();
            using var hub = new Ik4rusServiceHub(settingsStore, monitorService, audioSvc);

            // Synthetic audio outputs & sessions (NEVER reads or mutates real OS audio)
            var mockOutputs = new List<AudioEndpointInfo>
            {
                new("out:1", "Studio DAC USB (Mock)", true, false, AudioDeviceType.Usb),
                new("out:2", "Open-Back Headphones (Mock)", false, false, AudioDeviceType.Headphones)
            };
            var mockSessions = new List<AppAudioSessionInfo>
            {
                new("s1", 1001, "Discord (Mock)", "discord.exe", 100, false, true, false, null, 0.25f),
                new("s2", 1002, "Müzik Çalar (Mock)", "music.exe", 36, false, true, false, null, 0.14f),
                new("s3", 1003, "Tarayıcı (Mock)", "browser.exe", 42, false, true, false, null, 0.08f)
            };

            // Synthetic per-monitor DDC/CI capability fixture (1 R/W, 1 Read-Only, 1 Unsupported)
            var mockMonitors = new List<MonitorBrightnessItem>
            {
                new((IntPtr)1, 1, @"\\.\DISPLAY1", "D1 · DELL E2720HS", true, CanRead: true, CanWrite: true, CurrentPercent: 78, 0, 100, "DDC/CI R/W (78%)"),
                new((IntPtr)2, 2, @"\\.\DISPLAY2", "D2 · LS24D36xG", false, CanRead: true, CanWrite: false, CurrentPercent: 64, 0, 100, "DDC/CI read-only (64%)"),
                new((IntPtr)3, 3, @"\\.\DISPLAY3", "D3 · VX2458", false, CanRead: false, CanWrite: false, CurrentPercent: 0, 0, 100, "DDC/CI unsupported by display/driver")
            };

            var mockAfConfig = new AudioFocusConfig(
                Enabled: true,
                AutoDuckOnPriorityAudio: true,
                RememberAppVolumes: true,
                DuckReductionPercent: 55,
                MinDuckedVolumePercent: 8,
                PriorityApps: ["Discord", "Teams", "Zoom"],
                ExcludedApps: ["obs64"]);
            var mockAfStatus = new AudioFocusStatus(
                IsEnabled: true,
                IsManualDuckingActive: false,
                IsAutoDuckingActive: true,
                IsDuckingActive: true,
                ActiveTriggerApp: "Discord",
                DuckedSessionCount: 2,
                PreservedManualOverridesCount: 1,
                EndpointId: "out:1",
                DiagnosticSummary: "Auto ducking on active audio signal from Discord (-55%, 2 session(s))");

            // Synthetic Notification Hub fixture (zero personal notifications read)
            var notifHub = hub.NotificationHub;
            notifHub.Configure(new NotificationHubConfig(
                Enabled: true,
                PersistHistory: false,
                MaxItems: 200,
                RetentionDays: 14,
                QuietOnGaming: true,
                QuietOnFocus: true,
                ManualQuietMode: false,
                EnableWindowsBridge: true));

            var n1 = notifHub.Ingest("IK4RUS_AssetPack.zip indirmesi tamamlandı (240 KB) · Güvenli ZIP çıkarıcı hazır", "Downloads", "Downloads", CoreNotificationKind.DownloadProgress, CoreNotificationPriority.Normal, "ik4rus://downloads");
            if (n1 is not null) notifHub.TogglePin(n1.Id);
            notifHub.Ingest("Discord aktif ses sinyali algılandı · 2 uygulama -%55 kısıldı (manuel ayarlar korundu)", "Audio Focus", "Audio Focus", CoreNotificationKind.General, CoreNotificationPriority.Normal, "ik4rus://control-center");
            notifHub.Ingest("Takvim · V2.0 Aşama 2 Gözden Geçirme (15 dk kaldı)", "Calendar", "Calendar", CoreNotificationKind.CalendarReminder, CoreNotificationPriority.High);
            notifHub.Ingest("Oyun modu aktifken gelen bildirim sessiz kuyruğa alındı (sentetik test)", "Profiles", "Profiles", CoreNotificationKind.ProfileSwitched, CoreNotificationPriority.Normal, forceSilentQueue: true);
            var n5 = notifHub.Ingest("Tema · Pistachio Light/Dark senkronize edildi", "Themes", "Themes", CoreNotificationKind.ThemeChanged, CoreNotificationPriority.Low, "ik4rus://settings/themes");
            if (n5 is not null) notifHub.MarkRead(n5.Id, true);

            int count = 0;
            foreach (string themeId in new[] { "pistachio", "porcelain" })
            {
                var def = ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                var bg = def.Palette.Resolve().Background;

                var cc = new ControlCenterWindow(audioSvc, monitorService);
                cc.AttachServiceHub(hub, settingsStore);
                cc.PrepareForCapture(64, false, mockOutputs, "USB Mic (Mock)", false, mockSessions, showBrightness: false, brightnessPercent: 0, expandSystemMonitor: false, expandOutputs: false, expandAppMixer: true);
                cc.PrepareStage2Preview(mockMonitors, mockAfConfig, mockAfStatus, expandAudioFocus: true, openQuickActionsCustomizer: false);
                RenderElementToPng(cc.Content as UIElement ?? cc, Path.Combine(outputDir, $"v20_stage2_control_center_{themeId}.png"), 476, 860, fixedChildWidth: 456, fixedChildHeight: 830, bgOverride: bg);
                cc.Close();
                count++;

                var nhWin = new NotificationHubWindow(notifHub, monitorService);
                nhWin.PrepareForCapture(groupBySource: true, showSourcePrefs: true, filter: NotificationHubFilter.All);
                RenderElementToPng(nhWin.Content as UIElement ?? nhWin, Path.Combine(outputDir, $"v20_stage2_notification_hub_{themeId}.png"), 564, 636, fixedChildWidth: 540, fixedChildHeight: 610, bgOverride: bg);
                nhWin.Close();
                count++;
            }

            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            File.WriteAllText(Path.Combine(outputDir, "capture_v20_stage2_manifest.txt"),
                $"Captured: {DateTimeOffset.Now:O}\nType: Controlled V2.0-DEV.3 Stage 2 Synthetic Previews (Control Center Audio Focus + Per-Monitor DDC/CI + Notification Hub)\nPrivacy: Zero real OS audio mutation, zero personal notifications read, zero live desktop capture.\nTotal PNGs: {count}\n");
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
        return Task.CompletedTask;
    }

    private sealed class SyntheticCaptureWindowBackend(IReadOnlyList<TrackedWindowInfo> windows) : IWindowTrackerBackend
    {
        public bool SupportsRealDwmThumbnails => false;
        public IReadOnlyList<TrackedWindowInfo> EnumerateWindows(IReadOnlyList<MonitorInfoModel> monitors, IReadOnlyDictionary<IntPtr, (DateTime Utc, long Seq)> mruLookup) => windows;
        public IntPtr GetForegroundWindowHandle() => windows.FirstOrDefault(w => w.IsActive)?.Hwnd ?? IntPtr.Zero;
        public bool IsWindowAlive(IntPtr hwnd) => windows.Any(w => w.Hwnd == hwnd);
        public bool TryGetWindowRect(IntPtr hwnd, out int l, out int t, out int w, out int h) { l = t = 0; w = 1280; h = 720; return true; }
        public bool ActivateWindow(IntPtr hwnd) => true;
        public bool MinimizeWindow(IntPtr hwnd) => true;
        public bool ToggleMaximizeWindow(IntPtr hwnd) => true;
        public bool MoveWindowToMonitor(IntPtr hwnd, MonitorInfoModel targetMonitor) => true;
        public bool RequestCloseWindow(IntPtr hwnd) => true;
        public bool LaunchWithFiles(string executablePath, IReadOnlyList<string> filePaths) => true;
        public void StartEventHook(Action<IntPtr, uint> onWinEvent) { }
        public void StopEventHook() { }
        public void Dispose() { }
    }

    /// <summary>
    /// Controlled V2.0-DEV.4 Stage 3 UI preview capture (App Switcher 2.0 + Standalone IK4RUS Dock + Universal PiP)
    /// across Dark Pistachio & Light Porcelain using 100% synthetic window fixtures (zero personal desktop capture).
    /// </summary>
    public static Task RunCaptureV20Stage3UiAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v20_s3_cap_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var settingsStore = new SettingsStore(settingsPath);
            settingsStore.Load();
            LocalizationService.Instance.Language = "tr";
            ThemeManager.Instance.Initialize(settingsStore);

            var monitorService = new MonitorService();
            var mockThumbCode = AlbumArtProcessor.CreateSyntheticMockAlbumArt(Color.FromRgb(181, 245, 162), Color.FromRgb(26, 44, 34), 320);
            var mockThumbVideo = AlbumArtProcessor.CreateSyntheticMockAlbumArt(Color.FromRgb(126, 200, 248), Color.FromRgb(24, 42, 62), 320);

            var syntheticWindows = new List<TrackedWindowInfo>
            {
                new((IntPtr)0x1001, 4101, "Code", @"C:\Mock\Code.exe", "Chrome_WidgetWin_1", "WindowTrackerService.cs — IK4RUS-Desktop-V2 (Mock)", @"\\.\DISPLAY1", "D1 · DELL E2720HS", 0, TrackedWindowState.Maximized, true, false, 0, 0, 1920, 1040, DateTime.UtcNow, 10, mockThumbCode),
                new((IntPtr)0x1002, 4102, "Code", @"C:\Mock\Code.exe", "Chrome_WidgetWin_1", "UniversalPipWindow.xaml — IK4RUS-Desktop-V2 (Mock)", @"\\.\DISPLAY1", "D1 · DELL E2720HS", 0, TrackedWindowState.Normal, false, false, 120, 80, 1440, 880, DateTime.UtcNow.AddSeconds(-12), 9, mockThumbCode),
                new((IntPtr)0x1003, 4103, "Zen", @"C:\Mock\Zen.exe", "MozillaWindowClass", "DWM Thumbnail API Docs — Synthetic Fixture", @"\\.\DISPLAY2", "D2 · LS24D36xG", 1, TrackedWindowState.Normal, false, false, 1920, 0, 1920, 1040, DateTime.UtcNow.AddSeconds(-25), 8, mockThumbVideo),
                new((IntPtr)0x1004, 4104, "Terminal", @"C:\Mock\wt.exe", "CASCADIA_HOSTING_WINDOW_CLASS", "dotnet build -c Release (Mock)", @"\\.\DISPLAY2", "D2 · LS24D36xG", 1, TrackedWindowState.Normal, false, false, 2020, 120, 1100, 680, DateTime.UtcNow.AddSeconds(-40), 7, mockThumbCode),
                new((IntPtr)0x1005, 4105, "Player", @"C:\Mock\Player.exe", "DRM_Player", "Korumalı Medya Oturumu (Mock DRM)", @"\\.\DISPLAY3", "D3 · VX2458", 2, TrackedWindowState.Minimized, false, true, -1920, 0, 1280, 720, DateTime.UtcNow.AddSeconds(-60), 6, null)
            };

            using var tracker = new WindowTrackerService(monitorService, new SyntheticCaptureWindowBackend(syntheticWindows));
            tracker.RefreshSnapshot();

            var dockStore = new AppDockStore(tempDir);
            dockStore.AddFromPath(@"C:\Mock\Code.exe");
            dockStore.AddFromPath(@"C:\Mock\Zen.exe");
            dockStore.AddFromPath(@"C:\Mock\wt.exe");

            using var pipSvc = new UniversalPipService(tracker, monitorService);
            var pipRes = pipSvc.CreateSession(syntheticWindows[2], new PipSessionOptions(
                SourceCrop: new DwmPixelRect(140, 80, 1140, 640),
                LockAspectRatio: true,
                Opacity: 0.96,
                Topmost: true,
                ClickThrough: false,
                SnapToEdges: true));

            int count = 0;
            foreach (string themeId in new[] { "pistachio", "porcelain" })
            {
                var def = ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                var bg = def.Palette.Resolve().Background;

                var switcher = new AppSwitcherWindow(tracker, monitorService);
                switcher.Configure(0.96, reduceMotion: true);
                switcher.PrepareForCapture(SwitcherGroupMode.Monitor, selectedIndex: 0);
                RenderElementToPng(switcher.Content as UIElement ?? switcher, Path.Combine(outputDir, $"v20_stage3_app_switcher_{themeId}.png"), 880, 580, fixedChildWidth: 860, fixedChildHeight: 560, bgOverride: bg);
                switcher.Close();
                count++;

                var dock = new StandaloneDockWindow(dockStore, tracker, monitorService);
                dock.PrepareForCapture(new StandaloneDockConfig(Enabled: true, Edge: DockEdge.Bottom, IconSizeDip: 46, MagnificationEnabled: true, Material: DockMaterialStyle.Glass, Opacity: 0.96, ShowRunningApps: true, ReduceMotion: true), expandFirstMultiWindow: true);
                RenderElementToPng(dock.Content as UIElement ?? dock, Path.Combine(outputDir, $"v20_stage3_standalone_dock_{themeId}.png"), 520, 260, fixedChildWidth: 480, fixedChildHeight: 220, bgOverride: bg);
                dock.Close();
                count++;

                if (pipRes.Success && pipRes.Session is not null)
                {
                    var pipWin = new UniversalPipWindow(pipSvc, pipRes.Session);
                    pipWin.PrepareForCapture(mockThumbVideo);
                    RenderElementToPng(pipWin.Content as UIElement ?? pipWin, Path.Combine(outputDir, $"v20_stage3_universal_pip_{themeId}.png"), 470, 320, fixedChildWidth: 440, fixedChildHeight: 290, bgOverride: bg);
                    pipWin.Close();
                    // Re-create session for next theme since OnClosed closes the session
                    pipRes = pipSvc.CreateSession(syntheticWindows[2], new PipSessionOptions(
                        SourceCrop: new DwmPixelRect(140, 80, 1140, 640),
                        LockAspectRatio: true,
                        Opacity: 0.96,
                        Topmost: true,
                        ClickThrough: false,
                        SnapToEdges: true));
                    count++;
                }
            }

            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            File.WriteAllText(Path.Combine(outputDir, "capture_v20_stage3_manifest.txt"),
                $"Captured: {DateTimeOffset.Now:O}\nType: Controlled V2.0-DEV.4 Stage 3 Synthetic Previews (App Switcher 2.0 + Standalone Dock + Universal PiP)\nPrivacy: Zero personal desktop capture, zero real window enumeration/manipulation, synthetic mock fixtures only.\nTotal PNGs: {count}\n");
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Controlled V2.0-DEV.5 Stage 4 UI preview capture (Screen Capture Studio + Recorder Studio + Recording Indicator Pill)
    /// across Dark Pistachio & Light Porcelain using 100% synthetic images/fixtures (zero personal desktop/audio/mic capture).
    /// </summary>
    public static Task RunCaptureV20Stage4UiAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v20_s4_cap_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var settingsStore = new SettingsStore(settingsPath);
            settingsStore.Load();
            LocalizationService.Instance.Language = "tr";
            ThemeManager.Instance.Initialize(settingsStore);

            var monitorService = new MonitorService();
            using var captureSvc = new ScreenCaptureService(monitorService);
            using var recorderSvc = new ScreenRecorderService(monitorService);

            int count = 0;
            foreach (string themeId in new[] { "pistachio", "porcelain" })
            {
                var def = ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                var bg = def.Palette.Resolve().Background;

                var capWin = new CaptureStudioWindow(captureSvc, monitorService);
                capWin.PrepareForCapture(enableBeautifier: true, templateId: themeId == "porcelain" ? "porcelain-doc" : "pistachio-glow");
                RenderElementToPng(capWin.Content as UIElement ?? capWin, Path.Combine(outputDir, $"v20_stage4_capture_studio_{themeId}.png"), 1060, 700, fixedChildWidth: 1040, fixedChildHeight: 680, bgOverride: bg);
                capWin.Close();
                count++;

                var recWin = new RecorderStudioWindow(recorderSvc);
                recWin.PrepareForCapture();
                RenderElementToPng(recWin.Content as UIElement ?? recWin, Path.Combine(outputDir, $"v20_stage4_recorder_studio_{themeId}.png"), 880, 630, fixedChildWidth: 860, fixedChildHeight: 610, bgOverride: bg);
                recWin.Close();
                count++;

                var indWin = new RecordingIndicatorWindow(monitorService);
                indWin.UpdateSnapshot(new RecordingIndicatorSnapshot(
                    IsVisible: true,
                    RecorderState: RecorderState.Recording,
                    ReplayState: ReplayBufferState.Off,
                    ElapsedRecording: TimeSpan.FromSeconds(42),
                    BufferedReplayWindow: TimeSpan.Zero,
                    SystemAudioActive: false,
                    MicrophoneActive: false,
                    EncoderLabel: "MF H.264",
                    StatusText: "REC"));
                RenderElementToPng(indWin.Content as UIElement ?? indWin, Path.Combine(outputDir, $"v20_stage4_recording_indicator_{themeId}.png"), 340, 68, fixedChildWidth: 320, fixedChildHeight: 48, bgOverride: bg);
                indWin.Close();
                count++;
            }

            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            File.WriteAllText(Path.Combine(outputDir, "capture_v20_stage4_manifest.txt"),
                $"Captured: {DateTimeOffset.Now:O}\nType: Controlled V2.0-DEV.5 Stage 4 Synthetic Previews (Screen Capture Studio + Recorder Studio + Recording Indicator)\nPrivacy: Zero personal desktop capture, zero real audio/mic recording, synthetic non-personal fixtures only.\nTotal PNGs: {count}\n");
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Controlled V2.0-DEV.6 Stage 4 Residual + Stage 5 UI preview capture:
    /// Dynamic Core REC &amp; REPLAY contextual pills, updated Recorder Studio (AAC + honest App Audio note),
    /// and Settings Window V2.0 Module/Capture/Recorder/Shortcuts cards across Dark Pistachio &amp; Light Porcelain.
    /// Zero personal desktop capture, zero live audio/mic recording.
    /// </summary>
    public static Task RunCaptureV20Stage5UiAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        string tempDir = Path.Combine(Path.GetTempPath(), "ik4rus_v20_s5_cap_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var settingsStore = new SettingsStore(settingsPath);
            settingsStore.Load();
            LocalizationService.Instance.Language = "tr";
            ThemeManager.Instance.Initialize(settingsStore);

            var monitorService = new MonitorService();
            var focusGuard = new ForegroundFocusGuard();
            var appIndexer = new AppIndexer();
            var searchEngine = new SearchEngine(appIndexer, settingsStore);
            var primaryMonitor = monitorService.GetPrimaryMonitor();
            var fixedTime = new DateTime(2026, 12, 27, 08, 45, 12);

            using var hotkeyService = new GlobalHotkeyService();
            using var recorderSvc = new ScreenRecorderService(monitorService);
            using var hub = new Ik4rusServiceHub(settingsStore, monitorService);

            int count = 0;
            foreach (string themeId in new[] { "pistachio", "porcelain" })
            {
                var def = ThemeManager.Instance.SelectTheme(themeId, persist: false, transitionMs: 0);
                var bg = def.Palette.Resolve().Background;

                // 1. Dynamic Core REC pill + REPLAY pill stacked composite
                var coreRec = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
                coreRec.PrepareForCapture(DynamicCoreState.Idle, fixedTime, primaryMonitor, "Alt+Spc");
                coreRec.UpdateRecorderContext(new RecordingIndicatorSnapshot(
                    IsVisible: true,
                    RecorderState: RecorderState.Recording,
                    ReplayState: ReplayBufferState.Off,
                    ElapsedRecording: TimeSpan.FromSeconds(42),
                    BufferedReplayWindow: TimeSpan.Zero,
                    SystemAudioActive: true,
                    MicrophoneActive: true,
                    EncoderLabel: "MF H.264 + AAC",
                    StatusText: "REC"), immediate: true);

                var coreReplay = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
                coreReplay.PrepareForCapture(DynamicCoreState.Idle, fixedTime, primaryMonitor, "Alt+Spc");
                coreReplay.UpdateRecorderContext(new RecordingIndicatorSnapshot(
                    IsVisible: true,
                    RecorderState: RecorderState.Idle,
                    ReplayState: ReplayBufferState.Buffering,
                    ElapsedRecording: TimeSpan.Zero,
                    BufferedReplayWindow: TimeSpan.FromSeconds(30),
                    SystemAudioActive: true,
                    MicrophoneActive: false,
                    EncoderLabel: "MF H.264 + AAC",
                    StatusText: "REPLAY"), immediate: true);

                var coreStack = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var recEl = DetachForComposite(coreRec.CoreCapsuleHost);
                recEl.HorizontalAlignment = HorizontalAlignment.Center;
                recEl.Margin = new Thickness(0, 0, 0, 18);
                var repEl = DetachForComposite(coreReplay.CoreCapsuleHost);
                repEl.HorizontalAlignment = HorizontalAlignment.Center;
                coreStack.Children.Add(recEl);
                coreStack.Children.Add(repEl);
                RenderElementToPng(coreStack, Path.Combine(outputDir, $"v20_stage5_dynamic_core_rec_replay_{themeId}.png"), 520, 180, bgOverride: bg);
                count++;

                // 2. Updated Recorder Studio with AAC 48kHz audio & honest App Audio note
                var recWin = new RecorderStudioWindow(recorderSvc);
                recWin.PrepareForCapture();
                RenderElementToPng(recWin.Content as UIElement ?? recWin, Path.Combine(outputDir, $"v20_stage5_recorder_aac_{themeId}.png"), 880, 630, fixedChildWidth: 860, fixedChildHeight: 610, bgOverride: bg);
                recWin.Close();
                count++;

                // 3. Settings Window — Shortcuts & V2.0 Module Summary
                var setWin = new SettingsWindow(settingsStore, monitorService, hotkeyService, appIndexer, () => null, hub);
                setWin.SelectTab("shortcuts");
                RenderElementToPng(setWin.Content as UIElement ?? setWin, Path.Combine(outputDir, $"v20_stage5_settings_shortcuts_{themeId}.png"), 960, 680, fixedChildWidth: 920, fixedChildHeight: 640, bgOverride: bg);
                setWin.Close();
                count++;
            }

            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            File.WriteAllText(Path.Combine(outputDir, "capture_v20_stage5_manifest.txt"),
                $"Captured: {DateTimeOffset.Now:O}\nType: Controlled V2.0-DEV.6 Stage 4 Residual + Stage 5 Synthetic Previews (Dynamic Core REC/REPLAY + Recorder AAC + Settings V2 Shortcuts)\nPrivacy: Zero personal desktop capture, zero real audio/mic recording, synthetic fixtures only.\nTotal PNGs: {count}\n");
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
        return Task.CompletedTask;
    }
}
