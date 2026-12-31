using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: What's new and the tour can be opened again, on About and in their place on General.</summary>
public partial class SettingsWindow
{
    private void BuildWhatsNewPanel(StackPanel panel) => panel.Children.Add(WelcomeButtons());

    internal static WrapPanel WelcomeButtons()
    {
        var buttons = new WrapPanel { Margin = new(0, 8, 0, 0) };
        foreach (var (key, page) in new[] { ("WhatsNew_Open", WhatsNew.Page.News), ("WhatsNew_Tour", WhatsNew.Page.Tour) })
        {
            var button = new Button { Content = UiText.Get(key), Padding = new(12, 5, 12, 5), Margin = new(0, 0, 8, 8) };
            AutomationProperties.SetName(button, UiText.Get(key));
            button.Click += (_, _) => ((App)Application.Current).ShowWhatsNew(page);
            buttons.Children.Add(button);
        }
        return buttons;
    }
}
