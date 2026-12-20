namespace Dockhaven.Services;

/// <summary>The three looks of a music player's picture: the cover as it is, a spinning record, or a cassette with turning reels.</summary>
internal static class PlayerLooks
{
    internal const string Card = "card", Vinyl = "vinyl", Cassette = "cassette";
    internal static readonly string[] All = [Card, Vinyl, Cassette];

    internal static string Clean(string? look) =>
        All.FirstOrDefault(known => string.Equals(known, look?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Card;

    /// <summary>Where the tape is: the left reel holds the song's unplayed part and the right reel the played part (0 to 1 played).</summary>
    internal static (double Left, double Right) TapePacks(double played, double empty, double full)
    {
        played = Math.Clamp(double.IsNaN(played) ? 0 : played, 0, 1);
        return (full + (empty - full) * played, empty + (full - empty) * played);
    }

    /// <summary>Whether a look may move now: only a playing song, shown, with animations allowed, not on the battery saver and not while locked.</summary>
    internal static bool ShouldMove(bool playing, bool visible, bool animations, bool saver, bool locked) =>
        playing && visible && animations && !saver && !locked;
}
