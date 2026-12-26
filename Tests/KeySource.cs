using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Dockhaven.Tests;

/// <summary>Raises a key on an element the way the keyboard would, without pressing one: true when it was handled.</summary>
internal sealed class KeySource : IDisposable
{
    private readonly HwndSource _source = new(new HwndSourceParameters("key test") { ParentWindow = -3 /* message-only: nothing shows */, WindowStyle = 0 });

    internal bool Down(UIElement target, Key key) => Raise(target, key, Keyboard.PreviewKeyDownEvent);
    internal bool Up(UIElement target, Key key) => Raise(target, key, Keyboard.PreviewKeyUpEvent);

    private bool Raise(UIElement target, Key key, RoutedEvent routed)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, _source, 0, key) { RoutedEvent = routed };
        target.RaiseEvent(e);
        return e.Handled;
    }

    public void Dispose() => _source.Dispose();
}
