using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Dockhaven.Services.Widgets;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace Dockhaven.Services;

/// <summary>The real players behind <see cref="PlayerChoice"/> and <see cref="SleepTimer"/>. Used on the UI thread only, except for its events.</summary>
internal sealed class WindowsPlayers : IMediaPlayers
{
    internal static WindowsPlayers Shared { get; } = new();

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private Task? _request;

    public Task Ready() => _manager is not null ? Task.CompletedTask : _request is { IsCompleted: false } asked ? asked : _request = Request();

    private async Task Request()
    {
        try { _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Write("Player picker: no media session service: " + ex.Message);
        }
    }

    private List<Session>? Sessions()
    {
        try { return _manager?.GetSessions().ToList(); }
        catch (COMException) { return null; }
    }

    public IReadOnlyList<string>? Ids() => Sessions()?.Select(MediaSessions.PlayerId).OfType<string>().Distinct().ToList();

    public IDisposable Watch(Action changed)
    {
        if (_manager is not { } manager) return new Off(null);
        void Heard(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args) => changed();
        manager.SessionsChanged += Heard;
        return new Off(() => manager.SessionsChanged -= Heard);
    }

    private Session? Find(string id)
    {
        var mine = Sessions()?.Where(s => MediaSessions.PlayerId(s) == id).ToList();
        return mine is { Count: > 0 } ? MediaSessions.Choose(null, mine, null) : null;
    }

    public async void Send(string id, uint key)
    {
        try
        {
            // The picked player may have just closed: the press goes to the one followed instead.
            var session = Find(id) ?? (_manager is { } manager && Sessions() is { } all ? MediaSessions.Choose(manager.GetCurrentSession(), all, null) : null);
            if (session is null) return;
            await (key switch
            {
                0xB0 => session.TrySkipNextAsync(),
                0xB1 => session.TrySkipPreviousAsync(),
                0xB2 => session.TryStopAsync(),
                _ => session.TryTogglePlayPauseAsync()
            });
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            Trace.TraceWarning("Media command failed: {0}", ex.Message);
        }
    }

    /// <summary>The player the music card follows, for the sleep timer.</summary>
    internal ISleepTarget? OpenFollowed() => FollowedId() is { } id ? new Target(this, id) : null;

    private string? FollowedId()
    {
        try
        {
            if (_manager is null || Sessions() is not { } all) return null;
            return MediaSessions.Choose(_manager.GetCurrentSession(), all, null) is { } session ? MediaSessions.PlayerId(session) : null;
        }
        catch (COMException) { return null; }
    }

    /// <summary>The player's audio sessions on the default output device.</summary>
    internal static PlayerAudio AudioOf(string player)
    {
        var sessions = new AudioSessions();
        try
        {
            var found = sessions.Read().Where(app => Belongs(player, app))
                .SelectMany(app => app.Volumes.Select(volume => new PlayerVolume(Path.GetFileName(app.ExecutablePath) ?? app.Name, volume)))
                .ToList();
            return new(found, sessions);
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException or System.ComponentModel.Win32Exception)
        {
            AppLog.Write("Sleep timer: the player's volume cannot be read: " + ex.Message);
            sessions.Dispose();
            return new([], null);
        }
    }

    /// <summary>A player id that is the program's file name, with or without ".exe" ("Spotify.exe", "MSEdge").</summary>
    internal static bool SameProgram(string player, string? program) => program is not null
        && (Path.GetFileName(program).Equals(player, StringComparison.OrdinalIgnoreCase)
            || Path.GetFileNameWithoutExtension(program).Equals(player, StringComparison.OrdinalIgnoreCase));

    // Which audio sessions are this player's: by program name, by a Store app's id, or by the id on one of its windows (Firefox).
    private static bool Belongs(string player, AudioSessions.App app)
    {
        if (SameProgram(player, app.ExecutablePath) || app.Processes.Any(id => ProcessAppId(id) == player)) return true;
        if (app.ExecutablePath is null) return false;
        var found = false;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(app.ExecutablePath)))
            using (process)
            {
                try { found = found || process.MainWindowHandle != 0 && NativeJumpListSession.AppIdForWindow(process.MainWindowHandle) == player; }
                catch (InvalidOperationException) { } // it ended while being looked at
            }
        return found;
    }

    private static string? ProcessAppId(int processId)
    {
        var process = OpenProcess(0x1000 /* query limited information */, false, processId);
        if (process == 0) return null;
        try
        {
            var id = new StringBuilder(512);
            var length = (uint)id.Capacity;
            return GetApplicationUserModelId(process, ref length, id) == 0 ? id.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    private sealed class Target(WindowsPlayers players, string id) : ISleepTarget
    {
        private SleepVolumes.Fade? _fade;

        public bool Followed => players.Sessions() is null || players.FollowedId() == id;

        public void Fade(float share) => (_fade ??= SleepVolumes.Shared.Open(id)).Set(share);

        public void Restore() => _fade?.Restore(players.Ids() is not { } open || open.Contains(id));

        public async Task PauseAsync()
        {
            try
            {
                if (players.Find(id) is not { } session) return;
                // A player that cannot pause (a live stream) is stopped, if it is still playing.
                if (!await session.TryPauseAsync()
                    && session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    await session.TryStopAsync();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                AppLog.Write("Sleep timer: pause failed: " + ex.Message);
            }
        }

        public void Dispose() => _fade?.Dispose();
    }

    private sealed class Off(Action? off) : IDisposable
    {
        private Action? _off = off;
        public void Dispose() => Interlocked.Exchange(ref _off, null)?.Invoke();
    }

    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, int processId);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(nint process, ref uint length, StringBuilder id);
}
