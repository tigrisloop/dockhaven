using System.IO;
using System.IO.Compression;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Mouse tools hook input, so a backup carries them but restoring one switches none of them on.</summary>
public sealed class MouseToolsRestoreTests : IDisposable
{
    private static readonly MouseToolsSettings All = new() { Shake = true, CtrlTwice = true, HideWhileTyping = true, ClickRings = true, Back = "lock" };
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-mouse-restore-");

    public void Dispose() => _root.Delete(true);

    private (string Folder, DockSettingsStore Store) Pc(string name, MouseToolsSettings? tools)
    {
        var folder = _root.CreateSubdirectory(name).FullName;
        var store = new DockSettingsStore(Path.Combine(folder, "feature-settings.json"));
        Assert.Null(store.Save(new DockSettings(MouseTools: tools)));
        return (folder, store);
    }

    private string Backup(string folder)
    {
        var zip = Path.Combine(_root.FullName, "backup.zip");
        SettingsBackup.Export(folder, zip);
        return zip;
    }

    [Fact]
    public void ABackupCarriesThemAndTheyLoadAsSaved()
    {
        var (folder, store) = Pc("here", All);
        Assert.Equal(All, store.Load().Settings.MouseTools);
        using var zip = ZipFile.OpenRead(Backup(folder));
        using var entry = new StreamReader(zip.GetEntry("feature-settings.json")!.Open());
        Assert.Contains("\"CtrlTwice\": true", entry.ReadToEnd());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestoringSwitchesNothingOn(bool hasItsOwn)
    {
        var zip = Backup(Pc("theirs", All).Folder);
        var mine = hasItsOwn ? new MouseToolsSettings { Middle = "overview" } : null;
        var (folder, store) = Pc("mine", mine);

        SettingsBackup.Import(folder, zip);

        Assert.Equal(mine, store.Load().Settings.MouseTools);
    }
}
