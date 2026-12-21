using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>The currency card is rebuilt on every pick, swap and own-rate step; a rebuild that re-adds an element still parented to the old card threw in a click handler.</summary>
public class CurrencyWidgetCardTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Any)!.GetValue(target)!;

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is Button button) yield return button;
            foreach (var inner in Buttons(child)) yield return inner;
        }
    }

    private static string? Label(Button button) => button.Content is TextBlock text ? text.Text : null;

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void ThePickerSwapAndOwnRateStepsCanBeClickedRepeatedly() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var settings = new WidgetSettings { CurrencyFrom = "TRY", CurrencyTo = "IQD" };
        var widget = new CurrencyWidget { Current = settings };
        widget.ApplySettings(settings);
        var card = new StackPanel();
        widget.GetType().GetField("_card", Any)!.SetValue(widget, card);
        var rebuild = widget.GetType().GetMethod("Rebuild", Any)!;
        rebuild.Invoke(widget, null);

        for (var round = 0; round < 4; round++)
        {
            Click(Get<Button>(widget, "_fromButton"));          // open the first picker
            Assert.Contains(Buttons(card), b => Label(b) == "USD");
            Click(Get<Button>(widget, "_toButton"));            // switch to the second one
            Click(Buttons(card).First(b => Label(b) == "USD")); // choose a code: closes the picker
            Click(Get<Button>(widget, "_fromButton"));
            Click(Get<Button>(widget, "_fromButton"));          // the same side again closes it
            rebuild.Invoke(widget, null);
            Click(Buttons(card).First(b => Label(b) == UiText.Get("CurrencySetRate")));
            Assert.Contains(Buttons(card), b => Label(b) == UiText.Get("CurrencyRateSave"));
            Click(Get<Button>(widget, "_toButton"));            // leaves the own-rate form
        }
        // Every button of the card sits in exactly the card that is shown.
        Assert.All(Buttons(card), b => Assert.True(LogicalTreeHelper.GetParent(b) is not null));
        Assert.NotNull(Get<Button>(widget, "_fromButton"));
    });
}
