using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Every way the dock ends says why, and an end that could not say so is noticed at the next start.</summary>
[Collection("UiText")]
public class ExitLogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dh-exit-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _lines = [];

    private ExitLog Log() => new(_folder, _lines.Add);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void ACleanRunLeavesNothingToReport()
    {
        var first = Log();
        first.Started();
        first.Closing("the Exit menu", "the user", "no");
        Log().Started();

        var line = Assert.Single(_lines);
        Assert.Equal("Dockhaven is closing: the Exit menu. Asked by: the user. Restart: no.", line);
    }

    [Fact]
    public void ARunThatNeverSaidGoodbyeIsReportedAtTheNextStart()
    {
        Log().Started(); // killed here
        Log().Started();

        Assert.Contains("ended without a closing line", Assert.Single(_lines));
        Assert.Contains($"process {Environment.ProcessId}", _lines[0]);
    }

    [Fact]
    public void ADamagedMarkerIsStillReported()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "running.marker"), "");

        Log().Started();

        Assert.Contains("ended without a closing line", Assert.Single(_lines));
    }

    [Fact]
    public void OnlyTheFirstClosingLineIsWritten()
    {
        var log = Log();
        log.Started();
        log.Closing("Windows is shutting down", "Windows", "no");
        log.Closing("something else", "someone", "no");

        Assert.Contains("Windows is shutting down", Assert.Single(_lines));
    }

    [Theory]
    [InlineData(0x1L, ReasonSessionEnding.Shutdown, "ENDSESSION_CLOSEAPP", "Restart Manager")]
    [InlineData(0x0L, ReasonSessionEnding.Shutdown, "shutting down or restarting", "Windows")]
    [InlineData(0x80000000L, ReasonSessionEnding.Logoff, "signing out", "Windows")]
    [InlineData(unchecked((long)0xFFFFFFFF80000000), ReasonSessionEnding.Logoff, "signing out", "Windows")]
    [InlineData(0x40000000L, ReasonSessionEnding.Shutdown, "ENDSESSION_CRITICAL", "Windows")]
    public void SessionEndSaysWhichKindItIs(long flags, ReasonSessionEnding reason, string why, string who)
    {
        var (actualWhy, actualWho) = SessionEndWatch.Describe(flags, reason);

        Assert.Contains(why, actualWhy);
        Assert.Contains(who, actualWho);
    }

    [Fact]
    public void SessionEndWithoutTheMessageSaysSo() =>
        Assert.Contains("not seen", SessionEndWatch.Describe(null, ReasonSessionEnding.Shutdown).Why);

    [Fact]
    public void ACancelledShutdownLeavesTheDockRunning() => Sta.Run(() =>
    {
        var log = Log();
        log.Started();
        var asked = 0;
        using var window = SessionWindow(() => asked++); // where WPF would hear the question and shut the app down
        using var watch = SessionEndWatch.Attach(_ => log.Closing("the session ended", "Windows", "no"));
        Assert.NotNull(watch);

        var answer = SendMessage(window.Handle, QueryEndSession, 0, 0);
        SendMessage(window.Handle, EndSession, 0 /* cancelled */, 0);

        Assert.Equal(1, answer); // Windows may go on: the dock never holds a shutdown up
        Assert.Equal(0, asked);
        Assert.Empty(_lines);
    });

    [Fact]
    public void ASessionThatReallyEndsIsActedOnOnceWithItsFlags() => Sta.Run(() =>
    {
        var ended = new List<long>();
        using var first = SessionWindow(() => { });
        using var second = SessionWindow(() => { });
        using var watch = SessionEndWatch.Attach(ended.Add);

        // Windows tells every top-level window, one after the other.
        SendMessage(first.Handle, EndSession, 1, 0x1 /* ENDSESSION_CLOSEAPP */);
        SendMessage(second.Handle, EndSession, 1, 0x1);

        Assert.Equal(0x1, Assert.Single(ended));
    });

    [Fact]
    public void WithoutAWindowToWatchTheAppKeepsItsOwnPath() => Sta.Run(() => Assert.Null(SessionEndWatch.Attach(_ => { })));

    [Fact]
    public void ARefusedCloseSaysTheDockStaysAndLeavesTheClosingLineForLater()
    {
        var log = Log();
        log.Started();
        log.StaysOpen("installing update 9.9.9", "the automatic update");
        log.Closing("Exit was chosen in the dock menu", "the user", "no");

        Assert.Equal("Dockhaven stays open: asked to close (installing update 9.9.9; by the automatic update), " +
            "but the Windows taskbar could not be restored.", _lines[0]);
        Assert.StartsWith("Dockhaven is closing", _lines[1]);
    }

    private const int QueryEndSession = 0x0011, EndSession = 0x0016;

    private static HwndSource SessionWindow(Action asked)
    {
        var window = new HwndSource(new HwndSourceParameters("x14") { WindowStyle = 0 });
        window.AddHook((nint _, int message, nint _, nint _, ref bool _) =>
        {
            if (message == QueryEndSession) asked();
            return 0;
        });
        return window;
    }

    [Fact]
    public void TheDockAsksWindowsToStartItAgainAfterAnInstallerClosedIt()
    {
        try
        {
            Assert.True(RestartRegistration.Register());

            var command = new StringBuilder(1024);
            var size = (uint)command.Capacity;
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            Assert.Equal(0, GetApplicationRestartSettings(me.Handle, command, ref size, out var flags));
            Assert.Equal("--restart", command.ToString());
            // Crashes, hangs and reboots are left as they are: only a Restart Manager close brings the dock back.
            Assert.Equal(1u | 2u | 8u, flags);
        }
        finally { UnregisterApplicationRestart(); }
    }

    [Fact]
    public void EachDockLayoutIsLoggedOnceAndTheLineStops()
    {
        var notes = new FitNotes();

        Assert.True(notes.Worth("a"));
        Assert.True(notes.Worth("b"));
        Assert.False(notes.Worth("a")); // flipping between two layouts must not flood the log
        Assert.False(notes.Worth("b"));
        Assert.Equal(FitNotes.Limit - 2, Enumerable.Range(0, 1000).Count(n => notes.Worth("c" + n)));
    }

    [Fact]
    public void TheAppWritesOneLineForASessionEndAndNothingFromASecondCopyOrHelperRun() => Sta.Run(() =>
    {
        var app = TestApplication.Ensure();
        var previous = app.Exits;
        try
        {
            app.Exits = null; // a second copy or a helper run never gets an exit log
            app.LogSessionEnd(ReasonSessionEnding.Shutdown);
            app.LogExit(0);
            Assert.Empty(_lines);

            app.Exits = Log();
            app.Exits.Started();
            app.LogSessionEnd(ReasonSessionEnding.Logoff);
            app.LogExit(0); // WPF shuts down right after a session end: still one line
            Assert.Contains("session is ending", Assert.Single(_lines));
        }
        finally { app.Exits = previous; }
    });

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationRestartSettings(nint process, StringBuilder command, ref uint size, out uint flags);

    [DllImport("kernel32.dll")]
    private static extern int UnregisterApplicationRestart();
}
