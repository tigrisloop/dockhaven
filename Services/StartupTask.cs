using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Security;

namespace Dockhaven.Services;

/// <summary>
/// A per-user "at logon" scheduled task named Dockhaven. Windows delays Run-key apps for several seconds (and skips them when
/// Startup apps are off in Settings); a logon task starts the dock straight away. No administrator rights are needed.
/// </summary>
internal static class StartupTask
{
    internal const string Name = "Dockhaven";

    internal static bool Exists() => Run("/Query", "/TN", Name) == 0;

    internal static void Enable(string exePath)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Author>Dockhaven</Author><Description>Starts Dockhaven when you sign in to Windows.</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{SecurityElement.Escape(identity.Name)}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{SecurityElement.Escape(identity.Name)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <StartWhenAvailable>true</StartWhenAvailable>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author"><Exec><Command>{SecurityElement.Escape(exePath)}</Command></Exec></Actions>
            </Task>
            """;
        var file = Path.Combine(Path.GetTempPath(), $"dockhaven-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(file, xml, System.Text.Encoding.Unicode);
            if (Run("/Create", "/TN", Name, "/XML", file, "/F") != 0) throw new IOException("The logon task could not be created.");
        }
        finally { try { File.Delete(file); } catch (IOException) { } }
        RemoveLegacy();
    }

    internal static void Disable()
    {
        if (Exists()) Run("/Delete", "/TN", Name, "/F");
        RemoveLegacy();
    }

    /// <summary>Older Dockhaven versions registered "Dockhaven-S-1-5-21-…" (one per user); it would start a second copy.</summary>
    private static void RemoveLegacy()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var legacy = $"{Name}-{identity.User?.Value}";
        if (identity.User is not null && Run("/Query", "/TN", legacy) == 0) Run("/Delete", "/TN", legacy, "/F");
    }

    private static int Run(params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo("schtasks.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is null) return -1;
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            if (!process.WaitForExit(15000)) { process.Kill(); return -1; }
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return -1; }
    }
}
