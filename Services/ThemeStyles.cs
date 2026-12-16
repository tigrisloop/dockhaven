using System.Windows;
using System.Windows.Media;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// A look for the dock, the widgets and the panels ("Glass", "Black", "Lo-fi"…): a set of colours laid over the
/// dark or light palette. Glass is the palette itself; every other style replaces its materials and text colours.
/// </summary>
public sealed record ThemeStyle(
    string Id,
    string NameTr,
    string NameEn,
    string NameAr,
    AppTheme Base,
    string DockTop,
    string DockBottom,
    string Tile,
    string TileStroke,
    string Text,
    string TextSecondary,
    string Accent,
    string Popup,
    string Edge,
    string[] Swatch)
{
    public string Name => DesktopWidgets.Desk.L(NameTr, NameEn, NameAr);
}

public static class ThemeStyles
{
    public const string Glass = "glass";

    public static readonly IReadOnlyList<ThemeStyle> All =
    [
        new(Glass, "Cam", "Glass", "زجاجي", AppTheme.Dark, "", "", "", "", "", "", "", "", "", ["#FF8EC5FF", "#FFFFB86B", "#FF7EE0A1"]),
        new("black", "Gece Karası", "Obsidian", "سبج", AppTheme.Dark, "#FF050505", "#FF000000", "#FF262628", "#14FFFFFF", "#FFF5F5F7", "#FF98989D", "#FF0A84FF", "#FF151517", "#26FFFFFF",
            ["#FF0A84FF", "#FFFF9F0A", "#FF30D158"]),
        new("lofi", "Sıcak Arşiv", "Warm Archive", "أرشيف دافئ", AppTheme.Dark, "#FF33271F", "#FF261C16", "#FF46372D", "#26F6E1C6", "#FFF7E8D4", "#FFC6A98E", "#FFE8915B", "#FF2E231C", "#33F6E1C6",
            ["#FFC9A47E", "#FFE8915B", "#FF8C6A55"]),
        new("pixelnight", "Piksel Gece", "Pixel Night", "ليلة بكسل", AppTheme.Dark, "#FF1B1538", "#FF100C24", "#FF2A2154", "#407B6CFF", "#FFEFEAFF", "#FFA99DDA", "#FFFF5FA2", "#FF18122F", "#557B6CFF",
            ["#FF7B6CFF", "#FFFF5FA2", "#FF4DE1FF"]),
        new("christmas", "Yılbaşı", "Christmas", "عيد الميلاد", AppTheme.Dark, "#FF113321", "#FF0A2015", "#FF1D4630", "#40E8C26A", "#FFFFF8EC", "#FFBAD4C3", "#FFE0343F", "#FF0E2A1B", "#55E8C26A",
            ["#FFE0343F", "#FF2F9E5A", "#FFE8C26A"]),
        new("ocean", "Derin Mavi", "Deep Current", "تيار عميق", AppTheme.Dark, "#FF0D2840", "#FF07192A", "#FF16395A", "#333FC1FF", "#FFE8F6FF", "#FF8FB9D6", "#FF3FC1FF", "#FF0B2135", "#443FC1FF",
            ["#FF3FC1FF", "#FF1B6CA8", "#FF7FE3D6"]),
        new("sunset", "Mercan Ufku", "Coral Horizon", "أفق مرجاني", AppTheme.Dark, "#FF331734", "#FF221024", "#FF4A2342", "#33FF8A5B", "#FFFFF1EA", "#FFDDAABB", "#FFFF8A5B", "#FF2A1329", "#44FF8A5B",
            ["#FFFF8A5B", "#FFFF5C8A", "#FFFFC857"]),
        new("forest", "Orman", "Forest", "الغابة", AppTheme.Dark, "#FF1A2A1E", "#FF111D14", "#FF27402E", "#338BD17C", "#FFEFF7EA", "#FFA9C2A2", "#FF8BD17C", "#FF16241A", "#448BD17C",
            ["#FF8BD17C", "#FF4E8C5A", "#FFD9C27A"]),
        new("graphite", "Grafit Mat", "Graphite Matte", "غرافيت مطفأ", AppTheme.Dark, "#FF2E3034", "#FF232528", "#FF3D4045", "#1FFFFFFF", "#FFF0F1F3", "#FFAAB0B8", "#FFB4BBC6", "#FF26282C", "#33FFFFFF",
            ["#FFB4BBC6", "#FF6E737B", "#FFE6E8EB"]),
        new("neon", "Neon Nabız", "Neon Pulse", "نبض نيون", AppTheme.Dark, "#FF0B0B12", "#FF050508", "#FF161620", "#6600F0FF", "#FFF4FEFF", "#FF8FB7C0", "#FF00F0FF", "#FF0C0C14", "#8800F0FF",
            ["#FF00F0FF", "#FFFF2BD6", "#FFB6FF3B"]),
        new("retro", "Retro", "Retro", "ريترو", AppTheme.Dark, "#FF2F2B22", "#FF221F18", "#FF433D30", "#33F2B33D", "#FFF6EBCB", "#FFC4B48E", "#FFF2B33D", "#FF29251D", "#44F2B33D",
            ["#FFF2B33D", "#FFD9603B", "#FF6BA292"]),
        new("mocha", "Moka", "Mocha", "موكا", AppTheme.Dark, "#FF1E1A26", "#FF15121B", "#FF2D2738", "#26CBA6F7", "#FFE8E0F5", "#FFA89FBA", "#FFCBA6F7", "#FF1A1621", "#33CBA6F7",
            ["#FFCBA6F7", "#FFF5C2E7", "#FF89DCEB"]),
        new("paper", "Fildişi Kâğıt", "Ivory Paper", "ورق عاجي", AppTheme.Light, "#FFF6F3EC", "#FFEDE8DE", "#FFFFFFFF", "#22000000", "#FF23201B", "#FF686050", "#FF2F6FEB", "#FFFBF9F4", "#26000000",
            ["#FFEDE8DE", "#FF2F6FEB", "#FF23201B"]),
        new("sakura", "Sakura", "Sakura", "ساكورا", AppTheme.Light, "#FFFBEAF0", "#FFF3D9E3", "#FFFFFFFF", "#26E85D8E", "#FF3A2430", "#FF704F5D", "#FFE85D8E", "#FFFFF6F9", "#33E85D8E",
            ["#FFF3D9E3", "#FFE85D8E", "#FF9BC88B"]),
        new("aurora", "Kutup Işıkları", "Aurora Drift", "وهج الشفق", AppTheme.Dark, "#FF15303B", "#FF111A30", "#FF1F4250", "#407BF5CD", "#FFE9FFF7", "#FFA3CECA", "#FF7BF5CD", "#FF152639", "#557BF5CD",
            ["#FF7BF5CD", "#FF99A8FF", "#FFE2A8FF"]),
        new("cinder", "Kor Ateşi", "Cinder Glow", "وهج الجمر", AppTheme.Dark, "#FF3F211B", "#FF211310", "#FF57322A", "#40FFAB73", "#FFFFF1E8", "#FFDBB3A2", "#FFFFAB73", "#FF301B17", "#55FFAB73",
            ["#FFFFAB73", "#FFF46C62", "#FFF5D88A"]),
        new("violetink", "Mor Mürekkep", "Violet Ink", "حبر بنفسجي", AppTheme.Dark, "#FF352349", "#FF1D152B", "#FF45345C", "#40DAB4FF", "#FFF8F0FF", "#FFCEBDE3", "#FFDAB4FF", "#FF281C38", "#55DAB4FF",
            ["#FFDAB4FF", "#FFF2A9CD", "#FFA1AEFF"]),
        new("dunelight", "Kum Işığı", "Dune Light", "ضوء الكثبان", AppTheme.Light, "#FFF7EAD0", "#FFEBD8B6", "#FFFFF7E9", "#40875A27", "#FF302218", "#FF6B5139", "#FF87521E", "#FFFFF8EB", "#40875A27",
            ["#FFEBD8B6", "#FF87521E", "#FF56715F"]),
        new("tidalporcelain", "Gelgit Porseleni", "Tidal Porcelain", "خزف المدّ", AppTheme.Light, "#FFE5F5F4", "#FFCFE6EA", "#FFF6FDFD", "#4032717D", "#FF142F38", "#FF3E5D65", "#FF086674", "#FFF0FBFC", "#4032717D",
            ["#FFCFE6EA", "#FF086674", "#FF5D568C"]),
        new("orchidfog", "Orkide Sisi", "Orchid Fog", "ضباب الأوركيد", AppTheme.Light, "#FFF2ECFA", "#FFE3D8F1", "#FFFFFBFF", "#406E4D90", "#FF32233D", "#FF62536D", "#FF6D4692", "#FFF9F4FF", "#406E4D90",
            ["#FFE3D8F1", "#FF6D4692", "#FF9A4F66"]),
        new("coastalglass", "Kıyı Camı", "Coastal Glass", "زجاج ساحلي", AppTheme.Light, "#FFF4F9FF", "#FFD7E8FA", "#FFFFFFFF", "#40427DBB", "#FF182A44", "#FF435975", "#FF225FA6", "#FFF2F8FF", "#685986B6",
            ["#FF9ECAF2", "#FF225FA6", "#FFEDF7FF"]),
        new("aubergineshell", "Patlıcan Moru", "Aubergine Shell", "أرجوان باذنجاني", AppTheme.Dark, "#FF3C253E", "#FF241429", "#FF4C3450", "#44F89B69", "#FFFFF2ED", "#FFD7BDC9", "#FFFFA576", "#FF302035", "#66E97C55",
            ["#FF6A4072", "#FFFFA576", "#FFC7ADD2"]),
        new("mica", "Mika Kayrağı", "Mica Slate", "أردواز ميكا", AppTheme.Dark, "#FF27364A", "#FF151F2F", "#FF324359", "#448ABDF5", "#FFF2F8FF", "#FFB7C9DE", "#FF90CAFF", "#FF1C293B", "#5592C8FF",
            ["#FF283F58", "#FF90CAFF", "#FFBDD7E9"]),
        new("mintmaterial", "Nane Işığı", "Mint Material", "نعناع مضيء", AppTheme.Light, "#FFE3F5E8", "#FFD0EBDA", "#FFF7FFF8", "#40498263", "#FF163527", "#FF405E4D", "#FF226A43", "#FFEFFAF1", "#55519571",
            ["#FFB3DDC4", "#FF226A43", "#FFEFF9E7"]),
        // 1.2.0: eight looks made with the Theme Studio (four dark, four light); each passes the same contrast check as a shared theme file.
        new("midnightbloom", "Gece Çiçeği", "Midnight Bloom", "زهرة منتصف الليل", AppTheme.Dark, "#FF1C1F3D", "#FF11122B", "#FF2B2F5C", "#406C7BFF", "#FFEEF0FF", "#FFB3B9E6", "#FF8E9BFF", "#FF191B38", "#556C7BFF",
            ["#FF8E9BFF", "#FFFF8FD1", "#FF7CE8E1"]),
        new("emberdusk", "Kızıl Alacakaranlık", "Ember Dusk", "غسق الجمر", AppTheme.Dark, "#FF3A1A18", "#FF260F0E", "#FF4F2623", "#40FF7A59", "#FFFFF0EB", "#FFE0B5AB", "#FFFF7A59", "#FF321615", "#55FF7A59",
            ["#FFFF7A59", "#FFFFC15E", "#FFD1495B"]),
        new("arcticnight", "Kutup Gecesi", "Arctic Night", "ليل قطبي", AppTheme.Dark, "#FF10282E", "#FF0A1A1F", "#FF193A42", "#4056D7E6", "#FFEAFCFF", "#FF9EC9D1", "#FF56D7E6", "#FF0E2227", "#5556D7E6",
            ["#FF56D7E6", "#FFB6F2D9", "#FF7FA8FF"]),
        new("moss", "Yosun Taşı", "Moss Stone", "حجر الطحلب", AppTheme.Dark, "#FF232A1F", "#FF161B14", "#FF323C2C", "#4099C97A", "#FFF1F6EA", "#FFB5C4A8", "#FF9CCB7B", "#FF1E241B", "#5599C97A",
            ["#FF9CCB7B", "#FFD9C27A", "#FF6FA39B"]),
        new("sandstonelight", "Kumtaşı", "Sandstone", "حجر رملي", AppTheme.Light, "#FFF4E9DD", "#FFE6D5C1", "#FFFFFAF4", "#40916B45", "#FF2E2118", "#FF65503E", "#FF9A4D1F", "#FFFFF9F1", "#40916B45",
            ["#FFE6D5C1", "#FF9A4D1F", "#FF5F7F6E"]),
        new("skylinen", "Gökyüzü Keteni", "Sky Linen", "كتان سماوي", AppTheme.Light, "#FFEAF3FB", "#FFD6E6F4", "#FFFAFDFF", "#403A6EA5", "#FF14283D", "#FF3F566E", "#FF1F5FA8", "#FFF3F9FE", "#403A6EA5",
            ["#FFD6E6F4", "#FF1F5FA8", "#FFE59E4A"]),
        new("rosequartz", "Gül Kuvars", "Rose Quartz", "كوارتز وردي", AppTheme.Light, "#FFF9E9EE", "#FFEFD3DC", "#FFFFFAFC", "#40A8456B", "#FF35202A", "#FF6B4A58", "#FFA83C68", "#FFFFF5F8", "#40A8456B",
            ["#FFEFD3DC", "#FFA83C68", "#FF6C8E7B"]),
        new("limeparchment", "Misket Parşömeni", "Lime Parchment", "رقّ ليموني", AppTheme.Light, "#FFF2F5DC", "#FFE1E8C2", "#FFFCFDF0", "#40697A2E", "#FF232A12", "#FF4F5A32", "#FF4C6E12", "#FFFAFCEC", "#40697A2E",
            ["#FFE1E8C2", "#FF4C6E12", "#FFB5642F"])
    ];

    private static ThemeStyle[] _custom = [];
    private static ThemeStyle? _preview;

    /// <summary>The looks the user imported and kept (from the settings file).</summary>
    public static IReadOnlyList<ThemeStyle> Custom => _custom;

    /// <summary>Every look the user can pick: the built-in ones, then the imported ones.</summary>
    public static IEnumerable<ThemeStyle> Available => All.Concat(_custom);

    internal static void SetCustom(IReadOnlyList<ThemeFile>? themes) =>
        _custom = (ThemeFile.CleanList(themes) ?? []).Select(theme => theme.ToStyle()).ToArray();

    /// <summary>A theme being tried before it is kept: found by <see cref="Find"/> but never saved.</summary>
    internal static void SetPreview(ThemeStyle? style) => _preview = style;
    internal static ThemeStyle? Preview => _preview;

    public static ThemeStyle Find(string? id) =>
        All.FirstOrDefault(s => s.Id == id) ?? _custom.FirstOrDefault(s => s.Id == id) ?? (_preview is { } p && p.Id == id ? p : null) ?? All[0];

    /// <summary>The overlay for <paramref name="style"/>, or null for Glass (the palette alone).</summary>
    public static ResourceDictionary? Overlay(ThemeStyle style)
    {
        if (style.Id == Glass) return null;
        var light = style.Base == AppTheme.Light;
        var d = new ResourceDictionary();
        static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        static SolidColorBrush S(string hex) { var b = new SolidColorBrush(C(hex)); b.Freeze(); return b; }
        static LinearGradientBrush V(string top, string bottom) { var b = new LinearGradientBrush(C(top), C(bottom), 90); b.Freeze(); return b; }
        static string Alpha(string hex, byte a) => $"#{a:X2}{hex[3..]}";
        var overlay = light ? "#FF000000" : "#FFFFFFFF";

        d["DockMaterial"] = V(style.DockTop, style.DockBottom);
        d["DockBorderMaterial"] = V(style.Edge, Alpha(style.Edge, 0x10));
        d["MenuMaterial"] = V(style.Popup, style.Popup);
        d["WidgetPopupFill"] = V(style.Popup, style.Popup);
        d["SurfacePopup"] = S(style.Popup);
        d["MenuStroke"] = S(style.Edge);
        d["MenuDivider"] = S(Alpha(style.Text, 0x22));
        d["TextPrimary"] = S(style.Text);
        d["TextSecondary"] = S(style.TextSecondary);
        d["WidgetTileFill"] = S(style.Tile);
        d["WidgetTileStroke"] = S(style.TileStroke);
        d["WidgetHoverOverlay"] = S(Alpha(overlay, 0x16));
        d["WidgetPressedOverlay"] = S(Alpha(overlay, 0x26));
        d["WidgetTrack"] = S(Alpha(style.Text, 0x30));
        d["WidgetAccent"] = S(style.Accent);
        d["DockTileFill"] = S(Alpha(style.Tile, 0xCC));
        d["DockTileStroke"] = S(style.TileStroke);
        d["SurfaceHover"] = S(Alpha(overlay, 0x1E));
        d["SurfacePressed"] = S(Alpha(overlay, 0x30));
        d["IndicatorBrush"] = S(Alpha(style.Text, 0xB0));
        d["NotificationBrush"] = S(style.Accent);
        d["PanelFrostTint"] = C(Alpha(style.DockBottom, 0xD8));
        d["PanelTile"] = S(Alpha(style.Tile, 0xE6));
        d["PanelTileHover"] = S(style.Tile);
        d["PanelTileStroke"] = S(style.TileStroke);
        ThemePatterns.Add(d, style);
        return d;
    }
}
