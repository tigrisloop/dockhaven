using System.IO;

namespace Dockhaven;

public partial class App
{
    /// <summary>Moves the settings aside so the startup path recreates fresh defaults.</summary>
    internal bool ResetSettings()
    {
        var suffix = $".{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.before-reset";
        if (MoveSettingsAside(DataDirectory, suffix, Services.QuickSearchHistory.Shared) is not { } moved) return false;

        Restart("restart after a settings reset", "the user (reset settings)");
        if (_restartRequested)
        {
            Services.FileNameIndex.Shared.Delete();   // the list of names goes with the settings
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

    /// <summary>
    /// Moves the settings files of <paramref name="folder"/> aside and removes the recent searches. Null, with every file back, when
    /// Windows refuses either.
    /// </summary>
    internal static List<string>? MoveSettingsAside(string folder, string suffix, Services.QuickSearchHistory history)
    {
        var moved = new List<string>();
        try
        {
            foreach (var name in new[] { "settings.json", "feature-settings.json" })
            {
                var path = Path.Combine(folder, name);
                if (!File.Exists(path)) continue;
                File.Move(path, path + suffix);
                moved.Add(path);
            }
            // The recent searches go with the settings: a reset that would leave them on disk has failed.
            if (!history.Clear()) throw new IOException("the recent searches could not be removed");
            return moved;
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
            return null;
        }
    }
}
