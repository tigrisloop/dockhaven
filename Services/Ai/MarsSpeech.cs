using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace Dockhaven.Services.Ai;

/// <summary>
/// Reads a text aloud with a voice that Windows has on this PC. The text stays on the PC and no sound is saved. Nothing is kept
/// open: the voice and the player live while one text is read, and reading ends when the PC is locked.
/// </summary>
internal static class MarsSpeech
{
    /// <summary>The text without the marks an answer is often written with, and without web addresses: a voice would read them out.</summary>
    internal static string Plain(string text)
    {
        static string Cut(string from, string pattern, string to) => Regex.Replace(from, pattern, to, RegexOptions.Multiline, TimeSpan.FromSeconds(1));
        text = Cut(text.ReplaceLineEndings("\n"), @"\[([^\]\n]*)\]\([^)\s]*\)", "$1"); // a named link: the name
        text = Cut(text, @"https?://\S+", "");
        text = Cut(text, @"\*\*|__|`", "");
        text = Cut(text, @"(?<![\w*])\*(?=\S)([^*\n]+?)(?<=\S)\*(?![\w*])", "$1");
        text = Cut(text, @"^[ \t]*(#{1,6}|[-*•>])[ \t]+", "");
        return Cut(text, @"[ \t]+$", "").Trim();
    }

    /// <summary>
    /// Which of the voices (given by their language tags) reads a text in one of the <paramref name="detected"/> languages, best
    /// guess first. <paramref name="preferred"/> is the language the person expects, <paramref name="standard"/> Windows' own
    /// voice. -1 when there is no voice for the language of the text.
    /// </summary>
    internal static int PickVoice(IReadOnlyList<string> voices, IReadOnlyList<string> detected, string preferred, int standard)
    {
        static string Base(string tag) => tag.Split('-')[0].ToLowerInvariant();
        int For(string tag)
        {
            var same = Enumerable.Range(0, voices.Count).Where(i => Base(voices[i]) == Base(tag)).ToList();
            if (same.Count == 0) return -1;
            if (same.Contains(standard)) return standard;
            var exact = same.FindIndex(i => voices[i].Equals(tag, StringComparison.OrdinalIgnoreCase));
            return same[Math.Max(0, exact)];
        }

        if (detected.Count > 0)
        {
            var found = For(detected[0]);
            return found >= 0 || !detected.Any(tag => Base(tag) == Base(preferred)) ? found : For(preferred);
        }
        var own = For(preferred);
        return own >= 0 ? own : standard >= 0 && standard < voices.Count ? standard : voices.Count > 0 ? 0 : -1;
    }

    /// <summary>
    /// Speaks the text and returns when it has been said, was stopped by <paramref name="token"/> or the PC was locked.
    /// The result is a UiText key when it could not be read, else null.
    /// </summary>
    internal static async Task<string?> SpeakAsync(string text, string preferred, CancellationToken token)
    {
        var plain = Plain(text);
        if (plain.Length == 0 || token.IsCancellationRequested) return null;
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Locked, nobody is meant to hear it: the text may be private.
        void Locked(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
                done.TrySetResult(null);
        }
        SystemEvents.SessionSwitch += Locked;
        try
        {
            var voices = SpeechSynthesizer.AllVoices.ToList();
            var standard = voices.FindIndex(voice => voice.Id == SpeechSynthesizer.DefaultVoice?.Id);
            var pick = PickVoice(voices.Select(voice => voice.Language).ToList(), Detect(plain), preferred, standard);
            if (pick < 0) return "MarsNoVoice";
            using var synthesizer = new SpeechSynthesizer { Voice = voices[pick] };
            using var sound = await synthesizer.SynthesizeTextToStreamAsync(plain).AsTask(token);
            if (done.Task.IsCompleted || token.IsCancellationRequested) return null;
            using var source = MediaSource.CreateFromStream(sound, sound.ContentType);
            using var player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Speech };
            player.CommandManager.IsEnabled = false; // not a song: the media keys and the lyrics leave it alone
            player.MediaEnded += (_, _) => done.TrySetResult(null);
            player.MediaFailed += (_, _) => done.TrySetResult("MarsSpeakFailed");
            using var stop = token.Register(() => done.TrySetResult(null));
            player.Source = source;
            player.Play();
            return await done.Task;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or System.IO.FileNotFoundException or ArgumentException)
        {
            AppLog.Write("Mars speech: " + ex.GetType().Name); // the message could hold the text
            return "MarsSpeakFailed";
        }
        finally { SystemEvents.SessionSwitch -= Locked; }
    }

    // ---- which language a text is in: Windows' own detection (Extended Linguistic Services) ----

    private static readonly Guid LanguageDetection = new("CF7E00B1-909B-4D95-A8F4-611F7C377702");

    /// <summary>The languages the text may be in, best guess first; empty when Windows cannot tell.</summary>
    internal static IReadOnlyList<string> Detect(string text)
    {
        var id = Marshal.AllocHGlobal(Marshal.SizeOf<Guid>());
        var services = nint.Zero;
        try
        {
            Marshal.StructureToPtr(LanguageDetection, id, false);
            var options = new EnumOptions { Size = Marshal.SizeOf<EnumOptions>(), Guid = id };
            if (MappingGetServices(ref options, out services, out var count) != 0 || count == 0) return [];
            var bag = new PropertyBag { Size = Marshal.SizeOf<PropertyBag>() };
            var length = Math.Min(text.Length, 2000); // the start says enough
            if (MappingRecognizeText(services, text, length, 0, 0, ref bag) != 0) return [];
            try
            {
                if (bag.RangesCount == 0) return [];
                var range = Marshal.PtrToStructure<DataRange>(bag.Ranges);
                return range.Data == 0 ? [] : Marshal.PtrToStringUni(range.Data, range.DataSize / 2).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            }
            finally { MappingFreePropertyBag(ref bag); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException) { return []; }
        finally
        {
            if (services != 0) MappingFreeServices(services);
            Marshal.FreeHGlobal(id);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EnumOptions
    {
        public nint Size;
        public nint Category, InputLanguage, OutputLanguage, InputScript, OutputScript, InputContentType, OutputContentType, Guid;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyBag
    {
        public nint Size;
        public nint Ranges;
        public int RangesCount;
        public nint ServiceData;
        public int ServiceDataSize;
        public nint CallerData;
        public int CallerDataSize;
        public nint Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataRange
    {
        public int Start, End;
        public nint Description;
        public int DescriptionLength;
        public nint Data;
        public int DataSize;
        public nint ContentType, ActionIds;
        public int ActionsCount;
        public nint ActionNames;
    }

    [DllImport("elscore.dll")] private static extern int MappingGetServices(ref EnumOptions options, out nint services, out int count);
    [DllImport("elscore.dll", CharSet = CharSet.Unicode)]
    private static extern int MappingRecognizeText(nint service, string text, int length, int index, nint options, ref PropertyBag bag);
    [DllImport("elscore.dll")] private static extern int MappingFreePropertyBag(ref PropertyBag bag);
    [DllImport("elscore.dll")] private static extern int MappingFreeServices(nint services);
}
