using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class WallpaperLibraryTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-library-");
    private string LibraryFile => Path.Combine(_folder.FullName, "wallpaper-library.json");

    public void Dispose() => _folder.Delete(recursive: true);

    private static VideoFacts Facts(int width = 3840, int height = 2160) => new(width, height, 15, 24_000_000, 30);

    private string Video(string name)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllText(path, "video");
        return path;
    }

    private WallpaperLibrary NewLibrary() => new(LibraryFile);

    // ---- library store

    [Fact]
    public void SaveAndLoadKeepVideosFavoritesChoicesAndPlaylists()
    {
        var library = NewLibrary();
        var a = library.Add(Video("a.mp4"), Facts(), Now);
        var b = library.Add(Video("b.mp4"), Facts(1920, 1080), Now);
        library.SetFavorite(a.Id, true);
        library.MarkUsed(b.Id, Now);
        library.Assign("path:monitor-1", "Left display", a.Id, WallpaperFit.Fit);
        var playlist = library.AddPlaylist("Evening");
        playlist.VideoIds.AddRange([a.Id, b.Id]);
        playlist.Shuffle = true;
        playlist.Layout = PlaylistLayout.DifferentOnEach;
        Assert.Null(library.Save());

        var loaded = WallpaperLibrary.Load(LibraryFile);

        Assert.Null(loaded.LoadError);
        Assert.Equal(2, loaded.Videos.Count);
        Assert.True(loaded.Video(a.Id)!.Favorite);
        Assert.Equal(1920, loaded.Video(b.Id)!.Width);
        Assert.Equal(WallpaperFit.Fit, loaded.ChoiceFor("path:monitor-1")!.Fit);
        Assert.Equal("Left display", loaded.ChoiceFor("path:monitor-1")!.Label);
        var restored = loaded.Data.Playlists.Single();
        Assert.True(restored.Shuffle);
        Assert.Equal(PlaylistLayout.DifferentOnEach, restored.Layout);
        Assert.Equal([a.Id, b.Id], restored.VideoIds);
    }

    [Fact]
    public void MissingFileGivesAnEmptyLibrary()
    {
        var loaded = WallpaperLibrary.Load(LibraryFile);
        Assert.Empty(loaded.Videos);
        Assert.Null(loaded.LoadError);
    }

    [Fact]
    public void AnUnreadableFileIsKeptAsideAndTheLibraryStartsEmpty()
    {
        File.WriteAllText(LibraryFile, "{ this is not json");

        var loaded = WallpaperLibrary.Load(LibraryFile);

        Assert.NotNull(loaded.LoadError);
        Assert.Empty(loaded.Videos);
        Assert.True(File.Exists(LibraryFile + ".unreadable"));
    }

    [Fact]
    public void LoadDropsChoicesAndPlaylistEntriesForVideosThatAreNoLonger()
    {
        File.WriteAllText(LibraryFile, """
            {"Videos":[{"Id":"v1","Path":"C:\\x\\one.mp4","Name":"one"}],
             "Displays":{"path:a":{"VideoId":"v1","Fit":"Fill"},"path:b":{"VideoId":"gone","Fit":"Fit"}},
             "Playlists":[{"Id":"p","Name":"P","VideoIds":["v1","gone"]}],"ActivePlaylistId":"nope"}
            """);

        var loaded = WallpaperLibrary.Load(LibraryFile);

        Assert.NotNull(loaded.ChoiceFor("path:a"));
        Assert.Null(loaded.ChoiceFor("path:b"));
        Assert.Equal(["v1"], loaded.Data.Playlists.Single().VideoIds);
        Assert.Null(loaded.Data.ActivePlaylistId);
    }

    [Fact]
    public void AddingTheSameFileTwiceKeepsOneEntry()
    {
        var library = NewLibrary();
        var path = Video("same.mp4");
        var first = library.Add(path, Facts(), Now);
        var second = library.Add(path.ToUpperInvariant(), Facts(1920, 1080), Now);

        Assert.Same(first, second);
        Assert.Single(library.Videos);
        Assert.Equal(1920, first.Width);
    }

    [Fact]
    public void RemovingAnEntryNeverDeletesTheUsersFileAndClearsItsUses()
    {
        var library = NewLibrary();
        var path = Video("keep.mp4");
        var other = library.Add(Video("other.mp4"), Facts(), Now);
        var video = library.Add(path, Facts(), Now);
        library.Assign("path:d1", "D1", video.Id, WallpaperFit.Fill);
        library.AddPlaylist("List").VideoIds.AddRange([video.Id, other.Id]);

        Assert.True(library.Remove(video.Id));

        Assert.True(File.Exists(path));
        Assert.Null(library.Video(video.Id));
        Assert.Null(library.ChoiceFor("path:d1"));
        Assert.Equal([other.Id], library.Data.Playlists.Single().VideoIds);
        Assert.False(library.Remove(video.Id));
    }

    [Fact]
    public void LocatePointsAMovedEntryAtItsNewPlaceAndKeepsItsChoices()
    {
        var library = NewLibrary();
        var video = library.Add(Path.Combine(_folder.FullName, "old", "clip.mp4"), Facts(), Now);
        library.Assign("path:d1", "D1", video.Id, WallpaperFit.Fit);
        var moved = Video("clip-moved.mp4");

        Assert.True(library.Locate(video.Id, moved, Facts(1920, 1080)));

        Assert.Equal(moved, library.Video(video.Id)!.Path);
        Assert.Equal(1920, library.Video(video.Id)!.Width);
        Assert.Equal(video.Id, library.ChoiceFor("path:d1")!.VideoId);
        Assert.False(library.Locate("unknown", moved, Facts()));
    }

    [Fact]
    public void FavoritesRecentAndSearchFilterTheList()
    {
        var library = NewLibrary();
        var sky = library.Add(Video("night-sky.mp4"), Facts(), Now);
        var sea = library.Add(Video("Ocean Waves.mp4"), Facts(), Now.AddMinutes(1));
        var fire = library.Add(Video("fire.mp4"), Facts(), Now.AddMinutes(2));
        library.SetFavorite(sea.Id, true);
        library.MarkUsed(sky.Id, Now.AddHours(1));
        library.MarkUsed(fire.Id, Now.AddHours(2));

        Assert.Equal([sea.Id], library.Favorites().Select(v => v.Id));
        Assert.Equal([fire.Id, sky.Id], library.Recent().Select(v => v.Id));
        Assert.Equal([sea.Id], library.Search("ocean").Select(v => v.Id));
        Assert.Equal([fire.Id, sea.Id, sky.Id], library.Search("").Select(v => v.Id));
        Assert.Empty(library.Search("night", favoritesOnly: true));
        Assert.Single(library.Recent(1));
    }

    [Fact]
    public void RestorePreviousBringsBackTheChoicesBeforeTheLastChangeAndUndoesItself()
    {
        var library = NewLibrary();
        var a = library.Add(Video("a.mp4"), Facts(), Now);
        var b = library.Add(Video("b.mp4"), Facts(), Now);
        library.Assign("path:d1", "D1", a.Id, WallpaperFit.Fill);
        library.Assign("path:d1", "D1", b.Id, WallpaperFit.Span);

        Assert.True(library.RestorePrevious("main.mp4", out _));
        Assert.Equal(a.Id, library.ChoiceFor("path:d1")!.VideoId);
        Assert.Equal(WallpaperFit.Fill, library.ChoiceFor("path:d1")!.Fit);

        Assert.True(library.RestorePrevious("main.mp4", out _));
        Assert.Equal(b.Id, library.ChoiceFor("path:d1")!.VideoId);
    }

    [Fact]
    public void RestorePreviousBringsBackTheSingleFileFromBeforeTheLibraryExisted()
    {
        var library = NewLibrary();
        var y = library.Add(Video("y.mp4"), Facts(), Now);
        Assert.False(library.CanRestorePrevious(@"C:\old\x.mp4"));

        // The user had x.mp4 as their wallpaper; they pick y.mp4 for the main display.
        library.NoteMainPath(@"C:\old\x.mp4");
        library.Assign("path:main", "Main", y.Id, WallpaperFit.Fill);
        var mainNow = y.Path;
        Assert.True(library.CanRestorePrevious(mainNow));

        Assert.True(library.RestorePrevious(mainNow, out var restored));
        Assert.Equal(@"C:\old\x.mp4", restored);
        Assert.Null(library.ChoiceFor("path:main"));

        // And once more: the undo of the undo.
        Assert.True(library.RestorePrevious(restored, out var again));
        Assert.Equal(mainNow, again);
        Assert.NotNull(library.ChoiceFor("path:main"));
    }

    [Fact]
    public void RestoringAChangeOnASecondDisplayLeavesTheMainDisplayFileAlone()
    {
        var library = NewLibrary();
        var video = library.Add(Video("side.mp4"), Facts(), Now);
        var main = @"C:\walls\main.mp4";

        library.NoteMainPath(main);
        library.Assign("path:second", "Second", video.Id, WallpaperFit.Fit);

        Assert.True(library.RestorePrevious(main, out var restored));
        Assert.Equal(main, restored);
        Assert.Null(library.ChoiceFor("path:second"));
    }

    [Fact]
    public void RemovingAVideoAlsoTakesItOutOfWhatRestorePreviousWouldBringBack()
    {
        var library = NewLibrary();
        var keep = library.Add(Video("keep.mp4"), Facts(), Now);
        var gone = library.Add(Video("gone.mp4"), Facts(), Now);
        library.Assign("path:d1", "D1", gone.Id, WallpaperFit.Fill);
        library.Assign("path:d1", "D1", keep.Id, WallpaperFit.Fill);
        library.Assign("path:d2", "D2", gone.Id, WallpaperFit.Fill);

        library.Remove(gone.Id);

        Assert.DoesNotContain(library.Data.Previous.Values, c => c.VideoId == gone.Id);
        Assert.DoesNotContain(library.Data.Displays.Values, c => c.VideoId == gone.Id);
    }

    [Fact]
    public void ChoicesOfADisplayThatIsUnpluggedAreKeptAndFoundAgainByItsKey()
    {
        var library = NewLibrary();
        var video = library.Add(Video("wall.mp4"), Facts(), Now);
        library.Assign("path:side-monitor", "Side", video.Id, WallpaperFit.Fit);
        library.Assign("path:main-monitor", "Main", video.Id, WallpaperFit.Fill);
        Func<string, bool> playable = File.Exists;

        // Only the main display is connected: the side display's entry stays untouched.
        var connected = library.Resolve(["path:main-monitor"], playable);
        Assert.Single(connected);
        Assert.NotNull(library.ChoiceFor("path:side-monitor"));

        // It comes back, in another position: it is found by its key, not by an index.
        var back = library.Resolve(["path:side-monitor", "path:main-monitor"], playable);
        Assert.Equal(WallpaperFit.Fit, back["path:side-monitor"].Fit);
        Assert.Equal(WallpaperFit.Fill, back["path:main-monitor"].Fit);
    }

    [Fact]
    public void ADisplayWhoseFileIsGoneIsLeftOutSoTheLastBackgroundStays()
    {
        var library = NewLibrary();
        var video = library.Add(Path.Combine(_folder.FullName, "missing.mp4"), Facts(), Now);
        library.Assign("path:d1", "D1", video.Id, WallpaperFit.Fill);

        Assert.Empty(library.Resolve(["path:d1"], File.Exists));
        Assert.NotNull(library.ChoiceFor("path:d1"));
    }

    // ---- playlists in the library

    private (WallpaperLibrary Library, string[] Ids) PlaylistLibrary(PlaylistLayout layout, bool shuffle = false)
    {
        var library = NewLibrary();
        var ids = new[] { "a.mp4", "b.mp4", "c.mp4" }.Select(n => library.Add(Video(n), Facts(), Now).Id).ToArray();
        var playlist = library.AddPlaylist("Mix");
        playlist.VideoIds.AddRange(ids);
        playlist.Layout = layout;
        playlist.Shuffle = shuffle;
        playlist.IntervalMinutes = 10;
        library.ActivatePlaylist(playlist.Id, Now);
        return (library, ids);
    }

    [Fact]
    public void ARunningPlaylistDecidesWhatEachDisplayShows()
    {
        var (library, ids) = PlaylistLibrary(PlaylistLayout.DifferentOnEach);
        var result = library.Resolve(["path:d1", "path:d2"], File.Exists);

        Assert.Equal(ids[0], result["path:d1"].Video.Id);
        Assert.Equal(ids[1], result["path:d2"].Video.Id);
    }

    [Fact]
    public void SpanLayoutPlaysOneVideoAcrossAllDisplays()
    {
        var (library, ids) = PlaylistLibrary(PlaylistLayout.SpanAll);
        var result = library.Resolve(["path:d1", "path:d2"], File.Exists);

        Assert.All(result.Values, pick => Assert.Equal((ids[0], WallpaperFit.Span), (pick.Video.Id, pick.Fit)));
    }

    [Fact]
    public void RotationAdvancesAfterTheIntervalOnly()
    {
        var (library, ids) = PlaylistLibrary(PlaylistLayout.SameOnAll);

        Assert.False(library.RotationDue(Now.AddMinutes(9), File.Exists));
        Assert.True(library.RotationDue(Now.AddMinutes(10), File.Exists));
        library.AdvancePlaylist(Now.AddMinutes(10), File.Exists);

        Assert.Equal(ids[1], library.Resolve(["path:d1"], File.Exists)["path:d1"].Video.Id);
        Assert.False(library.RotationDue(Now.AddMinutes(15), File.Exists));
    }

    [Fact]
    public void ARotationSkipsVideosWhoseFileIsMissingAndNeverRotatesOnASingleVideo()
    {
        var (library, ids) = PlaylistLibrary(PlaylistLayout.SameOnAll);
        File.Delete(library.Video(ids[1])!.Path);
        File.Delete(library.Video(ids[2])!.Path);

        Assert.False(library.RotationDue(Now.AddDays(1), File.Exists));
        Assert.Equal(ids[0], library.Resolve(["path:d1"], File.Exists)["path:d1"].Video.Id);
    }

    [Fact]
    public void StoppingAPlaylistReturnsToTheDisplaysOwnChoices()
    {
        var (library, ids) = PlaylistLibrary(PlaylistLayout.SameOnAll);
        library.Assign("path:d1", "D1", ids[2], WallpaperFit.Fit);

        library.ActivatePlaylist(null, Now);
        var result = library.Resolve(["path:d1"], File.Exists);

        Assert.Equal((ids[2], WallpaperFit.Fit), (result["path:d1"].Video.Id, result["path:d1"].Fit));
    }

    // ---- playlist rules

    [Fact]
    public void OrderKeepsTheListOrShufflesTheSameWayForTheSameSeed()
    {
        string[] ids = ["a", "b", "c", "d", "e", "f"];

        Assert.Equal(ids, WallpaperPlaylist.Order(ids, false, 7));
        var first = WallpaperPlaylist.Order(ids, true, 7);
        Assert.Equal(first, WallpaperPlaylist.Order(ids, true, 7));
        Assert.Equal(ids.OrderBy(x => x), first.OrderBy(x => x));
        Assert.NotEqual(first, Enumerable.Range(1, 30).Select(seed => WallpaperPlaylist.Order(ids, true, seed)).First(o => !o.SequenceEqual(first)));
    }

    [Fact]
    public void PickGivesEachLayoutItsVideoPerDisplayAndWrapsAround()
    {
        string[] ids = ["a", "b", "c"];

        Assert.Equal(["b", "b"], WallpaperPlaylist.Pick(ids, false, 1, 1, 2, PlaylistLayout.SameOnAll));
        Assert.Equal(["c", "a", "b"], WallpaperPlaylist.Pick(ids, false, 1, 2, 3, PlaylistLayout.DifferentOnEach));
        Assert.Equal(["b", "b"], WallpaperPlaylist.Pick(ids, false, 1, 4, 2, PlaylistLayout.SpanAll));
        Assert.Empty(WallpaperPlaylist.Pick([], false, 1, 0, 2, PlaylistLayout.SameOnAll));
        Assert.Empty(WallpaperPlaylist.Pick(ids, false, 1, 0, 0, PlaylistLayout.SameOnAll));
    }

    [Fact]
    public void AdvanceWrapsAndReshufflesOncePerRound()
    {
        Assert.Equal((1, 5), WallpaperPlaylist.Advance(0, 5, 3, true));
        Assert.Equal((0, 6), WallpaperPlaylist.Advance(2, 5, 3, true));
        Assert.Equal((0, 5), WallpaperPlaylist.Advance(2, 5, 3, false));
        Assert.Equal((0, 5), WallpaperPlaylist.Advance(0, 5, 1, true));
    }

    [Fact]
    public void DueUsesTheIntervalAndClampsItToAMinute()
    {
        Assert.True(WallpaperPlaylist.Due(null, Now, 30));
        Assert.False(WallpaperPlaylist.Due(Now, Now.AddMinutes(29), 30));
        Assert.True(WallpaperPlaylist.Due(Now, Now.AddMinutes(30), 30));
        Assert.False(WallpaperPlaylist.Due(Now, Now.AddSeconds(30), 0));
        Assert.True(WallpaperPlaylist.Due(Now, Now.AddMinutes(1), -5));
    }

    // ---- display key

    [Fact]
    public void TheDevicePathIsTheKeyAndNeverTheDisplayNumber()
    {
        var key = WallpaperDisplayKey.Build(@"\\?\DISPLAY#GSM5B09#5&2C9E3F4&0&UID4352#{E6F07B5F-EE97-4A90-B076-33F57BF4EAA7}", new EdidInfo("GSM", 0x5B09, 1234));

        Assert.StartsWith("path:", key);
        Assert.Equal(key, WallpaperDisplayKey.Build(@"\\?\display#gsm5b09#5&2c9e3f4&0&uid4352#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}", null));
        Assert.DoesNotContain("DISPLAY1", key);
    }

    [Fact]
    public void WithoutAPathTheEdidManufacturerProductAndSerialAreUsed()
    {
        Assert.Equal("edid:GSM-5B09-000004D2", WallpaperDisplayKey.Build("", new EdidInfo("gsm", 0x5B09, 1234)));
        Assert.Equal("edid:GSM-5B09-000004D2", WallpaperDisplayKey.Build(null, new EdidInfo("GSM", 0x5B09, 1234)));
        Assert.NotEqual(WallpaperDisplayKey.Build(null, new EdidInfo("GSM", 0x5B09, 1)), WallpaperDisplayKey.Build(null, new EdidInfo("GSM", 0x5B09, 2)));
        Assert.Null(WallpaperDisplayKey.Build(null, null));
        Assert.Null(WallpaperDisplayKey.Build("  ", new EdidInfo("", 0, 0)));
    }

    private static byte[] Edid(string manufacturer, int product, uint serial)
    {
        var block = new byte[128];
        block[1] = block[2] = block[3] = block[4] = block[5] = block[6] = 0xFF;
        var packed = ((manufacturer[0] - 'A' + 1) << 10) | ((manufacturer[1] - 'A' + 1) << 5) | (manufacturer[2] - 'A' + 1);
        block[8] = (byte)(packed >> 8);
        block[9] = (byte)packed;
        block[10] = (byte)product;
        block[11] = (byte)(product >> 8);
        BitConverter.GetBytes(serial).CopyTo(block, 12);
        return block;
    }

    [Fact]
    public void EdidIsReadForManufacturerProductAndSerial()
    {
        var info = WallpaperDisplayKey.ParseEdid(Edid("DEL", 0xA0B1, 0x12345678));

        Assert.Equal(new EdidInfo("DEL", 0xA0B1, 0x12345678), info);
    }

    [Fact]
    public void ABrokenEdidGivesNothing()
    {
        Assert.Null(WallpaperDisplayKey.ParseEdid(null));
        Assert.Null(WallpaperDisplayKey.ParseEdid(new byte[8]));
        Assert.Null(WallpaperDisplayKey.ParseEdid(new byte[128])); // no header
        var noLetters = Edid("DEL", 1, 1);
        noLetters[8] = noLetters[9] = 0;
        Assert.Null(WallpaperDisplayKey.ParseEdid(noLetters));
    }

    [Fact]
    public void TheEdidRegistryPlaceComesFromTheDevicePath()
    {
        Assert.Equal(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\GSM5B09\5&2c9e3f4&0&UID4352\Device Parameters",
            WallpaperDisplayKey.EdidRegistryPath(@"\\?\DISPLAY#GSM5B09#5&2c9e3f4&0&UID4352#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}"));
        Assert.Null(WallpaperDisplayKey.EdidRegistryPath(""));
        Assert.Null(WallpaperDisplayKey.EdidRegistryPath(@"\\.\DISPLAY1"));
    }

    // ---- what is read from a video

    [Fact]
    public void SummaryNamesWhatIsKnownAndLeavesOutWhatIsNot()
    {
        Assert.Equal("3840 × 2160 · 4K · 0:15 · 30 fps · 22.9 MB",
            WallpaperProbe.Summary(new VideoFacts(3840, 2160, 15, 24_000_000, 30)).Replace(",", "."));
        Assert.Equal("1920 × 1080 · 1080p · 1:05:03 · 23.98 fps", WallpaperProbe.Summary(new VideoFacts(1920, 1080, 3903, 0, 23.976)).Replace(",", "."));
        Assert.Equal("", WallpaperProbe.Summary(default));
        Assert.Equal("120 KB", WallpaperProbe.Summary(new VideoFacts(0, 0, 0, 120 * 1024, 0)));
    }

    [Fact]
    public void ResolutionClassIgnoresOrientation()
    {
        Assert.Equal("4K", WallpaperProbe.ResolutionClass(3840, 2160));
        Assert.Equal("4K", WallpaperProbe.ResolutionClass(2160, 3840));
        Assert.Equal("1080p", WallpaperProbe.ResolutionClass(1920, 1080));
        Assert.Equal("720p", WallpaperProbe.ResolutionClass(1280, 720));
        Assert.Equal("", WallpaperProbe.ResolutionClass(640, 360));
        Assert.Equal("", WallpaperProbe.ResolutionClass(0, 0));
    }

    [Fact]
    public void WhenWindowsCannotReadAPropertyTheFallbackFillsTheGap()
    {
        var main = new VideoFacts(0, 0, 0, 0, 0);
        var fallback = new VideoFacts(0, 0, 0, 5000, 0);
        Assert.Equal(5000, WallpaperProbe.Merge(main, fallback).SizeBytes);

        var read = new VideoFacts(1920, 1080, 10, 1000, 24);
        Assert.Equal(read with { SizeBytes = 5000 }, WallpaperProbe.Merge(read with { SizeBytes = 0 }, fallback));
        Assert.Equal(read, WallpaperProbe.Merge(read, fallback));
    }

    [Fact]
    public void WindowsFrameRateIsInThousandthsOfAFrame()
    {
        Assert.Equal(29.97, WallpaperProbe.FrameRateFromWindows(29970u), 2);
        Assert.Equal(0, WallpaperProbe.FrameRateFromWindows(null));
        Assert.Equal(0, WallpaperProbe.FrameRateFromWindows("x"));
    }

    [Fact]
    public void FrameDropsOnlyCountAfterEnoughFramesAndAboveFivePercent()
    {
        Assert.False(WallpaperProbe.DropsTooMany(100, 299));
        Assert.False(WallpaperProbe.DropsTooMany(15, 300));
        Assert.True(WallpaperProbe.DropsTooMany(16, 300));
        Assert.False(WallpaperProbe.DropsTooMany(0, 3000));
    }

    [Fact]
    public void OnlyVideoFilesAreAccepted()
    {
        Assert.True(WallpaperProbe.IsVideoFile(@"C:\clips\A.MP4"));
        Assert.True(WallpaperProbe.IsVideoFile("b.webm"));
        Assert.False(WallpaperProbe.IsVideoFile("c.jpg"));
        Assert.False(WallpaperProbe.IsVideoFile("noextension"));
    }

    [Fact]
    public async Task ReadingAFileThatDoesNotExistGivesNothing()
    {
        Assert.Null(await WallpaperProbe.ReadAsync(Path.Combine(_folder.FullName, "nothing.mp4")));
    }

    [Fact]
    public async Task AFileWindowsCannotParseStillReportsItsSize()
    {
        var path = Video("not-really-a-video.mp4");

        var facts = await WallpaperProbe.ReadAsync(path);

        Assert.NotNull(facts);
        Assert.Equal(new FileInfo(path).Length, facts!.Value.SizeBytes);
        Assert.False(facts.Value.HasPicture);
    }
}

[Collection("WallpaperLibrary")]
public sealed class WallpaperLibraryPanelTests
{
    private static void OnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception ex) { failure = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    [Fact]
    public void ThePageBuildsWithVideosPlaylistsAndARememberedDisplayThatIsNotConnected()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-panel-");
        try
        {
            var library = new WallpaperLibrary(Path.Combine(folder.FullName, "library.json"));
            var file = Path.Combine(folder.FullName, "clip.mp4");
            File.WriteAllText(file, "x");
            var video = library.Add(file, new VideoFacts(1920, 1080, 12, 1000, 30), DateTime.UtcNow);
            library.Add(Path.Combine(folder.FullName, "moved.mp4"), default, DateTime.UtcNow); // a file that is gone
            library.Assign("path:unplugged-display", "Old monitor", video.Id, WallpaperFit.Fit);
            library.AddPlaylist("Mix").VideoIds.Add(video.Id);
            WallpaperLibrary.UseForTests(library);
            OnStaThread(() =>
            {
                var panel = new Dockhaven.WallpaperLibraryPanel(new System.Windows.Window(), _ => true, () => new Dockhaven.Models.DockSettings());
                panel.Measure(new System.Windows.Size(900, 2000));
                Assert.True(panel.DesiredSize.Height > 200);
            });
        }
        finally
        {
            WallpaperLibrary.UseForTests(null);
            folder.Delete(recursive: true);
        }
    }
}

public sealed class DisplayIdentityTests
{
    [Fact]
    public void ConnectedDisplaysHaveAStableKeyThatIsNeverTheirNumber()
    {
        var first = Dockhaven.Services.DisplayIdentity.Connected();
        var second = Dockhaven.Services.DisplayIdentity.Connected();

        Assert.Equal(first.Select(d => d.Key), second.Select(d => d.Key));
        Assert.All(first.Where(d => d.Key is not null), d => Assert.Matches("^(path|edid):", d.Key!));
        Assert.All(first, d => Assert.DoesNotContain("DISPLAY1", d.Key ?? "", StringComparison.OrdinalIgnoreCase));
    }
}
