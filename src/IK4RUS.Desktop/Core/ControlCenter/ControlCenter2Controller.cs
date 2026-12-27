using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Core.ControlCenter;

public sealed record ControlCenterQuickActionDescriptor(
    string Id,
    string TitleTr,
    string TitleEn,
    string IconKey,
    string? FallbackSettingsUri,
    bool IsVisible = true,
    bool IsActive = false,
    string Subtitle = "");

public sealed record ControlCenterStateSnapshot(
    string ActiveProfileId,
    string ActiveProfileName,
    string ActiveThemeId,
    string ActiveThemeName,
    PerformanceMode PerformanceMode,
    bool WidgetsVisible,
    bool CanvasEditMode,
    bool PomodoroRunning,
    string PomodoroStatusText,
    IReadOnlyList<ControlCenterQuickActionDescriptor> VisibleQuickActions,
    IReadOnlyList<ControlCenterQuickActionDescriptor> AllQuickActions);

/// <summary>
/// Strict allow-listed Windows Settings deep-link resolver for OS toggles not exposed natively
/// to standard unprivileged user processes (Section 14 / REQ-14-02).
/// Never launches arbitrary executables or non-ms-settings URIs.
/// </summary>
public static class WindowsSettingsDeepLinkResolver
{
    private static readonly Dictionary<string, string> KnownDeepLinks = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bluetooth"] = "ms-settings:bluetooth",
        ["network"] = "ms-settings:network",
        ["wifi"] = "ms-settings:network-wifi",
        ["ethernet"] = "ms-settings:network-ethernet",
        ["sound"] = "ms-settings:sound",
        ["display"] = "ms-settings:display",
        ["brightness"] = "ms-settings:display",
        ["nightlight"] = "ms-settings:nightlight",
        ["power"] = "ms-settings:powersleep",
        ["notifications"] = "ms-settings:notifications",
        ["personalization"] = "ms-settings:personalization"
    };

    public static string? ResolveUri(string featureKey)
    {
        if (string.IsNullOrWhiteSpace(featureKey)) return null;
        return KnownDeepLinks.TryGetValue(featureKey.Trim(), out string? uri) ? uri : null;
    }

    public static bool IsSafeWindowsSettingsUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return false;
        string trimmed = uri.Trim();
        if (!trimmed.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
            return false;
        if (trimmed.Length > 80) return false;
        for (int i = "ms-settings:".Length; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_'))
                return false;
        }
        return true;
    }
}

/// <summary>
/// Headless Control Center 2.0 coordinator (Section 14 / REQ-14-01 & REQ-14-02):
/// Manages reorderable & hideable quick actions, active profile, theme switch,
/// widget visibility, Desktop Canvas Edit Mode, Pomodoro quick start/pause,
/// Performance mode switching, and safe Windows Settings deep-links.
/// </summary>
public sealed class ControlCenter2Controller
{
    public const string ActionBluetooth = "bluetooth";
    public const string ActionNetwork = "network";
    public const string ActionWidgets = "widgets";
    public const string ActionCanvasEdit = "canvas_edit";
    public const string ActionPomodoro = "pomodoro";
    public const string ActionGaming = "gaming";
    public const string ActionDisplay = "display";
    public const string ActionSound = "sound";
    public const string ActionAppearance = "appearance";
    public const string ActionAudioFocus = "audio_focus";
    public const string ActionNotifications = "notifications_hub";

    public static readonly IReadOnlyList<ControlCenterQuickActionDescriptor> DefaultCatalog =
    [
        new(ActionWidgets, "Widgetlar", "Widgets", "IconWorkspace", null),
        new(ActionCanvasEdit, "Düzenle", "Edit Canvas", "IconWrench", null),
        new(ActionPomodoro, "Pomodoro", "Pomodoro", "IconSpark", null),
        new(ActionGaming, "Oyun Modu", "Gaming Mode", "IconGaming", null),
        new(ActionAudioFocus, "Ses Odağı", "Audio Focus", "IconAudioFocus", null),
        new(ActionNotifications, "Bildirimler", "Notifications", "IconBell", null),
        new(ActionBluetooth, "Bluetooth", "Bluetooth", "IconBluetooth", "ms-settings:bluetooth"),
        new(ActionNetwork, "Ağ", "Network", "IconNetwork", "ms-settings:network"),
        new(ActionDisplay, "Ekran", "Display", "IconMonitor", "ms-settings:display"),
        new(ActionSound, "Ses Ayarı", "Sound", "IconSpeaker", "ms-settings:sound"),
        new(ActionAppearance, "Görünüm", "Appearance", "IconEye", null)
    ];

    private string? _preGamingProfileId;

    private readonly Ik4rusServiceHub _hub;
    private readonly SettingsStore _settings;
    private readonly List<string> _order = [];
    private readonly HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase);

    public Func<bool>? ToggleWidgetsVisibilityCallback { get; set; }
    public Func<bool>? GetWidgetsVisibilityCallback { get; set; }
    public Action? ToggleCanvasEditCallback { get; set; }
    public Action<string>? OpenSettingsUriCallback { get; set; }
    public Action? OpenAppearanceSettingsCallback { get; set; }
    public Action? ToggleAudioFocusCallback { get; set; }
    public Action? OpenNotificationHubCallback { get; set; }

    public event Action? QuickActionsChanged;

    public ControlCenter2Controller(Ik4rusServiceHub hub, SettingsStore settings)
    {
        _hub = hub;
        _settings = settings;
        LoadCustomizationFromSettings();
    }

    public void LoadCustomizationFromSettings()
    {
        _order.Clear();
        _hidden.Clear();

        var knownIds = DefaultCatalog.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_settings.Current.ControlCenterQuickActionOrder is { Count: > 0 } savedOrder)
        {
            foreach (string id in savedOrder)
            {
                if (knownIds.Contains(id) && !_order.Contains(id, StringComparer.OrdinalIgnoreCase))
                    _order.Add(id);
            }
        }

        foreach (var item in DefaultCatalog)
        {
            if (!_order.Contains(item.Id, StringComparer.OrdinalIgnoreCase))
                _order.Add(item.Id);
        }

        if (_settings.Current.ControlCenterHiddenQuickActions is { Count: > 0 } savedHidden)
        {
            foreach (string id in savedHidden)
            {
                if (knownIds.Contains(id))
                    _hidden.Add(id);
            }
        }
    }

    private bool IsFocusRunning => _hub.Focus.CurrentState.Phase != FocusPhaseKind.Idle && !_hub.Focus.CurrentState.IsPaused;

    public IReadOnlyList<ControlCenterQuickActionDescriptor> GetOrderedActions(bool includeHidden, bool isTurkish = true)
    {
        bool widgetsVisible = GetWidgetsVisibilityCallback?.Invoke() ?? _settings.Current.DesktopWidgetsVisible;
        bool editMode = _hub.WidgetHost.IsEditMode;
        bool focusRunning = IsFocusRunning;
        var rem = _hub.Focus.GetRemaining();

        var result = new List<ControlCenterQuickActionDescriptor>(_order.Count);
        foreach (string id in _order)
        {
            var meta = DefaultCatalog.FirstOrDefault(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (meta is null) continue;
            bool visible = !_hidden.Contains(id);
            if (!includeHidden && !visible) continue;

            bool gamingActive = _hub.Performance.CurrentPolicy.IsGamingSuppressionActive ||
                                _hub.Profiles.ActiveProfile.Id.Equals("gaming", StringComparison.OrdinalIgnoreCase);
            var afStatus = _hub.TryGetAudioFocusStatus();
            int afPct = _hub.TryGetAudioFocusConfig()?.DuckReductionPercent ?? _settings.Current.AudioFocusDuckReductionPercent;
            bool afEnabled = afStatus?.IsEnabled ?? _settings.Current.EnableAudioFocus;
            bool afDucking = afStatus?.IsDuckingActive ?? false;
            int unreadNotifs = _hub.NotificationHubUnreadCount;
            bool quietNotifs = _hub.NotificationHubQuietActive;

            bool active = id switch
            {
                ActionWidgets => widgetsVisible,
                ActionCanvasEdit => editMode,
                ActionPomodoro => focusRunning,
                ActionGaming => gamingActive,
                ActionAudioFocus => afDucking,
                ActionNotifications => unreadNotifs > 0 || quietNotifs,
                _ => false
            };

            string subtitle = id switch
            {
                ActionWidgets => widgetsVisible ? (isTurkish ? "Açık" : "On") : (isTurkish ? "Gizli" : "Hidden"),
                ActionCanvasEdit => editMode ? (isTurkish ? "Aktif" : "Active") : (isTurkish ? "Kapalı" : "Off"),
                ActionPomodoro => focusRunning
                    ? $"{(int)rem.TotalMinutes:D2}:{rem.Seconds:D2}"
                    : (isTurkish ? "Başlat" : "Start"),
                ActionGaming => gamingActive ? (isTurkish ? "Aktif" : "On") : (isTurkish ? "Kapalı" : "Off"),
                ActionAudioFocus => afDucking
                    ? $"-{afPct}%"
                    : (afEnabled ? (isTurkish ? "Hazır" : "Armed") : (isTurkish ? "Kapalı" : "Off")),
                ActionNotifications => quietNotifs
                    ? (isTurkish ? $"Sessiz ({unreadNotifs})" : $"Quiet ({unreadNotifs})")
                    : (unreadNotifs > 0 ? $"{unreadNotifs}" : (isTurkish ? "Temiz" : "Clear")),
                _ => string.Empty
            };

            result.Add(meta with { IsVisible = visible, IsActive = active, Subtitle = subtitle });
        }

        return result;
    }

    public bool MoveQuickAction(string actionId, int delta)
    {
        int idx = _order.FindIndex(id => id.Equals(actionId, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return false;
        int target = Math.Clamp(idx + delta, 0, _order.Count - 1);
        if (target == idx) return false;

        string item = _order[idx];
        _order.RemoveAt(idx);
        _order.Insert(target, item);
        PersistCustomization();
        return true;
    }

    public bool ReorderQuickAction(string actionId, int newIndex)
    {
        int idx = _order.FindIndex(id => id.Equals(actionId, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return false;
        int clamped = Math.Clamp(newIndex, 0, _order.Count - 1);
        if (clamped == idx) return false;

        string item = _order[idx];
        _order.RemoveAt(idx);
        _order.Insert(clamped, item);
        PersistCustomization();
        return true;
    }

    public bool SetQuickActionHidden(string actionId, bool hidden)
    {
        if (!_order.Contains(actionId, StringComparer.OrdinalIgnoreCase))
            return false;

        // Keep at least 1 quick action visible so the user never ends up with an empty deck
        if (hidden && _order.Count - _hidden.Count <= 1 && !_hidden.Contains(actionId))
            return false;

        bool changed = hidden ? _hidden.Add(actionId) : _hidden.Remove(actionId);
        if (changed) PersistCustomization();
        return changed;
    }

    public void ResetQuickActionsToDefault()
    {
        _order.Clear();
        _order.AddRange(DefaultCatalog.Select(c => c.Id));
        _hidden.Clear();
        PersistCustomization();
    }

    public bool SelectProfile(string profileId)
    {
        return _hub.Profiles.ActivateManual(profileId);
    }

    public bool SelectTheme(string themeId, bool persist = true)
    {
        var theme = BuiltInThemes.FindById(themeId) ?? _hub.ThemeManager.Repository.FindById(themeId);
        if (theme is null) return false;
        if (persist)
            _settings.Update(s => s.SelectedThemeId = theme.Id);
        return true;
    }

    public void SetPerformanceMode(PerformanceMode mode)
    {
        _hub.Performance.SetMode(mode);
        _settings.Update(s => s.PerformanceProfile = mode.ToString());
    }

    public bool ToggleWidgetsVisibility()
    {
        bool newState;
        if (ToggleWidgetsVisibilityCallback is not null)
        {
            newState = ToggleWidgetsVisibilityCallback();
        }
        else
        {
            newState = !_settings.Current.DesktopWidgetsVisible;
        }
        _settings.Update(s => s.DesktopWidgetsVisible = newState);
        QuickActionsChanged?.Invoke();
        return newState;
    }

    public void ToggleCanvasEditMode()
    {
        if (ToggleCanvasEditCallback is not null)
            ToggleCanvasEditCallback();
        else
            _hub.WidgetHost.SetEditMode(!_hub.WidgetHost.IsEditMode);
        QuickActionsChanged?.Invoke();
    }

    public bool TogglePomodoro()
    {
        if (IsFocusRunning)
        {
            _hub.Focus.PauseSession();
            QuickActionsChanged?.Invoke();
            return false;
        }

        int mins = Math.Clamp(_settings.Current.FocusDefaultWorkMinutes, 5, 180);
        _hub.FocusOrchestrator.StartWorkSession(new Core.Focus.FocusStartOptions(
            WorkMinutes: mins,
            ProjectTag: "Quick Focus",
            FilterNotifications: _settings.Current.FocusFilterNotifications,
            RestorePriorProfileOnEnd: _settings.Current.FocusRestorePriorProfile));
        QuickActionsChanged?.Invoke();
        return true;
    }

    public bool ToggleGamingMode()
    {
        bool currentlyGaming = _hub.Performance.CurrentPolicy.IsGamingSuppressionActive ||
                               _hub.Profiles.ActiveProfile.Id.Equals("gaming", StringComparison.OrdinalIgnoreCase);
        if (!currentlyGaming)
        {
            _preGamingProfileId = _hub.Profiles.ActiveProfile.Id;
            _hub.Profiles.ActivateManual("gaming");
            QuickActionsChanged?.Invoke();
            return true;
        }
        else
        {
            string restore = !string.IsNullOrWhiteSpace(_preGamingProfileId) && !_preGamingProfileId.Equals("gaming", StringComparison.OrdinalIgnoreCase)
                ? _preGamingProfileId
                : "desktop";
            _hub.Profiles.ActivateManual(restore);
            _preGamingProfileId = null;
            QuickActionsChanged?.Invoke();
            return false;
        }
    }

    public (bool Handled, string StatusMessage) ExecuteQuickAction(string actionId, bool isTurkish = true)
    {
        switch (actionId.ToLowerInvariant())
        {
            case ActionGaming:
                bool gamingOn = ToggleGamingMode();
                return (true, gamingOn
                    ? (isTurkish ? "Oyun Modu etkinleştirildi (animasyon & widget duraklatıldı)" : "Gaming Mode enabled (animations & widgets paused)")
                    : (isTurkish ? "Oyun Modu kapatıldı · Önceki profil geri yüklendi" : "Gaming Mode off · Prior profile restored"));

            case ActionWidgets:
                bool vis = ToggleWidgetsVisibility();
                return (true, vis
                    ? (isTurkish ? "Masaüstü widget'ları gösteriliyor" : "Desktop widgets visible")
                    : (isTurkish ? "Masaüstü widget'ları gizlendi" : "Desktop widgets hidden"));

            case ActionCanvasEdit:
                ToggleCanvasEditMode();
                return (true, _hub.WidgetHost.IsEditMode
                    ? (isTurkish ? "Desktop Canvas düzenleme modu açıldı" : "Desktop Canvas edit mode enabled")
                    : (isTurkish ? "Desktop Canvas düzenleme modu kapatıldı" : "Desktop Canvas edit mode closed"));

            case ActionPomodoro:
                bool running = TogglePomodoro();
                return (true, running
                    ? (isTurkish ? "Pomodoro oturumu başlatıldı" : "Pomodoro session started")
                    : (isTurkish ? "Pomodoro duraklatıldı" : "Pomodoro paused"));

            case ActionAppearance:
                OpenAppearanceSettingsCallback?.Invoke();
                return (true, isTurkish ? "Görünüm ayarları açıldı" : "Appearance settings opened");

            case ActionAudioFocus:
                if (ToggleAudioFocusCallback is not null)
                {
                    ToggleAudioFocusCallback();
                }
                else
                {
                    if (!_hub.AudioFocus.Config.Enabled)
                    {
                        _settings.Update(st => st.EnableAudioFocus = true);
                        _hub.AudioFocus.Configure(_hub.AudioFocus.Config with { Enabled = true });
                    }
                    _hub.AudioFocus.ToggleManualDucking();
                }
                QuickActionsChanged?.Invoke();
                var afAfter = _hub.AudioFocus.GetStatus();
                return (true, afAfter.IsDuckingActive
                    ? (isTurkish ? $"Ses Odağı · -{_hub.AudioFocus.Config.DuckReductionPercent}%" : $"Audio Focus · -{_hub.AudioFocus.Config.DuckReductionPercent}%")
                    : (isTurkish ? "Ses Odağı · Normal sesler" : "Audio Focus · Restored"));

            case ActionNotifications:
                OpenNotificationHubCallback?.Invoke();
                return (true, isTurkish ? "Bildirim Merkezi açıldı" : "Notification Hub opened");

            default:
                string? uri = WindowsSettingsDeepLinkResolver.ResolveUri(actionId);
                if (uri is not null && WindowsSettingsDeepLinkResolver.IsSafeWindowsSettingsUri(uri))
                {
                    OpenSettingsUriCallback?.Invoke(uri);
                    return (true, isTurkish ? $"Windows Ayarları açıldı ({uri})" : $"Opened Windows Settings ({uri})");
                }
                return (false, isTurkish ? "Desteklenmeyen hızlı işlem" : "Unsupported quick action");
        }
    }

    public ControlCenterStateSnapshot CaptureSnapshot(bool isTurkish = true)
    {
        var activeProfile = _hub.Profiles.ActiveProfile;
        var theme = BuiltInThemes.FindById(_settings.Current.SelectedThemeId) ?? BuiltInThemes.Default;
        bool widgetsVisible = GetWidgetsVisibilityCallback?.Invoke() ?? _settings.Current.DesktopWidgetsVisible;
        bool pomodoroRunning = IsFocusRunning;
        var rem = _hub.Focus.GetRemaining();
        string pomText = pomodoroRunning
            ? $"{(int)rem.TotalMinutes:D2}:{rem.Seconds:D2}"
            : (isTurkish ? "Hazır" : "Ready");

        return new ControlCenterStateSnapshot(
            ActiveProfileId: activeProfile.Id,
            ActiveProfileName: isTurkish ? activeProfile.NameTr : activeProfile.NameEn,
            ActiveThemeId: theme.Id,
            ActiveThemeName: isTurkish ? theme.DisplayNameTr : theme.DisplayNameEn,
            PerformanceMode: _hub.Performance.CurrentPolicy.Mode,
            WidgetsVisible: widgetsVisible,
            CanvasEditMode: _hub.WidgetHost.IsEditMode,
            PomodoroRunning: pomodoroRunning,
            PomodoroStatusText: pomText,
            VisibleQuickActions: GetOrderedActions(includeHidden: false, isTurkish),
            AllQuickActions: GetOrderedActions(includeHidden: true, isTurkish));
    }

    private void PersistCustomization()
    {
        var orderCopy = _order.ToList();
        var hiddenCopy = _hidden.ToList();
        _settings.Update(s =>
        {
            s.ControlCenterQuickActionOrder = orderCopy;
            s.ControlCenterHiddenQuickActions = hiddenCopy;
        });
        QuickActionsChanged?.Invoke();
    }
}
