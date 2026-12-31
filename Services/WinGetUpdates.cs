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
    private const string SourceText = @"(?![vV]\d)[A-Za-z][A-Za-z0-9._\-]*"; // "v2.0" is a version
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

    private static bool IsRule(string line) => line.Length >= 5 && line.All(c => c == '-');

    /// <summary>Words, as against a blank line, a spinner or a download bar ("... 1024 KB / 3 MB", which has the shape of a row).</summary>
    private static bool IsText(string line) => line.Any(char.IsLetter) && !line.Contains('█') && !line.Contains('▒');

    internal static Update[] Read(string output)
    {
        var found = new List<Update>();
        var lines = Lines(output).ToArray();
        var tables = 0;
        var byName = false;
        for (var i = 0; i < lines.Length; i++)
        {
            if (IsRule(lines[i]))
            {
                // WinGet's "require explicit targeting" table: the second one, or, as it prints nothing for an empty first one,
                // one with a sentence right above its header.
                byName = ++tables > 1 || i >= 2 && IsText(lines[i - 2]);
                continue;
            }
            if (tables == 0 || !IsText(lines[i]) || Row().Match(lines[i]) is not { Success: true } row) continue;
            var id = row.Groups["id"].Value;
            if (id.Equals("tigrisloop.Dockhaven", StringComparison.OrdinalIgnoreCase)) continue; // Dockhaven updates itself
            found.Add(new(row.Groups["name"].Value, id, row.Groups["installed"].Value, row.Groups["available"].Value,
                row.Groups["source"].Value, byName));
        }
        return found.DistinctBy(update => (update.Id, update.Source)).ToArray();
    }

    /// <summary>What WinGet said beside its tables: a source that failed, pins, a row too cut to read.</summary>
    internal static string[] Notes(string output)
    {
        var lines = Lines(output).ToArray();
        var first = Array.FindIndex(lines, IsRule);
        return lines.Where((line, i) => IsText(line)
            && !(i + 1 < lines.Length && IsRule(lines[i + 1])) // a header
            && !(first >= 0 && i > first && Row().IsMatch(line))).ToArray();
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

    private static string Exe => Path.Combine(DataFolder.LocalAppData,
        "Microsoft", "WindowsApps", "winget.exe");

    /// <summary>The text key that says why WinGet cannot be used, or null when it can.</summary>
    internal static string? Blocked() => Blocked(Exe, AppInstallation.IsElevated());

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
/// while nothing can be seen. <paramref name="check"/> only lists and tells, and says whether it is done for this week.
/// </summary>
internal sealed class WinGetWeekly(Func<DateTime?> last, Action<DateTime> stamp, Func<bool> hidden, Func<Task<bool>> check, Func<DateTime> now)
{
    private static readonly TimeSpan Week = TimeSpan.FromDays(7), Retry = TimeSpan.FromDays(1);
    private DispatcherTimer? _timer;
    private bool _checking;

    internal bool Running => _timer is not null;

    /// <summary>A week has passed, or there was no check, or the last one lies ahead (the clock was set back).</summary>
    internal static bool Due(DateTime? last, DateTime now) => last is not { } at || at > now || now - at >= Week;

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
        var done = false;
        try { done = await check(); }
        finally
        {
            stamp(done ? at : at - Week + Retry); // a check that failed is due again in a day
            _checking = false;
        }
    }

    /// <summary>One check: lists, never accepts a term and never installs. True when this week's check is done.</summary>
    internal static async Task<bool> Look(Func<IReadOnlyList<string>, CancellationToken, Task<(int Code, string Output)>> run,
        Action<string> tell, Action<string> log)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var (code, output) = await run(WinGetUpdates.ListArgs(acceptSource: false), timeout.Token);
            if (code == WinGetUpdates.SourceAgreements)
            {
                tell(UiText.Get("AppUpdatesTermsWaiting")); // only the person can answer it, in the window
                return true;
            }
            if (code != 0)
            {
                log($"Weekly app update check: WinGet ended with 0x{code:X8}");
                return false;
            }
            var count = WinGetUpdates.Read(output).Length;
            if (count > 0) tell(UiText.Format("AppUpdatesFound", count));
            return true;
        }
        catch (Exception ex) when (ex is OperationCanceledException or Win32Exception or InvalidOperationException or IOException)
        {
            log("Weekly app update check: " + ex.Message);
            return false;
        }
    }
}
