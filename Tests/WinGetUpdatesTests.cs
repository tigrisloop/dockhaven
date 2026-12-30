using System.IO;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>Sample tables are made up in the shape winget prints. No test starts winget.</summary>
public sealed class WinGetUpdatesTests
{
    private static WinGetUpdates.Update App(string id, bool onlyByName = false) =>
        new("Tool", id, "1.0", "2.0", "winget", onlyByName);

    [Fact]
    public void ReadsLocalizedTableAndSkipsIncompleteIds()
    {
        const string columns = """
            Nom             ID             Version   Disponible  Source
            -----------------------------------------------------------
            Lecteur vidéo Vendor.Player  1.0       2.0         winget
            Other tool      Tool…          0.1       0.2         winget
            3 mises à niveau disponibles.
            """;
        var update = Assert.Single(WinGetUpdates.Read(columns));
        Assert.Equal(new WinGetUpdates.Update("Lecteur vidéo", "Vendor.Player", "1.0", "2.0", "winget"), update);
    }

    [Fact]
    public void ReadsRowsAndHeadersThatHaveSingleSpaces()
    {
        // Every column is as wide as its widest value: one space between header words and between the values of the widest row.
        const string table = """
            Name            Id              Version Available Source
            --------------------------------------------------------
            Mozilla Firefox Mozilla.Firefox 120.0.1 121.0.0.1 winget
            1 upgrades available.
            """;
        Assert.Equal("Mozilla.Firefox", Assert.Single(WinGetUpdates.Read(table)).Id);
    }

    [Fact]
    public void ReadsVersionsWithASpace()
    {
        const string table = """
            Name   Id           Version       Available     Source
            ------------------------------------------------------
            Editor Vendor.Edit  9.9.9 (12345) 9.9.10 (12346) winget
            Driver Vendor.Drive < 2.0         2.1           winget
            """;
        var found = WinGetUpdates.Read(table);
        Assert.Equal(["9.9.9 (12345)", "< 2.0"], found.Select(u => u.Installed));
        Assert.Equal(["9.9.10 (12346)", "2.1"], found.Select(u => u.Available));
    }

    [Fact]
    public void ReadsPastProgressCharactersAndColours()
    {
        var output = "\r   - \r   \\ \r   | \r        \rName  Id          Version Available Source\r\n"
            + "------------------------------------------\r\n"
            + "\u001b[32mTool  Vendor.Tool 1.0     2.0       winget\u001b[0m\r\n"
            + "\r  ██████▒▒▒▒  1024 KB / 3.00 MB\r\n";
        Assert.Equal("Vendor.Tool", Assert.Single(WinGetUpdates.Read(output)).Id);
    }

    [Fact]
    public void ProgressLeftAboveTheFirstHeaderDoesNotMakeItsAppsByNameOnly()
    {
        const string output = "\r   - \r\n  ██████▒▒▒▒  50%\r\nName Id Version Available Source\r\n----------\r\nTool Vendor.Tool 1.0 2.0 winget\r\n";
        Assert.False(Assert.Single(WinGetUpdates.Read(output)).OnlyByName);
    }

    [Fact]
    public void ALoneSecondTableIsStillByNameOnly()
    {
        // Winget prints no header at all for an empty first table.
        const string output = """
            The following packages have an upgrade available, but require explicit targeting for upgrade:
            Name Id         Version Available Source
            ----------------------------------------
            Two  Vendor.Two 3.0     4.0       winget
            """;
        Assert.True(Assert.Single(WinGetUpdates.Read(output)).OnlyByName);
    }

    [Fact]
    public void AVersionThatStartsWithVIsNotTakenForASource()
    {
        const string table = """
            Name    Id          Version Available
            -------------------------------------
            My Tool Vendor.Tool 1.0     v2.0
            """;
        Assert.Equal(new WinGetUpdates.Update("My Tool", "Vendor.Tool", "1.0", "v2.0", ""), Assert.Single(WinGetUpdates.Read(table)));
    }

    [Fact]
    public void NotesAreWhatIsNeitherATableNorProgress()
    {
        const string output = "Failed to update the source: winget\r\n  ██▒▒  50%\r\nName Id Version Available Source\r\n----------\r\n"
            + "Tool Vendor.Tool 1.0 2.0 winget\r\nCut  Vendor.Cu…  1.0 2.0 winget\r\n1 package(s) have pins.\r\n";
        Assert.Equal(["Failed to update the source: winget", "Cut  Vendor.Cu…  1.0 2.0 winget", "1 package(s) have pins."],
            WinGetUpdates.Notes(output));
    }

    [Fact]
    public void AppsOfTheSecondTableAreOnlyUpdatedByName()
    {
        const string output = """
            Name Id        Version Available Source
            ---------------------------------------
            One  Vendor.One 1.0    2.0       winget
            1 upgrades available.

            The following packages have an upgrade available, but require explicit targeting for upgrade:
            Name Id         Version Available Source
            ----------------------------------------
            Two  Vendor.Two 3.0     4.0       winget
            """;
        Assert.Equal([("Vendor.One", false), ("Vendor.Two", true)], WinGetUpdates.Read(output).Select(u => (u.Id, u.OnlyByName)));
    }

    [Theory]
    [InlineData("Ad              Kimlik        Sürüm Kullanılabilir Kaynak", "Ölçüm Aracı Şğı Vendor.Olcum  1.0   2.0            winget", "Ölçüm Aracı Şğı")]
    [InlineData("الاسم           المعرف        الإصدار المتوفر       المصدر", "محرر الصور      Vendor.Olcum  1.0   2.0            winget", "محرر الصور")]
    public void ReadsTurkishAndArabicText(string header, string row, string name)
    {
        var update = Assert.Single(WinGetUpdates.Read(header + "\n" + new string('-', 60) + "\n" + row + "\n3 yükseltme kullanılabilir.\n"));
        Assert.Equal((name, "Vendor.Olcum"), (update.Name, update.Id));
    }

    [Fact]
    public void DockhavenItselfAndOptionLookingIdsAreLeftOut()
    {
        const string table = """
            Name      Id                   Version Available Source
            -------------------------------------------------------
            Dockhaven tigrisloop.Dockhaven 1.0     2.0       winget
            Bad       --override           1.0     2.0       winget
            Bad two   Vendor.Ok            1.0     2.0       --source
            """;
        Assert.DoesNotContain(WinGetUpdates.Read(table), u => u.Id != "Vendor.Ok" || u.Source.StartsWith('-'));
    }

    [Fact]
    public void EveryValueIsItsOwnArgumentAndAcceptingIsOnlyAfterAYes()
    {
        Assert.Equal(["upgrade", "--disable-interactivity"], WinGetUpdates.ListArgs(acceptSource: false));
        Assert.Equal(["upgrade", "--id", "Vendor.Tool", "--exact", "--source", "winget", "--disable-interactivity"],
            WinGetUpdates.UpgradeArgs(App("Vendor.Tool"), acceptSource: false, acceptPackage: false));
        Assert.Equal(["--accept-source-agreements", "--accept-package-agreements"],
            WinGetUpdates.UpgradeArgs(App("Vendor.Tool"), true, true).TakeLast(2));
        Assert.Throws<ArgumentException>(() => WinGetUpdates.UpgradeArgs(App("x --override y"), false, false));
    }

    [Fact]
    public void WingetIsStartedByItsFullPathAndNeverAsACommandLine()
    {
        var start = WinGetUpdates.StartInfo(["upgrade", "--id", "Vendor.Tool"]);
        Assert.True(Path.IsPathFullyQualified(start.FileName));
        Assert.EndsWith(@"\Microsoft\WindowsApps\winget.exe", start.FileName);
        Assert.Equal(["upgrade", "--id", "Vendor.Tool"], start.ArgumentList);
        Assert.Equal("", start.Arguments);
        Assert.Equal("", start.Verb);
        Assert.False(start.UseShellExecute);
    }

    [Fact]
    public void SaysWhyWingetCannotBeUsed()
    {
        var here = typeof(WinGetUpdatesTests).Assembly.Location; // any file that exists
        Assert.Equal("AppUpdatesElevated", WinGetUpdates.Blocked(here, elevated: true));
        Assert.Equal("AppUpdatesMissing", WinGetUpdates.Blocked(@"C:\no\such\winget.exe", elevated: false));
        Assert.Null(WinGetUpdates.Blocked(here, elevated: false));
    }
}
