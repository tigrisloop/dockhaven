using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

// Every report here is made up: the names, numbers and dates are invented.
public sealed class BatteryReportTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dockhaven-battery-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static string Report(string battery, string history = "", string maker = "Exampletronics") => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <BatteryReport xmlns="http://schemas.microsoft.com/battery/2012">
          <SystemInformation><ComputerName>MADEUP-PC</ComputerName><SystemManufacturer>{maker}</SystemManufacturer></SystemInformation>
          <Batteries>{battery}</Batteries>
          <History>{history}</History>
        </BatteryReport>
        """;

    private const string Healthy = "<Battery><SerialNumber>0000</SerialNumber><DesignCapacity>50000</DesignCapacity><FullChargeCapacity>43000</FullChargeCapacity><CycleCount>123</CycleCount></Battery>";

    [Fact]
    public void ReadsWearCyclesAndMaker()
    {
        var health = BatteryReport.Parse(Report(Healthy))!;
        Assert.Equal("Exampletronics", health.Maker);
        var battery = Assert.Single(health.Batteries);
        Assert.Equal(50000, battery.Design);
        Assert.Equal(43000, battery.Full);
        Assert.Equal(123, battery.Cycles);
        Assert.Equal(14, battery.Wear);
        Assert.False(battery.Relative);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<CycleCount></CycleCount>")]
    [InlineData("<CycleCount>0</CycleCount>")]
    [InlineData("<CycleCount>-</CycleCount>")]
    public void AMissingCycleCountIsNull(string cycles)
    {
        var battery = BatteryReport.Parse(Report($"<Battery><DesignCapacity>50000</DesignCapacity><FullChargeCapacity>50000</FullChargeCapacity>{cycles}</Battery>"))!.Batteries[0];
        Assert.Null(battery.Cycles);
        Assert.Equal(0, battery.Wear);
    }

    [Fact]
    public void MissingCapacitiesGiveNoWearAndANewBatteryNeverWearsBelowZero()
    {
        Assert.Null(BatteryReport.Parse(Report("<Battery/>"))!.Batteries[0].Wear);
        Assert.Null(BatteryReport.Parse(Report("<Battery><DesignCapacity>0</DesignCapacity><FullChargeCapacity>4</FullChargeCapacity></Battery>"))!.Batteries[0].Wear);
        Assert.Equal(0, BatteryReport.Parse(Report("<Battery><DesignCapacity>100</DesignCapacity><FullChargeCapacity>104</FullChargeCapacity></Battery>"))!.Batteries[0].Wear);
        Assert.True(BatteryReport.Parse(Report("<Battery><RelativeCapacity>1</RelativeCapacity></Battery>"))!.Batteries[0].Relative);
    }

    [Fact]
    public void KeepsTheLastHistoryEntryOfEachMonthOldestFirst()
    {
        // Entries with attributes and with child elements: the format is not documented.
        var history = """
            <HistoryEntry LocalEndDate="2025-02-20T00:00:00" DesignCapacity="50000" FullChargeCapacity="46000"/>
            <HistoryEntry LocalEndDate="2025-01-05T00:00:00" DesignCapacity="50000" FullChargeCapacity="48000"/>
            <HistoryEntry LocalEndDate="2025-01-25T00:00:00" DesignCapacity="50000" FullChargeCapacity="47000"/>
            <HistoryEntry><EndDate>2025-03-01T10:00:00Z</EndDate><FullChargeCapacity>45000</FullChargeCapacity></HistoryEntry>
            <HistoryEntry LocalEndDate="2025-04-01" FullChargeCapacity="0"/>
            <HistoryEntry LocalEndDate="not a date" FullChargeCapacity="1"/>
            """;
        var points = BatteryReport.Parse(Report(Healthy, history))!.History;
        Assert.Equal([47000, 46000, 45000], points.Select(p => p.Full));
        Assert.Equal([1, 2, 3], points.Select(p => p.Date.Month));
        Assert.Equal(50000, points[0].Design);
        Assert.Null(points[2].Design);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not xml")]
    [InlineData("<BatteryReport/>")]
    [InlineData("<!DOCTYPE x [<!ENTITY a \"b\">]><BatteryReport><Batteries><Battery/></Batteries></BatteryReport>")]
    public void AnUnreadableOrEmptyReportIsNull(string xml) => Assert.Null(BatteryReport.Parse(xml));

    [Theory]
    [InlineData("LENOVO", "BatteryTipLenovo")]
    [InlineData("ASUSTeK COMPUTER INC.", "BatteryTipAsus")]
    [InlineData("Dell Inc.", "BatteryTipDell")]
    [InlineData("Alienware", "BatteryTipDell")]
    [InlineData("HP", "BatteryTipHp")]
    [InlineData("Hewlett-Packard", "BatteryTipHp")]
    [InlineData("Microsoft Corporation", "BatteryTipSurface")]
    [InlineData("Exampletronics", "BatteryTipOther")]
    [InlineData("Shphq", "BatteryTipOther")]
    [InlineData(null, "BatteryTipOther")]
    public void PicksTheMakersTip(string? maker, string key) => Assert.Equal(key, BatteryReport.TipKey(maker));

    [Fact]
    public async Task RunsPowerCfgHiddenAndDeletesTheReport()
    {
        ProcessStartInfo? seen = null;
        var health = await BatteryReport.ReadAsync(_folder, (start, _) =>
        {
            seen = start;
            File.WriteAllText(start.ArgumentList[2], Report(Healthy));
            return Task.FromResult(0);
        });

        Assert.Equal(123, health!.Batteries[0].Cycles);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), seen!.FileName);
        Assert.Equal(["/batteryreport", "/output", seen.ArgumentList[2], "/xml"], seen.ArgumentList);
        Assert.Equal(_folder, Path.GetDirectoryName(seen.ArgumentList[2]));
        Assert.True(seen.CreateNoWindow);
        Assert.False(seen.UseShellExecute);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Theory]
    [InlineData("exit code")]
    [InlineData("no file")]
    [InlineData("throws")]
    [InlineData("too slow")]
    public async Task AFailedRunIsNullAndLeavesNoFile(string how)
    {
        var health = await BatteryReport.ReadAsync(_folder, async (start, token) =>
        {
            if (how != "no file") File.WriteAllText(start.ArgumentList[2], Report(Healthy));
            if (how == "throws") throw new System.ComponentModel.Win32Exception();
            if (how == "too slow") await Task.Delay(Timeout.Infinite, token);
            return how == "exit code" ? 1 : 0;
        }, TimeSpan.FromMilliseconds(100));

        Assert.Null(health);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task ALeftOverReportOfAnEarlierRunIsRemoved()
    {
        var old = Path.Combine(_folder, "Dockhaven-battery-old.xml");
        var other = Path.Combine(_folder, "keep.xml");
        File.WriteAllText(old, "x");
        File.WriteAllText(other, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-1));

        await BatteryReport.ReadAsync(_folder, (_, _) => Task.FromResult(1));

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public async Task TheRealRunnerStopsAProgramThatTakesTooLong()
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe")) { CreateNoWindow = true, UseShellExecute = false };
        foreach (var arg in new[] { "-n", "30", "127.0.0.1" }) start.ArgumentList.Add(arg);
        using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BatteryReport.RunAsync(start, limit.Token));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
    }
}

[Collection("UiText")]
public sealed class BatteryHealthViewTests
{
    private static string Texts(FrameworkElement view) =>
        string.Join("|", ScreenReader.Walk(view).OfType<TextBlock>().Select(t => t.Text));

    [Fact]
    public void SaysNotReportedForAMissingCycleCountAndShowsTheMakersTip()
    {
        TestApplication.Ensure();
        Sta.Run(() =>
        {
            var health = new BatteryHealth("LENOVO", [new(50000, 43000, null, false)], [new(new DateTime(2025, 3, 1), 43000, null)]);
            var texts = Texts(BatteryHealthView.Build(health));
            Assert.Contains(UiText.Percent(14), texts);
            Assert.Contains(UiText.Get("BatteryHealthNotReported"), texts);
            Assert.Contains("2025-03", texts);
            Assert.Contains(UiText.Get("BatteryTipLenovo"), texts);
        });
    }

    [Fact]
    public void TheHistoryBarsStartAtOnePlaceHoweverWideTheAmountIs()
    {
        TestApplication.Ensure();
        Sta.Run(() =>
        {
            var view = BatteryHealthView.Build(new BatteryHealth("", [new(1, 41600, 1, true)],
                [new(new DateTime(2025, 1, 1), 2000000000, null), new(new DateTime(2025, 2, 1), 40000, null)]));
            view.Measure(new Size(280, 900));
            view.Arrange(new Rect(0, 0, 280, view.DesiredSize.Height));
            var starts = ((StackPanel)view).Children.OfType<DockPanel>()
                .Where(row => row.Children.Count == 3)
                .Select(row => row.Children[2].TranslatePoint(new Point(), view).X)
                .ToList();
            Assert.Equal(2, starts.Count);
            Assert.Equal(starts[0], starts[1]);
        });
    }
}
