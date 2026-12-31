using System.IO;
using System.IO.Compression;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>Features that were removed (the Files app, the Azkar and verse widget, plugins, the MCP server). Settings written before still load.</summary>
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
                  "Mcp": { "Enabled": true, "Tools": { "pin_app": "allow" } },
                  "Widgets": {
                    "Order": [ "azkar", "clock", "plugins" ], "Hidden": [ "plugins" ], "LayoutRevision": 10,
                    "Profiles": [ { "Name": "Home" }, { "Name": "Work", "Order": [ "plugins", "azkar" ], "Hidden": [ "azkar" ] } ]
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
            var work = widgets.SwitchProfile(1);
            Assert.DoesNotContain("azkar", work.VisibleWidgets);
            Assert.DoesNotContain("plugins", work.VisibleWidgets);
            // "files" meant the Files app; the same saved value now opens File Explorer.
            Assert.Equal(FolderStacks.Explorer, FolderStacks.For(settings.FolderStacks, @"C:\Stuff")!.Mode);
            // Plugin support and the MCP server are gone: their settings are not written back.
            Assert.Null(new DockSettingsStore(path).Save(settings));
            Assert.DoesNotContain("EnabledPlugins", File.ReadAllText(path));
            Assert.DoesNotContain("\"Mcp\"", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AnOldBackupNamingThemRestoresAndLoads()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-removed-");
        try
        {
            var zip = Path.Combine(folder.FullName, "old.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("feature-settings.json").Open()))
                writer.Write("""{ "FolderStacks": { "C:\\Stuff": { "Mode": "files" } }, "Widgets": { "Hidden": [ "azkar", "plugins" ] } }""");
            Assert.Equal(1, SettingsBackup.Import(folder.FullName, zip));
            var (settings, error) = new DockSettingsStore(Path.Combine(folder.FullName, "feature-settings.json")).Load();
            Assert.Null(error);
            Assert.DoesNotContain("azkar", settings.Widgets!.EffectiveOrder);
            Assert.Equal(FolderStacks.Explorer, FolderStacks.For(settings.FolderStacks, @"C:\Stuff")!.Mode);
        }
        finally { folder.Delete(true); }
    }
}
