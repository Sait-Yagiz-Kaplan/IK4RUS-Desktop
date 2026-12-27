using System.Runtime.InteropServices;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Monitors;

/// <summary>
/// Read-only Win32 monitor and Per-Monitor DPI enumeration service.
/// Uses exact screen coordinates (including negative offsets and portrait orientations)
/// and DisplayConfig APIs to resolve hardware monitor friendly names.
/// </summary>
public sealed class MonitorService
{
    private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
    private const int DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
    private const int DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_SOURCE_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_RATIONAL
    {
        public uint Numerator;
        public uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_TARGET_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint outputTechnology;
        public uint rotation;
        public uint scaling;
        public DISPLAYCONFIG_RATIONAL refreshRate;
        public uint scanLineOrdering;
        [MarshalAs(UnmanagedType.Bool)]
        public bool targetAvailable;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_INFO
    {
        public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
        public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_MODE_INFO
    {
        public uint infoType;
        public uint id;
        public LUID adapterId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 48)]
        public byte[] modeInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
    {
        public int type;
        public uint size;
        public LUID adapterId;
        public uint id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string viewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        public uint flags;
        public uint outputTechnology;
        public ushort edidManufactureId;
        public ushort edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string monitorDevicePath;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(
        uint flags,
        ref uint numPathArrayElements,
        [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
        ref uint numModeInfoArrayElements,
        [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
        IntPtr currentTopologyId);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

    public IReadOnlyList<MonitorInfoModel> GetMonitors()
    {
        var friendlyNameMap = BuildFriendlyMonitorNameMap();
        var rawMonitors = new List<MonitorInfoModel>();

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
        {
            var info = new NativeMethods.MONITORINFOEX
            {
                cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
            };
            if (!NativeMethods.GetMonitorInfo(hMon, ref info))
            {
                return true;
            }

            uint dpiX = 96;
            uint dpiY = 96;
            try
            {
                if (NativeMethods.GetDpiForMonitor(hMon, NativeMethods.MDT_EFFECTIVE_DPI, out uint dx, out uint dy) == 0)
                {
                    dpiX = dx;
                    dpiY = dy;
                }
            }
            catch
            {
                dpiX = 96;
                dpiY = 96;
            }

            string deviceName = info.szDevice ?? string.Empty;
            string friendly = friendlyNameMap.TryGetValue(deviceName, out var mapped) && !string.IsNullOrWhiteSpace(mapped)
                ? mapped
                : deviceName.Replace(@"\\.\", string.Empty, StringComparison.Ordinal);
            bool isPrimary = (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;

            rawMonitors.Add(new MonitorInfoModel(
                Handle: hMon,
                Index: 0,
                DeviceName: deviceName,
                FriendlyName: friendly,
                IsPrimary: isPrimary,
                PixelLeft: info.rcMonitor.Left,
                PixelTop: info.rcMonitor.Top,
                PixelWidth: info.rcMonitor.Width,
                PixelHeight: info.rcMonitor.Height,
                WorkLeft: info.rcWork.Left,
                WorkTop: info.rcWork.Top,
                WorkWidth: info.rcWork.Width,
                WorkHeight: info.rcWork.Height,
                DpiX: dpiX,
                DpiY: dpiY));

            return true;
        }, IntPtr.Zero);

        // Sort deterministically left-to-right, then top-to-bottom, and assign 1-based Display Index
        return rawMonitors
            .OrderBy(m => m.PixelLeft)
            .ThenBy(m => m.PixelTop)
            .Select((m, idx) => m with { Index = idx + 1 })
            .ToList();
    }

    public MonitorInfoModel GetCursorMonitor()
    {
        var monitors = GetMonitors();
        if (monitors.Count == 0) return CreateFallbackMonitor();

        if (NativeMethods.GetCursorPos(out var pt))
        {
            var hMon = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var byHandle = monitors.FirstOrDefault(m => m.Handle == hMon);
            if (byHandle is not null) return byHandle;

            var byBounds = monitors.FirstOrDefault(m =>
                pt.X >= m.PixelLeft && pt.X < m.PixelLeft + m.PixelWidth &&
                pt.Y >= m.PixelTop && pt.Y < m.PixelTop + m.PixelHeight);
            if (byBounds is not null) return byBounds;
        }

        return GetPrimaryMonitor(monitors);
    }

    public MonitorInfoModel GetPrimaryMonitor(IReadOnlyList<MonitorInfoModel>? cached = null)
    {
        var monitors = cached ?? GetMonitors();
        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault() ?? CreateFallbackMonitor();
    }

    public MonitorInfoModel ResolveTargetMonitor(string placementMode, string? preferredDeviceName)
    {
        var monitors = GetMonitors();
        if (monitors.Count == 0) return CreateFallbackMonitor();

        if (string.Equals(placementMode, "Cursor", StringComparison.OrdinalIgnoreCase))
        {
            return GetCursorMonitor();
        }

        if (string.Equals(placementMode, "Specific", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(preferredDeviceName))
        {
            var match = monitors.FirstOrDefault(m =>
                string.Equals(m.DeviceName, preferredDeviceName, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }

        return GetPrimaryMonitor(monitors);
    }

    public MonitorInfoModel GetNextMonitor(string? currentDeviceName)
    {
        var monitors = GetMonitors();
        if (monitors.Count == 0) return CreateFallbackMonitor();
        if (monitors.Count == 1) return monitors[0];

        int idx = -1;
        for (int i = 0; i < monitors.Count; i++)
        {
            if (string.Equals(monitors[i].DeviceName, currentDeviceName, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }

        return monitors[(idx + 1) % monitors.Count];
    }

    private static Dictionary<string, string> BuildFriendlyMonitorNameMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != 0)
                return map;

            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
                return map;

            for (int i = 0; i < pathCount; i++)
            {
                var sourceName = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
                {
                    header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                    {
                        type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                        size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                        adapterId = paths[i].sourceInfo.adapterId,
                        id = paths[i].sourceInfo.id
                    }
                };

                var targetName = new DISPLAYCONFIG_TARGET_DEVICE_NAME
                {
                    header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                    {
                        type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                        size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                        adapterId = paths[i].targetInfo.adapterId,
                        id = paths[i].targetInfo.id
                    }
                };

                if (DisplayConfigGetDeviceInfo(ref sourceName) == 0 &&
                    DisplayConfigGetDeviceInfo(ref targetName) == 0 &&
                    !string.IsNullOrWhiteSpace(sourceName.viewGdiDeviceName) &&
                    !string.IsNullOrWhiteSpace(targetName.monitorFriendlyDeviceName))
                {
                    map[sourceName.viewGdiDeviceName] = targetName.monitorFriendlyDeviceName.Trim();
                }
            }
        }
        catch
        {
            // Graceful fallback to GDI device name
        }

        return map;
    }

    private static MonitorInfoModel CreateFallbackMonitor() =>
        new(IntPtr.Zero, 1, @"\\.\DISPLAY1", "DISPLAY1", true, 0, 0, 1920, 1080, 0, 0, 1920, 1040, 96, 96);
}
