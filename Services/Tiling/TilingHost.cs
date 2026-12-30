using System.Windows;

namespace Dockhaven.Services.Tiling;

internal readonly record struct TilingChoice(TilingLayout Layout, int Gap);
internal readonly record struct TilingWindow(nint Monitor, string Desktop);

internal interface ITilingDesktop
{
    IEnumerable<nint> Shown();
    TilingWindow? Read(nint window);
    uint Dpi(Display display);
    bool Busy { get; }
    nint Dragged { get; }
    IDisposable Watch(Action topology, Action state, Action<bool> sleep);
}

/// <summary>Event-driven tiling on the dispatcher. Only WindowMover changes window geometry.</summary>
internal sealed class TilingHost(ITilingDesktop desktop, IWindowSystem windows, WindowMover mover, WindowEvents events,
    Func<TimeSpan, Action, IDisposable> later, Func<nint, bool>? shouldFloat = null) : IDisposable
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(120),
        Settle = TimeSpan.FromSeconds(1), BetweenMoves = TimeSpan.FromMilliseconds(15);
    private const int Tries = 3;
    private const WindowTraits Unavailable = WindowTraits.Hidden | WindowTraits.Cloaked | WindowTraits.Minimized
        | WindowTraits.Maximized | WindowTraits.FullScreen | WindowTraits.Elevated | WindowTraits.Hung
        | WindowTraits.Parked | WindowTraits.Dragged | WindowTraits.Own;
    private readonly record struct Space(string Display, string Desktop);

    private sealed class Tile(WindowId id, Space space)
    {
        internal WindowId Id { get; } = id;
        internal Space Space { get; } = space;
        internal Int32Rect Target { get; set; }
        internal int Attempts { get; set; }
        /// <summary>The window was seen in <see cref="Target"/>, and whether Windows called it snapped there.</summary>
        internal bool Reached { get; set; }
        internal bool ArrangedThere { get; set; }
    }

    private sealed record View(Display Display, uint Dpi, TilingLayouts Layout, TilingChoice Choice,
        IReadOnlyList<(nint Window, Int32Rect Bounds)> Frames);

    private readonly Dictionary<string, TilingChoice> _choices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Space, TilingLayouts> _layouts = [];
    private readonly Dictionary<Space, View> _views = [];
    private readonly Dictionary<nint, Tile> _tiles = [];
    private readonly HashSet<WindowId> _floating = [], _return = [];
    private readonly Dictionary<nint, (WindowId Id, Space Space, WindowPlace Place)> _before = [];
    /// <summary>Windows that left a display only because it is gone: they go back when it returns.</summary>
    private readonly Dictionary<WindowId, (string Display, WindowPlace? Original)> _away = [];
    /// <summary>The displays of the last layout.</summary>
    private Display[] _screens = [];
    private readonly List<IDisposable> _listeners = [];
    private readonly Dictionary<nint, Int32Rect?> _dragging = [];
    private IDisposable? _timer, _placing;
    private bool _active, _paused, _sleeping, _topologyPending;

    internal static TilingHost ForWindows(Func<nint, bool>? shouldFloat = null) =>
        new(new TilingDesktop(), new NativeWindows(), WindowMover.Shared, WindowEvents.Shared, WindowSlideBack.OnceAfter, shouldFloat);

    internal bool Paused => _paused;

    internal void Configure(IReadOnlyDictionary<string, TilingChoice> choices)
    {
        if (_choices.Count == choices.Count && choices.All(pair => _choices.TryGetValue(pair.Key, out var old) && old == pair.Value)) return;
        foreach (var (_, before) in _before)
            if (!choices.ContainsKey(before.Space.Display)) _return.Add(before.Id);
        foreach (var (id, away) in _away.ToArray())
            if (!choices.ContainsKey(away.Display)) _away.Remove(id);
        foreach (var (window, tile) in _tiles.ToArray())
            if (!choices.ContainsKey(tile.Space.Display)) Remove(window, restore: true);
        foreach (var space in _layouts.Keys.ToArray())
        {
            if (!choices.TryGetValue(space.Display, out var choice)) _layouts.Remove(space);
            else if (_choices[space.Display].Layout != choice.Layout)
            {
                var layout = new TilingLayouts(choice.Layout);
                foreach (var window in _layouts[space].Windows) layout = layout.Add(window);
                _layouts[space] = layout;
            }
        }
        _choices.Clear();
        foreach (var (display, choice) in choices) _choices.Add(display, choice);
        _views.Clear();
        Cancel();
        if (_choices.Count == 0)
        {
            Stop(restore: true);
            return;
        }
        if (!_active) Start();
        Schedule();
    }

    private void Start()
    {
        foreach (var (first, last) in new[]
        {
            (WindowEvents.Foreground, WindowEvents.Foreground), (WindowEvents.MoveSizeStart, WindowEvents.MoveSizeEnd),
            (WindowEvents.MinimizeStart, WindowEvents.MinimizeEnd), (WindowEvents.Destroy, WindowEvents.Hide),
            (WindowEvents.StateChange, WindowEvents.LocationChange), (WindowEvents.Cloaked, WindowEvents.Uncloaked)
        })
        {
            // A drag of any window suspends tiling. Foreground events of Dockhaven also wake it after a full-screen app.
            if (events.Listen(first, last, OnWindow, ownProcess: first is WindowEvents.Foreground or WindowEvents.MoveSizeStart or WindowEvents.Destroy)
                is { } listener)
            {
                _listeners.Add(listener);
                continue;
            }
            AppLog.Write("Tiling stopped: Windows refused a window event hook.");
            Stop(restore: false);
            _choices.Clear();
            return;
        }

        try
        {
            _listeners.Add(desktop.Watch(TopologyChanged, () => Schedule(), SleepChanged));
        }
        catch (Exception ex) when (App.IsRecoverable(ex))
        {
            AppLog.Write("Tiling stopped: " + ex.Message);
            Stop(restore: false);
            _choices.Clear();
            return;
        }
        mover.ByPerson += PersonMoved;
        _active = true;
    }

    /// <summary>Call when the per-app float rules or the usable work area change.</summary>
    internal void RulesChanged() => Schedule();

    internal void SetPaused(bool paused)
    {
        if (!_active || _paused == paused) return;
        _paused = paused;
        _views.Clear();
        Cancel();
        if (paused)
        {
            foreach (var tile in _tiles.Values)
            {
                mover.Release(tile.Id, MoveSource.Tiling);
                // Resuming asks for the same places again: that is no refusal, and no move by the person.
                tile.Attempts = 0;
                tile.Reached = false;
            }
            _return.UnionWith(_before.Values.Select(before => before.Id));
        }
        Schedule();
    }

    /// <summary>Call before the shared exit restore. Session end leaves the journal for startup.</summary>
    internal void Shutdown(bool sessionEnds)
    {
        // The app's shared exit restore handles the remaining journal after the claims are released.
        Stop(restore: !sessionEnds);
        _choices.Clear();
    }

    public void Dispose() => Shutdown(sessionEnds: false);

    private void Stop(bool restore)
    {
        _active = false;
        mover.ByPerson -= PersonMoved;
        foreach (var listener in _listeners) listener.Dispose();
        _listeners.Clear();
        Cancel();
        foreach (var tile in _tiles.Values) mover.Release(tile.Id, MoveSource.Tiling);
        _return.UnionWith(_before.Values.Select(before => before.Id));
        if (restore)
        {
            if (!Blocked) RestorePending();
            foreach (var before in _before.Values) mover.DeferTilingRestore(before.Id, before.Place);
        }
        _before.Clear();
        _return.Clear();
        _dragging.Clear();
        _tiles.Clear();
        _layouts.Clear();
        _views.Clear();
        _floating.Clear();
        _away.Clear();
        _screens = [];
        _paused = _sleeping = _topologyPending = false;
    }

    private bool Blocked => _sleeping || _dragging.Count != 0 || desktop.Dragged != 0 || desktop.Busy;

    private void OnWindow(WindowEvent change)
    {
        var window = change.Window;
        switch (change.Kind)
        {
            case WindowEvents.MoveSizeStart:
                if (window == 0) return;
                _dragging[window] = _tiles.ContainsKey(window) || _away.Keys.Any(id => id.Handle == window)
                    || _before.ContainsKey(window) // a floated one too: its drag is the person's
                    ? windows.Rects(window)?.Frame : null;
                Cancel();
                return;
            case WindowEvents.MoveSizeEnd:
                if (_dragging.Remove(window, out var from) && from is { } old
                    && windows.Identify(window) is not null && windows.Rects(window) is { } now && !WindowMover.Near(old, now.Frame))
                    PersonMoved(window);
                break;
            case WindowEvents.Destroy:
                var wasDragged = _dragging.Remove(window);
                if (!Destroyed(window) && !wasDragged) return;
                break;
            case WindowEvents.LocationChange:
            case WindowEvents.StateChange:
                if (!_tiles.ContainsKey(window) && !_before.ContainsKey(window)
                    && (window == 0 || windows.Foreground() != window && !windows.CanTile(window))) return;
                break;
        }
        Schedule();
    }

    private bool Destroyed(nint window)
    {
        var tile = _tiles.GetValueOrDefault(window);
        Remove(window, restore: false);
        foreach (var id in _away.Keys.Where(id => id.Handle == window).ToArray()) _away.Remove(id);
        if (_before.Remove(window, out var before))
        {
            mover.ForgetTiling(before.Id);
            _return.Remove(before.Id);
        }
        return _floating.RemoveWhere(id => id.Handle == window) != 0 || tile is not null || before.Id.Handle != 0;
    }

    internal void TopologyChanged()
    {
        if (!_active) return;
        // Windows can move a window during a topology change. That is not a user move.
        _topologyPending = true;
        mover.ForgetLeft(MoveSource.Tiling);
        // What Windows does to a tile now is no move by the person and no refusal, also to one out of sight until later.
        foreach (var tile in _tiles.Values) (tile.Reached, tile.Attempts) = (false, 0);
        Cancel();
        Schedule(Settle);
    }

    private void SleepChanged(bool sleeping)
    {
        if (!_active) return;
        _sleeping = sleeping;
        if (sleeping) Cancel();
        else TopologyChanged();
    }

    private void Schedule(TimeSpan? delay = null)
    {
        if (!_active || _timer is not null || _sleeping || _dragging.Count != 0) return;
        _timer = later(delay ?? Quiet, () =>
        {
            _timer = null;
            Reflow();
        });
    }

    private void Cancel()
    {
        _timer?.Dispose();
        _timer = null;
        CancelPlacement();
    }

    private void CancelPlacement()
    {
        _placing?.Dispose();
        _placing = null;
    }

    private void Reflow()
    {
        CancelPlacement();
        if (!_active || Blocked) return;
        var screens = windows.Screens();
        if (screens.Length == 0) return;
        // Windows moves windows before it says that the displays changed: another set of displays is that change.
        if (!_topologyPending && _screens.Length != 0 && !screens.Select(s => s.Key).SequenceEqual(_screens.Select(s => s.Key)))
        {
            _screens = screens;
            TopologyChanged();
            return;
        }
        var unchanged = !_topologyPending && screens.Select(s => (s.Key, s.Work)).SequenceEqual(_screens.Select(s => (s.Key, s.Work)));
        _screens = screens;
        mover.RestoreStoppedTiling(() => Blocked);

        foreach (var (window, tile) in _tiles.ToArray())
            if (windows.Identify(window) != tile.Id) Remove(window, restore: true);
        _floating.RemoveWhere(id => windows.Identify((nint)id.Handle) != id);
        foreach (var id in _away.Keys.Where(id => windows.Identify((nint)id.Handle) != id).ToArray()) _away.Remove(id);
        if (_paused)
        {
            RestorePending();
            return;
        }

        var ready = new HashSet<nint>();
        foreach (var window in desktop.Shown())
        {
            if (windows.Identify(window) is not { } id || _floating.Contains(id) || (windows.Traits(window, 0) & Unavailable) != 0)
                continue;
            if (!windows.Sizable(window) || !windows.CanTile(window) || shouldFloat?.Invoke(window) == true)
            {
                Remove(window, restore: true);
                continue;
            }
            // On another desktop, or Windows does not say (for a moment during a switch too): it keeps its slot.
            if (desktop.Read(window) is not { } app) continue;
            var existing = _tiles.GetValueOrDefault(window);
            if (unchanged && existing?.Space.Desktop == app.Desktop && MovedByKeys(window, existing, app.Monitor, screens))
            {
                PersonMoved(window);
                continue;
            }
            // A window refusing a tile may put itself on a different monitor, and Windows moves windows off a display that
            // goes. A tile keeps its display while that is connected, unless the window changes virtual desktop.
            var display = existing?.Space.Desktop == app.Desktop
                ? screens.FirstOrDefault(screen => screen.Key == existing.Space.Display)
                : default;
            var home = _away.TryGetValue(id, out var away)
                ? screens.FirstOrDefault(screen => screen.Key == away.Display && _choices.ContainsKey(screen.Key))
                : default;
            if (home.Handle != 0) display = home;
            if (display.Handle == 0) display = screens.FirstOrDefault(screen => screen.Handle == app.Monitor);
            if (existing is not null && screens.All(screen => screen.Key != existing.Space.Display))
                _away.TryAdd(id, (existing.Space.Display, _before.TryGetValue(window, out var left) && left.Id == id ? left.Place : null));
            if (display.Handle == 0 || !_choices.TryGetValue(display.Key, out var choice))
            {
                Remove(window, restore: true);
                continue;
            }

            var space = new Space(display.Key, app.Desktop);
            if (!_tiles.TryGetValue(window, out var tile) || tile.Space != space)
            {
                Remove(window, restore: false);
                _tiles[window] = tile = new(id, space);
                _layouts[space] = (_layouts.GetValueOrDefault(space) ?? new(choice.Layout)).Add(window);
                if (_before.TryGetValue(window, out var before) && before.Id == id)
                    _before[window] = (before.Id, space, before.Place);
            }
            if (home.Handle != 0)
            {
                _away.Remove(id);
                _return.Remove(id);
                // It may have been put back onto another display meanwhile: its place from before tiling is still the old one.
                if (away.Original is { } original)
                {
                    _before[window] = (id, space, original);
                    mover.Owe(window, original, MoveSource.Tiling);
                }
            }
            ready.Add(window);
        }
        _topologyPending = false;

        _views.Clear();
        foreach (var (space, layout) in _layouts)
        {
            var display = screens.FirstOrDefault(screen => screen.Key == space.Display);
            if (display.Handle == 0 || !_choices.TryGetValue(space.Display, out var choice)) continue;
            var visible = layout;
            foreach (var window in layout.Windows)
                if (!ready.Contains(window) || mover.Held(window, MoveSource.Tiling)) visible = visible.Remove(window);
            var view = MakeView(display, desktop.Dpi(display), visible, choice);
            foreach (var window in visible.Windows.Except(view.Layout.Windows))
            {
                var tile = _tiles[window];
                mover.Release(tile.Id, MoveSource.Tiling);
                tile.Attempts = 0;
                QueueReturn(tile.Id);
            }
            _views[space] = view;
        }

        RestorePending();
        var frames = _views.Values.SelectMany(view => view.Frames).ToArray();
        foreach (var (window, _) in frames) mover.Hold(window, MoveSource.Tiling);
        ApplyNext(frames, 0);
    }

    private void ApplyNext((nint Window, Int32Rect Bounds)[] frames, int at)
    {
        _placing = null;
        while (at < frames.Length && !Blocked)
        {
            var (window, target) = frames[at++];
            if (!Apply(window, target)) continue;
            // Give input and window events a chance to stop the batch between posted moves.
            if (at < frames.Length)
            {
                var next = at;
                _placing = later(BetweenMoves, () => ApplyNext(frames, next));
            }
            return;
        }
    }

    private static View MakeView(Display display, uint dpi, TilingLayouts visible, TilingChoice choice)
    {
        var minWidth = Math.Ceiling(200 * (dpi == 0 ? 1 : dpi / 96d));
        var minHeight = Math.Ceiling(150 * (dpi == 0 ? 1 : dpi / 96d));
        var frames = visible.Arrange(display.Work, choice.Gap, dpi);
        // Keep the earlier tiles. Waiting windows retain their slots and get a chance when space opens.
        while (visible.Windows.LastOrDefault() is var last && last != 0
            && (frames.Count != visible.Windows.Count()
                || frames.Any(tile => tile.Bounds.Width < minWidth || tile.Bounds.Height < minHeight)))
        {
            visible = visible.Remove(last);
            frames = visible.Arrange(display.Work, choice.Gap, dpi);
        }
        return new(display, dpi, visible, choice, frames);
    }

    private bool Apply(nint window, Int32Rect target)
    {
        if (!_tiles.TryGetValue(window, out var tile) || windows.Identify(window) != tile.Id || _return.Contains(tile.Id)
            || (windows.Traits(window, 0) & Unavailable) != 0 || shouldFloat?.Invoke(window) == true || desktop.Read(window) is null)
            return false;
        if (target != tile.Target)
        {
            tile.Target = target;
            tile.Attempts = 0;
            tile.Reached = false;
        }
        if (windows.Rects(window) is { } rects && WindowMover.Near(rects.Frame, target))
        {
            Reached(window, tile);
            return false;
        }
        if (tile.Attempts == Tries)
        {
            Float(window);
            return true;
        }
        if (!_before.ContainsKey(window) && windows.Place(window) is { } original)
            _before.Add(window, (tile.Id, tile.Space, original));
        var result = mover.Move(window, target, MoveSource.Tiling);
        if (result == MoveResult.Moved) Reached(window, tile);
        if (result is MoveResult.Moved or MoveResult.Failed) tile.Attempts++;
        if (result == MoveResult.Failed) Schedule();
        if (!mover.HasTilingJournal(tile.Id)) _before.Remove(window);
        return true;
    }

    private void Reached(nint window, Tile tile)
    {
        if (tile.Reached) return;
        tile.Reached = true;
        tile.ArrangedThere = windows.Arranged(window);
    }

    // Win+arrow and Win+Shift+arrow send no move event: a window in front that had its place and is now snapped by
    // Windows, or on another display, was moved by the person.
    private bool MovedByKeys(nint window, Tile tile, nint monitor, Display[] screens) =>
        tile.Reached && windows.Foreground() == window && !mover.Held(window, MoveSource.Tiling)
        && windows.Rects(window) is { } now && !WindowMover.Near(now.Frame, tile.Target)
        && (windows.Arranged(window) && !tile.ArrangedThere
            || screens.Any(screen => screen.Handle == monitor && screen.Key != tile.Space.Display));

    private void QueueReturn(WindowId id)
    {
        if (_before.TryGetValue((nint)id.Handle, out var before) && before.Id == id) _return.Add(id);
    }

    private void RestorePending()
    {
        if (_return.Count == 0) return;
        bool Returning(nint window) => !Blocked && _return.Any(id => id.Handle == window);
        mover.PutBack(MoveSource.Tiling, _before.ToDictionary(pair => pair.Key, pair => pair.Value.Place), Returning);
        foreach (var id in _return.ToArray())
        {
            if (mover.HasTilingJournal(id)) continue;
            _before.Remove((nint)id.Handle);
            _return.Remove(id);
        }
    }

    private void Remove(nint window, bool restore)
    {
        if (!_tiles.Remove(window, out var tile)) return;
        mover.Release(tile.Id, MoveSource.Tiling);
        var layout = _layouts[tile.Space].Remove(window);
        if (layout.Windows.Any()) _layouts[tile.Space] = layout;
        else _layouts.Remove(tile.Space);
        _views.Remove(tile.Space); // what is shown is no longer it: commands wait for the next layout
        if (restore) QueueReturn(tile.Id);
    }

    private void PersonMoved(nint window)
    {
        if (windows.Identify(window) is not { } id) return;
        _away.Remove(id);
        if (!Float(window) && !_before.ContainsKey(window)) return;
        _floating.Add(id);
        _before.Remove(window);
        _return.Remove(id);
        mover.ForgetTiling(id);
        Schedule();
    }

    internal bool Float(nint window)
    {
        if (!_tiles.TryGetValue(window, out var tile)) return false;
        _floating.Add(tile.Id);
        mover.Float(tile.Id);
        Remove(window, restore: false);
        Schedule();
        return true;
    }

    internal bool Retile(nint window)
    {
        if (windows.Identify(window) is not { } id || !_floating.Remove(id)) return false;
        Schedule();
        return true;
    }

    internal bool ChooseLayout(string display, TilingLayout layout)
    {
        if (!_choices.TryGetValue(display, out var current) || current.Layout == layout) return false;
        var choices = new Dictionary<string, TilingChoice>(_choices, _choices.Comparer) { [display] = current with { Layout = layout } };
        Configure(choices);
        return true;
    }

    private View? CurrentView(nint window) => !_paused && !Blocked && _tiles.TryGetValue(window, out var tile)
        && windows.Identify(window) == tile.Id && (windows.Traits(window, 0) & Unavailable) == 0 && _views.GetValueOrDefault(tile.Space) is { } view && view.Frames.Any(frame => frame.Window == window) ? view : null;

    private static nint Neighbour(View view, nint window, TilingDirection direction)
    {
        if (view.Choice.Layout != TilingLayout.Monocle)
            return view.Layout.Focus(window, direction, view.Display.Work, view.Choice.Gap, view.Dpi);
        var order = view.Frames.Select(tile => tile.Window).ToArray();
        if (order.Length < 2) return 0;
        int delta = direction is TilingDirection.Left or TilingDirection.Up ? -1 : 1;
        return order[(Array.IndexOf(order, window) + delta + order.Length) % order.Length];
    }

    internal bool Focus(nint window, TilingDirection direction)
    {
        if (CurrentView(window) is not { } view) return false;
        var target = Neighbour(view, window, direction);
        if (!_tiles.TryGetValue(target, out var tile) || windows.Identify(target) != tile.Id
            || (windows.Traits(target, 0) & Unavailable) != 0) return false;
        windows.Activate(target);
        return true;
    }

    internal bool Swap(nint window, TilingDirection direction)
    {
        if (CurrentView(window) is not { } view) return false;
        var target = Neighbour(view, window, direction);
        if (target == 0) return false;
        var space = _tiles[window].Space;
        _layouts[space] = _layouts[space].SwapWith(window, target);
        // The next press, before the windows have moved, starts from here.
        _views[space] = MakeView(view.Display, view.Dpi, view.Layout.SwapWith(window, target), view.Choice);
        Schedule();
        return true;
    }

    internal bool Resize(nint window, TilingDirection direction, double delta)
    {
        if (CurrentView(window) is not { } view) return false;
        var resized = view.Layout.Resize(window, direction, delta, view.Display.Work, view.Choice.Gap, view.Dpi);
        if (ReferenceEquals(resized, view.Layout)
            || MakeView(view.Display, view.Dpi, resized, view.Choice).Frames.Count != view.Frames.Count) return false;
        var space = _tiles[window].Space;
        _views[space] = MakeView(view.Display, view.Dpi, resized, view.Choice);
        foreach (var waiting in _layouts[space].Windows.Except(view.Layout.Windows)) resized = resized.Add(waiting);
        _layouts[space] = resized;
        Schedule();
        return true;
    }
}
