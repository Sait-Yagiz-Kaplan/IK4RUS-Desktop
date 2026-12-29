using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Corners;

public enum ScreenCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public sealed class SmartCornerBinding
{
    public string Id { get; set; } = "sc-" + Guid.NewGuid().ToString("N")[..8];
    public string MonitorDevice { get; set; } = string.Empty; // Empty = Global default for all monitors
    public ScreenCorner Corner { get; set; } = ScreenCorner.TopLeft;
    public QuickWheelActionKind ActionKind { get; set; } = QuickWheelActionKind.None;
    public string ActionTarget { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;

    public SmartCornerBinding DeepClone() => new()
    {
        Id = Id,
        MonitorDevice = MonitorDevice,
        Corner = Corner,
        ActionKind = ActionKind,
        ActionTarget = ActionTarget,
        Enabled = Enabled
    };
}

public sealed class SmartCornersConfig
{
    public int DwellMs { get; set; } = 280;                // 100..1500
    public int CooldownMs { get; set; } = 900;             // 300..5000
    public int CornerSizeDip { get; set; } = 10;           // 4..32
    public int HysteresisExitDip { get; set; } = 36;       // 16..96
    public bool GuardSharedMonitorSeams { get; set; } = true;
    public bool SuppressInFullscreen { get; set; } = true;
    public bool SuppressInGaming { get; set; } = true;
    public List<string> ExcludedProcesses { get; set; } = [];

    public SmartCornersConfig DeepClone() => new()
    {
        DwellMs = Math.Clamp(DwellMs, 100, 1500),
        CooldownMs = Math.Clamp(CooldownMs, 300, 5000),
        CornerSizeDip = Math.Clamp(CornerSizeDip, 4, 32),
        HysteresisExitDip = Math.Clamp(HysteresisExitDip, 16, 96),
        GuardSharedMonitorSeams = GuardSharedMonitorSeams,
        SuppressInFullscreen = SuppressInFullscreen,
        SuppressInGaming = SuppressInGaming,
        ExcludedProcesses = [.. ExcludedProcesses]
    };
}

public sealed record SmartCornerHit(
    MonitorInfoModel? Monitor,
    ScreenCorner? Corner,
    bool BlockedBySharedSeam);

public sealed record SmartCornerTriggerEvent(
    MonitorInfoModel Monitor,
    ScreenCorner Corner,
    SmartCornerBinding Binding,
    long TriggeredAtMs);

internal sealed class SmartCornersStoreDocument
{
    public int FormatVersion { get; set; } = 1;
    public SmartCornersConfig Config { get; set; } = new();
    public List<SmartCornerBinding> Bindings { get; set; } = [];
}

/// <summary>
/// Pure multi-monitor / mixed-DPI corner geometry and shared-seam guard math for Smart Corners (#3).
/// </summary>
public static class SmartCornerGeometry
{
    public static SmartCornerHit DetectCorner(
        int screenX,
        int screenY,
        IReadOnlyList<MonitorInfoModel> monitors,
        int cornerSizeDip,
        bool guardSharedSeams)
    {
        if (monitors is null || monitors.Count == 0)
            return new SmartCornerHit(null, null, false);

        MonitorInfoModel? mon = null;
        for (int i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            if (screenX >= m.PixelLeft && screenX < m.PixelLeft + m.PixelWidth &&
                screenY >= m.PixelTop && screenY < m.PixelTop + m.PixelHeight)
            {
                mon = m;
                break;
            }
        }

        if (mon is null)
            return new SmartCornerHit(null, null, false);

        double scaleX = mon.ScaleX > 0 ? mon.ScaleX : 1.0;
        double scaleY = mon.ScaleY > 0 ? mon.ScaleY : 1.0;
        int sizePxX = Math.Max(4, (int)Math.Round(Math.Clamp(cornerSizeDip, 4, 32) * scaleX));
        int sizePxY = Math.Max(4, (int)Math.Round(Math.Clamp(cornerSizeDip, 4, 32) * scaleY));

        int dxLeft = screenX - mon.PixelLeft;
        int dxRight = (mon.PixelLeft + mon.PixelWidth - 1) - screenX;
        int dyTop = screenY - mon.PixelTop;
        int dyBottom = (mon.PixelTop + mon.PixelHeight - 1) - screenY;

        ScreenCorner? corner = null;
        if (dxLeft <= sizePxX && dyTop <= sizePxY) corner = ScreenCorner.TopLeft;
        else if (dxRight <= sizePxX && dyTop <= sizePxY) corner = ScreenCorner.TopRight;
        else if (dxLeft <= sizePxX && dyBottom <= sizePxY) corner = ScreenCorner.BottomLeft;
        else if (dxRight <= sizePxX && dyBottom <= sizePxY) corner = ScreenCorner.BottomRight;

        if (!corner.HasValue)
            return new SmartCornerHit(mon, null, false);

        if (guardSharedSeams && IsSharedSeamCorner(mon, corner.Value, monitors, sizePxX, sizePxY))
            return new SmartCornerHit(mon, null, BlockedBySharedSeam: true);

        return new SmartCornerHit(mon, corner.Value, BlockedBySharedSeam: false);
    }

    public static bool IsWithinHysteresisZone(
        int screenX,
        int screenY,
        MonitorInfoModel mon,
        ScreenCorner corner,
        int hysteresisExitDip)
    {
        double scaleX = mon.ScaleX > 0 ? mon.ScaleX : 1.0;
        double scaleY = mon.ScaleY > 0 ? mon.ScaleY : 1.0;
        int exitPxX = Math.Max(12, (int)Math.Round(Math.Clamp(hysteresisExitDip, 16, 96) * scaleX));
        int exitPxY = Math.Max(12, (int)Math.Round(Math.Clamp(hysteresisExitDip, 16, 96) * scaleY));

        int cornerX = corner is ScreenCorner.TopLeft or ScreenCorner.BottomLeft
            ? mon.PixelLeft
            : mon.PixelLeft + mon.PixelWidth - 1;
        int cornerY = corner is ScreenCorner.TopLeft or ScreenCorner.TopRight
            ? mon.PixelTop
            : mon.PixelTop + mon.PixelHeight - 1;

        return Math.Abs(screenX - cornerX) <= exitPxX && Math.Abs(screenY - cornerY) <= exitPxY;
    }

    public static bool IsSharedSeamCorner(
        MonitorInfoModel current,
        ScreenCorner corner,
        IReadOnlyList<MonitorInfoModel> monitors,
        int sizePxX,
        int sizePxY)
    {
        if (monitors.Count <= 1) return false;

        int monLeft = current.PixelLeft;
        int monRight = current.PixelLeft + current.PixelWidth;
        int monTop = current.PixelTop;
        int monBottom = current.PixelTop + current.PixelHeight;

        bool isLeft = corner is ScreenCorner.TopLeft or ScreenCorner.BottomLeft;
        bool isTop = corner is ScreenCorner.TopLeft or ScreenCorner.TopRight;
        int cornerEdgeX = isLeft ? monLeft : monRight;
        int cornerEdgeY = isTop ? monTop : monBottom;

        const int seamTolerance = 6;

        for (int i = 0; i < monitors.Count; i++)
        {
            var other = monitors[i];
            if (string.Equals(other.DeviceName, current.DeviceName, StringComparison.OrdinalIgnoreCase))
                continue;

            int oLeft = other.PixelLeft;
            int oRight = other.PixelLeft + other.PixelWidth;
            int oTop = other.PixelTop;
            int oBottom = other.PixelTop + other.PixelHeight;

            // Adjacent horizontally right at this corner's vertical band
            int otherFacingX = isLeft ? oRight : oLeft;
            bool touchesHoriz = Math.Abs(otherFacingX - cornerEdgeX) <= seamTolerance &&
                                oTop <= cornerEdgeY + sizePxY + seamTolerance &&
                                oBottom >= cornerEdgeY - sizePxY - seamTolerance;
            if (touchesHoriz) return true;

            // Adjacent vertically right at this corner's horizontal band
            int otherFacingY = isTop ? oBottom : oTop;
            bool touchesVert = Math.Abs(otherFacingY - cornerEdgeY) <= seamTolerance &&
                               oLeft <= cornerEdgeX + sizePxX + seamTolerance &&
                               oRight >= cornerEdgeX - sizePxX - seamTolerance;
            if (touchesVert) return true;
        }

        return false;
    }
}

/// <summary>
/// V3.0 Smart Corners Service (Feature #3):
/// - Configurable per-monitor corner actions (with global fallback).
/// - Dwell timing, cooldown/debounce, re-entry hysteresis arming, and shared multi-monitor seam guard.
/// - Strictly opt-in (default OFF), driven by SharedPointerCoordinator (zero dedicated hooks or idle polling).
/// </summary>
public sealed class SmartCornersService : IIk4rusService
{
    public const int MaxBindings = 64;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly List<SmartCornerBinding> _bindings = [];
    private SmartCornersConfig _config = new();

    private bool _isEnabled;
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;

    // Live dwell / hysteresis tracking state
    private MonitorInfoModel? _pendingMonitor;
    private ScreenCorner? _pendingCorner;
    private SmartCornerBinding? _pendingBinding;
    private long _dwellEnterMs;

    private bool _needsExitRearm;
    private MonitorInfoModel? _disarmedMonitor;
    private ScreenCorner _disarmedCorner;
    private long _lastTriggerMs = -100_000;

    public string ServiceId => "SmartCornersService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => 0;
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled => _isEnabled;
    public bool HasPendingDwell { get { lock (_gate) return _isEnabled && _pendingCorner.HasValue; } }

    public event Action? ConfigChanged;
    public event Action<SmartCornerTriggerEvent>? CornerTriggered;

    public SmartCornersService(string dataDirectory, bool enabled = false)
    {
        _storePath = Path.Combine(dataDirectory, "smart_corners.json");
        _isEnabled = enabled;
        _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        LoadOrSeed();
    }

    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            _isEnabled = enabled;
            if (!enabled) ResetTrackingLocked();
            _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        }
        ConfigChanged?.Invoke();
    }

    public SmartCornersConfig GetConfig()
    {
        lock (_gate) return _config.DeepClone();
    }

    public void UpdateConfig(Action<SmartCornersConfig> mutator)
    {
        lock (_gate)
        {
            mutator(_config);
            _config = _config.DeepClone();
            SaveLocked();
        }
        ConfigChanged?.Invoke();
    }

    public IReadOnlyList<SmartCornerBinding> GetBindings()
    {
        lock (_gate) return _bindings.Select(b => b.DeepClone()).ToList();
    }

    public SmartCornerBinding? ResolveBinding(string? monitorDevice, ScreenCorner corner)
    {
        string dev = (monitorDevice ?? string.Empty).Trim();
        lock (_gate)
        {
            if (!string.IsNullOrEmpty(dev))
            {
                var exact = _bindings.FirstOrDefault(b =>
                    b.Corner == corner &&
                    !string.IsNullOrWhiteSpace(b.MonitorDevice) &&
                    b.MonitorDevice.Equals(dev, StringComparison.OrdinalIgnoreCase));
                if (exact is not null)
                    return exact.Enabled && exact.ActionKind != QuickWheelActionKind.None ? exact.DeepClone() : null;
            }

            var global = _bindings.FirstOrDefault(b =>
                b.Corner == corner &&
                string.IsNullOrWhiteSpace(b.MonitorDevice));
            return global is not null && global.Enabled && global.ActionKind != QuickWheelActionKind.None
                ? global.DeepClone()
                : null;
        }
    }

    public (bool Saved, string? RejectionReason) SetCornerBinding(
        string? monitorDevice,
        ScreenCorner corner,
        QuickWheelActionKind actionKind,
        string? actionTarget,
        bool enabled = true)
    {
        string dev = (monitorDevice ?? string.Empty).Trim();
        string target = (actionTarget ?? string.Empty).Trim();

        if (actionKind != QuickWheelActionKind.None)
        {
            var safety = QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge
            {
                ActionKind = actionKind,
                ActionTarget = target
            });
            if (!safety.IsAllowed)
                return (false, safety.RejectionReason);
        }

        lock (_gate)
        {
            int idx = _bindings.FindIndex(b =>
                b.Corner == corner &&
                string.Equals(b.MonitorDevice ?? string.Empty, dev, StringComparison.OrdinalIgnoreCase));

            var item = new SmartCornerBinding
            {
                Id = idx >= 0 ? _bindings[idx].Id : "sc-" + Guid.NewGuid().ToString("N")[..8],
                MonitorDevice = dev,
                Corner = corner,
                ActionKind = actionKind,
                ActionTarget = target,
                Enabled = enabled
            };

            if (idx >= 0) _bindings[idx] = item;
            else if (_bindings.Count < MaxBindings) _bindings.Add(item);
            else return (false, "MaxBindingsReached");

            SaveLocked();
        }
        ConfigChanged?.Invoke();
        return (true, null);
    }

    public bool RemoveMonitorOverride(string monitorDevice, ScreenCorner corner)
    {
        if (string.IsNullOrWhiteSpace(monitorDevice)) return false;
        bool removed;
        lock (_gate)
        {
            removed = _bindings.RemoveAll(b =>
                b.Corner == corner &&
                b.MonitorDevice.Equals(monitorDevice.Trim(), StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) SaveLocked();
        }
        if (removed) ConfigChanged?.Invoke();
        return removed;
    }

    public bool ShouldSuppress(bool isFullscreen, bool isGamingActive, string? foregroundProcessName)
    {
        if (!_isEnabled) return true;
        lock (_gate)
        {
            if (_config.SuppressInFullscreen && isFullscreen) return true;
            if (_config.SuppressInGaming && isGamingActive) return true;
            if (!string.IsNullOrWhiteSpace(foregroundProcessName) &&
                _config.ExcludedProcesses.Any(p => p.Equals(foregroundProcessName.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    public void ResetTracking()
    {
        lock (_gate) ResetTrackingLocked();
    }

    public SmartCornerTriggerEvent? ProcessPointerSample(
        int screenX,
        int screenY,
        long nowMs,
        IReadOnlyList<MonitorInfoModel> monitors,
        bool isFullscreen = false,
        bool isGamingActive = false,
        string? foregroundProcessName = null,
        bool anyButtonDown = false)
    {
        if (!_isEnabled) return null;

        if (anyButtonDown || ShouldSuppress(isFullscreen, isGamingActive, foregroundProcessName))
        {
            lock (_gate) ClearPendingLocked();
            return null;
        }

        SmartCornerTriggerEvent? fired = null;
        lock (_gate)
        {
            if (!_isEnabled) return null;

            // Check hysteresis exit for previously triggered corner before allowing re-arm
            if (_needsExitRearm && _disarmedMonitor is not null)
            {
                if (!SmartCornerGeometry.IsWithinHysteresisZone(
                        screenX, screenY, _disarmedMonitor, _disarmedCorner, _config.HysteresisExitDip))
                {
                    _needsExitRearm = false;
                    _disarmedMonitor = null;
                }
            }

            var hit = SmartCornerGeometry.DetectCorner(
                screenX, screenY, monitors, _config.CornerSizeDip, _config.GuardSharedMonitorSeams);

            if (hit.Monitor is null || !hit.Corner.HasValue)
            {
                ClearPendingLocked();
                return null;
            }

            // Still resting in the same disarmed corner -> do not re-trigger
            if (_needsExitRearm &&
                _disarmedMonitor is not null &&
                _disarmedMonitor.DeviceName.Equals(hit.Monitor.DeviceName, StringComparison.OrdinalIgnoreCase) &&
                _disarmedCorner == hit.Corner.Value)
            {
                ClearPendingLocked();
                return null;
            }

            var binding = ResolveBindingLocked(hit.Monitor.DeviceName, hit.Corner.Value);
            if (binding is null)
            {
                ClearPendingLocked();
                return null;
            }

            bool samePending = _pendingMonitor is not null &&
                               _pendingCorner == hit.Corner.Value &&
                               _pendingMonitor.DeviceName.Equals(hit.Monitor.DeviceName, StringComparison.OrdinalIgnoreCase);

            if (!samePending)
            {
                _pendingMonitor = hit.Monitor;
                _pendingCorner = hit.Corner.Value;
                _pendingBinding = binding;
                _dwellEnterMs = nowMs;
            }

            fired = TryFirePendingLocked(nowMs);
        }

        if (fired is not null)
            CornerTriggered?.Invoke(fired);
        return fired;
    }

    public SmartCornerTriggerEvent? EvaluateDwell(long nowMs)
    {
        if (!_isEnabled) return null;

        SmartCornerTriggerEvent? fired;
        lock (_gate)
        {
            fired = TryFirePendingLocked(nowMs);
        }

        if (fired is not null)
            CornerTriggered?.Invoke(fired);
        return fired;
    }

    private SmartCornerTriggerEvent? TryFirePendingLocked(long nowMs)
    {
        if (!_isEnabled || _pendingMonitor is null || !_pendingCorner.HasValue || _pendingBinding is null)
            return null;

        if ((nowMs - _dwellEnterMs) < _config.DwellMs)
            return null;

        if ((nowMs - _lastTriggerMs) < _config.CooldownMs)
            return null;

        var ev = new SmartCornerTriggerEvent(
            _pendingMonitor,
            _pendingCorner.Value,
            _pendingBinding.DeepClone(),
            nowMs);

        _lastTriggerMs = nowMs;
        _needsExitRearm = true;
        _disarmedMonitor = _pendingMonitor;
        _disarmedCorner = _pendingCorner.Value;
        ClearPendingLocked();
        return ev;
    }

    private SmartCornerBinding? ResolveBindingLocked(string monitorDevice, ScreenCorner corner)
    {
        if (!string.IsNullOrWhiteSpace(monitorDevice))
        {
            var exact = _bindings.FirstOrDefault(b =>
                b.Corner == corner &&
                !string.IsNullOrWhiteSpace(b.MonitorDevice) &&
                b.MonitorDevice.Equals(monitorDevice, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
                return exact.Enabled && exact.ActionKind != QuickWheelActionKind.None ? exact : null;
        }

        var global = _bindings.FirstOrDefault(b =>
            b.Corner == corner &&
            string.IsNullOrWhiteSpace(b.MonitorDevice));
        return global is not null && global.Enabled && global.ActionKind != QuickWheelActionKind.None
            ? global
            : null;
    }

    private void ClearPendingLocked()
    {
        _pendingMonitor = null;
        _pendingCorner = null;
        _pendingBinding = null;
        _dwellEnterMs = 0;
    }

    private void ResetTrackingLocked()
    {
        ClearPendingLocked();
        _needsExitRearm = false;
        _disarmedMonitor = null;
    }

    private void LoadOrSeed()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<SmartCornersStoreDocument>(_storePath, JsonOpts);
            if (res.Value is not null)
            {
                _config = (res.Value.Config ?? new SmartCornersConfig()).DeepClone();
                _bindings.Clear();
                foreach (var b in (res.Value.Bindings ?? []).Take(MaxBindings))
                    _bindings.Add(b.DeepClone());
                if (_bindings.Count > 0) return;
            }

            _config = new SmartCornersConfig();
            _bindings.Clear();
            _bindings.AddRange(
            [
                new SmartCornerBinding { Id = "sc-tl", MonitorDevice = string.Empty, Corner = ScreenCorner.TopLeft, ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "app-switcher", Enabled = true },
                new SmartCornerBinding { Id = "sc-tr", MonitorDevice = string.Empty, Corner = ScreenCorner.TopRight, ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "control-center", Enabled = true },
                new SmartCornerBinding { Id = "sc-bl", MonitorDevice = string.Empty, Corner = ScreenCorner.BottomLeft, ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "command-space", Enabled = true },
                new SmartCornerBinding { Id = "sc-br", MonitorDevice = string.Empty, Corner = ScreenCorner.BottomRight, ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "notifications", Enabled = true }
            ]);
        }
    }

    private void SaveLocked()
    {
        try
        {
            var doc = new SmartCornersStoreDocument
            {
                FormatVersion = 1,
                Config = _config.DeepClone(),
                Bindings = _bindings.Select(b => b.DeepClone()).ToList()
            };
            AtomicJsonStore.SaveAtomic(_storePath, doc, JsonOpts);
        }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
        }
    }

    public void Start() => SetEnabled(true);
    public void Stop() => SetEnabled(false);
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = _isEnabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose()
    {
        lock (_gate)
        {
            _isEnabled = false;
            ResetTrackingLocked();
            _state = ServiceLifecycleState.Disposed;
        }
    }
}
