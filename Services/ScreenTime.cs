using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Dockhaven.Services.Notifications;

namespace Dockhaven.Services;

/// <summary>
/// Turns "what is in front now" into seconds per program. No Windows call and no clock of its own: every look hands it the app,
/// a tick count that also runs through sleep, the time of day and how long nobody has touched the PC.
/// How long comes from the ticks, so a changed clock adds nothing; the day comes from the clock.
/// </summary>
internal sealed class ScreenTimeCounter
{
    /// <summary>This long without a touch, and nothing keeping the screen on: nobody is using the PC.</summary>
    internal static readonly TimeSpan IdleAfter = TimeSpan.FromMinutes(5);
    /// <summary>A longer silence than this between two looks is a sleep (or a hang) and is not counted.</summary>
    internal static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(2);

    private long _at;

    /// <summary>The program whose time runs now; null while nothing is counted.</summary>
    internal string? Counting { get; private set; }

    internal void Observe(ScreenTimeStore store, string? app, long ticks, DateTime now, TimeSpan idle, Func<bool> displayKept, bool paused)
    {
        var elapsed = TimeSpan.FromMilliseconds(ticks - _at);
        var away = idle >= IdleAfter && !displayKept();
        // The time since the last look belongs to the program that was in front then.
        if (Counting is { } before && elapsed > TimeSpan.Zero && elapsed <= MaxGap)
        {
            var over = away ? idle - IdleAfter : TimeSpan.Zero; // the part after nobody was there any more
            if (over < elapsed) Add(store, before, now - over, elapsed - over);
        }
        Counting = paused || away ? null : app;
        _at = ticks;
    }

    private static void Add(ScreenTimeStore store, string app, DateTime end, TimeSpan length)
    {
        var start = end - length;
        if (start.Date < end.Date)
        {
            store.Add(app, DateOnly.FromDateTime(start), (end.Date - start).TotalSeconds);
            start = end.Date;
        }
        store.Add(app, DateOnly.FromDateTime(end), (end - start).TotalSeconds);
    }
}

/// <summary>What the host asks of the PC; tests hand in their own.</summary>
internal sealed record ScreenTimeSources(Func<Action, IDisposable?> Listen, Func<string?> Front, Func<long> Ticks, Func<DateTime> Now,
    Func<TimeSpan> Idle, Func<bool> DisplayKept, Func<bool> Paused, Func<bool> Quiet, Action<string, int> Remind);

/// <summary>
/// "Screen time" while it is on: it hears the window that comes to the front, and one slow timer looks again, because an idle
/// person and a reached limit cause no event. Off there is no listener, no timer and nothing is written. The timer rests while
/// the session is locked or the display is off. A reminder is a message only: no program is closed or minimized.
/// </summary>
internal sealed class ScreenTimeHost(ScreenTimeStore store, ScreenTimeSources sources) : IDisposable
{
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(30), SaveEvery = TimeSpan.FromMinutes(5);

    private ScreenTimeCounter? _counter; // null while off
    private IDisposable? _listener;
    private DispatcherTimer? _timer;
    private long _saved;

    internal bool Ticking => _timer?.IsEnabled == true;

    internal void Apply(bool on)
    {
        if (on == (_counter is not null)) return;
        if (on)
        {
            _counter = new();
            _saved = sources.Ticks();
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Look };
            _timer.Tick += (_, _) => Sample();
            _listener = sources.Listen(Sample);
            Sample();
            return;
        }
        Sample(remind: false); // switching off or leaving says nothing
        _listener?.Dispose();
        _timer?.Stop();
        Save();
        (_listener, _timer, _counter) = (null, null, null);
    }

    /// <summary>One look: on an event, on the timer, and before the figures are shown.</summary>
    internal void Sample() => Sample(remind: true);

    private void Sample(bool remind)
    {
        if (_counter is not { } counter) return;
        var paused = sources.Paused();
        var now = sources.Now();
        counter.Observe(store, paused ? null : sources.Front(), sources.Ticks(), now, sources.Idle(), sources.DisplayKept, paused);
        if (remind) Remind(counter, DateOnly.FromDateTime(now));
        if (paused)
        {
            _timer?.Stop();
            Save();
            return;
        }
        _timer?.Start();
        if (sources.Ticks() - _saved >= SaveEvery.TotalMilliseconds) Save();
    }

    internal void Save()
    {
        if (_counter is null) return;
        store.Save(DateOnly.FromDateTime(sources.Now()));
        _saved = sources.Ticks();
    }

    // Once a day for each program, and only while somebody is there. Quiet mode (also a full-screen app) holds it back.
    private void Remind(ScreenTimeCounter counter, DateOnly today)
    {
        if (counter.Counting is null) return;
        foreach (var (app, minutes) in store.Limits)
        {
            if (store.Seconds(app, today) < minutes * 60 || store.Reminded(app, today)) continue;
            if (sources.Quiet()) return;
            store.MarkReminded(app, today);
            Save(); // at once: a process that is stopped must not say it again
            sources.Remind(app, minutes);
            return; // one message at a time; the next look says the next one
        }
    }

    public void Dispose() => Apply(false);
}

/// <summary>The Windows side of screen time.</summary>
internal static class ScreenTime
{
    private static readonly Dictionary<string, string?> Descriptions = new(StringComparer.OrdinalIgnoreCase);

    internal static ScreenTimeHost ForWindows(ApplicationPreferences preferences) => new(ScreenTimeStore.Shared, new(
        Listen, Front, () => Environment.TickCount64, () => DateTime.Now, Idle,
        () => Watched(KeepAwake.Active && KeepAwake.KeepScreenOn, StandbyWindow.IsOpen, DisplayRequired),
        () => SessionPause.Paused,
        () => QuietMode.IsQuiet(preferences.Current.WidgetOptions, DateTime.Now, NotificationBanner.IsFullScreenAppInFront()),
        (app, minutes) => Dockhaven.Widgets.Ui.ShowHud("IconTimer", UiText.Format("ScreenTimeReminder", app, Duration(minutes * 60)))));

    /// <summary>A display request means somebody watches, unless it is Dockhaven's own: "keep the screen on", or Standby, which holds it for hours with nobody there.</summary>
    internal static bool Watched(bool keepScreenOn, bool standbyOpen, Func<bool?> displayRequired) =>
        !keepScreenOn && !standbyOpen && displayRequired() == true;

    internal static string Duration(double seconds)
    {
        var minutes = (int)(seconds / 60);
        return UiText.Format("HoursMinutes", minutes / 60, minutes % 60);
    }

    /// <summary>A program's own name, or its file's; never the frame that hosts Store apps, nor the lock screen.</summary>
    internal static string? NameOf(string? path, Func<string, string?> description)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var file = Path.GetFileNameWithoutExtension(path);
        if (file.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) || file.Equals("LockApp", StringComparison.OrdinalIgnoreCase)) return null;
        var name = description(path)?.Trim();
        if (string.IsNullOrEmpty(name)) name = file;
        return name.Length > ScreenTimeStore.MaxName ? name[..ScreenTimeStore.MaxName] : name;
    }

    /// <summary>
    /// Whether some program asks Windows to keep the screen on (a video, a presentation, a call). One cheap call for the whole PC:
    /// Windows does not say which program asks. Null when it does not answer.
    /// </summary>
    internal static bool? DisplayRequired() =>
        CallNtPowerInformation(16 /* SystemExecutionState */, 0, 0, out var state, sizeof(uint)) == 0
            ? (state & 2 /* ES_DISPLAY_REQUIRED */) != 0
            : null;

    private static IDisposable Listen(Action look)
    {
        var ui = Dispatcher.CurrentDispatcher;
        var hook = WindowEvents.Shared.Listen(WindowEvents.Foreground, WindowEvents.Foreground, _ => look(), ownProcess: true);
        void PauseChanged() => ui.BeginInvoke(look); // raised on another thread
        SessionPause.Changed += PauseChanged;
        return new Listening(() =>
        {
            hook?.Dispose();
            SessionPause.Changed -= PauseChanged;
        });
    }

    private sealed class Listening(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }

    private static string? Front()
    {
        var window = GetForegroundWindow();
        if (window == 0) return null;
        var kind = new StringBuilder(64);
        _ = GetClassName(window, kind, kind.Capacity);
        if (kind.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return null; // the desktop and the taskbar
        var path = NativeWindowTracker.ExecutablePathOf(window);
        if (string.Equals(Path.GetFileName(path), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            path = NativeWindowTracker.ResolveFrameHost(window, out _);
        return NameOf(path, Description);
    }

    private static string? Description(string path)
    {
        if (Descriptions.TryGetValue(path, out var known)) return known;
        try { known = FileVersionInfo.GetVersionInfo(path).FileDescription; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { known = null; }
        return Descriptions[path] = known;
    }

    private static TimeSpan Idle()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds((uint)Environment.TickCount - info.Time) : TimeSpan.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo { public uint Size; public uint Time; }

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder className, int maximumCount);
    [DllImport("powrprof.dll")] private static extern uint CallNtPowerInformation(int level, nint input, uint inputSize, out uint output, uint outputSize);
}
