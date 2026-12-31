using System.Runtime.InteropServices;

namespace Dockhaven.Services;

/// <summary>What the visualizer listens to: a level from 0 to 1 for each band, and nothing else. The sound stays in native/src/sound.rs.</summary>
internal interface ILevelSource : IDisposable
{
    /// <summary>Writes one level per band. False: the device is gone or no longer the default one.</summary>
    bool Read(float[] levels);
}

/// <summary>
/// Listens to what this PC plays, only between <c>Run(true)</c> and <c>Run(false)</c>, on a thread of its own that exists only
/// then. Opening, reading and closing the device all happen on that thread, so a slow audio service never stops the window.
/// </summary>
internal sealed class LoopbackLevels(Func<ILevelSource?> open, Action<float[]> show)
{
    /// <summary>The same number as BANDS in native/src/sound.rs.</summary>
    internal const int Bands = 6;

    internal static readonly TimeSpan Frame = TimeSpan.FromSeconds(1.0 / AnimationPolicy.LoopFrameRate);
    internal static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(2);

    private ManualResetEvent? _stop;

    /// <summary>A locked PC, a display that is off and a full-screen app (which hides the island) all end the capture, not only the drawing.</summary>
    internal static bool ShouldRun(bool switchedOn, bool shown, bool playing, bool locked, bool dimmed, bool animations) =>
        switchedOn && shown && playing && !locked && !dimmed && animations;

    internal bool Running => _stop is not null;

    /// <summary>Starts or stops listening; asking for what already is does nothing. On the window thread.</summary>
    internal void Run(bool on)
    {
        if (on == Running) return;
        if (!on)
        {
            _stop!.Set();
            _stop = null;
            return;
        }
        var stop = _stop = new ManualResetEvent(false);
        new Thread(() =>
        {
            // The event is not disposed here: after a failure Run(false) still sets it.
            try { Listen(open, show, wait => stop.WaitOne(wait)); }
            catch (Exception ex) { AppLog.Write("Music visualizer: " + ex.Message); } // the bars stay flat; the dock goes on
        }) { IsBackground = true, Name = "Music visualizer" }.Start();
    }

    /// <summary>
    /// The loop: one reading per <see cref="Frame"/> until <paramref name="stopped"/> says so. A device that cannot be opened, is lost
    /// or changes is closed and opened again after <see cref="RetryPause"/>. <paramref name="show"/> is only called when the levels
    /// changed (silence costs no drawing) and always gets the same array.
    /// </summary>
    internal static void Listen(Func<ILevelSource?> open, Action<float[]> show, Func<TimeSpan, bool> stopped)
    {
        var levels = new float[Bands];
        var shown = new float[Bands];
        ILevelSource? source = null;
        try
        {
            TimeSpan wait;
            do
            {
                source ??= open();
                if (source is not null && source.Read(levels)) wait = Frame;
                else
                {
                    source?.Dispose();
                    source = null;
                    Array.Clear(levels);
                    wait = RetryPause;
                }
                if (levels.AsSpan().SequenceEqual(shown)) continue;
                levels.CopyTo(shown, 0);
                show(shown);
            } while (!stopped(wait));
        }
        finally { source?.Dispose(); }
    }
}

/// <summary>The default output device's loopback, read and turned into levels by dockhaven_native.dll.</summary>
internal sealed class NativeLevelSource : ILevelSource
{
    private nint _sound;

    private NativeLevelSource(nint sound) => _sound = sound;

    internal static ILevelSource? Open() => NativeSound.Open() is var sound && sound != 0 ? new NativeLevelSource(sound) : null;

    public bool Read(float[] levels) => _sound != 0 && NativeSound.Read(_sound, levels) != 0;

    public void Dispose()
    {
        if (_sound != 0) NativeSound.Close(_sound);
        _sound = 0;
    }
}

/// <summary>native/src/sound.rs. A handle is used by one thread only; every levels array holds <see cref="LoopbackLevels.Bands"/> values.</summary>
internal static class NativeSound
{
    private const string Library = "dockhaven_native";

    [DllImport(Library, EntryPoint = "dh_sound_open")] internal static extern nint Open();
    [DllImport(Library, EntryPoint = "dh_sound_read")] internal static extern int Read(nint sound, [Out] float[] levels);
    [DllImport(Library, EntryPoint = "dh_sound_close")] internal static extern void Close(nint sound);

    // The maths alone, for the tests: the capture uses the same functions inside the DLL.
    [DllImport(Library, EntryPoint = "dh_bands_new")] internal static extern nint BandsNew(uint rate);
    [DllImport(Library, EntryPoint = "dh_bands_feed")] internal static extern void BandsFeed(nint bands, [In] float[] samples, uint frames, uint channels);
    [DllImport(Library, EntryPoint = "dh_bands_take")] internal static extern void BandsTake(nint bands, [In, Out] float[] levels);
    [DllImport(Library, EntryPoint = "dh_bands_free")] internal static extern void BandsFree(nint bands);
}
