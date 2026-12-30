using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.DesktopWidgets;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class QuickNoteTests
{
    [Fact]
    public void NewNotesStayOnTheScreenAndDoNotCoverEachOther()
    {
        var area = new Rect(-1920, 0, 1920, 1032);
        var size = new Size(344, 164);
        var taken = new List<Rect>();
        for (var i = 0; i < 8; i++)
        {
            var spot = new Rect(DeskWidgetManager.NoteSpot(area, size, 16, taken), size);
            Assert.True(area.Contains(spot), $"note {i}: {spot}");
            Assert.DoesNotContain(taken, other => Rect.Intersect(other, spot) is { IsEmpty: false, Width: > 0, Height: > 0 });
            taken.Add(spot);
        }
        // The first one is in the bottom right corner.
        Assert.Equal(new Point(area.Right - 16 - size.Width, area.Bottom - 16 - size.Height), taken[0].TopLeft);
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
            var item = manager.NewNoteItem(new Rect(0, 0, 1920, 1032), 1);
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
