using System.Text;

namespace Dockhaven.Services;

/// <summary>
/// Files by name and by content from the Windows Search index (OLE DB provider Search.CollatorDSO, table SystemIndex).
/// Nothing is copied or stored: the index is asked while the person types.
/// </summary>
internal sealed class WindowsSearchIndex
{
    private const int MaxTyped = 256, MaxWords = 8, MaxWord = 64;
    // The provider fails on a very long query (measured: 30 excluded folders answer, 100 do not). The rest are filtered after.
    private const int MaxExcludedInQuery = 30, MaxExcludedText = 3000;

    /// <summary>The provider takes no parameters: every value of a query goes through here.</summary>
    internal static string Literal(string value) => "'" + new string([.. value.Where(c => !char.IsControl(c))]).Replace("'", "''") + "'";

    /// <summary>
    /// The typed text as the condition of CONTAINS: each word as a prefix, all of them needed. Only letters, digits, their marks
    /// and an apostrophe inside a word get through, so no quote, bracket, wildcard or operator of the query language can.
    /// Null when there is too little to search for (fewer than two letters or digits).
    /// </summary>
    internal static string? Condition(string typed)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var letters = 0;
        foreach (var rune in typed.EnumerateRunes().Take(MaxTyped).Append(new Rune(' ')))
        {
            var letter = Rune.IsLetterOrDigit(rune);
            if (letter || word.Length > 0 && (rune.Value == '\'' || Rune.GetUnicodeCategory(rune)
                    is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark))
            {
                if (word.Length + rune.Utf16SequenceLength > MaxWord) continue;
                word.Append(rune.ToString());
                if (letter) letters++;
            }
            else if (word.Length > 0)
            {
                words.Add(word.ToString().TrimEnd('\''));
                word.Clear();
                if (words.Count == MaxWords) break;
            }
        }
        return letters < 2 ? null : Literal(string.Join(" AND ", words.Select(w => "\"" + w + "*\"")));
    }

    /// <summary>The newest files whose name has these words. Null: nothing to search for.</summary>
    internal static string? NameQuery(string typed, IReadOnlyList<string> excluded) => Query(typed, excluded, 50, "System.FileName");

    /// <summary>The newest files with these words in their text. Null: nothing to search for.</summary>
    internal static string? ContentQuery(string typed, IReadOnlyList<string> excluded) => Query(typed, excluded, 16, "System.Search.Contents");

    private static string? Query(string typed, IReadOnlyList<string> excluded, int top, string column)
    {
        if (Condition(typed) is not { } words) return null;
        var without = new StringBuilder();
        foreach (var folder in excluded.Take(MaxExcludedInQuery))
        {
            var clause = " AND NOT SCOPE=" + Literal("file:" + folder.Replace('\\', '/'));
            if (without.Length + clause.Length <= MaxExcludedText) without.Append(clause);
        }
        return $"SELECT TOP {top} System.ItemUrl FROM SystemIndex WHERE SCOPE='file:'{without} AND CONTAINS({column},{words}) ORDER BY System.DateModified DESC";
    }
}
