using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class LyricsParserSafetyTests
{
    [Theory]
    [InlineData("[99999999999:00.00] boom")]
    [InlineData("[2147483648:00] boom")]
    [InlineData("[٠١:٠٠] arabic digits")]
    [InlineData("[１２:３４] full width")]
    [InlineData("[01:99999999999999999999] long seconds")]
    [InlineData("[00:00.00]<99999999999:00>word")]
    [InlineData("[ar:Artist]\n[length: 3:20]")]
    public void ABadStampNeverThrows(string lrc) => _ = Lyrics.Parse(lrc);

    [Fact]
    public void ABadStampIsSkippedAndTheGoodOnesStay()
    {
        var lines = Lyrics.Parse("[99999999999:00.00] bad\n[00:05.00] good\n[1000:00] too late");
        Assert.Equal("good", Assert.Single(lines).Text);
    }

    [Fact]
    public void HugeInputIsRefusedOrCapped()
    {
        Assert.Empty(Lyrics.Parse(new string('x', 2 * 1024 * 1024)));
        var many = string.Join('\n', Enumerable.Range(0, 20000).Select(i => $"[00:{i % 60:00}.00] l"));
        Assert.True(Lyrics.Parse(many).Length <= 5000);
        Assert.Null(Record.Exception(() => Lyrics.Parse(null)));
    }

    [Fact]
    public void LinesFromPlainTextAreCapped() =>
        Assert.True(Lyrics.Lines(null, string.Join('\n', Enumerable.Repeat("a", 20000))).Length <= 5000);

    private const string Sample = "version: '1.0'\nmetadata:\n  title: 'It''s'\nlines:\n  - text: 'A synchronized line'\n    start_ms: 12000\n    end_ms: 15500\n    words:\n      - text: 'A '\n        start_ms: 12000\n      - text: \"it's \"\n        start_ms: 12800\n      - text: line\n        start_ms: 14800\n  - text: second\n    start_ms: 16000\n    words:\n      - text: 'second'\n        start_ms: 16000\nplain: |\n  A synchronized line\n";

    [Fact]
    public void ALyricsfileGivesWordTimes()
    {
        var lines = LyricsFile.Read(Sample);
        Assert.Equal(2, lines.Length);
        Assert.Equal(12d, lines[0].Seconds);
        Assert.Equal(new[] { 12d, 12.8, 14.8 }, lines[0].Words!.Select(w => w.Seconds));
        Assert.Equal("it's ", lines[0].Words![1].Text);
        Assert.Equal("second", lines[1].Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("lines:\n  - text: no words\n    start_ms: 1000\n")]
    [InlineData("lines:\n  - text: x\n    start_ms: 99999999999999999999\n    words:\n      - text: y\n        start_ms: -5\n")]
    [InlineData("::: not yaml :::\n\t- [")]
    [InlineData("lines: [{text: flow, start_ms: 1}]")]
    public void AnythingUnexpectedGivesAnEmptyListNotAnError(string yaml) => Assert.Empty(LyricsFile.Read(yaml));
}

[Collection("LyricsStatics")]
public class LyricOffsetsTests : IDisposable
{
    public LyricOffsetsTests() => Wipe();
    public void Dispose() => Wipe();

    private static void Wipe()
    {
        LyricOffsets.Reset();
        var path = Path.Combine(DataFolder.Root, "lyric-offsets.json");
        if (File.Exists(path)) File.Delete(path);
    }

    [Fact]
    public void ASetOffsetIsReadBackAndSurvivesARestart()
    {
        LyricOffsets.Set("Halo", "Beyoncé", 1.3);
        Assert.Equal(1.5, LyricOffsets.Get("halo", "BEYONCE"));
        LyricOffsets.Reset(); // read again from the file
        Assert.Equal(1.5, LyricOffsets.Get("Halo", "Beyonce"));
        LyricOffsets.Set("Halo", "Beyonce", 0);
        LyricOffsets.Reset();
        Assert.Equal(0, LyricOffsets.Get("Halo", "Beyonce"));
    }

    [Fact]
    public void ASongSetAgainIsTheNewestAndIsNotTheOneForgotten()
    {
        LyricOffsets.Set("keep", "me", 1);
        for (var i = 0; i < 299; i++) LyricOffsets.Set("song" + i, "x", 0.5);
        LyricOffsets.Set("keep", "me", 2); // set again: now the newest
        LyricOffsets.Set("one more", "x", 0.5);
        Assert.Equal(2, LyricOffsets.Get("keep", "me"));
        Assert.Equal(0, LyricOffsets.Get("song0", "x")); // the oldest went
        Assert.Equal(0.5, LyricOffsets.Get("song1", "x"));
    }

    [Fact]
    public void ACorruptOrOutOfRangeFileIsSafe()
    {
        Directory.CreateDirectory(DataFolder.Root);
        var path = Path.Combine(DataFolder.Root, "lyric-offsets.json");
        File.WriteAllText(path, "{ not json");
        Assert.Equal(0, LyricOffsets.Get("a", "b"));
        LyricOffsets.Reset();
        File.WriteAllText(path, $$"""{"{{LyricOffsets.KeyFor("a", "b")}}": 99, "x|y": 1.2}""");
        Assert.Equal(5, LyricOffsets.Get("a", "b"));
        Assert.Equal(1, LyricOffsets.Get("x", "y"));
    }

    [Fact]
    public void TheDirectionMatchesTheLabels()
    {
        // "Later": the lyrics are late by the offset, so a line sung at 30 s is heard (and seeked to) later, and shown later.
        Assert.Equal(31, LyricClock.SeekTarget(30, 1));
        Assert.Equal(9.25, LyricClock.LineTime(10, 1));
        Assert.True(LyricClock.LineTime(10, 1) < LyricClock.LineTime(10, 0)); // later lyrics: the lyric clock is behind
        Assert.True(LyricClock.LineTime(10, -1) > LyricClock.LineTime(10, 0)); // earlier lyrics
    }
}

public class LyricClockTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PlayingMovesOnFromTheLastReport() =>
        Assert.Equal(15, LyricClock.Position(TimeSpan.FromSeconds(10), TimeSpan.Zero, At, At.AddSeconds(5), playing: true), 3);

    [Fact]
    public void PausedStaysWhereItStopped() =>
        Assert.Equal(10, LyricClock.Position(TimeSpan.FromSeconds(10), TimeSpan.Zero, At, At.AddSeconds(500), playing: false), 3);

    [Fact]
    public void ASeekIsFollowedBecauseTheNewReportReplacesTheOld() =>
        Assert.Equal(100.5, LyricClock.Position(TimeSpan.FromSeconds(100), TimeSpan.Zero, At.AddSeconds(5), At.AddSeconds(5.5), playing: true), 3);

    [Fact]
    public void ThePlaybackRateCounts() =>
        Assert.Equal(20, LyricClock.Position(TimeSpan.FromSeconds(10), TimeSpan.Zero, At, At.AddSeconds(5), true, 2), 3);

    [Fact]
    public void ReportsFromTheFutureOrLongAgoAreNotTrustedAndStartIsSubtracted()
    {
        Assert.Equal(10, LyricClock.Position(TimeSpan.FromSeconds(10), TimeSpan.Zero, At.AddSeconds(30), At, true), 3);
        Assert.Equal(10, LyricClock.Position(TimeSpan.FromSeconds(10), TimeSpan.Zero, At.AddDays(-2), At, true), 3);
        Assert.Equal(4, LyricClock.Position(TimeSpan.FromSeconds(14), TimeSpan.FromSeconds(10), At, At, false), 3);
        Assert.Equal(0, LyricClock.Position(TimeSpan.Zero, TimeSpan.FromSeconds(10), At, At, false));
    }
}

public class RecentPlayExtraTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "recent-test-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    [Fact]
    public void SpotifySearchAddressesAreEscapedAndAcceptedOnlyInThatShape()
    {
        Assert.Equal("spotify:search:Halo%20Beyonce", RecentPlay.SpotifySearch("Halo", "Beyonce"));
        Assert.True(RecentPlay.IsSafeSpotifyAddress(RecentPlay.SpotifySearch("يا حلو", "فيروز & co; calc")));
        Assert.False(RecentPlay.IsSafeSpotifyAddress("spotify:search:a b"));
        Assert.False(RecentPlay.IsSafeSpotifyAddress("spotify:track:abc"));
        Assert.False(RecentPlay.IsSafeSpotifyAddress("spotify:search:a;calc"));
        Assert.False(RecentPlay.IsSafeSpotifyAddress("javascript:alert(1)"));
    }

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("Chrome", "Browser")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Other")]
    [InlineData(null, "Other")]
    public void ThePlayerDecidesWhatAClickDoes(string? player, string expected) => Assert.Equal(expected, RecentPlay.KindOf(player).ToString());

    [Fact]
    public void ALocalSongNeedsTheRightTitleAndArtistAndAnAudioExtension()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "Beyonce", "I Am"));
        Directory.CreateDirectory(Path.Combine(_folder, "Other"));
        File.WriteAllText(Path.Combine(_folder, "Beyonce", "I Am", "01 Halo.mp3"), "x");
        File.WriteAllText(Path.Combine(_folder, "Other", "Halo.mp3"), "x");
        File.WriteAllText(Path.Combine(_folder, "Beyonce", "Halo.txt"), "x");
        Assert.EndsWith("01 Halo.mp3", RecentPlay.FindLocalFile(_folder, "Halo", "Beyonce"));
        Assert.Null(RecentPlay.FindLocalFile(_folder, "Halo", "Nobody"));
        Assert.Null(RecentPlay.FindLocalFile(Path.Combine(_folder, "missing"), "Halo", "Beyonce"));
    }

    [Fact]
    public void NothingToOpenIsNotOpened()
    {
        Assert.False(RecentPlay.MayOpen(new RecentPlay.Plan(RecentPlay.Step.Nothing, null)));
        Assert.False(RecentPlay.MayOpen(new RecentPlay.Plan(RecentPlay.Step.OpenAddress, @"\\host\share\a.exe")));
        Assert.True(RecentPlay.MayOpen(new RecentPlay.Plan(RecentPlay.Step.OpenAddress, "https://www.youtube.com/watch?v=dQw4w9WgXcQ")));
        Assert.True(RecentPlay.MayOpen(new RecentPlay.Plan(RecentPlay.Step.OpenAddress, RecentPlay.SpotifySearch("a", "b"))));
    }
}

public class LyricsSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lyrics-settings-" + Guid.NewGuid().ToString("N"));
    public LyricsSettingsTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private (DockSettings Settings, string? Error) Load(string json)
    {
        var path = Path.Combine(_folder, "load.json");
        File.WriteAllText(path, json);
        return new DockSettingsStore(path).Load();
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("null")]
    [InlineData("""{ "Position": "NotAPosition" }""")]
    public void AFileThatCannotBeReadMeansLyricsOffAndNotAsked(string json)
    {
        var (settings, error) = Load(json);
        Assert.NotNull(error);
        Assert.False(settings.ShowLyrics);
        Assert.False(settings.LyricsAsked);
        Assert.False(LyricsConsent.Allowed(settings));
    }

    [Fact]
    public void AnOldFileLoadsUnchangedWithAnEmptyAppId()
    {
        var (settings, error) = Load("""{ "ShowLyrics": true }""");
        Assert.Null(error);
        Assert.True(LyricsConsent.Allowed(settings));
        Assert.Equal("", settings.LrclibAppId);
    }

    [Fact]
    public void LyricsNeedBothTheSwitchAndTheAnswer()
    {
        Assert.False(LyricsConsent.Allowed(new DockSettings { ShowLyrics = true, LyricsAsked = false }));
        Assert.False(LyricsConsent.Allowed(new DockSettings { ShowLyrics = false, LyricsAsked = true }));
        Assert.True(LyricsConsent.Allowed(new DockSettings { ShowLyrics = true, LyricsAsked = true }));
    }

    private static string Export(string settingsJson, string dir)
    {
        File.WriteAllText(Path.Combine(dir, "feature-settings.json"), settingsJson);
        var zip = Path.Combine(dir, "b.zip");
        SettingsBackup.Export(dir, zip);
        using var archive = System.IO.Compression.ZipFile.OpenRead(zip);
        using var reader = new StreamReader(archive.GetEntry("feature-settings.json")!.Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public void TheAppIdNeverLeavesInABackup()
    {
        var dir = Path.Combine(_folder, "a");
        Directory.CreateDirectory(dir);
        var text = Export("""{ "LrclibAppId": "my-app", "ShowLyrics": true }""", dir);
        Assert.DoesNotContain("my-app", text);
    }

    [Fact]
    public void ARestoredBackupCannotSwitchLyricsOnOrSetTheAppId()
    {
        var theirs = Encoding.UTF8.GetBytes("""{ "ShowLyrics": true, "LyricsAsked": true, "LrclibAppId": "theirs", "Size": 55 }""");
        // this PC has no settings yet: lyrics stay off and not asked
        var fresh = Path.Combine(_folder, "fresh");
        Directory.CreateDirectory(fresh);
        var node = JsonNode.Parse(SettingsBackup.KeepLocalLyricsChoices(theirs, fresh))!;
        Assert.False((bool)node["ShowLyrics"]!);
        Assert.False((bool)node["LyricsAsked"]!);
        Assert.Equal("", (string)node["LrclibAppId"]!);
        Assert.Equal(55, (int)node["Size"]!);
        // this PC has its own choice: it is kept
        var mine = Path.Combine(_folder, "mine");
        Directory.CreateDirectory(mine);
        File.WriteAllText(Path.Combine(mine, "feature-settings.json"), """{ "ShowLyrics": false, "LyricsAsked": true, "LrclibAppId": "mine" }""");
        node = JsonNode.Parse(SettingsBackup.KeepLocalLyricsChoices(theirs, mine))!;
        Assert.False((bool)node["ShowLyrics"]!);
        Assert.True((bool)node["LyricsAsked"]!);
        Assert.Equal("mine", (string)node["LrclibAppId"]!);
    }
}
