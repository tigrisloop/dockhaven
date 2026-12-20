using System.Runtime.InteropServices;
using System.Windows.Threading;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Services;

/// <summary>Opens Standby by itself when the PC is charging and idle. Off (the default) there is no timer at all; on, one check every 30 seconds.</summary>
internal static class StandbyHost
{
    private static DispatcherTimer? _timer;

    internal static void Apply(bool auto)
    {
        if (!auto)
        {
            _timer?.Stop();
            _timer = null;
            return;
        }
        if (_timer is not null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += (_, _) => Check();
        _timer.Start();
    }

    private static void Check()
    {
        var idle = IdleTime();
        // Any new input starts a new idle spell: Standby may come back after the person closed it.
        if (idle < TimeSpan.FromSeconds(31)) StandbyWindow.ClosedByPerson = false;
        if (StandbyWindow.IsOpen || idle < StandbyLogic.IdleBeforeAuto) return;
        var charging = BatteryStatus.Read() is { OnAc: true };
        if (StandbyLogic.ShouldAutoStart(charging, idle, NotificationBanner.IsFullScreenAppInFront(), SessionPause.Paused, StandbyWindow.IsOpen, StandbyWindow.ClosedByPerson))
            StandbyWindow.Open();
    }

    internal static TimeSpan IdleTime()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds((uint)Environment.TickCount - info.Time) : TimeSpan.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo { public uint Size; public uint Time; }

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
}
