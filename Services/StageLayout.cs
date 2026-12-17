using System.Windows;

namespace Dockhaven.Services;

/// <summary>The geometry of Stage mode (pixels): where the front window sits, where the strip of thumbnails goes and how a group is tiled. Pure, so it is tested.</summary>
internal static class StageLayout
{
    internal const int MaxSlots = 6;
    internal const int StripThickness = 176;
    internal const int Gap = 12;

    /// <summary>The strip goes on the edge away from the dock: the left, or the right when the dock is on the left.</summary>
    internal static Edge StripEdge(Edge dockEdge, bool rightToLeft) =>
        dockEdge == Edge.Left ? Edge.Right : dockEdge == Edge.Right ? Edge.Left : rightToLeft ? Edge.Right : Edge.Left;

    /// <summary>Splits the work area into the strip (with its thumbnail slots, all inside the strip) and the stage area beside it.</summary>
    internal static (Int32Rect Strip, Int32Rect Stage, Int32Rect[] Slots) Compute(Int32Rect work, Edge edge, int count)
    {
        count = Math.Clamp(count, 0, MaxSlots);
        var thickness = Math.Min(StripThickness, Math.Max(40, work.Width / 4));
        var strip = edge == Edge.Right
            ? new Int32Rect(work.X + work.Width - thickness, work.Y, thickness, work.Height)
            : new Int32Rect(work.X, work.Y, thickness, work.Height);
        var stage = edge == Edge.Right
            ? new Int32Rect(work.X, work.Y, work.Width - thickness, work.Height)
            : new Int32Rect(work.X + thickness, work.Y, work.Width - thickness, work.Height);
        var slots = new Int32Rect[count];
        if (count == 0) return (strip, stage, slots);
        var width = thickness - 2 * Gap;
        var height = Math.Min((int)(width * 0.64), Math.Max(24, (work.Height - Gap * (count + 1)) / count));
        var total = count * height + (count - 1) * Gap;
        var top = work.Y + Math.Max(Gap, (work.Height - total) / 2);
        for (var i = 0; i < count; i++) slots[i] = new Int32Rect(strip.X + Gap, top + i * (height + Gap), width, height);
        return (strip, stage, slots);
    }

    /// <summary>The window's rectangle centred in the area; larger than the area it is cut down to it (with a margin).</summary>
    internal static Int32Rect CenterIn(Int32Rect area, int width, int height)
    {
        var w = Math.Clamp(width, 100, Math.Max(100, area.Width - 2 * Gap));
        var h = Math.Clamp(height, 100, Math.Max(100, area.Height - 2 * Gap));
        return new Int32Rect(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
    }

    /// <summary>A group on the stage: the windows side by side, each the full height of the area.</summary>
    internal static Int32Rect[] Group(Int32Rect area, int count)
    {
        count = Math.Max(1, count);
        var width = (area.Width - Gap * (count + 1)) / count;
        var height = area.Height - 2 * Gap;
        return Enumerable.Range(0, count).Select(i => new Int32Rect(area.X + Gap + i * (width + Gap), area.Y + Gap, Math.Max(100, width), Math.Max(100, height))).ToArray();
    }

    /// <summary>The slot under a point, or -1.</summary>
    internal static int HitSlot(IReadOnlyList<Int32Rect> slots, int x, int y)
    {
        for (var i = 0; i < slots.Count; i++)
            if (Contains(slots[i], x, y)) return i;
        return -1;
    }

    internal static bool Contains(Int32Rect rect, int x, int y) => x >= rect.X && x < rect.X + rect.Width && y >= rect.Y && y < rect.Y + rect.Height;

    /// <summary>
    /// Which windows go where. <paramref name="front"/> is the window in front; <paramref name="others"/> are the other eligible windows, front-most first.
    /// Returns the stage window and the strip (at most <see cref="MaxSlots"/>); windows that do not fit are left alone.
    /// </summary>
    internal static (nint Stage, nint[] Strip, nint[] Left) Plan(nint front, IReadOnlyList<nint> others)
    {
        var rest = others.Where(w => w != front).Distinct().ToList();
        return (front, rest.Take(MaxSlots).ToArray(), rest.Skip(MaxSlots).ToArray());
    }
}
