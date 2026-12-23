using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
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
/// WPF reports a Restart Manager close (an installer asking apps to close) and a Windows shutdown alike, and then shuts the app down.
/// Only the lParam of WM_QUERYENDSESSION tells them apart, and WPF gets that message on a hidden window of its own: a hook on our
/// own UI thread (no other process) reads it first.
/// </summary>
internal sealed class SessionEndWatch : IDisposable
{
    private const int WhCallWndProc = 4;
    private const int WmQueryEndSession = 0x0011;
    internal const long CloseApp = 0x1, Critical = 0x40000000, Logoff = 0x80000000;

    private readonly HookProc _proc;
    private nint _hook;

    /// <summary>The lParam of the last WM_QUERYENDSESSION sent to a window of this thread.</summary>
    internal long? Flags { get; private set; }

    internal SessionEndWatch()
    {
        _proc = OnMessage;
        _hook = SetWindowsHookEx(WhCallWndProc, _proc, 0, GetCurrentThreadId());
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

    private nint OnMessage(int code, nint wParam, nint lParam)
    {
        // CWPSTRUCT: lParam, wParam, message, window.
        if (code >= 0 && Marshal.ReadInt32(lParam, IntPtr.Size * 2) == WmQueryEndSession) Flags = Marshal.ReadIntPtr(lParam);
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hook != 0) UnhookWindowsHookEx(_hook);
        _hook = 0;
    }

    private delegate nint HookProc(int code, nint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")] private static extern nint SetWindowsHookEx(int hook, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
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
