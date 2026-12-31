using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Dockhaven.Services.Widgets;

/// <summary>One program's processor share and working set across its processes.</summary>
internal sealed record CpuUser(string Name, string? Path, double Percent, long WorkingSetBytes = 0);

internal static class CpuTop
{
    private static readonly CpuSampler Default = new();

    /// <summary>The busiest programs since the previous desktop-widget reading.</summary>
    public static IReadOnlyList<CpuUser> Sample(int count)
    {
#if DEBUG
        if (Promo.On) return Promo.CpuUsers().Take(count).ToList();
#endif
        return Default.Sample(count);
    }
}

/// <summary>Compares process readings across consecutive samples taken by one caller.</summary>
internal sealed class CpuSampler
{
    internal readonly record struct ProcessReading(int Id, string Name, TimeSpan? ProcessorTime, long WorkingSetBytes,
        DateTime? StartedAt = null);

    private Dictionary<int, ProcessReading> _previous = [];
    private readonly Dictionary<string, (string Name, string? Path)> Names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Name, string? Path)> NamesByProcess = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _previousAt;

    public DateTime? UpdatedAt { get; private set; }

    public IReadOnlyList<CpuUser> Sample(int count) =>
        Sample(count, DateTime.UtcNow, Environment.ProcessorCount, ReadProcesses(), Describe);

    internal IReadOnlyList<CpuUser> Sample(int count, DateTime now, int logicalProcessors,
        IEnumerable<ProcessReading> readings, Func<string, int, (string Name, string? Path)> describe)
    {
        var elapsed = (now - _previousAt).TotalMilliseconds;
        var first = _previousAt == default || elapsed <= 0 || elapsed > 30000;
        var current = new Dictionary<int, ProcessReading>();
        var totals = new Dictionary<string, (double Ms, int Pid)>(StringComparer.OrdinalIgnoreCase);
        var workingSets = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in readings)
        {
            var used = 0d;
            if (process.ProcessorTime is { } time)
            {
                current[process.Id] = process;
                if (!first && _previous.TryGetValue(process.Id, out var before) && before.ProcessorTime is { } previousTime)
                {
                    if (process.StartedAt is { } startedAt && before.StartedAt is { } priorStart && startedAt != priorStart)
                        continue;
                    used = (time - previousTime).TotalMilliseconds;
                    // A reused PID starts a new baseline and contributes no reading this time.
                    if (used < 0) continue;
                }
            }
            if (first) continue;

            workingSets[process.Name] = workingSets.GetValueOrDefault(process.Name) + process.WorkingSetBytes;
            if (used <= 0) continue;
            totals[process.Name] = totals.TryGetValue(process.Name, out var sum)
                ? (sum.Ms + used, sum.Pid) : (used, process.Id);
        }

        _previous = current;
        _previousAt = now;
        UpdatedAt = first ? null : now;
        return totals
            .OrderByDescending(t => t.Value.Ms)
            .Take(count)
            .Select(t =>
            {
                var (name, path) = describe(t.Key, t.Value.Pid);
                return new CpuUser(name, path, Share(t.Value.Ms, elapsed, logicalProcessors), workingSets[t.Key]);
            })
            .ToList();
    }

    /// <summary>The program holding the most memory, over all its processes.</summary>
    internal CpuUser? Largest() => Largest(ReadProcesses(), Describe);

    internal static CpuUser? Largest(IEnumerable<ProcessReading> readings, Func<string, int, (string Name, string? Path)> describe)
    {
        var most = readings.Where(process => !process.Name.Equals("Memory Compression", StringComparison.OrdinalIgnoreCase)) // not a program
            .GroupBy(process => process.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => (group.Key, Pid: group.First().Id, Bytes: group.Sum(process => process.WorkingSetBytes)))
            .OrderByDescending(program => program.Bytes).FirstOrDefault();
        if (most.Key is null) return null;
        var (name, path) = describe(most.Key, most.Pid);
        return new CpuUser(name, path, 0, most.Bytes);
    }

    /// <summary>The readable name of a running process, or null when it has ended.</summary>
    internal string? NameOf(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return Describe(process.ProcessName, pid).Name;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }

    internal static double Share(double processorMs, double elapsedMs, int logicalProcessors) =>
        elapsedMs > 0 && logicalProcessors > 0
            ? Math.Clamp(processorMs / (elapsedMs * logicalProcessors) * 100, 0, 100)
            : 0;

    private static IEnumerable<ProcessReading> ReadProcesses()
    {
        foreach (var process in Process.GetProcesses())
        {
            ProcessReading reading;
            using (process)
            {
                if (process.Id is 0 or 4) continue; // idle and the kernel
                string name;
                try { name = process.ProcessName; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { continue; }

                TimeSpan? time = null;
                try { time = process.TotalProcessorTime; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }

                DateTime? startedAt = null;
                try { startedAt = process.StartTime; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }

                var workingSet = 0L;
                try { workingSet = process.WorkingSet64; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }

                reading = new ProcessReading(process.Id, name, time, workingSet, startedAt);
            }
            yield return reading;
        }
    }

    /// <summary>A readable name ("Google Chrome" rather than "chrome") and the program file for its icon.</summary>
    private (string Name, string? Path) Describe(string processName, int pid)
    {
        // Two programs can share an image name ("Update", "python"), so the cache is keyed by the full path.
        var path = ImagePath(pid);
        // A process whose path cannot be read (it just exited) falls back to the last description for that name.
        var key = path ?? "name:" + processName;
        if (Names.TryGetValue(key, out var known) || (path is null && NamesByProcess.TryGetValue(processName, out known))) return known;
        var name = processName;
        if (path is not null)
        {
            try
            {
                var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
                if (!string.IsNullOrEmpty(description) && description.Length <= 40) name = description;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        if (name == processName && name.Length > 0) name = char.ToUpperInvariant(name[0]) + name[1..];
        return NamesByProcess[processName] = Names[key] = (name, path);
    }

    private static string? ImagePath(int pid)
    {
        const uint QueryLimitedInformation = 0x1000;
        var handle = OpenProcess(QueryLimitedInformation, false, pid);
        if (handle == 0) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
