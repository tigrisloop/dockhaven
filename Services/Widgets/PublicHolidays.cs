using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Dockhaven.Services.Widgets;

/// <summary>
/// The public holidays of the country the person chose, from Nager.Date (nagerholidays.com). Only the country code and the
/// year are sent. A year's list is kept on disk, asked for again in a new calendar year, and shown offline from there.
/// Holidays are dates without a time (<see cref="DateOnly"/>), so no time zone can move one.
/// </summary>
internal sealed class PublicHolidays(string folder, HttpClient client, Func<DateTime> now)
{
    internal const int MaxBytes = 256 * 1024;
    private static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);
    private static readonly TimeSpan NoListAfter = TimeSpan.FromDays(1);

    public static PublicHolidays Shared { get; } =
        new(Path.Combine(DataFolder.Root, "holidays"), WidgetHttp.Client, () => DateTime.Now);

    internal sealed record Holiday(DateOnly Date, string Name);
    internal sealed record Saved(DateTime Fetched, List<Holiday> Days);
    internal sealed record Country(string Code, string Name);

    // Null: no file, or one that cannot be read.
    private readonly ConcurrentDictionary<(string Code, int Year), Saved?> _years = new();
    private readonly Dictionary<(string, int), DateTime> _notBefore = [];
    private readonly Dictionary<(string, int), Task<bool>> _running = [];

    /// <summary>The two-letter country code in capitals, or "" (off) for anything else.</summary>
    internal static string Code(string? country) =>
        country is { Length: 2 } && char.IsAsciiLetter(country[0]) && char.IsAsciiLetter(country[1]) ? country.ToUpperInvariant() : "";

    /// <summary>Every country Windows knows, by its English name.</summary>
    internal static IReadOnlyList<Country> Countries() =>
        CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture => new RegionInfo(culture.Name))
            .Where(region => Code(region.TwoLetterISORegionName).Length > 0)
            .DistinctBy(region => Code(region.TwoLetterISORegionName))
            .Select(region => new Country(Code(region.TwoLetterISORegionName), region.EnglishName))
            .OrderBy(country => country.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The names of the holidays from <paramref name="from"/> up to, not including, <paramref name="to"/>, as far as they are on this PC.</summary>
    internal IReadOnlyDictionary<DateOnly, string> Between(string? country, DateOnly from, DateOnly to)
    {
        var names = new Dictionary<DateOnly, string>();
        if (Code(country) is not { Length: > 0 } code) return names;
        for (var year = from.Year; year <= to.Year; year++)
            foreach (var day in Cached(code, year)?.Days ?? [])
                if (day.Date >= from && day.Date < to)
                    names[day.Date] = names.TryGetValue(day.Date, out var other) ? other + ", " + day.Name : day.Name;
        return names;
    }

    /// <summary>Fetches the years that are missing or from an earlier calendar year. True when there is something new to draw.</summary>
    internal async Task<bool> RefreshAsync(string? country, IEnumerable<int> years)
    {
        if (Code(country) is not { Length: > 0 } code) return false;
        var changed = false;
        foreach (var year in years.Distinct().ToList())
        {
            Task<bool>? task;
            lock (_running)
            {
                var key = (code, year);
                if (!_running.TryGetValue(key, out task))
                {
                    if (Cached(code, year) is { } saved && saved.Fetched.Year >= now().Year) continue;
                    if (_notBefore.TryGetValue(key, out var next) && now() < next) continue;
                    _notBefore[key] = now() + RetryAfter;
                    _running[key] = task = DownloadAsync(code, year);
                }
            }
            changed |= await task;
        }
        return changed;
    }

    private async Task<bool> DownloadAsync(string code, int year)
    {
        await Task.Yield(); // the caller puts this task into _running before the first line that could end it
        try
        {
            var url = string.Create(CultureInfo.InvariantCulture, $"https://nagerholidays.com/api/v4/Holidays/{code}/{year}");
            // The client's own timeout ends with the headers, so the body has a limit of time and of size here.
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            // No list for this country: the service answers 204. It will hardly have one within the hour.
            if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound)
            {
                lock (_running) _notBefore[(code, year)] = now() + NoListAfter;
                return false;
            }
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(MaxBytes, limit.Token).ConfigureAwait(false);
            var days = Parse(await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false), year);
            if (days is null) return false;
            var saved = new Saved(now(), days);
            _years[(code, year)] = saved;
            Save(code, year, saved);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException)
        {
            AppLog.Write($"Holidays: {ex.Message}");
            return false;
        }
        finally
        {
            lock (_running) _running.Remove((code, year));
        }
    }

    /// <summary>The nationwide public holidays of the year in an answer, or null when the answer is not such a list.</summary>
    internal static List<Holiday>? Parse(string json, int year)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
            var days = new List<Holiday>();
            var recognised = document.RootElement.GetArrayLength() == 0;
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || Text(item, "date") is not { } date || Text(item, "name") is not { } name) continue;
                recognised = true;
                if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || day.Year != year) continue;
                name = name.Trim();
                if (name.Length == 0 || !item.TryGetProperty("nationalHoliday", out var national) || national.ValueKind != JsonValueKind.True) continue;
                if (!item.TryGetProperty("holidayTypes", out var types) || types.ValueKind != JsonValueKind.Array
                    || !types.EnumerateArray().Any(type => type.ValueKind == JsonValueKind.String && type.GetString() == "Public")) continue;
                days.Add(new Holiday(day, name.Length > 100 ? name[..100] : name));
            }
            return recognised ? days : null;
        }
        catch (JsonException) { return null; }

        static string? Text(JsonElement item, string property) =>
            item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private string FilePath(string code, int year) => Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{code}-{year}.json"));

    private Saved? Cached(string code, int year) => _years.GetOrAdd((code, year), key =>
    {
        try
        {
            var path = FilePath(key.Code, key.Year);
            return File.Exists(path) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) is { Days: not null } saved
                && saved.Days.All(day => day?.Name is not null) ? saved : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    });

    private void Save(string code, int year, Saved saved)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath(code, year), JsonSerializer.Serialize(saved));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Holidays: {ex.Message}"); }
    }
}
