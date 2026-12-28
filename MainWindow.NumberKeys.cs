using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Win+1 to Win+9 open the dock's items (<see cref="DockNumberKeys"/>). While not wanted there is nothing: no hook, no handler.</summary>
public partial class MainWindow
{
    private DockNumberKeys? _numberKeys;

    private void ApplyNumberKeys()
    {
        if (!DockNumberKeys.Wanted(_preferences.Current.NumberKeys, _replacementSession is { IsActive: true }) || ((App)Application.Current).Smoke)
        {
            StopNumberKeys();
            return;
        }
        if (_numberKeys is not null) return;
        // The second question is asked on the hook thread: three flags, nothing of Windows or WPF.
        _numberKeys = new DockNumberKeys(null, ShortcutSheetHost.IsDown, WindowsStartKey.Send,
            () => SessionPause.Paused || FullScreenInFront || _replacementSession?.FullScreenSuppressed == true,
            press => Dispatcher.BeginInvoke(() => OpenNumbered(press)));
        _pinnedApps.CollectionChanged += CountNumberPlaces;
        _runningApps.CollectionChanged += CountNumberPlaces;
        CountNumberPlaces(null, null);
        _numberKeys.Listen(true);
    }

    private void StopNumberKeys()
    {
        if (_numberKeys is null) return;
        _pinnedApps.CollectionChanged -= CountNumberPlaces;
        _runningApps.CollectionChanged -= CountNumberPlaces;
        _numberKeys.Dispose();
        _numberKeys = null;
    }

    private void CountNumberPlaces(object? sender, NotifyCollectionChangedEventArgs? e)
    {
        if (_numberKeys is { } keys) keys.Places = DockNumberKeys.Count(_pinnedApps.Concat(_runningApps));
    }

    private void OpenNumbered(NumberKey press)
    {
        if (_numberKeys is null) return; // switched off since the press
        var button = DockNumberKeys.Place(DockKeyButtons(), b => b.DataContext as DockApp, _recentApps, press.Number);
        if (button?.DataContext is not DockApp app) return;
        // As at a click: the window in front decides between switching to the app and minimizing it.
        var front = WindowBehindKeys;
        if (front == 0) front = NativeWindowTracker.GetForegroundApplicationWindow();
        if (front == 0) front = _foregroundWindow;
        EndDockKeyboard(restore: false);
        _previewCloseTimer.Stop();
        _thumbnailPreview.Hide();

        if (press.NewWindow && !DockNumberKeys.OnlyOpens(app))
        {
            DockClickActions.Run((App)Application.Current, ClickAction.NewWindow, app.ExecutablePath, app.LaunchArguments,
                () => (_windowTracker?.Snapshot.Where(w => w.MatchesTarget(app.ExecutablePath)).Select(w => w.Handle).ToList() ?? []), ShowStatus);
            return;
        }

        var hidden = _autoHideController?.IsHidden == true;
        // A group's or a folder's card hangs on its icon, so a hidden dock comes up for it. A program opens without one:
        // the genie must not fly to a dock that is off the screen.
        if (hidden && (Groups.IsGroupTarget(app.ExecutablePath) || Directory.Exists(app.ExecutablePath)))
        {
            _autoHideController!.AnimateReveal();
            hidden = false;
        }
        if (!hidden) AnimateActivationFeedback(button);
        OpenDockApp(app, toggleIfForeground: true, front, hidden ? null : button);
    }
}
