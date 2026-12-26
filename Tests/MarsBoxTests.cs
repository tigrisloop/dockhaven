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
        internal CancellationToken Token;
        internal (string Text, string? Error) Answer = ("The answer", null);
        internal bool Replaces = true, Opens = true;
        internal int Closed;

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
                text => { Replaced.Add(text); return Task.FromResult(Replaces); },
                link => { Opened.Add(link); return Task.FromResult(Opens); }));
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
    public void ReplacingIsAnActOfItsOwnAndClosesTheBoxWhenItWorked() => Sta.Run(() =>
    {
        var stand = new Stand { Replaces = false };
        var view = stand.Sent();

        view.Press("marsreplace");
        Assert.Equal(["The answer"], stand.Replaced);
        Assert.Equal(UiText.Get("MarsReplaceFailed"), view.Status.Text);
        Assert.Equal(0, stand.Closed);

        stand.Replaces = true;
        Click(view.ReplaceButton);
        Assert.Equal(1, stand.Closed);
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
    public async Task ALinkIsOpenedAsTheGuardReturnsItOrNotAtAll()
    {
        var opened = new List<string>();

        Assert.True(await MarsSession.OpenLinkAsync("https://EXAMPLE.com", (_, _) => Task.FromResult<Uri?>(new Uri("https://example.com/")), opened.Add));
        Assert.False(await MarsSession.OpenLinkAsync("https://router", (_, _) => Task.FromResult<Uri?>(null), opened.Add));

        Assert.Equal(["https://example.com/"], opened);
    }
}
