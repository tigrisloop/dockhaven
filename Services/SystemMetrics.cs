using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;

namespace Dockhaven.Services;

/// <summary>What somebody wants read besides processor and memory, which cost next to nothing and are always read.</summary>
[Flags] internal enum MetricParts { Basic = 0, Gpu = 1, Disk = 2, Card = 4, Network = 8, All = Gpu | Disk | Card | Network }

/// <summary>One reading. A value that could not be read is null, never a made-up number.</summary>
internal sealed record SystemReading
{
    /// <summary>Percent, like <see cref="Ram"/>, <see cref="Gpu"/> and <see cref="Disk"/>.</summary>
    public double? Cpu { get; init; }
    public double? Ram { get; init; }
    public ulong RamUsed { get; init; }
    public ulong RamTotal { get; init; }
    /// <summary>Bytes a second.</summary>
    public double? Down { get; init; }
    public double? Up { get; init; }
    public double? Gpu { get; init; }
    /// <summary>The process that uses the graphics chip most; 0 = none.</summary>
    public int GpuProcess { get; init; }
    /// <summary>The counters show more than one graphics chip, so <see cref="GpuProcess"/> may not be the NVIDIA card's.</summary>
    public bool SeveralChips { get; init; }
    public double? Disk { get; init; }
    /// <summary>The first NVIDIA card and its video memory.</summary>
    public (string Name, double UsedMb, double TotalMb)? Card { get; init; }
    /// <summary>°C, of the NVIDIA card: the one temperature Windows PCs give without administrator rights or a driver.</summary>
    public double? Temperature { get; init; }
}

internal interface ISystemSource : IDisposable { SystemReading Read(MetricParts parts); }

/// <summary>Somebody who looks. Dispose it to stop looking.</summary>
internal sealed class MetricsWatch(SystemMetrics owner, Action<SystemReading> seen, Func<bool>? resting) : IDisposable
{
    public MetricParts Parts { get; set; }
    internal Action<SystemReading> Seen { get; } = seen;
    internal bool Resting => resting?.Invoke() == true;
    internal bool Gone { get; private set; }

    public void Dispose()
    {
        if (Gone) return;
        Gone = true;
        owner.Leave(this);
    }
}

/// <summary>
/// The one sampler of the PC's load, shared by the dock widget, the desktop widgets, the island graph and the alerts. It reads
/// every two seconds on a pool thread, only while somebody watches. With the last watcher gone, the session locked or the display
/// off, its timer and its source are gone too. While every watcher rests (a full-screen app) the source is closed; the timer
/// stays, to see the rest end.
/// </summary>
internal sealed class SystemMetrics(Func<ISystemSource> open, Action<Action> post, Func<bool> paused, TimeSpan every)
{
    internal static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    internal static SystemMetrics Shared { get; } = new(() => new WindowsSystemSource(),
        run => Application.Current?.Dispatcher.BeginInvoke(run), () => SessionPause.Paused, Every);

    private readonly object _gate = new();
    private readonly List<MetricsWatch> _watches = [];
    private Timer? _timer;
    private ISystemSource? _source;
    private bool _reading, _failed;

    internal bool Running { get { lock (_gate) return _watches.Count > 0; } }

    /// <summary><paramref name="seen"/> gets every reading through the given dispatcher. While <paramref name="resting"/> says so, this watcher counts as not looking.</summary>
    internal MetricsWatch Watch(Action<SystemReading> seen, Func<bool>? resting = null)
    {
        var watch = new MetricsWatch(this, seen, resting);
        lock (_gate)
        {
            _watches.Add(watch);
            if (_watches.Count == 1) SessionPause.Changed += PauseChanged;
            if (!paused()) Start();
        }
        return watch;
    }

    internal void Leave(MetricsWatch watch)
    {
        ISystemSource? done = null;
        lock (_gate)
        {
            _watches.Remove(watch);
            if (_watches.Count > 0) return;
            SessionPause.Changed -= PauseChanged;
            done = Stop();
        }
        done?.Dispose();
    }

    internal bool Ticking { get { lock (_gate) return _timer is not null; } }

    /// <summary>The session was locked or unlocked, or the display went off or on. Raised on a pool thread.</summary>
    internal void PauseChanged()
    {
        ISystemSource? done = null;
        lock (_gate)
        {
            if (_watches.Count == 0) return;
            if (paused()) done = Stop();
            else Start();
        }
        done?.Dispose();
    }

    // Both under the gate.
    private void Start() => _timer ??= new Timer(_ => Tick(), null, every == Timeout.InfiniteTimeSpan ? every : TimeSpan.Zero, every);

    /// <summary>Ends the timer and hands back the source to close; a running read closes its own.</summary>
    private ISystemSource? Stop()
    {
        _timer?.Dispose();
        _timer = null;
        if (_reading) return null;
        var source = _source;
        _source = null;
        return source;
    }

    /// <summary>One reading. The timer calls it; a test calls it itself.</summary>
    internal void Tick()
    {
        MetricsWatch[] looking;
        MetricParts parts = MetricParts.Basic;
        lock (_gate)
        {
            if (_reading || _watches.Count == 0) return; // a slow read is not started twice
            looking = [.. _watches];
            _reading = true;
        }
        SystemReading? reading = null;
        try
        {
            looking = paused() ? [] : [.. looking.Where(watch => !watch.Resting)];
            if (looking.Length > 0)
            {
                foreach (var watch in looking) parts |= watch.Parts;
                reading = (_source ??= open()).Read(parts);
            }
        }
        catch (Exception ex) // a counter or a driver library that fails must not end the process from a pool thread
        {
            if (!_failed) AppLog.Write("System monitor could not read: " + ex.GetType().Name);
            _failed = true;
        }
        finally
        {
            ISystemSource? done = null;
            lock (_gate)
            {
                _reading = false;
                if (looking.Length == 0 || _watches.Count == 0 || paused()) (done, _source) = (_source, null);
            }
            done?.Dispose();
        }
        if (reading is null) return;
        post(() =>
        {
            foreach (var watch in looking)
            {
                if (watch.Gone) continue;
                try { watch.Seen(reading); }
                catch (Exception ex) { AppLog.Write("System monitor view failed: " + ex.GetType().Name); }
            }
        });
    }
}

/// <summary>The sums behind the readings, apart so they can be tested.</summary>
internal static class MetricMath
{
    /// <summary>From two answers of GetSystemTimes (total = kernel, which includes idle, plus user). Null when the counter started again.</summary>
    public static double? CpuLoad(ulong idle0, ulong total0, ulong idle1, ulong total1) =>
        total0 == 0 || total1 <= total0 || idle1 < idle0 || idle1 - idle0 > total1 - total0
            ? null
            : (1 - (double)(idle1 - idle0) / (total1 - total0)) * 100;

    /// <summary>
    /// Bytes a second, summed over the adapters that were there both times and did not start again: a new adapter's running total
    /// would otherwise look like one huge download.
    /// </summary>
    public static (double? Down, double? Up) Network(Dictionary<string, (long Down, long Up)> before,
        Dictionary<string, (long Down, long Up)> now, double seconds)
    {
        long down = 0, up = 0;
        var compared = 0;
        foreach (var (id, total) in now)
        {
            if (!before.TryGetValue(id, out var old) || total.Down < old.Down || total.Up < old.Up) continue;
            down += total.Down - old.Down;
            up += total.Up - old.Up;
            compared++;
        }
        return compared == 0 || seconds <= 0 ? (null, null) : (down / seconds, up / seconds);
    }

    private static bool Percentage(double value) => value is >= 0 and <= 101; // false for NaN too

    /// <summary>
    /// The load of the busiest graphics engine, as Task Manager shows it, and the process that does most of it. The counter has one
    /// instance for every process on every engine: "pid_12_luid_..._phys_0_eng_0_engtype_3D".
    /// </summary>
    public static (double? Load, int Process) GpuLoad(IReadOnlyList<(string Instance, double Value)> items)
    {
        var engines = new Dictionary<string, (double Sum, double Most, int Process)>(StringComparer.Ordinal);
        foreach (var (instance, value) in items)
        {
            var at = instance.IndexOf("_luid_", StringComparison.Ordinal);
            if (at < 0 || !Percentage(value) || !instance.StartsWith("pid_", StringComparison.Ordinal)
                || !int.TryParse(instance.AsSpan(4, at - 4), out var process)) continue;
            var key = instance[at..];
            var engine = engines.GetValueOrDefault(key);
            if (value > engine.Most) (engine.Most, engine.Process) = (value, process);
            engine.Sum += value;
            engines[key] = engine;
        }
        if (engines.Count == 0) return (null, 0);
        var busiest = engines.Values.MaxBy(engine => engine.Sum);
        return (Math.Min(100, busiest.Sum), busiest.Process);
    }

    /// <summary>Whether the engines belong to more than one chip: the "luid_..." part of the instance names.</summary>
    public static bool SeveralChips(IReadOnlyList<(string Instance, double Value)> items) => items
        .Select(item =>
        {
            int from = item.Instance.IndexOf("_luid_", StringComparison.Ordinal), to = item.Instance.IndexOf("_phys_", StringComparison.Ordinal);
            return from >= 0 && to > from ? item.Instance[from..to] : null;
        })
        .Where(chip => chip is not null).Distinct().Count() > 1;

    /// <summary>The busiest disk's share of time at work, from each disk's "% Idle Time".</summary>
    public static double? DiskActivity(IReadOnlyList<(string Instance, double Value)> idle)
    {
        double? busiest = null;
        foreach (var (instance, value) in idle)
            if (instance != "_Total" && Percentage(value))
                busiest = Math.Max(busiest ?? 0, 100 - Math.Min(100, value));
        return busiest;
    }
}

/// <summary>
/// Asks for the NVIDIA card. One that was never there is not asked again; one that stopped answering (a driver update, a reset)
/// is asked again after a minute.
/// </summary>
internal sealed class CardRetry(Func<(string, double, double)?> read, Func<long> clock)
{
    private bool _found, _none;
    private long _after;

    public (string Name, double UsedMb, double TotalMb)? Read()
    {
        if (_none || clock() < _after) return null;
        var card = read();
        if (card is not null) _found = true;
        else if (_found) _after = clock() + 60_000;
        else _none = true;
        return card;
    }
}

/// <summary>
/// The readings of this PC: GetSystemTimes, GlobalMemoryStatusEx and the adapters' totals as the widgets always did, performance
/// counters by their English names for the graphics chip (any maker) and the disks, and NVIDIA's own library for the card.
/// Used by one thread at a time.
/// </summary>
internal sealed class WindowsSystemSource : ISystemSource
{
    private static readonly CardRetry Card = new(NvidiaMemory.Read, () => Environment.TickCount64);
    private ulong _idle, _total;
    private Dictionary<string, (long Down, long Up)> _adapters = [];
    private long _adaptersAt;
    private Counter? _gpu, _disk;

    public SystemReading Read(MetricParts parts)
    {
        var reading = new SystemReading();

        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            reading = reading with { Cpu = MetricMath.CpuLoad(_idle, _total, idle, kernel + user) };
            (_idle, _total) = (idle, kernel + user);
        }

        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (GlobalMemoryStatusEx(ref memory))
            reading = reading with { Ram = memory.MemoryLoad, RamTotal = memory.TotalPhys, RamUsed = memory.TotalPhys - memory.AvailPhys };

        if (!parts.HasFlag(MetricParts.Network)) _adapters = [];
        else if (Adapters() is { } adapters)
        {
            var now = Environment.TickCount64;
            var (down, up) = MetricMath.Network(_adapters, adapters, (now - _adaptersAt) / 1000d);
            reading = reading with { Down = down, Up = up };
            (_adapters, _adaptersAt) = (adapters, now);
        }

        // A counter nobody asks for is closed: it costs nothing until it is asked for again.
        if (parts.HasFlag(MetricParts.Gpu))
        {
            var engines = (_gpu ??= new Counter(@"\GPU Engine(*)\Utilization Percentage")).Read();
            var (load, process) = MetricMath.GpuLoad(engines);
            reading = reading with { Gpu = load, GpuProcess = process, SeveralChips = MetricMath.SeveralChips(engines) };
        }
        else { _gpu?.Dispose(); _gpu = null; }

        if (parts.HasFlag(MetricParts.Disk))
            reading = reading with { Disk = MetricMath.DiskActivity((_disk ??= new Counter(@"\PhysicalDisk(*)\% Idle Time")).Read()) };
        else { _disk?.Dispose(); _disk = null; }

        if (parts.HasFlag(MetricParts.Card))
        {
            var card = Card.Read();
            reading = reading with { Card = card, Temperature = card is null ? null : NvidiaMemory.Temperature() };
        }
        return reading;
    }

    public void Dispose()
    {
        _gpu?.Dispose();
        _disk?.Dispose();
        NvidiaMemory.Close();
    }

    private static Dictionary<string, (long, long)>? Adapters()
    {
        var totals = new Dictionary<string, (long, long)>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                try
                {
                    var stats = nic.GetIPStatistics();
                    totals[nic.Id] = (stats.BytesReceived, stats.BytesSent);
                }
                catch (NetworkInformationException) { } // this adapter went away just now
            }
        }
        catch (NetworkInformationException) { return null; }
        return totals;
    }

    /// <summary>One wildcard performance counter. A rate needs two collections, so the first answer is empty.</summary>
    private sealed class Counter : IDisposable
    {
        private const uint MoreData = 0x800007D2, AsDouble = 0x00000200;
        private nint _query;
        private readonly nint _counter;

        public Counter(string englishPath)
        {
            if (PdhOpenQueryW(null, 0, out _query) != 0) { _query = 0; return; }
            if (PdhAddEnglishCounterW(_query, englishPath, 0, out _counter) != 0) Dispose(); // this PC has no such counter
        }

        public IReadOnlyList<(string Instance, double Value)> Read()
        {
            if (_query == 0 || PdhCollectQueryData(_query) != 0) return [];
            uint size = 0;
            if (PdhGetFormattedCounterArrayW(_counter, AsDouble, ref size, out _, 0) != MoreData || size == 0) return [];
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(_counter, AsDouble, ref size, out var count, buffer) != 0) return [];
                var items = new List<(string, double)>((int)count);
                var step = Marshal.SizeOf<Item>();
                for (var i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<Item>(buffer + i * step);
                    // 0 = valid, 1 = new data; anything else (a counter that reset, a process that ended) has no value.
                    if (item.Status <= 1 && Marshal.PtrToStringUni(item.Name) is { } name) items.Add((name, item.Value));
                }
                return items;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        public void Dispose()
        {
            if (_query != 0) _ = PdhCloseQuery(_query);
            _query = 0;
        }

        /// <summary>PDH_FMT_COUNTERVALUE_ITEM_W with a double value.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Item
        {
            public nint Name;
            public FormattedValue Formatted;
            public readonly uint Status => Formatted.Status;
            public readonly double Value => Formatted.Value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FormattedValue
        {
            public uint Status;
            public double Value;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint PdhOpenQueryW(string? source, nint userData, out nint query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint PdhAddEnglishCounterW(nint query, string path, nint userData, out nint counter);
        [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint PdhCollectQueryData(nint query);
        [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bufferSize, out uint itemCount, nint buffer);
        [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint PdhCloseQuery(nint query);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idleTime, out ulong kernelTime, out ulong userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);
}
