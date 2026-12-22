using System.Runtime.InteropServices;

namespace Dockhaven.Services;

/// <summary>
/// The one answer to "is a full-screen app in front": Windows' own (the same one Do Not Disturb and notifications use). A game, a video
/// or a presentation owns the screen. A maximized window does not: with the Windows taskbar hidden it fills the whole monitor, which a
/// size test mistakes for full screen (that blocked auto-Standby and updates and silenced quiet mode during normal work).
/// </summary>
internal static class FullScreen
{
    /// <summary>QUNS_BUSY (2, a full-screen app or presentation settings), QUNS_RUNNING_D3D_FULL_SCREEN (3) and QUNS_PRESENTATION_MODE (4).</summary>
    internal static bool IsBusyState(int state) => state is 2 or 3 or 4;

    /// <summary>A game, video or presentation covers the screen (a maximized window does not).</summary>
    internal static bool AppInFront() => SHQueryUserNotificationState(out var state) == 0 && Covered(state, AnyWindowCoversAScreen);

    /// <summary>Windows also answers "busy" for as long as a reminder or alarm pop-up is on screen, so that answer needs a window that really covers a display.</summary>
    internal static bool Covered(int state, Func<bool> anyWindowCoversAScreen) => IsBusyState(state) && (state != 2 || anyWindowCoversAScreen());

    private static bool AnyWindowCoversAScreen()
    {
        var found = false;
        EnumWindows((window, _) =>
        {
            const int Style = -16, ExStyle = -20, Caption = 0x00C00000, ClickThroughOrNeverActive = 0x20 | 0x08000000;
            // Not an overlay drawn over the screen, and not a maximized window (one with its title bar).
            if ((GetWindowLong(window, ExStyle) & ClickThroughOrNeverActive) == 0
                && !(WindowPlacement.IsZoomed(window) && (GetWindowLong(window, Style) & Caption) == Caption)
                && NativeWindowTracker.CoversAScreen(window)) found = true;
            return !found;
        }, 0);
        return found;
    }

    private delegate bool WindowCallback(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
