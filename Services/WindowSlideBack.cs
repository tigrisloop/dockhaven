using System.Windows;

namespace Dockhaven.Services;

/// <summary>What decides whether a window slides back: its traits, window styles and visible frame.</summary>
internal readonly record struct SlideFacts(WindowTraits Traits, int Style, int ExStyle, bool Snapped, Int32Rect Frame);

internal static class WindowSlideBack
{
    private const int Caption = 0x00C00000, Sizing = 0x00040000, Tool = 0x80, NeverActivates = 0x08000000;

    /// <summary>Pixels over an edge that are rounding, not a window outside it.</summary>
    private const int Slop = 2;

    /// <summary>Everything that says a window is not for the person to see here, not theirs, or in a state of its own.</summary>
    private const WindowTraits LeftAlone = WindowTraits.Hidden | WindowTraits.Cloaked | WindowTraits.Minimized | WindowTraits.Maximized
        | WindowTraits.FullScreen | WindowTraits.Elevated | WindowTraits.Hung | WindowTraits.Parked | WindowTraits.Dragged | WindowTraits.Own;

    /// <summary>A window with a title bar or a sizing border: not a menu, a splash screen, an overlay or a notification.</summary>
    internal static bool AppWindow(int style, int exStyle) =>
        (exStyle & (Tool | NeverActivates)) == 0 && ((style & Caption) == Caption || (style & Sizing) != 0);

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
