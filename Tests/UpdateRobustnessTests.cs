using System.Diagnostics;
using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class UpdateRobustnessTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"%ProgramFiles%\Dockhaven")]
    [InlineData(@"relative\path")]
    [InlineData(42)]
    public void UnusableInstallLocationMeansNotThisScopeNotUnreadable(object? value)
    {
        var (directory, readable) = ReleaseUpdate.ParseInstallLocation(value);
        Assert.Null(directory);
        Assert.True(readable);
        // A healthy per-user install still resolves next to such a stale key.
        Assert.Equal(InstallScope.CurrentUser, ReleaseUpdate.ResolveInstallScope(@"C:\Users\T\Dockhaven\Dockhaven.exe",
            @"C:\Users\T\Dockhaven", directory, out _, true, readable));
    }

    [Fact]
    public void JunctionedInstallLocationStillMatchesTheRunningExecutable()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var real = Directory.CreateDirectory(Path.Combine(root.FullName, "real")).FullName;
            File.WriteAllText(Path.Combine(real, "Dockhaven.exe"), "x");
            var link = Path.Combine(root.FullName, "link");
            using (var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{real}\"")
                   { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
            { process.StandardOutput.ReadToEnd(); process.WaitForExit(); }
            Assert.True(Directory.Exists(link));

            Assert.Equal(InstallScope.CurrentUser, ReleaseUpdate.ResolveInstallScope(
                Path.Combine(real, "Dockhaven.exe"), link, null, out _));
            Assert.Equal(InstallScope.AllUsers, ReleaseUpdate.ResolveInstallScope(
                Path.Combine(link, "Dockhaven.exe"), null, real, out _));
        }
        finally
        {
            var link = Path.Combine(root.FullName, "link");
            if (Directory.Exists(link)) Directory.Delete(link); // removes the junction only
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void UninstallKeyUsesTheBuildAppIdOrTheProductionOne()
    {
        const string production = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{6B7D3F52-1C0E-4C8A-9D6B-5A1E2F7C9D10}_is1";
        Assert.Equal(production, ReleaseUpdate.UninstallKeyFor(null));
        Assert.Equal(production, ReleaseUpdate.UninstallKeyFor("not a guid"));
        Assert.EndsWith(@"\{11111111-2222-3333-4444-555555555555}_is1",
            ReleaseUpdate.UninstallKeyFor("11111111-2222-3333-4444-555555555555"));
    }

    [Theory]
    [InlineData("1.2.0", "1.2.0")]
    [InlineData("1.2.0-beta1", "1.2.0")]
    [InlineData("1.2.0-beta1+abc", "1.2.0")]
    [InlineData("1.2.0+abc", "1.2.0")]
    public void BuildVersionsWithSuffixesParse(string text, string expected)
    {
        Assert.True(ReleaseUpdate.TryParseBuildVersion(text, out var version));
        Assert.Equal(Version.Parse(expected), version);
    }

    [Fact]
    public void GarbageBuildVersionIsRejected() => Assert.False(ReleaseUpdate.TryParseBuildVersion("dev", out _));

    [Fact]
    public void ALateDockExitIsNotRecordedAsAFailedUpdate()
    {
        Assert.False(DeElevatedLauncher.ShouldRecordFailedVersion(parentExitedLate: true));
        Assert.True(DeElevatedLauncher.ShouldRecordFailedVersion(parentExitedLate: false));
    }

    [Fact]
    public async Task CleanupRemovesStagedFilesEvenWithoutAMarkerOrLockFile()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var staging = Directory.CreateDirectory(Path.Combine(folder.FullName, "standard-user"));
            var files = new[]
            {
                Path.Combine(staging.FullName, "Dockhaven-Setup.exe"),
                Path.Combine(folder.FullName, "Dockhaven.UpdateHelper.exe"),
                Path.Combine(folder.FullName, "Dockhaven.UpdateHelper.0123456789abcdef.exe")
            };
            foreach (var file in files) File.WriteAllText(file, "fixture");
            await DeElevatedLauncher.CleanStagedUpdateAsync(folder.FullName);
            Assert.All(files, file => Assert.False(File.Exists(file)));
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public async Task BackgroundFileWorkHoldsBackAnAutomaticUpdateUntilItFinishes()
    {
        var gate = new TaskCompletionSource<bool>();
        var running = Dockhaven.Files.FileOperations.Tracked(() => gate.Task);
        Assert.True(Dockhaven.Files.FileOperations.HasBackgroundWork);
        gate.SetResult(true);
        await running;
    }
}
