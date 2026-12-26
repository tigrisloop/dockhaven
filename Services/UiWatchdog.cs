using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// What the window thread is working on. A fixed list on purpose: these words go into the log and into the public issue
/// draft, so no window title, file name, address or typed text can ever be one. Start is not noted any more (the watchdog
/// begins after it); the name stays so that older log lines still read.
/// </summary>
internal enum UiWork
{
    Unnoted, Start, Docks, Options, Settings, DockItems, StartMenu, Search, Launch, WindowPreview, Theme, Wallpaper, MemoryTrim, Exit,
}

/// <summary>
/// Notes when the window thread runs nothing for a second. A background thread asks it for a tiny piece of work every
/// 250 ms: the one place that polls, as a hung thread cannot send an event. No check runs while the session is locked or
/// the display is off.
/// </summary>
internal sealed partial class UiWatchdog
{
    internal const int CheckMs = 250, HangMs = 1000;
    private const int LinesPerHour = 10, Hour = 3_600_000;

    private static volatile UiWork _doing;
    /// <summary>A full-screen app is in front (the full dock's tracker says so).</summary>
    internal static volatile bool FullScreen;

    internal static UiWork Current => _doing;

    /// <summary>Notes the work for as long as the result is in scope. Window thread only, and never across an await.</summary>
    internal static Scope Doing(UiWork work)
    {
        var before = _doing;
        _doing = work;
        return new(before);
    }

    /// <summary>Whether this is the window thread. A test hands in its own answer: the test application's thread is gone.</summary>
    internal static Func<bool> OnWindowThread = () => System.Windows.Application.Current?.Dispatcher.CheckAccess() == true;

    /// <summary><see cref="Doing"/> for a shared helper that a worker thread could call as well: there it notes nothing.</summary>
    internal static Scope? DoingHere(UiWork work) => OnWindowThread() ? Doing(work) : null;

    internal readonly struct Scope(UiWork before) : IDisposable
    {
        public void Dispose() => _doing = before;
    }

    private readonly Action<Action> _ask;
    private readonly Func<long> _clock;
    private readonly Func<bool> _away;
    private readonly Action<string> _write;
    private readonly Action _answer;
    private readonly ManualResetEventSlim _awake = new(true);
    private volatile bool _waiting;
    private bool _noted;
    private long _since, _checked, _hour;
    private int _lines;

    internal UiWatchdog(Action<Action> ask, Func<long> clock, Func<bool> away, Action<string> write)
    {
        (_ask, _clock, _away, _write) = (ask, clock, away, write);
        _answer = () => _waiting = false;
    }

    internal static void Start(Dispatcher dispatcher, Action<string>? write = null)
    {
        var watchdog = new UiWatchdog(
            // Input priority: the question is whether clicks and keys still get their turn.
            answer => dispatcher.BeginInvoke(DispatcherPriority.Input, answer),
            () => Environment.TickCount64,
            () => FullScreen || Debugger.IsAttached,
            write ?? AppLog.Write);
        void Follow()
        {
            if (SessionPause.Paused) watchdog._awake.Reset();
            else watchdog._awake.Set();
        }
        SessionPause.Changed += Follow;
        Follow();
        var thread = new Thread(() =>
        {
            while (!dispatcher.HasShutdownStarted)
            {
                Thread.Sleep(CheckMs);
                watchdog._awake.Wait(); // locked or dark: the thread sleeps here and nothing wakes it
                if (!dispatcher.HasShutdownStarted) watchdog.Check();
            }
        }) { IsBackground = true, Name = "Dockhaven UI watchdog" };
        // The first check waits until the window thread is idle: a slow start is not a hang, and it cannot answer before then.
        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => thread.Start());
    }

    internal void Check()
    {
        var now = _clock();
        var slept = now - _checked > HangMs; // the PC slept, or this thread was held: nobody watched
        _checked = now;
        if (_away())
        {
            _since = 0;
        }
        else if (!_waiting)
        {
            (_waiting, _noted, _since) = (true, false, now);
            _ask(_answer);
        }
        else if (slept || _since == 0)
        {
            _since = now; // the time nobody watched does not count
        }
        else if (!_noted && now - _since >= HangMs)
        {
            _noted = true;
            if (now - _hour >= Hour) (_hour, _lines) = (now, 0);
            if (_lines++ < LinesPerHour) _write(Line(Current));
        }
    }

    internal static string Line(UiWork work) => $"UI hang: the window thread ran nothing for 1 s while: {work}";

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2}) \S+ UI hang: the window thread ran nothing for 1 s while: ([A-Za-z]+)$")]
    private static partial Regex Logged();

    /// <summary>
    /// The last hang in the log, as "work, date". A hang at the start or the exit is named only when the log holds no
    /// other. Nothing else of the log comes out: this goes into a public draft.
    /// </summary>
    internal static string? LastHang(string log)
    {
        Match? any = null, work = null;
        foreach (var path in new[] { log + ".old", log }) // oldest first
        {
            try
            {
                if (!File.Exists(path)) continue;
                foreach (var match in File.ReadLines(path).Select(line => Logged().Match(line)))
                {
                    if (!match.Success || !Enum.GetNames<UiWork>().Contains(match.Groups[2].Value)) continue;
                    any = match;
                    if (match.Groups[2].Value is not (nameof(UiWork.Start) or nameof(UiWork.Exit))) work = match;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return (work ?? any) is { } last ? $"{last.Groups[2].Value}, {last.Groups[1].Value}" : null;
    }
}
