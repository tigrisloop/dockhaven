using System.IO;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The one place that runs something as administrator. No test starts a tool or shows a prompt.</summary>
public sealed class ElevatedToolTests
{
    private const string Device = @"PCI\VEN_8086&DEV_2723&SUBSYS_00848086&REV_1A\3&11583659&0&FB";
    private static readonly string[] Restart = ["/restart-device", Device];

    [Theory]
    [InlineData("reg.exe", "delete", @"HKLM\SOFTWARE\Example App", "/f")]
    [InlineData("schtasks.exe", "/Change", "/TN", @"\Example\Updater", "/DISABLE")]
    [InlineData("pnputil.exe", "/restart-device", Device)]
    public void TheThreeToolsStartFromSystem32AsAdministratorWithSeparateArguments(string tool, params string[] arguments)
    {
        var info = ElevatedTool.StartInfo(tool, arguments)!;

        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), tool), info.FileName, ignoreCase: true);
        Assert.Equal(arguments, info.ArgumentList);
        Assert.Equal("", info.Arguments);
        Assert.Equal("runas", info.Verb);
        Assert.True(info.UseShellExecute);
        Assert.Equal(Environment.SystemDirectory, info.WorkingDirectory);
    }

    [Theory]
    [InlineData("cmd.exe")]
    [InlineData("powershell.exe")]
    [InlineData("msiexec.exe")]
    [InlineData("Dockhaven.exe")]
    [InlineData("reg")]
    [InlineData("REG.EXE ")]
    [InlineData(@"C:\Windows\System32\reg.exe")]
    [InlineData(@"C:\Temp\pnputil.exe")]
    [InlineData(@"..\reg.exe")]
    [InlineData("")]
    public void AnyOtherProgramIsRefused(string tool) => Assert.Null(ElevatedTool.StartInfo(tool, Restart));

    private const string Approved = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    [Theory]
    [InlineData("delete", @"HKLM\SOFTWARE\Example", "/f")]
    [InlineData("delete", @"HKLM\Software\Example Co\Example App", "/f", "/reg:64")]
    [InlineData("delete", @"HKLM\SOFTWARE\WOW6432Node\Example", "/f", "/reg:32")]
    [InlineData("delete", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{90160000-008C}_is1", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Example App 2.0", "/f")]
    [InlineData("add", Approved + "Run", "/v", "Example App", "/t", "REG_BINARY", "/d", "030000000000000000000000", "/f")]
    [InlineData("add", Approved + "Run32", "/v", @"C:\Tools\a.exe", "/t", "REG_BINARY", "/d", "020000000000000000000000", "/f")]
    [InlineData("add", Approved + "StartupFolder", "/v", "مثال.lnk", "/t", "REG_BINARY", "/d", "0300000000ABCDEF01234567", "/f")]
    [InlineData("delete", Approved + "Run", "/v", "Example App", "/f")]
    [InlineData("delete", Approved + "Run32", "/v", @"C:\Tools\a.exe", "/f")]
    [InlineData("delete", Approved + "StartupFolder", "/v", "مثال.lnk", "/f")]
    public void RegTakesItsShapes(params string[] arguments) => Assert.NotNull(ElevatedTool.StartInfo("reg.exe", arguments));

    [Theory]
    // other verbs and switches
    [InlineData]
    [InlineData("import", @"C:\Temp\x.reg")]
    [InlineData("query", @"HKLM\SOFTWARE\Example")]
    [InlineData("delete", @"HKLM\SOFTWARE\Example")]
    [InlineData("DELETE", @"HKLM\SOFTWARE\Example", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Example", "/va", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Example", "/f", "/reg:16")]
    [InlineData("delete", @"HKLM\SOFTWARE\Example", "/f", "/reg:32", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Example /f")]
    // keys that are not a program's own
    [InlineData("delete", "HKLM", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\WOW6432Node", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Microsoft", "/f")]
    [InlineData("delete", @"HKLM\software\microsoft\Windows NT", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\App\Sub", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\WOW6432Node\WOW6432Node\Microsoft", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\WowAA32Node\Microsoft", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Classes\CLSID", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Policies\Example", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Clients\StartMenuInternet", "/f")]
    [InlineData("delete", @"HKLM\SYSTEM\CurrentControlSet", "/f")]
    [InlineData("delete", @"HKCU\SOFTWARE\Example", "/f")]
    [InlineData("delete", @"HKEY_LOCAL_MACHINE\SOFTWARE\Example", "/f")]
    [InlineData("delete", @"\\other-pc\HKLM\SOFTWARE\Example", "/f")]
    // keys written to mean something else
    [InlineData("delete", @"HKLM\SOFTWARE\\Example", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Example\", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Example\..\Microsoft", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Microsoft ", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\*", "/f")]
    [InlineData("delete", "HKLM\\SOFTWARE\\Example\" /f", "/f")]
    [InlineData("delete", "HKLM\\SOFTWARE\\Exam\nple", "/f")]
    [InlineData("delete", "HKLM\\SOFTWARE\\Exam\u202Eple", "/f")]
    [InlineData("delete", "HKLM\\SOFTWARE\\Exam\0ple", "/f")]
    [InlineData("delete", "HKLM\\SOFTWARE\\Example\u00A0/reg:32", "/f")]
    [InlineData("add", Approved + "Run", "/v", "a\u2003b", "/t", "REG_BINARY", "/d", "030000000000000000000000", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Khronos", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\WOW6432Node\khronos", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\OpenSSH", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Setup", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\DefaultUserEnvironment", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\SyncIntegrationClients", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\IM Providers", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\MozillaPlugins", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\dotnet", "/f")]
    // StartupApproved and nothing else, one value of twelve bytes
    [InlineData("add", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "/v", "x", "/t", "REG_BINARY", "/d", "030000000000000000000000", "/f")]
    [InlineData("add", Approved + "Run\\Sub", "/v", "x", "/t", "REG_BINARY", "/d", "030000000000000000000000", "/f")]
    [InlineData("add", Approved + "Run", "/v", "x", "/t", "REG_SZ", "/d", "030000000000000000000000", "/f")]
    [InlineData("add", Approved + "Run", "/v", "x", "/t", "REG_BINARY", "/d", "03", "/f")]
    [InlineData("add", Approved + "Run", "/v", "x", "/t", "REG_BINARY", "/d", "0300000000000000000000zz", "/f")]
    [InlineData("add", Approved + "Run", "/v", "x", "/t", "REG_BINARY", "/d", "030000000000000000000000\n", "/f")]
    [InlineData("add", Approved + "Run", "/v", "", "/t", "REG_BINARY", "/d", "030000000000000000000000", "/f")]
    [InlineData("add", Approved + "Run", "/v", "/ve", "/t", "REG_BINARY", "/d", "030000000000000000000000", "/f")]
    [InlineData("add", Approved + "Run", "/v", "a\\", "/t", "REG_BINARY", "/d", "030000000000000000000000", "/f")]
    [InlineData("add", Approved + "Run", "/v", "a\"b", "/t", "REG_BINARY", "/d", "030000000000000000000000", "/f")]
    [InlineData("add", Approved + "Run", "/v", "x", "/t", "REG_BINARY", "/d", "030000000000000000000000")]
    // one value of StartupApproved may go, never a key, another place's value or every value
    [InlineData("delete", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "/v", "x", "/f")]
    [InlineData("delete", @"HKLM\SOFTWARE\Example", "/v", "x", "/f")]
    [InlineData("delete", Approved + "Run\\Sub", "/v", "x", "/f")]
    [InlineData("delete", Approved + "Run", "/f")]
    [InlineData("delete", Approved + "Run", "/va", "/f")]
    [InlineData("delete", Approved + "Run", "/v", "", "/f")]
    [InlineData("delete", Approved + "Run", "/v", "/va", "/f")]
    [InlineData("delete", Approved + "Run", "/v", "a\"b", "/f")]
    [InlineData("delete", Approved + "Run", "/v", "x")]
    public void RegRefusesEveryOtherShape(params string[] arguments) => Assert.Null(ElevatedTool.StartInfo("reg.exe", arguments));

    [Theory]
    [InlineData("/Change", "/TN", @"\Example", "/ENABLE")]
    [InlineData("/Change", "/TN", @"\Example Co\Update task {1F2E}", "/DISABLE")]
    [InlineData("/Change", "/TN", @"\Microsoft\Office\Office Automatic Updates 2.0", "/DISABLE")]
    public void SchtasksOnlySwitchesATaskOnOrOff(params string[] arguments) => Assert.NotNull(ElevatedTool.StartInfo("schtasks.exe", arguments));

    [Theory]
    [InlineData("/Create", "/TN", @"\Example", "/TR", "cmd.exe", "/SC", "ONLOGON")]
    [InlineData("/Delete", "/TN", @"\Example", "/F")]
    [InlineData("/Run", "/TN", @"\Example")]
    [InlineData("/Change", "/TN", @"\Example", "/TR", "cmd.exe")]
    [InlineData("/Change", "/TN", @"\Example", "/DISABLE", "/RU", "SYSTEM")]
    [InlineData("/Change", "/TN", "Example", "/DISABLE")]
    [InlineData("/Change", "/TN", @"\", "/DISABLE")]
    [InlineData("/Change", "/TN", @"\Example\", "/DISABLE")]
    [InlineData("/Change", "/TN", @"\*", "/DISABLE")]
    [InlineData("/Change", "/TN", "\\Exam\u3000ple", "/DISABLE")]
    [InlineData("/Change", "/TN", "\\a\" /TR \"b", "/DISABLE")]
    [InlineData("/Change", "/TN", @"\..\Example", "/DISABLE")]
    [InlineData("/Change", "/TN", @"\Microsoft\Windows\Windows Defender\Windows Defender Scheduled Scan", "/DISABLE")]
    [InlineData("/Change", "/TN", @"\microsoft\windows\Defrag\ScheduledDefrag", "/DISABLE")]
    [InlineData("/Change", "/TN", @"\Microsoft\Windows.\Defrag\ScheduledDefrag", "/DISABLE")]
    public void SchtasksRefusesEveryOtherShape(params string[] arguments) => Assert.Null(ElevatedTool.StartInfo("schtasks.exe", arguments));

    [Theory]
    [InlineData(Device)]
    [InlineData(@"USB\VID_0BDA&PID_8153\000001000000")]
    [InlineData(@"{5d624f94-8850-40c3-a3fa-a4fd2080baf3}\vwifimp_wfd\5&1a2b3c&0&11")]
    [InlineData(@"SWD\MSRRAS\MS_NDISWANIP")]
    public void PnputilRestartsADevice(string id) => Assert.NotNull(ElevatedTool.StartInfo("pnputil.exe", ["/restart-device", id]));

    [Theory]
    [InlineData("/remove-device", Device)]
    [InlineData("/delete-driver", "oem1.inf", "/force")]
    [InlineData("/add-driver", @"C:\Temp\x.inf", "/install")]
    [InlineData("/restart-device")]
    [InlineData("/restart-device", Device, "/reboot")]
    [InlineData("/restart-device", "/reboot")]
    [InlineData("/restart-device", @"PCI\VEN_8086")]
    [InlineData("/restart-device", @"PCI\VEN_8086\1\2")]
    [InlineData("/restart-device", @"PCI\*\1")]
    [InlineData("/restart-device", @"PCI\VEN 8086\1")]
    [InlineData("/restart-device", "PCI\\VEN_8086\\1\n")]
    [InlineData("/restart-device", "PCI\\VEN_8086\\1\" /reboot")]
    public void PnputilRefusesEveryOtherShape(params string[] arguments) => Assert.Null(ElevatedTool.StartInfo("pnputil.exe", arguments));

    [Fact]
    public void OverlongNamesAndMissingArgumentsAreRefused()
    {
        var name = new string('a', 600);
        Assert.Null(ElevatedTool.StartInfo("reg.exe", ["delete", @"HKLM\SOFTWARE\" + name, "/f"]));
        Assert.Null(ElevatedTool.StartInfo("schtasks.exe", ["/Change", "/TN", "\\" + name, "/DISABLE"]));
        Assert.Null(ElevatedTool.StartInfo("pnputil.exe", ["/restart-device", @"PCI\" + name + @"\1"]));
        Assert.Null(ElevatedTool.StartInfo("reg.exe", ["delete", null!, "/f"]));
        Assert.Null(ElevatedTool.StartInfo("pnputil.exe", ["/restart-device", null!]));
        Assert.Null(ElevatedTool.StartInfo("reg.exe", []));
    }

    /// <summary>The person's answer and Windows, stood in for: nothing is shown and nothing is started.</summary>
    private sealed class StandIn
    {
        internal bool Yes = true;
        internal Func<int> Ends = () => 0;
        internal readonly List<string> Shown = [];
        internal readonly List<System.Diagnostics.ProcessStartInfo> Started = [];

        internal Task<ElevatedResult> Run(string tool, params string[] arguments) => ElevatedTool.RunAsync(tool, arguments,
            command => { Shown.Add(command); return Yes; },
            info => { Started.Add(info); return Task.FromResult(Ends()); });
    }

    [Fact]
    public async Task TheWholeCommandIsShownThenRun()
    {
        var windows = new StandIn();

        Assert.Equal(ElevatedResult.Done, await windows.Run("reg.exe", "delete", @"HKLM\SOFTWARE\Example App", "/f"));

        Assert.Equal(Path.Combine(Environment.SystemDirectory, "reg.exe") + " delete \"HKLM\\SOFTWARE\\Example App\" /f", Assert.Single(windows.Shown));
        Assert.Single(windows.Started);
    }

    [Fact]
    public async Task NoToTheQuestionStartsNothing()
    {
        var windows = new StandIn { Yes = false };

        Assert.Equal(ElevatedResult.Declined, await windows.Run("pnputil.exe", Restart));

        Assert.Empty(windows.Started);
    }

    [Fact]
    public async Task NoToWindowsOwnPromptIsDeclinedAndNotAnError()
    {
        var windows = new StandIn { Ends = () => throw new System.ComponentModel.Win32Exception(1223) };

        Assert.Equal(ElevatedResult.Declined, await windows.Run("pnputil.exe", Restart));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3010)] // pnputil: the device waits for a restart of the PC, so it was not restarted
    public async Task AToolThatReportsAnErrorFailed(int code) =>
        Assert.Equal(ElevatedResult.Failed, await new StandIn { Ends = () => code }.Run("pnputil.exe", Restart));

    [Fact]
    public async Task AToolThatCannotBeStartedOrNeverEndsFailed()
    {
        Exception[] problems = [new System.ComponentModel.Win32Exception(2), new InvalidOperationException(), new OperationCanceledException()];
        foreach (var problem in problems)
            Assert.Equal(ElevatedResult.Failed, await new StandIn { Ends = () => throw problem }.Run("pnputil.exe", Restart));
    }

    [Fact]
    public async Task ARefusedCommandAsksNothingAndStartsNothing()
    {
        var windows = new StandIn();

        Assert.Equal(ElevatedResult.Failed, await windows.Run("cmd.exe", "/c", "calc"));

        Assert.Empty(windows.Shown);
        Assert.Empty(windows.Started);
    }

    [Fact]
    public async Task ChangingTheListWhileTheQuestionIsOpenChangesNothing()
    {
        string[] arguments = ["delete", @"HKLM\SOFTWARE\Example", "/f"];
        System.Diagnostics.ProcessStartInfo? started = null;

        await ElevatedTool.RunAsync("reg.exe", arguments,
            _ => { arguments[1] = @"HKLM\SOFTWARE\Microsoft"; return true; },
            info => { started = info; return Task.FromResult(0); });

        Assert.Equal(@"HKLM\SOFTWARE\Example", started!.ArgumentList[1]);
    }
}
