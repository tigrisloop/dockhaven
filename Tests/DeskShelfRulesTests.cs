using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class DeskShelfRulesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dockhaven-shelf-" + Guid.NewGuid().ToString("N"));
    public DeskShelfRulesTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string File_(string name, int daysOld = 0, FileAttributes attributes = FileAttributes.Normal)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc).AddDays(-daysOld));
        if (attributes != FileAttributes.Normal) File.SetAttributes(path, attributes);
        return path;
    }

    [Fact]
    public void ATypedRuleIsReadTheSameWhateverWayItIsWritten() =>
        Assert.Equal([".pdf", ".docx", ".tar.gz"], DeskShelfRules.Extensions(["PDF", "*.docx", " .Pdf ", "", "..", "a\\b", null, ".tar.gz"]));

    [Theory]
    [InlineData("Report.PDF", false, true)]
    [InlineData("notes.txt", false, false)]
    [InlineData("backup.tar.gz", false, true)]
    [InlineData(".pdf", false, true)]
    [InlineData("scans.pdf", true, false)]   // a folder is not a PDF, whatever it is called
    public void ARuleChoosesByExtension(string name, bool folder, bool expected) =>
        Assert.Equal(expected, DeskShelfRules.Shows([".pdf", ".tar.gz"], name, folder));

    [Fact]
    public void NoRuleShowsEverything() =>
        Assert.True(DeskShelfRules.Shows([], "anything", folder: true));

    [Fact]
    public void AFolderViewShowsFoldersFirstThenTheNewestAndSkipsHiddenFiles()
    {
        File_("old.txt", daysOld: 5);
        File_("new.txt");
        File_("desktop.ini", attributes: FileAttributes.Hidden | FileAttributes.System);
        Directory.CreateDirectory(Path.Combine(_root, "Sub"));
        var view = DeskShelfRules.Read(_root, []);
        Assert.Equal(["Sub", "new.txt", "old.txt"], view.Entries.Select(e => e.Name));
        Assert.True(view.Entries[0].Folder);
        Assert.Equal(Path.Combine(_root, "new.txt"), view.Entries[1].Path);
        Assert.False(view.Missing);
        Assert.Equal(0, view.More);
    }

    [Fact]
    public void ARuleOnlyChoosesWhatIsShownAndEveryFileStaysWhereItIs()
    {
        var pdf = File_("a.pdf");
        var text = File_("b.txt");
        Assert.Equal(["a.pdf"], DeskShelfRules.Read(_root, [".pdf"]).Entries.Select(e => e.Name));
        Assert.True(File.Exists(pdf));
        Assert.True(File.Exists(text));
    }

    [Fact]
    public void AFolderWithThousandsOfFilesShowsOnlyTheNewestAndSaysHowManyMore()
    {
        for (var i = 0; i < 2500; i++) File_($"f{i:D4}.txt", daysOld: i);
        var view = DeskShelfRules.Read(_root, []);
        Assert.Equal(DeskShelfRules.MaxShown, view.Entries.Count);
        Assert.Equal(2500 - DeskShelfRules.MaxShown, view.More);
        Assert.Equal("f0000.txt", view.Entries[0].Name);
    }

    [Theory]
    [InlineData("gone")]
    [InlineData(@"\\server\share")]   // a folder view is never a network path, so no server is contacted
    [InlineData("relative")]
    [InlineData("")]
    public void AFolderThatCannotBeFollowedIsSaidToBeMissing(string folder)
    {
        var view = DeskShelfRules.Read(folder == "gone" ? Path.Combine(_root, "gone") : folder, []);
        Assert.True(view.Missing);
        Assert.Empty(view.Entries);
    }

    [Fact]
    public void AnOnlineOnlyFileIsMarkedSoThatItIsNeverFetchedForItsIcon()
    {
        var here = File_("here.txt");
        var away = File_("away.txt", daysOld: 1, FileAttributes.Offline);
        Assert.Equal([false, true], DeskShelfRules.Read(_root, []).Entries.Select(e => e.OnlineOnly));
        Assert.False(DeskShelfRules.OnlineOnly(here));
        Assert.True(DeskShelfRules.OnlineOnly(away));
        Assert.True(DeskShelfRules.OnlineOnly(Path.Combine(_root, "gone.txt")));   // unknown is treated as not to be read
    }
}
