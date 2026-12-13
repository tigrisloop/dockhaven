using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// Reference for Baghdad (33.3152 N, 44.3661 E): Aladhan's Qibla service, https://api.aladhan.com/v1/qibla/33.3152/44.3661,
/// fetched 2026-12-11, returned 199.8173 degrees clockwise from true north.
/// </summary>
[Xunit.Collection("TimeFormat")]
public class QiblaTests : IDisposable
{
    public QiblaTests() => TimeFormat.ArabicOverride = false;
    public void Dispose() => TimeFormat.ArabicOverride = null;

    [Fact]
    public void BaghdadBearing() => Assert.Equal(199.8173, Qibla.Bearing(33.3152, 44.3661), 0.05);

    [Fact]
    public void BearingIsAlwaysInRange()
    {
        foreach (var (lat, lon) in new[] { (0.0, 0.0), (51.5, -0.12), (-33.9, 151.2), (35.7, 139.7), (90.0, 0.0), (-90.0, 0.0), (21.5, 39.8) })
            Assert.InRange(Qibla.Bearing(lat, lon), 0, 360);
    }

    [Theory]
    [InlineData(0, "N")]
    [InlineData(22.4, "N")]
    [InlineData(22.6, "NE")]
    [InlineData(90, "E")]
    [InlineData(199.8, "S")]
    [InlineData(225, "SW")]
    [InlineData(359.9, "N")]      // the round-up to 8 must wrap back to north
    public void EnglishDirection(double bearing, string expected) => Assert.Equal(expected, Qibla.Direction(bearing, arabic: false));

    [Theory]
    [InlineData(0, "شمال")]
    [InlineData(199.8, "جنوب")]
    [InlineData(225, "جنوب غرب")]
    [InlineData(359.9, "شمال")]
    public void ArabicDirection(double bearing, string expected) => Assert.Equal(expected, Qibla.Direction(bearing, arabic: true));

    [Fact]
    public void Describe()
    {
        Assert.Equal("Qibla 200° S", Qibla.Describe(199.8, arabic: false));
        TimeFormat.ArabicOverride = true;
        Assert.Equal("القبلة ٢٠٠° جنوب", Qibla.Describe(199.8, arabic: true));
    }
}
