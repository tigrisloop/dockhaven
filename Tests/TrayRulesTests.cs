using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class TrayRulesTests
{
    private static readonly DateTime Now = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void KeyPrefersTheGuidThenThePath()
    {
        var guid = Guid.Parse("11111111-2222-3333-4444-555555555555");
        Assert.Equal("guid:11111111-2222-3333-4444-555555555555", TrayRules.KeyOf(guid, @"C:\A.exe"));
        Assert.Equal(@"path:c:\a.exe", TrayRules.KeyOf(null, @"C:\A.exe "));
        Assert.Equal(@"path:c:\a.exe", TrayRules.KeyOf(Guid.Empty, @"C:\A.exe"));
        Assert.Null(TrayRules.KeyOf(null, " "));
    }

    [Fact]
    public void UnknownIconsGetTheDefaultAndKnownOnesTheirRule()
    {
        var rules = new Dictionary<string, TrayRule> { [@"path:c:\a.exe"] = TrayRule.Overflow };
        Assert.Equal(TrayRule.Overflow, TrayRules.RuleFor(rules, TrayRule.Show, @"path:c:\a.exe"));
        Assert.Equal(TrayRule.OnChange, TrayRules.RuleFor(rules, TrayRule.OnChange, @"path:c:\b.exe"));
        Assert.Equal(TrayRule.Show, TrayRules.RuleFor(rules, (TrayRule)42, null));
    }

    [Fact]
    public void OnChangeShowsOnlyForTheWindowAfterAChange()
    {
        Assert.True(TrayRules.Shown(TrayRule.Show, DateTime.MinValue, Now));
        Assert.False(TrayRules.Shown(TrayRule.Overflow, Now, Now));
        Assert.True(TrayRules.Shown(TrayRule.OnChange, Now.AddSeconds(-5), Now));
        Assert.False(TrayRules.Shown(TrayRule.OnChange, Now.AddSeconds(-13), Now));
    }

    [Fact]
    public void RuleCycleVisitsAllThree()
    {
        var rule = TrayRule.Show;
        var seen = new HashSet<TrayRule>();
        for (var i = 0; i < 3; i++) { seen.Add(rule); rule = TrayRules.Next(rule); }
        Assert.Equal(3, seen.Count);
        Assert.Equal(TrayRule.Show, rule);
    }

    [Fact]
    public void CleanDropsBadKeysValuesAndExtraRules()
    {
        var input = new Dictionary<string, TrayRule>
        {
            ["guid:a"] = TrayRule.Show, ["path:x"] = (TrayRule)9, ["other:z"] = TrayRule.Show, [""] = TrayRule.Show,
            ["path:" + new string('a', 400)] = TrayRule.Show
        };
        for (var i = 0; i < 600; i++) input["path:" + i] = TrayRule.Overflow;
        var clean = TrayRules.Clean(input);
        Assert.Equal(TrayRules.MaxRules, clean.Count);
        Assert.False(clean.ContainsKey("path:x"));
        Assert.False(clean.ContainsKey("other:z"));
    }

    [Fact]
    public void SearchNeedsEveryWordInSomeField()
    {
        Assert.True(TrayRules.Matches("dis cord", "Discord", "voice chat"));
        Assert.True(TrayRules.Matches("", "x"));
        Assert.False(TrayRules.Matches("dis zoom", "Discord", "voice chat"));
        Assert.True(TrayRules.Matches("CHAT", null, "voice chat"));
    }

    [Fact]
    public void OldSettingsHaveNoRulesAndShowByDefault()
    {
        var prefs = Preferences.Parse("{\"Size\":40}")!;
        Assert.Empty(prefs.TrayRules);
        Assert.Equal(TrayRule.Show, prefs.TrayDefaultRule);
    }
}
