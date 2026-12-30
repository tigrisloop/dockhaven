using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>The one player being put to sleep.</summary>
internal interface ISleepTarget : IDisposable
{
    /// <summary>It is still the one the music card follows; false once it has closed or another one is followed.</summary>
    bool Followed { get; }
    /// <summary>Its own volume (not the computer's) as a share of what it was before the first call.</summary>
    void Fade(float share);
    /// <summary>Puts the volume back to what it was; nothing when it was never lowered.</summary>
    void Restore();
    Task PauseAsync();
}

/// <summary>
/// Pauses the player at an end time, after fading it over the last 30 seconds; the volume it lowered is put back after the
/// pause, on <see cref="Cancel"/>, on exit (<see cref="Dispose"/>) and when another player is followed. It keeps the end time, not a
/// count of ticks, and looks at the clock at least every 5 seconds, so a PC that slept past the end pauses on waking.
/// Off: no timer. Used on the UI thread only.
/// </summary>
internal sealed class SleepTimer(Func<ISleepTarget?> find, Func<DateTimeOffset>? now = null) : IDisposable
{
    internal static SleepTimer Shared { get; } = new(WindowsPlayers.Shared.OpenFollowed);

    internal static readonly int[] Minutes = [15, 30, 45, 60];
    private static readonly TimeSpan FadeTime = TimeSpan.FromSeconds(30), Step = TimeSpan.FromMilliseconds(500),
        LongestWait = TimeSpan.FromSeconds(5), Settle = TimeSpan.FromSeconds(1), Patience = TimeSpan.FromSeconds(10);

    private readonly Func<DateTimeOffset> _now = now ?? (() => DateTimeOffset.Now);
    private DispatcherTimer? _timer;
    private ISleepTarget? _target;
    private Task? _pause;
    private DateTimeOffset _restoreAt;

    /// <summary>When it pauses; null while off.</summary>
    internal DateTimeOffset? Ends { get; private set; }

    /// <summary>What was set, for the card and the picker.</summary>
    internal TimeSpan Length { get; private set; }

    internal bool Ticking => _timer?.IsEnabled == true;

    /// <summary>Until the next look at the clock.</summary>
    internal TimeSpan Wait => _timer?.Interval ?? default;

    /// <summary>Set, cancelled or done.</summary>
    internal event Action? Changed;

    internal void Start(TimeSpan length)
    {
        Stop();
        Length = length;
        Ends = _now() + length;
        Tick();
        Changed?.Invoke();
    }

    internal void Cancel()
    {
        if (Ends is null) return;
        Stop();
        Changed?.Invoke();
    }

    public void Dispose() => Cancel();

    internal void Tick()
    {
        if (Ends is not { } end) return;
        var time = _now();
        if (_pause is not null)
        {
            // The volume comes back only once the pause has landed.
            if (time >= _restoreAt && (_pause.IsCompleted || time >= _restoreAt + Patience)) Cancel();
            else Next(Step);
            return;
        }
        var left = end - time;
        if (left > FadeTime)
        {
            Release(); // the clock was set back
            Next(left - FadeTime);
            return;
        }
        if (_target is { Followed: false }) Release();
        _target ??= find();
        if (left > TimeSpan.Zero)
        {
            _target?.Fade((float)(left / FadeTime));
            Next(left < Step ? left : Step);
        }
        else if (_target is null) Cancel(); // nothing to pause
        else
        {
            _pause = _target.PauseAsync();
            _restoreAt = time + Settle;
            Next(Settle);
        }
    }

    private void Next(TimeSpan wait)
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background);
            _timer.Tick += (_, _) => Tick();
        }
        _timer.Stop();
        _timer.Interval = wait > LongestWait ? LongestWait : wait > TimeSpan.FromMilliseconds(1) ? wait : TimeSpan.FromMilliseconds(1);
        _timer.Start();
    }

    private void Release()
    {
        _target?.Restore();
        _target?.Dispose();
        _target = null;
    }

    private void Stop()
    {
        _timer?.Stop();
        Release();
        _pause = null;
        Ends = null;
    }
}

/// <summary>The island's card for a running sleep timer, with its cancel button.</summary>
internal static class SleepTimerCards
{
    private const string Id = "sleeptimer";

    internal static Action Start(LiveActivities board) => Start(board, SleepTimer.Shared);

    internal static Action Start(LiveActivities board, SleepTimer timer)
    {
        void Show()
        {
            if (timer.Ends is not { } end) board.Remove(Id);
            else board.Show(new LiveActivity(Id, "IconMoon", UiText.Get("SleepTimerTitle"), LiveActivities.RunningTimer)
            {
                Ends = end,
                Length = timer.Length,
                Actions = [new(UiText.Get("SleepTimerCancel"), "IconClose", timer.Cancel)]
            });
        }
        void LanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Show();

        timer.Changed += Show;
        UiText.Current.PropertyChanged += LanguageChanged;
        Show();
        return () =>
        {
            timer.Changed -= Show;
            UiText.Current.PropertyChanged -= LanguageChanged;
        };
    }
}
