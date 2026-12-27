using System.IO;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Settings;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Core.WindowsIntegration;

/// <summary>
/// Abstraction over user-scope HKCU registry operations so all Explorer context menu
/// and opt-in autostart logic is 100% testable headlessly without touching the host Windows registry.
/// Strictly HKCU-only — never writes to HKLM or requires Administrator elevation.
/// </summary>
public interface IUserRegistryStore
{
    void SetStringValue(string hkcuSubKeyPath, string valueName, string value);
    string? GetStringValue(string hkcuSubKeyPath, string valueName);
    void DeleteValueIfExists(string hkcuSubKeyPath, string valueName);
    void DeleteSubKeyTreeIfExists(string hkcuSubKeyPath);
    bool SubKeyExists(string hkcuSubKeyPath);
}

public sealed class HkcuRegistryStore : IUserRegistryStore
{
    public void SetStringValue(string hkcuSubKeyPath, string valueName, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(hkcuSubKeyPath, writable: true);
        key?.SetValue(valueName, value, RegistryValueKind.String);
    }

    public string? GetStringValue(string hkcuSubKeyPath, string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(hkcuSubKeyPath, writable: false);
        return key?.GetValue(valueName)?.ToString();
    }

    public void DeleteValueIfExists(string hkcuSubKeyPath, string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(hkcuSubKeyPath, writable: true);
        if (key?.GetValue(valueName) is not null)
            key.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public void DeleteSubKeyTreeIfExists(string hkcuSubKeyPath)
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(hkcuSubKeyPath, throwOnMissingSubKey: false);
        }
        catch { }
    }

    public bool SubKeyExists(string hkcuSubKeyPath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(hkcuSubKeyPath, writable: false);
        return key is not null;
    }
}

public sealed class InMemoryUserRegistryStore : IUserRegistryStore
{
    private readonly Dictionary<string, Dictionary<string, string>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> SubKeys => _keys.Keys;

    public void SetStringValue(string hkcuSubKeyPath, string valueName, string value)
    {
        string norm = Normalize(hkcuSubKeyPath);
        if (!_keys.TryGetValue(norm, out var vals))
        {
            vals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _keys[norm] = vals;
        }
        vals[valueName ?? string.Empty] = value;
    }

    public string? GetStringValue(string hkcuSubKeyPath, string valueName)
    {
        string norm = Normalize(hkcuSubKeyPath);
        return _keys.TryGetValue(norm, out var vals) && vals.TryGetValue(valueName ?? string.Empty, out string? v)
            ? v
            : null;
    }

    public void DeleteValueIfExists(string hkcuSubKeyPath, string valueName)
    {
        string norm = Normalize(hkcuSubKeyPath);
        if (_keys.TryGetValue(norm, out var vals))
            vals.Remove(valueName ?? string.Empty);
    }

    public void DeleteSubKeyTreeIfExists(string hkcuSubKeyPath)
    {
        string norm = Normalize(hkcuSubKeyPath);
        string prefix = norm + @"\";
        foreach (string k in _keys.Keys.Where(k => k.Equals(norm, StringComparison.OrdinalIgnoreCase) || k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            _keys.Remove(k);
    }

    public bool SubKeyExists(string hkcuSubKeyPath) => _keys.ContainsKey(Normalize(hkcuSubKeyPath));

    private static string Normalize(string path) => path.Trim().Trim('\\');
}

public enum ExplorerShellActionKind
{
    None,
    AddToShelf,
    QuickPreview,
    SetWallpaper,
    OpenTheme
}

public sealed record ExplorerShellCommand(ExplorerShellActionKind Action, string TargetPath);

/// <summary>
/// Parses safe, user-initiated CLI arguments forwarded by Explorer context menus
/// (--shelf-add, --quick-preview, --set-wallpaper, --open-theme).
/// Never executes shell commands, scripts, or paths with traversal.
/// </summary>
public static class ExplorerShellCommandParser
{
    public static ExplorerShellCommand? TryParse(string[]? args)
    {
        if (args is null || args.Length < 2) return null;
        string flag = args[0].Trim();
        string rawTarget = args[1].Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(rawTarget) || rawTarget.Contains("..", StringComparison.Ordinal))
            return null;

        var action = flag.ToLowerInvariant() switch
        {
            "--shelf-add" => ExplorerShellActionKind.AddToShelf,
            "--quick-preview" => ExplorerShellActionKind.QuickPreview,
            "--set-wallpaper" => ExplorerShellActionKind.SetWallpaper,
            "--open-theme" => ExplorerShellActionKind.OpenTheme,
            _ => ExplorerShellActionKind.None
        };

        if (action == ExplorerShellActionKind.None) return null;
        if (action == ExplorerShellActionKind.OpenTheme &&
            Ik4rusPackageService.DetectKindFromPath(rawTarget) != Ik4rusPackageKind.Theme)
            return null;

        return new ExplorerShellCommand(action, rawTarget);
    }
}

public sealed record ExplorerContextMenuOptions(
    bool EnableAddToShelf,
    bool EnableQuickPreview,
    bool EnableSetWallpaper,
    bool EnableOpenTheme);

/// <summary>
/// Opt-in, strictly reversible HKCU user-scope Windows Explorer context menu & autostart manager
/// (Section 15 / REQ-15-01 & REQ-15-02).
/// Zero HKLM writes, zero shell DLL injection, zero admin elevation required.
/// </summary>
public sealed class WindowsShellIntegrationManager
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunValueName = "IK4RUS.Desktop";

    private static readonly string[] WallpaperExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".mp4", ".wmv", ".mov"];

    private readonly IUserRegistryStore _registry;

    public WindowsShellIntegrationManager(IUserRegistryStore? registryStore = null)
    {
        _registry = registryStore ?? new HkcuRegistryStore();
    }

    public void SetAutostartEnabled(bool enabled, string executablePath)
    {
        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
                throw new ArgumentException("Executable path required to enable autostart.", nameof(executablePath));
            _registry.SetStringValue(RunKeyPath, RunValueName, $"\"{executablePath.Trim()}\"");
        }
        else
        {
            _registry.DeleteValueIfExists(RunKeyPath, RunValueName);
        }
    }

    public bool IsAutostartEnabled() =>
        !string.IsNullOrWhiteSpace(_registry.GetStringValue(RunKeyPath, RunValueName));

    public void ApplyExplorerContextMenus(ExplorerContextMenuOptions options, string executablePath, bool isTurkish = true)
    {
        string safeExe = executablePath.Trim();

        // 1. Add to IK4RUS Shelf (files + folders)
        ApplyVerb(@"Software\Classes\*\shell\IK4RUS.ShelfAdd", options.EnableAddToShelf,
            isTurkish ? "IK4RUS Shelf'e ekle" : "Add to IK4RUS Shelf", safeExe, "--shelf-add");
        ApplyVerb(@"Software\Classes\Directory\shell\IK4RUS.ShelfAdd", options.EnableAddToShelf,
            isTurkish ? "IK4RUS Shelf'e ekle" : "Add to IK4RUS Shelf", safeExe, "--shelf-add");

        // 2. Quick Preview with IK4RUS (files + folders)
        ApplyVerb(@"Software\Classes\*\shell\IK4RUS.QuickPreview", options.EnableQuickPreview,
            isTurkish ? "IK4RUS ile önizle" : "Quick Preview with IK4RUS", safeExe, "--quick-preview");
        ApplyVerb(@"Software\Classes\Directory\shell\IK4RUS.QuickPreview", options.EnableQuickPreview,
            isTurkish ? "IK4RUS ile önizle" : "Quick Preview with IK4RUS", safeExe, "--quick-preview");

        // 3. Set as IK4RUS Wallpaper (supported media extensions only)
        foreach (string ext in WallpaperExtensions)
        {
            ApplyVerb($@"Software\Classes\SystemFileAssociations\{ext}\shell\IK4RUS.SetWallpaper",
                options.EnableSetWallpaper,
                isTurkish ? "IK4RUS Wallpaper olarak kullan" : "Use as IK4RUS Wallpaper",
                safeExe, "--set-wallpaper");
        }

        // 4. Open .iktheme with IK4RUS
        ApplyVerb(@"Software\Classes\SystemFileAssociations\.iktheme\shell\IK4RUS.OpenTheme",
            options.EnableOpenTheme,
            isTurkish ? "IK4RUS ile tema aç" : "Open Theme in IK4RUS",
            safeExe, "--open-theme");
    }

    public void RemoveAllExplorerContextMenus()
    {
        ApplyExplorerContextMenus(new ExplorerContextMenuOptions(false, false, false, false), string.Empty);
    }

    public ExplorerContextMenuOptions ReadRegisteredContextMenus()
    {
        return new ExplorerContextMenuOptions(
            EnableAddToShelf: _registry.SubKeyExists(@"Software\Classes\*\shell\IK4RUS.ShelfAdd"),
            EnableQuickPreview: _registry.SubKeyExists(@"Software\Classes\*\shell\IK4RUS.QuickPreview"),
            EnableSetWallpaper: _registry.SubKeyExists(@"Software\Classes\SystemFileAssociations\.png\shell\IK4RUS.SetWallpaper"),
            EnableOpenTheme: _registry.SubKeyExists(@"Software\Classes\SystemFileAssociations\.iktheme\shell\IK4RUS.OpenTheme"));
    }

    private void ApplyVerb(string verbRootKey, bool enabled, string displayLabel, string exePath, string cliFlag)
    {
        if (!enabled)
        {
            _registry.DeleteSubKeyTreeIfExists(verbRootKey);
            return;
        }

        if (string.IsNullOrWhiteSpace(exePath)) return;
        _registry.SetStringValue(verbRootKey, string.Empty, displayLabel);
        _registry.SetStringValue(verbRootKey, "Icon", $"\"{exePath}\",0");
        _registry.SetStringValue($@"{verbRootKey}\command", string.Empty, $"\"{exePath}\" {cliFlag} \"%1\"");
    }
}

public enum SystemLifecycleEventKind
{
    PowerSuspend,
    PowerResume,
    SessionLock,
    SessionUnlock,
    ExplorerRestarted,
    MonitorHotplug,
    DpiChanged
}

public sealed record SystemLifecycleEventRecord(
    SystemLifecycleEventKind Kind,
    DateTime TimestampUtc,
    string Detail);

/// <summary>
/// Central Windows OS lifecycle & integration coordinator (Section 15 / REQ-15-01):
/// Unifies Sleep/Wake, Lock/Unlock, Explorer restart recovery, Monitor hotplug, DPI changes,
/// and global hotkey conflict diagnostics without touching game processes or anti-cheat systems.
/// </summary>
public sealed class WindowsIntegrationCoordinator : IDisposable
{
    private readonly Ik4rusServiceHub _hub;
    private readonly List<SystemLifecycleEventRecord> _eventLog = [];
    private readonly Dictionary<string, (double ScaleX, double ScaleY)> _lastDpiByDevice = new(StringComparer.OrdinalIgnoreCase);
    private bool _osHooked;
    private bool _isSuspended;
    private bool _isSessionLocked;
    private bool _disposed;

    public bool IsSuspended => _isSuspended;
    public bool IsSessionLocked => _isSessionLocked;
    public IReadOnlyList<SystemLifecycleEventRecord> RecentEvents => _eventLog;

    public event Action<SystemLifecycleEventRecord>? LifecycleEventOccurred;
    public event Action<string, double, double>? MonitorDpiChanged;

    public WindowsIntegrationCoordinator(Ik4rusServiceHub hub)
    {
        _hub = hub;
        SnapshotMonitorDpi(hub.DesktopIntegration.GetCurrentMonitors());
    }

    /// <summary>
    /// Subscribes to standard .NET/Win32 SystemEvents (PowerModeChanged, SessionSwitch, DisplaySettingsChanged).
    /// Call only in live interactive app runtime — headless tests drive handlers directly.
    /// </summary>
    public void AttachSystemEvents()
    {
        if (_osHooked || _disposed) return;
        _osHooked = true;
        SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
        SystemEvents.SessionSwitch += OnSystemSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnSystemDisplaySettingsChanged;
    }

    public void HandlePowerSuspend()
    {
        _isSuspended = true;
        _hub.Performance.SetScreenOffOrLocked(true);
        _hub.DesktopIntegration.NotifySessionLockChanged(true);
        Record(SystemLifecycleEventKind.PowerSuspend, "System entering sleep/suspend; pausing renders, wallpaper & heavy probes");
    }

    public void HandlePowerResume(IReadOnlyList<MonitorInfoModel>? refreshedMonitors = null)
    {
        _isSuspended = false;
        if (!_isSessionLocked)
        {
            _hub.Performance.SetScreenOffOrLocked(false);
            _hub.DesktopIntegration.NotifySessionLockChanged(false);
        }
        if (refreshedMonitors is not null)
            HandleMonitorTopologyOrDpiChange(refreshedMonitors);
        Record(SystemLifecycleEventKind.PowerResume, "System resumed from sleep; restored active render state");
    }

    public void HandleSessionLock()
    {
        _isSessionLocked = true;
        _hub.Performance.SetScreenOffOrLocked(true);
        _hub.DesktopIntegration.NotifySessionLockChanged(true);
        Record(SystemLifecycleEventKind.SessionLock, "Session locked; paused background rendering");
    }

    public void HandleSessionUnlock()
    {
        _isSessionLocked = false;
        if (!_isSuspended)
        {
            _hub.Performance.SetScreenOffOrLocked(false);
            _hub.DesktopIntegration.NotifySessionLockChanged(false);
        }
        Record(SystemLifecycleEventKind.SessionUnlock, "Session unlocked; resumed active modules");
    }

    public void HandleExplorerRestarted()
    {
        _hub.DesktopIntegration.NotifyExplorerRestarted();
        Record(SystemLifecycleEventKind.ExplorerRestarted, "Explorer TaskbarCreated received; notified desktop canvas & tray recovery");
    }

    public void HandleMonitorTopologyOrDpiChange(IReadOnlyList<MonitorInfoModel> monitors)
    {
        var dpiChanges = new List<string>();
        foreach (var m in monitors)
        {
            if (_lastDpiByDevice.TryGetValue(m.DeviceName, out var prev))
            {
                if (Math.Abs(prev.ScaleX - m.ScaleX) > 0.005 || Math.Abs(prev.ScaleY - m.ScaleY) > 0.005)
                {
                    dpiChanges.Add($"{m.DeviceName}:{prev.ScaleX:F2}->{m.ScaleX:F2}");
                    MonitorDpiChanged?.Invoke(m.DeviceName, m.ScaleX, m.ScaleY);
                }
            }
            _lastDpiByDevice[m.DeviceName] = (m.ScaleX, m.ScaleY);
        }

        if (dpiChanges.Count > 0)
            Record(SystemLifecycleEventKind.DpiChanged, $"DPI scale changed: {string.Join(", ", dpiChanges)}");

        Record(SystemLifecycleEventKind.MonitorHotplug, $"Monitor topology updated ({monitors.Count} display(s))");
    }

    public static IReadOnlyList<(string ActionA, string ActionB, string Binding)> DetectAllConfiguredHotkeyConflicts(AppSettings s)
    {
        var bindings = new List<(string ActionName, HotkeyBinding Binding, bool Enabled)>
        {
            ("CommandSpace", new HotkeyBinding(s.CommandSpaceModifiers, s.CommandSpaceKey), true),
            ("Reposition", new HotkeyBinding(s.RepositionModifiers, s.RepositionKey), true),
            ("ControlCenter", new HotkeyBinding(s.ControlCenterModifiers, s.ControlCenterKey), true),
            ("Shelf", new HotkeyBinding(s.ShelfModifiers, s.ShelfKey), s.EnableShelfModule),
            ("Clipboard", new HotkeyBinding(s.ClipboardModifiers, s.ClipboardKey), s.EnableClipboardHistory),
            ("Workspaces", new HotkeyBinding(s.WorkspacesModifiers, s.WorkspacesKey), s.EnableWorkspacesModule),
            ("CanvasEdit", new HotkeyBinding(s.CanvasEditModifiers, s.CanvasEditKey), s.EnableDesktopCanvas)
        };
        return GlobalHotkeyService.DetectBindingConflicts(bindings);
    }

    private void SnapshotMonitorDpi(IReadOnlyList<MonitorInfoModel> monitors)
    {
        foreach (var m in monitors)
            _lastDpiByDevice[m.DeviceName] = (m.ScaleX, m.ScaleY);
    }

    private void OnSystemPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) HandlePowerSuspend();
        else if (e.Mode == PowerModes.Resume) HandlePowerResume(_hub.DesktopIntegration.RefreshMonitors());
    }

    private void OnSystemSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            HandleSessionLock();
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
            HandleSessionUnlock();
    }

    private void OnSystemDisplaySettingsChanged(object? sender, EventArgs e)
    {
        HandleMonitorTopologyOrDpiChange(_hub.DesktopIntegration.RefreshMonitors());
    }

    private void Record(SystemLifecycleEventKind kind, string detail)
    {
        var rec = new SystemLifecycleEventRecord(kind, DateTime.UtcNow, detail);
        _eventLog.Add(rec);
        if (_eventLog.Count > 64) _eventLog.RemoveAt(0);
        LifecycleEventOccurred?.Invoke(rec);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_osHooked)
        {
            SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSystemSessionSwitch;
            SystemEvents.DisplaySettingsChanged -= OnSystemDisplaySettingsChanged;
            _osHooked = false;
        }
    }
}
