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

/// <summary>What one box of Mars works with. Everything that reaches outside (the provider, the clipboard, a paste, the browser) is handed in.</summary>
internal sealed record MarsBox(MarsSettings Settings, string Title, string Selected, bool Clipped, bool Private,
    Func<MarsPrompt, Action<string>, CancellationToken, Task<(string Text, string? ErrorKey)>> Ask,
    Func<string, bool> Copy, Func<string, Task<bool>> Replace, Func<string, Task<bool>> OpenLink);

/// <summary>
/// What the box beside the pointer shows: who gets the text, the text that was read, the answer as it arrives and what can be done
/// with it. The answer is only shown; copying it, replacing the selection with it and opening a link in it are each an act of the
/// person (ADR 0006). Nothing is logged.
/// </summary>
internal sealed class MarsBoxView : Border
{
    private readonly MarsBox? _box;
    private CancellationTokenSource? _request;
    private (MarsPrompt Prompt, string Answer)? _talk; // the last complete answer: what a follow-up is about
    private bool _complete, _busy;

    internal event Action? CloseRequested;

    internal FrameworkElement Header { get; }
    internal Button CloseButton { get; }
    internal TextBlock Destination { get; } = Line(12);
    internal TextBlock Note { get; } = Line(12);
    internal TextBox SelectedBox { get; } = Field(54);
    internal TextBox AnswerBox { get; } = Field(220);
    internal TextBlock Status { get; } = Line(12);
    internal StackPanel Links { get; } = new();
    internal DockPanel QuestionRow { get; } = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
    internal TextBox QuestionBox { get; } = Field(72);
    internal Button SendButton { get; }
    internal Button CopyButton { get; }
    internal Button ReplaceButton { get; }
    internal Button FollowUpButton { get; }
    internal Button StopButton { get; }

    internal MarsBoxView(MarsBox box) : this(box, box.Title)
    {
    }

    /// <summary>A box that only says why there is nothing to work on.</summary>
    internal static MarsBoxView Message(string text)
    {
        var view = new MarsBoxView(null, "Mars");
        view.Say(text);
        return view;
    }

    private MarsBoxView(MarsBox? box, string title)
    {
        _box = box;
        Padding = new Thickness(14);
        CornerRadius = new CornerRadius(12);

        SendButton = Ui.Pill(UiText.Get("AiSend"), async (_, _) => await AskFollowUpAsync());
        CopyButton = Action("MarsCopy", "marscopy", "IconCopy");
        ReplaceButton = Action("MarsReplace", "marsreplace", "IconSwap");
        FollowUpButton = Action("MarsFollowUp", "marsfollowup", "IconEdit");
        StopButton = Ui.Pill(UiText.Get("MarsStop"), (_, _) => _request?.Cancel());
        foreach (var button in new[] { SendButton, StopButton }) AutomationProperties.SetName(button, ((TextBlock)button.Content).Text);

        var header = Ui.Header(title, () => CloseRequested?.Invoke());
        header.Background = Brushes.Transparent; // the whole row can be dragged
        CloseButton = (Button)((StackPanel)header.Children[0]).Children[^1];
        Header = header;

        Destination.Margin = new Thickness(0, 0, 0, 4);
        Note.Foreground = Ui.Solid("#FFFFB340");
        SelectedBox.SetResourceReference(TextBox.ForegroundProperty, "TextSecondary");
        SelectedBox.Margin = new Thickness(0, 4, 0, 6);
        SelectedBox.FontSize = 12;
        AnswerBox.MinHeight = 24;
        Status.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetName(SelectedBox, UiText.Get("MarsSelected"));
        AutomationProperties.SetName(AnswerBox, UiText.Get("AiAnswer"));
        AutomationProperties.SetName(QuestionBox, UiText.Get("AiQuestion"));
        AutomationProperties.SetLiveSetting(Status, AutomationLiveSetting.Polite);

        QuestionBox.IsReadOnly = false;
        QuestionBox.MaxLength = AskAi.MaxQuestionChars;
        QuestionBox.BorderThickness = new Thickness(0, 0, 0, 1);
        QuestionBox.SetResourceReference(BorderBrushProperty, "TextSecondary");
        QuestionBox.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await AskFollowUpAsync();
        };
        DockPanel.SetDock(SendButton, Dock.Right);
        SendButton.Margin = new Thickness(8, 0, 0, 0);
        QuestionRow.Children.Add(SendButton);
        QuestionRow.Children.Add(QuestionBox);

        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var button in new[] { CopyButton, ReplaceButton, FollowUpButton, StopButton })
        {
            button.Margin = new Thickness(0, 0, 6, 4);
            buttons.Children.Add(button);
        }

        var panel = new StackPanel();
        foreach (var child in new UIElement[] { header, Destination, Note, SelectedBox, AnswerBox, Status, Links, QuestionRow, buttons })
            panel.Children.Add(child);
        Child = panel;

        CopyButton.Click += (_, _) => Copy();
        ReplaceButton.Click += async (_, _) => await ReplaceAsync();
        FollowUpButton.Click += (_, _) => OpenQuestion();

        if (box is null)
        {
            foreach (var part in new FrameworkElement[] { Destination, SelectedBox, AnswerBox, buttons }) part.Visibility = Visibility.Collapsed;
            foreach (var button in new[] { CopyButton, ReplaceButton, FollowUpButton, StopButton }) button.Visibility = Visibility.Collapsed;
        }
        else
        {
            Destination.Text = DestinationOf(box.Settings);
            if (Mars.LeavesPc(box.Settings)) Destination.Foreground = Ui.Solid("#FFFFB340");
            SelectedBox.Text = box.Selected;
            SelectedBox.FlowDirection = DirectionOf(box.Selected);
        }
        var notes = new[] { box?.Private == true ? UiText.Get("AiPrivate") : null, box?.Clipped == true ? UiText.Get("MarsClipped") : null };
        Note.Text = string.Join("\n", notes.OfType<string>());
        Note.Visibility = Note.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Say("");
        Update();
    }

    /// <summary>Who gets the text, and whether it leaves this PC.</summary>
    internal static string DestinationOf(MarsSettings settings) =>
        // The mark keeps the closing bracket with the host: in an Arabic sentence it would turn around.
        UiText.Format(Mars.LeavesPc(settings) ? "MarsGoesTo" : "MarsStaysHere", $"{Mars.Name(settings.Provider)} ({Mars.Address(settings)?.Host ?? "?"})\u200E");

    private static FlowDirection DirectionOf(string text) => AskAi.IsRightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    private static TextBlock Line(double size)
    {
        var line = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap };
        line.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        return line;
    }

    private static TextBox Field(double most)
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
    }

    internal async Task SendAsync(MarsPrompt prompt)
    {
        if (_box is null || _busy) return;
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
        // The older text for a timeout names the 30 seconds of the old window.
        Say(UiText.Get(error switch
        {
            null => "MarsDone",
            "AiTimeout" => "MarsTimeout",
            "AiWrongModel" when _box.Settings.Model.Length == 0 => "MarsNoModel", // none is preset
            _ => error
        }));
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
        ReplaceButton.IsEnabled = any && _complete && _box is { Clipped: false };
        FollowUpButton.IsEnabled = !_busy && _talk is not null;
        SendButton.IsEnabled = !_busy;
        if (_box is not null) StopButton.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Copy() => Say(UiText.Get(_box!.Copy(AnswerBox.Text) ? "MarsCopied" : "MarsCopyFailed"));

    private async Task ReplaceAsync()
    {
        ReplaceButton.IsEnabled = false;
        if (await _box!.Replace(AnswerBox.Text))
        {
            CloseRequested?.Invoke();
            return;
        }
        Say(UiText.Get("MarsReplaceFailed"));
        Update();
    }

    private void OpenQuestion()
    {
        QuestionRow.Visibility = Visibility.Visible;
        // The row has to be laid out before it can take the keyboard.
        QuestionRow.UpdateLayout();
        QuestionBox.Focus();
    }

    internal Task AskFollowUpAsync()
    {
        var question = QuestionBox.Text.Trim();
        return _talk is not { } talk || question.Length == 0 ? Task.CompletedTask : SendAsync(Mars.FollowUp(talk.Prompt, talk.Answer, question));
    }

    /// <summary>Stops a request that is running: the box is going away.</summary>
    internal void Cancel() => _request?.Cancel();

    private void Say(string text)
    {
        var changed = Status.Text != text;
        Status.Text = text;
        Status.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (changed && text.Length > 0) UIElementAutomationPeer.CreatePeerForElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}

/// <summary>
/// The glass box beside the pointer. It grows with the answer, on the side of the pointer that has room for the tallest it gets, and
/// stays until Esc or its close button, so that the program in front can be used meanwhile. It can be dragged by its title.
/// </summary>
internal sealed class MarsBoxWindow : Window
{
    private readonly MarsBoxView _view;
    private readonly Point _pointer;
    private bool _moved;

    /// <param name="pointer">In screen pixels.</param>
    internal MarsBoxWindow(MarsBoxView view, Point pointer)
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
        (_view.AnswerBox.IsVisible ? (FrameworkElement)_view.AnswerBox : _view.CloseButton).Focus();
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
