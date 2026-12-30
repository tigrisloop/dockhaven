using System.ComponentModel;
using System.IO;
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
            async () =>
            {
                if (WinGetUpdates.Blocked() is not null) return;
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                    // Never with an "accept": where a term is still to be answered, nothing is listed.
                    var (_, output) = await WinGetUpdates.Run(WinGetUpdates.ListArgs(acceptSource: false), timeout.Token);
                    var count = WinGetUpdates.Read(output).Length;
                    if (count > 0 && On() && !_exiting) Widgets.Ui.ShowHud("IconBell", UiText.Format("AppUpdatesFound", count));
                }
                catch (Exception ex) when (ex is OperationCanceledException or Win32Exception or InvalidOperationException or IOException)
                {
                    AppLog.Write("Weekly app update check: " + ex.Message);
                }
            },
            () => DateTime.UtcNow);
        weekly.Apply(On());
        preferences.Changed += (_, _) => weekly.Apply(On());
    }
}
