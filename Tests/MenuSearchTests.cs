using System.Diagnostics;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Reading and running the menu of another window. Only windows the tests make themselves are ever touched.</summary>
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
}
