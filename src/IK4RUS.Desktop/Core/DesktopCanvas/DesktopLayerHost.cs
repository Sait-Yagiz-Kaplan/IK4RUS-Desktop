using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.DesktopCanvas;

public enum DesktopHostStrategy
{
    Uninitialized,
    DesktopOwnerBottomMost,
    BottomMostFallback,
    EditModeInteractive
}

public sealed record DesktopHostDiagnostics(
    DesktopHostStrategy Strategy,
    IntPtr WindowHandle,
    IntPtr DesktopOwnerHandle,
    bool ExcludedFromAltTab,
    bool ExcludedFromTaskbar,
    bool BottomMostEnforced,
    bool ClickThroughActive,
    int ExplorerRestartCount,
    int DisplayChangeCount,
    string Summary);

/// <summary>
/// Safe Windows 11 desktop-layer host for Desktop Canvas windows (Section 6.0 / REQ-06-01).
/// - Keeps widgets behind all normal application windows (HWND_BOTTOM enforcement via WM_WINDOWPOSCHANGING)
/// - Attaches non-destructively as an owned window of Windows Progman/WorkerW desktop shell host
///   so Win+D ("Show Desktop") does NOT minimize widgets, while desktop icons remain 100% functional
/// - Strictly excludes canvas windows from Alt+Tab (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) and taskbar
/// - Automatically detects Windows Explorer restarts (TaskbarCreated) and monitor hotplug (WM_DISPLAYCHANGE)
/// - Zero shell replacement, zero DLL/code injection, zero Explorer process modification
/// - Cleanly switches to elevated interactive mode during Edit Mode (Alt+Shift+E) and restores on exit
/// </summary>
public sealed class DesktopLayerHost : IDisposable
{
    private readonly Window _window;
    private HwndSource? _hwndSource;
    private IntPtr _hwnd;
    private IntPtr _desktopOwnerHwnd;
    private uint _taskbarCreatedMsg;
    private bool _isEditMode;
    private bool _clickThrough;
    private bool _disposed;
    private int _explorerRestartCount;
    private int _displayChangeCount;
    private DesktopHostStrategy _strategy = DesktopHostStrategy.Uninitialized;

    public DesktopHostStrategy Strategy => _strategy;
    public bool IsAttached => _hwnd != IntPtr.Zero && !_disposed;
    public int ExplorerRestartCount => _explorerRestartCount;
    public int DisplayChangeCount => _displayChangeCount;

    public event Action? ExplorerRestarted;
    public event Action? DisplayTopologyChanged;

    public DesktopLayerHost(Window window)
    {
        _window = window;
    }

    public DesktopHostDiagnostics Attach(bool initialEditMode = false, bool clickThrough = false)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(DesktopLayerHost));

        _isEditMode = initialEditMode;
        _clickThrough = clickThrough;
        _taskbarCreatedMsg = NativeMethods.RegisterWindowMessage("TaskbarCreated");

        var helper = new WindowInteropHelper(_window);
        _hwnd = helper.Handle;
        if (_hwnd == IntPtr.Zero)
            _hwnd = helper.EnsureHandle();

        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        ApplyDesktopLayerState();
        return GetDiagnostics();
    }

    public void SetEditMode(bool editMode)
    {
        if (_disposed) return;
        if (_isEditMode == editMode && _hwnd != IntPtr.Zero) return;
        _isEditMode = editMode;
        if (_hwnd != IntPtr.Zero)
            ApplyDesktopLayerState();
    }

    public void SetClickThrough(bool clickThrough)
    {
        if (_disposed) return;
        _clickThrough = clickThrough;
        if (_hwnd != IntPtr.Zero)
            ApplyWindowStyles();
    }

    /// <summary>
    /// Re-queries Windows shell desktop owner and restores bottom-most Z-order.
    /// Invoked automatically after Explorer restarts or display changes.
    /// </summary>
    public void ReattachAfterShellEvent()
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;
        ApplyDesktopLayerState();
    }

    public DesktopHostDiagnostics GetDiagnostics()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return new DesktopHostDiagnostics(
                DesktopHostStrategy.Uninitialized, IntPtr.Zero, IntPtr.Zero,
                false, !_window.ShowInTaskbar, false, false,
                _explorerRestartCount, _displayChangeCount, "Not attached");
        }

        int exStyle = NativeMethods.GetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE);
        bool toolWin = (exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0;
        bool transparent = (exStyle & NativeMethods.WS_EX_TRANSPARENT) != 0;
        bool bottomEnforced = !_isEditMode;

        string summary = _strategy switch
        {
            DesktopHostStrategy.EditModeInteractive => "Edit Mode interactive overlay (Alt+Shift+E)",
            DesktopHostStrategy.DesktopOwnerBottomMost => $"Desktop owner 0x{_desktopOwnerHwnd.ToInt64():X} + HWND_BOTTOM (Win+D safe)",
            DesktopHostStrategy.BottomMostFallback => "Bottom-most fallback (desktop owner unavailable in current shell/sandbox)",
            _ => "Uninitialized"
        };

        return new DesktopHostDiagnostics(
            _strategy, _hwnd, _desktopOwnerHwnd,
            ExcludedFromAltTab: toolWin,
            ExcludedFromTaskbar: !_window.ShowInTaskbar,
            BottomMostEnforced: bottomEnforced,
            ClickThroughActive: transparent,
            _explorerRestartCount,
            _displayChangeCount,
            summary);
    }

    /// <summary>
    /// Safely locates the read-only desktop owner HWND (Progman or WorkerW hosting SHELLDLL_DefView)
    /// without injecting code, spawning hidden WorkerWs destructively, or modifying Explorer.
    /// </summary>
    public static IntPtr ResolveSafeDesktopOwnerHwnd()
    {
        try
        {
            IntPtr progman = NativeMethods.FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                IntPtr defView = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero)
                    return progman;
            }

            // Fallback: enumerate top-level WorkerW windows to find the one currently hosting SHELLDLL_DefView
            IntPtr foundWorker = IntPtr.Zero;
            NativeMethods.EnumWindows((topHwnd, _) =>
            {
                IntPtr shellView = NativeMethods.FindWindowEx(topHwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (shellView != IntPtr.Zero)
                {
                    foundWorker = topHwnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            return foundWorker != IntPtr.Zero ? foundWorker : progman;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private void ApplyDesktopLayerState()
    {
        if (_hwnd == IntPtr.Zero) return;

        ApplyWindowStyles();

        if (_isEditMode)
        {
            // Detach desktop owner temporarily so Edit Mode can rise above normal windows cleanly
            if (_desktopOwnerHwnd != IntPtr.Zero)
            {
                try { NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWLP_HWNDPARENT, IntPtr.Zero); } catch { }
            }
            _strategy = DesktopHostStrategy.EditModeInteractive;
            NativeMethods.SetWindowPos(
                _hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_FRAMECHANGED);
            return;
        }

        // Normal desktop mode: attach owner (non-parent) to Progman/WorkerW if accessible so Win+D preserves widgets
        IntPtr owner = ResolveSafeDesktopOwnerHwnd();
        bool ownerBound = false;
        if (owner != IntPtr.Zero && NativeMethods.IsWindow(owner))
        {
            try
            {
                NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWLP_HWNDPARENT, owner);
                _desktopOwnerHwnd = owner;
                ownerBound = true;
            }
            catch
            {
                _desktopOwnerHwnd = IntPtr.Zero;
            }
        }
        else
        {
            _desktopOwnerHwnd = IntPtr.Zero;
        }

        _strategy = ownerBound
            ? DesktopHostStrategy.DesktopOwnerBottomMost
            : DesktopHostStrategy.BottomMostFallback;

        SendToBottom();
    }

    private void ApplyWindowStyles()
    {
        if (_hwnd == IntPtr.Zero) return;

        int exStyle = NativeMethods.GetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE);
        // Always exclude from Alt+Tab
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW;

        if (_isEditMode)
        {
            // Edit mode accepts mouse & keyboard focus freely
            exStyle &= ~NativeMethods.WS_EX_NOACTIVATE;
            exStyle &= ~NativeMethods.WS_EX_TRANSPARENT;
        }
        else
        {
            // Normal desktop mode never steals foreground focus from active user apps
            exStyle |= NativeMethods.WS_EX_NOACTIVATE;
            if (_clickThrough)
                exStyle |= NativeMethods.WS_EX_TRANSPARENT;
            else
                exStyle &= ~NativeMethods.WS_EX_TRANSPARENT;
        }

        NativeMethods.SetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE, exStyle);
    }

    public void SendToBottom()
    {
        if (_hwnd == IntPtr.Zero || _isEditMode) return;
        NativeMethods.SetWindowPos(
            _hwnd, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_disposed) return IntPtr.Zero;

        // Enforce HWND_BOTTOM whenever Windows attempts to raise the desktop surface outside Edit Mode
        if (msg == NativeMethods.WM_WINDOWPOSCHANGING && !_isEditMode && lParam != IntPtr.Zero)
        {
            var wp = Marshal.PtrToStructure<NativeMethods.WINDOWPOS>(lParam);
            if ((wp.flags & NativeMethods.SWP_NOZORDER) == 0 && wp.hwndInsertAfter != NativeMethods.HWND_BOTTOM)
            {
                wp.hwndInsertAfter = NativeMethods.HWND_BOTTOM;
                Marshal.StructureToPtr(wp, lParam, fDeleteOld: false);
            }
        }
        else if (msg == NativeMethods.WM_MOUSEACTIVATE && !_isEditMode)
        {
            // Prevent desktop widget clicks from activating/raising the canvas window above normal apps
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }
        else if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            _explorerRestartCount++;
            ReattachAfterShellEvent();
            ExplorerRestarted?.Invoke();
        }
        else if (msg == NativeMethods.WM_DISPLAYCHANGE)
        {
            _displayChangeCount++;
            ReattachAfterShellEvent();
            DisplayTopologyChanged?.Invoke();
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
        if (_hwnd != IntPtr.Zero && _desktopOwnerHwnd != IntPtr.Zero)
        {
            try { NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWLP_HWNDPARENT, IntPtr.Zero); } catch { }
        }
        _desktopOwnerHwnd = IntPtr.Zero;
        _hwnd = IntPtr.Zero;
    }
}
