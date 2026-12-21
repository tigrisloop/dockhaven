using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// Exchange rates for the currency widget: the European Central Bank's rates (per 1 EUR), the last ones kept on disk for offline use,
/// and the person's own rates for currencies the bank does not publish (such as IQD), written as "1 USD = n CODE".
/// </summary>
internal static class CurrencyRates
{
    internal sealed record Saved(DateTime FetchedUtc, string? Date, Dictionary<string, double> Rates);

    private static string FilePath => Path.Combine(DataFolder.Root, "currency-rates.json");

    internal static Saved? Load()
    {
        try
        {
            return File.Exists(FilePath) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath)) is { Rates.Count: > 0 } saved ? saved : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static void Save(Saved saved)
    {
        try
        {
            Directory.CreateDirectory(DataFolder.Root);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(saved));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Currency rates: {ex.Message}"); }
    }

    /// <summary>"IQD=1310;LBP=89500" as a table; a part that is not "three letters = a positive number" is ignored.</summary>
    internal static Dictionary<string, double> ParseCustom(string? text)
    {
        var table = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pieces = part.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pieces.Length == 2 && CanBeOwn(pieces[0]) && double.TryParse(pieces[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var rate) && rate > 0 && double.IsFinite(rate))
                table[pieces[0].ToUpperInvariant()] = rate;
        }
        return table;
    }

    internal static string FormatCustom(IReadOnlyDictionary<string, double> table) =>
        string.Join(';', table.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value.ToString("R", CultureInfo.InvariantCulture)}"));

    internal static bool IsCode(string? code) => code is { Length: 3 } && code.All(char.IsAsciiLetter);

    /// <summary>
    /// A code the person may give an own rate: three letters, and not USD. An own rate is "1 USD = n CODE", so USD itself has no own rate
    /// (it would redefine the unit every other own rate is measured in).
    /// </summary>
    internal static bool CanBeOwn(string? code) => IsCode(code) && !string.Equals(code, "USD", StringComparison.OrdinalIgnoreCase);

    /// <summary>One <paramref name="from"/> in <paramref name="to"/>, or null when a rate is missing. A custom rate means 1 USD = n CODE and needs the bank's USD.</summary>
    internal static double? Rate(IReadOnlyDictionary<string, double> bank, IReadOnlyDictionary<string, double> custom, string from, string to)
    {
        double? PerEuro(string code)
        {
            if (custom.TryGetValue(code, out var own) && bank.TryGetValue("USD", out var usd)) return own * usd;
            return bank.TryGetValue(code, out var rate) ? rate : null;
        }
        return PerEuro(from) is { } a && PerEuro(to) is { } b && a > 0 ? b / a : null;
    }

    /// <summary>True when the rate for this currency is the person's own (they typed it) and not the bank's.</summary>
    internal static bool IsOwn(IReadOnlyDictionary<string, double> custom, string code) => custom.ContainsKey(code);
}
