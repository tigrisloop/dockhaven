using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Click the wallpaper to show the desktop: one host for the whole program, only while the switch is on.</summary>
public partial class App
{
    private DesktopRevealHost? _reveal;

    private void StartDesktopReveal()
    {
        if (Smoke) return;
        FeaturePreferences.Changed += (_, _) => SyncDesktopReveal();
        Exit += (_, _) => _reveal?.Dispose();
        SyncDesktopReveal();
    }

    private void SyncDesktopReveal()
    {
        if (FeaturePreferences.Current.DesktopReveal?.Enabled == true) _reveal ??= new(Dispatcher);
        else if (_reveal is not null)
        {
            _reveal.TurnOff();
            _reveal = null;
        }
    }
}
