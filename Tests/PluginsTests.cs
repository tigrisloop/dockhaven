using System.Globalization;
using System.IO;
using System.Text;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class PluginsTests
{
    private static byte[] Bytes(string json) => Encoding.UTF8.GetBytes(json);

    private static string Minimal(string extra = "", string id = "my-plugin", string format = "dockhaven-plugin", string version = "1") =>
        $"{{\"format\":\"{format}\",\"formatVersion\":{version},\"id\":\"{id}\",\"name\":\"My plugin\"{extra}}}";

    private static string SampleFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "docs", "sample-plugins", "hello-links");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("docs/sample-plugins/hello-links");
    }

    [Fact]
    public void TheSamplePluginInTheDocsIsValid()
    {
        var (manifest, problem) = Plugins.Parse(File.ReadAllBytes(Path.Combine(SampleFolder(), "plugin.json")), "hello-links");
        Assert.Equal(PluginProblem.None, problem);
        Assert.NotNull(manifest);
        Assert.Equal(2, manifest!.Search.Count);
        Assert.Equal(["github.com"], manifest.Hosts);
        Assert.Equal(32, manifest.Hash.Length);
    }

    [Fact]
    public void DiscoverReadsAFolderOfPlugins()
    {
        var root = Path.Combine(Path.GetTempPath(), "dh-plugins-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "good-one"));
            File.WriteAllText(Path.Combine(root, "good-one", "plugin.json"), Minimal(id: "good-one"));
            Directory.CreateDirectory(Path.Combine(root, "no-file"));
            Directory.CreateDirectory(Path.Combine(root, "bad-json"));
            File.WriteAllText(Path.Combine(root, "bad-json", "plugin.json"), "{ not json");
            Directory.CreateDirectory(Path.Combine(root, "wrong-name"));
            File.WriteAllText(Path.Combine(root, "wrong-name", "plugin.json"), Minimal(id: "other-name"));
            var found = Plugins.Discover(root).ToDictionary(p => p.Folder);
            Assert.Equal(PluginProblem.None, found["good-one"].Problem);
            Assert.Equal(PluginProblem.NoFile, found["no-file"].Problem);
            Assert.Equal(PluginProblem.NotJson, found["bad-json"].Problem);
            Assert.Equal(PluginProblem.IdMismatch, found["wrong-name"].Problem);
            Assert.Empty(Plugins.Discover(Path.Combine(root, "missing")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void OversizedFilesAreRefusedBeforeParsing()
    {
        var big = Minimal(",\"description\":\"" + new string('a', Plugins.MaxBytes) + "\"");
        Assert.Equal(PluginProblem.TooLarge, Plugins.Parse(Bytes(big), "my-plugin").Problem);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("[]")]
    [InlineData("{\"a\":1,}")]                                     // trailing comma
    [InlineData("{/* comment */\"a\":1}")]
    public void BrokenJsonIsRefused(string text) => Assert.Equal(PluginProblem.NotJson, Plugins.Parse(Bytes(text), "my-plugin").Problem);

    [Fact]
    public void WrongFormatAndNewerVersionsAreNamed()
    {
        Assert.Equal(PluginProblem.WrongFormat, Plugins.Parse(Bytes(Minimal(format: "other")), "my-plugin").Problem);
        Assert.Equal(PluginProblem.WrongFormat, Plugins.Parse(Bytes(Minimal(version: "0")), "my-plugin").Problem);
        Assert.Equal(PluginProblem.NewerVersion, Plugins.Parse(Bytes(Minimal(version: "2")), "my-plugin").Problem);
    }

    [Theory]
    [InlineData("A-Plugin")]
    [InlineData("ab")]
    [InlineData("../evil")]
    [InlineData("has space")]
    [InlineData("under_score")]
    public void BadIdsAreRefused(string id) => Assert.Equal(PluginProblem.BadId, Plugins.Parse(Bytes(Minimal(id: id)), id).Problem);

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("ms-msdt:/id PCWDiagnostic")]
    [InlineData("search-ms:query=a")]
    [InlineData("ftp://example.com/")]
    [InlineData("https://user:pass@example.com/")]
    [InlineData("https://example.com/a b")]
    [InlineData("//example.com/")]
    [InlineData("example.com")]
    [InlineData("")]
    [InlineData("https:///nohost")]
    public void OnlyPlainHttpAddressesAreOpened(string url)
    {
        Assert.Null(Plugins.SafeUrl(url));
        var json = Minimal(",\"search\":[{\"title\":\"x\",\"action\":{\"type\":\"open-url\",\"url\":" + System.Text.Json.JsonSerializer.Serialize(url) + "}}]");
        Assert.Equal(PluginProblem.BadField, Plugins.Parse(Bytes(json), "my-plugin").Problem);
        Assert.False(Plugins.Run(new PluginAction(PluginAction.OpenUrl, url), (_, _) => { }));      // and is checked again when it runs
    }

    [Theory]
    [InlineData("https://example.com/path?q=1")]
    [InlineData("http://example.com")]
    public void HttpAndHttpsAreAccepted(string url) => Assert.NotNull(Plugins.SafeUrl(url));

    [Fact]
    public void UnknownActionTypesAndShapesAreRefused()
    {
        foreach (var action in new[] { "{\"type\":\"run\",\"command\":\"calc\"}", "{\"type\":\"open-file\",\"path\":\"C:\\\\x.exe\"}", "\"open-url\"", "{}", "null" })
        {
            var json = Minimal(",\"search\":[{\"title\":\"x\",\"action\":" + action + "}]");
            Assert.Equal(PluginProblem.BadField, Plugins.Parse(Bytes(json), "my-plugin").Problem);
        }
    }

    [Fact]
    public void CountsAreCapped()
    {
        string Entries(int n) => string.Join(",", Enumerable.Range(0, n).Select(i => "{\"title\":\"t" + i + "\",\"action\":{\"type\":\"copy-text\",\"text\":\"x\"}}"));
        Assert.Equal(PluginProblem.None, Plugins.Parse(Bytes(Minimal(",\"search\":[" + Entries(Plugins.MaxSearch) + "]")), "my-plugin").Problem);
        Assert.Equal(PluginProblem.BadField, Plugins.Parse(Bytes(Minimal(",\"search\":[" + Entries(Plugins.MaxSearch + 1) + "]")), "my-plugin").Problem);
    }

    [Fact]
    public void TextsAreCleanedAndCut()
    {
        var json = Minimal(",\"search\":[{\"title\":\"  A\\u0007B  " + new string('x', 300) + "\",\"keywords\":[\"one\"],\"action\":{\"type\":\"copy-text\",\"text\":\"hi\"}}]");
        var manifest = Plugins.Parse(Bytes(json), "my-plugin").Manifest!;
        Assert.StartsWith("AB", manifest.Search[0].Title);
        Assert.True(manifest.Search[0].Title.Length <= 80);
        Assert.DoesNotContain(manifest.Search[0].Title, char.IsControl);
        Assert.Null(Plugins.Clean("\u0001\u0002"));
        Assert.Equal("", Plugins.Clean("   ", 10, allowEmpty: true));
    }

    // The dock panel was removed in 1.2.0: a plugin written for it still loads, whatever its "panel" holds.
    [Theory]
    [InlineData("{\"title\":\"t\",\"actions\":[{\"label\":\"x\",\"action\":{\"type\":\"open-url\",\"url\":\"https://example.com\"}}]}")]
    [InlineData("\"anything\"")]
    public void AnOldPanelIsIgnored(string panel)
    {
        var (manifest, problem) = Plugins.Parse(Bytes(Minimal(",\"panel\":" + panel)), "my-plugin");
        Assert.Equal(PluginProblem.None, problem);
        Assert.Empty(manifest!.Search);
        Assert.Empty(manifest.Hosts);
    }

    [Fact]
    public void UnknownFieldsAreIgnored()
    {
        Assert.Equal(PluginProblem.None, Plugins.Parse(Bytes(Minimal(",\"future\":{\"a\":1},\"exec\":\"calc.exe\"")), "my-plugin").Problem);
    }

    [Fact]
    public void AnEnableBelongsToTheExactFile()
    {
        var first = Plugins.Parse(Bytes(Minimal()), "my-plugin").Manifest!;
        var changed = Plugins.Parse(Bytes(Minimal(",\"description\":\"now different\"")), "my-plugin").Manifest!;
        Assert.NotEqual(first.Hash, changed.Hash);
        var approvals = Plugins.Enable(null, first);
        Assert.True(Plugins.IsEnabled(first, approvals));
        Assert.False(Plugins.IsEnabled(changed, approvals));          // the file changed: off again
        Assert.False(Plugins.IsEnabled(first, null));                 // nothing is enabled by default
        Assert.Null(Plugins.Disable(approvals, "my-plugin"));
        Assert.Single(Plugins.Enable(approvals, changed)!);           // enabling the new file replaces the old approval
    }

    [Fact]
    public void ApprovalsFromASettingsFileAreCleaned()
    {
        var clean = Plugins.CleanApprovals([new("good-one", new string('a', 32)), new("good-one", new string('b', 32)), new("Bad Id", new string('a', 32)), new("short-hash", "abc"), new("x", new string('a', 32))])!;
        Assert.Single(clean);
        Assert.Null(Plugins.CleanApprovals([]));
        Assert.Null(Plugins.CleanApprovals(null));
    }

    [Fact]
    public void QuickSearchFindsOnlyEnabledPluginsAndShowsTheSite()
    {
        var manifest = Plugins.Parse(File.ReadAllBytes(Path.Combine(SampleFolder(), "plugin.json")), "hello-links").Manifest!;
        var originalApprovals = Plugins.ApprovalSource;
        try
        {
            Plugins.UseForTests([new PluginInfo("hello-links", manifest, PluginProblem.None)]);
            var compare = CultureInfo.InvariantCulture.CompareInfo;
            Plugins.ApprovalSource = () => null;
            Assert.Empty(Plugins.FindSearch("wiki", compare));        // not enabled: invisible
            Plugins.ApprovalSource = () => Plugins.Enable(null, manifest);
            var found = Plugins.FindSearch("wiki", compare).ToArray();
            Assert.Single(found);
            Assert.Contains("github.com", found[0].Title);             // the row says where it goes
            Assert.Equal(SettingsKind.Plugin, found[0].Action.Kind);
            Assert.Single(Plugins.FindSearch("hello", compare));        // by keyword
            Assert.Equal(PluginAction.OpenUrl, Plugins.ActionFor(found[0].Action.Target)!.Type);
            Assert.Null(Plugins.ActionFor("dockhaven-plugin:hello-links:99"));
            Assert.Null(Plugins.ActionFor("dockhaven-plugin:other-plugin:0"));
            Assert.Null(Plugins.ActionFor("dockhaven-plugin:hello-links:0:extra"));
        }
        finally { Plugins.ApprovalSource = originalApprovals; Plugins.UseForTests(null); }
    }
}
