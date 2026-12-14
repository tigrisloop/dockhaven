namespace Dockhaven.Services;

/// <summary>Playlist order, rotation timing and which video each display gets. Pure, so it is tested without a screen.</summary>
internal static class WallpaperPlaylist
{
    internal const int MinMinutes = 1, MaxMinutes = 24 * 60;

    /// <summary>The playlist's videos that can be played now (the file exists), in list order.</summary>
    internal static IReadOnlyList<string> Playable(IEnumerable<string> ids, Func<string, bool> playable) =>
        ids.Where(playable).ToList();

    /// <summary>The play order: the list as it is, or a shuffle that is the same for the same seed.</summary>
    internal static IReadOnlyList<string> Order(IReadOnlyList<string> ids, bool shuffle, int seed)
    {
        if (!shuffle || ids.Count < 2) return ids;
        var order = ids.ToArray();
        var random = new Random(seed);
        for (var i = order.Length - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        return order;
    }

    /// <summary>
    /// One video id for each of <paramref name="displays"/> displays. The same video on all, the next one on each
    /// (display 2 shows what comes after display 1, and so on), or one video for all (the first id repeated).
    /// </summary>
    internal static IReadOnlyList<string> Pick(IReadOnlyList<string> playable, bool shuffle, int seed, int cursor, int displays, PlaylistLayout layout)
    {
        if (playable.Count == 0 || displays <= 0) return [];
        var order = Order(playable, shuffle, seed);
        var start = ((cursor % order.Count) + order.Count) % order.Count;
        return Enumerable.Range(0, displays)
            .Select(i => order[layout == PlaylistLayout.DifferentOnEach ? (start + i) % order.Count : start]).ToList();
    }

    /// <summary>The next cursor. A shuffled playlist gets a new order each time it has gone all the way round.</summary>
    internal static (int Cursor, int Seed) Advance(int cursor, int seed, int count, bool shuffle)
    {
        if (count <= 1) return (0, seed);
        var next = (cursor + 1) % count;
        return (next, shuffle && next == 0 ? seed + 1 : seed);
    }

    /// <summary>True when the video has been showing for the interval (no start time counts as due).</summary>
    internal static bool Due(DateTime? changedUtc, DateTime nowUtc, int intervalMinutes)
    {
        if (changedUtc is not { } changed) return true;
        var minutes = Math.Clamp(intervalMinutes, MinMinutes, MaxMinutes);
        // A saved time is not trusted: a value with an offset reads back as local time, and one from the future (a clock that
        // was ahead, a file from another PC) would stall the rotation until the clock caught up, so it counts as due (the
        // change that follows writes a real time).
        changed = changed.Kind == DateTimeKind.Local ? changed.ToUniversalTime() : DateTime.SpecifyKind(changed, DateTimeKind.Utc);
        if (changed > nowUtc) return true;
        return nowUtc - changed >= TimeSpan.FromMinutes(minutes);
    }

    /// <summary>The interval choices for the page: the fixed list, plus the stored value when it is not one of them (so it is shown as it is).</summary>
    internal static int[] IntervalChoices(IEnumerable<int> fixedChoices, int stored) =>
        fixedChoices.Append(stored).Distinct().Order().ToArray();
}
