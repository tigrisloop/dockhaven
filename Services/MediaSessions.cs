using System.Runtime.InteropServices;
using Windows.Media.Control;

namespace Dockhaven.Services;

internal static class MediaSessions
{
    /// <summary>
    /// Which player the tile follows. Windows' own "current" player is often a stale one (a paused video left open
    /// in another app), so: the one playing (Windows' choice first), else the one that played last here, else the
    /// one most recently active, else Windows' choice. Every player is watched, so starting one switches the tile.
    /// </summary>
    internal static GlobalSystemMediaTransportControlsSession? Choose(
        GlobalSystemMediaTransportControlsSession? current, IReadOnlyList<GlobalSystemMediaTransportControlsSession> all, string? lastPlayed)
    {
        if (current is not null && IsPlaying(current)) return current;
        if (all.FirstOrDefault(IsPlaying) is { } playing) return playing;
        if (lastPlayed is not null && all.FirstOrDefault(s => PlayerId(s) == lastPlayed) is { } last) return last;
        return all.OrderByDescending(Active).FirstOrDefault() ?? current;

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

    internal static string? PlayerId(GlobalSystemMediaTransportControlsSession s)
    {
        try { return s.SourceAppUserModelId; }
        catch (COMException) { return null; }
    }
}
