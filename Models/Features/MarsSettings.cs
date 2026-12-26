using Dockhaven.Services.Ai;

namespace Dockhaven.Models;

/// <summary>One action of the person's own: its name on the ring and what it asks.</summary>
public sealed record MarsCustomAction(string Name = "", string Prompt = "");

/// <summary>
/// Settings of "Mars". A missing record, or no provider, means the feature is off. The keys are not here
/// (<see cref="AiKeyStore"/>), and a restore never takes the provider, its address or the model from a backup.
/// </summary>
public sealed record MarsSettings(string Provider = "", string Endpoint = "", string Model = "", string Language = "",
    IReadOnlyList<MarsCustomAction>? Custom = null)
{
    internal const int CustomSlots = 4, NameChars = 30, PromptChars = 1000;

    /// <summary>
    /// Settings from a file are untrusted: put every value back into its allowed range here. An address that is not safe stays
    /// as written, so that <see cref="Mars.Address"/> refuses it; repairing it would send the text somewhere the person did not choose.
    /// The person's own actions and the language stay when there is no provider.
    /// </summary>
    public MarsSettings Clean()
    {
        var language = Enum.GetNames<AppLanguage>().Contains(Language) ? Language : "";
        var custom = CleanCustom(Custom);
        var endpoint = Endpoint?.Trim() ?? "";
        if (!Mars.IsProvider(Provider) || endpoint.Length > 300 || endpoint.Any(char.IsControl)) return new(Language: language, Custom: custom);
        var model = Model is null || Model.Length > 100 || Model.Any(char.IsControl) ? "" : Model.Trim();
        return new(Provider, endpoint, model, language, custom);
    }

    /// <summary>A list is compared by reference, so one that is already clean is handed back as it is.</summary>
    private static IReadOnlyList<MarsCustomAction>? CleanCustom(IReadOnlyList<MarsCustomAction>? custom)
    {
        if (custom is null) return null;
        var clean = custom.Take(CustomSlots).Select(action => new MarsCustomAction(
            Cut(new string((action?.Name ?? "").Where(c => !char.IsControl(c)).ToArray()), NameChars),
            Cut(AskAi.Clip(action?.Prompt, int.MaxValue), PromptChars))).ToList();
        while (clean.Count > 0 && clean[^1] == new MarsCustomAction()) clean.RemoveAt(clean.Count - 1);
        if (clean.Count == 0) return null;
        return clean.SequenceEqual(custom) ? custom : clean;
    }

    private static string Cut(string text, int most) => text.Length <= most ? text : text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)];
}
