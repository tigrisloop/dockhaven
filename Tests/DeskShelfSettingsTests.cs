using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The place of the desktop shelves in Settings: the switch and the "New shelf" button.</summary>
[Collection("UiText")]
public class DeskShelfSettingsTests
{
    private sealed class Page
    {
        internal DeskShelvesSettings Saved;
        internal int Made;
        internal readonly StackPanel Panel = new();
        internal readonly Action Refresh;

        internal Page(DeskShelvesSettings? saved = null)
        {
            Saved = saved ?? new();
            Refresh = SettingsWindow.DeskShelfControls(Panel, () => Saved, change => Saved = change(Saved).Clean(), () => Made++);
        }

        internal T One<T>() where T : DependencyObject => Assert.Single(Walk(Panel).OfType<T>());

        internal void Click() => One<Button>().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        private static IEnumerable<DependencyObject> Walk(DependencyObject node) =>
            LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().SelectMany(Walk).Prepend(node);
    }

    [Fact]
    public void TheSwitchSavesAndTheButtonMakesAShelfOnlyWhileTheyAreOn() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        Assert.NotNull(FeaturePages.ById("DeskShelves")!.Builder);
        var page = new Page();
        var on = page.One<CheckBox>();
        var make = page.One<Button>();
        Assert.False(on.IsChecked);
        Assert.False(make.IsEnabled);
        Assert.Equal(UiText.Get("DeskShelfSwitch"), AutomationProperties.GetName(on));
        Assert.Equal(UiText.Get("DeskShelfNew"), make.Content);

        on.IsChecked = true;
        Assert.True(page.Saved.Enabled);
        Assert.True(make.IsEnabled);
        page.Click();
        Assert.Equal(1, page.Made);

        on.IsChecked = false;
        Assert.False(page.Saved.Enabled);
        Assert.False(make.IsEnabled);

        page.Saved = new() { Enabled = true }; // switched on elsewhere
        page.Refresh();
        Assert.True(on.IsChecked);
        Assert.True(make.IsEnabled);
    });
}
