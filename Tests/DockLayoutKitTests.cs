using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class DockLayoutKitTests
{
    [Theory]
    [InlineData(IndicatorStyle.Dot, true, 5, 1)]
    [InlineData(IndicatorStyle.Dot, false, 0, 0)]
    [InlineData(IndicatorStyle.Dots, true, 1, 1)]
    [InlineData(IndicatorStyle.Dots, true, 2, 2)]
    [InlineData(IndicatorStyle.Dots, true, 9, 3)]
    [InlineData(IndicatorStyle.Dots, true, 0, 1)]
    [InlineData(IndicatorStyle.None, true, 3, 0)]
    [InlineData(IndicatorStyle.Line, true, 3, 1)]
    public void MarksFollowStyleAndWindows(IndicatorStyle style, bool running, int windows, int expected) =>
        Assert.Equal(expected, DockLayoutKit.Marks(style, running, windows));

    [Fact]
    public void OnlyGlowHasAHaloAndSizesAreFixedPerStyle()
    {
        Assert.True(DockLayoutKit.HasHalo(IndicatorStyle.Glow));
        Assert.False(DockLayoutKit.HasHalo(IndicatorStyle.Line));
        Assert.Equal((14d, 3d), DockLayoutKit.MarkSize(IndicatorStyle.Line));
        Assert.Equal((4d, 4d), DockLayoutKit.MarkSize(IndicatorStyle.Dot));
    }

    [Fact]
    public void SpacerTargetsAreRecognisedAndAllowedButNotLaunchable()
    {
        var spacer = DockLayoutKit.NewTarget(false);
        var separator = DockLayoutKit.NewTarget(true);
        Assert.True(DockLayoutKit.IsSpacer(spacer));
        Assert.True(DockLayoutKit.IsSeparator(separator));
        Assert.True(DockLayoutKit.IsLayoutItem(separator));
        Assert.False(DockLayoutKit.IsLayoutItem(@"C:\a.exe"));
        Assert.False(DockLayoutKit.IsLayoutItem("dockhaven-spacer-../../x"));
        Assert.True(ShortcutPolicy.Allowed(spacer));
        Assert.False(Groups.Acceptable(spacer)); // a group cannot hold a spacer
    }

    [Fact]
    public void OldSettingsKeepTheDotAndBadValuesAreRepaired()
    {
        Assert.Equal(IndicatorStyle.Dot, Preferences.Parse("{\"Size\":40}")!.RunningIndicator);
        Assert.Equal(IndicatorStyle.Dot, Preferences.Parse("{\"RunningIndicator\":77}")!.RunningIndicator);
        Assert.Equal(IndicatorStyle.Dots, Preferences.Parse("{\"RunningIndicator\":\"Dots\"}")!.RunningIndicator);
    }
}
