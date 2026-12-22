using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class UpdateElevationTests
{
    [Theory]
    [InlineData(@"C:\Program Files\Dockhaven\Dockhaven.exe", @"C:\Users\Test\Dockhaven", @"C:\Program Files\Dockhaven", (int)InstallScope.AllUsers)]
    [InlineData(@"C:\Users\Test\Dockhaven\Dockhaven.exe", @"c:\users\test\dockhaven\", @"C:\Program Files\Dockhaven", (int)InstallScope.CurrentUser)]
    public void PreservesTheScopeOfTheMatchingRegistration(string exe, string user, string machine, int expectedScope)
    {
        var scope = ReleaseUpdate.ResolveInstallScope(exe, user, machine, out bool ambiguous);
        Assert.False(ambiguous);
        Assert.Equal((InstallScope)expectedScope, scope);
    }

    [Fact]
    public void IgnoresRegistrationsThatDoNotOwnTheRunningExecutable() =>
        Assert.Null(ReleaseUpdate.ResolveInstallScope(@"C:\Elsewhere\Dockhaven.exe", "Elsewhere", @"C:\Program Files\Dockhaven", out _));

    [Theory]
    [InlineData(@"C:\Test")]
    [InlineData(@"c:\test\")]
    [InlineData(@"c:\test\..\test")]
    public void DualRegistrationsForTheRunningCopyAreAmbiguous(string machine)
    {
        Assert.Null(ReleaseUpdate.ResolveInstallScope(@"C:\Test\Dockhaven.exe", @"C:\Test", machine, out bool ambiguous));
        Assert.True(ambiguous);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void UnreadableRegistrationDisablesUpdates(bool userReadable, bool machineReadable)
    {
        const string directory = @"C:\Dockhaven";
        Assert.Null(ReleaseUpdate.ResolveInstallScope(directory + @"\Dockhaven.exe", directory, directory,
            out _, userReadable, machineReadable));
    }
}
