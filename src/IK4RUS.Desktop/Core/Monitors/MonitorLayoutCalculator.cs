namespace IK4RUS.Desktop.Core.Monitors;

public sealed record ScaledMonitorRect(
    MonitorInfoModel Monitor,
    double Left,
    double Top,
    double Width,
    double Height,
    bool IsSelectedCoreTarget);

/// <summary>
/// Pure geometry projection that maps real Win32 virtual desktop monitor coordinates
/// (including negative coordinates, portrait aspect ratios, and vertical offsets)
/// into a scaled preview canvas with aspect ratio preserved.
/// </summary>
public static class MonitorLayoutCalculator
{
    public static IReadOnlyList<ScaledMonitorRect> Project(
        IReadOnlyList<MonitorInfoModel> monitors,
        double canvasWidth,
        double canvasHeight,
        double padding,
        string? selectedCoreDeviceName)
    {
        if (monitors.Count == 0 || canvasWidth <= padding * 2 || canvasHeight <= padding * 2)
            return [];

        int minX = monitors.Min(m => m.PixelLeft);
        int minY = monitors.Min(m => m.PixelTop);
        int maxX = monitors.Max(m => m.PixelLeft + m.PixelWidth);
        int maxY = monitors.Max(m => m.PixelTop + m.PixelHeight);

        double totalW = Math.Max(1, maxX - minX);
        double totalH = Math.Max(1, maxY - minY);

        double availW = canvasWidth - padding * 2;
        double availH = canvasHeight - padding * 2;
        double scale = Math.Min(availW / totalW, availH / totalH);

        double drawnW = totalW * scale;
        double drawnH = totalH * scale;
        double offsetX = padding + (availW - drawnW) / 2.0;
        double offsetY = padding + (availH - drawnH) / 2.0;

        var result = new List<ScaledMonitorRect>(monitors.Count);
        foreach (var m in monitors)
        {
            double x = offsetX + (m.PixelLeft - minX) * scale;
            double y = offsetY + (m.PixelTop - minY) * scale;
            double w = Math.Max(36, m.PixelWidth * scale);
            double h = Math.Max(36, m.PixelHeight * scale);

            bool isTarget = !string.IsNullOrEmpty(selectedCoreDeviceName)
                ? string.Equals(m.DeviceName, selectedCoreDeviceName, StringComparison.OrdinalIgnoreCase)
                : m.IsPrimary;

            result.Add(new ScaledMonitorRect(m, Math.Round(x, 1), Math.Round(y, 1), Math.Round(w, 1), Math.Round(h, 1), isTarget));
        }

        return result;
    }
}
