using System.IO;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Core.Windows;

namespace IK4RUS.Desktop.Core.AppDock;

public enum DockEdge
{
    Bottom,
    Top,
    Left,
    Right
}

public enum DockMaterialStyle
{
    Glass,
    Smoked,
    Acrylic
}

public sealed record StandaloneDockConfig(
    bool Enabled = false,
    DockEdge Edge = DockEdge.Bottom,
    string MonitorDevice = "",
    int IconSizeDip = 44,
    bool MagnificationEnabled = true,
    double MagnificationScale = 1.28,
    bool AutoHide = false,
    bool HideInFullscreen = true,
    DockMaterialStyle Material = DockMaterialStyle.Glass,
    double Opacity = 0.90,
    bool ShowRunningApps = true,
    bool ReduceMotion = false)
{
    public StandaloneDockConfig Normalize() => this with
    {
        IconSizeDip = Math.Clamp(IconSizeDip, 32, 68),
        MagnificationScale = Math.Clamp(MagnificationScale, 1.0, 1.65),
        Opacity = Math.Clamp(Opacity, 0.60, 1.0)
    };
}

public sealed record DockItemViewModel(
    string ItemId,
    string? PinnedEntryId,
    string DisplayName,
    string TargetPath,
    string ProcessNameHint,
    bool IsPinned,
    bool IsRunning,
    bool IsActive,
    IReadOnlyList<TrackedWindowInfo> RunningWindows)
{
    public int WindowCount => RunningWindows.Count;
    public bool HasMultipleWindows => RunningWindows.Count > 1;
}

/// <summary>
/// Pure, deterministic coordinator for the optional IK4RUS Standalone Dock.
/// Combines persisted pinned apps (`AppDockStore`) with live running windows from the shared
/// `WindowTrackerService`, computes 4-edge multi-monitor Hi-DPI geometry, magnification curves,
/// drag reordering, and explicit file-drop targeting without ever touching Explorer/taskbar.
/// </summary>
public static class StandaloneDockCoordinator
{
    public static IReadOnlyList<DockItemViewModel> BuildDockItems(
        IReadOnlyList<AppDockEntry> pinnedEntries,
        IReadOnlyList<TrackedWindowInfo> runningWindows,
        bool showRunningApps)
    {
        var items = new List<DockItemViewModel>(pinnedEntries.Count + 8);
        var matchedHwnds = new HashSet<IntPtr>();

        foreach (var pin in pinnedEntries)
        {
            var matched = runningWindows.Where(w => MatchesPinnedEntry(pin, w)).ToList();
            foreach (var w in matched) matchedHwnds.Add(w.Hwnd);

            items.Add(new DockItemViewModel(
                ItemId: "pin:" + pin.Id,
                PinnedEntryId: pin.Id,
                DisplayName: pin.DisplayName,
                TargetPath: pin.TargetPath,
                ProcessNameHint: pin.ProcessNameHint,
                IsPinned: true,
                IsRunning: matched.Count > 0,
                IsActive: matched.Any(w => w.IsActive),
                RunningWindows: matched));
        }

        if (showRunningApps)
        {
            var unmatched = runningWindows.Where(w => !matchedHwnds.Contains(w.Hwnd)).ToList();
            foreach (var group in WindowTrackerService.GroupByApp(unmatched))
            {
                var first = group.Windows[0];
                items.Add(new DockItemViewModel(
                    ItemId: "run:" + group.GroupKey,
                    PinnedEntryId: null,
                    DisplayName: first.DisplayAppName,
                    TargetPath: first.ExecutablePath,
                    ProcessNameHint: first.ProcessName,
                    IsPinned: false,
                    IsRunning: true,
                    IsActive: group.Windows.Any(w => w.IsActive),
                    RunningWindows: group.Windows));
            }
        }

        return items;
    }

    public static bool MatchesPinnedEntry(AppDockEntry pin, TrackedWindowInfo win)
    {
        if (!string.IsNullOrWhiteSpace(pin.TargetPath) &&
            !string.IsNullOrWhiteSpace(win.ExecutablePath) &&
            string.Equals(pin.TargetPath, win.ExecutablePath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string pinHint = !string.IsNullOrWhiteSpace(pin.ProcessNameHint)
            ? pin.ProcessNameHint.Trim()
            : Path.GetFileNameWithoutExtension(pin.TargetPath ?? string.Empty);

        return !string.IsNullOrWhiteSpace(pinHint) &&
               string.Equals(pinHint, win.ProcessName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Computes smooth cosine magnification factor for a dock item at `itemIndex` when pointer hovers `hoverIndex`.
    /// Returns 1.0 when magnification is disabled or reduced motion is active.
    /// </summary>
    public static double ComputeMagnificationScale(
        int itemIndex,
        int? hoveredIndex,
        bool magnificationEnabled,
        double maxScale,
        bool reduceMotion)
    {
        if (!magnificationEnabled || reduceMotion || !hoveredIndex.HasValue || maxScale <= 1.01)
            return 1.0;

        int dist = Math.Abs(itemIndex - hoveredIndex.Value);
        if (dist == 0) return Math.Clamp(maxScale, 1.0, 1.65);
        if (dist == 1) return 1.0 + (Math.Clamp(maxScale, 1.0, 1.65) - 1.0) * 0.55;
        if (dist == 2) return 1.0 + (Math.Clamp(maxScale, 1.0, 1.65) - 1.0) * 0.20;
        return 1.0;
    }

    /// <summary>
    /// Computes physical-pixel placement on any of the 4 edges of the target monitor,
    /// respecting work area (so Windows taskbar is never overlapped or disturbed) and auto-hide peek state.
    /// </summary>
    public static (int X, int Y, int WidthPx, int HeightPx) ComputeDockBoundsPixels(
        MonitorInfoModel monitor,
        DockEdge edge,
        double contentWidthDip,
        double contentHeightDip,
        bool autoHideCollapsed,
        int edgeMarginDip = 10)
    {
        double scale = monitor.DpiX > 0 ? monitor.DpiX / 96.0 : 1.0;
        int wPx = Math.Max(64, (int)Math.Round(contentWidthDip * scale));
        int hPx = Math.Max(48, (int)Math.Round(contentHeightDip * scale));
        int marginPx = (int)Math.Round(edgeMarginDip * scale);
        int peekPx = Math.Max(6, (int)Math.Round(6 * scale));

        wPx = Math.Min(wPx, Math.Max(64, monitor.WorkWidth - marginPx * 2));
        hPx = Math.Min(hPx, Math.Max(48, monitor.WorkHeight - marginPx * 2));

        int x, y;
        switch (edge)
        {
            case DockEdge.Top:
                x = monitor.WorkLeft + (monitor.WorkWidth - wPx) / 2;
                y = autoHideCollapsed ? monitor.WorkTop - hPx + peekPx : monitor.WorkTop + marginPx;
                break;
            case DockEdge.Left:
                x = autoHideCollapsed ? monitor.WorkLeft - wPx + peekPx : monitor.WorkLeft + marginPx;
                y = monitor.WorkTop + (monitor.WorkHeight - hPx) / 2;
                break;
            case DockEdge.Right:
                x = autoHideCollapsed
                    ? monitor.WorkLeft + monitor.WorkWidth - peekPx
                    : monitor.WorkLeft + monitor.WorkWidth - wPx - marginPx;
                y = monitor.WorkTop + (monitor.WorkHeight - hPx) / 2;
                break;
            default: // Bottom
                x = monitor.WorkLeft + (monitor.WorkWidth - wPx) / 2;
                y = autoHideCollapsed
                    ? monitor.WorkTop + monitor.WorkHeight - peekPx
                    : monitor.WorkTop + monitor.WorkHeight - hPx - marginPx;
                break;
        }

        return (x, y, wPx, hPx);
    }

    public static DockEdge ParseEdge(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "top" => DockEdge.Top,
        "left" => DockEdge.Left,
        "right" => DockEdge.Right,
        _ => DockEdge.Bottom
    };

    public static DockMaterialStyle ParseMaterial(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "smoked" => DockMaterialStyle.Smoked,
        "acrylic" => DockMaterialStyle.Acrylic,
        _ => DockMaterialStyle.Glass
    };
}
