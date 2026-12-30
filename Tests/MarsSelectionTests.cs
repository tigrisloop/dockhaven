using System.Runtime.InteropServices;
using System.Text;
using Dockhaven.Services;
using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>
/// Reading the selection. The window, the keys and the clipboard are stand-ins: this PC gets no Ctrl+C and its clipboard is
/// never opened. The stand-in clipboard holds real global memory, so the bytes are copied the way the real ones are.
/// </summary>
public sealed class MarsSelectionTests
{
    private const uint UnicodeText = 13, Bitmap = 2, Dib = 8, EnhancedMetafile = 14;
    private const uint Html = 0xC001, Exclude = 0xC002, History = 0xC003, OleObject = 0xC004, OlePrivate = 0xC005, Cloud = 0xC006;

    private sealed class FakeClipboard : IClipboardApi
    {
        private static readonly Dictionary<uint, string> Names = new()
        {
            [Html] = "HTML Format", [Exclude] = "ExcludeClipboardContentFromMonitorProcessing", [History] = "CanIncludeInClipboardHistory",
            [OleObject] = "DataObject", [OlePrivate] = "Ole Private Data", [Cloud] = "CanUploadToCloudClipboard"
        };
        public readonly List<(uint Format, nint Handle)> Items = [];
        public int Held;                      // how many times Open fails first
        public nint Owner { get; set; } = 7;  // the window in front, unless a test says otherwise
        public const nint Ours = 55;          // Dockhaven's own, once it has emptied the clipboard
        public uint Refuses;                  // a format that cannot be set
        public uint Sequence { get; private set; } = 100;
        private bool _open, _written;
        public Action? Closed;                // what happens right after the clipboard is let go of

        public void Put(uint format, byte[]? bytes) { Items.Add((format, bytes is null ? 0 : Alloc(bytes))); Sequence++; }
        public void Clear() { Items.Clear(); Sequence++; }
        public bool Open() { if (Held > 0) { Held--; return false; } Assert.False(_open); return _open = true; }
        public void Close()
        {
            Assert.True(_open);
            _open = false;
            // As measured in a window station of its own: closing after a write counts the number on (the formats Windows adds).
            if (_written) Sequence += 3;
            _written = false;
            Closed?.Invoke();
        }
        public IReadOnlyList<uint> Formats() => Items.Select(i => i.Format).ToList();
        public string Name(uint format) => Names.GetValueOrDefault(format, "");
        public nint Get(uint format) => Items.FirstOrDefault(i => i.Format == format).Handle;
        public uint Register(string name) => Names.First(n => n.Value == name).Key;
        public bool Empty() { Assert.True(_open); Clear(); Owner = Ours; return true; }

        public bool Set(uint format, nint handle)
        {
            Assert.True(_open);
            if (format == Refuses) return false;
            _written = true;
            Items.Add((format, handle));
            Sequence++;
            return true;
        }

        public List<(uint, string)> Content() => Items.Select(i => (i.Format, Convert.ToHexString(Read(i.Handle)))).ToList();
    }

    private sealed class FakeDesk : ISelectionDesk
    {
        public readonly FakeClipboard Board = new();
        public nint Window = 7;
        public bool Elevated, Terminal, Password;
        public string Automation = "";
        public int HeldPolls;                 // how long the hotkey's keys stay down
        public int Copies, AutomationReads, Delays;
        public bool KeyWasDownAtCopy;
        public Action<FakeClipboard>? App;    // what the program in front does on Ctrl+C
        public TaskCompletionSource? Pause;   // holds the first wait, to look at the middle of a grab

        public nint ForegroundWindow() => Window;
        public bool IsElevated(nint window) => Elevated;
        public bool IsTerminal(nint window) => Terminal;
        public bool BelongsTo(nint owner, nint window) => owner == window;
        public Action? OnDelay;
        public Task<(string Text, bool Password)> ReadByAutomationAsync() { AutomationReads++; return Task.FromResult((Automation, Password)); }
        public bool IsKeyDown(int key) => key == 0x20 && HeldPolls > 0;
        public bool SendCopy() { Copies++; KeyWasDownAtCopy = HeldPolls > 0; App?.Invoke(Board); return true; }
        public IClipboardApi Clipboard => Board;
        public bool Stays;                   // the window cannot be brought to the front
        public int Pastes;
        public nint PastedInto;
        public bool KeyWasDownAtPaste;
        public List<(uint, string)> PasteSaw = [];
        public void Activate(nint window) { if (!Stays) Window = window; }
        public bool SendPaste() { Pastes++; PastedInto = Window; KeyWasDownAtPaste = HeldPolls > 0; PasteSaw = Board.Content(); return true; }
        public Task DelayAsync(int milliseconds) { Delays++; OnDelay?.Invoke(); if (HeldPolls > 0) HeldPolls--; var pause = Pause; Pause = null; return pause?.Task ?? Task.CompletedTask; }
        public void Dispose() { }
    }

    private static void Copy(FakeClipboard board, string text)
    {
        board.Clear();
        board.Put(UnicodeText, Text(text));
        board.Owner = 7;
    }

    private static byte[] Text(string text) => Encoding.Unicode.GetBytes(text + "\0");

    private static Selection Read(string text, bool automated = false) => new(SelectionStatus.Text, text, Automated: automated);

    private static Task<Selection> Grab(FakeDesk desk) => SelectionGrab.GrabAsync(0x20, desk);

    [Fact]
    public async Task UiAutomationLeavesTheClipboardAlone()
    {
        var desk = new FakeDesk { Automation = "selected words" };
        desk.Board.Put(UnicodeText, Text("mine"));
        var before = desk.Board.Sequence;

        Assert.Equal(new Selection(SelectionStatus.Text, "selected words", Automated: true), await Grab(desk));

        Assert.Equal(0, desk.Copies);
        Assert.Equal(before, desk.Board.Sequence);
    }

    [Fact]
    public async Task CopyingPutsBackEveryFormatIncludingThePrivateMarks()
    {
        var desk = new FakeDesk { App = board => Copy(board, "نص محدد") };
        desk.Board.Put(UnicodeText, Text("a password"));
        desk.Board.Put(Html, "<b>x</b>"u8.ToArray());
        desk.Board.Put(Exclude, [1, 0, 0, 0]);
        desk.Board.Put(History, [0, 0, 0, 0]);
        desk.Board.Put(Cloud, [0, 0, 0, 0]);
        desk.Board.Put(Dib, [40, 0, 0, 0, 9]);
        var before = desk.Board.Content();

        Assert.Equal(new Selection(SelectionStatus.Text, "نص محدد"), await Grab(desk));

        Assert.Equal(1, desk.Copies);
        Assert.Equal(before.OrderBy(f => f.Item1), desk.Board.Content().OrderBy(f => f.Item1));
        Assert.Equal([Exclude, History, Cloud], desk.Board.Items.Take(3).Select(i => i.Format)); // the marks go back first
    }

    [Fact]
    public async Task APrivateMarkWithoutDataStaysPrivate()
    {
        var desk = new FakeDesk { App = board => Copy(board, "x") };
        desk.Board.Put(UnicodeText, Text("secret"));
        desk.Board.Put(History, null);

        await Grab(desk);

        Assert.Contains((History, "00000000"), desk.Board.Content());
    }

    [Fact]
    public async Task WhenAMarkCannotBePutBackNeitherIsTheContent()
    {
        var desk = new FakeDesk { App = board => Copy(board, "x") };
        desk.Board.Put(UnicodeText, Text("secret"));
        desk.Board.Put(Exclude, [1]);
        desk.Board.Refuses = Exclude;

        await Grab(desk);

        Assert.Empty(desk.Board.Items);
    }

    [Fact]
    public async Task HandlesThatAreNotContentAreNotCopiedBack()
    {
        var desk = new FakeDesk { App = board => Copy(board, "x") };
        desk.Board.Put(Dib, [40, 0, 0, 0]);
        desk.Board.Put(Bitmap, [1]);        // Windows makes it from the DIB
        desk.Board.Put(OleObject, [1]);     // OLE's own bookkeeping, it names a window of the other program
        desk.Board.Put(OlePrivate, [1]);

        await Grab(desk);

        Assert.Equal([Dib], desk.Board.Items.Select(i => i.Format));
    }

    [Fact]
    public async Task ADrawingIsPutBackAsADrawing()
    {
        var drawing = CreateEnhMetaFile(0, null, 0, null);
        Rectangle(drawing, 1, 1, 20, 20);
        var metafile = CloseEnhMetaFile(drawing);
        var desk = new FakeDesk { App = board => Copy(board, "x") };
        desk.Board.Items.Add((EnhancedMetafile, metafile));

        await Grab(desk);

        var (format, restored) = Assert.Single(desk.Board.Items);
        Assert.Equal(EnhancedMetafile, format);
        Assert.NotEqual(0u, GetEnhMetaFileBits(restored, 0, null));
        Assert.Equal(GetEnhMetaFileBits(metafile, 0, null), GetEnhMetaFileBits(restored, 0, null));
        DeleteEnhMetaFile(metafile);
        DeleteEnhMetaFile(restored);
    }

    [Fact]
    public async Task AnEmptyClipboardIsEmptyAgain()
    {
        var desk = new FakeDesk { App = board => Copy(board, "x") };
        Assert.Equal(SelectionStatus.Text, (await Grab(desk)).Status);
        Assert.Empty(desk.Board.Items);
    }

    [Fact]
    public async Task TheCopyIsSentOnlyAfterTheHotkeyIsReleased()
    {
        var desk = new FakeDesk { HeldPolls = 5, App = board => Copy(board, "x") };

        Assert.Equal(SelectionStatus.Text, (await Grab(desk)).Status);

        Assert.Equal(1, desk.Copies);
        Assert.False(desk.KeyWasDownAtCopy);
    }

    [Fact]
    public async Task KeysThatStayDownSendNothing()
    {
        var desk = new FakeDesk { HeldPolls = int.MaxValue };
        Assert.Equal(SelectionStatus.Nothing, (await Grab(desk)).Status);
        Assert.Equal(0, desk.Copies);
    }

    [Fact]
    public async Task AnUnchangedClipboardMeansNothingIsSelected()
    {
        var desk = new FakeDesk();
        desk.Board.Put(UnicodeText, Text("old"));
        var before = desk.Board.Sequence;

        Assert.Equal(SelectionStatus.Nothing, (await Grab(desk)).Status);

        Assert.Equal(1, desk.Copies);
        Assert.Equal(before, desk.Board.Sequence); // not rewritten either
    }

    [Fact]
    public async Task ACopyWithoutTextIsNothingAndTheClipboardComesBack()
    {
        var desk = new FakeDesk { App = board => { board.Clear(); board.Put(Dib, [1, 2]); } };
        desk.Board.Put(UnicodeText, Text("mine"));
        var before = desk.Board.Content();

        Assert.Equal(SelectionStatus.Nothing, (await Grab(desk)).Status);

        Assert.Equal(before, desk.Board.Content());
    }

    [Fact]
    public async Task TextThatArrivesAfterTheFirstChangeIsStillRead()
    {
        // Some programs empty the clipboard and are slow to fill it.
        var desk = new FakeDesk();
        var waits = 0;
        desk.App = board => board.Clear();
        var slow = new SlowDesk(desk, () => { if (++waits == 3) desk.Board.Put(UnicodeText, Text("late")); });

        Assert.Equal("late", (await SelectionGrab.GrabAsync(0x20, slow)).Text);
        Assert.Empty(desk.Board.Items);
    }

    private sealed class SlowDesk(FakeDesk inner, Action waited) : ISelectionDesk
    {
        public nint ForegroundWindow() => inner.ForegroundWindow();
        public bool IsElevated(nint window) => inner.IsElevated(window);
        public bool IsTerminal(nint window) => inner.IsTerminal(window);
        public bool BelongsTo(nint owner, nint window) => inner.BelongsTo(owner, window);
        public Task<(string Text, bool Password)> ReadByAutomationAsync() => inner.ReadByAutomationAsync();
        public bool IsKeyDown(int key) => inner.IsKeyDown(key);
        public bool SendCopy() => inner.SendCopy();
        public void Activate(nint window) => inner.Activate(window);
        public bool SendPaste() => inner.SendPaste();
        public IClipboardApi Clipboard => inner.Clipboard;
        public Task DelayAsync(int milliseconds) { waited(); return Task.CompletedTask; }
        public void Dispose() { }
    }

    [Fact]
    public async Task AnAdministratorWindowIsNamedBeforeAnythingIsTried()
    {
        var desk = new FakeDesk { Elevated = true, Automation = "x" };
        Assert.Equal(SelectionStatus.Elevated, (await Grab(desk)).Status);
        Assert.Equal(0, desk.AutomationReads + desk.Copies);
    }

    [Fact]
    public async Task APasswordBoxIsNeverRead()
    {
        var desk = new FakeDesk { Password = true };
        Assert.Equal(SelectionStatus.Password, (await Grab(desk)).Status);
        Assert.Equal(0, desk.Copies);
    }

    [Fact]
    public async Task ATerminalGetsNoCtrlCWhichWouldStopItsProgram()
    {
        var desk = new FakeDesk { Terminal = true };
        Assert.Equal(SelectionStatus.Nothing, (await Grab(desk)).Status);
        Assert.Equal(0, desk.Copies);
        desk.Automation = "output";
        Assert.Equal("output", (await Grab(desk)).Text);
    }

    [Fact]
    public async Task AnotherWindowInFrontGetsNoCtrlC()
    {
        var desk = new FakeDesk { HeldPolls = 3 };
        var moving = new SlowDesk(desk, () => { desk.HeldPolls--; desk.Window = 8; });
        Assert.Equal(SelectionStatus.Nothing, (await SelectionGrab.GrabAsync(0x20, moving)).Status);
        Assert.Equal(0, desk.Copies);
    }

    [Fact]
    public async Task AClipboardThatCannotBeSavedIsNotWrittenOver()
    {
        var desk = new FakeDesk { App = board => Copy(board, "x") };
        desk.Board.Held = int.MaxValue;
        Assert.Equal(SelectionStatus.Nothing, (await Grab(desk)).Status);
        Assert.Equal(0, desk.Copies);
    }

    [Fact]
    public async Task ABusyClipboardIsTriedAgain()
    {
        var desk = new FakeDesk { App = board => { Copy(board, "x"); board.Held = 3; } };
        desk.Board.Put(UnicodeText, Text("mine"));
        desk.Board.Held = 3;
        var before = desk.Board.Content();

        Assert.Equal("x", (await Grab(desk)).Text);

        Assert.Equal(before, desk.Board.Content());
    }

    [Fact]
    public async Task ALongSelectionIsCutAndSaysSo()
    {
        var long_ = new string('a', AskAi.MaxContextChars - 1) + "😀 and more";
        var read = await Grab(new FakeDesk { Automation = long_ });
        Assert.True(read.Clipped);
        Assert.Equal(new string('a', AskAi.MaxContextChars - 1), read.Text); // no half of the last sign

        var copied = await Grab(new FakeDesk { App = board => Copy(board, new string('b', 50000)) });
        Assert.True(copied.Clipped);
        Assert.Equal(AskAi.MaxContextChars, copied.Text.Length);
    }

    [Fact]
    public async Task BlankTextIsNoSelection()
    {
        Assert.Equal(SelectionStatus.Nothing, (await Grab(new FakeDesk { Automation = " \r\n " })).Status);
        Assert.Equal(SelectionStatus.Nothing, (await Grab(new FakeDesk { App = board => Copy(board, "  ") })).Status);
    }

    [Fact]
    public async Task TheClipboardHistoryIsToldToLeaveBothChangesAlone()
    {
        var pause = new TaskCompletionSource();
        var desk = new FakeDesk { App = board => Copy(board, "x"), Pause = null };
        desk.Board.Put(UnicodeText, Text("mine"));
        var mine = desk.Board.Sequence;
        desk.App = board => { Copy(board, "x"); desk.Pause = pause; };

        var grabbing = Grab(desk);

        Assert.True(SelectionGrab.OwnsClipboard(desk.Board.Sequence)); // the program's copy
        Assert.Equal(SelectionStatus.Busy, (await Grab(new FakeDesk())).Status);
        pause.SetResult();
        await grabbing;
        Assert.True(SelectionGrab.OwnsClipboard(desk.Board.Sequence)); // the putting back
        Assert.False(SelectionGrab.OwnsClipboard(desk.Board.Sequence + 1)); // the next copy is the person's again
        Assert.NotEqual(mine, desk.Board.Sequence);
    }

    private static nint Alloc(byte[] bytes)
    {
        var handle = GlobalAlloc(2, (nuint)Math.Max(1, bytes.Length));
        Marshal.Copy(bytes, 0, GlobalLock(handle), bytes.Length);
        GlobalUnlock(handle);
        return handle;
    }

    private static byte[] Read(nint handle)
    {
        var bytes = new byte[(int)GlobalSize(handle)];
        Marshal.Copy(GlobalLock(handle), bytes, 0, bytes.Length);
        GlobalUnlock(handle);
        return bytes;
    }

    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint handle);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint handle);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateEnhMetaFile(nint reference, string? file, nint bounds, string? description);
    [DllImport("gdi32.dll")] private static extern bool Rectangle(nint context, int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern nint CloseEnhMetaFile(nint context);
    [DllImport("gdi32.dll")] private static extern bool DeleteEnhMetaFile(nint metafile);
    [DllImport("gdi32.dll")] private static extern uint GetEnhMetaFileBits(nint metafile, uint size, byte[]? bits);

    [Theory]
    [InlineData("one\rtwo")]   // Word and Windows 11 Notepad between paragraphs
    [InlineData("one\vtwo")]   // Word's manual line break
    [InlineData("one\r\ntwo")]
    public async Task LineBreaksOfEveryKindReachTheProvider(string read)
    {
        var selection = await Grab(new FakeDesk { Automation = read });

        Assert.Equal("one\ntwo", selection.Text);
        Assert.Contains("\none\ntwo\n", Mars.Ask("Fix it.", selection.Text).Turns[0].Text);
    }

    /// <summary>Two characters of a line end become one: the text must still be known as cut, or a part of it would replace all of it.</summary>
    [Fact]
    public async Task ASelectionStaysKnownAsCutWhenItsLineEndsGetShorter()
    {
        var desk = new FakeDesk { App = board => Copy(board, string.Concat(Enumerable.Repeat("a\r\n", 7000))) };

        var selection = await Grab(desk);

        Assert.Equal((true, AskAi.MaxContextChars), (selection.Clipped, selection.Text.Length));
    }

    // "Replace selection": only when the person asks for it (the box), and never into a place where a paste could run something.

    [Fact]
    public async Task ReplacingPastesIntoTheWindowItWasReadFromAndPutsTheClipboardBack()
    {
        var desk = new FakeDesk { Window = 99, HeldPolls = 3 };
        desk.Board.Put(UnicodeText, Text("mine"));
        desk.Board.Put(Html, "<b>mine</b>"u8.ToArray());
        var before = desk.Board.Content();

        Assert.True(await SelectionGrab.PasteAsync(7, "  line one\nline two\n", 0x20, desk, Read("old words")));

        Assert.Equal((1, (nint)7, false), (desk.Pastes, desk.PastedInto, desk.KeyWasDownAtPaste));
        Assert.Contains((UnicodeText, Convert.ToHexString(Text("line one\r\nline two"))), desk.PasteSaw);
        // Kept out of clipboard histories and the cloud clipboard while it is there.
        foreach (var mark in new[] { Exclude, History, Cloud }) Assert.Contains(desk.PasteSaw, item => item.Item1 == mark);
        Assert.Equal(before, desk.Board.Content());
        Assert.True(SelectionGrab.OwnsClipboard(desk.Board.Sequence)); // Dockhaven's history leaves both changes alone
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task NothingIsPastedIntoATerminalAnElevatedWindowOrAWindowThatDoesNotComeToTheFront(bool elevated, bool terminal, bool stays)
    {
        var desk = new FakeDesk { Window = 99, Elevated = elevated, Terminal = terminal, Stays = stays };
        desk.Board.Put(UnicodeText, Text("mine"));
        var sequence = desk.Board.Sequence;

        Assert.False(await SelectionGrab.PasteAsync(7, "answer", 0x20, desk, Read("old words")));

        Assert.Equal((0, sequence), (desk.Pastes, desk.Board.Sequence));
    }

    [Fact]
    public async Task NothingIsPastedWithoutAWindowOrAnAnswerOrWhileAKeyStaysDown()
    {
        var desk = new FakeDesk { HeldPolls = 1000 };

        Assert.False(await SelectionGrab.PasteAsync(0, "answer", 0x20, desk, Read("old words")));
        Assert.False(await SelectionGrab.PasteAsync(7, "  \n", 0x20, desk, Read("old words")));
        Assert.False(await SelectionGrab.PasteAsync(7, "answer", 0x20, desk, Read("old words")));

        Assert.Equal(0, desk.Pastes);
    }

    /// <summary>The box stays open while the program behind it is used: another selection there must not be written over.</summary>
    [Theory]
    [InlineData("something else", false)]
    [InlineData("", true)] // a password box has the focus now
    public async Task NothingIsPastedOverAnotherSelectionThanTheOneThatWasRead(string now, bool password)
    {
        var desk = new FakeDesk { Window = 99, Automation = now, Password = password };
        desk.Board.Put(UnicodeText, Text("mine"));
        var sequence = desk.Board.Sequence;

        Assert.False(await SelectionGrab.PasteAsync(7, "answer", 0x20, desk, Read("old words")));

        Assert.Equal((0, sequence), (desk.Pastes, desk.Board.Sequence));
    }

    /// <summary>UI Automation gave the selection before and gives none now: the person has clicked elsewhere in the window, into a message field, say.</summary>
    [Fact]
    public async Task NothingIsPastedWhereUiAutomationSeesNoSelectionAnyMore()
    {
        var desk = new FakeDesk { Window = 99, Automation = "" };

        Assert.False(await SelectionGrab.PasteAsync(7, "answer", 0x20, desk, Read("old words", automated: true)));

        Assert.Equal(0, desk.Pastes);
    }

    /// <summary>The same words with other line ends or spaces around them are the same selection; with nothing to read, the paste goes on.</summary>
    [Theory]
    [InlineData("old\rwords\r\n")]
    [InlineData("")]
    public async Task TheSameSelectionIsReplaced(string now)
    {
        var desk = new FakeDesk { Window = 99, Automation = now };

        Assert.True(await SelectionGrab.PasteAsync(7, "answer", 0x20, desk, Read("old\nwords")));

        Assert.Equal((1, 1), (desk.Pastes, desk.AutomationReads));
    }

    // Release review: the clipboard can change under Mars' feet.

    /// <summary>Nothing is selected, and a password manager fills the clipboard during the wait: that is not the selection.</summary>
    [Fact]
    public async Task AnotherProgramsCopyIsNeitherTakenNorWrittenOver()
    {
        var desk = new FakeDesk { App = board => { Copy(board, "hunter2"); board.Owner = 1234; } };
        desk.Board.Put(UnicodeText, Text("mine"));

        Assert.Equal(SelectionStatus.Nothing, (await Grab(desk)).Status);

        Assert.Equal([(UnicodeText, Convert.ToHexString(Text("hunter2")))], desk.Board.Content());
    }

    [Theory]
    [InlineData(Exclude, 0)]
    [InlineData(History, 0)]
    [InlineData(Cloud, 0)]
    public async Task ACopyMarkedAsPrivateIsNotTaken(uint mark, byte value)
    {
        var desk = new FakeDesk { App = board => { Copy(board, "hunter2"); board.Put(mark, [value, 0, 0, 0]); } };
        desk.Board.Put(UnicodeText, Text("mine"));
        var before = desk.Board.Content();

        Assert.Equal(SelectionStatus.Nothing, (await Grab(desk)).Status);

        Assert.Equal(before, desk.Board.Content()); // it was the program's own copy, so it is put back
    }

    /// <summary>A marked copy that names no window may be anybody's: it is left where it is.</summary>
    [Fact]
    public async Task APrivateCopyWithoutAnOwnerIsNotTakenNorWrittenOver()
    {
        var desk = new FakeDesk { App = board => { Copy(board, "hunter2"); board.Put(History, [0, 0, 0, 0]); board.Owner = 0; } };
        desk.Board.Put(UnicodeText, Text("mine"));

        Assert.Equal(SelectionStatus.Nothing, (await Grab(desk)).Status);

        Assert.Contains((UnicodeText, Convert.ToHexString(Text("hunter2"))), desk.Board.Content());
    }

    /// <summary>A mark that says the copy may be kept, and a copy that names no window, are read as before.</summary>
    [Fact]
    public async Task AnAllowedCopyIsStillTaken()
    {
        var desk = new FakeDesk { App = board => { Copy(board, "x"); board.Put(History, [1, 0, 0, 0]); board.Owner = 0; } };
        Assert.Equal("x", (await Grab(desk)).Text);
    }

    [Fact]
    public async Task ACopyMadeWhileThePasteIsReadStaysOnTheClipboard()
    {
        var desk = new FakeDesk { Window = 99 };
        desk.Board.Put(UnicodeText, Text("mine"));
        desk.OnDelay = () => { if (desk.Pastes == 1) { Copy(desk.Board, "newer"); desk.Board.Owner = 1234; } };

        Assert.True(await SelectionGrab.PasteAsync(7, "answer", 0x20, desk, Read("old words")));

        Assert.Equal([(UnicodeText, Convert.ToHexString(Text("newer")))], desk.Board.Content());
    }

    /// <summary>Second check: a newer copy made as soon as the clipboard is let go of, before the clean-up, stays.</summary>
    [Fact]
    public async Task ACopyMadeRightAfterTheReadIsNotWrittenOver()
    {
        var desk = new FakeDesk();
        desk.Board.Put(UnicodeText, Text("mine"));
        desk.App = board =>
        {
            Copy(board, "x");
            board.Closed = () => { board.Closed = null; Copy(board, "newer"); board.Owner = 1234; };
        };

        await Grab(desk);

        Assert.Equal([(UnicodeText, Convert.ToHexString(Text("newer")))], desk.Board.Content());
    }

    [Fact]
    public async Task ACopyMadeRightAfterTheAnswerWasWrittenIsNeitherPastedNorWrittenOver()
    {
        var desk = new FakeDesk { Window = 99 };
        var board = desk.Board;
        board.Put(UnicodeText, Text("mine"));
        board.Closed = () =>
        {
            if (!board.Content().Contains((UnicodeText, Convert.ToHexString(Text("answer"))))) return;
            board.Closed = null;
            Copy(board, "newer");
            board.Owner = 1234;
        };

        Assert.False(await SelectionGrab.PasteAsync(7, "answer", 0x20, desk, Read("old words")));

        Assert.Equal(0, desk.Pastes);
        Assert.Equal([(UnicodeText, Convert.ToHexString(Text("newer")))], board.Content());
    }

    /// <summary>A copy without an owner is taken only when it is what the copy key brought first, not something written after that.</summary>
    [Fact]
    public async Task ALaterCopyWithoutAnOwnerIsNotTaken()
    {
        var desk = new FakeDesk { App = board => board.Clear() };
        desk.Board.Put(UnicodeText, Text("mine"));
        var waits = 0;
        var slow = new SlowDesk(desk, () => { if (++waits == 2) { Copy(desk.Board, "hunter2"); desk.Board.Owner = 0; } });

        Assert.Equal(SelectionStatus.Nothing, (await SelectionGrab.GrabAsync(0x20, slow)).Status);

        Assert.Equal([(UnicodeText, Convert.ToHexString(Text("hunter2")))], desk.Board.Content());
    }

    /// <summary>The clipboard is busy for a moment and another window comes to the front meanwhile: nothing is pasted there.</summary>
    [Fact]
    public async Task NothingIsPastedIntoAWindowThatCameToTheFrontMeanwhile()
    {
        var desk = new FakeDesk { Window = 99 };
        desk.Board.Put(UnicodeText, Text("mine"));
        var before = desk.Board.Content();
        desk.Board.Held = 3;
        desk.OnDelay = () => desk.Window = 8;

        Assert.False(await SelectionGrab.PasteAsync(7, "answer", 0x20, desk, Read("old words")));

        Assert.Equal(0, desk.Pastes);
        Assert.Equal(before, desk.Board.Content());
    }

    /// <summary>Busy all the time the written answer was to be read: the old content still goes back afterwards.</summary>
    [Fact]
    public async Task AClipboardBusyAfterTheWriteStillGetsTheOldContentBack()
    {
        var desk = new FakeDesk { Window = 99 };
        var board = desk.Board;
        board.Put(UnicodeText, Text("mine"));
        var before = board.Content();
        board.Closed = () =>
        {
            if (!board.Content().Contains((UnicodeText, Convert.ToHexString(Text("answer"))))) return;
            board.Closed = null;
            board.Held = 51; // every try of the read after the write
        };

        Assert.False(await SelectionGrab.PasteAsync(7, "answer", 0x20, desk, Read("old words")));

        Assert.Equal(0, desk.Pastes);
        Assert.Equal(before, board.Content());
    }

    [Fact]
    public async Task NothingIsPastedOnceTheBoxIsClosed()
    {
        using var closed = new CancellationTokenSource();
        var desk = new FakeDesk { Window = 99 };
        desk.Board.Put(UnicodeText, Text("mine"));
        var before = desk.Board.Content();
        desk.Board.Held = 3;
        desk.OnDelay = closed.Cancel;

        Assert.False(await SelectionGrab.PasteAsync(7, "answer", 0x20, desk, Read("old words"), closed.Token));

        Assert.Equal(0, desk.Pastes);
        Assert.Equal(before, desk.Board.Content());
    }

    /// <summary>Which program a clipboard owner belongs to. Windows of the test's own, never shown, and the desktop's.</summary>
    [Fact]
    public void AnOwnerBelongsToAWindowOfTheSameProcessOnly() => Sta.Run(() =>
    {
        using var first = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("first") { ParentWindow = -3 });
        using var second = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("second") { WindowStyle = 0 });
        using var desk = new WindowsSelectionDesk();

        Assert.True(desk.BelongsTo(first.Handle, second.Handle));
        Assert.False(desk.BelongsTo(GetDesktopWindow(), second.Handle));
        Assert.False(desk.BelongsTo(first.Handle, 0));
    });

    [DllImport("user32.dll")] private static extern nint GetDesktopWindow();
}
