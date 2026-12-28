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
        // The second question is asked on the hook thread: three flags, nothing of Windows or WPF.
        _numberKeys ??= new DockNumberKeys(null, ShortcutSheetHost.IsDown, WindowsStartKey.Send,
            () => SessionPause.Paused || FullScreenInFront || _replacementSession?.FullScreenSuppressed == true,
            (press, target) => Dispatcher.BeginInvoke(() => OpenNumbered(press, target)), action => Dispatcher.BeginInvoke(action));
        if (!_numberKeys.On)
        {
            _pinnedApps.CollectionChanged += PublishNumberTargets;
            _runningApps.CollectionChanged += PublishNumberTargets;
        }
        PublishNumberTargets(null, null); // also after a change of settings: the running apps may stand elsewhere now
        _numberKeys.Listen(true);
    }

    /// <summary>No new press from here on. A digit still held keeps the hook until its release, so Windows never sees half of it.</summary>
    private void StopNumberKeys()
    {
        if (_numberKeys is not { On: true }) return;
        _pinnedApps.CollectionChanged -= PublishNumberTargets;
        _runningApps.CollectionChanged -= PublishNumberTargets;
        _numberKeys.Listen(false);
    }

    private void PublishNumberTargets(object? sender, NotifyCollectionChangedEventArgs? e)
    {
        if (_numberKeys is { } keys) keys.Targets = DockNumberKeys.Numbered(_pinnedApps, _runningApps,
            _preferences.Current.RunningAppsPlacement == RunningAppsPlacement.BeforePins);
    }

    private void OpenNumbered(NumberKey press, DockApp target)
    {
        if (_numberKeys is not { On: true }) return; // switched off since the press
        // The item that was at that place when the key was pressed, not what stands there now.
        if (DockNumberKeys.Find(DockKeyButtons(), b => b.DataContext as DockApp, _recentApps, target) is not { DataContext: DockApp app } button) return;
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
