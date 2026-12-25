using System.Globalization;
using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>What the calculator of Quick Search answers: dates and time zones, units, currencies, then sums.</summary>
[Collection("UiText")]
public sealed class CalculatorSourceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "dh-rates-" + Guid.NewGuid().ToString("N") + ".json");
    private int _asked;

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.FindSystemTimeZoneById("Asia/Baghdad");
    }

    public CalculatorSourceTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => File.Delete(_file);

    private SumResult? Ask(string text)
    {
        var rates = new DailyRates(() => { _asked++; return Task.FromResult(DailyRatesTests.Reply); }, () => new(2026, 12, 25, 8, 0, 0, DateTimeKind.Utc), _file);
        rates.Refresh().Wait();
        var source = new CalculatorSource(new Clock(), metric: true, fahrenheit: false, "IQD=1310", "IQD", rates);
        return (SumResult?)source.Find(text, CancellationToken.None).SingleOrDefault();
    }

    [Theory]
    [InlineData("1,5+1", "2.5")]
    [InlineData("1,000+1", "1,001")]
    [InlineData("12*4+3", "51")]
    [InlineData("2x3", "6")]
    [InlineData("9 ÷ 3", "3")]
    [InlineData("15% of 200", "30")]
    [InlineData("200 + 10%", "220")]
    [InlineData("2^10", "1,024")]
    [InlineData("sqrt(16)", "4")]
    [InlineData("١+٢", "3")]
    [InlineData("10/4", "2.5")]
    public void Sums(string text, string value)
    {
        var answer = Ask(text)!;
        Assert.Equal(value, answer.Title);
        Assert.Equal(value, answer.Copy);
    }

    [Theory]
    [InlineData("5 miles to km", "8.04672 km")]
    [InlineData("100 f", "37.7778 °C")]
    [InlineData("100 usd to iqd", "131,000 IQD")]       // the own rate
    public void Converts(string text, string shown) => Assert.Equal(shown, Ask(text)!.Title);

    [Fact]
    public void AnswersTimesAndDates()
    {
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(Models.AppLanguage.English);
        try { Assert.EndsWith("London", Ask("9am Baghdad in London")!.Title); }
        finally { UiText.Current.SetLanguage(language); }
        Assert.Equal("66", Ask("days until 1 March")!.Copy);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("1,000")]
    [InlineData("hello")]
    [InlineData("windows 11")]
    [InlineData("10 / 0")]
    [InlineData("2 +")]
    [InlineData("notepad++")]
    public void StaysOutOfTheWayOtherwise(string text) => Assert.Null(Ask(text));
}
