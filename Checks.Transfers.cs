using System.IO;
using Dockhaven.Files;

namespace Dockhaven;

internal static partial class Checks
{
    private static async Task CheckFileTransfers(TextWriter log)
    {
        var root = Path.Combine(Path.GetTempPath(), "dockhaven-transfer-" + Guid.NewGuid().ToString("N"));
        var from = Directory.CreateDirectory(Path.Combine(root, "from")).FullName;
        var to = Directory.CreateDirectory(Path.Combine(root, "to")).FullName;
        try
        {
            var source = Path.Combine(from, "a.txt");
            File.WriteAllText(source, "transfer check");
            var copy = TransferList.Begin(TransferKind.Copy, [source], to);
            if (!await FileOperations.CopyAsync([source], to, 0, copy) || copy.State != TransferState.Done ||
                !File.Exists(Path.Combine(to, "a.txt")) || !File.Exists(source))
                throw new InvalidOperationException($"Copy ended as {copy.State}.");
            var move = TransferList.Begin(TransferKind.Move, [source], Path.Combine(to, "moved"));
            Directory.CreateDirectory(Path.Combine(to, "moved"));
            if (!await FileOperations.MoveAsync([source], Path.Combine(to, "moved"), 0, move) || move.State != TransferState.Done ||
                File.Exists(source) || !File.Exists(Path.Combine(to, "moved", "a.txt")))
                throw new InvalidOperationException($"Move ended as {move.State}.");
            var missing = TransferList.Begin(TransferKind.Copy, [Path.Combine(from, "none.txt")], to);
            if (await FileOperations.CopyAsync([Path.Combine(from, "none.txt")], to, 0, missing) || missing.State == TransferState.Done)
                throw new InvalidOperationException("Copying a missing file was reported as done.");
            await CheckCopyConflictSkip(log, from, to);
            await CheckCopyConflictPartial(log, from, to, "Skip", TransferState.Partial);
            await CheckCopyConflictPartial(log, from, to, "Cancel", TransferState.Partial);
            if (TransferList.HasActiveJobs) throw new InvalidOperationException("A finished transfer still counted as active.");
            log.WriteLine("PASS Files copy and move reported Done for real files and did not report a missing source as done.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
            TransferList.Reset();
        }
    }

    /// <summary>Copies a file onto an existing one, answers the real Windows "Replace or Skip" dialog with Skip, and checks nothing was reported as copied.</summary>
    private static async Task CheckCopyConflictSkip(TextWriter log, string from, string to)
    {
        var source = Path.Combine(from, "conflict.txt");
        var existing = Path.Combine(to, "conflict.txt");
        File.WriteAllText(source, "new content");
        File.WriteAllText(existing, "old");
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddDays(-1));
        var job = TransferList.Begin(TransferKind.Copy, [source], to);
        var copy = FileOperations.CopyAsync([source], to, 0, job);
        string? clicked = null;
        for (var i = 0; i < 100 && !copy.IsCompleted && clicked is null; i++)
        {
            await Task.Delay(100);
            clicked = ClickDialogButton("Skip");
        }
        if (clicked is null && !copy.IsCompleted)
        {
            var names = string.Join(" | ", DialogNames());
            throw new InvalidOperationException("The Replace or Skip dialog never offered a Skip choice. Windows showed: " + names);
        }
        await Task.WhenAny(copy, Task.Delay(8000));
        if (!copy.IsCompleted) throw new InvalidOperationException("The copy did not finish after Skip was chosen.");
        if (File.ReadAllText(existing) != "old") throw new InvalidOperationException("Skip replaced the existing file.");
        if (job.State == TransferState.Done) throw new InvalidOperationException("A skipped conflict was reported as Done.");
        log.WriteLine($"PASS A real Replace-or-Skip dialog was answered with Skip: the file was kept and the transfer ended as {job.State}.");
    }

    private static IEnumerable<System.Windows.Automation.AutomationElement> OwnDialogs() =>
        System.Windows.Automation.AutomationElement.RootElement
            .FindAll(System.Windows.Automation.TreeScope.Children, System.Windows.Automation.Condition.TrueCondition)
            .Cast<System.Windows.Automation.AutomationElement>()
            .Where(window => window.Current.ProcessId == Environment.ProcessId);

    private static IEnumerable<string> DialogNames() =>
        OwnDialogs().SelectMany(window => window.FindAll(System.Windows.Automation.TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition)
            .Cast<System.Windows.Automation.AutomationElement>().Select(element => element.Current.Name)).Where(name => name.Length > 0).Distinct().Take(20);

    /// <summary>Presses a button, link or command in one of this process's dialogs whose name is or contains <paramref name="text"/> (exact names first).</summary>
    private static string? ClickDialogButton(string text)
    {
        if (text == "Cancel") return CloseConflictDialog();
        foreach (var exact in new[] { true, false })
        foreach (var window in OwnDialogs())
        {
            foreach (System.Windows.Automation.AutomationElement element in window.FindAll(System.Windows.Automation.TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition))
            {
                try
                {
                    var name = element.Current.Name;
                    var match = exact ? string.Equals(name, text, StringComparison.OrdinalIgnoreCase) : name.Contains(text, StringComparison.OrdinalIgnoreCase);
                    if (!match || !element.TryGetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern, out var pattern)) continue;
                    ((System.Windows.Automation.InvokePattern)pattern).Invoke();
                    return name;
                }
                catch (Exception ex) when (ex is System.Windows.Automation.ElementNotAvailableException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }
            }
        }
        return null;
    }

    /// <summary>The Replace-or-Skip dialog has no Cancel button; Cancel is closing its window.</summary>
    private static string? CloseConflictDialog()
    {
        foreach (var window in OwnDialogs())
        {
            try
            {
                if (!window.Current.Name.Contains("Replace or Skip", StringComparison.OrdinalIgnoreCase)) continue;
                if (!window.TryGetCurrentPattern(System.Windows.Automation.WindowPattern.Pattern, out var pattern)) continue;
                ((System.Windows.Automation.WindowPattern)pattern).Close();
                return "Close";
            }
            catch (Exception ex) when (ex is System.Windows.Automation.ElementNotAvailableException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }
        }
        return null;
    }

    /// <summary>Two files, one of them already at the destination: Skip or closing the dialog (Cancel) after one file already landed ends as Partial.</summary>
    private static async Task CheckCopyConflictPartial(TextWriter log, string from, string to, string button, TransferState expected)
    {
        var tag = button.ToLowerInvariant();
        var fresh = Path.Combine(from, $"{tag}-fresh.txt");
        var clash = Path.Combine(from, $"{tag}-clash.txt");
        var existing = Path.Combine(to, $"{tag}-clash.txt");
        File.WriteAllText(fresh, "fresh");
        File.WriteAllText(clash, "new content");
        File.WriteAllText(existing, "old");
        File.SetLastWriteTimeUtc(clash, DateTime.UtcNow.AddDays(-1));
        var job = TransferList.Begin(TransferKind.Copy, [fresh, clash], to);
        var copy = FileOperations.CopyAsync([fresh, clash], to, 0, job);
        string? clicked = null;
        for (var i = 0; i < 100 && !copy.IsCompleted && clicked is null; i++) { await Task.Delay(100); clicked = ClickDialogButton(button); }
        if (clicked is null && !copy.IsCompleted)
            throw new InvalidOperationException($"The conflict dialog never offered {button}. Windows showed: " + string.Join(" | ", DialogNames()));
        await Task.WhenAny(copy, Task.Delay(8000));
        if (!copy.IsCompleted) throw new InvalidOperationException($"The copy did not finish after {button} was chosen.");
        if (File.ReadAllText(existing) != "old") throw new InvalidOperationException($"{button} replaced the existing file.");
        if (job.State != expected) throw new InvalidOperationException($"After {button} the transfer ended as {job.State}, expected {expected}.");
        log.WriteLine($"PASS Two files with one conflict, {button} chosen in the real dialog: the existing file was kept and the transfer ended as {job.State}.");
    }
}
