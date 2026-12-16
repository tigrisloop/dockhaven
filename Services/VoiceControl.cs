using System.Runtime.InteropServices;
using Windows.Media.SpeechRecognition;

namespace Dockhaven.Services;

/// <summary>
/// Push-to-talk voice control. One hotkey press listens for one phrase, then everything is released: no recogniser, microphone or
/// thread exists between presses. Recognition is by Windows' own offline speech engine with a closed list of phrases (see
/// <see cref="VoiceCommands"/>); nothing is recorded, saved or sent anywhere by Dockhaven.
/// </summary>
internal sealed class VoiceControl
{
    internal static VoiceControl Shared { get; } = new();
    private bool _busy;

    /// <summary>True while the microphone is open (the island shows a mic then).</summary>
    internal bool Listening { get; private set; }
    internal event Action? ListeningChanged;

    /// <summary>The speech languages installed in Windows (BCP-47 tags).</summary>
    internal static IReadOnlyList<string> InstalledLanguages()
    {
        try { return SpeechRecognizer.SupportedGrammarLanguages.Select(l => l.LanguageTag).ToList(); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { return []; }
    }

    /// <summary>Listens once. <paramref name="say"/> receives the short message to show and announce; <paramref name="run"/> runs a command.</summary>
    internal async Task ListenOnceAsync(string wantedLanguage, IReadOnlyList<(string Name, string Target)> apps, Action<VoiceCommand> run, Action<string> say)
    {
        if (_busy) return;
        _busy = true;
        SpeechRecognizer? recognizer = null;
        try
        {
            var language = VoiceCommands.PickLanguage(wantedLanguage, InstalledLanguages());
            if (language is null) { say(UiText.Get("VoiceNoLanguage")); return; }
            if (wantedLanguage.Length > 0 && !language.StartsWith(wantedLanguage.Split('-')[0], StringComparison.OrdinalIgnoreCase))
                say(UiText.Format("VoiceLanguageMissing", wantedLanguage));
            recognizer = new SpeechRecognizer(new Windows.Globalization.Language(language));
            recognizer.Constraints.Add(new SpeechRecognitionListConstraint(VoiceCommands.Phrases(language, apps.Select(a => a.Name)), "dockhaven"));
            var compiled = await recognizer.CompileConstraintsAsync();
            if (compiled.Status != SpeechRecognitionResultStatus.Success) { say(UiText.Get("VoiceUnavailable")); return; }
            recognizer.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(6);
            recognizer.Timeouts.EndSilenceTimeout = TimeSpan.FromSeconds(1);
            SetListening(true);
            say(UiText.Get("VoiceListening"));
            var result = await recognizer.RecognizeAsync();
            SetListening(false);
            if (result.Status != SpeechRecognitionResultStatus.Success || result.Confidence == SpeechRecognitionConfidence.Rejected)
            {
                say(UiText.Get("VoiceNotUnderstood"));
                return;
            }
            if (VoiceCommands.Match(result.Text, language, apps) is { } command) run(command);
            else say(UiText.Get("VoiceNotUnderstood"));
        }
        catch (COMException ex)
        {
            // 0x80045509: the "Online speech recognition" privacy switch is off. Anything else: no microphone or a broken engine.
            say(UiText.Get(ex.HResult == unchecked((int)0x80045509) ? "VoicePrivacy" : "VoiceUnavailable"));
            AppLog.Write("Voice control: " + ex.HResult.ToString("X8"));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or TaskCanceledException)
        {
            say(UiText.Get("VoiceUnavailable"));
        }
        finally
        {
            SetListening(false);
            recognizer?.Dispose();
            _busy = false;
        }
    }

    private void SetListening(bool on)
    {
        if (Listening == on) return;
        Listening = on;
        ListeningChanged?.Invoke();
    }
}
