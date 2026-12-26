using System.Windows;

namespace Dockhaven.Services.Ai;

/// <summary>Where the ring and the box of Mars go, in pixels of the screen the pointer is on.</summary>
internal static class MarsLayout
{
    /// <summary>The ring's window around the pointer: the ring's centre is half way across it and <paramref name="anchorY"/> down.</summary>
    internal static Int32Rect Around(Int32Rect work, int x, int y, int width, int height, int anchorY) =>
        Inside(work, x - width / 2, y - anchorY, width, height);

    /// <summary>
    /// The box beside the pointer: after it (before it in a right-to-left language) and below, on the other side near an edge, so it
    /// never covers the pointer. Above or below is chosen for the tallest the box gets, so it does not jump while the answer grows.
    /// The placing rule is adapted from an MIT licensed program (see THIRD_PARTY_NOTICES.md).
    /// </summary>
    internal static Int32Rect Beside(Int32Rect work, int x, int y, int width, int height, int mostHeight, int offset, bool rightToLeft)
    {
        int after = x + offset, before = x - offset - width;
        var fitsAfter = after + width <= work.X + work.Width;
        var fitsBefore = before >= work.X;
        var left = rightToLeft ? fitsBefore || !fitsAfter ? before : after
            : fitsAfter || !fitsBefore ? after : before;
        var top = y + offset + mostHeight <= work.Y + work.Height ? y + offset : y - offset - height;
        return Inside(work, left, top, width, height);
    }

    /// <summary>The centre of one action on a ring around (0, 0): the first at the top, the rest clockwise.</summary>
    internal static (double X, double Y) ItemCenter(int index, int count, double radius)
    {
        var angle = 2 * Math.PI * index / Math.Max(1, count);
        return (Math.Sin(angle) * radius, -Math.Cos(angle) * radius);
    }

    private static Int32Rect Inside(Int32Rect work, int left, int top, int width, int height)
    {
        width = Math.Min(width, work.Width);
        height = Math.Min(height, work.Height);
        return new(Math.Clamp(left, work.X, work.X + work.Width - width), Math.Clamp(top, work.Y, work.Y + work.Height - height), width, height);
    }
}
