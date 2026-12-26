using System.Globalization;
using System.Text.RegularExpressions;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// "100 usd to iqd", "$100", "usd in try". Without a second currency the answer is in the Windows region's own. Only a text that
/// names a currency asks for the rates, and it never waits for them: the last table answers, and <see cref="CalcAnswer.Pending"/>
/// says when to ask again.
/// </summary>
internal static class CurrencyQuery
{
    private static readonly Regex Amount = new(@"^(?<pre>[$€£¥₺₹])?\s*(?<n>\d+(\.\d*)?|\.\d+)?\s*(?<post>[$€£¥₺₹])?\s*(?<rest>.*)$", RegexOptions.Compiled);
    private static readonly Regex Pair = new(@"^(?<from>[a-z]+)?\s*(?:(?<link>(?<![a-z])(?:to|in|into|as)(?![a-z])|->|→|=)\s*(?<to>[a-z]+|[$€£¥₺₹]))?$", RegexOptions.Compiled);

    /// <summary>
    /// Codes that are also everyday English or Turkish words: after a number alone ("10 top", "2 zar") they are search text.
    /// With a second currency they are money like any other.
    /// </summary>
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "ada", "all", "amd", "apt", "bam", "bob", "cmd", "cop", "dot", "etc", "fil", "gel", "imp", "kes", "lak", "mad", "mop", "pen",
        "php", "ron", "sol", "sos", "top", "uni", "yer", "zar"
    };

    /// <summary>The currencies of the countries Windows knows.</summary>
    private static readonly Lazy<HashSet<string>> Regions = new(() => CultureInfo.GetCultures(CultureTypes.SpecificCultures)
        .Select(culture => new RegionInfo(culture.Name).ISOCurrencySymbol).ToHashSet(StringComparer.Ordinal));

    internal static CalcAnswer? Answer(string text, DailyRates rates, IReadOnlyDictionary<string, double> own, string region)
    {
        if (text.Length > CalcEngine.MaxLength) return null;
        var typed = Amount.Match(CalcEngine.Numbers(text).Trim().ToLowerInvariant());
        var pair = Pair.Match(typed.Groups["rest"].Value);
        if (!typed.Success || !pair.Success) return null;

        string[] named = [.. new[] { typed.Groups["pre"], typed.Groups["post"], pair.Groups["from"] }.Where(g => g.Success).Select(g => g.Value)];
        var linked = pair.Groups["link"].Success;
        var number = typed.Groups["n"];
        // "usd" alone is a word; "usd to iqd" and "100 usd" are questions.
        if (named.Length != 1 || !number.Success && !linked) return null;
        // "5 kgs" alone is a weight in the region's own units already, not money.
        if (!linked && (UnitConvert.IsUnit(named[0]) || Words.Contains(named[0]))) return null;
        var amount = number.Success ? double.Parse(number.Value, NumberStyles.Float, CultureInfo.InvariantCulture) : 1;
        if (Code(named[0], rates, own) is not { } from) return null;
        var to = linked ? Code(pair.Groups["to"].Value, rates, own) : region;
        if (to is null || to == from) return null;

        // Asked before the table is read, so a fetch that ends in between is not missed.
        var pending = rates.Due ? rates.Refresh() : null;
        var table = rates.Current;
        if (CurrencyRates.Rate(table?.Rates ?? new Dictionary<string, double>(), own, from, to) is not { } rate)
            return pending is not null ? new(UiText.Get("CalcRatesFetching"), Pending: pending)
                : table is null ? new(UiText.Get("CalcRatesNone")) : null;

        var value = amount * rate;
        if (!double.IsFinite(value)) return null;
        var shown = CurrencyRates.Money(value, to);
        var day = CurrencyRates.DateOf(table!, own, from, to);
        var note = day is null ? "" : UiText.Format(rates.Offline ? "CalcRatesOffline" : "CalcRatesDate", day);
        if (own.ContainsKey(from) || own.ContainsKey(to)) note = (note.Length == 0 ? "" : note + " · ") + UiText.Get("CurrencyYourRate");
        return new($"{shown} {to}", $"{SmartCalc.Sensible(amount)} {from} · {note}", SmartCalc.Copied(shown), pending);
    }

    private static string? Code(string word, DailyRates rates, IReadOnlyDictionary<string, double> own)
    {
        var code = word switch
        {
            "$" or "dollar" or "dollars" => "USD",
            "€" or "euro" or "euros" => "EUR",
            "£" => "GBP",
            "¥" => "JPY",
            "₺" => "TRY",
            "₹" => "INR",
            _ => word.ToUpperInvariant()
        };
        return CurrencyRates.IsCode(code) && (Regions.Value.Contains(code) || own.ContainsKey(code) || rates.Current?.Rates.ContainsKey(code) == true) ? code : null;
    }
}
