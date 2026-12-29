namespace IK4RUS.Desktop.Shell.DynamicCore;

public enum CoreNotificationPriority
{
    Low = 0,
    Normal = 1,
    High = 2,
    Critical = 3
}

/// <summary>
/// Full V1.0-V3.0 Dynamic Core notification taxonomy.
/// Each kind can be independently enabled/disabled by the user in Settings and deduplicated in the queue.
/// </summary>
public enum CoreNotificationKind
{
    General,
    VolumeChanged,
    MicrophoneToggled,
    AudioDeviceChanged,
    BluetoothChanged,
    UsbDeviceChanged,
    DownloadProgress,
    PomodoroEvent,
    TimerEvent,
    CountdownEvent,
    CalendarReminder,
    WeatherAlert,
    ProfileSwitched,
    WorkspaceActivated,
    ShelfItemAdded,
    ThemeChanged,
    TrackChanged
}

public sealed record CoreNotificationItem(
    string Message,
    CoreNotificationKind Kind = CoreNotificationKind.General,
    CoreNotificationPriority Priority = CoreNotificationPriority.Normal,
    int DurationMs = 2400,
    string? Subtitle = null,
    string? ActionLabel = null,
    string? ActionUri = null,
    double? ProgressRatio = null)
{
    public bool HasSafeAction =>
        !string.IsNullOrWhiteSpace(ActionLabel) &&
        !string.IsNullOrWhiteSpace(ActionUri) &&
        ActionUri.Trim().StartsWith("ik4rus://", StringComparison.OrdinalIgnoreCase);

    public double? ClampedProgress =>
        ProgressRatio.HasValue ? Math.Clamp(ProgressRatio.Value, 0.0, 1.0) : null;
}

/// <summary>
/// Bounded, priority-ordered non-overlapping notification queue for Dynamic Core 3.0.
/// Prevents rapid updates of the same kind from overlapping, supports non-lossy preemption
/// re-queueing, and preserves FIFO order within identical priorities.
/// </summary>
public sealed class CoreNotificationQueue
{
    public const int MaxQueued = 12;

    private readonly List<CoreNotificationItem> _items = [];

    public int Count => _items.Count;

    public void Enqueue(CoreNotificationItem item)
    {
        // Deduplicate back-to-back identical kind updates (e.g. rapid volume/theme/download/audio switch)
        int sameKindIdx = _items.FindIndex(x => x.Kind == item.Kind && item.Kind != CoreNotificationKind.General);
        if (sameKindIdx >= 0)
        {
            _items[sameKindIdx] = item;
        }
        else
        {
            _items.Add(item);
        }

        // Stable priority sort: highest priority first while preserving arrival order within same priority
        StableSortByPriority();

        while (_items.Count > MaxQueued)
        {
            _items.RemoveAt(_items.Count - 1);
        }
    }

    /// <summary>
    /// Re-inserts a notification that was interrupted by a higher-priority preemption so it
    /// displays cleanly right after the urgent notification clears.
    /// </summary>
    public void RequeueInterrupted(CoreNotificationItem item)
    {
        if (_items.Count >= MaxQueued)
        {
            if (_items[^1].Priority > item.Priority)
                return;
            _items.RemoveAt(_items.Count - 1);
        }
        _items.Insert(0, item);
        StableSortByPriority();
    }

    public bool TryDequeue(out CoreNotificationItem? item)
    {
        if (_items.Count == 0)
        {
            item = null;
            return false;
        }
        item = _items[0];
        _items.RemoveAt(0);
        return true;
    }

    public void Clear() => _items.Clear();

    private void StableSortByPriority()
    {
        var ordered = _items.OrderByDescending(x => x.Priority).ToList();
        _items.Clear();
        _items.AddRange(ordered);
    }
}
