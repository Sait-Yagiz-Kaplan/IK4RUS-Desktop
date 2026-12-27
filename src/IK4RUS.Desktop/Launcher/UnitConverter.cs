using System.Globalization;
using System.Text.RegularExpressions;

namespace IK4RUS.Desktop.Launcher;

public sealed record UnitConversionResult(
    string Expression,
    string FormattedValue,
    string CopyValue,
    string Category);

/// <summary>
/// Fast, deterministic, offline unit converter for Command Space 2.0.
/// Supports length, weight, temperature, digital storage (SI & IEC), and speed
/// in both Turkish ("100 cm inç", "72 f c") and English ("100 cm to in", "8 gb to mb").
/// </summary>
public static partial class UnitConverter
{
    [GeneratedRegex(@"^\s*(?<val>-?\d+(?:[.,]\d+)?)\s*(?<from>[a-zA-Z°/çğıöşüÇĞİÖŞÜ]+)\s+(?:(?:to|in|->|=|kaç|kac)\s+)?(?<to>[a-zA-Z°/çğıöşüÇĞİÖŞÜ]+)\s*$", RegexOptions.Compiled)]
    private static partial Regex QueryRegex();

    private static readonly Dictionary<string, (string Cat, double ToBase, string Label)> LinearUnits = new(StringComparer.OrdinalIgnoreCase)
    {
        // Length (base: meters)
        ["mm"] = ("Uzunluk", 0.001, "mm"),
        ["cm"] = ("Uzunluk", 0.01, "cm"),
        ["m"] = ("Uzunluk", 1.0, "m"),
        ["km"] = ("Uzunluk", 1000.0, "km"),
        ["in"] = ("Uzunluk", 0.0254, "in"),
        ["inch"] = ("Uzunluk", 0.0254, "in"),
        ["inc"] = ("Uzunluk", 0.0254, "in"),
        ["ft"] = ("Uzunluk", 0.3048, "ft"),
        ["yd"] = ("Uzunluk", 0.9144, "yd"),
        ["mi"] = ("Uzunluk", 1609.344, "mi"),
        ["mil"] = ("Uzunluk", 1609.344, "mi"),

        // Weight (base: kilograms)
        ["mg"] = ("Ağırlık", 0.000001, "mg"),
        ["g"] = ("Ağırlık", 0.001, "g"),
        ["gr"] = ("Ağırlık", 0.001, "g"),
        ["kg"] = ("Ağırlık", 1.0, "kg"),
        ["ton"] = ("Ağırlık", 1000.0, "t"),
        ["oz"] = ("Ağırlık", 0.028349523125, "oz"),
        ["lb"] = ("Ağırlık", 0.45359237, "lb"),
        ["lbs"] = ("Ağırlık", 0.45359237, "lb"),

        // Data (base: bytes — decimal & binary)
        ["b"] = ("Veri", 1.0, "B"),
        ["kb"] = ("Veri", 1000.0, "KB"),
        ["mb"] = ("Veri", 1_000_000.0, "MB"),
        ["gb"] = ("Veri", 1_000_000_000.0, "GB"),
        ["tb"] = ("Veri", 1_000_000_000_000.0, "TB"),
        ["kib"] = ("Veri", 1024.0, "KiB"),
        ["mib"] = ("Veri", 1024.0 * 1024.0, "MiB"),
        ["gib"] = ("Veri", 1024.0 * 1024.0 * 1024.0, "GiB"),
        ["tib"] = ("Veri", 1024.0 * 1024.0 * 1024.0 * 1024.0, "TiB"),

        // Speed (base: m/s)
        ["m/s"] = ("Hız", 1.0, "m/s"),
        ["ms"] = ("Hız", 1.0, "m/s"),
        ["km/h"] = ("Hız", 1.0 / 3.6, "km/h"),
        ["kmh"] = ("Hız", 1.0 / 3.6, "km/h"),
        ["kph"] = ("Hız", 1.0 / 3.6, "km/h"),
        ["mph"] = ("Hız", 0.44704, "mph"),
        ["knot"] = ("Hız", 0.514444, "kt"),
        ["kt"] = ("Hız", 0.514444, "kt")
    };

    public static bool TryConvert(string? query, out UnitConversionResult? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(query) || query.Length > 64) return false;

        var m = QueryRegex().Match(query);
        if (!m.Success) return false;

        string valRaw = m.Groups["val"].Value.Replace(',', '.');
        if (!double.TryParse(valRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            return false;

        string from = NormalizeUnit(m.Groups["from"].Value);
        string to = NormalizeUnit(m.Groups["to"].Value);
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return false;

        // Temperature special case
        if (TryConvertTemperature(value, from, to, out double tempOut, out string fLbl, out string tLbl))
        {
            string copy = FormatNumber(tempOut);
            result = new UnitConversionResult(
                $"{FormatNumber(value)} {fLbl} → {copy} {tLbl}",
                $"{copy} {tLbl}",
                copy,
                "Sıcaklık");
            return true;
        }

        if (LinearUnits.TryGetValue(from, out var uFrom) &&
            LinearUnits.TryGetValue(to, out var uTo) &&
            uFrom.Cat == uTo.Cat)
        {
            double converted = (value * uFrom.ToBase) / uTo.ToBase;
            string copy = FormatNumber(converted);
            result = new UnitConversionResult(
                $"{FormatNumber(value)} {uFrom.Label} → {copy} {uTo.Label}",
                $"{copy} {uTo.Label}",
                copy,
                uFrom.Cat);
            return true;
        }

        return false;
    }

    private static bool TryConvertTemperature(double val, string from, string to, out double output, out string fromLbl, out string toLbl)
    {
        output = 0; fromLbl = string.Empty; toLbl = string.Empty;
        string? f = NormalizeTemp(from);
        string? t = NormalizeTemp(to);
        if (f is null || t is null || f == t) return false;

        double c = f switch
        {
            "C" => val,
            "F" => (val - 32.0) * 5.0 / 9.0,
            "K" => val - 273.15,
            _ => val
        };
        output = t switch
        {
            "C" => c,
            "F" => (c * 9.0 / 5.0) + 32.0,
            "K" => c + 273.15,
            _ => c
        };
        fromLbl = f == "K" ? "K" : $"°{f}";
        toLbl = t == "K" ? "K" : $"°{t}";
        return true;
    }

    private static string? NormalizeTemp(string u) => u.ToLowerInvariant() switch
    {
        "c" or "°c" or "celsius" or "santigrat" => "C",
        "f" or "°f" or "fahrenheit" => "F",
        "k" or "kelvin" => "K",
        _ => null
    };

    private static string NormalizeUnit(string raw) =>
        Localization.LocalizationService.FoldTurkish(raw.Trim());

    private static string FormatNumber(double v)
    {
        if (Math.Abs(v - Math.Round(v)) < 1e-6)
            return Math.Round(v).ToString(CultureInfo.InvariantCulture);
        return Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);
    }
}
