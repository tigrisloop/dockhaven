namespace Dockhaven.Models;

public enum DockPosition
{
    Left,
    Center,
    Right
}

public enum AppTheme { Dark, Light }
/// <summary>
/// One line per language: its ISO code (the texts are Assets/Lang/&lt;code&gt;.json), its own name, and whether it is written right to left.
/// <see cref="Culture"/> is the .NET culture for numbers and dates when it differs from the code.
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class LanguageAttribute(string code, string name) : Attribute
{
    public string Code { get; } = code;
    public string Name { get; } = name;
    public bool Rtl { get; init; }
    public string? Culture { get; init; }
    /// <summary>True for the language whose texts are written in the code (English) and has no JSON file.</summary>
    public bool BuiltIn { get; init; }
}

/// <summary>
/// The interface languages. Settings saves the member NAME (as text), so the order does not matter, but never rename a member
/// and add new languages at the end. A new language is one JSON file in Assets/Lang plus one member here with its [Language] line.
/// </summary>
public enum AppLanguage
{
    [Language("tr", "Türkçe", Culture = "tr-TR")] Turkish,
    [Language("en", "English", Culture = "en-US", BuiltIn = true)] English,
    [Language("ar", "العربية", Culture = "ar-IQ", Rtl = true)] Arabic,
    [Language("es", "Español")] Spanish,
    [Language("fr", "Français")] French,
    [Language("de", "Deutsch")] German,
    [Language("ru", "Русский")] Russian,
    [Language("fa", "فارسی", Rtl = true)] Persian,
    [Language("ur", "اردو", Rtl = true)] Urdu,
    [Language("hi", "हिन्दी")] Hindi,
    [Language("id", "Bahasa Indonesia")] Indonesian,
    [Language("zh", "中文")] Chinese,
    [Language("pt", "Português")] Portuguese,
    [Language("ja", "日本語")] Japanese,
    [Language("ko", "한국어")] Korean,
    [Language("zh-TW", "繁體中文")] ChineseTraditional,
    [Language("it", "Italiano")] Italian,
    [Language("nl", "Nederlands")] Dutch,
    [Language("pl", "Polski")] Polish,
    [Language("uk", "Українська")] Ukrainian,
    [Language("vi", "Tiếng Việt")] Vietnamese,
    [Language("th", "ไทย")] Thai,
    [Language("he", "עברית", Rtl = true)] Hebrew,
    [Language("ms", "Bahasa Melayu")] Malay,
    [Language("bn", "বাংলা")] Bengali,
    [Language("ta", "தமிழ்")] Tamil,
    [Language("sv", "Svenska")] Swedish,
    [Language("da", "Dansk")] Danish,
    [Language("nb", "Norsk bokmål")] NorwegianBokmal,
    [Language("fi", "Suomi")] Finnish,
    [Language("cs", "Čeština")] Czech,
    [Language("sk", "Slovenčina")] Slovak,
    [Language("ro", "Română")] Romanian,
    [Language("hu", "Magyar")] Hungarian,
    [Language("el", "Ελληνικά")] Greek,
    [Language("bg", "Български")] Bulgarian,
    [Language("hr", "Hrvatski")] Croatian,
    [Language("sr-Latn", "Srpski")] SerbianLatin,
    [Language("sl", "Slovenščina")] Slovenian,
    [Language("lt", "Lietuvių")] Lithuanian
}
public enum AutoHideMode { Disabled, Smart, Always }

/// <summary>The screen edge the dock stands on.</summary>
public enum DockEdge { Bottom, Top, Left, Right }

/// <summary>Where the widget tiles live: their own strip at the top, or inside the dock left or right of the apps.</summary>
public enum WidgetPlacement { TopBar, DockLeft, DockRight }
public enum RunningAppsPlacement { AfterPins, BeforePins, AfterTools, End }

/// <summary>A shortcut the user added to the dock: an app, a file, a folder or a web address.</summary>
public sealed record DockShortcut(string Name, string Target, string? Arguments = null);

public sealed record DockSettings(
    DockPosition Position = DockPosition.Center,
    IReadOnlyList<string>? PinOrder = null,
    AppTheme Theme = AppTheme.Dark,
    AppLanguage Language = AppLanguage.English,
    bool AnimationsEnabled = true,
    bool GenieEffectEnabled = true,
    bool HideDesktopIcons = false,
    bool TopBarPeek = true,
    bool PreviewsEnabled = true,
    bool NotificationBadgesEnabled = true,
    AutoHideMode AutoHide = AutoHideMode.Disabled,
    double SurfaceOpacity = 0.72,
    WidgetSettings? Widgets = null,
    IReadOnlyList<DockShortcut>? Shortcuts = null,
    WidgetPlacement WidgetPlacement = WidgetPlacement.DockRight,
    DockEdge Edge = DockEdge.Bottom,
    string Style = "glass",
    bool DockHud = true,
    bool ClaudeActivity = true,
    bool Magnify = true,
    double MagnifyScale = 1.7,
    bool LowMemory = false,
    bool DockGlass = true,
    double DockScale = 1.25,
    int GenieMilliseconds = 480,
    string DockEffect = "off",
    bool CurrentDesktopOnly = true,
    IReadOnlyDictionary<string, string>? CustomIcons = null,
    bool DropOnDockItems = false,
    bool LiveDockGlass = true,
    bool UseWindowsStart = false,
    bool ShowRecentStartApps = false,
    bool BatterySaver = false,
    bool BatterySaverAuto = true,
    bool ShowLyrics = true,
    bool LiveWallpaper = false,
    string LiveWallpaperPath = "",
    string PrayerSkip = "Fajr,Asr,Isha",
    bool PrayerAzan = true,
    bool Island = false,
    bool AltTabSwitcher = false,
    string AltTabStyle = "flip",
    RunningAppsPlacement RunningAppsPlacement = RunningAppsPlacement.AfterPins,
    bool AiUsageAccess = false,
    // Glass quality: 0 Full glass, 1 Frosted, 2 Solid.
    int GlassQuality = 0,
    // Quick Search web keywords. Null: never changed, so the defaults (g, yt, w) apply; an empty list: the user removed them all.
    IReadOnlyList<Dockhaven.Services.WebKeyword>? WebKeywords = null,
    // Dark at night, light by day (sunrise and sunset at the saved city). Off by default.
    bool ThemeBySun = false,
    // The accent colour comes from the wallpaper (readable on the surface, 4.5:1). Off by default; Glass look only.
    bool AccentFromWallpaper = false,
    // Global shortcut Alt+Shift+T for "copy text from the screen". Off by default (it takes the key from other apps); the Quick Search command always works.
    bool ScreenTextHotkey = false,
    // Global shortcut Alt+Shift+C for the color picker. Off by default (it takes the key from other apps).
    bool ColorPickerHotkey = false,
    // Global shortcut Alt+Shift+Q for quiet mode. Off by default (it takes the key from other apps).
    bool QuietHotkey = false,
    // Standby screen: shortcut Alt+Shift+S (off), the display it opens on ("" = main), opening by itself when charging and idle (off), and keeping the screen on while charging (off).
    bool StandbyHotkey = false,
    string StandbyDisplay = "",
    bool StandbyAuto = false,
    bool StandbyKeepAwake = false,
    // A toast when a paired Bluetooth device connects (name, kind, battery). On by default; devices already connected at start are never announced.
    bool BluetoothToast = true,
    // Control Center cards: the order and which are hidden (edit mode in the panel). Null: the default layout.
    Dockhaven.Services.ControlCenterLayout? ControlCenterLayout = null,
    // Pinned folders that open as a grid card ("stack") or in File Explorer, by folder path. Null: every folder keeps the older list menu.
    IReadOnlyDictionary<string, Dockhaven.Services.FolderStackSetting>? FolderStacks = null,
    // Dock groups ("sub-docks"): the apps inside each group item. The group item itself is a pinned shortcut "dockhaven-group:<id>".
    IReadOnlyList<Dockhaven.Services.AppGroup>? AppGroups = null,
    // A wallpaper (video, picture or built-in scene) for a Windows virtual desktop: desktop id -> file. A desktop with no entry uses the normal wallpaper rules.
    IReadOnlyDictionary<string, string>? DesktopWallpapers = null,
    // Workspaces: named sets of programs with their windows' display and place. A workspace is pinned to the dock as "dockhaven-workspace:<id>". Null: none.
    IReadOnlyList<Dockhaven.Services.Workspace>? Workspaces = null,
    // Plugins the user enabled: the id and the hash of the exact plugin.json they agreed to (a changed file is off again). Null: none.
    IReadOnlyList<Dockhaven.Services.PluginApproval>? EnabledPlugins = null,
    // "Modern" app icons: a popular app or site shows its logo on a rounded tile. Off by default (Original). A custom icon always wins.
    bool ModernAppIcons = false,
    // The built-in macOS Big Sur icon pack for well-known programs. On by default; a custom icon always wins.
    bool MacIconPack = true,
    // Closing a window from the dock (preview card, "Close windows") plays it shrinking into its tile. Off by default; needs the genie effect.
    bool CloseAnimation = false,
    // Looks imported from theme files (colours only; checked again every time the settings load). Null: none.
    IReadOnlyList<Dockhaven.Services.ThemeFile>? CustomThemes = null,
    // Hot corners: hold the pointer in a screen corner to run an action. Off by default. Null: off.
    HotCornerSettings? HotCorners = null,
    // The accent follows the album art while music plays. Off by default; the wallpaper accent or the normal accent comes back when it stops.
    bool MusicTint = false,
    // Quick Search shows a strip with the weather, the music playing and the next prayer while the box is empty. Off by default.
    bool QuickSearchStrip = false,
    // A message when a device battery (laptop, Bluetooth) falls to this percent. 0 = off (default).
    int LowBatteryAlert = 0,
    // Smart Dock Profiles: named sets of the dock's own pins, chosen by hand or by display, Wi-Fi name or time of day. Off by default.
    DockProfileSettings? DockProfiles = null,
    // The Dockhaven MCP server (lets an AI app such as Claude control the dock, tool by tool). Off by default; every tool is off until switched on.
    Dockhaven.Services.Mcp.McpSettings? Mcp = null,
    // Ask AI about the window in front (Alt+Shift+A). Off by default; the key is kept apart in a DPAPI file, never here.
    Dockhaven.Services.Ai.AskAiSettings? AskAi = null,
    // Glass style "Lens": the dock edges bend what is behind them (pixel shader). Off by default ("Classic").
    Dockhaven.Services.LensSettings? GlassLens = null,
    // Lyrics ask once, on first use ("the song title and artist go to LRCLIB"). True for every file that already exists (its ShowLyrics stands); a new install starts with ShowLyrics off and this false.
    bool LyricsAsked = true,
    // The line being sung also shows in the island (instead of the artist) while music plays. Off by default.
    bool IslandLyric = false,
    // LRCLIB's optional public Lrclib-App-Id header (letters, digits, dot, dash, underscore). Empty by default; never an API key. Kept local: a backup does not carry it.
    string LrclibAppId = "",
    // Music card and music desktop widget: "card" (the cover), "vinyl" (a spinning record) or "cassette" (turning reels).
    string PlayerLook = "card",
    // How a window opens from, and closes into, its dock tile: genie, zoom, fade, slide, flip or ripple.
    string OpenAnimation = "genie",
    string CloseAnimationStyle = "genie",
    // Features of 1.2.1: one record each, in Models/Features. Null: the feature was never switched on.
    HotkeysSettings? Hotkeys = null,
    ShortcutSheetSettings? ShortcutSheet = null,
    NumberKeysSettings? NumberKeys = null,
    MarsSettings? Mars = null,
    WindowCommandsSettings? WindowCommands = null,
    DesktopRevealSettings? DesktopReveal = null,
    SlideBackSettings? SlideBack = null,
    AppNapSettings? AppNap = null,
    TilingSettings? Tiling = null,
    DisplayRestoreSettings? DisplayRestore = null,
    WindowTabsSettings? WindowTabs = null,
    PipSettings? Pip = null,
    FileSearchSettings? FileSearch = null,
    SnippetsSettings? Snippets = null,
    QuickSearchShelfSettings? QuickSearchShelf = null,
    UsageRankingSettings? UsageRanking = null,
    MouseToolsSettings? MouseTools = null,
    QuickLookSettings? QuickLook = null,
    CaptureSettings? Capture = null,
    RecordingSettings? Recording = null,
    CaptureHistorySettings? CaptureHistory = null,
    PresenterSettings? Presenter = null,
    AppUpdatesSettings? AppUpdates = null,
    AutomationsSettings? Automations = null,
    ScreenTimeSettings? ScreenTime = null,
    DeskShelvesSettings? DeskShelves = null,
    ScreenCornersSettings? ScreenCorners = null,
    AttentionBounceSettings? AttentionBounce = null,
    PanelModeSettings? PanelMode = null,
    CallsSettings? Calls = null,
    VisualizerSettings? Visualizer = null,
    SystemMonitorSettings? SystemMonitor = null,
    LiveActivitiesSettings? LiveActivities = null,
    FocusGuardSettings? FocusGuard = null,
    SettingsSyncSettings? SettingsSync = null,
    WhatsNewSettings? WhatsNew = null,
    QuickNoteSettings? QuickNote = null,
    ThemeGallerySettings? ThemeGallery = null)
{
    /// <summary>Animations as they really run: off while the battery saver is active or Windows' own "Animation effects" is off.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Animate => AnimationsEnabled && !Dockhaven.Services.PowerSaver.Active && System.Windows.SystemParameters.ClientAreaAnimation;

    [System.Text.Json.Serialization.JsonIgnore]
    public WidgetSettings WidgetOptions => Widgets ?? WidgetSettings.Default;
}
