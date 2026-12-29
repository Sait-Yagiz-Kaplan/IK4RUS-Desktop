using IK4RUS.Desktop.Core.Media;

namespace IK4RUS.Desktop.Shell.DynamicCore;

/// <summary>
/// Canonical 11-state Dynamic Core state machine for IK4RUS Desktop V0.2.
/// </summary>
public enum DynamicCoreState
{
    Idle,
    Hover,
    Expanded,
    MusicCompact,
    MusicHover,
    MusicExpanded,
    Volume,
    Notification,
    ControlCenter,
    FullscreenHidden,
    UserHidden
}

public enum FullscreenCoreBehavior
{
    HideCompletely,
    MediaNoticesOnly,
    KeepVisible
}

public sealed record DynamicCoreTransitionEvent(
    DynamicCoreState PreviousState,
    DynamicCoreState NewState,
    long Generation,
    string Reason,
    int? AutoRevertMs = null);

/// <summary>
/// Dynamic Core 3.0 contextual activity pills layered cleanly onto the state machine
/// (Minimal, Microphone, Timer, Pomodoro, Calendar, FileTransfer, Gaming) with deterministic priority.
/// </summary>
public enum DynamicCoreContextKind
{
    None = 0,
    Minimal = 1,
    Calendar = 2,
    Pomodoro = 3,
    Timer = 4,
    FileTransfer = 5,
    Microphone = 6,
    Gaming = 7,
    Replay = 8,
    Recording = 9,
    AmbientLighting = 10
}

/// <summary>
/// Extensible quick interaction control descriptor displayed in Dynamic Core 3.0 Expanded view.
/// Strictly bound to safe internal `ik4rus://` URIs (never arbitrary shell commands).
/// </summary>
public sealed class DynamicCoreQuickControl
{
    public string Id { get; set; } = string.Empty;
    public string LabelTr { get; set; } = string.Empty;
    public string LabelEn { get; set; } = string.Empty;
    public string ActionUri { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int Order { get; set; }

    public string GetLabel(bool turkish) => turkish
        ? (string.IsNullOrWhiteSpace(LabelTr) ? LabelEn : LabelTr)
        : (string.IsNullOrWhiteSpace(LabelEn) ? LabelTr : LabelEn);

    public bool HasSafeActionUri =>
        !string.IsNullOrWhiteSpace(ActionUri) &&
        ActionUri.Trim().StartsWith("ik4rus://", StringComparison.OrdinalIgnoreCase);
}

public sealed record DynamicCoreContextSnapshot(
    DynamicCoreContextKind Kind,
    string Label,
    int Priority);

/// <summary>
/// Pure, deterministic central state machine governing Dynamic Core transitions,
/// transient priority handling (Volume / Notification / Track Change),
/// retained media state beneath notifications, manual expanded stability,
/// paused-to-idle delay, fullscreen suppression, and monotonic timer generation cancellation.
/// </summary>
public sealed class DynamicCoreStateMachine
{
    private DynamicCoreState _state = DynamicCoreState.Idle;
    private MediaPlaybackSnapshot _latestMedia = MediaPlaybackSnapshot.Empty;
    private string _lastTrackKey = string.Empty;
    private long _generation;
    private long _transientTimerGeneration;
    private long _pauseIdleTimerGeneration;

    private bool _userHidden;
    private bool _isFullscreenActive;
    private bool _isGamingProfileSuppressed;
    private bool _isPointerOver;
    private bool _isControlCenterOpen;
    private bool _isManuallyExpanded;
    private bool _isNotificationHoverPaused;
    private bool _pausedIdleExpired;
    private PausedMediaBehavior _pausedMediaBehavior = PausedMediaBehavior.HideAfterDelay;
    private readonly Dictionary<DynamicCoreContextKind, DynamicCoreContextSnapshot> _activeContexts = new();

    public DynamicCoreContextSnapshot? HighestPriorityContext =>
        _activeContexts.Count == 0
            ? null
            : _activeContexts.Values.OrderByDescending(c => c.Priority).ThenByDescending(c => (int)c.Kind).FirstOrDefault();

    public void SetContextPill(DynamicCoreContextKind kind, string? label, int? priorityOverride = null)
    {
        if (kind == DynamicCoreContextKind.None || string.IsNullOrWhiteSpace(label))
        {
            _activeContexts.Remove(kind);
            return;
        }
        int prio = priorityOverride ?? kind switch
        {
            DynamicCoreContextKind.Recording => 110,
            DynamicCoreContextKind.AmbientLighting => 105,
            DynamicCoreContextKind.Gaming => 100,
            DynamicCoreContextKind.Replay => 95,
            DynamicCoreContextKind.Microphone => 90,
            DynamicCoreContextKind.FileTransfer => 80,
            DynamicCoreContextKind.Timer => 70,
            DynamicCoreContextKind.Pomodoro => 65,
            DynamicCoreContextKind.Calendar => 55,
            _ => 20
        };
        _activeContexts[kind] = new DynamicCoreContextSnapshot(kind, label.Trim(), prio);
    }

    public void ClearContextPill(DynamicCoreContextKind kind) => _activeContexts.Remove(kind);

    private FullscreenCoreBehavior _fullscreenBehavior = FullscreenCoreBehavior.HideCompletely;

    public FullscreenCoreBehavior FullscreenBehavior
    {
        get => _fullscreenBehavior;
        set
        {
            if (_fullscreenBehavior == value) return;
            _fullscreenBehavior = value;
            if (_isFullscreenActive)
            {
                if (value == FullscreenCoreBehavior.HideCompletely)
                {
                    _isManuallyExpanded = false;
                    _isControlCenterOpen = false;
                    InvalidateTransientTimers();
                    Commit(DynamicCoreState.FullscreenHidden, "FullscreenBehaviorChanged");
                }
                else
                {
                    Commit(ResolveBaseState(), "FullscreenBehaviorChanged");
                }
            }
        }
    }
    public int PauseIdleDelaySeconds { get; set; } = 15;
    public PausedMediaBehavior PausedMediaBehavior
    {
        get => _pausedMediaBehavior;
        set
        {
            _pausedMediaBehavior = value;
            if (_latestMedia.IsPaused)
            {
                _pausedIdleExpired = value == PausedMediaBehavior.HideImmediately;
                Commit(ResolveBaseState(), "PausedPolicyChanged");
            }
        }
    }
    public int NotificationDurationMs { get; set; } = 2600;
    public int TrackChangeDurationMs { get; set; } = 3000;
    public int VolumeDurationMs { get; set; } = 1500;

    public DynamicCoreState CurrentState => _state;
    public MediaPlaybackSnapshot LatestMedia => _latestMedia;
    public long Generation => _generation;
    public long TransientTimerGeneration => _transientTimerGeneration;
    public long PauseIdleTimerGeneration => _pauseIdleTimerGeneration;
    public bool IsUserHidden => _userHidden;
    public bool IsFullscreenActive => _isFullscreenActive;
    public bool IsGamingProfileSuppressed => _isGamingProfileSuppressed;
    public bool IsControlCenterOpen => _isControlCenterOpen;
    public bool IsManuallyExpanded => _isManuallyExpanded;
    public bool IsNotificationAutoDismissPaused => _isNotificationHoverPaused && _state == DynamicCoreState.Notification;

    /// <summary>
    /// True when the Core has an active playing session OR a paused session allowed by PausedMediaBehavior.
    /// </summary>
    public bool HasActiveMediaPresentation =>
        _latestMedia.HasActiveSession &&
        (_latestMedia.IsPlaying ||
         (_latestMedia.IsPaused && _pausedMediaBehavior == PausedMediaBehavior.StayCompact) ||
         (_latestMedia.IsPaused && _pausedMediaBehavior == PausedMediaBehavior.HideAfterDelay && !_pausedIdleExpired));

    /// <summary>
    /// True when visual analysis/rendering should remain completely halted (hidden or fullscreen suppressed).
    /// </summary>
    public bool ShouldStopRenderingAndAnalysis =>
        _state is DynamicCoreState.UserHidden or DynamicCoreState.FullscreenHidden;

    public event Action<DynamicCoreTransitionEvent>? StateChanged;
    public event Action<string, string?>? TrackChangeRequested;

    public DynamicCoreState ResolveBaseState()
    {
        if (_userHidden) return DynamicCoreState.UserHidden;
        if (_isGamingProfileSuppressed) return DynamicCoreState.FullscreenHidden;
        if (_isFullscreenActive && FullscreenBehavior == FullscreenCoreBehavior.HideCompletely)
            return DynamicCoreState.FullscreenHidden;
        if (_isFullscreenActive && FullscreenBehavior == FullscreenCoreBehavior.MediaNoticesOnly)
            return DynamicCoreState.FullscreenHidden;

        if (_isControlCenterOpen) return DynamicCoreState.ControlCenter;
        if (_isManuallyExpanded)
            return _latestMedia.HasActiveSession ? DynamicCoreState.MusicExpanded : DynamicCoreState.Expanded;

        if (HasActiveMediaPresentation)
            return _isPointerOver ? DynamicCoreState.MusicHover : DynamicCoreState.MusicCompact;

        return _isPointerOver ? DynamicCoreState.Hover : DynamicCoreState.Idle;
    }

    public bool SetUserHidden(bool hidden)
    {
        if (_userHidden == hidden) return false;
        _userHidden = hidden;
        if (hidden)
        {
            _isManuallyExpanded = false;
            _isControlCenterOpen = false;
            InvalidateTransientTimers();
            return Commit(DynamicCoreState.UserHidden, "UserHidden");
        }
        return Commit(ResolveBaseState(), "UserShown");
    }

    public bool SetFullscreenActive(bool active)
    {
        if (_isFullscreenActive == active) return false;
        _isFullscreenActive = active;
        if (active && FullscreenBehavior != FullscreenCoreBehavior.KeepVisible)
        {
            _isManuallyExpanded = false;
            _isControlCenterOpen = false;
            InvalidateTransientTimers();
            return Commit(DynamicCoreState.FullscreenHidden, "FullscreenEntered");
        }
        return Commit(ResolveBaseState(), active ? "FullscreenKeepVisible" : "FullscreenExited");
    }

    public bool SetGamingProfileSuppressed(bool suppressed)
    {
        if (_isGamingProfileSuppressed == suppressed) return false;
        _isGamingProfileSuppressed = suppressed;
        if (suppressed)
        {
            _isManuallyExpanded = false;
            _isControlCenterOpen = false;
            InvalidateTransientTimers();
            return Commit(DynamicCoreState.FullscreenHidden, "GamingProfileSuppressed");
        }
        return Commit(ResolveBaseState(), "GamingProfileRestored");
    }

    public bool SetControlCenterOpen(bool open)
    {
        if (_isControlCenterOpen == open) return false;
        _isControlCenterOpen = open;
        if (open)
        {
            _isManuallyExpanded = false;
            InvalidateTransientTimers();
            if (_userHidden) return false;
            return Commit(DynamicCoreState.ControlCenter, "ControlCenterOpened");
        }
        return Commit(ResolveBaseState(), "ControlCenterClosed");
    }

    public bool OnPointerEnter()
    {
        _isPointerOver = true;
        if (_userHidden || (_isFullscreenActive && FullscreenBehavior != FullscreenCoreBehavior.KeepVisible))
            return false;

        // Pause notification auto-dismiss while pointer is hovering so user can read/click actions
        if (_state == DynamicCoreState.Notification)
        {
            _isNotificationHoverPaused = true;
            return false;
        }

        // Do not collapse Expanded, MusicExpanded, ControlCenter, or Volume on hover
        if (_state is DynamicCoreState.Expanded or DynamicCoreState.MusicExpanded or DynamicCoreState.ControlCenter
            or DynamicCoreState.Volume)
            return false;

        return Commit(HasActiveMediaPresentation ? DynamicCoreState.MusicHover : DynamicCoreState.Hover, "PointerEnter");
    }

    public bool OnPointerLeave()
    {
        _isPointerOver = false;
        if (_state == DynamicCoreState.Notification && _isNotificationHoverPaused)
        {
            _isNotificationHoverPaused = false;
            return false;
        }
        if (_state is DynamicCoreState.Hover or DynamicCoreState.MusicHover)
        {
            return Commit(HasActiveMediaPresentation ? DynamicCoreState.MusicCompact : DynamicCoreState.Idle, "PointerLeave");
        }
        return false;
    }

    public bool DismissActiveNotification()
    {
        if (_state != DynamicCoreState.Notification) return false;
        _isNotificationHoverPaused = false;
        InvalidateTransientTimers();
        return Commit(ResolveBaseState(), "NotificationDismissed");
    }

    public bool ExpandManual()
    {
        if (_userHidden) return false;
        _isControlCenterOpen = false;
        _isManuallyExpanded = true;
        InvalidateTransientTimers();
        return Commit(_latestMedia.HasActiveSession ? DynamicCoreState.MusicExpanded : DynamicCoreState.Expanded, "ManualExpand");
    }

    public bool CollapseManual()
    {
        if (!_isManuallyExpanded && _state is not (DynamicCoreState.Expanded or DynamicCoreState.MusicExpanded))
            return false;
        _isManuallyExpanded = false;
        return Commit(ResolveBaseState(), "ManualCollapse");
    }

    /// <summary>
    /// Updates the retained media snapshot. Always stores the latest snapshot even while a Notification,
    /// Volume pill, or ControlCenter is active, so restoring after transient expiry reflects exact current media state.
    /// </summary>
    public bool OnMediaUpdated(MediaPlaybackSnapshot snapshot, bool allowTrackChangeToast = true)
    {
        var previous = _latestMedia;
        _latestMedia = snapshot;

        if (!snapshot.HasActiveSession)
        {
            _lastTrackKey = string.Empty;
            _pausedIdleExpired = true;
            _pauseIdleTimerGeneration++;

            // If currently in MusicExpanded and media session closed, fall back gracefully to normal Expanded
            if (_state == DynamicCoreState.MusicExpanded)
                return Commit(DynamicCoreState.Expanded, "MediaClosedWhileExpanded");

            if (_state is DynamicCoreState.MusicCompact or DynamicCoreState.MusicHover)
                return Commit(ResolveBaseState(), "MediaClosed");

            return false;
        }

        if (snapshot.IsPlaying)
        {
            _pausedIdleExpired = false;
            _pauseIdleTimerGeneration++;
        }
        else if (snapshot.IsPaused)
        {
            if (_pausedMediaBehavior == PausedMediaBehavior.HideImmediately)
            {
                _pausedIdleExpired = true;
                _pauseIdleTimerGeneration++;
            }
            else if (previous.IsPlaying)
            {
                _pausedIdleExpired = false;
                _pauseIdleTimerGeneration++; // Host starts paused-to-idle timer bound to this generation
            }
        }

        bool trackChanged = allowTrackChangeToast &&
                            snapshot.IsPlaying &&
                            !string.IsNullOrWhiteSpace(snapshot.Title) &&
                            !string.IsNullOrEmpty(_lastTrackKey) &&
                            !string.Equals(_lastTrackKey, snapshot.TrackKey, StringComparison.Ordinal);

        if (!string.IsNullOrWhiteSpace(snapshot.Title))
        {
            _lastTrackKey = snapshot.TrackKey;
        }

        // Manual expanded or ControlCenter stays stable (UI updates in-place without collapsing)
        if (_isManuallyExpanded)
        {
            if (_state == DynamicCoreState.Expanded && snapshot.HasActiveSession)
                return Commit(DynamicCoreState.MusicExpanded, "MediaStartedWhileExpanded");
            return false;
        }

        if (_isControlCenterOpen)
            return false;

        if (_userHidden)
            return false;

        if (_isFullscreenActive)
        {
            if (FullscreenBehavior == FullscreenCoreBehavior.HideCompletely)
                return false;
            if (FullscreenBehavior == FullscreenCoreBehavior.MediaNoticesOnly && trackChanged)
            {
                TrackChangeRequested?.Invoke(snapshot.Title, snapshot.Artist);
                return TriggerNotification(TrackChangeDurationMs, "FullscreenTrackChange");
            }
            if (FullscreenBehavior == FullscreenCoreBehavior.MediaNoticesOnly)
                return false;
        }

        // If Volume or Notification is currently showing, retain latest media state underneath;
        // track change can refresh Notification if not in Volume
        if (_state == DynamicCoreState.Volume)
            return false;

        if (trackChanged)
        {
            TrackChangeRequested?.Invoke(snapshot.Title, snapshot.Artist);
            return TriggerNotification(TrackChangeDurationMs, "TrackChanged");
        }

        if (_state == DynamicCoreState.Notification)
            return false;

        return Commit(ResolveBaseState(), "MediaStateUpdated");
    }

    public bool OnPausedIdleTimeout(long pauseGeneration)
    {
        if (_pausedMediaBehavior == PausedMediaBehavior.StayCompact) return false;
        if (pauseGeneration != _pauseIdleTimerGeneration) return false;
        if (_latestMedia.IsPlaying) return false;

        _pausedIdleExpired = true;
        if (_state is DynamicCoreState.MusicCompact or DynamicCoreState.MusicHover)
        {
            return Commit(ResolveBaseState(), "PausedIdleTimeout");
        }
        return false;
    }

    /// <summary>
    /// Shows a transient Volume indicator (~1.5s) and returns the timer generation token.
    /// Does not collapse ControlCenter or manually Expanded views.
    /// </summary>
    public (bool Transitioned, long TimerGeneration) TriggerVolume(int? durationMs = null)
    {
        if (_userHidden) return (false, _transientTimerGeneration);
        if (_isFullscreenActive && FullscreenBehavior == FullscreenCoreBehavior.HideCompletely)
            return (false, _transientTimerGeneration);
        if (_isControlCenterOpen || _isManuallyExpanded)
            return (false, _transientTimerGeneration);

        long gen = ++_transientTimerGeneration;
        int dur = Math.Clamp(durationMs ?? VolumeDurationMs, 600, 4000);
        bool changed = Commit(DynamicCoreState.Volume, "VolumeChanged", dur);
        return (changed || _state == DynamicCoreState.Volume, gen);
    }

    /// <summary>
    /// Shows a transient Notification pill (2–4s) without discarding underlying media state or manual expansion.
    /// </summary>
    public bool TriggerNotification(int? durationMs = null, string reason = "Notification")
    {
        if (_userHidden) return false;
        if (_isFullscreenActive && FullscreenBehavior == FullscreenCoreBehavior.HideCompletely)
            return false;
        if (_isControlCenterOpen || _isManuallyExpanded)
            return false;

        _transientTimerGeneration++;
        int dur = Math.Clamp(durationMs ?? NotificationDurationMs, 1000, 6000);
        return Commit(DynamicCoreState.Notification, reason, dur);
    }

    /// <summary>
    /// Called when the transient Volume/Notification timer expires.
    /// Strictly guarded by generation token so rapid interruptions never trigger stale reverts.
    /// </summary>
    public bool OnTransientTimerElapsed(long timerGeneration)
    {
        if (timerGeneration != _transientTimerGeneration) return false;
        if (_state is not (DynamicCoreState.Volume or DynamicCoreState.Notification)) return false;
        if (_state == DynamicCoreState.Notification && _isNotificationHoverPaused) return false;

        return Commit(ResolveBaseState(), "TransientExpired");
    }

    /// <summary>
    /// Deterministic state setter strictly for offscreen captures and unit tests.
    /// </summary>
    public void ForceStateForCapture(DynamicCoreState state)
    {
        _generation++;
        _transientTimerGeneration++;
        _userHidden = state == DynamicCoreState.UserHidden;
        _isFullscreenActive = state == DynamicCoreState.FullscreenHidden;
        _isControlCenterOpen = state == DynamicCoreState.ControlCenter;
        _isManuallyExpanded = state is DynamicCoreState.Expanded or DynamicCoreState.MusicExpanded;
        _state = state;
    }

    private void InvalidateTransientTimers()
    {
        _transientTimerGeneration++;
    }

    private bool Commit(DynamicCoreState next, string reason, int? autoRevertMs = null)
    {
        var prev = _state;
        _generation++;
        _state = next;

        if (prev != next || autoRevertMs.HasValue)
        {
            StateChanged?.Invoke(new DynamicCoreTransitionEvent(prev, next, _generation, reason, autoRevertMs));
            return prev != next;
        }
        return false;
    }
}
