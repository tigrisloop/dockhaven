using Dockhaven.Services;

namespace Dockhaven.Tests;

public class ShakeDetectorTests
{
    /// <summary>Sweeps left and right over <paramref name="width"/> pixels, one point every 10 ms, five points a sweep.</summary>
    private static int Shake(ShakeDetector detector, int width, int sweeps, int stepMs = 10, long start = 1000)
    {
        int fired = 0, x = 500;
        var time = start;
        for (var sweep = 0; sweep < sweeps; sweep++)
            for (var i = 1; i <= 5; i++)
            {
                x = 500 + (sweep % 2 == 0 ? width * i / 5 : width - width * i / 5);
                if (detector.Add(x, 500, time += stepMs)) fired++;
            }
        return fired;
    }

    [Fact]
    public void QuickSweepsBackAndForthAreAShake() => Assert.True(Shake(new ShakeDetector(), 200, 8) > 0);

    [Fact]
    public void AStraightMoveIsNot()
    {
        var detector = new ShakeDetector();
        for (var i = 0; i <= 60; i++) Assert.False(detector.Add(i * 50, 500, 1000 + i * 10));
    }

    [Fact]
    public void SmallJittersDoNothing()
    {
        var detector = new ShakeDetector();
        for (var i = 0; i < 2000; i++) Assert.False(detector.Add(500 + (i % 2) * 3, 500 + (i % 3), 1000 + i * 8));
    }

    /// <summary>800 pixels of path in a box 100 wide: eight times the box, but under the 1000 pixels it takes.</summary>
    [Fact]
    public void AShortPathIsNotEnoughHoweverSmallItsBox() => Assert.Equal(0, Shake(new ShakeDetector(), 100, 8));

    /// <summary>The same sweeps at 120 ms a point: no 0.7 s of them holds 1000 pixels.</summary>
    [Fact]
    public void SlowSweepsAreNot() => Assert.Equal(0, Shake(new ShakeDetector(), 200, 8, stepMs: 120));

    /// <summary>A circle of 600 pixels is 1885 long in a box of 849 diagonal: 2.2 times, not more than 4.</summary>
    [Fact]
    public void ALargeCircleIsNot()
    {
        var detector = new ShakeDetector();
        for (var i = 0; i <= 60; i++)
            Assert.False(detector.Add(1000 + (int)(300 * Math.Cos(i * Math.PI / 30)), 1000 + (int)(300 * Math.Sin(i * Math.PI / 30)), 1000 + i * 10));
    }

    /// <summary>A path 3.5 times its box does not count, one 4.5 times does (box 400 wide).</summary>
    [Theory]
    [InlineData(1400, false)]
    [InlineData(1800, true)]
    public void ThePathHasToBeFourTimesTheBox(int path, bool shake)
    {
        var detector = new ShakeDetector();
        int x = 0, direction = 1, fired = 0;
        for (var i = 0; i <= path / 100; i++)
        {
            if (detector.Add(x, 500, 1000 + i * 10)) fired++;
            if (x + direction * 100 is > 400 or < 0) direction = -direction;
            x += direction * 100;
        }
        Assert.Equal(shake, fired > 0);
    }

    [Fact]
    public void AfterAShakeItStartsOver()
    {
        var detector = new ShakeDetector();
        var time = 1000L;
        var x = 0;
        for (var i = 0; !detector.Add(x = i % 2 * 300, 500, time += 10); i++) Assert.True(i < 20);
        Assert.False(detector.Add(x == 0 ? 300 : 0, 500, time + 10));
    }

    [Fact]
    public void WhatWasBeforeAPauseDoesNotCount()
    {
        var detector = new ShakeDetector();
        Assert.Equal(0, Shake(detector, 200, 4)); // 800 pixels
        Assert.Equal(0, Shake(detector, 200, 4, start: 5000));
    }

    [Fact]
    public void AMoveAllocatesNothing()
    {
        var detector = new ShakeDetector();
        Shake(detector, 200, 8); // once, so the code is compiled
        var seen = new long[3];
        for (var run = 0; run < 3; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 10_000; i++) detector.Add(i % 400, i % 300, 100_000 + 10_000 * run + i);
            seen[run] = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.True(seen.All(bytes => bytes == 0), "PROBE " + string.Join(", ", seen));
    }
}
