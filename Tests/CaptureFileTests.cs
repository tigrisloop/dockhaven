using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Xunit;
using static Dockhaven.Tests.CaptureMarksTests;

namespace Dockhaven.Tests;

/// <summary>A capture saved to a file, in a throw-away folder. No test writes to the person's pictures or clipboard.</summary>
public sealed class CaptureFileTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 12, 28, 12, 5, 9);
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-capture-");
    public void Dispose() => _root.Delete(true);

    private static BitmapSource Page(Color color) => Picture(40, 30, (x, y) => x < 20 ? color : Colors.White);

    private static Color[][] Read(string path)
    {
        using var file = File.OpenRead(path);
        return Pixels(new PngBitmapDecoder(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0]);
    }

    private string[] Files() => Directory.GetFiles(_root.FullName, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order().ToArray()!;

    [Fact]
    public void TheSavedFileHasThePixelsItWasGiven()
    {
        var path = CaptureFile.Save(Page(Colors.Red), Path.Combine(_root.FullName, "new folder"), null, Noon);
        Assert.Equal("Capture 2026-12-28 12-05-09.png", Path.GetFileName(path));
        Assert.Equal(Pixels(Page(Colors.Red)), Read(path));
        Assert.Single(Files()); // no temporary file stays
    }

    [Fact]
    public void TwoCapturesOfTheSameSecondDoNotReplaceEachOther()
    {
        var first = CaptureFile.Save(Page(Colors.Red), _root.FullName, null, Noon);
        var second = CaptureFile.Save(Page(Colors.Blue), _root.FullName, null, Noon);
        Assert.Equal("Capture 2026-12-28 12-05-09 (2).png", Path.GetFileName(second));
        Assert.Equal(Pixels(Page(Colors.Red)), Read(first));
        Assert.Equal(Pixels(Page(Colors.Blue)), Read(second));
    }

    [Fact]
    public void SavingAgainReplacesTheEarlierFileSoNoEarlierPictureStays()
    {
        var path = CaptureFile.Save(Page(Colors.Red), _root.FullName, null, Noon);
        var again = CaptureFile.Save(Page(Colors.Black), Path.Combine(_root.FullName, "elsewhere"), path, Noon.AddMinutes(1));
        Assert.Equal(path, again);
        Assert.Equal(Pixels(Page(Colors.Black)), Read(path));
        Assert.Single(Files());
    }

    [Fact]
    public void AFileThatCannotBeReplacedIsReportedAndLeavesNothingElseBehind()
    {
        var path = CaptureFile.Save(Page(Colors.Red), _root.FullName, null, Noon);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) // as a viewer may hold it
        {
            var error = Record.Exception(() => CaptureFile.Save(Page(Colors.Black), _root.FullName, path, Noon));
            Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString() ?? "no error");
        }
        Assert.Equal(Pixels(Page(Colors.Red)), Read(path));
        Assert.Single(Files());
    }

    [Fact]
    public void WhatAnEndedSaveLeftBehindIsRemovedAtTheNextOneAndNothingElseIs()
    {
        var abandoned = CaptureFile.StagingName();
        Assert.NotEqual(abandoned, CaptureFile.StagingName());
        var others = new[] { "dockhaven-capture-notes.partial", "dockhaven-capture-0123456789abcdef.partial",
            abandoned + ".txt", "x" + abandoned, "holiday.tmp", "Capture 2026-01-01 00-00-00.png" };
        foreach (var name in others.Append(abandoned)) File.WriteAllText(Path.Combine(_root.FullName, name), "x");
        CaptureFile.Save(Page(Colors.Red), _root.FullName, null, Noon);
        Assert.Equal(others.Append("Capture 2026-12-28 12-05-09.png").Order(), Files());
    }

    [Theory]
    [InlineData(@"D:\Shots", true)]
    [InlineData(@"\\server\share\shots", false)]
    [InlineData("//server/share", false)]
    [InlineData(@"shots", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TheFolderIsTheChosenOneOnlyWhenItIsAFullLocalPath(string? chosen, bool kept)
    {
        var own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Dockhaven");
        Assert.Equal(kept ? chosen : own, CaptureFile.Folder(chosen));
    }
}
