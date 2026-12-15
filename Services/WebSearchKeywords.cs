namespace Dockhaven.Services;

/// <summary>A Quick Search keyword ("yt") and the address template it opens, with one {q} where the search words go.</summary>
public sealed record WebKeyword(string Keyword, string Template);

/// <summary>
/// "g cats", "yt lofi", "w tigris": a keyword, a space, then the words. Only web addresses (http or https) with exactly one {q}
/// are accepted, the words are percent-encoded, and the keyword list comes from the settings (so a shared backup can never
/// bring in anything else).
/// </summary>
public static class WebSearchKeywords
{
    internal const int MaxKeywords = 30, MaxQueryLength = 500, MaxTemplateLength = 2000;

    internal static readonly WebKeyword[] Defaults =
    [
        new("g", "https://www.google.com/search?q={q}"),
        new("yt", "https://www.youtube.com/results?search_query={q}"),
        new("w", "https://en.wikipedia.org/w/index.php?search={q}")
    ];

    /// <summary>One or a few letters or digits (up to 12), no spaces: it is the first word of what is typed.</summary>
    internal static bool IsValidKeyword(string? keyword) =>
        !string.IsNullOrEmpty(keyword) && keyword.Length <= 12 && keyword.All(char.IsLetterOrDigit);

    /// <summary>An http or https address with a host and exactly one {q} that is not in the host part.</summary>
    internal static bool IsValidTemplate(string? template)
    {
        if (string.IsNullOrWhiteSpace(template) || template.Length > MaxTemplateLength || template.Any(char.IsWhiteSpace)) return false;
        if (template.Split("{q}").Length != 2) return false;
        // The host is checked with the placeholder replaced; {q} may only sit after the host (path or query), never in it.
        var probe = template.Replace("{q}", "x");
        if (!Uri.TryCreate(probe, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host)) return false;
        var hostEnd = template.IndexOf('/', template.IndexOf("://", StringComparison.Ordinal) + 3);
        var queryAt = template.IndexOf('?');
        var placeholder = template.IndexOf("{q}", StringComparison.Ordinal);
        var authorityEnd = new[] { hostEnd, queryAt }.Where(i => i > 0).DefaultIfEmpty(template.Length).Min();
        return placeholder >= authorityEnd;
    }

    internal static bool IsValid(WebKeyword? entry) => entry is not null && IsValidKeyword(entry.Keyword) && IsValidTemplate(entry.Template);

    /// <summary>The settings list with bad and repeated entries removed, capped; null (never set) gives the defaults.</summary>
    internal static IReadOnlyList<WebKeyword> Clean(IEnumerable<WebKeyword>? saved)
    {
        if (saved is null) return Defaults;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return saved.Where(IsValid).Where(entry => seen.Add(entry.Keyword)).Take(MaxKeywords).ToList();
    }

    /// <summary>The address to open for what was typed, or null when it is not "keyword words".</summary>
    internal static string? TryBuildUrl(string input, IEnumerable<WebKeyword> keywords)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var trimmed = input.TrimStart();
        var space = trimmed.IndexOf(' ');
        if (space <= 0) return null;
        var words = trimmed[(space + 1)..].Trim();
        if (words.Length == 0 || words.Length > MaxQueryLength) return null;
        var keyword = trimmed[..space];
        var match = keywords.FirstOrDefault(entry => IsValid(entry) && string.Equals(entry.Keyword, keyword, StringComparison.OrdinalIgnoreCase));
        return match is null ? null : match.Template.Replace("{q}", Uri.EscapeDataString(words));
    }

    /// <summary>The name shown in the result: the site of the template ("www.google.com").</summary>
    internal static string SiteName(WebKeyword entry) =>
        Uri.TryCreate(entry.Template.Replace("{q}", "x"), UriKind.Absolute, out var uri) ? uri.Host : entry.Keyword;

    /// <summary>One line per keyword: "keyword = https://site/?q={q}".</summary>
    internal static string ToLines(IEnumerable<WebKeyword> keywords) => string.Join(Environment.NewLine, keywords.Select(k => $"{k.Keyword} = {k.Template}"));

    /// <summary>Reads the lines typed in Settings; <paramref name="problems"/> counts the lines that were not valid (blank lines are fine).</summary>
    internal static IReadOnlyList<WebKeyword> ParseLines(string? text, out int problems)
    {
        problems = 0;
        var list = new List<WebKeyword>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var equals = line.IndexOf('=');
            var entry = equals > 0 ? new WebKeyword(line[..equals].Trim(), line[(equals + 1)..].Trim()) : null;
            if (!IsValid(entry) || !seen.Add(entry!.Keyword) || list.Count >= MaxKeywords) { problems++; continue; }
            list.Add(entry);
        }
        return list;
    }
}
