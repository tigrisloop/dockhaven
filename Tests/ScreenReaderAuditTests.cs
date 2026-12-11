using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>Builds every dock widget without a window and checks that each button, box and clickable tile has a screen-reader name.</summary>
public class ScreenReaderAuditTests
{
    [Fact]
    public void EveryInteractiveControlHasAName()
    {
        var unnamed = new List<string>();
        var generic = new List<string>();
        var checkedCount = 0;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App();
                app.InitializeComponent();
                foreach (var d in new[] { "Design/Palettes/Dark.xaml", "Design/SettingsControls.xaml" })
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/Dockhaven;component/{d}") });
                var bar = new WidgetBar();
                var widgets = (Dictionary<string, DockWidget>)typeof(WidgetBar).GetField("_widgets", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(bar)!;
                foreach (var (id, widget) in widgets)
                {
                    var roots = new List<DependencyObject> { widget.View };
                    foreach (var field in widget.GetType().GetFields(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public))
                        if (field.GetValue(widget) is WidgetPopup popup && typeof(WidgetPopup).GetField("_content", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(popup) is DependencyObject content)
                            roots.Add(content);
                    var name = WidgetBar.WidgetName(id);
                    foreach (var root in roots)
                    {
                        ScreenReader.Apply(root, name);
                        foreach (var node in ScreenReader.Walk(root).OfType<FrameworkElement>())
                        {
                            var kind = ScreenReader.Classify(node);
                            if (kind == ScreenReader.Kind.None) continue;
                            checkedCount++;
                            var label = AutomationProperties.GetName(node);
                            if (string.IsNullOrWhiteSpace(label)) label = ScreenReader.PeerName(node);
                            if (string.IsNullOrWhiteSpace(label)) unnamed.Add($"{id}: {node.GetType().Name}");
                            else if (kind == ScreenReader.Kind.Tile && !node.Focusable) unnamed.Add($"{id}: {node.GetType().Name} '{label}' is not reachable with Tab");
                            else if (label == name) generic.Add($"{id}: {node.GetType().Name} -> '{label}'");
                        }
                    }
                }
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
        // A control that only got its tile's name ("Clock" for a button inside the clock) is allowed for the tile itself, not for a second control in it.
        var duplicates = generic.GroupBy(g => g.Split(':')[0]).Where(g => g.Count() > 1).Select(g => string.Join("; ", g)).ToList();
        Assert.Empty(duplicates);
        Assert.True(checkedCount > 50, "audit found too few controls: " + checkedCount);
        Assert.Empty(unnamed);
    }
}
