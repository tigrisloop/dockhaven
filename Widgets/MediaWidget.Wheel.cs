using System.Windows;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Where the music card's open list is on screen, for the mouse hook. The hook thread only compares numbers; the card
/// keeps them fresh. A wheel step over the list is taken, every other event passes on untouched.
/// </summary>
/// <param name="scroll">A step over the list, with its turn. Called on the hook thread: queue and return.</param>
/// <param name="missed">A step somewhere else (the list may have moved since it was last measured). Same thread.</param>
internal sealed class WheelOverList(Action<int> scroll, Action? missed = null)
{
    private sealed record Area(int Left, int Top, int Right, int Bottom);
    private volatile Area? _area;

    /// <summary>Two opposite corners of the list in screen pixels; a right-to-left list gives them the other way round.</summary>
    internal void Cover(double x1, double y1, double x2, double y2)
    {
        // A point at whole pixel p is inside from <= p < to exactly when Ceiling(from) <= p < Ceiling(to).
        int left = (int)Math.Ceiling(Math.Min(x1, x2)), right = (int)Math.Ceiling(Math.Max(x1, x2)),
            top = (int)Math.Ceiling(Math.Min(y1, y2)), bottom = (int)Math.Ceiling(Math.Max(y1, y2));
        if (_area is { } now && now.Left == left && now.Top == top && now.Right == right && now.Bottom == bottom) return;
        _area = new(left, top, right, bottom);
    }

    internal void Clear() => _area = null;

    internal bool OnMouse(in HookMouse mouse)
    {
        if (mouse.Message != 0x020A) return false;
        if (_area is not { } area || mouse.X < area.Left || mouse.X >= area.Right || mouse.Y < area.Top || mouse.Y >= area.Bottom)
        {
            missed?.Invoke();
            return false;
        }
        scroll(mouse.Wheel);
        return true;
    }
}

/// <summary>
/// Two-finger scrolling on a touchpad over the song list. The card stands in a window that never takes the focus
/// (so the app in front keeps it), and a touchpad's scrolling then never reaches the card. While the list is open,
/// Windows' scroll steps are heard through <see cref="InputHooks"/>: a step with the pointer over the list scrolls the
/// list (and goes nowhere else); every other step passes on untouched. Nothing is listened to while the list is closed.
/// </summary>
public sealed partial class MediaWidget
{
    private IDisposable? _wheelHook;
    private WheelOverList? _wheelOver;
    private int _wheelLooking;

    private void WheelHook(bool on)
    {
        if (on == (_wheelHook is not null)) return;
        if (!on)
        {
            _wheelHook!.Dispose();
            _wheelHook = null;
            _front!.LayoutUpdated -= WheelLayoutChanged;
            if (_backScroll is not null) _backScroll.IsVisibleChanged -= WheelListShown;
            if (_lyricsHost is not null) _lyricsHost.IsVisibleChanged -= WheelListShown;
            _wheelOver!.Clear();
            return;
        }
        var dispatcher = _front!.Dispatcher;
        _wheelOver ??= new WheelOverList(
            delta => dispatcher.BeginInvoke(DispatcherPriority.Input, () => ScrollByWheel(delta)),
            () =>
            {
                if (Interlocked.Exchange(ref _wheelLooking, 1) == 0) dispatcher.BeginInvoke(DispatcherPriority.Input, TrackWheelList);
            });
        _wheelHook = InputHooks.Shared.Mouse(_wheelOver.OnMouse);
        _front.LayoutUpdated += WheelLayoutChanged; // raised after every layout pass
        if (_backScroll is not null) _backScroll.IsVisibleChanged += WheelListShown;
        if (_lyricsHost is not null) _lyricsHost.IsVisibleChanged += WheelListShown;
        TrackWheelList();
    }

    private void WheelLayoutChanged(object? sender, EventArgs e) => TrackWheelList();

    private void WheelListShown(object sender, DependencyPropertyChangedEventArgs e) => TrackWheelList();

    /// <summary>Tells the hook where the open list is now.</summary>
    private void TrackWheelList()
    {
        _wheelLooking = 0;
        if (_wheelHook is null) return;
        FrameworkElement? list = _backScroll is { IsVisible: true } ? _backScroll : _lyricsHost is { IsVisible: true } ? _lyricsHost : null;
        if (list is null || PresentationSource.FromVisual(list) is null)
        {
            _wheelOver!.Clear();
            return;
        }
        var from = list.PointToScreen(new Point(0, 0));
        var to = list.PointToScreen(new Point(list.ActualWidth, list.ActualHeight));
        _wheelOver!.Cover(from.X, from.Y, to.X, to.Y);
    }

    private void ScrollByWheel(int delta)
    {
        TrackWheelList();
        if (!_wheelSeen)
        {
            _wheelSeen = true;
            AppLog.Write($"Music card: scrolling heard (step {delta})");
        }
        // The list of songs scrolls with the wheel; the lyrics follow the song by themselves, so there the wheel is only kept from the windows below.
        if (_backScroll is { IsVisible: true } songs) songs.ScrollToVerticalOffset(Math.Clamp(songs.VerticalOffset - delta * 0.6, 0, songs.ScrollableHeight));
    }
}
