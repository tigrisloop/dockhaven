using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class HotCornerSettingsTests
{
    [Fact]
    public void DefaultsAreOff() => Assert.False(new HotCornerSettings().Enabled);

    [Fact]
    public void CleanDropsUnknownActionsAndClampsDelay()
    {
        var clean = new HotCornerSettings(true, 999999, "format-disk", "lock", "cmd /c calc", "launcher").Clean();
        Assert.Equal(3000, clean.DelayMs);
        Assert.Equal("none", clean.TopLeft);
        Assert.Equal("lock", clean.TopRight);
        Assert.Equal("none", clean.BottomLeft);
        Assert.Equal("launcher", clean.BottomRight);
    }

    [Fact]
    public void CleanCapsDisplayList() =>
        Assert.Equal(16, new HotCornerSettings(OffDisplays: Enumerable.Range(0, 100).Select(i => "d" + i).ToList()).Clean().OffDisplays!.Count);

    [Fact]
    public void SavedRadialActionBecomesNone() =>
        Assert.Equal("none", new HotCornerSettings(TopLeft: "radial").Clean().TopLeft);

    [Fact]
    public void SettingsFileWithoutHotCornersLoads()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<DockSettings>("{}");
        Assert.NotNull(settings);
        Assert.Null(settings!.HotCorners);
    }

    [Fact]
    public void ActionOfPicksTheRightCorner()
    {
        var s = new HotCornerSettings(true, 400, "a", "b", "c", "d");
        Assert.Equal("a", HotCornerHost.ActionOf(s, Corner.TopLeft));
        Assert.Equal("d", HotCornerHost.ActionOf(s, Corner.BottomRight));
        Assert.Equal("none", HotCornerHost.ActionOf(s, Corner.None));
    }
}
