using System.Globalization;
using System.Runtime.InteropServices;

namespace Dockhaven.Services;

/// <summary>
/// The units the Windows region asks for, and the one place a temperature is written. Reports stay in °C and are converted here when shown.
/// </summary>
internal static class RegionUnits
{
    /// <summary>The region's measurement system (LOCALE_IMEASURE, with the user's own override). Read each time, so a change in Windows counts.</summary>
    internal static bool Metric
    {
        get
        {
            const uint measure = 0x0D, asNumber = 0x20000000; // LOCALE_IMEASURE, LOCALE_RETURN_NUMBER: 0 is metric, 1 is US
            return GetLocaleInfoEx(null, measure | asNumber, out var system, sizeof(int) / sizeof(char)) == 0 || system == 0;
        }
    }

    /// <summary>"c" and "f" are choices; anything else (the default, "auto") follows the region.</summary>
    internal static bool IsFahrenheit(string? setting, bool metric) => setting switch { "c" => false, "f" => true, _ => !metric };

    internal static bool IsFahrenheit(string? setting) => IsFahrenheit(setting, Metric);

    /// <summary>"21°" from a report's °C, "–" when the report has no number.</summary>
    internal static string Degrees(double celsius, bool fahrenheit) => double.IsFinite(celsius)
        // Adding zero turns -0 into 0.
        ? (Math.Round(fahrenheit ? celsius * 9 / 5 + 32 : celsius) + 0.0).ToString("0", CultureInfo.InvariantCulture) + "°" : "–";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetLocaleInfoEx(string? localeName, uint type, out int data, int size);
}
