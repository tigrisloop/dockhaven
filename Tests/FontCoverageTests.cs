using System.IO;
using System.Text.Json;
using System.Windows.Media;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The bundled fonts are subset (tools/subset_fonts.py). Every Latin, Greek, Cyrillic and Arabic character the app's own texts use must still have a glyph.</summary>
public class FontCoverageTests
{
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        return root ?? throw new InvalidOperationException("repository root not found");
    }

    private static GlyphTypeface Load(string file) => new(new Uri(Path.Combine(Root(), "Assets", "Fonts", file)));

    private static bool IsLatinGreekCyrillic(int c) => (c is >= 0x20 and <= 0x24F && c is not (>= 0x7F and <= 0x9F)) || c is (>= 0x300 and <= 0x52F);
    private static bool IsArabic(int c) => c is (>= 0x600 and <= 0x6FF) or (>= 0x750 and <= 0x77F);

    private static IEnumerable<(string Source, int Char)> Texts()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "Assets", "Lang"), "*.json"))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var entry in document.RootElement.EnumerateObject())
                if (entry.Value.ValueKind == JsonValueKind.String)
                    foreach (var rune in entry.Value.GetString()!.EnumerateRunes()) yield return (Path.GetFileName(file), rune.Value);
        }
        foreach (var rune in File.ReadAllText(Path.Combine(Root(), "Services", "UiText.Arabic.cs")).EnumerateRunes()) yield return ("UiText.Arabic.cs", rune.Value);
    }

    [Theory]
    [InlineData("Inter-Regular.ttf"), InlineData("Inter-SemiBold.ttf"), InlineData("Inter-Bold.ttf")]
    public void InterDrawsEveryLatinGreekAndCyrillicCharacterOfTheTexts(string file)
    {
        var map = Load(file).CharacterToGlyphMap;
        var missing = Texts().Where(t => IsLatinGreekCyrillic(t.Char) && !map.ContainsKey(t.Char)).Select(t => $"{t.Source}: U+{t.Char:X4}").Distinct().ToArray();
        Assert.Empty(missing);
    }

    [Theory]
    [InlineData("NotoSansArabic-Regular.ttf"), InlineData("NotoSansArabic-SemiBold.ttf"), InlineData("NotoSansArabic-Bold.ttf")]
    public void NotoSansArabicDrawsEveryArabicCharacterOfTheTexts(string file)
    {
        var map = Load(file).CharacterToGlyphMap;
        var missing = Texts().Where(t => IsArabic(t.Char) && !map.ContainsKey(t.Char)).Select(t => $"{t.Source}: U+{t.Char:X4}").Distinct().ToArray();
        Assert.Empty(missing);
    }
}
