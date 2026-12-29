using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class WindowPlacementTests
{
    [Fact]
    public void TheRuleOfAnAppIsAppliedOncePerWindow() => Sta.Run(() =>
    {
        const string program = @"C:\dockhaven-test\rule.exe";
        var app = TestApplication.Ensure();
        app.Prefs.WindowRules[program] = new AppWindowRule { Display = "B", Maximize = true };
        try
        {
            var mover = new WindowMover(new WindowMoverTests.FakeWindows(), Path.Combine(Path.GetTempPath(), "dh-rule-" + Guid.NewGuid().ToString("N")));
            var displays = new Display[1]; // the rule's display is not there yet
            var applied = new List<nint>();
            var placement = new WindowPlacement(app, mover, displays, (window, _, _) => applied.Add(window));
            TrackedWindow[] here = [new(1, "Game", program)], gone = [];

            placement.TrackWindows(here);
            Assert.Empty(applied);

            placement.TrackWindows(gone); // another virtual desktop
            displays[0] = new(999, "B", new(1920, 0, 1920, 1040), false);
            placement.TrackWindows(here);
            Assert.Equal([1], applied);

            placement.TrackWindows(gone);
            placement.TrackWindows(here); // back again: where the person has it now, it stays
            Assert.Equal([1], applied);
        }
        finally { app.Prefs.WindowRules.Remove(program); }
    });

    /// <summary>A move from the dock's rule menu is the person's: tiling and the display memory hear of it before the window moves.</summary>
    [Fact]
    public void TheMenuPlacesAWindowAsAMoveOfThePerson() => Sta.Run(() =>
    {
        var windows = new WindowMoverTests.FakeWindows();
        var mover = new WindowMover(windows, Path.Combine(Path.GetTempPath(), "dh-rule-" + Guid.NewGuid().ToString("N")));
        var order = new List<string>();
        mover.ByPerson += window => order.Add("told " + window);
        var placement = new WindowPlacement(TestApplication.Ensure(), mover, [], (window, _, _) => order.Add("moved " + window));

        placement.PlaceOnDisplay(1, new(999, "B", new(1920, 0, 1920, 1040), false), maximize: false);

        Assert.Equal(["told 1", "moved 1"], order);
    });

    /// <summary>A program that starts minimized and goes to the notification area: nothing was applied, so nothing is used up.</summary>
    [Fact]
    public void TheRuleWaitsForAWindowThatStartsMinimized() => Sta.Run(() =>
    {
        const string program = @"C:\dockhaven-test\starts-minimized.exe";
        var app = TestApplication.Ensure();
        app.Prefs.WindowRules[program] = new AppWindowRule { Display = "B", Maximize = true };
        try
        {
            using var window = new UnseenWindow();
            var windows = new WindowMoverTests.FakeWindows();
            windows.All[window.Handle] = new();
            var mover = new WindowMover(windows, Path.Combine(Path.GetTempPath(), "dh-rule-" + Guid.NewGuid().ToString("N")));
            var applied = new List<nint>();
            var placement = new WindowPlacement(app, mover, [new(999, "B", new(1920, 0, 1920, 1040), false)],
                (handle, _, _) => applied.Add(handle));
            TrackedWindow[] here = [new(window.Handle, "Game", program)], gone = [];

            window.Minimize();
            placement.TrackWindows(here);
            Assert.Empty(applied);

            placement.TrackWindows(gone); // closed to the notification area
            window.Restore();
            placement.TrackWindows(here); // opened again
            Assert.Equal([window.Handle], applied);
        }
        finally { app.Prefs.WindowRules.Remove(program); }
    });
}
