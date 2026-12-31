using System.Windows;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// What the island itself feeds the card service: the player as a card, and whether the sources that watch folders may run.
/// </summary>
public sealed partial class IslandWindow
{
    private const string MusicId = "music";

    // The track heard here: paused, it keeps its card. One that was already paused (a video left open) gets none.
    private string? _musicHeard;

    /// <summary>The switches of the sources that watch folders. They run only while the island is on as well.</summary>
    internal void ApplyActivities(LiveActivitiesSettings settings)
    {
        ClaudeCards.Source.On = settings.ClaudeCode;
        DownloadCards.Source.On = settings.Downloads;
    }

    private void StartActivities()
    {
        // Raised on a thread-pool thread.
        void Paused() => Dispatcher.BeginInvoke(WatchWhileSeen);
        Loaded += (_, _) =>
        {
            SessionPause.Changed += Paused;
            LiveActivities.Shared.Changed += ShowSongOnce;
            WatchWhileSeen();
        };
        Closed += (_, _) =>
        {
            SessionPause.Changed -= Paused;
            LiveActivities.Shared.Changed -= ShowSongOnce;
        };
    }

    private void WatchWhileSeen()
    {
        if (_closed) return;
        ClaudeCards.Source.Seen = DownloadCards.Source.Seen = !_suppressed && !SessionPause.Paused;
        Visualize();
        ShowSystemMonitor();
    }

    private void ShowPlaying(string title, bool playing)
    {
        _songPlaying = playing;
        Visualize();
        if (title.Length == 0 || !playing && title != _musicHeard)
        {
            _musicHeard = null;
            LiveActivities.Shared.Remove(MusicId);
        }
        else
        {
            _musicHeard = title;
            LiveActivities.Shared.Show(new LiveActivity(MusicId, "IconMusic", title, LiveActivities.Music));
        }
        ShowSongOnce();
    }

    // The card says what plays: the pill and the open panel do not say it a second time. A lyric line in the pill stays.
    private void ShowSongOnce()
    {
        var carded = LiveActivities.Shared.Top().Shown.Any(c => c.Id == MusicId);
        _song.Visibility = _song.Text.Length == 0 || carded && !WantsLyricLine ? Visibility.Collapsed : Visibility.Visible;
        _now.Visibility = carded ? Visibility.Collapsed : Visibility.Visible;
    }
}
