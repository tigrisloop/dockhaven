using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Xunit;

namespace Dockhaven.Tests;

public class StandbyFaceTests
{
    private static T Part<T>(object owner, string name) => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    [Fact]
    public void ACardWithNothingToSayIsNotThere() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var face = new StandbyFace(() => { }, () => { }, () => { });
        Assert.DoesNotContain(Shown(), card => card);

        face.ShowSong("Hello (Live)", "Adele", null, playing: true);
        Assert.Equal([false, false, true], Shown());
        face.ShowSong("", "", null, playing: false);
        face.ShowPrayer(("Dhuhr", new TimeSpan(11, 50, 0), new TimeSpan(1, 15, 0)));
        Assert.Equal([false, true, false], Shown());
        face.ShowPrayer(null);
        Assert.DoesNotContain(Shown(), card => card);

        bool[] Shown() => [.. Part<StackPanel>(face, "_cards").Children.OfType<UIElement>().Select(card => card.Visibility == Visibility.Visible)];
    });

    /// <summary>The window is never shown here: the events are sent to it.</summary>
    [Fact]
    public void AClickOrTheWheelClosesAndAPlayerButtonDoesNot() => Sta.Run(() =>
    {
        var app = TestApplication.Ensure();
        foreach (var wheel in new[] { false, true })
        {
            var window = (StandbyWindow)Activator.CreateInstance(typeof(StandbyWindow), BindingFlags.Instance | BindingFlags.NonPublic, null, [app], null)!;
            var face = Part<StandbyFace>(window, "_face");
            var button = Part<StackPanel>(face, "_controls").Children[1];
            Send(button, UIElement.PreviewMouseDownEvent);
            Send(button, UIElement.PreviewMouseUpEvent);
            Assert.False(Closed());
            // A release alone is the end of the click that opened it.
            Send(face, UIElement.PreviewMouseUpEvent);
            Assert.False(Closed());

            if (wheel) face.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            else
            {
                Send(face, UIElement.PreviewMouseDownEvent);
                Assert.False(Closed()); // not on the press: the release would land on the window behind
                Send(face, UIElement.PreviewMouseUpEvent);
            }
            Assert.True(Closed());
            Send(face, UIElement.PreviewMouseDownEvent); // a second click while it goes away does nothing
            Send(face, UIElement.PreviewMouseUpEvent);

            bool Closed() => Part<bool>(window, "_closed");
        }

        static void Send(UIElement to, RoutedEvent what) => to.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = what });
    });
}
