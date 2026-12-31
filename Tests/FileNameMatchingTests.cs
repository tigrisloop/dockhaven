using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// The own name index holds and matches its names in dockhaven_native.dll. It answers exactly as .NET's OrdinalIgnoreCase
/// would: here over made-up names of letters whose cases are odd, against that rule written out.
/// </summary>
public sealed class FileNameMatchingTests : IDisposable
{
    private static readonly string[] Letters =
        ["a", "A", "i", "I", "ı", "İ", "s", "S", "ſ", "k", "K", "\u212A", "µ", "Μ", "μ", "ÿ", "Ÿ", "ß", "ẞ", "é", "É", "e\u0301",
         "σ", "ς", "Σ", "ǅ", "ǆ", "Ǆ", "я", "Я", "م", "資", "ａ", "Ａ", "ⓐ", "Ⓐ", "𐐨", "𐐀", "𞤢", "𞤀", "\U00010D50", "\U00010D70", "😀", "1", " ", "_", ".", "'"];

    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("dh-match-");

    public void Dispose() => _temp.Delete(true);

    /// <summary>Against every letter there is, sorted by .NET's own rule: what it takes as equal has one capital in the table.</summary>
    [Fact]
    public void TheCaseTableIsDotNetsOwnRule()
    {
        var pairs = FileNameStore.CasePairs();
        var capital = pairs.Chunk(2).ToDictionary(pair => (int)pair[0], pair => (int)pair[1]);
        var all = Enumerable.Range(0, 0x20000).Where(letter => letter is < 0xD800 or > 0xDFFF)
            .Select(letter => (Letter: letter, Text: char.ConvertFromUtf32(letter))).OrderBy(one => one.Text, StringComparer.OrdinalIgnoreCase).ToList();
        int Capital(int letter) => capital.GetValueOrDefault(letter, letter);
        for (var i = 1; i < all.Count; i++)
            Assert.True(StringComparer.OrdinalIgnoreCase.Equals(all[i - 1].Text, all[i].Text) == (Capital(all[i - 1].Letter) == Capital(all[i].Letter)),
                $"U+{all[i - 1].Letter:X4} and U+{all[i].Letter:X4}");
        // Above U+FFFF only the second half of a letter changes: the native side counts on it.
        Assert.All(capital.Where(pair => pair.Key > 0xFFFF), pair => Assert.Equal(pair.Key >> 10, pair.Value >> 10));
    }

    [Fact]
    public void ListsChangeWithoutRegardToCaseAndComeBackAsTheyWentIn()
    {
        using var list = new FileNameStore();
        var many = Enumerable.Range(0, 600).Select(i => new FileNameStore.Item($"qzx {i} ملف \ud800 end", long.MaxValue - i)).ToList();
        list.Put(@"Q:\Ünder", [new("Sub", 1), new("é.txt", -1)]);
        list.Put(@"q:\ÜNDER\SUB", many);                       // more than one buffer's worth
        list.Put(@"Q:\Ünder\Sub\deeper", [new("x", 5)]);        // not in the listing above it, so it stays
        list.Put(@"Q:\other", []);
        Assert.Equal((603, 4), list.Count);
        Assert.True(list.Has(@"q:\ünder\sub"));

        var folders = list.Folders().ToDictionary(one => one.Folder, one => one.Items);
        Assert.Equal(many, folders[@"q:\ÜNDER\SUB"]);
        Assert.Equal([new("Sub", 1), new("é.txt", -1)], folders[@"Q:\Ünder"]);
        Assert.Empty(folders[@"Q:\other"]);

        list.Add(@"q:\ünder", new("É.TXT", 7));                  // in place of the one that equals it
        list.Add(@"Q:\not listed", new("qzx", 1));
        Assert.Equal((603, 4), list.Count);
        Assert.Equal([new("Sub", 1), new("É.TXT", 7)], list.Folders().Single(one => one.Folder == @"Q:\Ünder").Items);

        list.Remove(@"Q:\ünder", "é.Txt");
        Assert.Equal((602, 4), list.Count);

        list.Forget(@"Q:\ÜNDER");                                // takes what was in it along
        Assert.Equal((1, 2), list.Count);
        Assert.False(list.Has(@"Q:\Ünder\Sub"));
        Assert.True(list.Has(@"Q:\Ünder\Sub\deeper"));

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Equal([@"Q:\Ünder\Sub\deeper\x"], list.Search(["X"], [], CancellationToken.None));
        Assert.Empty(list.Search(["X"], [], cancelled.Token));
    }

    [Fact]
    public void AnyNameAndAnyTextMatchAndRankAsOrdinalIgnoreCaseDoes()
    {
        var random = new Random(7);
        string Made(int most) => string.Concat(Enumerable.Range(0, random.Next(1, most)).Select(_ => Letters[random.Next(Letters.Length)]));

        var folders = new[] { @"Q:\qzx", @"Q:\qzx\Ünder", @"Q:\qzx\ünder\deep", @"Q:\qzx\𐐀", @"Q:\qzx\out", @"Q:\qzx\outside", @"R:\" }
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var all = new List<(string Folder, string Name, long Written)>();
        foreach (var folder in folders)
            for (var i = 0; i < 400; i++)
                all.Add((folder, Made(9), new DateTime(2026, 1, 1).Ticks + all.Count * 7919L % 100_003));   // every date its own

        var file = Path.Combine(_temp.FullName, "file-name-index.bin");
        using (var writer = new BinaryWriter(new FileStream(file, FileMode.Create)))
        {
            writer.Write(0x494E4844u);
            writer.Write(1);
            writer.Write(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks);
            writer.Write(all.Count);
            writer.Write(folders.Length);
            foreach (var folder in folders)
            {
                var names = all.Where(one => one.Folder == folder).ToList();
                writer.Write(folder);
                writer.Write(names.Count);
                foreach (var (_, name, written) in names) { writer.Write(name); writer.Write(written); }
            }
        }

        var settings = new FileSearchSettings { ExcludedFolders = [@"q:\QZX\OUT", @"Q:\qzx\ünder\a"] };
        var index = new FileNameIndex(file, () => [], () => false, TimeSpan.FromDays(1));
        try
        {
            index.Start([]);
            NameIndexFixture.Until(() => index.Read().Names == all.Count);
            var hits = 0;
            for (var round = 0; round < 1500; round++)
            {
                // Mostly a piece of a real name in another case, so that there is something to find.
                var piece = all[random.Next(all.Count)].Name;
                piece = (round % 3) switch { 0 => piece.ToUpperInvariant(), 1 => piece.ToLowerInvariant(), _ => Made(4) };
                var typed = round % 5 == 0 ? $"{piece} {Made(3)}" : piece;
                var expected = WindowsSearchIndex.Words(typed) is not { } words ? [] : all
                    .Where(one => words.All(word => one.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))
                    .Select(one => (Path: System.IO.Path.Join(one.Folder, one.Name), one.Name, one.Written))
                    .Where(one => !settings.Excludes(one.Path))
                    .OrderByDescending(one => one.Name.StartsWith(words[0], StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(one => one.Written)
                    .Take(50).Select(one => one.Path).ToArray();

                Assert.Equal(expected, index.Search(typed, settings, CancellationToken.None));
                hits += expected.Length;
            }
            Assert.True(hits > 3_000, $"Too little was found to prove anything: {hits}.");
        }
        finally { index.Stop(); }
    }
}
