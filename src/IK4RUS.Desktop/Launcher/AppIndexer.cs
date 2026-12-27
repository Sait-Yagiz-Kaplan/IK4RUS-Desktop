using System.IO;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Launcher;

/// <summary>
/// Read-only installed application indexer using standard Windows Start Menu Programs folders.
/// Never performs full-disk scanning or modifies system files.
/// </summary>
public sealed class AppIndexer
{
    private static readonly string[] ExcludedNameTokens =
    [
        "uninstall",
        "readme",
        "license",
        "manual",
        "documentation",
        "release notes",
        "help",
        "website",
        "visit ",
        "command prompt here"
    ];

    private readonly object _sync = new();
    private List<LaunchItem> _indexedApps = [];

    public int Count
    {
        get { lock (_sync) return _indexedApps.Count; }
    }

    public IReadOnlyList<LaunchItem> GetSnapshot()
    {
        lock (_sync)
        {
            return _indexedApps.ToList();
        }
    }

    public Task<int> IndexAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var results = new List<LaunchItem>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string[] roots =
            [
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs)
            ];

            foreach (string root in roots.Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnumerateShortcuts(root, results, seenNames, cancellationToken);
            }

            results.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));

            lock (_sync)
            {
                _indexedApps = results;
            }
            return results.Count;
        }, cancellationToken);
    }

    private static void EnumerateShortcuts(
        string rootDir,
        List<LaunchItem> results,
        HashSet<string> seenNames,
        CancellationToken ct)
    {
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(rootDir, "*.lnk", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                MaxRecursionDepth = 5
            });
        }
        catch
        {
            return;
        }

        foreach (string lnkPath in files)
        {
            ct.ThrowIfCancellationRequested();

            string name = Path.GetFileNameWithoutExtension(lnkPath).Trim();
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (ShouldExclude(name)) continue;
            if (!seenNames.Add(name)) continue;

            var resolved = ShortcutResolver.Resolve(lnkPath);
            string target = resolved?.TargetPath ?? string.Empty;

            if (!string.IsNullOrEmpty(target))
            {
                string ext = Path.GetExtension(target).ToLowerInvariant();
                if (ext is ".chm" or ".hlp" or ".txt" or ".pdf" or ".url" or ".html")
                    continue;
            }

            string subtitle = !string.IsNullOrWhiteSpace(resolved?.Description)
                ? resolved.Description.Trim()
                : string.Empty;

            results.Add(new LaunchItem
            {
                Id = $"app:{lnkPath.ToLowerInvariant()}",
                Title = name,
                Subtitle = subtitle,
                Kind = LaunchItemKind.App,
                Target = lnkPath,
                // Keep .lnk path first so IShellItemImageFactory extracts high-res shortcut/UWP icons accurately
                IconPath = lnkPath,
                CanPin = true
            });
        }
    }

    private static bool ShouldExclude(string name)
    {
        foreach (string token in ExcludedNameTokens)
        {
            if (name.Contains(token, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
