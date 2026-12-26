using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// Any city for the world clock. The offline list is GeoNames "cities15000" (capitals and every place with 15,000 people or more,
/// 34,000 of them), cut down by <c>tools/make_world_cities.py</c> and shipped inside the app; GeoNames data is CC BY 4.0
/// (credit in THIRD_PARTY_NOTICES.md). A listed city is saved as "g" and its GeoNames number ("g98182"); the 16 cities the clock
/// has always offered keep their old keys ("london"); a smaller place found online is saved whole ("o|zone|country|region|name"),
/// so it needs no network again. A saved key that no longer resolves is simply skipped.
/// </summary>
internal static class WorldCities
{
    /// <summary>Key, Turkish, English and Arabic name, time zone id, two-letter country and the region (may be empty).</summary>
    internal readonly record struct City(string Key, string Tr, string En, string Ar, string Zone, string Country = "", string Region = "", string RegionAr = "")
    {
        public string Name => DesktopWidgets.Desk.L(Tr, En, Ar);
    }

    private sealed record Place(int Id, string Name, string Country, string Zone, string Arabic, string Region, string RegionArabic,
        string AsciiFold, string PlainFold, string ArabicFold, string RegionFold, string RegionArabicFold);

    private static readonly Regex GeoKey = new(@"^g(\d{1,9})$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Article = new(@"(^|[ \-])ال(?=[^ \-])", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Lazy<(Place[] All, Dictionary<int, Place> ById)> Data = new(() => Load(OpenData()));
    private static readonly Dictionary<(string Code, string Language), string> Countries = [];

    // Zones that Windows (build 26200) does not know or keeps on old rules, each with one it has right. Checked against the
    // IANA data 2026f; Cuba stays out, as it skips one winter only and Windows is right again from March 2027.
    private static readonly Dictionary<string, string> CurrentZones = new()
    {
        ["America/Ciudad_Juarez"] = "America/Denver", ["America/Ojinaga"] = "America/Chicago", ["America/Chihuahua"] = "America/Mexico_City",
        ["America/Coyhaique"] = "America/Punta_Arenas", ["America/Scoresbysund"] = "America/Nuuk",
        ["America/Vancouver"] = "America/Phoenix", ["America/Edmonton"] = "America/Regina", ["America/Yellowknife"] = "America/Regina",
        ["America/Inuvik"] = "America/Regina", ["America/Winnipeg"] = "America/Panama", ["America/Rainy_River"] = "America/Panama",
        ["Africa/Casablanca"] = "Africa/Abidjan", ["Africa/El_Aaiun"] = "Africa/Abidjan",
        ["Asia/Almaty"] = "Asia/Tashkent", ["Asia/Qostanay"] = "Asia/Tashkent", ["Asia/Urumqi"] = "Asia/Dhaka", ["Asia/Kashgar"] = "Asia/Dhaka"
    };

    // The 16 favourites are in the list too (under its own spelling: "New York City"); by number they show once, under the old key.
    private static readonly Dictionary<string, (int Id, string Country)> CuratedPlaces = new()
    {
        ["newyork"] = (5128581, "US"), ["losangeles"] = (5368361, "US"), ["chicago"] = (4887398, "US"), ["saopaulo"] = (3448439, "BR"),
        ["london"] = (2643743, "GB"), ["paris"] = (2988507, "FR"), ["berlin"] = (2950159, "DE"), ["istanbul"] = (745044, "TR"),
        ["moscow"] = (524901, "RU"), ["dubai"] = (292223, "AE"), ["baku"] = (587084, "AZ"), ["tashkent"] = (1512569, "UZ"),
        ["delhi"] = (1273294, "IN"), ["beijing"] = (1816670, "CN"), ["tokyo"] = (1850147, "JP"), ["sydney"] = (2147714, "AU")
    };

    private static readonly Lazy<Dictionary<int, City>> CuratedIds =
        new(() => Popular.ToDictionary(city => CuratedPlaces[city.Key].Id));

    /// <summary>The 16 favourites.</summary>
    internal static IEnumerable<City> Popular => WorldClockWidget.Cities.Select(Curated);

    private static City Curated((string Key, string Tr, string En, string Ar, string Zone) city) =>
        new(city.Key, city.Tr, city.En, city.Ar, city.Zone, CuratedPlaces[city.Key].Country);

    /// <summary>The city for a saved key. Null when unknown.</summary>
    internal static City? Resolve(string? key)
    {
        if (key is null) return null;
        foreach (var city in WorldClockWidget.Cities)
            if (city.Key == key) return Curated(city);
        if (key.StartsWith("o|", StringComparison.Ordinal))
        {
            var part = key.Split('|');
            var zone = part.Length == 5 ? CurrentZones.GetValueOrDefault(part[1], part[1]) : "";   // the key keeps the real zone
            return part.Length == 5 && part[2].Length is 0 or 2 && part[4].Length is > 0 and <= 80 && part[3].Length <= 80
                && !part[3].Concat(part[4]).Any(char.IsControl) && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _)
                ? new City(key, part[4], part[4], part[4], zone, part[2], part[3], part[3]) : null;
        }
        if (!GeoKey.IsMatch(key)) return null;
        var id = int.Parse(key.AsSpan(1), CultureInfo.InvariantCulture);
        return Data.Value.ById.TryGetValue(id, out var place) ? ToCity(place) : null;
    }

    /// <summary>A place the online geocoder found: under its usual key when the built-in list has it, else saved whole.</summary>
    internal static City? FromOnline(CitySearch.OnlinePlace found)
    {
        if (Data.Value.ById.TryGetValue(found.Id, out var place))
            return CuratedIds.Value.TryGetValue(place.Id, out var favourite) ? favourite : ToCity(place);
        static string Clean(string text)
        {
            var clean = new string(text.Where(c => c != '|' && !char.IsControl(c)).ToArray()).Trim();
            return clean.Length > 80 ? clean[..80] : clean;
        }
        var code = found.CountryCode.Length == 2 ? found.CountryCode.ToUpperInvariant() : "";
        return Resolve($"o|{found.Zone}|{code}|{Clean(found.Region)}|{Clean(found.Name)}");
    }

    /// <summary>
    /// Cities for what was typed, in any accent or case, Latin or Arabic letters: names that start with it, then names with a word
    /// that does, then the cities of a matching region or country, then names that only contain it. Biggest first in each group.
    /// <c>Strong</c> says one of the first three groups had something.
    /// </summary>
    internal static (IReadOnlyList<City> Cities, bool Strong) Find(string? query, int limit = 8)
    {
        var typed = (query ?? "").Trim();
        if (typed.Length is < 2 or > 60 || limit < 1) return ([], false);
        var latin = Fold(typed);
        var plain = latin.Replace("'", "");
        var arabic = FoldArabic(typed);
        var (countries, named) = MatchingCountries(latin, arabic);
        var found = new List<(int Rank, int Order, City City)>();
        var places = Data.Value.All;
        for (var i = 0; i < places.Length; i++)
        {
            var place = places[i];
            var name = Math.Min(Math.Min(Score(place.AsciiFold, latin), Score(place.PlainFold, plain)), Score(place.ArabicFold, arabic));
            // A favourite also answers to its own names ("Londra", "نيويورك") and goes first in its group.
            var favourite = CuratedIds.Value.TryGetValue(place.Id, out var curated);
            if (favourite)
                name = Math.Min(name, Math.Min(Score(Fold(curated.En), latin), Math.Min(Score(Fold(curated.Tr), latin), Score(FoldArabic(curated.Ar), arabic))));
            // The whole name of a country ("Iraq") puts its cities beside the places spelled that way, biggest first.
            var rank = Rank(named.Contains(place.Country) ? 0 : name, name > 1 && (countries.Contains(place.Country)
                || Score(place.RegionFold, latin) <= 1 || Score(place.RegionArabicFold, arabic) <= 1));
            if (rank < 4) found.Add((rank, favourite ? -1 : i, favourite ? curated : ToCity(place)));
        }
        var best = found.OrderBy(match => match.Rank).ThenBy(match => match.Order).Take(limit).ToArray();
        return (best.Select(match => match.City).ToArray(), best.Length > 0 && best[0].Rank < 3);
    }

    internal static IReadOnlyList<City> Search(string? query, int limit = 8) => Find(query, limit).Cities;

    /// <summary>
    /// The city whose name was typed in full, or the first (favourites, then biggest) of the region or country whose name was;
    /// null for a part of a name. Case, accents and apostrophes do not count.
    /// </summary>
    internal static City? Named(string query)
    {
        static string Whole(string name) => Fold(name).Replace("'", "");
        var (latin, arabic) = (Whole(query.Trim()), FoldArabic(query.Trim()));
        var countries = MatchingCountries(Fold(query.Trim()), arabic).Named;
        foreach (var city in Find(query, int.MaxValue).Cities)
            if (countries.Contains(city.Country) || new[] { city.Tr, city.En, city.Ar, city.Region, city.RegionAr }
                    .Any(name => name.Length > 0 && (Whole(name) == latin || FoldArabic(name) == arabic)))
                return city;
        return null;
    }

    private static int Rank(int name, bool area) => name <= 1 ? name : area ? 2 : name == 2 ? 3 : 4;

    // Countries with a name that starts like what was typed (interface language, English, Arabic), and those typed in full.
    private static (HashSet<string> Starting, HashSet<string> Named) MatchingCountries(string latin, string arabic)
    {
        var language = UiText.Get("CultureName");
        HashSet<string> starting = [], named = [];
        foreach (var code in Data.Value.All.Select(place => place.Country).Distinct())
            foreach (var other in (string[])[language, "en", "ar"])
            {
                var name = CountryName(code, other);
                var (folded, foldedArabic) = (Fold(name), FoldArabic(name));
                if (Score(folded, latin) <= 1 || Score(foldedArabic, arabic) <= 1) starting.Add(code);
                if (folded == latin || foldedArabic == arabic) named.Add(code);
            }
        return (starting, named);
    }

    /// <summary>"Amarah, Maysan, Iraq": the name, region and country, in the interface language where the data has it.</summary>
    internal static string Describe(City city) => string.Join(", ", new[] { city.Name, Where(city) }.Where(part => part.Length > 0));

    /// <summary>"Maysan, Iraq": the region (unless it repeats the name) and the country.</summary>
    internal static string Where(City city)
    {
        var region = DesktopWidgets.Desk.L(city.Region, city.Region, city.RegionAr.Length > 0 ? city.RegionAr : city.Region);
        return string.Join(", ", new[] { region == city.Name ? "" : region, CountryName(city.Country, UiText.Get("CultureName")) }.Where(part => part.Length > 0));
    }

    /// <summary>The country's name in any language, from the ICU that Windows ships (.NET only gives the Windows display language).</summary>
    internal static string CountryName(string code, string language)
    {
        if (code.Length != 2) return "";
        lock (Countries)
        {
            if (Countries.TryGetValue((code, language), out var known)) return known;
            var buffer = new char[128];
            var status = 0;
            var length = uloc_getDisplayCountry("und_" + code, language, buffer, buffer.Length, ref status);
            return Countries[(code, language)] = status <= 0 && length > 0 && length < buffer.Length ? new string(buffer, 0, length) : code;
        }
    }

    [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int uloc_getDisplayCountry([MarshalAs(UnmanagedType.LPStr)] string locale, [MarshalAs(UnmanagedType.LPStr)] string displayLocale,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] country, int capacity, ref int status);

    /// <summary>The wall time in a zone at this moment (daylight saving included); null when Windows does not know the zone.</summary>
    internal static DateTime? TimeIn(string zone, DateTimeOffset now) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var info) ? TimeZoneInfo.ConvertTime(now, info).DateTime : null;

    /// <summary>"+2", "−3.5", "+2.75", "±0": the difference in hours between a zone and here.</summary>
    internal static string Offset(string zone, DateTimeOffset now, TimeZoneInfo? here = null)
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var info)) return "";
        var hours = (info.GetUtcOffset(now.UtcDateTime) - (here ?? TimeZoneInfo.Local).GetUtcOffset(now.UtcDateTime)).TotalHours;
        return hours == 0 ? "±0" : (hours > 0 ? "+" : "−") + Math.Abs(hours).ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>The chosen list after <paramref name="key"/> is picked: added (the last makes room) or taken off; never empty.</summary>
    internal static List<string> Toggle(IReadOnlyList<string> chosen, string key, int max)
    {
        var keys = chosen.ToList();
        if (keys.Remove(key)) return keys.Count > 0 ? keys : [key];
        if (keys.Count >= max) keys.RemoveRange(max - 1, keys.Count - max + 1);
        keys.Add(key);
        return keys;
    }

    /// <summary>The chosen list with <paramref name="key"/> one place up (-1) or down (+1).</summary>
    internal static List<string> Move(IReadOnlyList<string> chosen, string key, int step)
    {
        var keys = chosen.ToList();
        var at = keys.IndexOf(key);
        if (at >= 0 && at + step >= 0 && at + step < keys.Count) (keys[at], keys[at + step]) = (keys[at + step], keys[at]);
        return keys;
    }

    /// <summary>0: a name starts with it. 1: a word in it does. 2: it appears inside. 3: not at all.</summary>
    private static int Score(string name, string wanted)
    {
        var at = name.Length == 0 || wanted.Length == 0 ? -1 : name.IndexOf(wanted, StringComparison.Ordinal);
        if (at < 0) return 3;
        if (at == 0) return 0;
        return name[at - 1] is ' ' or '-' or '\'' ? 1 : 2;
    }

    private static City ToCity(Place place) => new("g" + place.Id.ToString(CultureInfo.InvariantCulture), place.Name, place.Name,
        place.Arabic.Length > 0 ? place.Arabic : place.Name, place.Zone, place.Country, place.Region, place.RegionArabic);

    /// <summary>Lower case without accents, hyphens as spaces, one kind of apostrophe: "São Paulo" and "sao paulo" are the same word.</summary>
    internal static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            result.Append(c switch { 'ı' or 'İ' => 'i', 'ß' => 's', 'ø' or 'Ø' => 'o', 'đ' or 'Đ' => 'd', 'ł' or 'Ł' => 'l', '-' => ' ', '’' or '‘' or 'ʼ' or 'ʻ' or '`' => '\'', _ => char.ToLowerInvariant(c) });
        }
        return result.ToString();
    }

    // Arabic as people type it: hamza forms, diacritics and digits as in the Start menu, ة/ه and ى/ي taken as one letter, and
    // the article "ال" optional (the data writes both "البصرة" and "بصرة").
    private static string FoldArabic(string text) =>
        Article.Replace(StartMenuWindow.SearchForm(text).ToLowerInvariant().Replace('ة', 'ه').Replace('ى', 'ي'), "$1");

    private static Stream OpenData() =>
        typeof(WorldCities).Assembly.GetManifestResourceStream("world-cities.tsv.gz")
        ?? throw new InvalidOperationException("The city list is missing from the application.");

    private static (Place[] All, Dictionary<int, Place> ById) Load(Stream compressed)
    {
        var places = new List<Place>(35000);
        using var reader = new StreamReader(new GZipStream(compressed, CompressionMode.Decompress), Encoding.UTF8);
        var regions = new Dictionary<(string, string), (string Name, string Arabic, string Fold, string ArabicFold)>();   // one copy per region, not per city
        for (var line = reader.ReadLine(); line is not null; line = reader.ReadLine())
        {
            var f = line.Split('\t');
            if (f.Length < 9 || !int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || f[1].Length == 0 || f[4].Length == 0) continue;
            if (!regions.TryGetValue((f[7], f[8]), out var region)) regions[(f[7], f[8])] = region = (f[7], f[8], Fold(f[7]), FoldArabic(f[8]));
            // The list's ASCII names spell "Köln" as "Koeln" and "Üsküdar" as "UEskuedar", so the real name is matched too (without apostrophes: "Xian").
            var (ascii, plain) = (Fold(f[2]), Fold(f[1]).Replace("'", ""));
            places.Add(new Place(id, f[1], f[3], CurrentZones.GetValueOrDefault(f[4], f[4]), f[6], region.Name, region.Arabic, ascii, plain == ascii ? ascii : plain, FoldArabic(f[6]), region.Fold, region.ArabicFold));
        }
        var all = places.ToArray();
        return (all, all.GroupBy(place => place.Id).ToDictionary(group => group.Key, group => group.First()));
    }
}
