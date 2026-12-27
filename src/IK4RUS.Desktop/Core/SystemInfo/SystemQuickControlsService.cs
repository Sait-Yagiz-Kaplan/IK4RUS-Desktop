using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using IK4RUS.Desktop.Core.Monitors;

namespace IK4RUS.Desktop.Core.SystemInfo;

public sealed record ConnectivityStatus(
    bool BluetoothAvailable,
    string BluetoothLabel,
    bool NetworkConnected,
    string NetworkLabel,
    bool IsWifi);

public sealed record MonitorBrightnessCapability(
    bool Supported,
    int CurrentPercent,
    int MinValue,
    int MaxValue,
    string Diagnostic,
    bool CanRead = false,
    bool CanWrite = false);

public sealed record MonitorBrightnessItem(
    IntPtr Handle,
    int MonitorIndex,
    string DeviceName,
    string DisplayName,
    bool IsPrimary,
    bool CanRead,
    bool CanWrite,
    int CurrentPercent,
    int MinValue,
    int MaxValue,
    string Diagnostic)
{
    public bool IsSupported => CanRead && CanWrite;
    public bool IsReadOnly => CanRead && !CanWrite;
}

public interface IMonitorBrightnessBackend
{
    MonitorBrightnessCapability ProbeMonitor(IntPtr hMonitor);
    bool TrySetBrightness(IntPtr hMonitor, int percent);
}

/// <summary>
/// Real Win32 dxva2.dll DDC/CI monitor brightness backend.
/// Queries GetMonitorCapabilities (MC_CAPS_BRIGHTNESS) and GetMonitorBrightness before claiming write support;
/// never fabricates capabilities or brightness values.
/// </summary>
public sealed class Dxva2MonitorBrightnessBackend : IMonitorBrightnessBackend
{
    private const uint McCapsBrightness = 0x00000002;

    public MonitorBrightnessCapability ProbeMonitor(IntPtr hMonitor) =>
        SystemQuickControlsService.ReadMonitorBrightness(hMonitor);

    public bool TrySetBrightness(IntPtr hMonitor, int percent) =>
        SystemQuickControlsService.TrySetMonitorBrightness(hMonitor, percent);

    internal static uint BrightnessCapFlag => McCapsBrightness;
}

/// <summary>
/// Read-only connectivity probe (Bluetooth radio + Network adapter) and capability-aware per-monitor
/// DDC/CI brightness via Win32 dxva2.dll. Never fakes DDC/CI support; distinguishes read+write,
/// read-only, and unsupported monitors honestly with official ms-settings:display fallback.
/// </summary>
public static class SystemQuickControlsService
{
    private const uint McCapsBrightness = 0x00000002;

    public static ConnectivityStatus ReadConnectivityStatus()
    {
        bool btPresent = ProbeBluetoothRadio();
        string btLabel = btPresent ? "Bluetooth" : "Bluetooth";

        bool netConnected = false;
        bool isWifi = false;
        string netLabel = "Offline";

        try
        {
            var active = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .OrderByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                .FirstOrDefault();

            if (active is not null)
            {
                netConnected = true;
                isWifi = active.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                netLabel = isWifi ? "Wi-Fi" : "Ethernet";
            }
        }
        catch { }

        return new ConnectivityStatus(btPresent, btLabel, netConnected, netLabel, isWifi);
    }

    /// <summary>
    /// Probes real DDC/CI read/write brightness capabilities for every connected monitor.
    /// Accepts an injectable backend for isolated unit tests without touching real display hardware.
    /// </summary>
    public static IReadOnlyList<MonitorBrightnessItem> ProbeAllMonitors(
        IReadOnlyList<MonitorInfoModel> monitors,
        IMonitorBrightnessBackend? backend = null)
    {
        var resolvedBackend = backend ?? new Dxva2MonitorBrightnessBackend();
        var list = new List<MonitorBrightnessItem>(monitors.Count);
        foreach (var mon in monitors)
        {
            var cap = resolvedBackend.ProbeMonitor(mon.Handle);
            bool canRead = cap.CanRead || cap.Supported;
            bool canWrite = cap.CanWrite || cap.Supported;
            list.Add(new MonitorBrightnessItem(
                Handle: mon.Handle,
                MonitorIndex: mon.Index,
                DeviceName: mon.DeviceName,
                DisplayName: $"{mon.ShortTag} · {mon.ShortDisplayName}",
                IsPrimary: mon.IsPrimary,
                CanRead: canRead,
                CanWrite: canWrite,
                CurrentPercent: canRead ? Math.Clamp(cap.CurrentPercent, 0, 100) : 0,
                MinValue: cap.MinValue,
                MaxValue: cap.MaxValue,
                Diagnostic: cap.Diagnostic));
        }
        return list;
    }

    /// <summary>
    /// Queries real DDC/CI brightness and MC_CAPS_BRIGHTNESS capability for a specific HMONITOR via dxva2.dll.
    /// Returns Supported=false honestly when monitor/driver does not expose DDC/CI.
    /// </summary>
    public static MonitorBrightnessCapability ReadMonitorBrightness(IntPtr hMonitor)
    {
        if (hMonitor == IntPtr.Zero)
            return new MonitorBrightnessCapability(false, 0, 0, 100, "No monitor handle", CanRead: false, CanWrite: false);

        try
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
                return new MonitorBrightnessCapability(false, 0, 0, 100, "No physical monitors exposed", CanRead: false, CanWrite: false);

            var monitors = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
                return new MonitorBrightnessCapability(false, 0, 0, 100, "GetPhysicalMonitors failed", CanRead: false, CanWrite: false);

            try
            {
                IntPtr phys = monitors[0].hPhysicalMonitor;
                bool capsReported = GetMonitorCapabilities(phys, out uint caps, out _);
                bool brightnessCap = !capsReported || (caps & McCapsBrightness) != 0;

                if (GetMonitorBrightness(phys, out uint min, out uint cur, out uint max) && max > min)
                {
                    int pct = Math.Clamp((int)Math.Round(((cur - min) / (double)(max - min)) * 100.0), 0, 100);
                    bool canWrite = brightnessCap;
                    string diag = canWrite
                        ? $"DDC/CI R/W ({pct}%)"
                        : $"DDC/CI read-only ({pct}%, MC_CAPS_BRIGHTNESS unset)";
                    return new MonitorBrightnessCapability(canWrite, pct, (int)min, (int)max, diag, CanRead: true, CanWrite: canWrite);
                }
                return new MonitorBrightnessCapability(false, 0, 0, 100, "DDC/CI unsupported by display/driver", CanRead: false, CanWrite: false);
            }
            finally
            {
                DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch (Exception ex)
        {
            return new MonitorBrightnessCapability(false, 0, 0, 100, $"DDC/CI unavailable ({ex.Message})", CanRead: false, CanWrite: false);
        }
    }

    public static bool TrySetMonitorBrightness(IntPtr hMonitor, int percent)
    {
        if (hMonitor == IntPtr.Zero) return false;
        try
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0) return false;
            var monitors = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors)) return false;

            try
            {
                IntPtr phys = monitors[0].hPhysicalMonitor;
                if (GetMonitorCapabilities(phys, out uint caps, out _) && (caps & McCapsBrightness) == 0)
                    return false;

                if (!GetMonitorBrightness(phys, out uint min, out _, out uint max) || max <= min)
                    return false;

                uint target = min + (uint)Math.Round((Math.Clamp(percent, 0, 100) / 100.0) * (max - min));
                return SetMonitorBrightness(phys, target);
            }
            finally
            {
                DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch
        {
            return false;
        }
    }

    public static void OpenWindowsSettingsUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true });
        }
        catch { }
    }

    private static bool ProbeBluetoothRadio()
    {
        try
        {
            var findParams = new BLUETOOTH_FIND_RADIO_PARAMS { dwSize = (uint)Marshal.SizeOf<BLUETOOTH_FIND_RADIO_PARAMS>() };
            IntPtr findHandle = BluetoothFindFirstRadio(ref findParams, out IntPtr radioHandle);
            if (findHandle != IntPtr.Zero)
            {
                if (radioHandle != IntPtr.Zero) CloseHandle(radioHandle);
                BluetoothFindRadioClose(findHandle);
                return true;
            }
        }
        catch { }
        return false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_FIND_RADIO_PARAMS
    {
        public uint dwSize;
    }

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorCapabilities(IntPtr hMonitor, out uint pdwMonitorCapabilities, out uint pdwSupportedColorTemperatures);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstRadio(ref BLUETOOTH_FIND_RADIO_PARAMS pbtfrp, out IntPtr phRadio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindRadioClose(IntPtr hFind);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
