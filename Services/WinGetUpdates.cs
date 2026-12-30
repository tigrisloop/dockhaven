using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// App updates through WinGet. WinGet has no JSON output, so its table is read. Every argument goes on its own, the id and the
/// source only when they pass a strict pattern, WinGet is started by its full path and never as administrator, and an agreement
/// is accepted only when the caller says the person said yes.
/// </summary>
internal static partial class WinGetUpdates
{
    /// <summary><paramref name="OnlyByName"/>: WinGet updates it only when it is asked for by name, so "Update all" leaves it.</summary>
    internal sealed record Update(string Name, string Id, string Installed, string Available, string Source, bool OnlyByName = false);

    // https://github.com/microsoft/winget-cli/blob/master/doc/windows/package-manager/winget/returnCodes.md
    internal const int PackageAgreements = unchecked((int)0x8A150041);
    internal const int SourceAgreements = unchecked((int)0x8A150046);

    private const string IdText = @"[A-Za-z0-9][A-Za-z0-9._+\-]{0,127}";
    private const string SourceText = @"[A-Za-z][A-Za-z0-9._\-]*";
    /// <summary>A version may be "&lt; 2.0" or "9.9.9 (12345)".</summary>
    private const string Before = @"(?:[<>] )?", After = @"(?: \([^()]*\))?";

    // Read from the right. The new version has a digit and a source starts with a letter: that tells a table with a Source column
    // from one without, and a row from a summary line, in any language and however the header words are spaced.
    [GeneratedRegex("^(?<name>.+?)\\s+(?<id>" + IdText + ")\\s+(?<installed>" + Before + "\\S+" + After + ")\\s+(?<available>"
        + Before + "\\S*\\d\\S*" + After + ")(?:\\s+(?<source>" + SourceText + "))?$")]
    private static partial Regex Row();

    [GeneratedRegex("^" + IdText + "$")] private static partial Regex Id();
    [GeneratedRegex("^" + SourceText + "$")] private static partial Regex Source();
    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]")] private static partial Regex Colour();

    /// <summary>The output as it would look on a console: no colours, and only what stayed of a line redrawn for progress.</summary>
    internal static IEnumerable<string> Lines(string output) => Colour().Replace(output, "").Split('\n')
        .Select(line => line.TrimEnd('\r')).Select(line => line[(line.LastIndexOf('\r') + 1)..].Trim());

    internal static Update[] Read(string output)
    {
        var found = new List<Update>();
        var tables = 0;
        foreach (var line in Lines(output))
        {
            if (line.Length >= 5 && line.All(c => c == '-')) { tables++; continue; }
            // A download bar ("... 1024 KB / 3 MB") has the shape of a row too.
            if (tables == 0 || line.Contains('█') || line.Contains('▒') || Row().Match(line) is not { Success: true } row) continue;
            var id = row.Groups["id"].Value;
            if (id.Equals("tigrisloop.Dockhaven", StringComparison.OrdinalIgnoreCase)) continue; // Dockhaven updates itself
            // A second table is WinGet's "require explicit targeting".
            found.Add(new(row.Groups["name"].Value, id, row.Groups["installed"].Value, row.Groups["available"].Value,
                row.Groups["source"].Value, tables > 1));
        }
        return found.DistinctBy(update => (update.Id, update.Source)).ToArray();
    }

    internal static string[] ListArgs(bool acceptSource) => acceptSource
        ? ["upgrade", "--disable-interactivity", "--accept-source-agreements"]
        : ["upgrade", "--disable-interactivity"];

    internal static string[] UpgradeArgs(Update update, bool acceptSource, bool acceptPackage)
    {
        if (!Id().IsMatch(update.Id) || update.Source.Length > 0 && !Source().IsMatch(update.Source))
            throw new ArgumentException("Not an id or source WinGet listed.", nameof(update));
        var args = new List<string> { "upgrade", "--id", update.Id, "--exact" };
        if (update.Source.Length > 0) args.AddRange(["--source", update.Source]);
        args.Add("--disable-interactivity");
        if (acceptSource) args.Add("--accept-source-agreements");
        if (acceptPackage) args.Add("--accept-package-agreements");
        return [.. args];
    }

    private static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "WindowsApps", "winget.exe");

    /// <summary>The text key that says why WinGet cannot be used, or null when it can.</summary>
    internal static string? Blocked() => Blocked(Exe, InnoMigration.IsElevated());

    internal static string? Blocked(string exe, bool elevated) =>
        elevated ? "AppUpdatesElevated" // installers would then run as administrator without asking
        : !File.Exists(exe) || !ShortcutPolicy.Allowed(exe) ? "AppUpdatesMissing" : null;

    internal static ProcessStartInfo StartInfo(IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(Exe)
        {
            CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return start;
    }

    /// <summary>Runs WinGet. Cancelling ends it, so an install is run with no token: a running installer is never ended.</summary>
    internal static async Task<(int Code, string Output)> Run(IReadOnlyList<string> args, CancellationToken token)
    {
        if (Blocked() is not null) throw new InvalidOperationException("WinGet cannot be started here.");
        using var process = Process.Start(StartInfo(args)) ?? throw new InvalidOperationException("WinGet did not start.");
        process.StandardInput.Close(); // a question finds nobody and ends instead of waiting
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
            throw;
        }
        // A program that an installer started can hold the pipe open long after WinGet is gone.
        try { await Task.WhenAll(output, errors).WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (TimeoutException) { return (process.ExitCode, ""); }
        return (process.ExitCode, await output + Environment.NewLine + await errors);
    }
}

/// <summary>
/// The weekly check. One timer, and only while it is switched on. It compares dates, so a week spent asleep counts, and it waits
/// while nothing can be seen. <paramref name="check"/> only lists and tells.
/// </summary>
internal sealed class WinGetWeekly(Func<DateTime?> last, Action<DateTime> stamp, Func<bool> hidden, Func<Task> check, Func<DateTime> now)
{
    private DispatcherTimer? _timer;
    private bool _checking;

    internal bool Running => _timer is not null;

    /// <summary>A week has passed, or there was no check, or the last one lies ahead (the clock was set back).</summary>
    internal static bool Due(DateTime? last, DateTime now) => last is not { } at || at > now || now - at >= TimeSpan.FromDays(7);

    internal void Apply(bool on)
    {
        if (on == Running) return;
        if (!on) { _timer!.Stop(); _timer = null; return; }
        // Soon after the start, which is left to the dock, then once an hour: a date comparison and nothing else.
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(2) };
        _timer.Tick += async (sender, _) =>
        {
            ((DispatcherTimer)sender!).Interval = TimeSpan.FromHours(1);
            await Tick();
        };
        _timer.Start();
    }

    internal async Task Tick()
    {
        var at = now();
        if (_checking || hidden() || !Due(last(), at)) return;
        _checking = true;
        try
        {
            stamp(at); // before the check: one that fails is not repeated every hour
            await check();
        }
        finally { _checking = false; }
    }
}
