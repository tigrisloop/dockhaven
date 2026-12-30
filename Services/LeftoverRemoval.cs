using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>Where a folder would go when deleted: the Recycle Bin, nowhere safe (no bin), or gone for good although there is a bin.</summary>
internal enum BinFate { Bin, NoBin, ForGood }

/// <summary>Why the whole removal stopped.</summary>
internal enum RemovalStop { None, StillInstalled, ExportFailed, NoBin, BinFailed }

/// <summary>Why one ticked item was left where it is.</summary>
internal enum KeptBecause { NotAllowed, Declined, Failed, NotTried }

internal sealed record RemovalResult(RemovalStop Stop, IReadOnlyList<Leftover> Gone, IReadOnlyList<(Leftover Item, KeptBecause Why)> Left,
    string At = "", bool SavedKeys = false);

/// <summary>Everything a removal reads or changes. <see cref="LeftoverRemoval.ThisPc"/> does it for real; tests stand each one in.</summary>
internal sealed class RemovalSteps
{
    internal required Func<IReadOnlyList<InstalledProgram>> Programs { get; init; }
    internal required LeftoverRoots Roots { get; init; }
    internal required IRegistry Registry { get; init; }
    internal required string BackupFolder { get; init; }
    internal required Func<RegKey, string, Task<bool>> Export { get; init; }
    internal required Func<string, FolderFacts, BinFate> Fate { get; init; }
    internal required Func<string, bool> AskForGood { get; init; }
    internal required Func<string, Task> Recycle { get; init; }
    internal required Action<RegKey> DeleteUserKey { get; init; }
    internal required Func<RegKey, Task<ElevatedResult>> DeleteMachineKey { get; init; }
}

/// <summary>
/// Removes ticked leftovers. In this order: a .reg backup of every key, then whether every folder can go to the Recycle Bin,
/// then the folders, then the keys. A failed backup or bin removes nothing further, and each item is checked against the
/// never-list again right before it goes. Call it on the UI thread: it asks questions.
/// </summary>
internal static class LeftoverRemoval
{
    internal static async Task<RemovalResult> Run(InstalledProgram removed, IReadOnlyList<Leftover> ticked, RemovalSteps steps)
    {
        var gone = new List<Leftover>();
        var left = new List<(Leftover, KeptBecause)>();
        var folders = new List<Leftover>();
        var keys = new List<Leftover>();
        var saved = false;
        RemovalResult Result(RemovalStop stop = RemovalStop.None, string at = "") => new(stop, gone, left, at, saved);

        if (await Rules() is not { } rules) return Result(RemovalStop.StillInstalled);
        foreach (var item in ticked)
        {
            if (item.Key is { } key)
            {
                if (!steps.Registry.Exists(key)) gone.Add(item);
                else if (rules.Key(key)) keys.Add(item);
                else left.Add((item, KeptBecause.NotAllowed));
            }
            else if (!Directory.Exists(item.Path)) gone.Add(item);
            else folders.Add(item);
        }

        // Every backup first: one that fails leaves everything where it is.
        var number = 0;
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var item in keys)
        {
            var name = string.Concat(item.Key!.Leaf.Split(Path.GetInvalidFileNameChars()));
            var file = Path.Combine(steps.BackupFolder, $"{stamp}-{++number}-{(name.Length > 40 ? name[..40] : name)}.reg");
            // reg.exe leaves out what it cannot open and still reports success; the removal as administrator would take it anyway.
            if (!await Task.Run(() => OpensInFull(steps.Registry, item.Key)) || !await steps.Export(item.Key, file))
                return Result(RemovalStop.ExportFailed, item.Path);
            saved = true;
        }

        // Then the bin, for every folder, before the first one goes.
        var toBin = new List<Leftover>();
        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); // per drive: the bin must hold them together
        foreach (var item in folders)
        {
            if (await Allowed(item, rules) is not { } facts) { left.Add((item, KeptBecause.NotAllowed)); continue; }
            var drive = Path.GetPathRoot(item.Path) ?? "";
            var together = sizes.GetValueOrDefault(drive) + facts.Size;
            var fate = await Task.Run(() => steps.Fate(item.Path, facts with { Size = together }));
            if (fate == BinFate.NoBin) return Result(RemovalStop.NoBin, item.Path);
            if (fate == BinFate.ForGood && !steps.AskForGood(item.Path)) left.Add((item, KeptBecause.Declined));
            else
            {
                sizes[drive] = together;
                toBin.Add(item);
            }
        }

        for (var i = 0; i < toBin.Count; i++)
        {
            var item = toBin[i];
            if (!Directory.Exists(item.Path)) { gone.Add(item); continue; } // it went with a folder around it
            if (await Rules() is not { } now) return Result(RemovalStop.StillInstalled);
            if (await Allowed(item, now) is null) { left.Add((item, KeptBecause.NotAllowed)); continue; }
            await steps.Recycle(item.Path);
            if (!Directory.Exists(item.Path)) { gone.Add(item); continue; }
            left.Add((item, KeptBecause.Failed));
            left.AddRange(toBin.Skip(i + 1).Concat(keys).Select(rest => (rest, KeptBecause.NotTried)));
            return Result(RemovalStop.BinFailed, item.Path);
        }

        var declined = false;
        foreach (var item in keys)
        {
            var key = item.Key!;
            if (await Rules() is not { } now) return Result(RemovalStop.StillInstalled);
            if (!steps.Registry.Exists(key)) { gone.Add(item); continue; }
            if (!now.Key(key)) { left.Add((item, KeptBecause.NotAllowed)); continue; }
            if (key.Root == RegRoot.User) steps.DeleteUserKey(key);
            // After one "no" the other keys that need administrator rights are not asked about.
            else if (declined || (declined = await steps.DeleteMachineKey(key) == ElevatedResult.Declined))
            {
                left.Add((item, KeptBecause.Declined));
                continue;
            }
            // What is really gone, whatever the step said.
            if (steps.Registry.Exists(key)) left.Add((item, KeptBecause.Failed));
            else gone.Add(item);
        }
        return Result();

        // Read afresh each time; null when the program is installed (again).
        Task<LeftoverRules?> Rules() => Task.Run(() =>
        {
            var programs = steps.Programs();
            return programs.Any(p => p.Key == removed.Key) ? null : new LeftoverRules(programs, steps.Roots, steps.Registry);
        });

        // The folder's facts when it may still go: the same real path, no link in it, everything readable.
        static Task<FolderFacts?> Allowed(Leftover item, LeftoverRules rules) => Task.Run(() =>
        {
            if (rules.Folder(item.Path) is not { } real || !real.Equals(item.Path, StringComparison.OrdinalIgnoreCase)) return null;
            var facts = LeftoverScan.Measure(real, CancellationToken.None);
            return facts.HasLink || facts.Unreadable ? null : facts;
        });
    }

    private static bool OpensInFull(IRegistry registry, RegKey key)
    {
        var pending = new Stack<RegKey>();
        pending.Push(key);
        while (pending.TryPop(out var current))
        {
            if (registry.OpenedSubKeys(current) is not { } names) return false;
            foreach (var name in names) pending.Push(current.Child(name));
        }
        return true;
    }

    internal static string BackupFolder => Path.Combine(DataFolder.Root, "uninstall-backups");

    // ---- The real steps ------------------------------------------------------------------------

    /// <summary>Saves a key with reg.exe (it only reads, so no administrator rights) and checks that the file holds it.</summary>
    internal static async Task<bool> Export(RegKey key, string file, Func<ProcessStartInfo, Task<int>> run)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe")) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { "export", key.ToString(), file, "/y", "/reg:64" }) info.ArgumentList.Add(argument);
            if (!ShortcutPolicy.Allowed(info.FileName) || await run(info) != 0) return false;
            var head = "[" + key.LongName + "]";
            using var reader = new StreamReader(file);
            if (reader.ReadLine()?.StartsWith("Windows Registry Editor", StringComparison.Ordinal) != true) return false;
            while (reader.ReadLine() is { } line)
                if (line.Equals(head, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or Win32Exception
            or InvalidOperationException or OperationCanceledException)
        {
            return false;
        }
    }

    internal static async Task<int> RunHidden(ProcessStartInfo info)
    {
        using var process = Process.Start(info) ?? throw new InvalidOperationException("The tool did not start.");
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try { await process.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) { process.Kill(); throw; }
        return process.ExitCode;
    }

    /// <summary>What the person's settings say about the Recycle Bin of a drive: switched off, and the most it holds.</summary>
    internal static (bool Off, long? Capacity) BinSettings(IRegistry registry, string volume)
    {
        const string explorer = @"Software\Microsoft\Windows\CurrentVersion\";
        var values = registry.Values(new RegKey(RegRoot.User, explorer + @"Explorer\BitBucket\Volume\" + volume));
        int? Number(IReadOnlyDictionary<string, object> from, string name) => from.TryGetValue(name, out var v) && v is int i ? i : null;
        var off = Number(values, "NukeOnDelete") == 1
            || new[] { new RegKey(RegRoot.User, explorer + @"Policies\Explorer"), new RegKey(RegRoot.Machine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer") }
                .Any(policy => Number(registry.Values(policy), "NoRecycleFiles") == 1);
        return (off, Number(values, "MaxCapacity") is { } megabytes and >= 0 ? megabytes * 1024L * 1024 : null);
    }

    internal static BinFate Fate(FolderFacts facts, bool hasBin, (bool Off, long? Capacity) settings) =>
        !hasBin || settings.Off ? BinFate.NoBin
        // The shell cannot bin a path of 260 or more, and nothing larger than the bin.
        : facts.LongestPath >= 260 || settings.Capacity is { } most && facts.Size > most ? BinFate.ForGood
        : BinFate.Bin;

    private static BinFate ThisDrivesFate(string path, FolderFacts facts, IRegistry registry)
    {
        var volume = new char[64];
        var settings = GetVolumeNameForVolumeMountPoint(Path.GetPathRoot(path) ?? "", volume, volume.Length)
            && new string(volume) is var name && name.IndexOf('{') is >= 0 and var open && name.IndexOf('}') is var close && close > open
            ? BinSettings(registry, name[open..(close + 1)])
            : (true, null); // a drive Windows cannot name has no bin to count on
        return Fate(facts, StorageScan.HasRecycleBin(path), settings);
    }

    /// <summary>The steps on this PC. <paramref name="recycle"/> and the questions are the window's.</summary>
    internal static RemovalSteps ThisPc(IRegistry registry, LeftoverRoots roots, Func<string, bool> askForGood, Func<string, Task> recycle,
        System.Windows.Window? owner) => new()
    {
        Programs = () => InstalledPrograms.Read(registry),
        Roots = roots,
        Registry = registry,
        BackupFolder = BackupFolder,
        Export = (key, file) => Export(key, file, RunHidden),
        Fate = (path, facts) => ThisDrivesFate(path, facts, registry),
        AskForGood = askForGood,
        Recycle = recycle,
        DeleteUserKey = key =>
        {
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key.Path, false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or InvalidOperationException or ArgumentException) { }
        },
        DeleteMachineKey = key => ElevatedTool.RunAsync("reg.exe", ["delete", key.ToString(), "/f", "/reg:64"], owner)
    };

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", CharSet = CharSet.Unicode)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mount, [Out] char[] volume, int length);
}
