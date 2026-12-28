using System.IO;
using System.IO.Compression;
using System.Windows.Threading;
using Dockhaven.DesktopWidgets;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>A restore restarts the dock. What the closing dock still holds in memory must not go over the restored files.</summary>
[Collection("UiText")] // NoteExitTests uses the same desktop-widgets.json
public class RestoreThenCloseTests
{
    private static readonly Dictionary<string, string> Backup = new()
    {
        ["settings.json"] = """{ "Size": 58 }""",
        ["feature-settings.json"] = """{ "Theme": "Light" }""",
        ["desktop-widgets.json"] = """{ "Initialized": true, "Items": [ { "Id": "widget-from-backup", "Kind": "analog", "Size": "Small" } ] }""",
        ["launchpad.json"] = """{ "Items": [ { "App": "app-from-backup" } ] }""",
        ["hidden-apps.json"] = """[ "hidden-from-backup" ]""",
        ["app-categories.json"] = """{ "shelved-from-backup": "Games" }""",
        ["wallpaper-library.json"] = """{ "Version": 1, "Videos": [ { "Id": "v", "Path": "C:\\videos\\video-from-backup.mp4" } ] }""",
        ["desktop-shelves.json"] = """{ "Shelves": [ { "Id": "s", "Name": "shelf-from-backup" } ] }"""
    };

    /// <summary>What shows that a file holds the backup's content and not what was there before.</summary>
    private static readonly Dictionary<string, string> Marks = new()
    {
        ["settings.json"] = "58",
        ["feature-settings.json"] = "Light",
        ["desktop-widgets.json"] = "widget-from-backup",
        ["launchpad.json"] = "app-from-backup",
        ["hidden-apps.json"] = "hidden-from-backup",
        ["app-categories.json"] = "shelved-from-backup",
        ["wallpaper-library.json"] = "video-from-backup",
        ["desktop-shelves.json"] = "shelf-from-backup"
    };

    [Fact]
    public void ADesktopWidgetSaveStillWaitingDoesNotOverwriteARestore() => Run(Backup.Keys, manager =>
    {
        manager.SetSnap(false); // a delayed save is now waiting
        var restored = Restore(Backup.Keys);
        Pump(TimeSpan.FromMilliseconds(900)); // it comes due
        Assert.Empty(Changed(restored));
    });

    [Fact]
    public void ClosingAfterARestoreLeavesAllRestoredFilesAsTheyAre() => Run(Backup.Keys, manager =>
    {
        // A file added to the backup must be added here too, and its saver must ask RestoredFiles first.
        Assert.Equal(SettingsBackup.Files.Order(), Backup.Keys.Order());
        var restored = Restore(Backup.Keys);
        Close(manager);
        Assert.Empty(Changed(restored));
        Assert.Equal("widget-from-backup", Assert.Single(DeskStore.Load().Items).Id);
    });

    [Fact]
    public void AFileTheBackupDoesNotHoldIsStillSaved() => Run(["feature-settings.json"], manager =>
    {
        var restored = Restore(["feature-settings.json"]);
        var before = Read("desktop-widgets.json");
        manager.SetSnap(false);
        Close(manager);
        Assert.Empty(Changed(restored));
        Assert.NotEqual(before, Read("desktop-widgets.json"));
    });

    /// <summary>Old files on disk and a running dock's desktop widgets that loaded them; everything is removed again afterwards.</summary>
    private static void Run(IEnumerable<string> names, Action<DeskWidgetManager> body) => Sta.Run(() =>
    {
        Directory.CreateDirectory(App.DataDirectory);
        foreach (var name in Backup.Keys) File.WriteAllText(Full(name), "{}");
        File.WriteAllText(Full("desktop-widgets.json"), """{ "Initialized": true, "Items": [ { "Id": "old", "Kind": "analog" } ] }""");
        try { body(new DeskWidgetManager()); }
        finally
        {
            RestoredFiles.Clear();
            foreach (var name in Backup.Keys) File.Delete(Full(name));
            AppCategories.UseForTests(null);
            File.Delete(Full("backup.zip"));
            if (Directory.Exists(Full("backup-before-restore"))) Directory.Delete(Full("backup-before-restore"), true);
        }
    });

    private static string Full(string name) => Path.Combine(App.DataDirectory, name);

    private static string Read(string name) => File.ReadAllText(Full(name));

    private static Dictionary<string, byte[]> Restore(IEnumerable<string> names)
    {
        SettingsBackup.Import(App.DataDirectory, Zip(Full("backup.zip"), names));
        Assert.All(names, name => Assert.Contains(Marks[name], Read(name)));
        return names.ToDictionary(name => name, name => File.ReadAllBytes(Full(name)));
    }

    private static string Zip(string zip, IEnumerable<string> names)
    {
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        foreach (var name in names)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(Backup[name]);
        }
        return zip;
    }

    private static IEnumerable<string> Changed(Dictionary<string, byte[]> restored) =>
        restored.Where(file => !File.ReadAllBytes(Full(file.Key)).SequenceEqual(file.Value)).Select(file => file.Key).ToList();

    [Fact]
    public void ARefusedRestartUndoesTheRestoreAndTheDockSavesAgain() => InFolder((folder, zip) =>
    {
        var before = Files(folder);
        Assert.False(SettingsBackup.ImportAndRestart(folder, zip, () =>
        {
            Assert.NotEqual(before, Files(folder)); // the files are in place when the restart is asked
            return false;
        }));
        Assert.Equal(before, Files(folder)); // launchpad.json was not there before and is gone again
        var features = Path.Combine(folder, "feature-settings.json");
        Assert.Null(new DockSettingsStore(features).Save(new DockSettings()));
        Assert.NotEqual(before["feature-settings.json"], File.ReadAllText(features));
    });

    [Fact]
    public void ARestoreThatFailsPartWayLeavesEveryFileAsItWas() => InFolder((folder, zip) =>
    {
        var before = Files(folder);
        // Open without delete sharing: the third file cannot be replaced after the first two were.
        using (new FileStream(Path.Combine(folder, "desktop-widgets.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var failure = Record.Exception(() => SettingsBackup.Import(folder, zip));
            Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString() ?? "no error");
        }
        Assert.Equal(before, Files(folder));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
        Assert.False(RestoredFiles.Keeps(Path.Combine(folder, "settings.json")));
    });

    [Fact]
    public void ARestoreThatCannotBeUndoneSaysWhereThePreviousFilesAre() => InFolder((folder, zip) =>
    {
        var before = Files(folder);
        var settings = Path.Combine(folder, "settings.json");
        FileStream? held = null;
        var failure = Record.Exception(() => SettingsBackup.ImportAndRestart(folder, zip, () =>
        {
            held = new FileStream(settings, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }));
        held?.Dispose();
        var undo = Assert.IsType<RestoreUndoException>(failure);
        Assert.Equal(before["settings.json"], File.ReadAllText(Path.Combine(undo.Folder, "settings.json")));
        Assert.Equal(before["feature-settings.json"], Files(folder)["feature-settings.json"]); // the others went back
        Assert.False(RestoredFiles.Keeps(settings));
    });

    [Fact]
    public void ALaterRestoreDoesNotOverwriteTheCopiesOfAnEarlierOne() => InFolder((folder, zip) =>
    {
        var before = Files(folder);
        SettingsBackup.Import(folder, zip);
        SettingsBackup.Import(folder, zip);
        var copies = Directory.GetFiles(Path.Combine(folder, "backup-before-restore"), "settings.json", SearchOption.AllDirectories);
        Assert.Contains(copies, copy => File.ReadAllText(copy) == before["settings.json"]);
    });

    [Fact]
    public void ADockThatCannotBeStartedAgainSaysSo()
    {
        string? told = null;
        App.Relaunch(Path.Combine(Path.GetTempPath(), "dockhaven-no-such-folder", "no-such-program.exe"), message => told = message);
        Assert.NotNull(told);
    }

    /// <summary>A data folder of its own with three old settings files (no launchpad.json) and a backup of all four.</summary>
    private static void InFolder(Action<string, string> body)
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-rollback-");
        try
        {
            foreach (var name in Backup.Keys.Except(["launchpad.json"])) File.WriteAllText(Path.Combine(folder.FullName, name), """{ "Old": 1 }""");
            body(folder.FullName, Zip(Path.Combine(folder.FullName, "backup.zip"), Backup.Keys));
        }
        finally { folder.Delete(true); }
    }

    private static Dictionary<string, string> Files(string folder) => Backup.Keys
        .Where(name => File.Exists(Path.Combine(folder, name)))
        .ToDictionary(name => name, name => File.ReadAllText(Path.Combine(folder, name)));

    /// <summary>The desktop widgets close, and every other saver of a backup file gets a turn with the old state.</summary>
    private static void Close(DeskWidgetManager manager)
    {
        manager.Dispose();
        new Preferences().Save();
        Assert.Null(new DockSettingsStore().Save(new DockSettings()));
        LaunchStore.Save([new LaunchEntry { App = "old" }]);
        new HiddenApps(Full("hidden-apps.json")).Set("old", true);
        AppCategories.UseForTests(null);   // read again, as a saver in the closing dock would hold it
        AppCategories.Choose("old", "Media");
        WallpaperLibrary.Load(Full("wallpaper-library.json")).Save();
        DeskShelfStore.Save(new ShelfLayout());
    }

    private static void Pump(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = time };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
