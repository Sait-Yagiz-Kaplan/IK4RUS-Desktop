namespace IK4RUS.Desktop.DesignSystem.Themes;

/// <summary>
/// All 16 built-in IK4RUS Desktop V1.0 themes (10 preserved V0.3.5 themes + 6 new V1.0 themes
/// including Matrix, Midnight, Ember, Deep Ocean, Obsidian, and full light theme Porcelain).
/// Every theme uses exact spec hex anchors and meets WCAG >= 4.5:1 text contrast.
/// </summary>
public static class BuiltInThemes
{
    public const string DefaultThemeId = "pistachio";

    public static IReadOnlyList<ThemeDefinition> All { get; } = CreateAll();

    public static ThemeDefinition Default => All[0];

    public static ThemeDefinition? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        string normalized = id.Trim();
        return All.FirstOrDefault(t =>
            string.Equals(t.Id, normalized, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t.Name, normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<ThemeDefinition> CreateAll() =>
    [
        Make(
            id: "pistachio",
            name: "PISTACHIO",
            tr: "Pistachio",
            en: "Pistachio",
            descTr: "Mevcut IK4RUS kimliği · sakin koyu obsidyen ve antep fıstığı vurgusu.",
            descEn: "Signature IK4RUS identity · calm matte obsidian with pistachio accent.",
            primary: "#B5F5A2",
            secondary: "#74C98B",
            bg: "#0C100D",
            surface: "#151B16"),

        Make(
            id: "amethyst",
            name: "AMETHYST",
            tr: "Amethyst",
            en: "Amethyst",
            descTr: "Mistik koyu mor yüzeyler ve zarif lavanta parıltısı.",
            descEn: "Mystic deep violet surfaces with refined amethyst accents.",
            primary: "#C4A7FF",
            secondary: "#9568E8",
            bg: "#100D17",
            surface: "#1C1729"),

        Make(
            id: "glacier",
            name: "GLACIER",
            tr: "Glacier",
            en: "Glacier",
            descTr: "Soğuk, berrak ve teknolojik kutup mavisi atmosfer.",
            descEn: "Crisp, technical polar blue atmosphere.",
            primary: "#82CAFF",
            secondary: "#5099E8",
            bg: "#0B1017",
            surface: "#131D29"),

        Make(
            id: "crimson",
            name: "CRIMSON",
            tr: "Crimson",
            en: "Crimson",
            descTr: "Koyu yakut derinliği ve güçlü kırmızı odak vurgusu.",
            descEn: "Deep crimson darks with strong ruby focus accents.",
            primary: "#FF6577",
            secondary: "#D93C59",
            bg: "#150B0E",
            surface: "#241318"),

        Make(
            id: "solar",
            name: "SOLAR",
            tr: "Solar",
            en: "Solar",
            descTr: "Sıcak kehribar, turuncu ve dengeli gün batımı atmosferi.",
            descEn: "Warm amber, burnt orange, and balanced dusk warmth.",
            primary: "#FFAC62",
            secondary: "#EF773B",
            bg: "#15100A",
            surface: "#251C13"),

        Make(
            id: "sakura",
            name: "SAKURA",
            tr: "Sakura",
            en: "Sakura",
            descTr: "Yumuşak pastel pembe ve sakin gece çiçeği derinliği.",
            descEn: "Soft pastel sakura blossom over calm nocturnal plum surfaces.",
            primary: "#FFB3D9",
            secondary: "#E77DB2",
            bg: "#150E14",
            surface: "#261923"),

        Make(
            id: "midas",
            name: "MIDAS",
            tr: "Midas",
            en: "Midas",
            descTr: "Siyah ve fırçalanmış altın tonlarıyla seçkin görünüm.",
            descEn: "Obsidian black and brushed gold with understated luxury.",
            primary: "#E8C875",
            secondary: "#B99542",
            bg: "#100F0B",
            surface: "#201D14"),

        Make(
            id: "monochrome",
            name: "MONOCHROME",
            tr: "Monochrome",
            en: "Monochrome",
            descTr: "Saf minimalizm · dengeli karbon grisi ve yüksek netlik.",
            descEn: "Pure minimalism · neutral carbon grays and razor clarity.",
            primary: "#F2F2F2",
            secondary: "#A8A8A8",
            bg: "#0C0C0C",
            surface: "#191919"),

        Make(
            id: "cyber",
            name: "CYBER",
            tr: "Cyber",
            en: "Cyber",
            descTr: "Yüksek kontrastlı turkuaz ve teknolojik derin deniz tonları.",
            descEn: "High-precision cyan over deep technical teal surfaces.",
            primary: "#00F5D4",
            secondary: "#00BFA6",
            bg: "#071312",
            surface: "#102321"),

        Make(
            id: "mocha",
            name: "MOCHA",
            tr: "Mocha",
            en: "Mocha",
            descTr: "Sıcak kavrulmuş kahve tonları ve loş stüdyo atmosferi.",
            descEn: "Warm roasted espresso tones and low-glare studio comfort.",
            primary: "#D4B59A",
            secondary: "#AB8061",
            bg: "#15110E",
            surface: "#251E19"),

        // V1.0 Section 13 — 6 New Built-In Themes (11..16)
        Make(
            id: "matrix",
            name: "MATRIX",
            tr: "Matrix",
            en: "Matrix",
            descTr: "Derin terminal yeşili ve yüksek netlikli fosfor vurgusu.",
            descEn: "Deep terminal obsidian with crisp emerald phosphor accents.",
            primary: "#00FF88",
            secondary: "#00C86B",
            bg: "#050C08",
            surface: "#0B1A12"),

        Make(
            id: "midnight",
            name: "MIDNIGHT",
            tr: "Midnight",
            en: "Midnight",
            descTr: "Gece yarısı çivit derinliği ve dengeli indigo vurgusu.",
            descEn: "Midnight indigo depth with balanced periwinkle accents.",
            primary: "#8884FF",
            secondary: "#5D58D6",
            bg: "#0C0D1A",
            surface: "#161830"),

        Make(
            id: "ember",
            name: "EMBER",
            tr: "Ember",
            en: "Ember",
            descTr: "Köz sıcaklığı, koyu kahverengi yüzeyler ve mercan vurgusu.",
            descEn: "Warm ember glow over dark volcanic mahogany surfaces.",
            primary: "#FF7043",
            secondary: "#D94D26",
            bg: "#160D09",
            surface: "#261710"),

        Make(
            id: "deep-ocean",
            name: "DEEP OCEAN",
            tr: "Deep Ocean",
            en: "Deep Ocean",
            descTr: "Derin okyanus mavisi ve berrak turkuaz vurgu tonları.",
            descEn: "Deep oceanic navy with crisp cerulean accents.",
            primary: "#00A8E8",
            secondary: "#007AB8",
            bg: "#06121C",
            surface: "#0E2233"),

        Make(
            id: "obsidian",
            name: "OBSIDIAN",
            tr: "Obsidian",
            en: "Obsidian",
            descTr: "Saf grafit siyahı ve soğuk gümüş vurgulu minimalist tema.",
            descEn: "Pure graphite black with cool brushed-silver minimalism.",
            primary: "#B8BEC9",
            secondary: "#828B99",
            bg: "#07080A",
            surface: "#121418"),

        MakeLight(
            id: "porcelain",
            name: "PORCELAIN",
            tr: "Porcelain",
            en: "Porcelain",
            descTr: "Tam açık tema · yüksek okunabilirlikli porselen beyazı ve arduvaz grisi.",
            descEn: "Full light theme · crisp porcelain whites with high-contrast slate ink.",
            primary: "#475569",
            secondary: "#64748B",
            bg: "#F5F5F5",
            surface: "#FFFFFF")
    ];

    private static ThemeDefinition Make(
        string id, string name, string tr, string en,
        string descTr, string descEn,
        string primary, string secondary, string bg, string surface) => new()
    {
        SchemaVersion = 2,
        Id = id,
        Name = name,
        DisplayNameTr = tr,
        DisplayNameEn = en,
        DescriptionTr = descTr,
        DescriptionEn = descEn,
        IsBuiltIn = true,
        Palette = ThemeColorMath.BuildCohesivePalette(primary, secondary, bg, surface)
    };

    private static ThemeDefinition MakeLight(
        string id, string name, string tr, string en,
        string descTr, string descEn,
        string primary, string secondary, string bg, string surface) => new()
    {
        SchemaVersion = 2,
        Id = id,
        Name = name,
        DisplayNameTr = tr,
        DisplayNameEn = en,
        DescriptionTr = descTr,
        DescriptionEn = descEn,
        IsBuiltIn = true,
        Palette = ThemeColorMath.BuildCohesiveLightPalette(primary, secondary, bg, surface)
    };
}
