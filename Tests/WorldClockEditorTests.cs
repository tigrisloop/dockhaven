using System.Net.Http;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The world clock's search: any place by city, region or country, correct zones, and the online fallback (faked here).</summary>
[Collection("UiText")]
public class WorldClockEditorTests : IDisposable
{
    private readonly AppLanguage _before = UiText.Current.Language;
    public WorldClockEditorTests()
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;   // so the language files load without an Application
        UiText.Current.SetLanguage(AppLanguage.English);
    }
    public void Dispose() => UiText.Current.SetLanguage(_before);

    [Fact]
    public void ACountryOrRegionNameListsItsCities()
    {
        Assert.Equal("g98182", WorldCities.Search("Iraq", 10)[0].Key);   // the capital first, not a town spelled "Iraq..."
        Assert.All(WorldCities.Search("العراق", 10), city => Assert.Equal("IQ", city.Country));
        Assert.Contains(WorldCities.Search("Maysan", 10), city => city.Key == "g99608");
        Assert.Contains(WorldCities.Search("ميسان", 10), city => city.Key == "g99608");
        Assert.Contains(WorldCities.Search("العراق", 30), city => city.Key == "g98182");
    }

    [Theory] // the favourites have their own keys, but a region or country finds them too, once
    [InlineData("California", "losangeles")]
    [InlineData("England", "london")]
    [InlineData("New York", "newyork")]
    [InlineData("Japan", "tokyo")]
    [InlineData("United Arab", "dubai")]
    public void FavouritesAreFoundByAreaAndShownOnce(string query, string key) =>
        Assert.Single(WorldCities.Search(query, 30), city => city.Key == key);

    [Fact]
    public void EveryFavouriteNumberIsInTheBuiltInList()
    {
        foreach (var city in WorldCities.Popular)
        {
            var found = WorldCities.Search(city.En, 30);
            Assert.Single(found, match => match.Key == city.Key);
            // no "g" twin of the same place next to it
            Assert.DoesNotContain(found, match => match.Key.StartsWith('g') && match.Country == city.Country && match.En == city.En);
        }
        Assert.DoesNotContain(WorldCities.Search("New York", 30), city => city.En == "New York City");
    }

    [Fact]
    public void EveryStartOfAnArabicNameFindsIt()
    {
        foreach (var (name, key) in new[] { ("العراق", "g98182"), ("البصرة", "g99532") })
            for (var length = 4; length <= name.Length; length++)   // "ال" and two letters on: less says too little
                Assert.True(WorldCities.Search(name[..length], 40).Any(city => city.Key == key), name[..length]);
    }

    [Theory]
    [InlineData(AppLanguage.Turkish, "Mısır", "EG")]
    [InlineData(AppLanguage.Turkish, "misir", "EG")]
    [InlineData(AppLanguage.Turkish, "Türkiye", "TR")]
    [InlineData(AppLanguage.English, "turkiye", "TR")]
    [InlineData(AppLanguage.English, "مصر", "EG")]
    public void CountryNamesInTheUsersLanguageWork(AppLanguage language, string query, string country)
    {
        UiText.Current.SetLanguage(language);
        Assert.Contains(WorldCities.Search(query, 10), city => city.Country == country);
    }

    [Fact]
    public void TheCountryAndRegionAreShownInTheInterfaceLanguage()
    {
        Assert.EndsWith(", Maysan, Iraq", WorldCities.Describe(WorldCities.Resolve("g99608")!.Value));
        UiText.Current.SetLanguage(AppLanguage.Arabic);
        Assert.Contains("العراق", WorldCities.Describe(WorldCities.Resolve("g99608")!.Value));
    }

    [Theory] // the list's ASCII column says "Koeln", "UEskuedar", "GJong GJa"; people type the real name, or it without accents and signs
    [InlineData("Köln", "g2886242")]
    [InlineData("koln", "g2886242")]
    [InlineData("Koeln", "g2886242")]
    [InlineData("Üsküdar", "g738329")]
    [InlineData("uskudar", "g738329")]
    [InlineData("Zurich", "g2657896")]
    [InlineData("Xian", "g1790630")]
    [InlineData("Xi’an", "g1790630")]
    [InlineData("Taif", "g107968")]
    [InlineData("al amarah", "g99608")]
    [InlineData("Saint Denis", "g935264")]
    [InlineData("port au prince", "g3718426")]
    [InlineData("L’Aquila", "g3175121")]
    [InlineData("aquila", "g3175121")]
    public void SpellingSignsDoNotMatter(string query, string key) =>
        Assert.Contains(WorldCities.Search(query, 5), city => city.Key == key);

    [Theory]
    [InlineData("guinea bissau", "GW")]
    [InlineData("Cote d'Ivoire", "CI")]
    public void SignsInCountryNamesDoNotMatter(string query, string country) =>
        Assert.Contains(WorldCities.Search(query, 5), city => city.Country == country);

    [Fact]
    public void EveryPlaceInTheListHasATimeZoneThisWindowsKnows()
    {
        using var data = new System.IO.StreamReader(new System.IO.Compression.GZipStream(
            typeof(WorldCities).Assembly.GetManifestResourceStream("world-cities.tsv.gz")!, System.IO.Compression.CompressionMode.Decompress));
        var ids = data.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('\t')).GroupBy(f => f[4]).Select(zone => "g" + zone.First()[0]);
        Assert.Equal([], ids.Where(id => WorldCities.TimeIn(WorldCities.Resolve(id)!.Value.Zone, DateTimeOffset.UtcNow) is null));
    }

    [Theory] // Windows does not know the zone or has its old rules; the hours are from IANA 2026f
    [InlineData("America/Ciudad_Juarez", -7, -6)]
    [InlineData("America/Ojinaga", -6, -5)]
    [InlineData("America/Chihuahua", -6, -6)]
    [InlineData("America/Coyhaique", -3, -3)]
    [InlineData("America/Scoresbysund", -2, -1)]
    [InlineData("America/Vancouver", -7, -7)]
    [InlineData("America/Edmonton", -6, -6)]
    [InlineData("America/Yellowknife", -6, -6)]
    [InlineData("America/Inuvik", -6, -6)]
    [InlineData("America/Winnipeg", -5, -5)]
    [InlineData("America/Rainy_River", -5, -5)]
    [InlineData("Africa/Casablanca", 0, 0)]
    [InlineData("Africa/El_Aaiun", 0, 0)]
    [InlineData("Asia/Almaty", 5, 5)]
    [InlineData("Asia/Qostanay", 5, 5)]
    [InlineData("Asia/Urumqi", 6, 6)]
    [InlineData("Asia/Kashgar", 6, 6)]
    public void ZonesWindowsHasWrongAreCorrected(string zone, int winter, int summer)
    {
        var place = WorldCities.Resolve($"o|{zone}|||Somewhere")!.Value;
        Assert.Contains(zone, place.Key);
        foreach (var (now, hours) in new[] { (new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero), winter), (new DateTimeOffset(2027, 7, 15, 12, 0, 0, TimeSpan.Zero), summer) })
            Assert.Equal(now.DateTime.AddHours(hours), WorldCities.TimeIn(place.Zone, now));
    }

    [Fact]
    public void SavedCitiesThatNoLongerResolveTakeNoPlaceInTheList()
    {
        Assert.Equal(["london", "g99608"], WorldClockWidget.Chosen(WidgetSettings.Default with { WorldClocks = ["garbage", "london", "g99608"] }));
        Assert.Equal(WorldClockWidget.Defaults, WorldClockWidget.Chosen(WidgetSettings.Default with { WorldClocks = ["garbage"] }));
        Assert.Equal(WorldClockWidget.Defaults, WorldClockWidget.Chosen(WidgetSettings.Default with { WorldClocks = null }));
    }

    [Theory] // fixed "here" (UTC) so the answers do not depend on the PC
    [InlineData("Europe/London", 1, "±0")]
    [InlineData("Europe/London", 7, "+1")]
    [InlineData("America/New_York", 1, "−5")]
    [InlineData("America/New_York", 7, "−4")]
    [InlineData("Australia/Sydney", 1, "+11")]
    [InlineData("Australia/Sydney", 7, "+10")]
    [InlineData("Asia/Kolkata", 1, "+5.5")]
    [InlineData("Asia/Kathmandu", 7, "+5.75")]
    public void DaylightSavingAndOddOffsetsAreRight(string zone, int month, string offset)
    {
        var now = new DateTimeOffset(2026, month, 15, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(offset, WorldCities.Offset(zone, now, TimeZoneInfo.Utc));
        var hours = offset == "±0" ? 0 : double.Parse(offset.Replace('−', '-'), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(now.DateTime.AddHours(hours), WorldCities.TimeIn(zone, now));
    }

    [Fact]
    public void OnlinePlacesAreSavedWholeAndOddAnswersAreRefused()
    {
        var places = CitySearch.ParsePlaces("""
            {"results":[{"id":1,"name":"Little|Village","admin1":"Maysan","country_code":"iq","timezone":"Asia/Baghdad"},
                        {"id":2,"name":"No zone"},{"name":"Bad zone","timezone":"Mars/Base"},{"id":98182,"name":"Baghdad","timezone":"Asia/Baghdad"}]}
            """);
        Assert.Equal(3, places.Count);
        var village = WorldCities.FromOnline(places[0])!.Value;
        Assert.Equal("o|Asia/Baghdad|IQ|Maysan|LittleVillage", village.Key);
        Assert.Equal(village, WorldCities.Resolve(village.Key));
        Assert.Equal("LittleVillage, Maysan, Iraq", WorldCities.Describe(village));
        Assert.Null(WorldCities.FromOnline(places[1]));
        Assert.Equal("g98182", WorldCities.FromOnline(places[2])!.Value.Key);   // a listed city keeps its usual key
        Assert.Empty(CitySearch.ParsePlaces("{}"));
        foreach (var bad in new[] { "o|", "o|Asia/Baghdad|IQ|x", "o|Asia/Baghdad|IRQ|x|y", "o|Mars/Base|IQ||y", "o|Asia/Baghdad|IQ||", "o|Asia/Baghdad|IQ||a|b" })
            Assert.Null(WorldCities.Resolve(bad));
    }

    [Fact]
    public void EveryKindOfKeyComesBackFromTheSettingsFiles()
    {
        var keys = new[] { "london", "g99608", "o|Asia/Baghdad|IQ|Maysan|Village", "garbage" };
        var json = System.Text.Json.JsonSerializer.Serialize(WidgetSettings.Default with { WorldClocks = keys });
        Assert.Equal(keys, System.Text.Json.JsonSerializer.Deserialize<WidgetSettings>(json)!.WorldClocks);

        var before = TimeFormat.ClockCity;
        try
        {
            foreach (var key in keys[..3])
            {
                TimeFormat.ClockCity = key;
                Assert.Equal(key, TimeFormat.ClockCity);
            }
            TimeFormat.ClockCity = keys[3];
            Assert.Equal("london", TimeFormat.ClockCity);
        }
        finally { TimeFormat.ClockCity = before; }
    }

    [Fact]
    public void TheListAddsRemovesMovesAndNeverEmpties()
    {
        Assert.Equal(["a", "b"], WorldCities.Toggle(["a"], "b", 3));
        Assert.Equal(["a", "b", "d"], WorldCities.Toggle(["a", "b", "c"], "d", 3));
        Assert.Equal(["a"], WorldCities.Toggle(["a", "b"], "b", 3));
        Assert.Equal(["a"], WorldCities.Toggle(["a"], "a", 3));
        Assert.Equal(["b", "a"], WorldCities.Move(["a", "b"], "b", -1));
        Assert.Equal(["a", "b"], WorldCities.Move(["a", "b"], "a", -1));
        Assert.Equal(["a", "b"], WorldCities.Move(["a", "b"], "b", 1));
    }

    [Fact]
    public void OnlineIsAskedOnlyWhenTheListHasNoGoodMatchOrTheUserAsks() => Sta.Run(() =>
    {

        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var asked = new List<string>();
        var chosen = new List<string> { "london" };
        var editor = new WorldCityEditor(() => chosen, keys => chosen = keys, 3)
        {
            Online = (query, _, _) =>
            {
                asked.Add(query);
                return query == "offline please"
                    ? throw new HttpRequestException("no network")
                    : Task.FromResult<List<CitySearch.OnlinePlace>>([new(1, "Qalat Salih Village", "Maysan", "IQ", "Asia/Baghdad")]);
            }
        };

        Type("Baghdad");
        Assert.Empty(asked);
        var online = Results().OfType<Button>().Last();
        Assert.Equal(UiText.Get("WorldClockSearchOnline"), System.Windows.Automation.AutomationProperties.GetName(online));
        Press(online);
        Pump(() => Results().OfType<Button>().Any(b => Name(b).StartsWith("Qalat", StringComparison.Ordinal)));
        Assert.Equal(["Baghdad"], asked);

        Type("qzxwvv");
        Assert.Equal(["Baghdad", "qzxwvv"], asked);
        Press(Results().OfType<Button>().First());
        Assert.Equal(["london", "o|Asia/Baghdad|IQ|Maysan|Qalat Salih Village"], chosen);

        // Enter right after retyping must not click a row that answers the old text.
        Type("London");
        editor.SearchBox.Text = "Rome";
        var before = chosen.ToList();
        var enter = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, new FakeSource(), 0, System.Windows.Input.Key.Enter)
        { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
        editor.SearchBox.RaiseEvent(enter);
        Assert.False(enter.Handled);
        Assert.Equal(before, chosen);

        Type("offline please");
        Assert.Equal(UiText.Get("WorldClockOffline"), Status());

        // An answer for what was typed before is dropped once the text changes.
        editor.SearchBox.Text = "qzxwvv";
        var stale = editor.SearchAsync("qzxwvv");
        editor.SearchBox.Text = "";
        Pump(() => stale.IsCompleted);
        Assert.Empty(Results());

        void Type(string text)
        {
            editor.SearchBox.Text = text;
            var task = editor.SearchAsync(text);
            Pump(() => task.IsCompleted);
        }
        List<object> Results() => [.. ((StackPanel)((ScrollViewer)editor.Children[2]).Content).Children.Cast<object>()];
        string Status() => ((TextBlock)editor.Children[1]).Text;
        static string Name(Button b) => System.Windows.Automation.AutomationProperties.GetName(b);
        static void Press(Button b) => b.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
    });

    private sealed class FakeSource : System.Windows.PresentationSource
    {
        public override System.Windows.Media.Visual RootVisual { get; set; } = null!;
        public override bool IsDisposed => false;
        protected override System.Windows.Media.CompositionTarget GetCompositionTargetCore() => null!;
    }

    private static void Pump(Func<bool> done)
    {
        for (var end = DateTime.UtcNow.AddSeconds(20); !done() && DateTime.UtcNow < end; Thread.Sleep(10))
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.True(done());
    }
}
