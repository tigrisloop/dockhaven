using System.IO;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public sealed class WallpaperRobustnessTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-wallrobust-");
    private string LibraryFile => Path.Combine(_folder.FullName, "wallpaper-library.json");

    public void Dispose() => _folder.Delete(recursive: true);

    private static VideoFacts Facts() => new(1920, 1080, 15, 1_000_000, 30);

    // ---- ids become safe leaf names

    [Theory]
    [InlineData(@"..\..\evil")]
    [InlineData(@"C:\Windows\x")]
    [InlineData("a/b/c")]
    [InlineData(@"\\server\share\x")]
    [InlineData("")]
    [InlineData("..")]
    public void HostileIdsNeverLeaveTheThumbnailFolder(string id)
    {
        var folder = Path.Combine(_folder.FullName, "wallpaper-thumbs");
        var path = WallpaperLibrary.ThumbnailPath(folder, id);
        Assert.Equal(Path.GetFullPath(folder), Path.GetDirectoryName(Path.GetFullPath(path)));
        Assert.EndsWith(".thumb", path);
        var leaf = Path.GetFileName(path);
        Assert.DoesNotContain('\\', leaf);
        Assert.DoesNotContain('/', leaf);
        Assert.DoesNotContain(':', leaf);
    }

    [Fact]
    public void GeneratedIdsKeepTheirNameAndOtherIdsHashToTheSameLeafEveryTime()
    {
        var id = Guid.NewGuid().ToString("N");
        Assert.Equal(id, WallpaperLibrary.SafeLeaf(id));
        Assert.Equal(WallpaperLibrary.SafeLeaf(@"..\x"), WallpaperLibrary.SafeLeaf(@"..\x"));
        Assert.NotEqual(WallpaperLibrary.SafeLeaf(@"..\x"), WallpaperLibrary.SafeLeaf(@"..\y"));
    }

    // ---- normalised on load

    [Fact]
    public void NullLabelsNamesAndOutOfRangeValuesAreRepairedOnLoad()
    {
        File.WriteAllText(LibraryFile, """
        {
          "Videos": [ { "Id": "v1", "Path": "C:\\clips\\sunset.mp4", "Name": null, "Width": -5, "DurationSeconds": 1e30, "FrameRate": -2, "SizeBytes": -1 } ],
          "Playlists": [ { "Id": "p1", "Name": null, "VideoIds": [ "v1", null ], "Layout": 99, "IntervalMinutes": -10 } ],
          "Displays": { "path:a": { "VideoId": "v1", "Label": null, "Fit": -7 } }
        }
        """);
        var library = WallpaperLibrary.Load(LibraryFile);
        Assert.Null(library.LoadError);
        var video = library.Videos.Single();
        Assert.Equal("sunset", video.Name);
        Assert.Equal(0, video.Width);
        Assert.Equal(0, video.DurationSeconds);
        Assert.Equal(0, video.FrameRate);
        Assert.Equal(0, video.SizeBytes);
        var playlist = library.Data.Playlists.Single();
        Assert.Equal("", playlist.Name);
        Assert.Equal(PlaylistLayout.SameOnAll, playlist.Layout);
        Assert.Equal(WallpaperPlaylist.MinMinutes, playlist.IntervalMinutes);
        Assert.Equal(["v1"], playlist.VideoIds);
        var choice = library.ChoiceFor("path:a")!;
        Assert.Equal("", choice.Label);
        Assert.Equal(WallpaperFit.Fill, choice.Fit);
        Assert.Single(library.Search("sun")); // searching a repaired name no longer throws
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-3)]
    [InlineData(1e30)]
    public void AbsurdDurationsAreBoundedBeforeTheyBecomeATimeSpan(double seconds)
    {
        Assert.Equal(0, WallpaperProbe.BoundDuration(seconds));
        Assert.Equal("", WallpaperProbe.FormatDuration(seconds));
        Assert.Equal(15, WallpaperProbe.BoundDuration(15));
    }

    // ---- saving: commit only on success

    [Fact]
    public void AReadOnlyLibraryRollsTheChangeBackAndReportsTheError()
    {
        var blocker = Path.Combine(_folder.FullName, "not-a-folder");
        File.WriteAllText(blocker, "x");
        var library = new WallpaperLibrary(Path.Combine(blocker, "wallpaper-library.json")); // its folder cannot be created
        var video = library.Add(@"C:\clips\a.mp4", Facts(), Now);

        var error = library.CommitChange(() => library.Assign("path:a", "Left", video.Id, WallpaperFit.Fit));

        Assert.False(string.IsNullOrEmpty(error));
        Assert.Null(library.ChoiceFor("path:a"));
        Assert.Single(library.Videos);
    }

    [Fact]
    public void AFailedSettingsWriteRestoresTheLibraryInMemoryAndOnDisk()
    {
        var library = new WallpaperLibrary(LibraryFile);
        var video = library.Add(@"C:\clips\a.mp4", Facts(), Now);
        Assert.Null(library.Save());

        var error = library.CommitChange(() => library.Assign("path:a", "Left", video.Id, WallpaperFit.Fit), () => "settings could not be saved");

        Assert.Equal("settings could not be saved", error);
        Assert.Null(library.ChoiceFor("path:a"));
        Assert.Null(WallpaperLibrary.Load(LibraryFile).ChoiceFor("path:a")); // the file went back too
    }

    [Fact]
    public void ASuccessfulCommitKeepsTheChangeOnDisk()
    {
        var library = new WallpaperLibrary(LibraryFile);
        var video = library.Add(@"C:\clips\a.mp4", Facts(), Now);
        Assert.Null(library.CommitChange(() => library.Assign("path:a", "Left", video.Id, WallpaperFit.Fit), () => null));
        Assert.Equal(WallpaperFit.Fit, WallpaperLibrary.Load(LibraryFile).ChoiceFor("path:a")!.Fit);
    }

    // ---- playlists: a bad first file never stops rotation; deadline before probes

    [Fact]
    public void ACorruptFirstPlaylistVideoIsSkippedForTheNextGoodOne()
    {
        var library = new WallpaperLibrary(LibraryFile);
        var bad = library.Add(@"C:\clips\corrupt.mp4", Facts(), Now);
        var good = library.Add(@"C:\clips\good.mp4", Facts(), Now);
        var playlist = library.AddPlaylist("Mix");
        playlist.VideoIds.AddRange([bad.Id, good.Id]);
        library.ActivatePlaylist(playlist.Id, Now);
        var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool Playable(string path) => !failed.Contains(path); // what LiveWallpaper passes: exists and not failed

        Assert.Equal(bad.Id, library.Resolve(["path:a"], Playable)["path:a"].Video.Id);
        failed.Add(bad.Path); // the first video turned out undecodable
        Assert.Equal(good.Id, library.Resolve(["path:a"], Playable)["path:a"].Video.Id);
        failed.Add(good.Path); // every video failed: nothing is offered, so nothing loops
        Assert.Empty(library.Resolve(["path:a"], Playable));
    }

    [Fact]
    public void RotationChecksTheDeadlineBeforeAnyFileProbe()
    {
        var library = new WallpaperLibrary(LibraryFile);
        var a = library.Add(@"\\offline\share\a.mp4", Facts(), Now);
        var b = library.Add(@"\\offline\share\b.mp4", Facts(), Now);
        var playlist = library.AddPlaylist("Share");
        playlist.IntervalMinutes = 30;
        playlist.VideoIds.AddRange([a.Id, b.Id]);
        library.ActivatePlaylist(playlist.Id, Now);
        var probes = 0;
        bool Probe(string _) { probes++; return true; }

        Assert.False(library.RotationDue(Now.AddMinutes(5), Probe));
        Assert.Equal(0, probes); // not due: no file was touched
        Assert.False(library.RotationDeadlinePassed(Now.AddMinutes(5)));
        Assert.True(library.RotationDeadlinePassed(Now.AddMinutes(31)));
        Assert.Equal([a.Path, b.Path], library.PlaylistPaths());
        Assert.True(library.RotationDue(Now.AddMinutes(31), Probe));
        Assert.True(probes > 0);
    }
}
