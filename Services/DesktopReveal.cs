using System.Windows;

namespace Dockhaven.Services;

/// <summary>A display in screen pixels, and how much of a window stays in sight on it.</summary>
internal readonly record struct RevealScreen(Int32Rect Bounds, Int32Rect Work, int Strip);

/// <summary>One window's picture going from one place to another (screen pixels).</summary>
internal readonly record struct RevealSlide(nint Window, Int32Rect From, Int32Rect To);

/// <summary>What the feature asks of the desktop (tests stand in for it, so they never touch real windows).</summary>
internal interface IRevealDesk
{
    /// <summary>The app windows, the top one first.</summary>
    IReadOnlyList<nint> Windows();
    IReadOnlyList<RevealScreen> Screens();
    /// <summary>Puts the windows on top of each other in this order; the first one stays where it is.</summary>
    void Restack(IReadOnlyList<nint> topFirst);
    /// <summary>Tells <paramref name="reveal"/> about switching, closing, display changes and the lock until disposed.</summary>
    IDisposable Watch(DesktopReveal reveal);
}

/// <summary>The pictures drawn over the windows.</summary>
internal interface IRevealPictures
{
    /// <summary>
    /// Shows a picture of each window at From (any strips go), calls <paramref name="covered"/> once they hide the windows,
    /// slides them to To and calls <paramref name="arrived"/>; then they go.
    /// </summary>
    void Slide(IReadOnlyList<RevealSlide> slides, bool animate, Action covered, Action arrived);
    /// <summary>Ends a running slide at once: what it has not yet called is called now.</summary>
    void Finish();
    /// <summary>A picture that stays over what is left in sight of each window (To, of the window at From) and takes the click.</summary>
    void Strips(IReadOnlyList<RevealSlide> slides, Action<nint> clicked);
    void Drop(nint window);
    void Clear();
}

/// <summary>
/// The mouse side of the wallpaper click, called on the hook thread: it notes where the first button went down and tells a
/// click (up within Windows' drag distance) from a drag. It never swallows and looks at no window.
/// </summary>
internal sealed class DesktopClicks(int dragX, int dragY, Action<Action> post, Action<int, int> pressed, Action clicked)
{
    private int _x, _y;
    private bool _pressed;

    internal bool Hear(in HookMouse mouse)
    {
        // Windows has swapped a left-handed person's buttons already: their first button arrives as the left one too.
        if (mouse.Message == 0x0201 /* WM_LBUTTONDOWN */) Press(mouse.X, mouse.Y);
        else if (mouse.Message == 0x0202 /* WM_LBUTTONUP */ && _pressed)
        {
            _pressed = false;
            if (Math.Abs(mouse.X - _x) <= dragX && Math.Abs(mouse.Y - _y) <= dragY) post(clicked);
        }
        return false;
    }

    // A method of its own, so only a press makes the closure.
    private void Press(int x, int y)
    {
        (_x, _y, _pressed) = (x, y, true);
        post(() => pressed(x, y));
    }
}

/// <summary>Click the wallpaper to show the desktop: every window slides to a screen edge and leaves a strip.</summary>
internal sealed class DesktopReveal(WindowMover mover, IWindowSystem windows, IRevealDesk desk, IRevealPictures pictures, Func<bool> animate,
    Func<TimeSpan, Action, IDisposable>? later = null)
{
    /// <summary>A window in one of these states stays where it is.</summary>
    private const WindowTraits Stays = WindowTraits.Hidden | WindowTraits.Cloaked | WindowTraits.Minimized | WindowTraits.FullScreen
        | WindowTraits.Elevated | WindowTraits.Hung | WindowTraits.Parked | WindowTraits.Dragged | WindowTraits.Own;

    /// <summary>A way back is only asked of a program: how often, and how far apart, it is looked whether it has happened.</summary>
    private const int Looks = 3;
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(300);

    /// <summary>The windows that still have to come back, as the click found them.</summary>
    private readonly Dictionary<nint, WindowPlace> _places = [];
    /// <summary>How each window went aside, for a strip over one that does not come back.</summary>
    private readonly Dictionary<nint, RevealSlide> _slid = [];
    private nint[] _order = [];
    private IDisposable? _watch, _look;
    private bool _returning, _moving, _off;

    internal bool Aside { get; private set; }

    /// <summary>A click on empty wallpaper: everything aside, or everything back.</summary>
    internal void Toggle()
    {
        pictures.Finish();
        if (Aside) BringBack(animate());
        else MoveAside();
    }

    /// <summary>A window came to the front (the taskbar, the dock, Alt+Tab, Start, a new window): all come back behind it.</summary>
    internal void SwitchedTo(nint window)
    {
        if (_moving) return;
        if (Aside) BringBack(animate(), window);
        else Retry();
    }

    /// <summary>Brings the windows back, <paramref name="front"/> on top of them.</summary>
    internal void BringBack(bool animate, nint front = 0)
    {
        pictures.Finish();
        if (!Aside)
        {
            Retry();
            return;
        }

        Aside = false;
        _returning = true;
        var slides = new List<RevealSlide>();
        foreach (var (window, place) in _places)
            if (mover.Has(window, MoveSource.Reveal) && windows.Identify(window) is not null
                && (windows.Traits(window) & (WindowTraits.Hidden | WindowTraits.Minimized)) == 0 && windows.Rects(window) is { } now)
                // The saved place is the window's rectangle; the picture shows the visible frame inside it.
                slides.Add(new(window, now.Frame, new(place.Bounds.X + now.Frame.X - now.Bounds.X, place.Bounds.Y + now.Frame.Y - now.Bounds.Y,
                    now.Frame.Width, now.Frame.Height)));
        pictures.Slide(slides, animate, static () => { }, () =>
        {
            PutBack();
            LookLater(Looks);
            _returning = false;
            desk.Restack(front == 0 ? [.. _order.Where(Open)] : [front, .. _order.Where(window => window != front && Open(window))]);
        });
    }

    /// <summary>The displays changed: all come back at once, wherever Windows has moved them in the meantime.</summary>
    internal void DisplaysChanged()
    {
        mover.ForgetLeft(MoveSource.Reveal);
        BringBack(animate: false);
    }

    /// <summary>The Windows session ends, or an installer closes the dock: every window goes back now, with no slide to wait for.</summary>
    internal void PutBackNow()
    {
        pictures.Clear(); // drops a running slide without its callbacks
        Aside = _returning = false;
        Retry();
    }

    /// <summary>An aside window was closed, hidden or minimized: its strip goes.</summary>
    internal void Gone(nint window) => pictures.Drop(window);

    /// <summary>The feature is switched off.</summary>
    internal void Off()
    {
        _off = true; // no strip from now on
        BringBack(animate: false);
        pictures.Finish();
        Stop();
        LookLater(Looks); // what does not come back stays in the mover's journal, for exit or the next start
    }

    /// <summary>Lets go of the pictures and stops listening. Moves nothing: on exit the mover puts its windows back.</summary>
    internal void Stop()
    {
        _look?.Dispose();
        pictures.Clear();
        _watch?.Dispose();
        _watch = null;
    }

    private bool Open(nint window) => windows.Identify(window) is not null;

    private void MoveAside()
    {
        Retry();
        var screens = desk.Screens();
        var slides = new List<RevealSlide>();
        var order = new List<nint>();
        foreach (var window in desk.Windows())
        {
            if (windows.Identify(window) is null) continue;
            var traits = windows.Traits(window);
            if ((traits & (WindowTraits.Hidden | WindowTraits.Cloaked | WindowTraits.Minimized | WindowTraits.Own)) == 0) order.Add(window);
            if ((traits & Stays) != 0 || windows.Rects(window) is not { } now || windows.Place(window) is not { } place) continue;
            var to = Target(now.Frame, screens);
            if (to == now.Frame) continue;
            slides.Add(new(window, now.Frame, to));
            _places[window] = place;
        }
        if (slides.Count == 0) return;

        foreach (var slide in slides) _slid[slide.Window] = slide;
        _order = [.. order];
        Aside = true;
        _watch ??= desk.Watch(this);
        pictures.Slide(slides, animate(), () => Move(slides), () => ShowStrips(slides, screens));
    }

    private void Move(List<RevealSlide> slides)
    {
        _moving = true; // moving a window can deliver its events right away
        try
        {
            foreach (var slide in slides)
            {
                mover.Move(slide.Window, slide.To, MoveSource.Reveal); // writes the old place down first
                if (mover.Has(slide.Window, MoveSource.Reveal)) mover.Hold(slide.Window, MoveSource.Reveal);
                else _places.Remove(slide.Window);
            }
        }
        finally { _moving = false; }
    }

    /// <summary>A strip only over a window that did go: one over a window that refused would cover all of it.</summary>
    private void ShowStrips(List<RevealSlide> slides, IReadOnlyList<RevealScreen> screens)
    {
        var strips = new List<RevealSlide>();
        foreach (var slide in slides)
            if (_places.ContainsKey(slide.Window) && windows.Rects(slide.Window) is { } now
                && Math.Abs(now.Frame.X - slide.To.X) <= 1 && Math.Abs(now.Frame.Y - slide.To.Y) <= 1
                && Visible(now.Frame, screens) is { IsEmpty: false } strip)
                strips.Add(new(slide.Window, now.Frame, strip));
        pictures.Strips(strips, window =>
        {
            windows.Activate(window);
            BringBack(animate(), window);
        });
    }

    /// <summary>Windows that could not come back last time (hidden, hung, being dragged) are tried again.</summary>
    private void Retry()
    {
        if (Aside || _returning || _places.Count == 0) return;
        PutBack();
        LookLater(Looks);
    }

    /// <summary>
    /// Looks again at what has not shown that it is back. A window that still has not after the last look gets its strip again:
    /// a click on it asks once more.
    /// </summary>
    private void LookLater(int looks)
    {
        _look?.Dispose();
        _look = _places.Count == 0 ? null : (later ?? WindowSlideBack.OnceAfter)(Between, () =>
        {
            if (Aside || _returning) return;
            PutBack();
            if (looks > 1) LookLater(looks - 1);
            else if (!_off && _places.Count > 0)
            {
                pictures.Clear();
                ShowStrips([.. _slid.Values.Where(slide => _places.ContainsKey(slide.Window)
                    && (windows.Traits(slide.Window) & (WindowTraits.Hidden | WindowTraits.Cloaked | WindowTraits.Minimized)) == 0)],
                    desk.Screens());
            }
        });
    }

    private void PutBack()
    {
        _moving = true;
        try
        {
            foreach (var window in _places.Keys) mover.Release(window, MoveSource.Reveal);
            mover.PutBack(MoveSource.Reveal, _places);
        }
        finally { _moving = false; }
        foreach (var window in _places.Keys.Where(window => !mover.Has(window, MoveSource.Reveal)).ToArray())
        {
            _places.Remove(window);
            pictures.Drop(window);
        }
        if (_places.Count > 0) return;
        _slid.Clear();
        _watch?.Dispose();
        _watch = null;
    }

    /// <summary>
    /// Where a window's visible frame goes: to the side of its display that is nearer, without reaching onto another display,
    /// else up or down. A window that no display shows stays.
    /// </summary>
    internal static Int32Rect Target(Int32Rect frame, IReadOnlyList<RevealScreen> screens)
    {
        if (screens.Count == 0) return frame;
        var home = screens.MaxBy(screen => Area(frame, screen.Bounds));
        if (Area(frame, home.Bounds) == 0) return frame;
        var (work, strip) = (home.Work, home.Strip);
        var x = Math.Clamp(frame.X, work.X + strip - frame.Width, Math.Max(work.X + strip - frame.Width, work.X + work.Width - strip));
        var y = Math.Clamp(frame.Y, work.Y + strip - frame.Height, Math.Max(work.Y + strip - frame.Height, work.Y + work.Height - strip));
        (int Rank, int X, int Y)[] edges =
        [
            (0, work.X + strip - frame.Width, y), (0, work.X + work.Width - strip, y),
            (1, x, work.Y + strip - frame.Height), (1, x, work.Y + work.Height - strip)
        ];
        return edges.Select(edge => (edge.Rank, To: new Int32Rect(edge.X, edge.Y, frame.Width, frame.Height)))
            .OrderBy(edge => screens.Where(screen => screen.Bounds != home.Bounds).Sum(screen => Area(edge.To, screen.Bounds)))
            .ThenBy(edge => edge.Rank)
            .ThenBy(edge => Math.Abs((long)edge.To.X - frame.X) + Math.Abs((long)edge.To.Y - frame.Y))
            .First().To;
    }

    /// <summary>The largest part of the frame that a display's work area shows; empty when none does.</summary>
    internal static Int32Rect Visible(Int32Rect frame, IReadOnlyList<RevealScreen> screens) =>
        screens.Select(screen => ScreenGlass.Common(frame, screen.Work)).Where(part => !part.IsEmpty)
            .OrderByDescending(part => (long)part.Width * part.Height).FirstOrDefault(Int32Rect.Empty);

    private static long Area(Int32Rect a, Int32Rect b) => ScreenGlass.Common(a, b) is { IsEmpty: false } part ? (long)part.Width * part.Height : 0;

    /// <summary>
    /// Whether the point is on empty wallpaper: the window there belongs to the desktop (<paramref name="rootClass"/> is its root
    /// window's class) and no icon is under it. Under a live wallpaper and with the icons off there is no icon to hit.
    /// <paramref name="iconUnder"/> answers null when nobody can say.
    /// </summary>
    internal static bool EmptyWallpaper(string rootClass, bool menuOpen, bool video, bool iconsShown, Func<bool?> iconUnder) =>
        !menuOpen && rootClass is "Progman" or "WorkerW" && (video || !iconsShown || iconUnder() == false);

    /// <summary>A window that may stand aside, or that a person switches to: not a tool window, not an overlay, not part of the shell.</summary>
    internal static bool IsAppWindow(long exStyle, string className) =>
        (exStyle & (0x80 /* WS_EX_TOOLWINDOW */ | 0x20 /* WS_EX_TRANSPARENT */ | 0x08000000 /* WS_EX_NOACTIVATE */)) == 0
        && className is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow"
            or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "ForegroundStaging");
}
