using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;

namespace Dockhaven.Services;

public enum ClickAction { Normal, NewWindow, OpenLocation, Hide, Close }

/// <summary>
/// What a modified click on a dock icon does. Which action a click maps to is pure (<see cref="Resolve"/>, tested); running it
/// uses only documented calls: a normal launch (through <see cref="ShortcutPolicy"/>), Explorer's /select, WM_CLOSE and minimise.
/// </summary>
internal static class DockClickActions
{
    /// <summary>The action for a click. Alt wins over Ctrl, Ctrl over Shift; the middle button has its own action.</summary>
    internal static ClickAction Resolve(Preferences prefs, MouseButton button, ModifierKeys modifiers)
    {
        if (button == MouseButton.Middle) return Safe(prefs.ClickMiddle);
        if (button != MouseButton.Left) return ClickAction.Normal;
        if (modifiers.HasFlag(ModifierKeys.Alt)) return Safe(prefs.ClickAlt);
        if (modifiers.HasFlag(ModifierKeys.Control)) return Safe(prefs.ClickCtrl);
        if (modifiers.HasFlag(ModifierKeys.Shift)) return Safe(prefs.ClickShift);
        return ClickAction.Normal;
    }

    internal static ClickAction Safe(ClickAction action) => Enum.IsDefined(action) ? action : ClickAction.Normal;

    /// <summary>
    /// Runs <paramref name="action"/> for the app at <paramref name="target"/>. Returns false for Normal (the caller does its usual click).
    /// <paramref name="windows"/> lists the app's open windows now; <paramref name="note"/> shows a short message.
    /// </summary>
    internal static bool Run(App app, ClickAction action, string target, string? arguments, Func<IReadOnlyList<nint>> windows, Action<string> note)
    {
        if (action == ClickAction.Normal) return false;
        var open = windows();
        switch (action)
        {
            case ClickAction.NewWindow: NewWindow(app, target, arguments, open.Count, windows, note); break;
            case ClickAction.OpenLocation: OpenLocation(target, note); break;
            case ClickAction.Hide: if (open.Count == 0) note(UiText.Get("ClickNotRunning")); else Each(open, h => ShowWindowAsync(h, 6), note); break;
            case ClickAction.Close: if (open.Count == 0) note(UiText.Get("ClickNotRunning")); else Each(open, h => PostMessage(h, 0x0010, 0, 0), note); break;
        }
        return true;
    }

    private static void Each(IReadOnlyList<nint> handles, Func<nint, bool> act, Action<string> note)
    {
        var failed = handles.Count(h => !act(h));
        if (failed > 0) note(UiText.Get("ClickSomeFailed"));
    }

    private static void NewWindow(App app, string target, string? arguments, int before, Func<IReadOnlyList<nint>> windows, Action<string> note)
    {
        using var busy = UiWatchdog.Doing(UiWork.Launch);
        if (!ShortcutPolicy.Allowed(target)) { note(UiText.Get("ClickNotAllowed")); return; }
        try
        {
            if (InstalledApp.IsShellTarget(target)) InstalledApp.LaunchShellTarget(target);
            else if (File.Exists(target)) Process.Start(new ProcessStartInfo(target) { Arguments = arguments ?? "", UseShellExecute = true });
            else { note(UiText.Get("ClickNotFound")); return; }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            note(UiText.Get("ClickLaunchFailed"));
            return;
        }
        if (before == 0 || app.Prefs.ClickSingleNoteShown) return;
        // An app that only ever has one window brings that window forward instead; say so once.
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (windows().Count > before || app.Prefs.ClickSingleNoteShown) return;
            app.Change(() => app.Prefs.ClickSingleNoteShown = true);
            note(UiText.Get("ClickSingleWindow"));
        };
        timer.Start();
    }

    private static void OpenLocation(string target, Action<string> note)
    {
        if (InstalledApp.IsShellTarget(target) || !File.Exists(target)) { note(UiText.Get("ClickNoLocation")); return; }
        try { Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select," + target }, UseShellExecute = false }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { note(UiText.Get("ClickLaunchFailed")); }
    }

    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
}
