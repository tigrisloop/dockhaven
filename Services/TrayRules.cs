namespace Dockhaven.Services;

/// <summary>How a background-app icon is shown: always on the tile, in the "more" list, or only for a while after it changes.</summary>
public enum TrayRule { Show, Overflow, OnChange }

/// <summary>The rules for tray icons. Pure (tested); the rules are stored in the settings, keyed by icon GUID or program path.</summary>
internal static class TrayRules
{
    internal const int MaxRules = 500;
    internal const int MaxKey = 300;
    /// <summary>How long an "only when it changes" icon stays on the tile after its picture or tooltip changed.</summary>
    internal static readonly TimeSpan ChangeWindow = TimeSpan.FromSeconds(12);

    /// <summary>The key a rule is stored under: the icon's GUID when it has one, else its program path.</summary>
    internal static string? KeyOf(Guid? guid, string? path) =>
        guid is { } g && g != Guid.Empty ? "guid:" + g.ToString("D")
        : string.IsNullOrWhiteSpace(path) ? null : "path:" + path.Trim().ToLowerInvariant();

    internal static TrayRule RuleFor(IReadOnlyDictionary<string, TrayRule> rules, TrayRule fallback, string? key) =>
        key is not null && rules.TryGetValue(key, out var rule) && Enum.IsDefined(rule) ? rule : Safe(fallback);

    internal static TrayRule Safe(TrayRule rule) => Enum.IsDefined(rule) ? rule : TrayRule.Show;

    /// <summary>True when the icon belongs on the tile and the top of the list right now.</summary>
    internal static bool Shown(TrayRule rule, DateTime lastChangeUtc, DateTime nowUtc) => rule switch
    {
        TrayRule.Show => true,
        TrayRule.OnChange => nowUtc - lastChangeUtc < ChangeWindow,
        _ => false
    };

    /// <summary>The next rule in the cycle the card's button goes through.</summary>
    internal static TrayRule Next(TrayRule rule) => rule switch { TrayRule.Show => TrayRule.Overflow, TrayRule.Overflow => TrayRule.OnChange, _ => TrayRule.Show };

    /// <summary>Settings from a file or a backup are untrusted: bad keys, bad values and extra rules are dropped.</summary>
    internal static Dictionary<string, TrayRule> Clean(IDictionary<string, TrayRule>? rules)
    {
        var clean = new Dictionary<string, TrayRule>(StringComparer.Ordinal);
        if (rules is null) return clean;
        foreach (var (key, rule) in rules)
        {
            if (clean.Count >= MaxRules) break;
            if (string.IsNullOrWhiteSpace(key) || key.Length > MaxKey || !Enum.IsDefined(rule)) continue;
            if (!key.StartsWith("guid:", StringComparison.Ordinal) && !key.StartsWith("path:", StringComparison.Ordinal)) continue;
            clean[key] = rule;
        }
        return clean;
    }

    /// <summary>The search box: every word must be in the title, tooltip or program name (case and culture ignored).</summary>
    internal static bool Matches(string search, params string?[] fields)
    {
        var words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.All(word => fields.Any(f => f is not null && f.Contains(word, StringComparison.CurrentCultureIgnoreCase)));
    }
}
