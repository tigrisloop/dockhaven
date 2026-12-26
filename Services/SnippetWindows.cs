using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Dockhaven.Services;

/// <summary>What the text expander asks Windows (tests stand in for it: no real keys, clipboard or windows there).</summary>
internal interface ISnippetSystem
{
    /// <summary>The window in front. Asked on the hook thread too.</summary>
    nint Window();
    /// <summary>Whether a key is down. Asked on the hook thread too.</summary>
    bool IsDown(int key);
    /// <summary>Asked on the hook thread.</summary>
    bool CapsLock();
    /// <summary>The characters a key types on the layout of the window in front; "" for none, null for a dead key.</summary>
    string? Translate(uint vk, uint scan, bool shift, bool altGr, bool capsLock);
    /// <summary>The program of a window that may be typed into; null when it may not.</summary>
    string? Program(nint window);
    /// <summary>Whether the focused field is a password field; null when that cannot be told.</summary>
    bool? IsPassword();
    /// <summary>Whether a right-to-left keyboard is installed.</summary>
    bool RightToLeftKeyboard();
    string Clipboard();
    /// <summary>False when Windows did not take all of them.</summary>
    bool Send(WindowsStartKey.Input[] keys);
    /// <summary>A moment, while a modifier is still held.</summary>
    void Wait();
    DateTime Now { get; }
}

internal sealed class SnippetWindows : ISnippetSystem
{
    public nint Window() => GetForegroundWindow();

    public bool IsDown(int key) => GetAsyncKeyState(key) < 0;

    public bool CapsLock() => (GetKeyState(0x14) & 1) != 0;

    public string? Translate(uint vk, uint scan, bool shift, bool altGr, bool capsLock)
    {
        var layout = KeyboardLayouts.Current();
        var state = new byte[256];
        if (shift) state[0x10] = 0x80;
        if (altGr) state[0x11] = state[0x12] = 0x80;
        if (capsLock) state[0x14] = 1;
        var made = new char[8];
        // Flag 4: the keyboard state stays as it is, so an accent that is waiting for its letter keeps waiting.
        var count = ToUnicodeEx(vk, scan, state, made, made.Length, 4, layout);
        if (count < 0) return null;
        var typed = new string(made, 0, count);
        return Composes(KeyboardLayouts.LanguageId(layout), typed) ? "" : typed;
    }

    /// <summary>
    /// Whether an input method composes what appears, so that the keys do not say what it is. Chinese, Japanese, Korean,
    /// Vietnamese, Yi, Amharic and Tigrinya: the whole language. The languages of India and Nepali also have layouts that
    /// type their own script: there a plain Latin letter means a phonetic input method.
    /// </summary>
    internal static bool Composes(int languageId, string typed) => (languageId & 0x3FF) switch
    {
        0x04 or 0x11 or 0x12 or 0x2A or 0x5E or 0x73 or 0x78 => true,
        0x39 or 0x45 or 0x46 or 0x47 or 0x48 or 0x49 or 0x4A or 0x4B or 0x4C or 0x4E or 0x61 => typed.Any(char.IsAsciiLetter),
        _ => false
    };

    public bool RightToLeftKeyboard() =>
        KeyboardLayouts.Installed().Any(layout => RightToLeft(KeyboardLayouts.LanguageId(layout)));

    /// <summary>Arabic, Hebrew, Urdu, Persian, Yiddish, Sindhi, Syriac, Pashto, Divehi, Uyghur and Central Kurdish.</summary>
    internal static bool RightToLeft(int languageId) =>
        (languageId & 0x3FF) is 0x01 or 0x0D or 0x20 or 0x29 or 0x3D or 0x59 or 0x5A or 0x63 or 0x65 or 0x80 or 0x92;

    /// <summary>Not Dockhaven itself, not a program with more rights than it (run as administrator), nothing while an app fills the screen.</summary>
    public string? Program(nint window)
    {
        if (window == 0 || FullScreen.AppInFront()) return null;
        GetWindowThreadProcessId(window, out var id);
        if (id == 0 || id == Environment.ProcessId || NativeWindowTracker.IsElevated(window)) return null;
        try
        {
            using var process = Process.GetProcessById((int)id);
            return Hosted(process.ProcessName, () => NativeWindowTracker.ResolveFrameHost(window, out _));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    /// <summary>A Store app's window is its frame's: the program is the app inside, and null when that is not told.</summary>
    internal static string? Hosted(string process, Func<string> app)
    {
        if (!process.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) return process;
        var name = Path.GetFileNameWithoutExtension(app());
        return name.Length > 0 ? name : null;
    }

    public bool? IsPassword()
    {
        try
        {
            // On a pool thread: UI Automation answers as slowly as the app that is asked.
            var asked = Task.Run(Focused);
            return asked.Wait(TimeSpan.FromSeconds(1)) ? asked.Result : null;
        }
        catch (AggregateException) { return null; }
    }

    private static bool? Focused()
    {
        var element = AutomationElement.FocusedElement;
        if (element is null) return null;
        var now = element.Current;
        bool? value = element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern)
            ? ((ValuePattern)pattern).Current.IsReadOnly : null;
        bool? text = element.TryGetCurrentPattern(TextPattern.Pattern, out pattern)
            ? ((TextPattern)pattern).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute) as bool? : null;
        return Answer(now.IsPassword, now.ControlType, value, text);
    }

    /// <summary>
    /// False only for a field that can surely be written to and is no password field: a text box, or anything else that says
    /// it is not read-only. A read-only page may be all a browser tells before it knows its fields, so that is no answer.
    /// </summary>
    internal static bool? Answer(bool isPassword, ControlType type, bool? valueReadOnly, bool? textReadOnly)
    {
        if (isPassword) return true;
        if (valueReadOnly == true || textReadOnly == true) return null;
        return type == ControlType.Edit || valueReadOnly == false || textReadOnly == false ? false : null;
    }

    public string Clipboard()
    {
        try { return System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : ""; }
        catch (ExternalException) { return ""; }
    }

    public bool Send(WindowsStartKey.Input[] keys) => WindowsStartKey.Send(keys) == keys.Length;

    public void Wait() => Thread.Sleep(20);

    public DateTime Now => DateTime.Now;

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern short GetKeyState(int key);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out] char[] buffer, int length, uint flags, nint layout);
}
