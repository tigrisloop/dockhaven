namespace Dockhaven.Services;

/// <summary>
/// Is the pointer being shaken: over the last 0.7 s its path is more than four times as long as the diagonal of the box
/// it stayed in, and at least <see cref="MinimumPath"/> pixels, so jitters and ordinary moves do nothing. Fed from the
/// mouse hook, so a move costs no allocation: the 0.7 s are kept as 35 slices of 20 ms, not as points.
/// </summary>
internal sealed class ShakeDetector
{
    internal const int WindowMs = 700, MinimumPath = 1000;
    private const int SliceMs = 20, Slices = WindowMs / SliceMs, TimesTheBox = 4;

    private readonly long[] _slice = new long[Slices];
    private readonly double[] _path = new double[Slices];
    private readonly int[] _left = new int[Slices], _top = new int[Slices], _right = new int[Slices], _bottom = new int[Slices];
    private long _last;
    private int _x, _y;

    internal ShakeDetector() => Reset();

    /// <summary>Forgets the path: after a shake, and while a button is held (drawing is not shaking).</summary>
    internal void Reset()
    {
        Array.Fill(_slice, long.MinValue / 2);
        _last = long.MinValue / 2;
    }

    /// <summary>The pointer is at x, y at <paramref name="ms"/>; true when this move completes a shake.</summary>
    internal bool Add(int x, int y, long ms)
    {
        var (fromX, fromY) = ms - _last <= WindowMs ? (_x, _y) : (x, y); // after a pause the path starts here
        (_x, _y, _last) = (x, y, ms);

        var now = ms / SliceMs;
        var i = (int)(now % Slices);
        if (_slice[i] != now)
        {
            (_slice[i], _path[i]) = (now, 0);
            (_left[i], _top[i], _right[i], _bottom[i]) = (fromX, fromY, fromX, fromY);
        }
        double dx = x - fromX, dy = y - fromY;
        _path[i] += Math.Sqrt(dx * dx + dy * dy);
        _left[i] = Math.Min(_left[i], Math.Min(x, fromX));
        _top[i] = Math.Min(_top[i], Math.Min(y, fromY));
        _right[i] = Math.Max(_right[i], Math.Max(x, fromX));
        _bottom[i] = Math.Max(_bottom[i], Math.Max(y, fromY));

        var path = 0d;
        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        for (var slice = 0; slice < Slices; slice++)
        {
            if (now - _slice[slice] >= Slices) continue;
            path += _path[slice];
            left = Math.Min(left, _left[slice]);
            top = Math.Min(top, _top[slice]);
            right = Math.Max(right, _right[slice]);
            bottom = Math.Max(bottom, _bottom[slice]);
        }
        if (path < MinimumPath) return false;
        double width = right - left, height = bottom - top;
        if (path <= TimesTheBox * Math.Sqrt(width * width + height * height)) return false;
        Reset();
        return true;
    }
}
