using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class SystemAlertsTests
{
    private static readonly SystemMonitorSettings Alerts = new() { CpuAlert = 90, MemoryAlert = 80, GpuAlert = 90, TemperatureAlert = 80 };

    private static SystemReading Cpu(double? percent) => new() { Cpu = percent };

    /// <summary>Feeds one reading every two seconds from <paramref name="from"/> to <paramref name="to"/> seconds; returns when something fired.</summary>
    private static List<int> Feed(SystemAlertRules rules, SystemReading reading, int from, int to, SystemMonitorSettings? settings = null, bool quiet = false)
    {
        var fired = new List<int>();
        for (var second = from; second <= to; second += 2)
            if (rules.Check(reading, settings ?? Alerts, TimeSpan.FromSeconds(second), quiet).Count > 0) fired.Add(second);
        return fired;
    }

    [Fact]
    public void NothingFiresWhileTheAlertsAreOff() =>
        Assert.Empty(Feed(new SystemAlertRules(), new() { Cpu = 100, Ram = 100, Gpu = 100, Temperature = 100 }, 0, 600, new SystemMonitorSettings()));

    [Fact]
    public void ALevelHasToBeHeldForAMinute()
    {
        var rules = new SystemAlertRules();
        Assert.Empty(Feed(rules, Cpu(95), 0, 58));
        var due = rules.Check(Cpu(95), Alerts, TimeSpan.FromSeconds(60), quiet: false);
        Assert.Equal((AlertKind.Cpu, 95d), Assert.Single(due));
    }

    [Fact]
    public void TheLevelItselfCounts() => Assert.Equal([60], Feed(new SystemAlertRules(), Cpu(90), 0, 60));

    [Theory]
    [InlineData(10d)]   // it dropped
    [InlineData(null)]  // the counter gave no value
    public void ADipOrAMissingValueStartsOver(double? between)
    {
        var rules = new SystemAlertRules();
        Assert.Empty(Feed(rules, Cpu(95), 0, 40));
        Assert.Empty(Feed(rules, Cpu(between), 42, 42));
        Assert.Equal([104], Feed(rules, Cpu(95), 44, 104));
    }

    [Fact]
    public void AGapInTheReadingsStartsOver()
    {
        var rules = new SystemAlertRules();
        Assert.Empty(Feed(rules, Cpu(95), 0, 40));
        // The PC slept or the sampler rested: what happened in between is not known.
        Assert.Equal([160], Feed(rules, Cpu(95), 100, 160));
    }

    [Fact]
    public void ItRepeatsOnlyAfterThePause()
    {
        var rules = new SystemAlertRules();
        Assert.Equal([60, 960, 1860], Feed(rules, Cpu(95), 0, 1900));
    }

    [Fact]
    public void ADipDoesNotShortenThePause()
    {
        var rules = new SystemAlertRules();
        Assert.Equal([60], Feed(rules, Cpu(95), 0, 100));
        Feed(rules, Cpu(10), 102, 102);
        Assert.Equal([960], Feed(rules, Cpu(95), 104, 980));
    }

    [Fact]
    public void QuietModeHoldsAnAlertBackWithoutUsingItUp()
    {
        var rules = new SystemAlertRules();
        Assert.Empty(Feed(rules, Cpu(95), 0, 300, quiet: true));
        Assert.Equal([302], Feed(rules, Cpu(95), 302, 320));
    }

    [Fact]
    public void EveryKindIsItsOwnAlert()
    {
        var rules = new SystemAlertRules();
        var all = new SystemReading { Cpu = 99, Ram = 85, Gpu = 99, Temperature = 83 };
        Assert.Empty(Feed(rules, all, 0, 58));
        Assert.Equal([(AlertKind.Cpu, 99d), (AlertKind.Memory, 85d), (AlertKind.Gpu, 99d), (AlertKind.Temperature, 83d)],
            rules.Check(all, Alerts, TimeSpan.FromSeconds(60), quiet: false));
    }

    [Fact]
    public void SwitchingAnAlertOffForgetsIt()
    {
        var rules = new SystemAlertRules();
        Assert.Equal([60], Feed(rules, Cpu(95), 0, 62));
        Feed(rules, Cpu(95), 64, 64, new SystemMonitorSettings());
        Assert.Equal([126], Feed(rules, Cpu(95), 66, 130));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(10, 50)]
    [InlineData(90, 90)]
    [InlineData(400, 100)]
    public void APercentFromAFileIsPutIntoRange(int saved, int kept)
    {
        var clean = new SystemMonitorSettings { CpuAlert = saved, MemoryAlert = saved, GpuAlert = saved }.Clean();
        Assert.Equal((kept, kept, kept), (clean.CpuAlert, clean.MemoryAlert, clean.GpuAlert));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(10, 50)]
    [InlineData(85, 85)]
    [InlineData(999, 110)]
    public void ATemperatureFromAFileIsPutIntoRange(int saved, int kept) =>
        Assert.Equal(kept, new SystemMonitorSettings { TemperatureAlert = saved }.Clean().TemperatureAlert);

    [Fact]
    public void TheSettingsAreSavedAndReadBack()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-monitor-");
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            Assert.Null(new ApplicationPreferences(new DockSettingsStore(path)).Current.SystemMonitor?.CpuAlert);
            var saved = new SystemMonitorSettings { IslandGraph = true, CpuAlert = 90, TemperatureAlert = 80 };
            var preferences = new ApplicationPreferences(new DockSettingsStore(path));
            Assert.Null(preferences.Save(preferences.Current with { SystemMonitor = saved }));
            Assert.Equal(saved, new ApplicationPreferences(new DockSettingsStore(path)).Current.SystemMonitor);
        }
        finally { folder.Delete(true); }
    }

    // ---- The watcher -------------------------------------------------------------------------

    private sealed class Rig : IDisposable
    {
        private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-alerts-");
        public readonly FakeSource Source = new();
        public readonly SystemMetrics Metrics;
        public readonly ApplicationPreferences Preferences;
        public readonly List<string> Shown = [];
        public readonly List<AlertKind> Blamed = [];
        public TimeSpan Now;
        public bool Quiet, FullScreen;
        public SystemAlertWatcher Watcher;

        public Rig()
        {
            Metrics = new(() => Source, run => run(), () => false, Timeout.InfiniteTimeSpan);
            Preferences = new(new DockSettingsStore(Path.Combine(_folder.FullName, "settings.json")));
            Watcher = new(Preferences, Metrics, () => Now, () => Quiet, () => FullScreen,
                (kind, _) => { Blamed.Add(kind); return Task.FromResult<string?>("Browser"); },
                due => Shown.Add(string.Join(" + ", due.Select(alert => $"{alert.Kind} {alert.Value} {alert.App}"))));
        }

        public void Set(SystemMonitorSettings settings) => Preferences.Save(Preferences.Current with { SystemMonitor = settings });

        public void Run(int seconds)
        {
            for (var second = 0; second <= seconds; second += 2, Now += TimeSpan.FromSeconds(2)) Metrics.Tick();
        }

        public void Dispose()
        {
            Watcher.Dispose();
            _folder.Delete(true);
        }
    }

    [Fact]
    public void WithoutAnAlertNothingIsSampled()
    {
        using var rig = new Rig();
        Assert.False(rig.Metrics.Running);
        rig.Set(new SystemMonitorSettings { IslandGraph = true });
        Assert.False(rig.Metrics.Running);
        rig.Set(new SystemMonitorSettings { CpuAlert = 90 });
        Assert.True(rig.Metrics.Running);
        rig.Set(new SystemMonitorSettings());
        Assert.False(rig.Metrics.Running);
        rig.Set(new SystemMonitorSettings { MemoryAlert = 90 });
        rig.Watcher.Dispose();
        Assert.False(rig.Metrics.Running);
    }

    [Fact]
    public void AnAlertNamesTheAppToBlame()
    {
        using var rig = new Rig();
        rig.Set(new SystemMonitorSettings { CpuAlert = 90 });
        rig.Source.Next = Cpu(97);
        rig.Run(70);
        Assert.Equal(["Cpu 97 Browser"], rig.Shown);
        Assert.Equal([AlertKind.Cpu], rig.Blamed);
    }

    [Theory]
    [InlineData(1, 95d, "95")]
    [InlineData(3, 80d, "176°")] // shown in the person's unit
    public void TheMessageFillsItsTextWithTheLevelAndTheApp(int kind, double value, string level)
    {
        var alert = (AlertKind)kind;
        if (alert != AlertKind.Temperature) level = UiText.Percent(value);
        Assert.Equal(string.Format(UiText.Get("SystemMonitorAlert" + alert), level, "Browser"),
            SystemAlertWatcher.Message(alert, value, "Browser", fahrenheit: true));
    }

    [Fact]
    public void TwoAlertsDueTogetherMakeOneMessage()
    {
        using var rig = new Rig();
        rig.Set(new SystemMonitorSettings { CpuAlert = 90, MemoryAlert = 80 });
        rig.Source.Next = new() { Cpu = 97, Ram = 88 };
        rig.Run(70);
        Assert.Equal(["Cpu 97 Browser + Memory 88 Browser"], rig.Shown);
        (AlertKind, double, string?)[] due = [(AlertKind.Cpu, 97, "Browser"), (AlertKind.Memory, 88, null)];
        Assert.Equal(SystemAlertWatcher.Message(AlertKind.Cpu, 97, "Browser", false) + "\n" + SystemAlertWatcher.Message(AlertKind.Memory, 88, null, false),
            SystemAlertWatcher.Joined(due, fahrenheit: false));
    }

    [Theory]
    [InlineData(90d, "Browser")]  // 60 + 10 seen, 20 unexplained: less than the browser's own
    [InlineData(100d, "Browser")]
    public void TheBusiestAppIsNamedWhenItExplainsTheLoad(double load, string? named) =>
        Assert.Equal(named, SystemAlertWatcher.CpuCulprit(load, [new("Browser", null, 60), new("Editor", null, 10)]));

    [Fact]
    public void NoAppIsNamedWhenMostOfTheLoadCannotBeSeen()
    {
        // A protected process (an antivirus scan) cannot be read: the small app that can be seen is not to blame.
        Assert.Null(SystemAlertWatcher.CpuCulprit(95, [new("Browser", null, 10), new("Editor", null, 5)]));
        Assert.Null(SystemAlertWatcher.CpuCulprit(95, []));
    }

    [Fact]
    public async Task ATemperatureAlertNamesNobodyWhenThereIsMoreThanOneGraphicsChip()
    {
        var own = new SystemReading { GpuProcess = Environment.ProcessId };
        Assert.NotNull(await SystemAlertWatcher.Blame(AlertKind.Temperature, own));
        Assert.Null(await SystemAlertWatcher.Blame(AlertKind.Temperature, own with { SeveralChips = true }));
        Assert.NotNull(await SystemAlertWatcher.Blame(AlertKind.Gpu, own with { SeveralChips = true })); // the load names its own engine
    }

    [Fact]
    public void QuietModeShowsNothingAndAsksNobody()
    {
        using var rig = new Rig();
        rig.Set(new SystemMonitorSettings { CpuAlert = 90 });
        rig.Source.Next = Cpu(97);
        rig.Quiet = true;
        rig.Run(120);
        Assert.Empty(rig.Shown);
        Assert.Empty(rig.Blamed);
    }

    [Fact]
    public void NothingIsReadForAlertsUnderAFullScreenApp()
    {
        using var rig = new Rig();
        rig.Set(new SystemMonitorSettings { CpuAlert = 90 });
        rig.FullScreen = true;
        rig.Run(20);
        Assert.Equal(0, rig.Source.Reads);
    }

    [Fact]
    public void GraphicsCountersAreReadOnlyWhenAnAlertNeedsThem()
    {
        using var rig = new Rig();
        rig.Set(new SystemMonitorSettings { CpuAlert = 90 });
        rig.Run(2);
        Assert.Equal(MetricParts.Basic, rig.Source.Asked);
        rig.Set(new SystemMonitorSettings { GpuAlert = 90 });
        rig.Run(2);
        Assert.Equal(MetricParts.Gpu, rig.Source.Asked);
        // For a temperature alone the engines are read only while the card is hot, to name who heats it.
        rig.Set(new SystemMonitorSettings { TemperatureAlert = 80 });
        rig.Source.Next = new() { Temperature = 50 };
        rig.Run(4);
        Assert.Equal(MetricParts.Card, rig.Source.Asked);
        rig.Source.Next = new() { Temperature = 85 };
        rig.Run(4);
        Assert.Equal(MetricParts.Card | MetricParts.Gpu, rig.Source.Asked);
    }
}

/// <summary>A source of made-up readings: what it was asked for and how often.</summary>
internal sealed class FakeSource : ISystemSource
{
    public SystemReading Next = new();
    public MetricParts Asked;
    public int Reads, Disposed;

    public SystemReading Read(MetricParts parts)
    {
        Asked = parts;
        Reads++;
        return Next;
    }

    public void Dispose() => Disposed++;
}
