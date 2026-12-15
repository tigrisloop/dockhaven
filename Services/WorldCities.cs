using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// Any city for the world clock, found offline. The list is GeoNames "cities15000" (every place with 15,000 people or more,
/// 34,000 of them), cut down by <c>tools/make_world_cities.py</c> and shipped inside the app; GeoNames data is CC BY 4.0
/// (credit in THIRD_PARTY_NOTICES.md). A city is saved as "g" and its GeoNames number ("g98182"); the 16 cities the clock
/// has always offered keep their old keys ("london"). A saved key that no longer resolves is simply skipped.
/// </summary>
internal static class WorldCities
{
    /// <summary>Same shape as <see cref="WorldClockWidget.Cities"/>: key, Turkish, English and Arabic name, time zone id.</summary>
    internal readonly record struct City(string Key, string Tr, string En, string Ar, string Zone)
    {
        public string Name => DesktopWidgets.Desk.L(Tr, En, Ar);
    }

    private sealed record Place(int Id, string Name, string Ascii, string Country, string Zone, string Arabic, string AsciiFold, string ArabicFold);

    private static readonly Regex GeoKey = new(@"^g(\d{1,9})$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Lazy<(Place[] All, Dictionary<int, Place> ById)> Data = new(() => Load(OpenData()));
    private static readonly Lazy<HashSet<string>> CuratedZones = new(() => WorldClockWidget.Cities
        .Select(city => city.Zone).ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary>The city for a saved key: one of the 16 old ones, or "g" and a GeoNames number. Null when unknown.</summary>
    internal static City? Resolve(string? key)
    {
        if (key is null) return null;
        foreach (var city in WorldClockWidget.Cities)
            if (city.Key == key) return new City(city.Key, city.Tr, city.En, city.Ar, city.Zone);
        if (!GeoKey.IsMatch(key)) return null;
        var id = int.Parse(key.AsSpan(1), CultureInfo.InvariantCulture);
        return Data.Value.ById.TryGetValue(id, out var place) ? ToCity(place) : null;
    }

    /// <summary>Up to <paramref name="limit"/> cities whose name starts with, then contains, what was typed (any accent, Latin or Arabic letters), biggest first.</summary>
    internal static IReadOnlyList<City> Search(string? query, int limit = 8)
    {
        var typed = (query ?? "").Trim();
        if (typed.Length is < 2 or > 40 || limit < 1) return [];
        var latin = Fold(typed);
        var arabic = StartMenuWindowSearch(typed);
        var found = new List<(int Score, int Order, City City)>();
        foreach (var city in WorldClockWidget.Cities)
        {
            var score = Score(Fold(city.En), latin);
            score = Math.Min(score, Math.Min(Score(Fold(city.Tr), latin), Score(StartMenuWindowSearch(city.Ar), arabic)));
            if (score < 3) found.Add((score, -1, new City(city.Key, city.Tr, city.En, city.Ar, city.Zone)));
        }
        var places = Data.Value.All;
        for (var i = 0; i < places.Length && found.Count < 400; i++)
        {
            var place = places[i];
            var score = Math.Min(Score(place.AsciiFold, latin), place.ArabicFold.Length > 0 ? Score(place.ArabicFold, arabic) : 3);
            if (score >= 3 || IsCuratedDuplicate(place)) continue;
            found.Add((score, i, ToCity(place)));
        }
        return found.OrderBy(match => match.Score).ThenBy(match => match.Order).Take(limit).Select(match => match.City).ToArray();
    }

    /// <summary>"Baghdad, Iraq": what the search list shows. The curated cities show their name only.</summary>
    internal static string Describe(City city)
    {
        if (!city.Key.StartsWith('g') || !GeoKey.IsMatch(city.Key)) return city.Name;
        var place = Data.Value.ById.GetValueOrDefault(int.Parse(city.Key.AsSpan(1), CultureInfo.InvariantCulture));
        return place is null ? city.Name : $"{place.Name}, {CountryName(place.Country)}";
    }

    internal static string CountryName(string code)
    {
        try { return new RegionInfo(code).EnglishName; }
        catch (ArgumentException) { return code; }
    }

    /// <summary>0: a name starts with it. 1: a word in it does. 2: it appears inside. 3: not at all.</summary>
    private static int Score(string name, string wanted)
    {
        var at = name.IndexOf(wanted, StringComparison.Ordinal);
        if (at < 0) return 3;
        if (at == 0) return 0;
        return name[at - 1] is ' ' or '-' or '\'' ? 1 : 2;
    }

    // Two spellings of one city: the curated cities are in the list too, and are shown once, under their old key.
    private static bool IsCuratedDuplicate(Place place) =>
        WorldClockWidget.Cities.Any(city => Fold(city.En) == place.AsciiFold && SameZone(city.Zone, place.Zone));

    private static bool SameZone(string windowsId, string iana)
    {
        if (string.Equals(windowsId, iana, StringComparison.OrdinalIgnoreCase)) return true;
        return TimeZoneInfo.TryConvertIanaIdToWindowsId(iana, out var converted) && string.Equals(converted, windowsId, StringComparison.OrdinalIgnoreCase);
    }

    private static City ToCity(Place place) => new("g" + place.Id.ToString(CultureInfo.InvariantCulture), place.Name, place.Name, place.Name, place.Zone);

    /// <summary>Lower case without accents: "São Paulo" and "sao paulo" are the same word.</summary>
    internal static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            result.Append(c switch { 'ı' or 'İ' => 'i', 'ß' => 's', 'ø' or 'Ø' => 'o', 'đ' or 'Đ' => 'd', 'ł' or 'Ł' => 'l', _ => char.ToLowerInvariant(c) });
        }
        return result.ToString();
    }

    // Arabic as people type it: hamza forms, diacritics and digits as in the Start menu, and ة/ه and ى/ي taken as one letter.
    private static string StartMenuWindowSearch(string text) => StartMenuWindow.SearchForm(text).ToLowerInvariant().Replace('ة', 'ه').Replace('ى', 'ي');

    private static Stream OpenData() =>
        typeof(WorldCities).Assembly.GetManifestResourceStream("world-cities.tsv.gz")
        ?? throw new InvalidOperationException("The city list is missing from the application.");

    private static (Place[] All, Dictionary<int, Place> ById) Load(Stream compressed)
    {
        var places = new List<Place>(35000);
        using var reader = new StreamReader(new GZipStream(compressed, CompressionMode.Decompress), Encoding.UTF8);
        for (var line = reader.ReadLine(); line is not null; line = reader.ReadLine())
        {
            var f = line.Split('\t');
            if (f.Length < 7 || !int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || f[1].Length == 0 || f[4].Length == 0) continue;
            places.Add(new Place(id, f[1], f[2], f[3], f[4], f[6], Fold(f[2]), f[6].Length == 0 ? "" : StartMenuWindowSearch(f[6])));
        }
        var all = places.ToArray();
        return (all, all.GroupBy(place => place.Id).ToDictionary(group => group.Key, group => group.First()));
    }
}
