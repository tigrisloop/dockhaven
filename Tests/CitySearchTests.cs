using Dockhaven.Services;

namespace Dockhaven.Tests;

public class CitySearchTests
{
    private const string Sample = """
        {"results":[
          {"name":"Baghdad","latitude":33.34058,"longitude":44.40088,"country_code":"IQ","country":"Iraq","admin1":"Baghdad"},
          {"name":"بغداد","latitude":33.3,"longitude":44.4,"country":"العراق","country_code":"IQ"},
          {"latitude":1,"longitude":2}
        ]}
        """;

    [Fact]
    public void ParsesResultsAndSkipsIncompleteOnes()
    {
        var found = CitySearch.Parse(Sample);
        Assert.Equal(2, found.Count);
        Assert.Equal("Baghdad, Iraq", found[0].Saved);
        Assert.Equal("Baghdad, Iraq", found[0].Display); // region equals the name: shown once
        Assert.Equal("بغداد, العراق", found[1].Saved);
    }

    [Theory]
    [InlineData("\u0628\u063a\u062f\u0627\u062f", "en", "ar")]
    [InlineData("Baghdad", "tr", "tr")]
    public void GeocoderUsesArabicForArabicQueries(string query, string fallback, string expected) =>
        Assert.Equal(expected, CitySearch.SearchLanguage(query, fallback));

    [Fact]
    public void NoResultsIsAnEmptyList() => Assert.Empty(CitySearch.Parse("{}"));

    [Theory]
    [InlineData("Baghdad, Iraq", "Baghdad", "Iraq")]
    [InlineData("Baghdad", "Baghdad", "")]
    [InlineData("Washington, D.C., United States", "Washington, D.C.", "United States")]
    public void SplitReadsTheSavedCityBack(string saved, string name, string country) => Assert.Equal((name, country), CitySearch.Split(saved));
}
