using System.IO;
using System.Runtime.InteropServices;

namespace IK4RUS.Desktop.Core.Downloads;

/// <summary>
/// Resolves real Windows Known Folders via official Shell32 SHGetKnownFolderPath API
/// (never hardcodes C:\Users\...\Downloads).
/// </summary>
public static class KnownFolderResolver
{
    // Official Windows FOLDERID_Downloads: {374DE290-123F-4565-9164-39C4925E467B}
    private static readonly Guid FolderIdDownloads = new("374DE290-123F-4565-9164-39C4925E467B");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(
        [MarshalAs(UnmanagedType.LPStruct)] Guid rfid,
        uint dwFlags,
        IntPtr hToken,
        out IntPtr ppszPath);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr pv);

    public static string? TryGetDownloadsFolderPath()
    {
        IntPtr ptr = IntPtr.Zero;
        try
        {
            int hr = SHGetKnownFolderPath(FolderIdDownloads, 0, IntPtr.Zero, out ptr);
            if (hr == 0 && ptr != IntPtr.Zero)
            {
                string? path = Marshal.PtrToStringUni(ptr);
                if (!string.IsNullOrWhiteSpace(path))
                    return Path.GetFullPath(path);
            }
        }
        catch
        {
            // Fallback below
        }
        finally
        {
            if (ptr != IntPtr.Zero)
                CoTaskMemFree(ptr);
        }

        string fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");
        return Directory.Exists(fallback) ? fallback : null;
    }
}
