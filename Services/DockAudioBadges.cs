using System.Windows.Threading;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Services;

public enum AudioBadge { None, Playing, Muted }

/// <summary>
/// The speaker badge on the dock icon of an app that plays sound; clicking it mutes or unmutes that app only. Off by default. While on,
/// the audio sessions are read every few seconds (a snapshot, a few milliseconds) and only while a window of the dock is showing;
/// a change in the Windows volume mixer shows at the next read. Browser sessions count as one app (grouped by AudioSessions).
/// </summary>
internal sealed class DockAudioBadges
{
    internal static DockAudioBadges Shared { get; } = new();
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(4);

    private readonly Dictionary<string, AudioBadge> _state = new(StringComparer.OrdinalIgnoreCase);
    private DispatcherTimer? _timer;

    /// <summary>Raised on the UI thread after a read changed something.</summary>
    internal event Action? Changed;

    internal AudioBadge Of(string? executablePath) =>
        executablePath is not null && _state.TryGetValue(executablePath, out var badge) ? badge : AudioBadge.None;

    /// <summary>Starts or stops the reading to match the setting. Off holds no timer and no state.</summary>
    internal void Sync(bool enabled)
    {
        if (enabled && _timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Every };
            _timer.Tick += (_, _) => Refresh();
            _timer.Start();
            Refresh();
        }
        else if (!enabled && _timer is not null)
        {
            _timer.Stop();
            _timer = null;
            if (_state.Count > 0) { _state.Clear(); Changed?.Invoke(); }
        }
    }

    /// <summary>The badge of one app: playing wins over muted; an app with no sound and not muted has none.</summary>
    internal static AudioBadge Classify(bool playing, bool muted) => muted ? AudioBadge.Muted : playing ? AudioBadge.Playing : AudioBadge.None;

    /// <summary>Takes a snapshot of the sessions now. Skipped while the screen is locked or a full-screen app is in front.</summary>
    internal void Refresh()
    {
        if (_timer is null || SessionPause.Paused || NotificationBanner.IsFullScreenAppInFront()) return;
        var next = new Dictionary<string, AudioBadge>(StringComparer.OrdinalIgnoreCase);
        using (var sessions = new AudioSessions())
            foreach (var app in sessions.Read())
                if (app.ExecutablePath is { Length: > 0 } path && Classify(app.Playing, app.Muted) is var badge && badge != AudioBadge.None)
                    next[path] = next.TryGetValue(path, out var old) && old == AudioBadge.Playing ? old : badge;
        if (next.Count == _state.Count && next.All(pair => _state.TryGetValue(pair.Key, out var old) && old == pair.Value)) return;
        _state.Clear();
        foreach (var pair in next) _state[pair.Key] = pair.Value;
        Changed?.Invoke();
    }

    /// <summary>Mutes the app when it is playing, unmutes it when it is muted. Returns false when it has no audio session now.</summary>
    internal bool Toggle(string? executablePath)
    {
        if (executablePath is null) return false;
        using var sessions = new AudioSessions();
        var found = false;
        foreach (var app in sessions.Read().Where(a => string.Equals(a.ExecutablePath, executablePath, StringComparison.OrdinalIgnoreCase)))
        {
            found = true;
            app.Muted = !app.Muted;
        }
        Refresh();
        return found;
    }

    /// <summary>"Playing sound, mute" / "Muted, unmute" for a screen reader.</summary>
    internal static string Describe(AudioBadge badge) => badge switch
    {
        AudioBadge.Playing => UiText.Get("AudioBadgePlaying"),
        AudioBadge.Muted => UiText.Get("AudioBadgeMuted"),
        _ => ""
    };
}
