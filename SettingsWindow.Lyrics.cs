using System.Windows;
using Dockhaven.Services;

namespace Dockhaven;

public partial class SettingsWindow
{
    /// <summary>
    /// Switching lyrics on here asks the same question as the music card's first press (what is sent, and to whom); a "no" puts the
    /// switch back. Clicks only: loading the window's saved values into the switch must not ask.
    /// </summary>
    private void LyricsToggle_Click(object sender, RoutedEventArgs e)
    {
        if (LyricsToggle.IsChecked != true || _preferences.Current.ShowLyrics && _preferences.Current.LyricsAsked) return;
        if (!LyricsConsent.Confirm(this)) LyricsToggle.IsChecked = false;
    }

    private void LyricsClearCache_Click(object sender, RoutedEventArgs e)
    {
        Lyrics.Engine.ClearCache();
        RecentSongs.Shared.Clear();
        ShowResult(UiText.Get("MediaHistoryCleared"), error: false);
    }
}
