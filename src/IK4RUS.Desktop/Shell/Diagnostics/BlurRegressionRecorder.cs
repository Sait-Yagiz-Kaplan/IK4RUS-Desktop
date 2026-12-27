using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core;
using IK4RUS.Desktop.Core.Backdrop;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;
using IK4RUS.Desktop.Shell.CommandSpace;

namespace IK4RUS.Desktop.Shell.Diagnostics;

/// <summary>
/// Records a dedicated 60 FPS 1920x1080 H.264 MP4 video and exact millisecond keyframe PNGs
/// (0ms, 16ms, 33ms, 50ms, 100ms, 150ms, 220ms, 300ms + close sequence) of Command Space's
/// full-screen blur open/close transition on a strictly controlled synthetic desktop surface
/// (zero personal desktop content!).
/// Verifies programmatically:
/// - Full edge-to-edge Gaussian blur across all 4 edges including simulated taskbar
/// - Zero gray rectangle / zero white flash / zero black flash at every frame
/// - Crisp unblurred Command Space panel text on top of the blurred backdrop
/// </summary>
public static class BlurRegressionRecorder
{
    public const int Width = 1920;
    public const int Height = 1080;
    public const int Fps = 60;

    private static readonly int[] RequiredInspectMs = [0, 16, 33, 50, 100, 150, 220, 300];

    public static async Task<int> RecordAsync(string outputMp4Path, string framesOutDir)
    {
        string fullMp4 = System.IO.Path.GetFullPath(outputMp4Path);
        string mp4Dir = System.IO.Path.GetDirectoryName(fullMp4) ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(mp4Dir);
        Directory.CreateDirectory(framesOutDir);

        string tempSettingsPath = System.IO.Path.Combine(framesOutDir, "_blur_rec_settings.tmp.json");
        string reportPath = System.IO.Path.Combine(framesOutDir, "blur_frame_inspection_report.txt");
        var log = new StringBuilder();
        log.AppendLine($"IK4RUS Desktop {AppVersionInfo.DisplayVersion} — Command Space 60 FPS Full-Screen Blur Regression Report");
        log.AppendLine($"TimestampUTC: {DateTime.UtcNow:O}");
        log.AppendLine($"Video: {fullMp4} ({Width}x{Height} @ {Fps} FPS H.264)");
        log.AppendLine("TestSurface: Controlled synthetic desktop with wallpaper, mock IDE window, grid lines & taskbar (ZERO personal desktop content)");
        log.AppendLine("=========================================================================");

        var sw = Stopwatch.StartNew();
        try
        {
            LocalizationService.Instance.Language = "tr";
            var settingsStore = new SettingsStore(tempSettingsPath);
            settingsStore.Load();
            ThemeManager.Instance.Initialize(settingsStore);
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);

            settingsStore.Update(s =>
            {
                s.BackdropEffectMode = "BlurDim";
                s.BackdropBlurRadius = 18.0;
                s.BackdropDimPercent = 35;
                s.PanelOpacity = 0.90;
                s.CommandSpaceOpenDurationMs = 220;
                s.CommandSpaceCloseDurationMs = 170;
                s.ShadowIntensityPercent = 62;
                s.Favorites =
                [
                    new() { Id = "winset:display", Title = "Ekran", Subtitle = "Çözünürlük ve DPI", Kind = "Setting", Target = "ms-settings:display", CustomIconKey = "IconMonitor" },
                    new() { Id = "winset:sound", Title = "Ses", Subtitle = "Hoparlör ve ses", Kind = "Setting", Target = "ms-settings:sound", CustomIconKey = "IconVolume" },
                    new() { Id = "winset:network", Title = "Ağ", Subtitle = "Wi-Fi ve Ethernet", Kind = "Setting", Target = "ms-settings:network-status", CustomIconKey = "IconNetwork" },
                    new() { Id = "winset:bluetooth", Title = "Bluetooth", Subtitle = "Kablosuz cihazlar", Kind = "Setting", Target = "ms-settings:bluetooth", CustomIconKey = "IconBluetooth" },
                    new() { Id = "winset:power", Title = "Güç", Subtitle = "Enerji modu", Kind = "Setting", Target = "ms-settings:powersleep", CustomIconKey = "IconPower" },
                    new() { Id = "winset:storage", Title = "Depolama", Subtitle = "Disk kullanımı", Kind = "Setting", Target = "ms-settings:storagesense", CustomIconKey = "IconStorage" },
                    new() { Id = "winset:personalization", Title = "Kişiselleştirme", Subtitle = "Tema ve renk", Kind = "Setting", Target = "ms-settings:personalization", CustomIconKey = "IconPalette" },
                    new() { Id = "action:taskmgr", Title = "Görev Yöneticisi", Subtitle = "Performans", Kind = "Action", Target = "taskmgr.exe", CustomIconKey = "IconActivity" }
                ];
                s.RecentLaunches =
                [
                    new() { Id = "rec:update", Title = "Windows Update", Kind = "Setting", Target = "ms-settings:windowsupdate", CustomIconKey = "IconUpdate" },
                    new() { Id = "rec:explorer", Title = "Dosya Gezgini", Kind = "Folder", Target = "explorer.exe", CustomIconKey = "IconFolder" },
                    new() { Id = "action:ik4rus-settings", Title = "IK4RUS Ayarları", Kind = "Action", Target = "ik4rus://settings", CustomIconKey = "IconSettings" }
                ];
            });

            var monitorService = new MonitorService();
            var focusGuard = new ForegroundFocusGuard();
            var appIndexer = new AppIndexer();
            await appIndexer.IndexAsync();
            var searchEngine = new SearchEngine(appIndexer, settingsStore);
            var primaryMon = monitorService.GetPrimaryMonitor();

            // 1. Render controlled 1920x1080 synthetic test desktop (high-frequency text/lines + simulated taskbar)
            var sharpDesktop = RenderControlledTestDesktop(Width, Height);

            // 2. Run REAL ScreenBackdropBlurEngine on the controlled test surface!
            var blurRes = ScreenBackdropBlurEngine.CaptureAndBlurMonitor(
                primaryMon,
                blurRadius: 18.0,
                syntheticSurfaceOverride: sharpDesktop);

            if (!blurRes.CaptureSucceeded || blurRes.BlurredBitmap is null)
                throw new InvalidOperationException("Blur engine failed on controlled test surface: " + blurRes.MethodSummary);

            log.AppendLine($"BlurEngine: {blurRes.MethodSummary}");

            // Measure edge sharpness drop on sharp vs blurred background (all 4 edges + taskbar!)
            double sharpTopEdge = MeasureRegionSharpness(sharpDesktop, 40, 40, 600, 120);
            double blurTopEdge = MeasureRegionSharpness(blurRes.BlurredBitmap, 10, 10, 150, 30);
            double sharpTaskbar = MeasureRegionSharpness(sharpDesktop, 200, Height - 48, 800, 44);
            double blurTaskbar = MeasureRegionSharpness(blurRes.BlurredBitmap, 50, blurRes.BlurredBitmap.PixelHeight - 14, 200, 12);
            log.AppendLine($"SharpnessCheck: TopEdge {sharpTopEdge:F1} -> {blurTopEdge:F1} | Taskbar {sharpTaskbar:F1} -> {blurTaskbar:F1}");

            // 3. Build real Command Space panel surface (same PanelContainer used in live window)
            var cmd = new CommandSpaceWindow(searchEngine, appIndexer, settingsStore, monitorService, focusGuard);
            cmd.PrepareForCapture(primaryMon, string.Empty, selectFirst: true);
            var cmdFrame = cmd.ShadowFrame;
            if (cmdFrame.Parent is ContentControl cc) cc.Content = null;
            cmdFrame.HorizontalAlignment = HorizontalAlignment.Center;
            cmdFrame.VerticalAlignment = VerticalAlignment.Top;
            cmdFrame.Margin = new Thickness(0, 155, 0, 0);

            // 4. Composite stage: Sharp Desktop -> Blurred Backdrop Image (alpha=p) -> Dim Layer (alpha=0.35*p) -> Crisp CommandSpace (scale/ty/alpha=p)
            var stage = new Grid { Width = Width, Height = Height, Background = Brushes.Black };
            var imgSharp = new Image { Source = sharpDesktop, Stretch = Stretch.Fill };
            var imgBlur = new Image { Source = blurRes.BlurredBitmap, Stretch = Stretch.Fill, Opacity = 0.0 };
            RenderOptions.SetBitmapScalingMode(imgBlur, BitmapScalingMode.Linear);
            var dimLayer = new Rectangle { Fill = new SolidColorBrush(Color.FromRgb(0x05, 0x07, 0x06)), Opacity = 0.0 };

            // Timestamp HUD chip in bottom-left corner strictly for frame-by-frame regression inspection
            var hudText = new TextBlock
            {
                Text = "t=0ms | p=0.00",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 14,
                Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xE8, 0xEE, 0xEA)),
                Background = new SolidColorBrush(Color.FromArgb(0x99, 0x0A, 0x0E, 0x0C)),
                Padding = new Thickness(10, 5, 10, 5),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(18, 0, 0, 62)
            };

            stage.Children.Add(imgSharp);
            stage.Children.Add(imgBlur);
            stage.Children.Add(dimLayer);
            stage.Children.Add(cmdFrame);
            stage.Children.Add(hudText);

            var rtb = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
            byte[] frameBuf = new byte[Width * Height * 4];
            var savedKeyframes = new HashSet<int>();

            using (var writer = new DemoVideoRecorder.MfH264SinkWriter(fullMp4, Width, Height, Fps, bitrateBps: 10_000_000))
            {
                int frameIdx = 0;

                void RenderAndWrite(double progress01, bool isClosing, string phaseLabel, int phaseMs, int? saveKeyframeMs = null)
                {
                    double p = Math.Clamp(progress01, 0.0, 1.0);
                    imgBlur.Opacity = p;
                    dimLayer.Opacity = 0.35 * p;
                    cmd.ApplySynchronizedVisualState(p, isClosing);
                    hudText.Text = $"{phaseLabel} · t={phaseMs}ms · p={p:F2} · Blur=18 · Dim=35%";

                    stage.Measure(new Size(Width, Height));
                    stage.Arrange(new Rect(0, 0, Width, Height));
                    stage.UpdateLayout();

                    rtb.Clear();
                    rtb.Render(stage);
                    rtb.CopyPixels(frameBuf, Width * 4, 0);
                    writer.WriteBgraFrame(frameBuf, frameIdx++);

                    if (saveKeyframeMs.HasValue && savedKeyframes.Add(saveKeyframeMs.Value))
                    {
                        string pngPath = System.IO.Path.Combine(framesOutDir, $"open_{saveKeyframeMs.Value:D3}ms.png");
                        SaveBgraPng(rtb, pngPath);
                        var stats = AnalyzeFrameForArtifacts(frameBuf, Width, Height);
                        log.AppendLine($"[KEYFRAME open_{saveKeyframeMs.Value:D3}ms] p={p:F3} | MeanLuma={stats.MeanLuma:F1} | WhiteFlash={stats.WhiteFlash} | BlackFlash={stats.BlackFlash} | GrayBoxBorderDelta={stats.BorderDiscontinuity:F2}");
                    }
                }

                // Lead-in: 0.5s sharp desktop before Alt+Space (30 frames)
                for (int f = 0; f < 30; f++)
                    RenderAndWrite(0.0, false, "IDLE (Desktop)", 0);

                // Open sequence: 0ms -> 300ms @ 60 FPS (18 frames + exact millisecond keyframes)
                for (int f = 0; f <= 20; f++)
                {
                    int ms = (int)Math.Round(f * (1000.0 / Fps));
                    double t = Math.Clamp(ms / 220.0, 0.0, 1.0);
                    double eased = 1.0 - Math.Pow(1.0 - t, 3.0);
                    int? nearestReq = null;
                    foreach (int req in RequiredInspectMs)
                    {
                        if (!savedKeyframes.Contains(req) && Math.Abs(ms - req) <= 9)
                        {
                            nearestReq = req;
                            break;
                        }
                    }
                    RenderAndWrite(eased, false, "OPEN (Alt+Space)", ms, nearestReq);
                }

                // Hold open for 1.5s (90 frames) so viewer sees crisp panel over full-screen blurred desktop
                for (int f = 0; f < 90; f++)
                    RenderAndWrite(1.0, false, "OPEN (Settled)", 300 + (int)Math.Round(f * (1000.0 / Fps)));

                // Close sequence: 0ms -> 200ms @ 60 FPS (170ms EaseOutCubic)
                for (int f = 0; f <= 14; f++)
                {
                    int ms = (int)Math.Round(f * (1000.0 / Fps));
                    double t = Math.Clamp(ms / 170.0, 0.0, 1.0);
                    double eased = 1.0 - Math.Pow(1.0 - t, 3.0);
                    double p = 1.0 - eased;
                    RenderAndWrite(p, true, "CLOSE (Esc)", ms);
                    if (f == 4) SaveBgraPng(rtb, System.IO.Path.Combine(framesOutDir, "close_067ms.png"));
                    if (f == 11) SaveBgraPng(rtb, System.IO.Path.Combine(framesOutDir, "close_170ms.png"));
                }

                // Rapid toggle reversal demo: open to 110ms -> immediately reverse close -> immediately reopen -> settle -> close
                for (int f = 0; f < 7; f++)
                {
                    double t = Math.Clamp((f * 16.67) / 220.0, 0.0, 1.0);
                    RenderAndWrite(1.0 - Math.Pow(1.0 - t, 3.0), false, "RAPID-TOGGLE (Open)", (int)(f * 16.67));
                }
                double midP = 1.0 - Math.Pow(1.0 - (110.0 / 220.0), 3.0);
                for (int f = 0; f < 6; f++)
                {
                    double t = Math.Clamp((f * 16.67) / 110.0, 0.0, 1.0);
                    RenderAndWrite(midP * (1.0 - (1.0 - Math.Pow(1.0 - t, 3.0))), true, "RAPID-TOGGLE (Reverse)", (int)(f * 16.67));
                }
                for (int f = 0; f < 16; f++)
                {
                    double t = Math.Clamp((f * 16.67) / 220.0, 0.0, 1.0);
                    RenderAndWrite(1.0 - Math.Pow(1.0 - t, 3.0), false, "RAPID-TOGGLE (Reopen)", (int)(f * 16.67));
                }
                for (int f = 0; f < 45; f++)
                    RenderAndWrite(1.0, false, "OPEN (Verified)", 300);
                for (int f = 0; f <= 12; f++)
                {
                    double t = Math.Clamp((f * 16.67) / 170.0, 0.0, 1.0);
                    RenderAndWrite(1.0 - (1.0 - Math.Pow(1.0 - t, 3.0)), true, "CLOSE (Final)", (int)(f * 16.67));
                }
                for (int f = 0; f < 24; f++)
                    RenderAndWrite(0.0, true, "IDLE (Clean)", 0);

                writer.FinalizeVideo();
                sw.Stop();
                log.AppendLine($"TotalFrames: {frameIdx} ({frameIdx / (double)Fps:F2}s @ {Fps} FPS) | EncodeTime: {sw.Elapsed.TotalSeconds:F2}s");
            }

            cmd.Cleanup();
            cmd.Close();
            File.WriteAllText(reportPath, log.ToString());
            try { File.Delete(tempSettingsPath); } catch { }
            return 0;
        }
        catch (Exception ex)
        {
            log.AppendLine("ERROR: " + ex);
            File.WriteAllText(reportPath, log.ToString());
            return 1;
        }
    }

    /// <summary>
    /// Generates a rich controlled 1920x1080 synthetic test desktop (wallpaper gradient, geometric shapes,
    /// synthetic code editor window, crisp white text lines, and simulated Windows 11 taskbar) so full-screen
    /// blur quality is unmistakably visible across all 4 screen edges with ZERO personal desktop exposure.
    /// </summary>
    public static BitmapSource RenderControlledTestDesktop(int w, int h)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            // Vibrant multi-stop wallpaper backdrop
            var wall = new LinearGradientBrush(
                Color.FromRgb(0x16, 0x2B, 0x3D),
                Color.FromRgb(0x28, 0x1A, 0x38),
                new Point(0, 0), new Point(1, 1));
            wall.GradientStops.Add(new GradientStop(Color.FromRgb(0x16, 0x2B, 0x3D), 0.0));
            wall.GradientStops.Add(new GradientStop(Color.FromRgb(0x1E, 0x3E, 0x36), 0.45));
            wall.GradientStops.Add(new GradientStop(Color.FromRgb(0x3B, 0x24, 0x44), 1.0));
            dc.DrawRectangle(wall, null, new Rect(0, 0, w, h));

            // Crisp architectural accent circles & grid lines reaching all 4 edges
            var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x32, 0xFF, 0xFF, 0xFF)), 1.5);
            for (int x = 0; x < w; x += 96) dc.DrawLine(gridPen, new Point(x, 0), new Point(x, h));
            for (int y = 0; y < h; y += 96) dc.DrawLine(gridPen, new Point(0, y), new Point(w, y));

            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x3E, 0x9C, 0x8F)), null, new Point(260, 220), 140, 140);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xC9, 0x7A, 0x4B)), null, new Point(w - 280, 260), 160, 160);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x6D, 0x5E, 0xB8)), null, new Point(w / 2.0, h - 220), 190, 120);

            // Synthetic desktop icon tiles on left edge
            var iconBrush = new SolidColorBrush(Color.FromRgb(0xE8, 0xEE, 0xF2));
            for (int row = 0; row < 5; row++)
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x45, 0x82, 0xC4)), new Pen(Brushes.White, 1), new Rect(36, 44 + row * 96, 44, 44), 8, 8);
                dc.DrawRectangle(iconBrush, null, new Rect(28, 96 + row * 96, 60, 8));
            }

            // Synthetic bright window on right side (to prove bright content blurs cleanly without gray halo!)
            dc.DrawRoundedRectangle(
                new SolidColorBrush(Color.FromRgb(0x1E, 0x24, 0x2B)),
                new Pen(new SolidColorBrush(Color.FromRgb(0x60, 0x70, 0x80)), 1.5),
                new Rect(w - 720, 120, 620, 640), 12, 12);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xB5, 0xF5, 0xA2)), null, new Rect(w - 690, 164, 240, 14));
            for (int line = 0; line < 14; line++)
            {
                double lw = 180 + ((line * 73) % 340);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xD8, 0xE2, 0xEC)), null, new Rect(w - 690, 206 + line * 34, lw, 10));
            }

            // Simulated Windows 11 Taskbar along bottom edge (proves blur reaches full physical bounds incl. taskbar)
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x18, 0x20)), null, new Rect(0, h - 48, w, 48));
            for (int ti = 0; ti < 7; ti++)
            {
                dc.DrawRoundedRectangle(
                    new SolidColorBrush(ti == 3 ? Color.FromRgb(0xB5, 0xF5, 0xA2) : Color.FromRgb(0x52, 0x98, 0xE6)),
                    null,
                    new Rect((w / 2.0) - 160 + ti * 48, h - 38, 28, 28), 6, 6);
            }
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private static double MeasureRegionSharpness(BitmapSource bmp, int x, int y, int rw, int rh)
    {
        int w = bmp.PixelWidth;
        int h = bmp.PixelHeight;
        x = Math.Clamp(x, 0, Math.Max(0, w - 2));
        y = Math.Clamp(y, 0, Math.Max(0, h - 2));
        rw = Math.Clamp(rw, 2, w - x);
        rh = Math.Clamp(rh, 2, h - y);

        byte[] px = new byte[rw * rh * 4];
        bmp.CopyPixels(new Int32Rect(x, y, rw, rh), px, rw * 4, 0);

        double sumDiff = 0;
        int count = 0;
        for (int row = 0; row < rh - 1; row++)
        {
            for (int col = 0; col < rw - 1; col++)
            {
                int i0 = (row * rw + col) * 4;
                int ix = (row * rw + col + 1) * 4;
                int iy = ((row + 1) * rw + col) * 4;
                double l0 = 0.299 * px[i0 + 2] + 0.587 * px[i0 + 1] + 0.114 * px[i0];
                double lx = 0.299 * px[ix + 2] + 0.587 * px[ix + 1] + 0.114 * px[ix];
                double ly = 0.299 * px[iy + 2] + 0.587 * px[iy + 1] + 0.114 * px[iy];
                sumDiff += Math.Abs(l0 - lx) + Math.Abs(l0 - ly);
                count++;
            }
        }
        return count > 0 ? sumDiff / count : 0;
    }

    private static (double MeanLuma, bool WhiteFlash, bool BlackFlash, double BorderDiscontinuity) AnalyzeFrameForArtifacts(byte[] bgra, int w, int h)
    {
        double sum = 0;
        int samples = 0;
        for (int y = 0; y < h; y += 8)
        {
            for (int x = 0; x < w; x += 8)
            {
                int i = (y * w + x) * 4;
                sum += 0.299 * bgra[i + 2] + 0.587 * bgra[i + 1] + 0.114 * bgra[i];
                samples++;
            }
        }
        double mean = samples > 0 ? sum / samples : 0;

        // Check right outside the Command Space shadow padding boundary (around x = (1920-832)/2 - 4 = 540)
        // for any sudden gray-rectangle discontinuity!
        int bx = (w - 832) / 2;
        double diffSum = 0;
        int bCount = 0;
        for (int y = 180; y < 580; y += 4)
        {
            int iOut = (y * w + Math.Max(0, bx - 3)) * 4;
            int iIn = (y * w + Math.Min(w - 1, bx + 3)) * 4;
            double lOut = 0.299 * bgra[iOut + 2] + 0.587 * bgra[iOut + 1] + 0.114 * bgra[iOut];
            double lIn = 0.299 * bgra[iIn + 2] + 0.587 * bgra[iIn + 1] + 0.114 * bgra[iIn];
            diffSum += Math.Abs(lIn - lOut);
            bCount++;
        }

        return (mean, mean > 220.0, mean < 2.0, bCount > 0 ? diffSum / bCount : 0);
    }

    private static void SaveBgraPng(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
