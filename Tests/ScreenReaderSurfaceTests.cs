using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>
/// The other half of <see cref="ScreenReaderAuditTests"/>: every feature's place in Settings. Built, never
/// shown. Each control that takes the keyboard needs a name, and two controls of one place must not share it.
/// </summary>
[Collection("UiText")]
public class ScreenReaderSurfaceTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void EverySettingsControlHasAName() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var folder = Directory.CreateTempSubdirectory("dockhaven-a11y-");
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(AppLanguage.English);
        try
        {
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder.FullName, "settings.json")));
            var panels = new Dictionary<string, StackPanel>();
            var failed = new List<string>();
            foreach (var page in FeaturePages.All.Where(page => page.Builder is not null))
            {
                // Not constructed: the real window reads this PC (start-up, wallpapers) and needs the program's own resources.
                var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
                typeof(SettingsWindow).GetField("_preferences", Hidden)!.SetValue(window, preferences);
                typeof(SettingsWindow).GetField("_featureRefreshes", Hidden)!.SetValue(window, new List<Action>());
                // The other fields' starting values, and "no" to every question about this PC.
                typeof(SettingsWindow).GetField("_shortcutGuideOn", Hidden)!.SetValue(window, (Func<bool>)(() => true));
                typeof(SettingsWindow).GetField("_peekHoldsSpace", Hidden)!.SetValue(window, (Func<bool>)(() => true));
                var panel = panels[page.Id] = new StackPanel { Name = "Feature" + page.Id };
                try
                {
                    // Window rules reads the running program; its list is built with one rule and one open app instead.
                    if (page.Id == "WindowRules")
                        SettingsWindow.WindowRulesControls(panel,
                            () => new Dictionary<string, AppWindowRule> { [@"C:\a\one.exe"] = new(), [@"C:\a\two.exe"] = new() },
                            (_, _) => { }, () => [(@"C:\a\three.exe", "three")], _ => null, _ => null);
                    else page.Builder!.Invoke(window, [panel]);
                }
                catch (TargetInvocationException ex) { failed.Add($"{page.Id}: {ex.InnerException}"); }
            }
            Assert.True(failed.Count == 0, string.Join("\n", failed));

            var order = panels.Values.SelectMany(OutOfOrder).ToList();
            Assert.True(order.Count == 0, "Tab goes against the eye:\n" + string.Join("\n", order));
            Assert.True(panels.Values.Sum(panel => Controls(panel).Count()) > 80, "audit found too few controls");
            var unnamed = panels.Values.SelectMany(panel => Unnamed(panel)).ToList();
            Assert.True(unnamed.Count == 0, "no name:\n" + string.Join("\n", unnamed));
            var shared = panels.SelectMany(place => Controls(place.Value)
                    .GroupBy(Name).Where(same => same.Key.Length > 0 && same.Count() > 1)
                    .Select(same => $"{place.Key}: {same.Count()} x '{same.Key}'"))
                .ToList();
            Assert.True(shared.Count == 0, "same name:\n" + string.Join("\n", shared));
        }
        finally
        {
            UiText.Current.SetLanguage(language);
            folder.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    [Fact]
    public void TheOtherNewSurfacesHaveNamesAndATabOrder() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(AppLanguage.English);
        try
        {
            var settings = new MarsSettings("openai", Model: "m");
            var box = new MarsBoxView(new MarsBox(settings, "Explain", "words", false, false,
                (_, _, _) => Task.FromResult<(string, string?)>(("", null)), _ => true, (_, _) => Task.FromResult(true),
                _ => Task.FromResult(true), "Translate it.", (_, _) => Task.FromResult<string?>(null),
                (_, _, _) => Task.FromResult<(string, string?)>(("", null))));
            box.QuestionRow.Visibility = Visibility.Visible;
            var chat = new MarsChatView(settings, (_, _, _) => Task.FromResult<(string, string?)>(("", null)),
                (_, _, _) => Task.FromResult<(string, string?)>(("", null)));
            var (countdown, _) = GlassDialog.BuildCountdown("Keep?", left => "Back in " + left, 15, () => false, "Keep", "Go back");
            var views = new Dictionary<string, DependencyObject>
            {
                ["Mars box"] = box,
                ["Mars chat"] = chat,
                ["Quick Note tile"] = QuickNoteCorner.Tile(Corner.TopLeft, animate: false, () => { }),
                ["Project menu"] = ControlCenter.DisplayMenu(DisplayMode.Mode.Extend, 2, _ => { }),
                ["Keep the display mode"] = (DependencyObject)countdown.Content,
                // Two files and a caller's button, so that every button of the window is there.
                ["File preview"] = new Files.FilePreviewWindow(null, [@"C:\a\one.txt", @"C:\a\two.txt"], actions: [("Open", () => { })]),
                ["Mars ring"] = new MarsRingView(MarsActions.All(settings, AppLanguage.English), "Stays on this PC", null)
            };
            var preview = (Files.FilePreviewWindow)views["File preview"];
            var layout = Assert.IsType<Grid>(preview.Content); // a dock panel puts the buttons under the preview before it
            Assert.Equal(1, Grid.GetRow(preview.Body));
            Assert.Equal([0, 1, 2], layout.Children.Cast<UIElement>().Select(Grid.GetRow));
            var unnamed = views.SelectMany(view => Unnamed(view.Value, shownOnly: true).Select(found => view.Key + ": " + found)).ToList();
            Assert.True(unnamed.Count == 0, "no name:\n" + string.Join("\n", unnamed));
            var order = views.SelectMany(view => OutOfOrder(view.Value).Select(found => view.Key + ": " + found)).ToList();
            Assert.True(order.Count == 0, "Tab goes against the eye:\n" + string.Join("\n", order));
        }
        finally
        {
            UiText.Current.SetLanguage(language);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    /// <summary>
    /// Tab follows the order in which children were added. In a grid that has to be row by row, column by column. A dock panel shows its right side the other way round, and its last
    /// child, which fills the middle, stands before all of the right side.
    /// </summary>
    private static IEnumerable<string> OutOfOrder(DependencyObject root)
    {
        foreach (var grid in ScreenReader.Walk(root).OfType<Grid>())
        {
            var children = grid.Children.Cast<UIElement>().ToList();
            string Names(IEnumerable<UIElement> list) => string.Join(" > ", list.SelectMany(Controls).Select(Name));
            var (read, shown) = (Names(children), Names(children.OrderBy(Grid.GetRow).ThenBy(Grid.GetColumn)));
            if (read != shown) yield return $"read '{read}', shown '{shown}'";
        }
        foreach (var panel in ScreenReader.Walk(root).OfType<DockPanel>())
        {
            var children = panel.Children.Cast<UIElement>().ToList();
            if (children.Any(child => DockPanel.GetDock(child) is Dock.Top or Dock.Bottom && child != children[^1])) continue;
            var seen = children.Select((child, at) => (child, at))
                .OrderBy(c => panel.LastChildFill && c.at == children.Count - 1 ? 1 : DockPanel.GetDock(c.child) == Dock.Right ? 2 : 0)
                .ThenBy(c => DockPanel.GetDock(c.child) == Dock.Right ? -c.at : c.at)
                .Select(c => c.child);
            string Names(IEnumerable<UIElement> list) => string.Join(" > ", list.SelectMany(Controls).Select(Name));
            var (read, shown) = (Names(children), Names(seen));
            if (read != shown) yield return $"read '{read}', shown '{shown}'";
        }
    }

    private static IEnumerable<FrameworkElement> Controls(DependencyObject root) =>
        ScreenReader.Walk(root).OfType<FrameworkElement>()
            .Where(element => ScreenReader.Classify(element) != ScreenReader.Kind.None && element.TemplatedParent is null
                && element is not (ComboBoxItem or TabControl));

    private static string Name(FrameworkElement element)
    {
        var name = AutomationProperties.GetName(element);
        if (name.Length == 0 && AutomationProperties.GetLabeledBy(element) is TextBlock label) name = label.Text;
        return name.Length > 0 ? name : ScreenReader.PeerName(element);
    }

    // shownOnly: the preview's Play button is named when it appears.
    private static List<string> Unnamed(DependencyObject root, bool shownOnly = false) =>
        Controls(root).Where(element => (!shownOnly || element.Visibility != Visibility.Collapsed) && string.IsNullOrWhiteSpace(Name(element)))
            .Select(element => $"{element.GetType().Name} {element.Name} in {Place(element)}").ToList();

    private static string Place(FrameworkElement element)
    {
        for (DependencyObject? node = element; node is not null; node = LogicalTreeHelper.GetParent(node))
            if (node is FrameworkElement { Name.Length: > 0 } named && !ReferenceEquals(named, element)) return named.Name;
        return "?";
    }
}
