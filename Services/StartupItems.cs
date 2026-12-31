using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;

namespace Dockhaven.Services;

internal enum StartupSource { UserRun, PcRun, PcRun32, UserFolder, CommonFolder, Task }

internal enum StartupState { On, Off, Unknown }

/// <summary>
/// One thing that starts at sign-in. Name is the registry value, the file in the Startup folder or the task's full path. The
/// command is text to show: nothing here runs it. File is the program the publisher is read from, "" when there is none.
/// </summary>
internal sealed record StartupItem(StartupSource Source, string Name, string Command, string File, StartupState State, string Raw = "")
{
    /// <summary>Changing it needs an administrator. For a task only Windows' own answer tells.</summary>
    internal bool ForWholePc => Source is StartupSource.PcRun or StartupSource.PcRun32 or StartupSource.CommonFolder;
}

internal sealed record FolderEntry(string Name, string Command, string File);

internal sealed record LogonTask(string Path, string Command, string File, bool Enabled);

/// <summary>The two Startup folders.</summary>
internal interface IStartupFolders { IReadOnlyList<FolderEntry> Read(bool common); }

/// <summary>The scheduled tasks that start at sign-in.</summary>
internal interface IStartupTasks
{
    IReadOnlyList<LogonTask> Read();
    void SetEnabled(string path, bool enabled);
}

/// <summary>This person's StartupApproved values; those of the whole PC are written by the elevated tool. null removes the value.</summary>
internal interface IStartupApprovals { void Write(RegKey key, string name, byte[]? value); }

/// <summary>
/// What starts with Windows, and switching it the way Task Manager does: a StartupApproved value beside the entry, which stays
/// where it is. Microsoft does not document the value. Only the forms seen on Windows are understood (12 bytes, first byte 02 or
/// 06 on, 03 or 07 off with the time); any other is shown and never rewritten. The bytes that were there are kept in a small file,
/// so switching back puts exactly those back.
/// </summary>
internal sealed class StartupItems(IRegistry registry, IStartupFolders folders, IStartupTasks tasks, IStartupApprovals approvals,
    string recordFile, Func<DateTime>? now = null)
{
    private const int AccessDenied = unchecked((int)0x80070005);
    private const string Run = @"\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    private static readonly (StartupSource Source, RegKey Key)[] RunKeys =
    [
        (StartupSource.UserRun, new(RegRoot.User, "Software" + Run)),
        (StartupSource.PcRun, new(RegRoot.Machine, "SOFTWARE" + Run)),
        (StartupSource.PcRun32, new(RegRoot.Machine, @"SOFTWARE\WOW6432Node" + Run)),
    ];

    /// <summary>The value before Dockhaven's first change and the one it wrote, as hex; null means there was no value.</summary>
    private sealed record Change(string? Before, string? Written);

    /// <summary>The last read could not get the scheduled tasks: the list has none, which does not mean there are none.</summary>
    internal bool TasksFailed { get; private set; }

    internal static StartupItems ThisPc() => new(new WindowsRegistry(), new WindowsStartupFolders(), new WindowsLogonTasks(),
        new WindowsStartupApprovals(), Path.Combine(DataFolder.Root, "startup-undo.json"));

    internal List<StartupItem> Read()
    {
        var items = new List<StartupItem>();
        foreach (var (source, key) in RunKeys)
            foreach (var (name, value) in registry.Values(key))
                if (name.Length > 0 && value is string text)
                {
                    var command = text.TrimEnd('\0');
                    items.Add(Item(source, name, command, FileOf(command, System.IO.File.Exists)));
                }
        foreach (var common in new[] { false, true })
            items.AddRange(folders.Read(common).Select(entry =>
                Item(common ? StartupSource.CommonFolder : StartupSource.UserFolder, entry.Name, entry.Command, entry.File)));
        TasksFailed = false;
        try
        {
            // Windows' own tasks are not startup programs, and the elevated tool does not switch them.
            items.AddRange(tasks.Read().Where(task => !task.Path.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase))
                .Select(task => new StartupItem(StartupSource.Task, task.Path, task.Command, task.File, task.Enabled ? StartupState.On : StartupState.Off)));
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException)
        {
            AppLog.Write("Startup apps: the scheduled tasks could not be read: " + ex.GetType().Name);
            TasksFailed = true;
        }
        return items;
    }

    /// <summary>
    /// Switches one entry on or off. Declined: the person said no, nothing changed. Failed: it is gone, its value is not one
    /// Dockhaven knows, or Windows did not take the change.
    /// </summary>
    internal async Task<ElevatedResult> SetAsync(StartupItem item, bool on, Func<string, IReadOnlyList<string>, Func<bool>, Task<ElevatedResult>> elevate)
    {
        if (item.Source == StartupSource.Task) return await SetTask(item.Name, on, elevate);
        if (!Present(item)) return ElevatedResult.Failed;
        // Read again: Task Manager may have changed it since the list was made.
        var current = Approval(item.Source, item.Name);
        var state = StateOf(current);
        if (state == StartupState.Unknown) return ElevatedResult.Failed;
        var wanted = on ? StartupState.On : StartupState.Off;
        if (state == wanted) return ElevatedResult.Done;

        var bytes = (byte[]?)current;
        // Unreadable is not empty: saving over it would lose the bytes it keeps.
        if (Load() is not { } records) return ElevatedResult.Failed;
        var id = $"{item.Source}|{item.Name}";
        var kept = records.GetValueOrDefault(id);
        // A value Dockhaven did not write was changed elsewhere: that one is now the one to return to.
        var original = kept is not null && kept.Written == Hex(bytes) && Usable(kept.Before) ? Bytes(kept.Before) : bytes;
        var target = StateOf(original) == wanted ? original : Make(bytes, on);

        // Kept before anything is written, so the old bytes cannot be lost.
        records[id] = new Change(Hex(original), Hex(target));
        if (!Save(records)) return ElevatedResult.Failed;
        // The question can stay open for long: what it was asked about must still be there when the tool runs.
        var changed = false;
        var result = await Write(item, target, elevate, () => !(changed = !Holds(item, bytes)));
        if (changed) result = ElevatedResult.Failed;
        if (result != ElevatedResult.Done)
        {
            if (kept is null) records.Remove(id);
            else records[id] = kept;
            Save(records);
        }
        else if (Hex(target) == Hex(original))
        {
            records.Remove(id);
            Save(records);
        }
        return result;
    }

    /// <summary>The program a command starts, or "". A path on another computer is not even looked for.</summary>
    internal static string FileOf(string command, Func<string, bool> exists)
    {
        var text = Environment.ExpandEnvironmentVariables(command).Trim();
        if (ShortcutPolicy.IsNetworkPath(text.TrimStart(' ', '"'))) return "";
        return InstalledPrograms.Split(text, path => ShortcutPolicy.IsLocalFullPath(path) && exists(path)) is var (program, _)
            && ShortcutPolicy.IsLocalFullPath(program) ? program : "";
    }

    /// <summary>The company the program's version information names; the program is not started.</summary>
    internal static string PublisherOf(string file)
    {
        if (!ShortcutPolicy.IsLocalFullPath(file)) return "";
        try { return System.IO.File.Exists(file) ? FileVersionInfo.GetVersionInfo(file).CompanyName?.Trim() ?? "" : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or SecurityException) { return ""; }
    }

    private StartupItem Item(StartupSource source, string name, string command, string file)
    {
        var approval = Approval(source, name);
        var raw = approval switch { null => "", byte[] bytes => Convert.ToHexString(bytes), _ => approval.ToString() ?? "" };
        return new StartupItem(source, name, command, file, StateOf(approval), raw);
    }

    private static RegKey ApprovalKey(StartupSource source) => source switch
    {
        StartupSource.UserRun => new(RegRoot.User, "Software" + Approved + "Run"),
        StartupSource.PcRun => new(RegRoot.Machine, "SOFTWARE" + Approved + "Run"),
        StartupSource.PcRun32 => new(RegRoot.Machine, "SOFTWARE" + Approved + "Run32"),
        StartupSource.UserFolder => new(RegRoot.User, "Software" + Approved + "StartupFolder"),
        StartupSource.CommonFolder => new(RegRoot.Machine, "SOFTWARE" + Approved + "StartupFolder"),
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    };

    private object? Approval(StartupSource source, string name) =>
        registry.Values(ApprovalKey(source)).TryGetValue(name, out var value) ? value : null;

    private static StartupState StateOf(object? approval) => approval switch
    {
        null => StartupState.On,
        byte[] { Length: 12 } b when b[1] == 0 && b[2] == 0 && b[3] == 0 => b[0] switch
        {
            2 or 6 => StartupState.On,
            3 or 7 => StartupState.Off,
            _ => StartupState.Unknown
        },
        _ => StartupState.Unknown
    };

    /// <summary>What Task Manager writes: the low bit of the first byte is "off", then the time it was switched off.</summary>
    private byte[] Make(byte[]? from, bool on)
    {
        var value = new byte[12];
        var first = from?[0] ?? 2;
        value[0] = (byte)(on ? first & ~1 : first | 1);
        if (!on) BitConverter.TryWriteBytes(value.AsSpan(4), (now?.Invoke() ?? DateTime.UtcNow).ToFileTimeUtc());
        return value;
    }

    private bool Present(StartupItem item)
    {
        var run = RunKeys.FirstOrDefault(k => k.Source == item.Source).Key;
        return run is not null ? registry.Values(run).ContainsKey(item.Name)
            : folders.Read(item.Source == StartupSource.CommonFolder).Any(e => e.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase));
    }

    private bool Holds(StartupItem item, byte[]? bytes) => Approval(item.Source, item.Name) switch
    {
        null => bytes is null,
        byte[] now => bytes is not null && now.AsSpan().SequenceEqual(bytes),
        _ => false
    };

    private async Task<ElevatedResult> Write(StartupItem item, byte[]? value, Func<string, IReadOnlyList<string>, Func<bool>, Task<ElevatedResult>> elevate,
        Func<bool> unchanged)
    {
        var key = ApprovalKey(item.Source);
        if (item.ForWholePc)
            return await elevate("reg.exe", value is null
                ? ["delete", key.ToString(), "/v", item.Name, "/f"]
                : ["add", key.ToString(), "/v", item.Name, "/t", "REG_BINARY", "/d", Convert.ToHexString(value), "/f"], unchanged);
        try
        {
            approvals.Write(key, item.Name, value);
            return ElevatedResult.Done;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            AppLog.Write("Startup apps: the change was not written: " + ex.GetType().Name);
            return ElevatedResult.Failed;
        }
    }

    private async Task<ElevatedResult> SetTask(string path, bool on, Func<string, IReadOnlyList<string>, Func<bool>, Task<ElevatedResult>> elevate)
    {
        try
        {
            tasks.SetEnabled(path, on);
            return ElevatedResult.Done;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException { HResult: AccessDenied })
        {
            return await elevate("schtasks.exe", ["/Change", "/TN", path, on ? "/ENABLE" : "/DISABLE"], () => true);
        }
        catch (Exception ex) when (ex is COMException or IOException)
        {
            AppLog.Write("Startup apps: the task was not switched: " + ex.GetType().Name);
            return ElevatedResult.Failed;
        }
    }

    private static string? Hex(byte[]? value) => value is null ? null : Convert.ToHexString(value);
    private static byte[]? Bytes(string? hex) => hex is null ? null : Convert.FromHexString(hex);

    // The record is a file a person can edit: only a value Windows would write itself is ever put back.
    private static bool Usable(string? hex) =>
        hex is null || hex.Length == 24 && hex.All(char.IsAsciiHexDigit) && StateOf(Convert.FromHexString(hex)) != StartupState.Unknown;

    /// <summary>Empty when there is no record yet or it is damaged; null when it is there and cannot be read.</summary>
    private Dictionary<string, Change>? Load()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, Change>>(System.IO.File.ReadAllText(recordFile)) ?? []; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException) { return []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Startup apps: the undo record could not be read: " + ex.GetType().Name);
            return null;
        }
    }

    private bool Save(Dictionary<string, Change> records)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(recordFile)!);
            System.IO.File.WriteAllText(recordFile + ".tmp", JsonSerializer.Serialize(records));
            System.IO.File.Move(recordFile + ".tmp", recordFile, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Startup apps: the undo record was not saved: " + ex.GetType().Name);
            return false;
        }
    }
}

/// <summary>This person's and the PC's Startup folders, read only.</summary>
internal sealed class WindowsStartupFolders : IStartupFolders
{
    public IReadOnlyList<FolderEntry> Read(bool common)
    {
        var folder = Environment.GetFolderPath(common ? Environment.SpecialFolder.CommonStartup : Environment.SpecialFolder.Startup);
        try
        {
            return folder.Length == 0 || !Directory.Exists(folder) ? [] : Directory.GetFiles(folder)
                .Where(path => !Path.GetFileName(path).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                .Select(Entry).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static FolderEntry Entry(string path)
    {
        var name = Path.GetFileName(path);
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || MainWindow.ReadLink(path) is not var (target, arguments))
            return new FolderEntry(name, path, path);
        return new FolderEntry(name, target.Length == 0 ? path : $"\"{target}\" {arguments}".TrimEnd(), target);
    }
}

/// <summary>Task Scheduler's own COM interface. Reading, and the task's Enabled switch: nothing is created or run.</summary>
internal sealed class WindowsLogonTasks : IStartupTasks
{
    private const int Hidden = 1; // TASK_ENUM_HIDDEN: a hidden task starts all the same
    private const int AtLogon = 9; // TASK_TRIGGER_LOGON
    private const int Program = 0; // TASK_ACTION_EXEC

    public IReadOnlyList<LogonTask> Read()
    {
        var found = new List<LogonTask>();
        Walk(Service().GetFolder(@"\"), found);
        return found;
    }

    public void SetEnabled(string path, bool enabled) => Service().GetFolder(@"\").GetTask(path).Enabled = enabled;

    private static dynamic Service()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new COMException("Task Scheduler is not available.");
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        return service;
    }

    private static void Walk(dynamic folder, List<LogonTask> found)
    {
        // One folder or task that may not be read does not take the others with it.
        try
        {
            foreach (dynamic task in folder.GetTasks(Hidden))
                try { Add(task, found); }
                catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or ArgumentException) { }
            foreach (dynamic below in folder.GetFolders(0)) Walk(below, found);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException) { }
    }

    internal static void Add(dynamic task, List<LogonTask> found)
    {
        var atLogon = false;
        foreach (dynamic trigger in task.Definition.Triggers) atLogon |= (int)trigger.Type == AtLogon && (bool)trigger.Enabled;
        if (!atLogon) return;
        string command = "", file = "";
        foreach (dynamic action in task.Definition.Actions)
        {
            if ((int)action.Type != Program) continue;
            string path = (string?)action.Path ?? "", arguments = (string?)action.Arguments ?? "";
            command = $"{path} {arguments}".Trim();
            file = Environment.ExpandEnvironmentVariables(path).Trim().Trim('"');
            break;
        }
        found.Add(new LogonTask((string)task.Path, command, file, (bool)task.Enabled));
    }
}

/// <summary>Writes this person's StartupApproved values. Never a key of the whole PC.</summary>
internal sealed class WindowsStartupApprovals : IStartupApprovals
{
    public void Write(RegKey key, string name, byte[]? value)
    {
        if (key.Root != RegRoot.User) throw new UnauthorizedAccessException();
        using var open = Registry.CurrentUser.CreateSubKey(key.Path);
        if (value is null) open.DeleteValue(name, throwOnMissingValue: false);
        else open.SetValue(name, value, RegistryValueKind.Binary);
    }
}
