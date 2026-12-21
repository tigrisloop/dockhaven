using System.Globalization;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>A language the interface can show: its code, its own name, its direction and the .NET culture used for numbers and dates.</summary>
internal sealed record LanguageInfo(string Code, string Name, bool Rtl, string Culture, bool HasFile);

public sealed partial class UiText
{
    /// <summary>
    /// A text that depends on a count ("3 files"). The texts are stored as "Name_one", "Name_few"… and always "Name_other";
    /// the language's CLDR rules (<see cref="PluralRules"/>) pick one. When the language has no text for the picked category the
    /// language's "Name_other" is used, and when it has none either, the English one. {0} is the count, {1} onwards are <paramref name="args"/>.
    /// </summary>
    public static string Plural(string key, long count, params object[] args)
    {
        var values = new object[args.Length + 1];
        values[0] = count;
        args.CopyTo(values, 1);
        return string.Format(CultureInfo.GetCultureInfo(ContentLanguage.IetfLanguageTag), Current.PluralText(key, count), values);
    }

    /// <summary>True when the text exists (so a caller can fall back instead of tripping the missing-text check).</summary>
    internal static bool Has(string key) => Entries.ContainsKey(key);

    private string PluralText(string key, long count)
    {
        var category = PluralRules.Category(Languages[_language].Code, count);
        if (category != "other" && OwnText(key + "_" + category) is { } own) return own;
        if (OwnText(key + "_other") is { } other) return other;
        if (category != "other" && Entries.TryGetValue(key + "_" + category, out var english)) return english;
        if (Entries.TryGetValue(key + "_other", out english)) return english;
        System.Diagnostics.Debug.Fail("Missing UI text: " + key + "_other");
        return key;
    }
}
