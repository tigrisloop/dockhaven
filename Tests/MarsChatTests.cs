using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>The chat of Mars, and what text read from the screen becomes. No window is shown and no provider is called.</summary>
[Collection("UiText")]
public sealed class MarsChatTests
{
    private sealed class Stand
    {
        internal readonly List<MarsPrompt> Asked = [];
        internal (string Text, string? Error) Answer = ("Hello", null);
        internal TaskCompletionSource<(string, string?)>? Later;
        internal Action<string> Piece = _ => { };
        internal CancellationToken Token;

        internal MarsChatView View(MarsSettings? settings = null)
        {
            TestApplication.Ensure();
            return new MarsChatView(settings ?? new MarsSettings("openai", Model: "m"), (prompt, onText, token) =>
            {
                Asked.Add(prompt);
                Piece = onText;
                Token = token;
                if (Later is not null) return Later.Task;
                if (Answer.Text.Length > 0) onText(Answer.Text);
                return Task.FromResult<(string, string?)>(Answer.Error == "MarsRefused" ? ("", Answer.Error) : Answer);
            });
        }
    }

    private static void Send(MarsChatView view, string text)
    {
        view.Input.Text = text;
        view.SendButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static string[] Shown(MarsChatView view) => view.Talk.Children.OfType<TextBox>().Select(box => box.Text).ToArray();

    [Fact]
    public void TheDestinationIsNamedBeforeTheFirstMessageAndNothingIsSentOnItsOwn() => Sta.Run(() =>
    {
        var stand = new Stand();

        var view = stand.View();
        Send(view, "  ");

        Assert.Equal(UiText.Format("MarsGoesTo", "OpenAI (api.openai.com)\u200E"), view.Destination.Text);
        Assert.Empty(stand.Asked);
        Assert.Same(view.Input, view.FirstFocus);
    });

    /// <summary>"Chat" can be picked with Enter: the Enter that is still down must not send what stands in the field.</summary>
    [Fact]
    public void AnEnterThatWasDownWhenTheWindowOpenedSendsNothing() => Sta.Run(() =>
    {
        var stand = new Stand();
        var view = stand.View();
        view.Input.Text = "draft";
        var window = new MarsBoxWindow(view, new Point(0, 0), key => key == KeyInterop.VirtualKeyFromKey(Key.Enter));
        using var keys = new KeySource();

        Assert.True(keys.Down(view.Input, Key.Enter));
        Assert.Empty(stand.Asked);

        keys.Up(view.Input, Key.Enter);
        keys.Down(view.Input, Key.Enter);
        Assert.Equal("draft", Assert.Single(stand.Asked).Turns[0].Text);
        window.Close();
    });

    [Fact]
    public void ASpaceThatWasDownWhenTheOfferOpenedPicksNeitherOfIts() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var view = MarsBoxView.Message("why", () => { }, () => { });
        var window = new MarsBoxWindow(view, new Point(0, 0), key => key == KeyInterop.VirtualKeyFromKey(Key.Space));
        using var keys = new KeySource();

        Assert.True(keys.Down(view.Offers[0], Key.Space));
        keys.Up(view.Offers[0], Key.Space);
        Assert.False(keys.Down(view.Offers[0], Key.Space));
        window.Close();
    });

    /// <summary>The box is in front already, so nothing tells it of the key: its own shortcut does.</summary>
    [Fact]
    public void AKeyStillDownFromTheBoxsOwnShortcutDoesNothingInTheBox() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var view = MarsBoxView.Message("why", () => { }, () => { });
        var down = 0;
        var window = new MarsBoxWindow(view, new Point(0, 0), key => key == down);
        using var keys = new KeySource();
        down = KeyInterop.VirtualKeyFromKey(Key.Enter);

        window.Press("marsread");

        Assert.True(keys.Down(view.Offers[0], Key.Enter)); // the repeat of the held key
        keys.Up(view.Offers[0], Key.Enter);
        Assert.False(keys.Down(view.Offers[0], Key.F)); // any other key is free
        window.Close();
    });

    [Fact]
    public void AMessageIsSentAsTypedAndTheNextOneCarriesTheTalk() => Sta.Run(() =>
    {
        var stand = new Stand();
        var view = stand.View();

        Send(view, "What is a dock?");

        var first = stand.Asked[0];
        Assert.Equal(MarsActions.ChatTask, first.System);
        Assert.Contains("Mars", first.System);
        Assert.Equal("What is a dock?", Assert.Single(first.Turns).Text);
        Assert.Equal(["What is a dock?", "Hello"], Shown(view));
        Assert.Equal("", view.Input.Text);

        stand.Answer = ("Yes", null);
        Send(view, "Sure?");

        Assert.Equal(["What is a dock?", "Hello", "Sure?"], stand.Asked[1].Turns.Select(t => t.Text));
        Assert.Equal(["What is a dock?", "Hello", "Sure?", "Yes"], Shown(view));
    });

    [Theory]
    [InlineData("", "AiBusy")]
    [InlineData("I will", "MarsRefused")]
    [InlineData("\n\n", "AiEmpty")]
    public void AMessageThatGotNoAnswerGoesBackIntoTheField(string text, string error) => Sta.Run(() =>
    {
        var stand = new Stand();
        var view = stand.View();
        Send(view, "one");
        stand.Answer = (text, error);

        Send(view, "two");

        Assert.Equal(["one", "Hello"], Shown(view));
        Assert.Equal("two", view.Input.Text);
        Assert.Equal(UiText.Get(error), view.Status.Text);

        stand.Answer = ("ok", null);
        Send(view, "two");
        Assert.Equal(["one", "Hello", "two"], stand.Asked[2].Turns.Select(t => t.Text));
    });

    [Fact]
    public void AnAnswerThatWasStoppedStaysAndIsPartOfTheTalk() => Sta.Run(() =>
    {
        var stand = new Stand { Answer = ("Half", "MarsStopped") };
        var view = stand.View();
        Send(view, "one");

        Assert.Equal(["one", "Half"], Shown(view));
        Assert.Equal(UiText.Get("MarsStopped"), view.Status.Text);
        Send(view, "two");
        Assert.Equal(["one", "Half", "two"], stand.Asked[1].Turns.Select(t => t.Text));
    });

    [Fact]
    public void WhileAnAnswerArrivesItCanOnlyBeStoppedAndClosingStopsItToo() => Sta.Run(() =>
    {
        var stand = new Stand { Later = new() };
        var view = stand.View();
        Send(view, "one");
        stand.Piece("Ha");

        Assert.Equal(["one", "Ha"], Shown(view));
        Assert.False(view.SendButton.IsEnabled);
        Assert.Equal(Visibility.Visible, view.StopButton.Visibility);
        Send(view, "again");
        Assert.Single(stand.Asked);

        view.Cancel();
        Assert.True(stand.Token.IsCancellationRequested);
    });

    [Fact]
    public void ArabicMessagesReadFromTheRight() => Sta.Run(() =>
    {
        var stand = new Stand { Answer = ("مرحبا", null) };
        var view = stand.View();

        Send(view, "أهلا");

        Assert.All(view.Talk.Children.OfType<TextBox>(), box => Assert.Equal(FlowDirection.RightToLeft, box.FlowDirection));
    });

    [Fact]
    public void ALongTalkDropsItsOldestMessagesAndKeepsTheQuestion()
    {
        var prompt = Mars.Ask("task", question: "first");
        for (var i = 0; i < 5; i++) prompt = Mars.FollowUp(prompt, new string('a', 20000), "question " + i);

        var recent = Mars.Recent(prompt);

        Assert.True(recent.Turns.Sum(t => t.Text.Length) <= Mars.MaxTalkChars);
        Assert.False(recent.Turns[0].Assistant);
        Assert.Equal("question 4", recent.Turns[^1].Text);
        Assert.Equal("task", recent.System);
        Assert.Same(recent, Mars.Recent(recent));
    }

    [Fact]
    public void TextReadFromTheScreenIsTreatedLikeASelection()
    {
        Assert.Equal(new Selection(SelectionStatus.Text, "one\ntwo"), MarsSession.FromScreen(" one\r\ntwo \r\n"));

        var long_ = MarsSession.FromScreen(new string('x', AskAi.MaxContextChars + 5));
        Assert.True(long_.Clipped);
        Assert.Equal(AskAi.MaxContextChars, long_.Text.Length);
    }
}
