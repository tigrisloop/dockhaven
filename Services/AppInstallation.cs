using System.Diagnostics;
using System.IO;
using Velopack.Locators;

namespace Dockhaven.Services;

internal static class AppInstallation
{
    internal const string PackId = "tigrisloop.Dockhaven";
    internal const string ExeName = "Dockhaven.exe";
    private const string RecoveryName = "Dockhaven Recovery.exe";
    internal static string Root => Path.Combine(DataFolder.LocalAppData, PackId);
    internal static string Stub => Path.Combine(Root, ExeName);
    internal static string Current => Path.Combine(Root, "current", ExeName);
    internal static string SetupPending => Path.Combine(Root, "dockhaven-first-run");
    internal static bool IsInstalled => VelopackLocator.IsCurrentSet &&
        VelopackLocator.Current is { AppId: PackId, CurrentlyInstalledVersion: not null } locator &&
        string.Equals(locator.RootAppDir, Root, StringComparison.OrdinalIgnoreCase);
    internal static string? LaunchPath => IsInstalled ? Stub : Environment.ProcessPath;

    internal static void AfterInstall()
    {
        if (!IsInstalled) return;
        File.WriteAllText(SetupPending, "");
        CreateRecoveryShortcut();
    }

    internal static void CreateRecoveryShortcut()
    {
        if (!IsInstalled) return;
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (string.IsNullOrEmpty(programs)) return;
        var link = Path.Combine(programs, UiText.Get("InstallRecoveryShortcut") + ".lnk");
        var result = WindowsTaskbarPinImporter.CreateShortcut(link, Path.Combine(Root, "current", RecoveryName));
        if (result.ShortcutPath is null) throw new IOException(result.Error);
    }

    /// <summary>
    /// The names of the person's files and the pictures of their screen, with no program left to delete them, then the startup
    /// entry. A failure of one of the first two skips neither the other nor what follows.
    /// </summary>
    internal static void RemoveWhatStays(Action removeList, CaptureHistory history, Action startup)
    {
        foreach (var remove in new[] { removeList, () => history.Clear() })
            try { remove(); }
            catch (Exception ex) { AppLog.Write("Uninstall: " + ex.GetType().Name); }
        startup();
    }

    internal static void BeforeUninstall()
    {
        if (!IsInstalled) return;
        try
        {
            using var recovery = Process.Start(new ProcessStartInfo(Path.Combine(Root, "current", RecoveryName), "--restore-taskbar")
                { UseShellExecute = false, CreateNoWindow = true });
            recovery?.WaitForExit(10000);
        }
        finally
        {
            RemoveWhatStays(() => FileNameIndex.RemoveList(DataFolder.Root), CaptureHistory.Shared,
                () => Preferences.RemoveInstalledStartup(Stub, Current));
        }
    }
}
