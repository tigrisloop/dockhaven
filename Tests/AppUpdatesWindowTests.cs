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
    public void WhenWingetCannotBeUsedNothingIsStarted() => Run(async (fake, window) =>
    {
        fake.Blocked = "AppUpdatesMissing";
        await window.Check();
        await window.Install(all: true);
        Assert.Empty(fake.Calls);
    });
}
