using System.Diagnostics;
using System.IO;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Launcher;

public sealed record SearchResponse(
    string Query,
    CalculationResult? Calculation,
    IReadOnlyList<LaunchItem> Items);

/// <summary>
/// Asynchronous search, Turkish-diacritics fuzzy ranking, frequency/favorite boosting, and execution engine.
/// </summary>
public sealed class SearchEngine
{
    private readonly AppIndexer _appIndexer;
    private readonly SettingsStore _settingsStore;
    private readonly CurrencyConversionService _currencyService;

    // Phase 16 Performance Optimization: pre-folded caches avoiding per-keystroke allocations & disk I/O
    private sealed record PreFoldedBuiltInEntry(LaunchItem Item, string FoldedTitle, string FoldedKeywords);
    private sealed record PreFoldedAppEntry(LaunchItem Item, string FoldedTitle, string FoldedSubtitle);
    private sealed record ShallowFileEntry(string Name, string FoldedName, string FullPath, string CompactPath, bool IsDirectory, string ItemId);

    private readonly object _cacheGate = new();
    private string? _cachedBuiltInLang;
    private List<PreFoldedBuiltInEntry>? _cachedBuiltInEntries;
    private IReadOnlyList<LaunchItem>? _lastAppSnapshotRef;
    private List<PreFoldedAppEntry>? _cachedAppEntries;
    private List<ShallowFileEntry>? _cachedShallowFiles;
    private long _shallowFilesCachedAtTickMs;
    private const int ShallowFileCacheTtlMs = 15_000;
    private const int MaxShallowEntriesPerRoot = 256;

    /// <summary>
    /// Optional safe internal command router for ik4rus:// URIs (themes, profiles, focus, timer, tasks, notes, widgets, weather, calendar, audio, workspace, shelf, clipboard, system, window switch).
    /// Strictly handles built-in app actions; NEVER executes arbitrary shell commands.
    /// </summary>
    public Func<string, (bool Success, string Message)>? InternalCommandRouter { get; set; }
    public Func<IReadOnlyList<(string Id, string Text, bool IsPinned)>>? ClipboardHistoryProvider { get; set; }
    public Func<IReadOnlyList<(string Id, string Name, bool IsPinned, int Count, bool IsActive)>>? ShelfListProvider { get; set; }
    public Func<IReadOnlyList<(string Id, string Title, bool IsCompleted, string Priority)>>? TasksSearchProvider { get; set; }
    public Func<IReadOnlyList<(string Id, string Title, string Body)>>? NotesSearchProvider { get; set; }
    public CurrencyConversionService CurrencyService => _currencyService;

    /// <summary>
    /// Optional user-defined quick aliases (e.g. "cc" -> "ik4rus://control-center", "ws" -> "ik4rus://workspaces").
    /// Strictly data-only safe targets; never executes arbitrary shell commands.
    /// </summary>
    public Dictionary<string, (string Title, string Target, string IconKey)> CustomAliases { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cc"] = ("Control Center", "ik4rus://control-center", "IconSettings"),
        ["ws"] = ("IK4RUS Workspaces", "ik4rus://workspaces", "IconWorkspace"),
        ["tm"] = ("Task Manager", "taskmgr.exe", "IconActivity"),
        ["st"] = ("IK4RUS Settings", "ik4rus://settings", "IconSettings"),
        ["th"] = ("Theme Studio", "ik4rus://settings/themes", "IconPalette"),
        ["sm"] = ("System Monitor", "ik4rus://system-monitor", "IconCpu"),
        ["nf"] = ("Notification Hub", "ik4rus://notifications", "IconBell")
    };

    /// <summary>
    /// Validates and persists a user-defined Command Space quick alias (strictly data-only safe targets, zero shell injection).
    /// </summary>
    public bool TrySetUserAlias(string rawKey, string rawTarget, out string message)
    {
        string key = (rawKey ?? string.Empty).Trim().ToLowerInvariant();
        string target = (rawTarget ?? string.Empty).Trim();
        if (key.Length < 1 || key.Length > 24 || !key.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'))
        {
            message = "Takma ad 1-24 harf/rakam olmalıdır.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(target) || target.IndexOfAny(['|', '&', ';', '`', '$', '\r', '\n']) >= 0)
        {
            message = "Geçersiz veya güvensiz hedef.";
            return false;
        }
        bool allowedScheme = target.StartsWith("ik4rus://", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || Path.IsPathRooted(target)
            || target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        if (!allowedScheme)
        {
            message = "Hedef ik4rus://, ms-settings:, https://, .exe veya tam yol olmalıdır.";
            return false;
        }
        _settingsStore.Update(s =>
        {
            s.CommandSpaceCustomAliases ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            s.CommandSpaceCustomAliases[key] = target;
        });
        message = "OK";
        return true;
    }

    public bool RemoveUserAlias(string rawKey)
    {
        string key = (rawKey ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(key)) return false;
        bool removed = false;
        _settingsStore.Update(s =>
        {
            if (s.CommandSpaceCustomAliases is not null)
                removed = s.CommandSpaceCustomAliases.Remove(key);
        });
        return removed;
    }

    public IReadOnlyDictionary<string, string> GetUserAliases() =>
        _settingsStore.Current.CommandSpaceCustomAliases ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Safely opens the containing folder of a file/folder LaunchItem in Explorer (/select) with zero shell injection.
    /// </summary>
    public static bool TryOpenContainingLocation(LaunchItem item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Target)) return false;
        try
        {
            string full = Path.GetFullPath(item.Target);
            if (File.Exists(full))
            {
                var psi = new ProcessStartInfo { FileName = "explorer.exe", UseShellExecute = false };
                psi.ArgumentList.Add($"/select,{full}");
                Process.Start(psi);
                return true;
            }
            if (Directory.Exists(full))
            {
                var psi = new ProcessStartInfo { FileName = "explorer.exe", UseShellExecute = false };
                psi.ArgumentList.Add(full);
                Process.Start(psi);
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Safely opens the standard Windows Explorer Properties dialog for a local file or folder.
    /// Zero arbitrary shell execution; strictly validates that the local path exists first.
    /// </summary>
    public static bool TryShowFileProperties(LaunchItem item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Target)) return false;
        try
        {
            string full = Path.GetFullPath(item.Target);
            if (!File.Exists(full) && !Directory.Exists(full)) return false;
            var psi = new ProcessStartInfo
            {
                FileName = full,
                Verb = "properties",
                UseShellExecute = true
            };
            Process.Start(psi);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Flow Launcher / PowerToys Run-inspired adaptive ranking boost combining launch frequency
    /// with exponential time-decay recency (72-hour decay constant) so recently used targets win cleanly.
    /// </summary>
    public static int ComputeAdaptiveUsageBoost(int launchCount, DateTime? lastLaunchedUtc, DateTime utcNow, int maxBoost = 280)
    {
        if (launchCount <= 0) return 0;
        double freqPart = Math.Min(launchCount * 24.0, maxBoost * 0.65);
        double recencyPart = 0.0;
        if (lastLaunchedUtc.HasValue)
        {
            double ageHours = Math.Max(0.0, (utcNow - lastLaunchedUtc.Value).TotalHours);
            recencyPart = (maxBoost * 0.45) * Math.Exp(-ageHours / 72.0);
        }
        return Math.Clamp((int)Math.Round(freqPart + recencyPart), 0, maxBoost);
    }

    private int GetAdaptiveUsageBoost(string itemId, DateTime utcNow, int maxBoost)
    {
        var (count, lastUtc) = _settingsStore.GetLaunchRecencyInfo(itemId);
        return ComputeAdaptiveUsageBoost(count, lastUtc, utcNow, maxBoost);
    }

    public static EverythingAvailabilityStatus ProbeOptionalEverythingIndex() =>
        EverythingIpcProbe.ProbeReadOnly();

    /// <summary>
    /// Invalidates cached built-in and shallow folder search entries (e.g. after language change or tests).
    /// </summary>
    public void InvalidateSearchCaches()
    {
        lock (_cacheGate)
        {
            _cachedBuiltInLang = null;
            _cachedBuiltInEntries = null;
            _lastAppSnapshotRef = null;
            _cachedAppEntries = null;
            _cachedShallowFiles = null;
            _shallowFilesCachedAtTickMs = 0;
        }
    }

    public SearchEngine(AppIndexer appIndexer, SettingsStore settingsStore)
    {
        _appIndexer = appIndexer;
        _settingsStore = settingsStore;
        _currencyService = new CurrencyConversionService(settingsStore.DataDirectory)
        {
            NetworkEnabled = settingsStore.Current.EnableNetworkCurrency
        };
    }

    public IReadOnlyList<LaunchItem> GetQuickAccessItems()
    {
        var loc = LocalizationService.Instance;
        var items = new List<LaunchItem>();

        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrWhiteSpace(desktop) && Directory.Exists(desktop))
        {
            items.Add(new LaunchItem
            {
                Id = "quick:desktop",
                Title = loc.Get("cmd.quick.desktop"),
                Kind = LaunchItemKind.Folder,
                Target = desktop,
                CustomIconKey = "IconDesktop",
                CanPin = true,
                IsFavorite = _settingsStore.IsFavorite("quick:desktop")
            });
        }

        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!string.IsNullOrWhiteSpace(downloads) && Directory.Exists(downloads))
        {
            items.Add(new LaunchItem
            {
                Id = "quick:downloads",
                Title = loc.Get("cmd.quick.downloads"),
                Kind = LaunchItemKind.Folder,
                Target = downloads,
                CustomIconKey = "IconDownloads",
                CanPin = true,
                IsFavorite = _settingsStore.IsFavorite("quick:downloads")
            });
        }

        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(docs))
        {
            docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");
        }
        items.Add(new LaunchItem
        {
            Id = "quick:documents",
            Title = loc.Get("cmd.quick.documents"),
            Kind = LaunchItemKind.Folder,
            Target = docs,
            CustomIconKey = "IconDocuments",
            CanPin = true,
            IsFavorite = _settingsStore.IsFavorite("quick:documents")
        });

        items.Add(new LaunchItem
        {
            Id = "quick:win-settings",
            Title = loc.Get("cmd.quick.win_settings"),
            Kind = LaunchItemKind.Setting,
            Target = "ms-settings:",
            CustomIconKey = "IconWindows",
            CanPin = false
        });

        items.Add(new LaunchItem
        {
            Id = "action:ik4rus-settings",
            Title = loc.Get("cmd.quick.ik4rus_settings"),
            Kind = LaunchItemKind.Action,
            Target = "ik4rus://settings",
            CustomIconKey = "IconSettings",
            CanPin = false
        });

        return items;
    }

    public IReadOnlyList<LaunchItem> GetFavorites(int maxCount = 8, bool loadIconsSync = false)
    {
        return _settingsStore.Current.Favorites.Take(maxCount).Select(f =>
        {
            var kind = Enum.TryParse<LaunchItemKind>(f.Kind, true, out var parsed) ? parsed : LaunchItemKind.App;
            string? resolvedIconKey = !string.IsNullOrWhiteSpace(f.CustomIconKey)
                ? f.CustomIconKey
                : DesignSystem.IconKeyToGeometryConverter.InferFromTargetOrId(f.Target, f.Id);
            if (string.IsNullOrEmpty(resolvedIconKey)) resolvedIconKey = null;

            var item = new LaunchItem
            {
                Id = f.Id,
                Title = f.Title,
                Subtitle = CleanSubtitle(f.Title, f.Subtitle, kind),
                Kind = kind,
                Target = f.Target,
                Arguments = f.Arguments,
                WorkingDirectory = f.WorkingDirectory,
                IconPath = f.Target,
                CustomIconKey = resolvedIconKey,
                IsFavorite = true,
                CanPin = true
            };

            if (kind == LaunchItemKind.App)
            {
                if (IconExtractor.TryGetCached(f.Target, 96, out var cached))
                    item.AppIcon = cached;
                else if (loadIconsSync)
                    item.AppIcon = IconExtractor.GetIcon(f.Target, 96);
            }
            return item;
        }).ToList();
    }

    /// <summary>
    /// Returns up to 5 minimalist recent launches, strictly deduplicated against current Favorites.
    /// </summary>
    public IReadOnlyList<LaunchItem> GetRecentLaunches(int limit = 4, bool deduplicateFavorites = true, bool loadIconsSync = false)
    {
        var favIds = deduplicateFavorites
            ? _settingsStore.Current.Favorites.Select(f => f.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var favTargets = deduplicateFavorites
            ? _settingsStore.Current.Favorites.Where(f => !string.IsNullOrEmpty(f.Target)).Select(f => f.Target).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var list = new List<LaunchItem>(limit);
        foreach (var r in _settingsStore.Current.RecentLaunches)
        {
            if (list.Count >= limit) break;
            if (favIds.Contains(r.Id) || (!string.IsNullOrEmpty(r.Target) && favTargets.Contains(r.Target)))
                continue;

            var kind = Enum.TryParse<LaunchItemKind>(r.Kind, true, out var parsed) ? parsed : LaunchItemKind.App;
            string? resolvedIconKey = !string.IsNullOrWhiteSpace(r.CustomIconKey)
                ? r.CustomIconKey
                : DesignSystem.IconKeyToGeometryConverter.InferFromTargetOrId(r.Target, r.Id);
            if (string.IsNullOrEmpty(resolvedIconKey)) resolvedIconKey = null;

            var item = new LaunchItem
            {
                Id = r.Id,
                Title = r.Title,
                Subtitle = string.Empty, // Minimalist recent rows: clean title, no noisy paths/tags
                Kind = kind,
                Target = r.Target,
                Arguments = r.Arguments,
                WorkingDirectory = r.WorkingDirectory,
                IconPath = r.Target,
                CustomIconKey = resolvedIconKey,
                IsFavorite = _settingsStore.IsFavorite(r.Id),
                CanPin = true
            };

            if (kind == LaunchItemKind.App)
            {
                if (IconExtractor.TryGetCached(r.Target, 64, out var cached))
                    item.AppIcon = cached;
                else if (loadIconsSync)
                    item.AppIcon = IconExtractor.GetIcon(r.Target, 64);
            }
            list.Add(item);
        }

        return list;
    }

    public Task<SearchResponse> SearchAsync(string rawQuery, int maxResults = 16, CancellationToken ct = default)
    {
        return Task.Run(() => SearchInternal(rawQuery, maxResults, loadIconsSync: false, ct), ct);
    }

    public SearchResponse Search(string rawQuery, int maxResults = 16, bool loadIconsSync = false)
    {
        return SearchInternal(rawQuery, maxResults, loadIconsSync, CancellationToken.None);
    }

    private SearchResponse SearchInternal(string rawQuery, int maxResults, bool loadIconsSync, CancellationToken ct)
    {
        string query = (rawQuery ?? string.Empty).Trim();
        if (query.Length == 0)
        {
            return new SearchResponse(string.Empty, null, []);
        }

        ct.ThrowIfCancellationRequested();

        // Explicit web search prefix: "? query" or "web query"
        if (query.StartsWith("? ", StringComparison.Ordinal) || query.StartsWith("web ", StringComparison.OrdinalIgnoreCase))
        {
            string webQuery = query.StartsWith("? ", StringComparison.Ordinal) ? query[2..].Trim() : query[4..].Trim();
            if (webQuery.Length > 0)
            {
                return new SearchResponse(query, null, [CreateWebSearchItem(webQuery)]);
            }
        }

        // 1. Pure Calculator mode — ONE clean result plate, NOT duplicated as a second row!
        if (SafeCalculator.TryEvaluate(query, out var calc) && calc is not null)
        {
            return new SearchResponse(query, calc, []);
        }

        var scored = new List<(int Score, LaunchItem Item)>();

        // 1b. Unit Converter (e.g. "120 cm to in", "72 f c", "8 gb to mb", "25 cm inch")
        if (UnitConverter.TryConvert(query, out var unitConv) && unitConv is not null)
        {
            scored.Add((9800, new LaunchItem
            {
                Id = $"unit:{unitConv.CopyValue}",
                Title = unitConv.Expression,
                Subtitle = $"{unitConv.Category} · Enter ile kopyala ({unitConv.CopyValue})",
                Kind = LaunchItemKind.Calculator,
                CopyValue = unitConv.CopyValue,
                CustomIconKey = "IconSwap",
                CanPin = false
            }));
        }

        // 1b-2. Currency Converter (Command Space 3.0: e.g. "150 eur try" with source & update timestamp)
        _currencyService.NetworkEnabled = _settingsStore.Current.EnableNetworkCurrency;
        if (_currencyService.TryConvert(query, out var currConv) && currConv is not null)
        {
            scored.Add((9780, new LaunchItem
            {
                Id = $"currency:{currConv.SourceCurrency}:{currConv.TargetCurrency}:{currConv.CopyValue}",
                Title = currConv.FormattedExpression,
                Subtitle = $"{currConv.MetadataLine} · Enter ile kopyala",
                Kind = LaunchItemKind.Calculator,
                CopyValue = currConv.CopyValue,
                CustomIconKey = "IconSwap",
                CanPin = false
            }));
        }

        // 1c. Color Code Preview & HEX/RGB Converter (e.g. "#B5F5A2" or "rgb(181, 245, 162)")
        if (ColorQueryParser.TryParse(query, out var colorRes) && colorRes is not null)
        {
            scored.Add((9750, new LaunchItem
            {
                Id = $"color:{colorRes.Hex}",
                Title = $"{colorRes.Hex}  ·  {colorRes.Rgb}",
                Subtitle = $"{colorRes.Hsl} · Enter ile kopyala ({colorRes.CopyValue})",
                Kind = LaunchItemKind.Calculator,
                CopyValue = colorRes.CopyValue,
                AppIcon = colorRes.SwatchIcon,
                CustomIconKey = "IconPalette",
                CanPin = false
            }));
        }

        // 1d. Command Space 2.0 Quick Commands (> tema amethyst, > ses 35, > sessiz, > mikrofon kapat, > workspace developer, > shelf, > pano, > sistem, > bluetooth, > ayarlar)
        AddCommandPaletteMatches(query, scored);

        // 2. Explicit file or folder path (no disk scanning!)
        if (TryResolveExplicitPath(query, out var pathItem) && pathItem is not null)
        {
            scored.Add((9500, pathItem));
        }

        // 3. Direct ms-settings: URI input
        if (query.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            scored.Add((9400, new LaunchItem
            {
                Id = $"uri:{query.ToLowerInvariant()}",
                Title = query,
                Subtitle = LocalizationService.Instance.Get("cmd.uri.settings"),
                Kind = LaunchItemKind.Setting,
                Target = query,
                CanPin = true
            }));
        }

        ct.ThrowIfCancellationRequested();

        // Pre-fold query ONCE per search instead of repeatedly folding inside every candidate loop
        string foldedQuery = LocalizationService.FoldTurkish(query);
        DateTime searchUtcNow = DateTime.UtcNow;

        // 4. User-defined explicit Custom Commands
        foreach (var cmd in _settingsStore.Current.CustomCommands)
        {
            if (string.IsNullOrWhiteSpace(cmd.Name) || string.IsNullOrWhiteSpace(cmd.Target)) continue;
            int score = ScoreMatchPreFolded(
                foldedQuery,
                LocalizationService.FoldTurkish(cmd.Name),
                string.IsNullOrWhiteSpace(cmd.Description) ? string.Empty : LocalizationService.FoldTurkish(cmd.Description));
            if (score > 0)
            {
                string id = $"cmd:{cmd.Name.ToLowerInvariant()}";
                int freqBoost = GetAdaptiveUsageBoost(id, searchUtcNow, 240);
                int favBoost = _settingsStore.IsFavorite(id) ? 200 : 0;
                scored.Add((score + 120 + freqBoost + favBoost, new LaunchItem
                {
                    Id = id,
                    Title = cmd.Name,
                    Subtitle = string.IsNullOrWhiteSpace(cmd.Description) ? cmd.Target : cmd.Description,
                    Kind = LaunchItemKind.CustomCommand,
                    Target = cmd.Target,
                    Arguments = cmd.Arguments,
                    WorkingDirectory = cmd.WorkingDirectory,
                    IsFavorite = _settingsStore.IsFavorite(id),
                    CanPin = true
                }));
            }
        }

        // 5. Localized Windows Settings & Quick Folders & System Actions (cached & pre-folded per language)
        foreach (var entry in GetCachedBuiltInSearchEntries())
        {
            ct.ThrowIfCancellationRequested();
            int score = ScoreMatchPreFolded(foldedQuery, entry.FoldedTitle, entry.FoldedKeywords);
            if (score > 0)
            {
                int freqBoost = GetAdaptiveUsageBoost(entry.Item.Id, searchUtcNow, 240);
                int favBoost = _settingsStore.IsFavorite(entry.Item.Id) ? 200 : 0;
                scored.Add((score + 40 + freqBoost + favBoost, CloneWithFavorite(entry.Item)));
            }
        }

        // 6. Indexed Start Menu applications (cached & pre-folded per snapshot reference)
        foreach (var app in GetCachedPreFoldedApps())
        {
            ct.ThrowIfCancellationRequested();
            int score = ScoreMatchPreFolded(foldedQuery, app.FoldedTitle, app.FoldedSubtitle);
            if (score > 0)
            {
                int freqBoost = GetAdaptiveUsageBoost(app.Item.Id, searchUtcNow, 280);
                int favBoost = _settingsStore.IsFavorite(app.Item.Id) ? 240 : 0;
                scored.Add((score + freqBoost + favBoost, CloneWithFavorite(app.Item)));
            }
        }

        // 6b. Shallow local file & folder search in Desktop/Downloads/Documents (TTL-cached, bounded, zero per-keystroke disk crawl)
        if (query.Length >= 3 && !query.StartsWith(">", StringComparison.Ordinal) && !query.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            AddShallowUserFolderMatches(foldedQuery, scored, ct);
        }

        // Sort & deduplicate by Id and Target
        var topItems = scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.Title, StringComparer.OrdinalIgnoreCase)
            .GroupBy(x => x.Item.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First().Item)
            .GroupBy(x => string.IsNullOrEmpty(x.Target) ? x.Id : x.Target, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(maxResults)
            .ToList();

        // Populate already-cached icons synchronously (0ms); remaining icons are loaded asynchronously by ViewModel
        foreach (var item in topItems)
        {
            if (item.Kind == LaunchItemKind.App && item.AppIcon is null)
            {
                string iconTarget = string.IsNullOrEmpty(item.IconPath) ? item.Target : item.IconPath;
                if (IconExtractor.TryGetCached(iconTarget, 64, out var cached))
                {
                    item.AppIcon = cached;
                }
                else if (loadIconsSync)
                {
                    item.AppIcon = IconExtractor.GetIcon(iconTarget, 64);
                }
            }
        }

        // Append explicit Web Search option at bottom (never auto-opens without user confirmation)
        if (!query.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            topItems.Add(CreateWebSearchItem(query));
        }

        return new SearchResponse(query, null, topItems);
    }

    public (bool Success, string Message) Execute(LaunchItem item, Action? openSettingsCallback = null)
    {
        try
        {
            if ((item.Kind == LaunchItemKind.Calculator || string.IsNullOrWhiteSpace(item.Target)) && !string.IsNullOrEmpty(item.CopyValue))
            {
                System.Windows.Clipboard.SetText(item.CopyValue);
                return (true, item.CopyValue);
            }

            if (string.Equals(item.Target, "ik4rus://settings", StringComparison.OrdinalIgnoreCase))
            {
                openSettingsCallback?.Invoke();
                return (true, item.Title);
            }

            if (!string.IsNullOrWhiteSpace(item.Target) &&
                item.Target.StartsWith("ik4rus://", StringComparison.OrdinalIgnoreCase))
            {
                if (InternalCommandRouter is not null)
                    return InternalCommandRouter(item.Target);
                return (false, "Command router not attached");
            }

            if (string.IsNullOrWhiteSpace(item.Target))
            {
                return (false, "Empty target");
            }

            var psi = new ProcessStartInfo
            {
                FileName = item.Target,
                Arguments = item.Arguments,
                UseShellExecute = true
            };

            if (!string.IsNullOrWhiteSpace(item.WorkingDirectory) && Directory.Exists(item.WorkingDirectory))
            {
                psi.WorkingDirectory = item.WorkingDirectory;
            }

            Process.Start(psi);

            if (item.Kind is LaunchItemKind.App or LaunchItemKind.Folder or LaunchItemKind.Setting or LaunchItemKind.CustomCommand or LaunchItemKind.Action)
            {
                _settingsStore.RecordLaunch(new RecentLaunchEntry
                {
                    Id = item.Id,
                    Title = item.Title,
                    Subtitle = item.Subtitle,
                    Kind = item.Kind.ToString(),
                    Target = item.Target,
                    Arguments = item.Arguments,
                    WorkingDirectory = item.WorkingDirectory,
                    CustomIconKey = item.CustomIconKey
                });
            }

            return (true, item.Title);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Turkish-diacritics-aware, case-insensitive fuzzy scoring (exact -> prefix -> word-start -> substring -> initials -> fuzzy -> keyword/subtitle).
    /// </summary>
    public static int ScoreMatch(string query, string title, string subtitleOrKeywords)
    {
        if (string.IsNullOrWhiteSpace(query) || string.IsNullOrWhiteSpace(title)) return 0;

        string q = LocalizationService.FoldTurkish(query.Trim());
        string t = LocalizationService.FoldTurkish(title);
        string s = string.IsNullOrWhiteSpace(subtitleOrKeywords)
            ? string.Empty
            : LocalizationService.FoldTurkish(subtitleOrKeywords);
        return ScoreMatchPreFolded(q, t, s);
    }

    internal static int ScoreMatchPreFolded(string foldedQuery, string foldedTitle, string foldedSubtitleOrKeywords)
    {
        if (foldedQuery.Length == 0 || foldedTitle.Length == 0) return 0;

        if (foldedTitle == foldedQuery) return 1000;
        if (foldedTitle.StartsWith(foldedQuery, StringComparison.Ordinal)) return 820 - Math.Min(foldedTitle.Length, 80);

        int wordIdx = IndexOfWordPrefix(foldedTitle, foldedQuery);
        if (wordIdx >= 0) return 660 - wordIdx;

        int subIdx = foldedTitle.IndexOf(foldedQuery, StringComparison.Ordinal);
        if (subIdx >= 0) return 520 - subIdx * 2;

        if (foldedQuery.Length >= 2 && foldedQuery.Length <= 6 && MatchesInitials(foldedQuery, foldedTitle))
            return 480;

        int fuzzy = ScoreFuzzySubsequence(foldedQuery, foldedTitle);
        if (fuzzy > 0) return fuzzy;

        // V0.3 Typo tolerance via bounded Damerau-Levenshtein distance against title words
        int typoScore = ScoreTypoTolerance(foldedQuery, foldedTitle);
        if (typoScore > 0) return typoScore;

        if (foldedSubtitleOrKeywords.Length > 0 && foldedSubtitleOrKeywords.Contains(foldedQuery, StringComparison.Ordinal))
        {
            return 210;
        }

        return 0;
    }

    private static int IndexOfWordPrefix(string text, string prefix)
    {
        int start = 0;
        while (start < text.Length)
        {
            int spaceIdx = text.IndexOf(' ', start);
            if (spaceIdx < 0 || spaceIdx + 1 >= text.Length) return -1;
            if (text.AsSpan(spaceIdx + 1).StartsWith(prefix.AsSpan(), StringComparison.Ordinal))
                return spaceIdx;
            start = spaceIdx + 1;
        }
        return -1;
    }

    private static int ScoreTypoTolerance(string q, string title)
    {
        if (q.Length < 4 || q.Contains(' ')) return 0;
        int maxDist = q.Length >= 7 ? 2 : 1;
        var words = title.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string w in words)
        {
            if (Math.Abs(w.Length - q.Length) > maxDist) continue;
            int d = DamerauLevenshtein(q, w, maxDist);
            if (d <= maxDist)
                return 310 - d * 60;
        }
        return 0;
    }

    private static int DamerauLevenshtein(string a, string b, int limit)
    {
        int n = a.Length, m = b.Length;
        if (Math.Abs(n - m) > limit) return limit + 1;
        Span<int> prev2 = stackalloc int[m + 1];
        Span<int> prev1 = stackalloc int[m + 1];
        Span<int> curr = stackalloc int[m + 1];

        for (int j = 0; j <= m; j++) prev1[j] = j;

        for (int i = 1; i <= n; i++)
        {
            curr[0] = i;
            int rowMin = curr[0];
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int val = Math.Min(Math.Min(prev1[j] + 1, curr[j - 1] + 1), prev1[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    val = Math.Min(val, prev2[j - 2] + 1);
                curr[j] = val;
                if (val < rowMin) rowMin = val;
            }
            if (rowMin > limit) return limit + 1;
            prev1.CopyTo(prev2);
            curr.CopyTo(prev1);
        }
        return prev1[m];
    }

    private void AddCommandPaletteMatches(string rawQuery, List<(int Score, LaunchItem Item)> scored)
    {
        bool explicitPrefix = rawQuery.StartsWith('>');
        string cmdText = explicitPrefix ? rawQuery[1..].Trim() : rawQuery.Trim();
        string folded = LocalizationService.FoldTurkish(cmdText);
        bool tr = LocalizationService.Instance.IsTurkish;
        int prefixBoost = explicitPrefix ? 900 : 0;

        // 1. Direct volume command: "> ses 35" or "ses 35" / "volume 50"
        var parts = folded.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
        {
            var userAliases = _settingsStore.Current.CommandSpaceCustomAliases;
            if (userAliases is not null && userAliases.TryGetValue(parts[0], out string? userTarget) && !string.IsNullOrWhiteSpace(userTarget))
            {
                var kind = userTarget.StartsWith("ik4rus://", StringComparison.OrdinalIgnoreCase) ? LaunchItemKind.Action
                    : userTarget.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) ? LaunchItemKind.Setting
                    : userTarget.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? LaunchItemKind.WebSearch
                    : Directory.Exists(userTarget) ? LaunchItemKind.Folder
                    : LaunchItemKind.CustomCommand;
                scored.Add((9850 + prefixBoost, new LaunchItem
                {
                    Id = $"user-alias:{parts[0].ToLowerInvariant()}",
                    Title = $"{parts[0]} → {userTarget}",
                    Subtitle = tr ? $"Özel takma ad · {parts[0]}" : $"Custom alias · {parts[0]}",
                    Kind = kind,
                    Target = userTarget,
                    CustomIconKey = "IconCommand",
                    CanPin = true,
                    IsFavorite = _settingsStore.IsFavorite($"user-alias:{parts[0].ToLowerInvariant()}")
                }));
            }
            else if (CustomAliases.TryGetValue(parts[0], out var aliasEntry))
            {
                scored.Add((9800 + prefixBoost, new LaunchItem
                {
                    Id = $"alias:{parts[0].ToLowerInvariant()}",
                    Title = aliasEntry.Title,
                    Subtitle = tr ? $"Kısayol takma adı · {parts[0]}" : $"Quick alias · {parts[0]}",
                    Kind = LaunchItemKind.Action,
                    Target = aliasEntry.Target,
                    CustomIconKey = aliasEntry.IconKey,
                    CanPin = true,
                    IsFavorite = _settingsStore.IsFavorite($"alias:{parts[0].ToLowerInvariant()}")
                }));
            }
        }
        if (parts.Length == 2 && (parts[0] is "ses" or "vol" or "volume") && int.TryParse(parts[1], out int pct))
        {
            int clamped = Math.Clamp(pct, 0, 100);
            scored.Add((9600 + prefixBoost, new LaunchItem
            {
                Id = $"cmd:vol:{clamped}",
                Title = tr ? $"Ses düzeyini %{clamped} yap" : $"Set master volume to {clamped}%",
                Subtitle = tr ? "Ana ses düzeyi · Komut" : "Master audio volume · Command",
                Kind = LaunchItemKind.Action,
                Target = $"ik4rus://audio/volume/{clamped}",
                CustomIconKey = "IconVolume",
                CanPin = false
            }));
        }

        // 2. Built-in IK4RUS 2.0 quick commands (strictly safe internal URIs)
        (string Id, string TitleTr, string TitleEn, string SubTr, string SubEn, string Target, string Icon, string Keywords)[] quickCmds =
        [
            ("cmd:mute", "Sesi kapat / aç (Sessiz)", "Toggle Master Mute", "Ana ses çıkışı", "Master audio output", "ik4rus://audio/mute", "IconVolumeMute", "sessiz mute ses kapat ac"),
            ("cmd:mic-mute", "Mikrofonu kapat", "Mute Microphone", "Varsayılan giriş cihazı", "Default capture device", "ik4rus://audio/mic-mute", "IconMic", "mikrofon kapat mic mute"),
            ("cmd:mic-unmute", "Mikrofonu aç", "Unmute Microphone", "Varsayılan giriş cihazı", "Default capture device", "ik4rus://audio/mic-unmute", "IconMic", "mikrofon ac mic unmute"),
            ("cmd:shelf", "IK4RUS Shelf", "IK4RUS Shelf", "Geçici dosya rafını aç/kapat (Alt+Shift+S)", "Toggle file staging shelf (Alt+Shift+S)", "ik4rus://shelf", "IconShelf", "shelf raf dosya tasi"),
            ("cmd:clipboard", "IK4RUS Pano", "IK4RUS Clipboard", "Yerel pano geçmişi yöneticisi (Alt+V)", "Local clipboard history manager (Alt+V)", "ik4rus://clipboard", "IconClipboard", "pano clipboard gecmis kopya"),
            ("cmd:lyrics", "Şarkı Sözleri Katmanı", "Lyrics Overlay", "Senkronize şarkı sözleri, .LRC içe aktarma ve gecikme ayarı", "Synced lyrics overlay, .LRC import & offset controls", "ik4rus://lyrics", "IconMusic", "lyrics sarki sozu lrc muzik"),
            ("cmd:downloads", "Akıllı İndirmeler", "Smart Downloads", "Tamamlanan indirmeler, filtreler ve güvenli ZIP çıkarıcı", "Completed downloads, filters & safe ZIP extractor", "ik4rus://downloads", "IconFolder", "downloads indirilenler indirme zip"),
            ("cmd:audio-focus", "Audio Focus · Ses Odaklama (Duck)", "Audio Focus · Toggle Ducking", "Öncelikli uygulama için diğer sesleri güvenli kıs / geri yükle", "Safely duck/restore other app sessions (delta-safe)", "ik4rus://audio/focus/toggle", "IconAudioFocus", "audio focus duck ses odak discord kisma"),
            ("cmd:notifications", "Bildirim Merkezi", "Notification Hub", "Bildirim geçmişi, arama, sabitleme ve sessiz kuyruk", "Notification history, search, pin & quiet queue", "ik4rus://notifications", "IconBell", "bildirim bildirimler notifications hub gecmis sessiz"),
            ("cmd:notifications-quiet", "Bildirim · Sessiz Mod (Rahatsız Etme)", "Notifications · Toggle Quiet Mode", "Bildirimleri Dynamic Core yerine sessiz kuyruğa yönlendir", "Route notifications to quiet queue without popup interruption", "ik4rus://notifications/quiet", "IconBell", "sessiz quiet dnd rahatsiz etme bildirim"),
            ("cmd:switcher", "App Switcher 2.0 · Pencere Değiştirici", "App Switcher 2.0 · Open Windows", "DWM canlı önizleme, monitör grubu, arama ve MRU (Windows Alt+Tab korunur)", "DWM live thumbnails, monitor groups, search & MRU (preserves Alt+Tab)", "ik4rus://switcher", "IconWindows", "switcher pencere degistirici window app switch alt tab mru"),
            ("cmd:dock-toggle", "IK4RUS Dock · Bağımsız Dock Aç / Kapat", "IK4RUS Dock · Toggle Standalone Dock", "İsteğe bağlı geri alınabilir masaüstü dock (Explorer/görev çubuğuna dokunmaz)", "Optional reversible standalone dock (never touches Explorer/taskbar)", "ik4rus://dock/toggle", "IconWindows", "dock taskbar bar panel uygulama cubugu"),
            ("cmd:pip-current", "Universal PiP · Aktif Pencereyi Sabitle", "Universal PiP · Pin Active Window", "Güvenli DWM canlı küçük resim modu (kırpma, opaklık, click-through)", "Safe DWM live-thumbnail mode (crop, opacity, click-through)", "ik4rus://pip/foreground", "IconWindows", "pip picture in picture kucuk resim kirp crop lock"),
            ("cmd:pip-normal", "Universal PiP · Tıklama Geçirgenliği Kaldır", "Universal PiP · Restore Interactive Input", "Click-through modundaki tüm PiP pencerelerini tekrar tıklanabilir yap", "Make all click-through PiP windows interactive again", "ik4rus://pip/restore-input", "IconWindows", "pip normal click through tiklama geri al"),
            ("cmd:pip-close-all", "Universal PiP · Tüm PiP Pencerelerini Kapat", "Universal PiP · Close All PiP Windows", "Tüm açık Universal PiP oturumlarını temiz kapat", "Cleanly close all open Universal PiP sessions", "ik4rus://pip/close-all", "IconWindows", "pip kapat close all"),
            ("cmd:capture", "Screen Capture Studio · Ekran Görüntüsü", "Screen Capture Studio", "Bölge/pencere/monitör yakalama, kalıcı sansür, OCR ve düzenleyici (Alt+Shift+X)", "Region/window/monitor capture, permanent redaction, local OCR & editor (Alt+Shift+X)", "ik4rus://capture", "IconCamera", "capture screenshot ekran goruntusu yakala kirp sansur ocr"),
            ("cmd:recorder", "Screen Recorder & Instant Replay", "Screen Recorder & Instant Replay", "Açık izinli H.264 ekran kaydı, görünür gösterge ve sınırlı Instant Replay", "Explicit opt-in H.264 recorder, visible indicator & bounded Instant Replay", "ik4rus://recorder", "IconCamera", "recorder ekran kayit video mp4 h264 kayitci"),
            ("cmd:replay-save", "Instant Replay · Son Klibi Kaydet", "Instant Replay · Save Clip Now", "Aktif Instant Replay tamponundaki son saniyeleri MP4 olarak kaydet (Alt+Shift+F10)", "Flush active Instant Replay ring buffer to MP4 (Alt+Shift+F10)", "ik4rus://replay/save", "IconCamera", "replay instant replay klip kaydet video"),
            ("cmd:sysmon", "Sistem İzleyici", "System Monitor", "CPU, GPU, ayrılmış VRAM, RAM, Disk", "CPU, GPU, dedicated VRAM, RAM, Disk", "ik4rus://system-monitor", "IconCpu", "sistem izleyici monitor cpu gpu vram"),
            ("cmd:themes", "Theme Studio · Temalar", "Theme Studio · Themes", "16 tema, canlı önizleme ve özel editör", "16 themes, live preview & custom editor", "ik4rus://settings/themes", "IconPalette", "temalar theme studio renk gorunum"),
            ("cmd:workspaces", "IK4RUS Workspaces", "IK4RUS Workspaces", "Masaüstü düzenleri (Alt+Shift+W)", "Desktop workspace layouts (Alt+Shift+W)", "ik4rus://workspaces", "IconWorkspace", "workspace masaustu duzen developer gaming study"),
            ("cmd:layout-undo", "Masaüstü Düzen Hafızası · Son Düzeni Geri Al", "Desktop Layout Memory · Undo Last Restore", "Son pencere düzeni değişimini güvenli geri al", "Safely undo the last desktop window layout restore", "ik4rus://layout/undo", "IconWorkspace", "layout duzen hafiza geri al undo pencere"),
            ("cmd:spaces", "Masaüstü Alanları (Desktop Spaces)", "Desktop Spaces · Manage & Switch", "Bağımsız widget, tema ve pencere alanlarını yönet", "Manage independent widget, theme & window spaces", "ik4rus://settings/workspaces", "IconWorkspace", "space spaces alan masaustu alanlari"),
            ("cmd:space-prev", "Masaüstü Alanları · Önceki Alana Dön", "Desktop Spaces · Switch to Previous Space", "Bir önceki aktif masaüstü alanına geri dön", "Switch back to the previous desktop space", "ik4rus://space/previous", "IconWorkspace", "space alan onceki previous geri"),
            ("cmd:space-rollback", "Masaüstü Alanları · Son Geçişi Geri Al", "Desktop Spaces · Rollback Last Switch", "Son masaüstü alanı geçişini tema, widget ve pencere düzeniyle geri al", "Roll back the last desktop space switch including theme, widgets & layout", "ik4rus://space/rollback", "IconWorkspace", "space rollback alan geri al desktop spaces"),
            ("cmd:workspace-memory", "Çalışma Alanı Hafızası · Oturum Geri Yükleme", "Workspace Memory · Session Restore Preview", "Yeniden başlatma güvenli uygulama kimlikleri, önizleme ve tek kullanımlık onay", "Restart-safe app identities, dry-run preview & one-time consent", "ik4rus://settings/workspaces", "IconWorkspace", "workspace memory calisma alani hafiza oturum geri yukle"),
            ("cmd:gaming-mode", "Oyun Modu (Gaming Mode) · Aç / Kapat", "Gaming Mode · Toggle Manual Gaming Mode", "Tam ekran/izin listesi oyun algılama ve geri alınabilir kaynak duraklatma", "Fullscreen/allowlist game detection & reversible resource suspension", "ik4rus://gaming/toggle", "IconSpark", "gaming mode oyun modu fps performans bastir"),
            ("cmd:dynamic-wallpaper", "Dinamik Duvar Kâğıdı · Prosedürel Katman", "Dynamic Wallpaper · Procedural Layer Studio", "Saat ve yerel önbellek hava durumu uyumlu hafif animasyonlu duvar kâğıdı", "Lightweight time & cached-weather aware animated procedural wallpaper", "ik4rus://settings/appearance", "IconPalette", "dynamic wallpaper canli duvar kagidi aurora hava durumu prosedurel"),
            ("cmd:ambient-lighting", "Ortam Aydınlatması (Ambient Lighting)", "Ambient Lighting · Opt-in Screen Palette", "Açık onaylı geçici monitör renk örnekleme ve DRM korumalı tema uyumu", "Explicit opt-in transient monitor color sampling with DRM guard", "ik4rus://settings/appearance", "IconPalette", "ambient lighting ortam aydinlatma ekran renk palet"),
            ("cmd:ambient-stop", "Ortam Aydınlatması · Örneklemeyi Durdur", "Ambient Lighting · Stop Capture Session", "Aktif ortam aydınlatması örneklemesini hemen durdur ve temayı geri yükle", "Immediately stop active ambient lighting capture and restore theme", "ik4rus://ambient/stop", "IconPalette", "ambient lighting durdur stop kapat"),
            ("cmd:quick-wheel", "Quick Wheel & Fare Hareketleri Stüdyosu", "Quick Wheel & Mouse Gestures Studio", "4/6/8/12 radyal çark görsel düzenleyici ve paylaşımlı hareket motoru", "4/6/8/12 radial wheel visual editor & shared gesture engine", "ik4rus://settings/shortcuts", "IconSpark", "quick wheel cark radyal fare hareket gesture menu"),
            ("cmd:quick-wheel-open", "Quick Wheel · Çarkı Şimdi Aç", "Quick Wheel · Open Wheel Now", "İmleç konumunda Quick Wheel radyal menüyü aç (etkinse)", "Open Quick Wheel radial menu at cursor (when enabled)", "ik4rus://quick-wheel/open", "IconSpark", "quick wheel ac open cark radyal"),
            ("cmd:smart-corners", "Akıllı Köşeler (Smart Corners)", "Smart Corners · Per-Monitor Corner Actions", "Monitör bazlı köşe eylemleri, bekleme süresi ve ek yeri koruması", "Per-monitor corner actions, dwell delay & shared-seam guard", "ik4rus://settings/shortcuts", "IconWindows", "smart corners akilli kose koseler corner monitor"),
            ("cmd:spotlight-cursor", "Spotlight İmleç · İmleci Vurgula", "Spotlight Cursor · Highlight Cursor Now", "Tıklama geçirgen Spotlight İmleç vurgusunu göster veya yapılandır", "Show or configure click-through Spotlight Cursor highlight", "ik4rus://spotlight/trigger", "IconSpark", "spotlight imlec cursor salla shake bul highlight"),
            ("cmd:window-peek", "Pencere Önizleme (Window Peek) · Odaksız Önizle", "Window Peek · Cycle Focusless DWM Preview", "Açık pencereleri odak çalmadan canlı DWM küçük resmiyle önizle (DRM korumalı)", "Preview open windows via focusless live DWM thumbnail (DRM protected)", "ik4rus://window-peek/cycle", "IconWindows", "window peek pencere onizleme dwm odak focusless"),
            ("cmd:universal-preview", "Evrensel Önizleme (Universal Preview) · Ayarlar", "Universal Preview · Safe Read-Only Settings", "Explorer Space önizleme, PDF/görsel/tablo/ZIP/kod yerel ayarları", "Explorer Space preview & safe local PDF/image/table/ZIP/code settings", "ik4rus://settings/quick_preview", "IconFolder", "universal preview quick preview evrensel onizleme hizli onizleme explorer space"),
            ("cmd:smart-folders", "Akıllı Klasörler (Smart Folders) · Kural ve Önizleme", "Smart Folders · Rules, Preview & Approval", "İsteğe bağlı klasör kuralları, önizleme, açık onaylı taşıma ve geri alma (silme yok)", "Opt-in folder rules, dry-run preview, explicit approval & undo (never deletes)", "ik4rus://settings/shelf", "IconFolder", "smart folders akilli klasor akilli klasorler duzenle kural rules"),
            ("cmd:smart-folders-undo", "Akıllı Klasörler · Son Taşımayı Geri Al", "Smart Folders · Undo Last Move Batch", "Son onaylı Akıllı Klasörler taşımasını çakışma kontrollü geri al", "Conflict-aware undo for the latest committed Smart Folders batch", "ik4rus://smart-folders/undo", "IconFolder", "smart folders undo akilli klasor geri al"),
            ("cmd:automation-studio", "Otomasyon Stüdyosu (Automation Studio)", "Automation Studio · Local No-Code Rules", "İzinli yerel IK4RUS kuralları, önizleme, açık masaüstü onayı ve geçmiş", "Allowlisted local IK4RUS rules, dry-run preview, explicit desktop approval & history", "ik4rus://settings/advanced", "IconSpark", "automation studio otomasyon studyosu kural rules no-code"),
            ("cmd:automation-undo", "Otomasyon Stüdyosu · Son Çalıştırmayı Geri Al", "Automation Studio · Undo Last Run", "Son geri alınabilir otomasyon çalıştırmasını geri yükle", "Revert the most recent reversible automation run", "ik4rus://automation/undo", "IconSpark", "automation undo otomasyon geri al"),
            ("cmd:performance-overlay", "Performans Katmanı (Performance Overlay) · Aç / Kapat", "Performance Overlay · Toggle Sensor HUD", "İsteğe bağlı hafif CPU/GPU/RAM/VRAM katmanı (gerçek sensörler · dürüst FPS)", "Opt-in lightweight CPU/GPU/RAM/VRAM HUD (real sensors · honest FPS scope)", "ik4rus://performance-overlay/toggle", "IconCpu", "performance overlay performans katmani hud sensor fps overlay toggle"),
            ("cmd:performance-overlay-settings", "Performans Katmanı · Ayarlar ve Sensörler", "Performance Overlay · Settings & Sensors", "Sensör, konum, ölçek, opaklık, yenileme hızı ve Oyun Modu davranışını ayarla", "Configure sensors, corner position, scale, opacity, refresh rate & Gaming Mode", "ik4rus://settings/performance", "IconCpu", "performance overlay settings performans katmani ayar sensor"),
            ("cmd:performance-overlay-interactive", "Performans Katmanı · Tıklama Geçirgenliği Kaldır", "Performance Overlay · Restore Interactive Input", "Click-through modundaki Performans Katmanını tekrar etkileşimli yap", "Disable click-through on Performance Overlay and restore interaction", "ik4rus://performance-overlay/restore-input", "IconCpu", "overlay interactive overlay clickthrough katman tiklama geri al")
        ];

        foreach (var c in quickCmds)
        {
            string title = tr ? c.TitleTr : c.TitleEn;
            int sc = string.IsNullOrEmpty(folded) && explicitPrefix
                ? 500
                : ScoreMatch(cmdText, title, c.Keywords);
            if (sc > 0)
            {
                scored.Add((sc + 140 + prefixBoost, new LaunchItem
                {
                    Id = c.Id,
                    Title = title,
                    Subtitle = tr ? c.SubTr : c.SubEn,
                    Kind = LaunchItemKind.Action,
                    Target = c.Target,
                    CustomIconKey = c.Icon,
                    CanPin = false
                }));
            }
        }

        // 3. All 10+ Themes searchable directly (e.g., "> tema amethyst", "glacier", "mocha")
        string themeQuery = folded.StartsWith("tema ", StringComparison.Ordinal) ? cmdText[5..].Trim()
            : folded.StartsWith("theme ", StringComparison.Ordinal) ? cmdText[6..].Trim()
            : (folded is "tema" or "theme" ? string.Empty : cmdText);
        bool forceThemeList = folded is "tema" or "theme" || folded.StartsWith("tema ", StringComparison.Ordinal) || folded.StartsWith("theme ", StringComparison.Ordinal);

        foreach (var theme in ThemeManager.Instance.Repository.GetAllThemes())
        {
            string tName = theme.GetDisplayName(tr);
            int sc = forceThemeList && string.IsNullOrEmpty(themeQuery)
                ? 760
                : ScoreMatch(themeQuery, tName, $"{theme.Id} tema theme {theme.GetDescription(tr)}");
            if (sc > 0)
            {
                scored.Add((sc + (forceThemeList ? 950 : 60) + prefixBoost, new LaunchItem
                {
                    Id = $"theme:{theme.Id}",
                    Title = tr ? $"Tema · {tName}" : $"Theme · {tName}",
                    Subtitle = $"{theme.Palette.PrimaryAccent} · {theme.GetDescription(tr)}",
                    Kind = LaunchItemKind.Action,
                    Target = $"ik4rus://theme/{theme.Id}",
                    CustomIconKey = "IconPalette",
                    CanPin = false
                }));
            }
        }

        // 4. Workspaces searchable directly (e.g., "> workspace developer", "gaming", "study")
        string wsQuery = folded.StartsWith("workspace ", StringComparison.Ordinal) ? cmdText[10..].Trim()
            : (folded is "workspace" or "workspaces" ? string.Empty : cmdText);
        bool forceWsList = folded is "workspace" or "workspaces" || folded.StartsWith("workspace ", StringComparison.Ordinal);

        (string Id, string Name, string DescTr, string DescEn)[] builtInWs =
        [
            ("developer", "Developer", "Sol: Tarayıcı · Orta: IDE · Sağ: Terminal", "Left: Browser · Center: IDE · Right: Terminal"),
            ("gaming", "Gaming", "Sol: Discord · Orta: Oyun · Sağ: Müzik", "Left: Discord · Center: Game · Right: Music"),
            ("study", "Study", "Sol: PDF · Orta: Çalışma · Sağ: Notlar", "Left: PDF · Center: Study App · Right: Notes")
        ];
        foreach (var ws in builtInWs)
        {
            int sc = forceWsList && string.IsNullOrEmpty(wsQuery)
                ? 720
                : ScoreMatch(wsQuery, ws.Name, $"workspace {ws.Id}");
            if (sc > 0)
            {
                scored.Add((sc + (forceWsList ? 920 : 40) + prefixBoost, new LaunchItem
                {
                    Id = $"ws:{ws.Id}",
                    Title = $"Workspace · {ws.Name}",
                    Subtitle = tr ? ws.DescTr : ws.DescEn,
                    Kind = LaunchItemKind.Action,
                    Target = $"ik4rus://workspace/{ws.Id}",
                    CustomIconKey = "IconWorkspace",
                    CanPin = false
                }));
            }
        }

        // 5. Command Space 3.0 & 4.0 Deterministic Commands (Section 8 & 11 — strictly local, zero arbitrary shell execution)
        AddCommandSpace3Commands(cmdText, folded, tr, prefixBoost, scored);
        AddLocalProviderMatches(cmdText, folded, tr, prefixBoost, scored);
    }

    private void AddLocalProviderMatches(
        string cmdText,
        string folded,
        bool tr,
        int prefixBoost,
        List<(int Score, LaunchItem Item)> scored)
    {
        var parts = cmdText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var foldedParts = folded.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (foldedParts.Length == 0) return;
        string verb = foldedParts[0];
        string rest = parts.Length > 1 ? string.Join(' ', parts.Skip(1)).Trim() : string.Empty;

        // Inline Clipboard History search: "> pano <query>" / "> clip <query>" / "> clipboard <query>"
        // Also supports "> pano raf <query>" / "> clip shelf <query>" to route clipboard items directly to active File Shelf
        if (verb is "pano" or "clip" or "clipboard" && ClipboardHistoryProvider is not null)
        {
            bool sendToShelfMode = false;
            string clipQuery = rest;
            string foldedRest = LocalizationService.FoldTurkish(rest);
            if (foldedRest == "raf" || foldedRest == "shelf")
            {
                sendToShelfMode = true;
                clipQuery = string.Empty;
            }
            else if (foldedRest.StartsWith("raf ", StringComparison.Ordinal))
            {
                sendToShelfMode = true;
                clipQuery = rest[4..].Trim();
            }
            else if (foldedRest.StartsWith("shelf ", StringComparison.Ordinal))
            {
                sendToShelfMode = true;
                clipQuery = rest[6..].Trim();
            }

            var entries = ClipboardHistoryProvider();
            int added = 0;
            foreach (var (id, text, isPinned) in entries)
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                string singleLine = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
                int sc = string.IsNullOrEmpty(clipQuery) ? (isPinned ? 840 : 780) : ScoreMatch(clipQuery, singleLine, "pano clipboard");
                if (sc <= 0) continue;
                string preview = singleLine.Length > 72 ? singleLine[..72] + "…" : singleLine;
                if (sendToShelfMode)
                {
                    scored.Add((9540 + sc + prefixBoost, new LaunchItem
                    {
                        Id = $"clip-to-shelf:{id}",
                        Title = (tr ? "Rafa Gönder · " : "Send to Shelf · ") + preview,
                        Subtitle = tr ? "Aktif dosya rafına gönder" : "Route to active File Shelf",
                        Kind = LaunchItemKind.Action,
                        Target = $"ik4rus://clipboard/to-shelf/{Uri.EscapeDataString(id)}",
                        CustomIconKey = "IconShelf",
                        CanPin = false
                    }));
                }
                else
                {
                    scored.Add((9520 + sc + prefixBoost, new LaunchItem
                    {
                        Id = $"clip-entry:{id}",
                        Title = (isPinned ? "★ " : string.Empty) + preview,
                        Subtitle = tr ? "Pano geçmişi · Enter ile kopyala" : "Clipboard history · Enter to copy",
                        Kind = LaunchItemKind.Calculator,
                        Target = string.Empty,
                        CopyValue = text,
                        CustomIconKey = "IconClipboard",
                        CanPin = false
                    }));
                }
                if (++added >= 6) break;
            }
        }

        // Inline Multi-Shelf switching & creation: "> shelf <name>" / "> raf <name>" / "> raf yeni <name>"
        if (verb is "shelf" or "raf" && ShelfListProvider is not null)
        {
            string foldedRest = LocalizationService.FoldTurkish(rest);
            if (foldedRest.StartsWith("yeni ", StringComparison.Ordinal) || foldedRest.StartsWith("new ", StringComparison.Ordinal))
            {
                string newName = rest.Substring(rest.IndexOf(' ') + 1).Trim();
                if (!string.IsNullOrWhiteSpace(newName))
                {
                    scored.Add((9600 + prefixBoost, new LaunchItem
                    {
                        Id = $"shelf-new:{newName}",
                        Title = tr ? $"Yeni Raf Oluştur · {newName}" : $"Create New Shelf · {newName}",
                        Subtitle = tr ? "Yeni geçici raf aç ve aktif yap" : "Create and activate temporary shelf",
                        Kind = LaunchItemKind.Action,
                        Target = $"ik4rus://shelf/new/{Uri.EscapeDataString(newName)}",
                        CustomIconKey = "IconShelf",
                        CanPin = false
                    }));
                }
            }
            else
            {
                var shelves = ShelfListProvider();
                foreach (var (id, name, isPinned, count, isActive) in shelves)
                {
                    int sc = string.IsNullOrEmpty(rest) ? (isActive ? 860 : 800) : ScoreMatch(rest, name, "shelf raf");
                    if (sc <= 0) continue;
                    string badge = isActive ? (tr ? "Aktif" : "Active") : (isPinned ? (tr ? "Sabit Raf" : "Pinned Shelf") : (tr ? "Geçici Raf" : "Temp Shelf"));
                    scored.Add((9510 + sc + prefixBoost, new LaunchItem
                    {
                        Id = $"shelf-switch:{id}",
                        Title = $"{(isPinned ? "★ " : string.Empty)}{name} ({count})",
                        Subtitle = tr ? $"{badge} · Enter ile bu rafa geç" : $"{badge} · Enter to switch shelf",
                        Kind = LaunchItemKind.Action,
                        Target = $"ik4rus://shelf/switch/{Uri.EscapeDataString(id)}",
                        CustomIconKey = "IconShelf",
                        CanPin = false
                    }));
                }
            }
        }

        // Inline Tasks search & instant completion toggle: "> gorevler <query>" / "> tasks <query>" or matching "> gorev <query>"
        if (verb is "gorevler" or "tasks" or "gorev" or "task" && TasksSearchProvider is not null)
        {
            var tasks = TasksSearchProvider();
            int added = 0;
            foreach (var (id, title, isDone, prio) in tasks)
            {
                if (string.IsNullOrWhiteSpace(title)) continue;
                int sc = string.IsNullOrEmpty(rest)
                    ? (verb is "gorevler" or "tasks" ? 760 : 0)
                    : ScoreMatch(rest, title, prio);
                if (sc <= 0) continue;
                scored.Add((9500 + sc + prefixBoost, new LaunchItem
                {
                    Id = $"task-item:{id}",
                    Title = $"{(isDone ? "✓ " : "○ ")}{title}",
                    Subtitle = tr ? $"Görev ({prio}) · Enter ile durum değiştir" : $"Task ({prio}) · Enter to toggle",
                    Kind = LaunchItemKind.Action,
                    Target = $"ik4rus://task/toggle/{Uri.EscapeDataString(id)}",
                    CustomIconKey = "IconDocuments",
                    CanPin = false
                }));
                if (++added >= 5) break;
            }
        }

        // Inline Sticky Notes search & copy: "> notlar <query>" / "> notes <query>"
        if (verb is "notlar" or "notes" or "not" or "note" && NotesSearchProvider is not null)
        {
            var notes = NotesSearchProvider();
            int added = 0;
            foreach (var (id, title, body) in notes)
            {
                string singleBody = (body ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
                int sc = string.IsNullOrEmpty(rest)
                    ? (verb is "notlar" or "notes" ? 760 : 0)
                    : ScoreMatch(rest, title, singleBody);
                if (sc <= 0) continue;
                string snippet = singleBody.Length > 64 ? singleBody[..64] + "…" : singleBody;
                scored.Add((9480 + sc + prefixBoost, new LaunchItem
                {
                    Id = $"note-item:{id}",
                    Title = tr ? $"Not · {title}" : $"Note · {title}",
                    Subtitle = string.IsNullOrEmpty(snippet)
                        ? (tr ? "Yapışkan Not · Enter ile kopyala" : "Sticky Note · Enter to copy")
                        : $"{snippet} · Enter ile kopyala",
                    Kind = LaunchItemKind.Calculator,
                    Target = string.Empty,
                    CopyValue = string.IsNullOrWhiteSpace(body) ? title : body,
                    CustomIconKey = "IconDocuments",
                    CanPin = false
                }));
                if (++added >= 5) break;
            }
        }
    }

    private static void AddCommandSpace3Commands(
        string cmdText,
        string folded,
        bool tr,
        int prefixBoost,
        List<(int Score, LaunchItem Item)> scored)
    {
        var parts = cmdText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var foldedParts = folded.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (foldedParts.Length == 0) return;

        string verb = foldedParts[0];
        string rest = parts.Length > 1 ? string.Join(' ', parts.Skip(1)).Trim() : string.Empty;

        // 5a. Smart Profiles: "> profil gaming", "> profile developer"
        if (verb is "profil" or "profile" or "profiller" or "profiles")
        {
            (string Id, string Tr, string En)[] profiles =
            [
                ("desktop", "Varsayılan (Masaüstü)", "Default (Desktop)"),
                ("gaming", "Oyun (Gaming)", "Gaming"),
                ("developer", "Kodlama (Developer)", "Coding (Developer)"),
                ("study", "Çalışma (Study)", "Study"),
                ("focus", "Odak (Focus)", "Focus"),
                ("music", "Medya / Müzik", "Media / Music"),
                ("minimal", "Minimal", "Minimal"),
                ("cinema", "Sinema (Cinema)", "Cinema"),
                ("night", "Gece (Night)", "Night"),
                ("custom", "Özel (Custom)", "Custom")
            ];
            foreach (var p in profiles)
            {
                int sc = string.IsNullOrEmpty(rest)
                    ? 800
                    : ScoreMatch(rest, p.Id, $"{p.Tr} {p.En}");
                if (sc > 0)
                {
                    scored.Add((9500 + sc + prefixBoost, new LaunchItem
                    {
                        Id = $"profile:{p.Id}",
                        Title = tr ? $"Profil · {p.Tr}" : $"Profile · {p.En}",
                        Subtitle = tr ? "Smart Profile etkinleştir" : "Activate Smart Profile",
                        Kind = LaunchItemKind.Action,
                        Target = $"ik4rus://profile/{p.Id}",
                        CustomIconKey = "IconWorkspace",
                        CanPin = false
                    }));
                }
            }
        }

        // 5b. Pomodoro / Focus: "> pomodoro 45", "> focus 50 Bitirme"
        if (verb is "pomodoro" or "focus" or "odak")
        {
            int mins = 25;
            string proj = "Genel";
            if (parts.Length >= 2 && int.TryParse(parts[1], out int parsedMin))
            {
                mins = Math.Clamp(parsedMin, 1, 240);
                if (parts.Length >= 3) proj = string.Join(' ', parts.Skip(2));
            }
            else if (!string.IsNullOrWhiteSpace(rest))
            {
                proj = rest;
            }
            scored.Add((9650 + prefixBoost, new LaunchItem
            {
                Id = $"focus:start:{mins}:{proj}",
                Title = tr ? $"Pomodoro Başlat · {mins} dk ({proj})" : $"Start Focus · {mins} min ({proj})",
                Subtitle = tr ? "Focus System oturumu başlat" : "Start Focus System session",
                Kind = LaunchItemKind.Action,
                Target = $"ik4rus://focus/start/{mins}/{Uri.EscapeDataString(proj)}",
                CustomIconKey = "IconActivity",
                CanPin = false
            }));
        }

        // 5c. Timer: "> timer 10m", "> zamanlayici 90s"
        if (verb is "timer" or "zamanlayici" or "kronometre" && !string.IsNullOrWhiteSpace(rest) &&
            CommandDurationParser.TryParseSeconds(parts[1], out int secs))
        {
            scored.Add((9650 + prefixBoost, new LaunchItem
            {
                Id = $"timer:start:{secs}",
                Title = tr ? $"Zamanlayıcı Başlat · {parts[1]}" : $"Start Timer · {parts[1]}",
                Subtitle = $"{secs} sn geri sayım · IK4RUS Timer",
                Kind = LaunchItemKind.Action,
                Target = $"ik4rus://timer/start/{secs}",
                CustomIconKey = "IconActivity",
                CanPin = false
            }));
        }

        // 5d. Weather: "> hava balıkesir", "> weather istanbul"
        if (verb is "hava" or "weather")
        {
            string city = string.IsNullOrWhiteSpace(rest) ? "Balikesir" : rest;
            scored.Add((9620 + prefixBoost, new LaunchItem
            {
                Id = $"weather:{city.ToLowerInvariant()}",
                Title = tr ? $"Hava Durumu · {city}" : $"Weather · {city}",
                Subtitle = tr ? "Merkezi Open-Meteo önbelleği / güncelle" : "Centralized Open-Meteo cache / refresh",
                Kind = LaunchItemKind.Action,
                Target = $"ik4rus://weather/{Uri.EscapeDataString(city)}",
                CustomIconKey = "IconInfo",
                CanPin = false
            }));
        }

        // 5e. Quick Task creation: "> görev veri yapıları çalış", "> task finish report"
        if (verb is "gorev" or "task" && !string.IsNullOrWhiteSpace(rest))
        {
            scored.Add((9700 + prefixBoost, new LaunchItem
            {
                Id = $"task:add:{rest}",
                Title = tr ? $"Görev Ekle · {rest}" : $"Add Task · {rest}",
                Subtitle = tr ? "IK4RUS Görevler listesine anında kaydet" : "Save directly to IK4RUS Tasks",
                Kind = LaunchItemKind.Action,
                Target = $"ik4rus://task/add/{Uri.EscapeDataString(rest)}",
                CustomIconKey = "IconDocuments",
                CanPin = false
            }));
        }

        // 5f. Quick Sticky Note creation: "> not yarın 14.00 toplantı", "> note buy coffee"
        if (verb is "not" or "note" && !string.IsNullOrWhiteSpace(rest))
        {
            scored.Add((9700 + prefixBoost, new LaunchItem
            {
                Id = $"note:add:{rest}",
                Title = tr ? $"Not Oluştur · {rest}" : $"Create Note · {rest}",
                Subtitle = tr ? "Yapışkan Notlar deposuna anında kaydet" : "Save directly to Sticky Notes",
                Kind = LaunchItemKind.Action,
                Target = $"ik4rus://note/add/{Uri.EscapeDataString(rest)}",
                CustomIconKey = "IconDocuments",
                CanPin = false
            }));
        }

        // 5g. YouTube search: "> youtube ağaçkakan"
        if (verb is "youtube" or "yt" && !string.IsNullOrWhiteSpace(rest))
        {
            scored.Add((9680 + prefixBoost, new LaunchItem
            {
                Id = $"yt:{rest}",
                Title = $"YouTube · {rest}",
                Subtitle = tr ? "Tarayıcıda YouTube araması aç" : "Open YouTube search in browser",
                Kind = LaunchItemKind.WebSearch,
                Target = $"https://www.youtube.com/results?search_query={Uri.EscapeDataString(rest)}",
                CustomIconKey = "IconSearch",
                CanPin = false
            }));
        }

        // 5h. Widget management: "> widget saat", "> widget visualizer"
        if (verb is "widget" or "widgets")
        {
            (string TypeId, string NameTr, string NameEn, string Keywords)[] widgets =
            [
                ("clock", "Saat", "Clock", "saat clock dijital analog dot matrix"),
                ("calendar", "Takvim", "Calendar", "takvim calendar etkinlik"),
                ("weather", "Hava Durumu", "Weather", "hava weather sicaklik"),
                ("pomodoro", "Pomodoro", "Pomodoro", "pomodoro odak focus"),
                ("countdown", "Geri Sayım", "Countdown", "geri sayim countdown hedef tarih"),
                ("timer", "Zamanlayıcı", "Timer", "zamanlayici kronometre timer stopwatch"),
                ("media", "Medya", "Media", "medya muzik spotify youtube"),
                ("visualizer", "Görselleştirici", "Visualizer", "visualizer ses spektrum wasapi"),
                ("system-monitor", "Sistem Monitörü", "System Monitor", "sistem cpu gpu ram vram"),
                ("network", "Ağ Trafiği", "Network", "ag internet hiz network"),
                ("storage", "Depolama", "Storage", "disk depolama storage ssd"),
                ("tasks", "Görevler", "Tasks", "gorev task todo"),
                ("sticky-notes", "Yapışkan Notlar", "Sticky Notes", "not note markdown"),
                ("app-dock", "Uygulama Dock", "App Dock", "dock uygulama kisayol launcher"),
                ("quick-folders", "Hızlı Klasörler", "Quick Folders", "klasor folder quick"),
                ("audio-mixer", "Ses Mikseri", "Audio Mixer", "ses mikser audio mixer mikrofon"),
                ("photo-frame", "Fotoğraf Çerçevesi", "Photo Frame", "fotograf resim galeri photo frame"),
                ("battery", "Pil Durumu", "Battery", "pil batarya guc battery power")
            ];
            foreach (var w in widgets)
            {
                int sc = string.IsNullOrEmpty(rest) ? 750 : ScoreMatch(rest, w.NameTr, $"{w.TypeId} {w.NameEn} {w.Keywords}");
                if (sc > 0)
                {
                    scored.Add((9500 + sc + prefixBoost, new LaunchItem
                    {
                        Id = $"widget:add:{w.TypeId}",
                        Title = tr ? $"Widget Ekle · {w.NameTr}" : $"Add Widget · {w.NameEn}",
                        Subtitle = tr ? "Desktop Canvas üzerine yerleştir" : "Place on Desktop Canvas",
                        Kind = LaunchItemKind.Action,
                        Target = $"ik4rus://widget/add/{w.TypeId}",
                        CustomIconKey = "IconWorkspace",
                        CanPin = false
                    }));
                }
            }
        }

        // 5i. Calendar quick view: "> takvim", "> calendar"
        if (verb is "takvim" or "calendar")
        {
            scored.Add((9600 + prefixBoost, new LaunchItem
            {
                Id = "cmd:calendar",
                Title = tr ? "Takvim · Bugünün Etkinlikleri" : "Calendar · Today's Events",
                Subtitle = tr ? "Yerel takvim özeti" : "Local calendar summary",
                Kind = LaunchItemKind.Action,
                Target = "ik4rus://calendar/today",
                CustomIconKey = "IconInfo",
                CanPin = false
            }));
        }

        // 5j. Open Window Switcher: "> pencere <query>" or "> window <query>"
        if (verb is "pencere" or "window" or "windows")
        {
            foreach (var win in Win32OpenWindowService.EnumerateVisibleWindows(16))
            {
                int sc = string.IsNullOrEmpty(rest) ? 680 : ScoreMatch(rest, win.Title, win.ProcessName);
                if (sc > 0)
                {
                    scored.Add((9400 + sc + prefixBoost, new LaunchItem
                    {
                        Id = $"win:{win.Hwnd}",
                        Title = win.Title,
                        Subtitle = string.IsNullOrEmpty(win.ProcessName) ? "Açık Pencere" : $"Açık Pencere · {win.ProcessName}",
                        Kind = LaunchItemKind.Action,
                        Target = $"ik4rus://window/switch/{win.Hwnd}",
                        CustomIconKey = "IconApp",
                        CanPin = false
                    }));
                }
            }
        }

        // 5k. Command Space 4.0: Media transport commands ("> media play|pause|next|prev")
        if (verb is "media" or "medya" or "muzik" or "music")
        {
            (string Sub, string TitleTr, string TitleEn, string Action)[] mediaCmds =
            [
                ("play", "Medya · Oynat / Duraklat", "Media · Play / Pause", "ik4rus://media/playpause"),
                ("next", "Medya · Sonraki Parça", "Media · Next Track", "ik4rus://media/next"),
                ("prev", "Medya · Önceki Parça", "Media · Previous Track", "ik4rus://media/prev")
            ];
            foreach (var mc in mediaCmds)
            {
                if (string.IsNullOrEmpty(rest) || ScoreMatch(rest, mc.Sub, $"{mc.TitleTr} {mc.TitleEn}") > 0)
                {
                    scored.Add((9550 + prefixBoost, new LaunchItem
                    {
                        Id = $"media:{mc.Sub}",
                        Title = tr ? mc.TitleTr : mc.TitleEn,
                        Subtitle = tr ? "Aktif GSMTC medya oturumu" : "Active GSMTC media session",
                        Kind = LaunchItemKind.Action,
                        Target = mc.Action,
                        CustomIconKey = "IconMedia",
                        CanPin = false
                    }));
                }
            }
        }

        // 5l. Command Space 4.0: Instant Date / Week / ISO readout & Date Arithmetic ("tarih", "date +14d", "bugün -7", "2026-12-31 - 2026-12-27")
        if (TryBuildDateQueryItem(cmdText, folded, verb, rest, tr, out var dateItem) && dateItem is not null)
        {
            scored.Add((9720 + prefixBoost, dateItem));
        }
    }

    internal static bool TryBuildDateQueryItem(
        string cmdText,
        string folded,
        string verb,
        string rest,
        bool tr,
        out LaunchItem? item,
        DateTime? referenceNow = null)
    {
        item = null;
        DateTime now = referenceNow ?? DateTime.Now;
        var culture = tr ? System.Globalization.CultureInfo.GetCultureInfo("tr-TR") : System.Globalization.CultureInfo.GetCultureInfo("en-US");

        // Pattern A: Two ISO dates difference ("2026-12-31 - 2026-12-27")
        var diffMatch = System.Text.RegularExpressions.Regex.Match(
            cmdText.Trim(),
            @"^(?<d1>\d{4}-\d{2}-\d{2})\s*-\s*(?<d2>\d{4}-\d{2}-\d{2})$");
        if (diffMatch.Success &&
            DateTime.TryParseExact(diffMatch.Groups["d1"].Value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt1) &&
            DateTime.TryParseExact(diffMatch.Groups["d2"].Value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt2))
        {
            int days = (int)Math.Round((dt1.Date - dt2.Date).TotalDays);
            string absText = $"{Math.Abs(days)}";
            string sign = days < 0 ? "-" : string.Empty;
            item = new LaunchItem
            {
                Id = $"date:diff:{dt1:yyyy-MM-dd}:{dt2:yyyy-MM-dd}",
                Title = tr ? $"{sign}{absText} gün ({dt1:dd MMM yyyy} − {dt2:dd MMM yyyy})" : $"{sign}{absText} days ({dt1:dd MMM yyyy} − {dt2:dd MMM yyyy})",
                Subtitle = tr ? $"≈ {Math.Abs(days) / 7.0:F1} hafta · Kopyalamak için Enter ({days})" : $"≈ {Math.Abs(days) / 7.0:F1} weeks · Press Enter to copy ({days})",
                Kind = LaunchItemKind.Calculator,
                Target = string.Empty,
                CopyValue = days.ToString(System.Globalization.CultureInfo.InvariantCulture),
                CustomIconKey = "IconCalendar",
                CanPin = false
            };
            return true;
        }

        // Pattern B: "tarih" / "date" / "bugun" / "today" with optional offset ("+14", "+2w", "-3m", "+1y", "+10 gün")
        if (verb is not ("tarih" or "date" or "bugun" or "today"))
            return false;

        DateTime target = now;
        string offsetLabel = string.Empty;
        if (!string.IsNullOrWhiteSpace(rest))
        {
            var offMatch = System.Text.RegularExpressions.Regex.Match(
                LocalizationService.FoldTurkish(rest),
                @"^(?<sign>[+-])\s*(?<n>\d{1,4})\s*(?<u>g|gun|d|day|days|h|hafta|w|wk|week|weeks|a|ay|m|mo|month|months|y|yil|yr|year|years)?$");
            if (offMatch.Success && int.TryParse(offMatch.Groups["n"].Value, out int n))
            {
                int signed = offMatch.Groups["sign"].Value == "-" ? -n : n;
                string unit = offMatch.Groups["u"].Value;
                target = unit switch
                {
                    "h" or "hafta" or "w" or "wk" or "week" or "weeks" => now.AddDays(signed * 7),
                    "a" or "ay" or "m" or "mo" or "month" or "months" => now.AddMonths(signed),
                    "y" or "yil" or "yr" or "year" or "years" => now.AddYears(signed),
                    _ => now.AddDays(signed)
                };
                offsetLabel = $" ({rest.Trim()})";
            }
            else if (DateTime.TryParseExact(rest.Trim(), ["yyyy-MM-dd", "dd.MM.yyyy", "dd/MM/yyyy"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsedDate))
            {
                int diffDays = (int)Math.Round((parsedDate.Date - now.Date).TotalDays);
                string isoTarget = parsedDate.ToString("yyyy-MM-dd");
                int targetWeek = System.Globalization.ISOWeek.GetWeekOfYear(parsedDate);
                item = new LaunchItem
                {
                    Id = $"date:target:{isoTarget}",
                    Title = parsedDate.ToString("dddd, d MMMM yyyy", culture),
                    Subtitle = tr
                        ? $"{(diffDays >= 0 ? $"{diffDays} gün kaldı" : $"{Math.Abs(diffDays)} gün önce")} · ISO {isoTarget} · Hafta {targetWeek} · Enter ile kopyala"
                        : $"{(diffDays >= 0 ? $"In {diffDays} days" : $"{Math.Abs(diffDays)} days ago")} · ISO {isoTarget} · Week {targetWeek} · Enter to copy",
                    Kind = LaunchItemKind.Calculator,
                    Target = string.Empty,
                    CopyValue = isoTarget,
                    CustomIconKey = "IconCalendar",
                    CanPin = false
                };
                return true;
            }
        }

        int isoWeek = System.Globalization.ISOWeek.GetWeekOfYear(target);
        string formatted = string.IsNullOrEmpty(offsetLabel)
            ? target.ToString("dddd, d MMMM yyyy · HH:mm", culture)
            : target.ToString("dddd, d MMMM yyyy", culture) + offsetLabel;
        string iso = target.ToString("yyyy-MM-dd");
        item = new LaunchItem
        {
            Id = $"date:{iso}:{offsetLabel}",
            Title = formatted,
            Subtitle = tr ? $"ISO {iso} · Hafta {isoWeek} · Kopyalamak için Enter" : $"ISO {iso} · Week {isoWeek} · Press Enter to copy",
            Kind = LaunchItemKind.Calculator,
            Target = string.Empty,
            CopyValue = iso,
            CustomIconKey = "IconCalendar",
            CanPin = false
        };
        return true;
    }

    private List<PreFoldedBuiltInEntry> GetCachedBuiltInSearchEntries()
    {
        string lang = LocalizationService.Instance.Language;
        lock (_cacheGate)
        {
            if (_cachedBuiltInEntries is not null && string.Equals(_cachedBuiltInLang, lang, StringComparison.OrdinalIgnoreCase))
                return _cachedBuiltInEntries;

            var built = BuildBuiltInSearchEntries();
            var list = new List<PreFoldedBuiltInEntry>(built.Count);
            foreach (var (item, kw) in built)
            {
                list.Add(new PreFoldedBuiltInEntry(
                    item,
                    LocalizationService.FoldTurkish(item.Title),
                    LocalizationService.FoldTurkish(kw)));
            }
            _cachedBuiltInLang = lang;
            _cachedBuiltInEntries = list;
            return list;
        }
    }

    private List<PreFoldedAppEntry> GetCachedPreFoldedApps()
    {
        var snap = _appIndexer.GetSnapshot();
        lock (_cacheGate)
        {
            if (_cachedAppEntries is not null && ReferenceEquals(_lastAppSnapshotRef, snap))
                return _cachedAppEntries;

            var list = new List<PreFoldedAppEntry>(snap.Count);
            foreach (var app in snap)
            {
                list.Add(new PreFoldedAppEntry(
                    app,
                    LocalizationService.FoldTurkish(app.Title),
                    string.IsNullOrWhiteSpace(app.Subtitle) ? string.Empty : LocalizationService.FoldTurkish(app.Subtitle)));
            }
            _lastAppSnapshotRef = snap;
            _cachedAppEntries = list;
            return list;
        }
    }

    private List<ShallowFileEntry> GetCachedShallowUserFolderEntries(CancellationToken ct)
    {
        long now = Environment.TickCount64;
        lock (_cacheGate)
        {
            if (_cachedShallowFiles is not null && (now - _shallowFilesCachedAtTickMs) < ShallowFileCacheTtlMs)
                return _cachedShallowFiles;
        }

        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        ];

        var collected = new List<ShallowFileEntry>(128);
        foreach (string root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            try
            {
                int perRoot = 0;
                var dirInfo = new DirectoryInfo(root);
                foreach (var fsi in dirInfo.EnumerateFileSystemInfos())
                {
                    ct.ThrowIfCancellationRequested();
                    string name = fsi.Name;
                    if (string.IsNullOrWhiteSpace(name) || name.StartsWith('.')) continue;

                    bool isDir = (fsi.Attributes & FileAttributes.Directory) != 0;
                    string full = fsi.FullName;
                    collected.Add(new ShallowFileEntry(
                        name,
                        LocalizationService.FoldTurkish(name),
                        full,
                        CompactPath(full),
                        isDir,
                        (isDir ? "folder:" : "file:") + full.ToLowerInvariant()));

                    if (++perRoot >= MaxShallowEntriesPerRoot) break;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
        }

        lock (_cacheGate)
        {
            _cachedShallowFiles = collected;
            _shallowFilesCachedAtTickMs = Environment.TickCount64;
        }
        return collected;
    }

    private void AddShallowUserFolderMatches(string foldedQuery, List<(int Score, LaunchItem Item)> scored, CancellationToken ct)
    {
        var entries = GetCachedShallowUserFolderEntries(ct);
        int added = 0;
        foreach (var e in entries)
        {
            ct.ThrowIfCancellationRequested();
            int sc = ScoreMatchPreFolded(foldedQuery, e.FoldedName, string.Empty);
            if (sc >= 420)
            {
                scored.Add((Math.Min(sc, 620), new LaunchItem
                {
                    Id = e.ItemId,
                    Title = e.Name,
                    Subtitle = e.CompactPath,
                    Kind = e.IsDirectory ? LaunchItemKind.Folder : LaunchItemKind.File,
                    Target = e.FullPath,
                    CustomIconKey = e.IsDirectory ? "IconFolder" : "IconDocuments",
                    CanPin = true,
                    IsFavorite = _settingsStore.IsFavorite(e.ItemId)
                }));
                if (++added >= 4) break;
            }
        }
    }

    private static bool MatchesInitials(string foldedQuery, string foldedTitle)
    {
        var words = foldedTitle.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < foldedQuery.Length) return false;
        int qi = 0;
        foreach (string w in words)
        {
            if (w[0] == foldedQuery[qi])
            {
                qi++;
                if (qi == foldedQuery.Length) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// PowerToys Run / Flow Launcher-inspired fuzzy subsequence scorer:
    /// awards consecutive-run and word-boundary bonuses while penalizing wide scatter gaps.
    /// </summary>
    private static int ScoreFuzzySubsequence(string foldedQuery, string foldedTarget)
    {
        int qi = 0;
        int consecutive = 0;
        int lastMatchIdx = -1;
        int score = 0;
        for (int ti = 0; ti < foldedTarget.Length && qi < foldedQuery.Length; ti++)
        {
            if (foldedTarget[ti] == foldedQuery[qi])
            {
                bool isBoundary = ti == 0 || foldedTarget[ti - 1] is ' ' or '-' or '_' or '.' or '/' or '\\';
                int gapPenalty = (lastMatchIdx >= 0 && ti > lastMatchIdx + 1)
                    ? Math.Min(12, (ti - lastMatchIdx - 1) * 2)
                    : 0;

                qi++;
                consecutive++;
                score += 22 + (consecutive * 15) + (isBoundary ? 28 : 0) - gapPenalty;
                lastMatchIdx = ti;
            }
            else
            {
                consecutive = 0;
            }
        }

        if (qi != foldedQuery.Length) return 0;
        int lengthPenalty = Math.Min(60, Math.Max(0, foldedTarget.Length - foldedQuery.Length));
        return Math.Clamp(score - lengthPenalty, 120, 410);
    }

    private List<(LaunchItem Item, string Keywords)> BuildBuiltInSearchEntries()
    {
        var loc = LocalizationService.Instance;
        var list = new List<(LaunchItem, string)>
        {
            (MakeSetting("set:display", loc.Get("winset.display.title"), loc.Get("winset.display.sub"), "ms-settings:display", "IconMonitor"), "display ekran monitor resolution cozunurluk settings ayarlar"),
            (MakeSetting("set:sound", loc.Get("winset.sound.title"), loc.Get("winset.sound.sub"), "ms-settings:sound", "IconVolume"), "sound audio ses hoparlor mikrofon settings ayarlar"),
            (MakeSetting("set:network", loc.Get("winset.network.title"), loc.Get("winset.network.sub"), "ms-settings:network-status", "IconNetwork"), "network wifi internet ag ethernet vpn settings ayarlar"),
            (MakeSetting("set:bluetooth", loc.Get("winset.bluetooth.title"), loc.Get("winset.bluetooth.sub"), "ms-settings:bluetooth", "IconBluetooth"), "bluetooth cihazlar devices klavye fare"),
            (MakeSetting("set:apps", loc.Get("winset.apps.title"), loc.Get("winset.apps.sub"), "ms-settings:appsfeatures", "IconApp"), "apps uygulamalar yuklu programlar"),
            (MakeSetting("set:storage", loc.Get("winset.storage.title"), loc.Get("winset.storage.sub"), "ms-settings:storagesense", "IconStorage"), "storage depolama disk alan"),
            (MakeSetting("set:update", loc.Get("winset.update.title"), loc.Get("winset.update.sub"), "ms-settings:windowsupdate", "IconUpdate"), "update guncelleme windows update"),
            (MakeSetting("set:personalization", loc.Get("winset.personalization.title"), loc.Get("winset.personalization.sub"), "ms-settings:personalization", "IconPalette"), "personalization kisisellestirme tema wallpaper renk"),
            (MakeSetting("set:power", loc.Get("winset.power.title"), loc.Get("winset.power.sub"), "ms-settings:powersleep", "IconPower"), "power sleep guc uyku pil"),
            (MakeSetting("set:privacy", loc.Get("winset.privacy.title"), loc.Get("winset.privacy.sub"), "ms-settings:privacy", "IconShield"), "privacy security gizlilik guvenlik kamera"),
            (MakeSetting("set:gaming", loc.Get("winset.gaming.title"), loc.Get("winset.gaming.sub"), "ms-settings:gaming-gamemode", "IconGaming"), "gaming game mode oyun modu"),
            (MakeSetting("set:about", loc.Get("winset.about.title"), loc.Get("winset.about.sub"), "ms-settings:about", "IconInfo"), "about sistem hakkinda windows version"),
            (new LaunchItem
            {
                Id = "action:ik4rus-settings",
                Title = loc.Get("winset.ik4rus.title"),
                Subtitle = loc.Get("winset.ik4rus.sub"),
                Kind = LaunchItemKind.Action,
                Target = "ik4rus://settings",
                CustomIconKey = "IconSettings",
                CanPin = false
            }, "ik4rus ayarlar settings config preferences gorunum monitor"),
            (new LaunchItem
            {
                Id = "action:taskmgr",
                Title = loc.Get("winset.taskmgr.title"),
                Subtitle = loc.Get("winset.taskmgr.sub"),
                Kind = LaunchItemKind.Action,
                Target = "taskmgr.exe",
                CustomIconKey = "IconActivity",
                CanPin = true
            }, "task manager gorev yoneticisi cpu ram"),
            (new LaunchItem
            {
                Id = "action:explorer",
                Title = loc.IsTurkish ? "Dosya Gezgini" : "File Explorer",
                Subtitle = loc.IsTurkish ? "Windows Dosya Gezgini" : "Windows File Explorer",
                Kind = LaunchItemKind.Folder,
                Target = "explorer.exe",
                CustomIconKey = "IconFolder",
                CanPin = true
            }, "file explorer dosya gezgini klasorler"),
            (new LaunchItem
            {
                Id = "action:snip",
                Title = loc.Get("winset.snip.title"),
                Subtitle = loc.Get("winset.snip.sub"),
                Kind = LaunchItemKind.Action,
                Target = "ms-screenclip:",
                CustomIconKey = "IconCrop",
                CanPin = true
            }, "snipping screenshot ekran alintisi goruntusu")
        };

        foreach (var q in GetQuickAccessItems())
        {
            if (q.Kind == LaunchItemKind.Folder)
            {
                string kw = q.Id switch
                {
                    "quick:desktop" => "desktop masaustu klasor folder",
                    "quick:downloads" => "downloads indirilenler klasor folder",
                    "quick:documents" => "documents belgeler klasor folder",
                    _ => q.Title
                };
                list.Add((q, kw));
            }
        }

        return list;
    }

    private bool TryResolveExplicitPath(string query, out LaunchItem? item)
    {
        item = null;
        string candidate = query.Trim('"');
        if (candidate.StartsWith("~\\", StringComparison.Ordinal) || candidate == "~")
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            candidate = candidate == "~" ? home : Path.Combine(home, candidate[2..]);
        }

        bool looksLikePath =
            (candidate.Length >= 2 && char.IsLetter(candidate[0]) && candidate[1] == ':') ||
            candidate.StartsWith(@"\\", StringComparison.Ordinal);

        if (!looksLikePath) return false;

        try
        {
            string full = Path.GetFullPath(candidate);
            string? name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar));
            var loc = LocalizationService.Instance;

            if (Directory.Exists(candidate))
            {
                string id = $"folder:{full.ToLowerInvariant()}";
                item = new LaunchItem
                {
                    Id = id,
                    Title = string.IsNullOrEmpty(name) ? full : name,
                    Subtitle = $"{loc.Get("cmd.path.folder")} · {CompactPath(full)}",
                    Kind = LaunchItemKind.Folder,
                    Target = full,
                    IsFavorite = _settingsStore.IsFavorite(id),
                    CanPin = true
                };
                return true;
            }

            if (File.Exists(candidate))
            {
                string id = $"file:{full.ToLowerInvariant()}";
                item = new LaunchItem
                {
                    Id = id,
                    Title = Path.GetFileName(full) is { Length: > 0 } fileName ? fileName : full,
                    Subtitle = $"{loc.Get("cmd.path.file")} · {CompactPath(full)}",
                    Kind = LaunchItemKind.File,
                    Target = full,
                    IsFavorite = _settingsStore.IsFavorite(id),
                    CanPin = true
                };
                return true;
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    private LaunchItem CreateWebSearchItem(string query)
    {
        var loc = LocalizationService.Instance;
        string template = string.IsNullOrWhiteSpace(_settingsStore.Current.WebSearchTemplate)
            ? "https://www.google.com/search?q={query}"
            : _settingsStore.Current.WebSearchTemplate;
        string url = template.Replace("{query}", Uri.EscapeDataString(query), StringComparison.OrdinalIgnoreCase);

        return new LaunchItem
        {
            Id = $"web:{query}",
            Title = loc.Format("cmd.web.title", query),
            Subtitle = loc.Get("cmd.web.subtitle"),
            Kind = LaunchItemKind.WebSearch,
            Target = url,
            CanPin = false
        };
    }

    private LaunchItem CloneWithFavorite(LaunchItem source) => new()
    {
        Id = source.Id,
        Title = source.Title,
        Subtitle = CleanSubtitle(source.Title, source.Subtitle, source.Kind),
        Kind = source.Kind,
        Target = source.Target,
        Arguments = source.Arguments,
        WorkingDirectory = source.WorkingDirectory,
        IconPath = source.IconPath,
        CustomIconKey = source.CustomIconKey,
        CopyValue = source.CopyValue,
        CanPin = source.CanPin,
        AppIcon = source.AppIcon,
        IsFavorite = _settingsStore.IsFavorite(source.Id)
    };

    private static string CleanSubtitle(string title, string subtitle, LaunchItemKind kind)
    {
        if (string.IsNullOrWhiteSpace(subtitle)) return string.Empty;
        string trimmed = subtitle.Trim();
        if (kind == LaunchItemKind.App)
        {
            // Hide redundant ".exe" or filename-identical subtitles so search rows stay calm and clean
            string withoutExt = Path.GetFileNameWithoutExtension(trimmed);
            if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, title, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(withoutExt, title, StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("Programs", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("Start Menu", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
        }
        return trimmed;
    }

    private static LaunchItem MakeSetting(string id, string title, string subtitle, string uri, string iconKey = "IconSettings") => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Kind = LaunchItemKind.Setting,
        Target = uri,
        CustomIconKey = iconKey,
        CanPin = true
    };

    private static string CompactPath(string path)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home) && path.StartsWith(home, StringComparison.OrdinalIgnoreCase))
        {
            string rest = path[home.Length..];
            return string.IsNullOrEmpty(rest) ? "~" : "~" + rest;
        }
        return path;
    }
}
