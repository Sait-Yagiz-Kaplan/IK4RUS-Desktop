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

/// <summary>
/// Manages Win32 global hotkeys with conflict detection, automatic safe fallback alternatives,
/// and guaranteed clean unregistration on exit.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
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

    public HotkeyRegistrationStatus RegisterShelfHotkey(HotkeyBinding requested, bool enabled = true)
    {
        Initialize();
        UnregisterById(ShelfHotkeyId, ref _shelfRegistered);
        if (!enabled)
        {
            ShelfStatus = new(false, false, requested, null, "Disabled");
            return ShelfStatus;
        }
        if (TryRegister(ShelfHotkeyId, requested, out int err))
        {
            _shelfRegistered = true;
            ShelfStatus = new(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return ShelfStatus;
        }
        ShelfStatus = new(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return ShelfStatus;
    }

    public HotkeyRegistrationStatus RegisterClipboardHotkey(HotkeyBinding requested, bool enabled = true)
    {
        Initialize();
        UnregisterById(ClipboardHotkeyId, ref _clipboardRegistered);
        if (!enabled)
        {
            ClipboardStatus = new(false, false, requested, null, "Disabled");
            return ClipboardStatus;
        }
        if (TryRegister(ClipboardHotkeyId, requested, out int err))
        {
            _clipboardRegistered = true;
            ClipboardStatus = new(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return ClipboardStatus;
        }
        ClipboardStatus = new(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return ClipboardStatus;
    }

    public HotkeyRegistrationStatus RegisterWorkspacesHotkey(HotkeyBinding requested, bool enabled = true)
    {
        Initialize();
        UnregisterById(WorkspacesHotkeyId, ref _workspacesRegistered);
        if (!enabled)
        {
            WorkspacesStatus = new(false, false, requested, null, "Disabled");
            return WorkspacesStatus;
        }
        if (TryRegister(WorkspacesHotkeyId, requested, out int err))
        {
            _workspacesRegistered = true;
            WorkspacesStatus = new(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return WorkspacesStatus;
        }
        WorkspacesStatus = new(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return WorkspacesStatus;
    }

    public HotkeyRegistrationStatus RegisterCanvasEditHotkey(HotkeyBinding requested, bool enabled = true)
    {
        Initialize();
        UnregisterById(CanvasEditHotkeyId, ref _canvasEditRegistered);
        if (!enabled)
        {
            CanvasEditStatus = new(false, false, requested, null, "Disabled");
            return CanvasEditStatus;
        }
        if (TryRegister(CanvasEditHotkeyId, requested, out int err))
        {
            _canvasEditRegistered = true;
            CanvasEditStatus = new(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return CanvasEditStatus;
        }
        CanvasEditStatus = new(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return CanvasEditStatus;
    }

    public HotkeyRegistrationStatus RegisterAppSwitcherHotkey(HotkeyBinding requested, bool enabled = true)
    {
        Initialize();
        UnregisterById(AppSwitcherHotkeyId, ref _appSwitcherRegistered);
        if (!enabled)
        {
            AppSwitcherStatus = new(false, false, requested, null, "Disabled");
            return AppSwitcherStatus;
        }
        // Strictly refuse hijacking Windows native Alt+Tab
        if (requested.DisplayLabel.Equals("ALT+TAB", StringComparison.OrdinalIgnoreCase))
        {
            AppSwitcherStatus = new(false, false, requested, null, "Refused: Windows Alt+Tab is always preserved");
            return AppSwitcherStatus;
        }
        if (TryRegister(AppSwitcherHotkeyId, requested, out int err))
        {
            _appSwitcherRegistered = true;
            AppSwitcherStatus = new(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return AppSwitcherStatus;
        }
        AppSwitcherStatus = new(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return AppSwitcherStatus;
    }

    public HotkeyRegistrationStatus RegisterUniversalPipHotkey(HotkeyBinding requested, bool enabled = true)
    {
        Initialize();
        UnregisterById(UniversalPipHotkeyId, ref _universalPipRegistered);
        if (!enabled)
        {
            UniversalPipStatus = new(false, false, requested, null, "Disabled");
            return UniversalPipStatus;
        }
        if (TryRegister(UniversalPipHotkeyId, requested, out int err))
        {
            _universalPipRegistered = true;
            UniversalPipStatus = new(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return UniversalPipStatus;
        }
        UniversalPipStatus = new(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return UniversalPipStatus;
    }

    public HotkeyRegistrationStatus RegisterScreenCaptureHotkey(HotkeyBinding requested, bool enabled = true)
    {
        Initialize();
        UnregisterById(ScreenCaptureHotkeyId, ref _screenCaptureRegistered);
        if (!enabled)
        {
            ScreenCaptureStatus = new(false, false, requested, null, "Disabled");
            return ScreenCaptureStatus;
        }
        if (TryRegister(ScreenCaptureHotkeyId, requested, out int err))
        {
            _screenCaptureRegistered = true;
            ScreenCaptureStatus = new(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return ScreenCaptureStatus;
        }
        ScreenCaptureStatus = new(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return ScreenCaptureStatus;
    }

    public HotkeyRegistrationStatus RegisterWindowPeekHotkey(HotkeyBinding requested, bool enabled = true)
    {
        Initialize();
        UnregisterById(WindowPeekHotkeyId, ref _windowPeekRegistered);
        if (!enabled)
        {
            WindowPeekStatus = new(false, false, requested, null, "Disabled");
            return WindowPeekStatus;
        }
        if (requested.DisplayLabel.Equals("ALT+TAB", StringComparison.OrdinalIgnoreCase))
        {
            WindowPeekStatus = new(false, false, requested, null, "Refused: Windows Alt+Tab is always preserved");
            return WindowPeekStatus;
        }
        if (TryRegister(WindowPeekHotkeyId, requested, out int err))
        {
            _windowPeekRegistered = true;
            WindowPeekStatus = new(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return WindowPeekStatus;
        }
        WindowPeekStatus = new(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return WindowPeekStatus;
    }

    public HotkeyRegistrationStatus RegisterInstantReplaySaveHotkey(HotkeyBinding requested, bool enabled = true)
    {
        Initialize();
        UnregisterById(InstantReplaySaveHotkeyId, ref _instantReplaySaveRegistered);
        if (!enabled)
        {
            InstantReplaySaveStatus = new(false, false, requested, null, "Disabled");
            return InstantReplaySaveStatus;
        }
        if (TryRegister(InstantReplaySaveHotkeyId, requested, out int err))
        {
            _instantReplaySaveRegistered = true;
            InstantReplaySaveStatus = new(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return InstantReplaySaveStatus;
        }
        InstantReplaySaveStatus = new(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return InstantReplaySaveStatus;
    }

    public HotkeyRegistrationStatus RegisterNotificationHubHotkey(HotkeyBinding requested, bool enabled = true)
    {
        Initialize();
        UnregisterById(NotificationHubHotkeyId, ref _notificationHubRegistered);
        if (!enabled)
        {
            NotificationHubStatus = new(false, false, requested, null, "Disabled");
            return NotificationHubStatus;
        }
        if (TryRegister(NotificationHubHotkeyId, requested, out int err))
        {
            _notificationHubRegistered = true;
            NotificationHubStatus = new(true, false, requested, requested, LocalizationService.Instance.Format("hotkey.active", requested.DisplayLabel));
            return NotificationHubStatus;
        }
        NotificationHubStatus = new(false, false, requested, null, LocalizationService.Instance.Format("hotkey.conflict", requested.DisplayLabel, err));
        return NotificationHubStatus;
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
