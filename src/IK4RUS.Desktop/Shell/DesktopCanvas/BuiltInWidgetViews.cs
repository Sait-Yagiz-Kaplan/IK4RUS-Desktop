using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IK4RUS.Desktop.Animation;
using IK4RUS.Desktop.Core.Audio;
using IK4RUS.Desktop.Core.ControlCenter;
using IK4RUS.Desktop.Core.Focus;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Widgets;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Controls;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using IK4RUS.Desktop.Shell.DynamicCore;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Shell.DesktopCanvas;

/// <summary>
/// Full V1.0 interactive, theme-aware WPF view suite implementing ALL 18 widgets (Section 7):
/// 01 Clock (6 designs), 02 Calendar, 03 Weather, 04 Pomodoro, 05 Countdown, 06 Timer,
/// 07 Media, 08 Visualizer, 09 System Monitor, 10 Network, 11 Storage, 12 Tasks,
/// 13 Sticky Notes, 14 App Dock, 15 Quick Folders, 16 Audio Mixer, 17 Photo Frame, 18 Battery.
/// Every widget subscribes exclusively to centralized services / shared atomic stores,
/// supports live ApplyTheme across all 16 themes (including Porcelain light theme), and disposes cleanly.
/// </summary>
public static class BuiltInWidgetViews
{
    public static IWidgetView Create(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        return config.WidgetTypeId.ToLowerInvariant() switch
        {
            "clock" => new ClockWidgetView(config, hub),
            "calendar" => new CalendarWidgetView(config, hub),
            "weather" => new WeatherWidgetView(config, hub),
            "pomodoro" => new PomodoroWidgetView(config, hub),
            "countdown" => new CountdownWidgetView(config, hub),
            "timer" => new TimerWidgetView(config, hub),
            "media" => new MediaWidgetView(config, hub),
            "lyrics" => new LyricsWidgetView(config, hub),
            "visualizer" => new VisualizerWidgetView(config, hub),
            "system-monitor" => new SystemMonitorWidgetView(config, hub),
            "network" => new NetworkWidgetView(config, hub),
            "storage" => new StorageWidgetView(config, hub),
            "tasks" => new TasksWidgetView(config, hub),
            "sticky-notes" => new StickyNotesWidgetView(config, hub),
            "app-dock" => new AppDockWidgetView(config, hub),
            "quick-folders" => new QuickFoldersWidgetView(config, hub),
            "audio-mixer" => new AudioMixerWidgetView(config, hub),
            "photo-frame" => new PhotoFrameWidgetView(config, hub),
            "battery" => new BatteryWidgetView(config, hub),
            _ => new GenericServiceWidgetView(config, hub)
        };
    }
}
