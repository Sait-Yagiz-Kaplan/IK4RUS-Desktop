using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Shell.CommandSpace;

public enum CommandSpaceZone
{
    Favorites,
    Recent,
    QuickAccess,
    SearchResults,
    Calculator
}

/// <summary>
/// Incremental MVVM ViewModel for Command Space:
/// Owns Home collections (Favorites, deduplicated Recent, Quick Access),
/// full keyboard navigation across ALL interactive home areas and search results,
/// async background search with cancellation, and async bounded-cache icon population.
/// </summary>
public sealed class CommandSpaceViewModel : INotifyPropertyChanged
{
    private readonly SearchEngine _searchEngine;
    private readonly SettingsStore _settingsStore;
    private readonly Dispatcher _dispatcher;

    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _iconCts;
    private CalculationResult? _activeCalculation;
    private CommandSpaceZone _activeZone = CommandSpaceZone.Favorites;
    private int _selectedIndex = -1;
    private bool _isSearchMode;
    private long _queryVersion;
    private long _appliedQueryVersion;
    private string _latestRequestedQuery = string.Empty;
    private string _appliedQuery = string.Empty;
    private bool _isSearchPending;

    public ObservableCollection<LaunchItem> Favorites { get; } = [];
    public ObservableCollection<LaunchItem> Recent { get; } = [];
    public ObservableCollection<LaunchItem> QuickAccess { get; } = [];
    public ObservableCollection<LaunchItem> SearchResults { get; } = [];

    public bool IsSearchMode
    {
        get => _isSearchMode;
        private set
        {
            if (_isSearchMode == value) return;
            _isSearchMode = value;
            OnPropertyChanged();
        }
    }

    public CalculationResult? ActiveCalculation
    {
        get => _activeCalculation;
        private set
        {
            if (Equals(_activeCalculation, value)) return;
            _activeCalculation = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasCalculation));
        }
    }

    public bool HasCalculation => _activeCalculation is not null;
    public CommandSpaceZone ActiveZone => _activeZone;
    public int SelectedIndex => _selectedIndex;
    public long QueryVersion => Volatile.Read(ref _queryVersion);
    public long AppliedQueryVersion => Volatile.Read(ref _appliedQueryVersion);
    public string AppliedQuery => _appliedQuery;
    public bool IsSearchPending => _isSearchPending;

    /// <summary>
    /// Returns true if the current selection/results do not yet reflect the exact latest input text
    /// (prevents rapid typing + Enter from launching a stale item or Home favorite).
    /// </summary>
    public bool IsQueryStale(string? currentInput)
    {
        string normalized = (currentInput ?? string.Empty).Trim();
        return _isSearchPending ||
               Volatile.Read(ref _appliedQueryVersion) != Volatile.Read(ref _queryVersion) ||
               !string.Equals(_appliedQuery, normalized, StringComparison.Ordinal);
    }

    public LaunchItem? SelectedItem => GetItemInZone(_activeZone, _selectedIndex);

    public event Action<LaunchItem?>? SelectionChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    public CommandSpaceViewModel(SearchEngine searchEngine, SettingsStore settingsStore, Dispatcher dispatcher)
    {
        _searchEngine = searchEngine;
        _settingsStore = settingsStore;
        _dispatcher = dispatcher;
    }

    public void RefreshHome(bool loadIconsSync = false)
    {
        Favorites.Clear();
        foreach (var f in _searchEngine.GetFavorites(maxCount: 64, loadIconsSync: loadIconsSync))
            Favorites.Add(f);

        Recent.Clear();
        foreach (var r in _searchEngine.GetRecentLaunches(limit: 4, deduplicateFavorites: true, loadIconsSync: loadIconsSync))
            Recent.Add(r);

        QuickAccess.Clear();
        foreach (var q in _searchEngine.GetQuickAccessItems())
            QuickAccess.Add(q);

        if (!loadIconsSync)
        {
            PopulateIconsAsync(Favorites, 96);
            PopulateIconsAsync(Recent, 64);
        }

        if (!IsSearchMode)
        {
            SelectDefaultHomeItem();
        }
    }

    public void SelectDefaultHomeItem()
    {
        ClearAllSelections();
        if (Favorites.Count > 0)
        {
            SetSelection(CommandSpaceZone.Favorites, 0);
        }
        else if (Recent.Count > 0)
        {
            SetSelection(CommandSpaceZone.Recent, 0);
        }
        else if (QuickAccess.Count > 0)
        {
            SetSelection(CommandSpaceZone.QuickAccess, 0);
        }
        else
        {
            _selectedIndex = -1;
            SelectionChanged?.Invoke(null);
        }
    }

    /// <summary>
    /// Executes query asynchronously on background thread with a monotonic version guard,
    /// cancelling any stale in-flight search so out-of-order responses can never overwrite newer input.
    /// </summary>
    public async Task<bool> ApplyQueryAsync(string query, bool loadIconsSync = false)
    {
        long version = Interlocked.Increment(ref _queryVersion);
        string trimmed = (query ?? string.Empty).Trim();
        _latestRequestedQuery = trimmed;
        _isSearchPending = true;

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        if (trimmed.Length == 0)
        {
            if (Volatile.Read(ref _queryVersion) != version) return false;
            IsSearchMode = false;
            ActiveCalculation = null;
            SearchResults.Clear();
            SelectDefaultHomeItem();
            _appliedQuery = string.Empty;
            Volatile.Write(ref _appliedQueryVersion, version);
            _isSearchPending = false;
            return true;
        }

        SearchResponse response;
        try
        {
            response = loadIconsSync
                ? _searchEngine.Search(trimmed, maxResults: 16, loadIconsSync: true)
                : await _searchEngine.SearchAsync(trimmed, maxResults: 16, ct: ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        // Strict monotonic version guard: discard if a newer query arrived while this search was in flight
        if (ct.IsCancellationRequested || Volatile.Read(ref _queryVersion) != version)
            return false;

        IsSearchMode = true;
        ActiveCalculation = response.Calculation;
        SearchResults.Clear();

        if (response.Calculation is not null)
        {
            ClearAllSelections();
            _activeZone = CommandSpaceZone.Calculator;
            _selectedIndex = 0;
            _appliedQuery = trimmed;
            Volatile.Write(ref _appliedQueryVersion, version);
            _isSearchPending = false;
            SelectionChanged?.Invoke(null);
            return true;
        }

        foreach (var item in response.Items)
            SearchResults.Add(item);

        if (!loadIconsSync)
        {
            PopulateIconsAsync(SearchResults, 64);
        }

        ClearAllSelections();
        if (SearchResults.Count > 0)
        {
            SetSelection(CommandSpaceZone.SearchResults, 0);
        }
        else
        {
            _activeZone = CommandSpaceZone.SearchResults;
            _selectedIndex = -1;
            SelectionChanged?.Invoke(null);
        }

        _appliedQuery = trimmed;
        Volatile.Write(ref _appliedQueryVersion, version);
        _isSearchPending = false;
        return true;
    }

    /// <summary>
    /// Guarantees that the selection matches the exact current query before Enter executes/copies.
    /// Returns true ONLY if the latest query is cleanly applied and no newer input superseded it.
    /// </summary>
    public async Task<bool> EnsureLatestQueryAppliedAsync(string currentInput)
    {
        if (!IsQueryStale(currentInput)) return true;

        bool applied = await ApplyQueryAsync(currentInput ?? string.Empty, loadIconsSync: false);
        return applied && !IsQueryStale(currentInput);
    }

    public void CancelPending()
    {
        Interlocked.Increment(ref _queryVersion);
        _isSearchPending = false;
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
        _iconCts?.Cancel();
        _iconCts?.Dispose();
        _iconCts = null;
    }

    /// <summary>
    /// Full keyboard navigation across ALL interactive zones:
    /// In Home: Favorites (Left/Right/Down) -> Recent (Up/Down) -> QuickAccess (Left/Right/Up)
    /// In Search: SearchResults (Up/Down)
    /// </summary>
    public void MoveSelection(int deltaY, int deltaX = 0)
    {
        if (IsSearchMode)
        {
            if (HasCalculation || SearchResults.Count == 0) return;
            int step = deltaY != 0 ? deltaY : deltaX;
            if (step == 0) return;
            int next = _selectedIndex < 0 ? 0 : (_selectedIndex + step + SearchResults.Count) % SearchResults.Count;
            SetSelection(CommandSpaceZone.SearchResults, next);
            return;
        }

        // Home mode navigation across all 3 interactive zones
        if (deltaX != 0)
        {
            if (_activeZone == CommandSpaceZone.Favorites && Favorites.Count > 0)
            {
                int next = (_selectedIndex + deltaX + Favorites.Count) % Favorites.Count;
                SetSelection(CommandSpaceZone.Favorites, next);
            }
            else if (_activeZone == CommandSpaceZone.QuickAccess && QuickAccess.Count > 0)
            {
                int next = (_selectedIndex + deltaX + QuickAccess.Count) % QuickAccess.Count;
                SetSelection(CommandSpaceZone.QuickAccess, next);
            }
            return;
        }

        if (deltaY > 0)
        {
            MoveDownHome();
        }
        else if (deltaY < 0)
        {
            MoveUpHome();
        }
    }

    public void SelectItem(LaunchItem item)
    {
        int idx;
        if ((idx = SearchResults.IndexOf(item)) >= 0) { SetSelection(CommandSpaceZone.SearchResults, idx); return; }
        if ((idx = Favorites.IndexOf(item)) >= 0) { SetSelection(CommandSpaceZone.Favorites, idx); return; }
        if ((idx = Recent.IndexOf(item)) >= 0) { SetSelection(CommandSpaceZone.Recent, idx); return; }
        if ((idx = QuickAccess.IndexOf(item)) >= 0) { SetSelection(CommandSpaceZone.QuickAccess, idx); }
    }

    public bool ReorderFavorite(string draggedId, string targetId)
    {
        bool changed = _settingsStore.ReorderFavorite(draggedId, targetId);
        if (changed) RefreshHome(loadIconsSync: false);
        return changed;
    }

    public (bool Pinned, string NotificationText) ToggleFavorite(LaunchItem item)
    {
        if (!item.CanPin) return (false, string.Empty);

        bool pinned = _settingsStore.ToggleFavorite(new FavoriteEntry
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

        item.IsFavorite = pinned;
        var loc = LocalizationService.Instance;
        string notif = pinned
            ? loc.Format("notif.favorited", item.Title)
            : loc.Format("notif.unfavorited", item.Title);

        if (!IsSearchMode)
        {
            RefreshHome(loadIconsSync: false);
        }

        return (pinned, notif);
    }

    public string RemoveFavorite(LaunchItem item)
    {
        if (!_settingsStore.RemoveFavorite(item.Id)) return string.Empty;
        item.IsFavorite = false;
        RefreshHome(loadIconsSync: false);
        return LocalizationService.Instance.Format("notif.unfavorited", item.Title);
    }

    private void MoveDownHome()
    {
        if (_activeZone == CommandSpaceZone.Favorites)
        {
            if (Recent.Count > 0) SetSelection(CommandSpaceZone.Recent, 0);
            else if (QuickAccess.Count > 0) SetSelection(CommandSpaceZone.QuickAccess, 0);
        }
        else if (_activeZone == CommandSpaceZone.Recent)
        {
            if (_selectedIndex + 1 < Recent.Count) SetSelection(CommandSpaceZone.Recent, _selectedIndex + 1);
            else if (QuickAccess.Count > 0) SetSelection(CommandSpaceZone.QuickAccess, 0);
            else if (Favorites.Count > 0) SetSelection(CommandSpaceZone.Favorites, 0);
        }
        else if (_activeZone == CommandSpaceZone.QuickAccess)
        {
            if (Favorites.Count > 0) SetSelection(CommandSpaceZone.Favorites, 0);
            else if (Recent.Count > 0) SetSelection(CommandSpaceZone.Recent, 0);
        }
    }

    private void MoveUpHome()
    {
        if (_activeZone == CommandSpaceZone.QuickAccess)
        {
            if (Recent.Count > 0) SetSelection(CommandSpaceZone.Recent, Recent.Count - 1);
            else if (Favorites.Count > 0) SetSelection(CommandSpaceZone.Favorites, 0);
        }
        else if (_activeZone == CommandSpaceZone.Recent)
        {
            if (_selectedIndex > 0) SetSelection(CommandSpaceZone.Recent, _selectedIndex - 1);
            else if (Favorites.Count > 0) SetSelection(CommandSpaceZone.Favorites, 0);
            else if (QuickAccess.Count > 0) SetSelection(CommandSpaceZone.QuickAccess, 0);
        }
        else if (_activeZone == CommandSpaceZone.Favorites)
        {
            if (QuickAccess.Count > 0) SetSelection(CommandSpaceZone.QuickAccess, 0);
            else if (Recent.Count > 0) SetSelection(CommandSpaceZone.Recent, Recent.Count - 1);
        }
    }

    private void SetSelection(CommandSpaceZone zone, int index)
    {
        ClearAllSelections();
        _activeZone = zone;
        _selectedIndex = index;

        var item = GetItemInZone(zone, index);
        if (item is not null)
        {
            item.IsSelected = true;
        }
        SelectionChanged?.Invoke(item);
    }

    private void ClearAllSelections()
    {
        foreach (var i in Favorites) i.IsSelected = false;
        foreach (var i in Recent) i.IsSelected = false;
        foreach (var i in QuickAccess) i.IsSelected = false;
        foreach (var i in SearchResults) i.IsSelected = false;
    }

    private LaunchItem? GetItemInZone(CommandSpaceZone zone, int index)
    {
        var list = zone switch
        {
            CommandSpaceZone.Favorites => Favorites,
            CommandSpaceZone.Recent => Recent,
            CommandSpaceZone.QuickAccess => QuickAccess,
            CommandSpaceZone.SearchResults => SearchResults,
            _ => null
        };

        if (list is null || index < 0 || index >= list.Count) return null;
        return list[index];
    }

    private void PopulateIconsAsync(IEnumerable<LaunchItem> items, int pixelSize)
    {
        var pending = items
            .Where(i => i.Kind == LaunchItemKind.App && i.AppIcon is null)
            .ToList();
        if (pending.Count == 0) return;

        _iconCts?.Cancel();
        _iconCts?.Dispose();
        _iconCts = new CancellationTokenSource();
        var ct = _iconCts.Token;

        _ = Task.Run(async () =>
        {
            foreach (var item in pending)
            {
                if (ct.IsCancellationRequested) break;
                string path = string.IsNullOrEmpty(item.IconPath) ? item.Target : item.IconPath;
                try
                {
                    var img = await IconExtractor.GetIconAsync(path, pixelSize, ct);
                    if (img is not null && !ct.IsCancellationRequested)
                    {
                        _ = _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                        {
                            if (!ct.IsCancellationRequested)
                                item.AppIcon = img;
                        });
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Vector fallback remains visible
                }
            }
        }, ct);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
