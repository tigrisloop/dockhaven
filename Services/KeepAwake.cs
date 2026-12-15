using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// Keeps the PC awake for a while (or until turned off), optionally with the screen on. It uses a Windows power request, which is
/// process-wide and which Windows clears by itself when the process ends, so a crash can never leave the PC awake for good.
/// </summary>
internal static class KeepAwake
{
    /// <summary>The choices offered, in minutes; 0 means until turned off.</summary>
    internal static readonly int[] Choices = [30, 60, 120, 0];

    private const int DisplayRequired = 0, SystemRequired = 1;
    private static nint _request;
    private static DispatcherTimer? _timer;
    private static bool _screenOn;

    internal static event Action? Changed;

    internal static bool Active => _request != 0;
    internal static DateTime? EndsAtUtc { get; private set; }
    internal static bool KeepScreenOn => _screenOn;

    /// <summary>When a request that lasts <paramref name="minutes"/> ends (0 or less: never).</summary>
    internal static DateTime? EndFor(DateTime nowUtc, int minutes) => minutes > 0 ? nowUtc.AddMinutes(minutes) : null;

    internal static bool Expired(DateTime? endsAtUtc, DateTime nowUtc) => endsAtUtc is { } end && nowUtc >= end;

    /// <summary>Whole minutes left, rounded up so "1 min" shows until it really ends (null: no end).</summary>
    internal static int? MinutesLeft(DateTime? endsAtUtc, DateTime nowUtc) =>
        endsAtUtc is { } end ? Math.Max(0, (int)Math.Ceiling((end - nowUtc).TotalMinutes)) : null;

    internal static bool Start(int minutes, bool keepScreenOn)
    {
        Stop(notify: false);
        var context = new ReasonContext { Version = 0, Flags = 1, Reason = Marshal.StringToHGlobalUni("Dockhaven keep awake") };
        try
        {
            var request = PowerCreateRequest(ref context);
            if (request == 0 || request == -1) { AppLog.Write($"Keep awake: could not create a power request (Windows error {Marshal.GetLastWin32Error()})."); return false; }
            if (!PowerSetRequest(request, SystemRequired) || (keepScreenOn && !PowerSetRequest(request, DisplayRequired)))
            {
                AppLog.Write($"Keep awake: could not set the power request (Windows error {Marshal.GetLastWin32Error()}).");
                CloseHandle(request);
                return false;
            }
            _request = request;
        }
        finally { Marshal.FreeHGlobal(context.Reason); }
        _screenOn = keepScreenOn;
        EndsAtUtc = EndFor(DateTime.UtcNow, minutes);
        _timer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _timer.Tick -= Tick;
        _timer.Tick += Tick;
        _timer.Start();
        Changed?.Invoke();
        return true;
    }

    internal static void Stop(bool notify = true)
    {
        _timer?.Stop();
        if (_request != 0)
        {
            PowerClearRequest(_request, SystemRequired);
            if (_screenOn) PowerClearRequest(_request, DisplayRequired);
            CloseHandle(_request);
            _request = 0;
        }
        _screenOn = false;
        EndsAtUtc = null;
        if (notify) Changed?.Invoke();
    }

    private static void Tick(object? sender, EventArgs e)
    {
        if (Expired(EndsAtUtc, DateTime.UtcNow)) Stop();
    }

    /// <summary>The one line shown next to the switch: "Off", "On until turned off" or "On, 1 h 20 min left".</summary>
    internal static string StatusText()
    {
        if (!Active) return UiText.Get("KeepAwakeOff");
        if (MinutesLeft(EndsAtUtc, DateTime.UtcNow) is not { } left) return UiText.Get("KeepAwakeOnForever");
        return UiText.Format("KeepAwakeOn", UiText.Format("HoursMinutes", left / 60, left % 60));
    }

    internal static string ChoiceText(int minutes) => minutes switch
    {
        30 => UiText.Get("KeepAwake30"),
        60 => UiText.Get("KeepAwake1h"),
        120 => UiText.Get("KeepAwake2h"),
        _ => UiText.Get("KeepAwakeUntilOff")
    };

    /// <summary>The duration choices, the screen option and "turn off", for a menu (dock menu and Control Center).</summary>
    internal static void FillMenu(ItemCollection items, Action<string>? announce = null)
    {
        foreach (var minutes in Choices)
        {
            var item = new MenuItem { Header = ChoiceText(minutes) };
            item.Click += (_, _) => Begin(minutes, announce);
            items.Add(item);
        }
        items.Add(new Separator());
        var screen = new MenuItem { Header = UiText.Get("KeepAwakeScreen"), IsCheckable = true, IsChecked = ScreenPreference, StaysOpenOnClick = false };
        screen.Click += (_, _) =>
        {
            ScreenPreference = screen.IsChecked;
            // Changing the screen option while on restarts the request with the time that is left.
            if (Active) Begin(MinutesLeft(EndsAtUtc, DateTime.UtcNow) ?? 0, announce);
        };
        items.Add(screen);
        var stop = new MenuItem { Header = UiText.Get("KeepAwakeStop"), IsEnabled = Active };
        stop.Click += (_, _) => { Stop(); announce?.Invoke(UiText.Get("KeepAwakeOff")); };
        items.Add(stop);
    }

    /// <summary>Whether the next request also keeps the screen on (chosen in the menu, not saved).</summary>
    internal static bool ScreenPreference { get; set; }

    private static void Begin(int minutes, Action<string>? announce)
    {
        if (Start(minutes, ScreenPreference)) announce?.Invoke(UiText.Get("KeepAwake") + ": " + StatusText());
        else announce?.Invoke(UiText.Get("KeepAwakeFailed"));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        public nint Reason;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint PowerCreateRequest(ref ReasonContext context);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PowerSetRequest(nint request, int type);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PowerClearRequest(nint request, int type);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(nint handle);
}
