using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>A tap of either Windows key opens Dockhaven's Start. Listens through <see cref="InputHooks"/> only while that is wanted.</summary>
internal sealed class WindowsStartKey : IDisposable
{
    internal const ushort Left = 0x5B, Right = 0x5C;
    internal const uint Extended = 1, KeyUp = 2;
    private const ushort MenuMask = 0xE8;
    internal const uint InputMarker = 0x5149444B;
    private readonly Dispatcher _dispatcher;
    private readonly Func<bool> _enabled;
    private readonly Action _open;
    private readonly InputHooks _hooks;
    private readonly Func<Input[], uint> _send;
    private readonly Func<int, bool> _isDown;
    private IDisposable? _listening;
    private ushort _candidate;

    internal WindowsStartKey(Dispatcher dispatcher, Func<bool> enabled, Action open, bool on = true, InputHooks? hooks = null,
        Func<Input[], uint>? send = null, Func<int, bool>? isDown = null)
    {
        _dispatcher = dispatcher;
        _enabled = enabled;
        _open = open;
        _hooks = hooks ?? InputHooks.Shared;
        _send = send ?? Send;
        _isDown = isDown ?? IsDown;
        Listen(on);
    }

    /// <summary>Off means no hook: with Windows' own Start chosen there is nothing to listen for.</summary>
    internal void Listen(bool on)
    {
        if (on == (_listening is not null)) return;
        if (on)
        {
            _candidate = 0;
            _listening = _hooks.Keyboard(OnKey);
        }
        else
        {
            _listening!.Dispose();
            _listening = null;
        }
    }

    // On the hook thread. The host already keeps Dockhaven's own input away, and shows every key, swallowed or not.
    private bool OnKey(in HookKey key)
    {
        if (!IsTap((ushort)key.Vk, key.Up) || !_enabled()) return false;
        // Mask the shell's Win tap, then deliver the release so Win never stays held.
        if (_send([Key(MenuMask), Key(MenuMask, KeyUp), Key((ushort)key.Vk, Extended | KeyUp, key.Scan)]) != 3) return false;
        _dispatcher.BeginInvoke(_open);
        return true;
    }

    private bool IsTap(ushort key, bool up)
    {
        if (up)
        {
            if (key is not (Left or Right)) return false;
            var tap = _candidate == key;
            _candidate = 0;
            return tap;
        }

        if (_candidate == key) return false;
        _candidate = key is Left or Right &&
            !_isDown(key) && !_isDown(key == Left ? Right : Left) &&
            !_isDown(0x10) && !_isDown(0x11) && !_isDown(0x12) ? key : (ushort)0;
        return false;
    }

    private static bool IsDown(int key) => GetAsyncKeyState(key) < 0;

    public void Dispose() => Listen(false);

    internal static Input Key(ushort key, uint flags = 0, uint scan = 0, bool test = false) =>
        new() { Type = 1, Data = new() { Keyboard = new() { VirtualKey = key, Scan = (ushort)scan, Flags = flags, Extra = test ? 0u : InputMarker } } };

    internal static uint Send(Input[] input) => SendInput((uint)input.Length, input, Marshal.SizeOf<Input>());

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input { internal uint Type; internal InputData Data; }
    [StructLayout(LayoutKind.Explicit)]
    internal struct InputData
    {
        [FieldOffset(0)] internal KeyboardInput Keyboard;
        [FieldOffset(0)] internal MouseInput Mouse;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardInput { internal ushort VirtualKey, Scan; internal uint Flags, Time; internal nuint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput { internal int X, Y; internal uint Data, Flags, Time; internal nuint Extra; }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, [In] Input[] inputs, int size);
}
