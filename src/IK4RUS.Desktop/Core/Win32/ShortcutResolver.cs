using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace IK4RUS.Desktop.Core.Win32;

public sealed record ResolvedShortcut(
    string ShortcutPath,
    string TargetPath,
    string Arguments,
    string WorkingDirectory,
    string Description,
    string IconLocation,
    int IconIndex);

/// <summary>
/// Read-only Windows Shell Link (.lnk) resolver using standard COM IShellLinkW + IPersistFile.
/// Extracts target path, arguments, working directory, description, and explicit icon location.
/// </summary>
public static class ShortcutResolver
{
    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out ushort pwHotkey);
        void SetHotkey(ushort wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig]
        int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    public static ResolvedShortcut? Resolve(string lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath))
            return null;

        IShellLinkW? link = null;
        try
        {
            link = (IShellLinkW)new ShellLink();
            var persistFile = (IPersistFile)link;
            persistFile.Load(lnkPath, 0); // STGM_READ

            var target = new StringBuilder(520);
            var args = new StringBuilder(520);
            var workDir = new StringBuilder(520);
            var desc = new StringBuilder(260);
            var iconLoc = new StringBuilder(520);

            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            link.GetArguments(args, args.Capacity);
            link.GetWorkingDirectory(workDir, workDir.Capacity);
            link.GetDescription(desc, desc.Capacity);
            link.GetIconLocation(iconLoc, iconLoc.Capacity, out int iconIndex);

            string resolvedTarget = Environment.ExpandEnvironmentVariables(target.ToString().Trim());
            string resolvedIcon = Environment.ExpandEnvironmentVariables(iconLoc.ToString().Trim());

            return new ResolvedShortcut(
                ShortcutPath: lnkPath,
                TargetPath: resolvedTarget,
                Arguments: args.ToString().Trim(),
                WorkingDirectory: workDir.ToString().Trim(),
                Description: desc.ToString().Trim(),
                IconLocation: resolvedIcon,
                IconIndex: iconIndex);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (link is not null && Marshal.IsComObject(link))
            {
                Marshal.ReleaseComObject(link);
            }
        }
    }

    /// <summary>
    /// Creates a standard Windows Shell Link (.lnk) using native COM IShellLinkW + IPersistFile
    /// (zero scripting host / zero shell injection). Strictly writes only to an explicitly supplied destination path.
    /// </summary>
    public static bool TryCreateShortcut(
        string targetPath,
        string destinationLnkPath,
        string? arguments = null,
        string? workingDirectory = null,
        string? description = null)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || string.IsNullOrWhiteSpace(destinationLnkPath))
            return false;

        string fullTarget;
        string fullDest;
        try
        {
            fullTarget = Path.GetFullPath(targetPath);
            fullDest = Path.GetFullPath(destinationLnkPath);
        }
        catch { return false; }

        if (!File.Exists(fullTarget) && !Directory.Exists(fullTarget))
            return false;
        if (!fullDest.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            fullDest += ".lnk";

        IShellLinkW? link = null;
        try
        {
            string? dir = Path.GetDirectoryName(fullDest);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            link = (IShellLinkW)new ShellLink();
            link.SetPath(fullTarget);
            if (!string.IsNullOrWhiteSpace(arguments)) link.SetArguments(arguments);
            string workDir = !string.IsNullOrWhiteSpace(workingDirectory)
                ? workingDirectory
                : (File.Exists(fullTarget) ? Path.GetDirectoryName(fullTarget) ?? string.Empty : fullTarget);
            if (!string.IsNullOrWhiteSpace(workDir)) link.SetWorkingDirectory(workDir);
            if (!string.IsNullOrWhiteSpace(description)) link.SetDescription(description);

            var persistFile = (IPersistFile)link;
            persistFile.Save(fullDest, fRemember: true);
            return File.Exists(fullDest);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (link is not null && Marshal.IsComObject(link))
            {
                Marshal.ReleaseComObject(link);
            }
        }
    }
}
