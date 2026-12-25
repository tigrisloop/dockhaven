using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// Exchange rates for Quick Search, the calculator and the currency widgets: the daily table of frankfurter.dev (per 1 EUR, from
/// central banks), the last one kept on disk for offline use, and the person's own rates, written as "1 USD = n CODE", which win.
/// </summary>
internal static class CurrencyRates
{
    /// <summary><paramref name="Date"/> is the newest of <paramref name="Dates"/>: currencies are not all published on the same day.</summary>
    internal sealed record Saved(DateTime FetchedUtc, string? Date, Dictionary<string, double> Rates, Dictionary<string, string>? Dates = null);

    private static string FilePath => Path.Combine(DataFolder.Root, "currency-rates.json");

    internal static Saved? Load(string? path = null)
    {
        path ??= FilePath;
        try
        {
            return File.Exists(path) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) is { Rates.Count: > 0 } saved
                ? saved with { Rates = new Dictionary<string, double>(saved.Rates, StringComparer.OrdinalIgnoreCase) } : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static void Save(Saved saved, string? path = null)
    {
        path ??= FilePath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(saved));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Currency rates: {ex.Message}"); }
    }

    /// <summary>The table in a reply of /v2/rates, or null when the reply is something else.</summary>
    internal static Saved? Parse(string json, DateTime fetchedUtc)
    {
        using var reply = JsonDocument.Parse(json);
        if (reply.RootElement.ValueKind != JsonValueKind.Array) return null;
        var rates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var dates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in reply.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("base", out var from) || from.GetString() != "EUR"
                || !row.TryGetProperty("quote", out var quote) || quote.GetString() is not { } code || !IsCode(code)
                || !row.TryGetProperty("rate", out var number) || !number.TryGetDouble(out var rate) || rate <= 0 || !double.IsFinite(rate)
                || !row.TryGetProperty("date", out var day) || !DateOnly.TryParseExact(day.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) continue;
            rates[code.ToUpperInvariant()] = rate;
            dates[code.ToUpperInvariant()] = day.GetString()!;
        }
        // Without the dollar the person's own rates would stop working.
        if (!rates.ContainsKey("USD")) return null;
        rates["EUR"] = 1;
        return new Saved(fetchedUtc, dates.Values.Max(StringComparer.Ordinal), rates, dates);
    }

    /// <summary>
    /// The day of the bank rates a conversion rests on, the older one of two; null when it rests on the person's own rate alone.
    /// </summary>
    internal static string? DateOf(Saved saved, IReadOnlyDictionary<string, double> custom, string from, string to)
    {
        // An own rate stands on the dollar, and the euro is the base: neither has a day of its own here.
        var used = new[] { from, to }.Select(code => custom.ContainsKey(code) ? "USD" : code.ToUpperInvariant()).Distinct().ToArray();
        if (used.Length < 2) return null;
        return used.Where(code => code != "EUR").Select(code => saved.Dates?.GetValueOrDefault(code)).Min(StringComparer.Ordinal) ?? saved.Date;
    }

    private static readonly string[] NoDecimals = ["BIF", "CLP", "DJF", "GNF", "IQD", "IRR", "ISK", "JPY", "KMF", "KRW", "LBP", "PYG", "RWF", "SYP", "UGX", "VND", "VUV", "XAF", "XOF", "XPF"];
    private static readonly string[] ThreeDecimals = ["BHD", "JOD", "KWD", "LYD", "OMR", "TND"];
    private static readonly string[] NotMoney = ["BTC", "ETH", "XAG", "XAU", "XPD", "XPT"];

    /// <summary>An amount with its currency's usual decimals; a very small one keeps four digits instead of showing as zero.</summary>
    internal static string Money(double value, string code)
    {
        if (NotMoney.Contains(code)) return SmartCalc.Sensible(value);
        var usual = NoDecimals.Contains(code) ? 0 : ThreeDecimals.Contains(code) ? 3 : 2;
        var size = Math.Abs(value);
        if (size >= 1 || size == 0) return value.ToString("N" + usual, CultureInfo.CurrentCulture);
        if (size >= 0.01) return value.ToString("N" + Math.Max(usual, 2), CultureInfo.CurrentCulture);
        return value.ToString("0." + new string('#', Math.Min(15, 3 - (int)Math.Floor(Math.Log10(size)))), CultureInfo.CurrentCulture);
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

/// <summary>
/// The one fetch of the rate table, at most once a day and shared by everyone who asks. It only runs when asked: a typed currency,
/// or a currency widget that is shown.
/// </summary>
internal sealed class DailyRates(Func<Task<string>> download, Func<DateTime> utcNow, string? file = null)
{
    internal const string Address = "https://api.frankfurter.dev/v2/rates";

    private static readonly TimeSpan Daily = TimeSpan.FromDays(1);
    /// <summary>After a fetch that did not work, so that every key press does not start one.</summary>
    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(15);
    private static readonly Lazy<HttpClient> Http = new(() => new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1 << 20 });

    internal static DailyRates Shared { get; } = new(() => Http.Value.GetStringAsync(Address), () => DateTime.UtcNow);

    private readonly object _gate = new();
    private CurrencyRates.Saved? _saved;
    private bool _read;
    private DateTime? _failed;
    private Task? _fetch;

    /// <summary>The last table, from this run or the disk; null before the first fetch.</summary>
    internal CurrencyRates.Saved? Current
    {
        get
        {
            lock (_gate)
            {
                if (!_read) (_saved, _read) = (CurrencyRates.Load(file), true);
                return _saved;
            }
        }
    }

    /// <summary>The last fetch did not work.</summary>
    internal bool Offline { get { lock (_gate) return _failed is not null; } }

    /// <summary>A fetch would start now. A table without dates is from an older version and counts as none.</summary>
    internal bool Due
    {
        get
        {
            lock (_gate)
            {
                var now = utcNow();
                if (_failed is { } failed && (now - failed).Duration() < Retry) return false;
                return Current is not { Dates: not null } saved || (now - saved.FetchedUtc).Duration() >= Daily;
            }
        }
    }

    /// <summary>The fetch that is running or now due; a finished task when there is nothing to do. It never fails.</summary>
    internal Task Refresh()
    {
        lock (_gate)
        {
            if (_fetch is { IsCompleted: false }) return _fetch;
            return Due ? _fetch = Task.Run(FetchAsync) : Task.CompletedTask;
        }
    }

    private async Task FetchAsync()
    {
        CurrencyRates.Saved? fresh = null;
        try
        {
            fresh = CurrencyRates.Parse(await download().ConfigureAwait(false), utcNow());
            if (fresh is null) AppLog.Write("Currency rates: the reply was not a rate table.");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            AppLog.Write("Currency rates: " + ex.Message);
        }
        lock (_gate)
        {
            if (fresh is null) _failed = utcNow();
            else (_saved, _read, _failed) = (fresh, true, null);
        }
        if (fresh is not null) CurrencyRates.Save(fresh, file);
    }
}
