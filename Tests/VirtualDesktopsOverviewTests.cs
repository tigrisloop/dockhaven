using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class VirtualDesktopsOverviewTests
{
    [Theory]
    [InlineData(0, 2, true, 2)]
    [InlineData(3, 1, false, 2)]
    [InlineData(1, 1, false, 0)]
    public void SwitchStepsGoTheShortDirectOnWay(int current, int target, bool right, int steps) =>
        Assert.Equal((right, steps), VirtualDesktops.SwitchSteps(current, target));

    [Fact]
    public void ListReadsWithoutThrowing()
    {
        var list = VirtualDesktops.List();
        Assert.All(list, d => Assert.Matches("^[0-9a-f]{32}$", d.Id));
    }

    [Fact]
    public void SwitchToRefusesOutOfRangeTargets()
    {
        Assert.False(VirtualDesktops.SwitchTo(-1));
        Assert.False(VirtualDesktops.SwitchTo(999));
    }
}
