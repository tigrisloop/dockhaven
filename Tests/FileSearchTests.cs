using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// File search on the Windows index. The provider takes no parameters, so what the person types is hostile input to the query
/// language: these tests are the proof that nothing of it can leave its place in the query.
/// </summary>
public class FileSearchQueryTests
{
    [Theory]
    [InlineData("report", "'\"report*\"'")]
    [InlineData("annual  report", "'\"annual*\" AND \"report*\"'")]
    [InlineData("report.final_v2-old", "'\"report*\" AND \"final*\" AND \"v2*\" AND \"old*\"'")]
    [InlineData("it's", "'\"it''s*\"'")]                                              // a quote inside a word is doubled
    [InlineData("say \"hi\" ' there", "'\"say*\" AND \"hi*\" AND \"there*\"'")]          // a double quote would close the phrase
    [InlineData("x'; DELETE", "'\"x*\" AND \"DELETE*\"'")]
    [InlineData("100%_[ab]*?", "'\"100*\" AND \"ab*\"'")]                              // wildcards of LIKE and CONTAINS
    [InlineData("ab) OR (\"cd", "'\"ab*\" AND \"OR*\" AND \"cd*\"'")]                      // brackets and words of CONTAINS
    [InlineData("ab\0cd\r\n\tef\u200Fgh", "'\"ab*\" AND \"cd*\" AND \"ef*\" AND \"gh*\"'")]    // control and direction characters
    [InlineData("İstanbul şehir", "'\"İstanbul*\" AND \"şehir*\"'")]
    [InlineData("تَقرير ٢٠٢٦", "'\"تَقرير*\" AND \"٢٠٢٦*\"'")]
    [InlineData("\U00020000\U00020001 \U0001F600", "'\"\U00020000\U00020001*\"'")]        // letters beyond the first plane stay whole
    public void TheTypedTextBecomesWordsInsideOneLiteral(string typed, string literal) =>
        Assert.Equal(literal, WindowsSearchIndex.Condition(typed));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]                 // one letter would ask for half the disk
    [InlineData("%%")]
    [InlineData("-- ..")]             // punctuation only makes the provider fail
    [InlineData("\"\"''")]
    public void NothingToSearchForGivesNoQuery(string typed)
    {
        Assert.Null(WindowsSearchIndex.Condition(typed));
        Assert.Null(WindowsSearchIndex.NameQuery(typed, []));
        Assert.Null(WindowsSearchIndex.ContentQuery(typed, []));
    }

    [Fact]
    public void VeryLongTextIsCut()
    {
        Assert.Equal("'\"" + new string('q', 64) + "*\"'", WindowsSearchIndex.Condition(new string('q', 100_000)));
        var many = WindowsSearchIndex.Condition(string.Join(' ', Enumerable.Range(10, 500).Select(i => "w" + i)))!;
        Assert.Equal(8, many.Split(" AND ").Length);
        Assert.EndsWith("*\"'", many);
    }

    [Fact]
    public void EveryCharacterStaysInsideItsQuotes()
    {
        // Every character of the first plane, alone and between letters: the quotes of the literal always pair up.
        for (var c = 1; c < 0xFFFF; c++)
        {
            if (char.IsSurrogate((char)c)) continue;
            var literal = WindowsSearchIndex.Condition("ab" + (char)c + "cd")!;
            Assert.Matches("^'(\"([^\"'*%()\\[\\]\\p{Cc}]|'')+\\*\"( AND )?)+'$", literal);
        }
    }

    [Fact]
    public void NamesAndContentsAreAskedOfTheFilesOfTheIndexOnly()
    {
        Assert.Equal("SELECT TOP 50 System.ItemUrl FROM SystemIndex WHERE SCOPE='file:' " +
            "AND CONTAINS(System.FileName,'\"qzx*\"') ORDER BY System.DateModified DESC", WindowsSearchIndex.NameQuery("qzx", []));
        Assert.Equal("SELECT TOP 16 System.ItemUrl FROM SystemIndex WHERE SCOPE='file:' " +
            "AND CONTAINS(System.Search.Contents,'\"qzx*\"') ORDER BY System.DateModified DESC", WindowsSearchIndex.ContentQuery("qzx", []));
    }

    [Fact]
    public void AnExcludedFolderIsLeftOutByTheQueryWithItsNameEscaped()
    {
        var query = WindowsSearchIndex.NameQuery("qzx", [@"C:\Users\qzx\Bob's ""own""", "D:\\", "E:\\a\nb"])!;

        Assert.Contains(" AND NOT SCOPE='file:C:/Users/qzx/Bob''s \"own\"'", query);
        Assert.Contains(" AND NOT SCOPE='file:D:/'", query);
        Assert.Contains(" AND NOT SCOPE='file:E:/ab'", query);
        Assert.Contains("NOT SCOPE", WindowsSearchIndex.ContentQuery("qzx", [@"C:\private"]));
    }

    /// <summary>The provider fails on a very long query (100 excluded folders did, here): it gets the first ones, and the rest is filtered after.</summary>
    [Fact]
    public void ALongListOfExcludedFoldersDoesNotMakeTheQueryTooLong()
    {
        var many = WindowsSearchIndex.NameQuery("qzx", [.. Enumerable.Range(0, 100).Select(i => @"C:\qzx\" + i)])!;
        Assert.Equal(30, many.Split("NOT SCOPE").Length - 1);

        var deep = WindowsSearchIndex.NameQuery("qzx", [.. Enumerable.Range(0, 30).Select(i => @"C:\" + new string('d', 500) + i)])!;
        Assert.InRange(deep.Length, 1, 4000);
    }
}

public class FileSearchSettingsTests
{
    [Fact]
    public void WindowsSearchIsOnUntilTurnedOffAndNothingIsExcludedAtFirst()
    {
        var settings = new FileSearchSettings();

        Assert.False(settings.Off);
        Assert.Empty(settings.ExcludedFolders);
        Assert.False(settings.Excludes(@"C:\qzx\a.txt"));
    }

    [Theory]
    [InlineData(@"C:\qzx\Private", true)]
    [InlineData(@"c:\QZX\private\deep\a.txt", true)]
    [InlineData(@"C:\qzx\Private2\a.txt", false)]        // a folder, not a beginning of a name
    [InlineData(@"C:\qzx\a.txt", false)]
    [InlineData(@"D:\anything", true)]
    public void AnExcludedFolderCoversWhatIsInIt(string path, bool excluded) =>
        Assert.Equal(excluded, new FileSearchSettings { ExcludedFolders = [@"C:\qzx\Private", "D:\\"] }.Excludes(path));

    [Fact]
    public void CleanKeepsFullFolderPathsOnce()
    {
        var cleaned = new FileSearchSettings
        {
            ExcludedFolders = [@"C:\qzx\a\", "C:/qzx/a", @"C:\qzx\b\..\c", null!, "", "relative", @"\rooted", "C:\\bad\0name", @"C:\" + new string('x', 2000), @"\\server\share\f", "D:\\"]
        }.Clean();

        Assert.Equal([@"C:\qzx\a", @"C:\qzx\c", @"\\server\share\f", "D:\\"], cleaned.ExcludedFolders);
        Assert.Equal(100, new FileSearchSettings { ExcludedFolders = [.. Enumerable.Range(0, 500).Select(i => @"C:\qzx\" + i)] }.Clean().ExcludedFolders.Count);
        Assert.Empty(new FileSearchSettings { ExcludedFolders = null! }.Clean().ExcludedFolders);
    }

    /// <summary>Records are compared by value, a list inside by reference: an unchanged record must stay itself.</summary>
    [Fact]
    public void CleanOfACleanRecordChangesNothing()
    {
        var settings = new FileSearchSettings { ExcludedFolders = [@"C:\qzx\a"] };

        Assert.Same(settings, settings.Clean());
    }

    [Fact]
    public void TheSettingsAreKeptAndAnOldFileLoads()
    {
        var folder = Directory.CreateTempSubdirectory("dh-fs-");
        try
        {
            var path = Path.Combine(folder.FullName, "feature-settings.json");
            var store = new DockSettingsStore(path);
            Assert.Null(store.Load().Settings.FileSearch);
            Assert.Null(store.Save(new DockSettings { FileSearch = new() { Off = true, ExcludedFolders = [@"C:\qzx\a"] } }));
            var loaded = store.Load().Settings.FileSearch!;
            Assert.True(loaded.Off);
            Assert.Equal([@"C:\qzx\a"], loaded.ExcludedFolders);

            File.WriteAllText(path, """{"FileSearch":{"ExcludedFolders":null}}""");
            Assert.Empty(store.Load().Settings.FileSearch!.ExcludedFolders);
        }
        finally { folder.Delete(true); }
    }

    /// <summary>Folder names are private: a backup does not carry them, and restoring one keeps this PC's list.</summary>
    [Fact]
    public void ExcludedFoldersStayOnThisPc()
    {
        var root = Directory.CreateTempSubdirectory("dh-fs-");
        try
        {
            var mine = root.CreateSubdirectory("mine").FullName;
            var store = new DockSettingsStore(Path.Combine(mine, "feature-settings.json"));
            Assert.Null(store.Save(new DockSettings { FileSearch = new() { Off = true, ExcludedFolders = [@"C:\qzx\secretfolder"] } }));
            var zip = Path.Combine(root.FullName, "backup.zip");

            SettingsBackup.Export(mine, zip);
            using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
            using (var reader = new StreamReader(archive.GetEntry("feature-settings.json")!.Open()))
                Assert.DoesNotContain("secretfolder", reader.ReadToEnd());

            SettingsBackup.Import(mine, zip);
            var restored = store.Load().Settings.FileSearch!;
            Assert.True(restored.Off);
            Assert.Equal([@"C:\qzx\secretfolder"], restored.ExcludedFolders);
        }
        finally { root.Delete(true); }
    }
}
