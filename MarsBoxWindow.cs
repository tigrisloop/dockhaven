using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// What one box of Mars works with. Everything that reaches outside (the provider, the clipboard, a paste, the browser, the voice)
/// is handed in. <paramref name="Replace"/> is null when the text was read from the screen: there is no selection to replace.
/// </summary>
internal sealed record MarsBox(MarsSettings Settings, string Title, string Selected, bool Clipped, bool Private,
    Func<MarsPrompt, Action<string>, CancellationToken, Task<(string Text, string? ErrorKey)>> Ask,
    Func<string, bool> Copy, Func<string, CancellationToken, Task<bool>>? Replace, Func<string, Task<bool>> OpenLink,
    string Translate, Func<string, CancellationToken, Task<string?>> Speak, MarsHear? Hear = null);

/// <summary>What a glass window of Mars beside the pointer holds: the box or the chat.</summary>
internal abstract class MarsPanel : Border
{
    internal event Action? CloseRequested;

    /// <summary>The title row: the window can be dragged by it.</summary>
    internal FrameworkElement Header { get; }

    internal Button CloseButton { get; }

    /// <summary>The microphone; there is one only where Local Whisper is installed.</summary>
    internal Button? SpeakButton { get; private set; }

    private CancellationTokenSource? _voice;
    private TaskCompletionSource? _stopVoice;

    /// <summary>What takes the keyboard when the window opens.</summary>
    internal virtual FrameworkElement FirstFocus => CloseButton;

    private protected MarsPanel(string title)
    {
        Padding = new Thickness(14);
        CornerRadius = new CornerRadius(12);
        var header = Ui.Header(title, Close);
        header.Background = Brushes.Transparent; // the whole row can be dragged
        CloseButton = (Button)((StackPanel)header.Children[0]).Children[^1];
        Header = header;
    }

    private protected void Close() => CloseRequested?.Invoke();

    /// <summary>Stops whatever runs: the window is going away.</summary>
    internal virtual void Cancel() => _voice?.Cancel();

    /// <summary>
    /// The button that types what is said into <paramref name="input"/>: one press records, the next one ends the recording. What
    /// comes back is only typed; the person sends it. <paramref name="starting"/> runs before the microphone opens.
    /// </summary>
    private protected Button Microphone(MarsHear hear, TextBox input, TextBlock status, Action? starting = null)
    {
        SpeakButton = Ui.IconButton(Ui.Icon("IconMic", 14), async (_, _) => await TalkAsync(hear, input, status, starting),
            UiText.Get("MarsSpeak"), 28, 28);
        SpeakButton.Margin = new Thickness(8, 0, 0, 0);
        SpeakButton.VerticalAlignment = VerticalAlignment.Bottom;
        return SpeakButton;
    }

    private async Task TalkAsync(MarsHear hear, TextBox input, TextBlock status, Action? starting)
    {
        if (_voice is not null)
        {
            _stopVoice?.TrySetResult();
            return;
        }
        starting?.Invoke();
        using var voice = _voice = new CancellationTokenSource();
        _stopVoice = new TaskCompletionSource();
        ShowMicrophone("IconCheck", "MarsSpeakStop");
        var focused = false; // the keyboard was on the button when it was switched off, and so left it
        var (text, error) = await hear(_stopVoice.Task, state =>
        {
            if (state == "MarsWriting")
            {
                focused = SpeakButton!.IsKeyboardFocused;
                SpeakButton.IsEnabled = false;
            }
            Say(status, UiText.Get(state));
        }, voice.Token);
        _voice = null;
        SpeakButton!.IsEnabled = true;
        ShowMicrophone("IconMic", "MarsSpeak");
        if (voice.IsCancellationRequested) return;
        Say(status, error is null ? "" : UiText.Get(error));
        if (error is not null || text.Length == 0)
        {
            if (focused) SpeakButton.Focus();
            return;
        }

        var typed = input.Text.TrimEnd();
        input.Text = AskAi.Clip(typed.Length == 0 ? text : typed + " " + text, AskAi.MaxQuestionChars);
        input.FlowDirection = DirectionOf(input.Text);
        input.CaretIndex = input.Text.Length;
        input.Focus();
    }

    private void ShowMicrophone(string icon, string name)
    {
        SpeakButton!.Content = Ui.Icon(icon, 14);
        SpeakButton.ToolTip = UiText.Get(name);
        AutomationProperties.SetName(SpeakButton, UiText.Get(name));
    }

    /// <summary>Who gets the text, and whether it leaves this PC.</summary>
    internal static string DestinationOf(MarsSettings settings) =>
        // The mark keeps the closing bracket with the host: in an Arabic sentence it would turn around.
        UiText.Format(Mars.LeavesPc(settings) ? "MarsGoesTo" : "MarsStaysHere", $"{Mars.Name(settings.Provider)} ({Mars.Address(settings)?.Host ?? "?"})\u200E");

    /// <summary>The text for how a request ended.</summary>
    private protected static string StatusKey(string? error, MarsSettings settings) => error switch
    {
        null => "MarsDone",
        "AiTimeout" => "MarsTimeout", // the older text names the 30 seconds of the old window
        "AiWrongModel" when settings.Model.Length == 0 => "MarsNoModel", // none is preset
        _ => error
    };

    /// <summary>A box that takes the width, then its buttons. A grid, so that Tab goes through them in the shown order.</summary>
    private protected static void FillRow(Grid row, FrameworkElement box, params FrameworkElement?[] after)
    {
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(box);
        foreach (var part in after.OfType<FrameworkElement>())
        {
            Grid.SetColumn(part, row.ColumnDefinitions.Count);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(part);
        }
    }

    private protected static FlowDirection DirectionOf(string text) => AskAi.IsRightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    private protected static TextBlock Line(double size)
    {
        var line = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap };
        line.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        return line;
    }

    private protected static TextBox Field(double most)
    {
        var box = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = most, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        box.SetResourceReference(TextBox.ForegroundProperty, "TextPrimary");
        box.SetResourceReference(TextBox.CaretBrushProperty, "TextPrimary");
        return box;
    }

    /// <summary>A field the person types in.</summary>
    private protected static TextBox TypingField(double most, string name)
    {
        var box = Field(most);
        box.IsReadOnly = false;
        box.MaxLength = AskAi.MaxQuestionChars;
        box.BorderThickness = new Thickness(0, 0, 0, 1);
        box.SetResourceReference(BorderBrushProperty, "TextSecondary");
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>Writes to a status line and has Narrator say it.</summary>
    private protected static void Say(TextBlock status, string text)
    {
        var changed = status.Text != text;
        status.Text = text;
        status.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (changed && text.Length > 0) UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>The words on a pill, with or without an icon.</summary>
    private protected static void Label(Button button, string text)
    {
        var label = button.Content as TextBlock ?? ((StackPanel)button.Content).Children.OfType<TextBlock>().Single();
        label.Text = text;
        AutomationProperties.SetName(button, text);
    }
}

/// <summary>
/// What the box beside the pointer shows: who gets the text, the text that was read, the answer as it arrives and what can be done
/// with it. The answer is only shown; copying it, replacing the selection with it and opening a link in it are each an act of the
/// person (ADR 0006). Nothing is logged.
/// </summary>
internal sealed class MarsBoxView : MarsPanel
{
    private readonly MarsBox? _box;
    private CancellationTokenSource? _request, _speech;
    private readonly CancellationTokenSource _closed = new(); // the box is gone: what it asked for is not done any more
    private (MarsPrompt Prompt, string Answer)? _talk; // the last complete answer: what a follow-up is about
    private bool _complete, _busy, _pasted;

    internal TextBlock Destination { get; } = Line(12);
    internal TextBlock Note { get; } = Line(12);
    internal TextBox SelectedBox { get; } = Field(54);
    internal TextBox AnswerBox { get; } = Field(220);
    internal TextBlock Status { get; } = Line(12);
    internal StackPanel Links { get; } = new();
    internal Grid QuestionRow { get; } = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
    internal TextBox QuestionBox { get; } = TypingField(72, UiText.Get("AiQuestion"));
    internal Button SendButton { get; }
    internal Button CopyButton { get; }
    internal Button ReplaceButton { get; }
    internal Button FollowUpButton { get; }
    internal Button TranslateButton { get; }
    internal Button ReadButton { get; }
    internal Button StopButton { get; }
    internal List<Button> Offers { get; } = [];

    internal override FrameworkElement FirstFocus => _box is not null ? AnswerBox : Offers.Count > 0 ? Offers[0] : CloseButton;

    internal MarsBoxView(MarsBox box) : this(box, box.Title)
    {
    }

    /// <summary>
    /// A box that only says why there is nothing to work on. With the two actions it offers what can be done instead: the box closes
    /// first, then the action runs.
    /// </summary>
    internal static MarsBoxView Message(string text, Action? readScreen = null, Action? chat = null)
    {
        var view = new MarsBoxView(null, "Mars");
        view.Say(text);
        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (name, icon, offered) in new[] { ("MarsReadScreen", "IconClipboard", readScreen), ("MarsChat", "IconEdit", chat) })
        {
            if (offered is null) continue;
            var button = Ui.Pill(UiText.Get(name), (_, _) =>
            {
                view.Close();
                offered();
            }, icon);
            AutomationProperties.SetName(button, UiText.Get(name));
            button.Margin = new Thickness(0, 0, 6, 4);
            view.Offers.Add(button);
            row.Children.Add(button);
        }
        ((StackPanel)view.Child).Children.Add(row);
        return view;
    }

    private MarsBoxView(MarsBox? box, string title) : base(title)
    {
        _box = box;

        SendButton = Ui.Pill(UiText.Get("AiSend"), async (_, _) => await AskFollowUpAsync());
        CopyButton = Action("MarsCopy", "marscopy", "IconCopy");
        ReplaceButton = Action("MarsReplace", "marsreplace", "IconSwap");
        FollowUpButton = Action("MarsFollowUp", "marsfollowup", "IconEdit");
        TranslateButton = Action("MarsTranslateRead", "marstranslate", "IconGlobe");
        ReadButton = Action("MarsRead", "marsread", "IconVolume");
        StopButton = Ui.Pill(UiText.Get("MarsStop"), (_, _) => _request?.Cancel());
        foreach (var button in new[] { SendButton, StopButton }) AutomationProperties.SetName(button, ((TextBlock)button.Content).Text);

        Destination.Margin = new Thickness(0, 0, 0, 4);
        Note.Foreground = Ui.Solid("#FFFFB340");
        SelectedBox.SetResourceReference(TextBox.ForegroundProperty, "TextSecondary");
        SelectedBox.Margin = new Thickness(0, 4, 0, 6);
        SelectedBox.FontSize = 12;
        AnswerBox.MinHeight = 24;
        Status.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetName(SelectedBox, UiText.Get("MarsSelected"));
        AutomationProperties.SetName(AnswerBox, UiText.Get("AiAnswer"));
        AutomationProperties.SetLiveSetting(Status, AutomationLiveSetting.Polite);

        QuestionBox.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await AskFollowUpAsync();
        };
        SendButton.Margin = new Thickness(8, 0, 0, 0);
        // Else the microphone would record the box's own voice.
        var microphone = box?.Hear is { } hear ? Microphone(hear, QuestionBox, Status, StopReading) : null;
        FillRow(QuestionRow, QuestionBox, microphone, SendButton);

        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        Button[] actions = [CopyButton, ReplaceButton, FollowUpButton, TranslateButton, ReadButton, StopButton];
        foreach (var button in actions)
        {
            button.Margin = new Thickness(0, 0, 6, 4);
            buttons.Children.Add(button);
        }

        var panel = new StackPanel();
        foreach (var child in new UIElement[] { Header, Destination, Note, SelectedBox, AnswerBox, Status, Links, QuestionRow, buttons })
            panel.Children.Add(child);
        Child = panel;

        CopyButton.Click += (_, _) => Copy();
        ReplaceButton.Click += async (_, _) => await ReplaceAsync();
        FollowUpButton.Click += (_, _) => OpenQuestion();
        TranslateButton.Click += async (_, _) => await TranslateAndReadAsync();
        ReadButton.Click += async (_, _) => await ReadOrStopAsync();

        if (box is null)
        {
            foreach (var part in new FrameworkElement[] { Destination, SelectedBox, AnswerBox, buttons }) part.Visibility = Visibility.Collapsed;
            foreach (var button in actions) button.Visibility = Visibility.Collapsed;
        }
        else
        {
            Destination.Text = DestinationOf(box.Settings);
            if (Mars.LeavesPc(box.Settings)) Destination.Foreground = Ui.Solid("#FFFFB340");
            SelectedBox.Text = box.Selected;
            SelectedBox.FlowDirection = DirectionOf(box.Selected);
            if (box.Replace is null) ReplaceButton.Visibility = Visibility.Collapsed;
        }
        var notes = new[] { box?.Private == true ? UiText.Get("AiPrivate") : null, box?.Clipped == true ? UiText.Get("MarsClipped") : null };
        Note.Text = string.Join("\n", notes.OfType<string>());
        Note.Visibility = Note.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Say("");
        Update();
    }

    /// <summary>A button of the answer, with its shortcut in the tip.</summary>
    private static Button Action(string name, string shortcut, string icon)
    {
        var text = UiText.Get(name);
        var button = Ui.Pill(text, (_, _) => { }, icon);
        AutomationProperties.SetName(button, text);
        if (ShortcutActions.Shown(shortcut) is not { } chord) return button;
        button.ToolTip = $"{text} ({chord.Display})";
        AutomationProperties.SetAcceleratorKey(button, chord.Display);
        return button;
    }

    /// <summary>One of the box's own shortcuts.</summary>
    internal void Press(string id)
    {
        if (id == "marscopy" && CopyButton.IsEnabled) Copy();
        else if (id == "marsreplace" && ReplaceButton.IsEnabled) _ = ReplaceAsync();
        else if (id == "marsfollowup" && FollowUpButton.IsEnabled) OpenQuestion();
        else if (id == "marstranslate" && TranslateButton.IsEnabled) _ = TranslateAndReadAsync();
        else if (id == "marsread" && ReadButton.IsEnabled) _ = ReadOrStopAsync();
    }

    /// <summary>True when the whole answer arrived.</summary>
    internal async Task<bool> SendAsync(MarsPrompt prompt)
    {
        if (_box is null || _busy) return false;
        StopReading();
        var (before, wasComplete) = (AnswerBox.Text, _complete);
        using var request = _request = new CancellationTokenSource();
        _busy = true;
        _complete = false;
        Show("");
        Say(UiText.Get("AiWaiting"));
        Update();

        var (text, error) = await _box.Ask(prompt, piece =>
        {
            if (AnswerBox.Text.Length == 0) Say("");
            AnswerBox.AppendText(piece);
            AnswerBox.FlowDirection = DirectionOf(AnswerBox.Text);
        }, request.Token);

        _busy = false;
        _request = null;
        if (error is null)
        {
            _talk = (prompt, text);
            _complete = true;
            _pasted = false;
            QuestionBox.Clear();
            Show(text);
        }
        // Nothing came of it (or it was refused): the answer before it, if there was one, stays.
        else if (text.Length == 0 || error == "MarsRefused")
        {
            _complete = wasComplete;
            Show(before);
        }
        else Show(text);
        Say(UiText.Get(StatusKey(error, _box.Settings)));
        Update();
        return error is null;
    }

    /// <summary>Reads the answer if it is the translation of the selection; else asks for that translation first and reads it.</summary>
    private async Task TranslateAndReadAsync()
    {
        StopReading();
        var translated = _complete && _talk is { } talk && talk.Prompt.Turns.Count == 1 && talk.Prompt.System.StartsWith(_box!.Translate, StringComparison.Ordinal);
        if (translated || await SendAsync(Mars.Ask(_box!.Translate, _box.Selected))) await ReadAloudAsync();
    }

    private Task ReadOrStopAsync()
    {
        if (_speech is null) return ReadAloudAsync();
        StopReading();
        return Task.CompletedTask;
    }

    private async Task ReadAloudAsync()
    {
        using var speech = _speech = new CancellationTokenSource();
        Update();
        var error = await _box!.Speak(AnswerBox.Text, speech.Token);
        if (_speech != speech) return; // stopped, or another reading took its place
        _speech = null;
        if (error is not null) Say(UiText.Get(error));
        Update();
    }

    private void StopReading()
    {
        var speech = _speech;
        if (speech is null) return;
        _speech = null;
        speech.Cancel();
        Update();
    }

    private void Show(string text)
    {
        AnswerBox.Text = text;
        AnswerBox.FlowDirection = DirectionOf(text);
        Links.Children.Clear();
        foreach (var link in _busy ? [] : Mars.Links(text))
        {
            var address = new TextBlock { Text = link, TextTrimming = TextTrimming.CharacterEllipsis, FlowDirection = FlowDirection.LeftToRight };
            var button = new Button { Content = address, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), ToolTip = link };
            button.SetResourceReference(StyleProperty, "WidgetLinkButton");
            address.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            address.TextDecorations = TextDecorations.Underline;
            AutomationProperties.SetName(button, link);
            button.Click += async (_, _) =>
            {
                if (!await _box!.OpenLink(link)) Say(UiText.Get("MarsLinkRefused"));
            };
            Links.Children.Add(button);
        }
    }

    private void Update()
    {
        var any = !_busy && AnswerBox.Text.Length > 0;
        CopyButton.IsEnabled = any;
        ReplaceButton.IsEnabled = any && _complete && !_pasted && _box is { Clipped: false, Replace: not null };
        TranslateButton.IsEnabled = !_busy && _box is { Selected.Length: > 0 };
        ReadButton.IsEnabled = _speech is not null || any;
        Label(ReadButton, UiText.Get(_speech is null ? "MarsRead" : "MarsStopReading"));
        FollowUpButton.IsEnabled = !_busy && _talk is not null;
        SendButton.IsEnabled = !_busy;
        if (_box is not null) StopButton.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Copy() => Say(UiText.Get(_box!.Copy(AnswerBox.Text) ? "MarsCopied" : "MarsCopyFailed"));

    private async Task ReplaceAsync()
    {
        ReplaceButton.IsEnabled = false;
        // Ctrl+V was sent is all that is known: a page that cannot be typed into ignores it. So the box and its Copy stay.
        var pasted = await _box!.Replace!(AnswerBox.Text, _closed.Token);
        _pasted |= pasted;
        Say(UiText.Get(pasted ? "MarsPasted" : "MarsReplaceFailed"));
        Update();
    }

    private void OpenQuestion()
    {
        QuestionRow.Visibility = Visibility.Visible;
        // The row has to be laid out before it can take the keyboard.
        QuestionRow.UpdateLayout();
        // By its shortcut the program behind has the keyboard: what is typed next would go there, over the text still selected.
        Window.GetWindow(this)?.Activate();
        QuestionBox.Focus();
    }

    internal Task AskFollowUpAsync()
    {
        var question = QuestionBox.Text.Trim();
        return _talk is not { } talk || question.Length == 0 ? Task.CompletedTask : SendAsync(Mars.FollowUp(talk.Prompt, talk.Answer, question));
    }

    /// <summary>Stops a request that is running and the reading: the box is going away.</summary>
    internal override void Cancel()
    {
        base.Cancel();
        _closed.Cancel();
        _request?.Cancel();
        StopReading();
    }

    private void Say(string text) => Say(Status, text);
}

/// <summary>
/// The glass window beside the pointer that holds the box or the chat. It grows with the answer, on the side of the pointer that has
/// room for the tallest it gets, and stays until Esc or its close button, so that the program in front can be used meanwhile. It can
/// be dragged by its title.
/// </summary>
internal sealed class MarsBoxWindow : Window
{
    private readonly MarsPanel _view;
    private readonly Point _pointer;
    private bool _moved;

    /// <param name="pointer">In screen pixels.</param>
    /// <summary>One of the box's own shortcuts arrived: its key is still down and must not type or press anything here.</summary>
    internal void Press(string id)
    {
        _noteHeldKeys();
        (_view as MarsBoxView)?.Press(id);
    }

    private readonly Action _noteHeldKeys;

    internal MarsBoxWindow(MarsPanel view, Point pointer, Func<int, bool>? isDown = null)
    {
        _view = view;
        _pointer = pointer;
        Title = "Mars";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 420;
        MaxHeight = 640; // room for the longest answer and all that stands around it
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Top = -4000; // shown once it is measured, then moved beside the pointer
        GpuTransparency.Prepare(this);
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        FlowDirection = UiText.Current.FlowDirection;
        Content = view;
        view.CloseRequested += Close;
        _noteHeldKeys = HeldKeys.Ignore(this, isDown);
        view.Header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            var from = (Left, Top);
            DragMove();
            _moved |= from != (Left, Top); // a click alone leaves it beside the pointer
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
        SizeChanged += (_, _) => Place();
        DpiChanged += (_, _) => Place();
        Closed += (_, _) => view.Cancel();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        GpuTransparency.Apply(this);
    }

    internal void Present()
    {
        Show();
        var tint = TryFindResource("PanelFrostTint") is Color color ? color : Color.FromArgb(0xEE, 0x18, 0x1D, 0x24);
        if (!GpuTransparency.Frost(this, tint))
        {
            _view.SetResourceReference(Border.BackgroundProperty, "WidgetPopupFill");
            _view.SetResourceReference(Border.BorderBrushProperty, "DockBorderMaterial");
            _view.BorderThickness = new Thickness(1);
        }
        Place();
        Activate();
        _view.FirstFocus.Focus();
    }

    private void Place()
    {
        if (_moved || !IsVisible) return;
        var (x, y) = ((int)_pointer.X, (int)_pointer.Y);
        var scale = Displays.DpiAt(x, y) / 96.0;
        var work = Displays.FromPoint(_pointer).Work;
        var at = MarsLayout.Beside(work, x, y, (int)(ActualWidth * scale), (int)(ActualHeight * scale), (int)(MaxHeight * scale), (int)(18 * scale),
            FlowDirection == FlowDirection.RightToLeft);
        Displays.Move(Displays.Handle(this), at, 0x0001 /* SWP_NOSIZE: the height follows the content */);
    }
}
