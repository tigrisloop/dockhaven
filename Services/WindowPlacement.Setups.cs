using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>
/// "Put windows back after a display change", off at first: what <see cref="DisplayMemory"/> is told, and only while the
/// switch is on. While it is on it takes the place of the simple move and return of <see cref="TopologyChanged"/>, so that
/// one restorer moves windows.
/// </summary>
internal sealed partial class WindowPlacement
{
    private DisplayMemory? _memory;
    private SetupReader? _reader;
    private IDisposable? _setupLocation, _fronted;

    private void SyncSetups()
    {
        if (app.FeaturePreferences.Current.DisplayRestore?.Enabled != true) StopSetups();
        else if (_memory is null) StartSetups();
    }

    private void StartSetups()
    {
        _disconnected.Clear();
        _reader = new SetupReader();
        _memory = new(new NativeWindows(), mover ?? WindowMover.Shared, _reader.Read, () => _seen.ToArray(),
            WindowSlideBack.OnceAfter, () => SessionPause.Paused || FullScreen.AppInFront());
        // A move, a size, maximized, minimized: every one changes where a window is. A desktop switch changes which are in front.
        _setupLocation = WindowEvents.Shared.Listen(WindowEvents.LocationChange, WindowEvents.LocationChange, _ => _memory?.Touched());
        _fronted = WindowEvents.Shared.Listen(WindowEvents.Foreground, WindowEvents.Foreground, _ => _memory?.Touched());
        if (_setupLocation is null || _fronted is null) AppLog.Write("Windows back after a display change: Windows refused a window event hook.");
        SystemEvents.PowerModeChanged += Power;
        SessionPause.Changed += Seen;
        _memory.Start();
    }

    private void StopSetups()
    {
        if (_memory is null) return;
        SystemEvents.PowerModeChanged -= Power;
        SessionPause.Changed -= Seen;
        _setupLocation?.Dispose();
        _fronted?.Dispose();
        _memory.Dispose();
        (_memory, _reader, _setupLocation, _fronted) = (null, null, null, null);
        foreach (var window in _seen) Remember(window); // the simple return starts from where the windows are now
    }

    private void ScreensChanged()
    {
        _reader?.Forget();
        _memory?.Changed();
    }

    // Both arrive on threads of their own.
    private void Power(object sender, PowerModeChangedEventArgs e)
    {
        // Sleep shuffles windows also when the same displays come back, and Windows does not always say the displays changed.
        if (e.Mode != PowerModes.StatusChange) app.Dispatcher.BeginInvoke(ScreensChanged);
    }

    private void Seen() => app.Dispatcher.BeginInvoke(() => _memory?.Touched()); // unlocked, or the display is on again
}
