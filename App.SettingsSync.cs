using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    private SettingsSyncHost? _settingsSync;

    /// <summary>Settings sync: does nothing until it is switched on and has a folder.</summary>
    private void StartSettingsSync(ApplicationPreferences features) => _settingsSync ??= new(features, DataDirectory,
        () => SessionPause.Paused || FullScreenAppInFront(), text => Widgets.Ui.ShowHud("IconApps", text));
}
