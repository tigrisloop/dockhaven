using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>A restore never erases what a backup leaves out or a restore refuses: that stays as this PC has it.</summary>
public sealed class RestoreKeepsLocalTests : IDisposable
{
    private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static readonly string Elsewhere = @"D:\" + Environment.UserName + @"\portable"; // names the user, outside the profile

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-keep-");

    // The restored paths stay marked (RestoredFiles): they are this test's own folders, and clearing the list would
    // pull it away under a test that runs at the same time.
    public void Dispose() => _root.Delete(true);

    [Fact]
    public void RestoringABackupMadeOnThisPcChangesNothing()
    {
        var pc = Folder("pc", ThisPc());
        var zip = Export(pc);
        var before = Read(pc);

        SettingsBackup.Import(pc, zip);

        var after = Read(pc);
        Assert.All(SettingsBackup.Files, name => Assert.True(JsonNode.DeepEquals(before[name], after[name]),
            name + " changed:\n" + before[name]?.ToJsonString() + "\n" + after[name]?.ToJsonString()));
    }

    [Fact]
    public void FilesAsTheDockItselfWritesThemComeThroughUnchanged()
    {
        var pc = Folder("pc", []);
        Assert.Null(new DockSettingsStore(Path.Combine(pc, "feature-settings.json")).Save(new Models.DockSettings(
            Widgets: Models.WidgetSettings.Default with { Note = "n", Todos = [new("t")], MemoFolder = @"C:\memos" },
            Shortcuts: [new("One", @"C:\tools\one.exe", "--profile 1")],
            Mcp: new Services.Mcp.McpSettings(), AskAi: new Services.Ai.AskAiSettings(), LrclibAppId: "id")));
        new Preferences { RamadanDua = "d", RecentApps = [@"C:\a\b.exe"] }.Save(Path.Combine(pc, "settings.json"));
        DesktopWidgets.DeskStore.Save(new() { Items = [new() { Kind = "note", Options = new() { ["text"] = "s" } }] }, Path.Combine(pc, "desktop-widgets.json"));
        var before = Read(pc);
        var zip = Export(pc);

        SettingsBackup.Import(pc, zip);

        var after = Read(pc);
        Assert.All(SettingsBackup.Files, name => Assert.True(JsonNode.DeepEquals(before[name], after[name]),
            name + " changed:\n" + before[name]?.ToJsonString() + "\n" + after[name]?.ToJsonString()));
    }

    [Fact]
    public void ABackupHoldsNoPrivateData()
    {
        var zip = Export(Folder("pc", ThisPc()));

        using var archive = ZipFile.OpenRead(zip);
        Assert.Equal(SettingsBackup.Files.Order(), archive.Entries.Select(e => e.FullName).Order());
        foreach (var entry in archive.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            var text = JsonNode.Parse(reader.ReadToEnd())!.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            foreach (var secret in new[] { "private note", "buy milk", "private.ics", "Recordings", "my-app-id", "my dua", "seen-app", "tray-path", "sticky one", "sticky two" })
                Assert.DoesNotContain(secret, text);
            if (entry.FullName is "hidden-apps.json" or "app-categories.json" or "wallpaper-library.json")
            {
                Assert.DoesNotContain(Json(Profile), text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(Json(Elsewhere), text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void OnAPcWithNothingSavedThePrivateValuesStayEmptyAndProfilePathsFollowTheUser()
    {
        var zip = Export(Folder("pc", ThisPc()));
        var fresh = Folder("fresh", []);

        SettingsBackup.Import(fresh, zip);

        var files = Read(fresh);
        var widgets = files["feature-settings.json"]!["Widgets"]!;
        Assert.Null(widgets["Note"]);
        Assert.Null(widgets["Todos"]);
        Assert.Null(files["feature-settings.json"]!["Mcp"]);
        Assert.Empty(files["settings.json"]!["RecentApps"]!.AsArray());
        Assert.Null(files["desktop-widgets.json"]!["Items"]![0]!["Options"]!["text"]);
        Assert.Contains(Path.Combine(Profile, "tool.exe"), files["hidden-apps.json"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal("Games", files["app-categories.json"]![Path.Combine(Profile, "game.exe")]!.GetValue<string>());
        var videos = files["wallpaper-library.json"]!["Videos"]!.AsArray().Select(v => v!["Path"]!.GetValue<string>()).ToList();
        Assert.Equal([Path.Combine(Profile, "Videos", "sea.mp4")], videos); // the share and the other drive did not travel
    }

    [Fact]
    public void ADesktopWidgetIsMatchedByItsIdAndOneThatIsNotInTheBackupIsGone()
    {
        var pc = Folder("pc", new()
        {
            ["desktop-widgets.json"] = """{ "Items": [ { "Id": "n2", "Kind": "note", "Options": { "text": "second" } }, { "Id": "n1", "Kind": "note", "Options": { "text": "first" } } ] }"""
        });
        var zip = Export(pc);
        File.WriteAllText(Path.Combine(pc, "desktop-widgets.json"),
            """{ "Items": [ { "Id": "n1", "Kind": "note", "Options": { "text": "first, edited" } }, { "Id": "n3", "Kind": "note", "Options": { "text": "added later" } } ] }""");

        SettingsBackup.Import(pc, zip);

        var items = Read(pc)["desktop-widgets.json"]!["Items"]!.AsArray();
        Assert.Equal(["n2", "n1"], items.Select(i => i!["Id"]!.GetValue<string>()));
        Assert.Null(items[0]!["Options"]!["text"]);
        Assert.Equal("first, edited", items[1]!["Options"]!["text"]!.GetValue<string>());
    }

    [Fact]
    public void ANoteWrittenAfterABackupWithoutWidgetSettingsSurvivesIt()
    {
        var pc = Folder("pc", new() { ["feature-settings.json"] = """{ "Theme": "Light" }""" });
        var zip = Export(pc);
        File.WriteAllText(Path.Combine(pc, "feature-settings.json"), """{ "Theme": "Dark", "Widgets": { "Note": "written later", "WeatherCity": "Oslo" } }""");

        SettingsBackup.Import(pc, zip);

        var settings = new DockSettingsStore(Path.Combine(pc, "feature-settings.json")).Load().Settings;
        Assert.Equal("Light", settings.Theme.ToString());
        Assert.Equal("written later", settings.Widgets!.Note);
        // Everything else of the widgets is what the backup meant: the defaults.
        Assert.Equal(Models.WidgetSettings.Default.WeatherCity, settings.Widgets.WeatherCity);
        Assert.Equal(Models.WidgetSettings.Default.Hidden, settings.Widgets.Hidden);
    }

    [Theory]
    [InlineData("hidden-apps.json", """{ "not": "a list" }""")]
    [InlineData("app-categories.json", """[ "not an object" ]""")]
    [InlineData("wallpaper-library.json", """[ 1 ]""")]
    public void ANewFileOfTheWrongShapeRefusesTheWholeRestore(string name, string content)
    {
        var pc = Folder("pc", new() { ["settings.json"] = """{ "Size": 30 }""" });
        var files = new Dictionary<string, byte[]> { ["settings.json"] = """{ "Size": 60 }"""u8.ToArray(), [name] = System.Text.Encoding.UTF8.GetBytes(content) };

        Assert.Throws<InvalidDataException>(() => SettingsBackup.Restore(pc, files));

        Assert.Contains("30", File.ReadAllText(Path.Combine(pc, "settings.json")));
    }

    [Fact]
    public void ARestoreRefusesWhatSomeoneElsePutIntoTheNewFiles()
    {
        var pc = Folder("pc", []);
        var files = new Dictionary<string, byte[]>
        {
            ["hidden-apps.json"] = """[ "ok", 5, "", { } ]"""u8.ToArray(),
            ["app-categories.json"] = """{ "ok": "Games", "bad": "Nonsense", "worse": 3 }"""u8.ToArray(),
            ["wallpaper-library.json"] = """{ "videos": [ { "id": "a", "path": "\\\\host\\share\\a.mp4" }, { "id": "b", "path": "relative.mp4" }, { "id": "c", "path": "C:\\v\\c.mp4" }, 7 ], "previousMainPath": "//host/x.mp4" }"""u8.ToArray()
        };

        SettingsBackup.Restore(pc, files);

        var after = Read(pc);
        Assert.Equal("""["ok"]""", after["hidden-apps.json"]!.ToJsonString());
        Assert.Equal("""{"ok":"Games"}""", after["app-categories.json"]!.ToJsonString());
        Assert.DoesNotContain("host", after["wallpaper-library.json"]!.ToJsonString());
        Assert.Equal("c", Assert.Single(WallpaperLibrary.Load(Path.Combine(pc, "wallpaper-library.json")).Videos).Id);
    }

    /// <summary>A data folder with something private or refused in every place a backup or a restore takes something from.</summary>
    private static Dictionary<string, string> ThisPc() => new()
    {
        ["settings.json"] = """
            { "Size": 50, "RamadanDua": "my dua", "RecentApps": [ "C:\\a\\seen-app.exe" ],
              "TrayRules": { "path:C:\\tray-path\\x.exe": "Hide", "some-guid": "Hide" },
              "Pins": [ { "Name": "One", "Target": "C:\\tools\\one.exe" } ] }
            """,
        ["feature-settings.json"] = """
            { "ShowLyrics": true, "LyricsAsked": true, "LrclibAppId": "my-app-id",
              "Widgets": { "Note": "private note", "Todos": [ { "Text": "buy milk", "Done": false } ], "CalendarFeedUrl": "https://example.test/private.ics",
                           "MemoFolder": "C:\\Recordings", "WeatherCity": "Oslo" },
              "Mcp": { "Enabled": true }, "AskAi": { "Enabled": true },
              "CustomIcons": { "a.exe": "\\\\server\\icons\\a.png", "b.exe": "C:\\icons\\b.png" },
              "Shortcuts": [ { "Name": "Old script", "Target": "C:\\tools\\old.bat", "Arguments": null },
                             { "Name": "One", "Target": "C:\\tools\\one.exe", "Arguments": "--profile 1" },
                             { "Name": "Two", "Target": "C:\\tools\\one.exe", "Arguments": "--profile 2" } ] }
            """,
        ["desktop-widgets.json"] = """
            { "Initialized": true, "Items": [ { "Id": "n1", "Kind": "note", "Options": { "text": "sticky one", "color": "pink" } },
                                              { "Id": "n2", "Kind": "note", "Options": { "text": "sticky two" } } ] }
            """,
        ["launchpad.json"] = """{ "Items": [ { "App": "some-app" } ] }""",
        ["hidden-apps.json"] = $$"""[ "Store.App!x", "{{Json(Profile)}}\\tool.exe", "{{Json(Elsewhere)}}\\tool.exe" ]""",
        ["app-categories.json"] = $$"""{ "{{Json(Profile)}}\\game.exe": "Games", "Store.App!y": "Media", "{{Json(Elsewhere)}}\\b.exe": "Media" }""",
        ["wallpaper-library.json"] = $$"""
            { "Version": 1, "Videos": [ { "Id": "here", "Path": "{{Json(Elsewhere)}}\\a.mp4", "Name": "a" },
                                        { "Id": "sea", "Path": "{{Json(Profile)}}\\Videos\\sea.mp4", "Name": "sea" },
                                        { "Id": "nas", "Path": "\\\\nas\\films\\b.mp4", "Name": "b" } ],
              "Playlists": [ { "Id": "p", "Name": "all", "VideoIds": [ "here", "sea", "nas" ] } ],
              "PreviousMainPath": "{{Json(Elsewhere)}}\\a.mp4" }
            """
    };

    /// <summary>A path as it stands inside a JSON string.</summary>
    private static string Json(string path) => path.Replace(@"\", @"\\");

    private string Folder(string name, Dictionary<string, string> files)
    {
        var folder = _root.CreateSubdirectory(name).FullName;
        foreach (var (file, text) in files) File.WriteAllText(Path.Combine(folder, file), text);
        return folder;
    }

    private string Export(string folder)
    {
        var zip = Path.Combine(_root.FullName, "backup.zip");
        SettingsBackup.Export(folder, zip);
        return zip;
    }

    private static Dictionary<string, JsonNode?> Read(string folder) => SettingsBackup.Files.ToDictionary(name => name,
        name => File.Exists(Path.Combine(folder, name)) ? JsonNode.Parse(File.ReadAllText(Path.Combine(folder, name))) : null);
}
