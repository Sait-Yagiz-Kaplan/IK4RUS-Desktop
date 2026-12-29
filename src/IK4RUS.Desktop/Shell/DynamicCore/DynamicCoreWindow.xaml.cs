using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Hotkeys;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem;
using IK4RUS.Desktop.DesignSystem.Controls;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Launcher;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.DynamicCore;

/// <summary>
/// Dynamic Core V0.2 — Primary morphing obsidian capsule governed by the 11-state DynamicCoreStateMachine.
/// Smoothly and reversibly morphs across Idle, Hover, Expanded, MusicCompact, MusicHover, MusicExpanded,
/// Volume, Notification (operation + track change), ControlCenter, FullscreenHidden, and UserHidden.
/// </summary>
public partial class DynamicCoreWindow : Window
{
    private const double BaseIdleWidth = 192.0;
    private const double IdleHeight = 36.0;
    private const double HoverWidth = 316.0;
    private const double HoverHeight = 38.0;
    private const double ExpandedWidth = 444.0;
    private const double ExpandedHeight = 242.0;
    private const double ExpandedWithControlsHeight = 278.0;
    private const double MusicCompactHeight = 42.0;
    private const double MusicHoverWidth = 396.0;
    private const double MusicHoverHeight = 48.0;
    private const double MusicExpandedHeight = 264.0;
    private const double VolumeWidth = 248.0;
    private const double VolumeHeight = 40.0;
    private const double ControlCenterAnchorWidth = 232.0;
    private const double ControlCenterAnchorHeight = 36.0;
    private const double NotifMinWidth = 210.0;
    private const double NotifMaxWidth = 436.0;
    private const double NotifHeight = 42.0;

    private readonly MonitorService _monitorService;
    private readonly ForegroundFocusGuard _focusGuard;
    private readonly SearchEngine? _searchEngine;
    private readonly DynamicCoreStateMachine _sm = new();

    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _transientTimer;
    private readonly DispatcherTimer _pauseIdleTimer;
    private readonly DispatcherTimer _hoverLeaveTimer;
    private readonly DispatcherTimer _hoverEnterTimer;
    private readonly DispatcherTimer _surfaceShrinkTimer;
    private double _pendingSurfaceW = 560.0;
    private double _pendingSurfaceH = 340.0;
    private readonly CoreNotificationQueue _notificationQueue = new();
    private CoreNotificationItem? _activeNotificationItem;
    private CoreNotificationPriority _activeNotificationPriority = CoreNotificationPriority.Low;
    private readonly List<DynamicCoreQuickControl> _quickControls = [];
    private int _interruptedTransitionCount;
    private bool _morphInProgress;
    private bool _isClosingOrClosed;

    private readonly ObservableCollection<LaunchItem> _expandedFavorites = [];

    private MonitorInfoModel? _currentMonitor;
    private string _placementMode = "Primary";
    private string _preferredDevice = string.Empty;
    private string _sizePreset = "Normal";
    private double _sizeScale = 1.0;
    private string _horizontalAnchor = "TopCenter";
    private DynamicCoreDisplayMode _displayMode = DynamicCoreDisplayMode.Classic;
    private double? _floatingLeftDip;
    private double? _floatingTopDip;
    private bool _floatingEdgeSnap = true;
    private bool _isDraggingFloating;
    private Point _floatingDragAnchorScreen;
    private double _floatingDragStartLeft;
    private double _floatingDragStartTop;
    private bool _autoHideAtRest;
    private bool _gameMode = true;
    private bool _middleClickPlayPause = true;
    private int _hoverDelayMs = 140;
    private bool _clockShowSeconds;
    private bool _clockShowDate;
    private List<string> _extendedSlots = ["Clock", "Media", "Telemetry"];
    private string _wheelAction = "Volume";
    private string _middleClickAction = "PlayPauseOrMute";
    private string _rightClickAction = "ContextMenu";
    private string _doubleClickAction = "CommandSpace";
    private bool _gamingMoveOtherMonitor;
    private MonitorInfoModel? _preFullscreenMonitor;
    private double? _liveCpuPercent;
    private double? _liveGpuPercent;
    private TimeSpan? _liveFocusRemaining;
    private string? _liveFocusTag;
    private TimeSpan? _liveTimerRemaining;
    private string? _liveCalendarTitle;
    private bool _liveMicMuted;
    private string? _liveFileTransferLabel;
    private bool _colonPulse = true;
    private string _lastTimeDisplay = string.Empty;
    private string _lastExtendedStripFormatted = string.Empty;
    private int _morphGeneration;
    private long _scheduledTransientGen;
    private long _scheduledPauseIdleGen;

    // Configurable visual parameters (P6)
    private double _musicCompactWidth = 328.0;
    private double _musicExpandedWidth = 476.0;
    private double _topOffsetDip = 12.0;
    private double _panelOpacity = 1.0;
    private bool _useAlbumDominantColor = true;
    private bool _showClockInMusicCompact = false;
    private string _lastExpandedArtHash = string.Empty;
    private int _lastVolumePercent = 50;
    private bool _lastMuted;
    private Color? _cachedSheenColor;
    private Color? _cachedRimColor;
    private Brush? _cachedRimBrush;

    // Lifecycle & control events
    public event Action? OpenCommandSpaceRequested;
    public event Action? ToggleControlCenterRequested;
    public event Action? NextMonitorRequested;
    public event Action? OpenSettingsRequested;
    public event Action? HideCoreRequested;
    public event Action? ExitRequested;

    // Media & Volume control events (wired in App.xaml.cs to real P1/P4 services)
    public event Action? MediaPlayPauseRequested;
    public event Action? MediaNextRequested;
    public event Action? MediaPrevRequested;
    public event Action<TimeSpan>? MediaSeekRequested;
    public event Action<string>? MediaSourceSelected;
    public event Action? MediaPinToggleRequested;
    public event Action? LyricsOverlayRequested;
    public event Action<string[]>? FilesDroppedOnCore;
    public event Action<string>? TextDroppedOnCore;
    public event Action<int>? VolumeWheelStepRequested;
    public event Action? VolumeMuteToggleRequested;
    public event Action<bool>? RenderingSuppressionChanged;
    public event Action<double, double>? FloatingPositionChanged;
    public event Action<DynamicCoreDisplayMode>? DisplayModeCycled;
    public event Action? RecorderPauseResumeRequested;
    public event Action? RecorderStopRequested;
    public event Action? ReplaySaveRequested;
    public event Action? OpenRecorderRequested;
    public event Action? AmbientStopRequested;
    public event Action<string>? NotificationActionRequested;
    public event Action<string>? QuickControlInvoked;

    private Core.Recorder.RecordingIndicatorSnapshot? _latestRecorderSnapshot;

    public MonitorInfoModel? CurrentMonitor => _currentMonitor;
    public DynamicCoreDisplayMode DisplayMode => _displayMode;
    public IReadOnlyList<string> ExtendedSlots => _extendedSlots;
    public bool ClockShowSeconds => _clockShowSeconds;
    public bool ClockShowDate => _clockShowDate;
    public string WheelAction => _wheelAction;
    public string DoubleClickAction => _doubleClickAction;
    public string MiddleClickAction => _middleClickAction;
    public string RightClickAction => _rightClickAction;
    public string CurrentExtendedStripText => RestingExtendedStripText.Text;
    public string CurrentCoreLyricLine => MusicExpandedLyricText.Visibility == Visibility.Visible ? MusicExpandedLyricText.Text : string.Empty;
    public string CurrentContextPillText => RestingContextPill.Visibility == Visibility.Visible ? RestingContextPillText.Text : string.Empty;
    public bool HasVisibleContextPill => RestingContextPill.Visibility == Visibility.Visible;
    public bool HasVisibleRecorderStopButton => CoreRecStopBtn.Visibility == Visibility.Visible;
    public bool HasVisibleReplaySaveButton => CoreReplaySaveBtn.Visibility == Visibility.Visible;
    public bool HasVisibleAmbientStopButton => CoreAmbientStopBtn.Visibility == Visibility.Visible;
    public bool HasVisibleNotificationAction => NotificationActionButton.Visibility == Visibility.Visible;
    public int QuickControlCount => _quickControls.Count;
    public int InterruptedTransitionCount => _interruptedTransitionCount;
    public int ActiveMorphGeneration => _morphGeneration;
    public int QueuedNotificationCount => _notificationQueue.Count;
    public bool IsCoreContextFeedEligible => IsVisible && !_sm.ShouldStopRenderingAndAnalysis;
    public bool IsCurrentMediaSourcePinned => _sm.LatestMedia.IsSourcePinned;
    public bool IsExtendedStripActive =>
        IsVisible &&
        !_sm.ShouldStopRenderingAndAnalysis &&
        _displayMode is DynamicCoreDisplayMode.Extended or DynamicCoreDisplayMode.Auto;
    public bool IsUserVisible => !_sm.IsUserHidden;
    public DynamicCoreState CurrentState => _sm.CurrentState;
    public DynamicCoreStateMachine StateMachine => _sm;
    public bool ShouldStopAnalysisAndRendering => _sm.ShouldStopRenderingAndAnalysis;

    public DynamicCoreWindow(MonitorService monitorService, ForegroundFocusGuard focusGuard, SearchEngine? searchEngine = null)
    {
        InitializeComponent();
        _monitorService = monitorService;
        _focusGuard = focusGuard;
        _searchEngine = searchEngine;

        ExpandedFavoritesList.ItemsSource = _expandedFavorites;

        _sm.StateChanged += OnStateMachineChanged;
        _sm.TrackChangeRequested += OnTrackChangeToastRequested;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: true);
            HwndSource.FromHwnd(hwnd)?.AddHook(WallpaperChangeWndProc);
            RepositionOnCurrentMonitor();
        };

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _clockTimer.Tick += (_, _) => Tick();

        _transientTimer = new DispatcherTimer();
        _transientTimer.Tick += (_, _) =>
        {
            if (_sm.IsNotificationAutoDismissPaused)
            {
                _transientTimer.Stop();
                return;
            }
            _transientTimer.Stop();
            if (_sm.CurrentState == DynamicCoreState.Notification && _notificationQueue.TryDequeue(out var next) && next is not null)
            {
                DisplayNotificationNow(next);
                return;
            }
            _activeNotificationItem = null;
            _activeNotificationPriority = CoreNotificationPriority.Low;
            _sm.OnTransientTimerElapsed(_scheduledTransientGen);
        };

        _pauseIdleTimer = new DispatcherTimer();
        _pauseIdleTimer.Tick += (_, _) =>
        {
            _pauseIdleTimer.Stop();
            _sm.OnPausedIdleTimeout(_scheduledPauseIdleGen);
        };

        _hoverLeaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(160)
        };
        _hoverLeaveTimer.Tick += (_, _) =>
        {
            _hoverLeaveTimer.Stop();
            if (!CoreCapsule.IsMouseOver)
            {
                _sm.OnPointerLeave();
            }
        };

        _hoverEnterTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(_hoverDelayMs)
        };
        _hoverEnterTimer.Tick += (_, _) =>
        {
            _hoverEnterTimer.Stop();
            if (CoreCapsule.IsMouseOver)
            {
                _sm.OnPointerEnter();
            }
        };

        _surfaceShrinkTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(320)
        };
        _surfaceShrinkTimer.Tick += (_, _) =>
        {
            _surfaceShrinkTimer.Stop();
            ApplyDynamicWindowBounds(_pendingSurfaceW, _pendingSurfaceH);
        };

        LocalizationService.Instance.LanguageChanged += RefreshLocalizedLabels;
        RefreshLocalizedLabels();
        UpdateClockDisplay(DateTime.Now);
    }

    public void StartTracking()
    {
        if (!_clockTimer.IsEnabled) _clockTimer.Start();
        RefreshMonitorAndPosition();
    }

    public void StopTracking()
    {
        _clockTimer.Stop();
        _transientTimer.Stop();
        _pauseIdleTimer.Stop();
        _hoverLeaveTimer.Stop();
        _hoverEnterTimer.Stop();
        _surfaceShrinkTimer.Stop();
        _notificationQueue.Clear();
        CompactVisualizer.SetQuiet();
        ExpandedVisualizer.SetQuiet();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel)
        {
            _isClosingOrClosed = true;
            StopTracking();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosingOrClosed = true;
        StopTracking();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            HwndSource.FromHwnd(hwnd)?.RemoveHook(WallpaperChangeWndProc);
        }
        LocalizationService.Instance.LanguageChanged -= RefreshLocalizedLabels;
        _sm.StateChanged -= OnStateMachineChanged;
        _sm.TrackChangeRequested -= OnTrackChangeToastRequested;
        base.OnClosed(e);
    }

    public void RefreshLocalizedLabels()
    {
        var loc = LocalizationService.Instance;
        MenuCmdItem.Header = loc.Get("core.open_cmd");
        MenuCcItem.Header = loc.Get("core.control_center");
        MenuNextMonItem.Header = loc.Get("core.switch_monitor");
        MenuSettingsItem.Header = loc.Get("core.settings");
        MenuHideItem.Header = loc.Get("core.hide");
        MenuExitItem.Header = loc.Get("core.exit");

        HoverCmdButton.ToolTip = loc.Get("core.tooltip.cmd");
        HoverCcButton.ToolTip = loc.Get("core.tooltip.cc");
        ExpandedCcButton.ToolTip = loc.Get("core.tooltip.cc");
        MusicExpandedCcBtn.ToolTip = loc.Get("core.tooltip.cc");
        HoverSettingsButton.ToolTip = loc.Get("core.tooltip.settings");
        ExpandedCmdLabel.Text = loc.Get("core.open_cmd");
        ExpandedSettingsButton.ToolTip = loc.Get("core.settings");
        ExpandedFavEmptyText.Text = loc.Get("core.favorites_empty");
        ControlCenterAnchorLabel.Text = loc.Get("core.control_center");
        MusicSourceButton.ToolTip = loc.Get("core.media.switch_source");

        RebuildQuickControlsUi();
        UpdateClockDisplay(DateTime.Now);
    }

    /// <summary>
    /// Registers or updates an extensible Dynamic Core 3.0 quick interaction control chip
    /// displayed inside Expanded Core. Only safe `ik4rus://` internal action URIs are accepted.
    /// </summary>
    public bool RegisterOrUpdateQuickControl(DynamicCoreQuickControl control)
    {
        if (control is null || string.IsNullOrWhiteSpace(control.Id) || !control.HasSafeActionUri)
            return false;

        int idx = _quickControls.FindIndex(c => c.Id.Equals(control.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
            _quickControls[idx] = control;
        else if (_quickControls.Count < 6)
            _quickControls.Add(control);
        else
            return false;

        RebuildQuickControlsUi();
        return true;
    }

    public bool RemoveQuickControl(string controlId)
    {
        int removed = _quickControls.RemoveAll(c => c.Id.Equals(controlId, StringComparison.OrdinalIgnoreCase));
        if (removed > 0) RebuildQuickControlsUi();
        return removed > 0;
    }

    public bool InvokeQuickControl(string controlId)
    {
        var ctrl = _quickControls.FirstOrDefault(c => c.Id.Equals(controlId, StringComparison.OrdinalIgnoreCase));
        if (ctrl is null || !ctrl.HasSafeActionUri) return false;
        _sm.CollapseManual();
        QuickControlInvoked?.Invoke(ctrl.ActionUri);
        return true;
    }

    private void RebuildQuickControlsUi()
    {
        ExpandedQuickControlsHost.Children.Clear();
        if (_quickControls.Count == 0)
        {
            ExpandedQuickControlsHost.Visibility = Visibility.Collapsed;
            return;
        }

        bool tr = LocalizationService.Instance.IsTurkish;
        foreach (var ctrl in _quickControls.OrderBy(c => c.Order).ThenBy(c => c.Id, StringComparer.OrdinalIgnoreCase))
        {
            var btn = new System.Windows.Controls.Button
            {
                Style = (Style)FindResource("GhostButtonStyle"),
                Content = ctrl.GetLabel(tr),
                FontSize = 10.5,
                FontWeight = ctrl.IsActive ? FontWeights.SemiBold : FontWeights.Medium,
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 6, 4),
                Tag = ctrl.Id
            };
            btn.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, ctrl.IsActive ? "AccentBrush" : "SecondaryBrush");
            btn.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, ctrl.IsActive ? "AccentWashBrush" : "SubtleTileSurfaceBrush");
            btn.Click += (_, e) =>
            {
                e.Handled = true;
                InvokeQuickControl(ctrl.Id);
            };
            ExpandedQuickControlsHost.Children.Add(btn);
        }
        ExpandedQuickControlsHost.Visibility = Visibility.Visible;
    }

    public void ApplySettings(
        bool visible,
        string placementMode,
        string preferredDevice,
        bool autoHideFullscreen,
        FullscreenCoreBehavior? fullscreenBehavior = null,
        double musicCompactWidth = 328.0,
        double musicExpandedWidth = 476.0,
        double topOffsetDip = 12.0,
        double panelOpacity = 1.0,
        bool useAlbumColor = true,
        bool showClockInMusic = false,
        int pauseIdleSeconds = 15,
        int notifDurationMs = 2600,
        VisualizerRenderMode visualizerMode = VisualizerRenderMode.Bars,
        int compactBands = 8,
        int expandedBands = 20,
        string sizePreset = "Normal",
        string horizontalAnchor = "TopCenter",
        int hoverDelayMs = 140,
        bool autoHideAtRest = false,
        bool gameMode = true,
        bool middleClickPlayPause = true)
    {
        _placementMode = placementMode;
        _preferredDevice = preferredDevice;
        _sizePreset = string.IsNullOrWhiteSpace(sizePreset) ? "Normal" : sizePreset;
        _sizeScale = _sizePreset.ToLowerInvariant() switch
        {
            "small" => 0.90,
            "large" => 1.12,
            _ => 1.0
        };
        _horizontalAnchor = string.IsNullOrWhiteSpace(horizontalAnchor) ? "TopCenter" : horizontalAnchor;
        _hoverDelayMs = Math.Clamp(hoverDelayMs, 0, 600);
        _hoverEnterTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, _hoverDelayMs));
        _autoHideAtRest = autoHideAtRest;
        _gameMode = gameMode;
        _middleClickPlayPause = middleClickPlayPause;
        _musicCompactWidth = Math.Clamp(musicCompactWidth, 280.0, 360.0) * _sizeScale;
        _musicExpandedWidth = Math.Clamp(musicExpandedWidth, 440.0, 520.0) * _sizeScale;
        _topOffsetDip = Math.Clamp(topOffsetDip, 4.0, 40.0);
        _panelOpacity = Math.Clamp(panelOpacity, 0.72, 1.0);
        _useAlbumDominantColor = useAlbumColor;
        _showClockInMusicCompact = showClockInMusic;

        CoreCapsuleHost.HorizontalAlignment = _horizontalAnchor.ToLowerInvariant() switch
        {
            "topleft" => HorizontalAlignment.Left,
            "topright" => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        };
        CoreCapsuleHost.Margin = _horizontalAnchor.ToLowerInvariant() switch
        {
            "topleft" => new Thickness(16, _topOffsetDip, 0, 0),
            "topright" => new Thickness(0, _topOffsetDip, 16, 0),
            _ => new Thickness(0, _topOffsetDip, 0, 0)
        };

        var effectiveFs = _gameMode && (fullscreenBehavior ?? FullscreenCoreBehavior.HideCompletely) == FullscreenCoreBehavior.MediaNoticesOnly
            ? FullscreenCoreBehavior.HideCompletely
            : (fullscreenBehavior ?? (autoHideFullscreen ? FullscreenCoreBehavior.HideCompletely : FullscreenCoreBehavior.KeepVisible));

        _sm.FullscreenBehavior = effectiveFs;
        _sm.PauseIdleDelaySeconds = Math.Clamp(pauseIdleSeconds, 5, 120);
        _sm.NotificationDurationMs = Math.Clamp(notifDurationMs, 1500, 5000);
        _sm.TrackChangeDurationMs = Math.Clamp(notifDurationMs, 2000, 4000);

        CoreCapsule.Opacity = _autoHideAtRest && _sm.CurrentState == DynamicCoreState.Idle ? 0.34 : _panelOpacity;
        MusicCompactClockText.Visibility = _showClockInMusicCompact ? Visibility.Visible : Visibility.Collapsed;

        CompactVisualizer.Mode = visualizerMode;
        CompactVisualizer.BandCount = Math.Clamp(compactBands, 6, 10);
        ExpandedVisualizer.Mode = visualizerMode;
        ExpandedVisualizer.BandCount = Math.Clamp(expandedBands, 12, 24);

        RefreshMonitorAndPosition();
        _sm.SetUserHidden(!visible);

        if (visible && !_sm.ShouldStopRenderingAndAnalysis)
        {
            ShowWithoutActivating();
            ApplyVisualState(_sm.CurrentState, immediate: false);
        }
    }

    public void ApplyVisualizerPreset(Core.Audio.VisualizerPreset preset)
    {
        var compactPreset = preset.Clone();
        compactPreset.BarCount = Math.Clamp(compactPreset.BarCount, 6, 10);
        compactPreset.Orientation = Core.Audio.VisualizerOrientation.Horizontal;
        CompactVisualizer.ApplyPreset(compactPreset);
        ExpandedVisualizer.ApplyPreset(preset);
    }

    public void UpdateHotkeyStatus(HotkeyRegistrationStatus status)
    {
        ExpandedHotkeyHint.Text = status.ActiveBinding is not null
            ? FormatShortcutClean(status.ActiveBinding.DisplayLabel)
            : "Tray";
    }

    public void MoveToMonitor(MonitorInfoModel monitor)
    {
        _currentMonitor = monitor;
        ExpandedMonitorLabel.Text = monitor.ShortDisplayName;
        RepositionOnCurrentMonitor();
    }

    public void RefreshMonitorAndPosition()
    {
        var target = _monitorService.ResolveTargetMonitor(_placementMode, _preferredDevice);
        bool changed = _currentMonitor is null ||
                       !string.Equals(_currentMonitor.DeviceName, target.DeviceName, StringComparison.OrdinalIgnoreCase) ||
                       _currentMonitor.PixelLeft != target.PixelLeft ||
                       _currentMonitor.PixelTop != target.PixelTop ||
                       _currentMonitor.DpiX != target.DpiX;

        _currentMonitor = target;
        ExpandedMonitorLabel.Text = target.ShortDisplayName;
        if (changed || IsVisible)
        {
            RepositionOnCurrentMonitor();
        }
    }

    /// <summary>
    /// Updates Dynamic Core with real Windows GSMTC (or explicitly synthetic mock) media state.
    /// </summary>
    public void UpdateMediaSnapshot(MediaPlaybackSnapshot snapshot, bool allowTrackChangeToast = true)
    {
        BindMediaElements(snapshot);

        bool wasPlaying = _sm.LatestMedia.IsPlaying;
        _sm.OnMediaUpdated(snapshot, allowTrackChangeToast);

        if (snapshot.IsPaused && wasPlaying && _sm.PauseIdleDelaySeconds > 0)
        {
            _scheduledPauseIdleGen = _sm.PauseIdleTimerGeneration;
            _pauseIdleTimer.Stop();
            _pauseIdleTimer.Interval = TimeSpan.FromSeconds(_sm.PauseIdleDelaySeconds);
            _pauseIdleTimer.Start();
        }
        else if (snapshot.IsPlaying || !snapshot.HasActiveSession)
        {
            _pauseIdleTimer.Stop();
        }

        if (!snapshot.IsPlaying)
        {
            CompactVisualizer.SetQuiet();
            ExpandedVisualizer.SetQuiet();
        }
    }

    /// <summary>
    /// Supplies analyzed real WASAPI FFT bands & waveform to the active visualizer control only when visible & playing.
    /// </summary>
    public void PushVisualizerFrame(ReadOnlySpan<float> compactBands, ReadOnlySpan<float> expandedBands, ReadOnlySpan<float> waveform, bool isSilent)
    {
        if (_sm.ShouldStopRenderingAndAnalysis || !IsVisible)
            return;

        bool mediaPlaying = _sm.LatestMedia.IsPlaying;
        bool effectiveSilent = isSilent || !mediaPlaying;

        if (_sm.CurrentState == DynamicCoreState.MusicCompact)
        {
            CompactVisualizer.UpdateFrame(compactBands, waveform, effectiveSilent);
        }
        else if (_sm.CurrentState == DynamicCoreState.MusicExpanded)
        {
            ExpandedVisualizer.UpdateFrame(expandedBands, waveform, effectiveSilent);
        }
    }

    public void UpdateVolumeDisplay(int volumePercent, bool isMuted, bool showTransientOsd)
    {
        _lastVolumePercent = Math.Clamp(volumePercent, 0, 100);
        _lastMuted = isMuted;

        string iconKey = isMuted || _lastVolumePercent == 0 ? "IconVolumeMute" : "IconVolume";
        var geo = (Geometry)FindResource(iconKey);
        VolumeOsdIconPath.Data = geo;
        MusicExpandedVolIcon.Data = geo;

        VolumeOsdMatrix.Text = _lastMuted ? "0" : _lastVolumePercent.ToString(System.Globalization.CultureInfo.InvariantCulture);
        MusicExpandedVolText.Text = _lastMuted ? "0%" : $"{_lastVolumePercent}%";

        double trackW = VolumeOsdTrackHost.ActualWidth > 10 ? VolumeOsdTrackHost.ActualWidth : 138.0;
        VolumeOsdFill.Width = _lastMuted ? 0.0 : Math.Round(trackW * (_lastVolumePercent / 100.0));

        if (showTransientOsd)
        {
            var (ok, gen) = _sm.TriggerVolume();
            if (ok)
            {
                _scheduledTransientGen = gen;
                _transientTimer.Stop();
                _transientTimer.Interval = TimeSpan.FromMilliseconds(_sm.VolumeDurationMs);
                _transientTimer.Start();
                if (!IsVisible && !_sm.ShouldStopRenderingAndAnalysis) ShowWithoutActivating();
            }
        }
    }

    public void SetControlCenterActive(bool open)
    {
        _sm.SetControlCenterOpen(open);
    }

    public void ApplyDynamicCore2Options(
        DynamicCoreDisplayMode mode,
        PausedMediaBehavior pausedPolicy,
        double? floatingLeftDip,
        double? floatingTopDip,
        bool floatingEdgeSnap)
    {
        _displayMode = mode;
        _sm.PausedMediaBehavior = pausedPolicy;
        _floatingLeftDip = floatingLeftDip;
        _floatingTopDip = floatingTopDip;
        _floatingEdgeSnap = floatingEdgeSnap;

        RefreshRestingChrome(DateTime.Now);
        if (_sm.CurrentState == DynamicCoreState.Idle)
            ApplyVisualState(DynamicCoreState.Idle, immediate: false);
        RepositionOnCurrentMonitor();
    }

    public void ApplyDynamicCore3Options(
        IReadOnlyList<string>? extendedSlots,
        bool clockShowSeconds,
        bool clockShowDate,
        string? wheelAction,
        string? middleClickAction,
        string? rightClickAction,
        string? doubleClickAction,
        bool gamingMoveOtherMonitor)
    {
        _extendedSlots = extendedSlots is { Count: > 0 }
            ? extendedSlots.Where(s => !string.IsNullOrWhiteSpace(s)).ToList()
            : ["Clock", "Media", "Telemetry"];
        _clockShowSeconds = clockShowSeconds;
        _clockShowDate = clockShowDate;
        _wheelAction = string.IsNullOrWhiteSpace(wheelAction) ? "Volume" : wheelAction;
        _middleClickAction = string.IsNullOrWhiteSpace(middleClickAction) ? "PlayPauseOrMute" : middleClickAction;
        _rightClickAction = string.IsNullOrWhiteSpace(rightClickAction) ? "ContextMenu" : rightClickAction;
        _doubleClickAction = string.IsNullOrWhiteSpace(doubleClickAction) ? "CommandSpace" : doubleClickAction;
        _gamingMoveOtherMonitor = gamingMoveOtherMonitor;

        RefreshRestingChrome(DateTime.Now);
        if (_sm.CurrentState == DynamicCoreState.Idle)
            ApplyVisualState(DynamicCoreState.Idle, immediate: false);
    }

    public void UpdateExtendedStripContext(
        double? cpuPercent = null,
        double? gpuPercent = null,
        TimeSpan? focusRemaining = null,
        string? focusTag = null,
        TimeSpan? timerRemaining = null,
        string? upcomingCalendarTitle = null,
        bool isMicMuted = false,
        string? fileTransferLabel = null)
    {
        _liveCpuPercent = cpuPercent;
        _liveGpuPercent = gpuPercent;
        _liveFocusRemaining = focusRemaining;
        _liveFocusTag = focusTag;
        _liveTimerRemaining = timerRemaining;
        _liveCalendarTitle = upcomingCalendarTitle;
        _liveMicMuted = isMicMuted;
        _liveFileTransferLabel = fileTransferLabel;

        // Sync Dynamic Core 3.0 contextual priority pills in StateMachine
        if (focusRemaining.HasValue && focusRemaining.Value > TimeSpan.Zero)
            _sm.SetContextPill(DynamicCoreContextKind.Pomodoro, $"{(string.IsNullOrWhiteSpace(focusTag) ? "FOCUS" : focusTag)} {(int)focusRemaining.Value.TotalMinutes:D2}:{focusRemaining.Value.Seconds:D2}");
        else
            _sm.ClearContextPill(DynamicCoreContextKind.Pomodoro);

        if (timerRemaining.HasValue && timerRemaining.Value > TimeSpan.Zero)
            _sm.SetContextPill(DynamicCoreContextKind.Timer, $"TMR {(int)timerRemaining.Value.TotalMinutes:D2}:{timerRemaining.Value.Seconds:D2}");
        else
            _sm.ClearContextPill(DynamicCoreContextKind.Timer);

        if (!string.IsNullOrWhiteSpace(upcomingCalendarTitle))
            _sm.SetContextPill(DynamicCoreContextKind.Calendar, upcomingCalendarTitle);
        else
            _sm.ClearContextPill(DynamicCoreContextKind.Calendar);

        if (isMicMuted)
            _sm.SetContextPill(DynamicCoreContextKind.Microphone, "MIC OFF");
        else
            _sm.ClearContextPill(DynamicCoreContextKind.Microphone);

        if (!string.IsNullOrWhiteSpace(fileTransferLabel))
            _sm.SetContextPill(DynamicCoreContextKind.FileTransfer, fileTransferLabel);
        else
            _sm.ClearContextPill(DynamicCoreContextKind.FileTransfer);

        RefreshRestingChrome(DateTime.Now);
        if (_sm.CurrentState == DynamicCoreState.Idle)
            ApplyVisualState(DynamicCoreState.Idle, immediate: false);
    }

    /// <summary>
    /// Updates the Dynamic Core REC / REPLAY contextual pill and inline stop/pause/save controls
    /// directly from ScreenRecorderService indicator snapshots.
    /// </summary>
    public void UpdateRecorderContext(Core.Recorder.RecordingIndicatorSnapshot? snap, bool immediate = false)
    {
        _latestRecorderSnapshot = snap;
        bool isRec = snap is { IsVisible: true, RecorderState: Core.Recorder.RecorderState.Recording or Core.Recorder.RecorderState.Paused };
        bool isReplay = !isRec && snap is { IsVisible: true, ReplayState: Core.Recorder.ReplayBufferState.Buffering or Core.Recorder.ReplayBufferState.SavingReplay };

        if (isRec && snap is not null)
        {
            bool paused = snap.RecorderState == Core.Recorder.RecorderState.Paused;
            string audioIcon = (snap.SystemAudioActive, snap.MicrophoneActive) switch
            {
                (true, true) => " 🔊🎙",
                (true, false) => " 🔊",
                (false, true) => " 🎙",
                _ => string.Empty
            };
            string prefix = paused ? (LocalizationService.Instance.IsTurkish ? "DURAK" : "PAUSE") : "REC";
            string label = $"{prefix} {(int)snap.ElapsedRecording.TotalMinutes:D2}:{snap.ElapsedRecording.Seconds:D2}{audioIcon}";
            _sm.SetContextPill(DynamicCoreContextKind.Recording, label);
            _sm.ClearContextPill(DynamicCoreContextKind.Replay);
        }
        else if (isReplay && snap is not null)
        {
            string label = snap.ReplayState == Core.Recorder.ReplayBufferState.SavingReplay
                ? (LocalizationService.Instance.IsTurkish ? "REPLAY..." : "SAVING...")
                : $"REPLAY {snap.BufferedReplayWindow.TotalSeconds:F0}s";
            _sm.ClearContextPill(DynamicCoreContextKind.Recording);
            _sm.SetContextPill(DynamicCoreContextKind.Replay, label);
        }
        else
        {
            _sm.ClearContextPill(DynamicCoreContextKind.Recording);
            _sm.ClearContextPill(DynamicCoreContextKind.Replay);
        }

        RefreshRestingChrome(DateTime.Now);
        if (_sm.CurrentState == DynamicCoreState.Idle)
            ApplyVisualState(DynamicCoreState.Idle, immediate: immediate);
    }

    private void CoreRecPauseBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        RecorderPauseResumeRequested?.Invoke();
    }

    private void CoreRecStopBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        RecorderStopRequested?.Invoke();
    }

    private void CoreReplaySaveBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ReplaySaveRequested?.Invoke();
    }

    private void CoreAmbientStopBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        AmbientStopRequested?.Invoke();
    }

    /// <summary>
    /// Displays or clears the unmistakable live Ambient Lighting active capture indicator pill on Dynamic Core.
    /// </summary>
    public void UpdateAmbientLightingContext(bool active, string? monitorLabel = null, bool immediate = false)
    {
        if (active)
        {
            string label = string.IsNullOrWhiteSpace(monitorLabel) ? "AMBIENT LIVE" : $"AMBIENT · {monitorLabel}";
            _sm.SetContextPill(DynamicCoreContextKind.AmbientLighting, label);
        }
        else
        {
            _sm.ClearContextPill(DynamicCoreContextKind.AmbientLighting);
        }

        RefreshRestingChrome(DateTime.Now);
        if (_sm.CurrentState == DynamicCoreState.Idle)
            ApplyVisualState(DynamicCoreState.Idle, immediate: immediate);
    }

    private void RestingContextPill_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_sm.HighestPriorityContext?.Kind is DynamicCoreContextKind.Recording or DynamicCoreContextKind.Replay)
        {
            e.Handled = true;
            OpenRecorderRequested?.Invoke();
        }
    }

    public void ExecuteConfiguredMouseAction(string action)
    {
        switch ((action ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "commandspace":
                _sm.CollapseManual();
                OpenCommandSpaceRequested?.Invoke();
                break;
            case "controlcenter":
                ToggleControlCenterRequested?.Invoke();
                break;
            case "settings":
                _sm.CollapseManual();
                OpenSettingsRequested?.Invoke();
                break;
            case "mute":
                VolumeMuteToggleRequested?.Invoke();
                break;
            case "playpauseormute":
                if (_middleClickPlayPause && _sm.LatestMedia.HasActiveSession)
                    MediaPlayPauseRequested?.Invoke();
                else
                    VolumeMuteToggleRequested?.Invoke();
                break;
            case "cyclemode":
                CycleDisplayMode();
                break;
        }
    }

    public DynamicCoreDisplayMode CycleDisplayMode()
    {
        _displayMode = _displayMode switch
        {
            DynamicCoreDisplayMode.Minimal => DynamicCoreDisplayMode.Classic,
            DynamicCoreDisplayMode.Classic => DynamicCoreDisplayMode.Extended,
            _ => DynamicCoreDisplayMode.Minimal
        };
        RefreshRestingChrome(DateTime.Now);
        if (_sm.CurrentState == DynamicCoreState.Idle)
            ApplyVisualState(DynamicCoreState.Idle, immediate: false);
        DisplayModeCycled?.Invoke(_displayMode);
        return _displayMode;
    }

    private void RefreshRestingChrome(DateTime now)
    {
        var activeContext = _sm.HighestPriorityContext;
        var resting = DynamicCoreLayoutResolver.ResolveRestingGeometry(
            _displayMode,
            _sm.HasActiveMediaPresentation,
            hasActiveFocus: (_liveFocusRemaining.HasValue && _liveFocusRemaining.Value > TimeSpan.Zero) || activeContext is not null,
            hasLiveTelemetry: _liveCpuPercent.HasValue,
            sizeScale: _sizeScale);

        bool showContextPill = !resting.ShowExtendedInfoStrip && activeContext is not null;
        if (showContextPill && activeContext is not null)
        {
            string pillText = activeContext.Label.Length > 18 ? activeContext.Label[..18] + "…" : activeContext.Label;
            RestingContextPillText.Text = pillText;
            RestingContextPill.Visibility = Visibility.Visible;
            RestingTrailingDots.Visibility = Visibility.Collapsed;

            bool isRec = activeContext.Kind == DynamicCoreContextKind.Recording;
            bool isReplay = activeContext.Kind == DynamicCoreContextKind.Replay;
            bool isAmbient = activeContext.Kind == DynamicCoreContextKind.AmbientLighting;
            bool isPaused = _latestRecorderSnapshot?.RecorderState == Core.Recorder.RecorderState.Paused;

            RestingContextPillDot.Visibility = (isRec || isReplay || isAmbient) ? Visibility.Visible : Visibility.Collapsed;
            CoreRecPauseBtn.Visibility = isRec ? Visibility.Visible : Visibility.Collapsed;
            CoreRecStopBtn.Visibility = isRec ? Visibility.Visible : Visibility.Collapsed;
            CoreReplaySaveBtn.Visibility = isReplay ? Visibility.Visible : Visibility.Collapsed;
            CoreAmbientStopBtn.Visibility = isAmbient ? Visibility.Visible : Visibility.Collapsed;

            if (isRec)
            {
                var dotColor = isPaused ? Color.FromRgb(255, 204, 82) : Color.FromRgb(255, 82, 82);
                RestingContextPillDot.Fill = new SolidColorBrush(dotColor);
                RestingContextPillText.Foreground = new SolidColorBrush(isPaused ? Color.FromRgb(255, 214, 110) : Color.FromRgb(255, 118, 118));
                RestingContextPill.Background = new SolidColorBrush(Color.FromArgb(44, dotColor.R, dotColor.G, dotColor.B));
                RestingContextPill.BorderBrush = new SolidColorBrush(Color.FromArgb(140, dotColor.R, dotColor.G, dotColor.B));
                CoreRecPauseBtn.Content = isPaused ? "▶" : "⏸";
                CoreRecPauseBtn.ToolTip = isPaused ? (LocalizationService.Instance.IsTurkish ? "Devam Et" : "Resume") : (LocalizationService.Instance.IsTurkish ? "Duraklat" : "Pause");
                CoreRecStopBtn.ToolTip = LocalizationService.Instance.IsTurkish ? "Kaydı Durdur" : "Stop Recording";
            }
            else if (isAmbient)
            {
                RestingContextPillDot.Fill = (Brush)FindResource("AccentBrush");
                RestingContextPillText.Foreground = (Brush)FindResource("AccentBrush");
                RestingContextPill.Background = (Brush)FindResource("AccentWashBrush");
                RestingContextPill.BorderBrush = (Brush)FindResource("AccentRimBrush");
                CoreAmbientStopBtn.ToolTip = LocalizationService.Instance.IsTurkish ? "Ortam Aydınlatmasını Durdur" : "Stop Ambient Lighting";
            }
            else if (isReplay)
            {
                RestingContextPillDot.Fill = (Brush)FindResource("AccentBrush");
                RestingContextPillText.Foreground = (Brush)FindResource("AccentBrush");
                RestingContextPill.Background = (Brush)FindResource("AccentWashBrush");
                RestingContextPill.BorderBrush = (Brush)FindResource("AccentRimBrush");
                CoreReplaySaveBtn.ToolTip = LocalizationService.Instance.IsTurkish ? "Instant Replay Kaydet" : "Save Instant Replay";
            }
            else
            {
                RestingContextPillText.Foreground = (Brush)FindResource("AccentBrush");
                RestingContextPill.Background = (Brush)FindResource("AccentWashBrush");
                RestingContextPill.BorderBrush = (Brush)FindResource("AccentRimBrush");
            }
        }
        else
        {
            RestingContextPill.Visibility = Visibility.Collapsed;
            RestingContextPillDot.Visibility = Visibility.Collapsed;
            CoreRecPauseBtn.Visibility = Visibility.Collapsed;
            CoreRecStopBtn.Visibility = Visibility.Collapsed;
            CoreReplaySaveBtn.Visibility = Visibility.Collapsed;
            CoreAmbientStopBtn.Visibility = Visibility.Collapsed;
            RestingContextPillText.Text = string.Empty;
            RestingTrailingDots.Visibility = resting.ShowTrailingDots ? Visibility.Visible : Visibility.Collapsed;
        }

        RestingSecondsBadge.Visibility = _clockShowSeconds && !resting.ShowExtendedInfoStrip ? Visibility.Visible : Visibility.Collapsed;
        RestingDateBadge.Visibility = _clockShowDate && !resting.ShowExtendedInfoStrip ? Visibility.Visible : Visibility.Collapsed;
        if (_clockShowSeconds)
            RestingSecondsBadge.Text = ":" + now.ToString("ss");
        if (_clockShowDate)
            RestingDateBadge.Text = LocalizationService.Instance.FormatShortDate(now);

        if (resting.ShowExtendedInfoStrip)
        {
            RestingClockHost.Visibility = Visibility.Collapsed;
            RestingExtendedStripText.Visibility = Visibility.Visible;
            string formatted = DynamicCoreLayoutResolver.FormatExtendedInfoStrip(
                _extendedSlots,
                _liveCpuPercent,
                _liveGpuPercent,
                _liveFocusRemaining,
                _liveFocusTag,
                _sm.LatestMedia.HasActiveSession ? _sm.LatestMedia.Title : null,
                clockNow: now,
                showSeconds: _clockShowSeconds,
                showDate: _clockShowDate,
                timerRemaining: _liveTimerRemaining,
                upcomingCalendarTitle: _liveCalendarTitle,
                isMicMuted: _liveMicMuted,
                fileTransferLabel: _liveFileTransferLabel);
            if (!string.Equals(formatted, _lastExtendedStripFormatted, StringComparison.Ordinal))
            {
                _lastExtendedStripFormatted = formatted;
                RestingExtendedStripText.Text = formatted;
            }
        }
        else
        {
            RestingExtendedStripText.Visibility = Visibility.Collapsed;
            RestingClockHost.Visibility = Visibility.Visible;
        }
    }

    public void SetGamingProfileSuppressed(bool suppressed)
    {
        _sm.SetGamingProfileSuppressed(_gameMode && suppressed);
    }

    public void UpdateCurrentLyricLine(string? line, bool showInCore = true)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => UpdateCurrentLyricLine(line, showInCore));
            return;
        }

        string clean = showInCore && !string.IsNullOrWhiteSpace(line) ? line.Trim() : string.Empty;
        bool visible = !string.IsNullOrEmpty(clean);

        MusicExpandedLyricText.Text = clean;
        MusicExpandedLyricText.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

        MusicCompactLyricText.Text = clean;
        MusicCompactLyricText.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LyricsOverlayButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        LyricsOverlayRequested?.Invoke();
    }

    public void ShowOperationNotification(
        string message,
        CoreNotificationKind kind = CoreNotificationKind.General,
        CoreNotificationPriority priority = CoreNotificationPriority.Normal)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        ShowRichNotification(new CoreNotificationItem(message, kind, priority, _sm.NotificationDurationMs));
    }

    /// <summary>
    /// Dynamic Core 3.0 rich notification entry point supporting subtitle, optional safe interactive
    /// action button (`ik4rus://`), progress strip, non-lossy priority preemption, and hover-to-pause.
    /// </summary>
    public void ShowRichNotification(CoreNotificationItem item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Message)) return;

        // Non-overlapping priority queue: lower/equal priority queues behind active notification;
        // higher priority preempts cleanly while re-queueing the interrupted notification so nothing is silently lost.
        if (_sm.CurrentState == DynamicCoreState.Notification)
        {
            if (item.Priority <= _activeNotificationPriority)
            {
                _notificationQueue.Enqueue(item);
                return;
            }
            if (_activeNotificationItem is not null)
            {
                _notificationQueue.RequeueInterrupted(_activeNotificationItem);
            }
        }

        DisplayNotificationNow(item);
    }

    public bool TriggerActiveNotificationAction()
    {
        var active = _activeNotificationItem;
        if (active is null || !active.HasSafeAction) return false;
        string uri = active.ActionUri!.Trim();
        DismissCurrentNotification();
        NotificationActionRequested?.Invoke(uri);
        return true;
    }

    public void DismissCurrentNotification()
    {
        _transientTimer.Stop();
        if (_notificationQueue.TryDequeue(out var next) && next is not null)
        {
            DisplayNotificationNow(next);
            return;
        }
        _activeNotificationItem = null;
        _activeNotificationPriority = CoreNotificationPriority.Low;
        _sm.DismissActiveNotification();
    }

    private void NotificationActionButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        TriggerActiveNotificationAction();
    }

    private void NotificationDismissButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        DismissCurrentNotification();
    }

    private void DisplayNotificationNow(CoreNotificationItem item)
    {
        _activeNotificationItem = item;
        _activeNotificationPriority = item.Priority;
        NotificationCheckBadge.Visibility = Visibility.Visible;
        NotificationArtBadge.Visibility = Visibility.Collapsed;
        NotificationText.Text = item.Message;

        if (!string.IsNullOrWhiteSpace(item.Subtitle))
        {
            NotificationSubText.Text = item.Subtitle;
            NotificationSubText.Visibility = Visibility.Visible;
        }
        else
        {
            NotificationSubText.Text = string.Empty;
            NotificationSubText.Visibility = Visibility.Collapsed;
        }

        if (item.HasSafeAction)
        {
            NotificationActionButton.Content = item.ActionLabel;
            NotificationActionButton.Visibility = Visibility.Visible;
            NotificationDismissButton.Visibility = Visibility.Visible;
        }
        else
        {
            NotificationActionButton.Visibility = Visibility.Collapsed;
            NotificationDismissButton.Visibility = item.Priority >= CoreNotificationPriority.High
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        if (item.ClampedProgress is double ratio)
        {
            NotificationProgressTrack.Visibility = Visibility.Visible;
            double trackW = NotificationProgressTrack.ActualWidth > 20 ? NotificationProgressTrack.ActualWidth : 240.0;
            NotificationProgressFill.Width = Math.Round(trackW * ratio);
        }
        else
        {
            NotificationProgressTrack.Visibility = Visibility.Collapsed;
            NotificationProgressFill.Width = 0;
        }

        int durMs = Math.Clamp(item.DurationMs > 0 ? item.DurationMs : _sm.NotificationDurationMs, 1000, 6000);
        if (_sm.CurrentState == DynamicCoreState.Notification)
        {
            _scheduledTransientGen = _sm.TransientTimerGeneration;
            _transientTimer.Stop();
            _transientTimer.Interval = TimeSpan.FromMilliseconds(durMs);
            if (!_sm.IsNotificationAutoDismissPaused)
                _transientTimer.Start();
            ApplyVisualState(DynamicCoreState.Notification, immediate: false);
        }
        else
        {
            _sm.TriggerNotification(durMs, item.Kind.ToString());
        }
    }

    public void TransitionTo(DynamicCoreState target, bool immediate = false)
    {
        switch (target)
        {
            case DynamicCoreState.Idle:
                _sm.CollapseManual();
                _sm.SetControlCenterOpen(false);
                _sm.OnPointerLeave();
                break;
            case DynamicCoreState.Hover:
                _sm.OnPointerEnter();
                break;
            case DynamicCoreState.Expanded:
            case DynamicCoreState.MusicExpanded:
                _sm.ExpandManual();
                break;
            case DynamicCoreState.ControlCenter:
                _sm.SetControlCenterOpen(true);
                break;
            case DynamicCoreState.UserHidden:
                _sm.SetUserHidden(true);
                break;
            default:
                _sm.ForceStateForCapture(target);
                ApplyVisualState(target, immediate);
                return;
        }

        if (immediate)
        {
            ApplyVisualState(_sm.CurrentState, immediate: true);
        }
    }

    /// <summary>
    /// Deterministic offscreen setup for RenderTargetBitmap visual captures (never touches user desktop).
    /// </summary>
    public void PrepareForCapture(
        DynamicCoreState state,
        DateTime fixedTime,
        MonitorInfoModel monitor,
        string hotkeyLabel,
        string? notificationMessage = null,
        string? notificationSubtitle = null,
        MediaPlaybackSnapshot? mockMedia = null,
        int volumePercent = 64,
        bool isMuted = false,
        VisualizerRenderMode? visualizerMode = null,
        float[]? syntheticBands = null,
        float[]? syntheticWave = null)
    {
        _currentMonitor = monitor;
        ExpandedMonitorLabel.Text = monitor.ShortDisplayName;
        ExpandedHotkeyHint.Text = hotkeyLabel;
        UpdateClockDisplay(fixedTime);

        if (visualizerMode.HasValue)
        {
            CompactVisualizer.Mode = visualizerMode.Value;
            ExpandedVisualizer.Mode = visualizerMode.Value;
        }

        if (mockMedia is not null)
        {
            BindMediaElements(mockMedia);
            _sm.OnMediaUpdated(mockMedia, allowTrackChangeToast: false);
            // Cancel cover crossfade animation so offscreen RenderTargetBitmap renders artwork at full opacity immediately
            MusicCompactArtImage.BeginAnimation(OpacityProperty, null);
            MusicCompactArtImage.Opacity = 1.0;
            MusicHoverArtImage.BeginAnimation(OpacityProperty, null);
            MusicHoverArtImage.Opacity = 1.0;
            MusicExpandedArtFront.BeginAnimation(OpacityProperty, null);
            MusicExpandedArtFront.Opacity = 1.0;
        }

        UpdateVolumeDisplay(volumePercent, isMuted, showTransientOsd: false);
        VolumeOsdFill.Width = isMuted ? 0 : Math.Round(138.0 * (Math.Clamp(volumePercent, 0, 100) / 100.0));

        if (!string.IsNullOrEmpty(notificationMessage))
        {
            NotificationText.Text = notificationMessage;
            if (!string.IsNullOrEmpty(notificationSubtitle))
            {
                NotificationCheckBadge.Visibility = Visibility.Collapsed;
                NotificationArtBadge.Visibility = Visibility.Visible;
                NotificationArtImage.Source = mockMedia?.AlbumArt;
                NotificationSubText.Text = notificationSubtitle;
                NotificationSubText.Visibility = Visibility.Visible;
            }
            else
            {
                NotificationCheckBadge.Visibility = Visibility.Visible;
                NotificationArtBadge.Visibility = Visibility.Collapsed;
                NotificationSubText.Visibility = Visibility.Collapsed;
            }
        }

        if (state == DynamicCoreState.Expanded)
        {
            ReloadExpandedFavorites(syncIcons: true);
        }

        if (syntheticBands is not null || syntheticWave is not null)
        {
            var bands = syntheticBands ?? [];
            var wave = syntheticWave ?? [];
            CompactVisualizer.UpdateFrame(bands, wave, isSilent: false);
            ExpandedVisualizer.UpdateFrame(bands, wave, isSilent: false);
        }

        _sm.ForceStateForCapture(state);
        ApplyVisualState(state, immediate: true);

        if (state == DynamicCoreState.MusicExpanded && mockMedia is { HasDuration: true })
        {
            double ratio = mockMedia.GetProgressRatio(DateTime.UtcNow);
            MusicProgressFill.Width = Math.Round(340.0 * ratio);
        }

        CoreCapsule.Opacity = _panelOpacity;
        CoreCapsule.RenderTransform = Transform.Identity;
    }

    private void OnTrackChangeToastRequested(string title, string? artist)
    {
        if (_isClosingOrClosed || Dispatcher.HasShutdownStarted) return;
        _activeNotificationItem = null;
        NotificationCheckBadge.Visibility = Visibility.Collapsed;
        NotificationArtBadge.Visibility = Visibility.Visible;
        NotificationActionButton.Visibility = Visibility.Collapsed;
        NotificationDismissButton.Visibility = Visibility.Collapsed;
        NotificationProgressTrack.Visibility = Visibility.Collapsed;
        NotificationArtImage.Source = _sm.LatestMedia.AlbumArt;
        NotificationText.Text = title;
        if (!string.IsNullOrWhiteSpace(artist))
        {
            NotificationSubText.Text = artist;
            NotificationSubText.Visibility = Visibility.Visible;
        }
        else
        {
            NotificationSubText.Visibility = Visibility.Collapsed;
        }
    }

    private void OnStateMachineChanged(DynamicCoreTransitionEvent ev)
    {
        if (_isClosingOrClosed || Dispatcher.HasShutdownStarted) return;

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnStateMachineChanged(ev));
            return;
        }

        if (ev.AutoRevertMs.HasValue && ev.NewState is DynamicCoreState.Volume or DynamicCoreState.Notification)
        {
            _scheduledTransientGen = _sm.TransientTimerGeneration;
            _transientTimer.Stop();
            _transientTimer.Interval = TimeSpan.FromMilliseconds(ev.AutoRevertMs.Value);
            _transientTimer.Start();
        }
        else if (ev.NewState is not (DynamicCoreState.Volume or DynamicCoreState.Notification))
        {
            _transientTimer.Stop();
        }

        bool suppressed = _sm.ShouldStopRenderingAndAnalysis;
        RenderingSuppressionChanged?.Invoke(suppressed);

        if (suppressed)
        {
            CompactVisualizer.SetQuiet();
            ExpandedVisualizer.SetQuiet();
            Hide();
            return;
        }

        if (!IsVisible)
        {
            ShowWithoutActivating();
        }

        ApplyVisualState(ev.NewState, immediate: false);
    }

    private void ApplyVisualState(DynamicCoreState target, bool immediate)
    {
        if (_isClosingOrClosed || Dispatcher.HasShutdownStarted) return;
        if (_morphInProgress && !immediate)
            _interruptedTransitionCount++;
        _morphInProgress = !immediate;
        int gen = ++_morphGeneration;

        bool needsFocus = target is DynamicCoreState.Expanded or DynamicCoreState.MusicExpanded;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: !needsFocus);
            if (needsFocus) Activate();
        }

        if (target == DynamicCoreState.Expanded)
        {
            ReloadExpandedFavorites(syncIcons: false);
        }
        else if (target == DynamicCoreState.MusicExpanded)
        {
            UpdateTimelineReadout(DateTime.UtcNow);
        }

        double targetW;
        double targetH;
        double targetRadius;
        int morphMs;
        bool useSpring = false;

        switch (target)
        {
            case DynamicCoreState.Hover:
                targetW = HoverWidth;
                targetH = HoverHeight;
                targetRadius = 16;
                morphMs = DesignTokens.HoverMs + 80;
                break;

            case DynamicCoreState.Expanded:
                targetW = ExpandedWidth;
                targetH = _quickControls.Count > 0 ? ExpandedWithControlsHeight : ExpandedHeight;
                targetRadius = 20;
                morphMs = DesignTokens.CoreMorphMs;
                useSpring = true;
                break;

            case DynamicCoreState.MusicCompact:
                targetW = _musicCompactWidth;
                targetH = MusicCompactHeight;
                targetRadius = 17;
                morphMs = DesignTokens.CoreMorphMs - 30;
                break;

            case DynamicCoreState.MusicHover:
                targetW = MusicHoverWidth;
                targetH = MusicHoverHeight;
                targetRadius = 18;
                morphMs = DesignTokens.HoverMs + 90;
                break;

            case DynamicCoreState.MusicExpanded:
                targetW = _musicExpandedWidth;
                targetH = MusicExpandedHeight;
                targetRadius = 22;
                morphMs = DesignTokens.CoreMorphMs + 20;
                useSpring = true;
                break;

            case DynamicCoreState.Volume:
                targetW = VolumeWidth;
                targetH = VolumeHeight;
                targetRadius = 16;
                morphMs = 200;
                useSpring = false;
                break;

            case DynamicCoreState.ControlCenter:
                targetW = ControlCenterAnchorWidth;
                targetH = ControlCenterAnchorHeight;
                targetRadius = 15;
                morphMs = 220;
                break;

            case DynamicCoreState.Notification:
                double textWidth = Math.Max(
                    MeasureTextWidth(NotificationText.Text ?? string.Empty, 12.5, FontWeights.Medium),
                    NotificationSubText.Visibility == Visibility.Visible
                        ? MeasureTextWidth(NotificationSubText.Text ?? string.Empty, 10.5, FontWeights.Normal)
                        : 0);
                double actionExtra = NotificationActionButton.Visibility == Visibility.Visible
                    ? MeasureTextWidth(NotificationActionButton.Content?.ToString() ?? string.Empty, 10.5, FontWeights.SemiBold) + 46.0
                    : (NotificationDismissButton.Visibility == Visibility.Visible ? 26.0 : 0.0);
                targetW = Math.Clamp(textWidth + 78.0 + actionExtra, NotifMinWidth, NotifMaxWidth);
                targetH = (NotificationSubText.Visibility == Visibility.Visible ? 46.0 : NotifHeight) +
                          (NotificationProgressTrack.Visibility == Visibility.Visible ? 6.0 : 0.0);
                targetRadius = 17;
                morphMs = DesignTokens.CoreMorphMs - 40;
                useSpring = false;
                break;

            default:
                var resting = DynamicCoreLayoutResolver.ResolveRestingGeometry(
                    _displayMode,
                    _sm.HasActiveMediaPresentation,
                    hasActiveFocus: (_liveFocusRemaining.HasValue && _liveFocusRemaining.Value > TimeSpan.Zero) || _sm.HighestPriorityContext is not null,
                    hasLiveTelemetry: _liveCpuPercent.HasValue,
                    sizeScale: _sizeScale);
                double extraDateW = _clockShowDate && !resting.ShowExtendedInfoStrip ? 64.0 : 0.0;
                double extraSecW = _clockShowSeconds && !resting.ShowExtendedInfoStrip ? 26.0 : 0.0;
                double extraRecControlsW = CoreRecStopBtn.Visibility == Visibility.Visible ? 58.0
                    : CoreReplaySaveBtn.Visibility == Visibility.Visible ? 34.0
                    : CoreAmbientStopBtn.Visibility == Visibility.Visible ? 30.0 : 0.0;
                double extraPillW = !resting.ShowExtendedInfoStrip && _sm.HighestPriorityContext is not null
                    ? Math.Clamp(RestingContextPillText.Text.Length * 7.4 + 44.0 + extraRecControlsW, 84.0, 232.0)
                    : 0.0;
                targetW = resting.WidthDip + extraDateW + extraSecW + extraPillW;
                targetH = resting.HeightDip;
                targetRadius = _displayMode == DynamicCoreDisplayMode.Minimal ? 14 : 15;
                morphMs = DesignTokens.CoreMorphMs - 50;
                break;
        }

        bool elevatedLight = target is DynamicCoreState.Hover or DynamicCoreState.Expanded
            or DynamicCoreState.MusicHover or DynamicCoreState.MusicExpanded or DynamicCoreState.ControlCenter;

        CoreCapsule.Background = (Brush)FindResource(elevatedLight ? "CoreCapsuleHoverBrush" : "CoreCapsuleBrush");
        CoreCapsule.BorderBrush = ResolveCapsuleBorderBrush(target, elevatedLight);
        CoreCapsule.CornerRadius = new CornerRadius(targetRadius);

        double accentSheenOpacity = target is DynamicCoreState.Notification or DynamicCoreState.ControlCenter ? 0.95
            : target is DynamicCoreState.MusicCompact or DynamicCoreState.MusicHover or DynamicCoreState.MusicExpanded ? 0.55
            : 0.0;

        UpdateAccentSheenBrush(target);

        double desiredWinW = Math.Clamp(Math.Ceiling(targetW + 44.0), 252.0, 560.0);
        double desiredWinH = Math.Clamp(Math.Ceiling(targetH + _topOffsetDip + 28.0), 76.0, 360.0);

        if (immediate)
        {
            _surfaceShrinkTimer.Stop();
            ApplyDynamicWindowBounds(desiredWinW, desiredWinH);
            CoreCapsule.BeginAnimation(WidthProperty, null);
            CoreCapsule.BeginAnimation(HeightProperty, null);
            CoreCapsule.Width = targetW;
            CoreCapsule.Height = targetH;
            TopSpecularSheen.Opacity = elevatedLight ? 0.9 : 0.55;
            AccentSpecularSheen.Opacity = accentSheenOpacity;
            SetLayerVisibilityImmediate(target);
            return;
        }

        // Expand layered HWND immediately before morphing up; defer shrinking until collapse completes (zero clipping, ~80% less Idle transparent backing surface)
        if (desiredWinW > Width || desiredWinH > Height)
        {
            _surfaceShrinkTimer.Stop();
            ApplyDynamicWindowBounds(Math.Max(Width, desiredWinW), Math.Max(Height, desiredWinH));
        }
        if (desiredWinW < Width || desiredWinH < Height)
        {
            _pendingSurfaceW = desiredWinW;
            _pendingSurfaceH = desiredWinH;
            _surfaceShrinkTimer.Stop();
            _surfaceShrinkTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(140, morphMs + 60));
            _surfaceShrinkTimer.Start();
        }

        MotionEngine.AnimateDimension(CoreCapsule, WidthProperty, targetW, morphMs, useSpring);
        MotionEngine.AnimateDimension(CoreCapsule, HeightProperty, targetH, morphMs, useSpring);
        MotionEngine.AnimateOpacity(TopSpecularSheen, elevatedLight ? 0.9 : 0.55, DesignTokens.HoverMs);
        MotionEngine.AnimateOpacity(AccentSpecularSheen, accentSheenOpacity, DesignTokens.ContentMs);

        CrossfadeLayers(target, gen);
    }

    private void ApplyDynamicWindowBounds(double targetWinW, double targetWinH)
    {
        if (Math.Abs(Width - targetWinW) < 1.0 && Math.Abs(Height - targetWinH) < 1.0)
            return;
        Width = targetWinW;
        Height = targetWinH;
        RepositionOnCurrentMonitor();
    }

    private Brush ResolveCapsuleBorderBrush(DynamicCoreState state, bool elevatedLight)
    {
        if (_useAlbumDominantColor &&
            state is DynamicCoreState.MusicCompact or DynamicCoreState.MusicHover or DynamicCoreState.MusicExpanded &&
            _sm.LatestMedia.DominantAccentColor is Color dom)
        {
            if (_cachedRimBrush is not null && _cachedRimColor == dom)
                return _cachedRimBrush;

            var grad = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1)
            };
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(0x5A, dom.R, dom.G, dom.B), 0.0));
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(0x24, dom.R, dom.G, dom.B), 0.42));
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF), 1.0));
            grad.Freeze();
            _cachedRimColor = dom;
            _cachedRimBrush = grad;
            return grad;
        }

        return (Brush)FindResource(elevatedLight ? "SpecularBorderHoverBrush" : "SpecularBorderBrush");
    }

    private void UpdateAccentSheenBrush(DynamicCoreState state)
    {
        Color tint = GetEffectiveMediaAccentColor(state);
        if (_cachedSheenColor == tint) return;
        _cachedSheenColor = tint;

        var grad = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5)
        };
        grad.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, tint.R, tint.G, tint.B), 0.0));
        grad.GradientStops.Add(new GradientStop(Color.FromArgb(0x42, tint.R, tint.G, tint.B), 0.32));
        grad.GradientStops.Add(new GradientStop(Color.FromArgb(0x60, tint.R, tint.G, tint.B), 0.5));
        grad.GradientStops.Add(new GradientStop(Color.FromArgb(0x42, tint.R, tint.G, tint.B), 0.68));
        grad.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, tint.R, tint.G, tint.B), 1.0));
        grad.Freeze();
        AccentSpecularSheen.Background = grad;

        var glowBrush = new RadialGradientBrush(
            Color.FromArgb(0x66, tint.R, tint.G, tint.B),
            Color.FromArgb(0x00, tint.R, tint.G, tint.B));
        glowBrush.Freeze();
        MusicArtAmbientGlow.Background = glowBrush;

        var vizBrush = new SolidColorBrush(tint);
        vizBrush.Freeze();
        CompactVisualizer.AccentBrush = vizBrush;
        ExpandedVisualizer.AccentBrush = vizBrush;
        MusicProgressFill.Background = vizBrush;
    }

    private Color GetEffectiveMediaAccentColor(DynamicCoreState state)
    {
        if (_useAlbumDominantColor &&
            state is DynamicCoreState.MusicCompact or DynamicCoreState.MusicHover or DynamicCoreState.MusicExpanded &&
            _sm.LatestMedia.DominantAccentColor is Color dom)
        {
            return dom;
        }
        return (Color)(TryFindResource("ColorAccent") ?? DesignTokens.AccentColor);
    }

    private void BindMediaElements(MediaPlaybackSnapshot snap)
    {
        if (!snap.HasActiveSession)
        {
            MusicCompactArtBack.Source = null;
            MusicCompactArtImage.Source = null;
            MusicHoverArtBack.Source = null;
            MusicHoverArtImage.Source = null;
            MusicExpandedArtBack.Source = null;
            MusicExpandedArtFront.Source = null;
            _lastExpandedArtHash = string.Empty;
            return;
        }

        var loc = LocalizationService.Instance;
        string title = string.IsNullOrWhiteSpace(snap.Title) ? snap.SourceDisplayName : snap.Title;
        string artist = string.IsNullOrWhiteSpace(snap.Artist) ? snap.SourceDisplayName : snap.Artist;

        MusicCompactTitleText.Text = title;
        MusicCompactTitleText.ToolTip = title;
        MusicHoverTitleText.Text = title;
        MusicHoverArtistText.Text = artist;
        MusicExpandedTitleText.Text = title;
        MusicExpandedTitleText.ToolTip = title;
        MusicExpandedArtistText.Text = artist;
        MusicExpandedArtistText.ToolTip = artist;
        string pinnedPrefix = snap.IsSourcePinned ? "📌 " : string.Empty;
        MusicExpandedSourceText.Text = snap.AvailableSources.Count > 1
            ? $"{pinnedPrefix}{snap.SourceDisplayName} ({snap.AvailableSources.Count})"
            : $"{pinnedPrefix}{snap.SourceDisplayName}";
        MusicSourceButton.IsEnabled = snap.AvailableSources.Count > 1;
        MusicPinSourceButton.Visibility = Visibility.Visible;
        MusicPinSourceText.Opacity = snap.IsSourcePinned ? 1.0 : 0.45;
        MusicPinSourceText.Foreground = (Brush)FindResource(snap.IsSourcePinned ? "AccentBrush" : "SecondaryBrush");
        MusicPinSourceButton.ToolTip = snap.IsSourcePinned
            ? (loc.IsTurkish ? "Kaynak sabitlendi — otomatik seçime dönmek için tıklayın" : "Source pinned — click to unpin")
            : (loc.IsTurkish ? "Aktif medya kaynağını sabitle" : "Pin active media source");

        // Smooth cover crossfade across Compact, Hover, and Expanded views when album art changes
        string newHash = snap.AlbumArtHash ?? string.Empty;
        if (!string.Equals(newHash, _lastExpandedArtHash, StringComparison.Ordinal))
        {
            _lastExpandedArtHash = newHash;
            MusicCompactArtBack.Source = MusicCompactArtImage.Source;
            MusicCompactArtImage.Source = snap.AlbumArt;
            MusicHoverArtBack.Source = MusicHoverArtImage.Source;
            MusicHoverArtImage.Source = snap.AlbumArt;
            MusicExpandedArtBack.Source = MusicExpandedArtFront.Source;
            MusicExpandedArtFront.Source = snap.AlbumArt;
            if (snap.AlbumArt is not null && !MotionEngine.IsReducedMotionActive)
            {
                MusicCompactArtImage.Opacity = 0.0;
                MusicHoverArtImage.Opacity = 0.0;
                MusicExpandedArtFront.Opacity = 0.0;
                MotionEngine.AnimateOpacity(MusicCompactArtImage, 1.0, 220);
                MotionEngine.AnimateOpacity(MusicHoverArtImage, 1.0, 220);
                MotionEngine.AnimateOpacity(MusicExpandedArtFront, 1.0, 240);
            }
            else
            {
                MusicCompactArtImage.Opacity = 1.0;
                MusicHoverArtImage.Opacity = 1.0;
                MusicExpandedArtFront.Opacity = 1.0;
            }
        }

        // Play / Pause icon & honest unsupported-control hiding
        var playPauseGeo = (Geometry)FindResource(snap.IsPlaying ? "IconPause" : "IconPlay");
        MusicHoverPlayIcon.Data = playPauseGeo;
        MusicExpandedPlayIcon.Data = playPauseGeo;

        Visibility playVis = snap.SupportsAnyPlayPause ? Visibility.Visible : Visibility.Collapsed;
        Visibility prevVis = snap.CanPrevious ? Visibility.Visible : Visibility.Collapsed;
        Visibility nextVis = snap.CanNext ? Visibility.Visible : Visibility.Collapsed;

        MusicHoverPlayBtn.Visibility = playVis;
        MusicHoverPrevBtn.Visibility = prevVis;
        MusicHoverNextBtn.Visibility = nextVis;

        MusicExpandedPlayBtn.Visibility = playVis;
        MusicExpandedPrevBtn.Visibility = prevVis;
        MusicExpandedNextBtn.Visibility = nextVis;

        MusicProgressRow.Visibility = snap.HasDuration ? Visibility.Visible : Visibility.Collapsed;
        MusicSeekBarHost.Cursor = snap.CanSeek ? Cursors.Hand : Cursors.Arrow;
        MusicSourceLiveDot.Opacity = snap.IsPlaying ? 1.0 : 0.35;

        UpdateTimelineReadout(DateTime.UtcNow);
        UpdateAccentSheenBrush(_sm.CurrentState);
    }

    private void UpdateTimelineReadout(DateTime utcNow)
    {
        var snap = _sm.LatestMedia;
        if (!snap.HasActiveSession || !snap.HasDuration) return;

        TimeSpan pos = snap.GetEstimatedPosition(utcNow);
        TimeSpan rem = snap.Duration > pos ? snap.Duration - pos : TimeSpan.Zero;
        MusicElapsedText.Text = FormatDuration(pos);
        MusicRemainingText.Text = "-" + FormatDuration(rem);

        double barW = MusicSeekBarHost.ActualWidth;
        if (barW > 10)
        {
            double ratio = Math.Clamp(pos.TotalSeconds / Math.Max(0.1, snap.Duration.TotalSeconds), 0.0, 1.0);
            MusicProgressFill.Width = Math.Round(barW * ratio);
        }
    }

    private static string FormatDuration(TimeSpan ts)
    {
        if (ts.TotalHours >= 1.0) return $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}";
        return $"{(int)ts.TotalMinutes}:{ts.Seconds:00}";
    }

    private (UIElement Element, DynamicCoreState Key)[] GetAllLayers() =>
    [
        (RestingLayer, DynamicCoreState.Idle),
        (HoverLayer, DynamicCoreState.Hover),
        (MusicCompactLayer, DynamicCoreState.MusicCompact),
        (MusicHoverLayer, DynamicCoreState.MusicHover),
        (MusicExpandedLayer, DynamicCoreState.MusicExpanded),
        (VolumeLayer, DynamicCoreState.Volume),
        (NotificationLayer, DynamicCoreState.Notification),
        (ControlCenterAnchorLayer, DynamicCoreState.ControlCenter),
        (ExpandedLayer, DynamicCoreState.Expanded)
    ];

    private void SetLayerVisibilityImmediate(DynamicCoreState state)
    {
        _morphInProgress = false;
        foreach (var (el, key) in GetAllLayers())
        {
            el.BeginAnimation(OpacityProperty, null);
            bool active = key == state;
            el.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            el.Opacity = active ? 1.0 : 0.0;
            el.IsHitTestVisible = active;
        }
    }

    private void CrossfadeLayers(DynamicCoreState active, int generation)
    {
        foreach (var (el, key) in GetAllLayers())
        {
            if (key == active)
            {
                el.Visibility = Visibility.Visible;
                el.IsHitTestVisible = true;
                MotionEngine.AnimateOpacity(el, 1.0, DesignTokens.ContentMs, () =>
                {
                    if (_morphGeneration == generation)
                        _morphInProgress = false;
                });
            }
            else if (el.Visibility == Visibility.Visible)
            {
                // Disable hit-testing immediately on outgoing layers so rapid interruptions never intercept clicks
                el.IsHitTestVisible = false;
                if (el.Opacity <= 0.02)
                {
                    el.BeginAnimation(OpacityProperty, null);
                    el.Opacity = 0.0;
                    el.Visibility = Visibility.Collapsed;
                }
                else
                {
                    MotionEngine.AnimateOpacity(el, 0.0, 110, () =>
                    {
                        // Collapse ANY layer that is no longer the current active state (fixes rapid A->B->C stale-visible leak!)
                        if (_sm.CurrentState != key)
                        {
                            el.Visibility = Visibility.Collapsed;
                        }
                    });
                }
            }
        }
    }

    private void ReloadExpandedFavorites(bool syncIcons)
    {
        _expandedFavorites.Clear();
        if (_searchEngine is null)
        {
            ExpandedFavEmptyText.Visibility = Visibility.Visible;
            return;
        }

        var favs = _searchEngine.GetFavorites(maxCount: 6, loadIconsSync: syncIcons);
        foreach (var f in favs)
        {
            _expandedFavorites.Add(f);
            if (!syncIcons && f.Kind == LaunchItemKind.App && f.AppIcon is null)
            {
                _ = LoadCoreFavoriteIconAsync(f);
            }
        }

        ExpandedFavEmptyText.Visibility = _expandedFavorites.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task LoadCoreFavoriteIconAsync(LaunchItem item)
    {
        try
        {
            var img = await IconExtractor.GetIconAsync(item.Target, 64);
            if (img is not null)
            {
                await Dispatcher.InvokeAsync(() => item.AppIcon = img, DispatcherPriority.Background);
            }
        }
        catch { }
    }

    private void Tick()
    {
        if (_isClosingOrClosed || Dispatcher.HasShutdownStarted) return;
        var now = DateTime.Now;
        UpdateClockDisplay(now);

        if (_sm.CurrentState == DynamicCoreState.MusicExpanded)
        {
            UpdateTimelineReadout(DateTime.UtcNow);
        }

        if (_sm.IsUserHidden) return;

        if (string.Equals(_placementMode, "Cursor", StringComparison.OrdinalIgnoreCase) &&
            _sm.CurrentState is DynamicCoreState.Idle or DynamicCoreState.MusicCompact)
        {
            RefreshMonitorAndPosition();
        }

        if (_currentMonitor is not null)
        {
            bool isFs = _focusGuard.IsFullscreenActiveOnMonitor(_currentMonitor);
            if (isFs && _gamingMoveOtherMonitor)
            {
                var other = _monitorService.GetMonitors().FirstOrDefault(m =>
                    !string.Equals(m.DeviceName, _currentMonitor.DeviceName, StringComparison.OrdinalIgnoreCase) &&
                    !_focusGuard.IsFullscreenActiveOnMonitor(m));
                if (other is not null)
                {
                    _preFullscreenMonitor ??= _currentMonitor;
                    MoveToMonitor(other);
                    _sm.SetFullscreenActive(false);
                    return;
                }
            }
            else if (!isFs && _preFullscreenMonitor is not null && !_focusGuard.IsFullscreenActiveOnMonitor(_preFullscreenMonitor))
            {
                var restore = _preFullscreenMonitor;
                _preFullscreenMonitor = null;
                MoveToMonitor(restore);
            }
            _sm.SetFullscreenActive(isFs);
        }
    }

    private void UpdateClockDisplay(DateTime now)
    {
        string hm = now.ToString("HH:mm");
        if (hm != _lastTimeDisplay)
        {
            _lastTimeDisplay = hm;
            RestingClockMatrix.Text = hm;
            HoverClockMatrix.Text = hm;
            ExpandedClockMatrix.Text = hm;
            MusicCompactClockText.Text = hm;
            MusicExpandedClockText.Text = hm;
        }

        _colonPulse = !_colonPulse;
        var accentBrush = (Brush)FindResource("AccentBrush");
        var mutedBrush = (Brush)FindResource("MutedAccentBrush");
        var colonBrush = _colonPulse ? accentBrush : mutedBrush;
        RestingClockMatrix.ColonBrush = colonBrush;
        HoverClockMatrix.ColonBrush = colonBrush;
        ExpandedClockMatrix.ColonBrush = colonBrush;

        ExpandedSecondsText.Text = now.ToString("ss");
        HoverDateText.Text = LocalizationService.Instance.FormatShortDate(now);
        ExpandedDateText.Text = LocalizationService.Instance.FormatFullDate(now);
        RefreshRestingChrome(now);
    }

    private void RepositionOnCurrentMonitor()
    {
        if (_currentMonitor is null) return;

        int winPxWidth = (int)Math.Round(Width * _currentMonitor.ScaleX);
        int winPxHeight = (int)Math.Round(Height * _currentMonitor.ScaleY);
        int targetX;
        int targetY;

        if (_displayMode == DynamicCoreDisplayMode.Floating && _floatingLeftDip.HasValue && _floatingTopDip.HasValue)
        {
            var snapped = DynamicCoreLayoutResolver.ResolveFloatingPosition(
                _currentMonitor,
                _floatingLeftDip.Value,
                _floatingTopDip.Value,
                Width,
                Height,
                _floatingEdgeSnap);
            targetX = (int)Math.Round(snapped.LeftDip * _currentMonitor.ScaleX);
            targetY = (int)Math.Round(snapped.TopDip * _currentMonitor.ScaleY);
        }
        else
        {
            targetX = _horizontalAnchor.ToLowerInvariant() switch
            {
                "topleft" => _currentMonitor.WorkLeft,
                "topright" => _currentMonitor.WorkLeft + Math.Max(0, _currentMonitor.WorkWidth - winPxWidth),
                _ => _currentMonitor.WorkLeft + (_currentMonitor.WorkWidth - winPxWidth) / 2
            };
            targetY = _currentMonitor.WorkTop;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.MoveWindowPhysicalPixels(hwnd, targetX, targetY, winPxWidth, winPxHeight, resize: true, activate: false);
        }
        else
        {
            Left = Math.Round(targetX / _currentMonitor.ScaleX);
            Top = Math.Round(targetY / _currentMonitor.ScaleY);
        }
    }

    private void ShowWithoutActivating()
    {
        if (_isClosingOrClosed || Dispatcher.HasShutdownStarted) return;
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
            RepositionOnCurrentMonitor();
            MotionEngine.AnimateOpacity(this, 1.0, DesignTokens.ContentMs);
        }
    }

    private static string FormatShortcutClean(string raw) =>
        raw.Replace("ALT", "Alt")
           .Replace("CTRL", "Ctrl")
           .Replace("CONTROL", "Ctrl")
           .Replace("SHIFT", "Shift")
           .Replace("SPACE", "Spc");

    private double MeasureTextWidth(string text, double fontSize, FontWeight weight)
    {
        try
        {
            var ft = new FormattedText(
                text,
                LocalizationService.Instance.Culture,
                FlowDirection.LeftToRight,
                new Typeface(NotificationText.FontFamily, FontStyles.Normal, weight, FontStretches.Normal),
                fontSize,
                Brushes.White,
                1.0);
            return Math.Ceiling(ft.WidthIncludingTrailingWhitespace);
        }
        catch
        {
            return text.Length * (fontSize * 0.55);
        }
    }

    // --- Pointer, Wheel, Middle Click & Keyboard Events ---

    private void CoreCapsule_MouseEnter(object sender, MouseEventArgs e)
    {
        _hoverLeaveTimer.Stop();
        if (_autoHideAtRest)
        {
            MotionEngine.AnimateOpacity(CoreCapsule, _panelOpacity, 140);
        }

        if (_sm.CurrentState == DynamicCoreState.Notification)
        {
            _sm.OnPointerEnter();
            _transientTimer.Stop();
            return;
        }

        if (_hoverDelayMs <= 20)
        {
            _sm.OnPointerEnter();
        }
        else
        {
            _hoverEnterTimer.Stop();
            _hoverEnterTimer.Interval = TimeSpan.FromMilliseconds(_hoverDelayMs);
            _hoverEnterTimer.Start();
        }
    }

    private void CoreCapsule_MouseLeave(object sender, MouseEventArgs e)
    {
        _hoverEnterTimer.Stop();
        if (_autoHideAtRest && _sm.CurrentState is DynamicCoreState.Idle or DynamicCoreState.Hover)
        {
            MotionEngine.AnimateOpacity(CoreCapsule, 0.34, 220);
        }
        if (_sm.CurrentState == DynamicCoreState.Notification)
        {
            _sm.OnPointerLeave();
            _scheduledTransientGen = _sm.TransientTimerGeneration;
            _transientTimer.Interval = TimeSpan.FromMilliseconds(Math.Min(1400, _sm.NotificationDurationMs));
            _transientTimer.Start();
            return;
        }
        if (_sm.CurrentState is DynamicCoreState.Hover or DynamicCoreState.MusicHover)
        {
            _hoverLeaveTimer.Stop();
            _hoverLeaveTimer.Start();
        }
    }

    private void CoreCapsule_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep && FindAncestorButton(dep) is not null)
            return;

        if (_sm.CurrentState == DynamicCoreState.ControlCenter)
        {
            ToggleControlCenterRequested?.Invoke();
            return;
        }

        if (_sm.CurrentState is DynamicCoreState.Idle or DynamicCoreState.Hover
            or DynamicCoreState.MusicCompact or DynamicCoreState.MusicHover
            or DynamicCoreState.Notification or DynamicCoreState.Volume)
        {
            _sm.ExpandManual();
        }
    }

    private void CoreCapsule_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;
        e.Handled = true;
        if (string.Equals(_wheelAction, "None", StringComparison.OrdinalIgnoreCase))
            return;
        if (string.Equals(_wheelAction, "CycleMode", StringComparison.OrdinalIgnoreCase))
        {
            CycleDisplayMode();
            return;
        }
        int steps = e.Delta > 0 ? 1 : -1;
        VolumeWheelStepRequested?.Invoke(steps);
    }

    private void CoreCapsule_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (string.Equals(_rightClickAction, "ContextMenu", StringComparison.OrdinalIgnoreCase))
            return;
        e.Handled = true;
        ExecuteConfiguredMouseAction(_rightClickAction);
    }

    private void CoreCapsule_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            e.Handled = true;
            ExecuteConfiguredMouseAction(_middleClickAction);
            return;
        }

        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2 &&
            !string.Equals(_doubleClickAction, "None", StringComparison.OrdinalIgnoreCase) &&
            !(e.OriginalSource is DependencyObject dep && FindAncestorButton(dep) is not null))
        {
            e.Handled = true;
            ExecuteConfiguredMouseAction(_doubleClickAction);
            return;
        }

        if (e.ChangedButton == MouseButton.Left && _displayMode == DynamicCoreDisplayMode.Floating &&
            (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            _isDraggingFloating = true;
            _floatingDragAnchorScreen = PointToScreen(e.GetPosition(this));
            _floatingDragStartLeft = Left;
            _floatingDragStartTop = Top;
            CoreCapsule.CaptureMouse();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDraggingFloating || _currentMonitor is null) return;
        var cur = PointToScreen(e.GetPosition(this));
        double dx = (cur.X - _floatingDragAnchorScreen.X) / _currentMonitor.ScaleX;
        double dy = (cur.Y - _floatingDragAnchorScreen.Y) / _currentMonitor.ScaleY;
        var snapped = DynamicCoreLayoutResolver.ResolveFloatingPosition(
            _currentMonitor, _floatingDragStartLeft + dx, _floatingDragStartTop + dy, Width, Height, _floatingEdgeSnap);
        _floatingLeftDip = snapped.LeftDip;
        _floatingTopDip = snapped.TopDip;
        RepositionOnCurrentMonitor();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_isDraggingFloating) return;
        _isDraggingFloating = false;
        CoreCapsule.ReleaseMouseCapture();
        if (_floatingLeftDip.HasValue && _floatingTopDip.HasValue)
            FloatingPositionChanged?.Invoke(_floatingLeftDip.Value, _floatingTopDip.Value);
    }

    private static System.Windows.Controls.Button? FindAncestorButton(DependencyObject current)
    {
        while (current is not null)
        {
            if (current is System.Windows.Controls.Button btn) return btn;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (_isClosingOrClosed || Dispatcher.HasShutdownStarted) return;
        if (_sm.CurrentState is DynamicCoreState.Expanded or DynamicCoreState.MusicExpanded)
        {
            _sm.CollapseManual();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _sm.CurrentState is DynamicCoreState.Expanded or DynamicCoreState.MusicExpanded)
        {
            e.Handled = true;
            _sm.CollapseManual();
        }
    }

    private void CollapseButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _sm.CollapseManual();
    }

    private void HoverCmdButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _sm.CollapseManual();
        OpenCommandSpaceRequested?.Invoke();
    }

    private void HoverCcButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ToggleControlCenterRequested?.Invoke();
    }

    private void HoverSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _sm.CollapseManual();
        OpenSettingsRequested?.Invoke();
    }

    private void ExpandedCmdButton_Click(object sender, RoutedEventArgs e)
    {
        _sm.CollapseManual();
        OpenCommandSpaceRequested?.Invoke();
    }

    private void ExpandedMonitorButton_Click(object sender, RoutedEventArgs e) => NextMonitorRequested?.Invoke();

    private void ExpandedSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        _sm.CollapseManual();
        OpenSettingsRequested?.Invoke();
    }

    private void CoreFavorite_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: LaunchItem item } && _searchEngine is not null)
        {
            _sm.CollapseManual();
            _searchEngine.Execute(item, () => OpenSettingsRequested?.Invoke());
        }
    }

    // --- Media Control Clicks ---
    private void MediaPlayPause_Click(object sender, RoutedEventArgs e) { e.Handled = true; MediaPlayPauseRequested?.Invoke(); }
    private void MediaNext_Click(object sender, RoutedEventArgs e) { e.Handled = true; MediaNextRequested?.Invoke(); }
    private void MediaPrev_Click(object sender, RoutedEventArgs e) { e.Handled = true; MediaPrevRequested?.Invoke(); }
    private void MediaMuteToggle_Click(object sender, RoutedEventArgs e) { e.Handled = true; VolumeMuteToggleRequested?.Invoke(); }

    private void MediaSwitchSource_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var sources = _sm.LatestMedia.AvailableSources;
        if (sources.Count < 2) return;
        int curIdx = -1;
        for (int i = 0; i < sources.Count; i++)
        {
            if (sources[i].IsSelected) { curIdx = i; break; }
        }
        int nextIdx = (curIdx + 1) % sources.Count;
        MediaSourceSelected?.Invoke(sources[nextIdx].SessionKey);
    }

    private void MediaPinSource_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        MediaPinToggleRequested?.Invoke();
    }

    private void MusicSeekBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var snap = _sm.LatestMedia;
        if (!snap.HasActiveSession || !snap.CanSeek || !snap.HasDuration) return;
        double w = MusicSeekBarHost.ActualWidth;
        if (w <= 4) return;
        double ratio = Math.Clamp(e.GetPosition(MusicSeekBarHost).X / w, 0.0, 1.0);
        var target = TimeSpan.FromSeconds(snap.Duration.TotalSeconds * ratio);
        MusicProgressFill.Width = Math.Round(w * ratio);
        MediaSeekRequested?.Invoke(target);
    }

    private const int WM_SETTINGCHANGE = 0x001A;
    private const int SPI_SETDESKWALLPAPER = 0x0014;

    private IntPtr WallpaperChangeWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_SETTINGCHANGE && wParam.ToInt32() == SPI_SETDESKWALLPAPER && ThemeManager.Instance.WallpaperSyncEnabled)
        {
            int monIdx = Math.Max(0, (_currentMonitor?.Index ?? 1) - 1);
            _ = ThemeManager.Instance.RefreshWallpaperSyncAsync(_currentMonitor?.DeviceName, monIdx, transitionMs: 500);
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Applies scoped Album Sync palette strictly to Music Player or Dynamic Core surfaces
    /// without altering the rest of the application when AlbumSyncScope is MusicPlayerOnly or DynamicCore.
    /// Reverts cleanly to application-level DynamicResource tokens when null or WholeApp/Off.
    /// </summary>
    public void ApplyScopedAlbumPalette(ResolvedThemePalette? albumPalette, AlbumSyncScope scope)
    {
        // Clear any previous scoped overrides first
        Resources.Remove("AccentBrush");
        Resources.Remove("MutedAccentBrush");
        Resources.Remove("VisualizerBrush");
        Resources.Remove("ProgressBrush");
        Resources.Remove("NotifSheenBrush");
        Resources.Remove("CoreCapsuleBrush");
        Resources.Remove("CoreCapsuleHoverBrush");
        Resources.Remove("SpecularBorderBrush");

        if (albumPalette is null || scope is AlbumSyncScope.Off or AlbumSyncScope.WholeApp)
        {
            CompactVisualizer.SetResourceReference(AudioVisualizerControl.AccentBrushProperty, "VisualizerBrush");
            ExpandedVisualizer.SetResourceReference(AudioVisualizerControl.AccentBrushProperty, "VisualizerBrush");
            MusicProgressFill.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ProgressBrush");
            return;
        }

        var accent = new SolidColorBrush(albumPalette.PrimaryAccent); accent.Freeze();
        var muted = new SolidColorBrush(albumPalette.SecondaryAccent); muted.Freeze();
        var viz = new SolidColorBrush(albumPalette.Visualizer); viz.Freeze();
        var prog = new SolidColorBrush(albumPalette.Progress); prog.Freeze();

        if (scope == AlbumSyncScope.DynamicCore)
        {
            // Full Dynamic Core scoped palette override
            new ThemeService().ApplyPaletteToResources(Resources, albumPalette);
        }
        else if (scope == AlbumSyncScope.MusicPlayerOnly)
        {
            // Only Music Player elements (visualizer, progress bar, play button accent, ambient halo)
            CompactVisualizer.AccentBrush = viz;
            ExpandedVisualizer.AccentBrush = viz;
            MusicProgressFill.Background = prog;
            var halo = new RadialGradientBrush(
                ThemeColorMath.WithAlpha(albumPalette.PrimaryAccent, 0x70),
                ThemeColorMath.WithAlpha(albumPalette.PrimaryAccent, 0x00));
            halo.Freeze();
            MusicArtAmbientGlow.Background = halo;
            Resources["VisualizerBrush"] = viz;
            Resources["ProgressBrush"] = prog;
            Resources["MutedAccentBrush"] = muted;
        }
    }

    private void MenuOpenCommandSpace_Click(object sender, RoutedEventArgs e) => OpenCommandSpaceRequested?.Invoke();
    private void MenuControlCenter_Click(object sender, RoutedEventArgs e) => ToggleControlCenterRequested?.Invoke();
    private void MenuNextMonitor_Click(object sender, RoutedEventArgs e) => NextMonitorRequested?.Invoke();
    private void MenuSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsRequested?.Invoke();
    private void MenuHideCore_Click(object sender, RoutedEventArgs e) => HideCoreRequested?.Invoke();
    private void MenuExit_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();

    // --- V2.0 File Shelf Integration: Direct Drag-Drop onto Dynamic Core ---

    private void CoreCapsule_DragEnter(object sender, DragEventArgs e)
    {
        if (IsDroppableShelfPayload(e.Data))
        {
            e.Effects = DragDropEffects.Copy;
            CoreCapsule.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "AccentBrush");
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void CoreCapsule_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = IsDroppableShelfPayload(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void CoreCapsule_DragLeave(object sender, DragEventArgs e)
    {
        CoreCapsule.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "SpecularBorderBrush");
    }

    private void CoreCapsule_Drop(object sender, DragEventArgs e)
    {
        CoreCapsule.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "SpecularBorderBrush");
        HandleDroppedDataObject(e.Data);
        e.Handled = true;
    }

    public static bool IsDroppableShelfPayload(IDataObject? data) =>
        data is not null &&
        (data.GetDataPresent(DataFormats.FileDrop) ||
         data.GetDataPresent(DataFormats.UnicodeText) ||
         data.GetDataPresent(DataFormats.Text));

    public bool HandleDroppedDataObject(IDataObject? data)
    {
        if (data is null) return false;
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            FilesDroppedOnCore?.Invoke(files);
            return true;
        }
        if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text && !string.IsNullOrWhiteSpace(text))
        {
            TextDroppedOnCore?.Invoke(text);
            return true;
        }
        return false;
    }
}
