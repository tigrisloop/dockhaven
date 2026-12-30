using System.Runtime.InteropServices;
using Windows.Media.Control;

namespace Dockhaven.Services;

internal static class MediaSessions
{
    /// <summary>
    /// Which player the tile follows: the one picked by hand (<see cref="PlayerChoice"/>) while it is there. Otherwise,
    /// as Windows' own "current" player is often a stale one (a paused video left open in another app): the one playing
    /// (Windows' choice first), else the one that played last here, else the one most recently active, else Windows'
    /// choice. Every player is watched, so starting one switches the tile.
    /// </summary>
    internal static GlobalSystemMediaTransportControlsSession? Choose(
        GlobalSystemMediaTransportControlsSession? current, IReadOnlyList<GlobalSystemMediaTransportControlsSession> all, string? lastPlayed)
    {
        return Pick(current, all, PlayerChoice.Shared.Chosen, lastPlayed, PlayerId, IsPlaying, Active);

        static bool IsPlaying(GlobalSystemMediaTransportControlsSession s)
        {
            try { return s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
            catch (COMException) { return false; }
        }
        static DateTimeOffset Active(GlobalSystemMediaTransportControlsSession s)
        {
            try { return s.GetTimelineProperties()?.LastUpdatedTime ?? DateTimeOffset.MinValue; }
            catch (COMException) { return DateTimeOffset.MinValue; }
        }
    }

    internal static T? Pick<T>(T? current, IReadOnlyList<T> all, string? chosen, string? lastPlayed,
        Func<T, string?> id, Func<T, bool> playing, Func<T, DateTimeOffset> active) where T : class
    {
        if (chosen is not null && all.Where(s => id(s) == chosen).ToList() is { Count: > 0 } mine)
            return mine.FirstOrDefault(playing) ?? mine[0];
        if (current is not null && playing(current)) return current;
        if (all.FirstOrDefault(playing) is { } now) return now;
        if (lastPlayed is not null && all.FirstOrDefault(s => id(s) == lastPlayed) is { } last) return last;
        return all.OrderByDescending(active).FirstOrDefault() ?? current;
    }

    internal static string? PlayerId(GlobalSystemMediaTransportControlsSession s)
    {
        try { return s.SourceAppUserModelId; }
        catch (COMException) { return null; }
    }
}
