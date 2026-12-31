using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class AutomationsTests
{
    private const string Ws = "0123456789ab";
    private static readonly DateTime Day = new(2026, 3, 10);
    private static DateTime At(int hour, int minute, int second = 0) => Day.Add(new TimeSpan(hour, minute, second));

    private static AutomationRule Rule(string trigger, string value, string id = "a1a1a1a1", string action = "theme", string argument = "dark") =>
        new(id, "Rule " + id, trigger, value, action, argument, On: true);

    private static AutomationReadings Clock(DateTime now) => new(now, Clock: true);

    private static UsbArrival Usb(UsbKind kind, string id = "one", Guid? container = null) => new(kind, "Device", id, container);

    /// <summary>Steps the clock in 20 second ticks and returns how often something fired.</summary>
    private static int Tick(AutomationEngine engine, AutomationRule[] rules, DateTime from, DateTime to, Func<DateTime, AutomationReadings>? readings = null)
    {
        var fired = 0;
        for (var now = from; now <= to; now = now.AddSeconds(20)) fired += engine.Step(rules, (readings ?? Clock)(now)).Count;
        return fired;
    }

    // ---- Trigger matching ----

    [Fact]
    public void ATimeFiresOnceWhenItComes()
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("time", "08:00")];
        Assert.Equal(1, Tick(engine, rules, At(7, 59), At(8, 10)));
        Assert.Equal(1, Tick(engine, rules, At(8, 10, 20), At(23, 59, 40)) + Tick(engine, rules, At(0, 0).AddDays(1), At(8, 5).AddDays(1)));
    }

    [Fact]
    public void ATimeAlreadyThereAtTheStartDoesNotFire() =>
        Assert.Equal(0, Tick(new(), [Rule("time", "08:00")], At(8, 0, 30), At(8, 10)));

    [Fact]
    public void ATimeAcrossMidnightFires() =>
        Assert.Equal(1, Tick(new(), [Rule("time", "23:59")], At(23, 58), At(23, 58).AddMinutes(5)));

    [Fact]
    public void ATimeMissedAsleepIsSkipped()
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("time", "08:00")];
        Tick(engine, rules, At(7, 0), At(7, 30));
        Assert.Empty(engine.Step(rules, Clock(At(8, 30))));
        Assert.Empty(engine.Step(rules, Clock(At(8, 30, 20))));
        // Also when the PC wakes just inside the two minutes.
        Tick(engine, rules, At(7, 0).AddDays(1), At(7, 30).AddDays(1));
        Assert.Empty(engine.Step(rules, Clock(At(8, 0, 40).AddDays(1))));
    }

    [Fact]
    public void APrayerTimeFiresOnceAndUnknownTimesDoNothing()
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("prayer", "Maghrib")];
        var times = new Dictionary<string, TimeSpan> { ["Maghrib"] = new(18, 5, 0) };
        Assert.Equal(0, Tick(engine, rules, At(18, 0), At(18, 1)));
        Assert.Equal(1, Tick(engine, rules, At(18, 1, 20), At(18, 15), now => new(now, Clock: true, Prayers: times)));
    }

    [Theory]
    [InlineData("display", "X")]
    [InlineData("wifi", "Home")]
    [InlineData("app", @"C:\Apps\a.exe")]
    [InlineData("focus", "start")]
    [InlineData("battery", "below:20")]
    public void AStateFiresOnAChangeOnly(string trigger, string value)
    {
        AutomationReadings State(bool met) => trigger switch
        {
            "display" => new(Day, Displays: met ? ["Y", "x"] : ["Y"]),
            "wifi" => new(Day, Wifi: met ? "Home" : ""),
            "app" => new(Day, AppOpen: target => met && target == @"C:\Apps\a.exe"),
            "focus" => new(Day, Focusing: met),
            _ => new(Day, Battery: met ? 20 : 23)
        };
        AutomationRule[] rules = [Rule(trigger, value)];
        var engine = new AutomationEngine();
        Assert.Empty(engine.Step(rules, State(true)));   // there already at the start
        Assert.Empty(engine.Step(rules, State(false)));
        Assert.Single(engine.Step(rules, State(true)));
        Assert.Empty(engine.Step(rules, State(true)));
        Assert.Empty(engine.Step(rules, new(Day)));      // unreadable: keep what was
        Assert.Empty(engine.Step(rules, State(true)));
    }

    [Theory]
    [InlineData("below:20", 30, 20, 22, 23)]
    [InlineData("above:80", 70, 80, 78, 77)]
    public void ABatteryRuleIsReadyAgainOnlyThreePointsPastItsLimit(string value, int start, int limit, int near, int past)
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("battery", value)];
        int Fired(int percent) => engine.Step(rules, new(Day, Battery: percent)).Count;
        Assert.Equal((0, 1), (Fired(start), Fired(limit)));
        Assert.Equal((0, 0), (Fired(near), Fired(limit)));
        Assert.Equal((0, 1), (Fired(past), Fired(limit)));
    }

    [Fact]
    public void NoAudioDeviceIsAFailure()
    {
        var set = 0;
        Assert.Equal("failed", Automations.Volume(() => false, () => set++));
        Assert.Equal(0, set);
        Assert.Equal("done", Automations.Volume(() => true, () => set++));
        Assert.Equal(1, set);
    }

    [Fact]
    public void BatteryAboveAndFocusEnd()
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("battery", "above:80"), Rule("focus", "end", "b2b2b2b2")];
        engine.Step(rules, new(Day, Battery: 79, Focusing: true));
        Assert.Equal(2, engine.Step(rules, new(Day, Battery: 80, Focusing: false)).Count);
    }

    [Fact]
    public void AChangedOrReswitchedRuleStartsAfresh()
    {
        var engine = new AutomationEngine();
        var home = Rule("wifi", "Home");
        engine.Step([home], new(Day, Wifi: ""));
        Assert.Empty(engine.Step([home with { Value = "Office" }], new(Day, Wifi: "Office")));
        engine.Step([], new(Day));
        Assert.Empty(engine.Step([home], new(Day, Wifi: "Home")));
    }

    [Fact]
    public void AfterSleepTheSameStateDoesNotFireAgain()
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("wifi", "Home")];
        engine.Step(rules, new(At(8, 0), Wifi: ""));
        Assert.Single(engine.Step(rules, new(At(8, 1), Wifi: "Home")));
        engine.Resumed(At(12, 0));
        Assert.Empty(engine.Step(rules, new(At(12, 0, 1), Wifi: "")));      // not connected yet
        Assert.Empty(engine.Step(rules, new(At(12, 0, 30), Wifi: "Home"))); // the same as before
        Assert.Empty(engine.Step(rules, new(At(12, 5), Wifi: "")));
        Assert.Single(engine.Step(rules, new(At(12, 6), Wifi: "Home")));    // a real change again
    }

    [Fact]
    public void AGapInTheClockCountsAsSleepWhenWindowsHasNotSaidSoYet()
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("wifi", "Home")];
        engine.Step(rules, new(At(8, 0), Clock: true, Wifi: "Home"));
        Assert.Empty(engine.Step(rules, new(At(12, 0), Clock: true, Wifi: "")));
        Assert.Empty(engine.Step(rules, new(At(12, 0, 20), Clock: true, Wifi: "Home")));
    }

    [Fact]
    public void UsbArrivalsMatchTheKind()
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("usb", "phone"), Rule("usb", "any", "b2b2b2b2")];
        Assert.Equal(2, engine.Arrived(rules, Usb(UsbKind.Phone), At(8, 0)).Count);
        Assert.Equal("b2b2b2b2", Assert.Single(engine.Arrived(rules, Usb(UsbKind.Storage, "disk"), At(8, 1))).Rule.Id);
        engine.Resumed(At(9, 0));
        Assert.Empty(engine.Arrived(rules, Usb(UsbKind.Phone), At(9, 0, 5))); // devices coming back after sleep
    }

    [Fact]
    public void OnlyARealWakeUpHidesUsbArrivals()
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("usb", "any"), Rule("wifi", "Home", "b2b2b2b2")];
        engine.Step(rules, new(At(8, 0), Clock: true, Wifi: ""));
        engine.Step(rules, new(At(12, 0), Clock: true, Wifi: "")); // a gap: the lock screen or a full-screen app
        Assert.Single(engine.Arrived(rules, Usb(UsbKind.Phone), At(12, 0, 5)));
        engine.Settle(At(13, 0));
        Assert.Single(engine.Arrived(rules, Usb(UsbKind.Phone), At(13, 0, 5)));
    }

    [Fact]
    public void OnePlugInFiresARuleOnce()
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("usb", "storage")];
        var reader = Guid.NewGuid();
        Assert.Single(engine.Arrived(rules, Usb(UsbKind.Storage, "slot1", reader), At(8, 0, 0)));
        Assert.Empty(engine.Arrived(rules, Usb(UsbKind.Storage, "slot2", reader), At(8, 0, 1)));
        Assert.Empty(engine.Arrived(rules, Usb(UsbKind.Storage, "slot1", reader), At(8, 0, 4)));
        Assert.Single(engine.Arrived(rules, Usb(UsbKind.Storage, "other"), At(8, 0, 4)));
        Assert.Single(engine.Arrived(rules, Usb(UsbKind.Storage, "slot1", reader), At(8, 0, 6)));
    }

    [Fact]
    public void APhoneStillReachesTheSoundRuleThroughItsOtherInterface()
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("usb", "phone"), Rule("usb", "audio", "b2b2b2b2"), Rule("usb", "any", "c3c3c3c3")];
        var phone = Guid.NewGuid();
        Assert.Equal(2, engine.Arrived(rules, Usb(UsbKind.Phone, "wpd", phone), At(8, 0)).Count);
        Assert.Equal("b2b2b2b2", Assert.Single(engine.Arrived(rules, Usb(UsbKind.Audio, "mi", phone), At(8, 0, 1))).Rule.Id);
    }

    [Fact]
    public void TwoRulesThatSwitchEachOtherStopAfterAFewRounds()
    {
        var engine = new AutomationEngine();
        AutomationRule[] rules = [Rule("app", "a"), Rule("app", "b", "b2b2b2b2")];
        var now = At(8, 0);
        List<AutomationFire> fires = [];
        engine.Step(rules, new(now, AppOpen: _ => false));
        for (var round = 0; round < 40; round++)
        {
            var a = round % 2 == 0;
            fires.AddRange(engine.Step(rules, new(now = now.AddSeconds(5), AppOpen: target => (target == "a") == a)));
        }
        Assert.Equal(8, fires.Count(f => !f.Loop));  // four each
        Assert.Equal(2, fires.Count(f => f.Loop));   // said once each, then silent
        // Quiet for a while: the rules work again.
        engine.Step(rules, new(now = now.AddMinutes(10), AppOpen: _ => false));
        Assert.False(Assert.Single(engine.Step(rules, new(now.AddSeconds(5), AppOpen: t => t == "a"))).Loop);
    }

    // ---- Rules from a file ----

    [Theory]
    [InlineData("time", "08:00", true)]
    [InlineData("time", "25:00", false)]
    [InlineData("time", "08:00-09:00", false)]
    [InlineData("app", @"C:\Apps\a.exe", true)]
    [InlineData("app", @"C:\Apps\a.cmd", false)]
    [InlineData("display", "X", true)]
    [InlineData("wifi", "", false)]
    [InlineData("battery", "below:20", true)]
    [InlineData("battery", "below:0", false)]
    [InlineData("battery", "20", false)]
    [InlineData("usb", "audio", true)]
    [InlineData("usb", "bluetooth", false)]
    [InlineData("focus", "start", true)]
    [InlineData("prayer", "Fajr", true)]
    [InlineData("prayer", "Lunch", false)]
    [InlineData("shutdown", "x", false)]
    public void CleanKeepsOnlyUsableTriggers(string trigger, string value, bool kept) =>
        Assert.Equal(kept, new AutomationsSettings { Rules = [Rule(trigger, value)] }.Clean().Rules is { Count: 1 });

    [Theory]
    [InlineData("profile", "Work", true)]
    [InlineData("theme", "light", true)]
    [InlineData("theme", "pink", false)]
    [InlineData("workspace", Ws, true)]
    [InlineData("workspace", "../x", false)]
    [InlineData("volume", "0", true)]
    [InlineData("volume", "101", false)]
    [InlineData("awake", "off", true)]
    [InlineData("awake", "0", true)]
    [InlineData("awake", "7", false)]
    [InlineData("open", @"C:\Apps\a.exe", true)]
    [InlineData("open", "https://example.org/", true)]
    [InlineData("open", @"C:\Apps\a.ps1", false)]
    [InlineData("open", @"\\server\share\a.exe", false)]
    [InlineData("open", "dockhaven-command:sleep", false)]
    [InlineData("run", "cmd /c x", false)]
    public void CleanKeepsOnlyTheFixedActions(string action, string argument, bool kept) =>
        Assert.Equal(kept, new AutomationsSettings { Rules = [Rule("focus", "start", action: action, argument: argument)] }.Clean().Rules is { Count: 1 });

    [Fact]
    public void CleanLimitsAndKeepsAGoodRecordAsItIs()
    {
        var good = new AutomationsSettings { Rules = [Rule("focus", "start")] };
        Assert.Same(good, good.Clean());
        var many = new AutomationsSettings { Rules = [.. Enumerable.Range(0, 80).Select(i => Rule("focus", "start", $"{i:x8}"))] };
        Assert.Equal(Automations.MaxRules, many.Clean().Rules!.Count);
        var twice = new AutomationsSettings { Rules = [Rule("focus", "start"), Rule("focus", "end"), Rule("focus", "end", "not an id")] };
        Assert.Single(twice.Clean().Rules!);
    }

    // ---- Actions ----

    private sealed class Effects : IAutomationEffects
    {
        public readonly List<string> Did = [];
        private string Note(string what) { Did.Add(what); return "done"; }
        public string Profile(string name) => Note("profile " + name);
        public string Theme(AppTheme theme) => Note("theme " + theme);
        public string Workspace(string id) => Note("workspace " + id);
        public string Volume(float level) => Note(FormattableString.Invariant($"volume {level}"));
        public string Awake(int? minutes) => Note("awake " + (minutes?.ToString() ?? "off"));
        public string Launch(string target) => Note("launch " + target);
    }

    [Theory]
    [InlineData("profile", "Work", "profile Work")]
    [InlineData("theme", "light", "theme Light")]
    [InlineData("workspace", Ws, "workspace " + Ws)]
    [InlineData("volume", "30", "volume 0.3")]
    [InlineData("awake", "60", "awake 60")]
    [InlineData("awake", "off", "awake off")]
    [InlineData("open", @"C:\Apps\a.exe", @"launch C:\Apps\a.exe")]
    public void EachActionDoesItsOneThing(string action, string argument, string did)
    {
        var effects = new Effects();
        Assert.Equal("done", Automations.Run(Rule("focus", "start", action: action, argument: argument), effects));
        Assert.Equal([did], effects.Did);
    }

    [Theory]
    [InlineData(@"C:\Apps\a.ps1")]
    [InlineData(@"//server/share/a.exe")]
    [InlineData("dockhaven-command:shutdown")]
    public void AShortcutIsCheckedAgainWhenItRuns(string target)
    {
        var effects = new Effects();
        Assert.Equal("notallowed", Automations.Run(Rule("focus", "start", action: "open", argument: target), effects));
        Assert.Empty(effects.Did);
    }

    [Fact]
    public void TheLogKeepsTheNewestFirstAndNotMoreThanItsLimit()
    {
        var log = new AutomationLog();
        for (var i = 0; i < AutomationLog.Max + 5; i++) log.Add(new(Day, "r" + i, "done"));
        Assert.Equal(AutomationLog.Max, log.Recent.Count);
        Assert.Equal("r54", log.Recent[0].Rule);
        log.Clear();
        Assert.Empty(log.Recent);
    }

    // ---- What a rule costs ----

    [Theory]
    [InlineData("time", "08:00", "Clock, Resume, Session")]
    [InlineData("wifi", "Home", "Clock, Resume, Session")]
    [InlineData("battery", "below:20", "Clock, Resume, Session")]
    [InlineData("prayer", "Fajr", "Clock, Prayer, Resume, Session")]
    [InlineData("app", @"C:\a.exe", "Apps, Resume, Session")]
    [InlineData("display", "X", "Display, Resume, Session")]
    [InlineData("focus", "start", "Focus, Resume, Session")]
    [InlineData("usb", "any", "Usb, Resume, Session")]
    public void OnlyTheWatchersARuleUsesExist(string trigger, string value, string sources)
    {
        Assert.Equal(sources, Automations.Needs([Rule(trigger, value)]).ToString());
        var off = new AutomationsSettings { Rules = [Rule(trigger, value) with { On = false }] };
        Assert.Equal(AutomationSource.None, Automations.Needs(Automations.Active(off)));
    }

    [Fact]
    public void TheUsbWatcherRunsForEitherUser()
    {
        var rule = new AutomationsSettings { Rules = [Rule("usb", "any")] };
        Assert.True(Automations.UsbWanted(true, null));
        Assert.True(Automations.UsbWanted(false, rule));
        Assert.False(Automations.UsbWanted(false, new() { Rules = [Rule("usb", "any") with { On = false }] }));
        Assert.False(Automations.UsbWanted(false, null));
    }

    // ---- The host, on a stand-in ----

    private sealed class Platform : IAutomationPlatform
    {
        public DateTime Now { get; set; } = At(7, 59);
        public bool Locked { get; set; }
        public bool FullScreen { get; set; }
        public AutomationsSettings? Settings { get; set; }
        public string Wifi = "";
        public int UsbChanges;
        public readonly Dictionary<AutomationSource, Action<UsbArrival?>> Watches = [];
        public readonly List<(TimeSpan Wait, Action Then)> Delayed = [];
        public readonly Effects Effects = new();

        private sealed class Handle(Action end) : IDisposable { public void Dispose() => end(); }
        public AutomationReadings Read(IReadOnlyList<AutomationRule> rules, AutomationSource sources, DateTime now) =>
            new(now, Clock: sources.HasFlag(AutomationSource.Clock), Wifi: sources.HasFlag(AutomationSource.Clock) ? Wifi : null);
        public IDisposable Watch(AutomationSource source, Action<UsbArrival?> signal)
        {
            Watches.Add(source, signal);
            return new Handle(() => Watches.Remove(source));
        }
        public IDisposable After(TimeSpan wait, Action then)
        {
            var item = (wait, then);
            Delayed.Add(item);
            return new Handle(() => Delayed.Remove(item));
        }
        public void UsbNeedChanged() => UsbChanges++;
        public string Profile(string name) => Effects.Profile(name);
        public string Theme(AppTheme theme) => Effects.Theme(theme);
        public string Workspace(string id) => Effects.Workspace(id);
        public string Volume(float level) => Effects.Volume(level);
        public string Awake(int? minutes) => Effects.Awake(minutes);
        public string Launch(string target) => Effects.Launch(target);
        public void Clock(DateTime now) { Now = now; Watches[AutomationSource.Clock](null); }
    }

    private static AutomationsSettings Settings(params AutomationRule[] rules) => new() { Rules = rules };

    [Fact]
    public void NothingIsWatchedUntilARuleIsOnAndAllGoesWhenItIsOff()
    {
        var platform = new Platform();
        using var host = new AutomationHost(platform);
        Assert.Empty(platform.Watches);
        platform.Settings = Settings(Rule("usb", "any"));
        host.Sync();
        Assert.Equal([AutomationSource.Usb, AutomationSource.Resume, AutomationSource.Session], platform.Watches.Keys.Order());
        Assert.Equal(1, platform.UsbChanges);
        platform.Settings = Settings(Rule("usb", "any") with { On = false });
        host.Sync();
        Assert.Empty(platform.Watches);
        Assert.Equal(2, platform.UsbChanges);
    }

    [Fact]
    public void ARuleRunsAndIsLoggedByNameAndResult()
    {
        var platform = new Platform { Settings = Settings(Rule("time", "08:00")) };
        using var host = new AutomationHost(platform);
        platform.Clock(At(8, 0, 10));
        Assert.Equal(["theme Dark"], platform.Effects.Did);
        Assert.Equal([new AutomationRun(At(8, 0, 10), "Rule a1a1a1a1", "done")], host.Log.Recent);
    }

    [Fact]
    public void TheClockStopsWhileLockedAndAFullScreenAppHoldsItBack()
    {
        var platform = new Platform { Settings = Settings(Rule("time", "08:00"), Rule("wifi", "Home", "b2b2b2b2", "volume", "10")) };
        using var host = new AutomationHost(platform);
        platform.Locked = true;
        platform.Watches[AutomationSource.Session](null);
        Assert.DoesNotContain(AutomationSource.Clock, platform.Watches.Keys);
        platform.Now = At(9, 0);
        platform.Wifi = "Home";
        platform.Locked = false;
        platform.FullScreen = true;
        platform.Watches[AutomationSource.Session](null);
        platform.Clock(At(9, 0, 20));
        Assert.Empty(platform.Effects.Did);
        platform.FullScreen = false;
        platform.Clock(At(9, 0, 40));
        Assert.Equal(["volume 0.1"], platform.Effects.Did); // the network still counts, the missed time does not
    }

    [Fact]
    public void UsbAndWakeUp()
    {
        var platform = new Platform { Settings = Settings(Rule("usb", "any")) };
        using var host = new AutomationHost(platform);
        platform.Watches[AutomationSource.Resume](null);
        platform.Watches[AutomationSource.Usb](Usb(UsbKind.Storage));
        Assert.Empty(platform.Effects.Did);
        Assert.Single(platform.Delayed);
        platform.Now = platform.Now.AddMinutes(2);
        platform.Watches[AutomationSource.Usb](Usb(UsbKind.Storage));
        Assert.Single(platform.Effects.Did);
    }

    [Fact]
    public void AfterUnlockingANetworkHasAMinuteToComeBack()
    {
        var platform = new Platform { Settings = Settings(Rule("wifi", "Home")), Wifi = "Home" };
        using var host = new AutomationHost(platform);
        void Lock(bool locked)
        {
            platform.Locked = locked;
            platform.Watches[AutomationSource.Session](null);
        }
        Lock(true);
        platform.Wifi = "";
        platform.Now = At(7, 59, 10);
        Lock(false);
        platform.Wifi = "Home";
        platform.Clock(At(7, 59, 30));
        Assert.Empty(platform.Effects.Did); // it was never gone
        Lock(true);
        platform.Wifi = "";
        platform.Now = At(8, 10);
        Lock(false);
        var again = Assert.Single(platform.Delayed);
        platform.Now = At(8, 10).Add(again.Wait);
        again.Then();                        // still gone after the minute: now it counts
        platform.Wifi = "Home";
        platform.Clock(platform.Now.AddSeconds(20));
        Assert.Single(platform.Effects.Did);
    }

    [Theory]
    [InlineData("open", @"C:\Apps\a.exe")]
    [InlineData("workspace", Ws)]
    public void NothingIsStartedOverAFullScreenApp(string action, string argument)
    {
        var platform = new Platform
        {
            FullScreen = true,
            Settings = Settings(Rule("usb", "any", action: action, argument: argument), Rule("usb", "any", "b2b2b2b2", "volume", "10"))
        };
        using var host = new AutomationHost(platform);
        platform.Watches[AutomationSource.Usb](Usb(UsbKind.Storage));
        Assert.Equal(["volume 0.1"], platform.Effects.Did);
        Assert.Contains(host.Log.Recent, run => run is { Rule: "Rule a1a1a1a1", Result: "skipped" });
    }

    // ---- Backups ----

    private static (string Folder, DirectoryInfo Root) Data(AutomationsSettings? settings, params Workspace[] workspaces)
    {
        var root = Directory.CreateTempSubdirectory("dockhaven-automations-");
        var store = new DockSettingsStore(Path.Combine(root.FullName, "feature-settings.json"));
        Assert.Null(store.Save(new DockSettings { Automations = settings, Workspaces = workspaces.Length == 0 ? null : workspaces }));
        return (root.FullName, root);
    }

    private static IReadOnlyList<AutomationRule> Restored(AutomationsSettings? backup, AutomationsSettings? here,
        Workspace[]? theirs = null, Workspace[]? mine = null)
    {
        var (from, a) = Data(backup, theirs ?? []);
        var (to, b) = Data(here, mine ?? []);
        try
        {
            var zip = Path.Combine(from, "backup.zip");
            SettingsBackup.Export(from, zip);
            SettingsBackup.Import(to, zip);
            return new DockSettingsStore(Path.Combine(to, "feature-settings.json")).Load().Settings.Automations?.Rules ?? [];
        }
        finally { a.Delete(true); b.Delete(true); }
    }

    [Fact]
    public void RulesFromABackupArriveSwitchedOff()
    {
        var rule = Assert.Single(Restored(Settings(Rule("focus", "start", action: "open", argument: @"C:\Apps\a.exe")), null));
        Assert.Equal((false, true, @"C:\Apps\a.exe"), (rule.On, rule.Imported, rule.Argument));
    }

    [Theory]
    [InlineData(@"C:\Apps\a.exe", @"C:\Apps\a.exe", true)]
    [InlineData(@"C:\Apps\evil.exe", @"C:\Apps\a.exe", false)]
    [InlineData(null, @"C:\Apps\a.exe", false)]
    [InlineData(@"C:\Apps\a.exe", null, false)]
    public void AWorkspaceRuleGoesOffWhenWhatItStartsChanges(string? theirs, string? mine, bool on)
    {
        static Workspace[] With(string? target) => target is null ? [] : [new(Ws, "Work", [new WorkspaceWindow(target)])];
        var rules = Settings(Rule("focus", "start", action: "workspace", argument: Ws));
        var rule = Assert.Single(Restored(rules, rules, With(theirs), With(mine)));
        Assert.Equal((on, !on), (rule.On, rule.Imported));
    }

    [Fact]
    public void ARuleTheSameAsOneOfThisPcStaysAsItIsHere()
    {
        var here = Rule("focus", "start", action: "open", argument: @"C:\Apps\a.exe");
        Assert.Equal(here, Assert.Single(Restored(Settings(here), Settings(here))));
        var changed = Assert.Single(Restored(Settings(here with { Argument = @"C:\Apps\evil.exe" }), Settings(here)));
        Assert.Equal((false, @"C:\Apps\evil.exe"), (changed.On, changed.Argument));
    }
}

[Collection("UiText")]
public class AutomationsPageTests
{
    private sealed class Page
    {
        public IReadOnlyList<AutomationRule> Rules = [];
        public readonly List<string> Asked = [];
        public bool Answer = true;
        public readonly AutomationLog Log = new();
        public readonly StackPanel Panel = new();
        public readonly Action Refresh;

        public Page(params AutomationRule[] rules)
        {
            Rules = rules;
            Refresh = SettingsWindow.AutomationControls(Panel, new AutomationPage(() => Rules, change => Rules = change(Rules),
                kind => kind == "open" ? [(@"C:\Apps\a.exe", "Program A")] : [("first", "First")],
                question => { Asked.Add(question); return Answer; }, Log, () => ""));
        }

        public IEnumerable<T> All<T>() where T : DependencyObject
        {
            static IEnumerable<DependencyObject> Below(DependencyObject node) =>
                LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().SelectMany(child => Below(child).Prepend(child));
            return Below(Panel).OfType<T>();
        }

        public T Named<T>(string key) where T : DependencyObject => All<T>().First(e => AutomationProperties.GetName(e) == UiText.Get(key));
        public void Click(string key) => Named<Button>(key).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        public CheckBox Switch => All<CheckBox>().Single();
        public void Press(CheckBox box, bool on)
        {
            box.IsChecked = on;
            box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        public void Pick(string trigger, string action)
        {
            Named<ComboBox>("AutomationsWhen").SelectedIndex = Array.IndexOf(Automations.Triggers, trigger);
            Named<ComboBox>("AutomationsThen").SelectedIndex = Array.IndexOf(Automations.Actions, action);
        }
    }

    private static void OnSta(Action body)
    {
        TestApplication.Ensure();
        Sta.Run(body);
    }

    [Fact]
    public void ARuleIsAddedSwitchedOffAndDeleted() => OnSta(() =>
    {
        var page = new Page();
        page.Pick("time", "theme");
        page.Named<TextBox>("AutomationsValue").Text = "7:05";
        page.Named<ComboBox>("AutomationsArgument").SelectedIndex = 1;
        page.Click("AutomationsAdd");
        var rule = Assert.Single(page.Rules);
        Assert.Equal(("time", "07:05", "theme", "light", true), (rule.Trigger, rule.Value, rule.Action, rule.Argument, rule.On));
        Assert.Empty(page.Asked); // a theme starts no program
        page.Press(page.Switch, false);
        Assert.False(page.Rules[0].On);
        page.Click("AutomationsDelete");
        Assert.Empty(page.Rules);
    });

    [Fact]
    public void AnUnusableValueAddsNothing() => OnSta(() =>
    {
        var page = new Page();
        page.Pick("time", "theme");
        page.Named<TextBox>("AutomationsValue").Text = "noon";
        page.Click("AutomationsAdd");
        Assert.Empty(page.Rules);
    });

    [Fact]
    public void ARuleThatStartsSomethingIsConfirmedFirst() => OnSta(() =>
    {
        var page = new Page { Answer = false };
        page.Pick("focus", "open");
        page.Click("AutomationsAdd");
        Assert.Contains(@"C:\Apps\a.exe", Assert.Single(page.Asked));
        Assert.Empty(page.Rules);
        page.Answer = true;
        page.Click("AutomationsAdd");
        Assert.Equal(@"C:\Apps\a.exe", Assert.Single(page.Rules).Argument);
    });

    [Fact]
    public void AnImportedRuleSaysSoAndIsConfirmedWhenSwitchedOn() => OnSta(() =>
    {
        var page = new Page(new AutomationRule("a1a1a1a1", "Mine", "focus", "start", "open", @"C:\Apps\a.exe", Imported: true)) { Answer = false };
        Assert.Contains(page.All<TextBlock>(), t => t.Text == UiText.Get("AutomationsImported"));
        page.Press(page.Switch, true);
        Assert.Contains(@"C:\Apps\a.exe", Assert.Single(page.Asked));
        Assert.False(page.Rules[0].On);
        Assert.False(page.Switch.IsChecked);
        page.Answer = true;
        page.Press(page.Switch, true);
        Assert.Equal((true, false), (page.Rules[0].On, page.Rules[0].Imported));
        Assert.DoesNotContain(page.All<TextBlock>(), t => t.Text == UiText.Get("AutomationsImported"));
    });

    [Fact]
    public void TheLogShowsWhatRanAndCanBeEmptied() => OnSta(() =>
    {
        var page = new Page();
        page.Log.Add(new(new DateTime(2026, 3, 10, 8, 0, 0), "Morning", "done"));
        page.Refresh();
        Assert.Contains(page.All<TextBlock>(), t => t.Text.Contains("Morning"));
        page.Click("AutomationsClear");
        Assert.DoesNotContain(page.All<TextBlock>(), t => t.Text.Contains("Morning"));
    });

    [Fact]
    public void ThePlaceIsInSettings() => Assert.NotNull(FeaturePages.ById("Automations")!.Builder);
}
