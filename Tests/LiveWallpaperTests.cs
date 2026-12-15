using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("WallpaperLibrary")]
public sealed class LiveWallpaperTests
{
    [Fact]
    public void SameRequestKeepsUserPausedAndChangingTheRequestClearsIt()
    {
        var folder = Directory.CreateTempSubdirectory();
        WallpaperLibrary.UseForTests(new WallpaperLibrary(Path.Combine(folder.FullName, "library.json"))); // never the user's own library
        var first = Path.Combine(folder.FullName, "first.mp4");
        var second = Path.Combine(folder.FullName, "second.mp4");
        try
        {
            LiveWallpaper.Apply(true, first);
            LiveWallpaper.SetUserPaused(true, first);
            LiveWallpaper.Apply(true, first);
            Assert.True(LiveWallpaper.UserPaused);

            LiveWallpaper.Apply(true, second);
            Assert.False(LiveWallpaper.UserPaused);

            LiveWallpaper.SetUserPaused(true, second);
            LiveWallpaper.Apply(false, second);
            Assert.False(LiveWallpaper.UserPaused);

            LiveWallpaper.Apply(true, second);
            LiveWallpaper.SetUserPaused(true, second);
            LiveWallpaper.SetUserPaused(false, second);
            Assert.False(LiveWallpaper.UserPaused);
        }
        finally
        {
            LiveWallpaper.Apply(false, null);
            WallpaperLibrary.UseForTests(null);
            folder.Delete(recursive: true);
        }
    }
}

public class LiveWallpaperRuntimeTests
{
    [Fact]
    public void RuntimeProbeNeverThrowsAndAgreesWithItself()
    {
        var version = Dockhaven.Services.LiveWallpaper.RuntimeVersion();
        Assert.Equal(version is not null, Dockhaven.Services.LiveWallpaper.RuntimeInstalled);
        Assert.Equal(version, Dockhaven.Services.LiveWallpaper.RuntimeVersion()); // read once, same answer
        Assert.StartsWith("https://", Dockhaven.Services.LiveWallpaper.RuntimeDownloadUrl);
    }
}
