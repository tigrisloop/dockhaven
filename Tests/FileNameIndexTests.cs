using System.Diagnostics;
using System.IO;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>A made-up user folder and data folder, and the own name index over them. No test here reads anything else of this PC.</summary>
internal sealed class NameIndexFixture : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dh-names-");
    private readonly List<FileNameIndex> _made = [];

    internal NameIndexFixture()
    {
        Files = _root.CreateSubdirectory("files").FullName;
        Saved = Path.Combine(_root.CreateSubdirectory("data").FullName, "file-name-index.bin");
    }

    /// <summary>The folder that is indexed.</summary>
    internal string Files { get; }
    /// <summary>The index file.</summary>
    internal string Saved { get; }

    internal string Folder(string name) => Directory.CreateDirectory(Path.Combine(Files, name)).FullName;

    internal string File(string name, DateTime? written = null)
    {
        var path = Path.Combine(Files, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, "");
        System.IO.File.SetLastWriteTimeUtc(path, written ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        return path;
    }

    internal FileNameIndex Index(TimeSpan? firstScan = null, Func<bool>? hold = null, params string[] skip)
    {
        var index = new FileNameIndex(Saved, () => [new(Files, [.. skip.Select(s => Path.Combine(Files, s))])], hold ?? (() => false), firstScan ?? TimeSpan.Zero);
        _made.Add(index);
        return index;
    }

    /// <summary>One a test made itself: stopped with the others.</summary>
    internal FileNameIndex Track(FileNameIndex index)
    {
        _made.Add(index);
        return index;
    }

    /// <summary>Started and through its first scan.</summary>
    internal FileNameIndex Scanned(params string[] excluded)
    {
        var index = Index();
        index.Start(excluded);
        Until(() => index.Read() is { ScannedUtc: not null, Scanning: false });
        return index;
    }

    internal static IReadOnlyList<string> Names(FileNameIndex index, string typed, FileSearchSettings? settings = null) =>
        [.. index.Search(typed, settings ?? new(), CancellationToken.None).Select(p => Path.GetFileName(p))];

    internal static void Until(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "The index did not get there in ten seconds.");
            Thread.Sleep(10);
        }
    }

    public void Dispose()
    {
        foreach (var index in _made)
        {
            var thread = index.Thread;
            index.Stop();
            thread?.Join(5000);
        }
        try { _root.Delete(true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

[Collection(Timed.Name)]
public class FileNameIndexScanTests : IDisposable
{
    private readonly NameIndexFixture _pc = new();
    public void Dispose() => _pc.Dispose();

    [Fact]
    public void FilesAndFoldersAreFoundByAnyPartOfTheirName()
    {
        _pc.File(@"work\Annual Report 2026.txt");
        _pc.Folder("reports");
        _pc.File("notes.txt");
        var index = _pc.Scanned();

        Assert.Equal(["Annual Report 2026.txt", "reports"], NameIndexFixture.Names(index, "port").Order(StringComparer.Ordinal));
        Assert.Equal(["Annual Report 2026.txt"], NameIndexFixture.Names(index, "2026 annual"));     // every word, in any order
        Assert.Empty(NameIndexFixture.Names(index, "n"));                                          // too little to search for
    }

    [Fact]
    public void SkippedHiddenPackageAndExcludedFoldersAreNotRead()
    {
        _pc.File(@"AppData\qzx-appdata.txt");
        _pc.File(@"node_modules\qzx-package.txt");
        _pc.File(@".git\qzx-git.txt");
        _pc.File(@"private\qzx-private.txt");
        var hidden = _pc.File("qzx-hidden.txt");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        _pc.File("qzx-kept.txt");
        var index = _pc.Index(skip: ["AppData"]);
        index.Start([Path.Combine(_pc.Files, "private")]);
        NameIndexFixture.Until(() => index.Read() is { ScannedUtc: not null, Scanning: false });

        Assert.Equal(["qzx-kept.txt"], NameIndexFixture.Names(index, "qzx"));
        Assert.DoesNotContain("qzx-private", File.ReadAllText(_pc.Saved));                         // not written down either
    }

    [Fact]
    public void AFolderExcludedAfterTheScanIsLeftOutOfTheAnswer()
    {
        _pc.File(@"private\qzx-private.txt");
        _pc.File("qzx-kept.txt");
        var index = _pc.Scanned();

        Assert.Equal(["qzx-kept.txt"], NameIndexFixture.Names(index, "qzx", new() { ExcludedFolders = [Path.Combine(_pc.Files, "private")] }));
    }

    [Fact]
    public void NamesThatStartWithTheTextComeFirstThenTheNewest()
    {
        _pc.File("my qzx old.txt", new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        _pc.File("my qzx new.txt", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        _pc.File("qzx first.txt", new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var index = _pc.Scanned();

        Assert.Equal(["qzx first.txt", "my qzx new.txt", "my qzx old.txt"], NameIndexFixture.Names(index, "qzx"));
    }

    [Fact]
    public void OnlyTheBestAreGivenBack()
    {
        for (var i = 0; i < 70; i++) _pc.File($"a qzx {i:00}.txt", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i));
        var index = _pc.Scanned();

        var names = NameIndexFixture.Names(index, "qzx");
        Assert.Equal(50, names.Count);
        Assert.Equal("a qzx 69.txt", names[0]);
        Assert.Equal("a qzx 20.txt", names[^1]);
    }

    [Fact]
    public void ThisPcsRootsLeaveOutAppDataSystemFoldersAndOtherPeoplesFolders()
    {
        var roots = FileNameIndex.PcRoots(@"C:\Users\qzx", [@"C:\", @"D:\"]);

        Assert.Equal([@"C:\Users\qzx", @"C:\", @"D:\"], roots.Select(r => r.Folder));
        Assert.Equal([@"C:\Users\qzx\AppData"], roots[0].Skip);
        foreach (var drive in roots.Skip(1))
        {
            foreach (var name in new[] { "Windows", "Program Files", "Program Files (x86)", "ProgramData", "$Recycle.Bin", "System Volume Information" })
                Assert.Contains(drive.Folder + name, drive.Skip);
            Assert.Contains(@"C:\Users", drive.Skip);   // other people's folders: the own one is a root of its own
        }
        // A user folder straight on a drive must not take the drive with it.
        Assert.Contains(@"D:\qzx", FileNameIndex.PcRoots(@"D:\qzx", [@"D:\"])[1].Skip);
        Assert.DoesNotContain(@"D:\", FileNameIndex.PcRoots(@"D:\qzx", [@"D:\"])[1].Skip);
    }
}

[Collection(Timed.Name)]
public class FileNameIndexFileTests : IDisposable
{
    private readonly NameIndexFixture _pc = new();
    public void Dispose() => _pc.Dispose();

    /// <summary>Off at first: nothing runs, nothing is read, nothing is written.</summary>
    [Fact]
    public void OffThereIsNoThreadAndNoFile()
    {
        _pc.File("qzx.txt");
        var index = _pc.Index();

        Assert.Null(index.Thread);
        Assert.Equal(default, index.Read());
        Assert.Empty(NameIndexFixture.Names(index, "qzx"));
        index.Stop();
        Assert.False(File.Exists(_pc.Saved));
    }

    /// <summary>The wait before reading is for the dock's start; a person who just turned the switch on must not wait for it.</summary>
    [Fact]
    public void WithNoListYetItReadsAtOnce()
    {
        _pc.File("qzx.txt");
        var index = _pc.Index(firstScan: TimeSpan.FromHours(1));
        index.Start([]);

        NameIndexFixture.Until(() => index.Read() is { ScannedUtc: not null, Scanning: false, Names: 1 });
    }

    [Fact]
    public void TheSavedNamesAnswerAtStartBeforeAnythingIsReadAgain()
    {
        _pc.File(@"work\qzx saved.txt");
        _pc.Scanned().Stop();
        File.Delete(Path.Combine(_pc.Files, @"work\qzx saved.txt"));

        var index = _pc.Index(firstScan: TimeSpan.FromHours(1));
        index.Start([]);
        NameIndexFixture.Until(() => index.Read().Names > 0);

        Assert.Equal(["qzx saved.txt"], NameIndexFixture.Names(index, "qzx"));
        Assert.Equal(2, index.Read().Names);   // the file and its folder
        Assert.NotNull(index.Read().ScannedUtc);
        Assert.True(index.Read().Bytes > 0);
    }

    [Fact]
    public void WhileOffTheFileStillSaysHowMuchIsInItAndWhen()
    {
        _pc.File("qzx.txt");
        var on = _pc.Scanned();
        var told = on.Read();
        on.Stop();

        var off = _pc.Index().Read();

        Assert.Equal((told.Names, told.Bytes, told.ScannedUtc, false), (off.Names, off.Bytes, off.ScannedUtc, off.Scanning));
    }

    public static TheoryData<string> Damage => new() { "empty", "text", "cut", "huge count", "bad length", "more after the end" };

    [Theory]
    [MemberData(nameof(Damage))]
    public void ADamagedFileIsThrownAwayAndReadAgain(string damage)
    {
        _pc.File("qzx.txt");
        _pc.Scanned().Stop();
        var bytes = File.ReadAllBytes(_pc.Saved);
        File.WriteAllBytes(_pc.Saved, damage switch
        {
            "empty" => [],
            "text" => "not an index at all"u8.ToArray(),
            "cut" => bytes[..^5],
            "huge count" => [.. bytes[..20], 0xFF, 0xFF, 0xFF, 0x7F, .. bytes[24..]],
            "bad length" => [.. bytes[..24], 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF],
            _ => [.. bytes, 1, 2, 3]
        });
        _pc.Index().Read();   // Settings shows the file while the index is off: that must not throw either

        var index = _pc.Index(firstScan: TimeSpan.FromMilliseconds(300));
        index.Start([]);
        NameIndexFixture.Until(() => index.Read() is { ScannedUtc: not null, Scanning: false, Names: 1 });

        Assert.Equal(["qzx.txt"], NameIndexFixture.Names(index, "qzx"));
    }

    /// <summary>Stands for a full disk: writing fails. The old file stays and the search goes on from memory.</summary>
    [Fact]
    public void WhenTheFileCannotBeWrittenTheSearchStillAnswers()
    {
        _pc.File("qzx.txt");
        Directory.CreateDirectory(_pc.Saved + ".tmp");   // the place the new file is written to is taken

        var index = _pc.Scanned();

        Assert.Equal(["qzx.txt"], NameIndexFixture.Names(index, "qzx"));
        Assert.False(File.Exists(_pc.Saved));
    }

    [Fact]
    public void AFolderThatIsGoneAtTheNextReadingDropsOut()
    {
        _pc.File("qzx.txt");
        _pc.Scanned().Stop();
        Directory.Delete(_pc.Files, true);   // as a drive that went away

        var index = _pc.Index();
        index.Start([]);
        NameIndexFixture.Until(() => index.Read() is { Names: 0, ScannedUtc: not null, Scanning: false } && NameIndexFixture.Names(index, "qzx").Count == 0);
    }

    [Fact]
    public void DeleteRemovesTheFileAndEndsTheThread()
    {
        _pc.File("qzx.txt");
        var index = _pc.Scanned();
        var thread = index.Thread!;
        File.WriteAllText(_pc.Saved + ".tmp", "left from a sudden end");

        Assert.True(index.Delete());

        Assert.True(thread.Join(5000));
        Assert.Null(index.Thread);
        Assert.False(File.Exists(_pc.Saved));
        Assert.False(File.Exists(_pc.Saved + ".tmp"));
        Assert.Equal(default, index.Read());
        Assert.Empty(NameIndexFixture.Names(index, "qzx"));
    }

    [Fact]
    public void NothingIsReadWhileTheSessionIsBusyAndStopEndsTheWait()
    {
        _pc.File("qzx.txt");
        var asked = 0;
        var index = _pc.Index(hold: () => { Interlocked.Increment(ref asked); return true; });
        index.Start([]);
        NameIndexFixture.Until(() => Volatile.Read(ref asked) > 0);
        Thread.Sleep(100);
        Assert.Null(index.Read().ScannedUtc);
        var thread = index.Thread!;

        index.Stop();

        Assert.True(thread.Join(2000));
        Assert.False(File.Exists(_pc.Saved));
    }

    [Fact]
    public void AnotherListOfExcludedFoldersReadsEverythingAgain()
    {
        _pc.File(@"private\qzx-private.txt");
        _pc.File("qzx-kept.txt");
        var index = _pc.Scanned();
        var thread = index.Thread;

        var before = index.Read().ScannedUtc;
        index.Start([Path.Combine(_pc.Files, "private")]);
        // Not by reading the file while it is waited for: an open file cannot be moved over, and the save would fail.
        NameIndexFixture.Until(() => index.Read() is { Scanning: false } now && now.ScannedUtc != before);

        Assert.DoesNotContain("qzx-private", File.ReadAllText(_pc.Saved), StringComparison.Ordinal);
        Assert.Same(thread, index.Thread);
    }
}

/// <summary>The folder watchers keep the list true between two readings (the next one is a day away here).</summary>
[Collection(Timed.Name)]
public class FileNameIndexWatchTests : IDisposable
{
    private readonly NameIndexFixture _pc = new();
    public void Dispose() => _pc.Dispose();

    private bool Finds(FileNameIndex index, params string[] names) => NameIndexFixture.Names(index, "qzx").Order(StringComparer.Ordinal).SequenceEqual(names);

    [Fact]
    public void ANewARenamedAndADeletedFileShowAtOnce()
    {
        _pc.Folder("work");
        var index = _pc.Scanned();

        var path = _pc.File(@"work\qzx one.txt");
        NameIndexFixture.Until(() => Finds(index, "qzx one.txt"));
        File.Move(path, Path.Combine(_pc.Files, @"work\qzx two.txt"));
        NameIndexFixture.Until(() => Finds(index, "qzx two.txt"));
        File.Delete(Path.Combine(_pc.Files, @"work\qzx two.txt"));
        NameIndexFixture.Until(() => Finds(index));
        Assert.Equal(1, index.Read().Names);
    }

    [Fact]
    public void AFolderThatIsMovedInRenamedOrDeletedTakesItsContentsAlong()
    {
        var index = _pc.Scanned();
        var outside = Directory.CreateTempSubdirectory("dh-names-out-");
        try
        {
            File.WriteAllText(Path.Combine(outside.CreateSubdirectory("sub").FullName, "qzx deep.txt"), "");
            var inside = Path.Combine(_pc.Files, "moved");
            Directory.Move(outside.FullName, inside);                       // one event for the whole tree
            NameIndexFixture.Until(() => Finds(index, "qzx deep.txt"));

            Directory.Move(inside, Path.Combine(_pc.Files, "renamed"));
            NameIndexFixture.Until(() => index.Search("qzx", new(), default).SequenceEqual([Path.Combine(_pc.Files, @"renamed\sub\qzx deep.txt")]));

            Directory.Delete(Path.Combine(_pc.Files, "renamed"), true);
            NameIndexFixture.Until(() => Finds(index) && index.Read().Names == 0);
        }
        finally { if (Directory.Exists(outside.FullName)) outside.Delete(true); }
    }

    [Fact]
    public void WhatIsNotReadIsNotAddedEither()
    {
        _pc.Folder("AppData");
        _pc.Folder("private");
        var index = _pc.Index(skip: ["AppData"]);
        index.Start([Path.Combine(_pc.Files, "private")]);
        NameIndexFixture.Until(() => index.Read() is { ScannedUtc: not null, Scanning: false });

        _pc.File(@"AppData\qzx-appdata.txt");
        _pc.File(@"private\qzx-private.txt");
        _pc.File(@"node_modules\qzx-package.txt");
        File.SetAttributes(_pc.File("qzx-hidden.tmp"), FileAttributes.Hidden);
        File.Move(Path.Combine(_pc.Files, "qzx-hidden.tmp"), Path.Combine(_pc.Files, "qzx-hidden.txt"));
        _pc.File("qzx-last.txt");
        NameIndexFixture.Until(() => NameIndexFixture.Names(index, "qzx").Contains("qzx-last.txt"));   // the events before it are in

        Assert.True(Finds(index, "qzx-last.txt"), string.Join(", ", NameIndexFixture.Names(index, "qzx")));
    }

    [Fact]
    public void WhenTheWatchedFolderGoesAwayTheIndexGoesOn()
    {
        _pc.File("qzx.txt");
        var index = _pc.Scanned();
        var thread = index.Thread!;

        Directory.Delete(_pc.Files, true);   // as a drive that is pulled out
        Thread.Sleep(300);

        Assert.True(thread.IsAlive);
        _ = NameIndexFixture.Names(index, "qzx");
        index.Stop();
        Assert.True(thread.Join(5000));
    }
}

/// <summary>Which drives are read, what is left on disk, and what is held in memory.</summary>
[Collection(Timed.Name)]
public class FileNameIndexCareTests : IDisposable
{
    private readonly NameIndexFixture _pc = new();
    public void Dispose() => _pc.Dispose();

    private FileNameIndex Index(Func<bool>? hold = null, long? free = null) =>
        _pc.Track(new FileNameIndex(_pc.Saved, () => [new(_pc.Files, [])], hold ?? (() => false), TimeSpan.Zero, _ => free));

    private static void Read(FileNameIndex index) => NameIndexFixture.Until(() => index.Read() is { ScannedUtc: not null, Scanning: false });

    /// <summary>The bus types of Windows (STORAGE_BUS_TYPE): an external disk, a card and a network disk are not of this PC.</summary>
    [Theory]
    [InlineData(1, true)]   // SCSI
    [InlineData(3, true)]   // ATA
    [InlineData(8, true)]   // RAID
    [InlineData(10, true)]  // SAS
    [InlineData(11, true)]  // SATA
    [InlineData(14, true)]  // virtual
    [InlineData(15, true)]  // virtual, in a file
    [InlineData(16, true)]  // Storage Spaces
    [InlineData(17, true)]  // NVMe
    [InlineData(18, true)]  // storage class memory
    [InlineData(19, true)]  // UFS, in thin laptops
    [InlineData(0, false)]  // unknown
    [InlineData(4, false)]  // 1394
    [InlineData(7, false)]  // USB
    [InlineData(9, false)]  // iSCSI
    [InlineData(12, false)] // SD
    [InlineData(13, false)] // MMC
    [InlineData(null, false)]   // no answer: a cloud or network mount
    public void OnlyADiskInsideThePcIsRead(int? bus, bool read) => Assert.Equal(read, FileNameIndex.InsideThePc(bus));

    [Fact]
    public void TheDrivesAreAskedOneByOne() => Assert.Equal([@"C:\", @"F:\"],
        FileNameIndex.InsideDrives([@"C:\", @"E:\", @"F:\", @"G:\"], drive => drive[0] switch { 'C' => 17, 'E' => 7, 'F' => 11, _ => null }));

    /// <summary>Read only: the volume is opened with no access right and asked what it is.</summary>
    [Fact]
    public void TheSystemDriveSaysItsBus()
    {
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!;
        Assert.NotNull(FileNameIndex.BusType(drive));
        Assert.NotNull(FileNameIndex.Unpluggable(drive));
    }

    /// <summary>A Thunderbolt disk says NVMe and an eSATA disk SATA. A watcher would keep them from being safely removed.</summary>
    [Fact]
    public void ADriveThatCanBeUnpluggedIsReadButNotWatched()
    {
        var roots = FileNameIndex.PcRoots(@"C:\Users\qzx", [@"C:\", @"E:\"], drive => drive[0] == 'E');

        Assert.Equal([true, true, false], roots.Select(root => root.Watched));
    }

    [Fact]
    public void AFolderThatIsNotWatchedIsHeldOpenByNothing()
    {
        _pc.File("qzx.txt");
        var index = _pc.Track(new FileNameIndex(_pc.Saved, () => [new(_pc.Files, [], Watched: false)], () => false, TimeSpan.Zero));
        index.Start([]);
        Read(index);
        Assert.Equal(["qzx.txt"], NameIndexFixture.Names(index, "qzx"));

        _pc.File("qzx-later.txt");
        Thread.Sleep(300);
        Assert.Equal(["qzx.txt"], NameIndexFixture.Names(index, "qzx"));   // no watcher told of it
        Directory.Move(_pc.Files, _pc.Files + "-moved");                   // refused while a handle on it is open
        Directory.Move(_pc.Files + "-moved", _pc.Files);
    }

    /// <summary>On a drive that does not exist: the file is not looked for.</summary>
    [Theory]
    [InlineData(@"Q:\qzx\a.txt")]
    [InlineData(@"Q:\qzx\folder")]
    public void AResultOnAnotherDiskHasAnIconWithoutTouchingIt(string path)
    {
        Assert.False(FileSource.OnSystemDrive(path));
        Assert.NotNull(ApplicationIconProvider.GetForKind(path));
    }

    [Theory]
    [InlineData(1L << 30, 0, true)]
    [InlineData((1L << 30) - 1, 0, false)]
    [InlineData(1L << 30, 400L << 20, false)]           // three times a large old file is more than 1 GB
    [InlineData(1200L << 20, 400L << 20, true)]
    public void AListIsSavedOnlyWithRoomToSpare(long free, long old, bool room) => Assert.Equal(room, FileNameIndex.RoomFor(free, old));

    [Fact]
    public void OnAFullDriveNothingIsWrittenAndTheSearchGoesOn()
    {
        _pc.File("qzx.txt");
        var index = Index(free: 40L << 20);
        index.Start([]);
        Read(index);

        Assert.False(File.Exists(_pc.Saved));
        Assert.False(File.Exists(_pc.Saved + ".tmp"));
        Assert.Equal(["qzx.txt"], NameIndexFixture.Names(index, "qzx"));
    }

    /// <summary>A program that ended while it saved leaves its copy behind: every name is in it.</summary>
    [Fact]
    public void AHalfWrittenCopyIsRemovedAtStart()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_pc.Saved)!);
        File.WriteAllText(_pc.Saved + ".tmp", "qzx-private");
        var index = Index(hold: () => true);           // nothing is read, so nothing is saved over it
        index.Start([]);

        NameIndexFixture.Until(() => !File.Exists(_pc.Saved + ".tmp"));
    }

    /// <summary>A folder excluded while a reading runs: what that reading already listed of it never reaches the disk.</summary>
    [Fact]
    public void AReadingMadeWithAnOlderListIsNotSaved()
    {
        _pc.File(@"qzx-secret\a.txt");
        for (var i = 0; i < 70; i++) _pc.Folder("plain" + i);    // the reading looks up again after 64 folders
        using var half = new ManualResetEventSlim();
        using var next = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        using var end = new ManualResetEventSlim();
        var looks = 0;
        var index = Index(hold: () =>
        {
            switch (++looks)
            {
                case 2: half.Set(); go.Wait(5000); break;      // in the middle of the first reading
                case 3: next.Set(); end.Wait(5000); break;     // at the start of the one after it
            }
            return false;
        });
        index.Start([]);
        Assert.True(half.Wait(5000));

        index.Start([Path.Combine(_pc.Files, "qzx-secret")]);
        go.Set();
        Assert.True(next.Wait(5000));

        Assert.False(File.Exists(_pc.Saved));
        end.Set();
        NameIndexFixture.Until(() => File.Exists(_pc.Saved) && !File.Exists(_pc.Saved + ".tmp"));
        var thread = index.Thread!;
        index.Stop();
        Assert.True(thread.Join(5000));   // it may still hold the file
        Assert.DoesNotContain("qzx-secret", File.ReadAllText(_pc.Saved), StringComparison.Ordinal);
    }

    [Fact]
    public void UninstallingTakesTheListAndNothingElse()
    {
        var folder = Path.GetDirectoryName(_pc.Saved)!;
        foreach (var name in new[] { "file-name-index.bin", "file-name-index.bin.tmp", "settings.json" }) File.WriteAllText(Path.Combine(folder, name), "x");

        FileNameIndex.RemoveList(folder);

        Assert.Equal(["settings.json"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    /// <summary>A second reading takes over the names it already holds, and no list keeps room it does not use.</summary>
    [Fact]
    public void ASecondReadingHoldsNoSecondCopyOfTheNames()
    {
        for (var i = 0; i < 5; i++) _pc.File($@"work\qzx {i}.txt");
        var index = _pc.Scanned();
        System.Collections.IList List() => (System.Collections.IList)((System.Collections.IDictionary)
            QuickSearchHarness.Field<object>(index, "_folders"))[Path.Combine(_pc.Files, "work")]!;
        string Name() => List().Cast<object>().Select(item => (string)item.GetType().GetProperty("Name")!.GetValue(item)!).First(n => n == "qzx 0.txt");
        var first = Name();
        var held = List();

        index.Start([Path.Combine(_pc.Files, "other")]);       // reads everything again
        NameIndexFixture.Until(() => !ReferenceEquals(held, List()));

        Assert.Same(first, Name());
        Assert.Equal(5, List().GetType().GetProperty("Capacity")!.GetValue(List()));
    }
}

[Collection(Timed.Name)]
public class FileNameIndexSourceTests : IDisposable
{
    private readonly NameIndexFixture _pc = new();
    public void Dispose() => _pc.Dispose();

    [Fact]
    public void TheSwitchStartsAndStopsIt()
    {
        var index = _pc.Index(firstScan: TimeSpan.FromHours(1));

        index.Follow(null);                                   // no settings yet: off
        index.Follow(new());
        Assert.Null(index.Thread);
        index.Follow(new() { OwnIndex = true });
        var thread = index.Thread!;
        index.Follow(new() { OwnIndex = true });
        Assert.Same(thread, index.Thread);
        index.Follow(new() { OwnIndex = false });

        Assert.Null(index.Thread);
        Assert.True(thread.Join(5000));
    }

    [Fact]
    public void TheSourceGivesFileRowsWithoutTheExcludedOnes()
    {
        _pc.File("old qzx.txt");
        _pc.File("qzx note.txt");
        _pc.File(@"private\qzx secret.txt");
        var index = _pc.Scanned();
        var settings = new FileSearchSettings { OwnIndex = true, ExcludedFolders = [Path.Combine(_pc.Files, "private")] };

        var rows = new FileNameSource(() => index, settings).Find("qzx", CancellationToken.None);

        Assert.Equal(["qzx note.txt", "old qzx.txt"], rows.Cast<FileResult>().Select(row => row.File.Name));
        Assert.Empty(new FileNameSource(() => null, settings).Find("qzx", CancellationToken.None));
    }

    [Fact]
    public void TheWindowShowsItsNamesAsFiles()
    {
        _pc.File("qzx-own.txt");
        var index = _pc.Scanned();

        QuickSearchHarness.Run(window =>
        {
            QuickSearchHarness.Set(window, "_ownIndex", index);
            QuickSearchHarness.Box(window).Text = "qzx";
            var list = QuickSearchHarness.Field<ItemsControl>(window, "_list");
            QuickSearchHarness.Pump(() => list.Items.Cast<object>().Any(row => (string)row.GetType().GetProperty("Title")!.GetValue(row)! == "qzx-own.txt"));
        });
    }

    /// <summary>The names are private: the file is in no backup, and a backup from elsewhere cannot switch the index on.</summary>
    [Fact]
    public void ABackupCarriesNoNamesAndDoesNotSwitchTheIndex()
    {
        var root = Directory.CreateTempSubdirectory("dh-names-");
        try
        {
            string Pc(string name, bool on)
            {
                var folder = root.CreateSubdirectory(name).FullName;
                Assert.Null(new DockSettingsStore(Path.Combine(folder, "feature-settings.json")).Save(new DockSettings { FileSearch = new() { OwnIndex = on, EverythingOff = on } }));
                File.WriteAllText(Path.Combine(folder, "file-name-index.bin"), "qzx-private-name");
                return folder;
            }
            FileSearchSettings Restored(string folder, string zip)
            {
                SettingsBackup.Import(folder, zip);
                return new DockSettingsStore(Path.Combine(folder, "feature-settings.json")).Load().Settings.FileSearch!;
            }
            var on = Path.Combine(root.FullName, "on.zip");
            var off = Path.Combine(root.FullName, "off.zip");
            SettingsBackup.Export(Pc("on", true), on);
            SettingsBackup.Export(Pc("off", false), off);
            using (var archive = System.IO.Compression.ZipFile.OpenRead(on))
                Assert.Equal(["feature-settings.json"], archive.Entries.Select(e => e.FullName));

            var stillOff = Restored(Pc("other-off", false), on);
            Assert.False(stillOff.OwnIndex);
            Assert.True(stillOff.EverythingOff);                       // the rest of the backup is taken
            Assert.True(Restored(Pc("other-on", true), off).OwnIndex);
            Assert.False(Restored(root.CreateSubdirectory("new").FullName, on).OwnIndex);
        }
        finally { root.Delete(true); }
    }
}

[Collection("UiText")]
public class FileNameIndexPanelTests
{
    [Fact]
    public void TheSwitchTheStateAndDeleteIndexAreInSettings() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        using var pc = new NameIndexFixture();
        pc.File("qzx.txt");
        var index = pc.Index();
        var saved = new FileSearchSettings();
        var panel = new StackPanel();
        var refresh = SettingsWindow.FileSearchControls(panel, () => saved, change => saved = change(saved), () => null, () => { }, index);
        var all = Descendants(panel).ToList();
        var box = all.OfType<CheckBox>().Single(b => Equals(b.Content, UiText.Get("FileSearchOwnSwitch")));
        var delete = all.OfType<Button>().Single(b => Equals(b.Content, UiText.Get("FileSearchOwnDelete")));
        var state = all.OfType<TextBlock>().Single(t => t.Text == UiText.Get("FileSearchOwnNone"));
        Assert.False(box.IsChecked);                              // off at first
        Assert.False(delete.IsEnabled);
        Assert.NotEqual("", System.Windows.Automation.AutomationProperties.GetName(box));
        Assert.NotEqual("", System.Windows.Automation.AutomationProperties.GetName(delete));

        box.IsChecked = true;
        Assert.True(saved.OwnIndex);
        index.Follow(saved);
        NameIndexFixture.Until(() => index.Read() is { ScannedUtc: not null, Scanning: false });
        refresh();
        Assert.True(delete.IsEnabled);
        Assert.NotEqual(UiText.Get("FileSearchOwnNone"), state.Text);

        delete.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

        Assert.False(saved.OwnIndex);                             // or it would be made again at once
        Assert.False(box.IsChecked);
        Assert.False(File.Exists(pc.Saved));
        Assert.Null(index.Thread);
        Assert.False(delete.IsEnabled);
        Assert.Equal(UiText.Get("FileSearchOwnNone"), state.Text);
    });

    /// <summary>The saved list holds the names of the folder that is excluded now, and a later save can fail: it goes at once.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExcludingAFolderRemovesTheSavedList(bool on) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        using var pc = new NameIndexFixture();
        pc.File(@"private\qzx-private.txt");
        var index = pc.Scanned();
        if (!on) index.Stop();
        Assert.True(File.Exists(pc.Saved));
        var saved = new FileSearchSettings { OwnIndex = on };
        var panel = new StackPanel();
        SettingsWindow.FileSearchControls(panel, () => saved, change => saved = change(saved),
            () => Path.Combine(pc.Files, "private"), () => { }, index);
        var add = Descendants(panel).OfType<Button>().Single(b => Equals(b.Content, UiText.Get("FileSearchAddFolder")));

        add.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

        Assert.Single(saved.ExcludedFolders);
        Assert.False(File.Exists(pc.Saved));
        Assert.Equal(on, index.Thread is not null);             // the switch stays
    });

    private static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root) =>
        System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>().SelectMany(child => Descendants(child).Prepend(child));
}
