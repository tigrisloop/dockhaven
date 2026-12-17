using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>True while the Windows session is locked or disconnected: nothing on the screen can be seen, so busy timers skip their work. Costs one event subscription.</summary>
internal static class SessionPause
{
    private static bool _paused;
    private static bool _hooked;

    internal static bool Paused => _paused;

    /// <summary>Raised on a thread-pool thread when the state changes.</summary>
    internal static event Action? Changed;

    internal static void Start()
    {
        if (_hooked) return;
        _hooked = true;
        SystemEvents.SessionSwitch += (_, e) =>
        {
            var now = e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect
                ? true : e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect ? false : _paused;
            if (now == _paused) return;
            _paused = now;
            Changed?.Invoke();
        };
    }
}
