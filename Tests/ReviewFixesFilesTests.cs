using System.IO;
using Dockhaven.Files;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class ReviewFixesFilesTests
{
    [Theory]
    [InlineData(0, true, false, false, true)]
    [InlineData(0, false, false, false, false)]
    [InlineData(0x00270005, false, false, true, false)] // user skipped: not a failure
    [InlineData(unchecked((int)0x80070005), false, true, false, false)]
    [InlineData(0x00270006, false, false, false, true)] // merged folder
    [InlineData(0x0027000C, false, false, false, true)] // keep both
    [InlineData(0x0027000A, false, false, false, true)] // already there
    [InlineData(0x0027000E, true, false, false, true)]
    public void CopyEngineResultsAreClassified(int hr, bool created, bool failed, bool skipped, bool landed) =>
        Assert.Equal((failed, skipped, landed), FileOperationInterop.Classify(hr, created));

    [Fact]
    public void PathsFromOtherSourcesNormalizeToTheShellsForm()
    {
        Assert.Equal(@"C:\Users\x\file.txt", FileOperationInterop.Normalize("C:/Users/x/file.txt"));
        Assert.Equal(@"C:\Users\x\file.txt", FileOperationInterop.Normalize(@"\\?\C:\Users\x\file.txt"));
        Assert.Equal(@"\\nas\share\a", FileOperationInterop.Normalize(@"\\?\UNC\nas\share\a"));
        Assert.Equal(@"C:\a\b", FileOperationInterop.Normalize(@"C:\a\.\c\..\b\"));
        Assert.Equal(@"D:\", FileOperationInterop.Normalize(@"D:\"));
    }

    [Fact]
    public void DriveRootHasNoLandingPath()
    {
        Assert.Null(FileOperations.LandingPath(@"C:\t", @"D:\"));
        Assert.Equal(@"C:\t\Photos", FileOperations.LandingPath(@"C:\t", @"D:\Photos\"));
    }

    [Fact]
    public void MoveCountsOnlySourcesThatExistedAndAreGone()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dockhaven-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var gone = Path.Combine(dir, "gone.txt");
            var stays = Path.Combine(dir, "stays.txt");
            var never = Path.Combine(dir, "never.txt");
            File.WriteAllText(stays, "x");
            var before = new HashSet<string>([gone, stays], StringComparer.OrdinalIgnoreCase);
            Assert.Equal(1, FileOperations.MovedCount([gone, stays, never], before));
            Assert.Equal(0, FileOperations.MovedCount([never], new HashSet<string>()));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("Foo Readme", true)]
    [InlineData("Readme", true)]
    [InlineData("Foo User Guide", true)]
    [InlineData("Documentation Builder", false)]
    [InlineData("Readme Editor", false)]
    [InlineData("XYZ Documentation Viewer", false)]
    [InlineData("Notepad", false)]
    public void OnlyDocumentShortcutsAreDropped(string name, bool dropped) =>
        Assert.Equal(dropped, AppCatalog.IsDocumentName(name));

    [Fact]
    public void NetworkTargetsAreKeptWithoutTouchingTheNetwork()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(AppCatalog.TargetExists(@"\\dockhaven-offline-server-test\tools\app.exe"));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1));
        var local = Path.Combine(Path.GetTempPath(), "dockhaven-missing-" + Guid.NewGuid().ToString("N"), "x.exe");
        Assert.False(AppCatalog.TargetExists(local));
    }

    [Fact]
    public void UsbPollIsNotAggressive() => Assert.True(UsbDeviceWatcher.PollSeconds >= 10);

    [Fact]
    public void PhoneInterfacesAndCardReaderSlotsAreOneDevice()
    {
        var container = Guid.NewGuid();
        var phone = new UsbArrival(UsbKind.Phone, "Phone", @"USB\A\1", container);
        Assert.True(UsbDeviceWatcher.IsSameDevice(phone, new UsbArrival(UsbKind.Audio, "Phone", @"USB\A\2", container)));
        var slot = new UsbArrival(UsbKind.Storage, "Reader", @"USBSTOR\S1", container);
        Assert.True(UsbDeviceWatcher.IsSameDevice(slot, new UsbArrival(UsbKind.Storage, "Reader", @"USBSTOR\S2", container)));
        Assert.False(UsbDeviceWatcher.IsSameDevice(slot, new UsbArrival(UsbKind.Storage, "Other", @"USBSTOR\S3", Guid.NewGuid())));
        Assert.False(UsbDeviceWatcher.IsSameDevice(new UsbArrival(UsbKind.Phone, "P", "a"), new UsbArrival(UsbKind.Audio, "H", "b")));
    }
}
