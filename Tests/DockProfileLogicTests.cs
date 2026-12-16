using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class DockProfileLogicTests
{
    private static ProfileContext Ctx(string[]? displays = null, string? wifi = null, int h = 12, int m = 0) => new(displays ?? ["main"], wifi, new TimeSpan(h, m, 0));
    private static readonly DockProfile Work = new("Work", [new DockShortcut("Excel", @"C:\Program Files\Excel.exe")]);
    private static readonly DockProfile Home = new("Home", [new DockShortcut("Game", @"C:\Games\game.exe")]);

    [Theory]
    [InlineData("22:00-06:00", 23, 30, true)]
    [InlineData("22:00-06:00", 5, 0, true)]
    [InlineData("22:00-06:00", 12, 0, false)]
    [InlineData("09:00-17:00", 9, 0, true)]
    [InlineData("09:00-17:00", 17, 0, false)]
    [InlineData("nonsense", 12, 0, false)]
    [InlineData("09:00-09:00", 9, 0, false)]
    public void TimeRanges(string range, int h, int m, bool expected) => Assert.Equal(expected, DockProfileLogic.InRange(range, new TimeSpan(h, m, 0)));

    [Fact]
    public void RulesMatchDisplayWifiAndTime()
    {
        Assert.True(DockProfileLogic.Matches(new("Work", "display", "dell-27"), Ctx(["main", "dell-27"])));
        Assert.False(DockProfileLogic.Matches(new("Work", "display", "dell-27"), Ctx()));
        Assert.True(DockProfileLogic.Matches(new("Home", "wifi", "HomeNet"), Ctx(wifi: "HomeNet")));
        Assert.False(DockProfileLogic.Matches(new("Home", "wifi", "HomeNet"), Ctx(wifi: "homenet")));
        Assert.False(DockProfileLogic.Matches(new("Home", "wifi", "HomeNet"), Ctx(wifi: null)));
        Assert.False(DockProfileLogic.Matches(new("Home", "magic", "x"), Ctx()));
    }

    [Fact]
    public void FirstMatchingRuleWins() =>
        Assert.Equal("Work", DockProfileLogic.Choose([new("Work", "time", "09:00-17:00"), new("Home", "time", "08:00-20:00")], [Work, Home], Ctx(h: 10)));

    [Fact]
    public void ARuleForAMissingProfileIsIgnored() =>
        Assert.Null(DockProfileLogic.Choose([new("Gone", "time", "00:00-23:59")], [Work], Ctx()));

    [Fact]
    public void DecideActsOnlyWhenTheRulesAnswerChanges()
    {
        var rules = new[] { new ProfileRule("Work", "time", "09:00-17:00") };
        var s = new DockProfileSettings(true, "Home", [Work, Home], rules);
        Assert.Equal("Work", DockProfileLogic.Decide(s, Ctx(h: 10), out var last));
        Assert.Equal("Work", last);
        // The user picked Home by hand while the rule still says Work: nothing changes until the answer changes.
        Assert.Null(DockProfileLogic.Decide(s with { Active = "Home", LastAuto = "Work" }, Ctx(h: 11), out _));
        // Later the rule stops matching and then matches again: that is a new trigger.
        Assert.Null(DockProfileLogic.Decide(s with { Active = "Home", LastAuto = "Work" }, Ctx(h: 18), out var afterWork));
        Assert.Equal("", afterWork);
        Assert.Equal("Work", DockProfileLogic.Decide(s with { Active = "Home", LastAuto = "" }, Ctx(h: 9), out _));
    }

    [Fact]
    public void OffMeansNothingHappens() =>
        Assert.Null(DockProfileLogic.Decide(new DockProfileSettings(false, "Home", [Work, Home], [new("Work", "time", "00:00-23:59")]), Ctx(), out _));

    [Fact]
    public void SwitchingSavesTheOldPinsAndNeverDeletesAProfile()
    {
        var s = new DockProfileSettings(true, "Home", [Home, Work], []);
        var current = new[] { new DockShortcut("Game", @"C:\Games\game.exe"), new DockShortcut("New", @"C:\new.exe") };
        var (next, load) = DockProfileLogic.Switch(s, current, "Work");
        Assert.Equal("Work", next.Active);
        Assert.Equal(["Excel"], load.Select(x => x.Name));
        Assert.Equal(2, next.Profiles!.Count);
        Assert.Equal(["Game", "New"], next.Profiles!.First(p => p.Name == "Home").Shortcuts!.Select(x => x.Name));
    }

    [Fact]
    public void SwitchingFromNoProfileKeepsTheCurrentPinsInANamedOne()
    {
        var (next, load) = DockProfileLogic.Switch(new DockProfileSettings(true, "", [Work], []), [new DockShortcut("A", @"C:\a.exe")], "Work");
        Assert.Equal(["Excel"], load.Select(x => x.Name));
        Assert.Equal("Work", next.Active);
    }

    [Fact]
    public void CleanRemovesUnsafeShortcutsCommandLinesAndOrphanRules()
    {
        var dirty = new DockProfileSettings(true, "Nope",
            [new("Work", [new DockShortcut("ok", @"C:\a.exe", "--evil"), new DockShortcut("bad", @"C:\a.bat"), new DockShortcut("rel", "calc.exe")]), new("Work", []), new("  ", [])],
            [new("Work", "wifi", "Net"), new("Ghost", "wifi", "Net"), new("Work", "ftp", "x"), new("Work", "wifi", "")]);
        var clean = DockProfileLogic.Clean(dirty);
        Assert.Single(clean.Profiles!);
        Assert.Equal(["ok"], clean.Profiles![0].Shortcuts!.Select(s => s.Name));
        Assert.All(clean.Profiles[0].Shortcuts!, s => Assert.Null(s.Arguments));
        Assert.Single(clean.Rules!);
        Assert.Equal("", clean.Active);
    }

    [Fact]
    public void CleanCapsTheNumberOfProfiles() =>
        Assert.Equal(12, DockProfileLogic.Clean(new(true, "", Enumerable.Range(0, 40).Select(i => new DockProfile("P" + i)).ToList())).Profiles!.Count);
}
