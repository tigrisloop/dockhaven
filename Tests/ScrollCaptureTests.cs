using System.Windows.Media;
using System.Windows.Media.Imaging;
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

    private static Task NoWait() => Task.CompletedTask;

    private static async Task<(ScrollResult Result, int Steps)> Run(BitmapSource[] frames, int maxPixels = 16_000_000, int edgeGutter = 0)
    {
        var steps = 0;
        var result = await ScrollCapture.RunAsync(() => frames[Math.Min(steps, frames.Length - 1)],
            () => { steps++; return null; }, () => null, NoWait, maxPixels, edgeGutter);
        return (result, steps);
    }
}
