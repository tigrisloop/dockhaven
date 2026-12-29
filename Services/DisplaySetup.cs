using System.Windows;

namespace Dockhaven.Services;

/// <summary>One display of a setup: which monitor, where it stands, its work area and its scaling (96 is 100%).</summary>
internal readonly record struct SetupDisplay(string Id, Int32Rect Bounds, Int32Rect Work, uint Dpi);

/// <summary>The connected displays, and the key they are remembered by: each one's identity, bounds and scaling.</summary>
internal sealed record DisplaySetup(string Key, IReadOnlyList<SetupDisplay> Displays)
{
    internal static DisplaySetup Of(IReadOnlyList<SetupDisplay> displays) => new(string.Join(';', displays.Select(d =>
        FormattableString.Invariant($"{d.Id}|{d.Bounds.X},{d.Bounds.Y},{d.Bounds.Width},{d.Bounds.Height}|{d.Dpi}")).Order(StringComparer.Ordinal)), displays);

    /// <summary>The monitor's identity; its port where Windows gives none, as for two equal monitors without serial numbers.</summary>
    internal static string Identity(Display display, IReadOnlyList<ConnectedDisplay> known) =>
        known.FirstOrDefault(monitor => monitor.Handle == display.Handle)?.Key ?? display.Key;

    /// <summary>The display that shows most of <paramref name="rect"/>, or -1.</summary>
    internal int DisplayOf(Int32Rect rect)
    {
        var (found, most) = (-1, 0L);
        for (var i = 0; i < Displays.Count; i++)
        {
            var display = Displays[i].Bounds;
            long width = Math.Max(0, Math.Min(rect.X + rect.Width, display.X + display.Width) - Math.Max(rect.X, display.X));
            long height = Math.Max(0, Math.Min(rect.Y + rect.Height, display.Y + display.Height) - Math.Max(rect.Y, display.Y));
            if (width * height > most) (found, most) = (i, width * height);
        }
        return found;
    }

    /// <summary>A minimized window is remembered by where it comes back to.</summary>
    internal static WindowPlace Remembered(WindowPlace place, bool minimized) => minimized ? place with { Bounds = place.Normal } : place;

    /// <summary>
    /// What to give Windows so that a window at <paramref name="now"/> is where <paramref name="saved"/> had it, or null when
    /// it is there already.
    /// </summary>
    internal WindowPlace? Target(WindowPlace saved, WindowPlace now, bool minimized)
    {
        var at = minimized ? now.Normal : now.Bounds;
        if (!saved.Maximized)
            return !now.Maximized && Near(at, saved.Bounds) ? null : saved with { Normal = saved.Bounds };
        var home = DisplayOf(saved.Bounds);
        if (now.Maximized && DisplayOf(at) == home) return null;
        // Windows maximizes on the display that holds the restore rectangle.
        return home < 0 || DisplayOf(saved.Normal) == home ? saved
            : saved with { Normal = WindowPlacement.Fit(saved.Normal, Displays[home].Work, center: true) };
    }

    private static bool Near(Int32Rect a, Int32Rect b) => Math.Abs(a.X - b.X) <= 2 && Math.Abs(a.Y - b.Y) <= 2
        && Math.Abs(a.Width - b.Width) <= 2 && Math.Abs(a.Height - b.Height) <= 2;
}

/// <summary>
/// Reads the connected displays. The monitors' identities are asked for only when the displays read differently, or after
/// <see cref="Forget"/>: that question goes to the registry.
/// </summary>
internal sealed class SetupReader
{
    private IReadOnlyList<ConnectedDisplay> _known = [];
    private string _asked = "";

    internal void Forget() => _asked = "";

    internal DisplaySetup Read()
    {
        var displays = Displays.Read().Select(display =>
        {
            Displays.TryGetAreas(display.Handle, out var bounds, out var work);
            return (Display: display, Bounds: bounds, Work: work, Dpi: Displays.MonitorDpi(display, 0));
        }).ToArray();
        var reads = string.Join(';', displays.Select(d => $"{d.Display.Handle} {d.Bounds} {d.Dpi}"));
        if (reads != _asked) (_known, _asked) = (DisplayIdentity.Connected(), reads);
        return DisplaySetup.Of([.. displays.Select(d => new SetupDisplay(DisplaySetup.Identity(d.Display, _known), d.Bounds, d.Work, d.Dpi))]);
    }
}

/// <summary>
/// Where the windows were on each display setup, and the way back there once a change has settled. Part of
/// <see cref="WindowPlacement"/>, which tells it what happens. Memory only: window handles do not survive a restart.
///
/// Windows moves windows itself as soon as the displays change, so a reading counts only when the setup is still the same a
/// while later, and nothing is read from a change until the windows are back. <paramref name="later"/> is the clock: it has
/// at most one timer waiting, and none when nothing happens. <paramref name="busy"/>: locked, the display off or a
/// full-screen app; nothing is read or moved then, and the next event takes it up again. Use it on the interface thread.
/// </summary>
internal sealed class DisplayMemory(IWindowSystem windows, WindowMover mover, Func<DisplaySetup> setup,
    Func<IEnumerable<nint>> open, Func<TimeSpan, Action, IDisposable> later, Func<bool> busy) : IDisposable
{
    /// <summary>How long after the last word of a change the windows are put back: Windows puts some back itself first.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);
    /// <summary>From something happening to the windows to reading them, and from the reading to its counting.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(1);
    /// <summary>Between two windows, so that the next change can be heard in between.</summary>
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(15);

    private const WindowTraits NotRemembered = WindowTraits.Hidden | WindowTraits.Cloaked | WindowTraits.FullScreen
        | WindowTraits.Elevated | WindowTraits.Hung | WindowTraits.Parked | WindowTraits.Dragged | WindowTraits.Own;
    /// <summary>On another virtual desktop, closed to the tray or not answering: tried again later, and not read until then.</summary>
    private const WindowTraits Passing = WindowTraits.Hidden | WindowTraits.Cloaked | WindowTraits.Hung;
    /// <summary>Why the mover leaves a window that waiting does not change.</summary>
    private const WindowTraits Lasting = WindowTraits.FullScreen | WindowTraits.Elevated | WindowTraits.Parked | WindowTraits.Own;
    /// <summary>Every resolution and remote session is a setup of its own: only the ones used last are kept.</summary>
    private const int Setups = 16;

    private readonly Dictionary<string, Dictionary<WindowId, WindowPlace>> _saved = [];
    private readonly List<string> _used = []; // the keys of the setups, the one used last at the end
    private readonly HashSet<WindowId> _owed = [], _byHand = [];
    private readonly Queue<nint> _queue = [];
    private readonly Queue<WindowId> _retry = []; // the owed windows still to be asked in this round
    private List<(WindowId Id, WindowPlace Place)>? _reading;
    private IDisposable? _timer;
    private string _current = "", _told = "";
    private bool _changing, _restoring, _dirty;

    internal (int Setups, int Places) Kept => (_saved.Count, _saved.Values.Sum(places => places.Count));

    internal void Start()
    {
        _current = setup().Key;
        mover.ByPerson += PersonMoved; // a window command or a workspace
        Touched();
    }

    /// <summary>Something happened to a window, or the screen can be seen again.</summary>
    internal void Touched()
    {
        _dirty = true;
        Arm();
    }

    /// <summary>The displays changed, or the PC slept: what was not yet counted is dropped, and the wait starts anew.</summary>
    internal void Changed()
    {
        _changing = true;
        _restoring = false;
        _reading = null;
        _queue.Clear();
        _retry.Clear();
        _owed.Clear();
        _told = setup().Key;
        _timer?.Dispose();
        _timer = null;
        Arm();
    }

    /// <summary>The person has moved or sized a window: it is owed no place any more, and while a change settles, that decides
    /// where it goes.</summary>
    internal void PersonMoved(nint window)
    {
        if (windows.Identify(window) is not { } id) return;
        _owed.Remove(id);
        if (_changing) _byHand.Add(id);
    }

    /// <summary>A window left the dock's list: when it is closed, it is forgotten.</summary>
    internal void Forget(nint window)
    {
        var now = windows.Identify(window);
        foreach (var places in _saved.Values)
            foreach (var gone in places.Keys.Where(id => id.Handle == window && id != now).ToArray()) places.Remove(gone);
        _owed.RemoveWhere(id => id.Handle == window && id != now);
    }

    public void Dispose()
    {
        mover.ByPerson -= PersonMoved;
        _timer?.Dispose();
        _timer = null;
        _saved.Clear();
        _used.Clear();
        _owed.Clear();
        _byHand.Clear();
        _queue.Clear();
        _retry.Clear();
        _reading = null;
    }

    private void Arm(TimeSpan? after = null) => _timer ??= later(after ?? (_changing ? Settle : Quiet), Tick);

    private void Tick()
    {
        _timer = null;
        if (busy()) return;
        var now = setup();
        if (!_changing) Look(now);
        else if (!_restoring) Settled(now);
        else PutNext(now);
    }

    /// <summary>Counts the reading taken a while ago and takes the next one.</summary>
    private void Look(DisplaySetup now)
    {
        if (now.Key != _current)
        {
            Changed(); // not told yet
            return;
        }
        if (_reading is not null)
        {
            if (!_saved.TryGetValue(now.Key, out var places)) _saved[now.Key] = places = [];
            foreach (var (id, place) in _reading) places[id] = place;
            Use(now.Key);
            _reading = null;
        }
        if (_retry.Count == 0)
            foreach (var id in _owed) _retry.Enqueue(id);
        while (_retry.TryDequeue(out var id))
        {
            if (!_owed.Contains(id)) continue; // moved by the person meanwhile
            if (windows.Identify((nint)id.Handle) != id) _owed.Remove(id);
            else if (Put((nint)id.Handle, now) && _retry.Count > 0)
            {
                Arm(Gap); // asking a window can take a while: one in a callback
                return;
            }
        }
        if (!_dirty) return;
        _dirty = false;
        _reading = [];
        foreach (var window in open())
        {
            if (windows.Identify(window) is not { } id || _owed.Contains(id)
                || mover.Held(window, MoveSource.DisplayRestore) || mover.TilingOwns(id)) continue;
            var traits = windows.Traits(window, 0);
            if ((traits & NotRemembered) == 0 && windows.Place(window) is { } place)
                _reading.Add((id, DisplaySetup.Remembered(place, traits.HasFlag(WindowTraits.Minimized))));
        }
        Arm();
    }

    /// <summary>This setup is the one used last; with one too many, the one used longest ago goes.</summary>
    private void Use(string key)
    {
        _used.Remove(key);
        _used.Add(key);
        if (_used.Count <= Setups) return;
        _saved.Remove(_used[0]);
        _used.RemoveAt(0);
    }

    private void Settled(DisplaySetup now)
    {
        if (now.Key != _told)
        {
            Changed();
            return;
        }
        if (now.Displays.Count == 0) return; // every display off: the next change says more
        _current = now.Key;
        Use(now.Key);
        // A window closed while the dock did not list it (another virtual desktop, the tray) is dropped here.
        foreach (var kept in _saved.Values)
            foreach (var gone in kept.Keys.Where(id => windows.Identify((nint)id.Handle) != id).ToArray()) kept.Remove(gone);
        // Also the windows on other virtual desktops, which the dock does not list: they are owed their places.
        var remembered = _saved.TryGetValue(now.Key, out var places) ? places.Keys.Select(id => (nint)id.Handle) : [];
        foreach (var window in open().Union(remembered)) _queue.Enqueue(window);
        _restoring = true;
        PutNext(now);
    }

    private void PutNext(DisplaySetup now)
    {
        if (now.Key != _current)
        {
            Changed();
            return;
        }
        while (_queue.TryDequeue(out var window))
            if (Put(window, now))
            {
                Arm(Gap);
                return;
            }
        _changing = _restoring = false;
        _byHand.Clear();
        Touched();
    }

    /// <summary>
    /// Puts one window back if it is out of place. True when there was a move to try: the mover then asked the window whether it
    /// answers, which can take 200 ms. A window in its place is not asked.
    /// </summary>
    private bool Put(nint window, DisplaySetup now)
    {
        if (windows.Identify(window) is not { } id || _byHand.Contains(id) || mover.TilingOwns(id)
            || windows.Place(window) is not { } place) return false;
        var traits = windows.Traits(window, 0);
        var minimized = traits.HasFlag(WindowTraits.Minimized);
        var saved = _saved.GetValueOrDefault(now.Key)?.GetValueOrDefault(id);
        var target = saved is not null ? now.Target(saved, place, minimized)
            // Never seen on this setup: only a window no display shows is brought back (the mover puts it in the middle).
            : !minimized && !place.Maximized && !WindowPlacement.VisibleOn(place.Bounds, windows.Screens()) ? place : null;
        var result = target is null ? (MoveResult?)null : mover.PlaceAgain(window, target, MoveSource.DisplayRestore);
        // Skipped with nothing to see here that lasts: it did not answer the mover.
        if (saved is not null && (result == MoveResult.Skipped && ((traits & Passing) != 0 || (traits & Lasting) == 0)
                || result == MoveResult.Outranked && mover.Held(window, MoveSource.DisplayRestore))) _owed.Add(id);
        else _owed.Remove(id);
        return target is not null;
    }
}
