using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using Dockhaven.DesktopWidgets;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>A settings file that cannot be read is never saved over without a copy of it.</summary>
public sealed class UnreadableFileTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-unreadable-");

    public void Dispose()
    {
        AppCategories.UseForTests(null);
        _root.Delete(true);
    }

    public static TheoryData<string> Names => [.. SettingsBackup.Files];

    [Theory]
    [MemberData(nameof(Names))]
    public void ADamagedFileIsCopiedBeforeItIsReplaced(string name)
    {
        var path = Write(name, "{ this is not json");

        Load(name, path);
        Assert.Equal("{ this is not json", File.ReadAllText(path + ".bad"));
        Assert.True(Save(name, path));

        Assert.NotEqual("{ this is not json", File.ReadAllText(path));
        Assert.Equal("{ this is not json", File.ReadAllText(path + ".bad"));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void ALockedFileIsNotSavedOver(string name)
    {
        var path = Write(name, "what was there");

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Load(name, path);
        var saved = Save(name, path);

        Assert.Equal("what was there", File.ReadAllText(path));
        if (name is not ("desktop-widgets.json" or "launchpad.json" or "app-categories.json" or "desktop-shelves.json")) Assert.False(saved, "the save must say that it did not happen");
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AFileWithoutReadAccessIsNotSavedOver(string name)
    {
        var path = Write(name, "what was there");
        var file = new FileInfo(path);
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);
        var rules = file.GetAccessControl();
        rules.AddAccessRule(deny);
        file.SetAccessControl(rules);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllText(path));
            Load(name, path);
        }
        finally
        {
            rules.RemoveAccessRule(deny);
            file.SetAccessControl(rules);
        }
        Save(name, path);

        Assert.Equal("what was there", File.ReadAllText(path));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AMissingFileIsSavedAsAlways(string name)
    {
        var path = Path.Combine(_root.FullName, name);

        Load(name, path);

        Assert.True(Save(name, path));
        Assert.True(File.Exists(path));
        Assert.Empty(_root.GetFiles("*.bad"));
    }

    [Theory]
    [InlineData("settings.json", "null")]
    [InlineData("feature-settings.json", """{ "SurfaceOpacity": 7 }""")]
    [InlineData("desktop-widgets.json", "[]")]
    public void ContentThatIsJsonButNotTheSettingsIsCopiedToo(string name, string content)
    {
        var path = Write(name, content);

        Load(name, path);

        Assert.Equal(content, File.ReadAllText(path + ".bad"));
    }

    [Fact]
    public void ALaterDamageDoesNotOverwriteTheFirstCopyAndTheSameOneIsCopiedOnce()
    {
        var path = Write("launchpad.json", "first");
        LaunchStore.Load(path);
        File.WriteAllText(path, "second");
        LaunchStore.Load(path);
        LaunchStore.Load(path);

        var copies = _root.GetFiles("launchpad.json*.bad").Select(f => File.ReadAllText(f.FullName)).Order().ToList();

        Assert.Equal(["first", "second"], copies);
        Assert.Equal("first", File.ReadAllText(path + ".bad"));
    }

    [Fact]
    public void AFileThatCannotBeCopiedIsNotSavedOver()
    {
        var path = Write("launchpad.json", "damaged");
        Directory.CreateDirectory(path + ".bad"); // the copy cannot be written there

        LaunchStore.Load(path);
        LaunchStore.Save([], path);

        Assert.Equal("damaged", File.ReadAllText(path));
    }

    [Fact]
    public void AHeldFileIsSaidOnceAndEveryOtherFailedSaveEveryTime()
    {
        var path = Write("settings.json", "what was there");
        Assert.True(UnreadableFile.Tell(path));
        Assert.True(UnreadableFile.Tell(path));

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Preferences.Read(path);

        Assert.True(UnreadableFile.Tell(path));
        Assert.False(UnreadableFile.Tell(path));
        Assert.False(UnreadableFile.Tell(path));
    }

    [Fact]
    public void TheFullDocksFirstSettingsWaitWhileTheCompactOnesAreHeld()
    {
        var compact = Write("settings.json", """{ "AdvancedDock": false }""");
        var full = Path.Combine(_root.FullName, "feature-settings.json");
        Assert.True(App.CopiesIntoFullDock(full, compact));

        using (new FileStream(compact, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Preferences.Read(compact);

        // Defaults would be written now, and the person's own pins would never move into the full dock.
        Assert.False(App.CopiesIntoFullDock(full, compact));
        File.WriteAllText(full, "{}");
        Assert.False(App.CopiesIntoFullDock(full, Path.Combine(_root.FullName, "other.json")));
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_root.FullName, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static void Load(string name, string path)
    {
        switch (name)
        {
            case "settings.json": Preferences.Read(path); break;
            case "feature-settings.json": new DockSettingsStore(path).Load(); break;
            case "desktop-widgets.json": DeskStore.Load(path); break;
            case "launchpad.json": LaunchStore.Load(path); break;
            case "hidden-apps.json": _ = new HiddenApps(path); break;
            case "app-categories.json": AppCategories.UseForTests(path); AppCategories.IsChosen("x"); break;
            case "wallpaper-library.json": WallpaperLibrary.Load(path); break;
            case "desktop-shelves.json": DeskShelfStore.Load(path); break;
            default: throw new ArgumentOutOfRangeException(nameof(name), name, "a new backup file needs its saver here");
        }
    }

    /// <summary>Saves over the file as the dock would; false when the saver says it did not.</summary>
    private static bool Save(string name, string path)
    {
        switch (name)
        {
            case "settings.json": return Record.Exception(() => new Preferences().Save(path)) is not IOException;
            case "feature-settings.json": return new DockSettingsStore(path).Save(new DockSettings()) is null;
            case "desktop-widgets.json": DeskStore.Save(new DeskLayout(), path); return true;
            case "launchpad.json": LaunchStore.Save([], path); return true;
            case "hidden-apps.json": return new HiddenApps(path).Set("app", true);
            case "app-categories.json": AppCategories.UseForTests(path); AppCategories.Choose("app", "Games"); return true;
            case "wallpaper-library.json": return WallpaperLibrary.Load(path).Save() is null;
            case "desktop-shelves.json": DeskShelfStore.Save(new ShelfLayout(), path); return true;
            default: throw new ArgumentOutOfRangeException(nameof(name), name, "a new backup file needs its saver here");
        }
    }
}
