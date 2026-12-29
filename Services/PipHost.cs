using System.Globalization;
using System.Text;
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
    /// <summary>A full-screen app is in front.</summary>
    bool FullScreen { get; }
    IDisposable WatchPause(Action changed);
    /// <summary>A window showing <paramref name="source"/>, or null when Windows gives no picture of it.</summary>
    IPipView? Create(nint source, PipCorner corner);
    void Report(string key, string? title);
    /// <summary>Runs it once what is already waiting has been handled.</summary>
    void Later(Action action);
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
    private readonly List<string> _lost = []; // closed sources not told yet

    internal IReadOnlyList<IPipView> Items => _items;

    private const int TitleLength = 14; // narrow characters: with the words after it, what the dock's one-line card holds

    /// <summary>
    /// A title short enough that the words after it stay in sight: cut by whole characters, so that no letter or emoji is broken.
    /// A direction mark keeps its dots and brackets on their side in a note that reads the other way.
    /// </summary>
    internal static string Short(string title)
    {
        var whole = StringInfo.GetTextElementEnumerator(title);
        for (var room = TitleLength; whole.MoveNext();)
        {
            // Chinese, Japanese and Korean characters take about two places.
            room -= title[whole.ElementIndex] is >= '\u1100' and <= '\u115F' or >= '\u2E80' and <= '\uD7A3' or >= '\uD840' and <= '\uD8BF'
                or >= '\uF900' and <= '\uFAFF' or >= '\uFF00' and <= '\uFF60' ? 2 : 1;
            if (room >= 0) continue;
            title = title[..whole.ElementIndex].TrimEnd() + "\u2026";
            break;
        }
        if (title.Length == 0) return title;
        var first = title.EnumerateRunes().FirstOrDefault(Rune.IsLetter).Value;
        var mark = first is >= 0x0590 and <= 0x08FF or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF ? "\u200F" : "\u200E";
        return (char.IsLetter(title[0]) ? "" : mark) + title + (char.IsLetterOrDigit(title[^1]) ? "" : mark);
    }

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
        _lost.Add(Short(view.Title));
        if (_lost.Count == 1) system.Later(TellLost);
        view.Close();
    }

    /// <summary>One note for all that closed together: a note replaces the one before it.</summary>
    private void TellLost()
    {
        // Nobody asked for this note, so it does not come over a game or a video: it is dropped.
        if (!system.FullScreen) system.Report(_lost.Count == 1 ? "Pip_SourceClosed" : "Pip_SourcesClosed", string.Join(", ", _lost));
        _lost.Clear();
    }
}
