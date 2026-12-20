using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class CurrencyRatesTests
{
    private static readonly Dictionary<string, double> Bank = new() { ["EUR"] = 1, ["USD"] = 1.1, ["TRY"] = 44 };

    [Fact]
    public void OwnRateMeansOneDollarInThatCurrency()
    {
        var own = CurrencyRates.ParseCustom("IQD=1310");
        Assert.Equal(1310, CurrencyRates.Rate(Bank, own, "USD", "IQD")!.Value, 6);
        Assert.Equal(1 / 1310.0, CurrencyRates.Rate(Bank, own, "IQD", "USD")!.Value, 9);
        Assert.Equal(1310 / 40.0, CurrencyRates.Rate(Bank, own, "TRY", "IQD")!.Value, 6);   // 1 TRY = 1/40 USD
        Assert.True(CurrencyRates.IsOwn(own, "IQD"));
        Assert.Null(CurrencyRates.Rate(Bank, new Dictionary<string, double>(), "USD", "IQD"));
    }

    [Fact]
    public void CustomTextRoundTripsAndIgnoresBadParts()
    {
        var table = CurrencyRates.ParseCustom("iqd=1310.5; LBP=89500 ;bad;XX=3;USD=-1;EUR=abc");
        Assert.Equal(2, table.Count);
        Assert.Equal(1310.5, table["IQD"]);
        Assert.Equal("IQD=1310.5;LBP=89500", CurrencyRates.FormatCustom(table));
        Assert.Empty(CurrencyRates.ParseCustom(null));
    }

    [Fact]
    public void LastRatesSurviveARestart()
    {
        var saved = new CurrencyRates.Saved(new DateTime(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc), "2026-12-19", Bank);
        CurrencyRates.Save(saved);
        var loaded = CurrencyRates.Load();
        Assert.NotNull(loaded);
        Assert.Equal("2026-12-19", loaded!.Date);
        Assert.Equal(44, loaded.Rates["TRY"]);
    }
}
