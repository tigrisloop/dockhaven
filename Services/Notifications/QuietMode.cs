using System.Globalization;
using Dockhaven.Models;

namespace Dockhaven.Services.Notifications;

/// <summary>
/// Quiet mode: no banner and no sound, while the notifications still collect in the Notification Center. On by hand (Control Center,
/// dock menu, Quick Search, shortcut), by a daily schedule, and by itself while a full-screen app is in front.
/// </summary>
public static class QuietMode
{
    /// <summary>On by hand or by the schedule (what the moon in the island shows).</summary>
    public static bool IsChosen(WidgetSettings options, DateTime now) =>
        options.QuietMode || options.QuietSchedule && DockProfileLogic.InRange($"{options.QuietFrom}-{options.QuietTo}", now.TimeOfDay);

    /// <summary>Chosen, or a full-screen app is in front: banners and sounds stay away.</summary>
    public static bool IsQuiet(WidgetSettings options, DateTime now, bool fullScreen) => fullScreen || IsChosen(options, now);

    /// <summary>What a new notification may do on screen: shared by the full dock and the compact dock so both honour the same switches.</summary>
    public readonly record struct DeliveryPlan(bool Quiet, bool Banner, bool OneLine, bool HideText);

    /// <summary>Quiet mode (by hand, by the schedule or a full-screen app) shows and plays nothing; otherwise a banner appears when banners are on, in the chosen style, with the text hidden when asked.</summary>
    public static DeliveryPlan Plan(WidgetSettings options, DateTime now, bool fullScreen)
    {
        var quiet = IsQuiet(options, now, fullScreen);
        return new(quiet, !quiet && options.NotificationBanners, CleanStyle(options.NotificationStyle) == "line", options.HideNotificationText);
    }

    public static string CleanStyle(string? style) => style == "line" ? "line" : "full";

    /// <summary>The notification as the banner may show it: with the text hidden only the app's name is left.</summary>
    internal static AppNotification Redact(AppNotification notification, bool hideText) => !hideText ? notification
        : notification with { Title = UiText.Get("NotificationHiddenTitle"), Body = "" };

    /// <summary>The words Narrator reads for a banner.</summary>
    internal static string Spoken(string app, AppNotification shown) =>
        string.Join(". ", new[] { app, shown.Title, shown.Body }.Where(part => !string.IsNullOrWhiteSpace(part)));

    public static void Toggle(bool announce = true)
    {
        var turnOn = !NotificationCenter.Settings().QuietMode;
        NotificationCenter.Update(s => s with { QuietMode = turnOn });
        if (announce) Dockhaven.Widgets.Ui.ShowHud("IconMoon", UiText.Get(turnOn ? "QuietHudOn" : "QuietHudOff"));
    }

    public static string Status(WidgetSettings options) =>
        options.QuietMode ? UiText.Get("QuietStatusOn")
        : options.QuietSchedule ? UiText.Format("QuietStatusSchedule", string.Format(CultureInfo.CurrentCulture, "{0} – {1}", options.QuietFrom, options.QuietTo))
        : UiText.Get("QuietStatusOff");
}
