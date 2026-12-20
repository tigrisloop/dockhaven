using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class StandbyLogicTests
{
    [Theory]
    [InlineData(21, 59, false), InlineData(22, 0, true), InlineData(3, 0, true), InlineData(5, 59, true), InlineData(6, 0, false), InlineData(12, 0, false)]
    public void NightIsTenAtNightToSix(int hour, int minute, bool night) =>
        Assert.Equal(night, StandbyLogic.IsNight(new DateTime(2026, 12, 20, hour, minute, 0)));

    [Fact]
    public void PixelShiftStaysSmallAndCycles()
    {
        var seen = Enumerable.Range(0, 18).Select(StandbyLogic.PixelShift).ToList();
        Assert.All(seen, p => Assert.True(Math.Abs(p.X) <= 14 && Math.Abs(p.Y) <= 14));
        Assert.True(seen.Distinct().Count() > 1);
        Assert.Equal(seen[0], seen[9]);
        Assert.Equal((0, 0), StandbyLogic.PixelShift(0));
    }

    [Fact]
    public void AutoStartNeedsChargerIdleAndNothingInTheWay()
    {
        var five = TimeSpan.FromMinutes(5);
        Assert.True(StandbyLogic.ShouldAutoStart(true, five, false, false, false, false));
        Assert.False(StandbyLogic.ShouldAutoStart(false, five, false, false, false, false));                          // on battery
        Assert.False(StandbyLogic.ShouldAutoStart(true, five - TimeSpan.FromSeconds(1), false, false, false, false));  // not idle long enough
        Assert.False(StandbyLogic.ShouldAutoStart(true, five, true, false, false, false));                            // a full-screen app
        Assert.False(StandbyLogic.ShouldAutoStart(true, five, false, true, false, false));                            // locked or display off
        Assert.False(StandbyLogic.ShouldAutoStart(true, five, false, false, true, false));                            // already open
        Assert.False(StandbyLogic.ShouldAutoStart(true, five, false, false, false, true));                            // the person closed it this spell
    }

    [Fact]
    public void DisplayChoiceFallsBackToTheMainOne()
    {
        var displays = new[] { "main", "left", "right" };
        Assert.Equal("left", StandbyLogic.Pick(displays, d => d, "LEFT"));
        Assert.Equal("main", StandbyLogic.Pick(displays, d => d, ""));
        Assert.Equal("main", StandbyLogic.Pick(displays, d => d, "unplugged"));
    }

    [Fact]
    public void OldSettingsLeaveStandbyOff()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<DockSettings>("{}")!;
        Assert.Equal((false, "", false, false), (old.StandbyHotkey, old.StandbyDisplay, old.StandbyAuto, old.StandbyKeepAwake));
    }
}
