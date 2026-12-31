using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class SystemMetricsTests
{
    private readonly FakeSource _source = new();
    private int _opened;
    private bool _paused;

    private SystemMetrics Metrics(Action<Action>? post = null) =>
        new(() => { _opened++; return _source; }, post ?? (run => run()), () => _paused, Timeout.InfiniteTimeSpan);

    // ---- One sampler -------------------------------------------------------------------------

    [Fact]
    public void NobodyLookingMeansNoSourceAndNoReading()
    {
        var metrics = Metrics();
        metrics.Tick();
        Assert.False(metrics.Running);
        Assert.Equal(0, _opened);
    }

    [Fact]
    public void TheFirstWatcherOpensTheSourceAndTheLastOneClosesIt()
    {
        var metrics = Metrics();
        var seen = 0;
        var first = metrics.Watch(_ => seen++);
        var second = metrics.Watch(_ => seen++);
        metrics.Tick();
        metrics.Tick();
        Assert.Equal((1, 2, 4), (_opened, _source.Reads, seen));
        first.Dispose();
        first.Dispose(); // twice is once
        Assert.True(metrics.Running);
        Assert.Equal(0, _source.Disposed);
        second.Dispose();
        Assert.False(metrics.Running);
        Assert.Equal(1, _source.Disposed);
        metrics.Tick();
        Assert.Equal(2, _source.Reads);
    }

    [Fact]
    public void OnlyWhatSomebodyAsksForIsRead()
    {
        var metrics = Metrics();
        using var basic = metrics.Watch(_ => { });
        var more = metrics.Watch(_ => { });
        more.Parts = MetricParts.Gpu | MetricParts.Disk;
        metrics.Tick();
        Assert.Equal(MetricParts.Gpu | MetricParts.Disk, _source.Asked);
        more.Dispose();
        metrics.Tick();
        Assert.Equal(MetricParts.Basic, _source.Asked);
    }

    [Fact]
    public void ALockedSessionAndARestingWatcherTakeNoReading()
    {
        var metrics = Metrics();
        var resting = true;
        var seen = 0;
        using var watch = metrics.Watch(_ => seen++, () => resting);
        watch.Parts = MetricParts.Gpu;
        metrics.Tick();
        Assert.Equal(0, _source.Reads);
        using var other = metrics.Watch(_ => { });
        metrics.Tick();
        Assert.Equal((1, MetricParts.Basic, 0), (_source.Reads, _source.Asked, seen));
        resting = false;
        _paused = true;
        metrics.Tick();
        Assert.Equal(1, _source.Reads);
    }

    [Fact]
    public void ABrokenWatcherDoesNotStopTheOthers()
    {
        var metrics = Metrics();
        var seen = 0;
        using var broken = metrics.Watch(_ => throw new InvalidOperationException());
        using var fine = metrics.Watch(_ => seen++);
        metrics.Tick();
        Assert.Equal(1, seen);
    }

    [Fact]
    public void AWatcherThatLeftDoesNotHearAReadingStillOnItsWay()
    {
        var queued = new List<Action>();
        var metrics = Metrics(queued.Add);
        var seen = 0;
        var watch = metrics.Watch(_ => seen++);
        metrics.Tick();
        watch.Dispose();
        Assert.Single(queued)();
        Assert.Equal(0, seen);
    }

    [Fact]
    public void ALockedSessionOrADarkDisplayStopsTheTimerAndClosesTheSource()
    {
        var metrics = Metrics();
        using var watch = metrics.Watch(_ => { });
        metrics.Tick();
        Assert.True(metrics.Ticking);
        _paused = true;
        metrics.PauseChanged();
        Assert.Equal((false, 1, true), (metrics.Ticking, _source.Disposed, metrics.Running));
        using var late = metrics.Watch(_ => { }); // opened while locked: still no timer
        Assert.False(metrics.Ticking);
        _paused = false;
        metrics.PauseChanged();
        Assert.True(metrics.Ticking);
        metrics.Tick();
        Assert.Equal(2, _opened);
    }

    [Fact]
    public void WhenEveryWatcherRestsTheSourceIsClosed()
    {
        var metrics = Metrics();
        var fullScreen = false;
        using var watch = metrics.Watch(_ => { }, () => fullScreen);
        metrics.Tick();
        fullScreen = true;
        metrics.Tick();
        Assert.Equal((1, 1), (_source.Reads, _source.Disposed));
        fullScreen = false;
        metrics.Tick();
        Assert.Equal((2, 2), (_source.Reads, _opened));
    }

    [Fact]
    public void ACardThatStopsAnsweringIsAskedAgainAfterAMinute()
    {
        (string, double, double)? answer = ("card", 1, 2);
        var asked = 0;
        long now = 0;
        var card = new CardRetry(() => { asked++; return answer; }, () => now);
        Assert.NotNull(card.Read());
        answer = null; // a driver update
        Assert.Null(card.Read());
        now = 59_000;
        answer = ("card", 1, 2);
        Assert.Null(card.Read());
        Assert.Equal(2, asked);
        now = 60_000;
        Assert.NotNull(card.Read());
    }

    [Fact]
    public void ACardThatWasNeverThereIsAskedOnce()
    {
        var asked = 0;
        long now = 0;
        var card = new CardRetry(() => { asked++; return null; }, () => now);
        Assert.Null(card.Read());
        now = 600_000;
        Assert.Null(card.Read());
        Assert.Equal(1, asked);
    }

    [Fact]
    public void TheDriverLibraryIsClosedWithTheSourceAndAfterTheSettingsQuestion()
    {
        NvidiaMemory.Close();
        _ = NvidiaMemory.HasTemperature();
        Assert.False(NvidiaMemory.IsOpen);
        var source = new WindowsSystemSource();
        var card = source.Read(MetricParts.Card).Card;
        Assert.Equal(card is not null, NvidiaMemory.IsOpen);
        _ = NvidiaMemory.HasTemperature(); // asked while the sampler reads: the library stays
        Assert.Equal(card is not null, NvidiaMemory.IsOpen);
        source.Dispose();
        Assert.False(NvidiaMemory.IsOpen);
    }

    [Fact]
    public void MoreThanOneGraphicsChipIsTold()
    {
        var other = ("pid_1_luid_0x00000000_0x0000AAAA_phys_0_eng_0_engtype_3D", 0d);
        Assert.False(MetricMath.SeveralChips([Engine(1, 0, 5), Engine(2, 1, 0)]));
        Assert.True(MetricMath.SeveralChips([Engine(1, 0, 5), other]));
        Assert.False(MetricMath.SeveralChips([]));
    }

    // ---- Counters ----------------------------------------------------------------------------

    [Theory]
    [InlineData(100UL, 200UL, 150UL, 300UL, 50d)]
    [InlineData(100UL, 200UL, 200UL, 300UL, 0d)]
    [InlineData(0UL, 0UL, 150UL, 300UL, null)]     // nothing to compare with yet
    [InlineData(100UL, 300UL, 150UL, 200UL, null)] // the counter started again
    [InlineData(100UL, 200UL, 50UL, 300UL, null)]
    [InlineData(100UL, 200UL, 300UL, 300UL, null)] // more idle time than time passed
    public void ProcessorLoadComesFromTwoReadings(ulong idle0, ulong total0, ulong idle1, ulong total1, double? expected) =>
        Assert.Equal(expected, MetricMath.CpuLoad(idle0, total0, idle1, total1));

    [Fact]
    public void NetworkSpeedComparesEveryAdapterWithItself()
    {
        var before = new Dictionary<string, (long Down, long Up)> { ["wifi"] = (1000, 500), ["lan"] = (5000, 5000) };
        // "vpn" is new with a large total, and "lan" started again: neither may make a spike.
        var now = new Dictionary<string, (long Down, long Up)> { ["wifi"] = (5000, 1500), ["lan"] = (10, 10), ["vpn"] = (9_000_000_000, 9_000_000_000) };
        Assert.Equal((2000d, 500d), MetricMath.Network(before, now, 2));
        Assert.Equal((null, null), MetricMath.Network([], now, 2));
        Assert.Equal((null, null), MetricMath.Network(before, now, 0));
        Assert.Equal((null, null), MetricMath.Network(before, new() { ["lan"] = (10, 10) }, 2));
    }

    private static (string, double) Engine(int pid, int engine, double value) =>
        ($"pid_{pid}_luid_0x00000000_0x0000D1B3_phys_0_eng_{engine}_engtype_3D", value);

    [Fact]
    public void GraphicsLoadIsTheBusiestEngineAndNamesItsProcess() =>
        Assert.Equal((55d, 20), MetricMath.GpuLoad([Engine(10, 0, 20), Engine(20, 0, 35), Engine(10, 1, 40), Engine(30, 2, 0)]));

    [Fact]
    public void GraphicsValuesThatMakeNoSenseAreLeftOut()
    {
        Assert.Equal((30d, 5), MetricMath.GpuLoad([Engine(5, 0, 30), Engine(6, 0, -4), Engine(7, 0, 9000), Engine(8, 0, double.NaN)]));
        Assert.Equal((100d, 1), MetricMath.GpuLoad([Engine(1, 0, 70), Engine(2, 0, 60)]));
        Assert.Equal((0d, 0), MetricMath.GpuLoad([Engine(1, 0, 0)]));
        Assert.Equal((null, 0), MetricMath.GpuLoad([]));
        Assert.Equal((null, 0), MetricMath.GpuLoad([Engine(1, 0, -1)]));
    }

    [Fact]
    public void DiskActivityIsTheBusiestDisk()
    {
        Assert.Equal(40d, MetricMath.DiskActivity([("0 C:", 60), ("1 D:", 95), ("_Total", 10)]));
        Assert.Equal(0d, MetricMath.DiskActivity([("0 C:", 100.4)]));
        Assert.Null(MetricMath.DiskActivity([("_Total", 10)]));
        Assert.Null(MetricMath.DiskActivity([("0 C:", -3), ("1 D:", 500)]));
        Assert.Null(MetricMath.DiskActivity([]));
    }

    // ---- This PC -----------------------------------------------------------------------------

    /// <summary>Real counters, read only: whatever this PC has, a value is in range or absent.</summary>
    [Fact]
    public void TheRealCountersGiveValuesInRangeOrNone()
    {
        using var source = new WindowsSystemSource();
        var first = source.Read(MetricParts.All);
        Assert.Null(first.Cpu);
        Thread.Sleep(1100);
        var second = source.Read(MetricParts.All);
        Assert.InRange(second.Cpu!.Value, 0, 100);
        // Listing the adapters is the one slow call: nobody who does not ask for the network pays it.
        using var cheap = new WindowsSystemSource();
        cheap.Read(MetricParts.Basic);
        Assert.Null(cheap.Read(MetricParts.Basic).Down);
        Assert.InRange(second.Ram!.Value, 1, 100);
        foreach (var value in new[] { second.Gpu, second.Disk }) if (value is { } percent) Assert.InRange(percent, 0, 100);
        if (second.Temperature is { } degrees) Assert.InRange(degrees, 1, 150);
    }
}
