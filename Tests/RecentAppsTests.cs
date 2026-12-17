using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class RecentAppsTests
{
    private static readonly HashSet<string> None = new(StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void NewestFirstNoDuplicatesAndCapped()
    {
        var list = RecentApps.Seen([@"C:\a.exe", @"C:\b.exe"], [@"C:\B.exe", @"C:\c.exe"]);
        Assert.Equal([@"C:\B.exe", @"C:\c.exe", @"C:\a.exe"], list);
        var many = RecentApps.Seen(Enumerable.Range(0, 30).Select(i => $@"C:\{i}.exe"), []);
        Assert.Equal(RecentApps.Kept, many.Count);
    }

    [Fact]
    public void RunningPinnedAndUnusableAreNotShown()
    {
        var stored = new[] { @"C:\run.exe", @"C:\pin.exe", @"C:\gone.exe", @"C:\a.exe", @"C:\b.exe", @"C:\c.exe", @"C:\d.exe" };
        var shown = RecentApps.Visible(stored, new HashSet<string>([@"C:\run.exe"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([@"C:\pin.exe"], StringComparer.OrdinalIgnoreCase), p => p != @"C:\gone.exe");
        Assert.Equal([@"C:\a.exe", @"C:\b.exe", @"C:\c.exe"], shown);
    }

    [Fact]
    public void BadStoredValuesAreDropped()
    {
        var clean = RecentApps.Clean([null!, "", "  ", new string('x', 2000), @"C:\ok.exe"]);
        Assert.Equal([@"C:\ok.exe"], clean);
    }

    [Fact]
    public void OffByDefaultAndOldSettingsLoad()
    {
        var prefs = Preferences.Parse("{\"Size\":40}")!;
        Assert.False(prefs.RecentAppsSection);
        Assert.Empty(prefs.RecentApps);
    }
}
