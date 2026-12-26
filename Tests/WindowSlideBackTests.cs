using System.Windows;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public sealed class WindowSlideBackTargetTests
{
    private const int Caption = 0x00C00000, Sizing = 0x00040000, Popup = unchecked((int)0x80000000), Tool = 0x80, NoActivate = 0x08000000;

    /// <summary>One display with a 40 px bar (or a dock) at the bottom.</summary>
    private static readonly (Int32Rect Display, Int32Rect Work)[] One = [(new(0, 0, 1920, 1080), new(0, 0, 1920, 1040))];

    /// <summary>A second display to the right, with its bar at the top.</summary>
    private static readonly (Int32Rect Display, Int32Rect Work)[] Two = [One[0], (new(1920, 0, 2560, 1440), new(1920, 60, 2560, 1380))];

    private static SlideFacts Window(int x, int y, int width = 800, int height = 500, int style = Caption | Sizing) =>
        new(WindowTraits.None, style, 0, Snapped: false, new(x, y, width, height));

    private static Int32Rect? Target(SlideFacts window, (Int32Rect, Int32Rect)[]? screens = null) =>
        WindowSlideBack.Target(window, screens ?? One);

    [Theory]
    [InlineData(100, 700, 100, 540)]    // under the bar at the bottom
    [InlineData(-300, 200, 0, 200)]     // off the left edge
    [InlineData(1500, 200, 1120, 200)]  // off the right edge
    [InlineData(100, -80, 100, 0)]      // the title bar above the top
    [InlineData(1700, 900, 1120, 540)]  // off two edges at once
    public void AWindowPartlyOutsideTheWorkAreaGoesBackInside(int x, int y, int toX, int toY) =>
        Assert.Equal(new Int32Rect(toX, toY, 800, 500), Target(Window(x, y)));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1120, 540)]
    [InlineData(400, 300)]
    [InlineData(-2, 542)]   // two pixels of rounding
    public void AWindowInsideStays(int x, int y) => Assert.Null(Target(Window(x, y)));

    [Fact]
    public void ThreePixelsAreOutside() => Assert.Equal(new Int32Rect(0, 0, 800, 500), Target(Window(-3, 0)));

    /// <summary>With auto-hide on nothing is reserved: the work area is the whole display, so only its edges count.</summary>
    [Fact]
    public void WithNothingReservedOnlyTheEdgesOfTheScreenCount()
    {
        (Int32Rect, Int32Rect)[] bare = [(new(0, 0, 1920, 1080), new(0, 0, 1920, 1080))];
        Assert.Null(Target(Window(100, 580), bare));
        Assert.Equal(new Int32Rect(100, 580, 800, 500), Target(Window(100, 700), bare));
    }

    [Fact]
    public void AWindowTooLargeIsMadeToFitWhenItCanBeSized() =>
        Assert.Equal(new Int32Rect(0, 0, 1920, 1040), Target(Window(-20, 30, 2000, 1200)));

    [Fact]
    public void AWindowOfAFixedSizeKeepsItAndShowsItsTopLeft()
    {
        Assert.Equal(new Int32Rect(0, 0, 2000, 1200), Target(Window(100, 30, 2000, 1200, Caption)));
        Assert.Null(Target(Window(0, 0, 2000, 1200, Caption))); // nothing more to do for it
    }

    [Theory]
    [InlineData(nameof(WindowTraits.Hidden))]
    [InlineData(nameof(WindowTraits.Cloaked))]
    [InlineData(nameof(WindowTraits.Minimized))]
    [InlineData(nameof(WindowTraits.Maximized))]
    [InlineData(nameof(WindowTraits.FullScreen))]
    [InlineData(nameof(WindowTraits.Elevated))]
    [InlineData(nameof(WindowTraits.Hung))]
    [InlineData(nameof(WindowTraits.Parked))]
    [InlineData(nameof(WindowTraits.Dragged))]
    [InlineData(nameof(WindowTraits.Own))]
    public void SomeWindowsAreLeftAlone(string trait) =>
        Assert.Null(Target(Window(-300, 200) with { Traits = Enum.Parse<WindowTraits>(trait) }));

    [Fact]
    public void ASnappedWindowIsLeftAlone() => Assert.Null(Target(Window(-300, 200) with { Snapped = true }));

    [Theory]
    [InlineData(Caption, Tool)]          // a tool window
    [InlineData(Caption, NoActivate)]    // never the window in front: an overlay or a notification
    [InlineData(Popup, 0)]               // a menu, a splash screen, a pop-up of its own making
    public void SomethingThatIsNotAnAppWindowIsLeftAlone(int style, int exStyle) =>
        Assert.Null(Target(Window(-300, 200) with { Style = style, ExStyle = exStyle }));

    [Fact]
    public void AWindowThatNoDisplayShowsIsLeftAlone() => Assert.Null(Target(Window(-2000, 200)));

    [Fact]
    public void AWindowOnTwoDisplaysStaysThere() => Assert.Null(Target(Window(1500, 200), Two));

    [Fact]
    public void AnEdgeThatOnlyPokesIntoTheNextDisplayIsSlidBack() =>
        Assert.Equal(new Int32Rect(1120, 200, 800, 500), Target(Window(1150, 200), Two));

    [Fact]
    public void AWindowGoesIntoTheWorkAreaOfItsOwnDisplay() =>
        Assert.Equal(new Int32Rect(2500, 60, 800, 500), Target(Window(2500, 10), Two));
}
