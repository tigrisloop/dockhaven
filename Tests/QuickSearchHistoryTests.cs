using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The recent searches: one private file, written only while the switch is on.</summary>
public class QuickSearchHistoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dh-history-" + Guid.NewGuid().ToString("N"));
    private bool _on = true;

    private string FilePath => Path.Combine(_folder, "quick-search-history.json");
    private QuickSearchHistory History => new(() => FilePath, () => _on);
    private FileNameIndex Names => new(Path.Combine(_folder, "file-name-index.bin"));

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    [Fact]
    public void AResetRemovesTheHistoryWithTheSettings()
    {
        History.Add("one");
        File.WriteAllText(Path.Combine(_folder, "settings.json"), "{}");
        var moved = App.MoveSettingsAside(_folder, ".aside", History, Names);
        Assert.Equal([Path.Combine(_folder, "settings.json")], moved);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void AResetThatCannotRemoveTheHistoryFailsAndPutsTheSettingsBack()
    {
        History.Add("one");
        var settings = Path.Combine(_folder, "settings.json");
        File.WriteAllText(settings, "{}");
        File.SetAttributes(FilePath, FileAttributes.ReadOnly);
        try
        {
            Assert.Null(App.MoveSettingsAside(_folder, ".aside", History, Names));
            Assert.True(File.Exists(settings));
            Assert.False(File.Exists(settings + ".aside"));
        }
        finally { File.SetAttributes(FilePath, FileAttributes.Normal); }
    }

    /// <summary>The reset deletes the list of names before it starts the restart, and fails when it cannot.</summary>
    [Fact]
    public void AResetRemovesTheListOfFileNamesBeforeAnythingElse()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "settings.json"), "{}");
        var list = Path.Combine(_folder, "file-name-index.bin");
        File.WriteAllText(list, "names");

        Assert.NotNull(App.MoveSettingsAside(_folder, ".aside", History, Names));

        Assert.False(File.Exists(list));
    }

    [Fact]
    public void AResetThatCannotRemoveTheListOfFileNamesFailsAndKeepsEverything()
    {
        History.Add("one");
        var settings = Path.Combine(_folder, "settings.json");
        File.WriteAllText(settings, "{}");
        var list = Path.Combine(_folder, "file-name-index.bin");
        File.WriteAllText(list, "names");
        using (new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Null(App.MoveSettingsAside(_folder, ".aside", History, Names));

        Assert.True(File.Exists(settings));
        Assert.False(File.Exists(settings + ".aside"));
        Assert.True(File.Exists(FilePath));
    }

    [Fact]
    public void TheNewestIsFirstAndARepeatMovesUp()
    {
        History.Add("one");
        History.Add(" two ");
        History.Add("ONE");
        Assert.Equal(["ONE", "two"], History.Recent());
    }

    [Fact]
    public void ItIsLimitedInNumberAndLength()
    {
        for (var i = 0; i < 25; i++) History.Add("q" + i);
        History.Add(new string('x', QuickSearchHistory.MaxLength + 1));
        History.Add("   ");
        Assert.Equal(QuickSearchHistory.Max, History.Recent().Count);
        Assert.Equal("q24", History.Recent()[0]);
    }

    [Fact]
    public void WhileOffNothingIsWrittenAndNothingIsShown()
    {
        _on = false;
        History.Add("secret");
        Assert.False(Directory.Exists(_folder));
        _on = true;
        History.Add("kept");
        _on = false;
        Assert.Empty(History.Recent());
    }

    [Fact]
    public void ClearRemovesTheFileAndAHalfWrittenOne()
    {
        History.Add("one");
        File.WriteAllText(FilePath + ".tmp", "[\"half\"]");
        _on = false; // clearing works when off as well
        Assert.True(History.Clear());
        Assert.Empty(Directory.GetFiles(_folder));
        Assert.True(History.Clear());
        Assert.True(new QuickSearchHistory(() => Path.Combine(_folder, "nowhere", "h.json"), () => true).Clear());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[null, 5]")]
    public void ADamagedFileIsAnEmptyList(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, content);
        Assert.Empty(History.Recent());
        History.Add("new");
        Assert.Equal(["new"], History.Recent());
    }

    [Fact]
    public void ItIsNotAFileOfABackup() => Assert.DoesNotContain("quick-search-history.json", SettingsBackup.Files);
}
