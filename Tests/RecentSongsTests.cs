using System.IO;
using System.IO.Compression;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class RecentSongsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "recent-songs-test-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private RecentSongs Store(int songs = RecentSongs.DefaultMaximumSongs, long bytes = RecentSongs.DefaultMaximumBytes) => new(_folder, () => _now, songs, bytes);

    private static BitmapSource Art(byte shade, int size = 600)
    {
        var pixels = new byte[size * size * 4];
        new Random(shade).NextBytes(pixels);
        var art = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgr32, null, pixels, size * 4);
        art.Freeze();
        return art;
    }

    private string[] Covers() => Directory.GetFiles(_folder, "*.jpg");
    private string List => Path.Combine(_folder, "songs.json");

    [Fact]
    public void ASongAndItsCoverComeBackAfterARestart()
    {
        var store = Store();
        Assert.True(store.Remember("Halo", "Beyoncé", "I Am", "Chrome", 261.4, Art(1)));
        store.Link(RecentSongs.KeyOf("Halo", "Beyoncé"), "dQw4w9WgXcQ", null);
        var song = Assert.Single(Store().All());
        Assert.Equal(("Halo", "Beyoncé", "I Am", "Chrome", 261, "dQw4w9WgXcQ"), (song.Title, song.Artist, song.Album, song.Player, song.Seconds, song.Video));
        var cover = Assert.IsType<BitmapImage>(Store().LoadCover(song, 96));
        Assert.Equal(96, cover.PixelWidth);
        using var file = File.OpenRead(Assert.Single(Covers()));
        Assert.Equal(256, BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).PixelWidth);
    }

    [Fact]
    public void NothingIsWrittenWhenNothingChanged()
    {
        var store = Store();
        var art = Art(1, 64);
        store.Remember("a", "b", "", "Spotify", 100, art);
        var written = File.GetLastWriteTimeUtc(List);
        _now += TimeSpan.FromMinutes(30);
        Assert.False(store.Remember("a", "b", "", "Spotify", 100, art));
        Assert.False(store.Remember("a", "b", "", "Spotify", 0, null));
        Assert.Equal(written, File.GetLastWriteTimeUtc(List));
        _now += TimeSpan.FromHours(2);
        Assert.True(store.Remember("a", "b", "", "Spotify", 100, art)); // played again: its 30 days start over
    }

    [Fact]
    public void ALiveStreamsGrowingLengthIsNotWrittenEveryTime()
    {
        var store = Store();
        store.Remember("live", "a", "", "Chrome", 100, null);
        var written = File.GetLastWriteTimeUtc(List);
        Assert.False(store.Remember("live", "a", "", "Chrome", 160, null));
        Assert.Equal(written, File.GetLastWriteTimeUtc(List));
        Assert.Equal(160, store.All()[0].Seconds);
    }

    [Fact]
    public void TheSamePictureDecodedTwiceIsOneFile()
    {
        var store = Store();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Art(1)));
        var bytes = new MemoryStream();
        encoder.Save(bytes);
        BitmapImage Decode()
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 300; // as the music card and the media hub both do
            image.StreamSource = new MemoryStream(bytes.ToArray());
            image.EndInit();
            image.Freeze();
            return image;
        }
        store.Remember("a", "b", "", "Chrome", 1, Decode());
        Assert.False(store.Remember("a", "b", "", "Chrome", 1, Decode()));
        Assert.Single(Covers());
    }

    [Fact]
    public void SongsOfOneAlbumShareTheirCoverFile()
    {
        var store = Store();
        var art = Art(1, 64);
        store.Remember("one", "b", "x", "Spotify", 1, art);
        store.Remember("two", "b", "x", "Spotify", 1, art);
        Assert.All(store.All(), s => Assert.NotNull(s.Cover));
        Assert.Single(Covers());
    }

    [Fact]
    public async Task ASongGoes30DaysAfterItWasLastPlayed()
    {
        var store = Store();
        store.Remember("old", "a", "", "Spotify", 1, Art(1, 64));
        store.Remember("kept", "a", "", "Spotify", 1, null);
        _now += TimeSpan.FromDays(20);
        store.Remember("old2", "a", "", "Spotify", 1, null);
        store.Remember("kept", "a", "", "Spotify", 1, null);
        _now += TimeSpan.FromDays(11);
        Assert.Equal(["kept", "old2"], store.All().Select(s => s.Title));
        var reopened = Store();
        Assert.Equal(2, reopened.All().Count);
        await reopened.Idle; // the queued tidy-up: the expired song and its cover leave the disk
        Assert.DoesNotContain("\"old\"", File.ReadAllText(List));
        Assert.Empty(Covers());
    }

    [Fact]
    public void TheOldestGoFirstPastTheCountAndTheSizeLimit()
    {
        var store = Store(songs: 3);
        for (var i = 0; i < 5; i++) store.Remember("s" + i, "a", "", "Spotify", 1, Art((byte)i, 64));
        Assert.Equal(["s4", "s3", "s2"], store.All().Select(s => s.Title));
        Assert.Equal(3, Covers().Length);
        var one = new FileInfo(Covers()[0]).Length;
        var small = Store(bytes: one * 2 + one / 2);
        small.Remember("s5", "a", "", "Spotify", 1, Art(5, 64));
        Assert.Equal(["s5", "s4"], small.All().Select(s => s.Title));
        Assert.Equal(2, Covers().Length);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("null")]
    [InlineData("{\"V\":1}")]
    [InlineData("{\"V\":9,\"Songs\":[]}")]
    public void ACorruptListIsDroppedAndTheStoreGoesOn(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(List, content);
        var store = Store();
        Assert.Empty(store.All());
        Assert.True(store.Remember("a", "", "", null, 0, null));
        Assert.Single(Store().All());
    }

    [Fact]
    public void WhatTheFileClaimsIsNotTrusted()
    {
        Directory.CreateDirectory(_folder);
        var at = _now.ToUnixTimeSeconds();
        File.WriteAllText(List, "{\"V\":1,\"Songs\":[null,{\"Title\":null,\"At\":" + at + "},{\"Title\":\"x\",\"At\":99999999999999},"
            + "{\"Title\":\"t\",\"Artist\":null,\"At\":" + at + ",\"Cover\":\"..\\\\..\\\\secret.jpg\",\"Video\":\"abc&list=1\"}]}");
        var song = Assert.Single(Store().All());
        Assert.Equal(("t", "", null, null), (song.Title, song.Artist, song.Cover, song.Video));
        Assert.Null(Store().LoadCover(song with { Cover = "..\\x.jpg" }, 96));
    }

    [Fact]
    public async Task ClearDeletesEverythingAndTheWritesStillWaiting()
    {
        var store = Store();
        store.Remember("a", "b", "", "Spotify", 1, Art(1, 64));
        var changes = 0;
        store.Changed += () => changes++;
        for (var i = 0; i < 20; i++) store.Record("queued" + i, "b", "", "Spotify", 1, null);
        store.Clear();
        await store.Idle;
        Assert.True(changes > 0);
        // A write that ran before the clear is gone with it; one still waiting was dropped.
        Assert.Empty(store.All());
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task ArtIsSavedFromABackgroundThread()
    {
        var store = Store();
        store.Record("a", "b", "", "Spotify", 1, Art(1, 64));
        await store.Idle;
        Assert.NotNull(Assert.Single(store.All()).Cover);
    }

    [Fact]
    public void TheHistoryIsNeverInASettingsBackup()
    {
        Store().Remember("a", "b", "", "Spotify", 1, null);
        var data = Path.GetDirectoryName(List)!;
        File.WriteAllText(Path.Combine(data, "settings.json"), "{}");
        var zip = Path.Combine(data, "backup.zip");
        SettingsBackup.Export(data, zip);
        using var open = ZipFile.OpenRead(zip);
        Assert.Equal(["settings.json"], open.Entries.Select(e => e.FullName));
    }
}
