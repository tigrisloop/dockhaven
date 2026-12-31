using System.ComponentModel;
using System.Globalization;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>A button on a card: its name for the tooltip and Narrator, its icon and what it does.</summary>
internal sealed record LiveAction(string Name, string Icon, Action Run);

/// <summary>One card in the island.</summary>
/// <param name="Id">The same id replaces the card.</param>
/// <param name="Priority">The higher one comes first.</param>
internal sealed record LiveActivity(string Id, string Icon, string Title, int Priority)
{
    /// <summary>0 to 1, or none.</summary>
    public double? Progress { get; init; }

    /// <summary>A second, quieter line for what changes often (a step, a size so far): shown, never announced.</summary>
    public string? Detail { get; init; }

    /// <summary>What it is, without its state: a screen reader hears it with "ended". The title when none.</summary>
    public string? Name { get; init; }

    /// <summary>When it ends; the island shows the time left.</summary>
    public DateTimeOffset? Ends { get; init; }

    /// <summary>With <see cref="Ends"/>: the progress follows the clock, so the card need not be sent again every second.</summary>
    public TimeSpan? Length { get; init; }

    public IReadOnlyList<LiveAction> Actions { get; init; } = [];

    public double? ProgressAt(DateTimeOffset now) =>
        Ends is { } end && Length is { Ticks: > 0 } length ? Math.Clamp(1 - (end - now) / length, 0, 1) : Progress;
}

/// <summary>
/// The one service every feature shows its island card through. A feature calls <see cref="Show"/> and <see cref="Remove"/>;
/// while the island is off both do nothing and no source runs. A source starts listening and returns what stops it.
/// Used on the UI thread only.
/// </summary>
internal sealed class LiveActivities(params Func<LiveActivities, Action>[] sources)
{
    internal const int MostShown = 3;
    internal const int RunningTimer = 50, Transfer = 40, Download = 35, ClaudeSession = 30, PausedTimer = 20, Music = 10;

    private readonly Dictionary<string, LiveActivity> _cards = [];
    private readonly List<Action> _stops = [];

    internal static LiveActivities Shared { get; } = new(
        TimerCards.Start, SleepTimerCards.Start, Files.TransferCards.Start, DownloadCards.Source.Start, ClaudeCards.Source.Start);

    internal bool On { get; private set; }

    internal event Action? Changed;

    /// <summary>Every card: priority, then the soonest end (none last), then the id.</summary>
    internal IReadOnlyList<LiveActivity> Cards =>
        [.. _cards.Values.OrderByDescending(c => c.Priority).ThenBy(c => c.Ends ?? DateTimeOffset.MaxValue).ThenBy(c => c.Id, StringComparer.Ordinal)];

    /// <summary>The cards the island has room for, and how many more there are ("+N").</summary>
    internal (IReadOnlyList<LiveActivity> Shown, int More) Top()
    {
        var all = Cards;
        return ([.. all.Take(MostShown)], Math.Max(0, all.Count - MostShown));
    }

    /// <summary>The island came on or went off.</summary>
    internal void Turn(bool on)
    {
        if (On == on) return;
        On = on;
        if (on)
        {
            foreach (var start in sources)
            {
                try { _stops.Add(start(this)); }
                catch (Exception ex) // the others still start, and are stopped with the island
                {
                    AppLog.Write($"Island source {start.Method.DeclaringType?.Name}.{start.Method.Name} could not start: {ex.GetType().Name}");
                }
            }
            return;
        }
        foreach (var stop in _stops) stop();
        _stops.Clear();
        _cards.Clear();
        Changed?.Invoke();
    }

    internal void Show(LiveActivity card)
    {
        if (!On) return;
        _cards[card.Id] = card;
        Changed?.Invoke();
    }

    internal void Remove(string id)
    {
        if (_cards.Remove(id)) Changed?.Invoke();
    }

    /// <summary>What a screen reader should hear: new cards, new titles and ended cards, never the passing time. <paramref name="said"/> keeps what was heard.</summary>
    internal static IReadOnlyList<string> News(Dictionary<string, LiveActivity> said, IReadOnlyList<LiveActivity> cards)
    {
        var news = new List<string>();
        foreach (var card in cards)
        {
            var old = said.GetValueOrDefault(card.Id);
            said[card.Id] = card;
            if (old?.Title != card.Title) news.Add(card.Title);
        }
        foreach (var (id, card) in said.Where(s => cards.All(c => c.Id != s.Key)).ToList())
        {
            said.Remove(id);
            news.Add(UiText.Format("LiveActivitiesEnded", card.Name ?? card.Title));
        }
        return news;
    }

    /// <summary>"4:05" or "1:00:00", rounded up: it reads 0:01 until the very end.</summary>
    internal static string TimeLeft(TimeSpan left)
    {
        var seconds = (int)Math.Ceiling(Math.Max(0, left.TotalSeconds) - 0.0001);
        return seconds >= 3600
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}");
    }
}

/// <summary>
/// A source with a switch of its own. Its watcher exists while the island and the switch are both on, and rests while nothing
/// can be seen (the island hidden, the session locked, the display off): its cards stay and are brought up to date afterwards.
/// </summary>
/// <param name="prefix">What the ids of its cards start with: they go when it is switched off.</param>
/// <param name="make">Builds a watcher: how to start it and how to rest it.</param>
internal sealed class WatchedCards(string prefix, Func<LiveActivities, (Action Watch, Action Pause)> make)
{
    private LiveActivities? _board;
    private (Action Watch, Action Pause)? _watcher;
    private bool _on, _seen = true, _watching;

    /// <summary>How the watcher is built: a test puts its own here, so that no real folder is watched.</summary>
    internal Func<LiveActivities, (Action Watch, Action Pause)> Make { get; set; } = make;

    internal bool Watching => _watching;

    internal bool On
    {
        set { _on = value; Apply(); }
    }

    internal bool Seen
    {
        set { _seen = value; Apply(); }
    }

    /// <summary>The island came on. Returns what tells it that the island went off.</summary>
    internal Action Start(LiveActivities board)
    {
        _board = board;
        Apply();
        return () => { _board = null; Apply(); };
    }

    private void Apply()
    {
        var watch = _board is not null && _on && _seen;
        try
        {
            if (_watching && !watch)
            {
                _watching = false;
                _watcher!.Value.Pause();
            }
            if (_board is null || !_on)
            {
                _watcher = null;
                foreach (var card in _board?.Cards.Where(c => c.Id.StartsWith(prefix, StringComparison.Ordinal)) ?? [])
                    _board!.Remove(card.Id);
            }
            else if (watch && !_watching)
            {
                _watcher ??= Make(_board);
                _watching = true;
                _watcher.Value.Watch();
            }
        }
        catch (Exception ex) // one watcher that cannot start must not take the island with it
        {
            AppLog.Write($"Island source {prefix} could not start: {ex.GetType().Name}");
        }
    }
}

/// <summary>The first source: the focus timer and every started countdown.</summary>
internal static class TimerCards
{
    private const string CountdownPrefix = "countdown:", FocusId = "focus";

    internal static Action Start(LiveActivities board) =>
        Start(board, changed => SystemEvents.TimeChanged += changed, changed => SystemEvents.TimeChanged -= changed);

    internal static Action Start(LiveActivities board, Action<EventHandler> listen, Action<EventHandler> forget)
    {
        void Counting()
        {
            var running = Countdowns.All;
            foreach (var card in board.Cards.Where(c => c.Id.StartsWith(CountdownPrefix, StringComparison.Ordinal)))
                if (running.All(c => CountdownPrefix + c.Id != card.Id)) board.Remove(card.Id);
            foreach (var countdown in running) board.Show(Card(countdown));
        }
        void Focus()
        {
            if (FocusTimer.Started) board.Show(FocusCard());
            else board.Remove(FocusId);
        }
        void FocusChanged(object? sender, EventArgs e) => Focus();
        void LanguageChanged(object? sender, PropertyChangedEventArgs e)
        {
            Counting();
            Focus();
        }

        // A countdown does not follow the PC's clock, its card's end is a time of day: worked out again when the clock is set.
        var ui = Dispatcher.CurrentDispatcher;
        void TimeChanged(object? sender, EventArgs e)
        {
            if (ui.CheckAccess()) Counting();
            else ui.BeginInvoke(Counting);
        }

        listen(TimeChanged);
        Countdowns.Changed += Counting;
        FocusTimer.Changed += FocusChanged;
        UiText.Current.PropertyChanged += LanguageChanged;
        Counting();
        Focus();
        return () =>
        {
            Countdowns.Changed -= Counting;
            FocusTimer.Changed -= FocusChanged;
            UiText.Current.PropertyChanged -= LanguageChanged;
            forget(TimeChanged);
        };
    }

    private static LiveActivity Card(Countdown countdown) => Timed(
        CountdownPrefix + countdown.Id, "IconTimer", UiText.Format("StopwatchCountdownLabel", (int)countdown.Length.TotalMinutes),
        countdown.Running, countdown.Remaining, countdown.Length,
        new(UiText.Get("StopwatchStartPause"), countdown.Running ? "GlyphPause" : "GlyphPlay", countdown.Toggle),
        new(UiText.Get("StopwatchReset"), "IconRotate", countdown.Reset));

    private static LiveActivity FocusCard() => Timed(
        FocusId, FocusTimer.OnBreak ? "IconLeaf" : "IconTimer",
        UiText.Get(FocusTimer.OnBreak ? "FocusOnBreak" : FocusTimer.Running ? "FocusRunning" : "FocusLabel"),
        FocusTimer.Running, FocusTimer.Remaining, FocusTimer.PhaseLength,
        new(UiText.Get("FocusStartPause"), FocusTimer.Running ? "GlyphPause" : "GlyphPlay", FocusTimer.Toggle),
        new(UiText.Get("FocusReset"), "IconRotate", FocusTimer.Reset));

    /// <summary>A running timer has an end; a paused one says so, with the time left, in its title.</summary>
    private static LiveActivity Timed(string id, string icon, string name, bool running, TimeSpan left, TimeSpan length, params LiveAction[] actions) => running
        ? new(id, icon, name, LiveActivities.RunningTimer) { Ends = DateTimeOffset.Now + left, Length = length, Actions = actions }
        : new(id, icon, UiText.Format("LiveActivitiesPaused", name, LiveActivities.TimeLeft(left)), LiveActivities.PausedTimer)
        {
            Name = name,
            Progress = Math.Clamp(1 - left / length, 0, 1),
            Actions = actions
        };
}
