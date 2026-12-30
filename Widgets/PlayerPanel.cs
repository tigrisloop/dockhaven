using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Which player the island, the music card and the media keys follow, and the sleep timer. Shown inside the music card
/// and the island (both dark). Empty, and watching nothing, until shown.
/// </summary>
internal sealed class PlayerPanel : StackPanel
{
    private static readonly Style Chip = (Style)XamlReader.Parse(
        "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='RadioButton'>" +
        "<Setter Property='Foreground' Value='White'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Margin' Value='2'/><Setter Property='FontSize' Value='11.5'/>" +
        "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'>" +
        "<Border x:Name='Surface' Background='#24FFFFFF' CornerRadius='11' Padding='9,3,9,4'><ContentPresenter/></Border><ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='#44FFFFFF'/></Trigger>" +
        "<Trigger Property='IsChecked' Value='True'><Setter TargetName='Surface' Property='Background' Value='#F2FFFFFF'/><Setter Property='Foreground' Value='#FF141418'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");

    private readonly PlayerChoice _choice;
    private readonly SleepTimer _timer;
    private readonly IMediaPlayers _players;
    private readonly Func<string, string> _name;
    private readonly WrapPanel _whom = new(), _when = new();
    private readonly TextBlock _until = Heading("");
    private IDisposable? _watch;
    private List<string>? _listed;
    private bool _filling, _keyboard = true;

    internal PlayerPanel(PlayerChoice choice, SleepTimer timer, IMediaPlayers players, Func<string, string> name)
    {
        (_choice, _timer, _players, _name) = (choice, timer, players, name);
        Visibility = Visibility.Collapsed;
        Margin = new Thickness(0, 8, 0, 0);
        MaxWidth = 300;
    }

    internal bool Shown { get; private set; }

    /// <summary>False in the island while the keyboard is not in it: a click must not take the focus there.</summary>
    internal bool Keyboard
    {
        set
        {
            _keyboard = value;
            foreach (var chip in _whom.Children.Cast<RadioButton>().Concat(_when.Children.Cast<RadioButton>())) chip.Focusable = value;
        }
    }

    internal void Show(bool on)
    {
        if (on == Shown) return;
        Shown = on;
        Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on)
        {
            _choice.Changed -= Fill;
            _timer.Changed -= Fill;
            _watch?.Dispose();
            _watch = null;
            _listed = null;
            Children.Clear();
            _whom.Children.Clear();
            _when.Children.Clear();
            return;
        }

        // Built anew each time, so it is in today's language.
        foreach (var minutes in SleepTimer.Minutes.Prepend(0))
        {
            var text = minutes == 0 ? UiText.Get("SleepTimerOff") : UiText.Format("SleepTimerMinutes", minutes);
            _when.Children.Add(Choice(text, UiText.Get("SleepTimerTitle") + ": " + text, minutes, () =>
            {
                if (minutes == 0) _timer.Cancel();
                else _timer.Start(TimeSpan.FromMinutes(minutes));
            }));
        }
        foreach (var part in new UIElement[] { Heading(UiText.Get("PlayerPickerTitle")), _whom, Heading(UiText.Get("SleepTimerTitle")), _when, _until })
            Children.Add(part);
        _choice.Changed += Fill;
        _timer.Changed += Fill;
        Fill();
        Listen();
    }

    // Players can be listed only once Windows has handed them over.
    private async void Listen()
    {
        await _players.Ready();
        if (!Shown || _watch is not null) return;
        _watch = _players.Watch(() => Dispatcher.BeginInvoke(() => { if (Shown) Fill(); }));
        Fill();
    }

    private void Fill()
    {
        _filling = true;
        var open = _players.Ids()?.ToList() ?? [];
        if (_listed is null || !_listed.SequenceEqual(open))
        {
            var focused = _whom.Children.Cast<RadioButton>().FirstOrDefault(c => c.IsKeyboardFocused)?.Tag as string;
            _listed = open;
            _whom.Children.Clear();
            var auto = UiText.Get("PlayerPickerAuto");
            _whom.Children.Add(Choice(auto, auto, "", () => _choice.Choose(null)));
            var names = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
            foreach (var id in open)
            {
                var name = _name(id);
                names[name] = names.GetValueOrDefault(name) + 1;
                if (names[name] > 1) name += " " + names[name];
                _whom.Children.Add(Choice(name, name, id, () => _choice.Choose(id)));
            }
            if (focused is not null)
                (_whom.Children.Cast<RadioButton>().FirstOrDefault(c => (string)c.Tag == focused) ?? (RadioButton)_whom.Children[0]).Focus();
        }
        foreach (RadioButton chip in _whom.Children) chip.IsChecked = (string)chip.Tag == (_choice.Chosen ?? "");
        foreach (RadioButton chip in _when.Children) chip.IsChecked = (int)chip.Tag == (_timer.Ends is null ? 0 : (int)_timer.Length.TotalMinutes);
        _until.Visibility = _timer.Ends is null ? Visibility.Collapsed : Visibility.Visible;
        if (_timer.Ends is { } end)
        {
            var hour12 = (Application.Current as App)?.Prefs.Hour12 == true;
            _until.Text = UiText.Format("SleepTimerPausesAt", end.ToString(hour12 ? "h:mm tt" : "HH:mm", CultureInfo.CurrentCulture));
        }
        _filling = false;
    }

    private RadioButton Choice(string text, string spoken, object tag, Action chosen)
    {
        var label = new TextBlock { Text = text, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis };
        var chip = new RadioButton { Content = label, Tag = tag, Style = Chip, Focusable = _keyboard, FocusVisualStyle = IslandCards.FocusRing };
        label.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(RadioButton.Foreground)) { Source = chip });
        AutomationProperties.SetName(chip, spoken);
        // Not Click: Narrator's selection does not raise it.
        chip.Checked += (_, _) => { if (!_filling) chosen(); };
        return chip;
    }

    private static TextBlock Heading(string text) => new()
    { Text = text, FontSize = 11, Foreground = Brushes.White, Opacity = 0.7, Margin = new Thickness(2, 6, 2, 1), TextWrapping = TextWrapping.Wrap };
}
