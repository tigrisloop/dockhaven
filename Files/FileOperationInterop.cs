using System.IO;
using System.Runtime.InteropServices;

namespace Dockhaven.Files;

internal static class FileOperationInterop
{
    private const uint AddUndoRecord = 0x20000000;
    private const uint FileSystemPath = 0x80058000;
    private const int UserIgnored = 0x00270005, Merge = 0x00270006, DontProcessChildren = 0x00270008, AlreadyDone = 0x0027000A,
        KeepBoth = 0x0027000C, CollisionResolved = 0x0027000E;
    private static readonly Guid OperationClass = new("3AD05575-8857-4850-9277-11B85BDB8E09");

    internal readonly record struct Result(int Code, bool Aborted, int ItemsDone);

    /// <summary>Runs on a dedicated STA. A null result means activation failed before any operations were queued.</summary>
    internal static Result? Run(bool move, IReadOnlyList<string> paths, string target, nint owner, uint flags,
        Action started, Action<uint, uint> progress)
    {
        object? instance;
        try { instance = Activator.CreateInstance(Type.GetTypeFromCLSID(OperationClass, throwOnError: true)!); }
        catch (COMException) { return null; }
        if (instance is not IFileOperation operation)
        {
            if (instance is not null && Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance);
            return null;
        }

        var sink = new ProgressSink(paths, progress);
        var items = new List<IShellItem>();
        uint? cookie = null;
        try
        {
            started();
            Check(operation.SetOperationFlags(flags | AddUndoRecord));
            if (owner != 0) Check(operation.SetOwnerWindow(owner));
            Check(operation.Advise(sink, out var connection));
            cookie = connection;
            var folder = CreateItem(target);
            items.Add(folder);
            int queueError = 0;
            bool queued = false;
            foreach (var path in paths)
            {
                try
                {
                    var item = CreateItem(path);
                    items.Add(item);
                    Check(move ? operation.MoveItem(item, folder, null, null) : operation.CopyItem(item, folder, null, null));
                    queued = true;
                }
                catch (COMException ex) { if (queueError == 0) queueError = ex.HResult; }
            }
            if (!queued) return new Result(queueError, false, 0);
            var result = operation.PerformOperations();
            var abortedResult = operation.GetAnyOperationsAborted(out var aborted);
            if (result == 0)
                result = queueError != 0 ? queueError : sink.FirstError != 0 ? sink.FirstError : abortedResult;
            // Skipping every conflict is a choice (reported like a cancel), not a failure.
            return new Result(result, aborted || (result == 0 && sink.Skipped && sink.ItemsDone == 0), sink.ItemsDone);
        }
        catch (COMException ex) { return new Result(ex.HResult, false, sink.ItemsDone); }
        finally
        {
            if (cookie is { } connection) operation.Unadvise(connection);
            Marshal.ReleaseComObject(operation);
            foreach (var item in items) Marshal.ReleaseComObject(item);
        }
    }

    /// <summary>
    /// How the copy engine's per-item result counts: a real error, a skip the user chose, or an item that arrived
    /// (including merged folders, "keep both" copies and items that were already there).
    /// </summary>
    internal static (bool Failed, bool Skipped, bool Landed) Classify(int hr, bool created)
    {
        var skipped = hr == UserIgnored;
        var failed = hr < 0;
        var plain = hr is 0 or DontProcessChildren or CollisionResolved;
        var landed = (plain && created) || hr is Merge or KeepBoth or AlreadyDone;
        return (failed, skipped, landed);
    }

    /// <summary>Full path without a trailing separator (a drive root keeps it), and without a \\?\ prefix, so paths from different sources compare equal.</summary>
    internal static string Normalize(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) full = @"\\" + full[8..];
            else if (full.StartsWith(@"\\?\", StringComparison.Ordinal) && full.Length > 4) full = full[4..];
            return Path.TrimEndingDirectorySeparator(full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Path.TrimEndingDirectorySeparator(path);
        }
    }

    private static IShellItem CreateItem(string path)
    {
        var iid = typeof(IShellItem).GUID;
        Check(SHCreateItemFromParsingName(path, 0, ref iid, out var item));
        return item;
    }

    private static void Check(int hr)
    {
        if (hr < 0) throw new COMException(null, hr);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class ProgressSink(IReadOnlyList<string> paths, Action<uint, uint> progress) : IFileOperationProgressSink
    {
        private readonly HashSet<string> _sources = new(paths.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _completed = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _incomplete = new(StringComparer.OrdinalIgnoreCase);
        internal int ItemsDone => _completed.Count(path => !_incomplete.Contains(path));
        internal int FirstError { get; private set; }
        internal bool Skipped { get; private set; }

        private int Record(IShellItem item, int hr, nint created)
        {
            var (failed, skipped, landed) = Classify(hr, created != 0);
            if (FirstError == 0 && failed) FirstError = hr;
            if (skipped) Skipped = true;
            if ((!failed && !skipped && !landed) || item.GetDisplayName(FileSystemPath, out var name) != 0) return 0;
            try
            {
                if (Marshal.PtrToStringUni(name) is not { } raw) return 0;
                var path = Normalize(raw);
                if (landed && _sources.Contains(path)) _completed.Add(path);
                if (failed || skipped)
                {
                    // A skipped child leaves its containing top-level folder incomplete.
                    for (string? part = path; part is not null; part = Path.GetDirectoryName(part))
                        if (_sources.Contains(part)) _incomplete.Add(part);
                }
            }
            finally { Marshal.FreeCoTaskMem(name); }
            return 0;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int hr) { if (FirstError == 0 && hr < 0) FirstError = hr; return 0; }
        public int PreRenameItem(uint flags, IShellItem item, string name) => 0;
        public int PostRenameItem(uint flags, IShellItem item, string name, int hr, nint created) => 0;
        public int PreMoveItem(uint flags, IShellItem item, IShellItem folder, string? name) => 0;
        public int PostMoveItem(uint flags, IShellItem item, IShellItem folder, string? name, int hr, nint created) => Record(item, hr, created);
        public int PreCopyItem(uint flags, IShellItem item, IShellItem folder, string? name) => 0;
        public int PostCopyItem(uint flags, IShellItem item, IShellItem folder, string? name, int hr, nint created) => Record(item, hr, created);
        public int PreDeleteItem(uint flags, IShellItem item) => 0;
        public int PostDeleteItem(uint flags, IShellItem item, int hr, nint created) => 0;
        public int PreNewItem(uint flags, IShellItem folder, string name) => 0;
        public int PostNewItem(uint flags, IShellItem folder, string name, string? template, uint attributes, int hr, nint created) => 0;
        public int UpdateProgress(uint total, uint done) { progress(total, done); return 0; }
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint binding, ref Guid iid, out IShellItem item);

    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        [PreserveSig] int Advise(IFileOperationProgressSink sink, out uint cookie);
        [PreserveSig] int Unadvise(uint cookie);
        [PreserveSig] int SetOperationFlags(uint flags);
        [PreserveSig] int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        [PreserveSig] int SetProgressDialog(nint dialog);
        [PreserveSig] int SetProperties(nint properties);
        [PreserveSig] int SetOwnerWindow(nint owner);
        [PreserveSig] int ApplyPropertiesToItem(IShellItem item);
        [PreserveSig] int ApplyPropertiesToItems(nint items);
        [PreserveSig] int RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink? sink);
        [PreserveSig] int RenameItems(nint items, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int MoveItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
        [PreserveSig] int MoveItems(nint items, IShellItem folder);
        [PreserveSig] int CopyItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
        [PreserveSig] int CopyItems(nint items, IShellItem folder);
        [PreserveSig] int DeleteItem(IShellItem item, IFileOperationProgressSink? sink);
        [PreserveSig] int DeleteItems(nint items);
        [PreserveSig] int NewItem(IShellItem folder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name,
            [MarshalAs(UnmanagedType.LPWStr)] string? template, IFileOperationProgressSink? sink);
        [PreserveSig] int PerformOperations();
        [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint context, ref Guid handler, ref Guid iid, out nint result);
        [PreserveSig] int GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint nameType, out nint name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport, Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int hr);
        [PreserveSig] int PreRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int PostRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, int hr, nint created);
        [PreserveSig] int PreMoveItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name);
        [PreserveSig] int PostMoveItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, int hr, nint created);
        [PreserveSig] int PreCopyItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name);
        [PreserveSig] int PostCopyItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, int hr, nint created);
        [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
        [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int hr, nint created);
        [PreserveSig] int PreNewItem(uint flags, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int PostNewItem(uint flags, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string name,
            [MarshalAs(UnmanagedType.LPWStr)] string? template, uint attributes, int hr, nint created);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}
