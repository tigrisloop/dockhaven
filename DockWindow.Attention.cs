using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>The compact dock's alert dot and the hop when an app asks for attention, as on the main dock.</summary>
internal sealed partial class DockWindow
{
    /// <summary>The dot in the corner of an icon, hidden until a window of the app asks for attention.</summary>
    internal static Ellipse AlertDot() => new()
    {
        Width = 8, Height = 8, StrokeThickness = 1, Stroke = Panel, Fill = ColorBrush("#FFFF453A"),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed
    };

    private void ShowAlertDots()
    {
        if (_buttons.Count == 0) return; // no icons yet: nothing to mark
        var settings = _app.FeaturePreferences.Current;
        var flagged = settings.NotificationBadgesEnabled ? _app.Tracker.Snapshot.Where(window => window.HasNotification).ToArray() : [];
        foreach (var (pin, button, _) in _buttons)
        {
            if (button.Content is not Grid layer || layer.Children.OfType<Ellipse>().FirstOrDefault() is not { } dot) continue;
            var on = flagged.Any(window => TaskbarFlashWatcher.Owns(pin.Target, window, settings.AppGroups) || SameApp(pin.Target, window.ExecutablePath));
            dot.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetHelpText(button, on ? UiText.Get("AttentionBounceNeedsYou") : "");
        }
    }

    private void AlertSettingsChanged(object? sender, EventArgs e) => ShowAlertDots();

    internal void Attention(TrackedWindow window)
    {
        // A collapsed or hidden dock stays as it is; AnimationPolicy holds Windows' setting, Dockhaven's switch and the battery saver.
        if (!IsVisible || _collapsed || SessionPause.Paused || !AnimationPolicy.Allowed || FullScreenInFront) return;
        var icons = _buttons.Zip(_entries, (item, entry) => (item.App, item.Button, entry.Pinned)).ToArray();
        var found = TaskbarFlashWatcher.IconFor(window, icons.Where(i => i.Pinned).Select(i => i.Button), icons.Where(i => !i.Pinned).Select(i => i.Button),
            button => icons.First(i => i.Button == button).App.Target, _app.FeaturePreferences.Current.AppGroups,
            target => SameApp(target, window.ExecutablePath));
        if (found?.Content is not Grid { Children: [FrameworkElement icon, ..] }) return;
        var hop = new TranslateTransform();
        icon.RenderTransform = hop;
        // The list clips at its padding, so a small dock hops no higher than the room above its icon.
        hop.BeginAnimation(TranslateTransform.YProperty, MainWindow.ClickBounce(Math.Min(12, IconSize * .195)));
    }
}
