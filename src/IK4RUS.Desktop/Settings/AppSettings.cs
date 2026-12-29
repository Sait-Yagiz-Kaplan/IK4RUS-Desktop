namespace IK4RUS.Desktop.Settings;

/// <summary>
/// Backward-compatible settings schema for IK4RUS Desktop V0.1 .. V0.3.5.
/// All V0.3.5 properties carry clean defaults so existing settings.json files migrate seamlessly
/// without losing favorites, recents, custom commands, language, themes, or monitor preferences.
/// </summary>
public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 7;

    // Language ("tr" Turkish default, "en" English option)
    public string Language { get; set; } = "tr";

    // Hotkeys
    public string CommandSpaceModifiers { get; set; } = "Alt";
    public string CommandSpaceKey { get; set; } = "Space";
    public bool AllowHotkeyFallback { get; set; } = true;

    public string RepositionModifiers { get; set; } = "Alt+Shift";
    public string RepositionKey { get; set; } = "R";

    public string ControlCenterModifiers { get; set; } = "Ctrl+Alt";
    public string ControlCenterKey { get; set; } = "Space";

    // Dynamic Core
    public bool ShowDynamicCore { get; set; } = true;
    public string DynamicCorePlacement { get; set; } = "Primary"; // Primary | Cursor | Specific
    public string PreferredMonitorDevice { get; set; } = string.Empty;
    public bool AutoHideOnFullscreen { get; set; } = true;
    public string FullscreenBehavior { get; set; } = "HideCompletely"; // HideCompletely | MediaNoticesOnly | KeepVisible

    // V0.2 Dynamic Core Geometry & Behavior
    public double MusicCompactWidthDip { get; set; } = 328.0;  // 280..360
    public double MusicExpandedWidthDip { get; set; } = 476.0; // 440..520
    public double DynamicCoreTopOffsetDip { get; set; } = 12.0; // 4..40
    public bool ShowClockInMusicCompact { get; set; } = false;
    public bool UseAlbumAccentColor { get; set; } = true;
    public int VolumeWheelStepPercent { get; set; } = 2;       // 1..10
    public int NotificationDurationMs { get; set; } = 2600;    // 2000..4000
    public int PauseIdleDelaySeconds { get; set; } = 15;       // 5..120

    // V0.2 / V1.0 / V1.3 Visualizer Personalization & Studio 2.0
    public string VisualizerMode { get; set; } = "Bars"; // DotMatrix | Bars | Waveform
    public string ActiveVisualizerPresetId { get; set; } = "builtin-spectrum-bars";
    public int VisualizerCompactBands { get; set; } = 8;  // 6..10
    public int VisualizerExpandedBands { get; set; } = 20; // 12..24
    public int VisualizerExpandedFps { get; set; } = 30;  // 15 | 30 | 60
    public int VisualizerFftSize { get; set; } = 1024;    // 512 | 1024 | 2048
    public float VisualizerSensitivity { get; set; } = 1.0f; // 0.25..3.0
    public float VisualizerBassBoost { get; set; } = 1.0f;   // 0.5..2.5
    public bool VisualizerPeakHoldEnabled { get; set; } = true;

    // Appearance, Accent & Motion
    public bool EnableDwmBackdrop { get; set; } = true;
    public bool ReduceMotion { get; set; } = false;
    public bool EnableParallax { get; set; } = true;
    public double PanelOpacity { get; set; } = 0.90;           // V0.3.5: 0.65..1.0, default 0.90
    public string AnimationSpeed { get; set; } = "Normal";     // Fast | Normal | Relaxed
    public string AccentPreset { get; set; } = "Pistachio";    // Legacy V0.2 compatibility
    public string CustomAccentHex { get; set; } = "#B5F5A2";

    // V0.3.5 Command Space Full-Screen Backdrop Personalization
    public string BackdropEffectMode { get; set; } = "BlurDim";       // Off | Dim | Blur | BlurDim | Acrylic
    public double BackdropBlurRadius { get; set; } = 18.0;            // 0..40, default 18
    public int BackdropDimPercent { get; set; } = 35;                 // 0..80, default 35
    public int CommandSpaceOpenDurationMs { get; set; } = 220;        // 100..500, default 220
    public int CommandSpaceCloseDurationMs { get; set; } = 170;       // 100..400, default 170
    public bool BackdropThemeTint { get; set; } = false;              // Subtle theme-tinted backdrop highlight
    public int ShadowIntensityPercent { get; set; } = 62;             // 0..100, default 62
    public string BackdropMonitorScope { get; set; } = "ActiveMonitor"; // ActiveMonitor | AllMonitors

    // V0.3 / V1.0 / V1.3 / V1.4 Theme Studio 2.0 & Dynamic Themes
    public string SelectedThemeId { get; set; } = "pistachio";
    public string AlbumSyncScope { get; set; } = "MusicPlayerOnly"; // Off | MusicPlayerOnly | DynamicCore | WholeApp
    public bool EnableWallpaperSync { get; set; } = false;
    public bool WallpaperSyncFollowCoreMonitor { get; set; } = true;
    public bool EnableWindowsAccentSync { get; set; } = false;
    public bool EnableTimeBasedTheme { get; set; } = false;
    public string TimeBasedDayThemeId { get; set; } = "porcelain";
    public string TimeBasedNightThemeId { get; set; } = "pistachio";
    public int TimeBasedDayStartHour { get; set; } = 7;
    public int TimeBasedNightStartHour { get; set; } = 20;
    public bool OledPureBlackMode { get; set; } = false;
    public bool UseGradientAccent { get; set; } = false;
    public string ThemeFontFamily { get; set; } = "Inter";
    public double ThemeFontScale { get; set; } = 1.0;
    public string ThemeIconStyle { get; set; } = "Outline";
    public int ThemeGlassIntensityPercent { get; set; } = 55;
    public string ThemeAnimationStyle { get; set; } = "Balanced";
    public List<string> FavoriteThemeIds { get; set; } = [];
    public List<string> FavoriteWidgetTypeIds { get; set; } = [];
    public Dictionary<string, string> MonitorThemeOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // V0.3 Dynamic Core Sizing & Placement
    public string DynamicCoreSizePreset { get; set; } = "Normal"; // Small | Normal | Large
    public string DynamicCoreHorizontalAnchor { get; set; } = "TopCenter"; // TopLeft | TopCenter | TopRight
    public int DynamicCoreHoverDelayMs { get; set; } = 140; // 0..600
    public bool DynamicCoreAutoHide { get; set; } = false;
    public bool DynamicCoreGameMode { get; set; } = true;
    public bool DynamicCoreMiddleClickPlayPause { get; set; } = true;

    // V1.0 / V1.3 Dynamic Core 2.0 & 3.0 (Section 5)
    public string DynamicCoreDisplayMode { get; set; } = "Classic"; // Minimal | Classic | Extended | Floating | Auto
    public double? DynamicCoreFloatingLeftDip { get; set; }
    public double? DynamicCoreFloatingTopDip { get; set; }
    public bool DynamicCoreFloatingEdgeSnap { get; set; } = true;
    public List<string> DynamicCoreExtendedSlots { get; set; } = ["Clock", "Media", "Telemetry"];
    public string DynamicCorePausedMediaPolicy { get; set; } = "HideAfterDelay"; // HideAfterDelay | StayCompact | HideImmediately
    public string? DynamicCorePinnedMediaSource { get; set; }
    public bool EnableLocalLrcLyrics { get; set; } = false;
    public List<string> DisabledNotificationKinds { get; set; } = [];
    public bool DynamicCoreClockShowSeconds { get; set; } = false;
    public bool DynamicCoreClockShowDate { get; set; } = false;
    public string DynamicCoreWheelAction { get; set; } = "Volume"; // Volume | CycleMode | None
    public string DynamicCoreMiddleClickAction { get; set; } = "PlayPauseOrMute"; // PlayPauseOrMute | Mute | ControlCenter | None
    public string DynamicCoreRightClickAction { get; set; } = "ContextMenu"; // ContextMenu | ControlCenter | Settings
    public string DynamicCoreDoubleClickAction { get; set; } = "CommandSpace"; // CommandSpace | ControlCenter | Settings | None
    public bool DynamicCoreGamingMoveOtherMonitor { get; set; } = false;

    // V0.3 / V0.3.5 / V2.0 Productivity Module Toggles (independent — disabled modules consume zero background resources)
    public bool EnableShelfModule { get; set; } = true;
    public bool ShelfAutoShowOnEdgeDrag { get; set; } = true;
    public bool ShelfDisableAutoOpenInFullscreen { get; set; } = true;
    public string ShelfEdge { get; set; } = "Right"; // Left | Right
    public Dictionary<string, string> ShelfEdgeByMonitor { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string ShelfSizePreset { get; set; } = "Normal"; // Compact | Normal | Large
    public string ShelfVerticalAnchor { get; set; } = "Center"; // Top | Center | Bottom
    public string ShelfOpenBehavior { get; set; } = "EdgeDragAndHotkey"; // EdgeDragAndHotkey | HotkeyOnly | CoreAndEdgeDrag
    public int ShelfEdgeDwellMs { get; set; } = 300; // 120..800
    public bool ShelfPersistPinnedShelves { get; set; } = false; // Opt-in reference-only local persistence
    public bool ShelfPersistTemporaryShelves { get; set; } = false; // Opt-in reference-only local persistence
    public string ShelfModifiers { get; set; } = "Alt+Shift";
    public string ShelfKey { get; set; } = "S";

    // V0.3 / V2.0 Clipboard Privacy-First Defaults (STRICTLY OFF by default!)
    public bool EnableClipboardHistory { get; set; } = false;
    public bool ClipboardPersistEncrypted { get; set; } = false; // Opt-in DPAPI local storage
    public bool ClipboardIncognitoMode { get; set; } = false;
    public bool ClipboardScreenSecrets { get; set; } = true;     // Screen known API tokens/private keys/passwords
    public int ClipboardMaxItems { get; set; } = 80;             // 10..500
    public int ClipboardRetentionDays { get; set; } = 7;         // 1..90
    public int ClipboardRetentionHours { get; set; } = 0;        // 0 = use ClipboardRetentionDays; 1..168 = hour expiry
    public List<string> ClipboardExcludedApps { get; set; } =
    [
        "KeePass", "KeePassXC", "1Password", "Bitwarden", "Dashlane", "LastPass", "Enpass"
    ];
    public string ClipboardModifiers { get; set; } = "Alt";
    public string ClipboardKey { get; set; } = "V";

    // V0.3 Quick Preview
    public bool EnableQuickPreview { get; set; } = true;

    // V0.3 Workspaces
    public bool EnableWorkspacesModule { get; set; } = true;
    public string WorkspacesModifiers { get; set; } = "Alt+Shift";
    public string WorkspacesKey { get; set; } = "W";

    // Search
    public string WebSearchTemplate { get; set; } = "https://www.google.com/search?q={query}";

    // V1.0 Centralized Services, Desktop Canvas, Profiles, Privacy & Onboarding (Schema v6)
    public string PerformanceProfile { get; set; } = "Balanced"; // Eco | Balanced | Smooth | Custom
    public string ActiveProfileId { get; set; } = "desktop";
    public string ActiveLayoutId { get; set; } = "default";
    public bool EnableDesktopCanvas { get; set; } = true;
    public bool DesktopWidgetsVisible { get; set; } = true;
    public int CanvasGridStepDip { get; set; } = 8; // 4 | 8 | 16 | 24
    public string CanvasEditModifiers { get; set; } = "Alt+Shift";
    public string CanvasEditKey { get; set; } = "E";
    public bool EnableNetworkWeather { get; set; } = false;  // Privacy-first: opt-in network features
    public bool EnableNetworkCurrency { get; set; } = false;
    public bool FirstRunCompleted { get; set; } = false;
    public string ActiveDesktopTemplateId { get; set; } = "clean";

    // V1.0 Control Center 2.0 Quick Action Customization (Section 14)
    public List<string> ControlCenterQuickActionOrder { get; set; } = [];
    public List<string> ControlCenterHiddenQuickActions { get; set; } = [];

    // V1.0 Windows Integrations (Section 15 — opt-in & reversible)
    public bool StartWithWindows { get; set; } = false;
    public bool EnableExplorerContextMenuShelf { get; set; } = false;
    public bool EnableExplorerContextMenuQuickPreview { get; set; } = false;
    public bool EnableExplorerContextMenuWallpaper { get; set; } = false;
    public bool EnableExplorerContextMenuOpenTheme { get; set; } = false;

    // V1.0 Focus System (Section 9)
    public int FocusDefaultWorkMinutes { get; set; } = 25;
    public int FocusShortBreakMinutes { get; set; } = 5;
    public int FocusLongBreakMinutes { get; set; } = 15;
    public int FocusSessionsBeforeLongBreak { get; set; } = 4;
    public int FocusDailyGoalMinutes { get; set; } = 120;
    public bool FocusAutoTransition { get; set; } = true;
    public bool FocusFilterNotifications { get; set; } = true;
    public bool FocusRestorePriorProfile { get; set; } = true;

    // V2.0 Stage 1 — Lyrics Engine (strictly opt-in online LRCLIB lookup; OFF by default!)
    public bool EnableLyricsModule { get; set; } = true;
    public bool EnableLrclibOnlineLookup { get; set; } = false;
    public bool ShowLyricsInDynamicCore { get; set; } = true;
    public int LyricsGlobalOffsetMs { get; set; } = 0; // -15000..15000
    public int LyricsCacheMaxEntries { get; set; } = 120; // 16..500

    // V2.0 Stage 1 — Smart Download Manager (Known Folder + optional extra dirs; zero auto-move/delete)
    public bool EnableSmartDownloadManager { get; set; } = true;
    public bool DownloadsWatchKnownFolder { get; set; } = true;
    public List<string> DownloadsExtraDirectories { get; set; } = [];

    // V2.0 Stage 2 — Audio Focus (strictly opt-in; default DISABLED!)
    public bool EnableAudioFocus { get; set; } = false;
    public bool AudioFocusAutoDuck { get; set; } = false;
    public bool AudioFocusRememberVolumes { get; set; } = false;
    public int AudioFocusDuckReductionPercent { get; set; } = 55; // 10..90
    public int AudioFocusMinDuckedVolumePercent { get; set; } = 8; // 0..50
    public List<string> AudioFocusPriorityApps { get; set; } = ["Discord", "Teams", "Zoom"];
    public List<string> AudioFocusExcludedApps { get; set; } = [];

    // V2.0 Stage 2 — Notification Hub (local hub + opt-in Windows UserNotificationListener bridge OFF by default)
    public bool EnableNotificationHub { get; set; } = true;
    public bool NotificationHubPersistHistory { get; set; } = true;
    public int NotificationHubMaxItems { get; set; } = 200; // 20..1000
    public int NotificationHubRetentionDays { get; set; } = 14; // 1..90
    public bool NotificationHubQuietOnGaming { get; set; } = true;
    public bool NotificationHubQuietOnFocus { get; set; } = true;
    public bool NotificationHubManualQuietMode { get; set; } = false;
    public bool EnableWindowsNotificationBridge { get; set; } = false; // Strictly opt-in; requires package identity + consent
    public string NotificationHubModifiers { get; set; } = "Alt+Shift";
    public string NotificationHubKey { get; set; } = "N";

    // V2.0 Stage 3 — App Switcher 2.0 (NEVER disables Windows Alt+Tab)
    public bool EnableAppSwitcher { get; set; } = true;
    public string AppSwitcherModifiers { get; set; } = "Alt+Shift";
    public string AppSwitcherKey { get; set; } = "Q";
    public string AppSwitcherDefaultGroupMode { get; set; } = "Mru"; // Mru | Monitor | App

    // V2.0 Stage 3 — Optional Standalone IK4RUS Dock (STRICTLY OFF by default; reversible; never touches Explorer/taskbar)
    public bool EnableStandaloneDock { get; set; } = false;
    public string DockEdge { get; set; } = "Bottom"; // Bottom | Top | Left | Right
    public string DockMonitorDevice { get; set; } = string.Empty;
    public int DockIconSizeDip { get; set; } = 44; // 32..68
    public bool DockMagnificationEnabled { get; set; } = true;
    public double DockMagnificationScale { get; set; } = 1.28; // 1.0..1.65
    public bool DockAutoHide { get; set; } = false;
    public bool DockHideInFullscreen { get; set; } = true;
    public string DockMaterial { get; set; } = "Glass"; // Glass | Smoked | Acrylic
    public double DockOpacity { get; set; } = 0.90; // 0.60..1.0
    public bool DockShowRunningApps { get; set; } = true;

    // V2.0 Stage 3 — Universal PiP (Safe DWM live-thumbnail mode first; zero unsafe reparenting)
    public bool EnableUniversalPip { get; set; } = true;
    public string PipModifiers { get; set; } = "Alt+Shift";
    public string PipKey { get; set; } = "P";
    public double PipDefaultOpacity { get; set; } = 0.98; // 0.30..1.0
    public bool PipDefaultLockAspect { get; set; } = true;
    public bool PipDefaultTopmost { get; set; } = true;
    public bool PipDefaultSnapToEdges { get; set; } = true;

    // V2.0 Stage 4 — Screen Capture Studio (explicit user-triggered only)
    public bool EnableScreenCaptureStudio { get; set; } = true;
    public string CaptureModifiers { get; set; } = "Alt+Shift";
    public string CaptureKey { get; set; } = "X";
    public string CaptureDefaultFormat { get; set; } = "Png"; // Png | Jpeg | Webp (only if WIC supported)
    public int CaptureJpegQuality { get; set; } = 92; // 50..100
    public bool CaptureIncludeCursor { get; set; } = false;
    public string CaptureOutputDirectory { get; set; } = string.Empty;

    // V2.0 Stage 4 — Screen Recorder & Instant Replay (strictly opt-in; Instant Replay & Audio OFF by default!)
    public bool EnableScreenRecorder { get; set; } = true;
    public bool RecorderPreferHardwareEncode { get; set; } = true;
    public int RecorderDefaultFps { get; set; } = 30;
    public int RecorderDefaultBitrateMbps { get; set; } = 8;
    public bool RecorderIncludeSystemAudio { get; set; } = false; // Explicit separate opt-in
    public bool RecorderIncludeMicrophone { get; set; } = false;  // Explicit separate opt-in
    public string RecorderOutputDirectory { get; set; } = string.Empty;
    public bool EnableInstantReplay { get; set; } = false; // STRICTLY OFF by default
    public int InstantReplayDurationSeconds { get; set; } = 30; // 15 | 30 | 60 | 120
    public int InstantReplayMaxMemoryMb { get; set; } = 128; // Bounded RAM cap
    public int InstantReplayMaxDiskMb { get; set; } = 512;   // Bounded disk spillover cap
    public string InstantReplayModifiers { get; set; } = "Alt+Shift";
    public string InstantReplayKey { get; set; } = "F10";

    // V3.0-DEV.1 / DEV.2 Modules (STRICTLY opt-in OFF by default; independent toggles; zero background resources when disabled)
    public bool EnableDesktopLayoutMemory { get; set; } = false;
    public bool EnableDesktopSpaces { get; set; } = false;
    public string ActiveDesktopSpaceId { get; set; } = "main";
    public bool EnableWorkspaceMemory { get; set; } = false;
    public bool WorkspaceMemoryRequireExplicitConfirm { get; set; } = true;
    public bool WorkspaceMemoryAutoPromptStartup { get; set; } = false;
    public bool EnableMouseGestures { get; set; } = false;
    public bool EnableQuickWheel { get; set; } = false;
    public int QuickWheelWedgeCount { get; set; } = 8; // 4 | 6 | 8 | 12
    public string QuickWheelActivationTrigger { get; set; } = "MiddleButtonHold";
    public bool EnableSmartCorners { get; set; } = false;
    public bool EnableSpotlightCursor { get; set; } = false;

    // V3.0-DEV.3 Modules (STRICTLY opt-in OFF by default; independent toggles; zero background work when disabled)
    public bool EnableGamingMode { get; set; } = false;
    public string GamingDetectionMode { get; set; } = "FullscreenAndAllowlist"; // ManualOnly | AllowlistOnly | FullscreenAndAllowlist
    public bool EnableDynamicWallpaper { get; set; } = false;
    public bool EnableAmbientLighting { get; set; } = false;
    public string AmbientLightingTargetMonitor { get; set; } = string.Empty;
    public string AmbientLightingScope { get; set; } = "DynamicCore"; // DynamicCore | WholeApp | AccentPreviewOnly
    public double AmbientLightingSampleRateHz { get; set; } = 2.0;

    // V3.0-DEV.4 Modules (STRICTLY opt-in OFF by default for new modules; Universal Preview reuses EnableQuickPreview)
    public bool EnableWindowPeek { get; set; } = false;
    public string WindowPeekModifiers { get; set; } = "Alt+Shift";
    public string WindowPeekKey { get; set; } = "K";
    public int UniversalPreviewMaxTextKb { get; set; } = 256; // 64..1024 KB bounded read-only cap
    public bool UniversalPreviewEnableTableView { get; set; } = true;
    public bool UniversalPreviewEnableArchiveListing { get; set; } = true;
    public bool EnableSmartFolders { get; set; } = false;
    public bool SmartFoldersEnableWatching { get; set; } = false;

    // V3.0-DEV.5 Modules (STRICTLY opt-in OFF by default; lazy; zero background resources when disabled)
    public bool EnableAutomationStudio { get; set; } = false;
    public bool EnablePerformanceOverlay { get; set; } = false;
    public bool PerformanceOverlayClickThrough { get; set; } = false;
    public string PerformanceOverlayGamingBehavior { get; set; } = "SuspendOverlay";

    // V3.0-DEV.8 Central Shortcut Management & Compatibility (preserves 100% of existing DEV.7 assignments by default)
    public HashSet<string> DisabledGlobalShortcutIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ClearedGlobalShortcutIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> LocalShortcutOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> DisabledLocalShortcutIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ClearedLocalShortcutIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool SuppressGlobalHotkeysInGamingMode { get; set; } = false; // Strictly opt-in OFF by default
    public string ShortcutKeyboardLayoutPreference { get; set; } = "AutoDetect"; // AutoDetect | TurkishQ | TurkishF | EnglishUs

    // Persisted user data
    public List<FavoriteEntry> Favorites { get; set; } = [];
    public List<RecentLaunchEntry> RecentLaunches { get; set; } = [];
    public List<CustomCommandEntry> CustomCommands { get; set; } = [];
    public Dictionary<string, string> CommandSpaceCustomAliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class FavoriteEntry
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string Kind { get; set; } = "App";
    public string Target { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string? CustomIconKey { get; set; }
}

public sealed class RecentLaunchEntry
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string Kind { get; set; } = "App";
    public string Target { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string? CustomIconKey { get; set; }
    public DateTime LastLaunchedUtc { get; set; } = DateTime.UtcNow;
    public int LaunchCount { get; set; } = 1;
}

public sealed class CustomCommandEntry
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
}
