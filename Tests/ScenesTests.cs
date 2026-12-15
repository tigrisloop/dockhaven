using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class ScenesTests
{
    [Fact]
    public void ThereAreTenScenesWithDistinctIds()
    {
        Assert.Equal(10, Scenes.Ids.Length);
        Assert.Equal(10, Scenes.Ids.Distinct().Count());
    }

    [Fact]
    public void EverySceneBuildsAPageFromFilesInsideTheApp()
    {
        foreach (var id in Scenes.Ids)
        {
            var page = Scenes.Html(id);
            Assert.NotNull(page);
            Assert.Contains("void mainImage", page);
            Assert.DoesNotContain("/*SCENE*/", page);
            Assert.DoesNotContain("http://", page);
            Assert.DoesNotContain("https://", page);          // a scene never loads anything from the network
            Assert.DoesNotContain("fetch(", page);
            Assert.True(page!.Length < 40_000, id);
        }
    }

    [Fact]
    public void AnUnknownSceneIdGivesNoPage()
    {
        Assert.Null(Scenes.Html("../../evil"));
        Assert.Null(Scenes.Html(""));
        Assert.False(Scenes.Exists("nope"));
    }

    [Fact]
    public void EverySceneHasAName()
    {
        foreach (var id in Scenes.Ids) Assert.NotEqual("Scene_" + id, UiText.Get("Scene_" + id));
    }

    [Fact]
    public void ScenePathsAreKnownAndSettingsFilesCannotInventOne()
    {
        Assert.Equal(WallpaperKind.Scene, WallpaperKinds.Of(WallpaperKinds.ScenePrefix + "ocean"));
        var clean = DesktopWallpapers.Clean(new Dictionary<string, string>
        {
            ["11111111111111111111111111111111"] = WallpaperKinds.ScenePrefix + "ocean",
            ["22222222222222222222222222222222"] = WallpaperKinds.ScenePrefix + "does-not-exist",
        });
        Assert.NotNull(clean);
        Assert.Single(clean!);
    }
}
