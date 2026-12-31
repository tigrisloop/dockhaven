using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The theme gallery against a made-up index and made-up files: nothing here touches the network.</summary>
public sealed class ThemeGalleryTests : IDisposable
{
    private static readonly Uri Address = new("https://themes.example/gallery/index.json");
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-gallery-test-");

    public void Dispose() => _root.Delete(true);

    internal static byte[] Theme(string name = "Night Garden") => Encoding.UTF8.GetBytes($$"""
        {
          "format": "dockhaven-theme", "version": 1, "name": "{{name}}", "base": "dark",
          "dockTop": "#FF1B2A22", "dockBottom": "#FF101A15", "tile": "#FF24382D", "tileStroke": "#33FFFFFF",
          "text": "#FFF2FFF6", "textSecondary": "#FFA9C7B5", "accent": "#FF7BE0A1", "popup": "#FF15221B", "edge": "#44FFFFFF"
        }
        """);

    internal static Dictionary<string, object> Entry(byte[] theme, string id = "night-garden", string name = "Night Garden",
        string url = "themes/night.dockhaven-theme") => new()
    {
        ["id"] = id, ["name"] = name, ["author"] = "Someone", ["url"] = url, ["size"] = theme.Length,
        ["sha256"] = Convert.ToHexString(SHA256.HashData(theme)).ToLowerInvariant()
    };

    internal static byte[] Index(params Dictionary<string, object>[] themes) => JsonSerializer.SerializeToUtf8Bytes(
        new Dictionary<string, object> { ["format"] = "dockhaven-theme-index", ["version"] = 1, ["themes"] = themes });

    /// <summary>A stand-in for the web: answers from a table and writes down what was asked.</summary>
    internal sealed class Web : HttpMessageHandler
    {
        internal readonly Dictionary<string, byte[]> Files = [];
        internal readonly List<Uri> Asked = [];
        internal Uri? EndsAt; // where a redirect led

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!);
            if (!Files.TryGetValue(request.RequestUri!.AbsoluteUri, out var bytes))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
            if (EndsAt is not null) request.RequestUri = EndsAt;
            return Task.FromResult(new HttpResponseMessage { RequestMessage = request, Content = new ByteArrayContent(bytes) });
        }
    }

    private ThemeGallery Gallery(Web web) => new(web, _root.FullName);

    private static GalleryEntry Listed(byte[] theme, string id = "night-garden", string name = "Night Garden") =>
        ThemeGallery.ParseIndex(Index(Entry(theme, id, name)), Address).Index!.Themes.Single();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("http://themes.example/index.json")]
    [InlineData("ftp://themes.example/index.json")]
    [InlineData("file:///C:/index.json")]
    [InlineData(@"\\server\share\index.json")]
    [InlineData("themes.example/index.json")]
    [InlineData("https://user:secret@themes.example/index.json")]
    public void OnlyAPlainHttpsAddressCounts(string? text) => Assert.Null(ThemeGallery.AddressOf(text));

    [Fact]
    public void AGoodIndexIsReadAndItsAddressesResolved()
    {
        var theme = Theme();
        var (index, problem) = ThemeGallery.ParseIndex(Index(Entry(theme)), Address);

        Assert.Null(problem);
        var entry = Assert.Single(index!.Themes);
        Assert.Equal(0, index.Skipped);
        Assert.Equal("https://themes.example/gallery/themes/night.dockhaven-theme", entry.Download.AbsoluteUri);
        Assert.Equal(("night-garden", "Night Garden", "Someone", theme.Length), (entry.Id, entry.Name, entry.Author, entry.Size));
        Assert.Equal(SHA256.HashData(theme), entry.Digest);
    }

    public static TheoryData<string, object?> BadFields => new()
    {
        { "id", "Night Garden" }, { "id", "../night" }, { "id", null }, { "id", new string('a', 65) },
        { "name", "" }, { "name", 4 },
        { "url", "http://themes.example/night.dockhaven-theme" }, { "url", "night.exe" }, { "url", "night.dockhaven-theme.exe" },
        { "url", "file:///C:/night.dockhaven-theme" }, { "url", "https://a:b@themes.example/night.dockhaven-theme" }, { "url", null },
        { "size", 0 }, { "size", -1 }, { "size", ThemeFile.MaxBytes + 1 }, { "size", "400" }, { "size", null },
        { "sha256", null }, { "sha256", "" }, { "sha256", new string('a', 63) }, { "sha256", new string('a', 65) }, { "sha256", new string('g', 64) }
    };

    [Theory]
    [MemberData(nameof(BadFields))]
    public void AnEntryThatCannotBeCheckedIsLeftOut(string field, object? value)
    {
        var bad = Entry(Theme());
        if (value is null) bad.Remove(field);
        else bad[field] = value;

        var (index, problem) = ThemeGallery.ParseIndex(Index(bad, Entry(Theme(), "other")), Address);

        Assert.Null(problem);
        Assert.Equal("other", Assert.Single(index!.Themes).Id);
        Assert.Equal(1, index.Skipped);
    }

    [Fact]
    public void ASecondEntryOfTheSameIdIsLeftOutAndNamesAreCleaned()
    {
        var entry = Entry(Theme(), name: "Night‮ Gar\nden" + new string('x', 100));
        var (index, _) = ThemeGallery.ParseIndex(Index(entry, Entry(Theme(), name: "Again")), Address);

        var only = Assert.Single(index!.Themes);
        Assert.Equal(ThemeFile.MaxNameLength, only.Name.Length);
        Assert.DoesNotContain('‮', only.Name);
        Assert.DoesNotContain('\n', only.Name);
        Assert.Equal(1, index.Skipped);
    }

    [Theory]
    [InlineData("", "ThemeGalleryProblemIndex")]
    [InlineData("<html></html>", "ThemeGalleryProblemIndex")]
    [InlineData("[]", "ThemeGalleryProblemIndex")]
    [InlineData("""{"format":"something","version":1,"themes":[]}""", "ThemeGalleryProblemIndex")]
    [InlineData("""{"format":"dockhaven-theme-index","version":1}""", "ThemeGalleryProblemIndex")]
    [InlineData("""{"format":"dockhaven-theme-index","version":1,"themes":[],"themes":[]}""", "ThemeGalleryProblemIndex")]
    [InlineData("""{"format":"dockhaven-theme-index","version":2,"themes":[]}""", "ThemeGalleryProblemNewer")]
    public void WhatIsNoIndexIsRefused(string json, string key)
    {
        var (index, problem) = ThemeGallery.ParseIndex(Encoding.UTF8.GetBytes(json), Address);
        Assert.Null(index);
        Assert.Equal(key, problem!.Key);
    }

    [Fact]
    public async Task AnIndexOverTheLimitIsRefused()
    {
        var web = new Web { Files = { [Address.AbsoluteUri] = new byte[ThemeGallery.MaxIndexBytes + 1] } };

        var (index, problem) = await Gallery(web).LoadAsync(Address);

        Assert.Null(index);
        Assert.Equal("ThemeGalleryProblemTooBig", problem!.Key);
    }

    [Fact]
    public async Task TheIndexComesFromTheAddressAndAFailureNamesTheHost()
    {
        var web = new Web { Files = { [Address.AbsoluteUri] = Index(Entry(Theme())) } };
        Assert.Single((await Gallery(web).LoadAsync(Address)).Index!.Themes);
        Assert.Equal(Address, Assert.Single(web.Asked));

        var (index, problem) = await Gallery(new Web()).LoadAsync(Address);
        Assert.Null(index);
        Assert.Equal("ThemeGalleryProblemDownload", problem!.Key);
        Assert.Equal("themes.example", Assert.Single(problem.Values));
    }

    [Fact]
    public async Task ARedirectAwayFromHttpsIsRefused()
    {
        var theme = Theme();
        var web = new Web { Files = { [Address.AbsoluteUri] = Index(Entry(theme)) }, EndsAt = new("http://themes.example/index.json") };
        Assert.Equal("ThemeGalleryProblemDownload", (await Gallery(web).LoadAsync(Address)).Problem!.Key);

        var entry = Listed(theme);
        web.Files[entry.Download.AbsoluteUri] = theme;
        var (file, problem) = await Gallery(web).DownloadAsync(entry);
        Assert.Null(file);
        Assert.Equal("ThemeGalleryProblemDownload", problem!.Key);
    }

    [Fact]
    public async Task AThemeThatMatchesIsReadAndNoFileStaysBehind()
    {
        var theme = Theme();
        var entry = Listed(theme);
        var web = new Web { Files = { [entry.Download.AbsoluteUri] = theme } };

        var (file, problem) = await Gallery(web).DownloadAsync(entry);

        Assert.Null(problem);
        Assert.Equal("Night Garden", file!.Name);
        Assert.Empty(_root.GetFiles("*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("longer")]
    [InlineData("shorter")]
    public async Task AFileThatDoesNotMatchTheIndexIsRefused(string how)
    {
        var theme = Theme();
        var entry = Listed(theme);
        byte[] served = how switch { "changed" => Theme("Night Gardem"), "longer" => [.. theme, (byte)' '], _ => theme[..^1] };
        var web = new Web { Files = { [entry.Download.AbsoluteUri] = served } };

        var (file, problem) = await Gallery(web).DownloadAsync(entry);

        Assert.Null(file);
        Assert.Equal("ThemeGalleryProblemCheck", problem!.Key);
        Assert.Empty(_root.GetFiles("*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task AMatchingFileStillPassesTheChecksOfAnImport()
    {
        var bytes = Encoding.UTF8.GetBytes("""{"format":"dockhaven-theme","version":1,"name":"x","base":"dark"}""");
        var entry = Listed(bytes);
        var web = new Web { Files = { [entry.Download.AbsoluteUri] = bytes } };

        var (file, problem) = await Gallery(web).DownloadAsync(entry);

        Assert.Null(file);
        Assert.Equal("ThemeProblemField", problem!.Key);
    }

    private static ThemeFile Read(string name) => ThemeFile.Parse(Encoding.UTF8.GetString(Theme(name))).Theme!;

    private static DockSettings Installed(DockSettings before, string id, string name) =>
        ThemeGallery.Keep(before, Listed(Theme(name), id, name), Read(name));

    [Fact]
    public void KeepingAThemeWritesItDownAsTheGallerysOwn()
    {
        var after = Installed(new DockSettings(), "night-garden", "Night Garden");

        Assert.Equal(Read("Night Garden").Id, Assert.Single(after.CustomThemes!).Id);
        var record = Assert.Single(after.ThemeGallery!.Installed!);
        Assert.Equal(("night-garden", Read("Night Garden").Id, true), (record.Id, record.ThemeId, record.Own));
        Assert.Equal(GalleryState.Installed, ThemeGallery.StateOf(after, Listed(Theme("Night Garden"), "night-garden", "Night Garden")));
        Assert.Equal(GalleryState.Update, ThemeGallery.StateOf(after, Listed(Theme("Night Garden 2"), "night-garden", "Night Garden")));
        Assert.Equal(GalleryState.New, ThemeGallery.StateOf(after, Listed(Theme("Sea"), "sea", "Sea")));
    }

    [Fact]
    public void AnUpdateTakesThePlaceOfTheOldTheme()
    {
        var full = new DockSettings();
        for (var i = 0; i < ThemeFile.MaxCustomThemes; i++) full = Installed(full, "theme-" + i, "Theme " + i);

        var after = Installed(full, "theme-3", "Theme 3 new");

        Assert.Equal(ThemeFile.MaxCustomThemes, after.CustomThemes!.Count);
        Assert.DoesNotContain(after.CustomThemes, theme => theme.Name == "Theme 3");
        Assert.Contains(after.CustomThemes, theme => theme.Name == "Theme 3 new");
        Assert.Equal(ThemeFile.MaxCustomThemes, after.ThemeGallery!.Installed!.Count);
    }

    [Fact]
    public void UninstallRemovesItsOwnThemeAndTheDockInUseFallsBackToGlass()
    {
        var settings = Installed(new DockSettings(CustomThemes: [Read("Mine")]), "sea", "Sea") with { Style = Read("Sea").Id };

        var after = ThemeGallery.Uninstall(settings, "sea");

        Assert.Equal("Mine", Assert.Single(after.CustomThemes!).Name);
        Assert.Equal(ThemeStyles.Glass, after.Style);
        Assert.Empty(after.ThemeGallery!.Installed!);
        Assert.Equal("black", ThemeGallery.Uninstall(settings with { Style = "black" }, "sea").Style);
        Assert.Same(settings, ThemeGallery.Uninstall(settings, "never-installed"));
    }

    [Fact]
    public void AThemeThePersonAlreadyHadIsNeverRemoved()
    {
        var settings = Installed(new DockSettings(CustomThemes: [Read("Mine")]), "mine", "Mine");

        Assert.False(Assert.Single(settings.ThemeGallery!.Installed!).Own);
        Assert.Equal("Mine", Assert.Single(ThemeGallery.Uninstall(settings, "mine").CustomThemes!).Name);
        // Nor by an update of that entry.
        Assert.Equal(2, Installed(settings, "mine", "Mine again").CustomThemes!.Count);
    }

    [Fact]
    public void TwoEntriesWithOneThemeShareItUntilBothAreGone()
    {
        var settings = Installed(Installed(new DockSettings(), "a", "Same"), "b", "Same");

        var one = ThemeGallery.Uninstall(settings, "a");
        Assert.Single(one.CustomThemes!);
        Assert.Empty(ThemeGallery.Uninstall(one, "b").CustomThemes!);
    }

    [Fact]
    public void AThemeRemovedByHandIsForgotten()
    {
        var settings = Installed(new DockSettings(), "sea", "Sea");

        Assert.Empty(settings.ThemeGallery!.Without(Read("Sea").Id).Installed!);
        var other = settings.ThemeGallery;
        Assert.Same(other, other.Without("custom-00000000"));
    }

    [Fact]
    public void SettingsFromAFileAreCleaned()
    {
        var good = new GalleryTheme("sea", "custom-0123abcd", new string('a', 64), true);
        var cleaned = new ThemeGallerySettings
        {
            Address = "http://themes.example/index.json",
            Installed = [good, good, null!, good with { Id = "../x" }, good with { Id = "y", ThemeId = "black" }, good with { Id = "z", Sha256 = null! }]
        }.Clean();

        Assert.Equal("", cleaned.Address);
        Assert.Equal(good, Assert.Single(cleaned.Installed!));
        Assert.Equal("", new ThemeGallerySettings { Address = null! }.Clean().Address);
        var fine = new ThemeGallerySettings { Address = Address.AbsoluteUri, Installed = [good] };
        Assert.Same(fine.Installed, fine.Clean().Installed);
    }

    [Fact]
    public void AnOldSettingsFileLoadsWithAnEmptyAddress()
    {
        var path = Path.Combine(_root.FullName, "feature-settings.json");
        File.WriteAllText(path, """{"ThemeGallery":{}}""");

        var gallery = new DockSettingsStore(path).Load().Settings.ThemeGallery!;

        Assert.Equal("", gallery.Address);
        Assert.Null(gallery.Installed);
    }

    [Fact]
    public void TheAddressStaysOnThisPc()
    {
        string Folder(string name, string address)
        {
            var folder = _root.CreateSubdirectory(name).FullName;
            var settings = Installed(new DockSettings(), "sea", "Sea");
            settings = settings with { ThemeGallery = settings.ThemeGallery! with { Address = address } };
            Assert.Null(new DockSettingsStore(Path.Combine(folder, "feature-settings.json")).Save(settings));
            return folder;
        }
        static ThemeGallerySettings Saved(string folder) => new DockSettingsStore(Path.Combine(folder, "feature-settings.json")).Load().Settings.ThemeGallery!;

        var theirs = Folder("theirs", "https://theirs.example/index.json");
        var zip = Path.Combine(_root.FullName, "backup.zip");
        SettingsBackup.Export(theirs, zip);
        using (var archive = ZipFile.OpenRead(zip))
        using (var reader = new StreamReader(archive.GetEntry("feature-settings.json")!.Open()))
            Assert.DoesNotContain("theirs.example", reader.ReadToEnd());

        // A backup edited to carry an address, restored onto a PC with its own and onto one without.
        var crafted = Path.Combine(_root.FullName, "crafted.zip");
        using (var archive = ZipFile.Open(crafted, ZipArchiveMode.Create))
        using (var target = archive.CreateEntry("feature-settings.json").Open())
            target.Write(File.ReadAllBytes(Path.Combine(theirs, "feature-settings.json")));

        var mine = Folder("mine", "https://mine.example/index.json");
        SettingsBackup.Import(mine, crafted);
        Assert.Equal("https://mine.example/index.json", Saved(mine).Address);
        Assert.Single(Saved(mine).Installed!);

        var fresh = _root.CreateSubdirectory("fresh").FullName;
        SettingsBackup.Import(fresh, crafted);
        Assert.Equal("", Saved(fresh).Address);
    }
}
