using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Input;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Hotkeys;

[Flags]
public enum ShortcutModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
    Win = 8
}

public enum KeyboardLayoutFamily
{
    AutoDetect,
    TurkishQ,
    TurkishF,
    EnglishUs,
    Other
}

public sealed record KeyboardLayoutSnapshot(
    KeyboardLayoutFamily Family,
    string KlidHex,
    ushort LanguageId,
    string DisplayNameTr,
    string DisplayNameEn);

public sealed record LayoutCompatibilityNote(
    bool HasCaution,
    bool IsAltGrOverlapRisk,
    bool IsLayoutPositionDriftRisk,
    bool IsSingleKeyGlobalRisk,
    string SummaryTr,
    string SummaryEn);

/// <summary>
/// Read-only Win32 keyboard layout identifier (zero keystroke capture or hooks).
/// Distinguishes Turkish Q (0000041F), Turkish F (0001041F), and English US (00000409).
/// </summary>
public static class Win32KeyboardLayoutInfo
{
    private const int KL_NAMELENGTH = 9;

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetKeyboardLayoutName([Out] StringBuilder pwszKlid);

    public static KeyboardLayoutSnapshot DetectCurrentLayout()
    {
        try
        {
            IntPtr hkl = GetKeyboardLayout(0);
            ushort langId = unchecked((ushort)(hkl.ToInt64() & 0xFFFF));

            var sb = new StringBuilder(KL_NAMELENGTH);
            string klid = GetKeyboardLayoutName(sb) ? sb.ToString().ToUpperInvariant() : string.Empty;

            return ClassifyKlid(klid, langId);
        }
        catch
        {
            return new KeyboardLayoutSnapshot(
                KeyboardLayoutFamily.Other,
                string.Empty,
                0,
                "Bilinmeyen Klavye Düzeni",
                "Unknown Keyboard Layout");
        }
    }

    public static KeyboardLayoutSnapshot ClassifyKlid(string? klidHex, ushort langId)
    {
        string klid = (klidHex ?? string.Empty).Trim().ToUpperInvariant();
        if (klid == "0001041F")
            return new(KeyboardLayoutFamily.TurkishF, klid, 0x041F, "Türkçe F (TR-F)", "Turkish F (TR-F)");
        if (klid == "0000041F" || langId == 0x041F)
            return new(KeyboardLayoutFamily.TurkishQ, string.IsNullOrEmpty(klid) ? "0000041F" : klid, 0x041F, "Türkçe Q (TR-Q)", "Turkish Q (TR-Q)");
        if (klid == "00000409" || langId == 0x0409)
            return new(KeyboardLayoutFamily.EnglishUs, string.IsNullOrEmpty(klid) ? "00000409" : klid, 0x0409, "İngilizce (EN-US)", "English (EN-US)");

        return new(KeyboardLayoutFamily.Other, klid, langId, $"Diğer Düzen ({(string.IsNullOrEmpty(klid) ? $"0x{langId:X4}" : klid)})", $"Other Layout ({(string.IsNullOrEmpty(klid) ? $"0x{langId:X4}" : klid)})");
    }
}

/// <summary>
/// Canonical, layout-aware normalized keyboard chord representation for IK4RUS Desktop V3.0-DEV.8.
/// Enforces deterministic modifier ordering (Ctrl+Alt+Shift+Win+Key), rejects modifier-only keys,
/// and surfaces Turkish Q / Turkish F / EN and AltGr (Ctrl+Alt) compatibility cautions honestly.
/// </summary>
public sealed record ShortcutChord(
    ShortcutModifiers Modifiers,
    string CanonicalKey,
    uint VirtualKey)
{
    public static readonly ShortcutChord Empty = new(ShortcutModifiers.None, string.Empty, 0);

    private static readonly HashSet<Key> RejectedModifierKeys =
    [
        Key.None, Key.LeftCtrl, Key.RightCtrl, Key.LeftAlt, Key.RightAlt,
        Key.LeftShift, Key.RightShift, Key.LWin, Key.RWin, Key.System,
        Key.DeadCharProcessed, Key.ImeProcessed, Key.NoName
    ];

    // Keys that produce essential symbols via AltGr (Ctrl+Alt) on Turkish Q
    private static readonly Dictionary<string, string> TurkishQAltGrSymbols = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Q"] = "@",
        ["E"] = "€",
        ["S"] = "ß",
        ["A"] = "æ",
        ["T"] = "₺",
        ["D2"] = "£",
        ["D3"] = "#",
        ["D4"] = "$",
        ["D5"] = "½",
        ["D7"] = "{",
        ["D8"] = "[",
        ["D9"] = "]",
        ["D0"] = "}",
        ["OemMinus"] = "\\",
        ["OemPlus"] = "|",
        ["OemCloseBrackets"] = "~",
        ["OemComma"] = "`",
        ["OemBackslash"] = "|",
        ["Oem102"] = "|"
    };

    // Keys that produce essential symbols via AltGr (Ctrl+Alt) on Turkish F
    private static readonly Dictionary<string, string> TurkishFAltGrSymbols = new(StringComparer.OrdinalIgnoreCase)
    {
        ["F"] = "@",
        ["Q"] = "@",
        ["E"] = "€",
        ["T"] = "₺",
        ["D2"] = "²",
        ["D3"] = "#",
        ["D4"] = "¼",
        ["D5"] = "½",
        ["D7"] = "{",
        ["D8"] = "[",
        ["D9"] = "]",
        ["D0"] = "}",
        ["OemMinus"] = "|",
        ["OemOpenBrackets"] = "\\",
        ["OemCloseBrackets"] = "~"
    };

    // OEM keys whose logical character differs significantly between EN-US, TR-Q, and TR-F
    private static readonly Dictionary<string, string> LayoutDriftOemKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OemTilde"] = "EN: `~ / TR-Q: \"é / TR-F: +*",
        ["OemOpenBrackets"] = "EN: [{ / TR-Q: ğĞ / TR-F: qQ",
        ["OemCloseBrackets"] = "EN: ]} / TR-Q: üÜ / TR-F: wW",
        ["Oem1"] = "EN: ;: / TR-Q: şŞ / TR-F: xX",
        ["Oem7"] = "EN: '\" / TR-Q: iİ / TR-F: şŞ",
        ["OemComma"] = "EN: ,< / TR-Q: öÖ / TR-F: ;:",
        ["OemPeriod"] = "EN: .> / TR-Q: çÇ / TR-F: .:",
        ["OemQuestion"] = "EN: /? / TR-Q: .: / TR-F: ,;",
        ["OemMinus"] = "EN: -_ / TR-Q: *? / TR-F: /?",
        ["OemPlus"] = "EN: =+ / TR-Q: -_ / TR-F: -_",
        ["Oem5"] = "EN: \\| / TR-Q: ,; / TR-F: xX",
        ["Oem102"] = "ISO < > | key"
    };

    public bool IsEmpty => string.IsNullOrEmpty(CanonicalKey) || VirtualKey == 0;
    public bool HasCtrl => Modifiers.HasFlag(ShortcutModifiers.Ctrl);
    public bool HasAlt => Modifiers.HasFlag(ShortcutModifiers.Alt);
    public bool HasShift => Modifiers.HasFlag(ShortcutModifiers.Shift);
    public bool HasWin => Modifiers.HasFlag(ShortcutModifiers.Win);
    public bool HasPrimaryGlobalModifier => HasCtrl || HasAlt || HasWin;
    public bool IsCtrlAltPair => HasCtrl && HasAlt && !HasWin;

    public string ModifiersString
    {
        get
        {
            if (Modifiers == ShortcutModifiers.None) return string.Empty;
            var parts = new List<string>(4);
            if (HasCtrl) parts.Add("Ctrl");
            if (HasAlt) parts.Add("Alt");
            if (HasShift) parts.Add("Shift");
            if (HasWin) parts.Add("Win");
            return string.Join("+", parts);
        }
    }

    /// <summary>
    /// Canonical stable comparison key (e.g., "CTRL+ALT+SPACE", "ALT+SHIFT+R", or "" when cleared).
    /// </summary>
    public string NormalizedId => IsEmpty
        ? string.Empty
        : (Modifiers == ShortcutModifiers.None
            ? CanonicalKey.ToUpperInvariant()
            : $"{ModifiersString.ToUpperInvariant()}+{CanonicalKey.ToUpperInvariant()}");

    public string DisplayLabel => IsEmpty
        ? string.Empty
        : (Modifiers == ShortcutModifiers.None ? CanonicalKey : $"{ModifiersString}+{CanonicalKey}");

    public uint ToWin32Modifiers(bool noRepeat = true)
    {
        uint mods = noRepeat ? NativeMethods.MOD_NOREPEAT : 0;
        if (HasAlt) mods |= NativeMethods.MOD_ALT;
        if (HasCtrl) mods |= NativeMethods.MOD_CONTROL;
        if (HasShift) mods |= NativeMethods.MOD_SHIFT;
        if (HasWin) mods |= NativeMethods.MOD_WIN;
        return mods;
    }

    public HotkeyBinding ToLegacyBinding() => new(ModifiersString, CanonicalKey);

    public static bool TryParse(string? modifiersText, string? keyText, out ShortcutChord chord)
    {
        chord = Empty;
        string rawKey = (keyText ?? string.Empty).Trim();
        string rawMods = (modifiersText ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(rawKey) && string.IsNullOrEmpty(rawMods))
        {
            chord = Empty;
            return true;
        }
        if (string.IsNullOrEmpty(rawKey))
            return false;

        if (!TryParseModifiers(rawMods, out var mods))
            return false;

        if (!TryParseKeyToken(rawKey, out string canonicalKey, out uint vk))
            return false;

        chord = new ShortcutChord(mods, canonicalKey, vk);
        return true;
    }

    public static bool TryParseCombined(string? combined, out ShortcutChord chord)
    {
        chord = Empty;
        if (string.IsNullOrWhiteSpace(combined))
        {
            chord = Empty;
            return true;
        }

        string trimmed = combined.Trim();
        if (trimmed.Length > 64)
            return false;

        var parts = trimmed.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Length > 5)
            return false;

        ShortcutModifiers mods = ShortcutModifiers.None;
        string? keyPart = null;

        for (int i = 0; i < parts.Length; i++)
        {
            string p = parts[i];
            if (TryParseSingleModifier(p, out var singleMod))
            {
                mods |= singleMod;
            }
            else if (i == parts.Length - 1)
            {
                keyPart = p;
            }
            else
            {
                return false;
            }
        }

        if (string.IsNullOrEmpty(keyPart))
            return false;

        if (!TryParseKeyToken(keyPart, out string canonicalKey, out uint vk))
            return false;

        chord = new ShortcutChord(mods, canonicalKey, vk);
        return true;
    }

    /// <summary>
    /// Converts a WPF PreviewKeyDown event inside an explicit in-app recording field into a canonical chord.
    /// Returns false for lone modifier presses or non-bindable keys.
    /// </summary>
    public static bool TryFromWpfKeyEvent(Key key, Key systemKey, ModifierKeys wpfModifiers, out ShortcutChord chord)
    {
        chord = Empty;
        Key effective = key == Key.System ? systemKey : key;
        if (RejectedModifierKeys.Contains(effective))
            return false;

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(effective);
        if (vk == 0)
            return false;

        ShortcutModifiers mods = ShortcutModifiers.None;
        if (wpfModifiers.HasFlag(ModifierKeys.Control)) mods |= ShortcutModifiers.Ctrl;
        if (wpfModifiers.HasFlag(ModifierKeys.Alt)) mods |= ShortcutModifiers.Alt;
        if (wpfModifiers.HasFlag(ModifierKeys.Shift)) mods |= ShortcutModifiers.Shift;
        if (wpfModifiers.HasFlag(ModifierKeys.Windows)) mods |= ShortcutModifiers.Win;

        chord = new ShortcutChord(mods, FormatCanonicalKeyName(effective), vk);
        return true;
    }

    public LayoutCompatibilityNote AnalyzeLayoutSemantics(KeyboardLayoutFamily layout, bool isGlobalShortcut)
    {
        if (IsEmpty)
        {
            return new LayoutCompatibilityNote(false, false, false, false, string.Empty, string.Empty);
        }

        KeyboardLayoutFamily resolved = layout == KeyboardLayoutFamily.AutoDetect
            ? Win32KeyboardLayoutInfo.DetectCurrentLayout().Family
            : layout;

        bool isFunctionKey = CanonicalKey.Length >= 2 &&
                             CanonicalKey[0] == 'F' &&
                             int.TryParse(CanonicalKey[1..], out int fn) && fn is >= 1 and <= 24;

        bool singleKeyGlobal = isGlobalShortcut && !HasPrimaryGlobalModifier && !isFunctionKey;
        bool altGrRisk = false;
        bool driftRisk = LayoutDriftOemKeys.TryGetValue(CanonicalKey, out string? driftDesc);

        var trNotes = new List<string>();
        var enNotes = new List<string>();

        if (singleKeyGlobal)
        {
            trNotes.Add("Küresel kısayolda Ctrl/Alt/Win değiştiricisi yok; normal yazmayı engeller.");
            enNotes.Add("Global shortcut lacks Ctrl/Alt/Win modifier; would block normal typing.");
        }

        if (IsCtrlAltPair)
        {
            if (resolved == KeyboardLayoutFamily.TurkishQ && TurkishQAltGrSymbols.TryGetValue(CanonicalKey, out string? trqSym))
            {
                altGrRisk = true;
                trNotes.Add($"AltGr çakışması (TR-Q): Windows AltGr tuşunu Ctrl+Alt olarak gönderir; '{trqSym}' yazımını engelleyebilir.");
                enNotes.Add($"AltGr collision (TR-Q): Windows maps AltGr to Ctrl+Alt; may block typing '{trqSym}'.");
            }
            else if (resolved == KeyboardLayoutFamily.TurkishF && TurkishFAltGrSymbols.TryGetValue(CanonicalKey, out string? trfSym))
            {
                altGrRisk = true;
                trNotes.Add($"AltGr çakışması (TR-F): Windows AltGr tuşunu Ctrl+Alt olarak gönderir; '{trfSym}' yazımını engelleyebilir.");
                enNotes.Add($"AltGr collision (TR-F): Windows maps AltGr to Ctrl+Alt; may block typing '{trfSym}'.");
            }
            else if (isGlobalShortcut)
            {
                // Even if not a specific symbol, Ctrl+Alt globally carries AltGr caution on Windows international layouts (TR Q / TR F / EU)
                altGrRisk = true;
                trNotes.Add("AltGr uyarısı: Windows'ta Ctrl+Alt kombinasyonları TR-Q / TR-F / uluslararası düzenlerde AltGr ile paylaşılır.");
                enNotes.Add("AltGr caution: On Windows, Ctrl+Alt shares semantics with AltGr on TR-Q / TR-F / international layouts.");
            }
        }

        if (driftRisk && driftDesc is not null)
        {
            trNotes.Add($"Klavye düzeni fiziksel/mantıksal tuş farkı ({driftDesc}).");
            enNotes.Add($"Keyboard layout physical/logical key drift ({driftDesc}).");
        }

        bool hasCaution = singleKeyGlobal || altGrRisk || driftRisk;
        return new LayoutCompatibilityNote(
            HasCaution: hasCaution,
            IsAltGrOverlapRisk: altGrRisk,
            IsLayoutPositionDriftRisk: driftRisk,
            IsSingleKeyGlobalRisk: singleKeyGlobal,
            SummaryTr: string.Join(" ", trNotes),
            SummaryEn: string.Join(" ", enNotes));
    }

    public static bool TryParseModifiers(string? raw, out ShortcutModifiers mods)
    {
        mods = ShortcutModifiers.None;
        if (string.IsNullOrWhiteSpace(raw)) return true;

        var parts = raw.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            if (!TryParseSingleModifier(part, out var single))
                return false;
            mods |= single;
        }
        return true;
    }

    private static bool TryParseSingleModifier(string token, out ShortcutModifiers mod)
    {
        switch (token.Trim().ToUpperInvariant())
        {
            case "CTRL":
            case "CONTROL":
                mod = ShortcutModifiers.Ctrl;
                return true;
            case "ALT":
                mod = ShortcutModifiers.Alt;
                return true;
            case "SHIFT":
                mod = ShortcutModifiers.Shift;
                return true;
            case "WIN":
            case "WINDOWS":
                mod = ShortcutModifiers.Win;
                return true;
            default:
                mod = ShortcutModifiers.None;
                return false;
        }
    }

    private static bool TryParseKeyToken(string token, out string canonicalKey, out uint vk)
    {
        canonicalKey = string.Empty;
        vk = 0;

        string t = token.Trim();
        if (t.Length == 0 || t.Length > 24) return false;

        // Allow convenient single-digit aliases "0".."9" -> D0..D9
        if (t.Length == 1 && t[0] is >= '0' and <= '9')
            t = "D" + t;
        else if (t.Equals("Esc", StringComparison.OrdinalIgnoreCase))
            t = "Escape";
        else if (t.Equals("Del", StringComparison.OrdinalIgnoreCase))
            t = "Delete";
        else if (t.Equals("Return", StringComparison.OrdinalIgnoreCase))
            t = "Enter";
        else if (t.Equals("PrtSc", StringComparison.OrdinalIgnoreCase) || t.Equals("PrintScreen", StringComparison.OrdinalIgnoreCase))
            t = "Snapshot";

        if (!Enum.TryParse<Key>(t, ignoreCase: true, out var wpfKey))
            return false;

        if (RejectedModifierKeys.Contains(wpfKey))
            return false;

        vk = (uint)KeyInterop.VirtualKeyFromKey(wpfKey);
        if (vk == 0)
            return false;

        canonicalKey = FormatCanonicalKeyName(wpfKey);
        return true;
    }

    private static string FormatCanonicalKeyName(Key key) => key switch
    {
        Key.Return => "Enter",
        Key.Snapshot => "PrintScreen",
        Key.Oem3 => "OemTilde",
        Key.Oem4 => "OemOpenBrackets",
        Key.Oem6 => "OemCloseBrackets",
        _ => key.ToString()
    };
}
