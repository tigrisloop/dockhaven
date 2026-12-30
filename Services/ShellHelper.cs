using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

/// <summary>
/// The other end of dockhaven-shell.exe (native/src/shell.rs). Every call that loads icon or thumbnail add-ons of other
/// programs is made there, so an add-on that crashes or hangs costs that process and not the dock. The helper is started
/// when a picture is asked for and exits after being idle. A request that fails shows Windows' own generic icon (nothing
/// with <paramref name="generic"/> off) and that file is left alone for a while; it is never read in this process instead.
/// </summary>
internal sealed class ShellHelper(string exe, TimeSpan timeout, int idleMilliseconds = 60_000, bool generic = true) : IDisposable
{
    internal enum Op : byte { FileIcon = 1, NameIcon = 2, FileKind = 3, FolderKind = 4, Image = 5, Crash = 100, Hang = 101 }

    private const int LargestSide = 1024, LongestPath = 32767;
    private const long ForgiveAfter = 10 * 60 * 1000;

    private readonly object _gate = new();
    private readonly Dictionary<string, long> _broken = new(StringComparer.OrdinalIgnoreCase);
    private Process? _process;

    internal static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "dockhaven-shell.exe");
    internal static ShellHelper Shared { get; } = new(DefaultPath, TimeSpan.FromSeconds(5));
    /// <summary>A video's picture can take long and no icon should wait for it: a helper of its own.</summary>
    internal static ShellHelper Thumbnails { get; } = new(DefaultPath, TimeSpan.FromSeconds(30), generic: false);

    internal int? ProcessId { get { lock (_gate) return _process?.Id; } }

    /// <summary>The picture, frozen; null when Windows has none for this.</summary>
    internal BitmapSource? Send(Op op, string path, int size = 0, uint flags = 0)
    {
        if (path.Length is 0 or > LongestPath || path.Contains('\0') || size is < 0 or > LargestSide) return null;
        lock (_gate)
        {
            if (!_broken.TryGetValue(path, out var since) || Environment.TickCount64 - since > ForgiveAfter)
            {
                try { return Ask(op, path, size, flags); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or Win32Exception)
                {
                    // A helper that never started says nothing about the file.
                    if (_process is not null) _broken[path] = Environment.TickCount64;
                    Stop();
                    AppLog.Write("Shell helper: no picture (" + ex.Message + ")");
                }
            }
        }
        return generic ? Generic(path, op) : null;
    }

    private BitmapSource? Ask(Op op, string path, int size, uint flags)
    {
        var text = MemoryMarshal.AsBytes(path.AsSpan());
        var request = new byte[13 + text.Length];
        BinaryPrimitives.WriteInt32LittleEndian(request, 9 + text.Length);
        request[4] = (byte)op;
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(5), size);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(9), flags);
        text.CopyTo(request.AsSpan(13));

        for (var again = false; ; again = true)
        {
            if (_process is { HasExited: true }) Stop();
            var process = _process ??= Start();
            var state = 0; // 1: the time is up, 2: the reply is in
            using var limit = new Timer(_ =>
            {
                if (Interlocked.CompareExchange(ref state, 1, 0) == 0) Kill(process);
            }, null, timeout, Timeout.InfiniteTimeSpan);
            try
            {
                var input = process.StandardInput.BaseStream;
                input.Write(request);
                input.Flush();
                var image = ReadReply(process.StandardOutput.BaseStream);
                if (Interlocked.Exchange(ref state, 2) == 1) Stop();
                return image;
            }
            // It left for being idle just as this was sent (exit code 0): once more, with a new one.
            catch (IOException) when (!again && process.WaitForExit(1000) && process.ExitCode == 0) { Stop(); }
        }
    }

    private Process Start()
    {
        if (!ShortcutPolicy.Allowed(exe)) throw new InvalidOperationException("The helper's path is not allowed.");
        return Process.Start(new ProcessStartInfo(exe, idleMilliseconds.ToString(CultureInfo.InvariantCulture))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            WorkingDirectory = Environment.SystemDirectory // so that it holds no folder of the person
        }) ?? throw new InvalidOperationException("The helper did not start.");
    }

    internal static BitmapSource? ReadReply(Stream stream)
    {
        Span<byte> header = stackalloc byte[8];
        stream.ReadExactly(header[..1]);
        if (header[0] == 1) return null;
        if (header[0] != 0) throw new InvalidDataException("Unknown reply.");
        stream.ReadExactly(header);
        var width = BinaryPrimitives.ReadUInt32LittleEndian(header);
        var height = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        if (width is 0 or > LargestSide || height is 0 or > LargestSide) throw new InvalidDataException("Impossible picture size.");
        var pixels = new byte[width * height * 4];
        stream.ReadExactly(pixels);
        var image = BitmapSource.Create((int)width, (int)height, 96, 96, PixelFormats.Pbgra32, null, pixels, (int)width * 4);
        image.Freeze();
        return image;
    }

    /// <summary>Windows' own icon for an app, a folder or a document. Read from its resources: no add-on is loaded.</summary>
    internal BitmapSource? Generic(string path, Op op = Op.FileIcon)
    {
        var kind = op == Op.FolderKind || ShortcutPolicy.IsLocalFullPath(path) && Directory.Exists(path) ? 3u /* a folder */
            : op == Op.NameIcon || InstalledApp.IsShellTarget(path) || Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk" ? 2u /* an app */
            : 0u /* a document */;
        var info = new StockIcon { Size = (uint)Marshal.SizeOf<StockIcon>() };
        return SHGetStockIconInfo(kind, 0 /* SHGSI_ICONLOCATION */, ref info) == 0
            ? ApplicationIconProvider.GetForResource(info.Path, info.Index) : null;
    }

    private static void Kill(Process process)
    {
        try { process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException) { } // gone already
    }

    private void Stop()
    {
        if (_process is null) return;
        Kill(_process);
        _process.WaitForExit(2000);
        _process.Dispose();
        _process = null;
    }

    public void Dispose()
    {
        lock (_gate) Stop();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StockIcon
    {
        public uint Size;
        public nint Icon;
        public int SystemIndex;
        public int Index;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetStockIconInfo(uint id, uint flags, ref StockIcon info);
}
