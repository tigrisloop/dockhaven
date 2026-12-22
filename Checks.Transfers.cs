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
        // The checks below read COM progress, so they run the COM engine regardless of the saved setting.
        var previous = FileOperations.EngineOverride;
        FileOperations.EngineOverride = TransferEngine.Auto;
        try
        {
            var from = Directory.CreateDirectory(Path.Combine(root, "from")).FullName;
            var to = Directory.CreateDirectory(Path.Combine(root, "to")).FullName;
            var source = Path.Combine(from, "a.txt");
            File.WriteAllText(source, "transfer check");
            var copy = TransferList.Begin(TransferKind.Copy, [source], to);
            if (!await RunCheckedTransfer(log, copy, TransferEngine.Auto, "copy") || copy.State != TransferState.Done ||
                !File.Exists(Path.Combine(to, "a.txt")) || !File.Exists(source))
                throw new InvalidOperationException($"Copy ended as {copy.State}.");
            var move = TransferList.Begin(TransferKind.Move, [source], Path.Combine(to, "moved"));
            Directory.CreateDirectory(Path.Combine(to, "moved"));
            if (!await RunCheckedTransfer(log, move, TransferEngine.Auto, "move") || move.State != TransferState.Done ||
                File.Exists(source) || !File.Exists(Path.Combine(to, "moved", "a.txt")))
                throw new InvalidOperationException($"Move ended as {move.State}, {move.Error}, {move.ItemsDone} items, {move.WorkDone}/{move.WorkTotal} points, source present: {File.Exists(source)}.");
            var missing = TransferList.Begin(TransferKind.Copy, [Path.Combine(from, "none.txt")], to);
            if (await RunCheckedTransfer(log, missing, TransferEngine.Auto, "missing-source copy") || missing.State == TransferState.Done)
                throw new InvalidOperationException("Copying a missing file was reported as done.");
            log.WriteLine($"COM work points received: copy {copy.WorkDone}/{copy.WorkTotal}, move {move.WorkDone}/{move.WorkTotal}.");
            if (copy.WorkTotal <= 0 || move.WorkTotal <= 0)
                throw new InvalidOperationException("Copy and move did not both report COM progress.");
            var tree = Directory.CreateDirectory(Path.Combine(from, "tree")).FullName;
            Directory.CreateDirectory(Path.Combine(tree, "nested"));
            File.WriteAllText(Path.Combine(tree, "nested", "content.txt"), "inside the folder");
            var treeCopy = TransferList.Begin(TransferKind.Copy, [tree], to);
            if (!await RunCheckedTransfer(log, treeCopy, TransferEngine.Auto, "folder copy") || treeCopy.ItemsDone != 1 ||
                File.ReadAllText(Path.Combine(to, "tree", "nested", "content.txt")) != "inside the folder")
                throw new InvalidOperationException($"A folder tree was not counted as one source ({treeCopy.State}, {treeCopy.ItemsDone}, {treeCopy.Error}).");
            var sameFolderSource = Path.Combine(from, "collision.txt");
            File.WriteAllText(sameFolderSource, "keep both");
            var sameFolder = TransferList.Begin(TransferKind.Copy, [sameFolderSource], from);
            if (!await RunCheckedTransfer(log, sameFolder, TransferEngine.Auto, "same-folder copy").WaitAsync(TimeSpan.FromSeconds(12)) ||
                Directory.GetFiles(from, "collision*.txt").Length != 2)
                throw new InvalidOperationException($"A same-folder copy did not keep both files ({sameFolder.State}, {sameFolder.Error}).");
            log.WriteLine("PASS A folder tree counted as one source, and a same-folder copy kept both files.");
            var fresh = Path.Combine(from, "valid.txt");
            File.WriteAllText(fresh, "valid source");
            string[] mixedSources = [Path.Combine(from, "missing-source.txt"), fresh];
            var mixed = TransferList.Begin(TransferKind.Copy, mixedSources, to);
            if (await RunCheckedTransfer(log, mixed, TransferEngine.Auto, "mixed-source copy") || mixed.State != TransferState.Partial ||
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
            await CheckClassicEngine(log, from, to);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
            TransferList.Reset();
            FileOperations.EngineOverride = previous;
        }
    }

    private static string EngineName(TransferEngine? engine) => engine switch
    {
        TransferEngine.Auto => "IFileOperation (COM)",
        TransferEngine.Classic => "SHFileOperation (Classic)",
        _ => "unconfirmed"
    };

    private static async Task<bool> RunCheckedTransfer(TextWriter log, TransferProgress job, TransferEngine expected, string operation)
    {
        var worked = job.Kind == TransferKind.Copy
            ? await FileOperations.CopyAsync(job.Sources, job.Destination, 0, job)
            : await FileOperations.MoveAsync(job.Sources, job.Destination, 0, job);
        if (job.UsedEngine != expected)
            throw new InvalidOperationException($"{operation}: expected {EngineName(expected)}, used {EngineName(job.UsedEngine)} ({job.State}).");
        log.WriteLine($"{operation}: used {EngineName(job.UsedEngine)}.");
        return worked;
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
        var copy = RunCheckedTransfer(log, job, TransferEngine.Auto, "copy conflict (Skip)");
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
        log.WriteLine($"Invoked {clicked} in the native copy conflict dialog.");
        if (await copy.WaitAsync(TimeSpan.FromSeconds(45)))
            throw new InvalidOperationException("The copy succeeded after Skip was chosen.");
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
            if (!DialogName(window).Contains("Replace or Skip", StringComparison.OrdinalIgnoreCase)) continue;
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
        var transfer = RunCheckedTransfer(log, job, TransferEngine.Auto, $"{kind} conflict ({button})");
        string? clicked = null;
        for (var i = 0; i < 100 && !transfer.IsCompleted && clicked is null; i++)
        {
            await Task.Delay(100);
            clicked = await Task.Run(() => ClickDialogButton(button));
        }
        if (clicked is null)
            throw new InvalidOperationException($"The conflict dialog never offered {button}. Windows showed: " + string.Join(" | ", DialogNames()));
        log.WriteLine($"Invoked {clicked} in the native {kind} conflict dialog.");
        var completion = transfer.WaitAsync(TimeSpan.FromSeconds(45));
        // Explorer can leave the single-conflict dialog open after UI Automation returns from Invoke.
        // Retry that same response once if the transfer is still waiting there.
        if (button == "Skip" && await Task.WhenAny(completion, Task.Delay(2000)) != completion &&
            await Task.Run(() => ClickDialogButton(button)) is { } retried)
            log.WriteLine($"Retried {retried} in the native {kind} conflict dialog.");
        if (await completion || job.State != TransferState.Partial || job.ItemsDone != 1 ||
            File.ReadAllText(Path.Combine(to, Path.GetFileName(fresh))) != "fresh" ||
            File.Exists(fresh) != (kind == TransferKind.Copy) || File.ReadAllText(clash) != "new content" || File.ReadAllText(existing) != "old")
            throw new InvalidOperationException($"{kind} after {button} ended as {job.State} with {job.ItemsDone} transferred, or left unexpected file contents.");
        log.WriteLine($"PASS {kind} of two files with one conflict ended as {job.State} after {button} in the native dialog, with both unfinished files intact.");
    }

    /// <summary>Standalone mode (--check-explorer-undo): runs the Undo experiment for both engines and writes the verdict.</summary>
    internal static async Task RunExplorerUndo(TextWriter log)
    {
        var com = await CheckExplorerUndo(log, TransferEngine.Auto);
        var classic = await CheckExplorerUndo(log, TransferEngine.Classic);
        log.WriteLine($"RESULT COM undo proven: {com}. Classic undo proven: {classic}.");
        if (!com || !classic) throw new InvalidOperationException("Explorer Undo failed or was inconclusive.");
    }

    /// <summary>The classic engine (SHFileOperation, the fallback setting) copies and moves real files and reports Done.</summary>
    private static async Task CheckClassicEngine(TextWriter log, string from, string to)
    {
        var previous = FileOperations.EngineOverride;
        FileOperations.EngineOverride = TransferEngine.Classic;
        try
        {
            var source = Path.Combine(from, "classic.txt");
            File.WriteAllText(source, "classic engine");
            var copy = TransferList.Begin(TransferKind.Copy, [source], to);
            if (!await RunCheckedTransfer(log, copy, TransferEngine.Classic, "classic copy") || copy.State != TransferState.Done ||
                !File.Exists(source) || File.ReadAllText(Path.Combine(to, "classic.txt")) != "classic engine")
                throw new InvalidOperationException($"The classic engine copy ended as {copy.State} (COM used: {copy.UsesCom}).");
            var folder = Directory.CreateDirectory(Path.Combine(to, "classic-moved")).FullName;
            var move = TransferList.Begin(TransferKind.Move, [source], folder);
            if (!await RunCheckedTransfer(log, move, TransferEngine.Classic, "classic move") || move.State != TransferState.Done ||
                File.Exists(source) || File.ReadAllText(Path.Combine(folder, "classic.txt")) != "classic engine")
                throw new InvalidOperationException($"The classic engine move ended as {move.State}.");
            log.WriteLine("PASS The classic engine copied and moved without COM.");
        }
        finally { FileOperations.EngineOverride = previous; }
    }

    // ---- Explorer Undo ---------------------------------------------------------------------------

    [DllImport("user32.dll", EntryPoint = "SetForegroundWindow")] private static extern bool UndoSetForeground(nint window);
    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")] private static extern nint UndoGetForeground();
    [DllImport("user32.dll", EntryPoint = "ShowWindow")] private static extern bool UndoShow(nint window, int command);
    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] private static extern uint UndoThreadOf(nint window, out uint processId);
    [DllImport("user32.dll", EntryPoint = "AttachThreadInput")] private static extern bool UndoAttach(uint from, uint to, bool attach);
    [DllImport("user32.dll", EntryPoint = "SendInput")] private static extern uint UndoSend(uint count, UndoInput[] inputs, int size);
    [DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")] private static extern uint UndoCurrentThread();

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct UndoInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    private static UndoInput UndoKey(ushort key, bool up) => new() { Type = 1, Key = key, Flags = up ? 2u : 0u };

    /// <summary>
    /// Does Explorer's own Ctrl+Z undo a copy or move that Dockhaven made? Each engine is run for real between two temporary folders, then an
    /// Explorer window on the destination is focused and sent Ctrl+Z, and the files are checked. Safety: the keys go out only while that exact
    /// window is the foreground window, so no other program can receive them. Returns true only when Undo worked for every case run.
    /// </summary>
    internal static async Task<bool> CheckExplorerUndo(TextWriter log, TransferEngine engine)
    {
        var root = Path.Combine(Path.GetTempPath(), "dockhaven-undo-" + Guid.NewGuid().ToString("N"));
        var previous = FileOperations.EngineOverride;
        FileOperations.EngineOverride = engine;
        var proven = true;
        try
        {
            foreach (var move in new[] { false, true })
            {
                var kind = move ? "move" : "copy";
                var source = Directory.CreateDirectory(Path.Combine(root, kind + "-from-" + Guid.NewGuid().ToString("N")[..8])).FullName;
                var destination = Directory.CreateDirectory(Path.Combine(root, kind + "-to-" + Guid.NewGuid().ToString("N")[..8])).FullName;
                var file = Path.Combine(source, "undo-me.txt");
                File.WriteAllText(file, "undo content");
                var job = TransferList.Begin(move ? TransferKind.Move : TransferKind.Copy, [file], destination);
                var worked = await RunCheckedTransfer(log, job, engine, $"Undo {kind}").WaitAsync(TimeSpan.FromSeconds(15));
                var landed = Path.Combine(destination, "undo-me.txt");
                if (!worked || job.State != TransferState.Done || !File.Exists(landed) || File.Exists(file) == move)
                    throw new InvalidOperationException($"{EngineName(engine)} {kind} did not run ({job.State}).");

                var window = await Task.Run(() => OpenExplorerOn(destination));
                if (window == 0) { log.WriteLine($"INFO {engine} {kind}: no Explorer window could be opened, Undo not exercised."); proven = false; continue; }
                try
                {
                    if (!await Task.Run(() => FocusExactly(window)))
                    {
                        log.WriteLine($"INFO {engine} {kind}: Explorer could not be brought to the front, so no key was sent. Undo not exercised.");
                        proven = false;
                        continue;
                    }
                    await Task.Delay(500);
                    if (UndoGetForeground() != window) { log.WriteLine($"INFO {engine} {kind}: focus changed before Ctrl+Z, nothing sent."); proven = false; continue; }
                    if (UndoSend(4, [UndoKey(0x11, false), UndoKey(0x5A, false), UndoKey(0x5A, true), UndoKey(0x11, true)], 40) != 4)
                    {
                        log.WriteLine($"INFO {EngineName(engine)} {kind}: Windows did not accept the full Ctrl+Z input.");
                        proven = false;
                        continue;
                    }
                    var undone = false;
                    for (var i = 0; i < 40 && !undone; i++)
                    {
                        await Task.Delay(250);
                        undone = File.Exists(file) && !File.Exists(landed);
                    }
                    if (undone && File.ReadAllText(file) == "undo content")
                        log.WriteLine($"PASS Explorer Undo reversed the {EngineName(job.UsedEngine)} {kind}: the file is back at {(move ? "its source" : "only its source")}.");
                    else
                    {
                        log.WriteLine($"FAIL Explorer Undo did NOT reverse the {engine} engine's {kind} (source present: {File.Exists(file)}, destination present: {File.Exists(landed)}).");
                        proven = false;
                    }
                }
                finally { CloseExplorer(window); }
            }
        }
        finally
        {
            FileOperations.EngineOverride = previous;
            TransferList.Reset();
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
        }
        return proven;
    }

    /// <summary>Opens a new Explorer window on a folder and returns its handle (0 when none appeared).</summary>
    private static nint OpenExplorerOn(string folder)
    {
        var title = Path.GetFileName(folder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        for (var i = 0; i < 60; i++)
        {
            Thread.Sleep(250);
            foreach (AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children,
                         new PropertyCondition(AutomationElement.ClassNameProperty, "CabinetWClass")))
            {
                try { if (window.Current.Name == title || window.Current.Name.StartsWith(title + " - ", StringComparison.Ordinal)) return window.Current.NativeWindowHandle; }
                catch (Exception ex) when (ex is ElementNotAvailableException or COMException) { }
            }
        }
        return 0;
    }

    private static bool FocusExactly(nint window)
    {
        UndoShow(window, 9);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var foreground = UndoGetForeground();
            var other = foreground == 0 ? 0 : UndoThreadOf(foreground, out _);
            var self = UndoCurrentThread();
            var attached = other != 0 && other != self && UndoAttach(self, other, true);
            UndoSetForeground(window);
            if (attached) UndoAttach(self, other, false);
            Thread.Sleep(300);
            if (UndoGetForeground() == window) return true;
        }
        return false;
    }

    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool UndoPost(nint window, uint message, nint wParam, nint lParam);

    private static void CloseExplorer(nint window) => UndoPost(window, 0x0010, 0, 0); // WM_CLOSE
}
