using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>The box of Mars. No window is shown, no provider is called, and the clipboard, the keys and the browser are stand-ins.</summary>
[Collection("UiText")]
public sealed class MarsBoxTests
{
    private static readonly MarsSettings Remote = new("openai", Model: "m");
    private static readonly MarsSettings Here = new("ollama", Model: "m");

    private sealed class Stand
    {
        internal readonly List<MarsPrompt> Asked = [];
        internal readonly List<string> Copied = [], Replaced = [], Opened = [];
        internal TaskCompletionSource<(string, string?)>? Later;
        internal Action<string> Piece = _ => { };
        internal CancellationToken Token, ReplaceToken;
        internal (string Text, string? Error) Answer = ("The answer", null);
        internal bool Replaces = true, Opens = true;
        internal int Closed;
        internal readonly List<(string Text, CancellationToken Token)> Said = [];
        internal TaskCompletionSource<string?>? Talking;
        internal string? SpeakError;
        internal bool FromScreen;

        internal MarsBoxView View(MarsSettings? settings = null, string selected = "picked words", bool clipped = false, bool isPrivate = false)
        {
            TestApplication.Ensure();
            var view = new MarsBoxView(new MarsBox(settings ?? Remote, "Explain", selected, clipped, isPrivate,
                (prompt, onText, token) =>
                {
                    Asked.Add(prompt);
                    Piece = onText;
                    Token = token;
                    if (Later is not null) return Later.Task;
                    if (Answer.Text.Length > 0) onText(Answer.Text);
                    return Task.FromResult<(string, string?)>(Answer.Error == "MarsRefused" ? ("", Answer.Error) : Answer);
                },
                text => { Copied.Add(text); return true; },
                FromScreen ? null : (text, closed) => { Replaced.Add(text); ReplaceToken = closed; return Task.FromResult(Replaces); },
                link => { Opened.Add(link); return Task.FromResult(Opens); },
                "Translate it.",
                (text, token) =>
                {
                    Said.Add((text, token));
                    return Talking?.Task ?? Task.FromResult(SpeakError);
                }));
            view.CloseRequested += () => Closed++;
            return view;
        }

        internal MarsBoxView Sent(MarsSettings? settings = null, bool clipped = false)
        {
            var view = View(settings, clipped: clipped);
            view.SendAsync(Mars.Ask("Explain it.", "picked words")).GetAwaiter().GetResult();
            return view;
        }
    }

    /// <summary>Lets what waits for this thread run.</summary>
    private static void Pump() => System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

    private static string Label(Button button) =>
        (button.Content as TextBlock ?? ((StackPanel)button.Content).Children.OfType<TextBlock>().Single()).Text;

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void TheDestinationIsNamedBeforeAnythingIsSent() => Sta.Run(() =>
    {
        var stand = new Stand();

        var remote = stand.View(Remote);
        var here = stand.View(Here);
        var cloud = stand.View(new MarsSettings("ollama", Model: "big-cloud"));

        Assert.Empty(stand.Asked);
        Assert.Equal(UiText.Format("MarsGoesTo", "OpenAI (api.openai.com)\u200E"), remote.Destination.Text);
        Assert.Equal(UiText.Format("MarsStaysHere", "Ollama (localhost)\u200E"), here.Destination.Text);
        Assert.Equal(UiText.Format("MarsGoesTo", "Ollama (localhost)\u200E"), cloud.Destination.Text);
        Assert.Equal("picked words", remote.SelectedBox.Text);
        Assert.True(remote.SelectedBox.IsReadOnly);
    });

    [Fact]
    public void TheAnswerStreamsInAndCanBeUsedOnlyWhenItIsComplete() => Sta.Run(() =>
    {
        var stand = new Stand { Later = new() };
        var view = stand.View();

        var sending = view.SendAsync(Mars.Ask("Explain it.", "picked words"));
        stand.Piece("Half ");

        Assert.Equal("Half ", view.AnswerBox.Text);
        Assert.Equal(Visibility.Visible, view.StopButton.Visibility);
        Assert.False(view.CopyButton.IsEnabled);
        Assert.False(view.ReplaceButton.IsEnabled);

        stand.Piece("done");
        stand.Later.SetResult(("Half done", null));
        sending.GetAwaiter().GetResult();

        Assert.Equal(Visibility.Collapsed, view.StopButton.Visibility);
        Assert.Equal(UiText.Get("MarsDone"), view.Status.Text);
        Assert.True(view.CopyButton.IsEnabled && view.ReplaceButton.IsEnabled && view.FollowUpButton.IsEnabled);
        Assert.Empty(stand.Copied);
        Assert.Empty(stand.Replaced); // never on its own

        Click(view.CopyButton);
        Assert.Equal(["Half done"], stand.Copied);
        Assert.Equal(UiText.Get("MarsCopied"), view.Status.Text);
    });

    [Fact]
    public void ARefusalTakesBackWhatWasShown() => Sta.Run(() =>
    {
        var stand = new Stand { Answer = ("I will", "MarsRefused") };

        var view = stand.Sent();

        Assert.Equal("", view.AnswerBox.Text);
        Assert.Equal(UiText.Get("MarsRefused"), view.Status.Text);
        Assert.False(view.CopyButton.IsEnabled || view.ReplaceButton.IsEnabled || view.FollowUpButton.IsEnabled);
    });

    [Theory]
    [InlineData("MarsCutOff", "MarsCutOff")]
    [InlineData("MarsStopped", "MarsStopped")]
    [InlineData("AiTimeout", "MarsTimeout")] // the old text names 30 seconds
    public void APartOfAnAnswerCanBeCopiedButNeverReplacesTheSelection(string error, string shown) => Sta.Run(() =>
    {
        var stand = new Stand { Answer = ("Part", error) };

        var view = stand.Sent();

        Assert.Equal("Part", view.AnswerBox.Text);
        Assert.Equal(UiText.Get(shown), view.Status.Text);
        Assert.True(view.CopyButton.IsEnabled);
        Assert.False(view.ReplaceButton.IsEnabled);
        view.Press("marsreplace");
        Assert.Empty(stand.Replaced);
    });

    [Fact]
    public void WithNoModelChosenTheBoxSaysWhereToChooseOne() => Sta.Run(() =>
    {
        var stand = new Stand { Answer = ("", "AiWrongModel") };

        Assert.Equal(UiText.Get("MarsNoModel"), stand.Sent(new MarsSettings("ollama")).Status.Text);
        Assert.Equal(UiText.Get("AiWrongModel"), stand.Sent(Here).Status.Text); // a name the provider does not know
    });

    [Fact]
    public void ReplacingIsAnActOfItsOwnAndKeepsTheAnswerToCopy() => Sta.Run(() =>
    {
        var stand = new Stand { Replaces = false };
        var view = stand.Sent();

        view.Press("marsreplace");
        Assert.Equal(["The answer"], stand.Replaced);
        Assert.Equal(UiText.Get("MarsReplaceFailed"), view.Status.Text);
        Assert.Equal(0, stand.Closed);

        // Ctrl+V was sent, but a page that cannot be typed into ignores it: the answer must not be gone with the box.
        stand.Replaces = true;
        Click(view.ReplaceButton);
        Assert.Equal(0, stand.Closed);
        Assert.Equal(UiText.Get("MarsPasted"), view.Status.Text);
        Assert.Equal((true, false), (view.CopyButton.IsEnabled, view.ReplaceButton.IsEnabled)); // not a second time
        view.Press("marsreplace");
        Assert.Equal(2, stand.Replaced.Count);

        view.SendAsync(Mars.Ask("Explain it.", "picked words")).GetAwaiter().GetResult();
        Assert.True(view.ReplaceButton.IsEnabled); // a new answer can be pasted again
    });

    [Fact]
    public void ALongSelectionThatWasCutCannotBeReplaced() => Sta.Run(() =>
    {
        var view = new Stand().Sent(clipped: true);

        Assert.False(view.ReplaceButton.IsEnabled);
        Assert.Contains(UiText.Get("MarsClipped"), view.Note.Text);
        Assert.Contains(UiText.Get("AiPrivate"), new Stand().View(isPrivate: true).Note.Text);
        Assert.Equal(Visibility.Collapsed, new Stand().View().Note.Visibility);
    });

    [Fact]
    public void AFollowUpCarriesTheTalkAndIsSentOnlyWhenAsked() => Sta.Run(() =>
    {
        var stand = new Stand();
        var view = stand.Sent();
        Assert.Equal(Visibility.Collapsed, view.QuestionRow.Visibility);

        view.Press("marsfollowup");
        Assert.Equal(Visibility.Visible, view.QuestionRow.Visibility);
        Click(view.SendButton);
        Assert.Single(stand.Asked); // an empty question sends nothing

        view.QuestionBox.Text = "And shorter?";
        stand.Answer = ("Short", null);
        Click(view.SendButton);

        var turns = stand.Asked[1].Turns;
        Assert.Equal((3, "The answer", "And shorter?"), (turns.Count, turns[1].Text, turns[2].Text));
        Assert.Equal("Short", view.AnswerBox.Text);
        Assert.Equal("", view.QuestionBox.Text);
    });

    [Fact]
    public void OnlyACompleteAnswerCanBeFollowedUpAndAFailedFollowUpKeepsTheTalk() => Sta.Run(() =>
    {
        var stand = new Stand();
        var view = stand.Sent();
        view.Press("marsfollowup");
        view.QuestionBox.Text = "more";
        stand.Answer = ("", "AiBusy");

        Click(view.SendButton);
        Assert.Equal(UiText.Get("AiBusy"), view.Status.Text);
        Assert.Equal("more", view.QuestionBox.Text); // to try again

        stand.Answer = ("ok", null);
        Click(view.SendButton);
        Assert.Equal(3, stand.Asked[2].Turns.Count); // not the failed one on top
    });

    [Fact]
    public void ClosingStopsTheRequest() => Sta.Run(() =>
    {
        var stand = new Stand { Later = new() };
        var view = stand.View();
        var sending = view.SendAsync(Mars.Ask("x", "y"));

        Click(view.CloseButton);
        view.Cancel();

        Assert.Equal(1, stand.Closed);
        Assert.True(stand.Token.IsCancellationRequested);
        stand.Later.SetResult(("", "MarsStopped"));
        sending.GetAwaiter().GetResult();
    });

    [Fact]
    public void LinksOfAnAnswerAreOfferedAndOpenedOnlyByAClick() => Sta.Run(() =>
    {
        var stand = new Stand { Answer = ("See https://example.com/a and http://example.com/no", null) };
        var view = stand.Sent();

        var link = Assert.IsType<Button>(Assert.Single(view.Links.Children));
        Assert.Empty(stand.Opened);
        Click(link);
        Assert.Equal(["https://example.com/a"], stand.Opened);

        stand.Opens = false;
        Click(link);
        Assert.Equal(UiText.Get("MarsLinkRefused"), view.Status.Text);
    });

    [Fact]
    public void ArabicTextReadsFromTheRight() => Sta.Run(() =>
    {
        var stand = new Stand { Answer = ("مرحبا بالعالم", null) };
        var view = stand.View(selected: "نص");
        view.SendAsync(Mars.Ask("x", "نص")).GetAwaiter().GetResult();

        Assert.Equal(FlowDirection.RightToLeft, view.AnswerBox.FlowDirection);
        Assert.Equal(FlowDirection.RightToLeft, view.SelectedBox.FlowDirection);
        Assert.Equal(FlowDirection.LeftToRight, new Stand().Sent().AnswerBox.FlowDirection);
    });

    [Fact]
    public void WithNothingToWorkOnTheBoxOnlySaysWhy() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var view = MarsBoxView.Message(UiText.Get("MarsNothing"));
        var closed = 0;
        view.CloseRequested += () => closed++;

        Assert.Equal(UiText.Get("MarsNothing"), view.Status.Text);
        Assert.Equal(Visibility.Collapsed, view.AnswerBox.Visibility);
        Assert.Equal(Visibility.Collapsed, view.CopyButton.Visibility);
        view.Press("marscopy");
        view.Press("marsfollowup");
        Click(view.CloseButton);
        Assert.Equal(1, closed);
    });

    [Fact]
    public void TheAnswerIsReadAloudOnlyWhenAskedAndTheSameButtonStopsIt() => Sta.Run(() =>
    {
        var stand = new Stand { Talking = new() };
        var view = stand.Sent();
        Assert.Empty(stand.Said);

        Click(view.ReadButton);

        Assert.Equal("The answer", Assert.Single(stand.Said).Text);
        Assert.Equal(UiText.Get("MarsStopReading"), Label(view.ReadButton));
        Assert.True(view.ReadButton.IsEnabled);

        view.Press("marsread");

        Assert.True(stand.Said[0].Token.IsCancellationRequested);
        Assert.Single(stand.Said);
        stand.Talking.SetResult(null);
        Pump();
        Assert.Equal(UiText.Get("MarsRead"), Label(view.ReadButton));
    });

    [Fact]
    public void ANewRequestOrClosingStopsTheReading() => Sta.Run(() =>
    {
        var stand = new Stand { Talking = new() };
        var view = stand.Sent();
        view.Press("marsread");

        view.Press("marsfollowup");
        view.QuestionBox.Text = "more";
        Click(view.SendButton);
        Assert.True(stand.Said[0].Token.IsCancellationRequested);
        stand.Talking.SetResult(null);
        Pump();

        stand.Talking = new();
        view.Press("marsread");
        view.Cancel();
        Assert.True(stand.Said[1].Token.IsCancellationRequested);
    });

    [Fact]
    public void WithoutAVoiceTheBoxSaysSo() => Sta.Run(() =>
    {
        var stand = new Stand { SpeakError = "MarsNoVoice" };
        var view = stand.Sent();

        view.Press("marsread");

        Assert.Equal(UiText.Get("MarsNoVoice"), view.Status.Text);
    });

    [Fact]
    public void ThereIsNothingToReadWhileTheAnswerIsOnItsWay() => Sta.Run(() =>
    {
        var stand = new Stand { Later = new() };
        var view = stand.View();
        var sending = view.SendAsync(Mars.Ask("x", "y"));
        stand.Piece("Half");

        view.Press("marsread");
        view.Press("marstranslate");

        Assert.False(view.ReadButton.IsEnabled || view.TranslateButton.IsEnabled);
        Assert.Empty(stand.Said);
        Assert.Single(stand.Asked);
        stand.Later.SetResult(("Half", null));
        sending.GetAwaiter().GetResult();
    });

    [Fact]
    public void TranslateAndReadAloudTranslatesTheSelectionAndReadsTheResult() => Sta.Run(() =>
    {
        var stand = new Stand();
        var view = stand.Sent();

        stand.Answer = ("La respuesta", null);
        Click(view.TranslateButton);
        Pump();

        Assert.StartsWith("Translate it.", stand.Asked[1].System);
        Assert.Contains("picked words", Assert.Single(stand.Asked[1].Turns).Text);
        Assert.Equal("La respuesta", view.AnswerBox.Text);
        Assert.Equal("La respuesta", Assert.Single(stand.Said).Text);

        view.Press("marstranslate"); // the translation is there: nothing is sent a second time
        Pump();

        Assert.Equal(2, stand.Asked.Count);
        Assert.Equal(2, stand.Said.Count);
    });

    [Fact]
    public void AFailedTranslationDoesNotReadTheAnswerBeforeIt() => Sta.Run(() =>
    {
        var stand = new Stand();
        var view = stand.Sent();
        stand.Answer = ("", "AiBusy");

        view.Press("marstranslate");
        Pump();

        Assert.Equal("The answer", view.AnswerBox.Text);
        Assert.Empty(stand.Said);
    });

    [Fact]
    public void TextReadFromTheScreenHasNothingToReplace() => Sta.Run(() =>
    {
        var stand = new Stand { FromScreen = true };
        var view = stand.Sent();

        Assert.Equal(Visibility.Collapsed, view.ReplaceButton.Visibility);
        Assert.False(view.ReplaceButton.IsEnabled);
        view.Press("marsreplace");
        Assert.Empty(stand.Replaced);
        Assert.True(view.CopyButton.IsEnabled);
    });

    [Fact]
    public void WithNoSelectionTheBoxOffersToReadTheScreenOrToChat() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var did = new List<string>();
        var view = MarsBoxView.Message(UiText.Get("MarsNothing"), () => did.Add("screen"), () => did.Add("chat"));
        view.CloseRequested += () => did.Add("close");

        Assert.Equal([UiText.Get("MarsReadScreen"), UiText.Get("MarsChat")], view.Offers.Select(Label));
        Assert.Same(view.Offers[0], view.FirstFocus);
        Click(view.Offers[0]);
        Click(view.Offers[1]);

        Assert.Equal(["close", "screen", "close", "chat"], did);
        Assert.Empty(MarsBoxView.Message("x").Offers);
    });

    [Fact]
    public async Task ALinkIsOpenedAsTheGuardReturnsItOrNotAtAll()
    {
        var opened = new List<string>();

        Assert.True(await MarsSession.OpenLinkAsync("https://EXAMPLE.com", (_, _) => Task.FromResult<Uri?>(new Uri("https://example.com/")), opened.Add));
        Assert.False(await MarsSession.OpenLinkAsync("https://router", (_, _) => Task.FromResult<Uri?>(null), opened.Add));

        Assert.Equal(["https://example.com/"], opened);
    }

    [Fact]
    public void ClosingTheBoxStopsAPasteThatIsOnItsWay() => Sta.Run(() =>
    {
        var stand = new Stand();
        var view = stand.Sent();
        view.Press("marsreplace");
        Assert.True(stand.ReplaceToken.CanBeCanceled);

        view.Cancel();

        Assert.True(stand.ReplaceToken.IsCancellationRequested);
    });

    /// <summary>An open window keeps the provider it was opened with, so a change closes it. The window is never shown.</summary>
    [Theory]
    [InlineData("anthropic", "", "m1", true)]
    [InlineData("openai", "https://other.example.com/v1", "m1", true)]
    [InlineData("openai", "https://api.example.com/v1", "m2", true)]
    [InlineData("", "", "", true)] // switched off
    [InlineData("openai", "https://api.example.com/v1", "m1", false)]
    public void AWindowOfMarsClosesWhenTheTextWouldGoElsewhere(string provider, string endpoint, string model, bool closes) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var folder = Directory.CreateTempSubdirectory("dockhaven-mars-").FullName;
        try
        {
            var opened = new MarsSettings("openai", "https://api.example.com/v1", "m1");
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder, "settings.json")));
            Assert.Null(preferences.Save(preferences.Current with { Mars = opened }));
            var window = new Window();
            var closed = 0;
            window.Closed += (_, _) => closed++;
            MarsSession.CloseWhenMoved(window, preferences, opened);

            Assert.Null(preferences.Save(preferences.Current with { Mars = new MarsSettings(provider, endpoint, model, "Arabic") }));

            Assert.Equal(closes ? 1 : 0, closed);
            window.Close();
        }
        finally { Directory.Delete(folder, true); }
    });

    /// <summary>Second check: what counts is the address that is used, not how the setting writes it.</summary>
    [Theory]
    [InlineData("openai", "", "https://api.openai.com/v1")]
    [InlineData("openai", "https://api.openai.com/v1", "")]
    [InlineData("anthropic", "", "https://elsewhere.example.com/v1")] // it has one address, whatever is written
    public void WritingOutTheAddressAlreadyUsedKeepsMarsOpen(string provider, string before, string after) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var folder = Directory.CreateTempSubdirectory("dockhaven-mars-").FullName;
        try
        {
            var opened = new MarsSettings(provider, before, "m1");
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder, "settings.json")));
            Assert.Null(preferences.Save(preferences.Current with { Mars = opened }));
            var window = new Window();
            var closed = 0;
            window.Closed += (_, _) => closed++;
            MarsSession.CloseWhenMoved(window, preferences, opened);

            Assert.Null(preferences.Save(preferences.Current with { Mars = opened with { Endpoint = after } }));

            Assert.Equal(0, closed);
            window.Close();
        }
        finally { Directory.Delete(folder, true); }
    });
}
