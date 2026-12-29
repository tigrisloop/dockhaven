using System.Runtime.InteropServices;
using System.Windows.Interop;
using Dockhaven.Models;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// Holds the global shortcuts for the whole app (the full dock and the compact one): it registers the rows of
/// <see cref="ShortcutActions"/> that work under the current settings and follows every change. Nothing polls and nothing hooks the
/// keyboard: Windows sends one message when registered keys are pressed.
/// </summary>
internal sealed class ShortcutHost : IDisposable
{
    private const int FirstId = 0xB100, ProbeId = 0xB0FF;

    private readonly Func<DockSettings> _settings;
    private readonly Func<bool> _fullDock;
    private readonly Func<int, KeyChord, bool> _register;
    private readonly Action<int> _unregister;
    private readonly Action<ShortcutAction, KeyChord> _taken;
    private readonly Dictionary<int, KeyChord> _held = [];
    private readonly HashSet<string> _failed = [], _yielded = [];
    private readonly Func<Func<KeyChord, bool>> _fancyZones;
    private HwndSource? _window;
    private bool _paused, _disposed;
    private Action<string>? _box;

    /// <summary>The owner calls <see cref="Sync"/> after every change. <paramref name="taken"/> tells the user that keys they switched on belong to someone else.</summary>
    internal ShortcutHost(Func<DockSettings> settings, Func<bool> fullDock, Func<int, KeyChord, bool> register, Action<int> unregister,
        Action<ShortcutAction, KeyChord> taken, Func<Func<KeyChord, bool>>? fancyZones = null)
    {
        _fancyZones = fancyZones ?? FancyZones.Now;
        _settings = settings;
        _fullDock = fullDock;
        _register = register;
        _unregister = unregister;
        _taken = taken;
        Sync();
    }

    /// <summary>The host of the running app, on a message-only window of its own.</summary>
    internal static ShortcutHost Start(App app)
    {
        var window = new HwndSource(new HwndSourceParameters("Dockhaven shortcuts") { ParentWindow = -3 /* HWND_MESSAGE */, WindowStyle = 0 });
        var host = new ShortcutHost(() => app.FeaturePreferences.Current, () => app.FeatureDock is not null,
            (id, chord) => RegisterHotKey(window.Handle, id, chord.Modifiers | 0x4000 /* MOD_NOREPEAT */, (uint)chord.Key),
            id => UnregisterHotKey(window.Handle, id),
            (action, chord) => Ui.ShowHud(action.Switch?.Icon ?? "IconKeyboard", UiText.Format("HotkeysTaken", chord.Display)))
        { _window = window };
        app.FeaturePreferences.Changed += (_, _) => host.Sync(); // does nothing once the host is disposed
        window.AddHook((nint _, int message, nint wParam, nint _, ref bool handled) =>
        {
            if (message == 0x0312 /* WM_HOTKEY */ && host.ActionOf((int)wParam) is { } action)
            {
                handled = true;
                action.Run(app);
            }
            return 0;
        });
        return host;
    }

    /// <summary>The rows whose keys Windows would not give: another app (or Windows) has them.</summary>
    internal IReadOnlyCollection<string> Failed => _failed;

    /// <summary>A window with keys of its own (the Mars box) is open: they are registered until it closes, and go to it.</summary>
    internal void OpenBox(Action<string> box)
    {
        _box = box;
        Sync();
    }

    /// <summary>Releases them. A box that has been replaced by a newer one changes nothing.</summary>
    internal void CloseBox(Action<string> box)
    {
        if (_box != box) return;
        _box = null;
        Sync();
    }

    /// <summary>One of the box's own keys was pressed.</summary>
    internal void BoxKey(string id) => _box?.Invoke(id);

    /// <summary>The window commands whose keys were left to PowerToys FancyZones when the shortcuts were last registered.</summary>
    internal IReadOnlyCollection<string> LeftToFancyZones => _yielded;

    internal ShortcutAction? ActionOf(int id) => _held.ContainsKey(id) ? ShortcutActions.All[id - FirstId] : null;

    /// <summary>Makes what is registered match the settings. Keys that were refused are tried again.</summary>
    internal void Sync()
    {
        if (_disposed) return;
        var wanted = new Dictionary<int, ShortcutBinding>();
        if (!_paused)
        {
            _yielded.Clear();
            Func<KeyChord, bool>? fancyZones = null; // looked for only when a window command has keys
            foreach (var row in ShortcutActions.Resolve(_settings(), _fullDock()))
            {
                if (!row.Active || row.Action.BoxKey && _box is null) continue;
                if (row.Action.YieldsToFancyZones && (fancyZones ??= _fancyZones())(row.Chord!.Value)) _yielded.Add(row.Action.Id);
                else wanted[FirstId + Index(row.Action)] = row;
            }
        }
        // While the box is open its keys go to it, also from a shortcut that has the same ones the rest of the time.
        var boxKeys = wanted.Values.Where(row => row.Action.BoxKey).Select(row => row.Chord).ToHashSet();
        foreach (var (id, row) in wanted.ToArray())
            if (!row.Action.BoxKey && boxKeys.Contains(row.Chord)) wanted.Remove(id);
        // First every release, then every registration: two rows may have swapped their keys.
        foreach (var (id, chord) in _held.ToArray())
            if (!wanted.TryGetValue(id, out var row) || row.Chord != chord) Release(id);
        var failed = new HashSet<string>(_failed);
        _failed.Clear();
        foreach (var (id, row) in wanted.OrderByDescending(pair => pair.Value.Custom))
        {
            if (_held.ContainsKey(id)) continue;
            var chord = row.Chord!.Value;
            if (_register(id, chord)) _held[id] = chord;
            else
            {
                _failed.Add(row.Action.Id);
                if (!failed.Contains(row.Action.Id) && (row.Action.Switch is { Gates: true } || row.Action.While is not null)) _taken(row.Action, chord);
            }
        }
        if (_paused) _failed.UnionWith(failed); // nothing was tried: the rows keep what they said
    }

    private static int Index(ShortcutAction action)
    {
        for (var i = 0; ; i++)
            if (ShortcutActions.All[i] == action) return i;
    }

    private void Release(int id)
    {
        _unregister(id);
        _held.Remove(id);
    }

    /// <summary>While a shortcut is being recorded Dockhaven's own are released, so the keys reach the recorder.</summary>
    internal void Pause()
    {
        if (_paused) return;
        _paused = true;
        Sync();
    }

    internal void Resume()
    {
        if (!_paused) return;
        _paused = false;
        Sync();
    }

    /// <summary>Whether Windows would give these keys now: registers them and lets them go at once.</summary>
    internal bool IsFree(KeyChord chord)
    {
        if (_held.ContainsValue(chord)) return true;
        if (!_register(ProbeId, chord)) return false;
        _unregister(ProbeId);
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var id in _held.Keys.ToArray()) Release(id);
        _window?.Dispose();
        _window = null;
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
