using System.Globalization;

namespace Dockhaven.Services;

/// <summary>The search box of the Settings language list: matches the language's own name, its English name and its code.</summary>
internal static class LanguageSearch
{
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType;

    internal static bool Matches(LanguageInfo language, string query)
    {
        query = query.Trim();
        if (query.Length == 0) return true;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        return compare.IndexOf(language.Name, query, Loose) >= 0
            || compare.IndexOf(language.Code, query, Loose) >= 0
            || compare.IndexOf(EnglishName(language), query, Loose) >= 0;
    }

    private static string EnglishName(LanguageInfo language)
    {
        try { return CultureInfo.GetCultureInfo(language.Culture).EnglishName; }
        catch (CultureNotFoundException) { return language.Code; }
    }
}
