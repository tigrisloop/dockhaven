using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>What is drawn on a captured picture, on made-up pictures. No test captures the screen.</summary>
public class CaptureMarksTests
{
    /// <summary>A made-up picture: each pixel's colour comes from its place.</summary>
    internal static BitmapSource Picture(int width, int height, Func<int, int, Color> at)
    {
        var bytes = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var color = at(x, y);
                var i = (y * width + x) * 4;
                (bytes[i], bytes[i + 1], bytes[i + 2], bytes[i + 3]) = (color.B, color.G, color.R, color.A);
            }
        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bytes, width * 4);
        picture.Freeze();
        return picture;
    }

    /// <summary>The colour of every pixel, as [y][x].</summary>
    internal static Color[][] Pixels(BitmapSource picture)
    {
        int width = picture.PixelWidth, height = picture.PixelHeight;
        var bytes = new byte[width * height * 4];
        new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0).CopyPixels(bytes, width * 4, 0);
        return Enumerable.Range(0, height).Select(y => Enumerable.Range(0, width).Select(x =>
        {
            var i = (y * width + x) * 4;
            return Color.FromArgb(bytes[i + 3], bytes[i + 2], bytes[i + 1], bytes[i]);
        }).ToArray()).ToArray();
    }

    private static Color Grey(int value) => Color.FromRgb((byte)value, (byte)value, (byte)value);
    private static Color Stripes(int x, int y) => (x + y) % 2 == 0 ? Colors.Black : Colors.White;
    private static Color Ramp(int x, int y) => Grey(x % 256);
    private static CaptureMark Box(MarkKind kind, double x1, double y1, double x2, double y2) => new(kind, new Point(x1, y1), new Point(x2, y2));
    private static IEnumerable<Color> Inside(Color[][] pixels, int left, int top, int right, int bottom) =>
        pixels.Skip(top).Take(bottom - top).SelectMany(row => row.Skip(left).Take(right - left));

    private static IReadOnlyList<int> Runs(IReadOnlyList<Color> row)
    {
        var runs = new List<int> { 1 };
        for (var i = 1; i < row.Count; i++)
            if (row[i] == row[i - 1]) runs[^1]++;
            else runs.Add(1);
        return runs;
    }

    [Theory]
    [InlineData(200)]   // four blocks and a rest
    [InlineData(97)]    // one pixel more than two blocks
    [InlineData(143)]   // one pixel less than three
    public void BlurIsMadeOfLargeBlocksAndLeavesNoNarrowOneAtTheEdge(int wide)
    {
        var done = Pixels(CaptureMarks.Render(Picture(256, 80, Ramp), [Box(MarkKind.Blur, 10, 20, 10 + wide, 50)]));
        foreach (var row in done.Skip(20).Take(30))
            Assert.All(Runs(row.Skip(10).Take(wide).ToArray()), run => Assert.True(run >= 48, $"a block {run} pixels wide"));
    }

    [Fact]
    public void TwoDifferentTextsOfTheSameWeightBlurToTheSamePixels()
    {
        // Thin strokes, at other places: what is left must not say where they were.
        BitmapSource Strokes(int shift) => Picture(96, 48, (x, _) => (x + shift) % 12 < 3 ? Colors.Black : Colors.White);
        var mark = Box(MarkKind.Blur, 0, 0, 96, 48);
        Assert.Equal(Pixels(CaptureMarks.Render(Strokes(0), [mark])), Pixels(CaptureMarks.Render(Strokes(5), [mark])));
    }

    [Fact]
    public void CoverIsOneSolidColourThatDoesNotDependOnWhatWasThere()
    {
        var mark = Box(MarkKind.Cover, 5, 5, 60, 30);
        var onStripes = Inside(Pixels(CaptureMarks.Render(Picture(80, 40, Stripes), [mark])), 5, 5, 60, 30).Distinct().ToArray();
        var onWhite = Inside(Pixels(CaptureMarks.Render(Picture(80, 40, (_, _) => Colors.White), [mark])), 5, 5, 60, 30).Distinct().ToArray();
        Assert.Single(onStripes);
        Assert.Equal(onStripes, onWhite);
        Assert.Equal(255, onStripes[0].A);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePictureKeepsItsSizeAndEverythingOutsideStaysAsItWas(bool cover)
    {
        var picture = Picture(150, 90, Stripes);
        var done = CaptureMarks.Render(picture, [Box(cover ? MarkKind.Cover : MarkKind.Blur, 20, 10, 120, 70)]);
        Assert.Equal((150, 90), (done.PixelWidth, done.PixelHeight));
        var (before, after) = (Pixels(picture), Pixels(done));
        for (var y = 0; y < 90; y++)
            for (var x = 0; x < 150; x++)
                if (x is < 20 or >= 120 || y is < 10 or >= 70) Assert.Equal(before[y][x], after[y][x]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APartPixelAtTheEdgeIsHiddenToo(bool cover)
    {
        // Dragged backwards, between pixels, and past the picture: rounded outwards and kept inside.
        var done = Pixels(CaptureMarks.Render(Picture(100, 60, Stripes), [Box(cover ? MarkKind.Cover : MarkKind.Blur, 400, 300, 30.6, 20.4)]));
        Assert.Single(Inside(done, 30, 20, 100, 60).Distinct());
    }

    /// <summary>A large seven-segment digit in black on white; 2 and 5 have the same ink at other places.</summary>
    private static BitmapSource Digit(int digit) => Picture(320, 260, (x, y) =>
    {
        bool Bar(int left, int top, int wide, int high) => x / 2 >= left && x / 2 < left + wide && y >= top && y < top + high;
        var ink = Bar(40, 10, 80, 20) || Bar(40, 120, 80, 20) || Bar(40, 230, 80, 20)
            || (digit == 2 ? Bar(120, 30, 20, 90) || Bar(20, 140, 20, 90) : Bar(20, 30, 20, 90) || Bar(120, 140, 20, 90));
        return ink ? Colors.Black : Colors.White;
    });

    [Fact]
    public void BlurOfTwoLargeDigitsWithTheSameInkGivesTheSamePixels()
    {
        var mark = Box(MarkKind.Blur, 0, 0, 320, 260);
        var two = Pixels(CaptureMarks.Render(Digit(2), [mark]));
        Assert.Equal(two, Pixels(CaptureMarks.Render(Digit(5), [mark])));
        Assert.True(two.SelectMany(row => row).Distinct().Count() > 1, "it still looks like a blur");
    }

    // ---- the list ----

    [Fact]
    public void UndoAndRedoStepThroughWhatWasDone()
    {
        var marks = new CaptureMarks();
        Assert.False(marks.Undo());
        Assert.False(marks.Redo());
        var (first, second, third) = (Box(MarkKind.Arrow, 0, 0, 40, 40), Box(MarkKind.Blur, 0, 0, 60, 60), Box(MarkKind.Cover, 1, 1, 9, 9));
        marks.Add(first);
        marks.Add(second);
        Assert.True(marks.Undo());
        Assert.Equal([first], marks.All);
        Assert.True(marks.Redo());
        Assert.Equal([first, second], marks.All);
        marks.Undo();
        marks.Add(third);
        Assert.False(marks.Redo()); // a new mark: what was undone is gone
        Assert.Equal([first, third], marks.All);
    }

    [Fact]
    public void TheMarkOnTopUnderAPointIsTakenOffAndUndoBringsItBack()
    {
        var marks = new CaptureMarks();
        var (blur, highlight, arrow) = (Box(MarkKind.Blur, 0, 0, 100, 100), Box(MarkKind.Highlight, 10, 10, 90, 90), Box(MarkKind.Arrow, 20, 20, 80, 80));
        marks.Add(highlight);
        marks.Add(arrow);
        marks.Add(blur); // drawn under the others, wherever it stands in the list
        Assert.False(marks.RemoveAt(new Point(300, 300), 1));
        Assert.True(marks.RemoveAt(new Point(50, 51), 1));
        Assert.Equal([highlight, blur], marks.All);
        Assert.True(marks.RemoveAt(new Point(50, 51), 1));
        Assert.Equal([blur], marks.All);
        marks.Undo();
        Assert.Equal([highlight, blur], marks.All);
    }

    [Fact]
    public void AnArrowIsOnlyHitNearItsLine()
    {
        var marks = new CaptureMarks();
        marks.Add(Box(MarkKind.Arrow, 10, 10, 90, 90));
        Assert.False(marks.RemoveAt(new Point(80, 20), 1)); // inside its rectangle, far from the line
        Assert.True(marks.RemoveAt(new Point(52, 50), 1));
    }

    // ---- what is drawn ----

    private static readonly Color Paper = Colors.White;
    private static BitmapSource White(int width = 400, int height = 200) => Picture(width, height, (_, _) => Paper);

    /// <summary>The smallest rectangle that holds every pixel that changed.</summary>
    private static Rect Changed(BitmapSource before, BitmapSource after)
    {
        var (a, b) = (Pixels(before), Pixels(after));
        var rect = Rect.Empty;
        for (var y = 0; y < a.Length; y++)
            for (var x = 0; x < a[y].Length; x++)
                if (a[y][x] != b[y][x]) rect.Union(new Rect(x, y, 1, 1));
        return rect;
    }

    private static BitmapSource Drawn(BitmapSource picture, params CaptureMark[] marks)
    {
        BitmapSource done = null!;
        Sta.Run(() => done = CaptureMarks.Render(picture, marks));
        return done;
    }

    [Fact]
    public void AHighlightColoursItsRectangleAndKeepsTheTextUnderItReadable()
    {
        var picture = Picture(200, 100, (x, _) => x < 100 ? Colors.Black : Colors.White);
        var done = Pixels(Drawn(picture, Box(MarkKind.Highlight, 20, 20, 180, 80)));
        Assert.True(done[50][150].B < 180 && done[50][150].R > 220, "white paper turns yellow");
        Assert.True(done[50][50].R < 120, "black ink stays dark");
        Assert.Equal(Colors.White, done[10][150]);
    }

    [Fact]
    public void AnArrowRunsFromItsStartToItsEnd()
    {
        var picture = White();
        var changed = Changed(picture, Drawn(picture, Box(MarkKind.Arrow, 50, 100, 350, 100)));
        Assert.InRange(changed.Left, 40, 52);
        Assert.InRange(changed.Right, 348, 360);
        Assert.InRange(changed.Height, 8, 60);
        Assert.InRange(changed.Top + changed.Height / 2, 97, 103);
    }

    [Fact]
    public void AClickWithTheArrowDrawsNothingThatCouldCrash()
    {
        var picture = White();
        Assert.Equal(400, Drawn(picture, Box(MarkKind.Arrow, 50, 100, 50, 100), Box(MarkKind.Highlight, 7, 7, 7, 7), Box(MarkKind.Text, 5, 5, 5, 5)).PixelWidth);
    }

    [Theory]
    [InlineData("Save here", false)]
    [InlineData("احفظ هنا", true)]
    [InlineData("سعر 25 USD", true)]   // mixed: the first letter decides
    [InlineData("25. مرحبا", true)]    // digits and dots have no direction
    [InlineData("Hello مرحبا", false)]
    [InlineData("123", false)]
    [InlineData("שלום", true)]
    public void TheFirstLetterSaysWhichWayTheTextRuns(string text, bool rightToLeft) => Assert.Equal(rightToLeft, CaptureMarks.RightToLeft(text));

    [Fact]
    public void TextRunsFromItsPointTowardsWhereItsLanguageReads()
    {
        var picture = White();
        var english = Changed(picture, Drawn(picture, new CaptureMark(MarkKind.Text, new Point(200, 50), new Point(200, 50), "Save here")));
        var arabic = Changed(picture, Drawn(picture, new CaptureMark(MarkKind.Text, new Point(200, 50), new Point(200, 50), "احفظ هنا")));
        Assert.InRange(english.Left, 198, 202);
        Assert.True(english.Right > 240);
        Assert.InRange(arabic.Right, 198, 202);
        Assert.True(arabic.Left < 160);
        Assert.InRange(arabic.Top, 48, 52);
    }

    /// <summary>The white letters of a drawn text mark, counted inside what changed.</summary>
    private static int Ink(BitmapSource before, BitmapSource after)
    {
        var box = Changed(before, after);
        return Inside(Pixels(after), (int)box.Left + 3, (int)box.Top + 3, (int)box.Right - 3, (int)box.Bottom - 3).Count(c => c.G > 200 && c.B > 200);
    }

    private static CaptureMark Words(double x, double y, string text) => new(MarkKind.Text, new Point(x, y), new Point(x, y), text);

    [Theory]
    [InlineData("احفظ هنا من فضلك", 20)]   // right to left, near the left edge
    [InlineData("Save this here please", 380)]
    public void TextNearASideStaysWholeInThePicture(string text, double x)
    {
        var picture = White();
        var middle = Changed(picture, Drawn(picture, Words(200, 50, text)));
        var edge = Changed(picture, Drawn(picture, Words(x, 50, text)));
        Assert.InRange(edge.Width, middle.Width - 1, middle.Width + 1);
    }

    [Fact]
    public void TextNearTheBottomStaysWholeInThePicture()
    {
        var picture = White();
        var middle = Changed(picture, Drawn(picture, Words(100, 50, "Save here")));
        var edge = Changed(picture, Drawn(picture, Words(100, 195, "Save here")));
        Assert.InRange(edge.Height, middle.Height - 1, middle.Height + 1);
    }

    [Theory]
    [InlineData("احفظ هذا الملف هنا من فضلك قبل أن تغلق النافذة")]
    [InlineData("Save this file here before you close the window")]
    public void TextWiderThanThePictureIsWrapped(string text)
    {
        var (wide, narrow) = (White(900, 200), White(220, 200));
        var line = Drawn(wide, Words(450, 20, text));
        var wrapped = Drawn(narrow, Words(110, 20, text));
        Assert.True(Changed(narrow, wrapped).Height > Changed(wide, line).Height * 1.5, $"{Changed(narrow, wrapped)}");
        Assert.InRange(Ink(narrow, wrapped), Ink(wide, line) * 0.8, Ink(wide, line) * 1.2); // every letter, and inside the box
    }

    [Theory]
    [InlineData("احفظ هذا الملف هنا من فضلك قبل أن تغلق النافذة", 220, 40)]
    [InlineData("احفظ هذا الملف هنا من فضلك قبل أن تغلق النافذة", 120, 60)]
    [InlineData("Save this file here before you close the window", 220, 40)]
    [InlineData("احفظ هنا", 300, 20)]
    public void WrappedTextFitsALowPictureToo(string text, int width, int height)
    {
        var (words, box, _) = CaptureMarks.Label(Words(width / 2.0, 0, text), CaptureMarks.Unit(width, height), new Size(width, height));
        Assert.True(box.Top >= 0 && box.Bottom <= height && box.Left >= 0 && box.Right <= width, $"{box}");
        Assert.True(words.Height <= box.Height);
    }

    [Fact]
    public void TextThatFitsKeepsItsSize()
    {
        var mark = Words(100, 10, "Save here");
        Assert.Equal(CaptureMarks.Label(mark, 1, null).Box.Height, CaptureMarks.Label(mark, 1, new Size(400, 200)).Box.Height);
    }

    [Fact]
    public void ArabicWithNumbersIsDrawnRightToLeft()
    {
        // In a right-to-left line the Latin part of "سعر 25 USD" stands to the left of the Arabic word.
        var picture = White();
        var mixed = Drawn(picture, new CaptureMark(MarkKind.Text, new Point(300, 50), new Point(300, 50), "سعر 25 USD"));
        var other = Drawn(picture, new CaptureMark(MarkKind.Text, new Point(300, 50), new Point(300, 50), "سعر 25 EUR"));
        var changed = Changed(mixed, other);
        var all = Changed(picture, mixed);
        Assert.True(changed.Right < all.Left + all.Width * 0.7, $"the currency is drawn at {changed}, the text at {all}");
    }

    [Fact]
    public void StepsAreNumberedInTheOrderTheyStandAndTheNumbersCloseUp()
    {
        CaptureMark Step(double x) => new(MarkKind.Step, new Point(x, 100), new Point(x, 100));
        var picture = White();
        var two = Drawn(picture, Step(100), Step(300));
        var alone = Drawn(picture, Step(300));
        Assert.NotEqual(Pixels(two)[..].SelectMany(r => r.Skip(250)), Pixels(alone).SelectMany(r => r.Skip(250))); // "2" against "1"
        var both = Drawn(picture, Step(300), Step(100));
        Assert.Equal(Pixels(alone).SelectMany(r => r.Skip(250)), Pixels(both).SelectMany(r => r.Skip(250))); // first again: "1"
    }

    [Fact]
    public void BlurAlsoHidesWhatIsUnderAMarkDrawnBeforeIt()
    {
        var picture = Picture(200, 100, Stripes);
        var done = Pixels(Drawn(picture, Box(MarkKind.Highlight, 0, 0, 200, 100), Box(MarkKind.Blur, 0, 0, 200, 100)));
        foreach (var row in done) Assert.All(Runs(row), run => Assert.True(run >= 48));
    }

    [Fact]
    public void DrawingLeavesTheRestOfThePictureExactlyAsItWas()
    {
        var picture = Picture(400, 200, Ramp);
        var done = Pixels(Drawn(picture, Box(MarkKind.Arrow, 50, 150, 150, 150)));
        Assert.Equal(Pixels(picture).Take(100), done.Take(100));
    }

    [Fact]
    public void WhatIsBakedInStaysWhateverIsUndoneAndTheDrawnMarksCanStillBeUndone()
    {
        var page = Picture(256, 120, Stripes);
        var marks = new CaptureMarks();
        marks.Add(Box(MarkKind.Arrow, 10, 100, 200, 100));
        marks.Add(Box(MarkKind.Blur, 10, 10, 110, 60));
        marks.Add(Box(MarkKind.Cover, 130, 10, 200, 60));
        var shown = Pixels(CaptureMarks.Render(page, marks.All));

        var (baked, keep) = marks.Bake(page);
        keep();

        Assert.Equal(shown, Pixels(CaptureMarks.Render(baked, marks.All)));
        Assert.Equal(MarkKind.Arrow, Assert.Single(marks.All).Kind);
        var hidden = Inside(Pixels(baked), 10, 10, 110, 60).Concat(Inside(Pixels(baked), 130, 10, 200, 60)).ToList();
        Assert.True(marks.Undo());                     // the arrow goes
        Assert.Empty(marks.All);
        Assert.False(marks.Undo());                    // no step is left that only had blur or cover in it
        var after = Pixels(CaptureMarks.Render(baked, marks.All));
        Assert.Equal(hidden, Inside(after, 10, 10, 110, 60).Concat(Inside(after, 130, 10, 200, 60)));
        Assert.True(marks.Redo());
        Assert.False(marks.Redo());
    }

    [Fact]
    public void BakingWithNothingToHideKeepsThePictureAndTheSteps()
    {
        var page = Picture(64, 64, Stripes);
        var marks = new CaptureMarks();
        marks.Add(Box(MarkKind.Arrow, 0, 0, 40, 40));
        Assert.Same(page, marks.Bake(page).Picture);
        Assert.True(marks.Undo());
    }
}
