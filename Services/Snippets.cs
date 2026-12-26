using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>A keyword and the text it stands for.</summary>
internal sealed record Snippet(string Keyword, string Text);

/// <summary>A snippet's text ready to be typed, and how far the cursor goes back afterwards.</summary>
internal readonly record struct Expansion(string Text, int CursorBack);

/// <summary>What a keyword may be, when it matches and what its text becomes.</summary>
internal static partial class SnippetRules
{
    internal const int MinKeyword = 2, MaxKeyword = 32, MaxText = 5000, MaxCount = 500, MaxExpanded = 10000;

    /// <summary>The longest keyword that ends what was typed.</summary>
    internal static Snippet? Match(IReadOnlyList<Snippet> snippets, string typed)
    {
        Snippet? found = null;
        foreach (var snippet in snippets)
            if (typed.EndsWith(snippet.Keyword, StringComparison.Ordinal) && snippet.Keyword.Length > (found?.Keyword.Length ?? 0))
                found = snippet;
        return found;
    }

    /// <summary>The UiText key of what is wrong with a new snippet, or null.</summary>
    internal static string? Problem(Snippet snippet, IReadOnlyList<Snippet> others)
    {
        var (keyword, text) = snippet;
        if (keyword is not { Length: >= MinKeyword and <= MaxKeyword } || keyword.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            return "SnippetsBadKeyword";
        if (text is not { Length: > 0 and <= MaxText }) return "SnippetsBadText";
        if (others.Count >= MaxCount) return "SnippetsTooMany";
        if (others.Any(other => other.Keyword == keyword)) return "SnippetsDuplicate";
        return others.Any(other => FiresFirst(other.Keyword, keyword) || FiresFirst(keyword, other.Keyword)) ? "SnippetsOverlap" : null;
    }

    /// <summary>True when <paramref name="first"/> is complete before <paramref name="second"/> has been typed to its end.</summary>
    private static bool FiresFirst(string first, string second) => second.AsSpan(0, second.Length - 1).Contains(first, StringComparison.Ordinal);

    [GeneratedRegex(@"\{(date|time|clipboard|cursor)\}")]
    private static partial Regex Placeholder();

    /// <summary>
    /// Fills {date}, {time}, {clipboard} and {cursor} in one pass, so what comes from the clipboard is only text. A copied line
    /// or cell ends in a new line, which would send a search box off: the clipboard loses its last line ends. Null when the
    /// result is too long to type. In right-to-left text the arrow keys run the other way: there the cursor stays at the end.
    /// </summary>
    internal static Expansion? Expand(string template, DateTime now, CultureInfo culture, Func<string> clipboard)
    {
        var made = new StringBuilder();
        var cursor = -1;
        var from = 0;
        foreach (Match match in Placeholder().Matches(template))
        {
            made.Append(template, from, match.Index - from);
            from = match.Index + match.Length;
            switch (match.Groups[1].Value)
            {
                case "date": made.Append(now.ToString("d", culture)); break;
                case "time": made.Append(now.ToString("t", culture)); break;
                case "clipboard": made.Append(clipboard().TrimEnd('\r', '\n', '\f', '\u0085', '\u2028', '\u2029')); break;
                default: if (cursor < 0) cursor = made.Length; break;
            }
            if (made.Length > MaxExpanded * 2) return null; // a huge clipboard: not worth copying further
        }
        made.Append(template, from, template.Length - from);

        var before = Plain(made.ToString(0, cursor < 0 ? made.Length : cursor));
        var after = cursor < 0 ? "" : Plain(made.ToString(cursor, made.Length - cursor));
        if (before.Length + after.Length > MaxExpanded) return null;
        return new(before + after, RightToLeft().IsMatch(before + after) ? 0 : new StringInfo(after).LengthInTextElements);
    }

    /// <summary>One kind of new line, and no control characters but that and the tab.</summary>
    private static string Plain(string text) =>
        string.Concat(text.ReplaceLineEndings("\n").Where(c => c is '\n' or '\t' || !char.IsControl(c)));

    [GeneratedRegex(@"[\u0590-\u08FF\uFB1D-\uFDFF\uFE70-\uFEFF]")]
    private static partial Regex RightToLeft();
}
