using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;

namespace Dockhaven.Services;

internal sealed partial class WindowPlacement(App app, WindowMover? mover = null, Display[]? displays = null,
    Action<nint, Display, bool>? applyRule = null, WindowOpacity? looks = null) : IDisposable
{
    private readonly Dictionary<nint, (string Display, Int32Rect Area, uint Pid)> _positions = [];
    private readonly Dictionary<nint, (string Display, Int32Rect Area, uint Pid)> _disconnected = [];
    private readonly HashSet<nint> _seen = [];
    /// <summary>The windows put in the saved place of a rule, and the rule's name.</summary>
    private readonly Dictionary<nint, string> _placed = [];
    private WindowMover Mover => mover ?? WindowMover.Shared;
    private WindowOpacity Looks => looks ?? WindowOpacity.Shared;
    private Display[] _displays = displays ?? [];
    private IDisposable? _moved;

    internal void Initialize()
    {
        Looks.PutBackAll(); // what a run that ended without doing so left on other programs' windows
        Start(Displays.Read(), app.Tracker.Snapshot);
        _moved = WindowEvents.Shared.Listen(WindowEvents.MoveSizeEnd, WindowEvents.MoveSizeEnd, moved =>
        {
            Remember(moved.Window);
            _memory?.PersonMoved(moved.Window);
            RestoreStoppedTiling();
        });
        if (app.Smoke) return; // the self-test places windows where it likes
        app.FeaturePreferences.Changed += (_, _) => SyncSetups();
        SyncSetups();
    }

    /// <summary>The windows that are open when the dock starts get their rules like new ones.</summary>
    internal void Start(Display[] read, IReadOnlyList<TrackedWindow> open)
    {
        _displays = read;
        TrackWindows(open);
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
            _memory?.Forget(handle);
        }
        foreach (var window in windows.Where(window => _seen.Add(window.Handle)))
        {
            var key = AppRules.FindKey(app.Prefs.WindowRules, window);
            var rule = key is null ? null : app.Prefs.WindowRules[key];
            if (rule is { Position: { } saved, Maximize: false }) PutInPlace(window.Handle, key!, rule.Display, saved);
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
        Looks.Sync(app.Prefs.WindowRules, windows);
    }

    /// <summary>A new window goes to the saved place of its rule: on the rule's display, else on the one it opened on.</summary>
    private void PutInPlace(nint window, string key, string display, AppWindowPosition saved)
    {
        var monitor = Displays.MonitorFromWindow(window, 2);
        var target = display.Length > 0 ? _displays.FirstOrDefault(d => d.Key == display)
            : _displays.FirstOrDefault(d => d.Handle == monitor) is { Handle: not 0 } own ? own : _displays[0];
        if (target.Handle == 0 || IsIconic(window) || !Mover.FirstTime(window, "app-position")) return;
        Mover.Move(window, saved.On(target.Work), MoveSource.StartPosition);
        _placed[window] = key;
    }

    /// <summary>A rule was changed: windows take or lose their look, a cleared start place is taken back, and the docks look again.</summary>
    internal void NotifyRulesChanged()
    {
        var rules = app.Prefs.WindowRules;
        bool Cleared(nint window) => _placed.TryGetValue(window, out var key) && rules.GetValueOrDefault(key)?.Position is null;
        if (_placed.Keys.Where(Cleared).ToArray() is { Length: > 0 } cleared)
        {
            Mover.PutBack(MoveSource.StartPosition, only: Cleared);
            foreach (var window in cleared) _placed.Remove(window);
        }
        Looks.Sync(rules, app.Tracker?.Snapshot ?? []);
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
                    _memory?.PersonMoved(window);
                    ApplyRule(window, display, maximize);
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
    }
    [DllImport("user32.dll")] internal static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint window);
    internal static void Restore(nint window) => ShowWindowAsync(window, 9);
    internal static void Maximize(nint window) => ShowWindowAsync(window, 3);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out uint pid);
}
