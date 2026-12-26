using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// File names from a running Everything (voidtools), by its documented window messages (everything_ipc.h of its SDK): a
/// WM_COPYDATA query to its hidden window, a WM_COPYDATA list back to a message-only window of ours. No DLL, nothing installed.
/// One of these lives as long as one Quick Search window. Its thread and window start with the first question that finds
/// Everything running and end when it is disposed. What is typed and the names that come back are private: never in a log.
/// </summary>
internal sealed class EverythingIpc(Func<nint>? find = null) : IDisposable
{
    internal const int MaxAsked = 200;
    private const int WmCopyData = 0x004A, QueryW = 2, ItemDrive = 2;
    private const int Head = 28, Item = 12, MaxReply = 4 * 1024 * 1024;
    private const int MaxExcludedInSearch = 30, MaxSearch = 3000;
    private const int MaxText = 32768;   // no Windows path is longer

    private readonly Func<nint> _find = find ?? (() => FindEverything());
    private readonly object _gate = new();
    private Dispatcher? _dispatcher;
    private bool _closed;
    // The thread's own from here on.
    private HwndSource? _reply;
    private (uint Message, TaskCompletionSource<IReadOnlyList<string>> Answer)? _waiting;
    private uint _message = 0x44480000;   // a new number for each query, so a late answer to an older one is told apart
    private bool _logged;

    internal Thread? Thread { get; private set; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CopyData { public nint Data; public int Size; public nint Pointer; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string className, string? title);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    private static extern nint SendMessageTimeout(nint window, int message, nint wParam, ref CopyData data, uint flags, uint milliseconds, out nint result);

    /// <summary>Everything's window: of 1.4 first, then of 1.5a. Zero when neither runs (Everything Lite has no such window to ask).</summary>
    internal static nint FindEverything(Func<string, nint>? window = null)
    {
        window ??= name => FindWindow(name, null);
        var found = window("EVERYTHING_TASKBAR_NOTIFICATION");
        return found != 0 ? found : window("EVERYTHING_TASKBAR_NOTIFICATION_(1.5a)");
    }

    /// <summary>
    /// The typed text in Everything's search syntax: its words, each quoted, all needed. Only what <see cref="WindowsSearchIndex.Words"/>
    /// lets through gets in, so no operator, wildcard or function can. Excluded folders are left out by their full path (a
    /// Windows path cannot hold a quote), so they do not use up the results. Null: nothing to search for.
    /// </summary>
    internal static string? Search(string typed, IReadOnlyList<string> excluded)
    {
        if (WindowsSearchIndex.Words(typed) is not { } words) return null;
        var search = new StringBuilder(string.Join(' ', words.Select(word => "\"" + word + "\"")));
        var most = search.Length + MaxSearch;
        foreach (var folder in excluded.Where(folder => !folder.Any(c => c == '"' || char.IsControl(c))).Take(MaxExcludedInSearch))
        {
            var clause = " !path:\"" + (Path.EndsInDirectorySeparator(folder) ? folder : folder + "\\") + "\"";
            if (search.Length + clause.Length <= most) search.Append(clause);
        }
        return search.ToString();
    }

    /// <summary>
    /// The full paths of an EVERYTHING_IPC_LISTW: seven DWORDs, then per item its flags and where its name and folder start.
    /// It comes from another process, so no count or offset in it is trusted.
    /// </summary>
    internal static IReadOnlyList<string> Paths(ReadOnlySpan<byte> list)
    {
        var paths = new List<string>();
        if (list.Length < Head) return paths;
        var count = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(list[20..]), (uint)Math.Min(MaxAsked, (list.Length - Head) / Item));
        for (var i = 0; i < count; i++)
        {
            var item = list.Slice(Head + i * Item, Item);
            if ((BinaryPrimitives.ReadUInt32LittleEndian(item) & ItemDrive) != 0) continue;
            if (Text(list, BinaryPrimitives.ReadUInt32LittleEndian(item[4..])) is not { Length: > 0 } name
                || Text(list, BinaryPrimitives.ReadUInt32LittleEndian(item[8..])) is not { Length: > 0 } folder) continue;
            var path = Path.Join(folder, name);
            if (Path.IsPathFullyQualified(path) && !path.Any(char.IsControl)) paths.Add(path);
        }
        return paths;
    }

    /// <summary>The UTF-16 text at <paramref name="offset"/> up to its zero; null when it lies outside the list, has no end or is too long.</summary>
    private static string? Text(ReadOnlySpan<byte> list, uint offset)
    {
        if (offset >= list.Length) return null;
        var chars = MemoryMarshal.Cast<byte, char>(list[(int)offset..]);
        var end = chars[..Math.Min(chars.Length, MaxText)].IndexOf('\0');
        return end < 0 ? null : new string(chars[..end]);
    }

    /// <summary>
    /// The paths Everything has for the typed text, in its order (by name). Empty when it does not run, does not take the query,
    /// or a newer query replaced this one (Everything drops a window's older query by itself).
    /// </summary>
    internal Task<IReadOnlyList<string>> Ask(string typed, IReadOnlyList<string> excluded, CancellationToken cancel)
    {
        if (Search(typed, excluded) is not { } search || _find() is var everything && everything == 0) return Task.FromResult<IReadOnlyList<string>>([]);
        var answer = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_closed) return Task.FromResult<IReadOnlyList<string>>([]);
            _dispatcher ??= Start();
            _dispatcher.BeginInvoke(() => Send(everything, search, answer, cancel));
        }
        return answer.Task;
    }

    /// <summary>The thread with the window the answers come to. It only waits for messages.</summary>
    private Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        Thread = new Thread(() =>
        {
            try
            {
                _reply = new HwndSource(new HwndSourceParameters("DockhavenEverything") { ParentWindow = new nint(-3) /* HWND_MESSAGE */, Width = 0, Height = 0 });
                _reply.AddHook(Hook);
            }
            catch (Exception ex) { ready.SetException(ex); return; }   // on this thread it would end the dock
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Everything" };
        Thread.SetApartmentState(ApartmentState.STA);
        Thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    }

    private void Send(nint everything, string search, TaskCompletionSource<IReadOnlyList<string>> answer, CancellationToken cancel)
    {
        Answer([]);
        if (cancel.IsCancellationRequested) { answer.TrySetResult([]); return; }
        var message = ++_message;
        _waiting = (message, answer);
        // EVERYTHING_IPC_QUERYW: our window, the message of the answer, flags (none), offset, how many, then the text and its zero.
        var query = new byte[20 + (search.Length + 1) * 2];
        BinaryPrimitives.WriteUInt32LittleEndian(query, unchecked((uint)_reply!.Handle.ToInt64()));
        BinaryPrimitives.WriteUInt32LittleEndian(query.AsSpan(4), message);
        BinaryPrimitives.WriteUInt32LittleEndian(query.AsSpan(16), MaxAsked);
        Encoding.Unicode.GetBytes(search, query.AsSpan(20));
        var pin = GCHandle.Alloc(query, GCHandleType.Pinned);
        try
        {
            var data = new CopyData { Data = QueryW, Size = query.Length, Pointer = pin.AddrOfPinnedObject() };
            var sent = SendMessageTimeout(everything, WmCopyData, _reply.Handle, ref data, 0x2 /* SMTO_ABORTIFHUNG */, 1000, out var taken);
            if (sent != 0 && taken != 0) return;
            if (!_logged) AppLog.Write($"Everything did not take the search (error {(sent == 0 ? Marshal.GetLastWin32Error() : 0)}).");
            _logged = true;
            if (_waiting?.Message == message) Answer([]);
        }
        finally { pin.Free(); }
    }

    private void Answer(IReadOnlyList<string> paths)
    {
        _waiting?.Answer.TrySetResult(paths);
        _waiting = null;
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != WmCopyData || lParam == 0 || _waiting is not { } waiting) return 0;
        var data = Marshal.PtrToStructure<CopyData>(lParam);
        if (data.Data != (nint)waiting.Message) return 0;
        var bytes = data.Pointer != 0 && data.Size is > 0 and <= MaxReply ? new byte[data.Size] : [];
        if (bytes.Length > 0) Marshal.Copy(data.Pointer, bytes, 0, bytes.Length);
        Answer(Paths(bytes));
        handled = true;
        return 1;
    }

    /// <summary>Returns at once: the thread answers what waits, closes its window and ends.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            _dispatcher?.BeginInvoke(() =>
            {
                Answer([]);
                _reply!.Dispose();
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            });
        }
    }
}

/// <summary>Names from Everything, where it runs: of every drive it indexes, also without the Windows index.</summary>
internal sealed class EverythingSource(Func<EverythingIpc?> everything, FileSearchSettings settings,
    Func<IReadOnlyDictionary<string, double>>? scores = null) : IQuickSource
{
    /// <summary>An Everything that hangs must not hold Enter back for long.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    public bool Files => true;

    public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel)
    {
        if (settings.EverythingOff || everything() is not { } ipc) return [];
        var asked = ipc.Ask(query, settings.ExcludedFolders, cancel);
        try
        {
            if (!asked.Wait(Patience, cancel)) return [];
        }
        catch (OperationCanceledException) { return []; }
        return WindowsSearchSource.Rows(asked.Result, query, settings, scores);
    }
}
