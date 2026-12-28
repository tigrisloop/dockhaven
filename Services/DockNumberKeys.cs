using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>Win+<paramref name="Number"/> was pressed; with Shift it asks for a new window.</summary>
internal readonly record struct NumberKey(int Number, bool NewWindow);

/// <summary>
/// Win+1 to Win+9 open what stands at that place on the dock, while the dock replaces the taskbar. It listens through
/// <see cref="InputHooks"/> only then. A press that names a place is kept from Windows together with its release; every
/// other key is left alone.
/// </summary>
internal sealed class DockNumberKeys : IDisposable
{
    private const ushort MenuMask = 0xE8;
    private const int Shift = 0x10, Ctrl = 0x11, Alt = 0x12;

    private readonly InputHooks _hooks;
    private readonly Func<int, bool> _isDown;
    private readonly Func<WindowsStartKey.Input[], uint> _send;
    private readonly Func<bool> _blocked;
    private readonly Action<NumberKey> _pressed;
    private IDisposable? _listening;
    private volatile int _places;
    private int _kept; // a bit for each digit whose press was kept (hook thread only)

    /// <param name="blocked">The keys stay Windows' now (full screen, lock, display off). Asked on the hook thread: memory only.</param>
    /// <param name="pressed">Called on the hook thread: queue the work and return.</param>
    internal DockNumberKeys(InputHooks? hooks, Func<int, bool> isDown, Func<WindowsStartKey.Input[], uint> send, Func<bool> blocked,
        Action<NumberKey> pressed)
    {
        _hooks = hooks ?? InputHooks.Shared;
        (_isDown, _send, _blocked, _pressed) = (isDown, send, blocked, pressed);
    }

    /// <summary>Only while switched on and the dock stands in for the taskbar; with the taskbar kept, Win+number is Windows'.</summary>
    internal static bool Wanted(NumberKeysSettings? settings, bool replacingTaskbar) => settings?.Enabled == true && replacingTaskbar;

    /// <summary>A group, a workspace, a folder or a web page: opening it is all there is, Shift has no new window to ask for.</summary>
    internal static bool OnlyOpens(DockApp app) => app.IsCustomShortcut
        && !app.ExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !InstalledApp.IsShellTarget(app.ExecutablePath);

    /// <summary>How many things on the dock have a number now.</summary>
    internal int Places { set => _places = value; }

    /// <summary>Off means no hook.</summary>
    internal void Listen(bool on)
    {
        if (on == (_listening is not null)) return;
        if (on)
        {
            _kept = 0;
            _listening = _hooks.Keyboard(OnKey);
        }
        else
        {
            _listening!.Dispose();
            _listening = null;
        }
    }

    public void Dispose() => Listen(false);

    // On the hook thread. A kept key never counts as down for Windows, so repeats are told by what was kept.
    private bool OnKey(in HookKey key)
    {
        if (key.Vk is WindowsStartKey.Left or WindowsStartKey.Right)
        {
            // A new press of the Windows key starts over: a release lost to a lock or a Windows prompt is not waited for.
            if (!key.Up && !_isDown((int)key.Vk)) _kept = 0;
            return false;
        }

        var number = Number(key);
        if (number == 0) return false;
        var bit = 1 << number;
        if (key.Up)
        {
            var kept = (_kept & bit) != 0;
            _kept &= ~bit;
            return kept;
        }

        if ((_kept & bit) != 0) return true; // the key repeats
        if (_isDown((int)key.Vk)) return false; // a repeat of a press the app already has: it keeps the release too
        var windows = _isDown(WindowsStartKey.Left) || _isDown(WindowsStartKey.Right);
        if (Map(key, windows, _isDown(Shift), _isDown(Ctrl) || _isDown(Alt), _places) is not { } press || _blocked()) return false;
        // A key between the press and the release of the Windows key keeps Start closed. Windows does not see the digit, so it
        // gets one that does nothing. When that cannot be sent the key stays Windows' own.
        if (_send([WindowsStartKey.Key(MenuMask), WindowsStartKey.Key(MenuMask, WindowsStartKey.KeyUp)]) != 2) return false;
        _kept |= bit;
        _pressed(press);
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
    /// What has <paramref name="number"/> among <paramref name="row"/>, the dock's buttons in the order they stand. A mirrored
    /// (right-to-left) row starts at the right, so its numbers do too.
    /// </summary>
    internal static T? Place<T>(IEnumerable<T> row, Func<T, DockApp?> app, ICollection<DockApp> notCounted, int number) where T : class =>
        row.Where(item => app(item) is { IsLayoutItem: false } found && !notCounted.Contains(found)).ElementAtOrDefault(number - 1);

    /// <summary>How many places the dock's pinned and running items take.</summary>
    internal static int Count(IEnumerable<DockApp> apps) => apps.Count(app => !app.IsLayoutItem);
}
