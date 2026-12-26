namespace Dockhaven.Models;

public static class WidgetIds
{
    public const string Media = "media";
    public const string Weather = "weather";
    public const string Clock = "clock";
    public const string AiLimits = "ai";
    public const string QuickControls = "quick";
    public const string System = "system";
    public const string Folder = "folder";
    public const string Search = "search";
    public const string Colors = "colors";
    public const string AppVolume = "appvolume";
    public const string Focus = "focus";
    public const string WorldClock = "worldclock";
    public const string Todo = "todo";
    public const string Tools = "tools";
    public const string Notifications = "notifications";
    public const string ControlCenter = "controlcenter";
    public const string Battery = "battery";
    public const string Profile = "profile";
    public const string Currency = "currency";
    public const string Stopwatch = "stopwatch";
    public const string Note = "note";
    public const string AppGroup = "appgroup";
    public const string Progress = "progress";
    public const string Reminder = "reminder";
    public const string VoiceMemo = "voicememo";
    public const string Tray = "tray";
    public const string Clipboard = "clipboard";
    public const string Nas = "nas";
    public const string Prayer = "prayer";
    public const string Calculator = "calculator";
    public const string Internet = "internet";
    public const string Shelf = "shelf";
    public const string UsbEject = "usbeject";
    public const string Desktops = "desktops";
    public const string Brightness = "brightness";
    public const string KeyboardLayout = "keyboardlayout";
    public const string Shutdown = "shutdown";

    public static readonly IReadOnlyList<string> All =
        [Media, Weather, Clock, Battery, AiLimits, System, QuickControls, Folder, Search, Colors, AppVolume, Focus, WorldClock, Todo, Tools,
         Profile, Currency, Stopwatch, Note, AppGroup, Progress, Reminder, VoiceMemo, Clipboard, Nas, Prayer, Calculator, Internet,
         Shelf, Desktops, UsbEject, Brightness, KeyboardLayout, Shutdown, Tray, Notifications, ControlCenter];

    public static readonly IReadOnlyList<string> NewDockWidgets = [Shelf, Desktops, UsbEject];

    /// <summary>Widgets added in 1.1.8 (layout revision 8): off for everyone who already has a layout.</summary>
    public static readonly IReadOnlyList<string> AddedIn118 = [Brightness];

    /// <summary>Widgets added in 1.1.9 (layout revision 9): off for everyone who already has a layout.</summary>
    public static readonly IReadOnlyList<string> AddedIn119 = [KeyboardLayout];
    public static readonly IReadOnlyList<string> DockExtras = [AppGroup, .. NewDockWidgets];

    /// <summary>Widgets of the second batch: they start hidden (in the add list), so the dock does not overflow.</summary>
    public static readonly IReadOnlyList<string> SecondBatch = [Currency, Stopwatch, Note, AppGroup, Progress, Reminder, VoiceMemo];

    /// <summary>Widgets added after the first release; they start hidden in the default profile.</summary>
    public static readonly IReadOnlyList<string> Added = [Folder, Search, Colors, AppVolume, Focus, WorldClock, Todo, Tools, Notifications, ControlCenter, Clipboard, Nas, Prayer, Calculator, Internet, .. SecondBatch, .. NewDockWidgets, .. AddedIn118, Shutdown];

    /// <summary>
    /// Tiles that repeat something always at hand (the dock bell; Quick controls opens the Control Center).
    /// They start hidden and can still be shown from the widget list.
    /// </summary>
    public static readonly IReadOnlyList<string> Duplicates = [Notifications, ControlCenter];

    /// <summary>Always the last tiles of the row, in this order: the background apps, the battery, then the bell in the corner.</summary>
    public static readonly IReadOnlyList<string> Corner = [Tray, Battery, Notifications];
}

/// <summary>A named widget layout ("Varsayılan", "İş"…): which widgets show, in what order.</summary>
public sealed record WidgetProfile(string Name, IReadOnlyList<string>? Order = null, IReadOnlyList<string>? Hidden = null);

public sealed record TodoItem(string Text, bool Done = false);

/// <summary>An app in the app group: its name and its shell id (as the Start menu's "All apps" lists it).</summary>
public sealed record AppLink(string Name, string Id);

/// <summary>
/// Widget preferences. <see cref="Order"/> and <see cref="Hidden"/> describe the active profile;
/// <see cref="Profiles"/> keeps every profile's layout (the active one is synced on switch).
/// </summary>
public sealed record WidgetSettings(
    IReadOnlyList<string>? Order = null,
    IReadOnlyList<string>? Hidden = null,
    string WeatherCity = "İstanbul",
    string? CalendarFeedUrl = null,
    bool ShowSeconds = true,
    string ClockLook = "classic",
    string ClockColor = "",
    int ClockSize = 100,
    string ClockFont = "default",
    bool ClockShadow = true,
    IReadOnlyList<WidgetProfile>? Profiles = null,
    int ActiveProfile = 0,
    string? FolderPath = null,
    IReadOnlyList<string>? Colors = null,
    IReadOnlyList<string>? PinnedColors = null,
    string ColorFormat = "hex",
    IReadOnlyList<TodoItem>? Todos = null,
    IReadOnlyList<string>? WorldClocks = null,
    int FocusMinutes = 25,
    bool NotificationBanners = true,
    bool NotificationSound = false,
    bool HideWindowsToasts = true,
    string NotificationStyle = "full",
    bool QuietMode = false,
    bool QuietSchedule = false,
    string QuietFrom = "22:00",
    string QuietTo = "07:00",
    bool HideNotificationText = false,
    int LayoutRevision = 0,
    string? Note = null,
    IReadOnlyList<AppLink>? AppGroup = null,
    string CurrencyFrom = "USD",
    string CurrencyTo = "TRY",
    string? CurrencyCustom = null,
    string ProgressKind = "month",
    string? MemoFolder = null,
    string ReminderKind = "water",
    int ReminderMinutes = 0,
    int CupGoal = 4,
    string CupDrink = "coffee",
    string CupsQuietAfter = "18:00",
    string PrayerCity = "Amarah",
    string PrayerCountry = "Iraq",
    int PrayerMethod = 0,
    string TemperatureUnit = "auto",
    string? HolidayCountry = null)
{
    /// <summary>
    /// The layout everybody starts with: the clock, system meters, prayer times, calculator, internet speed, the control
    /// centre, background apps and the bell. Everything else is one click away in the widget list. (The App Grid button is off.)
    /// </summary>
    public static WidgetSettings Default { get; } = new(
        Hidden: ["appvolume", "colors", "currency", "desktops", "focus", "folder", "nas", "note", "profile", "progress", "quick", "reminder", "search",
                 "shelf", "stopwatch", "todo", "tools", "usbeject", "voicememo", "worldclock", "clipboard", "media", "battery", "ai", "appgroup", "weather", "brightness", "keyboardlayout", WidgetIds.Shutdown],
        WeatherCity: "Baghdad", ShowSeconds: false, NotificationBanners: false, LayoutRevision: 10, PrayerCity: "Baghdad", PrayerMethod: 3);

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<string> EffectiveOrder
    {
        get
        {
            var known = (Order ?? []).Where(id => WidgetIds.All.Contains(id) && !WidgetIds.Corner.Contains(id)).Distinct().ToList();
            known.AddRange(WidgetIds.All.Where(id => !known.Contains(id) && !WidgetIds.Corner.Contains(id)));
            known.AddRange(WidgetIds.Corner);
            return known;
        }
    }

    public bool IsVisible(string id) => Hidden?.Contains(id) != true;

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<string> VisibleWidgets => EffectiveOrder.Where(IsVisible);

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<WidgetProfile> EffectiveProfiles =>
        Profiles is { Count: > 0 } ? Profiles : [new WidgetProfile("Varsayılan", Order, Hidden)];

    [System.Text.Json.Serialization.JsonIgnore]
    public int EffectiveActiveProfile => Math.Clamp(ActiveProfile, 0, EffectiveProfiles.Count - 1);

    /// <summary>The profile list with the active profile's current layout written back into it.</summary>
    private List<WidgetProfile> SyncedProfiles()
    {
        var profiles = EffectiveProfiles.ToList();
        var active = EffectiveActiveProfile;
        profiles[active] = profiles[active] with { Order = Order, Hidden = Hidden };
        return profiles;
    }

    public WidgetSettings SwitchProfile(int index)
    {
        var profiles = SyncedProfiles();
        if (index < 0 || index >= profiles.Count) return this;
        var target = profiles[index];
        return this with { Profiles = profiles, ActiveProfile = index, Order = target.Order, Hidden = target.Hidden };
    }

    public WidgetSettings AddProfile(string name)
    {
        var profiles = SyncedProfiles();
        profiles.Add(new WidgetProfile(name, Order, Hidden));
        return this with { Profiles = profiles, ActiveProfile = profiles.Count - 1 };
    }

    public WidgetSettings RenameProfile(int index, string name)
    {
        var profiles = SyncedProfiles();
        if (index < 0 || index >= profiles.Count) return this;
        profiles[index] = profiles[index] with { Name = name };
        return this with { Profiles = profiles };
    }

    public WidgetSettings RemoveProfile(int index)
    {
        var profiles = SyncedProfiles();
        if (profiles.Count <= 1 || index < 0 || index >= profiles.Count) return this;
        var active = EffectiveActiveProfile;
        profiles.RemoveAt(index);
        var next = active == index ? Math.Max(0, index - 1) : active > index ? active - 1 : active;
        var target = profiles[next];
        return this with { Profiles = profiles, ActiveProfile = next, Order = target.Order, Hidden = target.Hidden };
    }

    // Lists compare by content so the settings window can detect real edits.
    public bool Equals(WidgetSettings? other) => other is not null
        && EffectiveOrder.SequenceEqual(other.EffectiveOrder)
        && (Hidden ?? []).OrderBy(x => x).SequenceEqual((other.Hidden ?? []).OrderBy(x => x))
        && string.Equals(WeatherCity, other.WeatherCity, StringComparison.Ordinal)
        && string.Equals(CalendarFeedUrl ?? "", other.CalendarFeedUrl ?? "", StringComparison.Ordinal)
        && ShowSeconds == other.ShowSeconds
        && ActiveProfile == other.ActiveProfile
        && EffectiveProfiles.Select(p => p.Name).SequenceEqual(other.EffectiveProfiles.Select(p => p.Name))
        && string.Equals(FolderPath ?? "", other.FolderPath ?? "", StringComparison.Ordinal)
        && (Colors ?? []).SequenceEqual(other.Colors ?? [])
        && (PinnedColors ?? []).SequenceEqual(other.PinnedColors ?? []) && ColorFormat == other.ColorFormat
        && (Todos ?? []).SequenceEqual(other.Todos ?? [])
        && (WorldClocks ?? []).SequenceEqual(other.WorldClocks ?? [])
        && FocusMinutes == other.FocusMinutes
        && NotificationBanners == other.NotificationBanners
        && NotificationSound == other.NotificationSound
        && HideWindowsToasts == other.HideWindowsToasts
        && NotificationStyle == other.NotificationStyle && QuietMode == other.QuietMode && QuietSchedule == other.QuietSchedule
        && QuietFrom == other.QuietFrom && QuietTo == other.QuietTo && HideNotificationText == other.HideNotificationText
        && LayoutRevision == other.LayoutRevision
        && string.Equals(Note ?? "", other.Note ?? "", StringComparison.Ordinal)
        && (AppGroup ?? []).SequenceEqual(other.AppGroup ?? [])
        && CurrencyFrom == other.CurrencyFrom && CurrencyTo == other.CurrencyTo
        && string.Equals(CurrencyCustom, other.CurrencyCustom, StringComparison.Ordinal)
        && ClockLook == other.ClockLook && ClockColor == other.ClockColor && ClockSize == other.ClockSize && ClockFont == other.ClockFont && ClockShadow == other.ClockShadow
        && ProgressKind == other.ProgressKind && string.Equals(MemoFolder, other.MemoFolder, StringComparison.Ordinal)
        && ReminderKind == other.ReminderKind && ReminderMinutes == other.ReminderMinutes
        && CupGoal == other.CupGoal && CupDrink == other.CupDrink && CupsQuietAfter == other.CupsQuietAfter
        && PrayerCity == other.PrayerCity && PrayerCountry == other.PrayerCountry && PrayerMethod == other.PrayerMethod && TemperatureUnit == other.TemperatureUnit
        && (HolidayCountry ?? "") == (other.HolidayCountry ?? "");

    public override int GetHashCode() => HashCode.Combine(string.Join(",", EffectiveOrder), WeatherCity, CalendarFeedUrl ?? "", ShowSeconds, ActiveProfile);
}
