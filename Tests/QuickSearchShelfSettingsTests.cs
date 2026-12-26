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
            var box = SettingsWindow.QuickSearchShelfControls(panel, on: true, history, switched.Add, cleared.Add);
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
}
