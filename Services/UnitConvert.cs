using System.Globalization;
using System.Text.RegularExpressions;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// "5 miles to km", "100 f", "2 cups in ml". Without a second unit the answer is in the units of the Windows region, and there
/// is none when the typed unit already is one. A temperature follows the person's own choice (<see cref="RegionUnits"/>).
/// </summary>
internal static class UnitConvert
{
    private enum Kind { Length, Mass, Temperature, Volume, Area, Speed, Data, Time }

    /// <summary><paramref name="Us"/> says whose unit it is (null: everybody's), <paramref name="Other"/> what the other side calls for.</summary>
    private sealed record Unit(Kind Kind, string Symbol, double Factor, bool? Us = null, string? Other = null);

    private static readonly Dictionary<string, Unit> Units = Table();
    private static readonly Regex Amount = new(@"^\s*(?<n>-?(\d+(\.\d*)?|\.\d+))\s*(?<rest>[^\d\s].*?)\s*$", RegexOptions.Compiled);
    private static readonly Regex Connector = new(@"(?<!\S)(to|in|into|as)(?!\S)|->|→|=", RegexOptions.Compiled);
    private static readonly Regex Degree = new(@"^(°|degrees?|deg)\s*(?=[cf])", RegexOptions.Compiled);

    internal static CalcAnswer? Answer(string text, bool metric, bool fahrenheit)
    {
        if (text.Length > CalcEngine.MaxLength) return null;
        var typed = Amount.Match(CalcEngine.Numbers(text).Replace('−', '-').ToLowerInvariant());
        if (!typed.Success || !double.TryParse(typed.Groups["n"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount)) return null;
        var rest = typed.Groups["rest"].Value;
        foreach (Match split in Connector.Matches(rest))
            if (Find(rest[..split.Index], metric, fahrenheit) is { } from && Find(rest[(split.Index + split.Length)..], metric, fahrenheit) is { } to)
                return from.Kind == to.Kind ? Convert(amount, from, to) : null;

        if (Find(rest, metric, fahrenheit) is not { } source) return null;
        // "4k" and "1st" are search words far more often than kelvin and stone: those two want a second unit written.
        if (source.Symbol == "K" || rest == "st") return null;
        var target = source.Kind == Kind.Temperature ? Units[fahrenheit ? "f" : "c"]
            : source.Us == metric && source.Other is { } other ? Units[other] : null;
        return target is null || target == source ? null : Convert(amount, source, target);
    }

    /// <summary>"kgs" and "cup" are units, and also the codes of two currencies.</summary>
    internal static bool IsUnit(string word) => Units.ContainsKey(word);

    private static Unit? Find(string name, bool metric, bool fahrenheit)
    {
        name = Degree.Replace(name.Trim(), "");
        return name switch
        {
            "°" or "deg" or "degree" or "degrees" => Units[fahrenheit ? "f" : "c"],
            "ton" or "tons" => Units[metric ? "t" : "short ton"],
            _ => Units.GetValueOrDefault(name)
        };
    }

    private static CalcAnswer? Convert(double amount, Unit from, Unit to)
    {
        double value;
        if (from.Kind == Kind.Temperature)
        {
            var celsius = from.Symbol switch { "°F" => (amount - 32) * 5 / 9, "K" => amount - 273.15, _ => amount };
            value = to.Symbol switch { "°F" => celsius * 9 / 5 + 32, "K" => celsius + 273.15, _ => celsius };
        }
        else value = amount * from.Factor / to.Factor;
        if (!double.IsFinite(value)) return null;
        var result = SmartCalc.Sensible(value);
        // The left-to-right mark keeps the first number beside its unit in a right-to-left interface.
        return new($"{result} {to.Symbol}", $"\u200E{SmartCalc.Sensible(amount)} {from.Symbol} = {result} {to.Symbol}", SmartCalc.Copied(result));
    }

    private static Dictionary<string, Unit> Table()
    {
        var table = new Dictionary<string, Unit>(StringComparer.Ordinal);
        void Add(Kind kind, string symbol, double factor, string names, bool? us = null, string? other = null)
        {
            var unit = new Unit(kind, symbol, factor, us, other);
            foreach (var name in names.Split('|')) table.Add(name, unit);
        }

        // Metres.
        Add(Kind.Length, "mm", 0.001, "mm|millimeter|millimeters|millimetre|millimetres", false, "in");
        Add(Kind.Length, "cm", 0.01, "cm|centimeter|centimeters|centimetre|centimetres", false, "in");
        Add(Kind.Length, "m", 1, "m|meter|meters|metre|metres", false, "ft");
        Add(Kind.Length, "km", 1000, "km|kilometer|kilometers|kilometre|kilometres", false, "mi");
        Add(Kind.Length, "in", 0.0254, "in|inch|inches|\"", true, "cm");
        Add(Kind.Length, "ft", 0.3048, "ft|foot|feet|'", true, "m");
        Add(Kind.Length, "yd", 0.9144, "yd|yard|yards", true, "m");
        Add(Kind.Length, "mi", 1609.344, "mi|mile|miles", true, "km");
        Add(Kind.Length, "nmi", 1852, "nmi|nautical mile|nautical miles");
        // Kilograms.
        Add(Kind.Mass, "mg", 0.000001, "mg|milligram|milligrams");
        Add(Kind.Mass, "g", 0.001, "g|gram|grams", false, "oz");
        Add(Kind.Mass, "kg", 1, "kg|kgs|kilo|kilos|kilogram|kilograms", false, "lb");
        Add(Kind.Mass, "t", 1000, "t|tonne|tonnes|metric ton|metric tons", false, "short ton");
        Add(Kind.Mass, "oz", 0.028349523125, "oz|ounce|ounces", true, "g");
        Add(Kind.Mass, "lb", 0.45359237, "lb|lbs|pound|pounds", true, "kg");
        Add(Kind.Mass, "st", 6.35029318, "st|stone|stones", true, "kg");
        Add(Kind.Mass, "ton", 907.18474, "short ton|short tons", true, "t");
        Add(Kind.Temperature, "°C", 1, "c|celsius|centigrade");
        Add(Kind.Temperature, "°F", 1, "f|fahrenheit");
        Add(Kind.Temperature, "K", 1, "k|kelvin");
        // Litres; the gallon and the smaller measures are the US ones.
        Add(Kind.Volume, "ml", 0.001, "ml|milliliter|milliliters|millilitre|millilitres", false, "fl oz");
        Add(Kind.Volume, "cl", 0.01, "cl|centiliter|centiliters|centilitre|centilitres", false, "fl oz");
        Add(Kind.Volume, "L", 1, "l|liter|liters|litre|litres", false, "gal");
        Add(Kind.Volume, "m³", 1000, "m3|m³|cubic meter|cubic meters|cubic metre|cubic metres", false, "gal");
        Add(Kind.Volume, "tsp", 0.00492892159375, "tsp|teaspoon|teaspoons", true, "ml");
        Add(Kind.Volume, "tbsp", 0.01478676478125, "tbsp|tablespoon|tablespoons", true, "ml");
        Add(Kind.Volume, "fl oz", 0.0295735295625, "floz|fl oz|fluid ounce|fluid ounces", true, "ml");
        Add(Kind.Volume, "cup", 0.2365882365, "cup|cups", true, "ml");
        Add(Kind.Volume, "pt", 0.473176473, "pt|pint|pints", true, "L");
        Add(Kind.Volume, "qt", 0.946352946, "qt|quart|quarts", true, "L");
        Add(Kind.Volume, "gal", 3.785411784, "gal|gallon|gallons", true, "L");
        // Square metres.
        Add(Kind.Area, "mm²", 0.000001, "mm2|mm²|sq mm");
        Add(Kind.Area, "cm²", 0.0001, "cm2|cm²|sq cm", false, "in²");
        Add(Kind.Area, "m²", 1, "m2|m²|sqm|sq m|square meter|square meters|square metre|square metres", false, "ft²");
        Add(Kind.Area, "km²", 1_000_000, "km2|km²|sq km", false, "mi²");
        Add(Kind.Area, "ha", 10_000, "ha|hectare|hectares", false, "ac");
        Add(Kind.Area, "in²", 0.00064516, "in2|in²|sq in", true, "cm²");
        Add(Kind.Area, "ft²", 0.09290304, "ft2|ft²|sqft|sq ft|square foot|square feet", true, "m²");
        Add(Kind.Area, "yd²", 0.83612736, "yd2|yd²|sq yd", true, "m²");
        Add(Kind.Area, "ac", 4046.8564224, "ac|acre|acres", true, "ha");
        Add(Kind.Area, "mi²", 2_589_988.110336, "mi2|mi²|sq mi", true, "km²");
        // Metres a second.
        Add(Kind.Speed, "m/s", 1, "m/s", false, "ft/s");
        Add(Kind.Speed, "km/h", 1 / 3.6, "km/h|kmh|kph|kmph", false, "mph");
        Add(Kind.Speed, "mph", 0.44704, "mph", true, "km/h");
        Add(Kind.Speed, "ft/s", 0.3048, "ft/s", true, "m/s");
        Add(Kind.Speed, "kn", 1852.0 / 3600, "kn|knot|knots");
        // Bytes, 1024 to the step, as Windows counts them.
        Add(Kind.Data, "B", 1, "b|byte|bytes");
        Add(Kind.Data, "KB", 1024, "kb|kib|kilobyte|kilobytes");
        Add(Kind.Data, "MB", 1048576, "mb|mib|megabyte|megabytes");
        Add(Kind.Data, "GB", 1073741824, "gb|gib|gigabyte|gigabytes");
        Add(Kind.Data, "TB", 1099511627776, "tb|tib|terabyte|terabytes");
        // Seconds. Months and years have no fixed length.
        Add(Kind.Time, "s", 1, "s|sec|secs|second|seconds");
        Add(Kind.Time, "min", 60, "min|mins|minute|minutes");
        Add(Kind.Time, "h", 3600, "h|hr|hrs|hour|hours");
        Add(Kind.Time, "d", 86400, "d|day|days");
        Add(Kind.Time, "wk", 604800, "wk|wks|week|weeks");
        return table;
    }
}
