using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>
/// Voice input in the windows of Mars and its place in Settings. No window is shown, no microphone is opened and nothing is
/// downloaded.
/// </summary>
[Collection("UiText")]
public sealed class MarsVoiceViewTests
{
    private sealed class Voice
    {
        internal int Calls;
        internal Task Stop = Task.CompletedTask;
        internal Action<string> State = _ => { };
        internal CancellationToken Token;
        internal TaskCompletionSource<(string, string?)> Said = new();

        internal Task<(string, string?)> Hear(Task stop, Action<string> state, CancellationToken token)
        {
            Calls++;
            (Stop, State, Token, Said) = (stop, state, token, new());
            state("MarsListening");
            return Said.Task;
        }
    }

    private static readonly MarsSettings Settings = new("openai", Model: "m");

    private static MarsBoxView Box(Voice? voice, List<MarsPrompt> asked, List<CancellationToken>? speaking = null)
    {
        TestApplication.Ensure();
        return new MarsBoxView(new MarsBox(Settings, "Explain", "words", false, false,
            (prompt, onText, _) => { asked.Add(prompt); onText("Answer"); return Task.FromResult<(string, string?)>(("Answer", null)); },
            _ => true, null, _ => Task.FromResult(true), "Translate it.",
            (_, token) => { speaking?.Add(token); return new TaskCompletionSource<string?>().Task; },
            voice is null ? null : voice.Hear));
    }

    private static MarsChatView Chat(Voice? voice, List<MarsPrompt> asked)
    {
        TestApplication.Ensure();
        return new MarsChatView(Settings, (prompt, _, _) => { asked.Add(prompt); return Task.FromResult<(string, string?)>(("Hello", null)); },
            voice is null ? null : voice.Hear);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static void Say(Voice voice, string text, string? error = null)
    {
        voice.Said.SetResult((text, error));
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private static string Name(Button button) => AutomationProperties.GetName(button);

    [Fact]
    public void ThereIsNoMicrophoneButtonWithoutLocalWhisper() => Sta.Run(() =>
    {
        Assert.Null(Box(null, []).SpeakButton);
        Assert.Null(Chat(null, []).SpeakButton);
    });

    [Fact]
    public void WhatIsSaidIsTypedIntoTheChatAndNotSent() => Sta.Run(() =>
    {
        var (voice, asked) = (new Voice(), new List<MarsPrompt>());
        var view = Chat(voice, asked);
        var button = view.SpeakButton!;
        Assert.Equal(UiText.Get("MarsSpeak"), Name(button));
        Assert.Equal(0, voice.Calls);
        view.Input.Text = "Note:";

        Click(button);
        Assert.Equal(UiText.Get("MarsSpeakStop"), Name(button));
        Assert.Equal(UiText.Get("MarsListening"), view.Status.Text);
        Assert.False(voice.Stop.IsCompleted);

        Click(button); // the second press ends the recording
        Assert.True(voice.Stop.IsCompleted);
        voice.State("MarsWriting");
        Assert.False(button.IsEnabled);
        Assert.Equal(UiText.Get("MarsWriting"), view.Status.Text);
        Say(voice, "what is a dock");

        Assert.Equal("Note: what is a dock", view.Input.Text);
        Assert.Equal(("", true, UiText.Get("MarsSpeak")), (view.Status.Text, button.IsEnabled, Name(button)));
        Assert.Empty(asked); // the person sends it
        Assert.Equal(1, voice.Calls);
    });

    [Fact]
    public void AVoiceMessageIsCutToTheLengthOfATypedOne() => Sta.Run(() =>
    {
        var voice = new Voice();
        var view = Chat(voice, []);

        Click(view.SpeakButton!);
        Say(voice, new string('a', AskAi.MaxQuestionChars + 50));

        Assert.Equal(AskAi.MaxQuestionChars, view.Input.Text.Length);
    });

    [Fact]
    public void ArabicThatWasSaidReadsFromTheRight() => Sta.Run(() =>
    {
        var voice = new Voice();
        var view = Chat(voice, []);

        Click(view.SpeakButton!);
        Say(voice, "ما هو الرصيف");

        Assert.Equal(FlowDirection.RightToLeft, view.Input.FlowDirection);
    });

    [Theory]
    [InlineData("MarsMicDenied")]
    [InlineData("MarsVoiceNothing")]
    public void WhyNothingCameIsSaidAndTheFieldIsLeftAlone(string error) => Sta.Run(() =>
    {
        var voice = new Voice();
        var view = Chat(voice, []);
        view.Input.Text = "typed";

        Click(view.SpeakButton!);
        Say(voice, "", error);

        Assert.Equal((UiText.Get(error), "typed"), (view.Status.Text, view.Input.Text));
        Click(view.SpeakButton!); // and it can be tried again
        Assert.Equal(2, voice.Calls);
    });

    /// <summary>The button is off while the words are written down, so the keyboard leaves it: it comes back to try again.</summary>
    [Theory]
    [InlineData("MarsVoiceNothing")]
    [InlineData("MarsMicDenied")]
    public void AfterNothingCameTheKeyboardIsBackOnTheMicrophone(string error) => Sta.Run(() =>
    {
        var voice = new Voice();
        var view = Chat(voice, []);
        // Keyboard focus needs a window; this one is message-only and never shown.
        using var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("voice focus") { ParentWindow = -3, WindowStyle = 0 });
        source.RootVisual = view;
        view.UpdateLayout();
        var button = view.SpeakButton!;
        button.Focus();
        Assert.True(button.IsKeyboardFocused);

        Click(button);
        voice.State("MarsWriting");
        Drain();
        Assert.False(button.IsKeyboardFocused);
        Say(voice, "", error);

        Assert.True(button.IsKeyboardFocused);
        source.RootVisual = null;
    });

    private static void Drain() => System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

    [Fact]
    public void ClosingTheWindowDropsTheRecording() => Sta.Run(() =>
    {
        var voice = new Voice();
        var chat = Chat(voice, []);
        Click(chat.SpeakButton!);
        chat.Cancel();
        Assert.True(voice.Token.IsCancellationRequested);
        Say(voice, "too late");
        Assert.Equal("", chat.Input.Text);

        var box = Box(voice, []);
        Click(box.SpeakButton!);
        box.Cancel();
        Assert.True(voice.Token.IsCancellationRequested);
    });

    [Fact]
    public void TheBoxTakesAFollowUpByVoiceAndStopsReadingWhileItListens() => Sta.Run(() =>
    {
        var (voice, asked, speaking) = (new Voice(), new List<MarsPrompt>(), new List<CancellationToken>());
        var view = Box(voice, asked, speaking);
        view.SendAsync(Mars.Ask("Explain it.", "words")).GetAwaiter().GetResult();
        Click(view.FollowUpButton);
        Click(view.ReadButton);
        Assert.Contains(view.SpeakButton, view.QuestionRow.Children.Cast<UIElement>());

        Click(view.SpeakButton!);
        Assert.True(Assert.Single(speaking).IsCancellationRequested); // else it would hear itself
        Say(voice, "and why");

        Assert.Equal("and why", view.QuestionBox.Text);
        Assert.Single(asked);
    });

    // ---- Settings ----

    private sealed class Page : IDisposable
    {
        internal readonly string Folder = Path.Combine(Path.GetTempPath(), "DockhavenWhisperTests-" + Guid.NewGuid().ToString("N"));
        internal readonly WhisperServer Server = new();
        internal readonly LocalWhisper Whisper;
        internal MarsSettingsView View;

        internal Page()
        {
            var program = Server.Put("https://stand.in/whisper.zip", WhisperServer.Zip(("Release/whisper-cli.exe", "cli")));
            Whisper = new(Folder, Server, program,
            [
                new("tiny", "Tiny", Server.Put("https://stand.in/tiny.bin", new byte[2_000_000])),
                new("base", "Base", Server.Put("https://stand.in/base.bin", new byte[3_000_000]))
            ]);
            TestApplication.Ensure();
            var settings = new DockSettings();
            View = new MarsSettingsView(() => settings, change => settings = change(settings), () => null,
                (_, _) => Task.FromResult<(IReadOnlyList<string>, string?)>(([], null)), _ => null, (_, _) => true, () => [], Whisper);
        }

        /// <summary>Waits for the download, which runs off this thread, and shows where it ended.</summary>
        internal void Finish()
        {
            Assert.True(SpinWait.SpinUntil(() => Whisper.Installing is null, TimeSpan.FromSeconds(10)));
            View.Refresh();
        }

        public void Dispose()
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        }
    }

    [Fact]
    public void TheSizeIsShownBeforeAnythingIsDownloaded() => Sta.Run(() =>
    {
        using var page = new Page();
        var view = page.View;

        Assert.Equal([UiText.Format("MarsVoiceItem", "Tiny", "2"), UiText.Format("MarsVoiceItem", "Base", "3")], view.VoiceModel.Items.Cast<string>());
        Assert.Equal(1, view.VoiceModel.SelectedIndex); // Base is a good start
        Assert.Equal(UiText.Format("MarsVoiceSize", "3"), view.VoiceSize.Text);
        view.VoiceModel.SelectedIndex = 0;
        Assert.Equal(UiText.Format("MarsVoiceSize", "2"), view.VoiceSize.Text);
        Assert.Equal(UiText.Get("MarsVoiceNotInstalled"), view.VoiceStatus.Text);
        Assert.Equal((Visibility.Visible, Visibility.Collapsed, Visibility.Collapsed),
            (view.VoiceDownload.Visibility, view.VoiceCancel.Visibility, view.VoiceRemove.Visibility));
        Assert.Empty(page.Server.Asked);
    });

    [Fact]
    public void ItIsDownloadedOnTheButtonAndCanBeRemoved() => Sta.Run(() =>
    {
        using var page = new Page();
        var view = page.View;
        view.VoiceModel.SelectedIndex = 0;

        Click(view.VoiceDownload);
        page.Finish();

        Assert.Equal("tiny", page.Whisper.Installed?.Id);
        Assert.Equal(UiText.Format("MarsVoiceInstalled", "Tiny"), view.VoiceStatus.Text);
        Assert.Equal((Visibility.Collapsed, Visibility.Collapsed, Visibility.Visible),
            (view.VoiceDownload.Visibility, view.VoiceSize.Visibility, view.VoiceRemove.Visibility));
        view.VoiceModel.SelectedIndex = 1; // another one can be fetched instead
        Assert.Equal(Visibility.Visible, view.VoiceDownload.Visibility);

        Click(view.VoiceRemove);
        Assert.Null(page.Whisper.Installed);
        Assert.Equal(UiText.Get("MarsVoiceNotInstalled"), view.VoiceStatus.Text);
    });

    [Fact]
    public void ADownloadShowsHowFarItIsAndCanBeCancelled() => Sta.Run(() =>
    {
        using var page = new Page();
        var view = page.View;
        page.Server.Hold = new();

        Click(view.VoiceDownload);
        view.Refresh();

        Assert.Equal(UiText.Format("MarsVoiceDownloading", 0), view.VoiceStatus.Text);
        Assert.Equal((false, Visibility.Collapsed, Visibility.Visible), (view.VoiceModel.IsEnabled, view.VoiceDownload.Visibility, view.VoiceCancel.Visibility));
        Click(view.VoiceCancel);
        page.Finish();
        Assert.Equal((true, Visibility.Visible), (view.VoiceModel.IsEnabled, view.VoiceDownload.Visibility));
    });

    [Fact]
    public void WhatADownloadLeftCanStillBeRemoved() => Sta.Run(() =>
    {
        using var page = new Page();
        Directory.CreateDirectory(page.Folder);
        File.WriteAllText(Path.Combine(page.Folder, "ggml-base.bin.part"), "half of it");
        page.View.Refresh();

        Assert.Equal(Visibility.Visible, page.View.VoiceRemove.Visibility);
        Click(page.View.VoiceRemove);
        Assert.Equal((Visibility.Collapsed, false), (page.View.VoiceRemove.Visibility, Directory.Exists(page.Folder)));
    });

    [Fact]
    public void ADownloadThatFailedIsSaid() => Sta.Run(() =>
    {
        using var page = new Page();
        page.Server.Files.Clear();

        Click(page.View.VoiceDownload);
        page.Finish();

        Assert.Equal(UiText.Get("MarsVoiceDownloadFailed"), page.View.VoiceStatus.Text);
    });
}
