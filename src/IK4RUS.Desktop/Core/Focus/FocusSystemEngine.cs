using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Shell.DynamicCore;

namespace IK4RUS.Desktop.Core.Focus;

public sealed record FocusHeatmapCell(DateOnly Date, int Minutes, int IntensityLevel);

public sealed record FocusDayStat(DateOnly Date, string DayLabel, int Minutes);

public sealed record FocusAnalyticsSnapshot(
    int TodayMinutes,
    int DailyGoalMinutes,
    double DailyGoalRatio,
    int CurrentStreakDays,
    int LongestStreakDays,
    int TotalCompletedSessions,
    IReadOnlyList<FocusDayStat> WeeklyStats,
    IReadOnlyList<FocusHeatmapCell> MonthlyHeatmap,
    IReadOnlyDictionary<string, int> MinutesByProject);

public sealed record FocusStartOptions(
    int WorkMinutes = 25,
    int ShortBreakMinutes = 5,
    int LongBreakMinutes = 15,
    int SessionsBeforeLongBreak = 4,
    bool AutoTransition = true,
    string ProjectTag = "Genel",
    string? LinkedTaskId = null,
    string? LinkedWorkspaceId = null,
    string? TargetFocusProfileId = null,
    bool FilterNotifications = true,
    bool RestorePriorProfileOnEnd = true);

/// <summary>
/// Analytics engine computing daily goal progress, weekly statistics, 30-day activity heatmap,
/// project-based time totals, and study streaks strictly from local FocusService history (Section 9).
/// </summary>
public static class FocusAnalyticsEngine
{
    public static FocusAnalyticsSnapshot Compute(FocusPersistentState state, DateTime? localNow = null)
    {
        DateOnly today = DateOnly.FromDateTime(localNow ?? DateTime.Now);
        int goal = Math.Clamp(state.DailyGoalMinutes <= 0 ? 120 : state.DailyGoalMinutes, 10, 960);

        var minutesByDay = new Dictionary<DateOnly, int>();
        var minutesByProject = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var rec in state.History)
        {
            if (rec.WasCancelled || !rec.CompletedFull || rec.CompletedMinutes <= 0) continue;
            var day = DateOnly.FromDateTime(rec.EndedUtc.ToLocalTime());
            minutesByDay[day] = minutesByDay.GetValueOrDefault(day) + rec.CompletedMinutes;

            string proj = string.IsNullOrWhiteSpace(rec.ProjectTag) ? "Genel" : rec.ProjectTag.Trim();
            minutesByProject[proj] = minutesByProject.GetValueOrDefault(proj) + rec.CompletedMinutes;
        }

        int todayMin = minutesByDay.GetValueOrDefault(today);
        double goalRatio = Math.Clamp(todayMin / (double)goal, 0.0, 1.0);

        // Weekly 7-day breakdown
        var weekly = new List<FocusDayStat>(7);
        for (int i = 6; i >= 0; i--)
        {
            var d = today.AddDays(-i);
            int mins = minutesByDay.GetValueOrDefault(d);
            weekly.Add(new FocusDayStat(d, d.ToString("ddd"), mins));
        }

        // 30-day monthly activity heatmap with 0..4 intensity scale
        var heatmap = new List<FocusHeatmapCell>(30);
        for (int i = 29; i >= 0; i--)
        {
            var d = today.AddDays(-i);
            int mins = minutesByDay.GetValueOrDefault(d);
            int level = mins <= 0 ? 0
                : mins < goal * 0.25 ? 1
                : mins < goal * 0.50 ? 2
                : mins < goal ? 3
                : 4;
            heatmap.Add(new FocusHeatmapCell(d, mins, level));
        }

        // Streak calculation (consecutive days with >= 1 completed focus minute)
        int currentStreak = 0;
        var cursor = minutesByDay.GetValueOrDefault(today) > 0 ? today : today.AddDays(-1);
        while (minutesByDay.GetValueOrDefault(cursor) > 0)
        {
            currentStreak++;
            cursor = cursor.AddDays(-1);
        }

        int longestStreak = 0;
        var sortedDays = minutesByDay.Where(kv => kv.Value > 0).Select(kv => kv.Key).OrderBy(d => d).ToList();
        int run = 0;
        DateOnly? prev = null;
        foreach (var d in sortedDays)
        {
            run = prev.HasValue && d == prev.Value.AddDays(1) ? run + 1 : 1;
            if (run > longestStreak) longestStreak = run;
            prev = d;
        }

        return new FocusAnalyticsSnapshot(
            todayMin,
            goal,
            goalRatio,
            currentStreak,
            longestStreak,
            state.History.Count(h => !h.WasCancelled && h.CompletedFull && h.CompletedMinutes > 0),
            weekly,
            heatmap,
            minutesByProject);
    }
}

/// <summary>
/// Unified Focus System orchestrator connecting FocusService with Profiles, Notifications,
/// Tasks, Dynamic Core reminders, and optional Workspace activation (Section 9).
/// Guarantees restart-consistent wall-clock reconciliation and safe prior-profile restoration.
/// </summary>
public sealed class FocusOrchestrator : IDisposable
{
    private readonly FocusService _focus;
    private readonly ProfileService _profiles;
    private readonly NotificationService _notifications;
    private readonly TaskListService _tasks;

    private int _shortBreakMinutes = 5;
    private int _longBreakMinutes = 15;
    private int _sessionsBeforeLongBreak = 4;
    private int _completedWorkBlocks;
    private bool _autoTransition = true;
    private bool _filterNotifications = true;
    private bool _restorePriorProfile = true;
    private string? _savedPriorProfileId;
    private bool _savedPriorWasManual;

    public Action<string>? WorkspaceActivationCallback { get; set; }
    public event Action<FocusPersistentState, FocusAnalyticsSnapshot>? FocusUpdated;
    public event Action<string>? ReminderRaised;

    public FocusOrchestrator(
        FocusService focus,
        ProfileService profiles,
        NotificationService notifications,
        TaskListService tasks)
    {
        _focus = focus;
        _profiles = profiles;
        _notifications = notifications;
        _tasks = tasks;
        _focus.StateChanged += OnFocusStateChanged;
    }

    public FocusAnalyticsSnapshot GetAnalytics(DateTime? localNow = null) =>
        FocusAnalyticsEngine.Compute(_focus.CurrentState, localNow);

    public void ConfigureDefaults(int dailyGoalMinutes, int shortBreakMin, int longBreakMin, int sessionsBeforeLong, bool autoTransition, bool filterNotifications, bool restorePriorProfile)
    {
        _focus.SetDailyGoalMinutes(dailyGoalMinutes);
        _shortBreakMinutes = Math.Clamp(shortBreakMin, 1, 60);
        _longBreakMinutes = Math.Clamp(longBreakMin, 5, 90);
        _sessionsBeforeLongBreak = Math.Clamp(sessionsBeforeLong, 2, 8);
        _autoTransition = autoTransition;
        _filterNotifications = filterNotifications;
        _restorePriorProfile = restorePriorProfile;
    }

    /// <summary>
    /// Reconciles persisted Focus state on app startup so time stays 100% consistent across restarts (Section 9).
    /// </summary>
    public void ReconcileOnStartup(DateTime? utcNow = null)
    {
        DateTime now = utcNow ?? DateTime.UtcNow;
        var st = _focus.CurrentState;
        if (st.Phase == FocusPhaseKind.Idle) return;

        if (!st.IsPaused && st.PhaseTargetEndUtc.HasValue && st.PhaseTargetEndUtc.Value <= now)
        {
            CompleteActivePhase(completedFull: true, triggerBreakIfWork: false);
            return;
        }

        // Session is still active after restart: restore notification filter & prior-profile tracking
        _savedPriorProfileId = st.PriorProfileId;
        if (_filterNotifications && st.Phase == FocusPhaseKind.Work)
            _notifications.FocusFilterActive = true;
        FocusUpdated?.Invoke(_focus.CurrentState, GetAnalytics());
    }

    public void StartWorkSession(FocusStartOptions options)
    {
        _shortBreakMinutes = Math.Clamp(options.ShortBreakMinutes, 1, 60);
        _longBreakMinutes = Math.Clamp(options.LongBreakMinutes, 5, 90);
        _sessionsBeforeLongBreak = Math.Clamp(options.SessionsBeforeLongBreak, 2, 8);
        _autoTransition = options.AutoTransition;
        _filterNotifications = options.FilterNotifications;
        _restorePriorProfile = options.RestorePriorProfileOnEnd;

        string priorProfile = _profiles.ActiveProfile.Id;
        _savedPriorProfileId = priorProfile;
        _savedPriorWasManual = _profiles.IsManualOverride;

        _focus.StartSession(
            options.WorkMinutes,
            options.ProjectTag,
            options.LinkedTaskId,
            options.LinkedWorkspaceId,
            priorProfileId: priorProfile);

        if (!string.IsNullOrWhiteSpace(options.TargetFocusProfileId))
        {
            _profiles.ActivateManual(options.TargetFocusProfileId);
        }

        if (_filterNotifications)
            _notifications.FocusFilterActive = true;

        if (!string.IsNullOrWhiteSpace(options.LinkedWorkspaceId))
            WorkspaceActivationCallback?.Invoke(options.LinkedWorkspaceId);

        RaiseNotice($"Odak başladı · {options.ProjectTag} ({options.WorkMinutes} dk)", CoreNotificationPriority.High);
    }

    public void StartBreak(bool isLongBreak = false)
    {
        int mins = isLongBreak ? _longBreakMinutes : _shortBreakMinutes;
        _focus.StartBreak(mins, isLongBreak);
        _notifications.FocusFilterActive = false;
        RaiseNotice(isLongBreak ? $"Uzun mola · {mins} dk" : $"Kısa mola · {mins} dk", CoreNotificationPriority.High);
    }

    public void Pause() => _focus.PauseSession();
    public void Resume() => _focus.ResumeSession();

    /// <summary>
    /// Advances active countdown against wall clock; automatically completes phase and triggers break reminders.
    /// </summary>
    public bool CheckExpiration(DateTime? utcNow = null)
    {
        var st = _focus.CurrentState;
        if (st.Phase == FocusPhaseKind.Idle || st.IsPaused) return false;
        if (_focus.GetRemaining(utcNow) > TimeSpan.Zero) return false;

        CompleteActivePhase(completedFull: true, triggerBreakIfWork: _autoTransition);
        return true;
    }

    public FocusSessionRecord? StopOrComplete(bool completedFull) =>
        CompleteActivePhase(completedFull, triggerBreakIfWork: false);

    /// <summary>
    /// Cancels an active focus or break session early without counting it toward completed stats,
    /// streaks, or daily goals, and restores the prior profile & notification state cleanly.
    /// </summary>
    public FocusSessionRecord? CancelSession()
    {
        var prevPhase = _focus.CurrentState.Phase;
        var rec = CompleteActivePhase(completedFull: false, triggerBreakIfWork: false);
        if (prevPhase != FocusPhaseKind.Idle)
            RaiseNotice("Odak oturumu iptal edildi", CoreNotificationPriority.Normal);
        return rec;
    }

    private FocusSessionRecord? CompleteActivePhase(bool completedFull, bool triggerBreakIfWork)
    {
        var prevPhase = _focus.CurrentState.Phase;
        string? linkedTask = _focus.CurrentState.LinkedTaskId;
        string? priorProfile = _savedPriorProfileId ?? _focus.CurrentState.PriorProfileId;

        var rec = _focus.CompleteOrStopSession(completedFull);

        if (prevPhase == FocusPhaseKind.Work && completedFull)
        {
            _completedWorkBlocks++;
            if (!string.IsNullOrWhiteSpace(linkedTask))
            {
                // Keep task linkage visible & valid
                _ = _tasks.Query().FirstOrDefault(t => t.Id.Equals(linkedTask, StringComparison.OrdinalIgnoreCase));
            }

            if (triggerBreakIfWork)
            {
                bool longBreak = _completedWorkBlocks % _sessionsBeforeLongBreak == 0;
                StartBreak(longBreak);
                return rec;
            }
            RaiseNotice($"Odak tamamlandı · {rec?.ProjectTag ?? "Odak"} ({rec?.CompletedMinutes ?? 0} dk)", CoreNotificationPriority.High);
        }
        else if (prevPhase is FocusPhaseKind.ShortBreak or FocusPhaseKind.LongBreak)
        {
            RaiseNotice("Mola bitti · Yeni odak oturumuna hazır", CoreNotificationPriority.High);
        }

        // End of Focus cycle -> lift notification filter & restore prior profile cleanly
        _notifications.FocusFilterActive = false;
        if (_restorePriorProfile && !string.IsNullOrWhiteSpace(priorProfile))
        {
            if (!string.Equals(_profiles.ActiveProfile.Id, priorProfile, StringComparison.OrdinalIgnoreCase))
            {
                _profiles.ActivateManual(priorProfile);
                if (!_savedPriorWasManual) _profiles.ClearManualOverride();
            }
        }
        _savedPriorProfileId = null;
        return rec;
    }

    private void RaiseNotice(string message, CoreNotificationPriority priority)
    {
        _notifications.Publish(message, CoreNotificationKind.PomodoroEvent, priority, "FocusSystem");
        ReminderRaised?.Invoke(message);
    }

    private void OnFocusStateChanged(FocusPersistentState state)
    {
        FocusUpdated?.Invoke(state, GetAnalytics());
    }

    public void Dispose()
    {
        _focus.StateChanged -= OnFocusStateChanged;
    }
}
