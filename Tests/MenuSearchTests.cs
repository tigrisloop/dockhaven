using System.Diagnostics;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Reading and running the menu of another window. Only windows the tests make themselves are ever touched.</summary>
[Collection(Timed.Name)]   // messages with a time limit of their own, and UiText
public class MenuSearchTests
{
    private static string Describe(WindowMenuCommand command) =>
        string.Join(">", command.Path.Select(step => step.Label)) + (command.Shortcut.Length == 0 ? "" : " [" + command.Shortcut + "]");

    private static WindowMenuCommand Command(nint window, string label) => ApplicationWindowMenu.Read(window).Single(c => c.Label == label);

    [Fact]
    public void ReadsEveryCommandThatCanRun() => Sta.Run(() =>
    {
        using var target = new MenuTarget();

        var read = ApplicationWindowMenu.Read(target.Handle).Select(Describe).ToList();

        Assert.Equal(["File>Open... [Ctrl+O]", "File>Save [Ctrl+S]", "File>Recent>report.txt", "Edit>Cut & keep"], read.Take(4));
        Assert.Equal(11, read.Count);    // the grayed Print is not there, all eight of Edit are
        Assert.Equal(["init", "open File", "open Recent", "close Recent", "close File", "open Edit", "close Edit"], target.Heard());
    });

    [Fact]
    public void RunsACommandInsideAMenuLoop() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var command = Command(target.Handle, "report.txt");
        target.Heard();
        target.Log.Clear();

        Assert.True(ApplicationWindowMenu.Invoke(command));

        Assert.Equal(["enter loop", "init", "open File", "open Recent", "command 201", "close Recent", "close File", "exit loop"], target.Heard());
    });

    [Fact]
    public void AMenuThatCountsByPositionIsToldThePosition() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var command = Command(target.Handle, "Save");
        target.NotifyByPosition();

        Assert.True(ApplicationWindowMenu.Invoke(command));

        Assert.Contains("menu command File 1", target.Heard());
        Assert.DoesNotContain("command 102", target.Heard());
    });

    [Fact]
    public void AnEntryThatIsNoLongerTheSameNeverRuns() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var command = Command(target.Handle, "Save");
        target.Rename(target.File, 1, 102, "Delete everything");

        Assert.False(ApplicationWindowMenu.Invoke(command));

        Assert.DoesNotContain(target.Heard(), line => line.StartsWith("command"));
        Assert.Equal("exit loop", target.Heard()[^1]);
    });

    [Fact]
    public void TheSameEntryRunsWithTheIdItHasNow() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var command = Command(target.Handle, "Save");
        target.Rename(target.File, 1, 909, "&Save\tCtrl+S");

        Assert.True(ApplicationWindowMenu.Invoke(command));

        Assert.Contains("command 909", target.Heard());
        Assert.DoesNotContain("command 102", target.Heard());
    });

    [Fact]
    public void AHungWindowHoldsNothingUp() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var command = Command(target.Handle, "Save");
        target.Freeze();
        var clock = Stopwatch.StartNew();

        ApplicationWindowMenu.Read(target.Handle);
        Assert.False(ApplicationWindowMenu.Invoke(command));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), clock.Elapsed.ToString());
    });

    private static List<string> Find(MenuSource source, string query) =>
    [
        .. source.Find(query, default).Select(row => row switch
        {
            MenuResult result => result.Title + " | " + result.Detail,
            MenuNote note => "note " + note.Key,
            _ => row.Id
        })
    ];

    [Fact]
    public void AQueryFindsByNameOrByTheWayToIt() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var source = new MenuSource(target.Handle);

        Assert.Equal(["Save | File \u00B7 Ctrl+S"], Find(source, ">sav"));
        Assert.Equal(["Save | File \u00B7 Ctrl+S"], Find(source, "> file save"));
        Assert.Equal(["report.txt | File \u203A Recent"], Find(source, ">report"));
        Assert.Equal(11, Find(source, ">").Count);
        Assert.Equal(["note MenuSearchNoMatch"], Find(source, ">qzx"));
        // Read once for this window: every further key searches what is already known.
        Assert.Single(target.Heard(), line => line == "init");
    });

    [Theory]
    [InlineData("Open...", "Open...\u200E")]
    [InlineData("Save", "Save")]
    [InlineData("\u0641\u062A\u062D...", "\u0641\u062A\u062D...")]
    public void TheDotsOfAnEnglishNameStayAtItsEnd(string label, string shown) =>
        Assert.Equal(shown, new MenuResult(0, new AppCommand(label, "", "", () => true), 0).Title);

    [Fact]
    public void AStoppedReadIsNotKept() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var source = new MenuSource(target.Handle);

        Assert.Empty(source.Find(">save", new CancellationToken(canceled: true)));

        Assert.Equal(["Save | File \u00B7 Ctrl+S"], Find(source, ">save"));
    });

    [Fact]
    public void NoWindowAndNoMenusSaySo() => Sta.Run(() =>
    {
        using var bare = new TestTarget();

        Assert.Equal(["note MenuSearchNone"], Find(new MenuSource(0), ">save"));
        Assert.Equal(["note MenuSearchNone"], Find(new MenuSource(bare.Handle), ">save"));
    });

    [Fact]
    public void AnElevatedProgramIsNotTouched() => Sta.Run(() =>
    {
        using var target = new MenuTarget();

        Assert.Equal(["note MenuSearchElevated"], Find(new MenuSource(target.Handle, elevated: _ => true), ">save"));
        Assert.Empty(target.Heard());
    });

    [Fact]
    public void AHungProgramNeverStallsTheSearch() => Sta.Run(() =>
    {
        using var target = new ButtonTarget();
        target.Freeze();
        var clock = Stopwatch.StartNew();

        new MenuSource(target.Handle).Find(">alpha", default);

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4), clock.Elapsed.ToString());
    });

    [Fact]
    public void AWindowWithoutAMenuShowsItsButtons() => Sta.Run(() =>
    {
        using var target = new ButtonTarget();
        var source = new MenuSource(target.Handle);

        // Not the grayed button, and not Minimize or Close of the title bar.
        Assert.Equal(["Alpha command | "], Find(source, ">"));

        var found = (MenuResult)source.Find(">alpha", default).Single();
        Assert.True(found.Command.Run());
        SpinWait.SpinUntil(() => target.Log.Contains("clicked 1"), 3000);
        Assert.Contains("clicked 1", target.Log);
    });

    [Fact]
    public void AButtonThatChangedItsTextIsNotPressed() => Sta.Run(() =>
    {
        using var target = new ButtonTarget();
        var found = (MenuResult)new MenuSource(target.Handle).Find(">alpha", default).Single();
        target.Rename("Format the disk");

        Assert.False(found.Command.Run());

        Assert.DoesNotContain("clicked 1", target.Heard());
    });
}
