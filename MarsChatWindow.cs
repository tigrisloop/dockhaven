using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// The small chat of Mars, offered when there is no selection to work on. It shows who gets the messages before the first one is
/// typed. The talk lives only as long as the window: nothing of it is saved or logged. The answers are only shown (ADR 0006).
/// The window around it is <see cref="MarsBoxWindow"/>.
/// </summary>
internal sealed class MarsChatView : MarsPanel
{
    private readonly MarsSettings _settings;
    private readonly Func<MarsPrompt, Action<string>, CancellationToken, Task<(string Text, string? ErrorKey)>> _ask;
    private readonly ScrollViewer _scroller;
    private CancellationTokenSource? _request;
    private (MarsPrompt Prompt, string Answer)? _talk; // what has been said: the next message follows on it

    internal TextBlock Destination { get; } = Line(12);
    internal TextBlock Status { get; } = Line(12);
    internal StackPanel Talk { get; } = new();
    internal TextBox Input { get; } = TypingField(72, UiText.Get("MarsMessage"));
    internal Button SendButton { get; }
    internal Button StopButton { get; }

    internal override FrameworkElement FirstFocus => Input;

    internal MarsChatView(MarsSettings settings, Func<MarsPrompt, Action<string>, CancellationToken, Task<(string Text, string? ErrorKey)>> ask,
        MarsHear? hear = null)
        : base(UiText.Get("MarsChat"))
    {
        _settings = settings;
        _ask = ask;
        Destination.Text = DestinationOf(settings);
        if (Mars.LeavesPc(settings)) Destination.Foreground = Ui.Solid("#FFFFB340");
        Destination.Margin = new Thickness(0, 0, 0, 6);
        Status.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetLiveSetting(Status, AutomationLiveSetting.Polite);

        SendButton = Ui.Pill(UiText.Get("AiSend"), async (_, _) => await SendAsync());
        StopButton = Ui.Pill(UiText.Get("MarsStop"), (_, _) => _request?.Cancel());
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var button in new[] { SendButton, StopButton })
        {
            AutomationProperties.SetName(button, ((TextBlock)button.Content).Text);
            buttons.Children.Add(button);
        }
        StopButton.Visibility = Visibility.Collapsed;
        if (hear is not null)
        {
            var speak = Microphone(hear, Input, Status);
            speak.Margin = new Thickness(0, 0, 6, 0);
            buttons.Children.Insert(0, speak);
        }

        // Enter sends, Shift+Enter starts a new line.
        Input.AcceptsReturn = true;
        Input.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
            e.Handled = true;
            await SendAsync();
        };
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(Input);

        _scroller = new ScrollViewer { Content = Talk, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var panel = new StackPanel();
        foreach (var child in new UIElement[] { Header, Destination, _scroller, Status, row }) panel.Children.Add(child);
        Child = panel;
        Say(Status, "");
    }

    internal async Task SendAsync()
    {
        var message = Input.Text.Trim();
        if (_request is not null || message.Length == 0) return;
        var prompt = Mars.Recent(_talk is { } talk ? Mars.FollowUp(talk.Prompt, talk.Answer, message) : Mars.Ask(MarsActions.ChatTask, question: message));
        var asked = Add(message, "AiQuestion");
        asked.SetResourceReference(TextBox.ForegroundProperty, "TextSecondary");
        asked.FontWeight = FontWeights.SemiBold;
        var answer = Add("", "AiAnswer");
        Input.Clear();

        using var request = _request = new CancellationTokenSource();
        Busy(true);
        Say(Status, UiText.Get("AiWaiting"));
        var (text, error) = await _ask(prompt, piece =>
        {
            if (answer.Text.Length == 0) Say(Status, "");
            answer.AppendText(piece);
            answer.FlowDirection = DirectionOf(answer.Text);
            _scroller.ScrollToEnd();
        }, request.Token);
        _request = null;
        Busy(false);

        // A part of an answer is what the person sees, so it is part of the talk. With none, or a refusal, the message goes back.
        if (error is null || !string.IsNullOrWhiteSpace(text) && error != "MarsRefused")
        {
            _talk = (prompt, text);
            answer.Text = text;
            answer.FlowDirection = DirectionOf(text);
        }
        else
        {
            Talk.Children.Remove(asked);
            Talk.Children.Remove(answer);
            if (Input.Text.Length == 0) Input.Text = message;
        }
        Say(Status, UiText.Get(StatusKey(error, _settings)));
        _scroller.ScrollToEnd();
    }

    private TextBox Add(string text, string name)
    {
        var box = Field(double.PositiveInfinity);
        box.Text = text;
        box.FlowDirection = DirectionOf(text);
        box.Margin = new Thickness(0, 0, 0, 8);
        AutomationProperties.SetName(box, UiText.Get(name));
        Talk.Children.Add(box);
        return box;
    }

    private void Busy(bool busy)
    {
        SendButton.IsEnabled = !busy;
        SendButton.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    internal override void Cancel()
    {
        base.Cancel();
        _request?.Cancel();
    }
}
