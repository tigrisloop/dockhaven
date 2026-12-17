using System.Text.Json;
using System.Windows;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Xunit.Collection("UiText")] // one test reads the current-language section name
public class WorkspacesTests
{
    private const string Notepad = @"C:\Windows\System32\notepad.exe";
    private const string Calc = @"C:\Windows\System32\calc.exe";
    private static readonly Int32Rect Work = new(0, 0, 1920, 1040);

    [Theory]
    [InlineData("dockhaven-workspace:0123456789ab", true)]
    [InlineData("dockhaven-workspace:ABCDEF12", false)]
    [InlineData("dockhaven-workspace:", false)]
    [InlineData("dockhaven-workspace:12345678;calc", false)]
    [InlineData("dockhaven-group:0123456789ab", false)]
    public void WorkspaceTargetsAreOnlyAnId(string target, bool expected)
    {
        Assert.Equal(expected, Workspaces.IsWorkspaceTarget(target));
        Assert.Equal(expected, ShortcutPolicy.Allowed(target) && target.StartsWith("dockhaven-workspace:"));
    }

    [Theory]
    [InlineData(Notepad, true)]
    [InlineData(@"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", true)]
    [InlineData(@"C:\Tools\run.bat", false)]                       // scripts never
    [InlineData(@"C:\Tools\run.ps1", false)]
    [InlineData(@"\\server\share\tool.exe", false)]                // network programs never
    [InlineData("https://example.com/", false)]                    // a web page has no window to place
    [InlineData(@"C:\Users\a\Documents", false)]                   // a folder is not a program
    [InlineData("ms-settings:display", false)]
    [InlineData("dockhaven-command:Lock", false)]
    [InlineData("dockhaven-workspace:0123456789ab", false)]        // no workspace inside a workspace
    [InlineData("", false)]
    public void OnlyProgramsAndWindowsAppsAreAccepted(string target, bool expected) => Assert.Equal(expected, Workspaces.Acceptable(target));

    [Fact]
    public void CleanDropsBadWorkspacesAndTargetsAndCapsCounts()
    {
        var windows = new List<WorkspaceWindow> { new(Notepad), new(@"C:\x\evil.cmd"), new("https://example.com"), new(Calc, "disp", -5, 9, double.NaN, 3) };
        var clean = Workspaces.Clean(
        [
            new Workspace("0123456789ab", "  Work\u0007 ", windows),
            new Workspace("0123456789ab", "Duplicate id", [new(Notepad)]),
            new Workspace("../etc", "Bad id", [new(Notepad)]),
            new Workspace("aaaaaaaaaaaa", "", [])
        ])!;
        Assert.Equal(2, clean.Count);
        Assert.Equal("Work", clean[0].Name);
        Assert.Equal([Notepad, Calc], clean[0].Members.Select(w => w.Target));
        var calc = clean[0].Members[1];
        Assert.InRange(calc.X, 0, 1);
        Assert.InRange(calc.Y, 0, 1);
        Assert.InRange(calc.Width, .05, 1);
        Assert.InRange(calc.X + calc.Width, 0, 1.0001);
        Assert.InRange(calc.Y + calc.Height, 0, 1.0001);

        var many = Enumerable.Range(0, 40).Select(i => new Workspace(i.ToString("x12"), "W" + i, [])).ToArray();
        Assert.Equal(Workspaces.MaxWorkspaces, Workspaces.Clean(many)!.Count);
        var big = new Workspace("bbbbbbbbbbbb", "Big", Enumerable.Range(0, 40).Select(i => new WorkspaceWindow(Notepad)).ToArray());
        Assert.Equal(Workspaces.MaxWindows, Workspaces.Clean([big])![0].Members.Count);
        Assert.Null(Workspaces.Clean(null));
        Assert.Null(Workspaces.Clean([]));
    }

    [Fact]
    public void CaptureStoresFractionsOfTheWorkArea()
    {
        var work = new Int32Rect(1920, 0, 2560, 1400);
        var windows = Workspaces.Capture(
        [
            new Workspaces.OpenWindow(Notepad, "D2", work, new Int32Rect(1920 + 1280, 700, 1280, 700), false),
            new Workspaces.OpenWindow(Calc, "D2", work, new Int32Rect(1920, 0, 2560, 1400), true),
            new Workspaces.OpenWindow(@"C:\x\a.bat", "D2", work, new Int32Rect(0, 0, 100, 100), false),
        ]);
        Assert.Equal(2, windows.Count);
        Assert.Equal(.5, windows[0].X, 3);
        Assert.Equal(.5, windows[0].Y, 3);
        Assert.Equal(.5, windows[0].Width, 3);
        Assert.Equal("D2", windows[0].Display);
        Assert.True(windows[1].Maximized);
    }

    [Fact]
    public void PixelsFollowTheDisplayItIsPlacedOn()
    {
        var saved = new WorkspaceWindow(Notepad, null, .5, .25, .5, .5);
        Assert.Equal(new Int32Rect(960, 260, 960, 520), Workspaces.Pixels(saved, Work));
        var small = new Int32Rect(100, 50, 1280, 720);                          // another display
        Assert.Equal(new Int32Rect(100 + 640, 50 + 180, 640, 360), Workspaces.Pixels(saved, small));
    }

    [Fact]
    public void PixelsNeverLeaveTheAreaOrShrinkTooFar()
    {
        var tiny = new WorkspaceWindow(Notepad, null, .99, .99, .05, .05);
        var rect = Workspaces.Pixels(tiny, Work);
        Assert.True(rect.Width >= Workspaces.MinWidth && rect.Height >= Workspaces.MinHeight);
        Assert.True(rect.X + rect.Width <= Work.X + Work.Width && rect.Y + rect.Height <= Work.Y + Work.Height);
        var onTinyArea = Workspaces.Pixels(tiny, new Int32Rect(0, 0, 100, 60));
        Assert.True(onTinyArea.Width <= 100 && onTinyArea.Height <= 60);
    }

    [Fact]
    public void PlanSkipsProgramsAlreadyOpenUnlessAskedToOpenAll()
    {
        var workspace = new Workspace("0123456789ab", "W", [new(Notepad), new(Calc), new(Notepad)]);
        var asked = new List<string>();
        var plan = Workspaces.Plan(workspace, target => { asked.Add(target); return target == Notepad; }, openAgain: false);
        Assert.Equal([false, true, false], plan.Select(p => p.Open));
        Assert.Equal(2, asked.Count);                                            // each program is looked up once
        Assert.All(Workspaces.Plan(workspace, _ => true, openAgain: true), p => Assert.True(p.Open));
    }

    [Fact]
    public void SummaryNamesWhatFailed()
    {
        var outcomes = new List<WorkspaceOutcome>
        {
            new(new(Notepad), WorkspaceStep.Placed), new(new(Calc), WorkspaceStep.AlreadyOpen),
            new(new(@"C:\x\Tool.exe"), WorkspaceStep.NoWindow), new(new(@"C:\x\Tool.exe"), WorkspaceStep.CouldNotMove),
        };
        var (placed, skipped, failed) = Workspaces.Summary(outcomes);
        Assert.Equal(1, placed);
        Assert.Equal(1, skipped);
        Assert.Equal(["Tool"], failed);
    }

    [Fact]
    public void NamesRenameAndRemove()
    {
        var all = new[] { new Workspace("aaaaaaaaaaaa", "Workspace 1", []), new Workspace("bbbbbbbbbbbb", "Workspace 2", []) };
        Assert.Equal("Workspace 3", Workspaces.NextName(all, "Workspace {0}"));
        Assert.Equal("Study", Workspaces.Rename(all[0], " Study ").Name);
        Assert.Equal("Workspace 1", Workspaces.Rename(all[0], "   ").Name);
        Assert.Equal(["bbbbbbbbbbbb"], Workspaces.Without(all, "aaaaaaaaaaaa")!.Select(w => w.Id));
        Assert.Null(Workspaces.Without([all[0]], "aaaaaaaaaaaa"));
    }

    [Fact]
    public void WorkspacesSurviveTheSettingsFileAndAnOldFileLoadsUnchanged()
    {
        var settings = new Dockhaven.Models.DockSettings() with { Workspaces = [new Workspace("aaaaaaaaaaaa", "Work", [new(Notepad, "D1", .1, .2, .3, .4, false)])] };
        var back = JsonSerializer.Deserialize<Dockhaven.Models.DockSettings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal("Work", back.Workspaces![0].Name);
        Assert.Equal(.3, back.Workspaces[0].Members[0].Width);
        Assert.Null(JsonSerializer.Deserialize<Dockhaven.Models.DockSettings>("{}")!.Workspaces);
    }

    [Fact]
    public void QuickSearchFindsAWorkspaceByNameOrByTheWordWorkspace()
    {
        var original = QuickSearchActions.WorkspaceSource;
        try
        {
            QuickSearchActions.WorkspaceSource = () => [new Workspace("aaaaaaaaaaaa", "Study", [new(Notepad)]), new Workspace("bbbbbbbbbbbb", "Work", [new(Calc)])];
            var compare = System.Globalization.CultureInfo.InvariantCulture.CompareInfo;
            var byName = QuickSearchActions.FindWorkspaces("stud", compare).ToArray();
            Assert.Single(byName);
            Assert.Equal("dockhaven-workspace:aaaaaaaaaaaa", byName[0].Action.Target);
            Assert.Equal(SettingsKind.Workspace, byName[0].Action.Kind);
            Assert.Equal(2, QuickSearchActions.FindWorkspaces(UiText.Get("Workspaces"), compare).Count());   // the name of the section, in the current language
            Assert.Empty(QuickSearchActions.FindWorkspaces("zzz", compare));
        }
        finally { QuickSearchActions.WorkspaceSource = original; }
    }

    [Fact]
    public void ABackupKeepsAPinnedWorkspaceButDropsAForgedTarget()
    {
        var json = System.Text.Encoding.UTF8.GetBytes("{\"Shortcuts\":[{\"Name\":\"W\",\"Target\":\"dockhaven-workspace:0123456789ab\"},{\"Name\":\"X\",\"Target\":\"dockhaven-workspace:../../x\"}]}");
        var text = System.Text.Encoding.UTF8.GetString(ShortcutPolicy.Clean(json));
        Assert.Contains("dockhaven-workspace:0123456789ab", text);
        Assert.DoesNotContain("../../x", text);
    }
}
