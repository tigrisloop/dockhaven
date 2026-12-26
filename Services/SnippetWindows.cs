using System.Diagnostics;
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
        // Chinese, Japanese and Korean input methods compose what appears: the keys do not say what it is.
        if ((KeyboardLayouts.LanguageId(layout) & 0x3FF) is 0x04 or 0x11 or 0x12) return "";
        var state = new byte[256];
        if (shift) state[0x10] = 0x80;
        if (altGr) state[0x11] = state[0x12] = 0x80;
        if (capsLock) state[0x14] = 1;
        var made = new char[8];
        // Flag 4: the keyboard state stays as it is, so an accent that is waiting for its letter keeps waiting.
        var count = ToUnicodeEx(vk, scan, state, made, made.Length, 4, layout);
        return count < 0 ? null : new string(made, 0, count);
    }

    /// <summary>Not Dockhaven itself, not a program with more rights than it (run as administrator), nothing while an app fills the screen.</summary>
    public string? Program(nint window)
    {
        if (window == 0 || FullScreen.AppInFront()) return null;
        GetWindowThreadProcessId(window, out var id);
        if (id == 0 || id == Environment.ProcessId || NativeWindowTracker.IsElevated(window)) return null;
        try
        {
            using var process = Process.GetProcessById((int)id);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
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
        if (now.IsPassword) return true;
        // Only a text field is an answer. A bare window or pane means the app has not said what has the focus.
        return now.ControlType == ControlType.Edit || now.ControlType == ControlType.Document
            || element.TryGetCurrentPattern(TextPattern.Pattern, out _) ? false : null;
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
