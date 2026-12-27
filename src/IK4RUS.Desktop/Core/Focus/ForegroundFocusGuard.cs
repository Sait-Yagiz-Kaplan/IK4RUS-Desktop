using System.Text;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Focus;

/// <summary>
/// Captures the foreground window before Command Space opens so dismissing cleanly restores focus,
/// and detects fullscreen / D3D game sessions so Dynamic Core auto-hides without interference.
/// </summary>
public sealed class ForegroundFocusGuard
{
    private readonly uint _ownProcessId = (uint)Environment.ProcessId;
    private IntPtr _savedForegroundHwnd = IntPtr.Zero;
    private IntPtr _testSentinelHwnd = IntPtr.Zero;

    public IntPtr LastSavedForegroundHwnd => _savedForegroundHwnd;

    /// <summary>
    /// Allows isolated self-tests to designate an owned test window as a stand-in foreground target
    /// so focus capture/restore is verified without ever touching user applications.
    /// </summary>
    public void SetTestSentinelWindow(IntPtr hwnd) => _testSentinelHwnd = hwnd;

    public void CapturePreviousForeground()
    {
        var current = NativeMethods.GetForegroundWindow();
        if (current == IntPtr.Zero) return;

        if (_testSentinelHwnd != IntPtr.Zero && current == _testSentinelHwnd)
        {
            _savedForegroundHwnd = current;
            return;
        }

        NativeMethods.GetWindowThreadProcessId(current, out uint pid);
        if (pid != _ownProcessId)
        {
            _savedForegroundHwnd = current;
        }
    }

    public void RestorePreviousForeground()
    {
        var target = _savedForegroundHwnd;
        _savedForegroundHwnd = IntPtr.Zero;

        if (target == IntPtr.Zero) return;
        if (NativeMethods.IsWindow(target) && NativeMethods.IsWindowVisible(target))
        {
            NativeMethods.SetForegroundWindow(target);
        }
    }

    /// <summary>
    /// Detects whether a fullscreen exclusive app/game or borderless fullscreen window is currently
    /// occupying the specified monitor so Dynamic Core stays completely out of the way.
    /// </summary>
    public bool IsFullscreenActiveOnMonitor(MonitorInfoModel monitor)
    {
        // 1. Check standard Windows Shell user notification state (exclusive D3D / presentation / busy)
        if (NativeMethods.SHQueryUserNotificationState(out var state) == 0)
        {
            if (state is NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                or NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
            {
                return true;
            }
        }

        // 2. Check borderless fullscreen foreground window on the target monitor
        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;

        NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == _ownProcessId) return false;

        var cls = new StringBuilder(64);
        NativeMethods.GetClassName(fg, cls, cls.Capacity);
        string className = cls.ToString();
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(fg, out var rect)) return false;

        // Window covers the entire physical monitor bounds (within 2px tolerance)
        const int tolerance = 2;
        bool coversMonitor =
            rect.Left <= monitor.PixelLeft + tolerance &&
            rect.Top <= monitor.PixelTop + tolerance &&
            rect.Right >= monitor.PixelLeft + monitor.PixelWidth - tolerance &&
            rect.Bottom >= monitor.PixelTop + monitor.PixelHeight - tolerance;

        return coversMonitor;
    }
}
