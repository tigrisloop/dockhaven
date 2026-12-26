using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

// Every report here is made up: the names, numbers and dates are invented.
// In the collection of the widget tests: their quit test ends every report that is being read at that moment.
[Collection("UiText")]
public sealed class BatteryReportTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dockhaven-battery-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    internal static string Report(string battery, string history = "", string maker = "Exampletronics") => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <BatteryReport xmlns="http://schemas.microsoft.com/battery/2012">
          <SystemInformation><ComputerName>MADEUP-PC</ComputerName><SystemManufacturer>{maker}</SystemManufacturer></SystemInformation>
          <Batteries>{battery}</Batteries>
          <History>{history}</History>
        </BatteryReport>
        """;

    internal const string Healthy = "<Battery><SerialNumber>0000</SerialNumber><DesignCapacity>50000</DesignCapacity><FullChargeCapacity>43000</FullChargeCapacity><CycleCount>123</CycleCount></Battery>";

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

[Collection("UiText")]
public sealed class BatteryWidgetTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dockhaven-battery-card-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>A made-up powercfg: writes its report at once and ends when the test lets it, or when it is stopped.</summary>
    private sealed class PowerCfg
    {
        internal readonly TaskCompletionSource Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal volatile int Thread;

        internal async Task<int> Run(ProcessStartInfo start, CancellationToken token)
        {
            File.WriteAllText(start.ArgumentList[2], BatteryReportTests.Report(BatteryReportTests.Healthy));
            Thread = Environment.CurrentManagedThreadId;
            await Finish.Task.WaitAsync(token);
            return 0;
        }
    }

    private BatteryWidget Widget(PowerCfg cfg) => new(() => new BatteryStatus.State(50, false, false, null), _folder, cfg.Run);

    [Theory]
    [InlineData("back")]
    [InlineData("closed")]
    [InlineData("stop")]
    [InlineData("again")]
    public void LeavingTheViewEndsTheRunAndDeletesTheReport(string how) => OnUi(async () =>
    {
        var cfg = new PowerCfg();
        using var widget = Widget(cfg);
        widget.PrepareCard();
        var health = HealthButton(widget);
        Click(health);
        await Until(() => cfg.Thread != 0);
        var first = Assert.Single(Directory.GetFiles(_folder));

        if (how == "back") Click(Named(widget, "FolderBack"));
        if (how == "closed") RaiseClosed(widget);
        if (how == "stop") widget.Stop();
        if (how == "again") Click(health);

        await Until(() => !File.Exists(first));
        cfg.Finish.SetResult();
    });

    [Fact]
    public void QuittingEndsARunningReportAndDeletesIt() => OnUi(async () =>
    {
        var cfg = new PowerCfg();
        using var widget = Widget(cfg);
        widget.PrepareCard();
        Click(HealthButton(widget));
        await Until(() => cfg.Thread != 0);

        TestApplication.Ensure().LogExit(0); // the first thing OnExit does

        Assert.Empty(Directory.GetFiles(_folder));
    });

    [Fact]
    public void OpeningTheCardDeletesALeftOverReport() => OnUi(async () =>
    {
        var old = Path.Combine(_folder, "Dockhaven-battery-old.xml");
        File.WriteAllText(old, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-1));
        using var widget = Widget(new PowerCfg());

        widget.PrepareCard();

        await Until(() => !File.Exists(old));
    });

    [Fact]
    public void TheReportIsNotReadOnTheUiThread() => OnUi(async () =>
    {
        var cfg = new PowerCfg();
        using var widget = Widget(cfg);
        widget.PrepareCard();
        Click(HealthButton(widget));
        await Until(() => cfg.Thread != 0);

        Assert.NotEqual(Environment.CurrentManagedThreadId, cfg.Thread);
        cfg.Finish.SetResult();
        await Until(() => Shown(widget));
    });

    [Fact]
    public void TheArrivedReportKeepsTheHeaderAndIsSaid() => OnUi(async () =>
    {
        var cfg = new PowerCfg();
        using var widget = Widget(cfg);
        widget.PrepareCard();
        Click(HealthButton(widget));
        var back = Named(widget, "FolderBack");
        cfg.Finish.SetResult();
        await Until(() => Shown(widget));

        Assert.Same(back, Named(widget, "FolderBack"));
        var live = Assert.Single(Parts<TextBlock>(widget), t => AutomationProperties.GetLiveSetting(t) == AutomationLiveSetting.Polite);
        Assert.Contains(UiText.Get("BatteryHealthTitle"), live.Text);
        Assert.Contains(UiText.Get("BatteryHealthWear"), live.Text);
        Assert.Contains(UiText.Percent(14), live.Text);
    });

    [Fact]
    public void KeyboardFocusGoesToBackAndReturnsToTheButton() => OnUi(async () =>
    {
        var cfg = new PowerCfg();
        using var widget = Widget(cfg);
        widget.PrepareCard();
        // Focus needs a window: the card goes into one that only takes messages, so nothing shows.
        Field<Popup>(Field<WidgetPopup>(widget, "_popup"), "_popup").Child = null;
        using var window = new HwndSource(new HwndSourceParameters("battery card") { ParentWindow = -3, WindowStyle = 0 })
        {
            RootVisual = Field<WidgetPopup>(widget, "_popup").Card
        };
        var health = HealthButton(widget);
        health.Focus();
        Assert.True(health.IsKeyboardFocused);

        Click(health);
        await Until(() => Named(widget, "FolderBack").IsKeyboardFocused);
        cfg.Finish.SetResult();
        await Until(() => Shown(widget));
        Assert.True(Named(widget, "FolderBack").IsKeyboardFocused);

        Click(Named(widget, "FolderBack"));
        await Until(() => HealthButton(widget).IsKeyboardFocused);
    });

    private static IEnumerable<T> Parts<T>(BatteryWidget widget) => ScreenReader.Walk(Field<WidgetPopup>(widget, "_popup").Card).OfType<T>();

    private static Button HealthButton(BatteryWidget widget) =>
        Parts<Button>(widget).Single(b => b.Content as string == UiText.Get("BatteryHealthTitle"));

    private static Button Named(BatteryWidget widget, string key) =>
        Parts<Button>(widget).Single(b => AutomationProperties.GetName(b) == UiText.Get(key));

    private static bool Shown(BatteryWidget widget) => Parts<TextBlock>(widget).Any(t => t.Text == UiText.Get("BatteryHealthCycles"));

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    /// <summary>What the popup or the dock sheet raises when the card goes away; a test must not open a real one.</summary>
    private static void RaiseClosed(BatteryWidget widget)
    {
        var popup = Field<WidgetPopup>(widget, "_popup");
        Field<EventHandler>(popup, "Closed")?.Invoke(popup, EventArgs.Empty);
    }

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static async Task Until(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "It did not happen.");
            await Task.Delay(10);
        }
    }

    /// <summary>Runs on a UI thread of its own that handles messages; never on the App's, which would start a dock.</summary>
    private static void OnUi(Func<Task> body)
    {
        TestApplication.Ensure();
        Sta.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var frame = new DispatcherFrame();
            var task = body();
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            task.GetAwaiter().GetResult();
        });
    }
}
