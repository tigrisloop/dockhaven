using System.Runtime.InteropServices;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// Holding the Windows key (or the right Ctrl key) shows the shortcut sheet. It listens through <see cref="InputHooks"/> only
/// while the feature is on, and a timer runs only while the key is held. Two things are kept from Windows: Esc pressed while a
/// held sheet shows (it closes the sheet and reaches no app), and the release of a Windows key that showed the sheet, which is
/// masked and sent again, so neither Start menu opens and the key never stays down.
/// </summary>
internal sealed class ShortcutSheetHost : IDisposable
{
    private const uint RightCtrlKey = 0xA3, EscapeKey = 0x1B;
    private const ushort MenuMask = 0xE8;

    private readonly InputHooks _hooks;
    private readonly Func<int, bool> _isDown;
    private readonly Func<WindowsStartKey.Input[], uint> _send;
    private readonly Func<long> _clock;
    private readonly Action<int>? _arm; // a test's; null uses a timer of our own
    private readonly Func<bool> _blocked;
    private readonly Action<Action> _ui;
    private readonly Action<Func<bool>> _show;
    private readonly Action _letGo;
    private readonly Action _close;
    private readonly object _gate = new(); // the hook thread and the timer share the detector
    private HoldKeyDetector? _detector;
    private ShortcutSheetSettings? _applied;
    private IDisposable? _listening;
    private Timer? _timer;
    private volatile bool _windowsKey;
    private bool _escape; // its press was kept from Windows, so its repeats and its release are too, also when switched off

    /// <param name="blocked">No sheet now: a full-screen app, a locked session or a dark display.</param>
    /// <param name="ui">Queues onto the window thread, in order.</param>
    /// <param name="show">Shows the sheet; its argument says whether the key is still held.</param>
    /// <param name="letGo">The key was released or another shortcut used: close the sheet unless the person is in it.</param>
    /// <param name="close">Esc while the key is held: close the sheet, also one the person is in.</param>
    internal ShortcutSheetHost(InputHooks? hooks, Func<int, bool> isDown, Func<WindowsStartKey.Input[], uint> send, Func<long> clock,
        Action<int>? arm, Func<bool> blocked, Action<Action> ui, Action<Func<bool>> show, Action letGo, Action close)
    {
        _hooks = hooks ?? InputHooks.Shared;
        (_isDown, _send, _clock, _arm, _blocked, _ui, _show, _letGo, _close) = (isDown, send, clock, arm, blocked, ui, show, letGo, close);
    }

    /// <summary>The held Windows key has shown the sheet, so its release is not a tap (<see cref="WindowsStartKey"/> asks).</summary>
    internal bool TookWindowsKey => _windowsKey && _detector?.Took == true;

    /// <summary>Off means no hook, no thread and no timer.</summary>
    internal void Apply(ShortcutSheetSettings? settings)
    {
        var wanted = settings?.Enabled == true ? settings.Clean() : null;
        if (wanted == _applied) return;
        _applied = wanted;
        Restart();
        if (wanted is null)
        {
            _timer?.Dispose();
            _timer = null;
            Leave();
            return;
        }
        _listening ??= _hooks.Keyboard(OnKey);
    }

    /// <summary>The input session was reset (a lock): the releases of the keys held now never arrive.</summary>
    internal void Reset()
    {
        lock (_gate) _escape = false;
        Restart();
        _ui(Leave);
    }

    /// <summary>Forgets the hold in progress and closes a sheet that only the key keeps open.</summary>
    private void Restart()
    {
        lock (_gate)
        {
            var wasOn = _detector is not null;
            _windowsKey = _applied?.Key == ShortcutSheetSettings.WindowsKey;
            _detector = _applied is not { } on ? null
                : new(on.Key == ShortcutSheetSettings.RightCtrl ? [RightCtrlKey] : [WindowsStartKey.Left, WindowsStartKey.Right], on.HoldMs);
            if (wasOn) _ui(_letGo);
        }
    }

    public void Dispose()
    {
        Apply(null);
        lock (_gate) _escape = false;
        Leave();
    }

    // Switched off: the hook goes now, or with the release of an Esc that is still kept. On the window thread, outside the
    // lock: leaving waits for the hook thread.
    private void Leave()
    {
        lock (_gate)
            if (_applied is not null || _escape) return;
        _listening?.Dispose();
        _listening = null;
    }

    // On the hook thread: memory and the state of keys only.
    private bool OnKey(in HookKey key)
    {
        var vk = key.Vk;
        lock (_gate)
        {
            if (vk == EscapeKey)
            {
                // Only while the key that showed the sheet is really down: after a lost release Esc is the app's own. So is an
                // Esc that was down before (a kept one never counts as down): the app has its press and gets its release.
                if (!key.Up && _detector is { Shown: true } shown && _isDown((int)shown.Key) && !_isDown((int)EscapeKey))
                {
                    shown.Down(vk, 0, false, false); // ends what the hold shows; its release still counts as one
                    _escape = true;
                    _ui(_close);
                }
                if (_escape)
                {
                    _escape = !key.Up;
                    if (key.Up && _detector is null) _ui(Leave); // switched off while it was held
                    return true;
                }
            }
            if (_detector is not { } detector) return false;
            if (!key.Up)
            {
                var ours = _windowsKey ? vk is WindowsStartKey.Left or WindowsStartKey.Right : vk == RightCtrlKey;
                switch (detector.Down(vk, ours ? _clock() : 0, ours && _isDown((int)vk), ours && OtherModifier(vk)))
                {
                    case HoldStep.Wait: Arm(_applied!.HoldMs); break;
                    case HoldStep.Interrupted: _ui(_letGo); break;
                }
                return false;
            }
            if (detector.Up(vk) != HoldStep.LetGo) return false;
            _ui(_letGo);
            if (!_windowsKey) return false;
        }
        // As the Start key does it: mask the shell's tap, then deliver the release so Win never stays held.
        return _send([WindowsStartKey.Key(MenuMask), WindowsStartKey.Key(MenuMask, WindowsStartKey.KeyUp),
            WindowsStartKey.Key((ushort)vk, WindowsStartKey.Extended | WindowsStartKey.KeyUp, key.Scan)]) == 3;
    }

    // Shift, Alt, Ctrl and the Windows keys, without the one being pressed.
    private bool OtherModifier(uint vk) => _isDown(0x10) || _isDown(0x12) || _isDown(_windowsKey ? 0x11 : 0xA2)
        || vk != WindowsStartKey.Left && _isDown(WindowsStartKey.Left) || vk != WindowsStartKey.Right && _isDown(WindowsStartKey.Right);

    private void Arm(int ms)
    {
        if (_arm is not null) _arm(ms);
        else (_timer ??= new Timer(_ => Elapsed())).Change(ms, Timeout.Infinite);
    }

    /// <summary>The hold may have lasted long enough (on the timer's thread).</summary>
    internal void Elapsed()
    {
        // A held mouse button means the key is used with the mouse; asked outside the lock, the full-screen question takes a moment.
        var blocked = _isDown(1) || _isDown(2) || _isDown(4) || _blocked();
        lock (_gate)
        {
            if (_detector is not { } detector) return;
            var now = _clock();
            if (now < detector.Due)
            {
                Arm((int)(detector.Due - now));
                return;
            }
            var key = (int)detector.Key;
            // A key that is no longer down lost its release (a lock, a Windows prompt, a window with more rights).
            if (detector.Elapsed(now, _isDown(key), blocked)) Show(key);
        }
    }

    // A method of its own, so that only a shown sheet makes the closures.
    private void Show(int key) => _ui(() => _show(() => _isDown(key)));

    internal static bool IsDown(int key) => GetAsyncKeyState(key) < 0;

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
}
