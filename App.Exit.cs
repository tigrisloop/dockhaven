using System.Windows;
using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    /// <summary>Set only in the copy that runs the dock: everything else ends without a closing line.</summary>
    internal ExitLog? Exits { get; set; }
    private SessionEndWatch? _sessionEnd;
    private bool _restartsAfterInstaller;
    private (string Why, string AskedBy, string Restart)? _closeCause;

    private void StartExitRecord()
    {
        Exits = new(DataDirectory, AppLog.Write);
        Exits.Started();
        _sessionEnd = new();
        _restartsAfterInstaller = RestartRegistration.Register();
    }

    internal void ExitFromMenu() => ExitDock("Exit was chosen in the dock menu", "the user");

    /// <summary>Records why, then shuts down; the line is written by <see cref="OnExit"/>.</summary>
    private void ShutDownFor(string why, string askedBy, string restart)
    {
        _closeCause = (why, askedBy, restart);
        Shutdown();
    }

    /// <summary>Written at once, not in OnExit: after a session end Windows may stop the process before OnExit runs.</summary>
    internal void LogSessionEnd(ReasonSessionEnding reason)
    {
        var flags = _sessionEnd?.Flags;
        var (why, askedBy) = SessionEndWatch.Describe(flags, reason);
        var restart = _restartsAfterInstaller && (flags & SessionEndWatch.CloseApp) > 0
            ? "yes, if that program asks Windows to start Dockhaven again" : "no";
        Exits?.Closing(why, askedBy, restart);
    }

    internal void LogExit(int exitCode)
    {
        var (why, askedBy, restart) = _closeCause ?? ("no reason was recorded", "unknown", "no");
        Exits?.Closing($"{why} (exit code {exitCode})", askedBy, restart);
    }
}
