using System.Text.Json;
using System.Text.Json.Serialization;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Services;

internal sealed record CityResult(string Name, string? Region, string Country, string CountryCode,
    [property: JsonConverter(typeof(CoordinateConverter))] double Latitude = double.NaN,
    [property: JsonConverter(typeof(CoordinateConverter))] double Longitude = double.NaN)
{
    /// <summary>"Baghdad, Baghdad, Iraq": what the list shows.</summary>
    public string Display => string.Join(", ", new[] { Name, Region, Country }.Where(part => !string.IsNullOrWhiteSpace(part)).Distinct());

    /// <summary>"Baghdad, Iraq": what is saved as the weather city; <see cref="Split"/> reads it back.</summary>
    public string Saved => string.IsNullOrWhiteSpace(Country) ? Name : $"{Name}, {Country}";

    /// <summary>
    /// A place read back from a settings or cache file: null fields become empty, and a place without a name or real
    /// coordinates is dropped (null), so a hand-edited or partial file can never reach the prayer code half filled.
    /// A missing country is kept (the geocoder has places without one), so such a place survives a restart.
    /// </summary>
    internal static CityResult? Clean(CityResult? saved)
    {
        if (saved is null || string.IsNullOrWhiteSpace(saved.Name)) return null;
        if (!double.IsFinite(saved.Latitude) || !double.IsFinite(saved.Longitude)
            || Math.Abs(saved.Latitude) > 90 || Math.Abs(saved.Longitude) > 180) return null;
        return saved with { Name = saved.Name.Trim(), Country = saved.Country?.Trim() ?? "", CountryCode = saved.CountryCode?.Trim() ?? "" };
    }
}

// Missing constructor arguments default to NaN. Null or invalid JSON coordinates also mark an incomplete saved place.
internal sealed class CoordinateConverter : JsonConverter<double>
{
    public override double Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out double value)) return value;
        reader.Skip();
        return double.NaN;
    }

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value);
}

/// <summary>Finds places by name (Arabic or English, any spelling the geocoder knows) with Open-Meteo's free geocoder.</summary>
internal static class CitySearch
{
    public static async Task<List<CityResult>> SearchAsync(string query, bool arabic, CancellationToken token)
    {
        query = query.Trim();
        if (query.Length < 2) return [];
        var url = "https://geocoding-api.open-meteo.com/v1/search?count=10&format=json&language=" + SearchLanguage(query, arabic ? "ar" : "en") + "&name=" + Uri.EscapeDataString(query);
        var json = await WidgetHttp.Client.GetStringAsync(url, token).ConfigureAwait(false);
        return Parse(json);
    }

    internal static string SearchLanguage(string query, string fallback) =>
        query.Any(c => c is >= '\u0600' and <= '\u06ff' && char.IsLetter(c)) ? "ar" : fallback;

    internal static List<CityResult> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var found = new List<CityResult>();
        if (!document.RootElement.TryGetProperty("results", out var results)) return found;
        foreach (var item in results.EnumerateArray())
        {
            if (!item.TryGetProperty("name", out var name) || name.GetString() is not { Length: > 0 } text ||
                !item.TryGetProperty("latitude", out var lat) || !item.TryGetProperty("longitude", out var lon)) continue;
            found.Add(new CityResult(text,
                item.TryGetProperty("admin1", out var region) ? region.GetString() : null,
                item.TryGetProperty("country", out var country) ? country.GetString() ?? "" : "",
                item.TryGetProperty("country_code", out var code) ? code.GetString() ?? "" : "",
                lat.GetDouble(), lon.GetDouble()));
        }
        return found;
    }

    /// <summary>Reads "Baghdad, Iraq" back into the place name and the country (empty when only a name was saved).</summary>
    public static (string Name, string Country) Split(string saved)
    {
        var comma = saved.LastIndexOf(',');
        return comma < 0 ? (saved.Trim(), "") : (saved[..comma].Trim(), saved[(comma + 1)..].Trim());
    }
}
