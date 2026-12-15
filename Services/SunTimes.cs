namespace Dockhaven.Services;

/// <summary>
/// Where the sun is, worked out on this PC (no network). The formulas are NOAA's solar calculator
/// (https://gml.noaa.gov/grad/solcalc/calcdetails.html, Jean Meeus, "Astronomical Algorithms"); the answer is good to about a minute.
/// Working from the sun's height at an exact moment (not from a "local date") means time zones, daylight saving, sleep and
/// polar day or night need no special cases.
/// </summary>
internal static class SunTimes
{
    /// <summary>The sun's centre is 0.833 degrees below the horizon when its upper edge touches it (size of the disc plus refraction).</summary>
    private const double HorizonDegrees = -0.833;

    private static double Rad(double degrees) => degrees * Math.PI / 180;
    private static double Deg(double radians) => radians * 180 / Math.PI;

    /// <summary>The sun's height above the horizon in degrees at a moment, for a latitude (north +) and longitude (east +).</summary>
    public static double Elevation(DateTime utc, double latitude, double longitude)
    {
        var jd = new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds() / 86400000.0 + 2440587.5;
        var t = (jd - 2451545.0) / 36525.0;
        var l0 = (280.46646 + t * (36000.76983 + t * 0.0003032)) % 360;
        var m = 357.52911 + t * (35999.05029 - 0.0001537 * t);
        var e = 0.016708634 - t * (0.000042037 + 0.0000001267 * t);
        var mr = Rad(m);
        var c = Math.Sin(mr) * (1.914602 - t * (0.004817 + 0.000014 * t))
            + Math.Sin(2 * mr) * (0.019993 - 0.000101 * t) + Math.Sin(3 * mr) * 0.000289;
        var omega = 125.04 - 1934.136 * t;
        var lambda = l0 + c - 0.00569 - 0.00478 * Math.Sin(Rad(omega));
        var epsilon0 = 23 + (26 + (21.448 - t * (46.815 + t * (0.00059 - t * 0.001813))) / 60) / 60;
        var epsilon = epsilon0 + 0.00256 * Math.Cos(Rad(omega));
        var declination = Math.Asin(Math.Sin(Rad(epsilon)) * Math.Sin(Rad(lambda)));
        var y = Math.Pow(Math.Tan(Rad(epsilon) / 2), 2);
        var l0r = Rad(l0);
        var equationOfTime = 4 * Deg(y * Math.Sin(2 * l0r) - 2 * e * Math.Sin(mr)
            + 4 * e * y * Math.Sin(mr) * Math.Cos(2 * l0r) - 0.5 * y * y * Math.Sin(4 * l0r) - 1.25 * e * e * Math.Sin(2 * mr));
        var utcMinutes = utc.TimeOfDay.TotalMinutes;
        var solarMinutes = ((utcMinutes + equationOfTime + 4 * longitude) % 1440 + 1440) % 1440;
        var hourAngle = Rad(solarMinutes / 4 - 180);
        var lat = Rad(latitude);
        var cosZenith = Math.Sin(lat) * Math.Sin(declination) + Math.Cos(lat) * Math.Cos(declination) * Math.Cos(hourAngle);
        return 90 - Deg(Math.Acos(Math.Clamp(cosZenith, -1, 1)));
    }

    /// <summary>Is the sun up (its upper edge above the horizon) at this moment?</summary>
    public static bool IsDaylight(DateTime utc, double latitude, double longitude) =>
        Elevation(utc, latitude, longitude) > HorizonDegrees;

    /// <summary>
    /// The next moment (UTC) the sun rises or sets after <paramref name="from"/>, to the minute, or null when it neither rises nor
    /// sets within two days (polar day or night).
    /// </summary>
    public static DateTime? NextChange(DateTime from, double latitude, double longitude)
    {
        from = DateTime.SpecifyKind(from, DateTimeKind.Utc);
        var daylight = IsDaylight(from, latitude, longitude);
        var low = from;
        for (var step = 1; step <= 48 * 6; step++)
        {
            var high = from.AddMinutes(step * 10);
            if (IsDaylight(high, latitude, longitude) != daylight)
            {
                // Narrow the ten-minute window down to the minute.
                var lo = low;
                var hi = high;
                while ((hi - lo).TotalSeconds > 30)
                {
                    var middle = lo.AddTicks((hi - lo).Ticks / 2);
                    if (IsDaylight(middle, latitude, longitude) == daylight) lo = middle; else hi = middle;
                }
                return hi;
            }
            low = high;
        }
        return null;
    }
}
