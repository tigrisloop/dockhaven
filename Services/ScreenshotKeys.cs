using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Dockhaven.Services;

/// <summary>
/// Tells the dock when a screenshot is being taken (Print Screen, Win+Shift+S), so it can show itself in the picture. The key
/// hook exists only while <see cref="Armed"/> is on (live dock glass hides the dock from screen capture), and reads nothing
/// but "is this a screenshot key": no key is stored or logged and none is swallowed.
/// </summary>
internal sealed class ScreenshotKeys : IDisposable
{
    private const int KeyboardLowLevel = 13, Snapshot = 0x2C, KeyS = 0x53;
    /// <summary>How long the dock stays visible to screen capture after the key.</summary>
    internal static readonly TimeSpan Window = TimeSpan.FromSeconds(5);

    private readonly Hook _callback;
    private nint _handle;

    internal event Action? Taken;

    internal ScreenshotKeys() => _callback = OnKey;

    internal bool Armed
    {
        get => _handle != 0;
        set
        {
            if (value == Armed) return;
            if (value)
            {
                _handle = SetWindowsHookExW(KeyboardLowLevel, _callback, GetModuleHandleW(null), 0);
                if (_handle == 0) Trace.TraceWarning("Screenshot key hook failed: {0}", Marshal.GetLastWin32Error());
            }
            else
            {
                UnhookWindowsHookEx(_handle);
                _handle = 0;
            }
        }
    }

    /// <summary>Print Screen (with any modifier: Alt, Win, Ctrl) or Win+Shift+S.</summary>
    internal static bool IsScreenshot(uint virtualKey, bool windows, bool shift) =>
        virtualKey == Snapshot || (virtualKey == KeyS && windows && shift);

    private nint OnKey(int code, nint message, nint data)
    {
        if (code == 0 && (uint)message is 0x100 or 0x104)
        {
            var key = Marshal.PtrToStructure<HookEvent>(data);
            if (IsScreenshot(key.VirtualKey, Down(0x5B) || Down(0x5C), Down(0x10))) Taken?.Invoke();
        }
        return CallNextHookEx(0, code, message, data);

        static bool Down(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;
    }

    public void Dispose() => Armed = false;

    [StructLayout(LayoutKind.Sequential)]
    private struct HookEvent { internal uint VirtualKey, Scan, Flags, Time; internal nuint Extra; }

    private delegate nint Hook(int code, nint message, nint data);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int type, Hook callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int virtualKey);
    [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(string? module);
}
