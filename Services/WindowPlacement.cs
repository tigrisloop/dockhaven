using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;

namespace Dockhaven.Services;

internal sealed partial class WindowPlacement(App app, WindowMover? mover = null, Display[]? displays = null,
    Action<nint, Display, bool>? applyRule = null, WindowOpacity? looks = null,
    Func<TimeSpan, Action, IDisposable>? later = null) : IDisposable
{
    private readonly Dictionary<nint, (string Display, Int32Rect Area, uint Pid)> _positions = [];
    private readonly Dictionary<nint, (string Display, Int32Rect Area, uint Pid)> _disconnected = [];
    private readonly HashSet<nint> _seen = [];
    /// <summary>The windows put in the saved place of a rule, and the rule's name.</summary>
    private readonly Dictionary<nint, string> _atStartPlace = [];
    /// <summary>New windows that could not be moved to their saved place yet (not answering), with the tries left.</summary>
    private readonly Dictionary<nint, (string Key, int Tries)> _waiting = [];
    /// <summary>Moves that have not arrived: looked at once more, then noted.</summary>
    private readonly Dictionary<nint, (string Key, Int32Rect Place)> _expected = [];
    private IDisposable? _look;
    private const int PlaceTries = 4;
    private WindowMover Mover => mover ?? WindowMover.Shared;
    private WindowOpacity Looks => looks ?? WindowOpacity.Shared;
    private Display[] _displays = displays ?? [];
    private IDisposable? _moved;

    internal void Initialize()
    {
        Looks.PutBackAll(); // what a run that ended without doing so left on other programs' windows
        Start(Displays.Read(), app.Tracker.Snapshot, OpenNow());
        _moved = WindowEvents.Shared.Listen(WindowEvents.MoveSizeEnd, WindowEvents.MoveSizeEnd, moved =>
        {
            Remember(moved.Window);
            _memory?.PersonMoved(moved.Window);
            _waiting.Remove(moved.Window); // where the person puts it, it stays
            _expected.Remove(moved.Window);
            RestoreStoppedTiling();
        });
        if (app.Smoke) return; // the self-test places windows where it likes
        app.FeaturePreferences.Changed += (_, _) => SyncSetups();
        SyncSetups();
    }

    /// <summary>
    /// The windows that are open when the dock starts get the look of their rules and keep their place: a rule places only the
    /// windows that open while Dockhaven runs, so that a restart moves nothing. <paramref name="elsewhere"/> are the open ones
    /// the list does not have (another virtual desktop).
    /// </summary>
    internal void Start(Display[] read, IReadOnlyList<TrackedWindow> open, IEnumerable<nint>? elsewhere = null)
    {
        _displays = read;
        foreach (var window in open.Select(w => w.Handle).Concat(elsewhere ?? []))
        {
            Mover.FirstTime(window, "app-rule");
            Mover.FirstTime(window, "app-position");
        }
        TrackWindows(open);
    }

    /// <summary>Every window that shows, also one on another virtual desktop.</summary>
    private static List<nint> OpenNow()
    {
        var windows = new List<nint>();
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window)) windows.Add(window);
            return true;
        }, 0);
        return windows;
    }

    internal void TrackWindows(IReadOnlyList<TrackedWindow> windows)
    {
        if (_displays.Length == 0) return; // not started: what is open now gets its rules at the start
        RestoreStoppedTiling();
        var current = windows.Select(w => w.Handle).ToHashSet();
        foreach (var handle in _seen.Except(current).ToArray())
        {
            _seen.Remove(handle);
            _positions.Remove(handle);
            _disconnected.Remove(handle);
            _waiting.Remove(handle);
            _expected.Remove(handle);
            _memory?.Forget(handle);
        }
        TryWaiting(current.Contains);
        foreach (var window in windows.Where(window => _seen.Add(window.Handle)))
        {
            var key = AppRules.FindKey(app.Prefs.WindowRules, window);
            var rule = key is null ? null : app.Prefs.WindowRules[key];
            if (rule is { Position: { } saved, Maximize: false }) PutInPlace(window.Handle, key!, rule.Display, saved, PlaceTries);
            else if (rule is { Display.Length: > 0 })
            {
                var target = _displays.FirstOrDefault(d => d.Key == rule.Display);
                // Once per window: one that was away on another virtual desktop stays where the person has put it since. A rule
                // whose display is missing, or whose window is minimized (nothing is applied to it), is not used up.
                if (target.Handle != 0 && !IsIconic(window.Handle) && Mover.FirstTime(window.Handle, "app-rule"))
                    (applyRule ?? ApplyRule)(window.Handle, target, rule.Maximize);
            }
            Remember(window.Handle);
            _memory?.Touched(); // a new window
        }
        TakeBackClearedPlaces(current.Contains);
        Looks.Sync(app.Prefs.WindowRules, windows);
    }

    /// <summary>
    /// A new window goes to the saved place of its rule: on the rule's display, else (none named, or that one away) on the one it
    /// opened on. One that cannot be moved now keeps its turn for <paramref name="tries"/> tries: a short look, then the next
    /// changes of the window list.
    /// </summary>
    private void PutInPlace(nint window, string key, string display, AppWindowPosition saved, int tries)
    {
        var monitor = Displays.MonitorFromWindow(window, 2);
        var target = _displays.FirstOrDefault(d => d.Key == display);
        if (target.Handle == 0) target = _displays.FirstOrDefault(d => d.Handle == monitor);
        if (target.Handle == 0) target = _displays[0];
        if (IsIconic(window) || !Mover.FirstTime(window, "app-position")) return;
        var place = saved.On(target.Work);
        var result = Mover.Move(window, place, MoveSource.StartPosition);
        if (result == MoveResult.Skipped)
        {
            if (tries > 1)
            {
                Mover.NotYet(window, "app-position");
                _waiting[window] = (key, tries - 1);
                if (tries == PlaceTries) LookLater();
            }
            else if (Looks.Refusal(key) is null) Looks.Note(key, LookRefusal.Place);
            return;
        }
        if (result == MoveResult.Outranked) return; // the person, or a feature above this one, has it
        _atStartPlace[window] = key;
        if (result == MoveResult.Failed)
        {
            _expected[window] = (key, place); // the program may still be at it
            LookLater();
        }
        else if (Looks.Refusal(key) == LookRefusal.Place) Looks.Note(key, null);
    }

    /// <summary>One look, a while after the last window that asked for it.</summary>
    private void LookLater()
    {
        _look?.Dispose();
        _look = (later ?? WindowSlideBack.OnceAfter)(TimeSpan.FromSeconds(1), () =>
        {
            _look = null;
            // Before the retries: a move that one of them makes is looked at by the look it asks for, not by this one.
            foreach (var (window, (key, place)) in _expected.ToArray())
            {
                _expected.Remove(window);
                if (app.Prefs.WindowRules.GetValueOrDefault(key)?.Position is not null && !Mover.IsAt(window, place))
                    Looks.Note(key, LookRefusal.Place);
            }
            TryWaiting(_ => true);
        });
    }

    private void TryWaiting(Func<nint, bool> now)
    {
        foreach (var (window, (key, tries)) in _waiting.Where(waiting => now(waiting.Key)).ToArray())
        {
            if (IsIconic(window)) continue;
            _waiting.Remove(window);
            if (app.Prefs.WindowRules.GetValueOrDefault(key) is { Position: { } saved, Maximize: false } rule)
                PutInPlace(window, key, rule.Display, saved, tries);
        }
    }

    /// <summary>
    /// Windows whose rule has no saved place any more go back. One that cannot now (in the notification area, not answering)
    /// stays on this list and is tried again when the window list has it.
    /// </summary>
    private void TakeBackClearedPlaces(Func<nint, bool> now)
    {
        var rules = app.Prefs.WindowRules;
        bool Cleared(nint window) => now(window) && _atStartPlace.TryGetValue(window, out var key) && rules.GetValueOrDefault(key)?.Position is null;
        if (_atStartPlace.Keys.Where(Cleared).ToArray() is not { Length: > 0 } cleared) return;
        Mover.PutBack(MoveSource.StartPosition, only: Cleared);
        foreach (var window in cleared)
            if (!Mover.Has(window, MoveSource.StartPosition)) _atStartPlace.Remove(window);
    }

    /// <summary>A rule was changed: windows take or lose their look, a cleared start place is taken back, and the docks look again.</summary>
    internal void NotifyRulesChanged()
    {
        TakeBackClearedPlaces(_ => true);
        Looks.Sync(app.Prefs.WindowRules, app.Tracker?.Snapshot ?? []);
        RulesChanged?.Invoke();
    }

    private void RestoreStoppedTiling() => Mover.RestoreStoppedTiling(
        static () => SessionPause.Paused || NativeWindows.DraggedWindow() != 0 || FullScreen.AppInFront());

    private void Remember(nint window)
    {
        if (window == 0 || IsIconic(window) || IsZoomed(window) || !_seen.Contains(window) || Mover.TilingOwns(window)) return;
        var monitor = Displays.MonitorFromWindow(window, 2);
        var display = _displays.FirstOrDefault(d => d.Handle == monitor);
        var bounds = Displays.Bounds(window);
        if (display.Handle == 0 || bounds.IsEmpty) return;
        GetWindowThreadProcessId(window, out var pid);
        _positions[window] = (display.Key, bounds, pid);
    }

    internal void TopologyChanged()
    {
        var next = Displays.Read();
        if (_memory is not null) // the windows go back once the change has settled, also from no display at all
        {
            if (next.Length > 0) _displays = next;
            ScreensChanged();
            return;
        }
        if (next.Length == 0) return;
        var fallback = next[0];
        var ids = next.Select(d => d.Key).ToHashSet();
        foreach (var (window, placement) in _positions)
        {
            if (ids.Contains(placement.Display) || _disconnected.ContainsKey(window) || Mover.TilingOwns(window)) continue;
            _disconnected.Add(window, placement);
            var bounds = Displays.Bounds(window);
            if (VisibleOn(bounds, next)) continue;
            if (SameWindow(window, placement.Pid) && !IsIconic(window) && !IsZoomed(window))
                Move(window, fallback.Work, center: true);
        }
        foreach (var (window, placement) in _disconnected.ToArray())
        {
            var display = next.FirstOrDefault(d => d.Key == placement.Display);
            if (display.Handle == 0) continue;
            if (!Mover.TilingOwns(window) && SameWindow(window, placement.Pid) && !IsIconic(window) && !IsZoomed(window))
                TryMove(window, Fit(placement.Area, display.Work, false));
            _disconnected.Remove(window);
        }
        _displays = next;
        foreach (var window in _seen) Remember(window);
    }

    internal static bool VisibleOn(Int32Rect bounds, Display[] displays) => displays.Any(display =>
        Math.Min(bounds.X + bounds.Width, display.Work.X + display.Work.Width) - Math.Max(bounds.X, display.Work.X) >= 48 &&
        Math.Min(bounds.Y + bounds.Height, display.Work.Y + display.Work.Height) - Math.Max(bounds.Y, display.Work.Y) >= 32);

    internal static Int32Rect Fit(Int32Rect original, Int32Rect work, bool center)
    {
        var width = Math.Clamp(original.Width, 1, work.Width);
        var height = Math.Clamp(original.Height, 1, work.Height);
        return new(center ? work.X + (work.Width - width) / 2 : Math.Clamp(original.X, work.X, work.X + work.Width - width),
            center ? work.Y + (work.Height - height) / 2 : Math.Clamp(original.Y, work.Y, work.Y + work.Height - height), width, height);
    }

    private static bool SameWindow(nint window, uint pid) => GetWindowThreadProcessId(window, out var current) != 0 && pid == current;

    private static void Move(nint window, Int32Rect work, bool center)
    {
        if (IsIconic(window) || IsZoomed(window)) return;
        var bounds = Displays.Bounds(window);
        if (!bounds.IsEmpty) TryMove(window, Fit(bounds, work, center));
    }

    private static void ApplyRule(nint window, Display display, bool maximize)
    {
        // At the dock's start this meets every open window, also a stuck one, which moving would wait for.
        if (IsIconic(window) || IsHungAppWindow(window)) return;
        if (Displays.MonitorFromWindow(window, 2) != display.Handle)
        {
            if (IsZoomed(window)) ShowWindow(window, 9);
            Move(window, display.Work, center: true);
        }
        if (maximize) ShowWindowAsync(window, 3);
    }

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint window);

    private static void TryMove(nint window, Int32Rect bounds)
    {
        try { Displays.Move(window, bounds); }
        catch (Win32Exception ex) { Trace.WriteLine(ex.Message); }
    }

    internal static bool Cycle(IEnumerable<TrackedWindow> windows, nint foreground, int delta)
    {
        var handles = windows.Select(w => w.Handle).Distinct().Order().ToArray();
        if (handles.Length < 2 || delta == 0) return false;
        var current = Array.IndexOf(handles, foreground);
        var next = current < 0 ? 0 : (current + (delta < 0 ? 1 : handles.Length - 1)) % handles.Length;
        return NativeWindowTracker.Activate(handles[next]);
    }

    internal static void RemoveRuleMenu(ContextMenu menu)
    {
        if (menu.Items.OfType<MenuItem>().FirstOrDefault(item => Equals(item.Tag, "DockhavenWindowRules")) is { } old)
            menu.Items.Remove(old);
    }

    /// <summary>A move from the rule menu is the person's: tiling and the display memory hear of it before the window moves.</summary>
    internal void PlaceOnDisplay(nint window, Display display, bool maximize)
    {
        Mover.MovedByPerson(window);
        (applyRule ?? ApplyRule)(window, display, maximize);
    }

    internal void AddRuleMenu(ContextMenu menu, string executable, nint window)
    {
        RemoveRuleMenu(menu);
        var parent = new MenuItem { Tag = "DockhavenWindowRules", Header = UiText.Get("AppRulesMenu") };
        menu.Items.Add(parent);
        var saved = app.Prefs.WindowRules.GetValueOrDefault(executable) ?? new AppWindowRule();
        void Save(AppWindowRule rule)
        {
            app.Change(() => AppRules.Set(app.Prefs.WindowRules, executable, rule));
            NotifyRulesChanged();
        }
        foreach (var (display, index) in Displays.Read().Select((display, index) => (display, index)))
        {
            var choices = new MenuItem { Header = app.T("Display ", "الشاشة ") + (index + 1) };
            parent.Items.Add(choices);
            foreach (var maximize in new[] { false, true })
            {
                var item = new MenuItem
                {
                    Header = maximize ? app.T("Open maximized", "فتح بحجم مكبّر") : app.T("Place window", "وضع النافذة"),
                    IsCheckable = true, IsChecked = saved.Display == display.Key && saved.Maximize == maximize
                };
                item.Click += (_, _) =>
                {
                    // "Place window" asks for the middle of that display, so a saved place would undo it at the next start.
                    Save(saved with { Display = display.Key, Maximize = maximize, Position = null });
                    PlaceOnDisplay(window, display, maximize);
                };
                choices.Items.Add(item);
            }
        }
        var clear = new MenuItem { Header = app.T("Use Windows placement", "استخدام موضع Windows"), IsEnabled = saved.Display.Length > 0 || saved.Position is not null };
        clear.Click += (_, _) => Save(saved with { Display = "", Maximize = false, Position = null });
        parent.Items.Add(clear);
        parent.Items.Add(new Separator());
        var hide = new MenuItem { Header = UiText.Get("AppRuleHideFromDock"), IsCheckable = true, IsChecked = saved.HideFromDock };
        hide.Click += (_, _) => Save(saved with { HideFromDock = hide.IsChecked });
        parent.Items.Add(hide);
        var away = new MenuItem { Header = UiText.Get("AppRuleDockAwayInFront"), IsCheckable = true, IsChecked = saved.AutoHideInFront };
        away.Click += (_, _) => Save(saved with { AutoHideInFront = away.IsChecked });
        parent.Items.Add(away);
    }

    /// <summary>A per-app rule was changed from a menu: docks look at their running apps and the dock's auto-hide again.</summary>
    internal event Action? RulesChanged;

    public void Dispose()
    {
        StopSetups();
        _moved?.Dispose();
        _look?.Dispose();
    }
    [DllImport("user32.dll")] internal static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint window);
    internal static void Restore(nint window) => ShowWindowAsync(window, 9);
    internal static void Maximize(nint window) => ShowWindowAsync(window, 3);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    private delegate bool EachWindow(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EachWindow callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out uint pid);
}
