using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace Dockhaven.Services;

/// <summary>
/// One closing line per run of the dock: why it ends, who asked and whether it starts again. A marker file stands while the dock
/// runs, so a run that could not say goodbye (killed, crashed without a report, power lost) is noticed at the next start.
/// Only the copy that owns the dock makes one: a second copy or a helper run must not write what reads like the dock closing.
/// </summary>
internal sealed class ExitLog(string folder, Action<string> write)
{
    private readonly string _marker = Path.Combine(folder, "running.marker");
    private bool _closed;

    internal void Started() => Marker(() =>
    {
        if (File.Exists(_marker))
            write($"The previous run ({File.ReadAllText(_marker).Trim()}) ended without a closing line: it was killed, crashed without a report, or the PC lost power.");
        Directory.CreateDirectory(folder);
        File.WriteAllText(_marker, $"started {DateTime.Now:yyyy-MM-dd HH:mm:ss}, process {Environment.ProcessId}");
    });

    /// <summary>A close that was refused: the log must show why the dock is still there.</summary>
    internal void StaysOpen(string why, string askedBy) =>
        write($"Dockhaven stays open: asked to close ({why}; by {askedBy}), but the Windows taskbar could not be restored.");

    /// <summary>Writes the closing line; only the first call counts.</summary>
    internal void Closing(string why, string askedBy, string restart)
    {
        if (_closed) return;
        _closed = true;
        write($"Dockhaven is closing: {why}. Asked by: {askedBy}. Restart: {restart}.");
        Marker(() => File.Delete(_marker));
    }

    private static void Marker(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trace.WriteLine(ex); }
    }
}

/// <summary>
/// WPF shuts the app down as soon as Windows asks whether the session may end (WM_QUERYENDSESSION), also when the shutdown or
/// sign-out is then cancelled, and it reports a Restart Manager close like a shutdown. It gets that question on a hidden window of
/// its own, so this subclasses that window (our process, our window): the answer is yes without WPF seeing it, and only
/// WM_ENDSESSION with TRUE ends the dock.
/// </summary>
internal sealed class SessionEndWatch : IDisposable
{
    private const int WmQueryEndSession = 0x0011, WmEndSession = 0x0016, WmNcDestroy = 0x0082;
    internal const long CloseApp = 0x1, Critical = 0x40000000, Logoff = 0x80000000;

    private readonly SubclassProc _proc;
    private readonly List<nint> _windows = [];
    private Action<long>? _ended;

    private SessionEndWatch(Action<long> ended)
    {
        _ended = ended;
        _proc = OnMessage;
    }

    /// <summary>
    /// Takes over the end of the session on this thread's WPF windows; at the start of the app that is the hidden one. Null when
    /// there is none to watch: WPF's own handling then stays.
    /// </summary>
    internal static SessionEndWatch? Attach(Action<long> ended)
    {
        var watch = new SessionEndWatch(ended);
        EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            var name = new StringBuilder(64);
            GetClassName(window, name, name.Capacity);
            if (name.ToString().StartsWith("HwndWrapper[", StringComparison.Ordinal) && SetWindowSubclass(window, watch._proc, 1, 0))
                watch._windows.Add(window);
            return true;
        }, 0);
        return watch._windows.Count > 0 ? watch : null;
    }

    internal static (string Why, string AskedBy) Describe(long? flags, ReasonSessionEnding reason)
    {
        if (flags is not { } set)
            return ($"the Windows session is ending (reported as {reason}; the session message itself was not seen)", "Windows");
        var (why, who) =
            (set & CloseApp) != 0 ? ("another program asked it to close (ENDSESSION_CLOSEAPP)", "Windows Restart Manager, usually for an installer or Windows servicing") :
            (set & Logoff) != 0 ? ("the user is signing out (ENDSESSION_LOGOFF)", "Windows") :
            ("Windows is shutting down or restarting", "Windows");
        return ((set & Critical) != 0 ? why + ", forced (ENDSESSION_CRITICAL)" : why, who);
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, nint id, nint data)
    {
        if (message == WmQueryEndSession) return 1;
        if (message == WmEndSession && wParam != 0)
        {
            var ended = _ended;
            _ended = null; // Windows tells every window: act once
            ended?.Invoke(lParam);
            return 0;
        }
        if (message == WmNcDestroy) RemoveWindowSubclass(window, _proc, 1);
        return DefSubclassProc(window, message, wParam, lParam);
    }

    public void Dispose()
    {
        foreach (var window in _windows) RemoveWindowSubclass(window, _proc, 1);
        _windows.Clear();
    }

    private delegate nint SubclassProc(nint window, int message, nint wParam, nint lParam, nint id, nint data);
    private delegate bool EnumProc(nint window, nint lParam);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint window, SubclassProc proc, nint id, nint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint window, SubclassProc proc, nint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, EnumProc proc, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int length);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}

/// <summary>
/// Restart Manager closes the dock for an installer and afterwards starts again only the programs that asked for it. Without this
/// the dock stays gone. Crashes, hangs and reboots are left as they were (RESTART_NO_CRASH, NO_HANG, NO_REBOOT).
/// </summary>
internal static class RestartRegistration
{
    internal static bool Register() => RegisterApplicationRestart("--restart", 1 | 2 | 8) == 0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterApplicationRestart(string command, int flags);
}
