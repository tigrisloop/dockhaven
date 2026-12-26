using System.IO;

namespace Dockhaven;

public partial class App
{
    /// <summary>Moves the settings aside so the startup path recreates fresh defaults.</summary>
    internal bool ResetSettings()
    {
        var suffix = $".{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.before-reset";
        var moved = new List<string>();
        try
        {
            foreach (var name in new[] { "settings.json", "feature-settings.json" })
            {
                var path = Path.Combine(DataDirectory, name);
                if (!File.Exists(path)) continue;
                File.Move(path, path + suffix);
                moved.Add(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var path in moved)
            {
                try { File.Move(path + suffix, path); }
                catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
                { Services.AppLog.Write($"Reset restore failed for {path + suffix}: {rollback.Message}"); }
            }
            Services.AppLog.Write("Could not reset settings: " + ex.Message);
            return false;
        }

        Restart("restart after a settings reset", "the user (reset settings)");
        if (_restartRequested)
        {
            Services.FileNameIndex.Shared.Delete();   // the list of names goes with the settings
            Services.QuickSearchHistory.Shared.Clear(); // and so do the recent searches
            return true;
        }

        // A taskbar restore error can cancel a restart.
        foreach (var path in moved)
        {
            try { File.Move(path + suffix, path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Services.AppLog.Write($"Reset restore failed for {path + suffix}: {ex.Message}"); }
        }
        return false;
    }
}
