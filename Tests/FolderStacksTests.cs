using System.IO;
using Dockhaven.Services;
using Dockhaven.Widgets;
using Xunit;

namespace Dockhaven.Tests;

public sealed class FolderStacksTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dockhaven-stack-" + Guid.NewGuid().ToString("N"));
    public FolderStacksTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    [Fact]
    public void ANewFolderKeepsTheOlderListMenu() => Assert.Null(FolderStacks.For(null, @"C:\Users\me\Downloads"));

    [Fact]
    public void AChoiceIsFoundWhateverTheCaseOrTrailingSlash()
    {
        var saved = FolderStacks.With(null, @"C:\Users\me\Downloads", new FolderStackSetting(FolderStacks.Explorer));
        Assert.Equal(FolderStacks.Explorer, FolderStacks.For(saved, @"c:\users\ME\downloads\")!.Mode);
        Assert.Null(FolderStacks.For(saved, @"C:\Users\me\Documents"));
    }

    [Fact]
    public void SettingOneFolderKeepsTheOthersAndNullGoesBackToTheMenu()
    {
        var saved = FolderStacks.With(null, @"C:\A", new FolderStackSetting());
        saved = FolderStacks.With(saved, @"C:\B", new FolderStackSetting(FolderStacks.Explorer, FolderStacks.ByName));
        saved = FolderStacks.With(saved, @"c:\a\", new FolderStackSetting(Sort: FolderStacks.ByName));
        Assert.Equal(2, saved!.Count);
        Assert.Equal(FolderStacks.ByName, FolderStacks.For(saved, @"C:\A")!.Sort);
        saved = FolderStacks.With(saved, @"C:\A", null);
        saved = FolderStacks.With(saved, @"C:\B", null);
        Assert.Null(saved);
    }

    [Fact]
    public void ASettingsFileIsCleanedOnLoad()
    {
        var dirty = new Dictionary<string, FolderStackSetting>
        {
            [@"C:\Good"] = new("files", "name"),
            [@"C:\OddMode"] = new("explode", "sideways"),
            [""] = new(),
            ["C:\\Bad\u0007Path"] = new(),
            [new string('x', 400)] = new()
        };
        var clean = FolderStacks.Clean(dirty)!;
        Assert.Equal(2, clean.Count);
        Assert.Equal(("files", "name"), (clean[@"C:\Good"].Mode, clean[@"C:\Good"].Sort));
        Assert.Equal((FolderStacks.Stack, FolderStacks.ByDate), (clean[@"C:\OddMode"].Mode, clean[@"C:\OddMode"].Sort));
        Assert.Null(FolderStacks.Clean(null));
        var many = Enumerable.Range(0, 500).ToDictionary(i => @"C:\F" + i, _ => new FolderStackSetting());
        Assert.Equal(FolderStacks.MaxFolders, FolderStacks.Clean(many)!.Count);
    }

    [Fact]
    public void SettingsSurviveASaveAndAnOldFileStillLoads()
    {
        var path = Path.Combine(_root, "settings.json");
        var store = new DockSettingsStore(path);
        Assert.Null(store.Save(new Models.DockSettings { FolderStacks = FolderStacks.With(null, @"C:\Stuff", new FolderStackSetting(FolderStacks.Explorer, FolderStacks.ByName)) }));
        Assert.Equal(FolderStacks.Explorer, FolderStacks.For(store.Load().Settings.FolderStacks, @"C:\Stuff")!.Mode);
        File.WriteAllText(path, """{ "GlassQuality": 1 }""");
        Assert.Null(store.Load().Settings.FolderStacks);
    }

    [Theory]
    [InlineData(@"C:\a\f.txt", @"C:\b", false, false, FolderStacks.DropAction.Move)]    // same drive: move
    [InlineData(@"C:\a\f.txt", @"D:\b", false, false, FolderStacks.DropAction.Copy)]    // another drive: copy
    [InlineData(@"C:\a\f.txt", @"C:\b", true, false, FolderStacks.DropAction.Copy)]     // Ctrl: copy
    [InlineData(@"C:\a\f.txt", @"D:\b", false, true, FolderStacks.DropAction.Move)]     // Shift: move
    [InlineData(@"C:\b\f.txt", @"C:\b", false, false, FolderStacks.DropAction.None)]    // already there
    [InlineData(@"C:\b\f.txt", @"C:\b\", true, false, FolderStacks.DropAction.Copy)]    // Ctrl: a copy next to it
    public void DroppingFollowsExplorer(string file, string folder, bool control, bool shift, FolderStacks.DropAction expected) =>
        Assert.Equal(expected, FolderStacks.Drop([file], folder, control, shift));

    [Fact]
    public void NothingOrBlankDroppedDoesNothing()
    {
        Assert.Equal(FolderStacks.DropAction.None, FolderStacks.Drop([], @"C:\b", false, false));
        Assert.Equal(FolderStacks.DropAction.None, FolderStacks.Drop([""], @"C:\b", false, false));
    }

    [Fact]
    public void AFolderCannotBeDroppedIntoItselfOrItsOwnSubfolder()
    {
        var parent = Path.Combine(_root, "parent");
        var child = Path.Combine(parent, "child");
        Directory.CreateDirectory(child);
        Assert.Equal(FolderStacks.DropAction.None, FolderStacks.Drop([parent], parent, false, false));
        Assert.Equal(FolderStacks.DropAction.None, FolderStacks.Drop([parent], child, false, false));
        Assert.Equal(FolderStacks.DropAction.Move, FolderStacks.Drop([child], _root, false, false));
    }

    [Fact]
    public void EntriesSortByNameOrDateWithFoldersFirstAndTheLimitHolds()
    {
        Directory.CreateDirectory(Path.Combine(_root, "zeta-folder"));
        File.WriteAllText(Path.Combine(_root, "b-old.txt"), "x");
        File.WriteAllText(Path.Combine(_root, "a-new.txt"), "x");
        File.SetLastWriteTime(Path.Combine(_root, "b-old.txt"), DateTime.Now.AddDays(-5));
        File.SetLastWriteTime(Path.Combine(_root, "a-new.txt"), DateTime.Now);
        Assert.Equal(["zeta-folder", "a-new.txt", "b-old.txt"], FolderWidget.ReadEntries(_root, byName: true).Select(e => e.Name));
        File.SetLastWriteTime(Path.Combine(_root, "b-old.txt"), DateTime.Now.AddDays(1));
        Assert.Equal(["zeta-folder", "b-old.txt", "a-new.txt"], FolderWidget.ReadEntries(_root, byName: false).Select(e => e.Name));
        Assert.Equal(2, FolderWidget.ReadEntries(_root, true, 2).Count);
        Assert.Empty(FolderWidget.ReadEntries(Path.Combine(_root, "missing")));
    }

    [Fact]
    public void AHugeFolderIsReadQuicklyAndCapped()
    {
        var big = Directory.CreateDirectory(Path.Combine(_root, "big")).FullName;
        for (var i = 0; i < 1200; i++) File.WriteAllText(Path.Combine(big, $"f{i:0000}.txt"), "");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var entries = FolderWidget.ReadEntries(big, true, 300);
        Assert.Equal(300, entries.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
    }
}
