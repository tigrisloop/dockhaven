using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Services;

/// <summary>One audio session of a player. <paramref name="Program"/> is its file name.</summary>
internal sealed record PlayerVolume(string Program, AudioSessions.ISimpleAudioVolume Volume);

/// <summary>A player's audio sessions; <paramref name="Hold"/> keeps them usable until disposed.</summary>
internal sealed record PlayerAudio(IReadOnlyList<PlayerVolume> Volumes, IDisposable? Hold);

/// <summary>
/// The sleep timer's hand on a player's volume. Windows remembers an app's volume, so before the first step the volumes as
/// they were are noted on disk, and the note goes once they are back. A crash or a kill in between leaves the note: the next
/// start puts the volume back, or keeps looking every 10 seconds until that player has an audio session again. A volume the
/// person changes during a fade is theirs: it is neither faded further nor put back. Used on the UI thread only.
/// </summary>
internal sealed class SleepVolumes(string journal, Func<string, PlayerAudio> audio)
{
    internal static SleepVolumes Shared { get; } = new(Path.Combine(DataFolder.Root, "sleep-volume.json"), WindowsPlayers.AudioOf);

    private const float Same = 0.005f;
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(10);
    private readonly HashSet<string> _fading = [];
    private DispatcherTimer? _timer;

    private sealed record Saved(string Program, float Was);

    internal sealed class Level(PlayerVolume session, float was)
    {
        internal readonly PlayerVolume Session = session;
        internal readonly float Was = was;
        internal float? Set; // what was written last
    }

    /// <summary>A note is waiting for its player.</summary>
    internal bool Waiting => _timer?.IsEnabled == true;

    internal Fade Open(string player)
    {
        Recover(player); // a fade cut short left it low: the true volume first
        var found = audio(player);
        var levels = new List<Level>();
        foreach (var session in found.Volumes)
            if (Read(session.Volume) is { } was) levels.Add(new Level(session, was));
        if (levels.Count == 0) AppLog.Write("Sleep timer: no audio session found for the player; it is paused without fading.");
        else if (Note(player, levels)) _fading.Add(player);
        else levels.Clear(); // nothing is lowered without a note of the way back
        return new Fade(this, player, levels, found.Hold);
    }

    internal void RecoverAfterCrash()
    {
        Recover();
        Wait();
    }

    internal void Recover()
    {
        foreach (var player in Load().Keys.ToList()) Recover(player);
        if (Load().Count == 0) _timer?.Stop();
    }

    private void Recover(string player)
    {
        if (_fading.Contains(player) || !Load().TryGetValue(player, out var saved)) return;
        try
        {
            var found = audio(player);
            using var hold = found.Hold;
            if (found.Volumes.Count == 0) return;
            // All are read before any is written: sessions can share one volume.
            var now = found.Volumes.Select(session => (session, Level: Read(session.Volume))).ToList();
            var done = true;
            foreach (var (session, level) in now)
            {
                var same = saved.Where(s => s.Program == session.Program).ToList();
                var was = Math.Clamp((same.Count > 0 ? same : saved).Max(s => s.Was), 0f, 1f);
                // A fade only lowers: a louder volume is the person's own.
                done &= level is { } read && (read >= was - Same || Write(session.Volume, was));
            }
            if (done) Forget(player);
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException or InvalidCastException or Win32Exception)
        {
            AppLog.Write("Sleep timer: the volume could not be put back yet: " + ex.Message);
        }
    }

    private void Wait()
    {
        if (Load().Count == 0) return;
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Retry };
            _timer.Tick += (_, _) => Recover();
        }
        _timer.Start();
    }

    private static float? Read(AudioSessions.ISimpleAudioVolume volume)
    {
        try { return volume.GetMasterVolume(out var level) == 0 ? level : null; }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException) { return null; }
    }

    private static bool Write(AudioSessions.ISimpleAudioVolume volume, float level)
    {
        var context = AudioEndpoint.OwnContext;
        try { return volume.SetMasterVolume(level, ref context) == 0; }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException)
        {
            AppLog.Write("Sleep timer: volume not set: " + ex.Message);
            return false;
        }
    }

    private Dictionary<string, List<Saved>> Load()
    {
        try
        {
            if (File.Exists(journal) && JsonSerializer.Deserialize<Dictionary<string, List<Saved>?>>(File.ReadAllText(journal)) is { } read)
                return read.Where(e => e.Value is { Count: > 0 } list && list.All(s => s?.Program is not null))
                    .ToDictionary(e => e.Key, e => e.Value!);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Sleep timer: the volume note cannot be read: " + ex.Message);
        }
        return [];
    }

    private bool Note(string player, List<Level> levels)
    {
        var all = Load();
        if (levels.Count == 0) all.Remove(player);
        else all[player] = [.. levels.Select(l => new Saved(l.Session.Program, l.Was))];
        return Store(all);
    }

    private void Forget(string player)
    {
        var all = Load();
        if (all.Remove(player)) Store(all);
    }

    private bool Store(Dictionary<string, List<Saved>> all)
    {
        try
        {
            if (all.Count == 0) File.Delete(journal);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(journal)!);
                File.WriteAllText(journal + ".tmp", JsonSerializer.Serialize(all));
                File.Move(journal + ".tmp", journal, overwrite: true);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Sleep timer: the volume note cannot be written: " + ex.Message);
            return false;
        }
    }

    /// <summary>One fade of one player, from its first step until its volume is back.</summary>
    internal sealed class Fade : IDisposable
    {
        private readonly SleepVolumes _owner;
        private readonly string _player;
        private readonly List<Level> _levels;
        private readonly IDisposable? _hold;

        internal Fade(SleepVolumes owner, string player, List<Level> levels, IDisposable? hold) =>
            (_owner, _player, _levels, _hold) = (owner, player, levels, hold);

        internal void Set(float share)
        {
            LeaveTheChanged();
            foreach (var level in _levels)
                if (Write(level.Session.Volume, level.Was * share)) level.Set = level.Was * share;
        }

        /// <summary>The note stays when the player has closed or a volume would not take: Windows may not have kept it.</summary>
        internal void Restore(bool playerOpen)
        {
            LeaveTheChanged();
            var back = true;
            foreach (var level in _levels)
            {
                if (Write(level.Session.Volume, level.Was)) level.Set = level.Was;
                else back = false;
            }
            _owner._fading.Remove(_player);
            if (_levels.Count == 0) return;
            if (playerOpen && back) _owner.Forget(_player);
            else _owner.Wait();
        }

        // All are read before any is written: sessions can share one volume.
        private void LeaveTheChanged()
        {
            if (_levels.RemoveAll(l => l.Set is { } set && Read(l.Session.Volume) is { } now && Math.Abs(now - set) > Same) > 0)
                _owner.Note(_player, _levels);
        }

        public void Dispose()
        {
            _owner._fading.Remove(_player);
            _hold?.Dispose();
        }
    }
}
