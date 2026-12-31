using System.Diagnostics;
using System.Windows.Automation;

namespace Dockhaven.Services;

/// <summary>A slider found in Spotify's window; tests stand in for it. Any member throws when it has gone.</summary>
internal interface IVolumeRange
{
    double Minimum { get; }
    double Maximum { get; }
    double Step { get; }
    double Value { get; }
    void Set(double value);
}

/// <summary>
/// Spotify's own volume, moved through the slider in its window (Windows' screen reader interface). Spotify offers no
/// other way, so a level counts only when it reads back. Whatever goes wrong, every method says so and the caller uses
/// the Windows volume until <see cref="Retry"/>. Nothing runs or is watched between calls.
/// </summary>
internal sealed class SpotifyVolume(Func<IVolumeRange?> find, TimeSpan settle, TimeSpan limit, Action<string> log)
{
    /// <summary>The wait before a level is read back is also what spaces a drag's writes 150 ms apart.</summary>
    internal static SpotifyVolume Shared { get; } = new(SpotifySlider.Find,
        TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(3), AppLog.Write);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly HashSet<string> _logged = [];
    private IVolumeRange? _slider;
    private Task _call = Task.CompletedTask;
    private volatile bool _off;
    private float? _beforeMute;
    private int _views; // cards and panels open (UI thread)
    private volatile bool _closed;

    /// <summary>A card or panel opened: the slider is looked for again.</summary>
    internal void Retry() => _off = false;

    internal void Open()
    {
        _views++;
        _closed = false;
    }

    /// <summary>With the last view gone, the slider of Spotify's window is let go.</summary>
    internal void Close()
    {
        if (--_views > 0) return;
        _closed = true;
        _ = Turn(() => Task.FromResult(false), false); // lets go now, or after the call under way
    }

    /// <summary>The level (0 to 1), or null when Spotify's slider cannot be used.</summary>
    internal Task<float?> ReadAsync() => Turn(async () =>
    {
        var level = await Level().ConfigureAwait(false);
        if (level > 0) _beforeMute = null; // turned up since: the muted level is not the one to put back
        return level;
    }, null);

    /// <summary>True when Spotify's slider shows the new level.</summary>
    internal Task<bool> SetAsync(float level) => Turn(() =>
    {
        _beforeMute = null;
        return Write(level);
    }, false);

    /// <summary>Sets the slider to 0, or puts back the level it had if it is still at 0.</summary>
    internal Task<bool> ToggleMuteAsync() => Turn(async () =>
    {
        if (await Level().ConfigureAwait(false) is not { } level) return false;
        if (level > 0)
        {
            _beforeMute = level; // first: a mute that is not read back may still be taken
            return await Write(0).ConfigureAwait(false);
        }
        if (_beforeMute is not { } back || !await Write(back).ConfigureAwait(false)) return false;
        _beforeMute = null;
        return true;
    }, false);

    /// <summary>
    /// The volume slider among a window's sliders, or -1. Writing into another one would jump in the song or change a
    /// setting, so only a sure one is taken: the only one from 0 to 1 or 100 named "volume", else the only one from 0 to 1.
    /// </summary>
    internal static int Pick(IReadOnlyList<(string Name, double Min, double Max, bool ReadOnly)> sliders)
    {
        var fit = Enumerable.Range(0, sliders.Count)
            .Where(i => sliders[i] is { ReadOnly: false, Min: 0, Max: 1 or 100 }).ToList();
        var named = fit.Where(i => new[] { "volum", "ses", "صوت" }
            .Any(word => sliders[i].Name.Contains(word, StringComparison.OrdinalIgnoreCase))).ToList();
        if (named.Count > 0) return named.Count == 1 ? named[0] : -1;
        var unit = fit.Where(i => sliders[i].Max == 1).ToList();
        return unit.Count == 1 ? unit[0] : -1;
    }

    // One at a time: two writes crossing would make the read-back lie.
    private async Task<T> Turn<T>(Func<Task<T>> work, T fallback)
    {
        await _turn.WaitAsync().ConfigureAwait(false);
        try { return _off ? fallback : await work().ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Off(ex is TimeoutException ? "Spotify did not answer in time" : ex.GetType().Name);
            return fallback;
        }
        finally
        {
            if (_closed)
            {
                _slider = null;
                if (_call.IsCompleted) _call = Task.CompletedTask; // a finished search still holds what it found
            }
            _turn.Release();
        }
    }

    // Off the UI thread and with a time limit: a Spotify that hangs holds the call for as long as it hangs.
    private async Task<T> Call<T>(Func<T> work)
    {
        if (!_call.IsCompleted) throw new TimeoutException(); // no second thread on top of a hung one
        var call = Task.Run(work);
        _call = call;
        return await call.WaitAsync(limit).ConfigureAwait(false);
    }

    private async Task<float?> Level()
    {
        static float Share(IVolumeRange slider)
        {
            double min = slider.Minimum, max = slider.Maximum;
            return max > min ? (float)Math.Clamp((slider.Value - min) / (max - min), 0, 1) : throw new InvalidOperationException();
        }

        // A kept slider that has gone (Spotify restarted, the page redrawn) is looked for once more.
        if (_slider is { } kept)
        {
            try { return await Call(() => Share(kept)).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not (OutOfMemoryException or TimeoutException)) { _slider = null; }
        }
        // Spotify builds its screen reader view only when first asked: the first looks can be empty.
        for (var look = 0; look < 3; look++)
        {
            if (look > 0) await Task.Delay(settle * 4).ConfigureAwait(false);
            if (await Call(find).ConfigureAwait(false) is not { } found) continue;
            _slider = found;
            return await Call(() => Share(found)).ConfigureAwait(false);
        }
        Off("no volume slider found in Spotify's window (in the tray, or Spotify has changed)");
        return null;
    }

    private async Task<bool> Write(float level)
    {
        if (await Level().ConfigureAwait(false) is null) return false;
        var slider = _slider!;
        var (wanted, rounded, near) = await Call(() =>
        {
            double min = slider.Minimum, max = slider.Maximum, step = slider.Step;
            var value = min + Math.Clamp(level, 0f, 1f) * (max - min);
            var stepped = step > 0 ? Math.Min(max, min + Math.Round((value - min) / step) * step) : value;
            slider.Set(value);
            return (value, stepped, (max - min) * 0.01);
        }).ConfigureAwait(false);
        // A call that reports success proves nothing: only the level read back counts.
        for (var look = 0; look < 2; look++)
        {
            await Task.Delay(settle).ConfigureAwait(false);
            var now = await Call(() => slider.Value).ConfigureAwait(false);
            if (Math.Abs(now - wanted) <= near || Math.Abs(now - rounded) <= near) return true;
        }
        Off("Spotify did not take the new level");
        return false;
    }

    private void Off(string why)
    {
        _off = true;
        _slider = null;
        if (_logged.Add(why)) log($"Spotify volume: {why}; the slider moves the system volume");
    }
}

/// <summary>
/// One volume slider's tie to Spotify: whether it moves Spotify's volume now, and the level there. UI thread only.
/// <paramref name="held"/> says the slider is being dragged; what it moves does not change under the pointer.
/// </summary>
internal sealed class SpotifyVolumeLink
{
    private readonly SpotifyVolume _spotify;
    private readonly Func<bool> _held;
    private readonly Action _changed;
    private readonly LatestValueSender _sender;
    private string? _player;
    private int _stamp; // a read answered after a drag or another player is out of date
    private bool _reading, _shown;

    internal SpotifyVolumeLink(SpotifyVolume spotify, Func<bool> held, Action changed, Action<Action> post)
    {
        _spotify = spotify;
        _held = held;
        _changed = changed;
        _sender = new LatestValueSender(percent => spotify.SetAsync(percent / 100f), taken => post(() => _ = Refresh(_player)));
    }

    /// <summary>Spotify's level (0 to 1), or null: the slider moves the Windows volume.</summary>
    internal float? Level { get; private set; }

    /// <summary>Reads Spotify's level when <paramref name="player"/> is Spotify; no other player asks it anything.</summary>
    internal async Task Refresh(string? player)
    {
        if (player != _player)
        {
            _player = player;
            _stamp++;
        }
        float? level = null;
        if (RecentPlay.IsSpotify(player))
        {
            if (_reading || _sender.IsBusy) return;
            var stamp = _stamp;
            _reading = true;
            level = await _spotify.ReadAsync();
            _reading = false;
            if (stamp != _stamp) return;
        }
        if (level == Level || _held() && level is null != Level is null) return;
        Level = level;
        _changed();
    }

    /// <summary>The slider was moved while it shows Spotify's volume.</summary>
    internal void Move(float level)
    {
        _stamp++;
        Level = level;
        _changed();
        _sender.Post((int)Math.Round(level * 100));
    }

    /// <summary>The card or panel of this slider opened or closed.</summary>
    internal void Show(bool shown)
    {
        if (shown) _spotify.Retry();
        if (shown == _shown) return;
        _shown = shown;
        if (shown) _spotify.Open();
        else _spotify.Close();
    }

    /// <summary>A muted computer is silent whatever Spotify says, so that is undone first.</summary>
    internal async Task ToggleMute(Func<bool> windowsMuted, Action unmuteWindows)
    {
        _stamp++;
        if (windowsMuted())
        {
            unmuteWindows();
            if (Level > 0)
            {
                _changed();
                return;
            }
        }
        await _spotify.ToggleMuteAsync();
        await Refresh(_player);
    }
}

/// <summary>Finds the volume slider in Spotify's window. A window in the tray is not listed, so nothing is found then.</summary>
internal static class SpotifySlider
{
    private static readonly Condition Sliders = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider);

    internal static IVolumeRange? Find()
    {
        foreach (var process in Process.GetProcessesByName("Spotify"))
        {
            using var _ = process;
            foreach (AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id)))
            {
                var ranges = new List<RangeValuePattern>();
                var seen = new List<(string, double, double, bool)>();
                foreach (AutomationElement slider in window.FindAll(TreeScope.Descendants, Sliders))
                {
                    if (!slider.TryGetCurrentPattern(RangeValuePattern.Pattern, out var pattern)) continue;
                    var range = (RangeValuePattern)pattern;
                    var now = range.Current;
                    ranges.Add(range);
                    seen.Add((slider.Current.Name ?? "", now.Minimum, now.Maximum, now.IsReadOnly));
                }
                if (SpotifyVolume.Pick(seen) is var index && index >= 0) return new Range(ranges[index]);
            }
        }
        return null;
    }

    private sealed class Range(RangeValuePattern pattern) : IVolumeRange
    {
        public double Minimum => pattern.Current.Minimum;
        public double Maximum => pattern.Current.Maximum;
        public double Step => pattern.Current.SmallChange;
        public double Value => pattern.Current.Value;
        public void Set(double value) => pattern.SetValue(value);
    }
}
