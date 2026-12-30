using System.IO;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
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
        var weekly = new WinGetWeekly(() => null, _ => { }, () => false, () => Task.FromResult(true), () => Now);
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
        var weekly = new WinGetWeekly(() => last, at => last = at, () => hidden, () => { checks++; return Task.FromResult(true); }, () => Now);
        await weekly.Tick();
        Assert.Equal((0, (DateTime?)null), (checks, last));
        hidden = false;
        await weekly.Tick();
        await weekly.Tick();
        Assert.Equal((1, (DateTime?)Now), (checks, last));
    }

    [Fact]
    public async Task AFailedCheckIsDueAgainAfterADay()
    {
        DateTime? last = null;
        var weekly = new WinGetWeekly(() => last, at => last = at, () => false, () => Task.FromResult(false), () => Now);
        await weekly.Tick();
        Assert.False(WinGetWeekly.Due(last, Now.AddHours(23)));
        Assert.True(WinGetWeekly.Due(last, Now.AddDays(1)));
    }

    [Theory]
    [InlineData(0, true, "AppUpdatesFound", false)]
    [InlineData(WinGetUpdates.SourceAgreements, true, "AppUpdatesTermsWaiting", false)]
    [InlineData(1, false, null, true)]
    public async Task ACheckReadsTheExitCode(int code, bool done, string? told, bool logged)
    {
        var said = new List<string>();
        var log = new List<string>();
        var result = await WinGetWeekly.Look((args, _) =>
        {
            Assert.DoesNotContain("--accept-source-agreements", args);
            return Task.FromResult((code, "Name Id Version Available\n-----\nTool Vendor.Tool 1.0 2.0"));
        }, said.Add, log.Add);
        Assert.Equal(done, result);
        Assert.Equal(told is null ? [] : new[] { string.Format(UiText.Get(told), 1) }, said);
        Assert.Equal(logged, log.Count == 1);
        if (logged) Assert.Contains("0x00000001", log[0]);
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
