using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    private ShortcutSheetHost? _shortcutSheet;

    /// <summary>"Shortcut sheet": while it is off there is no hook, no thread and no timer.</summary>
    private void StartShortcutSheet()
    {
        var host = _shortcutSheet = new ShortcutSheetHost(null, ShortcutSheetHost.IsDown, WindowsStartKey.Send, () => Environment.TickCount64, null,
            ShortcutSheetBlocked, action => Dispatcher.BeginInvoke(action),
            ShortcutSheetWindow.ShowHeld, ShortcutSheetWindow.LetGoOpen, ShortcutSheetWindow.CloseOpen);
        host.Apply(FeaturePreferences.Current.ShortcutSheet);
        FeaturePreferences.Changed += (_, _) => host.Apply(FeaturePreferences.Current.ShortcutSheet);
        SessionPause.Changed += () => { if (SessionPause.Paused) host.Reset(); };
    }

    /// <summary>No sheet for this hold, so its release stays Windows' own. An open overlay is what the person is in.</summary>
    internal static bool ShortcutSheetBlocked() => OverlayWindow.AnyOpen || SessionPause.Paused || FullScreen.AppInFront();
}
