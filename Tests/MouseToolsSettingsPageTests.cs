using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class MouseToolsSettingsPageTests
{
    private sealed class Page
    {
        internal MouseToolsSettings Saved = new();
        internal (bool Find, bool Hide) Toys;
        internal readonly StackPanel Panel = new();
        internal readonly Action Refresh;

        internal Page(MouseToolsSettings? saved = null, (bool, bool) toys = default)
        {
            Saved = saved ?? new();
            Toys = toys;
            Refresh = SettingsWindow.MouseToolsControls(Panel, () => Saved, change => Saved = change(Saved).Clean(), () => Toys);
        }

        internal List<T> All<T>() where T : DependencyObject => Walk(Panel).OfType<T>().ToList();

        private static IEnumerable<DependencyObject> Walk(DependencyObject node) =>
            LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().SelectMany(Walk).Prepend(node);

        internal List<string> Shown() => All<TextBlock>().Where(text => text.Visibility == Visibility.Visible).Select(text => text.Text).ToList();
    }

    [Fact]
    public void EveryToolHasItsSwitchAndEveryButtonItsList() => Sta.Run(() =>
    {
        Assert.NotNull(FeaturePages.ById("MouseTools")!.Builder);
        var page = new Page();
        var switches = page.All<CheckBox>();
        var lists = page.All<ComboBox>();
        Assert.Equal(4, switches.Count);
        Assert.Equal(3, lists.Count);
        Assert.All(switches, box => Assert.False(box.IsChecked));
        Assert.All(lists, list => Assert.Equal(0, list.SelectedIndex));
        Assert.All(switches.Cast<Control>().Concat(lists), control => Assert.NotEmpty(AutomationProperties.GetName(control)));

        switches[0].IsChecked = true;
        switches[2].IsChecked = true;
        Assert.Equal(new MouseToolsSettings { Shake = true, HideWhileTyping = true }, page.Saved);
        switches[1].IsChecked = true;
        switches[3].IsChecked = true;
        switches[0].IsChecked = false;
        Assert.Equal(new MouseToolsSettings { CtrlTwice = true, HideWhileTyping = true, ClickRings = true }, page.Saved);
    });

    [Fact]
    public void AButtonTakesAnActionOfTheShortcutTableAndGivesItUpAgain() => Sta.Run(() =>
    {
        var page = new Page();
        var lists = page.All<ComboBox>();
        Assert.All(lists, list => Assert.Equal(ShortcutActions.All.Count + 1, list.Items.Count));
        var overview = ShortcutActions.All.ToList().FindIndex(action => action.Id == "overview") + 1;
        lists[0].SelectedIndex = overview;
        lists[1].SelectedIndex = 1;
        lists[2].SelectedIndex = overview;
        Assert.Equal(new MouseToolsSettings { Middle = "overview", Back = ShortcutActions.All[0].Id, Forward = "overview" }, page.Saved);
        lists[0].SelectedIndex = 0;
        Assert.Null(page.Saved.Middle);
    });

    [Fact]
    public void SettingsChangedElsewhereAreShown() => Sta.Run(() =>
    {
        var page = new Page();
        page.Saved = new() { Shake = true, Back = "lock" };
        page.Refresh();
        Assert.True(page.All<CheckBox>()[0].IsChecked);
        Assert.Equal("lock", ShortcutActions.All[page.All<ComboBox>()[1].SelectedIndex - 1].Id);
    });

    [Fact]
    public void WhatPowerToysDoesIsSaidAndItsSwitchesRest() => Sta.Run(() =>
    {
        var free = new Page();
        Assert.All(free.All<CheckBox>(), box => Assert.True(box.IsEnabled));
        Assert.DoesNotContain(UiText.Get("MouseToolsPowerToysFind"), free.Shown());

        var taken = new Page(new() { Shake = true }, (true, false));
        Assert.Equal([false, false, true, true], taken.All<CheckBox>().Select(box => box.IsEnabled));
        Assert.Contains(UiText.Get("MouseToolsPowerToysFind"), taken.Shown());
        Assert.DoesNotContain(UiText.Get("MouseToolsPowerToysHide"), taken.Shown());
        Assert.True(taken.Saved.Shake); // the choice is kept for the day PowerToys lets go
        taken.Toys = (false, true);
        taken.Refresh();
        Assert.Equal([true, true, false, true], taken.All<CheckBox>().Select(box => box.IsEnabled));
        Assert.Contains(UiText.Get("MouseToolsPowerToysHide"), taken.Shown());
    });
}
