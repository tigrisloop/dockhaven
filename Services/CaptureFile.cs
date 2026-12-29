using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

/// <summary>
/// Where a capture goes when the person asks: a PNG in the save folder, or the clipboard. It writes exactly the picture it is given,
/// which is the one with blur and cover in its pixels, and logs nothing.
/// </summary>
internal static class CaptureFile
{
    /// <summary>A folder Dockhaven may write to: a full path on a local drive, as for the voice memos.</summary>
    internal static bool Usable(string? folder) => ShortcutPolicy.IsLocalFullPath(folder) && folder!.Length <= 260;

    /// <summary>The chosen save folder when it is usable, else Pictures\Dockhaven.</summary>
    internal static string Folder(string? chosen) => Usable(chosen) ? chosen!
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Dockhaven");

    /// <summary>
    /// Writes the picture and returns where. <paramref name="previous"/> is the file this same capture was saved to before: it is
    /// replaced, so that no earlier picture of it (without a later blur) stays behind. Without it a new file is made in
    /// <paramref name="folder"/> and no existing file is touched.
    /// </summary>
    internal static string Save(BitmapSource picture, string folder, string? previous, DateTime now)
    {
        if (previous is not null) folder = Path.GetDirectoryName(previous)!;
        Directory.CreateDirectory(folder);
        RemoveAbandoned(folder);
        // Written beside the target first: a write that fails leaves the target as it was.
        var written = Path.Combine(folder, StagingName());
        try
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(picture));
            using (var file = new FileStream(written, FileMode.CreateNew)) png.Save(file);
            if (previous is not null)
            {
                File.Move(written, previous, overwrite: true);
                return previous;
            }
            var name = "Capture " + now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
            var path = Path.Combine(folder, name + ".png");
            for (var n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{name} ({n}).png");
            File.Move(written, path);
            return path;
        }
        finally { File.Delete(written); } // nothing to do once it has been moved
    }

    /// <summary>The name a picture is written under before it takes its own.</summary>
    internal static string StagingName() => $"dockhaven-capture-{Guid.NewGuid():N}.partial";

    private static readonly Regex Staged = new(@"^dockhaven-capture-[0-9a-f]{32}\.partial\z");

    /// <summary>
    /// A save that Windows or a forced exit ended leaves its picture under the staging name. The next save into the folder removes
    /// it; only a file whose whole name is that pattern is touched.
    /// </summary>
    private static void RemoveAbandoned(string folder)
    {
        try
        {
            foreach (var file in Directory.GetFiles(folder, "dockhaven-capture-*.partial"))
                if (Staged.IsMatch(Path.GetFileName(file)))
                    try { File.Delete(file); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // held open: the next save tries again
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the save that follows says what is wrong
    }

    /// <summary>What a write can fail with: the disk, the folder, or Windows' own PNG writer.</summary>
    internal static bool Failed(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or ExternalException or OutOfMemoryException;

    /// <summary>Puts the picture on the clipboard; false when another program keeps the clipboard busy.</summary>
    internal static bool Copy(BitmapSource picture)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try { Clipboard.SetImage(picture); return true; }
            catch (ExternalException) { Thread.Sleep(60); }
        }
        return false;
    }
}
