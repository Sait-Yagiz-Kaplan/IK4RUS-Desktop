using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Localization;
using static IK4RUS.Desktop.Core.Windows.LayoutMemory;

namespace IK4RUS.Desktop.Shell.Switcher;

public partial class AppSwitcherWindow
{
    private readonly LayoutMemory _layouts = new();

    [DllImport("user32.dll", EntryPoint = "IsIconic")]
    private static extern bool IsLayoutMinimized(nint hwnd);
    [DllImport("user32.dll", EntryPoint = "IsZoomed")]
    private static extern bool IsLayoutMaximized(nint hwnd);

    private void LayoutMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_isCaptureMode) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        var menu = new ContextMenu { PlacementTarget = LayoutButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { IsEnabled = false, Header = tr
            ? "Bu oturum · Tüm ekranlardaki normal pencereler"
            : "This session · Normal windows on all screens" });
        void Add(string label, bool enabled, Action action)
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        for (int i = 1; i <= 3; i++)
        {
            int slot = i;
            int count = _layouts.Count(slot);
            menu.Items.Add(new Separator());
            Add(tr ? $"Düzen {slot} · Uygula ({count})" : $"Layout {slot} · Restore ({count})",
                count > 0, () => ApplyLayout(slot, tr));
            string save = count == 0 ? (tr ? "Kaydet" : "Save") : (tr ? "Üzerine yaz" : "Overwrite");
            Add(tr ? $"Düzen {slot} · {save}" : $"Layout {slot} · {save}", true, () =>
            {
                var windows = LayoutWindows();
                _layouts.Save(slot, windows);
                LayoutFeedback(windows.Length == 0
                    ? (tr ? "Uygun pencere yok" : "No eligible windows")
                    : (tr ? $"Düzen {slot} kaydedildi ({windows.Length})" : $"Saved layout {slot} ({windows.Length})"));
            });
        }
        menu.Items.Add(new Separator());
        Add(tr ? "Son düzeni geri al" : "Undo last restore", _layouts.Count(0) > 0, () => ApplyLayout(0, tr));
        menu.IsOpen = true;
    }

    private Entry[] LayoutWindows() => _tracker.RefreshSnapshot()
        .Where(w => w.WindowState == TrackedWindowState.Normal && !w.IsProtectedContent &&
            w.SyntheticPreview is null && w.ProcessId != 0 && w.ProcessId != Environment.ProcessId &&
            w.Width > 0 && w.Height > 0 && w.Hwnd != IntPtr.Zero)
        .Select(w => new Entry(new Identity(w.Hwnd, w.ProcessId, w.WindowClass, w.AppKey),
            w.MonitorDeviceName, new Area(w.Left, w.Top, w.Width, w.Height))).ToArray();

    private void ApplyLayout(int slot, bool tr)
    {
        var screens = _monitorService.GetMonitors().ToDictionary(m => m.DeviceName,
            m => new Area(m.WorkLeft, m.WorkTop, m.WorkWidth, m.WorkHeight), StringComparer.OrdinalIgnoreCase);
        var plan = _layouts.Plan(slot, LayoutWindows(), screens);
        var changed = new List<Move>();
        foreach (var move in plan)
        {
            var id = move.Before.Id;
            var b = move.After.Bounds;
            if (NativeMethods.GetWindowThreadProcessId(id.Handle, out uint pid) == 0 ||
                pid != id.Pid || IsLayoutMinimized(id.Handle) || IsLayoutMaximized(id.Handle)) continue;
            if (NativeMethods.SetWindowPos(id.Handle, IntPtr.Zero, b.X, b.Y, b.Width, b.Height,
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | 0x4000u)) // SWP_ASYNCWINDOWPOS
                changed.Add(move);
        }
        _layouts.RememberChanges(slot, changed);
        LayoutFeedback(tr ? $"Taşıma isteği gönderildi · {changed.Count}/{plan.Length}"
                          : $"Move requests sent · {changed.Count}/{plan.Length}");
    }

    private void LayoutFeedback(string message)
    {
        LayoutButton.ToolTip = message;
        StatusNotificationRequested?.Invoke(message);
    }
}
