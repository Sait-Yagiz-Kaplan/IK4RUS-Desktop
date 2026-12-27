using System.Globalization;
using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Profiles;

/// <summary>
/// All 8 Section 10 Smart Profile automatic triggers.
/// </summary>
public enum ProfileTriggerKind
{
    AppOpened,
    AppClosed,
    FullscreenStarted,
    FullscreenEnded,
    ScheduleTime,
    MediaPlaying,
    MonitorTopologyChanged,
    Hotkey,
    PomodoroActive
}

public sealed class ProfileTriggerRule
{
    public string Id { get; set; } = "trg-" + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public ProfileTriggerKind Kind { get; set; } = ProfileTriggerKind.AppOpened;
    public string TargetProfileId { get; set; } = "gaming";
    public string MatchValue { get; set; } = string.Empty; // process name, "HH:mm-HH:mm", monitor count, or hotkey label
    public List<DayOfWeek>? DaysOfWeek { get; set; } // Optional day-of-week filter (null/empty = every day)
    public int Priority { get; set; } = 50;
    public bool Enabled { get; set; } = true;
}

public sealed record ProfileAutomationContext(
    IReadOnlyCollection<string> RunningProcessNames,
    bool IsFullscreenActive,
    TimeOnly LocalTime,
    bool IsMediaPlaying,
    int MonitorCount,
    bool MonitorTopologyJustChanged = false,
    string? PressedHotkeyLabel = null,
    IReadOnlyCollection<string>? PreviouslyRunningProcessNames = null,
    DayOfWeek? LocalDayOfWeek = null,
    bool IsFocusActive = false);

public sealed record ProfileTriggerEvaluationResult(
    bool ChangedProfile,
    string ActiveProfileId,
    string? MatchedRuleId,
    string Reason);

/// <summary>
/// Smart Profile trigger automation engine with:
/// - Priority resolution across all 8 trigger types
/// - Manual user override supremacy
/// - Anti-flap oscillation/loop prevention (tracks switch history in sliding window)
/// - Safe prior-state restoration when automatic triggers clear (Section 10).
/// </summary>
public sealed class SmartProfileAutomationEngine
{
    private const int MaxPackageBytes = 64 * 1024;
    private static readonly string[] ForbiddenTokens = ["<script", "xaml", "x:Class", "ObjectDataProvider", "Process.Start", "powershell", "cmd.exe"];

    private readonly object _gate = new();
    private readonly ProfileService _profiles;
    private readonly string _triggersPath;
    private readonly List<ProfileTriggerRule> _rules = [];
    private readonly Queue<DateTime> _recentAutoSwitches = new();

    private string? _activeTriggerRuleId;
    private DateTime _oscillationCooldownUntilUtc = DateTime.MinValue;

    public int MaxAutoSwitchesPerMinute { get; set; } = 4;
    public TimeSpan OscillationCooldown { get; set; } = TimeSpan.FromSeconds(15);

    public event Action? RulesChanged;

    public SmartProfileAutomationEngine(ProfileService profiles, string dataDirectory)
    {
        _profiles = profiles;
        _triggersPath = Path.Combine(dataDirectory, "profile_triggers.json");
        LoadOrSeedRules();
    }

    public IReadOnlyList<ProfileTriggerRule> GetRules()
    {
        lock (_gate) return _rules.OrderByDescending(r => r.Priority).ToList();
    }

    public ProfileTriggerRule AddOrUpdateRule(ProfileTriggerRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Id)) rule.Id = "trg-" + Guid.NewGuid().ToString("N")[..8];
        rule.Priority = Math.Clamp(rule.Priority, 1, 100);
        lock (_gate)
        {
            int idx = _rules.FindIndex(r => r.Id.Equals(rule.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _rules[idx] = rule;
            else _rules.Add(rule);
            AtomicJsonStore.SaveAtomic(_triggersPath, _rules);
        }
        RulesChanged?.Invoke();
        return rule;
    }

    public bool DeleteRule(string id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _rules.RemoveAll(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) AtomicJsonStore.SaveAtomic(_triggersPath, _rules);
        }
        if (removed) RulesChanged?.Invoke();
        return removed;
    }

    /// <summary>
    /// Evaluates enabled auto-triggers against current environment context.
    /// Honors manual user override supremacy, priority order, anti-flap loop prevention,
    /// and safe prior-profile restoration when triggers stop matching.
    /// </summary>
    public ProfileTriggerEvaluationResult Evaluate(ProfileAutomationContext ctx, DateTime? utcNow = null)
    {
        DateTime now = utcNow ?? DateTime.UtcNow;

        // Manual user selection ALWAYS takes supremacy over automatic triggers (except explicit Hotkey trigger)
        if (_profiles.IsManualOverride)
        {
            var hotkeyRule = FindMatchingRule(ctx, hotkeyOnly: true);
            if (hotkeyRule is not null && _profiles.ActivateManual(hotkeyRule.TargetProfileId))
                return new(true, _profiles.ActiveProfile.Id, hotkeyRule.Id, "Hotkey manual switch");
            return new(false, _profiles.ActiveProfile.Id, null, "Manual override active");
        }

        lock (_gate)
        {
            if (now < _oscillationCooldownUntilUtc)
                return new(false, _profiles.ActiveProfile.Id, _activeTriggerRuleId, "Anti-flap cooldown active");
        }

        var matched = FindMatchingRule(ctx, hotkeyOnly: false);
        if (matched is not null)
        {
            if (string.Equals(_profiles.ActiveProfile.Id, matched.TargetProfileId, StringComparison.OrdinalIgnoreCase))
            {
                _activeTriggerRuleId = matched.Id;
                return new(false, _profiles.ActiveProfile.Id, matched.Id, "Already active");
            }

            bool switched = matched.Kind == ProfileTriggerKind.Hotkey
                ? _profiles.ActivateManual(matched.TargetProfileId)
                : _profiles.TryActivateAutomatic(matched.TargetProfileId, now, allowLowerPriorityTransition: true);

            if (switched)
            {
                _activeTriggerRuleId = matched.Id;
                RecordSwitchForAntiFlap(now);
                return new(true, _profiles.ActiveProfile.Id, matched.Id, $"Triggered by {matched.Kind}");
            }
            return new(false, _profiles.ActiveProfile.Id, _activeTriggerRuleId, "Debounced or lower priority");
        }

        // No automatic trigger currently matches -> safely restore prior profile if an automatic trigger was active
        if (_activeTriggerRuleId is not null)
        {
            _activeTriggerRuleId = null;
            bool restored = _profiles.RestoreAfterAutomaticTrigger();
            if (restored)
            {
                RecordSwitchForAntiFlap(now);
                return new(true, _profiles.ActiveProfile.Id, null, "Restored prior profile");
            }
        }

        return new(false, _profiles.ActiveProfile.Id, null, "No matching trigger");
    }

    public static string ExportIkProfilePackage(SmartProfileDefinition profile, IEnumerable<ProfileTriggerRule>? rules = null)
    {
        var payload = new IkProfilePackage
        {
            SchemaVersion = 1,
            Profile = profile,
            Triggers = rules?.Where(r => r.TargetProfileId.Equals(profile.Id, StringComparison.OrdinalIgnoreCase)).ToList() ?? []
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    public (bool Success, SmartProfileDefinition? Profile, string Message) ImportIkProfilePackage(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (false, null, "Boş profil paketi.");
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxPackageBytes)
            return (false, null, "Profil paketi 64 KB sınırını aşıyor.");
        foreach (string bad in ForbiddenTokens)
        {
            if (json.Contains(bad, StringComparison.OrdinalIgnoreCase))
                return (false, null, $"Güvenlik reddi: yasaklı içerik ({bad}).");
        }

        try
        {
            var pkg = JsonSerializer.Deserialize<IkProfilePackage>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (pkg?.Profile is null || string.IsNullOrWhiteSpace(pkg.Profile.Id))
                return (false, null, "Geçersiz .ikprofile paketi.");

            pkg.Profile.IsBuiltIn = false;
            _profiles.SaveProfile(pkg.Profile);
            foreach (var trg in pkg.Triggers ?? [])
            {
                trg.TargetProfileId = pkg.Profile.Id;
                AddOrUpdateRule(trg);
            }
            return (true, pkg.Profile, "OK");
        }
        catch (Exception ex)
        {
            return (false, null, $"JSON hatası: {ex.Message}");
        }
    }

    private ProfileTriggerRule? FindMatchingRule(ProfileAutomationContext ctx, bool hotkeyOnly)
    {
        List<ProfileTriggerRule> snapshot;
        lock (_gate) snapshot = _rules.Where(r => r.Enabled).OrderByDescending(r => r.Priority).ToList();

        foreach (var rule in snapshot)
        {
            if (hotkeyOnly && rule.Kind != ProfileTriggerKind.Hotkey) continue;
            if (DoesRuleMatch(rule, ctx)) return rule;
        }
        return null;
    }

    private static bool DoesRuleMatch(ProfileTriggerRule rule, ProfileAutomationContext ctx)
    {
        if (rule.DaysOfWeek is { Count: > 0 })
        {
            DayOfWeek today = ctx.LocalDayOfWeek ?? DateTime.Now.DayOfWeek;
            if (!rule.DaysOfWeek.Contains(today)) return false;
        }

        return rule.Kind switch
        {
            ProfileTriggerKind.AppOpened => !string.IsNullOrWhiteSpace(rule.MatchValue) &&
                ctx.RunningProcessNames.Any(p => p.Equals(rule.MatchValue.Trim(), StringComparison.OrdinalIgnoreCase)),
            ProfileTriggerKind.AppClosed => !string.IsNullOrWhiteSpace(rule.MatchValue) &&
                (ctx.PreviouslyRunningProcessNames?.Any(p => p.Equals(rule.MatchValue.Trim(), StringComparison.OrdinalIgnoreCase)) ?? false) &&
                !ctx.RunningProcessNames.Any(p => p.Equals(rule.MatchValue.Trim(), StringComparison.OrdinalIgnoreCase)),
            ProfileTriggerKind.FullscreenStarted => ctx.IsFullscreenActive,
            ProfileTriggerKind.FullscreenEnded => !ctx.IsFullscreenActive && !string.IsNullOrEmpty(rule.MatchValue) &&
                rule.MatchValue.Equals("restore", StringComparison.OrdinalIgnoreCase),
            ProfileTriggerKind.ScheduleTime => MatchesTimeRange(rule.MatchValue, ctx.LocalTime),
            ProfileTriggerKind.MediaPlaying => ctx.IsMediaPlaying,
            ProfileTriggerKind.PomodoroActive => ctx.IsFocusActive,
            ProfileTriggerKind.MonitorTopologyChanged => ctx.MonitorTopologyJustChanged ||
                (int.TryParse(rule.MatchValue, out int expectedMon) && expectedMon > 0 && ctx.MonitorCount == expectedMon),
            ProfileTriggerKind.Hotkey => !string.IsNullOrWhiteSpace(ctx.PressedHotkeyLabel) &&
                ctx.PressedHotkeyLabel.Equals(rule.MatchValue, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static bool MatchesTimeRange(string range, TimeOnly now)
    {
        var parts = (range ?? string.Empty).Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        if (!TimeOnly.TryParseExact(parts[0].Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)) return false;
        if (!TimeOnly.TryParseExact(parts[1].Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)) return false;

        return start <= end
            ? now >= start && now <= end
            : now >= start || now <= end; // Overnight wrap (e.g., 22:00-07:00)
    }

    private void RecordSwitchForAntiFlap(DateTime now)
    {
        lock (_gate)
        {
            _recentAutoSwitches.Enqueue(now);
            while (_recentAutoSwitches.Count > 0 && (now - _recentAutoSwitches.Peek()) > TimeSpan.FromMinutes(1))
                _recentAutoSwitches.Dequeue();

            if (_recentAutoSwitches.Count >= MaxAutoSwitchesPerMinute)
            {
                _oscillationCooldownUntilUtc = now + OscillationCooldown;
            }
        }
    }

    private void LoadOrSeedRules()
    {
        var loaded = AtomicJsonStore.LoadWithRecovery<List<ProfileTriggerRule>>(_triggersPath);
        if (loaded.Value is { Count: > 0 })
        {
            _rules.AddRange(loaded.Value);
            return;
        }

        _rules.AddRange(
        [
            new() { Id = "builtin-trg-fullscreen-gaming", Name = "Tam ekran -> Gaming", Kind = ProfileTriggerKind.FullscreenStarted, TargetProfileId = "gaming", Priority = 90, Enabled = false },
            new() { Id = "builtin-trg-night-schedule", Name = "Gece 23:00-06:30 -> Night", Kind = ProfileTriggerKind.ScheduleTime, TargetProfileId = "night", MatchValue = "23:00-06:30", Priority = 30, Enabled = false },
            new() { Id = "builtin-trg-ide-dev", Name = "VS Code -> Developer", Kind = ProfileTriggerKind.AppOpened, TargetProfileId = "developer", MatchValue = "Code", Priority = 55, Enabled = false }
        ]);
    }

    private sealed class IkProfilePackage
    {
        public int SchemaVersion { get; set; } = 1;
        public SmartProfileDefinition Profile { get; set; } = new();
        public List<ProfileTriggerRule> Triggers { get; set; } = [];
    }
}
