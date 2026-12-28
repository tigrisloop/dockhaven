using System.IO;
using System.IO.Compression;
using System.Text;
using Dockhaven.DesktopWidgets;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>What a backup holds of the desktop shelves and what a restore lets back in. No folder path and no user name travel.</summary>
public sealed class DeskShelfBackupTests : IDisposable
{
    private const string Name = "desktop-shelves.json";
    private const string Monitor = @"path:\\?\display#gsm5b09#5&abc&0&uid4352#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    private const string Numbered = @"\\.\DISPLAY2";
    private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static readonly string Own = Path.Combine(Profile, "Documents", "plan.txt");
    private const string Other = @"C:\Users\somebody-else\Documents\theirs.txt";
    private const string Tool = @"D:\tools\editor.exe";
    private const string Web = "https://example.com/page";

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-shelfbackup-");

    public void Dispose() => _root.Delete(true);

    private string In(string folder) => Directory.CreateDirectory(Path.Combine(_root.FullName, folder)).FullName;

    private static Shelf OneShelf(string id, params string[] targets) => new()
    {
        Id = id,
        Name = "Work",
        Display = Monitor,
        Places = { [Monitor] = new ShelfPlace(10, 20, 320, 240), [Numbered] = new ShelfPlace(30, 40, 300, 200) },
        Links = targets.Select(target => new ShelfLink { Name = Path.GetFileNameWithoutExtension(target), Target = target }).ToList(),
        FolderViews = [@"D:\scans"],
        Extensions = [".pdf"]
    };

    private static void Write(string folder, params Shelf[] shelves) =>
        DeskShelfStore.Save(new ShelfLayout { Shelves = [.. shelves] }, Path.Combine(folder, Name));

    private static List<Shelf> Read(string folder) => DeskShelfStore.Load(Path.Combine(folder, Name)).Shelves;

    private static string Entry(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        using var reader = new StreamReader(archive.GetEntry(Name)!.Open());
        return reader.ReadToEnd();
    }

    private static void Restore(string folder, string json) =>
        SettingsBackup.Restore(folder, new Dictionary<string, byte[]> { [Name] = Encoding.UTF8.GetBytes(json) });

    [Fact]
    public void ABackupHoldsNoFolderPathAndNoUserName()
    {
        var folder = In("here");
        Write(folder, OneShelf("a", Own, Other, Tool, Web));
        var zip = Path.Combine(_root.FullName, "backup.zip");
        SettingsBackup.Export(folder, zip);
        var text = Entry(zip);
        Assert.DoesNotContain("scans", text);
        Assert.DoesNotContain("somebody-else", text);
        Assert.DoesNotContain("theirs", text);
        Assert.DoesNotContain(Profile.Replace(@"\", @"\\"), text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"%USERPROFILE%\\Documents\\plan.txt", text);
        Assert.Contains("editor.exe", text);
        Assert.Contains(Web, text);
        Assert.Contains("Work", text);
    }

    [Fact]
    public void OnAnotherPcTheShelvesComeBackWithTheirPlacesAndWithoutFolderViews()
    {
        var source = In("source");
        Write(source, OneShelf("a", Own, Tool, Web));
        var zip = Path.Combine(_root.FullName, "backup.zip");
        SettingsBackup.Export(source, zip);
        var target = In("target");

        SettingsBackup.Import(target, zip);

        var shelf = Assert.Single(Read(target));
        Assert.Equal((Monitor, "Work"), (shelf.Display, shelf.Name));
        Assert.Equal(new ShelfPlace(10, 20, 320, 240), shelf.Places[Monitor]);
        Assert.Equal(new ShelfPlace(30, 40, 300, 200), shelf.Places[Numbered]);
        Assert.Equal([Own, Tool, Web], shelf.Links.Select(link => link.Target));
        Assert.Equal([".pdf"], shelf.Extensions);
        Assert.Empty(shelf.FolderViews);
    }

    [Fact]
    public void OnTheSamePcARestoreKeepsTheFolderViewsAndTheShortcutsTheBackupCouldNotHold()
    {
        var folder = In("here");
        Write(folder, OneShelf("a", Own, Other, Tool));
        var zip = Path.Combine(_root.FullName, "backup.zip");
        SettingsBackup.Export(folder, zip);
        Write(folder, OneShelf("a", Other), OneShelf("made-later"));

        SettingsBackup.Import(folder, zip);

        var shelf = Assert.Single(Read(folder));
        Assert.Equal([@"D:\scans"], shelf.FolderViews);
        Assert.Equal([Other, Own, Tool], shelf.Links.Select(link => link.Target)); // a kept one goes back where it was
    }

    [Fact]
    public void ARestoreTakesNoNetworkPathScriptOrFolderViewFromABackup()
    {
        var folder = In("here");
        Restore(folder, """
            { "Shelves": [ { "Id": "a", "Name": "\\\\typed\\name", "Display": "\\\\server\\share",
              "FolderViews": [ "D:\\chosen-by-somebody-else", "\\\\server\\share" ],
              "Links": [
                { "Name": "share", "Target": "\\\\server\\share\\a.exe" },
                { "Name": "slashes", "Target": "//server/share/a.txt" },
                { "Name": "uri", "Target": "file://server/share/a.txt" },
                { "Name": "script", "Target": "C:\\a\\run.cmd" },
                { "Name": "up", "Target": "%USERPROFILE%\\..\\run.ps1" },
                { "Name": "good", "Target": "D:\\tools\\editor.exe" } ] } ] }
            """);
        var text = File.ReadAllText(Path.Combine(folder, Name));
        Assert.DoesNotContain("server", text);
        Assert.DoesNotContain("chosen-by-somebody-else", text);
        Assert.DoesNotContain("run.", text);
        var shelf = Assert.Single(Read(folder));
        Assert.Equal(@"\\typed\name", shelf.Name);   // typed text, nothing opens it
        Assert.Equal([Tool], shelf.Links.Select(link => link.Target));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("7")]
    // Objects, but not a layout: restored, the app could not read them and would start with no shelves.
    [InlineData("""{ "Shelves": {} }""")]
    [InlineData("""{ "Shelves": null }""")]
    [InlineData("{}")]
    [InlineData("""{ "Shelves": [ "a shelf" ] }""")]
    [InlineData("""{ "Shelves": [ { "Id": "a", "Links": {} } ] }""")]
    [InlineData("""{ "Shelves": [ { "Id": "a", "Places": [] } ] }""")]
    public void AFileThatIsNotALayoutStopsTheRestoreAndTheExport(string content)
    {
        var folder = In("here");
        Write(folder, OneShelf("a", Tool));
        var before = File.ReadAllText(Path.Combine(folder, Name));
        Assert.Throws<InvalidDataException>(() => Restore(folder, content));
        Assert.Equal(before, File.ReadAllText(Path.Combine(folder, Name)));

        File.WriteAllText(Path.Combine(folder, Name), content);
        Assert.Throws<InvalidDataException>(() => SettingsBackup.Export(folder, Path.Combine(_root.FullName, "backup.zip")));
    }
}
