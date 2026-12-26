using System.Globalization;

namespace Dockhaven.Services;

/// <summary>One answer of the calculator: what it shows, what it was, and what Enter puts on the clipboard (null: nothing yet).</summary>
internal sealed record CalcAnswer(string Value, string Detail = "", string? Copy = null, Task? Pending = null);

/// <summary>What the converters of the calculator share.</summary>
internal static class SmartCalc
{
    /// <summary>Six significant digits, never fewer than the whole part: "8.04672", "1,048,576", "0.000001".</summary>
    internal static string Sensible(double value)
    {
        var digits = value == 0 ? 1 : (int)Math.Floor(Math.Log10(Math.Abs(value))) + 1;
        return value.ToString("#,0." + new string('#', Math.Clamp(6 - digits, 0, 15)), CultureInfo.CurrentCulture);
    }

    /// <summary>A shown number as Enter copies it: the same digits and decimal mark, no grouping, a plain "-", no direction marks.</summary>
    internal static string Copied(string shown)
    {
        var format = CultureInfo.CurrentCulture.NumberFormat;
        if (format.NumberGroupSeparator.Length > 0) shown = shown.Replace(format.NumberGroupSeparator, "");
        return string.Concat(shown.Replace(format.NegativeSign, "-").Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.Format));
    }
}
