using System.Collections.Specialized;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows;
using Dockhaven.Services;

namespace Dockhaven.Files;

/// <summary>The Windows engine behind copy and move: Auto = IFileOperation (COM, richer progress), Classic = the older SHFileOperation.</summary>
internal enum TransferEngine { Auto, Classic }

/// <summary>
/// Copy, move, delete and rename through Windows' own file engine: its progress window, its "replace or skip"
/// questions, the Recycle Bin and undo all work as in Explorer. Each runs on its own thread so a long copy never
/// freezes the dock (which shares Dockhaven's window thread).
/// </summary>
internal static class FileOperations
{
    private const uint Move = 1, Copy = 2, Delete = 3;
    private const ushort AllowUndo = 0x40, RenameOnCollision = 0x8, NoConfirmMakeFolder = 0x200, WantNukeWarning = 0x4000;

    public static Task<bool> CopyAsync(IReadOnlyList<string> paths, string target, nint owner, TransferProgress? job = null)
    {
        // Copying into the folder the items are already in makes "name - Kopya" instead of asking to replace.
        var sameFolder = paths.All(p => string.Equals(Path.GetDirectoryName(p), Path.TrimEndingDirectorySeparator(target), StringComparison.OrdinalIgnoreCase));
        return RunAsync(Copy, paths, target, owner, (ushort)(AllowUndo | NoConfirmMakeFolder | (sameFolder ? RenameOnCollision : 0)), job);
    }

    public static Task<bool> MoveAsync(IReadOnlyList<string> paths, string target, nint owner, TransferProgress? job = null) =>
        RunAsync(Move, paths, target, owner, AllowUndo | NoConfirmMakeFolder, job);

    /// <summary>To the Recycle Bin, or gone for good when <paramref name="permanently"/> (Windows asks first).</summary>
    public static Task<bool> DeleteAsync(IReadOnlyList<string> paths, bool permanently, nint owner) =>
        Tracked(() => RunAsync(Delete, paths, null, owner, permanently ? (ushort)0 : (ushort)(AllowUndo | WantNukeWarning)));

    private static int _background;

    /// <summary>True while a delete, zip, unzip or image conversion runs without a transfer job; an automatic update waits for it.</summary>
    internal static bool HasBackgroundWork => Volatile.Read(ref _background) > 0;

    internal static async Task<T> Tracked<T>(Func<Task<T>> work)
    {
        Interlocked.Increment(ref _background);
        try { return await work(); }
        finally { Interlocked.Decrement(ref _background); }
    }

    internal static Task Tracked(Func<Task> work) => Tracked(async () => { await work(); return true; });

    /// <summary>Which Windows file engine copy and move use.</summary>
    internal static TransferEngine Engine => EngineOverride ?? (Application.Current as App)?.Prefs?.TransferEngine ?? Preferences.DefaultTransferEngine;

    /// <summary>Test hook: forces an engine regardless of the saved setting.</summary>
    internal static TransferEngine? EngineOverride { get; set; }

    private static Task<bool> RunAsync(uint function, IReadOnlyList<string> paths, string? target, nint owner, ushort flags, TransferProgress? job = null)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (paths.Count == 0)
        {
            Publish(job, j => { j.State = TransferState.Failed; });
            done.TrySetResult(false);
            return done.Task;
        }
        var engine = Engine;
        try
        {
            var thread = new Thread(() =>
            {
                // A queued operation is never retried through the other engine after an error.
                try { done.TrySetResult(Work(function, paths, target, owner, flags, job, engine)); }
                catch (Exception ex)
                {
                    AppLog.Write("File operation worker failed: " + ex);
                    Publish(job, j => { j.Error = ex.Message; j.State = TransferState.Failed; });
                    done.TrySetResult(false);
                }
            }) { IsBackground = true, Name = "Dockhaven file operation" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        catch (Exception ex)
        {
            // The worker never started (out of threads or memory): do not leave the job "preparing".
            AppLog.Write("File operation worker did not start: " + ex.Message);
            Publish(job, j => { j.Error = ex.Message; j.State = TransferState.Failed; });
            done.TrySetResult(false);
        }
        return done.Task;
    }

    private static void Publish(TransferProgress? job, Action<TransferProgress> change)
    {
        if (job is null) return;
        try { TransferList.Update(job, change); }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException) { /* the app is shutting down */ }
    }

    private static bool Work(uint function, IReadOnlyList<string> paths, string? target, nint owner, ushort flags, TransferProgress? job, TransferEngine engine)
    {
        if (function != Delete && target is not null && engine == TransferEngine.Auto)
        {
            var lastPercent = -1;
            var com = FileOperationInterop.Run(function == Move, paths, target, owner, flags, () => Publish(job, j => j.UsedEngine = TransferEngine.Auto), (total, work) =>
            {
                if (job is null || total == 0) return;
                var percent = (int)((long)work * 100 / total);
                if (percent == lastPercent) return;
                lastPercent = percent;
                Publish(job, j =>
                {
                    j.State = TransferState.Working;
                    j.WorkTotal = total;
                    j.WorkDone = work;
                });
            });
            // A null result means COM could not even be activated, so nothing was queued and the classic engine may take over.
            if (com is { } finished)
            {
                var terminal = TransferProgress.ResolveFinalState(finished.Code, finished.Aborted, finished.ItemsDone, paths.Count, comPath: true);
                Publish(job, j =>
                {
                    j.ItemsDone = finished.ItemsDone;
                    j.State = terminal;
                    if (finished.Code != 0) j.Error = $"0x{finished.Code:X8}";
                });
                return terminal == TransferState.Done;
            }
            AppLog.Write($"IFileOperation activation failed for {(function == Move ? "move" : "copy")}; falling back to SHFileOperation.");
        }
        var existing = target is null ? [] : paths
            .Select(path => LandingPath(target, path)).OfType<string>()
            .Where(landed => File.Exists(landed) || Directory.Exists(landed)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A move only counts for sources that were there to begin with.
        var sourcesBefore = function == Move ? paths.Where(path => File.Exists(path) || Directory.Exists(path)).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
        var operation = new FileOperation
        {
            Window = owner,
            Function = function,
            From = string.Join('\0', paths) + "\0\0",
            To = target is null ? null : target + "\0\0",
            Flags = flags
        };
        Publish(job, j => { j.UsedEngine = TransferEngine.Classic; j.State = TransferState.Working; });
        int result;
        try { result = SHFileOperation(ref operation); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException or InvalidOperationException)
        {
            // Setup failed: report it instead of leaving the transfer "working" forever.
            Publish(job, j => { j.Error = ex.Message; j.State = TransferState.Failed; });
            return false;
        }
        var aborted = operation.AnyOperationsAborted;
        var existedBefore = existing;
        // Skipping a conflict still returns success, so count the sources that really arrived (a move empties the source;
        // a copy shows up in the target, or under a new name when the collision flag is set).
        // Counted even after a cancel or an error: files that already moved or copied stay where they are.
        var arrived = function switch
        {
            Move => MovedCount(paths, sourcesBefore),
            Copy when target is not null && (flags & RenameOnCollision) == 0 => paths.Count(path =>
            {
                // A drive root has no name to look for in the target, so trust the shell's own answer.
                if (LandingPath(target, path) is not { } landed) return result == 0 && !aborted;
                return CopyLanded(path, landed, existedBefore.Contains(landed));
            }),
            _ => paths.Count
        };
        // Windows reported no error but nothing arrived: the user skipped every conflict, which is a choice, not a failure.
        var skippedAll = result == 0 && !aborted && arrived == 0;
        var state = skippedAll ? TransferState.Canceled :
            arrived > 0 && arrived < paths.Count ? TransferState.Partial :
            TransferProgress.ResolveFinalState(result, aborted, arrived, paths.Count, comPath: false);
        // Publish the final state before the caller's task completes.
        Publish(job, j => { j.ItemsDone = arrived; j.State = state; });
        return state == TransferState.Done;
    }

    /// <summary>Where a copied or moved source ends up inside the target, or null for a drive root (it has no file name).</summary>
    internal static string? LandingPath(string target, string source)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
        return name.Length == 0 ? null : Path.Combine(target, name);
    }

    /// <summary>Sources that existed before a move and are gone now. A source that never existed is not "moved".</summary>
    internal static int MovedCount(IReadOnlyList<string> paths, ISet<string> existedBefore) =>
        paths.Count(path => existedBefore.Contains(path) && !File.Exists(path) && !Directory.Exists(path));

    /// <summary>
    /// True when a copy really arrived. A folder only needs to exist. A file that was there before must now match the source
    /// (a copy keeps the source's time stamp); otherwise the user skipped it.
    /// </summary>
    internal static bool CopyLanded(string source, string landed, bool existedBefore)
    {
        if (Directory.Exists(landed)) return true;
        if (!File.Exists(landed)) return false;
        if (!existedBefore) return true;
        try
        {
            var from = new FileInfo(source);
            var now = new FileInfo(landed);
            return from.Length == now.Length && from.LastWriteTimeUtc == now.LastWriteTimeUtc;
        }
        catch (IOException) { return false; }
    }

    /// <summary>Renames in place; returns the new path, or an error text.</summary>
    public static (string? Path, string? Error) Rename(string path, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
            return (null, FileKinds.L("Bu ad kullanılamaz (\\ / : * ? \" < > | olamaz).", "That name can't be used (no \\ / : * ? \" < > |).", "لا يمكن استخدام هذا الاسم. يتضمّن حرفًا غير مسموح به."));
        var folder = Path.GetDirectoryName(path)!;
        var target = Path.Combine(folder, name);
        if (string.Equals(target, path, StringComparison.Ordinal)) return (path, null);
        var caseOnly = string.Equals(target, path, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(target) || Directory.Exists(target)))
            return (null, FileKinds.L($"Bu klasörde zaten \"{name}\" var.", $"\"{name}\" already exists here.", $"«{name}» موجود بالفعل في هذا المجلد."));
        try
        {
            if (Directory.Exists(path))
            {
                if (caseOnly)
                {
                    // Windows ignores a change of letter case alone; go through a temporary name.
                    var step = path + ".dockhaven-rename";
                    Directory.Move(path, step);
                    Directory.Move(step, target);
                }
                else Directory.Move(path, target);
            }
            else File.Move(path, target);
            return (target, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, FileKinds.L("Yeniden adlandırılamadı: ", "Could not rename: ", "تعذّرت إعادة التسمية: ") + ex.Message);
        }
    }

    /// <summary>A free name in a folder: "Yeni klasör", "Yeni klasör (2)"…</summary>
    public static string FreeName(string folder, string name, string extension = "")
    {
        var candidate = Path.Combine(folder, name + extension);
        for (var i = 2; File.Exists(candidate) || Directory.Exists(candidate); i++)
            candidate = Path.Combine(folder, $"{name} ({i}){extension}");
        return candidate;
    }

    // ---- Clipboard (understood by Explorer both ways) -------------------------------------------

    public static void ToClipboard(IReadOnlyList<string> paths, bool cut)
    {
        var list = new StringCollection();
        list.AddRange(paths.ToArray());
        var data = new DataObject();
        data.SetFileDropList(list);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        try { Clipboard.SetDataObject(data, true); }
        catch (COMException) { }
    }

    public static (List<string> Paths, bool Cut) FromClipboard()
    {
        try
        {
            if (Clipboard.GetDataObject() is not { } data || !data.GetDataPresent(DataFormats.FileDrop)) return ([], false);
            var paths = (data.GetData(DataFormats.FileDrop) as string[])?.ToList() ?? [];
            var cut = false;
            if (data.GetData("Preferred DropEffect") is MemoryStream stream && stream.Length >= 4)
            {
                var bytes = new byte[4];
                stream.Position = 0;
                _ = stream.Read(bytes, 0, 4);
                var effect = BitConverter.ToInt32(bytes, 0);
                cut = (effect & 2) != 0 && (effect & 1) == 0;
            }
            return (paths, cut);
        }
        catch (Exception ex) when (ex is COMException or ExternalException or InvalidOperationException)
        {
            return ([], false);
        }
    }

    public static bool ClipboardHasFiles()
    {
        try { return Clipboard.ContainsFileDropList(); }
        catch (COMException) { return false; }
    }

    // ---- Zip (built into .NET, no extra code shipped) -------------------------------------------

    public static Task<string?> ZipAsync(IReadOnlyList<string> paths, string folder) => Tracked(() => Task.Run(() =>
    {
        try
        {
            var name = paths.Count == 1 ? Path.GetFileNameWithoutExtension(paths[0].TrimEnd('\\')) : FileKinds.L("Arşiv", "Archive", "أرشيف");
            var target = FreeName(folder, name, ".zip");
            using var archive = ZipFile.Open(target, ZipArchiveMode.Create);
            foreach (var path in paths)
            {
                if (Directory.Exists(path))
                {
                    var root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path))!;
                    foreach (var file in Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                        archive.CreateEntryFromFile(file, Path.GetRelativePath(root, file).Replace('\\', '/'), CompressionLevel.Optimal);
                }
                else if (File.Exists(path))
                    archive.CreateEntryFromFile(path, Path.GetFileName(path), CompressionLevel.Optimal);
            }
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }));

    public static Task<string?> UnzipAsync(string zip) => Tracked(() => Task.Run(() =>
    {
        try
        {
            var target = FreeName(Path.GetDirectoryName(zip)!, Path.GetFileNameWithoutExtension(zip));
            ZipFile.ExtractToDirectory(zip, target);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return (string?)null;
        }
    }));

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public nint Window;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool AnyOperationsAborted;
        public nint NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref FileOperation operation);
}
