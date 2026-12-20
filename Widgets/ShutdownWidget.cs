using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

internal sealed class ShutdownWidget : DockWidget
{
    private readonly Button _tile;

    public ShutdownWidget()
    {
        var command = WindowsCommands.All.Single(c => c.Id == SystemCommandId.Shutdown);
        _tile = Ui.Tile(Ui.Icon(command.Icon, 18), (_, _) => WindowsCommands.Run(command), 12);
        _tile.SetBinding(FrameworkElement.ToolTipProperty, new Binding("[SysCmd_Shutdown]") { Source = UiText.Current });
        _tile.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new Binding("[SysCmd_Shutdown]") { Source = UiText.Current });
    }

    public override string Id => WidgetIds.Shutdown;
    public override FrameworkElement View => _tile;
}
