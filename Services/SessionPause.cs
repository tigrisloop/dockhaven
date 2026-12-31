using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>True while the Windows session is locked or disconnected: nothing on the screen can be seen, so busy timers skip their work. Costs one event subscription.</summary>
internal static class SessionPause
{
    private static bool _locked, _displayOff;
    private static bool _paused;
    private static HwndSource? _window;
    private static bool _hooked;

    internal static bool Paused => _paused;

    /// <summary>The display is dimmed: it is still seen, so only decoration that costs power asks, on its own tick.</summary>
    internal static bool Dimmed { get; private set; }

    /// <summary>Raised on a thread-pool thread when the state changes.</summary>
    internal static event Action? Changed;

    private static void Set()
    {
        var now = _locked || _displayOff;
        if (now == _paused) return;
        _paused = now;
        Changed?.Invoke();
    }

    internal static void Start()
    {
        if (_hooked) return;
        _hooked = true;
        SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) _locked = true;
            else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) _locked = false;
            Set();
        };
        // The display going off or coming on arrives as a power-setting message (GUID_CONSOLE_DISPLAY_STATE); no polling.
        try
        {
            _window = new HwndSource(new HwndSourceParameters("DockhavenPower") { ParentWindow = new nint(-3), Width = 0, Height = 0 });
            _window.AddHook(Hook);
            var guid = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
            RegisterPowerSettingNotification(_window.Handle, ref guid, 0);
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException) { AppLog.Write("Display state notification: " + ex.Message); }
    }

    private static nint Hook(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int WmPowerBroadcast = 0x0218, PowerSettingChange = 0x8013;
        if (message == WmPowerBroadcast && (int)wParam == PowerSettingChange && lParam != 0)
        {
            // POWERBROADCAST_SETTING: a GUID (16 bytes), the data length (4), then the data; 0 = display off, 1 = on, 2 = dimmed.
            var state = Marshal.ReadInt32(lParam, 20);
            _displayOff = state == 0;
            Dimmed = state == 2;
            Set();
        }
        return 0;
    }

    [DllImport("user32.dll")] private static extern nint RegisterPowerSettingNotification(nint recipient, ref Guid setting, uint flags);
}
