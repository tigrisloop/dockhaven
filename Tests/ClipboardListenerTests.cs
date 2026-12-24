using System.Runtime.InteropServices;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>When the clipboard history listens. Nothing here reads or changes the clipboard of the person at the PC.</summary>
[Collection("UiText")] // the widget builds UI and follows the language
public class ClipboardListenerTests
{
    private const uint WmClipboardUpdate = 0x031D;

    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);

    private sealed class Listening(Action stopped) : IDisposable
    {
        public void Dispose() => stopped();
    }

    [Fact]
    public void WindowsNoticeReachesTheCallbackUntilDisposed() => Sta.Run(() =>
    {
        var calls = 0;
        var listener = new ClipboardListener(() => calls++);
        var window = listener.Handle;

        SendMessage(window, WmClipboardUpdate, 0, 0); // what Windows sends after a copy
        Assert.Equal(1, calls);

        listener.Dispose();
        Assert.False(IsWindow(window));
        listener.Dispose(); // twice is harmless
    });

    [Fact]
    public void TheHistoryListensWhileItIsOnHiddenOrNotAndNotOtherwise() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var open = 0;
        using var widget = new ClipboardWidget(_ => { open++; return new Listening(() => open--); });
        Assert.Equal(0, open);   // made but not switched on
        widget.Start();
        Assert.Equal(1, open);
        widget.SetLive(false);   // the dock or top bar is hidden
        Assert.Equal(1, open);
        widget.SetLive(true);
        Assert.Equal(1, open);
        widget.Stop();           // switched off
        Assert.Equal(0, open);
        widget.SetLive(true);
        Assert.Equal(0, open);
        widget.Start();
        widget.Dispose();
        Assert.Equal(0, open);
    });
}
