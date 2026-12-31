using System.IO;

namespace Dockhaven;

public partial class App
{
    /// <summary>Moves the settings aside so the startup path recreates fresh defaults.</summary>
    internal bool ResetSettings()
    {
        var suffix = $".{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.before-reset";
        if (MoveSettingsAside(DataDirectory, suffix, Services.QuickSearchHistory.Shared, Services.FileNameIndex.Shared,
                Services.CaptureHistory.Shared) is { } moved)
        {
            Restart("restart after a settings reset", "the user (reset settings)");
            if (_restartRequested) return true;

            // A taskbar restore error can cancel a restart.
            foreach (var path in moved)
            {
                try { File.Move(path + suffix, path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Services.AppLog.Write($"Reset restore failed for {path + suffix}: {ex.Message}"); }
            }
        }
        // The dock goes on: the list of names, removed above, is read again where its switch is on.
        Services.FileNameIndex.Shared.Follow(LoadedPreferences?.Current.FileSearch);
        return false;
    }

    /// <summary>
    /// Moves the settings files of <paramref name="folder"/> aside, turns the list of file names off and removes it, and removes the
    /// recent searches and the screenshot history. Null, with every settings file back, when Windows refuses any of it.
    /// </summary>
    internal static List<string>? MoveSettingsAside(string folder, string suffix, Services.QuickSearchHistory history, Services.FileNameIndex names,
        Services.CaptureHistory? captures = null)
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
            // The list of names and the recent searches go with the settings: a reset that would leave either on disk has failed.
            // The list first, as it can be made again; and before the restart, which may end this process at any moment.
            if (!names.Delete()) throw new IOException("the list of file names could not be removed");
            if (!history.Clear()) throw new IOException("the recent searches could not be removed");
            if (captures?.Clear() == false) throw new IOException("the screenshot history could not be removed");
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
