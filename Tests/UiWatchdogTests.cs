using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Dockhaven.Services;
using Xunit.Abstractions;

namespace Dockhaven.Tests;

/// <summary>These tests turn the display "off" for the test process and time a real thread, so they run alone.</summary>
[CollectionDefinition("UiWatchdog", DisableParallelization = true)]
public class UiWatchdogCollection;

[Collection("UiWatchdog")]
public class UiWatchdogTests(ITestOutputHelper output)
{
    /// <summary>A watchdog with a hand-turned clock and a window thread that answers only when the test says so.</summary>
    private sealed class Bench
    {
        internal long Now = 1_000_000;
        internal bool Away;
        internal bool Answers;
        internal Action? Asked;
        internal int Asks;
        internal readonly List<string> Lines = [];
        internal readonly UiWatchdog Watchdog;

        internal Bench() => Watchdog = new(
            answer => { Asks++; if (Answers) answer(); else Asked = answer; },
            () => Now, () => Away, Lines.Add);

        /// <summary>One check every 250 ms, as long as asked.</summary>
        internal void Run(int milliseconds)
        {
            for (var passed = 0; passed < milliseconds; passed += UiWatchdog.CheckMs)
            {
                Now += UiWatchdog.CheckMs;
                Watchdog.Check();
            }
        }
    }

    [Fact]
    public void A_hang_is_noted_once_with_what_the_window_thread_was_doing()
    {
        var bench = new Bench();
        using var doing = UiWatchdog.Doing(UiWork.Settings);
        bench.Run(1000); // the first check asks; three more wait
        Assert.Empty(bench.Lines);
        bench.Run(250);
        Assert.Contains("Settings", Assert.Single(bench.Lines));
        bench.Run(60_000);
        Assert.Single(bench.Lines);
        Assert.Equal(1, bench.Asks); // nothing piles up behind a thread that does not answer

        bench.Asked!();
        bench.Run(2000); // a new hang
        Assert.Equal(2, bench.Lines.Count);
    }

    [Fact]
    public void A_window_thread_that_answers_writes_nothing()
    {
        var bench = new Bench { Answers = true };
        bench.Run(60_000);
        Assert.Empty(bench.Lines);
        Assert.Equal(240, bench.Asks);
    }

    [Fact]
    public void The_gap_after_sleep_is_not_a_hang()
    {
        var bench = new Bench();
        bench.Run(500);
        bench.Now += 3_600_000; // asleep: neither thread ran
        bench.Run(1000);
        Assert.Empty(bench.Lines);
        bench.Run(250); // but a thread that still does not answer a second after waking is hung
        Assert.Single(bench.Lines);
    }

    [Fact]
    public void Time_away_does_not_count_and_nothing_is_asked_meanwhile()
    {
        var bench = new Bench { Away = true };
        bench.Run(10_000);
        Assert.Equal(0, bench.Asks);
        bench.Away = false;
        bench.Run(500);
        bench.Away = true; // locked, or a debugger came, while a question was open
        bench.Run(60_000);
        bench.Away = false;
        bench.Run(1000);
        Assert.Empty(bench.Lines);
        bench.Run(250);
        Assert.Single(bench.Lines);
    }

    [Fact]
    public void A_stall_that_keeps_coming_back_does_not_flood_the_log()
    {
        var bench = new Bench();
        for (var i = 0; i < 100; i++)
        {
            bench.Run(1500);
            bench.Asked!();
        }
        Assert.Equal(10, bench.Lines.Count);
        bench.Now += 3_600_000;
        bench.Run(1500);
        Assert.Equal(11, bench.Lines.Count);
    }

    [Fact]
    public void The_label_of_the_work_around_comes_back()
    {
        using (UiWatchdog.Doing(UiWork.Start))
        {
            using (UiWatchdog.Doing(UiWork.Docks)) Assert.Equal(UiWork.Docks, UiWatchdog.Current);
            Assert.Equal(UiWork.Start, UiWatchdog.Current);
        }
        Assert.Equal(UiWork.Unnoted, UiWatchdog.Current);
    }

    [Fact]
    public void Only_the_date_and_a_known_word_of_the_log_reach_the_issue_draft()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var log = Path.Combine(folder, "app.log");
        try
        {
            Assert.Null(UiWatchdog.LastHang(log));
            File.WriteAllLines(log + ".old", ["2026-01-02 10:00:00 " + UiWatchdog.Line(UiWork.Search)]);
            Assert.Equal("Search, 2026-01-02", UiWatchdog.LastHang(log));
            File.WriteAllLines(log,
            [
                "2026-02-03 11:00:00 " + UiWatchdog.Line(UiWork.Docks),
                "2026-02-04 12:00:00 " + UiWatchdog.Line(UiWork.Launch),
                @"2026-02-05 13:00:00 Unhandled error: C:\Users\someone\secret.txt",
                @"2026-02-06 13:00:00 UI hang: the window thread ran nothing for 1 s while: C:\Users\someone",
                "2026-02-07 13:00:00 UI hang: the window thread ran nothing for 1 s while: Secret",
                "2026-02-08 13:00:00 UI hang: the window thread ran nothing for 1 s while: 3",
            ]);
            Assert.Equal("Launch, 2026-02-04", UiWatchdog.LastHang(log));

            var draft = DiagnosticReport.DraftBody(null, UiWatchdog.LastHang(log));
            Assert.Contains("Last UI hang: Launch, 2026-02-04", draft);
            Assert.DoesNotContain("someone", draft);
            Assert.DoesNotContain("hang", DiagnosticReport.DraftBody(null));
        }
        finally
        {
            File.Delete(log);
            File.Delete(log + ".old");
            Directory.Delete(folder);
        }
    }

    /// <summary>A window thread of the test's own, with its dispatcher.</summary>
    private static (Thread Thread, Dispatcher Dispatcher) WindowThread()
    {
        Dispatcher dispatcher = null!;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return (thread, dispatcher);
    }

    [Fact]
    public void A_busy_window_thread_is_noted_and_a_modal_loop_is_not()
    {
        var (thread, dispatcher) = WindowThread();
        var lines = new List<string>();
        UiWatchdog.Start(dispatcher, line => { lock (lines) lines.Add(line); });
        Thread.Sleep(600);

        // What a message box does: the thread stays inside one piece of work and pumps messages of its own.
        dispatcher.Invoke(() =>
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        });
        lock (lines) Assert.Empty(lines);

        dispatcher.Invoke(() =>
        {
            using var doing = UiWatchdog.Doing(UiWork.Search);
            Thread.Sleep(2500);
        });
        lock (lines) Assert.Contains("Search", Assert.Single(lines));

        dispatcher.InvokeShutdown();
        thread.Join();
    }

    [Fact]
    public void Nothing_is_checked_while_the_display_is_off()
    {
        var (thread, dispatcher) = WindowThread();
        var posted = 0;
        dispatcher.Hooks.OperationPosted += (_, _) => Interlocked.Increment(ref posted);
        UiWatchdog.Start(dispatcher, _ => { });
        try
        {
            Display(on: false);
            Thread.Sleep(400); // a check that was under way has ended
            var before = Volatile.Read(ref posted);
            Thread.Sleep(1000);
            Assert.Equal(before, Volatile.Read(ref posted));

            Display(on: true);
            Thread.Sleep(1000);
            Assert.True(Volatile.Read(ref posted) > before, "the checks did not start again");
        }
        finally
        {
            Display(on: true);
            dispatcher.InvokeShutdown();
            thread.Join();
        }
    }

    /// <summary>Hands SessionPause the message Windows sends when the display changes. Nothing on the PC changes.</summary>
    private static void Display(bool on)
    {
        var data = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.WriteInt32(data, 20, on ? 1 : 0);
            typeof(SessionPause).GetMethod("Hook", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [nint.Zero, 0x0218, (nint)0x8013, data, false]);
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    [Fact]
    public void One_check_is_very_little_work()
    {
        const int checks = 20_000;
        var (thread, dispatcher) = WindowThread();
        long now = 0;
        var watchdog = new UiWatchdog(answer => dispatcher.BeginInvoke(DispatcherPriority.Input, answer), () => now, () => false, _ => { });
        void Once()
        {
            now += UiWatchdog.CheckMs;
            watchdog.Check();
            dispatcher.Invoke(static () => { }, DispatcherPriority.Background); // the window thread has answered
        }
        for (var i = 0; i < 1000; i++) Once();

        var bytes = 0L;
        var onThisThread = new Stopwatch();
        for (var i = 0; i < checks; i++)
        {
            now += UiWatchdog.CheckMs;
            var had = GC.GetAllocatedBytesForCurrentThread();
            onThisThread.Start();
            watchdog.Check();
            onThisThread.Stop();
            bytes += GC.GetAllocatedBytesForCurrentThread() - had;
            dispatcher.Invoke(static () => { }, DispatcherPriority.Background);
        }
        var round = Stopwatch.StartNew();
        for (var i = 0; i < checks; i++) Once();
        round.Stop();

        dispatcher.InvokeShutdown();
        thread.Join();

        var microseconds = onThisThread.Elapsed.TotalMicroseconds / checks;
        var roundTrip = round.Elapsed.TotalMicroseconds / checks;
        output.WriteLine($"one check: {microseconds:0.0} us and {bytes / checks} bytes on the watchdog thread; {roundTrip:0.0} us until the window thread answered");
        Assert.True(microseconds < 200, $"{microseconds} us per check");
        Assert.True(bytes / checks < 1024, $"{bytes / checks} bytes per check");
    }
}
