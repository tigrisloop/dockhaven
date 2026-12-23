using System.IO;

namespace Dockhaven.Services;

/// <summary>Who is asked the first-run questions: start at sign-in, and replace the Windows taskbar.</summary>
internal static class FirstRun
{
    /// <summary>
    /// Asks a new user once. New means Setup just ran (<paramref name="firstRun"/>, or the <paramref name="marker"/> file it left) and no
    /// settings file exists yet, so this must run before anything saves one. Not asked after an Inno migration, nor when Dockhaven already
    /// starts at sign-in (Windows may have started it with nobody there). <paramref name="ask"/> returns null when Dockhaven is closing:
    /// then nothing is saved and the next start asks again.
    /// </summary>
    internal static void Run(string marker, bool firstRun, bool migrated, string dataFolder, Func<bool> startsAtSignIn,
        Func<(bool Startup, bool ReplaceTaskbar)?> ask, Action<(bool Startup, bool ReplaceTaskbar)> apply)
    {
        if (!firstRun && !File.Exists(marker)) return;
        // Any settings file: the full dock writes feature-settings.json, and settings.json only after a change.
        var returning = SettingsBackup.Files.Any(name => File.Exists(Path.Combine(dataFolder, name)));
        if (!migrated && !returning && !startsAtSignIn())
        {
            if (ask() is not { } choice) return;
            apply(choice);
        }
        File.Delete(marker);
    }
}
