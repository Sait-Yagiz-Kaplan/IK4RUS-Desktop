using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Core.Windows;

public enum TrackedWindowState
{
    Normal,
    Minimized,
    Maximized
}

public sealed record TrackedWindowInfo(
    IntPtr Hwnd,
    uint ProcessId,
    string ProcessName,
    string ExecutablePath,
    string WindowClass,
    string Title,
    string MonitorDeviceName,
    string MonitorLabel,
    int MonitorIndex,
    TrackedWindowState WindowState,
    bool IsActive,
    bool IsProtectedContent,
    int Left,
    int Top,
    int Width,
    int Height,
    DateTime LastActivatedUtc,
    long MruSequence,
    ImageSource? SyntheticPreview = null)
{
    public string AppKey => !string.IsNullOrWhiteSpace(ExecutablePath)
        ? ExecutablePath.ToLowerInvariant()
        : ProcessName.ToLowerInvariant();

    public string DisplayAppName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ProcessName))
                return char.ToUpperInvariant(ProcessName[0]) + ProcessName[1..];
            if (!string.IsNullOrWhiteSpace(ExecutablePath))
                return Path.GetFileNameWithoutExtension(ExecutablePath);
            return "Window";
        }
    }
}

public sealed record TrackedWindowGroup(
    string GroupKey,
    string DisplayTitle,
    int WindowCount,
    IReadOnlyList<TrackedWindowInfo> Windows);

public interface IWindowTrackerBackend : IDisposable
{
    bool SupportsRealDwmThumbnails { get; }
    IReadOnlyList<TrackedWindowInfo> EnumerateWindows(IReadOnlyList<MonitorInfoModel> monitors, IReadOnlyDictionary<IntPtr, (DateTime Utc, long Seq)> mruLookup);
    IntPtr GetForegroundWindowHandle();
    bool IsWindowAlive(IntPtr hwnd);
    bool TryGetWindowRect(IntPtr hwnd, out int left, out int top, out int width, out int height);
    bool ActivateWindow(IntPtr hwnd);
    bool MinimizeWindow(IntPtr hwnd);
    bool ToggleMaximizeWindow(IntPtr hwnd);
    bool MoveWindowToMonitor(IntPtr hwnd, MonitorInfoModel targetMonitor);
    bool RequestCloseWindow(IntPtr hwnd);
    bool LaunchWithFiles(string executablePath, IReadOnlyList<string> filePaths);
    void StartEventHook(Action<IntPtr, uint> onWinEvent);
    void StopEventHook();
}

/// <summary>
/// Documented Win32 backend for shared HWND tracking (App Switcher 2.0, IK4RUS Dock, Universal PiP).
/// Filters cloaked UWP/shell windows, tool windows, and own IK4RUS helper surfaces; inspects
/// GetWindowDisplayAffinity so protected DRM windows are honestly marked and never captured.
/// Never disables Windows Alt+Tab, never kills Explorer/taskbar, never force-terminates apps.
/// </summary>
public sealed class Win32WindowTrackerBackend : IWindowTrackerBackend
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_CREATE = 0x8000;
    private const uint EVENT_OBJECT_DESTROY = 0x8001;
    private const uint EVENT_OBJECT_SHOW = 0x8002;
    private const uint EVENT_OBJECT_HIDE = 0x8003;
    private const uint EVENT_OBJECT_NAMECHANGE = 0x800C;
    private const uint EVENT_OBJECT_CLOAKED = 0x8017;
    private const uint EVENT_OBJECT_UNCLOAKED = 0x8018;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    private const uint GA_ROOTOWNER = 3;
    private const uint GW_OWNER = 4;
    private const int GWL_STYLE = -16;
    private const int WS_DISABLED = 0x08000000;
    private const int WS_EX_APPWINDOW = 0x00040000;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint WDA_NONE = 0x00000000;

    private const int SW_MINIMIZE = 6;
    private const int SW_MAXIMIZE = 3;
    private const int SW_RESTORE = 9;

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetLastActivePopup(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowDisplayAffinity(IntPtr hWnd, out uint pdwAffinity);

    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly List<IntPtr> _hooks = [];
    private WinEventDelegate? _hookDelegate;
    private Action<IntPtr, uint>? _callback;
    private bool _disposed;

    public bool SupportsRealDwmThumbnails => true;

    public void StartEventHook(Action<IntPtr, uint> onWinEvent)
    {
        StopEventHook();
        _callback = onWinEvent;
        _hookDelegate = OnWinEventReceived;

        TryInstallHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
        TryInstallHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        TryInstallHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_HIDE);
        TryInstallHook(EVENT_OBJECT_NAMECHANGE, EVENT_OBJECT_NAMECHANGE);
        TryInstallHook(EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED);
    }

    private void TryInstallHook(uint min, uint max)
    {
        if (_hookDelegate is null) return;
        IntPtr h = SetWinEventHook(min, max, IntPtr.Zero, _hookDelegate, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (h != IntPtr.Zero) _hooks.Add(h);
    }

    private void OnWinEventReceived(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (hwnd == IntPtr.Zero || idObject != 0 || idChild != 0) return;
        _callback?.Invoke(hwnd, eventType);
    }

    public void StopEventHook()
    {
        foreach (var h in _hooks)
        {
            try { UnhookWinEvent(h); } catch { }
        }
        _hooks.Clear();
        _hookDelegate = null;
        _callback = null;
    }

    public IntPtr GetForegroundWindowHandle() => NativeMethods.GetForegroundWindow();

    public bool IsWindowAlive(IntPtr hwnd) => hwnd != IntPtr.Zero && NativeMethods.IsWindow(hwnd);

    public bool TryGetWindowRect(IntPtr hwnd, out int left, out int top, out int width, out int height)
    {
        left = top = width = height = 0;
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return false;

        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
                out NativeMethods.RECT dwmRect, Marshal.SizeOf<NativeMethods.RECT>()) == 0 &&
            dwmRect.Width > 0 && dwmRect.Height > 0)
        {
            left = dwmRect.Left;
            top = dwmRect.Top;
            width = dwmRect.Width;
            height = dwmRect.Height;
            return true;
        }

        if (!NativeMethods.GetWindowRect(hwnd, out var rect)) return false;
        left = rect.Left;
        top = rect.Top;
        width = rect.Width;
        height = rect.Height;
        return width > 0 && height > 0;
    }

    public IReadOnlyList<TrackedWindowInfo> EnumerateWindows(
        IReadOnlyList<MonitorInfoModel> monitors,
        IReadOnlyDictionary<IntPtr, (DateTime Utc, long Seq)> mruLookup)
    {
        var list = new List<TrackedWindowInfo>(32);
        IntPtr fg = NativeMethods.GetForegroundWindow();
        var titleBuf = new StringBuilder(512);
        var classBuf = new StringBuilder(256);

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!IsEligibleTopLevelWindow(hwnd, classBuf, titleBuf, out string title, out string winClass))
                return true;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == _ownPid) return true;

            string exePath = QueryProcessPath(pid);
            string procName = !string.IsNullOrWhiteSpace(exePath)
                ? Path.GetFileNameWithoutExtension(exePath)
                : TryGetProcessName(pid);

            NativeMethods.GetWindowRect(hwnd, out var rect);
            bool minimized = IsIconic(hwnd);
            bool maximized = !minimized && IsZoomed(hwnd);
            var state = minimized
                ? TrackedWindowState.Minimized
                : maximized ? TrackedWindowState.Maximized : TrackedWindowState.Normal;

            var mon = ResolveMonitorForWindow(hwnd, rect, monitors);
            int monIndex = mon is not null ? monitors.ToList().FindIndex(m => m.DeviceName == mon.DeviceName) : 0;
            if (monIndex < 0) monIndex = 0;

            bool isProtected = false;
            try
            {
                // Fail closed: if display affinity cannot be verified on an eligible window, treat as protected.
                if (!GetWindowDisplayAffinity(hwnd, out uint affinity) || affinity != WDA_NONE)
                    isProtected = true;
            }
            catch
            {
                isProtected = true;
            }

            var mru = mruLookup.TryGetValue(hwnd, out var pair)
                ? pair
                : (Utc: DateTime.MinValue, Seq: 0L);

            list.Add(new TrackedWindowInfo(
                Hwnd: hwnd,
                ProcessId: pid,
                ProcessName: procName,
                ExecutablePath: exePath,
                WindowClass: winClass,
                Title: title,
                MonitorDeviceName: mon?.DeviceName ?? @"\\.\DISPLAY1",
                MonitorLabel: mon is not null ? $"{mon.ShortTag} · {mon.ShortDisplayName}" : $"Display {monIndex + 1}",
                MonitorIndex: monIndex,
                WindowState: state,
                IsActive: hwnd == fg,
                IsProtectedContent: isProtected,
                Left: rect.Left,
                Top: rect.Top,
                Width: Math.Max(0, rect.Width),
                Height: Math.Max(0, rect.Height),
                LastActivatedUtc: mru.Utc,
                MruSequence: mru.Seq));
            return true;
        }, IntPtr.Zero);

        return list;
    }

    private static bool IsEligibleTopLevelWindow(
        IntPtr hwnd, StringBuilder classBuf, StringBuilder titleBuf,
        out string title, out string winClass)
    {
        title = string.Empty;
        winClass = string.Empty;
        if (!NativeMethods.IsWindowVisible(hwnd)) return false;

        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        int style = NativeMethods.GetWindowLong(hwnd, GWL_STYLE);
        if ((style & WS_DISABLED) != 0) return false;
        if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return false;
        if ((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0 && (exStyle & WS_EX_APPWINDOW) == 0) return false;

        // Standard Alt-Tab eligibility: owned windows are excluded unless WS_EX_APPWINDOW
        if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero && (exStyle & WS_EX_APPWINDOW) == 0)
            return false;

        // Exclude UWP/virtual-desktop cloaked windows
        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 &&
            cloaked != 0)
            return false;

        // Exclude invisible root owner popups
        IntPtr rootOwner = GetAncestor(hwnd, GA_ROOTOWNER);
        if (rootOwner != IntPtr.Zero && rootOwner != hwnd)
        {
            IntPtr lastPopup = GetLastActivePopup(rootOwner);
            if (lastPopup != hwnd && NativeMethods.IsWindowVisible(lastPopup))
                return false;
        }

        titleBuf.Clear();
        int tLen = NativeMethods.GetWindowText(hwnd, titleBuf, titleBuf.Capacity);
        if (tLen <= 0) return false;
        title = titleBuf.ToString().Trim();
        if (string.IsNullOrWhiteSpace(title)) return false;

        classBuf.Clear();
        _ = NativeMethods.GetClassName(hwnd, classBuf, classBuf.Capacity);
        winClass = classBuf.ToString();

        // Filter known Windows shell host chrome
        if (winClass is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "EdgeUiInputTopWndClass")
            return false;

        return true;
    }

    private static MonitorInfoModel? ResolveMonitorForWindow(IntPtr hwnd, NativeMethods.RECT rect, IReadOnlyList<MonitorInfoModel> monitors)
    {
        if (monitors.Count == 0) return null;
        IntPtr hMon = MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (hMon != IntPtr.Zero)
        {
            var mi = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
            if (NativeMethods.GetMonitorInfo(hMon, ref mi))
            {
                var matched = monitors.FirstOrDefault(m =>
                    string.Equals(m.DeviceName, mi.szDevice, StringComparison.OrdinalIgnoreCase));
                if (matched is not null) return matched;
            }
        }
        int cx = rect.Left + rect.Width / 2;
        int cy = rect.Top + rect.Height / 2;
        return monitors.FirstOrDefault(m =>
            cx >= m.PixelLeft && cx < m.PixelLeft + m.PixelWidth &&
            cy >= m.PixelTop && cy < m.PixelTop + m.PixelHeight) ?? monitors[0];
    }

    private static string QueryProcessPath(uint pid)
    {
        IntPtr h = NativeMethods.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return string.Empty;
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return NativeMethods.QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : string.Empty;
        }
        finally
        {
            NativeMethods.CloseHandle(h);
        }
    }

    private static string TryGetProcessName(uint pid)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch { return string.Empty; }
    }

    public bool ActivateWindow(IntPtr hwnd)
    {
        if (!IsWindowAlive(hwnd)) return false;
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        return NativeMethods.SetForegroundWindow(hwnd);
    }

    public bool MinimizeWindow(IntPtr hwnd)
    {
        if (!IsWindowAlive(hwnd)) return false;
        return ShowWindow(hwnd, SW_MINIMIZE);
    }

    public bool ToggleMaximizeWindow(IntPtr hwnd)
    {
        if (!IsWindowAlive(hwnd)) return false;
        bool wasMax = IsZoomed(hwnd);
        return ShowWindow(hwnd, wasMax ? SW_RESTORE : SW_MAXIMIZE);
    }

    public bool MoveWindowToMonitor(IntPtr hwnd, MonitorInfoModel targetMonitor)
    {
        if (!IsWindowAlive(hwnd)) return false;
        bool wasMaximized = IsZoomed(hwnd);
        bool wasMinimized = IsIconic(hwnd);
        if (wasMaximized || wasMinimized) ShowWindow(hwnd, SW_RESTORE);

        if (!NativeMethods.GetWindowRect(hwnd, out var rect)) return false;
        int w = Math.Clamp(rect.Width, 320, Math.Max(320, targetMonitor.WorkWidth - 40));
        int h = Math.Clamp(rect.Height, 240, Math.Max(240, targetMonitor.WorkHeight - 40));
        int x = targetMonitor.WorkLeft + Math.Max(0, (targetMonitor.WorkWidth - w) / 2);
        int y = targetMonitor.WorkTop + Math.Max(0, (targetMonitor.WorkHeight - h) / 2);

        NativeMethods.MoveWindowPhysicalPixels(hwnd, x, y, w, h, resize: true, activate: true);
        if (wasMaximized) ShowWindow(hwnd, SW_MAXIMIZE);
        NativeMethods.SetForegroundWindow(hwnd);
        return true;
    }

    public bool RequestCloseWindow(IntPtr hwnd)
    {
        if (!IsWindowAlive(hwnd)) return false;
        return NativeMethods.PostMessage(hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    public bool LaunchWithFiles(string executablePath, IReadOnlyList<string> filePaths)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return false;
        if (!File.Exists(executablePath) && !Directory.Exists(executablePath)) return false;

        var validFiles = filePaths
            .Where(p => !string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p)))
            .ToList();

        try
        {
            if (Directory.Exists(executablePath))
            {
                // Target is a folder; open folder cleanly (never moves/deletes dropped files)
                Process.Start(new ProcessStartInfo(executablePath) { UseShellExecute = true });
                return true;
            }

            string resolvedExe = executablePath;
            string extraArgs = string.Empty;
            if (executablePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var sc = ShortcutResolver.Resolve(executablePath);
                if (sc is not null && !string.IsNullOrWhiteSpace(sc.TargetPath) && File.Exists(sc.TargetPath))
                {
                    resolvedExe = sc.TargetPath;
                    extraArgs = sc.Arguments ?? string.Empty;
                }
            }

            if (validFiles.Count == 0)
            {
                Process.Start(new ProcessStartInfo(resolvedExe)
                {
                    Arguments = extraArgs,
                    UseShellExecute = true
                });
                return true;
            }

            var psi = new ProcessStartInfo(resolvedExe) { UseShellExecute = false };
            if (!string.IsNullOrWhiteSpace(extraArgs))
                psi.ArgumentList.Add(extraArgs);
            foreach (string f in validFiles)
                psi.ArgumentList.Add(f);
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopEventHook();
    }
}

/// <summary>
/// Shared centralized HWND / Window Tracker service (`Ik4rusServiceHub.WindowTracker`).
/// Feeds App Switcher 2.0, IK4RUS Standalone Dock, and Universal PiP from one event-driven source
/// with MRU tracking, monitor grouping, Turkish-aware search, and clean disposal.
/// Zero polling when no subscribers are attached.
/// </summary>
public sealed class WindowTrackerService : IIk4rusService
{
    private readonly MonitorService _monitorService;
    private readonly IWindowTrackerBackend _backend;
    private readonly bool _ownsBackend;
    private readonly object _gate = new();
    private readonly Dictionary<IntPtr, (DateTime Utc, long Seq)> _mru = new();
    private readonly List<TrackedWindowInfo> _snapshot = [];
    private long _mruCounter;
    private int _subscriberCount;
    private long _faultCount;
    private bool _hookActive;
    private bool _paused;
    private bool _disposed;
    private DateTime _lastRefreshUtc = DateTime.MinValue;
    private string? _lastError;

    public string ServiceId => "window-tracker";
    public ServiceLifecycleState State => _disposed
        ? ServiceLifecycleState.Disposed
        : _paused
            ? ServiceLifecycleState.Paused
            : _hookActive
                ? ServiceLifecycleState.Running
                : ServiceLifecycleState.Stopped;
    public int ActiveSubscriberCount { get { lock (_gate) return _subscriberCount; } }
    public long FaultCount => Interlocked.Read(ref _faultCount);
    public string? LastError => _lastError;
    public bool IsRunning => _hookActive && !_disposed && !_paused;
    public bool SupportsRealDwmThumbnails => _backend.SupportsRealDwmThumbnails;

    public void Start()
    {
        if (_disposed) return;
        _paused = false;
        lock (_gate)
        {
            if (_hookActive) return;
            _hookActive = true;
        }
        try { _backend.StartEventHook(OnBackendWinEvent); }
        catch (Exception ex) { _lastError = ex.Message; Interlocked.Increment(ref _faultCount); }
    }

    public void Stop()
    {
        bool shouldStop;
        lock (_gate)
        {
            shouldStop = _hookActive;
            _hookActive = false;
        }
        if (shouldStop)
        {
            try { _backend.StopEventHook(); } catch { }
        }
    }

    public void Pause() => _paused = true;
    public void Resume() => _paused = false;

    public event Action<IReadOnlyList<TrackedWindowInfo>>? WindowsChanged;
    public event Action<IntPtr>? WindowClosed;
    public event Action<IntPtr>? ForegroundChanged;

    public WindowTrackerService(
        MonitorService monitorService,
        IWindowTrackerBackend? backend = null,
        bool ownsBackend = true)
    {
        _monitorService = monitorService;
        _backend = backend ?? new Win32WindowTrackerBackend();
        _ownsBackend = backend is null || ownsBackend;
    }

    public IDisposable Subscribe(Action<IReadOnlyList<TrackedWindowInfo>> handler)
    {
        WindowsChanged += handler;
        bool shouldStart = false;
        lock (_gate)
        {
            _subscriberCount++;
            if (_subscriberCount == 1 && !_hookActive && !_disposed)
            {
                _hookActive = true;
                shouldStart = true;
            }
        }
        if (shouldStart)
        {
            try { _backend.StartEventHook(OnBackendWinEvent); }
            catch (Exception ex) { _lastError = ex.Message; }
        }
        return new Subscription(() =>
        {
            WindowsChanged -= handler;
            bool shouldStop = false;
            lock (_gate)
            {
                _subscriberCount = Math.Max(0, _subscriberCount - 1);
                if (_subscriberCount == 0 && _hookActive)
                {
                    _hookActive = false;
                    shouldStop = true;
                }
            }
            if (shouldStop)
            {
                try { _backend.StopEventHook(); } catch { }
            }
        });
    }

    private void OnBackendWinEvent(IntPtr hwnd, uint eventType)
    {
        if (_disposed) return;
        const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        const uint EVENT_OBJECT_DESTROY = 0x8001;

        if (eventType == EVENT_SYSTEM_FOREGROUND && hwnd != IntPtr.Zero)
        {
            RecordActivation(hwnd);
            ForegroundChanged?.Invoke(hwnd);
        }
        else if (eventType == EVENT_OBJECT_DESTROY && hwnd != IntPtr.Zero)
        {
            lock (_gate) _mru.Remove(hwnd);
            WindowClosed?.Invoke(hwnd);
        }

        // Throttle bursts cleanly (60ms coalesce)
        if ((DateTime.UtcNow - _lastRefreshUtc).TotalMilliseconds >= 60)
            RefreshSnapshot();
    }

    public void RecordActivation(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        lock (_gate)
        {
            _mru[hwnd] = (DateTime.UtcNow, ++_mruCounter);
        }
    }

    public IReadOnlyList<TrackedWindowInfo> GetCachedSnapshot()
    {
        lock (_gate) return _snapshot.ToList();
    }

    public IReadOnlyList<TrackedWindowInfo> RefreshSnapshot()
    {
        if (_disposed) return [];
        var monitors = _monitorService.GetMonitors();
        IntPtr fg = _backend.GetForegroundWindowHandle();
        if (fg != IntPtr.Zero)
            RecordActivation(fg);

        Dictionary<IntPtr, (DateTime Utc, long Seq)> mruCopy;
        lock (_gate) mruCopy = new Dictionary<IntPtr, (DateTime, long)>(_mru);

        IReadOnlyList<TrackedWindowInfo> raw;
        try
        {
            raw = _backend.EnumerateWindows(monitors, mruCopy);
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            return GetCachedSnapshot();
        }

        var ordered = raw
            .OrderByDescending(w => w.IsActive)
            .ThenByDescending(w => w.MruSequence)
            .ThenByDescending(w => w.LastActivatedUtc)
            .ThenBy(w => w.DisplayAppName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(w => w.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        List<IntPtr> closedHwnds;
        lock (_gate)
        {
            var aliveSet = new HashSet<IntPtr>(ordered.Select(w => w.Hwnd));
            closedHwnds = _snapshot.Where(prev => !aliveSet.Contains(prev.Hwnd)).Select(prev => prev.Hwnd).ToList();
            foreach (var gone in closedHwnds) _mru.Remove(gone);

            _snapshot.Clear();
            _snapshot.AddRange(ordered);
            _lastRefreshUtc = DateTime.UtcNow;
        }

        foreach (var gone in closedHwnds)
            WindowClosed?.Invoke(gone);

        WindowsChanged?.Invoke(ordered);
        return ordered;
    }

    public IReadOnlyList<TrackedWindowInfo> Query(string? searchText, string? monitorDeviceFilter = null)
    {
        var items = GetCachedSnapshot();
        if (items.Count == 0) items = RefreshSnapshot();
        return FilterAndSort(items, searchText, monitorDeviceFilter);
    }

    public static IReadOnlyList<TrackedWindowInfo> FilterAndSort(
        IReadOnlyList<TrackedWindowInfo> source,
        string? searchText,
        string? monitorDeviceFilter = null)
    {
        IEnumerable<TrackedWindowInfo> q = source;
        if (!string.IsNullOrWhiteSpace(monitorDeviceFilter))
        {
            q = q.Where(w => string.Equals(w.MonitorDeviceName, monitorDeviceFilter, StringComparison.OrdinalIgnoreCase));
        }

        string needle = LocalizationService.FoldTurkish(searchText?.Trim() ?? string.Empty);
        if (string.IsNullOrEmpty(needle))
        {
            return q
                .OrderByDescending(w => w.IsActive)
                .ThenByDescending(w => w.MruSequence)
                .ThenByDescending(w => w.LastActivatedUtc)
                .ToList();
        }

        return q
            .Select(w => (Window: w, Score: ScoreMatch(w, needle)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Window.MruSequence)
            .Select(x => x.Window)
            .ToList();
    }

    private static int ScoreMatch(TrackedWindowInfo w, string foldedNeedle)
    {
        string title = LocalizationService.FoldTurkish(w.Title);
        string app = LocalizationService.FoldTurkish(w.DisplayAppName);
        string proc = LocalizationService.FoldTurkish(w.ProcessName);
        string mon = LocalizationService.FoldTurkish(w.MonitorLabel);

        if (app.StartsWith(foldedNeedle, StringComparison.Ordinal)) return 120;
        if (title.StartsWith(foldedNeedle, StringComparison.Ordinal)) return 110;
        if (app.Contains(foldedNeedle, StringComparison.Ordinal)) return 95;
        if (proc.Contains(foldedNeedle, StringComparison.Ordinal)) return 90;
        if (title.Contains(foldedNeedle, StringComparison.Ordinal)) return 80;
        if (mon.Contains(foldedNeedle, StringComparison.Ordinal)) return 55;
        return 0;
    }

    public static IReadOnlyList<TrackedWindowGroup> GroupByMonitor(IReadOnlyList<TrackedWindowInfo> windows)
    {
        return windows
            .GroupBy(w => w.MonitorDeviceName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Min(w => w.MonitorIndex))
            .Select(g =>
            {
                var items = g.ToList();
                string label = items[0].MonitorLabel;
                return new TrackedWindowGroup(g.Key, label, items.Count, items);
            })
            .ToList();
    }

    public static IReadOnlyList<TrackedWindowGroup> GroupByApp(IReadOnlyList<TrackedWindowInfo> windows)
    {
        return windows
            .GroupBy(w => w.AppKey, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var items = g.OrderByDescending(w => w.IsActive).ThenByDescending(w => w.MruSequence).ToList();
                return new TrackedWindowGroup(g.Key, items[0].DisplayAppName, items.Count, items);
            })
            .OrderByDescending(g => g.Windows.Max(w => w.MruSequence))
            .ToList();
    }

    public IReadOnlyList<TrackedWindowInfo> GetWindowsForApp(string processNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(processNameOrPath)) return [];
        string key = Path.GetFileNameWithoutExtension(processNameOrPath).Trim();
        var items = GetCachedSnapshot();
        return items.Where(w =>
            string.Equals(w.ExecutablePath, processNameOrPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(w.ProcessName, key, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(w.DisplayAppName, key, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public bool IsWindowAlive(IntPtr hwnd) => _backend.IsWindowAlive(hwnd);

    public bool TryGetWindowRect(IntPtr hwnd, out int left, out int top, out int width, out int height) =>
        _backend.TryGetWindowRect(hwnd, out left, out top, out width, out height);

    public bool ActivateWindow(IntPtr hwnd)
    {
        bool ok = _backend.ActivateWindow(hwnd);
        if (ok)
        {
            RecordActivation(hwnd);
            RefreshSnapshot();
        }
        return ok;
    }

    public bool MinimizeWindow(IntPtr hwnd)
    {
        bool ok = _backend.MinimizeWindow(hwnd);
        if (ok) RefreshSnapshot();
        return ok;
    }

    public bool ToggleMaximizeWindow(IntPtr hwnd)
    {
        bool ok = _backend.ToggleMaximizeWindow(hwnd);
        if (ok) RefreshSnapshot();
        return ok;
    }

    public bool MoveWindowToMonitor(IntPtr hwnd, MonitorInfoModel targetMonitor)
    {
        bool ok = _backend.MoveWindowToMonitor(hwnd, targetMonitor);
        if (ok)
        {
            RecordActivation(hwnd);
            RefreshSnapshot();
        }
        return ok;
    }

    public bool MoveWindowToNextMonitor(IntPtr hwnd)
    {
        var monitors = _monitorService.GetMonitors();
        if (monitors.Count <= 1) return false;
        var current = GetCachedSnapshot().FirstOrDefault(w => w.Hwnd == hwnd);
        int curIdx = current?.MonitorIndex ?? 0;
        var next = monitors[(curIdx + 1) % monitors.Count];
        return MoveWindowToMonitor(hwnd, next);
    }

    public bool RequestCloseWindow(IntPtr hwnd)
    {
        bool ok = _backend.RequestCloseWindow(hwnd);
        if (ok) RefreshSnapshot();
        return ok;
    }

    public bool LaunchWithFiles(string executablePath, IReadOnlyList<string> filePaths) =>
        _backend.LaunchWithFiles(executablePath, filePaths);

    public ServiceHealthSnapshot GetHealthSnapshot()
    {
        int subs;
        lock (_gate) subs = _subscriberCount;
        return new ServiceHealthSnapshot(
            ServiceId,
            State,
            subs,
            FaultCount,
            _lastError,
            _lastRefreshUtc == DateTime.MinValue ? null : _lastRefreshUtc);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hookActive = false;
        try { _backend.StopEventHook(); } catch { }
        if (_ownsBackend)
        {
            try { _backend.Dispose(); } catch { }
        }
    }

    private sealed class Subscription(Action onDispose) : IDisposable
    {
        private Action? _onDispose = onDispose;
        public void Dispose() => Interlocked.Exchange(ref _onDispose, null)?.Invoke();
    }
}
