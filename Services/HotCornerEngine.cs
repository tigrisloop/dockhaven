namespace Dockhaven.Services;

public enum Corner { None, TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>
/// Decides when a held pointer in a screen corner should fire. Pure logic (no timers, no Windows calls): the host feeds it the
/// pointer position (about every 50 ms near a corner, 200 ms elsewhere) and acts when <see cref="Step"/> returns a corner. A corner fires once per visit: the
/// pointer has to leave the corner area before it can fire again.
/// </summary>
internal sealed class HotCornerEngine
{
    private Corner _current;
    private DateTime _since;
    private bool _fired;

    /// <summary>The corner that had fired and that the last sample saw the pointer leave, else None.</summary>
    public Corner Left { get; private set; }

    /// <summary>Size of the corner area in pixels (a square).</summary>
    public int Size { get; set; } = 6;

    /// <summary>How long the pointer has to stay in the corner.</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(400);

    /// <summary>Which corner a point is in on a display, or None. Bounds are the display's full rectangle.</summary>
    internal static Corner Hit(int x, int y, int left, int top, int right, int bottom, int size)
    {
        var west = x >= left && x < left + size;
        var east = x < right && x >= right - size;
        var north = y >= top && y < top + size;
        var south = y < bottom && y >= bottom - size;
        if (north && west) return Corner.TopLeft;
        if (north && east) return Corner.TopRight;
        if (south && west) return Corner.BottomLeft;
        if (south && east) return Corner.BottomRight;
        return Corner.None;
    }

    /// <summary>
    /// The session is locked or the display is off: a hold starts over. A corner that has fired stays spent, or a pointer that
    /// rests in the "lock" corner would lock the PC again right after the unlock.
    /// </summary>
    public void Pause()
    {
        Left = Corner.None;
        if (!_fired) _current = Corner.None;
    }

    /// <summary>
    /// One sample. <paramref name="blocked"/> is true while a full-screen app is in front or a mouse button is held (dragging);
    /// it resets the dwell so a drag that ends in a corner does not fire. A corner that has fired stays spent until the pointer
    /// leaves it, so a click in it does not arm it again. Returns the corner to run, or None.
    /// </summary>
    public Corner Step(Corner hit, bool blocked, DateTime now)
    {
        Left = Corner.None;
        if (_fired)
        {
            if (hit == _current) return Corner.None;
            Left = _current;
        }
        if (blocked || hit == Corner.None)
        {
            _current = Corner.None;
            _fired = false;
            return Corner.None;
        }
        if (hit != _current)
        {
            _current = hit;
            _since = now;
            _fired = false;
            return Corner.None;
        }
        if (_fired || now - _since < Delay) return Corner.None;
        _fired = true;
        return hit;
    }
}
