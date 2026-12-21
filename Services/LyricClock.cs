using System.Runtime.InteropServices;
using Windows.Media.Control;

namespace Dockhaven.Services;

/// <summary>
/// Where in the song the lyrics are. One place for the music card, the island, Standby and the desktop widget, so a seek or a pause
/// is followed the same way everywhere: while playing, the time since the player last reported its position is added (at the
/// playback rate); while paused, nothing is added. The listener's per-song timing (<see cref="LyricOffsets"/>) is applied here too.
/// </summary>
internal static class LyricClock
{
    /// <summary>A line lights up a little before it is sung (seconds).</summary>
    internal const double Lead = 0.25;

    /// <summary>Seconds into the song now (pure, tested).</summary>
    internal static double Position(TimeSpan position, TimeSpan start, DateTimeOffset updated, DateTimeOffset now, bool playing, double rate = 1)
    {
        var seconds = (position - start).TotalSeconds;
        if (playing)
        {
            var elapsed = (now - updated).TotalSeconds;
            // A report from the future or from hours ago is not trusted to move the position.
            if (elapsed is > 0 and < 6 * 3600) seconds += elapsed * (rate is > 0 and <= 4 ? rate : 1);
        }
        return double.IsFinite(seconds) ? Math.Max(0, seconds) : 0;
    }

    /// <summary>The time on the lyrics' own clock: the lyrics are <paramref name="offset"/> seconds late, so the clock runs that much behind.</summary>
    internal static double LineTime(double position, double offset, double lead = Lead) => position - offset + lead;

    /// <summary>Where in the player a click on a line should seek to: the lyrics are late by the offset, so the line is heard that much later.</summary>
    internal static double SeekTarget(double lineSeconds, double offset) => Math.Max(0, lineSeconds + offset);

    /// <summary>The player's position now, read from its session (0 when it cannot be read).</summary>
    internal static double Now(GlobalSystemMediaTransportControlsSession? session)
    {
        if (session is null) return 0;
        try
        {
            var timeline = session.GetTimelineProperties();
            var info = session.GetPlaybackInfo();
            var playing = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            return Position(timeline.Position, timeline.StartTime, timeline.LastUpdatedTime, DateTimeOffset.Now, playing, info?.PlaybackRate ?? 1);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { return 0; }
    }

    /// <summary>The song's length in seconds from its session (0 when unknown).</summary>
    internal static double Length(GlobalSystemMediaTransportControlsSession? session)
    {
        try { return session?.GetTimelineProperties() is { } t ? Math.Max(0, (t.EndTime - t.StartTime).TotalSeconds) : 0; }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { return 0; }
    }
}
