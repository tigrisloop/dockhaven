using Xunit;

namespace Dockhaven.Tests;

public sealed class StartupTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\Dockhaven\\Dockhaven.exe\"", true)]
    [InlineData("\"c:\\program files\\dockhaven\\dockhaven.exe\" --startup", true)]
    [InlineData("\"D:\\Elsewhere\\Dockhaven.exe\"", false)]
    [InlineData("\"C:\\Program Files\\Dockhaven\\Dockhaven.exe\" --files", false)]
    [InlineData(null, false)]
    public void ReadsStartupEntryForThisInstallation(string? command, bool expected)
    {
        Assert.Equal(expected, Preferences.IsCurrentStartupCommand(command, @"C:\Program Files\Dockhaven\Dockhaven.exe"));
    }
}
