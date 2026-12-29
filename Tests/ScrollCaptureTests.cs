using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class ScrollCaptureTests
{
    private const int Width = 8;
    private const int Height = 100;

    private static Color Row(int row, int x) => Color.FromRgb((byte)row, (byte)(x * 23), (byte)(row + x));
    private static BitmapSource Page(int start, int header = 0, int footer = 0) => CaptureMarksTests.Picture(Width, Height,
        (x, y) => Row(y < header ? 240 : y >= Height - footer ? 241 : start + y - header, x));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(7, 9)]
    public async Task JoinsThreeViewportsAndKeepsEachFixedBandOnce(int header, int footer)
    {
        var (run, steps) = await Run([Page(0, header, footer), Page(31, header, footer), Page(63, header, footer)]);

        Assert.Equal(ScrollStop.Complete, run.Stop);
        Assert.Equal(3, steps);
        var stitched = Assert.IsAssignableFrom<BitmapSource>(run.Picture);
        Assert.True(stitched.IsFrozen);
        Assert.Equal(Height + 63, stitched.PixelHeight);
        var expected = CaptureMarksTests.Picture(Width, Height + 63, (x, y) =>
            Row(y < header ? 240 : y >= Height + 63 - footer ? 241 : y - header, x));
        Assert.Equal(CaptureMarksTests.Pixels(expected), CaptureMarksTests.Pixels(stitched));
    }

    [Fact]
    public async Task APageThatDoesNotScrollKeepsExactlyTheFirstPicture()
    {
        var frame = Page(0);
        var (run, steps) = await Run([frame]);
        Assert.Equal(ScrollStop.Complete, run.Stop);
        Assert.Equal(1, steps);
        Assert.Same(frame, run.Picture);
    }

    [Fact]
    public async Task RepeatingRowsAndBlankRowsCannotProveAnOverlap()
    {
        BitmapSource Stripes(int start) => CaptureMarksTests.Picture(Width, Height,
            (x, y) => (start + y) % 17 == 0 ? Row(14, x) : Colors.White);
        var first = Stripes(0);
        var (run, steps) = await Run([first, Stripes(4)]);
        Assert.Equal(ScrollStop.Uncertain, run.Stop);
        Assert.Equal(1, steps);
        Assert.Same(first, run.Picture);
    }

    [Fact]
    public async Task BlankRunsAtTheSeamDoNotDuplicateRows()
    {
        Color Pixel(int x, int y) => y is >= 82 and < 112 ? Colors.White : Row(y, x);
        var first = CaptureMarksTests.Picture(Width, Height, Pixel);
        var second = CaptureMarksTests.Picture(Width, Height, (x, y) => Pixel(x, y + 28));
        var (run, _) = await Run([first, second]);
        var expected = CaptureMarksTests.Picture(Width, Height + 28, Pixel);
        Assert.Equal(CaptureMarksTests.Pixels(expected), CaptureMarksTests.Pixels(run.Picture!));
    }

    [Fact]
    public async Task AChangedOverlayOrAJumpWithoutOverlapKeepsTheSureImage()
    {
        var first = Page(0);
        var overlay = CaptureMarksTests.Picture(Width, Height, (x, y) => x == 3 && y == 40 ? Colors.Red : Row(y + 20, x));
        foreach (var next in new[] { overlay, Page(120) })
        {
            var (run, _) = await Run([first, next]);
            Assert.Equal(ScrollStop.Uncertain, run.Stop);
            Assert.Same(first, run.Picture);
        }
    }

    [Fact]
    public async Task WaitsForDelayedMotionAndUsesOnlyTheSettledFrame()
    {
        var first = Page(0);
        int steps = 0, samples = 0;
        BitmapSource Read() => steps != 1 || ++samples > 7 ? (steps == 0 ? first : Page(28))
            : samples <= 3 ? first : Page(samples * 3);

        var run = await ScrollCapture.RunAsync(Read, () => { steps++; return null; }, () => null, NoWait);

        Assert.Equal(ScrollStop.Complete, run.Stop);
        Assert.Equal(2, steps);
        Assert.Equal(Height + 28, run.Picture!.PixelHeight);
    }

    [Fact]
    public async Task ContinuousMotionDoesNotCommitAFrame()
    {
        var first = Page(0);
        int steps = 0, sample = 0;
        var run = await ScrollCapture.RunAsync(() => steps == 0 ? first : Page(++sample),
            () => { steps++; return null; }, () => null, NoWait);

        Assert.Equal(ScrollStop.Unsettled, run.Stop);
        Assert.Equal(1, steps);
        Assert.InRange(sample, 4, 20);
        Assert.Same(first, run.Picture);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StopDuringReadDiscardsThatFrameAndSendsNoMoreSteps(bool escape)
    {
        var reason = escape ? ScrollStop.Cancelled : ScrollStop.WindowLost;
        var first = Page(0);
        int steps = 0;
        bool stopped = false;
        BitmapSource Read()
        {
            if (steps == 0) return first;
            stopped = true;
            return Page(20);
        }

        var run = await ScrollCapture.RunAsync(Read, () => { steps++; return null; }, () => stopped ? reason : null, NoWait);
        Assert.Equal(reason, run.Stop);
        Assert.Equal(1, steps);
        Assert.Same(first, run.Picture);
    }

    [Fact]
    public async Task RefusedScrollKeepsTheFirstPicture()
    {
        var first = Page(0);
        var run = await ScrollCapture.RunAsync(() => first, () => ScrollStop.Elevated, () => null, NoWait);
        Assert.Equal(ScrollStop.Elevated, run.Stop);
        Assert.Same(first, run.Picture);
    }

    [Fact]
    public async Task NextFrameCannotExceedThePixelBudget()
    {
        var first = Page(0);
        var (run, steps) = await Run([first, Page(20), Page(40)], maxPixels: Width * 125);
        Assert.Equal(ScrollStop.Limit, run.Stop);
        Assert.Equal(2, steps);
        Assert.Equal(Height + 20, run.Picture!.PixelHeight);
    }

    [Fact]
    public async Task AnOversizedFirstFrameIsRefusedBeforeScrolling()
    {
        var (run, steps) = await Run([Page(0)], maxPixels: Width * Height - 1);
        Assert.Equal(ScrollStop.Limit, run.Stop);
        Assert.Null(run.Picture);
        Assert.Equal(0, steps);
    }

    [Fact]
    public async Task MatchingUsesPhysicalPixelsAndStopsOnAChangedViewport()
    {
        var first = Page(0);
        var nextPixels = Page(26);
        var bytes = new byte[Width * Height * 4];
        nextPixels.CopyPixels(bytes, Width * 4, 0);
        var scaled = BitmapSource.Create(Width, Height, 144, 144, PixelFormats.Bgra32, null, bytes, Width * 4);
        scaled.Freeze();
        var resized = CaptureMarksTests.Picture(Width + 1, Height, Row);
        var (run, steps) = await Run([first, scaled, resized]);
        Assert.Equal(ScrollStop.WindowLost, run.Stop);
        Assert.Equal(2, steps);
        Assert.Equal(Height + 26, run.Picture!.PixelHeight);
        Assert.Equal(96, run.Picture.DpiX);
    }

    [Theory]
    [InlineData(-1900, 1200)]
    [InlineData(3900, -600)]
    public void WheelCoordinatesKeepSignedPhysicalPixels(int x, int y)
    {
        var packed = (int)ScrollCapture.WheelPoint(x, y)!.Value;
        Assert.Equal(x, unchecked((short)packed));
        Assert.Equal(y, unchecked((short)(packed >> 16)));
        Assert.Null(ScrollCapture.WheelPoint(short.MaxValue + 1, y));
        Assert.Null(ScrollCapture.WheelPoint(x, short.MinValue - 1));
    }

    [Fact]
    public async Task AChangingScrollbarCanBeOmittedWithoutChangingTheProvenPixels()
    {
        const int wide = 80, edge = 5;
        BitmapSource View(int start) => CaptureMarksTests.Picture(wide, Height, (x, y) =>
            x >= wide - edge ? Row(start, x) : Row(y + start, x));
        var (run, steps) = await Run([View(0), View(20), View(43)], edgeGutter: edge);
        Assert.Equal(ScrollStop.Complete, run.Stop);
        Assert.Equal(3, steps);
        var expected = CaptureMarksTests.Picture(wide - 2 * edge, Height + 43, (x, y) => Row(y, x + edge));
        Assert.Equal(CaptureMarksTests.Pixels(expected), CaptureMarksTests.Pixels(run.Picture!));
    }

    [Fact]
    public async Task AScrollbarAllowanceKeepsTheFullWidthWhenTheRowsMatch()
    {
        var (run, _) = await Run([Page(0), Page(22)], edgeGutter: 1);
        Assert.Equal(Width, run.Picture!.PixelWidth);
    }

    // ---- what may stand above the window ----

    private static readonly Int32Rect Screen = new(0, 0, 1920, 1080);
    // The main dock's window: see-through headroom above the surface that is seen and takes the mouse.
    private static readonly ScrollCapture.Above Dock = new(new Int32Rect(0, 936, 1920, 144), Own: true);
    private static bool PastTheDock(int x, int y) => !(x is >= 500 and < 1420 && y >= 1014);

    [Fact]
    public void TheDocksSeeThroughHeadroomCoversNothingButItsSurfaceDoes()
    {
        Assert.False(ScrollCapture.Covered(new(0, 0, 1920, 1014), [Dock], PastTheDock));   // a maximized window ends at the strip
        Assert.True(ScrollCapture.Covered(new(0, 0, 1920, 1080), [Dock], PastTheDock));
    }

    [Fact]
    public void AnotherProgramsWindowCountsByItsBoundsWhateverAClickWouldDo()
    {
        // A disabled window is skipped by the hit test, and a thin one can lie between two probes.
        foreach (var bounds in new[] { new Int32Rect(600, 300, 400, 500), new Int32Rect(3, 3, 5, 5), new Int32Rect(0, 0, 1, 1) })
            Assert.True(ScrollCapture.Covered(Screen, [new(bounds)], (_, _) => true));
        Assert.False(ScrollCapture.Covered(Screen, [new(Screen, LeftOut: true)], (_, _) => false));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public void AMaximizedWindowEndsWhereTheDocksSurfaceStarts(double scale)
    {
        // The dock's window reaches up past the surface the person sees: its headroom, as Dockhaven itself counts it.
        var window = new Int32Rect(0, 1080 - (int)(144 * scale), 1920, (int)(144 * scale));
        var surface = DockOverlap.DockPlace(window, DockEdge.Bottom, scale);
        Assert.InRange(surface.Y, window.Y + 1, 1079);
        bool Reaches(int x, int y) => y < surface.Y;
        Assert.False(ScrollCapture.Covered(new(0, 0, 1920, surface.Y), [new(window, Own: true)], Reaches));
        Assert.True(ScrollCapture.Covered(new(0, 0, 1920, surface.Y + 1), [new(window, Own: true)], Reaches));
    }

    [Fact]
    public void ASmallSolidThingInASeeThroughWindowIsFound()
    {
        var sheet = new ScrollCapture.Above(Screen, Own: true);
        Assert.False(ScrollCapture.Covered(Screen, [sheet], (_, _) => true));
        foreach (var (left, top) in new[] { (0, 0), (700, 333), (1904, 1064) })
            Assert.True(ScrollCapture.Covered(Screen, [sheet], (x, y) => !(x >= left && x < left + 16 && y >= top && y < top + 16)));
    }

    [Fact]
    public void ClickThroughWindowsOfOthersDoNotCountButDockhavensOwnStayOutOfThePicture()
    {
        var here = new Int32Rect(400, 300, 40, 40);
        Assert.False(ScrollCapture.Covered(Screen, [new(Screen, ClickThrough: true)], (_, _) => true));
        Assert.True(ScrollCapture.Covered(Screen, [new(here, ClickThrough: true, Own: true)], (_, _) => true));          // click ring, short message
        Assert.False(ScrollCapture.Covered(Screen, [new(here, ClickThrough: true, Own: true, LeftOut: true)], (_, _) => true)); // screen corners
        Assert.False(ScrollCapture.Covered(Screen, [new(new Int32Rect(1920, 0, 100, 100))], (_, _) => false));           // another display
    }

    [Fact]
    public void AThinStripAtAScreenEdgeIsCutOffInsteadOfRefusingTheWindow()
    {
        bool Trigger(int x, int y) => y < 1078;   // the dock that hides itself keeps two pixels that take the mouse
        bool Covered(Int32Rect area) => ScrollCapture.Covered(area, [Dock], Trigger);
        Assert.Equal(new Int32Rect(2, 2, 1916, 1076), ScrollCapture.ClearOfEdges(Screen, Screen, 2, Covered));
        var free = new Int32Rect(0, 0, 1920, 900);
        Assert.Equal(free, ScrollCapture.ClearOfEdges(free, Screen, 2, Covered));
        Assert.Equal(Screen, ScrollCapture.ClearOfEdges(Screen, Screen, 2, _ => true)); // something else covers it: reported as before
    }

    // ---- the part that scrolls ----

    [Fact]
    public void TheChildUnderThePointIsThePictureWhenItIsBigEnough()
    {
        var window = new Int32Rect(0, 0, 1920, 1014);
        Assert.Equal(new Int32Rect(300, 80, 1600, 900), ScrollCapture.Pane(window, new(300, 80, 1600, 900), 800, 500));
        Assert.Equal(new Int32Rect(300, 80, 1620, 934), ScrollCapture.Pane(window, new(300, 80, 1900, 2000), 800, 500)); // cut to what is seen
        Assert.Equal(window, ScrollCapture.Pane(window, new(790, 490, 60, 30), 800, 500));    // a small control
        Assert.Equal(window, ScrollCapture.Pane(window, new(900, 80, 900, 900), 800, 500));   // not under the point
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AColumnThatStandsStillIsCutOffLikeAFixedRow(bool scrollbar)
    {
        const int wide = 80, side = 30, edge = 5;
        BitmapSource View(int start) => CaptureMarksTests.Picture(wide, Height, (x, y) =>
            x < side ? Row(y * 7 % 251, x) : scrollbar && x >= wide - edge ? Row(start, x) : Row(y + start, x));
        var (run, steps) = await Run([View(0), View(20), View(43)], edgeGutter: edge);

        Assert.Equal(ScrollStop.Complete, run.Stop);
        Assert.Equal(3, steps);
        var width = wide - side - (scrollbar ? edge : 0);
        var expected = CaptureMarksTests.Picture(width, Height + 43, (x, y) => Row(y, x + side));
        Assert.Equal((width, Height + 43), (run.Picture!.PixelWidth, run.Picture.PixelHeight));
        Assert.Equal(CaptureMarksTests.Pixels(expected), CaptureMarksTests.Pixels(run.Picture));
    }

    // ---- a window that is slow, or does not answer ----

    [Fact]
    public async Task MotionThatStartsAfterTheSixthSampleIsNotTheEndOfThePage()
    {
        var first = Page(0);
        int steps = 0, samples = 0;
        BitmapSource Read() => steps == 0 || steps == 1 && ++samples <= 6 ? first : Page(28);
        var run = await ScrollCapture.RunAsync(Read, () => { steps++; return null; }, () => null, NoWait, answers: () => true);

        Assert.Equal(ScrollStop.Complete, run.Stop);
        Assert.Equal(Height + 28, run.Picture!.PixelHeight);
    }

    [Fact]
    public async Task AWindowThatRepaintsLateInTheLastRoundIsNotTheEndOfThePage()
    {
        var first = Page(0);
        int steps = 0, samples = 0;
        // Both short rounds see the old picture; the window draws after about 1.2 s.
        BitmapSource Read() => steps == 0 || steps == 1 && ++samples <= 15 ? first : Page(28);
        var run = await ScrollCapture.RunAsync(Read, () => { steps++; return null; }, () => null, NoWait, answers: () => true);

        Assert.Equal(ScrollStop.Complete, run.Stop);
        Assert.Equal(Height + 28, run.Picture!.PixelHeight);
    }

    [Fact]
    public async Task AColumnThatStartsToChangeEndsTheCaptureWithTheSurePart()
    {
        const int wide = 80, side = 30, blank = 10;
        // A side bar, blank space beside it, and further down a picture that reaches into that space.
        BitmapSource View(int start) => CaptureMarksTests.Picture(wide, Height, (x, y) =>
            x < side ? Row(y * 7 % 251, x) : x < side + blank && y + start < 125 ? Colors.White : Row(y + start, x));
        var (run, _) = await Run([View(0), View(20), View(43)]);

        Assert.Equal(ScrollStop.Uncertain, run.Stop);
        Assert.Equal((wide - side - blank, Height + 20), (run.Picture!.PixelWidth, run.Picture.PixelHeight));
    }

    [Fact]
    public async Task AWindowThatDoesNotAnswerIsNotComplete()
    {
        var first = Page(0);
        var run = await ScrollCapture.RunAsync(() => first, () => null, () => null, NoWait, answers: () => false);
        Assert.Equal(ScrollStop.NoAnswer, run.Stop);
        Assert.Same(first, run.Picture);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]   // Dockhaven runs as administrator, or UAC is off
    public void OnlyALesserDockhavenRefusesAnAdministratorsWindow(bool target, bool own, bool refused) =>
        Assert.Equal(refused, ScrollCapture.Refused(target, own));

    private static Task NoWait() => Task.CompletedTask;

    private static async Task<(ScrollResult Result, int Steps)> Run(BitmapSource[] frames, int maxPixels = 16_000_000, int edgeGutter = 0)
    {
        var steps = 0;
        var result = await ScrollCapture.RunAsync(() => frames[Math.Min(steps, frames.Length - 1)],
            () => { steps++; return null; }, () => null, NoWait, maxPixels, edgeGutter);
        return (result, steps);
    }
}
