using System.Globalization;
using System.IO;
using System.Numerics;
using System.Windows;

namespace Dockhaven.Services;

/// <summary>
/// Who wants to move a window, lowest first. A higher one owns the window while it holds it, and a lower one then does
/// nothing. User is what the person is doing now: dragging, a window command, opening a workspace. Reveal holds the windows
/// a wallpaper click has put aside: no automatic feature drags one back, a window command still moves it.
/// </summary>
internal enum MoveSource { SlideBack, StartPosition, Tiling, TabGroup, DisplayRestore, Reveal, User }

internal enum MoveResult { Moved, Outranked, Skipped, Failed }

/// <summary>A window and the start time of its program: a handle that Windows gives out again is another window.</summary>
internal readonly record struct WindowId(long Handle, long Started);

[Flags]
internal enum WindowTraits
{
    None = 0, Hidden = 1, Cloaked = 2, Minimized = 4, Maximized = 8, FullScreen = 16, Elevated = 32, Hung = 64,
    /// <summary>Moved far off the screen by Show desktop.</summary>
    Parked = 128,
    Dragged = 256, Own = 512
}

/// <summary>Where a window was: its rectangle and the rectangle it restores to (both in screen pixels), and whether it was maximized.</summary>
internal sealed record WindowPlace(bool Maximized, Int32Rect Bounds, Int32Rect Normal);

internal interface IWindowSystem
{
    /// <summary>Null when the window is gone.</summary>
    WindowId? Identify(nint window);
    WindowTraits Traits(nint window);
    /// <summary><see cref="Traits(nint)"/> with less patience: <paramref name="ping"/> milliseconds to answer, 0 to not ask.</summary>
    WindowTraits Traits(nint window, int ping) => Traits(window);
    /// <summary>The window's rectangle and its visible frame, which is smaller by the invisible resize border.</summary>
    (Int32Rect Bounds, Int32Rect Frame)? Rects(nint window);
    WindowPlace? Place(nint window);
    void Unmaximize(nint window);
    /// <summary>The window has a border to size it by.</summary>
    bool Sizable(nint window) => true;
    /// <summary>Windows calls the window snapped: it was arranged with Snap, the keys included.</summary>
    bool Arranged(nint window) => false;
    bool CanTile(nint window) => Sizable(window);
    bool DraggingAnyWindow => false;
    bool SetBounds(nint window, Int32Rect bounds);
    /// <summary>Posts the move and does not wait until the program has taken it. False when Windows refuses it.</summary>
    bool Post(nint window, Int32Rect bounds) => SetBounds(window, bounds);
    bool PutBack(nint window, WindowPlace place);
    /// <summary>The displays, the primary one first.</summary>
    Display[] Screens();
    /// <summary>The window in front.</summary>
    nint Foreground();
    void Activate(nint window);
}

/// <summary>
/// The one place that moves other programs' windows. Before the first move the old place goes into a journal in the data
/// folder, so the window can be put back: when the feature that moved it is switched off, on exit, at the next start after
/// a crash, and by Dockhaven Recovery (Recovery/Recovery.cs reads the same file). What the person moves, sizes or maximizes
/// afterwards stays there, and so does what <see cref="MoveSource.SlideBack"/> brought back inside the screen.
/// Never use <see cref="Displays.MoveToDisplay"/> on another program's window: it makes it 1 by 1 pixel.
/// Use it on the interface thread.
/// </summary>
internal sealed class WindowMover
{
    internal const string JournalName = "window-places.txt";

    /// <summary>A window that could not be moved now is kept in the journal for a later try.</summary>
    private const WindowTraits NotNow = WindowTraits.Hidden | WindowTraits.FullScreen | WindowTraits.Elevated | WindowTraits.Hung;
    private const WindowTraits LeftAlone = NotNow | WindowTraits.Cloaked | WindowTraits.Minimized | WindowTraits.Parked | WindowTraits.Own;
    /// <summary>After this long no further window is put back, so that exit never waits much longer; the rest stays in the journal.</summary>
    private const long Patience = 1500;

    private static WindowMover? _shared;
    internal static WindowMover Shared => _shared ??= new(new NativeWindows(), Path.Combine(DataFolder.Root, JournalName));

    /// <summary>On exit. A run that never used the mover (a second copy) has nothing to put back and leaves the journal alone.</summary>
    internal static void PutBackOnExit(bool sessionEnds) => _shared?.PutBackAtExit(sessionEnds);

    private readonly IWindowSystem _windows;
    private readonly string _journal;
    private readonly Func<long> _milliseconds;
    private readonly Dictionary<long, Entry> _entries = [];
    private readonly Dictionary<WindowId, int> _holds = [];
    private readonly HashSet<(WindowId, string)> _applied = [];
    private readonly Dictionary<nint, (WindowId Id, WindowPlace Before)> _stoppedTiling = [];
    /// <summary>Tiled windows let float: their journal entry is only the way back, until tiling takes or returns them.</summary>
    private readonly HashSet<WindowId> _floated = [];

    /// <summary>
    /// Where the window was, and where the last move left it (null when that is not known). <paramref name="Asked"/>: a put back
    /// was asked and not seen yet, and <paramref name="Left"/> is where the window was then. It is not in the journal.
    /// </summary>
    private sealed record Entry(WindowId Id, int Movers, MoveSource Last, WindowPlace Place, WindowPlace? Left = null, bool Asked = false);

    internal WindowMover(IWindowSystem windows, string journal, Func<long>? milliseconds = null)
    {
        (_windows, _journal, _milliseconds) = (windows, journal, milliseconds ?? (() => Environment.TickCount64));
        Load();
    }

    /// <summary>The person had a window moved: a window command or a workspace.</summary>
    internal event Action<nint>? ByPerson;
    internal void MovedByPerson(nint window)
    {
        if (_stoppedTiling.TryGetValue(window, out var stopped) && _windows.Identify(window) == stopped.Id)
            ForgetTiling(stopped.Id);
        ByPerson?.Invoke(window);
    }
    /// <summary>For what moves a window without the mover. With no mover yet, nobody listens.</summary>
    internal static void SharedMovedByPerson(nint window) => _shared?.MovedByPerson(window);

    /// <summary>Owns the window until <see cref="Release"/>: lower sources do not move it.</summary>
    internal void Hold(nint window, MoveSource source)
    {
        if (_windows.Identify(window) is not { } id) return;
        _holds[id] = _holds.GetValueOrDefault(id) | Bit(source);
        if (source == MoveSource.Tiling) _floated.Remove(id);
    }

    internal void Release(nint window, MoveSource source)
    {
        if (_windows.Identify(window) is { } id) Release(id, source);
    }

    internal void Release(WindowId id, MoveSource source)
    {
        if ((_holds.GetValueOrDefault(id) & ~Bit(source)) is var rest and not 0) _holds[id] = rest;
        else _holds.Remove(id);
    }

    /// <summary>True once for each window and rule, also after the window was away on another virtual desktop.</summary>
    internal bool FirstTime(nint window, string rule) => _windows.Identify(window) is { } id && _applied.Add((id, rule));

    /// <summary>The rule could not be tried: the window keeps its <see cref="FirstTime"/>.</summary>
    internal void NotYet(nint window, string rule)
    {
        if (_windows.Identify(window) is { } id) _applied.Remove((id, rule));
    }

    /// <summary>Whether the window's visible frame is on <paramref name="visible"/>.</summary>
    internal bool IsAt(nint window, Int32Rect visible) => _windows.Rects(window) is { } now
        && (Near(now.Frame, visible) || !_windows.Sizable(window) && Math.Abs(now.Frame.X - visible.X) <= 1 && Math.Abs(now.Frame.Y - visible.Y) <= 1);

    /// <summary>Puts the window's visible frame on <paramref name="visible"/> (screen pixels). A maximized window is restored first.</summary>
    internal MoveResult Move(nint window, Int32Rect visible, MoveSource source)
    {
        if (visible.Width <= 0 || visible.Height <= 0 || _windows.Identify(window) is not { } id) return MoveResult.Skipped;
        // A slide back never waits for the program: it is not asked, and the move is only posted.
        var traits = source == MoveSource.SlideBack ? _windows.Traits(window, 0) : _windows.Traits(window);
        if (Owned(id, source) || source != MoveSource.User && traits.HasFlag(WindowTraits.Dragged))
            return MoveResult.Outranked;
        if ((traits & LeftAlone) != 0 || source == MoveSource.Tiling
            && !_windows.CanTile(window)) return MoveResult.Skipped;
        if (source == MoveSource.User) // also when it is there already: no feature takes it away from there later
        {
            MovedByPerson(window);
            Forget(id);
        }
        if (_windows.Rects(window) is not { } now) return MoveResult.Failed;
        var maximized = traits.HasFlag(WindowTraits.Maximized);
        // A saved start place does not stretch a window of a fixed size; a maximized one can be sized, or it could not be so.
        if (source == MoveSource.StartPosition && !maximized && !_windows.Sizable(window))
            visible = new(visible.X, visible.Y, now.Frame.Width, now.Frame.Height);
        if (!maximized && Near(now.Frame, visible)) return MoveResult.Moved;

        // A slide back is a rescue: there is nothing to put back to, and another source's entry keeps what it had, so that a
        // window the person has dragged since is left where it is.
        var journaled = source is not (MoveSource.User or MoveSource.SlideBack);
        if (journaled && !Remember(window, id, source)) return MoveResult.Failed;
        // Posted, and the slide looks at its next step where the window got to. It never restores a maximized one.
        if (source == MoveSource.SlideBack)
            return maximized ? MoveResult.Skipped : _windows.Post(window, Outer(visible, now.Bounds, now.Frame)) ? MoveResult.Moved : MoveResult.Failed;
        if (maximized) _windows.Unmaximize(window);
        // Three tries: the border is another one on a display with another scale, and an app may resize itself on the way there.
        var taken = true;
        for (var attempt = 0; taken && attempt < 3; attempt++)
        {
            if (_windows.Rects(window) is not { } rects) return MoveResult.Failed;
            if (Near(rects.Frame, visible)) break;
            taken = _windows.SetBounds(window, Outer(visible, rects.Bounds, rects.Frame));
        }
        // Where the window is now tells later whether the person has moved it since, also when the program chose a size of its own.
        // Not known when the program did not take the move and does not answer: it may still make it.
        if (journaled && (taken || (_windows.Traits(window) & WindowTraits.Hung) == 0)
            && _entries.TryGetValue(id.Handle, out var entry) && _windows.Place(window) is { } left)
        {
            _entries[id.Handle] = entry with { Left = left };
            Save();
        }
        return _windows.Rects(window) is { } last && Near(last.Frame, visible) ? MoveResult.Moved : MoveResult.Failed;
    }

    /// <summary>
    /// Puts a remembered place back, maximized or not; a minimized window stays minimized and comes back there. Nothing is
    /// written to the journal: what returns this way is the right place, and neither exit nor a crash undoes it.
    /// </summary>
    internal MoveResult PlaceAgain(nint window, WindowPlace place, MoveSource source)
    {
        if (_windows.Identify(window) is not { } id) return MoveResult.Skipped;
        if (source == MoveSource.DisplayRestore && TilingOwns(id)) return MoveResult.Outranked;
        var traits = _windows.Traits(window);
        if (Owned(id, source) || traits.HasFlag(WindowTraits.Dragged)) return MoveResult.Outranked;
        if ((traits & (NotNow | WindowTraits.Cloaked | WindowTraits.Parked | WindowTraits.Own)) != 0) return MoveResult.Skipped;
        var front = _windows.Foreground();
        // Windows leaves a maximized window on its display whatever place it is given.
        if (place.Maximized && traits.HasFlag(WindowTraits.Maximized) && !traits.HasFlag(WindowTraits.Minimized)) _windows.Unmaximize(window);
        var done = _windows.PutBack(window, OnADisplay(place));
        if (front != 0 && _windows.Foreground() != front) _windows.Activate(front);
        return done ? MoveResult.Moved : MoveResult.Failed;
    }

    /// <summary>A higher source than this one holds the window.</summary>
    internal bool Held(nint window, MoveSource source) => _windows.Identify(window) is { } id && Owned(id, source);

    // Display restore must also yield before the first tile move and while an original place is still owed.
    internal bool TilingOwns(nint window) =>
        (_entries.ContainsKey(window) || _holds.Keys.Any(id => id.Handle == window))
        && _windows.Identify(window) is { } id && TilingOwns(id);

    internal bool TilingOwns(WindowId id) =>
        ((_holds.GetValueOrDefault(id) & Bit(MoveSource.Tiling)) != 0 || HasTilingJournal(id) && !_floated.Contains(id))
        // Tiling lays no maximized window out: after a display change the display memory takes it back.
        && !_windows.Traits((nint)id.Handle, 0).HasFlag(WindowTraits.Maximized);

    /// <summary>Tiling lets the window float: it is neither held nor to be put back now.</summary>
    internal void Float(WindowId id) => _floated.Add(id);

    internal void DeferTilingRestore(WindowId id, WindowPlace before)
    {
        _floated.Remove(id);
        if (HasTilingJournal(id)) _stoppedTiling[(nint)id.Handle] = (id, before);
    }

    // Called by the dock's existing window observation, with no tiling hook or timer.
    internal void RestoreStoppedTiling(Func<bool> blocked)
    {
        if (_stoppedTiling.Count == 0 || blocked()) return;
        PutBack(MoveSource.Tiling, _stoppedTiling.ToDictionary(pair => pair.Key, pair => pair.Value.Before),
            window => !blocked() && _stoppedTiling.TryGetValue(window, out var stopped) && HasTilingJournal(stopped.Id));
        foreach (var (window, stopped) in _stoppedTiling.ToArray())
            if (!HasTilingJournal(stopped.Id)) _stoppedTiling.Remove(window);
    }

    internal bool HasTilingJournal(WindowId id) =>
        _entries.TryGetValue(id.Handle, out var entry) && entry.Id == id && (entry.Movers & Bit(MoveSource.Tiling)) != 0;

    internal void ForgetTiling(WindowId id)
    {
        if (_stoppedTiling.TryGetValue((nint)id.Handle, out var stopped) && stopped.Id == id)
            _stoppedTiling.Remove((nint)id.Handle);
        if (HasTilingJournal(id)) Forget(id);
    }

    /// <summary>The window rectangle that puts the visible frame on <paramref name="visible"/>.</summary>
    internal static Int32Rect Outer(Int32Rect visible, Int32Rect window, Int32Rect frame) => new(
        visible.X + window.X - frame.X, visible.Y + window.Y - frame.Y,
        Math.Max(1, visible.Width + window.Width - frame.Width), Math.Max(1, visible.Height + window.Height - frame.Height));

    /// <summary>Whether the window is still to be put back for this source.</summary>
    internal bool Has(nint window, MoveSource source) =>
        _entries.TryGetValue(window, out var entry) && (entry.Movers & Bit(source)) != 0;

    /// <summary>
    /// The feature was switched off: its windows go back, except those another source has moved since and still has.
    /// <paramref name="before"/> is for a source that moves windows for a while only: a window that another source had moved
    /// before goes back to where this one found it, and that other source keeps the place from before.
    /// <paramref name="only"/> picks the windows when the feature takes back some and not all.
    /// </summary>
    internal void PutBack(MoveSource source, IReadOnlyDictionary<nint, WindowPlace>? before = null, Func<nint, bool>? only = null) => KeepingTheFocus(inTime =>
    {
        foreach (var (handle, entry) in _entries.ToArray())
        {
            if ((entry.Movers & Bit(source)) == 0 || only?.Invoke((nint)handle) == false) continue;
            if (source == MoveSource.Tiling) _floated.Remove(entry.Id); // to be put back: tiling's again
            var rest = entry.Movers & ~Bit(source);
            if (rest != 0 && before is not null && before.TryGetValue((nint)handle, out var found))
            {
                if (Owned(entry.Id, source) || !inTime() || !Restore(entry with { Place = found }, parkedToo: false)) continue;
                // The place that was asked for: the move is only posted, so reading the window now can still give the old one.
                // The last mover is one that is left, so that ForgetLeft of that one finds the entry.
                _entries[handle] = entry with { Movers = rest, Last = (MoveSource)BitOperations.Log2((uint)rest), Left = OnADisplay(found), Asked = false };
            }
            else if (rest != 0 && entry.Last != source) _entries[handle] = entry with { Movers = rest };
            else if (!Owned(entry.Id, source) && inTime() && Restore(entry, parkedToo: false)) _entries.Remove(handle);
        }
    });

    /// <summary>
    /// Windows moves and sizes windows itself when the displays change: where this source left one then no longer tells
    /// whether the person has moved it, so it goes back to its old place in any case. Not one already asked to go back: it may
    /// have done so since, and the person moved it then.
    /// </summary>
    internal void ForgetLeft(MoveSource source)
    {
        foreach (var (handle, entry) in _entries.ToArray())
            if (entry.Last == source && !entry.Asked) _entries[handle] = entry with { Left = null };
        Save();
    }

    internal void PutBackAll() => PutBackAll(parkedToo: false);

    /// <summary>
    /// Nothing is put back while the Windows session ends: every program is closing or busy then, and Windows waits for none of
    /// them. The journal stays for the next start.
    /// </summary>
    internal void PutBackAtExit(bool sessionEnds)
    {
        if (!sessionEnds) PutBackAll();
    }

    /// <summary>At start: puts back what a run that ended without doing so has moved, parked off screen or not.</summary>
    internal void RecoverAfterCrash() => PutBackAll(parkedToo: true);

    private void PutBackAll(bool parkedToo)
    {
        if (_entries.Count == 0) return;
        KeepingTheFocus(inTime =>
        {
            foreach (var (handle, entry) in _entries.ToArray())
                if (inTime() && Restore(entry, parkedToo)) _entries.Remove(handle);
        });
    }

    /// <summary>Windows activates a window it maximizes; the person goes on in the window they were in.</summary>
    private void KeepingTheFocus(Action<Func<bool>> putBack)
    {
        var front = _windows.Foreground();
        var since = _milliseconds();
        putBack(() => _milliseconds() - since < Patience);
        Save();
        if (front != 0 && _windows.Foreground() != front) _windows.Activate(front);
    }

    /// <summary>True when the entry is done with: the window shows that it is back, the person has it now, or it is gone.</summary>
    private bool Restore(Entry entry, bool parkedToo)
    {
        var window = (nint)entry.Id.Handle;
        if (_windows.Identify(window) != entry.Id) return true;
        if (entry.Last == MoveSource.Tiling && _windows.DraggingAnyWindow) return false;
        var wait = NotNow | WindowTraits.Dragged | (parkedToo ? WindowTraits.None : WindowTraits.Parked);
        var traits = _windows.Traits(window);
        if ((traits & wait) != 0) return false;
        // A tiled window the person has maximized since stays maximized and gets its old restore rectangle: its own is
        // still the tile's. One moved first and then maximized is the person's, as below.
        if (entry.Last == MoveSource.Tiling && _windows.Place(window) is { Maximized: true } tiled
            && (entry.Left is not { } was || Near(tiled.Normal, was.Normal)))
            return SeenBack(window, OnADisplay(entry.Place) with { Maximized = true }, traits);
        // Moved, sized or maximized by the person since: it stays. A parked window cannot be told, and it must come back.
        if (entry.Left is { } left && !traits.HasFlag(WindowTraits.Parked))
        {
            if (_windows.Place(window) is not { } now) return false;
            if (now.Maximized || !(traits.HasFlag(WindowTraits.Minimized) ? Near(now.Normal, left.Normal) : Near(now.Bounds, left.Bounds)))
                return true;
        }
        return SeenBack(window, OnADisplay(entry.Place), traits);
    }

    /// <summary>
    /// Asks for the put back and looks once whether the window shows it: a move is only posted, and a program may be late with
    /// it or reject it. Nothing is waited for here. Until it shows, the entry stays with where the window was, so that a later
    /// call can tell whether it has left there since. Shown is the place asked for, or one the program chose instead of where
    /// it was.
    /// </summary>
    private bool SeenBack(nint window, WindowPlace place, WindowTraits traits)
    {
        if (_windows.Place(window) is not { } was || !_windows.PutBack(window, place)) return false;
        var minimized = traits.HasFlag(WindowTraits.Minimized);
        if (_windows.Place(window) is { } now && (!place.Maximized || now.Maximized)
            && (place.Maximized && !minimized
                || (minimized ? Went(now.Normal, place.Normal, was.Normal) : Went(now.Bounds, place.Bounds, was.Bounds))))
            return true;
        // Looked up again: a window event let in by the calls above may have ended the entry.
        if (_entries.TryGetValue(window, out var entry)) _entries[window] = entry with { Left = was, Asked = true };
        return false;

        static bool Went(Int32Rect now, Int32Rect asked, Int32Rect was) => Near(now, asked) || !Near(now, was);
    }

    /// <summary>The saved place, or the middle of the primary display when no display shows it any more.</summary>
    private WindowPlace OnADisplay(WindowPlace place)
    {
        var displays = _windows.Screens();
        return displays.Length == 0 || WindowPlacement.VisibleOn(place.Bounds, displays) ? place
            : place with { Bounds = WindowPlacement.Fit(place.Bounds, displays[0].Work, center: true) };
    }

    /// <summary>
    /// A window about to be moved again goes back to <paramref name="place"/>, known from before, not to where it is now.
    /// An entry another source is in too keeps its own.
    /// </summary>
    internal void Owe(nint window, WindowPlace place, MoveSource source)
    {
        if (_windows.Identify(window) is not { } id) return;
        var old = _entries.GetValueOrDefault(id.Handle);
        if (old?.Id != id) old = null;
        else if (old.Movers != Bit(source)) return;
        _entries[id.Handle] = old is null ? new(id, Bit(source), source, place) : old with { Place = place };
        if (Save()) return;
        if (old is null) _entries.Remove(id.Handle); else _entries[id.Handle] = old;
    }

    private bool Remember(nint window, WindowId id, MoveSource source)
    {
        _entries.TryGetValue(id.Handle, out var old);
        Entry entry;
        if (old?.Id == id)
        {
            entry = old with { Movers = old.Movers | Bit(source), Last = source, Left = null, Asked = false };
            // Asked back and not seen there: a window that is neither where it was then nor where it was to go has been
            // moved by hand since, and this is its place now.
            if (old is { Asked: true, Left: { } left } && _windows.Place(window) is { } now && !Near(now.Bounds, left.Bounds)
                && !Near(now.Bounds, left.Normal) && !Near(now.Bounds, OnADisplay(old.Place).Bounds))
                entry = entry with { Place = now };
        }
        else if (_windows.Place(window) is { } place) entry = new(id, Bit(source), source, place);
        else return false;
        _entries[id.Handle] = entry;
        if (Save()) return true;
        if (old is null) _entries.Remove(id.Handle); else _entries[id.Handle] = old;
        return false;
    }

    private void Forget(WindowId id)
    {
        if (_entries.Remove(id.Handle)) Save();
    }

    private static int Bit(MoveSource source) => 1 << (int)source;

    /// <summary>A higher source than this one holds the window.</summary>
    private bool Owned(WindowId id, MoveSource source) => _holds.GetValueOrDefault(id) >= Bit(source) << 1;

    internal static bool Near(Int32Rect a, Int32Rect b) =>
        Math.Abs(a.X - b.X) <= 1 && Math.Abs(a.Y - b.Y) <= 1 && Math.Abs(a.Width - b.Width) <= 2 && Math.Abs(a.Height - b.Height) <= 2;

    // One line per window: handle, program start, movers, last mover, maximized, the window rectangle, the restore rectangle,
    // and, once the move is done, the window and restore rectangles it left (lines without those are read too).

    private bool Save()
    {
        try
        {
            if (_entries.Count == 0) { File.Delete(_journal); return true; }
            var temporary = _journal + ".tmp";
            File.WriteAllLines(temporary, _entries.Values.Select(entry => string.Join(' ', new long[]
                { entry.Id.Handle, entry.Id.Started, entry.Movers, (int)entry.Last, entry.Place.Maximized ? 1 : 0 }
                .Concat(Numbers(entry.Place))
                .Concat(entry.Left is { } left ? Numbers(left) : [])
                .Select(value => value.ToString(CultureInfo.InvariantCulture)))));
            File.Move(temporary, _journal, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Window journal: " + ex.Message);
            return false;
        }
    }

    private static long[] Numbers(WindowPlace place) =>
    [
        place.Bounds.X, place.Bounds.Y, place.Bounds.Width, place.Bounds.Height,
        place.Normal.X, place.Normal.Y, place.Normal.Width, place.Normal.Height
    ];

    private void Load()
    {
        try
        {
            if (!File.Exists(_journal)) return;
            foreach (var line in File.ReadAllLines(_journal))
            {
                var parts = line.Split(' ');
                var v = new long[parts.Length];
                if (v.Length is not (13 or 21)
                    || !parts.Select((part, i) => long.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v[i])).All(ok => ok)
                    || v.Skip(5).Any(number => number is < int.MinValue or > int.MaxValue)
                    || v[7] <= 0 || v[8] <= 0 || v[11] < 0 || v[12] < 0
                    || v.Length == 21 && (v[15] < 0 || v[16] < 0 || v[19] < 0 || v[20] < 0)) continue;
                _entries[v[0]] = new(new(v[0], v[1]), (int)v[2], (MoveSource)v[3], Read(v, 5, v[4] == 1),
                    v.Length == 21 ? Read(v, 13, maximized: false) : null);
            }
        }
        // Startup must never fail on a damaged file.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write("Window journal: " + ex.Message); }
    }

    private static WindowPlace Read(long[] v, int at, bool maximized) => new(maximized,
        new((int)v[at], (int)v[at + 1], (int)v[at + 2], (int)v[at + 3]),
        new((int)v[at + 4], (int)v[at + 5], (int)v[at + 6], (int)v[at + 7]));
}
