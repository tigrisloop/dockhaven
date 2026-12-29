using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

internal enum WindowCommandId { LeftHalf, RightHalf, FirstThird, MiddleThird, LastThird, Centre, AlmostMaximize, NextDisplay, Restore, MaximizeAll, MinimizeOthers }

/// <summary>One window command: its names come from <see cref="UiText"/>, the words Quick Search also finds it by are written here.</summary>
internal sealed record WindowCommand(WindowCommandId Id, string Aliases)
{
    internal string Name => UiText.Get("WindowCommands_" + Id);
    /// <summary>The id of its row in the shortcut table.</summary>
    internal string ShortcutId => "window" + Id;
    /// <summary>What Quick Search counts its use under.</summary>
    internal string UsageKey => "command:window." + Id;
}

/// <summary>
/// Puts the window in front on a half or a third of its display, in the middle, on the next display and back, and maximizes or
/// minimizes the others. This list is its own: the Start menu shows everything in <see cref="WindowsCommands.All"/>.
/// </summary>
internal static class WindowCommands
{
    internal static readonly WindowCommand[] All =
    [
        new(WindowCommandId.LeftHalf, "left half|snap left|tile left|sol yarı|sola yasla|النصف الأيسر"),
        new(WindowCommandId.RightHalf, "right half|snap right|tile right|sağ yarı|sağa yasla|النصف الأيمن"),
        new(WindowCommandId.FirstThird, "first third|left third|top third|ilk üçte bir|sol üçte bir|الثلث الأول"),
        new(WindowCommandId.MiddleThird, "middle third|centre third|center third|orta üçte bir|الثلث الأوسط"),
        new(WindowCommandId.LastThird, "last third|right third|bottom third|son üçte bir|sağ üçte bir|الثلث الأخير"),
        new(WindowCommandId.Centre, "centre window|center window|pencereyi ortala|توسيط النافذة"),
        new(WindowCommandId.AlmostMaximize, "almost maximize|almost maximise|neredeyse tam ekran|تكبير شبه كامل"),
        new(WindowCommandId.NextDisplay, "next display|next monitor|other screen|sonraki ekran|الشاشة التالية"),
        new(WindowCommandId.Restore, "restore window|unsnap|pencereyi geri yükle|استعادة النافذة"),
        new(WindowCommandId.MaximizeAll, "maximize all|maximise all|tümünü büyüt|تكبير الكل"),
        new(WindowCommandId.MinimizeOthers, "minimize others|minimise others|hide others|diğerlerini küçült|تصغير البقية")
    ];

    internal static IEnumerable<(WindowCommand Command, string Title, int Rank)> Find(string query, CompareInfo compare)
    {
        if (query.Length < 2 || !query.Any(char.IsLetterOrDigit)) yield break;
        foreach (var command in All)
        {
            var title = command.Name;
            var rank = SettingsCatalog.RankName(title, command.Aliases, query, compare);
            if (rank != int.MaxValue) yield return (command, title, rank);
        }
    }

    private static WindowCommandRunner? _runner;

    /// <summary>Runs a command on a window from <see cref="Target"/>. On the interface thread, like the mover.</summary>
    internal static void Run(WindowCommandId id, nint window) => (_runner ??= new(new NativeWindows(), WindowMover.Shared, OpenWindows,
        handle => GetWindowLong(handle, -16 /* GWL_STYLE */), handle => ShowWindowAsync(handle, 7 /* SW_SHOWMINNOACTIVE */),
        display => Math.Max(96, Displays.MonitorDpi(display, 0)), handle => GetWindow(handle, 4 /* GW_OWNER */),
        (key, count) => Ui.ShowHud("IconLayout", UiText.Format(key, count)))).Run(id, window);

    private static IReadOnlyList<nint> OpenWindows() => Application.Current is App app
        ? [.. (app.FeatureDock?.OpenWindows ?? app.Tracker?.Snapshot ?? []).Select(window => window.Handle)] : [];

    /// <summary>
    /// The window a command from Quick Search or a hotkey is meant for: <see cref="NativeWindowTracker.GetCommandTarget"/> (never
    /// one of Dockhaven's own; <paramref name="behindKeys"/> while the dock or the island has the keyboard), and never the desktop or
    /// the taskbar; 0 when there is none. Ask before anything of ours comes to the front. <paramref name="inFront"/> stands in for
    /// that call in a test.
    /// </summary>
    internal static nint Target(nint behindKeys, Func<nint, nint>? inFront = null)
    {
        var window = (inFront ?? NativeWindowTracker.GetCommandTarget)(behindKeys);
        var name = new StringBuilder(64);
        return window == 0 || GetClassName(window, name, name.Capacity) == 0 || IsShell(name.ToString()) ? 0 : window;
    }

    /// <summary>The desktop, the taskbars and Windows' own panels (Start, Search) by their window class.</summary>
    internal static bool IsShell(string windowClass) =>
        windowClass is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow";

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int capacity);

    /// <summary>
    /// Where a sizing command puts the window on a display, from its work area alone: what the dock and the taskbar leave, in that
    /// display's own pixels, so its scale is already in it. The thirds follow the long side: from the left, or from the top on a
    /// portrait display.
    /// </summary>
    internal static Int32Rect Area(WindowCommandId id, Int32Rect work) => id switch
    {
        WindowCommandId.LeftHalf => Part(work, 0, 2, across: true),
        WindowCommandId.RightHalf => Part(work, 1, 2, across: true),
        WindowCommandId.FirstThird => Part(work, 0, 3, work.Width >= work.Height),
        WindowCommandId.MiddleThird => Part(work, 1, 3, work.Width >= work.Height),
        WindowCommandId.LastThird => Part(work, 2, 3, work.Width >= work.Height),
        WindowCommandId.AlmostMaximize => Workspaces.Pixels(new("", X: 0.05, Y: 0.05, Width: 0.9, Height: 0.9), work),
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    /// <summary>One of <paramref name="parts"/> equal parts, cut at whole pixels so neighbours meet without a gap or an overlap.</summary>
    private static Int32Rect Part(Int32Rect work, int part, int parts, bool across)
    {
        var size = across ? work.Width : work.Height;
        var from = (int)Math.Round((double)size * part / parts);
        var to = (int)Math.Round((double)size * (part + 1) / parts);
        var (start, length) = ((double)from / size, (double)(to - from) / size);
        return Workspaces.Pixels(across ? new("", X: start, Width: length) : new("", Y: start, Height: length), work);
    }

    /// <summary>In the middle of the work area in its own size, made smaller only when it does not fit.</summary>
    internal static Int32Rect Centred(Int32Rect window, Int32Rect work) => WindowPlacement.Fit(window, work, center: true);

    /// <summary>The same share of another display's work area, so a half stays a half whatever the two sizes and scales are.</summary>
    internal static Int32Rect Across(Int32Rect window, Int32Rect from, Int32Rect to) => Workspaces.Pixels(new("",
        X: (double)(window.X - from.X) / from.Width, Y: (double)(window.Y - from.Y) / from.Height,
        Width: (double)window.Width / from.Width, Height: (double)window.Height / from.Height), to);
}

/// <summary>
/// Runs the window commands. A window moves through <see cref="WindowMover"/> as the person's own move, so no feature undoes it.
/// Where a window was before the first command is kept here, in memory only: until it is restored, the window closes or Dockhaven ends.
/// </summary>
internal sealed class WindowCommandRunner(IWindowSystem windows, WindowMover mover, Func<IReadOnlyList<nint>> open,
    Func<nint, int> style, Action<nint> minimize, Func<Display, uint> dpi, Func<nint, nint> owner, Action<string, int> note, Func<long>? milliseconds = null)
{
    private const int ThickFrame = 0x00040000, MaximizeBox = 0x00010000, MinimizeBox = 0x00020000;
    /// <summary>No command touches these.</summary>
    private const WindowTraits LeftAlone = WindowTraits.Hidden | WindowTraits.Cloaked | WindowTraits.Minimized | WindowTraits.Parked
        | WindowTraits.Own | WindowTraits.FullScreen;
    /// <summary>After this long no further window of "all" is asked, so programs that answer slowly cannot hold the dock.</summary>
    private const long Patience = 1500;

    /// <summary>Per window: where it was before the first command (and that place's visible frame), and where the last one left it.</summary>
    private readonly Dictionary<WindowId, (WindowPlace Before, Int32Rect Frame, WindowPlace Left)> _moved = [];

    internal void Run(WindowCommandId id, nint window)
    {
        if (id == WindowCommandId.MaximizeAll) { MaximizeAll(window); return; }
        if (window == 0 || windows.Identify(window) is not { } known) { note("WindowCommands_NoWindow", 0); return; }
        if (id == WindowCommandId.MinimizeOthers) { MinimizeOthers(window); return; }
        var traits = windows.Traits(window);
        // Asked first: Windows lets nothing through to an elevated program, so it also looks as if it did not answer.
        if (traits.HasFlag(WindowTraits.Elevated)) { note("WindowCommands_Elevated", 0); return; }
        if ((traits & (LeftAlone | WindowTraits.Hung)) != 0) { note("WindowCommands_CannotMove", 0); return; }
        var displays = windows.Screens();
        if (displays.Length == 0) return;
        var maximized = traits.HasFlag(WindowTraits.Maximized);
        if (id == WindowCommandId.Restore) Restore(window, known, maximized, displays);
        else Place(id, window, known, maximized, displays);
        windows.Activate(window);
    }

    private void Place(WindowCommandId id, nint window, WindowId known, bool maximized, Display[] displays)
    {
        if (windows.Place(window) is not { } before || windows.Rects(window) is not { } rects) return;
        var next = id == WindowCommandId.NextDisplay;
        if (next && displays.Length < 2) { note("WindowCommands_OneDisplay", 0); return; }
        var shown = On(rects.Frame, displays);
        var fixedSize = (style(window) & ThickFrame) == 0;
        // Where the window's own size is wanted, a maximized one is restored first.
        var own = rects.Frame;
        if (maximized && (next || fixedSize || id == WindowCommandId.Centre))
        {
            windows.Unmaximize(window);
            if (windows.Rects(window) is not { } restored) return;
            own = restored.Frame;
        }
        var there = next ? After(shown, displays) : shown;
        var target = next ? WindowCommands.Across(own, On(own, displays).Work, there.Work)
            : id == WindowCommandId.Centre ? WindowCommands.Centred(own, shown.Work)
            : WindowCommands.Area(id, shown.Work);
        // A window of a fixed size is not stretched: it goes to the middle of the place, inside the work area.
        if (fixedSize && id != WindowCommandId.Centre)
        {
            // On the next display Windows or the program sizes it for that display's scaling: that size is asked for.
            var scale = next ? (double)dpi(there) / dpi(On(own, displays)) : 1;
            var (width, height) = ((int)Math.Round(own.Width * scale), (int)Math.Round(own.Height * scale));
            target = WindowPlacement.Fit(new(target.X + (target.Width - width) / 2, target.Y + (target.Height - height) / 2,
                width, height), there.Work, center: false);
        }
        var result = mover.Move(window, target, MoveSource.User);
        // A program keeps its smallest size when the share is smaller: it is then moved back inside the work area.
        if (result == MoveResult.Failed && windows.Rects(window) is { } kept
            && WindowPlacement.Fit(kept.Frame, there.Work, center: false) is var inside && inside != kept.Frame)
            mover.Move(window, inside, MoveSource.User);
        if (next && maximized && windows.Place(window) is { } moved) windows.PutBack(window, moved with { Maximized = true });
        if (result == MoveResult.Failed && windows.Place(window) == before) note("WindowCommands_CannotMove", 0);
        Remember(window, known, before, rects.Frame);
    }

    private void Restore(nint window, WindowId known, bool maximized, Display[] displays)
    {
        var found = _moved.Remove(known, out var run);
        if (found && run.Before.Maximized)
        {
            mover.MovedByPerson(window); // also when it is there already
            if (windows.Place(window) is { } here && Same(here, run.Before)) return;
            // Windows leaves a maximized window on the display it is on, so it is restored first.
            if (maximized) windows.Unmaximize(window);
            windows.PutBack(window, run.Before);
            return;
        }
        if (!found && !maximized) { note("WindowCommands_NothingToRestore", 0); return; }
        if (maximized) windows.Unmaximize(window);
        if (windows.Rects(window) is not { } now) return;
        var target = found ? run.Frame : now.Frame;
        // Out of maximized it lands inside the work area, never under a dock.
        if (maximized) target = WindowPlacement.Fit(target, On(target, displays).Work, center: false);
        else if (!WindowPlacement.VisibleOn(target, displays)) target = WindowPlacement.Fit(target, displays[0].Work, center: true);
        mover.Move(window, target, MoveSource.User);
    }

    private void MaximizeAll(nint front)
    {
        Each(except: [], LeftAlone | WindowTraits.Maximized, MaximizeBox, (window, known) =>
        {
            if (windows.Place(window) is { } before && windows.Rects(window) is { } rects
                && windows.PutBack(window, before with { Maximized = true }))
            {
                mover.MovedByPerson(window);
                Remember(window, known, before, rects.Frame);
            }
        });
        if (front != 0) windows.Activate(front); // each window that is maximized comes to the front
    }

    private void MinimizeOthers(nint front)
    {
        // Minimizing an owner takes its windows along, the one in front among them.
        HashSet<nint> kept = [front];
        for (var above = owner(front); above != 0 && kept.Add(above); above = owner(above)) { }
        Each(kept, LeftAlone, MinimizeBox, (window, _) => minimize(window));
        windows.Activate(front);
    }

    /// <summary>Every open window of another program that a command for all of them may touch. The elevated ones are told about once.</summary>
    private void Each(HashSet<nint> except, WindowTraits skip, int button, Action<nint, WindowId> act)
    {
        var elevated = 0;
        var since = Now();
        foreach (var window in open())
        {
            if (except.Contains(window) || windows.Identify(window) is not { } known) continue;
            // The cheap questions and the time first: asking a window whether it answers can take 200 ms.
            var traits = windows.Traits(window, 0);
            if ((traits & skip) != 0) continue;
            if (traits.HasFlag(WindowTraits.Elevated)) elevated++;
            else if (!traits.HasFlag(WindowTraits.Hung) && (style(window) & button) != 0 && Now() - since < Patience
                && (windows.Traits(window) & (skip | WindowTraits.Hung)) == 0)
                act(window, known);
        }
        if (elevated > 0) note("WindowCommands_SomeElevated", elevated);
    }

    private long Now() => milliseconds?.Invoke() ?? Environment.TickCount64;

    private void Remember(nint window, WindowId known, WindowPlace before, Int32Rect frame)
    {
        if (windows.Place(window) is not { } left) return;
        // Still where the last command left it: the run of commands goes on and its start stays. Moved by the person: a new start.
        if (_moved.TryGetValue(known, out var run) && Same(run.Left, before)) (before, frame) = (run.Before, run.Frame);
        else if (left == before) return;
        foreach (var gone in _moved.Keys.Where(id => windows.Identify((nint)id.Handle) != id).ToArray()) _moved.Remove(gone);
        _moved[known] = (before, frame, left);
    }

    private static bool Same(WindowPlace a, WindowPlace b) => a.Maximized == b.Maximized
        && Math.Abs(a.Bounds.X - b.Bounds.X) <= 2 && Math.Abs(a.Bounds.Y - b.Bounds.Y) <= 2
        && Math.Abs(a.Bounds.Width - b.Bounds.Width) <= 2 && Math.Abs(a.Bounds.Height - b.Bounds.Height) <= 2;

    /// <summary>The display that shows the most of a window.</summary>
    private static Display On(Int32Rect window, Display[] displays) => displays.MaxBy(display =>
        (long)Math.Max(0, Math.Min(window.X + window.Width, display.Work.X + display.Work.Width) - Math.Max(window.X, display.Work.X))
        * Math.Max(0, Math.Min(window.Y + window.Height, display.Work.Y + display.Work.Height) - Math.Max(window.Y, display.Work.Y)));

    /// <summary>The display after this one, from left to right and round again.</summary>
    private static Display After(Display current, Display[] displays)
    {
        var row = displays.OrderBy(display => display.Work.X).ThenBy(display => display.Work.Y).ToList();
        return row[(row.FindIndex(display => display.Handle == current.Handle) + 1) % row.Count];
    }
}
