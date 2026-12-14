using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class WallpaperReviewFixTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-review-");
    private string LibraryFile => Path.Combine(_folder.FullName, "wallpaper-library.json");

    public void Dispose() => _folder.Delete(recursive: true);

    private static VideoFacts Facts() => new(1920, 1080, 15, 1_000_000, 30);

    [Fact]
    public void WmvAndAviAreNotImportedBecauseTheBrowserEngineCannotPlayThem()
    {
        Assert.False(WallpaperProbe.IsVideoFile("a.wmv"));
        Assert.False(WallpaperProbe.IsVideoFile("A.AVI"));
        Assert.True(WallpaperProbe.IsUnplayableVideo("a.wmv"));
        Assert.True(WallpaperProbe.IsUnplayableVideo("b.AVI"));
        Assert.False(WallpaperProbe.IsUnplayableVideo("c.mp4"));
        Assert.DoesNotContain("wmv", WallpaperProbe.DialogFilter);
    }

    [Fact]
    public void AFutureOrOffsetStartTimeDoesNotStallTheRotation()
    {
        // A time from the future is due now (not after the clock catches up); the change that follows stores a real time.
        Assert.True(WallpaperPlaylist.Due(Now.AddDays(1), Now, 5));
        // A local-kind time (a value written with an offset) is compared as the moment it is.
        var local = Now.AddMinutes(-10).ToLocalTime();
        Assert.Equal(DateTimeKind.Local, local.Kind);
        Assert.True(WallpaperPlaylist.Due(local, Now, 5));
        Assert.False(WallpaperPlaylist.Due(Now.AddMinutes(-2).ToLocalTime(), Now, 5));
    }

    [Fact]
    public void ALibraryFromANewerVersionIsKeptAsABackupBeforeItIsRewritten()
    {
        var original = """{ "Version": 99, "Videos": [], "SomethingNew": { "x": 1 } }""";
        File.WriteAllText(LibraryFile, original);
        var library = WallpaperLibrary.Load(LibraryFile);
        Assert.Null(library.LoadError);
        var backup = LibraryFile + ".v99.bak";
        Assert.True(File.Exists(backup));
        Assert.Equal(original, File.ReadAllText(backup));
        Assert.Null(library.Save());
        Assert.Equal(WallpaperLibrary.CurrentVersion, WallpaperLibrary.Load(LibraryFile).Data.Version);
        Assert.Equal(original, File.ReadAllText(backup)); // a second load never overwrites the first copy
    }

    [Fact]
    public void MonitorIdGivesTheRegistryDriverValue()
    {
        var found = WallpaperDisplayKey.MonitorDriver(@"MONITOR\GSM5B09\{4d36e96e-e325-11ce-bfc1-08002be10318}\0001");
        Assert.Equal(("GSM5B09", @"{4d36e96e-e325-11ce-bfc1-08002be10318}\0001"), found);
        Assert.Null(WallpaperDisplayKey.MonitorDriver(null));
        Assert.Null(WallpaperDisplayKey.MonitorDriver(@"PCI\VEN_10DE\1"));
        Assert.Null(WallpaperDisplayKey.MonitorDriver(@"MONITOR\\x\y"));
    }

    [Fact]
    public void IdsThatDifferOnlyByCaseAreOneVideo()
    {
        var id = "ABCDEF0123456789ABCDEF0123456789";
        File.WriteAllText(LibraryFile, $$"""
            { "Version": 1, "Videos": [
              { "Id": "{{id}}", "Path": "C:\\a.mp4" },
              { "Id": "{{id.ToLowerInvariant()}}", "Path": "C:\\b.mp4" } ] }
            """);
        var library = WallpaperLibrary.Load(LibraryFile);
        Assert.Single(library.Videos);
    }

    [Fact]
    public void AStoredIntervalOutsideTheFixedListIsShownAsItIs()
    {
        int[] fixedList = [1, 5, 10, 60];
        Assert.Equal([1, 5, 7, 10, 60], WallpaperPlaylist.IntervalChoices(fixedList, 7));
        Assert.Equal([1, 5, 10, 60], WallpaperPlaylist.IntervalChoices(fixedList, 10));
    }

    [Fact]
    public void OnlyPassingVideoErrorsAreRetried()
    {
        Assert.True(LiveWallpaper.IsPermanentError("error 3"));
        Assert.True(LiveWallpaper.IsPermanentError("error 4"));
        Assert.True(LiveWallpaper.IsPermanentError("error "));
        Assert.False(LiveWallpaper.IsPermanentError("error 2"));
        Assert.False(LiveWallpaper.IsPermanentError("error 1"));
    }

    [Fact]
    public void AnOutgoingLayoutLeavesAfterTheGraceTime()
    {
        Assert.False(LiveWallpaper.OutgoingGraceOver(Now, Now.AddSeconds(5)));
        Assert.True(LiveWallpaper.OutgoingGraceOver(Now, Now + LiveWallpaper.OutgoingGrace));
    }

    [Fact]
    public void AssigningTheSameChoiceOrRemovingAnUnrelatedVideoKeepsTheUndoPoint()
    {
        var library = new WallpaperLibrary(LibraryFile);
        var a = library.Add("C:\\a.mp4", Facts(), Now);
        var b = library.Add("C:\\b.mp4", Facts(), Now);
        var unused = library.Add("C:\\c.mp4", Facts(), Now);
        library.Assign("path:d1", "D1", a.Id, WallpaperFit.Fill);
        library.Assign("path:d1", "D1", b.Id, WallpaperFit.Fill); // undo point: a
        Assert.Equal(a.Id, library.Data.Previous["path:d1"].VideoId);

        library.Assign("path:d1", "D1", b.Id, WallpaperFit.Fill); // the same again
        Assert.Equal(a.Id, library.Data.Previous["path:d1"].VideoId);

        Assert.True(library.Remove(unused.Id)); // unrelated to any display
        Assert.Equal(a.Id, library.Data.Previous["path:d1"].VideoId);
        Assert.True(library.RestorePrevious(null, out _));
        Assert.Equal(a.Id, library.ChoiceFor("path:d1")!.VideoId);
    }

    [Fact]
    public async Task AFailedThumbnailWriteLeavesNoPartialPicture()
    {
        var target = Path.Combine(_folder.FullName, "x.thumb");
        await Assert.ThrowsAsync<IOException>(() => WallpaperProbe.WriteAtomicAsync(new FailingStream(), target));
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.GetFiles(_folder.FullName, "*.tmp"));

        await WallpaperProbe.WriteAtomicAsync(new MemoryStream([1, 2, 3]), target);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(target));
        Assert.Empty(Directory.GetFiles(_folder.FullName, "*.tmp"));
    }

    private sealed class FailingStream : Stream
    {
        private bool _first = true;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!_first) throw new IOException("disk full");
            _first = false;
            buffer[offset] = 7;
            return 1;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
