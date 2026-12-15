using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class AppRulesTests
{
    private const string Chrome = @"C:\Apps\game.exe";

    private static TrackedWindow Window(string? path = Chrome, string? appId = null) => new(1, "w", path, AppId: appId);

    private static Dictionary<string, AppWindowRule> Rules(params (string Key, AppWindowRule Rule)[] rules) =>
        new(rules.ToDictionary(r => r.Key, r => r.Rule), StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void RulesFromOlderVersionsLoadWithTheNewOnesOff()
    {
        var prefs = Preferences.Parse("""{ "WindowRules": { "C:\\Apps\\game.exe": { "Display": "\\\\.\\DISPLAY2", "Maximize": true } } }""")!;
        var rule = prefs.WindowRules[Chrome];
        Assert.Equal("\\\\.\\DISPLAY2", rule.Display);
        Assert.True(rule.Maximize);
        Assert.False(rule.HideFromDock);
        Assert.False(rule.AutoHideInFront);
    }

    [Fact]
    public void EmptyAndNullRulesInAHandEditedFileAreDropped()
    {
        var prefs = Preferences.Parse("""{ "WindowRules": { "a.exe": null, "b.exe": {}, "c.exe": { "HideFromDock": true } } }""")!;
        Assert.Equal(["c.exe"], prefs.WindowRules.Keys);
    }

    [Fact]
    public void RulesSurviveASaveAndLoad()
    {
        var rules = Rules((Chrome, new AppWindowRule(HideFromDock: true, AutoHideInFront: true)));
        var json = System.Text.Json.JsonSerializer.Serialize(new { WindowRules = rules });
        var back = Preferences.Parse(json)!.WindowRules[Chrome];
        Assert.True(back.HideFromDock);
        Assert.True(back.AutoHideInFront);
        Assert.False(back.IsEmpty);
    }

    [Fact]
    public void AWindowIsMatchedByProgramPathIgnoringCase()
    {
        var rules = Rules((Chrome.ToUpperInvariant(), new AppWindowRule(HideFromDock: true)));
        Assert.True(AppRules.HiddenFromDock(rules, Window()));
        Assert.False(AppRules.HiddenFromDock(rules, Window(@"C:\Apps\other.exe")));
        Assert.False(AppRules.HidesDockInFront(rules, Window()));
    }

    [Fact]
    public void AStoreOrWebAppIsMatchedByItsAppId()
    {
        var key = InstalledApp.ShellPrefix + "Contoso.App_123!App";
        var rules = Rules((key, new AppWindowRule(AutoHideInFront: true)));
        Assert.True(AppRules.HidesDockInFront(rules, Window(@"C:\Windows\System32\ApplicationFrameHost.exe", "Contoso.App_123!App")));
        Assert.False(AppRules.HidesDockInFront(rules, Window(@"C:\Windows\System32\ApplicationFrameHost.exe", "Other.App")));
        Assert.False(AppRules.HidesDockInFront(rules, null));
    }

    [Fact]
    public void ARuleWithNothingSetIsRemovedInsteadOfSaved()
    {
        var rules = Rules((Chrome, new AppWindowRule(HideFromDock: true)));
        AppRules.Set(rules, Chrome, new AppWindowRule(HideFromDock: true) with { HideFromDock = false });
        Assert.Empty(rules);
        AppRules.Set(rules, Chrome, new AppWindowRule(Maximize: true));
        Assert.Single(rules);
        Assert.True(AppRules.AnyHidesDockInFront(Rules((Chrome, new AppWindowRule(AutoHideInFront: true)))));
        Assert.False(AppRules.AnyHidesDockInFront(rules));
    }

    [Fact]
    public void APlacementOnlyRuleStillPlacesAndDoesNotHide()
    {
        var rule = new AppWindowRule("\\\\.\\DISPLAY1", true);
        var rules = Rules((Chrome, rule));
        Assert.False(AppRules.HiddenFromDock(rules, Window()));
        Assert.Equal(rule, AppRules.Find(rules, Window()));
    }
}
