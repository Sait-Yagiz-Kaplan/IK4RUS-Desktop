using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace IK4RUS.Desktop.Core.SystemInfo;

public sealed record SystemTelemetrySnapshot(
    DateTime TimestampUtc,
    double CpuPercent,
    double? CpuTempCelsius,
    string CpuTempStatus,
    string GpuName,
    double? GpuPercent,
    string GpuUsageStatus,
    double? GpuTempCelsius,
    string GpuTempStatus,
    double VramUsedGiB,
    double VramTotalGiB,
    bool VramAvailable,
    double RamUsedGiB,
    double RamTotalGiB,
    double RamPercent,
    string DiskLabel,
    double DiskUsedGiB,
    double DiskTotalGiB,
    double DiskUsedPercent,
    double? DiskActivityPercent,
    double NetDownKBps,
    double NetUpKBps,
    TimeSpan Uptime,
    IReadOnlyList<double> CpuHistory,
    IReadOnlyList<double> GpuHistory,
    IReadOnlyList<double> RamHistory,
    bool VramUsageAvailable = false,
    double VramFreeGiB = 0.0,
    double VramUsedPercent = 0.0,
    string VramStatus = "Unavailable",
    string GpuAdapterLuidKey = "",
    double SharedVramUsedGiB = 0.0,
    double SharedVramTotalGiB = 0.0,
    bool SharedVramUsageAvailable = false,
    double? CpuCurrentMhz = null,
    double? CpuMaxMhz = null,
    double OwnWorkingSetMiB = 0.0,
    double OwnPrivateMiB = 0.0,
    double OwnCpuPercent = 0.0);

/// <summary>
/// Real user-mode Windows System Monitor service (zero admin privileges, zero kernel drivers, zero fabricated specs).
/// - CPU %: Win32 GetSystemTimes delta (0..100%)
/// - RAM: Win32 GlobalMemoryStatusEx
/// - GPU Adapter Name, LUID & Physical Dedicated VRAM Capacity: DXGI 1.1 (IDXGIFactory1 + DXGI_ADAPTER_DESC1)
/// - System-Wide Dedicated VRAM Usage: Windows PDH \GPU Adapter Memory(<matched_luid>)\Dedicated Usage
///   (matches Windows Task Manager Dedicated GPU Memory; never uses process-local DXGI CurrentUsage,
///    never mixes Shared GPU Memory, never double-counts adapters, reports Unavailable if unreadable)
/// - GPU % & Temp: AMD Adrenalin user-mode ADL2 (atiadlxx.dll) + LUID-filtered PDH GPU Engine fallback
/// - CPU Temp: explicit unavailable status unless exposed by user-mode sensor API (never fabricated)
/// - Disk: DriveInfo capacity + PDH PhysicalDisk % when accessible
/// - Network Up/Down: NetworkInterface IP statistics delta
/// - Uptime: Environment.TickCount64
/// Strictly stops all polling when System Monitor drawer is collapsed or Control Center is closed.
/// </summary>
public sealed class SystemMonitorService : IDisposable
{
    private const int MaxHistoryPoints = 45; // 45s rolling window at 1Hz

    private readonly Queue<double> _cpuHistory = new(MaxHistoryPoints);
    private readonly Queue<double> _gpuHistory = new(MaxHistoryPoints);
    private readonly Queue<double> _ramHistory = new(MaxHistoryPoints);

    private ulong _prevIdle, _prevKernel, _prevUser;
    private bool _hasCpuBaseline;
    private long _prevNetSent, _prevNetRecv;
    private long _prevNetTick;
    private bool _hasNetBaseline;

    private string _cachedGpuName = string.Empty;
    private double _cachedVramTotalGiB;
    private double _cachedSharedVramTotalGiB;
    private string _cachedAdapterLuidKey = string.Empty;
    private bool _dxgiResolved;
    private TimeSpan _prevOwnCpu;
    private long _prevOwnCpuTick;
    private bool _hasOwnCpuBaseline;

    private AmdAdlProbe? _adlProbe;
    private PdhProbe? _pdhProbe;
    private bool _probesInitialized;
    private bool _disposed;

    public SystemTelemetrySnapshot? Latest { get; private set; }

    /// <summary>
    /// Lazy-initializes native ADL2/PDH handles only when System Monitor is actually sampled,
    /// keeping idle startup memory & handle count minimal.
    /// </summary>
    private void EnsureProbesInitialized()
    {
        if (_probesInitialized || _disposed) return;
        _probesInitialized = true;
        _adlProbe = new AmdAdlProbe();
        // Only open the heavy wildcard PDH GPU Engine counter when AMD ADL2 does not provide GPU%
        _pdhProbe = new PdhProbe(includeGpuEngineCounter: !_adlProbe.HasGpuActivitySupport);
    }

    /// <summary>
    /// Releases heavy native sensor handles when System Monitor is closed/idle for an extended period.
    /// </summary>
    public void ReleaseHeavyProbes()
    {
        if (!_probesInitialized) return;
        _probesInitialized = false;
        _adlProbe?.Dispose();
        _adlProbe = null;
        _pdhProbe?.Dispose();
        _pdhProbe = null;
    }

    /// <summary>
    /// Samples all live system metrics once (strictly read-only).
    /// </summary>
    public SystemTelemetrySnapshot SampleOnce()
    {
        EnsureProbesInitialized();

        double cpuPct = ReadCpuPercent();
        var (cpuCurMhz, cpuMaxMhz) = ReadCpuFrequencyMhz();
        var (ownWsMiB, ownPrivMiB, ownCpuPct) = ReadOwnProcessFootprint();
        var (ramUsed, ramTotal, ramPct) = ReadMemory();
        var (gpuName, vramTotalGiB, sharedVramTotalGiB, luidKey, capacityOk) = ReadDxgiAdapterCapacity();

        // Single PDH collect pass per sample cycle (avoids redundant kernel calls & short-delta noise)
        _pdhProbe?.CollectOnce();

        // Read REAL system-wide dedicated VRAM usage via PDH \GPU Adapter Memory(<matched_luid>)\Dedicated Usage
        // AND separate Shared GPU Memory via PDH \GPU Adapter Memory(<matched_luid>)\Shared Usage (never conflated!).
        double? dedicatedUsedBytes = _pdhProbe?.SampleDedicatedVramBytes(luidKey);
        double? sharedUsedBytes = _pdhProbe?.SampleSharedVramBytes(luidKey);
        bool vramUsageOk = capacityOk && vramTotalGiB > 0 && dedicatedUsedBytes.HasValue;
        bool sharedVramUsageOk = capacityOk && sharedVramTotalGiB > 0 && sharedUsedBytes.HasValue;
        const double gib = 1024.0 * 1024.0 * 1024.0;
        double vramUsedGiB = vramUsageOk ? Math.Clamp(dedicatedUsedBytes!.Value / gib, 0.0, vramTotalGiB) : 0.0;
        double vramFreeGiB = vramUsageOk ? Math.Max(0.0, vramTotalGiB - vramUsedGiB) : 0.0;
        double vramPct = vramUsageOk && vramTotalGiB > 0 ? Math.Clamp((vramUsedGiB / vramTotalGiB) * 100.0, 0.0, 100.0) : 0.0;
        double sharedVramUsedGiB = sharedVramUsageOk ? Math.Clamp(sharedUsedBytes!.Value / gib, 0.0, sharedVramTotalGiB) : 0.0;
        string vramStatus = vramUsageOk
            ? $"PDH Dedicated ({luidKey})"
            : (capacityOk ? "Dedicated usage counter unavailable" : "DXGI adapter unavailable");

        var (adlGpuPct, adlTempC, adlDiag) = _adlProbe?.Sample() ?? (null, null, "ADL unavailable");

        double? gpuPct = adlGpuPct ?? _pdhProbe?.SampleGpuPercent(luidKey);
        string gpuUsageStatus = gpuPct.HasValue
            ? (adlGpuPct.HasValue ? "AMD ADL2" : "PDH GPU Engine")
            : "Unavailable";

        double? gpuTemp = adlTempC;
        string gpuTempStatus = gpuTemp.HasValue ? "AMD ADL2" : adlDiag;

        // CPU temperature on Windows desktop CPUs requires kernel-level MSR/SMU driver access;
        // we never install drivers or demand admin, so report missing sensor explicitly.
        double? cpuTemp = null;
        string cpuTempStatus = "Requires kernel sensor driver";

        var (diskLabel, diskUsed, diskTotal, diskPct) = ReadPrimaryDisk();
        double? diskAct = _pdhProbe?.SampleDiskActivityPercent();
        var (netDown, netUp) = ReadNetworkThroughput();
        var uptime = TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64));

        EnqueueBounded(_cpuHistory, cpuPct);
        EnqueueBounded(_gpuHistory, gpuPct ?? 0.0);
        EnqueueBounded(_ramHistory, ramPct);

        var snap = new SystemTelemetrySnapshot(
            TimestampUtc: DateTime.UtcNow,
            CpuPercent: cpuPct,
            CpuTempCelsius: cpuTemp,
            CpuTempStatus: cpuTempStatus,
            GpuName: gpuName,
            GpuPercent: gpuPct,
            GpuUsageStatus: gpuUsageStatus,
            GpuTempCelsius: gpuTemp,
            GpuTempStatus: gpuTempStatus,
            VramUsedGiB: vramUsedGiB,
            VramTotalGiB: vramTotalGiB,
            VramAvailable: capacityOk,
            RamUsedGiB: ramUsed,
            RamTotalGiB: ramTotal,
            RamPercent: ramPct,
            DiskLabel: diskLabel,
            DiskUsedGiB: diskUsed,
            DiskTotalGiB: diskTotal,
            DiskUsedPercent: diskPct,
            DiskActivityPercent: diskAct,
            NetDownKBps: netDown,
            NetUpKBps: netUp,
            Uptime: uptime,
            CpuHistory: _cpuHistory.ToArray(),
            GpuHistory: _gpuHistory.ToArray(),
            RamHistory: _ramHistory.ToArray(),
            VramUsageAvailable: vramUsageOk,
            VramFreeGiB: vramFreeGiB,
            VramUsedPercent: vramPct,
            VramStatus: vramStatus,
            GpuAdapterLuidKey: luidKey,
            SharedVramUsedGiB: sharedVramUsedGiB,
            SharedVramTotalGiB: sharedVramTotalGiB,
            SharedVramUsageAvailable: sharedVramUsageOk,
            CpuCurrentMhz: cpuCurMhz,
            CpuMaxMhz: cpuMaxMhz,
            OwnWorkingSetMiB: ownWsMiB,
            OwnPrivateMiB: ownPrivMiB,
            OwnCpuPercent: ownCpuPct);

        Latest = snap;
        return snap;
    }

    public void ResetHistory()
    {
        _cpuHistory.Clear();
        _gpuHistory.Clear();
        _ramHistory.Clear();
        _hasCpuBaseline = false;
        _hasNetBaseline = false;
    }

    /// <summary>
    /// Formats a Win32 LUID (64-bit packed LowPart + HighPart) into the exact Windows PDH instance prefix:
    /// luid_0x{HighPart:X8}_0x{LowPart:X8}
    /// </summary>
    public static string FormatAdapterLuidKey(long adapterLuid)
    {
        uint low = unchecked((uint)(adapterLuid & 0xFFFFFFFFL));
        uint high = unchecked((uint)((adapterLuid >> 32) & 0xFFFFFFFFL));
        return $"luid_0x{high:X8}_0x{low:X8}";
    }

    private static void EnqueueBounded(Queue<double> q, double val)
    {
        if (q.Count >= MaxHistoryPoints) q.Dequeue();
        q.Enqueue(val);
    }

    private double ReadCpuPercent()
    {
        if (!GetSystemTimes(out FILETIME idleFt, out FILETIME kernelFt, out FILETIME userFt))
            return 0.0;

        ulong idle = ToUInt64(idleFt);
        ulong kernel = ToUInt64(kernelFt);
        ulong user = ToUInt64(userFt);

        if (!_hasCpuBaseline)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasCpuBaseline = true;
            return 0.0;
        }

        ulong dIdle = idle - _prevIdle;
        ulong dKernel = kernel - _prevKernel;
        ulong dUser = user - _prevUser;
        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        ulong total = dKernel + dUser;
        if (total == 0) return 0.0;
        double busy = (double)(total > dIdle ? total - dIdle : 0UL);
        return Math.Clamp((busy / total) * 100.0, 0.0, 100.0);
    }

    private static (double UsedGiB, double TotalGiB, double Percent) ReadMemory()
    {
        var st = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref st) || st.ullTotalPhys == 0)
            return (0, 0, 0);

        const double gib = 1024.0 * 1024.0 * 1024.0;
        double total = st.ullTotalPhys / gib;
        double avail = st.ullAvailPhys / gib;
        double used = Math.Max(0, total - avail);
        double pct = Math.Clamp((used / total) * 100.0, 0.0, 100.0);
        return (used, total, pct);
    }

    private static (string Label, double UsedGiB, double TotalGiB, double Percent) ReadPrimaryDisk()
    {
        try
        {
            string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var drive = new DriveInfo(sysRoot);
            if (drive.IsReady && drive.TotalSize > 0)
            {
                const double gib = 1024.0 * 1024.0 * 1024.0;
                double total = drive.TotalSize / gib;
                double free = drive.AvailableFreeSpace / gib;
                double used = Math.Max(0, total - free);
                double pct = Math.Clamp((used / total) * 100.0, 0.0, 100.0);
                return (sysRoot.TrimEnd('\\'), used, total, pct);
            }
        }
        catch { }
        return ("C:", 0, 0, 0);
    }

    private (double DownKBps, double UpKBps) ReadNetworkThroughput()
    {
        long totalRecv = 0;
        long totalSent = 0;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    continue;
                var stats = ni.GetIPStatistics();
                totalRecv += stats.BytesReceived;
                totalSent += stats.BytesSent;
            }
        }
        catch { }

        long nowTick = Environment.TickCount64;
        if (!_hasNetBaseline)
        {
            _prevNetRecv = totalRecv;
            _prevNetSent = totalSent;
            _prevNetTick = nowTick;
            _hasNetBaseline = true;
            return (0, 0);
        }

        double dtSec = Math.Max(0.1, (nowTick - _prevNetTick) / 1000.0);
        double downKB = Math.Max(0, (totalRecv - _prevNetRecv) / 1024.0 / dtSec);
        double upKB = Math.Max(0, (totalSent - _prevNetSent) / 1024.0 / dtSec);

        _prevNetRecv = totalRecv;
        _prevNetSent = totalSent;
        _prevNetTick = nowTick;
        return (downKB, upKB);
    }

    /// <summary>
    /// Reads the physical discrete GPU's Name, Adapter LUID, and Physical Dedicated VRAM Capacity from DXGI.
    /// Cached once resolved to avoid per-second DXGI factory creation and native allocations.
    /// Does NOT read IDXGIAdapter3::QueryVideoMemoryInfo (which only reports process-local usage).
    /// </summary>
    private (string GpuName, double TotalGiB, double SharedTotalGiB, string AdapterLuidKey, bool Ok) ReadDxgiAdapterCapacity()
    {
        if (_dxgiResolved && _cachedVramTotalGiB > 0)
            return (_cachedGpuName, _cachedVramTotalGiB, _cachedSharedVramTotalGiB, _cachedAdapterLuidKey, true);

        IntPtr factoryPtr = IntPtr.Zero;
        try
        {
            Guid factoryIid = new("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
            if (CreateDXGIFactory1(ref factoryIid, out factoryPtr) != 0 || factoryPtr == IntPtr.Zero)
                return (_cachedGpuName, _cachedVramTotalGiB, _cachedSharedVramTotalGiB, _cachedAdapterLuidKey, false);

            var enumAdapters1 = GetSlot<FnEnumAdapters1>(factoryPtr, 12);
            ulong maxDedicated = 0;
            ulong bestShared = 0;
            string bestName = string.Empty;
            long bestLuid = 0;
            bool foundHardware = false;

            for (uint i = 0; i < 8; i++)
            {
                if (enumAdapters1(factoryPtr, i, out IntPtr adapter1) != 0 || adapter1 == IntPtr.Zero)
                    break;

                try
                {
                    var getDesc1 = GetSlot<FnGetDesc1>(adapter1, 10);
                    if (getDesc1(adapter1, out DXGI_ADAPTER_DESC1 desc) == 0)
                    {
                        bool isSoftware = (desc.Flags & 2u) != 0; // DXGI_ADAPTER_FLAG_SOFTWARE
                        ulong vram = (ulong)desc.DedicatedVideoMemory;
                        if (!isSoftware && (!foundHardware || vram > maxDedicated))
                        {
                            foundHardware = true;
                            maxDedicated = vram;
                            bestShared = (ulong)desc.SharedSystemMemory;
                            bestName = (desc.Description ?? string.Empty).Trim();
                            bestLuid = desc.AdapterLuid;
                        }
                    }
                }
                finally
                {
                    Marshal.Release(adapter1);
                }
            }

            if (!foundHardware)
                return (string.Empty, 0, 0, string.Empty, false);

            const double gib = 1024.0 * 1024.0 * 1024.0;
            _cachedGpuName = bestName;
            _cachedVramTotalGiB = maxDedicated / gib;
            _cachedSharedVramTotalGiB = bestShared / gib;
            _cachedAdapterLuidKey = FormatAdapterLuidKey(bestLuid);
            _dxgiResolved = true;
            return (_cachedGpuName, _cachedVramTotalGiB, _cachedSharedVramTotalGiB, _cachedAdapterLuidKey, true);
        }
        catch
        {
            return (_cachedGpuName, _cachedVramTotalGiB, _cachedSharedVramTotalGiB, _cachedAdapterLuidKey, false);
        }
        finally
        {
            if (factoryPtr != IntPtr.Zero) Marshal.Release(factoryPtr);
        }
    }

    /// <summary>
    /// Reads real CPU current and max frequency (MHz) via documented user-mode CallNtPowerInformation(ProcessorInformation).
    /// Zero kernel drivers, zero admin privileges; returns (null, null) honestly if unavailable.
    /// </summary>
    private static (double? CurrentMhz, double? MaxMhz) ReadCpuFrequencyMhz()
    {
        try
        {
            int count = Math.Clamp(Environment.ProcessorCount, 1, 128);
            int structSize = Marshal.SizeOf<PROCESSOR_POWER_INFORMATION>();
            int bufSize = count * structSize;
            IntPtr buf = Marshal.AllocHGlobal(bufSize);
            try
            {
                // InformationLevel 11 = ProcessorInformation
                if (CallNtPowerInformation(11, IntPtr.Zero, 0, buf, bufSize) != 0)
                    return (null, null);

                double sumCur = 0, maxMhz = 0;
                int valid = 0;
                for (int i = 0; i < count; i++)
                {
                    var info = Marshal.PtrToStructure<PROCESSOR_POWER_INFORMATION>(IntPtr.Add(buf, i * structSize));
                    if (info.CurrentMhz > 0)
                    {
                        sumCur += info.CurrentMhz;
                        valid++;
                    }
                    if (info.MaxMhz > maxMhz) maxMhz = info.MaxMhz;
                }
                return (valid > 0 ? Math.Round(sumCur / valid, 0) : null, maxMhz > 0 ? maxMhz : null);
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        catch
        {
            return (null, null);
        }
    }

    private (double WsMiB, double PrivMiB, double CpuPct) ReadOwnProcessFootprint()
    {
        try
        {
            using var proc = System.Diagnostics.Process.GetCurrentProcess();
            double ws = proc.WorkingSet64 / (1024.0 * 1024.0);
            double priv = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
            TimeSpan curCpu = proc.TotalProcessorTime;
            long nowTick = Environment.TickCount64;

            double cpuPct = 0.0;
            if (_hasOwnCpuBaseline)
            {
                double dtMs = Math.Max(1.0, nowTick - _prevOwnCpuTick);
                double dCpuMs = Math.Max(0.0, (curCpu - _prevOwnCpu).TotalMilliseconds);
                cpuPct = Math.Clamp(dCpuMs / (dtMs * Math.Max(1, Environment.ProcessorCount)) * 100.0, 0.0, 100.0);
            }
            _prevOwnCpu = curCpu;
            _prevOwnCpuTick = nowTick;
            _hasOwnCpuBaseline = true;
            return (Math.Round(ws, 1), Math.Round(priv, 1), Math.Round(cpuPct, 2));
        }
        catch
        {
            return (0, 0, 0);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESSOR_POWER_INFORMATION
    {
        public uint Number;
        public uint MaxMhz;
        public uint CurrentMhz;
        public uint MhzLimit;
        public uint MaxIdleState;
        public uint CurrentIdleState;
    }

    [DllImport("powrprof.dll")]
    private static extern int CallNtPowerInformation(
        int InformationLevel,
        IntPtr InputBuffer,
        int InputBufferLength,
        IntPtr OutputBuffer,
        int OutputBufferLength);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseHeavyProbes();
    }

    // --- Native Win32 & DXGI Helpers ---
    private static ulong ToUInt64(FILETIME ft) => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;

    private static T GetSlot<T>(IntPtr ptr, int slot) where T : Delegate
    {
        IntPtr vt = Marshal.ReadIntPtr(ptr);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vt, slot * IntPtr.Size));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME { public uint dwLowDateTime; public uint dwHighDateTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public UIntPtr DedicatedVideoMemory;
        public UIntPtr DedicatedSystemMemory;
        public UIntPtr SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnEnumAdapters1(IntPtr self, uint index, out IntPtr adapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnGetDesc1(IntPtr self, out DXGI_ADAPTER_DESC1 desc);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

    // --- Optional User-Mode AMD ADL2 Probe (reads real GPU temp & activity on AMD Adrenalin drivers without admin) ---
    private sealed class AmdAdlProbe : IDisposable
    {
        private IntPtr _dll;
        private IntPtr _context;
        private int _adapterIndex = -1;
        private AdlAllocDelegate? _allocPin;
        private FnAdl2Destroy? _destroyFn;
        private FnAdl2OverdriveNTemp? _odnTempFn;
        private FnAdl2OverdriveNPerf? _odnPerfFn;
        private FnAdl2PmLogGet? _pmLogFn;
        private IntPtr _pmLogBuffer;
        private bool _available;
        private string _diag = "AMD ADL not initialized";

        public bool HasGpuActivitySupport => _available && (_pmLogFn is not null || _odnPerfFn is not null);

        private const int PmLogBufSize = 2052; // int size + 256 * (int supported, int value)

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr AdlAllocDelegate(int size);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FnAdl2Create(AdlAllocDelegate alloc, int enumConnectedOnly, out IntPtr context);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FnAdl2Destroy(IntPtr context);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FnAdl2NumAdapters(IntPtr context, out int count);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FnAdl2AdapterActive(IntPtr context, int adapterIndex, out int status);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FnAdl2OverdriveNTemp(IntPtr context, int adapterIndex, int tempType, out int tempMilliC);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FnAdl2OverdriveNPerf(IntPtr context, int adapterIndex, out ADLODNPerformanceStatus status);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FnAdl2PmLogGet(IntPtr context, int adapterIndex, IntPtr outputBuffer);

        [StructLayout(LayoutKind.Sequential)]
        private struct ADLODNPerformanceStatus
        {
            public int iCoreClock;
            public int iMemoryClock;
            public int iDCEFClock;
            public int iGFXClock;
            public int iUVDClock;
            public int iVCEClock;
            public int iGPUActivityPercent;
            public int iCurrentCorePerformanceLevel;
            public int iCurrentMemoryPerformanceLevel;
            public int iCurrentDCEFPerformanceLevel;
            public int iCurrentGFXPerformanceLevel;
            public int iUVDPerformanceLevel;
            public int iVCEPerformanceLevel;
            public int iCurrentBusSpeed;
            public int iCurrentBusLanes;
            public int iMaximumBusLanes;
            public int iVDDC;
            public int iVDDCI;
        }

        public AmdAdlProbe()
        {
            try
            {
                if (!NativeLibrary.TryLoad("atiadlxx.dll", out _dll))
                {
                    _diag = "atiadlxx.dll not present";
                    return;
                }

                if (!NativeLibrary.TryGetExport(_dll, "ADL2_Main_Control_Create", out IntPtr pCreate) ||
                    !NativeLibrary.TryGetExport(_dll, "ADL2_Main_Control_Destroy", out IntPtr pDestroy) ||
                    !NativeLibrary.TryGetExport(_dll, "ADL2_Adapter_NumberOfAdapters_Get", out IntPtr pNum))
                {
                    _diag = "ADL2 entry points missing";
                    return;
                }

                var create = Marshal.GetDelegateForFunctionPointer<FnAdl2Create>(pCreate);
                _destroyFn = Marshal.GetDelegateForFunctionPointer<FnAdl2Destroy>(pDestroy);
                var numFn = Marshal.GetDelegateForFunctionPointer<FnAdl2NumAdapters>(pNum);

                _allocPin = size => Marshal.AllocHGlobal(size);
                if (create(_allocPin, 1, out _context) != 0 || _context == IntPtr.Zero)
                {
                    _diag = "ADL2 context init failed";
                    return;
                }

                if (numFn(_context, out int count) != 0 || count <= 0)
                {
                    _diag = "No AMD ADL adapters found";
                    return;
                }

                _adapterIndex = 0;
                if (NativeLibrary.TryGetExport(_dll, "ADL2_Adapter_Active_Get", out IntPtr pActive))
                {
                    var activeFn = Marshal.GetDelegateForFunctionPointer<FnAdl2AdapterActive>(pActive);
                    for (int i = 0; i < count; i++)
                    {
                        if (activeFn(_context, i, out int st) == 0 && st == 1)
                        {
                            _adapterIndex = i;
                            break;
                        }
                    }
                }

                if (NativeLibrary.TryGetExport(_dll, "ADL2_OverdriveN_Temperature_Get", out IntPtr pTemp))
                    _odnTempFn = Marshal.GetDelegateForFunctionPointer<FnAdl2OverdriveNTemp>(pTemp);
                if (NativeLibrary.TryGetExport(_dll, "ADL2_OverdriveN_PerformanceStatus_Get", out IntPtr pPerf))
                    _odnPerfFn = Marshal.GetDelegateForFunctionPointer<FnAdl2OverdriveNPerf>(pPerf);
                if (NativeLibrary.TryGetExport(_dll, "ADL2_New_QueryPMLogData_Get", out IntPtr pPmLog))
                {
                    _pmLogFn = Marshal.GetDelegateForFunctionPointer<FnAdl2PmLogGet>(pPmLog);
                    _pmLogBuffer = Marshal.AllocHGlobal(PmLogBufSize);
                }

                _available = _odnTempFn is not null || _odnPerfFn is not null || _pmLogFn is not null;
                _diag = _available ? "AMD ADL2 active" : "ADL2 sensor exports unavailable";
            }
            catch (Exception ex)
            {
                _diag = $"ADL2 unavailable ({ex.Message})";
            }
        }

        private static readonly byte[] ZeroPmLog = new byte[PmLogBufSize];

        public (double? GpuPct, double? TempC, string Diag) Sample()
        {
            if (!_available || _context == IntPtr.Zero || _adapterIndex < 0)
                return (null, null, _diag);

            double? tempC = null;
            double? gpuPct = null;

            if (_pmLogFn is not null && _pmLogBuffer != IntPtr.Zero)
            {
                try
                {
                    Marshal.Copy(ZeroPmLog, 0, _pmLogBuffer, PmLogBufSize);
                    Marshal.WriteInt32(_pmLogBuffer, 0, PmLogBufSize);
                    if (_pmLogFn(_context, _adapterIndex, _pmLogBuffer) == 0)
                    {
                        // Official AMD adl_defines.h ADL_PMLOG_SENSORS indices:
                        // 8 = ADL_PMLOG_TEMPERATURE_EDGE (°C), 19 = ADL_PMLOG_INFO_ACTIVITY_GFX (%)
                        const int AdlPmLogTemperatureEdge = 8;
                        const int AdlPmLogInfoActivityGfx = 19;

                        int edgeSupp = Marshal.ReadInt32(_pmLogBuffer, 4 + AdlPmLogTemperatureEdge * 8);
                        int edgeVal = Marshal.ReadInt32(_pmLogBuffer, 4 + AdlPmLogTemperatureEdge * 8 + 4);
                        if (edgeSupp != 0 && edgeVal > 0 && edgeVal < 130) tempC = edgeVal;

                        int gfxSupp = Marshal.ReadInt32(_pmLogBuffer, 4 + AdlPmLogInfoActivityGfx * 8);
                        int gfxVal = Marshal.ReadInt32(_pmLogBuffer, 4 + AdlPmLogInfoActivityGfx * 8 + 4);
                        if (gfxSupp != 0 && gfxVal >= 0 && gfxVal <= 100) gpuPct = gfxVal;
                    }
                }
                catch { }
            }

            try
            {
                if (!tempC.HasValue && _odnTempFn is not null && _odnTempFn(_context, _adapterIndex, 1, out int milliC) == 0 && milliC > 0 && milliC < 150000)
                {
                    tempC = milliC / 1000.0;
                }
            }
            catch { }

            try
            {
                if (!gpuPct.HasValue && _odnPerfFn is not null && _odnPerfFn(_context, _adapterIndex, out var st) == 0 && st.iGPUActivityPercent >= 0 && st.iGPUActivityPercent <= 100)
                {
                    gpuPct = st.iGPUActivityPercent;
                }
            }
            catch { }

            string diag = tempC.HasValue ? "AMD ADL2" : "AMD ADL2 thermal sensor unavailable";
            return (gpuPct, tempC, diag);
        }

        public void Dispose()
        {
            if (_pmLogBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_pmLogBuffer);
                _pmLogBuffer = IntPtr.Zero;
            }
            if (_context != IntPtr.Zero && _destroyFn is not null)
            {
                try { _destroyFn(_context); } catch { }
                _context = IntPtr.Zero;
            }
            if (_dll != IntPtr.Zero)
            {
                NativeLibrary.Free(_dll);
                _dll = IntPtr.Zero;
            }
        }
    }

    // --- Native Windows PDH Probe (user-mode Disk %, GPU Engine %, and System-Wide Dedicated GPU Adapter Memory) ---
    private sealed class PdhProbe : IDisposable
    {
        private const uint PDH_FMT_DOUBLE = 0x00000200;
        private const int PDH_MORE_DATA = unchecked((int)0x800007D2);

        private IntPtr _query;
        private IntPtr _diskCounter;
        private IntPtr _gpuCounter;
        private IntPtr _vramDedicatedCounter;
        private IntPtr _vramSharedCounter;
        private bool _collectedOnce;

        public PdhProbe(bool includeGpuEngineCounter = true)
        {
            try
            {
                if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0 || _query == IntPtr.Zero)
                    return;

                _ = PdhAddEnglishCounter(_query, @"\PhysicalDisk(_Total)\% Disk Time", IntPtr.Zero, out _diskCounter);
                if (includeGpuEngineCounter)
                {
                    _ = PdhAddEnglishCounter(_query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _gpuCounter);
                }
                _ = PdhAddEnglishCounter(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out _vramDedicatedCounter);
                _ = PdhAddEnglishCounter(_query, @"\GPU Adapter Memory(*)\Shared Usage", IntPtr.Zero, out _vramSharedCounter);
                PdhCollectQueryData(_query);
            }
            catch { }
        }

        public void CollectOnce()
        {
            if (_query == IntPtr.Zero) return;
            try
            {
                if (PdhCollectQueryData(_query) == 0)
                    _collectedOnce = true;
            }
            catch { }
        }

        public double? SampleDiskActivityPercent()
        {
            if (_query == IntPtr.Zero || _diskCounter == IntPtr.Zero || !_collectedOnce) return null;
            try
            {
                if (PdhGetFormattedCounterValue(_diskCounter, PDH_FMT_DOUBLE, out _, out PDH_FMT_COUNTERVALUE val) == 0 && val.CStatus == 0)
                    return Math.Clamp(val.doubleValue, 0.0, 100.0);
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Reads system-wide dedicated VRAM bytes strictly for the single physical adapter matching <paramref name="adapterLuidKey"/>.
        /// Never reads Shared Usage, never sums across different adapters or duplicate physical nodes.
        /// Returns null honestly if the counter is inaccessible.
        /// </summary>
        public double? SampleDedicatedVramBytes(string adapterLuidKey) =>
            SampleAdapterMemoryCounterBytes(_vramDedicatedCounter, adapterLuidKey);

        public double? SampleSharedVramBytes(string adapterLuidKey) =>
            SampleAdapterMemoryCounterBytes(_vramSharedCounter, adapterLuidKey);

        private double? SampleAdapterMemoryCounterBytes(IntPtr counter, string adapterLuidKey)
        {
            if (_query == IntPtr.Zero || counter == IntPtr.Zero || !_collectedOnce) return null;
            try
            {
                uint bufSize = 0, itemCount = 0;
                int hr = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref bufSize, ref itemCount, IntPtr.Zero);
                if (hr != PDH_MORE_DATA || bufSize == 0 || itemCount == 0) return null;

                IntPtr buf = Marshal.AllocHGlobal((int)bufSize);
                try
                {
                    if (PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref bufSize, ref itemCount, buf) != 0)
                        return null;

                    int stride = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
                    double? exactPhys0Match = null;
                    double? luidMatch = null;
                    double? maxPositiveAdapter = null;

                    for (int i = 0; i < itemCount; i++)
                    {
                        var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(IntPtr.Add(buf, i * stride));
                        if (item.FmtValue.CStatus != 0 || double.IsNaN(item.FmtValue.doubleValue) || item.FmtValue.doubleValue < 0)
                            continue;

                        string instName = item.szName != IntPtr.Zero ? (Marshal.PtrToStringUni(item.szName) ?? string.Empty) : string.Empty;

                        if (!string.IsNullOrEmpty(adapterLuidKey) &&
                            instName.Contains(adapterLuidKey, StringComparison.OrdinalIgnoreCase))
                        {
                            // Exact adapter LUID match: prefer phys_0 exclusively to guarantee zero double-counting
                            if (instName.EndsWith("_phys_0", StringComparison.OrdinalIgnoreCase))
                            {
                                exactPhys0Match = item.FmtValue.doubleValue;
                                break;
                            }
                            luidMatch ??= item.FmtValue.doubleValue;
                        }
                        else if (string.IsNullOrEmpty(adapterLuidKey) && item.FmtValue.doubleValue > 0)
                        {
                            if (!maxPositiveAdapter.HasValue || item.FmtValue.doubleValue > maxPositiveAdapter.Value)
                                maxPositiveAdapter = item.FmtValue.doubleValue;
                        }
                    }

                    return exactPhys0Match ?? luidMatch ?? maxPositiveAdapter;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
            catch { }
            return null;
        }

        public double? SampleGpuPercent(string adapterLuidKey)
        {
            if (_query == IntPtr.Zero || _gpuCounter == IntPtr.Zero || !_collectedOnce) return null;
            try
            {
                uint bufSize = 0, itemCount = 0;
                int hr = PdhGetFormattedCounterArray(_gpuCounter, PDH_FMT_DOUBLE, ref bufSize, ref itemCount, IntPtr.Zero);
                if (hr != PDH_MORE_DATA || bufSize == 0 || itemCount == 0) return null;

                IntPtr buf = Marshal.AllocHGlobal((int)bufSize);
                try
                {
                    if (PdhGetFormattedCounterArray(_gpuCounter, PDH_FMT_DOUBLE, ref bufSize, ref itemCount, buf) != 0)
                        return null;

                    int stride = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
                    double sum = 0.0;
                    for (int i = 0; i < itemCount; i++)
                    {
                        var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(IntPtr.Add(buf, i * stride));
                        if (item.FmtValue.CStatus != 0 || item.FmtValue.doubleValue <= 0) continue;

                        if (!string.IsNullOrEmpty(adapterLuidKey))
                        {
                            string instName = item.szName != IntPtr.Zero ? (Marshal.PtrToStringUni(item.szName) ?? string.Empty) : string.Empty;
                            if (!instName.Contains(adapterLuidKey, StringComparison.OrdinalIgnoreCase))
                                continue;
                        }

                        sum += item.FmtValue.doubleValue;
                    }
                    return Math.Clamp(sum, 0.0, 100.0);
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
            catch { }
            return null;
        }

        public void Dispose()
        {
            if (_query != IntPtr.Zero)
            {
                try { PdhCloseQuery(_query); } catch { }
                _query = IntPtr.Zero;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PDH_FMT_COUNTERVALUE
        {
            public uint CStatus;
            public double doubleValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PDH_FMT_COUNTERVALUE_ITEM
        {
            public IntPtr szName;
            public PDH_FMT_COUNTERVALUE FmtValue;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhAddEnglishCounter(IntPtr query, string fullCounterPath, IntPtr userData, out IntPtr counter);

        [DllImport("pdh.dll")]
        private static extern int PdhCollectQueryData(IntPtr query);

        [DllImport("pdh.dll")]
        private static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, ref uint itemCount, IntPtr itemBuffer);

        [DllImport("pdh.dll")]
        private static extern int PdhCloseQuery(IntPtr query);
    }
}
