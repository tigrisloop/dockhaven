using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// One window of a workspace: the program (or Windows app) and where its window goes. The place is a fraction (0 to 1) of the display's
/// work area, so a workspace still fits when the resolution or the display layout changes.
/// </summary>
public sealed record WorkspaceWindow(string Target, string? Display = null, double X = 0, double Y = 0, double Width = 1, double Height = 1, bool Maximized = false);

/// <summary>A named set of windows that opens with one click ("Work", "Study"...).</summary>
public sealed record Workspace(string Id, string Name, IReadOnlyList<WorkspaceWindow>? Windows = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<WorkspaceWindow> Members => Windows ?? [];
}

/// <summary>What happened to one window of a workspace when it was opened.</summary>
internal enum WorkspaceStep { Placed, AlreadyOpen, NotAllowed, CouldNotStart, NoWindow, CouldNotMove }

internal sealed record WorkspaceOutcome(WorkspaceWindow Window, WorkspaceStep Step)
{
    internal bool Failed => Step is WorkspaceStep.NotAllowed or WorkspaceStep.CouldNotStart or WorkspaceStep.NoWindow or WorkspaceStep.CouldNotMove;
}

/// <summary>
/// Workspaces: rules (pure, tested) and the opener. A workspace is saved in the settings file (so in backups) and may be pinned to the dock as an item
/// whose target is "dockhaven-workspace:" and its id. A settings file or backup is untrusted: every target is checked again by
/// <see cref="ShortcutPolicy"/> when the file loads and again right before it is started, and only programs and Windows apps (not web pages, scripts,
/// network programs or command lines) can be part of a workspace.
/// </summary>
internal static class Workspaces
{
    internal const string Prefix = "dockhaven-workspace:";
    internal const int MaxWorkspaces = 20, MaxWindows = 12, MinWidth = 160, MinHeight = 100;
    internal static readonly TimeSpan WaitForWindows = TimeSpan.FromSeconds(20);
    private static readonly Regex Id = new("^[0-9a-f]{8,32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static bool IsWorkspaceTarget(string? target) =>
        target is not null && target.StartsWith(Prefix, StringComparison.Ordinal) && Id.IsMatch(target[Prefix.Length..]);

    internal static string TargetFor(string id) => Prefix + id;
    internal static string? IdOf(string? target) => IsWorkspaceTarget(target) ? target![Prefix.Length..] : null;
    internal static string NewId() => Guid.NewGuid().ToString("N")[..12];
    internal static Workspace? Find(IReadOnlyList<Workspace>? all, string? id) => all?.FirstOrDefault(w => w.Id == id);

    /// <summary>A program (.exe, not a script) or a Windows app: something that opens a window we can find and place.</summary>
    internal static bool Acceptable(string? target) =>
        !string.IsNullOrWhiteSpace(target) && target.Length <= 1024 && ShortcutPolicy.Allowed(target) && !target.StartsWith("dockhaven-", StringComparison.Ordinal)
        && (InstalledApp.IsShellTarget(target) ? target.StartsWith(InstalledApp.ShellPrefix, StringComparison.OrdinalIgnoreCase) && !QuickSearchActions.IsKnownTarget(target)
            : target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whatever a settings file or backup holds, cut down to workspaces that are safe to open.</summary>
    internal static IReadOnlyList<Workspace>? Clean(IReadOnlyList<Workspace>? all)
    {
        if (all is null) return null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var clean = new List<Workspace>();
        foreach (var workspace in all)
        {
            if (clean.Count >= MaxWorkspaces) break;
            if (workspace is null || workspace.Id is null || !Id.IsMatch(workspace.Id) || !seen.Add(workspace.Id)) continue;
            var windows = new List<WorkspaceWindow>();
            foreach (var window in workspace.Members)
            {
                if (windows.Count >= MaxWindows) break;
                if (window is null || !Acceptable(window.Target)) continue;
                windows.Add(CleanWindow(window));
            }
            clean.Add(new Workspace(workspace.Id, ThemeFile.CleanName(workspace.Name) ?? "Workspace", windows));
        }
        return clean.Count == 0 ? null : clean;
    }

    private static WorkspaceWindow CleanWindow(WorkspaceWindow window)
    {
        static double Unit(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
        var width = double.IsFinite(window.Width) ? Math.Clamp(window.Width, .05, 1) : 1;
        var height = double.IsFinite(window.Height) ? Math.Clamp(window.Height, .05, 1) : 1;
        var display = window.Display is { Length: > 0 and <= 256 } text && !text.Any(char.IsControl) ? text : null;
        return new WorkspaceWindow(window.Target, display, Math.Min(Unit(window.X), 1 - width), Math.Min(Unit(window.Y), 1 - height), width, height, window.Maximized);
    }

    internal static IReadOnlyList<Workspace> With(IReadOnlyList<Workspace>? all, Workspace workspace) =>
        (all ?? []).Any(w => w.Id == workspace.Id) ? all!.Select(w => w.Id == workspace.Id ? workspace : w).ToArray() : [.. all ?? [], workspace];

    internal static IReadOnlyList<Workspace>? Without(IReadOnlyList<Workspace>? all, string id)
    {
        var rest = (all ?? []).Where(w => w.Id != id).ToArray();
        return rest.Length == 0 ? null : rest;
    }

    /// <summary>The workspace renamed; unchanged when nothing usable was typed.</summary>
    internal static Workspace Rename(Workspace workspace, string? typed) => ThemeFile.CleanName(typed) is { } name ? workspace with { Name = name } : workspace;

    /// <summary>"Workspace 1", "Workspace 2"...: the first number not used yet.</summary>
    internal static string NextName(IReadOnlyList<Workspace>? all, string pattern)
    {
        for (var n = 1; ; n++)
        {
            var name = string.Format(CultureInfo.InvariantCulture, pattern, n);
            if (!(all ?? []).Any(w => string.Equals(w.Name, name, StringComparison.CurrentCultureIgnoreCase))) return name;
        }
    }

    /// <summary>A window that is open now, as the opener sees it.</summary>
    internal sealed record OpenWindow(string Target, string DisplayKey, Int32Rect Work, Int32Rect Bounds, bool Maximized);

    /// <summary>The workspace for these open windows: one entry per window that can be opened again, at most <see cref="MaxWindows"/>.</summary>
    internal static IReadOnlyList<WorkspaceWindow> Capture(IEnumerable<OpenWindow> open)
    {
        var windows = new List<WorkspaceWindow>();
        foreach (var window in open)
        {
            if (windows.Count >= MaxWindows) break;
            if (!Acceptable(window.Target) || window.Work.Width <= 0 || window.Work.Height <= 0) continue;
            var x = (window.Bounds.X - window.Work.X) / (double)window.Work.Width;
            var y = (window.Bounds.Y - window.Work.Y) / (double)window.Work.Height;
            var width = window.Bounds.Width / (double)window.Work.Width;
            var height = window.Bounds.Height / (double)window.Work.Height;
            windows.Add(CleanWindow(new WorkspaceWindow(window.Target, window.DisplayKey, x, y, width, height, window.Maximized)));
        }
        return windows;
    }

    /// <summary>Where a window goes on a display's work area (pixels), never smaller than a usable window and never outside the area.</summary>
    internal static Int32Rect Pixels(WorkspaceWindow window, Int32Rect work)
    {
        var width = Math.Clamp((int)Math.Round(window.Width * work.Width), Math.Min(MinWidth, work.Width), work.Width);
        var height = Math.Clamp((int)Math.Round(window.Height * work.Height), Math.Min(MinHeight, work.Height), work.Height);
        var x = Math.Clamp(work.X + (int)Math.Round(window.X * work.Width), work.X, work.X + work.Width - width);
        var y = Math.Clamp(work.Y + (int)Math.Round(window.Y * work.Height), work.Y, work.Y + work.Height - height);
        return new Int32Rect(x, y, width, height);
    }

    /// <summary>What to do for each window: open it, or leave it because its program is already open (unless everything is to be opened again).</summary>
    internal static IReadOnlyList<(WorkspaceWindow Window, bool Open)> Plan(Workspace workspace, Func<string, bool> isOpen, bool openAgain)
    {
        var open = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        return [.. workspace.Members.Select(window =>
        {
            if (!open.TryGetValue(window.Target, out var running)) open[window.Target] = running = isOpen(window.Target);
            return (window, openAgain || !running);
        })];
    }

    /// <summary>The words for a short result line: how many were placed, how many were left because they were open, and which ones failed.</summary>
    internal static (int Placed, int Skipped, IReadOnlyList<string> Failed) Summary(IReadOnlyList<WorkspaceOutcome> outcomes) =>
        (outcomes.Count(o => o.Step == WorkspaceStep.Placed), outcomes.Count(o => o.Step == WorkspaceStep.AlreadyOpen),
         [.. outcomes.Where(o => o.Failed).Select(o => AppName(o.Window.Target)).Distinct(StringComparer.OrdinalIgnoreCase)]);

    internal static string AppName(string target)
    {
        var name = InstalledApp.IsShellTarget(target) ? target[InstalledApp.ShellPrefix.Length..].Split('!')[0] : System.IO.Path.GetFileNameWithoutExtension(target);
        return string.IsNullOrWhiteSpace(name) ? target : name;
    }

    // ---- Opening ---------------------------------------------------------------------------

    private static bool _running;

    /// <summary>
    /// Starts the workspace's programs (the ones not already open, unless <paramref name="openAgain"/>), then waits up to 20 seconds for each window to
    /// appear and puts it where it was saved. One workspace opens at a time. Returns what happened to every window.
    /// </summary>
    internal static async Task<IReadOnlyList<WorkspaceOutcome>> OpenAsync(Workspace workspace, bool openAgain, NativeWindowTracker tracker)
    {
        if (_running) return [];
        _running = true;
        try
        {
            var displays = Displays.Read();
            var plan = Plan(workspace, target => tracker.Snapshot.Any(w => w.MatchesTarget(target)), openAgain);
            var outcomes = new List<WorkspaceOutcome>();
            var waiting = new List<(WorkspaceWindow Window, HashSet<nint> Before)>();
            foreach (var (window, open) in plan)
            {
                if (!open) { outcomes.Add(new(window, WorkspaceStep.AlreadyOpen)); continue; }
                if (!Acceptable(window.Target)) { outcomes.Add(new(window, WorkspaceStep.NotAllowed)); continue; }
                var before = tracker.Snapshot.Where(w => w.MatchesTarget(window.Target)).Select(w => w.Handle).ToHashSet();
                if (!Start(window.Target)) { outcomes.Add(new(window, WorkspaceStep.CouldNotStart)); continue; }
                waiting.Add((window, before));
                await Task.Delay(150);
            }
            var claimed = new HashSet<nint>();
            var deadline = DateTime.UtcNow + WaitForWindows;
            while (waiting.Count > 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(250);
                foreach (var item in waiting.ToArray())
                {
                    var found = tracker.Snapshot.FirstOrDefault(w => w.MatchesTarget(item.Window.Target) && !item.Before.Contains(w.Handle) && !claimed.Contains(w.Handle));
                    if (found is null) continue;
                    claimed.Add(found.Handle);
                    waiting.Remove(item);
                    outcomes.Add(new(item.Window, await PlaceAsync(found.Handle, item.Window, displays)));
                }
            }
            foreach (var (window, _) in waiting) outcomes.Add(new(window, WorkspaceStep.NoWindow));
            return outcomes;
        }
        finally { _running = false; }
    }

    private static bool Start(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            AppLog.Write("Workspace: could not start " + AppName(target) + ": " + ex.Message);
            return false;
        }
    }

    /// <summary>Puts the window on its saved display and place. Programs often move their own window just after it opens, so it is done twice.</summary>
    private static async Task<WorkspaceStep> PlaceAsync(nint window, WorkspaceWindow saved, Display[] displays)
    {
        var display = displays.FirstOrDefault(d => d.Key == saved.Display);
        if (display.Handle == 0) display = displays.FirstOrDefault(d => d.Primary);
        if (display.Handle == 0 && displays.Length > 0) display = displays[0];
        if (display.Handle == 0) return WorkspaceStep.CouldNotMove;
        try
        {
            for (var pass = 0; pass < 2; pass++)
            {
                if (pass == 1) await Task.Delay(400);
                if (!WindowPlacement.IsWindow(window)) return WorkspaceStep.NoWindow;
                WindowMover.SharedMovedByPerson(window);
                if (WindowPlacement.IsZoomed(window)) WindowPlacement.Restore(window);
                Displays.Move(window, Pixels(saved, display.Work));
                if (saved.Maximized) WindowPlacement.Maximize(window);
            }
            return WorkspaceStep.Placed;
        }
        catch (Win32Exception ex)
        {
            AppLog.Write("Workspace: could not move a window: " + ex.Message);   // for example a program running as administrator
            return WorkspaceStep.CouldNotMove;
        }
    }
}
