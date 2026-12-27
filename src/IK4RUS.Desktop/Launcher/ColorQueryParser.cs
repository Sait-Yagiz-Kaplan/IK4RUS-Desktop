using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.DesignSystem.Themes;

namespace IK4RUS.Desktop.Launcher;

public sealed record ColorPreviewResult(
    Color Color,
    string Hex,
    string Rgb,
    string Hsl,
    string CopyValue,
    BitmapSource SwatchIcon);

/// <summary>
/// Parses HEX (#RRGGBB) or RGB (rgb(r, g, b)) inputs in Command Space 2.0,
/// converts between HEX/RGB/HSL, and renders a crisp 32x32 frozen swatch icon for inline preview.
/// </summary>
public static partial class ColorQueryParser
{
    [GeneratedRegex(@"^\s*rgb\s*\(\s*(?<r>\d{1,3})\s*,\s*(?<g>\d{1,3})\s*,\s*(?<b>\d{1,3})\s*\)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex RgbRegex();

    [GeneratedRegex(@"^\s*hsl\s*\(\s*(?<h>\d{1,3}(?:\.\d+)?)\s*°?\s*,\s*(?<s>\d{1,3}(?:\.\d+)?)\s*%?\s*,\s*(?<l>\d{1,3}(?:\.\d+)?)\s*%?\s*\)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HslRegex();

    public static bool TryParse(string? query, out ColorPreviewResult? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(query)) return false;
        string trimmed = query.Trim();

        if (trimmed.StartsWith('#') && ThemeColorMath.TryParseHex(trimmed, out Color hexColor))
        {
            string hex = ThemeColorMath.ToHexRgb(hexColor);
            string rgb = $"rgb({hexColor.R}, {hexColor.G}, {hexColor.B})";
            var (h, s, l) = ThemeColorMath.RgbToHsl(hexColor);
            string hsl = $"hsl({Math.Round(h):F0}°, {Math.Round(s * 100):F0}%, {Math.Round(l * 100):F0}%)";
            result = new ColorPreviewResult(hexColor, hex, rgb, hsl, rgb, CreateSwatch(hexColor));
            return true;
        }

        var m = RgbRegex().Match(trimmed);
        if (m.Success &&
            int.TryParse(m.Groups["r"].Value, out int r) && r is >= 0 and <= 255 &&
            int.TryParse(m.Groups["g"].Value, out int g) && g is >= 0 and <= 255 &&
            int.TryParse(m.Groups["b"].Value, out int b) && b is >= 0 and <= 255)
        {
            Color c = Color.FromRgb((byte)r, (byte)g, (byte)b);
            string hex = ThemeColorMath.ToHexRgb(c);
            string rgb = $"rgb({r}, {g}, {b})";
            var (h, s, l) = ThemeColorMath.RgbToHsl(c);
            string hsl = $"hsl({Math.Round(h):F0}°, {Math.Round(s * 100):F0}%, {Math.Round(l * 100):F0}%)";
            result = new ColorPreviewResult(c, hex, rgb, hsl, hex, CreateSwatch(c));
            return true;
        }

        var hm = HslRegex().Match(trimmed);
        if (hm.Success &&
            double.TryParse(hm.Groups["h"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double hue) && hue is >= 0 and <= 360 &&
            double.TryParse(hm.Groups["s"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sat) && sat is >= 0 and <= 100 &&
            double.TryParse(hm.Groups["l"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double lig) && lig is >= 0 and <= 100)
        {
            Color c = ThemeColorMath.HslToRgb(hue % 360.0, sat / 100.0, lig / 100.0);
            string hex = ThemeColorMath.ToHexRgb(c);
            string rgb = $"rgb({c.R}, {c.G}, {c.B})";
            string hsl = $"hsl({Math.Round(hue % 360.0):F0}°, {Math.Round(sat):F0}%, {Math.Round(lig):F0}%)";
            result = new ColorPreviewResult(c, hex, rgb, hsl, hex, CreateSwatch(c));
            return true;
        }

        return false;
    }

    private static BitmapSource CreateSwatch(Color c)
    {
        const int sz = 32;
        byte[] px = new byte[sz * sz * 4];
        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                int idx = (y * sz + x) * 4;
                bool border = x == 0 || y == 0 || x == sz - 1 || y == sz - 1;
                px[idx] = border ? (byte)220 : c.B;
                px[idx + 1] = border ? (byte)220 : c.G;
                px[idx + 2] = border ? (byte)220 : c.R;
                px[idx + 3] = border ? (byte)90 : (byte)255;
            }
        }
        var bmp = BitmapSource.Create(sz, sz, 96, 96, PixelFormats.Bgra32, null, px, sz * 4);
        bmp.Freeze();
        return bmp;
    }
}
