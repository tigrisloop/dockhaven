using System.Net;
using System.Net.Http;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The lookup order, the polite client, the cache. Everything runs against a fake handler and a fake clock.</summary>
public class LyricsEngineTests
{
    private static string Query(FakeHandler.Seen seen) => seen.Uri.Query;

    [Fact]
    public async Task GetComesFirstWithEveryFieldAndTheDockhavenUserAgent()
    {
        using var rig = new LyricsRig(_ => FakeHandler.Json(LyricsRig.Synced));
        var result = await rig.Find();
        Assert.Equal(Lyrics.Status.Found, result.Status);
        Assert.Equal("Remember those walls", Assert.Single(result.Lines).Text);
        var request = Assert.Single(rig.Handler.Requests);
        Assert.Equal("/api/get", request.Uri.AbsolutePath);
        Assert.Contains("track_name=Halo", Query(request));
        Assert.Contains("artist_name=Beyonce", Query(request));
        Assert.Contains("album_name=I%20Am", Query(request));
        Assert.Contains("duration=261", Query(request));
        Assert.Equal("Dockhaven v1.2.0 (https://github.com/tigrisloop/dockhaven)", request.Headers["User-Agent"]);
        Assert.False(request.Headers.ContainsKey("Lrclib-Api-Key"));
        Assert.False(request.Headers.ContainsKey("Lrclib-App-Id"));
    }

    [Fact]
    public async Task TheAppIdIsSentOnlyWhenSetAndSafe()
    {
        using var rig = new LyricsRig(_ => FakeHandler.Json(LyricsRig.Synced)) { AppId = "dockhaven-app_1" };
        await rig.Find();
        Assert.Equal("dockhaven-app_1", rig.Handler.Requests[0].Headers["Lrclib-App-Id"]);
        rig.AppId = "bad id\r\nX-Evil: 1";
        await rig.Find("Other", "Someone");
        Assert.False(rig.Handler.Requests[1].Headers.ContainsKey("Lrclib-App-Id"));
        Assert.All(rig.Handler.Requests, r => Assert.False(r.Headers.ContainsKey("Lrclib-Api-Key")));
    }

    [Fact]
    public async Task WithoutAnArtistOrAUsableLengthTheRightPartsAreLeftOut()
    {
        using var rig = new LyricsRig(_ => FakeHandler.NotFound());
        await rig.Find("Song", "", "", 5000);
        Assert.Equal("/api/search", rig.Handler.Requests[0].Uri.AbsolutePath); // /api/get needs an artist
        using var other = new LyricsRig(_ => FakeHandler.NotFound());
        await other.Find("Song", "Someone", "", 5000);
        Assert.DoesNotContain("duration=", Query(other.Handler.Requests[0])); // LRCLIB takes 1 to 3600 s
        Assert.DoesNotContain("album_name", Query(other.Handler.Requests[0]));
    }

    [Fact]
    public async Task NothingIsSentWhileLyricsAreOff()
    {
        using var rig = new LyricsRig(_ => FakeHandler.Json(LyricsRig.Synced));
        rig.Engine.Enabled = false;
        Assert.Equal(Lyrics.Status.Unavailable, (await rig.Find()).Status);
        Assert.Equal(0, rig.Count);
    }

    [Fact]
    public async Task SwitchingLyricsOffStopsALookupThatIsUnderWay()
    {
        var release = new TaskCompletionSource();
        using var rig = new LyricsRig(new FakeHandler(async (_, token) =>
        {
            await release.Task.WaitAsync(token);
            return FakeHandler.NotFound();
        }));
        var pending = rig.Find();
        while (rig.Count == 0) await Task.Delay(5);
        rig.Engine.Enabled = false;
        release.TrySetResult();
        Assert.Equal(Lyrics.Status.Unavailable, (await pending).Status);
        Assert.Equal(1, rig.Count); // the search and the retry never went out
        Assert.Equal(0, rig.Engine.Cache.Size());
    }

    [Fact]
    public async Task A404ChainEndsInNoLyricsAndIsKeptFor24Hours()
    {
        using var rig = new LyricsRig(_ => FakeHandler.NotFound());
        Assert.Equal(Lyrics.Status.NotFound, (await rig.Find()).Status);
        var asked = rig.Count;
        Assert.Equal(2, asked); // get, search; the title was already clean
        rig.Restart(); // a new run of the dock: only the disk cache is left
        rig.Now += TimeSpan.FromHours(23);
        Assert.Equal(Lyrics.Status.NotFound, (await rig.Find()).Status);
        Assert.Equal(asked, rig.Count); // not asked again
        rig.Now += TimeSpan.FromHours(2); // 25 h after the first answer
        await rig.Find();
        Assert.True(rig.Count > asked);
    }

    [Fact]
    public async Task ARawTitleIsTriedOnceAndThenTheLookupStops()
    {
        using var rig = new LyricsRig(seen => seen.Uri.AbsolutePath == "/api/search" ? FakeHandler.Json("[]") : FakeHandler.NotFound());
        var result = await rig.Find("Beyonce - Halo (Official Video)", "BeyonceVEVO");
        Assert.Equal(Lyrics.Status.NotFound, result.Status);
        Assert.Equal(3, rig.Count);
        Assert.Equal("/api/get", rig.Handler.Requests[0].Uri.AbsolutePath);
        Assert.Contains("track_name=Halo", Query(rig.Handler.Requests[0]));
        Assert.Contains("q=Beyonce%20-%20Halo%20%28Official%20Video%29", Query(rig.Handler.Requests[2]));
    }

    [Fact]
    public async Task SearchPicksTheEntryWithinThreeSecondsAndTheRightArtist()
    {
        const string list = """
        [{"trackName":"Halo","artistName":"Someone Else","duration":261,"syncedLyrics":"[00:01.00] wrong artist"},
         {"trackName":"Halo","artistName":"Beyonce","duration":300,"syncedLyrics":"[00:01.00] wrong length"},
         {"trackName":"Halo","artistName":"Beyonce","duration":263,"syncedLyrics":"[00:01.00] right"}]
        """;
        using var rig = new LyricsRig(seen => seen.Uri.AbsolutePath == "/api/get" ? FakeHandler.NotFound() : FakeHandler.Json(list));
        Assert.Equal("right", Assert.Single((await rig.Find()).Lines).Text);
    }

    [Fact]
    public void TheDurationMustFitWithinThreeSeconds()
    {
        var items = new[] { new Lyrics.Candidate("Halo", "B", 265, "[00:01] a", null) };
        Assert.Null(Lyrics.Choose(items, "Halo", "B", 261));
        Assert.NotNull(Lyrics.Choose(items, "Halo", "B", 262));
        Assert.NotNull(Lyrics.Choose(items, "Halo", "B", 0)); // no length from the player: the title decides
    }

    [Fact]
    public async Task InstrumentalIsAnAnswerAndIsKept()
    {
        const string body = """{"trackName":"Halo","artistName":"Beyonce","duration":261,"instrumental":true,"plainLyrics":null,"syncedLyrics":null}""";
        using var rig = new LyricsRig(_ => FakeHandler.Json(body));
        var result = await rig.Find();
        Assert.Equal(Lyrics.Status.Instrumental, result.Status);
        Assert.Empty(result.Lines);
        rig.Restart();
        Assert.Equal(Lyrics.Status.Instrumental, (await rig.Find()).Status);
        Assert.Equal(1, rig.Count);
    }

    [Fact]
    public async Task WordTimesComeFromTheLyricsfileWhenTheLibrarySaysTheyExist()
    {
        const string yaml = "version: '1.0'\nlines:\n  - text: 'Hello big world'\n    start_ms: 10000\n    words:\n      - text: 'Hello '\n        start_ms: 10000\n      - text: 'big '\n        start_ms: 10500\n      - text: 'world'\n        start_ms: 11200\nplain: |\n  Hello big world\n";
        var body = System.Text.Json.JsonSerializer.Serialize(new { trackName = "Halo", artistName = "Beyonce", duration = 261, hasWordSync = true, syncedLyrics = "[00:10.00] Hello big world", lyricsfile = yaml });
        using var rig = new LyricsRig(_ => FakeHandler.Json(body));
        var line = Assert.Single((await rig.Find()).Lines);
        Assert.Equal(new[] { 10d, 10.5, 11.2 }, line.Words!.Select(w => w.Seconds));
    }

    [Fact]
    public async Task PlainLyricsAreUsedWhenThereAreNoTimes()
    {
        const string body = """{"trackName":"Halo","artistName":"Beyonce","duration":261,"plainLyrics":"one\ntwo","syncedLyrics":null}""";
        using var rig = new LyricsRig(_ => FakeHandler.Json(body));
        var lines = (await rig.Find()).Lines;
        Assert.Equal(2, lines.Length);
        Assert.All(lines, l => Assert.Equal(-1, l.Seconds));
    }

    [Fact]
    public async Task RetryAfterIsHonouredWithJitterAndTheRequestIsRepeatedOnce()
    {
        var calls = 0;
        using var rig = new LyricsRig(_ => ++calls == 1 ? FakeHandler.Busy(HttpStatusCode.TooManyRequests, 2) : FakeHandler.Json(LyricsRig.Synced));
        Assert.Equal(Lyrics.Status.Found, (await rig.Find()).Status);
        Assert.Equal(2, rig.Count);
        // 2 s plus 30 % jitter at 0.5 = 2.3 s
        Assert.Contains(rig.Waits, w => Math.Abs(w.TotalSeconds - 2.3) < 0.01);
        Assert.All(rig.Waits, w => Assert.True(w <= TimeSpan.FromSeconds(2.6)));
    }

    [Fact]
    public async Task ALongRetryAfterFailsAtOnceAndBlocksLaterSongsToo()
    {
        using var rig = new LyricsRig(_ => FakeHandler.Busy(HttpStatusCode.ServiceUnavailable, 30));
        Assert.Equal(Lyrics.Status.Unavailable, (await rig.Find()).Status);
        Assert.Equal(1, rig.Count);
        Assert.Equal(Lyrics.Status.Unavailable, (await rig.Find("Other", "Someone")).Status);
        Assert.Equal(1, rig.Count); // a second song inside the 30 s sends nothing
        rig.Now += TimeSpan.FromSeconds(40);
        await rig.Find("Other", "Someone");
        Assert.Equal(2, rig.Count);
    }

    [Fact]
    public async Task ABusyAnswerIsNeverKeptAsNoLyrics()
    {
        using var rig = new LyricsRig(_ => FakeHandler.Busy(HttpStatusCode.TooManyRequests, 60));
        await rig.Find();
        Assert.Equal(0, rig.Engine.Cache.Size());
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task OtherErrorsAreNotKeptEither(HttpStatusCode status)
    {
        using var rig = new LyricsRig(_ => FakeHandler.Json("{}", status));
        Assert.Equal(Lyrics.Status.Unavailable, (await rig.Find()).Status);
        Assert.Equal(0, rig.Engine.Cache.Size());
    }

    [Fact]
    public async Task AnAnswerThatIsNotJsonIsNeverParsed()
    {
        using var rig = new LyricsRig(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>blocked</html>", System.Text.Encoding.UTF8, "text/html") });
        Assert.Equal(Lyrics.Status.Unavailable, (await rig.Find()).Status);
        using var broken = new LyricsRig(_ => FakeHandler.Json("{not json"));
        Assert.Equal(Lyrics.Status.Unavailable, (await broken.Find()).Status);
    }

    [Fact]
    public async Task ARecordWithOddFieldTypesIsSurvived()
    {
        const string body = """[{"trackName":"Halo","artistName":null,"duration":"long","syncedLyrics":5,"plainLyrics":"text"}]""";
        using var rig = new LyricsRig(seen => seen.Uri.AbsolutePath == "/api/get" ? FakeHandler.NotFound() : FakeHandler.Json(body));
        Assert.Equal(Lyrics.Status.Found, (await rig.Find()).Status);
    }

    [Fact]
    public async Task ALocalFileComesBeforeTheNetwork()
    {
        using var rig = new LyricsRig(_ => FakeHandler.Json(LyricsRig.Synced)) { Local = [new Lyrics.Line(1, "from disk")] };
        Assert.Equal("from disk", Assert.Single((await rig.Find()).Lines).Text);
        Assert.Equal(0, rig.Count);
    }

    [Fact]
    public async Task TheSameSongAskedTwiceAtOnceIsLookedUpOnce()
    {
        var release = new TaskCompletionSource();
        using var rig = new LyricsRig(new FakeHandler(async (_, token) => { await release.Task.WaitAsync(token); return FakeHandler.Json(LyricsRig.Synced); }));
        var first = rig.Find();
        var second = rig.Find();
        while (rig.Count == 0) await Task.Delay(5);
        release.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(1, rig.Count);
    }

    [Fact]
    public async Task RequestsGoOutOneAtATime()
    {
        using var rig = new LyricsRig(new FakeHandler(async (_, _) => { await Task.Delay(20); return FakeHandler.NotFound(); }));
        await Task.WhenAll(rig.Find("A", "X"), rig.Find("B", "Y"), rig.Find("C", "Z"));
        Assert.Equal(1, rig.Handler.MostAtOnce);
    }

    [Fact]
    public async Task ClearingTheCacheMakesTheNextLookupAskAgain()
    {
        using var rig = new LyricsRig(_ => FakeHandler.Json(LyricsRig.Synced));
        await rig.Find();
        rig.Restart();
        await rig.Find();
        Assert.Equal(1, rig.Count);
        Assert.True(rig.Engine.ClearCache() >= 1);
        await rig.Find();
        Assert.Equal(2, rig.Count);
    }
}
