using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Bounce when an app needs you: one watcher for the whole program, listening only while the switch is on.</summary>
public partial class App
{
    private TaskbarFlashWatcher? _flashes;

    /// <summary>Windows would not let Dockhaven hear flashes on this PC.</summary>
    internal bool FlashesRefused => _flashes?.Refused == true;

    private void StartAttentionBounce()
    {
        if (Smoke) return;
        FeaturePreferences.Changed += (_, _) => SyncAttentionBounce();
        Exit += (_, _) => _flashes?.Stop();
        SyncAttentionBounce();
    }

    private void SyncAttentionBounce()
    {
        if (FeaturePreferences.Current.AttentionBounce?.Enabled != true) { _flashes?.Stop(); return; }
        if (_flashes is null)
        {
            _flashes = TaskbarFlashWatcher.ForWindows();
            _flashes.Requested += AttentionRequested;
        }
        _flashes.Start();
    }

    private void AttentionRequested(nint window)
    {
        _featureDock?.Attention(window);
        Tracker.Flagged(window);
        if (Tracker.Snapshot.FirstOrDefault(candidate => candidate.Handle == window) is not { } tracked) return;
        foreach (var dock in _docks.Values) dock.Attention(tracked);
    }
}
