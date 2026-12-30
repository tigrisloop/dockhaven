using System.Windows.Controls;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The window with a made-up winget: nothing is started and nothing is shown on screen.</summary>
[Collection("UiText")]
public sealed class AppUpdatesWindowTests
{
    private const string Table = """
        Name  Id           Version Available Source
        -------------------------------------------
        One   Vendor.One   1.0     2.0       winget
        Two   Vendor.Two   1.0     2.0       winget

        The following packages have an upgrade available, but require explicit targeting for upgrade:
        Name  Id           Version Available Source
        -------------------------------------------
        Three Vendor.Three 1.0     2.0       winget
        """;

    private sealed class Fake
    {
        internal readonly List<string[]> Calls = [];
        internal readonly List<string> Asked = [];
        internal Func<string[], (int, string)> Answer = args => (0, args.Contains("--id") ? "" : Table);
        internal Func<string, bool> Yes = _ => true;
        internal Action? DuringInstall;
        internal string? Blocked;

        internal AppUpdatesWindow Window() => new(
            (args, _) => { Calls.Add([.. args]); if (args.Contains("--id")) DuringInstall?.Invoke(); return Task.FromResult(Answer([.. args])); },
            () => Blocked,
            (message, _, _) => { Asked.Add(message); return Yes(message); });

        internal IEnumerable<string> Installed => Calls.Where(c => c.Contains("--id")).Select(c => c[2]);
    }

    private static void Run(Func<Fake, AppUpdatesWindow, Task> test)
    {
        TestApplication.Ensure();
        Sta.Run(() =>
        {
            var fake = new Fake();
            var window = fake.Window();
            test(fake, window).GetAwaiter().GetResult();
        });
    }

    [Fact]
    public void UpdateAllAsksOnceAndLeavesTheOnesThatNeedATick() => Run(async (fake, window) =>
    {
        await window.Check();
        await window.Install(all: true);
        Assert.Single(fake.Asked);
        Assert.Equal(["Vendor.One", "Vendor.Two"], fake.Installed);
    });

    [Fact]
    public void NothingIsInstalledWithoutAYes() => Run(async (fake, window) =>
    {
        fake.Yes = _ => false;
        await window.Check();
        await window.Install(all: true);
        Assert.Empty(fake.Installed);
    });

    [Fact]
    public void StopAfterThisAppStartsNoFurtherApp() => Run(async (fake, window) =>
    {
        fake.DuringInstall = window.StopAfterThis;
        await window.Check();
        await window.Install(all: true);
        Assert.Equal(["Vendor.One"], fake.Installed);
    });

    [Fact]
    public void TermsAreShownAndAcceptedOnlyAfterAYes() => Run(async (fake, window) =>
    {
        var known = false; // WinGet remembers an accepted source
        fake.Answer = args =>
        {
            if (args.Contains("--id")) return args.Contains("--accept-package-agreements") ? (0, "") : (WinGetUpdates.PackageAgreements, "Terms");
            known |= args.Contains("--accept-source-agreements");
            return known ? (0, Table) : (WinGetUpdates.SourceAgreements, "Terms");
        };
        fake.Yes = message => message != UiText.Get("AppUpdatesTerms");
        await window.Check();
        Assert.DoesNotContain(fake.Calls, c => c.Contains("--accept-source-agreements"));

        fake.Yes = _ => true;
        await window.Check();
        fake.Yes = message => message != UiText.Get("AppUpdatesTerms");
        await window.Install(all: true);
        Assert.DoesNotContain(fake.Calls, c => c.Contains("--accept-package-agreements"));

        fake.Yes = _ => true;
        await window.Install(all: true);
        Assert.Contains(fake.Calls, c => c.Contains("--accept-package-agreements"));
    });

    [Fact]
    public void WingetsOtherLinesAreShownWithAndWithoutRows() => Run(async (fake, window) =>
    {
        fake.Answer = _ => (0, "Failed to update the source: winget");
        await window.Check();
        Assert.Contains("Failed to update the source: winget", window.Status);
        Assert.Contains(UiText.Get("AppUpdatesNone"), window.Status);

        fake.Answer = args => (0, args.Contains("--id") ? "" : Table + "\n1 package(s) have pins.");
        await window.Check();
        Assert.Contains("1 package(s) have pins.", window.Status);
        await window.Install(all: true);
        Assert.Contains("1 package(s) have pins.", window.Status); // still there under the results
        Assert.Contains(string.Format(UiText.Get("AppUpdatesDone"), "One"), window.Status);
    });

    [Fact]
    public void ClosingOrQuittingDuringABatchIsNotSilent() => Run(async (fake, window) =>
    {
        var closed = false;
        window.Closed += (_, _) => closed = true;
        var asked = 0;
        fake.DuringInstall = () =>
        {
            window.Close();
            Assert.Equal(UiText.Get("AppUpdatesCloseWait"), window.Status);
            Assert.False(AppUpdatesWindow.MayQuit(() => { asked++; return false; }));
            Assert.True(AppUpdatesWindow.MayQuit(() => true));
        };
        await window.Check();
        await window.Install(all: true);
        Assert.False(closed);
        Assert.Equal(2, asked); // once for each of the two apps
        Assert.True(AppUpdatesWindow.MayQuit(() => throw new InvalidOperationException("nothing runs: nothing to ask")));
    });

    [Fact]
    public void WhenWingetCannotBeUsedNothingIsStarted() => Run(async (fake, window) =>
    {
        fake.Blocked = "AppUpdatesMissing";
        await window.Check();
        await window.Install(all: true);
        Assert.Empty(fake.Calls);
    });
}
