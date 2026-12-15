using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class WebSearchKeywordsTests
{
    private static readonly WebKeyword[] Keys = [.. WebSearchKeywords.Defaults];

    [Theory]
    [InlineData("g cats", "https://www.google.com/search?q=cats")]
    [InlineData("G cats", "https://www.google.com/search?q=cats")]
    [InlineData("yt lofi beats", "https://www.youtube.com/results?search_query=lofi%20beats")]
    [InlineData("w Tigris river", "https://en.wikipedia.org/w/index.php?search=Tigris%20river")]
    [InlineData("  g   spaced out  ", "https://www.google.com/search?q=spaced%20out")]
    public void DefaultKeywordsBuildTheSearchAddress(string input, string expected) => Assert.Equal(expected, WebSearchKeywords.TryBuildUrl(input, Keys));

    [Theory]
    [InlineData("g")]
    [InlineData("g ")]
    [InlineData("gcats")]
    [InlineData("zz cats")]
    [InlineData("")]
    [InlineData("   ")]
    public void ThingsThatAreNotKeywordAndWordsOpenNothing(string input) => Assert.Null(WebSearchKeywords.TryBuildUrl(input, Keys));

    [Fact]
    public void TheWordsAreEncodedSoTheyCannotChangeTheAddress()
    {
        var url = WebSearchKeywords.TryBuildUrl("g a&b=c#d?e/../ \"x\" {q}", Keys)!;
        Assert.StartsWith("https://www.google.com/search?q=", url);
        Assert.DoesNotContain("&b=", url);
        Assert.DoesNotContain("#", url);
        Assert.Equal(1, url.Count(c => c == '?'));
        Assert.DoesNotContain("{q}", url);
    }

    [Fact]
    public void AnOverlongQueryOpensNothing() => Assert.Null(WebSearchKeywords.TryBuildUrl("g " + new string('a', 501), Keys));

    [Theory]
    [InlineData("https://example.com/s?q={q}")]
    [InlineData("http://example.com/{q}")]
    [InlineData("https://example.com:8443/find/{q}/x")]
    public void WebAddressesWithOnePlaceholderAreValid(string template) => Assert.True(WebSearchKeywords.IsValidTemplate(template));

    [Theory]
    [InlineData("")]
    [InlineData("https://example.com/s")]                  // no placeholder
    [InlineData("https://example.com/{q}/{q}")]            // two placeholders
    [InlineData("ftp://example.com/{q}")]
    [InlineData("file:///C:/{q}")]
    [InlineData("javascript:alert({q})")]
    [InlineData("calc.exe {q}")]
    [InlineData("example.com/{q}")]
    [InlineData("https://{q}.evil.example/")]              // the words would choose the host
    [InlineData("https://{q}")]
    [InlineData("https://example.com@{q}/")]
    [InlineData("https://exa mple.com/{q}")]
    [InlineData("https:///{q}")]
    public void EverythingElseIsRefused(string template) => Assert.False(WebSearchKeywords.IsValidTemplate(template));

    [Theory]
    [InlineData("g", true)]
    [InlineData("yt", true)]
    [InlineData("a1", true)]
    [InlineData("", false)]
    [InlineData("two words", false)]
    [InlineData("toolongkeyword1", false)]
    [InlineData("a/b", false)]
    public void KeywordsAreShortAndPlain(string keyword, bool valid) => Assert.Equal(valid, WebSearchKeywords.IsValidKeyword(keyword));

    [Fact]
    public void NeverSetGivesDefaultsAndAnEmptyListMeansTheUserRemovedThemAll()
    {
        Assert.Equal(3, WebSearchKeywords.Clean(null).Count);
        Assert.Empty(WebSearchKeywords.Clean([]));
    }

    [Fact]
    public void CleanDropsBadAndRepeatedEntries()
    {
        var cleaned = WebSearchKeywords.Clean([new("g", "https://a.example/{q}"), new("G", "https://b.example/{q}"), new("x", "ftp://c.example/{q}"), new("ok", "https://d.example/?s={q}")]);
        Assert.Equal(["g", "ok"], cleaned.Select(k => k.Keyword).ToArray());
    }

    [Fact]
    public void LinesRoundTripAndBadLinesAreCounted()
    {
        var text = WebSearchKeywords.ToLines(WebSearchKeywords.Defaults);
        var parsed = WebSearchKeywords.ParseLines(text, out var problems);
        Assert.Equal(0, problems);
        Assert.Equal(WebSearchKeywords.Defaults.Select(k => k.Keyword), parsed.Select(k => k.Keyword));
        var mixed = WebSearchKeywords.ParseLines("g = https://www.google.com/search?q={q}\n\nbad line\nx = ftp://nope/{q}\r\ng = https://again.example/{q}\n", out var bad);
        Assert.Single(mixed);
        Assert.Equal(3, bad);
    }

    [Fact]
    public void ListSizeIsCapped()
    {
        var many = Enumerable.Range(0, 50).Select(i => new WebKeyword("k" + i, "https://e.example/{q}"));
        Assert.Equal(WebSearchKeywords.MaxKeywords, WebSearchKeywords.Clean(many).Count);
    }

    [Fact]
    public void AnOldSettingsFileWithoutKeywordsLoadsAndKeepsTheDefaults()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dockhaven-kw-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            System.IO.File.WriteAllText(path, """{ "GlassQuality": 1 }""");
            var (settings, error) = new DockSettingsStore(path).Load();
            Assert.Null(error);
            Assert.Null(settings.WebKeywords);
            Assert.Equal(3, WebSearchKeywords.Clean(settings.WebKeywords).Count);
        }
        finally { System.IO.File.Delete(path); }
    }

    [Fact]
    public void ASharedFileCannotBringInAnUnsafeKeyword()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dockhaven-kw-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            System.IO.File.WriteAllText(path, """{ "WebKeywords": [ { "Keyword": "x", "Template": "file:///C:/Windows/System32/calc.exe?{q}" }, { "Keyword": "ok", "Template": "https://example.com/?s={q}" }, { "Keyword": "evil", "Template": "https://{q}.example/" } ] }""");
            var (settings, error) = new DockSettingsStore(path).Load();
            Assert.Null(error);
            Assert.Equal(["ok"], settings.WebKeywords!.Select(k => k.Keyword).ToArray());
        }
        finally { System.IO.File.Delete(path); }
    }
}
