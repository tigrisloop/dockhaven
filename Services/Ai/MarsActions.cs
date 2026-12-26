using System.Text.RegularExpressions;
using Dockhaven.Models;

namespace Dockhaven.Services.Ai;

/// <summary>One disc of the ring: its id, its name and the task it sends.</summary>
internal sealed record MarsAction(string Id, string Title, string Instruction);

/// <summary>
/// The eight built-in actions and the person's own. The tasks of the built-in ones are adapted from an MIT licensed program
/// (see THIRD_PARTY_NOTICES.md). A task is the system message; the selected text is never part of it (<see cref="Mars.Ask"/>).
/// </summary>
internal static class MarsActions
{
    private static readonly (string Id, string Task)[] BuiltIn =
    [
        ("translate", "Translate the text into {language}. If it is already in {language}, translate it into English."),
        ("explain", "Explain the meaning of the text simply, in {language}. If it is a single word or phrase, give its meaning in context."),
        ("examples", "Give 3 natural example sentences using the word or phrase in the text. Add a {language} translation to each."),
        ("synonyms", "List up to 6 synonyms (and 2 antonyms if they exist) for the word or phrase in the text, with a few words of nuance each."),
        ("rewrite", "Rewrite the text to be clearer and more professional. Keep the meaning and the language of the original."),
        ("summarize", "Summarize the text in {language} in at most 3 short bullet points."),
        ("fix", "Correct the spelling, grammar and punctuation of the text. Change nothing else and keep the language of the original."),
        ("simplify", "Rewrite the text in plain, simple words and short sentences. Keep the meaning and the language of the original.")
    ];

    private const string Lead = "You are Mars, a concise assistant inside Dockhaven. Reply with the result only, without any preamble.\nTask: ";

    /// <summary>The system message of the chat window. Plain text is asked for: the window shows no Markdown.</summary>
    internal const string ChatTask = "You are Mars, a helpful assistant in a small chat window inside Dockhaven. Answer clearly and directly, " +
        "and reply in the language the user writes in. Use plain text without Markdown headings, tables or bold markers; short lists and code are fine.";

    /// <summary>The built-in actions, then those of the person's own that have a name and a task.</summary>
    internal static IReadOnlyList<MarsAction> All(MarsSettings settings, AppLanguage shown)
    {
        // "ChineseTraditional" reads "Chinese Traditional" to a model.
        var language = Regex.Replace(settings.Language.Length > 0 ? settings.Language : shown.ToString(), "(?<=[a-z])(?=[A-Z])", " ");
        string Instruction(string task) => Lead + task.Replace("{language}", language);

        var actions = BuiltIn.Select(a => new MarsAction(a.Id, UiText.Get("MarsAction_" + a.Id),
            Instruction(a.Id == "translate" && language == "English" ? "Translate the text into English." : a.Task))).ToList();
        var own = settings.Custom ?? [];
        for (var i = 0; i < own.Count && i < MarsSettings.CustomSlots; i++)
            if (!string.IsNullOrWhiteSpace(own[i].Name) && !string.IsNullOrWhiteSpace(own[i].Prompt))
                actions.Add(new("custom" + (i + 1), own[i].Name.Trim(), Instruction(own[i].Prompt.Trim())));
        return actions;
    }
}
