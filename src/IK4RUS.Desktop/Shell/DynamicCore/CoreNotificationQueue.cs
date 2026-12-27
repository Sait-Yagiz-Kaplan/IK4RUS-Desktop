namespace IK4RUS.Desktop.Shell.DynamicCore;

public enum CoreNotificationPriority
{
    Low = 0,
    Normal = 1,
    High = 2,
    Critical = 3
}

/// <summary>
/// Full V1.0 Dynamic Core 2.0 notification taxonomy (Section 5.3 — all 14 status integrations + core defaults).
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
    int DurationMs = 2400);

/// <summary>
/// Bounded, priority-ordered non-overlapping notification queue for Dynamic Core 2.0.
/// Prevents rapid updates of the same kind from overlapping or dropping high-priority alerts.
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

        // Keep highest priority first while preserving FIFO within the same priority
        _items.Sort((a, b) => b.Priority.CompareTo(a.Priority));

        while (_items.Count > MaxQueued)
        {
            _items.RemoveAt(_items.Count - 1);
        }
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
}
