using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

/// <summary>
/// The other end of dockhaven-shell.exe (native/src/shell.rs). Every call that loads icon or thumbnail add-ons of other
/// programs is made there, so an add-on that crashes or hangs costs that process and not the dock. The helper is started
/// when a picture is asked for and exits after being idle; it is never read in this process instead.
/// A request that fails is told apart from one Windows has no picture for: it gives a stand-in, Windows' own generic
/// icon (<see cref="IsStandIn"/>). Callers prefer a picture of their own to it, and keep no stand-in, so that the real
/// icon is asked for again. That file is left alone for a while. After two failures in a row, or a helper that does not
/// start, nothing is asked for a minute.
/// </summary>
internal sealed class ShellHelper(string exe, TimeSpan timeout, int idleMilliseconds = 60_000, Func<long>? clock = null,
    ConcurrentDictionary<string, long>? broken = null) : IDisposable
{
    internal enum Op : byte { FileIcon = 1, NameIcon = 2, FileKind = 3, FolderKind = 4, Image = 5, Crash = 100, Hang = 101, StickOnExit = 102, LeaveChild = 103 }

    private const int LargestSide = 1024, LongestPath = 32767;
    private const long ForgiveAfter = 10 * 60 * 1000, SkipFor = 60 * 1000;

    private static readonly ConditionalWeakTable<ImageSource, string> StandInMarks = new();
    private static readonly ConcurrentDictionary<uint, BitmapSource> StandIns = new();
    private static readonly ConcurrentDictionary<string, long> SharedBroken = new(StringComparer.OrdinalIgnoreCase);
    // Two for icons, so that the window thread never waits behind a request of another thread that hangs.
    private static readonly ShellHelper ForWindows = new(DefaultPath, TimeSpan.FromSeconds(5), broken: SharedBroken);
    private static readonly ShellHelper ForOthers = new(DefaultPath, TimeSpan.FromSeconds(5), broken: SharedBroken);

    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, long> _broken = broken ?? new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<long> _now = clock ?? (() => Environment.TickCount64);
    private Process? _process;
    private int _failures;
    private long _skipUntil = long.MinValue;

    internal static Func<bool> OnWindowThread { get; set; } = () => System.Windows.Application.Current?.Dispatcher.CheckAccess() == true;
    internal static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "dockhaven-shell.exe");
    internal static ShellHelper Shared => OnWindowThread() ? ForWindows : ForOthers;
    /// <summary>A video's picture can take long and no icon should wait for it: a helper of its own.</summary>
    internal static ShellHelper Thumbnails { get; } = new(DefaultPath, TimeSpan.FromSeconds(30));

    internal int? ProcessId { get { lock (_gate) return _process?.Id; } }

    /// <summary>
    /// True: <paramref name="picture"/> is what Windows has, frozen, or null when it has none. False: the helper failed
    /// or was not asked, and the picture is the stand-in.
    /// </summary>
    internal bool TrySend(Op op, string path, out BitmapSource? picture, int size = 0, uint flags = 0)
    {
        picture = null;
        if (path.Length is 0 or > LongestPath || path.Contains('\0') || size is < 0 or > LargestSide) return true;
        lock (_gate)
        {
            var now = _now();
            if (now >= _skipUntil && !(_broken.TryGetValue(path, out var since) && now - since <= ForgiveAfter))
            {
                try
                {
                    picture = Ask(op, path, size, flags);
                    _failures = 0;
                    return true;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or Win32Exception)
                {
                    // A helper that never started says nothing about the file.
                    var started = _process is not null;
                    if (started) _broken[path] = _now();
                    if (!started || ++_failures >= 2) (_skipUntil, _failures) = (_now() + SkipFor, 0);
                    Stop();
                    AppLog.Write("Shell helper: no picture (" + ex.Message + ")");
                }
            }
        }
        picture = StandIn(path, op);
        return false;
    }

    /// <summary>Forgets which files failed and that the helper was to be left alone.</summary>
    internal void Forgive()
    {
        lock (_gate)
        {
            _broken.Clear();
            (_skipUntil, _failures) = (long.MinValue, 0);
        }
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
    internal static BitmapSource? StandIn(string path, Op op = Op.FileIcon)
    {
        var kind = op == Op.FolderKind || ShortcutPolicy.IsLocalFullPath(path) && Directory.Exists(path) ? 3u /* a folder */
            : op == Op.NameIcon || InstalledApp.IsShellTarget(path) || Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk" ? 2u /* an app */
            : 0u /* a document */;
        if (StandIns.TryGetValue(kind, out var known)) return known;
        var info = new StockIcon { Size = (uint)Marshal.SizeOf<StockIcon>() };
        if (SHGetStockIconInfo(kind, 0 /* SHGSI_ICONLOCATION */, ref info) != 0
            || ApplicationIconProvider.GetForResource(info.Path, info.Index) is not { } picture) return null;
        picture = StandIns.GetOrAdd(kind, picture);
        MarkStandIn(picture);
        return picture;
    }

    /// <summary>For a picture made from a stand-in (a group's tile): it is not to be kept either.</summary>
    internal static void MarkStandIn(ImageSource picture) => StandInMarks.AddOrUpdate(picture, "");

    internal static bool IsStandIn(object? picture) => picture is ImageSource source && StandInMarks.TryGetValue(source, out _);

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
