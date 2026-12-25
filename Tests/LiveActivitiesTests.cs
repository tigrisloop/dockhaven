using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class LiveActivitiesTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly List<LiveActivities> _boards = [];
    private TimeSpan _now;

    public LiveActivitiesTests() => UiText.Current.SetLanguage(Models.AppLanguage.English);

    public void Dispose()
    {
        foreach (var board in _boards) board.Turn(false);
        foreach (var countdown in Countdowns.All.ToList()) countdown.Reset();
        FocusTimer.Reset();
    }

    private static LiveActivity Card(string id, int priority = LiveActivities.RunningTimer, int? seconds = null) =>
        new(id, "IconTimer", id, priority) { Ends = seconds is { } s ? Noon.AddSeconds(s) : null };

    private LiveActivities On(params Func<LiveActivities, Action>[] sources)
    {
        var board = new LiveActivities(sources);
        _boards.Add(board);
        board.Turn(true);
        return board;
    }

    private Countdown Start(string id, int minutes, Action? ring = null)
    {
        var countdown = Countdowns.Get(id, TimeSpan.FromMinutes(minutes), ring ?? (() => { }), () => _now);
        countdown.Start();
        return countdown;
    }

    [Fact]
    public void CardsAreOrderedByPriorityThenTheSoonestEndThenTheId()
    {
        var board = On();
        board.Show(Card("paused", LiveActivities.PausedTimer, 5));
        board.Show(Card("late", seconds: 600));
        board.Show(Card("endless"));
        board.Show(Card("soon", seconds: 60));
        board.Show(Card("also-endless"));
        board.Show(Card("urgent", LiveActivities.RunningTimer + 1, 900));

        Assert.Equal(["urgent", "soon", "late", "also-endless", "endless", "paused"], board.Cards.Select(c => c.Id));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(2, 2, 0)]
    [InlineData(3, 3, 0)]
    [InlineData(4, 3, 1)]
    [InlineData(9, 3, 6)]
    public void ThreeCardsShowAndTheRestAreCounted(int cards, int shown, int more)
    {
        var board = On();
        for (var i = 0; i < cards; i++) board.Show(Card("card" + i, seconds: 100 - i));

        var top = board.Top();

        Assert.Equal(shown, top.Shown.Count);
        Assert.Equal(more, top.More);
        Assert.Equal(board.Cards.Take(shown), top.Shown);
    }

    [Fact]
    public void ACardWithTheSameIdReplacesTheOldOneAndRemovingItLeavesNothing()
    {
        var board = On();
        var changes = 0;
        board.Changed += () => changes++;

        board.Show(Card("a"));
        board.Show(Card("a") with { Title = "new" });
        Assert.Equal("new", Assert.Single(board.Cards).Title);
        board.Remove("a");
        board.Remove("a");

        Assert.Empty(board.Cards);
        Assert.Equal(3, changes); // removing what is not there is no change
    }

    [Fact]
    public void WithTheIslandOffNoSourceRunsAndNoCardIsKept()
    {
        int started = 0, stopped = 0;
        var board = new LiveActivities(b => { started++; b.Show(Card("from-source")); return () => stopped++; });
        board.Show(Card("early"));
        Assert.Equal(0, started);
        Assert.Empty(board.Cards);

        board.Turn(true);
        board.Turn(true);
        Assert.Equal(1, started);
        Assert.Equal("from-source", Assert.Single(board.Cards).Id);

        board.Turn(false);
        board.Turn(false);
        Assert.Equal(1, stopped);
        Assert.Empty(board.Cards);
        board.Show(Card("late"));
        Assert.Empty(board.Cards);
    }

    [Fact]
    public void ACountdownRunsAndRingsOnceWithTheIslandOff()
    {
        var board = new LiveActivities(TimerCards.Start);
        var rang = 0;
        var countdown = Start("a", 5, () => rang++);

        _now = TimeSpan.FromMinutes(2);
        Assert.Equal(TimeSpan.FromMinutes(3), countdown.Remaining);
        _now = TimeSpan.FromMinutes(5);
        countdown.Elapsed();
        countdown.Elapsed();

        Assert.Equal(1, rang);
        Assert.False(countdown.Started);
        Assert.Equal(TimeSpan.FromMinutes(5), countdown.Remaining);
        Assert.Empty(Countdowns.All);
        Assert.Empty(board.Cards);
    }

    [Fact]
    public void TheRealAlarmRings() => Sta.Run(() =>
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var limit = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        limit.Tick += (_, _) => frame.Continue = false;
        limit.Start();
        var rang = false;
        var countdown = Countdowns.Get("real", TimeSpan.FromMilliseconds(50), () => { rang = true; frame.Continue = false; });
        countdown.Start();

        System.Windows.Threading.Dispatcher.PushFrame(frame);

        limit.Stop();
        Assert.True(rang);
        Assert.False(countdown.Started);
        System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
    });

    [Fact]
    public void AnAlarmThatComesTooSoonDoesNotRing()
    {
        var rang = 0;
        var countdown = Start("a", 1, () => rang++);
        _now = TimeSpan.FromSeconds(59);

        countdown.Elapsed();

        Assert.Equal(0, rang);
        Assert.True(countdown.Running);
    }

    [Fact]
    public void APausedCountdownKeepsItsTimeAndIsFoundAgainByItsId()
    {
        var countdown = Start("a", 10);
        _now = TimeSpan.FromMinutes(4);
        countdown.Toggle();
        _now = TimeSpan.FromMinutes(30);

        Assert.Same(countdown, Countdowns.Get("a", TimeSpan.FromMinutes(1), () => { }));
        Assert.Equal(TimeSpan.FromMinutes(6), countdown.Remaining);
        countdown.Toggle();
        _now = TimeSpan.FromMinutes(33);
        Assert.Equal(TimeSpan.FromMinutes(3), countdown.Remaining);
    }

    [Fact]
    public void ACountdownThatWasNeverStartedIsNotListed()
    {
        var idle = Countdowns.Get("preview", TimeSpan.FromMinutes(5), () => { });
        idle.Reset();
        idle.Pause();

        Assert.Empty(Countdowns.All);
        Assert.Equal(TimeSpan.FromMinutes(5), idle.Remaining);
    }

    [Fact]
    public void ACountdownHasACardWhileItIsStartedAndTheCardCanStopIt()
    {
        var board = On(TimerCards.Start);
        Assert.Empty(board.Cards);
        var before = DateTimeOffset.Now;

        var countdown = Start("a", 5);

        var card = Assert.Single(board.Cards);
        Assert.Equal(UiText.Format("StopwatchCountdownLabel", 5), card.Title);
        Assert.InRange(card.Ends!.Value, before.AddMinutes(5), DateTimeOffset.Now.AddMinutes(5));
        Assert.Equal(LiveActivities.RunningTimer, card.Priority);

        _now = TimeSpan.FromMinutes(1);
        card.Actions[0].Run(); // pause
        var paused = Assert.Single(board.Cards);
        Assert.False(countdown.Running);
        Assert.Null(paused.Ends);
        Assert.Equal(UiText.Format("StopwatchCountdownLabel", 5), paused.Name); // "ended" says this, not "paused, 4:00 left"
        Assert.Equal(LiveActivities.PausedTimer, paused.Priority);
        Assert.Equal(0.2, paused.Progress!.Value, 3);
        Assert.Equal(UiText.Format("LiveActivitiesPaused", UiText.Format("StopwatchCountdownLabel", 5), "4:00"), paused.Title);

        paused.Actions[1].Run(); // reset
        Assert.Empty(board.Cards);
        Assert.False(countdown.Started);
    }

    [Fact]
    public void AListenerThatThrowsDoesNotSilenceTheAlarm()
    {
        var rang = 0;
        var countdown = Start("a", 1, () => rang++);
        void Broken() => throw new InvalidOperationException("broken card");
        _now = TimeSpan.FromMinutes(1);
        Countdowns.Changed += Broken;
        try { Assert.Throws<InvalidOperationException>(countdown.Elapsed); }
        finally { Countdowns.Changed -= Broken; }

        Assert.Equal(1, rang);
    }

    [Fact]
    public void ASourceThatThrowsIsLoggedAndTheOthersStillStop()
    {
        var stopped = 0;
        Func<LiveActivities, Action> good = _ => () => stopped++;

        var board = On(good, BrokenSource, good);
        board.Turn(false);

        Assert.Equal(2, stopped);
        var log = System.IO.File.ReadAllText(System.IO.Path.Combine(Dockhaven.App.DataDirectory, "app.log"));
        Assert.Contains(nameof(BrokenSource), log);
        Assert.DoesNotContain("private words", log);
    }

    private static Action BrokenSource(LiveActivities board) => throw new InvalidOperationException("private words");

    [Fact]
    public void ACountdownCardFollowsAChangedPcClockAndStopsListeningWithTheIsland()
    {
        EventHandler? clockSet = null;
        var board = On(b => TimerCards.Start(b, h => clockSet += h, h => clockSet -= h));
        Start("a", 10);
        _now = TimeSpan.FromMinutes(5); // as if the PC's time had moved on while the countdown's clock did not

        clockSet?.Invoke(null, EventArgs.Empty);

        Assert.InRange(Assert.Single(board.Cards).Ends!.Value, DateTimeOffset.Now.AddMinutes(4), DateTimeOffset.Now.AddMinutes(5));
        board.Turn(false);
        Assert.Null(clockSet);
    }

    [Fact]
    public void TurningTheIslandOnShowsWhatAlreadyRuns()
    {
        Start("a", 5);
        FocusTimer.Start();

        var board = On(TimerCards.Start);

        Assert.Equal(["countdown:a", "focus"], board.Cards.Select(c => c.Id).Order());
        board.Turn(false);
        Start("b", 1);
        Assert.Empty(board.Cards);
    }

    [Fact]
    public void TheFocusTimerHasACardFromStartToReset()
    {
        var board = On(TimerCards.Start);
        Assert.Empty(board.Cards);

        FocusTimer.Start();
        var card = Assert.Single(board.Cards);
        Assert.Equal("focus", card.Id);
        Assert.Equal(UiText.Get("FocusRunning"), card.Title);
        Assert.NotNull(card.Ends);

        card.Actions[0].Run(); // pause
        Assert.False(FocusTimer.Running);
        Assert.Null(Assert.Single(board.Cards).Ends);

        board.Cards[0].Actions[1].Run(); // reset
        Assert.Empty(board.Cards);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(0.2, "0:01")]
    [InlineData(59, "0:59")]
    [InlineData(300, "5:00")]
    [InlineData(3599.5, "1:00:00")]
    [InlineData(3661, "1:01:01")]
    [InlineData(-3, "0:00")]
    public void TimeLeftIsRoundedUpToWholeSeconds(double seconds, string shown) =>
        Assert.Equal(shown, LiveActivities.TimeLeft(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void ProgressFollowsTheClockWhenTheCardHasAnEndAndALength()
    {
        var card = Card("a", seconds: 75) with { Length = TimeSpan.FromSeconds(100) };

        Assert.Equal(0.25, card.ProgressAt(Noon)!.Value, 3);
        Assert.Equal(1, card.ProgressAt(Noon.AddHours(1))!.Value, 3);
        Assert.Null(Card("b").ProgressAt(Noon));
        Assert.Equal(0.5, (Card("c") with { Progress = 0.5 }).ProgressAt(Noon));
    }

    [Fact]
    public void OnlyNewCardsNewTitlesAndEndedCardsAreAnnounced()
    {
        var said = new Dictionary<string, LiveActivity>();
        Assert.Equal(["a", "b"], LiveActivities.News(said, [Card("a"), Card("b")]));
        Assert.Empty(LiveActivities.News(said, [Card("b", seconds: 4), Card("a", seconds: 9)])); // time and order alone are not news
        Assert.Equal(["a paused"], LiveActivities.News(said, [Card("a") with { Title = "a paused" }, Card("b")]));
        Assert.Equal([UiText.Format("LiveActivitiesEnded", "b")], LiveActivities.News(said, [Card("a") with { Title = "a paused" }]));
        Assert.Empty(LiveActivities.News(said, [Card("a") with { Title = "a paused" }]));
    }
}
