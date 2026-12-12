using Dockhaven.Widgets;

namespace Dockhaven.Tests;

public class QiblaCompassTests
{
    [Theory]
    [InlineData(200, 0, 200)]
    [InlineData(200, 200, 0)]   // facing the Qibla: the arrow points straight up
    [InlineData(20, 90, 290)]
    [InlineData(10, 350, 20)]
    public void ArrowTurnsByBearingMinusHeading(double bearing, double heading, double expected) => Assert.Equal(expected, QiblaCompass.Angle(bearing, heading), 6);
}
