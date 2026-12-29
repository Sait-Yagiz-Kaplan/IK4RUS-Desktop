using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Core.Hotkeys;

public sealed record HotkeyBinding(string Modifiers, string Key)
{
    public string DisplayLabel =>
        string.IsNullOrWhiteSpace(Modifiers) ? Key.ToUpperInvariant() : $"{Modifiers.ToUpperInvariant()}+{Key.ToUpperInvariant()}";

    public string CompactLabel => DisplayLabel
        .Replace("CONTROL", "CTRL")
        .Replace("SPACE", "SPC")
        .Replace("SHIFT", "SHF");
}

public sealed record HotkeyRegistrationStatus(
    bool IsRegistered,
    bool UsedFallback,
    HotkeyBinding Requested,
    HotkeyBinding? ActiveBinding,
    string Message);

public interface IGlobalHotkeySlotRegistrar
{
    HotkeyRegistrationStatus ApplySlot(string slotId, HotkeyBinding requested, bool enabled, bool allowFallback = false);
    bool SuspendSlot(string slotId, string reason);
    HotkeyRegistrationStatus RestoreSlot(string slotId);
    bool IsSlotRegistered(string slotId);
    bool IsSlotSuspended(string slotId);
    HotkeyRegistrationStatus GetSlotStatus(string slotId);
    IReadOnlyCollection<string> GetConfiguredEnabledSlotIds();
}

/// <summary>
/// Manages Win32 global hotkeys with conflict detection, automatic safe fallback alternatives,
/// per-slot runtime suspension/restoration (genuinely calling UnregisterHotKey/RegisterHotKey),
/// and guaranteed clean unregistration on exit.
/// </summary>
public sealed class GlobalHotkeyService : IGlobalHotkeySlotRegistrar, IDisposable
{
    public const int CommandSpaceHotkeyId = 0x494B; // 'IK'
    public const int RepositionCoreHotkeyId = 0x4952; // 'IR'
    public const int ControlCenterHotkeyId = 0x4943; // 'IC'
    public const int ShelfHotkeyId = 0x4953; // 'IS'
    public const int ClipboardHotkeyId = 0x4956; // 'IV'
    public const int WorkspacesHotkeyId = 0x4957; // 'IW'
    public const int CanvasEditHotkeyId = 0x4945; // 'IE'
    public const int AppSwitcherHotkeyId = 0x4951; // 'IQ'
    public const int UniversalPipHotkeyId = 0x4950; // 'IP'
    public const int ScreenCaptureHotkeyId = 0x4958; // 'IX'
    public const int InstantReplaySaveHotkeyId = 0x4959; // 'IY'
    public const int NotificationHubHotkeyId = 0x494E; // 'IN'
    public const int WindowPeekHotkeyId = 0x495A; // 'IZ'

    public IntPtr MessageWindowHandle => _hwndSource?.Handle ?? IntPtr.Zero;

    private static readonly HotkeyBinding[] CommandSpaceFallbacks =
    [
        new("Ctrl+Alt", "Space"),
        new("Alt+Shift", "Space"),
        new("Ctrl+Shift", "Space"),
        new("Alt", "Q")
    ];

    private sealed record SlotDesiredConfig(HotkeyBinding Requested, bool Enabled, bool AllowFallback);

    private readonly Dictionary<string, SlotDesiredConfig> _slotConfigs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _suspendedSlots = new(StringComparer.OrdinalIgnoreCase);

    private HwndSource? _hwndSource;
    private bool _cmdRegistered;
    private bool _repositionRegistered;
    private bool _controlCenterRegistered;
    private bool _shelfRegistered;
    private bool _clipboardRegistered;
    private bool _workspacesRegistered;
    private bool _canvasEditRegistered;
    private bool _appSwitcherRegistered;
    private bool _universalPipRegistered;
    private bool _screenCaptureRegistered;
    private bool _instantReplaySaveRegistered;
    private bool _notificationHubRegistered;
    private bool _windowPeekRegistered;
    private bool _disposed;

    public event Action? CommandSpaceTriggered;
    public event Action? RepositionCoreTriggered;
    public event Action? ControlCenterTriggered;
    public event Action? ShelfTriggered;
    public event Action? ClipboardTriggered;
    public event Action? WorkspacesTriggered;
    public event Action? CanvasEditTriggered;
    public event Action? AppSwitcherTriggered;
    public event Action? UniversalPipTriggered;
    public event Action? ScreenCaptureTriggered;
    public event Action? InstantReplaySaveTriggered;
    public event Action? NotificationHubTriggered;
    public event Action? WindowPeekTriggered;

    public HotkeyRegistrationStatus CommandSpaceStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt", "Space"), null, "Not initialized");

    public HotkeyRegistrationStatus RepositionStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt+Shift", "R"), null, "Not initialized");

    public HotkeyRegistrationStatus ControlCenterStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Ctrl+Alt", "Space"), null, "Not initialized");

    public HotkeyRegistrationStatus ShelfStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt+Shift", "S"), null, "Not initialized");

    public HotkeyRegistrationStatus ClipboardStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt", "V"), null, "Not initialized");

    public HotkeyRegistrationStatus WorkspacesStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt+Shift", "W"), null, "Not initialized");

    public HotkeyRegistrationStatus CanvasEditStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt+Shift", "E"), null, "Not initialized");

    public HotkeyRegistrationStatus AppSwitcherStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt+Shift", "Q"), null, "Not initialized");

    public HotkeyRegistrationStatus UniversalPipStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt+Shift", "P"), null, "Not initialized");

    public HotkeyRegistrationStatus ScreenCaptureStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt+Shift", "X"), null, "Not initialized");

    public HotkeyRegistrationStatus InstantReplaySaveStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt+Shift", "F10"), null, "Not initialized");

    public HotkeyRegistrationStatus NotificationHubStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt+Shift", "N"), null, "Not initialized");

    public HotkeyRegistrationStatus WindowPeekStatus { get; private set; } =
        new(false, false, new HotkeyBinding("Alt+Shift", "K"), null, "Not initialized");

    public void Initialize()
    {
        if (_hwndSource is not null) return;

        var parameters = new HwndSourceParameters("IK4RUS_HotkeyMessageWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    public HotkeyRegistrationStatus RegisterCommandSpaceHotkey(HotkeyBinding requested, bool allowFallback = true, bool enabled = true)
    {
        return RegisterSlotInternal("global.command_space", requested, enabled, allowFallback);
    }

    private HotkeyRegistrationStatus RegisterCommandSpaceHotkeyCore(HotkeyBinding requested, bool allowFallback = true, bool enabled = true)
    {
        Initialize();
        UnregisterById(CommandSpaceHotkeyId, ref _cmdRegistered);

        if (!enabled || string.IsNullOrWhiteSpace(requested.Key))
        {
            CommandSpaceStatus = new(false, false, requested, null, "Disabled");
            return CommandSpaceStatus;
        }

        if (IsRefusedReservedBinding(requested, out string refusedMsg))
        {
            CommandSpaceStatus = new(false, false, requested, null, refusedMsg);
            return CommandSpaceStatus;
        }

        if (TryRegister(CommandSpaceHotkeyId, requested, out int err))
        {
            _cmdRegistered = true;
            CommandSpaceStatus = new HotkeyRegistrationStatus(
                IsRegistered: true,
                UsedFallback: false,
                Requested: requested,
                ActiveBinding: requested,
                Message: LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return CommandSpaceStatus;
        }

        if (allowFallback)
        {
            foreach (var fallback in CommandSpaceFallbacks)
            {
                if (fallback.DisplayLabel.Equals(requested.DisplayLabel, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (TryRegister(CommandSpaceHotkeyId, fallback, out _))
                {
                    _cmdRegistered = true;
                    CommandSpaceStatus = new HotkeyRegistrationStatus(
                        IsRegistered: true,
                        UsedFallback: true,
                        Requested: requested,
                        ActiveBinding: fallback,
                        Message: LocalizationService.Instance.Format("hotkey.fallback", requested.DisplayLabel, fallback.DisplayLabel));
                    return CommandSpaceStatus;
                }
            }
        }

        CommandSpaceStatus = new HotkeyRegistrationStatus(
            IsRegistered: false,
            UsedFallback: false,
            Requested: requested,
            ActiveBinding: null,
            Message: LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return CommandSpaceStatus;
    }

    private static readonly HotkeyBinding[] RepositionFallbacks =
    [
        new("Ctrl+Alt+Shift", "R"),
        new("Ctrl+Alt", "R"),
        new("Alt+Shift", "M")
    ];

    public HotkeyRegistrationStatus RegisterRepositionHotkey(HotkeyBinding requested, bool allowFallback = true, bool enabled = true)
    {
        return RegisterSlotInternal("global.reposition_core", requested, enabled, allowFallback);
    }

    private HotkeyRegistrationStatus RegisterRepositionHotkeyCore(HotkeyBinding requested, bool allowFallback = true, bool enabled = true)
    {
        Initialize();
        UnregisterById(RepositionCoreHotkeyId, ref _repositionRegistered);

        if (!enabled || string.IsNullOrWhiteSpace(requested.Key))
        {
            RepositionStatus = new(false, false, requested, null, "Disabled");
            return RepositionStatus;
        }

        if (IsRefusedReservedBinding(requested, out string refusedMsg))
        {
            RepositionStatus = new(false, false, requested, null, refusedMsg);
            return RepositionStatus;
        }

        if (TryRegister(RepositionCoreHotkeyId, requested, out int err))
        {
            _repositionRegistered = true;
            RepositionStatus = new HotkeyRegistrationStatus(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return RepositionStatus;
        }

        if (allowFallback)
        {
            foreach (var fallback in RepositionFallbacks)
            {
                if (fallback.DisplayLabel.Equals(requested.DisplayLabel, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (TryRegister(RepositionCoreHotkeyId, fallback, out _))
                {
                    _repositionRegistered = true;
                    RepositionStatus = new HotkeyRegistrationStatus(
                        true,
                        true,
                        requested,
                        fallback,
                        LocalizationService.Instance.Format("hotkey.fallback", requested.DisplayLabel, fallback.DisplayLabel));
                    return RepositionStatus;
                }
            }
        }

        RepositionStatus = new HotkeyRegistrationStatus(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return RepositionStatus;
    }

    private static readonly HotkeyBinding[] ControlCenterFallbacks =
    [
        new("Ctrl+Alt", "C"),
        new("Ctrl+Shift", "C"),
        new("Alt+Shift", "C"),
        new("Ctrl+Alt", "D")
    ];

    /// <summary>
    /// Registers Control Center global hotkey (default Ctrl+Alt+Space).
    /// Automatically avoids colliding with Command Space's active binding (e.g. if Command Space fell back to Ctrl+Alt+Space).
    /// </summary>
    public HotkeyRegistrationStatus RegisterControlCenterHotkey(HotkeyBinding requested, bool allowFallback = true, bool enabled = true)
    {
        return RegisterSlotInternal("global.control_center", requested, enabled, allowFallback);
    }

    private HotkeyRegistrationStatus RegisterControlCenterHotkeyCore(HotkeyBinding requested, bool allowFallback = true, bool enabled = true)
    {
        Initialize();
        UnregisterById(ControlCenterHotkeyId, ref _controlCenterRegistered);

        if (!enabled || string.IsNullOrWhiteSpace(requested.Key))
        {
            ControlCenterStatus = new(false, false, requested, null, "Disabled");
            return ControlCenterStatus;
        }

        if (IsRefusedReservedBinding(requested, out string refusedMsg))
        {
            ControlCenterStatus = new(false, false, requested, null, refusedMsg);
            return ControlCenterStatus;
        }

        bool collidesWithCmd = CommandSpaceStatus.ActiveBinding is not null &&
                               CommandSpaceStatus.ActiveBinding.DisplayLabel.Equals(requested.DisplayLabel, StringComparison.OrdinalIgnoreCase);

        int err = 1409;
        if (!collidesWithCmd && TryRegister(ControlCenterHotkeyId, requested, out err))
        {
            _controlCenterRegistered = true;
            ControlCenterStatus = new HotkeyRegistrationStatus(
                true, false, requested, requested,
                LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return ControlCenterStatus;
        }

        if (allowFallback)
        {
            foreach (var fallback in ControlCenterFallbacks)
            {
                if (fallback.DisplayLabel.Equals(requested.DisplayLabel, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (CommandSpaceStatus.ActiveBinding is not null &&
                    CommandSpaceStatus.ActiveBinding.DisplayLabel.Equals(fallback.DisplayLabel, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (TryRegister(ControlCenterHotkeyId, fallback, out _))
                {
                    _controlCenterRegistered = true;
                    ControlCenterStatus = new HotkeyRegistrationStatus(
                        true, true, requested, fallback,
                        LocalizationService.Instance.Format("hotkey.fallback", requested.DisplayLabel, fallback.DisplayLabel));
                    return ControlCenterStatus;
                }
            }
        }

        ControlCenterStatus = new HotkeyRegistrationStatus(
            false, false, requested, null,
            LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return ControlCenterStatus;
    }

    public HotkeyRegistrationStatus RegisterShelfHotkey(HotkeyBinding requested, bool enabled = true) =>
        RegisterSlotInternal("global.shelf", requested, enabled, allowFallback: false);

    public HotkeyRegistrationStatus RegisterClipboardHotkey(HotkeyBinding requested, bool enabled = true) =>
        RegisterSlotInternal("global.clipboard", requested, enabled, allowFallback: false);

    public HotkeyRegistrationStatus RegisterWorkspacesHotkey(HotkeyBinding requested, bool enabled = true) =>
        RegisterSlotInternal("global.workspaces", requested, enabled, allowFallback: false);

    public HotkeyRegistrationStatus RegisterCanvasEditHotkey(HotkeyBinding requested, bool enabled = true) =>
        RegisterSlotInternal("global.canvas_edit", requested, enabled, allowFallback: false);

    public HotkeyRegistrationStatus RegisterAppSwitcherHotkey(HotkeyBinding requested, bool enabled = true) =>
        RegisterSlotInternal("global.app_switcher", requested, enabled, allowFallback: false);

    public HotkeyRegistrationStatus RegisterUniversalPipHotkey(HotkeyBinding requested, bool enabled = true) =>
        RegisterSlotInternal("global.universal_pip", requested, enabled, allowFallback: false);

    public HotkeyRegistrationStatus RegisterScreenCaptureHotkey(HotkeyBinding requested, bool enabled = true) =>
        RegisterSlotInternal("global.capture_studio", requested, enabled, allowFallback: false);

    public HotkeyRegistrationStatus RegisterWindowPeekHotkey(HotkeyBinding requested, bool enabled = true) =>
        RegisterSlotInternal("global.window_peek", requested, enabled, allowFallback: false);

    public HotkeyRegistrationStatus RegisterInstantReplaySaveHotkey(HotkeyBinding requested, bool enabled = true) =>
        RegisterSlotInternal("global.instant_replay", requested, enabled, allowFallback: false);

    public HotkeyRegistrationStatus RegisterNotificationHubHotkey(HotkeyBinding requested, bool enabled = true) =>
        RegisterSlotInternal("global.notification_hub", requested, enabled, allowFallback: false);

    public HotkeyRegistrationStatus ApplySlot(string slotId, HotkeyBinding requested, bool enabled, bool allowFallback = false) =>
        RegisterSlotInternal(slotId, requested, enabled, allowFallback);

    public bool SuspendSlot(string slotId, string reason)
    {
        if (_disposed || string.IsNullOrWhiteSpace(slotId)) return false;
        string cleanReason = string.IsNullOrWhiteSpace(reason) ? "Suppressed" : reason.Trim();

        bool wasRegistered = IsSlotRegistered(slotId);
        bool alreadySuspended = _suspendedSlots.ContainsKey(slotId);
        if (!wasRegistered && alreadySuspended)
        {
            _suspendedSlots[slotId] = cleanReason;
            return false;
        }

        // Only suspend slots that are configured enabled (or currently registered)
        if (!wasRegistered && (!_slotConfigs.TryGetValue(slotId, out var cfg) || !cfg.Enabled))
            return false;

        UnregisterSlotById(slotId);
        _suspendedSlots[slotId] = cleanReason;

        var requested = _slotConfigs.TryGetValue(slotId, out var desired)
            ? desired.Requested
            : GetSlotStatus(slotId).Requested;
        SetSlotStatus(slotId, new HotkeyRegistrationStatus(
            IsRegistered: false,
            UsedFallback: false,
            Requested: requested,
            ActiveBinding: null,
            Message: $"Suspended ({cleanReason})"));
        return true;
    }

    public HotkeyRegistrationStatus RestoreSlot(string slotId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(slotId))
            return GetSlotStatus(slotId);

        bool wasSuspended = _suspendedSlots.Remove(slotId);
        if (!_slotConfigs.TryGetValue(slotId, out var cfg))
            return GetSlotStatus(slotId);

        if (!cfg.Enabled)
            return GetSlotStatus(slotId);

        if (!wasSuspended && IsSlotRegistered(slotId))
            return GetSlotStatus(slotId);

        return ExecuteSlotRegistrationCore(slotId, cfg.Requested, cfg.Enabled, cfg.AllowFallback);
    }

    public bool IsSlotRegistered(string slotId) => slotId.ToLowerInvariant() switch
    {
        "global.command_space" => _cmdRegistered,
        "global.reposition_core" => _repositionRegistered,
        "global.control_center" => _controlCenterRegistered,
        "global.shelf" => _shelfRegistered,
        "global.clipboard" => _clipboardRegistered,
        "global.workspaces" => _workspacesRegistered,
        "global.canvas_edit" => _canvasEditRegistered,
        "global.app_switcher" => _appSwitcherRegistered,
        "global.universal_pip" => _universalPipRegistered,
        "global.capture_studio" => _screenCaptureRegistered,
        "global.instant_replay" => _instantReplaySaveRegistered,
        "global.notification_hub" => _notificationHubRegistered,
        "global.window_peek" => _windowPeekRegistered,
        _ => false
    };

    public bool IsSlotSuspended(string slotId) => _suspendedSlots.ContainsKey(slotId);

    public HotkeyRegistrationStatus GetSlotStatus(string slotId) => slotId.ToLowerInvariant() switch
    {
        "global.command_space" => CommandSpaceStatus,
        "global.reposition_core" => RepositionStatus,
        "global.control_center" => ControlCenterStatus,
        "global.shelf" => ShelfStatus,
        "global.clipboard" => ClipboardStatus,
        "global.workspaces" => WorkspacesStatus,
        "global.canvas_edit" => CanvasEditStatus,
        "global.app_switcher" => AppSwitcherStatus,
        "global.universal_pip" => UniversalPipStatus,
        "global.capture_studio" => ScreenCaptureStatus,
        "global.instant_replay" => InstantReplaySaveStatus,
        "global.notification_hub" => NotificationHubStatus,
        "global.window_peek" => WindowPeekStatus,
        _ => new(false, false, new HotkeyBinding(string.Empty, string.Empty), null, "UnknownSlot")
    };

    public IReadOnlyCollection<string> GetConfiguredEnabledSlotIds() =>
        _slotConfigs.Where(kv => kv.Value.Enabled && !string.IsNullOrWhiteSpace(kv.Value.Requested.Key))
            .Select(kv => kv.Key)
            .ToList();

    private HotkeyRegistrationStatus RegisterSlotInternal(string slotId, HotkeyBinding requested, bool enabled, bool allowFallback)
    {
        bool effectiveEnabled = enabled && !string.IsNullOrWhiteSpace(requested.Key);
        _slotConfigs[slotId] = new SlotDesiredConfig(requested, effectiveEnabled, allowFallback);

        if (!effectiveEnabled)
        {
            _suspendedSlots.Remove(slotId);
            return ExecuteSlotRegistrationCore(slotId, requested, enabled: false, allowFallback: false);
        }

        if (_suspendedSlots.TryGetValue(slotId, out string? reason))
        {
            // Keep own global hotkey unregistered while suppressed for the active foreground app/Gaming Mode.
            UnregisterSlotById(slotId);
            var status = new HotkeyRegistrationStatus(false, false, requested, null, $"Suspended ({reason})");
            SetSlotStatus(slotId, status);
            return status;
        }

        return ExecuteSlotRegistrationCore(slotId, requested, effectiveEnabled, allowFallback);
    }

    private HotkeyRegistrationStatus ExecuteSlotRegistrationCore(string slotId, HotkeyBinding requested, bool enabled, bool allowFallback) =>
        slotId.ToLowerInvariant() switch
        {
            "global.command_space" => RegisterCommandSpaceHotkeyCore(requested, allowFallback, enabled),
            "global.reposition_core" => RegisterRepositionHotkeyCore(requested, allowFallback, enabled),
            "global.control_center" => RegisterControlCenterHotkeyCore(requested, allowFallback, enabled),
            "global.shelf" => RegisterSimpleSlotCore(ShelfHotkeyId, ref _shelfRegistered, s => ShelfStatus = s, requested, enabled),
            "global.clipboard" => RegisterSimpleSlotCore(ClipboardHotkeyId, ref _clipboardRegistered, s => ClipboardStatus = s, requested, enabled),
            "global.workspaces" => RegisterSimpleSlotCore(WorkspacesHotkeyId, ref _workspacesRegistered, s => WorkspacesStatus = s, requested, enabled),
            "global.canvas_edit" => RegisterSimpleSlotCore(CanvasEditHotkeyId, ref _canvasEditRegistered, s => CanvasEditStatus = s, requested, enabled),
            "global.app_switcher" => RegisterSimpleSlotCore(AppSwitcherHotkeyId, ref _appSwitcherRegistered, s => AppSwitcherStatus = s, requested, enabled),
            "global.universal_pip" => RegisterSimpleSlotCore(UniversalPipHotkeyId, ref _universalPipRegistered, s => UniversalPipStatus = s, requested, enabled),
            "global.capture_studio" => RegisterSimpleSlotCore(ScreenCaptureHotkeyId, ref _screenCaptureRegistered, s => ScreenCaptureStatus = s, requested, enabled),
            "global.instant_replay" => RegisterSimpleSlotCore(InstantReplaySaveHotkeyId, ref _instantReplaySaveRegistered, s => InstantReplaySaveStatus = s, requested, enabled),
            "global.notification_hub" => RegisterSimpleSlotCore(NotificationHubHotkeyId, ref _notificationHubRegistered, s => NotificationHubStatus = s, requested, enabled),
            "global.window_peek" => RegisterSimpleSlotCore(WindowPeekHotkeyId, ref _windowPeekRegistered, s => WindowPeekStatus = s, requested, enabled),
            _ => new(false, false, requested, null, "UnknownSlot")
        };

    private HotkeyRegistrationStatus RegisterSimpleSlotCore(
        int win32Id,
        ref bool registeredFlag,
        Action<HotkeyRegistrationStatus> assignStatus,
        HotkeyBinding requested,
        bool enabled)
    {
        Initialize();
        UnregisterById(win32Id, ref registeredFlag);

        if (!enabled || string.IsNullOrWhiteSpace(requested.Key))
        {
            var disabled = new HotkeyRegistrationStatus(false, false, requested, null, "Disabled");
            assignStatus(disabled);
            return disabled;
        }

        if (IsRefusedReservedBinding(requested, out string refusedMsg))
        {
            var refused = new HotkeyRegistrationStatus(false, false, requested, null, refusedMsg);
            assignStatus(refused);
            return refused;
        }

        if (TryRegister(win32Id, requested, out int err))
        {
            registeredFlag = true;
            var ok = new HotkeyRegistrationStatus(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            assignStatus(ok);
            return ok;
        }

        var failed = new HotkeyRegistrationStatus(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        assignStatus(failed);
        return failed;
    }

    private void UnregisterSlotById(string slotId)
    {
        switch (slotId.ToLowerInvariant())
        {
            case "global.command_space": UnregisterById(CommandSpaceHotkeyId, ref _cmdRegistered); break;
            case "global.reposition_core": UnregisterById(RepositionCoreHotkeyId, ref _repositionRegistered); break;
            case "global.control_center": UnregisterById(ControlCenterHotkeyId, ref _controlCenterRegistered); break;
            case "global.shelf": UnregisterById(ShelfHotkeyId, ref _shelfRegistered); break;
            case "global.clipboard": UnregisterById(ClipboardHotkeyId, ref _clipboardRegistered); break;
            case "global.workspaces": UnregisterById(WorkspacesHotkeyId, ref _workspacesRegistered); break;
            case "global.canvas_edit": UnregisterById(CanvasEditHotkeyId, ref _canvasEditRegistered); break;
            case "global.app_switcher": UnregisterById(AppSwitcherHotkeyId, ref _appSwitcherRegistered); break;
            case "global.universal_pip": UnregisterById(UniversalPipHotkeyId, ref _universalPipRegistered); break;
            case "global.capture_studio": UnregisterById(ScreenCaptureHotkeyId, ref _screenCaptureRegistered); break;
            case "global.instant_replay": UnregisterById(InstantReplaySaveHotkeyId, ref _instantReplaySaveRegistered); break;
            case "global.notification_hub": UnregisterById(NotificationHubHotkeyId, ref _notificationHubRegistered); break;
            case "global.window_peek": UnregisterById(WindowPeekHotkeyId, ref _windowPeekRegistered); break;
        }
    }

    private void SetSlotStatus(string slotId, HotkeyRegistrationStatus status)
    {
        switch (slotId.ToLowerInvariant())
        {
            case "global.command_space": CommandSpaceStatus = status; break;
            case "global.reposition_core": RepositionStatus = status; break;
            case "global.control_center": ControlCenterStatus = status; break;
            case "global.shelf": ShelfStatus = status; break;
            case "global.clipboard": ClipboardStatus = status; break;
            case "global.workspaces": WorkspacesStatus = status; break;
            case "global.canvas_edit": CanvasEditStatus = status; break;
            case "global.app_switcher": AppSwitcherStatus = status; break;
            case "global.universal_pip": UniversalPipStatus = status; break;
            case "global.capture_studio": ScreenCaptureStatus = status; break;
            case "global.instant_replay": InstantReplaySaveStatus = status; break;
            case "global.notification_hub": NotificationHubStatus = status; break;
            case "global.window_peek": WindowPeekStatus = status; break;
        }
    }

    /// <summary>
    /// Pre-detects duplicate/conflicting bindings across all configurable IK4RUS shortcuts before saving.
    /// Uses canonical chord normalization so reordered modifiers (e.g., Alt+Ctrl+Space vs Ctrl+Alt+Space) are caught.
    /// </summary>
    public static IReadOnlyList<(string ActionA, string ActionB, string Binding)> DetectBindingConflicts(
        IEnumerable<(string ActionName, HotkeyBinding Binding, bool Enabled)> entries)
    {
        var conflicts = new List<(string, string, string)>();
        var list = entries
            .Where(e => e.Enabled && !string.IsNullOrWhiteSpace(e.Binding.Key))
            .Select(e =>
            {
                string norm = ShortcutChord.TryParse(e.Binding.Modifiers, e.Binding.Key, out var chord) && !chord.IsEmpty
                    ? chord.NormalizedId
                    : e.Binding.DisplayLabel;
                return (e.ActionName, e.Binding, Normalized: norm);
            })
            .ToList();

        for (int i = 0; i < list.Count; i++)
        {
            for (int j = i + 1; j < list.Count; j++)
            {
                if (string.Equals(list[i].Normalized, list[j].Normalized, StringComparison.OrdinalIgnoreCase))
                {
                    conflicts.Add((list[i].ActionName, list[j].ActionName, list[i].Normalized));
                }
            }
        }
        return conflicts;
    }

    private static bool IsRefusedReservedBinding(HotkeyBinding binding, out string message)
    {
        message = string.Empty;
        if (ShortcutChord.TryParse(binding.Modifiers, binding.Key, out var chord) &&
            !chord.IsEmpty &&
            ShortcutConflictEvaluator.IsHardReservedWindowsCombo(chord))
        {
            message = $"Refused: Windows reserved shortcut ({chord.DisplayLabel}) is always preserved";
            return true;
        }
        return false;
    }

    public static bool TryParseBinding(HotkeyBinding binding, out uint modifiers, out uint virtualKey)
    {
        modifiers = NativeMethods.MOD_NOREPEAT;
        virtualKey = 0;

        if (ShortcutChord.TryParse(binding.Modifiers, binding.Key, out var chord) && !chord.IsEmpty)
        {
            modifiers = chord.ToWin32Modifiers(noRepeat: true);
            virtualKey = chord.VirtualKey;
            return virtualKey != 0;
        }

        return false;
    }

    private bool TryRegister(int id, HotkeyBinding binding, out int lastError)
    {
        lastError = 0;
        if (_hwndSource is null || _hwndSource.Handle == IntPtr.Zero) return false;
        if (string.IsNullOrWhiteSpace(binding.Key))
        {
            lastError = 87;
            return false;
        }
        if (IsRefusedReservedBinding(binding, out _))
        {
            lastError = 1409;
            return false;
        }
        if (!TryParseBinding(binding, out uint mods, out uint vk))
        {
            lastError = 87; // ERROR_INVALID_PARAMETER
            return false;
        }

        bool ok = NativeMethods.RegisterHotKey(_hwndSource.Handle, id, mods, vk);
        if (!ok)
        {
            lastError = Marshal.GetLastWin32Error();
        }
        return ok;
    }

    private void UnregisterById(int id, ref bool flag)
    {
        if (flag && _hwndSource is not null && _hwndSource.Handle != IntPtr.Zero)
        {
            NativeMethods.UnregisterHotKey(_hwndSource.Handle, id);
        }
        flag = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == CommandSpaceHotkeyId)
            {
                handled = true;
                CommandSpaceTriggered?.Invoke();
            }
            else if (id == RepositionCoreHotkeyId)
            {
                handled = true;
                RepositionCoreTriggered?.Invoke();
            }
            else if (id == ControlCenterHotkeyId)
            {
                handled = true;
                ControlCenterTriggered?.Invoke();
            }
            else if (id == ShelfHotkeyId)
            {
                handled = true;
                ShelfTriggered?.Invoke();
            }
            else if (id == ClipboardHotkeyId)
            {
                handled = true;
                ClipboardTriggered?.Invoke();
            }
            else if (id == WorkspacesHotkeyId)
            {
                handled = true;
                WorkspacesTriggered?.Invoke();
            }
            else if (id == CanvasEditHotkeyId)
            {
                handled = true;
                CanvasEditTriggered?.Invoke();
            }
            else if (id == AppSwitcherHotkeyId)
            {
                handled = true;
                AppSwitcherTriggered?.Invoke();
            }
            else if (id == UniversalPipHotkeyId)
            {
                handled = true;
                UniversalPipTriggered?.Invoke();
            }
            else if (id == ScreenCaptureHotkeyId)
            {
                handled = true;
                ScreenCaptureTriggered?.Invoke();
            }
            else if (id == InstantReplaySaveHotkeyId)
            {
                handled = true;
                InstantReplaySaveTriggered?.Invoke();
            }
            else if (id == NotificationHubHotkeyId)
            {
                handled = true;
                NotificationHubTriggered?.Invoke();
            }
            else if (id == WindowPeekHotkeyId)
            {
                handled = true;
                WindowPeekTriggered?.Invoke();
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        UnregisterById(CommandSpaceHotkeyId, ref _cmdRegistered);
        UnregisterById(RepositionCoreHotkeyId, ref _repositionRegistered);
        UnregisterById(ControlCenterHotkeyId, ref _controlCenterRegistered);
        UnregisterById(ShelfHotkeyId, ref _shelfRegistered);
        UnregisterById(ClipboardHotkeyId, ref _clipboardRegistered);
        UnregisterById(WorkspacesHotkeyId, ref _workspacesRegistered);
        UnregisterById(CanvasEditHotkeyId, ref _canvasEditRegistered);
        UnregisterById(AppSwitcherHotkeyId, ref _appSwitcherRegistered);
        UnregisterById(UniversalPipHotkeyId, ref _universalPipRegistered);
        UnregisterById(ScreenCaptureHotkeyId, ref _screenCaptureRegistered);
        UnregisterById(InstantReplaySaveHotkeyId, ref _instantReplaySaveRegistered);
        UnregisterById(NotificationHubHotkeyId, ref _notificationHubRegistered);
        UnregisterById(WindowPeekHotkeyId, ref _windowPeekRegistered);

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }
}
