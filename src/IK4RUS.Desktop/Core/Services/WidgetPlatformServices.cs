using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using IK4RUS.Desktop.Core.Monitors;

namespace IK4RUS.Desktop.Core.Services;

public enum WidgetUpdatePolicy
{
    EventDriven,
    PerMinute,
    Per3Seconds,
    PerSecond,
    HighFrequencyVisual
}

public sealed record WidgetDescriptor(
    string TypeId,
    string DisplayNameTr,
    string DisplayNameEn,
    string Category,
    double DefaultWidthDip,
    double DefaultHeightDip,
    double MinWidthDip,
    double MinHeightDip,
    bool AllowsMultipleInstances,
    WidgetUpdatePolicy UpdatePolicy,
    string IconKey);

/// <summary>
/// Full V1.0 per-widget customization & layout instance configuration (Section 6.2).
/// Supports multi-instance widgets, borderless transparent mode, per-widget theme overrides,
/// monitor targeting, grouping, locking, click-through, and profile visibility filtering.
/// </summary>
public sealed class WidgetInstanceConfig
{
    public string InstanceId { get; set; } = "w-" + Guid.NewGuid().ToString("N")[..10];
    public string WidgetTypeId { get; set; } = string.Empty;
    public string MonitorDevice { get; set; } = string.Empty; // Empty = Primary
    public string MonitorSlot { get; set; } = "Center";       // Left | Center | Right
    public double X { get; set; } = 48.0;
    public double Y { get; set; } = 96.0;
    public double Width { get; set; } = 280.0;
    public double Height { get; set; } = 160.0;
    public double Scale { get; set; } = 1.0;
    public double Opacity { get; set; } = 0.94;
    public bool BorderlessTransparent { get; set; }
    public string? ThemeOverrideId { get; set; }
    public string FontFamily { get; set; } = "Inter";
    public double FontSizeScale { get; set; } = 1.0;
    public string? AccentHexOverride { get; set; }
    public double BorderThickness { get; set; } = 1.0;
    public double CornerRadius { get; set; } = 16.0;
    public int ShadowIntensityPercent { get; set; } = 50;
    public int GlowIntensityPercent { get; set; } = 25;
    public string ContentAlignment { get; set; } = "Left"; // Left | Center | Right
    public int RefreshIntervalMs { get; set; } = 1000;
    public bool IsInteractive { get; set; } = true;
    public bool ClickThrough { get; set; }
    public bool IsLocked { get; set; }
    public bool IsVisible { get; set; } = true;
    public bool ShowTitle { get; set; } = true;
    public string? CustomTitle { get; set; }
    public bool CompactMode { get; set; }
    public int ZIndex { get; set; }
    public string? GroupId { get; set; }
    public List<string> ActiveProfiles { get; set; } = []; // Empty = all non-Gaming/Cinema profiles
    public Dictionary<string, string> CustomSettings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public WidgetInstanceConfig DeepClone(bool newInstanceId = false)
    {
        return new WidgetInstanceConfig
        {
            InstanceId = newInstanceId ? "w-" + Guid.NewGuid().ToString("N")[..10] : InstanceId,
            WidgetTypeId = WidgetTypeId,
            MonitorDevice = MonitorDevice,
            MonitorSlot = MonitorSlot,
            X = X,
            Y = Y,
            Width = Width,
            Height = Height,
            Scale = Scale,
            Opacity = Opacity,
            BorderlessTransparent = BorderlessTransparent,
            ThemeOverrideId = ThemeOverrideId,
            FontFamily = FontFamily,
            FontSizeScale = FontSizeScale,
            AccentHexOverride = AccentHexOverride,
            BorderThickness = BorderThickness,
            CornerRadius = CornerRadius,
            ShadowIntensityPercent = ShadowIntensityPercent,
            GlowIntensityPercent = GlowIntensityPercent,
            ContentAlignment = ContentAlignment,
            RefreshIntervalMs = RefreshIntervalMs,
            IsInteractive = IsInteractive,
            ClickThrough = ClickThrough,
            IsLocked = IsLocked,
            IsVisible = IsVisible,
            ShowTitle = ShowTitle,
            CustomTitle = CustomTitle,
            CompactMode = CompactMode,
            ZIndex = ZIndex,
            GroupId = GroupId,
            ActiveProfiles = [.. ActiveProfiles],
            CustomSettings = new Dictionary<string, string>(CustomSettings, StringComparer.OrdinalIgnoreCase)
        };
    }
}

public sealed class DesktopLayoutDocument
{
    public int FormatVersion { get; set; } = 1;
    public string LayoutId { get; set; } = "default";
    public string Name { get; set; } = "Varsayılan Düzen";
    public int GridStepDip { get; set; } = 8; // 4 | 8 | 16 | 24
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public List<WidgetInstanceConfig> Widgets { get; set; } = [];

    public DesktopLayoutDocument DeepClone() => new()
    {
        FormatVersion = FormatVersion,
        LayoutId = LayoutId,
        Name = Name,
        GridStepDip = GridStepDip,
        UpdatedUtc = UpdatedUtc,
        Widgets = Widgets.Select(w => w.DeepClone(newInstanceId: false)).ToList()
    };
}

/// <summary>
/// Central catalog of all registered V1.0 widget types (Section 4 & 7).
/// </summary>
public sealed class WidgetRegistry : IIk4rusService
{
    private readonly ConcurrentDictionary<string, WidgetDescriptor> _descriptors = new(StringComparer.OrdinalIgnoreCase);
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;

    public string ServiceId => "WidgetRegistry";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => _descriptors.Count;
    public long FaultCount => 0;
    public string? LastError => null;

    public WidgetRegistry()
    {
        RegisterBuiltInDescriptors();
    }

    public void Register(WidgetDescriptor descriptor)
    {
        if (string.IsNullOrWhiteSpace(descriptor.TypeId))
            throw new ArgumentException("Widget TypeId cannot be empty.", nameof(descriptor));
        _descriptors[descriptor.TypeId] = descriptor;
    }

    public bool TryGet(string typeId, out WidgetDescriptor? descriptor) =>
        _descriptors.TryGetValue(typeId, out descriptor);

    public IReadOnlyList<WidgetDescriptor> GetAll() =>
        _descriptors.Values.OrderBy(d => d.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.DisplayNameEn, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private void RegisterBuiltInDescriptors()
    {
        WidgetDescriptor[] builtIns =
        [
            new("clock", "Saat", "Clock", "Time", 300, 130, 160, 80, true, WidgetUpdatePolicy.PerSecond, "IconClock"),
            new("calendar", "Takvim", "Calendar", "Productivity", 320, 310, 220, 200, true, WidgetUpdatePolicy.EventDriven, "IconCalendar"),
            new("weather", "Hava Durumu", "Weather", "Information", 300, 170, 180, 110, true, WidgetUpdatePolicy.EventDriven, "IconWeather"),
            new("pomodoro", "Pomodoro", "Pomodoro", "Productivity", 260, 160, 180, 120, true, WidgetUpdatePolicy.PerSecond, "IconTimer"),
            new("countdown", "Geri Sayım", "Countdown", "Time", 280, 120, 180, 80, true, WidgetUpdatePolicy.PerMinute, "IconClock"),
            new("timer", "Zamanlayıcı", "Timer", "Time", 260, 150, 180, 100, true, WidgetUpdatePolicy.PerSecond, "IconTimer"),
            new("media", "Medya", "Media", "Media", 340, 130, 200, 90, true, WidgetUpdatePolicy.EventDriven, "IconMusic"),
            new("lyrics", "Şarkı Sözleri", "Lyrics", "Media", 340, 170, 220, 110, true, WidgetUpdatePolicy.EventDriven, "IconMusic"),
            new("visualizer", "Görselleştirici", "Visualizer", "Media", 380, 120, 120, 60, true, WidgetUpdatePolicy.HighFrequencyVisual, "IconWave"),
            new("system-monitor", "Sistem Monitörü", "System Monitor", "System", 300, 210, 200, 120, true, WidgetUpdatePolicy.PerSecond, "IconActivity"),
            new("network", "Ağ Trafiği", "Network", "System", 280, 150, 180, 100, true, WidgetUpdatePolicy.PerSecond, "IconNetwork"),
            new("storage", "Depolama", "Storage", "System", 280, 160, 180, 100, true, WidgetUpdatePolicy.Per3Seconds, "IconStorage"),
            new("tasks", "Görevler", "Tasks", "Productivity", 300, 260, 200, 140, true, WidgetUpdatePolicy.EventDriven, "IconCheck"),
            new("sticky-notes", "Yapışkan Notlar", "Sticky Notes", "Productivity", 260, 220, 160, 120, true, WidgetUpdatePolicy.EventDriven, "IconNote"),
            new("app-dock", "Uygulama Dock", "App Dock", "Navigation", 420, 76, 160, 60, true, WidgetUpdatePolicy.EventDriven, "IconApps"),
            new("quick-folders", "Hızlı Klasörler", "Quick Folders", "Navigation", 280, 170, 180, 100, true, WidgetUpdatePolicy.EventDriven, "IconFolder"),
            new("audio-mixer", "Ses Mikseri", "Audio Mixer", "Media", 320, 220, 220, 130, true, WidgetUpdatePolicy.EventDriven, "IconVolume"),
            new("photo-frame", "Fotoğraf Çerçevesi", "Photo Frame", "Personal", 300, 220, 140, 120, true, WidgetUpdatePolicy.PerMinute, "IconImage"),
            new("battery", "Pil Durumu", "Battery", "System", 240, 110, 160, 80, true, WidgetUpdatePolicy.PerMinute, "IconBattery")
        ];
        foreach (var d in builtIns) _descriptors[d.TypeId] = d;
    }

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() => _state = ServiceLifecycleState.Stopped;
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, _descriptors.Count, 0, null, null);
    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}

/// <summary>
/// Manages desktop widget layouts, Undo/Redo stacks, grid snapping, atomic persistence,
/// and strict data-only `.iklayout` JSON import/export validation (Section 4, 6 & 13).
/// </summary>
public sealed class WidgetLayoutService : IIk4rusService
{
    public const int MaxUndoHistory = 40;
    public const int MaxWidgetsPerLayout = 64;
    public const int MaxImportFileBytes = 2 * 1024 * 1024;

    private readonly object _gate = new();
    private readonly string _layoutsDir;
    private readonly Dictionary<string, DesktopLayoutDocument> _layouts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<DesktopLayoutDocument> _undoStack = new();
    private readonly Stack<DesktopLayoutDocument> _redoStack = new();
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;

    public string ServiceId => "WidgetLayoutService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => _layouts.Count;
    public long FaultCount { get; private set; }
    public string? LastError { get; private set; }

    public DesktopLayoutDocument ActiveLayout { get; private set; }
    public bool CanUndo { get { lock (_gate) return _undoStack.Count > 0; } }
    public bool CanRedo { get { lock (_gate) return _redoStack.Count > 0; } }

    public event Action<DesktopLayoutDocument>? LayoutChanged;

    public WidgetLayoutService(string dataDirectory)
    {
        _layoutsDir = Path.Combine(dataDirectory, "layouts");
        ActiveLayout = new DesktopLayoutDocument { LayoutId = "default", Name = "Varsayılan Düzen" };
        _layouts[ActiveLayout.LayoutId] = ActiveLayout;
        LoadAll();
    }

    public void LoadAll()
    {
        lock (_gate)
        {
            if (!Directory.Exists(_layoutsDir)) return;
            foreach (string file in Directory.EnumerateFiles(_layoutsDir, "*.iklayout"))
            {
                var res = AtomicJsonStore.LoadWithRecovery<DesktopLayoutDocument>(file, maxBytes: MaxImportFileBytes);
                if (res.Value is not null && !string.IsNullOrWhiteSpace(res.Value.LayoutId))
                {
                    SanitizeLayout(res.Value);
                    _layouts[res.Value.LayoutId] = res.Value;
                }
            }
            if (_layouts.TryGetValue("default", out var def))
                ActiveLayout = def;
            else if (_layouts.Count > 0)
                ActiveLayout = _layouts.Values.First();
        }
    }

    public IReadOnlyList<DesktopLayoutDocument> GetAllLayouts()
    {
        lock (_gate) return _layouts.Values.Select(l => l.DeepClone()).ToList();
    }

    public void SaveLayout(DesktopLayoutDocument layout)
    {
        if (layout is null || string.IsNullOrWhiteSpace(layout.LayoutId)) return;
        var clone = layout.DeepClone();
        clone.UpdatedUtc = DateTime.UtcNow;
        SanitizeLayout(clone);
        lock (_gate)
        {
            _layouts[clone.LayoutId] = clone;
            SaveLayoutLocked(clone);
        }
    }

    public bool EnsureLayoutExists(string layoutId, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(layoutId)) return false;
        string cleanId = layoutId.Trim();
        lock (_gate)
        {
            if (_layouts.ContainsKey(cleanId)) return false;
            var created = new DesktopLayoutDocument
            {
                LayoutId = cleanId,
                Name = string.IsNullOrWhiteSpace(name) ? cleanId : name.Trim(),
                GridStepDip = ActiveLayout.GridStepDip,
                UpdatedUtc = DateTime.UtcNow,
                Widgets = []
            };
            SanitizeLayout(created);
            _layouts[cleanId] = created;
            SaveLayoutLocked(created);
            return true;
        }
    }

    public bool SwitchLayout(string layoutId)
    {
        DesktopLayoutDocument? target;
        lock (_gate)
        {
            if (!_layouts.TryGetValue(layoutId, out target)) return false;
            _undoStack.Clear();
            _redoStack.Clear();
            ActiveLayout = target;
        }
        LayoutChanged?.Invoke(target.DeepClone());
        return true;
    }

    public DesktopLayoutDocument CreateLayoutSnapshot(string? name = null)
    {
        DesktopLayoutDocument created;
        lock (_gate)
        {
            string trimmed = string.IsNullOrWhiteSpace(name)
                ? $"Snapshot {DateTime.Now:HH:mm:ss}"
                : name.Trim();
            string slug = string.Concat(trimmed.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == '-'));
            if (string.IsNullOrEmpty(slug)) slug = "snap";
            if (slug.Length > 18) slug = slug[..18];
            string id = $"snap-{slug}-{Guid.NewGuid():N}"[..Math.Min(30, $"snap-{slug}-{Guid.NewGuid():N}".Length)];

            created = ActiveLayout.DeepClone();
            created.LayoutId = id;
            created.Name = trimmed;
            created.UpdatedUtc = DateTime.UtcNow;
            SanitizeLayout(created);
            _layouts[created.LayoutId] = created;
            SaveLayoutLocked(created);
        }
        return created.DeepClone();
    }

    public void RecordUndoCheckpoint()
    {
        lock (_gate)
        {
            PushUndoLocked(ActiveLayout.DeepClone());
            _redoStack.Clear();
        }
    }

    public void MutateActiveLayout(Action<DesktopLayoutDocument> mutator, bool recordUndo = true)
    {
        DesktopLayoutDocument snapshot;
        lock (_gate)
        {
            if (recordUndo)
            {
                PushUndoLocked(ActiveLayout.DeepClone());
                _redoStack.Clear();
            }
            mutator(ActiveLayout);
            ActiveLayout.UpdatedUtc = DateTime.UtcNow;
            SanitizeLayout(ActiveLayout);
            SaveLayoutLocked(ActiveLayout);
            snapshot = ActiveLayout.DeepClone();
        }
        LayoutChanged?.Invoke(snapshot);
    }

    public bool Undo()
    {
        DesktopLayoutDocument? restored;
        lock (_gate)
        {
            if (_undoStack.Count == 0) return false;
            _redoStack.Push(ActiveLayout.DeepClone());
            restored = _undoStack.Pop();
            ActiveLayout = restored;
            _layouts[ActiveLayout.LayoutId] = ActiveLayout;
            SaveLayoutLocked(ActiveLayout);
        }
        LayoutChanged?.Invoke(restored.DeepClone());
        return true;
    }

    public bool Redo()
    {
        DesktopLayoutDocument? restored;
        lock (_gate)
        {
            if (_redoStack.Count == 0) return false;
            PushUndoLocked(ActiveLayout.DeepClone());
            restored = _redoStack.Pop();
            ActiveLayout = restored;
            _layouts[ActiveLayout.LayoutId] = ActiveLayout;
            SaveLayoutLocked(ActiveLayout);
        }
        LayoutChanged?.Invoke(restored.DeepClone());
        return true;
    }

    public static double SnapToGrid(double value, int gridStepDip)
    {
        int step = gridStepDip is 4 or 8 or 16 or 24 ? gridStepDip : 8;
        return Math.Round(value / step) * step;
    }

    public bool ExportLayoutPackage(string layoutId, string destinationPath)
    {
        DesktopLayoutDocument? doc;
        lock (_gate)
        {
            if (!_layouts.TryGetValue(layoutId, out doc)) return false;
            doc = doc.DeepClone();
        }
        return AtomicJsonStore.SaveAtomic(destinationPath, doc);
    }

    public (bool Success, DesktopLayoutDocument? Layout, string? Error) ImportLayoutPackage(string sourcePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                return (false, null, "Layout file not found.");

            var fi = new FileInfo(sourcePath);
            if (fi.Length == 0 || fi.Length > MaxImportFileBytes)
                return (false, null, $"Layout file size out of safe bounds ({fi.Length} bytes).");

            string raw = File.ReadAllText(sourcePath);
            // Security check: reject embedded script/XAML/executable markers in data-only layout packages
            if (raw.Contains("<script", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("x:Class", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("ObjectDataProvider", StringComparison.OrdinalIgnoreCase))
            {
                return (false, null, "Unsafe markup/script detected in layout package.");
            }

            var doc = JsonSerializer.Deserialize<DesktopLayoutDocument>(raw, AtomicJsonStore.DefaultOptions);
            if (doc is null || string.IsNullOrWhiteSpace(doc.LayoutId))
                return (false, null, "Invalid layout JSON structure.");

            SanitizeLayout(doc);
            lock (_gate)
            {
                _layouts[doc.LayoutId] = doc;
                SaveLayoutLocked(doc);
            }
            return (true, doc.DeepClone(), null);
        }
        catch (Exception ex)
        {
            FaultCount++;
            LastError = ex.Message;
            return (false, null, ex.Message);
        }
    }

    private void PushUndoLocked(DesktopLayoutDocument doc)
    {
        _undoStack.Push(doc);
        if (_undoStack.Count > MaxUndoHistory)
        {
            var trimmed = _undoStack.Take(MaxUndoHistory).Reverse().ToList();
            _undoStack.Clear();
            foreach (var item in trimmed) _undoStack.Push(item);
        }
    }

    private void SaveLayoutLocked(DesktopLayoutDocument doc)
    {
        string safeId = string.Concat(doc.LayoutId.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_'));
        if (string.IsNullOrEmpty(safeId)) safeId = "default";
        string path = Path.Combine(_layoutsDir, safeId + ".iklayout");
        AtomicJsonStore.SaveAtomic(path, doc);
    }

    private static void SanitizeLayout(DesktopLayoutDocument doc)
    {
        doc.FormatVersion = Math.Max(1, doc.FormatVersion);
        doc.GridStepDip = doc.GridStepDip is 4 or 8 or 16 or 24 ? doc.GridStepDip : 8;
        doc.Widgets ??= [];
        if (doc.Widgets.Count > MaxWidgetsPerLayout)
            doc.Widgets = doc.Widgets.Take(MaxWidgetsPerLayout).ToList();

        foreach (var w in doc.Widgets)
        {
            w.Width = Math.Clamp(w.Width <= 0 ? 240 : w.Width, 60, 3840);
            w.Height = Math.Clamp(w.Height <= 0 ? 120 : w.Height, 40, 2160);
            w.Scale = Math.Clamp(w.Scale <= 0 ? 1.0 : w.Scale, 0.5, 2.5);
            w.Opacity = Math.Clamp(w.Opacity, 0.1, 1.0);
            w.FontSizeScale = Math.Clamp(w.FontSizeScale <= 0 ? 1.0 : w.FontSizeScale, 0.7, 2.0);
            w.CornerRadius = Math.Clamp(w.CornerRadius, 0, 32);
            w.RefreshIntervalMs = Math.Clamp(w.RefreshIntervalMs <= 0 ? 1000 : w.RefreshIntervalMs, 250, 3600000);
            w.ActiveProfiles ??= [];
            w.CustomSettings ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() => _state = ServiceLifecycleState.Stopped;
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, _layouts.Count, FaultCount, LastError, null);
    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}

/// <summary>
/// Unified single-timer widget render & tick scheduler (Section 4 & 18).
/// Eliminates independent high-frequency timer swarms across widgets, stops hidden/Gaming
/// widget callbacks automatically, and isolates every widget tick via FaultIsolator.
/// </summary>
public sealed class WidgetRenderScheduler : IIk4rusService
{
    private sealed class ScheduledJob
    {
        public required string JobId { get; init; }
        public required Action Callback { get; init; }
        public int IntervalMs { get; set; }
        public bool IsVisible { get; set; } = true;
        public long NextDueTickMs { get; set; }
        public long FaultCount;
    }

    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, ScheduledJob> _jobs = new(StringComparer.Ordinal);
    private readonly PerformanceService? _performanceService;
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private ServiceLifecycleState _state = ServiceLifecycleState.Uninitialized;
    private long _faultCount;
    private string? _lastError;
    private DateTime? _lastActivityUtc;
    private bool _paused;

    public string ServiceId => "WidgetRenderScheduler";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => _jobs.Count;
    public long FaultCount => Interlocked.Read(ref _faultCount);
    public string? LastError => _lastError;
    public int VisibleJobCount => _jobs.Values.Count(j => j.IsVisible);

    public WidgetRenderScheduler(PerformanceService? performanceService = null)
    {
        _performanceService = performanceService;
        if (_performanceService is not null)
            _performanceService.PolicyChanged += OnPolicyChanged;
    }

    public IDisposable Schedule(string widgetInstanceId, int intervalMs, Action onTick, bool initiallyVisible = true)
    {
        if (_state == ServiceLifecycleState.Disposed)
            throw new ObjectDisposedException(nameof(WidgetRenderScheduler));

        string key = $"{widgetInstanceId}:{Guid.NewGuid():N}";
        int clampedMs = Math.Clamp(intervalMs, 50, 3600000);
        var job = new ScheduledJob
        {
            JobId = widgetInstanceId,
            Callback = onTick,
            IntervalMs = clampedMs,
            IsVisible = initiallyVisible,
            NextDueTickMs = Environment.TickCount64 + clampedMs
        };
        _jobs[key] = job;
        EvaluateLifecycle();
        SignalWake();

        return new SubscriptionToken(() =>
        {
            _jobs.TryRemove(key, out _);
            EvaluateLifecycle();
            SignalWake();
        });
    }

    public void SetWidgetVisibility(string widgetInstanceId, bool isVisible)
    {
        bool changedToVisible = false;
        foreach (var job in _jobs.Values)
        {
            if (string.Equals(job.JobId, widgetInstanceId, StringComparison.Ordinal))
            {
                if (!job.IsVisible && isVisible)
                {
                    job.NextDueTickMs = Environment.TickCount64;
                    changedToVisible = true;
                }
                job.IsVisible = isVisible;
            }
        }
        if (changedToVisible) SignalWake();
    }

    /// <summary>
    /// Computes the adaptive sleep delay (in ms) until the soonest visible scheduled job is due.
    /// Returns -1 when paused or when zero visible jobs exist (enabling 0 wakeups/sec idle sleep).
    /// </summary>
    public int ComputeNextWakeDelayMs(long nowTickMs)
    {
        if (_paused || (_performanceService?.CurrentPolicy.ShouldPauseWidgets ?? false))
            return -1;

        long soonestDelta = long.MaxValue;
        foreach (var job in _jobs.Values)
        {
            if (!job.IsVisible) continue;
            long delta = job.NextDueTickMs - nowTickMs;
            if (delta < soonestDelta) soonestDelta = delta;
        }

        if (soonestDelta == long.MaxValue) return -1;
        return (int)Math.Clamp(soonestDelta, 50, 30_000);
    }

    private void SignalWake()
    {
        try
        {
            if (_wakeSignal.CurrentCount == 0)
                _wakeSignal.Release();
        }
        catch { }
    }

    /// <summary>
    /// Deterministic single-step execution helper for unit testing and manual ticks.
    /// </summary>
    public int RunDueJobsOnce(long nowTickMs)
    {
        if (_paused || (_performanceService?.CurrentPolicy.ShouldPauseWidgets ?? false))
            return 0;

        int executed = 0;
        double scale = _performanceService?.CurrentPolicy.WidgetIntervalScale ?? 1.0;

        foreach (var job in _jobs.Values)
        {
            if (!job.IsVisible || nowTickMs < job.NextDueTickMs)
                continue;

            int effectiveInterval = Math.Max(50, (int)Math.Round(job.IntervalMs * scale));
            job.NextDueTickMs = nowTickMs + effectiveInterval;
            executed++;
            _lastActivityUtc = DateTime.UtcNow;

            FaultIsolator.RunSafe(job.JobId, job.Callback, (id, ex) =>
            {
                Interlocked.Increment(ref job.FaultCount);
                Interlocked.Increment(ref _faultCount);
                _lastError = $"{id}: {ex.Message}";
            });
        }
        return executed;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_state is ServiceLifecycleState.Disposed or ServiceLifecycleState.Running) return;
            if (_paused || (_performanceService?.CurrentPolicy.ShouldPauseWidgets ?? false))
            {
                _state = ServiceLifecycleState.Paused;
                return;
            }
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _state = ServiceLifecycleState.Running;
            _loopTask = Task.Run(() => LoopAsync(ct), ct);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            cts = _cts;
            _cts = null;
            _loopTask = null;
            _state = ServiceLifecycleState.Stopped;
        }
        try { cts?.Cancel(); } catch { }
        try { cts?.Dispose(); } catch { }
    }

    public void Pause()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            _paused = true;
            cts = _cts;
            _cts = null;
            _loopTask = null;
            _state = ServiceLifecycleState.Paused;
        }
        try { cts?.Cancel(); } catch { }
        try { cts?.Dispose(); } catch { }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (_state == ServiceLifecycleState.Disposed) return;
            _paused = false;
        }
        EvaluateLifecycle();
        SignalWake();
    }

    public ServiceHealthSnapshot GetHealthSnapshot() => new(
        ServiceId, _state, _jobs.Count, FaultCount, _lastError, _lastActivityUtc);

    private void OnPolicyChanged(PerformancePolicySnapshot policy)
    {
        if (policy.ShouldPauseWidgets) Pause();
        else Resume();
    }

    private void EvaluateLifecycle()
    {
        bool shouldPause = _paused || (_performanceService?.CurrentPolicy.ShouldPauseWidgets ?? false);
        if (_jobs.IsEmpty) Stop();
        else if (shouldPause) Pause();
        else Start();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            long now = Environment.TickCount64;
            RunDueJobsOnce(now);

            int waitMs = ComputeNextWakeDelayMs(Environment.TickCount64);
            try
            {
                if (waitMs < 0)
                {
                    // Zero visible jobs (or paused): block indefinitely with 0 CPU wakeups until signaled
                    await _wakeSignal.WaitAsync(ct).ConfigureAwait(false);
                }
                else
                {
                    await _wakeSignal.WaitAsync(waitMs, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public void Dispose()
    {
        if (_state == ServiceLifecycleState.Disposed) return;
        if (_performanceService is not null)
            _performanceService.PolicyChanged -= OnPolicyChanged;
        Stop();
        lock (_gate)
        {
            _state = ServiceLifecycleState.Disposed;
            _jobs.Clear();
        }
        try { _wakeSignal.Dispose(); } catch { }
    }
}

public sealed record MountedWidgetState(
    string InstanceId,
    string WidgetTypeId,
    bool IsVisible,
    bool IsFaulted,
    string? FaultMessage,
    DateTime MountedUtc);

/// <summary>
/// Manages mounted widget lifecycles, Edit Mode state, and per-widget fault containment (Section 4 & 6).
/// </summary>
public sealed class WidgetHostService : IIk4rusService
{
    private readonly ConcurrentDictionary<string, MountedWidgetState> _mounted = new(StringComparer.Ordinal);
    private readonly WidgetRegistry _registry;
    private readonly WidgetLayoutService _layoutService;
    private readonly WidgetRenderScheduler _scheduler;
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;
    private long _faultCount;
    private string? _lastError;

    public string ServiceId => "WidgetHostService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => _mounted.Count;
    public long FaultCount => Interlocked.Read(ref _faultCount);
    public string? LastError => _lastError;
    public bool IsEditMode { get; private set; }

    public event Action<bool>? EditModeChanged;
    public event Action<MountedWidgetState>? WidgetFaulted;

    public WidgetHostService(
        WidgetRegistry registry,
        WidgetLayoutService layoutService,
        WidgetRenderScheduler scheduler)
    {
        _registry = registry;
        _layoutService = layoutService;
        _scheduler = scheduler;
    }

    public void SetEditMode(bool enabled)
    {
        if (IsEditMode == enabled) return;
        IsEditMode = enabled;
        EditModeChanged?.Invoke(enabled);
    }

    public bool MountWidget(WidgetInstanceConfig config, Action? initializer = null)
    {
        if (!_registry.TryGet(config.WidgetTypeId, out _))
        {
            RecordWidgetFault(config.InstanceId, config.WidgetTypeId, $"Unknown widget type '{config.WidgetTypeId}'");
            return false;
        }

        bool ok = initializer is null || FaultIsolator.RunSafe(config.InstanceId, initializer, (id, ex) =>
            RecordWidgetFault(id, config.WidgetTypeId, ex.Message));

        if (ok)
        {
            _mounted[config.InstanceId] = new MountedWidgetState(
                config.InstanceId, config.WidgetTypeId, config.IsVisible, false, null, DateTime.UtcNow);
            _scheduler.SetWidgetVisibility(config.InstanceId, config.IsVisible);
        }
        return ok;
    }

    public bool UnmountWidget(string instanceId)
    {
        _scheduler.SetWidgetVisibility(instanceId, false);
        return _mounted.TryRemove(instanceId, out _);
    }

    public void RecordWidgetFault(string instanceId, string widgetTypeId, string message)
    {
        Interlocked.Increment(ref _faultCount);
        _lastError = $"{instanceId} ({widgetTypeId}): {message}";
        var faulted = new MountedWidgetState(instanceId, widgetTypeId, false, true, message, DateTime.UtcNow);
        _mounted[instanceId] = faulted;
        _scheduler.SetWidgetVisibility(instanceId, false);
        WidgetFaulted?.Invoke(faulted);
    }

    public IReadOnlyList<MountedWidgetState> GetMountedWidgets() => _mounted.Values.ToList();

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() { _mounted.Clear(); _state = ServiceLifecycleState.Stopped; }
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, _mounted.Count, FaultCount, LastError, null);
    public void Dispose() { _mounted.Clear(); _state = ServiceLifecycleState.Disposed; }
}

/// <summary>
/// Safe Windows desktop shell integration service (Section 4 & 6).
/// Provides real monitor topology, safe desktop-layer hosting coordination, and Explorer-restart
/// recovery events without process injection or replacing Windows Explorer.
/// </summary>
public sealed class DesktopIntegrationService : IIk4rusService
{
    private readonly MonitorService _monitorService;
    private ServiceLifecycleState _state = ServiceLifecycleState.Running;

    public string ServiceId => "DesktopIntegrationService";
    public ServiceLifecycleState State => _state;
    public int ActiveSubscriberCount => (TopologyChanged?.GetInvocationList().Length ?? 0) + (ExplorerRestarted?.GetInvocationList().Length ?? 0);
    public long FaultCount => 0;
    public string? LastError => null;

    public event Action<IReadOnlyList<MonitorInfoModel>>? TopologyChanged;
    public event Action? ExplorerRestarted;
    public event Action<bool>? SessionLockChanged;

    public DesktopIntegrationService(MonitorService monitorService)
    {
        _monitorService = monitorService;
    }

    public IReadOnlyList<MonitorInfoModel> GetCurrentMonitors() => _monitorService.GetMonitors();

    public IReadOnlyList<MonitorInfoModel> RefreshMonitors()
    {
        var monitors = _monitorService.GetMonitors();
        FaultIsolator.RunSafe(ServiceId, () => TopologyChanged?.Invoke(monitors));
        return monitors;
    }

    public void NotifyTopologyChanged()
    {
        var monitors = _monitorService.GetMonitors();
        FaultIsolator.RunSafe(ServiceId, () => TopologyChanged?.Invoke(monitors));
    }

    public void NotifyExplorerRestarted()
    {
        FaultIsolator.RunSafe(ServiceId, () => ExplorerRestarted?.Invoke());
    }

    public void NotifySessionLockChanged(bool locked)
    {
        FaultIsolator.RunSafe(ServiceId, () => SessionLockChanged?.Invoke(locked));
    }

    public void NotifySessionLockState(bool isLocked)
    {
        FaultIsolator.RunSafe(ServiceId, () => SessionLockChanged?.Invoke(isLocked));
    }

    public void Start() => _state = ServiceLifecycleState.Running;
    public void Stop() => _state = ServiceLifecycleState.Stopped;
    public void Pause() => _state = ServiceLifecycleState.Paused;
    public void Resume() => _state = ServiceLifecycleState.Running;
    public ServiceHealthSnapshot GetHealthSnapshot() => new(ServiceId, _state, ActiveSubscriberCount, 0, null, null);
    public void Dispose() => _state = ServiceLifecycleState.Disposed;
}
