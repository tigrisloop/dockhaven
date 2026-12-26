using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>What is sent to Everything. Its search has operators, wildcards and functions: none of the typed text may become one.</summary>
public class EverythingSearchTests
{
    [Theory]
    [InlineData("report", "\"report\"")]
    [InlineData("annual  report.pdf", "\"annual\" \"report\" \"pdf\"")]           // words in any order, all needed
    [InlineData("it's", "\"it's\"")]
    [InlineData("a|b !cd <ef> \"gh\"", "\"a\" \"b\" \"cd\" \"ef\" \"gh\"")]     // or, not, grouping, quotes
    [InlineData("ext:exe size:>1gb", "\"ext\" \"exe\" \"size\" \"1gb\"")]        // functions need their colon
    [InlineData("c:\\windows *.??", "\"c\" \"windows\"")]                        // drives, paths and wildcards
    [InlineData("regex:^x.+$ %temp%", "\"regex\" \"x\" \"temp\"")]
    [InlineData("ab\0cd\r\n\u200Fef", "\"ab\" \"cd\" \"ef\"")]
    public void TheTypedTextBecomesPlainWords(string typed, string search) => Assert.Equal(search, EverythingIpc.Search(typed, []));

    [Theory]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("*|!<>\"")]
    public void NothingToSearchForGivesNoSearch(string typed) => Assert.Null(EverythingIpc.Search(typed, []));

    [Fact]
    public void EveryCharacterStaysInsideItsQuotes()
    {
        for (var c = 1; c < 0xFFFF; c++)
        {
            if (char.IsSurrogate((char)c)) continue;
            Assert.Matches("^(\"[^\"*?|!<>:\\\\/\\p{Cc}]+\"( |$))+$", EverythingIpc.Search("ab" + (char)c + "cd", [])!);
        }
    }

    [Fact]
    public void ExcludedFoldersAreLeftOutByTheirFullPath()
    {
        var search = EverythingIpc.Search("qzx", [@"C:\qzx\a b;!c", "D:\\", "E:\\quote\"d", "E:\\new\nline"])!;

        // The closing "\" keeps "a b" from covering "a bc". A path Windows cannot have is left to the filter after the answer.
        Assert.Equal("\"qzx\" !path:\"C:\\qzx\\a b;!c\\\" !path:\"D:\\\"", search);
    }

    [Fact]
    public void ALongListOfExcludedFoldersDoesNotMakeTheSearchTooLong()
    {
        Assert.Equal(30, EverythingIpc.Search("qzx", [.. Enumerable.Range(0, 100).Select(i => @"C:\qzx\" + i)])!.Split("!path:").Length - 1);
        Assert.InRange(EverythingIpc.Search("qzx", [.. Enumerable.Range(0, 30).Select(i => @"C:\" + new string('d', 500) + i)])!.Length, 1, 4000);
    }
}

/// <summary>Everything's answer (EVERYTHING_IPC_LISTW) comes from another process: every offset and count is checked.</summary>
public class EverythingReplyTests
{
    /// <summary>Seven DWORDs, the items (flags, name offset, path offset), then the texts, as the SDK header lays them out.</summary>
    internal static byte[] List(params (string Folder, string Name, uint Flags)[] items)
    {
        var texts = new MemoryStream();
        var start = 28 + items.Length * 12;
        var head = new byte[start];
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(20), (uint)items.Length);
        uint Text(string value)
        {
            var offset = (uint)(start + texts.Length);
            texts.Write(Encoding.Unicode.GetBytes(value + "\0"));
            return offset;
        }
        for (var i = 0; i < items.Length; i++)
        {
            var item = head.AsSpan(28 + i * 12);
            BinaryPrimitives.WriteUInt32LittleEndian(item, items[i].Flags);
            BinaryPrimitives.WriteUInt32LittleEndian(item[4..], Text(items[i].Name));
            BinaryPrimitives.WriteUInt32LittleEndian(item[8..], Text(items[i].Folder));
        }
        return [.. head, .. texts.ToArray()];
    }

    [Fact]
    public void ItemsBecomeFullPaths() => Assert.Equal(
        [@"C:\qzx\a.txt", @"C:\qzx.txt", @"C:\qzx\folder", @"\\server\share\b.txt"],
        EverythingIpc.Paths(List((@"C:\qzx", "a.txt", 0), ("C:", "qzx.txt", 0), (@"C:\qzx", "folder", 1), (@"\\server\share", "b.txt", 0))));

    [Fact]
    public void DrivesAndWhatIsNoFullPathAreLeftOut() => Assert.Empty(EverythingIpc.Paths(List(
        ("", "C:", 2), ("", "alone.txt", 0), ("relative", "a.txt", 0), (@"C:\qzx", "", 0), (@"C:\qzx", "line\nbreak", 0))));

    [Fact]
    public void ABrokenListIsReadOnlyAsFarAsItHolds()
    {
        var good = List((@"C:\qzx", "a.txt", 0), (@"C:\qzx", "b.txt", 0));

        var countLies = good.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(countLies.AsSpan(20), uint.MaxValue);
        Assert.InRange(EverythingIpc.Paths(countLies).Count, 2, EverythingIpc.MaxAsked);

        var offsetOutside = good.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(offsetOutside.AsSpan(32), uint.MaxValue);
        Assert.Equal([@"C:\qzx\b.txt"], EverythingIpc.Paths(offsetOutside));

        Assert.Equal([@"C:\qzx\a.txt"], EverythingIpc.Paths(good.AsSpan(0, good.Length - 2)));     // the last text has no end

        for (var length = 0; length < good.Length; length++) EverythingIpc.Paths(good.AsSpan(0, length));
        var random = new Random(3);
        for (var i = 0; i < 2000; i++)
        {
            var noise = new byte[random.Next(200)];
            random.NextBytes(noise);
            if (noise.Length > 23) BinaryPrimitives.WriteUInt32LittleEndian(noise.AsSpan(20), (uint)random.Next(20));
            EverythingIpc.Paths(noise);
        }
    }

    /// <summary>One huge text that every item points at must not become hundreds of huge strings.</summary>
    [Fact]
    public void ATextLongerThanAnyWindowsPathIsLeftOut() => Assert.Equal([@"C:\qzx\a.txt"],
        EverythingIpc.Paths(List((@"C:\qzx", new string('n', 40_000), 0), (@"C:\qzx", "a.txt", 0))));

    [Fact]
    public void TheWindowOfEverything14IsAskedForFirstThenThatOf15a()
    {
        var asked = new List<string>();

        Assert.Equal(0, EverythingIpc.FindEverything(name => { asked.Add(name); return 0; }));
        Assert.Equal(["EVERYTHING_TASKBAR_NOTIFICATION", "EVERYTHING_TASKBAR_NOTIFICATION_(1.5a)"], asked);
        Assert.Equal(7, EverythingIpc.FindEverything(name => name.EndsWith("(1.5a)") ? 7 : 0));
        Assert.Equal(5, EverythingIpc.FindEverything(_ => 5));
    }
}

/// <summary>Stands for Everything: a window of its own thread that takes queries and answers them. The real one is never asked.</summary>
internal sealed class FakeEverything : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct CopyData { public nint Data; public int Size; public nint Pointer; }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, int message, nint wParam, ref CopyData data);

    internal sealed record Query(nint Kind, nint Reply, uint Message, uint Flags, uint Offset, uint Max, string Search);

    internal readonly List<Query> Asked = [];
    internal nint Handle { get; private set; }
    /// <summary>What it returns for WM_COPYDATA: zero is "not supported".</summary>
    internal nint Takes = 1;
    private readonly Func<Query, byte[]?> _answer;
    private readonly Thread _thread;
    private Dispatcher? _dispatcher;

    internal FakeEverything(Func<Query, byte[]?> answer)
    {
        _answer = answer;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            var source = new HwndSource(new HwndSourceParameters("DockhavenTestEverything") { ParentWindow = new nint(-3), Width = 0, Height = 0 });
            source.AddHook(Hook);
            Handle = source.Handle;
            _dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        Assert.True(ready.Wait(5000));
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != 0x004A) return 0;
        var data = Marshal.PtrToStructure<CopyData>(lParam);
        var bytes = new byte[data.Size];
        Marshal.Copy(data.Pointer, bytes, 0, bytes.Length);
        uint Word(int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
        Assert.Equal([0, 0], bytes[^2..]);                              // the text is closed
        var query = new Query(data.Data, (nint)Word(0), Word(4), Word(8), Word(12), Word(16), Encoding.Unicode.GetString(bytes, 20, bytes.Length - 22));
        lock (Asked) Asked.Add(query);
        handled = true;
        // Everything answers after it took the query, not inside it.
        if (Takes != 0) Dispatcher.CurrentDispatcher.BeginInvoke(() => { if (_answer(query) is { } list) Send(query.Reply, query.Message, list); });
        return Takes;
    }

    /// <summary>Sends a result list to the window, as Everything does.</summary>
    internal static void Send(nint window, uint message, byte[] list)
    {
        var pin = GCHandle.Alloc(list, GCHandleType.Pinned);
        try
        {
            var data = new CopyData { Data = (nint)message, Size = list.Length, Pointer = pin.AddrOfPinnedObject() };
            SendMessage(window, 0x004A, 0, ref data);
        }
        finally { pin.Free(); }
    }

    public void Dispose()
    {
        _dispatcher!.BeginInvokeShutdown(DispatcherPriority.Normal);
        _thread.Join(5000);
    }
}

[Collection(Timed.Name)]
public class EverythingIpcTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(5);
    private static byte[] Answer(params string[] names) => EverythingReplyTests.List([.. names.Select(name => (@"C:\qzx", name, 0u))]);
    private static Task<IReadOnlyList<string>> Ask(EverythingIpc ipc, string typed) => ipc.Ask(typed, [], CancellationToken.None).WaitAsync(Soon);

    [Fact]
    public async Task AQueryReachesEverythingAsItsHeaderSaysAndTheAnswerComesBack()
    {
        using var everything = new FakeEverything(_ => Answer("qzx.txt"));
        using var ipc = new EverythingIpc(() => everything.Handle);

        Assert.Equal([@"C:\qzx\qzx.txt"], await Ask(ipc, "qzx"));
        Assert.Equal([@"C:\qzx\qzx.txt"], await Ask(ipc, "qzx two"));

        var query = everything.Asked[0];
        Assert.Equal((2, 0u, 0u, 200u, "\"qzx\""), (query.Kind, query.Flags, query.Offset, query.Max, query.Search));
        Assert.NotEqual(0, query.Reply);
        Assert.Equal(query.Reply, everything.Asked[1].Reply);                 // one window for the life of the client
        Assert.NotEqual(query.Message, everything.Asked[1].Message);
    }

    [Fact]
    public async Task WithoutEverythingNothingStarts()
    {
        using var ipc = new EverythingIpc(() => 0);

        Assert.Empty(await Ask(ipc, "qzx"));
        Assert.Null(ipc.Thread);
    }

    [Fact]
    public async Task NothingToSearchForDoesNotEvenLookForEverything()
    {
        var looked = 0;
        using var ipc = new EverythingIpc(() => { looked++; return 0; });

        Assert.Empty(await Ask(ipc, "a"));
        Assert.Equal(0, looked);
    }

    /// <summary>Everything Lite has no search over this interface, and a window that is gone takes no message.</summary>
    [Fact]
    public async Task AQueryThatIsNotTakenIsAnsweredWithNothingAtOnce()
    {
        using var everything = new FakeEverything(_ => Answer("qzx.txt")) { Takes = 0 };
        using var refused = new EverythingIpc(() => everything.Handle);
        using var gone = new EverythingIpc(() => new nint(0x7FFFFFF0));

        Assert.Empty(await Ask(refused, "qzx"));
        Assert.Empty(await Ask(gone, "qzx"));
    }

    [Fact]
    public async Task ANewerQueryEndsTheOlderOneAndALateAnswerIsNotTakenForIt()
    {
        using var everything = new FakeEverything(query => query.Search == "\"second\"" ? Answer("second.txt") : null);
        using var ipc = new EverythingIpc(() => everything.Handle);

        var first = ipc.Ask("first", [], CancellationToken.None);
        Assert.True(SpinWait.SpinUntil(() => { lock (everything.Asked) return everything.Asked.Count == 1; }, Soon));
        FakeEverything.Send(everything.Asked[0].Reply, everything.Asked[0].Message + 77, Answer("forged.txt"));
        Assert.False(first.IsCompleted);                                       // not the message it waits for

        var second = ipc.Ask("second", [], CancellationToken.None);
        Assert.Empty(await first.WaitAsync(Soon));
        Assert.Equal([@"C:\qzx\second.txt"], await second.WaitAsync(Soon));
    }

    [Fact]
    public async Task ACancelledQueryIsNotSent()
    {
        using var everything = new FakeEverything(_ => Answer("qzx.txt"));
        using var ipc = new EverythingIpc(() => everything.Handle);

        Assert.Empty(await ipc.Ask("qzx", [], new CancellationToken(true)).WaitAsync(Soon));
        Assert.Empty(everything.Asked);
    }

    [Fact]
    public async Task ClosingAnswersWhatWaitsAndEndsTheThread()
    {
        using var everything = new FakeEverything(_ => null);
        var ipc = new EverythingIpc(() => everything.Handle);
        var waiting = ipc.Ask("qzx", [], CancellationToken.None);
        var thread = ipc.Thread!;

        ipc.Dispose();

        Assert.Empty(await waiting.WaitAsync(Soon));
        Assert.True(thread.Join(Soon));
        Assert.Empty(await Ask(ipc, "qzx"));
        ipc.Dispose();
    }

    [Fact]
    public async Task ItsNamesRankWithTheOthersOnceWithoutExcludedFolders()
    {
        var settings = new FileSearchSettings { ExcludedFolders = [@"C:\qzx\private"] };
        using var everything = new FakeEverything(_ => EverythingReplyTests.List(
            (@"C:\qzx", "old qzx.txt", 0), (@"C:\qzx", "qzx note.txt", 0), (@"C:\qzx\private", "qzx secret.txt", 0)));
        using var ipc = new EverythingIpc(() => everything.Handle);
        using var windows = new WindowsSearchIndex(() => new Index());
        QuickSnapshot? found = null;

        await new QuickSearchEngine(new EverythingSource(() => ipc, settings), new WindowsSearchSource(() => windows, settings, contents: false))
            .SearchAsync("qzx", snapshot => found = snapshot, CancellationToken.None);

        // Names that start with the typed text before the one that holds it, whichever found them; on a tie Everything's first.
        Assert.Equal([@"file:C:\qzx\qzx note.txt", @"file:C:\qzx\qzx index.txt", @"file:C:\qzx\old qzx.txt"], found!.Results.Select(r => r.Id));
    }

    /// <summary>The window asks Everything next to its other sources, and ends the client with itself.</summary>
    [Fact]
    public void TheWindowShowsItsNamesAsFilesAndEndsItsThreadWhenItCloses()
    {
        using var everything = new FakeEverything(_ => Answer("qzx-everything.txt"));
        var ipc = new EverythingIpc(() => everything.Handle);

        QuickSearchHarness.Run(window =>
        {
            QuickSearchHarness.Set(window, "_everything", ipc);
            QuickSearchHarness.Box(window).Text = "qzx";
            var list = QuickSearchHarness.Field<ItemsControl>(window, "_list");
            QuickSearchHarness.Pump(() => list.Items.Cast<object>().Any(row => Title(row) == "qzx-everything.txt"));
            var thread = ipc.Thread!;

            window.Close();

            Assert.True(thread.Join(Soon));
        });

        static string Title(object row) => (string)row.GetType().GetProperty("Title")!.GetValue(row)!;
    }

    [Fact]
    public void SwitchedOffEverythingIsNotAsked()
    {
        var looked = 0;
        using var ipc = new EverythingIpc(() => { looked++; return 0; });

        Assert.Empty(new EverythingSource(() => ipc, new() { EverythingOff = true }).Find("qzx", CancellationToken.None));
        Assert.Equal(0, looked);
    }

    private sealed class Index : IIndexConnection
    {
        public IEnumerable<string> Read(string query) => ["file:C:/qzx/qzx note.txt", "file:C:/qzx/qzx index.txt"];
        public void Dispose() { }
    }
}
