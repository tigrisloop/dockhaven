using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace Dockhaven.Services.Ai;

/// <summary>
/// Voice input as a window of Mars uses it: records until <paramref name="stop"/> completes, tells its state by a UiText key and
/// gives what was said.
/// </summary>
internal delegate Task<(string Text, string? ErrorKey)> MarsHear(Task stop, Action<string> state, CancellationToken token);

/// <summary>One file of a pinned download.</summary>
internal sealed record WhisperFile(string Address, long Size, string Sha256);

internal sealed record WhisperModel(string Id, string Name, WhisperFile File)
{
    internal string FileName => $"ggml-{Id}.bin";
}

/// <summary>
/// Local Whisper: voice input that stays on this PC. The person picks a model; then the official whisper.cpp program and that
/// model are downloaded, each with a fixed address, size and SHA-256. What is installed is what is in the folder: there is no
/// setting, so a restored backup cannot switch it on.
/// </summary>
internal sealed class LocalWhisper
{
    internal const string Version = "v1.9.2";
    private const string Releases = "https://github.com/ggml-org/whisper.cpp/releases/download/";
    private const string Repository = "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/";

    internal static readonly WhisperFile Program = new($"{Releases}{Version}/whisper-bin-x64.zip", 8_194_445,
        "49dcc16de826f20bd53d44f947a1ae49dfa81f86cad67a64d80820cb192d674a");

    /// <summary>The multilingual models; the sizes and hashes are those of the files at that revision.</summary>
    internal static readonly IReadOnlyList<WhisperModel> Models =
    [
        Pinned("tiny", "Tiny", 77_691_713, "be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21"),
        Pinned("base", "Base", 147_951_465, "60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe"),
        Pinned("small", "Small", 487_601_967, "1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b"),
        Pinned("large-v3-turbo-q5_0", "Large v3 Turbo", 574_041_195, "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2")
    ];

    private static WhisperModel Pinned(string id, string name, long size, string sha256) => new(id, name, new($"{Repository}ggml-{id}.bin", size, sha256));

    private static LocalWhisper? _shared;

    /// <summary>The one of the running dock.</summary>
    internal static LocalWhisper Shared => _shared ??= new(Path.Combine(DataFolder.Root, "whisper"));

    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(60);

    private readonly string _folder;
    private readonly HttpMessageHandler? _handler;
    private readonly WhisperFile _program;
    private CancellationTokenSource? _install;

    /// <summary>The longest one recording: the microphone is never left open.</summary>
    internal TimeSpan Longest { get; init; } = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TranscriptLimit = TimeSpan.FromMinutes(3);
    private const int MissingDll = unchecked((int)0xC0000135);

    private readonly Func<string, Task, Action, Task<string?>> _record;
    private readonly Func<ProcessStartInfo, CancellationToken, Task<(int Code, string Output)>> _run;

    internal LocalWhisper(string folder, HttpMessageHandler? handler = null, WhisperFile? program = null, IReadOnlyList<WhisperModel>? models = null,
        Func<string, Task, Action, Task<string?>>? record = null,
        Func<ProcessStartInfo, CancellationToken, Task<(int Code, string Output)>>? run = null)
    {
        (_record, _run) = (record ?? RecordAsync, run ?? RunAsync);
        _folder = folder;
        _handler = handler;
        _program = program ?? Program;
        Offered = models ?? Models;
    }

    internal IReadOnlyList<WhisperModel> Offered { get; }

    private string ProgramFolder => Path.Combine(_folder, Version);
    private string Cli => Path.Combine(ProgramFolder, "whisper-cli.exe");

    /// <summary>The model that is ready to use, or null. A file is only given its name once its hash was right.</summary>
    internal WhisperModel? Installed => File.Exists(Cli) ? Offered.FirstOrDefault(Has) : null;

    private bool Has(WhisperModel model)
    {
        var file = new FileInfo(Path.Combine(_folder, model.FileName));
        return file.Exists && file.Length == model.File.Size;
    }

    /// <summary>The model being downloaded, how far that is, and why the last download failed (a UiText key).</summary>
    internal WhisperModel? Installing { get; private set; }
    internal int Percent { get; private set; }
    internal string? ErrorKey { get; private set; }

    /// <summary>Raised when one of those changes, also on a thread-pool thread.</summary>
    internal event Action? Changed;

    internal long DownloadSize(WhisperModel model) => (File.Exists(Cli) ? 0 : _program.Size) + (Has(model) ? 0 : model.File.Size);

    /// <summary>Fetches what is missing for the model; only one download at a time. It does not throw: see <see cref="ErrorKey"/>.</summary>
    internal async Task InstallAsync(WhisperModel model)
    {
        if (Installing is not null) return;
        // Not disposed: it has no timer, and Stop may still hold it.
        var stop = _install = new CancellationTokenSource();
        (Installing, Percent, ErrorKey) = (model, 0, null);
        Changed?.Invoke();
        try { await FetchAllAsync(model, stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            AppLog.Write("Local Whisper download: " + ex.GetType().Name);
            ErrorKey = ex is InvalidDataException ? "MarsVoiceBadFile" : "MarsVoiceDownloadFailed";
        }
        finally
        {
            _install = null;
            Installing = null;
            Changed?.Invoke();
        }
    }

    internal void CancelInstall() => _install?.Cancel();

    private async Task FetchAllAsync(WhisperModel model, CancellationToken token)
    {
        Directory.CreateDirectory(_folder);
        long total = DownloadSize(model), done = 0;
        void Add(int bytes)
        {
            done += bytes;
            var percent = (int)(done * 100 / total);
            if (percent == Percent) return;
            Percent = percent;
            Changed?.Invoke();
        }

        using var client = _handler is null ? new HttpClient() : new HttpClient(_handler, disposeHandler: false);
        if (!File.Exists(Cli))
        {
            var zip = Path.Combine(_folder, "program.zip");
            var unpacked = ProgramFolder + ".part";
            try
            {
                await FetchAsync(client, _program, zip, Add, token).ConfigureAwait(false);
                Delete(unpacked);
                Directory.CreateDirectory(unpacked);
                using (var archive = ZipFile.OpenRead(zip))
                    // Only the file's own name is used: nothing can be written outside the folder.
                    foreach (var entry in archive.Entries)
                        if (Path.GetFileName(entry.FullName) is { Length: > 0 } name && name != "..")
                            entry.ExtractToFile(Path.Combine(unpacked, name), overwrite: true);
                if (!File.Exists(Path.Combine(unpacked, Path.GetFileName(Cli)))) throw new InvalidDataException();
                Delete(ProgramFolder);
                Directory.Move(unpacked, ProgramFolder);
            }
            finally
            {
                File.Delete(zip);
                Delete(unpacked);
            }
        }
        if (!Has(model)) await FetchAsync(client, model.File, Path.Combine(_folder, model.FileName), Add, token).ConfigureAwait(false);
        DeleteOthers(model);
    }

    /// <summary>Downloads to a file beside <paramref name="path"/> and gives it that name only when size and hash are right.</summary>
    private static async Task FetchAsync(HttpClient client, WhisperFile file, string path, Action<int> add, CancellationToken token)
    {
        var part = path + ".part";
        try
        {
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(token);
            quiet.CancelAfter(Silence);
            using var response = await client.GetAsync(file.Address, HttpCompletionOption.ResponseHeadersRead, quiet.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length != file.Size) throw new InvalidDataException();

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long written = 0;
            using (var input = await response.Content.ReadAsStreamAsync(quiet.Token).ConfigureAwait(false))
            using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                var buffer = new byte[65536];
                int read;
                while ((read = await input.ReadAsync(buffer, quiet.Token).ConfigureAwait(false)) > 0)
                {
                    quiet.CancelAfter(Silence); // it may take long, but it may not stand still
                    written += read;
                    if (written > file.Size) throw new InvalidDataException();
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), quiet.Token).ConfigureAwait(false);
                    add(read);
                }
            }
            if (written != file.Size || Convert.ToHexStringLower(hash.GetHashAndReset()) != file.Sha256) throw new InvalidDataException();
            File.Move(part, path, overwrite: true);
        }
        finally { File.Delete(part); }
    }

    /// <summary>One model and one program are kept. One that is in use stays until the next time.</summary>
    private void DeleteOthers(WhisperModel kept)
    {
        try
        {
            foreach (var file in Directory.GetFiles(_folder, "ggml-*.bin"))
                if (Path.GetFileName(file) != kept.FileName) File.Delete(file);
            // What a download that was killed left.
            foreach (var file in Directory.GetFiles(_folder, "*.part")) File.Delete(file);
            File.Delete(Path.Combine(_folder, "program.zip"));
            foreach (var folder in Directory.GetDirectories(_folder))
                if (Path.GetFileName(folder) != Version) Directory.Delete(folder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write("Local Whisper: " + ex.GetType().Name); }
    }

    private static void Delete(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    /// <summary>Anything at all is in the folder, also what a stopped download or a failed removal left: it can be removed.</summary>
    internal bool HasFiles
    {
        get
        {
            try { return Directory.Exists(_folder) && Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories).Any(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
        }
    }

    /// <summary>Deletes the program and the model. False while a download runs, or when a file is in use.</summary>
    internal bool Remove()
    {
        if (Installing is not null) return false;
        try
        {
            Delete(_folder);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Local Whisper remove: " + ex.GetType().Name);
            return false;
        }
        finally { Changed?.Invoke(); }
    }

    /// <summary>
    /// Records until <paramref name="stop"/> completes (or <see cref="Longest"/> is over) and gives what was said, all on this PC.
    /// The state is "MarsListening", then "MarsWriting". Cancelling, or a locked PC, drops the recording: the text is then empty,
    /// with no error. The recording is deleted when this returns.
    /// </summary>
    internal async Task<(string Text, string? ErrorKey)> HearAsync(Task stop, Action<string> state, CancellationToken token)
    {
        if (Installed is not { } model) return ("", "MarsVoiceFailed");
        if (SessionPause.Paused) return ("", null);
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var timer = new CancellationTokenSource();
        void Paused()
        {
            if (SessionPause.Paused) quiet.Cancel();
        }
        SessionPause.Changed += Paused;
        var recording = Path.Combine(_folder, $"voice-{Guid.NewGuid():N}.wav");
        try
        {
            DeleteRecordings();
            using var either = CancellationTokenSource.CreateLinkedTokenSource(quiet.Token, timer.Token);
            var end = Task.WhenAny(stop, Task.Delay(Longest, either.Token));
            var error = await _record(recording, end, () => state("MarsListening"));
            timer.Cancel();
            if (quiet.IsCancellationRequested) return ("", null);
            if (error is not null) return ("", error);
            if (new FileInfo(recording) is not { Exists: true, Length: > 0 }) return ("", "MarsVoiceNothing"); // stopped before the microphone was on

            state("MarsWriting");
            var start = new ProcessStartInfo(Cli)
            {
                // Names beside the program, not full paths: it reads its arguments in the code page of the PC, and a user's
                // folder may have letters that page does not hold.
                WorkingDirectory = _folder, CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
                RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
            };
            foreach (var argument in new[] { "-m", model.FileName, "-f", Path.GetFileName(recording), "-l", "auto", "-nt", "-np", "-sns" })
                start.ArgumentList.Add(argument);
            if (!ShortcutPolicy.Allowed(start.FileName)) return ("", "MarsVoiceFailed");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(quiet.Token);
            limit.CancelAfter(TranscriptLimit);
            var (code, output) = await _run(start, limit.Token);
            if (code != 0) return ("", code == MissingDll ? "MarsVoiceNoRuntime" : "MarsVoiceFailed");
            var text = Words(output);
            return (text, text.Length == 0 ? "MarsVoiceNothing" : null);
        }
        catch (OperationCanceledException) when (quiet.IsCancellationRequested) { return ("", null); }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            AppLog.Write("Local Whisper: " + ex.GetType().Name); // never what was said
            return ("", "MarsVoiceFailed");
        }
        finally
        {
            SessionPause.Changed -= Paused;
            timer.Cancel();
            Forget(recording);
        }
    }

    /// <summary>The program's output as one line, without its notes for silence and noise.</summary>
    private static string Words(string output)
    {
        var said = Regex.Replace(output, @"\[\s*(BLANK_AUDIO|SILENCE|MUSIC|NOISE|INAUDIBLE)\s*\]", " ", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        return string.Join(' ', said.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Recordings a crash, a kill or an exit left behind. The dock calls it when it starts and when it ends, and each new
    /// recording does; one that is still open then goes the next time.
    /// </summary>
    internal void DeleteRecordings()
    {
        try
        {
            if (!Directory.Exists(_folder)) return;
            foreach (var file in Directory.GetFiles(_folder, "voice-*.wav")) Forget(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write("Local Whisper: " + ex.GetType().Name); }
    }

    private static void Forget(string recording)
    {
        try { File.Delete(recording); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write("Local Whisper: " + ex.GetType().Name); }
    }

    /// <summary>What the program reads: 16 kHz, mono, 16-bit WAV.</summary>
    internal static MediaEncodingProfile Profile()
    {
        var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.Low);
        profile.Audio = AudioEncodingProperties.CreatePcm(16000, 1, 16);
        return profile;
    }

    private static async Task<string?> RecordAsync(string path, Task end, Action listening)
    {
        try
        {
            using var capture = new MediaCapture();
            await CaptureAsync(
                () => capture.InitializeAsync(new MediaCaptureInitializationSettings { StreamingCaptureMode = StreamingCaptureMode.Audio }).AsTask(),
                async () =>
                {
                    var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path));
                    return await folder.CreateFileAsync(Path.GetFileName(path), CreationCollisionOption.ReplaceExisting);
                },
                file => capture.StartRecordToStorageFileAsync(Profile(), file).AsTask(),
                () => capture.StopRecordAsync().AsTask(),
                end, listening);
            return null;
        }
        catch (UnauthorizedAccessException) { return "MarsMicDenied"; }
        catch (Exception ex) when (ex is COMException or IOException or ArgumentException or InvalidOperationException)
        {
            AppLog.Write("Local Whisper microphone: " + ex.GetType().Name);
            return "MarsVoiceFailed";
        }
    }

    /// <summary>The order of one recording: the microphone, the file, the sound until <paramref name="end"/>.</summary>
    internal static async Task CaptureAsync<TFile>(Func<Task> open, Func<Task<TFile>> make, Func<TFile, Task> start, Func<Task> stop, Task end, Action listening)
    {
        await open();
        if (end.IsCompleted) return; // closed while the microphone was opening
        var file = await make();
        if (end.IsCompleted) return; // closed or locked while the file was made
        await start(file);
        listening();
        await end;
        await stop();
    }

    /// <summary>
    /// Starts the program and reads it to its end; when cancelled it is ended before this returns. It is in <paramref name="job"/>,
    /// so Windows ends it too when the dock crashes or is ended.
    /// </summary>
    internal static Task<(int Code, string Output)> RunAsync(ProcessStartInfo start, CancellationToken token) => RunAsync(start, token, KillOnCloseJob.OfTheDock);

    internal static async Task<(int Code, string Output)> RunAsync(ProcessStartInfo start, CancellationToken token, KillOnCloseJob job)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException("The program did not start.");
        if (!job.Add(process)) AppLog.Write("Local Whisper: the program could not be tied to Dockhaven.");
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None); // read, or the program waits when the pipe is full
        try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
            throw;
        }
        await errors.ConfigureAwait(false);
        return (process.ExitCode, await output.ConfigureAwait(false));
    }
}

/// <summary>
/// A Windows job object: every process added to it is ended when its handle closes, which Windows does when this process ends,
/// however it ends.
/// </summary>
internal sealed class KillOnCloseJob : IDisposable
{
    private static KillOnCloseJob? _ofTheDock;

    /// <summary>Held until the dock's process ends.</summary>
    internal static KillOnCloseJob OfTheDock => _ofTheDock ??= new();

    private readonly SafeFileHandle _handle;

    internal KillOnCloseJob()
    {
        _handle = CreateJobObject(0, null);
        var limits = new Limits { Flags = 0x2000 /* JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE */ };
        // Without the limit the job would only group the processes: better none, so that Add says so.
        if (!SetInformationJobObject(_handle, 9 /* JobObjectExtendedLimitInformation */, ref limits, Marshal.SizeOf<Limits>())) _handle.Dispose();
    }

    internal bool Add(Process process)
    {
        try { return !_handle.IsClosed && AssignProcessToJobObject(_handle, process.SafeHandle); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { return false; }
    }

    public void Dispose() => _handle.Dispose();

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION; only the flags are set.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint LeastMemory, MostMemory;
        public uint Processes;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, ProcessPeak, JobPeak;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern SafeFileHandle CreateJobObject(nint security, string? name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref Limits limits, int size);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
}
