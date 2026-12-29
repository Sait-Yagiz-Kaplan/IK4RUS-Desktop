using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.QuickWheel;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Gestures;

public enum GestureActivationTrigger
{
    MiddleButtonHold,
    RightButtonHold,
    XButton1Hold,
    XButton2Hold,
    AltRightClick,
    CtrlMiddleClick,
    CustomHotkey
}

public readonly record struct GesturePoint(double X, double Y, long TimestampMs = 0);

public sealed record GestureRecognitionResult(
    string Pattern,
    double TotalDistanceDip,
    int SegmentCount,
    bool WasCancelledInDeadzone);

public sealed class MouseGestureBinding
{
    public string Id { get; set; } = "mg-" + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string Pattern { get; set; } = "R"; // e.g., "R", "L", "U", "D", "D-R", "U-L"
    public string ActionKind { get; set; } = "Ik4rusAction"; // Ik4rusAction | MediaControl | SwitchDesktopSpace | RestoreLayoutSlot | OpenQuickWheel
    public string ActionTarget { get; set; } = string.Empty;
    public string AppProcessFilter { get; set; } = string.Empty; // Empty = global
    public bool Enabled { get; set; } = true;
}

internal sealed class MouseGestureStoreDocument
{
    public int FormatVersion { get; set; } = 1;
    public GestureActivationTrigger ActivationTrigger { get; set; } = GestureActivationTrigger.RightButtonHold;
    public double MinSegmentDistanceDip { get; set; } = 32.0;
    public bool CardinalOnly { get; set; } = false;
    public bool SuppressInFullscreen { get; set; } = true;
    public bool SuppressInGaming { get; set; } = true;
    public List<string> ExcludedProcesses { get; set; } = [];
    public List<MouseGestureBinding> Bindings { get; set; } = [];
}

/// <summary>
/// Shared geometric gesture recognizer used by both Mouse Gestures (Feature #8)
/// and Quick Wheel activation/direction sensing (Feature #16).
/// Pure math, DPI-normalized, zero OS hooks or keylogging.
/// </summary>
public static class MouseGestureRecognizer
{
    public const int MaxTokens = 6;
    private static readonly HashSet<string> ValidTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "U", "UR", "R", "DR", "D", "DL", "L", "UL"
    };

    public static string NormalizePattern(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return string.Empty;
        var parts = pattern.Split(['-', ' ', ',', '>'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var clean = new List<string>(Math.Min(parts.Length, MaxTokens));
        foreach (var p in parts)
        {
            string upper = p.ToUpperInvariant();
            if (!ValidTokens.Contains(upper)) return string.Empty;
            if (clean.Count == 0 || !string.Equals(clean[^1], upper, StringComparison.Ordinal))
            {
                clean.Add(upper);
                if (clean.Count >= MaxTokens) break;
            }
        }
        return string.Join("-", clean);
    }

    public static GestureRecognitionResult Recognize(
        IReadOnlyList<GesturePoint> points,
        double dpiScale = 1.0,
        double minSegmentDistanceDip = 32.0,
        bool cardinalOnly = false)
    {
        if (points is null || points.Count < 2)
            return new GestureRecognitionResult(string.Empty, 0, 0, WasCancelledInDeadzone: true);

        double safeScale = Math.Clamp(dpiScale, 0.5, 4.0);
        double thresholdPx = Math.Clamp(minSegmentDistanceDip, 12.0, 128.0) * safeScale;

        var tokens = new List<string>(MaxTokens);
        double totalPx = 0.0;
        var anchor = points[0];

        for (int i = 1; i < points.Count; i++)
        {
            var prev = points[i - 1];
            var curr = points[i];
            totalPx += double.Hypot(curr.X - prev.X, curr.Y - prev.Y);

            double dx = curr.X - anchor.X;
            double dy = curr.Y - anchor.Y;
            double segDist = double.Hypot(dx, dy);

            if (segDist < thresholdPx)
                continue;

            string dir = QuantizeDirection(dx, dy, cardinalOnly);
            if (tokens.Count == 0 || !string.Equals(tokens[^1], dir, StringComparison.Ordinal))
            {
                tokens.Add(dir);
                if (tokens.Count >= MaxTokens)
                    break;
            }

            anchor = curr;
        }

        double totalDip = totalPx / safeScale;
        if (tokens.Count == 0)
            return new GestureRecognitionResult(string.Empty, Math.Round(totalDip, 2), 0, WasCancelledInDeadzone: true);

        return new GestureRecognitionResult(
            Pattern: string.Join("-", tokens),
            TotalDistanceDip: Math.Round(totalDip, 2),
            SegmentCount: tokens.Count,
            WasCancelledInDeadzone: false);
    }

    public static string QuantizeDirection(double dx, double dy, bool cardinalOnly)
    {
        // Screen coordinates: +X is Right, +Y is Down.
        // Measure clockwise angle starting from North (0° = Up, 90° = Right, 180° = Down, 270° = Left).
        double angleDeg = (Math.Atan2(dx, -dy) * (180.0 / Math.PI) + 360.0) % 360.0;

        if (cardinalOnly)
        {
            int idx4 = (int)Math.Floor(((angleDeg + 45.0) % 360.0) / 90.0);
            return idx4 switch
            {
                0 => "U",
                1 => "R",
                2 => "D",
                _ => "L"
            };
        }

        int idx8 = (int)Math.Floor(((angleDeg + 22.5) % 360.0) / 45.0);
        return idx8 switch
        {
            0 => "U",
            1 => "UR",
            2 => "R",
            3 => "DR",
            4 => "D",
            5 => "DL",
            6 => "L",
            _ => "UL"
        };
    }
}

/// <summary>
/// Shared Mouse Gestures service (Feature #8 + shared engine for Quick Wheel #16).
/// Strictly opt-in (default OFF), event-driven, zero polling or OS hooks when disabled.
/// </summary>
public sealed class MouseGestureService : IIk4rusService
{
    public const int MaxBindings = 48;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly List<MouseGestureBinding> _bindings = [];

    private bool _isEnabled;
    private GestureActivationTrigger _activationTrigger = GestureActivationTrigger.RightButtonHold;
    private double _minSegmentDistanceDip = 32.0;
    private bool _cardinalOnly;
    private bool _suppressInFullscreen = true;
    private bool _suppressInGaming = true;
    private List<string> _excludedProcesses = [];
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;

    public string ServiceId => "MouseGestureService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => 0;
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled => _isEnabled;
    public GestureActivationTrigger ActivationTrigger { get { lock (_gate) return _activationTrigger; } }
    public double MinSegmentDistanceDip { get { lock (_gate) return _minSegmentDistanceDip; } }
    public bool CardinalOnly { get { lock (_gate) return _cardinalOnly; } }
    public bool SuppressInFullscreen { get { lock (_gate) return _suppressInFullscreen; } }
    public bool SuppressInGaming { get { lock (_gate) return _suppressInGaming; } }

    public event Action? BindingsChanged;

    public MouseGestureService(string dataDirectory, bool enabled = false)
    {
        _storePath = Path.Combine(dataDirectory, "mouse_gestures.json");
        _isEnabled = enabled;
        _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        LoadOrSeed();
    }

    public void Configure(
        bool enabled,
        GestureActivationTrigger? trigger = null,
        double? minSegmentDistanceDip = null,
        bool? cardinalOnly = null,
        bool? suppressInFullscreen = null,
        bool? suppressInGaming = null,
        IEnumerable<string>? excludedProcesses = null)
    {
        lock (_gate)
        {
            _isEnabled = enabled;
            if (trigger.HasValue) _activationTrigger = trigger.Value;
            if (minSegmentDistanceDip.HasValue) _minSegmentDistanceDip = Math.Clamp(minSegmentDistanceDip.Value, 12.0, 128.0);
            if (cardinalOnly.HasValue) _cardinalOnly = cardinalOnly.Value;
            if (suppressInFullscreen.HasValue) _suppressInFullscreen = suppressInFullscreen.Value;
            if (suppressInGaming.HasValue) _suppressInGaming = suppressInGaming.Value;
            if (excludedProcesses is not null)
            {
                _excludedProcesses = excludedProcesses
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Select(p => p.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
            SaveLocked();
        }
        BindingsChanged?.Invoke();
    }

    public bool ShouldSuppress(bool isFullscreen, bool isGamingActive, string? foregroundProcessName)
    {
        if (!_isEnabled) return true;
        lock (_gate)
        {
            if (_suppressInFullscreen && isFullscreen) return true;
            if (_suppressInGaming && isGamingActive) return true;
            if (!string.IsNullOrWhiteSpace(foregroundProcessName) &&
                _excludedProcesses.Any(p => p.Equals(foregroundProcessName.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    public IReadOnlyList<MouseGestureBinding> GetBindings()
    {
        lock (_gate) return _bindings.ToList();
    }

    public IReadOnlyList<string> GetExcludedProcesses()
    {
        lock (_gate) return [.. _excludedProcesses];
    }

    public static bool ValidateBindingSafety(MouseGestureBinding binding, out string? rejectionReason)
    {
        rejectionReason = null;
        if (binding is null) { rejectionReason = "NullBinding"; return false; }
        if (string.Equals(binding.ActionKind, "OpenQuickWheel", StringComparison.OrdinalIgnoreCase))
            return true;

        var kind = ValidatedPointerActionExecutor.ParseGestureActionKind(binding.ActionKind);
        if (kind == QuickWheelActionKind.None)
        {
            rejectionReason = $"UnsupportedGestureActionKind({binding.ActionKind})";
            return false;
        }

        var check = QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge
        {
            ActionKind = kind,
            ActionTarget = binding.ActionTarget
        });
        rejectionReason = check.RejectionReason;
        return check.IsAllowed;
    }

    public MouseGestureBinding? FindConflictingBinding(string pattern, string? appProcessFilter = null, string? excludeId = null)
    {
        string norm = MouseGestureRecognizer.NormalizePattern(pattern);
        if (string.IsNullOrEmpty(norm)) return null;
        string app = (appProcessFilter ?? string.Empty).Trim();

        lock (_gate)
        {
            return _bindings.FirstOrDefault(b =>
                b.Enabled &&
                !b.Id.Equals(excludeId, StringComparison.OrdinalIgnoreCase) &&
                b.Pattern.Equals(norm, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(b.AppProcessFilter ?? string.Empty, app, StringComparison.OrdinalIgnoreCase));
        }
    }

    public (bool Saved, string? ConflictBindingId) AddOrUpdateBinding(MouseGestureBinding binding)
    {
        string norm = MouseGestureRecognizer.NormalizePattern(binding.Pattern);
        if (string.IsNullOrEmpty(norm)) return (false, null);

        if (!ValidateBindingSafety(binding, out _))
            return (false, "SafetyRejected");

        var conflict = FindConflictingBinding(norm, binding.AppProcessFilter, binding.Id);
        if (conflict is not null)
            return (false, conflict.Id);

        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(binding.Id))
                binding.Id = "mg-" + Guid.NewGuid().ToString("N")[..8];
            binding.Pattern = norm;
            binding.AppProcessFilter = (binding.AppProcessFilter ?? string.Empty).Trim();

            int idx = _bindings.FindIndex(b => b.Id.Equals(binding.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _bindings[idx] = binding;
            else if (_bindings.Count < MaxBindings) _bindings.Add(binding);
            else return (false, null);

            SaveLocked();
        }
        BindingsChanged?.Invoke();
        return (true, null);
    }

    public bool DeleteBinding(string id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _bindings.RemoveAll(b => b.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) SaveLocked();
        }
        if (removed) BindingsChanged?.Invoke();
        return removed;
    }

    /// <summary>
    /// Recognizes a stroke and resolves the highest-specificity matching binding
    /// (app-specific binding takes precedence over global binding).
    /// </summary>
    public (GestureRecognitionResult Recognition, MouseGestureBinding? MatchedBinding) EvaluateStroke(
        IReadOnlyList<GesturePoint> points,
        double dpiScale = 1.0,
        string? foregroundProcessName = null,
        bool isFullscreen = false,
        bool isGamingActive = false)
    {
        if (ShouldSuppress(isFullscreen, isGamingActive, foregroundProcessName))
        {
            return (new GestureRecognitionResult(string.Empty, 0, 0, WasCancelledInDeadzone: true), null);
        }

        double minSeg;
        bool cardinal;
        List<MouseGestureBinding> snapshot;
        lock (_gate)
        {
            minSeg = _minSegmentDistanceDip;
            cardinal = _cardinalOnly;
            snapshot = _bindings.Where(b => b.Enabled).ToList();
        }

        var rec = MouseGestureRecognizer.Recognize(points, dpiScale, minSeg, cardinal);
        if (rec.WasCancelledInDeadzone || string.IsNullOrEmpty(rec.Pattern))
            return (rec, null);

        string proc = (foregroundProcessName ?? string.Empty).Trim();
        MouseGestureBinding? matched = null;

        if (!string.IsNullOrEmpty(proc))
        {
            matched = snapshot.FirstOrDefault(b =>
                b.Pattern.Equals(rec.Pattern, StringComparison.OrdinalIgnoreCase) &&
                b.AppProcessFilter.Equals(proc, StringComparison.OrdinalIgnoreCase));
        }

        matched ??= snapshot.FirstOrDefault(b =>
            b.Pattern.Equals(rec.Pattern, StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrEmpty(b.AppProcessFilter));

        return (rec, matched);
    }

    private void LoadOrSeed()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<MouseGestureStoreDocument>(_storePath, JsonOpts);
            if (res.Value is not null)
            {
                _activationTrigger = res.Value.ActivationTrigger;
                _minSegmentDistanceDip = Math.Clamp(res.Value.MinSegmentDistanceDip <= 0 ? 32.0 : res.Value.MinSegmentDistanceDip, 12.0, 128.0);
                _cardinalOnly = res.Value.CardinalOnly;
                _suppressInFullscreen = res.Value.SuppressInFullscreen;
                _suppressInGaming = res.Value.SuppressInGaming;
                _excludedProcesses = res.Value.ExcludedProcesses ?? [];
                _bindings.Clear();
                foreach (var b in (res.Value.Bindings ?? []).Take(MaxBindings))
                {
                    b.Pattern = MouseGestureRecognizer.NormalizePattern(b.Pattern);
                    if (!string.IsNullOrEmpty(b.Pattern)) _bindings.Add(b);
                }
                if (_bindings.Count > 0) return;
            }

            _bindings.Clear();
            _bindings.AddRange(
            [
                new MouseGestureBinding { Id = "mg-cmd", Name = "Command Space", Pattern = "U", ActionKind = "Ik4rusAction", ActionTarget = "command-space" },
                new MouseGestureBinding { Id = "mg-switcher", Name = "App Switcher", Pattern = "D", ActionKind = "Ik4rusAction", ActionTarget = "app-switcher" },
                new MouseGestureBinding { Id = "mg-prev", Name = "Previous Track", Pattern = "L", ActionKind = "MediaControl", ActionTarget = "previous" },
                new MouseGestureBinding { Id = "mg-next", Name = "Next Track", Pattern = "R", ActionKind = "MediaControl", ActionTarget = "next" },
                new MouseGestureBinding { Id = "mg-wheel", Name = "Quick Wheel", Pattern = "U-R", ActionKind = "OpenQuickWheel", ActionTarget = "default" }
            ]);
        }
    }

    private void SaveLocked()
    {
        try
        {
            var doc = new MouseGestureStoreDocument
            {
                FormatVersion = 1,
                ActivationTrigger = _activationTrigger,
                MinSegmentDistanceDip = _minSegmentDistanceDip,
                CardinalOnly = _cardinalOnly,
                SuppressInFullscreen = _suppressInFullscreen,
                SuppressInGaming = _suppressInGaming,
                ExcludedProcesses = [.. _excludedProcesses],
                Bindings = [.. _bindings]
            };
            AtomicJsonStore.SaveAtomic(_storePath, doc, JsonOpts);
        }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
        }
    }

    public void Start()
    {
        if (!_isEnabled) Configure(true);
    }

    public void Stop()
    {
        if (_isEnabled) Configure(false);
    }
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = _isEnabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}
