using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using Dockhaven.Files;
using Dockhaven.Services;

namespace Dockhaven;

internal sealed class Preferences
{
    internal const string AppName = "Dockhaven";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovalKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    internal static readonly string PathOnDisk = Path.Combine(Dockhaven.Services.DataFolder.Root, "settings.json");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public string Screen { get; set; } = "primary";
    public string KeyboardStartDisplay { get; set; } = "active";
    public Dictionary<string, MonitorDock> MonitorDocks { get; set; } = [];
    public Dictionary<string, AppWindowRule> WindowRules { get; set; } = [];
    public Dictionary<string, string> StartPins { get; set; } = [];
    public string ClipboardExcludedApps { get; set; } = "";
    public Edge Edge { get; set; }
    public int Size { get; set; } = 42;
    public bool Arabic { get; set; }
    public bool Glass { get; set; } = true;
    /// <summary>
    /// Install new releases without asking. On by default (the owner asked for automatic install for every install); a saved "false" stays
    /// off. The installer is not code-signed (see SECURITY.md, "Updates").
    /// </summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Tell the user once when a new release appears (on by default).</summary>
    public bool UpdateNotify { get; set; } = true;
    /// <summary>Newest release already announced, so each one is announced once.</summary>
    public string NotifiedUpdate { get; set; } = "";
    /// <summary>12-hour clock instead of 24-hour; held in TimeFormat so every clock and prayer time reads it.</summary>
    public bool Hour12 { get => TimeFormat.Use12; set => TimeFormat.Use12 = value; }
    /// <summary>0 = each widget's own date, 1 = 02/12/2026, 2 = 2026-12-02, 3 = long date with the year.</summary>
    public int DateStyle { get => TimeFormat.DateStyle; set => TimeFormat.DateStyle = Math.Clamp(value, 0, 3); }
    public int ClockStyle { get => TimeFormat.ClockStyle; set => TimeFormat.ClockStyle = ClockLayout.ClampStyle(value); }
    public string ClockCity { get => TimeFormat.ClockCity; set => TimeFormat.ClockCity = value; }
    /// <summary>Days to add to the Hijri date (-2 to 2) to match the local moon sighting.</summary>
    public int HijriAdjust { get; set; }
    internal const TransferEngine DefaultTransferEngine = TransferEngine.Auto;
    /// <summary>"Classic" uses SHFileOperation. "Auto" tries the newer COM engine for richer progress.</summary>
    [JsonConverter(typeof(TransferEngineConverter))]
    public TransferEngine TransferEngine { get; set; } = DefaultTransferEngine;
    public bool PrayerReminder { get; set; } = true;
    public int PrayerReminderMinutes { get; set; } = 10;
    public bool PrayerSound { get; set; } = true;
    public bool Genie { get; set; } = true;
    public bool Internet { get; set; } = true;
    /// <summary>
    /// Only in files up to 1.2.0: false means the dock ran compact only, with its pins here. Kept until the full dock has taken
    /// them over (<see cref="App.MovePins"/>), then never written again.
    /// </summary>
    [JsonPropertyName("AdvancedDock"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? OldAdvancedDock { get; set; }
    public bool ReplaceTaskbar { get; set; }
    public bool RunningApps { get; set; } = true;
    public bool AutoHide { get; set; }
    public string Effects { get; set; } = "off";
    public string PrayerCity { get; set; } = "Baghdad";
    public string PrayerCountry { get; set; } = "Iraq";
    public CityResult? PrayerLocation { get; set; }
    public int PrayerMethod { get; set; } = 3;
    public bool PrayerHanafi { get; set; }
    /// <summary>Tray icon rules by icon GUID or program path (see TrayRules). Icons without a rule use TrayDefaultRule.</summary>
    public Dictionary<string, TrayRule> TrayRules { get; set; } = [];
    public TrayRule TrayDefaultRule { get; set; } = TrayRule.Show;
    /// <summary>The look of the running mark under a dock icon: dot (the old look), line, glow, one dot per window (up to 3) or none.</summary>
    public IndicatorStyle RunningIndicator { get; set; } = IndicatorStyle.Dot;
    /// <summary>Play the user's own azan recording (azan-custom.* in the data folder) instead of the built-in one.</summary>
    public bool AzanCustom { get; set; }
    /// <summary>Show up to three recently used programs that are closed, after the running apps. Off by default.</summary>
    public bool RecentAppsSection { get; set; }
    public List<string> RecentApps { get; set; } = [];
    /// <summary>What a middle-click, Shift+click, Ctrl+click and Alt+click on a dock icon do (Alt wins over Ctrl over Shift).</summary>
    public ClickAction ClickMiddle { get; set; } = ClickAction.NewWindow;
    public ClickAction ClickShift { get; set; } = ClickAction.NewWindow;
    public ClickAction ClickCtrl { get; set; } = ClickAction.Normal;
    public ClickAction ClickAlt { get; set; } = ClickAction.Normal;
    /// <summary>The one-time note "this app has only one window" was shown.</summary>
    public bool ClickSingleNoteShown { get; set; }
    /// <summary>Ramadan mode: time to iftar and imsak and the fasting day on the island. Off until the user says yes.</summary>
    public bool RamadanMode { get; set; }
    /// <summary>Imsak is this many minutes before Fajr (0 to 90).</summary>
    public int RamadanImsakMinutes { get; set; } = 10;
    /// <summary>A dua the user writes; shown in the island and the prayer card during Ramadan.</summary>
    public string RamadanDua { get; set; } = "";
    /// <summary>The Hijri year of the Ramadan the user was already asked about.</summary>
    public int RamadanAskedYear { get; set; }
    public List<Pin> Pins { get; set; } =
    [
        new("File Explorer", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")),
        new("Notepad", Path.Combine(Environment.SystemDirectory, "notepad.exe"))
    ];

    internal static Preferences Read(string? path = null)
    {
        path ??= PathOnDisk;
        try
        {
            if (!File.Exists(path)) return new();
            if (Parse(File.ReadAllText(path)) is { } prefs) return prefs;
            UnreadableFile.Keep(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.WriteLine(ex);
            UnreadableFile.Keep(path, ex);
        }
        return new();
    }

    /// <summary>Reads a settings file's text and repairs anything a hand-edited or partial file left null or out of range.</summary>
    internal static Preferences? Parse(string json)
    {
        if (JsonSerializer.Deserialize<Preferences>(json, JsonOptions) is not { } prefs) return null;
        prefs.Pins = prefs.Pins?.Where(p => p?.Target is { Length: > 0 } && p.Name is { Length: > 0 }).ToList() ?? [];
        prefs.Size = Math.Clamp(prefs.Size, 26, 70);
        prefs.Screen ??= "primary";
        prefs.MonitorDocks ??= [];
        prefs.StartPins ??= [];
        prefs.ClipboardExcludedApps ??= "";
        // A hand-edited file may hold null or empty rules; those mean nothing and are dropped.
        prefs.WindowRules = Services.AppRules.Clean(prefs.WindowRules);
        if (!Enum.IsDefined(prefs.Edge)) prefs.Edge = Edge.Bottom;
        // A null city or country in the file would crash the prayer reminder at startup; keep the defaults instead.
        prefs.PrayerCity = string.IsNullOrWhiteSpace(prefs.PrayerCity) ? "Baghdad" : prefs.PrayerCity.Trim();
        prefs.PrayerCountry = prefs.PrayerCountry?.Trim() ?? "";
        prefs.PrayerLocation = CityResult.Clean(prefs.PrayerLocation);
        prefs.ClickMiddle = Services.DockClickActions.Safe(prefs.ClickMiddle);
        prefs.ClickShift = Services.DockClickActions.Safe(prefs.ClickShift);
        prefs.ClickCtrl = Services.DockClickActions.Safe(prefs.ClickCtrl);
        prefs.ClickAlt = Services.DockClickActions.Safe(prefs.ClickAlt);
        prefs.TrayRules = Services.TrayRules.Clean(prefs.TrayRules);
        prefs.TrayDefaultRule = Services.TrayRules.Safe(prefs.TrayDefaultRule);
        prefs.RunningIndicator = Services.DockLayoutKit.Safe(prefs.RunningIndicator);
        prefs.RecentApps = Services.RecentApps.Clean(prefs.RecentApps);
        prefs.RamadanImsakMinutes = Math.Clamp(prefs.RamadanImsakMinutes, 0, 90);
        prefs.RamadanDua = Services.RamadanMode.CleanDua(prefs.RamadanDua);
        // Replacing the taskbar always started the full dock, whatever the file said about the compact one.
        if (prefs.OldAdvancedDock != false || prefs.ReplaceTaskbar) prefs.OldAdvancedDock = null;
        return prefs;
    }

    internal void Save(string? path = null)
    {
        path ??= PathOnDisk;
        // Thrown, so the callers say what they say for any failed save: the change applies until Dockhaven exits.
        if (UnreadableFile.Holds(path)) throw new IOException("settings.json could not be read, so it is not saved over.");
        if (RestoredFiles.Keeps(path)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temporary, path, overwrite: true);
    }

    internal static bool StartsAtLogin()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovalKey);
        var disabled = approved?.GetValue(AppName) is byte[] { Length: > 0 } status && (status[0] & 1) != 0;
        return !disabled && IsCurrentStartupCommand(key?.GetValue(AppName) as string, AppInstallation.LaunchPath);
    }

    internal static void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovalKey, writable: true);
            approved?.DeleteValue(AppName, throwOnMissingValue: false);
            key.SetValue(AppName, $"\"{AppInstallation.LaunchPath}\"");
        }
        else
        {
            key.DeleteValue(AppName, throwOnMissingValue: false);
        }
    }

    internal static void MoveInstalledStartup(string oldExecutable, string stub)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovalKey);
        var status = approved?.GetValue(AppName) as byte[];
        var command = key?.GetValue(AppName) as string;
        if (MigratedStartupCommand(command, status, oldExecutable, stub) is { } replacement)
            key?.SetValue(AppName, replacement);
    }

    internal static string? MigratedStartupCommand(string? command, byte[]? approval, string oldExecutable, string stub) =>
        IsCurrentStartupCommand(command, oldExecutable) && (approval is not { Length: > 0 } || (approval[0] & 1) == 0)
            ? $"\"{stub}\"" : null;

    internal static bool IsCurrentStartupCommand(string? command, string? path) =>
        !string.IsNullOrEmpty(path) &&
        ($"\"{path}\"".Equals(command, StringComparison.OrdinalIgnoreCase) ||
         $"\"{path}\" --startup".Equals(command, StringComparison.OrdinalIgnoreCase));

    internal static void RemoveInstalledStartup(string stub, string current)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        var command = key?.GetValue(AppName) as string;
        if (IsCurrentStartupCommand(command, stub) || IsCurrentStartupCommand(command, current))
            key?.DeleteValue(AppName, throwOnMissingValue: false);
    }
}

internal sealed class TransferEngineConverter : JsonConverter<TransferEngine>
{
    public override TransferEngine Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && Enum.TryParse<TransferEngine>(reader.GetString(), ignoreCase: true, out var engine)
            && Enum.IsDefined(engine))
            return engine;
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number) && Enum.IsDefined((TransferEngine)number))
            return (TransferEngine)number;
        reader.Skip();
        return Preferences.DefaultTransferEngine;
    }

    public override void Write(Utf8JsonWriter writer, TransferEngine value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

internal sealed record Pin(string Name, string Target);
/// <summary>
/// What the user set for one app. Display and Maximize are the older placement rule (an empty Display means "no placement");
/// files written before the other fields existed load with them off.
/// </summary>
internal sealed record AppWindowRule(string Display = "", bool Maximize = false, bool HideFromDock = false, bool AutoHideInFront = false)
{
    /// <summary>How visible the app's windows are, in percent; 0 leaves them as they are.</summary>
    public int Opacity { get; init; }
    public bool OnTop { get; init; }
    /// <summary>Tiling leaves the app's windows alone.</summary>
    public bool Float { get; init; }
    /// <summary>Where a new window of the app is put. <see cref="Maximize"/> goes before it.</summary>
    public Services.AppWindowPosition? Position { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => string.IsNullOrEmpty(Display) && !Maximize && !HideFromDock && !AutoHideInFront
        && Opacity == 0 && !OnTop && !Float && Position is null;
}
/// <summary>The dock of one extra display. AutoHide: null follows the main dock's setting, true/false is this display's own.</summary>
internal sealed record MonitorDock(Edge Edge, int Size, List<Pin> Pins, bool PinsOnly = false, bool? AutoHide = null)
{
    /// <summary>Whether this display's dock hides itself: its own choice, else the main dock's.</summary>
    internal static bool EffectiveAutoHide(MonitorDock? profile, bool mainAutoHide) => profile?.AutoHide ?? mainAutoHide;
}
