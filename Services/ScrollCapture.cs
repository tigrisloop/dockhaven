using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

internal enum ScrollStop { Complete, Cancelled, WindowLost, Limit, Uncertain, Unsettled, Elevated, Unavailable }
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
    private const int MinimumOverlap = 24;

    internal static bool Fits(int width, int height, int maxPixels = MaxPixels) =>
        width > 0 && height > 0 && height <= MaxHeight && (long)width * height <= maxPixels;

    internal static async Task<ScrollResult> RunAsync(Func<BitmapSource?> read, Func<ScrollStop?> step, Func<ScrollStop?> stop,
        Func<Task> wait, int maxPixels = MaxPixels)
    {
        if (stop() is { } stopped) return new(null, stopped);
        if (read() is not { } first) return new(null, stop() ?? ScrollStop.Unavailable);
        if (stop() is { } afterRead) return new(null, afterRead);
        int width = first.PixelWidth, height = first.PixelHeight;
        if (!Fits(width, height, maxPixels)) return new(null, ScrollStop.Limit);

        int stride = width * 3, length = stride * height;
        int capacity = Math.Min(maxPixels / width, MaxHeight) * stride;
        var last = new byte[length];
        var candidate = new byte[length];
        var sample = new byte[length];
        Copy(first, last);
        BitmapSource? candidatePicture = null;
        using var stitched = new MemoryStream();

        async Task<ScrollStop?> Settle(bool initial = false)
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
                if (i >= EndSamples - 1) return ScrollStop.Complete;
            }
            return ScrollStop.Unsettled;
        }

        if (await Settle(initial: true).ConfigureAwait(false) is { } initialStop) return new(null, initialStop);
        first = candidatePicture!;
        (last, candidate) = (candidate, last);

        ScrollResult Finish(ScrollStop reason)
        {
            if (stitched.Length == 0) return new(first, reason);
            var picture = BitmapSource.Create(width, (int)stitched.Length / stride, first.DpiX, first.DpiY,
                PixelFormats.Bgr24, null, stitched.GetBuffer(), stride);
            picture.Freeze();
            return new(picture, reason);
        }

        for (var i = 0; i < MaxSteps; i++)
        {
            if (stop() is { } beforeStep) return Finish(beforeStep);
            if (Math.Max(stitched.Length, length) == capacity) return Finish(ScrollStop.Limit);
            if (step() is { } refused) return Finish(refused);
            if (await Settle().ConfigureAwait(false) is { } afterStep) return Finish(afterStep);
            if (FindJoin(last, candidate, stride) is not { } join) return Finish(ScrollStop.Uncertain);
            if (stop() is { } afterJoin) return Finish(afterJoin);
            int nextLength = (int)Math.Max(stitched.Length, length) + join.Shift * stride;
            if (nextLength > capacity) return Finish(ScrollStop.Limit);
            if (nextLength > stitched.Capacity) stitched.Capacity = Math.Min(capacity, Math.Max(nextLength, stitched.Capacity * 2));
            if (stitched.Length == 0) stitched.Write(last);
            stitched.Position = stitched.Length - (height - join.Seam) * stride;
            stitched.Write(candidate.AsSpan((join.Seam - join.Shift) * stride));
            (last, candidate) = (candidate, last);
        }

        return Finish(ScrollStop.Limit);

        void Copy(BitmapSource picture, byte[] pixels)
        {
            var rgb = picture.Format == PixelFormats.Bgr24 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgr24, null, 0);
            rgb.CopyPixels(pixels, stride, 0);
        }
    }

    /// <summary>Find one proven positive shift between packed RGB pictures. The seam is a row index in the earlier picture.</summary>
    internal static (int Shift, int Seam)? FindJoin(ReadOnlySpan<byte> last, ReadOnlySpan<byte> next, int stride)
    {
        var before = RowHashes(last, stride);
        var after = RowHashes(next, stride);
        int top = 0, bottom = before.Length;
        while (top < bottom && before[top] == after[top] &&
            last.Slice(top * stride, stride).SequenceEqual(next.Slice(top * stride, stride))) top++;
        while (bottom > top && before[bottom - 1] == after[bottom - 1] &&
            last.Slice((bottom - 1) * stride, stride).SequenceEqual(next.Slice((bottom - 1) * stride, stride))) bottom--;

        int maximumShift = bottom - top - Math.Max(MinimumOverlap, (bottom - top) / 4);
        int match = 0;
        for (var shift = 1; shift <= maximumShift; shift++)
        {
            var overlap = bottom - top - shift;
            if (!before.AsSpan(top + shift, overlap).SequenceEqual(after.AsSpan(top, overlap)) ||
                !last.Slice((top + shift) * stride, overlap * stride).SequenceEqual(next.Slice(top * stride, overlap * stride))) continue;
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

    private static ulong[] RowHashes(ReadOnlySpan<byte> pixels, int stride)
    {
        var rows = new ulong[pixels.Length / stride];
        for (var row = 0; row < rows.Length; row++)
        {
            var hash = 14695981039346656037UL;
            foreach (var pixel in pixels.Slice(row * stride, stride))
                hash = unchecked((hash ^ pixel) * 1099511628211UL);
            rows[row] = hash;
        }
        return rows;
    }
}
