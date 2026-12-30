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
    private static VoiceRecorder? _latest;
    private Func<Task<string?>>? _save;
    private Task<string?> _saving = Task.FromResult<string?>(null);

    /// <summary>How long an exit waits for the file to be written.</summary>
    internal static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(5);

    /// <summary>The same when Windows ends the session: it gives a program about 5 seconds for everything.</summary>
    internal static readonly TimeSpan SessionEndLimit = TimeSpan.FromSeconds(3);

    /// <summary>A recording runs, or its file is still being written: no restart for an update meanwhile.</summary>
    internal static bool Unsaved => _latest is { } recorder && (recorder.Active || !recorder._saving.IsCompleted);

    /// <summary>Saves whatever is recording before the Windows session goes.</summary>
    internal static void SaveBeforeExit(TimeSpan limit) => _latest?.SaveOnExit(limit);

    /// <summary>
    /// For a session end, which gives a program little time for everything: the save starts first, <paramref name="meanwhile"/> runs
    /// beside it, and what is left of <paramref name="limit"/>, counted from the start, is waited for the file. A .wav cannot be
    /// saved beside anything and is saved after it.
    /// </summary>
    internal static void SaveBeforeExit(TimeSpan limit, Action meanwhile)
    {
        if (_latest is { } recorder) recorder.SaveOnExit(limit, meanwhile);
        else meanwhile();
    }

    /// <summary>One wait per exit: a save that did not finish in time is not waited for again when the widget closes after it.</summary>
    internal void SaveOnExit(TimeSpan limit)
    {
        if (_gaveUp) return;
        _gaveUp = !SaveNow(limit);
    }

    internal void SaveOnExit(TimeSpan limit, Action meanwhile)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // It writes while the rest runs. A .wav is written on this thread before the call returns, so that one comes after.
        if (Active && !_mci) _ = StopAsync();
        try { meanwhile(); }
        finally
        {
            var left = limit - clock.Elapsed;
            SaveOnExit(left > TimeSpan.Zero ? left : TimeSpan.Zero);
        }
    }

    private bool _gaveUp;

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
            _mci = false;
            var started = capture;
            var target = file.Path;
            return Began(now, async () =>
            {
                try
                {
                    await started.StopRecordAsync();
                    return target;
                }
                finally { started.Dispose(); }
            });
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
        var wav = Path.Combine(folder, FileName(now, ".wav"));
        return Began(now, () =>
        {
            // Without an await: Windows ties this recorder to the thread that opened it.
            Mci("stop " + Alias);
            var saved = Mci($"save {Alias} \"{wav}\"") ? wav : null;
            Mci("close " + Alias);
            return Task.FromResult(saved);
        });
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

    /// <summary>A recording is on; <paramref name="save"/> ends it and returns the file.</summary>
    internal RecordStart Began(DateTime now, Func<Task<string?>> save)
    {
        _save = save;
        _latest = this;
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
    internal Task<string?> StopAsync()
    {
        if (!Active) return Task.FromResult<string?>(null);
        Active = false;
        Paused = false;
        Clock.Pause(DateTime.Now);
        // The save must not need this thread to go on: an exit waits for it right here (SaveNow).
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try { return _saving = SaveAsync(); }
        finally { SynchronizationContext.SetSynchronizationContext(context); }
    }

    private async Task<string?> SaveAsync()
    {
        string? saved = null;
        try { saved = await _save!(); }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Write("Voice memo could not be saved: " + ex.Message);
        }
        LastPath = saved;
        return saved;
    }

    /// <summary>
    /// Ends a running recording and waits, at most <paramref name="limit"/>, until its file is written; also for a save that
    /// was already on its way. False when the time ran out.
    /// </summary>
    internal bool SaveNow(TimeSpan limit)
    {
        if (Active) _ = StopAsync();
        if (Task.WaitAny([_saving], limit) == 0) return true;
        AppLog.Write("Voice memo: the file was not written in time.");
        return false;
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
