using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32.SafeHandles;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// Dockhaven's own list of file and folder names with their dates, never contents: for what Windows has not indexed. Off until
/// the person turns it on. While on, one low-priority thread reads it from its file (so search works at start), reads the user
/// folder and the disks inside the PC again in the background and keeps the file. While off there is no thread and nothing in memory.
/// The names are private: the file stays in the data folder, out of every backup, and nothing of it goes into a log.
/// </summary>
internal sealed class FileNameIndex(string file, Func<IReadOnlyList<FileNameIndex.Root>>? roots = null, Func<bool>? hold = null, TimeSpan? firstScan = null,
    Func<string, long?>? freeBytes = null)
{
    private const string FileName = "file-name-index.bin";
    private const long Spare = 1L << 30;   // left free on the drive
    private const int MaxNames = 2_000_000;
    private const uint Magic = 0x494E4844;   // "DHNI"
    private const int Version = 1;
    private static readonly TimeSpan Again = TimeSpan.FromHours(24), AfterMissed = TimeSpan.FromMinutes(10);
    private static readonly string[] SkippedNames = ["node_modules", ".git"];
    private static readonly string[] SystemFolders =
        ["Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData", "PerfLogs", "Recovery", "$Recycle.Bin", "System Volume Information"];
    private static readonly EnumerationOptions Listing = new() { IgnoreInaccessible = true };   // hidden and system entries are left out

    /// <summary>A folder to read, and the folders under it that are not read. Not watched: only the readings see what changed.</summary>
    internal sealed record Root(string Folder, IReadOnlyList<string> Skip, bool Watched = true);
    internal readonly record struct Status(int Names, long Bytes, DateTime? ScannedUtc, bool Scanning);

    /// <summary>The one of the dock. Making it reads nothing and starts nothing.</summary>
    internal static FileNameIndex Shared { get; } = new(Path.Combine(DataFolder.Root, FileName));

    /// <summary>One time the index is on: its thread and what that thread alone uses.</summary>
    private sealed class Run
    {
        internal readonly CancellationTokenSource Cancel = new();
        internal readonly BlockingCollection<Action> Jobs = new(20_000);
        internal required Thread Thread;
        internal FileSearchSettings Excluded = new();
        internal IReadOnlyList<Root> Roots = [];
        internal DateTime Next, Read;
        internal volatile bool Missed;   // more changes than could be queued
        internal readonly Dictionary<string, FileSystemWatcher> Watchers = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly Func<IReadOnlyList<Root>> _roots = roots ?? (() => PcRoots(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), FixedDrives(), MayGo));
    private readonly Func<bool> _hold = hold ?? (() => SessionPause.Paused || FullScreen.AppInFront());
    private readonly TimeSpan _firstScan = firstScan ?? TimeSpan.FromSeconds(60);
    private readonly Func<string, long?> _free = freeBytes ?? FreeBytes;
    private readonly object _gate = new(), _file = new();
    private Run? _run;
    // Guarded by _gate.
    private FileNameStore? _list;   // null while there is none: nothing is held
    private DateTime? _scanned;
    private bool _scanning;

    /// <summary>A reading started or ended, or the index was turned off. Raised on any thread.</summary>
    internal event Action? Changed;

    /// <summary>The thread while the index is on.</summary>
    internal Thread? Thread { get { lock (_gate) return _run?.Thread; } }

    /// <summary>On or off as the settings say.</summary>
    internal void Follow(FileSearchSettings? settings)
    {
        if (settings?.OwnIndex == true) Start(settings.ExcludedFolders);
        else Stop();
    }

    /// <summary>Turns the index on. Called again with another list of excluded folders, it reads everything again.</summary>
    internal void Start(IReadOnlyList<string> excluded)
    {
        var settings = new FileSearchSettings { ExcludedFolders = [.. excluded] };
        lock (_gate)
        {
            if (_run is { } running)
            {
                if (running.Excluded.ExcludedFolders.SequenceEqual(excluded, StringComparer.OrdinalIgnoreCase)) return;
                running.Excluded = settings;
                running.Jobs.TryAdd(() => running.Next = DateTime.UtcNow);
                return;
            }
            Run run = null!;
            run = new Run { Excluded = settings, Thread = new Thread(() => Work(run)) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "File names" } };
            _run = run;
            run.Thread.Start();
        }
    }

    /// <summary>Turns the index off: the thread ends and the names leave memory. The file stays for the next time.</summary>
    internal void Stop()
    {
        lock (_gate)
        {
            if (_run is not { } run) return;
            _run = null;
            run.Cancel.Cancel();
            _list?.Dispose();
            (_list, _scanned, _scanning) = (null, null, false);
        }
        Changed?.Invoke();
    }

    /// <summary>Turns the index off and removes its file. False when the file could not be removed.</summary>
    internal bool Delete()
    {
        Stop();
        return DeleteFile();
    }

    /// <summary>
    /// Removes the saved list and leaves the index as it is: the next reading writes it anew. False when it could not be removed.
    /// </summary>
    internal bool DeleteFile()
    {
        lock (_file) return Remove(file) & Remove(file + ".tmp");
    }

    /// <summary>The saved list in a data folder, for the uninstaller: it is made again at any time.</summary>
    internal static void RemoveList(string folder)
    {
        var list = Path.Combine(folder, FileName);
        Remove(list);
        Remove(list + ".tmp");
    }

    /// <summary>What Settings shows. While off, the head of the file says how many names it holds and when they were read.</summary>
    internal Status Read()
    {
        lock (_gate)
        {
            var saved = new FileInfo(file);
            var bytes = saved.Exists ? saved.Length : 0;
            if (_run is not null || bytes == 0) return new(_list?.Count.Names ?? 0, bytes, _scanned, _scanning);
        }
        lock (_file)
        {
            try
            {
                using var reader = Open();
                var (scanned, names, _) = Head(reader);
                return new(names, reader.BaseStream.Length, scanned, false);
            }
            catch (Exception ex) when (Unreadable(ex)) { return default; }
        }
    }

    /// <summary>
    /// The paths whose name has every word of the typed text, anywhere in it: a name that starts with the first word before the
    /// others, then the newest, at most 50. Excluded folders are left out.
    /// </summary>
    internal IReadOnlyList<string> Search(string typed, FileSearchSettings settings, CancellationToken cancel)
    {
        if (WindowsSearchIndex.Words(typed) is not { } words) return [];
        lock (_gate) return _list?.Search(words, settings.ExcludedFolders, cancel) ?? [];
    }

    /// <summary>
    /// The bus types of a disk inside the PC (STORAGE_BUS_TYPE): SCSI, ATA, RAID, SAS, SATA, virtual disks, Storage Spaces, NVMe,
    /// storage class memory, UFS.
    /// USB, 1394, SD and MMC disks are plugged in; iSCSI is a network; no answer is a cloud or network mount.
    /// </summary>
    internal static bool InsideThePc(int? bus) => bus is 1 or 3 or 8 or 10 or 11 or 14 or 15 or 16 or 17 or 18 or 19;

    /// <summary>A watcher on a plugged-in disk would keep it from being safely removed, and reading a mount costs network traffic.</summary>
    internal static IEnumerable<string> InsideDrives(IEnumerable<string> drives, Func<string, int?> busType) =>
        drives.Where(drive => InsideThePc(busType(drive)));

    /// <summary>What Windows says the disk behind a drive ("C:\\") is connected by; null when it does not say.</summary>
    internal static int? BusType(string drive)
    {
        using var volume = Volume(drive);
        if (volume.IsInvalid) return null;
        var question = new int[3];          // StorageDeviceProperty, PropertyStandardQuery
        var reply = new byte[1024];         // STORAGE_DEVICE_DESCRIPTOR: BusType is at 28
        return DeviceIoControl(volume, 0x002D1400 /* IOCTL_STORAGE_QUERY_PROPERTY */, question, 12, reply, reply.Length, out var given, 0)
            && given >= 32 ? BitConverter.ToInt32(reply, 28) : null;
    }

    /// <summary>Whether Windows offers to remove the disk behind a drive safely: Thunderbolt and eSATA disks say NVMe and SATA too.</summary>
    internal static bool? Unpluggable(string drive)
    {
        using var volume = Volume(drive);
        if (volume.IsInvalid) return null;
        var reply = new byte[8];            // STORAGE_HOTPLUG_INFO: DeviceHotplug is at 6
        return DeviceIoControl(volume, 0x002D0C14 /* IOCTL_STORAGE_GET_HOTPLUG_INFO */, [], 0, reply, reply.Length, out var given, 0)
            && given >= 8 ? reply[6] != 0 : null;
    }

    /// <summary>Without any access right: enough to ask a volume what it is, and needs no administrator.</summary>
    private static SafeFileHandle Volume(string drive) =>
        CreateFile(@"\\.\" + drive.TrimEnd('\\'), 0, 3 /* share read, write */, 0, 3 /* OPEN_EXISTING */, 0, 0);

    /// <summary>
    /// The user folder without AppData, and every fixed drive without the system folders and without the folder that holds
    /// everybody's user folders (the own one is a root of its own). A drive that can be unplugged is read but not watched.
    /// </summary>
    internal static IReadOnlyList<Root> PcRoots(string profile, IEnumerable<string> drives, Func<string, bool>? unpluggable = null)
    {
        var parent = Path.GetDirectoryName(profile);
        var people = parent is null || Path.GetPathRoot(parent) == parent ? profile : parent;
        return [new(profile, [Path.Join(profile, "AppData")]),
            .. drives.Select(drive => new Root(drive, [.. SystemFolders.Select(name => Path.Join(drive, name)), people], unpluggable?.Invoke(drive) != true))];
    }

    private static IEnumerable<string> FixedDrives() => InsideDrives(SaidToBeFixed(), BusType);

    /// <summary>The drive Windows runs from is never unplugged, whatever its port says.</summary>
    internal static bool MayGo(string drive) =>
        !drive.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase) && Unpluggable(drive) != false;

    /// <summary>Also most USB disks and some cloud mounts say so.</summary>
    private static IEnumerable<string> SaidToBeFixed()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            bool usable;
            try { usable = drive.DriveType == DriveType.Fixed && drive.IsReady; }
            catch (IOException) { continue; }
            if (usable) yield return drive.RootDirectory.FullName;
        }
    }

    private void Work(Run run)
    {
        try
        {
            BackgroundPower.EcoThisThread();
            Load(run);
            run.Roots = _roots();
            Watch(run);
            run.Next = DateTime.UtcNow + (Read().ScannedUtc is null ? TimeSpan.Zero : _firstScan);   // no list yet: read at once
            while (true)
            {
                var wait = run.Next - DateTime.UtcNow;
                if (wait <= TimeSpan.Zero) { Scan(run); run.Next = (run.Read = DateTime.UtcNow) + Again; }
                else if (run.Jobs.TryTake(out var job, (int)Math.Min(wait.TotalMilliseconds + 1, int.MaxValue), run.Cancel.Token)) job();
                if (!run.Missed) continue;
                run.Missed = false;
                ReadAgainSoon(run);
            }
        }
        catch (OperationCanceledException) { }
        // On this thread an exception would end the dock. Its message may hold a file name.
        catch (Exception ex) { AppLog.Write($"The file name index stopped: {ex.GetType().Name} 0x{ex.HResult:X8}"); }
        finally { foreach (var watcher in run.Watchers.Values) watcher.Dispose(); }
    }

    /// <summary>After changes that were not seen: everything is read again, but not in a row.</summary>
    private static void ReadAgainSoon(Run run)
    {
        if (run.Read == default) return;   // the first reading is still to come
        var soon = run.Read + AfterMissed;
        if (soon < run.Next) run.Next = soon;
    }

    /// <summary>One watcher for each root that no other root holds. Names only: what is written into a file changes nothing here.</summary>
    private void Watch(Run run)
    {
        var folders = run.Roots.Where(root => root.Watched).Select(root => root.Folder).ToList();
        foreach (var folder in folders)
        {
            if (run.Watchers.ContainsKey(folder) || folders.Any(other => other != folder && Under(folder, other))) continue;
            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = true, InternalBufferSize = 64 * 1024, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                };
                watcher.Created += (_, e) => Changes(run, null, e.FullPath);
                watcher.Deleted += (_, e) => Changes(run, e.FullPath, null);
                watcher.Renamed += (_, e) => Changes(run, e.OldFullPath, e.FullPath);
                // More changes than Windows could hold, or the drive is gone. The next reading makes the watcher anew.
                watcher.Error += (sender, _) => run.Jobs.TryAdd(() =>
                {
                    run.Watchers.Remove(folder);
                    ((FileSystemWatcher)sender).Dispose();
                    ReadAgainSoon(run);
                });
                watcher.EnableRaisingEvents = true;
                run.Watchers[folder] = watcher;
            }
            // Not there, or it may not be watched: the readings still find what is in it.
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { watcher?.Dispose(); }
        }
    }

    /// <summary>A watcher told of a change. What is under a skipped folder is dropped here, so busy system folders cost next to nothing.</summary>
    private void Changes(Run run, string? gone, string? come)
    {
        if (gone is not null && !Wanted(run, gone)) gone = null;
        if (come is not null && !Wanted(run, come)) come = null;
        if (gone is null && come is null) return;
        if (!run.Jobs.TryAdd(() =>
        {
            if (gone is not null) Drop(run, gone);
            if (come is not null) Add(run, come);
        })) run.Missed = true;
    }

    private static bool Under(string path, string folder) => new FileSearchSettings { ExcludedFolders = [folder] }.Excludes(path);

    /// <summary>Whether the innermost root that holds the path reads it.</summary>
    private static bool Wanted(Run run, string path)
    {
        var root = run.Roots.Where(root => Under(path, root.Folder)).MaxBy(root => root.Folder.Length);
        return root is not null && !root.Skip.Any(skip => Under(path, skip));
    }

    private void Add(Run run, string path)
    {
        // Only into a folder that is listed: everything above it has passed the rules then.
        if (Path.GetDirectoryName(path) is not { } parent) return;
        lock (_gate) if (_list is null || !_list.Has(parent) || _list.Count.Names >= MaxNames) return;
        FileSystemInfo entry = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        var under = new Dictionary<string, List<FileNameStore.Item>>(StringComparer.OrdinalIgnoreCase);
        FileNameStore.Item item;
        try
        {
            if (!entry.Exists || (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return;
            if (entry is DirectoryInfo ? Skipped(run, entry) : run.Excluded.Excludes(path)) return;
            item = new(entry.Name, entry.LastWriteTimeUtc.Ticks);
            // A folder that was moved here raises one event for all that is in it.
            var names = 0;
            if (entry is DirectoryInfo && !IsLink(entry)) Walk(run, [path], under.ContainsKey, under.Add, ref names);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException) { return; }
        lock (_gate)
        {
            if (run.Cancel.IsCancellationRequested || _list is null || !_list.Has(parent)) return;
            _list.Add(parent, item);
            foreach (var (folder, items) in under) _list.Put(folder, items);
        }
    }

    private void Drop(Run run, string path)
    {
        if (Path.GetDirectoryName(path) is not { } parent) return;
        var name = Path.GetFileName(path);
        lock (_gate)
        {
            if (run.Cancel.IsCancellationRequested || _list is null) return;
            _list.Remove(parent, name);
            _list.Forget(path);
        }
    }

    private BinaryReader Open() => new(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete));

    private static (DateTime Scanned, int Names, int Folders) Head(BinaryReader reader)
    {
        if (reader.ReadUInt32() != Magic || reader.ReadInt32() != Version) throw new InvalidDataException();
        var scanned = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
        var (names, folders) = (reader.ReadInt32(), reader.ReadInt32());
        return names < 0 || folders < 0 ? throw new InvalidDataException() : (scanned, names, folders);
    }

    /// <summary>What a damaged, locked or missing file can throw while it is read.</summary>
    private static bool Unreadable(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or ArgumentException;

    /// <summary>The names of the last reading, so the search works before the next one. A damaged file is removed: it is read again.</summary>
    private void Load(Run run)
    {
        lock (_file)
        {
            Remove(file + ".tmp");   // left by a program that ended while it saved: it holds every name
            BinaryReader reader;
            try { reader = Open(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }   // none yet, or in use
            try
            {
                using (reader)
                {
                    var (scanned, names, count) = Head(reader);
                    using var list = new FileNameStore();
                    var read = 0;
                    // No count of the file sizes a list: a damaged one would ask for all the memory. Reading ends with the file.
                    for (var f = 0; f < count; f++)
                    {
                        run.Cancel.Token.ThrowIfCancellationRequested();
                        var folder = reader.ReadString();
                        var entries = reader.ReadInt32();
                        if (entries < 0) throw new InvalidDataException();
                        read += entries;
                        var items = new List<FileNameStore.Item>();
                        for (var i = 0; i < entries; i++) items.Add(new(reader.ReadString(), reader.ReadInt64()));
                        list.Put(folder, items);
                    }
                    if (read != names || reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException();
                    lock (_gate)
                    {
                        run.Cancel.Token.ThrowIfCancellationRequested();
                        Keep(list);
                        _scanned = scanned;
                    }
                    Changed?.Invoke();
                }
            }
            catch (Exception ex) when (Unreadable(ex))
            {
                AppLog.Write($"The file name index could not be read and is made again: {ex.GetType().Name}");
                Remove(file);
            }
        }
    }

    private void Scan(Run run)
    {
        lock (_gate)
        {
            if (run.Cancel.IsCancellationRequested) return;
            _scanning = true;
        }
        Changed?.Invoke();
        using var found = new FileNameStore();
        var names = 0;
        run.Roots = _roots();
        Watch(run);
        var excluded = run.Excluded;
        SetThreadPriority(GetCurrentThread(), 0x00010000 /* THREAD_MODE_BACKGROUND_BEGIN */);
        try
        {
            Walk(run, run.Roots.Select(root => root.Folder), found.Has, found.Put, ref names);
            var when = DateTime.UtcNow;
            Save(run, excluded, found, when);
            lock (_gate)
            {
                run.Cancel.Token.ThrowIfCancellationRequested();
                Keep(found);
                (_scanned, _scanning) = (when, false);
            }
            Changed?.Invoke();
        }
        finally { SetThreadPriority(GetCurrentThread(), 0x00020000 /* THREAD_MODE_BACKGROUND_END */); }
    }

    /// <summary>
    /// Takes a list that was made as the one that is searched, and lets the old one go. Under the gate. The handle that is left
    /// behind is empty, so the caller's <c>using</c> frees nothing.
    /// </summary>
    private void Keep(FileNameStore list)
    {
        _list?.Dispose();
        _list = list.Move();
    }

    /// <summary>Reads the folders and everything under them that is not skipped, and hands over each listing.</summary>
    private void Walk(Run run, IEnumerable<string> from, Func<string, bool> has, Action<string, List<FileNameStore.Item>> keep, ref int names)
    {
        var waiting = new Stack<string>(from.Where(folder => !run.Excluded.Excludes(folder)));
        for (var read = 0; waiting.TryPop(out var folder) && names < MaxNames; read++)
        {
            run.Cancel.Token.ThrowIfCancellationRequested();
            // Nothing is read while the session is locked, the display is off or a full-screen app runs.
            if (read % 64 == 0)
                while (_hold()) { run.Cancel.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)); run.Cancel.Token.ThrowIfCancellationRequested(); }
            if (has(folder)) continue;
            var items = new List<FileNameStore.Item>();
            try
            {
                foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", Listing))
                {
                    if (entry is DirectoryInfo)
                    {
                        if (Skipped(run, entry)) continue;
                        if (!IsLink(entry)) waiting.Push(entry.FullName);
                    }
                    else if (run.Excluded.Excludes(entry.FullName)) continue;
                    if (names + items.Count >= MaxNames) break;
                    items.Add(new(entry.Name, entry.LastWriteTimeUtc.Ticks));
                }
            }
            // A folder or a whole drive that went away, or one that may not be read: what was listed stays.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException) { }
            keep(folder, items);
            names += items.Count;
        }
    }

    private static bool Skipped(Run run, FileSystemInfo folder) =>
        SkippedNames.Contains(folder.Name, StringComparer.OrdinalIgnoreCase)
        || run.Roots.Any(root => root.Skip.Contains(folder.FullName, StringComparer.OrdinalIgnoreCase))
        || run.Excluded.Excludes(folder.FullName);

    /// <summary>A junction or a symbolic link is listed but not followed: it can lead in a circle or to a server. A cloud folder is no link.</summary>
    internal static bool IsLink(FileSystemInfo folder)
    {
        try { return (folder.Attributes & FileAttributes.ReparsePoint) != 0 && folder.LinkTarget is not null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>A list is written only when the drive keeps 1 GB free, or three times the old list when that is more.</summary>
    internal static bool RoomFor(long free, long oldBytes) => free >= Math.Max(Spare, 3 * oldBytes);

    private static long? FreeBytes(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace; }
        // A share has no drive to ask: the save then finds out itself.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>
    /// Writes beside the file and moves over it, so a full disk or a sudden end leaves the old one whole. A list read while
    /// other folders were excluded than now is not written: a reading follows.
    /// </summary>
    private void Save(Run run, FileSearchSettings excluded, FileNameStore list, DateTime scanned)
    {
        lock (_file)
        {
            var temporary = file + ".tmp";
            try
            {
                var old = new FileInfo(file);
                if (_free(file) is { } free && !RoomFor(free, old.Exists ? old.Length : 0))
                {
                    AppLog.Write("The file name index was not saved: too little free space.");
                    return;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using (var writer = new BinaryWriter(new FileStream(temporary, FileMode.Create, FileAccess.Write)))
                {
                    writer.Write(Magic);
                    writer.Write(Version);
                    writer.Write(scanned.Ticks);
                    var (names, folders) = list.Count;
                    writer.Write(names);
                    writer.Write(folders);
                    foreach (var (folder, items) in list.Folders())
                    {
                        run.Cancel.Token.ThrowIfCancellationRequested();
                        if (excluded != run.Excluded) break;    // not kept: Settings waits for the file, so stop here
                        writer.Write(folder);
                        writer.Write(items.Count);
                        foreach (var item in items)
                        {
                            writer.Write(item.Name);
                            writer.Write(item.Written);
                        }
                    }
                }
                run.Cancel.Token.ThrowIfCancellationRequested();
                if (excluded != run.Excluded) Remove(temporary);
                else File.Move(temporary, file, true);
            }
            catch (OperationCanceledException) { Remove(temporary); throw; }
            // The search goes on from memory. The message would hold the path.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write($"The file name index was not saved: {ex.GetType().Name} 0x{ex.HResult:X8}");
                Remove(temporary);
            }
        }
    }

    private static bool Remove(string path)
    {
        try { File.Delete(path); return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [DllImport("kernel32.dll")]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, int[] input, int inputBytes, byte[] output, int outputBytes,
        out int given, nint overlapped);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern bool SetThreadPriority(nint thread, int priority);
}

/// <summary>Names from Dockhaven's own list: of what Windows has not indexed.</summary>
internal sealed class FileNameSource(Func<FileNameIndex?> index, FileSearchSettings settings,
    Func<IReadOnlyDictionary<string, double>>? scores = null) : IQuickSource
{
    public bool Files => true;

    public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel) =>
        index() is { } names ? WindowsSearchSource.Rows(names.Search(query, settings, cancel), query, settings, scores) : [];
}
