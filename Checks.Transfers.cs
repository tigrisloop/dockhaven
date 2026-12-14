using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Dockhaven.Files;

namespace Dockhaven;

internal static partial class Checks
{
    internal static async Task CheckFileTransfers(TextWriter log)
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
                throw new InvalidOperationException($"Move ended as {move.State}, {move.Error}, {move.ItemsDone} items, {move.WorkDone}/{move.WorkTotal} points, source present: {File.Exists(source)}.");
            var missing = TransferList.Begin(TransferKind.Copy, [Path.Combine(from, "none.txt")], to);
            if (await FileOperations.CopyAsync([Path.Combine(from, "none.txt")], to, 0, missing) || missing.State == TransferState.Done)
                throw new InvalidOperationException("Copying a missing file was reported as done.");
            log.WriteLine($"COM work points received: copy {copy.WorkDone}/{copy.WorkTotal}, move {move.WorkDone}/{move.WorkTotal}.");
            if (copy.WorkTotal <= 0 || move.WorkTotal <= 0)
                throw new InvalidOperationException("Copy and move did not both report COM progress.");
            var tree = Directory.CreateDirectory(Path.Combine(from, "tree")).FullName;
            Directory.CreateDirectory(Path.Combine(tree, "nested"));
            File.WriteAllText(Path.Combine(tree, "nested", "content.txt"), "inside the folder");
            var treeCopy = TransferList.Begin(TransferKind.Copy, [tree], to);
            if (!await FileOperations.CopyAsync([tree], to, 0, treeCopy) || treeCopy.ItemsDone != 1 ||
                File.ReadAllText(Path.Combine(to, "tree", "nested", "content.txt")) != "inside the folder")
                throw new InvalidOperationException($"A folder tree was not counted as one source ({treeCopy.State}, {treeCopy.ItemsDone}, {treeCopy.Error}).");
            var sameFolderSource = Path.Combine(from, "collision.txt");
            File.WriteAllText(sameFolderSource, "keep both");
            var sameFolder = TransferList.Begin(TransferKind.Copy, [sameFolderSource], from);
            if (!await FileOperations.CopyAsync([sameFolderSource], from, 0, sameFolder).WaitAsync(TimeSpan.FromSeconds(12)) ||
                Directory.GetFiles(from, "collision*.txt").Length != 2)
                throw new InvalidOperationException($"A same-folder copy did not keep both files ({sameFolder.State}, {sameFolder.Error}).");
            log.WriteLine("PASS A folder tree counted as one source, and a same-folder copy kept both files.");
            var fresh = Path.Combine(from, "valid.txt");
            File.WriteAllText(fresh, "valid source");
            string[] mixedSources = [Path.Combine(from, "missing-source.txt"), fresh];
            var mixed = TransferList.Begin(TransferKind.Copy, mixedSources, to);
            if (await FileOperations.CopyAsync(mixedSources, to, 0, mixed) || mixed.State != TransferState.Partial ||
                mixed.ItemsDone != 1 || File.ReadAllText(Path.Combine(to, "valid.txt")) != "valid source")
                throw new InvalidOperationException($"A missing source prevented correct partial completion ({mixed.State}, {mixed.Error}).");
            log.WriteLine("PASS A missing source in a batch did not block the valid source.");
            await CheckCopyConflictSkip(log, from, to);
            await CheckConflictPartial(log, from, to, TransferKind.Copy, "Skip");
            await CheckConflictPartial(log, from, to, TransferKind.Copy, "Cancel");
            await CheckConflictPartial(log, from, to, TransferKind.Move, "Skip");
            await CheckConflictPartial(log, from, to, TransferKind.Move, "Cancel");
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
            clicked = await Task.Run(() => ClickDialogButton("Skip"));
        }
        if (clicked is null)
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

    private static IEnumerable<AutomationElement> OwnDialogs() =>
        AutomationElement.RootElement
            .FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, Environment.ProcessId))
            .Cast<AutomationElement>();

    private static IEnumerable<AutomationElement> DialogElements(AutomationElement window)
    {
        try { return window.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>(); }
        catch (Exception ex) when (ex is ElementNotAvailableException or UnauthorizedAccessException or COMException) { return []; }
    }

    private static string DialogName(AutomationElement element)
    {
        try { return element.Current.Name; }
        catch (Exception ex) when (ex is ElementNotAvailableException or UnauthorizedAccessException or COMException) { return ""; }
    }

    private static IEnumerable<string> DialogNames() =>
        OwnDialogs().SelectMany(DialogElements).Select(DialogName).Where(name => name.Length > 0).Distinct().Take(20);

    /// <summary>Presses a button, link or command in one of this process's dialogs whose name is or contains <paramref name="text"/> (exact names first).</summary>
    private static string? ClickDialogButton(string text)
    {
        if (text == "Cancel") return CloseConflictDialog();
        foreach (var exact in new[] { true, false })
        foreach (var window in OwnDialogs())
        {
            foreach (var element in DialogElements(window))
            {
                try
                {
                    var name = element.Current.Name;
                    var match = exact ? string.Equals(name, text, StringComparison.OrdinalIgnoreCase) : name.Contains(text, StringComparison.OrdinalIgnoreCase);
                    if (!match || !element.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern)) continue;
                    ((InvokePattern)pattern).Invoke();
                    return name;
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or UnauthorizedAccessException or COMException) { }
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
                if (!window.TryGetCurrentPattern(WindowPattern.Pattern, out var pattern)) continue;
                ((WindowPattern)pattern).Close();
                return "Close";
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or UnauthorizedAccessException or COMException) { }
        }
        return null;
    }

    /// <summary>Two files, one of them already at the destination: Skip or closing the dialog (Cancel) after one file already landed ends as Partial.</summary>
    private static async Task CheckConflictPartial(TextWriter log, string from, string to, TransferKind kind, string button)
    {
        var tag = $"{kind}-{button}".ToLowerInvariant();
        var fresh = Path.Combine(from, $"{tag}-fresh.txt");
        var clash = Path.Combine(from, $"{tag}-clash.txt");
        var existing = Path.Combine(to, $"{tag}-clash.txt");
        File.WriteAllText(fresh, "fresh");
        File.WriteAllText(clash, "new content");
        File.WriteAllText(existing, "old");
        File.SetLastWriteTimeUtc(clash, DateTime.UtcNow.AddDays(-1));
        var job = TransferList.Begin(kind, [fresh, clash], to);
        var transfer = kind == TransferKind.Copy
            ? FileOperations.CopyAsync([fresh, clash], to, 0, job)
            : FileOperations.MoveAsync([fresh, clash], to, 0, job);
        string? clicked = null;
        for (var i = 0; i < 100 && !transfer.IsCompleted && clicked is null; i++)
        {
            await Task.Delay(100);
            clicked = await Task.Run(() => ClickDialogButton(button));
        }
        if (clicked is null)
            throw new InvalidOperationException($"The conflict dialog never offered {button}. Windows showed: " + string.Join(" | ", DialogNames()));
        if (await transfer.WaitAsync(TimeSpan.FromSeconds(8)) || job.State != TransferState.Partial || job.ItemsDone != 1 ||
            File.ReadAllText(Path.Combine(to, Path.GetFileName(fresh))) != "fresh" ||
            File.Exists(fresh) != (kind == TransferKind.Copy) || File.ReadAllText(clash) != "new content" || File.ReadAllText(existing) != "old")
            throw new InvalidOperationException($"{kind} after {button} ended as {job.State} with {job.ItemsDone} transferred, or left unexpected file contents.");
        log.WriteLine($"PASS {kind} of two files with one conflict ended as {job.State} after {button} in the native dialog, with both unfinished files intact.");
    }
}
