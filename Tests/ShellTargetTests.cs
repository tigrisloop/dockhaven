using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>A shell:AppsFolder target becomes command-line text for explorer.exe, so it may not carry anything explorer reads as more than an id.</summary>
public class ShellTargetTests
{
    [Theory]
    [InlineData(@"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")]
    [InlineData(@"shell:AppsFolder\{6D809377-6AF0-444B-8957-A3773F02200E}\Some App (x86)\app.exe")]
    public void AnAppIdIsAccepted(string target)
    {
        Assert.True(InstalledApp.IsShellTarget(target));
        Assert.True(ShortcutPolicy.Allowed(target));
    }

    [Theory]
    [InlineData(@"shell:AppsFolder\App,/select,C:\Windows")]
    [InlineData(@"shell:AppsFolder\App"" /root,C:\")]
    [InlineData("shell:AppsFolder\\App\"")]
    [InlineData("shell:AppsFolder\\App\r\nsecond")]
    [InlineData("shell:AppsFolder\\App\0")]
    [InlineData("shell:AppsFolder\\App\t/e")]
    [InlineData(@"shell:AppsFolder\")]
    public void ATargetThatCouldSayMoreIsRefused(string target)
    {
        Assert.False(InstalledApp.IsShellTarget(target));
        Assert.False(ShortcutPolicy.Allowed(target));
    }
}
