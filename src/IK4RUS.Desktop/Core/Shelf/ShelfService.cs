using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Shelf;

public enum ShelfItemKind
{
    File,
    Folder,
    Image,
    Text,
    Url
}

public sealed class ShelfItem : INotifyPropertyChanged
{
    private bool _isPinned;
    private bool _isSelected;
    private bool _isMissingOnDisk;
    private BitmapSource? _thumbnail;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public ShelfItemKind Kind { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string? FilePath { get; init; }
    public string? TextContent { get; init; }
    public long SizeBytes { get; init; }
    public DateTime AddedUtc { get; init; } = DateTime.UtcNow;

    public string ExtensionLabel
    {
        get
        {
            if (Kind == ShelfItemKind.Folder) return "DIR";
            if (Kind == ShelfItemKind.Url) return "URL";
            if (Kind == ShelfItemKind.Text) return "TXT";
            string ext = string.IsNullOrEmpty(FilePath) ? string.Empty : Path.GetExtension(FilePath).TrimStart('.').ToUpperInvariant();
            if (string.IsNullOrEmpty(ext)) return Kind == ShelfItemKind.Image ? "IMG" : "FILE";
            return ext.Length > 5 ? ext[..5] : ext;
        }
    }

    public string SizeLabel => Kind switch
    {
        ShelfItemKind.Folder => IsMissingOnDisk ? "Klasör · eksik" : "Klasör",
        ShelfItemKind.Url => "URL",
        ShelfItemKind.Text => $"{TextContent?.Length ?? 0} kar.",
        _ => IsMissingOnDisk ? $"{ExtensionLabel} · eksik" : $"{ExtensionLabel} · {FormatBytes(SizeBytes)}"
    };

    public string IconKey => Kind switch
    {
        ShelfItemKind.Folder => "IconFolder",
        ShelfItemKind.Image => "IconEye",
        ShelfItemKind.Url => "IconWeb",
        ShelfItemKind.Text => "IconDocuments",
        _ => "IconDocuments"
    };

    public bool HasThumbnail => _thumbnail is not null;

    public BitmapSource? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (ReferenceEquals(_thumbnail, value)) return;
            _thumbnail = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasThumbnail));
        }
    }

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned == value) return;
            _isPinned = value;
            OnPropertyChanged();
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public bool IsMissingOnDisk
    {
        get => _isMissingOnDisk;
        set
        {
            if (_isMissingOnDisk == value) return;
            _isMissingOnDisk = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SizeLabel));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) return "0 B";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }
}

/// <summary>
/// Named temporary or pinned shelf bucket holding reference-only ShelfItem entries.
/// </summary>
public sealed class ShelfCollection : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private bool _isPinnedShelf;
    private bool _isActive;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
    public ObservableCollection<ShelfItem> Items { get; } = [];

    public string Name
    {
        get => _name;
        set
        {
            string clean = string.IsNullOrWhiteSpace(value) ? "Raf" : value.Trim();
            if (_name == clean) return;
            _name = clean;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TabLabel));
        }
    }

    public bool IsPinnedShelf
    {
        get => _isPinnedShelf;
        set
        {
            if (_isPinnedShelf == value) return;
            _isPinnedShelf = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TabLabel));
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            OnPropertyChanged();
        }
    }

    public int Count => Items.Count;
    public string TabLabel => IsPinnedShelf ? $"★ {Name} ({Items.Count})" : $"{Name} ({Items.Count})";

    internal void NotifyCountChanged()
    {
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(TabLabel));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// Reference-only multi-shelf file, folder, image, text, and URL staging service for IK4RUS File Shelf 2.0.
/// Safety guarantee: NEVER moves, renames, copies, modifies, or deletes original files on disk.
/// Removing items, clearing, switching, or deleting shelves strictly manipulates in-memory/JSON references.
/// </summary>
public sealed class ShelfService
{
    public const int MaxItems = 120;
    public const int MaxShelves = 12;
    public const int MaxThumbnailCache = 48;
    public const string DefaultShelfId = "default";

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".ico"
    };

    private readonly BoundedLruCache<string, BitmapSource> _thumbCache = new(MaxThumbnailCache, StringComparer.OrdinalIgnoreCase);
    private string _storagePath;

    public int CachedThumbnailCount => _thumbCache.Count;
    public bool PersistPinnedShelves { get; private set; }
    public bool PersistTemporaryShelves { get; private set; }

    public ObservableCollection<ShelfCollection> Shelves { get; } = [];
    public ShelfCollection ActiveShelf { get; private set; }
    public string ActiveShelfId => ActiveShelf.Id;

    /// <summary>
    /// Synchronized view of the active shelf's items (100% backward-compatible with V1.5 callers).
    /// </summary>
    public ObservableCollection<ShelfItem> Items { get; } = [];

    public event Action<int>? ItemsAdded;
    public event Action<ShelfCollection, int>? ItemsAddedToShelf;
    public event Action<ShelfCollection>? ActiveShelfChanged;
    public event Action? ShelvesChanged;

    public ShelfService(string? customStoragePath = null)
    {
        _storagePath = customStoragePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IK4RUS", "Desktop", "shelf_state.json");

        var initial = new ShelfCollection
        {
            Id = DefaultShelfId,
            Name = "Hızlı Raf",
            IsPinnedShelf = false,
            IsActive = true
        };
        Shelves.Add(initial);
        ActiveShelf = initial;
    }

    public void ConfigurePersistence(bool persistPinned, bool persistTemporary, string? customStoragePath = null)
    {
        if (!string.IsNullOrWhiteSpace(customStoragePath))
            _storagePath = customStoragePath;

        bool wasPersisting = PersistPinnedShelves || PersistTemporaryShelves;
        PersistPinnedShelves = persistPinned;
        PersistTemporaryShelves = persistTemporary;

        if (!persistPinned && !persistTemporary)
        {
            if (wasPersisting) DeletePersistedState();
            return;
        }

        if (Shelves.Count == 1 && ActiveShelf.Items.Count == 0 && File.Exists(_storagePath))
        {
            TryLoadPersistedShelves(loadThumbnails: false);
        }
        else
        {
            SavePersistedShelves();
        }
    }

    public ShelfCollection CreateShelf(string name, bool isPinnedShelf = false, bool activate = true)
    {
        if (Shelves.Count >= MaxShelves)
            return ActiveShelf;

        string clean = string.IsNullOrWhiteSpace(name) ? $"Raf {Shelves.Count + 1}" : name.Trim();
        var shelf = new ShelfCollection
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            Name = clean,
            IsPinnedShelf = isPinnedShelf
        };
        Shelves.Add(shelf);

        if (activate)
        {
            SwitchShelf(shelf.Id);
        }
        else
        {
            ShelvesChanged?.Invoke();
            PersistIfEnabled();
        }
        return shelf;
    }

    public bool SwitchShelf(string shelfIdOrName)
    {
        if (string.IsNullOrWhiteSpace(shelfIdOrName)) return false;
        var target = FindShelf(shelfIdOrName);
        if (target is null) return false;

        foreach (var s in Shelves) s.IsActive = ReferenceEquals(s, target);
        ActiveShelf = target;
        SyncActiveItemsView();
        ActiveShelfChanged?.Invoke(target);
        ShelvesChanged?.Invoke();
        PersistIfEnabled();
        return true;
    }

    public bool RenameShelf(string shelfId, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return false;
        var shelf = FindShelf(shelfId);
        if (shelf is null) return false;
        shelf.Name = newName.Trim();
        ShelvesChanged?.Invoke();
        PersistIfEnabled();
        return true;
    }

    public bool ToggleShelfPinned(string shelfId)
    {
        var shelf = FindShelf(shelfId);
        if (shelf is null) return false;
        shelf.IsPinnedShelf = !shelf.IsPinnedShelf;
        ShelvesChanged?.Invoke();
        PersistIfEnabled();
        return shelf.IsPinnedShelf;
    }

    /// <summary>
    /// Removes a shelf bucket and its in-memory references only. NEVER touches original files on disk.
    /// </summary>
    public bool RemoveShelf(string shelfId)
    {
        if (Shelves.Count <= 1) return false;
        var shelf = FindShelf(shelfId);
        if (shelf is null) return false;

        bool wasActive = ReferenceEquals(shelf, ActiveShelf);
        Shelves.Remove(shelf);

        if (wasActive)
        {
            var next = Shelves[0];
            foreach (var s in Shelves) s.IsActive = ReferenceEquals(s, next);
            ActiveShelf = next;
            SyncActiveItemsView();
            ActiveShelfChanged?.Invoke(next);
        }

        ShelvesChanged?.Invoke();
        PersistIfEnabled();
        return true;
    }

    public ShelfCollection? FindShelf(string? shelfIdOrName)
    {
        if (string.IsNullOrWhiteSpace(shelfIdOrName)) return null;
        string needle = shelfIdOrName.Trim();
        return Shelves.FirstOrDefault(s => string.Equals(s.Id, needle, StringComparison.OrdinalIgnoreCase))
            ?? Shelves.FirstOrDefault(s => string.Equals(s.Name, needle, StringComparison.OrdinalIgnoreCase));
    }

    public int AddPaths(IEnumerable<string> paths, bool loadThumbnails = true, string? targetShelfId = null)
    {
        var shelf = ResolveTargetShelf(targetShelfId);
        int added = 0;
        foreach (string raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string full;
            try { full = Path.GetFullPath(raw.Trim()); }
            catch { continue; }

            bool isDir = Directory.Exists(full);
            bool isFile = !isDir && File.Exists(full);
            if (!isDir && !isFile) continue;

            // Avoid duplicate reference to the exact same path within target shelf
            if (shelf.Items.Any(i => string.Equals(i.FilePath, full, StringComparison.OrdinalIgnoreCase)))
                continue;

            ShelfItemKind kind = isDir
                ? ShelfItemKind.Folder
                : (ImageExtensions.Contains(Path.GetExtension(full)) ? ShelfItemKind.Image : ShelfItemKind.File);

            long size = 0;
            if (isFile)
            {
                try { size = new FileInfo(full).Length; } catch { }
            }

            string name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(name)) name = full;

            var item = new ShelfItem
            {
                Kind = kind,
                DisplayName = name,
                Subtitle = Path.GetDirectoryName(full) ?? string.Empty,
                FilePath = full,
                SizeBytes = size
            };

            if (loadThumbnails)
            {
                item.Thumbnail = TryLoadBoundedThumbnail(full, kind);
            }

            InsertBounded(shelf, item);
            added++;
        }

        if (added > 0)
        {
            shelf.NotifyCountChanged();
            if (ReferenceEquals(shelf, ActiveShelf)) SyncActiveItemsView();
            PersistIfEnabled();
            ItemsAdded?.Invoke(added);
            ItemsAddedToShelf?.Invoke(shelf, added);
            ShelvesChanged?.Invoke();
        }
        return added;
    }

    public ShelfItem? AddTextOrUrl(string? rawText, string? targetShelfId = null)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return null;
        var shelf = ResolveTargetShelf(targetShelfId);

        string trimmed = rawText.Trim();
        bool isUrl = Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
                     (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

        // Dedupe exact same text/URL inside target shelf
        var existing = shelf.Items.FirstOrDefault(i =>
            i.Kind is ShelfItemKind.Text or ShelfItemKind.Url &&
            string.Equals(i.TextContent, trimmed, StringComparison.Ordinal));
        if (existing is not null)
            return existing;

        string preview = trimmed.Replace("\r", " ").Replace("\n", " ");
        if (preview.Length > 72) preview = preview[..72] + "…";

        var item = new ShelfItem
        {
            Kind = isUrl ? ShelfItemKind.Url : ShelfItemKind.Text,
            DisplayName = isUrl ? (uri!.Host + uri.AbsolutePath.TrimEnd('/')) : preview,
            Subtitle = isUrl ? trimmed : $"{trimmed.Length} karakter metin",
            TextContent = trimmed,
            SizeBytes = trimmed.Length
        };

        InsertBounded(shelf, item);
        shelf.NotifyCountChanged();
        if (ReferenceEquals(shelf, ActiveShelf)) SyncActiveItemsView();
        PersistIfEnabled();
        ItemsAdded?.Invoke(1);
        ItemsAddedToShelf?.Invoke(shelf, 1);
        ShelvesChanged?.Invoke();
        return item;
    }

    public int MoveItemsToShelf(IEnumerable<string> itemIds, string targetShelfId)
    {
        var target = FindShelf(targetShelfId);
        if (target is null || ReferenceEquals(target, ActiveShelf)) return 0;

        var idSet = new HashSet<string>(itemIds, StringComparer.Ordinal);
        if (idSet.Count == 0) return 0;

        int moved = 0;
        for (int i = ActiveShelf.Items.Count - 1; i >= 0; i--)
        {
            var item = ActiveShelf.Items[i];
            if (!idSet.Contains(item.Id)) continue;

            ActiveShelf.Items.RemoveAt(i);
            item.IsSelected = false;
            bool dup = !string.IsNullOrEmpty(item.FilePath) &&
                       target.Items.Any(t => string.Equals(t.FilePath, item.FilePath, StringComparison.OrdinalIgnoreCase));
            if (!dup) InsertBounded(target, item);
            moved++;
        }

        if (moved > 0)
        {
            ActiveShelf.NotifyCountChanged();
            target.NotifyCountChanged();
            SyncActiveItemsView();
            PersistIfEnabled();
            ShelvesChanged?.Invoke();
        }
        return moved;
    }

    public bool TogglePin(string itemId)
    {
        var item = ActiveShelf.Items.FirstOrDefault(i => i.Id == itemId);
        if (item is null) return false;
        item.IsPinned = !item.IsPinned;
        ReorderPinnedFirst(ActiveShelf);
        SyncActiveItemsView();
        PersistIfEnabled();
        return item.IsPinned;
    }

    /// <summary>
    /// Removes ONLY the reference from the active Shelf. NEVER touches the original file or folder on disk.
    /// </summary>
    public bool RemoveItem(string itemId)
    {
        var item = ActiveShelf.Items.FirstOrDefault(i => i.Id == itemId);
        if (item is null) return false;
        ActiveShelf.Items.Remove(item);
        ActiveShelf.NotifyCountChanged();
        SyncActiveItemsView();
        PersistIfEnabled();
        ShelvesChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Clears references in the active Shelf (preserves pinned items unless includePinned is true).
    /// NEVER deletes or modifies original files on disk.
    /// </summary>
    public int Clear(bool includePinned = false)
    {
        int removed = 0;
        for (int i = ActiveShelf.Items.Count - 1; i >= 0; i--)
        {
            if (includePinned || !ActiveShelf.Items[i].IsPinned)
            {
                ActiveShelf.Items.RemoveAt(i);
                removed++;
            }
        }
        if (removed > 0)
        {
            ActiveShelf.NotifyCountChanged();
            SyncActiveItemsView();
            PersistIfEnabled();
            ShelvesChanged?.Invoke();
        }
        return removed;
    }

    public void SelectAll(bool selected)
    {
        foreach (var item in ActiveShelf.Items) item.IsSelected = selected;
    }

    public void SelectRange(ShelfItem anchor, ShelfItem target)
    {
        int i1 = ActiveShelf.Items.IndexOf(anchor);
        int i2 = ActiveShelf.Items.IndexOf(target);
        if (i1 < 0 || i2 < 0) return;
        int start = Math.Min(i1, i2);
        int end = Math.Max(i1, i2);
        for (int i = 0; i < ActiveShelf.Items.Count; i++)
            ActiveShelf.Items[i].IsSelected = i >= start && i <= end;
    }

    public IReadOnlyList<ShelfItem> GetDragTargets(ShelfItem? primaryItem)
    {
        var selected = ActiveShelf.Items.Where(i => i.IsSelected).ToList();
        if (primaryItem is not null && !selected.Contains(primaryItem))
        {
            return [primaryItem];
        }
        return selected.Count > 0 ? selected : (primaryItem is not null ? [primaryItem] : []);
    }

    /// <summary>
    /// Builds a standard Windows drag-out DataObject (DataFormats.FileDrop + Preferred DropEffect=COPY for existing
    /// file/folder references; UnicodeText for text/URL snippets). Strictly Copy/Link so original files remain safe.
    /// </summary>
    public DataObject? CreateDragDataObject(IReadOnlyList<ShelfItem> items)
    {
        if (items.Count == 0) return null;

        var existingPaths = items
            .Where(i => !string.IsNullOrEmpty(i.FilePath) && (File.Exists(i.FilePath) || Directory.Exists(i.FilePath)))
            .Select(i => i.FilePath!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (existingPaths.Length > 0)
        {
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, existingPaths);
            // Explicitly signal DROPEFFECT_COPY (1) so Windows Explorer and external drop targets copy/upload instead of moving originals
            var preferredCopy = new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Copy));
            data.SetData("Preferred DropEffect", preferredCopy);
            return data;
        }

        var textParts = items
            .Where(i => !string.IsNullOrWhiteSpace(i.TextContent))
            .Select(i => i.TextContent!)
            .ToArray();

        if (textParts.Length > 0)
        {
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, string.Join(Environment.NewLine, textParts));
            return data;
        }

        return null;
    }

    public void RefreshExistenceStatus()
    {
        foreach (var shelf in Shelves)
        {
            foreach (var item in shelf.Items)
            {
                if (!string.IsNullOrEmpty(item.FilePath))
                {
                    item.IsMissingOnDisk = !File.Exists(item.FilePath) && !Directory.Exists(item.FilePath);
                }
            }
        }
    }

    public bool SavePersistedShelves()
    {
        if (!PersistPinnedShelves && !PersistTemporaryShelves)
            return false;

        try
        {
            var shelvesToSave = Shelves
                .Where(s => (s.IsPinnedShelf && PersistPinnedShelves) || (!s.IsPinnedShelf && PersistTemporaryShelves))
                .Select(s => new PersistedShelfBucket
                {
                    Id = s.Id,
                    Name = s.Name,
                    IsPinnedShelf = s.IsPinnedShelf,
                    CreatedUtc = s.CreatedUtc,
                    Items = s.Items.Select(i => new PersistedShelfItem
                    {
                        Id = i.Id,
                        Kind = i.Kind.ToString(),
                        DisplayName = i.DisplayName,
                        Subtitle = i.Subtitle,
                        FilePath = i.FilePath,
                        TextContent = i.TextContent,
                        SizeBytes = i.SizeBytes,
                        AddedUtc = i.AddedUtc,
                        IsPinned = i.IsPinned
                    }).ToList()
                }).ToList();

            var state = new PersistedShelfState
            {
                SchemaVersion = 2,
                ActiveShelfId = ActiveShelf.Id,
                Shelves = shelvesToSave
            };

            string? dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = _storagePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _storagePath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool TryLoadPersistedShelves(bool loadThumbnails = false)
    {
        if (!File.Exists(_storagePath)) return false;
        try
        {
            string json = File.ReadAllText(_storagePath);
            var state = JsonSerializer.Deserialize<PersistedShelfState>(json);
            if (state?.Shelves is null || state.Shelves.Count == 0) return false;

            var loaded = new List<ShelfCollection>();
            foreach (var b in state.Shelves.Take(MaxShelves))
            {
                if (b.IsPinnedShelf && !PersistPinnedShelves) continue;
                if (!b.IsPinnedShelf && !PersistTemporaryShelves) continue;

                var col = new ShelfCollection
                {
                    Id = string.IsNullOrWhiteSpace(b.Id) ? Guid.NewGuid().ToString("N")[..12] : b.Id,
                    Name = string.IsNullOrWhiteSpace(b.Name) ? "Raf" : b.Name,
                    IsPinnedShelf = b.IsPinnedShelf,
                    CreatedUtc = b.CreatedUtc == default ? DateTime.UtcNow : b.CreatedUtc
                };

                foreach (var r in (b.Items ?? []).Take(MaxItems))
                {
                    if (!Enum.TryParse<ShelfItemKind>(r.Kind, true, out var kind)) continue;
                    bool missing = !string.IsNullOrEmpty(r.FilePath) && !File.Exists(r.FilePath) && !Directory.Exists(r.FilePath);
                    var item = new ShelfItem
                    {
                        Id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N") : r.Id,
                        Kind = kind,
                        DisplayName = r.DisplayName ?? string.Empty,
                        Subtitle = r.Subtitle ?? string.Empty,
                        FilePath = r.FilePath,
                        TextContent = r.TextContent,
                        SizeBytes = r.SizeBytes,
                        AddedUtc = r.AddedUtc == default ? DateTime.UtcNow : r.AddedUtc,
                        IsPinned = r.IsPinned,
                        IsMissingOnDisk = missing
                    };
                    if (loadThumbnails && !missing && !string.IsNullOrEmpty(item.FilePath))
                        item.Thumbnail = TryLoadBoundedThumbnail(item.FilePath, kind);
                    col.Items.Add(item);
                }
                col.NotifyCountChanged();
                loaded.Add(col);
            }

            if (loaded.Count == 0) return false;

            Shelves.Clear();
            foreach (var c in loaded) Shelves.Add(c);

            var active = loaded.FirstOrDefault(s => string.Equals(s.Id, state.ActiveShelfId, StringComparison.OrdinalIgnoreCase)) ?? loaded[0];
            foreach (var s in Shelves) s.IsActive = ReferenceEquals(s, active);
            ActiveShelf = active;
            SyncActiveItemsView();
            ActiveShelfChanged?.Invoke(active);
            ShelvesChanged?.Invoke();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void DeletePersistedState()
    {
        try
        {
            if (File.Exists(_storagePath)) File.Delete(_storagePath);
        }
        catch { }
    }

    public void ClearThumbnailCache() => _thumbCache.Clear();

    public int TotalItemCountAcrossShelves => Shelves.Sum(s => s.Items.Count);

    private ShelfCollection ResolveTargetShelf(string? targetShelfId)
    {
        if (!string.IsNullOrWhiteSpace(targetShelfId))
        {
            var found = FindShelf(targetShelfId);
            if (found is not null) return found;
        }
        return ActiveShelf;
    }

    private void SyncActiveItemsView()
    {
        Items.Clear();
        foreach (var item in ActiveShelf.Items)
            Items.Add(item);
    }

    private void PersistIfEnabled()
    {
        if (PersistPinnedShelves || PersistTemporaryShelves)
            SavePersistedShelves();
    }

    private static void InsertBounded(ShelfCollection shelf, ShelfItem item)
    {
        int insertIndex = 0;
        while (insertIndex < shelf.Items.Count && shelf.Items[insertIndex].IsPinned)
            insertIndex++;
        shelf.Items.Insert(insertIndex, item);

        while (shelf.Items.Count > MaxItems)
        {
            int victim = shelf.Items.Count - 1;
            while (victim > 0 && shelf.Items[victim].IsPinned) victim--;
            shelf.Items.RemoveAt(victim);
        }
    }

    private static void ReorderPinnedFirst(ShelfCollection shelf)
    {
        var ordered = shelf.Items.OrderByDescending(i => i.IsPinned).ThenByDescending(i => i.AddedUtc).ToList();
        shelf.Items.Clear();
        foreach (var it in ordered) shelf.Items.Add(it);
    }

    private BitmapSource? TryLoadBoundedThumbnail(string path, ShelfItemKind kind)
    {
        if (_thumbCache.TryGet(path, out var cached)) return cached;

        BitmapSource? result = null;
        try
        {
            if (kind == ShelfItemKind.Image && File.Exists(path))
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 64;
                bmp.StreamSource = fs;
                bmp.EndInit();
                bmp.Freeze();
                result = bmp;
            }
            else if (kind == ShelfItemKind.File)
            {
                result = IconExtractor.GetIcon(path, 48) as BitmapSource;
            }
        }
        catch { }

        if (result is not null)
        {
            _thumbCache.Set(path, result);
        }
        return result;
    }

    private sealed class PersistedShelfState
    {
        public int SchemaVersion { get; set; } = 2;
        public string ActiveShelfId { get; set; } = DefaultShelfId;
        public List<PersistedShelfBucket> Shelves { get; set; } = [];
    }

    private sealed class PersistedShelfBucket
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool IsPinnedShelf { get; set; }
        public DateTime CreatedUtc { get; set; }
        public List<PersistedShelfItem>? Items { get; set; }
    }

    private sealed class PersistedShelfItem
    {
        public string Id { get; set; } = string.Empty;
        public string Kind { get; set; } = "File";
        public string? DisplayName { get; set; }
        public string? Subtitle { get; set; }
        public string? FilePath { get; set; }
        public string? TextContent { get; set; }
        public long SizeBytes { get; set; }
        public DateTime AddedUtc { get; set; }
        public bool IsPinned { get; set; }
    }
}
