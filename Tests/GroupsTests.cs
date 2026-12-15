using System.IO;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class GroupsTests
{
    private const string Notepad = @"C:\Windows\System32\notepad.exe";
    private const string Calc = @"C:\Windows\System32\calc.exe";

    [Theory]
    [InlineData("dockhaven-group:0123456789ab", true)]
    [InlineData("dockhaven-group:ABCDEF12", false)]            // ids are lower-case hex
    [InlineData("dockhaven-group:", false)]
    [InlineData("dockhaven-group:../../evil", false)]
    [InlineData("dockhaven-group:0123456789ab\\x", false)]
    [InlineData("dockhaven-groups:0123456789ab", false)]
    [InlineData(null, false)]
    public void OnlyARealIdMakesAGroupTarget(string? target, bool expected)
    {
        Assert.Equal(expected, Groups.IsGroupTarget(target));
        Assert.Equal(expected, ShortcutPolicy.Allowed(target) && target is not null && target.StartsWith(Groups.Prefix));
    }

    [Fact]
    public void AGroupCannotHoldAGroupACommandOrAScript()
    {
        var group = new AppGroup("0123456789ab", "Work", []);
        Assert.Null(Groups.Add(group, "nested", Groups.TargetFor("aaaaaaaaaaaa")));
        Assert.Null(Groups.Add(group, "cmd", "dockhaven-command:Restart"));
        Assert.Null(Groups.Add(group, "script", @"C:\Temp\run.bat"));
        Assert.Null(Groups.Add(group, "relative", @"tools\run.exe"));
        Assert.Null(Groups.Add(group, "unc", @"\\server\share\app.exe"));
        Assert.NotNull(Groups.Add(group, "Notepad", Notepad));
    }

    [Fact]
    public void AddRemoveRenameWork()
    {
        var group = new AppGroup("0123456789ab", "Work");
        group = Groups.Add(group, "Notepad", Notepad)!;
        group = Groups.Add(group, "Calc", Calc)!;
        Assert.Equal(["Notepad", "Calc"], group.Members.Select(m => m.Name));
        Assert.Null(Groups.Add(group, "again", Notepad.ToUpperInvariant()));            // already in (any case)
        group = Groups.Remove(group, Notepad.ToLowerInvariant());
        Assert.Equal([Calc], group.Members.Select(m => m.Target));
        Assert.Equal("Home", Groups.Rename(group, "  Home\n").Name);
        Assert.Equal("Work", Groups.Rename(group, "  \u202E ").Name);                    // nothing usable typed: unchanged
    }

    [Fact]
    public void AGroupHoldsAtMost24Apps()
    {
        var group = new AppGroup("0123456789ab", "Work");
        for (var i = 0; i < 40; i++) group = Groups.Add(group, "App" + i, $@"C:\Apps\app{i}.exe") ?? group;
        Assert.Equal(Groups.MaxApps, group.Members.Count);
    }

    [Fact]
    public void AGroupNeedsADockItemOrItIsRemoved()
    {
        var a = new AppGroup("aaaaaaaaaaaa", "A"); var b = new AppGroup("bbbbbbbbbbbb", "B");
        var kept = Groups.Prune([a, b], [Groups.TargetFor("bbbbbbbbbbbb"), Notepad]);
        Assert.Equal(["bbbbbbbbbbbb"], kept!.Select(g => g.Id));
        Assert.Null(Groups.Prune([a], [Notepad]));
        Assert.Null(Groups.Prune(null, []));
    }

    [Fact]
    public void ASettingsFileIsCleanedOnLoad()
    {
        var dirty = new List<AppGroup>
        {
            new("0123456789ab", "\u202EEvil\u0007 name", [new("ok", Notepad), new("bat", @"C:\x.bat"), new("dup", Notepad), new("nest", "dockhaven-group:aaaaaaaaaaaa"), new("", Calc)]),
            new("not valid id!", "Bad"),
            new("0123456789ab", "Duplicate id"),
            new("cccccccccccc", "")
        };
        var clean = Groups.Clean(dirty)!;
        Assert.Equal(2, clean.Count);
        Assert.Equal("Evil name", clean[0].Name);
        Assert.Equal([Notepad, Calc], clean[0].Members.Select(m => m.Target));
        Assert.Equal("calc", clean[0].Members[1].Name);                                  // an empty name becomes the file name
        Assert.Equal(Groups.DefaultName, clean[1].Name);
        Assert.Null(Groups.Clean(null));
        var many = Enumerable.Range(0, 50).Select(i => new AppGroup(i.ToString("x12"), "G" + i)).ToArray();
        Assert.Equal(Groups.MaxGroups, Groups.Clean(many)!.Count);
    }

    [Fact]
    public void GroupsSurviveASaveAndLoadAndOldFilesStillLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), "dockhaven-groups-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new DockSettingsStore(path);
            var group = Groups.Add(new AppGroup("0123456789ab", "Work"), "Notepad", Notepad)!;
            Assert.Null(store.Save(new Models.DockSettings { AppGroups = [group] }));
            var back = Groups.Find(store.Load().Settings.AppGroups, "0123456789ab")!;
            Assert.Equal("Work", back.Name);
            Assert.Equal(Notepad, back.Members.Single().Target);
            File.WriteAllText(path, """{ "GlassQuality": 1 }""");
            Assert.Null(store.Load().Settings.AppGroups);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ABackupCannotSmuggleACommandIntoAGroup()
    {
        var json = """{ "AppGroups": [ { "Id": "0123456789ab", "Name": "G", "Apps": [ { "Name": "x", "Target": "C:\\bad.bat", "Arguments": "/c calc" }, { "Name": "ok", "Target": "C:\\Windows\\System32\\notepad.exe" } ] } ] }""";
        var cleaned = System.Text.Encoding.UTF8.GetString(ShortcutPolicy.Clean(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.DoesNotContain("bad.bat", cleaned);
        Assert.DoesNotContain("calc", cleaned.Replace("calc.exe", ""));
        Assert.Contains("notepad.exe", cleaned);
    }
}
