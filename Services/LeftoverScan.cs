using System.IO;
using System.Security;
using System.Text.RegularExpressions;

namespace Dockhaven.Services;

internal enum Confidence { Low, Medium, High }

internal enum LeftoverReason { InstallFolder, ProgramFile, Name, KeyHoldsFolder }

/// <summary>A folder or registry key a removed program may have left behind.</summary>
internal sealed record Leftover(string Path, RegKey? Key, Confidence Confidence, LeftoverReason Reason, long Size = 0);

/// <summary>What was found, and how many folders were left out because they hold a link or cannot be read in full.</summary>
internal sealed record LeftoverResult(IReadOnlyList<Leftover> Items, int LeftOut);

internal sealed record FolderFacts(long Size, int LongestPath, bool HasLink, bool Unreadable);

/// <summary>Where leftovers are looked for, what is never touched, and where Dockhaven itself is.</summary>
internal sealed record LeftoverRoots(IReadOnlyList<string> Folders, IReadOnlyList<string> Guarded, IReadOnlyList<string> Own, string Windows)
{
    internal static LeftoverRoots ThisPc()
    {
        static string Of(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
        var profile = Of(Environment.SpecialFolder.UserProfile);
        var local = Of(Environment.SpecialFolder.LocalApplicationData);
        return new LeftoverRoots(
            [
                Of(Environment.SpecialFolder.ProgramFiles), Of(Environment.SpecialFolder.ProgramFilesX86),
                Of(Environment.SpecialFolder.CommonApplicationData), local, Of(Environment.SpecialFolder.ApplicationData),
                System.IO.Path.Combine(profile, "AppData", "LocalLow"), System.IO.Path.Combine(local, "Programs")
            ],
            [
                profile, Of(Environment.SpecialFolder.MyDocuments), Of(Environment.SpecialFolder.DesktopDirectory),
                Of(Environment.SpecialFolder.MyPictures), Of(Environment.SpecialFolder.MyMusic), Of(Environment.SpecialFolder.MyVideos),
                System.IO.Path.Combine(profile, "Downloads")
            ],
            [DataFolder.Root, DataFolder.DefaultRoot, AppInstallation.Root, AppContext.BaseDirectory],
            Of(Environment.SpecialFolder.Windows));
    }
}

/// <summary>
/// Finds what an uninstalled program left below Program Files, ProgramData, AppData and the two Software keys. It only reads.
/// <see cref="LeftoverRules"/> holds what is never listed, and is asked again right before anything is removed.
/// </summary>
internal static class LeftoverScan
{
    private static readonly RegKey[] SoftwareKeys =
        [new(RegRoot.User, "Software"), new(RegRoot.Machine, "SOFTWARE"), new(RegRoot.Machine, @"SOFTWARE\WOW6432Node")];

    /// <param name="programs">Everything installed now. The removed program must no longer be in it.</param>
    internal static LeftoverResult Find(InstalledProgram removed, IReadOnlyList<InstalledProgram> programs, LeftoverRoots roots,
        IRegistry registry, CancellationToken cancel)
    {
        // Still installed: its own files would be listed as leftovers.
        if (programs.Any(p => p.Key == removed.Key)) return new LeftoverResult([], 0);
        var rules = new LeftoverRules(programs, roots, registry);
        // The name without the maker's in front ("Mozilla Firefox" as "Firefox") counts only inside the maker's own folder or key.
        var names = LeftoverRules.Names(removed, withoutMaker: false);
        var inMakers = LeftoverRules.Names(removed, withoutMaker: true);
        var publisher = LeftoverRules.PublisherKey(removed.Publisher);
        var folders = new Dictionary<string, Leftover>(StringComparer.OrdinalIgnoreCase);
        var keys = new Dictionary<RegKey, Leftover>();

        void Folder(string path, Confidence confidence, LeftoverReason reason)
        {
            if (rules.Folder(path) is not { } real || folders.TryGetValue(real, out var had) && had.Confidence >= confidence) return;
            folders[real] = new Leftover(real, null, confidence, reason);
        }

        // The entry's own words are taken as written: a variable or a short form in them is not guessed at.
        if (removed.InstallLocation.Trim().Trim('"') is { Length: > 0 } location) Folder(location, Confidence.High, LeftoverReason.InstallFolder);
        foreach (var folder in InstalledPrograms.PointsToFiles(removed)) Folder(folder, Confidence.Medium, LeftoverReason.ProgramFile);

        if (inMakers.Count > 0)
        {
            foreach (var root in roots.Folders)
                foreach (var child in Folders(root))
                {
                    cancel.ThrowIfCancellationRequested();
                    var name = System.IO.Path.GetFileName(child);
                    if (names.Contains(LeftoverRules.Key(name))) Folder(child, Confidence.Low, LeftoverReason.Name);
                    else if (publisher.Length > 0 && LeftoverRules.PublisherKey(name) == publisher)
                        foreach (var inner in Folders(child))
                            if (inMakers.Contains(LeftoverRules.Key(System.IO.Path.GetFileName(inner)))) Folder(inner, Confidence.Low, LeftoverReason.Name);
                }

            var installed = rules.BelowRoot(removed.InstallLocation.Trim().Trim('"'));
            void Look(RegKey key)
            {
                if (!rules.Key(key)) return;
                var holds = installed is not null && LeftoverRules.Mentions(registry, key, [installed], ifTooLarge: false);
                keys[key] = new Leftover(key.ToString(), key, holds ? Confidence.High : Confidence.Low,
                    holds ? LeftoverReason.KeyHoldsFolder : LeftoverReason.Name);
            }
            foreach (var software in SoftwareKeys)
                foreach (var name in registry.SubKeys(software))
                {
                    cancel.ThrowIfCancellationRequested();
                    var child = software.Child(name);
                    if (names.Contains(LeftoverRules.Key(name))) Look(child);
                    else if (publisher.Length > 0 && LeftoverRules.PublisherKey(name) == publisher)
                        foreach (var inner in registry.SubKeys(child))
                            if (inMakers.Contains(LeftoverRules.Key(inner))) Look(child.Child(inner));
                }
        }

        var found = new List<Leftover>();
        var leftOut = 0;
        foreach (var item in folders.Values.OrderByDescending(f => f.Confidence).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
        {
            // A folder inside one already listed goes with it.
            if (found.Any(f => LeftoverRules.Within(item.Path, f.Path))) continue;
            var facts = Measure(item.Path, cancel);
            if (facts.HasLink || facts.Unreadable) leftOut++;
            else found.Add(item with { Size = facts.Size });
        }
        found.AddRange(keys.Values.OrderByDescending(k => k.Confidence).ThenBy(k => k.Path, StringComparer.OrdinalIgnoreCase));
        return new LeftoverResult(found, leftOut);
    }

    private static string[] Folders(string folder)
    {
        try { return Directory.Exists(folder) ? Directory.GetDirectories(folder, "*", new EnumerationOptions { AttributesToSkip = 0 }) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { return []; }
    }

    /// <summary>Size and longest path of a folder, and whether anything in it is a link. It stops at the first link and follows none.</summary>
    internal static FolderFacts Measure(string folder, CancellationToken cancel)
    {
        long size = 0;
        var longest = folder.Length;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(folder));
        try
        {
            while (pending.TryPop(out var current))
                foreach (var entry in current.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (LeftoverRules.IsLink(entry)) return new FolderFacts(size, longest, true, false);
                    longest = Math.Max(longest, entry.FullName.Length);
                    if (entry is DirectoryInfo inner) pending.Push(inner);
                    else size += ((FileInfo)entry).Length;
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return new FolderFacts(size, longest, false, true);
        }
        return new FolderFacts(size, longest, false, false);
    }
}

/// <summary>
/// The never-list. A folder or key passes only if it is a program's own: below a root, not Windows', not shared, not Dockhaven's,
/// and not one another installed program points to or is named after.
/// </summary>
internal sealed partial class LeftoverRules
{
    // The first name below a root that is Windows', shared by many programs, or a place for installers' own records.
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Microsoft.NET", "Microsoft SDKs", "Microsoft Shared", "Microsoft Office", "Microsoft OneDrive", "Microsoft Update Health Tools",
        "Common Files", "Internet Explorer", "Reference Assemblies", "MSBuild", "dotnet", "PowerShell", "IIS", "IIS Express", "ModifiableWindowsApps",
        "Uninstall Information", "InstallShield Installation Information", "Package Cache", "Packages", "PackageManagement", "USOShared", "USOPrivate",
        "SoftwareDistribution", "ssh", "regid.1991-06.com.microsoft", "Temp", "Programs", "VirtualStore", "D3DSCache", "CrashDumps",
        "ConnectedDevicesPlatform", "Comms", "PeerDistRepub", "History", "Temporary Internet Files", "Publishers", "Application Data",
        "Desktop", "Documents", "Templates", "Start Menu", "Dockhaven", "tigrisloop", "tigrisloop.Dockhaven"
    };

    // Names too general to tell whose something is.
    private static readonly HashSet<string> General = new(StringComparer.Ordinal)
    {
        "app", "apps", "application", "data", "bin", "lib", "setup", "install", "installer", "update", "updater", "uninstall", "common",
        "shared", "tools", "tool", "client", "server", "driver", "drivers", "cache", "logs", "temp", "user", "users", "config", "settings",
        "software", "program", "programs", "game", "games", "service", "services", "plugins", "runtime", "sdk", "support", "the"
    };

    private readonly LeftoverRoots _roots;
    private readonly IRegistry _registry;
    private readonly List<string> _folders, _guarded, _own, _others;
    private readonly string _windows;
    private readonly HashSet<string> _names, _publishers;

    internal LeftoverRules(IReadOnlyList<InstalledProgram> programs, LeftoverRoots roots, IRegistry registry)
    {
        _roots = roots;
        _registry = registry;
        _folders = roots.Folders.Select(Norm).OfType<string>().ToList();
        _guarded = roots.Guarded.Select(Norm).OfType<string>().ToList();
        _own = roots.Own.Select(Norm).OfType<string>().ToList();
        _windows = Norm(roots.Windows) ?? "";
        // As written and, when a link is on the way, where it really leads.
        _others = programs.SelectMany(InstalledPrograms.PointsTo).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(Norm).OfType<string>().SelectMany(folder => new[] { folder, Followed(folder) })
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _names = programs.SelectMany(p => Names(p, withoutMaker: true)).ToHashSet(StringComparer.Ordinal);
        _publishers = programs.Select(p => PublisherKey(p.Publisher)).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The folder's real path when it may be listed and removed; null for everything else.</summary>
    internal string? Folder(string path)
    {
        if (Real(path) is not { } real || !Directory.Exists(real)) return null;
        var root = _folders.Where(r => Within(real, r)).MaxBy(r => r.Length);
        // Below a root, and neither a root itself nor around one.
        if (root is null || _folders.Any(r => Same(real, r) || Within(r, real))) return null;
        var parts = real[(root.Length + 1)..].Split('\\');
        if (Protected.Contains(parts[0]) || parts[0].StartsWith("Windows", StringComparison.OrdinalIgnoreCase)) return null;
        if (_windows.Length > 0 && (Same(real, _windows) || Within(real, _windows))) return null;
        if (_guarded.Any(g => Same(real, g) || Within(g, real))) return null;
        if (_own.Any(o => Same(real, o) || Within(real, o) || Within(o, real))) return null;
        // Another program's folder, one around it, or one inside it.
        if (_others.Any(f => Same(real, f) || Within(f, real) || Within(real, f) && Telling(f))) return null;
        // Named after another program, or after the maker of one: a folder they share.
        var name = parts[^1];
        if (_names.Contains(Key(name)) || _publishers.Contains(PublisherKey(name))) return null;
        // A program whose entry names no folder shows only by its name, on a folder of its own in here.
        try
        {
            if (Directory.EnumerateDirectories(real, "*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false })
                    .Any(inner => _names.Contains(Key(System.IO.Path.GetFileName(inner))))) return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { return null; }
        return real;
    }

    /// <summary>Whether a key below Software is a program's own.</summary>
    internal bool Key(RegKey key)
    {
        var parts = key.Path.Split('\\');
        if (parts.Length < 2 || !parts[0].Equals("Software", StringComparison.OrdinalIgnoreCase) || parts.Any(p =>
                p.Length == 0 || p != p.Trim() || p is "." or ".." || p.IndexOfAny(['*', '?', '"', '/']) >= 0 || p.Any(char.IsControl)))
            return false;
        var own = parts[(parts[1].Equals("WOW6432Node", StringComparison.OrdinalIgnoreCase) ? 2 : 1)..];
        if (own.Length == 0 || own[0].StartsWith("Windows", StringComparison.OrdinalIgnoreCase)
            || ElevatedTool.SharedKeys.Contains(own[0], StringComparer.OrdinalIgnoreCase)
            || own[0].Equals("Dockhaven", StringComparison.OrdinalIgnoreCase) || own[0].Equals("tigrisloop", StringComparison.OrdinalIgnoreCase))
            return false;
        var name = own[^1];
        if (_names.Contains(Key(name)) || _publishers.Contains(PublisherKey(name))) return false;
        return _registry.Exists(key) && !Mentions(_registry, key, _others.Where(Telling).ToList(), ifTooLarge: true);
    }

    // Whether another program's folder says something about what is inside it: a whole drive, Windows, the roots and every
    // folder above a root (the profile, C:\Users) hold everyone's.
    private bool Telling(string folder) => !folder.EndsWith(':') && !Same(folder, _windows) && !Within(folder, _windows)
        && !_folders.Any(r => Same(folder, r) || Within(r, folder));

    /// <summary>The path when it is a folder strictly below a root, whether it is still there or not.</summary>
    internal string? BelowRoot(string path) => Real(path) is { } real && _folders.Any(r => Within(real, r)) && !_folders.Any(r => Same(real, r)) ? real : null;

    /// <summary>
    /// Whether a value in the key, or in a key below it, names one of the folders. Only so many keys are read:
    /// <paramref name="ifTooLarge"/> is the answer when nothing was found in those and there are more.
    /// </summary>
    internal static bool Mentions(IRegistry registry, RegKey key, IReadOnlyList<string> folders, bool ifTooLarge)
    {
        if (folders.Count == 0) return false;
        var pending = new Stack<RegKey>();
        pending.Push(key);
        // ponytail: the first 500 keys of one program's own key.
        for (var seen = 0; seen < 500 && pending.TryPop(out var current); seen++)
        {
            foreach (var value in registry.Values(current).Values)
                foreach (var text in value as string[] ?? (value is string s ? [s] : []))
                    foreach (var folder in folders)
                    {
                        var at = text.IndexOf(folder, StringComparison.OrdinalIgnoreCase);
                        if (at < 0) continue;
                        var next = at + folder.Length;
                        if (next == text.Length || text[next] is '\\' or '"' or ';' or ',') return true;
                    }
            foreach (var name in registry.SubKeys(current)) pending.Push(current.Child(name));
        }
        return pending.Count > 0 && ifTooLarge;
    }

    /// <summary>
    /// A full local path as Windows would read it, with short names written out; null when it is written any other way or a
    /// link is on the way.
    /// </summary>
    internal static string? Real(string? path)
    {
        if (!ShortcutPolicy.IsLocalFullPath(path)) return null;
        var trimmed = path!.TrimEnd('\\');
        if (trimmed.Length < 3 || trimmed[1] != ':' || trimmed.IndexOf(':', 2) >= 0 || trimmed.Contains('/')) return null;
        // "..", "." and a trailing dot or blank all make Windows open something else than what is written.
        if (trimmed.Split('\\').Skip(1).Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' '))) return null;
        try
        {
            var full = PathNames.Long(System.IO.Path.GetFullPath(trimmed));
            for (var folder = new DirectoryInfo(full); folder is not null; folder = folder.Parent)
                if (folder.Exists && IsLink(folder)) return null;
            return full;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or SecurityException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>A junction or symbolic link. A cloud folder's reparse point is not one.</summary>
    internal static bool IsLink(FileSystemInfo entry)
    {
        try { return (entry.Attributes & FileAttributes.ReparsePoint) != 0 && entry.LinkTarget is not null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { return true; }
    }

    // A local path with every junction and symbolic link on the way followed.
    private static string Followed(string path)
    {
        var parts = path.Split('\\');
        var current = parts[0] + '\\';
        foreach (var part in parts.Skip(1)) current = StorageScan.Resolve(System.IO.Path.Combine(current, part));
        return Norm(current) ?? path;
    }

    // For comparing: long names where the folder is there, no trailing separator.
    private static string? Norm(string? path)
    {
        if (!ShortcutPolicy.IsLocalFullPath(path)) return null;
        try { return PathNames.Long(System.IO.Path.GetFullPath(path!)).TrimEnd('\\'); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return null; }
    }

    internal static bool Within(string path, string folder) => path.Length > folder.Length + 1 && path[folder.Length] == '\\'
        && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>A name as it is compared: letters and digits (and + and #), without version, "(x64)" and the like.</summary>
    internal static string Key(string name)
    {
        name = Bits().Replace(Brackets().Replace(name, " "), " ");
        name = Version().Replace(name, "");
        return string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c is '+' or '#')).ToLowerInvariant();
    }

    internal static string PublisherKey(string publisher) => Key(Company().Replace(publisher, " "));

    /// <summary>The names a program's folder or key may have: its own, and when asked its own without the maker's name in front.</summary>
    internal static HashSet<string> Names(InstalledProgram program, bool withoutMaker)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var name = Key(program.Name);
        var publisher = PublisherKey(program.Publisher);
        foreach (var candidate in new[] { name, withoutMaker && publisher.Length > 0 && name.StartsWith(publisher, StringComparison.Ordinal) ? name[publisher.Length..] : "" })
            if (candidate.Length >= 3 && !General.Contains(candidate)) names.Add(candidate);
        return names;
    }

    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"\b(x64|x86|arm64|64[- ]?bit|32[- ]?bit)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Bits();

    [GeneratedRegex(@"[\s\-_]+v?\d+(\.\d+)+.*$", RegexOptions.IgnoreCase)]
    private static partial Regex Version();

    [GeneratedRegex(@"\b(incorporated|inc|llc|ltd|limited|gmbh|corporation|corp|company|co|s\.r\.o|software foundation|foundation)\b\.?", RegexOptions.IgnoreCase)]
    private static partial Regex Company();
}
