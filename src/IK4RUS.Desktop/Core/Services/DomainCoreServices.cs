using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using IK4RUS.Desktop.Shell.DynamicCore;

namespace IK4RUS.Desktop.Core.Services;

// ==================== 1. PERFORMANCE SERVICE ====================

public enum PerformanceMode
{
    Eco,
    Balanced,
    Smooth,
    Custom
}

public sealed record PerformancePolicySnapshot(
    PerformanceMode Mode,
    bool IsGamingSuppressionActive,
    bool IsScreenOffOrLocked,
    bool IsFullscreenSuppressionActive,
    int TelemetryMinIntervalMs,
    int MaxVisualizerFps,
    double WidgetIntervalScale,
    bool PauseVideoWallpaper)
{
    public bool ShouldPauseTelemetry => IsGamingSuppressionActive || IsScreenOffOrLocked;
    public bool ShouldPauseVisualizer => IsGamingSuppressionActive || IsScreenOffOrLocked || IsFullscreenSuppressionActive;
    public bool ShouldPauseWidgets => IsGamingSuppressionActive || IsScreenOffOrLocked;
    public bool ShouldPauseWallpaper => PauseVideoWallpaper || IsGamingSuppressionActive || IsScreenOffOrLocked || IsFullscreenSuppressionActive;
    public bool ShouldPauseAmbientLighting => IsGamingSuppressionActive || IsScreenOffOrLocked || IsFullscreenSuppressionActive;
}

/// <summary>
/// Centralized resource & rendering policy coordinator (Section 4 & 18).
/// Broadcasts Eco / Balanced / Smooth / Custom + Gaming / Screen-Off / Fullscreen suppression states
/// so Telemetry, Visualizer, Widget Scheduler, and Wallpaper Studio drop to near-zero CPU when suppressed.
/// </summary>
public sealed class PerformanceService : IIk4rusService
{
    private readonly object _gate = new();
    private PerformanceMode _mode = PerformanceMode.Balanced;
    private bool _gamingActive;
    private bool _screenOffOrLocked;
    private bool _fullscreenActive;
    private int _customTelemetryMs = 1500;
    private int _customMaxVizFps = 60;
    private double _customWidgetScale = 1.0;
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;

    public string ServiceId => "PerformanceService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => PolicyChanged?.GetInvocationList().Length ?? 0;
    public long FaultCount => 0;
    public string? LastError => null;
    public PerformancePolicySnapshot CurrentPolicy { get; private set; }

    public event Action<PerformancePolicySnapshot>? PolicyChanged;

    public PerformanceService()
    {
        CurrentPolicy = ComputePolicyLocked();
    }

    public void SetMode(PerformanceMode mode)
    {
        PerformancePolicySnapshot next;
        lock (_gate)
        {
            _mode = mode;
            next = ComputePolicyLocked();
            CurrentPolicy = next;
        }
        FaultIsolator.RunSafe(ServiceId, () => PolicyChanged?.Invoke(next));
    }

    public void ConfigureCustom(int telemetryMinIntervalMs, int maxVisualizerFps, double widgetIntervalScale)
    {
        PerformancePolicySnapshot next;
        lock (_gate)
        {
            _mode = PerformanceMode.Custom;
            _customTelemetryMs = Math.Clamp(telemetryMinIntervalMs, 500, 10000);
            _customMaxVizFps = maxVisualizerFps >= 60 ? 60 : maxVisualizerFps >= 30 ? 30 : 15;
            _customWidgetScale = Math.Clamp(widgetIntervalScale, 0.5, 4.0);
            next = ComputePolicyLocked();
            CurrentPolicy = next;
        }
        FaultIsolator.RunSafe(ServiceId, () => PolicyChanged?.Invoke(next));
    }

    public void SetGamingSuppression(bool active) => UpdateSuppression(gaming: active);
    public void SetScreenOffOrLocked(bool active) => UpdateSuppression(screenOff: active);
    public void SetFullscreenSuppression(bool active) => UpdateSuppression(fullscreen: active);

    private void UpdateSuppression(bool? gaming = null, bool? screenOff = null, bool? fullscreen = null)
    {
        PerformancePolicySnapshot next;
        bool changed;
        lock (_gate)
        {
            bool prevG = _gamingActive, prevS = _screenOffOrLocked, prevF = _fullscreenActive;
            if (gaming.HasValue) _gamingActive = gaming.Value;
            if (screenOff.HasValue) _screenOffOrLocked = screenOff.Value;
            if (fullscreen.HasValue) _fullscreenActive = fullscreen.Value;
            changed = prevG != _gamingActive || prevS != _screenOffOrLocked || prevF != _fullscreenActive;
            next = ComputePolicyLocked();
            CurrentPolicy = next;
        }
        if (changed)
            FaultIsolator.RunSafe(ServiceId, () => PolicyChanged?.Invoke(next));
    }

    private PerformancePolicySnapshot ComputePolicyLocked()
    {
        var (telMs, vizFps, wScale, pauseWall) = _mode switch
        {
            PerformanceMode.Eco => (3000, 15, 2.0, true),
            PerformanceMode.Smooth => (1000, 60, 1.0, false),
            PerformanceMode.Custom => (_customTelemetryMs, _customMaxVizFps, _customWidgetScale, false),
            _ => (1500, 30, 1.0, false)
        };
        return new PerformancePolicySnapshot(
            _mode, _gamingActive, _screenOffOrLocked, _fullscreenActive,
            telMs, vizFps, wScale, pauseWall);
    }

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() => _state = ServiceLifecycleState.Stopped;
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, ActiveSubscriberCount, 0, null, null);
    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}

// ==================== 2. NOTIFICATION SERVICE ====================

public sealed record Ik4rusNotificationItem(
    string Message,
    CoreNotificationKind Kind,
    CoreNotificationPriority Priority,
    DateTime TimestampUtc,
    string? SourceModule = null);

/// <summary>
/// Centralized priority & deduplication notification router with per-kind mute switches
/// and Focus quiet-mode filtering (Section 4, 5.3 & 9).
/// </summary>
public sealed class NotificationService : IIk4rusService
{
    private readonly object _gate = new();
    private readonly CoreNotificationQueue _queue = new();
    private readonly HashSet<CoreNotificationKind> _disabledKinds = [];
    private readonly LinkedList<Ik4rusNotificationItem> _history = new();
    private const int MaxHistory = 60;
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;

    public string ServiceId => "NotificationService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => NotificationPublished?.GetInvocationList().Length ?? 0;
    public long FaultCount => 0;
    public string? LastError => null;
    public bool FocusFilterActive { get; set; }

    public event Action<Ik4rusNotificationItem>? NotificationPublished;
    public event Action<Ik4rusNotificationItem>? NotificationQuietlySuppressed;

    public void SetKindEnabled(CoreNotificationKind kind, bool enabled)
    {
        lock (_gate)
        {
            if (enabled) _disabledKinds.Remove(kind);
            else _disabledKinds.Add(kind);
        }
    }

    public bool IsKindEnabled(CoreNotificationKind kind)
    {
        lock (_gate) return !_disabledKinds.Contains(kind);
    }

    public bool Publish(
        string message,
        CoreNotificationKind kind = CoreNotificationKind.General,
        CoreNotificationPriority priority = CoreNotificationPriority.Normal,
        string? sourceModule = null)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;

        CoreNotificationItem? next;
        bool focusSuppressed = false;
        lock (_gate)
        {
            if (_disabledKinds.Contains(kind))
                return false;
            if (FocusFilterActive && priority < CoreNotificationPriority.High)
            {
                focusSuppressed = true;
                next = null;
            }
            else
            {
                _queue.Enqueue(new CoreNotificationItem(message, kind, priority));
                if (!_queue.TryDequeue(out next) || next is null)
                    return false;
            }
        }

        if (focusSuppressed)
        {
            var quietItem = new Ik4rusNotificationItem(message.Trim(), kind, priority, DateTime.UtcNow, sourceModule);
            FaultIsolator.RunSafe(ServiceId, () => NotificationQuietlySuppressed?.Invoke(quietItem));
            return false;
        }

        var item = new Ik4rusNotificationItem(next!.Message, next.Kind, next.Priority, DateTime.UtcNow, sourceModule);
        lock (_gate)
        {
            _history.AddFirst(item);
            while (_history.Count > MaxHistory) _history.RemoveLast();
        }
        FaultIsolator.RunSafe(ServiceId, () => NotificationPublished?.Invoke(item));
        return true;
    }

    public IReadOnlyList<Ik4rusNotificationItem> GetRecentHistory()
    {
        lock (_gate) return _history.ToList();
    }

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() => _state = ServiceLifecycleState.Stopped;
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, ActiveSubscriberCount, 0, null, null);
    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}

// ==================== 3. WEATHER SERVICE (CENTRALIZED CACHED) ====================

public sealed record WeatherCityConfig(string Name, double Latitude, double Longitude, string CountryCode = "");

public sealed record WeatherHourlyPoint(
    DateTime TimeUtc,
    double TemperatureC,
    int WeatherCode,
    int PrecipitationProbabilityPercent);

public sealed record WeatherDailyPoint(
    DateTime DateUtc,
    double TempMaxC,
    double TempMinC,
    int WeatherCode,
    double? UvIndexMax);

public sealed record WeatherSnapshot(
    string CityName,
    double TemperatureC,
    double FeelsLikeC,
    int WeatherCode,
    int HumidityPercent,
    double WindSpeedKmh,
    int PrecipitationProbabilityPercent,
    DateTime? SunriseUtc,
    DateTime? SunsetUtc,
    DateTime UpdatedUtc,
    bool IsFromOfflineCache,
    string Attribution = "Weather data by Open-Meteo.com",
    double? UvIndex = null,
    IReadOnlyList<WeatherHourlyPoint>? Hourly = null,
    IReadOnlyList<WeatherDailyPoint>? Daily7Day = null);

/// <summary>
/// Centralized cached Open-Meteo weather service (Section 4 & 7.03).
/// - Single shared cache & network client; widgets never issue independent HTTP requests
/// - Manual city selection first; location access disabled by default
/// - Respects privacy network toggle (NetworkEnabled) and serves last-updated cache offline
/// - Enforces minimum 15-minute refresh interval to avoid API spam
/// </summary>
public sealed class WeatherService : IIk4rusService
{
    public const string AttributionText = "Weather data by Open-Meteo.com";
    public static readonly TimeSpan MinRefreshInterval = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Built-in offline manual city catalog (zero sensitive geolocation required; Turkish + global cities).
    /// </summary>
    public static IReadOnlyList<WeatherCityConfig> BuiltInCityCatalog { get; } =
    [
        new("Balıkesir", 39.6484, 27.8826),
        new("Ankara", 39.9334, 32.8597),
        new("İstanbul", 41.0082, 28.9784),
        new("İzmir", 38.4237, 27.1428),
        new("Bursa", 40.1885, 29.0610),
        new("Antalya", 36.8969, 30.7133),
        new("Eskişehir", 39.7767, 30.5206),
        new("Konya", 37.8746, 32.4932),
        new("Adana", 37.0000, 35.3213),
        new("Trabzon", 41.0027, 39.7168),
        new("Gaziantep", 37.0662, 37.3833),
        new("Çanakkale", 40.1553, 26.4142),
        new("London", 51.5074, -0.1278),
        new("Berlin", 52.5200, 13.4050),
        new("New York", 40.7128, -74.0060),
        new("Tokyo", 35.6762, 139.6503)
    ];

    public static IReadOnlyList<WeatherCityConfig> SearchBuiltInCities(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return BuiltInCityCatalog;
        string q = Localization.LocalizationService.FoldTurkish(query.Trim());
        return BuiltInCityCatalog
            .Where(c => Localization.LocalizationService.FoldTurkish(c.Name).Contains(q, StringComparison.Ordinal))
            .ToList();
    }

    private readonly BoundedLruCache<string, WeatherSnapshot> _cache = new(capacity: 24, StringComparer.OrdinalIgnoreCase);
    private readonly string _cachePath;
    private readonly HttpClient? _httpClient;
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;
    private long _faultCount;
    private string? _lastError;

    public string ServiceId => "WeatherService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => WeatherUpdated?.GetInvocationList().Length ?? 0;
    public long FaultCount => Interlocked.Read(ref _faultCount);
    public string? LastError => _lastError;
    public bool NetworkEnabled { get; set; } = false; // Privacy-first default; opt-in via Settings
    public bool LocationAccessEnabled { get; set; } = false;

    public event Action<WeatherSnapshot>? WeatherUpdated;

    public WeatherService(string dataDirectory, HttpClient? httpClient = null)
    {
        _cachePath = Path.Combine(dataDirectory, "weather_cache.json");
        _httpClient = httpClient;
        LoadPersistedCache();
    }

    public WeatherSnapshot? GetCached(string cityName) =>
        _cache.TryGet(cityName, out var snap) ? snap : null;

    public void SeedCachedSnapshot(WeatherSnapshot snapshot)
    {
        _cache.Set(snapshot.CityName, snapshot, TimeSpan.FromHours(24));
        PersistCache(snapshot);
        FaultIsolator.RunSafe(ServiceId, () => WeatherUpdated?.Invoke(snapshot));
    }

    public async Task<WeatherSnapshot?> GetWeatherAsync(WeatherCityConfig city, bool forceRefresh = false, CancellationToken ct = default)
    {
        if (!forceRefresh && _cache.TryGet(city.Name, out var cached) &&
            DateTime.UtcNow - cached.UpdatedUtc < MinRefreshInterval)
        {
            return cached;
        }

        if (!NetworkEnabled)
        {
            return _cache.TryGet(city.Name, out var offline)
                ? offline with { IsFromOfflineCache = true }
                : null;
        }

        try
        {
            using var ownedClient = _httpClient is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(8) } : null;
            var client = _httpClient ?? ownedClient!;
            string lat = city.Latitude.ToString("F4", CultureInfo.InvariantCulture);
            string lon = city.Longitude.ToString("F4", CultureInfo.InvariantCulture);
            string url = $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,wind_speed_10m,precipitation_probability,uv_index&hourly=temperature_2m,weather_code,precipitation_probability&daily=sunrise,sunset,temperature_2m_max,temperature_2m_min,weather_code,uv_index_max&forecast_days=7&timezone=UTC";
            string json = await client.GetStringAsync(url, ct).ConfigureAwait(false);
            var parsed = ParseOpenMeteoJson(city.Name, json);
            if (parsed is not null)
            {
                _cache.Set(city.Name, parsed, TimeSpan.FromHours(24));
                PersistCache(parsed);
                FaultIsolator.RunSafe(ServiceId, () => WeatherUpdated?.Invoke(parsed));
                return parsed;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _faultCount);
            _lastError = ex.Message;
        }

        return _cache.TryGet(city.Name, out var fallback)
            ? fallback with { IsFromOfflineCache = true }
            : null;
    }

    public static WeatherSnapshot? ParseOpenMeteoJson(string cityName, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("current", out var cur)) return null;
            double temp = cur.TryGetProperty("temperature_2m", out var t) ? t.GetDouble() : 0;
            double feels = cur.TryGetProperty("apparent_temperature", out var f) ? f.GetDouble() : temp;
            int code = cur.TryGetProperty("weather_code", out var wc) ? wc.GetInt32() : 0;
            int hum = cur.TryGetProperty("relative_humidity_2m", out var h) ? h.GetInt32() : 0;
            double wind = cur.TryGetProperty("wind_speed_10m", out var w) ? w.GetDouble() : 0;
            int precip = cur.TryGetProperty("precipitation_probability", out var p) ? p.GetInt32() : 0;
            double? uv = cur.TryGetProperty("uv_index", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble() : null;

            DateTime? sunrise = null, sunset = null;
            List<WeatherDailyPoint>? dailyPoints = null;
            if (doc.RootElement.TryGetProperty("daily", out var daily))
            {
                if (daily.TryGetProperty("sunrise", out var sr) && sr.ValueKind == JsonValueKind.Array && sr.GetArrayLength() > 0 &&
                    DateTime.TryParse(sr[0].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var srDt))
                    sunrise = srDt.ToUniversalTime();
                if (daily.TryGetProperty("sunset", out var ss) && ss.ValueKind == JsonValueKind.Array && ss.GetArrayLength() > 0 &&
                    DateTime.TryParse(ss[0].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ssDt))
                    sunset = ssDt.ToUniversalTime();

                if (daily.TryGetProperty("time", out var dTime) && dTime.ValueKind == JsonValueKind.Array &&
                    daily.TryGetProperty("temperature_2m_max", out var dMax) && dMax.ValueKind == JsonValueKind.Array &&
                    daily.TryGetProperty("temperature_2m_min", out var dMin) && dMin.ValueKind == JsonValueKind.Array)
                {
                    bool hasCode = daily.TryGetProperty("weather_code", out var dCode) && dCode.ValueKind == JsonValueKind.Array;
                    bool hasUv = daily.TryGetProperty("uv_index_max", out var dUv) && dUv.ValueKind == JsonValueKind.Array;
                    int count = Math.Min(7, Math.Min(dTime.GetArrayLength(), Math.Min(dMax.GetArrayLength(), dMin.GetArrayLength())));
                    dailyPoints = new List<WeatherDailyPoint>(count);
                    for (int i = 0; i < count; i++)
                    {
                        if (!DateTime.TryParse(dTime[i].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
                            continue;
                        int wc7 = hasCode && i < dCode.GetArrayLength() ? dCode[i].GetInt32() : code;
                        double? uv7 = hasUv && i < dUv.GetArrayLength() && dUv[i].ValueKind == JsonValueKind.Number ? dUv[i].GetDouble() : null;
                        dailyPoints.Add(new WeatherDailyPoint(dt.ToUniversalTime(), dMax[i].GetDouble(), dMin[i].GetDouble(), wc7, uv7));
                    }
                    if (!uv.HasValue && dailyPoints.Count > 0) uv = dailyPoints[0].UvIndexMax;
                }
            }

            List<WeatherHourlyPoint>? hourlyPoints = null;
            if (doc.RootElement.TryGetProperty("hourly", out var hourly) &&
                hourly.TryGetProperty("time", out var hTime) && hTime.ValueKind == JsonValueKind.Array &&
                hourly.TryGetProperty("temperature_2m", out var hTemp) && hTemp.ValueKind == JsonValueKind.Array)
            {
                bool hasHCode = hourly.TryGetProperty("weather_code", out var hCode) && hCode.ValueKind == JsonValueKind.Array;
                bool hasHPrecip = hourly.TryGetProperty("precipitation_probability", out var hPrecip) && hPrecip.ValueKind == JsonValueKind.Array;
                int count = Math.Min(24, Math.Min(hTime.GetArrayLength(), hTemp.GetArrayLength()));
                hourlyPoints = new List<WeatherHourlyPoint>(count);
                for (int i = 0; i < count; i++)
                {
                    if (!DateTime.TryParse(hTime[i].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
                        continue;
                    int hwc = hasHCode && i < hCode.GetArrayLength() ? hCode[i].GetInt32() : code;
                    int hp = hasHPrecip && i < hPrecip.GetArrayLength() && hPrecip[i].ValueKind == JsonValueKind.Number ? hPrecip[i].GetInt32() : 0;
                    hourlyPoints.Add(new WeatherHourlyPoint(dt.ToUniversalTime(), hTemp[i].GetDouble(), hwc, hp));
                }
            }

            return new WeatherSnapshot(
                cityName, temp, feels, code, hum, wind, precip, sunrise, sunset,
                DateTime.UtcNow, IsFromOfflineCache: false, AttributionText,
                UvIndex: uv, Hourly: hourlyPoints, Daily7Day: dailyPoints);
        }
        catch
        {
            return null;
        }
    }

    private void LoadPersistedCache()
    {
        var loaded = AtomicJsonStore.LoadWithRecovery<List<WeatherSnapshot>>(_cachePath);
        if (loaded.Value is null) return;
        foreach (var item in loaded.Value)
            _cache.Set(item.CityName, item with { IsFromOfflineCache = true }, TimeSpan.FromDays(7));
    }

    private void PersistCache(WeatherSnapshot latest)
    {
        var existing = AtomicJsonStore.LoadWithRecovery<List<WeatherSnapshot>>(_cachePath).Value ?? [];
        existing.RemoveAll(x => x.CityName.Equals(latest.CityName, StringComparison.OrdinalIgnoreCase));
        existing.Add(latest);
        if (existing.Count > 24) existing = existing.TakeLast(24).ToList();
        AtomicJsonStore.SaveAtomic(_cachePath, existing);
    }

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() => _state = ServiceLifecycleState.Stopped;
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);
    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}

// ==================== 4. CALENDAR SERVICE (LOCAL + ICS) ====================

public enum CalendarRecurrence
{
    None,
    Daily,
    Weekly,
    Monthly,
    Yearly
}

public sealed class CalendarEventItem
{
    public string Id { get; set; } = "evt-" + Guid.NewGuid().ToString("N")[..10];
    public string Title { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public DateTime StartLocal { get; set; }
    public DateTime EndLocal { get; set; }
    public bool IsAllDay { get; set; }
    public int ReminderMinutesBefore { get; set; } = 15;
    public CalendarRecurrence Recurrence { get; set; } = CalendarRecurrence.None;
    public string Category { get; set; } = "General";
}

/// <summary>
/// Local-first calendar service with recurrence expansion, upcoming reminder queries,
/// and RFC-5545 `.ics` import/export (Section 4 & 7.02).
/// </summary>
public sealed class CalendarService : IIk4rusService
{
    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly List<CalendarEventItem> _events = [];
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;

    public string ServiceId => "CalendarService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => EventsChanged?.GetInvocationList().Length ?? 0;
    public long FaultCount => 0;
    public string? LastError => null;

    public event Action? EventsChanged;

    public CalendarService(string dataDirectory)
    {
        _storePath = Path.Combine(dataDirectory, "calendar_events.json");
        var loaded = AtomicJsonStore.LoadWithRecovery<List<CalendarEventItem>>(_storePath);
        if (loaded.Value is not null) _events.AddRange(loaded.Value);
    }

    public CalendarEventItem AddOrUpdateEvent(CalendarEventItem evt)
    {
        if (string.IsNullOrWhiteSpace(evt.Id)) evt.Id = "evt-" + Guid.NewGuid().ToString("N")[..10];
        if (evt.EndLocal < evt.StartLocal) evt.EndLocal = evt.StartLocal.AddHours(1);
        lock (_gate)
        {
            int idx = _events.FindIndex(e => e.Id.Equals(evt.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _events[idx] = evt;
            else _events.Add(evt);
            AtomicJsonStore.SaveAtomic(_storePath, _events);
        }
        EventsChanged?.Invoke();
        return evt;
    }

    public bool DeleteEvent(string id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _events.RemoveAll(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) AtomicJsonStore.SaveAtomic(_storePath, _events);
        }
        if (removed) EventsChanged?.Invoke();
        return removed;
    }

    public IReadOnlyList<CalendarEventItem> GetEventsForDate(DateTime dateLocal)
    {
        var day = dateLocal.Date;
        lock (_gate)
        {
            return _events.Where(e => OccursOnDate(e, day)).OrderBy(e => e.StartLocal.TimeOfDay).ToList();
        }
    }

    public IReadOnlyList<CalendarEventItem> GetAllEvents()
    {
        lock (_gate) return _events.OrderBy(e => e.StartLocal).ToList();
    }

    /// <summary>
    /// Returns the next upcoming event occurring today (after nowLocal) for Dynamic Core Extended Strip context.
    /// </summary>
    public CalendarEventItem? GetNextUpcomingEvent(DateTime nowLocal)
    {
        var today = GetEventsForDate(nowLocal.Date);
        foreach (var e in today)
        {
            var occStart = nowLocal.Date.Add(e.StartLocal.TimeOfDay);
            if (e.IsAllDay || occStart >= nowLocal)
                return e;
        }
        return null;
    }

    /// <summary>
    /// Returns recurring/one-shot events whose reminder window [Start - ReminderMinutes, Start] is currently due
    /// and has not yet been fired for today's occurrence key.
    /// </summary>
    public IReadOnlyList<(CalendarEventItem Event, string OccurrenceKey, int MinutesUntilStart)> GetDueReminders(
        DateTime nowLocal,
        ISet<string> alreadyFiredKeys)
    {
        var due = new List<(CalendarEventItem, string, int)>();
        var today = GetEventsForDate(nowLocal.Date);
        foreach (var e in today)
        {
            if (e.ReminderMinutesBefore <= 0 || e.IsAllDay) continue;
            var occStart = nowLocal.Date.Add(e.StartLocal.TimeOfDay);
            var triggerTime = occStart.AddMinutes(-e.ReminderMinutesBefore);
            if (nowLocal >= triggerTime && nowLocal <= occStart.AddMinutes(1))
            {
                string key = $"{e.Id}:{nowLocal:yyyyMMdd}:{occStart:HHmm}";
                if (alreadyFiredKeys.Add(key))
                {
                    int minsLeft = Math.Max(0, (int)Math.Ceiling((occStart - nowLocal).TotalMinutes));
                    due.Add((e, key, minsLeft));
                }
            }
        }
        return due;
    }

    public string ExportIcs()
    {
        var sb = new StringBuilder();
        sb.AppendLine("BEGIN:VCALENDAR");
        sb.AppendLine("VERSION:2.0");
        sb.AppendLine("PRODID:-//IK4RUS Desktop//V1.4//EN");
        lock (_gate)
        {
            foreach (var e in _events)
            {
                sb.AppendLine("BEGIN:VEVENT");
                sb.AppendLine($"UID:{e.Id}@ik4rus.local");
                sb.AppendLine($"DTSTART:{e.StartLocal:yyyyMMdd'T'HHmmss}");
                sb.AppendLine($"DTEND:{e.EndLocal:yyyyMMdd'T'HHmmss}");
                sb.AppendLine($"SUMMARY:{EscapeIcs(e.Title)}");
                if (!string.IsNullOrWhiteSpace(e.Category))
                    sb.AppendLine($"CATEGORIES:{EscapeIcs(e.Category)}");
                if (!string.IsNullOrWhiteSpace(e.Notes))
                    sb.AppendLine($"DESCRIPTION:{EscapeIcs(e.Notes)}");
                if (e.Recurrence != CalendarRecurrence.None)
                    sb.AppendLine($"RRULE:FREQ={e.Recurrence.ToString().ToUpperInvariant()}");
                if (e.ReminderMinutesBefore > 0)
                {
                    sb.AppendLine("BEGIN:VALARM");
                    sb.AppendLine("ACTION:DISPLAY");
                    sb.AppendLine($"TRIGGER:-PT{e.ReminderMinutesBefore}M");
                    sb.AppendLine($"DESCRIPTION:{EscapeIcs(e.Title)}");
                    sb.AppendLine("END:VALARM");
                }
                sb.AppendLine("END:VEVENT");
            }
        }
        sb.AppendLine("END:VCALENDAR");
        return sb.ToString();
    }

    public int ImportIcs(string icsContent)
    {
        if (string.IsNullOrWhiteSpace(icsContent)) return 0;
        int imported = 0;
        CalendarEventItem? current = null;
        bool inAlarm = false;

        foreach (string rawLine in icsContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                current = new CalendarEventItem { ReminderMinutesBefore = 0 };
                inAlarm = false;
            }
            else if (line.Equals("BEGIN:VALARM", StringComparison.OrdinalIgnoreCase))
            {
                inAlarm = true;
            }
            else if (line.Equals("END:VALARM", StringComparison.OrdinalIgnoreCase))
            {
                inAlarm = false;
            }
            else if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase) && current is not null)
            {
                if (!string.IsNullOrWhiteSpace(current.Title) && current.StartLocal != default)
                {
                    if (current.EndLocal == default) current.EndLocal = current.StartLocal.AddHours(1);
                    AddOrUpdateEvent(current);
                    imported++;
                }
                current = null;
                inAlarm = false;
            }
            else if (current is not null)
            {
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string key = line[..colon].Split(';')[0].ToUpperInvariant();
                string val = line[(colon + 1)..];
                if (inAlarm)
                {
                    if (key == "TRIGGER" && TryParseIcsAlarmMinutes(val, out int remMins))
                        current.ReminderMinutesBefore = remMins;
                    continue;
                }
                switch (key)
                {
                    case "SUMMARY": current.Title = val.Replace("\\,", ",").Replace("\\n", "\n"); break;
                    case "DESCRIPTION": current.Notes = val.Replace("\\,", ",").Replace("\\n", "\n"); break;
                    case "CATEGORIES":
                        string firstCat = val.Split(',')[0].Trim();
                        if (!string.IsNullOrWhiteSpace(firstCat)) current.Category = firstCat;
                        break;
                    case "DTSTART":
                        if (TryParseIcsDate(val, out var st)) current.StartLocal = st;
                        break;
                    case "DTEND":
                        if (TryParseIcsDate(val, out var en)) current.EndLocal = en;
                        break;
                    case "RRULE":
                        if (val.Contains("FREQ=DAILY", StringComparison.OrdinalIgnoreCase)) current.Recurrence = CalendarRecurrence.Daily;
                        else if (val.Contains("FREQ=WEEKLY", StringComparison.OrdinalIgnoreCase)) current.Recurrence = CalendarRecurrence.Weekly;
                        else if (val.Contains("FREQ=MONTHLY", StringComparison.OrdinalIgnoreCase)) current.Recurrence = CalendarRecurrence.Monthly;
                        else if (val.Contains("FREQ=YEARLY", StringComparison.OrdinalIgnoreCase)) current.Recurrence = CalendarRecurrence.Yearly;
                        break;
                }
            }
        }
        return imported;
    }

    private static bool TryParseIcsAlarmMinutes(string raw, out int minutes)
    {
        minutes = 0;
        string s = raw.Trim().ToUpperInvariant();
        if (s.StartsWith("-PT", StringComparison.Ordinal) && s.EndsWith('M') &&
            int.TryParse(s[3..^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m))
        {
            minutes = Math.Clamp(m, 0, 1440);
            return true;
        }
        if (s.StartsWith("-PT", StringComparison.Ordinal) && s.EndsWith('H') &&
            int.TryParse(s[3..^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h))
        {
            minutes = Math.Clamp(h * 60, 0, 1440);
            return true;
        }
        return false;
    }

    private static bool OccursOnDate(CalendarEventItem e, DateTime day)
    {
        var startDay = e.StartLocal.Date;
        if (day < startDay) return false;
        return e.Recurrence switch
        {
            CalendarRecurrence.Daily => true,
            CalendarRecurrence.Weekly => day.DayOfWeek == startDay.DayOfWeek,
            CalendarRecurrence.Monthly => day.Day == startDay.Day,
            CalendarRecurrence.Yearly => day.Month == startDay.Month && day.Day == startDay.Day,
            _ => day >= startDay && day <= e.EndLocal.Date
        };
    }

    private static bool TryParseIcsDate(string raw, out DateTime dt)
    {
        string clean = raw.Trim().TrimEnd('Z');
        string[] formats = ["yyyyMMdd'T'HHmmss", "yyyyMMdd"];
        return DateTime.TryParseExact(clean, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt);
    }

    private static string EscapeIcs(string s) => s.Replace(",", "\\,").Replace("\n", "\\n").Replace("\r", "");

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() => _state = ServiceLifecycleState.Stopped;
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, ActiveSubscriberCount, 0, null, null);
    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}

// ==================== 5. FOCUS SERVICE (PERSISTENT ACROSS RESTARTS) ====================

public enum FocusPhaseKind
{
    Idle,
    Work,
    ShortBreak,
    LongBreak
}

public sealed class FocusSessionRecord
{
    public string SessionId { get; set; } = "foc-" + Guid.NewGuid().ToString("N")[..10];
    public string ProjectTag { get; set; } = "Genel";
    public string? LinkedTaskId { get; set; }
    public DateTime StartedUtc { get; set; }
    public DateTime EndedUtc { get; set; }
    public int PlannedMinutes { get; set; }
    public int CompletedMinutes { get; set; }
    public bool CompletedFull { get; set; }
    public bool WasCancelled { get; set; }
}

public sealed class FocusPersistentState
{
    public FocusPhaseKind Phase { get; set; } = FocusPhaseKind.Idle;
    public bool IsPaused { get; set; }
    public string ProjectTag { get; set; } = "Genel";
    public string? LinkedTaskId { get; set; }
    public string? LinkedWorkspaceId { get; set; }
    public string? PriorProfileId { get; set; }
    public DateTime? PhaseStartedUtc { get; set; }
    public DateTime? PhaseTargetEndUtc { get; set; }
    public int PausedRemainingSeconds { get; set; }
    public int PlannedDurationMinutes { get; set; } = 25;
    public int DailyGoalMinutes { get; set; } = 120;
    public List<FocusSessionRecord> History { get; set; } = [];
}

/// <summary>
/// Local-first Focus & Pomodoro service with restart-consistent wall-clock timing (Section 4 & 9).
/// </summary>
public sealed class FocusService : IIk4rusService
{
    private readonly object _gate = new();
    private readonly string _storePath;
    private FocusPersistentState _data;
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;

    public string ServiceId => "FocusService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => StateChanged?.GetInvocationList().Length ?? 0;
    public long FaultCount => 0;
    public string? LastError => null;
    public FocusPersistentState CurrentState => _data;

    public event Action<FocusPersistentState>? StateChanged;

    public FocusService(string dataDirectory)
    {
        _storePath = Path.Combine(dataDirectory, "focus_state.json");
        var loaded = AtomicJsonStore.LoadWithRecovery<FocusPersistentState>(_storePath);
        _data = loaded.Value ?? new FocusPersistentState();
        _data.History ??= [];
    }

    public void StartSession(int durationMinutes, string projectTag = "Genel", string? linkedTaskId = null, string? linkedWorkspaceId = null, string? priorProfileId = null)
    {
        int mins = Math.Clamp(durationMinutes, 1, 240);
        DateTime now = DateTime.UtcNow;
        lock (_gate)
        {
            _data.Phase = FocusPhaseKind.Work;
            _data.IsPaused = false;
            _data.ProjectTag = string.IsNullOrWhiteSpace(projectTag) ? "Genel" : projectTag.Trim();
            _data.LinkedTaskId = linkedTaskId;
            _data.LinkedWorkspaceId = linkedWorkspaceId;
            _data.PriorProfileId = priorProfileId;
            _data.PlannedDurationMinutes = mins;
            _data.PhaseStartedUtc = now;
            _data.PhaseTargetEndUtc = now.AddMinutes(mins);
            _data.PausedRemainingSeconds = mins * 60;
            AtomicJsonStore.SaveAtomic(_storePath, _data);
        }
        StateChanged?.Invoke(_data);
    }

    public void StartBreak(int durationMinutes, bool isLongBreak)
    {
        int mins = Math.Clamp(durationMinutes, 1, 90);
        DateTime now = DateTime.UtcNow;
        lock (_gate)
        {
            _data.Phase = isLongBreak ? FocusPhaseKind.LongBreak : FocusPhaseKind.ShortBreak;
            _data.IsPaused = false;
            _data.PlannedDurationMinutes = mins;
            _data.PhaseStartedUtc = now;
            _data.PhaseTargetEndUtc = now.AddMinutes(mins);
            _data.PausedRemainingSeconds = mins * 60;
            AtomicJsonStore.SaveAtomic(_storePath, _data);
        }
        StateChanged?.Invoke(_data);
    }

    public void SetDailyGoalMinutes(int goalMinutes)
    {
        lock (_gate)
        {
            _data.DailyGoalMinutes = Math.Clamp(goalMinutes, 10, 960);
            AtomicJsonStore.SaveAtomic(_storePath, _data);
        }
        StateChanged?.Invoke(_data);
    }

    public void PauseSession()
    {
        lock (_gate)
        {
            if (_data.Phase == FocusPhaseKind.Idle || _data.IsPaused) return;
            _data.PausedRemainingSeconds = (int)Math.Ceiling(GetRemainingLocked(DateTime.UtcNow).TotalSeconds);
            _data.IsPaused = true;
            _data.PhaseTargetEndUtc = null;
            AtomicJsonStore.SaveAtomic(_storePath, _data);
        }
        StateChanged?.Invoke(_data);
    }

    public void ResumeSession()
    {
        lock (_gate)
        {
            if (_data.Phase == FocusPhaseKind.Idle || !_data.IsPaused) return;
            _data.IsPaused = false;
            _data.PhaseTargetEndUtc = DateTime.UtcNow.AddSeconds(Math.Max(1, _data.PausedRemainingSeconds));
            AtomicJsonStore.SaveAtomic(_storePath, _data);
        }
        StateChanged?.Invoke(_data);
    }

    public FocusSessionRecord? CompleteOrStopSession(bool completedFull)
    {
        FocusSessionRecord? rec = null;
        lock (_gate)
        {
            if (_data.Phase == FocusPhaseKind.Work && _data.PhaseStartedUtc.HasValue)
            {
                DateTime now = DateTime.UtcNow;
                // Early cancellation / incomplete stop MUST NOT inflate completed stats, daily goals, or streaks.
                rec = new FocusSessionRecord
                {
                    ProjectTag = _data.ProjectTag,
                    LinkedTaskId = _data.LinkedTaskId,
                    StartedUtc = _data.PhaseStartedUtc.Value,
                    EndedUtc = now,
                    PlannedMinutes = _data.PlannedDurationMinutes,
                    CompletedMinutes = completedFull ? _data.PlannedDurationMinutes : 0,
                    CompletedFull = completedFull,
                    WasCancelled = !completedFull
                };
                if (completedFull)
                {
                    _data.History.Add(rec);
                    if (_data.History.Count > 2000)
                        _data.History = _data.History.TakeLast(2000).ToList();
                }
            }

            _data.Phase = FocusPhaseKind.Idle;
            _data.IsPaused = false;
            _data.PhaseStartedUtc = null;
            _data.PhaseTargetEndUtc = null;
            _data.PausedRemainingSeconds = 0;
            AtomicJsonStore.SaveAtomic(_storePath, _data);
        }
        StateChanged?.Invoke(_data);
        return rec;
    }

    public FocusSessionRecord? CancelSession() => CompleteOrStopSession(completedFull: false);

    public TimeSpan GetRemaining(DateTime? utcNow = null)
    {
        lock (_gate) return GetRemainingLocked(utcNow ?? DateTime.UtcNow);
    }

    private TimeSpan GetRemainingLocked(DateTime nowUtc)
    {
        if (_data.Phase == FocusPhaseKind.Idle) return TimeSpan.Zero;
        if (_data.IsPaused) return TimeSpan.FromSeconds(Math.Max(0, _data.PausedRemainingSeconds));
        if (!_data.PhaseTargetEndUtc.HasValue) return TimeSpan.Zero;
        var rem = _data.PhaseTargetEndUtc.Value - nowUtc;
        return rem > TimeSpan.Zero ? rem : TimeSpan.Zero;
    }

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() => _state = ServiceLifecycleState.Stopped;
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, ActiveSubscriberCount, 0, null, null);
    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}

// ==================== 6. PROFILE SERVICE (8 PROFILES + ANTI-FLAP PRIORITY) ====================

public sealed class SmartProfileDefinition
{
    public string Id { get; set; } = string.Empty;
    public string NameTr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }
    public int Priority { get; set; } = 10;
    public string ThemeId { get; set; } = "pistachio";
    public string LayoutId { get; set; } = "default";
    public string? WallpaperPresetId { get; set; }
    public string? VisualizerPresetId { get; set; }
    public string? AnimationStyle { get; set; }
    public string DynamicCoreMode { get; set; } = "Classic";
    public PerformanceMode PerformanceMode { get; set; } = PerformanceMode.Balanced;
    public bool EnableGamingSuppression { get; set; }
    public bool FilterLowPriorityNotifications { get; set; }
    public string? WorkspaceId { get; set; }
    public Dictionary<string, bool> EnabledModules { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> DisabledNotificationKinds { get; set; } = [];
}

/// <summary>
/// Smart Profiles service managing all 8 built-in profiles (Desktop, Gaming, Developer,
/// Study, Music, Cinema, Night, Custom) with manual-override supremacy, anti-flap debounce,
/// and automatic prior-profile restoration (Section 4 & 10).
/// </summary>
public sealed class ProfileService : IIk4rusService
{
    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly Dictionary<string, SmartProfileDefinition> _profiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly PerformanceService? _performanceService;
    private readonly NotificationService? _notificationService;

    private string _activeProfileId = "desktop";
    private string? _previousAutoProfileId;
    private bool _isManualOverride;
    private DateTime _lastAutoSwitchUtc = DateTime.MinValue;
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;

    public string ServiceId => "ProfileService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => ProfileChanged?.GetInvocationList().Length ?? 0;
    public long FaultCount => 0;
    public string? LastError => null;

    public SmartProfileDefinition ActiveProfile { get { lock (_gate) return _profiles[_activeProfileId]; } }
    public bool IsManualOverride => _isManualOverride;
    public TimeSpan AutoSwitchDebounce { get; set; } = TimeSpan.FromSeconds(2);

    public event Action<SmartProfileDefinition, bool>? ProfileChanged;

    public ProfileService(
        string dataDirectory,
        PerformanceService? performanceService = null,
        NotificationService? notificationService = null)
    {
        _storePath = Path.Combine(dataDirectory, "profiles.json");
        _performanceService = performanceService;
        _notificationService = notificationService;
        SeedBuiltInProfiles();
        LoadCustomProfiles();
    }

    public IReadOnlyList<SmartProfileDefinition> GetAllProfiles()
    {
        lock (_gate) return _profiles.Values.OrderByDescending(p => p.IsBuiltIn).ThenBy(p => p.NameEn).ToList();
    }

    public SmartProfileDefinition SaveProfile(SmartProfileDefinition profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Id))
            profile.Id = "custom-" + Guid.NewGuid().ToString("N")[..8];
        if (string.IsNullOrWhiteSpace(profile.NameEn)) profile.NameEn = profile.Id;
        if (string.IsNullOrWhiteSpace(profile.NameTr)) profile.NameTr = profile.NameEn;
        lock (_gate)
        {
            _profiles[profile.Id] = profile;
            AtomicJsonStore.SaveAtomic(_storePath, _profiles.Values.ToList());
        }
        return profile;
    }

    public bool DeleteCustomProfile(string profileId)
    {
        lock (_gate)
        {
            if (!_profiles.TryGetValue(profileId, out var existing) || existing.IsBuiltIn)
                return false;
            bool removed = _profiles.Remove(profileId);
            if (removed)
            {
                if (string.Equals(_activeProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                    _activeProfileId = "desktop";
                AtomicJsonStore.SaveAtomic(_storePath, _profiles.Values.ToList());
            }
            return removed;
        }
    }

    public bool ActivateManual(string profileId)
    {
        SmartProfileDefinition target;
        lock (_gate)
        {
            if (!_profiles.TryGetValue(profileId, out target!)) return false;
            _activeProfileId = target.Id;
            _isManualOverride = true;
            _previousAutoProfileId = null;
        }
        ApplyProfileSideEffects(target);
        ProfileChanged?.Invoke(target, true);
        return true;
    }

    public void ClearManualOverride()
    {
        lock (_gate) _isManualOverride = false;
    }

    /// <summary>
    /// Attempts an automatic trigger-driven profile activation.
    /// Respects manual user supremacy and anti-flap debounce.
    /// </summary>
    public bool TryActivateAutomatic(string profileId, DateTime? utcNow = null, bool allowLowerPriorityTransition = false)
    {
        DateTime now = utcNow ?? DateTime.UtcNow;
        SmartProfileDefinition target;
        lock (_gate)
        {
            if (_isManualOverride) return false;
            if (!_profiles.TryGetValue(profileId, out target!)) return false;
            if (string.Equals(_activeProfileId, target.Id, StringComparison.OrdinalIgnoreCase)) return false;
            if (now - _lastAutoSwitchUtc < AutoSwitchDebounce) return false;

            var current = _profiles[_activeProfileId];
            if (!allowLowerPriorityTransition && target.Priority < current.Priority && _previousAutoProfileId is not null)
                return false;

            _previousAutoProfileId ??= _activeProfileId;
            _activeProfileId = target.Id;
            _lastAutoSwitchUtc = now;
        }

        ApplyProfileSideEffects(target);
        ProfileChanged?.Invoke(target, false);
        return true;
    }

    public bool RestoreAfterAutomaticTrigger()
    {
        SmartProfileDefinition restored;
        lock (_gate)
        {
            if (_isManualOverride || string.IsNullOrEmpty(_previousAutoProfileId))
                return false;
            if (!_profiles.TryGetValue(_previousAutoProfileId, out restored!))
                restored = _profiles["desktop"];
            _activeProfileId = restored.Id;
            _previousAutoProfileId = null;
        }
        ApplyProfileSideEffects(restored);
        ProfileChanged?.Invoke(restored, false);
        return true;
    }

    private void ApplyProfileSideEffects(SmartProfileDefinition profile)
    {
        _performanceService?.SetMode(profile.PerformanceMode);
        _performanceService?.SetGamingSuppression(profile.EnableGamingSuppression);
        if (_notificationService is not null)
            _notificationService.FocusFilterActive = profile.FilterLowPriorityNotifications;
    }

    private void SeedBuiltInProfiles()
    {
        SmartProfileDefinition[] defaults =
        [
            new() { Id = "desktop", NameTr = "Varsayılan (Masaüstü)", NameEn = "Default (Desktop)", IsBuiltIn = true, Priority = 10, ThemeId = "pistachio", DynamicCoreMode = "Classic", PerformanceMode = PerformanceMode.Balanced, AnimationStyle = "Balanced" },
            new() { Id = "gaming", NameTr = "Oyun (Gaming)", NameEn = "Gaming", IsBuiltIn = true, Priority = 90, ThemeId = "crimson", DynamicCoreMode = "Minimal", PerformanceMode = PerformanceMode.Eco, EnableGamingSuppression = true, FilterLowPriorityNotifications = true, WorkspaceId = "gaming", AnimationStyle = "Reduced" },
            new() { Id = "developer", NameTr = "Kodlama (Developer)", NameEn = "Coding (Developer)", IsBuiltIn = true, Priority = 50, ThemeId = "obsidian", DynamicCoreMode = "Extended", PerformanceMode = PerformanceMode.Balanced, WorkspaceId = "developer", AnimationStyle = "Snappy" },
            new() { Id = "study", NameTr = "Çalışma (Study)", NameEn = "Study", IsBuiltIn = true, Priority = 60, ThemeId = "glacier", DynamicCoreMode = "Classic", PerformanceMode = PerformanceMode.Balanced, FilterLowPriorityNotifications = true, WorkspaceId = "study", AnimationStyle = "Balanced" },
            new() { Id = "focus", NameTr = "Odak (Focus)", NameEn = "Focus", IsBuiltIn = true, Priority = 75, ThemeId = "deep-ocean", DynamicCoreMode = "Minimal", PerformanceMode = PerformanceMode.Eco, FilterLowPriorityNotifications = true, AnimationStyle = "Reduced" },
            new() { Id = "music", NameTr = "Medya / Müzik", NameEn = "Media / Music", IsBuiltIn = true, Priority = 40, ThemeId = "amethyst", DynamicCoreMode = "Extended", PerformanceMode = PerformanceMode.Smooth, VisualizerPresetId = "builtin-spectrum-bars", AnimationStyle = "Fluid" },
            new() { Id = "minimal", NameTr = "Minimal", NameEn = "Minimal", IsBuiltIn = true, Priority = 25, ThemeId = "monochrome", DynamicCoreMode = "Minimal", PerformanceMode = PerformanceMode.Eco, FilterLowPriorityNotifications = true, AnimationStyle = "Reduced" },
            new() { Id = "night", NameTr = "Gece (Night)", NameEn = "Night", IsBuiltIn = true, Priority = 30, ThemeId = "midnight", DynamicCoreMode = "Minimal", PerformanceMode = PerformanceMode.Eco, AnimationStyle = "Balanced" },
            new() { Id = "cinema", NameTr = "Sinema (Cinema)", NameEn = "Cinema", IsBuiltIn = true, Priority = 80, ThemeId = "obsidian", DynamicCoreMode = "Minimal", PerformanceMode = PerformanceMode.Eco, FilterLowPriorityNotifications = true, AnimationStyle = "Reduced" },
            new() { Id = "custom", NameTr = "Özel (Custom)", NameEn = "Custom", IsBuiltIn = true, Priority = 20, ThemeId = "pistachio", DynamicCoreMode = "Classic", PerformanceMode = PerformanceMode.Balanced, AnimationStyle = "Balanced" }
        ];
        foreach (var p in defaults) _profiles[p.Id] = p;
    }

    private void LoadCustomProfiles()
    {
        var loaded = AtomicJsonStore.LoadWithRecovery<List<SmartProfileDefinition>>(_storePath);
        if (loaded.Value is null) return;
        foreach (var p in loaded.Value)
        {
            if (!string.IsNullOrWhiteSpace(p.Id))
                _profiles[p.Id] = p;
        }
    }

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() => _state = ServiceLifecycleState.Stopped;
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, ActiveSubscriberCount, 0, null, null);
    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}

// ==================== 7. WALLPAPER SERVICE ====================

public enum WallpaperKind
{
    WindowsNative,
    StaticImage,
    Video,
    AnimatedGif,
    Slideshow,
    TimeOfDay,
    DynamicProcedural
}

public sealed class MonitorWallpaperConfig
{
    public string MonitorDevice { get; set; } = string.Empty;
    public WallpaperKind Kind { get; set; } = WallpaperKind.WindowsNative;
    public string SourcePath { get; set; } = string.Empty;
    public string FitMode { get; set; } = "Fill"; // Fill | Fit | Stretch | Center
    public int MaxFps { get; set; } = 30;
    public bool AudioMuted { get; set; } = true; // Strictly muted by default (Section 12)
    public bool EnableSubtleParallax { get; set; }
    public bool UserExplicitlyEnabledLive { get; set; }
    public int SlideshowIntervalSeconds { get; set; } = 60;
    public bool SlideshowShuffle { get; set; }
    public bool EnableWallpaperSync { get; set; }
    public string DynamicSceneId { get; set; } = "AuroraFlow"; // AuroraFlow | SolarHorizon | AmbientParticles | TopographicWave | WeatherAtmosphere
    public bool DynamicUseWeatherCache { get; set; } = true;
    public string DynamicWeatherCity { get; set; } = "İstanbul";
    public bool DynamicPointerInteractive { get; set; } = true;
    public bool DynamicReducedMotionStatic { get; set; } = false;
    public Dictionary<string, string> TimeOfDayPaths { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public MonitorWallpaperConfig Clone() => new()
    {
        MonitorDevice = MonitorDevice,
        Kind = Kind,
        SourcePath = SourcePath,
        FitMode = FitMode,
        MaxFps = MaxFps,
        AudioMuted = AudioMuted,
        EnableSubtleParallax = EnableSubtleParallax,
        UserExplicitlyEnabledLive = UserExplicitlyEnabledLive,
        SlideshowIntervalSeconds = SlideshowIntervalSeconds,
        SlideshowShuffle = SlideshowShuffle,
        EnableWallpaperSync = EnableWallpaperSync,
        DynamicSceneId = DynamicSceneId,
        DynamicUseWeatherCache = DynamicUseWeatherCache,
        DynamicWeatherCity = DynamicWeatherCity,
        DynamicPointerInteractive = DynamicPointerInteractive,
        DynamicReducedMotionStatic = DynamicReducedMotionStatic,
        TimeOfDayPaths = new Dictionary<string, string>(TimeOfDayPaths ?? [], StringComparer.OrdinalIgnoreCase)
    };
}

/// <summary>
/// Centralized Wallpaper Studio service managing per-monitor configs, playback pause on
/// fullscreen/Gaming/screen-off, and preserving the user's native Windows wallpaper (Section 4 & 12).
/// </summary>
public sealed class WallpaperService : IIk4rusService
{
    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly Dictionary<string, MonitorWallpaperConfig> _configs = new(StringComparer.OrdinalIgnoreCase);
    private readonly PerformanceService? _performanceService;
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;

    public string ServiceId => "WallpaperService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => (PlaybackStateChanged?.GetInvocationList().Length ?? 0) + (ConfigChanged?.GetInvocationList().Length ?? 0);
    public long FaultCount => 0;
    public string? LastError => null;
    public bool IsLivePlaybackPaused { get; private set; }

    public event Action<bool>? PlaybackStateChanged;
    public event Action<MonitorWallpaperConfig>? ConfigChanged;

    public WallpaperService(string dataDirectory, PerformanceService? performanceService = null)
    {
        _storePath = Path.Combine(dataDirectory, "wallpapers.json");
        _performanceService = performanceService;
        var loaded = AtomicJsonStore.LoadWithRecovery<List<MonitorWallpaperConfig>>(_storePath);
        if (loaded.Value is not null)
        {
            foreach (var c in loaded.Value)
            {
                if (!string.IsNullOrWhiteSpace(c.MonitorDevice))
                {
                    c.TimeOfDayPaths ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    _configs[c.MonitorDevice] = c;
                }
            }
        }
        if (_performanceService is not null)
        {
            IsLivePlaybackPaused = _performanceService.CurrentPolicy.ShouldPauseWallpaper;
            _performanceService.PolicyChanged += OnPolicyChanged;
        }
    }

    public MonitorWallpaperConfig GetForMonitor(string monitorDevice)
    {
        lock (_gate)
        {
            return _configs.TryGetValue(monitorDevice, out var cfg)
                ? cfg.Clone()
                : new MonitorWallpaperConfig { MonitorDevice = monitorDevice };
        }
    }

    public IReadOnlyList<MonitorWallpaperConfig> GetAllMonitorConfigs()
    {
        lock (_gate)
            return _configs.Values.Select(c => c.Clone()).ToList();
    }

    public void SetMonitorWallpaper(MonitorWallpaperConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.MonitorDevice)) return;
        var copy = config.Clone();
        copy.MaxFps = Math.Clamp(copy.MaxFps <= 0 ? 30 : copy.MaxFps, 10, 60);
        copy.SlideshowIntervalSeconds = Math.Clamp(copy.SlideshowIntervalSeconds <= 0 ? 60 : copy.SlideshowIntervalSeconds, 5, 86400);
        lock (_gate)
        {
            _configs[copy.MonitorDevice] = copy;
            AtomicJsonStore.SaveAtomic(_storePath, _configs.Values.ToList());
        }
        FaultIsolator.RunSafe(ServiceId, () => ConfigChanged?.Invoke(copy.Clone()));
    }

    public void RestoreWindowsNative(string monitorDevice)
    {
        if (string.IsNullOrWhiteSpace(monitorDevice)) return;
        SetMonitorWallpaper(new MonitorWallpaperConfig
        {
            MonitorDevice = monitorDevice,
            Kind = WallpaperKind.WindowsNative,
            AudioMuted = true,
            UserExplicitlyEnabledLive = false
        });
    }

    private void OnPolicyChanged(PerformancePolicySnapshot policy)
    {
        bool pause = policy.ShouldPauseWallpaper;
        if (IsLivePlaybackPaused == pause) return;
        IsLivePlaybackPaused = pause;
        _state = pause ? ServiceLifecycleState.Paused : ServiceLifecycleState.Running;
        FaultIsolator.RunSafe(ServiceId, () => PlaybackStateChanged?.Invoke(pause));
    }

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() { IsLivePlaybackPaused = true; _state = ServiceLifecycleState.Stopped; }
    public void Pause() { IsLivePlaybackPaused = true; _state = ServiceLifecycleState.Paused; }
    public void Resume() { IsLivePlaybackPaused = false; _state = ServiceLifecycleState.Running; }
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, ActiveSubscriberCount, 0, null, null);

    public void Dispose()
    {
        if (_performanceService is not null)
            _performanceService.PolicyChanged -= OnPolicyChanged;
        _state = ServiceLifecycleState.Disposed;
    }
}
