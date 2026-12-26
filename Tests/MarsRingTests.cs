using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>The ring of Mars, built and laid out off screen.</summary>
[Collection("UiText")]
public sealed class MarsRingTests
{
    private static MarsRingView Ring(int own = 0, string? note = null)
    {
        TestApplication.Ensure();
        var custom = Enumerable.Range(1, own).Select(i => new MarsCustomAction("Own " + i, "Do " + i)).ToList();
        var view = new MarsRingView(MarsActions.All(new MarsSettings("ollama", Custom: custom), AppLanguage.English), "Stays on this PC: Ollama", note);
        view.Measure(new Size(MarsRingView.Wide, MarsRingView.Tall));
        view.Arrange(new Rect(0, 0, MarsRingView.Wide, MarsRingView.Tall));
        view.UpdateLayout();
        return view;
    }

    [Fact]
    public void EveryActionHasANameForAScreenReaderAndTheDestinationWithIt() => Sta.Run(() =>
    {
        var ring = Ring(own: 1);

        Assert.Equal(9, ring.Items.Count);
        Assert.Equal(UiText.Get("MarsAction_translate"), AutomationProperties.GetName(ring.Items[0]));
        Assert.Equal("Own 1", AutomationProperties.GetName(ring.Items[8]));
        Assert.All(ring.Items, item => Assert.Equal("Stays on this PC: Ollama", AutomationProperties.GetHelpText(item)));
        Assert.Equal("1", AutomationProperties.GetAcceleratorKey(ring.Items[0]));
        Assert.Equal("Stays on this PC: Ollama", ring.Caption.Text);
    });

    [Fact]
    public void TwelveActionsDoNotOverlapAndStayInside() => Sta.Run(() =>
    {
        var ring = Ring(own: 4, note: "private");
        var boxes = ring.Items.Select(item => item.TransformToAncestor(ring).TransformBounds(new Rect(item.RenderSize))).ToList();

        Assert.Equal(12, boxes.Count);
        foreach (var box in boxes) Assert.True(box.X >= 0 && box.Y >= 0 && box.Right <= MarsRingView.Wide && box.Bottom <= MarsRingView.Tall, box.ToString());
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
            {
                var (a, b) = (boxes[i], boxes[j]);
                var apart = (new Point(a.X + a.Width / 2, a.Y + a.Height / 2) - new Point(b.X + b.Width / 2, b.Y + b.Height / 2)).Length;
                Assert.True(apart >= a.Width, $"{i} and {j} are {apart:0} apart");
            }
        Assert.Contains("private", ring.Caption.Text);
    });

    [Theory]
    [InlineData(Key.Right, false, 1)]
    [InlineData(Key.Down, false, 1)]
    [InlineData(Key.Left, false, 7)]
    [InlineData(Key.Up, false, 7)]
    [InlineData(Key.Left, true, 1)]   // mirrored: the next action is on the left
    [InlineData(Key.Right, true, 7)]
    [InlineData(Key.End, false, 7)]
    public void TheArrowsGoRoundTheRing(Key key, bool rightToLeft, int expected) => Sta.Run(() =>
    {
        var ring = Ring();

        Assert.True(ring.Press(key, rightToLeft));

        Assert.Equal(expected, ring.Current);
        Assert.Equal(UiText.Get("MarsAction_" + MarsActions.All(new MarsSettings("ollama"), AppLanguage.English)[expected].Id), ring.Centre.Text);
    });

    [Fact]
    public void ANumberOrAClickPicksAndNothingElseDoes() => Sta.Run(() =>
    {
        var ring = Ring();
        var picked = new List<string>();
        ring.Picked += action => picked.Add(action.Id);

        ring.Press(Key.Right, false);
        Assert.False(ring.Press(Key.A, false));
        Assert.False(ring.Press(Key.D9, false)); // there is no ninth
        Assert.Empty(picked);

        Assert.True(ring.Press(Key.D2, false));
        Assert.True(ring.Press(Key.NumPad3, false));
        ring.Items[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        Assert.Equal(["explain", "examples", "translate"], picked);
    });

    /// <summary>The shortcut's own key, held a moment too long, repeats into the ring: it must not pick, so nothing is sent.</summary>
    [Theory]
    [InlineData(Key.Space)] // Ctrl+Alt+Space: a button would be pressed
    [InlineData(Key.D1)]    // a recorded shortcut that ends in a digit
    [InlineData(Key.Enter)]
    public void AKeyThatWasDownWhenTheRingOpenedDoesNothingUntilItIsUp(Key held) => Sta.Run(() =>
    {
        var ring = Ring();
        var picked = new List<string>();
        ring.Picked += action => picked.Add(action.Id);
        var window = new MarsRingWindow(ring, new Point(0, 0), key => key == KeyInterop.VirtualKeyFromKey(held));
        using var keys = new KeySource();

        Assert.True(keys.Down(ring.Items[0], held)); // handled: no button ever sees it
        Assert.True(keys.Down(ring.Items[0], held));
        Assert.Empty(picked);

        keys.Up(ring.Items[0], held);
        Assert.True(keys.Down(ring.Items[0], Key.D2)); // another key works as ever
        Assert.Equal(["explain"], picked);
        Assert.Equal(held == Key.D1, keys.Down(ring.Items[0], held)); // and so does this one now: the ring takes digits, a button the rest
        Assert.Equal(held == Key.D1 ? 2 : 1, picked.Count);
        window.Close();
    });
}
