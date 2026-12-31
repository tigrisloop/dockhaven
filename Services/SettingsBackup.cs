using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>Saves your dock settings to one zip file and restores them. Only the settings files are included.</summary>
internal static class SettingsBackup
{
    /// <summary>The only files a backup holds (and the only names a restore accepts).</summary>
    internal static readonly string[] Files = ["settings.json", "feature-settings.json", "desktop-widgets.json", "launchpad.json",
        "hidden-apps.json", "app-categories.json", "wallpaper-library.json", "desktop-shelves.json"];

    public static int Export(string directory, string zipPath)
    {
        // Every file is read, checked and scrubbed before the zip is touched: a malformed file never replaces an older backup.
        var prepared = new List<(string Name, byte[] Bytes)>();
        foreach (var name in Files)
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path)) continue;
            // The files can be open in the dock at this moment; reading with sharing avoids a lock error.
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            prepared.Add((name, Exported(source, name)));
        }
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var (name, bytes) in prepared)
        {
            using var target = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            target.Write(bytes);
        }
        return prepared.Count;
    }

    /// <summary>What a backup holds of one file.</summary>
    internal static byte[] Exported(Stream source, string fileName)
    {
        if (!IsAppList(fileName)) return WithoutPrivate(source, fileName);
        using var memory = new MemoryStream();
        source.CopyTo(memory);
        try { return AppList(fileName, memory.ToArray(), exporting: true); }
        catch (Exception ex) when (ex is JsonException or ArgumentException) { throw new InvalidDataException(fileName + " could not be read safely.", ex); }
    }

    /// <summary>
    /// What a restore lets through of one file of a backup. <paramref name="mine"/> is this PC's file: where a path is refused,
    /// what this PC has in the same place goes in instead.
    /// </summary>
    private static byte[] Cleaned(string fileName, byte[] bytes, JsonNode? mine = null)
    {
        var cleaned = fileName == "desktop-shelves.json" ? ShortcutPolicy.Clean(AppList(fileName, bytes, exporting: false))
            : IsAppList(fileName) ? AppList(fileName, bytes, exporting: false)
            : fileName == "feature-settings.json" ? WithoutOutsideAccess(ShortcutPolicy.Clean(bytes))
            : ShortcutPolicy.Clean(bytes);
        if (Parse(fileName, cleaned) is not { } node) return cleaned;
        if (fileName == "feature-settings.json") Automations.SwitchOff(node, mine);
        RefuseNetworkPaths(node, mine);
        return Bytes(node);
    }

    /// <summary>The wallpaper library reads its names without case, so it is parsed that way too: a name given twice then throws.</summary>
    private static JsonNode? Parse(string fileName, byte[] bytes) => JsonNode.Parse(bytes,
        new JsonNodeOptions { PropertyNameCaseInsensitive = fileName == "wallpaper-library.json" });

    /// <summary>
    /// A backup is often shared, so what is personal stays on this PC: the note text, the private calendar link, the recordings
    /// folder (a path with the user name), the to-do items, the recent-apps list, the Ramadan dua, tray rules that name a program
    /// path (they carry the user name) and the text of sticky notes on the desktop. Pins and shortcuts stay: they are the dock itself.
    /// </summary>
    private static byte[] WithoutPrivate(Stream source, string fileName)
    {
        try
        {
            using var memory = new MemoryStream();
            source.CopyTo(memory);
            var original = memory.ToArray();
            var node = System.Text.Json.Nodes.JsonNode.Parse(original);
            // The feature settings have always had to be an object. The other files are only checked for valid JSON: a list or a
            // value there is passed on as it is (a list is scrubbed), so an unusual file never stops the whole export.
            if (node is System.Text.Json.Nodes.JsonObject or System.Text.Json.Nodes.JsonArray)
            {
                Scrub(node);
                return System.Text.Encoding.UTF8.GetBytes(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
            if (fileName == "feature-settings.json") throw new InvalidDataException(fileName + " is not a JSON object.");
            return original;
        }
        catch (JsonException ex) { throw new InvalidDataException(fileName + " could not be read safely.", ex); }
    }

    /// <summary>Key names whose value is personal text or a personal list in any file of a backup (compared without case).</summary>
    private static readonly string[] PrivateValues = ["Note", "CalendarFeedUrl", "MemoFolder", "SaveFolder", "LrclibAppId", "Todos", "RamadanDua", "ExcludedFolders", "SettingsSync"];

    private static void Scrub(System.Text.Json.Nodes.JsonNode node)
    {
        if (node is System.Text.Json.Nodes.JsonObject obj)
        {
            foreach (var key in obj.Select(p => p.Key).ToList())
            {
                if (PrivateValues.Contains(key, StringComparer.OrdinalIgnoreCase)) obj[key] = null;
                else if (key.Equals("Mars", StringComparison.OrdinalIgnoreCase) && obj[key] is System.Text.Json.Nodes.JsonObject mars)
                {
                    // Its address can name a server of the person's own. The rest of the record travels.
                    foreach (var address in mars.Select(p => p.Key).Where(k => k.Equals("Endpoint", StringComparison.OrdinalIgnoreCase)).ToList()) mars.Remove(address);
                    Scrub(mars);
                }
                else if (key.Equals("ThemeGallery", StringComparison.OrdinalIgnoreCase) && obj[key] is System.Text.Json.Nodes.JsonObject gallery)
                {
                    NoGalleryAddress(gallery); // the person types it on each PC; what was installed travels with the themes
                    Scrub(gallery);
                }
                else if (key.Equals("RecentApps", StringComparison.OrdinalIgnoreCase)) obj[key] = new System.Text.Json.Nodes.JsonArray();
                else if (key.Equals("TrayRules", StringComparison.OrdinalIgnoreCase) && obj[key] is System.Text.Json.Nodes.JsonObject rules)
                {
                    foreach (var rule in rules.Select(p => p.Key).Where(k => k.StartsWith("path:", StringComparison.OrdinalIgnoreCase)).ToList()) rules.Remove(rule);
                }
                else if (key.Equals("Options", StringComparison.OrdinalIgnoreCase) && obj[key] is System.Text.Json.Nodes.JsonObject options)
                {
                    // A desktop widget's options: the sticky note keeps its text there.
                    foreach (var option in options.Select(p => p.Key).Where(k => k.Equals("text", StringComparison.OrdinalIgnoreCase)).ToList()) options.Remove(option);
                }
                else if (obj[key] is { } child) Scrub(child);
            }
        }
        else if (node is System.Text.Json.Nodes.JsonArray array)
            foreach (var child in array.OfType<System.Text.Json.Nodes.JsonNode>()) Scrub(child);
    }

    // What a settings sync carries (SettingsSync). Every field of the two settings records, and every file of a backup, is named
    // on one side: Tests/SettingsSyncTests.cs fails for a new one that is on neither. A field that is not named does not travel.
    // This PC keeps what is private, what hooks input, sends data or runs programs, and what is tied to its displays or hardware.
    internal static readonly (string File, string Synced, string StaysHere)[] SyncFields =
    [
        ("settings.json",
            """
            Edge Size Arabic Glass UpdateNotify Hour12 DateStyle ClockStyle ClockCity HijriAdjust TransferEngine PrayerReminder
            PrayerReminderMinutes PrayerSound Genie RunningApps AutoHide Effects PrayerCity PrayerCountry PrayerMethod
            PrayerHanafi TrayDefaultRule RunningIndicator RecentAppsSection ClickMiddle ClickShift ClickCtrl ClickAlt RamadanMode
            RamadanImsakMinutes Pins ClipboardExcludedApps StartPins
            """,
            """
            Screen KeyboardStartDisplay MonitorDocks WindowRules AutoUpdate NotifiedUpdate Internet AdvancedDock ReplaceTaskbar
            TrayRules AzanCustom RecentApps ClickSingleNoteShown RamadanDua RamadanAskedYear PrayerLocation
            """),
        ("feature-settings.json",
            """
            Position PinOrder Theme Language AnimationsEnabled HideDesktopIcons TopBarPeek PreviewsEnabled
            NotificationBadgesEnabled AutoHide SurfaceOpacity Shortcuts WidgetPlacement Edge Style ClaudeActivity Magnify
            MagnifyScale DockGlass DockScale GenieMilliseconds DockEffect CurrentDesktopOnly DropOnDockItems LiveDockGlass
            ShowRecentStartApps PrayerSkip PrayerAzan Island AltTabStyle RunningAppsPlacement WebKeywords ThemeBySun
            AccentFromWallpaper ScreenTextHotkey ColorPickerHotkey QuietHotkey StandbyHotkey BluetoothToast ControlCenterLayout
            AppGroups Workspaces MacIconPack CloseAnimation CustomThemes MusicTint QuickSearchStrip LowBatteryAlert
            PlayerLook OpenAnimation CloseAnimationStyle
            GlassLens.Enabled GlassLens.Refraction GlassLens.Aberration GlassLens.Highlight GlassLens.Blur
            Hotkeys.Keys Mars.Language SlideBack.Enabled FileSearch.Off FileSearch.EverythingOff
            UsageRanking.Off ScreenCorners.Enabled ScreenCorners.Radius AttentionBounce.Enabled Visualizer.Enabled
            SystemMonitor.IslandGraph SystemMonitor.CpuAlert SystemMonitor.MemoryAlert SystemMonitor.GpuAlert SystemMonitor.TemperatureAlert
            Widgets.Order Widgets.Hidden Widgets.WeatherCity Widgets.ShowSeconds Widgets.ClockLook Widgets.ClockColor Widgets.ClockSize
            Widgets.ClockFont Widgets.ClockShadow Widgets.Profiles Widgets.ActiveProfile Widgets.PinnedColors Widgets.ColorFormat
            Widgets.WorldClocks Widgets.FocusMinutes Widgets.NotificationBanners Widgets.NotificationSound Widgets.HideWindowsToasts
            Widgets.NotificationStyle Widgets.QuietSchedule Widgets.QuietFrom Widgets.QuietTo Widgets.HideNotificationText
            Widgets.LayoutRevision Widgets.AppGroup Widgets.CurrencyFrom Widgets.CurrencyTo Widgets.CurrencyCustom Widgets.ProgressKind
            Widgets.ReminderKind Widgets.ReminderMinutes Widgets.CupGoal Widgets.CupDrink Widgets.CupsQuietAfter Widgets.PrayerCity
            Widgets.PrayerCountry Widgets.PrayerMethod Widgets.TemperatureUnit
            """,
            """
            LowMemory UseWindowsStart BatterySaver BatterySaverAuto ShowLyrics LyricsAsked IslandLyric LrclibAppId LiveWallpaper
            LiveWallpaperPath DesktopWallpapers CustomIcons AltTabSwitcher AiUsageAccess GlassQuality StandbyDisplay StandbyAuto
            StandbyKeepAwake DockProfiles AskAi ShortcutSheet NumberKeys Mars.Provider Mars.Endpoint Mars.Model DesktopReveal Tiling
            DisplayRestore Snippets MouseTools QuickLook Capture CaptureHistory FileSearch.OwnIndex FileSearch.ExcludedFolders
            QuickSearchShelf.KeepHistory AppUpdates Automations ScreenTime DeskShelves LiveActivities SettingsSync
            Widgets.CalendarFeedUrl Widgets.FolderPath Widgets.Colors Widgets.Todos Widgets.QuietMode Widgets.Note Widgets.MemoFolder
            Widgets.HolidayCountry DockHud GenieEffectEnabled FolderStacks QuickSearchShelf.Pins Mars.Custom ThemeGallery
            """)
    ];

    /// <summary>The other files a sync carries, whole (as a backup holds them).</summary>
    internal static readonly string[] SyncedFiles = ["launchpad.json", "hidden-apps.json", "app-categories.json"];

    /// <summary>Widgets and shelves with their places, and wallpapers: tied to this PC's displays.</summary>
    internal static readonly string[] FilesThatStay = ["desktop-widgets.json", "desktop-shelves.json", "wallpaper-library.json"];

    /// <summary>Features that listen to the keyboard or the mouse, or write down what is used: a restore switches none of them on, this PC's own record stays.</summary>
    private static readonly string[] HooksInput = ["QuickLook", "MouseTools", "Snippets", "ShortcutSheet", "NumberKeys", "ScreenTime", "CaptureHistory", "SettingsSync"];

    /// <summary>A file someone else made must not switch on the old MCP server (removed, but an older Dockhaven reading the file would start it), point Ask AI or Mars at a provider or another address, start the mouse listening that moves windows, choose a recordings folder or calendar link, or switch on what hooks the keyboard or the mouse: those stay as set on this PC. So does the sync folder.</summary>
    private static byte[] WithoutOutsideAccess(byte[] bytes)
    {
        if (System.Text.Json.Nodes.JsonNode.Parse(bytes) is not System.Text.Json.Nodes.JsonObject root) return bytes;
        foreach (var key in root.Select(p => p.Key).ToList())
        {
            if (key.Equals("Mcp", StringComparison.OrdinalIgnoreCase) || key.Equals("AskAi", StringComparison.OrdinalIgnoreCase)
                || key.Equals("DesktopReveal", StringComparison.OrdinalIgnoreCase) && root[key] is not null) root.Remove(key);
            else if (HooksInput.Contains(key, StringComparer.OrdinalIgnoreCase)) root[key] = null; // the dock writes "no record" as null
            else if (key.Equals("Tiling", StringComparison.OrdinalIgnoreCase)) NoSwitchedOnDisplays(root[key]);
            else if (key.Equals("Mars", StringComparison.OrdinalIgnoreCase) && root[key] is System.Text.Json.Nodes.JsonObject mars)
                foreach (var own in mars.Select(p => p.Key).Where(k => k.ToLowerInvariant() is "provider" or "endpoint" or "model").ToList()) mars.Remove(own);
            else if (key.Equals("ThemeGallery", StringComparison.OrdinalIgnoreCase) && root[key] is JsonObject gallery) NoGalleryAddress(gallery);
        }
        NoChosenPlaces(root);
        return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void NoGalleryAddress(JsonObject gallery)
    {
        foreach (var key in gallery.Select(p => p.Key).Where(k => k.Equals("Address", StringComparison.OrdinalIgnoreCase)).ToList()) gallery.Remove(key);
    }

    /// <summary>Tiling moves every window of a display: a restore switches none on. The layouts and gaps come along.</summary>
    private static void NoSwitchedOnDisplays(JsonNode? tiling)
    {
        static IEnumerable<KeyValuePair<string, JsonNode?>> Named(JsonNode? node, string name) =>
            (node as JsonObject)?.Where(pair => pair.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? [];
        foreach (var displays in Named(tiling, "Displays").Select(pair => pair.Value).OfType<JsonObject>())
            foreach (var display in displays.Select(pair => pair.Value).OfType<JsonObject>())
                foreach (var key in Named(display, "Enabled").Select(pair => pair.Key).ToList()) display.Remove(key);
    }

    /// <summary>The recordings folder, the capture folder and the calendar link decide where microphone audio and screen pictures go and what the dock fetches, and the excluded folders what search hides: a restore never takes them from a backup.</summary>
    private static void NoChosenPlaces(System.Text.Json.Nodes.JsonNode node)
    {
        if (node is System.Text.Json.Nodes.JsonObject obj)
        {
            foreach (var key in obj.Select(p => p.Key).ToList())
            {
                if (key.Equals("MemoFolder", StringComparison.OrdinalIgnoreCase) || key.Equals("CalendarFeedUrl", StringComparison.OrdinalIgnoreCase)
                    || key.Equals("SaveFolder", StringComparison.OrdinalIgnoreCase) // where captures are written
                    || key.Equals("HolidayCountry", StringComparison.OrdinalIgnoreCase)) obj[key] = null; // a country makes the dock ask a server
                else if (key.Equals("OwnIndex", StringComparison.OrdinalIgnoreCase)) obj.Remove(key); // it reads every file name of this PC
                else if (key.Equals("ExcludedFolders", StringComparison.OrdinalIgnoreCase)) obj.Remove(key); // another PC's would hide files here
                else if (key.Equals("KeepHistory", StringComparison.OrdinalIgnoreCase)) obj.Remove(key); // it writes down what is searched
                else if (key.Equals("Weekly", StringComparison.OrdinalIgnoreCase)) obj.Remove(key); // it runs WinGet by itself
                else if (obj[key] is { } child) NoChosenPlaces(child);
            }
        }
        else if (node is System.Text.Json.Nodes.JsonArray array)
            foreach (var child in array.OfType<System.Text.Json.Nodes.JsonNode>()) NoChosenPlaces(child);
    }

    /// <summary>
    /// A backup somebody else made must not point the dock at a server: opening or only probing such a path contacts it and offers
    /// this user's sign-in hash. The rule is for every text value of every file, whatever its name. Where this PC has a value in the
    /// same place it goes in, else the value is dropped and the default applies.
    /// </summary>
    private static void RefuseNetworkPaths(JsonNode node, JsonNode? mine)
    {
        if (node is JsonObject obj)
        {
            foreach (var key in obj.Select(p => p.Key).ToList())
            {
                var own = (mine as JsonObject)?[key];
                if (Text(obj[key]) is { } text)
                {
                    var safe = Safe(key, text, Text(own));
                    if (safe == text) continue;
                    if (safe is not null) obj[key] = safe;
                    else if (own is not null) obj[key] = own.DeepClone();
                    else obj.Remove(key);
                }
                else if (obj[key] is { } child) RefuseNetworkPaths(child, own);
            }
        }
        else if (node is JsonArray array)
        {
            var own = ByIdentity(mine as JsonArray);
            for (var i = array.Count - 1; i >= 0; i--)
            {
                if (Text(array[i]) is { } text) { if (Safe("", text) != text) array.RemoveAt(i); }
                else if (array[i] is { } child)
                    RefuseNetworkPaths(child, Identity(child) is { } id && own.TryGetValue(id, out var same) && same.Count > 0 ? same.Peek() : null);
            }
        }
    }

    /// <summary>What people type and nothing opens: it may well begin with two slashes.</summary>
    private static readonly string[] TypedText = ["Note", "Text", "RamadanDua", "Name", "Folder"];

    /// <summary>The part of a restored value that may stay, or null for none of it.</summary>
    private static string? Safe(string key, string text, string? own = null)
    {
        if (TypedText.Contains(key, StringComparer.OrdinalIgnoreCase)) return text;
        if (key.Equals("apps", StringComparison.OrdinalIgnoreCase))
        {
            // The desktop app launcher keeps one target per line and opens it on a click, so each line is judged like a pin.
            // A line this PC's list has too brings nothing new.
            var lines = text.Split('\n');
            var mine = own?.Split('\n') ?? [];
            var allowed = lines.Where(line => mine.Contains(line) || !IsNetworkTarget(line) && ShortcutPolicy.Allowed(line)).ToArray();
            return allowed.Length == lines.Length ? text : allowed.Length == 0 ? null : string.Join('\n', allowed);
        }
        return text.Split('\n').Any(IsNetworkTarget) ? null : text;
    }

    /// <summary>A display or other device name (\\.\DISPLAY1, \\?\DISPLAY#...): one part behind the device prefix, so no server can be named in it.</summary>
    private static readonly Regex DeviceName = new(@"^\\\\[.?]\\[^\\/]+$", RegexOptions.CultureInvariant);

    private static bool IsNetworkTarget(string line)
    {
        line = line.Trim();
        if (DeviceName.IsMatch(line)) return false;
        return ShortcutPolicy.IsNetworkPath(line) || line.StartsWith(@"\??\", StringComparison.Ordinal) // the same in the form of the Windows kernel
            || Uri.TryCreate(line, UriKind.Absolute, out var uri) && uri.IsUnc; // file://server/share too
    }

    /// <summary>
    /// A backup somebody else made must not switch lyrics on (they send song names to LRCLIB), skip the question about it, or set the
    /// LRCLIB app id: those three keep the value this PC has (a PC with no settings yet starts with lyrics off and not asked).
    /// </summary>
    internal static byte[] KeepLocalLyricsChoices(byte[] bytes, string directory)
    {
        if (System.Text.Json.Nodes.JsonNode.Parse(bytes) is not System.Text.Json.Nodes.JsonObject root) return bytes;
        bool shown = false, asked = false;
        string? appId = null;
        try
        {
            var localPath = Path.Combine(directory, "feature-settings.json");
            if (File.Exists(localPath) && System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(localPath)) is System.Text.Json.Nodes.JsonObject local)
            {
                // A file that already exists and does not say: lyrics on and asked (how every older version behaved).
                shown = local.FirstOrDefault(p => p.Key.Equals("ShowLyrics", StringComparison.OrdinalIgnoreCase)).Value is not { } s || s.GetValueKind() != JsonValueKind.False;
                asked = local.FirstOrDefault(p => p.Key.Equals("LyricsAsked", StringComparison.OrdinalIgnoreCase)).Value is not { } a || a.GetValueKind() != JsonValueKind.False;
                appId = local.FirstOrDefault(p => p.Key.Equals("LrclibAppId", StringComparison.OrdinalIgnoreCase)).Value?.GetValueKind() == JsonValueKind.String
                    ? local.First(p => p.Key.Equals("LrclibAppId", StringComparison.OrdinalIgnoreCase)).Value!.GetValue<string>() : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { shown = asked = false; appId = null; }
        foreach (var key in root.Select(p => p.Key).Where(k => k.Equals("ShowLyrics", StringComparison.OrdinalIgnoreCase) || k.Equals("LyricsAsked", StringComparison.OrdinalIgnoreCase) || k.Equals("LrclibAppId", StringComparison.OrdinalIgnoreCase)).ToList())
            root.Remove(key);
        root["ShowLyrics"] = shown && asked;
        root["LyricsAsked"] = asked;
        root["LrclibAppId"] = appId ?? "";
        return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static bool IsAppList(string fileName) =>
        fileName is "hidden-apps.json" or "app-categories.json" or "wallpaper-library.json" or "desktop-shelves.json";

    private const string ProfileToken = "%USERPROFILE%";

    /// <summary>
    /// Hidden apps, chosen categories, the wallpaper library and the desktop shelves. A backup holds their paths without the user name (the profile folder
    /// as %USERPROFILE%; any other path that names a user is left out). A restore accepts only the expected shape.
    /// </summary>
    private static byte[] AppList(string fileName, byte[] bytes, bool exporting)
    {
        Func<string?, string?> path = exporting ? WithoutUserName : OfThisUser;
        JsonNode result = (fileName, Parse(fileName, bytes)) switch
        {
            ("hidden-apps.json", JsonArray ids) => new JsonArray(ids.Select(id => path(Text(id))).Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()),
            // A shelf this build does not know is dropped, as is an app whose id names a user.
            ("app-categories.json", JsonObject choices) => new JsonObject(choices
                .Where(c => AppCategories.Order.Contains(Text(c.Value)) && path(c.Key) is not null)
                .Select(c => KeyValuePair.Create(path(c.Key)!, (JsonNode?)JsonValue.Create(Text(c.Value))))
                .DistinctBy(c => c.Key, StringComparer.OrdinalIgnoreCase)),
            ("wallpaper-library.json", JsonObject library) => Videos(library, path, exporting),
            ("desktop-shelves.json", JsonObject layout) => Shelves(layout, path),
            _ => throw new InvalidDataException(fileName + " does not have the expected shape.")
        };
        return Bytes(result);
    }

    /// <summary>The library's file paths. A restore drops a video that is not on a local drive: probing a share contacts its host.</summary>
    private static JsonObject Videos(JsonObject library, Func<string?, string?> path, bool exporting)
    {
        string? Safe(JsonNode? value) => path(Text(value)) is { } safe && (exporting || ShortcutPolicy.IsLocalFullPath(safe)) ? safe : null;

        if (library["Videos"] is JsonArray list)
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] is JsonObject video && Safe(video["Path"]) is { } safe) video["Path"] = safe;
                else list.RemoveAt(i);
            }
        if (library["PreviousMainPath"] is { } previous) library["PreviousMainPath"] = Safe(previous);
        return library;
    }

    /// <summary>
    /// The desktop shelves. A folder view is a folder path: it never travels and is never taken from a backup, this PC's own stay.
    /// A shortcut to a file goes like the paths above; a web address is no path and goes as it is.
    /// </summary>
    private static JsonObject Shelves(JsonObject layout, Func<string?, string?> path)
    {
        const string Bad = "desktop-shelves.json does not have the expected shape.";
        if (layout["Shelves"] is not JsonArray shelves) throw new InvalidDataException(Bad);
        foreach (var shelf in shelves.OfType<JsonObject>())
        {
            shelf.Remove("FolderViews");
            if (shelf["Links"] is not JsonArray links) continue;
            for (var i = links.Count - 1; i >= 0; i--)
            {
                var link = links[i] as JsonObject;
                var target = Text(link?["Target"]);
                if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") continue;
                if (link is not null && path(target) is { } safe) link["Target"] = safe;
                else links.RemoveAt(i);
            }
        }
        // What the app could not read back must not take the place of a good layout.
        try { layout.Deserialize<DesktopWidgets.ShelfLayout>(); }
        catch (JsonException ex) { throw new InvalidDataException(Bad, ex); }
        return layout;
    }

    internal static string? WithoutUserName(string? value)
    {
        if (value is null) return null;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 0 && value.StartsWith(profile + @"\", StringComparison.OrdinalIgnoreCase)) value = ProfileToken + value[profile.Length..];
        var parts = value.Split('\\', '/');
        string[] names = [Environment.UserName, Path.GetFileName(profile)];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i] == ProfileToken) continue;
            // In a path the name counts inside a longer folder or file name too ("Videos of ..."); an id without a separator is not a path.
            if (names.Any(name => parts[i].Equals(name, StringComparison.OrdinalIgnoreCase)
                    || parts.Length > 1 && name.Length >= 3 && parts[i].Contains(name, StringComparison.OrdinalIgnoreCase)))
                return null;
            if (i > 0 && parts[i - 1].Equals("Users", StringComparison.OrdinalIgnoreCase) && !parts[i].Equals("Public", StringComparison.OrdinalIgnoreCase))
                return null;
        }
        return value;
    }

    internal static string? OfThisUser(string? value) => value?.StartsWith(ProfileToken + @"\", StringComparison.OrdinalIgnoreCase) == true
        ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + value[ProfileToken.Length..]
        : value;

    /// <summary>
    /// The one rule for this PC's own values: whatever the lists here take from them (left out of a backup, or refused by a restore)
    /// stays as this PC has it. It is found by putting the local file through both and comparing, so a key added to a list later is
    /// kept too.
    /// </summary>
    private static byte[] KeepLocal(string fileName, byte[] restored, byte[]? local)
    {
        if (local is null) return restored;
        try
        {
            using var source = new MemoryStream(local);
            var exported = Exported(source, fileName);
            var target = Parse(fileName, restored);
            Keep(target, Parse(fileName, local), Parse(fileName, exported), Parse(fileName, Cleaned(fileName, exported)));
            return target is null ? restored : Bytes(target);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            // A damaged local file holds nothing that can be picked out; the restore still copies it to backup-before-restore.
            AppLog.Write($"A restore could not keep the local values of {fileName}: {ex.Message}");
            return restored;
        }
    }

    /// <summary>The dock reads a file an editor saved with a byte order mark; the JSON parser for bytes does not.</summary>
    internal static byte[] WithoutByteOrderMark(byte[] bytes) => bytes is [0xEF, 0xBB, 0xBF, ..] ? bytes[3..] : bytes;

    /// <summary>This PC's file to take a value from where the backup's is refused; null when there is none or it is damaged.</summary>
    private static JsonNode? Own(byte[]? local)
    {
        // A name given twice is refused here, not later where it would look like the backup's fault.
        try { return local is null ? null : JsonNode.Parse(local, null, new JsonDocumentOptions { AllowDuplicateProperties = false }); }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Puts into <paramref name="to"/> what <paramref name="mine"/> has and <paramref name="left"/> (mine after a backup and a restore)
    /// has lost. <paramref name="sent"/> is mine after the backup only: what is gone there already is private.
    /// </summary>
    private static void Keep(JsonNode? to, JsonNode? mine, JsonNode? sent, JsonNode? left)
    {
        if (to is JsonObject into && mine is JsonObject own)
        {
            foreach (var (key, value) in own)
            {
                var kept = (left as JsonObject)?[key];
                if (JsonNode.DeepEquals(value, kept)) continue;   // a backup carries this, so what the backup says stands
                var now = into[key];
                var inBackup = (sent as JsonObject)?[key];
                // Private as a whole (a to-do list, a note, a tray rule by path): this PC's, also when the backup still carries one,
                // as every backup of 1.1.x does. What only a restore refuses (a network place) fills a gap, no more.
                if (inBackup is null && value is not JsonObject && !Empty(value) || Empty(now) && Empty(kept)) into[key] = value?.DeepClone();
                else if (now is null && value is JsonObject)
                {
                    // The backup has no such object: what is private goes into a new one. A backup without widget settings means
                    // the default widgets, not that the note may go.
                    var made = key == "Widgets" ? JsonSerializer.SerializeToNode(WidgetSettings.Default)! : new JsonObject();
                    into[key] = made;
                    Keep(made, value, inBackup, kept);
                    if (made is JsonObject { Count: 0 }) into.Remove(key);
                }
                else Keep(now, value, inBackup, kept);
            }
        }
        else if (to is JsonArray list && mine is JsonArray items)
        {
            // Entries are matched by id (a desktop widget), else by target and name. One that the backup does not have is gone,
            // unless a restore would have refused it.
            var lost = ByIdentity(left as JsonArray);
            var carried = ByIdentity(sent as JsonArray);
            var present = ByIdentity(list);
            for (var i = 0; i < items.Count; i++)
            {
                if (Identity(items[i]) is not { } id) continue;
                var kept = lost.TryGetValue(id, out var keptQueue) && keptQueue.TryDequeue(out var k) ? k : null;
                var inBackup = carried.TryGetValue(id, out var sentQueue) && sentQueue.TryDequeue(out var s) ? s : null;
                var now = present.TryGetValue(id, out var nowQueue) && nowQueue.TryDequeue(out var n) ? n : null;
                if (kept is null) { if (now is null) list.Insert(Math.Min(i, list.Count), items[i]!.DeepClone()); }
                else if (!JsonNode.DeepEquals(items[i], kept)) Keep(now, items[i], inBackup, kept);
            }
        }
    }

    private static Dictionary<string, Queue<JsonNode>> ByIdentity(JsonArray? items) => (items ?? [])
        .Where(item => Identity(item) is not null)
        .GroupBy(item => Identity(item)!, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => new Queue<JsonNode>(group!), StringComparer.OrdinalIgnoreCase);

    private static string? Identity(JsonNode? item) => item is JsonObject o
        ? Text(o["Id"]) ?? (Text(o["Target"]) is { } target ? target + "\n" + Text(o["Name"]) : Text(o["Name"]))
            ?? Text(o["App"]) ?? (Text(o["Folder"]) is { } folder ? "folder\n" + folder : null) // an entry of the app screen
        : Text(item);

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool Empty(JsonNode? node) => node is null or JsonArray { Count: 0 } or JsonObject { Count: 0 } || Text(node) is { Length: 0 };

    private static byte[] Bytes(JsonNode node) => System.Text.Encoding.UTF8.GetBytes(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    /// <summary>Restores a backup into <paramref name="directory"/>; see <see cref="Restore"/>.</summary>
    public static int Import(string directory, string zipPath) => Restore(directory, Read(zipPath)).Count;

    /// <summary>Restores a backup and restarts the dock. When the restart is refused the restore is undone: the dock stays open and saves as before.</summary>
    internal static bool ImportAndRestart(string directory, string zipPath, Func<bool> restart)
    {
        var attempt = Restore(directory, Read(zipPath));
        if (restart()) return true;
        attempt.Undo();
        return false;
    }

    /// <summary>The settings files of a backup zip, by name, as they are in it.</summary>
    private static Dictionary<string, byte[]> Read(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var files = new Dictionary<string, byte[]>();
        foreach (var name in Files)
        {
            var entry = zip.GetEntry(name);
            if (entry is null) continue;
            if (zip.Entries.Count(item => item.FullName == name) != 1)
                throw new InvalidDataException("A settings file occurs more than once.");
            if (entry.Length > 8 * 1024 * 1024) throw new InvalidDataException("A settings file is too large.");
            using var stream = entry.Open();
            var bytes = new byte[(int)entry.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("A settings file exceeds its declared size.");
            files[name] = bytes;
        }
        return files;
    }

    /// <summary>
    /// Whether the loader of the file's owner reads it. One the loader turns down would be read as all defaults at the next start, so
    /// a restore does not write it. A field a newer version added is skipped by every loader and is no reason.
    /// </summary>
    private static bool Loads(string fileName, byte[] bytes)
    {
        var json = System.Text.Encoding.UTF8.GetString(bytes);
        try
        {
            return fileName switch
            {
                "settings.json" => Preferences.Parse(json) is not null,
                "feature-settings.json" => DockSettingsStore.Parse(json) is not null,
                "desktop-widgets.json" => DesktopWidgets.DeskStore.Parse(json) is not null,
                "desktop-shelves.json" => DesktopWidgets.DeskShelfStore.Parse(json) is not null,
                "launchpad.json" => LaunchStore.Parse(json, out _),
                "wallpaper-library.json" => WallpaperLibrary.Parse(json) is not null,
                _ => true // hidden apps and categories: AppList has already made the only shape their loaders take
            };
        }
        // Whatever a loader throws on a file from outside means the same: it cannot read it.
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Write($"A restore: {fileName} cannot be loaded ({ex.GetType().Name})");
            return false;
        }
    }

    /// <summary>
    /// The restore itself, for a set of files of a backup by name (other names are ignored). Each one is checked and cleaned before
    /// anything is replaced; then all are replaced or none (<see cref="RestoreAttempt"/>), and nothing saves over them.
    /// </summary>
    internal static RestoreAttempt Restore(string directory, IReadOnlyDictionary<string, byte[]> files)
    {
        // Check every file is valid JSON before anything is replaced.
        var contents = new List<(string Name, byte[] Bytes)>();
        foreach (var name in Files)
        {
            if (!files.TryGetValue(name, out var bytes)) continue;
            using var _ = JsonDocument.Parse(bytes);
            var localPath = Path.Combine(directory, name);
            // A local file that cannot be read stops the restore here: replacing it would lose its private values.
            var local = File.Exists(localPath) ? WithoutByteOrderMark(File.ReadAllBytes(localPath)) : null;
            // A backup is shared between people: it must never bring a command line, a script or a server's path into the dock.
            byte[] cleaned;
            try { cleaned = Cleaned(name, bytes, Own(local)); }
            catch (ArgumentException ex) { throw new InvalidDataException(name + " holds a setting twice.", ex); }
            if (name == "feature-settings.json") cleaned = KeepLocalLyricsChoices(cleaned, directory);
            var final = KeepLocal(name, cleaned, local);
            // A value only this PC's file holds can be what its loader turns down. That file does not load as it is, so nothing is
            // carried over from it (it stays in backup-before-restore) and a good backup still restores.
            if (local is not null && !Loads(name, final) && !Loads(name, local)) final = cleaned;
            if (!Loads(name, final)) throw new InvalidDataException(name + " cannot be loaded.");
            contents.Add((name, final));
        }
        if (contents.Count == 0) throw new InvalidDataException("This file holds no Dockhaven settings.");
        return RestoreAttempt.Replace(directory, contents);
    }
}
