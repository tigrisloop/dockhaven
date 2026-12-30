using System.IO;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Security;

namespace Dockhaven.Services;

/// <summary>A file the Storage window offers to move to the Recycle Bin, as it was when it was found below <paramref name="Root"/>.</summary>
internal sealed record ScannedFile(string Root, string Path, long Length, DateTime WrittenUtc, long Size);

/// <summary>The largest old files below a folder, and how many there are in all.</summary>
internal sealed record OldFiles(IReadOnlyList<ScannedFile> Largest, long Count, long Size, int NoAccess, long CloudOnly, bool Refused = false);

internal sealed record FolderSize(string Path, long Size);

/// <summary>The largest folders directly in a folder, each with everything below it.</summary>
internal sealed record FolderSizes(IReadOnlyList<FolderSize> Largest, long Total, long Loose, long Files, int NoAccess, long CloudOnly);

/// <summary>Why a ticked file was left where it is.</summary>
internal enum Refusal { Changed, InUse, NoBin }

internal sealed record CleanResult(IReadOnlyList<ScannedFile> Moved, int Changed, int InUse, int NoBin, int NotMoved);

/// <summary>
/// Measures folders and finds old files, and decides which of them may go to the Recycle Bin. It never follows a junction or
/// a symbolic link, never opens a file that is only in the cloud, and writes no file or folder name anywhere.
/// </summary>
internal static class StorageScan
{
    internal const int Keep = 500;

    // Offline, RecallOnOpen and RecallOnDataAccess: reading such a file fetches it from the cloud.
    private const FileAttributes CloudOnlyMask = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    private sealed class Tally
    {
        internal long Files, CloudOnly;
        internal int NoAccess;
    }

    private readonly record struct Found(string Path, bool Folder, FileAttributes Attributes, long Length, DateTime Written, DateTime Created);

    /// <summary>
    /// Path in, sizes out, cancellable: the folders directly in <paramref name="root"/> with everything below them, largest
    /// first. The one place to replace if the walk ever moves to other code.
    /// </summary>
    internal static FolderSizes Folders(string root, CancellationToken cancel, Action<long>? progress = null, int keep = Keep)
    {
        var tally = new Tally();
        var largest = new PriorityQueue<FolderSize, long>();
        long total = 0, loose = 0;
        foreach (var entry in Children(root, tally, cancel))
        {
            if (!entry.Folder)
            {
                loose += OnDisk(entry);
                continue;
            }
            long size = 0;
            Walk(entry.Path, tally, cancel, progress, file => size += OnDisk(file));
            total += size;
            Offer(largest, new FolderSize(entry.Path, size), size, keep);
        }
        return new FolderSizes(Drain(largest), total + loose, loose, tally.Files, tally.NoAccess, tally.CloudOnly);
    }

    /// <summary>Files below <paramref name="root"/> neither written nor created within <paramref name="age"/>; the largest <paramref name="keep"/> are kept.</summary>
    internal static OldFiles Old(string root, TimeSpan age, bool hidden, DateTime nowUtc, CancellationToken cancel, int keep = Keep,
        Action<long>? progress = null)
    {
        if (!SafeCleanRoot(root)) return new OldFiles([], 0, 0, 0, 0, Refused: true);
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var tally = new Tally();
        var largest = new PriorityQueue<ScannedFile, long>();
        long count = 0, total = 0;
        var before = nowUtc - age;
        var skip = FileAttributes.System | (hidden ? 0 : FileAttributes.Hidden);
        Walk(root, tally, cancel, progress, file =>
        {
            if ((file.Attributes & skip) != 0 || file.Written > before || file.Created > before) return;
            if (Path.GetFileName(file.Path.AsSpan()).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return;
            var size = OnDisk(file);
            count++;
            total += size;
            Offer(largest, new ScannedFile(root, file.Path, file.Length, file.Written, size), size, keep);
        }, skip); // a hidden or system folder (.git) is not searched either
        return new OldFiles(Drain(largest), count, total, tally.NoAccess, tally.CloudOnly);
    }

    private static void Offer<T>(PriorityQueue<T, long> queue, T item, long size, int keep)
    {
        if (queue.Count < keep) queue.Enqueue(item, size);
        else queue.EnqueueDequeue(item, size);
    }

    private static List<T> Drain<T>(PriorityQueue<T, long> queue)
    {
        var list = new List<T>(queue.Count);
        while (queue.TryDequeue(out var item, out _)) list.Add(item);
        list.Reverse();
        return list;
    }

    private static void Walk(string top, Tally tally, CancellationToken cancel, Action<long>? progress, Action<Found> file, FileAttributes skipFolders = 0)
    {
        var pending = new Stack<string>();
        pending.Push(top);
        while (pending.TryPop(out var folder))
        {
            foreach (var entry in Children(folder, tally, cancel))
            {
                if (entry.Folder)
                {
                    if ((entry.Attributes & skipFolders) == 0) pending.Push(entry.Path);
                    continue;
                }
                if (tally.Files % 2000 == 0) progress?.Invoke(tally.Files); // seldom: a million files are 500 messages
                file(entry);
            }
        }
    }

    /// <summary>What is directly in a folder, without links and without anything that is only in the cloud.</summary>
    private static IEnumerable<Found> Children(string folder, Tally tally, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        IEnumerator<Found>? entries = null;
        try
        {
            while (true)
            {
                Found entry;
                try
                {
                    entries ??= new FileSystemEnumerable<Found>(folder,
                        (ref FileSystemEntry e) => new Found(e.ToFullPath(), e.IsDirectory, e.Attributes, e.Length, e.LastWriteTimeUtc.UtcDateTime, e.CreationTimeUtc.UtcDateTime),
                        new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }).GetEnumerator();
                    if (!entries.MoveNext()) break;
                    entry = entries.Current;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
                {
                    tally.NoAccess++;
                    break;
                }
                cancel.ThrowIfCancellationRequested();
                // The attributes first: nothing is opened for a file that is only in the cloud.
                if ((entry.Attributes & CloudOnlyMask) != 0) { tally.CloudOnly++; continue; }
                if (IsLink(entry.Path, entry.Attributes)) continue;
                if (!entry.Folder) tally.Files++;
                yield return entry;
            }
        }
        finally { entries?.Dispose(); }
    }

    /// <summary>A junction or symbolic link. Other reparse points (a OneDrive folder whose files are here) are ordinary folders.</summary>
    private static bool IsLink(string path, FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) == 0) return false;
        try { return new FileInfo(path).LinkTarget is not null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { return true; }
    }

    /// <summary>The space a file takes: its length, or less for a compressed or sparse file.</summary>
    private static long OnDisk(Found file)
    {
        if ((file.Attributes & (FileAttributes.Compressed | FileAttributes.SparseFile)) == 0) return file.Length;
        var low = GetCompressedFileSize(file.Path.Length < 260 ? file.Path : @"\\?\" + file.Path, out var high);
        return low == uint.MaxValue && Marshal.GetLastWin32Error() != 0 ? file.Length : (long)high << 32 | low;
    }

    /// <summary>
    /// Whether old files below this folder may be offered for deleting: a local folder that is not a whole drive and does not
    /// hold the profile, its documents or Windows (a redirected Downloads or a wrong TEMP could).
    /// </summary>
    internal static bool SafeCleanRoot(string root)
    {
        if (!ShortcutPolicy.IsLocalFullPath(root)) return false;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (full.Equals(Path.TrimEndingDirectorySeparator(Path.GetPathRoot(full) ?? ""), StringComparison.OrdinalIgnoreCase) || full.EndsWith(':')) return false;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] guarded =
        [
            profile, Path.Combine(profile, "AppData", "Local"), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        ];
        return !guarded.Any(folder => folder.Length > 0 &&
            (folder.Equals(full, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>A folder as it really is: a Downloads folder that is itself a link is scanned and checked where it points.</summary>
    internal static string Resolve(string root)
    {
        try { return Directory.ResolveLinkTarget(root, returnFinalTarget: true)?.FullName ?? root; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { return root; }
    }

    /// <summary>A fixed drive whose Recycle Bin answers. A network or removable drive would delete for good.</summary>
    internal static bool HasRecycleBin(string path)
    {
        if (Path.GetPathRoot(path) is not { Length: 3 } drive || drive[1] != ':') return false;
        try { return new DriveInfo(drive).DriveType == DriveType.Fixed && QueryBin(drive) is not null; }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Asked right before deleting; null when the file may go to the Recycle Bin.</summary>
    internal static Refusal? Check(ScannedFile file, Func<string, bool> hasBin)
    {
        var path = file.Path;
        try
        {
            // Below its folder, and spelled the way Windows reads it ("f." would delete "f").
            if (!SafeCleanRoot(file.Root) || !path.StartsWith(file.Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFullPath(path).Equals(path, StringComparison.OrdinalIgnoreCase)) return Refusal.Changed;
            if (path.Length >= 260 || !hasBin(path)) return Refusal.NoBin; // the shell cannot bin a longer path
            var now = new FileInfo(path);
            if (!now.Exists || (now.Attributes & (CloudOnlyMask | FileAttributes.System)) != 0 || IsLink(path, now.Attributes)) return Refusal.Changed;
            // A folder on the way that was swapped for a link would lead the delete somewhere else.
            for (var folder = now.Directory; folder is not null; folder = folder.Parent)
            {
                if (IsLink(folder.FullName, folder.Attributes)) return Refusal.Changed;
                if (folder.FullName.Equals(file.Root, StringComparison.OrdinalIgnoreCase)) break;
            }
            if (now.Length != file.Length || now.LastWriteTimeUtc != file.WrittenUtc) return Refusal.Changed;
            // Alone on the file: fails while a program has it open or runs it.
            using var alone = new FileStream(path, FileMode.Open, now.IsReadOnly ? FileAccess.Read : FileAccess.ReadWrite, FileShare.None, 1);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { return Refusal.InUse; }
    }

    /// <summary>Checks every file, hands those that pass to <paramref name="recycle"/> and reports which of them are really gone.</summary>
    internal static async Task<CleanResult> Recycle(IReadOnlyList<ScannedFile> files, Func<IReadOnlyList<string>, Task<bool>> recycle, Func<string, bool> hasBin)
    {
        // Asked once per drive: a full bin takes Windows a while to answer.
        var bins = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool Bin(string path)
        {
            var drive = Path.GetPathRoot(path) ?? "";
            return bins.TryGetValue(drive, out var has) ? has : bins[drive] = hasBin(path);
        }
        var checkedFiles = await Task.Run(() => files.Select(f => (File: f, Refusal: Check(f, Bin))).ToList());
        var send = checkedFiles.Where(c => c.Refusal is null).Select(c => c.File).ToList();
        if (send.Count > 0) await recycle(send.Select(f => f.Path).ToList());
        var moved = await Task.Run(() => send.Where(f => !File.Exists(f.Path)).ToList());
        int Refused(Refusal reason) => checkedFiles.Count(c => c.Refusal == reason);
        return new CleanResult(moved, Refused(Refusal.Changed), Refused(Refusal.InUse), Refused(Refusal.NoBin), send.Count - moved.Count);
    }

    // ---- The Recycle Bin ---------------------------------------------------------------------

    /// <summary>Bytes and items in the bin of a drive, or of all drives (null). Null when Windows does not say.</summary>
    internal static (long Bytes, long Items)? QueryBin(string? drive = null)
    {
        var info = new BinInfo { Size = Marshal.SizeOf<BinInfo>() };
        return SHQueryRecycleBin(drive, ref info) == 0 ? (info.Bytes, info.Items) : null;
    }

    /// <summary>Empties the bin of every drive for good. The caller has asked the person first; Windows does not ask again.</summary>
    internal static Task EmptyBin(nint owner)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => { _ = SHEmptyRecycleBin(owner, null, 1 /* SHERB_NOCONFIRMATION */); done.SetResult(); })
        {
            IsBackground = true,
            Name = "Dockhaven empty bin"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return Dockhaven.Files.FileOperations.Tracked(async () => { await done.Task; return true; });
    }

    /// <summary>Runs a scan on a thread of its own with low processor, disk and power priority.</summary>
    internal static Task<T> Low<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            SetThreadPriority(GetCurrentThread(), 0x00010000 /* THREAD_MODE_BACKGROUND_BEGIN */);
            BackgroundPower.EcoThisThread();
            try { done.SetResult(work()); }
            catch (OperationCanceledException) { done.SetCanceled(); }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true, Name = "Dockhaven storage scan" }.Start();
        return done.Task;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BinInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBin(string? root, ref BinInfo info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBin(nint window, string? root, uint flags);
    [DllImport("kernel32.dll", EntryPoint = "GetCompressedFileSizeW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint GetCompressedFileSize(string path, out uint high);
    [DllImport("kernel32.dll")] private static extern bool SetThreadPriority(nint thread, int priority);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
}
