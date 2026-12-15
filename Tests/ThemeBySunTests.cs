using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class ThemeBySunTests
{
    private static readonly CityResult Baghdad = new("Baghdad", "Baghdad", "Iraq", "IQ", 33.3152, 44.3661);
    private static DateTime Utc(int h, int m = 0) => new(2026, 6, 21, h, m, 0, DateTimeKind.Utc);

    [Fact]
    public void IsOffByDefaultAndKeepsThePickedTheme()
    {
        var settings = new DockSettings();
        Assert.False(settings.ThemeBySun);
        Assert.Equal(AppTheme.Dark, AutoTheme.Effective(settings, Baghdad, Utc(9)));
        Assert.Equal(AppTheme.Light, AutoTheme.Effective(settings with { Theme = AppTheme.Light }, Baghdad, Utc(21)));
    }

    [Fact]
    public void FollowsTheSunWhenOn()
    {
        var on = new DockSettings { ThemeBySun = true };
        Assert.Equal(AppTheme.Light, AutoTheme.Effective(on, Baghdad, Utc(9)));   // 12:00 local
        Assert.Equal(AppTheme.Dark, AutoTheme.Effective(on, Baghdad, Utc(21)));   // 00:00 local
        Assert.Equal(AppTheme.Light, AutoTheme.Effective(on, Baghdad, Utc(16, 0))); // 19:00 local, sunset is at about 19:17
        Assert.Equal(AppTheme.Dark, AutoTheme.Effective(on, Baghdad, Utc(16, 40))); // 19:40 local
    }

    [Fact]
    public void WithNoCityThePickedThemeStays()
    {
        var on = new DockSettings { ThemeBySun = true, Theme = AppTheme.Light };
        Assert.Equal(AppTheme.Light, AutoTheme.Effective(on, null, Utc(21)));
    }

    [Fact]
    public void SettingsFilesFromOlderVersionsLoadWithTheSwitchOff()
    {
        var path = Path.Combine(Path.GetTempPath(), "dockhaven-sun-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{ "Theme": 1, "GlassQuality": 1 }""");
            var (settings, error) = new DockSettingsStore(path).Load();
            Assert.Null(error);
            Assert.False(settings.ThemeBySun);
            Assert.Equal(AppTheme.Light, settings.Theme);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TheSwitchSurvivesASaveAndLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), "dockhaven-sun-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new DockSettingsStore(path);
            Assert.Null(store.Save(new DockSettings { ThemeBySun = true }));
            Assert.True(new DockSettingsStore(path).Load().Item1.ThemeBySun);
        }
        finally { File.Delete(path); }
    }
}
