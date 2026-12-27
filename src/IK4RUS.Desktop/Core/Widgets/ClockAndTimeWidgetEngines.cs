using System.Globalization;
using System.IO;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Widgets;

// ==================== WIDGET 01 — CLOCK (6 DESIGNS, TZ, TR/EN) ====================

public enum ClockDesignStyle
{
    DotMatrix,
    MinimalDigital,
    Analog,
    FlipClock,
    Typography,
    Compact
}

public sealed record ClockRenderSnapshot(
    ClockDesignStyle Design,
    string TimeMain,
    string SecondsText,
    string AmPmSuffix,
    string DateText,
    string WeekdayText,
    string TimeZoneLabel,
    bool IsVertical,
    double HourAngleDeg,
    double MinuteAngleDeg,
    double SecondAngleDeg);

public static class ClockWidgetEngine
{
    public static readonly IReadOnlyList<ClockDesignStyle> AllDesigns =
    [
        ClockDesignStyle.DotMatrix,
        ClockDesignStyle.MinimalDigital,
        ClockDesignStyle.Analog,
        ClockDesignStyle.FlipClock,
        ClockDesignStyle.Typography,
        ClockDesignStyle.Compact
    ];

    public static ClockDesignStyle ParseDesign(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && Enum.TryParse<ClockDesignStyle>(raw, true, out var d)
            ? d
            : ClockDesignStyle.DotMatrix;

    public static ClockRenderSnapshot BuildSnapshot(
        DateTime utcNow,
        ClockDesignStyle design = ClockDesignStyle.DotMatrix,
        bool use24Hour = true,
        bool showSeconds = true,
        string language = "tr",
        string? timeZoneId = null,
        bool isVertical = false)
    {
        TimeZoneInfo tz = ResolveTimeZone(timeZoneId);
        DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), tz);
        var culture = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo("en-US")
            : CultureInfo.GetCultureInfo("tr-TR");

        string main = use24Hour ? local.ToString("HH:mm", culture) : local.ToString("hh:mm", culture);
        string secs = showSeconds ? local.ToString("ss", culture) : string.Empty;
        string ampm = use24Hour ? string.Empty : local.ToString("tt", CultureInfo.InvariantCulture);
        string date = local.ToString("dd MMMM yyyy", culture);
        string weekday = local.ToString("dddd", culture);

        double secDeg = local.Second * 6.0;
        double minDeg = local.Minute * 6.0 + local.Second * 0.1;
        double hourDeg = (local.Hour % 12) * 30.0 + local.Minute * 0.5;

        return new ClockRenderSnapshot(
            design, main, secs, ampm, date, weekday, tz.Id, isVertical, hourDeg, minDeg, secDeg);
    }

    private static readonly (string Id, string DisplayName, TimeSpan Offset)[] CuratedFallbackZones =
    [
        ("UTC", "(UTC+00:00) Coordinated Universal Time", TimeSpan.Zero),
        ("Turkey Standard Time", "(UTC+03:00) Istanbul", TimeSpan.FromHours(3)),
        ("GMT Standard Time", "(UTC+00:00) London", TimeSpan.Zero),
        ("Central European Standard Time", "(UTC+01:00) Berlin / Paris", TimeSpan.FromHours(1)),
        ("Eastern Standard Time", "(UTC-05:00) New York", TimeSpan.FromHours(-5)),
        ("Pacific Standard Time", "(UTC-08:00) Los Angeles", TimeSpan.FromHours(-8)),
        ("Tokyo Standard Time", "(UTC+09:00) Tokyo", TimeSpan.FromHours(9))
    ];

    public static IReadOnlyList<(string Id, string DisplayName)> GetAvailableTimeZones()
    {
        try
        {
            var sys = TimeZoneInfo.GetSystemTimeZones();
            if (sys.Count > 0)
                return sys.Select(z => (z.Id, z.DisplayName)).ToList();
        }
        catch { }

        return CuratedFallbackZones.Select(z => (z.Id, z.DisplayName)).ToList();
    }

    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId)) return TimeZoneInfo.Local;
        string trimmed = timeZoneId.Trim();
        if (trimmed.Equals("UTC", StringComparison.OrdinalIgnoreCase)) return TimeZoneInfo.Utc;
        try { return TimeZoneInfo.FindSystemTimeZoneById(trimmed); }
        catch
        {
            foreach (var z in CuratedFallbackZones)
            {
                if (z.Id.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                    return TimeZoneInfo.CreateCustomTimeZone(z.Id, z.Offset, z.DisplayName, z.Id);
            }
            return TimeZoneInfo.Local;
        }
    }
}

// ==================== WIDGET 05 — COUNTDOWN (MULTIPLE + ANNUAL RECURRENCE) ====================

public enum CountdownCategory
{
    Exam,
    Birthday,
    Custom
}

public sealed class CountdownItem
{
    public string Id { get; set; } = "cd-" + Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = string.Empty;
    public CountdownCategory Category { get; set; } = CountdownCategory.Custom;
    public DateTime TargetLocal { get; set; }
    public bool RepeatAnnually { get; set; }
}

public sealed record CountdownBreakdown(
    string Id,
    string Title,
    DateTime EffectiveTargetLocal,
    int Days,
    int Hours,
    int Minutes,
    bool IsCompleted);

public sealed class CountdownStore
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly List<CountdownItem> _items = [];

    public event Action? CountdownsChanged;

    public CountdownStore(string dataDirectory)
    {
        _path = Path.Combine(dataDirectory, "widget_countdowns.json");
        var loaded = AtomicJsonStore.LoadWithRecovery<List<CountdownItem>>(_path);
        if (loaded.Value is not null) _items.AddRange(loaded.Value);
    }

    public CountdownItem AddOrUpdate(CountdownItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Id)) item.Id = "cd-" + Guid.NewGuid().ToString("N")[..8];
        lock (_gate)
        {
            int idx = _items.FindIndex(x => x.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _items[idx] = item;
            else _items.Add(item);
            AtomicJsonStore.SaveAtomic(_path, _items);
        }
        CountdownsChanged?.Invoke();
        return item;
    }

    public bool Remove(string id)
    {
        bool ok;
        lock (_gate)
        {
            ok = _items.RemoveAll(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (ok) AtomicJsonStore.SaveAtomic(_path, _items);
        }
        if (ok) CountdownsChanged?.Invoke();
        return ok;
    }

    public IReadOnlyList<CountdownBreakdown> GetBreakdowns(DateTime? nowLocal = null)
    {
        DateTime now = nowLocal ?? DateTime.Now;
        lock (_gate)
        {
            return _items.Select(item => Evaluate(item, now))
                .OrderBy(b => b.IsCompleted)
                .ThenBy(b => b.EffectiveTargetLocal)
                .ToList();
        }
    }

    public static CountdownBreakdown Evaluate(CountdownItem item, DateTime nowLocal)
    {
        DateTime target = item.TargetLocal;
        if (item.RepeatAnnually && target <= nowLocal)
        {
            int year = nowLocal.Year;
            int day = Math.Min(target.Day, DateTime.DaysInMonth(year, target.Month));
            target = new DateTime(year, target.Month, day, target.Hour, target.Minute, target.Second);
            if (target <= nowLocal)
            {
                year++;
                day = Math.Min(item.TargetLocal.Day, DateTime.DaysInMonth(year, item.TargetLocal.Month));
                target = new DateTime(year, item.TargetLocal.Month, day, item.TargetLocal.Hour, item.TargetLocal.Minute, item.TargetLocal.Second);
            }
        }

        if (target <= nowLocal)
            return new CountdownBreakdown(item.Id, item.Title, target, 0, 0, 0, IsCompleted: true);

        TimeSpan diff = target - nowLocal;
        return new CountdownBreakdown(item.Id, item.Title, target, diff.Days, diff.Hours, diff.Minutes, IsCompleted: false);
    }
}

// ==================== WIDGET 06 — TIMER (STOPWATCH + COUNTDOWN + LAPS) ====================

public enum TimerMode
{
    Stopwatch,
    Countdown
}

public sealed record TimerLapRecord(int LapIndex, TimeSpan SplitElapsed, TimeSpan LapDelta);

public sealed class TimerLapStateDto
{
    public int LapIndex { get; set; }
    public double SplitElapsedMs { get; set; }
    public double LapDeltaMs { get; set; }
}

public sealed class TimerPersistentDto
{
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = "Timer";
    public TimerMode Mode { get; set; } = TimerMode.Stopwatch;
    public double InitialCountdownMs { get; set; } = 300_000;
    public bool SilentAlert { get; set; }
    public bool IsRunning { get; set; }
    public bool AlertTriggered { get; set; }
    public DateTime? StartedUtc { get; set; }
    public double AccumulatedMs { get; set; }
    public List<TimerLapStateDto> Laps { get; set; } = [];
}

public sealed class TimerInstance
{
    public string Id { get; }
    public string Label { get; set; } = "Timer";
    public TimerMode Mode { get; set; } = TimerMode.Stopwatch;
    public TimeSpan InitialCountdown { get; set; } = TimeSpan.FromMinutes(5);
    public bool SilentAlert { get; set; }
    public bool IsRunning { get; private set; }
    public bool AlertTriggered { get; private set; }
    public bool AlertNotificationDispatched { get; set; }

    private DateTime _startedUtc;
    private TimeSpan _accumulated;
    private readonly List<TimerLapRecord> _laps = [];

    public IReadOnlyList<TimerLapRecord> Laps => _laps;

    public TimerInstance(string? id = null)
    {
        Id = string.IsNullOrWhiteSpace(id) ? "tmr-" + Guid.NewGuid().ToString("N")[..8] : id;
    }

    public static TimerInstance FromDto(TimerPersistentDto dto)
    {
        var inst = new TimerInstance(dto.Id)
        {
            Label = string.IsNullOrWhiteSpace(dto.Label) ? "Timer" : dto.Label,
            Mode = dto.Mode,
            InitialCountdown = TimeSpan.FromMilliseconds(Math.Clamp(dto.InitialCountdownMs, 1000, 86_400_000)),
            SilentAlert = dto.SilentAlert,
            IsRunning = dto.IsRunning,
            AlertTriggered = dto.AlertTriggered,
            AlertNotificationDispatched = dto.AlertTriggered,
            _startedUtc = dto.StartedUtc ?? DateTime.UtcNow,
            _accumulated = TimeSpan.FromMilliseconds(Math.Max(0, dto.AccumulatedMs))
        };
        if (dto.Laps is not null)
        {
            foreach (var lap in dto.Laps)
            {
                inst._laps.Add(new TimerLapRecord(
                    lap.LapIndex,
                    TimeSpan.FromMilliseconds(Math.Max(0, lap.SplitElapsedMs)),
                    TimeSpan.FromMilliseconds(Math.Max(0, lap.LapDeltaMs))));
            }
        }
        return inst;
    }

    public TimerPersistentDto ToDto() => new()
    {
        Id = Id,
        Label = Label,
        Mode = Mode,
        InitialCountdownMs = InitialCountdown.TotalMilliseconds,
        SilentAlert = SilentAlert,
        IsRunning = IsRunning,
        AlertTriggered = AlertTriggered,
        StartedUtc = IsRunning ? _startedUtc : null,
        AccumulatedMs = _accumulated.TotalMilliseconds,
        Laps = _laps.Select(l => new TimerLapStateDto
        {
            LapIndex = l.LapIndex,
            SplitElapsedMs = l.SplitElapsed.TotalMilliseconds,
            LapDeltaMs = l.LapDelta.TotalMilliseconds
        }).ToList()
    };

    public void Start(DateTime? utcNow = null)
    {
        if (IsRunning) return;
        if (Mode == TimerMode.Countdown && AlertTriggered)
        {
            _accumulated = TimeSpan.Zero;
            AlertTriggered = false;
            AlertNotificationDispatched = false;
        }
        _startedUtc = utcNow ?? DateTime.UtcNow;
        IsRunning = true;
    }

    public void Pause(DateTime? utcNow = null)
    {
        if (!IsRunning) return;
        _accumulated += (utcNow ?? DateTime.UtcNow) - _startedUtc;
        if (_accumulated < TimeSpan.Zero) _accumulated = TimeSpan.Zero;
        IsRunning = false;
    }

    public void Reset()
    {
        IsRunning = false;
        _accumulated = TimeSpan.Zero;
        AlertTriggered = false;
        AlertNotificationDispatched = false;
        _laps.Clear();
    }

    public void SetMode(TimerMode mode, TimeSpan? countdownDuration = null)
    {
        Reset();
        Mode = mode;
        if (countdownDuration.HasValue && countdownDuration.Value > TimeSpan.Zero)
            InitialCountdown = countdownDuration.Value;
    }

    public TimeSpan GetElapsed(DateTime? utcNow = null)
    {
        TimeSpan total = _accumulated + (IsRunning ? ((utcNow ?? DateTime.UtcNow) - _startedUtc) : TimeSpan.Zero);
        return total < TimeSpan.Zero ? TimeSpan.Zero : total;
    }

    public TimeSpan GetDisplayTime(DateTime? utcNow = null)
    {
        TimeSpan elapsed = GetElapsed(utcNow);
        if (Mode == TimerMode.Stopwatch) return elapsed;
        TimeSpan rem = InitialCountdown - elapsed;
        if (rem <= TimeSpan.Zero)
        {
            AlertTriggered = true;
            IsRunning = false;
            _accumulated = InitialCountdown;
            return TimeSpan.Zero;
        }
        return rem;
    }

    public TimerLapRecord RecordLap(DateTime? utcNow = null)
    {
        TimeSpan split = GetElapsed(utcNow);
        TimeSpan prev = _laps.Count > 0 ? _laps[^1].SplitElapsed : TimeSpan.Zero;
        var rec = new TimerLapRecord(_laps.Count + 1, split, split - prev);
        _laps.Add(rec);
        return rec;
    }
}

public sealed class TimerWidgetManager
{
    private readonly object _gate = new();
    private readonly string? _path;
    private readonly List<TimerInstance> _timers = [];

    public event Action? TimersChanged;

    public TimerWidgetManager(string? dataDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(dataDirectory))
        {
            _path = Path.Combine(dataDirectory, "widget_timers.json");
            var loaded = AtomicJsonStore.LoadWithRecovery<List<TimerPersistentDto>>(_path);
            if (loaded.Value is not null)
            {
                foreach (var dto in loaded.Value)
                    _timers.Add(TimerInstance.FromDto(dto));
            }
        }
    }

    public IReadOnlyList<TimerInstance> Timers
    {
        get { lock (_gate) return _timers.ToList(); }
    }

    public TimerInstance Create(string label, TimerMode mode, TimeSpan? countdownDuration = null, bool silentAlert = false, string? explicitId = null)
    {
        var t = new TimerInstance(explicitId)
        {
            Label = label,
            Mode = mode,
            InitialCountdown = countdownDuration ?? TimeSpan.FromMinutes(5),
            SilentAlert = silentAlert
        };
        lock (_gate)
        {
            _timers.Add(t);
            SaveLocked();
        }
        TimersChanged?.Invoke();
        return t;
    }

    public TimerInstance GetOrCreateById(string id, string defaultLabel = "Kronometre", TimerMode defaultMode = TimerMode.Stopwatch)
    {
        lock (_gate)
        {
            var existing = _timers.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) return existing;
            var created = new TimerInstance(id) { Label = defaultLabel, Mode = defaultMode };
            _timers.Add(created);
            SaveLocked();
            return created;
        }
    }

    public void Save()
    {
        lock (_gate) SaveLocked();
        TimersChanged?.Invoke();
    }

    public bool Remove(string id)
    {
        bool ok;
        lock (_gate)
        {
            ok = _timers.RemoveAll(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (ok) SaveLocked();
        }
        if (ok) TimersChanged?.Invoke();
        return ok;
    }

    private void SaveLocked()
    {
        if (string.IsNullOrWhiteSpace(_path)) return;
        AtomicJsonStore.SaveAtomic(_path, _timers.Select(t => t.ToDto()).ToList());
    }
}
