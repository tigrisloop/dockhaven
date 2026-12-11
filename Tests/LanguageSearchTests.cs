using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class LanguageSearchTests
{
    private static string[] Find(string query) =>
        UiText.Languages.Where(l => LanguageSearch.Matches(l.Value, query)).Select(l => l.Value.Code).ToArray();

    [Fact]
    public void EmptySearchShowsEveryLanguage() => Assert.Equal(UiText.Languages.Count, Find("  ").Length);

    [Theory]
    [InlineData("deut", "de")]          // own name
    [InlineData("TÜRK", "tr")]          // case-insensitive
    [InlineData("turk", "tr")]          // accents ignored
    [InlineData("Español", "es")]
    [InlineData("german", "de")]        // English name
    [InlineData("Arabic", "ar")]
    [InlineData("русский", "ru")]       // other scripts
    [InlineData("中文", "zh")]
    [InlineData("ur", "ur")]            // code
    public void FindsTheLanguage(string query, string code) => Assert.Contains(code, Find(query));

    [Fact]
    public void NoMatchGivesNothing() => Assert.Empty(Find("klingon"));
}
