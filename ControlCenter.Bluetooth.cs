using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;

namespace Dockhaven;

public sealed partial class ControlCenter
{
    private ContextMenu? _bluetoothMenu;

    private async void ShowBluetoothDevices(FrameworkElement anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom, FlowDirection = FlowDirection };
        _bluetoothMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (_bluetoothMenu == menu) _bluetoothMenu = null;
            Dispatcher.InvokeAsync(Refresh);
        };
        var status = DeviceLine(UiText.Get(_radios.BluetoothOn ? "CcBluetoothLoading" : "QcOff"));
        menu.Items.Add(status);
        menu.IsOpen = true;
        if (!_radios.BluetoothOn) return;

        IReadOnlyList<BluetoothBatteries.Peripheral> devices;
        try { devices = await BluetoothBatteries.ReadConnectedAsync(); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write($"Control Center Bluetooth devices: {ex.Message}");
            ((TextBlock)status.Header).Text = UiText.Get("CcBluetoothUnavailable");
            return;
        }
        if (!menu.IsOpen) return;
        if (devices.Count == 0)
        {
            ((TextBlock)status.Header).Text = UiText.Get("CcBluetoothEmpty");
            return;
        }
        menu.Items.Clear();
        foreach (var device in devices)
        {
            var label = device.Percent is int percent ? $"{device.Name}  ·  {UiText.Percent(percent)}" : device.Name;
            menu.Items.Add(DeviceLine(label));
        }

        static MenuItem DeviceLine(string label)
        {
            var text = Ui.Text(label, 13);
            text.TextWrapping = TextWrapping.Wrap;
            text.MaxWidth = 245;
            var item = new MenuItem { Header = text };
            item.SetResourceReference(StyleProperty, "MenuSectionHeading");
            return item;
        }
    }
}
