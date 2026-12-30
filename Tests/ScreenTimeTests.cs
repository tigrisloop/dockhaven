using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Screen time: what is counted, what is written down, and what stays off.</summary>
[Collection("UiText")]
public sealed class ScreenTimeTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 12, 30, 12, 0, 0);
    private static readonly DateOnly Today = new(2026, 12, 30);

    private readonly string _folder = Directory.CreateTempSubdirectory("dockhaven-screentime-").FullName;
    private string FilePath => Path.Combine(_folder, "screen-time.json");

    private ScreenTimeStore Store() => new(FilePath);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>A PC on paper: a clock, a tick count, an app in front and nobody or somebody at it.</summary>
    private sealed class Pc
    {
        internal string? Front = "Editor";
        internal long Ticks = 1_000_000;
        internal DateTime Now = Noon;
        internal TimeSpan Idle;
        internal bool DisplayKept, Paused, Quiet;
        internal int Listening;
        internal Action? Event;
        internal readonly List<(string App, int Minutes)> Reminders = [];

        internal ScreenTimeSources Sources => new(
            handler => { Listening++; Event = handler; return new Drop(() => { Listening--; Event = null; }); },
            () => Front, () => Ticks, () => Now, () => Idle, () => DisplayKept, () => Paused, () => Quiet,
            (app, minutes) => Reminders.Add((app, minutes)));

        internal void Pass(double seconds)
        {
            Ticks += (long)(seconds * 1000);
            Now = Now.AddSeconds(seconds);
        }

        private sealed class Drop(Action action) : IDisposable
        {
            public void Dispose() => action();
        }
    }

    private static void Observe(ScreenTimeCounter counter, ScreenTimeStore store, Pc pc) =>
        counter.Observe(store, pc.Front, pc.Ticks, pc.Now, pc.Idle, () => pc.DisplayKept, pc.Paused);

    /// <summary>Lets time go by, looking every 30 seconds as the timer does.</summary>
    private static void Run(ScreenTimeCounter counter, ScreenTimeStore store, Pc pc, int seconds, bool untouched = false)
    {
        for (var left = seconds; left > 0; left -= 30)
        {
            var step = Math.Min(30, left);
            pc.Pass(step);
            if (untouched) pc.Idle += TimeSpan.FromSeconds(step);
            Observe(counter, store, pc);
        }
    }

    [Fact]
    public void TimeGoesToTheAppThatWasInFront()
    {
        var (counter, store, pc) = (new ScreenTimeCounter(), Store(), new Pc());
        Observe(counter, store, pc);
        pc.Pass(20);
        pc.Front = "Browser";
        Observe(counter, store, pc);
        pc.Pass(10);
        Observe(counter, store, pc);

        Assert.Equal(20, store.Seconds("Editor", Today));
        Assert.Equal(10, store.Seconds("browser", Today));
    }

    [Fact]
    public void MidnightSplitsTheTime()
    {
        var (counter, store, pc) = (new ScreenTimeCounter(), Store(), new Pc { Now = new(2026, 12, 30, 23, 59, 40) });
        Observe(counter, store, pc);
        pc.Pass(30);
        Observe(counter, store, pc);

        Assert.Equal(20, store.Seconds("Editor", Today), 3);
        Assert.Equal(10, store.Seconds("Editor", Today.AddDays(1)), 3);
    }

    [Theory]
    [InlineData(3)]    // the clock was set forward
    [InlineData(-3)]   // and back
    [InlineData(24 * 40)]
    public void AChangedClockDoesNotChangeHowLong(int hours)
    {
        var (counter, store, pc) = (new ScreenTimeCounter(), Store(), new Pc());
        Observe(counter, store, pc);
        pc.Pass(30);
        pc.Now = pc.Now.AddHours(hours);
        Observe(counter, store, pc);

        Assert.Equal(30, store.Seconds("Editor", DateOnly.FromDateTime(pc.Now)), 3);
        Assert.Equal(30, store.Days().Sum(day => store.Totals(day, day).Values.Sum()), 3);
    }

    [Fact]
    public void ASleepNobodyAnnouncedIsNotCounted()
    {
        var (counter, store, pc) = (new ScreenTimeCounter(), Store(), new Pc());
        Observe(counter, store, pc);
        Run(counter, store, pc, 60);
        pc.Pass(8 * 3600);
        Observe(counter, store, pc);
        Run(counter, store, pc, 30);

        Assert.Equal(90, store.Seconds("Editor", Today), 3);
    }

    [Fact]
    public void NothingCountsWhileLocked()
    {
        var (counter, store, pc) = (new ScreenTimeCounter(), Store(), new Pc());
        Observe(counter, store, pc);
        pc.Pass(20);
        pc.Paused = true;
        Observe(counter, store, pc);
        Run(counter, store, pc, 600);
        pc.Paused = false;
        Observe(counter, store, pc);
        pc.Pass(10);
        Observe(counter, store, pc);

        Assert.Equal(30, store.Seconds("Editor", Today), 3);
    }

    [Fact]
    public void NobodyAtThePcStopsTheCountAfterFiveMinutes()
    {
        var (counter, store, pc) = (new ScreenTimeCounter(), Store(), new Pc());
        Observe(counter, store, pc);
        Run(counter, store, pc, 1800, untouched: true);

        Assert.Equal(300, store.Seconds("Editor", Today), 3);

        pc.Idle = TimeSpan.Zero; // somebody is back
        Observe(counter, store, pc);
        Run(counter, store, pc, 60);
        Assert.Equal(360, store.Seconds("Editor", Today), 3);
    }

    [Fact]
    public void AVideoKeepsCountingWithoutATouch()
    {
        var (counter, store, pc) = (new ScreenTimeCounter(), Store(), new Pc { DisplayKept = true });
        Observe(counter, store, pc);
        Run(counter, store, pc, 1800, untouched: true);

        Assert.Equal(1800, store.Seconds("Editor", Today), 3);
    }

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Calc\CalculatorApp.exe", null, "CalculatorApp")]
    [InlineData(@"C:\Windows\ImmersiveControlPanel\SystemSettings.exe", "Settings", "Settings")]
    [InlineData(@"C:\Windows\System32\ApplicationFrameHost.exe", "Application Frame Host", null)] // the host alone is no app
    [InlineData(@"C:\Windows\SystemApps\x\LockApp.exe", null, null)]
    [InlineData("", null, null)]
    public void AProgramIsNamedByItselfNeverByItsHost(string path, string? description, string? name) =>
        Assert.Equal(name, ScreenTime.NameOf(path, _ => description));

    [Fact]
    public void TheFileHoldsNamesDaysAndSecondsAndComesBack()
    {
        var store = Store();
        store.Add("Editor", Today, 90);
        store.SetLimit("Editor", 60);
        Assert.True(store.Save(Today));

        var again = Store();
        Assert.Equal(90, again.Seconds("editor", Today));
        Assert.Equal(60, again.Limit("EDITOR"));
        var json = JsonNode.Parse(File.ReadAllText(FilePath))!.AsObject();
        Assert.Equal(["Days", "Limits", "Reminded"], json.Select(p => p.Key));
        Assert.Equal(90, (double)json["Days"]!["2026-12-30"]!["Editor"]!);
    }

    [Fact]
    public void OnlyThirtyDaysAreKept()
    {
        var store = Store();
        for (var back = 0; back < 45; back++) store.Add("Editor", Today.AddDays(-back), 10);
        store.Save(Today);

        var days = Store().Days();
        Assert.Equal(30, days.Count);
        Assert.Equal(Today.AddDays(-29), days.Min());
    }

    [Fact]
    public void ADamagedFileIsKeptAsideAndBadValuesAreDropped()
    {
        File.WriteAllText(FilePath, "{ not json");
        Assert.Empty(Store().Days());
        Assert.Equal("{ not json", File.ReadAllText(FilePath + ".bad"));

        File.WriteAllText(FilePath, """{"Days":{"nonsense":{"a":1},"2026-12-30":{"a":-5,"b":1e9,"c":12}},"Limits":{"a":-1,"c":30},"Reminded":null}""");
        var store = Store();
        Assert.Equal([Today], store.Days());
        Assert.Equal(0, store.Seconds("a", Today));
        Assert.Equal(86400, store.Seconds("b", Today));
        Assert.Equal(12, store.Seconds("c", Today));
        Assert.Equal(0, store.Limit("a"));
        Assert.Equal(30, store.Limit("c"));
    }

    [Fact]
    public void ClearRemovesTheTimesAndTheCopiesAndKeepsTheLimits()
    {
        File.WriteAllText(FilePath + ".bad", "Editor");
        File.WriteAllText(FilePath + ".tmp", "Editor");
        File.WriteAllText(Path.Combine(_folder, "app-usage.json"), "{}");
        var store = Store();
        store.Add("Secret", Today, 90);
        store.Save(Today);

        Assert.True(store.Clear());
        Assert.Empty(store.Days());
        Assert.False(File.Exists(FilePath));
        Assert.False(File.Exists(FilePath + ".bad"));
        Assert.False(File.Exists(FilePath + ".tmp"));
        Assert.True(File.Exists(Path.Combine(_folder, "app-usage.json"))); // that list has its own Clear

        store.SetLimit("Editor", 30);
        store.Add("Secret", Today, 90);
        store.Clear();
        Assert.Equal(30, Store().Limit("Editor"));
        Assert.DoesNotContain("Secret", File.ReadAllText(FilePath));
    }

    [Fact]
    public void OffThereIsNoListenerNoTimerAndNoFile() => Sta.Run(() =>
    {
        var pc = new Pc();
        using var host = new ScreenTimeHost(Store(), pc.Sources);
        host.Apply(false);
        host.Sample();

        Assert.Equal(0, pc.Listening);
        Assert.False(host.Ticking);
        Assert.False(File.Exists(FilePath));

        host.Apply(true);
        host.Apply(true);
        Assert.Equal(1, pc.Listening);
        Assert.True(host.Ticking);
        pc.Pass(30);
        pc.Event!();
        Assert.False(File.Exists(FilePath)); // written seldom

        host.Apply(false);
        Assert.Equal(0, pc.Listening);
        Assert.False(host.Ticking);
        Assert.Equal(30, Store().Seconds("Editor", Today));
    });

    [Fact]
    public void TheTimerRestsWhileLockedAndTheFileIsWritten() => Sta.Run(() =>
    {
        var pc = new Pc();
        using var host = new ScreenTimeHost(Store(), pc.Sources);
        host.Apply(true);
        pc.Pass(30);
        pc.Paused = true;
        pc.Event!();

        Assert.False(host.Ticking);
        Assert.Equal(30, Store().Seconds("Editor", Today));

        pc.Paused = false;
        pc.Event!();
        Assert.True(host.Ticking);
    });

    [Fact]
    public void AReminderComesOnceADayForEachAppAndWaitsForQuietModeToEnd() => Sta.Run(() =>
    {
        var pc = new Pc { Quiet = true };
        var store = Store();
        store.SetLimit("Editor", 1);
        using var host = new ScreenTimeHost(store, pc.Sources);
        host.Apply(true);
        void Pass(int times)
        {
            for (var i = 0; i < times; i++) { pc.Pass(30); host.Sample(); }
        }

        Pass(4);
        Assert.Empty(pc.Reminders);
        pc.Front = "Browser"; // a full-screen game was left: the reminder for it still comes
        pc.Quiet = false;
        Pass(1);
        Assert.Equal([("Editor", 1)], pc.Reminders);
        Assert.True(Store().Reminded("Editor", Today)); // written at once
        pc.Front = "Editor";
        Pass(4);
        Assert.Single(pc.Reminders);

        store.Save(Today);
        Assert.True(Store().Reminded("editor", Today)); // not again after a restart
        pc.Now = Noon.AddDays(1);
        Pass(3);
        Assert.Equal(2, pc.Reminders.Count);
    });

    [Theory]
    [InlineData(false, false, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, true, false)]  // Dockhaven's "keep the screen on"
    [InlineData(false, true, true, false)]  // Standby: its own request, and nobody there for hours
    public void OnlySomebodyElsesDisplayRequestMeansWatching(bool keepScreenOn, bool standby, bool required, bool watched) =>
        Assert.Equal(watched, ScreenTime.Watched(keepScreenOn, standby, () => required));

    [Fact]
    public void TheWindowRemovesDaysTooOldFromTheFile() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        File.WriteAllText(FilePath, """{"Days":{"2026-11-20":{"Old":5},"2026-12-29":{"Editor":5}}}""");

        _ = new ScreenTimeWindow(Store(), () => Today);

        Assert.DoesNotContain("Old", File.ReadAllText(FilePath));
        Assert.Contains("Editor", File.ReadAllText(FilePath));
    });

    [Fact]
    public void AClockFarAheadDoesNotEraseTheHistory()
    {
        var store = Store();
        store.Add("Editor", Today.AddDays(-1), 10);
        store.Add("Editor", Today, 10);
        store.Save(Today);

        var ahead = Today.AddDays(400);
        var again = Store();
        again.Add("Editor", ahead, 10);
        again.Save(ahead);

        Assert.Equal([Today.AddDays(-1), Today, ahead], Store().Days());
    }

    /// <summary>The session-end path cannot be run in a test (it ends the process), so its source is read.</summary>
    [Fact]
    public void ASessionEndSavesBeforeTheSlowSteps()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root!, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        var source = File.ReadAllText(Path.Combine(root!, "App.Exit.cs"));
        var from = source.IndexOf("private void EndSession(", StringComparison.Ordinal);
        var save = source.IndexOf("_screenTime?.Save()", from, StringComparison.Ordinal);

        Assert.True(save > from && save < source.IndexOf("RestoreWindowsTaskbar", from, StringComparison.Ordinal));
    }

    [Fact]
    public void WindowsAnswersWhetherSomethingKeepsTheScreenOn() => Assert.NotNull(ScreenTime.DisplayRequired());

    [Fact]
    public void SettingsFromBeforeLoadAsOffAndARestoreSwitchesNothingOn()
    {
        Assert.False(new ScreenTimeSettings().Enabled);
        var data = Directory.CreateDirectory(Path.Combine(_folder, "data")).FullName;
        var store = new DockSettingsStore(Path.Combine(data, "feature-settings.json"));
        store.Save(new DockSettings(ScreenTime: new() { Enabled = true }));
        File.WriteAllText(Path.Combine(data, "screen-time.json"), """{"Days":{"2026-12-30":{"Secret":1}}}""");
        var zip = Path.Combine(_folder, "backup.zip");
        SettingsBackup.Export(data, zip);

        using (var archive = ZipFile.OpenRead(zip))
            Assert.DoesNotContain(archive.Entries, entry => entry.Name.Contains("screen", StringComparison.OrdinalIgnoreCase));

        store.Save(new DockSettings()); // off on this PC
        SettingsBackup.Import(data, zip);
        Assert.NotEqual(true, new DockSettingsStore(Path.Combine(data, "feature-settings.json")).Load().Settings.ScreenTime?.Enabled);
    }

    [Fact]
    public void TheWindowListsEachAppWithItsDayItsWeekAndItsLimit() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var store = Store();
        store.Add("Editor", Today, 3660);
        store.Add("Editor", Today.AddDays(-2), 600);
        store.Add("Old", Today.AddDays(-9), 600);
        store.SetLimit("Never", 30);
        var window = new ScreenTimeWindow(store, () => Today);

        Assert.Equal(["Editor", "Never"], window.Rows.Select(row => row.App));
        Assert.Equal((3660, 4260), (window.Rows[0].Day, window.Rows[0].Week));
        window.Rows[0].Limit.SelectedItem = window.Rows[0].Limit.Items.Cast<ComboBoxItem>().First(item => (int)item.Tag == 60);
        Assert.Equal(60, Store().Limit("Editor"));

        window.Days.SelectedIndex = window.Days.Items.Count - 1; // the oldest recorded day
        Assert.Contains("Old", window.Rows.Select(row => row.App));
    });
}
