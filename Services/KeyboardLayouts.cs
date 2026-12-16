using System.Globalization;
using System.Runtime.InteropServices;

namespace Dockhaven.Services;

/// <summary>
/// Input languages (keyboard layouts). The layout is per thread, so "current" always means the one of the window in front.
/// Switching posts WM_INPUTLANGCHANGEREQUEST to that window (the supported way; no key presses, no injection).
/// </summary>
internal static class KeyboardLayouts
{
    private const uint WmInputLangChangeRequest = 0x0050;

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int count, [Out] nint[]? list);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    /// <summary>The low word of a keyboard layout handle is its language id.</summary>
    internal static int LanguageId(nint layout) => (int)((long)layout & 0xFFFF);

    /// <summary>Short label for a language id: "EN", "TR", "ع" for any Arabic layout. "??" when Windows does not know the language.</summary>
    internal static string Label(int languageId)
    {
        try
        {
            var iso = CultureInfo.GetCultureInfo(languageId).TwoLetterISOLanguageName;
            if (string.IsNullOrEmpty(iso) || iso == "iv") return "??";
            return iso == "ar" ? "ع" : iso.ToUpperInvariant();
        }
        catch (CultureNotFoundException) { return "??"; }
    }

    /// <summary>Full language name for the menu (in the user's own language when Windows has it).</summary>
    internal static string Name(int languageId)
    {
        try { return CultureInfo.GetCultureInfo(languageId).NativeName; }
        catch (CultureNotFoundException) { return "0x" + languageId.ToString("X4"); }
    }

    /// <summary>The layout after <paramref name="current"/> in <paramref name="installed"/> (wraps). Null when there is nothing to switch to.</summary>
    internal static nint? Next(IReadOnlyList<nint> installed, nint current)
    {
        if (installed.Count < 2) return null;
        var index = -1;
        for (var i = 0; i < installed.Count; i++)
            if (installed[i] == current) { index = i; break; }
        return installed[(index + 1) % installed.Count];
    }

    internal static IReadOnlyList<nint> Installed()
    {
        var count = GetKeyboardLayoutList(0, null);
        if (count <= 0) return [];
        var list = new nint[count];
        count = GetKeyboardLayoutList(count, list);
        return count <= 0 ? [] : list.Take(count).ToList();
    }

    /// <summary>The layout of the window in front (the dock's own thread when nothing else has focus).</summary>
    internal static nint Current()
    {
        var thread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        return GetKeyboardLayout(thread);
    }

    /// <summary>Asks the window in front to switch. False when there is no window to ask.</summary>
    internal static bool Activate(nint layout)
    {
        var window = GetForegroundWindow();
        return window != 0 && PostMessage(window, WmInputLangChangeRequest, 0, layout);
    }
}
