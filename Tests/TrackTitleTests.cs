using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The title cleanup for YouTube and other players, with titles written the way they really are.</summary>
public class TrackTitleTests
{
    [Theory]
    // title, artist (the channel), from a browser?, expected title, expected artist
    [InlineData("Rick Astley - Never Gonna Give You Up (Official Music Video)", "Rick Astley", true, "Never Gonna Give You Up", "Rick Astley")]
    [InlineData("Billie Eilish - bad guy (Official Video)", "Billie Eilish", true, "bad guy", "Billie Eilish")]
    [InlineData("The Weeknd - Blinding Lights (Official Audio)", "TheWeekndVEVO", false, "Blinding Lights", "The Weeknd")]
    [InlineData("Imagine Dragons - Believer (Lyrics)", "Lyrics Library", true, "Believer", "Imagine Dragons")]
    [InlineData("Adele - Easy On Me [Official Lyric Video]", "Adele", true, "Easy On Me", "Adele")]
    [InlineData("Dua Lipa - Levitating (Visualizer)", "@DuaLipaOfficial", false, "Levitating", "Dua Lipa")]
    [InlineData("Coldplay - Yellow (Official Video) [4K]", "Coldplay", true, "Yellow", "Coldplay")]
    [InlineData("Daft Punk - Get Lucky ft. Pharrell Williams", "Daft Punk", true, "Get Lucky", "Daft Punk")]
    [InlineData("Ed Sheeran - Shape of You (feat. Stormzy) (Official Video)", "Ed Sheeran", true, "Shape of You", "Ed Sheeran")]
    [InlineData("Post Malone featuring Swae Lee - Sunflower | Official Music Video | Universal Music", "Post Malone", true, "Sunflower", "Post Malone")]
    [InlineData("Linkin Park - Numb (Official Music Video) [HD]", "Linkin Park", true, "Numb", "Linkin Park")]
    [InlineData("Imagine", "John Lennon - Topic", false, "Imagine", "John Lennon")]
    [InlineData("Taylor Swift - Shake It Off", "Taylor Swift", true, "Shake It Off", "Taylor Swift")]
    [InlineData("Shake It Off - Official Video", "Taylor Swift", true, "Shake It Off", "Taylor Swift")]
    [InlineData("Lofi Beat Song Lyrics", "", false, "Lofi Beat Song", "")]
    // a song whose own name has bracket or "video" words keeps them
    [InlineData("Video Killed the Radio Star", "The Buggles", false, "Video Killed the Radio Star", "The Buggles")]
    [InlineData("Heroes (Video Game Soundtrack)", "Someone", false, "Heroes (Video Game Soundtrack)", "Someone")]
    [InlineData("Left Alone (Live)", "Band", false, "Left Alone (Live)", "Band")]
    // a real artist (Spotify, a desktop player) is never split off a dashed title
    [InlineData("One - Two", "Known Artist", false, "One - Two", "Known Artist")]
    [InlineData("Song - Remastered 2011", "The Beatles", false, "Song - Remastered 2011", "The Beatles")]
    // Arabic stays as it is; only spaces and direction marks go
    [InlineData("فيروز - يا حلو (Official Video)", "فيروز", true, "يا حلو", "فيروز")]
    [InlineData("\u200Fحبيبي  يا نور العين\u200F", "عمرو دياب", false, "حبيبي يا نور العين", "عمرو دياب")]
    [InlineData("كاظم الساهر - زيديني عشقا | Kadim Al Sahir", "Kadim Al Sahir Official", true, "زيديني عشقا", "كاظم الساهر")]
    [InlineData("ماجد المهندس - بيني وبينك [4K]", "Majid Al Mohandis VEVO", false, "بيني وبينك", "ماجد المهندس")]
    [InlineData("أم كلثوم - أنت عمري (فيديو كليب)", "Topic", true, "أنت عمري (فيديو كليب)", "أم كلثوم")]
    public void ATitleBecomesTheSongAndTheArtist(string title, string artist, bool fromBrowser, string expectedTitle, string expectedArtist) =>
        Assert.Equal((expectedTitle, expectedArtist), TrackTitle.Clean(title, artist, fromBrowser));

    [Fact]
    public void ArabicLettersAreNeverNormalizedOnTheWayOut()
    {
        // Normalize() joins letter variants for comparing; what is sent must be the text as written.
        var (title, _) = TrackTitle.Clean("إلى أين يا ليلى؟", "فيروز");
        Assert.Equal("إلى أين يا ليلى؟", title);
    }

    [Fact]
    public void InvisibleDirectionMarksAreRemoved() =>
        Assert.Equal("abc", TrackTitle.Tidy("\u200E a\u202Ab\u2067c\u061C \u200F"));

    [Fact]
    public void AnEmptyResultFallsBackToTheTitleAsGiven() =>
        Assert.Equal("(Official Video)", TrackTitle.Clean("(Official Video)", "").Title);

    [Fact]
    public void NullsAndHugeTitlesAreSafe()
    {
        Assert.Equal(("", ""), TrackTitle.Clean(null, null));
        Assert.True(TrackTitle.Clean(new string('x', 5000), "a").Title.Length <= 200);
    }

    [Theory]
    [InlineData("Chrome", true)]
    [InlineData("MSEdge", true)]
    [InlineData("firefox.exe", true)]
    [InlineData("Spotify.exe", false)]
    [InlineData(null, false)]
    public void BrowserPlayersAreRecognised(string? player, bool expected) => Assert.Equal(expected, TrackTitle.IsBrowserPlayer(player));

    [Fact]
    public void SearchMetadataUsesTheSameCleanup() =>
        Assert.Equal(TrackTitle.Clean("A - B (Lyrics)", "", false), Lyrics.SearchMetadata("A - B (Lyrics)", ""));
}
