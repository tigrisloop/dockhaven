using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class IslandWindowTests
{
    private static object? Field(object target, string name) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);

    /// <summary>Alt+F4 would close the island while its switch stays on: it only leaves it, as Esc does.</summary>
    [Theory]
    [InlineData(Key.Escape, Key.None, true)]
    [InlineData(Key.System, Key.F4, true)]
    [InlineData(Key.F4, Key.None, false)]
    [InlineData(Key.System, Key.Tab, false)]
    public void EscAndAltF4LeaveTheKeyboard(Key key, Key systemKey, bool leaves) =>
        Assert.Equal(leaves, IslandWindow.LeavesKeyboard(key, systemKey));

    /// <summary>The dock keys pressed while the keyboard is in the island must lead back to the app used before, not to the island.</summary>
    [Fact]
    public void TheWindowToGiveBackIsTheOneBeforeTheIsland() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var island = new IslandWindow();
        try
        {
            var keys = typeof(IslandWindow).GetMethod("SetKeyboard", BindingFlags.Instance | BindingFlags.NonPublic)!;
            typeof(IslandWindow).GetField("_back", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(island, (nint)42);
            Assert.Equal(0, island.KeyboardBack);
            keys.Invoke(island, [true]);
            Assert.Equal(42, island.KeyboardBack);

            Assert.Equal(42, MainWindow.WindowBeforeKeys(island.KeyboardBack, 7));
            Assert.Equal(7, MainWindow.WindowBeforeKeys(0, 7));
        }
        finally
        {
            island.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    /// <summary>The island is built but not shown. Set DOCKHAVEN_ISLAND_PNG to a file to see it open.</summary>
    [Fact]
    public void EveryButtonHasANameAndTakesTheKeyboardOnlyWhenAsked() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(Models.AppLanguage.English);
        var island = new IslandWindow();
        try
        {
            LiveActivities.Shared.Turn(true);
            var countdown = Countdowns.Get("window", TimeSpan.FromMinutes(5), () => { });
            countdown.Start();
            var buttons = (List<Button>)Field(island, "_buttons")!;
            var volume = (Slider)Field(island, "_volume")!;

            Assert.Equal(5, buttons.Count); // the bell, the player and the player picker
            Assert.All(buttons, b => Assert.NotEqual("", AutomationProperties.GetName(b)));
            Assert.NotEqual("", AutomationProperties.GetName(volume));
            Assert.All(buttons, b => Assert.False(b.Focusable));
            Assert.False(volume.Focusable);

            typeof(IslandWindow).GetMethod("SetKeyboard", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(island, [true]);
            Assert.All(buttons, b => Assert.True(b.Focusable));
            Assert.True(volume.Focusable);

            var cards = (IslandCards)Field(island, "_cards")!;
            cards.Open = true;
            ((StackPanel)Field(island, "_detail")!).Visibility = Visibility.Visible;
            ((TextBlock)Field(island, "_time")!).Text = "12:34";
            ((TextBlock)Field(island, "_now")!).Text = "Nothing playing";
            var content = (FrameworkElement)island.Content;
            for (var pass = 0; pass < 2; pass++)
            {
                content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                content.Arrange(new Rect(content.DesiredSize));
                content.UpdateLayout();
                cards.Tick();
            }
            if (Environment.GetEnvironmentVariable("DOCKHAVEN_ISLAND_PNG") is not { Length: > 0 } path) return;
            var bitmap = new RenderTargetBitmap((int)content.DesiredSize.Width * 2, (int)content.DesiredSize.Height * 2, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(content);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(path);
            encoder.Save(file);
        }
        finally
        {
            foreach (var countdown in Countdowns.All) countdown.Reset();
            island.Close();
            LiveActivities.Shared.Turn(false);
            UiText.Current.SetLanguage(Models.AppLanguage.English);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });
}
