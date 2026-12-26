using System.Globalization;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class SnippetsTests
{
    private static Snippet S(string keyword, string text = "x") => new(keyword, text);

    [Theory]
    [InlineData(";addr", ";addr")]
    [InlineData("my ;addr", ";addr")]
    [InlineData(";add", null)]
    [InlineData(";ADDR", null)] // the keyword is retyped on undo exactly as typed, so case counts
    [InlineData("", null)]
    public void AKeywordMatchesWhenTheTypedTextEndsWithIt(string typed, string? keyword) =>
        Assert.Equal(keyword, SnippetRules.Match([S(";addr")], typed)?.Keyword);

    [Fact]
    public void TheLongestKeywordThatEndsTheTextWins() => Assert.Equal(";addr", SnippetRules.Match([S("addr"), S(";addr")], ";addr")!.Keyword);

    [Theory]
    [InlineData(";sig", "text", null)]
    [InlineData("x", "text", "SnippetsBadKeyword")]
    [InlineData("a b", "text", "SnippetsBadKeyword")]
    [InlineData("a\tb", "text", "SnippetsBadKeyword")]
    [InlineData("123456789012345678901234567890123", "text", "SnippetsBadKeyword")]
    [InlineData(";sig", "", "SnippetsBadText")]
    [InlineData(";addr", "text", "SnippetsDuplicate")]
    [InlineData(";ad", "text", "SnippetsOverlap")]      // would fire while ";addr" is being typed
    [InlineData(";addr2", "text", "SnippetsOverlap")]   // could never be typed: ";addr" fires first
    [InlineData("addr", "text", null)]                  // ends together with ";addr": the longer one wins
    public void ANewSnippetIsChecked(string keyword, string text, string? problem) =>
        Assert.Equal(problem, SnippetRules.Problem(S(keyword, text), [S(";addr")]));

    [Fact]
    public void ALongTextAndAFullListAreRefused()
    {
        Assert.Equal("SnippetsBadText", SnippetRules.Problem(S(";a", new string('x', SnippetRules.MaxText + 1)), []));
        Assert.Equal("SnippetsTooMany", SnippetRules.Problem(S("zz"), Enumerable.Range(0, SnippetRules.MaxCount).Select(i => S($";{i:0000};")).ToArray()));
    }

    private static readonly DateTime Now = new(2026, 3, 9, 14, 5, 0);

    private static Expansion? Expand(string template, string clipboard = "CLIP") =>
        SnippetRules.Expand(template, Now, CultureInfo.InvariantCulture, () => clipboard);

    [Theory]
    [InlineData("on {date} at {time}", "on 03/09/2026 at 14:05", 0)]
    [InlineData("see {clipboard}!", "see CLIP!", 0)]
    [InlineData("<b>{cursor}</b>", "<b></b>", 4)]
    [InlineData("a{cursor}b{cursor}c", "abc", 2)]       // the first one counts
    [InlineData("{name} {Date}", "{name} {Date}", 0)]   // unknown braces stay
    [InlineData("a\r\nb\rc\td\u0007e", "a\nb\nc\tde", 0)] // one kind of new line, no control characters
    public void PlaceholdersAreFilledIn(string template, string text, int back)
    {
        var made = Expand(template)!.Value;
        Assert.Equal(text, made.Text);
        Assert.Equal(back, made.CursorBack);
    }

    // A copied cell or line ends in a new line: typed into a search box, that would send it off.
    [Theory]
    [InlineData("{clipboard}", "cell\r\n", "cell")]
    [InlineData("<{clipboard}>", "a\nb\n\n", "<a\nb>")]
    [InlineData("{clipboard}", "line\u2028", "line")]
    [InlineData("{clipboard}", "\r\n", "")]
    public void TheClipboardLosesItsLastLineEnds(string template, string clipboard, string text) =>
        Assert.Equal(text, Expand(template, clipboard)!.Value.Text);

    [Fact]
    public void ThePastedTextIsNotReadForPlaceholders() => Assert.Equal("{date}{cursor}", Expand("{clipboard}", "{date}{cursor}")!.Value.Text);

    [Fact]
    public void TheClipboardIsOnlyReadWhenTheTextAsksForIt() =>
        SnippetRules.Expand("plain", Now, CultureInfo.InvariantCulture, () => throw new InvalidOperationException("read"));

    [Fact]
    public void ATooLongResultIsNotTyped() => Assert.Null(Expand("{clipboard}", new string('x', SnippetRules.MaxExpanded + 1)));

    [Theory]
    [InlineData("{cursor}e\u0301\n😀", 3)]   // an arrow moves over an accented letter, a new line and an emoji as one each
    [InlineData("x{cursor}مرحبا", 0)]        // arrows run the other way in right-to-left text: the cursor stays at the end
    [InlineData("مرحبا {cursor}!", 0)]       // also when the right-to-left letters are before the cursor
    [InlineData("שלום {cursor}(ok)", 0)]
    public void TheCursorMovesByWhatAnArrowMovesOver(string template, int back) => Assert.Equal(back, Expand(template)!.Value.CursorBack);
}
