using System.Reflection;
using Dockhaven.Services.Widgets;
using static Dockhaven.Services.Widgets.CpuSampler;

namespace Dockhaven.Tests;

public sealed class CpuTopTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(960, 2000, 4, 12)]
    [InlineData(8000, 1000, 4, 100)]
    [InlineData(100, 0, 4, 0)]
    [InlineData(100, 1000, 0, 0)]
    public void ShareUsesTotalLogicalProcessorCapacity(double used, double elapsed, int cores, double expected)
    {
        Assert.Equal(expected, CpuSampler.Share(used, elapsed, cores));
    }

    [Fact]
    public void SamplersMeasureTheirOwnIntervalsAndSumIdleWorkingSets()
    {
        var panel = new CpuSampler();
        var desktop = new CpuSampler();

        Assert.Empty(Sample(panel, 0, Reading(11, "Browser", 100, 500), Reading(12, "browser", 200, 350)));
        Assert.Null(panel.UpdatedAt);
        Assert.Empty(Sample(desktop, 1, Reading(11, "Browser", 300, 500)));
        Assert.Equal(new CpuUser("Browser", null, 12, 850),
            Assert.Single(Sample(panel, 2, Reading(11, "Browser", 1060, 500), Reading(12, "browser", 200, 350))));
        Assert.Equal(Start.AddSeconds(2), panel.UpdatedAt);
        Assert.Equal(25, Assert.Single(Sample(desktop, 3, Reading(11, "Browser", 2300, 500))).Percent);
    }

    [Fact]
    public void ReusedPidWithLowerProcessorTimeContributesOnlyAfterANewBaseline()
    {
        var sampler = new CpuSampler();
        Sample(sampler, 0, Reading(11, "Browser", 5000, 500), Reading(12, "Browser", 100, 350));

        var first = Assert.Single(Sample(sampler, 2, Reading(11, "Browser", 200, 100), Reading(12, "Browser", 900, 350)));
        Assert.Equal(new CpuUser("Browser", null, 10, 350), first);

        var next = Assert.Single(Sample(sampler, 4, Reading(11, "Browser", 1000, 100), Reading(12, "Browser", 900, 350)));
        Assert.Equal(new CpuUser("Browser", null, 10, 450), next);
    }

    [Fact]
    public void LongGapRebaselinesAndDropsMissingPids()
    {
        var sampler = new CpuSampler();
        Sample(sampler, 0, Reading(11, "Browser", 100, 500), Reading(12, "Editor", 100, 350));

        Assert.Empty(Sample(sampler, 31, Reading(11, "Browser", 5000, 500)));
        Assert.Null(sampler.UpdatedAt);

        var next = Assert.Single(Sample(sampler, 33, Reading(11, "Browser", 5800, 500), Reading(12, "Editor", 9900, 350)));
        Assert.Equal(new CpuUser("Browser", null, 10, 500), next);
    }

    [Fact]
    public void ReusedPidWithHigherProcessorTimeIsDetectedByStartTime()
    {
        var sampler = new CpuSampler();
        Sample(sampler, 0, Reading(11, "Browser", 10, 100) with { StartedAt = Start });

        Assert.Empty(Sample(sampler, 2, Reading(11, "Browser", 900, 100) with { StartedAt = Start.AddSeconds(1) }));
        var next = Sample(sampler, 4, Reading(11, "Browser", 1700, 100) with { StartedAt = Start.AddSeconds(1) });
        Assert.Equal(new CpuUser("Browser", null, 10, 100), Assert.Single(next));
    }

    [Fact]
    public void TheMemoryCulpritIsTheProgramWithTheLargestSumOverItsProcesses()
    {
        var largest = CpuSampler.Largest([Reading(1, "Editor", 0, 700), Reading(2, "Browser", 0, 400), Reading(3, "browser", 0, 500)],
            (name, _) => (name, null));
        Assert.Equal(new CpuUser("Browser", null, 0, 900), largest);
        // Windows' compressed memory is not a program anybody can close.
        Assert.Equal("Editor", CpuSampler.Largest([Reading(4, "Memory Compression", 0, 9000), Reading(1, "Editor", 0, 700)], (name, _) => (name, null))!.Name);
        Assert.Null(CpuSampler.Largest([], (name, _) => (name, null)));
    }

    [Fact]
    public void FirstSampleDoesNotResolveNamesUntilThereIsACpuDelta()
    {
        var sampler = new CpuSampler();
        var calls = new List<(string Name, int Pid)>();
        var process = Reading(11, "editor", 5000, 200);

        Assert.Empty(sampler.Sample(5, Start, 4, [process], Describe));
        Assert.Null(sampler.UpdatedAt);
        Assert.Empty(calls);

        var next = sampler.Sample(5, Start.AddSeconds(2), 4, [Reading(11, "editor", 5800, 300)], Describe);
        Assert.Equal(new CpuUser("Text Editor", "editor.exe", 10, 300), Assert.Single(next));
        Assert.Equal(("editor", 11), Assert.Single(calls));

        (string, string?) Describe(string name, int pid)
        {
            calls.Add((name, pid));
            return ("Text Editor", "editor.exe");
        }
    }

    [Fact]
    public void ExitedProcessStopsContributingMemoryAndItsPidGetsANewBaseline()
    {
        var sampler = new CpuSampler();
        Sample(sampler, 0, Reading(11, "Browser", 100, 500), Reading(12, "Browser", 100, 350));

        Assert.Equal(new CpuUser("Browser", null, 10, 550),
            Assert.Single(Sample(sampler, 2, Reading(11, "Browser", 900, 550))));
        Assert.Equal(new CpuUser("Browser", null, 10, 850),
            Assert.Single(Sample(sampler, 4, Reading(11, "Browser", 1700, 550), Reading(12, "Browser", 3000, 300))));
    }

    [Fact]
    public void ResolvedNameAndPathAreCachedAcrossProcessNameCasing()
    {
        var sampler = new CpuSampler();
        // Bind the resolver to supply known PIDs without enumerating live CPU samples.
        var method = typeof(CpuSampler).GetMethod("Describe", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var describe = method.CreateDelegate<Func<string, int, (string Name, string? Path)>>(sampler);
        var first = describe("dockhavenTest", Environment.ProcessId);

        Assert.NotNull(first.Path);
        Assert.Equal(Environment.ProcessPath, first.Path, ignoreCase: true);
        Assert.Equal(first, describe("DOCKHAVENTEST", 0));
    }

    private static IReadOnlyList<CpuUser> Sample(CpuSampler sampler, int seconds, params ProcessReading[] readings) =>
        sampler.Sample(5, Start.AddSeconds(seconds), 4, readings, static (name, _) => (name, null));

    private static ProcessReading Reading(int id, string name, int processorMs, long workingSetBytes) =>
        new(id, name, TimeSpan.FromMilliseconds(processorMs), workingSetBytes);
}
