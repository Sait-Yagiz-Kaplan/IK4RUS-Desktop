using System.Diagnostics;
using System.IO;
using IK4RUS.Desktop.Core.ControlCenter;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Shell.DynamicCore;

namespace IK4RUS.Desktop.Core.Notifications;

public enum NotificationHubFilter
{
    All,
    Unread,
    Pinned,
    QuietQueued
}

public sealed class NotificationHubEntry
{
    public string Id { get; set; } = "ntf-" + Guid.NewGuid().ToString("N")[..10];
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string SourceApp { get; set; } = "IK4RUS";
    public CoreNotificationKind Kind { get; set; } = CoreNotificationKind.General;
    public CoreNotificationPriority Priority { get; set; } = CoreNotificationPriority.Normal;
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public bool IsRead { get; set; }
    public bool IsPinned { get; set; }
    public bool IsSilentQueued { get; set; }
    public string? ActionTarget { get; set; }
}

public sealed class NotificationAppPreference
{
    public string SourceApp { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public bool ShowInDynamicCore { get; set; } = true;
    public bool AllowDuringQuietMode { get; set; } = false;
}

public sealed record NotificationHubGroup(
    string SourceApp,
    int TotalCount,
    int UnreadCount,
    IReadOnlyList<NotificationHubEntry> Items);

public sealed record NotificationHubConfig(
    bool Enabled = true,
    bool PersistHistory = true,
    int MaxItems = 200,
    int RetentionDays = 14,
    bool QuietOnGaming = true,
    bool QuietOnFocus = true,
    bool ManualQuietMode = false,
    bool EnableWindowsBridge = false);

/// <summary>
/// Stage 2 Notification Hub service:
/// - Owns local IK4RUS notification history with bounded capacity & time retention (atomic JSON).
/// - Supports search (Turkish diacritics), filter (All/Unread/Pinned/QuietQueued + Kind + SourceApp),
///   grouping by source/app, pin/unpin (survives retention/clear-unpinned), read/unread, remove & clear.
/// - Implements Gaming & Focus Quiet Queue: suppresses Dynamic Core toast interruptions while preserving
///   every notification cleanly in the hub queue with unread/queued badges.
/// - Per-app/source preferences (mute, hub-only vs toast, quiet-mode bypass) persisted locally.
/// - Exposes consent-based official WinRT UserNotificationListener bridge status honestly.
/// - Provides strictly lawful activation fallback (ik4rus://, ms-settings:, or verified existing file/folder reveal).
/// </summary>
public sealed class NotificationHubService : IIk4rusService
{
    private readonly object _gate = new();
    private readonly NotificationService _notificationService;
    private readonly PerformanceService? _performanceService;
    private readonly IWindowsNotificationBridge _windowsBridge;
    private readonly string _historyPath;
    private readonly string _prefsPath;

    private readonly List<NotificationHubEntry> _entries = [];
    private readonly Dictionary<string, NotificationAppPreference> _appPrefs = new(StringComparer.OrdinalIgnoreCase);

    private NotificationHubConfig _config = new();
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;
    private DateTime? _lastActivityUtc;
    private bool _disposed;

    public string ServiceId => "NotificationHubService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => HubChanged?.GetInvocationList().Length ?? 0;
    public long FaultCount => 0;
    public string? LastError => null;

    public event Action? HubChanged;
    public event Action<NotificationHubEntry>? DynamicCoreToastRequested;

    public NotificationHubConfig Config
    {
        get { lock (_gate) return _config; }
    }

    public NotificationHubService(
        NotificationService notificationService,
        string dataDirectory,
        PerformanceService? performanceService = null,
        IWindowsNotificationBridge? windowsBridge = null)
    {
        _notificationService = notificationService;
        _performanceService = performanceService;
        _windowsBridge = windowsBridge ?? new WindowsUserNotificationListenerBridge();
        _historyPath = Path.Combine(dataDirectory, "notification_hub.json");
        _prefsPath = Path.Combine(dataDirectory, "notification_hub_prefs.json");

        LoadFromDisk();
        _notificationService.NotificationPublished += OnNotificationServicePublished;
        _notificationService.NotificationQuietlySuppressed += OnNotificationServiceQuietlySuppressed;
        if (_performanceService is not null)
            _performanceService.PolicyChanged += OnPerformancePolicyChanged;
    }

    public bool IsQuietModeActive
    {
        get
        {
            lock (_gate) return IsQuietModeActiveLocked();
        }
    }

    public int TotalCount
    {
        get { lock (_gate) return _entries.Count; }
    }

    public int UnreadCount
    {
        get { lock (_gate) return _entries.Count(e => !e.IsRead); }
    }

    public int QuietQueuedCount
    {
        get { lock (_gate) return _entries.Count(e => e.IsSilentQueued && !e.IsRead); }
    }

    public WindowsNotificationBridgeStatus GetWindowsBridgeStatus()
    {
        bool optedIn;
        lock (_gate) optedIn = _config.EnableWindowsBridge;
        return _windowsBridge.ProbeStatus(optedIn);
    }

    public Task<WindowsNotificationBridgeStatus> RequestWindowsBridgeConsentAsync(CancellationToken ct = default)
    {
        bool optedIn;
        lock (_gate) optedIn = _config.EnableWindowsBridge;
        return _windowsBridge.RequestConsentAsync(optedIn, ct);
    }

    public void Configure(NotificationHubConfig config)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _config = config with
            {
                MaxItems = Math.Clamp(config.MaxItems, 20, 1000),
                RetentionDays = Math.Clamp(config.RetentionDays, 1, 90)
            };
            PruneRetentionAndCapacityLocked(DateTime.UtcNow);
            if (_config.PersistHistory) SaveHistoryLocked();
        }
        NotifyHubChanged();
    }

    public void SetManualQuietMode(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _config = _config with { ManualQuietMode = enabled };
        }
        NotifyHubChanged();
    }

    /// <summary>
    /// Ingests a notification into the hub, applying per-source preferences, Gaming/Focus/manual Quiet Queue,
    /// retention bounds, and optional Dynamic Core toast delivery.
    /// </summary>
    public NotificationHubEntry? Ingest(
        string message,
        string? title = null,
        string? sourceApp = null,
        CoreNotificationKind kind = CoreNotificationKind.General,
        CoreNotificationPriority priority = CoreNotificationPriority.Normal,
        string? actionTarget = null,
        DateTime? timestampUtc = null,
        bool forceSilentQueue = false)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;

        string normalizedSource = NormalizeSourceName(sourceApp, kind);
        string resolvedTitle = string.IsNullOrWhiteSpace(title) ? normalizedSource : title.Trim();
        DateTime now = timestampUtc ?? DateTime.UtcNow;

        NotificationHubEntry entry;
        bool shouldEmitToast;

        lock (_gate)
        {
            if (_disposed || !_config.Enabled) return null;

            if (!_notificationService.IsKindEnabled(kind))
                return null;

            var pref = GetOrDefaultPreferenceLocked(normalizedSource);
            if (!pref.Enabled)
                return null;

            bool quietActive = forceSilentQueue || IsQuietModeActiveLocked();
            bool suppressedByQuiet = quietActive &&
                                     !pref.AllowDuringQuietMode &&
                                     priority < CoreNotificationPriority.Critical;

            entry = new NotificationHubEntry
            {
                Title = resolvedTitle,
                Message = message.Trim(),
                SourceApp = normalizedSource,
                Kind = kind,
                Priority = priority,
                TimestampUtc = now,
                IsRead = false,
                IsPinned = false,
                IsSilentQueued = suppressedByQuiet,
                ActionTarget = IsLawfulActionTarget(actionTarget) ? actionTarget!.Trim() : null
            };

            _entries.Insert(0, entry);
            PruneRetentionAndCapacityLocked(now);
            if (_config.PersistHistory) SaveHistoryLocked();
            _lastActivityUtc = now;

            shouldEmitToast = pref.ShowInDynamicCore && !suppressedByQuiet;
        }

        if (shouldEmitToast)
        {
            FaultIsolator.RunSafe(ServiceId, () => DynamicCoreToastRequested?.Invoke(entry));
        }
        NotifyHubChanged();
        return entry;
    }

    public IReadOnlyList<NotificationHubEntry> Query(
        string? searchText = null,
        NotificationHubFilter filter = NotificationHubFilter.All,
        string? sourceFilter = null,
        CoreNotificationKind? kindFilter = null)
    {
        string folded = LocalizationService.FoldTurkish((searchText ?? string.Empty).Trim());
        lock (_gate)
        {
            IEnumerable<NotificationHubEntry> seq = _entries;

            seq = filter switch
            {
                NotificationHubFilter.Unread => seq.Where(e => !e.IsRead),
                NotificationHubFilter.Pinned => seq.Where(e => e.IsPinned),
                NotificationHubFilter.QuietQueued => seq.Where(e => e.IsSilentQueued),
                _ => seq
            };

            if (!string.IsNullOrWhiteSpace(sourceFilter))
            {
                seq = seq.Where(e => e.SourceApp.Equals(sourceFilter.Trim(), StringComparison.OrdinalIgnoreCase));
            }

            if (kindFilter.HasValue)
            {
                seq = seq.Where(e => e.Kind == kindFilter.Value);
            }

            if (!string.IsNullOrEmpty(folded))
            {
                seq = seq.Where(e =>
                    LocalizationService.FoldTurkish(e.Title).Contains(folded, StringComparison.Ordinal) ||
                    LocalizationService.FoldTurkish(e.Message).Contains(folded, StringComparison.Ordinal) ||
                    LocalizationService.FoldTurkish(e.SourceApp).Contains(folded, StringComparison.Ordinal));
            }

            return seq
                .OrderByDescending(e => e.IsPinned)
                .ThenByDescending(e => e.TimestampUtc)
                .ToList();
        }
    }

    public IReadOnlyList<NotificationHubGroup> QueryGrouped(
        string? searchText = null,
        NotificationHubFilter filter = NotificationHubFilter.All,
        CoreNotificationKind? kindFilter = null)
    {
        var flat = Query(searchText, filter, sourceFilter: null, kindFilter: kindFilter);
        return flat
            .GroupBy(e => e.SourceApp, StringComparer.OrdinalIgnoreCase)
            .Select(g => new NotificationHubGroup(
                SourceApp: g.First().SourceApp,
                TotalCount: g.Count(),
                UnreadCount: g.Count(x => !x.IsRead),
                Items: g.OrderByDescending(x => x.IsPinned).ThenByDescending(x => x.TimestampUtc).ToList()))
            .OrderByDescending(g => g.Items.Any(x => x.IsPinned))
            .ThenByDescending(g => g.Items[0].TimestampUtc)
            .ToList();
    }

    public IReadOnlyList<string> GetKnownSources()
    {
        lock (_gate)
        {
            return _entries.Select(e => e.SourceApp)
                .Concat(_appPrefs.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public bool MarkRead(string id, bool isRead = true)
    {
        bool changed = false;
        lock (_gate)
        {
            var entry = _entries.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (entry is not null && (entry.IsRead != isRead || (isRead && entry.IsSilentQueued)))
            {
                entry.IsRead = isRead;
                if (isRead) entry.IsSilentQueued = false;
                changed = true;
                if (_config.PersistHistory) SaveHistoryLocked();
            }
        }
        if (changed) NotifyHubChanged();
        return changed;
    }

    public int MarkAllRead()
    {
        int count = 0;
        lock (_gate)
        {
            foreach (var e in _entries)
            {
                if (!e.IsRead || e.IsSilentQueued)
                {
                    e.IsRead = true;
                    e.IsSilentQueued = false;
                    count++;
                }
            }
            if (count > 0 && _config.PersistHistory) SaveHistoryLocked();
        }
        if (count > 0) NotifyHubChanged();
        return count;
    }

    public bool TogglePin(string id)
    {
        bool changed = false;
        lock (_gate)
        {
            var entry = _entries.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
            {
                entry.IsPinned = !entry.IsPinned;
                changed = true;
                if (_config.PersistHistory) SaveHistoryLocked();
            }
        }
        if (changed) NotifyHubChanged();
        return changed;
    }

    public bool Remove(string id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _entries.RemoveAll(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed && _config.PersistHistory) SaveHistoryLocked();
        }
        if (removed) NotifyHubChanged();
        return removed;
    }

    public int ClearAll(bool keepPinned = true)
    {
        int removed;
        lock (_gate)
        {
            removed = keepPinned
                ? _entries.RemoveAll(e => !e.IsPinned)
                : _entries.RemoveAll(_ => true);
            if (removed > 0 && _config.PersistHistory) SaveHistoryLocked();
        }
        if (removed > 0) NotifyHubChanged();
        return removed;
    }

    public int PruneExpired(DateTime? nowUtc = null)
    {
        int removed;
        lock (_gate)
        {
            int before = _entries.Count;
            PruneRetentionAndCapacityLocked(nowUtc ?? DateTime.UtcNow);
            removed = Math.Max(0, before - _entries.Count);
            if (removed > 0 && _config.PersistHistory) SaveHistoryLocked();
        }
        if (removed > 0) NotifyHubChanged();
        return removed;
    }

    public int ReleaseQuietQueue()
    {
        int released = 0;
        lock (_gate)
        {
            foreach (var e in _entries)
            {
                if (e.IsSilentQueued)
                {
                    e.IsSilentQueued = false;
                    released++;
                }
            }
            if (released > 0 && _config.PersistHistory) SaveHistoryLocked();
        }
        if (released > 0) NotifyHubChanged();
        return released;
    }

    public NotificationAppPreference GetSourcePreference(string sourceApp)
    {
        lock (_gate)
        {
            var p = GetOrDefaultPreferenceLocked(sourceApp);
            return new NotificationAppPreference
            {
                SourceApp = p.SourceApp,
                Enabled = p.Enabled,
                ShowInDynamicCore = p.ShowInDynamicCore,
                AllowDuringQuietMode = p.AllowDuringQuietMode
            };
        }
    }

    public IReadOnlyList<NotificationAppPreference> GetAllSourcePreferences()
    {
        lock (_gate)
        {
            var sources = _entries.Select(e => e.SourceApp)
                .Concat(_appPrefs.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return sources.Select(s =>
            {
                var p = GetOrDefaultPreferenceLocked(s);
                return new NotificationAppPreference
                {
                    SourceApp = p.SourceApp,
                    Enabled = p.Enabled,
                    ShowInDynamicCore = p.ShowInDynamicCore,
                    AllowDuringQuietMode = p.AllowDuringQuietMode
                };
            }).ToList();
        }
    }

    public void SetSourcePreference(string sourceApp, bool? enabled = null, bool? showInDynamicCore = null, bool? allowDuringQuietMode = null)
    {
        if (string.IsNullOrWhiteSpace(sourceApp)) return;
        string key = sourceApp.Trim();
        lock (_gate)
        {
            if (!_appPrefs.TryGetValue(key, out var pref))
            {
                pref = new NotificationAppPreference { SourceApp = key };
                _appPrefs[key] = pref;
            }
            if (enabled.HasValue) pref.Enabled = enabled.Value;
            if (showInDynamicCore.HasValue) pref.ShowInDynamicCore = showInDynamicCore.Value;
            if (allowDuringQuietMode.HasValue) pref.AllowDuringQuietMode = allowDuringQuietMode.Value;
            SavePrefsLocked();
        }
        NotifyHubChanged();
    }

    /// <summary>
    /// Lawful activation fallback: only executes allow-listed ik4rus:// internal routes,
    /// allow-listed ms-settings: URIs, or Explorer reveal for verified existing local files/folders.
    /// Never launches arbitrary executables, scripts, or shell commands.
    /// </summary>
    public static bool IsLawfulActionTarget(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return false;
        string t = target.Trim();
        if (t.IndexOfAny(['|', '&', ';', '`', '$', '\r', '\n']) >= 0) return false;
        if (t.StartsWith("ik4rus://", StringComparison.OrdinalIgnoreCase)) return true;
        if (WindowsSettingsDeepLinkResolver.IsSafeWindowsSettingsUri(t)) return true;
        if (Path.IsPathRooted(t)) return true;
        return false;
    }

    public (bool Handled, string Message) TryActivateEntry(
        NotificationHubEntry entry,
        Func<string, (bool Success, string Message)>? internalRouter = null,
        Action<string>? settingsUriOpener = null,
        Func<string, bool>? localPathRevealer = null)
    {
        if (entry is null) return (false, string.Empty);
        MarkRead(entry.Id, isRead: true);

        string? target = entry.ActionTarget;
        if (string.IsNullOrWhiteSpace(target) || !IsLawfulActionTarget(target))
            return (false, LocalizationService.Instance.IsTurkish ? "Bu bildirim için bağlı eylem yok" : "No linked action for this notification");

        string t = target.Trim();
        if (t.StartsWith("ik4rus://", StringComparison.OrdinalIgnoreCase))
        {
            if (internalRouter is not null)
            {
                var (ok, msg) = internalRouter(t);
                return (ok, msg);
            }
            return (false, "Router unavailable");
        }

        if (WindowsSettingsDeepLinkResolver.IsSafeWindowsSettingsUri(t))
        {
            (settingsUriOpener ?? SystemQuickControlsService.OpenWindowsSettingsUri)(t);
            return (true, t);
        }

        if (Path.IsPathRooted(t) && (File.Exists(t) || Directory.Exists(t)))
        {
            if (localPathRevealer is not null)
                return (localPathRevealer(t), t);

            try
            {
                string full = Path.GetFullPath(t);
                var psi = new ProcessStartInfo { FileName = "explorer.exe", UseShellExecute = false };
                psi.ArgumentList.Add(File.Exists(full) ? $"/select,{full}" : full);
                Process.Start(psi);
                return (true, full);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        return (false, LocalizationService.Instance.IsTurkish ? "Hedef dosya artık mevcut değil" : "Target path no longer exists");
    }

    private void OnNotificationServicePublished(Ik4rusNotificationItem item)
    {
        string? action = InferDefaultActionTarget(item.Kind, item.SourceModule);
        Ingest(
            message: item.Message,
            title: ResolveDefaultTitle(item.Kind, item.SourceModule),
            sourceApp: NormalizeSourceName(item.SourceModule, item.Kind),
            kind: item.Kind,
            priority: item.Priority,
            actionTarget: action,
            timestampUtc: item.TimestampUtc);
    }

    private void OnNotificationServiceQuietlySuppressed(Ik4rusNotificationItem item)
    {
        string? action = InferDefaultActionTarget(item.Kind, item.SourceModule);
        Ingest(
            message: item.Message,
            title: ResolveDefaultTitle(item.Kind, item.SourceModule),
            sourceApp: NormalizeSourceName(item.SourceModule, item.Kind),
            kind: item.Kind,
            priority: item.Priority,
            actionTarget: action,
            timestampUtc: item.TimestampUtc,
            forceSilentQueue: true);
    }

    private void OnPerformancePolicyChanged(PerformancePolicySnapshot _)
    {
        NotifyHubChanged();
    }

    private bool IsQuietModeActiveLocked()
    {
        if (_config.ManualQuietMode) return true;
        if (_config.QuietOnFocus && _notificationService.FocusFilterActive) return true;
        if (_config.QuietOnGaming && (_performanceService?.CurrentPolicy.IsGamingSuppressionActive ?? false)) return true;
        return false;
    }

    private NotificationAppPreference GetOrDefaultPreferenceLocked(string sourceApp)
    {
        if (_appPrefs.TryGetValue(sourceApp, out var pref)) return pref;
        return new NotificationAppPreference { SourceApp = sourceApp, Enabled = true, ShowInDynamicCore = true, AllowDuringQuietMode = false };
    }

    private void PruneRetentionAndCapacityLocked(DateTime nowUtc)
    {
        DateTime cutoff = nowUtc.AddDays(-Math.Clamp(_config.RetentionDays, 1, 90));
        // Pinned notifications are explicitly preserved by user until unpinned/cleared
        _entries.RemoveAll(e => !e.IsPinned && e.TimestampUtc < cutoff);

        int max = Math.Clamp(_config.MaxItems, 20, 1000);
        while (_entries.Count > max)
        {
            int removeIdx = _entries.FindLastIndex(e => !e.IsPinned);
            if (removeIdx < 0) break;
            _entries.RemoveAt(removeIdx);
        }
    }

    private static string NormalizeSourceName(string? sourceModule, CoreNotificationKind kind)
    {
        if (!string.IsNullOrWhiteSpace(sourceModule))
        {
            string s = sourceModule.Trim();
            if (s.EndsWith("Service", StringComparison.OrdinalIgnoreCase) && s.Length > 7)
                s = s[..^7];
            return s switch
            {
                "DownloadManager" => "Downloads",
                "AudioFocus" => "Audio Focus",
                "Calendar" => "Calendar",
                "Profile" or "ProfileAutomation" => "Profiles",
                "Focus" or "FocusOrchestrator" => "Focus",
                "LyricsEngine" => "Lyrics",
                _ => s
            };
        }

        return kind switch
        {
            CoreNotificationKind.DownloadProgress => "Downloads",
            CoreNotificationKind.CalendarReminder => "Calendar",
            CoreNotificationKind.PomodoroEvent or CoreNotificationKind.TimerEvent or CoreNotificationKind.CountdownEvent => "Focus",
            CoreNotificationKind.AudioDeviceChanged or CoreNotificationKind.VolumeChanged or CoreNotificationKind.MicrophoneToggled => "Audio",
            CoreNotificationKind.BluetoothChanged => "Bluetooth",
            CoreNotificationKind.ProfileSwitched => "Profiles",
            CoreNotificationKind.WorkspaceActivated => "Workspaces",
            CoreNotificationKind.ShelfItemAdded => "File Shelf",
            CoreNotificationKind.ThemeChanged => "Themes",
            CoreNotificationKind.TrackChanged => "Media",
            CoreNotificationKind.WeatherAlert => "Weather",
            _ => "IK4RUS"
        };
    }

    private static string ResolveDefaultTitle(CoreNotificationKind kind, string? sourceModule) =>
        NormalizeSourceName(sourceModule, kind);

    private static string? InferDefaultActionTarget(CoreNotificationKind kind, string? sourceModule) =>
        kind switch
        {
            CoreNotificationKind.DownloadProgress => "ik4rus://downloads",
            CoreNotificationKind.ShelfItemAdded => "ik4rus://shelf",
            CoreNotificationKind.WorkspaceActivated => "ik4rus://workspaces",
            CoreNotificationKind.ThemeChanged => "ik4rus://settings/themes",
            CoreNotificationKind.AudioDeviceChanged => "ik4rus://control-center",
            CoreNotificationKind.BluetoothChanged => "ms-settings:bluetooth",
            _ => sourceModule is not null && sourceModule.Contains("AudioFocus", StringComparison.OrdinalIgnoreCase)
                ? "ik4rus://control-center"
                : null
        };

    private void LoadFromDisk()
    {
        var loadedEntries = AtomicJsonStore.LoadWithRecovery<List<NotificationHubEntry>>(_historyPath);
        if (loadedEntries.Value is not null)
        {
            _entries.Clear();
            _entries.AddRange(loadedEntries.Value);
            PruneRetentionAndCapacityLocked(DateTime.UtcNow);
        }

        var loadedPrefs = AtomicJsonStore.LoadWithRecovery<List<NotificationAppPreference>>(_prefsPath);
        if (loadedPrefs.Value is not null)
        {
            _appPrefs.Clear();
            foreach (var p in loadedPrefs.Value)
            {
                if (!string.IsNullOrWhiteSpace(p.SourceApp))
                    _appPrefs[p.SourceApp.Trim()] = p;
            }
        }
    }

    private void SaveHistoryLocked() => AtomicJsonStore.SaveAtomic(_historyPath, _entries);

    private void SavePrefsLocked() => AtomicJsonStore.SaveAtomic(_prefsPath, _appPrefs.Values.ToList());

    private void NotifyHubChanged() => FaultIsolator.RunSafe(ServiceId, () => HubChanged?.Invoke());

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() => _state = ServiceLifecycleState.Stopped;
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, _lastActivityUtc);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _state = ServiceLifecycleState.Disposed;
        }
        _notificationService.NotificationPublished -= OnNotificationServicePublished;
        _notificationService.NotificationQuietlySuppressed -= OnNotificationServiceQuietlySuppressed;
        if (_performanceService is not null)
            _performanceService.PolicyChanged -= OnPerformancePolicyChanged;
    }
}
