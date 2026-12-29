using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class QuickSearchShelfSettingsTests
{
    [Fact]
    public void TheSwitchAndTheButtonRemoveWhatWasKept() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var folder = Path.Combine(Path.GetTempPath(), "dh-shelfset-" + Guid.NewGuid().ToString("N"));
        try
        {
            var history = new QuickSearchHistory(() => Path.Combine(folder, "history.json"), () => true);
            var switched = new List<bool>();
            var cleared = new List<bool>();
            var panel = new StackPanel();
            var box = SettingsWindow.QuickSearchShelfControls(panel, on: true, history, on => { switched.Add(on); return true; }, cleared.Add);
            Assert.Empty(switched); // showing the switch changes nothing

            history.Add("one");
            panel.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal([true], cleared);
            Assert.Empty(history.Recent());

            history.Add("two");
            box.IsChecked = false;
            Assert.Equal([false], switched);
            Assert.Empty(history.Recent());
            Assert.Equal([true], cleared); // nothing to say when it worked
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSwitchGoesBackWhenItCouldNotBeSaved(bool on) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var folder = Path.Combine(Path.GetTempPath(), "dh-shelfset-" + Guid.NewGuid().ToString("N"));
        try
        {
            var history = new QuickSearchHistory(() => Path.Combine(folder, "history.json"), () => true);
            history.Add("one");
            var switched = new List<bool>();
            var box = SettingsWindow.QuickSearchShelfControls(new StackPanel(), on, history, to => { switched.Add(to); return false; }, _ => { });
            box.IsChecked = !on;
            Assert.Equal(on, box.IsChecked); // the switch shows what is still saved
            Assert.Equal([!on], switched);   // and putting it back saves nothing
            Assert.Equal(["one"], history.Recent()); // still on, or never off: nothing is removed
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    });

    /// <summary>The compact dock has Quick Search and keeps the history too, so its Settings need the switch and the button.</summary>
    [Fact]
    public void TheCompactDocksSettingsHaveTheSwitchAndTheButton() => Sta.Run(() =>
    {
        var window = new Settings(TestApplication.Ensure());
        var controls = Below(window).OfType<ContentControl>().Select(control => control.Content as string).ToList();
        Assert.Contains(UiText.Get("QuickSearchShelfHistory"), controls);
        Assert.Contains(UiText.Get("QuickSearchShelfClear"), controls);
    });

    private static IEnumerable<object> Below(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<object>().SelectMany(child =>
            new[] { child }.Concat(child is DependencyObject deeper ? Below(deeper) : []));
}
