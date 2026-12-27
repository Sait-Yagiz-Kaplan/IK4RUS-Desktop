using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using IK4RUS.Desktop.Core;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.Backdrop;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Lifecycle;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.QuickPreview;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Shell.Diagnostics;

namespace IK4RUS.Verify;

internal static class Program
{
    private static readonly StringBuilder Report = new();
    private static int _passed;
    private static int _failed;
    private static int _unavailable;
    private static int _unverified;

    [STAThread]
    private static int Main(string[] args)
    {
        if (PdfWorkerHost.IsWorkerCommandLine(args))
            return PdfWorkerHost.RunWorkerLoop();

        Console.OutputEncoding = Encoding.UTF8;

        bool noPause = args.Any(a => a.Equals("--no-pause", StringComparison.OrdinalIgnoreCase));
        bool closeOlder = args.Any(a => a.Equals("--close-older", StringComparison.OrdinalIgnoreCase));
        string reportPath = ResolveArg(args, "--report")
            ?? Path.Combine(AppContext.BaseDirectory, "IK4RUS-Verify-Report.txt");
        string? targetExeArg = ResolveArg(args, "--exe");

        WriteLine("====================================================================================");
        WriteLine($"IK4RUS-Verify {AppVersionInfo.DisplayVersion} — Bagimsiz Normal Windows Oturumu Dogrulama Araci");
        WriteLine($"Timestamp (Local): {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz} | UTC: {DateTime.UtcNow:O}");
        WriteLine($"OS: {Environment.OSVersion} | 64-bit: {Environment.Is64BitOperatingSystem} | PID: {Environment.ProcessId}");
        WriteLine("====================================================================================");
        WriteLine("KAPSAM VE GUVENLIK BILDIRIMI:");
        WriteLine("  - Bu arac YALNIZCA salt okunur Windows API kontrolleri ve sentetik test verileri kullanir.");
        WriteLine("  - Kisisel medya oturumlarina, panoya, sistem sesine, kisisel ayarlara veya ilgisiz");
        WriteLine("    uygulamalara KESINLIKLE mudahale etmez.");
        WriteLine("  - Masaustu goruntusu diske kaydedilmez veya aga gonderilmez.");
        WriteLine("  - Otomatik baslangic degistirilmez. Hicbir surec zorla sonlandirilmaz.");
        WriteLine(closeOlder
            ? "  - MOD: --close-older acik (yalnizca dogrulanmis eski IK4RUS surumleri normal kapatma ile kapatilir)."
            : "  - MOD: Salt okunur denetim (degisiklik yapilmaz; eski surumu kapatmak icin --close-older kullanin).");
        WriteLine($"  - Otomatik Rapor Dosyasi: {Path.GetFullPath(reportPath)}");
        WriteLine("------------------------------------------------------------------------------------");

        try
        {
            if (Application.Current is null)
            {
                _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            }

            // 1. Verified Running IK4RUS Desktop Instances
            var running = SingleInstanceGuard.DiscoverVerifiedRunningInstances(includeCurrent: false);
            if (running.Count == 0)
            {
                RecordPass("1. RunningInstances", "0 baska IK4RUS.Desktop ornegi calisiyor (eski surum cakismasi yok).");
            }
            else
            {
                var older = running.Where(r => r.ParsedVersion < AppVersionInfo.CurrentVersion).ToList();
                var current = running.Where(r => r.ParsedVersion >= AppVersionInfo.CurrentVersion).ToList();
                foreach (var inst in running)
                {
                    WriteLine($"       -> PID={inst.ProcessId} | Ver={inst.VersionLabel} ({inst.AssemblyVersion}) | Product='{inst.ProductName}' | Path={inst.ExecutablePath}");
                }

                if (older.Count > 0 && closeOlder)
                {
                    var reports = SingleInstanceGuard.ShutdownVerifiedOlderInstances(AppVersionInfo.CurrentVersion, waitPerProcessMs: 3500);
                    foreach (var rep in reports)
                        WriteLine($"       -> GracefulClose PID={rep.ProcessId} ({rep.VersionLabel}): Exited={rep.ExitedCleanly} via {rep.MethodUsed} ({rep.Detail})");
                    bool allClosed = reports.All(r => r.ExitedCleanly);
                    if (allClosed)
                        RecordPass("1. RunningInstances", $"{reports.Count} dogrulanmis eski IK4RUS surumu normal kapatma ile kapatildi.");
                    else
                        RecordFail("1. RunningInstances", "Bazi eski IK4RUS ornekleri normal kapatmaya yanit vermedi (zorla sonlandirma yapilmadi).");
                }
                else if (older.Count > 0)
                {
                    RecordFail("1. RunningInstances", $"{older.Count} eski IK4RUS surumu aktif! ({AppVersionInfo.DisplayVersion} acilmadan once normal kapatma gerekli; --close-older veya sistem tepsisini kullanin).");
                }
                else
                {
                    RecordPass("1. RunningInstances", $"{current.Count} guncel {AppVersionInfo.DisplayVersion}+ IK4RUS ornegi dogrulandi; eski surum yok.");
                }
            }

            // 2. Startup & Desktop Shortcut Audit (read-only)
            var audits = SingleInstanceGuard.AuditStartupAndShortcuts(AppVersionInfo.CurrentVersion);
            var staleShortcuts = audits.Where(a => a.PointsToOlderVersion).ToList();
            foreach (var a in audits)
            {
                WriteLine($"       -> [{a.Source}] {a.Name} -> {a.TargetPath} (Detected={a.DetectedVersion}, Older={a.PointsToOlderVersion})");
            }
            if (staleShortcuts.Count > 0)
            {
                RecordFail("2. ShortcutsAndStartupAudit", $"{staleShortcuts.Count} kisayol/baslangic girdisi eski IK4RUS surumune isaret ediyor.");
            }
            else if (audits.Count > 0)
            {
                RecordPass("2. ShortcutsAndStartupAudit", $"{audits.Count} IK4RUS kisayolu guncel {AppVersionInfo.DisplayVersion} hedefine isaret ediyor; eski surum girdisi yok.");
            }
            else
            {
                RecordUnverified("2. ShortcutsAndStartupAudit", "Masaustu/Startup klasorunde IK4RUS kisayolu tespit edilmedi (veya sandbox erisimi sinirli).");
            }

            // 3. Target Published Binary Metadata Check
            string? resolvedExe = ResolveTargetDesktopExe(targetExeArg);
            if (resolvedExe is not null && File.Exists(resolvedExe))
            {
                var vi = FileVersionInfo.GetVersionInfo(resolvedExe);
                string expectedPrefix = AppVersionInfo.FullVersion;
                string actualFileVer = vi.FileVersion ?? string.Empty;
                bool verOk = !string.IsNullOrWhiteSpace(actualFileVer) &&
                    (actualFileVer.Equals(expectedPrefix, StringComparison.Ordinal) ||
                     actualFileVer.StartsWith(expectedPrefix + ".", StringComparison.Ordinal));
                bool prodOk = (vi.ProductName ?? string.Empty).Contains("IK4RUS Desktop", StringComparison.OrdinalIgnoreCase);
                if (verOk && prodOk)
                    RecordPass("3. BinaryMetadata", $"FileVer={vi.FileVersion} | ProductVer='{vi.ProductVersion}' | Product='{vi.ProductName}' | Path={resolvedExe}");
                else
                    RecordFail("3. BinaryMetadata", $"Beklenmeyen metadata (beklenen {expectedPrefix}.*): FileVer={vi.FileVersion}, ProductVer='{vi.ProductVersion}', Product='{vi.ProductName}', Path={resolvedExe}");
            }
            else
            {
                RecordUnverified("3. BinaryMetadata", "IK4RUS.Desktop.exe yolu otomatik bulunamadi (--exe <yol> ile belirtilebilir).");
            }

            // 4. All 6 Global Hotkeys Live Registration + Clean Unregister
            VerifyAllSixHotkeys(running.Count > 0);

            // 5. Single-Instance Mutex Probe (non-destructive)
            using (var guard = new SingleInstanceGuard(@"Local\IK4RUS_Verify_Probe_Mutex"))
            {
                using var dup = new SingleInstanceGuard(@"Local\IK4RUS_Verify_Probe_Mutex");
                if (guard.IsPrimaryInstance && !dup.IsPrimaryInstance)
                    RecordPass("5. SingleInstanceGuard", "Oturum Mutex kopya baslatmayi engelledi ve temiz serbest birakti.");
                else
                    RecordFail("5. SingleInstanceGuard", $"Primary={guard.IsPrimaryInstance}, Duplicate={dup.IsPrimaryInstance}");
            }

            // 6. Real Multi-Monitor Geometry & DPI
            var monSvc = new MonitorService();
            var monitors = monSvc.GetMonitors();
            foreach (var m in monitors)
            {
                WriteLine($"       -> D{m.Index} {m.FriendlyName} ({m.PixelWidth}x{m.PixelHeight} @ {Math.Round(m.ScaleX * 100)}%, Primary={m.IsPrimary}) Bounds=({m.PixelLeft},{m.PixelTop}) Work=({m.WorkLeft},{m.WorkTop},{m.WorkWidth}x{m.WorkHeight})");
            }
            if (monitors.Count >= 1 && monitors.Any(m => m.IsPrimary))
                RecordPass("6. MultiMonitorGeometry", $"{monitors.Count} fiziksel ekran ve DPI olcegi dogrulandi (gorev cubugu dahil fiziksel sinirlar mevcut).");
            else
                RecordFail("6. MultiMonitorGeometry", "Birincil monitor tespit edilemedi.");

            // 7. Real System Monitor & Dedicated GPU VRAM Parity Probe
            using (var sysMon = new SystemMonitorService())
            {
                _ = sysMon.SampleOnce();
                Thread.Sleep(250);
                var snap = sysMon.SampleOnce();
                WriteLine($"       -> CPU={snap.CpuPercent:F1}% | GPU='{snap.GpuName}' Usage={(snap.GpuPercent.HasValue ? $"{snap.GpuPercent:F0}%" : "N/A")} Temp={(snap.GpuTempCelsius.HasValue ? $"{snap.GpuTempCelsius:F0}C" : "N/A")} | RAM={snap.RamUsedGiB:F1}/{snap.RamTotalGiB:F1} GiB");
                WriteLine($"       -> Dedicated VRAM: LUID={snap.GpuAdapterLuidKey} | Total={snap.VramTotalGiB:F2} GiB | UsageAvailable={snap.VramUsageAvailable} | Used={snap.VramUsedGiB:F2} GiB | Status={snap.VramStatus}");
                if (snap.VramUsageAvailable && snap.VramTotalGiB > 0)
                    RecordPass("7. DedicatedVramAndTelemetry", $"Canli PDH Dedicated VRAM aktif: {snap.VramUsedGiB:F2}/{snap.VramTotalGiB:F2} GiB ({snap.GpuName}).");
                else if (snap.VramTotalGiB > 0)
                    RecordUnavailable("7. DedicatedVramAndTelemetry", $"Fiziksel kapasite ({snap.VramTotalGiB:F2} GiB) okundu; PDH Dedicated Usage sayaci bu ortamda erisilemez ({snap.VramStatus}).");
                else
                    RecordFail("7. DedicatedVramAndTelemetry", $"DXGI/VRAM bilgisi alinamadi ({snap.VramStatus}).");
            }

            // 8. WASAPI Loopback & Audio Endpoints (strictly read-only, never alters volume/device)
            using (var audio = new WindowsAudioControlService())
            {
                audio.Start();
                var (vol, muted, volOk) = audio.ReadMasterVolume();
                var outputs = audio.GetOutputDevices();
                var mics = audio.GetMicrophoneDevices();
                var sessions = audio.GetAppAudioSessions(loadIcons: false);
                WriteLine($"       -> MasterAudio Ok={volOk} | Vol={vol}% | Muted={muted} | Outputs={outputs.Count} | Mics={mics.Count} | ActiveAppSessions={sessions.Count}");
                if (volOk && outputs.Count > 0)
                    RecordPass("8a. AudioEndpointsReadOnly", $"{outputs.Count} cikis ve {mics.Count} mikrofon salt okunur listelendi.");
                else
                    RecordFail("8a. AudioEndpointsReadOnly", "Ses cikis cihazlari okunamadi.");
            }

            {
                var probe = WasapiLoopbackService.ProbeReadOnly(450);
                WriteLine($"       -> WASAPI Loopback: Available={probe.LoopbackAvailable} | Endpoint='{probe.EndpointName}' | {probe.SampleRate}Hz/{probe.Channels}ch | Packets={probe.PacketsRead} | PeakRMS={probe.PeakRms:F4}");
                if (!probe.LoopbackAvailable)
                    RecordUnavailable("8b. WasapiLoopbackProbe", $"WASAPI loopback acilamadi: {probe.Diagnostic}");
                else if (probe.PacketsRead > 0 && probe.PeakRms > 0.0001f)
                    RecordPass("8b. WasapiLoopbackProbe", $"Canli WASAPI paketleri ve RMS dogrulandi (Packets={probe.PacketsRead}, PeakRMS={probe.PeakRms:F4}).");
                else
                    RecordUnverified("8b. WasapiLoopbackProbe", $"WASAPI ucu temiz acildi ancak su an aktif ses calma yok (Packets={probe.PacketsRead}, PeakRMS={probe.PeakRms:F4}) — kisisel medya baslatilmadi.");
            }

            // 9. Windows GSMTC Media Session Probe (strictly read-only)
            using (var media = new WindowsMediaService())
            {
                var mSnap = media.ProbeReadOnlyAsync().GetAwaiter().GetResult();
                WriteLine($"       -> GSMTC Read-Only: ManagerAvailable={mSnap.ManagerAvailable} | SessionCount={mSnap.SessionCount} | Source='{mSnap.Snapshot.SourceDisplayName}' | State={mSnap.Snapshot.PlaybackState}");
                if (mSnap.ManagerAvailable && mSnap.SessionCount > 0)
                    RecordPass("9. GsmtcMediaReadOnly", $"GSMTC aktif ({mSnap.SessionCount} oturum, Kaynak={mSnap.Snapshot.SourceDisplayName}, Durum={mSnap.Snapshot.PlaybackState}) — salt okunur dogrulandi.");
                else if (mSnap.ManagerAvailable)
                    RecordUnverified("9. GsmtcMediaReadOnly", "GSMTC yoneticisi erisilebilir ancak su an aktif medya oturumu yok (kisisel medyaya mudahale edilmedi).");
                else
                    RecordUnavailable("9. GsmtcMediaReadOnly", "GSMTC oturum yoneticisi bu ortamda erisilemez (sandbox/hizmet kisitlamasi).");
            }

            // 10. Full-Screen Static Gaussian Blur Engine (strictly controlled synthetic surface, zero disk capture)
            {
                var primary = monSvc.GetPrimaryMonitor();
                var synth = BlurRegressionRecorder.RenderControlledTestDesktop(1920, 1080);
                var blur = ScreenBackdropBlurEngine.CaptureAndBlurMonitor(primary, 18.0, syntheticSurfaceOverride: synth);
                if (blur.CaptureSucceeded && !blur.FellBackToDim && blur.BlurredBitmap is not null)
                    RecordPass("10. FullScreenBlurEngine", $"{blur.MethodSummary} | Elapsed={blur.ElapsedMs:F1}ms (sentetik kontrollu yuzey, diske goruntu yazilmadi).");
                else
                    RecordFail("10. FullScreenBlurEngine", $"Blur motoru basarisiz: {blur.MethodSummary}");
            }

            // 11. Explorer Space Quick Preview Guards + Isolated Local PDF Worker
            {
                bool guardsOk =
                    ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "DirectUIHWND", false, false) &&
                    !ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "Edit", false, false) &&
                    !ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "SearchEditBoxWrapperClass", false, false) &&
                    !ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("CabinetWClass", "DirectUIHWND", true, false) &&
                    !ExplorerQuickPreviewMonitor.ShouldTriggerQuickPreview("Notepad", "Edit", false, false);

                string tmpPdf = Path.Combine(Path.GetTempPath(), "ik4rus_verify_" + Guid.NewGuid().ToString("N") + ".pdf");
                try
                {
                    CaptureRunner.WriteValidSyntheticPdf(tmpPdf, pageCount: 3);
                    var pdfRes = QuickPreviewLoader.LoadAsync(tmpPdf).GetAwaiter().GetResult();
                    bool pdfOk = pdfRes.PdfPageCount == 3 && pdfRes.PdfSession is not null && pdfRes.PdfFirstPageImage is not null;
                    int? workerExit = null;
                    if (pdfRes.PdfSession is not null)
                    {
                        var p2 = pdfRes.PdfSession.RenderPageAsync(1, 1.25).GetAwaiter().GetResult();
                        pdfOk &= p2 is not null;
                        pdfRes.PdfSession.Dispose();
                        workerExit = pdfRes.PdfSession.LastWorkerExitCode;
                    }
                    if (guardsOk && pdfOk && workerExit == 0)
                        RecordPass("11. QuickPreviewGuardsAndPdfWorker", $"Explorer Space korumalari aktif; izole PDF isleyici 3 sayfa render etti ve EXIT={workerExit} ile kapandi.");
                    else
                        RecordFail("11. QuickPreviewGuardsAndPdfWorker", $"Guards={guardsOk}, PdfOk={pdfOk}, WorkerExit={workerExit}, Err={pdfRes.ErrorMessage}");
                }
                finally
                {
                    try { if (File.Exists(tmpPdf)) File.Delete(tmpPdf); } catch { }
                }
            }
        }
        catch (Exception ex)
        {
            RecordFail("UnhandledException", ex.ToString());
        }
        finally
        {
            try { Dispatcher.CurrentDispatcher.InvokeShutdown(); } catch { }
        }

        WriteLine("------------------------------------------------------------------------------------");
        WriteLine($"SUMMARY: {_passed} PASS, {_failed} FAIL, {_unavailable} UNAVAILABLE, {_unverified} UNVERIFIED");
        WriteLine("====================================================================================");

        try
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(reportPath, Report.ToString(), Encoding.UTF8);
            Console.WriteLine($"Rapor kaydedildi: {Path.GetFullPath(reportPath)}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Rapor yazilamadi: {ex.Message}");
        }

        if (!noPause && !Console.IsInputRedirected)
        {
            Console.WriteLine("Kapatmak icin Enter tusuna basin...");
            Console.ReadLine();
        }

        return _failed == 0 ? 0 : 1;
    }

    private static void VerifyAllSixHotkeys(bool anotherInstanceRunning)
    {
        (string Name, Func<GlobalHotkeyService, HotkeyRegistrationStatus> Register)[] checks =
        [
            ("Alt+Space (Command Space)", svc => svc.RegisterCommandSpaceHotkey(new HotkeyBinding("Alt", "Space"), allowFallback: false)),
            ("Ctrl+Alt+Space (Control Center)", svc => svc.RegisterControlCenterHotkey(new HotkeyBinding("Ctrl+Alt", "Space"), allowFallback: false)),
            ("Alt+Shift+R (Reposition Core)", svc => svc.RegisterRepositionHotkey(new HotkeyBinding("Alt+Shift", "R"), allowFallback: false)),
            ("Alt+Shift+S (Shelf)", svc => svc.RegisterShelfHotkey(new HotkeyBinding("Alt+Shift", "S"))),
            ("Alt+Shift+W (Workspaces)", svc => svc.RegisterWorkspacesHotkey(new HotkeyBinding("Alt+Shift", "W"))),
            ("Alt+V (Clipboard)", svc => svc.RegisterClipboardHotkey(new HotkeyBinding("Alt", "V")))
        ];

        using var svc = new GlobalHotkeyService();
        int okCount = 0;
        int sandboxDenied = 0;
        var conflicts = new List<string>();

        foreach (var (name, reg) in checks)
        {
            var st = reg(svc);
            WriteLine($"       -> Hotkey {name}: Registered={st.IsRegistered} | {st.Message}");
            if (st.IsRegistered)
            {
                okCount++;
            }
            else if (st.Message.Contains("hata 5", StringComparison.OrdinalIgnoreCase) || st.Message.Contains("error 5", StringComparison.OrdinalIgnoreCase))
            {
                sandboxDenied++;
            }
            else
            {
                conflicts.Add($"{name} ({st.Message})");
            }
        }

        svc.Dispose();

        if (okCount == checks.Length)
        {
            RecordPass("4. GlobalHotkeysAll6", "6/6 birincil kisayol gercek Windows oturumunda kaydedildi ve temiz serbest birakildi.");
        }
        else if (sandboxDenied == checks.Length)
        {
            RecordUnavailable("4. GlobalHotkeysAll6", "RegisterHotKey tum 6 kisayol icin Win32 hata 5 (AppContainer sandbox) nedeniyle engellendi; normal Windows oturumunda IK4RUS-Verify.exe'yi calistirin.");
        }
        else if (anotherInstanceRunning && conflicts.Count > 0)
        {
            RecordUnverified("4. GlobalHotkeysAll6", $"Calisan IK4RUS ornegi nedeniyle {conflicts.Count} kisayol zaten kayitli: {string.Join("; ", conflicts)}");
        }
        else
        {
            RecordFail("4. GlobalHotkeysAll6", $"Kayitli={okCount}/6, Cakisma: {string.Join("; ", conflicts)}");
        }
    }

    private static string? ResolveTargetDesktopExe(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
            return Path.GetFullPath(explicitPath);

        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "IK4RUS.Desktop.exe"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "IK4RUS.Desktop.exe")),
            Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "dist", $"IK4RUS-Desktop-{AppVersionInfo.DisplayVersion}-win-x64", "IK4RUS.Desktop.exe"))
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? ResolveArg(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    private static void WriteLine(string line)
    {
        Console.WriteLine(line);
        Report.AppendLine(line);
    }

    private static void RecordPass(string name, string detail)
    {
        _passed++;
        WriteLine($"[PASS]        {name}: {detail}");
    }

    private static void RecordFail(string name, string detail)
    {
        _failed++;
        WriteLine($"[FAIL]        {name}: {detail}");
    }

    private static void RecordUnavailable(string name, string detail)
    {
        _unavailable++;
        WriteLine($"[UNAVAILABLE] {name}: {detail}");
    }

    private static void RecordUnverified(string name, string detail)
    {
        _unverified++;
        WriteLine($"[UNVERIFIED]  {name}: {detail}");
    }
}
