using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>Why a theme file was refused: a UiText key and the value it names (a field, a colour pair).</summary>
internal sealed record ThemeFileProblem(string Key, params object[] Values)
{
    public string Message => UiText.Format(Key, Values);
}

/// <summary>
/// A look someone made and shared: a small JSON file with the colours of a <see cref="ThemeStyle"/>
/// ("format": "dockhaven-theme", "version": 1). Anything from outside is untrusted, so the file is size-capped, read strictly
/// (every colour a hex code; fields it does not know are ignored) and refused when its text could not be read on its own surfaces.
/// A theme can only set colours: it cannot run anything, load a file or open an address.
/// </summary>
public sealed record ThemeFile(
    string Format = ThemeFile.FormatName,
    int Version = ThemeFile.CurrentVersion,
    string Name = "",
    string Base = "dark",
    string DockTop = "",
    string DockBottom = "",
    string Tile = "",
    string TileStroke = "",
    string Text = "",
    string TextSecondary = "",
    string Accent = "",
    string Popup = "",
    string Edge = "")
{
    public const string FormatName = "dockhaven-theme";
    public const int CurrentVersion = 1;
    public const int MaxBytes = 16 * 1024;
    public const int MaxNameLength = 40;
    public const int MaxCustomThemes = 12;
    public const string FileExtension = ".dockhaven-theme";

    private static readonly Regex HexColour = new("^#(?:[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] ColourFields = ["dockTop", "dockBottom", "tile", "tileStroke", "text", "textSecondary", "accent", "popup", "edge"];
    private static readonly HashSet<string> KnownFields = new(["format", "version", "name", "base", .. ColourFields], StringComparer.Ordinal);
    // Surfaces carry text, so they must be (almost) solid: what shows through them would change what the text sits on.
    private static readonly string[] SurfaceFields = ["dockTop", "dockBottom", "tile", "popup"];
    private const byte MinSurfaceAlpha = 0xCC;
    // The accent is a highlight (a dot, a bar), not text: it only has to be visible, not AA.
    private const double TextContrast = 4.5, SecondaryContrast = 3.0, AccentContrast = 2.0;

    /// <summary>Reads a theme file from disk: refuses one that is too big before reading it.</summary>
    internal static (ThemeFile? Theme, ThemeFileProblem? Problem) Read(string path)
    {
        try
        {
            if (new FileInfo(path).Length > MaxBytes) return (null, new ThemeFileProblem("ThemeProblemTooBig", MaxBytes / 1024));
            return Parse(File.ReadAllText(path, Encoding.UTF8));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, new ThemeFileProblem("ThemeProblemUnreadable"));
        }
    }

    internal static (ThemeFile? Theme, ThemeFileProblem? Problem) Parse(string json)
    {
        if (json.Length > MaxBytes) return (null, new ThemeFileProblem("ThemeProblemTooBig", MaxBytes / 1024));
        JsonDocument document;
        try { document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow }); }
        catch (JsonException) { return (null, new ThemeFileProblem("ThemeProblemNotTheme")); }
        using (document)
        try
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (null, new ThemeFileProblem("ThemeProblemNotTheme"));
            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                // A field this version does not know (a newer 1.x file may add some) is ignored, never acted on.
                if (!KnownFields.Contains(property.Name)) continue;
                if (!values.TryAdd(property.Name, property.Value)) return (null, new ThemeFileProblem("ThemeProblemField", Shorten(property.Name)));
            }
            if (!values.TryGetValue("format", out var format) || format.ValueKind != JsonValueKind.String || format.GetString() != FormatName)
                return (null, new ThemeFileProblem("ThemeProblemNotTheme"));
            if (!values.TryGetValue("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number < 1)
                return (null, new ThemeFileProblem("ThemeProblemField", "version"));
            if (number > CurrentVersion) return (null, new ThemeFileProblem("ThemeProblemNewer"));
            if (!values.TryGetValue("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String || CleanName(nameElement.GetString()) is not { Length: > 0 } name)
                return (null, new ThemeFileProblem("ThemeProblemField", "name"));
            if (!values.TryGetValue("base", out var baseElement) || baseElement.ValueKind != JsonValueKind.String)
                return (null, new ThemeFileProblem("ThemeProblemField", "base"));
            var baseName = baseElement.GetString();
            if (baseName is not ("dark" or "light")) return (null, new ThemeFileProblem("ThemeProblemField", "base"));
            var colours = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var field in ColourFields)
            {
                if (!values.TryGetValue(field, out var element) || element.ValueKind != JsonValueKind.String
                    || element.GetString() is not { } hex || !HexColour.IsMatch(hex))
                    return (null, new ThemeFileProblem("ThemeProblemField", field));
                colours[field] = Normalize(hex);
            }
            var theme = new ThemeFile(FormatName, number, name, baseName, colours["dockTop"], colours["dockBottom"], colours["tile"], colours["tileStroke"],
                colours["text"], colours["textSecondary"], colours["accent"], colours["popup"], colours["edge"]);
            // Never a theme together with a problem: a caller that looks for the theme would use one that cannot be read.
            return theme.Check() is { } problem ? (null, problem) : (theme, null);
        }
        // A broken text (half of a character written as an escape) is only found when it is read.
        catch (InvalidOperationException) { return (null, new ThemeFileProblem("ThemeProblemNotTheme")); }
    }

    /// <summary>Is this file one we would accept? (Settings files are hand-editable too, so what they hold is checked again.)</summary>
    internal ThemeFileProblem? Check()
    {
        if (Format != FormatName || Version is < 1 or > CurrentVersion) return new ThemeFileProblem("ThemeProblemNotTheme");
        if (CleanName(Name) != Name || Name.Length == 0) return new ThemeFileProblem("ThemeProblemField", "name");
        if (Base is not ("dark" or "light")) return new ThemeFileProblem("ThemeProblemField", "base");
        var colours = new Dictionary<string, string>
        {
            ["dockTop"] = DockTop, ["dockBottom"] = DockBottom, ["tile"] = Tile, ["tileStroke"] = TileStroke, ["text"] = Text,
            ["textSecondary"] = TextSecondary, ["accent"] = Accent, ["popup"] = Popup, ["edge"] = Edge
        };
        foreach (var (field, hex) in colours)
            if (hex is null || !HexColour.IsMatch(hex)) return new ThemeFileProblem("ThemeProblemField", field);
        foreach (var field in SurfaceFields)
            if (ToColour(colours[field]).A < MinSurfaceAlpha) return new ThemeFileProblem("ThemeProblemTranslucent", field);
        var text = ToColour(Text);
        if (text.A != 0xFF) return new ThemeFileProblem("ThemeProblemTranslucent", "text");
        var surfaces = new[] { ("dockBottom", ToColour(DockBottom)), ("dockTop", ToColour(DockTop)), ("popup", ToColour(Popup)), ("tile", ToColour(Tile)) };
        foreach (var (field, surface) in surfaces)
        {
            var ratio = GlassQuality.Contrast(text, GlassQuality.Over(surface, Colors.Black));
            var onWhite = GlassQuality.Contrast(text, GlassQuality.Over(surface, Colors.White));
            if (Math.Min(ratio, onWhite) < TextContrast) return new ThemeFileProblem("ThemeProblemContrast", "text", field, TextContrast.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
        }
        var secondary = ToColour(TextSecondary);
        var accent = ToColour(Accent);
        foreach (var (field, surface) in new[] { ("dockBottom", ToColour(DockBottom)), ("popup", ToColour(Popup)) })
        {
            var flat = GlassQuality.Over(surface, Colors.Black);
            if (GlassQuality.Contrast(GlassQuality.Over(secondary, flat), flat) < SecondaryContrast)
                return new ThemeFileProblem("ThemeProblemContrast", "textSecondary", field, SecondaryContrast.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
            if (GlassQuality.Contrast(GlassQuality.Over(accent, flat), flat) < AccentContrast)
                return new ThemeFileProblem("ThemeProblemContrast", "accent", field, AccentContrast.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
        }
        return null;
    }

    /// <summary>The looks from a settings file that pass every check, at most <see cref="MaxCustomThemes"/>, one per id.</summary>
    internal static IReadOnlyList<ThemeFile>? CleanList(IReadOnlyList<ThemeFile>? themes)
    {
        if (themes is null) return null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return themes.Where(theme => theme is not null && theme.Check() is null && seen.Add(theme.Id)).Take(MaxCustomThemes).ToArray();
    }

    /// <summary>"custom-" and eight hex digits of the colours and name: the same theme imported twice is the same look.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Id
    {
        get
        {
            var text = string.Join('|', Name, Base, DockTop, DockBottom, Tile, TileStroke, Text, TextSecondary, Accent, Popup, Edge).ToUpperInvariant();
            return "custom-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..8].ToLowerInvariant();
        }
    }

    public const string IdPrefix = "custom-";

    /// <summary>The look the dock draws: the same record the built-in looks are made of.</summary>
    internal ThemeStyle ToStyle() => new(Id, Name, Name, Name, Base == "light" ? AppTheme.Light : AppTheme.Dark,
        DockTop, DockBottom, Tile, TileStroke, Text, TextSecondary, Accent, Popup, Edge, [Accent, Text, Tile]);

    /// <summary>A built-in or imported look written as a file others can import (Glass has no fixed colours, so it returns null).</summary>
    internal static ThemeFile? From(ThemeStyle style) => style.Id == ThemeStyles.Glass ? null : new ThemeFile(
        Name: CleanName(style.NameEn) ?? style.Id, Base: style.Base == AppTheme.Light ? "light" : "dark",
        DockTop: Normalize(style.DockTop), DockBottom: Normalize(style.DockBottom), Tile: Normalize(style.Tile), TileStroke: Normalize(style.TileStroke),
        Text: Normalize(style.Text), TextSecondary: Normalize(style.TextSecondary), Accent: Normalize(style.Accent), Popup: Normalize(style.Popup), Edge: Normalize(style.Edge));

    internal string ToJson() => JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["format"] = FormatName, ["version"] = Version, ["name"] = Name, ["base"] = Base,
        ["dockTop"] = DockTop, ["dockBottom"] = DockBottom, ["tile"] = Tile, ["tileStroke"] = TileStroke,
        ["text"] = Text, ["textSecondary"] = TextSecondary, ["accent"] = Accent, ["popup"] = Popup, ["edge"] = Edge
    }, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>A name without control or direction-changing characters, trimmed to <see cref="MaxNameLength"/>; null when nothing is left.</summary>
    internal static string? CleanName(string? name)
    {
        if (name is null) return null;
        var kept = new StringBuilder();
        foreach (var rune in name.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator
                or System.Globalization.UnicodeCategory.OtherNotAssigned or System.Globalization.UnicodeCategory.PrivateUse
                or System.Globalization.UnicodeCategory.Surrogate) continue;
            kept.Append(rune.ToString());
        }
        var clean = Regex.Replace(kept.ToString(), @"\s+", " ").Trim();
        if (clean.Length > MaxNameLength) clean = clean[..MaxNameLength].TrimEnd();
        return clean.Length == 0 ? null : clean;
    }

    private static string Shorten(string text) => text.Length <= 24 ? text : text[..24] + "…";

    /// <summary>"#RRGGBB" becomes "#FFRRGGBB" so every colour is written one way.</summary>
    private static string Normalize(string hex) => hex.Length == 7 ? "#FF" + hex[1..].ToUpperInvariant() : "#" + hex[1..].ToUpperInvariant();

    private static Color ToColour(string hex) => (Color)ColorConverter.ConvertFromString(Normalize(hex));
}
