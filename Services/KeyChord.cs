using System.Runtime.InteropServices;

namespace Dockhaven.Services;

/// <summary>
/// One keyboard shortcut: modifiers and one key, as <c>RegisterHotKey</c> takes them. It is written "Ctrl+Alt+Up" in the settings file,
/// whatever the language. Also says whether Windows lets Dockhaven take it, and what taking it costs.
/// </summary>
internal readonly record struct KeyChord(uint Modifiers, int Key)
{
    internal const uint Alt = 0x1, Ctrl = 0x2, Shift = 0x4, Win = 0x8;

    private static readonly (uint Bit, string Name, string Symbol)[] Order = [(Win, "Win", "⊞"), (Ctrl, "Ctrl", "⌃"), (Alt, "Alt", "⌥"), (Shift, "Shift", "⇧")];

    /// <summary>Every key that can end a shortcut, by its virtual-key code. A key that is not here (a modifier, a media key) cannot be recorded.</summary>
    private static readonly Dictionary<int, string> Names = BuildNames();

    private static readonly Dictionary<string, int> Codes = Names.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<int, string> BuildNames()
    {
        var names = new Dictionary<int, string>
        {
            [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x13] = "Pause", [0x1B] = "Esc", [0x20] = "Space",
            [0x21] = "PageUp", [0x22] = "PageDown", [0x23] = "End", [0x24] = "Home", [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down",
            [0x2C] = "PrintScreen", [0x2D] = "Insert", [0x2E] = "Delete",
            [0x6A] = "Multiply", [0x6B] = "Add", [0x6D] = "Subtract", [0x6E] = "Decimal", [0x6F] = "Divide",
            [0xBA] = "Oem1", [0xBB] = "OemPlus", [0xBC] = "OemComma", [0xBD] = "OemMinus", [0xBE] = "OemPeriod", [0xBF] = "Oem2", [0xC0] = "Oem3",
            [0xDB] = "Oem4", [0xDC] = "Oem5", [0xDD] = "Oem6", [0xDE] = "Oem7", [0xDF] = "Oem8", [0xE2] = "Oem102"
        };
        for (var key = 0x30; key <= 0x39; key++) names[key] = ((char)key).ToString();
        for (var key = 0x41; key <= 0x5A; key++) names[key] = ((char)key).ToString();
        for (var i = 0; i <= 9; i++) names[0x60 + i] = "NumPad" + i;
        for (var i = 1; i <= 24; i++) names[0x6F + i] = "F" + i;
        return names;
    }

    /// <summary>Is this a key a shortcut can end with (not a modifier, not a media or unknown key).</summary>
    internal static bool IsKey(int key) => Names.ContainsKey(key);

    internal static bool TryParse(string? text, out KeyChord chord)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = 0u;
        foreach (var part in parts[..^1])
        {
            var bit = part.Equals("Control", StringComparison.OrdinalIgnoreCase) ? Ctrl
                : Order.FirstOrDefault(m => m.Name.Equals(part, StringComparison.OrdinalIgnoreCase)).Bit;
            if (bit == 0 || (modifiers & bit) != 0) return false;
            modifiers |= bit;
        }
        if (!Codes.TryGetValue(parts[^1], out var key)) return false;
        chord = new(modifiers, key);
        return true;
    }

    public override string ToString() => Join(Names.GetValueOrDefault(Key, "?"));

    private string Join(string key)
    {
        var modifiers = Modifiers;
        return string.Concat(Order.Where(m => (modifiers & m.Bit) != 0).Select(m => m.Name + "+")) + key;
    }

    /// <summary>As people read it: arrows as arrows, a punctuation key as the character it types on this keyboard layout.</summary>
    internal string Display => Join(Shown);

    /// <summary>The same in one small cap: "⌃⌥⇧1".</summary>
    internal string Symbols
    {
        get
        {
            var modifiers = Modifiers;
            return string.Concat(Order.Where(m => (modifiers & m.Bit) != 0).Select(m => m.Symbol)) + Shown;
        }
    }

    private string Shown => Key switch
    {
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0x20 => UiText.Get("HotkeysSpace"),
        >= 0x60 and <= 0x69 => "Num " + (Key - 0x60),
        >= 0xBA and <= 0xE2 when (char)(MapVirtualKey((uint)Key, 2 /* MAPVK_VK_TO_CHAR */) & 0xFFFF) is var c && c > ' ' => c.ToString(),
        _ => Names.GetValueOrDefault(Key, "?")
    };

    private bool IsCharacter => Key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0xBA and <= 0xE2;

    /// <summary>The UiText key that says why Dockhaven must not take these keys, or null when it may.</summary>
    internal string? Refusal
    {
        get
        {
            const int tab = 0x09, esc = 0x1B, delete = 0x2E, f4 = 0x73;
            // Alone or with Shift a key is typing; only F13 to F24, which no program types with, may stand alone.
            if ((Modifiers & (Ctrl | Alt | Win)) == 0 && Key is not (>= 0x7C and <= 0x87)) return "HotkeysNeedsModifier";
            var plain = Modifiers & ~Shift;
            if (Key == tab && plain == Alt || Key == esc && (plain == Alt || plain == Ctrl) || Key == f4 && Modifiers == Alt
                || Key == delete && Modifiers == (Ctrl | Alt) || Key == 'L' && Modifiers == Win)
                return "HotkeysReserved";
            if (Modifiers == Ctrl && Key is 'A' or 'C' or 'S' or 'V' or 'X' or 'Y' or 'Z') return "HotkeysEssential";
            return null;
        }
    }

    /// <summary>UiText keys for what taking these keys costs. The user may still take them.</summary>
    internal IEnumerable<string> Warnings
    {
        get
        {
            // Right Alt (AltGr) is Ctrl+Alt to Windows: on Turkish, Arabic and many other keyboards it types characters.
            if ((Modifiers & (Ctrl | Alt | Win)) == (Ctrl | Alt) && IsCharacter) yield return "HotkeysAltGr";
            if ((Modifiers & Win) != 0) yield return "HotkeysWinKey";
            // Alt+Space is the window menu; Print Screen with Alt is Windows' screenshot of one window.
            if (Modifiers == Alt && Key == 0x20 || Key == 0x2C) yield return "HotkeysWindowsUses";
            if ((Modifiers & ~Shift) == Ctrl) yield return "HotkeysAppsUse";
        }
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] private static extern uint MapVirtualKey(uint code, uint type);
}
