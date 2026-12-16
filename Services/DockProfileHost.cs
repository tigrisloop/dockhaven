using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Services;

/// <summary>Looks at the rules once a minute while Smart Dock Profiles are on and switches the dock when a rule's answer changes. Does nothing while off.</summary>
internal sealed class DockProfileHost : IDisposable
{
    private readonly ApplicationPreferences _preferences;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
    private bool _explainedWifi;

    public DockProfileHost(ApplicationPreferences preferences)
    {
        _preferences = preferences;
        _timer.Tick += (_, _) => Check();
        preferences.Changed += (_, _) => Sync();
        Sync();
    }

    private void Sync()
    {
        var on = _preferences.Current.DockProfiles is { Enabled: true, Rules.Count: > 0 };
        if (on && !_timer.IsEnabled) { _timer.Start(); Check(); }
        else if (!on) _timer.Stop();
    }

    internal static ProfileContext ReadContext(DockProfileSettings settings, out bool wifiUnreadable)
    {
        wifiUnreadable = false;
        string? wifi = null;
        if (settings.Rules?.Any(r => r.Kind == "wifi") == true && RadioControls.IsOnWifi())
        {
            wifi = RadioControls.CurrentNetworkName();
            wifiUnreadable = string.IsNullOrEmpty(wifi);
        }
        return new ProfileContext(Displays.Read().Select(d => d.Key).ToList(), wifi, DateTime.Now.TimeOfDay);
    }

    private void Check()
    {
        var settings = DockProfileLogic.Clean(_preferences.Current.DockProfiles);
        if (!settings.Enabled) return;
        var context = ReadContext(settings, out var wifiUnreadable);
        if (wifiUnreadable && !_explainedWifi)
        {
            _explainedWifi = true;
            Dockhaven.Widgets.Ui.ShowHud("IconWifi", UiText.Get("ProfilesWifiLocation"));
        }
        var target = DockProfileLogic.Decide(settings, context, out var lastAuto);
        if (target is null)
        {
            if (lastAuto != settings.LastAuto) _preferences.Save(_preferences.Current with { DockProfiles = settings with { LastAuto = lastAuto } });
            return;
        }
        Apply(target, lastAuto);
    }

    /// <summary>Switches to a profile now (by hand or by a rule). The dock's current pins are saved into the profile that was active.</summary>
    internal void Apply(string target, string? lastAuto = null)
    {
        var settings = DockProfileLogic.Clean(_preferences.Current.DockProfiles);
        var (next, load) = DockProfileLogic.Switch(settings, _preferences.Current.Shortcuts ?? [], target);
        next = next with { LastAuto = lastAuto ?? next.LastAuto };
        if (_preferences.Save(_preferences.Current with { DockProfiles = next }) is { } error) { AppLog.Write("Dock profile: " + error); return; }
        ((App)System.Windows.Application.Current).FeatureDock?.ReplaceShortcuts(load);
    }

    public void Dispose() => _timer.Stop();
}
