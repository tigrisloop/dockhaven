using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Every order of keys around a held key, on a made-up clock: the sheet shows only for a key held alone.</summary>
public class HoldKeyDetectorTests
{
    private const uint Left = WindowsStartKey.Left, Right = WindowsStartKey.Right, E = 0x45, Shift = 0x10, RightCtrl = 0xA3;
    private const long Delay = 600;

    private static HoldKeyDetector Windows() => new([Left, Right], Delay);

    /// <summary>A press of a key that was not down, with no modifier held.</summary>
    private static HoldStep Press(HoldKeyDetector d, uint key, long now, bool modifier = false) => d.Down(key, now, wasDown: false, modifier);

    private static HoldStep Repeat(HoldKeyDetector d, uint key, long now) => d.Down(key, now, wasDown: true, otherModifier: false);

    private static bool Elapsed(HoldKeyDetector d, long now, bool stillDown = true, bool blocked = false) => d.Elapsed(now, stillDown, blocked);

    [Theory]
    [InlineData(Left)]
    [InlineData(Right)]
    public void AKeyHeldAloneShowsAfterTheDelay(uint key)
    {
        var d = Windows();
        Assert.Equal(HoldStep.Wait, Press(d, key, 1000));
        Assert.False(Elapsed(d, 1599));
        Assert.False(d.Took);
        Assert.Equal(1600, d.Due);
        Assert.True(Elapsed(d, 1600));
        Assert.True(d.Took);
        Assert.False(Elapsed(d, 1700)); // once
        Assert.Equal(HoldStep.LetGo, d.Up(key));
        Assert.True(d.Took); // still true for whoever else looks at this release
    }

    [Fact]
    public void ATapShowsNothing()
    {
        var d = Windows();
        Press(d, Left, 0);
        Assert.Equal(HoldStep.None, d.Up(Left));
        Assert.False(Elapsed(d, 5000));
        Assert.False(d.Took);
    }

    [Fact]
    public void WindowsThenAnotherKeyShowsNothing()
    {
        var d = Windows();
        Press(d, Left, 0);
        Assert.Equal(HoldStep.None, Press(d, E, 100));
        Assert.Equal(HoldStep.None, d.Up(E));
        Assert.Equal(HoldStep.None, Repeat(d, Left, 500)); // the held Windows key does not start again
        Assert.False(Elapsed(d, 5000));
        Assert.Equal(HoldStep.None, d.Up(Left));
    }

    [Fact]
    public void AModifierHeldBeforeTheKeyShowsNothing()
    {
        var d = Windows();
        Press(d, Shift, 0);
        Assert.Equal(HoldStep.None, Press(d, Left, 10, modifier: true));
        Assert.False(Elapsed(d, 5000));
    }

    [Fact]
    public void TheSecondWindowsKeyBeforeTheDelayShowsNothing()
    {
        var d = Windows();
        Press(d, Left, 0);
        Assert.Equal(HoldStep.None, Press(d, Right, 100, modifier: true));
        Assert.False(Elapsed(d, 5000));
        Assert.Equal(HoldStep.None, d.Up(Right));
        Assert.Equal(HoldStep.None, d.Up(Left));
    }

    [Theory]
    [InlineData(Left, Right)]
    [InlineData(Right, Left)]
    public void TheSecondWindowsKeyAfterTheSheetClosesIt_AndTheFirstReleaseIsStillTaken(uint first, uint second)
    {
        var d = Windows();
        Press(d, first, 0);
        Assert.True(Elapsed(d, Delay));
        Assert.Equal(HoldStep.Interrupted, Press(d, second, 700, modifier: true));
        Assert.Equal(HoldStep.None, d.Up(second));
        Assert.True(d.Took);
        Assert.Equal(HoldStep.LetGo, d.Up(first));
    }

    [Fact]
    public void ARepeatNeitherRestartsTheClockNorShowsEarly()
    {
        var d = Windows();
        Press(d, Left, 0);
        Assert.Equal(HoldStep.None, Repeat(d, Left, 500));
        Assert.Equal(HoldStep.None, Repeat(d, Left, 530));
        Assert.True(Elapsed(d, 600));
        Assert.Equal(HoldStep.None, Repeat(d, Left, 700));
    }

    [Fact]
    public void AnotherKeyAfterTheSheetClosesItOnce_AndTheReleaseIsStillTaken()
    {
        var d = Windows();
        Press(d, Left, 0);
        Elapsed(d, Delay);
        Assert.Equal(HoldStep.Interrupted, Press(d, E, 800));
        Assert.Equal(HoldStep.None, Press(d, E, 900));
        Assert.Equal(HoldStep.None, d.Up(E));
        Assert.Equal(HoldStep.LetGo, d.Up(Left));
        Assert.True(d.Took);
    }

    [Fact]
    public void AKeyNoLongerDownAtTheDelayShowsNothing() // a lock or a Windows prompt took the release
    {
        var d = Windows();
        Press(d, Left, 0);
        Assert.False(Elapsed(d, Delay, stillDown: false));
        Assert.Equal(HoldStep.Wait, Press(d, Left, 5000)); // and the next press counts as usual
        Assert.True(Elapsed(d, 5600));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFreshPressAfterALostReleaseStartsAgain(bool shown)
    {
        var d = Windows();
        Press(d, Left, 0);
        if (shown) Elapsed(d, Delay);
        Assert.Equal(HoldStep.Wait, Press(d, Left, 60_000));
        Assert.False(d.Took);
        Assert.False(Elapsed(d, 60_100));
        Assert.Equal(HoldStep.None, d.Up(Left)); // an ordinary tap
    }

    [Fact]
    public void AReleaseAloneDoesNothing() // remote desktop can send only the release
    {
        var d = Windows();
        Assert.Equal(HoldStep.None, d.Up(Left));
        Assert.Equal(HoldStep.None, d.Up(Right));
        Assert.False(Elapsed(d, 5000));
    }

    [Fact]
    public void ABlockedMomentShowsNothingAndTheReleaseIsLeftAlone()
    {
        var d = Windows();
        Press(d, Left, 0);
        Assert.False(Elapsed(d, Delay, blocked: true));
        Assert.False(Elapsed(d, Delay + 100));
        Assert.Equal(HoldStep.None, d.Up(Left));
        Assert.False(d.Took);
    }

    [Fact]
    public void WithRightCtrlTheWindowsKeyIsAnOrdinaryKey()
    {
        var d = new HoldKeyDetector([RightCtrl], Delay);
        Assert.Equal(HoldStep.None, Press(d, Left, 0));
        Assert.False(Elapsed(d, 5000));
        Assert.Equal(HoldStep.Wait, Press(d, RightCtrl, 6000));
        Assert.True(Elapsed(d, 6600));
        Assert.Equal(HoldStep.LetGo, d.Up(RightCtrl));
    }
}
