using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>
/// The window is never shown. The registry and folders are made up; starting, the processes, the questions and every removal
/// step are stand-ins, so no program runs and nothing of this PC is changed.
/// </summary>
[Collection("UiText")]
public sealed class UninstallerWindowTests
{
    private sealed class Fake
    {
        internal readonly List<ProcessStartInfo> Started = [];
        internal readonly List<string> Commands = [], Questions = [], Opened = [], Steps = [];
        internal bool Yes = true;
        internal Action DuringUninstall = () => { };
    }

    private static void OnWindow(Action<MadeUpPc, Fake, UninstallerWindow> test)
    {
        TestApplication.Ensure();
        using var pc = new MadeUpPc();
        Sta.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try
            {
                var fake = new Fake();
                var window = new UninstallerWindow(pc.Registry, pc.Roots)
                {
                    AskCommand = (_, command) => { fake.Commands.Add(command); return fake.Yes; },
                    Ask = (message, _) => { fake.Questions.Add(message); return fake.Yes; },
                    Start = info => { fake.Started.Add(info); fake.DuringUninstall(); return Task.FromResult<int?>(100); },
                    Running = () => [],
                    Exists = _ => true,
                    OpenTarget = fake.Opened.Add,
                    QueryBin = () => (0, 0),
                };
                window.Steps = () => new RemovalSteps
                {
                    Programs = () => pc.Programs, Roots = pc.Roots, Registry = pc.Registry, BackupFolder = pc.At("Backups"),
                    Export = (key, _) => { fake.Steps.Add("export " + key); return Task.FromResult(true); },
                    Fate = (_, _) => BinFate.Bin,
                    AskForGood = _ => false,
                    Recycle = path => { fake.Steps.Add("recycle " + path); Directory.Delete(path, true); return Task.CompletedTask; },
                    DeleteUserKey = key => { fake.Steps.Add("delete " + key); pc.Registry.Remove(key); },
                    DeleteMachineKey = _ => Task.FromResult(ElevatedResult.Declined)
                };
                test(pc, fake, window);
            }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
    }

    private static void Wait(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    [Fact]
    public void SearchingNarrowsTheListByNameAndMaker() => OnWindow((pc, _, window) =>
    {
        pc.Install("a", ("DisplayName", "Alpha"), ("Publisher", "Acme"));
        pc.Install("b", ("DisplayName", "Beta"), ("Publisher", "Other"));
        Wait(window.Load());
        Assert.Equal(2, window.ProgramRows.Count);
        window.Search = "acm";
        Assert.Equal("Alpha", Assert.Single(window.ProgramRows).Name);
        window.Search = "zzz";
        Assert.Empty(window.ProgramRows);
        Assert.Equal(UiText.Get("UninstallNoMatch"), window.Status);
    });

    [Fact]
    public void TheNameFromTheAppGridIsSearchedForFromTheStart() => OnWindow((pc, _, window) =>
    {
        pc.Install("a", ("DisplayName", "Alpha"));
        pc.Install("b", ("DisplayName", "Beta"));
        Wait(window.Begin("Beta"));
        Assert.Equal("Beta", window.Search);
        Assert.Equal("Beta", Assert.Single(window.ProgramRows).Name);
    });

    [Fact]
    public void AStoreAppGoesToWindowsOwnPage()
    {
        List<string> targets = [], searched = [];
        UninstallerWindow.OpenFor(new InstalledApp("Clock", "Microsoft.WindowsAlarms_8wekyb3d8bbwe!App"), targets.Add, searched.Add);
        UninstallerWindow.OpenFor(new InstalledApp("Paint", @"C:\Program Files\Paint\paint.exe"), targets.Add, searched.Add);
        Assert.Equal(["ms-settings:appsfeatures"], targets);
        Assert.Equal(["Paint"], searched);
    }

    [Fact]
    public void FromUninstallToRemovedLeftovers() => OnWindow((pc, fake, window) =>
    {
        var folder = pc.Folder(@"PF\Paint");
        var key = pc.Registry.Add(MadeUpRegistry.User(@"Software\Paint"));
        var entry = pc.Install("Paint", ("DisplayName", "Paint"), ("InstallLocation", folder),
            ("UninstallString", @"""C:\Program Files\Paint Setup\un.exe"" /S"));
        fake.DuringUninstall = () => pc.Registry.Remove(entry);
        Wait(window.Load());
        window.Select("Paint");

        Wait(window.UninstallAsync());
        Assert.Equal(@"""C:\Program Files\Paint Setup\un.exe"" /S", Assert.Single(fake.Commands));
        Assert.Equal(string.Format(UiText.Get("UninstallGone"), "Paint"), window.Status);
        Assert.Empty(window.ProgramRows);
        Assert.Empty(window.LeftoverRows); // nothing is searched before the person asks

        Wait(window.ScanAsync());
        Assert.Equal([folder, key.ToString()], window.LeftoverRows.Select(row => row.Path));
        Assert.DoesNotContain(window.LeftoverRows, row => row.Ticked);
        Wait(window.RemoveAsync()); // nothing ticked: not even a question
        Assert.Empty(fake.Questions);

        foreach (var row in window.LeftoverRows) row.Ticked = true;
        fake.Yes = false;
        Wait(window.RemoveAsync());
        Assert.Empty(fake.Steps);
        fake.Yes = true;
        Wait(window.RemoveAsync());
        Assert.Equal(["export " + key, "recycle " + folder, "delete " + key], fake.Steps);
        Assert.Empty(window.LeftoverRows);
        Assert.Contains(string.Format(UiText.Get("UninstallGoneItem"), folder), window.Report);
        Assert.Contains(string.Format(UiText.Get("UninstallBackupNote"), pc.At("Backups")), window.Report);
    });

    [Fact]
    public void AProgramStillListedIsNotSearchedFor() => OnWindow((pc, fake, window) =>
    {
        var folder = pc.Folder(@"PF\Paint");
        pc.Install("Paint", ("DisplayName", "Paint"), ("InstallLocation", folder), ("UninstallString", @"C:\Paint\un.exe"));
        Wait(window.Load());
        window.Select("Paint");
        Wait(window.UninstallAsync()); // the person cancelled inside the uninstaller
        Assert.Equal(string.Format(UiText.Get("UninstallStillThere"), "Paint"), window.Status);
        Wait(window.ScanAsync());
        Assert.Empty(window.LeftoverRows);
    });

    [Fact]
    public void WithoutAYesNothingIsStartedAndAnUnsafeCommandOpensWindowsOwnPage() => OnWindow((pc, fake, window) =>
    {
        pc.Install("a", ("DisplayName", "Safe"), ("UninstallString", @"C:\Safe\un.exe"));
        pc.Install("b", ("DisplayName", "Shell"), ("UninstallString", @"cmd.exe /c del x"));
        Wait(window.Load());
        fake.Yes = false;
        window.Select("Safe");
        Wait(window.UninstallAsync());
        Assert.Empty(fake.Started);

        window.Select("Shell");
        Wait(window.UninstallAsync());
        Assert.Empty(fake.Started);
        Assert.Equal("ms-settings:appsfeatures", Assert.Single(fake.Opened));
        Assert.True(ShortcutPolicy.Allowed(fake.Opened[0]));
    });
}
