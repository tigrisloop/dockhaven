using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace Dockhaven.Services.Widgets;

/// <summary>
/// Backup weather source (MET Norway, free, no key) used when Open-Meteo cannot answer. Its times are converted to this
/// PC's time zone; sunrise and sunset are not part of its compact forecast.
/// </summary>
internal static class MetNorwayClient
{
    public static async Task<WeatherReport> FetchAsync(string name, double lat, double lon, CancellationToken token)
    {
        var url = FormattableString.Invariant($"https://api.met.no/weatherapi/locationforecast/2.0/compact?lat={lat:0.####}&lon={lon:0.####}");
        using var response = await WidgetHttp.Client.GetAsync(url, token).ConfigureAwait(false);
        WeatherService.EnsureSuccess(response);
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
        return Parse(name, json.RootElement);
    }

    /// <summary>A forecast entry's time in this PC's zone. A missing or empty time is a bad response (FormatException), so the retry logic treats it like any other provider failure.</summary>
    internal static DateTime ParseTime(JsonElement entry)
    {
        var text = entry.TryGetProperty("time", out var time) && time.ValueKind == JsonValueKind.String ? time.GetString() : null;
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("A forecast entry has no time.");
        return DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal).ToLocalTime();
    }

    internal static WeatherReport Parse(string name, JsonElement root)
    {
        var series = root.GetProperty("properties").GetProperty("timeseries").EnumerateArray()
            .Select(e => (Time: ParseTime(e), Data: e.GetProperty("data")))
            .ToList();
        if (series.Count == 0) throw new InvalidOperationException("No forecast.");

        double Temp(JsonElement data) => data.GetProperty("instant").GetProperty("details").GetProperty("air_temperature").GetDouble();
        static string Symbol(JsonElement data) =>
            data.TryGetProperty("next_1_hours", out var h) ? h.GetProperty("summary").GetProperty("symbol_code").GetString() ?? ""
            : data.TryGetProperty("next_6_hours", out var s) ? s.GetProperty("summary").GetProperty("symbol_code").GetString() ?? "" : "";

        var now = series[0];
        var nowSymbol = Symbol(now.Data);
        var hours = series.Where(p => Symbol(p.Data).Length > 0).Take(7)
            .Select(p => new WeatherHour(p.Time, Temp(p.Data), Code(Symbol(p.Data)), IsDay(Symbol(p.Data)))).ToList();
        var days = series.GroupBy(p => p.Time.Date).Take(7).Select(g =>
        {
            var middle = g.OrderBy(p => Math.Abs(p.Time.Hour - 13)).First();
            return new WeatherDay(g.Key, Code(Symbol(middle.Data)), g.Min(p => Temp(p.Data)), g.Max(p => Temp(p.Data)));
        }).ToList();

        var details = now.Data.GetProperty("instant").GetProperty("details");
        double Opt(string key) => details.TryGetProperty(key, out var v) ? v.GetDouble() : double.NaN;
        var rain = now.Data.TryGetProperty("next_1_hours", out var next) && next.TryGetProperty("details", out var d)
            && d.TryGetProperty("precipitation_amount", out var p) ? p.GetDouble() : double.NaN;
        var extra = new WeatherExtra(Opt("wind_speed") * 3.6, Opt("wind_from_direction"), double.NaN, Opt("relative_humidity"), rain,
            Temp(now.Data), null, null, null);
        return new WeatherReport(name, Temp(now.Data), Code(nowSymbol), IsDay(nowSymbol),
            days.Count > 0 ? days[0].Min : double.NaN, days.Count > 0 ? days[0].Max : double.NaN, hours, days, DateTime.Now, extra);
    }

    private static bool IsDay(string symbol) => !symbol.EndsWith("_night", StringComparison.Ordinal);

    /// <summary>MET Norway's symbol names as the WMO codes the widgets already understand.</summary>
    internal static int Code(string symbol)
    {
        var s = symbol.Replace("_day", "").Replace("_night", "").Replace("_polartwilight", "");
        if (s.Contains("thunder")) return 95;
        if (s.Contains("snow")) return s.Contains("light") ? 71 : s.Contains("heavy") ? 75 : 73;
        if (s.Contains("sleet")) return 67;
        if (s.Contains("shower")) return 81;
        if (s.Contains("rain")) return s.Contains("light") ? 61 : s.Contains("heavy") ? 65 : 63;
        return s switch { "clearsky" => 0, "fair" => 1, "partlycloudy" => 2, "cloudy" => 3, "fog" => 45, _ => 3 };
    }
}
