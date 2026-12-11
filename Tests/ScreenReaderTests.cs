using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class ScreenReaderTests
{
    private static void OnStaThread(Action test)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { test(); } catch (Exception ex) { error = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }

    [Fact]
    public void ClickTileIsKeyboardReadyButDragTileIsNot() => OnStaThread(() =>
    {
        var click = new Border { Cursor = Cursors.Hand };
        click.MouseLeftButtonUp += (_, _) => { };
        var drag = new Grid { Cursor = Cursors.Hand };
        drag.MouseLeftButtonDown += (_, _) => { };
        drag.MouseMove += (_, _) => { };
        drag.MouseLeftButtonUp += (_, _) => { };
        Assert.True(ScreenReader.IsPlainClick(click));
        Assert.False(ScreenReader.IsPlainClick(drag));
        Assert.False(ScreenReader.IsPlainClick(new Border()));
    });

    [Fact]
    public void ApplyNamesControlsFromTheirTooltipOrText() => OnStaThread(() =>
    {
        var icon = new Button { Content = new Border(), ToolTip = "Mute" };
        var tile = new Border { Cursor = Cursors.Hand, ToolTip = "Open the shelf" };
        tile.MouseLeftButtonUp += (_, _) => { };
        var text = new Border { Cursor = Cursors.Hand, Child = new TextBlock { Text = "Clear" } };
        text.MouseLeftButtonUp += (_, _) => { };
        var box = new TextBox { ToolTip = "Search" };
        var named = new Button { Content = new Border() };
        AutomationProperties.SetName(named, "Keep me");
        var plain = new Button { Content = "OK" };
        var panel = new StackPanel();
        foreach (var child in new UIElement[] { icon, tile, text, box, named, plain, new Border() }) panel.Children.Add(child);

        ScreenReader.Apply(panel, "Shelf");

        Assert.Equal("Mute", AutomationProperties.GetName(icon));
        Assert.Equal("Open the shelf", AutomationProperties.GetName(tile));
        Assert.Equal("Clear", AutomationProperties.GetName(text));
        Assert.Equal("Search", AutomationProperties.GetName(box));
        Assert.Equal("Keep me", AutomationProperties.GetName(named));
        Assert.Equal("", AutomationProperties.GetName(plain));   // its own text already names it
        Assert.True(tile.Focusable && text.Focusable);
        Assert.False(panel.Children[^1].Focusable);
    });

    [Fact]
    public void AControlWithNothingToGoOnGetsTheTilesName() => OnStaThread(() =>
    {
        var bare = new Button { Content = new Border() };
        var panel = new StackPanel();
        panel.Children.Add(bare);
        ScreenReader.Apply(panel, "Clock");
        Assert.Equal("Clock", AutomationProperties.GetName(bare));
    });

    [Fact]
    public void PressMakesATileReachableAndNamed() => OnStaThread(() =>
    {
        var tile = new Border();
        ScreenReader.Press(tile, () => "Sort", () => { });
        Assert.True(tile.Focusable);
        Assert.Equal("Sort", AutomationProperties.GetName(tile));
        Assert.True(KeyboardNavigation.GetIsTabStop(tile));
    });
}
