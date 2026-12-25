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
}
