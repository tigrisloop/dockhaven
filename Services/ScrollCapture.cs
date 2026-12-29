using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

internal enum ScrollStop { Complete, Cancelled, WindowLost, Limit, Uncertain, Unsettled, Elevated, Unavailable, Occluded, NoAnswer }
internal readonly record struct ScrollResult(BitmapSource? Picture, ScrollStop Stop);

/// <summary>Capture a vertical scroll from settled frames. The runner takes its pictures and scroll steps from its caller.</summary>
internal static partial class ScrollCapture
{
    internal const int MaxPixels = 16_000_000;
    internal const int MaxHeight = 16_000;
    private const int MaxSteps = 64;
    private const int Samples = 16;
    private const int StableSamples = 3;
    private const int EndSamples = 6;
    private const int LastSamples = 13; // about a second
    private const int MinimumOverlap = 24;
    private const int MinimumPane = 120;
    private const int Probe = 16;

    /// <summary>A window above the one that is captured. <paramref name="LeftOut"/>: Windows keeps it out of screen copies.</summary>
    internal readonly record struct Above(Int32Rect Bounds, bool ClickThrough = false, bool Own = false, bool LeftOut = false);

    /// <summary>
    /// Whether a picture of the viewport would show something else. A window that lets clicks through does not count, unless it is
    /// Dockhaven's own: its click ring and short messages stay out of the picture. Another program's window counts wherever its
    /// visible bounds are over the viewport, disabled or not: a hit test skips disabled windows and can miss a small drawing, and a
    /// capture refused once too often is better than somebody's chat in a picture. Dockhaven's own windows have see-through room
    /// around what is seen (the dock's headroom), so of them only what takes the mouse counts: <paramref name="reaches"/> says
    /// whether a click at that point gets to the captured window. It is asked every <see cref="Probe"/> pixels and along the far edges.
    /// </summary>
    internal static bool Covered(Int32Rect viewport, IEnumerable<Above> above, Func<int, int, bool> reaches)
    {
        foreach (var window in above)
        {
            if (window.LeftOut || window.ClickThrough && !window.Own) continue;
            if (ScreenCapture.OnMonitor(window.Bounds, viewport, minimum: 1) is not { } over) continue;
            if (window.ClickThrough || !window.Own) return true;
            foreach (var y in Probes(viewport.Y + over.Y, over.Height))
                foreach (var x in Probes(viewport.X + over.X, over.Width))
                    if (!reaches(x, y)) return true;
        }
        return false;

        static IEnumerable<int> Probes(int from, int length)
        {
            for (var at = 0; at < length - 1; at += Probe) yield return from + at;
            yield return from + length - 1;
        }
    }

    /// <summary>
    /// A dock or taskbar that hides itself keeps a strip a few pixels thick at the screen edge. Where only that is on top of the
    /// viewport, the viewport gives up <paramref name="edge"/> pixels there.
    /// </summary>
    internal static Int32Rect ClearOfEdges(Int32Rect viewport, Int32Rect display, int edge, Func<Int32Rect, bool> covered)
    {
        if (!covered(viewport)) return viewport;
        var inner = new Int32Rect(display.X + edge, display.Y + edge, display.Width - 2 * edge, display.Height - 2 * edge);
        if (ScreenCapture.OnMonitor(viewport, inner) is not { } cut) return viewport;
        var clear = new Int32Rect(inner.X + cut.X, inner.Y + cut.Y, cut.Width, cut.Height);
        return covered(clear) ? viewport : clear;
    }

    /// <summary>The child window under the point (a file list, a document) is what scrolls, when it is one of useful size.</summary>
    internal static Int32Rect Pane(Int32Rect viewport, Int32Rect child, int x, int y) =>
        ScreenCapture.WindowAt([child], x, y) == 0 && ScreenCapture.OnMonitor(child, viewport, MinimumPane) is { } cut
            ? new(viewport.X + cut.X, viewport.Y + cut.Y, cut.Width, cut.Height) : viewport;

    /// <summary>Windows drops a wheel message from a program with fewer rights than the window's.</summary>
    internal static bool Refused(bool targetElevated, bool ownElevated) => targetElevated && !ownElevated;

    internal static bool Fits(int width, int height, int maxPixels = MaxPixels) =>
        width is > 0 and <= MaxHeight && height is > 0 and <= MaxHeight && (long)width * height <= maxPixels;

    internal static async Task<ScrollResult> RunAsync(Func<BitmapSource?> read, Func<ScrollStop?> step, Func<ScrollStop?> stop,
        Func<Task> wait, int maxPixels = MaxPixels, int edgeGutter = 0, Func<bool>? answers = null)
    {
        if (stop() is { } stopped) return new(null, stopped);
        if (read() is not { } first) return new(null, stop() ?? ScrollStop.Unavailable);
        if (stop() is { } afterRead) return new(null, afterRead);
        int width = first.PixelWidth, height = first.PixelHeight;
        if (!Fits(width, height, maxPixels)) return new(null, ScrollStop.Limit);

        int stride = width * 3, length = stride * height;
        int gutter = Math.Clamp(edgeGutter, 0, width / 8) * 3;
        (int Left, int Right) inset = default;
        int capacity = Math.Min(maxPixels / width, MaxHeight) * stride;
        var last = new byte[length];
        var candidate = new byte[length];
        var sample = new byte[length];
        Copy(first, last);
        BitmapSource? candidatePicture = null;
        using var stitched = new MemoryStream();

        async Task<ScrollStop?> Settle(bool initial = false, int end = EndSamples)
        {
            int equal = 0;
            for (var i = 0; i < Samples; i++)
            {
                await wait().ConfigureAwait(false);
                if (stop() is { } before) return before;
                var picture = read();
                if (stop() is { } after) return after;
                if (picture is null) return ScrollStop.Unavailable;
                if (picture.PixelWidth != width || picture.PixelHeight != height) return ScrollStop.WindowLost;
                Copy(picture, sample);
                if (equal != 0 && sample.AsSpan().SequenceEqual(candidate)) equal++;
                else
                {
                    (candidate, sample) = (sample, candidate);
                    candidatePicture = picture;
                    equal = 1;
                }
                if (equal < StableSamples) continue;
                if (initial || !candidate.AsSpan().SequenceEqual(last)) return null;
                // The first few identical reads may be before the app starts moving.
                if (i >= end - 1) return ScrollStop.Complete;
            }
            return ScrollStop.Unsettled;
        }

        if (await Settle(initial: true).ConfigureAwait(false) is { } initialStop) return new(null, initialStop);
        first = candidatePicture!;
        (last, candidate) = (candidate, last);

        ScrollResult Finish(ScrollStop reason)
        {
            if (stitched.Length == 0) return new(first, reason);
            var rows = (int)stitched.Length / stride;
            BitmapSource picture = BitmapSource.Create(width, rows, first.DpiX, first.DpiY, PixelFormats.Bgr24, null, stitched.GetBuffer(), stride);
            if (inset != default) picture = new CroppedBitmap(picture, new Int32Rect(inset.Left / 3, 0, width - (inset.Left + inset.Right) / 3, rows));
            picture.Freeze();
            return new(picture, reason);
        }

        for (var i = 0; i < MaxSteps; i++)
        {
            if (stop() is { } beforeStep) return Finish(beforeStep);
            if (Math.Max(stitched.Length, length) == capacity) return Finish(ScrollStop.Limit);
            if (step() is { } refused) return Finish(refused);
            var settled = await Settle().ConfigureAwait(false);
            if (settled == ScrollStop.Complete && answers is not null)
            {
                // A busy window looks like the end of the page: it has to answer, and then gets one more, longer round.
                if (!answers()) return Finish(ScrollStop.NoAnswer);
                settled = await Settle(end: LastSamples).ConfigureAwait(false);
            }
            if (settled is { } afterStep) return Finish(afterStep);
            var seamInset = inset;
            var found = Join(seamInset);
            if (found is null)
                foreach (var cut in Cuts())
                    if ((found = Join(cut)) is not null)
                    {
                        seamInset = cut;
                        break;
                    }
            if (stop() is { } afterJoin) return Finish(afterJoin);
            // What is left out has to stand still at every join: a side bar does, the blank space beside it may not.
            if (found is not { } join || !StandsStill(last, candidate, stride, gutter, seamInset)) return Finish(ScrollStop.Uncertain);
            int nextLength = (int)Math.Max(stitched.Length, length) + join.Shift * stride;
            if (nextLength > capacity) return Finish(ScrollStop.Limit);
            inset = seamInset;
            if (nextLength > stitched.Capacity) stitched.Capacity = Math.Min(capacity, Math.Max(nextLength, stitched.Capacity * 2));
            if (stitched.Length == 0) stitched.Write(last);
            stitched.Position = stitched.Length - (height - join.Seam) * stride;
            stitched.Write(candidate.AsSpan((join.Seam - join.Shift) * stride));
            (last, candidate) = (candidate, last);
        }

        return Finish(ScrollStop.Limit);

        (int Shift, int Seam)? Join((int Left, int Right) cut) =>
            stride - cut.Left - cut.Right < stride / 8 ? null : FindJoin(last, candidate, stride, cut.Left, cut.Right);

        // What to leave out of the match when whole rows do not match. Every omitted column is cropped from the result.
        IEnumerable<(int Left, int Right)> Cuts()
        {
            // Custom scrollbars can move in a narrow gutter.
            if (gutter != 0) yield return (Math.Max(inset.Left, gutter), Math.Max(inset.Right, gutter));
            // Columns that stand still beside the scrolling content, decided before anything is joined.
            if (stitched.Length != 0) yield break;
            var (left, right) = FixedColumns(last, candidate, stride);
            if (left == 0 && right == 0) yield break;
            yield return (left, right);
            yield return (left, Math.Max(right, gutter));
            yield return (Math.Max(left, gutter), right);
        }

        void Copy(BitmapSource picture, byte[] pixels)
        {
            var rgb = picture.Format == PixelFormats.Bgr24 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgr24, null, 0);
            rgb.CopyPixels(pixels, stride, 0);
        }
    }

    /// <summary>Find one proven positive shift between packed RGB pictures. The seam is a row index in the earlier picture.</summary>
    private static (int Shift, int Seam)? FindJoin(ReadOnlySpan<byte> last, ReadOnlySpan<byte> next, int stride, int left, int right)
    {
        var before = RowHashes(last, stride, left, right);
        var after = RowHashes(next, stride, left, right);
        int top = 0, bottom = before.Length;
        while (top < bottom && before[top] == after[top] && SamePixels(last, top, next, top, 1, stride, left, right)) top++;
        while (bottom > top && before[bottom - 1] == after[bottom - 1] && SamePixels(last, bottom - 1, next, bottom - 1, 1, stride, left, right)) bottom--;

        int maximumShift = bottom - top - Math.Max(MinimumOverlap, (bottom - top) / 4);
        int match = 0;
        for (var shift = 1; shift <= maximumShift; shift++)
        {
            var overlap = bottom - top - shift;
            if (!before.AsSpan(top + shift, overlap).SequenceEqual(after.AsSpan(top, overlap)) ||
                !SamePixels(last, top + shift, next, top, overlap, stride, left, right)) continue;
            if (match != 0) return null;
            match = shift;
        }
        if (match == 0) return null;

        // A blank stretch or a repeated pattern cannot establish where its rows came from.
        var uniqueBefore = UniqueRows(before);
        var uniqueAfter = UniqueRows(after);
        int anchors = 0;
        for (var i = top + match; i < bottom; i++)
            if (uniqueBefore.Contains(before[i]) && uniqueAfter.Contains(before[i]) && ++anchors >= 3)
                return (match, bottom);
        return null;
    }

    private static HashSet<ulong> UniqueRows(ulong[] hashes)
    {
        var unique = new HashSet<ulong>();
        var repeated = new HashSet<ulong>();
        foreach (var hash in hashes)
            if (!unique.Add(hash)) repeated.Add(hash);
        unique.ExceptWith(repeated);
        return unique;
    }

    /// <summary>The bytes at each side of the rows that are the same in both pictures, in whole pixels.</summary>
    private static (int Left, int Right) FixedColumns(ReadOnlySpan<byte> last, ReadOnlySpan<byte> next, int stride)
    {
        int left = stride, right = stride;
        for (var at = 0; at < last.Length; at += stride)
        {
            ReadOnlySpan<byte> before = last.Slice(at, stride), after = next.Slice(at, stride);
            left = Math.Min(left, before.CommonPrefixLength(after));
            var same = 0;
            while (same < right && before[stride - 1 - same] == after[stride - 1 - same]) same++;
            right = same;
        }
        return (left - left % 3, right - right % 3);
    }

    /// <summary>Whether the cut columns are the same in both pictures. The outer <paramref name="gutter"/> is the scrollbar's, which moves.</summary>
    private static bool StandsStill(ReadOnlySpan<byte> last, ReadOnlySpan<byte> next, int stride, int gutter, (int Left, int Right) cut)
    {
        for (var at = 0; at < last.Length; at += stride)
        {
            if (cut.Left > gutter && !last[(at + gutter)..(at + cut.Left)].SequenceEqual(next[(at + gutter)..(at + cut.Left)])) return false;
            int from = at + stride - cut.Right, to = at + stride - gutter;
            if (cut.Right > gutter && !last[from..to].SequenceEqual(next[from..to])) return false;
        }
        return true;
    }

    private static bool SamePixels(ReadOnlySpan<byte> before, int rowBefore, ReadOnlySpan<byte> after, int rowAfter, int rows, int stride, int left, int right)
    {
        if (left == 0 && right == 0) return before.Slice(rowBefore * stride, rows * stride).SequenceEqual(after.Slice(rowAfter * stride, rows * stride));
        int width = stride - left - right;
        for (var i = 0; i < rows; i++)
            if (!before.Slice((rowBefore + i) * stride + left, width).SequenceEqual(after.Slice((rowAfter + i) * stride + left, width)))
                return false;
        return true;
    }

    private static ulong[] RowHashes(ReadOnlySpan<byte> pixels, int stride, int left, int right)
    {
        var rows = new ulong[pixels.Length / stride];
        for (var row = 0; row < rows.Length; row++)
        {
            var bytes = pixels.Slice(row * stride + left, stride - left - right);
            var hash = 14695981039346656037UL;
            var words = MemoryMarshal.Cast<byte, ulong>(bytes);
            foreach (var word in words)
                hash = unchecked((hash ^ word) * 1099511628211UL);
            foreach (var value in bytes[(words.Length * sizeof(ulong))..])
                hash = unchecked((hash ^ value) * 1099511628211UL);
            rows[row] = hash;
        }
        return rows;
    }
}
