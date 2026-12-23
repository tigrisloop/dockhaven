using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// Efficiency (EcoQoS) for work nobody waits for. A background thread asks Windows to run it on the efficient cores at the
/// lowest power; the whole program asks the same while the session is locked, the display is off or the battery saver is
/// on (Windows shows it as "Efficiency mode"). Nothing is changed in what the dock does, only how Windows schedules it.
/// </summary>
internal static class BackgroundPower
{
    // The two calls number their kinds differently.
    private const int ThreadPowerThrottling = 3, ProcessPowerThrottling = 4;
    private const uint ControlExecutionSpeed = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState { public uint Version, ControlMask, StateMask; }

    [DllImport("kernel32.dll")] private static extern bool SetThreadInformation(nint thread, int kind, ref PowerThrottlingState state, int size);
    [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(nint process, int kind, ref PowerThrottlingState state, int size);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();

    private static bool _processEco, _hooked;

    /// <summary>Whether the whole program is in efficiency mode right now.</summary>
    internal static bool ProcessEco => _processEco;

    internal static bool SetThread(bool eco)
    {
        // Off hands the choice back to Windows (control mask 0); a set control mask with a clear state would pin the thread to full speed.
        var mask = eco ? ControlExecutionSpeed : 0;
        var state = new PowerThrottlingState { Version = 1, ControlMask = mask, StateMask = mask };
        return SetThreadInformation(GetCurrentThread(), ThreadPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
    }

    /// <summary>Marks the calling thread as background work for the rest of its life (a thread you started yourself).</summary>
    internal static void EcoThisThread() => SetThread(true);

    /// <summary>Runs <paramref name="work"/> in efficiency mode on a thread-pool thread and puts the thread back as it was.</summary>
    internal static Task Run(Action work) => Task.Run(() =>
    {
        var changed = SetThread(true);
        try { work(); }
        finally { if (changed) SetThread(false); }
    });

    /// <summary>Same, with a result.</summary>
    internal static Task<T> Run<T>(Func<T> work) => Task.Run(() =>
    {
        var changed = SetThread(true);
        try { return work(); }
        finally { if (changed) SetThread(false); }
    });

    /// <summary>True while the program should be as quiet as it can: locked, display off or battery saver.</summary>
    internal static bool ShouldBeEco(bool sessionPaused, bool saverActive) => sessionPaused || saverActive;

    private static void SetProcess(bool eco)
    {
        if (eco == _processEco) return;
        var state = new PowerThrottlingState { Version = 1, ControlMask = ControlExecutionSpeed, StateMask = eco ? ControlExecutionSpeed : 0 };
        if (SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>())) _processEco = eco;
    }

    /// <summary>Follows the lock, display-off and battery-saver state. Costs two event subscriptions.</summary>
    internal static void Follow(Dispatcher dispatcher)
    {
        if (_hooked) return;
        _hooked = true;
        void Apply() => dispatcher.BeginInvoke(() => SetProcess(ShouldBeEco(SessionPause.Paused, PowerSaver.Active)));
        SessionPause.Changed += Apply;
        PowerSaver.Changed += Apply;
        Apply();
    }
}
