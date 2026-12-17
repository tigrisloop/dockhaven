using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class PrayerAzanCustomTests
{
    [Theory]
    [InlineData(@"C:\a\azan.mp3", 500_000, true)]
    [InlineData(@"C:\a\azan.WAV", 500_000, true)]
    [InlineData(@"C:\a\azan.m4a", 15L * 1024 * 1024, true)]
    [InlineData(@"C:\a\azan.m4a", 15L * 1024 * 1024 + 1, false)]
    [InlineData(@"C:\a\azan.exe", 500_000, false)]
    [InlineData(@"C:\a\azan.mp3", 100, false)]
    [InlineData(@"\\server\share\azan.mp3", 500_000, false)]
    [InlineData(@"azan.mp3", 500_000, false)]
    [InlineData(null, 500_000, false)]
    public void OnlyLocalAudioOfSensibleSizeIsAccepted(string? path, long length, bool expected) =>
        Assert.Equal(expected, PrayerAzan.IsAcceptableCustom(path, length));

    [Fact]
    public void OffByDefault() => Assert.False(new Preferences().AzanCustom);
}
