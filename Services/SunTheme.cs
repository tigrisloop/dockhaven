using System.Windows.Threading;
using Dockhaven.Models;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>
/// "Dark at night, light by day": the theme follows the sun at the city saved for prayer times (the only saved place with
/// coordinates). Off by default; with no saved city the chosen theme stays as it is.
/// </summary>
internal static class AutoTheme
{
    /// <summary>The theme to show now: the sun's when the switch is on and a city is known, otherwise the one the user picked.</summary>
    public static AppTheme Effective(DockSettings settings, CityResult? place, DateTime utcNow) =>
        !settings.ThemeBySun || place is null ? settings.Theme
        : SunTimes.IsDaylight(utcNow, place.Latitude, place.Longitude) ? AppTheme.Light : AppTheme.Dark;

    public static AppTheme Effective(DockSettings settings) =>
        Effective(settings, (System.Windows.Application.Current as App)?.Prefs.PrayerLocation, DateTime.UtcNow);
}

/// <summary>
/// Changes the theme at sunrise and sunset. It sleeps until the next change but never longer than 15 minutes, and also
/// looks again when the clock, the time zone or the power state changes, so a PC that slept through sunset is right on wake-up.
/// </summary>
internal sealed class SunTheme : IDisposable
{
    internal static readonly TimeSpan LongestSleep = TimeSpan.FromMinutes(15);
    private readonly ApplicationPreferences _preferences;
    private readonly Func<CityResult?> _place;
    private readonly DispatcherTimer _timer = new();
    private bool _disposed;

    public SunTheme(ApplicationPreferences preferences, Func<CityResult?> place)
    {
        _preferences = preferences;
        _place = place;
        _timer.Tick += (_, _) => Refresh();
        _preferences.Changed += OnPreferencesChanged;
        SystemEvents.TimeChanged += OnClockChanged;
        SystemEvents.PowerModeChanged += OnPowerChanged;
        Refresh();
    }

    private void OnPreferencesChanged(object? sender, EventArgs e) => Refresh();
    private void OnClockChanged(object? sender, EventArgs e) => _timer.Dispatcher.BeginInvoke(Refresh);
    private void OnPowerChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) _timer.Dispatcher.BeginInvoke(Refresh);
    }

    /// <summary>Show the right theme for this moment (when the sun has moved it) and set the next wake-up.</summary>
    public void Refresh()
    {
        if (_disposed) return;
        _timer.Stop();
        var settings = _preferences.Current;
        if (!settings.ThemeBySun || _place() is not { } place) return;
        // A look other than Glass brings its own base, so the sun cannot change it.
        if (ThemeStyles.Find(settings.Style).Id == ThemeStyles.Glass
            && AutoTheme.Effective(settings, place, DateTime.UtcNow) != ThemeManager.CurrentTheme)
        {
            _preferences.Reapply();   // raises Changed, which comes back here once and finds nothing left to change
            return;
        }
        var next = SunTimes.NextChange(DateTime.UtcNow, place.Latitude, place.Longitude);
        var wait = next is { } at ? at - DateTime.UtcNow + TimeSpan.FromSeconds(5) : LongestSleep;
        _timer.Interval = wait > LongestSleep ? LongestSleep : wait < TimeSpan.FromSeconds(5) ? TimeSpan.FromSeconds(5) : wait;
        _timer.Start();
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _preferences.Changed -= OnPreferencesChanged;
        SystemEvents.TimeChanged -= OnClockChanged;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
    }
}
