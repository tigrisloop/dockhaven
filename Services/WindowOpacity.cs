using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>Why an app did not take the look its rule asks for.</summary>
internal enum LookRefusal { OwnDrawing, Layered, Administrator, Refused, Place }

internal interface IWindowLooks
{
    /// <summary>Null when the window is gone.</summary>
    WindowId? Identify(nint window);
    WindowTraits Traits(nint window);
    /// <summary>The window has its own see-through setting.</summary>
    bool Layered(nint window);
    /// <summary>The window's class keeps a drawing context of its own; Windows cannot make such a window see-through.</summary>
    bool OwnDrawing(nint window);
    bool Topmost(nint window);
    /// <summary>
    /// The change waits for the window's program, so it ends when that program has taken it. The answer says whether the window
    /// has it then. The caller does not wait.
    /// </summary>
    Task<bool> SetAlpha(nint window, byte alpha);
    /// <summary>As for <see cref="SetAlpha"/>.</summary>
    Task<bool> Opaque(nint window);
    bool SetTopmost(nint window, bool on);
}

/// <summary>
/// The look a per-app rule gives the windows of an app: opacity and always on top. What Dockhaven changed is written into a
/// journal in the data folder before the change, and is taken back when the rule is cleared, on exit, at the next start after a
/// crash, and by Dockhaven Recovery (Recovery/Recovery.cs reads the same file). A window that was see-through or on top by
/// itself is never touched, so there is nothing else to remember about it. Use it on the interface thread.
/// </summary>
internal sealed class WindowOpacity
{
    internal const string JournalName = "window-looks.txt";

    /// <summary>A window never gets less visible than this, in percent: it must stay findable and clickable.</summary>
    internal const int Least = 30;
    /// <summary>How long the process stays at most, on exit, for programs that have not taken their change.</summary>
    private const int Patience = 1500;
    /// <summary>For this long after that a line can still leave the journal: a dock that is started again is not at it yet.</summary>
    private const int Quick = 500;
    /// <summary>How long a program has to do what was posted to it, before it is looked at once more.</summary>
    private static readonly TimeSpan LookAfter = TimeSpan.FromMilliseconds(500);

    [Flags] private enum Changed { None = 0, Layered = 1, Topmost = 2 }
    private sealed record Look(WindowId Id, Changed Changed);
    /// <summary>What was asked of a window last: it is asked again only when this changes.</summary>
    private sealed record Asked(WindowId Id, string? Key, int Opacity, bool OnTop, bool Placed);

    /// <summary>A change of a window's see-through setting that its program has not taken yet. 0 percent is "opaque again".</summary>
    private sealed class Pending(WindowId id, string? key, int percent, bool added, Task<bool> write)
    {
        internal WindowId Id => id;
        internal string? Key => key;
        internal int Percent => percent;
        /// <summary>This change made the line in the journal, so a refusal takes the line away again.</summary>
        internal bool Added => added;
        internal Task<bool> Write => write;
        /// <summary>What the rules said last about the window: looked at again when the change ends.</summary>
        internal (string? Key, AppWindowRule? Rule) Due;
    }

    private static WindowOpacity? _shared;
    internal static WindowOpacity Shared => _shared ??= new(new NativeLooks(), Path.Combine(DataFolder.Root, JournalName));
    /// <summary>On exit. A run that never gave a window a look (a second copy) leaves the journal alone.</summary>
    internal static void PutBackOnExit(bool sessionEnds)
    {
        if (sessionEnds || _shared is not { } looks) return;
        looks.PutBackAll();
        looks.SeeOut();
    }
    /// <summary>A change of the window's style is still on its way, and would write over what is done to the window now.</summary>
    internal static bool Writing(nint window) => _shared?._writing.ContainsKey(window) == true;
    /// <summary>An effect that had made a window invisible has given it back.</summary>
    internal static void Shown(nint window) => _shared?.Again(window);
    /// <summary>The opacity Dockhaven gave the window, or null when it did not make it see-through.</summary>
    internal static byte? AlphaOf(nint window) => _shared?.Alpha(window);

    private readonly IWindowLooks _windows;
    private readonly string _journal;
    private readonly Func<TimeSpan, Action, IDisposable> _later;
    /// <summary>Puts the end of a change on the interface thread.</summary>
    private readonly Action<Action> _post;
    /// <summary>One change at a time for a window, which keeps their order.</summary>
    private readonly Dictionary<long, Pending> _writing = [];
    /// <summary>Set while the window of an ended change is looked at again: what that change did.</summary>
    private (long Window, int Percent, bool Done)? _answered;
    private readonly Dictionary<long, Look> _looks = [];
    private readonly Dictionary<long, Asked> _asked = [];
    private readonly Dictionary<long, byte> _alphas = [];
    /// <summary>Windows an effect was animating when their rule was due.</summary>
    private readonly Dictionary<long, (string? Key, AppWindowRule? Rule)> _animating = [];
    private readonly Dictionary<string, LookRefusal> _refusals = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Requests for on top, or not, that a window has not been seen to take yet.</summary>
    private readonly Dictionary<long, (WindowId Id, string? Key, bool On, bool Late)> _unseen = [];
    private IDisposable? _look;

    internal WindowOpacity(IWindowLooks windows, string journal, Func<TimeSpan, Action, IDisposable>? later = null,
        Action<Action>? post = null)
    {
        (_windows, _journal, _later) = (windows, journal, later ?? WindowSlideBack.OnceAfter);
        _post = post ?? (action => System.Windows.Application.Current?.Dispatcher.BeginInvoke(action));
        Load();
    }

    internal event Action? RefusalsChanged;

    internal LookRefusal? Refusal(string key) => _refusals.TryGetValue(key, out var why) ? why : null;

    internal byte? Alpha(nint window) => _alphas.TryGetValue(window, out var alpha) ? alpha : null;

    /// <summary>Gives the open windows what their rules say, and takes back what no rule says any more.</summary>
    internal void Sync(IReadOnlyDictionary<string, AppWindowRule> rules, IReadOnlyList<TrackedWindow> windows)
    {
        foreach (var (key, why) in _refusals.ToArray())
        {
            var rule = rules.GetValueOrDefault(key);
            if (rule is null || !Wants(rule) || why is LookRefusal.Layered or LookRefusal.OwnDrawing && rule.Opacity == 0
                || why == LookRefusal.Refused && rule.Opacity == 0 && !rule.OnTop || why == LookRefusal.Place && rule.Position is null)
                Note(key, null);
        }
        // A window an effect still hides gets what the rules say when it is shown, not what they said when it was hidden.
        foreach (var (window, due) in _animating.ToArray())
            _animating[window] = (due.Key, due.Key is null ? null : rules.GetValueOrDefault(due.Key));
        if (_looks.Count == 0 && _asked.Count == 0 && !rules.Values.Any(Wants)) return;

        var listed = new HashSet<long>();
        foreach (var window in windows)
        {
            listed.Add(window.Handle);
            var key = AppRules.FindKey(rules, window);
            Apply(window.Handle, key, key is null ? null : rules[key]);
        }
        // Windows that are not on the list now (in the notification area, on another desktop) keep the rule they were given.
        foreach (var handle in _asked.Keys.Union(_looks.Keys).Where(handle => !listed.Contains(handle)).ToArray())
        {
            var key = _writing.TryGetValue(handle, out var change) ? change.Due.Key : _asked.GetValueOrDefault(handle)?.Key;
            Apply((nint)handle, key, key is null ? null : rules.GetValueOrDefault(key));
        }
    }

    internal void Again(nint window)
    {
        if (_animating.Remove(window, out var due)) Apply(window, due.Key, due.Rule);
    }

    private static bool Wants(AppWindowRule rule) => rule.Opacity > 0 || rule.OnTop || rule.Position is not null;

    private void Apply(nint window, string? key, AppWindowRule? rule)
    {
        if (_windows.Identify(window) is not { } id) { Drop(window); return; }
        if (_looks.TryGetValue(window, out var look) && look.Id != id) { Drop(window); look = null; }
        var (opacity, onTop, placed) = rule is null ? (0, false, false) : (rule.Opacity, rule.OnTop, rule.Position is not null);
        var want = new Asked(id, key, opacity, onTop, placed);
        // A change on its way: when it ends, the window is looked at again with what the rules say now.
        if (_writing.TryGetValue(window, out var change)) change.Due = (key, rule);
        else if (_asked.GetValueOrDefault(window) == want) return;
        if (look is null && (rule is null || !Wants(rule))) { _asked.Remove(window); return; }

        var traits = _windows.Traits(window);
        if (traits.HasFlag(WindowTraits.Own)) return;
        // Asked first: Windows lets nothing through to an elevated program, so it also looks as if it did not answer.
        if (traits.HasFlag(WindowTraits.Elevated))
        {
            if (rule is not null && Wants(rule)) Note(key!, LookRefusal.Administrator);
            _asked[window] = want;
            return;
        }
        // Later, at the next change of the window list: a stuck program, a game or video that fills the screen.
        if (traits.HasFlag(WindowTraits.Hung) || (opacity > 0 || onTop) && traits.HasFlag(WindowTraits.FullScreen)) return;
        // The open effect hides a new window just as its rule is due, and no window event follows.
        if (GenieAnimator.Hides(window)) { _animating[window] = (key, rule); return; }
        var done = SetOpacity(window, id, key, opacity);
        if (_writing.TryGetValue(window, out change)) change.Due = (key, rule);
        if (SetOnTop(window, id, key, onTop) && done) _asked[window] = want;
    }

    /// <summary>False when it is to be tried again, also while the window's program has not taken the change.</summary>
    private bool SetOpacity(nint window, WindowId id, string? key, int percent)
    {
        if (_writing.ContainsKey(window)) return false;
        if (_answered is { } answer && answer.Window == window && answer.Percent == percent) return answer.Done;
        var ours = Has(window, Changed.Layered);
        if (percent == 0) return !ours || Write(window, new(id, key, 0, false, _windows.Opaque(window)));
        if (!ours)
        {
            if (_windows.Layered(window)) { Note(key!, LookRefusal.Layered); return true; }
            if (_windows.OwnDrawing(window)) { Note(key!, LookRefusal.OwnDrawing); return true; }
            if (!Mark(window, id, Changed.Layered, true)) return false;
        }
        return Write(window, new(id, key, percent, !ours, _windows.SetAlpha(window, AlphaFor(percent))));
    }

    private static byte AlphaFor(int percent) => (byte)Math.Ceiling(percent * 255 / 100.0);

    /// <summary>Takes the change at once when it has ended, else when it does. False while it has not.</summary>
    private bool Write(nint window, Pending change)
    {
        if (change.Write.IsCompleted) return Take(window, change);
        _writing[window] = change;
        change.Write.ContinueWith(_ => _post(() => Ended(window, change)), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return false;
    }

    /// <summary>What an ended change did, into the journal and the notes. False when it is to be tried again.</summary>
    private bool Take(nint window, Pending change)
    {
        var took = change.Write.IsCompletedSuccessfully && change.Write.Result;
        if (change.Percent == 0)
        {
            if (!took) return false; // the line stays
            _alphas.Remove(window);
            return Mark(window, change.Id, Changed.Layered, false);
        }
        if (took) _alphas[window] = AlphaFor(change.Percent);
        else
        {
            if (change.Added) Mark(window, change.Id, Changed.Layered, false);
            Note(change.Key!, LookRefusal.Refused);
        }
        return true;
    }

    /// <summary>The program has taken a change it was slow with, or refused it.</summary>
    private void Ended(nint window, Pending change)
    {
        // Not there any more: the window is closed, or the dock is exiting.
        if (!_writing.TryGetValue(window, out var now) || now != change) return;
        _writing.Remove(window);
        if (_windows.Identify(window) != change.Id) { Drop(window); return; }
        var done = Take(window, change);
        // The rules may say something else by now.
        _asked.Remove(window);
        _answered = (window, change.Percent, done);
        Apply(window, change.Due.Key, change.Due.Rule);
        _answered = null;
    }

    private bool SetOnTop(nint window, WindowId id, string? key, bool on)
    {
        var ours = Has(window, Changed.Topmost);
        if (!on) return !ours || TakeOffTheTop(window, id, key);
        // A request still on its way can undo what the window looks like now, so this one is posted after it.
        if (!_unseen.ContainsKey(window) && (ours || _windows.Topmost(window))) return true;
        if (!ours && !Mark(window, id, Changed.Topmost, true)) return false;
        if (_windows.SetTopmost(window, true)) Expect(window, id, key, true);
        else
        {
            _unseen.Remove(window);
            if (!ours) Mark(window, id, Changed.Topmost, false);
            Note(key!, LookRefusal.Refused);
        }
        return true;
    }

    /// <summary>Asks for the removal; the line goes once the window is seen off the top. False when it could not be asked.</summary>
    private bool TakeOffTheTop(nint window, WindowId id, string? key)
    {
        // A window that reads on has taken the request for on top before this one; one that reads off may have it still to come.
        if (_unseen.ContainsKey(window) && _windows.Topmost(window)) _unseen.Remove(window);
        // Posted before the line may be dropped, also when the window reads off: an earlier request can still be on its way.
        if (!_windows.SetTopmost(window, false)) return false;
        if (OffTheTop(window)) return Mark(window, id, Changed.Topmost, false);
        Expect(window, id, key, false); // only posted: seen off the top a while later, at the latest at the next start
        return true;
    }

    /// <summary>Not on top, and no request on its way that could change that.</summary>
    private bool OffTheTop(nint window) => !_unseen.ContainsKey(window) && !_windows.Topmost(window);

    /// <summary>
    /// The request is only posted, and a program may not do it. What the window says counts after one short look, not at once:
    /// the setting goes or comes for a moment also while a program that does not take it answers the change.
    /// </summary>
    private void Expect(nint window, WindowId id, string? key, bool on)
    {
        // A removal posted while a request for on top may still be on its way.
        var late = !on && _unseen.TryGetValue(window, out var before) && before.Id == id && (before.On || before.Late);
        _unseen[window] = (id, key, on, late);
        _look?.Dispose(); // one look, a while after the last request
        _look = _later(LookAfter, LookAgain);
    }

    private void LookAgain()
    {
        _look = null;
        foreach (var (handle, (id, key, on, late)) in _unseen.ToArray())
        {
            var window = (nint)handle;
            var same = _windows.Identify(window) == id;
            // Off is also how the window reads before either of the two requests has arrived, so the removal is not confirmed:
            // the line stays, and a later exit, start or Recovery takes it back.
            if (late && same) continue;
            var taken = same && _windows.Topmost(window) == on;
            // A request for on top that was not taken may still be: it stays on its way, and what takes it back is posted after it.
            if (!same || taken || !on) _unseen.Remove(handle);
            if (!same) continue;
            if (taken)
            {
                if (!on) Mark(window, id, Changed.Topmost, false);
            }
            // Not done: the journal keeps the line, so that a later exit, start or Recovery takes it back all the same.
            else if (on && key is not null && (_windows.Traits(window) & WindowTraits.Hung) == 0) Note(key, LookRefusal.Refused);
        }
    }

    /// <summary>
    /// Everything Dockhaven changed goes back: on exit, and at the next start after a crash. No program is waited for: a line
    /// stays until its window is seen to have gone back.
    /// </summary>
    internal void PutBackAll()
    {
        _asked.Clear();
        foreach (var change in _writing.Values) change.Due = default; // what is on its way is taken back when it ends
        foreach (var (handle, look) in _looks.ToArray())
        {
            var window = (nint)handle;
            if (_windows.Identify(window) != look.Id) { Drop(window); continue; }
            if ((_windows.Traits(window) & (WindowTraits.Hung | WindowTraits.Elevated)) != 0) continue;
            if (look.Changed.HasFlag(Changed.Layered)) SetOpacity(window, look.Id, null, 0);
            if (look.Changed.HasFlag(Changed.Topmost)) TakeOffTheTop(window, look.Id, null);
        }
    }

    /// <summary>
    /// On exit, after <see cref="PutBackAll"/>. The window thread is done and waits for nothing; a thread of its own keeps the
    /// process for a short while, so that a program that is only slow gets its window back; a change to see-through that was
    /// on its way is taken back once it has landed. What ended well at once leaves the journal, the rest stays for the next
    /// start or Recovery. Null when nothing is on its way.
    /// </summary>
    internal Thread? SeeOut()
    {
        var left = _writing.ToArray();
        if (left.Length == 0) return null;
        _writing.Clear(); // what is posted from now on finds nothing: only the new thread is at the journal
        var thread = new Thread(() =>
        {
            var back = left.Select(pair => (Window: (nint)pair.Key, pair.Value.Id, Opaque: pair.Value.Percent == 0 ? pair.Value.Write
                : pair.Value.Write.ContinueWith(_ => _windows.Opaque((nint)pair.Key), TaskScheduler.Default).Unwrap())).ToArray();
            var all = Task.WhenAll(back.Select(change => change.Opaque));
            all.Wait(Quick);
            foreach (var (window, id, opaque) in back)
                if (opaque.IsCompletedSuccessfully && opaque.Result) Mark(window, id, Changed.Layered, false);
            all.Wait(Patience - Quick);
        }) { Name = "Dockhaven window looks at exit" }; // a foreground thread: the process waits for it
        thread.Start();
        return thread;
    }

    private bool Has(nint window, Changed what) => _looks.TryGetValue(window, out var look) && (look.Changed & what) != 0;

    /// <summary>Writes the journal. False when it cannot be written: then nothing may be changed.</summary>
    private bool Mark(nint window, WindowId id, Changed what, bool on)
    {
        _looks.TryGetValue(window, out var old);
        var changed = old?.Changed ?? Changed.None;
        changed = on ? changed | what : changed & ~what;
        if (changed == Changed.None) _looks.Remove(window);
        else _looks[window] = new(id, changed);
        if (Save()) return true;
        if (!on) return true; // it is back already; a line too many only makes it put back twice
        if (old is null) _looks.Remove(window); else _looks[window] = old;
        return false;
    }

    private void Drop(nint window)
    {
        _animating.Remove(window);
        _asked.Remove(window);
        _alphas.Remove(window);
        _unseen.Remove(window);
        _writing.Remove(window);
        if (_looks.Remove(window)) Save();
    }

    /// <summary>What the list of rules says about an app; null takes it away.</summary>
    internal void Note(string key, LookRefusal? why)
    {
        if (Refusal(key) == why) return;
        if (why is { } reason) _refusals[key] = reason;
        else _refusals.Remove(key);
        RefusalsChanged?.Invoke();
    }

    // One line per window: handle, program start, what was changed (1 see-through, 2 on top).

    private bool Save()
    {
        try
        {
            if (_looks.Count == 0) { File.Delete(_journal); return true; }
            var temporary = _journal + ".tmp";
            File.WriteAllLines(temporary, _looks.Values.Select(look => string.Create(CultureInfo.InvariantCulture,
                $"{look.Id.Handle} {look.Id.Started} {(int)look.Changed}")));
            File.Move(temporary, _journal, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Window look journal: " + ex.Message);
            return false;
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_journal)) return;
            foreach (var line in File.ReadAllLines(_journal))
            {
                var parts = line.Split(' ');
                if (parts.Length == 3 && long.TryParse(parts[0], CultureInfo.InvariantCulture, out var handle)
                    && long.TryParse(parts[1], CultureInfo.InvariantCulture, out var started)
                    && int.TryParse(parts[2], CultureInfo.InvariantCulture, out var changed) && changed is >= 1 and <= 3)
                    _looks[handle] = new(new(handle, started), (Changed)changed);
            }
        }
        // Startup must never fail on a damaged file.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write("Window look journal: " + ex.Message); }
    }
}

/// <summary>The real calls behind <see cref="WindowOpacity"/>: the documented layered window and window position calls.</summary>
internal sealed class NativeLooks : IWindowLooks
{
    private const int ExStyle = -20, ClassStyle = -26;
    private const long ExLayered = 0x00080000;
    private const long OwnContext = 0x20 /* CS_OWNDC */ | 0x40 /* CS_CLASSDC */;
    private const uint Alpha = 0x2; // LWA_ALPHA
    /// <summary>How many changes can be with their programs at one time: the most threads this ever holds.</summary>
    internal const int Writers = 8;

    private readonly NativeWindows _windows = new();
    private readonly SemaphoreSlim _writers = new(Writers);

    public WindowId? Identify(nint window) => _windows.Identify(window);
    public WindowTraits Traits(nint window) => _windows.Traits(window);
    public bool Layered(nint window) => (GetWindowLongPtr(window, ExStyle) & ExLayered) != 0;
    public bool OwnDrawing(nint window) => ((long)GetClassLongPtr(window, ClassStyle) & OwnContext) != 0;
    public bool Topmost(nint window) => AlwaysOnTop.IsTopmost(window);

    public Task<bool> SetAlpha(nint window, byte alpha) => Write(() => SetAlphaNow(window, alpha));
    public Task<bool> Opaque(nint window) => Write(() => OpaqueNow(window));

    /// <summary>
    /// A change of another program's window style waits for that program, which can answer a ping and then stall in it. So it is
    /// made on a thread of its own and never waited for. At most <see cref="Writers"/> are under way; a program that stalls holds
    /// one of them, and the rest of the changes go on.
    /// </summary>
    internal async Task<bool> Write(Func<bool> write)
    {
        await _writers.WaitAsync().ConfigureAwait(false); // the caller gets the task back here when none is free
        try { return await Task.Factory.StartNew(write, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false); }
        finally { _writers.Release(); }
    }

    private bool SetAlphaNow(nint window, byte alpha)
    {
        var added = !Layered(window);
        if (added) SetWindowLongPtr(window, ExStyle, (nint)(GetWindowLongPtr(window, ExStyle) | (nint)ExLayered));
        if (Layered(window) && SetLayeredWindowAttributes(window, 0, alpha, Alpha)) return true;
        if (added) Unlayer(window);
        return false;
    }

    private bool OpaqueNow(nint window)
    {
        if (!Layered(window)) return true;
        SetLayeredWindowAttributes(window, 0, 255, Alpha);
        Unlayer(window);
        return !Layered(window);
    }

    private static void Unlayer(nint window)
    {
        SetWindowLongPtr(window, ExStyle, (nint)(GetWindowLongPtr(window, ExStyle) & ~(nint)ExLayered));
        // As the layered window documentation says: the window and its children draw themselves again.
        RedrawWindow(window, 0, 0, 0x0001 | 0x0004 | 0x0400 | 0x0080 /* invalidate, erase, frame, all children */);
    }

    /// <summary>Posted, so a program that stops answering right now does not hold the dock.</summary>
    public bool SetTopmost(nint window, bool on) =>
        SetWindowPos(window, on ? -1 : -2, 0, 0, 0, 0, 0x4013 /* no size, no move, no activate, posted */);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] private static extern nint GetClassLongPtr(nint window, int index);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool RedrawWindow(nint window, nint rect, nint region, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
