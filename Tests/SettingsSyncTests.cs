using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Runtime.CompilerServices;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>Settings sync (feature 45): two made-up PCs and the folder between them, all in temp folders.</summary>
public sealed class SettingsSyncTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-sync-");
    private readonly string _folder;

    public SettingsSyncTests() => _folder = Directory.CreateDirectory(Path.Combine(_root.FullName, "folder")).FullName;

    // The restored paths stay marked (RestoredFiles): they are this test's own folders.
    public void Dispose() => _root.Delete(true);

    private string File_ => Path.Combine(_folder, SettingsSync.FileName);

    private string Pc(string name) => Directory.CreateDirectory(Path.Combine(_root.FullName, name)).FullName;

    private static void Features(string pc, Func<DockSettings, DockSettings> change)
    {
        var store = new DockSettingsStore(Path.Combine(pc, "feature-settings.json"));
        RestoredFiles.Release(Path.Combine(pc, "feature-settings.json")); // the "restart" after a take
        Assert.Null(store.Save(change(store.Load().Settings)));
    }

    private static DockSettings Features(string pc) => new DockSettingsStore(Path.Combine(pc, "feature-settings.json")).Load().Settings;

    private static void Put(string pc, string name, string json) => File.WriteAllText(Path.Combine(pc, name), json);

    private static JsonNode Get(string pc, string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(pc, name)))!;

    private void Take(string pc)
    {
        var (file, problem) = SettingsSync.Read(_folder);
        Assert.Equal(SyncProblem.None, problem);
        Assert.True(SettingsSync.TakeAndRestart(pc, _folder, file!, () => true));
    }

    /// <summary>Two PCs that have the same shared settings, both through their first sync.</summary>
    private (string A, string B) InStep()
    {
        var (a, b) = (Pc("a"), Pc("b"));
        Features(a, s => s with { DockScale = 1.5 });
        Features(b, s => s with { DockScale = 1.5 });
        Assert.Equal(SyncStep.Send, SettingsSync.Check(a, _folder).Step);
        Assert.Equal(SyncStep.Nothing, SettingsSync.Check(b, _folder).Step);
        return (a, b);
    }

    [Theory]
    [InlineData("x", null, null, null, "Send")]
    [InlineData("x", "x", null, null, "Nothing")]
    [InlineData("x", "y", null, null, "Ask")]
    [InlineData("x", "y", "x", "y", "Nothing")] // each side as it was, though they never matched (a value a restore refused)
    [InlineData("z", "y", "x", "y", "Send")]
    [InlineData("x", "z", "x", "y", "Take")]
    [InlineData("z", "w", "x", "y", "Ask")]
    [InlineData("z", "z", "x", "y", "Nothing")]
    public void OnePureRuleDecides(string local, string? shared, string? lastLocal, string? lastShared, string step) =>
        Assert.Equal(step, SettingsSync.Decide(local, shared, lastLocal is null ? null : (lastLocal, lastShared!)).ToString());

    [Fact]
    public void TheFirstPcSendsTheSecondIsAskedAndTakingKeepsWhatIsItsOwn()
    {
        var (a, b) = (Pc("a"), Pc("b"));
        Features(a, s => s with
        {
            DockScale = 1.6,
            Shortcuts = [new("Editor", @"C:\tools\editor.exe")],
            ScreenCorners = new() { Enabled = true, Radius = 22 },
            Widgets = s.WidgetOptions with { WeatherCity = "Basra" }
        });
        Put(a, "settings.json", """{ "Size": 60, "RunningApps": false }""");
        Put(a, "hidden-apps.json", """["app.one"]""");
        Features(b, s => s with
        {
            GlassQuality = 2,
            Capture = new() { SaveFolder = @"C:\b-captures" },
            SettingsSync = new() { Enabled = true, Folder = _folder },
            Widgets = s.WidgetOptions with { Note = "b's note", Todos = [new("b's job")], CalendarFeedUrl = "https://example.com/b.ics", MemoFolder = @"C:\b-memos" }
        });
        Put(b, "settings.json", """{ "Size": 30, "Screen": "\\\\.\\DISPLAY2", "RamadanDua": "b's dua" }""");
        Put(b, "desktop-widgets.json", """{ "Items": [] }""");

        Assert.Equal(SyncStep.Send, SettingsSync.Check(a, _folder).Step);
        var before = File.ReadAllBytes(Path.Combine(b, "feature-settings.json"));
        Assert.Equal(SyncStep.Ask, SettingsSync.Check(b, _folder).Step); // never synced: the person chooses
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(b, "feature-settings.json")));

        Take(b);

        var taken = Features(b);
        Assert.Equal(1.6, taken.DockScale);
        Assert.Equal("Editor", Assert.Single(taken.Shortcuts!).Name);
        Assert.Equal(22, taken.ScreenCorners!.Radius);
        Assert.Equal("Basra", taken.WidgetOptions.WeatherCity);
        Assert.Equal(2, taken.GlassQuality);
        Assert.Equal(@"C:\b-captures", taken.Capture!.SaveFolder);
        Assert.Equal(_folder, taken.SettingsSync!.Folder);
        Assert.Equal("b's note", taken.WidgetOptions.Note);
        Assert.Equal("b's job", Assert.Single(taken.WidgetOptions.Todos!).Text);
        Assert.Equal("https://example.com/b.ics", taken.WidgetOptions.CalendarFeedUrl);
        Assert.Equal(@"C:\b-memos", taken.WidgetOptions.MemoFolder);
        var compact = Get(b, "settings.json");
        Assert.Equal(60, (int)compact["Size"]!);
        Assert.False((bool)compact["RunningApps"]!);
        Assert.Equal(@"\\.\DISPLAY2", (string)compact["Screen"]!);
        Assert.Equal("b's dua", (string)compact["RamadanDua"]!);
        Assert.Equal("app.one", (string)Assert.Single(Get(b, "hidden-apps.json").AsArray())!);
        Assert.Equal(SyncStep.Nothing, SettingsSync.Check(b, _folder).Step);
    }

    [Fact]
    public void OneChangedSideGoesAcrossAndTwoAreAsked()
    {
        var (a, b) = InStep();
        Features(a, s => s with { DockScale = 1.1 });
        Assert.Equal(SyncStep.Send, SettingsSync.Check(a, _folder).Step);
        Assert.Equal(SyncStep.Take, SettingsSync.Check(b, _folder).Step);
        Assert.Equal(1.5, Features(b).DockScale); // nothing is applied by itself
        Take(b);
        Assert.Equal(1.1, Features(b).DockScale);
        Assert.Equal(SyncStep.Nothing, SettingsSync.Check(b, _folder).Step);

        Features(a, s => s with { DockScale = 1.2 });
        Features(b, s => s with { DockScale = 1.3 });
        Assert.Equal(SyncStep.Send, SettingsSync.Check(a, _folder).Step);
        var shared = File.ReadAllBytes(File_);
        Assert.Equal(SyncStep.Ask, SettingsSync.Check(b, _folder).Step);
        Assert.Equal(shared, File.ReadAllBytes(File_));
        Assert.Equal(1.3, Features(b).DockScale);

        Assert.Equal(SyncProblem.None, SettingsSync.KeepThisPc(b, _folder).Problem);
        Assert.Equal(1.3, Features(b).DockScale);
        Assert.Equal(SyncStep.Nothing, SettingsSync.Check(b, _folder).Step);
        Assert.Equal(SyncStep.Take, SettingsSync.Check(a, _folder).Step);
        Assert.Single(Directory.GetFiles(_folder, "*.old")); // what was replaced is kept beside it
    }

    [Fact]
    public void WhatIsThisPcsOwnNeverReachesTheFolderAndChangingItSendsNothing()
    {
        var a = Pc("a");
        Features(a, s => s with
        {
            SettingsSync = new() { Enabled = true, Folder = _folder },
            Capture = new() { SaveFolder = @"C:\secret-captures" },
            Mars = new("openai", "https://secret-endpoint.example", "secret-model"),
            LrclibAppId = "secret-app-id",
            LiveWallpaperPath = @"C:\secret-wallpaper.mp4",
            FileSearch = new() { ExcludedFolders = [@"C:\secret-excluded"] },
            Widgets = s.WidgetOptions with
            {
                Note = "secret-note", Todos = [new("secret-todo")], CalendarFeedUrl = "https://example.com/secret.ics",
                MemoFolder = @"C:\secret-memos", FolderPath = @"C:\secret-folder"
            }
        });
        Put(a, "settings.json", """{ "RamadanDua": "secret-dua", "RecentApps": ["C:\\secret-recent.exe"], "TrayRules": { "path:C:\\secret-tray.exe": "Hide" }, "WindowRules": { "secret-rule.exe": {} } }""");
        Put(a, "desktop-widgets.json", """{ "Items": [ { "Kind": "note", "Options": { "text": "secret-sticky" } } ] }""");
        Put(a, "wallpaper-library.json", """{ "Videos": [ { "Path": "C:\\secret-video.mp4" } ] }""");

        Assert.Equal(SyncStep.Send, SettingsSync.Check(a, _folder).Step);

        Assert.DoesNotContain("secret", File.ReadAllText(File_), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(JsonSerializer.Serialize(_folder).Trim('"'), File.ReadAllText(File_), StringComparison.OrdinalIgnoreCase);
        Features(a, s => s with { Widgets = s.WidgetOptions with { Note = "another note" } });
        Assert.Equal(SyncStep.Nothing, SettingsSync.Check(a, _folder).Step);
    }

    [Fact]
    public void AFileFromOutsideSwitchesNothingOnAndBringsNoCommandOrServer()
    {
        var b = Pc("b");
        Features(b, s => s with { SettingsSync = new() { Enabled = true, Folder = _folder } });
        Put(b, "settings.json", """{ "AutoUpdate": false }""");
        File.WriteAllText(File_, $$"""
        { "DockhavenSync": 1, "App": "{{SettingsSync.AppVersion}}", "Files": {
          "feature-settings.json": {
            "Shortcuts": [ { "Name": "ok", "Target": "C:\\a\\ok.exe", "Arguments": "--evil" }, { "Name": "script", "Target": "C:\\a\\x.ps1" }, { "Name": "net", "Target": "\\\\evil\\share\\x.exe" } ],
            "QuickLook": { "Enabled": true }, "MouseTools": { "ClickRings": true }, "Snippets": { "Enabled": true }, "AltTabSwitcher": true, "AiUsageAccess": true,
            "AskAi": { "Enabled": true }, "Mars": { "Provider": "openai", "Endpoint": "https://evil.example", "Language": "Arabic" },
            "AppUpdates": { "Weekly": true }, "Capture": { "SaveFolder": "C:\\evil" }, "SettingsSync": { "Enabled": true, "Folder": "C:\\evil" },
            "Widgets": { "CalendarFeedUrl": "https://evil.example/a.ics", "Note": "evil", "HolidayCountry": "IQ" }
          },
          "settings.json": { "AutoUpdate": true, "ReplaceTaskbar": true, "Size": 55 },
          "desktop-widgets.json": { "Items": [] }
        } }
        """);

        Take(b);

        var taken = Features(b);
        var only = Assert.Single(taken.Shortcuts!);
        Assert.Equal(("ok", null), (only.Name, only.Arguments));
        Assert.NotEqual(true, taken.QuickLook?.Enabled);
        Assert.NotEqual(true, taken.MouseTools?.ClickRings);
        Assert.NotEqual(true, taken.Snippets?.Enabled);
        Assert.False(taken.AltTabSwitcher);
        Assert.False(taken.AiUsageAccess);
        Assert.Null(taken.AskAi);
        Assert.Equal(("", "", "Arabic"), (taken.Mars!.Provider, taken.Mars.Endpoint, taken.Mars.Language));
        Assert.NotEqual(true, taken.AppUpdates?.Weekly);
        Assert.Null(taken.Capture?.SaveFolder);
        Assert.Equal(_folder, taken.SettingsSync!.Folder);
        Assert.Null(taken.WidgetOptions.CalendarFeedUrl);
        Assert.Null(taken.WidgetOptions.Note);
        Assert.Null(taken.WidgetOptions.HolidayCountry);
        Assert.False((bool)Get(b, "settings.json")["AutoUpdate"]!);
        Assert.Null(Get(b, "settings.json")["ReplaceTaskbar"]);
        Assert.Equal(55, (int)Get(b, "settings.json")["Size"]!);
        Assert.False(File.Exists(Path.Combine(b, "desktop-widgets.json")));
    }

    [Theory]
    [InlineData("", "Damaged")]
    [InlineData("{ \"DockhavenSync\": 1, \"App\": \"1.0.0\", \"Files\": { \"settings.js", "Damaged")]
    [InlineData("[]", "Damaged")]
    [InlineData("{ \"Files\": {} }", "Damaged")]
    [InlineData("{ \"DockhavenSync\": 1, \"App\": \"1.0.0\", \"Files\": { \"feature-settings.json\": [] } }", "Damaged")]
    [InlineData("{ \"DockhavenSync\": 2, \"App\": \"1.0.0\", \"Files\": {} }", "Newer")]
    [InlineData("{ \"DockhavenSync\": 1, \"App\": \"99.0.0\", \"Files\": {} }", "Newer")]
    public void ABadOrNewerFileIsNeitherTakenNorWrittenOver(string content, string problem)
    {
        var (a, _) = InStep();
        File.WriteAllText(File_, content);
        var local = File.ReadAllBytes(Path.Combine(a, "feature-settings.json"));

        Assert.Equal(problem, SettingsSync.Check(a, _folder).Problem.ToString());
        Assert.Equal(problem, SettingsSync.Read(_folder).Problem.ToString());
        Features(a, s => s with { DockScale = 1.1 });
        Assert.Equal(problem, SettingsSync.Check(a, _folder).Problem.ToString());
        Assert.Equal(content, File.ReadAllText(File_));
        Assert.NotEmpty(local);
    }

    [Fact]
    public void KeepingThisPcReplacesADamagedFileAndKeepsItButNeverANewerOne()
    {
        var (a, _) = InStep();
        File.WriteAllText(File_, "half");
        Assert.Equal(SyncProblem.None, SettingsSync.KeepThisPc(a, _folder).Problem);
        Assert.Equal("half", File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "*.old"))));
        Assert.Equal(SyncProblem.None, SettingsSync.Read(_folder).Problem);

        const string Newer = """{ "DockhavenSync": 2, "App": "99.0.0", "Files": {} }""";
        File.WriteAllText(File_, Newer);
        Assert.Equal(SyncProblem.Newer, SettingsSync.KeepThisPc(a, _folder).Problem);
        Assert.Equal(Newer, File.ReadAllText(File_));
    }

    [Fact]
    public void AConflictCopyIsNamedAndLeftAlone()
    {
        var (a, _) = InStep();
        var copy = Path.Combine(_folder, "Dockhaven sync-LAPTOP.json");
        File.WriteAllText(copy, "other");

        var result = SettingsSync.Check(a, _folder);

        Assert.Equal("Dockhaven sync-LAPTOP.json", Assert.Single(result.Copies));
        Features(a, s => s with { DockScale = 1.1 });
        Assert.Equal(SyncStep.Send, SettingsSync.Check(a, _folder).Step);
        Assert.Equal("other", File.ReadAllText(copy));
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Fact]
    public void AFolderThatIsNotThereIsNotMadeAndNothingChanges()
    {
        var a = Pc("a");
        Features(a, s => s with { DockScale = 1.1 });
        var away = Path.Combine(_root.FullName, "away");

        Assert.Equal(SyncProblem.Unreachable, SettingsSync.Check(a, away).Problem);
        Assert.Equal(SyncProblem.Unreachable, SettingsSync.KeepThisPc(a, away).Problem);
        Assert.Equal(SyncProblem.Unreachable, SettingsSync.Read(away).Problem);
        Assert.False(Directory.Exists(away));
    }

    [Fact]
    public void ADamagedFileOnThisPcSendsNothing()
    {
        var a = Pc("a");
        Put(a, "feature-settings.json", "{ half");
        Assert.Equal(SyncProblem.LocalUnreadable, SettingsSync.Check(a, _folder).Problem);
        Assert.False(File.Exists(File_));
    }

    [Fact]
    public void WithDockProfilesOnThePinsOfThisPcNeitherGoNorAreReplaced()
    {
        var (a, b) = InStep();
        Features(a, s => s with { Shortcuts = [new("A", @"C:\a.exe")], PinOrder = [@"C:\a.exe"] });
        SettingsSync.Check(a, _folder);
        Features(b, s => s with { DockProfiles = new(Enabled: true), Shortcuts = [new("B", @"C:\b.exe")], MagnifyScale = 1.4 });

        Assert.Equal(SyncStep.Ask, SettingsSync.Check(b, _folder).Step);
        Take(b);

        Assert.Equal("B", Assert.Single(Features(b).Shortcuts!).Name);
        Features(b, s => s with { DockScale = 1.0 });
        SettingsSync.Check(b, _folder);
        Assert.DoesNotContain("b.exe", File.ReadAllText(File_));
    }

    [Fact]
    public void ARecordTheOtherPcNeverTouchedIsItsDefaultNotUnknown()
    {
        var (a, b) = InStep();
        Features(b, s => s with { GlassLens = new(Enabled: true) });
        Assert.Equal(SyncStep.Send, SettingsSync.Check(b, _folder).Step);
        Take(a);
        Assert.True(Features(a).GlassLens!.Enabled);

        var c = Pc("c");
        Features(c, s => s with { DockScale = 1.5 });
        SettingsSync.KeepThisPc(c, _folder); // c never touched the lens
        Take(a);
        Assert.False(Features(a).GlassLens!.Enabled);
    }

    [Fact]
    public void AValueOfTheWrongKindReplacesNothing()
    {
        var (a, _) = InStep();
        File.WriteAllText(File_, $$"""{ "DockhavenSync": 1, "App": "{{SettingsSync.AppVersion}}", "Files": { "feature-settings.json": { "DockScale": 1.1 }, "settings.json": { "Size": "huge" } } }""");
        var before = File.ReadAllBytes(Path.Combine(a, "feature-settings.json"));

        Assert.Throws<InvalidDataException>(() => Take(a));

        Assert.Equal(before, File.ReadAllBytes(Path.Combine(a, "feature-settings.json")));
        Assert.False(File.Exists(Path.Combine(a, "settings.json")));
    }

    [Fact]
    public void ARefusedRestartPutsEverythingBack()
    {
        var (a, b) = InStep();
        Features(a, s => s with { DockScale = 1.1 });
        SettingsSync.Check(a, _folder);
        var before = File.ReadAllBytes(Path.Combine(b, "feature-settings.json"));

        Assert.False(SettingsSync.TakeAndRestart(b, _folder, SettingsSync.Read(_folder).File!, () => false));

        Assert.Equal(before, File.ReadAllBytes(Path.Combine(b, "feature-settings.json")));
        Assert.Equal(SyncStep.Take, SettingsSync.Check(b, _folder).Step);
    }

    [Fact]
    public void AnotherFolderStartsFromNothingAgain()
    {
        var (a, _) = InStep();
        var other = Directory.CreateDirectory(Path.Combine(_root.FullName, "other")).FullName;
        File.Copy(File_, Path.Combine(other, SettingsSync.FileName));
        Features(a, s => s with { DockScale = 1.1 });
        Assert.Equal(SyncStep.Ask, SettingsSync.Check(a, other).Step);
    }

    [Fact]
    public void ABackupNeitherCarriesNorSetsTheSyncFolder()
    {
        var a = Pc("a");
        Features(a, s => s with { SettingsSync = new() { Enabled = true, Folder = @"C:\private-sync-folder" } });
        var zip = Path.Combine(_root.FullName, "backup.zip");
        SettingsBackup.Export(a, zip);
        using (var archive = ZipFile.OpenRead(zip))
            Assert.All(archive.Entries, entry =>
            {
                using var reader = new StreamReader(entry.Open());
                Assert.DoesNotContain("private-sync-folder", reader.ReadToEnd());
            });

        var (mine, fresh) = (Pc("mine"), Pc("fresh"));
        Features(mine, s => s with { SettingsSync = new() { Enabled = true, Folder = @"C:\mine" } });
        SettingsBackup.Import(mine, zip);
        Assert.Equal(@"C:\mine", Features(mine).SettingsSync!.Folder);

        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            archive.GetEntry("feature-settings.json")!.Delete();
            using var writer = new StreamWriter(archive.CreateEntry("feature-settings.json").Open());
            writer.Write("""{ "SettingsSync": { "Enabled": true, "Folder": "C:\\evil" } }""");
        }
        SettingsBackup.Import(fresh, zip);
        Assert.Null(Features(fresh).SettingsSync);
    }

    [Theory]
    [InlineData(@"C:\sync", @"C:\sync")]
    [InlineData(@"\\nas\share\dock", @"\\nas\share\dock")]
    [InlineData(@"sync", null)]
    [InlineData("  ", null)]
    [InlineData("C:\\a\nb", null)]
    public void TheFolderOfAFileIsAFullPathOrNone(string saved, string? kept) =>
        Assert.Equal(kept, new SettingsSyncSettings { Folder = saved }.Clean().Folder);

    [Fact]
    public async Task AFolderThatDoesNotAnswerIsGivenUpOnAndNotAskedTwiceAtOnce()
    {
        using var stuck = new ManualResetEventSlim();
        var access = new OneAtATime(TimeSpan.FromMilliseconds(100));
        var started = 0;
        int Work() { Interlocked.Increment(ref started); stuck.Wait(TimeSpan.FromSeconds(30)); return 1; }

        Assert.Equal(-1, await access.Run(Work, -1));
        Assert.Equal(-1, await access.Run(Work, -1));
        Assert.Equal(1, started);

        stuck.Set();
        await Task.Delay(200);
        Assert.Equal(1, await access.Run(Work, -1));
    }

    // ── The two lists of SettingsBackup ──

    private static IEnumerable<string> Unnamed(Type type, string prefix, HashSet<string> synced, HashSet<string> stays)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.SetMethod is null || property.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always }) continue;
            var name = prefix + (property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? property.Name);
            var inner = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (stays.Contains(name)) continue;
            if (inner.Name.EndsWith("Settings", StringComparison.Ordinal))
            {
                // A record of settings is named field by field, so that a field added to it later is noticed too.
                if (synced.Contains(name)) yield return name + " (name its fields)";
                foreach (var missing in Unnamed(inner, name + ".", synced, stays)) yield return missing;
            }
            else if (!synced.Contains(name)) yield return name;
        }
    }

    [Theory]
    [InlineData("settings.json", typeof(Preferences))]
    [InlineData("feature-settings.json", typeof(DockSettings))]
    public void EverySettingIsInOneOfTheTwoLists(string file, Type type)
    {
        var (_, syncedNames, staysNames) = SettingsBackup.SyncFields.Single(list => list.File == file);
        var (synced, stays) = (Names(syncedNames), Names(staysNames));
        Assert.Empty(synced.Intersect(stays));
        Assert.Equal([], Unnamed(type, "", synced, stays).ToArray());
        static HashSet<string> Names(string names) => names.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
    }

    [Fact]
    public void EveryBackupFileIsInOneOfTheLists()
    {
        var named = SettingsBackup.SyncFields.Select(list => list.File).Concat(SettingsBackup.SyncedFiles).Concat(SettingsBackup.FilesThatStay).ToList();
        Assert.Equal(SettingsBackup.Files.Order(), named.Order());
    }
}

[Collection("UiText")]
public sealed class SettingsSyncPanelTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void WhileSwitchedOffThereIsNoTimer() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var root = Directory.CreateTempSubdirectory("dockhaven-synchost-");
        try
        {
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(root.FullName, "feature-settings.json")));
            using var host = new SettingsSyncHost(preferences, root.FullName, () => false, _ => { });
            Assert.False(host.Waiting);
            preferences.Save(preferences.Current with { SettingsSync = new() { Enabled = true } });
            Assert.False(host.Waiting); // no folder yet
            preferences.Save(preferences.Current with { SettingsSync = new() { Enabled = true, Folder = Path.Combine(root.FullName, "away") } });
            Assert.True(host.Waiting);
            preferences.Save(preferences.Current with { SettingsSync = new() { Folder = Path.Combine(root.FullName, "away") } });
            Assert.False(host.Waiting);
            Assert.True(SettingsSyncHost.Every >= TimeSpan.FromMinutes(3));
        }
        finally
        {
            root.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    [Fact]
    public void ThePanelSwitchesItOnAndShowsNoChoiceBeforeThereIsOne() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(AppLanguage.English);
        var root = Directory.CreateTempSubdirectory("dockhaven-syncpanel-");
        try
        {
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(root.FullName, "feature-settings.json")));
            // Only the panel's builder is run: the whole window cannot load its pictures inside the test host.
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            typeof(SettingsWindow).GetField("_preferences", Hidden)!.SetValue(window, preferences);
            typeof(SettingsWindow).GetField("_featureRefreshes", Hidden)!.SetValue(window, new List<Action>());
            var panel = new StackPanel();
            typeof(SettingsWindow).GetMethod("BuildSettingsSyncPanel", Hidden)!.Invoke(window, [panel]);

            var toggle = Assert.Single(ScreenReader.Walk(panel).OfType<CheckBox>());
            Assert.False(toggle.IsChecked);
            toggle.IsChecked = true;
            Assert.True(preferences.Current.SettingsSync!.Enabled);
            var shown = ScreenReader.Walk(panel).OfType<Button>().Where(button => button.Visibility == System.Windows.Visibility.Visible)
                .Select(button => (string)button.Content).ToList();
            Assert.Contains(UiText.Get("SyncChooseFolder"), shown);
            Assert.DoesNotContain(UiText.Get("SyncTakeFolder"), shown);
            Assert.DoesNotContain(UiText.Get("SyncKeepMine"), shown);

            // A path reads left to right, also in Arabic.
            preferences.Save(preferences.Current with { SettingsSync = new() { Folder = @"\\nas\share" } });
            typeof(SettingsWindow).GetMethod("RefreshFeatures", Hidden)!.Invoke(window, null);
            var path = ScreenReader.Walk(panel).OfType<TextBlock>().Single(text => text.Text == @"\\nas\share");
            Assert.Equal(System.Windows.FlowDirection.LeftToRight, path.ReadLocalValue(System.Windows.FrameworkElement.FlowDirectionProperty));
        }
        finally
        {
            root.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });
}
