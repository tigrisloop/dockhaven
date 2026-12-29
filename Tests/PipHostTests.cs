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
        pc.Turn();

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
        pc.Turn();

        Assert.True(view.Closed);
        Assert.Single(pc.Reports);
    }

    [Fact]
    public void WindowsThatCloseTogetherAreNamedInOneNote()
    {
        var pc = new Pc();
        foreach (var window in new[] { 10, 11, 12 }) pc.Host.Open(window);

        pc.Raise(WindowEvents.Destroy, 10);
        pc.Raise(WindowEvents.Destroy, 11);
        Assert.Empty(pc.Reports); // each note would replace the one before it
        pc.Turn();
        Assert.Equal([("Pip_SourcesClosed", "Window 10, Window 11")], pc.Reports);

        pc.Reports.Clear();
        pc.Raise(WindowEvents.Destroy, 12);
        pc.Turn();
        Assert.Equal([("Pip_SourceClosed", "Window 12")], pc.Reports);
    }

    [Fact]
    public void ALongTitleIsCutSoThatTheNotesLastWordsStayInSight()
    {
        var pc = new Pc { Titles = { [10] = "How to repair a phone screen - YouTube - Google Chrome" } };
        pc.Host.Open(10);
        pc.Raise(WindowEvents.Destroy, 10);
        pc.Turn();

        var title = pc.Reports.Single().Title!;
        Assert.Equal("How to repair\u2026\u200E", title);
    }

    [Theory]
    [InlineData("Notepad", "Notepad")]
    [InlineData("Exactly 14 cha", "Exactly 14 cha")]
    [InlineData("", "")]
    // Whole characters only: a family of five code points, a flag and a letter with two marks are one each.
    [InlineData("abcdefghijklm\U0001F468\u200D\U0001F469\u200D\U0001F467xyz", "abcdefghijklm\U0001F468\u200D\U0001F469\u200D\U0001F467\u2026\u200E")]
    [InlineData("abcdefghijklm\U0001F1EE\U0001F1F6xyz", "abcdefghijklm\U0001F1EE\U0001F1F6\u2026\u200E")]
    [InlineData("abcdefghijklme\u0301\u0323xyz", "abcdefghijklme\u0301\u0323\u2026\u200E")]
    // A Chinese, Japanese or Korean character is about twice as wide, so half as many fit.
    [InlineData("\u4FEE\u7406\u624B\u673A\u5C4F\u5E55\u7684\u65B9\u6CD5\u6559\u7A0B", "\u4FEE\u7406\u624B\u673A\u5C4F\u5E55\u7684\u2026\u200E")]
    [InlineData("\uC218\uB9AC \uBC29\uBC95", "\uC218\uB9AC \uBC29\uBC95")]
    // The dots, or a bracket, stay with the title's own direction inside a note of the other one.
    [InlineData("Report (final)", "Report (final)\u200E")]
    [InlineData("(3) Inbox", "\u200E(3) Inbox")]
    [InlineData("\u0645\u0631\u062D\u0628\u0627 (1)", "\u0645\u0631\u062D\u0628\u0627 (1)\u200F")]
    public void ATitleInANote(string title, string shown) => Assert.Equal(shown, PipHost.Short(title));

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

    /// <summary>Release review finding 8: a note nobody asked for does not come over a full-screen app.</summary>
    [Fact]
    public void AClosedSourceIsNotToldOverAFullScreenApp()
    {
        var pc = new Pc { FullScreen = true };
        pc.Host.Open(10);
        pc.Gone.Add(10);
        pc.Raise(WindowEvents.Destroy, 10);
        pc.Turn();
        Assert.Empty(pc.Host.Items);
        Assert.Empty(pc.Reports);

        pc.FullScreen = false;
        pc.Host.Open(11);
        pc.Gone.Add(11);
        pc.Raise(WindowEvents.Destroy, 11);
        pc.Turn();
        Assert.Equal([("Pip_SourceClosed", "Window 11")], pc.Reports); // the one from before is not told now
    }

    private sealed class View(nint source, PipCorner corner, string title) : IPipView
    {
        public nint Source => source;
        public string Title => title;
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
        public bool FullScreen { get; set; }
        internal readonly HashSet<nint> Gone = [], Iconic = [], Invisible = [], Refused = [];
        internal readonly List<(string Key, string? Title)> Reports = [];
        internal bool RefuseHooks;
        private readonly Dictionary<nint, (uint First, uint Last, WindowEvents.Callback Callback)> _hooks = [];
        private Action? _pause;
        private readonly List<Action> _waiting = [];
        internal readonly Dictionary<nint, string> Titles = [];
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
        public IPipView? Create(nint source, PipCorner corner) => Refused.Contains(source) ? null
            : new View(source, corner, Titles.GetValueOrDefault(source, "Window " + source));
        public void Report(string key, string? title) => Reports.Add((key, title));
        public void Later(Action action) => _waiting.Add(action);

        /// <summary>What was put off runs now.</summary>
        internal void Turn()
        {
            var waiting = _waiting.ToArray();
            _waiting.Clear();
            foreach (var action in waiting) action();
        }

        public IDisposable WatchPause(Action changed)
        {
            _pause += changed;
            return new Off(() => _pause -= changed);
        }

        private sealed class Off(Action off) : IDisposable { public void Dispose() => off(); }
    }
}
