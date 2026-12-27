using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace IK4RUS.Desktop.Core;

/// <summary>
/// Reads canonical product, version, build, and runtime process diagnostics directly from assembly
/// and OS metadata so no UI or diagnostic surface ever relies on hardcoded version literals.
/// </summary>
public static class AppVersionInfo
{
    private static readonly Assembly EntryAssembly = typeof(AppVersionInfo).Assembly;

    public static DateTime ProcessStartUtc { get; } = ResolveProcessStartUtc();

    public static Version CurrentVersion { get; } = ResolveVersion();

    /// <summary>
    /// Short numeric version such as "0.3.5" or "0.3".
    /// </summary>
    public static string ShortVersion { get; } = FormatShort(CurrentVersion);

    /// <summary>
    /// Display version such as "V1.0-RC" or "V1.0".
    /// </summary>
    public static string DisplayVersion { get; } = ResolveDisplayVersion();

    /// <summary>
    /// Full semantic version string from assembly metadata (e.g. "0.3.5").
    /// </summary>
    public static string FullVersion { get; } = $"{CurrentVersion.Major}.{CurrentVersion.Minor}.{Math.Max(0, CurrentVersion.Build)}";

    /// <summary>
    /// Deterministic build number derived from assembly FileVersion + PE build date.
    /// </summary>
    public static string BuildNumber { get; } = ResolveBuildNumber();

    public static string ProductName { get; } =
        EntryAssembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "IK4RUS Desktop";

    public static string ExecutablePath { get; } = ResolveExecutablePath();

    public static int ProcessId => Environment.ProcessId;

    public static TimeSpan Uptime => DateTime.UtcNow - ProcessStartUtc;

    public static string FormatUptime(TimeSpan uptime)
    {
        if (uptime.TotalDays >= 1)
            return $"{(int)uptime.TotalDays}g {uptime.Hours:D2}s {uptime.Minutes:D2}d {uptime.Seconds:D2}sn";
        if (uptime.TotalHours >= 1)
            return $"{(int)uptime.TotalHours:D2}:{uptime.Minutes:D2}:{uptime.Seconds:D2}";
        return $"{uptime.Minutes:D2}:{uptime.Seconds:D2}";
    }

    private static DateTime ResolveProcessStartUtc()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            return p.StartTime.ToUniversalTime();
        }
        catch
        {
            return DateTime.UtcNow;
        }
    }

    private static string ResolveExecutablePath()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
                return Environment.ProcessPath;
        }
        catch { }

        try
        {
            using var p = Process.GetCurrentProcess();
            if (!string.IsNullOrWhiteSpace(p.MainModule?.FileName))
                return p.MainModule.FileName;
        }
        catch { }

        return Path.Combine(AppContext.BaseDirectory, "IK4RUS.Desktop.exe");
    }

    private static string ResolveBuildNumber()
    {
        var asmVer = EntryAssembly.GetName().Version;
        string rev = asmVer is not null ? $"{asmVer.Major}.{asmVer.Minor}.{Math.Max(0, asmVer.Build)}.{Math.Max(0, asmVer.Revision)}" : FullVersion + ".0";
        try
        {
            string exe = ResolveExecutablePath();
            if (File.Exists(exe))
            {
                var wt = File.GetLastWriteTimeUtc(exe);
                return $"{rev} ({wt:yyyyMMdd.HHmm} UTC)";
            }
        }
        catch { }
        return rev;
    }

    private static Version ResolveVersion()
    {
        string? infoVer = EntryAssembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            string clean = infoVer.Split('+')[0].Split('-')[0].Trim();
            if (Version.TryParse(clean, out var parsed))
                return Normalize(parsed);
        }

        var asmVer = EntryAssembly.GetName().Version;
        return asmVer is not null ? Normalize(asmVer) : new Version(0, 3, 5);
    }

    private static Version Normalize(Version v) =>
        new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));

    private static string FormatShort(Version v) =>
        v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";

    private static string ResolveDisplayVersion()
    {
        string? infoVer = EntryAssembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            string noBuildMeta = infoVer.Split('+')[0].Trim();
            int dashIdx = noBuildMeta.IndexOf('-');
            if (dashIdx > 0 && dashIdx < noBuildMeta.Length - 1)
            {
                string pre = noBuildMeta[(dashIdx + 1)..];
                if (pre.StartsWith("rc.", StringComparison.OrdinalIgnoreCase) && int.TryParse(pre[3..], out int rcNum) && rcNum >= 2)
                    return $"V{ShortVersion}-RC{rcNum}";
                if (pre.StartsWith("rc", StringComparison.OrdinalIgnoreCase))
                    return $"V{ShortVersion}-RC";
                return $"V{ShortVersion}-{pre.ToUpperInvariant()}";
            }
        }
        return "V" + ShortVersion;
    }
}
