using Dockhaven.Services;

namespace Dockhaven.Models;

/// <summary>
/// Settings of "Shortcuts": the keys the user recorded, by the id of an action in <see cref="ShortcutActions"/>. An action that is not
/// listed keeps its built-in shortcut; an empty text means it has none. A missing record means every shortcut is the built-in one.
/// </summary>
public sealed record HotkeysSettings
{
    public Dictionary<string, string>? Keys { get; init; }

    /// <summary>Settings from a file are untrusted: an unknown action and keys that the recorder would refuse are dropped.</summary>
    public HotkeysSettings Clean()
    {
        if (Keys is null) return this;
        var good = Keys.Where(pair => ShortcutActions.ById(pair.Key) is not null
                && (pair.Value == "" || KeyChord.TryParse(pair.Value, out var chord) && chord.Refusal is null && chord.ToString() == pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        return good.Count == Keys.Count ? this : this with { Keys = good };
    }
}
