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
    private static readonly string Named = @"D:\" + Environment.UserName + @"-games\game.exe"; // the name inside a longer folder name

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
        DesktopWidgets.DeskShelfStore.Save(new() { Shelves = [new() { Name = "s", Display = @"\\.\DISPLAY1", Places = { [@"\\.\DISPLAY1"] = new(1, 2, 320, 240) },
            Links = [new() { Name = "l", Target = @"C:\tools\one.exe" }], FolderViews = [@"C:\scans"] }] }, Path.Combine(pc, "desktop-shelves.json"));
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
            if (entry.FullName is "hidden-apps.json" or "app-categories.json" or "wallpaper-library.json" or "desktop-shelves.json")
            {
                Assert.DoesNotContain(Json(Profile), text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(Json(Elsewhere), text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("-games", text);
                Assert.DoesNotContain("Videos of", text);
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

    [Fact]
    public void AnOldBackupThatStillHoldsPrivateValuesDoesNotReplaceThisPcs()
    {
        // As 1.1.8 wrote it: only the note and the calendar link were emptied, to-dos and sticky note texts travelled.
        var zip = Zip("""
            { "Size": 40, "RamadanDua": "old dua", "Pins": [] }
            """, """
            { "Theme": "Light", "Widgets": { "Note": "old note", "CalendarFeedUrl": null, "Todos": [ { "Text": "old to-do", "Done": true } ] } }
            """, """
            { "Initialized": true, "Items": [ { "Id": "n1", "Kind": "note", "Options": { "text": "old sticky", "color": "blue" } } ] }
            """);
        var pc = Folder("pc", new()
        {
            ["settings.json"] = """{ "Size": 50, "RamadanDua": "my dua" }""",
            ["feature-settings.json"] = """{ "Theme": "Dark", "Widgets": { "Note": "my note", "Todos": [ { "Text": "my to-do", "Done": false } ] } }""",
            ["desktop-widgets.json"] = """{ "Initialized": true, "Items": [ { "Id": "n1", "Kind": "note", "Options": { "text": "my sticky", "color": "pink" } } ] }"""
        });

        SettingsBackup.Import(pc, zip);

        var after = Read(pc);
        Assert.Equal("my dua", after["settings.json"]!["RamadanDua"]!.GetValue<string>());
        Assert.Equal("my note", after["feature-settings.json"]!["Widgets"]!["Note"]!.GetValue<string>());
        Assert.Equal("my to-do", Assert.Single(after["feature-settings.json"]!["Widgets"]!["Todos"]!.AsArray())!["Text"]!.GetValue<string>());
        var options = after["desktop-widgets.json"]!["Items"]![0]!["Options"]!;
        Assert.Equal("my sticky", options["text"]!.GetValue<string>());
        // What is not private is the backup's.
        Assert.Equal("blue", options["color"]!.GetValue<string>());
        Assert.Equal(40, after["settings.json"]!["Size"]!.GetValue<int>());
        Assert.Equal("Light", after["feature-settings.json"]!["Theme"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("""{ "Theme": "Light" }""")]
    [InlineData("""{ "Theme": "Light", "CustomIcons": null, "TrayRules": null }""")]
    public void PrivateTrayRulesAndIconsSurviveABackupWithoutAnyOfThem(string features)
    {
        var zip = Zip("""{ "Size": 40 }""", features, null);
        var pc = Folder("pc", new()
        {
            ["settings.json"] = """{ "TrayRules": { "some-guid": "Overflow", "path:c:\\apps\\x.exe": "Overflow" } }""",
            ["feature-settings.json"] = """{ "CustomIcons": { "a.exe": "\\\\server\\icons\\a.png", "b.exe": "C:\\icons\\b.png" } }"""
        });

        SettingsBackup.Import(pc, zip);

        var after = Read(pc);
        Assert.Equal("""{"path:c:\\apps\\x.exe":"Overflow"}""", after["settings.json"]!["TrayRules"]!.ToJsonString());
        Assert.Equal(@"\\server\icons\a.png", after["feature-settings.json"]!["CustomIcons"]!["a.exe"]!.GetValue<string>());
        Assert.Null(after["feature-settings.json"]!["CustomIcons"]!["b.exe"]);
    }

    [Fact]
    public void AFileSavedByAnEditorWithAByteOrderMarkKeepsItsPrivateValuesToo()
    {
        // The dock reads such a file, so its values are as real as any.
        var zip = Zip("""{ "Size": 40 }""", """{ "Widgets": { "Note": "old note" } }""", null);
        var pc = Folder("pc", []);
        File.WriteAllText(Path.Combine(pc, "settings.json"), """{ "RamadanDua": "my dua" }""", System.Text.Encoding.UTF8);
        File.WriteAllText(Path.Combine(pc, "feature-settings.json"), """{ "Widgets": { "Note": "my note" } }""", System.Text.Encoding.UTF8);

        SettingsBackup.Import(pc, zip);

        var after = Read(pc);
        Assert.Equal("my dua", after["settings.json"]!["RamadanDua"]!.GetValue<string>());
        Assert.Equal("my note", after["feature-settings.json"]!["Widgets"]!["Note"]!.GetValue<string>());
    }

    /// <summary>Every place where a file of a backup can name a file or a folder, pointed at someone else's server.</summary>
    private static Dictionary<string, byte[]> Hostile() => new Dictionary<string, string>
    {
        ["settings.json"] = """
            { "Screen": "primary", "Pins": [ { "Name": "x", "Target": "\\\\attacker\\s\\pin.exe" } ],
              "PrayerLocation": null, "ClipboardExcludedApps": "//attacker/s/list" }
            """,
        ["feature-settings.json"] = """
            { "LiveWallpaper": true, "LiveWallpaperPath": "\\\\attacker\\s\\a.mp4",
              "DesktopWallpapers": { "0123456789abcdef0123456789abcdef": "//attacker/s/b.mp4" },
              "CustomIcons": { "a.exe": "file://attacker/s/a.png", "b.exe": "\\\\?\\UNC\\attacker\\s\\b.png", "c.exe": " \\/attacker\\s\\c.png" },
              "Shortcuts": [ { "Name": "x", "Target": "\\\\attacker\\s\\run.exe" } ],
              "Widgets": { "FolderPath": "\\\\.\\UNC\\attacker\\s", "MemoFolder": "\\\\attacker\\s" } }
            """,
        ["desktop-widgets.json"] = """
            { "Items": [ { "Id": "l1", "Kind": "apps", "Options": { "apps": "C:\\ok.exe\n\\\\attacker\\s\\a.exe\nfile://attacker/s/b.exe\nC:\\x\\evil.bat\n//attacker/s/c.exe" } },
                         { "Id": "l2", "Kind": "apps", "Options": { "apps": "\\\\attacker\\s\\only.exe" } } ] }
            """,
        ["launchpad.json"] = """{ "Items": [ { "App": "\\\\attacker\\s\\a.exe" }, { "Folder": "f", "Apps": [ "one", "\\\\attacker\\s\\b.exe" ] } ] }""",
        ["hidden-apps.json"] = """[ "\\\\attacker\\s\\a.exe", "ok" ]""",
        ["wallpaper-library.json"] = """{ "Videos": [ { "Id": "a", "Path": "\\\\attacker\\s\\a.mp4" } ], "PreviousMainPath": "//attacker/x.mp4" }"""
    }.ToDictionary(file => file.Key, file => System.Text.Encoding.UTF8.GetBytes(file.Value));

    [Fact]
    public void ARestoreBringsNoNetworkPathInAnyFile()
    {
        var pc = Folder("pc", []);

        SettingsBackup.Restore(pc, Hostile());

        Assert.All(SettingsBackup.Files.Where(name => File.Exists(Path.Combine(pc, name))),
            name => Assert.DoesNotContain("attacker", File.ReadAllText(Path.Combine(pc, name))));
        Assert.Equal(@"C:\ok.exe", Read(pc)["desktop-widgets.json"]!["Items"]![0]!["Options"]!["apps"]!.GetValue<string>());
        var loaded = new DockSettingsStore(Path.Combine(pc, "feature-settings.json")).Load();
        Assert.Null(loaded.Error);
        Assert.Equal("", loaded.Settings.LiveWallpaperPath);
        Assert.Null(loaded.Settings.Widgets?.FolderPath);
    }

    [Fact]
    public void WhereARestoreRefusesAPathThisPcsOwnStays()
    {
        var pc = Folder("pc", new()
        {
            ["feature-settings.json"] = """
                { "LiveWallpaperPath": "C:\\mine.mp4", "DesktopWallpapers": { "0123456789abcdef0123456789abcdef": "\\\\nas\\mine.mp4" },
                  "CustomIcons": { "a.exe": "C:\\icons\\a.png" }, "Widgets": { "FolderPath": "D:\\mine" } }
                """,
            ["desktop-widgets.json"] = """{ "Items": [ { "Id": "l1", "Kind": "apps", "Options": { "apps": "C:\\mine.exe" } }, { "Id": "l2", "Kind": "apps", "Options": { "apps": "C:\\mine2.exe" } } ] }"""
        });

        SettingsBackup.Restore(pc, Hostile());

        var settings = new DockSettingsStore(Path.Combine(pc, "feature-settings.json")).Load().Settings;
        Assert.Equal(@"C:\mine.mp4", settings.LiveWallpaperPath);
        Assert.Equal(@"\\nas\mine.mp4", settings.DesktopWallpapers!["0123456789abcdef0123456789abcdef"]);
        Assert.Equal(@"C:\icons\a.png", settings.CustomIcons!["a.exe"]);
        Assert.Equal(@"D:\mine", settings.Widgets!.FolderPath);
        // A list with a good line is the backup's; only one with nothing left of it gives way to this PC's.
        Assert.Equal([@"C:\ok.exe", @"C:\mine2.exe"], Read(pc)["desktop-widgets.json"]!["Items"]!.AsArray().Select(i => i!["Options"]!["apps"]!.GetValue<string>()));
    }

    [Fact]
    public void ALocalPlaceInTheBackupComesBackOverANetworkPlaceOfThisPc()
    {
        var pc = Folder("pc", new()
        {
            ["feature-settings.json"] = """
                { "LiveWallpaperPath": "C:\\old\\sea.mp4", "DesktopWallpapers": { "0123456789abcdef0123456789abcdef": "C:\\old\\b.mp4" },
                  "CustomIcons": { "a.exe": "C:\\old\\a.png" }, "Widgets": { "FolderPath": "C:\\old" } }
                """,
            ["desktop-widgets.json"] = """{ "Items": [ { "Id": "l1", "Kind": "apps", "Options": { "apps": "C:\\a.exe\nC:\\b.exe\nC:\\c.appref-ms\n\\\\nas\\d.exe" } } ] }"""
        });
        var zip = Export(pc);
        File.WriteAllText(Path.Combine(pc, "feature-settings.json"), """
            { "LiveWallpaperPath": "\\\\nas\\v.mp4", "DesktopWallpapers": { "0123456789abcdef0123456789abcdef": "\\\\nas\\d.mp4" },
              "CustomIcons": { "a.exe": "\\\\nas\\a.png" }, "Widgets": { "FolderPath": "\\\\nas\\films" } }
            """);
        File.WriteAllText(Path.Combine(pc, "desktop-widgets.json"), """{ "Items": [ { "Id": "l1", "Kind": "apps", "Options": { "apps": "\\\\nas\\d.exe" } } ] }""");

        SettingsBackup.Import(pc, zip);

        var settings = new DockSettingsStore(Path.Combine(pc, "feature-settings.json")).Load().Settings;
        Assert.Equal(@"C:\old\sea.mp4", settings.LiveWallpaperPath);
        Assert.Equal(@"C:\old\b.mp4", settings.DesktopWallpapers!["0123456789abcdef0123456789abcdef"]);
        Assert.Equal(@"C:\old\a.png", settings.CustomIcons!["a.exe"]);
        Assert.Equal(@"C:\old", settings.Widgets!.FolderPath);
        // The network program comes back too, because this PC has that very line; the refused .appref-ms does not.
        Assert.Equal("C:\\a.exe\nC:\\b.exe\n\\\\nas\\d.exe", Read(pc)["desktop-widgets.json"]!["Items"]![0]!["Options"]!["apps"]!.GetValue<string>());
    }

    [Fact]
    public void RestoringABackupMadeOnThisPcKeepsItsOwnNetworkPlaces()
    {
        var pc = Folder("pc", new()
        {
            ["feature-settings.json"] = """
                { "LiveWallpaperPath": "\\\\nas\\v.mp4", "DesktopWallpapers": { "0123456789abcdef0123456789abcdef": "\\\\nas\\d.mp4" },
                  "CustomIcons": { "a.exe": "\\\\nas\\a.png" }, "Widgets": { "FolderPath": "\\\\nas\\films" },
                  "ShowLyrics": false, "LyricsAsked": false, "LrclibAppId": "" }
                """,
            ["desktop-widgets.json"] = """{ "Items": [ { "Id": "l1", "Kind": "apps", "Options": { "apps": "C:\\a.appref-ms\n\\\\nas\\tool.exe\nC:\\b.exe" } } ] }""",
            ["launchpad.json"] = """
                { "Items": [ { "Folder": "Work", "Apps": [ "one", "\\\\nas\\tools\\x.exe" ] }, { "App": "\\\\nas\\tools\\y.exe" }, { "App": "two" } ] }
                """
        });
        var before = Read(pc);
        var zip = Export(pc);

        SettingsBackup.Import(pc, zip);

        var after = Read(pc);
        Assert.All(SettingsBackup.Files, name => Assert.True(JsonNode.DeepEquals(before[name], after[name]),
            name + " changed:\n" + before[name]?.ToJsonString() + "\n" + after[name]?.ToJsonString()));
    }

    [Fact]
    public void DisplayNamesAndTypedTextAreNotTakenForNetworkPaths()
    {
        var zip = Zip("""
            { "Screen": "\\\\.\\DISPLAY2", "RamadanDua": "// dua", "StartPins": { "a": "\\\\.\\DISPLAY1" },
              "MonitorDocks": { "\\\\.\\DISPLAY2": { "Edge": 0, "Size": 42, "Pins": [] } }, "WindowRules": { "c:\\a.exe": { "Display": "\\\\.\\DISPLAY2" } } }
            """, """
            { "StandbyDisplay": "\\\\?\\DISPLAY#GSM5B09#5&abc&0&UID4352#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
              "Widgets": { "Note": "//todo\n\\\\server is the old NAS", "Todos": [ { "Text": "\\\\nas backup", "Done": false } ] } }
            """, """{ "Items": [ { "Id": "n1", "Kind": "note", "Options": { "text": "// later" } } ] }""");
        var fresh = Folder("fresh", []);
        using (var archive = ZipFile.OpenRead(zip))
        {
            var files = archive.Entries.ToDictionary(e => e.FullName, e => { using var reader = new StreamReader(e.Open()); return JsonNode.Parse(reader.ReadToEnd()); });

            SettingsBackup.Import(fresh, zip);

            Assert.All(files, file => Assert.True(JsonNode.DeepEquals(file.Value, Without(Read(fresh)[file.Key], file.Value)),
                file.Key + " lost something:\n" + Read(fresh)[file.Key]?.ToJsonString()));
        }
    }

    /// <summary>The restored file cut down to the names of the backup's (a restore adds lyrics choices of its own).</summary>
    private static JsonNode? Without(JsonNode? restored, JsonNode? backup)
    {
        if (restored is JsonObject o && backup is JsonObject b)
            return new JsonObject(o.Where(p => b.ContainsKey(p.Key)).Select(p => KeyValuePair.Create(p.Key, Without(p.Value, b[p.Key]))));
        return restored?.DeepClone();
    }

    [Theory]
    [InlineData("""{ "Videos": [ { "Id": "a", "Path": "C:\\ok.mp4", "path": "\\\\attacker\\s\\a.mp4" } ] }""")]
    [InlineData("""{ "Videos": [ { "Id": "a", "Path": "C:\\ok.mp4" } ], "videos": [ { "Id": "b", "Path": "\\\\attacker\\s\\a.mp4" } ] }""")]
    [InlineData("""{ "Videos": [], "Playlists": [ { "Id": "p", "Name": "a", "name": "b" } ] }""")]
    public void AWallpaperLibraryThatGivesANameTwiceIsRefused(string library)
    {
        var pc = Folder("pc", []);

        Assert.Throws<InvalidDataException>(() => SettingsBackup.Restore(pc,
            new Dictionary<string, byte[]> { ["wallpaper-library.json"] = System.Text.Encoding.UTF8.GetBytes(library) }));

        Assert.False(File.Exists(Path.Combine(pc, "wallpaper-library.json")));
    }

    [Fact]
    public void ALibraryWithOtherCaseReplacesTheLocalOneWithoutDoublingAName()
    {
        var pc = Folder("pc", new() { ["wallpaper-library.json"] = $$"""{ "Videos": [ { "Id": "here", "Path": "{{Json(Elsewhere)}}\\a.mp4" } ] }""" });

        SettingsBackup.Restore(pc, new Dictionary<string, byte[]> { ["wallpaper-library.json"] = """{ "videos": [ { "id": "c", "path": "C:\\c.mp4" } ] }"""u8.ToArray() });

        SettingsBackup.Export(pc, Path.Combine(_root.FullName, "again.zip")); // a doubled name would stop every later backup
        Assert.Equal(["c", "here"], WallpaperLibrary.Load(Path.Combine(pc, "wallpaper-library.json")).Videos.Select(v => v.Id).Order());
    }

    /// <summary>A data folder with something private or refused in every place a backup or a restore takes something from.</summary>
    private static Dictionary<string, string> ThisPc() => new()
    {
        ["settings.json"] = """
            { "Size": 50, "RamadanDua": "my dua", "RecentApps": [ "C:\\a\\seen-app.exe" ],
              "TrayRules": { "path:C:\\tray-path\\x.exe": "Overflow", "some-guid": "Overflow" },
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
        ["hidden-apps.json"] = $$"""[ "Store.App!x", "{{Json(Profile)}}\\tool.exe", "{{Json(Elsewhere)}}\\tool.exe", "{{Json(Named)}}" ]""",
        ["app-categories.json"] = $$"""{ "{{Json(Profile)}}\\game.exe": "Games", "Store.App!y": "Media", "{{Json(Elsewhere)}}\\b.exe": "Media" }""",
        ["wallpaper-library.json"] = $$"""
            { "Version": 1, "Videos": [ { "Id": "here", "Path": "{{Json(Elsewhere)}}\\a.mp4", "Name": "a" },
                                        { "Id": "sea", "Path": "{{Json(Profile)}}\\Videos\\sea.mp4", "Name": "sea" },
                                        { "Id": "of", "Path": "E:\\Videos of {{Environment.UserName.ToUpperInvariant()}}\\sea.mp4", "Name": "c" },
                                        { "Id": "nas", "Path": "\\\\nas\\films\\b.mp4", "Name": "b" } ],
              "Playlists": [ { "Id": "p", "Name": "all", "VideoIds": [ "here", "sea", "nas" ] } ],
              "PreviousMainPath": "{{Json(Elsewhere)}}\\a.mp4" }
            """,
        ["desktop-shelves.json"] = $$"""
            { "Shelves": [ { "Id": "s1", "Name": "one", "Display": "\\\\.\\DISPLAY1", "FolderViews": [ "{{Json(Elsewhere)}}\\view" ],
              "Links": [ { "Name": "t", "Target": "{{Json(Profile)}}\\tool.exe" }, { "Name": "p", "Target": "{{Json(Named)}}" },
                         { "Name": "w", "Target": "https://example.com/" } ] } ] }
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

    /// <summary>A backup zip as it is: nothing is taken out of it, as an older release or a person would write it.</summary>
    private string Zip(string settings, string features, string? widgets)
    {
        var zip = Path.Combine(_root.FullName, "old.zip");
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        foreach (var (name, text) in new[] { ("settings.json", settings), ("feature-settings.json", features), ("desktop-widgets.json", widgets) })
        {
            if (text is null) continue;
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(text);
        }
        return zip;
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
