using System.Diagnostics;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// One countdown. Its end and its alarm live here, not in the widget that started it: it rings whether anyone looks or not,
/// with the island on or off. It is listed in <see cref="Countdowns.All"/> only from start until it rings or is reset.
/// </summary>
internal sealed class Countdown(string id, TimeSpan length, Action ring, Func<TimeSpan>? clock = null)
{
    private readonly Func<TimeSpan> _clock = clock ?? (() => Stopwatch.GetElapsedTime(0)); // does not jump when the clock is set
    private DispatcherTimer? _alarm;
    private TimeSpan _left = length, _endsAt;

    internal string Id { get; } = id;
    internal TimeSpan Length { get; } = length;
    internal bool Running { get; private set; }

    /// <summary>Running, or paused part-way: there is something to reset.</summary>
    internal bool Started { get; private set; }

    internal TimeSpan Remaining
    {
        get
        {
            var left = Running ? _endsAt - _clock() : _left;
            return left < TimeSpan.Zero ? TimeSpan.Zero : left;
        }
    }

    internal void Toggle()
    {
        if (Running) Pause();
        else Start();
    }

    internal void Start()
    {
        if (Running) return;
        if (_left <= TimeSpan.Zero) _left = Length;
        _endsAt = _clock() + _left;
        Running = Started = true;
        Arm(_left);
        Countdowns.Keep(this);
    }

    internal void Pause()
    {
        if (!Running) return;
        _left = Remaining;
        Running = false;
        _alarm?.Stop();
        Countdowns.Raise();
    }

    /// <summary>Back to the full length, stopped.</summary>
    internal void Reset()
    {
        if (!Started) return;
        Running = Started = false;
        _left = Length;
        _alarm?.Stop();
        Countdowns.Drop(this);
    }

    /// <summary>The alarm went off.</summary>
    internal void Elapsed()
    {
        if (!Running) return;
        var left = Remaining;
        if (left > TimeSpan.Zero)
        {
            Arm(left); // it came too soon
            return;
        }
        try { Reset(); } // tells the listeners: one that throws must not silence the alarm
        finally { ring(); }
    }

    private void Arm(TimeSpan wait)
    {
        if (_alarm is null)
        {
            _alarm = new DispatcherTimer(DispatcherPriority.Normal);
            _alarm.Tick += (_, _) => Elapsed();
        }
        _alarm.Stop();
        _alarm.Interval = wait;
        _alarm.Start();
    }
}

/// <summary>Every countdown that is started, by the id of what started it. Used on the UI thread only.</summary>
internal static class Countdowns
{
    private static readonly List<Countdown> Started = [];

    /// <summary>A countdown started, paused or ended. Not raised while one only counts.</summary>
    internal static event Action? Changed;

    internal static IReadOnlyList<Countdown> All => [.. Started];

    internal static Countdown? Find(string id) => Started.Find(c => c.Id == id);

    /// <summary>The started countdown with this id, or a new one that is not listed until it starts.</summary>
    internal static Countdown Get(string id, TimeSpan length, Action ring, Func<TimeSpan>? clock = null) => Find(id) ?? new(id, length, ring, clock);

    internal static void Keep(Countdown countdown)
    {
        if (Find(countdown.Id) is { } other && other != countdown) other.Reset();
        if (!Started.Contains(countdown)) Started.Add(countdown);
        Raise();
    }

    internal static void Drop(Countdown countdown)
    {
        Started.Remove(countdown);
        Raise();
    }

    internal static void Raise() => Changed?.Invoke();
}

/// <summary>The stopwatches of the desktop widgets, by widget, so that every view of one shows the same time. Used on the UI thread only.</summary>
internal static class Stopwatches
{
    private static readonly Dictionary<string, Stopwatch> Kept = [];

    internal static Stopwatch? Find(string id) => Kept.GetValueOrDefault(id);

    internal static Stopwatch Get(string id) => Find(id) ?? (Kept[id] = new Stopwatch());

    internal static void Drop(string id) => Kept.Remove(id);
}
