using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Settings;

/// <summary>
/// Persists IK4RUS settings, favorites, recent launches, and custom commands in a canonical
/// cross-version local user data directory (%LOCALAPPDATA%\IK4RUS\Desktop\settings.json),
/// automatically and read-only migrating prior portable settings (V0.1 .. V0.3) without modifying
/// or deleting any previous version's files.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _sync = new();

    public string SettingsPath { get; }
    public string DataDirectory { get; }
    public string? MigratedFromPath { get; private set; }
    public bool RecoveredFromBackup { get; private set; }
    public string? QuarantinedCorruptPath { get; private set; }
    public AppSettings Current { get; private set; } = new();

    public event Action? SettingsChanged;

    public SettingsStore(string? customSettingsPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customSettingsPath))
        {
            SettingsPath = Path.GetFullPath(customSettingsPath);
            DataDirectory = Path.GetDirectoryName(SettingsPath) ?? AppContext.BaseDirectory;
        }
        else
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                DataDirectory = Path.Combine(localAppData, "IK4RUS", "Desktop");
            }
            else
            {
                DataDirectory = Path.Combine(AppContext.BaseDirectory, "data");
            }
            SettingsPath = Path.Combine(DataDirectory, "settings.json");
        }
    }

    public AppSettings Load()
    {
        lock (_sync)
        {
            try
            {
                string? sourceToLoad = File.Exists(SettingsPath) || File.Exists(SettingsPath + ".bak")
                    ? SettingsPath
                    : FindPriorVersionSettingsFile();

                if (!string.IsNullOrWhiteSpace(sourceToLoad))
                {
                    bool isMigration = !string.Equals(Path.GetFullPath(sourceToLoad), Path.GetFullPath(SettingsPath), StringComparison.OrdinalIgnoreCase);
                    var loadRes = AtomicJsonStore.LoadWithRecovery<AppSettings>(sourceToLoad, JsonOptions);
                    RecoveredFromBackup = loadRes.RecoveredFromBackup;
                    QuarantinedCorruptPath = loadRes.QuarantinedCorruptPath;
                    var loaded = loadRes.Value;
                    if (loaded is not null)
                    {
                        loaded.Language = LocalizationService.NormalizeLanguage(loaded.Language);
                        loaded.Favorites ??= [];
                        loaded.RecentLaunches ??= [];
                        loaded.CustomCommands ??= [];
                        loaded.ShelfEdgeByMonitor ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                        // Backward-compatible migration from V0.1 / V0.1.5 / V0.2 / V0.3 / V0.3.5 settings JSON
                        if (loaded.SchemaVersion < 3)
                        {
                            loaded.FullscreenBehavior = loaded.AutoHideOnFullscreen ? "HideCompletely" : "KeepVisible";
                            loaded.SchemaVersion = 3;
                        }
                        if (loaded.SchemaVersion < 4)
                        {
                            loaded.SelectedThemeId = loaded.AccentPreset?.Trim().ToLowerInvariant() switch
                            {
                                "iceblue" => "glacier",
                                "amber" => "solar",
                                "monochrome" => "monochrome",
                                "lavender" => "amethyst",
                                _ => "pistachio"
                            };
                            loaded.AlbumSyncScope = loaded.UseAlbumAccentColor ? "MusicPlayerOnly" : "Off";
                            loaded.EnableClipboardHistory = false; // Privacy-first default OFF
                            loaded.SchemaVersion = 4;
                        }
                        if (loaded.SchemaVersion < 5)
                        {
                            // V0.3.5 backdrop defaults while keeping existing user preferences intact
                            loaded.BackdropEffectMode = loaded.EnableDwmBackdrop ? "BlurDim" : "Dim";
                            loaded.BackdropBlurRadius = 18.0;
                            loaded.BackdropDimPercent = 35;
                            if (loaded.PanelOpacity >= 0.99) loaded.PanelOpacity = 0.90;
                            loaded.CommandSpaceOpenDurationMs = 220;
                            loaded.CommandSpaceCloseDurationMs = 170;
                            loaded.ShadowIntensityPercent = 62;
                            loaded.BackdropMonitorScope = "ActiveMonitor";
                            loaded.ShelfDisableAutoOpenInFullscreen = true;
                            loaded.SchemaVersion = 5;
                        }
                        if (loaded.SchemaVersion < 6)
                        {
                            // V1.0 upgrade: preserve all existing settings & mark existing user as onboarded so settings are never reset!
                            loaded.PerformanceProfile = "Balanced";
                            loaded.ActiveProfileId = "desktop";
                            loaded.ActiveLayoutId = "default";
                            loaded.EnableDesktopCanvas = true;
                            loaded.CanvasGridStepDip = 8;
                            loaded.CanvasEditModifiers = "Alt+Shift";
                            loaded.CanvasEditKey = "E";
                            loaded.FirstRunCompleted = true; // Never reset or force-block upgrading V0.3.5 users
                            loaded.SchemaVersion = 6;
                        }

                        NormalizeBounds(loaded);
                        Current = loaded;
                        LocalShortcutRuntime.SyncFromSettings(Current);
                        if (isMigration)
                        {
                            MigratedFromPath = sourceToLoad;
                            SaveInternal(Current);
                        }
                        return Current;
                    }
                }
            }
            catch
            {
                // Preserve defaults if config is corrupted
            }

            Current = CreateDefaultSettings();
            LocalShortcutRuntime.SyncFromSettings(Current);
            SaveInternal(Current);
            return Current;
        }
    }

    /// <summary>
    /// Read-only search for prior portable settings.json in AppBaseDir\data or sibling dist\IK4RUS-Desktop-V*\data
    /// so upgrading from V0.1..V0.3 preserves user favorites, recents, themes, and custom commands automatically.
    /// </summary>
    private string? FindPriorVersionSettingsFile()
    {
        var candidates = new List<string>();
        string localPortable = Path.Combine(AppContext.BaseDirectory, "data", "settings.json");
        if (File.Exists(localPortable)) candidates.Add(localPortable);

        try
        {
            string? parentDir = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))?.FullName;
            if (!string.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir))
            {
                foreach (string sibling in Directory.EnumerateDirectories(parentDir, "IK4RUS-Desktop-*"))
                {
                    string candidate = Path.Combine(sibling, "data", "settings.json");
                    if (File.Exists(candidate)) candidates.Add(candidate);
                }
            }
        }
        catch { }

        return candidates
            .OrderByDescending(p =>
            {
                try { return File.GetLastWriteTimeUtc(p); } catch { return DateTime.MinValue; }
            })
            .FirstOrDefault();
    }

    public void Save()
    {
        lock (_sync)
        {
            SaveInternal(Current);
        }
        SettingsChanged?.Invoke();
    }

    public void Update(Action<AppSettings> mutator)
    {
        lock (_sync)
        {
            mutator(Current);
            Current.Language = LocalizationService.NormalizeLanguage(Current.Language);
            NormalizeBounds(Current);
            LocalShortcutRuntime.SyncFromSettings(Current);
            SaveInternal(Current);
        }
        SettingsChanged?.Invoke();
    }

    private static void NormalizeBounds(AppSettings s)
    {
        s.MusicCompactWidthDip = Math.Clamp(s.MusicCompactWidthDip <= 0 ? 328.0 : s.MusicCompactWidthDip, 280.0, 360.0);
        s.MusicExpandedWidthDip = Math.Clamp(s.MusicExpandedWidthDip <= 0 ? 476.0 : s.MusicExpandedWidthDip, 440.0, 520.0);
        s.DynamicCoreTopOffsetDip = Math.Clamp(s.DynamicCoreTopOffsetDip, 4.0, 40.0);
        s.PanelOpacity = Math.Clamp(s.PanelOpacity <= 0 ? 0.90 : s.PanelOpacity, 0.65, 1.0);
        s.VolumeWheelStepPercent = Math.Clamp(s.VolumeWheelStepPercent <= 0 ? 2 : s.VolumeWheelStepPercent, 1, 10);
        s.NotificationDurationMs = Math.Clamp(s.NotificationDurationMs <= 0 ? 2600 : s.NotificationDurationMs, 2000, 4000);
        s.PauseIdleDelaySeconds = Math.Clamp(s.PauseIdleDelaySeconds <= 0 ? 15 : s.PauseIdleDelaySeconds, 5, 120);
        s.VisualizerCompactBands = Math.Clamp(s.VisualizerCompactBands <= 0 ? 8 : s.VisualizerCompactBands, 6, 10);
        s.VisualizerExpandedBands = Math.Clamp(s.VisualizerExpandedBands <= 0 ? 20 : s.VisualizerExpandedBands, 12, 24);
        s.VisualizerExpandedFps = s.VisualizerExpandedFps >= 60 ? 60 : 30;

        // V0.3.5 backdrop bounds
        s.BackdropBlurRadius = Math.Clamp(s.BackdropBlurRadius, 0.0, 40.0);
        s.BackdropDimPercent = Math.Clamp(s.BackdropDimPercent, 0, 80);
        s.CommandSpaceOpenDurationMs = Math.Clamp(s.CommandSpaceOpenDurationMs <= 0 ? 220 : s.CommandSpaceOpenDurationMs, 100, 500);
        s.CommandSpaceCloseDurationMs = Math.Clamp(s.CommandSpaceCloseDurationMs <= 0 ? 170 : s.CommandSpaceCloseDurationMs, 100, 400);
        s.ShadowIntensityPercent = Math.Clamp(s.ShadowIntensityPercent, 0, 100);
        if (string.IsNullOrWhiteSpace(s.BackdropEffectMode) ||
            s.BackdropEffectMode is not ("Off" or "Dim" or "Blur" or "BlurDim" or "Acrylic"))
        {
            s.BackdropEffectMode = "BlurDim";
        }
        if (string.IsNullOrWhiteSpace(s.BackdropMonitorScope) ||
            s.BackdropMonitorScope is not ("ActiveMonitor" or "AllMonitors"))
        {
            s.BackdropMonitorScope = "ActiveMonitor";
        }

        s.DisabledGlobalShortcutIds = s.DisabledGlobalShortcutIds is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(s.DisabledGlobalShortcutIds.Where(x => !string.IsNullOrWhiteSpace(x)), StringComparer.OrdinalIgnoreCase);
        s.ClearedGlobalShortcutIds = s.ClearedGlobalShortcutIds is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(s.ClearedGlobalShortcutIds.Where(x => !string.IsNullOrWhiteSpace(x)), StringComparer.OrdinalIgnoreCase);
        s.LocalShortcutOverrides = s.LocalShortcutOverrides is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(
                s.LocalShortcutOverrides.Where(kv => !string.IsNullOrWhiteSpace(kv.Key)),
                StringComparer.OrdinalIgnoreCase);
        s.DisabledLocalShortcutIds = s.DisabledLocalShortcutIds is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(s.DisabledLocalShortcutIds.Where(x => !string.IsNullOrWhiteSpace(x)), StringComparer.OrdinalIgnoreCase);
        s.ClearedLocalShortcutIds = s.ClearedLocalShortcutIds is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(s.ClearedLocalShortcutIds.Where(x => !string.IsNullOrWhiteSpace(x)), StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(s.AccentPreset)) s.AccentPreset = "Pistachio";
        if (string.IsNullOrWhiteSpace(s.CustomAccentHex)) s.CustomAccentHex = "#B5F5A2";
        if (string.IsNullOrWhiteSpace(s.AnimationSpeed)) s.AnimationSpeed = "Normal";
        if (string.IsNullOrWhiteSpace(s.VisualizerMode)) s.VisualizerMode = "Bars";
        if (string.IsNullOrWhiteSpace(s.FullscreenBehavior)) s.FullscreenBehavior = s.AutoHideOnFullscreen ? "HideCompletely" : "KeepVisible";
        if (!s.ClearedGlobalShortcutIds.Contains("global.control_center"))
        {
            if (string.IsNullOrWhiteSpace(s.ControlCenterModifiers)) s.ControlCenterModifiers = "Ctrl+Alt";
            if (string.IsNullOrWhiteSpace(s.ControlCenterKey)) s.ControlCenterKey = "Space";
        }
        if (string.IsNullOrWhiteSpace(s.SelectedThemeId)) s.SelectedThemeId = "pistachio";
        if (string.IsNullOrWhiteSpace(s.AlbumSyncScope)) s.AlbumSyncScope = s.UseAlbumAccentColor ? "MusicPlayerOnly" : "Off";
        if (string.IsNullOrWhiteSpace(s.DynamicCoreSizePreset)) s.DynamicCoreSizePreset = "Normal";
        if (string.IsNullOrWhiteSpace(s.DynamicCoreHorizontalAnchor)) s.DynamicCoreHorizontalAnchor = "TopCenter";
        s.DynamicCoreHoverDelayMs = Math.Clamp(s.DynamicCoreHoverDelayMs, 0, 600);
        if (string.IsNullOrWhiteSpace(s.ShelfEdge)) s.ShelfEdge = "Right";
        s.ShelfEdgeByMonitor ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!s.ClearedGlobalShortcutIds.Contains("global.shelf"))
        {
            if (string.IsNullOrWhiteSpace(s.ShelfModifiers)) s.ShelfModifiers = "Alt+Shift";
            if (string.IsNullOrWhiteSpace(s.ShelfKey)) s.ShelfKey = "S";
        }
        if (!s.ClearedGlobalShortcutIds.Contains("global.clipboard"))
        {
            if (string.IsNullOrWhiteSpace(s.ClipboardModifiers)) s.ClipboardModifiers = "Alt";
            if (string.IsNullOrWhiteSpace(s.ClipboardKey)) s.ClipboardKey = "V";
        }
        if (!s.ClearedGlobalShortcutIds.Contains("global.workspaces"))
        {
            if (string.IsNullOrWhiteSpace(s.WorkspacesModifiers)) s.WorkspacesModifiers = "Alt+Shift";
            if (string.IsNullOrWhiteSpace(s.WorkspacesKey)) s.WorkspacesKey = "W";
        }
        s.ClipboardMaxItems = Math.Clamp(s.ClipboardMaxItems <= 0 ? 80 : s.ClipboardMaxItems, 10, 500);
        s.ClipboardRetentionDays = Math.Clamp(s.ClipboardRetentionDays <= 0 ? 7 : s.ClipboardRetentionDays, 1, 90);
        s.ClipboardExcludedApps ??= ["KeePass", "KeePassXC", "1Password", "Bitwarden", "Dashlane", "LastPass", "Enpass"];

        // V1.0 schema v6 bounds
        if (string.IsNullOrWhiteSpace(s.PerformanceProfile) ||
            s.PerformanceProfile is not ("Eco" or "Balanced" or "Smooth" or "Custom"))
            s.PerformanceProfile = "Balanced";
        if (string.IsNullOrWhiteSpace(s.ActiveProfileId)) s.ActiveProfileId = "desktop";
        if (string.IsNullOrWhiteSpace(s.ActiveLayoutId)) s.ActiveLayoutId = "default";
        s.CanvasGridStepDip = s.CanvasGridStepDip is 4 or 8 or 16 or 24 ? s.CanvasGridStepDip : 8;
        if (!s.ClearedGlobalShortcutIds.Contains("global.canvas_edit"))
        {
            if (string.IsNullOrWhiteSpace(s.CanvasEditModifiers)) s.CanvasEditModifiers = "Alt+Shift";
            if (string.IsNullOrWhiteSpace(s.CanvasEditKey)) s.CanvasEditKey = "E";
        }

        // V3.0 schema v8 bounds
        if (string.IsNullOrWhiteSpace(s.ActiveDesktopSpaceId)) s.ActiveDesktopSpaceId = "main";
        s.QuickWheelWedgeCount = s.QuickWheelWedgeCount is 4 or 6 or 8 or 12 ? s.QuickWheelWedgeCount : 8;
        if (string.IsNullOrWhiteSpace(s.QuickWheelActivationTrigger)) s.QuickWheelActivationTrigger = "MiddleButtonHold";
    }

    public bool ToggleFavorite(FavoriteEntry entry)
    {
        bool added;
        lock (_sync)
        {
            int idx = Current.Favorites.FindIndex(f =>
                string.Equals(f.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                Current.Favorites.RemoveAt(idx);
                added = false;
            }
            else
            {
                Current.Favorites.Add(entry);
                added = true;
            }
            SaveInternal(Current);
        }
        SettingsChanged?.Invoke();
        return added;
    }

    public bool RemoveFavorite(string id)
    {
        bool removed;
        lock (_sync)
        {
            int idx = Current.Favorites.FindIndex(f =>
                string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                Current.Favorites.RemoveAt(idx);
                SaveInternal(Current);
                removed = true;
            }
            else
            {
                removed = false;
            }
        }
        if (removed) SettingsChanged?.Invoke();
        return removed;
    }

    public bool ReorderFavorite(string draggedId, string targetId)
    {
        bool changed = false;
        lock (_sync)
        {
            int fromIdx = Current.Favorites.FindIndex(f => string.Equals(f.Id, draggedId, StringComparison.OrdinalIgnoreCase));
            int toIdx = Current.Favorites.FindIndex(f => string.Equals(f.Id, targetId, StringComparison.OrdinalIgnoreCase));
            if (fromIdx >= 0 && toIdx >= 0 && fromIdx != toIdx)
            {
                var item = Current.Favorites[fromIdx];
                Current.Favorites.RemoveAt(fromIdx);
                Current.Favorites.Insert(toIdx, item);
                SaveInternal(Current);
                changed = true;
            }
        }
        if (changed) SettingsChanged?.Invoke();
        return changed;
    }

    public bool IsFavorite(string id)
    {
        lock (_sync)
        {
            return Current.Favorites.Any(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    public int GetLaunchFrequency(string id)
    {
        lock (_sync)
        {
            var match = Current.RecentLaunches.FirstOrDefault(r =>
                string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
            return match?.LaunchCount ?? 0;
        }
    }

    public (int LaunchCount, DateTime? LastLaunchedUtc) GetLaunchRecencyInfo(string id)
    {
        lock (_sync)
        {
            var match = Current.RecentLaunches.FirstOrDefault(r =>
                string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
            return match is not null ? (match.LaunchCount, match.LastLaunchedUtc) : (0, null);
        }
    }

    public void ClearRecentLaunches()
    {
        lock (_sync)
        {
            Current.RecentLaunches.Clear();
            SaveInternal(Current);
        }
        SettingsChanged?.Invoke();
    }

    public void RecordLaunch(RecentLaunchEntry entry, int maxRecent = 24)
    {
        lock (_sync)
        {
            var existing = Current.RecentLaunches.FirstOrDefault(r =>
                string.Equals(r.Id, entry.Id, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                existing.Title = entry.Title;
                existing.Subtitle = entry.Subtitle;
                existing.Target = entry.Target;
                existing.Arguments = entry.Arguments;
                existing.WorkingDirectory = entry.WorkingDirectory;
                if (!string.IsNullOrWhiteSpace(entry.CustomIconKey))
                    existing.CustomIconKey = entry.CustomIconKey;
                existing.LastLaunchedUtc = DateTime.UtcNow;
                existing.LaunchCount++;
            }
            else
            {
                entry.LastLaunchedUtc = DateTime.UtcNow;
                entry.LaunchCount = 1;
                Current.RecentLaunches.Insert(0, entry);
            }

            Current.RecentLaunches = Current.RecentLaunches
                .OrderByDescending(r => r.LastLaunchedUtc)
                .Take(maxRecent)
                .ToList();

            SaveInternal(Current);
        }
        SettingsChanged?.Invoke();
    }

    private void SaveInternal(AppSettings settings)
    {
        AtomicJsonStore.SaveAtomic(SettingsPath, settings, JsonOptions);
    }

    private static AppSettings CreateDefaultSettings() => new();
}
