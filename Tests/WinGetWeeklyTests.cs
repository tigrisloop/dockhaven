using System.IO;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public sealed class WinGetWeeklyTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void DueAfterAWeekAndWhenTheClockWentBack()
    {
        Assert.True(WinGetWeekly.Due(null, Now));
        Assert.True(WinGetWeekly.Due(Now.AddDays(-7), Now));
        Assert.False(WinGetWeekly.Due(Now.AddDays(-6), Now));
        Assert.True(WinGetWeekly.Due(Now.AddDays(30), Now));
    }

    [Fact]
    public void ThereIsATimerOnlyWhileItIsOn() => Sta.Run(() =>
    {
        var weekly = new WinGetWeekly(() => null, _ => { }, () => false, () => Task.CompletedTask, () => Now);
        Assert.False(weekly.Running);
        weekly.Apply(true);
        weekly.Apply(true);
        Assert.True(weekly.Running);
        weekly.Apply(false);
        Assert.False(weekly.Running);
    });

    [Fact]
    public async Task ChecksOnceWhenDueAndNotWhileNothingCanBeSeen()
    {
        DateTime? last = null;
        var checks = 0;
        var hidden = true;
        var weekly = new WinGetWeekly(() => last, at => last = at, () => hidden, () => { checks++; return Task.CompletedTask; }, () => Now);
        await weekly.Tick();
        Assert.Equal((0, (DateTime?)null), (checks, last));
        hidden = false;
        await weekly.Tick();
        await weekly.Tick();
        Assert.Equal((1, (DateTime?)Now), (checks, last));
    }

    [Fact]
    public void ARestoreNeverSwitchesTheWeeklyCheckOn()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-f38").FullName;
        var file = Path.Combine(folder, "feature-settings.json");
        var backup = new Dictionary<string, byte[]> { ["feature-settings.json"] = "{\"AppUpdates\":{\"Weekly\":true}}"u8.ToArray() };
        SettingsBackup.Restore(folder, backup);
        Assert.DoesNotContain("\"Weekly\"", File.ReadAllText(file));
        File.WriteAllText(file, "{\"AppUpdates\":{\"Weekly\":true}}");
        SettingsBackup.Restore(folder, backup);
        Assert.Contains("\"Weekly\": true", File.ReadAllText(file)); // this PC's own choice stays
        Directory.Delete(folder, recursive: true);
    }
}
