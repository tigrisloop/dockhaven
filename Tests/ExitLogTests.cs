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
    public void TheWatchSeesTheCloseAppFlagOfARestartManagerRequest() => Sta.Run(() =>
    {
        using var watch = new SessionEndWatch();
        using var window = new HwndSource(new HwndSourceParameters("x14") { WindowStyle = 0 });
        Assert.Null(watch.Flags);

        SendMessage(window.Handle, 0x0011 /* WM_QUERYENDSESSION */, 0, 0x1 /* ENDSESSION_CLOSEAPP */);

        Assert.Equal(0x1, watch.Flags);
    });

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
