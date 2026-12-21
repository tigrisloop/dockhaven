using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// tools/en_keys.json is the English base of every translation (Weblate reads it). It must hold exactly the texts the code writes:
/// the UiText.Entries, the English of each error message, and the English first argument of every inline T("English", "Arabic").
/// </summary>
public partial class EnglishKeysTests
{
    // Same rule as tools/gather.py. Recovery is its own program with no language files; lite, tools and Tests hold no UI texts.
    [GeneratedRegex(@"(?<![A-Za-z0-9_$])T\(\s*""([^""\\\r\n]*)""\s*,\s*\$?""")]
    private static partial Regex InlineText();
    private static readonly HashSet<string> SkippedFolders = ["bin", "obj", "tools", "Tests", "Recovery", "lite", "artifacts"];

    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "tools", "en_keys.json"))) return dir.FullName;
        throw new InvalidOperationException("tools/en_keys.json not found above " + AppContext.BaseDirectory);
    }

    private static IEnumerable<string> SourceFiles(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*.cs")) yield return file;
        foreach (var sub in Directory.EnumerateDirectories(folder))
        {
            var name = Path.GetFileName(sub);
            if (name.StartsWith('.') || SkippedFolders.Contains(name)) continue;
            foreach (var file in SourceFiles(sub)) yield return file;
        }
    }

    private static Dictionary<string, string> EnglishBase() =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Root(), "tools", "en_keys.json")))!;

    [Fact]
    public void EnKeysHoldsExactlyTheTextsTheCodeWrites()
    {
        var expected = new Dictionary<string, string>(UiText.EnglishTexts);
        foreach (var text in UiText.ErrorEnglishTexts) expected[text] = text;
        foreach (var file in SourceFiles(Root()))
            foreach (Match match in InlineText().Matches(File.ReadAllText(file)))
                expected.TryAdd(match.Groups[1].Value, match.Groups[1].Value);

        var actual = EnglishBase();
        var missing = expected.Keys.Except(actual.Keys).Order().ToList();
        var stale = actual.Keys.Except(expected.Keys).Order().ToList();
        var changed = expected.Where(e => actual.TryGetValue(e.Key, out var value) && value != e.Value).Select(e => e.Key).Order().ToList();
        Assert.True(missing.Count == 0, $"tools/en_keys.json misses {missing.Count} text(s) the code writes (run tools/gather.py for inline T() texts): {string.Join(" | ", missing.Take(8))}");
        Assert.True(stale.Count == 0, $"tools/en_keys.json keeps {stale.Count} text(s) the code no longer writes: {string.Join(" | ", stale.Take(8))}");
        Assert.True(changed.Count == 0, $"tools/en_keys.json has an old English text for {changed.Count} key(s): {string.Join(" | ", changed.Take(8))}");
    }

    [Fact]
    public void OnlyRealPluralFamiliesEndInAPluralSuffix()
    {
        // "Name_one" is read as the "one" form of "Name", so a key such as "BtKind_other" must not be a plain text.
        var keys = EnglishBase().Keys.ToHashSet();
        var orphans = keys.Where(k => Regex.IsMatch(k, "_(zero|one|two|few|many)$") && !keys.Contains(Regex.Replace(k, "_[a-z]+$", "_other"))).Order().ToList();
        Assert.True(orphans.Count == 0, "plural suffix without a _other text: " + string.Join(", ", orphans));
    }
}
