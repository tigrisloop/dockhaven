using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("LyricsStatics")] // LocalLyrics.Root and the offsets file are process-wide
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
    [InlineData("One - Two", "OtherArtistVEVO", "Two", "One")] // a label or VEVO channel is not the artist
    [InlineData("One - Two", "Known Artist", "One - Two", "Known Artist")]
    public void BrowserMetadataIsPreparedForLyricsSearch(string title, string artist, string expectedTitle, string expectedArtist) =>
        Assert.Equal((expectedTitle, expectedArtist), Lyrics.SearchMetadata(title, artist));

    [Theory]
    [InlineData("حَبيبي يا نُور العين", "حبيبي يا نور العين", true)]
    [InlineData("ليلى", "ليلي", true)]
    [InlineData("Beyoncé – Halo", "beyonce halo", true)]
    [InlineData("夜に駆ける", "夜に駆ける (Official)", true)]
    [InlineData("Halo", "Hello", false)]
    [InlineData("", "Halo", false)]
    public void SongNamesMatchAcrossMarksAndScripts(string a, string b, bool same) => Assert.Equal(same, Lyrics.SameName(a, b));

    [Fact]
    public void TheBestEntryHasTheRightTitleAndLength()
    {
        var chosen = Lyrics.Choose(
        [
            new("Halo", "Other", 300, "[00:01] a", null),
            new("Halo", "Beyonce", 261, null, "plain"),
            new("Halo", "Beyonce", 262, "[00:01] b", null),
            new("Other song", "Beyonce", 262, "[00:01] c", null)
        ], "Halo", "Beyoncé", 262);
        Assert.Equal("[00:01] b", chosen!.Synced);
    }

    [Fact]
    public void AnArtistWrittenInAnotherScriptDoesNotRuleAnEntryOut()
    {
        var chosen = Lyrics.Choose([new("يا حلو", "فيروز", 200, "[00:01] x", null)], "يا حلو", "Fairuz", 201);
        Assert.NotNull(chosen);
    }

    [Fact]
    public void NothingIsChosenWithoutATitleMatch() =>
        Assert.Null(Lyrics.Choose([new("Different", "A", 200, "[00:01] x", null)], "Halo", "A", 200));

    [Fact]
    public void EnhancedLinesKeepEachWordsStartTime()
    {
        var lines = Lyrics.Parse("[00:10.00]<00:10.00>Hello <00:10.50>big <00:11.20>world");
        var line = Assert.Single(lines);
        Assert.Equal("Hello big world", line.Text);
        Assert.Equal(new[] { 10d, 10.5, 11.2 }, line.Words!.Select(word => word.Seconds));
        Assert.Equal(0, Lyrics.WordsStarted(line, 9.9));
        Assert.Equal(2, Lyrics.WordsStarted(line, 10.6));
        Assert.Equal(3, Lyrics.WordsStarted(line, 12));
    }

    [Fact]
    public void PlainTimedLinesHaveNoWords() => Assert.Null(Lyrics.Parse("[00:02] first")[0].Words);

    [Theory]
    [InlineData("مرحبا بالعالم", true)]
    [InlineData("שלום עולם", true)]
    [InlineData("سلام world", true)]
    [InlineData("Hello مرحبا", false)]
    [InlineData("♪ 123", false)]
    [InlineData("", false)]
    public void TheFirstLetterDecidesTheDirection(string text, bool rtl) => Assert.Equal(rtl, Lyrics.IsRightToLeft(text));

    [Theory]
    [InlineData("Halo - Beyonce.lrc", "Beyonce", "Halo", "Beyonce", true)]
    [InlineData("01 Halo", "Beyonce", "Halo", "Beyonce", true)]   // the artist is the folder
    [InlineData("Halo", "Albums", "Halo", "Beyonce", false)]      // named only after the song: it could be another artist's Halo
    [InlineData("Halo", "Albums", "Halo", "", true)]               // no artist known: the title decides
    [InlineData("Halo", "Beyonce Albums", "Halo", "Beyonce", true)]
    [InlineData("Halo - Someone Else", "Albums", "Halo", "Beyonce", false)]
    [InlineData("Different", "Beyonce", "Halo", "Beyonce", false)]
    public void LocalFilesAreMatchedByNameAndFolder(string file, string folder, string title, string artist, bool expected) =>
        Assert.Equal(expected, LocalLyrics.Matches(file.Replace(".lrc", ""), folder, title, artist));

    [Fact]
    public void ALocalLrcFileIsFoundWithoutTheNetwork()
    {
        var folder = Path.Combine(Path.GetTempPath(), "lrc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "Beyonce"));
        var old = LocalLyrics.Root;
        try
        {
            File.WriteAllText(Path.Combine(folder, "Beyonce", "Halo.lrc"), "[00:01.00]Remember those walls");
            LocalLyrics.Root = folder;
            var lines = LocalLyrics.Find("Halo", "Beyonce");
            Assert.Equal("Remember those walls", Assert.Single(lines).Text);
            Assert.Empty(LocalLyrics.Find("Unknown song", "Nobody"));
        }
        finally { LocalLyrics.Root = old; Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(7, 5)]
    [InlineData(-9, -5)]
    [InlineData(0.3, 0.5)]
    [InlineData(1.2, 1)]
    public void OffsetsStayWithinFiveSecondsInHalfSecondSteps(double wanted, double expected) => Assert.Equal(expected, LyricOffsets.Clamp(wanted));
}
