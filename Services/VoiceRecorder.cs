using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace Dockhaven.Services;

internal enum RecordStart { Started, MicDenied, Failed }

/// <summary>Elapsed recording time that stops counting while paused. Pure, so the timer on the tile can be tested.</summary>
internal sealed class RecordingClock
{
    private DateTime _since;
    private TimeSpan _before;
    private bool _running;

    internal void Start(DateTime now) { _before = TimeSpan.Zero; _since = now; _running = true; }
    internal void Pause(DateTime now) { if (_running) { _before += now - _since; _running = false; } }
    internal void Resume(DateTime now) { if (!_running) { _since = now; _running = true; } }
    internal TimeSpan Elapsed(DateTime now) => _running ? _before + (now - _since) : _before;
}

/// <summary>
/// One voice recording: Windows.Media.Capture into an .m4a file, or, when Windows has no encoder for it, the older sound
/// recorder (MCI) into a .wav. A microphone Windows blocks is reported as such, never retried through the fallback.
/// </summary>
internal sealed class VoiceRecorder
{
    private const string Alias = "dockhavenmemo";
    private MediaCapture? _capture;
    private bool _mci;
    private string? _path;

    internal RecordingClock Clock { get; } = new();
    internal bool Active { get; private set; }
    internal bool Paused { get; private set; }
    internal string? LastPath { get; private set; }

    /// <summary>The recording's file name: the word for "recording" in the interface language, then the date and time.</summary>
    internal static string FileName(DateTime now, string extension) => FileName(now, extension, UiText.Get("MemoFilePrefix"));

    internal static string FileName(DateTime now, string extension, string prefix) => $"{SafePrefix(prefix)} {now:yyyy-MM-dd HH-mm-ss}{extension}";

    /// <summary>A translated word must not carry characters Windows refuses in a file name (nor be empty).</summary>
    private static string SafePrefix(string prefix)
    {
        foreach (var bad in Path.GetInvalidFileNameChars()) prefix = prefix.Replace(bad.ToString(), "");
        prefix = prefix.Trim().TrimEnd('.');
        return prefix.Length == 0 ? "Recording" : prefix;
    }

    /// <summary>A name typed by the person, made safe: no folders, no characters Windows refuses, the file's own extension kept. Null when nothing usable is left.</summary>
    internal static string? SafeName(string? typed, string extension)
    {
        var text = Path.GetFileNameWithoutExtension((typed ?? "").Trim());
        foreach (var bad in Path.GetInvalidFileNameChars()) text = text.Replace(bad.ToString(), "");
        text = text.Trim().TrimEnd('.');
        return text.Length == 0 ? null : text + extension;
    }

    internal async Task<RecordStart> StartAsync(string folder)
    {
        var now = DateTime.Now;
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A folder from an imported or hand-edited setting that cannot exist (bad characters, a missing drive).
            AppLog.Write($"Voice memo folder: {ex.Message}");
            return RecordStart.Failed;
        }
        // Both are declared here so every way out disposes the capture that was made and removes the empty file that was created.
        MediaCapture? capture = null;
        StorageFile? file = null;
        try
        {
            capture = new MediaCapture();
            await capture.InitializeAsync(new MediaCaptureInitializationSettings { StreamingCaptureMode = StreamingCaptureMode.Audio });
            var storage = await StorageFolder.GetFolderFromPathAsync(folder);
            file = await storage.CreateFileAsync(FileName(now, ".m4a"), CreationCollisionOption.GenerateUniqueName);
            await capture.StartRecordToStorageFileAsync(MediaEncodingProfile.CreateM4a(AudioEncodingQuality.Medium), file);
            _capture = capture;
            _path = file.Path;
            _mci = false;
            return Began(now);
        }
        catch (UnauthorizedAccessException)
        {
            await DiscardAsync(capture, file);
            return RecordStart.MicDenied;
        }
        catch (Exception ex) when (ex is COMException or IOException or ArgumentException or InvalidOperationException or FileNotFoundException)
        {
            AppLog.Write($"Voice memo (m4a): {ex.Message}; using .wav");
            await DiscardAsync(capture, file);
            _capture = null;
        }
        // 16-bit mono 44.1 kHz: clear speech in about 5 MB a minute.
        Mci("close " + Alias);
        if (!Mci($"open new type waveaudio alias {Alias}")
            || !Mci($"set {Alias} bitspersample 16 channels 1 samplespersec 44100 bytespersec 88200 alignment 2")
            || !Mci($"record {Alias}"))
        {
            Mci("close " + Alias);
            return RecordStart.Failed;
        }
        _mci = true;
        _path = Path.Combine(folder, FileName(now, ".wav"));
        return Began(now);
    }

    /// <summary>Gives back a capture that never started and deletes the file created for it (it would stay behind as an empty .m4a).</summary>
    private static async Task DiscardAsync(MediaCapture? capture, StorageFile? file)
    {
        try { capture?.Dispose(); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException) { }
        if (file is null) return;
        try { await file.DeleteAsync(StorageDeleteOption.PermanentDelete); }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or FileNotFoundException) { }
    }

    private RecordStart Began(DateTime now)
    {
        Active = true;
        Paused = false;
        Clock.Start(now);
        return RecordStart.Started;
    }

    internal async Task PauseAsync()
    {
        if (!Active || Paused) return;
        if (_mci) Mci("pause " + Alias);
        else if (_capture is not null) await _capture.PauseRecordAsync(Windows.Media.Devices.MediaCapturePauseBehavior.RetainHardwareResources);
        Paused = true;
        Clock.Pause(DateTime.Now);
    }

    internal async Task ResumeAsync()
    {
        if (!Active || !Paused) return;
        if (_mci) Mci("resume " + Alias);
        else if (_capture is not null) await _capture.ResumeRecordAsync();
        Paused = false;
        Clock.Resume(DateTime.Now);
    }

    /// <summary>Ends the recording and returns the saved file, or null when it could not be saved.</summary>
    internal async Task<string?> StopAsync()
    {
        if (!Active) return null;
        Active = false;
        Paused = false;
        Clock.Pause(DateTime.Now);
        string? saved = null;
        try
        {
            if (_mci)
            {
                Mci("stop " + Alias);
                if (Mci($"save {Alias} \"{_path}\"")) saved = _path;
            }
            else if (_capture is not null)
            {
                await _capture.StopRecordAsync();
                saved = _path;
            }
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Voice memo could not be saved: " + ex.Message);
        }
        finally
        {
            if (_mci) Mci("close " + Alias);
            _capture?.Dispose();
            _capture = null;
        }
        LastPath = saved;
        return saved;
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendString(string command, StringBuilder? result, int length, nint callback);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern bool mciGetErrorString(int error, StringBuilder text, int length);

    private static bool Mci(string command)
    {
        var error = mciSendString(command, null, 0, 0);
        if (error == 0) return true;
        var text = new StringBuilder(256);
        mciGetErrorString(error, text, text.Capacity);
        AppLog.Write($"Voice memo ({command.Split(' ')[0]}): {text}");
        return false;
    }
}
