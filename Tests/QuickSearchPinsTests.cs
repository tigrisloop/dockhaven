using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>What may be pinned under the Quick Search box, and what a backup may bring there.</summary>
public class QuickSearchPinsTests
{
    private static QuickSearchPin Pin(string name, string target) => new(name, target);

    [Theory]
    [InlineData(@"C:\qzx\run.bat")]
    [InlineData(@"C:\qzx\run.ps1. ")]
    [InlineData(@"\\server\share\app.exe")]
    [InlineData("cmd.exe /c calc")]
    [InlineData("dockhaven-command:Restart")]
    [InlineData("")]
    [InlineData("dockhaven-group:abc")]        // the dock's own kinds: nothing the shelf could open
    [InlineData("dockhaven-spacer-1")]
    [InlineData("dockhaven-workspace:abc")]
    [InlineData(null)]
    public void WhatMayNotBeLaunchedIsNeverAPin(string? target)
    {
        Assert.Empty(QuickSearchPins.Clean([Pin("x", target!)]));
        Assert.Empty(QuickSearchPins.Add([], "x", target!));
    }

    [Fact]
    public void AFileAnAppAndASettingsPageCanBePinned()
    {
        var pins = QuickSearchPins.Add([], "Notes", @"C:\qzx\notes.txt");
        pins = QuickSearchPins.Add(pins, "Calculator", InstalledApp.ShellPrefix + "calc!App");
        pins = QuickSearchPins.Add(pins, "Display", SettingsCatalog.All[0].Target);
        Assert.Equal(["Notes", "Calculator", "Display"], pins.Select(p => p.Name));
    }

    [Fact]
    public void ATargetIsPinnedOnceAndNineAtMost()
    {
        IReadOnlyList<QuickSearchPin> pins = [];
        for (var i = 1; i <= 12; i++) pins = QuickSearchPins.Add(pins, "f" + i, $@"C:\qzx\{i}.txt");
        Assert.Equal(9, pins.Count);
        Assert.Same(pins, QuickSearchPins.Add(pins, "again", @"c:\QZX\1.txt"));
        Assert.Equal("f2", QuickSearchPins.Remove(pins, @"C:\qzx\1.txt")[0].Name);
    }

    [Fact]
    public void CleanKeepsAGoodListAsItIsAndRepairsABadOne()
    {
        var good = new QuickSearchShelfSettings { Pins = [Pin("a", @"C:\qzx\a.txt")] };
        Assert.Same(good, good.Clean());

        var bad = new QuickSearchShelfSettings
        {
            Pins = [null!, Pin("", @"C:\qzx\a.txt"), Pin("a", @"C:\qzx\a.txt"), Pin("again", @"C:\QZX\A.TXT"),
                .. Enumerable.Range(0, 20).Select(i => Pin("f" + i, $@"C:\qzx\{i}.txt"))],
            KeepHistory = true
        }.Clean();
        Assert.Equal(9, bad.Pins.Count);
        Assert.Equal("a", bad.Pins[0].Name);
        Assert.True(bad.KeepHistory);
        Assert.Empty(new QuickSearchShelfSettings { Pins = null! }.Clean().Pins);
    }

    [Fact]
    public void AnAppWhoseIdCannotBeAShellTargetUsesItsProgramOrNone()
    {
        Assert.Equal(InstalledApp.ShellPrefix + "calc!App", QuickSearchPins.TargetOf(new InstalledApp("Calc", "calc!App")));
        Assert.Null(QuickSearchPins.TargetOf(new InstalledApp("Odd", "a,b")));
    }

    [Fact]
    public void ABackupKeepsThePinsAndARestoreAddsNoScriptOrCommandLine()
    {
        var root = Path.Combine(Path.GetTempPath(), "dh-pins-" + Guid.NewGuid().ToString("N"));
        try
        {
            var source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
            var target = Directory.CreateDirectory(Path.Combine(root, "target")).FullName;
            File.WriteAllText(Path.Combine(source, "feature-settings.json"), """
                { "QuickSearchShelf": { "KeepHistory": true, "Pins": [
                    { "Name": "Notes", "Target": "C:\\qzx\\notes.txt" },
                    { "Name": "Evil", "Target": "C:\\qzx\\evil.bat" },
                    { "Name": "Far", "Target": "\\\\server\\share\\a.exe" },
                    { "Name": "Line", "Target": "C:\\Windows\\System32\\cmd.exe", "Arguments": "/c del" } ] } }
                """);
            var zip = Path.Combine(root, "backup.zip");
            SettingsBackup.Export(source, zip);
            SettingsBackup.Import(target, zip);

            var restored = JsonNode.Parse(File.ReadAllText(Path.Combine(target, "feature-settings.json")))!["QuickSearchShelf"]!;
            var pins = restored["Pins"]!.AsArray();
            Assert.Equal(["Notes", "Line"], pins.Select(p => (string?)p!["Name"]));
            Assert.Null((string?)pins[1]!["Arguments"]);
            // Writing down what is searched is this PC's own choice: a backup never switches it on.
            Assert.NotEqual(true, (bool?)restored["KeepHistory"]);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void ARestoreKeepsThisPcsHistorySwitch()
    {
        var root = Path.Combine(Path.GetTempPath(), "dh-pins-" + Guid.NewGuid().ToString("N"));
        try
        {
            var here = Directory.CreateDirectory(root).FullName;
            File.WriteAllText(Path.Combine(here, "feature-settings.json"), """{ "QuickSearchShelf": { "KeepHistory": true, "Pins": [] } }""");
            SettingsBackup.Restore(here, new Dictionary<string, byte[]>
            {
                ["feature-settings.json"] = Encoding.UTF8.GetBytes("""{ "QuickSearchShelf": { "KeepHistory": false, "Pins": [] } }""")
            });
            var restored = JsonNode.Parse(File.ReadAllText(Path.Combine(here, "feature-settings.json")))!["QuickSearchShelf"]!;
            Assert.True((bool?)restored["KeepHistory"]);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
