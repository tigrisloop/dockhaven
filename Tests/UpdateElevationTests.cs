using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class UpdateElevationTests
{
    [Theory]
    [InlineData(false, null, null, (int)LaunchDecision.UseExistingPath)]
    [InlineData(true, "S-1", "S-1", (int)LaunchDecision.UseShellUser)]
    [InlineData(true, "S-1", null, (int)LaunchDecision.RefuseNoShell)]
    [InlineData(true, null, "S-1", (int)LaunchDecision.RefuseUserMismatch)]
    [InlineData(true, "S-1", "S-2", (int)LaunchDecision.RefuseUserMismatch)]
    [InlineData(false, "S-1", "S-2", (int)LaunchDecision.UseExistingPath)]
    [InlineData(true, null, null, (int)LaunchDecision.RefuseNoShell)]
    [InlineData(true, "S-1", "s-1", (int)LaunchDecision.RefuseUserMismatch)]
    public void LaunchDecisionRequiresTheSameUser(bool elevated, string? user, string? shell, int expected) =>
        Assert.Equal((LaunchDecision)expected, DeElevatedLauncher.Decide(elevated, user, shell));

    [Theory]
    [InlineData("S-1", 2, 3, false, true)]
    [InlineData("S-2", 2, 3, false, false)]
    [InlineData("S-1", 1, 3, false, false)]
    [InlineData("S-1", 2, 4, false, false)]
    [InlineData("S-1", 2, 3, true, false)]
    public void LaunchTokenMustMatchTheStandardLogon(string user, int session, long logon, bool elevated, bool expected) =>
        Assert.Equal(expected, DeElevatedLauncher.IsSameStandardLogon("S-1", 2, 3, user, session, logon, elevated));

    [Theory]
    [InlineData(@"C:\Program Files\Dockhaven\Dockhaven.exe", @"C:\Users\Test\Dockhaven", @"C:\Program Files\Dockhaven", "/ALLUSERS")]
    [InlineData(@"C:\Users\Test\Dockhaven\Dockhaven.exe", @"c:\users\test\dockhaven\", @"C:\Program Files\Dockhaven", "/CURRENTUSER")]
    [InlineData(@"C:\Test\Dockhaven.exe", @"C:\Test", @"C:\Test", "/ALLUSERS")]
    public void PreservesTheScopeOfTheMatchingRegistration(string exe, string user, string machine, string expectedFlag)
    {
        var scope = ReleaseUpdate.ResolveInstallScope(exe, user, machine);
        Assert.NotNull(scope);
        var directory = Path.GetDirectoryName(exe)!;
        var arguments = DeElevatedLauncher.InstallerArguments(directory, scope.Value);
        Assert.Contains(expectedFlag, arguments);
        Assert.DoesNotContain(expectedFlag == "/ALLUSERS" ? "/CURRENTUSER" : "/ALLUSERS", arguments);
        Assert.Contains($"/DIR={directory}", arguments);
    }

    [Fact]
    public void IgnoresRegistrationsThatDoNotOwnTheRunningExecutable() =>
        Assert.Null(ReleaseUpdate.ResolveInstallScope(@"C:\Portable\Dockhaven.exe", "Portable", @"C:\Program Files\Dockhaven"));

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void UnreadableRegistrationDisablesUpdates(bool userReadable, bool machineReadable)
    {
        const string directory = @"C:\Dockhaven";
        Assert.Null(ReleaseUpdate.ResolveInstallScope(directory + @"\Dockhaven.exe", directory, directory,
            userReadable, machineReadable));
    }

    [Theory]
    [InlineData(false, false, null, false)]
    [InlineData(false, true, 5, false)]
    [InlineData(true, false, null, false)]
    [InlineData(true, true, 0, false)]
    [InlineData(true, true, null, true)]
    [InlineData(true, true, 5, true)]
    [InlineData(true, true, 3010, true)]
    public void RestartsAfterAnAuthorizedShutdownOnlyIfSetupFailed(
        bool authorized, bool exited, int? setupExitCode, bool expected) =>
        Assert.Equal(expected, DeElevatedLauncher.ShouldRecoverUpdate(authorized, exited, setupExitCode));

    [Fact]
    public void InstallerArgumentsQuoteSpacesQuotesAndTrailingSlashes()
    {
        var command = DeElevatedLauncher.BuildCommandLine(@"C:\Update Files\setup.exe",
            ["/SILENT", @"/DIR=C:\Program Files\Dockhaven\", "say \"hi\"", ""]);
        Assert.Equal("\"C:\\Update Files\\setup.exe\" /SILENT /DIR=\"C:\\Program Files\\Dockhaven\\\\\" \"say \\\"hi\\\"\" \"\"", command);
    }

    [Theory]
    [InlineData(null, true, true, false)]
    [InlineData("ready", true, true, false)]
    [InlineData("commit", false, true, false)]
    [InlineData("commit", true, false, false)]
    [InlineData("commit", true, true, true)]
    public void InstallerRequiresCommittedShutdownAndTheOriginalShell(string? request, bool exited, bool shell, bool expected) =>
        Assert.Equal(expected, DeElevatedLauncher.CanRunInstaller(request, exited, shell));

    [Theory]
    [InlineData("1.1.6", 0, true)]
    [InlineData("1.1.5", 0, false)]
    [InlineData("1.1.6", 11, false)]
    [InlineData("1.1.6", -1, false)]
    public void RestartMarkerMustBeRecentExactAndUnconsumed(string running, int minutes, bool expected)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var now = DateTimeOffset.UtcNow;
            DeElevatedLauncher.WriteMarker(folder.FullName, new Version(1, 1, 6), now.AddMinutes(-minutes));
            Assert.Equal(expected, DeElevatedLauncher.TakeMarker(folder.FullName, Version.Parse(running), now));
            Assert.False(DeElevatedLauncher.TakeMarker(folder.FullName, new Version(1, 1, 6), now));
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void OrdinaryRestartAfterFailedSetupDoesNotReportAnUpdate()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
            var installed = new Version(1, 1, 5);
            var offered = new Version(1, 1, 6);
            DeElevatedLauncher.WriteMarker(folder.FullName, offered, now);

            Assert.False(DeElevatedLauncher.TakeMarker(folder.FullName, installed, now.AddMinutes(1)));
            Assert.False(DeElevatedLauncher.TakeMarker(folder.FullName, offered, now.AddMinutes(2)));

            DeElevatedLauncher.WriteMarker(folder.FullName, offered, now.AddMinutes(3));
            Assert.True(DeElevatedLauncher.TakeMarker(folder.FullName, offered, now.AddMinutes(4)));
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void ConsumingAMarkerLeavesTheDirectoryReadyForAnotherUpdate()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
            var version = new Version(1, 1, 6);
            DeElevatedLauncher.WriteMarker(folder.FullName, version, now);

            Assert.True(DeElevatedLauncher.TakeMarker(folder.FullName, version, now));
            Assert.False(DeElevatedLauncher.TakeMarker(folder.FullName, version, now));
            Assert.Empty(folder.EnumerateFileSystemInfos());

            DeElevatedLauncher.WriteMarker(folder.FullName, version, now.AddMinutes(1));
            Assert.True(DeElevatedLauncher.TakeMarker(folder.FullName, version, now.AddMinutes(1)));
            Assert.False(DeElevatedLauncher.TakeMarker(folder.FullName, version, now.AddMinutes(1)));
            Assert.Empty(folder.EnumerateFileSystemInfos());
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void MalformedMarkerIsConsumed()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string marker = Path.Combine(folder.FullName, "elevated-update.flag");
            File.WriteAllText(marker, "invalid");
            Assert.False(DeElevatedLauncher.TakeMarker(folder.FullName, new Version(1, 1, 6), DateTimeOffset.UtcNow));
            Assert.False(File.Exists(marker));
        }
        finally { folder.Delete(recursive: true); }
    }
}

