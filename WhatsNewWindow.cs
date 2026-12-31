using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>The frame What's new and the tour share: the glass of Settings, small screens, and Esc or one click to close.</summary>
internal abstract class WelcomeWindow : Window
{
    protected WelcomeWindow(string title)
    {
        Title = title;
        Width = Math.Min(540, SystemParameters.WorkArea.Width);
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height;
        ResizeMode = ResizeMode.CanMinimize;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        GlassDialog.Dress(this);
        AutomationProperties.SetName(this, title);
    }

    /// <summary>The body scrolls on a small screen; the buttons below it stay.</summary>
    protected void Frame(UIElement body, UIElement buttons)
    {
        var panel = new DockPanel { Margin = new(26, 22, 26, 20) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = panel;
    }

    protected static TextBlock Line(string text, double size = 15, double below = 14) =>
        new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, below) };

    protected static TextBlock Heading(string text, double size = 22)
    {
        var heading = Line(text, size, 10);
        heading.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        return heading;
    }

    protected Button Command(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new(16, 6, 16, 6), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, text);
        if (TryFindResource("SettingsButton") is Style style) button.Style = style;
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>IsCancel: Esc presses it.</summary>
    protected Button CloseButton()
    {
        var close = Command(UiText.Get("Close"), Close);
        close.IsCancel = true;
        return close;
    }
}

/// <summary>What's new after an update: a few highlights, each with its place in Settings, and a link to the full list.</summary>
internal sealed class WhatsNewWindow : WelcomeWindow
{
    /// <summary>At most six, written from the release's CHANGELOG. Change <see cref="WhatsNew.Highlights"/> with them.</summary>
    internal static readonly (string Key, string Place)[] Highlights =
    [
        ("WhatsNew_Search", "FileSearch"), ("WhatsNew_Windows", "Tiling"), ("WhatsNew_Capture", "Capture"),
        ("WhatsNew_Mars", "Mars"), ("WhatsNew_Automate", "Automations"), ("WhatsNew_Removed", "Hotkeys")
    ];

    internal WhatsNewWindow(Action<string> show) : base(UiText.Format("WhatsNew_Title", WhatsNew.Highlights.ToString(3)))
    {
        var body = new StackPanel();
        body.Children.Add(Heading(Title));
        body.Children.Add(Line(UiText.Get("WhatsNew_Intro"), 13, 18));
        foreach (var (key, place) in Highlights)
        {
            var text = UiText.Get(key);
            var open = Command(UiText.Get("WhatsNew_Show"), () => show(place));
            open.Tag = place;
            open.Margin = new(14, 0, 0, 0);
            // Six buttons read the same on screen; a screen reader also hears where each one goes.
            AutomationProperties.SetName(open, $"{UiText.Get("WhatsNew_Show")}: {FeaturePages.ById(place)?.Title}");
            AutomationProperties.SetHelpText(open, text);
            var line = Line(text, 14, 0);
            line.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(open, Dock.Right);
            body.Children.Add(new DockPanel { Margin = new(0, 0, 0, 16), Children = { open, line } });
        }

        var close = CloseButton();
        DockPanel.SetDock(close, Dock.Right);
        var buttons = new DockPanel { Margin = new(0, 14, 0, 0), LastChildFill = false, Children = { close } };
        if (ReleaseUpdate.IsRepository(ReleaseUpdate.Repository))
        {
            var url = $"https://github.com/{ReleaseUpdate.Repository}/releases";
            buttons.Children.Insert(0, Command(UiText.Get("WhatsNew_FullList"), () => { if (ShortcutPolicy.Allowed(url)) Widgets.Ui.Open(url); }));
        }
        Frame(body, buttons);
        Loaded += (_, _) => close.Focus();
    }
}
