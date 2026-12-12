using System.IO;
using Dockhaven.Models;

namespace Dockhaven;

public partial class App
{
    /// <summary>Puts every setting back to its default (a copy of the old files is kept as *.before-reset) and restarts the dock.</summary>
    internal void ResetSettings()
    {
        foreach (var name in new[] { "settings.json", "feature-settings.json" })
        {
            var path = Path.Combine(DataDirectory, name);
            try { if (File.Exists(path)) File.Copy(path, path + ".before-reset", overwrite: true); }
            catch (IOException ex) { Services.AppLog.Write($"Reset: could not back up {name}: {ex.Message}"); return; }
        }
        Prefs = new Preferences();
        Prefs.Save();
        FeaturePreferences.Save(new DockSettings());
        Restart();
    }
}
