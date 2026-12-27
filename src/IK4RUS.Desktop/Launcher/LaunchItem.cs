using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace IK4RUS.Desktop.Launcher;

public enum LaunchItemKind
{
    App,
    Folder,
    File,
    Setting,
    Calculator,
    WebSearch,
    CustomCommand,
    Action
}

public sealed class LaunchItem : INotifyPropertyChanged
{
    private bool _isFavorite;
    private bool _isSelected;
    private ImageSource? _appIcon;

    public required string Id { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = string.Empty;

    /// <summary>
    /// Compact display label for horizontal favorite icon tiles so recognizable apps
    /// ("Google Chrome", "Visual Studio Code", "Microsoft Edge", "Windows PowerShell", "7-Zip File Manager")
    /// read cleanly without awkward mid-word ellipsis. Full Title remains in ToolTip and search rows.
    /// </summary>
    public string ShortCaption => BuildShortCaption(Title);

    private static string BuildShortCaption(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return string.Empty;
        string s = title.Trim();
        if (s.Equals("Visual Studio Code", StringComparison.OrdinalIgnoreCase)) return "VS Code";
        if (s.Equals("7-Zip File Manager", StringComparison.OrdinalIgnoreCase)) return "7-Zip";
        if (s.Equals("Windows PowerShell", StringComparison.OrdinalIgnoreCase)) return "PowerShell";
        if (s.Equals("Windows Terminal", StringComparison.OrdinalIgnoreCase)) return "Terminal";
        if (s.Equals("Administrative Tools", StringComparison.OrdinalIgnoreCase)) return "Admin Tools";
        if (s.Equals("Görev Yöneticisi", StringComparison.OrdinalIgnoreCase)) return "Görev Yön.";
        if (s.Equals("Dosya Gezgini", StringComparison.OrdinalIgnoreCase)) return "Gezgin";

        string[] prefixes = ["Google ", "Microsoft ", "Windows ", "Mozilla ", "Adobe "];
        foreach (string p in prefixes)
        {
            if (s.StartsWith(p, StringComparison.OrdinalIgnoreCase) && s.Length > p.Length + 2)
            {
                s = s[p.Length..].Trim();
                break;
            }
        }
        return s;
    }
    public required LaunchItemKind Kind { get; init; }
    public string Target { get; init; } = string.Empty;
    public string Arguments { get; init; } = string.Empty;
    public string WorkingDirectory { get; init; } = string.Empty;
    public string IconPath { get; init; } = string.Empty;
    public string? CustomIconKey { get; init; }
    public string? CopyValue { get; init; }
    public bool CanPin { get; init; } = true;

    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle) &&
                               !string.Equals(Subtitle.Trim(), Title.Trim(), StringComparison.OrdinalIgnoreCase);

    public ImageSource? AppIcon
    {
        get => _appIcon;
        set
        {
            if (ReferenceEquals(_appIcon, value)) return;
            _appIcon = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasAppIcon));
        }
    }

    public bool HasAppIcon => _appIcon is not null;

    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value) return;
            _isFavorite = value;
            OnPropertyChanged();
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public string IconResourceKey => !string.IsNullOrEmpty(CustomIconKey)
        ? CustomIconKey
        : Kind switch
        {
            LaunchItemKind.App => "IconApp",
            LaunchItemKind.Folder => "IconFolder",
            LaunchItemKind.File => "IconDocuments",
            LaunchItemKind.Setting => "IconSettings",
            LaunchItemKind.Calculator => "IconCalc",
            LaunchItemKind.WebSearch => "IconWeb",
            LaunchItemKind.CustomCommand => "IconCommand",
            _ => "IconAction"
        };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
