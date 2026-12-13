using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class AppCatalogFilterTests
{
    private static InstalledApp App(string name, string id, string? target = null) => new(name, id, target);

    private static List<string> Names(IEnumerable<InstalledApp> apps, Func<string, bool>? exists = null) =>
        AppCatalog.Filter(apps, exists ?? (_ => true)).Select(a => a.Name).ToList();

    [Fact]
    public void DocumentsAndUninstallersAreRemoved() =>
        Assert.Equal(["Notepad"], Names([App("Notepad", "a.exe", @"C:\a.exe"), App("Foo Readme", "b.exe", @"C:\b.exe"),
            App("Foo User Guide", "c.exe"), App("Uninstall Foo", "d.exe"), App("Site", "https://x")]));

    [Fact]
    public void OrphanedDesktopShortcutsAreRemovedButStoreAppsStay() =>
        Assert.Equal(["Store"], Names([App("Gone", @"C:\gone.lnk", @"C:\gone.exe"), App("Store", "Pkg!App")], _ => false));

    [Fact]
    public void SameTargetAndNameKeepsTheFirstOnly()
    {
        var list = AppCatalog.Filter([App("Tool", "1", @"C:\T.exe"), App("tool", "2", @"c:\t.EXE"), App("Tool", "3", @"C:\Other.exe")], _ => true);
        Assert.Equal(["1", "3"], list.Select(a => a.Id));
    }

    [Fact]
    public void AppsWithoutATargetAreNeverMerged() =>
        Assert.Equal(2, AppCatalog.Filter([App("Same", "A!x"), App("Same", "B!y")], _ => true).Count);

    [Fact]
    public void ResultIsSortedByName() =>
        Assert.Equal(["Alpha", "Beta"], Names([App("Beta", "b!x"), App("Alpha", "a!x")]));
}
