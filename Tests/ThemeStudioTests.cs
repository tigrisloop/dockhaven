using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class ThemeStudioTests
{
    private static ThemeFile Start() => ThemeFile.From(ThemeStyles.Find("black"))!;

    [Theory]
    [InlineData("#fff", "#FFFFFFFF")]
    [InlineData("0a84ff", "#FF0A84FF")]
    [InlineData("#800A84FF", "#800A84FF")]
    [InlineData(" #112233 ", "#FF112233")]
    public void HexInputIsNormalised(string input, string expected) => Assert.Equal(expected, ThemeStudioState.NormalizeHex(input));

    [Theory]
    [InlineData("")] [InlineData("#12")] [InlineData("#GG0000")] [InlineData("red")] [InlineData("#1234567")]
    public void NotAColourIsRefused(string input) => Assert.Null(ThemeStudioState.NormalizeHex(input));

    [Fact]
    public void BuiltInThemesStartSavable() => Assert.True(new ThemeStudioState(Start()).CanSave);

    [Fact]
    public void UnreadableTextBlocksSaving()
    {
        var studio = new ThemeStudioState(Start());
        Assert.True(studio.Set("text", "#0A0A0A"));   // near-black text on a near-black dock
        Assert.False(studio.CanSave);
        Assert.StartsWith("ThemeProblem", studio.Problem!.Key);
    }

    [Fact]
    public void SeeThroughSurfaceBlocksSaving()
    {
        var studio = new ThemeStudioState(Start());
        studio.Set("tile", "#33262628");
        Assert.False(studio.CanSave);
    }

    [Fact]
    public void BadInputChangesNothing()
    {
        var studio = new ThemeStudioState(Start());
        var before = studio.Current;
        Assert.False(studio.Set("text", "nope"));
        Assert.False(studio.Set("nonsense", "#FFFFFF"));
        Assert.Equal(before, studio.Current);
        Assert.False(studio.CanUndo);
    }

    [Fact]
    public void UndoAndRedoWalkBackAndForth()
    {
        var studio = new ThemeStudioState(Start());
        var first = studio.Current;
        studio.Set("accent", "#FF00FF");
        studio.Set("accent", "#00FF00");
        var last = studio.Current;
        Assert.True(studio.Undo());
        Assert.Equal("#FFFF00FF", studio.Current.Accent);
        Assert.True(studio.Undo());
        Assert.Equal(first, studio.Current);
        Assert.False(studio.Undo());
        Assert.True(studio.Redo());
        Assert.True(studio.Redo());
        Assert.Equal(last, studio.Current);
        studio.Undo();
        studio.Set("edge", "#FF123456");
        Assert.False(studio.CanRedo);
    }

    [Fact]
    public void SavedFileOpensInTheOldImporter()
    {
        var studio = new ThemeStudioState(Start());
        studio.SetName("  My look  ");
        studio.Set("accent", "#FF3366");
        var (file, problem) = ThemeFile.Parse(studio.Current.ToJson());
        Assert.Null(problem);
        Assert.Equal("My look", file!.Name);
        Assert.Equal("#FFFF3366", file.Accent);
    }

    [Fact]
    public void EveryBuiltInThemePassesTheContrastCheck()
    {
        foreach (var style in ThemeStyles.All.Where(s => s.Id != ThemeStyles.Glass))
            Assert.True(ThemeFile.From(style)!.Check() is null, style.Id + " fails: " + ThemeFile.From(style)!.Check()?.Key);
    }
}
