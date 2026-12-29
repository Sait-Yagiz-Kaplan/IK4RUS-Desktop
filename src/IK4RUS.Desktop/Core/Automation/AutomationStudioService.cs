using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Automation;

public enum AutomationTriggerKind
{
    Manual,
    TimeSchedule,
    CalendarEventDue,
    ProfileChanged,
    MediaPlaybackChanged,
    PomodoroPhaseChanged,
    ForegroundAppChanged,
    MonitorTopologyChanged,
    DownloadDetected
}

public enum AutomationConditionKind
{
    TimeWindow,
    DayOfWeek,
    ActiveProfileIs,
    ActiveProfileIsNot,
    MediaPlayingIs,
    PomodoroPhaseIs,
    GamingModeIs,
    MonitorCountAtLeast,
    ForegroundProcessEquals,
    DownloadExtensionEquals
}

/// <summary>
/// Strictly allowlisted safe local IK4RUS actions ONLY.
/// Zero arbitrary shell, executable, script, file deletion, external messaging, or network transfer actions exist.
/// </summary>
public enum AutomationActionKind
{
    SwitchTheme,
    ActivateProfile,
    SendNotification,
    StartFocusSession,
    StopFocusSession,
    StartCountdownTimer,
    SetPerformanceMode,
    SetQuietNotifications,
    MediaControl,
    TogglePerformanceOverlay,
    SwitchDesktopSpace,
    RestoreApprovedLayout
}

public enum AutomationImpactLevel
{
    Informational,
    Ik4rusState,
    DesktopAffecting
}

public enum AutomationStepPreviewStatus
{
    WillRun,
    BlockedRequiresDesktopAuthorization,
    BlockedInvalidParameter
}

public enum AutomationRunStatus
{
    Succeeded,
    DryRunReady,
    SkippedDisabled,
    SkippedTriggerMismatch,
    SkippedConditionMismatch,
    SkippedTimeWindow,
    SkippedCooldown,
    SkippedDebounce,
    SkippedSelfGeneratedEvent,
    BlockedRecursionDepth,
    BlockedRateLimit,
    BlockedDesktopAuthorization,
    BlockedValidation,
    Cancelled,
    PartialFailure,
    Failed
}

public sealed class AutomationTriggerSpec
{
    public AutomationTriggerKind Kind { get; set; } = AutomationTriggerKind.Manual;
    public string Parameter { get; set; } = string.Empty;

    public AutomationTriggerSpec Clone() => new()
    {
        Kind = Kind,
        Parameter = Parameter
    };
}

public sealed class AutomationConditionSpec
{
    public string Id { get; set; } = "cond-" + Guid.NewGuid().ToString("N")[..8];
    public AutomationConditionKind Kind { get; set; } = AutomationConditionKind.ActiveProfileIs;
    public string Value { get; set; } = string.Empty;

    public AutomationConditionSpec Clone() => new()
    {
        Id = Id,
        Kind = Kind,
        Value = Value
    };
}

public sealed class AutomationActionStep
{
    public string Id { get; set; } = "step-" + Guid.NewGuid().ToString("N")[..8];
    public AutomationActionKind Kind { get; set; } = AutomationActionKind.SendNotification;
    public string Parameter { get; set; } = string.Empty;

    public AutomationActionStep Clone() => new()
    {
        Id = Id,
        Kind = Kind,
        Parameter = Parameter
    };
}

public sealed class AutomationRule
{
    public string Id { get; set; } = "rule-" + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool Enabled { get; set; } = false;
    public int Order { get; set; }
    public int RuleVersion { get; set; } = 1;
    public AutomationTriggerSpec Trigger { get; set; } = new();
    public List<AutomationConditionSpec> Conditions { get; set; } = [];
    public List<AutomationActionStep> Steps { get; set; } = [];
    public int CooldownSeconds { get; set; } = 30;
    public int DebounceMs { get; set; } = 500;
    public string ActiveTimeWindow { get; set; } = string.Empty; // Optional "HH:mm-HH:mm"
    public List<DayOfWeek> ActiveDays { get; set; } = [];

    // Explicit per-rule desktop impact authorization bound strictly to RuleVersion
    public bool DesktopImpactAuthorized { get; set; } = false;
    public int AuthorizedRuleVersion { get; set; } = 0;
    public DateTime? AuthorizedUtc { get; set; }

    public string LastRunStatus { get; set; } = "Never";
    public DateTime? LastRunUtc { get; set; }
    public string? LastError { get; set; }

    [JsonIgnore]
    public bool HasDesktopAffectingSteps => Steps.Any(s => AutomationRuleValidator.RequiresDesktopAuthorization(s.Kind));

    [JsonIgnore]
    public bool IsDesktopAuthorizationValid =>
        !HasDesktopAffectingSteps || (DesktopImpactAuthorized && AuthorizedRuleVersion == RuleVersion && RuleVersion > 0);

    public AutomationRule Clone() => new()
    {
        Id = Id,
        Name = Name,
        Description = Description,
        Enabled = Enabled,
        Order = Order,
        RuleVersion = RuleVersion,
        Trigger = Trigger.Clone(),
        Conditions = Conditions.Select(c => c.Clone()).ToList(),
        Steps = Steps.Select(s => s.Clone()).ToList(),
        CooldownSeconds = CooldownSeconds,
        DebounceMs = DebounceMs,
        ActiveTimeWindow = ActiveTimeWindow,
        ActiveDays = [.. ActiveDays],
        DesktopImpactAuthorized = DesktopImpactAuthorized,
        AuthorizedRuleVersion = AuthorizedRuleVersion,
        AuthorizedUtc = AuthorizedUtc,
        LastRunStatus = LastRunStatus,
        LastRunUtc = LastRunUtc,
        LastError = LastError
    };
}

public sealed class AutomationHistoryEntry
{
    public string EntryId { get; set; } = "hist-" + Guid.NewGuid().ToString("N")[..10];
    public string RuleId { get; set; } = string.Empty;
    public string RuleName { get; set; } = string.Empty;
    public int RuleVersion { get; set; }
    public AutomationTriggerKind TriggerKind { get; set; }
    public bool IsDryRun { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public AutomationRunStatus Status { get; set; }
    public List<string> ActionKinds { get; set; } = [];
    public int ExecutedStepCount { get; set; }
    public int BlockedOrFailedStepCount { get; set; }
    public bool IsReversible { get; set; }
    public string Summary { get; set; } = string.Empty;

    public AutomationHistoryEntry Clone() => new()
    {
        EntryId = EntryId,
        RuleId = RuleId,
        RuleName = RuleName,
        RuleVersion = RuleVersion,
        TriggerKind = TriggerKind,
        IsDryRun = IsDryRun,
        TimestampUtc = TimestampUtc,
        Status = Status,
        ActionKinds = [.. ActionKinds],
        ExecutedStepCount = ExecutedStepCount,
        BlockedOrFailedStepCount = BlockedOrFailedStepCount,
        IsReversible = IsReversible,
        Summary = Summary
    };
}

public sealed class AutomationStudioConfig
{
    public int SchemaVersion { get; set; } = 1;
    public bool Enabled { get; set; } = false; // Strict opt-in OFF default
    public int MaxActionsPerMinute { get; set; } = 20;
    public int MaxRecursionDepth { get; set; } = 2;
    public List<AutomationRule> Rules { get; set; } = [];

    public AutomationStudioConfig Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        Enabled = Enabled,
        MaxActionsPerMinute = MaxActionsPerMinute,
        MaxRecursionDepth = MaxRecursionDepth,
        Rules = Rules.Select(r => r.Clone()).ToList()
    };
}

/// <summary>
/// Non-sensitive local event snapshot fed into Automation Studio by existing shared IK4RUS services
/// or controlled synthetic test fixtures. NEVER contains window titles, file contents, or clipboard data.
/// </summary>
public sealed record AutomationEventContext(
    AutomationTriggerKind TriggerKind,
    DateTime LocalNow,
    string ActiveProfileId = "desktop",
    bool IsMediaPlaying = false,
    string PomodoroPhase = "Idle",
    bool IsGamingModeActive = false,
    int MonitorCount = 1,
    string? ForegroundProcessName = null,
    bool IsForegroundFullscreen = false,
    string? CalendarCategory = null,
    string? DownloadExtension = null,
    string? TriggerSourceTag = null,
    bool IsSelfGenerated = false);

public sealed record AutomationStepPreviewItem(
    string StepId,
    AutomationActionKind Kind,
    string Parameter,
    AutomationImpactLevel ImpactLevel,
    bool RequiresDesktopAuthorization,
    AutomationStepPreviewStatus Status,
    string Reason);

public sealed record AutomationPreviewResult(
    string RuleId,
    string RuleName,
    int RuleVersion,
    bool WouldExecute,
    AutomationRunStatus Verdict,
    bool RequiresDesktopAuthorization,
    bool DesktopAuthorizationSatisfied,
    string DesktopImpactSummaryTr,
    string DesktopImpactSummaryEn,
    IReadOnlyList<string> FailedConditions,
    IReadOnlyList<AutomationStepPreviewItem> Steps,
    string Summary);

public sealed record AutomationStepExecutionOutcome(
    string StepId,
    AutomationActionKind Kind,
    string Parameter,
    bool Succeeded,
    bool Reversible,
    string? ReversalToken,
    string Message);

public sealed record AutomationRunResult(
    string RuleId,
    int RuleVersion,
    bool IsDryRun,
    AutomationRunStatus Status,
    int ExecutedCount,
    int FailedOrBlockedCount,
    bool CanUndo,
    IReadOnlyList<AutomationStepExecutionOutcome> Outcomes,
    string Summary);

public sealed record AutomationUndoResult(
    bool FoundRun,
    string? RuleId,
    int RevertedCount,
    int FailedCount,
    string Summary);

public sealed record AutomationValidationResult(
    bool IsValid,
    IReadOnlyList<string> Errors);

public sealed class AutomationRuleExportPackage
{
    public int SchemaVersion { get; set; } = 1;
    public string Product { get; set; } = "IK4RUS.Desktop.AutomationStudio";
    public DateTime ExportedUtc { get; set; } = DateTime.UtcNow;
    public AutomationRule Rule { get; set; } = new();
}

/// <summary>
/// Injectable allowlisted IK4RUS action adapter.
/// Production wires this strictly to existing safe Ik4rusServiceHub services;
/// headless tests inject deterministic in-memory fixtures without touching real user state.
/// </summary>
public interface IAutomationActionAdapter
{
    Task<AutomationStepExecutionOutcome> ExecuteStepAsync(
        AutomationActionStep step,
        CancellationToken ct = default);

    Task<(bool Success, string Message)> UndoStepAsync(
        AutomationActionKind kind,
        string reversalToken,
        CancellationToken ct = default);
}

/// <summary>
/// Strict safety, schema, bounds, and impact validator for Automation Studio rules and imported packages.
/// </summary>
public static class AutomationRuleValidator
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxRules = 32;
    public const int MaxConditionsPerRule = 8;
    public const int MaxStepsPerRule = 6;
    public const int MaxPackageBytes = 64 * 1024;
    public const int MinCooldownSeconds = 5;
    public const int MaxCooldownSeconds = 86400;
    public const int MaxDebounceMs = 10000;

    private static readonly Regex SafeIdRegex = new(@"^[A-Za-z0-9_\-\.]{1,64}$", RegexOptions.Compiled);
    private static readonly Regex TimeHhMmRegex = new(@"^(?:[01]\d|2[0-3]):[0-5]\d$", RegexOptions.Compiled);

    private static readonly string[] ForbiddenTokens =
    [
        "powershell", "pwsh", "cmd.exe", "wscript", "cscript", "mshta", "reg.exe", "regedit",
        "rundll32", "schtasks", "certutil", "bitsadmin", "curl ", "wget ", "invoke-webrequest",
        "process.start", "objectdataprovider", "x:class", "<script", "javascript:", "file://",
        "http://", "https://", "\\\\", "../", "..\\", "del ", "rm ", "rmdir", "format ", "shutdown"
    ];

    public static AutomationImpactLevel GetImpactLevel(AutomationActionKind kind) => kind switch
    {
        AutomationActionKind.SendNotification => AutomationImpactLevel.Informational,
        AutomationActionKind.TogglePerformanceOverlay or
        AutomationActionKind.SwitchDesktopSpace or
        AutomationActionKind.RestoreApprovedLayout => AutomationImpactLevel.DesktopAffecting,
        _ => AutomationImpactLevel.Ik4rusState
    };

    public static bool RequiresDesktopAuthorization(AutomationActionKind kind) =>
        GetImpactLevel(kind) == AutomationImpactLevel.DesktopAffecting;

    public static string DescribeDesktopImpact(AutomationRule rule, bool turkish)
    {
        var affected = rule.Steps.Where(s => RequiresDesktopAuthorization(s.Kind)).ToList();
        if (affected.Count == 0)
        {
            return turkish
                ? "Masaüstü pencere düzeni veya katman etkisi yok (yalnızca güvenli IK4RUS içi durum)."
                : "No desktop window layout or overlay impact (safe internal IK4RUS state only).";
        }

        var parts = new List<string>(affected.Count);
        foreach (var step in affected)
        {
            parts.Add(step.Kind switch
            {
                AutomationActionKind.SwitchDesktopSpace => turkish
                    ? $"Masaüstü Alanı değiştirir ({step.Parameter})"
                    : $"Switches Desktop Space ({step.Parameter})",
                AutomationActionKind.RestoreApprovedLayout => turkish
                    ? $"Onaylı pencere düzenini uygular ({step.Parameter})"
                    : $"Applies approved window layout ({step.Parameter})",
                AutomationActionKind.TogglePerformanceOverlay => turkish
                    ? $"Performans Katmanını değiştirir ({step.Parameter})"
                    : $"Changes Performance Overlay visibility ({step.Parameter})",
                _ => step.Kind.ToString()
            });
        }
        return string.Join(" · ", parts);
    }

    public static bool ContainsForbiddenContent(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (text.Contains('\0')) return true;
        foreach (string tok in ForbiddenTokens)
        {
            if (text.Contains(tok, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static AutomationValidationResult ValidateRule(AutomationRule? rule)
    {
        var errors = new List<string>();
        if (rule is null)
            return new AutomationValidationResult(false, ["Rule is null."]);

        if (string.IsNullOrWhiteSpace(rule.Name) || rule.Name.Trim().Length > 80)
            errors.Add("Rule name must be 1..80 characters.");
        if (ContainsForbiddenContent(rule.Name) || ContainsForbiddenContent(rule.Description))
            errors.Add("Forbidden content detected in rule metadata.");

        if (!Enum.IsDefined(typeof(AutomationTriggerKind), rule.Trigger.Kind))
            errors.Add("Unsupported trigger kind.");
        if (ContainsForbiddenContent(rule.Trigger.Parameter))
            errors.Add("Forbidden token in trigger parameter.");
        ValidateTriggerParameter(rule.Trigger, errors);

        if (rule.CooldownSeconds < MinCooldownSeconds || rule.CooldownSeconds > MaxCooldownSeconds)
            errors.Add($"CooldownSeconds must be between {MinCooldownSeconds} and {MaxCooldownSeconds}.");
        if (rule.DebounceMs < 0 || rule.DebounceMs > MaxDebounceMs)
            errors.Add($"DebounceMs must be between 0 and {MaxDebounceMs}.");

        if (!string.IsNullOrWhiteSpace(rule.ActiveTimeWindow) && !TryParseTimeWindow(rule.ActiveTimeWindow, out _, out _))
            errors.Add("ActiveTimeWindow must use HH:mm-HH:mm format.");

        if (rule.Conditions.Count > MaxConditionsPerRule)
            errors.Add($"Maximum {MaxConditionsPerRule} conditions per rule.");
        foreach (var cond in rule.Conditions)
        {
            if (!Enum.IsDefined(typeof(AutomationConditionKind), cond.Kind))
                errors.Add("Unsupported condition kind.");
            if (ContainsForbiddenContent(cond.Value))
                errors.Add("Forbidden token in condition value.");
            ValidateCondition(cond, errors);
        }

        if (rule.Steps.Count == 0)
            errors.Add("Rule must define at least 1 allowlisted action step.");
        if (rule.Steps.Count > MaxStepsPerRule)
            errors.Add($"Maximum {MaxStepsPerRule} steps per rule.");

        foreach (var step in rule.Steps)
        {
            if (!Enum.IsDefined(typeof(AutomationActionKind), step.Kind))
            {
                errors.Add("Unsupported or non-allowlisted action kind.");
                continue;
            }
            if (ContainsForbiddenContent(step.Parameter))
            {
                errors.Add($"Forbidden token in step parameter ({step.Kind}).");
                continue;
            }
            string? stepErr = ValidateStepParameter(step.Kind, step.Parameter);
            if (stepErr is not null) errors.Add(stepErr);
        }

        return new AutomationValidationResult(errors.Count == 0, errors);
    }

    public static string? ValidateStepParameter(AutomationActionKind kind, string? rawParam)
    {
        string p = (rawParam ?? string.Empty).Trim();
        if (ContainsForbiddenContent(p)) return $"Forbidden content in {kind} parameter.";
        if (p.Length > 180) return $"Parameter too long for {kind} (max 180 chars).";

        return kind switch
        {
            AutomationActionKind.SwitchTheme =>
                SafeIdRegex.IsMatch(p) ? null : "SwitchTheme requires a valid theme ID.",
            AutomationActionKind.ActivateProfile =>
                SafeIdRegex.IsMatch(p) ? null : "ActivateProfile requires a valid profile ID.",
            AutomationActionKind.SendNotification =>
                p.Length is >= 1 and <= 140 ? null : "SendNotification requires 1..140 char message.",
            AutomationActionKind.StartFocusSession =>
                int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mins) && mins is >= 1 and <= 180
                    ? null
                    : "StartFocusSession requires minutes in 1..180.",
            AutomationActionKind.StopFocusSession => null,
            AutomationActionKind.StartCountdownTimer =>
                int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out int secs) && secs is >= 5 and <= 86400
                    ? null
                    : "StartCountdownTimer requires seconds in 5..86400.",
            AutomationActionKind.SetPerformanceMode =>
                p.Equals("Eco", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("Balanced", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("Smooth", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : "SetPerformanceMode requires Eco, Balanced, or Smooth.",
            AutomationActionKind.SetQuietNotifications =>
                p.Equals("on", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("off", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("false", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : "SetQuietNotifications requires on/off or true/false.",
            AutomationActionKind.MediaControl =>
                p.Equals("play-pause", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("next", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("previous", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : "MediaControl requires play-pause, next, or previous.",
            AutomationActionKind.TogglePerformanceOverlay =>
                p.Equals("show", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("hide", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("toggle", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : "TogglePerformanceOverlay requires show, hide, or toggle.",
            AutomationActionKind.SwitchDesktopSpace =>
                SafeIdRegex.IsMatch(p) ? null : "SwitchDesktopSpace requires a valid Space ID.",
            AutomationActionKind.RestoreApprovedLayout =>
                SafeIdRegex.IsMatch(p) ? null : "RestoreApprovedLayout requires a valid Layout ID or slot (1..3).",
            _ => "Action kind is not allowlisted."
        };
    }

    private static void ValidateTriggerParameter(AutomationTriggerSpec trigger, List<string> errors)
    {
        string p = (trigger.Parameter ?? string.Empty).Trim();
        switch (trigger.Kind)
        {
            case AutomationTriggerKind.TimeSchedule:
                if (!TimeHhMmRegex.IsMatch(p))
                    errors.Add("TimeSchedule trigger requires HH:mm.");
                break;
            case AutomationTriggerKind.ProfileChanged:
                if (!string.IsNullOrEmpty(p) && !SafeIdRegex.IsMatch(p))
                    errors.Add("ProfileChanged parameter must be empty or a valid profile ID.");
                break;
            case AutomationTriggerKind.MediaPlaybackChanged:
                if (!string.IsNullOrEmpty(p) &&
                    !p.Equals("playing", StringComparison.OrdinalIgnoreCase) &&
                    !p.Equals("paused", StringComparison.OrdinalIgnoreCase) &&
                    !p.Equals("any", StringComparison.OrdinalIgnoreCase))
                    errors.Add("MediaPlaybackChanged parameter must be playing, paused, or any.");
                break;
            case AutomationTriggerKind.PomodoroPhaseChanged:
                if (!string.IsNullOrEmpty(p) &&
                    !p.Equals("Work", StringComparison.OrdinalIgnoreCase) &&
                    !p.Equals("ShortBreak", StringComparison.OrdinalIgnoreCase) &&
                    !p.Equals("LongBreak", StringComparison.OrdinalIgnoreCase) &&
                    !p.Equals("Idle", StringComparison.OrdinalIgnoreCase))
                    errors.Add("PomodoroPhaseChanged parameter must be Work, ShortBreak, LongBreak, or Idle.");
                break;
            case AutomationTriggerKind.ForegroundAppChanged:
                if (string.IsNullOrEmpty(p) || p.Length > 64 || p.Contains('\\') || p.Contains('/'))
                    errors.Add("ForegroundAppChanged requires a safe process name without paths.");
                break;
            case AutomationTriggerKind.MonitorTopologyChanged:
                if (!string.IsNullOrEmpty(p) && (!int.TryParse(p, out int mc) || mc < 1 || mc > 16))
                    errors.Add("MonitorTopologyChanged parameter must be empty or monitor count 1..16.");
                break;
            case AutomationTriggerKind.DownloadDetected:
                if (!string.IsNullOrEmpty(p) && (!p.StartsWith('.') || p.Length > 12 || p.Contains('\\') || p.Contains('/')))
                    errors.Add("DownloadDetected parameter must be empty or an extension like .pdf.");
                break;
        }
    }

    private static void ValidateCondition(AutomationConditionSpec cond, List<string> errors)
    {
        string v = (cond.Value ?? string.Empty).Trim();
        switch (cond.Kind)
        {
            case AutomationConditionKind.TimeWindow:
                if (!TryParseTimeWindow(v, out _, out _))
                    errors.Add("TimeWindow condition requires HH:mm-HH:mm.");
                break;
            case AutomationConditionKind.MonitorCountAtLeast:
                if (!int.TryParse(v, out int n) || n < 1 || n > 16)
                    errors.Add("MonitorCountAtLeast requires 1..16.");
                break;
            case AutomationConditionKind.MediaPlayingIs:
            case AutomationConditionKind.GamingModeIs:
                if (!bool.TryParse(v, out _))
                    errors.Add($"{cond.Kind} requires true or false.");
                break;
            case AutomationConditionKind.ForegroundProcessEquals:
                if (string.IsNullOrEmpty(v) || v.Contains('\\') || v.Contains('/'))
                    errors.Add("ForegroundProcessEquals requires a safe process name.");
                break;
            case AutomationConditionKind.DownloadExtensionEquals:
                if (string.IsNullOrEmpty(v) || !v.StartsWith('.') || v.Length > 12)
                    errors.Add("DownloadExtensionEquals requires extension like .zip.");
                break;
        }
    }

    public static bool TryParseTimeWindow(string raw, out TimeOnly start, out TimeOnly end)
    {
        start = default;
        end = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var parts = raw.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2) return false;
        return TimeOnly.TryParseExact(parts[0], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out start) &&
               TimeOnly.TryParseExact(parts[1], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out end);
    }

    public static bool IsTimeInWindow(TimeOnly now, TimeOnly start, TimeOnly end) =>
        start <= end ? (now >= start && now <= end) : (now >= start || now <= end);
}

/// <summary>
/// V3.0 Automation Studio Service (Feature #14):
/// - Strictly opt-in OFF default (zero polling, zero subscriptions when disabled).
/// - Typed local trigger / condition / allowlisted IK4RUS action models.
/// - Rule/version binding with explicit per-rule desktop authorization that invalidates automatically on edit or import.
/// - Dry-run preview, strict import validation, bounded recursion/rate/cooldown/debounce/time-window guards,
///   self-generated event suppression, cancellation, guarded reversible undo, and non-sensitive history metadata.
/// </summary>
public sealed class AutomationStudioService : IIk4rusService
{
    public const int MaxHistoryEntries = 100;
    public const int MaxUndoStack = 20;
    public static readonly TimeSpan SelfSuppressionWindow = TimeSpan.FromSeconds(3);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed record ReversibleRunRecord(
        string RuleId,
        int RuleVersion,
        DateTime ExecutedUtc,
        IReadOnlyList<(AutomationActionKind Kind, string ReversalToken)> Reversals);

    private readonly object _gate = new();
    private readonly string _configPath;
    private readonly string _historyPath;
    private IAutomationActionAdapter? _actionAdapter;

    private AutomationStudioConfig _config = new();
    private readonly List<AutomationHistoryEntry> _history = [];
    private readonly Dictionary<string, DateTime> _lastRuleRunUtc = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _lastRuleEventUtc = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<DateTime> _recentGlobalActionUtc = new();
    private readonly Dictionary<AutomationTriggerKind, DateTime> _selfSuppressedUntilUtc = [];
    private readonly Stack<ReversibleRunRecord> _undoStack = new();

    private int _activeRecursionDepth;
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;
    private bool _disposed;

    public string ServiceId => "AutomationStudioService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount =>
        (ConfigChanged?.GetInvocationList().Length ?? 0) +
        (HistoryChanged?.GetInvocationList().Length ?? 0);
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }
    public bool IsEnabled { get { lock (_gate) return _config.Enabled; } }
    public bool CanUndoLastRun { get { lock (_gate) return _undoStack.Count > 0; } }

    public event Action? ConfigChanged;
    public event Action? HistoryChanged;
    public event Action<AutomationRunResult>? RuleExecuted;

    public AutomationStudioService(
        string dataDirectory,
        IAutomationActionAdapter? actionAdapter = null,
        bool enabled = false)
    {
        _configPath = Path.Combine(dataDirectory, "automation_studio.json");
        _historyPath = Path.Combine(dataDirectory, "automation_history.json");
        _actionAdapter = actionAdapter;

        Load();
        if (enabled && !_config.Enabled)
            _config.Enabled = true;

        _state = _config.Enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
    }

    public void AttachActionAdapter(IAutomationActionAdapter adapter)
    {
        lock (_gate) _actionAdapter = adapter;
    }

    public AutomationStudioConfig GetConfig()
    {
        lock (_gate) return _config.Clone();
    }

    public IReadOnlyList<AutomationRule> GetRules()
    {
        lock (_gate)
            return _config.Rules
                .OrderBy(r => r.Order)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => r.Clone())
                .ToList();
    }

    public AutomationRule? GetRule(string ruleId)
    {
        if (string.IsNullOrWhiteSpace(ruleId)) return null;
        lock (_gate)
            return _config.Rules.FirstOrDefault(r => r.Id.Equals(ruleId.Trim(), StringComparison.OrdinalIgnoreCase))?.Clone();
    }

    public IReadOnlyList<AutomationHistoryEntry> GetHistory()
    {
        lock (_gate) return _history.Select(h => h.Clone()).ToList();
    }

    public void SetEnabled(bool enabled)
    {
        bool changed;
        lock (_gate)
        {
            if (_disposed) return;
            changed = _config.Enabled != enabled;
            _config.Enabled = enabled;
            _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
            if (changed) SaveConfigLocked();
        }
        if (changed) ConfigChanged?.Invoke();
    }

    public (bool Success, AutomationRule? Rule, IReadOnlyList<string> Errors) AddOrUpdateRule(AutomationRule candidate)
    {
        var val = AutomationRuleValidator.ValidateRule(candidate);
        if (!val.IsValid)
            return (false, null, val.Errors);

        AutomationRule saved;
        lock (_gate)
        {
            if (_disposed)
                return (false, null, ["Service disposed."]);

            var clean = candidate.Clone();
            if (string.IsNullOrWhiteSpace(clean.Id))
                clean.Id = "rule-" + Guid.NewGuid().ToString("N")[..8];
            clean.Name = clean.Name.Trim();
            clean.Description = (clean.Description ?? string.Empty).Trim();
            clean.CooldownSeconds = Math.Clamp(clean.CooldownSeconds, AutomationRuleValidator.MinCooldownSeconds, AutomationRuleValidator.MaxCooldownSeconds);
            clean.DebounceMs = Math.Clamp(clean.DebounceMs, 0, AutomationRuleValidator.MaxDebounceMs);

            int idx = _config.Rules.FindIndex(r => r.Id.Equals(clean.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                var prev = _config.Rules[idx];
                bool definitionChanged = DidRuleDefinitionChange(prev, clean);
                clean.RuleVersion = definitionChanged ? Math.Max(1, prev.RuleVersion) + 1 : Math.Max(1, prev.RuleVersion);
                clean.Order = prev.Order;

                if (definitionChanged)
                {
                    // Security guarantee: editing trigger, conditions, or steps ALWAYS revokes prior desktop authorization!
                    clean.DesktopImpactAuthorized = false;
                    clean.AuthorizedRuleVersion = 0;
                    clean.AuthorizedUtc = null;
                }
                else
                {
                    clean.DesktopImpactAuthorized = prev.DesktopImpactAuthorized;
                    clean.AuthorizedRuleVersion = prev.AuthorizedRuleVersion;
                    clean.AuthorizedUtc = prev.AuthorizedUtc;
                }

                clean.LastRunStatus = prev.LastRunStatus;
                clean.LastRunUtc = prev.LastRunUtc;
                clean.LastError = prev.LastError;
                _config.Rules[idx] = clean;
            }
            else
            {
                if (_config.Rules.Count >= AutomationRuleValidator.MaxRules)
                    return (false, null, [$"Maximum {AutomationRuleValidator.MaxRules} rules reached."]);

                clean.RuleVersion = 1;
                clean.Order = _config.Rules.Count;
                clean.DesktopImpactAuthorized = false;
                clean.AuthorizedRuleVersion = 0;
                clean.AuthorizedUtc = null;
                _config.Rules.Add(clean);
            }

            NormalizeRuleOrderLocked();
            SaveConfigLocked();
            saved = clean.Clone();
        }

        ConfigChanged?.Invoke();
        return (true, saved, []);
    }

    public bool SetRuleEnabled(string ruleId, bool enabled)
    {
        bool changed = false;
        lock (_gate)
        {
            var r = _config.Rules.FirstOrDefault(x => x.Id.Equals(ruleId, StringComparison.OrdinalIgnoreCase));
            if (r is null) return false;
            if (r.Enabled != enabled)
            {
                r.Enabled = enabled;
                changed = true;
                SaveConfigLocked();
            }
        }
        if (changed) ConfigChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Explicitly authorizes desktop-affecting actions for ONE exact (ruleId, expectedRuleVersion).
    /// Fails if ruleVersion is stale so user always authorizes the exact reviewed definition.
    /// </summary>
    public bool SetDesktopImpactAuthorization(string ruleId, int expectedRuleVersion, bool authorized)
    {
        bool ok = false;
        lock (_gate)
        {
            var r = _config.Rules.FirstOrDefault(x => x.Id.Equals(ruleId, StringComparison.OrdinalIgnoreCase));
            if (r is null || r.RuleVersion != expectedRuleVersion) return false;
            r.DesktopImpactAuthorized = authorized;
            r.AuthorizedRuleVersion = authorized ? r.RuleVersion : 0;
            r.AuthorizedUtc = authorized ? DateTime.UtcNow : null;
            SaveConfigLocked();
            ok = true;
        }
        if (ok) ConfigChanged?.Invoke();
        return ok;
    }

    public bool DeleteRule(string ruleId)
    {
        bool removed;
        lock (_gate)
        {
            removed = _config.Rules.RemoveAll(r => r.Id.Equals(ruleId, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                NormalizeRuleOrderLocked();
                SaveConfigLocked();
            }
        }
        if (removed) ConfigChanged?.Invoke();
        return removed;
    }

    public AutomationRule? DuplicateRule(string ruleId)
    {
        AutomationRule? copy = null;
        lock (_gate)
        {
            if (_config.Rules.Count >= AutomationRuleValidator.MaxRules) return null;
            var src = _config.Rules.FirstOrDefault(r => r.Id.Equals(ruleId, StringComparison.OrdinalIgnoreCase));
            if (src is null) return null;

            copy = src.Clone();
            copy.Id = "rule-" + Guid.NewGuid().ToString("N")[..8];
            copy.Name = $"{src.Name} (Copy)";
            copy.Enabled = false;
            copy.RuleVersion = 1;
            copy.DesktopImpactAuthorized = false;
            copy.AuthorizedRuleVersion = 0;
            copy.AuthorizedUtc = null;
            copy.LastRunStatus = "Never";
            copy.LastRunUtc = null;
            copy.LastError = null;
            copy.Order = _config.Rules.Count;
            _config.Rules.Add(copy);
            NormalizeRuleOrderLocked();
            SaveConfigLocked();
            copy = copy.Clone();
        }
        ConfigChanged?.Invoke();
        return copy;
    }

    public bool MoveRule(string ruleId, int delta)
    {
        bool moved = false;
        lock (_gate)
        {
            var ordered = _config.Rules.OrderBy(r => r.Order).ToList();
            int idx = ordered.FindIndex(r => r.Id.Equals(ruleId, StringComparison.OrdinalIgnoreCase));
            int targetIdx = idx + delta;
            if (idx < 0 || targetIdx < 0 || targetIdx >= ordered.Count) return false;

            (ordered[idx], ordered[targetIdx]) = (ordered[targetIdx], ordered[idx]);
            for (int i = 0; i < ordered.Count; i++) ordered[i].Order = i;
            _config.Rules = ordered;
            SaveConfigLocked();
            moved = true;
        }
        if (moved) ConfigChanged?.Invoke();
        return moved;
    }

    public string ExportRuleJson(string ruleId)
    {
        var rule = GetRule(ruleId) ?? throw new InvalidOperationException($"Rule not found: {ruleId}");
        // Strip runtime/authorization state on export so recipients always review & authorize explicitly
        var clean = rule.Clone();
        clean.Enabled = false;
        clean.DesktopImpactAuthorized = false;
        clean.AuthorizedRuleVersion = 0;
        clean.AuthorizedUtc = null;
        clean.LastRunStatus = "Never";
        clean.LastRunUtc = null;
        clean.LastError = null;

        var pkg = new AutomationRuleExportPackage
        {
            SchemaVersion = AutomationRuleValidator.CurrentSchemaVersion,
            ExportedUtc = DateTime.UtcNow,
            Rule = clean
        };
        return JsonSerializer.Serialize(pkg, JsonOpts);
    }

    /// <summary>
    /// Strictly validates an imported serialized rule JSON package.
    /// Rejects oversized payloads, forbidden tokens, wrong schema versions, or non-allowlisted actions.
    /// ALWAYS imports with Enabled=false and DesktopImpactAuthorized=false.
    /// </summary>
    public (bool Success, AutomationRule? ImportedRule, string Message) ImportRuleJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return (false, null, "Empty automation rule package.");
        if (Encoding.UTF8.GetByteCount(json) > AutomationRuleValidator.MaxPackageBytes)
            return (false, null, "Package exceeds 64 KB security limit.");
        if (AutomationRuleValidator.ContainsForbiddenContent(json))
            return (false, null, "Security rejection: forbidden executable/script/network content detected.");

        AutomationRuleExportPackage? pkg;
        try
        {
            pkg = JsonSerializer.Deserialize<AutomationRuleExportPackage>(json, JsonOpts);
        }
        catch (Exception ex)
        {
            return (false, null, $"Invalid JSON schema: {ex.Message}");
        }

        if (pkg is null || pkg.SchemaVersion != AutomationRuleValidator.CurrentSchemaVersion || pkg.Rule is null)
            return (false, null, "Unsupported schema version or missing rule definition.");

        if (!string.Equals(pkg.Product, "IK4RUS.Desktop.AutomationStudio", StringComparison.OrdinalIgnoreCase))
            return (false, null, "Unrecognized package product header.");

        var candidate = pkg.Rule.Clone();
        candidate.Id = "rule-" + Guid.NewGuid().ToString("N")[..8];
        candidate.Enabled = false; // NEVER auto-enable imported rules
        candidate.DesktopImpactAuthorized = false; // NEVER trust pre-authorized imports
        candidate.AuthorizedRuleVersion = 0;
        candidate.AuthorizedUtc = null;
        candidate.RuleVersion = 1;
        candidate.LastRunStatus = "Imported";
        candidate.LastRunUtc = null;
        candidate.LastError = null;

        var (ok, saved, errs) = AddOrUpdateRule(candidate);
        if (!ok || saved is null)
            return (false, null, string.Join(" ", errs));

        return (true, saved, "Imported disabled for review.");
    }

    /// <summary>
    /// Evaluates a rule strictly in DRY-RUN preview mode without executing any action or mutating state.
    /// </summary>
    public AutomationPreviewResult PreviewRule(
        string ruleId,
        AutomationEventContext ctx,
        DateTime? utcNow = null,
        bool ignoreTriggerCheck = false)
    {
        var nowUtc = utcNow ?? DateTime.UtcNow;
        var rule = GetRule(ruleId);
        if (rule is null)
        {
            return new AutomationPreviewResult(
                ruleId, string.Empty, 0, false, AutomationRunStatus.BlockedValidation,
                false, false, string.Empty, string.Empty, ["RuleNotFound"], [], "Rule not found.");
        }

        var val = AutomationRuleValidator.ValidateRule(rule);
        string impactTr = AutomationRuleValidator.DescribeDesktopImpact(rule, turkish: true);
        string impactEn = AutomationRuleValidator.DescribeDesktopImpact(rule, turkish: false);

        var stepPreviews = new List<AutomationStepPreviewItem>(rule.Steps.Count);
        foreach (var step in rule.Steps)
        {
            var impact = AutomationRuleValidator.GetImpactLevel(step.Kind);
            bool reqAuth = AutomationRuleValidator.RequiresDesktopAuthorization(step.Kind);
            string? paramErr = AutomationRuleValidator.ValidateStepParameter(step.Kind, step.Parameter);
            AutomationStepPreviewStatus st;
            string reason;
            if (paramErr is not null)
            {
                st = AutomationStepPreviewStatus.BlockedInvalidParameter;
                reason = paramErr;
            }
            else if (reqAuth && !rule.IsDesktopAuthorizationValid)
            {
                st = AutomationStepPreviewStatus.BlockedRequiresDesktopAuthorization;
                reason = "Requires explicit user desktop authorization for current rule version.";
            }
            else
            {
                st = AutomationStepPreviewStatus.WillRun;
                reason = "Ready";
            }

            stepPreviews.Add(new AutomationStepPreviewItem(step.Id, step.Kind, step.Parameter, impact, reqAuth, st, reason));
        }

        if (!val.IsValid)
        {
            return new AutomationPreviewResult(
                rule.Id, rule.Name, rule.RuleVersion, false, AutomationRunStatus.BlockedValidation,
                rule.HasDesktopAffectingSteps, rule.IsDesktopAuthorizationValid,
                impactTr, impactEn, val.Errors, stepPreviews, string.Join("; ", val.Errors));
        }

        if (!ignoreTriggerCheck && !DoesTriggerMatch(rule.Trigger, ctx))
        {
            return new AutomationPreviewResult(
                rule.Id, rule.Name, rule.RuleVersion, false, AutomationRunStatus.SkippedTriggerMismatch,
                rule.HasDesktopAffectingSteps, rule.IsDesktopAuthorizationValid,
                impactTr, impactEn, [], stepPreviews, $"Trigger {rule.Trigger.Kind} did not match {ctx.TriggerKind}.");
        }

        if (!MatchesTimeAndDays(rule, ctx.LocalNow))
        {
            return new AutomationPreviewResult(
                rule.Id, rule.Name, rule.RuleVersion, false, AutomationRunStatus.SkippedTimeWindow,
                rule.HasDesktopAffectingSteps, rule.IsDesktopAuthorizationValid,
                impactTr, impactEn, ["OutsideActiveTimeWindow"], stepPreviews, "Outside configured active time window or day filter.");
        }

        var failedConds = EvaluateConditions(rule.Conditions, ctx);
        if (failedConds.Count > 0)
        {
            return new AutomationPreviewResult(
                rule.Id, rule.Name, rule.RuleVersion, false, AutomationRunStatus.SkippedConditionMismatch,
                rule.HasDesktopAffectingSteps, rule.IsDesktopAuthorizationValid,
                impactTr, impactEn, failedConds, stepPreviews, $"Condition(s) not met: {string.Join(", ", failedConds)}");
        }

        lock (_gate)
        {
            if (_lastRuleRunUtc.TryGetValue(rule.Id, out var lastRun) &&
                (nowUtc - lastRun).TotalSeconds < rule.CooldownSeconds)
            {
                return new AutomationPreviewResult(
                    rule.Id, rule.Name, rule.RuleVersion, false, AutomationRunStatus.SkippedCooldown,
                    rule.HasDesktopAffectingSteps, rule.IsDesktopAuthorizationValid,
                    impactTr, impactEn, [], stepPreviews, "Cooldown active.");
            }
        }

        if (rule.HasDesktopAffectingSteps && !rule.IsDesktopAuthorizationValid)
        {
            return new AutomationPreviewResult(
                rule.Id, rule.Name, rule.RuleVersion, false, AutomationRunStatus.BlockedDesktopAuthorization,
                true, false, impactTr, impactEn, [], stepPreviews,
                "Blocked: desktop-affecting action requires explicit per-rule user authorization.");
        }

        return new AutomationPreviewResult(
            rule.Id, rule.Name, rule.RuleVersion, true, AutomationRunStatus.DryRunReady,
            rule.HasDesktopAffectingSteps, rule.IsDesktopAuthorizationValid,
            impactTr, impactEn, [], stepPreviews,
            $"Dry-run ready: {stepPreviews.Count} allowlisted step(s) would execute.");
    }

    /// <summary>
    /// Handles a local event from shared IK4RUS services (when enabled) and runs matching enabled rules
    /// with full self-event suppression, recursion cap, rate cap, cooldown, debounce, and desktop auth guards.
    /// </summary>
    public async Task<IReadOnlyList<AutomationRunResult>> HandleEventAsync(
        AutomationEventContext ctx,
        DateTime? utcNow = null,
        CancellationToken ct = default)
    {
        var nowUtc = utcNow ?? DateTime.UtcNow;
        List<AutomationRule> candidateRules;

        lock (_gate)
        {
            if (_disposed || !_config.Enabled)
                return [];

            if (ctx.IsSelfGenerated ||
                (_selfSuppressedUntilUtc.TryGetValue(ctx.TriggerKind, out var suppressUntil) && nowUtc < suppressUntil))
            {
                return [new AutomationRunResult(
                    "self-suppressed", 0, false, AutomationRunStatus.SkippedSelfGeneratedEvent,
                    0, 0, CanUndoLastRun, [], $"Suppressed self-generated {ctx.TriggerKind} event.")];
            }

            if (_activeRecursionDepth >= _config.MaxRecursionDepth)
            {
                return [new AutomationRunResult(
                    "recursion-guard", 0, false, AutomationRunStatus.BlockedRecursionDepth,
                    0, 0, CanUndoLastRun, [], $"Blocked: max recursion depth ({_config.MaxRecursionDepth}) reached.")];
            }

            candidateRules = _config.Rules
                .Where(r => r.Enabled && r.Trigger.Kind == ctx.TriggerKind)
                .OrderBy(r => r.Order)
                .Select(r => r.Clone())
                .ToList();
        }

        var results = new List<AutomationRunResult>();
        foreach (var rule in candidateRules)
        {
            ct.ThrowIfCancellationRequested();
            if (!DoesTriggerMatch(rule.Trigger, ctx))
                continue;

            var res = await ExecuteRuleInternalAsync(
                rule, ctx, dryRun: false, explicitRuleVersion: rule.RuleVersion,
                ignoreModuleEnabled: false, ignoreTriggerCheck: true, nowUtc, ct).ConfigureAwait(false);
            results.Add(res);
        }

        return results;
    }

    /// <summary>
    /// Executes or dry-runs a specific rule explicitly (e.g., from Automation Studio UI or Command Space).
    /// Binds strictly to expectedRuleVersion when provided.
    /// </summary>
    public Task<AutomationRunResult> ExecuteRuleAsync(
        string ruleId,
        AutomationEventContext ctx,
        bool dryRun = false,
        int? expectedRuleVersion = null,
        DateTime? utcNow = null,
        CancellationToken ct = default)
    {
        var nowUtc = utcNow ?? DateTime.UtcNow;
        var rule = GetRule(ruleId);
        if (rule is null)
        {
            return Task.FromResult(new AutomationRunResult(
                ruleId, 0, dryRun, AutomationRunStatus.BlockedValidation,
                0, 1, CanUndoLastRun, [], "Rule not found."));
        }

        if (expectedRuleVersion.HasValue && rule.RuleVersion != expectedRuleVersion.Value)
        {
            return Task.FromResult(new AutomationRunResult(
                rule.Id, rule.RuleVersion, dryRun, AutomationRunStatus.BlockedValidation,
                0, 1, CanUndoLastRun, [],
                $"Rule version mismatch (expected v{expectedRuleVersion.Value}, current v{rule.RuleVersion})."));
        }

        return ExecuteRuleInternalAsync(
            rule, ctx, dryRun, explicitRuleVersion: rule.RuleVersion,
            ignoreModuleEnabled: dryRun, ignoreTriggerCheck: ctx.TriggerKind == AutomationTriggerKind.Manual,
            nowUtc, ct);
    }

    /// <summary>
    /// Reverts the most recent guarded reversible automation run (LIFO order).
    /// </summary>
    public async Task<AutomationUndoResult> UndoLastRunAsync(CancellationToken ct = default)
    {
        ReversibleRunRecord? record;
        IAutomationActionAdapter? adapter;
        lock (_gate)
        {
            if (_undoStack.Count == 0)
                return new AutomationUndoResult(false, null, 0, 0, "No reversible automation run to undo.");
            record = _undoStack.Pop();
            adapter = _actionAdapter;
        }

        if (adapter is null)
            return new AutomationUndoResult(true, record.RuleId, 0, record.Reversals.Count, "No action adapter attached.");

        int reverted = 0, failed = 0;
        for (int i = record.Reversals.Count - 1; i >= 0; i--)
        {
            ct.ThrowIfCancellationRequested();
            var (kind, token) = record.Reversals[i];
            try
            {
                MarkSelfSuppression(kind, DateTime.UtcNow);
                var (ok, _) = await adapter.UndoStepAsync(kind, token, ct).ConfigureAwait(false);
                if (ok) reverted++;
                else failed++;
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                failed++;
            }
        }

        string summary = $"Reverted {reverted}/{record.Reversals.Count} step(s) for rule '{record.RuleId}'.";
        return new AutomationUndoResult(true, record.RuleId, reverted, failed, summary);
    }

    public void ClearHistory()
    {
        lock (_gate)
        {
            _history.Clear();
            SaveHistoryLocked();
        }
        HistoryChanged?.Invoke();
    }

    /// <summary>
    /// Returns the set of trigger kinds actively required by enabled rules (used by App to attach
    /// event providers lazily with ZERO duplicate subscriptions or unused polling).
    /// </summary>
    public IReadOnlySet<AutomationTriggerKind> GetActiveTriggerKinds()
    {
        lock (_gate)
        {
            if (!_config.Enabled)
                return new HashSet<AutomationTriggerKind>();
            return _config.Rules
                .Where(r => r.Enabled)
                .Select(r => r.Trigger.Kind)
                .ToHashSet();
        }
    }

    private async Task<AutomationRunResult> ExecuteRuleInternalAsync(
        AutomationRule rule,
        AutomationEventContext ctx,
        bool dryRun,
        int explicitRuleVersion,
        bool ignoreModuleEnabled,
        bool ignoreTriggerCheck,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var preview = PreviewRule(rule.Id, ctx, nowUtc, ignoreTriggerCheck);

        if (dryRun)
        {
            var dryOutcome = new AutomationRunResult(
                rule.Id, rule.RuleVersion, true, preview.Verdict,
                0, preview.WouldExecute ? 0 : 1, CanUndoLastRun, [], preview.Summary);
            RecordHistory(rule, ctx.TriggerKind, isDryRun: true, preview.Verdict, 0, preview.WouldExecute ? 0 : 1, false, preview.Summary, nowUtc);
            return dryOutcome;
        }

        IAutomationActionAdapter? adapter;
        lock (_gate)
        {
            if (_disposed || (!ignoreModuleEnabled && !_config.Enabled))
            {
                return new AutomationRunResult(rule.Id, rule.RuleVersion, false, AutomationRunStatus.SkippedDisabled,
                    0, 0, CanUndoLastRun, [], "Automation Studio is disabled.");
            }

            if (_activeRecursionDepth >= _config.MaxRecursionDepth)
            {
                return new AutomationRunResult(rule.Id, rule.RuleVersion, false, AutomationRunStatus.BlockedRecursionDepth,
                    0, 1, CanUndoLastRun, [], $"Blocked by recursion limit ({_config.MaxRecursionDepth}).");
            }

            if (!preview.WouldExecute)
            {
                UpdateRuleLastStatusLocked(rule.Id, preview.Verdict.ToString(), nowUtc,
                    preview.Verdict is AutomationRunStatus.BlockedDesktopAuthorization or AutomationRunStatus.BlockedValidation ? preview.Summary : null);
                RecordHistoryLocked(rule, ctx.TriggerKind, false, preview.Verdict, 0, 1, false, preview.Summary, nowUtc);
                return new AutomationRunResult(rule.Id, rule.RuleVersion, false, preview.Verdict,
                    0, 1, _undoStack.Count > 0, [], preview.Summary);
            }

            // Debounce check (event bursts within rule.DebounceMs)
            if (rule.DebounceMs > 0 && ctx.TriggerKind != AutomationTriggerKind.Manual)
            {
                if (_lastRuleEventUtc.TryGetValue(rule.Id, out var prevEvt) &&
                    (nowUtc - prevEvt).TotalMilliseconds < rule.DebounceMs)
                {
                    return new AutomationRunResult(rule.Id, rule.RuleVersion, false, AutomationRunStatus.SkippedDebounce,
                        0, 0, _undoStack.Count > 0, [], "Debounced.");
                }
                _lastRuleEventUtc[rule.Id] = nowUtc;
            }

            // Global action rate budget check
            while (_recentGlobalActionUtc.Count > 0 && (nowUtc - _recentGlobalActionUtc.Peek()) > TimeSpan.FromMinutes(1))
                _recentGlobalActionUtc.Dequeue();
            if (_recentGlobalActionUtc.Count + rule.Steps.Count > _config.MaxActionsPerMinute)
            {
                string msg = $"Global action rate limit ({_config.MaxActionsPerMinute}/min) reached.";
                UpdateRuleLastStatusLocked(rule.Id, nameof(AutomationRunStatus.BlockedRateLimit), nowUtc, msg);
                RecordHistoryLocked(rule, ctx.TriggerKind, false, AutomationRunStatus.BlockedRateLimit, 0, rule.Steps.Count, false, msg, nowUtc);
                return new AutomationRunResult(rule.Id, rule.RuleVersion, false, AutomationRunStatus.BlockedRateLimit,
                    0, rule.Steps.Count, _undoStack.Count > 0, [], msg);
            }

            // Re-verify rule version & desktop authorization right before execution
            var liveRule = _config.Rules.FirstOrDefault(r => r.Id.Equals(rule.Id, StringComparison.OrdinalIgnoreCase));
            if (liveRule is null || liveRule.RuleVersion != explicitRuleVersion)
            {
                return new AutomationRunResult(rule.Id, rule.RuleVersion, false, AutomationRunStatus.BlockedValidation,
                    0, 1, _undoStack.Count > 0, [], "Rule changed before execution.");
            }
            if (liveRule.HasDesktopAffectingSteps && !liveRule.IsDesktopAuthorizationValid)
            {
                return new AutomationRunResult(rule.Id, rule.RuleVersion, false, AutomationRunStatus.BlockedDesktopAuthorization,
                    0, 1, _undoStack.Count > 0, [], "Desktop impact authorization missing or stale.");
            }

            adapter = _actionAdapter;
            _activeRecursionDepth++;
            _lastRuleRunUtc[rule.Id] = nowUtc;
        }

        var outcomes = new List<AutomationStepExecutionOutcome>(rule.Steps.Count);
        var reversals = new List<(AutomationActionKind Kind, string Token)>();
        int executed = 0, failed = 0;
        AutomationRunStatus finalStatus = AutomationRunStatus.Succeeded;
        string? errorMsg = null;

        try
        {
            if (adapter is null)
            {
                failed = rule.Steps.Count;
                finalStatus = AutomationRunStatus.Failed;
                errorMsg = "No action adapter attached.";
            }
            else
            {
                foreach (var step in rule.Steps)
                {
                    if (ct.IsCancellationRequested)
                    {
                        finalStatus = AutomationRunStatus.Cancelled;
                        errorMsg = "Execution cancelled.";
                        break;
                    }

                    MarkSelfSuppression(step.Kind, nowUtc);
                    try
                    {
                        var stepRes = await adapter.ExecuteStepAsync(step, ct).ConfigureAwait(false);
                        outcomes.Add(stepRes);
                        if (stepRes.Succeeded)
                        {
                            executed++;
                            lock (_gate) _recentGlobalActionUtc.Enqueue(nowUtc);
                            if (stepRes.Reversible && !string.IsNullOrWhiteSpace(stepRes.ReversalToken))
                                reversals.Add((step.Kind, stepRes.ReversalToken));
                        }
                        else
                        {
                            failed++;
                            errorMsg = stepRes.Message;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        finalStatus = AutomationRunStatus.Cancelled;
                        errorMsg = "Execution cancelled.";
                        break;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        FaultCount++;
                        LastError = ex.Message;
                        errorMsg = ex.Message;
                        outcomes.Add(new AutomationStepExecutionOutcome(step.Id, step.Kind, step.Parameter, false, false, null, ex.Message));
                    }
                }

                if (finalStatus != AutomationRunStatus.Cancelled)
                {
                    finalStatus = failed == 0
                        ? AutomationRunStatus.Succeeded
                        : (executed > 0 ? AutomationRunStatus.PartialFailure : AutomationRunStatus.Failed);
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                _activeRecursionDepth = Math.Max(0, _activeRecursionDepth - 1);
                if (reversals.Count > 0)
                {
                    _undoStack.Push(new ReversibleRunRecord(rule.Id, rule.RuleVersion, nowUtc, reversals));
                    TrimUndoStackLocked();
                }
            }
        }

        string summary = finalStatus switch
        {
            AutomationRunStatus.Succeeded => $"Executed {executed} step(s).",
            AutomationRunStatus.Cancelled => $"Cancelled after {executed} step(s).",
            AutomationRunStatus.PartialFailure => $"Partial: {executed} succeeded, {failed} failed ({errorMsg}).",
            _ => $"Failed: {errorMsg ?? "Unknown error"}"
        };

        lock (_gate)
        {
            UpdateRuleLastStatusLocked(rule.Id, finalStatus.ToString(), nowUtc, failed > 0 ? errorMsg : null);
            RecordHistoryLocked(rule, ctx.TriggerKind, false, finalStatus, executed, failed, reversals.Count > 0, summary, nowUtc);
        }

        var result = new AutomationRunResult(
            rule.Id, rule.RuleVersion, false, finalStatus, executed, failed, CanUndoLastRun, outcomes, summary);

        ConfigChanged?.Invoke();
        HistoryChanged?.Invoke();
        RuleExecuted?.Invoke(result);
        return result;
    }

    private void MarkSelfSuppression(AutomationActionKind actionKind, DateTime nowUtc)
    {
        var until = nowUtc + SelfSuppressionWindow;
        lock (_gate)
        {
            switch (actionKind)
            {
                case AutomationActionKind.ActivateProfile:
                    _selfSuppressedUntilUtc[AutomationTriggerKind.ProfileChanged] = until;
                    break;
                case AutomationActionKind.StartFocusSession:
                case AutomationActionKind.StopFocusSession:
                    _selfSuppressedUntilUtc[AutomationTriggerKind.PomodoroPhaseChanged] = until;
                    break;
                case AutomationActionKind.MediaControl:
                    _selfSuppressedUntilUtc[AutomationTriggerKind.MediaPlaybackChanged] = until;
                    break;
            }
        }
    }

    private static bool DoesTriggerMatch(AutomationTriggerSpec trigger, AutomationEventContext ctx)
    {
        if (trigger.Kind != ctx.TriggerKind) return false;
        string p = (trigger.Parameter ?? string.Empty).Trim();

        return trigger.Kind switch
        {
            AutomationTriggerKind.Manual => true,
            AutomationTriggerKind.TimeSchedule =>
                TimeOnly.TryParseExact(p, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var scheduled) &&
                ctx.LocalNow.Hour == scheduled.Hour && ctx.LocalNow.Minute == scheduled.Minute,
            AutomationTriggerKind.CalendarEventDue =>
                string.IsNullOrEmpty(p) || string.Equals(ctx.CalendarCategory, p, StringComparison.OrdinalIgnoreCase),
            AutomationTriggerKind.ProfileChanged =>
                string.IsNullOrEmpty(p) || string.Equals(ctx.ActiveProfileId, p, StringComparison.OrdinalIgnoreCase),
            AutomationTriggerKind.MediaPlaybackChanged =>
                string.IsNullOrEmpty(p) || p.Equals("any", StringComparison.OrdinalIgnoreCase) ||
                (p.Equals("playing", StringComparison.OrdinalIgnoreCase) && ctx.IsMediaPlaying) ||
                (p.Equals("paused", StringComparison.OrdinalIgnoreCase) && !ctx.IsMediaPlaying),
            AutomationTriggerKind.PomodoroPhaseChanged =>
                string.IsNullOrEmpty(p) || string.Equals(ctx.PomodoroPhase, p, StringComparison.OrdinalIgnoreCase),
            AutomationTriggerKind.ForegroundAppChanged =>
                !string.IsNullOrEmpty(p) &&
                string.Equals(NormalizeProc(ctx.ForegroundProcessName), NormalizeProc(p), StringComparison.OrdinalIgnoreCase),
            AutomationTriggerKind.MonitorTopologyChanged =>
                string.IsNullOrEmpty(p) || (int.TryParse(p, out int n) && ctx.MonitorCount == n),
            AutomationTriggerKind.DownloadDetected =>
                string.IsNullOrEmpty(p) || string.Equals(ctx.DownloadExtension, p, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static bool MatchesTimeAndDays(AutomationRule rule, DateTime localNow)
    {
        if (rule.ActiveDays is { Count: > 0 } && !rule.ActiveDays.Contains(localNow.DayOfWeek))
            return false;

        if (!string.IsNullOrWhiteSpace(rule.ActiveTimeWindow) &&
            AutomationRuleValidator.TryParseTimeWindow(rule.ActiveTimeWindow, out var start, out var end))
        {
            return AutomationRuleValidator.IsTimeInWindow(TimeOnly.FromDateTime(localNow), start, end);
        }
        return true;
    }

    private static List<string> EvaluateConditions(IReadOnlyList<AutomationConditionSpec> conditions, AutomationEventContext ctx)
    {
        var failed = new List<string>();
        foreach (var cond in conditions)
        {
            string v = (cond.Value ?? string.Empty).Trim();
            bool ok = cond.Kind switch
            {
                AutomationConditionKind.TimeWindow =>
                    AutomationRuleValidator.TryParseTimeWindow(v, out var s, out var e) &&
                    AutomationRuleValidator.IsTimeInWindow(TimeOnly.FromDateTime(ctx.LocalNow), s, e),
                AutomationConditionKind.DayOfWeek => MatchesDayCondition(v, ctx.LocalNow.DayOfWeek),
                AutomationConditionKind.ActiveProfileIs =>
                    string.Equals(ctx.ActiveProfileId, v, StringComparison.OrdinalIgnoreCase),
                AutomationConditionKind.ActiveProfileIsNot =>
                    !string.Equals(ctx.ActiveProfileId, v, StringComparison.OrdinalIgnoreCase),
                AutomationConditionKind.MediaPlayingIs =>
                    bool.TryParse(v, out bool mp) && ctx.IsMediaPlaying == mp,
                AutomationConditionKind.PomodoroPhaseIs =>
                    string.Equals(ctx.PomodoroPhase, v, StringComparison.OrdinalIgnoreCase),
                AutomationConditionKind.GamingModeIs =>
                    bool.TryParse(v, out bool gm) && ctx.IsGamingModeActive == gm,
                AutomationConditionKind.MonitorCountAtLeast =>
                    int.TryParse(v, out int minM) && ctx.MonitorCount >= minM,
                AutomationConditionKind.ForegroundProcessEquals =>
                    string.Equals(NormalizeProc(ctx.ForegroundProcessName), NormalizeProc(v), StringComparison.OrdinalIgnoreCase),
                AutomationConditionKind.DownloadExtensionEquals =>
                    string.Equals(ctx.DownloadExtension, v, StringComparison.OrdinalIgnoreCase),
                _ => false
            };

            if (!ok) failed.Add($"{cond.Kind}({v})");
        }
        return failed;
    }

    private static bool MatchesDayCondition(string raw, DayOfWeek today)
    {
        if (string.IsNullOrWhiteSpace(raw)) return true;
        if (raw.Equals("Weekday", StringComparison.OrdinalIgnoreCase))
            return today is >= DayOfWeek.Monday and <= DayOfWeek.Friday;
        if (raw.Equals("Weekend", StringComparison.OrdinalIgnoreCase))
            return today is DayOfWeek.Saturday or DayOfWeek.Sunday;

        foreach (string tok in raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<DayOfWeek>(tok, ignoreCase: true, out var d) && d == today)
                return true;
            if (tok.Length >= 3 && today.ToString().StartsWith(tok[..3], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string NormalizeProc(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        return s;
    }

    private static bool DidRuleDefinitionChange(AutomationRule a, AutomationRule b)
    {
        if (a.Trigger.Kind != b.Trigger.Kind ||
            !string.Equals(a.Trigger.Parameter, b.Trigger.Parameter, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(a.ActiveTimeWindow, b.ActiveTimeWindow, StringComparison.OrdinalIgnoreCase) ||
            a.Conditions.Count != b.Conditions.Count ||
            a.Steps.Count != b.Steps.Count)
            return true;

        for (int i = 0; i < a.Conditions.Count; i++)
        {
            if (a.Conditions[i].Kind != b.Conditions[i].Kind ||
                !string.Equals(a.Conditions[i].Value, b.Conditions[i].Value, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        for (int i = 0; i < a.Steps.Count; i++)
        {
            if (a.Steps[i].Kind != b.Steps[i].Kind ||
                !string.Equals(a.Steps[i].Parameter, b.Steps[i].Parameter, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private void RecordHistory(
        AutomationRule rule, AutomationTriggerKind triggerKind, bool isDryRun,
        AutomationRunStatus status, int executed, int blockedOrFailed, bool reversible,
        string summary, DateTime nowUtc)
    {
        lock (_gate)
        {
            RecordHistoryLocked(rule, triggerKind, isDryRun, status, executed, blockedOrFailed, reversible, summary, nowUtc);
        }
        HistoryChanged?.Invoke();
    }

    private void RecordHistoryLocked(
        AutomationRule rule, AutomationTriggerKind triggerKind, bool isDryRun,
        AutomationRunStatus status, int executed, int blockedOrFailed, bool reversible,
        string summary, DateTime nowUtc)
    {
        // Strictly non-sensitive metadata ONLY (never logs window titles, file contents, or paths)
        _history.Insert(0, new AutomationHistoryEntry
        {
            RuleId = rule.Id,
            RuleName = rule.Name,
            RuleVersion = rule.RuleVersion,
            TriggerKind = triggerKind,
            IsDryRun = isDryRun,
            TimestampUtc = nowUtc,
            Status = status,
            ActionKinds = rule.Steps.Select(s => s.Kind.ToString()).ToList(),
            ExecutedStepCount = executed,
            BlockedOrFailedStepCount = blockedOrFailed,
            IsReversible = reversible,
            Summary = summary
        });
        while (_history.Count > MaxHistoryEntries)
            _history.RemoveAt(_history.Count - 1);
        SaveHistoryLocked();
    }

    private void UpdateRuleLastStatusLocked(string ruleId, string status, DateTime nowUtc, string? error)
    {
        var r = _config.Rules.FirstOrDefault(x => x.Id.Equals(ruleId, StringComparison.OrdinalIgnoreCase));
        if (r is null) return;
        r.LastRunStatus = status;
        r.LastRunUtc = nowUtc;
        r.LastError = error;
        SaveConfigLocked();
    }

    private void NormalizeRuleOrderLocked()
    {
        for (int i = 0; i < _config.Rules.Count; i++)
            _config.Rules[i].Order = i;
    }

    private void TrimUndoStackLocked()
    {
        if (_undoStack.Count <= MaxUndoStack) return;
        var kept = _undoStack.Take(MaxUndoStack).Reverse().ToList();
        _undoStack.Clear();
        foreach (var item in kept) _undoStack.Push(item);
    }

    private void Load()
    {
        lock (_gate)
        {
            var cfg = AtomicJsonStore.LoadWithRecovery<AutomationStudioConfig>(_configPath, JsonOpts);
            if (cfg.Value is not null)
            {
                _config = cfg.Value;
                _config.Rules ??= [];
                _config.MaxActionsPerMinute = Math.Clamp(_config.MaxActionsPerMinute <= 0 ? 20 : _config.MaxActionsPerMinute, 1, 60);
                _config.MaxRecursionDepth = Math.Clamp(_config.MaxRecursionDepth <= 0 ? 2 : _config.MaxRecursionDepth, 1, 4);
                foreach (var r in _config.Rules)
                {
                    r.Conditions ??= [];
                    r.Steps ??= [];
                    r.ActiveDays ??= [];
                    r.Trigger ??= new AutomationTriggerSpec();
                    r.RuleVersion = Math.Max(1, r.RuleVersion);
                    if (r.AuthorizedRuleVersion != r.RuleVersion)
                        r.DesktopImpactAuthorized = false;
                }
            }
            else
            {
                SeedDefaultTemplateRulesLocked();
            }

            var hist = AtomicJsonStore.LoadWithRecovery<List<AutomationHistoryEntry>>(_historyPath, JsonOpts);
            if (hist.Value is not null)
                _history.AddRange(hist.Value.Take(MaxHistoryEntries));
        }
    }

    private void SeedDefaultTemplateRulesLocked()
    {
        // All starter templates start DISABLED and strictly OFF by default until user reviews & enables
        _config.Rules =
        [
            new AutomationRule
            {
                Id = "tpl-night-calm",
                Name = "Night Calm Mode",
                Description = "At 22:00 switch to Night profile and quiet notifications",
                Enabled = false,
                Order = 0,
                RuleVersion = 1,
                Trigger = new AutomationTriggerSpec { Kind = AutomationTriggerKind.TimeSchedule, Parameter = "22:00" },
                Conditions = [new AutomationConditionSpec { Kind = AutomationConditionKind.GamingModeIs, Value = "false" }],
                Steps =
                [
                    new AutomationActionStep { Kind = AutomationActionKind.ActivateProfile, Parameter = "night" },
                    new AutomationActionStep { Kind = AutomationActionKind.SetQuietNotifications, Parameter = "on" }
                ],
                CooldownSeconds = 300,
                DebounceMs = 500
            },
            new AutomationRule
            {
                Id = "tpl-focus-pomodoro",
                Name = "Focus Pomodoro Quiet",
                Description = "When Pomodoro work starts, enable quiet notifications and send reminder",
                Enabled = false,
                Order = 1,
                RuleVersion = 1,
                Trigger = new AutomationTriggerSpec { Kind = AutomationTriggerKind.PomodoroPhaseChanged, Parameter = "Work" },
                Conditions = [],
                Steps =
                [
                    new AutomationActionStep { Kind = AutomationActionKind.SetQuietNotifications, Parameter = "on" },
                    new AutomationActionStep { Kind = AutomationActionKind.SendNotification, Parameter = "Focus session active" }
                ],
                CooldownSeconds = 60,
                DebounceMs = 500
            }
        ];
    }

    private void SaveConfigLocked()
    {
        try { AtomicJsonStore.SaveAtomic(_configPath, _config, JsonOpts); }
        catch (Exception ex) { FaultCount++; LastError = ex.Message; }
    }

    private void SaveHistoryLocked()
    {
        try { AtomicJsonStore.SaveAtomic(_historyPath, _history, JsonOpts); }
        catch (Exception ex) { FaultCount++; LastError = ex.Message; }
    }

    public void Start() => SetEnabled(true);
    public void Stop() => SetEnabled(false);
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = _config.Enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _state = ServiceLifecycleState.Disposed;
        }
    }
}
