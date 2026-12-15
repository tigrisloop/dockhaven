using System.Runtime.InteropServices;
using System.Windows.Controls;

namespace Dockhaven.Services;

/// <summary>Keeps another app's window above all others (and back to normal). Shows the real state, never a remembered one.</summary>
internal static class AlwaysOnTop
{
    internal enum Outcome { Pinned, Released, NeedsAdministrator, Failed }

    private const int ExStyle = -20;
    private const long TopmostStyle = 0x8;
    private const int ErrorAccessDenied = 5;
    private const uint NoSize = 0x1, NoMove = 0x2, NoActivate = 0x10;
    private static readonly nint TopMost = -1, NotTopMost = -2;
    private const string MenuTag = "DockhavenAlwaysOnTop";

    internal static bool IsTopmost(nint window) => window != 0 && (GetWindowLongPtr(window, ExStyle).ToInt64() & TopmostStyle) != 0;

    /// <summary>
    /// What a SetWindowPos result means. Windows refuses with "access denied" when the window belongs to an app running as
    /// administrator and Dockhaven does not (a lower-integrity process may not change a higher one).
    /// </summary>
    internal static Outcome Classify(bool succeeded, int lastError, bool nowTopmost, bool dockElevated) =>
        succeeded ? (nowTopmost ? Outcome.Pinned : Outcome.Released)
        : lastError == ErrorAccessDenied && !dockElevated ? Outcome.NeedsAdministrator : Outcome.Failed;

    internal static Outcome Toggle(nint window)
    {
        var wantTop = !IsTopmost(window);
        var ok = SetWindowPos(window, wantTop ? TopMost : NotTopMost, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
        var error = Marshal.GetLastWin32Error();
        var outcome = Classify(ok, error, wantTop, DeElevatedLauncher.IsElevated());
        // Trust Windows, not the call: report what the window really is now.
        if (outcome is Outcome.Pinned or Outcome.Released && IsTopmost(window) != wantTop) outcome = Outcome.Failed;
        if (outcome is Outcome.NeedsAdministrator or Outcome.Failed) AppLog.Write($"Always on top: {outcome} (Windows error {error}).");
        return outcome;
    }

    internal static string Message(Outcome outcome) => UiText.Get(outcome switch
    {
        Outcome.Pinned => "AlwaysOnTopOn",
        Outcome.Released => "AlwaysOnTopOff",
        Outcome.NeedsAdministrator => "AlwaysOnTopAdmin",
        _ => "AlwaysOnTopFailed"
    });

    internal static void RemoveMenu(ContextMenu menu)
    {
        if (menu.Items.OfType<MenuItem>().FirstOrDefault(item => Equals(item.Tag, MenuTag)) is { } old) menu.Items.Remove(old);
    }

    /// <summary>Adds a checkable "Always on top" item for <paramref name="window"/>, ticked when Windows says it is topmost.</summary>
    internal static void AddMenu(ContextMenu menu, nint window, Action<string> report)
    {
        RemoveMenu(menu);
        var item = new MenuItem { Tag = MenuTag, Header = UiText.Get("AlwaysOnTop"), IsCheckable = true, IsChecked = IsTopmost(window), StaysOpenOnClick = false };
        item.Click += (_, _) =>
        {
            var outcome = Toggle(window);
            item.IsChecked = IsTopmost(window);
            report(Message(outcome));
        };
        menu.Items.Add(item);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
