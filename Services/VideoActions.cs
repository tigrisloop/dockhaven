using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace Dockhaven.Services;

/// <summary>A kind of video to write.</summary>
internal sealed record VideoFormat(string Name, string Extension);

/// <summary><paramref name="Limit"/> caps the short side ("720p"; 0: as it is). A null <paramref name="End"/> is the end of the video.</summary>
internal sealed record VideoOptions(VideoFormat Format, int Limit = 0, TimeSpan Start = default, TimeSpan? End = null, bool Replace = false);

/// <summary>The size as the video is seen, its length and frames per second. <paramref name="Turned"/>: it is stored lying down.</summary>
internal sealed record VideoInfo(uint Width, uint Height, TimeSpan Duration, double FrameRate, bool Turned);

/// <summary>
/// Converts and trims a video with Windows' transcoder and codecs. The new file keeps none of the source's title, names, comment,
/// recording date or place.
/// </summary>
internal static class VideoActions
{
    internal static readonly IReadOnlyList<VideoFormat> Formats = [new("MP4", ".mp4"), new("WMV", ".wmv")];

    /// <summary>The details the transcoder carries over from the source that are about people, places or times.</summary>
    private static readonly string[] Personal = ["System.Title", "System.Author", "System.Music.Artist", "System.Comment",
        "System.Music.AlbumTitle", "System.Copyright", "System.Keywords", "System.Media.DateEncoded"];

    internal static (uint Width, uint Height) Fit(uint width, uint height, int limit)
    {
        var side = Math.Min(width, height);
        var scale = limit > 0 && side > limit ? (double)limit / side : 1;
        // Encoders take even numbers only, and the result is never larger than the source.
        uint Even(uint value) => Math.Max(2, Math.Min((uint)Math.Round(value * scale / 2, MidpointRounding.AwayFromZero) * 2, value & ~1u));
        return (Even(width), Even(height));
    }

    /// <summary>"75", "1:15" or "1:02:03.5"; null for anything else.</summary>
    internal static TimeSpan? ParseTime(string text)
    {
        var plain = string.Concat(text.Trim().Select(c => char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : c == '٫' ? '.' : c));
        var parts = plain.Split(':');
        if (parts.Length > 3) return null;
        var seconds = 0.0;
        for (var i = 0; i < parts.Length; i++)
        {
            var style = i == parts.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (!double.TryParse(parts[i], style, CultureInfo.InvariantCulture, out var value) || (i > 0 && value >= 60)) return null;
            seconds = seconds * 60 + value;
        }
        return seconds <= 1_000_000 ? TimeSpan.FromSeconds(seconds) : null;
    }

    /// <summary>The part to keep, from what was typed. Empty means from the start, or to the end; an end past the video is its end.</summary>
    internal static (TimeSpan Start, TimeSpan End)? Range(string start, string end, TimeSpan duration)
    {
        var from = string.IsNullOrWhiteSpace(start) ? TimeSpan.Zero : ParseTime(start);
        var to = string.IsNullOrWhiteSpace(end) ? duration : ParseTime(end);
        if (from is not { } a || to is not { } b) return null;
        if (b > duration) b = duration;
        return a < b ? (a, b) : null;
    }

    internal static async Task<VideoInfo> Info(string path)
    {
        try
        {
            // Not through MediaClip: Windows keeps its first reading of a path, also after the file there was replaced.
            var file = await StorageFile.GetFileFromPathAsync(path);
            var stored = await file.Properties.GetVideoPropertiesAsync();
            if (stored.Width == 0 || stored.Height == 0 || stored.Duration <= TimeSpan.Zero) throw new MediaActionException("MediaCannotRead");
            var frames = (await MediaEncodingProfile.CreateFromFileAsync(file)).Video?.FrameRate;
            var rate = frames is null || frames.Denominator == 0 ? 0 : (double)frames.Numerator / frames.Denominator;
            // A phone stores an upright video lying down and says how to turn it.
            var turned = stored.Orientation is Windows.Storage.FileProperties.VideoOrientation.Rotate90
                or Windows.Storage.FileProperties.VideoOrientation.Rotate270;
            return turned
                ? new VideoInfo(stored.Height, stored.Width, stored.Duration, rate, true)
                : new VideoInfo(stored.Width, stored.Height, stored.Duration, rate, false);
        }
        catch (Exception ex) when (ex is not (MediaActionException or OperationCanceledException))
        {
            throw Failure(ex, "MediaCannotRead");
        }
    }

    /// <summary>Writes the new video and gives its path. <paramref name="progress"/> runs from 0 to 100.</summary>
    internal static Task<string> Save(string source, VideoOptions options, IProgress<double>? progress,
        Func<string, Task<bool>> recycle, CancellationToken token) =>
        MediaOutput.WriteAsync(source, options.Format.Extension, options.Replace,
            (target, job) => Encode(source, target, options, progress, job), recycle, token);

    private static async Task Encode(string source, string target, VideoOptions options, IProgress<double>? progress, CancellationToken token)
    {
        var info = await Info(source);
        var end = options.End is { } chosen && chosen < info.Duration ? chosen : info.Duration;
        if (options.Start < TimeSpan.Zero || options.Start >= end) throw new MediaActionException("MediaBadTrim");
        try
        {
            var input = await StorageFile.GetFileFromPathAsync(source).AsTask(token);
            File.Create(target).Dispose();
            var output = await StorageFile.GetFileFromPathAsync(target).AsTask(token);
            // Not a MediaComposition: it trims by what Windows first read of a path, also after another file took that name.
            var transcoder = new MediaTranscoder { AlwaysReencode = true };
            if (options.Start > TimeSpan.Zero) transcoder.TrimStartTime = options.Start;
            if (end < info.Duration) transcoder.TrimStopTime = end;
            var prepared = await transcoder.PrepareFileTranscodeAsync(input, output, Profile(info, options)).AsTask(token);
            if (!prepared.CanTranscode) throw Reason(prepared.FailureReason);
            await prepared.TranscodeAsync().AsTask(token, progress!);
            await output.Properties.SavePropertiesAsync(Personal.Select(name => new KeyValuePair<string, object>(name, null!))).AsTask(token);
            if (options.Format.Extension == ".mp4")
            {
                using var file = new FileStream(target, FileMode.Open, FileAccess.ReadWrite);
                BlankPlace(file, 0, file.Length);
            }
        }
        catch (Exception ex) when (ex is not (MediaActionException or OperationCanceledException))
        {
            token.ThrowIfCancellationRequested(); // a cancelled encoder may report its end as an error
            throw Failure(ex, "MediaFailed");
        }
    }

    /// <summary>
    /// The transcoder copies a phone's place tag into an MP4, and no property clears it. The box is blanked where it stands, so
    /// nothing else in the file moves.
    /// </summary>
    private static void BlankPlace(Stream file, long from, long to)
    {
        Span<byte> head = stackalloc byte[8];
        for (var at = from; at + 8 <= to;)
        {
            file.Position = at;
            file.ReadExactly(head);
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            var header = 8;
            var type = BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
            if (size == 1) // a box past 4 GB: its length follows
            {
                file.ReadExactly(head);
                (size, header) = ((long)BinaryPrimitives.ReadUInt64BigEndian(head), 16);
            }
            else if (size == 0) size = to - at;
            if (size < header || size > to - at) return;
            if (type is 0x6D6F6F76 or 0x75647461 or 0x7472616B) BlankPlace(file, at + header, at + size); // moov, udta, trak
            else if (type is 0xA978797A or 0x6C6F6369) // ©xyz, loci
            {
                file.Position = at + 4;
                file.Write("free"u8);
                file.Position = at + header;
                file.Write(new byte[size - header]);
            }
            at += size;
        }
    }

    private static MediaEncodingProfile Profile(VideoInfo info, VideoOptions options)
    {
        var profile = options.Format.Extension == ".wmv"
            ? MediaEncodingProfile.CreateWmv(VideoEncodingQuality.HD1080p)
            : MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        var (width, height) = Fit(info.Width, info.Height, options.Limit);
        // The transcoder turns the picture itself and takes the size as stored.
        (profile.Video.Width, profile.Video.Height) = info.Turned ? (height, width) : (width, height);
        var rate = info.FrameRate is > 0 and <= 240 ? info.FrameRate : 30;
        (profile.Video.FrameRate.Numerator, profile.Video.FrameRate.Denominator) = ((uint)Math.Round(rate * 1000), 1000);
        profile.Video.Bitrate = (uint)Math.Clamp(width * (double)height * rate * 0.12, 500_000, 40_000_000);
        return profile;
    }

    private static MediaActionException Reason(TranscodeFailureReason reason) =>
        new(reason == TranscodeFailureReason.CodecNotFound ? "MediaCodecMissing" : "MediaFailed");

    private static MediaActionException Failure(Exception ex, string otherwise)
    {
        AppLog.Write("Quick actions, video: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8"));
        return new(ex.HResult == unchecked((int)0xC00D5212) ? "MediaCodecMissing" : otherwise, ex);
    }
}
