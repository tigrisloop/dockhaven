using System.Windows;

namespace Dockhaven.Services;

internal enum PipState { Live, Minimized, Hidden, Asleep }

/// <summary>One picture-in-picture window, as the host sees it.</summary>
internal interface IPipView
{
    nint Source { get; }
    string Title { get; }
    PipCorner Corner { get; }
    bool ClickThrough { get; set; }
    /// <summary>How opaque the window is, in percent.</summary>
    int Alpha { get; set; }
    /// <summary>The part of the source that is shown, as shares of its rectangle; null is the whole window.</summary>
    Rect? Area { get; set; }
    /// <summary>Raised once, however the window was closed.</summary>
    event Action? Gone;
    void Update(PipState state);
    void MoveTo(PipCorner corner);
    void Close();
}

/// <summary>What the host asks of Windows.</summary>
internal interface IPipSystem
{
    bool Exists(nint window);
    bool Minimized(nint window);
    bool Shown(nint window);
    /// <summary>The session is locked or the display is off.</summary>
    bool Paused { get; }
    IDisposable WatchPause(Action changed);
    /// <summary>A window showing <paramref name="source"/>, or null when Windows gives no picture of it.</summary>
    IPipView? Create(nint source, PipCorner corner);
    void Report(string key, string? title);
}

/// <summary>
/// The pinned windows. Nothing is saved: they are gone after a restart. Window events and the lock state are heard only while at
/// least one window is pinned.
/// </summary>
internal sealed class PipHost(WindowEvents events, IPipSystem system)
{
    internal const int Limit = 4; // one for each corner

    private readonly List<IPipView> _items = [];
    private readonly List<IDisposable> _listening = [];

    internal IReadOnlyList<IPipView> Items => _items;

    internal IPipView? Find(nint source) => _items.FirstOrDefault(view => view.Source == source);

    internal IPipView? Open(nint source)
    {
        if (Find(source) is { } pinned) return pinned;
        if (_items.Count >= Limit)
        {
            system.Report("Pip_Limit", null);
            return null;
        }
        if (source == 0 || !system.Exists(source) || !Listen() || system.Create(source, PipGeometry.NextCorner(_items.Select(v => v.Corner))) is not { } view)
        {
            StopWhenEmpty();
            system.Report("Pip_Failed", null);
            return null;
        }
        _items.Add(view);
        view.Gone += () =>
        {
            _items.Remove(view);
            StopWhenEmpty();
        };
        Look(view);
        return view;
    }

    internal void Toggle(nint source)
    {
        if (Find(source) is { } pinned) Close(pinned);
        else Open(source);
    }

    internal void Close(IPipView view) => view.Close();

    internal void SetClickThrough(IPipView view, bool on)
    {
        view.ClickThrough = on;
        if (on) system.Report("Pip_ClickHint", null);
    }

    /// <summary>The way back from anywhere: while any window lets clicks through, all of them take clicks again.</summary>
    internal void ToggleClickThrough()
    {
        if (_items.Count == 0)
        {
            system.Report("Pip_None", null);
            return;
        }
        var on = !_items.Any(view => view.ClickThrough);
        foreach (var view in _items) view.ClickThrough = on;
        if (on) system.Report("Pip_ClickHint", null);
    }

    private bool Listen()
    {
        if (_listening.Count > 0) return true;
        foreach (var (first, last) in new[]
                 {
                     (WindowEvents.Destroy, WindowEvents.Hide), (WindowEvents.Foreground, WindowEvents.Foreground),
                     (WindowEvents.MinimizeStart, WindowEvents.MinimizeEnd), (WindowEvents.LocationChange, WindowEvents.LocationChange)
                 })
        {
            if (events.Listen(first, last, Heard) is not { } hook)
            {
                Stop();
                return false;
            }
            _listening.Add(hook);
        }
        _listening.Add(system.WatchPause(LookAtAll));
        return true;
    }

    private void StopWhenEmpty()
    {
        if (_items.Count == 0) Stop();
    }

    private void Stop()
    {
        foreach (var listener in _listening) listener.Dispose();
        _listening.Clear();
    }

    private void Heard(WindowEvent e)
    {
        // A process that is killed may end without its destroy event: whatever comes to the front, look whether all sources exist.
        if (e.Kind == WindowEvents.Foreground)
            foreach (var view in _items.Where(view => !system.Exists(view.Source)).ToArray()) Lost(view);
        else if (Find(e.Window) is { } view)
        {
            if (e.Kind == WindowEvents.Destroy) Lost(view);
            else Look(view);
        }
    }

    private void LookAtAll()
    {
        foreach (var view in _items.ToArray()) Look(view);
    }

    private void Look(IPipView view)
    {
        if (!system.Exists(view.Source)) Lost(view);
        else view.Update(system.Paused ? PipState.Asleep
            : system.Minimized(view.Source) ? PipState.Minimized
            : system.Shown(view.Source) ? PipState.Live : PipState.Hidden);
    }

    private void Lost(IPipView view)
    {
        system.Report("Pip_SourceClosed", view.Title);
        view.Close();
    }
}
