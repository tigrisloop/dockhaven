using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class LyricsCacheTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lyrics-cache-test-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private LyricsCache Cache(long maximumBytes = LyricsCache.DefaultMaximumBytes) => new(_folder, () => _now, maximumBytes);
    private static Lyrics.Result Found(string text = "line") => new(Lyrics.Status.Found, [new Lyrics.Line(1.5, text, [new Lyrics.Word(1.5, text)])]);

    [Fact]
    public void AnAnswerComesBackWithItsWords()
    {
        var cache = Cache();
        var key = LyricsCache.Key("Beyoncé", "Halo", 261.2);
        cache.Put(key, Found("Halo"));
        var hit = cache.TryGet(key)!;
        Assert.Equal(Lyrics.Status.Found, hit.Status);
        Assert.Equal("Halo", hit.Lines[0].Words![0].Text);
    }

    [Fact]
    public void TheKeyIgnoresMarksCaseAndSpacing() =>
        Assert.Equal(LyricsCache.Key("Beyoncé", "Halo!", 261), LyricsCache.Key("BEYONCE", "halo", 261.4));

    [Fact]
    public void NoLyricsExpireAfter24HoursAndFoundOnesAfter30Days()
    {
        var cache = Cache();
        cache.Put("none", Lyrics.Result.NotFound);
        cache.Put("found", Found());
        _now += TimeSpan.FromHours(23);
        Assert.NotNull(cache.TryGet("none"));
        _now += TimeSpan.FromHours(2);
        Assert.Null(cache.TryGet("none"));
        _now += TimeSpan.FromDays(31);
        Assert.Null(cache.TryGet("found"));
    }

    [Fact]
    public void UsingFoundLyricsGivesThemAnother30Days()
    {
        var cache = Cache();
        cache.Put("found", Found());
        for (var i = 0; i < 3; i++)
        {
            _now += TimeSpan.FromDays(29);
            Assert.NotNull(cache.TryGet("found"));
        }
        _now += TimeSpan.FromDays(31);
        Assert.Null(cache.TryGet("found"));
    }

    [Fact]
    public void LyricsThatCannotBeRenewedStillShow()
    {
        var cache = Cache();
        cache.Put("found", Found());
        _now += TimeSpan.FromDays(2);
        var file = Assert.Single(new DirectoryInfo(_folder).GetFiles("*.json"));
        file.IsReadOnly = true;
        try { Assert.NotNull(cache.TryGet("found")); }
        finally { file.IsReadOnly = false; }
    }

    [Fact]
    public void UsingASongAlsoKeepsItsLengthUnknownCopy()
    {
        var cache = Cache();
        cache.Put(LyricsCache.Key("a", "b", 200), Found());
        _now += TimeSpan.FromDays(29);
        Assert.NotNull(cache.TryGet(LyricsCache.Key("a", "b", 200)));
        _now += TimeSpan.FromDays(29);
        Assert.NotNull(cache.TryGet(LyricsCache.Key("a", "b", 0)));
    }

    [Fact]
    public void ALengthAFewSecondsOffStillFindsTheSongButNotItsNoLyrics()
    {
        var cache = Cache();
        cache.Put(LyricsCache.Key("a", "song", 200), Found());
        cache.Put(LyricsCache.Key("a", "quiet", 200), Lyrics.Result.NotFound);
        Assert.NotNull(cache.TryGet(LyricsCache.Key("a", "song", 202)));
        Assert.Null(cache.TryGet(LyricsCache.Key("a", "song", 210)));
        Assert.Null(cache.TryGet(LyricsCache.Key("a", "quiet", 201)));
    }

    [Fact]
    public void FilesUnusedFor30DaysAreTrimmed()
    {
        var cache = Cache();
        cache.Put("x", Found());
        foreach (var file in new DirectoryInfo(_folder).GetFiles()) file.LastWriteTimeUtc = DateTime.UtcNow.AddDays(-31);
        cache.Trim();
        Assert.Equal(0, cache.Size());
    }

    [Fact]
    public void AFailureIsNeverKept()
    {
        var cache = Cache();
        cache.Put("x", Lyrics.Result.Unavailable);
        Assert.Null(cache.TryGet("x"));
        Assert.Equal(0, cache.Size());
    }

    [Fact]
    public void TheOldestFilesGoFirstWhenTheFolderIsTooBig()
    {
        var cache = Cache(maximumBytes: 1500);
        for (var i = 0; i < 4; i++)
        {
            cache.Put("song" + i, Found(new string('x', 300)));
            foreach (var file in new DirectoryInfo(_folder).GetFiles("*.json"))
                if (file.LastWriteTimeUtc > DateTime.UtcNow.AddMinutes(-1)) file.LastWriteTimeUtc = DateTime.UtcNow.AddHours(-(10 - i)); // song0 oldest
        }
        cache.Put("song4", Found(new string('x', 300)));
        cache.Trim();
        Assert.True(cache.Size() <= 1500);
        Assert.Null(cache.TryGet("song0"));
        Assert.NotNull(cache.TryGet("song4"));
    }

    [Fact]
    public void ACorruptFileIsIgnored()
    {
        var cache = Cache();
        cache.Put("x", Found());
        foreach (var file in new DirectoryInfo(_folder).GetFiles()) File.WriteAllText(file.FullName, "{ broken");
        Assert.Null(cache.TryGet("x"));
    }

    [Fact]
    public void ClearRemovesEverything()
    {
        var cache = Cache();
        cache.Put("a", Found());
        cache.Put("b", Found());
        Assert.Equal(2, cache.Clear());
        Assert.Equal(0, cache.Size());
    }
}

public class LyricsOfflineTests
{
    [Fact]
    public async Task KeptLyricsShowOfflineWhateverLengthThePlayerReports()
    {
        var offline = false;
        using var rig = new LyricsRig(_ => offline ? throw new System.Net.Http.HttpRequestException("offline") : FakeHandler.Json(LyricsRig.Synced));
        Assert.Equal(Lyrics.Status.Found, (await rig.Find(seconds: 200)).Status);
        offline = true;
        foreach (var length in new[] { 0d, 320 })
        {
            rig.Restart();
            Assert.Equal(Lyrics.Status.Found, (await rig.Find(seconds: length)).Status);
            // And again in the same run, after the failed request.
            Assert.Equal(Lyrics.Status.Found, (await rig.Find(seconds: length)).Status);
        }
    }
}
