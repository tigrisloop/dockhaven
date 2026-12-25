using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven;

/// <summary>Settings: the country whose public holidays the calendars mark. It lives in the widget settings.</summary>
public partial class SettingsWindow
{
    private void BuildHolidaysPanel(StackPanel panel)
    {
        var status = HolidayNote("TextSecondary");
        var box = HolidayPicker(_preferences.Current.WidgetOptions.HolidayCountry, code =>
        {
            SaveFeature(s => s with { Widgets = s.WidgetOptions with { HolidayCountry = code.Length == 0 ? null : code } });
            _ = ShowHolidayStatus(status, code);
        });
        OnFeatureRefresh(() =>
        {
            var code = PublicHolidays.Code(_preferences.Current.WidgetOptions.HolidayCountry);
            box.SelectedValue = code;
            _ = ShowHolidayStatus(status, code);
        });
        var help = HolidayNote("TextSecondary");
        help.Text = UiText.Get("HolidaysHelp");
        panel.Children.Add(box);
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

    internal static ComboBox HolidayPicker(string? saved, Action<string> choose)
    {
        var box = new ComboBox
        {
            MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left,
            DisplayMemberPath = nameof(PublicHolidays.Country.Name), SelectedValuePath = nameof(PublicHolidays.Country.Code),
            ItemsSource = PublicHolidays.Countries().Prepend(new PublicHolidays.Country("", UiText.Get("HolidaysOff"))).ToList()
        };
        box.SelectedValue = PublicHolidays.Code(saved);
        AutomationProperties.SetName(box, UiText.Get("SetPage_Holidays"));
        box.SelectionChanged += (_, _) => { if (box.SelectedValue is string code) choose(code); };
        return box;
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
        status.Text = days > 0 ? UiText.Format("HolidaysCount", days) : UiText.Get("HolidaysNone");
        status.Visibility = Visibility.Visible;
    }
}
