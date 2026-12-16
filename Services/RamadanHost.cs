using System.Windows;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// Gives the island and the prayer card the Ramadan state. Off (the default) it holds no subscription, timer or request: the callers
/// ask <see cref="Current"/> from their own ticks. On, it watches today's prayer schedule through <see cref="PrayerSchedule"/>
/// (shared with the reminder, so no extra request when that is on).
/// </summary>
internal sealed class RamadanHost
{
    internal static RamadanHost Shared { get; } = new();

    private IDisposable? _watch;
    private string? _key;
    private CancellationTokenSource? _load;

    /// <summary>The state now, or null when the mode is off, it is not Ramadan, or today's times are not known yet.</summary>
    internal RamadanMode.State? Current(App app, DateTime now)
    {
        var prefs = app.Prefs;
        if (!prefs.RamadanMode || !RamadanMode.IsRamadan(now.AddDays(1), prefs.HijriAdjust) && !RamadanMode.IsRamadan(now, prefs.HijriAdjust)) { Release(); return null; }
        var city = prefs.PrayerCity ?? ""; var country = prefs.PrayerCountry ?? "";
        var place = PrayerSchedule.LocationFor(prefs.PrayerLocation, city, country);
        var key = PrayerSchedule.KeyFor(now.Date, city, country, PrayerSchedule.LocationKey(place));
        if (_key != key)
        {
            Release();
            _key = key;
            _watch = PrayerSchedule.Watch(key, () => _key == key && app.Prefs.RamadanMode, () => { });
            _ = LoadAsync(key, PrayerSchedule.CreateFetch(key, now.Date, city, country, place));
        }
        return PrayerSchedule.TryGetCached(key) is { } cache
            ? RamadanMode.Find(now, cache.Times, null, prefs.RamadanImsakMinutes, prefs.HijriAdjust) : null;
    }

    internal void Release()
    {
        _load?.Cancel();
        _load = null;
        _watch?.Dispose();
        _watch = null;
        _key = null;
    }

    private async Task LoadAsync(string key, Func<CancellationToken, Task<Dictionary<string, TimeSpan>>> fetch)
    {
        using var load = new CancellationTokenSource();
        _load = load;
        try { await PrayerSchedule.GetAsync(key, fetch, load.Token); }
        catch (Exception ex) when (PrayerSchedule.IsFetchFailure(ex)) { }
        finally { if (_load == load) _load = null; }
    }

    /// <summary>"Iftar in 1:05" / "Imsak in 0:48", with the fasting day.</summary>
    internal static string Line(RamadanMode.State state) => TimeFormat.Digits(
        UiText.Format(state.Next == RamadanMode.Target.Iftar ? "RamadanIftarIn" : "RamadanImsakIn", RamadanMode.Countdown(state.Remaining))
        + " · " + UiText.Format("RamadanDay", state.FastingDay));

    /// <summary>Asks once per Ramadan (a short while after start) whether to turn the mode on. Costs one timer only on days of Ramadan.</summary>
    internal static void AskOncePerRamadan(App app)
    {
        var prefs = app.Prefs;
        var year = RamadanMode.RamadanYear(DateTime.Today, prefs.HijriAdjust);
        if (year == 0 || prefs.RamadanMode || prefs.RamadanAskedYear == year) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(25) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (app.Prefs.RamadanMode || app.Prefs.RamadanAskedYear == year) return;
            var yes = GlassDialog.Confirm(UiText.Get("RamadanAskTitle"), UiText.Get("RamadanAskText"), UiText.Get("RamadanAskYes"), UiText.Get("RamadanAskNo"), defaultYes: true);
            app.Change(() => { app.Prefs.RamadanAskedYear = year; if (yes) app.Prefs.RamadanMode = true; });
        };
        timer.Start();
    }
}
