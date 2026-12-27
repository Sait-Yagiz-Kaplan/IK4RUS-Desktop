using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Widgets;

// ==================== WIDGET 10 — NETWORK (ADAPTERS, SESSION TOTALS, AUTO UNITS) ====================

public sealed record NetworkAdapterSummary(string Id, string Name, OperationalStatus Status, long BytesReceived, long BytesSent);

public sealed class NetworkWidgetTracker
{
    private long _sessionBaselineRecv;
    private long _sessionBaselineSent;
    private bool _hasBaseline;
    private readonly Queue<double> _downHistoryKBps = new(32);

    public string? SelectedAdapterId { get; set; }
    public long SessionTotalReceivedBytes { get; private set; }
    public long SessionTotalSentBytes { get; private set; }
    public IReadOnlyList<double> DownHistoryKBps => _downHistoryKBps.ToList();

    public static IReadOnlyList<NetworkAdapterSummary> GetAvailableAdapters()
    {
        var list = new List<NetworkAdapterSummary>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;
                var stats = nic.GetIPStatistics();
                list.Add(new NetworkAdapterSummary(nic.Id, nic.Name, nic.OperationalStatus, stats.BytesReceived, stats.BytesSent));
            }
        }
        catch { }
        return list;
    }

    public void RecordSample(double downKBps, long currentTotalRecvBytes, long currentTotalSentBytes)
    {
        if (!_hasBaseline)
        {
            _sessionBaselineRecv = currentTotalRecvBytes;
            _sessionBaselineSent = currentTotalSentBytes;
            _hasBaseline = true;
        }
        SessionTotalReceivedBytes = Math.Max(0, currentTotalRecvBytes - _sessionBaselineRecv);
        SessionTotalSentBytes = Math.Max(0, currentTotalSentBytes - _sessionBaselineSent);

        if (_downHistoryKBps.Count >= 32) _downHistoryKBps.Dequeue();
        _downHistoryKBps.Enqueue(Math.Max(0, downKBps));
    }

    public static string FormatSpeedAuto(double kilobytesPerSecond)
    {
        double kb = Math.Max(0, kilobytesPerSecond);
        if (kb >= 1024.0 * 1024.0) return $"{kb / (1024.0 * 1024.0):F2} GB/s";
        if (kb >= 1024.0) return $"{kb / 1024.0:F2} MB/s";
        if (kb >= 1.0) return $"{kb:F1} KB/s";
        return $"{kb * 1024.0:F0} B/s";
    }

    public static string FormatBytesAuto(long bytes)
    {
        double b = Math.Max(0, bytes);
        if (b >= 1024.0 * 1024.0 * 1024.0) return $"{b / (1024.0 * 1024.0 * 1024.0):F2} GiB";
        if (b >= 1024.0 * 1024.0) return $"{b / (1024.0 * 1024.0):F1} MiB";
        if (b >= 1024.0) return $"{b / 1024.0:F1} KiB";
        return $"{b:F0} B";
    }
}

// ==================== WIDGET 11 — STORAGE (ALL FIXED DISKS + LOW-SPACE ALERT) ====================

public sealed record DiskDriveStatus(
    string Name,
    string VolumeLabel,
    double UsedGiB,
    double FreeGiB,
    double TotalGiB,
    double UsedPercent,
    bool IsLowSpaceWarning);

public static class StorageWidgetEngine
{
    public static IReadOnlyList<DiskDriveStatus> ReadDrives(double lowSpaceWarningThresholdPercent = 85.0)
    {
        double threshold = Math.Clamp(lowSpaceWarningThresholdPercent, 50.0, 99.0);
        var list = new List<DiskDriveStatus>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (!d.IsReady || d.DriveType != DriveType.Fixed || d.TotalSize <= 0)
                    continue;
                double totalGiB = d.TotalSize / (1024.0 * 1024.0 * 1024.0);
                double freeGiB = d.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                double usedGiB = Math.Max(0, totalGiB - freeGiB);
                double pct = totalGiB > 0 ? Math.Clamp(usedGiB / totalGiB * 100.0, 0, 100) : 0;
                list.Add(new DiskDriveStatus(d.Name, d.VolumeLabel ?? string.Empty, usedGiB, freeGiB, totalGiB, pct, pct >= threshold));
            }
        }
        catch { }
        return list;
    }
}

// ==================== WIDGET 14 — APP DOCK & WIDGET 15 — QUICK FOLDERS ====================

public sealed class AppDockEntry
{
    public string Id { get; set; } = "dock-" + Guid.NewGuid().ToString("N")[..8];
    public string DisplayName { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string ProcessNameHint { get; set; } = string.Empty;
    public bool IsFavorite { get; set; } = true;
}

public sealed class AppDockStore
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly List<AppDockEntry> _entries = [];

    public event Action? EntriesChanged;

    public AppDockStore(string dataDirectory)
    {
        _path = Path.Combine(dataDirectory, "widget_app_dock.json");
        var loaded = AtomicJsonStore.LoadWithRecovery<List<AppDockEntry>>(_path);
        if (loaded.Value is not null) _entries.AddRange(loaded.Value);
    }

    public IReadOnlyList<AppDockEntry> Entries
    {
        get { lock (_gate) return _entries.ToList(); }
    }

    public AppDockEntry AddFromPath(string filePath)
    {
        string normalized = filePath.Trim();
        lock (_gate)
        {
            var existing = _entries.FirstOrDefault(e => e.TargetPath.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) return existing;

            string name = Path.GetFileNameWithoutExtension(normalized);
            var entry = new AppDockEntry
            {
                DisplayName = string.IsNullOrWhiteSpace(name) ? normalized : name,
                TargetPath = normalized,
                ProcessNameHint = name
            };
            _entries.Add(entry);
            AtomicJsonStore.SaveAtomic(_path, _entries);
            EntriesChanged?.Invoke();
            return entry;
        }
    }

    public bool Remove(string id)
    {
        bool ok;
        lock (_gate)
        {
            ok = _entries.RemoveAll(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (ok) AtomicJsonStore.SaveAtomic(_path, _entries);
        }
        if (ok) EntriesChanged?.Invoke();
        return ok;
    }

    public bool ToggleFavorite(string id)
    {
        bool ok = false;
        lock (_gate)
        {
            var item = _entries.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (item is not null)
            {
                item.IsFavorite = !item.IsFavorite;
                AtomicJsonStore.SaveAtomic(_path, _entries);
                ok = true;
            }
        }
        if (ok) EntriesChanged?.Invoke();
        return ok;
    }

    public bool Rename(string id, string newDisplayName)
    {
        if (string.IsNullOrWhiteSpace(newDisplayName)) return false;
        bool ok = false;
        lock (_gate)
        {
            var item = _entries.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (item is not null)
            {
                item.DisplayName = newDisplayName.Trim();
                AtomicJsonStore.SaveAtomic(_path, _entries);
                ok = true;
            }
        }
        if (ok) EntriesChanged?.Invoke();
        return ok;
    }

    public bool Reorder(int fromIndex, int toIndex)
    {
        bool ok;
        lock (_gate)
        {
            if (fromIndex < 0 || fromIndex >= _entries.Count || toIndex < 0 || toIndex >= _entries.Count) return false;
            var item = _entries[fromIndex];
            _entries.RemoveAt(fromIndex);
            _entries.Insert(toIndex, item);
            AtomicJsonStore.SaveAtomic(_path, _entries);
            ok = true;
        }
        if (ok) EntriesChanged?.Invoke();
        return ok;
    }

    public static bool LaunchEntry(AppDockEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.TargetPath)) return false;
        if (!File.Exists(entry.TargetPath) && !Directory.Exists(entry.TargetPath)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(entry.TargetPath) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    public static bool IsEntryRunning(AppDockEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.ProcessNameHint)) return false;
        try { return Process.GetProcessesByName(entry.ProcessNameHint).Length > 0; }
        catch { return false; }
    }
}

public sealed class QuickFolderEntry
{
    public string Id { get; set; } = "fld-" + Guid.NewGuid().ToString("N")[..8];
    public string DisplayName { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public string IconKey { get; set; } = "IconFolder";
}

public sealed class QuickFoldersStore
{
    public static readonly IReadOnlyList<string> AvailableIconKeys =
    [
        "IconFolder", "IconDocuments", "IconDownloads", "IconDesktop", "IconCommand", "IconMusic", "IconPin", "IconStorage"
    ];

    private readonly object _gate = new();
    private readonly string _path;
    private readonly List<QuickFolderEntry> _folders = [];

    public event Action? FoldersChanged;

    public QuickFoldersStore(string dataDirectory)
    {
        _path = Path.Combine(dataDirectory, "widget_quick_folders.json");
        var loaded = AtomicJsonStore.LoadWithRecovery<List<QuickFolderEntry>>(_path);
        if (loaded.Value is not null) _folders.AddRange(loaded.Value);
    }

    public IReadOnlyList<QuickFolderEntry> Folders
    {
        get { lock (_gate) return _folders.ToList(); }
    }

    public QuickFolderEntry AddFolder(string folderPath, string? iconKey = null, string? customDisplayName = null)
    {
        string normalized = folderPath.Trim();
        lock (_gate)
        {
            var existing = _folders.FirstOrDefault(f => f.FolderPath.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) return existing;

            string name = !string.IsNullOrWhiteSpace(customDisplayName)
                ? customDisplayName.Trim()
                : Path.GetFileName(normalized.TrimEnd('\\', '/'));
            var entry = new QuickFolderEntry
            {
                DisplayName = string.IsNullOrWhiteSpace(name) ? normalized : name,
                FolderPath = normalized,
                IconKey = string.IsNullOrWhiteSpace(iconKey) ? "IconFolder" : iconKey
            };
            _folders.Add(entry);
            AtomicJsonStore.SaveAtomic(_path, _folders);
            FoldersChanged?.Invoke();
            return entry;
        }
    }

    public bool Remove(string id)
    {
        bool ok;
        lock (_gate)
        {
            ok = _folders.RemoveAll(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (ok) AtomicJsonStore.SaveAtomic(_path, _folders);
        }
        if (ok) FoldersChanged?.Invoke();
        return ok;
    }

    public bool Rename(string id, string newDisplayName)
    {
        if (string.IsNullOrWhiteSpace(newDisplayName)) return false;
        bool ok = false;
        lock (_gate)
        {
            var item = _folders.FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (item is not null)
            {
                item.DisplayName = newDisplayName.Trim();
                AtomicJsonStore.SaveAtomic(_path, _folders);
                ok = true;
            }
        }
        if (ok) FoldersChanged?.Invoke();
        return ok;
    }

    public bool SetIcon(string id, string iconKey)
    {
        if (string.IsNullOrWhiteSpace(iconKey)) return false;
        bool ok = false;
        lock (_gate)
        {
            var item = _folders.FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (item is not null)
            {
                item.IconKey = iconKey.Trim();
                AtomicJsonStore.SaveAtomic(_path, _folders);
                ok = true;
            }
        }
        if (ok) FoldersChanged?.Invoke();
        return ok;
    }

    public static bool OpenFolder(QuickFolderEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.FolderPath) || !Directory.Exists(entry.FolderPath)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(entry.FolderPath) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    public static IReadOnlyList<string> ReadPreviewEntries(string folderPath, int maxItems = 12)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return [];
        try
        {
            return Directory.EnumerateFileSystemEntries(folderPath)
                .Take(Math.Clamp(maxItems, 1, 32))
                .Select(Path.GetFileName)
                .Where(n => !string.IsNullOrEmpty(n))
                .Cast<string>()
                .ToList();
        }
        catch { return []; }
    }
}

// ==================== WIDGET 17 — PHOTO FRAME (SLIDESHOW + BOUNDED LRU CACHE) ====================

public sealed class PhotoFrameEngine
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".webp"
    };

    private readonly BoundedLruCache<string, byte[]> _thumbnailCache = new(capacity: 16, StringComparer.OrdinalIgnoreCase);
    private readonly BoundedLruCache<string, System.Windows.Media.Imaging.BitmapSource> _bitmapCache = new(capacity: 12, StringComparer.OrdinalIgnoreCase);
    private List<string> _orderedFiles = [];
    private List<string> _files = [];
    private int _index;

    public string FolderPath { get; private set; } = string.Empty;
    public bool Shuffle { get; set; }
    public string FitMode { get; set; } = "Fill"; // Fit | Fill | Crop
    public int IntervalSeconds { get; set; } = 15;
    public int PhotoCount => _files.Count;
    public int CurrentIndex => _files.Count == 0 ? 0 : (_index % _files.Count);
    public int CachedThumbnailCount => _thumbnailCache.Count;
    public int CachedBitmapCount => _bitmapCache.Count;

    public int LoadFolder(string folderPath)
    {
        FolderPath = folderPath;
        _index = 0;
        _bitmapCache.Clear();
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            _orderedFiles = [];
            _files = [];
            return 0;
        }
        _orderedFiles = Directory.EnumerateFiles(folderPath)
            .Where(f => SupportedExtensions.Contains(Path.GetExtension(f)))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Take(500)
            .ToList();
        RebuildOrder();
        return _files.Count;
    }

    public void SetShuffle(bool shuffle, int? deterministicSeed = null)
    {
        Shuffle = shuffle;
        string? current = GetCurrentPhotoPath();
        RebuildOrder(deterministicSeed);
        if (current is not null)
        {
            int idx = _files.FindIndex(f => f.Equals(current, StringComparison.OrdinalIgnoreCase));
            _index = idx >= 0 ? idx : 0;
        }
    }

    private void RebuildOrder(int? seed = null)
    {
        if (!Shuffle || _orderedFiles.Count <= 1)
        {
            _files = [.. _orderedFiles];
            return;
        }
        var copy = new List<string>(_orderedFiles);
        var rng = seed.HasValue ? new Random(seed.Value) : Random.Shared;
        for (int i = copy.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }
        _files = copy;
    }

    public string? GetCurrentPhotoPath() => _files.Count == 0 ? null : _files[_index % _files.Count];

    public string? AdvanceNext()
    {
        if (_files.Count == 0) return null;
        _index = (_index + 1) % _files.Count;
        return _files[_index];
    }

    public string? AdvancePrevious()
    {
        if (_files.Count == 0) return null;
        _index = (_index - 1 + _files.Count) % _files.Count;
        return _files[_index];
    }

    public System.Windows.Media.Imaging.BitmapSource? LoadDecodedPhoto(string? path, int maxDecodeWidth = 640)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        string key = $"{path}|{maxDecodeWidth}";
        if (_bitmapCache.TryGet(key, out var cached) && cached is not null)
            return cached;

        try
        {
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length == 0 || raw.Length > 32 * 1024 * 1024) return null;
            using var ms = new MemoryStream(raw, writable: false);
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile;
            bmp.DecodePixelWidth = Math.Clamp(maxDecodeWidth, 128, 1280);
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            _bitmapCache.Set(key, bmp);
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public void ClearCaches()
    {
        _thumbnailCache.Clear();
        _bitmapCache.Clear();
    }

    public void CacheThumbnail(string path, byte[] bytes) => _thumbnailCache.Set(path, bytes);
    public bool TryGetCachedThumbnail(string path, out byte[] bytes) => _thumbnailCache.TryGet(path, out bytes);
}

// ==================== WIDGET 18 — BATTERY (HONEST DESKTOP NO-POLLING) ====================

public sealed record BatteryStatusSnapshot(
    bool HasBattery,
    bool IsAcPowerOnline,
    bool IsCharging,
    int? BatteryPercent,
    bool IsLowBatteryWarning,
    bool ShouldPollPeriodically,
    string StatusMessage);

public static class BatteryInfoService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    public static BatteryStatusSnapshot ReadSystemBattery(int lowBatteryThresholdPercent = 20)
    {
        try
        {
            if (!GetSystemPowerStatus(out var st))
                return new BatteryStatusSnapshot(false, true, false, null, false, false, "Pil bilgisi okunamadı");

            return EvaluateRawStatus(st.ACLineStatus, st.BatteryFlag, st.BatteryLifePercent, lowBatteryThresholdPercent);
        }
        catch
        {
            return new BatteryStatusSnapshot(false, true, false, null, false, false, "Pil bilgisi bu ortamda erişilemez");
        }
    }

    public static BatteryStatusSnapshot EvaluateRawStatus(
        byte acLineStatus, byte batteryFlag, byte batteryLifePercent, int lowThresholdPercent = 20)
    {
        bool acOnline = acLineStatus == 1;
        bool noBattery = (batteryFlag & 128) != 0 || batteryFlag == 255 || batteryLifePercent == 255;
        if (noBattery)
        {
            // Honest desktop behavior: zero unnecessary battery polling on AC-only desktops!
            return new BatteryStatusSnapshot(
                HasBattery: false,
                IsAcPowerOnline: acOnline,
                IsCharging: false,
                BatteryPercent: null,
                IsLowBatteryWarning: false,
                ShouldPollPeriodically: false,
                StatusMessage: "Masaüstü güç (pil yok)");
        }

        int pct = Math.Clamp((int)batteryLifePercent, 0, 100);
        bool charging = (batteryFlag & 8) != 0;
        bool low = !charging && pct <= Math.Clamp(lowThresholdPercent, 5, 50);
        string msg = charging ? $"Şarj oluyor · %{pct}" : $"Pil · %{pct}";
        return new BatteryStatusSnapshot(true, acOnline, charging, pct, low, ShouldPollPeriodically: true, msg);
    }
}
