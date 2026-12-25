using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Pictures for the dock's Start, All apps and Notifications buttons. A click saves at once: the dock is the preview.</summary>
public partial class SettingsWindow
{
    private readonly Dictionary<SystemIcon, ScrollViewer> _allPackOpen = [];
    private (object? Icons, bool Pack, AppTheme Theme) _systemIconsShown;

    private void InitSystemIcons()
    {
        BuildSystemIcons();
        System.ComponentModel.PropertyChangedEventHandler languageChanged = (_, _) => BuildSystemIcons();
        EventHandler changed = (_, _) =>
        {
            var now = _preferences.Current;
            if (_systemIconsShown != (now.CustomIcons, now.MacIconPack, ThemeManager.CurrentTheme)) BuildSystemIcons();
        };
        UiText.Current.PropertyChanged += languageChanged;
        _preferences.Changed += changed;
        Closed += (_, _) =>
        {
            UiText.Current.PropertyChanged -= languageChanged;
            _preferences.Changed -= changed;
        };
    }

    private void BuildSystemIcons()
    {
        var settings = _preferences.Current;
        _systemIconsShown = (settings.CustomIcons, settings.MacIconPack, ThemeManager.CurrentTheme);
        var focused = SystemIconPicker.IsKeyboardFocusWithin && Keyboard.FocusedElement is ButtonBase button ? Identity(button) : default;
        SystemIconPicker.Children.Clear();
        SystemIconPicker.Children.Add(Label(UiText.Get("IconsSystemTitle"), "SettingsRowLabel"));
        SystemIconPicker.Children.Add(new TextBlock { Text = UiText.Get("IconsSystemHelp"), TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 4, 0, 0) });
        foreach (var icon in Enum.GetValues<SystemIcon>()) SystemIconPicker.Children.Add(SystemIconSection(icon));
        if (focused != default)
        {
            // The pressed button was replaced: the keyboard stays on its successor.
            SystemIconPicker.UpdateLayout();
            Buttons(SystemIconPicker).FirstOrDefault(button => Identity(button) == focused)?.Focus();
        }

        static (string, string?, object?) Identity(ButtonBase button) => (AutomationProperties.GetName(button), (button as RadioButton)?.GroupName, button.Tag);
        static IEnumerable<ButtonBase> Buttons(DependencyObject parent) => LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()
            .SelectMany(child => child is ButtonBase button ? [button] : Buttons(child));
        TextBlock Label(string text, string style)
        {
            var block = new TextBlock { Text = text };
            block.SetResourceReference(StyleProperty, style);
            return block;
        }
    }

    private StackPanel SystemIconSection(SystemIcon icon)
    {
        var name = UiText.Get(icon switch { SystemIcon.Start => "Start", SystemIcon.Apps => "IconsApps", _ => "NotificationsTitle" });
        var chosen = SystemIcons.Chosen(icon, _preferences.Current.CustomIcons, _preferences.Current.MacIconPack);
        if (SystemIcons.Picture(icon, chosen, 96) is null) chosen = SystemIcons.Default(icon, _preferences.Current.MacIconPack); // the dock shows the default for a picture that is gone
        var candidates = SystemIcons.Candidates(icon).ToList();
        if (!candidates.Contains(chosen)) candidates.Insert(0, chosen); // a picture file or a pack icon from the full list

        var section = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        section.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        var row = new WrapPanel();
        foreach (var choice in candidates) AddIconChoice(row, icon, name, choice, chosen);
        section.Children.Add(row);

        var all = new WrapPanel();
        var scroll = new ScrollViewer { MaxHeight = 232, Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed };
        void ShowAll()
        {
            _allPackOpen[icon] = scroll;
            scroll.Visibility = Visibility.Visible;
            if (all.Children.Count == 0)
                foreach (var pack in MacIconPack.PackNames()) AddIconChoice(all, icon, name, "pack:" + pack, chosen);
        }
        if (_allPackOpen.TryGetValue(icon, out var before))
        {
            ShowAll();
            scroll.ScrollToVerticalOffset(before.VerticalOffset);
        }

        var buttons = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        buttons.Children.Add(SystemIconButton("IconsAllPack", name, () =>
        {
            if (_allPackOpen.Remove(icon)) scroll.Visibility = Visibility.Collapsed;
            else ShowAll();
        }));
        buttons.Children.Add(SystemIconButton("IconsChoosePicture", name, () => ChooseSystemPicture(icon)));
        buttons.Children.Add(SystemIconButton("ResetDockIcon", name, () => SetSystemIcon(icon, null)));
        section.Children.Add(buttons);
        section.Children.Add(scroll);
        return section;
    }

    private Button SystemIconButton(string key, string name, Action click)
    {
        var button = new Button { Content = UiText.Get(key), Margin = new Thickness(0, 0, 6, 6) };
        button.SetResourceReference(StyleProperty, "SettingsButton");
        AutomationProperties.SetName(button, name + ": " + UiText.Get(key));
        button.Click += (_, _) => click();
        return button;
    }

    private void AddIconChoice(Panel host, SystemIcon icon, string name, string choice, string chosen)
    {
        if (SystemIcons.Picture(icon, choice, 96) is not { } picture) return;
        var label = choice.StartsWith("pack:", StringComparison.Ordinal) ? choice[5..]
            : choice == SystemIcons.Default(icon, _preferences.Current.MacIconPack) ? UiText.Get("IconsStandard")
            : choice == SystemIcons.Classic ? UiText.Get("IconsClassic")
            : choice.StartsWith("drawn:", StringComparison.Ordinal) ? UiText.Get("IconsOtherStyle")
            : System.IO.Path.GetFileName(choice);
        var button = new RadioButton
        {
            GroupName = "SystemIcon" + icon + (host.Parent is ScrollViewer ? "All" : ""),
            IsChecked = choice == chosen,
            Content = new Image { Source = picture, Width = 40, Height = 40 },
            Tag = choice,
            ToolTip = label,
            Margin = new Thickness(0, 0, 6, 6),
            Padding = new Thickness(6)
        };
        button.SetResourceReference(StyleProperty, "SettingsChoice");
        AutomationProperties.SetName(button, name + ": " + label);
        button.Click += (_, _) => SetSystemIcon(icon, choice);
        host.Children.Add(button);
    }

    private void ChooseSystemPicture(SystemIcon icon)
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = UiText.Get("IconsChoosePicture"),
            Filter = UiText.Get("DockIconFiles") + "|*.png;*.jpg;*.jpeg;*.ico;*.bmp;*.icns",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) != true) return;
        if (CustomDockIcons.Problem(picker.FileName) is { } problem) ShowResult(UiText.Get(problem), error: true);
        else SetSystemIcon(icon, picker.FileName);
    }

    /// <summary>Saved at once (null: back to the default). Unapplied app icon choices stay pending.</summary>
    internal void SetSystemIcon(SystemIcon icon, string? choice)
    {
        SaveStatus.Visibility = Visibility.Collapsed; // a refusal of the file before does not stay under the accepted one
        var key = SystemIcons.Key(icon);
        var saved = WithIcon(_preferences.Current.CustomIcons, key, choice);
        if (_pendingIcons is not null) _pendingIcons = WithIcon(_pendingIcons, key, choice);
        if (_preferences.Save(_preferences.Current with { CustomIcons = saved }) is { } error)
        {
            BuildSystemIcons(); // not saved: the old choice stays selected
            ShowResult(UiText.LocalizeError(error), error: true);
        }
        UpdateApplyState();
    }

    private static Dictionary<string, string> WithIcon(IReadOnlyDictionary<string, string>? icons, string key, string? path)
    {
        var updated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in icons ?? new Dictionary<string, string>()) updated[item.Key] = item.Value;
        if (path is null) updated.Remove(key);
        else updated[key] = path;
        return updated;
    }
}
