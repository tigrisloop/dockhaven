using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.DesktopWidgets;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>Builds every dock widget without a window and checks that each button, box and clickable tile has a screen-reader name.</summary>
[Collection("UiText")] // widgets subscribe to the process-wide UiText; keep this from overlapping the language tests
public class ScreenReaderAuditTests
{
    /// <summary>
    /// Widgets hook the global UiText.PropertyChanged and never unhook (in the app they live as long as the process, on the UI thread).
    /// Built here on a short-lived thread, they would stay subscribed and throw "different thread owns it" when a later test switches language.
    /// </summary>
    private static readonly System.Reflection.FieldInfo Subscribers = typeof(UiText).GetField("PropertyChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

    private sealed class PreviewHost(string id, DeskSize size) : IDeskHost
    {
        public DeskItem Item { get; } = new() { Kind = id, Size = size };
        public bool IsLive => false;
        public void Save() { }
        public void Rebuild() { }
        public void FocusInput(System.Windows.IInputElement element) { }
    }

    [Fact]
    public void DockControlsHaveNamesAndDesktopWidgetsLayOut()
    {
        var subscribersBefore = Subscribers.GetValue(UiText.Current);
        var unnamed = new List<string>();
        var generic = new List<string>();
        var checkedCount = 0;
        var desktopLayouts = 0;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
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
                foreach (var kind in DeskCatalog.All)
                foreach (var size in kind.Sizes)
                {
                    using var widget = kind.Create();
                    widget.Host = new PreviewHost(kind.Id, size);
                    var dimensions = Desk.Dimensions(size);
                    var card = new Border { Width = dimensions.Width, Height = dimensions.Height, Padding = Desk.Padding(size) };
                    try
                    {
                        card.Child = widget.Build();
                        var bounds = new Size(dimensions.Width, dimensions.Height);
                        card.Measure(bounds);
                        card.Arrange(new Rect(bounds));
                        card.UpdateLayout();
                        widget.Tick();
                        if (widget is Dockhaven.DesktopWidgets.Kinds.LyricsDeskWidget or Dockhaven.DesktopWidgets.Kinds.UptimeWidget) card.Child = widget.Build();
                        desktopLayouts++;
                    }
                    catch (Exception ex) { throw new InvalidOperationException($"{kind.Id} ({size}) layout failed.", ex); }
                }
                foreach (var theme in ThemeStyles.All.Where(theme => theme.Id != ThemeStyles.Glass))
                    Assert.NotNull(ThemeStyles.Overlay(theme)?["DockMaterial"]);
                var cat = new DockCat();
                cat.Pose(false, true, false);
                cat.Pose(true, true, true);
                var frame = new System.Windows.Media.Imaging.RenderTargetBitmap(64, 64, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                cat.View.Measure(new Size(64, 64));
                cat.View.Arrange(new Rect(0, 0, 64, 64));
                frame.Render(cat.View);
                var pixels = new byte[64 * 64 * 4];
                frame.CopyPixels(pixels, 64 * 4, 0);
                Assert.True(Enumerable.Range(0, 64 * 64).Count(i => pixels[i * 4 + 3] != 0) > 30);
                // Glass quality: each level writes the shared surface values and raises the alpha of the dense-text materials.
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                foreach (var quality in new[] { 0, 1, 2 })
                {
                    GlassQuality.Set(quality);
                    ThemeManager.Apply(theme, 0.1, ThemeStyles.Glass);
                    var level = GlassQuality.Effective;
                    var tint = (System.Windows.Media.Color)app.Resources["SurfaceTint"];
                    Assert.Equal(GlassQuality.DenseAlpha(theme, level), tint.A);
                    Assert.True(((System.Windows.Media.SolidColorBrush)app.Resources["SettingsGlassMaterial"]).Color.A >= GlassQuality.DenseAlpha(theme, level));
                    Assert.True(((System.Windows.Media.LinearGradientBrush)app.Resources["MenuMaterial"]).GradientStops.All(stop => stop.Color.A >= GlassQuality.MenuAlpha(theme, level)));
                    Assert.True(((System.Windows.Media.Color)app.Resources["PanelFrostTint"]).A >= GlassQuality.DenseAlpha(theme, level));
                    if (level == GlassLevel.Solid) Assert.Equal(0xFF, ((System.Windows.Media.LinearGradientBrush)app.Resources["DockMaterial"]).GradientStops[0].Color.A);
                }
                GlassQuality.Set(0);
                ThemeManager.Apply(AppTheme.Dark, 0.9, ThemeStyles.Glass);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Subscribers.SetValue(UiText.Current, subscribersBefore); // drop the widgets' handlers
        // Regression: a language switch on this thread must not reach the widgets built on the dead one.
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(language == AppLanguage.Arabic ? AppLanguage.English : AppLanguage.Arabic);
        UiText.Current.SetLanguage(language);
        Assert.Null(error);
        Assert.Equal(DeskCatalog.All.Sum(kind => kind.Sizes.Length), desktopLayouts);
        // A control that only got its tile's name ("Clock" for a button inside the clock) is allowed for the tile itself, not for a second control in it.
        var duplicates = generic.GroupBy(g => g.Split(':')[0]).Where(g => g.Count() > 1).Select(g => string.Join("; ", g)).ToList();
        Assert.Empty(duplicates);
        Assert.True(checkedCount > 50, "audit found too few controls: " + checkedCount);
        Assert.Empty(unnamed);
    }
}
