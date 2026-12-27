namespace IK4RUS.Desktop.Core.Monitors;

public sealed record MonitorInfoModel(
    IntPtr Handle,
    int Index,
    string DeviceName,
    string FriendlyName,
    bool IsPrimary,
    int PixelLeft,
    int PixelTop,
    int PixelWidth,
    int PixelHeight,
    int WorkLeft,
    int WorkTop,
    int WorkWidth,
    int WorkHeight,
    uint DpiX,
    uint DpiY)
{
    public double ScaleX => DpiX / 96.0;
    public double ScaleY => DpiY / 96.0;
    public int DpiPercent => (int)Math.Round(ScaleX * 100.0);

    public double DipLeft => PixelLeft / ScaleX;
    public double DipTop => PixelTop / ScaleY;
    public double DipWidth => PixelWidth / ScaleX;
    public double DipHeight => PixelHeight / ScaleY;

    public double WorkDipLeft => WorkLeft / ScaleX;
    public double WorkDipTop => WorkTop / ScaleY;
    public double WorkDipWidth => WorkWidth / ScaleX;
    public double WorkDipHeight => WorkHeight / ScaleY;

    public bool IsPortrait => PixelHeight > PixelWidth;

    public string ShortTag => $"D{Index}";
    public string ResolutionTag => $"{PixelWidth}x{PixelHeight}";
    public string ShortDisplayName => BuildShortDisplayName(FriendlyName, ShortTag);
    public string Summary => $"{ShortTag} · {FriendlyName} ({ResolutionTag} @ {DpiPercent}%{(IsPrimary ? ", Primary" : "")})";

    public static string BuildShortDisplayName(string? friendlyName, string fallbackTag = "D1")
    {
        if (string.IsNullOrWhiteSpace(friendlyName)) return fallbackTag;
        string s = friendlyName.Trim();

        // Strip common noisy hardware suffixes
        string[] suffixes = [" Series", " Generic PnP Monitor", " Monitor", " Display"];
        foreach (string suf in suffixes)
        {
            if (s.EndsWith(suf, StringComparison.OrdinalIgnoreCase) && s.Length > suf.Length + 2)
            {
                s = s[..^suf.Length].Trim();
            }
        }

        // Strip redundant leading brand when a clean model token follows and full name is long
        if (s.Length > 11)
        {
            string[] brands = ["DELL ", "SAMSUNG ", "VIEWSONIC ", "ASUS ", "MSI ", "LG ", "ACER ", "BENQ ", "HP ", "LENOVO ", "AOC ", "PHILIPS ", "GIGABYTE "];
            foreach (string brand in brands)
            {
                if (s.StartsWith(brand, StringComparison.OrdinalIgnoreCase) && s.Length > brand.Length + 3)
                {
                    s = s[brand.Length..].Trim();
                    break;
                }
            }
        }

        return s.Length > 13 ? s[..13].TrimEnd() : s;
    }
}
