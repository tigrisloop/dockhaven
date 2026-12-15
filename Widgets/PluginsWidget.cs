using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// The one dock tile for plugins (docs/PLUGIN_SDK.md): its card shows the panel of every plugin the user enabled, as a title, some text and
/// buttons that open a web address or copy a text. Hidden until added from the widget list; a plugin that is not enabled shows nothing.
/// </summary>
public sealed class PluginsWidget : DockWidget
{
    private readonly Button _tile;
    private readonly WidgetPopup _popup;

    public PluginsWidget()
    {
        _tile = Ui.Tile(Ui.Icon("IconApps", 18), (_, _) => Toggle(), 12);
        _tile.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("[Widget_plugins]") { Source = UiText.Current });
        _tile.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new System.Windows.Data.Binding("[Widget_plugins]") { Source = UiText.Current });
        _popup = new WidgetPopup(_tile);
    }

    public override string Id => WidgetIds.Plugins;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();
    public override void Stop() => _popup.Close();

    private void Toggle()
    {
        if (!_popup.IsOpen) Build();
        _popup.Toggle();
    }

    private void Build()
    {
        var root = new StackPanel();
        root.Children.Add(Ui.Header(UiText.Get("Widget_plugins"), () => _popup.Close()));
        var panels = Services.Plugins.EnabledNow().Where(plugin => plugin.Panel is not null).ToArray();
        if (panels.Length == 0)
        {
            var none = Ui.Text(UiText.Get("PluginsNoPanel"), 12, brushKey: "TextSecondary");
            none.TextWrapping = TextWrapping.Wrap;
            root.Children.Add(none);
        }
        foreach (var plugin in panels)
        {
            var panel = plugin.Panel!;
            var section = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            section.Children.Add(Ui.Text(panel.Title, 12.5, FontWeights.SemiBold));
            section.Children.Add(Ui.Text(plugin.Name, 10.5, brushKey: "TextSecondary"));
            foreach (var line in panel.Lines)
            {
                var text = Ui.Text(line, 12);
                text.TextWrapping = TextWrapping.Wrap;
                text.Margin = new Thickness(0, 3, 0, 0);
                section.Children.Add(text);
            }
            var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var item in panel.Actions)
            {
                var action = item.Action;
                var button = Ui.Pill(item.Label, (_, _) => { if (Services.Plugins.Run(action, Ui.ShowHud) && action.Type == PluginAction.OpenUrl) _popup.Close(); });
                button.Margin = new Thickness(0, 0, 6, 6);
                // Where a button goes is never hidden behind its label.
                button.ToolTip = action.Host is { } host ? UiText.Format("PluginOpens", host) : UiText.Get("PluginCopies");
                System.Windows.Automation.AutomationProperties.SetName(button, item.Label + ", " + button.ToolTip);
                buttons.Children.Add(button);
            }
            section.Children.Add(buttons);
            root.Children.Add(section);
        }
        _popup.SetContent(root, 320);
    }
}
