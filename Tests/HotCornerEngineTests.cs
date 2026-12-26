using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class HotCornerEngineTests
{
    private static readonly DateTime T0 = new(2026, 12, 16, 12, 0, 0);

    [Theory]
    [InlineData(0, 0, Corner.TopLeft)]
    [InlineData(1919, 0, Corner.TopRight)]
    [InlineData(0, 1079, Corner.BottomLeft)]
    [InlineData(1919, 1079, Corner.BottomRight)]
    [InlineData(960, 540, Corner.None)]
    [InlineData(10, 0, Corner.None)]
    public void HitFindsCorners(int x, int y, Corner expected) => Assert.Equal(expected, HotCornerEngine.Hit(x, y, 0, 0, 1920, 1080, 6));

    [Fact]
    public void HitWorksOnASecondDisplayWithNegativeOrigin() =>
        Assert.Equal(Corner.TopRight, HotCornerEngine.Hit(-1, -1080, -1920, -1080, 0, 0, 6));

    [Fact]
    public void FiresAfterTheDelayOnly()
    {
        var engine = new HotCornerEngine { Delay = TimeSpan.FromMilliseconds(400) };
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, false, T0));
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, false, T0.AddMilliseconds(399)));
        Assert.Equal(Corner.TopLeft, engine.Step(Corner.TopLeft, false, T0.AddMilliseconds(400)));
    }

    [Fact]
    public void NeverFiresTwiceInOneVisit()
    {
        var engine = new HotCornerEngine();
        engine.Step(Corner.TopLeft, false, T0);
        Assert.Equal(Corner.TopLeft, engine.Step(Corner.TopLeft, false, T0.AddSeconds(1)));
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, false, T0.AddSeconds(2)));
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, false, T0.AddSeconds(30)));
    }

    [Fact]
    public void LeavingAndComingBackFiresAgain()
    {
        var engine = new HotCornerEngine();
        engine.Step(Corner.TopLeft, false, T0);
        engine.Step(Corner.TopLeft, false, T0.AddSeconds(1));
        engine.Step(Corner.None, false, T0.AddSeconds(2));
        engine.Step(Corner.TopLeft, false, T0.AddSeconds(3));
        Assert.Equal(Corner.TopLeft, engine.Step(Corner.TopLeft, false, T0.AddSeconds(4)));
    }

    [Fact]
    public void BlockedStartsTheDwellOver()
    {
        var engine = new HotCornerEngine { Delay = TimeSpan.FromMilliseconds(400) };
        engine.Step(Corner.TopLeft, false, T0);
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, true, T0.AddMilliseconds(500)));
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, false, T0.AddMilliseconds(600)));
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, false, T0.AddMilliseconds(900)));
        Assert.Equal(Corner.TopLeft, engine.Step(Corner.TopLeft, false, T0.AddMilliseconds(1000)));
    }

    [Fact]
    public void MovingToAnotherCornerRestartsTheDwell()
    {
        var engine = new HotCornerEngine { Delay = TimeSpan.FromMilliseconds(400) };
        engine.Step(Corner.TopLeft, false, T0);
        Assert.Equal(Corner.None, engine.Step(Corner.TopRight, false, T0.AddMilliseconds(300)));
        Assert.Equal(Corner.None, engine.Step(Corner.TopRight, false, T0.AddMilliseconds(500)));
        Assert.Equal(Corner.TopRight, engine.Step(Corner.TopRight, false, T0.AddMilliseconds(700)));
    }

    [Fact]
    public void APressAfterTheCornerFiredDoesNotArmItAgain()
    {
        var engine = new HotCornerEngine();
        engine.Step(Corner.TopLeft, false, T0);
        Assert.Equal(Corner.TopLeft, engine.Step(Corner.TopLeft, false, T0.AddSeconds(1)));
        engine.Step(Corner.TopLeft, true, T0.AddSeconds(2)); // the button goes down
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, false, T0.AddSeconds(3)));
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, false, T0.AddSeconds(9)));
    }

    [Fact]
    public void SaysOnceThatThePointerLeftAFiredCorner()
    {
        var engine = new HotCornerEngine();
        engine.Step(Corner.TopLeft, false, T0);
        engine.Step(Corner.None, false, T0.AddMilliseconds(100));
        Assert.Equal(Corner.None, engine.Left); // it never fired
        engine.Step(Corner.TopLeft, false, T0.AddSeconds(1));
        engine.Step(Corner.TopLeft, false, T0.AddSeconds(2));
        Assert.Equal(Corner.None, engine.Left);
        engine.Step(Corner.None, false, T0.AddSeconds(3));
        Assert.Equal(Corner.TopLeft, engine.Left);
        engine.Step(Corner.None, false, T0.AddSeconds(4));
        Assert.Equal(Corner.None, engine.Left);
    }

    [Fact]
    public void AFiredCornerStaysSpentOverAPauseUntilThePointerLeavesIt()
    {
        var engine = new HotCornerEngine();
        engine.Step(Corner.TopLeft, false, T0);
        Assert.Equal(Corner.TopLeft, engine.Step(Corner.TopLeft, false, T0.AddSeconds(1))); // "lock", say
        engine.Pause();
        Assert.Equal(Corner.None, engine.Left);
        // Unlocked without touching the mouse: the pointer is still in the corner.
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, false, T0.AddSeconds(60)));
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, false, T0.AddSeconds(62)));
        engine.Step(Corner.None, false, T0.AddSeconds(63));
        engine.Step(Corner.TopLeft, false, T0.AddSeconds(64));
        Assert.Equal(Corner.TopLeft, engine.Step(Corner.TopLeft, false, T0.AddSeconds(65)));
    }

    [Fact]
    public void APauseStartsAnUnfinishedHoldOver()
    {
        var engine = new HotCornerEngine { Delay = TimeSpan.FromMilliseconds(400) };
        engine.Step(Corner.TopLeft, false, T0);
        engine.Pause();
        Assert.Equal(Corner.None, engine.Step(Corner.TopLeft, false, T0.AddSeconds(60)));
        Assert.Equal(Corner.TopLeft, engine.Step(Corner.TopLeft, false, T0.AddSeconds(61)));
    }

    [Fact]
    public void WithoutAnActionNothingRuns()
    {
        Assert.Null(HotCornerHost.Live(null));
        Assert.Null(HotCornerHost.Live(new(false, TopLeft: "lock")));
        Assert.Null(HotCornerHost.Live(new(true)));
        Assert.Null(HotCornerHost.Live(new(true, BottomLeft: "format-disk")));
        Assert.NotNull(HotCornerHost.Live(new(true, BottomRight: "lock")));
    }

    [Theory]
    [InlineData(150, 150, true)]    // close to the corner that has an action
    [InlineData(960, 540, false)]
    [InlineData(1900, 10, false)]   // close to a corner without one
    [InlineData(-10, 10, false)]    // another display
    public void OnlyNearACornerWithAnActionIsThePointerWatchedClosely(int x, int y, bool near) =>
        Assert.Equal(near, HotCornerHost.IsNear(new Models.HotCornerSettings(true, TopLeft: "quicknote"), x, y, 0, 0, 1920, 1080));
}
