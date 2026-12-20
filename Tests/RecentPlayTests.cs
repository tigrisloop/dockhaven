using Dockhaven.Services;

namespace Dockhaven.Tests;

public class RecentPlayTests
{
    [Fact]
    public void SpotifySongsOpenSpotifysSearchEverythingElseYouTubes()
    {
        Assert.Equal("https://open.spotify.com/search/Halo%20Beyonce", RecentPlay.SearchUri("Spotify.exe", "Halo", "Beyonce").AbsoluteUri);
        Assert.Equal("https://www.youtube.com/results?search_query=Halo%20Beyonce", RecentPlay.SearchUri("Chrome", "Halo", "Beyonce").AbsoluteUri);
    }

    [Fact]
    public void TheSearchTextIsEscapedAndNeverAddsExtraAddresses()
    {
        var uri = RecentPlay.SearchUri(null, "a&b=c#d", "x y");
        Assert.Equal("www.youtube.com", uri.Host);
        Assert.Equal("?search_query=a%26b%3Dc%23d%20x%20y", uri.Query);
        Assert.Equal("", uri.Fragment);
        Assert.True(ShortcutPolicy.Allowed(uri.AbsoluteUri));
    }

    [Fact]
    public void ArabicTitlesAreSentAsText() =>
        Assert.StartsWith("https://www.youtube.com/results?search_query=%D9%8A%D8%A7", RecentPlay.SearchUri(null, "يا حلو", "").AbsoluteUri);

    [Fact]
    public void TheFirstVideoOfAResultsPageIsFound()
    {
        const string page = "x{\"adRenderer\":{}}{\"videoRenderer\":{\"videoId\":\"dQw4w9WgXcQ\",\"thumbnail\"}}{\"videoRenderer\":{\"videoId\":\"aaaaaaaaaaa\"}}";
        Assert.Equal("dQw4w9WgXcQ", RecentPlay.FirstVideoId(page));
        Assert.Null(RecentPlay.FirstVideoId("no videos here"));
    }
}
