using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using IK4RUS.Desktop.Core.Workspaces;

namespace IK4RUS.Desktop.Core.QuickWheel;

/// <summary>
/// Injectable machine side-effect adapters for Quick Wheel, Mouse Gestures, and Smart Corners.
/// Guarantees zero real app launches, URL opens, or OS input injection during automated tests,
/// while enforcing strict safety validation at every execution boundary in production.
/// </summary>
public interface IAppLaunchAdapter
{
    bool LaunchApplication(string executablePath, out string? error);
    bool OpenFolder(string folderPath, out string? error);
}

public interface IUrlOpenAdapter
{
    bool OpenUrl(Uri safeHttpOrHttpsUri, out string? error);
}

public interface ISafeHotkeySender
{
    bool SendValidatedChord(string validatedChord, out string? error);
}

public interface IMediaActionAdapter
{
    bool ExecuteMediaCommand(string mediaCommand, out string? error);
}

public interface IIk4rusCommandAdapter
{
    bool ExecuteIk4rusAction(string actionId, out string? error);
    bool SwitchDesktopSpace(string spaceId, out string? error);
    bool RestoreLayoutSlot(string slotTarget, out string? error);
}

/// <summary>
/// Unified validated action executor shared by Quick Wheel (#16), Mouse Gestures (#8),
/// and Smart Corners (#3). Always re-validates via QuickWheelActionSafetyValidator before
/// invoking any injected side-effect adapter.
/// </summary>
public sealed class ValidatedPointerActionExecutor : IQuickWheelActionExecutor
{
    private readonly IAppLaunchAdapter? _appLauncher;
    private readonly IUrlOpenAdapter? _urlOpener;
    private readonly ISafeHotkeySender? _hotkeySender;
    private readonly IMediaActionAdapter? _mediaAdapter;
    private readonly IIk4rusCommandAdapter? _ik4rusAdapter;

    public ValidatedPointerActionExecutor(
        IIk4rusCommandAdapter? ik4rusAdapter = null,
        IMediaActionAdapter? mediaAdapter = null,
        IAppLaunchAdapter? appLauncher = null,
        IUrlOpenAdapter? urlOpener = null,
        ISafeHotkeySender? hotkeySender = null)
    {
        _ik4rusAdapter = ik4rusAdapter;
        _mediaAdapter = mediaAdapter;
        _appLauncher = appLauncher;
        _urlOpener = urlOpener;
        _hotkeySender = hotkeySender;
    }

    public bool Execute(QuickWheelWedge wedge, out string? error)
    {
        error = null;
        if (wedge is null)
        {
            error = "NullWedge";
            return false;
        }
        return ExecuteAction(wedge.ActionKind, wedge.ActionTarget, out error);
    }

    public bool ExecuteAction(QuickWheelActionKind kind, string? rawTarget, out string? error)
    {
        error = null;
        string target = (rawTarget ?? string.Empty).Trim();

        if (kind == QuickWheelActionKind.None)
        {
            error = "NoActionAssigned";
            return false;
        }

        var check = QuickWheelActionSafetyValidator.Validate(new QuickWheelWedge
        {
            ActionKind = kind,
            ActionTarget = target
        });
        if (!check.IsAllowed)
        {
            error = check.RejectionReason ?? "BlockedBySafety";
            return false;
        }

        try
        {
            switch (kind)
            {
                case QuickWheelActionKind.Ik4rusAction:
                    if (_ik4rusAdapter is null) { error = "Ik4rusAdapterUnavailable"; return false; }
                    return _ik4rusAdapter.ExecuteIk4rusAction(target, out error);

                case QuickWheelActionKind.MediaControl:
                    if (_mediaAdapter is null) { error = "MediaAdapterUnavailable"; return false; }
                    return _mediaAdapter.ExecuteMediaCommand(target, out error);

                case QuickWheelActionKind.LaunchApp:
                    if (_appLauncher is null) { error = "AppLauncherUnavailable"; return false; }
                    return _appLauncher.LaunchApplication(target, out error);

                case QuickWheelActionKind.OpenFolder:
                    if (_appLauncher is null) { error = "FolderOpenerUnavailable"; return false; }
                    return _appLauncher.OpenFolder(target, out error);

                case QuickWheelActionKind.OpenUrl:
                    if (_urlOpener is null) { error = "UrlOpenerUnavailable"; return false; }
                    if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                    {
                        error = "InvalidUrl";
                        return false;
                    }
                    return _urlOpener.OpenUrl(uri, out error);

                case QuickWheelActionKind.SafeHotkey:
                    if (_hotkeySender is null) { error = "HotkeySenderUnavailable"; return false; }
                    return _hotkeySender.SendValidatedChord(target, out error);

                case QuickWheelActionKind.SwitchDesktopSpace:
                    if (_ik4rusAdapter is null) { error = "SpaceAdapterUnavailable"; return false; }
                    return _ik4rusAdapter.SwitchDesktopSpace(target, out error);

                case QuickWheelActionKind.RestoreLayoutSlot:
                    if (_ik4rusAdapter is null) { error = "LayoutAdapterUnavailable"; return false; }
                    return _ik4rusAdapter.RestoreLayoutSlot(target, out error);

                default:
                    error = $"UnsupportedActionKind({kind})";
                    return false;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static QuickWheelActionKind ParseGestureActionKind(string? kindName) =>
        (kindName ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "ik4rusaction" => QuickWheelActionKind.Ik4rusAction,
            "mediacontrol" => QuickWheelActionKind.MediaControl,
            "launchapp" => QuickWheelActionKind.LaunchApp,
            "openfolder" => QuickWheelActionKind.OpenFolder,
            "openurl" => QuickWheelActionKind.OpenUrl,
            "safehotkey" => QuickWheelActionKind.SafeHotkey,
            "switchdesktopspace" => QuickWheelActionKind.SwitchDesktopSpace,
            "restorelayoutslot" => QuickWheelActionKind.RestoreLayoutSlot,
            _ => QuickWheelActionKind.None
        };
}

/// <summary>
/// Production Win32 safe app/folder/URL/hotkey adapters (strictly re-validated before any OS call;
/// NEVER used during headless/synthetic tests).
/// </summary>
public sealed class Win32SafeAppAndUrlAdapter : IAppLaunchAdapter, IUrlOpenAdapter
{
    public bool LaunchApplication(string executablePath, out string? error)
    {
        error = null;
        var check = WorkspaceMemorySafetyValidator.Validate(new RememberedWindowEntry
        {
            Kind = RememberedTargetKind.Application,
            ExecutablePath = executablePath,
            EnabledForRestore = true
        });
        if (!check.IsAllowed)
        {
            error = check.RejectionReason ?? "BlockedBySafety";
            return false;
        }

        if (!File.Exists(executablePath))
        {
            error = "ExecutableNotFound";
            return false;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(executablePath) ?? string.Empty
        });
        return true;
    }

    public bool OpenFolder(string folderPath, out string? error)
    {
        error = null;
        var check = WorkspaceMemorySafetyValidator.Validate(new RememberedWindowEntry
        {
            Kind = RememberedTargetKind.Folder,
            ExecutablePath = folderPath,
            EnabledForRestore = true
        });
        if (!check.IsAllowed)
        {
            error = check.RejectionReason ?? "BlockedBySafety";
            return false;
        }

        if (!Directory.Exists(folderPath))
        {
            error = "FolderNotFound";
            return false;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = folderPath,
            UseShellExecute = true
        });
        return true;
    }

    public bool OpenUrl(Uri safeHttpOrHttpsUri, out string? error)
    {
        error = null;
        if (safeHttpOrHttpsUri is null || safeHttpOrHttpsUri.Scheme is not ("http" or "https"))
        {
            error = "BlockedUrlScheme";
            return false;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = safeHttpOrHttpsUri.AbsoluteUri,
            UseShellExecute = true
        });
        return true;
    }
}

/// <summary>
/// Bounded Win32 SendInput adapter for explicit user-configured SafeHotkeys ONLY.
/// Strictly re-validates every chord via QuickWheelActionSafetyValidator (rejects Win+L,
/// Ctrl+Alt+Del, Alt+Tab, Alt+F4, arbitrary text typing, or unconfigured sequences).
/// </summary>
public sealed class Win32SafeHotkeySender : ISafeHotkeySender
{
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT padding;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    public bool SendValidatedChord(string validatedChord, out string? error)
    {
        error = null;
        var check = QuickWheelActionSafetyValidator.ValidateSafeHotkey(validatedChord);
        if (!check.IsAllowed)
        {
            error = check.RejectionReason ?? "BlockedHotkey";
            return false;
        }

        if (!TryParseChordVirtualKeys(validatedChord, out var modifiers, out ushort keyVk))
        {
            error = "UnmappedHotkey";
            return false;
        }

        var seq = new List<INPUT>(modifiers.Count * 2 + 2);
        foreach (ushort mod in modifiers)
            seq.Add(MakeKeyInput(mod, keyUp: false));
        seq.Add(MakeKeyInput(keyVk, keyUp: false));
        seq.Add(MakeKeyInput(keyVk, keyUp: true));
        for (int i = modifiers.Count - 1; i >= 0; i--)
            seq.Add(MakeKeyInput(modifiers[i], keyUp: true));

        uint sent = SendInput((uint)seq.Count, seq.ToArray(), Marshal.SizeOf<INPUT>());
        if (sent != seq.Count)
        {
            error = $"SendInputPartial({sent}/{seq.Count})";
            return false;
        }
        return true;
    }

    public static bool TryParseChordVirtualKeys(string chord, out List<ushort> modifiers, out ushort keyVk)
    {
        modifiers = [];
        keyVk = 0;

        var check = QuickWheelActionSafetyValidator.ValidateSafeHotkey(chord);
        if (!check.IsAllowed) return false;

        var parts = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length - 1; i++)
        {
            ushort modVk = parts[i].ToUpperInvariant() switch
            {
                "CTRL" => 0x11,  // VK_CONTROL
                "ALT" => 0x12,   // VK_MENU
                "SHIFT" => 0x10, // VK_SHIFT
                _ => 0
            };
            if (modVk == 0) return false;
            if (!modifiers.Contains(modVk)) modifiers.Add(modVk);
        }

        string key = parts[^1].ToUpperInvariant();
        if (key.Length == 1 && key[0] is >= 'A' and <= 'Z')
        {
            keyVk = key[0];
            return true;
        }
        if (key.Length == 1 && key[0] is >= '0' and <= '9')
        {
            keyVk = key[0];
            return true;
        }
        if (key.StartsWith('F') && int.TryParse(key[1..], out int fn) && fn is >= 1 and <= 12)
        {
            keyVk = (ushort)(0x70 + (fn - 1));
            return true;
        }

        keyVk = key switch
        {
            "LEFT" => 0x25,
            "UP" => 0x26,
            "RIGHT" => 0x27,
            "DOWN" => 0x28,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" => 0x21,
            "PAGEDOWN" => 0x22,
            "SPACE" => 0x20,
            "ENTER" => 0x0D,
            "BACK" => 0x08,
            "TAB" => 0x09,
            "PLUS" => 0xBB,
            "MINUS" => 0xBD,
            _ => 0
        };
        return keyVk != 0;
    }

    private static INPUT MakeKeyInput(ushort vk, bool keyUp) => new()
    {
        type = INPUT_KEYBOARD,
        u = new INPUTUNION
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                wScan = 0,
                dwFlags = keyUp ? KEYEVENTF_KEYUP : 0,
                time = 0,
                dwExtraInfo = IntPtr.Zero
            }
        }
    };
}
