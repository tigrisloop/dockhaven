using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The per-app look and place rules (item 29). No test here touches a window that is not its own.</summary>
public sealed class AppWindowRuleTests
{
    private const string App = @"c:\apps\a.exe";

    private static AppWindowRule Parsed(string rule) =>
        Preferences.Parse($$"""{ "WindowRules": { "c:\\apps\\a.exe": {{rule}} } }""")!.WindowRules[App];

    [Fact]
    public void ANewFieldAloneKeepsTheRule()
    {
        Assert.Equal(60, Parsed("""{ "Opacity": 60 }""").Opacity);
        Assert.True(Parsed("""{ "OnTop": true }""").OnTop);
        Assert.Equal(new AppWindowPosition(0.5, 0, 0.5, 1),
            Parsed("""{ "Position": { "X": 0.5, "Y": 0, "Width": 0.5, "Height": 1 } }""").Position);
    }

    [Fact]
    public void ARuleOfAnOldFileLoadsAsBefore()
    {
        var rule = Parsed("""{ "Display": "B", "Maximize": true }""");
        Assert.Equal(new AppWindowRule("B", true), rule);
        Assert.Equal((0, false, null), (rule.Opacity, rule.OnTop, rule.Position));
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(30, 30)]
    [InlineData(99, 99)]
    [InlineData(100, 0)] // opaque is no rule
    [InlineData(250, 0)]
    [InlineData(-5, 0)]
    public void AWindowIsNeverLessThanThirtyPercentVisible(int saved, int used)
    {
        var rule = Parsed($$"""{ "Opacity": {{saved}}, "HideFromDock": true }""");
        Assert.Equal(used, rule.Opacity);
    }

    [Fact]
    public void APositionFromAFileStaysInsideTheWorkArea()
    {
        Assert.Equal(new AppWindowPosition(0.75, 0, 0.25, 1),
            Parsed("""{ "Position": { "X": 7, "Y": -3, "Width": 0.25, "Height": 9 } }""").Position);
        Assert.Null(Parsed("""{ "Position": { "X": 0, "Y": 0, "Width": 0, "Height": 1 }, "OnTop": true }""").Position);
        var empty = Preferences.Parse("""{ "WindowRules": { "a.exe": { "Opacity": 100 }, "b.exe": { "Position": {} } } }""")!;
        Assert.Empty(empty.WindowRules);
    }

    [Fact]
    public void APositionIsKeptAsPartsOfTheWorkArea()
    {
        var work = new System.Windows.Int32Rect(1920, 40, 2000, 1000);
        var saved = AppWindowPosition.From(new(2420, 290, 1000, 500), work);
        Assert.Equal(new AppWindowPosition(0.25, 0.25, 0.5, 0.5), saved);
        // Another size of screen: the same parts of it.
        Assert.Equal(new System.Windows.Int32Rect(250, 200, 500, 400), saved.On(new(0, 0, 1000, 800)));
    }
}
