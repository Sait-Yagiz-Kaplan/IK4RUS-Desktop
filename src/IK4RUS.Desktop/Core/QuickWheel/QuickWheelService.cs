using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using IK4RUS.Desktop.Core.Gestures;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Workspaces;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Core.QuickWheel;

public enum QuickWheelActionKind
{
    None,
    Ik4rusAction,
    MediaControl,
    LaunchApp,
    OpenFolder,
    OpenUrl,
    SafeHotkey,
    Submenu,
    SwitchDesktopSpace,
    RestoreLayoutSlot
}

public sealed class QuickWheelWedge
{
    public string Id { get; set; } = "qw-" + Guid.NewGuid().ToString("N")[..8];
    public string LabelTr { get; set; } = string.Empty;
    public string LabelEn { get; set; } = string.Empty;
    public string IconKey { get; set; } = "IconSpark";
    public string? AccentHexOverride { get; set; }
    public QuickWheelActionKind ActionKind { get; set; } = QuickWheelActionKind.None;
    public string ActionTarget { get; set; } = string.Empty;
    public List<QuickWheelWedge> SubmenuWedges { get; set; } = [];

    public string GetDisplayLabel(bool isTurkish) =>
        isTurkish
            ? (!string.IsNullOrWhiteSpace(LabelTr) ? LabelTr : LabelEn)
            : (!string.IsNullOrWhiteSpace(LabelEn) ? LabelEn : LabelTr);

    public QuickWheelWedge DeepClone() => DeepCloneCore(0, new HashSet<QuickWheelWedge>(ReferenceEqualityComparer.Instance));

    internal QuickWheelWedge DeepCloneCore(int depth, HashSet<QuickWheelWedge> visited)
    {
        if (!visited.Add(this) || depth > QuickWheelService.MaxSubmenuDepth + 1)
        {
            return new QuickWheelWedge
            {
                Id = Id,
                LabelTr = LabelTr,
                LabelEn = LabelEn,
                IconKey = IconKey,
                AccentHexOverride = AccentHexOverride,
                ActionKind = QuickWheelActionKind.None,
                ActionTarget = string.Empty,
                SubmenuWedges = []
            };
        }

        try
        {
            var clonedChildren = depth >= QuickWheelService.MaxSubmenuDepth
                ? new List<QuickWheelWedge>()
                : (SubmenuWedges ?? []).Select(w => w.DeepCloneCore(depth + 1, visited)).ToList();

            return new QuickWheelWedge
            {
                Id = Id,
                LabelTr = LabelTr,
                LabelEn = LabelEn,
                IconKey = IconKey,
                AccentHexOverride = AccentHexOverride,
                ActionKind = ActionKind,
                ActionTarget = ActionTarget,
                SubmenuWedges = clonedChildren
            };
        }
        finally
        {
            visited.Remove(this);
        }
    }
}

public sealed class QuickWheelProfile
{
    public string Id { get; set; } = "qwp-" + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Global";
    public string MatchProcessName { get; set; } = string.Empty; // Empty = Default global profile
    public int WedgeCount { get; set; } = 8; // Strictly 4, 6, 8, or 12
    public List<QuickWheelWedge> Wedges { get; set; } = [];

    public QuickWheelProfile DeepClone() => new()
    {
        Id = Id,
        Name = Name,
        MatchProcessName = MatchProcessName,
        WedgeCount = QuickWheelGeometry.NormalizeWedgeCount(WedgeCount),
        Wedges = Wedges.Select(w => w.DeepClone()).ToList()
    };
}

public sealed class QuickWheelConfig
{
    public GestureActivationTrigger ActivationTrigger { get; set; } = GestureActivationTrigger.MiddleButtonHold;
    public int HoldThresholdMs { get; set; } = 180;          // 80..600
    public double OuterRadiusDip { get; set; } = 142.0;      // 96..220
    public double InnerCancelRadiusDip { get; set; } = 38.0; // 24..64
    public double Opacity { get; set; } = 0.94;              // 0.65..1.0
    public bool EnableBlur { get; set; } = true;
    public int AnimationDurationMs { get; set; } = 140;      // 0..300
    public string? ThemeOverrideId { get; set; }
    public string? AccentHex { get; set; }
    public bool ShowIcons { get; set; } = true;
    public bool ShowLabels { get; set; } = true;
    public bool SuppressInFullscreen { get; set; } = true;
    public bool SuppressInGaming { get; set; } = true;
    public List<string> ExcludedProcesses { get; set; } = [];

    public QuickWheelConfig DeepClone() => new()
    {
        ActivationTrigger = ActivationTrigger,
        HoldThresholdMs = Math.Clamp(HoldThresholdMs, 80, 600),
        OuterRadiusDip = Math.Clamp(OuterRadiusDip, 96.0, 220.0),
        InnerCancelRadiusDip = Math.Clamp(InnerCancelRadiusDip, 24.0, 64.0),
        Opacity = Math.Clamp(Opacity, 0.65, 1.0),
        EnableBlur = EnableBlur,
        AnimationDurationMs = Math.Clamp(AnimationDurationMs, 0, 300),
        ThemeOverrideId = ThemeOverrideId,
        AccentHex = AccentHex,
        ShowIcons = ShowIcons,
        ShowLabels = ShowLabels,
        SuppressInFullscreen = SuppressInFullscreen,
        SuppressInGaming = SuppressInGaming,
        ExcludedProcesses = [.. ExcludedProcesses]
    };
}

public readonly record struct QuickWheelHitResult(
    int WedgeIndex,
    bool IsCenterCancel,
    double DistancePx,
    double AngleDegrees);

public readonly record struct ClampedWheelPosition(
    double CenterPxX,
    double CenterPxY,
    double CenterDipX,
    double CenterDipY,
    bool WasClamped,
    string MonitorDevice);

public enum QuickWheelInvokeOutcome
{
    NotOpen,
    Disabled,
    CancelledInCenter,
    OpenedSubmenu,
    Invoked,
    NoAction,
    BlockedBySafety,
    ExecutionFailed
}

public sealed record QuickWheelInvokeResult(
    QuickWheelInvokeOutcome Outcome,
    QuickWheelWedge? Wedge,
    int SubmenuDepth,
    string Reason);

public interface IQuickWheelActionExecutor
{
    bool Execute(QuickWheelWedge wedge, out string? error);
}

/// <summary>
/// Strict safety boundary validator for Quick Wheel actions:
/// - Genuine safe functions only; NEVER keylogs, NEVER types arbitrary text, NEVER runs shell/scripts.
/// - Safe keyboard shortcut boundaries forbid OS-critical/hijack chords (Ctrl+Alt+Del, Win+L, Alt+Tab, Alt+F4).
/// </summary>
public static class QuickWheelActionSafetyValidator
{
    private static readonly HashSet<string> AllowedIk4rusActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "command-space", "control-center", "app-switcher", "workspaces", "settings",
        "shelf", "clipboard", "downloads", "notifications", "capture", "recorder",
        "replay-save", "pip", "lyrics", "focus-toggle", "desktop-widgets-toggle",
        "layout-undo", "space-previous", "quick-wheel", "spotlight-cursor"
    };

    private static readonly HashSet<string> AllowedMediaActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "play-pause", "next", "previous", "volume-up", "volume-down", "mute"
    };

    private static readonly HashSet<string> AllowedHotkeyModifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ctrl", "Alt", "Shift"
    };

    private static readonly HashSet<string> ForbiddenHotkeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ctrl+Alt+Delete", "Ctrl+Alt+Del", "Win+L", "Alt+Tab", "Alt+F4", "Ctrl+Shift+Esc", "Ctrl+Shift+Escape"
    };

    private static readonly Regex SafeKeyRegex = new(@"^([A-Z0-9]|F([1-9]|1[0-2])|Left|Right|Up|Down|Home|End|PageUp|PageDown|Space|Enter|Back|Tab|Plus|Minus)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static TargetSafetyCheckResult Validate(QuickWheelWedge wedge)
    {
        if (wedge is null) return new(false, "NullWedge");

        string target = (wedge.ActionTarget ?? string.Empty).Trim();

        switch (wedge.ActionKind)
        {
            case QuickWheelActionKind.None:
            case QuickWheelActionKind.Submenu:
                return new(true, null);

            case QuickWheelActionKind.Ik4rusAction:
                return AllowedIk4rusActions.Contains(target)
                    ? new(true, null)
                    : new(false, $"UnknownIk4rusAction({target})");

            case QuickWheelActionKind.MediaControl:
                return AllowedMediaActions.Contains(target)
                    ? new(true, null)
                    : new(false, $"UnknownMediaAction({target})");

            case QuickWheelActionKind.OpenUrl:
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri))
                    return new(false, "InvalidUrl");
                if (uri.Scheme is not ("http" or "https"))
                    return new(false, $"BlockedUrlScheme({uri.Scheme})");
                return new(true, null);

            case QuickWheelActionKind.LaunchApp:
                return WorkspaceMemorySafetyValidator.Validate(new RememberedWindowEntry
                {
                    Kind = RememberedTargetKind.Application,
                    ExecutablePath = target,
                    EnabledForRestore = true
                });

            case QuickWheelActionKind.OpenFolder:
                return WorkspaceMemorySafetyValidator.Validate(new RememberedWindowEntry
                {
                    Kind = RememberedTargetKind.Folder,
                    ExecutablePath = target,
                    EnabledForRestore = true
                });

            case QuickWheelActionKind.SafeHotkey:
                return ValidateSafeHotkey(target);

            case QuickWheelActionKind.SwitchDesktopSpace:
                return !string.IsNullOrWhiteSpace(target)
                    ? new(true, null)
                    : new(false, "EmptySpaceTarget");

            case QuickWheelActionKind.RestoreLayoutSlot:
                return target is "1" or "2" or "3" || target.StartsWith("dl-", StringComparison.OrdinalIgnoreCase)
                    ? new(true, null)
                    : new(false, $"InvalidLayoutSlot({target})");

            default:
                return new(false, "UnsupportedActionKind");
        }
    }

    public static TargetSafetyCheckResult ValidateProfileTree(QuickWheelProfile profile, bool strictWedgeCount = true)
    {
        if (profile is null)
            return new(false, "NullProfile");

        if (strictWedgeCount && !QuickWheelGeometry.SupportedWedgeCounts.Contains(profile.WedgeCount))
            return new(false, $"InvalidWedgeCount({profile.WedgeCount})");

        var visitedRefs = new HashSet<QuickWheelWedge>(ReferenceEqualityComparer.Instance);
        var ancestorIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var wedge in profile.Wedges ?? [])
        {
            var check = ValidateWedgeTree(wedge, currentDepth: 0, visitedRefs, ancestorIds, strictWedgeCount);
            if (!check.IsAllowed)
                return check;
        }

        return new(true, null);
    }

    public static TargetSafetyCheckResult ValidateWedgeTree(
        QuickWheelWedge wedge,
        int currentDepth = 0,
        HashSet<QuickWheelWedge>? visitedRefs = null,
        HashSet<string>? ancestorIds = null,
        bool strictWedgeCount = true)
    {
        if (wedge is null)
            return new(false, "NullWedge");

        visitedRefs ??= new HashSet<QuickWheelWedge>(ReferenceEqualityComparer.Instance);
        ancestorIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!visitedRefs.Add(wedge))
            return new(false, "SubmenuCycleDetected");

        bool addedId = false;
        string normalizedId = (wedge.Id ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(normalizedId))
        {
            if (!ancestorIds.Add(normalizedId))
            {
                visitedRefs.Remove(wedge);
                return new(false, $"SubmenuIdCycleDetected({normalizedId})");
            }
            addedId = true;
        }

        try
        {
            if (wedge.ActionKind == QuickWheelActionKind.Submenu)
            {
                if (currentDepth >= QuickWheelService.MaxSubmenuDepth)
                    return new(false, $"SubmenuMaxDepthExceeded({QuickWheelService.MaxSubmenuDepth})");

                var children = wedge.SubmenuWedges ?? [];
                if (strictWedgeCount && children.Count > 0 &&
                    !QuickWheelGeometry.SupportedWedgeCounts.Contains(children.Count))
                {
                    return new(false, $"InvalidSubmenuWedgeCount({children.Count})");
                }

                foreach (var child in children)
                {
                    var childCheck = ValidateWedgeTree(child, currentDepth + 1, visitedRefs, ancestorIds, strictWedgeCount);
                    if (!childCheck.IsAllowed)
                        return childCheck;
                }

                return new(true, null);
            }

            return Validate(wedge);
        }
        finally
        {
            visitedRefs.Remove(wedge);
            if (addedId) ancestorIds.Remove(normalizedId);
        }
    }

    public static TargetSafetyCheckResult ValidateSafeHotkey(string chord)
    {
        if (string.IsNullOrWhiteSpace(chord))
            return new(false, "EmptyHotkey");

        string normalized = string.Join("+", chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (ForbiddenHotkeys.Contains(normalized))
            return new(false, $"ForbiddenSystemHotkey({normalized})");

        var parts = normalized.Split('+');
        if (parts.Length < 2 || parts.Length > 3)
            return new(false, "HotkeyMustUseOneOrTwoModifiersPlusSingleKey");

        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (parts[i].Equals("Win", StringComparison.OrdinalIgnoreCase))
                return new(false, "WinModifierRestricted");
            if (!AllowedHotkeyModifiers.Contains(parts[i]))
                return new(false, $"InvalidModifier({parts[i]})");
        }

        string key = parts[^1];
        if (!SafeKeyRegex.IsMatch(key))
            return new(false, $"InvalidHotkeyKey({key})");

        return new(true, null);
    }
}

/// <summary>
/// Pure polar geometry and multi-monitor/mixed-DPI positioning math for Quick Wheel (4/6/8/12 wedges).
/// </summary>
public static class QuickWheelGeometry
{
    public static readonly int[] SupportedWedgeCounts = [4, 6, 8, 12];

    public static int NormalizeWedgeCount(int count) => count switch
    {
        <= 4 => 4,
        <= 6 => 6,
        <= 8 => 8,
        _ => 12
    };

    /// <summary>
    /// Computes which radial wedge (0..wedgeCount-1, where 0 is centered at North/12 o'clock and proceeds clockwise)
    /// contains the pointer, or whether the pointer is inside the center cancel deadzone.
    /// </summary>
    public static QuickWheelHitResult ResolveHit(
        double centerX,
        double centerY,
        double pointerX,
        double pointerY,
        int wedgeCount,
        double innerCancelRadiusPx)
    {
        int count = NormalizeWedgeCount(wedgeCount);
        double dx = pointerX - centerX;
        double dy = pointerY - centerY;
        double dist = double.Hypot(dx, dy);

        // Clockwise angle from North (0 = Up, 90 = Right, 180 = Down, 270 = Left)
        double angleDeg = (Math.Atan2(dx, -dy) * (180.0 / Math.PI) + 360.0) % 360.0;

        double safeInner = Math.Max(8.0, innerCancelRadiusPx);
        if (dist < safeInner)
            return new QuickWheelHitResult(-1, IsCenterCancel: true, DistancePx: Math.Round(dist, 2), AngleDegrees: Math.Round(angleDeg, 2));

        double sectorDeg = 360.0 / count;
        double shifted = (angleDeg + sectorDeg * 0.5) % 360.0;
        int index = (int)Math.Floor(shifted / sectorDeg) % count;

        return new QuickWheelHitResult(index, IsCenterCancel: false, DistancePx: Math.Round(dist, 2), AngleDegrees: Math.Round(angleDeg, 2));
    }

    /// <summary>
    /// Clamps the wheel center inside the target monitor's physical work area accounting for
    /// monitor DPI scaling, negative-origin coordinates, and portrait orientation.
    /// </summary>
    public static ClampedWheelPosition ClampWheelCenterToMonitor(
        double cursorPxX,
        double cursorPxY,
        MonitorInfoModel monitor,
        double outerRadiusDip,
        double edgeMarginDip = 12.0)
    {
        double scaleX = monitor.ScaleX > 0 ? monitor.ScaleX : 1.0;
        double scaleY = monitor.ScaleY > 0 ? monitor.ScaleY : 1.0;

        double radPxX = (Math.Clamp(outerRadiusDip, 96.0, 220.0) + edgeMarginDip) * scaleX;
        double radPxY = (Math.Clamp(outerRadiusDip, 96.0, 220.0) + edgeMarginDip) * scaleY;

        double minX = monitor.WorkLeft + radPxX;
        double maxX = monitor.WorkLeft + monitor.WorkWidth - radPxX;
        double minY = monitor.WorkTop + radPxY;
        double maxY = monitor.WorkTop + monitor.WorkHeight - radPxY;

        double clampedX = minX <= maxX
            ? Math.Clamp(cursorPxX, minX, maxX)
            : monitor.WorkLeft + monitor.WorkWidth * 0.5;

        double clampedY = minY <= maxY
            ? Math.Clamp(cursorPxY, minY, maxY)
            : monitor.WorkTop + monitor.WorkHeight * 0.5;

        bool wasClamped = Math.Abs(clampedX - cursorPxX) > 0.5 || Math.Abs(clampedY - cursorPxY) > 0.5;

        return new ClampedWheelPosition(
            CenterPxX: Math.Round(clampedX, 2),
            CenterPxY: Math.Round(clampedY, 2),
            CenterDipX: Math.Round(clampedX / scaleX, 2),
            CenterDipY: Math.Round(clampedY / scaleY, 2),
            WasClamped: wasClamped,
            MonitorDevice: monitor.DeviceName);
    }
}

internal sealed class QuickWheelStoreDocument
{
    public int FormatVersion { get; set; } = 1;
    public QuickWheelConfig Config { get; set; } = new();
    public List<QuickWheelProfile> Profiles { get; set; } = [];
}

/// <summary>
/// V3.0 Quick Wheel Service (Feature #16 — Highest Priority):
/// - 4/6/8/12 radial wedges around cursor with center cancel & direction release invoke.
/// - Nested submenus with bounded depth guard (max 3).
/// - App-specific profiles with automatic foreground-process resolution + global fallback.
/// - Shares MouseGestureEngine activation & suppression rules.
/// - Strictly opt-in (default OFF), atomic JSON persistence, genuine safe actions only.
/// </summary>
public sealed class QuickWheelService : IIk4rusService
{
    public const int MaxProfiles = 24;
    public const int MaxSubmenuDepth = 3;

    public static readonly string[] SupportedIconKeys =
    [
        "IconSpark", "IconSearch", "IconWindows", "IconMusic", "IconNext", "IconPrev",
        "IconVolume", "IconCamera", "IconSliders", "IconFolder", "IconWorkspace",
        "IconTimer", "IconCheck", "IconUndo", "IconLink", "IconKeyboard", "IconApp"
    ];

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly List<QuickWheelProfile> _profiles = [];
    private QuickWheelConfig _config = new();

    // Live interactive session state
    private bool _isEnabled;
    private bool _isOpen;
    private QuickWheelProfile? _activeSessionProfile;
    private readonly Stack<(string Title, List<QuickWheelWedge> Wedges)> _submenuStack = new();
    private ClampedWheelPosition _sessionCenter;
    private double _sessionDpiScale = 1.0;
    private int _hoveredWedgeIndex = -1;
    private bool _isInCenterCancelZone = true;

    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;

    public string ServiceId => "QuickWheelService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => 0;
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled => _isEnabled;
    public bool IsSessionOpen { get { lock (_gate) return _isOpen; } }
    public int HoveredWedgeIndex { get { lock (_gate) return _hoveredWedgeIndex; } }
    public bool IsInCenterCancelZone { get { lock (_gate) return _isInCenterCancelZone; } }
    public int SubmenuDepth { get { lock (_gate) return _submenuStack.Count; } }
    public string? CurrentSubmenuTitle { get { lock (_gate) return _submenuStack.Count > 0 ? _submenuStack.Peek().Title : null; } }
    public string ActiveProfileName { get { lock (_gate) return _activeSessionProfile?.Name ?? string.Empty; } }
    public ClampedWheelPosition SessionCenter { get { lock (_gate) return _sessionCenter; } }

    public event Action? ConfigChanged;
    public event Action? SessionStateChanged;

    public QuickWheelService(string dataDirectory, bool enabled = false)
    {
        _storePath = Path.Combine(dataDirectory, "quick_wheel.json");
        _isEnabled = enabled;
        _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        LoadOrSeed();
    }

    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            _isEnabled = enabled;
            if (!enabled) CloseSessionLocked();
            _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        }
        ConfigChanged?.Invoke();
    }

    public QuickWheelConfig GetConfig()
    {
        lock (_gate) return _config.DeepClone();
    }

    public void UpdateConfig(Action<QuickWheelConfig> mutator)
    {
        lock (_gate)
        {
            mutator(_config);
            _config = _config.DeepClone();
            SaveLocked();
        }
        ConfigChanged?.Invoke();
    }

    public IReadOnlyList<QuickWheelProfile> GetProfiles()
    {
        lock (_gate) return _profiles.Select(p => p.DeepClone()).ToList();
    }

    public QuickWheelProfile ResolveProfileForApp(string? foregroundProcessName)
    {
        string proc = (foregroundProcessName ?? string.Empty).Trim();
        lock (_gate)
        {
            if (!string.IsNullOrEmpty(proc))
            {
                var exact = _profiles.FirstOrDefault(p =>
                    !string.IsNullOrWhiteSpace(p.MatchProcessName) &&
                    p.MatchProcessName.Equals(proc, StringComparison.OrdinalIgnoreCase));
                if (exact is not null) return exact.DeepClone();
            }

            var global = _profiles.FirstOrDefault(p => string.IsNullOrWhiteSpace(p.MatchProcessName))
                         ?? _profiles[0];
            return global.DeepClone();
        }
    }

    public bool TrySaveProfile(QuickWheelProfile profile, out QuickWheelProfile? saved, out string? error)
    {
        saved = null;
        error = null;
        if (profile is null)
        {
            error = "NullProfile";
            return false;
        }

        var check = QuickWheelActionSafetyValidator.ValidateProfileTree(profile, strictWedgeCount: true);
        if (!check.IsAllowed)
        {
            error = check.RejectionReason ?? "InvalidProfile";
            return false;
        }

        try
        {
            saved = SaveProfile(profile);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public QuickWheelProfile SaveProfile(QuickWheelProfile profile)
    {
        QuickWheelProfile savedCopy;
        lock (_gate)
        {
            var clean = profile.DeepClone();
            if (string.IsNullOrWhiteSpace(clean.Id))
                clean.Id = "qwp-" + Guid.NewGuid().ToString("N")[..8];
            clean.WedgeCount = QuickWheelGeometry.NormalizeWedgeCount(clean.WedgeCount);
            EnsureWedgeListSize(clean.Wedges, clean.WedgeCount);
            SanitizeWedgeListRecursive(clean.Wedges, currentDepth: 0);

            int idx = _profiles.FindIndex(p => p.Id.Equals(clean.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _profiles[idx] = clean;
            else if (_profiles.Count < MaxProfiles) _profiles.Add(clean);
            else throw new InvalidOperationException($"Maximum {MaxProfiles} Quick Wheel profiles reached.");

            SaveLocked();
            savedCopy = clean.DeepClone();
        }
        ConfigChanged?.Invoke();
        return savedCopy;
    }

    public static void EnsureSubmenuWedgeCount(QuickWheelWedge submenuWedge, int targetCount)
    {
        if (submenuWedge is null) return;
        int normalized = QuickWheelGeometry.NormalizeWedgeCount(targetCount);
        submenuWedge.SubmenuWedges ??= [];
        EnsureWedgeListSize(submenuWedge.SubmenuWedges, normalized);
    }

    public static QuickWheelWedge CreateEmptyWedge(int oneBasedSlot) => new()
    {
        Id = "qw-" + Guid.NewGuid().ToString("N")[..8],
        LabelTr = $"Boş {oneBasedSlot}",
        LabelEn = $"Empty {oneBasedSlot}",
        IconKey = "IconSpark",
        ActionKind = QuickWheelActionKind.None,
        ActionTarget = string.Empty,
        SubmenuWedges = []
    };

    public bool DeleteProfile(string profileId)
    {
        lock (_gate)
        {
            if (_profiles.Count <= 1) return false;
            var target = _profiles.FirstOrDefault(p => p.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
            if (target is null || string.IsNullOrWhiteSpace(target.MatchProcessName))
                return false; // Always preserve the global fallback profile

            _profiles.Remove(target);
            SaveLocked();
        }
        ConfigChanged?.Invoke();
        return true;
    }

    public IReadOnlyList<QuickWheelWedge> GetCurrentSessionWedges()
    {
        lock (_gate)
        {
            if (_submenuStack.Count > 0)
                return _submenuStack.Peek().Wedges.Select(w => w.DeepClone()).ToList();
            if (_activeSessionProfile is not null)
                return _activeSessionProfile.Wedges.Take(_activeSessionProfile.WedgeCount).Select(w => w.DeepClone()).ToList();
            var global = _profiles.FirstOrDefault(p => string.IsNullOrWhiteSpace(p.MatchProcessName)) ?? _profiles[0];
            return global.Wedges.Take(global.WedgeCount).Select(w => w.DeepClone()).ToList();
        }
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

    public bool OpenSessionAt(
        double cursorPxX,
        double cursorPxY,
        MonitorInfoModel monitor,
        string? foregroundProcessName = null,
        bool isFullscreen = false,
        bool isGamingActive = false)
    {
        if (ShouldSuppress(isFullscreen, isGamingActive, foregroundProcessName))
            return false;

        lock (_gate)
        {
            _activeSessionProfile = ResolveProfileForApp(foregroundProcessName);
            _submenuStack.Clear();
            _sessionDpiScale = monitor.ScaleX > 0 ? monitor.ScaleX : 1.0;
            _sessionCenter = QuickWheelGeometry.ClampWheelCenterToMonitor(
                cursorPxX, cursorPxY, monitor, _config.OuterRadiusDip);
            _hoveredWedgeIndex = -1;
            _isInCenterCancelZone = true;
            _isOpen = true;
        }
        SessionStateChanged?.Invoke();
        return true;
    }

    public QuickWheelHitResult UpdatePointer(double pointerPxX, double pointerPxY)
    {
        QuickWheelHitResult hit;
        lock (_gate)
        {
            if (!_isOpen || _activeSessionProfile is null)
                return new QuickWheelHitResult(-1, true, 0, 0);

            int wedgeCount = _submenuStack.Count > 0
                ? QuickWheelGeometry.NormalizeWedgeCount(_submenuStack.Peek().Wedges.Count)
                : _activeSessionProfile.WedgeCount;

            double innerPx = _config.InnerCancelRadiusDip * _sessionDpiScale;
            hit = QuickWheelGeometry.ResolveHit(
                _sessionCenter.CenterPxX, _sessionCenter.CenterPxY,
                pointerPxX, pointerPxY, wedgeCount, innerPx);

            _hoveredWedgeIndex = hit.WedgeIndex;
            _isInCenterCancelZone = hit.IsCenterCancel;
        }
        SessionStateChanged?.Invoke();
        return hit;
    }

    public bool NavigateBack()
    {
        bool popped;
        lock (_gate)
        {
            if (!_isOpen) return false;
            if (_submenuStack.Count > 0)
            {
                _submenuStack.Pop();
                _hoveredWedgeIndex = -1;
                _isInCenterCancelZone = true;
                popped = true;
            }
            else
            {
                CloseSessionLocked();
                popped = false;
            }
        }
        SessionStateChanged?.Invoke();
        return popped;
    }

    public void CancelSession()
    {
        lock (_gate) CloseSessionLocked();
        SessionStateChanged?.Invoke();
    }

    /// <summary>
    /// Completes a Quick Wheel gesture on pointer release:
    /// - Center zone cancels safely without executing anything.
    /// - Submenu wedge pushes nested submenu (bounded by MaxSubmenuDepth) and keeps session open.
    /// - Action wedge validates through QuickWheelActionSafetyValidator before invoking executor.
    /// </summary>
    public QuickWheelInvokeResult ReleaseAndInvoke(
        IQuickWheelActionExecutor? executor,
        bool explicitUserGesture = true)
    {
        if (!_isEnabled)
            return new(QuickWheelInvokeOutcome.Disabled, null, 0, "Disabled");
        if (!explicitUserGesture)
            return new(QuickWheelInvokeOutcome.BlockedBySafety, null, SubmenuDepth, "ExplicitUserGestureRequired");

        QuickWheelWedge? selected = null;
        QuickWheelInvokeResult? earlyResult = null;
        bool stateChanged = false;
        int currentDepth;
        lock (_gate)
        {
            if (!_isOpen || _activeSessionProfile is null)
                return new(QuickWheelInvokeOutcome.NotOpen, null, 0, "NotOpen");

            if (_isInCenterCancelZone || _hoveredWedgeIndex < 0)
            {
                CloseSessionLocked();
                stateChanged = true;
                earlyResult = new(QuickWheelInvokeOutcome.CancelledInCenter, null, 0, "CancelledInCenter");
            }
            else
            {
                var wedges = _submenuStack.Count > 0
                    ? _submenuStack.Peek().Wedges
                    : _activeSessionProfile.Wedges;

                if (_hoveredWedgeIndex >= wedges.Count)
                {
                    CloseSessionLocked();
                    stateChanged = true;
                    earlyResult = new(QuickWheelInvokeOutcome.NoAction, null, 0, "EmptyWedge");
                }
                else
                {
                    selected = wedges[_hoveredWedgeIndex].DeepClone();
                    currentDepth = _submenuStack.Count;

                    if (selected.ActionKind == QuickWheelActionKind.Submenu)
                    {
                        if (currentDepth >= MaxSubmenuDepth || selected.SubmenuWedges.Count == 0)
                        {
                            CloseSessionLocked();
                            stateChanged = true;
                            earlyResult = new(QuickWheelInvokeOutcome.BlockedBySafety, selected, currentDepth, "SubmenuDepthOrEmptyGuard");
                        }
                        else
                        {
                            var subWedges = selected.SubmenuWedges.Select(w => w.DeepClone()).ToList();
                            EnsureWedgeListSize(subWedges, QuickWheelGeometry.NormalizeWedgeCount(subWedges.Count));
                            _submenuStack.Push((selected.GetDisplayLabel(LocalizationService.Instance.IsTurkish), subWedges));
                            _hoveredWedgeIndex = -1;
                            _isInCenterCancelZone = true;
                            stateChanged = true;
                            earlyResult = new(QuickWheelInvokeOutcome.OpenedSubmenu, selected, _submenuStack.Count, "OpenedSubmenu");
                        }
                    }
                    else
                    {
                        CloseSessionLocked();
                        stateChanged = true;
                    }
                }
            }
        }

        if (stateChanged)
            SessionStateChanged?.Invoke();

        if (earlyResult is not null)
            return earlyResult;

        if (selected is null || selected.ActionKind == QuickWheelActionKind.None)
            return new(QuickWheelInvokeOutcome.NoAction, selected, 0, "NoActionAssigned");

        var safety = QuickWheelActionSafetyValidator.Validate(selected);
        if (!safety.IsAllowed)
            return new(QuickWheelInvokeOutcome.BlockedBySafety, selected, 0, safety.RejectionReason ?? "Blocked");

        if (executor is null)
            return new(QuickWheelInvokeOutcome.ExecutionFailed, selected, 0, "NoExecutorConfigured");

        bool ok = executor.Execute(selected, out string? error);
        return ok
            ? new(QuickWheelInvokeOutcome.Invoked, selected, 0, "OK")
            : new(QuickWheelInvokeOutcome.ExecutionFailed, selected, 0, error ?? "ExecutionFailed");
    }

    private void CloseSessionLocked()
    {
        _isOpen = false;
        _activeSessionProfile = null;
        _submenuStack.Clear();
        _hoveredWedgeIndex = -1;
        _isInCenterCancelZone = true;
    }

    private static void EnsureWedgeListSize(List<QuickWheelWedge> wedges, int count)
    {
        while (wedges.Count < count)
        {
            int idx = wedges.Count + 1;
            wedges.Add(CreateEmptyWedge(idx));
        }
        if (wedges.Count > count)
            wedges.RemoveRange(count, wedges.Count - count);
    }

    private static void SanitizeWedgeListRecursive(List<QuickWheelWedge> wedges, int currentDepth)
    {
        for (int i = 0; i < wedges.Count; i++)
        {
            var w = wedges[i];
            if (string.IsNullOrWhiteSpace(w.Id))
                w.Id = "qw-" + Guid.NewGuid().ToString("N")[..8];

            if (w.ActionKind == QuickWheelActionKind.Submenu)
            {
                if (currentDepth >= MaxSubmenuDepth)
                {
                    w.ActionKind = QuickWheelActionKind.None;
                    w.ActionTarget = string.Empty;
                    w.SubmenuWedges = [];
                }
                else
                {
                    w.ActionTarget = string.Empty;
                    w.SubmenuWedges ??= [];
                    if (w.SubmenuWedges.Count > 0)
                    {
                        EnsureWedgeListSize(w.SubmenuWedges, QuickWheelGeometry.NormalizeWedgeCount(w.SubmenuWedges.Count));
                        SanitizeWedgeListRecursive(w.SubmenuWedges, currentDepth + 1);
                    }
                }
            }
            else
            {
                if (w.SubmenuWedges is { Count: > 0 })
                    w.SubmenuWedges.Clear();
            }
        }
    }

    private void LoadOrSeed()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<QuickWheelStoreDocument>(_storePath, JsonOpts);
            if (res.Value is { Profiles.Count: > 0 } doc)
            {
                _config = (doc.Config ?? new QuickWheelConfig()).DeepClone();
                _profiles.Clear();
                foreach (var p in doc.Profiles.Take(MaxProfiles))
                {
                    var clean = p.DeepClone();
                    EnsureWedgeListSize(clean.Wedges, clean.WedgeCount);
                    SanitizeWedgeListRecursive(clean.Wedges, currentDepth: 0);
                    _profiles.Add(clean);
                }
                if (_profiles.Count > 0) return;
            }

            _config = new QuickWheelConfig();
            _profiles.Clear();
            _profiles.Add(CreateDefaultGlobalProfile());
            _profiles.Add(CreateDefaultDeveloperProfile());
        }
    }

    public static QuickWheelProfile CreateDefaultGlobalProfile() => new()
    {
        Id = "global-default",
        Name = "Varsayılan / Global",
        MatchProcessName = string.Empty,
        WedgeCount = 8,
        Wedges =
        [
            new QuickWheelWedge { Id = "w0", LabelTr = "Command Space", LabelEn = "Command Space", IconKey = "IconSearch", ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "command-space" },
            new QuickWheelWedge { Id = "w1", LabelTr = "Pencereler", LabelEn = "Switcher", IconKey = "IconWindows", ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "app-switcher" },
            new QuickWheelWedge
            {
                Id = "w2", LabelTr = "Medya ▸", LabelEn = "Media ▸", IconKey = "IconMusic",
                ActionKind = QuickWheelActionKind.Submenu,
                SubmenuWedges =
                [
                    new QuickWheelWedge { Id = "m0", LabelTr = "Oynat/Duraklat", LabelEn = "Play/Pause", IconKey = "IconMusic", ActionKind = QuickWheelActionKind.MediaControl, ActionTarget = "play-pause" },
                    new QuickWheelWedge { Id = "m1", LabelTr = "Sonraki", LabelEn = "Next", IconKey = "IconNext", ActionKind = QuickWheelActionKind.MediaControl, ActionTarget = "next" },
                    new QuickWheelWedge { Id = "m2", LabelTr = "Sessiz", LabelEn = "Mute", IconKey = "IconVolume", ActionKind = QuickWheelActionKind.MediaControl, ActionTarget = "mute" },
                    new QuickWheelWedge { Id = "m3", LabelTr = "Önceki", LabelEn = "Previous", IconKey = "IconPrev", ActionKind = QuickWheelActionKind.MediaControl, ActionTarget = "previous" }
                ]
            },
            new QuickWheelWedge { Id = "w3", LabelTr = "Ekran Görüntüsü", LabelEn = "Capture", IconKey = "IconCamera", ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "capture" },
            new QuickWheelWedge { Id = "w4", LabelTr = "Denetim Merkezi", LabelEn = "Control Center", IconKey = "IconSliders", ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "control-center" },
            new QuickWheelWedge { Id = "w5", LabelTr = "Dosya Rafı", LabelEn = "File Shelf", IconKey = "IconFolder", ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "shelf" },
            new QuickWheelWedge { Id = "w6", LabelTr = "Düzen 1", LabelEn = "Layout 1", IconKey = "IconWorkspace", ActionKind = QuickWheelActionKind.RestoreLayoutSlot, ActionTarget = "1" },
            new QuickWheelWedge { Id = "w7", LabelTr = "Odak Modu", LabelEn = "Focus", IconKey = "IconTimer", ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "focus-toggle" }
        ]
    };

    public static QuickWheelProfile CreateDefaultDeveloperProfile() => new()
    {
        Id = "app-vscode",
        Name = "VS Code",
        MatchProcessName = "Code",
        WedgeCount = 6,
        Wedges =
        [
            new QuickWheelWedge { Id = "c0", LabelTr = "Komut Paleti", LabelEn = "Command Palette", IconKey = "IconSearch", ActionKind = QuickWheelActionKind.SafeHotkey, ActionTarget = "Ctrl+Shift+P" },
            new QuickWheelWedge { Id = "c1", LabelTr = "Dosya Ara", LabelEn = "Quick Open", IconKey = "IconFolder", ActionKind = QuickWheelActionKind.SafeHotkey, ActionTarget = "Ctrl+P" },
            new QuickWheelWedge { Id = "c2", LabelTr = "Kaydet", LabelEn = "Save", IconKey = "IconCheck", ActionKind = QuickWheelActionKind.SafeHotkey, ActionTarget = "Ctrl+S" },
            new QuickWheelWedge { Id = "c3", LabelTr = "Düzen 1", LabelEn = "Layout 1", IconKey = "IconWorkspace", ActionKind = QuickWheelActionKind.RestoreLayoutSlot, ActionTarget = "1" },
            new QuickWheelWedge { Id = "c4", LabelTr = "Geri Al", LabelEn = "Undo", IconKey = "IconUndo", ActionKind = QuickWheelActionKind.SafeHotkey, ActionTarget = "Ctrl+Z" },
            new QuickWheelWedge { Id = "c5", LabelTr = "Command Space", LabelEn = "Command Space", IconKey = "IconSpark", ActionKind = QuickWheelActionKind.Ik4rusAction, ActionTarget = "command-space" }
        ]
    };

    private void SaveLocked()
    {
        try
        {
            var doc = new QuickWheelStoreDocument
            {
                FormatVersion = 1,
                Config = _config.DeepClone(),
                Profiles = _profiles.Select(p => p.DeepClone()).ToList()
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
            CloseSessionLocked();
            _state = ServiceLifecycleState.Disposed;
        }
    }
}
