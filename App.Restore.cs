using System.Diagnostics;
using System.IO;
using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    /// <summary>Restarts, and says whether the restart goes ahead: closing is refused while the Windows taskbar cannot be put back.</summary>
    internal bool TryRestart()
    {
        Restart("restart after a settings restore", "the user (restore a backup)");
        return _restartRequested;
    }

    /// <summary>Starts the dock again after it has closed. When Windows cannot start it, says so: the dock would just be gone.</summary>
    internal static void Relaunch(string executable, Action<string> tell)
    {
        try { using var _ = Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true, Arguments = "--restart" }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            AppLog.Write("Dockhaven could not start again: " + ex.Message);
            tell(UiText.Get("BackupRelaunchFailed"));
        }
    }
}
