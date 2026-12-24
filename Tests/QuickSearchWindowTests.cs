using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dockhaven.Services;
using Dockhaven.Widgets;
using static Dockhaven.Tests.QuickSearchHarness;

namespace Dockhaven.Tests;

/// <summary>Typing never waits for a source, and a key pressed before the answer is in acts on that answer, not on the old one.</summary>
[Collection("UiText")]
public class QuickSearchWindowTests
{
    [Fact]
    public void EnterBeforeTheAnswerOpensTheAnswerToWhatIsTyped() => Run(window =>
    {
        using var gate = new ManualResetEventSlim(true);
        var opened = Fake(window, query => { Assert.True(gate.Wait(5000)); return [query + ".txt"]; });
        Box(window).Text = "one";
        Pump(() => Titles(window).SequenceEqual(["one.txt"]));

        gate.Reset();
        Box(window).Text = "two";
        Press(window, Key.Enter);            // the old row is still on screen
        Pump(() => true);
        Assert.Empty(opened);

        gate.Set();
        Pump(() => opened.Count > 0);
        Assert.Equal([@"C:\qzx-test\two.txt"], opened);
    });

    [Fact]
    public void MoreTypingDropsAHeldKey() => Run(window =>
    {
        using var gate = new ManualResetEventSlim();
        var opened = Fake(window, query => { Assert.True(gate.Wait(5000)); return [query + ".txt"]; });
        Box(window).Text = "one";
        Press(window, Key.Enter);
        Box(window).Text = "two";

        gate.Set();
        Pump(() => Titles(window).SequenceEqual(["two.txt"]));
        Assert.Empty(opened);
    });

    [Fact]
    public void ArrowsPressedBeforeTheAnswerMoveInIt() => Run(window =>
    {
        var opened = Fake(window, _ => ["a.txt", "b.txt", "c.txt"]);
        Box(window).Text = "x";
        Press(window, Key.Down);
        Press(window, Key.Down);
        Press(window, Key.Enter);

        Pump(() => opened.Count > 0);
        Assert.Equal([@"C:\qzx-test\c.txt"], opened);
    });

    [Fact]
    public void EnterOnAScriptOpensItsFolder() => Run(window =>
    {
        var opened = Fake(window, _ => ["run.bat"]);
        Box(window).Text = "run";
        Press(window, Key.Enter);

        Pump(() => opened.Count > 0);
        Assert.Equal([@"C:\qzx-test\"], opened);
    });

    [Fact]
    public void RowsOutOfSightAreNotBuilt() => Run(window =>
    {
        Fake(window, _ => [.. Enumerable.Range(0, 7).Select(i => i + ".txt")]);
        var list = Field<ItemsControl>(window, "_list");
        list.MaxHeight = 120;                 // room for two or three rows
        Box(window).Text = "x";
        Pump(() => Titles(window).Count == 7);
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(1920, 1080));
        content.Arrange(new Rect(0, 0, 1920, 1080));
        content.UpdateLayout();

        var built = Descendants(list).OfType<Border>().Count(b => System.Windows.Automation.AutomationProperties.GetName(b).Length > 0);
        Assert.InRange(built, 1, 5);
    });

    /// <summary>Replaces the window's sources by one that gives these file names, and records what a row opens.</summary>
    private static List<string> Fake(QuickSearchWindow window, Func<string, string[]> names)
    {
        var opened = new List<string>();
        // Opening a row dismisses the window with a fade whose easing belongs to another test's thread: count it as closing already.
        typeof(OverlayWindow).GetField("_dismissing", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, true);
        Set(window, "_engine", new QuickSearchEngine(new Source(names)));
        Set(window, "_launch", (Action<string>)opened.Add);
        return opened;
    }

    private static List<string> Titles(QuickSearchWindow window) =>
        [.. Field<ItemsControl>(window, "_list").Items.Cast<object>().Select(row => (string)row.GetType().GetProperty("Title")!.GetValue(row)!)];

    private static void Press(QuickSearchWindow window, Key key) =>
        typeof(QuickSearchWindow).GetMethod("Press", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [key]);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Descendants(child)) yield return deeper;
        }
    }

    private sealed class Source(Func<string, string[]> names) : IQuickSource
    {
        public IReadOnlyList<QuickResult>? Find(string query, CancellationToken cancel) =>
            [.. names(query).Select(name => new FileResult(new SearchWidget.Entry(name, @"C:\qzx-test\" + name, false)))];
    }
}
