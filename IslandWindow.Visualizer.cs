using System.Windows;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>The music visualizer in the pill: small bars that follow the sound of this PC while the chosen player plays.</summary>
public sealed partial class IslandWindow
{
    private readonly VisualizerBars _bars = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(12, 0, 0, 0) };
    private LoopbackLevels? _sound;
    private float[] _levels = [];
    private Action? _drawLevels;

    /// <summary>Where the levels come from. A test puts a made-up source here: tests capture no sound.</summary>
    internal Func<ILevelSource?> SoundSource { get; set; } = NativeLevelSource.Open;

    /// <summary>
    /// Starts or ends the capture to match what holds now. Asked when the player, the island or the session changes, when the settings
    /// are applied, and by the island's own one-second tick (Standby over the island,
    /// dimming, Windows' animations and the battery saver have no event here).
    /// </summary>
    internal void Visualize()
    {
        var listen = LoopbackLevels.ShouldRun(_app.FeaturePreferences.Current.Visualizer?.Enabled == true, !_closed && !_suppressed && !StandbyWindow.IsOpen,
            _songPlaying, SessionPause.Paused, SessionPause.Dimmed, AnimationPolicy.Allowed);
        if (listen == (_sound?.Running == true)) return;
        _bars.Show(new float[LoopbackLevels.Bands]); // starts flat, and leaves no old picture behind
        _bars.Visibility = listen ? Visibility.Visible : Visibility.Collapsed;
        // Built on first use: with the switch off there is nothing. The levels arrive on the capture's thread.
        _drawLevels ??= () => { if (_sound?.Running == true) _bars.Show(_levels); };
        _sound ??= new LoopbackLevels(() => SoundSource(), levels =>
        {
            _levels = levels;
            Dispatcher.BeginInvoke(DispatcherPriority.Render, _drawLevels);
        });
        _sound.Run(listen);
    }
}
