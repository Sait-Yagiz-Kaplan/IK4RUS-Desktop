using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using IK4RUS.Desktop.Launcher;

namespace IK4RUS.Desktop.DesignSystem;

/// <summary>
/// Resolves a LaunchItem's unique CustomIconKey (or Target/Id/Kind semantic inference) directly
/// to a distinct Geometry resource so every Command Space system action & favorite renders its own
/// crisp, meaningful vector glyph (Monitor, Speaker, Network, Bluetooth, Power, Disk, Palette, Gear,
/// Performance Graph, Refresh, Folder) and never collapses onto a generic fallback icon.
/// </summary>
public sealed class IconKeyToGeometryConverter : IMultiValueConverter
{
    public static string ResolveIconKey(string? customKey, LaunchItemKind kind, string? target = null, string? id = null)
    {
        if (!string.IsNullOrWhiteSpace(customKey))
            return customKey;

        string inferred = InferFromTargetOrId(target, id);
        if (!string.IsNullOrEmpty(inferred))
            return inferred;

        return kind switch
        {
            LaunchItemKind.App => "IconApp",
            LaunchItemKind.Folder => "IconFolder",
            LaunchItemKind.File => "IconDocuments",
            LaunchItemKind.Setting => "IconSettings",
            LaunchItemKind.WebSearch => "IconWeb",
            LaunchItemKind.CustomCommand => "IconCommand",
            LaunchItemKind.Calculator => "IconCalc",
            _ => "IconAction"
        };
    }

    public static string InferFromTargetOrId(string? target, string? id)
    {
        string t = (target ?? string.Empty).Trim().ToLowerInvariant();
        string i = (id ?? string.Empty).Trim().ToLowerInvariant();

        if (t.Contains("ms-settings:display") || i.Contains(":display")) return "IconMonitor";
        if (t.Contains("ms-settings:sound") || i.Contains(":sound")) return "IconVolume";
        if (t.Contains("ms-settings:network") || i.Contains(":network")) return "IconNetwork";
        if (t.Contains("ms-settings:bluetooth") || i.Contains(":bluetooth")) return "IconBluetooth";
        if (t.Contains("ms-settings:power") || i.Contains(":power")) return "IconPower";
        if (t.Contains("ms-settings:storage") || i.Contains(":storage")) return "IconStorage";
        if (t.Contains("ms-settings:personalization") || i.Contains(":personalization")) return "IconPalette";
        if (t.Contains("ms-settings:windowsupdate") || i.Contains(":update")) return "IconUpdate";
        if (t.Contains("ms-settings:privacy") || i.Contains(":privacy")) return "IconShield";
        if (t.Contains("ms-settings:gaming") || i.Contains(":gaming")) return "IconGaming";
        if (t.Contains("ms-settings:about") || i.Contains(":about")) return "IconInfo";
        if (t.Contains("ms-settings:apps") || i.Contains(":apps")) return "IconApp";
        if (t == "ms-settings:" || i == "quick:win-settings") return "IconWindows";
        if (t.Contains("ik4rus://settings") || i == "action:ik4rus-settings") return "IconSettings";
        if (t.Contains("taskmgr") || i.Contains("taskmgr")) return "IconActivity";
        if (t.Contains("ms-screenclip") || i.Contains("snip")) return "IconCrop";
        if (t.EndsWith("explorer.exe") || i.Contains("explorer")) return "IconFolder";
        if (i == "quick:desktop") return "IconDesktop";
        if (i == "quick:downloads") return "IconDownloads";
        if (i == "quick:documents") return "IconDocuments";
        if (t.StartsWith("ik4rus://theme")) return "IconPalette";
        if (t.StartsWith("ik4rus://shelf")) return "IconShelf";
        if (t.StartsWith("ik4rus://clipboard")) return "IconClipboard";
        if (t.StartsWith("ik4rus://workspace")) return "IconWorkspace";
        if (t.StartsWith("ik4rus://system-monitor")) return "IconCpu";
        if (t.StartsWith("ik4rus://audio/mic")) return "IconMic";
        if (t.StartsWith("ik4rus://audio/mute")) return "IconVolumeMute";
        if (t.StartsWith("ik4rus://audio")) return "IconVolume";

        return string.Empty;
    }

    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        string? customKey = values.Length > 0 ? values[0] as string : null;
        LaunchItemKind kind = values.Length > 1 && values[1] is LaunchItemKind k ? k : LaunchItemKind.Action;
        string? target = values.Length > 2 ? values[2] as string : null;
        string? id = values.Length > 3 ? values[3] as string : null;

        string key = ResolveIconKey(customKey, kind, target, id);

        var app = Application.Current;
        if (app?.TryFindResource(key) is Geometry g)
            return g;

        return app?.TryFindResource("IconAction") as Geometry;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
