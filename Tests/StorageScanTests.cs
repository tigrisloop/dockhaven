using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using Dockhaven.Files;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>Everything here works in a made-up folder under %TEMP% of its own. Nothing calls the real Recycle Bin.</summary>
public sealed class StorageScanTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dh-storage-").FullName;
    private readonly List<string> _junctions = [];
    private static readonly DateTime Now = DateTime.UtcNow;

    public void Dispose()
    {
        foreach (var junction in _junctions) if (Directory.Exists(junction)) Directory.Delete(junction); // the link only
        foreach (var file in Directory.EnumerateFiles(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, true);
    }

    private string Make(string name, int length, int ageDays = 0)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[length]);
        File.SetCreationTimeUtc(path, Now.AddDays(-ageDays));
        File.SetLastWriteTimeUtc(path, Now.AddDays(-ageDays));
        return path;
    }

    private void Junction(string link, string target)
    {
        using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        mklink.WaitForExit();
        Assert.Equal(0, mklink.ExitCode);
        _junctions.Add(link);
    }

    private OldFiles Old(int days = 90, bool hidden = false, int keep = 500, string? root = null) =>
        StorageScan.Old(root ?? _root, TimeSpan.FromDays(days), hidden, Now, CancellationToken.None, keep);

    private static string[] Names(OldFiles found) => found.Largest.Select(f => Path.GetFileName(f.Path)).ToArray();

    [Fact]
    public void FoldersAreSizedWithEverythingBelowThemLargestFirst()
    {
        Make(@"small\a", 10);
        Make(@"big\a", 100);
        Make(@"big\deep\er\b", 200);
        Make("loose", 7);
        var found = StorageScan.Folders(_root, CancellationToken.None);
        Assert.Equal(["big", "small"], found.Largest.Select(f => Path.GetFileName(f.Path)));
        Assert.Equal([300L, 10L], found.Largest.Select(f => f.Size));
        Assert.Equal(7, found.Loose);
        Assert.Equal(317, found.Total);
        Assert.Equal(4, found.Files);
    }

    [Fact]
    public void OnlyTheLargestAreKeptButEverythingIsCounted()
    {
        for (var i = 1; i <= 5; i++)
        {
            Make($@"d{i}\f", i);
            Make($"old{i}", i * 10, 100);
        }
        var folders = StorageScan.Folders(_root, CancellationToken.None, keep: 2);
        Assert.Equal([5L, 4L], folders.Largest.Select(f => f.Size));
        Assert.Equal(165, folders.Total);
        var old = Old(keep: 2);
        Assert.Equal(["old5", "old4"], Names(old));
        Assert.Equal(5, old.Count);
        Assert.Equal(150, old.Size);
    }

    [Fact]
    public void ACancelledScanStops()
    {
        Make(@"a\b", 1);
        var cancel = new CancellationToken(true);
        Assert.ThrowsAny<OperationCanceledException>(() => StorageScan.Folders(_root, cancel));
        Assert.ThrowsAny<OperationCanceledException>(() => StorageScan.Old(_root, TimeSpan.Zero, true, Now, cancel));
    }

    [Fact]
    public void AJunctionIsNotFollowed()
    {
        var outside = Directory.CreateTempSubdirectory("dh-outside-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(outside, "far"), new byte[50]);
            File.SetLastWriteTimeUtc(Path.Combine(outside, "far"), Now.AddDays(-200));
            File.SetCreationTimeUtc(Path.Combine(outside, "far"), Now.AddDays(-200));
            Junction(Path.Combine(_root, "link"), outside);
            Junction(Path.Combine(_root, "real-inner-link"), outside);
            Assert.Equal(0, StorageScan.Folders(_root, CancellationToken.None).Total);
            Assert.Empty(Old().Largest);
        }
        finally
        {
            foreach (var junction in _junctions) Directory.Delete(junction);
            _junctions.Clear();
            Directory.Delete(outside, true);
        }
    }

    [Fact]
    public void ACloudOnlyFileIsNeitherListedNorCounted()
    {
        File.SetAttributes(Make("cloud", 100, 100), FileAttributes.Offline);
        Make("here", 5, 100);
        var old = Old();
        Assert.Equal(["here"], Names(old));
        Assert.Equal(1, old.CloudOnly);
        var folders = StorageScan.Folders(_root, CancellationToken.None);
        Assert.Equal(5, folders.Total);
        Assert.Equal(1, folders.CloudOnly);
    }

    [Fact]
    public void AFolderWithoutAccessIsCountedAndTheScanGoesOn()
    {
        Make(@"closed\secret", 100);
        Make(@"open\a", 3);
        var closed = new DirectoryInfo(Path.Combine(_root, "closed"));
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var security = closed.GetAccessControl();
        security.AddAccessRule(deny);
        closed.SetAccessControl(security);
        try
        {
            var found = StorageScan.Folders(_root, CancellationToken.None);
            Assert.Equal(3, found.Total);
            Assert.Equal(1, found.NoAccess);
        }
        finally
        {
            security.RemoveAccessRule(deny);
            closed.SetAccessControl(security);
        }
    }

    [Fact]
    public void OldMeansNeitherWrittenNorCreatedSince()
    {
        Make("old", 1, 91);
        Make("recent", 1, 89);
        var copied = Make("copied-lately", 1, 200); // a copy keeps the old write time and gets a new creation time
        File.SetCreationTimeUtc(copied, Now);
        Assert.Equal(["old"], Names(Old()));
    }

    [Fact]
    public void HiddenFilesAreTakenOnlyWhenAskedAndSystemFilesNever()
    {
        File.SetAttributes(Make("hidden", 3, 100), FileAttributes.Hidden);
        File.SetAttributes(Make("system", 2, 100), FileAttributes.System);
        Make("desktop.ini", 4, 100);
        Make("plain", 1, 100);
        Assert.Equal(["plain"], Names(Old()));
        Assert.Equal(["hidden", "plain"], Names(Old(hidden: true)));
    }

    [Fact]
    public void HiddenAndSystemFoldersAreNotSearchedForDownloads()
    {
        File.SetAttributes(Path.GetDirectoryName(Make(@".git\object", 1, 100))!, FileAttributes.Directory | FileAttributes.Hidden);
        File.SetAttributes(Path.GetDirectoryName(Make(@"sys\inside", 2, 100))!, FileAttributes.Directory | FileAttributes.System);
        Make(@"plain\file", 3, 100);
        Assert.Equal(["file"], Names(Old()));
        Assert.Equal(["file", "object"], Names(Old(hidden: true)));
        Assert.Equal(6, StorageScan.Folders(_root, CancellationToken.None).Total); // sizes still count everything
    }

    [Fact]
    public void ALongSearchForOldFilesSaysHowFarItIs()
    {
        for (var i = 0; i < 2000; i++) File.WriteAllBytes(Path.Combine(_root, "f" + i), []);
        var said = new List<long>();
        StorageScan.Old(_root, TimeSpan.FromDays(1), false, Now, CancellationToken.None, progress: said.Add);
        Assert.Equal([2000L], said);
    }

    [Fact]
    public void OnlyTheStorageDeleteLeavesConnectedFoldersWhereTheyAre()
    {
        // A real delete would use the Recycle Bin of this PC, so the flags handed to Windows are checked instead.
        const int allowUndo = 0x40, noConnectedElements = 0x2000, wantNukeWarning = 0x4000;
        Assert.Equal(allowUndo | wantNukeWarning | noConnectedElements, FileOperations.DeleteFlags(permanently: false, alone: true));
        Assert.Equal(allowUndo | wantNukeWarning, FileOperations.DeleteFlags(permanently: false, alone: false));
        Assert.Equal(0, FileOperations.DeleteFlags(permanently: true, alone: false));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"D:\")]
    [InlineData(@"\\server\share\folder")]
    [InlineData("relative")]
    public void ADriveRootOrNetworkFolderIsNeverCleaned(string root) => Assert.False(StorageScan.SafeCleanRoot(root));

    [Fact]
    public void TheProfileAndWindowsFoldersAreNeverCleaned()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var root in new[] { profile, Path.GetDirectoryName(profile)!, Path.Combine(profile, "AppData"), Path.Combine(profile, "AppData", "Local"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.Windows) })
            Assert.False(StorageScan.SafeCleanRoot(root), "a protected folder was accepted");
        Assert.True(StorageScan.SafeCleanRoot(Path.Combine(profile, "Downloads")));
        Assert.True(StorageScan.SafeCleanRoot(Path.GetTempPath()));
        Assert.Empty(StorageScan.Old(profile, TimeSpan.Zero, true, Now, new CancellationToken(true)).Largest); // refused before a single file is looked at
    }

    private ScannedFile Scanned(string name = "f", int length = 4)
    {
        Make(name, length, 100);
        return Old().Largest.Single(f => f.Path == Path.Combine(_root, name));
    }

    private static Refusal? Check(ScannedFile file) => StorageScan.Check(file, _ => true);

    [Fact]
    public void AnUnchangedFileMayGo()
    {
        Assert.Null(Check(Scanned()));
        Assert.Null(Check(Scanned("~DF12.tmp")));
        // The folder's name spelled in other capitals (TEMP from the environment) is still the same folder.
        var file = Scanned("~other.tmp");
        Assert.Null(Check(file with { Root = file.Root.ToUpperInvariant(), Path = file.Path.ToUpperInvariant() }));
    }

    [Fact]
    public void AGoneOrChangedFileStays()
    {
        var gone = Scanned("gone");
        File.Delete(gone.Path);
        Assert.Equal(Refusal.Changed, Check(gone));
        var longer = Scanned("longer");
        File.AppendAllText(longer.Path, "x");
        File.SetLastWriteTimeUtc(longer.Path, longer.WrittenUtc);
        Assert.Equal(Refusal.Changed, Check(longer));
        var touched = Scanned("touched");
        File.SetLastWriteTimeUtc(touched.Path, Now);
        Assert.Equal(Refusal.Changed, Check(touched));
        var folder = Scanned("folder");
        File.Delete(folder.Path);
        Directory.CreateDirectory(folder.Path);
        Assert.Equal(Refusal.Changed, Check(folder));
    }

    [Fact]
    public void AFileThatBecameCloudOnlyOrSystemStays()
    {
        var file = Scanned();
        File.SetAttributes(file.Path, FileAttributes.Offline);
        Assert.Equal(Refusal.Changed, Check(file));
        File.SetAttributes(file.Path, FileAttributes.System);
        Assert.Equal(Refusal.Changed, Check(file));
    }

    [Fact]
    public void AFileInUseStaysAndAReadOnlyOneDoesNot()
    {
        var file = Scanned();
        using (new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(Refusal.InUse, Check(file));
        File.SetAttributes(file.Path, FileAttributes.ReadOnly);
        Assert.Null(Check(file));
    }

    [Fact]
    public void AFolderReplacedByAJunctionKeepsItsFile()
    {
        var file = Scanned(@"sub\f");
        var moved = Path.Combine(_root, "moved");
        Directory.Move(Path.Combine(_root, "sub"), moved);
        Junction(Path.Combine(_root, "sub"), moved);
        Assert.Equal(Refusal.Changed, Check(file));
    }

    [Fact]
    public void APathThatIsNotBelowItsFolderOrNotAsWindowsWouldReadItStays()
    {
        var file = Scanned();
        Assert.Equal(Refusal.Changed, Check(file with { Root = Path.Combine(_root, "other") }));
        Assert.Equal(Refusal.Changed, Check(file with { Path = _root + @"\x\..\f" }));
        Assert.Equal(Refusal.Changed, Check(file with { Path = file.Path + "." })); // Windows would take "f." for "f"
        Assert.Equal(Refusal.Changed, Check(file with { Root = Path.GetPathRoot(_root)! }));
    }

    [Fact]
    public void WithoutARecycleBinOrWithALongNameNothingIsDeleted()
    {
        var file = Scanned();
        Assert.Equal(Refusal.NoBin, StorageScan.Check(file, _ => false));
        var deep = Scanned(Path.Combine(new string('a', 120), new string('b', 120), new string('c', 40)));
        Assert.Equal(Refusal.NoBin, Check(deep));
    }

    [Fact]
    public void OnlyARealLocalDriveHasARecycleBin()
    {
        Assert.False(StorageScan.HasRecycleBin(@"\\server\share\f"));
        Assert.False(StorageScan.HasRecycleBin(@"relative\f"));
    }

    [Fact]
    public async Task OnlyFilesThatPassTheCheckReachTheBinAndOnlyThoseThatLeftAreReported()
    {
        var fine = Scanned("fine", 10);
        var stubborn = Scanned("stubborn", 20);
        var changed = Scanned("changed", 30);
        File.SetLastWriteTimeUtc(changed.Path, Now);
        var sent = new List<string>();
        var result = await StorageScan.Recycle([fine, stubborn, changed], paths =>
        {
            sent.AddRange(paths);
            File.Delete(fine.Path); // the bin took one and left one
            return Task.FromResult(false);
        }, _ => true);
        Assert.Equal([fine.Path, stubborn.Path], sent);
        Assert.Equal([fine], result.Moved);
        Assert.Equal(1, result.NotMoved);
        Assert.Equal(1, result.Changed);
        Assert.True(File.Exists(changed.Path));
    }

    [Fact]
    public async Task ADriveIsAskedForItsBinOnceNotOncePerFile()
    {
        var asked = 0;
        await StorageScan.Recycle([Scanned("a"), Scanned("b")], _ => Task.FromResult(true), _ => { asked++; return true; });
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task WithNothingLeftToSendTheBinIsNotCalled()
    {
        var file = Scanned();
        var result = await StorageScan.Recycle([file], _ => throw new InvalidOperationException("called"), _ => false);
        Assert.Empty(result.Moved);
        Assert.Equal(1, result.NoBin);
    }
}
