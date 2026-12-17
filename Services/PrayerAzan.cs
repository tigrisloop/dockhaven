using System.IO;
using System.Windows;
using System.Windows.Media;

namespace Dockhaven.Services;

/// <summary>
/// The azan at the prayer times the user ticked. The Sunni azan is a recording that is part of the app; it is copied next
/// to the settings the first time it is played, because the player needs a real file. For the Shia methods the app plays
/// "azan-shia.mp3" from the settings folder when you have put one there (a recording you have the right to use), and the
/// built-in azan otherwise.
/// </summary>
internal static class PrayerAzan
{
    /// <summary>The prayers the azan can play for (the user ticks which ones in Settings).</summary>
    internal static readonly string[] Prayers = ["Fajr", "Dhuhr", "Asr", "Maghrib", "Isha"];

    private static MediaPlayer? _player;

    internal static bool IsPlaying => _player is not null;

    internal const long MaxCustomBytes = 15L * 1024 * 1024;
    private static readonly string[] CustomExtensions = [".mp3", ".wav", ".m4a"];

    internal static string CustomFolder => App.DataDirectory;

    /// <summary>Is this a recording we accept as the user's own azan: a local mp3, wav or m4a of a sensible size.</summary>
    internal static bool IsAcceptableCustom(string? path, long length) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal)
        && CustomExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) && length is > 10_000 and <= MaxCustomBytes;

    /// <summary>Copies the chosen recording next to the settings (so it still plays if the original moves). Returns the problem key, or null on success.</summary>
    internal static string? SetCustom(string source, out string? copy)
    {
        copy = null;
        try
        {
            var info = new FileInfo(source);
            if (!info.Exists || !IsAcceptableCustom(info.FullName, info.Length)) return "AzanCustomBad";
            Directory.CreateDirectory(CustomFolder);
            copy = Path.Combine(CustomFolder, "azan-custom" + info.Extension.ToLowerInvariant());
            foreach (var old in CustomExtensions) { var f = Path.Combine(CustomFolder, "azan-custom" + old); if (f != copy && File.Exists(f)) File.Delete(f); }
            File.Copy(info.FullName, copy, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "AzanCustomFailed"; }
    }

    internal static void ClearCustom()
    {
        foreach (var ext in CustomExtensions)
            try { File.Delete(Path.Combine(CustomFolder, "azan-custom" + ext)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string? CustomFile() => CustomExtensions.Select(e => Path.Combine(CustomFolder, "azan-custom" + e))
        .FirstOrDefault(f => File.Exists(f) && IsAcceptableCustom(f, new FileInfo(f).Length));

    private static string ShiaFile => Path.Combine(App.DataDirectory, "azan-shia.mp3");

    /// <summary>The file to play and where in it the azan starts.</summary>
    internal static (string Path, double Start) EnsureFile()
    {
        if (((App)Application.Current).Prefs.AzanCustom && CustomFile() is { } custom) return (custom, 0);
        if (PrayerTimes.IsShia && File.Exists(ShiaFile) && new FileInfo(ShiaFile).Length > 100_000) return (ShiaFile, 5);
        var path = Path.Combine(App.DataDirectory, "azan-sunni.m4a");
        if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) return (path, 0);
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Audio/azan-sunni.m4a", UriKind.Absolute))
            ?? throw new FileNotFoundException("The azan recording is missing.");
        using var source = stream.Stream;
        Directory.CreateDirectory(App.DataDirectory);
        using var target = File.Create(path);
        source.CopyTo(target);
        return (path, 0);
    }

    /// <summary>Plays the azan; <paramref name="ended"/> runs when it finishes or is stopped.</summary>
    internal static void Play(Action ended, double volume = 0.9)
    {
        Stop();
        try
        {
            var player = new MediaPlayer { Volume = volume };
            player.MediaEnded += (_, _) => { if (ReferenceEquals(_player, player)) Stop(); ended(); };
            player.MediaFailed += (_, e) => { AppLog.Write("Azan could not be played: " + e.ErrorException.Message); if (ReferenceEquals(_player, player)) Stop(); ended(); };
            var (file, start) = EnsureFile();
            if (start > 0) player.MediaOpened += (_, _) => player.Position = TimeSpan.FromSeconds(start); // some recordings start with a few quiet seconds
            player.Open(new Uri(file));
            _player = player;
            player.Play();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Write("Azan could not be started: " + ex.Message);
            ended();
        }
    }

    internal static void Stop()
    {
        var player = _player;
        _player = null;
        player?.Close();
    }
}
