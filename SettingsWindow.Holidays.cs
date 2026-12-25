using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven;

/// <summary>Settings: the country whose public holidays the calendars mark. It lives in the widget settings.</summary>
public partial class SettingsWindow
{
    private void BuildHolidaysPanel(StackPanel panel)
    {
        var status = HolidayStatus();
        var picker = HolidayPicker(_preferences.Current.WidgetOptions.HolidayCountry, code =>
        {
            SaveFeature(s => s with { Widgets = s.WidgetOptions with { HolidayCountry = code.Length == 0 ? null : code } });
            _ = ShowHolidayStatus(status, code);
        });
        Closed += (_, _) => picker.Flush();
        OnFeatureRefresh(() =>
        {
            var code = PublicHolidays.Code(_preferences.Current.WidgetOptions.HolidayCountry);
            picker.Show(code);
            _ = ShowHolidayStatus(status, code);
        });
        var help = HolidayNote("TextSecondary");
        help.Text = UiText.Get("HolidaysHelp");
        panel.Children.Add(picker.Box);
        panel.Children.Add(help);
        panel.Children.Add(status);
        _ = ShowHolidayStatus(status, PublicHolidays.Code(_preferences.Current.WidgetOptions.HolidayCountry));
    }

    private static TextBlock HolidayNote(string brush)
    {
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, brush);
        note.SetResourceReference(TextBlock.FontSizeProperty, "TextSizeCaption");
        return note;
    }

    internal static TextBlock HolidayStatus()
    {
        var status = HolidayNote("TextSecondary");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        return status;
    }

    /// <summary>Shows the line, and has a screen reader speak it when the text is new: the focus stays on the list. True when it was new.</summary>
    internal static bool Say(TextBlock status, string text)
    {
        var changed = status.Text != text;
        status.Text = text;
        status.Visibility = Visibility.Visible;
        if (changed) UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        return changed;
    }

    internal sealed record Picker(ComboBox Box, Action Flush, Action<string> Show);

    internal static Picker HolidayPicker(string? saved, Action<string> choose)
    {
        var box = new ComboBox
        {
            MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left,
            DisplayMemberPath = nameof(PublicHolidays.Country.Name), SelectedValuePath = nameof(PublicHolidays.Country.Code),
            ItemsSource = PublicHolidays.Countries().Prepend(new PublicHolidays.Country("", UiText.Get("HolidaysOff"))).ToList()
        };
        box.SelectedValue = PublicHolidays.Code(saved);
        AutomationProperties.SetName(box, UiText.Get("SetPage_Holidays"));

        // A closed list changes its value at every arrow key or turn of the wheel, so a choice counts once it has rested.
        var rest = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        var showing = false;
        void Flush()
        {
            if (!rest.IsEnabled) return;
            rest.Stop();
            if (box.SelectedValue is string code) choose(code);
        }
        rest.Tick += (_, _) => Flush();
        box.SelectionChanged += (_, _) =>
        {
            if (showing) return;
            rest.Stop();
            rest.Start();
        };
        box.DropDownClosed += (_, _) => Flush();
        box.IsKeyboardFocusWithinChanged += (_, e) => { if (e.NewValue is false && !box.IsDropDownOpen) Flush(); };
        return new Picker(box, Flush, code =>
        {
            if (rest.IsEnabled) return; // the choice that is waiting wins
            showing = true;
            box.SelectedValue = code;
            showing = false;
        });
    }

    /// <summary>Says how many holidays this year has, so a country without a list does not look like a fault of the calendar.</summary>
    private static async Task ShowHolidayStatus(TextBlock status, string code)
    {
        status.Tag = code;
        status.Visibility = Visibility.Collapsed;
        if (code.Length == 0) return;
        var year = DateTime.Today.Year;
        await PublicHolidays.Shared.RefreshAsync(code, [year]);
        if (!Equals(status.Tag, code)) return; // another country was picked meanwhile
        var days = PublicHolidays.Shared.Between(code, new DateOnly(year, 1, 1), new DateOnly(year + 1, 1, 1)).Count;
        Say(status, days > 0 ? UiText.Format("HolidaysCount", days) : UiText.Get("HolidaysNone"));
    }
}
