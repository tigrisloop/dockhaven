using Dockhaven.Services.Widgets;
using Xunit;

namespace Dockhaven.Tests;

public class LowBatteryTrackerTests
{
    [Fact]
    public void AlertsOncePerDischarge()
    {
        var t = new LowBatteryTracker();
        Assert.False(t.Check("a", 40, false, 20));
        Assert.True(t.Check("a", 20, false, 20));
        Assert.False(t.Check("a", 19, false, 20));
        Assert.False(t.Check("a", 5, false, 20));
    }

    [Fact]
    public void ChargingRearmsIt()
    {
        var t = new LowBatteryTracker();
        Assert.True(t.Check("a", 10, false, 20));
        Assert.False(t.Check("a", 12, true, 20));
        Assert.True(t.Check("a", 15, false, 20));
    }

    [Fact]
    public void RisingWellAboveRearmsButTheBandDoesNot()
    {
        var t = new LowBatteryTracker();
        Assert.True(t.Check("a", 20, false, 20));
        Assert.False(t.Check("a", 22, false, 20)); // 21..25: still the same discharge
        Assert.False(t.Check("a", 20, false, 20));
        Assert.False(t.Check("a", 30, false, 20)); // above the band: re-armed
        Assert.True(t.Check("a", 18, false, 20));
    }

    [Fact]
    public void DevicesAreIndependentAndZeroIsOff()
    {
        var t = new LowBatteryTracker();
        Assert.True(t.Check("a", 10, false, 20));
        Assert.True(t.Check("b", 10, false, 20));
        Assert.False(t.Check("c", 1, false, 0));
    }
}
