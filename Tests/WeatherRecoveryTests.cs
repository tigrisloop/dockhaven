using System.Net;
using System.Net.Http;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Tests;

[Collection("UiText")] // the cache key holds the language
public class WeatherRecoveryTests
{
    private static WeatherReport Report(string city) => new(city, 22, 0, true, 16, 24, [], [], DateTime.Now);

    [Fact]
    public async Task PrimaryPrecedesFallbackAndMalformedForecastCanRecover()
    {
        var calls = new List<string>();
        var service = new WeatherService(
            (city, _) => Task.FromResult((city, 0d, 0d, city)),
            (place, _) => { calls.Add("primary"); return Task.FromResult(Report(place.Name) with { Temperature = double.NaN }); },
            (place, _) => { calls.Add("backup"); return Task.FromResult(Report(place.Name)); });
        Assert.Equal("العمارة", (await service.FetchAsync("العمارة", CancellationToken.None)).City);
        Assert.Equal(["primary", "backup"], calls);
    }

    [Fact]
    public async Task CachedCoordinatesWorkWhenGeocodingGoesOffline()
    {
        var geocodes = 0;
        bool offline = false;
        var service = new WeatherService(
            (city, _) =>
            {
                geocodes++;
                return offline ? Task.FromException<(string, double, double, string)>(new HttpRequestException()) :
                    Task.FromResult((city, 1d, 2d, city));
            },
            (place, _) => offline ? Task.FromException<WeatherReport>(new HttpRequestException()) : Task.FromResult(Report(place.Name)),
            (place, _) => Task.FromResult(Report(place.Name) with { Temperature = 24 }));
        await service.FetchAsync("Baghdad", CancellationToken.None);
        await service.FetchAsync("Istanbul", CancellationToken.None);
        offline = true;
        var cached = await service.FetchAsync(" baghdad ", CancellationToken.None);
        Assert.Equal(24, cached.Temperature);
        Assert.Equal(2, geocodes);
    }

    [Fact]
    public async Task BothProvidersFailAndTheRefreshRetainsTheLastGoodForecast()
    {
        bool offline = false;
        Task<WeatherReport> Forecast((string Query, double Lat, double Lon, string Name) place, CancellationToken _) =>
            offline ? Task.FromException<WeatherReport>(new HttpRequestException()) : Task.FromResult(Report(place.Name));
        var refresh = new WeatherRefresh(new WeatherService(
            (city, _) => Task.FromResult((city, 1d, 2d, city)), Forecast, Forecast));
        refresh.SetCity("Baghdad");
        refresh.Start();
        try
        {
            var good = refresh.Report;
            Assert.NotNull(good);
            offline = true;
            await refresh.RefreshAsync();
            Assert.Same(good, refresh.Report);
            Assert.True(refresh.Stale);
            offline = false;
            await refresh.RefreshAsync();
            Assert.False(refresh.Stale);
            Assert.NotSame(good, refresh.Report);
            refresh.SetCity("Tokyo");
            Assert.Equal("Tokyo", refresh.Report?.City);
        }
        finally { refresh.Stop(); }
    }

    [Fact]
    public async Task CancellationStopsProviderFallback()
    {
        using var stop = new CancellationTokenSource();
        var fallback = false;
        var service = new WeatherService(
            (city, _) => Task.FromResult((city, 0d, 0d, city)),
            (_, token) => { stop.Cancel(); return Task.FromCanceled<WeatherReport>(token); },
            (place, _) => { fallback = true; return Task.FromResult(Report(place.Name)); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.FetchAsync("Cairo", stop.Token));
        Assert.False(fallback);
    }

    [Fact]
    public void RetryGrowsToFiveMinutesAndHonorsTheServerDelay()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), WeatherRefresh.RetryDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(10), WeatherRefresh.RetryDelay(2));
        Assert.Equal(TimeSpan.FromMinutes(5), WeatherRefresh.RetryDelay(12));
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(8));
        var error = Assert.Throws<WeatherRateLimitException>(() => WeatherService.EnsureSuccess(response));
        Assert.Equal(TimeSpan.FromMinutes(8), WeatherRefresh.RetryDelay(1, error.Delay));
    }
}

public class MetNorwayMalformedTests
{
    private const string NullTime = """{ "properties": { "timeseries": [ { "time": null, "data": {} } ] } }""";

    private static System.Text.Json.JsonElement Root(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;

    [Fact]
    public void NullOrMissingTimestampIsAFormatException()
    {
        Assert.Throws<FormatException>(() => MetNorwayClient.Parse("City", Root(NullTime)));
        Assert.Throws<FormatException>(() => MetNorwayClient.Parse("City", Root("""{ "properties": { "timeseries": [ { "data": {} } ] } }""")));
        Assert.Throws<FormatException>(() => MetNorwayClient.Parse("City", Root("""{ "properties": { "timeseries": [ { "time": "", "data": {} } ] } }""")));
        Assert.True(WeatherService.IsProviderFailure(new FormatException()));
    }

    [Fact]
    public async Task MalformedBackupAfterPrimaryFailureEndsAsAProviderFailureNotACrash()
    {
        var service = new WeatherService(
            (city, _) => Task.FromResult((city, 1d, 2d, city)),
            (_, _) => Task.FromException<WeatherReport>(new HttpRequestException()),
            (place, _) => Task.FromResult(MetNorwayClient.Parse(place.Name, Root(NullTime))));
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => service.FetchAsync("Baghdad", CancellationToken.None));
        Assert.True(WeatherService.IsProviderFailure(failure), failure.GetType().Name);

        // The refresh loop keeps its retry schedule instead of throwing out of a timer tick.
        var refresh = new WeatherRefresh(service);
        refresh.SetCity("Baghdad");
        refresh.Start();
        try
        {
            await refresh.RefreshAsync();
            Assert.Equal("WxUnavailable", refresh.ErrorKey);
        }
        finally { refresh.Stop(); }
    }
}
