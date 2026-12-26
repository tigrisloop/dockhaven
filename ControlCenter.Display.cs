using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>The Project button: the four display modes of Win+P, with a tick at the current one.</summary>
public sealed partial class ControlCenter
{
    private void OpenDisplayModes(FrameworkElement button)
    {
        var menu = DisplayMenu(DisplayMode.Current(), DisplayMode.Connected(), mode => _ = ChooseDisplayMode(mode));
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Top;
        OpenMenu(menu);
    }

    /// <summary>The menu itself: <paramref name="choose"/> is only called for a mode that is not the current one.</summary>
    internal static ContextMenu DisplayMenu(DisplayMode.Mode? current, int connected, Action<DisplayMode.Mode> choose)
    {
        var menu = new ContextMenu();
        foreach (var mode in Enum.GetValues<DisplayMode.Mode>())
        {
            var item = new MenuItem
            {
                Header = UiText.Get("DisplayMode" + mode),
                IsCheckable = true,
                IsChecked = mode == current,
                IsEnabled = DisplayMode.Available(mode, connected)
            };
            item.Click += (_, _) =>
            {
                if (mode != current) choose(mode);
            };
            menu.Items.Add(item);
        }
        return menu;
    }

    private async Task ChooseDisplayMode(DisplayMode.Mode mode)
    {
        Close(animated: false); // the displays are about to move under the panel
        var outcome = await DisplayMode.Switch(mode, over => GlassDialog.ConfirmWithin(
            UiText.Get("DisplayModeKeepTitle"),
            left => UiText.Get("DisplayModeKeepTitle") + Environment.NewLine + Environment.NewLine + UiText.Format("DisplayModeCountdown", left),
            DisplayMode.KeepSeconds, over, UiText.Get("DisplayModeKeep"), UiText.Get("DisplayModeGoBack")));
        if (outcome == DisplayMode.Outcome.NotChanged) Ui.ShowHud("IconMonitor", UiText.Get("DisplayModeFailed"));
        else if (outcome == DisplayMode.Outcome.BackFailed) Ui.ShowHud("IconMonitor", UiText.Get("DisplayModeBackFailed"));
    }
}
