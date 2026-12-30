using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Dockhaven.Services;

namespace Dockhaven.Files;

/// <summary>The Windows engine behind copy and move: Auto = IFileOperation (COM, richer progress), Classic = the older SHFileOperation.</summary>
internal enum TransferEngine { Auto, Classic }

/// <summary>
/// Copy, move and delete through Windows' own file engine: its progress window, its "replace or skip"
/// questions, the Recycle Bin and undo all work as in Explorer. Each runs on its own thread so a long copy never
/// freezes the dock (which shares Dockhaven's window thread).
/// </summary>
internal static class FileOperations
{
    private const uint Move = 1, Copy = 2, Delete = 3;
    private const ushort AllowUndo = 0x40, RenameOnCollision = 0x8, NoConfirmMakeFolder = 0x200, NoConnectedElements = 0x2000, WantNukeWarning = 0x4000;

    public static Task<bool> CopyAsync(IReadOnlyList<string> paths, string target, nint owner, TransferProgress? job = null)
    {
        // Copying into the folder the items are already in makes "name - Kopya" instead of asking to replace.
        var sameFolder = paths.All(p => string.Equals(Path.GetDirectoryName(p), Path.TrimEndingDirectorySeparator(target), StringComparison.OrdinalIgnoreCase));
        return Tracked(() => RunAsync(Copy, paths, target, owner, (ushort)(AllowUndo | NoConfirmMakeFolder | (sameFolder ? RenameOnCollision : 0)), job));
    }

    public static Task<bool> MoveAsync(IReadOnlyList<string> paths, string target, nint owner, TransferProgress? job = null) =>
        Tracked(() => RunAsync(Move, paths, target, owner, AllowUndo | NoConfirmMakeFolder, job));

    /// <summary>
    /// To the Recycle Bin, or gone for good when <paramref name="permanently"/> (Windows asks first). <paramref name="alone"/>:
    /// only the files named; without it Windows also takes a page's "name_files" folder along with "name.htm".
    /// </summary>
    public static Task<bool> DeleteAsync(IReadOnlyList<string> paths, bool permanently, nint owner, bool alone = false) =>
        Tracked(() => RunAsync(Delete, paths, null, owner, DeleteFlags(permanently, alone)));

    internal static ushort DeleteFlags(bool permanently, bool alone) =>
        (ushort)((permanently ? 0 : AllowUndo | WantNukeWarning) | (alone ? NoConnectedElements : 0));

    private static int _background;

    /// <summary>True while a copy, move or delete runs; an automatic update waits for it.</summary>
    internal static bool HasBackgroundWork => Volatile.Read(ref _background) > 0;

    internal static async Task<T> Tracked<T>(Func<Task<T>> work)
    {
        Interlocked.Increment(ref _background);
        try { return await work(); }
        finally { Interlocked.Decrement(ref _background); }
    }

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
