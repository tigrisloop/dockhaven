using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;
using Xunit;

namespace Dockhaven.Tests;

public sealed class PublicHolidaysTests : IDisposable
{
    /// <summary>The shape nagerholidays.com answers with (v4), with one regional, one non-public and one broken entry added.</summary>
    private const string Answer = """
        [{"date":"2026-01-06","name":"Army Day","countryCode":"IQ","nationalHoliday":true,"subdivisionCodes":null,"holidayTypes":["Public"]},
         {"date":"2026-03-08","name":"Regional Day","countryCode":"IQ","nationalHoliday":false,"subdivisionCodes":["IQ-BG"],"holidayTypes":["Public"]},
         {"date":"2026-04-09","name":"Bank Only","countryCode":"IQ","nationalHoliday":true,"holidayTypes":["Bank"]},
         {"date":"2025-05-01","name":"Other Year","nationalHoliday":true,"holidayTypes":["Public"]},
         {"date":"01/05/2026","name":"Bad Date","nationalHoliday":true,"holidayTypes":["Public"]},
         {"date":"2026-10-03","name":"  ","nationalHoliday":true,"holidayTypes":["Public"]},
         {"date":"2026-12-25","name":"Christmas Day","nationalHoliday":true,"holidayTypes":["Public","Bank"]},
         {"date":"2026-12-25","name":"Second Name","nationalHoliday":true,"holidayTypes":["Public"]}]
        """;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-holidays-");
    private readonly List<string> _asked = [];
    private DateTime _now = new(2026, 6, 1, 12, 0, 0);
    private Func<HttpResponseMessage> _reply = () => Ok(Answer);

    public void Dispose() => _folder.Delete(true);

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(answer(request));
    }

    private PublicHolidays Service() => new(_folder.FullName, new HttpClient(new Handler(request =>
    {
        _asked.Add(request.Method + " " + request.RequestUri + (request.Content is null ? "" : " with a body"));
        return _reply();
    })), () => _now);

    private static IReadOnlyDictionary<DateOnly, string> Year(PublicHolidays service, string? country = "IQ", int year = 2026) =>
        service.Between(country, new DateOnly(year, 1, 1), new DateOnly(year + 1, 1, 1));

    [Fact]
    public void OnlyNationwidePublicHolidaysOfThatYearAreRead()
    {
        var days = PublicHolidays.Parse(Answer, 2026)!;
        Assert.Equal(["2026-01-06 Army Day", "2026-12-25 Christmas Day", "2026-12-25 Second Name"],
            days.Select(d => d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + d.Name));
    }

    [Theory]
    [InlineData("<html>sign in to the network</html>")]
    [InlineData("""{"error":"no"}""")]
    [InlineData("""[1,2,3]""")]
    [InlineData("""[{"day":"2026-01-01"}]""")]
    [InlineData("")]
    public void AnAnswerOfAnotherShapeIsNotAList(string body) => Assert.Null(PublicHolidays.Parse(body, 2026));

    [Fact]
    public void AnEmptyListIsAList() => Assert.Empty(PublicHolidays.Parse("[]", 2026)!);

    [Fact]
    public async Task OnlyTheCountryAndTheYearAreSent()
    {
        Assert.True(await Service().RefreshAsync("iq", [2026]));
        Assert.Equal(["GET https://nagerholidays.com/api/v4/Holidays/IQ/2026"], _asked);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("I")]
    [InlineData("IRQ")]
    [InlineData("1Q")]
    [InlineData("../x")]
    public async Task WithoutACountryNothingIsAskedOrShown(string? country)
    {
        var service = Service();
        Assert.False(await service.RefreshAsync(country, [2026]));
        Assert.Empty(Year(service, country));
        Assert.Empty(_asked);
        Assert.Empty(_folder.GetFiles());
    }

    [Fact]
    public async Task AYearIsFetchedOnceAndShownOfflineFromTheCache()
    {
        var service = Service();
        Assert.True(await service.RefreshAsync("IQ", [2026, 2026]));
        Assert.False(await service.RefreshAsync("IQ", [2026]));
        Assert.Single(_asked);
        Assert.Equal("Christmas Day, Second Name", Year(service)[new DateOnly(2026, 12, 25)]);

        // Started again, without a network.
        _reply = () => throw new HttpRequestException("offline");
        var later = Service();
        Assert.Equal("Army Day", Year(later)[new DateOnly(2026, 1, 6)]);
        Assert.False(await later.RefreshAsync("IQ", [2026]));
        Assert.Single(_asked);
    }

    [Fact]
    public async Task TheRangeEndsBeforeItsLastDay()
    {
        var service = Service();
        await service.RefreshAsync("IQ", [2026]);
        Assert.Empty(service.Between("IQ", new DateOnly(2026, 1, 7), new DateOnly(2026, 12, 25)));
        Assert.Single(service.Between("IQ", new DateOnly(2026, 1, 6), new DateOnly(2026, 1, 7)));
    }

    [Fact]
    public async Task InANewCalendarYearTheListIsFetchedAgainAndTheOldOneStaysWhenThatFails()
    {
        await Service().RefreshAsync("IQ", [2026]);
        _now = new DateTime(2027, 1, 2);
        _reply = () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        var service = Service();
        Assert.False(await service.RefreshAsync("IQ", [2026]));
        Assert.Equal(2, _asked.Count);
        Assert.Equal("Army Day", Year(service)[new DateOnly(2026, 1, 6)]);
    }

    [Fact]
    public async Task AFailedFetchWaitsAnHour()
    {
        _reply = () => Ok("<html>portal</html>");
        var service = Service();
        Assert.False(await service.RefreshAsync("IQ", [2026]));
        _now = _now.AddMinutes(59);
        Assert.False(await service.RefreshAsync("IQ", [2026]));
        Assert.Single(_asked);
        Assert.Empty(_folder.GetFiles());

        _reply = () => Ok(Answer);
        _now = _now.AddMinutes(2);
        Assert.True(await service.RefreshAsync("IQ", [2026]));
        Assert.Equal(2, _asked.Count);
    }

    /// <summary>The service answers 204 for a country it has no list for (seen for AQ); a 404 means the same.</summary>
    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ACountryWithoutAListIsAskedForAgainOnlyADayLater(HttpStatusCode status)
    {
        _reply = () => new HttpResponseMessage(status);
        var service = Service();
        Assert.False(await service.RefreshAsync("AQ", [2026]));
        _now = _now.AddHours(23);
        Assert.False(await service.RefreshAsync("AQ", [2026]));
        Assert.Single(_asked);
        Assert.Empty(_folder.GetFiles());

        _now = _now.AddHours(2);
        await service.RefreshAsync("AQ", [2026]);
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public async Task AnAnswerThatIsTooLargeIsRefused()
    {
        _reply = () => Ok("[" + new string(' ', PublicHolidays.MaxBytes) + "]");
        var service = Service();
        Assert.False(await service.RefreshAsync("IQ", [2026]));
        Assert.Empty(_folder.GetFiles());
    }

    [Fact]
    public async Task ADamagedCacheIsFetchedAgain()
    {
        await Service().RefreshAsync("IQ", [2026]);
        foreach (var file in _folder.GetFiles()) File.WriteAllText(file.FullName, "{ broken");
        var service = Service();
        Assert.Empty(Year(service));
        Assert.True(await service.RefreshAsync("IQ", [2026]));
        Assert.NotEmpty(Year(service));
    }

    [Fact]
    public void TheCountryListComesFromWindows()
    {
        var countries = PublicHolidays.Countries();
        Assert.All(new[] { "IQ", "TR", "DE", "US" }, code => Assert.Contains(countries, c => c.Code == code));
        Assert.Equal(countries.Count, countries.Select(c => c.Code).Distinct().Count());
        Assert.All(countries, c => Assert.Equal(c.Code, PublicHolidays.Code(c.Code)));
        Assert.All(countries, c => Assert.NotEmpty(c.Name));
    }

    [Fact]
    public void ANewCountryIsAChangeThatIsSaved()
    {
        var none = WidgetSettings.Default;
        Assert.Null(none.HolidayCountry);
        Assert.NotEqual(none, none with { HolidayCountry = "IQ" });
        var path = Path.Combine(_folder.FullName, "feature-settings.json");
        var store = new DockSettingsStore(path);
        Assert.Null(store.Save(new DockSettings(Widgets: none with { HolidayCountry = "IQ" })));
        Assert.Equal("IQ", store.Load().Settings.WidgetOptions.HolidayCountry);
    }

    /// <summary>A restored backup never switches on something that sends data: the country stays as this PC has it.</summary>
    [Fact]
    public void ARestoreNeverSetsTheCountry()
    {
        string Pc(string name, string? country)
        {
            var folder = _folder.CreateSubdirectory(name).FullName;
            Assert.Null(new DockSettingsStore(Path.Combine(folder, "feature-settings.json"))
                .Save(new DockSettings(Widgets: WidgetSettings.Default with { HolidayCountry = country })));
            return folder;
        }
        string? Country(string folder) => new DockSettingsStore(Path.Combine(folder, "feature-settings.json")).Load().Settings.WidgetOptions.HolidayCountry;

        var zip = Path.Combine(_folder.FullName, "backup.zip");
        SettingsBackup.Export(Pc("source", "IQ"), zip);

        var off = Pc("off", null);
        SettingsBackup.Import(off, zip);
        Assert.Null(Country(off));

        var own = Pc("own", "TR");
        SettingsBackup.Import(own, zip);
        Assert.Equal("TR", Country(own));
    }
}
