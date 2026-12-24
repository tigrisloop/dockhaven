using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Dockhaven.Services;

/// <summary>"End process…" for a dock app (the main dock and the extra-display docks share it): finds the program's processes, asks, and ends them.</summary>
internal static class ProcessTermination
{
    internal enum Result { NothingRunning, NoAccess, Cancelled, Ended, SomeEnded, NoneEnded }

    internal static (List<Process> Processes, int InaccessibleCount) Find(string executablePath)
    {
        var matching = new List<Process>();
        var inaccessible = 0;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executablePath)))
        {
            try
            {
                if (string.Equals(process.MainModule?.FileName, executablePath, StringComparison.OrdinalIgnoreCase)) matching.Add(process);
                else process.Dispose();
            }
            catch (Win32Exception) { inaccessible++; process.Dispose(); }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException) { process.Dispose(); }
        }
        return (matching, inaccessible);
    }

    /// <summary>What to tell the user after the attempt (null when everything ended or the user said no).</summary>
    internal static string? MessageKey(Result result) => result switch
    {
        Result.NothingRunning => "TerminateNotRunning",
        Result.NoAccess => "TerminateNoAccess",
        Result.NoneEnded => "TerminateNoneEnded",
        Result.SomeEnded => "TerminateSomeEnded",
        _ => null
    };

    internal static Result Classify(int processes, int inaccessible, int ended, int failed) =>
        processes == 0 ? (inaccessible == 0 ? Result.NothingRunning : Result.NoAccess)
        : failed == 0 && ended > 0 ? Result.Ended
        : ended == 0 ? Result.NoneEnded : Result.SomeEnded;

    internal static Result Run(string executablePath, string appName)
    {
        var (processes, inaccessible) = Find(executablePath);
        if (processes.Count == 0) return Classify(0, inaccessible, 0, 0);
        var answer = MessageBox.Show(UiText.Format("TerminatePrompt", appName, processes.Count), UiText.Get("TerminateTitle"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            foreach (var process in processes) process.Dispose();
            return Result.Cancelled;
        }
        var (ended, failed) = End(processes);
        return Classify(processes.Count, inaccessible, ended, failed + inaccessible);
    }

    /// <summary>
    /// Ends the processes given (the program's own, as <see cref="Find"/> lists them) and never what they started: an app
    /// opened from File Explorer or a terminal stays open.
    /// </summary>
    internal static (int Ended, int Failed) End(IEnumerable<Process> processes)
    {
        int ended = 0, failed = 0;
        foreach (var process in processes)
        {
            try
            {
                if (process.Id == Environment.ProcessId) { failed++; continue; }
                process.Kill();
                ended++;
            }
            catch (InvalidOperationException) { /* it ended while the menu was open */ }
            catch (Exception ex) when (ex is Win32Exception or NotSupportedException) { failed++; }
            finally { process.Dispose(); }
        }
        return (ended, failed);
    }
}
