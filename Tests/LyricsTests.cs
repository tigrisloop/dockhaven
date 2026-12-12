using Dockhaven.Services;

namespace Dockhaven.Tests;

public class LyricsTests
{
    [Fact]
    public void ParseSortsTimestampsAndRepeatsTextForMultipleTags()
    {
        var lyrics = Lyrics.Parse("[ar:Example]\r\n[01:01,25][00:04.50]  chorus  \r\nuntimed\r\n[00:02] verse");

        Assert.Equal(new[] { 2d, 4.5, 61.25 }, lyrics.Select(line => line.Seconds));
        Assert.Equal(new[] { "verse", "chorus", "chorus" }, lyrics.Select(line => line.Text));
    }

    [Fact]
    public void ParseReturnsNoTimedLinesForMetadataOnly()
    {
        Assert.Empty(Lyrics.Parse("[ar:Example]\n[ti:Song]\nuntimed"));
    }

    [Theory]
    [InlineData(1.99, -1)]
    [InlineData(2, 0)]
    [InlineData(3.99, 0)]
    [InlineData(4, 1)]
    [InlineData(10, 1)]
    public void IndexAtUsesTheLatestStartedLine(double seconds, int expected)
    {
        var lyrics = Lyrics.Parse("[00:02] first\n[00:04] second");

        Assert.Equal(expected, Lyrics.IndexAt(lyrics, seconds));
    }

    [Theory]
    [InlineData("Rick Astley - Never Gonna Give You Up (Official Music Video)", "", "Never Gonna Give You Up", "Rick Astley")]
    [InlineData("Never Gonna Give You Up", "Rick Astley - Topic", "Never Gonna Give You Up", "Rick Astley")]
    [InlineData("The Weeknd - Blinding Lights (Official Video)", "TheWeekndVEVO", "Blinding Lights", "The Weeknd")]
    [InlineData("An Artist – A Song [Official Audio]", "@AnArtistOfficial", "A Song", "An Artist")]
    [InlineData("One - Two", "OtherArtistVEVO", "One - Two", "OtherArtistVEVO")]
    [InlineData("One - Two", "Known Artist", "One - Two", "Known Artist")]
    public void BrowserMetadataIsPreparedForLyricsSearch(string title, string artist, string expectedTitle, string expectedArtist) =>
        Assert.Equal((expectedTitle, expectedArtist), Lyrics.SearchMetadata(title, artist));
}
