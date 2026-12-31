using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>What one look at the sync folder calls for. <see cref="Send"/> is done at once; the other side's settings are only taken on a click.</summary>
internal enum SyncStep { Nothing, Send, Take, Ask }

internal enum SyncProblem { None, Unreachable, Damaged, Newer, LocalUnreadable }

/// <summary><paramref name="Copies"/> are other sync files in the folder (conflict copies): they are named, never read or written.</summary>
internal sealed record SyncResult(SyncStep Step, SyncProblem Problem, IReadOnlyList<string> Copies);

/// <summary>A sync file of the folder that passed the checks.</summary>
internal sealed record SyncFile(byte[] Bytes, JsonObject Files);

/// <summary>
/// Settings sync through a folder the person picks. The folder holds one file with the fields that
/// <see cref="SettingsBackup.SyncFields"/> names and the app lists. Taking it is a merge handed to <see cref="SettingsBackup.Restore"/>.
/// </summary>
internal static class SettingsSync
{
    internal const string FileName = "Dockhaven sync.json";
    private const string Marker = "DockhavenSync", StateFile = "settings-sync.json";
    private const string CompactFile = "settings.json", FeatureFile = "feature-settings.json";
    private const int Format = 1, MaxBytes = 8 * 1024 * 1024;

    private static readonly Version Mine = typeof(SettingsSync).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);
    internal static string AppVersion => Mine.ToString();

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions Typed = new() { Converters = { new JsonStringEnumConverter() } };

    /// <summary>The one rule. <paramref name="last"/> is what each side was when they were last brought together.</summary>
    internal static SyncStep Decide(string local, string? shared, (string Local, string Shared)? last)
    {
        if (shared is null) return SyncStep.Send;
        if (local == shared) return SyncStep.Nothing;
        if (last is not { } was) return SyncStep.Ask;
        return (local != was.Local, shared != was.Shared) switch
        {
            (false, false) => SyncStep.Nothing,
            (true, false) => SyncStep.Send,
            (false, true) => SyncStep.Take,
            _ => SyncStep.Ask
        };
    }

    /// <summary>The folder's file. No file and no problem: nothing was sent there yet.</summary>
    internal static (SyncFile? File, SyncProblem Problem) Read(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return (null, SyncProblem.Unreachable);
            var path = Path.Combine(folder, FileName);
            if (!File.Exists(path)) return (null, SyncProblem.None);
            if (new FileInfo(path).Length > MaxBytes) return (null, SyncProblem.Damaged);
            return Parse(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, SyncProblem.Unreachable); }
    }

    private static (SyncFile?, SyncProblem) Parse(byte[] bytes)
    {
        try
        {
            var root = JsonNode.Parse(SettingsBackup.WithoutByteOrderMark(bytes), null, new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject;
            if (root?[Marker] is not JsonValue marker || !marker.TryGetValue<int>(out var format) || format < 1) return (null, SyncProblem.Damaged);
            if (format > Format) return (null, SyncProblem.Newer);
            if (root["App"] is not JsonValue app || !app.TryGetValue<string>(out var text) || !Version.TryParse(text, out var version)) return (null, SyncProblem.Damaged);
            if (version > Mine) return (null, SyncProblem.Newer);
            if (root["Files"] is not JsonObject files || files.Any(file => file.Key == "hidden-apps.json" ? file.Value is not JsonArray : file.Value is not JsonObject))
                return (null, SyncProblem.Damaged);
            return (new(bytes, files), SyncProblem.None);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException) { return (null, SyncProblem.Damaged); }
    }

    /// <summary>Looks at both sides; sends when only this PC changed. Never changes a settings file of this PC.</summary>
    internal static SyncResult Check(string data, string folder)
    {
        var (file, problem) = Read(folder);
        var copies = Copies(folder);
        if (problem != SyncProblem.None) return new(SyncStep.Nothing, problem, copies);
        if (TryPortable(data) is not { } mine) return new(SyncStep.Nothing, SyncProblem.LocalUnreadable, copies);
        var local = Hash(mine);
        var shared = file is null ? null : Hash(file.Files);
        var step = Decide(local, shared, LoadState(data, folder));
        if (step == SyncStep.Send)
        {
            try { Write(folder, mine, file?.Bytes); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(SyncStep.Nothing, SyncProblem.Unreachable, copies); }
            shared = local;
        }
        if (local == shared) SaveState(data, folder, local, shared);
        return new(step, SyncProblem.None, copies);
    }

    /// <summary>The person's "Keep this PC": the folder's file is replaced, and kept beside it as <c>.old</c>. A newer one stays.</summary>
    internal static SyncResult KeepThisPc(string data, string folder)
    {
        var (_, problem) = Read(folder);
        var copies = Copies(folder);
        if (problem is SyncProblem.Unreachable or SyncProblem.Newer) return new(SyncStep.Nothing, problem, copies);
        if (TryPortable(data) is not { } mine) return new(SyncStep.Nothing, SyncProblem.LocalUnreadable, copies);
        try
        {
            var target = Path.Combine(folder, FileName);
            var current = File.Exists(target) ? File.ReadAllBytes(target) : null;
            if (current is not null) File.WriteAllBytes($"{target}.{DateTime.Now:yyyyMMdd-HHmmss}.old", current);
            Write(folder, mine, current);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(SyncStep.Nothing, SyncProblem.Unreachable, copies); }
        SaveState(data, folder, Hash(mine), Hash(mine));
        return new(SyncStep.Nothing, SyncProblem.None, copies);
    }

    /// <summary>
    /// The person's "Take the folder": the shared fields go over this PC's files through the restore of a backup, then the dock
    /// restarts. A refused restart puts everything back.
    /// </summary>
    internal static bool TakeAndRestart(string data, string folder, SyncFile file, Func<bool> restart)
    {
        var mine = TryPortable(data) ?? throw new IOException("A settings file of this PC cannot be read.");
        var changed = Merge(data, file.Files, mine);
        var before = LoadState(data, folder);
        var attempt = changed.Count == 0 ? null : SettingsBackup.Restore(data, changed);
        SaveState(data, folder, Hash(TryPortable(data) ?? mine), Hash(file.Files));
        if (attempt is null || restart()) return true;
        // The old state goes back first: with the new one, what is here after an undo (also a partial one) would be sent over the folder.
        if (before is { } was) SaveState(data, folder, was.Local, was.Shared);
        else Forget(data);
        attempt.Undo();
        return false;
    }

    /// <summary>Drops what is known about the two sides, so that the next look asks before either replaces the other.</summary>
    internal static void Forget(string data)
    {
        try { File.Delete(Path.Combine(data, StateFile)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Settings sync could not drop its state ({ex.GetType().Name})."); }
    }

    /// <summary>This PC's files with the other side's shared values in them; only the files that change.</summary>
    private static Dictionary<string, byte[]> Merge(string data, JsonObject theirs, JsonObject mine)
    {
        var changed = new Dictionary<string, byte[]>();
        foreach (var (name, synced, _) in SettingsBackup.SyncFields)
        {
            if (theirs[name] is not JsonObject from) continue;
            var path = Path.Combine(data, name);
            var to = File.Exists(path) ? Object(name, SettingsBackup.WithoutByteOrderMark(File.ReadAllBytes(path))) : new JsonObject();
            var differs = false;
            foreach (var field in Fields(synced, name == FeatureFile && PinsFollowProfiles(to)))
            {
                if (!TryGet(from, field, out var value)) continue; // an older Dockhaven sent it: this PC's stays
                if (TryGet(mine[name] as JsonObject, field, out var same) && JsonNode.DeepEquals(Canonical(value), Canonical(same))) continue;
                TryGet(to, field, out var local);
                Set(to, field, Arriving(value, local));
                differs = true;
            }
            if (differs) changed[name] = Encoding.UTF8.GetBytes(to.ToJsonString(Indented));
        }
        foreach (var name in SettingsBackup.SyncedFiles)
        {
            if (theirs[name] is not { } list || JsonNode.DeepEquals(Canonical(list), Canonical(mine[name]))) continue;
            var path = Path.Combine(data, name);
            var local = File.Exists(path) ? JsonNode.Parse(SettingsBackup.WithoutByteOrderMark(File.ReadAllBytes(path))) : null;
            changed[name] = Encoding.UTF8.GetBytes(Arriving(list, local)!.ToJsonString(Indented));
        }
        return changed;
    }

    /// <summary>While Smart Dock Profiles are on, the pins are those of the profile of this PC's display or network: they stay, with their groups and workspaces.</summary>
    private static bool PinsFollowProfiles(JsonObject features) => TryGet(features, "DockProfiles.Enabled", out var on) && on?.GetValueKind() == JsonValueKind.True;

    private static IEnumerable<string> Fields(string names, bool profiles) =>
        names.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(name => !profiles || name is not ("Shortcuts" or "PinOrder" or "AppGroups" or "Workspaces"));

    private static JsonObject? TryPortable(string data)
    {
        try { return Portable(data); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or ArgumentException or InvalidOperationException)
        {
            AppLog.Write($"Settings sync: a settings file of this PC cannot be read ({ex.GetType().Name}).");
            return null;
        }
    }

    /// <summary>What this PC would put into the folder.</summary>
    private static JsonObject Portable(string data)
    {
        var files = new JsonObject();
        foreach (var (name, synced, _) in SettingsBackup.SyncFields)
        {
            var bytes = Local(data, name);
            if (bytes is null && name == CompactFile) continue;
            var whole = name == FeatureFile ? Complete(bytes is null ? new() : Object(name, bytes)) : Object(name, bytes!);
            var picked = new JsonObject();
            foreach (var field in Fields(synced, name == FeatureFile && PinsFollowProfiles(whole)))
                if (TryGet(whole, field, out var value)) Set(picked, field, value?.DeepClone());
            files[name] = picked;
        }
        foreach (var name in SettingsBackup.SyncedFiles)
        {
            // A list that was never saved is an empty one, so that emptying it on the other PC arrives here too.
            var bytes = Local(data, name);
            var list = bytes is not null ? JsonNode.Parse(bytes) : name == "hidden-apps.json" ? new JsonArray() : name == "app-categories.json" ? new JsonObject() : null;
            if (list is not null) files[name] = list;
        }
        // No command line, no script and no user name leaves this PC either.
        return (JsonObject)Leaving(JsonNode.Parse(ShortcutPolicy.Clean(Encoding.UTF8.GetBytes(files.ToJsonString()))))!;
    }

    // Paths travel as the app lists of a backup hold them: the profile folder as %USERPROFILE%. A pin whose path names the user
    // anywhere else cannot travel, and stays on its PC when the other side is taken.
    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool IsPath(string text) =>
        (text.Contains('\\') || text.Length > 2 && text[1] == ':' && text[2] == '/' || text.StartsWith("file:", StringComparison.OrdinalIgnoreCase));

    /// <summary>A text as it may be sent, or null when it may not.</summary>
    private static string? Sendable(string text) => IsPath(text) ? SettingsBackup.WithoutUserName(text) : text;

    /// <summary>A path that cannot be sent, or an entry (a pin, a window, an app of a group) that holds one.</summary>
    private static bool Stays(JsonNode? node) => node is JsonObject entry
        ? entry.Any(property => Text(property.Value) is { } text && Sendable(text) is null)
        : Text(node) is { } value && Sendable(value) is null;

    private static JsonNode? Leaving(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.Where(p => Sendable(p.Key) is not null && !(p.Value is JsonValue && Stays(p.Value)))
            .Select(p => KeyValuePair.Create(Sendable(p.Key)!, Leaving(p.Value)))),
        JsonArray a => new JsonArray(a.Where(item => !Stays(item)).Select(Leaving).ToArray()),
        _ => Text(node) is { } text ? JsonValue.Create(Sendable(text)) : node?.DeepClone()
    };

    /// <summary>A value of the folder as this PC writes it: its own profile folder, and what of this PC's could not have been sent.</summary>
    private static JsonNode? Arriving(JsonNode? theirs, JsonNode? mine)
    {
        var arriving = Here(theirs);
        if (arriving is null && mine is JsonArray own && own.Any(Stays)) arriving = new JsonArray();
        KeepStayers(arriving, mine);
        return arriving;
    }

    private static JsonNode? Here(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.Select(p => KeyValuePair.Create(SettingsBackup.OfThisUser(p.Key)!, Here(p.Value)))),
        JsonArray a => new JsonArray(a.Select(Here).ToArray()),
        _ => Text(node) is { } text ? JsonValue.Create(SettingsBackup.OfThisUser(text)) : node?.DeepClone()
    };

    private static void KeepStayers(JsonNode? to, JsonNode? mine)
    {
        if (to is JsonArray list && mine is JsonArray own)
            for (var i = 0; i < own.Count; i++)
            {
                if (Stays(own[i]))
                {
                    if (!list.Any(item => JsonNode.DeepEquals(item, own[i]))) list.Insert(Math.Min(i, list.Count), own[i]!.DeepClone());
                }
                // A group, a workspace or a folder of the app screen that both have: what is inside is looked at too.
                else if (Named(own[i]) is { } name && list.FirstOrDefault(item => Named(item) == name) is { } match) KeepStayers(match, own[i]);
            }
        else if (to is JsonObject into && mine is JsonObject from)
            foreach (var (key, value) in from)
                if (Sendable(key) is null) into[key] = value?.DeepClone();
                else KeepStayers(into[key], value);
    }

    private static string? Named(JsonNode? node) => node is JsonObject o ? Text(o["Id"]) ?? Text(o["Folder"]) ?? Text(o["Name"]) : null;

    /// <summary>One file as a backup would hold it: private values are gone. Only the app lists are free of the user name here
    /// (<see cref="Leaving"/> sees to the other paths).</summary>
    private static byte[]? Local(string data, string name)
    {
        var path = Path.Combine(data, name);
        if (UnreadableFile.Holds(path)) throw new InvalidDataException(name + " is held.");
        if (!File.Exists(path)) return null;
        byte[] bytes;
        using (var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var memory = new MemoryStream())
        {
            source.CopyTo(memory);
            bytes = SettingsBackup.WithoutByteOrderMark(memory.ToArray());
        }
        using var stream = new MemoryStream(bytes);
        return SettingsBackup.Exported(stream, name);
    }

    private static JsonObject Object(string name, byte[] bytes) =>
        JsonNode.Parse(bytes) as JsonObject ?? throw new InvalidDataException(name + " is not a JSON object.");

    /// <summary>The feature settings with every record and default written out, so that "never set" and "set to the default" are the same.</summary>
    private static JsonObject Complete(JsonObject features)
    {
        // Every record a synced field sits in, so a new one needs no line here.
        foreach (var record in SettingsBackup.SyncFields.Where(list => list.File == FeatureFile)
                     .SelectMany(list => Fields(list.Synced, profiles: false)).Where(field => field.Contains('.')).Select(field => field.Split('.')[0]).Distinct())
            if (features[record] is null) features[record] = record == "Widgets" ? DefaultWidgets() : new JsonObject();
        var typed = DockSettingsStore.Parse(features.ToJsonString()) ?? throw new InvalidDataException(FeatureFile + " cannot be loaded.");
        return (JsonObject)JsonSerializer.SerializeToNode(typed, Typed)!;
    }

    private static JsonNode DefaultWidgets() => JsonSerializer.SerializeToNode(WidgetSettings.Default, Typed)!;

    private static bool TryGet(JsonObject? node, string field, out JsonNode? value)
    {
        value = null;
        var parts = field.Split('.');
        for (var i = 0; node is not null && node.TryGetPropertyValue(parts[i], out var next); i++)
        {
            if (i == parts.Length - 1) { value = next; return true; }
            node = next as JsonObject;
        }
        return false;
    }

    private static void Set(JsonObject node, string field, JsonNode? value)
    {
        var parts = field.Split('.');
        foreach (var part in parts[..^1])
        {
            if (node[part] is not JsonObject inner) node[part] = inner = part == "Widgets" ? (JsonObject)DefaultWidgets() : new JsonObject();
            node = inner;
        }
        node[parts[^1]] = value;
    }

    /// <summary>One spelling of a value: names in order, nothing that is null.</summary>
    private static JsonNode? Canonical(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.Where(p => p.Value is not null).OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => KeyValuePair.Create(p.Key, Canonical(p.Value)))),
        JsonArray a => new JsonArray(a.Select(Canonical).ToArray()),
        _ => node?.DeepClone()
    };

    private static string Hash(JsonNode files) => Hash(Canonical(JsonNode.Parse(files.ToJsonString()))!.ToJsonString());

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Written beside and moved over, and only over the file that was looked at: another PC may have written meanwhile.</summary>
    private static void Write(string folder, JsonObject files, byte[]? expected)
    {
        var target = Path.Combine(folder, FileName);
        var temporary = $"{target}.{Guid.NewGuid().ToString("N")[..8]}.tmp";
        var root = new JsonObject { [Marker] = Format, ["App"] = AppVersion, ["Files"] = files.DeepClone() };
        try
        {
            File.WriteAllText(temporary, root.ToJsonString(Indented));
            if (expected is not null && !File.ReadAllBytes(target).AsSpan().SequenceEqual(expected))
                throw new IOException("The sync file changed meanwhile.");
            File.Move(temporary, target, overwrite: expected is not null);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Settings sync left a temporary file behind ({ex.GetType().Name})."); }
        }
    }

    private static IReadOnlyList<string> Copies(string folder)
    {
        try
        {
            return Directory.GetFiles(folder, Path.GetFileNameWithoutExtension(FileName) + "*.json").Select(path => Path.GetFileName(path))
                .Where(name => !name.Equals(FileName, StringComparison.OrdinalIgnoreCase)).Order().ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    // What the two sides were when last brought together: hashes only, and only for the folder they belong to.
    private static (string Local, string Shared)? LoadState(string data, string folder)
    {
        try
        {
            var state = JsonNode.Parse(File.ReadAllText(Path.Combine(data, StateFile)));
            return (string?)state?["Folder"] == Hash(folder.ToUpperInvariant()) && (string?)state["Local"] is { } local && (string?)state["Shared"] is { } shared
                ? (local, shared) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    private static void SaveState(string data, string folder, string local, string shared)
    {
        try
        {
            var path = Path.Combine(data, StateFile);
            File.WriteAllText(path + ".tmp", new JsonObject { ["Folder"] = Hash(folder.ToUpperInvariant()), ["Local"] = local, ["Shared"] = shared }.ToJsonString());
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Settings sync could not note its state ({ex.GetType().Name})."); }
    }

    /// <summary>The line Settings and the notice show.</summary>
    internal static string Describe(SyncResult? result)
    {
        if (result is null) return UiText.Get("SyncChecking");
        var text = UiText.Get(result.Problem switch
        {
            SyncProblem.Unreachable => "SyncUnreachable",
            SyncProblem.Damaged => "SyncDamaged",
            SyncProblem.Newer => "SyncNewerVersion",
            SyncProblem.LocalUnreadable => "SyncLocalUnreadable",
            _ => result.Step switch { SyncStep.Take => "SyncChanged", SyncStep.Ask => "SyncBoth", _ => "SyncInStep" }
        });
        return result.Copies.Count == 0 ? text : text + "\n" + UiText.Format("SyncCopies", string.Join(", ", result.Copies));
    }
}

/// <summary>A folder can be a share that is off: its work runs off the UI thread, is waited for only so long, and is not started twice.</summary>
internal sealed class OneAtATime(TimeSpan limit)
{
    private Task? _running;

    internal bool Busy => _running is { IsCompleted: false };

    internal async Task<T> Run<T>(Func<T> work, T otherwise)
    {
        if (Busy) return otherwise;
        var task = Task.Run(work);
        _running = task;
        try { return await task.WaitAsync(limit); }
        catch (TimeoutException) { return otherwise; }
    }
}

/// <summary>Looks at the folder when it is chosen and every few minutes after. While sync is off there is no timer.</summary>
internal sealed class SettingsSyncHost : IDisposable
{
    internal static readonly TimeSpan Every = TimeSpan.FromMinutes(5), Limit = TimeSpan.FromSeconds(20);
    internal static SettingsSyncHost? Current { get; private set; }

    private readonly ApplicationPreferences _preferences;
    private readonly string _data;
    private readonly Func<bool> _paused;
    private readonly Action<string> _tell;
    private readonly OneAtATime _access = new(Limit);
    private DispatcherTimer? _timer;
    private string? _folder;
    private string _told = "";
    private bool _taking;

    internal SettingsSyncHost(ApplicationPreferences preferences, string data, Func<bool> paused, Action<string> tell)
    {
        (_preferences, _data, _paused, _tell) = (preferences, data, paused, tell);
        _preferences.Changed += Changed;
        Current = this;
        Sync();
    }

    internal SyncResult? Last { get; private set; }
    internal event Action? Updated;
    internal bool Waiting => _timer is not null;

    private void Changed(object? sender, EventArgs e) => Sync();

    private void Sync()
    {
        var folder = _preferences.Current.SettingsSync is { Enabled: true, Folder: { Length: > 0 } chosen } ? chosen : null;
        if (folder == _folder) return;
        _folder = folder;
        Last = null;
        _told = "";
        _timer?.Stop();
        _timer = null;
        if (folder is not null)
        {
            _timer = new DispatcherTimer { Interval = Every };
            _timer.Tick += async (_, _) => { if (!_paused()) await CheckNow(); };
            _timer.Start();
            Dispatcher.CurrentDispatcher.BeginInvoke(async () => await CheckNow(), DispatcherPriority.Background);
        }
        Updated?.Invoke();
    }

    internal Task CheckNow() => Go(SettingsSync.Check);

    internal Task KeepThisPc() => Go(SettingsSync.KeepThisPc);

    private async Task Go(Func<string, string, SyncResult> work)
    {
        if (_folder is not { } folder || _access.Busy || _taking) return;
        var away = new SyncResult(SyncStep.Nothing, SyncProblem.Unreachable, []);
        var result = await _access.Run(() =>
        {
            try { return work(_data, folder); }
            // An odd folder must not take the dock down from a timer. The path stays out of the log.
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppLog.Write($"Settings sync failed ({ex.GetType().Name}).");
                return away;
            }
        }, away);
        if (folder != _folder) return;
        Last = result;
        var wanted = result.Problem is SyncProblem.Damaged or SyncProblem.Newer || result.Step is SyncStep.Take or SyncStep.Ask || result.Copies.Count > 0;
        var told = wanted ? SettingsSync.Describe(result) : "";
        if (told != _told && told.Length > 0) _tell(told);
        _told = told;
        Updated?.Invoke();
    }

    /// <summary>Takes the folder's settings and restarts. Null when it went ahead, else what to say.</summary>
    internal async Task<string?> Take(Func<bool> restart)
    {
        if (_folder is not { } folder || _access.Busy) return UiText.Get("SyncUnreachable");
        var (file, problem) = await _access.Run(() => SettingsSync.Read(folder), (null, SyncProblem.Unreachable));
        if (file is null)
        {
            await CheckNow();
            return SettingsSync.Describe(new(SyncStep.Nothing, problem, []));
        }
        // The restart may ask a question first: no look of the timer in between.
        _taking = true;
        try
        {
            if (!SettingsSync.TakeAndRestart(_data, folder, file, restart)) return UiText.Get("BackupRestartRefused");
        }
        catch (RestoreUndoException ex) { return UiText.Format("BackupUndoFailed", ex.Folder); }
        catch (Exception ex) when (ex is InvalidDataException or JsonException) { return UiText.Get("SyncDamaged"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return UiText.Get("BackupRestoreFailed"); }
        finally { _taking = false; }
        _ = CheckNow();
        return null;
    }

    public void Dispose()
    {
        _preferences.Changed -= Changed;
        _timer?.Stop();
        _timer = null;
        if (Current == this) Current = null;
    }
}
