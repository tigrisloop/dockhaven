using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>1.2.0 removed the Files app, the Azkar and verse widget and the Plugins widget. Settings written before still load.</summary>
public class RemovedFeatureTests
{
    [Fact]
    public void OldSettingsNamingRemovedWidgetsAndTheFilesAppLoadAndDropThem()
    {
        var path = Path.Combine(Path.GetTempPath(), "dockhaven-removed-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """
                {
                  "FolderStacks": { "C:\\Stuff": { "Mode": "files", "Sort": "name" } },
                  "EnabledPlugins": [ { "Id": "hello-links", "Hash": "0123456789abcdef0123456789abcdef" } ],
                  "Widgets": {
                    "Order": [ "azkar", "clock", "plugins" ], "Hidden": [ "plugins" ], "LayoutRevision": 10,
                    "Profiles": [ { "Name": "Work", "Order": [ "plugins", "azkar" ], "Hidden": [ "azkar" ] } ]
                  }
                }
                """);
            var (settings, error) = new DockSettingsStore(path).Load();
            Assert.Null(error);
            var widgets = settings.Widgets!;
            Assert.Equal("clock", widgets.EffectiveOrder[0]);
            Assert.Equal(WidgetIds.All.Count, widgets.EffectiveOrder.Count);
            Assert.DoesNotContain("azkar", widgets.VisibleWidgets);
            Assert.DoesNotContain("plugins", widgets.VisibleWidgets);
            // "files" meant the Files app; the same saved value now opens File Explorer.
            Assert.Equal(FolderStacks.Explorer, FolderStacks.For(settings.FolderStacks, @"C:\Stuff")!.Mode);
            // Plugins themselves stay: their Quick Search rows do not need the tile.
            Assert.Single(settings.EnabledPlugins!);
        }
        finally { File.Delete(path); }
    }
}
