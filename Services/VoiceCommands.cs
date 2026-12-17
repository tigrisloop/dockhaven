using System.Globalization;
using System.Text;

namespace Dockhaven.Services;

public enum VoiceKind { OpenApp, SwitchApp, CloseApp, ShowDesktop, VolumeUp, VolumeDown, Search }

/// <summary>What was understood: the kind and, for the app commands, the target of the app that was named.</summary>
public sealed record VoiceCommand(VoiceKind Kind, string? Target = null, string? Name = null);

/// <summary>
/// The words of the voice commands and how a heard phrase is matched. The recogniser only ever hears the phrases built here (a closed
/// list made from the user's pinned and running apps), so it is offline and cannot be talked into anything else. Pure, so it is tested.
/// </summary>
internal static class VoiceCommands
{
    internal const int MaxApps = 80, MaxNameLength = 40;

    private sealed record Words(string Open, string Switch, string Close, string ShowDesktop, string VolumeUp, string VolumeDown, string Search);

    private static readonly Words English = new("open", "switch to", "close", "show desktop", "volume up", "volume down", "search");
    private static readonly Words Turkish = new("aç", "geç", "kapat", "masaüstünü göster", "sesi aç", "sesi kıs", "ara");
    private static readonly Words Arabic = new("افتح", "انتقل إلى", "أغلق", "أظهر سطح المكتب", "ارفع الصوت", "اخفض الصوت", "ابحث");

    /// <summary>The words follow the language the recogniser listens in (not the app's language).</summary>
    private static Words For(string? language) => (language ?? "").Split('-')[0].ToLowerInvariant() switch { "tr" => Turkish, "ar" => Arabic, _ => English };

    /// <summary>Turkish and English put the verb first or last: "aç Chrome" / "Chrome aç"; the list holds the natural one.</summary>
    private static string Compose(string language, string verb, string name) =>
        (language ?? "").StartsWith("tr", StringComparison.OrdinalIgnoreCase) ? $"{name} {verb}" : $"{verb} {name}";

    /// <summary>The name as it would be said: letters, digits and spaces; empty when nothing speakable is left.</summary>
    internal static string SpeakableName(string? name)
    {
        var text = new StringBuilder();
        foreach (var c in name ?? "")
            text.Append(char.IsLetterOrDigit(c) ? c : ' ');
        var clean = string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length > MaxNameLength ? clean[..MaxNameLength].TrimEnd() : clean;
    }

    /// <summary>The closed list of phrases the recogniser may hear.</summary>
    internal static IReadOnlyList<string> Phrases(string language, IEnumerable<string> appNames)
    {
        var words = For(language);
        var phrases = new List<string> { words.ShowDesktop, words.VolumeUp, words.VolumeDown, words.Search };
        foreach (var name in appNames.Select(SpeakableName).Where(n => n.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).Take(MaxApps))
        {
            phrases.Add(Compose(language, words.Open, name));
            phrases.Add(Compose(language, words.Switch, name));
            phrases.Add(Compose(language, words.Close, name));
        }
        return phrases.Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    internal static string Normalize(string? text)
    {
        var builder = new StringBuilder();
        foreach (var c in (text ?? "").Normalize(NormalizationForm.FormC))
            builder.Append(char.IsLetterOrDigit(c) ? char.ToLower(c, CultureInfo.InvariantCulture) : ' ');
        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>The command for a heard phrase, or null when it matches none of the phrases.</summary>
    internal static VoiceCommand? Match(string? heard, string language, IReadOnlyList<(string Name, string Target)> apps)
    {
        var said = Normalize(heard);
        if (said.Length == 0) return null;
        var words = For(language);
        if (said == Normalize(words.ShowDesktop)) return new VoiceCommand(VoiceKind.ShowDesktop);
        if (said == Normalize(words.VolumeUp)) return new VoiceCommand(VoiceKind.VolumeUp);
        if (said == Normalize(words.VolumeDown)) return new VoiceCommand(VoiceKind.VolumeDown);
        if (said == Normalize(words.Search)) return new VoiceCommand(VoiceKind.Search);
        foreach (var (name, target) in apps.Take(MaxApps))
        {
            var speakable = SpeakableName(name);
            if (speakable.Length == 0) continue;
            if (said == Normalize(Compose(language, words.Open, speakable))) return new VoiceCommand(VoiceKind.OpenApp, target, name);
            if (said == Normalize(Compose(language, words.Switch, speakable))) return new VoiceCommand(VoiceKind.SwitchApp, target, name);
            if (said == Normalize(Compose(language, words.Close, speakable))) return new VoiceCommand(VoiceKind.CloseApp, target, name);
        }
        return null;
    }

    /// <summary>The recogniser language to use: the wanted one when installed, else English, else the first installed; null when none.</summary>
    internal static string? PickLanguage(string wanted, IReadOnlyList<string> installed)
    {
        if (installed.Count == 0) return null;
        string? Find(string tag) => installed.FirstOrDefault(i => string.Equals(i, tag, StringComparison.OrdinalIgnoreCase))
            ?? installed.FirstOrDefault(i => i.Split('-')[0].Equals(tag.Split('-')[0], StringComparison.OrdinalIgnoreCase));
        return (wanted.Length > 0 ? Find(wanted) : null) ?? Find("en-US") ?? installed[0];
    }
}
