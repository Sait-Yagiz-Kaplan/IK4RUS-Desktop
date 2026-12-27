using System.Diagnostics;
using System.IO;
using System.Media;
using System.Text;
using System.Windows;
using System.Windows.Media;
using IK4RUS.Desktop.Core;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Shelf;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;
using IK4RUS.Desktop.Shell.CommandSpace;
using IK4RUS.Desktop.Shell.ControlCenter;
using IK4RUS.Desktop.Shell.DesktopCanvas;
using IK4RUS.Desktop.Shell.DynamicCore;
using IK4RUS.Desktop.Shell.Shelf;

namespace IK4RUS.Desktop.Shell.Diagnostics;

/// <summary>
/// Owner-authorized shortened Phase 19 real measurement harness (2m + 2m + 2m + 2m + 2m = 10 minutes actual wall-clock):
///   1. 2m Idle without widgets
///   2. 2m 5 active light desktop widgets (Clock, Weather cached, System Monitor, Tasks, Pomodoro)
///   3. 2m Actual locally controlled WAV audio playback (gentle -34 dB synthetic tone, master volume untouched) + real WASAPI loopback visualizer
///   4. 2m Gaming profile active (suppression verified)
///   5. Quick same-PID stress burst + 2m post-stress settlement (zero GC.Collect, zero working-set trim)
/// Strictly privacy-safe: isolated temp settings, zero personal media/files/clipboard/microphone, master volume preserved.
/// </summary>
public static class Phase19EnduranceRunner
{
    public static async Task<int> RunAsync(string reportPath, int segmentSeconds = 120)
    {
        segmentSeconds = Math.Clamp(segmentSeconds, 10, 900);
        string fullReport = Path.GetFullPath(reportPath);
        string reportDir = Path.GetDirectoryName(fullReport) ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(reportDir);

        string tempDir = Path.Combine(reportDir, "_phase19_tmp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string tempSettingsPath = Path.Combine(tempDir, "settings.json");
        string controlledWavPath = Path.Combine(tempDir, "controlled_tone.wav");

        var log = new StringBuilder();
        using var proc = Process.GetCurrentProcess();

        double ReadWsMiB() { proc.Refresh(); return proc.WorkingSet64 / (1024.0 * 1024.0); }
        double ReadPrivMiB() { proc.Refresh(); return proc.PrivateMemorySize64 / (1024.0 * 1024.0); }
        static double ReadHeapMiB() => GC.GetTotalMemory(false) / (1024.0 * 1024.0);
        static uint ReadGdi() => NativeMethods.GetGuiResources(Process.GetCurrentProcess().Handle, NativeMethods.GR_GDIOBJECTS);

        log.AppendLine($"IK4RUS Desktop {AppVersionInfo.DisplayVersion} — Phase 19 Shortened Endurance & Performance Measurement");
        log.AppendLine($"StartLocal: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} | StartUTC: {DateTime.UtcNow:O}");
        log.AppendLine($"OS: {Environment.OSVersion} | 64Bit={Environment.Is64BitProcess} | CPUs={Environment.ProcessorCount} | PID={Environment.ProcessId}");
        log.AppendLine($"Protocol: Owner-authorized 5 x {segmentSeconds}s ({segmentSeconds * 5}s = {segmentSeconds * 5 / 60.0:F1} min actual timed measurement)");
        log.AppendLine("LongEnduranceNote: Original 50m+ full endurance (15m/15m/10m/10m + 5m) explicitly DEFERRED by owner.");
        log.AppendLine("ConcurrentHostLoadNote: Separate host workload (TypewriterLM download/dependency prep) may be active on this PC; CPU/disk/network metrics are NOT an isolated idle baseline.");
        log.AppendLine("IntegrityGuards: ZeroArtificialTrim=True | ZeroGcCollect=True | MasterVolumeUntouched=True | PersonalDataUntouched=True");
        log.AppendLine("====================================================================================");

        DynamicCoreWindow? coreWindow = null;
        CommandSpaceWindow? cmdWindow = null;
        DesktopCanvasManager? canvasManager = null;
        Ik4rusServiceHub? serviceHub = null;
        SoundPlayer? localSoundPlayer = null;
        IDisposable? spectrumSub = null;
        var totalSw = Stopwatch.StartNew();

        // Capture WPF CompositionTarget.Rendering callback intervals strictly during smooth animation window
        var animFramesMs = new List<double>(256);
        var frameClock = Stopwatch.StartNew();
        double lastFrameMs = 0;
        bool sampleFrames = false;
        void OnRenderFrame(object? sender, EventArgs e)
        {
            if (!sampleFrames) return;
            double now = frameClock.Elapsed.TotalMilliseconds;
            if (lastFrameMs > 0)
            {
                double dt = now - lastFrameMs;
                if (dt is > 0.5 and < 250.0) animFramesMs.Add(dt);
            }
            lastFrameMs = now;
        }

        try
        {
            LocalizationService.Instance.Language = "tr";
            var settingsStore = new SettingsStore(tempSettingsPath);
            settingsStore.Load();
            settingsStore.Update(s =>
            {
                s.FirstRunCompleted = true;
                s.EnableNetworkWeather = false;
                s.EnableNetworkCurrency = false;
                s.EnableClipboardHistory = false;
                s.DesktopWidgetsVisible = false;
            });
            ThemeManager.Instance.Initialize(settingsStore);
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);

            var monitorService = new MonitorService();
            var primaryMon = monitorService.GetPrimaryMonitor();
            var focusGuard = new ForegroundFocusGuard();
            var appIndexer = new AppIndexer();
            await appIndexer.IndexAsync();
            var searchEngine = new SearchEngine(appIndexer, settingsStore);
            serviceHub = new Ik4rusServiceHub(settingsStore, monitorService);

            // Pre-warmup baseline
            double preWs = ReadWsMiB(), prePriv = ReadPrivMiB(), preHeap = ReadHeapMiB();
            int preH = proc.HandleCount, preT = proc.Threads.Count;
            uint preGdi = ReadGdi();
            log.AppendLine($"[BASELINE:PreWarmup]  WS={preWs:F2} MiB | Private={prePriv:F2} MiB | Heap={preHeap:F2} MiB | Handles={preH} | Threads={preT} | GDI={preGdi}");

            coreWindow = new DynamicCoreWindow(monitorService, focusGuard, searchEngine);
            coreWindow.ApplySettings(true, "Primary", string.Empty, autoHideFullscreen: false);
            await Task.Delay(200);
            double coreWs = ReadWsMiB(), corePriv = ReadPrivMiB(), coreHeap = ReadHeapMiB();
            int coreH = proc.HandleCount, coreT = proc.Threads.Count;
            uint coreGdi = ReadGdi();
            log.AppendLine($"[BASELINE:ColdIdleCoreOnly] WS={coreWs:F2} MiB | Private={corePriv:F2} MiB | Heap={coreHeap:F2} MiB | Handles={coreH} | Threads={coreT} | GDI={coreGdi}");

            cmdWindow = new CommandSpaceWindow(searchEngine, appIndexer, settingsStore, monitorService, focusGuard);
            var benchBackdrop = BlurRegressionRecorder.RenderControlledTestDesktop(1920, 1080);

            // Warmup once
            cmdWindow.OpenOverlay(benchBackdrop);
            await Task.Delay(220);
            cmdWindow.CloseOverlay(restoreFocus: false);
            await Task.Delay(220);

            double warmWs = ReadWsMiB(), warmPriv = ReadPrivMiB(), warmHeap = ReadHeapMiB();
            int warmH = proc.HandleCount, warmT = proc.Threads.Count;
            uint warmGdi = ReadGdi();
            log.AppendLine($"[BASELINE:PostWarmup] WS={warmWs:F2} MiB | Private={warmPriv:F2} MiB | Heap={warmHeap:F2} MiB | Handles={warmH} | Threads={warmT} | GDI={warmGdi}");

            // Measure Command Space warm open (5 runs) + WPF animation frame callbacks
            CompositionTarget.Rendering += OnRenderFrame;
            var warmOpenMs = new List<double>(5);
            sampleFrames = true;
            for (int i = 0; i < 5; i++)
            {
                var swOpen = Stopwatch.StartNew();
                cmdWindow.OpenOverlay(benchBackdrop);
                swOpen.Stop();
                warmOpenMs.Add(swOpen.Elapsed.TotalMilliseconds);
                await Task.Delay(220);
                cmdWindow.CloseOverlay(restoreFocus: false);
                await Task.Delay(200);
            }
            sampleFrames = false;
            CompositionTarget.Rendering -= OnRenderFrame;
            benchBackdrop = null; // Release test-harness synthetic surface so Seg1-4 reflect real app memory only!

            double avgWarmOpen = warmOpenMs.Average();
            double maxWarmOpen = warmOpenMs.Max();
            log.AppendLine($"[METRIC:CommandSpaceWarmOpen] Runs=5 | Avg={avgWarmOpen:F2}ms | Max={maxWarmOpen:F2}ms | Target<100ms={(maxWarmOpen < 100.0 ? "PASS" : "OVER_TARGET")}");

            if (animFramesMs.Count >= 10)
            {
                animFramesMs.Sort();
                double avgF = animFramesMs.Average();
                double p95F = animFramesMs[(int)(animFramesMs.Count * 0.95)];
                double p99F = animFramesMs[Math.Min(animFramesMs.Count - 1, (int)(animFramesMs.Count * 0.99))];
                log.AppendLine($"[METRIC:WpfCompositionCallbacks] Samples={animFramesMs.Count} | Avg={avgF:F2}ms (~{1000.0 / Math.Max(0.1, avgF):F1} FPS) | P95={p95F:F2}ms | P99={p99F:F2}ms (UI callbacks, not PresentMon scanout)");
            }

            // Measure 100 Search Queries P50/P95/P99
            string[] queries = ["ekran", "ses", "ağ", "bluetooth", "depolama", "tema", "150 eur try", "25 cm inch", "#B5F5A2", "1920*1080", "> profil gaming", "> pomodoro", "not", "hesap", "ayar", "sistem", "güç", "gizlilik", "güncelleme", "widget"];
            var qTimes = new List<double>(100);
            var qSw = new Stopwatch();
            for (int i = 0; i < 100; i++)
            {
                qSw.Restart();
                await cmdWindow.ViewModel.ApplyQueryAsync(queries[i % queries.Length], loadIconsSync: false);
                qSw.Stop();
                qTimes.Add(qSw.Elapsed.TotalMilliseconds);
            }
            qTimes.Sort();
            double qP50 = qTimes[qTimes.Count / 2];
            double qP95 = qTimes[(int)(qTimes.Count * 0.95)];
            double qP99 = qTimes[Math.Min(qTimes.Count - 1, (int)(qTimes.Count * 0.99))];
            log.AppendLine($"[METRIC:SearchLatency100] P50={qP50:F2}ms | P95={qP95:F2}ms | P99={qP99:F2}ms | TargetP95<10ms={(qP95 < 10.0 ? "PASS" : "OVER_TARGET")}");

            // Helper to sample a timed segment every 15s
            async Task<SegmentStats> RunTimedSegmentAsync(string segName, int durationSec, Action<StringBuilder, double>? extraInfo = null)
            {
                log.AppendLine();
                log.AppendLine($"--- {segName} ({durationSec}s actual timed measurement) ---");
                proc.Refresh();
                TimeSpan cpuStart = proc.TotalProcessorTime;
                double wsStartS = proc.WorkingSet64 / (1024.0 * 1024.0);
                double privStartS = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
                double heapStartS = ReadHeapMiB();
                int hStartS = proc.HandleCount;
                uint gdiStartS = ReadGdi();

                var wsList = new List<double>();
                var privList = new List<double>();
                var heapList = new List<double>();
                var hList = new List<int>();
                var gdiList = new List<uint>();

                var segSw = Stopwatch.StartNew();
                int stepSec = durationSec >= 60 ? 15 : Math.Max(2, durationSec / 4);
                TimeSpan prevCpu = cpuStart;
                double prevElapsedMs = 0;

                while (true)
                {
                    proc.Refresh();
                    double elSec = segSw.Elapsed.TotalSeconds;
                    double elMs = segSw.Elapsed.TotalMilliseconds;
                    double ws = proc.WorkingSet64 / (1024.0 * 1024.0);
                    double priv = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
                    double heap = ReadHeapMiB();
                    int h = proc.HandleCount;
                    int t = proc.Threads.Count;
                    uint gdi = ReadGdi();
                    TimeSpan curCpu = proc.TotalProcessorTime;
                    double dMs = Math.Max(1.0, elMs - prevElapsedMs);
                    double instCpu = elMs > 100 ? (curCpu - prevCpu).TotalMilliseconds / (dMs * Environment.ProcessorCount) * 100.0 : 0.0;
                    prevCpu = curCpu;
                    prevElapsedMs = elMs;

                    wsList.Add(ws);
                    privList.Add(priv);
                    heapList.Add(heap);
                    hList.Add(h);
                    gdiList.Add(gdi);

                    var extraSb = new StringBuilder();
                    extraInfo?.Invoke(extraSb, elSec);
                    string extraTxt = extraSb.Length > 0 ? " | " + extraSb : string.Empty;
                    log.AppendLine($"  t={elSec,5:F1}s | WS={ws,6:F2} MiB | Priv={priv,6:F2} MiB | Heap={heap,6:F2} MiB | H={h} | T={t} | GDI={gdi} | IntCPU={instCpu,5:F2}%{extraTxt}");

                    double rem = durationSec - segSw.Elapsed.TotalSeconds;
                    if (rem <= 0.05) break;
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(stepSec, rem)));
                }

                proc.Refresh();
                TimeSpan cpuEnd = proc.TotalProcessorTime;
                double actualSec = segSw.Elapsed.TotalSeconds;
                double avgCpu = (cpuEnd - cpuStart).TotalMilliseconds / (Math.Max(1.0, segSw.Elapsed.TotalMilliseconds) * Environment.ProcessorCount) * 100.0;
                double wsEndS = proc.WorkingSet64 / (1024.0 * 1024.0);
                double privEndS = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
                double heapEndS = ReadHeapMiB();
                int hEndS = proc.HandleCount;
                uint gdiEndS = ReadGdi();

                double steadyPriv = privList.Count >= 3 ? privEndS - privList[2] : privEndS - privStartS;
                int steadyH = hList.Count >= 3 ? hEndS - hList[2] : hEndS - hStartS;
                long steadyGdi = gdiList.Count >= 3 ? (long)gdiEndS - (long)gdiList[2] : (long)gdiEndS - (long)gdiStartS;

                log.AppendLine($"  [SUMMARY:{segName}] Actual={actualSec:F1}s | AvgWS={wsList.Average():F2} MiB (Max={wsList.Max():F2}) | EndPriv={privEndS:F2} MiB (dPriv={privEndS - privStartS:+0.00;-0.00}) | AvgCPU={avgCpu:F3}% | Handles={hStartS}->{hEndS} ({hEndS - hStartS:+0;-0}) | GDI={gdiStartS}->{gdiEndS} ({(long)gdiEndS - (long)gdiStartS:+0;-0})");

                return new SegmentStats(
                    segName, actualSec, wsList.Average(), wsList.Max(), wsEndS,
                    privStartS, privEndS, steadyPriv,
                    heapStartS, heapEndS,
                    hStartS, hEndS, steadyH,
                    gdiStartS, gdiEndS, steadyGdi,
                    avgCpu);
            }

            // =====================================================================
            // SEGMENT 1: 2m IDLE WITHOUT WIDGETS
            // =====================================================================
            coreWindow.TransitionTo(DynamicCoreState.Idle);
            var seg1 = await RunTimedSegmentAsync("SEG1_IDLE_NO_WIDGETS", segmentSeconds);

            // =====================================================================
            // SEGMENT 2: 2m 5 ACTIVE LIGHT WIDGETS
            // =====================================================================
            canvasManager = new DesktopCanvasManager(serviceHub);
            settingsStore.Update(s => s.DesktopWidgetsVisible = true);
            string[] lightTypes = ["clock", "weather", "system-monitor", "tasks", "pomodoro"];
            for (int i = 0; i < lightTypes.Length; i++)
            {
                canvasManager.Controller.AddWidget(lightTypes[i], primaryMon.DeviceName, 40 + (i % 3) * 340, 40 + (i / 3) * 240);
            }
            canvasManager.SetEnabled(true);
            await Task.Delay(350);
            int mountedCount = serviceHub.WidgetHost.GetMountedWidgets().Count;
            log.AppendLine($"[SEG2_SETUP] MountedWidgets={mountedCount} ({string.Join(", ", lightTypes)}) | Surfaces={canvasManager.ActiveMonitorSurfaceCount}");

            var seg2 = await RunTimedSegmentAsync("SEG2_5_ACTIVE_WIDGETS", segmentSeconds, (sb, _) =>
            {
                sb.Append($"Mounted={serviceHub.WidgetHost.GetMountedWidgets().Count} Faults={serviceHub.WidgetHost.FaultCount}");
            });

            // =====================================================================
            // SEGMENT 3: 2m ACTUAL LOCALLY CONTROLLED MEDIA + REAL WASAPI LOOPBACK
            // =====================================================================
            // Scale synthetic WAV amplitude directly to 0.01f (~-40 dB, equivalent to 0.04f @ 0.25 gain) and play via
            // lightweight WinMM SoundPlayer instead of WPF MediaPlayer so the harness does NOT load wmp.dll / Media Foundation
            // (~85 native worker threads + ~45 MiB native Private memory) in-process (real IK4RUS never plays music in-process).
            WriteControlledWarmToneWav(controlledWavPath, sampleRate: 48000, durationSeconds: 4, amplitude: 0.01f);

            // Mount visualizer widget as well and subscribe to real SharedAudioSpectrumService (WASAPI loopback)
            var vizWidget = canvasManager.Controller.AddWidget("visualizer", primaryMon.DeviceName, 40, 520);
            int spectrumCallbacks = 0;
            int nonSilentCallbacks = 0;
            float maxRmsObserved = 0f;

            var localMediaSnap = new MediaPlaybackSnapshot(
                HasActiveSession: true,
                IsMock: false,
                SessionKey: "local:phase19-controlled-wav",
                RawSourceAppId: "IK4RUS.LocalControlledFixture",
                SourceDisplayName: "Local Controlled WAV (Phase 19)",
                Title: "IK4RUS Controlled Acoustic Tone (48kHz Local WAV)",
                Artist: "IK4RUS Local Fixture",
                AlbumTitle: "Phase 19 Real Audio Test",
                PlaybackState: MediaPlaybackState.Playing,
                Position: TimeSpan.Zero,
                Duration: TimeSpan.FromSeconds(segmentSeconds),
                LastTimelineUpdateUtc: DateTime.UtcNow,
                true, true, false, false, false, true,
                AlbumArt: null, AlbumArtHash: string.Empty, DominantAccentColor: null, AvailableSources: []);
            coreWindow.UpdateMediaSnapshot(localMediaSnap, allowTrackChangeToast: false);
            coreWindow.TransitionTo(DynamicCoreState.MusicCompact);

            spectrumSub = serviceHub.AudioSpectrum.Subscribe("phase19-core", frame =>
            {
                Interlocked.Increment(ref spectrumCallbacks);
                if (!frame.IsSilent && frame.RmsLevel > 0.0008f)
                    Interlocked.Increment(ref nonSilentCallbacks);
                float curMax = maxRmsObserved;
                if (frame.RmsLevel > curMax) maxRmsObserved = frame.RmsLevel;
                coreWindow.Dispatcher.BeginInvoke(() =>
                {
                    coreWindow.PushVisualizerFrame(frame.CompactBands, frame.ExpandedBands, frame.Waveform, frame.IsSilent);
                });
            }, desiredFps: 30);

            bool localPlaybackStarted = false;
            string playbackNote = "NotStarted";
            try
            {
                localSoundPlayer = new SoundPlayer(controlledWavPath);
                localSoundPlayer.Load();
                localSoundPlayer.PlayLooping();
                localPlaybackStarted = true;
                playbackNote = "SoundPlayer looping local -40dB WAV (zero MediaFoundation in-process bloat, Windows master volume untouched)";
            }
            catch (Exception ex)
            {
                playbackNote = $"SoundPlayer failed: {ex.Message}";
            }

            await Task.Delay(500);
            var lbInit = serviceHub.AudioSpectrum.GetLoopbackDiagnostics();
            log.AppendLine($"[SEG3_SETUP] LocalPlaybackStarted={localPlaybackStarted} ({playbackNote}) | LoopbackEndpoint='{lbInit.EndpointName}' | LoopbackCapturing={serviceHub.AudioSpectrum.IsCapturing} | SR={lbInit.SampleRate}Hz/{lbInit.Channels}ch | Diag='{lbInit.LastDiagnostic}'");

            var seg3 = await RunTimedSegmentAsync("SEG3_CONTROLLED_MEDIA_WASAPI", segmentSeconds, (sb, _) =>
            {
                var lbNow = serviceHub.AudioSpectrum.GetLoopbackDiagnostics();
                sb.Append($"Pkts={lbNow.TotalPackets} Frames={spectrumCallbacks} NonSilent={nonSilentCallbacks} PeakRMS={maxRmsObserved:F4}");
            });

            var lbEnd = serviceHub.AudioSpectrum.GetLoopbackDiagnostics();
            long seg3TotalPackets = lbEnd.TotalPackets;
            string seg3Endpoint = lbEnd.EndpointName;
            string seg3Diag = lbEnd.LastDiagnostic;
            bool realWasapiAudioVerified = localPlaybackStarted && seg3TotalPackets > 0 && nonSilentCallbacks > 0;
            log.AppendLine($"[SEG3_MEDIA_VERDICT] RealWasapiLoopbackAudio={(realWasapiAudioVerified ? "VERIFIED_PASS" : "UNVERIFIED")} | TotalPackets={seg3TotalPackets} | SpectrumFrames={spectrumCallbacks} | NonSilentFrames={nonSilentCallbacks} | PeakRMS={maxRmsObserved:F4} | Endpoint='{seg3Endpoint}' | Diag='{seg3Diag}'");

            // Stop local playback & visualizer cleanly
            try { localSoundPlayer?.Stop(); localSoundPlayer?.Dispose(); } catch { }
            localSoundPlayer = null;
            spectrumSub?.Dispose();
            spectrumSub = null;
            coreWindow.UpdateMediaSnapshot(MediaPlaybackSnapshot.Empty, allowTrackChangeToast: false);
            coreWindow.TransitionTo(DynamicCoreState.Idle);
            if (vizWidget is not null)
            {
                canvasManager.Controller.SelectWidget(vizWidget.InstanceId, additive: false);
                canvasManager.Controller.DeleteSelected();
            }

            // =====================================================================
            // SEGMENT 4: 2m GAMING PROFILE ACTIVE
            // =====================================================================
            serviceHub.Profiles.ActivateManual("gaming");
            serviceHub.Performance.SetGamingSuppression(true);
            coreWindow.SetGamingProfileSuppressed(true);
            await Task.Delay(350);
            bool gamingPausedOk = serviceHub.Performance.CurrentPolicy.IsGamingSuppressionActive
                && !serviceHub.AudioSpectrum.IsCapturing;
            log.AppendLine($"[SEG4_SETUP] Profile={serviceHub.Profiles.ActiveProfile.Id} | GamingSuppressed={serviceHub.Performance.CurrentPolicy.IsGamingSuppressionActive} | LoopbackCapturing={serviceHub.AudioSpectrum.IsCapturing} | CoreVisible={coreWindow.IsVisible}");

            var seg4 = await RunTimedSegmentAsync("SEG4_GAMING_PROFILE", segmentSeconds, (sb, _) =>
            {
                sb.Append($"GamingPaused={serviceHub.Performance.CurrentPolicy.IsGamingSuppressionActive} Loopback={serviceHub.AudioSpectrum.IsCapturing}");
            });

            // Restore Desktop profile & close desktop canvas before stress/settle
            serviceHub.Performance.SetGamingSuppression(false);
            serviceHub.Profiles.ActivateManual("desktop");
            coreWindow.SetGamingProfileSuppressed(false);
            canvasManager.SetEnabled(false);
            canvasManager.Dispose();
            canvasManager = null;

            // =====================================================================
            // QUICK LIVE STRESS BURST (same PID) BEFORE SEGMENT 5 SETTLEMENT
            // =====================================================================
            log.AppendLine();
            log.AppendLine("--- PRE-SEG5 LIVE STRESS BURST (Same PID) ---");
            var stressSw = Stopwatch.StartNew();
            var stressBackdrop = BlurRegressionRecorder.RenderControlledTestDesktop(1920, 1080);
            using var ccAudio = new WindowsAudioControlService();
            var ccWindow = new ControlCenterWindow(ccAudio, monitorService);
            var shelfSvc = new ShelfService();
            var shelfWindow = new ShelfWindow(shelfSvc, monitorService);
            var themes = BuiltInThemes.All;

            for (int i = 0; i < 100; i++)
            {
                cmdWindow.OpenOverlay(stressBackdrop);
                await Task.Delay(6);
                cmdWindow.CloseOverlay(restoreFocus: false);
                await Task.Delay(6);
            }
            stressBackdrop = null;
            for (int i = 0; i < 100; i++)
            {
                ThemeManager.Instance.SelectTheme(themes[i % themes.Count].Id, persist: false, transitionMs: 0);
            }
            ThemeManager.Instance.SelectTheme("pistachio", persist: false, transitionMs: 0);
            for (int i = 0; i < 50; i++)
            {
                ccWindow.Toggle(primaryMon, 58);
                await Task.Delay(5);
                ccWindow.CloseDrawer();
                await Task.Delay(4);
                shelfWindow.Toggle(primaryMon);
                await Task.Delay(5);
                shelfWindow.CloseShelf();
                await Task.Delay(4);
            }
            for (int i = 0; i < 200; i++)
            {
                coreWindow.TransitionTo(i % 2 == 0 ? DynamicCoreState.Hover : DynamicCoreState.Idle);
            }
            ccWindow.Close();
            shelfWindow.Close();
            stressSw.Stop();

            double postStressWs = ReadWsMiB(), postStressPriv = ReadPrivMiB(), postStressHeap = ReadHeapMiB();
            int postStressH = proc.HandleCount;
            uint postStressGdi = ReadGdi();
            log.AppendLine($"[POST_STRESS_IMMEDIATE] Elapsed={stressSw.ElapsedMilliseconds}ms | WS={postStressWs:F2} MiB | Priv={postStressPriv:F2} MiB | Heap={postStressHeap:F2} MiB | Handles={postStressH} | GDI={postStressGdi}");

            // =====================================================================
            // SEGMENT 5: 2m SAME-PID POST-STRESS SETTLEMENT (Zero Trim / Zero GC.Collect)
            // =====================================================================
            var seg5 = await RunTimedSegmentAsync("SEG5_POST_STRESS_SETTLE", segmentSeconds);

            string leakAssessment =
                (seg5.SteadyPrivDelta > 8.0 || (seg5.EndPriv - seg5.StartPriv) > 15.0 ||
                 seg5.SteadyHandleDelta > 30 || (seg5.EndHandles - seg5.StartHandles) > 50 ||
                 seg5.SteadyGdiDelta > 10 || ((long)seg5.EndGdi - (long)seg5.StartGdi) > 15)
                ? "INVESTIGATE_DRIFT"
                : "STABLE_IN_SETTLE_WINDOW";

            totalSw.Stop();
            log.AppendLine();
            log.AppendLine("====================================================================================");
            log.AppendLine($"PHASE 19 SHORTENED ENDURANCE SUMMARY (PID={Environment.ProcessId}, TotalElapsed={totalSw.Elapsed.TotalSeconds:F1}s)");
            log.AppendLine($"  1. Idle (No Widgets, {seg1.ActualSec:F0}s):      AvgWS={seg1.AvgWs:F2} MiB | EndPriv={seg1.EndPriv:F2} MiB | AvgCPU={seg1.AvgCpuPct:F3}% | dH={seg1.EndHandles - seg1.StartHandles:+0;-0} | dGDI={(long)seg1.EndGdi - (long)seg1.StartGdi:+0;-0}");
            log.AppendLine($"  2. 5 Active Widgets ({seg2.ActualSec:F0}s):      AvgWS={seg2.AvgWs:F2} MiB | EndPriv={seg2.EndPriv:F2} MiB | AvgCPU={seg2.AvgCpuPct:F3}% | dH={seg2.EndHandles - seg2.StartHandles:+0;-0} | dGDI={(long)seg2.EndGdi - (long)seg2.StartGdi:+0;-0}");
            log.AppendLine($"  3. Controlled Media ({seg3.ActualSec:F0}s):      AvgWS={seg3.AvgWs:F2} MiB | EndPriv={seg3.EndPriv:F2} MiB | AvgCPU={seg3.AvgCpuPct:F3}% | RealWasapi={(realWasapiAudioVerified ? "VERIFIED_PASS" : "UNVERIFIED")} (Pkts={seg3TotalPackets}, NonSilent={nonSilentCallbacks}, PeakRMS={maxRmsObserved:F4})");
            log.AppendLine($"  4. Gaming Profile ({seg4.ActualSec:F0}s):        AvgWS={seg4.AvgWs:F2} MiB | EndPriv={seg4.EndPriv:F2} MiB | AvgCPU={seg4.AvgCpuPct:F3}% | SuppressionActive={gamingPausedOk}");
            log.AppendLine($"  5. Post-Stress Settle ({seg5.ActualSec:F0}s):    EndWS={seg5.EndWs:F2} MiB | EndPriv={seg5.EndPriv:F2} MiB | SteadyPriv={seg5.SteadyPrivDelta:+0.00;-0.00} MiB | SteadyH={seg5.SteadyHandleDelta:+0;-0} | SteadyGDI={seg5.SteadyGdiDelta:+0;-0} | AvgCPU={seg5.AvgCpuPct:F3}% | LeakAssessment={leakAssessment}");
            log.AppendLine($"  CommandSpaceWarmOpen: Avg={avgWarmOpen:F2}ms Max={maxWarmOpen:F2}ms | Search100 P95={qP95:F2}ms");
            log.AppendLine($"  EndLocal: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} | EndUTC: {DateTime.UtcNow:O}");
            log.AppendLine("PHASE19_EXIT=0");

            File.WriteAllText(fullReport, log.ToString());
            return 0;
        }
        catch (Exception ex)
        {
            log.AppendLine($"PHASE19_ERROR: {ex}");
            File.WriteAllText(fullReport, log.ToString());
            return 1;
        }
        finally
        {
            CompositionTarget.Rendering -= OnRenderFrame;
            try { localSoundPlayer?.Stop(); localSoundPlayer?.Dispose(); } catch { }
            try { spectrumSub?.Dispose(); } catch { }
            try { canvasManager?.Dispose(); } catch { }
            try { coreWindow?.StopTracking(); coreWindow?.Close(); } catch { }
            try { cmdWindow?.Cleanup(); cmdWindow?.Close(); } catch { }
            try { serviceHub?.Dispose(); } catch { }
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Generates a clean, gentle multi-harmonic stereo PCM WAV file (48 kHz, 16-bit) strictly locally.
    /// Amplitude ~0.04 produces non-zero WASAPI loopback RMS (>0.0008 threshold) without being loud or altering Windows volume.
    /// </summary>
    private static void WriteControlledWarmToneWav(string path, int sampleRate, int durationSeconds, float amplitude)
    {
        const short channels = 2;
        const short bitsPerSample = 16;
        int totalFrames = sampleRate * durationSeconds;
        int dataBytes = totalFrames * channels * (bitsPerSample / 8);

        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);

        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + dataBytes);
        bw.Write(Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write(channels);
        bw.Write(sampleRate);
        bw.Write(sampleRate * channels * (bitsPerSample / 8));
        bw.Write((short)(channels * (bitsPerSample / 8)));
        bw.Write(bitsPerSample);
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(dataBytes);

        for (int i = 0; i < totalFrames; i++)
        {
            double t = i / (double)sampleRate;
            // Smooth multi-band chord (bass 110Hz + mid 220Hz/330Hz + gentle treble 660Hz) with subtle slow modulation
            double env = 0.75 + 0.25 * Math.Sin(2.0 * Math.PI * 0.5 * t);
            double sample = amplitude * env * (
                0.40 * Math.Sin(2.0 * Math.PI * 110.0 * t) +
                0.30 * Math.Sin(2.0 * Math.PI * 220.0 * t) +
                0.20 * Math.Sin(2.0 * Math.PI * 330.0 * t) +
                0.10 * Math.Sin(2.0 * Math.PI * 660.0 * t));
            short s16 = (short)Math.Clamp(sample * 32767.0, -32767.0, 32767.0);
            bw.Write(s16);
            bw.Write(s16);
        }
    }

    private sealed record SegmentStats(
        string Name, double ActualSec, double AvgWs, double MaxWs, double EndWs,
        double StartPriv, double EndPriv, double SteadyPrivDelta,
        double StartHeap, double EndHeap,
        int StartHandles, int EndHandles, int SteadyHandleDelta,
        uint StartGdi, uint EndGdi, long SteadyGdiDelta,
        double AvgCpuPct);
}
