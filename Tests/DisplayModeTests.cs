using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;
using static Dockhaven.Services.DisplayMode;

namespace Dockhaven.Tests;

/// <summary>
/// Display mode. No test here reaches SetDisplayConfig: every one hands in its own stand-in and reads the flags it was given.
/// </summary>
[Collection("UiText")]
public class DisplayModeTests
{
    private const uint Restore = Apply | UseSupplied | AllowChanges | SaveToDatabase;
    /// <summary>An update ends every process of the install folder, the guard too: it has to wait while one is there.</summary>
    [Fact]
    public async Task AWaitingGuardIsSeenByTheUpdate()
    {
        using var trial = new Trial();
        Assert.False(GuardRuns(trial.Only));
        var watching = Task.Run(() => trial.Watch(Long, Long));
        Assert.True(trial.Signals.Ready.WaitOne(Long));
        Assert.True(GuardRuns(trial.Only));
        trial.Signals.Applied.Set();
        trial.Signals.Keep.Set();
        Assert.Equal(Kept, await watching);
        Assert.False(GuardRuns(trial.Only));

        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root)!;
        Assert.Contains("bool CanRestart() => !DisplayMode.GuardRuns() &&", File.ReadAllText(Path.Combine(root, "App.Updates.cs")));
    }

    private static readonly Layout Was = new(new byte[72], new byte[64]);
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(20), Short = TimeSpan.FromMilliseconds(60);

    /// <summary>A name of its own for "one guard at a time": not the real one, and not that of a test run beside this one.</summary>
    private static string Own() => $@"Local\Dockhaven.Display.test.{Guid.NewGuid():N}";

    [DllImport("kernel32.dll")] private static extern bool GetProcessShutdownParameters(out uint level, out uint flags);

    /// <summary>The stand-in for SetDisplayConfig: keeps the flags, and fails those it is told to.</summary>
    private sealed class Windows
    {
        public readonly List<uint> Flags = [];
        public Func<uint, int> Answer = _ => 0;
        public int Set(Layout? layout, uint flags)
        {
            // A supplied layout goes with exactly the "use what I give" flag, a topology flag with none.
            Assert.Equal((flags & UseSupplied) != 0, layout is not null);
            lock (Flags) Flags.Add(flags);
            return Answer(flags);
        }
    }

    [Fact]
    public void TheModesAreWindowsOwnTopologyFlags()
    {
        Assert.Equal(1u, (uint)Mode.PcOnly);
        Assert.Equal(2u, (uint)Mode.Duplicate);
        Assert.Equal(4u, (uint)Mode.Extend);
        Assert.Equal(8u, (uint)Mode.SecondOnly);
        Assert.Equal((0x40u, 0x80u, 0x20u, 0x200u, 0x400u), (Validate, Apply, UseSupplied, SaveToDatabase, AllowChanges));
    }

    [Theory]
    [InlineData(0, 1u, 1u)]
    [InlineData(0, 4u, 4u)]
    [InlineData(0, 0u, 0u)]  // no known topology
    [InlineData(0, 16u, 0u)] // "supplied" is not one of the four
    [InlineData(31, 4u, 0u)] // the database could not be read
    public void TheCurrentModeIsOnlyNamedWhenWindowsNamesOneOfTheFour(int error, uint topology, uint expected)
    {
        Assert.Equal(expected == 0 ? null : (Mode?)expected, ToMode(error, topology));
    }

    private static byte[] Paths(params (long Adapter, uint Target, bool Available, bool Active)[] paths)
    {
        var bytes = new byte[paths.Length * 72];
        for (var i = 0; i < paths.Length; i++)
        {
            var at = i * 72;
            BitConverter.GetBytes(paths[i].Adapter).CopyTo(bytes, at + 20); // targetInfo.adapterId
            BitConverter.GetBytes(paths[i].Target).CopyTo(bytes, at + 28);  // targetInfo.id
            BitConverter.GetBytes(paths[i].Available ? 1 : 0).CopyTo(bytes, at + 60); // targetInfo.targetAvailable
            BitConverter.GetBytes(paths[i].Active ? 1u : 0u).CopyTo(bytes, at + 68);  // flags
        }
        return bytes;
    }

    [Fact]
    public void ConnectedMonitorsCountWhetherTheyAreOnOrNot()
    {
        // "PC screen only" with a monitor plugged in: one active path, two connected monitors, each in several possible paths.
        var paths = Paths((7, 100, true, true), (7, 100, true, false), (7, 200, true, false), (7, 200, true, false), (7, 300, false, false), (9, 100, false, false));
        Assert.Equal(2, CountConnected(paths));
        Assert.Equal(2, CountConnected(Paths((7, 100, true, true), (9, 100, true, false)))); // the same target number on another adapter
        Assert.Equal(0, CountConnected([]));
    }

    [Fact]
    public void WithOneDisplayOnlyPcScreenOnlyIsOpen()
    {
        foreach (var mode in Enum.GetValues<Mode>())
        {
            Assert.Equal(mode == Mode.PcOnly, Available(mode, 1));
            Assert.True(Available(mode, 2));
            Assert.True(Available(mode, 0)); // the count could not be read: Windows' own check still stands in the way of a wrong one
        }
    }

    // ---- The guard: the copy that puts the old setup back --------------------------------

    private sealed class Trial : IDisposable
    {
        public readonly Signals Signals = new(Guid.NewGuid().ToString("N"));
        public readonly ManualResetEvent DockGone = new(false);
        public readonly Windows Windows = new();
        public (Layout?, Mode?) Before = (Was, Mode.Extend);
        public readonly string Only = Own();
        public int Watch(TimeSpan apply, TimeSpan keep) =>
            DisplayMode.Watch(Signals, DockGone, () => Before, Windows.Set, apply, keep, Only, TimeSpan.FromMilliseconds(5));
        public void Dispose() { Signals.Dispose(); DockGone.Dispose(); }
    }

    [Fact]
    public void KeptIsLeftAlone()
    {
        using var trial = new Trial();
        trial.Signals.Applied.Set();
        trial.Signals.Keep.Set();
        Assert.Equal(Kept, trial.Watch(Long, Long));
        Assert.Empty(trial.Windows.Flags);
        Assert.True(trial.Signals.Ready.WaitOne(0));
    }

    [Fact]
    public void NoAnswerPutsBackExactlyWhatWasOn()
    {
        using var trial = new Trial();
        trial.Signals.Applied.Set();
        Assert.Equal(WentBack, trial.Watch(Long, Short));
        Assert.Equal([Restore], trial.Windows.Flags);
    }

    [Fact]
    public void ADockThatNeverComesBackFromTheChangeStillGoesBack()
    {
        using var trial = new Trial();
        Assert.Equal(WentBack, trial.Watch(Short, Short)); // "applied" is never said
        Assert.Equal([Restore], trial.Windows.Flags);
    }

    [Theory]
    [InlineData(true)]  // the dock closed or crashed
    [InlineData(false)] // "Go back"
    public void BackOrADockThatIsGoneGoesBackAtOnce(bool dockGone)
    {
        using var trial = new Trial();
        trial.Signals.Applied.Set();
        if (dockGone) trial.DockGone.Set(); else trial.Signals.Back.Set();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(WentBack, trial.Watch(Long, Long));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void ADockThatDiesDuringTheChangeDoesNotWaitForIt()
    {
        using var trial = new Trial();
        trial.DockGone.Set();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(WentBack, trial.Watch(Long, Long));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void KeepThenExitIsStillKept()
    {
        using var trial = new Trial();
        trial.Signals.Applied.Set();
        trial.Signals.Keep.Set();
        trial.DockGone.Set();
        Assert.Equal(Kept, trial.Watch(Long, Long));
        Assert.Empty(trial.Windows.Flags);
    }

    [Fact]
    public void WithNoWayBackItDoesNotSayReady()
    {
        using var trial = new Trial { Before = (null, null) };
        Assert.Equal(NoWayBack, trial.Watch(Long, Long));
        Assert.False(trial.Signals.Ready.WaitOne(0));
        Assert.Empty(trial.Windows.Flags);
    }

    [Fact]
    public void WhenTheExactLayoutFailsTheModeBeforeThenThePcScreenAreTried()
    {
        var windows = new Windows { Answer = flags => flags == (Apply | (uint)Mode.PcOnly) ? 0 : 87 };
        Assert.True(GoBack((Was, Mode.Extend), windows.Set));
        Assert.Equal([Restore, Apply | (uint)Mode.Extend, Apply | (uint)Mode.PcOnly], windows.Flags);

        var stuck = new Windows { Answer = _ => 87 };
        Assert.False(GoBack((Was, Mode.PcOnly), stuck.Set));
        Assert.Equal([Restore, Apply | (uint)Mode.PcOnly], stuck.Flags);

        var unread = new Windows();
        Assert.True(GoBack((null, Mode.Duplicate), unread.Set));
        Assert.Equal([Apply | (uint)Mode.Duplicate], unread.Flags);
    }

    [Fact]
    public void WhileWindowsGivesNoAccessItGoesOnTrying()
    {
        using var trial = new Trial();
        var calls = 0;
        trial.Windows.Answer = _ => ++calls <= 12 ? 5 : 0; // locked, asleep or the prompt of Windows: ERROR_ACCESS_DENIED
        trial.Signals.Applied.Set();
        Assert.Equal(WentBack, trial.Watch(Long, Short));
        Assert.Equal(Enumerable.Repeat(Restore, 13), trial.Windows.Flags); // the exact layout, not a lesser one
        Assert.True(trial.Signals.Trying.WaitOne(0));
    }

    [Fact]
    public void ADriverThatIsBusyIsTriedAFewTimesOnly()
    {
        using var woken = new Trial();
        var calls = 0;
        woken.Windows.Answer = _ => ++calls <= 2 ? 31 : 0; // ERROR_GEN_FAILURE, right after waking
        woken.Signals.Applied.Set();
        Assert.Equal(WentBack, woken.Watch(Long, Short));
        Assert.Equal([Restore, Restore, Restore], woken.Windows.Flags);

        using var broken = new Trial();
        broken.Windows.Answer = _ => 31;
        broken.Signals.Applied.Set();
        Assert.Equal(Failed, broken.Watch(Long, Short));
        Assert.Equal(15, broken.Windows.Flags.Count); // five each: the layout, the mode before, the PC's own screen
    }

    [Fact]
    public void KeepWhileItIsStillTryingIsKept()
    {
        using var trial = new Trial();
        trial.Windows.Answer = _ =>
        {
            if (trial.Windows.Flags.Count == 3) trial.Signals.Keep.Set(); // unlocked, the picture is there, "Keep"
            return 5;
        };
        trial.Signals.Applied.Set();
        Assert.Equal(Kept, trial.Watch(Long, Short));
        Assert.Equal([Restore, Restore, Restore], trial.Windows.Flags);
    }

    [Fact]
    public async Task WhileOneGuardWaitsNoOtherGetsReady()
    {
        using var first = new Trial();
        first.Signals.Applied.Set();
        var waiting = Task.Run(() => first.Watch(Long, Long));
        Assert.True(first.Signals.Ready.WaitOne(TimeSpan.FromSeconds(10)));

        using var second = new Trial();
        Assert.Equal(NoWayBack, DisplayMode.Watch(second.Signals, second.DockGone, () => second.Before, second.Windows.Set, Short, Short, first.Only));
        Assert.False(second.Signals.Ready.WaitOne(0));
        Assert.Empty(second.Windows.Flags);

        first.Signals.Keep.Set();
        Assert.Equal(Kept, await waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        second.Signals.Applied.Set();
        second.Signals.Keep.Set();
        Assert.Equal(Kept, DisplayMode.Watch(second.Signals, second.DockGone, () => second.Before, second.Windows.Set, Long, Long, first.Only));
    }

    [Fact]
    public async Task TheGuardsCommandLineLeadsToTheSameSignals()
    {
        var id = Guid.NewGuid().ToString("N");
        var windows = new Windows();
        using var dock = new Signals(id);
        string[] args = ["Dockhaven.exe", GuardSwitch, Environment.ProcessId.ToString(), id];
        Assert.True(IsGuard(args));
        var guard = Task.Run(() =>
        {
            var code = -1;
            Sta.Run(() => code = RunGuard(args, () => (Was, Mode.Extend), windows.Set, Own())); // the real guard is Main's thread, which is STA
            return code;
        });
        Assert.True(dock.Ready.WaitOne(TimeSpan.FromSeconds(10)));
        dock.Applied.Set();
        dock.Keep.Set();
        Assert.Equal(Kept, await guard.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(windows.Flags);
        // Windows ends it after the dock, at sign-out and shutdown (a setting of this process only).
        Assert.True(GetProcessShutdownParameters(out var level, out _));
        Assert.Equal(0x100u, level);
    }

    [Theory]
    [InlineData("x", "0123456789abcdef0123456789abcdef")]
    [InlineData("4", "not-an-id")]
    [InlineData("-5", "0123456789abcdef0123456789abcdef")] // no such process
    public void AGuardStartedWithNonsenseDoesNothing(string pid, string id)
    {
        var windows = new Windows();
        Assert.Equal(NoWayBack, RunGuard(["Dockhaven.exe", GuardSwitch, pid, id], () => (Was, Mode.Extend), windows.Set, Own()));
        Assert.Empty(windows.Flags);
        Assert.False(IsGuard(["Dockhaven.exe", "--restart"]));
    }

    // ---- The dock's side ------------------------------------------------------------------

    private sealed class Guard : IGuard
    {
        public readonly List<string> Told = [];
        public int? Code;
        public bool Over { get; set; }
        public bool Trying { get; set; }
        public bool DoesNotEnd;
        public int? AtSessionEnd = WentBack;
        public void Applied() => Told.Add("applied");
        public Task<int?> End(bool keep)
        {
            Told.Add(keep ? "keep" : "back");
            return Task.FromResult<int?>(DoesNotEnd ? null : Code ?? (keep ? Kept : WentBack));
        }
        public int? GoBackNow()
        {
            Told.Add("now");
            return AtSessionEnd;
        }
        public void Dispose() => Told.Add("released");
    }

    private static Task<Outcome> Run(Windows windows, Guard? guard, Func<Func<bool>, bool> ask, Mode mode = Mode.SecondOnly) =>
        Switch(mode, windows.Set, () => (Was, Mode.Extend), () => Task.FromResult<IGuard?>(guard), ask, () => true);

    [Fact]
    public async Task ItChecksThenStartsTheGuardThenApplies()
    {
        var windows = new Windows();
        var guard = new Guard();
        var startedAt = -1;
        var outcome = await Switch(Mode.Duplicate, windows.Set, () => (Was, Mode.Extend),
            () => { startedAt = windows.Flags.Count; return Task.FromResult<IGuard?>(guard); }, _ => true);
        Assert.Equal(Outcome.Kept, outcome);
        Assert.Equal(1, startedAt); // after the check, before the change
        Assert.Equal([Validate | (uint)Mode.Duplicate, Apply | (uint)Mode.Duplicate], windows.Flags);
        Assert.Equal(["applied", "keep", "released"], guard.Told);
    }

    [Fact]
    public async Task ARefusedCheckChangesNothingAndStartsNothing()
    {
        var windows = new Windows { Answer = _ => 87 };
        var guard = new Guard();
        Assert.Equal(Outcome.NotChanged, await Run(windows, guard, _ => throw new InvalidOperationException("asked")));
        Assert.Equal([Validate | (uint)Mode.SecondOnly], windows.Flags);
        Assert.Empty(guard.Told);
    }

    [Fact]
    public async Task WithoutAGuardNothingIsApplied()
    {
        var windows = new Windows();
        Assert.Equal(Outcome.NotChanged, await Run(windows, null, _ => true));
        Assert.Equal([Validate | (uint)Mode.SecondOnly], windows.Flags);
    }

    [Fact]
    public async Task AFailedChangeIsPutBackAndNotAskedAbout()
    {
        var windows = new Windows { Answer = flags => flags == (Apply | (uint)Mode.SecondOnly) ? 31 : 0 };
        var guard = new Guard();
        Assert.Equal(Outcome.NotChanged, await Run(windows, guard, _ => throw new InvalidOperationException("asked")));
        Assert.Equal(["applied", "back", "released"], guard.Told);
    }

    [Fact]
    public async Task NotKeptGoesBackThroughTheGuard()
    {
        var windows = new Windows();
        var guard = new Guard();
        Assert.Equal(Outcome.WentBack, await Run(windows, guard, _ => false));
        Assert.Equal(["applied", "back", "released"], guard.Told);
        Assert.DoesNotContain(windows.Flags, f => (f & UseSupplied) != 0); // the guard did it, not the dock
    }

    [Fact]
    public async Task KeepThatComesTooLateSaysItWentBack()
    {
        var guard = new Guard { Code = WentBack };
        Assert.Equal(Outcome.WentBack, await Run(new Windows(), guard, _ => true));
    }

    [Theory]
    [InlineData(-1)] // killed or crashed
    [InlineData(1)]  // ended with Task Manager
    [InlineData(Failed)]
    public async Task WhenTheGuardDidNotGoBackTheDockDoes(int code)
    {
        var windows = new Windows();
        Assert.Equal(Outcome.WentBack, await Run(windows, new Guard { Code = code }, _ => false));
        Assert.Equal(Restore, windows.Flags[^1]);

        var stuck = new Windows { Answer = flags => (flags & Apply) != 0 && flags != (Apply | (uint)Mode.SecondOnly) ? 31 : 0 };
        Assert.Equal(Outcome.BackFailed, await Run(stuck, new Guard { Code = code }, _ => false));
    }

    [Fact]
    public async Task AChangeThatOutlivedTheGuardIsUndoneByTheDock()
    {
        var windows = new Windows();
        var guard = new Guard { Over = true }; // it went back while SetDisplayConfig was still under way
        Assert.Equal(Outcome.WentBack, await Run(windows, guard, _ => throw new InvalidOperationException("asked")));
        Assert.Equal(Restore, windows.Flags[^1]);
    }

    [Fact]
    public async Task OneChangeAtATimeAndASessionEndGoesBack()
    {
        var guard = new Guard();
        var second = Outcome.Kept;
        await Run(new Windows(), guard, _ =>
        {
            second = Run(new Windows(), new Guard(), _ => true).GetAwaiter().GetResult();
            GoBackNow();
            return false;
        });
        Assert.Equal(Outcome.Ignored, second);
        Assert.Equal(["applied", "now", "back", "released"], guard.Told);
        GoBackNow(); // nothing pending: nothing happens
        Assert.Equal(4, guard.Told.Count);
    }

    [Fact]
    public async Task AGuardThatIsStillTryingIsLeftToItsWork()
    {
        var windows = new Windows();
        Assert.Equal(Outcome.GoingBack, await Run(windows, new Guard { DoesNotEnd = true, Trying = true }, _ => false));
        Assert.Equal([Validate | (uint)Mode.SecondOnly, Apply | (uint)Mode.SecondOnly], windows.Flags); // no second way back beside it

        var hung = new Windows(); // it does not end and says nothing: the dock goes back itself
        Assert.Equal(Outcome.WentBack, await Run(hung, new Guard { DoesNotEnd = true }, _ => false));
        Assert.Equal(Restore, hung.Flags[^1]);
    }

    [Fact]
    public async Task ASecondChoiceWhileTheGuardIsStillTryingIsAnsweredWithTheMessage()
    {
        var guard = new Guard { DoesNotEnd = true };
        var second = Outcome.Ignored;
        await Run(new Windows(), guard, _ =>
        {
            guard.Trying = true;
            second = Run(new Windows(), new Guard(), _ => true).GetAwaiter().GetResult();
            return false;
        });
        Assert.Equal(Outcome.NotChanged, second);
    }

    [Fact]
    public async Task TheDocksOwnWayBackAlsoWaitsForAccess()
    {
        var calls = 0;
        var windows = new Windows { Answer = flags => flags == Restore && ++calls <= 3 ? 5 : 0 };
        Assert.Equal(Outcome.WentBack, await Run(windows, new Guard { Code = -1 }, _ => false));
        Assert.Equal([Restore, Restore, Restore, Restore], windows.Flags.Skip(2));
    }

    [Theory]
    [InlineData(-1, true)]          // ended before the dock could tell it
    [InlineData(0x40010004, true)]  // ended by Windows
    [InlineData(Failed, true)]
    [InlineData(WentBack, false)]
    [InlineData(Kept, false)]
    [InlineData(null, false)]       // still at it: not two at once
    public async Task ASessionEndGoesBackItselfWhenTheGuardCouldNot(int? code, bool itself)
    {
        var windows = new Windows();
        var atOnce = new List<uint>();
        await Run(windows, new Guard { AtSessionEnd = code }, _ =>
        {
            GoBackNow();
            atOnce.AddRange(windows.Flags.Skip(2));
            return false;
        });
        Assert.Equal(itself ? [Restore] : [], atOnce);
    }

    [Fact]
    public async Task ASessionEndAfterKeepChangesNothing()
    {
        var windows = new Windows();
        var guard = new EndedWhileKeeping();
        Assert.Equal(Outcome.Kept, await Switch(Mode.SecondOnly, windows.Set, () => (Was, Mode.Extend), () => Task.FromResult<IGuard?>(guard), _ => true));
        Assert.DoesNotContain(windows.Flags, f => (f & UseSupplied) != 0);
    }

    /// <summary>The session ends after "Keep", and Windows ends the guard before it could say so.</summary>
    private sealed class EndedWhileKeeping : IGuard
    {
        public bool Over => false;
        public bool Trying => false;
        public void Applied() { }
        public Task<int?> End(bool keep)
        {
            DisplayMode.GoBackNow();
            return Task.FromResult<int?>(-1);
        }
        public int? GoBackNow() => -1;
        public void Dispose() { }
    }

    // ---- What the person sees ----------------------------------------------------------------

    [Fact]
    public void TheMenuTicksTheCurrentModeAndGreysWhatNeedsTwoDisplays() => Sta.Run(() =>
    {
        var chosen = new List<Mode>();
        var one = ControlCenter.DisplayMenu(Mode.PcOnly, 1, chosen.Add).Items.Cast<MenuItem>().ToList();
        Assert.Equal(4, one.Count);
        Assert.Equal([true, false, false, false], one.Select(i => i.IsEnabled));
        Assert.Equal([true, false, false, false], one.Select(i => i.IsChecked));

        var two = ControlCenter.DisplayMenu(Mode.Extend, 2, chosen.Add).Items.Cast<MenuItem>().ToList();
        Assert.All(two, i => Assert.True(i.IsEnabled));
        Assert.Equal([false, false, true, false], two.Select(i => i.IsChecked));
        two[2].RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent)); // the current one: nothing to do
        two[3].RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal([Mode.SecondOnly], chosen);

        Assert.All(ControlCenter.DisplayMenu(null, 2, chosen.Add).Items.Cast<MenuItem>(), i => Assert.False(i.IsChecked));
    });

    [Fact]
    public void TheQuestionCountsDownAndGoesBackByItself() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var over = false;
        var (dialog, tick) = GlassDialog.BuildCountdown("Keep?", left => $"left {left}", 3, () => over, "Keep", "Go back");
        var closed = false;
        dialog.Closed += (_, _) => closed = true;
        var panel = (StackPanel)dialog.Content;
        var text = (TextBlock)panel.Children[0];
        var buttons = ((StackPanel)panel.Children[1]).Children.Cast<Button>().ToList();
        Assert.Equal("left 3", text.Text);
        Assert.True(buttons[1].IsDefault && buttons[1].IsCancel); // Enter and Esc both go back: an unseen screen is never kept by a key
        Assert.False(buttons[0].IsDefault);
        tick();
        Assert.Equal("left 2", text.Text);
        tick();
        Assert.False(closed);
        tick();
        Assert.True(closed);

        // For a screen reader: the limit is read with the button that has the focus, and said once more shortly before the end.
        var (heard, second) = GlassDialog.BuildCountdown("Keep?", left => $"left {left}", 15, () => over, "Keep", "Go back");
        var content = (StackPanel)heard.Content;
        var line = (TextBlock)content.Children[0];
        Assert.Equal("left 15", AutomationProperties.GetHelpText(((StackPanel)content.Children[1]).Children[1]));
        for (var i = 0; i < 9; i++) second();
        Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(line));
        second();
        Assert.Equal("left 5", line.Text);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(line));
        heard.Close();

        var (early, step) = GlassDialog.BuildCountdown("Keep?", left => $"left {left}", 15, () => over, "Keep", "Go back");
        var gone = false;
        early.Closed += (_, _) => gone = true;
        over = true; // the guard has already gone back
        step();
        Assert.True(gone);
    });
}
