using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Launcher;

// ==================== 1. OPEN WINDOW SWITCHER (READ-ONLY ENUM + SAFE ACTIVATE) ====================

public sealed record OpenWindowItem(nint Hwnd, string Title, string ProcessName, int ProcessId);

public static class Win32OpenWindowService
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int DWMWA_CLOAKED = 14;
    private const int SW_RESTORE = 9;

    public static IReadOnlyList<OpenWindowItem> EnumerateVisibleWindows(int maxCount = 32)
    {
        var list = new List<OpenWindowItem>();
        int currentPid = Environment.ProcessId;

        EnumWindows((hwnd, _) =>
        {
            if (list.Count >= maxCount) return false;
            if (!IsWindowVisible(hwnd)) return true;

            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            if ((exStyle & WS_EX_TOOLWINDOW) != 0) return true;

            int len = GetWindowTextLength(hwnd);
            if (len <= 0) return true;

            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            var sb = new StringBuilder(len + 1);
            GetWindowText(hwnd, sb, sb.Capacity);
            string title = sb.ToString().Trim();
            if (string.IsNullOrEmpty(title) || title.Equals("Program Manager", StringComparison.OrdinalIgnoreCase))
                return true;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || (int)pid == currentPid) return true;

            string procName = string.Empty;
            try { procName = Process.GetProcessById((int)pid).ProcessName; }
            catch { }

            list.Add(new OpenWindowItem(hwnd, title, procName, (int)pid));
            return true;
        }, IntPtr.Zero);

        return list;
    }

    public static bool SwitchToWindow(nint hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd)) return false;
        if (IsIconic(hwnd)) ShowWindowAsync(hwnd, SW_RESTORE);
        return SetForegroundWindow(hwnd);
    }
}

// ==================== 2. CURRENCY CONVERTER (PRIVACY-FIRST OPT-IN LIVE + SOURCE & TIMESTAMP) ====================

public sealed record CurrencyConversionResult(
    double SourceAmount,
    string SourceCurrency,
    double TargetAmount,
    string TargetCurrency,
    double Rate,
    string SourceAttribution,
    DateTime UpdatedUtc,
    bool IsOfflineCache)
{
    public string FormattedExpression =>
        $"{SourceAmount.ToString("N2", CultureInfo.InvariantCulture)} {SourceCurrency} = {TargetAmount.ToString("N2", CultureInfo.InvariantCulture)} {TargetCurrency}";

    public string CopyValue => TargetAmount.ToString("F2", CultureInfo.InvariantCulture);

    public string MetadataLine =>
        $"{SourceAttribution} · {(IsOfflineCache ? "Önbellek/Çevrimdışı" : "Güncel")} · {UpdatedUtc.ToLocalTime():yyyy-MM-dd HH:mm}";
}

public sealed class CurrencyRateCacheSnapshot
{
    public string Source { get; set; } = "Local Reference Cache (Offline)";
    public DateTime UpdatedUtc { get; set; } = new(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);
    public bool IsLiveFetched { get; set; }
    // Rates relative to 1 EUR
    public Dictionary<string, double> RatesPerEur { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EUR"] = 1.0,
        ["USD"] = 1.08,
        ["TRY"] = 38.50,
        ["GBP"] = 0.85,
        ["JPY"] = 164.0,
        ["CHF"] = 0.94,
        ["CAD"] = 1.49,
        ["AUD"] = 1.65
    };
}

/// <summary>
/// Deterministic currency converter for Command Space 3.0 (e.g., "150 eur try", "50 usd to gbp").
/// Respects privacy-first NetworkEnabled opt-in; ALWAYS displays explicit data source and update timestamp (Section 11).
/// </summary>
public sealed class CurrencyConversionService
{
    private static readonly Regex QueryRegex = new(
        @"^(?<amount>\d+(?:[.,]\d+)?)\s*(?<from>[A-Za-z]{3})\s*(?:to|in|->|=>)?\s*(?<to>[A-Za-z]{3})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly string? _cachePath;
    private CurrencyRateCacheSnapshot _cache;

    public bool NetworkEnabled { get; set; } = false; // Privacy-first default

    public CurrencyConversionService(string? dataDirectory = null)
    {
        _cachePath = string.IsNullOrWhiteSpace(dataDirectory) ? null : Path.Combine(dataDirectory, "currency_rates.json");
        var loaded = _cachePath is not null ? AtomicJsonStore.LoadWithRecovery<CurrencyRateCacheSnapshot>(_cachePath) : default;
        _cache = loaded?.Value ?? new CurrencyRateCacheSnapshot();
    }

    public bool TryConvert(string rawQuery, out CurrencyConversionResult? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(rawQuery)) return false;

        var m = QueryRegex.Match(rawQuery.Trim());
        if (!m.Success) return false;

        string amtStr = m.Groups["amount"].Value.Replace(',', '.');
        if (!double.TryParse(amtStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double amount) || amount < 0)
            return false;

        string from = m.Groups["from"].Value.ToUpperInvariant();
        string to = m.Groups["to"].Value.ToUpperInvariant();
        if (from == to) return false;

        if (!_cache.RatesPerEur.TryGetValue(from, out double fromPerEur) ||
            !_cache.RatesPerEur.TryGetValue(to, out double toPerEur) ||
            fromPerEur <= 0)
            return false;

        double rate = toPerEur / fromPerEur;
        double converted = amount * rate;

        result = new CurrencyConversionResult(
            amount, from, converted, to, rate,
            _cache.Source, _cache.UpdatedUtc, IsOfflineCache: !_cache.IsLiveFetched);
        return true;
    }

    public async Task<bool> RefreshLiveRatesAsync(HttpClient? client = null, CancellationToken ct = default)
    {
        if (!NetworkEnabled) return false;
        try
        {
            using var owned = client is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(6) } : null;
            var http = client ?? owned!;
            string json = await http.GetStringAsync("https://api.frankfurter.app/latest?from=EUR", ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("rates", out var rates)) return false;

            var dict = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["EUR"] = 1.0 };
            foreach (var prop in rates.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Number)
                    dict[prop.Name] = prop.Value.GetDouble();
            }

            _cache = new CurrencyRateCacheSnapshot
            {
                Source = "Frankfurter / ECB",
                UpdatedUtc = DateTime.UtcNow,
                IsLiveFetched = true,
                RatesPerEur = dict
            };
            if (_cachePath is not null) AtomicJsonStore.SaveAtomic(_cachePath, _cache);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void SeedCachedRates(CurrencyRateCacheSnapshot snapshot)
    {
        _cache = snapshot;
        if (_cachePath is not null) AtomicJsonStore.SaveAtomic(_cachePath, _cache);
    }
}

// ==================== 3. DETERMINISTIC DURATION PARSER (timer 10m, pomodoro 45) ====================

public static class CommandDurationParser
{
    private static readonly Regex DurRegex = new(
        @"^(?<val>\d+)\s*(?<unit>s|sn|sec|m|dk|min|h|sa|hr)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool TryParseSeconds(string token, out int totalSeconds)
    {
        totalSeconds = 0;
        if (string.IsNullOrWhiteSpace(token)) return false;
        var m = DurRegex.Match(token.Trim());
        if (!m.Success || !int.TryParse(m.Groups["val"].Value, out int v) || v <= 0) return false;
        string unit = m.Groups["unit"].Value.ToLowerInvariant();
        totalSeconds = unit switch
        {
            "s" or "sn" or "sec" => Math.Clamp(v, 1, 86400),
            "h" or "sa" or "hr" => Math.Clamp(v * 3600, 60, 86400),
            _ => Math.Clamp(v * 60, 60, 86400) // default minutes
        };
        return true;
    }
}

// ==================== 4. SAFE INTERNAL COMMAND SPACE 3.0 ROUTER ====================

/// <summary>
/// Deterministic, zero-shell-execution router connecting Command Space 3.0 `ik4rus://` URIs
/// directly to centralized Ik4rusServiceHub modules (Profiles, Focus, Timers, Tasks, Notes,
/// Widgets, Weather, Calendar, Open Window Switching).
/// </summary>
public static class CommandSpace3Router
{
    public static (bool Handled, bool Success, string Message) TryRouteServiceCommand(
        string uri,
        Ik4rusServiceHub hub,
        Action<string>? addWidgetCallback = null,
        Action<string>? openSettingsTabCallback = null)
    {
        if (string.IsNullOrWhiteSpace(uri) || !uri.StartsWith("ik4rus://", StringComparison.OrdinalIgnoreCase))
            return (false, false, string.Empty);

        string rawPath = uri["ik4rus://".Length..].Trim('/');
        string lower = rawPath.ToLowerInvariant();

        if (lower.StartsWith("profile/", StringComparison.Ordinal))
        {
            string profileId = rawPath["profile/".Length..].Trim();
            bool ok = hub.Profiles.ActivateManual(profileId);
            if (ok)
            {
                var active = hub.Profiles.ActiveProfile;
                hub.SettingsStore.Update(s => s.ActiveProfileId = active.Id);
                hub.Notifications.Publish($"Profil · {active.NameTr}", Shell.DynamicCore.CoreNotificationKind.ProfileSwitched, Shell.DynamicCore.CoreNotificationPriority.High, "CommandSpace");
                return (true, true, $"Profil · {active.NameTr}");
            }
            return (true, false, $"Profil bulunamadı: {profileId}");
        }

        if (lower.StartsWith("focus/start/", StringComparison.Ordinal))
        {
            string rest = rawPath["focus/start/".Length..];
            var segs = rest.Split('/', 2);
            int mins = int.TryParse(segs[0], out int m) ? Math.Clamp(m, 1, 240) : 25;
            string proj = segs.Length > 1 ? Uri.UnescapeDataString(segs[1]) : "Genel";
            hub.FocusOrchestrator.StartWorkSession(new Core.Focus.FocusStartOptions(WorkMinutes: mins, ProjectTag: proj));
            return (true, true, $"Pomodoro · {mins} dk ({proj})");
        }

        if (lower.StartsWith("timer/start/", StringComparison.Ordinal))
        {
            string secStr = rawPath["timer/start/".Length..];
            if (int.TryParse(secStr, out int secs) && secs > 0)
            {
                var tmr = hub.Timers.Create($"Timer {secs}s", Core.Widgets.TimerMode.Countdown, TimeSpan.FromSeconds(secs));
                tmr.Start();
                hub.Notifications.Publish($"Zamanlayıcı · {secs} sn başladı", Shell.DynamicCore.CoreNotificationKind.TimerEvent, Shell.DynamicCore.CoreNotificationPriority.Normal, "CommandSpace");
                return (true, true, $"Zamanlayıcı · {secs} sn");
            }
            return (true, false, "Geçersiz süre");
        }

        if (lower.StartsWith("task/add/", StringComparison.Ordinal))
        {
            string title = Uri.UnescapeDataString(rawPath["task/add/".Length..]).Trim();
            if (string.IsNullOrWhiteSpace(title)) return (true, false, "Boş görev");
            hub.Tasks.AddOrUpdate(new Core.Widgets.TaskItemModel { Title = title, Category = "Command Space" });
            hub.Notifications.Publish($"Görev eklendi · {title}", Shell.DynamicCore.CoreNotificationKind.General, Shell.DynamicCore.CoreNotificationPriority.Normal, "CommandSpace");
            return (true, true, $"Görev · {title}");
        }

        if (lower.StartsWith("task/toggle/", StringComparison.Ordinal))
        {
            string id = Uri.UnescapeDataString(rawPath["task/toggle/".Length..]).Trim();
            bool ok = hub.Tasks.ToggleCompleted(id);
            if (ok)
                hub.Notifications.Publish("Görev durumu güncellendi", Shell.DynamicCore.CoreNotificationKind.General, Shell.DynamicCore.CoreNotificationPriority.Normal, "CommandSpace");
            return (true, ok, ok ? "Görev güncellendi" : "Görev bulunamadı");
        }

        if (lower.StartsWith("note/add/", StringComparison.Ordinal))
        {
            string body = Uri.UnescapeDataString(rawPath["note/add/".Length..]).Trim();
            if (string.IsNullOrWhiteSpace(body)) return (true, false, "Boş not");
            hub.StickyNotes.SaveNote(new Core.Widgets.StickyNoteModel { Title = "Hızlı Not", MarkdownBody = body });
            hub.Notifications.Publish($"Not kaydedildi · {body}", Shell.DynamicCore.CoreNotificationKind.General, Shell.DynamicCore.CoreNotificationPriority.Normal, "CommandSpace");
            return (true, true, $"Not · {body}");
        }

        if (lower.StartsWith("widget/add/", StringComparison.Ordinal))
        {
            string typeId = rawPath["widget/add/".Length..].Trim().ToLowerInvariant();
            if (addWidgetCallback is not null)
            {
                addWidgetCallback(typeId);
                return (true, true, $"Widget · {typeId}");
            }
            var desc = hub.WidgetRegistry.GetAll().FirstOrDefault(d => d.TypeId.Equals(typeId, StringComparison.OrdinalIgnoreCase));
            if (desc is null) return (true, false, $"Bilinmeyen widget: {typeId}");
            var primary = hub.MonitorService.GetPrimaryMonitor();
            hub.WidgetLayout.MutateActiveLayout(layout => layout.Widgets.Add(new WidgetInstanceConfig
            {
                WidgetTypeId = desc.TypeId,
                MonitorDevice = primary.DeviceName,
                X = 64,
                Y = 64,
                Width = desc.DefaultWidthDip,
                Height = desc.DefaultHeightDip
            }));
            return (true, true, $"Widget eklendi · {desc.DisplayNameTr}");
        }

        if (lower.StartsWith("weather/", StringComparison.Ordinal))
        {
            string city = Uri.UnescapeDataString(rawPath["weather/".Length..]).Trim();
            var cached = hub.Weather.GetCached(city);
            string msg = cached is not null
                ? $"{cached.CityName} · {cached.TemperatureC:F1}°C (Nem %{cached.HumidityPercent})"
                : $"{city} · Önbellekte veri yok (Open-Meteo ağ ayarı kapalı)";
            hub.Notifications.Publish(msg, Shell.DynamicCore.CoreNotificationKind.WeatherAlert, Shell.DynamicCore.CoreNotificationPriority.Normal, "CommandSpace");
            return (true, true, msg);
        }

        if (lower == "calendar/today")
        {
            var today = hub.Calendar.GetEventsForDate(DateTime.Today);
            string msg = today.Count == 0
                ? "Takvim · Bugün planlı etkinlik yok"
                : $"Takvim · {today.Count} etkinlik (İlk: {today[0].StartLocal:HH:mm} {today[0].Title})";
            hub.Notifications.Publish(msg, Shell.DynamicCore.CoreNotificationKind.CalendarReminder, Shell.DynamicCore.CoreNotificationPriority.Normal, "CommandSpace");
            return (true, true, msg);
        }

        if (lower.StartsWith("window/switch/", StringComparison.Ordinal))
        {
            if (long.TryParse(rawPath["window/switch/".Length..], out long rawHwnd) && rawHwnd != 0)
            {
                bool ok = Win32OpenWindowService.SwitchToWindow((nint)rawHwnd);
                return (true, ok, ok ? "Pencereye geçildi" : "Pencere artık erişilebilir değil");
            }
            return (true, false, "Geçersiz pencere");
        }

        if (lower is "media/playpause" or "media/play-pause" or "media/next" or "media/prev" or "media/previous")
        {
            bool tr = Localization.LocalizationService.Instance.IsTurkish;
            var cur = hub.Media.Current;
            if (!cur.HasActiveSession)
                return (true, false, tr ? "Aktif medya oturumu yok" : "No active media session");

            if (lower is "media/playpause" or "media/play-pause")
            {
                if (!cur.SupportsAnyPlayPause)
                    return (true, false, tr ? "Medya oynat/duraklat desteklenmiyor" : "Play/Pause not supported");
                _ = hub.Media.TogglePlayPauseAsync();
                return (true, true, tr ? "Medya · Oynat / Duraklat" : "Media · Play / Pause");
            }
            if (lower == "media/next")
            {
                if (!cur.CanNext)
                    return (true, false, tr ? "Sonraki parça desteklenmiyor" : "Next track not supported");
                _ = hub.Media.NextTrackAsync();
                return (true, true, tr ? "Medya · Sonraki Parça" : "Media · Next Track");
            }
            if (!cur.CanPrevious)
                return (true, false, tr ? "Önceki parça desteklenmiyor" : "Previous track not supported");
            _ = hub.Media.PreviousTrackAsync();
            return (true, true, tr ? "Medya · Önceki Parça" : "Media · Previous Track");
        }

        if (lower.StartsWith("settings/", StringComparison.Ordinal) && openSettingsTabCallback is not null)
        {
            openSettingsTabCallback(lower["settings/".Length..]);
            return (true, true, string.Empty);
        }

        return (false, false, string.Empty);
    }
}
