using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Windows.Graphics.Imaging;
using Windows.Media.Control;

namespace Dockhaven.Services;

/// <summary>
/// While music plays, the dock accent follows the album art. The picture goes through the same colour picking and contrast guard
/// as the wallpaper accent (<see cref="WallpaperAccent"/>), so text on it stays at 4.5:1 or better. When the music stops (or the art
/// has no colour) the wallpaper accent or the normal accent comes back. Off by default. Track changes are collected for 800 ms so a fast skip does not flicker.
/// </summary>
internal sealed class MusicTintWatcher : IDisposable
{
    private readonly ApplicationPreferences _preferences;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private readonly List<GlobalSystemMediaTransportControlsSession> _watched = [];
    private int _generation;
    private bool _disposed;

    public MusicTintWatcher(ApplicationPreferences preferences)
    {
        _preferences = preferences;
        _debounce.Tick += async (_, _) => { _debounce.Stop(); await RefreshAsync(); };
        _preferences.Changed += (_, _) => Poke();
        PlayerChoice.Shared.Changed += Poke;
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += (_, _) => OnSessions();
            OnSessions();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            AppLog.Write("Music tint: no media session service: " + ex.Message);
        }
    }

    private void OnSessions()
    {
        Dispatch(() =>
        {
            foreach (var session in _watched) { session.MediaPropertiesChanged -= OnChanged; session.PlaybackInfoChanged -= OnChanged; }
            _watched.Clear();
            if (_manager is null) return;
            foreach (var session in _manager.GetSessions())
            {
                session.MediaPropertiesChanged += OnChanged;
                session.PlaybackInfoChanged += OnChanged;
                _watched.Add(session);
            }
            Poke();
        });
    }

    private void OnChanged(GlobalSystemMediaTransportControlsSession sender, object args) => Dispatch(Poke);

    private void Dispatch(Action action)
    {
        if (!_disposed) _debounce.Dispatcher.BeginInvoke(action);
    }

    private void Poke()
    {
        if (_disposed) return;
        if (!_preferences.Current.MusicTint)
        {
            // Off: take any music colour away once.
            if (ThemeManager.MusicPicture is not null) { ThemeManager.MusicPicture = null; _preferences.Reapply(); }
            return;
        }
        _debounce.Stop();
        _debounce.Start();
    }

    private async Task RefreshAsync()
    {
        var generation = ++_generation;
        (byte[] Pixels, int Width, int Height, string Stamp)? picture = null;
        try
        {
            var session = _manager is null ? null : MediaSessions.Choose(_manager.GetCurrentSession(), _manager.GetSessions(), null);
            if (session is not null && session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                var properties = await session.TryGetMediaPropertiesAsync();
                if (properties.Thumbnail is { } reference)
                {
                    using var stream = await reference.OpenReadAsync();
                    var decoder = await BitmapDecoder.CreateAsync(stream);
                    var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
                        new BitmapTransform { ScaledWidth = 48, ScaledHeight = 48 }, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
                    picture = (data.DetachPixelData(), 48, 48, properties.Title + "|" + properties.Artist + "|" + properties.AlbumTitle);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or IOException)
        {
            AppLog.Write("Music tint: " + ex.Message);
        }
        if (generation != _generation || _disposed) return; // a newer track arrived while this one was read
        if (ThemeManager.MusicPicture?.Stamp == picture?.Stamp) return;
        ThemeManager.MusicPicture = picture;
        _preferences.Reapply();
    }

    public void Dispose()
    {
        _disposed = true;
        PlayerChoice.Shared.Changed -= Poke;
        _debounce.Stop();
        foreach (var session in _watched) { session.MediaPropertiesChanged -= OnChanged; session.PlaybackInfoChanged -= OnChanged; }
    }
}
