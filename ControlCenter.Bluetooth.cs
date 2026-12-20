using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// The Bluetooth device list of the control center, opened from the Bluetooth row: the devices paired with this PC (connected or
/// not, with the battery level Windows knows), a search for new ones and a click to pair. Nothing is read or scanned while it is closed.
/// </summary>
public sealed partial class ControlCenter
{
    private bool _showBluetooth;
    private bool _readingPaired, _bluetoothReadFailed, _searching, _searchedOnce;
    private IReadOnlyList<BluetoothBatteries.PairedDevice>? _paired;
    private IReadOnlyList<BluetoothBatteries.Nearby> _nearby = [];
    private string? _pairing, _bluetoothMessage;
    private CancellationTokenSource? _bluetoothSearch;

    private void ToggleBluetoothList()
    {
        _showBluetooth = !_showBluetooth;
        _bluetoothMessage = null;
        if (_showBluetooth) _showNetworks = false;
        else StopBluetoothSearch();
        Rebuild(key => key == "bluetooth" ? new Origin("top") : null);
        if (_showBluetooth) _ = ReadPairedAsync();
    }

    private void StopBluetoothSearch()
    {
        _bluetoothSearch?.Cancel();
        _bluetoothSearch = null;
        _searching = false;
    }

    private async Task ReadPairedAsync()
    {
        if (_readingPaired) return;
        _readingPaired = true;
        try
        {
            _paired = await BluetoothBatteries.ReadPairedAsync();
            _bluetoothReadFailed = false;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write($"Control Center Bluetooth devices: {ex.Message}");
            _bluetoothReadFailed = true;
        }
        finally { _readingPaired = false; }
        if (_showBluetooth && IsOpen) Refresh();
    }

    private async Task SearchBluetoothAsync()
    {
        if (_searching) return;
        StopBluetoothSearch();
        var search = _bluetoothSearch = new CancellationTokenSource();
        _searching = true;
        _bluetoothMessage = null;
        Rebuild();
        IReadOnlyList<BluetoothBatteries.Nearby> found = [];
        try { found = await BluetoothBatteries.SearchNearbyAsync(TimeSpan.FromSeconds(8), search.Token); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write($"Control Center Bluetooth search: {ex.Message}");
            _bluetoothMessage = UiText.Get("BtReadFailed");
        }
        if (_bluetoothSearch != search) return; // closed or restarted meanwhile
        _searching = false;
        _searchedOnce = true;
        _nearby = found;
        if (_showBluetooth && IsOpen) Rebuild();
    }

    private async Task PairNearbyAsync(BluetoothBatteries.Nearby device)
    {
        if (_pairing is not null) return;
        _pairing = device.Id;
        _bluetoothMessage = null;
        Rebuild();
        bool paired;
        try { paired = await BluetoothBatteries.PairAsync(device.Id); }
        finally { _pairing = null; }
        if (paired) _nearby = _nearby.Where(item => item.Id != device.Id).ToArray();
        else _bluetoothMessage = UiText.Get("BtPairFailed");
        if (!_showBluetooth || !IsOpen) return;
        Rebuild();
        if (paired) _ = ReadPairedAsync();
    }

    private FrameworkElement BluetoothCard()
    {
        var column = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(4, 0, 0, 4) };
        var reread = Ui.IconButton(Ui.Icon("IconRefresh", 13), (_, _) => _ = ReadPairedAsync(), UiText.Get("WifiRescan"), 26, 24);
        reread.IsEnabled = !_readingPaired;
        DockPanel.SetDock(reread, Dock.Right);
        header.Children.Add(reread);
        header.Children.Add(Ui.Text(UiText.Get("BtPaired"), 12.5, FontWeights.SemiBold));
        column.Children.Add(header);

        if (_bluetoothReadFailed) column.Children.Add(Note(UiText.Get("BtReadFailed"), error: true));
        else if (_paired is null) column.Children.Add(Note(UiText.Get("CcBluetoothLoading")));
        else if (_paired.Count == 0) column.Children.Add(Note(UiText.Get("BtNoPaired")));
        else foreach (var device in _paired.Take(MaxNetworks)) column.Children.Add(PairedRow(device));

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 8, 0, 0) };
        var search = Ui.Pill(UiText.Get(_searching ? "BtSearching" : "BtSearch"), (_, _) => _ = SearchBluetoothAsync());
        search.IsEnabled = !_searching;
        search.Margin = new Thickness(0, 0, 6, 0);
        actions.Children.Add(search);
        actions.Children.Add(Ui.Pill(UiText.Get("BtWindowsSettings"), (_, _) =>
        {
            Close(animated: true);
            Ui.Open("ms-settings:bluetooth");
        }));
        column.Children.Add(actions);

        if (_searching || _searchedOnce)
        {
            var heading = Ui.Text(UiText.Get("BtNearby"), 12.5, FontWeights.SemiBold);
            heading.Margin = new Thickness(4, 12, 0, 4);
            column.Children.Add(heading);
            if (_searching && _nearby.Count == 0) column.Children.Add(Note(UiText.Get("BtSearching")));
            else if (_nearby.Count == 0) column.Children.Add(Note(UiText.Get("BtNoneNearby")));
            else foreach (var device in _nearby) column.Children.Add(NearbyRow(device));
        }
        if (_bluetoothMessage is not null) column.Children.Add(Note(_bluetoothMessage, error: true));
        return Glass(column, new Thickness(10, 8, 10, 10), 16);
    }

    private static FrameworkElement PairedRow(BluetoothBatteries.PairedDevice device)
    {
        var icon = Ui.Icon("IconBluetooth", 14, device.Connected ? On : null, device.Connected ? null : "TextSecondary");
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 10, 0);
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        if (device.Percent is int percent)
        {
            var level = Ui.Text(UiText.Percent(percent), 12, FontWeights.SemiBold);
            level.VerticalAlignment = VerticalAlignment.Center;
            level.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(level, Dock.Right);
            row.Children.Add(level);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = Ui.Text(device.Name, 12.5, device.Connected ? FontWeights.SemiBold : FontWeights.Normal);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(name);
        text.Children.Add(Ui.Text(UiText.Get(device.Connected ? "BtConnected" : "BtNotConnected"), 10.5, brushKey: "TextSecondary"));
        row.Children.Add(text);
        var item = new Border { Child = row, MinHeight = 36, Padding = new Thickness(6, 3, 8, 3), CornerRadius = new CornerRadius(9), Background = Brushes.Transparent };
        System.Windows.Automation.AutomationProperties.SetName(item, device.Percent is int p
            ? $"{device.Name}, {UiText.Get(device.Connected ? "BtConnected" : "BtNotConnected")}, {UiText.Format("BtBattery", UiText.Percent(p))}"
            : $"{device.Name}, {UiText.Get(device.Connected ? "BtConnected" : "BtNotConnected")}");
        return item;
    }

    private FrameworkElement NearbyRow(BluetoothBatteries.Nearby device)
    {
        var busy = _pairing == device.Id;
        var icon = Ui.Icon("IconBluetooth", 14, brushKey: "TextSecondary");
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 10, 0);
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var action = Ui.Text(UiText.Get(busy ? "BtPairing" : "BtPair"), 11.5, FontWeights.SemiBold);
        action.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(action, Dock.Right);
        row.Children.Add(action);
        var name = Ui.Text(device.Name, 12.5);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(name);
        var item = new Border { Child = row, MinHeight = 34, Padding = new Thickness(6, 3, 8, 3), CornerRadius = new CornerRadius(9), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        item.MouseEnter += (_, _) => item.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
        item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
        item.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _ = PairNearbyAsync(device);
        };
        ScreenReader.Press(item, () => $"{UiText.Get("BtPair")} {device.Name}", () => _ = PairNearbyAsync(device));
        return item;
    }
}
