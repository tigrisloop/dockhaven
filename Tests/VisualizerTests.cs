using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// The music visualizer. No test here captures sound: the maths is fed made-up samples, and the loop a made-up source and clock.
/// </summary>
[Collection("UiText")]
public sealed class VisualizerTests
{
    private const uint Rate = 48000;

    // ---- When it runs -------------------------------------------------------------------------

    [Theory]
    [InlineData(true, true, true, false, false, true, true)]
    [InlineData(false, true, true, false, false, true, false)] // switched off
    [InlineData(true, false, true, false, false, true, false)] // the island is hidden or a full-screen app runs
    [InlineData(true, true, false, false, false, true, false)] // the chosen player is not playing
    [InlineData(true, true, true, true, false, true, false)]   // locked, or the display is off
    [InlineData(true, true, true, false, true, true, false)]   // the display is dimmed
    [InlineData(true, true, true, false, false, false, false)] // no animations
    public void ItListensOnlyWhenEveryConditionHolds(bool on, bool shown, bool playing, bool locked, bool dimmed, bool animations, bool listens) =>
        Assert.Equal(listens, LoopbackLevels.ShouldRun(on, shown, playing, locked, dimmed, animations));

    [Fact]
    public void ADimmedDisplayIsKnownAndForgottenWhenItIsBrightAgain()
    {
        var hook = typeof(SessionPause).GetMethod("Hook", BindingFlags.Static | BindingFlags.NonPublic)!;
        var setting = Marshal.AllocHGlobal(24);
        try
        {
            void Display(int state)
            {
                Marshal.WriteInt32(setting, 20, state);
                hook.Invoke(null, [(nint)0, 0x0218, (nint)0x8013, setting, false]);
            }
            Display(2);
            Assert.True(SessionPause.Dimmed);
            Assert.False(SessionPause.Paused); // dimmed is still seen: the other features go on
            Display(1);
            Assert.False(SessionPause.Dimmed);
        }
        finally { Marshal.FreeHGlobal(setting); }
    }

    // ---- From samples to levels (native/src/sound.rs) -----------------------------------------

    private sealed class Meter : IDisposable
    {
        private readonly nint _bands;
        internal Meter(uint rate = Rate) => Assert.NotEqual(0, _bands = NativeSound.BandsNew(rate));
        internal void Feed(float[] samples, uint channels = 1) => NativeSound.BandsFeed(_bands, samples, (uint)(samples.Length / (int)Math.Max(channels, 1)), channels);
        internal float[] Take()
        {
            var levels = new float[LoopbackLevels.Bands + 1];
            levels[^1] = 42;
            NativeSound.BandsTake(_bands, levels);
            Assert.Equal(42, levels[^1]); // it writes one value per band and no more
            return levels[..^1];
        }
        public void Dispose() => NativeSound.BandsFree(_bands);
    }

    private static float[] Sine(double hertz, double amplitude, double seconds = 0.25, uint rate = Rate) =>
        [.. Enumerable.Range(0, (int)(seconds * rate)).Select(i => (float)(amplitude * Math.Sin(2 * Math.PI * hertz * i / rate)))];

    [Fact]
    public void SilenceIsAFlatLine()
    {
        using var meter = new Meter();
        meter.Feed(new float[4800]);
        Assert.All(meter.Take(), level => Assert.Equal(0, level));
        Assert.All(meter.Take(), level => Assert.Equal(0, level)); // nothing arrived at all, as loopback does in silence
    }

    [Theory]
    [InlineData(80, 0)]
    [InlineData(200, 1)]
    [InlineData(500, 2)]
    [InlineData(1250, 3)]
    [InlineData(3150, 4)]
    [InlineData(8000, 5)]
    public void EveryToneStandsHighestInItsOwnBand(double hertz, int band)
    {
        using var meter = new Meter();
        meter.Feed(Sine(hertz, 0.5));
        var levels = meter.Take();
        Assert.Equal(band, Array.IndexOf(levels, levels.Max()));
        Assert.InRange(levels[band], 0.7f, 1f);
        Assert.All(Enumerable.Range(0, levels.Length).Where(i => Math.Abs(i - band) > 1), i => Assert.True(levels[i] < levels[band] - 0.3f));
    }

    [Fact]
    public void AQuietSoundStandsLowerThanALoudOne()
    {
        using var loud = new Meter();
        using var quiet = new Meter();
        loud.Feed(Sine(500, 0.5));
        quiet.Feed(Sine(500, 0.05));
        var (high, low) = (loud.Take()[2], quiet.Take()[2]);
        Assert.InRange(low, 0.2f, high - 0.2f);
    }

    [Fact]
    public void AfterTheSoundStopsTheBarsFallStepByStepToTheFlatLine()
    {
        using var meter = new Meter();
        meter.Feed(Sine(500, 0.5));
        var first = meter.Take()[2];
        var second = meter.Take()[2];
        Assert.InRange(second, first - 0.2f, first - 0.05f);
        for (var i = 0; i < 15; i++) meter.Take();
        Assert.All(meter.Take(), level => Assert.Equal(0, level));
    }

    [Fact]
    public void BrokenSamplesNeverBreakTheLevels()
    {
        using var meter = new Meter();
        meter.Feed([float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue, float.MinValue, 0.5f]);
        Assert.All(meter.Take(), level => Assert.InRange(level, 0f, 1f));
        meter.Feed(Sine(500, 0.5));
        Assert.InRange(meter.Take()[2], 0.7f, 1f);
    }

    [Fact]
    public void BothFrontChannelsAreHeardAndNonsenseIsRefused()
    {
        using var meter = new Meter();
        meter.Feed([.. Sine(500, 0.5).SelectMany(s => new[] { 0f, s })], channels: 2);
        Assert.InRange(meter.Take()[2], 0.5f, 1f);
        Assert.Equal(0, NativeSound.BandsNew(0));
        using var silent = new Meter();
        silent.Feed([1f, 1f], channels: 0);
        Assert.All(silent.Take(), level => Assert.Equal(0, level));
    }

    [Fact]
    public void AHandsFreeSampleRateStaysInRange()
    {
        using var meter = new Meter(16000);
        var random = new Random(1);
        meter.Feed([.. Enumerable.Range(0, 16000).Select(_ => (float)(random.NextDouble() * 2 - 1))]);
        Assert.All(meter.Take(), level => Assert.InRange(level, 0f, 1f));
    }

    // ---- The loop around the device -----------------------------------------------------------

    private sealed class Fake(params float[]?[] reads) : ILevelSource
    {
        private readonly Queue<float[]?> _reads = new(reads);
        internal int Disposed;
        internal readonly ManualResetEventSlim Read1 = new(), Gone = new();

        public bool Read(float[] levels)
        {
            Read1.Set();
            if (!_reads.TryDequeue(out var next)) return true; // the same as before
            next?.CopyTo(levels, 0);
            return next is not null; // null: the device is gone
        }

        public void Dispose()
        {
            Interlocked.Increment(ref Disposed);
            Gone.Set();
        }
    }

    private static float[] All(float value) => [.. Enumerable.Repeat(value, LoopbackLevels.Bands)];

    private static (List<TimeSpan> Waits, List<float> Shown) Listen(Func<ILevelSource?> open, int rounds)
    {
        var waits = new List<TimeSpan>();
        var shown = new List<float>();
        LoopbackLevels.Listen(open, levels => shown.Add(levels[0]), wait => { waits.Add(wait); return waits.Count == rounds; });
        return (waits, shown);
    }

    [Fact]
    public void ItNeverDrawsMoreOftenThanTheLimitForEndlessAnimations()
    {
        var source = new Fake(All(0.5f), All(0.6f), All(0.7f));
        var (waits, shown) = Listen(() => source, 3);
        Assert.All(waits, wait => Assert.True(wait >= TimeSpan.FromSeconds(1.0 / AnimationPolicy.LoopFrameRate)));
        Assert.Equal([0.5f, 0.6f, 0.7f], shown);
        Assert.Equal(1, source.Disposed);
    }

    [Fact]
    public void LevelsThatDidNotChangeAreNotDrawnAgain()
    {
        var source = new Fake(All(0), All(0), All(0.5f));
        Assert.Equal([0.5f], Listen(() => source, 6).Shown);
    }

    [Fact]
    public void ALostDeviceIsClosedShownFlatAndOpenedAgainAfterAPause()
    {
        var lost = new Fake(All(0.5f), null);
        var next = new Fake(All(0.3f));
        var sources = new Queue<ILevelSource>([lost, next]);
        var (waits, shown) = Listen(sources.Dequeue, 3);
        Assert.Equal([LoopbackLevels.Frame, LoopbackLevels.RetryPause, LoopbackLevels.Frame], waits);
        Assert.Equal([0.5f, 0f, 0.3f], shown);
        Assert.Equal((1, 1), (lost.Disposed, next.Disposed));
    }

    [Fact]
    public void ADeviceThatCannotBeOpenedIsTriedAfterAPauseEveryTime()
    {
        var opens = 0;
        var (waits, shown) = Listen(() => { opens++; return null; }, 4);
        Assert.Equal(4, opens);
        Assert.All(waits, wait => Assert.Equal(LoopbackLevels.RetryPause, wait));
        Assert.True(LoopbackLevels.RetryPause >= TimeSpan.FromSeconds(1));
        Assert.Empty(shown);
    }

    [Fact]
    public void EveryStartHasOneStopAndAskingTwiceDoesNothing()
    {
        var made = new List<Fake>();
        var levels = new LoopbackLevels(() => { var fake = new Fake(); lock (made) made.Add(fake); return fake; }, _ => { });
        for (var round = 0; round < 2; round++)
        {
            levels.Run(true);
            levels.Run(true);
            Assert.True(SpinWait.SpinUntil(() => { lock (made) return made.Count == round + 1; }, 5000));
            Assert.True(made[round].Read1.Wait(5000));
            levels.Run(false);
            levels.Run(false);
            Assert.True(made[round].Gone.Wait(5000));
        }
        Assert.Equal(2, made.Count);
        Assert.All(made, fake => Assert.Equal(1, fake.Disposed));
    }

    private sealed class Broken : ILevelSource
    {
        internal Thread? Thread;
        internal readonly ManualResetEventSlim Read1 = new();

        public bool Read(float[] levels)
        {
            Thread = Thread.CurrentThread;
            Read1.Set();
            throw new InvalidOperationException("made-up failure");
        }

        public void Dispose() { }
    }

    [Fact]
    public void ACaptureThreadThatFailedCanStillBeStopped()
    {
        var source = new Broken();
        var levels = new LoopbackLevels(() => source, _ => { });
        levels.Run(true);
        Assert.True(source.Read1.Wait(5000));
        Assert.True(source.Thread!.Join(5000)); // it has ended and cleaned up
        levels.Run(false); // on the window thread: an exception here would close the dock
        Assert.False(levels.Running);
    }

    // ---- Settings -----------------------------------------------------------------------------

    [Fact]
    public void ItIsOffByDefaultAlsoForAFileThatDoesNotKnowIt()
    {
        Assert.False(new VisualizerSettings().Enabled);
        var folder = Directory.CreateTempSubdirectory("dockhaven-visualizer-");
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            File.WriteAllText(path, "{\"Island\":true}");
            var preferences = new ApplicationPreferences(new DockSettingsStore(path));
            Assert.False(preferences.Current.Visualizer?.Enabled ?? false);
            Assert.Null(preferences.Save(preferences.Current with { Visualizer = new(true) }));
            Assert.True(new ApplicationPreferences(new DockSettingsStore(path)).Current.Visualizer!.Enabled);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ItsSwitchInSettingsSavesAndFollowsAChangeMadeElsewhere() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(AppLanguage.English);
        var folder = Directory.CreateTempSubdirectory("dockhaven-visualizer-");
        try
        {
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder.FullName, "settings.json")));
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            void Set(string field, object value) => typeof(SettingsWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);
            Set("_preferences", preferences);
            var refreshes = new List<Action>();
            Set("_featureRefreshes", refreshes);
            var panel = new StackPanel();
            typeof(SettingsWindow).GetMethod("BuildVisualizerPanel", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [panel]);

            var toggle = Assert.Single(ScreenReader.Walk(panel).OfType<CheckBox>());
            Assert.False(toggle.IsChecked);
            Assert.NotEqual("", AutomationProperties.GetName(toggle));
            toggle.IsChecked = true;
            Assert.True(preferences.Current.Visualizer!.Enabled);
            toggle.IsChecked = false;
            Assert.False(preferences.Current.Visualizer!.Enabled);
            preferences.Save(preferences.Current with { Visualizer = new(true) });
            Assert.Single(refreshes)();
            Assert.True(toggle.IsChecked);
        }
        finally
        {
            folder.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    // ---- The bars and the island --------------------------------------------------------------

    [Fact]
    public void ABarIsNeverLowerThanTheFlatLineOrTallerThanItsRoom()
    {
        Assert.Equal(VisualizerBars.Flat, VisualizerBars.BarHeight(0));
        Assert.Equal(VisualizerBars.Tallest, VisualizerBars.BarHeight(1));
        Assert.Equal(VisualizerBars.Tallest, VisualizerBars.BarHeight(7));
        Assert.Equal(VisualizerBars.Flat, VisualizerBars.BarHeight(-1));
        Assert.Equal(VisualizerBars.Flat, VisualizerBars.BarHeight(float.NaN));
    }

    [Fact]
    public void TheDrawnBarsGrowWithTheLevelsAndGoFlatAgain() => Sta.Run(() =>
    {
        var bars = new VisualizerBars();
        bars.Measure(new Size(100, 100));
        bars.Arrange(new Rect(bars.DesiredSize));
        int Painted()
        {
            bars.UpdateLayout();
            var picture = new RenderTargetBitmap((int)bars.ActualWidth, (int)bars.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            picture.Render(bars);
            var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            return Enumerable.Range(0, pixels.Length / 4).Count(i => pixels[i * 4 + 3] > 64);
        }
        var flat = Painted();
        Assert.True(flat > 0);
        bars.Show(All(1));
        Assert.True(Painted() > flat * 3);
        bars.Show(All(0));
        Assert.Equal(flat, Painted());
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });

    [Fact]
    public void TheIslandListensOnlyWhileTheChosenPlayerPlaysAndStopsUnderAFullScreenApp() => Sta.Run(() =>
    {
        var app = TestApplication.Ensure();
        UiText.Current.SetLanguage(AppLanguage.English);
        var before = app.FeaturePreferences.Current;
        var made = new List<Fake>();
        var island = new IslandWindow { SoundSource = () => { var fake = new Fake(); lock (made) made.Add(fake); return fake; } };
        try
        {
            var bars = (VisualizerBars)typeof(IslandWindow).GetField("_bars", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(island)!;
            var playing = typeof(IslandWindow).GetMethod("ShowPlaying", BindingFlags.Instance | BindingFlags.NonPublic)!;
            void Play(bool on) => playing.Invoke(island, ["Song", on]);
            int Made() { lock (made) return made.Count; }

            Assert.Null(app.FeaturePreferences.Save(before with { Visualizer = new(false) }));
            Play(true);
            Assert.Equal(Visibility.Collapsed, bars.Visibility);

            Assert.Null(app.FeaturePreferences.Save(app.FeaturePreferences.Current with { Visualizer = new(true) }));
            Play(true);
            var listens = AnimationPolicy.Allowed; // a PC without animations never listens
            Assert.Equal(listens ? Visibility.Visible : Visibility.Collapsed, bars.Visibility);
            if (!listens) return;
            Assert.True(SpinWait.SpinUntil(() => Made() == 1, 5000));

            Play(false);
            Assert.Equal(Visibility.Collapsed, bars.Visibility);
            Assert.True(made[0].Gone.Wait(5000));

            Play(true);
            Assert.True(SpinWait.SpinUntil(() => Made() == 2, 5000));
            island.SetSuppressed(true);
            Assert.Equal(Visibility.Collapsed, bars.Visibility);
            Assert.True(made[1].Gone.Wait(5000));
            Play(true);
            Assert.Equal(2, Made());
        }
        finally
        {
            island.Close();
            LiveActivities.Shared.Turn(false);
            app.FeaturePreferences.Save(before);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    [Fact]
    public void StandbyOverTheIslandEndsTheCapture() => Sta.Run(() =>
    {
        var app = TestApplication.Ensure();
        var before = app.FeaturePreferences.Current;
        var open = typeof(StandbyWindow).GetField("_open", BindingFlags.Static | BindingFlags.NonPublic)!;
        var made = new List<Fake>();
        var island = new IslandWindow { SoundSource = () => { var fake = new Fake(); lock (made) made.Add(fake); return fake; } };
        try
        {
            var bars = (VisualizerBars)typeof(IslandWindow).GetField("_bars", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(island)!;
            Assert.Null(app.FeaturePreferences.Save(before with { Visualizer = new(true) }));
            typeof(IslandWindow).GetMethod("ShowPlaying", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(island, ["Song", true]);
            if (!AnimationPolicy.Allowed) return; // a PC without animations never listens
            Assert.True(SpinWait.SpinUntil(() => { lock (made) return made.Count == 1; }, 5000));

            // Only the fact that it is open matters: no Standby window is made or shown.
            open.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(StandbyWindow)));
            island.Visualize(); // the island's one-second tick
            Assert.Equal(Visibility.Collapsed, bars.Visibility);
            Assert.True(made[0].Gone.Wait(5000));

            open.SetValue(null, null);
            island.Visualize();
            Assert.Equal(Visibility.Visible, bars.Visibility);
        }
        finally
        {
            open.SetValue(null, null);
            island.Close();
            LiveActivities.Shared.Turn(false);
            app.FeaturePreferences.Save(before);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });
}
