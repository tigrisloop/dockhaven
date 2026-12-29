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
    /// <summary>Null when the program has not taken the change yet: not known, to be asked again.</summary>
    bool? SetAlpha(nint window, byte alpha);
    /// <summary>Null as for <see cref="SetAlpha"/>.</summary>
    bool? Opaque(nint window);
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
    /// <summary>After this long no further window is put back; the rest stays in the journal.</summary>
    private const long Patience = 1500;
    /// <summary>How long a program has to do what was posted to it, before it is looked at once more.</summary>
    private static readonly TimeSpan LookAfter = TimeSpan.FromMilliseconds(500);

    [Flags] private enum Changed { None = 0, Layered = 1, Topmost = 2 }
    private sealed record Look(WindowId Id, Changed Changed);
    /// <summary>What was asked of a window last: it is asked again only when this changes.</summary>
    private sealed record Asked(WindowId Id, string? Key, int Opacity, bool OnTop, bool Placed);

    private static WindowOpacity? _shared;
    internal static WindowOpacity Shared => _shared ??= new(new NativeLooks(), Path.Combine(DataFolder.Root, JournalName));
    /// <summary>On exit. A run that never gave a window a look (a second copy) leaves the journal alone.</summary>
    internal static void PutBackOnExit(bool sessionEnds) { if (!sessionEnds) _shared?.PutBackAll(); }
    /// <summary>An effect that had made a window invisible has given it back.</summary>
    internal static void Shown(nint window) => _shared?.Again(window);
    /// <summary>The opacity Dockhaven gave the window, or null when it did not make it see-through.</summary>
    internal static byte? AlphaOf(nint window) => _shared?.Alpha(window);

    private readonly IWindowLooks _windows;
    private readonly string _journal;
    private readonly Func<TimeSpan, Action, IDisposable> _later;
    private readonly Dictionary<long, Look> _looks = [];
    private readonly Dictionary<long, Asked> _asked = [];
    private readonly Dictionary<long, byte> _alphas = [];
    /// <summary>Windows an effect was animating when their rule was due.</summary>
    private readonly Dictionary<long, (string? Key, AppWindowRule? Rule)> _animating = [];
    private readonly Dictionary<string, LookRefusal> _refusals = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Requests for on top, or not, that a window has not been seen to take yet.</summary>
    private readonly Dictionary<long, (WindowId Id, string? Key, bool On)> _unseen = [];
    private IDisposable? _look;

    internal WindowOpacity(IWindowLooks windows, string journal, Func<TimeSpan, Action, IDisposable>? later = null)
    {
        (_windows, _journal, _later) = (windows, journal, later ?? WindowSlideBack.OnceAfter);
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
            var key = _asked.GetValueOrDefault(handle)?.Key;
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
        if (_asked.GetValueOrDefault(window) == want) return;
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
        if (SetOnTop(window, id, key, onTop) && done) _asked[window] = want;
    }

    /// <summary>False when it is to be tried again.</summary>
    private bool SetOpacity(nint window, WindowId id, string? key, int percent)
    {
        var ours = Has(window, Changed.Layered);
        if (percent == 0)
        {
            if (!ours) return true;
            if (_windows.Opaque(window) != true) return false;
            _alphas.Remove(window);
            return Mark(window, id, Changed.Layered, false);
        }
        if (!ours)
        {
            if (_windows.Layered(window)) { Note(key!, LookRefusal.Layered); return true; }
            if (_windows.OwnDrawing(window)) { Note(key!, LookRefusal.OwnDrawing); return true; }
            if (!Mark(window, id, Changed.Layered, true)) return false;
        }
        var alpha = (byte)Math.Ceiling(percent * 255 / 100.0);
        switch (_windows.SetAlpha(window, alpha))
        {
            case true:
                _alphas[window] = alpha;
                return true;
            case false:
                if (!ours) Mark(window, id, Changed.Layered, false);
                Note(key!, LookRefusal.Refused);
                return true;
            default:
                return false; // not taken yet: the line stays
        }
    }

    private bool SetOnTop(nint window, WindowId id, string? key, bool on)
    {
        var ours = Has(window, Changed.Topmost);
        if (!on)
        {
            if (!ours) return true;
            // Posted before the line may be dropped, also when the window reads off: an earlier request can still be on its way.
            if (!_windows.SetTopmost(window, false)) return false;
            if (OffTheTop(window)) return Mark(window, id, Changed.Topmost, false);
            Expect(window, id, key, false);
            return true;
        }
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

    /// <summary>Not on top, and no request on its way that could change that.</summary>
    private bool OffTheTop(nint window) => !_unseen.ContainsKey(window) && !_windows.Topmost(window);

    /// <summary>
    /// The request is only posted, and a program may not do it. What the window says counts after one short look, not at once:
    /// the setting goes or comes for a moment also while a program that does not take it answers the change.
    /// </summary>
    private void Expect(nint window, WindowId id, string? key, bool on)
    {
        _unseen[window] = (id, key, on);
        _look?.Dispose(); // one look, a while after the last request
        _look = _later(LookAfter, LookAgain);
    }

    private void LookAgain()
    {
        _look = null;
        foreach (var (handle, (id, key, on)) in _unseen.ToArray())
        {
            var window = (nint)handle;
            var same = _windows.Identify(window) == id;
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

    /// <summary>Everything Dockhaven changed goes back: on exit, and at the next start after a crash.</summary>
    internal void PutBackAll()
    {
        _asked.Clear();
        if (_looks.Count == 0) return;
        var since = Environment.TickCount64;
        foreach (var (handle, look) in _looks.ToArray())
        {
            if (Environment.TickCount64 - since >= Patience) break;
            var window = (nint)handle;
            if (_windows.Identify(window) == look.Id)
            {
                if ((_windows.Traits(window) & (WindowTraits.Hung | WindowTraits.Elevated)) != 0) continue;
                if (look.Changed.HasFlag(Changed.Layered) && _windows.Opaque(window) != true) continue;
                if (look.Changed.HasFlag(Changed.Topmost))
                {
                    // Posted before the line may be dropped, also when the window reads off (an earlier request can be on its way).
                    if (!_windows.SetTopmost(window, false)) continue;
                    if (!OffTheTop(window))
                    {
                        // Only posted: the line stays until the window is seen off the top, at the latest at the next start.
                        _looks[handle] = look with { Changed = Changed.Topmost };
                        _alphas.Remove(handle);
                        Expect(window, look.Id, null, false);
                        continue;
                    }
                }
            }
            _looks.Remove(handle);
            _alphas.Remove(handle);
        }
        Save();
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
    /// <summary>How long a program has to take a change of its window before the dock goes on without the answer.</summary>
    private const int Limit = 200;

    private readonly NativeWindows _windows = new();
    /// <summary>The writes a program has not taken yet, by window.</summary>
    private readonly Dictionary<nint, Task<bool>> _writes = [];

    public WindowId? Identify(nint window) => _windows.Identify(window);
    public WindowTraits Traits(nint window) => _windows.Traits(window);
    public bool Layered(nint window) => (GetWindowLongPtr(window, ExStyle) & ExLayered) != 0;
    public bool OwnDrawing(nint window) => ((long)GetClassLongPtr(window, ClassStyle) & OwnContext) != 0;
    public bool Topmost(nint window) => AlwaysOnTop.IsTopmost(window);

    public bool? SetAlpha(nint window, byte alpha) => Write(window, () => SetAlphaNow(window, alpha));
    public bool? Opaque(nint window) => Write(window, () => OpaqueNow(window));

    /// <summary>
    /// A change of another program's window style waits for that program, which can answer a ping and then stall in it. So it is
    /// made on a thread of its own, and waited for a short while only. A window has one write at a time, which keeps their order;
    /// a program that stalls holds up no other.
    /// </summary>
    private bool? Write(nint window, Func<bool> write)
    {
        if (_writes.TryGetValue(window, out var before) && !before.IsCompleted) return null;
        var now = Task.Factory.StartNew(write, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        if (!now.Wait(Limit))
        {
            _writes[window] = now;
            return null;
        }
        _writes.Remove(window);
        return now.Result;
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
