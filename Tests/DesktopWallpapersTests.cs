using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class DesktopWallpapersTests
{
    private const string One = "a2357ff2f5023c4ab4de5dcec978e3c1", Two = "11111111111111111111111111111111";

    [Fact]
    public void TheIdIsTheRegistryGuidAsHexAndNothingElseIsAccepted()
    {
        var bytes = Convert.FromHexString("f27f35a2 02f5 4a3c b4de 5dcec978e3c1".Replace(" ", ""));
        Assert.Equal(One, VirtualDesktops.IdOf(bytes));
        Assert.Null(VirtualDesktops.IdOf(null));
        Assert.Null(VirtualDesktops.IdOf([]));
        Assert.Null(VirtualDesktops.IdOf(new byte[16]));            // all zeros is "no desktop"
        Assert.Null(VirtualDesktops.IdOf(new byte[15]));
        Assert.Null(VirtualDesktops.IdOf(new byte[17]));
    }

    [Theory]
    [InlineData("clip.mp4", WallpaperKind.Video)]
    [InlineData("CLIP.WEBM", WallpaperKind.Video)]
    [InlineData("photo.jpg", WallpaperKind.Image)]
    [InlineData("photo.PNG", WallpaperKind.Image)]
    [InlineData("anim.gif", WallpaperKind.Image)]
    [InlineData("dockhaven-scene:aurora", WallpaperKind.Scene)]
    [InlineData("noextension", WallpaperKind.Video)]
    public void TheKindFollowsTheFile(string path, WallpaperKind kind) =>
        Assert.Equal(kind, WallpaperKinds.Of(path.StartsWith(WallpaperKinds.ScenePrefix, StringComparison.Ordinal) ? path : @"C:\w\" + path));

    [Fact]
    public void ChoosingAndClearingPerDesktop()
    {
        var map = DesktopWallpapers.With(null, One, @"C:\w\a.mp4");
        map = DesktopWallpapers.With(map, Two, @"C:\w\b.jpg");
        Assert.Equal(@"C:\w\a.mp4", DesktopWallpapers.For(map, One));
        Assert.Null(DesktopWallpapers.For(map, "33333333333333333333333333333333"));
        Assert.Null(DesktopWallpapers.For(map, null));
        map = DesktopWallpapers.With(map, One, null);
        Assert.Null(DesktopWallpapers.For(map, One));
        Assert.Null(DesktopWallpapers.With(DesktopWallpapers.With(null, One, @"C:\w\a.mp4"), One, ""));
    }

    [Fact]
    public void ASettingsFileIsCleanedOnLoad()
    {
        var dirty = new Dictionary<string, string>
        {
            [One] = @"C:\w\a.mp4",
            ["not-an-id"] = @"C:\w\a.mp4",
            [Two] = "relative\\a.mp4",
            ["22222222222222222222222222222222"] = "",
            ["33333333333333333333333333333333"] = "C:\\w\\bad\u0007.mp4",
            ["44444444444444444444444444444444"] = "dockhaven-scene:aurora",
            ["55555555555555555555555555555555"] = new string('x', 400)
        };
        Assert.Equal([One], DesktopWallpapers.Clean(dirty)!.Keys);
        Assert.Null(DesktopWallpapers.Clean(null));
        Assert.Null(DesktopWallpapers.Clean(new Dictionary<string, string>()));
        var many = Enumerable.Range(0, 60).ToDictionary(i => i.ToString("x32"), _ => @"C:\w\a.mp4");
        Assert.Equal(DesktopWallpapers.MaxDesktops, DesktopWallpapers.Clean(many)!.Count);
    }

    [Fact]
    public void ADesktopWithoutAChoiceFollowsTheNormalRulesAndAMissingFileFallsBack()
    {
        var settings = new DockSettings { DesktopWallpapers = new Dictionary<string, string> { [One] = @"C:\w\a.mp4" } };
        Assert.Equal(@"C:\w\a.mp4", DesktopWallpaper.Choice(settings, One, _ => true));
        Assert.Null(DesktopWallpaper.Choice(settings, Two, _ => true));          // another desktop: normal rules
        Assert.Null(DesktopWallpaper.Choice(settings, One, _ => false));         // the file is gone: normal rules
        Assert.Null(DesktopWallpaper.Choice(settings, null, _ => true));         // Windows did not say which desktop
        Assert.Null(DesktopWallpaper.Choice(new DockSettings(), One, _ => true));
    }

    [Fact]
    public void SettingsSurviveASaveAndOldFilesStillLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), "dockhaven-dw-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new DockSettingsStore(path);
            Assert.Null(store.Save(new DockSettings { DesktopWallpapers = DesktopWallpapers.With(null, One, @"C:\w\a.mp4") }));
            Assert.Equal(@"C:\w\a.mp4", DesktopWallpapers.For(store.Load().Settings.DesktopWallpapers, One));
            File.WriteAllText(path, """{ "LiveWallpaper": true }""");
            var (old, error) = store.Load();
            Assert.Null(error);
            Assert.Null(old.DesktopWallpapers);
            Assert.True(old.LiveWallpaper);
        }
        finally { File.Delete(path); }
    }
}
