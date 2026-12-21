using System.Windows;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// The one question that has to be answered "yes" before lyrics send anything: used by the music card's first press and by the
/// Settings switch. The text says what goes out (title, artist, album and length of the song that is playing, to LRCLIB). Lyrics
/// count as on only when they are switched on AND the question was answered, so a missing or damaged settings file means off.
/// </summary>
internal static class LyricsConsent
{
    /// <summary>True when these settings allow lyrics (and so lookups) to run.</summary>
    internal static bool Allowed(DockSettings settings) => settings.ShowLyrics && settings.LyricsAsked;

    /// <summary>Shows the question; true when the person says yes. Saves nothing.</summary>
    internal static bool Confirm(Window? owner) =>
        GlassDialog.Confirm(UiText.Get("LyricsAskTitle"), UiText.Get("LyricsAskText"), UiText.Get("LyricsAskYes"), UiText.Get("LyricsAskNo"), defaultYes: false, owner);

    /// <summary>
    /// The first use of lyrics (a new install): asks once and saves the answer. A "not now" is remembered so the question does
    /// not come back by itself. Returns true when lyrics are on now.
    /// </summary>
    internal static bool AskOnFirstUse(Window? owner)
    {
        if (Application.Current is not App app || app.FeaturePreferences.Current.LyricsAsked) return false;
        var yes = Confirm(owner);
        var features = app.FeaturePreferences;
        if (features.Save(features.Current with { ShowLyrics = yes, LyricsAsked = true }) is not null) return false;
        Lyrics.Enabled = yes;
        return yes;
    }
}
