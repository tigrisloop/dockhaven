using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Interop;
using Dockhaven.Services.Ai;

namespace Dockhaven.Services;

/// <summary>This PC for <see cref="SelectionGrab"/>: the window in front, UI Automation, the keys and the clipboard. Make and dispose it on the window thread.</summary>
internal sealed class WindowsSelectionDesk : ISelectionDesk, IClipboardApi
{
    private const ushort Control = 0x11, C = 0x43, V = 0x56;
    private static readonly string[] Terminals =
        ["ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "PseudoConsoleWindow", "mintty", "VirtualConsoleClass", "PuTTY", "org.wezfurlong.wezterm"];
    private HwndSource? _owner; // the clipboard takes data only from a window

    public nint ForegroundWindow() => GetForegroundWindow();

    /// <summary>
    /// The same process as the window or as one of the windows inside it: a Store app's window belongs to Windows' frame and holds
    /// the app's own, and a web view in a program copies from a process of its own.
    /// </summary>
    public bool BelongsTo(nint owner, nint window)
    {
        if (GetWindowThreadProcessId(owner, out var copier) == 0 || GetWindowThreadProcessId(window, out var shows) == 0) return false;
        if (copier == shows) return true;
        var inside = false;
        EnumChildWindows(window, (child, _) => !(inside = GetWindowThreadProcessId(child, out var id) != 0 && id == copier), 0);
        return inside;
    }

    public bool IsElevated(nint window) => NativeWindowTracker.IsElevated(window);

    public bool IsTerminal(nint window)
    {
        var name = new StringBuilder(64);
        GetClassName(window, name, name.Capacity);
        return Terminals.Contains(name.ToString());
    }

    public async Task<(string Text, bool Password)> ReadByAutomationAsync()
    {
        // Another program answers these calls, and a hung one may never answer.
        try { return await Task.Run(Read).WaitAsync(TimeSpan.FromSeconds(1.5)); }
        catch (TimeoutException) { return ("", false); }
    }

    private static (string Text, bool Password) Read()
    {
        try
        {
            var element = AutomationElement.FocusedElement;
            // The focus can be a link or a line inside the document that holds the selection.
            for (var up = 0; element is not null && up < 4; up++, element = TreeWalker.ControlViewWalker.GetParent(element))
            {
                if (element.Current.IsPassword) return ("", true);
                if (!element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern)) continue;
                return (string.Join("\n", ((TextPattern)pattern).GetSelection().Select(range => range.GetText(SelectionGrab.ReadChars))), false);
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or ArgumentException or Win32Exception or COMException) { }
        return ("", false);
    }

    public bool IsKeyDown(int key) => key != 0 && GetAsyncKeyState(key) < 0;

    public bool SendCopy() => SendWithControl(C);

    public bool SendPaste() => SendWithControl(V);

    public void Activate(nint window) => SetForegroundWindow(window);

    private static bool SendWithControl(ushort key)
    {
        WindowsStartKey.Input[] up = [WindowsStartKey.Key(key, WindowsStartKey.KeyUp), WindowsStartKey.Key(Control, WindowsStartKey.KeyUp)];
        if (WindowsStartKey.Send([WindowsStartKey.Key(Control), WindowsStartKey.Key(key), .. up]) == 4) return true;
        WindowsStartKey.Send(up); // never leave Ctrl held down
        return false;
    }

    public IClipboardApi Clipboard => this;

    public Task DelayAsync(int milliseconds) => Task.Delay(milliseconds);

    uint IClipboardApi.Sequence => GetClipboardSequenceNumber();

    nint IClipboardApi.Owner => GetClipboardOwner();

    bool IClipboardApi.Open()
    {
        // A message-only window (HWND_MESSAGE): never shown, gets no broadcasts.
        _owner ??= new HwndSource(new HwndSourceParameters("DockhavenSelection") { ParentWindow = new nint(-3), Width = 0, Height = 0 });
        return OpenClipboard(_owner.Handle);
    }

    void IClipboardApi.Close() => CloseClipboard();

    IReadOnlyList<uint> IClipboardApi.Formats()
    {
        var formats = new List<uint>();
        for (var format = EnumClipboardFormats(0); format != 0; format = EnumClipboardFormats(format)) formats.Add(format);
        return formats;
    }

    string IClipboardApi.Name(uint format)
    {
        var name = new StringBuilder(128);
        GetClipboardFormatName(format, name, name.Capacity);
        return name.ToString();
    }

    nint IClipboardApi.Get(uint format) => GetClipboardData(format);

    uint IClipboardApi.Register(string name) => RegisterClipboardFormat(name);

    bool IClipboardApi.Empty() => EmptyClipboard();

    bool IClipboardApi.Set(uint format, nint handle) => SetClipboardData(format, handle) != 0;

    public void Dispose() => _owner?.Dispose();

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int count);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    private delegate bool ChildWindow(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, ChildWindow each, nint parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClipboardFormatName(uint format, StringBuilder name, int count);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint handle);
}
