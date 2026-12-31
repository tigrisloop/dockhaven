using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>The short tour for a new user: it says where things are and can open Settings there. It switches nothing on.</summary>
internal sealed class TourWindow : WelcomeWindow
{
    internal static (string Title, string Text, string? Place)[] Steps =>
    [
        (UiText.Get("WhatsNew_DockTitle"), UiText.Get("WhatsNew_DockText"), null),
        (UiText.Get("WhatsNew_SearchTitle"), UiText.Get("WhatsNew_SearchText"), null),
        (UiText.Get("WhatsNew_KeysTitle"), UiText.Get("WhatsNew_KeysText"), "Hotkeys"),
        (UiText.Get("WhatsNew_MoreTitle"), UiText.Get("WhatsNew_MoreText"), "Tiling")
    ];

    private readonly TextBlock _count = Line("", 13, 6);
    private readonly TextBlock _title = Heading("");
    private readonly TextBlock _text = Line("");
    private readonly Button _place;
    private int _step;

    internal Button Back { get; }
    internal Button Next { get; }
    internal string Shown => _title.Text;

    internal TourWindow(Action<string> show) : base(UiText.Get("WhatsNew_TourTitle"))
    {
        _place = Command(UiText.Get("WhatsNew_Show"), () => { if (Steps[_step].Place is { } place) show(place); });
        _place.HorizontalAlignment = HorizontalAlignment.Left;
        // As tall as the longest step needs, so the buttons do not jump between steps.
        var body = new StackPanel { MinHeight = 190, Children = { _count, _title, _text, _place } };

        Back = Command(UiText.Get("FolderBack"), () => Go(_step - 1));
        Back.Margin = new(0, 0, 8, 0);
        Next = Command("", () => { if (_step == Steps.Length - 1) Close(); else Go(_step + 1); });
        Next.IsDefault = true;
        var steps = new StackPanel { Orientation = Orientation.Horizontal, Children = { Back, Next } };
        DockPanel.SetDock(steps, Dock.Right);
        Frame(body, new DockPanel { Margin = new(0, 14, 0, 0), LastChildFill = false, Children = { steps, CloseButton() } });
        Go(0);
        Loaded += (_, _) => Next.Focus();
    }

    private void Go(int step)
    {
        var steps = Steps;
        var changed = step != _step;
        _step = Math.Clamp(step, 0, steps.Length - 1);
        var (title, text, place) = steps[_step];
        var count = UiText.Format("WhatsNew_Step", _step + 1, steps.Length);
        _count.Text = count;
        _title.Text = title;
        _place.Visibility = place is null ? Visibility.Collapsed : Visibility.Visible;
        _place.Tag = place;
        if (place is not null)
            AutomationProperties.SetName(_place, $"{UiText.Get("WhatsNew_Show")}: {FeaturePages.ById(place)?.Title}");
        if (Back.IsKeyboardFocused && _step == 0) Next.Focus(); // a hidden button must not keep the keyboard
        Back.Visibility = _step == 0 ? Visibility.Hidden : Visibility.Visible;
        var next = UiText.Get(_step == steps.Length - 1 ? "EditDone" : "DeskNext");
        Next.Content = next;
        AutomationProperties.SetName(Next, next);
        AutomationProperties.SetName(_text, $"{count}. {title}. {text}");
        AutomationProperties.SetHelpText(Next, $"{count}. {title}. {text}"); // the window opens with the keyboard on Next
        if (changed) ScreenReader.Announce(_text, text); // Narrator stays on the button and reads the new step
        else _text.Text = text;
    }
}
