using System.Runtime.InteropServices;
using System.Text;
using Dockhaven.Services.Ai;

namespace Dockhaven.Services;

internal enum SelectionStatus { Text, Nothing, Elevated, Password, Busy }

/// <summary>What was found. Clipped: only the start of a long selection is here, so it must not be replaced by an answer.</summary>
internal sealed record Selection(SelectionStatus Status, string Text = "", bool Clipped = false, bool Automated = false);

/// <summary>The part of the Windows clipboard that is used, so a test can stand in for it.</summary>
internal interface IClipboardApi
{
    uint Sequence { get; }
    /// <summary>The window that put the content there; 0 when none is named.</summary>
    nint Owner { get; }
    bool Open();
    void Close();
    IReadOnlyList<uint> Formats();
    string Name(uint format);
    nint Get(uint format);
    uint Register(string name);
    bool Empty();
    bool Set(uint format, nint handle);
}

/// <summary>Everything reading a selection touches on this PC.</summary>
internal interface ISelectionDesk : IDisposable
{
    nint ForegroundWindow();
    bool IsElevated(nint window);
    bool IsTerminal(nint window);
    /// <summary>True when <paramref name="owner"/> is a window of the program that shows <paramref name="window"/>.</summary>
    bool BelongsTo(nint owner, nint window);
    Task<(string Text, bool Password)> ReadByAutomationAsync();
    bool IsKeyDown(int key);
    bool SendCopy();
    void Activate(nint window);
    bool SendPaste();
    IClipboardApi Clipboard { get; }
    Task DelayAsync(int milliseconds);
}

/// <summary>
/// The text selected in the program in front. UI Automation is asked first and leaves the clipboard alone. Only when it gives
/// nothing is Ctrl+C sent; the clipboard is saved before and put back after. The text is never logged and never kept.
/// </summary>
internal static class SelectionGrab
{
    private static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C]; // Shift, Ctrl, Alt, both Windows keys
    private static readonly Selection Nothing = new(SelectionStatus.Nothing);
    /// <summary>How much is read: twice the limit, for a CR LF becomes one character and a cut text must still be known as cut.</summary>
    internal const int ReadChars = AskAi.MaxContextChars * 2 + 2;
    private static bool _busy, _copying;
    private static uint _putBack;

    /// <summary>True for a clipboard change made here, the program's copy or the putting back: the clipboard history leaves it out.</summary>
    internal static bool OwnsClipboard(uint sequence) => _copying || sequence != 0 && sequence == _putBack;

    /// <summary>Call on the window thread. <paramref name="triggerKey"/> is the hotkey's own key: Ctrl+C waits until it is up.</summary>
    internal static async Task<Selection> GrabAsync(int triggerKey, ISelectionDesk desk)
    {
        if (_busy) return new(SelectionStatus.Busy); // a second grab would save the first one's copy as the clipboard
        _busy = true;
        try
        {
            var window = desk.ForegroundWindow();
            // Windows drops keys sent into a window with more rights, without an error.
            if (desk.IsElevated(window)) return new(SelectionStatus.Elevated);
            var (text, password) = await desk.ReadByAutomationAsync();
            if (password) return new(SelectionStatus.Password);
            if (!string.IsNullOrWhiteSpace(text)) return Cut(text) with { Automated = true };
            // In a terminal, Ctrl+C with nothing selected stops the program that runs there.
            return desk.IsTerminal(window) ? Nothing : await CopyAsync(window, triggerKey, desk);
        }
        finally { _busy = false; }
    }

    private static async Task<Selection> CopyAsync(nint window, int triggerKey, ISelectionDesk desk)
    {
        // With the hotkey still down the program would get Ctrl+Alt+C, or worse.
        int[] keys = [.. Modifiers, triggerKey];
        if (!await UntilAsync(desk, 100, () => !keys.Any(desk.IsKeyDown)) || desk.ForegroundWindow() != window) return Nothing;

        var clipboard = desk.Clipboard;
        List<ClipboardCopy.Item>? saved = null;
        if (!await UntilAsync(desk, 10, () => (saved = ClipboardCopy.Save(clipboard)) is not null)) return Nothing; // what cannot be saved is not written over

        var before = clipboard.Sequence;
        uint? ours = null; // the number of the program's own copy: only that one is written over with what was saved
        uint? first = null; // the number of what the copy key brought first
        _copying = true;
        try
        {
            // An unchanged number means the program copied nothing: nothing is selected.
            if (!desk.SendCopy() || !await UntilAsync(desk, 50, () => clipboard.Sequence != before)) return Nothing;
            string? copied = null;
            for (var i = 0; i < 25 && copied is null; i++)
            {
                // A program may write in several steps: read once the number holds still.
                var seen = clipboard.Sequence;
                await desk.DelayAsync(30);
                if (clipboard.Sequence != seen || ClipboardCopy.Read(clipboard, ReadChars) is not { } held) continue;
                first ??= held.Number;
                // Something else may have filled the clipboard during the wait, a password manager for one.
                if (held.Owner != 0 && !desk.BelongsTo(held.Owner, window)) return Nothing;
                // A copy that names no window is taken only when it is what the copy key brought first and carries no private
                // mark (many programs open the clipboard without a window); any other may be anybody's and is left there.
                if (held.Owner == 0 && (held.Private || held.Number != first)) return Nothing;
                ours = held.Number;
                if (held.Private) return Nothing; // never read on: its text is not to leave this PC
                copied = held.Text;
            }
            return string.IsNullOrWhiteSpace(copied) ? Nothing : Cut(copied);
        }
        finally
        {
            if (ours is { } number) await PutBackAsync(desk, saved!, number);
            _copying = false;
        }
    }

    /// <summary>
    /// Puts the saved clipboard back, as long as it still has the number of what Mars saw or wrote there: a newer copy of the
    /// person or of another program stays.
    /// </summary>
    private static async Task PutBackAsync(ISelectionDesk desk, List<ClipboardCopy.Item> saved, uint number)
    {
        var clipboard = desk.Clipboard;
        Func<bool> still = () => clipboard.Sequence == number;
        var back = false;
        await UntilAsync(desk, 50, () => !still() || (back = ClipboardCopy.Restore(clipboard, saved, still)));
        if (back) _putBack = clipboard.Sequence;
    }

    /// <summary>
    /// "Replace selection", only ever when the person asked for it: brings <paramref name="window"/> back, pastes
    /// <paramref name="text"/> over what is selected there and puts the clipboard back. False when nothing was pasted, also when
    /// something else than <paramref name="read"/>, or nothing any more, is selected there now.
    /// Call on the window thread. <paramref name="triggerKey"/> is the key of the shortcut that asked, or 0 for a click.
    /// <paramref name="token"/> is the box's: once it is closed nothing is pasted any more.
    /// </summary>
    internal static async Task<bool> PasteAsync(nint window, string text, int triggerKey, ISelectionDesk desk, Selection read, CancellationToken token = default)
    {
        text = text.Trim().ReplaceLineEndings("\r\n");
        if (_busy || window == 0 || text.Length == 0) return false;
        _busy = true;
        try
        {
            // In a terminal every line of a paste can run as a command.
            if (desk.IsElevated(window) || desk.IsTerminal(window)) return false;
            // With the shortcut still down the program would get Ctrl+Alt+V.
            int[] keys = [.. Modifiers, triggerKey];
            if (!await UntilAsync(desk, 100, () => !keys.Any(desk.IsKeyDown)) || token.IsCancellationRequested) return false;
            desk.Activate(window);
            if (!await UntilAsync(desk, 25, () => desk.ForegroundWindow() == window)) return false;
            // The box stays open while the program is used. Refused when another text is selected, or when UI Automation gave
            // the text before and gives none now. A program that never gives any is taken at the person's word.
            var (now, password) = await desk.ReadByAutomationAsync();
            if (password || (string.IsNullOrWhiteSpace(now) ? read.Automated : Words(now) != Words(read.Text)) || desk.ForegroundWindow() != window) return false;

            var clipboard = desk.Clipboard;
            List<ClipboardCopy.Item>? saved = null;
            if (!await UntilAsync(desk, 10, () => (saved = ClipboardCopy.Save(clipboard)) is not null)) return false;
            uint? mine = null; // the number of what was written here: only that is written over with what was saved
            nint? writer = null;
            _copying = true;
            try
            {
                var written = ClipboardCopy.Restore(clipboard, ClipboardCopy.Unlisted(clipboard, text), wrote: () => writer = clipboard.Owner);
                // Closing after a write counts the number on (Windows adds the formats it makes itself), so it is read in a second
                // opening, where the owner shows that nothing newer has come meanwhile.
                ClipboardCopy.Held? held = null;
                if (writer is not null && await UntilAsync(desk, 50, () => (held = ClipboardCopy.Read(clipboard, 0)) is not null)
                    && held!.Value.Owner == writer)
                    mine = held.Value.Number;
                // A busy clipboard is waited for, and meanwhile the box can be closed and another window can come to the front.
                if (!written || mine is null || token.IsCancellationRequested || desk.ForegroundWindow() != window || !desk.SendPaste()) return false;
                await desk.DelayAsync(500); // the program reads the clipboard when it gets to the keys
                return true;
            }
            finally
            {
                // The clipboard stayed busy after the write: one more wait, so that the old content is not lost with it.
                ClipboardCopy.Held? late = null;
                if (mine is null && writer is not null && await UntilAsync(desk, 50, () => (late = ClipboardCopy.Read(clipboard, 0)) is not null)
                    && late!.Value.Owner == writer)
                    mine = late.Value.Number;
                if (mine is { } number) await PutBackAsync(desk, saved!, number);
                _copying = false;
            }
        }
        finally { _busy = false; }
    }

    /// <summary>Without its spaces and line ends, which UI Automation and the clipboard write differently.</summary>
    private static string Words(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    internal static Selection Cut(string text)
    {
        text = AskAi.Lines(text);
        var most = AskAi.MaxContextChars;
        if (text.Length <= most) return new(SelectionStatus.Text, text);
        if (char.IsHighSurrogate(text[most - 1])) most--;
        return new(SelectionStatus.Text, text[..most], true);
    }

    /// <summary>Tries now and then every 20 ms, <paramref name="tries"/> times more.</summary>
    private static async Task<bool> UntilAsync(ISelectionDesk desk, int tries, Func<bool> done)
    {
        for (var i = 0; ; i++)
        {
            if (done()) return true;
            if (i == tries) return false;
            await desk.DelayAsync(20);
        }
    }
}

/// <summary>
/// Saves and puts back every format of the clipboard that is a block of memory, and the drawing format. The two marks that keep
/// private items out of clipboard histories go back first: when one cannot be set, nothing private is left without it.
/// </summary>
internal static class ClipboardCopy
{
    internal readonly record struct Item(uint Format, byte[] Bytes, bool Mark);

    private const uint Bitmap = 2, MetafilePicture = 3, Palette = 9, UnicodeText = 13, EnhancedMetafile = 14;
    private static readonly string[] Marks = ["ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard"];

    /// <summary>Null when the clipboard cannot be opened.</summary>
    internal static List<Item>? Save(IClipboardApi clipboard)
    {
        if (!clipboard.Open()) return null;
        try
        {
            var saved = new List<Item>();
            foreach (var format in clipboard.Formats())
            {
                // Not memory blocks: Windows makes the bitmap and the old metafile again from their newer forms; the owner,
                // private and GDI ranges hold handles only the program that put them there understands.
                if (format is Bitmap or MetafilePicture or Palette or (>= 0x80 and <= 0x8F) or (>= 0x200 and <= 0x3FF)) continue;
                var name = format >= 0xC000 ? clipboard.Name(format) : "";
                // OLE's own bookkeeping names a window of the program that copied; put back it would point nowhere.
                if (name is "DataObject" or "Ole Private Data") continue;
                var mark = Marks.Contains(name);
                var handle = clipboard.Get(format);
                var bytes = format == EnhancedMetafile ? Drawing(handle) : Memory(handle, Array.MaxLength);
                if (bytes is null && mark) bytes = new byte[4]; // a mark that cannot be read means "keep it out": zero
                if (bytes is not null) saved.Add(new(format, bytes, mark));
            }
            return saved;
        }
        finally { clipboard.Close(); }
    }

    /// <summary>A text with the marks that keep it out of clipboard histories and the cloud clipboard (each of them zero).</summary>
    internal static List<Item> Unlisted(IClipboardApi clipboard, string text) =>
        [new(UnicodeText, Encoding.Unicode.GetBytes(text + "\0"), false), .. Marks.Select(name => new Item(clipboard.Register(name), new byte[4], true))];

    /// <summary>
    /// With <paramref name="still"/> nothing is touched once it says no. <paramref name="wrote"/> runs after the clipboard was
    /// emptied and written. Both are asked while the clipboard is held.
    /// </summary>
    internal static bool Restore(IClipboardApi clipboard, List<Item> saved, Func<bool>? still = null, Action? wrote = null)
    {
        if (!clipboard.Open()) return false;
        try
        {
            if (still?.Invoke() == false || !clipboard.Empty()) return false;
            try
            {
                foreach (var item in saved.OrderByDescending(s => s.Mark))
                {
                    var drawing = item.Format == EnhancedMetafile;
                    var handle = drawing ? SetEnhMetaFileBits((uint)item.Bytes.Length, item.Bytes) : Alloc(item.Bytes);
                    if (handle != 0 && clipboard.Set(item.Format, handle)) continue; // the clipboard owns the handle now
                    if (handle != 0) { if (drawing) DeleteEnhMetaFile(handle); else GlobalFree(handle); }
                    if (!item.Mark) continue;
                    clipboard.Empty();
                    return false;
                }
                return true;
            }
            finally { wrote?.Invoke(); }
        }
        finally { clipboard.Close(); }
    }

    /// <summary>What a copy is: who put it there, whether it is marked as private, its text, and the clipboard's number then.</summary>
    internal readonly record struct Held(nint Owner, bool Private, string? Text, uint Number);

    /// <summary>The copy, with at most <paramref name="most"/> characters of its text; null when the clipboard cannot be opened.</summary>
    internal static Held? Read(IClipboardApi clipboard, int most)
    {
        if (!clipboard.Open()) return null;
        try
        {
            var secret = clipboard.Formats().Where(f => f >= 0xC000).Any(f => KeepsOut(clipboard, f));
            var text = !secret && Memory(clipboard.Get(UnicodeText), most * 2) is { } bytes ? Encoding.Unicode.GetString(bytes).Split('\0')[0] : null;
            return new(clipboard.Owner, secret, text, clipboard.Sequence); // the number of this content: nothing changes it while held
        }
        finally { clipboard.Close(); }
    }

    /// <summary>
    /// The first mark counts by being there. The other two hold a number and only 1 allows the copy; one that cannot be read
    /// counts as private.
    /// </summary>
    private static bool KeepsOut(IClipboardApi clipboard, uint format)
    {
        var mark = Array.IndexOf(Marks, clipboard.Name(format));
        return mark == 0 || mark > 0 && (Memory(clipboard.Get(format), 4) is not [1, 0, 0, 0]);
    }

    private static byte[]? Memory(nint handle, int most)
    {
        if (handle == 0) return null;
        var size = (ulong)GlobalSize(handle);
        var at = GlobalLock(handle);
        if (at == 0) return null;
        try
        {
            var bytes = new byte[(int)Math.Min(size, (ulong)most)];
            Marshal.Copy(at, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { GlobalUnlock(handle); }
    }

    private static nint Alloc(byte[] bytes)
    {
        const uint Moveable = 2; // the clipboard takes moveable memory only
        var handle = GlobalAlloc(Moveable, (nuint)Math.Max(1, bytes.Length));
        if (handle == 0) return 0;
        var at = GlobalLock(handle);
        if (at == 0) { GlobalFree(handle); return 0; }
        Marshal.Copy(bytes, 0, at, bytes.Length);
        GlobalUnlock(handle);
        return handle;
    }

    private static byte[]? Drawing(nint metafile)
    {
        var size = metafile == 0 ? 0 : GetEnhMetaFileBits(metafile, 0, null);
        if (size == 0) return null;
        var bytes = new byte[size];
        return GetEnhMetaFileBits(metafile, size, bytes) == size ? bytes : null;
    }

    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint handle);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint handle);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint handle);
    [DllImport("gdi32.dll")] private static extern uint GetEnhMetaFileBits(nint metafile, uint size, byte[]? bits);
    [DllImport("gdi32.dll")] private static extern nint SetEnhMetaFileBits(uint size, byte[] bits);
    [DllImport("gdi32.dll")] private static extern bool DeleteEnhMetaFile(nint metafile);
}
