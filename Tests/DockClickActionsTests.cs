using System.Windows.Input;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class DockClickActionsTests
{
    [Fact]
    public void DefaultsOpenANewWindowOnMiddleAndShiftOnly()
    {
        var prefs = new Preferences();
        Assert.Equal(ClickAction.NewWindow, DockClickActions.Resolve(prefs, MouseButton.Middle, ModifierKeys.None));
        Assert.Equal(ClickAction.NewWindow, DockClickActions.Resolve(prefs, MouseButton.Left, ModifierKeys.Shift));
        Assert.Equal(ClickAction.Normal, DockClickActions.Resolve(prefs, MouseButton.Left, ModifierKeys.None));
        Assert.Equal(ClickAction.Normal, DockClickActions.Resolve(prefs, MouseButton.Left, ModifierKeys.Control));
        Assert.Equal(ClickAction.Normal, DockClickActions.Resolve(prefs, MouseButton.Left, ModifierKeys.Alt));
        Assert.Equal(ClickAction.Normal, DockClickActions.Resolve(prefs, MouseButton.Right, ModifierKeys.None));
    }

    [Fact]
    public void AltBeatsCtrlBeatsShift()
    {
        var prefs = new Preferences { ClickAlt = ClickAction.Close, ClickCtrl = ClickAction.Hide, ClickShift = ClickAction.OpenLocation };
        Assert.Equal(ClickAction.Close, DockClickActions.Resolve(prefs, MouseButton.Left, ModifierKeys.Alt | ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Equal(ClickAction.Hide, DockClickActions.Resolve(prefs, MouseButton.Left, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Equal(ClickAction.OpenLocation, DockClickActions.Resolve(prefs, MouseButton.Left, ModifierKeys.Shift));
    }

    [Fact]
    public void BadStoredValuesAreRepairedAndOldFilesGetTheDefaults()
    {
        var old = Preferences.Parse("{\"Size\":40}")!;
        Assert.Equal(ClickAction.NewWindow, old.ClickMiddle);
        Assert.Equal(ClickAction.NewWindow, old.ClickShift);
        var bad = Preferences.Parse("{\"ClickCtrl\":99}")!;
        Assert.Equal(ClickAction.Normal, bad.ClickCtrl);
    }
}
