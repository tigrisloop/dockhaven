using System.Diagnostics;
using System.Windows;
using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    /// <summary>Set only in the copy that runs the dock: everything else ends without a closing line.</summary>
    internal ExitLog? Exits { get; set; }
    private SessionEndWatch? _sessionEnd;
    private bool _restartsAfterInstaller;
    private bool _sessionOver;
    /// <summary>Set on WPF's own path at a session end (see <see cref="OnSessionEnding"/>), which does not end the process itself.</summary>
    private bool _sessionAsked;
    private (string Why, string AskedBy, string Restart)? _closeCause;

    private void StartExitRecord()
    {
        Exits = new(DataDirectory, AppLog.Write);
        Exits.Started();
        _sessionEnd = SessionEndWatch.Attach(EndSession);
        if (_sessionEnd is null) AppLog.Write("The end of the Windows session cannot be watched: a cancelled shutdown will close Dockhaven.");
        _restartsAfterInstaller = RestartRegistration.Register();
    }

    internal void ExitFromMenu() => ExitDock("Exit was chosen in the dock menu", "the user");

    /// <summary>Records why, then shuts down; the line is written by <see cref="OnExit"/>.</summary>
    private void ShutDownFor(string why, string askedBy, string restart)
    {
        _closeCause = (why, askedBy, restart);
        Shutdown();
    }

    /// <summary>
    /// The session really ends (WM_ENDSESSION): a shutdown, a sign-out, or an installer that goes on to replace us. Windows may stop
    /// the process as soon as this returns, so the line and the taskbar cannot wait for the shutdown that follows.
    /// </summary>
    private void EndSession(long flags)
    {
        using var busy = UiWatchdog.Doing(UiWork.Exit);
        _exiting = _sessionOver = true;
        LogSessionEnd((flags & SessionEndWatch.Logoff) != 0 ? ReasonSessionEnding.Logoff : ReasonSessionEnding.Shutdown, flags);
        _screenTime?.Save(); // a small file, written before anything that can take long
        try
        {
            _featureDock?.RestoreWindowsTaskbar();
            SleepTimer.Shared.Dispose(); // a player caught fading gets its volume back
            VoiceRecorder.SaveBeforeExit(VoiceRecorder.SessionEndLimit, () => // a memo can take seconds: it is written beside these
            {
                DisplayMode.GoBackNow(); // an unanswered display change, before its guard is ended with the session
                MediaOutput.CancelAll(TimeSpan.FromSeconds(2)); // Windows may stop the process before OnExit
                _reveal?.PutBackNow(); // windows a wallpaper click has put aside
                _mouseTools?.Dispose(); // the pointer back, also when an installer replaces the dock
            });
            _featureDock?.Close();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { AppLog.Write("The dock did not close cleanly: " + ex); }
        Shutdown();
    }

    /// <summary>
    /// Last step of OnExit. An open message box without an owner keeps the process up after its windows and dispatcher are gone,
    /// and an installer waits for it. So a run that ended with the session ends the process itself.
    /// </summary>
    private void LeaveAfterSessionEnd()
    {
        if (!_sessionOver) return;
        TaskbarReplacementSession.RestoreAfterCrash(); // does nothing unless the taskbar could not be restored above
        Process.GetCurrentProcess().Kill();
    }

    /// <summary>Written at once, not in OnExit: after a session end Windows may stop the process before OnExit runs.</summary>
    internal void LogSessionEnd(ReasonSessionEnding reason, long? flags = null)
    {
        var (why, askedBy) = SessionEndWatch.Describe(flags, reason);
        var restart = _restartsAfterInstaller && (flags & SessionEndWatch.CloseApp) > 0
            ? "yes, if that program asks Windows to start Dockhaven again" : "no";
        Exits?.Closing(why, askedBy, restart);
    }

    internal void LogExit(int exitCode)
    {
        BatteryReport.EndReading(); // a battery report holds serial numbers: it must not stay in the temporary folder
        var (why, askedBy, restart) = _closeCause ?? ("no reason was recorded", "unknown", "no");
        Exits?.Closing($"{why} (exit code {exitCode})", askedBy, restart);
    }
}
