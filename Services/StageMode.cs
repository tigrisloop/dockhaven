using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// Stage mode: on each display the window in front sits in the middle and up to six others wait as live thumbnails on one edge.
/// Windows are only moved with SetWindowPlacement and SetWindowPos; nothing is injected. The first place of every window is kept in
/// memory and in a recovery file, so leaving the mode (or the next start after a crash) puts each one back. Off, it holds nothing.
/// </summary>
internal sealed class StageMode
{
    internal static StageMode Shared { get; } = new();

    private const int OffscreenX = -24000;

    private sealed class Stage(Display display)
    {
        internal readonly Display Display = display;
        internal List<nint> Front = [];
        internal List<nint> Strip = [];
        internal StageStrip? Window;
    }

    private readonly Dictionary<nint, NativePlacement> _original = [];
    private readonly List<Stage> _stages = [];
    private NativeWindowTracker? _tracker;
    private bool _working;

    internal bool Active { get; private set; }
    internal event Action? ActiveChanged;

    private static string RecoveryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dockhaven", "stage-recovery.json");

    /// <summary>Starts or ends the mode. Returns a short note for the user (windows that were skipped, or why nothing happened).</summary>
    internal string? Toggle(App app)
    {
        if (Active) { Leave(); return null; }
        return Enter(app);
    }

    private string? Enter(App app)
    {
        if (app.Tracker is not { } tracker) return UiText.Get("StageNoTracker");
        _tracker = tracker;
        var snapshot = tracker.Snapshot;
        var skipped = 0;
        var displays = Displays.Read();
        var foreground = NativeWindowTracker.GetForegroundApplicationWindow();
        var eligible = new List<(nint Handle, nint Monitor)>();
        foreach (var window in snapshot)
        {
            if (!Eligible(window.Handle)) { skipped++; continue; }
            eligible.Add((window.Handle, Displays.MonitorFromWindow(window.Handle, 2)));
        }
        var edge = StageLayout.StripEdge(app.Prefs.Edge, UiText.Current.FlowDirection == FlowDirection.RightToLeft);
        foreach (var display in displays)
        {
            var onDisplay = eligible.Where(e => e.Monitor == display.Handle).Select(e => e.Handle).ToList();
            if (onDisplay.Count == 0) continue;
            var front = onDisplay.Contains(foreground) ? foreground : onDisplay[0];
            var (stageWindow, strip, left) = StageLayout.Plan(front, onDisplay);
            var stage = new Stage(display) { Front = [stageWindow], Strip = [.. strip] };
            foreach (var handle in stage.Front.Concat(stage.Strip)) Remember(handle);
            _stages.Add(stage);
            _ = left;
        }
        if (_stages.Count == 0) return UiText.Get("StageNothing");
        SaveRecovery();
        Active = true;
        tracker.WindowsChanged += WindowsChanged;
        tracker.ForegroundWindowChanged += ForegroundChanged;
        foreach (var stage in _stages) Arrange(stage, edge);
        ActiveChanged?.Invoke();
        return skipped > 0 ? UiText.Format("StageSkipped", skipped) : null;
    }

    internal void Leave()
    {
        if (!Active && _original.Count == 0) return;
        if (_tracker is not null)
        {
            _tracker.WindowsChanged -= WindowsChanged;
            _tracker.ForegroundWindowChanged -= ForegroundChanged;
        }
        foreach (var stage in _stages) { stage.Window?.Close(); stage.Window = null; }
        // The stage window was in front: restore the strip first and the front windows last so they end up on top.
        foreach (var (handle, placement) in _original.OrderBy(pair => _stages.Any(s => s.Front.Contains(pair.Key)) ? 1 : 0).ToList())
            Restore(handle, placement);
        _original.Clear();
        _stages.Clear();
        TryDelete();
        Active = false;
        ActiveChanged?.Invoke();
    }

    /// <summary>After a crash or a kill the windows may still be off screen: put them back (called once at start-up).</summary>
    internal static void RecoverAfterCrash()
    {
        try
        {
            if (!File.Exists(RecoveryPath)) return;
            var saved = FromJson(File.ReadAllText(RecoveryPath));
            foreach (var entry in saved.Take(64))
                if (IsWindow((nint)entry.Handle) && OwnerProcess((nint)entry.Handle) == entry.ProcessId && entry.Placement.Normal.Right > entry.Placement.Normal.Left)
                    Restore((nint)entry.Handle, entry.Placement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { AppLog.Write("Stage recovery: " + ex.Message); }
        TryDelete();
    }

    // ---- Moving windows ----

    private static bool Eligible(nint window)
    {
        if (!IsWindow(window) || !IsWindowVisible(window) || IsIconic(window)) return false;
        if (OwnerProcess(window) == Environment.ProcessId) return false;
        if (NativeWindowTracker.IsElevated(window) || NativeWindowTracker.IsExternalFullScreen(window)) return false;
        return GetWindow(window, 4 /* GW_OWNER */) == 0; // dialogs belong to another window and stay with it
    }

    private void Remember(nint window)
    {
        var placement = new NativePlacement { Length = Marshal.SizeOf<NativePlacement>() };
        if (GetWindowPlacement(window, ref placement)) _original[window] = placement;
    }

    private static void Restore(nint window, NativePlacement placement)
    {
        if (!IsWindow(window)) return;
        placement.Length = Marshal.SizeOf<NativePlacement>();
        SetWindowPlacement(window, ref placement);
    }

    private void Arrange(Stage stage, Edge edge)
    {
        var (strip, area, slots) = StageLayout.Compute(stage.Display.Work, edge, stage.Strip.Count);
        // The front windows: one is centred at its own size; a group is tiled side by side.
        var tiles = stage.Front.Count == 1 ? [StageLayout.CenterIn(area, Size(stage.Front[0]).Width, Size(stage.Front[0]).Height)] : StageLayout.Group(area, stage.Front.Count);
        for (var i = 0; i < stage.Front.Count; i++) Place(stage.Front[i], tiles[i]);
        foreach (var handle in stage.Strip) Park(handle);
        stage.Window?.Close();
        stage.Window = new StageStrip(strip, slots, stage.Strip, index => Swap(stage, edge, index), (index, x, y) => Group(stage, edge, index, x, y), area);
        if (stage.Front.Count > 0) SetForegroundWindow(stage.Front[0]);
    }

    private (int Width, int Height) Size(nint window)
    {
        var placement = _original.TryGetValue(window, out var kept) ? kept : default;
        var width = placement.Normal.Right - placement.Normal.Left;
        var height = placement.Normal.Bottom - placement.Normal.Top;
        return width > 100 && height > 100 ? (width, height) : (1100, 700);
    }

    private static void Place(nint window, Int32Rect rect)
    {
        var placement = new NativePlacement { Length = Marshal.SizeOf<NativePlacement>(), ShowCommand = 1 /* SW_SHOWNORMAL */, Normal = new NativeRect(rect.X, rect.Y, rect.X + rect.Width, rect.Y + rect.Height) };
        SetWindowPlacement(window, ref placement);
    }

    /// <summary>A strip window keeps running (so its thumbnail is live) but sits outside every display, as Windows does with a minimised window.</summary>
    private void Park(nint window)
    {
        var (width, height) = Size(window);
        var placement = new NativePlacement { Length = Marshal.SizeOf<NativePlacement>(), ShowCommand = 4 /* SW_SHOWNOACTIVATE */, Normal = new NativeRect(100, 100, 100 + width, 100 + height) };
        SetWindowPlacement(window, ref placement); // makes it a normal window first (placement is kept inside a display)
        SetWindowPos(window, 0, OffscreenX, 0, 0, 0, 0x0001 | 0x0004 | 0x0010); // SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE: SetWindowPos may leave every display
    }

    private void Swap(Stage stage, Edge edge, int index)
    {
        if (_working || index < 0 || index >= stage.Strip.Count) return;
        _working = true;
        try
        {
            var chosen = stage.Strip[index];
            stage.Strip.RemoveAt(index);
            stage.Strip.InsertRange(index, stage.Front);
            stage.Front = [chosen];
            Arrange(stage, edge);
        }
        finally { _working = false; }
    }

    /// <summary>Dropping a thumbnail on the stage adds that window to the group shown there.</summary>
    private void Group(Stage stage, Edge edge, int index, int x, int y)
    {
        if (_working || index < 0 || index >= stage.Strip.Count || stage.Front.Count >= 3) return;
        _working = true;
        try
        {
            var joined = stage.Strip[index];
            stage.Strip.RemoveAt(index);
            stage.Front.Add(joined);
            Arrange(stage, edge);
        }
        finally { _working = false; }
    }

    // ---- Following the desktop ----

    private void ForegroundChanged(nint window)
    {
        if (!Active || _working || window == 0) return;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!Active || _working) return;
            var edge = StageLayout.StripEdge(((App)Application.Current).Prefs.Edge, UiText.Current.FlowDirection == FlowDirection.RightToLeft);
            foreach (var stage in _stages)
            {
                var index = stage.Strip.IndexOf(window);
                if (index >= 0) { Swap(stage, edge, index); return; }
                if (stage.Front.Contains(window) || !Eligible(window) || Displays.MonitorFromWindow(window, 2) != stage.Display.Handle) continue;
                // A new window opened on this display: it takes the stage and the old front goes to the strip (the oldest strip window is let go).
                Remember(window);
                SaveRecovery();
                stage.Strip.InsertRange(0, stage.Front);
                stage.Front = [window];
                while (stage.Strip.Count > StageLayout.MaxSlots) { var out_ = stage.Strip[^1]; stage.Strip.RemoveAt(stage.Strip.Count - 1); if (_original.Remove(out_, out var placement)) Restore(out_, placement); }
                _working = true;
                try { Arrange(stage, edge); } finally { _working = false; }
                return;
            }
        });
    }

    private void WindowsChanged(object? sender, IReadOnlyList<TrackedWindow> windows)
    {
        if (!Active) return;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!Active || _working) return;
            var edge = StageLayout.StripEdge(((App)Application.Current).Prefs.Edge, UiText.Current.FlowDirection == FlowDirection.RightToLeft);
            foreach (var stage in _stages)
            {
                var gone = stage.Front.Concat(stage.Strip).Where(h => !IsWindow(h)).ToList();
                if (gone.Count == 0) continue;
                foreach (var handle in gone) { stage.Front.Remove(handle); stage.Strip.Remove(handle); _original.Remove(handle); }
                if (stage.Front.Count == 0 && stage.Strip.Count > 0) { stage.Front = [stage.Strip[0]]; stage.Strip.RemoveAt(0); }
                _working = true;
                try { Arrange(stage, edge); } finally { _working = false; }
            }
            if (_stages.All(s => s.Front.Count == 0)) Leave();
        });
    }

    // ---- Recovery file ----

    internal sealed record Saved(long Handle, int ProcessId, NativePlacement Placement);

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    internal static string ToJson(IEnumerable<Saved> entries) => JsonSerializer.Serialize(entries.ToList(), Json);
    internal static List<Saved> FromJson(string json) => JsonSerializer.Deserialize<List<Saved>>(json, Json) ?? [];

    private void SaveRecovery()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RecoveryPath)!);
            File.WriteAllText(RecoveryPath, ToJson(_original.Select(pair => new Saved(pair.Key, OwnerProcess(pair.Key), pair.Value))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write("Stage recovery file: " + ex.Message); }
    }

    private static void TryDelete()
    {
        try { File.Delete(RecoveryPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static int OwnerProcess(nint window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return (int)pid;
    }

    // ---- Windows ----

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect(int left, int top, int right, int bottom)
    {
        public int Left = left, Top = top, Right = right, Bottom = bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePlacement
    {
        public int Length, Flags, ShowCommand;
        public int MinX, MinY, MaxX, MaxY;
        public NativeRect Normal;
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowPlacement(nint window, ref NativePlacement placement);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPlacement(nint window, ref NativePlacement placement);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(nint window);
}
