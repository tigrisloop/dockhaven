namespace Dockhaven.Services;

/// <summary>
/// The CLDR plural category ("zero", "one", "two", "few", "many" or "other") of a whole number in a language.
/// Rules: https://www.unicode.org/cldr/charts/latest/supplemental/language_plural_rules.html (whole numbers only).
/// A language not listed here uses "one" for 1 and "other" for everything else, as English does.
/// </summary>
internal static class PluralRules
{
    /// <summary>The categories a language uses for whole numbers, "other" last. Used by tools/check_lang.py to check translations.</summary>
    internal static string[] Categories(string code) => Base(code) switch
    {
        "ja" or "ko" or "zh" or "vi" or "th" or "id" or "ms" => ["other"],
        "ru" or "uk" or "pl" => ["one", "few", "many", "other"],
        "cs" or "sk" or "lt" or "ro" or "hr" or "sr" or "bs" => ["one", "few", "other"],
        "sl" => ["one", "two", "few", "other"],
        "he" => ["one", "two", "other"],
        "ar" => ["zero", "one", "two", "few", "many", "other"],
        "fr" or "es" or "it" or "pt" => ["one", "many", "other"],
        _ => ["one", "other"]
    };

    internal static string Category(string code, long count)
    {
        var n = Math.Abs(count);
        var i10 = n % 10;
        var i100 = n % 100;
        switch (Base(code))
        {
            case "ja" or "ko" or "zh" or "vi" or "th" or "id" or "ms":
                return "other";
            case "ru" or "uk":
                return i10 == 1 && i100 != 11 ? "one" : i10 is >= 2 and <= 4 && i100 is < 12 or > 14 ? "few" : "many";
            case "pl":
                return n == 1 ? "one" : i10 is >= 2 and <= 4 && i100 is < 12 or > 14 ? "few" : "many";
            case "cs" or "sk":
                return n == 1 ? "one" : n is >= 2 and <= 4 ? "few" : "other";
            case "hr" or "sr" or "bs":
                return i10 == 1 && i100 != 11 ? "one" : i10 is >= 2 and <= 4 && i100 is < 12 or > 14 ? "few" : "other";
            case "sl":
                return i100 == 1 ? "one" : i100 == 2 ? "two" : i100 is 3 or 4 ? "few" : "other";
            case "lt":
                return i10 == 1 && i100 is < 11 or > 19 ? "one" : i10 is >= 2 and <= 9 && i100 is < 11 or > 19 ? "few" : "other";
            case "ro":
                return n == 1 ? "one" : n == 0 || i100 is >= 2 and <= 19 ? "few" : "other";
            case "he":
                return n == 1 ? "one" : n == 2 ? "two" : "other";
            case "ar":
                return n == 0 ? "zero" : n == 1 ? "one" : n == 2 ? "two" : i100 is >= 3 and <= 10 ? "few" : i100 >= 11 ? "many" : "other";
            case "fr" or "pt":
                return n is 0 or 1 ? "one" : n != 0 && n % 1000000 == 0 ? "many" : "other";
            case "es" or "it":
                return n == 1 ? "one" : n != 0 && n % 1000000 == 0 ? "many" : "other";
            case "hi" or "bn" or "fa":
                return n is 0 or 1 ? "one" : "other";
            default:
                return n == 1 ? "one" : "other";
        }
    }

    private static string Base(string code) => code.Split('-')[0].ToLowerInvariant();
}
