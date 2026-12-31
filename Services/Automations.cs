using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>What a rule's trigger watches. <see cref="Resume"/> and <see cref="Session"/> are watched while any rule is on.</summary>
[Flags]
internal enum AutomationSource { None = 0, Clock = 1, Apps = 2, Display = 4, Focus = 8, Usb = 16, Prayer = 32, Resume = 64, Session = 128 }

/// <summary>What is true right now. A null value is "not read": the rules that need it keep what they knew.</summary>
internal sealed record AutomationReadings(DateTime Now, bool Clock = false, IReadOnlyCollection<string>? Displays = null, string? Wifi = null,
    int? Battery = null, Func<string, bool>? AppOpen = null, bool? Focusing = null, IReadOnlyDictionary<string, TimeSpan>? Prayers = null);

/// <summary>A rule that came due. <paramref name="Loop"/>: it came due too often and is held back.</summary>
internal sealed record AutomationFire(AutomationRule Rule, bool Loop);

/// <summary>One line of the log page: when, which rule, and a result code. Nothing else is kept.</summary>
internal sealed record AutomationRun(DateTime At, string Rule, string Result);

/// <summary>The fixed list of actions. Each returns a result code for the log.</summary>
internal interface IAutomationEffects
{
    string Profile(string name);
    string Theme(AppTheme theme);
    string Workspace(string id);
    string Volume(float level);
    string Awake(int? minutes);
    string Launch(string target);
}

/// <summary>
/// Automations: rules of the kind "when this happens, do that". Pure (no timers, no Windows calls). The settings file is untrusted, so
/// triggers, values and actions come from fixed lists, and a shortcut to open passes <see cref="ShortcutPolicy"/> when the file loads
/// and again when it runs. A rule from a backup arrives switched off.
/// </summary>
internal static class Automations
{
    internal const int MaxRules = 32;
    internal static readonly string[] Triggers = ["time", "app", "display", "wifi", "battery", "usb", "focus", "prayer"];
    internal static readonly string[] Actions = ["profile", "theme", "workspace", "volume", "awake", "open"];
    private static readonly Regex Id = new("^[0-9a-f]{8,32}$", RegexOptions.CultureInvariant);
    private static readonly Regex Battery = new("^(below|above):([1-9][0-9]?|100)$", RegexOptions.CultureInvariant);

    internal static string NewId() => Guid.NewGuid().ToString("N")[..12];

    internal static bool ValidValue(string trigger, string value) => value is { Length: > 0 and <= 1024 } && !value.Any(char.IsControl) && trigger switch
    {
        "time" => TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
        "app" => Workspaces.Acceptable(value),
        "display" => value.Length <= 400,
        "wifi" => value.Length <= 64,
        "battery" => Battery.IsMatch(value),
        "usb" => value is "any" or "storage" or "phone" or "audio",
        "focus" => value is "start" or "end",
        "prayer" => PrayerReminder.Prayers.Contains(value),
        _ => false
    };

    internal static bool ValidArgument(string action, string argument) => argument is { Length: > 0 and <= 1024 } && !argument.Any(char.IsControl) && action switch
    {
        "profile" => argument.Length <= 40,
        "theme" => argument is "dark" or "light",
        "workspace" => Workspaces.IsWorkspaceTarget(Workspaces.TargetFor(argument)),
        "volume" => int.TryParse(argument, NumberStyles.None, CultureInfo.InvariantCulture, out var percent) && percent <= 100,
        "awake" => argument is "off" or "0" or "30" or "60" or "120",
        "open" => Openable(argument),
        _ => false
    };

    /// <summary>A shortcut an automation may open by itself: what a pin may point to, without the dock's own commands (power, settings pages...).</summary>
    internal static bool Openable(string? target) =>
        target is { Length: > 0 and <= 1024 } && ShortcutPolicy.Allowed(target) && !QuickSearchActions.IsKnownTarget(target)
        && !target.StartsWith("dockhaven-", StringComparison.OrdinalIgnoreCase)
        && (!InstalledApp.IsShellTarget(target) || target.StartsWith(InstalledApp.ShellPrefix, StringComparison.OrdinalIgnoreCase));

    internal static AutomationsSettings Clean(AutomationsSettings settings)
    {
        if (settings.Rules is not { } rules) return settings;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var clean = rules.Where(r => r is { Id: not null, Trigger: not null, Value: not null, Action: not null, Argument: not null }
                && Id.IsMatch(r.Id) && ValidValue(r.Trigger, r.Value) && ValidArgument(r.Action, r.Argument) && seen.Add(r.Id))
            .Take(MaxRules)
            .Select(r => r with { Name = ThemeFile.CleanName(r.Name) ?? "Rule" })
            .ToArray();
        return clean.SequenceEqual(rules) ? settings : settings with { Rules = clean };
    }

    internal static IReadOnlyList<AutomationRule> Active(AutomationsSettings? settings) =>
        settings?.Clean().Rules?.Where(r => r.On).ToArray() ?? [];

    internal static AutomationSource SourceOf(string trigger) => trigger switch
    {
        "app" => AutomationSource.Apps,
        "display" => AutomationSource.Display,
        "focus" => AutomationSource.Focus,
        "usb" => AutomationSource.Usb,
        "prayer" => AutomationSource.Clock | AutomationSource.Prayer,
        _ => AutomationSource.Clock
    };

    /// <summary>The watchers these rules (switched on) need: nothing for none.</summary>
    internal static AutomationSource Needs(IReadOnlyList<AutomationRule> rules) => rules.Count == 0 ? AutomationSource.None
        : rules.Aggregate(AutomationSource.Resume | AutomationSource.Session, (all, rule) => all | SourceOf(rule.Trigger));

    /// <summary>The USB watcher has two users, the pop-ups and these rules: it runs while either wants it.</summary>
    internal static bool UsbWanted(bool banners, AutomationsSettings? settings) => banners || Active(settings).Any(r => r.Trigger == "usb");

    /// <summary>Sets the volume only when there is something to set it on.</summary>
    internal static string Volume(Func<bool> present, Action set)
    {
        if (!present()) return "failed";
        set();
        return "done";
    }

    internal static string Run(AutomationRule rule, IAutomationEffects effects)
    {
        // Checked again right before it happens, not only when the rule was saved.
        var argument = rule.Argument;
        if (!ValidArgument(rule.Action, argument)) return "notallowed";
        try
        {
            return rule.Action switch
            {
                "profile" => effects.Profile(argument),
                "theme" => effects.Theme(argument == "light" ? AppTheme.Light : AppTheme.Dark),
                "workspace" => effects.Workspace(argument),
                "volume" => effects.Volume(int.Parse(argument, CultureInfo.InvariantCulture) / 100f),
                "awake" => effects.Awake(argument == "off" ? null : int.Parse(argument, CultureInfo.InvariantCulture)),
                _ => effects.Launch(argument)
            };
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or COMException or IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"Automations: an action failed ({ex.GetType().Name}).");
            return "failed";
        }
    }

    /// <summary>
    /// For a restored backup: every rule arrives switched off. A rule that this PC (<paramref name="mine"/>) already has, unchanged in
    /// what it does, brings nothing new and stays as it is here. For a workspace rule that includes the programs its workspace starts:
    /// a restore or a sync can change the workspace under an unchanged rule.
    /// </summary>
    internal static void SwitchOff(JsonNode? settings, JsonNode? mine)
    {
        static IEnumerable<JsonObject> Rules(JsonNode? root) =>
            Values(root, "Automations").SelectMany(record => Values(record, "Rules")).OfType<JsonArray>().SelectMany(list => list.OfType<JsonObject>());
        static IEnumerable<JsonNode?> Values(JsonNode? node, string name) =>
            (node as JsonObject)?.Where(pair => pair.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Value) ?? [];
        static bool Same(JsonObject a, JsonObject b) =>
            new[] { "Id", "Trigger", "Value", "Action", "Argument" }.All(key => a[key] is { } value && JsonNode.DeepEquals(value, b[key]));

        static IEnumerable<JsonObject> Items(JsonNode? node, string name) =>
            Values(node, name).OfType<JsonArray>().SelectMany(list => list.OfType<JsonObject>());
        static string Starts(JsonNode? root, JsonNode? id) => string.Join("\n", Items(root, "Workspaces")
            .Where(workspace => JsonNode.DeepEquals(workspace["Id"], id))
            .SelectMany(workspace => Items(workspace, "Windows")).Select(window => window["Target"]?.ToJsonString()));
        bool SameStart(JsonObject rule) =>
            rule["Action"]?.ToString() != "workspace" || Starts(settings, rule["Argument"]) == Starts(mine, rule["Argument"]);

        var here = Rules(mine).ToList();
        foreach (var rule in Rules(settings))
        {
            var own = SameStart(rule) ? here.FirstOrDefault(other => Same(rule, other)) : null;
            foreach (var key in rule.Select(p => p.Key).Where(k => k.Equals("On", StringComparison.OrdinalIgnoreCase)
                         || k.Equals("Imported", StringComparison.OrdinalIgnoreCase)).ToList())
                rule.Remove(key);
            rule["On"] = own?["On"]?.DeepClone() ?? false;
            rule["Imported"] = own is null ? true : own["Imported"]?.DeepClone() ?? false;
        }
    }
}

/// <summary>
/// Decides which rules came due. A rule fires when what it watches turns from not true to true, never for what was there when it was
/// first looked at. A time (or prayer time) is true for two minutes; one that passed while nothing looked is skipped.
/// </summary>
internal sealed class AutomationEngine
{
    internal static readonly TimeSpan Due = TimeSpan.FromMinutes(2), Gap = TimeSpan.FromSeconds(90), Grace = TimeSpan.FromSeconds(60),
        LoopWindow = TimeSpan.FromMinutes(5);
    internal const int LoopRuns = 4;
    private readonly Dictionary<string, (string Watched, bool Met)> _known = [];
    private readonly Dictionary<string, (List<DateTime> At, bool Told)> _runs = [];
    private readonly List<(string Rule, UsbArrival Device, DateTime At)> _plugged = [];
    private DateTime? _clock;
    private DateTime _settledAt, _awakeAt;
    private static readonly TimeSpan SameDevice = TimeSpan.FromSeconds(5);

    /// <summary>Nothing looked for a while: for a minute, a network or screen that is not back yet is not taken as gone.</summary>
    internal void Settle(DateTime now) => _settledAt = now + Grace;

    /// <summary>The PC woke up from sleep: the same, and devices that only come back are not arrivals.</summary>
    internal void Resumed(DateTime now)
    {
        Settle(now);
        _awakeAt = now + Grace;
    }

    internal IReadOnlyList<AutomationFire> Step(IReadOnlyList<AutomationRule> rules, AutomationReadings readings)
    {
        foreach (var gone in _known.Keys.Where(id => rules.All(r => r.Id != id)).ToList()) _known.Remove(gone);
        var missed = false;
        if (readings.Clock)
        {
            missed = _clock is not { } last || readings.Now < last || readings.Now - last > Gap;
            // The clock can tick before Windows says it woke up.
            if (missed && _clock is not null) Settle(readings.Now);
            _clock = readings.Now;
        }
        var fires = new List<AutomationFire>();
        foreach (var rule in rules)
        {
            var watched = rule.Trigger + "\n" + rule.Value;
            var same = _known.TryGetValue(rule.Id, out var was) && was.Watched == watched;
            if (Met(rule, readings, same && was.Met) is not { } met) continue;
            var clocked = rule.Trigger is "time" or "prayer";
            var known = same && !(clocked && missed);
            if (known && was.Met && !met && !clocked && readings.Now < _settledAt) continue;
            _known[rule.Id] = (watched, met);
            if (known && met && !was.Met && Count(rule, readings.Now) is { } fire) fires.Add(fire);
        }
        return fires;
    }

    /// <summary>
    /// A device that just arrived. Right after waking up, devices only come back: they are not announced to the rules. One plug-in
    /// (card reader slots, a phone's interfaces) reaches each rule once.
    /// </summary>
    internal IReadOnlyList<AutomationFire> Arrived(IReadOnlyList<AutomationRule> rules, UsbArrival arrival, DateTime now)
    {
        if (now < _awakeAt) return [];
        _plugged.RemoveAll(seen => now - seen.At >= SameDevice);
        var name = arrival.Kind.ToString().ToLowerInvariant();
        var fires = new List<AutomationFire>();
        foreach (var rule in rules.Where(r => r.Trigger == "usb" && (r.Value == "any" || r.Value == name)))
        {
            if (_plugged.Any(seen => seen.Rule == rule.Id && UsbDeviceWatcher.IsSameDevice(seen.Device, arrival))) continue;
            _plugged.Add((rule.Id, arrival, now));
            if (Count(rule, now) is { } fire) fires.Add(fire);
        }
        return fires;
    }

    /// <summary>Stops rules that keep switching each other: after a few runs in five minutes a rule is held until it has been quiet.</summary>
    private AutomationFire? Count(AutomationRule rule, DateTime now)
    {
        var (at, told) = _runs.TryGetValue(rule.Id, out var runs) ? runs : (new List<DateTime>(), false);
        at.RemoveAll(time => now - time >= LoopWindow || time > now);
        var held = at.Count >= LoopRuns;
        at.Add(now);
        _runs[rule.Id] = (at, held);
        return held && told ? null : new AutomationFire(rule, held);
    }

    private static bool? Met(AutomationRule rule, AutomationReadings readings, bool wasMet)
    {
        var value = rule.Value;
        switch (rule.Trigger)
        {
            case "time":
                return readings.Clock && TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                    ? Within(at.ToTimeSpan(), readings.Now) : null;
            case "prayer":
                return readings.Clock && readings.Prayers is { } times && times.TryGetValue(value, out var prayer) ? Within(prayer, readings.Now) : null;
            case "display":
                return readings.Displays is { } displays
                    ? DockProfileLogic.Matches(new ProfileRule("", "display", value), new ProfileContext(displays, null, default)) : null;
            case "wifi":
                return readings.Wifi is { } wifi
                    ? DockProfileLogic.Matches(new ProfileRule("", "wifi", value), new ProfileContext([], wifi, default)) : null;
            case "battery":
                var parts = Battery.Match(value);
                if (readings.Battery is not { } percent || !parts.Success) return null;
                var limit = int.Parse(parts.Groups[2].Value, CultureInfo.InvariantCulture);
                // Once met it stays met until the level is 3 points past the limit: a level that wobbles on the limit fires once.
                if (parts.Groups[1].Value == "below") return wasMet ? percent < limit + 3 : percent <= limit;
                return wasMet ? percent > limit - 3 : percent >= limit;
            case "app":
                return readings.AppOpen?.Invoke(value);
            case "focus":
                return readings.Focusing is { } focusing ? focusing == (value == "start") : null;
            default:
                return null;
        }
    }

    private static readonly Regex Battery = new("^(below|above):([0-9]{1,3})$", RegexOptions.CultureInvariant);

    private static bool Within(TimeSpan at, DateTime now)
    {
        static string Text(TimeSpan time) => FormattableString.Invariant($"{time.Hours}:{time.Minutes:00}");
        return DockProfileLogic.InRange(Text(at) + "-" + Text(at + Due), now.TimeOfDay);
    }
}

/// <summary>The recent runs, in memory only: it is in no file and no backup, and it ends with Dockhaven.</summary>
internal sealed class AutomationLog
{
    internal const int Max = 50;
    private readonly List<AutomationRun> _runs = [];
    internal event Action? Changed;
    internal IReadOnlyList<AutomationRun> Recent => _runs;

    internal void Add(AutomationRun run)
    {
        _runs.Insert(0, run);
        if (_runs.Count > Max) _runs.RemoveRange(Max, _runs.Count - Max);
        Changed?.Invoke();
    }

    internal void Clear()
    {
        _runs.Clear();
        Changed?.Invoke();
    }
}
