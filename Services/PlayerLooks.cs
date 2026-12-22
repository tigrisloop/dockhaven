using System.Windows.Media;

namespace Dockhaven.Services;

/// <summary>The ten looks of a music player's picture. The names are saved in the settings and are part of the text keys (PlayerLook + name).</summary>
internal static class PlayerLooks
{
    internal const string Card = "card", Vinyl = "vinyl", Cassette = "cassette", Cd = "cd", Radio = "radio", Equalizer = "equalizer",
        Wave = "wave", Gramophone = "gramophone", Reels = "reels", Mp3 = "mp3";
    internal static readonly string[] All = [Card, Vinyl, Cassette, Cd, Radio, Equalizer, Wave, Gramophone, Reels, Mp3];

    internal static string Clean(string? look) =>
        All.FirstOrDefault(known => string.Equals(known, look?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Card;

    /// <summary>Where the tape is: the left reel holds the song's unplayed part and the right reel the played part (0 to 1 played).</summary>
    internal static (double Left, double Right) TapePacks(double played, double empty, double full)
    {
        played = Math.Clamp(double.IsNaN(played) ? 0 : played, 0, 1);
        return (full + (empty - full) * played, empty + (full - empty) * played);
    }

    /// <summary>The cover's colour made light enough to stand out on the card, which is painted with that same colour: the hue stays, the lightness becomes 66%.</summary>
    internal static Color Bright(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), light = (max + min) / 2;
        const double target = 0.66;
        // Around the grey of the same lightness, the colour a little stronger than it was (a grey stays grey).
        var chroma = max - min;
        var saturation = chroma < 0.02 ? 0 : Math.Min(0.8, 1.5 * chroma / (1 - Math.Abs(2 * light - 1)));
        var scale = chroma < 0.02 ? 0 : saturation * (1 - Math.Abs(2 * target - 1)) / chroma;
        byte Channel(double value) => (byte)Math.Round(Math.Clamp(target + (value - light) * scale, 0, 1) * 255);
        return Color.FromRgb(Channel(r), Channel(g), Channel(b));
    }

    /// <summary>Whether a look may move now: only a playing song, shown, with animations allowed, not on the battery saver and not while locked.</summary>
    internal static bool ShouldMove(bool playing, bool visible, bool animations, bool saver, bool locked) =>
        playing && visible && animations && !saver && !locked;
}
