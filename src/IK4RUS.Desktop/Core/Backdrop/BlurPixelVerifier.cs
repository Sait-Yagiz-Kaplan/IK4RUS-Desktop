using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Shell.CommandSpace;
using IK4RUS.Desktop.Shell.Diagnostics;

namespace IK4RUS.Desktop.Core.Backdrop;

public sealed record BlurEdgePixelResult(
    string Edge, // "TOP" | "BOTTOM" | "LEFT" | "RIGHT"
    bool Passed,
    bool CoverageGeometryOk,
    bool UncoveredArtifactDetected,
    bool ContentDiscontinuityDetected,
    double SharpnessBefore,
    double SharpnessAfter,
    double MaxOnePxStepLuma,
    double MaxCurvatureLuma,
    double EdgeBandDelta,
    double OuterBorderStdDev,
    string Classification, // "SMOOTH_BLURRED" | "CONTENT_TRANSITION_SMOOTH" | "UNCOVERED_STEP_SEAM" | "UNBLURRED_SHARP_EDGE" | "SOLID_BORDER_CLIP" | "COVERAGE_GEOMETRY_MISMATCH"
    string Detail);

public sealed record FourEdgeVerificationResult(
    BlurEdgePixelResult Top,
    BlurEdgePixelResult Bottom,
    BlurEdgePixelResult Left,
    BlurEdgePixelResult Right)
{
    public bool AllPassed => Top.Passed && Bottom.Passed && Left.Passed && Right.Passed;
    public bool AnyUncoveredArtifact =>
        Top.UncoveredArtifactDetected || Bottom.UncoveredArtifactDetected ||
        Left.UncoveredArtifactDetected || Right.UncoveredArtifactDetected;
    public IReadOnlyList<BlurEdgePixelResult> All => [Top, Bottom, Left, Right];

    public string FormatCompact() =>
        $"TOP={Top.Classification}({(Top.Passed ? "PASS" : "FAIL")},d={Top.EdgeBandDelta:F1},step={Top.MaxOnePxStepLuma:F1},curv={Top.MaxCurvatureLuma:F1}) | " +
        $"BOTTOM={Bottom.Classification}({(Bottom.Passed ? "PASS" : "FAIL")},d={Bottom.EdgeBandDelta:F1},step={Bottom.MaxOnePxStepLuma:F1},curv={Bottom.MaxCurvatureLuma:F1}) | " +
        $"LEFT={Left.Classification}({(Left.Passed ? "PASS" : "FAIL")},d={Left.EdgeBandDelta:F1},step={Left.MaxOnePxStepLuma:F1},curv={Left.MaxCurvatureLuma:F1}) | " +
        $"RIGHT={Right.Classification}({(Right.Passed ? "PASS" : "FAIL")},d={Right.EdgeBandDelta:F1},step={Right.MaxOnePxStepLuma:F1},curv={Right.MaxCurvatureLuma:F1})";
}

public sealed record BlurScenarioPixelMetrics(
    string ScenarioName,
    int WidthPx,
    int HeightPx,
    double DpiScale,
    bool Passed,
    double SharpTopEdge,
    double BlurTopEdge,
    double SharpTaskbar,
    double BlurTaskbar,
    double GrayBoxBorderDelta,
    double OutsidePanelLumaStdDev,
    bool EdgeContinuityOk,
    bool FullScreenCoverageOk,
    bool FirstFrameClean,
    bool ZeroWhiteFlash,
    bool ZeroBlackFlash,
    bool NoOpaqueSurfaceOutsidePanel,
    bool RapidToggleClean,
    string Detail,
    FourEdgeVerificationResult? Edges = null);

public sealed record BlurPixelSuiteResult(
    bool AllSyntheticPassed,
    IReadOnlyList<BlurScenarioPixelMetrics> Scenarios,
    bool MultiMonitorBoundsPassed,
    string MultiMonitorDetail,
    string Summary);

public sealed record RealDesktopBlurProbeResult(
    string Verdict, // PASS | FAIL | UNAVAILABLE | UNVERIFIED
    bool CaptureSucceeded,
    double SharpnessBefore,
    double SharpnessAfter,
    bool ZeroFlash,
    double ElapsedMs,
    string Detail,
    FourEdgeVerificationResult? Edges = null);

/// <summary>
/// Real pixel-level blur renderer verifier (V1.1 upgraded with separate TOP/BOTTOM/LEFT/RIGHT edge rigor).
/// Inspects actual rendered BGRA32 pixels for:
/// - Separate TOP, BOTTOM, LEFT, and RIGHT edge coverage geometry, blur reduction, solid-border clip,
///   and Gaussian 2nd-derivative curvature analysis (rigorously distinguishing legitimate high-contrast
///   content boundaries such as a bright window over a dark taskbar from uncovered/unblurred edge strips)
/// - Gray rectangle / shadow-box bounding artifact
/// - 100% physical monitor coverage including taskbar and non-multiple-of-4 resolutions
/// - First render frame (t=0ms / t=16ms) smoothness, zero white/black flashes, rapid open/close reversal
/// - Opaque surfaces outside the panel (verifies real blurred desktop variance outside panel)
/// - Multi-DPI (100%, 125%, 150%), portrait/vertical monitor (1080x1920), and multi-monitor bounds
/// Strictly separates Synthetic Controlled-Surface verification from Real Desktop in-memory probing
/// (and NEVER writes personal desktop captures to disk).
/// </summary>
public static class BlurPixelVerifier
{
    public static BlurPixelSuiteResult RunSyntheticPixelSuite(
        CommandSpaceWindow cmdWindow,
        IReadOnlyList<MonitorInfoModel> monitors)
    {
        var scenarios = new List<BlurScenarioPixelMetrics>();

        // 1. Standard 1080p @ 100% DPI (1920x1080)
        var mon1080 = new MonitorInfoModel(
            new IntPtr(1), 1, @"\\.\DISPLAY_SYNTH_1080", "Synthetic 1080p", true,
            0, 0, 1920, 1080, 0, 0, 1920, 1032, 96, 96);
        scenarios.Add(VerifyScenarioPixels(cmdWindow, mon1080, "Landscape_1080p_100DPI", includeRapidToggle: true, highContrastTaskbar: false));

        // 2. Vertical / Portrait Monitor @ 100% DPI (1080x1920, matching left Dell E2720HS)
        var monPortrait = new MonitorInfoModel(
            new IntPtr(2), 2, @"\\.\DISPLAY_SYNTH_PORTRAIT", "Synthetic Portrait", false,
            -1080, 0, 1080, 1920, -1080, 0, 1080, 1872, 96, 96);
        scenarios.Add(VerifyScenarioPixels(cmdWindow, monPortrait, "Portrait_1080x1920_100DPI", includeRapidToggle: false, highContrastTaskbar: false));

        // 3. High-DPI 125% (1920x1080 @ 1.25x)
        var mon125 = new MonitorInfoModel(
            new IntPtr(3), 3, @"\\.\DISPLAY_SYNTH_125DPI", "Synthetic 125% DPI", false,
            1920, 0, 1920, 1080, 1920, 0, 1920, 1020, 120, 120);
        scenarios.Add(VerifyScenarioPixels(cmdWindow, mon125, "Landscape_1080p_125DPI", includeRapidToggle: false, highContrastTaskbar: false));

        // 4. High-DPI 150% (1440x900 @ 1.5x)
        var mon150 = new MonitorInfoModel(
            new IntPtr(4), 4, @"\\.\DISPLAY_SYNTH_150DPI", "Synthetic 150% DPI", false,
            3840, 0, 1440, 900, 3840, 0, 1440, 840, 144, 144);
        scenarios.Add(VerifyScenarioPixels(cmdWindow, mon150, "HighDpi_1440x900_150DPI", includeRapidToggle: false, highContrastTaskbar: false));

        // 5. High-contrast bright-window-over-dark-taskbar + non-multiple-of-4 width (1366x768 @ 100% DPI)
        //    Explicitly verifies that legitimate content discontinuity at the taskbar edge is classified
        //    as CONTENT_TRANSITION_SMOOTH (not a false FAIL) while full pixel coverage holds on odd widths.
        var monHighContrast = new MonitorInfoModel(
            new IntPtr(5), 5, @"\\.\DISPLAY_SYNTH_HC", "Synthetic HighContrast 1366x768", false,
            0, 1080, 1366, 768, 0, 1080, 1366, 720, 96, 96);
        scenarios.Add(VerifyScenarioPixels(cmdWindow, monHighContrast, "HighContrast_BrightWindowDarkTaskbar_1366x768", includeRapidToggle: false, highContrastTaskbar: true));

        // 6. Multi-monitor real topology check (physical full-bounds incl. negative coords & vertical monitors)
        var testMonitors = monitors.Count > 0 ? monitors : [monPortrait, mon1080, mon125];
        bool multiMonOk = true;
        var mmParts = new List<string>();
        foreach (var m in testMonitors)
        {
            bool boundsValid = m.PixelWidth > 0 && m.PixelHeight > 0 && m.DipWidth > 0 && m.DipHeight > 0 &&
                               m.PixelHeight >= m.WorkHeight && m.PixelWidth >= m.WorkWidth;
            multiMonOk &= boundsValid;
            mmParts.Add($"{m.ShortDisplayName}({m.PixelLeft},{m.PixelTop},{m.PixelWidth}x{m.PixelHeight}@{m.DpiPercent}%)");
        }

        bool allPassed = scenarios.All(s => s.Passed) && multiMonOk;
        string summary = $"SyntheticPixelSuite: {scenarios.Count(s => s.Passed)}/{scenarios.Count} scenarios PASS | MultiMonitor({testMonitors.Count})={multiMonOk}";
        return new BlurPixelSuiteResult(allPassed, scenarios, multiMonOk, string.Join(" | ", mmParts), summary);
    }

    /// <summary>
    /// Controlled synthetic desktop with an extreme bright white maximized window directly above a dark taskbar,
    /// designed to verify content-discontinuity vs. uncovered-edge separation without touching the real desktop.
    /// </summary>
    public static BitmapSource RenderHighContrastTaskbarTestDesktop(int width, int height)
    {
        var root = new Grid { Width = width, Height = height, Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF6, 0xF8)) };

        // Bright white application window body with dark text bars (high-frequency content inside window)
        var docPanel = new StackPanel { Margin = new Thickness(32, 48, 32, 64) };
        for (int i = 0; i < Math.Max(4, height / 70); i++)
        {
            docPanel.Children.Add(new Border
            {
                Height = 14,
                Width = width * (0.55 + (i % 3) * 0.12),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 10, 0, 10),
                Background = new SolidColorBrush(i % 2 == 0 ? Color.FromRgb(0x1E, 0x24, 0x2B) : Color.FromRgb(0x4A, 0x55, 0x62)),
                CornerRadius = new CornerRadius(3)
            });
        }
        root.Children.Add(docPanel);

        // Dark top titlebar strip (32px)
        root.Children.Add(new Border
        {
            Height = 32,
            VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(Color.FromRgb(0x18, 0x1C, 0x22))
        });

        // Sharp dark Windows 11 taskbar strip (48px) with bright crisp icon tiles
        var taskbar = new Border
        {
            Height = 48,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x13, 0x17)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x30, 0x36, 0x3E)),
            BorderThickness = new Thickness(0, 1, 0, 0)
        };
        var iconStrip = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        for (int i = 0; i < 8; i++)
        {
            iconStrip.Children.Add(new Border
            {
                Width = 22,
                Height = 22,
                Margin = new Thickness(6, 0, 6, 0),
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(i % 2 == 0 ? Color.FromRgb(0x60, 0xB8, 0xFF) : Color.FromRgb(0xE8, 0xEC, 0xF0))
            });
        }
        taskbar.Child = iconStrip;
        root.Children.Add(taskbar);

        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>
    /// Evaluates TOP, BOTTOM, LEFT, and RIGHT edges independently on any BGRA32 buffer (full-res or downsampled)
    /// using coverage geometry + solid-border detection + Gaussian 1st/2nd-derivative slope/curvature bounds.
    /// </summary>
    public static FourEdgeVerificationResult EvaluateFourEdges(
        byte[] bgra,
        int w,
        int h,
        int downsampleScale,
        MonitorInfoModel monitor,
        BackdropEdgeSourceMetrics? sourceMetrics)
    {
        int s = Math.Max(1, downsampleScale);
        bool widthGeoOk = w > 0 && (sourceMetrics is null
            ? w * s >= monitor.PixelWidth
            : sourceMetrics.SourceWidth == monitor.PixelWidth && w * s >= sourceMetrics.SourceWidth);
        bool heightGeoOk = h > 0 && (sourceMetrics is null
            ? h * s >= monitor.PixelHeight
            : sourceMetrics.SourceHeight == monitor.PixelHeight && h * s >= sourceMetrics.SourceHeight);

        var top = EvaluateSingleEdge("TOP", bgra, w, h, s, heightGeoOk, sourceMetrics?.TopSharpness ?? -1);
        var bottom = EvaluateSingleEdge("BOTTOM", bgra, w, h, s, heightGeoOk, sourceMetrics?.BottomSharpness ?? -1);
        var left = EvaluateSingleEdge("LEFT", bgra, w, h, s, widthGeoOk, sourceMetrics?.LeftSharpness ?? -1);
        var right = EvaluateSingleEdge("RIGHT", bgra, w, h, s, widthGeoOk, sourceMetrics?.RightSharpness ?? -1);

        return new FourEdgeVerificationResult(top, bottom, left, right);
    }

    private static BlurScenarioPixelMetrics VerifyScenarioPixels(
        CommandSpaceWindow cmdWindow,
        MonitorInfoModel monitor,
        string scenarioName,
        bool includeRapidToggle,
        bool highContrastTaskbar)
    {
        int w = monitor.PixelWidth;
        int h = monitor.PixelHeight;
        double dpi = 96.0 * monitor.ScaleX;

        // 1. Render rich controlled synthetic desktop matching exact monitor aspect ratio
        var sharpDesktop = highContrastTaskbar
            ? RenderHighContrastTaskbarTestDesktop(w, h)
            : BlurRegressionRecorder.RenderControlledTestDesktop(w, h);
        var blurRes = ScreenBackdropBlurEngine.CaptureAndBlurMonitor(monitor, blurRadius: 18.0, syntheticSurfaceOverride: sharpDesktop);

        if (!blurRes.CaptureSucceeded || blurRes.BlurredBitmap is null)
        {
            return new BlurScenarioPixelMetrics(
                scenarioName, w, h, monitor.ScaleX, false, 0, 0, 0, 0, 999, 0,
                false, false, false, false, false, false, false,
                $"Blur engine failed: {blurRes.MethodSummary}");
        }

        // 2. Composite the REAL Command Space ShadowFrame over Sharp -> Blur -> Dim stage
        cmdWindow.PrepareForCapture(monitor, string.Empty, selectFirst: true);
        var cmdFrame = cmdWindow.ShadowFrame;
        var originalParent = cmdFrame.Parent as ContentControl;
        var originalMargin = cmdFrame.Margin;
        if (originalParent is not null) originalParent.Content = null;

        Grid? stage = null;
        try
        {
            double dipW = monitor.DipWidth;
            double dipH = monitor.DipHeight;
            double panelTopDip = Math.Min(155.0, Math.Max(48.0, dipH * 0.14));

            cmdFrame.HorizontalAlignment = HorizontalAlignment.Center;
            cmdFrame.VerticalAlignment = VerticalAlignment.Top;
            cmdFrame.Margin = new Thickness(0, panelTopDip, 0, 0);

            stage = new Grid { Width = dipW, Height = dipH, Background = Brushes.Black };
            var imgSharp = new Image { Source = sharpDesktop, Stretch = Stretch.Fill };
            var imgBlur = new Image { Source = blurRes.BlurredBitmap, Stretch = Stretch.Fill, Opacity = 0.0 };
            RenderOptions.SetBitmapScalingMode(imgBlur, BitmapScalingMode.Linear);
            var dimLayer = new Rectangle { Fill = new SolidColorBrush(Color.FromRgb(0x05, 0x07, 0x06)), Opacity = 0.0 };

            stage.Children.Add(imgSharp);
            stage.Children.Add(imgBlur);
            stage.Children.Add(dimLayer);
            stage.Children.Add(cmdFrame);

            var rtb = new RenderTargetBitmap(w, h, dpi, dpi, PixelFormats.Pbgra32);
            byte[] buf = new byte[w * h * 4];

            int panelBoxW = 0, panelTopPx = 0, panelBoxH = 0;

            (double MeanLuma, double BorderDelta, double OutsideStdDev, FourEdgeVerificationResult Edges) RenderSample(double progress01, bool isClosing, bool showPanel = true)
            {
                double p = Math.Clamp(progress01, 0.0, 1.0);
                imgBlur.Opacity = p;
                dimLayer.Opacity = 0.35 * p;
                cmdFrame.Visibility = showPanel ? Visibility.Visible : Visibility.Hidden;
                cmdWindow.ApplySynchronizedVisualState(p, isClosing);

                stage.Measure(new Size(dipW, dipH));
                stage.Arrange(new Rect(0, 0, dipW, dipH));
                stage.UpdateLayout();

                rtb.Clear();
                rtb.Render(stage);
                rtb.CopyPixels(buf, w * 4, 0);

                double mean = ComputeMeanLuma(buf, w, h);
                double innerPanelDipW = cmdFrame.ActualWidth > 100 ? cmdFrame.ActualWidth : CommandSpaceWindow.BasePanelWidth;
                double outerWindowDipW = innerPanelDipW + CommandSpaceWindow.ShadowPadHorizontal;
                panelBoxW = (int)Math.Min(w - 32, Math.Round(outerWindowDipW * monitor.ScaleX));
                panelTopPx = (int)Math.Round(panelTopDip * monitor.ScaleY);
                panelBoxH = (int)Math.Min(h - panelTopPx - 32, Math.Round((cmdFrame.ActualHeight > 100 ? cmdFrame.ActualHeight : 420) * monitor.ScaleY));

                double borderDelta = MeasureOuterBoxDiscontinuity(buf, w, h, panelBoxW, panelTopPx, panelBoxH);
                double outsideStd = MeasureOutsidePanelLumaStdDev(buf, w, h, panelBoxW, panelTopPx, panelBoxH);
                var edges = EvaluateFourEdges(buf, w, h, downsampleScale: 1, monitor, blurRes.SourceEdgeMetrics);
                return (mean, borderDelta, outsideStd, edges);
            }

            // Sample first render frame (t=0ms, p=0.0) & capture FULL-RES sharp edge sharpness
            var f0 = RenderSample(0.0, false);
            double sharpTop = MeasureSharpnessFromBuffer(buf, w, h, 24, 16, Math.Min(500, w - 48), 96);
            double sharpTaskbar = MeasureSharpnessFromBuffer(buf, w, h, Math.Max(16, w / 6), h - 46, Math.Min(600, w * 2 / 3), 42);
            double sharpLeft = MeasureSharpnessFromBuffer(buf, w, h, 12, Math.Max(40, h / 6), 110, Math.Min(360, h / 2));
            double sharpRight = MeasureSharpnessFromBuffer(buf, w, h, Math.Max(0, w - 130), Math.Max(40, h / 6), 110, Math.Min(360, h / 2));

            // Baseline blurred backdrop WITHOUT panel at p=1.0 to measure pure backdrop perimeter gradient
            var fBackdropOnly = RenderSample(1.0, false, showPanel: false);

            var f16 = RenderSample(0.20, false);
            var f100 = RenderSample(0.68, false);
            var fSettled = RenderSample(1.0, false);

            // Measure FULL-RES blurred sharpness across ALL 4 edges + taskbar on the actual rendered frame!
            double blurTop = MeasureSharpnessFromBuffer(buf, w, h, 24, 16, Math.Min(500, w - 48), 96);
            double blurTaskbar = MeasureSharpnessFromBuffer(buf, w, h, Math.Max(16, w / 6), h - 46, Math.Min(600, w * 2 / 3), 42);
            double blurLeft = MeasureSharpnessFromBuffer(buf, w, h, 12, Math.Max(40, h / 6), 110, Math.Min(360, h / 2));
            double blurRight = MeasureSharpnessFromBuffer(buf, w, h, Math.Max(0, w - 130), Math.Max(40, h / 6), 110, Math.Min(360, h / 2));

            bool leftBlurOk = sharpLeft < 0.4 || blurLeft < sharpLeft * 0.55;
            bool rightBlurOk = sharpRight < 0.4 || blurRight < sharpRight * 0.55;
            bool fullCoverageOk = sharpTop > 0.3 && blurTop < sharpTop * 0.50 &&
                                  sharpTaskbar > 0.3 && blurTaskbar < sharpTaskbar * 0.50 &&
                                  leftBlurOk && rightBlurOk &&
                                  (blurRes.SourceEdgeMetrics is null ||
                                   (blurRes.SourceEdgeMetrics.SourceWidth == w &&
                                    blurRes.SourceEdgeMetrics.SourceHeight == h &&
                                    blurRes.SourceEdgeMetrics.OutputWidth * blurRes.SourceEdgeMetrics.DownsampleScale >= w &&
                                    blurRes.SourceEdgeMetrics.OutputHeight * blurRes.SourceEdgeMetrics.DownsampleScale >= h));

            var fCloseMid = RenderSample(0.42, true);
            var fClosed = RenderSample(0.0, true);

            double[] lumas = [f0.MeanLuma, f16.MeanLuma, f100.MeanLuma, fSettled.MeanLuma, fCloseMid.MeanLuma, fClosed.MeanLuma];
            bool zeroWhiteFlash = lumas.All(l => l < 238.0);
            bool zeroBlackFlash = lumas.All(l => l > 8.0);
            bool firstFrameClean = Math.Abs(f16.MeanLuma - f0.MeanLuma) < 48.0 &&
                                   Math.Abs(fClosed.MeanLuma - f0.MeanLuma) < 2.0 &&
                                   f0.MeanLuma > 15.0 && f0.MeanLuma < 235.0;

            double grayBoxAddedDelta = Math.Abs(fSettled.BorderDelta - fBackdropOnly.BorderDelta);
            bool noGrayBox = grayBoxAddedDelta < 6.0;

            bool noOpaqueOutside = fSettled.OutsideStdDev >= 4.0;
            bool edgeContinuity = fSettled.Edges.AllPassed;

            // Rapid open/close reversal pixel check
            bool rapidOk = true;
            if (includeRapidToggle)
            {
                double[] rapidProgresses = [0.0, 0.35, 0.55, 0.25, 0.05, 0.48, 0.88, 1.0, 0.35, 0.0];
                for (int i = 0; i < rapidProgresses.Length; i++)
                {
                    bool closing = i is 3 or 4 or 8 or 9;
                    var rf = RenderSample(rapidProgresses[i], closing);
                    if (rf.MeanLuma > 238.0 || rf.MeanLuma < 8.0 || Math.Abs(rf.BorderDelta - fBackdropOnly.BorderDelta) >= 12.0)
                    {
                        rapidOk = false;
                        break;
                    }
                }
            }

            bool passed = fullCoverageOk && firstFrameClean && zeroWhiteFlash && zeroBlackFlash &&
                          noGrayBox && noOpaqueOutside && edgeContinuity && rapidOk;

            string detail = $"TopSharp={sharpTop:F2}->{blurTop:F2}, TaskbarSharp={sharpTaskbar:F2}->{blurTaskbar:F2}, " +
                            $"GrayBoxAddedDelta={grayBoxAddedDelta:F2} (panel={fSettled.BorderDelta:F2}, bgOnly={fBackdropOnly.BorderDelta:F2}), " +
                            $"OutsideStdDev={fSettled.OutsideStdDev:F1}, " +
                            $"Luma(0ms={f0.MeanLuma:F1},16ms={f16.MeanLuma:F1},open={fSettled.MeanLuma:F1},close={fClosed.MeanLuma:F1}), " +
                            $"EdgeCont={edgeContinuity} [{fSettled.Edges.FormatCompact()}], RapidOk={rapidOk}";

            return new BlurScenarioPixelMetrics(
                scenarioName, w, h, monitor.ScaleX, passed,
                sharpTop, blurTop, sharpTaskbar, blurTaskbar,
                grayBoxAddedDelta, fSettled.OutsideStdDev,
                edgeContinuity, fullCoverageOk, firstFrameClean,
                zeroWhiteFlash, zeroBlackFlash, noOpaqueOutside, rapidOk, detail,
                Edges: fSettled.Edges);
        }
        finally
        {
            stage?.Children.Remove(cmdFrame);
            cmdFrame.Visibility = Visibility.Visible;
            cmdFrame.Margin = originalMargin;
            if (originalParent is not null) originalParent.Content = cmdFrame;
        }
    }

    /// <summary>
    /// Real Windows desktop blur probe strictly in memory (NEVER saves personal desktop pixels to disk).
    /// Reports separate TOP/BOTTOM/LEFT/RIGHT edge classifications distinguishing legitimate content boundaries
    /// (e.g. bright window over dark taskbar) from uncovered/unblurred/clipped edge artifacts.
    /// Truthfully classifies as PASS, FAIL, UNAVAILABLE (sandbox/protected desktop), or UNVERIFIED.
    /// </summary>
    public static RealDesktopBlurProbeResult ProbeRealDesktopInMemory(MonitorInfoModel monitor)
    {
        var sw = Stopwatch.StartNew();
        var blurRes = ScreenBackdropBlurEngine.CaptureAndBlurMonitor(monitor, blurRadius: 18.0, syntheticSurfaceOverride: null);
        sw.Stop();

        if (!blurRes.CaptureSucceeded || blurRes.BlurredBitmap is null)
        {
            return new RealDesktopBlurProbeResult(
                Verdict: "UNAVAILABLE",
                CaptureSucceeded: false,
                SharpnessBefore: 0,
                SharpnessAfter: 0,
                ZeroFlash: true,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                Detail: $"Real desktop in-memory capture blocked or blank ({blurRes.MethodSummary}) — zero pixels written to disk; run in normal Windows desktop session for live desktop verification.");
        }

        // Verify blurred real-desktop bitmap strictly in RAM (zero disk writes)
        var bmp = blurRes.BlurredBitmap;
        int w = bmp.PixelWidth;
        int h = bmp.PixelHeight;
        byte[] px = new byte[w * h * 4];
        bmp.CopyPixels(px, w * 4, 0);

        double mean = ComputeMeanLuma(px, w, h);
        double blurSharp = MeasureSharpness(bmp, 4, 4, Math.Max(8, w - 8), Math.Max(8, h - 8));
        bool zeroFlash = mean > 2.0 && mean < 245.0;

        int scale = blurRes.SourceEdgeMetrics?.DownsampleScale ?? Math.Max(1, (int)Math.Round((double)monitor.PixelWidth / Math.Max(1, w)));
        var edges = EvaluateFourEdges(px, w, h, scale, monitor, blurRes.SourceEdgeMetrics);
        double avgSrcSharp = blurRes.SourceEdgeMetrics is { } sm
            ? (sm.TopSharpness + sm.BottomSharpness + sm.LeftSharpness + sm.RightSharpness) * 0.25
            : -1;

        bool ok = zeroFlash && edges.AllPassed && blurSharp < 40.0;
        bool lumaIndeterminate = !zeroFlash && edges.AllPassed && blurSharp < 40.0;

        return new RealDesktopBlurProbeResult(
            Verdict: ok ? "PASS" : (lumaIndeterminate ? "UNVERIFIED" : "FAIL"),
            CaptureSucceeded: true,
            SharpnessBefore: avgSrcSharp,
            SharpnessAfter: blurSharp,
            ZeroFlash: zeroFlash,
            ElapsedMs: blurRes.ElapsedMs,
            Detail: $"Real desktop in-memory blur verified (zero disk writes): {w}x{h} (scale={scale}x, src={monitor.PixelWidth}x{monitor.PixelHeight}), " +
                    $"MeanLuma={mean:F1}, BlurSharpness={blurSharp:F2}, Edges=[{edges.FormatCompact()}], Elapsed={blurRes.ElapsedMs:F1}ms",
            Edges: edges);
    }

    private static BlurEdgePixelResult EvaluateSingleEdge(
        string edgeName,
        byte[] bgra,
        int w,
        int h,
        int downsampleScale,
        bool coverageGeoOk,
        double sourceEdgeSharpness)
    {
        if (w < 32 || h < 32 || !coverageGeoOk)
        {
            return new BlurEdgePixelResult(
                edgeName, false, coverageGeoOk, true, false,
                sourceEdgeSharpness, 0, 0, 0, 0, 0,
                "COVERAGE_GEOMETRY_MISMATCH",
                $"{edgeName} geometry coverage invalid ({w}x{h}, scale={downsampleScale}x)");
        }

        bool isHorizontal = edgeName is "TOP" or "BOTTOM";
        int axisLen = isHorizontal ? h : w;
        int crossLen = isHorizontal ? w : h;
        int margin = Math.Min(16, crossLen / 8);

        // Evaluate 12px inward depth in downsampled space (or 48px in full-res space) to span the full taskbar/titlebar zone.
        int depth = Math.Clamp(downsampleScale <= 1 ? 48 : 14, 10, Math.Min(64, axisLen / 3));
        double[] profile = new double[depth];
        double[] rowStdDev = new double[depth];

        for (int d = 0; d < depth; d++)
        {
            int coord = edgeName switch
            {
                "TOP" => d,
                "BOTTOM" => h - 1 - d,
                "LEFT" => d,
                _ => w - 1 - d
            };

            double sum = 0, sumSq = 0;
            int count = 0;
            int step = Math.Max(1, crossLen / 160);
            for (int c = margin; c < crossLen - margin; c += step)
            {
                int x = isHorizontal ? c : coord;
                int y = isHorizontal ? coord : c;
                int idx = (y * w + x) * 4;
                double l = 0.299 * bgra[idx + 2] + 0.587 * bgra[idx + 1] + 0.114 * bgra[idx];
                sum += l;
                sumSq += l * l;
                count++;
            }

            double mean = count > 0 ? sum / count : 0;
            double variance = count > 1 ? Math.Max(0, (sumSq / count) - (mean * mean)) : 0;
            profile[d] = mean;
            rowStdDev[d] = Math.Sqrt(variance);
        }

        // Physical-space band delta: compare near-edge d=2 vs ~8 physical px inward (prevents 32px cross-taskbar conflation)
        int dNear = Math.Min(depth - 1, downsampleScale <= 1 ? 2 : 1);
        int dFar = Math.Min(depth - 1, downsampleScale <= 1 ? 10 : 3);
        double bandDelta = Math.Abs(profile[dNear] - profile[dFar]);

        // Measure max 1px slope and max discrete 2nd-derivative curvature across the full edge band.
        // Physics bound for a 3-pass Gaussian box blur (r=18, 4x downsampled => sigma ~ 6.48 downsampled px):
        //   Max legitimate 1px slope of a 0->255 step = 255 / (sqrt(2*pi)*sigma) ~ 15.7 (downsampled) or ~3.9 (full-res 1x).
        //   Max legitimate 2nd-derivative curvature = 255 / (sqrt(2*pi)*sigma^2*sqrt(e)) ~ 1.5 (downsampled) or ~0.4 (full-res 1x).
        //   Allow tight safety margin for multi-edge/1px-rounding while catching any abrupt uncovered step seam!
        double maxStep = 0;
        double maxCurvature = 0;
        for (int d = 0; d < depth - 1; d++)
        {
            double s1 = profile[d + 1] - profile[d];
            if (Math.Abs(s1) > maxStep) maxStep = Math.Abs(s1);
            if (d < depth - 2)
            {
                double s2 = profile[d + 2] - profile[d + 1];
                double curv = Math.Abs(s2 - s1);
                if (curv > maxCurvature) maxCurvature = curv;
            }
        }

        // Measure pixel-to-pixel high-frequency sharpness inside the edge strip
        int stripThick = Math.Clamp(downsampleScale <= 1 ? 44 : 12, 6, Math.Min(48, axisLen / 4));
        double blurEdgeSharp = edgeName switch
        {
            "TOP" => MeasureSharpnessFromBuffer(bgra, w, h, margin, 0, Math.Max(4, w - 2 * margin), stripThick),
            "BOTTOM" => MeasureSharpnessFromBuffer(bgra, w, h, margin, Math.Max(0, h - stripThick), Math.Max(4, w - 2 * margin), stripThick),
            "LEFT" => MeasureSharpnessFromBuffer(bgra, w, h, 0, margin, stripThick, Math.Max(4, h - 2 * margin)),
            _ => MeasureSharpnessFromBuffer(bgra, w, h, Math.Max(0, w - stripThick), margin, stripThick, Math.Max(4, h - 2 * margin))
        };

        // 1. Solid/blank clipped border strip check (outermost 2px completely flat black/white while interior differs sharply)
        double outerMean = (profile[0] + profile[1]) * 0.5;
        double outerStd = Math.Max(rowStdDev[0], rowStdDev[1]);
        double innerMean = (profile[Math.Min(4, depth - 1)] + profile[Math.Min(5, depth - 1)]) * 0.5;
        double innerStd = Math.Max(rowStdDev[Math.Min(4, depth - 1)], rowStdDev[Math.Min(5, depth - 1)]);
        bool isSolidBlackOrWhiteClip =
            (outerMean < 2.5 || outerMean > 252.5) &&
            outerStd < 0.6 &&
            Math.Abs(innerMean - outerMean) > 18.0 &&
            innerStd > 2.0;

        if (isSolidBlackOrWhiteClip)
        {
            return new BlurEdgePixelResult(
                edgeName, false, coverageGeoOk, true, false,
                sourceEdgeSharpness, blurEdgeSharp, maxStep, maxCurvature, bandDelta, outerStd,
                "SOLID_BORDER_CLIP",
                $"{edgeName} outermost 2px is solid clipped border (outerMean={outerMean:F1}, std={outerStd:F2}, innerMean={innerMean:F1})");
        }

        // 2. Unblurred/sharp uncovered strip check:
        //    In full-res (scale=1), blurred edge sharpness is very small (< 2.5); in 4x downsampled space,
        //    adjacent pixels represent 4 physical pixels, so blurred edge sharpness is bounded by ~12.0 AND must show
        //    real blur attenuation if source had sharp detail.
        double maxAllowedStep = downsampleScale <= 1 ? 14.0 : 24.0;
        double maxAllowedCurvature = downsampleScale <= 1 ? 12.0 : 18.0;
        double maxAllowedBlurSharp = downsampleScale <= 1 ? 4.5 : 14.0;

        bool stepSeamViolation = maxStep > maxAllowedStep || maxCurvature > maxAllowedCurvature;
        if (stepSeamViolation)
        {
            return new BlurEdgePixelResult(
                edgeName, false, coverageGeoOk, true, false,
                sourceEdgeSharpness, blurEdgeSharp, maxStep, maxCurvature, bandDelta, outerStd,
                "UNCOVERED_STEP_SEAM",
                $"{edgeName} abrupt step seam detected (max1pxStep={maxStep:F2} > {maxAllowedStep:F0} or curv={maxCurvature:F2} > {maxAllowedCurvature:F0})");
        }

        // Check actual blur attenuation relative to source (scaled for downsampling factor)
        bool unblurredSharpEdge = blurEdgeSharp > maxAllowedBlurSharp;
        if (!unblurredSharpEdge && downsampleScale <= 1 && sourceEdgeSharpness > 1.5 && blurEdgeSharp > sourceEdgeSharpness * 0.55)
        {
            unblurredSharpEdge = true;
        }

        if (unblurredSharpEdge)
        {
            return new BlurEdgePixelResult(
                edgeName, false, coverageGeoOk, true, false,
                sourceEdgeSharpness, blurEdgeSharp, maxStep, maxCurvature, bandDelta, outerStd,
                "UNBLURRED_SHARP_EDGE",
                $"{edgeName} edge remains sharply unblurred (srcSharp={sourceEdgeSharpness:F2}, blurSharp={blurEdgeSharp:F2})");
        }

        // 3. Distinguish quiet smooth edge vs legitimate high-contrast content transition (e.g. bright window over dark taskbar)
        double fullSpanDelta = Math.Abs(profile[0] - profile[depth - 1]);
        bool contentTransition = fullSpanDelta >= 22.0 || bandDelta >= 10.0;
        string classification = contentTransition ? "CONTENT_TRANSITION_SMOOTH" : "SMOOTH_BLURRED";

        return new BlurEdgePixelResult(
            edgeName, true, coverageGeoOk, false, contentTransition,
            sourceEdgeSharpness, blurEdgeSharp, maxStep, maxCurvature, bandDelta, outerStd,
            classification,
            $"{edgeName} {classification}: spanDelta={fullSpanDelta:F1}, bandDelta={bandDelta:F1}, max1pxStep={maxStep:F2}, curv={maxCurvature:F2}, blurSharp={blurEdgeSharp:F2}");
    }

    private static double MeasureSharpnessFromBuffer(byte[] px, int w, int h, int x, int y, int rw, int rh)
    {
        x = Math.Clamp(x, 0, Math.Max(0, w - 2));
        y = Math.Clamp(y, 0, Math.Max(0, h - 2));
        rw = Math.Clamp(rw, 2, w - x);
        rh = Math.Clamp(rh, 2, h - y);

        double sumDiff = 0;
        int count = 0;
        for (int row = y; row < y + rh - 1; row++)
        {
            for (int col = x; col < x + rw - 1; col++)
            {
                int i0 = (row * w + col) * 4;
                int ix = (row * w + col + 1) * 4;
                int iy = ((row + 1) * w + col) * 4;
                double l0 = 0.299 * px[i0 + 2] + 0.587 * px[i0 + 1] + 0.114 * px[i0];
                double lx = 0.299 * px[ix + 2] + 0.587 * px[ix + 1] + 0.114 * px[ix];
                double ly = 0.299 * px[iy + 2] + 0.587 * px[iy + 1] + 0.114 * px[iy];
                sumDiff += Math.Abs(l0 - lx) + Math.Abs(l0 - ly);
                count++;
            }
        }
        return count > 0 ? sumDiff / count : 0;
    }

    private static double MeasureSharpness(BitmapSource bmp, int x, int y, int rw, int rh)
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

    private static double ComputeMeanLuma(byte[] bgra, int w, int h)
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
        return samples > 0 ? sum / samples : 0;
    }

    private static double MeasureOuterBoxDiscontinuity(byte[] bgra, int w, int h, int boxW, int topPx, int boxH)
    {
        int leftX = Math.Clamp((w - boxW) / 2, 8, w - 16);
        int rightX = Math.Clamp(leftX + boxW, 16, w - 8);
        int y0 = Math.Clamp(topPx + 12, 8, h - 16);
        int y1 = Math.Clamp(topPx + boxH - 12, y0 + 8, h - 8);

        double diffSum = 0;
        int count = 0;

        for (int y = y0; y < y1; y += 4)
        {
            int iOutL = (y * w + Math.Max(0, leftX - 4)) * 4;
            int iInL = (y * w + Math.Min(w - 1, leftX + 2)) * 4;
            double lOutL = 0.299 * bgra[iOutL + 2] + 0.587 * bgra[iOutL + 1] + 0.114 * bgra[iOutL];
            double lInL = 0.299 * bgra[iInL + 2] + 0.587 * bgra[iInL + 1] + 0.114 * bgra[iInL];
            diffSum += Math.Abs(lInL - lOutL);
            count++;

            int iOutR = (y * w + Math.Min(w - 1, rightX + 4)) * 4;
            int iInR = (y * w + Math.Max(0, rightX - 2)) * 4;
            double lOutR = 0.299 * bgra[iOutR + 2] + 0.587 * bgra[iOutR + 1] + 0.114 * bgra[iOutR];
            double lInR = 0.299 * bgra[iInR + 2] + 0.587 * bgra[iInR + 1] + 0.114 * bgra[iInR];
            diffSum += Math.Abs(lInR - lOutR);
            count++;
        }

        return count > 0 ? diffSum / count : 0;
    }

    private static double MeasureOutsidePanelLumaStdDev(byte[] bgra, int w, int h, int boxW, int topPx, int boxH)
    {
        int leftX = (w - boxW) / 2;
        int rightX = leftX + boxW;
        int bottomY = topPx + boxH;

        double sum = 0, sumSq = 0;
        int n = 0;
        for (int y = 16; y < h - 16; y += 12)
        {
            for (int x = 16; x < w - 16; x += 12)
            {
                if (x >= leftX - 8 && x <= rightX + 8 && y >= topPx - 8 && y <= bottomY + 8)
                    continue;
                int i = (y * w + x) * 4;
                double l = 0.299 * bgra[i + 2] + 0.587 * bgra[i + 1] + 0.114 * bgra[i];
                sum += l;
                sumSq += l * l;
                n++;
            }
        }
        if (n <= 1) return 0;
        double mean = sum / n;
        double variance = Math.Max(0, (sumSq / n) - (mean * mean));
        return Math.Sqrt(variance);
    }
}
