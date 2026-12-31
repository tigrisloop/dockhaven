using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Dockhaven.Services;

internal enum RegRoot { Machine, User }

/// <summary>
/// One registry key, by its real path: the 32-bit programs of a PC are under SOFTWARE\WOW6432Node, so every key has one name
/// and a .reg backup of it goes back to the same place.
/// </summary>
internal sealed record RegKey(RegRoot Root, string Path)
{
    internal string Leaf => Path[(Path.LastIndexOf('\\') + 1)..];
    internal string LongName => (Root == RegRoot.Machine ? @"HKEY_LOCAL_MACHINE\" : @"HKEY_CURRENT_USER\") + Path;
    internal RegKey Child(string name) => this with { Path = Path + '\\' + name };
    public override string ToString() => (Root == RegRoot.Machine ? @"HKLM\" : @"HKCU\") + Path;

    public bool Equals(RegKey? other) => other is not null && Root == other.Root && Path.Equals(other.Path, StringComparison.OrdinalIgnoreCase);
    public override int GetHashCode() => HashCode.Combine(Root, StringComparer.OrdinalIgnoreCase.GetHashCode(Path));
}

/// <summary>Reading the registry, and nothing else. Tests stand in a made-up one.</summary>
internal interface IRegistry
{
    bool Exists(RegKey key);
    IReadOnlyList<string> SubKeys(RegKey key);
    /// <summary>The same, strictly: null when the key cannot be opened.</summary>
    IReadOnlyList<string>? OpenedSubKeys(RegKey key);
    IReadOnlyDictionary<string, object> Values(RegKey key);
}

/// <summary>The registry of this PC, read only, in the 64-bit view.</summary>
internal sealed class WindowsRegistry : IRegistry
{
    public bool Exists(RegKey key)
    {
        // A key that cannot be opened is still there.
        try { using var open = Open(key); return open is not null; }
        catch (Exception ex) when (Expected(ex)) { return true; }
    }

    public IReadOnlyList<string> SubKeys(RegKey key)
    {
        try { using var open = Open(key); return open?.GetSubKeyNames() ?? []; }
        catch (Exception ex) when (Expected(ex)) { return []; }
    }

    public IReadOnlyList<string>? OpenedSubKeys(RegKey key)
    {
        try { using var open = Open(key); return open?.GetSubKeyNames(); }
        catch (Exception ex) when (Expected(ex)) { return null; }
    }

    public IReadOnlyDictionary<string, object> Values(RegKey key)
    {
        var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var open = Open(key);
            foreach (var name in open?.GetValueNames() ?? [])
                if (open!.GetValue(name) is { } value) values[name] = value;
        }
        catch (Exception ex) when (Expected(ex)) { }
        return values;
    }

    private static bool Expected(Exception ex) => ex is SecurityException or UnauthorizedAccessException or IOException;

    private static RegistryKey? Open(RegKey key)
    {
        using var hive = RegistryKey.OpenBaseKey(key.Root == RegRoot.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);
        return hive.OpenSubKey(key.Path);
    }
}

/// <summary>One entry of the lists of installed programs, as the registry has it. Nothing in it is trusted.</summary>
internal sealed record InstalledProgram(RegKey Key, string Name, string Publisher, string Version, string InstallLocation,
    string DisplayIcon, string UninstallString, string QuietUninstallString, long Size, bool WindowsInstaller, bool NoRemove, bool Hidden);

internal static partial class InstalledPrograms
{
    private const string List = @"Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly RegKey[] Lists =
    [
        new(RegRoot.Machine, @"SOFTWARE\" + List),
        new(RegRoot.Machine, @"SOFTWARE\WOW6432Node\" + List),
        new(RegRoot.User, @"Software\" + List),
    ];

    // Programs that run other programs or commands: an uninstall command never starts one of them.
    private static readonly HashSet<string> Interpreters = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "powershell_ise.exe", "wscript.exe", "cscript.exe", "mshta.exe", "rundll32.exe", "regsvr32.exe",
        "msiexec.exe", "conhost.exe", "forfiles.exe", "wmic.exe", "reg.exe", "regedit.exe", "explorer.exe", "bash.exe", "wsl.exe", "wt.exe",
        "schtasks.exe", "sc.exe", "msbuild.exe", "installutil.exe"
    };

    /// <summary>Every entry, the hidden ones too: the never-list of the leftover scan needs them all.</summary>
    internal static List<InstalledProgram> Read(IRegistry registry) =>
        Lists.SelectMany(list => registry.SubKeys(list).Select(name => Entry(list.Child(name), registry.Values(list.Child(name))))).ToList();

    /// <summary>The entries a person sees, by name: no parts of Windows, no updates.</summary>
    internal static List<InstalledProgram> Shown(IEnumerable<InstalledProgram> all) =>
        all.Where(p => p.Name.Length > 0 && !p.Hidden).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    private static InstalledProgram Entry(RegKey key, IReadOnlyDictionary<string, object> values)
    {
        string Text(string name) => values.TryGetValue(name, out var v) && v is string s ? s.TrimEnd('\0').Trim() : "";
        long Number(string name) => values.TryGetValue(name, out var v) && v is int or long ? Convert.ToInt64(v) : 0;
        var hidden = Number("SystemComponent") == 1 || Text("ParentKeyName").Length > 0
            || Text("ReleaseType") is "Update" or "Hotfix" or "Security Update";
        return new InstalledProgram(key, Text("DisplayName"), Text("Publisher"), Text("DisplayVersion"), Text("InstallLocation"),
            Text("DisplayIcon"), Text("UninstallString"), Text("QuietUninstallString"), Math.Max(0, Number("EstimatedSize")) * 1024,
            Number("WindowsInstaller") == 1, Number("NoRemove") == 1, hidden);
    }

    /// <summary>
    /// How the program's own uninstaller is started, or null when its command is not one Dockhaven runs: then it is removed on
    /// Windows' apps page. Nothing goes through a shell's command line.
    /// </summary>
    internal static ProcessStartInfo? Uninstaller(InstalledProgram program, Func<string, bool> exists)
    {
        if (program.NoRemove) return null;
        var command = program.UninstallString;
        if (Msiexec().IsMatch(command) || command.Length == 0 && program.WindowsInstaller)
        {
            // Only "remove this product": whatever else the registry's command says is left out.
            var named = ProductSwitch().Match(command);
            var id = command.Length == 0 ? program.Key.Leaf : named.Groups[1].Value;
            if (!Guid.TryParseExact(id, "B", out var product)) return null;
            // A key named by a product code must be removing that product and no other.
            if (Guid.TryParseExact(program.Key.Leaf, "B", out var own) && own != product) return null;
            var msiexec = System.IO.Path.Combine(Environment.SystemDirectory, "msiexec.exe");
            if (!ShortcutPolicy.Allowed(msiexec)) return null;
            return new ProcessStartInfo(msiexec, "/x " + product.ToString("B").ToUpperInvariant())
            {
                UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory
            };
        }

        // Before anything looks for the file: looking would already contact the other computer.
        if (ShortcutPolicy.IsNetworkPath(command.TrimStart(' ', '"'))) return null;
        if (Split(command, exists) is not var (path, arguments)) return null;
        if (!ShortcutPolicy.IsLocalFullPath(path) || !ShortcutPolicy.Allowed(path) || !exists(path)) return null;
        // Judged by its long name: "POWERS~1.EXE" is powershell.
        var real = PathNames.Long(path);
        if (!System.IO.Path.GetExtension(real).Equals(".exe", StringComparison.OrdinalIgnoreCase)
            || Interpreters.Contains(System.IO.Path.GetFileName(real))) return null;
        foreach (var folder in new[] { Environment.SpecialFolder.System, Environment.SpecialFolder.SystemX86 })
            if (System.IO.Path.GetFullPath(real).StartsWith(Environment.GetFolderPath(folder) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return null;
        // UseShellExecute lets Windows ask for administrator rights when the uninstaller needs them. The full path is what runs.
        return new ProcessStartInfo(path, arguments) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(path) ?? "" };
    }

    /// <summary>The program and what follows it. Without quotes the program ends at the first ".exe" that is a file.</summary>
    internal static (string Program, string Arguments)? Split(string command, Func<string, bool> exists)
    {
        command = command.Trim();
        if (command.Length is 0 or > 4000 || command.Any(char.IsControl)) return null;
        if (command[0] == '"')
        {
            var end = command.IndexOf('"', 1);
            if (end < 0 || end + 1 < command.Length && command[end + 1] != ' ') return null;
            return (command[1..end], command[(end + 1)..].Trim());
        }
        foreach (var end in ExeEnds(command))
            if (exists(command[..end])) return (command[..end], command[end..].Trim());
        return null;
    }

    private static IEnumerable<int> ExeEnds(string command)
    {
        for (var i = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); i >= 0; i = command.IndexOf(".exe", i + 4, StringComparison.OrdinalIgnoreCase))
            if (i + 4 == command.Length || command[i + 4] == ' ') yield return i + 4;
    }

    /// <summary>
    /// The folders an entry points to, for keeping them out of another program's leftovers. Generous on purpose: variables are
    /// expanded and every possible end of an unquoted program path counts.
    /// </summary>
    internal static IEnumerable<string> PointsTo(InstalledProgram program)
    {
        var location = Environment.ExpandEnvironmentVariables(program.InstallLocation).Trim().Trim('"');
        if (location.Length > 0) yield return location;
        foreach (var folder in PointsToFiles(program)) yield return folder;
    }

    /// <summary>The folders of the program's icon and of its uninstallers.</summary>
    internal static IEnumerable<string> PointsToFiles(InstalledProgram program)
    {
        var files = new List<string>();
        if (program.DisplayIcon.Length > 0) files.Add(IconIndex().Replace(program.DisplayIcon, "").Trim().Trim('"'));
        foreach (var command in new[] { program.UninstallString, program.QuietUninstallString })
        {
            if (command.StartsWith('"')) files.Add(command.Split('"')[1]);
            else files.AddRange(ExeEnds(command).Select(end => command[..end]));
        }
        foreach (var file in files)
        {
            var full = Environment.ExpandEnvironmentVariables(file);
            if (ShortcutPolicy.IsLocalFullPath(full) && System.IO.Path.GetDirectoryName(full) is { Length: > 0 } folder) yield return folder;
        }
    }

    [GeneratedRegex(@"^\s*(""[^""]*\\msiexec(\.exe)?""|([^""]*\\)?msiexec(\.exe)?)(\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Msiexec();

    [GeneratedRegex(@"\s[/-][ix]\s*""?(\{[0-9a-f\-]{36}\})""?(?=\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ProductSwitch();

    [GeneratedRegex(@",\s*-?\d+\s*$")]
    private static partial Regex IconIndex();
}

internal static class PathNames
{
    /// <summary>The path with its 8.3 short names written out; as given when there is nothing there.</summary>
    internal static string Long(string path)
    {
        var buffer = new char[2048];
        var length = GetLongPathName(path, buffer, buffer.Length);
        return length > 0 && length < buffer.Length ? new string(buffer, 0, (int)length) : path;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetLongPathNameW", CharSet = CharSet.Unicode)]
    private static extern uint GetLongPathName(string path, [Out] char[] buffer, int size);
}

/// <summary>
/// Which processes an uninstaller started. Many uninstallers copy themselves, start the copy and end at once: the leftovers
/// must not be looked for while the copy still works.
/// </summary>
internal static class ProcessTree
{
    /// <summary>Adds the children of the known processes; true while any of the tree is running.</summary>
    internal static bool Grow(HashSet<int> tree, IReadOnlyList<(int Id, int Parent)> running)
    {
        bool added;
        do
        {
            added = false;
            foreach (var (id, parent) in running)
                if (id > 4 && tree.Contains(parent)) added |= tree.Add(id);
        } while (added);
        return running.Any(p => tree.Contains(p.Id));
    }

    /// <summary>Returns when the process and everything it started have ended.</summary>
    internal static async Task Wait(int id, Func<IReadOnlyList<(int Id, int Parent)>> running, Func<CancellationToken, Task> pause, CancellationToken cancel)
    {
        var tree = new HashSet<int> { id };
        while (Grow(tree, running())) await pause(cancel);
    }

    internal static IReadOnlyList<(int Id, int Parent)> Running()
    {
        var list = new List<(int, int)>();
        var snapshot = CreateToolhelp32Snapshot(2 /* TH32CS_SNAPPROCESS */, 0);
        if (snapshot == -1) return list;
        try
        {
            var entry = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() };
            for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
                list.Add(((int)entry.Id, (int)entry.Parent));
        }
        finally { CloseHandle(snapshot); }
        return list;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public int Size;
        public uint Usage, Id;
        public nint Heap;
        public uint Module, Threads, Parent;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint CreateToolhelp32Snapshot(uint flags, uint process);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)] private static extern bool Process32First(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)] private static extern bool Process32Next(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
