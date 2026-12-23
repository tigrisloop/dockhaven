using System.IO;
using System.IO.Compression;
using System.Windows.Threading;
using Dockhaven.DesktopWidgets;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>A restore restarts the dock. What the closing dock still holds in memory must not go over the restored files.</summary>
public class RestoreThenCloseTests
{
    private static readonly Dictionary<string, string> Backup = new()
    {
        ["settings.json"] = """{ "Size": 58 }""",
        ["feature-settings.json"] = """{ "Theme": "Light" }""",
        ["desktop-widgets.json"] = """{ "Initialized": true, "Items": [ { "Id": "from-backup", "Kind": "analog", "Size": "Small" } ] }""",
        ["launchpad.json"] = """{ "Items": [ { "App": "from-backup" } ] }"""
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
    public void ClosingAfterARestoreLeavesAllFourRestoredFilesAsTheyAre() => Run(Backup.Keys, manager =>
    {
        // A file added to the backup must be added here too, and its saver must ask RestoredFiles first.
        Assert.Equal(SettingsBackup.Files.Order(), Backup.Keys.Order());
        var restored = Restore(Backup.Keys);
        Close(manager);
        Assert.Empty(Changed(restored));
        Assert.Equal("from-backup", Assert.Single(DeskStore.Load().Items).Id);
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
            File.Delete(Full("backup.zip"));
            if (Directory.Exists(Full("backup-before-restore"))) Directory.Delete(Full("backup-before-restore"), true);
        }
    });

    private static string Full(string name) => Path.Combine(App.DataDirectory, name);

    private static string Read(string name) => File.ReadAllText(Full(name));

    private static Dictionary<string, string> Restore(IEnumerable<string> names)
    {
        var zip = Full("backup.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var name in names)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(Backup[name]);
            }
        SettingsBackup.Import(App.DataDirectory, zip);
        return names.ToDictionary(name => name, Read);
    }

    private static IEnumerable<string> Changed(Dictionary<string, string> restored) =>
        restored.Where(file => Read(file.Key) != file.Value).Select(file => file.Key).ToList();

    /// <summary>The desktop widgets close, and every other saver of a backup file gets a turn with the old state.</summary>
    private static void Close(DeskWidgetManager manager)
    {
        manager.Dispose();
        new Preferences().Save();
        Assert.Null(new DockSettingsStore().Save(new DockSettings()));
        LaunchStore.Save([new LaunchEntry { App = "old" }]);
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
