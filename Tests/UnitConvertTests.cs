using System.Globalization;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>"5 miles to km". The expected values are the defined factors (1 mi = 1.609344 km, 1 lb = 0.45359237 kg, 1 US gal = 3.785411784 L).</summary>
public class UnitConvertTests
{
    public UnitConvertTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    [Theory]
    [InlineData("5 miles to km", "8.04672 km")]
    [InlineData("5mi in km", "8.04672 km")]
    [InlineData("10 km = mi", "6.21371 mi")]
    [InlineData("12 in to cm", "30.48 cm")]
    [InlineData("5 ft in in", "60 in")]
    [InlineData("1,000 m to km", "1 km")]
    [InlineData("1,5 kg in g", "1,500 g")]
    [InlineData("٥ kg to lb", "11.0231 lb")]
    [InlineData("100 f to c", "37.7778 °C")]
    [InlineData("-40 °C to °F", "-40 °F")]
    [InlineData("0 celsius to kelvin", "273.15 K")]
    [InlineData("1 gallon to liters", "3.78541 L")]
    [InlineData("2 cups in ml", "473.176 ml")]
    [InlineData("1 ha in m2", "10,000 m²")]
    [InlineData("100 km/h to mph", "62.1371 mph")]
    [InlineData("1 gb to mb", "1,024 MB")]
    [InlineData("1 tb in mb", "1,048,576 MB")]
    [InlineData("90 minutes in hours", "1.5 h")]
    [InlineData("2 weeks to days", "14 d")]
    [InlineData("1 mg to kg", "0.000001 kg")]
    [InlineData("5 KM -> MILES", "3.10686 mi")]
    [InlineData("300 k to c", "26.85 °C")]
    [InlineData("11 st to kg", "69.8532 kg")]
    [InlineData("0,500 kg to g", "500 g")]
    public void Converts(string text, string expected) => Assert.Equal(expected, UnitConvert.Answer(text, metric: true, fahrenheit: false)!.Value);

    [Theory]
    [InlineData("5 miles", "8.04672 km")]      // what is not metric comes back metric
    [InlineData("6 ft", "1.8288 m")]
    [InlineData("150 lbs", "68.0389 kg")]
    [InlineData("100 f", "37.7778 °C")]
    [InlineData("60 mph", "96.5606 km/h")]
    public void AMetricRegionGetsMetric(string text, string expected) => Assert.Equal(expected, UnitConvert.Answer(text, metric: true, fahrenheit: false)!.Value);

    [Theory]
    [InlineData("5 km", "3.10686 mi")]
    [InlineData("70 kg", "154.324 lb")]
    [InlineData("20 c", "68 °F")]
    [InlineData("2 l", "0.528344 gal")]
    public void AUsRegionGetsUsUnits(string text, string expected) => Assert.Equal(expected, UnitConvert.Answer(text, metric: false, fahrenheit: true)!.Value);

    [Fact]
    public void ATonIsTheRegionsTon()
    {
        Assert.Equal("1,000 kg", UnitConvert.Answer("1 ton to kg", metric: true, fahrenheit: false)!.Value);
        Assert.Equal("907.185 kg", UnitConvert.Answer("1 ton to kg", metric: false, fahrenheit: true)!.Value);
    }

    [Fact]
    public void TheTemperatureChoiceDecidesADegreeWithoutALetter()
    {
        Assert.Equal("68 °F", UnitConvert.Answer("20 degrees to f", metric: false, fahrenheit: false)!.Value);
        Assert.Equal("37.7778 °C", UnitConvert.Answer("100° to c", metric: true, fahrenheit: true)!.Value);
    }

    [Fact]
    public void TheAnswerSaysWhatWasConvertedAndCopiesTheNumber()
    {
        var answer = UnitConvert.Answer("5 miles to km", metric: true, fahrenheit: false)!;
        // The left-to-right mark keeps the first number beside its unit in a right-to-left interface.
        Assert.Equal("\u200E5 mi = 8.04672 km", answer.Detail);
        Assert.Equal("8.04672", answer.Copy);
    }

    [Theory]
    [InlineData("en-US", "1.5 kg in g", "1500")]
    [InlineData("tr-TR", "1234,5 m to km", "1,2345")]
    [InlineData("tr-TR", "1,5 km to m", "1500")]
    public void WhatIsCopiedHasNoGrouping(string culture, string text, string copy)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        Assert.Equal(copy, UnitConvert.Answer(text, metric: true, fahrenheit: false)!.Copy);
    }

    [Theory]
    [InlineData("5 km")]               // already the region's own unit
    [InlineData("20 c")]
    [InlineData("3 days")]
    [InlineData("4k")]                 // on the way to "4K Video Downloader"
    [InlineData("10k")]
    [InlineData("300 kelvin")]
    [InlineData("1st")]
    [InlineData("21st")]
    [InlineData("5 kg to km")]         // two different things
    [InlineData("100 usd to iqd")]     // money is not a unit
    [InlineData("2 x 3")]
    [InlineData("10 + 5")]
    [InlineData("miles")]
    [InlineData("5")]
    [InlineData("1.2.3 km to mi")]
    public void LeavesTheRestAlone(string text) => Assert.Null(UnitConvert.Answer(text, metric: true, fahrenheit: false));
}
