using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    /// <summary>The weekly "apps have updates" message. Off, which is the start, there is no timer.</summary>
    internal void StartAppUpdates()
    {
        var preferences = FeaturePreferences;
        bool On() => preferences.Current.AppUpdates?.Weekly == true;
        var weekly = new WinGetWeekly(
            () => preferences.Current.AppUpdates?.LastCheck,
            at => preferences.Save(preferences.Current with { AppUpdates = (preferences.Current.AppUpdates ?? new()) with { LastCheck = at } }),
            () => _exiting || SessionPause.Paused || FullScreenAppInFront(),
            async () => WinGetUpdates.Blocked() is null && await WinGetWeekly.Look(WinGetUpdates.Run,
                text => { if (On() && !_exiting) Widgets.Ui.ShowHud("IconBell", text); }, line => AppLog.Write(line)),
            () => DateTime.UtcNow);
        weekly.Apply(On());
        preferences.Changed += (_, _) => weekly.Apply(On());
    }
}
