using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class ColorToolsTests
{
    [Fact]
    public void FormatsOneColorFourWays()
    {
        Assert.Equal("#FF8000", ColorTools.Format("#ff8000", "hex"));
        Assert.Equal("rgb(255, 128, 0)", ColorTools.Format("#FF8000", "rgb"));
        Assert.Equal("hsl(30, 100%, 50%)", ColorTools.Format("#FF8000", "hsl"));
        Assert.Equal("color: #ff8000;", ColorTools.Format("#FF8000", "css"));
        Assert.Equal("#FF8000", ColorTools.Format("#FF8000", "nonsense"));
        Assert.Equal("hsl(0, 0%, 100%)", ColorTools.Format("#FFF", "hsl"));
        Assert.Equal("not a color", ColorTools.Format("not a color", "rgb"));
    }

    [Fact]
    public void ContrastMatchesWcag()
    {
        Assert.Equal(21, ColorTools.Contrast("#000000", "#FFFFFF"), 1);
        Assert.Equal(1, ColorTools.Contrast("#777777", "#777777"), 3);
        Assert.Equal(4.48, ColorTools.Contrast("#777777", "#FFFFFF"), 2);   // the classic grey that just misses AA
        Assert.Equal(0, ColorTools.Contrast("x", "#FFFFFF"));
        Assert.Equal(["AAA", "AA", "large", "fail"], new[] { 7.0, 4.5, 3.0, 2.9 }.Select(ColorTools.Grade));
    }

    [Fact]
    public void PinsToggleAndStopAtTwelve()
    {
        var pins = ColorTools.TogglePin(null, "#111111");
        Assert.Equal(["#111111"], pins);
        Assert.Empty(ColorTools.TogglePin(pins, "#111111"));
        IReadOnlyList<string> many = [];
        for (var i = 0; i < 15; i++) many = ColorTools.TogglePin(many, $"#{i:X2}0000");
        Assert.Equal(12, many.Count);
        Assert.Equal("#0E0000", many[0]);
    }

    [Fact]
    public void OldSettingsLoadWithDefaults()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<WidgetSettings>("{\"Colors\":[\"#FFFFFF\"]}")!;
        Assert.Equal("hex", old.ColorFormat);
        Assert.Null(old.PinnedColors);
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<DockSettings>("{}")!.ColorPickerHotkey);
    }
}
