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

