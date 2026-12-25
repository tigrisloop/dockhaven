using System.IO;
using System.Net.Http;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The one daily fetch of the rate table, with a fixed clock and no network.</summary>
public sealed class DailyRatesTests : IDisposable
{
    /// <summary>The shape https://api.frankfurter.dev/v2/rates answered with: euro based, one date per currency.</summary>
    internal const string Reply = """
        [{"date":"2026-12-24","base":"EUR","quote":"AAVE","rate":0.011315},
         {"date":"2026-12-25","base":"EUR","quote":"EUR","rate":1.0},
         {"date":"2026-12-25","base":"EUR","quote":"IQD","rate":1618.06},
         {"date":"2026-12-24","base":"EUR","quote":"JPY","rate":170.5},
         {"date":"2026-12-23","base":"EUR","quote":"TRY","rate":55.102},
         {"date":"2026-12-25","base":"EUR","quote":"USD","rate":1.0688}]
        """;

    private readonly string _file = Path.Combine(Path.GetTempPath(), "dh-rates-" + Guid.NewGuid().ToString("N") + ".json");
    private DateTime _now = new(2026, 12, 25, 8, 0, 0, DateTimeKind.Utc);
    private int _asked;
    private Func<string> _reply = () => Reply;

    private DailyRates Rates() => new(() => { _asked++; return Task.FromResult(_reply()); }, () => _now, _file);

    public void Dispose() => File.Delete(_file);

    [Fact]
    public async Task ReadsTheWholeTableWithEachCurrencysOwnDate()
    {
        var rates = Rates();
        Assert.Null(rates.Current);
        Assert.True(rates.Due);

        await rates.Refresh();

        var table = rates.Current!;
        Assert.Equal(1618.06, table.Rates["IQD"]);
        Assert.Equal(1.0688, table.Rates["usd"]);
        Assert.Equal("2026-12-23", table.Dates!["TRY"]);
        Assert.Equal("2026-12-25", table.Date);
        Assert.False(table.Rates.ContainsKey("AAVE"));       // not a three-letter code
        Assert.False(rates.Offline);
    }

    [Fact]
    public async Task IsFetchedAtMostOnceADay()
    {
        var rates = Rates();
        await rates.Refresh();
        _now = _now.AddHours(23);
        Assert.False(rates.Due);
        await rates.Refresh();
        await Rates().Refresh();             // a new start of the app reads the file
        Assert.Equal(1, _asked);

        _now = _now.AddHours(2);
        await rates.Refresh();
        Assert.Equal(2, _asked);
    }

    [Fact]
    public async Task EveryoneWhoAsksWhileItIsFetchingSharesTheOneFetch()
    {
        var reply = new TaskCompletionSource<string>();
        var rates = new DailyRates(() => { _asked++; return reply.Task; }, () => _now, _file);

        var first = rates.Refresh();
        var second = rates.Refresh();
        Assert.False(first.IsCompleted);
        reply.SetResult(Reply);
        await Task.WhenAll(first, second);

        Assert.Equal(1, _asked);
        Assert.Same(first, second);
    }

    [Fact]
    public async Task OfflineKeepsTheLastRatesAndDoesNotAskAgainAtOnce()
    {
        await Rates().Refresh();
        _reply = () => throw new HttpRequestException("offline");
        _now = _now.AddDays(3);
        var rates = Rates();

        await rates.Refresh();

        Assert.True(rates.Offline);
        Assert.Equal("2026-12-25", rates.Current!.Date);
        Assert.False(rates.Due);             // not on every key press
        await rates.Refresh();
        Assert.Equal(2, _asked);
        _now = _now.AddHours(1);
        Assert.True(rates.Due);
    }

    [Theory]
    [InlineData("<html>captive portal</html>")]
    [InlineData("{\"message\":\"not found\"}")]
    [InlineData("[]")]
    [InlineData("[{\"date\":\"2026-12-25\",\"base\":\"EUR\",\"quote\":\"IQD\",\"rate\":1618}]")]   // no dollar: own rates need it
    public async Task AReplyThatIsNotTheTableChangesNothing(string reply)
    {
        await Rates().Refresh();
        _reply = () => reply;
        _now = _now.AddDays(3);
        var rates = Rates();

        await rates.Refresh();

        Assert.True(rates.Offline);
        Assert.Equal(1618.06, rates.Current!.Rates["IQD"]);
    }

    [Fact]
    public async Task ATableSavedByAnOlderVersionIsFetchedAgain()
    {
        CurrencyRates.Save(new CurrencyRates.Saved(_now.AddHours(-1), "2026-12-24", new() { ["EUR"] = 1, ["USD"] = 1.07 }), _file);
        var rates = Rates();

        Assert.True(rates.Due);              // one bank's list, without the dinar
        await rates.Refresh();
        Assert.Equal(1, _asked);
        Assert.True(rates.Current!.Rates.ContainsKey("IQD"));
    }

    [Fact]
    public async Task APairShowsTheOlderOfItsDatesAndOwnRatesStillWin()
    {
        var rates = Rates();
        await rates.Refresh();
        var table = rates.Current!;
        var own = CurrencyRates.ParseCustom("IQD=1310");
        var none = CurrencyRates.ParseCustom(null);

        Assert.Equal(1310, CurrencyRates.Rate(table.Rates, own, "USD", "IQD")!.Value, 6);
        Assert.Equal("2026-12-23", CurrencyRates.DateOf(table, none, "USD", "TRY"));
        Assert.Equal("2026-12-24", CurrencyRates.DateOf(table, none, "EUR", "JPY"));
        Assert.Null(CurrencyRates.DateOf(table, own, "USD", "IQD"));               // nothing of the bank's in it
        Assert.Equal("2026-12-23", CurrencyRates.DateOf(table, own, "IQD", "TRY"));
    }

    [Theory]
    [InlineData(151390.0, "IQD", "151,390")]
    [InlineData(1234.5, "USD", "1,234.50")]
    [InlineData(170.5, "JPY", "170")]
    [InlineData(2.5, "KWD", "2.500")]
    [InlineData(0.5, "USD", "0.50")]
    [InlineData(0.5, "JPY", "0.50")]
    [InlineData(0.000660643, "USD", "0.0006606")]
    [InlineData(0.00208, "BTC", "0.00208")]
    [InlineData(0.0, "USD", "0.00")]
    public void MoneyHasItsUsualDecimals(double value, string code, string expected)
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        Assert.Equal(expected, CurrencyRates.Money(value, code));
    }
}
