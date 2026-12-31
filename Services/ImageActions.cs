using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using Dockhaven.Files;
using Windows.Foundation;
using Windows.Graphics.Imaging;

namespace Dockhaven.Services;

/// <summary>A kind of picture Windows can write.</summary>
internal sealed record ImageFormat(string Name, Guid Encoder, string[] Extensions, bool Lossy = false, bool SeeThrough = false)
{
    internal string Extension => Extensions[0];
}

/// <summary><paramref name="Longest"/> limits the longest side in pixels (0: no limit); nothing is ever made larger.</summary>
internal sealed record ImageOptions(ImageFormat Format, int Percent = 100, int Longest = 0, double Quality = 0.92, bool Replace = false);

/// <summary>The size as the picture is seen, and how many frames or pages the file holds.</summary>
internal sealed record PictureInfo(int Width, int Height, int Frames);

/// <summary>
/// Resize, convert, compress: all of them decode the picture, turn it upright and write a new file with no metadata (so no place,
/// camera or comment). The file is hostile: its bytes and pixels are capped as in the preview.
/// </summary>
internal static class ImageActions
{
    /// <summary>The kinds Windows says it can write on this PC (WebP it can only read; HEIC only with its codec).</summary>
    internal static IReadOnlyList<ImageFormat> Formats()
    {
        ImageFormat[] known =
        [
            new("JPEG", BitmapEncoder.JpegEncoderId, [".jpg", ".jpeg"], Lossy: true),
            new("PNG", BitmapEncoder.PngEncoderId, [".png"], SeeThrough: true),
            new("BMP", BitmapEncoder.BmpEncoderId, [".bmp"]),
            new("GIF", BitmapEncoder.GifEncoderId, [".gif"]),
            new("TIFF", BitmapEncoder.TiffEncoderId, [".tif", ".tiff"], SeeThrough: true),
            new("JPEG XR", BitmapEncoder.JpegXREncoderId, [".jxr", ".wdp"], Lossy: true),
            new("HEIC", BitmapEncoder.HeifEncoderId, [".heic", ".heif"], Lossy: true),
        ];
        var present = BitmapEncoder.GetEncoderInformationEnumerator().Select(info => info.CodecId).ToHashSet();
        return [.. known.Where(format => present.Contains(format.Encoder))];
    }

    internal static (int Width, int Height) Fit(int width, int height, int percent = 100, int longest = 0)
    {
        var side = Math.Max(width, height);
        var scale = (longest > 0 && side > longest ? (double)longest / side : 1) * Math.Clamp(percent, 1, 100) / 100;
        int Scaled(int value) => Math.Max(1, (int)Math.Round(value * scale, MidpointRounding.AwayFromZero));
        return (Scaled(width), Scaled(height));
    }

    internal static Task<PictureInfo> Info(string path) => Read(path, decoder =>
        Task.FromResult(new PictureInfo((int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight, (int)decoder.FrameCount)));

    /// <summary>Writes the new picture and gives its path.</summary>
    internal static Task<string> Save(string source, ImageOptions options, Func<string, Task<bool>> recycle, CancellationToken token)
    {
        // "photo.jpeg" stays "jpeg": only then can the new file take the name of the old one.
        var own = Path.GetExtension(source);
        var extension = options.Format.Extensions.Contains(own, StringComparer.OrdinalIgnoreCase) ? own : options.Format.Extension;
        return MediaOutput.WriteAsync(source, extension, options.Replace, (target, job) => Encode(source, target, options, job), recycle, token);
    }

    private static Task<bool> Encode(string source, string target, ImageOptions options, CancellationToken token) => Read(source, async decoder =>
    {
        // Only the first frame is taken: the rest of an animation or a scan must not be lost with the original.
        if (options.Replace && decoder.FrameCount > 1) throw new MediaActionException("MediaSeveralFrames");
        var (width, height) = Fit((int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight, options.Percent, options.Longest);
        // The scale is applied before the turn, so it is given for the picture as it is stored.
        var turned = decoder.OrientedPixelWidth != decoder.PixelWidth;
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)(turned ? height : width),
            ScaledHeight = (uint)(turned ? width : height),
            InterpolationMode = BitmapInterpolationMode.Fant
        };
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(token);
        var pixels = data.DetachPixelData();
        var alpha = BitmapAlphaMode.Premultiplied;
        if (!options.Format.SeeThrough)
        {
            OnWhite(pixels);
            alpha = BitmapAlphaMode.Ignore;
        }

        try
        {
            using var file = new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite);
            using var output = file.AsRandomAccessStream();
            var encoder = options.Format.Lossy
                ? await BitmapEncoder.CreateAsync(options.Format.Encoder, output, new BitmapPropertySet
                {
                    ["ImageQuality"] = new BitmapTypedValue((float)Math.Clamp(options.Quality, 0.01, 1), PropertyType.Single)
                }).AsTask(token)
                : await BitmapEncoder.CreateAsync(options.Format.Encoder, output).AsTask(token);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, alpha, (uint)width, (uint)height, decoder.DpiX, decoder.DpiY, pixels);
            await encoder.FlushAsync().AsTask(token);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Write("Quick actions, picture: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8"));
            throw new MediaActionException(ex.HResult is unchecked((int)0x88982F50) or unchecked((int)0xC00D5212) ? "MediaCodecMissing" : "MediaFailed", ex);
        }
    });

    private static void OnWhite(byte[] premultiplied)
    {
        for (var i = 0; i < premultiplied.Length; i += 4)
        {
            var rest = 255 - premultiplied[i + 3];
            for (var c = 0; c < 3; c++) premultiplied[i + c] = (byte)Math.Min(255, premultiplied[i + c] + rest);
            premultiplied[i + 3] = 255;
        }
    }

    private static async Task<T> Read<T>(string path, Func<BitmapDecoder, Task<T>> use)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > FilePreviewWindow.ByteLimit) throw new MediaActionException("MediaTooLarge");
            using var stream = file.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            if ((long)decoder.PixelWidth * decoder.PixelHeight > FilePreviewWindow.PixelLimit) throw new MediaActionException("MediaTooLarge");
            return await use(decoder);
        }
        // A damaged or hostile file can make the codecs throw almost anything.
        catch (Exception ex) when (ex is not (MediaActionException or OperationCanceledException))
        {
            AppLog.Write("Quick actions, picture: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8"));
            throw new MediaActionException("MediaCannotRead", ex);
        }
    }
}
