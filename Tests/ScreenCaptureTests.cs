using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>No test here captures the screen: the picker is replaced by a function that gives a picture.</summary>
public class ScreenCaptureTests
{
    private static BitmapSource Picture() => BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
    private static Func<string, Task<BitmapSource?>> Gives(BitmapSource? picture) => _ => Task.FromResult(picture);

    [Fact]
    public async Task TheChosenPictureGoesToTheCallerAndTheHintToThePicker()
    {
        var picture = Picture();
        string? hint = null;
        var got = await ScreenCapture.RegionAsync("Drag here", 0, Task.FromResult, text => { hint = text; return Task.FromResult<BitmapSource?>(picture); });
        Assert.Same(picture, got);
        Assert.Equal("Drag here", hint);
    }

    [Fact]
    public async Task ACancelledSelectionIsNeverUsed()
    {
        var used = false;
        var got = await ScreenCapture.RegionAsync("", 0, _ => { used = true; return Task.FromResult("read"); }, Gives(null));
        Assert.Null(got);
        Assert.False(used);
    }

    [Fact]
    public async Task OnlyOneSelectionIsOpenAtATimeAlsoWhileItIsStillBeingRead()
    {
        var reading = new TaskCompletionSource<string>();
        var first = ScreenCapture.RegionAsync("", 0, _ => reading.Task, Gives(Picture()));
        var asked = false;
        var second = await ScreenCapture.RegionAsync("", 0, _ => Task.FromResult("second"), _ => { asked = true; return Task.FromResult<BitmapSource?>(Picture()); });
        Assert.Null(second);
        Assert.False(asked);
        reading.SetResult("first");
        Assert.Equal("first", await first);
        Assert.Equal("third", await ScreenCapture.RegionAsync("", 0, _ => Task.FromResult("third"), Gives(Picture())));
    }

    [Fact]
    public async Task AFailureDoesNotKeepTheSelectionOpen()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => ScreenCapture.RegionAsync<string>("", 0, _ => throw new InvalidOperationException(), Gives(Picture())));
        Assert.Equal("next", await ScreenCapture.RegionAsync("", 0, _ => Task.FromResult("next"), Gives(Picture())));
    }

    [Fact]
    public async Task ChoosingOnlyAPlaceUsesTheSameOnePickerAtATime()
    {
        var reading = new TaskCompletionSource<string>();
        var first = ScreenCapture.RegionAsync("", 0, _ => reading.Task, Gives(Picture()));
        var asked = false;
        Task<Int32Rect?> Place(string _) { asked = true; return Task.FromResult<Int32Rect?>(new Int32Rect(-1920, 10, 300, 200)); }
        Assert.Null(await ScreenCapture.PickAreaAsync("", pick: Place));
        Assert.False(asked);
        reading.SetResult("first");
        await first;
        string? hint = null;
        Assert.Equal(new Int32Rect(-1920, 10, 300, 200), await ScreenCapture.PickAreaAsync("Drag over it", pick: text => { hint = text; return Place(text); }));
        Assert.Equal("Drag over it", hint);
        Assert.Null(await ScreenCapture.PickAreaAsync("", pick: _ => throw new InvalidOperationException()));
        Assert.Equal(new Int32Rect(-1920, 10, 300, 200), await ScreenCapture.PickAreaAsync("", pick: Place));
    }

    [Fact]
    public void ADragInAnyDirectionGivesTheSameRectangle()
    {
        var a = ScreenCapture.Selection(new Point(10, 20), new Point(110, 70), 1, 1, 1920, 1080);
        var b = ScreenCapture.Selection(new Point(110, 70), new Point(10, 20), 1, 1, 1920, 1080);
        var c = ScreenCapture.Selection(new Point(110, 20), new Point(10, 70), 1, 1, 1920, 1080);
        Assert.Equal(new Int32Rect(10, 20, 100, 50), a);
        Assert.Equal(a, b);
        Assert.Equal(a, c);
    }

    [Fact]
    public void ScalingTurnsDeviceIndependentUnitsIntoPixels()
    {
        // A 150% screen: the window is 1280 wide for a 1920-pixel picture.
        var rect = ScreenCapture.Selection(new Point(100, 40), new Point(300, 80), 1.5, 1.5, 1920, 1080);
        Assert.Equal(new Int32Rect(150, 60, 300, 60), rect);
    }

    [Fact]
    public void ADragPastTheEdgeIsKeptInsideThePicture()
    {
        var rect = ScreenCapture.Selection(new Point(-50, -50), new Point(5000, 4000), 1, 1, 1920, 1080)!.Value;
        Assert.Equal(new Int32Rect(0, 0, 1920, 1080), rect);
    }

    [Theory]
    [InlineData(5, 5, 6, 6)]       // a click
    [InlineData(5, 5, 100, 6)]     // a line
    [InlineData(5, 5, 5, 5)]
    public void AClickOrAThinSliverIsNotASelection(double x1, double y1, double x2, double y2) =>
        Assert.Null(ScreenCapture.Selection(new Point(x1, y1), new Point(x2, y2), 1, 1, 1920, 1080));

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    public void NonsenseNumbersAreRefused(double x, double y) =>
        Assert.Null(ScreenCapture.Selection(new Point(x, y), new Point(100, 100), 1, 1, 1920, 1080));

    [Fact]
    public void BadScalesOrSizesAreRefused()
    {
        Assert.Null(ScreenCapture.Selection(new Point(0, 0), new Point(100, 100), 0, 1, 1920, 1080));
        Assert.Null(ScreenCapture.Selection(new Point(0, 0), new Point(100, 100), 1, -1, 1920, 1080));
        Assert.Null(ScreenCapture.Selection(new Point(0, 0), new Point(100, 100), 1, 1, 0, 1080));
    }

    [Fact]
    public void AChosenPartHasPixelsOfItsOwnAndDoesNotKeepTheWholeDisplay()
    {
        var shot = CaptureMarksTests.Picture(64, 48, (x, y) => Color.FromRgb((byte)x, (byte)y, 0));
        var part = ScreenCapture.Own(shot, new Int32Rect(10, 20, 8, 6));
        Assert.IsNotType<CroppedBitmap>(part);
        Assert.True(part.IsFrozen);
        Assert.Equal((8, 6), (part.PixelWidth, part.PixelHeight));
        Assert.Equal(Color.FromRgb(10, 20, 0), CaptureMarksTests.Pixels(part)[0][0]);
        Assert.Equal(Color.FromRgb(17, 25, 0), CaptureMarksTests.Pixels(part)[5][7]);
    }

    [Fact]
    public void APickerWindowClosedInAnyWayEndsTheSelection() => Sta.Run(() =>
    {
        var choice = new ScreenCapture.Choice<string>();
        var (first, second) = (new Window(), new Window());
        var closed = 0;
        foreach (var window in new[] { first, second }) { choice.Add(window); window.Closed += (_, _) => closed++; }
        second.Close(); // as Alt+F4 does
        Assert.True(choice.Made.IsCompleted);
        Assert.Null(choice.Made.Result);
        Assert.Equal(2, closed);
    });

    [Fact]
    public void WhatWasChosenIsNotLostWhenItsWindowsClose() => Sta.Run(() =>
    {
        var choice = new ScreenCapture.Choice<string>();
        choice.Add(new Window());
        choice.Add(new Window());
        choice.Finish("this one");
        Assert.Equal("this one", choice.Made.Result);
    });

    [Fact]
    public void NarratorHearsTheTitleOfTheHighlightedWindow() => Sta.Run(() =>
    {
        static ScreenCapture.WindowSlice Slice(string title) =>
            new(new ScreenCapture.VisibleWindow(1, 1, 1, new Int32Rect(0, 0, 100, 100), title), new Int32Rect(0, 0, 100, 100));
        var picker = new ScreenCapture.RegionPicker(new ScreenCapture.Monitor(0, 0, 640, 480), Picture(), "hint", _ => { },
            [Slice("Notes"), Slice("Mail")], (_, _) => { });
        try
        {
            picker.Choose(0);
            Assert.Equal("Notes", picker.Heard.Text);
            picker.Choose(1);
            Assert.Equal("Mail", picker.Heard.Text);
            picker.Choose(-1);
            Assert.Equal("", picker.Heard.Text);
            Assert.Contains(picker.Heard, ((Grid)picker.Content).Children.OfType<TextBlock>()); // Narrator hears only what is in the window
        }
        finally { picker.Close(); }
    });

    [Fact]
    public void AWindowPictureSaysWhatItCannotPromise()
    {
        var display = new Int32Rect(0, 0, 1000, 800);
        var window = new Int32Rect(100, 100, 400, 300);
        Assert.Empty(ScreenCapture.WindowWarnings(window, display, [new Int32Rect(500, 100, 50, 50), new Int32Rect(0, 400, 600, 50)])); // beside it
        Assert.Equal(["CaptureWindowCovered"], ScreenCapture.WindowWarnings(window, display, [new Int32Rect(450, 350, 300, 300)]));
        Assert.Equal(["CaptureWindowCut"], ScreenCapture.WindowWarnings(new Int32Rect(800, 100, 400, 300), display, []));
        Assert.Equal(["CaptureWindowCut"], ScreenCapture.WindowWarnings(new Int32Rect(-8, 0, 400, 300), display, []));
        // Covered only past the edge: that part is not in the picture.
        Assert.Equal(["CaptureWindowCut"], ScreenCapture.WindowWarnings(new Int32Rect(800, 100, 400, 300), display, [new Int32Rect(1050, 100, 50, 50)]));
    }

    [Fact]
    public void AWindowThatCameWhileThePictureWasTakenIsSaid()
    {
        var display = new Int32Rect(0, 0, 1000, 800);
        static ScreenCapture.VisibleWindow Seen(nint handle, Int32Rect bounds, uint process = 2) => new(handle, 1, process, bounds);
        var chosen = Seen(1, new Int32Rect(100, 100, 400, 300));
        var chat = Seen(2, new Int32Rect(300, 200, 300, 300), 3);
        IReadOnlyList<string> Warnings(params IReadOnlyList<ScreenCapture.VisibleWindow>[] seen) =>
            ScreenCapture.WindowWarnings(chosen, display, seen, own: 9);

        Assert.Empty(Warnings([chosen], [chosen]));
        Assert.Equal(["CaptureWindowCovered"], Warnings([chosen], [chat, chosen]));                     // came in between
        Assert.Equal(["CaptureWindowCovered"], Warnings([chat, chosen], [chosen]));                     // left in between
        Assert.Equal(["CaptureWindowCovered"], Warnings([chosen], [chat, chosen], [chosen]));           // between two displays
        Assert.Empty(Warnings([chosen], [chosen, chat]));                                               // below it
        Assert.Empty(Warnings([chosen], [Seen(3, chat.Bounds, 9), chosen]));                            // Dockhaven's own
        Assert.Equal(["CaptureWindowChanged"], Warnings([chosen], [chosen with { Bounds = new(200, 100, 400, 300) }])); // it moved
        Assert.Equal(["CaptureWindowChanged"], Warnings([chosen], []));                                 // it went
    }

    // ---- choosing a window ----

    [Fact]
    public void TheWindowOnTopUnderThePointerIsTheOneChosen()
    {
        Int32Rect[] topFirst = [new(100, 100, 200, 100), new(0, 0, 400, 300), new(500, 0, 100, 100)];
        Assert.Equal(0, ScreenCapture.WindowAt(topFirst, 150, 150));
        Assert.Equal(1, ScreenCapture.WindowAt(topFirst, 99, 150));
        Assert.Equal(1, ScreenCapture.WindowAt(topFirst, 300, 150)); // just past the right edge of the top one
        Assert.Equal(-1, ScreenCapture.WindowAt(topFirst, 450, 50));
        Assert.Equal(-1, ScreenCapture.WindowAt([], 1, 1));
    }

    [Fact]
    public void AWindowIsCutToTheMonitorAndCountedFromItsCorner()
    {
        // A monitor left of the main one has negative places.
        var monitor = new Int32Rect(-1920, 0, 1920, 1080);
        Assert.Equal(new Int32Rect(0, 10, 500, 200), ScreenCapture.OnMonitor(new Int32Rect(-1920, 10, 500, 200), monitor));
        Assert.Equal(new Int32Rect(1820, 0, 100, 80), ScreenCapture.OnMonitor(new Int32Rect(-100, -20, 500, 100), monitor));
        Assert.Null(ScreenCapture.OnMonitor(new Int32Rect(0, 0, 300, 300), monitor));          // on the other monitor
        Assert.Null(ScreenCapture.OnMonitor(new Int32Rect(-1920, 1079, 500, 200), monitor));   // a sliver is nothing to click
        Assert.Null(ScreenCapture.OnMonitor(Int32Rect.Empty, monitor));
    }
}
