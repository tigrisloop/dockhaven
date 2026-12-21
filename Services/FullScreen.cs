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
    internal static bool AppInFront() => SHQueryUserNotificationState(out var state) == 0 && IsBusyState(state);

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
