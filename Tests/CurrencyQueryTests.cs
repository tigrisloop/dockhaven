using System.Globalization;
using System.IO;
using System.Net.Http;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>"100 usd to iqd" with the table of <see cref="DailyRatesTests.Reply"/>: 1 EUR = 1.0688 USD = 1618.06 IQD = 170.5 JPY = 55.102 TRY.</summary>
[Collection("UiText")]
public sealed class CurrencyQueryTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "dh-rates-" + Guid.NewGuid().ToString("N") + ".json");
    private DateTime _now = new(2026, 12, 25, 8, 0, 0, DateTimeKind.Utc);
    private int _asked;
    private bool _down;

    public CurrencyQueryTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => File.Delete(_file);

    private DailyRates Rates() => new(() =>
    {
        _asked++;
        return _down ? throw new HttpRequestException("offline") : Task.FromResult(DailyRatesTests.Reply);
    }, () => _now, _file);

    private async Task<DailyRates> Fetched()
    {
        var rates = Rates();
        await rates.Refresh();
        return rates;
    }

    private static CalcAnswer? Ask(string text, DailyRates rates, string? own = null, string region = "IQD") =>
        CurrencyQuery.Answer(text, rates, CurrencyRates.ParseCustom(own), region);

    [Theory]
    [InlineData("100 usd to iqd", "151,390 IQD")]
    [InlineData("100USD in IQD", "151,390 IQD")]
    [InlineData("$100 to iqd", "151,390 IQD")]
    [InlineData("100$ = iqd", "151,390 IQD")]
    [InlineData("100 dollars to iqd", "151,390 IQD")]
    [InlineData("١٠٠ usd to iqd", "151,390 IQD")]
    [InlineData("۱۰۰ usd to iqd", "151,390 IQD")]
    [InlineData("1,000 usd to iqd", "1,513,903 IQD")]
    [InlineData("1,5 usd to iqd", "2,271 IQD")]
    [InlineData("usd to iqd", "1,514 IQD")]
    [InlineData("€50 → usd", "53.44 USD")]
    [InlineData("100 usd", "151,390 IQD")]            // without a second currency: the region's
    [InlineData("100 try to jpy", "309 JPY")]
    public async Task Converts(string text, string expected)
    {
        var answer = Ask(text, await Fetched())!;
        Assert.Equal(expected, answer.Value);
        Assert.Equal(expected[..expected.IndexOf(' ')].Replace(",", ""), answer.Copy);
        Assert.Null(answer.Pending);
    }

    [Theory]
    [InlineData("usd")]
    [InlineData("try")]
    [InlineData("to try")]
    [InlineData("100")]
    [InlineData("100 usd to usd")]
    [InlineData("100 xyz to usd")]
    [InlineData("100 usd to apples")]
    [InlineData("5 miles to km")]
    [InlineData("2+2")]
    [InlineData("open calculator")]
    [InlineData("5 kgs")]                            // kilograms, not the som of Kyrgyzstan
    [InlineData("1 cup")]                            // a measure, not the peso of Cuba
    [InlineData("10 top")]                           // "10 top songs" on the way
    [InlineData("5 all")]
    [InlineData("8 php")]
    [InlineData("2 zar")]                            // Turkish: two dice
    [InlineData("3 yer")]                            // Turkish: three places
    public void WhatIsNoCurrencyAsksForNothing(string text)
    {
        Assert.Null(Ask(text, Rates()));
        Assert.Equal(0, _asked);
    }

    [Theory]
    [InlineData("10 top")]
    [InlineData("5 mad")]
    [InlineData("2 sol")]
    [InlineData("3 cmd")]
    public async Task AnOrdinaryWordIsNoMoneyEvenWhenTheTableHasItsCode(string text)
    {
        var table = "[" + string.Join(',', new[] { "USD", "IQD", "TOP", "MAD", "SOL", "CMD" }.Select(code =>
            $$"""{"date":"2026-12-23","base":"EUR","quote":"{{code}}","rate":2}""")) + "]";
        var rates = new DailyRates(() => Task.FromResult(table), () => _now, _file);
        await rates.Refresh();

        Assert.Null(Ask(text, rates));
        Assert.EndsWith(" USD", Ask(text + " to usd", rates)!.Value);    // with a second currency it is money
    }

    [Fact]
    public void TheRegionsOwnCurrencyAloneIsNoQuestion() => Assert.Null(Ask("100 usd", Rates(), region: "USD"));

    [Fact]
    public async Task ShowsTheDayOfTheRates()
    {
        var rates = await Fetched();
        Assert.Contains(UiText.Format("CalcRatesDate", "2026-12-23"), Ask("100 usd to try", rates)!.Detail);
    }

    [Fact]
    public async Task ThePersonsOwnRateWinsAndSaysSo()
    {
        var answer = Ask("100 usd to iqd", await Fetched(), own: "IQD=1310")!;
        Assert.Equal("131,000 IQD", answer.Value);
        Assert.Contains(UiText.Get("CurrencyYourRate"), answer.Detail);
    }

    [Fact]
    public async Task TheFirstTimeItSaysTheRatesAreComingAndThenHasThem()
    {
        var reply = new TaskCompletionSource<string>();
        var rates = new DailyRates(() => reply.Task, () => _now, _file);

        var waiting = Ask("100 usd to iqd", rates)!;          // returns while the fetch is still out
        Assert.Equal(UiText.Get("CalcRatesFetching"), waiting.Value);
        Assert.Null(waiting.Copy);
        Assert.False(waiting.Pending!.IsCompleted);

        reply.SetResult(DailyRatesTests.Reply);
        await waiting.Pending;
        Assert.Equal("151,390 IQD", Ask("100 usd to iqd", rates)!.Value);
    }

    [Fact]
    public async Task OfflineWithoutRatesSaysSoAndDoesNotKeepAsking()
    {
        _down = true;
        var rates = Rates();
        await Ask("100 usd to iqd", rates)!.Pending!;

        var answer = Ask("100 usd to iqd", rates)!;
        Assert.Equal(UiText.Get("CalcRatesNone"), answer.Value);
        Assert.Null(answer.Copy);
        Assert.Null(answer.Pending);
        Assert.Equal(1, _asked);
    }

    [Fact]
    public async Task OfflineShowsTheLastRatesWithTheirDay()
    {
        await Fetched();
        _down = true;
        _now = _now.AddDays(3);
        var rates = Rates();

        var first = Ask("100 usd to try", rates)!;            // the old rates at once, the new ones are asked for
        Assert.Equal("5,155.50 TRY", first.Value);
        await first.Pending!;

        var answer = Ask("100 usd to try", rates)!;
        Assert.Equal("5,155.50 TRY", answer.Value);
        Assert.Contains(UiText.Format("CalcRatesOffline", "2026-12-23"), answer.Detail);
        Assert.Null(answer.Pending);
    }
}
