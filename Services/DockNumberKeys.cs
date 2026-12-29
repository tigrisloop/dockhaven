using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>Win+<paramref name="Number"/> was pressed; with Shift it asks for a new window.</summary>
internal readonly record struct NumberKey(int Number, bool NewWindow);

/// <summary>
/// Win+1 to Win+9 open what stands at that place on the dock, while the dock replaces the taskbar. It listens through
/// <see cref="InputHooks"/> only then. A press that names a place is kept from Windows together with its repeats and its
/// release, also when the switch goes off while the digit is held: the hook goes with that release. Every other key is left
/// alone.
/// </summary>
internal sealed class DockNumberKeys : IDisposable
{
    private const ushort MenuMask = 0xE8;
    private const int Shift = 0x10, Ctrl = 0x11, Alt = 0x12;

    private readonly InputHooks _hooks;
    private readonly Func<int, bool> _isDown;
    private readonly Func<WindowsStartKey.Input[], uint> _send;
    private readonly Func<bool> _blocked;
    private readonly Action<NumberKey, DockApp> _pressed;
    private readonly Action<Action> _ui;
    private readonly object _gate = new(); // a press being taken and a switch on the window thread do not cross
    private IDisposable? _listening; // window thread only
    private volatile DockApp[] _targets = [];
    private bool _on; // new presses are taken
    private int _kept; // a bit for each digit whose press was kept

    /// <param name="blocked">The keys stay Windows' now (full screen, lock, display off). Asked on the hook thread: memory only.</param>
    /// <param name="pressed">Called on the hook thread with what stands at that place: queue the work and return.</param>
    /// <param name="ui">Queues onto the window thread.</param>
    internal DockNumberKeys(InputHooks? hooks, Func<int, bool> isDown, Func<WindowsStartKey.Input[], uint> send, Func<bool> blocked,
        Action<NumberKey, DockApp> pressed, Action<Action> ui)
    {
        _hooks = hooks ?? InputHooks.Shared;
        (_isDown, _send, _blocked, _pressed, _ui) = (isDown, send, blocked, pressed, ui);
    }

    /// <summary>Only while switched on and the dock stands in for the taskbar; with the taskbar kept, Win+number is Windows'.</summary>
    internal static bool Wanted(NumberKeysSettings? settings, bool replacingTaskbar) => settings?.Enabled == true && replacingTaskbar;

    /// <summary>A group, a workspace, a folder or a web page: opening it is all there is, Shift has no new window to ask for.</summary>
    internal static bool OnlyOpens(DockApp app) => app.IsCustomShortcut
        && !app.ExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !InstalledApp.IsShellTarget(app.ExecutablePath);

    /// <summary>What has a number now, the first one for Win+1. The window thread swaps the whole array and never changes it.</summary>
    internal DockApp[] Targets { set => _targets = value; }

    /// <summary>Switched on: new presses are taken.</summary>
    internal bool On => _on;

    /// <summary>Off means no new press, and no hook once no kept digit is still held.</summary>
    internal void Listen(bool on)
    {
        lock (_gate) _on = on;
        if (!on) LeaveWhenIdle();
        else if (_listening is null)
        {
            _kept = 0;
            _listening = _hooks.Keyboard(OnKey);
        }
    }

    /// <summary>The input session was reset (a lock, a dark display): the releases of the held digits never arrive.</summary>
    internal void Reset()
    {
        lock (_gate) _kept = 0;
        LeaveWhenIdle();
    }

    public void Dispose()
    {
        Listen(false);
        Reset();
    }

    // Outside the lock: leaving waits for the hook thread.
    private void LeaveWhenIdle()
    {
        lock (_gate)
            if (_on || _kept != 0) return;
        _listening?.Dispose();
        _listening = null;
    }

    // On the hook thread. A kept key never counts as down for Windows, so its repeats are told by what was kept.
    private bool OnKey(in HookKey key)
    {
        var number = Number(key);
        if (number == 0) return false;
        var bit = 1 << number;
        lock (_gate)
        {
            if ((_kept & bit) == 0) return !key.Up && Take(key, bit);
            if (!key.Up) return true; // the key repeats, also after the Windows key was tapped again
            _kept &= ~bit;
            if (_on || _kept != 0) return true;
        }
        _ui(LeaveWhenIdle);
        return true;
    }

    private bool Take(in HookKey key, int bit)
    {
        if (!_on || _isDown((int)key.Vk)) return false; // a repeat of a press the app already has: it keeps the release too
        var windows = _isDown(WindowsStartKey.Left) || _isDown(WindowsStartKey.Right);
        var targets = _targets; // one look: the key map and the target come from the same list
        if (Map(key, windows, _isDown(Shift), _isDown(Ctrl) || _isDown(Alt), targets.Length) is not { } press || _blocked()) return false;
        // A key between the press and the release of the Windows key keeps Start closed. Windows does not see the digit, so it
        // gets one that does nothing. When that cannot be sent the key stays Windows' own.
        if (_send([WindowsStartKey.Key(MenuMask), WindowsStartKey.Key(MenuMask, WindowsStartKey.KeyUp)]) != 2) return false;
        _kept |= bit;
        _pressed(press, targets[press.Number - 1]);
        return true;
    }

    /// <summary>
    /// The key map. The key counts by its position on the digit row, not by what it types (a row may need Shift for its digits);
    /// the number pad is another row. Null when the key is not ours: then Windows and the app in front get it as always.
    /// </summary>
    internal static NumberKey? Map(in HookKey key, bool windows, bool shift, bool ctrlOrAlt, int places)
    {
        var number = Number(key);
        return number > 0 && number <= places && windows && !ctrlOrAlt ? new(number, shift) : null;
    }

    // Scan codes 2 to 10 are the keys of 1 to 9; with the extended flag they are other keys.
    private static int Number(in HookKey key) => (key.Flags & WindowsStartKey.Extended) == 0 && key.Scan is >= 2 and <= 10 ? (int)key.Scan - 1 : 0;

    /// <summary>
    /// What has a number: the pinned and running items in the order of the row's own flow, so Win+1 is the item the row begins
    /// with, also if the row is ever mirrored. <paramref name="runningFirst"/>: the running apps stand before the pins.
    /// </summary>
    internal static DockApp[] Numbered(IEnumerable<DockApp> pinned, IEnumerable<DockApp> running, bool runningFirst) =>
        [.. (runningFirst ? running.Concat(pinned) : pinned.Concat(running)).Where(app => !app.IsLayoutItem).Take(9)];

    /// <summary>
    /// The button of <paramref name="target"/> among <paramref name="row"/>, the dock's buttons now: the same item, or the one
    /// that took its place (a running app pinned meanwhile). Null when it left the dock: then nothing else is opened.
    /// </summary>
    internal static T? Find<T>(IEnumerable<T> row, Func<T, DockApp?> app, ICollection<DockApp> notCounted, DockApp target) where T : class
    {
        var counted = row.Where(item => app(item) is { } found && !notCounted.Contains(found)).ToList();
        return counted.FirstOrDefault(item => ReferenceEquals(app(item), target))
            ?? counted.FirstOrDefault(item => string.Equals(app(item)!.ExecutablePath, target.ExecutablePath, StringComparison.OrdinalIgnoreCase)
                && app(item)!.LaunchArguments == target.LaunchArguments);
    }
}
