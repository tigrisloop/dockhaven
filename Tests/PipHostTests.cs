using System.Windows;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class PipHostTests
{
    [Fact]
    public void NothingIsHeardUntilAWindowIsPinnedAndNothingAfterTheLastOne()
    {
        var pc = new Pc();
        Assert.Equal(0, pc.Hooks);
        Assert.Equal(0, pc.PauseListeners);

        var view = pc.Host.Open(10)!;
        Assert.True(pc.Hooks > 0);
        Assert.Equal(1, pc.PauseListeners);
        Assert.Equal(PipState.Live, ((View)view).State);

        pc.Host.Close(view);
        Assert.Equal(0, pc.Hooks);
        Assert.Equal(0, pc.PauseListeners);
        Assert.True(((View)view).Closed);
        Assert.Empty(pc.Reports);
    }

    [Fact]
    public void TheWindowClosedByItsOwnButtonIsForgotten()
    {
        var pc = new Pc();
        var view = (View)pc.Host.Open(10)!;

        view.Close();

        Assert.Empty(pc.Host.Items);
        Assert.Equal(0, pc.Hooks);
    }

    [Fact]
    public void ADestroyedSourceClosesItsPictureWithANote()
    {
        var pc = new Pc();
        var view = (View)pc.Host.Open(10)!;
        var other = (View)pc.Host.Open(11)!;

        pc.Raise(WindowEvents.Destroy, 10);

        Assert.True(view.Closed);
        Assert.False(other.Closed);
        Assert.Equal([("Pip_SourceClosed", "Window 10")], pc.Reports);
        Assert.Equal([other], pc.Host.Items);
    }

    [Fact]
    public void ASourceThatDiedWithoutAWordIsNoticedWhenAnotherWindowComesToTheFront()
    {
        var pc = new Pc();
        var view = (View)pc.Host.Open(10)!;
        pc.Gone.Add(10);

        pc.Raise(WindowEvents.Foreground, 99);

        Assert.True(view.Closed);
        Assert.Single(pc.Reports);
    }

    [Fact]
    public void AMinimizedOrHiddenSourceStaysPinnedAndSaysSo()
    {
        var pc = new Pc();
        var view = (View)pc.Host.Open(10)!;

        pc.Iconic.Add(10);
        pc.Raise(WindowEvents.MinimizeStart, 10);
        Assert.Equal(PipState.Minimized, view.State);

        pc.Iconic.Clear();
        pc.Invisible.Add(10);
        pc.Raise(WindowEvents.Hide, 10);
        Assert.Equal(PipState.Hidden, view.State);

        pc.Invisible.Clear();
        pc.Raise(WindowEvents.Show, 10);
        Assert.Equal(PipState.Live, view.State);
        Assert.False(view.Closed);
        Assert.Empty(pc.Reports);
    }

    [Fact]
    public void AMovedSourceIsLookedAtAndOtherWindowsAreNot()
    {
        var pc = new Pc();
        var view = (View)pc.Host.Open(10)!;
        var updates = view.Updates;

        pc.Raise(WindowEvents.LocationChange, 55);
        Assert.Equal(updates, view.Updates);
        pc.Raise(WindowEvents.LocationChange, 10);
        Assert.Equal(updates + 1, view.Updates);
    }

    [Fact]
    public void ALockedSessionDropsThePicturesUntilItIsBack()
    {
        var pc = new Pc();
        var view = (View)pc.Host.Open(10)!;

        pc.Pause(true);
        Assert.Equal(PipState.Asleep, view.State);
        pc.Pause(false);
        Assert.Equal(PipState.Live, view.State);
    }

    [Fact]
    public void AtMostFourWindowsEachInACornerOfItsOwn()
    {
        var pc = new Pc();
        for (var window = 1; window <= PipHost.Limit; window++) Assert.NotNull(pc.Host.Open(window));
        Assert.Equal(4, PipHost.Limit);
        Assert.Equal(4, pc.Host.Items.Select(view => view.Corner).Distinct().Count());

        Assert.Null(pc.Host.Open(5));
        Assert.Equal("Pip_Limit", pc.Reports.Single().Key);
        Assert.Same(pc.Host.Items[0], pc.Host.Open(1)); // asked again for a pinned window: the same one
    }

    [Fact]
    public void WhatCannotBePinnedSaysSo()
    {
        var pc = new Pc();
        pc.Gone.Add(7);
        pc.Refused.Add(8);

        Assert.Null(pc.Host.Open(0));
        Assert.Null(pc.Host.Open(7));
        Assert.Null(pc.Host.Open(8));
        Assert.Equal(["Pip_Failed", "Pip_Failed", "Pip_Failed"], pc.Reports.Select(report => report.Key));
        Assert.Equal(0, pc.Hooks);
    }

    [Fact]
    public void WithoutTheEventsNothingIsPinned()
    {
        var pc = new Pc { RefuseHooks = true };

        Assert.Null(pc.Host.Open(10));
        Assert.Empty(pc.Host.Items);
        Assert.Equal(0, pc.PauseListeners);
        Assert.Equal("Pip_Failed", pc.Reports.Single().Key);
    }

    [Fact]
    public void TheShortcutOpensAndClosesAndTheOtherOneIsAlwaysTheWayBackFromClickThrough()
    {
        var pc = new Pc();
        pc.Host.ToggleClickThrough();
        Assert.Equal("Pip_None", pc.Reports.Single().Key);
        pc.Reports.Clear();

        pc.Host.Toggle(10);
        pc.Host.Toggle(11);
        Assert.Equal(2, pc.Host.Items.Count);
        pc.Host.SetClickThrough(pc.Host.Items[0], true);
        Assert.Equal("Pip_ClickHint", pc.Reports.Single().Key);

        pc.Host.ToggleClickThrough(); // one of them lets clicks through: all take them again
        Assert.All(pc.Host.Items, view => Assert.False(view.ClickThrough));
        pc.Host.ToggleClickThrough();
        Assert.All(pc.Host.Items, view => Assert.True(view.ClickThrough));

        pc.Host.Toggle(10);
        pc.Host.Toggle(11);
        Assert.Empty(pc.Host.Items);
    }

    private sealed class View(nint source, PipCorner corner) : IPipView
    {
        public nint Source => source;
        public string Title => "Window " + source;
        public PipCorner Corner { get; private set; } = corner;
        public bool ClickThrough { get; set; }
        public int Alpha { get; set; } = 100;
        public Rect? Area { get; set; }
        public event Action? Gone;
        internal PipState State;
        internal int Updates;
        internal bool Closed;
        public void Update(PipState state) => (State, Updates) = (state, Updates + 1);
        public void MoveTo(PipCorner to) => Corner = to;
        public void Close() { if (Closed) return; Closed = true; Gone?.Invoke(); }
    }

    private sealed class Pc : IPipSystem
    {
        internal readonly HashSet<nint> Gone = [], Iconic = [], Invisible = [], Refused = [];
        internal readonly List<(string Key, string? Title)> Reports = [];
        internal bool RefuseHooks;
        private readonly Dictionary<nint, (uint First, uint Last, WindowEvents.Callback Callback)> _hooks = [];
        private Action? _pause;
        private nint _next;

        internal PipHost Host { get; }

        internal Pc()
        {
            var events = new WindowEvents((first, last, callback, _) =>
            {
                if (RefuseHooks) return 0;
                _hooks[++_next] = (first, last, callback);
                return _next;
            }, handle => _hooks.Remove(handle), window => window);
            Host = new PipHost(events, this);
        }

        internal int Hooks => _hooks.Count;
        internal int PauseListeners => _pause?.GetInvocationList().Length ?? 0;
        public bool Paused { get; private set; }

        internal void Pause(bool paused) { Paused = paused; _pause?.Invoke(); }

        internal void Raise(uint kind, nint window)
        {
            foreach (var hook in _hooks.Values.Where(hook => kind >= hook.First && kind <= hook.Last).ToArray())
                hook.Callback(0, kind, window, 0, 0, 0, 0);
        }

        public bool Exists(nint window) => !Gone.Contains(window);
        public bool Minimized(nint window) => Iconic.Contains(window);
        public bool Shown(nint window) => !Invisible.Contains(window);
        public IPipView? Create(nint source, PipCorner corner) => Refused.Contains(source) ? null : new View(source, corner);
        public void Report(string key, string? title) => Reports.Add((key, title));

        public IDisposable WatchPause(Action changed)
        {
            _pause += changed;
            return new Off(() => _pause -= changed);
        }

        private sealed class Off(Action off) : IDisposable { public void Dispose() => off(); }
    }
}
