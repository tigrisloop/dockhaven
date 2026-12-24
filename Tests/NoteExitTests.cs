using System.IO;
using System.Reflection;
using System.Windows.Controls;
using Dockhaven.DesktopWidgets;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>Both notes wait for a pause in the typing before they save. The dock closing in that moment must not lose the text.</summary>
[Collection("UiText")]
public class NoteExitTests
{
    [Fact]
    public void ClosingTheDockSavesTheNoteThatIsStillBeingTyped() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var widget = new NoteWidget();
        var saved = widget.Current;
        widget.SettingsUpdateRequested += (_, change) => saved = change(saved);
        Field<TextBox>(widget, "_box").Text = "typed just now";

        widget.Dispose();

        Assert.Equal("typed just now", saved.Note);
    });

    [Fact]
    public void ClosingTheDockSavesTheDesktopNoteThatIsStillBeingTyped() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var file = Path.Combine(App.DataDirectory, "desktop-widgets.json");
        Directory.CreateDirectory(App.DataDirectory);
        File.WriteAllText(file, """{ "Initialized": true, "Items": [ { "Id": "note", "Kind": "notes", "Size": "Medium" } ] }""");
        try
        {
            var manager = new DeskWidgetManager();
            var item = Assert.Single(manager.Items);
            // Never shown: no window appears on the desktop of whoever runs the tests.
            var window = new DeskWidgetWindow(manager, item, DeskCatalog.Find(item.Kind)!);
            Field<List<DeskWidgetWindow>>(manager, "_windows").Add(window);
            Field<TextBox>(window.Widget, "_box").Text = "typed just now";

            manager.Dispose();

            Assert.Equal("typed just now", Assert.Single(DeskStore.Load().Items).Options["text"]);
        }
        finally { File.Delete(file); }
    });

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
}
