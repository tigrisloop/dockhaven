using System.IO;
using System.Windows;
using Dockhaven.DesktopWidgets;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class DeskShelfStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dockhaven-shelves-" + Guid.NewGuid().ToString("N"));
    private string Layout => Path.Combine(_root, "desktop-shelves.json");
    public DeskShelfStoreTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static readonly ShelfScreen Laptop = new("path:laptop", new Rect(0, 0, 1920, 1040), 1, Primary: true);
    private static readonly ShelfScreen Desk4K = new("path:desk", new Rect(1920, 0, 3840, 2100), 1.5, Primary: false);

    private static Shelf OnDesk() => new()
    {
        Display = "path:desk",
        Places = { ["path:desk"] = new ShelfPlace(1000, 200, 400, 300) }
    };

    [Fact]
    public void AShelfSurvivesASaveAndALoad()
    {
        var shelf = OnDesk();
        shelf.Name = "الملفات";
        shelf.Rolled = true;
        shelf.Links.Add(new ShelfLink { Name = "Notes", Target = @"C:\a\notes.txt" });
        shelf.FolderViews.Add(@"C:\a\Scans");
        shelf.Extensions.Add(".pdf");
        DeskShelfStore.Save(new ShelfLayout { Shelves = [shelf] }, Layout);
        var loaded = Assert.Single(DeskShelfStore.Load(Layout).Shelves);
        Assert.Equal((shelf.Id, "الملفات", true, "path:desk"), (loaded.Id, loaded.Name, loaded.Rolled, loaded.Display));
        Assert.Equal(new ShelfPlace(1000, 200, 400, 300), loaded.Places["path:desk"]);
        Assert.Equal(("Notes", @"C:\a\notes.txt"), (loaded.Links[0].Name, loaded.Links[0].Target));
        Assert.Equal([@"C:\a\Scans"], loaded.FolderViews);
        Assert.Equal([".pdf"], loaded.Extensions);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("""{ "Shelves": null }""")]
    public void NoFileOrAnEmptyOneMeansNoShelves(string? content)
    {
        if (content is not null) File.WriteAllText(Layout, content);
        Assert.Empty(DeskShelfStore.Load(Layout).Shelves);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("null")]
    public void ADamagedLayoutIsKeptAside(string content)
    {
        File.WriteAllText(Layout, content);
        Assert.Empty(DeskShelfStore.Load(Layout).Shelves);
        DeskShelfStore.Save(new ShelfLayout(), Layout);
        Assert.Equal(content, File.ReadAllText(Layout + ".bad"));
    }

    [Fact]
    public void ALayoutThatCannotBeReadIsNotSavedOver()
    {
        File.WriteAllText(Layout, """{ "Shelves": [ { "Name": "mine" } ] }""");
        using (new FileStream(Layout, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Empty(DeskShelfStore.Load(Layout).Shelves);
        DeskShelfStore.Save(new ShelfLayout(), Layout);
        Assert.Contains("mine", File.ReadAllText(Layout));
    }

    [Fact]
    public void ARestoredLayoutIsNotSavedOverByTheRunningDock()
    {
        File.WriteAllText(Layout, "restored");
        RestoredFiles.Keep(Layout);
        try { DeskShelfStore.Save(new ShelfLayout(), Layout); }
        finally { RestoredFiles.Release(Layout); }
        Assert.Equal("restored", File.ReadAllText(Layout));
    }

    [Fact]
    public void WhatAFileHoldsIsPutBackIntoItsRange()
    {
        File.WriteAllText(Layout, """
            { "Shelves": [ null,
              { "Id": "a", "Name": "one\u0007two", "Display": null, "Links": [ null,
                  { "Name": "script", "Target": "C:\\x\\run.ps1" }, { "Name": "server", "Target": "\\\\server\\share\\a.txt" },
                  { "Name": null, "Target": "C:\\x\\ok.txt" }, { "Name": "twice", "Target": "c:\\X\\OK.txt" } ],
                "FolderViews": [ "\\\\server\\share", "relative", null, "C:\\x", "c:\\X\\" ], "Extensions": [ "PDF", null ],
                "Places": { "path:d": { "X": 1e9, "Y": -1e9, "Width": 1, "Height": 1e9 }, "path:e": null, "": { "X": 1, "Y": 1, "Width": 200, "Height": 200 } } },
              { "Id": "a", "Links": null, "FolderViews": null, "Extensions": null, "Places": null, "Name": null } ] }
            """);
        var shelves = DeskShelfStore.Load(Layout).Shelves;
        Assert.Equal(2, shelves.Count);
        var first = shelves[0];
        Assert.Equal(("onetwo", ""), (first.Name, first.Display));
        Assert.Equal([("", @"C:\x\ok.txt")], first.Links.Select(link => (link.Name, link.Target)));
        Assert.Equal([@"C:\x"], first.FolderViews);
        Assert.Equal([".pdf"], first.Extensions);
        Assert.Equal(["path:d"], first.Places.Keys);
        Assert.Equal(new ShelfPlace(100000, -100000, 120, 4000), first.Places["path:d"]);
        Assert.NotEqual(shelves[0].Id, shelves[1].Id);
        Assert.Empty(shelves[1].Links);
        Assert.Empty(shelves[1].Places);
    }

    [Fact]
    public void APlaceFollowsTheScalingOfItsDisplay()
    {
        var (screen, pixels) = DeskShelfStore.Place(OnDesk(), [Laptop, Desk4K])!.Value;
        Assert.Equal(Desk4K, screen);
        Assert.Equal(new Rect(1920 + 1500, 300, 600, 450), pixels);
        Assert.Equal(new Rect(1920 + 2000, 400, 800, 600), DeskShelfStore.Place(OnDesk(), [Laptop, Desk4K with { Scale = 2 }])!.Value.Pixels);
    }

    [Fact]
    public void AShelfStaysOnASmallerScreenAndKeepsItsSavedPlace()
    {
        var shelf = OnDesk();
        var (_, pixels) = DeskShelfStore.Place(shelf, [Desk4K with { Work = new Rect(1920, 0, 1280, 400) }])!.Value;
        Assert.Equal(new Rect(1920 + 1280 - 600, 0, 600, 400), pixels);
        Assert.Equal(new ShelfPlace(1000, 200, 400, 300), shelf.Places["path:desk"]);
    }

    [Fact]
    public void AShelfOfAnAwayDisplayShowsOnThePrimaryOneAndGoesBack()
    {
        var shelf = OnDesk();
        var (screen, pixels) = DeskShelfStore.Place(shelf, [Laptop])!.Value;
        Assert.Equal(Laptop, screen);
        Assert.Equal(new Rect(1000, 200, 400, 300), pixels);

        // Moved while its display is away: that is remembered for the laptop only.
        DeskShelfStore.Moved(shelf, Laptop, new Rect(10, 20, 500, 350), [Laptop]);
        Assert.Equal("path:desk", shelf.Display);
        Assert.Equal(new Rect(10, 20, 500, 350), DeskShelfStore.Place(shelf, [Laptop])!.Value.Pixels);
        Assert.Equal(new Rect(1920 + 1500, 300, 600, 450), DeskShelfStore.Place(shelf, [Laptop, Desk4K])!.Value.Pixels);
    }

    [Fact]
    public void AShelfDraggedToAnotherDisplayLivesThere()
    {
        var shelf = OnDesk();
        DeskShelfStore.Moved(shelf, Laptop, new Rect(10, 20, 500, 350), [Laptop, Desk4K]);
        Assert.Equal("path:laptop", shelf.Display);
        Assert.Equal(new ShelfPlace(1000, 200, 400, 300), shelf.Places["path:desk"]);
        DeskShelfStore.Moved(shelf, Desk4K, new Rect(1920 + 300, 150, 600, 450), [Laptop, Desk4K]);
        Assert.Equal(("path:desk", new ShelfPlace(200, 100, 400, 300)), (shelf.Display, shelf.Places["path:desk"]));
    }

    [Fact]
    public void ANewShelfStartsOnThePrimaryDisplay()
    {
        var (screen, pixels) = DeskShelfStore.Place(new Shelf(), [Desk4K, Laptop])!.Value;
        Assert.Equal(Laptop, screen);
        Assert.Equal(new Rect(24, 24, 320, 240), pixels);
        Assert.Null(DeskShelfStore.Place(new Shelf(), []));
    }
}
