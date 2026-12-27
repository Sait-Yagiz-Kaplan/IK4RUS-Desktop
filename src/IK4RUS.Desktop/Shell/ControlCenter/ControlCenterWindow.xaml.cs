using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.ControlCenter;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.SystemInfo;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Settings;

namespace IK4RUS.Desktop.Shell.ControlCenter;

/// <summary>
/// Observable diff-updatable audio endpoint row item so device refreshes preserve scroll position
/// and avoid visual list jumps.
/// </summary>
public sealed class AudioEndpointViewItem : INotifyPropertyChanged
{
    private string _friendlyName = string.Empty;
    private bool _isDefault;
    private AudioDeviceType _deviceType;

    public required string Id { get; init; }
    public bool IsCapture { get; init; }

    public string FriendlyName
    {
        get => _friendlyName;
        set { if (_friendlyName != value) { _friendlyName = value; OnPropertyChanged(); } }
    }

    public bool IsDefault
    {
        get => _isDefault;
        set { if (_isDefault != value) { _isDefault = value; OnPropertyChanged(); } }
    }

    public AudioDeviceType DeviceType
    {
        get => _deviceType;
        set { if (_deviceType != value) { _deviceType = value; OnPropertyChanged(); OnPropertyChanged(nameof(IconResourceKey)); } }
    }

    public string IconResourceKey => _deviceType switch
    {
        AudioDeviceType.Bluetooth => "IconBluetooth",
        AudioDeviceType.Hdmi => "IconHdmi",
        AudioDeviceType.Usb => "IconUsb",
        AudioDeviceType.Headphones => "IconHeadphones",
        AudioDeviceType.Microphone => "IconMic",
        _ => "IconSpeaker"
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// Observable diff-updatable per-app audio session row item so periodic refreshes update
/// only changed properties without interrupting active slider drags or wiping the list.
/// </summary>
public sealed class AppAudioSessionViewItem : INotifyPropertyChanged
{
    private string _displayName = string.Empty;
    private int _volumePercent;
    private bool _isMuted;
    private bool _isActive;
    private ImageSource? _appIcon;

    public required string SessionInstanceId { get; init; }
    public uint ProcessId { get; init; }
    public bool IsSystemSounds { get; init; }
    public string ExecutablePath { get; init; } = string.Empty;

    public string DisplayName
    {
        get => _displayName;
        set { if (_displayName != value) { _displayName = value; OnPropertyChanged(); } }
    }

    public int VolumePercent
    {
        get => _volumePercent;
        set { int c = Math.Clamp(value, 0, 100); if (_volumePercent != c) { _volumePercent = c; OnPropertyChanged(); } }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set { if (_isMuted != value) { _isMuted = value; OnPropertyChanged(); } }
    }

    public bool IsActive
    {
        get => _isActive;
        set { if (_isActive != value) { _isActive = value; OnPropertyChanged(); } }
    }

    public ImageSource? AppIcon
    {
        get => _appIcon;
        set { if (!ReferenceEquals(_appIcon, value)) { _appIcon = value; OnPropertyChanged(); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// Top-opening smoked Control Center drawer (428 DIP) anchored directly below Dynamic Core.
/// V0.2.5 improvements:
/// - Zero artificial caps on output devices (all 7+ accessible) or app mixer sessions (all active sessions accessible).
/// - Collapsible Output Devices list (active first + scrollable), Microphone mute + switcher, independently expandable App Mixer.
/// - In-place diff updates (never wipes lists every 2.5s; protects active slider drags from background refresh).
/// - Live auto-refresh on Core Audio IMMNotificationClient endpoint changes.
/// </summary>
public partial class ControlCenterWindow : Window
{
    private readonly WindowsAudioControlService _audioService;
    private readonly MonitorService _monitorService;
    private readonly DispatcherTimer _sessionRefreshTimer;
    private readonly ObservableCollection<AudioEndpointViewItem> _outputDevices = [];
    private readonly ObservableCollection<AudioEndpointViewItem> _micDevices = [];
    private readonly ObservableCollection<AppAudioSessionViewItem> _appSessions = [];

    private sealed record CcNamedItem(string Id, string Label) { public override string ToString() => Label; }

    private Ik4rusServiceHub? _serviceHub;
    private SettingsStore? _settingsStore;
    private ControlCenter2Controller? _cc2Controller;
    private IMonitorBrightnessBackend _brightnessBackend = new Dxva2MonitorBrightnessBackend();
    private ConnectivityStatus _lastConnectivity = new(false, "Bluetooth", false, "Offline", false);
    private bool _customizerOpen;
    private bool _audioFocusExpanded;
    private Point _dragStartPoint;
    private string? _draggingQuickActionId;
    private MonitorInfoModel? _anchorMonitor;
    private bool _isOpen;
    private bool _suppressUiEvents;
    private bool _outputsExpanded;
    private bool _micsExpanded;
    private bool _appMixerExpanded = true;
    private bool _sysMonExpanded;
    private int _lifecycleGeneration;
    private string? _draggingSessionId;
    private long _lastDragEndTick;

    public event Action? OpenAppearanceSettingsRequested;
    public event Action? OpenAudioFocusSettingsRequested;
    public event Action? OpenNotificationHubRequested;
    public event Action<string>? NotificationRequested;
    public event Action<bool>? VisibilityStateChanged;
    public event Action<bool>? SystemMonitorExpandedChanged;

    public IMonitorBrightnessBackend BrightnessBackend
    {
        get => _brightnessBackend;
        set => _brightnessBackend = value ?? new Dxva2MonitorBrightnessBackend();
    }

    public bool IsControlCenterOpen => _isOpen;
    public bool IsSystemMonitorExpanded => _sysMonExpanded;
    public int OutputDeviceItemCount => _outputDevices.Count;
    public int MicrophoneDeviceItemCount => _micDevices.Count;
    public int AppSessionItemCount => _appSessions.Count;

    public ControlCenterWindow(WindowsAudioControlService audioService, MonitorService monitorService)
    {
        _suppressUiEvents = true;
        _audioService = audioService;
        _monitorService = monitorService;
        InitializeComponent();
        _suppressUiEvents = false;

        OutputDevicesList.ItemsSource = _outputDevices;
        MicDevicesList.ItemsSource = _micDevices;
        AppMixerList.ItemsSource = _appSessions;

        _sessionRefreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2.5)
        };
        _sessionRefreshTimer.Tick += (_, _) =>
        {
            if (_isOpen)
            {
                RefreshLiveAudioState();
                RefreshControlCenterMediaBar();
            }
        };

        _audioService.EndpointsChanged += OnAudioEndpointsChanged;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: false);
        };

        LocalizationService.Instance.LanguageChanged += RefreshLocalizedLabels;
        RefreshLocalizedLabels();
    }

    private void OnAudioEndpointsChanged()
    {
        if (!_isOpen) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_isOpen) RefreshLiveAudioState();
        });
    }

    public void SetSystemMonitorContent(UIElement content)
    {
        SystemMonitorHost.Content = content;
    }

    public void AttachServiceHub(
        Ik4rusServiceHub hub,
        SettingsStore settings,
        Func<bool>? toggleWidgetsVisibility = null,
        Func<bool>? getWidgetsVisibility = null,
        Action? toggleCanvasEdit = null)
    {
        if (_cc2Controller is not null)
            _cc2Controller.QuickActionsChanged -= OnQuickActionsChanged;

        _serviceHub = hub;
        _settingsStore = settings;
        _cc2Controller = new ControlCenter2Controller(hub, settings)
        {
            ToggleWidgetsVisibilityCallback = toggleWidgetsVisibility,
            GetWidgetsVisibilityCallback = getWidgetsVisibility,
            ToggleCanvasEditCallback = toggleCanvasEdit,
            OpenSettingsUriCallback = SystemQuickControlsService.OpenWindowsSettingsUri,
            OpenAppearanceSettingsCallback = () =>
            {
                CloseDrawer();
                OpenAppearanceSettingsRequested?.Invoke();
            },
            ToggleAudioFocusCallback = () => ToggleAudioFocusFromControlCenter(),
            OpenNotificationHubCallback = () =>
            {
                CloseDrawer();
                OpenNotificationHubRequested?.Invoke();
            }
        };
        _cc2Controller.QuickActionsChanged += OnQuickActionsChanged;
        RebuildControlCenter2Deck();
        RefreshAudioFocusDeck();
    }

    private void OnQuickActionsChanged() => Dispatcher.BeginInvoke(RebuildControlCenter2Deck);

    public void ApplyPanelOpacity(double opacity)
    {
        PanelRoot.Opacity = Math.Clamp(opacity, 0.72, 1.0);
    }

    public void RefreshLocalizedLabels()
    {
        var loc = LocalizationService.Instance;
        bool tr = loc.IsTurkish;
        Title = $"IK4RUS {loc.Get("cc.title")}";
        LblMasterVol.Text = loc.Get("cc.master_volume");
        LblOutputDevices.Text = loc.Get("cc.output_devices");
        LblMicTitle.Text = loc.Get("cc.mic");
        OpenSoundSettingsBtn.Content = loc.Get("cc.sound_settings");
        LblAppMixer.Text = loc.Get("cc.app_mixer");
        AppMixerEmptyText.Text = loc.Get("cc.app_mixer_empty");
        LblBt.Text = loc.Get("cc.bluetooth");
        LblDisplay.Text = loc.Get("cc.display");
        LblAppearance.Text = loc.Get("cc.appearance");
        LblSysMonHeader.Text = loc.Get("cc.sysmon");
        LblCcProfile.Text = tr ? "Profil" : "Profile";
        LblCcTheme.Text = tr ? "Tema" : "Theme";
        LblCcPerf.Text = tr ? "Performans" : "Performance";
        LblQuickActionsHeader.Text = tr ? "Hızlı İşlemler" : "Quick Actions";
        BtnCustomizeQuickActions.Content = _customizerOpen ? (tr ? "Bitti" : "Done") : (tr ? "Düzenle" : "Customize");
        LblCustomizeHint.Text = tr ? "Sürükleyip bırakarak sırala veya gizle" : "Drag & drop to reorder or hide tiles";
        BtnResetQuickActions.Content = tr ? "Sıfırla" : "Reset";
        LblAudioFocusTitle.Text = tr ? "Audio Focus (Ses Odağı)" : "Audio Focus";
        LblCcAfEnable.Text = tr ? "Audio Focus etkin (isteğe bağlı)" : "Enable Audio Focus (opt-in)";
        LblCcAfAuto.Text = tr ? "Otomatik kıs (öncelikli ses sinyali)" : "Auto-duck on priority active audio";
        LblCcAfRemember.Text = tr ? "Uygulama seslerini hatırla" : "Remember per-app volumes";
        LblCcAfReduction.Text = tr ? "Kısma" : "Reduce";
        BtnAudioFocusOpenSettings.Content = tr ? "Listeleri Düzenle" : "Edit Lists";
        LblBrightnessDeckHeader.Text = tr ? "Ekran Parlaklığı (DDC/CI)" : "Display Brightness (DDC/CI)";
        RebuildControlCenter2Deck();
        RefreshAudioFocusDeck();
    }

    public void Toggle(MonitorInfoModel? anchorMonitor = null, double topAnchorOffsetDip = 58.0)
    {
        if (_isOpen) CloseDrawer();
        else OpenDrawer(anchorMonitor ?? _monitorService.GetPrimaryMonitor(), topAnchorOffsetDip);
    }

    public void OpenDrawer(MonitorInfoModel monitor, double topAnchorOffsetDip = 58.0)
    {
        int gen = ++_lifecycleGeneration;
        _anchorMonitor = monitor;
        _isOpen = true;

        RefreshLiveAudioState();
        RefreshConnectivityAndBrightness(monitor);
        RebuildControlCenter2Deck();
        RefreshAudioFocusDeck();

        if (!IsVisible) Show();
        PositionBelowCore(monitor, topAnchorOffsetDip);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) NativeMethods.SetForegroundWindow(hwnd);
        Activate();

        MotionEngine.AnimatePanelOpen(PanelInner, translateYStart: -8.0, durationMs: 230);
        _sessionRefreshTimer.Start();
        VisibilityStateChanged?.Invoke(true);
        if (_sysMonExpanded) SystemMonitorExpandedChanged?.Invoke(true);
    }

    public void CloseDrawer()
    {
        if (!_isOpen && !IsVisible) return;

        int gen = ++_lifecycleGeneration;
        _isOpen = false;
        _draggingSessionId = null;
        _sessionRefreshTimer.Stop();
        SystemMonitorExpandedChanged?.Invoke(false);
        VisibilityStateChanged?.Invoke(false);

        MotionEngine.AnimatePanelClose(PanelInner, () =>
        {
            if (_lifecycleGeneration != gen || _isOpen) return;
            _appSessions.Clear();
            Hide();
        }, translateYEnd: -6.0, durationMs: 165);
    }

    public void SyncMasterVolumeExternal(int volumePercent, bool isMuted)
    {
        if (!_isOpen) return;
        _suppressUiEvents = true;
        try
        {
            MasterVolumeSlider.Value = Math.Clamp(volumePercent, 0, 100);
            UpdateMasterVolumeVisuals(volumePercent, isMuted);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    /// <summary>
    /// Deterministic offscreen setup for RenderTargetBitmap visual captures & UI stress tests
    /// (never alters user audio/system settings).
    /// </summary>
    public void PrepareForCapture(
        int volumePercent,
        bool muted,
        IEnumerable<AudioEndpointInfo> outputs,
        string micName,
        bool micMuted,
        IEnumerable<AppAudioSessionInfo> appSessions,
        bool showBrightness,
        int brightnessPercent,
        bool expandSystemMonitor,
        bool expandOutputs = true,
        bool expandAppMixer = true,
        IEnumerable<AudioEndpointInfo>? microphones = null)
    {
        _suppressUiEvents = true;
        try
        {
            MasterVolumeSlider.Value = volumePercent;
            UpdateMasterVolumeVisuals(volumePercent, muted);

            var outList = outputs.OrderByDescending(d => d.IsDefault).ToList();
            ReconcileEndpoints(_outputDevices, outList);
            var activeOut = outList.FirstOrDefault(o => o.IsDefault) ?? outList.FirstOrDefault();
            MasterDeviceShortText.Text = activeOut?.FriendlyName ?? string.Empty;
            ActiveOutputSummaryText.Text = activeOut?.FriendlyName ?? "—";
            ActiveOutputSummaryText.ToolTip = activeOut?.FriendlyName;
            if (activeOut is not null)
                ActiveOutputIconPath.Data = (Geometry)FindResource(activeOut.IconResourceKey);
            OutputCountBadge.Text = outList.Count > 0 ? outList.Count.ToString(CultureInfo.InvariantCulture) : string.Empty;

            var micList = microphones?.OrderByDescending(m => m.IsDefault).ToList()
                ?? (!string.IsNullOrEmpty(micName)
                    ? [new AudioEndpointInfo("mic:1", micName, true, true, AudioDeviceType.Microphone)]
                    : []);
            ReconcileEndpoints(_micDevices, micList);
            MicNameText.Text = !string.IsNullOrEmpty(micName) ? micName : LocalizationService.Instance.Get("cc.mic_none");
            MicNameText.ToolTip = micName;
            MicCountBadge.Text = micList.Count > 1 ? micList.Count.ToString(CultureInfo.InvariantCulture) : string.Empty;
            ApplyMicVisuals(micMuted, !string.IsNullOrEmpty(micName));

            ReconcileAppSessions(appSessions.ToList());
            AppMixerEmptyText.Visibility = _appSessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            AppMixerCountText.Text = _appSessions.Count > 0 ? _appSessions.Count.ToString(CultureInfo.InvariantCulture) : string.Empty;

            BrightnessSliderRow.Visibility = showBrightness ? Visibility.Visible : Visibility.Collapsed;
            BrightnessSlider.Value = brightnessPercent;
            BrightnessValueText.Text = $"{brightnessPercent}%";
            PerMonitorBrightnessDeck.Visibility = Visibility.Collapsed;

            LblNet.Text = "Ethernet";
            SetOutputsExpanded(expandOutputs);
            SetMicsExpanded(false);
            SetAppMixerExpanded(expandAppMixer);
            SetSystemMonitorExpanded(expandSystemMonitor, notifyHost: false);

            PanelInner.Opacity = 1.0;
            PanelInner.RenderTransform = Transform.Identity;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    /// <summary>
    /// Stage 2 deterministic synthetic capture setup for Audio Focus deck + Per-Monitor DDC/CI capabilities +
    /// Quick Actions customizer (never touches real OS audio or real monitor hardware).
    /// </summary>
    public void PrepareStage2Preview(
        IReadOnlyList<MonitorBrightnessItem> perMonitorItems,
        AudioFocusConfig audioFocusConfig,
        AudioFocusStatus audioFocusStatus,
        bool expandAudioFocus = true,
        bool openQuickActionsCustomizer = false)
    {
        _suppressUiEvents = true;
        try
        {
            BrightnessSliderRow.Visibility = Visibility.Collapsed;
            BrightnessUnsupportedRow.Visibility = Visibility.Collapsed;
            RenderPerMonitorBrightnessDeck(perMonitorItems);

            _audioFocusExpanded = expandAudioFocus;
            AudioFocusBodyHost.Visibility = expandAudioFocus ? Visibility.Visible : Visibility.Collapsed;
            AudioFocusChevron.Data = (Geometry)FindResource(expandAudioFocus ? "IconChevronUp" : "IconChevronDown");
            ApplyAudioFocusDeckVisuals(audioFocusConfig, audioFocusStatus);

            _customizerOpen = openQuickActionsCustomizer;
            QuickActionsCustomizerHost.Visibility = openQuickActionsCustomizer ? Visibility.Visible : Visibility.Collapsed;
            bool tr = LocalizationService.Instance.IsTurkish;
            BtnCustomizeQuickActions.Content = _customizerOpen ? (tr ? "Bitti" : "Done") : (tr ? "Düzenle" : "Customize");
            RebuildQuickActionTiles();

            PanelInner.Opacity = 1.0;
            PanelInner.RenderTransform = Transform.Identity;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    public void SetOutputsExpanded(bool expanded)
    {
        _outputsExpanded = expanded;
        OutputListHost.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        OutputChevron.Data = (Geometry)FindResource(expanded ? "IconChevronUp" : "IconChevronDown");
    }

    public void SetMicsExpanded(bool expanded)
    {
        _micsExpanded = expanded;
        MicListHost.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        MicChevron.Data = (Geometry)FindResource(expanded ? "IconChevronUp" : "IconChevronDown");
    }

    public void SetAppMixerExpanded(bool expanded)
    {
        _appMixerExpanded = expanded;
        AppMixerBodyHost.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        AppMixerChevron.Data = (Geometry)FindResource(expanded ? "IconChevronUp" : "IconChevronDown");
    }

    public void SetSystemMonitorExpanded(bool expanded, bool notifyHost = true)
    {
        _sysMonExpanded = expanded;
        SystemMonitorHost.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        SysMonChevron.Data = (Geometry)FindResource(expanded ? "IconChevronUp" : "IconChevronDown");

        // Give System Monitor breathing room without squeezing device pickers when expanded live
        if (expanded && notifyHost)
        {
            SetOutputsExpanded(false);
            SetMicsExpanded(false);
        }

        if (notifyHost) SystemMonitorExpandedChanged?.Invoke(expanded && _isOpen);
    }

    private void RefreshLiveAudioState()
    {
        _suppressUiEvents = true;
        try
        {
            var (vol, muted, _) = _audioService.ReadMasterVolume();
            MasterVolumeSlider.Value = vol;
            UpdateMasterVolumeVisuals(vol, muted);

            // ALL output devices (active first, zero artificial cap) — diff-updated in place
            var outputs = _audioService.GetOutputDevices();
            ReconcileEndpoints(_outputDevices, outputs);
            var activeOut = outputs.FirstOrDefault(d => d.IsDefault) ?? outputs.FirstOrDefault();
            string activeOutName = activeOut?.FriendlyName ?? _audioService.DefaultOutputName;
            MasterDeviceShortText.Text = activeOutName;
            MasterDeviceShortText.ToolTip = activeOutName;
            ActiveOutputSummaryText.Text = string.IsNullOrWhiteSpace(activeOutName) ? "—" : activeOutName;
            ActiveOutputSummaryText.ToolTip = activeOutName;
            if (activeOut is not null)
                ActiveOutputIconPath.Data = (Geometry)FindResource(activeOut.IconResourceKey);
            OutputCountBadge.Text = outputs.Count > 0 ? outputs.Count.ToString(CultureInfo.InvariantCulture) : string.Empty;

            // ALL microphones (active first, selector + mute toggle) — diff-updated in place
            var mics = _audioService.GetMicrophoneDevices();
            ReconcileEndpoints(_micDevices, mics);
            var (micMuted, micName, micOk) = _audioService.ReadDefaultMicrophoneMute();
            MicNameText.Text = micOk ? micName : LocalizationService.Instance.Get("cc.mic_none");
            MicNameText.ToolTip = micOk ? micName : null;
            MicCountBadge.Text = mics.Count > 1 ? mics.Count.ToString(CultureInfo.InvariantCulture) : string.Empty;
            ApplyMicVisuals(micMuted, micOk);

            // ALL app audio sessions (zero artificial cap) — diff-updated & drag-protected
            var sessions = _audioService.GetAppAudioSessions(loadIcons: true);
            ReconcileAppSessions(sessions);
            AppMixerEmptyText.Visibility = _appSessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            AppMixerCountText.Text = _appSessions.Count > 0 ? _appSessions.Count.ToString(CultureInfo.InvariantCulture) : string.Empty;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    /// <summary>
    /// Reconciles device collection in place (active device first) without calling Clear(),
    /// preserving scroll position and preventing visual jumps.
    /// </summary>
    private static void ReconcileEndpoints(ObservableCollection<AudioEndpointViewItem> target, List<AudioEndpointInfo> incoming)
    {
        var incomingIds = new HashSet<string>(incoming.Select(d => d.Id), StringComparer.OrdinalIgnoreCase);

        for (int i = target.Count - 1; i >= 0; i--)
        {
            if (!incomingIds.Contains(target[i].Id))
                target.RemoveAt(i);
        }

        for (int i = 0; i < incoming.Count; i++)
        {
            var src = incoming[i];
            int existingIdx = -1;
            for (int j = 0; j < target.Count; j++)
            {
                if (string.Equals(target[j].Id, src.Id, StringComparison.OrdinalIgnoreCase))
                {
                    existingIdx = j;
                    break;
                }
            }

            if (existingIdx >= 0)
            {
                var item = target[existingIdx];
                item.FriendlyName = src.FriendlyName;
                item.IsDefault = src.IsDefault;
                item.DeviceType = src.DeviceType;
                if (existingIdx != i) target.Move(existingIdx, i);
            }
            else
            {
                target.Insert(Math.Min(i, target.Count), new AudioEndpointViewItem
                {
                    Id = src.Id,
                    IsCapture = src.IsCapture,
                    FriendlyName = src.FriendlyName,
                    IsDefault = src.IsDefault,
                    DeviceType = src.DeviceType
                });
            }
        }
    }

    /// <summary>
    /// Reconciles per-app audio sessions in place without clearing the list, and strictly skips
    /// overwriting VolumePercent for any session currently being dragged by the user.
    /// </summary>
    private void ReconcileAppSessions(List<AppAudioSessionInfo> incoming)
    {
        var incomingIds = new HashSet<string>(incoming.Select(s => s.SessionInstanceId), StringComparer.OrdinalIgnoreCase);
        bool recentlyDragged = Environment.TickCount64 - _lastDragEndTick < 500;

        for (int i = _appSessions.Count - 1; i >= 0; i--)
        {
            var cur = _appSessions[i];
            if (!incomingIds.Contains(cur.SessionInstanceId) &&
                !string.Equals(cur.SessionInstanceId, _draggingSessionId, StringComparison.OrdinalIgnoreCase))
            {
                _appSessions.RemoveAt(i);
            }
        }

        for (int i = 0; i < incoming.Count; i++)
        {
            var src = incoming[i];
            int existingIdx = -1;
            for (int j = 0; j < _appSessions.Count; j++)
            {
                if (string.Equals(_appSessions[j].SessionInstanceId, src.SessionInstanceId, StringComparison.OrdinalIgnoreCase))
                {
                    existingIdx = j;
                    break;
                }
            }

            if (existingIdx >= 0)
            {
                var item = _appSessions[existingIdx];
                item.DisplayName = src.DisplayName;
                item.IsMuted = src.IsMuted;
                item.IsActive = src.IsActive;
                if (src.AppIcon is not null && item.AppIcon is null) item.AppIcon = src.AppIcon;

                bool isDraggingThis = string.Equals(_draggingSessionId, src.SessionInstanceId, StringComparison.OrdinalIgnoreCase);
                if (!isDraggingThis && !recentlyDragged)
                {
                    item.VolumePercent = src.VolumePercent;
                }

                // Avoid reordering rows while the user is actively dragging any slider
                if (_draggingSessionId is null && existingIdx != i && i < _appSessions.Count)
                {
                    _appSessions.Move(existingIdx, i);
                }
            }
            else
            {
                _appSessions.Insert(Math.Min(i, _appSessions.Count), new AppAudioSessionViewItem
                {
                    SessionInstanceId = src.SessionInstanceId,
                    ProcessId = src.ProcessId,
                    IsSystemSounds = src.IsSystemSounds,
                    ExecutablePath = src.ExecutablePath,
                    DisplayName = src.DisplayName,
                    VolumePercent = src.VolumePercent,
                    IsMuted = src.IsMuted,
                    IsActive = src.IsActive,
                    AppIcon = src.AppIcon
                });
            }
        }
    }

    private void RefreshConnectivityAndBrightness(MonitorInfoModel monitor)
    {
        var conn = SystemQuickControlsService.ReadConnectivityStatus();
        _lastConnectivity = conn;
        BtIconPath.Stroke = (Brush)FindResource(conn.BluetoothAvailable ? "AccentBrush" : "InactiveBrush");
        NetIconPath.Stroke = (Brush)FindResource(conn.NetworkConnected ? "AccentBrush" : "InactiveBrush");
        LblNet.Text = conn.NetworkLabel;
        RebuildQuickActionTiles();

        var monitors = _monitorService.GetMonitors();
        if (monitors.Count == 0) monitors = [monitor];
        var perMonitor = SystemQuickControlsService.ProbeAllMonitors(monitors, _brightnessBackend);

        _suppressUiEvents = true;
        try
        {
            BrightnessSliderRow.Visibility = Visibility.Collapsed;
            BrightnessUnsupportedRow.Visibility = Visibility.Collapsed;
            RenderPerMonitorBrightnessDeck(perMonitor);
        }
        finally
        {
            _suppressUiEvents = false;
        }
        RefreshControlCenterMediaBar();
    }

    private void RenderPerMonitorBrightnessDeck(IReadOnlyList<MonitorBrightnessItem> items)
    {
        PerMonitorBrightnessList.Children.Clear();
        if (items.Count == 0)
        {
            PerMonitorBrightnessDeck.Visibility = Visibility.Collapsed;
            return;
        }

        bool tr = LocalizationService.Instance.IsTurkish;
        PerMonitorBrightnessDeck.Visibility = Visibility.Visible;

        foreach (var mon in items)
        {
            var card = new Border
            {
                Background = (Brush)FindResource("SubtleTileSurfaceBrush"),
                BorderBrush = (Brush)FindResource("HairlineFaintBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 5.5, 8, 5.5),
                Margin = new Thickness(0, 0, 0, 4)
            };

            if (mon.IsSupported)
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

                var nameTb = new TextBlock
                {
                    Text = mon.DisplayName,
                    ToolTip = mon.Diagnostic,
                    FontFamily = (FontFamily)FindResource("FontPrimary"),
                    FontSize = 11,
                    FontWeight = mon.IsPrimary ? FontWeights.Medium : FontWeights.Normal,
                    Foreground = (Brush)FindResource("TextBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 6, 0)
                };
                row.Children.Add(nameTb);

                var pctTb = new TextBlock
                {
                    Text = $"{mon.CurrentPercent}%",
                    FontFamily = (FontFamily)FindResource("FontMono"),
                    FontSize = 10.5,
                    Foreground = (Brush)FindResource("AccentBrush"),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(pctTb, 2);

                var slider = new Slider
                {
                    Style = (Style)FindResource("ThinSliderStyle"),
                    Minimum = 0,
                    Maximum = 100,
                    Value = mon.CurrentPercent,
                    VerticalAlignment = VerticalAlignment.Center,
                    Tag = mon.Handle
                };
                IntPtr monHandle = mon.Handle;
                slider.ValueChanged += (_, ev) =>
                {
                    if (_suppressUiEvents) return;
                    int val = (int)Math.Round(ev.NewValue);
                    pctTb.Text = $"{val}%";
                    _brightnessBackend.TrySetBrightness(monHandle, val);
                };
                Grid.SetColumn(slider, 1);

                row.Children.Add(slider);
                row.Children.Add(pctTb);
                card.Child = row;
            }
            else if (mon.IsReadOnly)
            {
                var row = new DockPanel();
                row.Children.Add(new TextBlock
                {
                    Text = mon.DisplayName,
                    FontSize = 11,
                    Foreground = (Brush)FindResource("TextBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                });
                var roText = new TextBlock
                {
                    Text = tr ? $"{mon.CurrentPercent}% · Salt okunur" : $"{mon.CurrentPercent}% · Read-only",
                    ToolTip = mon.Diagnostic,
                    FontFamily = (FontFamily)FindResource("FontMono"),
                    FontSize = 10,
                    Foreground = (Brush)FindResource("SecondaryBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                DockPanel.SetDock(roText, Dock.Right);
                row.Children.Add(roText);
                card.Child = row;
            }
            else
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                info.Children.Add(new TextBlock
                {
                    Text = mon.DisplayName,
                    FontSize = 11,
                    Foreground = (Brush)FindResource("SecondaryBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                info.Children.Add(new TextBlock
                {
                    Text = tr ? "DDC/CI desteklenmiyor" : "DDC/CI unsupported",
                    ToolTip = mon.Diagnostic,
                    FontSize = 9.5,
                    Foreground = (Brush)FindResource("InactiveBrush")
                });
                row.Children.Add(info);

                var btn = new Button
                {
                    Style = (Style)FindResource("GhostButtonStyle"),
                    Content = tr ? "Ekran Ayarları" : "Display Settings",
                    FontSize = 9.5,
                    Padding = new Thickness(6, 2, 6, 2),
                    VerticalAlignment = VerticalAlignment.Center
                };
                btn.Click += BtnDisplay_Click;
                Grid.SetColumn(btn, 1);
                row.Children.Add(btn);
                card.Child = row;
            }

            PerMonitorBrightnessList.Children.Add(card);
        }
    }

    private void RefreshAudioFocusDeck()
    {
        if (!IsInitialized) return;
        var cfg = _serviceHub?.TryGetAudioFocusConfig() ?? BuildAudioFocusConfigFromSettings();
        var status = _serviceHub?.TryGetAudioFocusStatus() ?? new AudioFocusStatus(
            IsEnabled: cfg.Enabled,
            IsManualDuckingActive: false,
            IsAutoDuckingActive: false,
            IsDuckingActive: false,
            ActiveTriggerApp: null,
            DuckedSessionCount: 0,
            PreservedManualOverridesCount: 0,
            EndpointId: string.Empty,
            DiagnosticSummary: cfg.Enabled ? "Armed" : "Disabled (opt-in)");

        _suppressUiEvents = true;
        try
        {
            ApplyAudioFocusDeckVisuals(cfg, status);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private AudioFocusConfig BuildAudioFocusConfigFromSettings()
    {
        var s = _settingsStore?.Current;
        if (s is null) return new AudioFocusConfig();
        return new AudioFocusConfig(
            Enabled: s.EnableAudioFocus,
            AutoDuckOnPriorityAudio: s.AudioFocusAutoDuck,
            RememberAppVolumes: s.AudioFocusRememberVolumes,
            DuckReductionPercent: s.AudioFocusDuckReductionPercent,
            MinDuckedVolumePercent: s.AudioFocusMinDuckedVolumePercent,
            PriorityApps: s.AudioFocusPriorityApps,
            ExcludedApps: s.AudioFocusExcludedApps);
    }

    private void ApplyAudioFocusDeckVisuals(AudioFocusConfig cfg, AudioFocusStatus status)
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        CcAudioFocusEnableCheck.IsChecked = cfg.Enabled;
        CcAudioFocusAutoCheck.IsChecked = cfg.AutoDuckOnPriorityAudio;
        CcAudioFocusRememberCheck.IsChecked = cfg.RememberAppVolumes;
        CcAudioFocusReductionSlider.Value = Math.Clamp(cfg.DuckReductionPercent, 10, 90);
        CcAudioFocusReductionText.Text = $"-{Math.Clamp(cfg.DuckReductionPercent, 10, 90)}%";

        AudioFocusIconPath.Stroke = (Brush)FindResource(status.IsDuckingActive ? "AccentBrush" : (cfg.Enabled ? "TextBrush" : "SecondaryBrush"));
        BtnAudioFocusQuickToggle.Content = status.IsDuckingActive
            ? (tr ? "Geri Yükle" : "Restore")
            : (tr ? "Odakla" : "Focus");
        BtnAudioFocusQuickToggle.Style = (Style)FindResource(status.IsDuckingActive ? "AccentButtonStyle" : "SurfaceButtonStyle");

        if (!cfg.Enabled)
        {
            AudioFocusStatusSummaryText.Text = tr ? "Kapalı (İsteğe Bağlı)" : "Disabled (Opt-In)";
        }
        else if (status.IsAutoDuckingActive && !string.IsNullOrWhiteSpace(status.ActiveTriggerApp))
        {
            AudioFocusStatusSummaryText.Text = tr
                ? $"Oto · {status.ActiveTriggerApp} (-{cfg.DuckReductionPercent}%, {status.DuckedSessionCount} uygulama)"
                : $"Auto · {status.ActiveTriggerApp} (-{cfg.DuckReductionPercent}%, {status.DuckedSessionCount} app(s))";
        }
        else if (status.IsManualDuckingActive)
        {
            AudioFocusStatusSummaryText.Text = tr
                ? $"Aktif · -{cfg.DuckReductionPercent}% ({status.DuckedSessionCount} uygulama)"
                : $"Active · -{cfg.DuckReductionPercent}% ({status.DuckedSessionCount} app(s))";
        }
        else
        {
            AudioFocusStatusSummaryText.Text = cfg.AutoDuckOnPriorityAudio
                ? (tr ? $"Hazır · Otomatik ({cfg.PriorityApps?.Count ?? 0} öncelikli)" : $"Armed · Auto ({cfg.PriorityApps?.Count ?? 0} priority)")
                : (tr ? "Hazır · Manuel mod" : "Armed · Manual mode");
        }

        string prioStr = cfg.PriorityApps is { Count: > 0 } ? string.Join(", ", cfg.PriorityApps.Take(4)) : (tr ? "Yok" : "None");
        string exclStr = cfg.ExcludedApps is { Count: > 0 } ? string.Join(", ", cfg.ExcludedApps.Take(3)) : (tr ? "Yok" : "None");
        CcAudioFocusListsText.Text = tr
            ? $"Öncelik: {prioStr} · Hariç: {exclStr}"
            : $"Priority: {prioStr} · Exclude: {exclStr}";
    }

    private void ToggleAudioFocusFromControlCenter()
    {
        if (_serviceHub is null || _settingsStore is null) return;
        if (!_settingsStore.Current.EnableAudioFocus)
        {
            _settingsStore.Update(s => s.EnableAudioFocus = true);
            _serviceHub.AudioFocus.Configure(BuildAudioFocusConfigFromSettings());
        }
        var status = _serviceHub.AudioFocus.ToggleManualDucking();
        RefreshAudioFocusDeck();
        RebuildQuickActionTiles();
        bool tr = LocalizationService.Instance.IsTurkish;
        NotificationRequested?.Invoke(status.IsDuckingActive
            ? (tr ? $"Audio Focus · -{_settingsStore.Current.AudioFocusDuckReductionPercent}%" : $"Audio Focus · -{_settingsStore.Current.AudioFocusDuckReductionPercent}%")
            : (tr ? "Audio Focus · Sesler geri yüklendi" : "Audio Focus · Volumes restored"));
    }

    private void BtnAudioFocusQuickToggle_Click(object sender, RoutedEventArgs e)
    {
        ToggleAudioFocusFromControlCenter();
    }

    private void BtnAudioFocusExpand_Click(object sender, RoutedEventArgs e)
    {
        _audioFocusExpanded = !_audioFocusExpanded;
        AudioFocusBodyHost.Visibility = _audioFocusExpanded ? Visibility.Visible : Visibility.Collapsed;
        AudioFocusChevron.Data = (Geometry)FindResource(_audioFocusExpanded ? "IconChevronUp" : "IconChevronDown");
        RefreshAudioFocusDeck();
    }

    private void CcAudioFocusSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _settingsStore is null || _serviceHub is null) return;
        bool en = CcAudioFocusEnableCheck.IsChecked == true;
        bool auto = CcAudioFocusAutoCheck.IsChecked == true;
        bool rem = CcAudioFocusRememberCheck.IsChecked == true;
        _settingsStore.Update(s =>
        {
            s.EnableAudioFocus = en;
            s.AudioFocusAutoDuck = auto;
            s.AudioFocusRememberVolumes = rem;
        });
        _serviceHub.AudioFocus.Configure(BuildAudioFocusConfigFromSettings());
        RefreshAudioFocusDeck();
        RebuildQuickActionTiles();
    }

    private void CcAudioFocusReductionSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsInitialized) return;
        int val = Math.Clamp((int)Math.Round(e.NewValue), 10, 90);
        CcAudioFocusReductionText.Text = $"-{val}%";
        if (_suppressUiEvents || _settingsStore is null || _serviceHub is null) return;
        _settingsStore.Update(s => s.AudioFocusDuckReductionPercent = val);
        if (_settingsStore.Current.EnableAudioFocus)
            _serviceHub.AudioFocus.Configure(BuildAudioFocusConfigFromSettings());
        RefreshAudioFocusDeck();
    }

    private void BtnAudioFocusOpenSettings_Click(object sender, RoutedEventArgs e)
    {
        CloseDrawer();
        OpenAudioFocusSettingsRequested?.Invoke();
    }

    private void RefreshControlCenterMediaBar()
    {
        if (!IsInitialized) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        var snap = _serviceHub?.Media.Current;
        if (snap is null || !snap.HasActiveSession)
        {
            CcMediaTitleText.Text = tr ? "Aktif medya oturumu yok" : "No active media session";
            CcMediaSubtitleText.Text = tr ? "GSMTC · Hazır" : "GSMTC · Idle";
            CcMediaPrevBtn.IsEnabled = false;
            CcMediaPlayBtn.IsEnabled = false;
            CcMediaNextBtn.IsEnabled = false;
            CcMediaPlayIcon.Data = (Geometry)FindResource("IconPlay");
            return;
        }

        CcMediaTitleText.Text = !string.IsNullOrWhiteSpace(snap.Title) ? snap.Title : snap.SourceDisplayName;
        CcMediaSubtitleText.Text = !string.IsNullOrWhiteSpace(snap.Artist)
            ? $"{snap.Artist} · {snap.SourceDisplayName}"
            : snap.SourceDisplayName;
        CcMediaPrevBtn.IsEnabled = snap.CanPrevious;
        CcMediaPlayBtn.IsEnabled = snap.SupportsAnyPlayPause;
        CcMediaNextBtn.IsEnabled = snap.CanNext;
        CcMediaPlayIcon.Data = (Geometry)FindResource(snap.IsPlaying ? "IconPause" : "IconPlay");
    }

    private void CcMediaPrevBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_serviceHub is not null) _ = _serviceHub.Media.PreviousTrackAsync();
    }

    private void CcMediaPlayBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_serviceHub is not null) _ = _serviceHub.Media.TogglePlayPauseAsync();
    }

    private void CcMediaNextBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_serviceHub is not null) _ = _serviceHub.Media.NextTrackAsync();
    }

    private void UpdateMasterVolumeVisuals(int volumePercent, bool isMuted)
    {
        MasterVolMatrix.Text = isMuted ? "0" : Math.Clamp(volumePercent, 0, 100).ToString(CultureInfo.InvariantCulture);
        MasterVolIcon.Data = (Geometry)FindResource(isMuted || volumePercent == 0 ? "IconVolumeMute" : "IconVolume");
        MasterVolIcon.Stroke = (Brush)FindResource(isMuted ? "ErrorBrush" : "AccentBrush");
    }

    private void ApplyMicVisuals(bool muted, bool available)
    {
        var loc = LocalizationService.Instance;
        MicMuteBtn.IsEnabled = available;
        MicStatusText.Text = !available ? loc.Get("cc.mic_none") : (muted ? loc.Get("cc.mic_muted") : loc.Get("cc.mic_active"));
        MicIconPath.Stroke = (Brush)FindResource(!available ? "InactiveBrush" : (muted ? "ErrorBrush" : "AccentBrush"));
    }

    private void PositionBelowCore(MonitorInfoModel monitor, double topOffsetDip)
    {
        UpdateLayout();
        double dipW = Width;
        double dipH = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

        int pxW = (int)Math.Round(dipW * monitor.ScaleX);
        int pxH = (int)Math.Round(Math.Max(200, dipH) * monitor.ScaleY);
        int pxLeft = monitor.WorkLeft + (monitor.WorkWidth - pxW) / 2;
        int pxTop = monitor.WorkTop + (int)Math.Round(topOffsetDip * monitor.ScaleY);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.MoveWindowPhysicalPixels(hwnd, pxLeft, pxTop, pxW, pxH, resize: false, activate: false);
        }
        else
        {
            Left = Math.Round(monitor.WorkDipLeft + (monitor.WorkDipWidth - dipW) / 2.0);
            Top = Math.Round(monitor.WorkDipTop + topOffsetDip);
        }
    }

    private void MasterVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || !IsInitialized || _audioService is null) return;
        int val = (int)Math.Round(e.NewValue);
        _audioService.SetMasterVolumePercent(val);
        UpdateMasterVolumeVisuals(val, _audioService.IsMasterMuted);
    }

    private void MasterMuteBtn_Click(object sender, RoutedEventArgs e)
    {
        var (muted, ok) = _audioService.ToggleMasterMute();
        if (ok) UpdateMasterVolumeVisuals(_audioService.MasterVolumePercent, muted);
    }

    private void OutputSectionToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        SetOutputsExpanded(!_outputsExpanded);
    }

    private void MicSelectorToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_micDevices.Count <= 1)
        {
            SystemQuickControlsService.OpenWindowsSettingsUri("ms-settings:sound");
            CloseDrawer();
            return;
        }
        SetMicsExpanded(!_micsExpanded);
    }

    private void AppMixerToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        SetAppMixerExpanded(!_appMixerExpanded);
    }

    private void AudioDeviceRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: AudioEndpointViewItem dev }) return;
        if (dev.IsDefault) return;

        bool switched = dev.IsCapture
            ? _audioService.TrySetDefaultCaptureEndpoint(dev.Id)
            : _audioService.TrySetDefaultEndpoint(dev.Id);

        if (switched)
        {
            RefreshLiveAudioState();
            string key = dev.IsCapture ? "cc.switched_mic" : "cc.switched_device";
            NotificationRequested?.Invoke(LocalizationService.Instance.Format(key, dev.FriendlyName));
        }
        else
        {
            SystemQuickControlsService.OpenWindowsSettingsUri("ms-settings:sound");
            NotificationRequested?.Invoke(LocalizationService.Instance.Get("cc.switch_unsupported"));
        }
    }

    private void MicMuteBtn_Click(object sender, RoutedEventArgs e)
    {
        var (muted, ok) = _audioService.ToggleDefaultMicrophoneMute();
        if (ok) ApplyMicVisuals(muted, available: true);
    }

    private void OpenSoundSettings_Click(object sender, RoutedEventArgs e)
    {
        SystemQuickControlsService.OpenWindowsSettingsUri("ms-settings:sound");
        CloseDrawer();
    }

    private void AppSessionSlider_DragStart(object sender, MouseButtonEventArgs e)
    {
        if (sender is Slider { Tag: AppAudioSessionViewItem session })
        {
            _draggingSessionId = session.SessionInstanceId;
        }
    }

    private void AppSessionSlider_DragEnd(object sender, RoutedEventArgs e)
    {
        if (_draggingSessionId is not null)
        {
            _draggingSessionId = null;
            _lastDragEndTick = Environment.TickCount64;
        }
    }

    private void AppSessionSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        if (sender is Slider { Tag: AppAudioSessionViewItem session })
        {
            int pct = (int)Math.Round(e.NewValue);
            session.VolumePercent = pct;
            _audioService.SetAppSessionVolume(session.ProcessId, session.IsSystemSounds, pct, session.SessionInstanceId);
        }
    }

    private void AppSessionMute_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: AppAudioSessionViewItem session })
        {
            if (_audioService.ToggleAppSessionMute(session.ProcessId, session.IsSystemSounds, out bool newMuted, session.SessionInstanceId))
            {
                session.IsMuted = newMuted;
            }
        }
    }

    private void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || !IsInitialized || _anchorMonitor is null) return;
        int pct = (int)Math.Round(e.NewValue);
        BrightnessValueText.Text = $"{pct}%";
        SystemQuickControlsService.TrySetMonitorBrightness(_anchorMonitor.Handle, pct);
    }

    private void BtnBluetooth_Click(object sender, RoutedEventArgs e) { SystemQuickControlsService.OpenWindowsSettingsUri("ms-settings:bluetooth"); CloseDrawer(); }
    private void BtnNetwork_Click(object sender, RoutedEventArgs e) { SystemQuickControlsService.OpenWindowsSettingsUri("ms-settings:network"); CloseDrawer(); }
    private void BtnDisplay_Click(object sender, RoutedEventArgs e) { SystemQuickControlsService.OpenWindowsSettingsUri("ms-settings:display"); CloseDrawer(); }
    private void BtnAppearance_Click(object sender, RoutedEventArgs e) { CloseDrawer(); OpenAppearanceSettingsRequested?.Invoke(); }

    private void RebuildControlCenter2Deck()
    {
        if (!IsInitialized) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        _suppressUiEvents = true;
        try
        {
            if (_serviceHub is not null)
            {
                var profiles = _serviceHub.Profiles.GetAllProfiles()
                    .Select(p => new CcNamedItem(p.Id, tr ? p.NameTr : p.NameEn))
                    .ToList();
                CcProfileCombo.ItemsSource = profiles;
                CcProfileCombo.SelectedItem = profiles.FirstOrDefault(p => p.Id.Equals(_serviceHub.Profiles.ActiveProfile.Id, StringComparison.OrdinalIgnoreCase)) ?? profiles.FirstOrDefault();

                var themes = ThemeManager.Instance.Repository.GetAllThemes()
                    .Select(t => new CcNamedItem(t.Id, tr ? t.DisplayNameTr : t.DisplayNameEn))
                    .ToList();
                CcThemeCombo.ItemsSource = themes;
                CcThemeCombo.SelectedItem = themes.FirstOrDefault(t => t.Id.Equals(ThemeManager.Instance.SelectedTheme.Id, StringComparison.OrdinalIgnoreCase)) ?? themes.FirstOrDefault();

                var perfs = new CcNamedItem[]
                {
                    new("Eco", "Eco"),
                    new("Balanced", tr ? "Dengeli" : "Balanced"),
                    new("Smooth", tr ? "Akıcı" : "Smooth"),
                    new("Custom", tr ? "Özel" : "Custom")
                };
                CcPerfCombo.ItemsSource = perfs;
                string curPerf = _serviceHub.Performance.CurrentPolicy.Mode.ToString();
                CcPerfCombo.SelectedItem = perfs.FirstOrDefault(p => p.Id.Equals(curPerf, StringComparison.OrdinalIgnoreCase)) ?? perfs[1];
            }
            RebuildQuickActionTiles();
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void RebuildQuickActionTiles()
    {
        if (!IsInitialized) return;
        bool tr = LocalizationService.Instance.IsTurkish;
        DynamicQuickActionsGrid.Children.Clear();
        QuickActionsCustomizerList.Children.Clear();

        var actions = _cc2Controller is not null
            ? _cc2Controller.GetOrderedActions(includeHidden: false, tr)
            : ControlCenter2Controller.DefaultCatalog;

        foreach (var act in actions)
        {
            string label = act.Id == ControlCenter2Controller.ActionNetwork && _lastConnectivity.NetworkConnected
                ? _lastConnectivity.NetworkLabel
                : (tr ? act.TitleTr : act.TitleEn);
            bool highlighted = act.IsActive ||
                               (act.Id == ControlCenter2Controller.ActionBluetooth && _lastConnectivity.BluetoothAvailable) ||
                               (act.Id == ControlCenter2Controller.ActionNetwork && _lastConnectivity.NetworkConnected);

            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var iconPath = new System.Windows.Shapes.Path
            {
                Data = TryFindResource(act.IconKey) as Geometry ?? (Geometry)FindResource("IconSpark"),
                Stroke = (Brush)FindResource(highlighted ? "AccentBrush" : "SecondaryBrush"),
                StrokeThickness = 1.35,
                StrokeStartLineCap = PenLineCap.Round
            };
            var canvas = new Canvas { Width = 16, Height = 16 };
            canvas.Children.Add(iconPath);
            stack.Children.Add(new Viewbox { Width = 13, Height = 13, Margin = new Thickness(0, 0, 0, 3), Child = canvas });
            stack.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 10,
                Foreground = (Brush)FindResource(highlighted ? "TextBrush" : "SecondaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrEmpty(act.Subtitle))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = act.Subtitle,
                    FontSize = 9,
                    Foreground = (Brush)FindResource(highlighted ? "AccentBrush" : "InactiveBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            var btn = new Button
            {
                Style = (Style)FindResource("SurfaceButtonStyle"),
                Padding = new Thickness(4, 7, 4, 7),
                Margin = new Thickness(2),
                Tag = act.Id,
                Content = stack,
                AllowDrop = _customizerOpen
            };
            btn.Click += QuickActionTile_Click;
            if (_customizerOpen)
            {
                btn.ToolTip = tr ? "Sıralamak için sürükleyip bırakın" : "Drag and drop to reorder";
                btn.PreviewMouseLeftButtonDown += QuickActionDrag_MouseDown;
                btn.PreviewMouseMove += QuickActionDrag_MouseMove;
                btn.DragOver += QuickActionDrop_DragOver;
                btn.Drop += QuickActionDrop_Drop;
            }
            DynamicQuickActionsGrid.Children.Add(btn);
        }

        if (_cc2Controller is not null && _customizerOpen)
        {
            var all = _cc2Controller.GetOrderedActions(includeHidden: true, tr);
            for (int i = 0; i < all.Count; i++)
            {
                var item = all[i];
                string id = item.Id;

                var rowBorder = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(4, 2, 4, 2),
                    Margin = new Thickness(0, 1.5, 0, 1.5),
                    Background = Brushes.Transparent,
                    Tag = id,
                    AllowDrop = true
                };
                rowBorder.PreviewMouseLeftButtonDown += QuickActionDrag_MouseDown;
                rowBorder.PreviewMouseMove += QuickActionDrag_MouseMove;
                rowBorder.DragOver += QuickActionDrop_DragOver;
                rowBorder.Drop += QuickActionDrop_Drop;

                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var dragHandle = new TextBlock
                {
                    Text = "≡",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("InactiveBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(2, 0, 7, 0),
                    Cursor = Cursors.SizeAll,
                    ToolTip = tr ? "Sıralamak için sürükle" : "Drag to reorder"
                };
                row.Children.Add(dragHandle);

                var cb = new CheckBox
                {
                    Content = tr ? item.TitleTr : item.TitleEn,
                    IsChecked = item.IsVisible,
                    Foreground = (Brush)FindResource("TextBrush"),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center
                };
                cb.Checked += (_, _) => _cc2Controller.SetQuickActionHidden(id, false);
                cb.Unchecked += (_, _) => _cc2Controller.SetQuickActionHidden(id, true);
                Grid.SetColumn(cb, 1);
                row.Children.Add(cb);

                var upBtn = new Button { Style = (Style)FindResource("GhostButtonStyle"), Content = "▲", FontSize = 9.5, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(2, 0, 2, 0), IsEnabled = i > 0 };
                upBtn.Click += (_, _) => _cc2Controller.MoveQuickAction(id, -1);
                Grid.SetColumn(upBtn, 2);
                row.Children.Add(upBtn);

                var downBtn = new Button { Style = (Style)FindResource("GhostButtonStyle"), Content = "▼", FontSize = 9.5, Padding = new Thickness(6, 2, 6, 2), IsEnabled = i < all.Count - 1 };
                downBtn.Click += (_, _) => _cc2Controller.MoveQuickAction(id, +1);
                Grid.SetColumn(downBtn, 3);
                row.Children.Add(downBtn);

                rowBorder.Child = row;
                QuickActionsCustomizerList.Children.Add(rowBorder);
            }
        }
    }

    private void QuickActionDrag_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string actionId })
        {
            _dragStartPoint = e.GetPosition(this);
            _draggingQuickActionId = actionId;
        }
    }

    private void QuickActionDrag_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || string.IsNullOrEmpty(_draggingQuickActionId))
            return;

        Point pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        string id = _draggingQuickActionId;
        _draggingQuickActionId = null;
        if (sender is DependencyObject dragSource)
        {
            DragDrop.DoDragDrop(dragSource, new DataObject("IK4RUS.QuickActionId", id), DragDropEffects.Move);
        }
    }

    private void QuickActionDrop_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent("IK4RUS.QuickActionId") ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void QuickActionDrop_Drop(object sender, DragEventArgs e)
    {
        if (_cc2Controller is null || !e.Data.GetDataPresent("IK4RUS.QuickActionId")) return;
        if (e.Data.GetData("IK4RUS.QuickActionId") is not string draggedId) return;
        if (sender is not FrameworkElement { Tag: string targetId }) return;
        if (string.Equals(draggedId, targetId, StringComparison.OrdinalIgnoreCase)) return;

        var all = _cc2Controller.GetOrderedActions(includeHidden: true, LocalizationService.Instance.IsTurkish);
        int targetIdx = -1;
        for (int i = 0; i < all.Count; i++)
        {
            if (string.Equals(all[i].Id, targetId, StringComparison.OrdinalIgnoreCase))
            {
                targetIdx = i;
                break;
            }
        }
        if (targetIdx >= 0)
        {
            _cc2Controller.ReorderQuickAction(draggedId, targetIdx);
            RebuildQuickActionTiles();
        }
        e.Handled = true;
    }

    private void QuickActionTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string actionId }) return;
        if (_cc2Controller is not null)
        {
            var (handled, msg) = _cc2Controller.ExecuteQuickAction(actionId, LocalizationService.Instance.IsTurkish);
            if (handled && !string.IsNullOrWhiteSpace(msg))
                NotificationRequested?.Invoke(msg);
            if (actionId is ControlCenter2Controller.ActionBluetooth or ControlCenter2Controller.ActionNetwork or ControlCenter2Controller.ActionDisplay or ControlCenter2Controller.ActionSound)
                CloseDrawer();
            else
                RebuildControlCenter2Deck();
        }
        else
        {
            string? uri = WindowsSettingsDeepLinkResolver.ResolveUri(actionId);
            if (uri is not null)
            {
                SystemQuickControlsService.OpenWindowsSettingsUri(uri);
                CloseDrawer();
            }
            else if (actionId == ControlCenter2Controller.ActionAppearance)
            {
                CloseDrawer();
                OpenAppearanceSettingsRequested?.Invoke();
            }
        }
    }

    private void BtnCustomizeQuickActions_Click(object sender, RoutedEventArgs e)
    {
        _customizerOpen = !_customizerOpen;
        QuickActionsCustomizerHost.Visibility = _customizerOpen ? Visibility.Visible : Visibility.Collapsed;
        bool tr = LocalizationService.Instance.IsTurkish;
        BtnCustomizeQuickActions.Content = _customizerOpen ? (tr ? "Bitti" : "Done") : (tr ? "Düzenle" : "Customize");
        RebuildQuickActionTiles();
    }

    private void BtnResetQuickActions_Click(object sender, RoutedEventArgs e)
    {
        _cc2Controller?.ResetQuickActionsToDefault();
        RebuildQuickActionTiles();
    }

    private void CcProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _cc2Controller is null || CcProfileCombo.SelectedItem is not CcNamedItem item) return;
        if (_cc2Controller.SelectProfile(item.Id))
            NotificationRequested?.Invoke($"Profil · {item.Label}");
    }

    private void CcThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CcThemeCombo.SelectedItem is not CcNamedItem item) return;
        ThemeManager.Instance.SelectTheme(item.Id, persist: true, transitionMs: 220);
        NotificationRequested?.Invoke($"Tema · {item.Label}");
    }

    private void CcPerfCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _cc2Controller is null || CcPerfCombo.SelectedItem is not CcNamedItem item) return;
        if (Enum.TryParse<PerformanceMode>(item.Id, ignoreCase: true, out var mode))
        {
            _cc2Controller.SetPerformanceMode(mode);
            NotificationRequested?.Invoke($"Performans · {item.Label}");
        }
    }

    private void SysMonToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        SetSystemMonitorExpanded(!_sysMonExpanded, notifyHost: true);
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (_isOpen) CloseDrawer();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _isOpen)
        {
            e.Handled = true;
            CloseDrawer();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_cc2Controller is not null)
            _cc2Controller.QuickActionsChanged -= OnQuickActionsChanged;
        if (SystemMonitorHost.Content is IDisposable disposableMonitor)
            disposableMonitor.Dispose();
        _audioService.EndpointsChanged -= OnAudioEndpointsChanged;
        LocalizationService.Instance.LanguageChanged -= RefreshLocalizedLabels;
        _sessionRefreshTimer.Stop();
        _appSessions.Clear();
        base.OnClosed(e);
    }
}
