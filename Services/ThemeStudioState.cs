using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>
/// What the Theme Studio edits: one <see cref="ThemeFile"/>, changed one colour at a time, with undo and redo. No window code here,
/// so the rules (hex input, the contrast check that blocks saving, the undo steps) can be tested.
/// </summary>
internal sealed class ThemeStudioState
{
    internal const int MaxSteps = 100;
    internal static readonly string[] Fields = ["dockTop", "dockBottom", "tile", "tileStroke", "text", "textSecondary", "accent", "popup", "edge"];

    private readonly List<ThemeFile> _undo = [];
    private readonly List<ThemeFile> _redo = [];

    internal ThemeStudioState(ThemeFile start) => Current = start;

    internal ThemeFile Current { get; private set; }
    internal bool CanUndo => _undo.Count > 0;
    internal bool CanRedo => _redo.Count > 0;

    /// <summary>The reason the theme cannot be saved (an unreadable colour pair, a see-through surface), or null when it can.</summary>
    internal ThemeFileProblem? Problem => Current.Check();
    internal bool CanSave => Problem is null;

    internal static string Get(ThemeFile file, string field) => field switch
    {
        "dockTop" => file.DockTop, "dockBottom" => file.DockBottom, "tile" => file.Tile, "tileStroke" => file.TileStroke, "text" => file.Text,
        "textSecondary" => file.TextSecondary, "accent" => file.Accent, "popup" => file.Popup, "edge" => file.Edge, _ => ""
    };

    private static ThemeFile With(ThemeFile file, string field, string hex) => field switch
    {
        "dockTop" => file with { DockTop = hex }, "dockBottom" => file with { DockBottom = hex }, "tile" => file with { Tile = hex },
        "tileStroke" => file with { TileStroke = hex }, "text" => file with { Text = hex }, "textSecondary" => file with { TextSecondary = hex },
        "accent" => file with { Accent = hex }, "popup" => file with { Popup = hex }, "edge" => file with { Edge = hex }, _ => file
    };

    /// <summary>"#RGB", "RGB", "#RRGGBB", "RRGGBB" or "#AARRGGBB" written as "#AARRGGBB"; null when it is not a colour.</summary>
    internal static string? NormalizeHex(string? input)
    {
        var text = (input ?? "").Trim().TrimStart('#');
        if (!Regex.IsMatch(text, "^[0-9A-Fa-f]+$")) return null;
        return text.Length switch
        {
            3 => "#FF" + string.Concat(text.Select(c => new string(c, 2))).ToUpperInvariant(),
            6 => "#FF" + text.ToUpperInvariant(),
            8 => "#" + text.ToUpperInvariant(),
            _ => null
        };
    }

    /// <summary>Sets one colour. False (nothing changed) when the text is not a colour or the field is unknown.</summary>
    internal bool Set(string field, string? input)
    {
        if (!Fields.Contains(field) || NormalizeHex(input) is not { } hex) return false;
        if (Get(Current, field) == hex) return true;
        Push(Current with { });
        Current = With(Current, field, hex);
        return true;
    }

    internal void SetName(string? name) { if (ThemeFile.CleanName(name) is { } clean && clean != Current.Name) { Push(Current); Current = Current with { Name = clean }; } }
    internal void SetBase(bool light) { var value = light ? "light" : "dark"; if (value != Current.Base) { Push(Current); Current = Current with { Base = value }; } }

    private void Push(ThemeFile before)
    {
        _undo.Add(before);
        if (_undo.Count > MaxSteps) _undo.RemoveAt(0);
        _redo.Clear();
    }

    internal bool Undo()
    {
        if (_undo.Count == 0) return false;
        _redo.Add(Current);
        Current = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        return true;
    }

    internal bool Redo()
    {
        if (_redo.Count == 0) return false;
        _undo.Add(Current);
        Current = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        return true;
    }
}
