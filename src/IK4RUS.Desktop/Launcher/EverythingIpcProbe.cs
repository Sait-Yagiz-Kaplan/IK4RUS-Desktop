using System.IO;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Launcher;

public sealed record EverythingAvailabilityStatus(
    bool IsIpcWindowPresent,
    bool IsSdkDllPresent,
    string? SdkDllPath,
    string Summary);

/// <summary>
/// Strictly optional, read-only probe for an already-installed &amp; running Voidtools Everything instance.
/// Inspired by EverythingToolbar's non-invasive IPC check:
/// - NEVER bundles, downloads, registers, or installs any external indexing service.
/// - Only detects whether the user already runs Everything locally; Command Space always falls back cleanly
///   to IK4RUS's native Start Menu &amp; shallow user-folder indexer when Everything is absent.
/// </summary>
public static class EverythingIpcProbe
{
    private const string EverythingIpcWindowClass = "EVERYTHING_TASKBAR_NOTIFICATION";

    public static EverythingAvailabilityStatus ProbeReadOnly()
    {
        IntPtr ipcHwnd = IntPtr.Zero;
        try
        {
            ipcHwnd = NativeMethods.FindWindow(EverythingIpcWindowClass, null);
        }
        catch { }

        bool running = ipcHwnd != IntPtr.Zero;
        string? dllPath = FindExistingEverythingDll();
        bool hasDll = dllPath is not null;

        string summary = running
            ? (hasDll ? "Everything IPC active + local SDK DLL detected" : "Everything IPC active (no local SDK DLL; using native IK4RUS index)")
            : "Everything not running (using native IK4RUS index)";

        return new EverythingAvailabilityStatus(running, hasDll, dllPath, summary);
    }

    private static string? FindExistingEverythingDll()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "Everything64.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Everything", "Everything64.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Everything 1.5a", "Everything64.dll")
        ];

        foreach (string path in candidates)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    return path;
            }
            catch { }
        }
        return null;
    }
}
