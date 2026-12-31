using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace Dockhaven.Services;

/// <summary>What is known about a video file. Zero means Windows could not tell.</summary>
internal readonly record struct VideoFacts(int Width, int Height, double DurationSeconds, long SizeBytes, double FrameRate)
{
    internal bool HasPicture => Width > 0 && Height > 0;
}

/// <summary>
/// Reads a video's real size, length and frame rate with Windows' own file properties (no ffmpeg needed), makes a
/// small preview picture, and words the result for the settings page.
/// </summary>
internal static class WallpaperProbe
{
    // WebView2 (Chromium) plays the video, and it has no demuxer for WMV or AVI, so those are not offered.
    internal static readonly string[] Extensions = [".mp4", ".m4v", ".mov", ".webm"];
    /// <summary>Formats that look like video but that the wallpaper player cannot play (for a clear message instead of a black desktop).</summary>
    internal static readonly string[] UnplayableExtensions = [".wmv", ".avi"];

    internal static bool IsUnplayableVideo(string path) =>
        UnplayableExtensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    internal static string DialogFilter => "*" + string.Join(";*", Extensions);

    internal static bool IsVideoFile(string path) =>
        Extensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Windows reports the frame rate as frames per 1000 seconds.</summary>
    internal static double FrameRateFromWindows(object? raw) => raw switch
    {
        uint value => value / 1000d,
        int value when value > 0 => value / 1000d,
        _ => 0
    };

    /// <summary>Uses what the main reading found and fills the gaps from the fallback; size always comes from the file itself.</summary>
    internal static VideoFacts Merge(VideoFacts main, VideoFacts fallback) => new(
        main.Width > 0 && main.Height > 0 ? main.Width : fallback.Width,
        main.Width > 0 && main.Height > 0 ? main.Height : fallback.Height,
        main.DurationSeconds > 0 ? main.DurationSeconds : fallback.DurationSeconds,
        main.SizeBytes > 0 ? main.SizeBytes : fallback.SizeBytes,
        main.FrameRate > 0 ? main.FrameRate : fallback.FrameRate);

    /// <summary>A size class for the picture: 4K, 1440p, 1080p, 720p, or the plain size.</summary>
    internal static string ResolutionClass(int width, int height)
    {
        var longSide = Math.Max(width, height);
        if (longSide <= 0) return "";
        return longSide switch { >= 3800 => "4K", >= 2500 => "1440p", >= 1900 => "1080p", >= 1270 => "720p", _ => "" };
    }

    /// <summary>True when a PC dropped more than 5% of at least 300 played frames: the file is too heavy for it.</summary>
    internal static bool DropsTooMany(int dropped, int total) => total >= 300 && dropped > total * 0.05;

    /// <summary>A longest believable video (a month); a NaN, negative or enormous length from a damaged file counts as unknown (0).</summary>
    internal const double MaxDurationSeconds = 31 * 24 * 3600;

    internal static double BoundDuration(double seconds) => double.IsFinite(seconds) && seconds is > 0 and <= MaxDurationSeconds ? seconds : 0;

    internal static string FormatDuration(double seconds)
    {
        seconds = BoundDuration(seconds);
        if (seconds <= 0) return "";
        var time = TimeSpan.FromSeconds(Math.Round(seconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
    }

    internal static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "";
        var culture = CultureInfo.CurrentCulture;
        return bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0", culture) + " GB"
            : bytes >= 1L << 20 ? (bytes / (double)(1L << 20)).ToString("0.#", culture) + " MB"
            : Math.Max(1, bytes / 1024).ToString(culture) + " KB";
    }

    /// <summary>"3840 × 2160 · 4K · 0:15 · 30 fps · 24 MB"; what Windows could not tell is left out.</summary>
    internal static string Summary(VideoFacts facts)
    {
        var parts = new List<string>();
        if (facts.HasPicture)
        {
            parts.Add($"{facts.Width} × {facts.Height}");
            if (ResolutionClass(facts.Width, facts.Height) is { Length: > 0 } label) parts.Add(label);
        }
        if (FormatDuration(facts.DurationSeconds) is { Length: > 0 } length) parts.Add(length);
        if (facts.FrameRate > 0) parts.Add(Math.Round(facts.FrameRate, facts.FrameRate % 1 < 0.05 ? 0 : 2).ToString(CultureInfo.CurrentCulture) + " fps");
        if (FormatSize(facts.SizeBytes) is { Length: > 0 } size) parts.Add(size);
        return string.Join(" · ", parts);
    }

    internal static VideoFacts Facts(LibraryVideo video) => new(video.Width, video.Height, video.DurationSeconds, video.SizeBytes, video.FrameRate);

    /// <summary>The file's facts, or null when it cannot be opened (missing, locked, no access).</summary>
    internal static async Task<VideoFacts?> ReadAsync(string path)
    {
        long size;
        try { size = new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        var fromFile = new VideoFacts(0, 0, 0, size, 0);
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            var video = await file.Properties.GetVideoPropertiesAsync();
            double rate = 0;
            try
            {
                var extra = await file.Properties.RetrievePropertiesAsync(["System.Video.FrameRate"]);
                rate = extra.TryGetValue("System.Video.FrameRate", out var raw) ? FrameRateFromWindows(raw) : 0;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
            return Merge(new VideoFacts((int)video.Width, (int)video.Height, BoundDuration(video.Duration.TotalSeconds), size, rate), fromFile);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            AppLog.Write("Wallpaper library: Windows could not read the video's properties (" + ex.Message + ")");
            return fromFile;
        }
    }

    /// <summary>Makes (or reuses) a small preview picture for a video; null when Windows has none for this format.</summary>
    internal static async Task<string?> ThumbnailAsync(string path, string id)
    {
        try
        {
            var target = WallpaperLibrary.ThumbnailPath(WallpaperLibrary.ThumbnailFolder, id);
            if (File.Exists(target)) return target;
            // Thumbnail providers of other programs run for this, so the helper process makes the picture.
            var thumbnail = await Task.Run(() => ShellHelper.Thumbnails.TrySend(ShellHelper.Op.Image, path, out var picture, 360, 0x8 /* a thumbnail, no icon */)
                ? picture : null); // the card's own placeholder goes before a generic icon
            if (thumbnail is null) return null;
            Directory.CreateDirectory(WallpaperLibrary.ThumbnailFolder);
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(thumbnail) } };
            using (var input = new MemoryStream())
            {
                encoder.Save(input);
                input.Position = 0;
                await WriteAtomicAsync(input, target);
            }
            return target;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            AppLog.Write("Wallpaper library: no preview picture (" + ex.Message + ")");
            return null;
        }
    }

    /// <summary>Copies the stream into a temporary file next to <paramref name="target"/> and renames it, so a write that fails part-way never leaves a truncated picture that later calls would trust.</summary>
    internal static async Task WriteAtomicAsync(Stream input, string target)
    {
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var output = File.Create(temporary))
                await input.CopyToAsync(output);
            File.Move(temporary, target, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>The preview picture is only a copy kept by Dockhaven, so it is the one file removing an entry may delete.</summary>
    internal static void DeleteThumbnail(string id)
    {
        try { File.Delete(WallpaperLibrary.ThumbnailPath(WallpaperLibrary.ThumbnailFolder, id)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
