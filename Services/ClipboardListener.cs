using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Dockhaven.Services;

/// <summary>
/// Calls back when the clipboard changes, using Windows' own notice (AddClipboardFormatListener): no timer, and nothing
/// exists once it is disposed. It does not read the clipboard. Make and dispose it on the UI thread.
/// </summary>
internal sealed class ClipboardListener : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(nint window);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RemoveClipboardFormatListener(nint window);

    private readonly HwndSource _window;
    private readonly Action _changed;

    internal ClipboardListener(Action changed)
    {
        _changed = changed;
        // A message-only window (HWND_MESSAGE): never shown, gets no broadcasts.
        _window = new HwndSource(new HwndSourceParameters("DockhavenClipboard") { ParentWindow = new nint(-3), Width = 0, Height = 0 });
        _window.AddHook(Hook);
        if (!AddClipboardFormatListener(_window.Handle))
            AppLog.Write($"Clipboard history cannot listen to the clipboard (error {Marshal.GetLastWin32Error()}).");
    }

    internal nint Handle => _window.Handle;

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmClipboardUpdate) _changed();
        return 0;
    }

    public void Dispose()
    {
        if (_window.IsDisposed) return;
        RemoveClipboardFormatListener(_window.Handle);
        _window.Dispose();
    }
}
