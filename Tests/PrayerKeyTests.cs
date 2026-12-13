using System.Globalization;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class PrayerKeyTests
{
    [Fact]
    public void LocationKeyDoesNotDependOnTheCurrentCulture()
    {
        var place = new CityResult("Amarah", "Maysan", "Iraq", "IQ", 31.8397, 47.1446);
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var english = PrayerSchedule.LocationKey(place);
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal(english, PrayerSchedule.LocationKey(place));
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }
}
