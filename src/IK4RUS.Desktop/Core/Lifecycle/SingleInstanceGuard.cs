using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Interop;
using IK4RUS.Desktop.Core.Win32;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Core.Lifecycle;

public sealed record VerifiedIk4rusProcess(
    int ProcessId,
    string ExecutablePath,
    string ProductName,
    string AssemblyVersion,
    Version ParsedVersion,
    string VersionLabel);

public sealed record LegacyShutdownReport(
    int ProcessId,
    string ExecutablePath,
    string VersionLabel,
    bool ExitedCleanly,
    string MethodUsed,
    string Detail);

public sealed record StartupEntryAudit(
    string Source,
    string Name,
    string TargetPath,
    string DetectedVersion,
    bool PointsToOlderVersion);

/// <summary>
/// Version-independent single-instance guard for IK4RUS Desktop (V0.2+ / V0.3.5).
/// - Uses a single version-independent session mutex (<see cref="DefaultMutexName"/>).
/// - Secondary launches notify the primary instance to open Command Space and exit immediately.
/// - Includes verified graceful shutdown of older IK4RUS Desktop versions (V0.1 / V0.1.5 / V0.2 / V0.2.5 / V0.3)
///   strictly checking executable path, assembly/file version, and product metadata so unrelated processes
///   are NEVER touched and NO process is ever force-killed.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    public const string DefaultMutexName = @"Local\IK4RUS_Desktop_SingleInstance";
    public const string ActivateMessageName = "IK4RUS_DESKTOP_ACTIVATE_EXISTING";
    public const string LegacyV02ActivateMessageName = "IK4RUS_DESKTOP_ACTIVATE_EXISTING_V02";
    public const string GracefulShutdownMessageName = "IK4RUS_DESKTOP_GRACEFUL_SHUTDOWN";
    public const string WorkspaceRestorePromptMessageName = "IK4RUS_DESKTOP_WORKSPACE_RESTORE_PROMPT";

    private Mutex? _mutex;
    private HwndSource? _listenerSource;
    private readonly uint _activateMessageId;
    private readonly uint _legacyV02ActivateMessageId;
    private readonly uint _gracefulShutdownMessageId;
    private readonly uint _workspaceRestorePromptMessageId;
    private bool _ownsMutex;
    private bool _disposed;

    public bool IsPrimaryInstance => _ownsMutex;
    public string MutexName { get; }

    public event Action? SecondaryLaunchReceived;
    public event Action? GracefulShutdownRequested;
    public event Action? WorkspaceRestorePromptReceived;

    public SingleInstanceGuard(string mutexName = DefaultMutexName)
    {
        MutexName = string.IsNullOrWhiteSpace(mutexName) ? DefaultMutexName : mutexName;
        _activateMessageId = NativeMethods.RegisterWindowMessage(ActivateMessageName);
        _legacyV02ActivateMessageId = NativeMethods.RegisterWindowMessage(LegacyV02ActivateMessageName);
        _gracefulShutdownMessageId = NativeMethods.RegisterWindowMessage(GracefulShutdownMessageName);
        _workspaceRestorePromptMessageId = NativeMethods.RegisterWindowMessage(WorkspaceRestorePromptMessageName);

        bool createdNew;
        try
        {
            _mutex = new Mutex(initiallyOwned: true, name: MutexName, createdNew: out createdNew);
        }
        catch
        {
            createdNew = true;
        }

        _ownsMutex = createdNew;
    }

    public void StartListening()
    {
        if (!_ownsMutex || _listenerSource is not null) return;

        var parameters = new HwndSourceParameters("IK4RUS_SingleInstanceListener")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _listenerSource = new HwndSource(parameters);
        _listenerSource.AddHook(WndProc);
    }

    public bool NotifyExistingInstance()
    {
        bool any = false;
        if (_activateMessageId != 0)
            any |= NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, _activateMessageId, new IntPtr(1), IntPtr.Zero);
        if (_legacyV02ActivateMessageId != 0)
            any |= NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, _legacyV02ActivateMessageId, new IntPtr(1), IntPtr.Zero);
        return any;
    }

    public bool NotifyExistingInstanceForWorkspaceRestorePrompt()
    {
        if (_workspaceRestorePromptMessageId == 0) return false;
        return NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, _workspaceRestorePromptMessageId, new IntPtr(1), IntPtr.Zero);
    }

    /// <summary>
    /// Enumerates ONLY verified IK4RUS Desktop processes (by exact executable filename, path,
    /// assembly/file version, and product metadata). Strictly excludes unrelated apps.
    /// </summary>
    public static List<VerifiedIk4rusProcess> DiscoverVerifiedRunningInstances(bool includeCurrent = false)
    {
        var results = new List<VerifiedIk4rusProcess>();
        int currentPid = Environment.ProcessId;

        foreach (var proc in Process.GetProcessesByName("IK4RUS.Desktop"))
        {
            try
            {
                if (!includeCurrent && proc.Id == currentPid) continue;
                string? exePath = TryQueryProcessPath((uint)proc.Id);
                if (string.IsNullOrWhiteSpace(exePath)) continue;

                if (!Path.GetFileName(exePath).Equals("IK4RUS.Desktop.exe", StringComparison.OrdinalIgnoreCase))
                    continue;

                string productName = string.Empty;
                string rawFileVer = string.Empty;
                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(exePath);
                    productName = (vi.ProductName ?? string.Empty).Trim();
                    rawFileVer = (vi.FileVersion ?? vi.ProductVersion ?? string.Empty).Trim();
                }
                catch { }

                bool verifiedIdentity =
                    productName.Equals("IK4RUS Desktop", StringComparison.OrdinalIgnoreCase) ||
                    (string.IsNullOrWhiteSpace(productName) && exePath.Contains("IK4RUS-Desktop", StringComparison.OrdinalIgnoreCase));

                if (!verifiedIdentity) continue;

                var (parsed, label) = ParseVersionFromMetadataOrPath(rawFileVer, exePath);
                string asmVer = string.IsNullOrWhiteSpace(rawFileVer) ? parsed.ToString() : rawFileVer;
                results.Add(new VerifiedIk4rusProcess(proc.Id, exePath, productName, asmVer, parsed, label));
            }
            catch
            {
                // Ignore exited/inaccessible processes without failing discovery
            }
            finally
            {
                proc.Dispose();
            }
        }

        return results;
    }

    /// <summary>
    /// Gracefully closes verified older IK4RUS Desktop processes (e.g. V0.1, V0.1.5, V0.2, V0.2.5, V0.3)
    /// using ONLY normal Windows application shutdown mechanisms (registered graceful message, WM_CLOSE, UI-thread WM_QUIT).
    /// NEVER force-kills (no Process.Kill / TerminateProcess) and NEVER touches unrelated processes.
    /// </summary>
    public static List<LegacyShutdownReport> ShutdownVerifiedOlderInstances(Version currentVersion, int waitPerProcessMs = 3500)
    {
        var reports = new List<LegacyShutdownReport>();
        var running = DiscoverVerifiedRunningInstances(includeCurrent: false);
        uint shutdownMsg = NativeMethods.RegisterWindowMessage(GracefulShutdownMessageName);

        foreach (var inst in running)
        {
            if (inst.ParsedVersion >= currentVersion)
                continue;

            reports.Add(TryGracefullyCloseSingleInstance(inst, shutdownMsg, waitPerProcessMs));
        }

        return reports;
    }

    /// <summary>
    /// Read-only audit of Windows Startup registry (HKCU Run), user Startup folder, and Desktop shortcuts
    /// to detect any stale shortcut referencing an older IK4RUS Desktop build.
    /// NEVER modifies registry or enables autostart!
    /// </summary>
    public static List<StartupEntryAudit> AuditStartupAndShortcuts(Version currentVersion)
    {
        var findings = new List<StartupEntryAudit>();

        // 1. HKCU\Software\Microsoft\Windows\CurrentVersion\Run (read-only)
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: false);
            if (key is not null)
            {
                foreach (string name in key.GetValueNames())
                {
                    string val = key.GetValue(name)?.ToString() ?? string.Empty;
                    if (!val.Contains("IK4RUS.Desktop", StringComparison.OrdinalIgnoreCase)) continue;
                    var (ver, label) = ParseVersionFromMetadataOrPath(null, val);
                    findings.Add(new StartupEntryAudit("HKCU\\Run", name, val, label, ver < currentVersion));
                }
            }
        }
        catch { }

        // 2. Startup folder & Desktop .lnk shortcuts (read-only)
        (string Source, string Dir)[] dirs =
        [
            ("StartupFolder", Environment.GetFolderPath(Environment.SpecialFolder.Startup)),
            ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))
        ];

        foreach (var (source, dir) in dirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (string lnk in Directory.EnumerateFiles(dir, "*.lnk"))
                {
                    var resolved = ShortcutResolver.Resolve(lnk);
                    string target = resolved?.TargetPath ?? string.Empty;
                    if (!target.Contains("IK4RUS.Desktop.exe", StringComparison.OrdinalIgnoreCase)) continue;

                    string rawVer = string.Empty;
                    try
                    {
                        if (File.Exists(target))
                            rawVer = FileVersionInfo.GetVersionInfo(target).FileVersion ?? string.Empty;
                    }
                    catch { }

                    var (ver, label) = ParseVersionFromMetadataOrPath(rawVer, target);
                    findings.Add(new StartupEntryAudit(source, Path.GetFileName(lnk), target, label, ver < currentVersion));
                }
            }
            catch { }
        }

        return findings;
    }

    private static LegacyShutdownReport TryGracefullyCloseSingleInstance(
        VerifiedIk4rusProcess inst,
        uint shutdownMsg,
        int waitTimeoutMs)
    {
        try
        {
            using var proc = Process.GetProcessById(inst.ProcessId);
            if (proc.HasExited)
            {
                return new LegacyShutdownReport(inst.ProcessId, inst.ExecutablePath, inst.VersionLabel, true, "AlreadyExited", "Process had already exited");
            }

            // Step 1: Send version-independent registered graceful shutdown message (handled by V0.2.5+)
            if (shutdownMsg != 0)
            {
                NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, shutdownMsg, new IntPtr(inst.ProcessId), IntPtr.Zero);
                if (proc.WaitForExit(500))
                {
                    return new LegacyShutdownReport(inst.ProcessId, inst.ExecutablePath, inst.VersionLabel, true, "RegisteredGracefulMessage", "Exited cleanly via IK4RUS graceful shutdown signal");
                }
            }

            // Step 2: Enumerate top-level windows owned by this verified PID and find its UI thread
            var ownedWindows = new List<IntPtr>();
            uint uiThreadId = 0;
            NativeMethods.EnumWindows((hwnd, _) =>
            {
                uint tid = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid == (uint)inst.ProcessId)
                {
                    ownedWindows.Add(hwnd);
                    var sb = new StringBuilder(128);
                    NativeMethods.GetWindowText(hwnd, sb, sb.Capacity);
                    string title = sb.ToString();
                    if (uiThreadId == 0 || title.Contains("IK4RUS", StringComparison.OrdinalIgnoreCase))
                    {
                        uiThreadId = tid;
                    }
                }
                return true;
            }, IntPtr.Zero);

            // Step 2a: Post standard WM_CLOSE to owned IK4RUS windows + CloseMainWindow
            try { proc.CloseMainWindow(); } catch { }
            foreach (var hwnd in ownedWindows)
            {
                NativeMethods.PostMessage(hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }

            if (proc.WaitForExit(650))
            {
                return new LegacyShutdownReport(inst.ProcessId, inst.ExecutablePath, inst.VersionLabel, true, "WM_CLOSE", "Exited cleanly via WM_CLOSE");
            }

            // Step 2b: V0.1/V0.1.5/V0.2 use WPF ShutdownMode=OnExplicitShutdown with tray icon,
            // so closing windows alone keeps the message pump alive. Posting WM_QUIT to the WPF UI thread
            // cleanly exits Dispatcher.Run() and executes Application.OnExit() (unregistering hotkeys & tray icon).
            if (uiThreadId != 0)
            {
                bool postedQuit = NativeMethods.PostThreadMessage(uiThreadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                if (postedQuit && proc.WaitForExit(Math.Max(600, waitTimeoutMs - 1150)))
                {
                    return new LegacyShutdownReport(inst.ProcessId, inst.ExecutablePath, inst.VersionLabel, true, "UIThread_WM_QUIT", "Exited cleanly via WPF UI message loop WM_QUIT (OnExit ran)");
                }
            }

            return new LegacyShutdownReport(
                inst.ProcessId,
                inst.ExecutablePath,
                inst.VersionLabel,
                ExitedCleanly: proc.HasExited,
                MethodUsed: "NormalCloseAttempted",
                Detail: proc.HasExited
                    ? "Exited cleanly"
                    : $"Eski sürüm ({inst.VersionLabel}, PID {inst.ProcessId}) normal kapatma çağrısına yanıt vermedi; zorla sonlandırma uygulanmadı. Lütfen sistem tepsisinden eski IK4RUS simgesini kapatın.");
        }
        catch (ArgumentException)
        {
            return new LegacyShutdownReport(inst.ProcessId, inst.ExecutablePath, inst.VersionLabel, true, "AlreadyExited", "Process exited before close");
        }
        catch (Exception ex)
        {
            return new LegacyShutdownReport(inst.ProcessId, inst.ExecutablePath, inst.VersionLabel, false, "Error", $"Normal shutdown failed: {ex.Message}");
        }
    }

    public static (Version Parsed, string Label) ParseVersionFromMetadataOrPath(string? rawVersion, string? exePath)
    {
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            var m = Regex.Match(exePath, @"V(?<v>\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
            if (m.Success && Version.TryParse(NormalizeVersionString(m.Groups["v"].Value), out var pathVer))
            {
                return (pathVer, "V" + m.Groups["v"].Value);
            }
        }

        if (!string.IsNullOrWhiteSpace(rawVersion))
        {
            string clean = rawVersion.Split('+')[0].Split('-')[0].Trim();
            if (Version.TryParse(NormalizeVersionString(clean), out var metaVer))
            {
                return (metaVer, $"V{metaVer.Major}.{metaVer.Minor}{(metaVer.Build > 0 ? "." + metaVer.Build : string.Empty)}");
            }
        }

        return (new Version(0, 0, 0), "Unknown");
    }

    private static string NormalizeVersionString(string s)
    {
        var parts = s.Split('.');
        if (parts.Length == 2) return $"{parts[0]}.{parts[1]}.0";
        if (parts.Length >= 3) return $"{parts[0]}.{parts[1]}.{parts[2]}";
        return s;
    }

    private static string? TryQueryProcessPath(uint pid)
    {
        IntPtr h = NativeMethods.OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(512);
            uint size = (uint)sb.Capacity;
            return NativeMethods.QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, (int)size) : null;
        }
        finally
        {
            NativeMethods.CloseHandle(h);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        uint umsg = (uint)msg;
        if ((_activateMessageId != 0 && umsg == _activateMessageId) ||
            (_legacyV02ActivateMessageId != 0 && umsg == _legacyV02ActivateMessageId))
        {
            handled = true;
            SecondaryLaunchReceived?.Invoke();
        }
        else if (_gracefulShutdownMessageId != 0 && umsg == _gracefulShutdownMessageId)
        {
            int targetPid = wParam.ToInt32();
            if (targetPid == 0 || targetPid == Environment.ProcessId)
            {
                handled = true;
                GracefulShutdownRequested?.Invoke();
            }
        }
        else if (_workspaceRestorePromptMessageId != 0 && umsg == _workspaceRestorePromptMessageId)
        {
            handled = true;
            WorkspaceRestorePromptReceived?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_listenerSource is not null)
        {
            _listenerSource.RemoveHook(WndProc);
            _listenerSource.Dispose();
            _listenerSource = null;
        }

        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try { _mutex.ReleaseMutex(); } catch { }
            }
            _mutex.Dispose();
            _mutex = null;
            _ownsMutex = false;
        }
    }
}
