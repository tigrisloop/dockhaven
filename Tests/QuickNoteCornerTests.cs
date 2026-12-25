using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.DesktopWidgets;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class QuickNoteCornerTests
{
    private static readonly Int32Rect Screen = new(-1920, 0, 1920, 1080);

    [Theory]
    [InlineData(Corner.TopLeft, -1920, 0)]
    [InlineData(Corner.TopRight, -56, 0)]
    [InlineData(Corner.BottomLeft, -1920, 1024)]
    [InlineData(Corner.BottomRight, -56, 1024)]
    public void TheTileStandsInItsCorner(Corner corner, int x, int y) =>
        Assert.Equal(new Int32Rect(x, y, 56, 56), QuickNoteCorner.TileRect(corner, Screen, 56));

    [Fact]
    public void ThePointerOnTheTileIsStillInTheCorner()
    {
        var tile = new Int32Rect(-56, 1024, 56, 56);
        Assert.Equal(Corner.BottomRight, QuickNoteCorner.Hit(Corner.BottomRight, tile, -30, 1040, Corner.None));
        Assert.Equal(Corner.None, QuickNoteCorner.Hit(Corner.BottomRight, tile, -100, 1040, Corner.None));
        // The same corner of another display is another visit.
        Assert.Equal(Corner.None, QuickNoteCorner.Hit(Corner.BottomRight, tile, 1919, 1079, Corner.BottomRight));
        Assert.Equal(Corner.TopLeft, QuickNoteCorner.Hit(Corner.BottomRight, tile, 0, 0, Corner.TopLeft));
    }

    [Theory]
    [InlineData(Corner.TopLeft)]
    [InlineData(Corner.TopRight)]
    [InlineData(Corner.BottomLeft)]
    [InlineData(Corner.BottomRight)]
    [InlineData(Corner.None)]
    public void NewNotesStayOnTheScreenAndDoNotCoverEachOther(Corner corner)
    {
        var area = new Rect(-1920, 0, 1920, 1032);
        var size = new Size(344, 164);
        var taken = new List<Rect>();
        for (var i = 0; i < 8; i++)
        {
            var spot = new Rect(QuickNoteCorner.Spot(corner, area, size, 16, taken), size);
            Assert.True(area.Contains(spot), $"note {i}: {spot}");
            Assert.DoesNotContain(taken, other => Rect.Intersect(other, spot) is { IsEmpty: false, Width: > 0, Height: > 0 });
            taken.Add(spot);
        }
        // The first one is the closest to the corner that was used (bottom right when there was none).
        var left = corner is Corner.TopLeft or Corner.BottomLeft;
        var top = corner is Corner.TopLeft or Corner.TopRight;
        Assert.Equal(left ? area.Left + 16 : area.Right - 16 - size.Width, taken[0].X);
        Assert.Equal(top ? area.Top + 16 : area.Bottom - 16 - size.Height, taken[0].Y);
    }

    [Fact]
    public void ANewNoteIsANewNotesWidgetAndItsTextSurvivesTheDockClosing() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var file = Path.Combine(App.DataDirectory, "desktop-widgets.json");
        Directory.CreateDirectory(App.DataDirectory);
        File.WriteAllText(file, """{ "Initialized": true, "Items": [ { "Id": "old", "Kind": "notes", "Size": "Medium", "Options": { "text": "old note" } } ] }""");
        try
        {
            var manager = new DeskWidgetManager();
            var item = manager.NewNoteItem(Corner.BottomRight, new Rect(0, 0, 1920, 1032), 1);
            Assert.Equal(("notes", true), (item.Kind, item.PixelPosition));
            Assert.Equal(2, manager.Items.Count);
            // Never shown: no window appears on the desktop of whoever runs the tests.
            var window = new DeskWidgetWindow(manager, item, DeskCatalog.Find(item.Kind)!);
            Field<List<DeskWidgetWindow>>(manager, "_windows").Add(window);
            Field<TextBox>(window.Widget, "_box").Text = "typed just now";

            manager.Dispose();

            Assert.Equal(["old note", "typed just now"], DeskStore.Load().Items.Select(i => i.Options["text"]));
        }
        finally { File.Delete(file); }
    });

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
}
