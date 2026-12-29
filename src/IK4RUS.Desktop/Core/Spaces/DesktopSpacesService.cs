using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Windows;

namespace IK4RUS.Desktop.Core.Spaces;

public sealed class DesktopSpaceDefinition
{
    public string Id { get; set; } = "space-" + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string IconKey { get; set; } = "IconWorkspace";
    public string AccentHex { get; set; } = "#B5F5A2";
    public string WidgetLayoutId { get; set; } = "default";
    public string? ThemeId { get; set; }
    public string? WorkspaceId { get; set; }
    public string? WindowLayoutId { get; set; }
    public string? WallpaperPresetId { get; set; }
    public List<string> PinnedAppTargets { get; set; } = [];
    public int Order { get; set; }
    public bool IsDefault { get; set; }
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public DesktopSpaceDefinition DeepClone(bool newId = false) => new()
    {
        Id = newId ? "space-" + Guid.NewGuid().ToString("N")[..8] : Id,
        Name = Name,
        Description = Description,
        IconKey = IconKey,
        AccentHex = AccentHex,
        WidgetLayoutId = WidgetLayoutId,
        ThemeId = ThemeId,
        WorkspaceId = WorkspaceId,
        WindowLayoutId = WindowLayoutId,
        WallpaperPresetId = WallpaperPresetId,
        PinnedAppTargets = [.. PinnedAppTargets],
        Order = Order,
        IsDefault = !newId && IsDefault,
        UpdatedUtc = UpdatedUtc
    };
}

public sealed record DesktopSpaceRollbackSnapshot(
    string PreviousSpaceId,
    string TargetSpaceId,
    string? PreviousThemeId,
    string? PreviousWidgetLayoutId,
    string? PreviousWorkspaceId,
    string? PreviousWallpaperPresetId,
    bool WindowLayoutWasRestored,
    DateTime CapturedUtc);

public sealed record DesktopSpaceSwitchResult(
    bool Success,
    bool Enabled,
    string ActiveSpaceId,
    string? PreviousSpaceId,
    bool ThemeApplied,
    bool WidgetLayoutApplied,
    int WindowLayoutAppliedCount,
    IReadOnlyList<string> Warnings,
    bool WorkspaceApplied = false,
    bool WallpaperPresetApplied = false,
    bool RolledBack = false);

internal sealed class DesktopSpacesStoreDocument
{
    public int FormatVersion { get; set; } = 1;
    public string ActiveSpaceId { get; set; } = "main";
    public List<DesktopSpaceDefinition> Spaces { get; set; } = [];
}

/// <summary>
/// V3.0 Desktop Spaces service (Feature #10):
/// Coordinates independent widget layouts, themes, workspaces, wallpaper presets, pinned apps,
/// and optional window layouts per space. Strictly opt-in/disableable, lazy-initialized,
/// event-driven, atomic JSON persistence, fault-isolated switching, transactional rollback on
/// failure, and reversible switchback undo.
/// </summary>
public sealed class DesktopSpacesService : IIk4rusService
{
    public const int MaxSpaces = 16;
    public const int MaxPinnedAppsPerSpace = 24;

    private static readonly Regex HexRegex = new(@"^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _storePath;
    private readonly List<DesktopSpaceDefinition> _spaces = [];

    private string _activeSpaceId = "main";
    private string? _previousSpaceId;
    private DesktopSpaceRollbackSnapshot? _lastSwitchSnapshot;
    private bool _isEnabled;
    private ServiceLifecycleState _state = ServiceLifecycleState.Stopped;

    public string ServiceId => "DesktopSpacesService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => (SpacesChanged?.GetInvocationList().Length ?? 0) + (ActiveSpaceChanged?.GetInvocationList().Length ?? 0);
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public bool IsEnabled => _isEnabled;
    public string ActiveSpaceId { get { lock (_gate) return _activeSpaceId; } }
    public string? PreviousSpaceId { get { lock (_gate) return _previousSpaceId; } }
    public DesktopSpaceRollbackSnapshot? LastSwitchSnapshot { get { lock (_gate) return _lastSwitchSnapshot; } }
    public bool CanRollbackLastSwitch { get { lock (_gate) return _lastSwitchSnapshot is not null; } }

    public event Action? SpacesChanged;
    public event Action<DesktopSpaceDefinition>? ActiveSpaceChanged;

    public DesktopSpacesService(string dataDirectory, bool enabled = false)
    {
        _storePath = Path.Combine(dataDirectory, "desktop_spaces.json");
        _isEnabled = enabled;
        _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        LoadOrSeed();
    }

    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            _isEnabled = enabled;
            _state = enabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;
        }
        SpacesChanged?.Invoke();
    }

    public IReadOnlyList<DesktopSpaceDefinition> GetSpaces()
    {
        lock (_gate)
        {
            return _spaces
                .OrderBy(s => s.Order)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Select(s => s.DeepClone())
                .ToList();
        }
    }

    public DesktopSpaceDefinition? GetSpace(string idOrName)
    {
        if (string.IsNullOrWhiteSpace(idOrName)) return null;
        string key = idOrName.Trim();
        lock (_gate)
        {
            var found = _spaces.FirstOrDefault(s =>
                s.Id.Equals(key, StringComparison.OrdinalIgnoreCase) ||
                s.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
            return found?.DeepClone();
        }
    }

    public DesktopSpaceDefinition GetActiveSpace()
    {
        lock (_gate)
        {
            var active = _spaces.FirstOrDefault(s => s.Id.Equals(_activeSpaceId, StringComparison.OrdinalIgnoreCase))
                         ?? _spaces[0];
            return active.DeepClone();
        }
    }

    public DesktopSpaceDefinition CreateSpace(
        string name,
        string? themeId = null,
        string? widgetLayoutId = null,
        string? workspaceId = null,
        string? windowLayoutId = null,
        string? accentHex = null,
        string? wallpaperPresetId = null)
    {
        DesktopSpaceDefinition result;
        lock (_gate)
        {
            if (_spaces.Count >= MaxSpaces)
                throw new InvalidOperationException($"Maximum {MaxSpaces} desktop spaces reached.");

            string id = "space-" + Guid.NewGuid().ToString("N")[..8];
            var created = new DesktopSpaceDefinition
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(name) ? $"Space {_spaces.Count + 1}" : name.Trim(),
                Description = "Independent desktop space",
                AccentHex = SanitizeHex(accentHex),
                ThemeId = string.IsNullOrWhiteSpace(themeId) ? null : themeId.Trim(),
                WidgetLayoutId = string.IsNullOrWhiteSpace(widgetLayoutId) ? id : widgetLayoutId.Trim(),
                WorkspaceId = string.IsNullOrWhiteSpace(workspaceId) ? null : workspaceId.Trim(),
                WindowLayoutId = string.IsNullOrWhiteSpace(windowLayoutId) ? null : windowLayoutId.Trim(),
                WallpaperPresetId = string.IsNullOrWhiteSpace(wallpaperPresetId) ? null : wallpaperPresetId.Trim(),
                Order = _spaces.Count,
                IsDefault = false,
                UpdatedUtc = DateTime.UtcNow
            };
            _spaces.Add(created);
            SaveLocked();
            result = created.DeepClone();
        }
        SpacesChanged?.Invoke();
        return result;
    }

    public bool UpdateSpace(DesktopSpaceDefinition updated)
    {
        if (updated is null || string.IsNullOrWhiteSpace(updated.Id)) return false;
        lock (_gate)
        {
            int idx = _spaces.FindIndex(s => s.Id.Equals(updated.Id, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return false;

            var sanitized = updated.DeepClone();
            sanitized.Name = string.IsNullOrWhiteSpace(sanitized.Name) ? _spaces[idx].Name : sanitized.Name.Trim();
            sanitized.AccentHex = SanitizeHex(sanitized.AccentHex);
            sanitized.WidgetLayoutId = string.IsNullOrWhiteSpace(sanitized.WidgetLayoutId)
                ? sanitized.Id
                : sanitized.WidgetLayoutId.Trim();
            sanitized.PinnedAppTargets = sanitized.PinnedAppTargets
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxPinnedAppsPerSpace)
                .ToList();
            sanitized.IsDefault = _spaces[idx].IsDefault;
            sanitized.UpdatedUtc = DateTime.UtcNow;

            _spaces[idx] = sanitized;
            SaveLocked();
        }
        SpacesChanged?.Invoke();
        return true;
    }

    public DesktopSpaceDefinition? DuplicateSpace(string sourceId, string? newName = null)
    {
        DesktopSpaceDefinition? result;
        lock (_gate)
        {
            if (_spaces.Count >= MaxSpaces) return null;
            var src = _spaces.FirstOrDefault(s => s.Id.Equals(sourceId, StringComparison.OrdinalIgnoreCase));
            if (src is null) return null;

            var copy = src.DeepClone(newId: true);
            copy.Name = string.IsNullOrWhiteSpace(newName) ? $"{src.Name} (Copy)" : newName.Trim();
            copy.WidgetLayoutId = copy.Id;
            copy.Order = _spaces.Count;
            copy.IsDefault = false;
            copy.UpdatedUtc = DateTime.UtcNow;
            _spaces.Add(copy);
            SaveLocked();
            result = copy.DeepClone();
        }
        SpacesChanged?.Invoke();
        return result;
    }

    public bool DeleteSpace(string spaceId)
    {
        if (string.IsNullOrWhiteSpace(spaceId)) return false;
        lock (_gate)
        {
            if (_spaces.Count <= 1) return false;
            var target = _spaces.FirstOrDefault(s => s.Id.Equals(spaceId, StringComparison.OrdinalIgnoreCase));
            if (target is null || target.IsDefault) return false;

            _spaces.Remove(target);
            if (_activeSpaceId.Equals(target.Id, StringComparison.OrdinalIgnoreCase))
                _activeSpaceId = _spaces[0].Id;
            if (string.Equals(_previousSpaceId, target.Id, StringComparison.OrdinalIgnoreCase))
                _previousSpaceId = null;
            if (_lastSwitchSnapshot is not null &&
                (_lastSwitchSnapshot.TargetSpaceId.Equals(target.Id, StringComparison.OrdinalIgnoreCase) ||
                 _lastSwitchSnapshot.PreviousSpaceId.Equals(target.Id, StringComparison.OrdinalIgnoreCase)))
            {
                _lastSwitchSnapshot = null;
            }

            for (int i = 0; i < _spaces.Count; i++) _spaces[i].Order = i;
            SaveLocked();
        }
        SpacesChanged?.Invoke();
        return true;
    }

    public bool ReorderSpaces(IReadOnlyList<string> orderedIds)
    {
        if (orderedIds is null || orderedIds.Count == 0) return false;
        lock (_gate)
        {
            var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < orderedIds.Count; i++)
                rank.TryAdd(orderedIds[i], i);

            _spaces.Sort((a, b) =>
            {
                int ra = rank.TryGetValue(a.Id, out int va) ? va : int.MaxValue;
                int rb = rank.TryGetValue(b.Id, out int vb) ? vb : int.MaxValue;
                int cmp = ra.CompareTo(rb);
                return cmp != 0 ? cmp : a.Order.CompareTo(b.Order);
            });
            for (int i = 0; i < _spaces.Count; i++) _spaces[i].Order = i;
            SaveLocked();
        }
        SpacesChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Switches the active Desktop Space and coordinates its bound Theme, isolated Widget Layout,
    /// Workspace, optional Wallpaper preset, and optional Desktop Layout Memory restore.
    /// Supports both fault-isolated best-effort switching (default) and strict atomic rollback
    /// (`rollbackOnFailure: true`) that reverts all applied bindings if any step fails.
    /// </summary>
    public DesktopSpaceSwitchResult SwitchToSpace(
        string idOrName,
        bool restoreWindowLayout = false,
        Action<string>? applyTheme = null,
        Action<string>? applyWidgetLayout = null,
        Func<string, LayoutApplyResult>? applyWindowLayout = null,
        Action<string>? ensureWidgetLayout = null,
        Action<string>? applyWorkspace = null,
        Action<string>? applyWallpaperPreset = null,
        Func<LayoutApplyResult>? undoWindowLayout = null,
        bool rollbackOnFailure = false)
    {
        if (!_isEnabled)
        {
            return new DesktopSpaceSwitchResult(
                Success: false, Enabled: false, ActiveSpaceId: ActiveSpaceId,
                PreviousSpaceId: PreviousSpaceId, ThemeApplied: false,
                WidgetLayoutApplied: false, WindowLayoutAppliedCount: 0,
                Warnings: ["Disabled"]);
        }

        DesktopSpaceDefinition? target;
        DesktopSpaceDefinition? previousDef;
        string prevId;
        string? prevPrevId;
        lock (_gate)
        {
            target = _spaces.FirstOrDefault(s =>
                s.Id.Equals(idOrName?.Trim(), StringComparison.OrdinalIgnoreCase) ||
                s.Name.Equals(idOrName?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return new DesktopSpaceSwitchResult(
                    false, true, _activeSpaceId, _previousSpaceId, false, false, 0,
                    [$"Space not found: {idOrName}"]);
            }

            prevId = _activeSpaceId;
            prevPrevId = _previousSpaceId;
            previousDef = _spaces.FirstOrDefault(s => s.Id.Equals(prevId, StringComparison.OrdinalIgnoreCase))?.DeepClone();

            if (!prevId.Equals(target.Id, StringComparison.OrdinalIgnoreCase))
                _previousSpaceId = prevId;
            _activeSpaceId = target.Id;
            SaveLocked();
            target = target.DeepClone();
        }

        var warnings = new List<string>();
        bool themeApplied = false;
        bool widgetApplied = false;
        bool workspaceApplied = false;
        bool wallpaperApplied = false;
        int windowMoved = 0;
        bool anyHardFailure = false;

        if (!string.IsNullOrWhiteSpace(target.ThemeId) && applyTheme is not null)
        {
            try
            {
                applyTheme(target.ThemeId);
                themeApplied = true;
            }
            catch (Exception ex)
            {
                FaultCount++;
                LastError = ex.Message;
                warnings.Add($"Theme failed: {ex.Message}");
                anyHardFailure = true;
            }
        }

        if ((!anyHardFailure || !rollbackOnFailure) && !string.IsNullOrWhiteSpace(target.WidgetLayoutId) && applyWidgetLayout is not null)
        {
            try
            {
                ensureWidgetLayout?.Invoke(target.WidgetLayoutId);
                applyWidgetLayout(target.WidgetLayoutId);
                widgetApplied = true;
            }
            catch (Exception ex)
            {
                FaultCount++;
                LastError = ex.Message;
                warnings.Add($"WidgetLayout failed: {ex.Message}");
                anyHardFailure = true;
            }
        }

        if ((!anyHardFailure || !rollbackOnFailure) && !string.IsNullOrWhiteSpace(target.WorkspaceId) && applyWorkspace is not null)
        {
            try
            {
                applyWorkspace(target.WorkspaceId);
                workspaceApplied = true;
            }
            catch (Exception ex)
            {
                FaultCount++;
                LastError = ex.Message;
                warnings.Add($"Workspace failed: {ex.Message}");
                anyHardFailure = true;
            }
        }

        if ((!anyHardFailure || !rollbackOnFailure) && !string.IsNullOrWhiteSpace(target.WallpaperPresetId) && applyWallpaperPreset is not null)
        {
            try
            {
                applyWallpaperPreset(target.WallpaperPresetId);
                wallpaperApplied = true;
            }
            catch (Exception ex)
            {
                FaultCount++;
                LastError = ex.Message;
                warnings.Add($"WallpaperPreset failed: {ex.Message}");
                anyHardFailure = true;
            }
        }

        if ((!anyHardFailure || !rollbackOnFailure) && restoreWindowLayout && !string.IsNullOrWhiteSpace(target.WindowLayoutId) && applyWindowLayout is not null)
        {
            try
            {
                var res = applyWindowLayout(target.WindowLayoutId);
                windowMoved = res.AppliedCount;
                if (!res.Enabled)
                    warnings.Add("Desktop Layout Memory disabled");
                else if (res.FailedCount > 0)
                    warnings.Add($"Window layout partial failure ({res.FailedCount})");
            }
            catch (Exception ex)
            {
                FaultCount++;
                LastError = ex.Message;
                warnings.Add($"WindowLayout failed: {ex.Message}");
                anyHardFailure = true;
            }
        }

        // Atomic rollback if requested and any binding failed
        if (rollbackOnFailure && anyHardFailure)
        {
            if (windowMoved > 0 && undoWindowLayout is not null)
            {
                try { undoWindowLayout(); } catch { }
            }
            if (wallpaperApplied && !string.IsNullOrWhiteSpace(previousDef?.WallpaperPresetId) && applyWallpaperPreset is not null)
            {
                try { applyWallpaperPreset(previousDef.WallpaperPresetId); } catch { }
            }
            if (workspaceApplied && !string.IsNullOrWhiteSpace(previousDef?.WorkspaceId) && applyWorkspace is not null)
            {
                try { applyWorkspace(previousDef.WorkspaceId); } catch { }
            }
            if (widgetApplied && !string.IsNullOrWhiteSpace(previousDef?.WidgetLayoutId) && applyWidgetLayout is not null)
            {
                try { applyWidgetLayout(previousDef.WidgetLayoutId); } catch { }
            }
            if (themeApplied && !string.IsNullOrWhiteSpace(previousDef?.ThemeId) && applyTheme is not null)
            {
                try { applyTheme(previousDef.ThemeId); } catch { }
            }

            lock (_gate)
            {
                _activeSpaceId = prevId;
                _previousSpaceId = prevPrevId;
                SaveLocked();
            }

            warnings.Add("Rolled back to previous space due to binding failure");
            SpacesChanged?.Invoke();

            return new DesktopSpaceSwitchResult(
                Success: false,
                Enabled: true,
                ActiveSpaceId: prevId,
                PreviousSpaceId: prevPrevId,
                ThemeApplied: false,
                WidgetLayoutApplied: false,
                WindowLayoutAppliedCount: 0,
                Warnings: warnings,
                WorkspaceApplied: false,
                WallpaperPresetApplied: false,
                RolledBack: true);
        }

        lock (_gate)
        {
            if (!prevId.Equals(target.Id, StringComparison.OrdinalIgnoreCase))
            {
                _lastSwitchSnapshot = new DesktopSpaceRollbackSnapshot(
                    PreviousSpaceId: prevId,
                    TargetSpaceId: target.Id,
                    PreviousThemeId: previousDef?.ThemeId,
                    PreviousWidgetLayoutId: previousDef?.WidgetLayoutId,
                    PreviousWorkspaceId: previousDef?.WorkspaceId,
                    PreviousWallpaperPresetId: previousDef?.WallpaperPresetId,
                    WindowLayoutWasRestored: windowMoved > 0,
                    CapturedUtc: DateTime.UtcNow);
            }
        }

        ActiveSpaceChanged?.Invoke(target);
        SpacesChanged?.Invoke();

        return new DesktopSpaceSwitchResult(
            Success: true,
            Enabled: true,
            ActiveSpaceId: target.Id,
            PreviousSpaceId: prevId,
            ThemeApplied: themeApplied,
            WidgetLayoutApplied: widgetApplied,
            WindowLayoutAppliedCount: windowMoved,
            Warnings: warnings,
            WorkspaceApplied: workspaceApplied,
            WallpaperPresetApplied: wallpaperApplied,
            RolledBack: false);
    }

    /// <summary>
    /// Explicitly rolls back the most recent Desktop Space switch, restoring the prior space's
    /// Theme, isolated Widget Layout, Workspace, Wallpaper preset, and undoing Window Layout if applied.
    /// </summary>
    public DesktopSpaceSwitchResult RollbackLastSwitch(
        Action<string>? applyTheme = null,
        Action<string>? applyWidgetLayout = null,
        Action<string>? applyWorkspace = null,
        Action<string>? applyWallpaperPreset = null,
        Func<LayoutApplyResult>? undoWindowLayout = null)
    {
        if (!_isEnabled)
        {
            return new DesktopSpaceSwitchResult(
                false, false, ActiveSpaceId, PreviousSpaceId, false, false, 0, ["Disabled"]);
        }

        DesktopSpaceRollbackSnapshot? snap;
        DesktopSpaceDefinition? priorSpace;
        string currentId;
        lock (_gate)
        {
            snap = _lastSwitchSnapshot;
            if (snap is null)
            {
                return new DesktopSpaceSwitchResult(
                    false, true, _activeSpaceId, _previousSpaceId, false, false, 0, ["No switch to roll back"]);
            }

            currentId = _activeSpaceId;
            priorSpace = _spaces.FirstOrDefault(s => s.Id.Equals(snap.PreviousSpaceId, StringComparison.OrdinalIgnoreCase))?.DeepClone();
            if (priorSpace is null)
            {
                _lastSwitchSnapshot = null;
                return new DesktopSpaceSwitchResult(
                    false, true, _activeSpaceId, _previousSpaceId, false, false, 0, ["Previous space no longer exists"]);
            }

            _activeSpaceId = priorSpace.Id;
            _previousSpaceId = currentId;
            _lastSwitchSnapshot = null;
            SaveLocked();
        }

        var warnings = new List<string>();
        bool themeApplied = false, widgetApplied = false, workspaceApplied = false, wallpaperApplied = false;
        int windowUndoCount = 0;

        if (!string.IsNullOrWhiteSpace(snap.PreviousThemeId) && applyTheme is not null)
        {
            try { applyTheme(snap.PreviousThemeId); themeApplied = true; }
            catch (Exception ex) { warnings.Add($"Rollback theme failed: {ex.Message}"); }
        }
        if (!string.IsNullOrWhiteSpace(snap.PreviousWidgetLayoutId) && applyWidgetLayout is not null)
        {
            try { applyWidgetLayout(snap.PreviousWidgetLayoutId); widgetApplied = true; }
            catch (Exception ex) { warnings.Add($"Rollback widget layout failed: {ex.Message}"); }
        }
        if (!string.IsNullOrWhiteSpace(snap.PreviousWorkspaceId) && applyWorkspace is not null)
        {
            try { applyWorkspace(snap.PreviousWorkspaceId); workspaceApplied = true; }
            catch (Exception ex) { warnings.Add($"Rollback workspace failed: {ex.Message}"); }
        }
        if (!string.IsNullOrWhiteSpace(snap.PreviousWallpaperPresetId) && applyWallpaperPreset is not null)
        {
            try { applyWallpaperPreset(snap.PreviousWallpaperPresetId); wallpaperApplied = true; }
            catch (Exception ex) { warnings.Add($"Rollback wallpaper preset failed: {ex.Message}"); }
        }
        if (snap.WindowLayoutWasRestored && undoWindowLayout is not null)
        {
            try { windowUndoCount = undoWindowLayout().AppliedCount; }
            catch (Exception ex) { warnings.Add($"Rollback window layout failed: {ex.Message}"); }
        }

        ActiveSpaceChanged?.Invoke(priorSpace);
        SpacesChanged?.Invoke();

        return new DesktopSpaceSwitchResult(
            Success: true,
            Enabled: true,
            ActiveSpaceId: priorSpace.Id,
            PreviousSpaceId: currentId,
            ThemeApplied: themeApplied,
            WidgetLayoutApplied: widgetApplied,
            WindowLayoutAppliedCount: windowUndoCount,
            Warnings: warnings,
            WorkspaceApplied: workspaceApplied,
            WallpaperPresetApplied: wallpaperApplied,
            RolledBack: true);
    }

    public DesktopSpaceSwitchResult SwitchToPreviousSpace(
        bool restoreWindowLayout = false,
        Action<string>? applyTheme = null,
        Action<string>? applyWidgetLayout = null,
        Func<string, LayoutApplyResult>? applyWindowLayout = null,
        Action<string>? ensureWidgetLayout = null,
        Action<string>? applyWorkspace = null,
        Action<string>? applyWallpaperPreset = null,
        Func<LayoutApplyResult>? undoWindowLayout = null)
    {
        string? prev = PreviousSpaceId;
        if (string.IsNullOrWhiteSpace(prev))
        {
            return new DesktopSpaceSwitchResult(
                false, _isEnabled, ActiveSpaceId, null, false, false, 0, ["No previous space"]);
        }
        return SwitchToSpace(
            prev, restoreWindowLayout, applyTheme, applyWidgetLayout, applyWindowLayout,
            ensureWidgetLayout, applyWorkspace, applyWallpaperPreset, undoWindowLayout);
    }

    private void LoadOrSeed()
    {
        lock (_gate)
        {
            var res = AtomicJsonStore.LoadWithRecovery<DesktopSpacesStoreDocument>(_storePath, JsonOpts);
            if (res.Value is { Spaces.Count: > 0 } doc)
            {
                _spaces.Clear();
                foreach (var s in doc.Spaces.Take(MaxSpaces))
                {
                    if (string.IsNullOrWhiteSpace(s.Id)) continue;
                    s.AccentHex = SanitizeHex(s.AccentHex);
                    s.WidgetLayoutId = string.IsNullOrWhiteSpace(s.WidgetLayoutId) ? "default" : s.WidgetLayoutId;
                    s.PinnedAppTargets = (s.PinnedAppTargets ?? []).Take(MaxPinnedAppsPerSpace).ToList();
                    _spaces.Add(s);
                }

                if (_spaces.Count > 0)
                {
                    _activeSpaceId = _spaces.Any(s => s.Id.Equals(doc.ActiveSpaceId, StringComparison.OrdinalIgnoreCase))
                        ? doc.ActiveSpaceId
                        : _spaces[0].Id;
                    return;
                }
            }

            _spaces.Clear();
            _spaces.Add(new DesktopSpaceDefinition
            {
                Id = "main",
                Name = "Ana Alan",
                Description = "Varsayılan widget, tema ve pencere alanı",
                IconKey = "IconWorkspace",
                AccentHex = "#B5F5A2",
                WidgetLayoutId = "default",
                ThemeId = "pistachio",
                Order = 0,
                IsDefault = true
            });
            _spaces.Add(new DesktopSpaceDefinition
            {
                Id = "work",
                Name = "Çalışma",
                Description = "Odaklı çalışma düzeni ve bağımsız widget katmanı",
                IconKey = "IconCode",
                AccentHex = "#7CC6FF",
                WidgetLayoutId = "space-work",
                ThemeId = "glacier",
                Order = 1,
                IsDefault = false
            });
            _activeSpaceId = "main";
        }
    }

    private void SaveLocked()
    {
        try
        {
            var doc = new DesktopSpacesStoreDocument
            {
                FormatVersion = 1,
                ActiveSpaceId = _activeSpaceId,
                Spaces = _spaces.OrderBy(s => s.Order).ToList()
            };
            AtomicJsonStore.SaveAtomic(_storePath, doc, JsonOpts);
        }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
        }
    }

    private static string SanitizeHex(string? hex) =>
        !string.IsNullOrWhiteSpace(hex) && HexRegex.IsMatch(hex.Trim()) ? hex.Trim() : "#B5F5A2";

    public void Start() => SetEnabled(true);
    public void Stop() => SetEnabled(false);
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = _isEnabled ? ServiceLifecycleState.Running : ServiceLifecycleState.Stopped;

    public ServiceHealthSnapshot GetHealthSnapshot() =>
        new(ServiceId, _state, ActiveSubscriberCount, FaultCount, LastError, null);

    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}
