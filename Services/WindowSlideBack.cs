using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>What decides whether a window slides back: its traits, window styles and visible frame.</summary>
internal readonly record struct SlideFacts(WindowTraits Traits, int Style, int ExStyle, bool Snapped, Int32Rect Frame);

/// <summary>What the slide asks of Windows beyond what the mover's window system tells.</summary>
internal interface ISlideBackPc
{
    (int Style, int ExStyle) Styles(nint window);
    bool Snapped(nint window);
    IReadOnlyList<(Int32Rect Display, Int32Rect Work)> Screens();
    IEnumerable<nint> Shown();
    /// <summary>Invisible while the open effect pours it out of the dock.</summary>
    bool InEffect(nint window);
    bool Busy { get; }
    bool Animate { get; }
}

/// <summary>
/// Keep windows inside the screen: a window dropped partly under a dock or off the work area, or a new one opened there,
/// slides back inside. It hears two things, the end of a move and a window being shown, and has no timer unless one of
/// them is being answered. Off at first; off, it listens to nothing. Use it on the interface thread.
/// </summary>
internal sealed class WindowSlideBack(ISlideBackPc pc, IWindowSystem windows, WindowMover mover, WindowEvents events,
    Func<TimeSpan, Action, IDisposable> later, Func<long> milliseconds) : IDisposable
{
    private const string Seen = "slide-back";
    private const int Duration = 200, Tries = 3;
    /// <summary>How long a program is asked to answer: the interface thread waits meanwhile.</summary>
    private const int Ping = 40;
    /// <summary>After this long without the window taking a step, the slide stops and looks again.</summary>
    private const int Patience = 500;
    /// <summary>Windows snaps after a drop, and a program places a new window after showing it: both get this long first.</summary>
    private static readonly TimeSpan AfterDrop = TimeSpan.FromMilliseconds(100), AfterShow = TimeSpan.FromMilliseconds(250),
        Step = TimeSpan.FromMilliseconds(15), AfterSlide = TimeSpan.FromMilliseconds(300);
    /// <summary>For a program still loading: a window that does not answer, or is not shown yet.</summary>
    private static readonly TimeSpan[] LaterLooks = [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];

    internal static WindowSlideBack ForWindows() => new(new SlideBackPc(), new NativeWindows(), WindowMover.Shared,
        WindowEvents.Shared, OnceAfter, () => Environment.TickCount64);

    internal static IDisposable OnceAfter(TimeSpan time, Action then)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = time };
        timer.Tick += (_, _) => { timer.Stop(); then(); };
        timer.Start();
        return new Stopper(timer);
    }

    private sealed class Stopper(DispatcherTimer timer) : IDisposable
    {
        public void Dispose() => timer.Stop();
    }

    private readonly Dictionary<nint, IDisposable> _waiting = [];
    private readonly HashSet<WindowId> _givenUp = [];
    private IDisposable? _shown, _dropped;

    internal void Start()
    {
        if (_shown is not null || _dropped is not null) return;
        _shown = events.Listen(WindowEvents.Show, WindowEvents.Show, e => Appeared(e.Window));
        _dropped = events.Listen(WindowEvents.MoveSizeEnd, WindowEvents.MoveSizeEnd, e => Dropped(e.Window));
        if (_shown is null || _dropped is null) AppLog.Write("Keep windows inside the screen: Windows refused a window event hook.");
        // What is there now is not new, also when it is away on another virtual desktop.
        foreach (var window in pc.Shown()) mover.FirstTime(window, Seen);
    }

    internal void Stop()
    {
        _shown?.Dispose();
        _dropped?.Dispose();
        _shown = _dropped = null;
        foreach (var waiting in _waiting.Values) waiting.Dispose();
        _waiting.Clear();
    }

    public void Dispose() => Stop();

    private void Appeared(nint window)
    {
        if (IsAppWindow(window) && mover.FirstTime(window, Seen)) Wait(window, AfterShow, () => Look(window, 0));
    }

    private void Dropped(nint window)
    {
        if (!IsAppWindow(window)) return;
        mover.FirstTime(window, Seen);
        Wait(window, AfterDrop, () => Look(window, 0));
    }

    private bool IsAppWindow(nint window)
    {
        var (style, exStyle) = pc.Styles(window);
        return AppWindow(style, exStyle);
    }

    /// <summary>One wait for each window: a new one takes the place of the old.</summary>
    private void Wait(nint window, TimeSpan time, Action then)
    {
        if (_waiting.Remove(window, out var old)) old.Dispose();
        _waiting[window] = later(time, () =>
        {
            _waiting.Remove(window);
            then();
        });
    }

    /// <summary>Slides the window back if it is outside; after <see cref="Tries"/> slides that did not last it is left for good.</summary>
    private void Look(nint window, int tries, int again = 0)
    {
        // The open effect holds it: moved now, it would not be where its picture lands.
        if (pc.InEffect(window))
        {
            Wait(window, AfterShow, () => Look(window, tries, again));
            return;
        }
        if (pc.Busy || windows.Identify(window) is not { } id || _givenUp.Contains(id) || windows.Rects(window) is not { } now) return;
        var (style, exStyle) = pc.Styles(window);
        var facts = new SlideFacts(windows.Traits(window, Ping), style, exStyle, pc.Snapped(window), now.Frame);
        if (Target(facts, pc.Screens()) is not { } target)
        {
            // When only that keeps it where it is, it is looked at again; this is no slide.
            const WindowTraits Passing = WindowTraits.Hung | WindowTraits.Cloaked;
            if (again < LaterLooks.Length && (facts.Traits & Passing) != 0
                && Target(facts with { Traits = facts.Traits & ~Passing }, pc.Screens()) is not null)
                Wait(window, LaterLooks[again], () => Look(window, tries, again + 1));
            return;
        }
        if (tries == Tries) _givenUp.Add(id);
        else if (pc.Animate) Slide(window, now.Frame, target, milliseconds(), (now.Frame, now.Frame, milliseconds()), tries + 1);
        else if (Moved(window, target)) Check(window, tries + 1);
    }

    /// <summary>
    /// One step later: looks what became of the last one (where the window was, where it was asked to go and when) and
    /// posts the next. A step is not posted before the window has taken the one before, so none queue up in a slow program.
    /// </summary>
    private void Slide(nint window, Int32Rect from, Int32Rect to, long since, (Int32Rect Left, Int32Rect Asked, long At) last,
        int tries) => Wait(window, Step, () =>
    {
        if (windows.Rects(window) is not { } now) return;
        var waiting = !Near(now.Frame, last.Asked) && Near(now.Frame, last.Left);
        // Neither there nor where it was: the program or the person has moved it. A program may settle on a size of its own.
        if (!waiting && !SamePlace(now.Frame, last.Asked) || pc.Busy || pc.Snapped(window)
            || (windows.Traits(window, 0) & (WindowTraits.Maximized | WindowTraits.Minimized)) != 0
            || waiting && milliseconds() - last.At >= Patience) Check(window, tries); // look again when that is over
        else if (waiting) Slide(window, from, to, since, last, tries);
        else if (last.Asked == to) Check(window, tries);
        else
        {
            var time = Math.Min(1.0, (milliseconds() - since) / (double)Duration);
            var next = Between(from, to, 1 - Math.Pow(1 - time, 3)); // fast at first, then settling
            if (Moved(window, next)) Slide(window, from, to, since, (now.Frame, next, milliseconds()), tries);
        }
    });

    /// <summary>False when the window is not to be moved: a feature or the person holds it, or it cannot be moved now.</summary>
    private bool Moved(nint window, Int32Rect frame) => mover.Move(window, frame, MoveSource.SlideBack) == MoveResult.Moved;

    private void Check(nint window, int tries) => Wait(window, AfterSlide, () => Look(window, tries));

    private static Int32Rect Between(Int32Rect from, Int32Rect to, double part)
    {
        int At(int a, int b) => a + (int)Math.Round((b - a) * part);
        return new(At(from.X, to.X), At(from.Y, to.Y), At(from.Width, to.Width), At(from.Height, to.Height));
    }

    private static bool SamePlace(Int32Rect a, Int32Rect b) => Math.Abs(a.X - b.X) <= Slop && Math.Abs(a.Y - b.Y) <= Slop;

    private static bool Near(Int32Rect a, Int32Rect b) => SamePlace(a, b)
        && Math.Abs(a.Width - b.Width) <= Slop && Math.Abs(a.Height - b.Height) <= Slop;

    private const int Caption = 0x00C00000, Sizing = 0x00040000, Child = 0x40000000, Tool = 0x80, NeverActivates = 0x08000000;

    /// <summary>Pixels over an edge that are rounding, not a window outside it.</summary>
    private const int Slop = 2;

    /// <summary>Everything that says a window is not for the person to see here, not theirs, or in a state of its own.</summary>
    private const WindowTraits LeftAlone = WindowTraits.Hidden | WindowTraits.Cloaked | WindowTraits.Minimized | WindowTraits.Maximized
        | WindowTraits.FullScreen | WindowTraits.Elevated | WindowTraits.Hung | WindowTraits.Parked | WindowTraits.Dragged | WindowTraits.Own;

    /// <summary>A window with a title bar or a sizing border: not a menu, a splash screen, an overlay or a notification.</summary>
    internal static bool AppWindow(int style, int exStyle) => (style & Child) == 0
        && (exStyle & (Tool | NeverActivates)) == 0 && ((style & Caption) == Caption || (style & Sizing) != 0);

    /// <summary>
    /// Where the window's visible frame belongs, or null to leave it alone. <paramref name="screens"/> holds each display's
    /// own rectangle and its work area, which leaves out every reserved strip. All screen pixels.
    /// </summary>
    internal static Int32Rect? Target(SlideFacts window, IReadOnlyList<(Int32Rect Display, Int32Rect Work)> screens)
    {
        var frame = window.Frame;
        if ((window.Traits & LeftAlone) != 0 || window.Snapped || !AppWindow(window.Style, window.ExStyle)
            || frame.Width <= 0 || frame.Height <= 0) return null;

        Int32Rect? home = null;
        long most = 0;
        var spanned = 0;
        foreach (var (display, work) in screens)
        {
            long width = Math.Max(0, Math.Min(frame.X + frame.Width, display.X + display.Width) - Math.Max(frame.X, display.X));
            long height = Math.Max(0, Math.Min(frame.Y + frame.Height, display.Y + display.Height) - Math.Max(frame.Y, display.Y));
            if (width >= 48 && height >= 32) spanned++; // as much as WindowPlacement counts as seen
            if (width * height > most) (home, most) = (work, width * height);
        }
        // A window no display shows may be hidden there by its program; one on two displays was put there.
        if (home is not { } area || spanned > 1) return null;

        var sizing = (window.Style & Sizing) != 0;
        var w = sizing ? Math.Min(frame.Width, area.Width) : frame.Width;
        var h = sizing ? Math.Min(frame.Height, area.Height) : frame.Height;
        // Larger than the work area and of a fixed size: its top left shows, with the title bar.
        var x = Math.Clamp(frame.X, area.X, Math.Max(area.X, area.X + area.Width - w));
        var y = Math.Clamp(frame.Y, area.Y, Math.Max(area.Y, area.Y + area.Height - h));
        return Math.Abs(x - frame.X) <= Slop && Math.Abs(y - frame.Y) <= Slop
            && frame.Width - w <= Slop && frame.Height - h <= Slop ? null : new(x, y, w, h);
    }
}

/// <summary>The real answers. All of them only read.</summary>
internal sealed class SlideBackPc : ISlideBackPc
{
    public (int Style, int ExStyle) Styles(nint window) => (GetWindowLong(window, -16 /* GWL_STYLE */), GetWindowLong(window, -20 /* GWL_EXSTYLE */));

    /// <summary>Snapped to a half, a quarter or a place of Snap layouts.</summary>
    public bool Snapped(nint window) => IsWindowArranged(window);

    public IReadOnlyList<(Int32Rect Display, Int32Rect Work)> Screens() => Displays.Read().Select(display =>
    {
        Displays.TryGetAreas(display.Handle, out var bounds, out var work);
        return (bounds, work);
    }).ToList();

    public IEnumerable<nint> Shown()
    {
        var shown = new List<nint>();
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window)) shown.Add(window);
            return true;
        }, 0);
        return shown;
    }

    public bool InEffect(nint window) => GenieAnimator.Hides(window);

    /// <summary>Locked, the display off, a full-screen app, or a mouse button held: a program may be dragging its window itself.</summary>
    public bool Busy => SessionPause.Paused || FullScreen.AppInFront()
        || (GetAsyncKeyState(1 /* VK_LBUTTON */) & 0x8000) != 0 || (GetAsyncKeyState(2 /* VK_RBUTTON, the main one when swapped */) & 0x8000) != 0;

    public bool Animate => AnimationPolicy.Allowed;

    private delegate bool Each(nint window, nint data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumWindows(Each each, nint data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowArranged(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
}
