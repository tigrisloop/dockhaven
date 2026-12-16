using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class RadialMenuModelTests
{
    [Theory]
    [InlineData(0, -100, 4, 0)]   // up
    [InlineData(100, 0, 4, 1)]    // right
    [InlineData(0, 100, 4, 2)]    // down
    [InlineData(-100, 0, 4, 3)]   // left
    [InlineData(5, 5, 4, -1)]     // dead centre
    [InlineData(1, -100, 8, 0)]
    [InlineData(70, -70, 8, 1)]
    public void IndexAtGoesClockwiseFromTheTop(double dx, double dy, int count, int expected) =>
        Assert.Equal(expected, RadialMenuModel.IndexAt(dx, dy, count, 20));

    [Fact]
    public void NoItemsNeverSelects() => Assert.Equal(-1, RadialMenuModel.IndexAt(0, -100, 0, 20));

    [Fact]
    public void ItemCentersMatchTheHitTest()
    {
        for (var count = 1; count <= 8; count++)
            for (var i = 0; i < count; i++)
            {
                var (x, y) = RadialMenuModel.ItemCenter(i, count, 120);
                Assert.Equal(i, RadialMenuModel.IndexAt(x, y, count, 20));
            }
    }

    [Fact]
    public void KeepOnScreenPullsTheRingInsideTheEdges()
    {
        Assert.Equal((150.0, 150.0), RadialMenuModel.KeepOnScreen(5, 5, 150, 0, 0, 1920, 1080));
        Assert.Equal((1770.0, 930.0), RadialMenuModel.KeepOnScreen(1919, 1079, 150, 0, 0, 1920, 1080));
        Assert.Equal((960.0, 540.0), RadialMenuModel.KeepOnScreen(960, 540, 150, 0, 0, 1920, 1080));
    }

    [Fact]
    public void KeepOnScreenWorksOnASecondMonitorWithNegativeOrigin() =>
        Assert.Equal((-1770.0, 150.0), RadialMenuModel.KeepOnScreen(-1919, 0, 150, -1920, 0, 0, 1080));

    [Fact]
    public void CleanDropsBadTokensAndCapsAtEight()
    {
        var many = Enumerable.Range(0, 20).Select(i => "workspace:w" + i).ToList();
        Assert.Equal(8, RadialMenuModel.Clean(many).Count);
        Assert.Equal(["action:lock"], RadialMenuModel.Clean(["action:lock", "action:format-disk", "cmd:calc", "app:calc.exe", "app:C:\\x\\run.bat", "", "workspace:bad id!"]));
    }

    [Fact]
    public void NullMeansDefaultsAndEmptyMeansEmpty()
    {
        Assert.Equal(RadialMenuModel.Defaults, RadialMenuModel.Clean(null));
        Assert.Empty(RadialMenuModel.Clean([]));
    }

    [Fact]
    public void AppTokenNeedsAFullPathThatShortcutPolicyAllows() =>
        Assert.Equal(["app:C:\\Windows\\System32\\notepad.exe"], RadialMenuModel.Clean(["app:C:\\Windows\\System32\\notepad.exe"]));
}
