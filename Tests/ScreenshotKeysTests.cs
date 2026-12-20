using Dockhaven.Services;

namespace Dockhaven.Tests;

public class ScreenshotKeysTests
{
    [Theory]
    [InlineData(0x2C, false, false, true)]  // Print Screen
    [InlineData(0x53, true, true, true)]    // Win+Shift+S
    [InlineData(0x53, true, false, false)]  // Win+S is search
    [InlineData(0x53, false, true, false)]  // Shift+S types a letter
    [InlineData(0x41, true, true, false)]
    public void OnlyScreenshotKeysCount(uint key, bool windows, bool shift, bool expected) =>
        Assert.Equal(expected, ScreenshotKeys.IsScreenshot(key, windows, shift));

    [Fact]
    public void TheHookIsOffUntilArmed()
    {
        using var keys = new ScreenshotKeys();
        Assert.False(keys.Armed);
    }
}
