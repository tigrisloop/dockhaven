using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

namespace Dockhaven.Services;

internal enum ElevatedResult { Done, Declined, Failed }

/// <summary>
/// Starts one of three Windows tools as administrator, with only the few argument shapes a feature needs.
/// Dockhaven itself is never started that way: a user can change the files in its folder.
/// </summary>
internal static partial class ElevatedTool
{
    private const string Approved = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    private const int Cancelled = 1223; // ERROR_CANCELLED: the person said no to Windows' prompt

    // Keys below HKLM\SOFTWARE that many programs and Windows share: never removed as a whole.
    internal static readonly string[] SharedKeys =["Microsoft", "Classes", "Policies", "Clients", "RegisteredApplications", "ODBC", "WOW6432Node", "WowAA32Node",
        "Khronos", "OpenSSH", "Setup", "DefaultUserEnvironment", "SyncIntegrationClients", "IM Providers", "MozillaPlugins", "dotnet"];

    /// <summary>How the tool would be started, or null when the program or the arguments are not on the list.</summary>
    internal static ProcessStartInfo? StartInfo(string tool, IReadOnlyList<string> arguments)
    {
        var args = arguments.ToArray(); // what was checked is what runs, whatever the caller does with its list
        if (args.Any(a => a is null) || !Allowed(tool, args)) return null;
        // Environment.SystemDirectory asks Windows (GetSystemDirectory), not an environment variable.
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, tool))
        {
            Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory
        };
        foreach (var argument in args) info.ArgumentList.Add(argument);
        return info;
    }

    /// <summary>
    /// Shows the command, lets Windows ask, runs it and waits. Call it on the UI thread: it shows a dialog.
    /// Declined means nothing was changed. stillWanted is asked after the person's yes: false stops the run, as a no would.
    /// </summary>
    internal static Task<ElevatedResult> RunAsync(string tool, IReadOnlyList<string> arguments, Window? owner = null, Func<bool>? stillWanted = null) =>
        RunAsync(tool, arguments, command => Ask(command, owner) && (stillWanted?.Invoke() ?? true), Start);

    /// <summary>The same, with the question and the start stood in for.</summary>
    internal static async Task<ElevatedResult> RunAsync(string tool, IReadOnlyList<string> arguments,
        Func<string, bool> confirm, Func<ProcessStartInfo, Task<int>> start)
    {
        if (StartInfo(tool, arguments) is not { } info)
        {
            AppLog.Write("Run as administrator refused: the program or its arguments are not on the list.");
            return ElevatedResult.Failed;
        }
        // Shown as it will run: an argument holds no quote and only one with a space needs a pair around it.
        if (!confirm(string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a).Prepend(info.FileName))))
            return ElevatedResult.Declined;
        // The log names the tool only: the arguments can hold names of files and programs.
        try
        {
            var code = await start(info);
            if (code == 0) return ElevatedResult.Done;
            AppLog.Write($"{tool} as administrator ended with code {code}");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == Cancelled) { return ElevatedResult.Declined; }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or OperationCanceledException)
        {
            AppLog.Write($"{tool} as administrator failed: {ex.Message}");
        }
        return ElevatedResult.Failed;
    }

    // Ask and Start are open to a caller that has something to say between the yes and the run.
    internal static bool Ask(string command, Window? owner) => GlassDialog.ConfirmCommand(UiText.Get("ElevatedToolTitle"),
        UiText.Get("ElevatedToolAsk"), command, UiText.Get("ElevatedToolRun"), UiText.Get("WifiCancel"), owner);

    internal static async Task<int> Start(ProcessStartInfo info)
    {
        // Process.Start returns only when Windows' prompt is answered, so it must not hold the UI thread.
        using var process = await Task.Run(() => Process.Start(info)) ?? throw new InvalidOperationException("The tool did not start.");
        // ponytail: a fixed minute and no kill (Windows does not let us end an administrator's process); these tools end in seconds.
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await process.WaitForExitAsync(limit.Token);
        return process.ExitCode;
    }

    private static bool Allowed(string tool, string[] args) => tool switch
    {
        // Remove a program's leftover key, or switch a start-up entry of the whole PC the way Task Manager does.
        "reg.exe" => args switch
        {
            ["delete", var key, "/f"] => RemovableKey(key),
            ["delete", var key, "/f", "/reg:32" or "/reg:64"] => RemovableKey(key),
            ["add", var key, "/v", var name, "/t", "REG_BINARY", "/d", var data, "/f"] =>
                ApprovedKey(key) && ValueName(name) && TwelveBytes().IsMatch(data),
            // Take such a value away again: it was not there before the entry was switched.
            ["delete", var key, "/v", var name, "/f"] => ApprovedKey(key) && ValueName(name),
            _ => false
        },
        "schtasks.exe" => args is ["/Change", "/TN", var task, "/ENABLE" or "/DISABLE"] && TaskName(task),
        "pnputil.exe" => args is ["/restart-device", var id] && id.Length <= 200 && DeviceId().IsMatch(id),
        _ => false
    };

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool ApprovedKey(string key) => new[] { "Run", "Run32", "StartupFolder" }.Any(last => Same(key, Approved + last));

    // No quote, so quoting cannot be broken out of; nothing invisible and no space but the ordinary one, so the person reads what will run.
    private static bool Plain(string text, int longest) => text.Length > 0 && text.Length <= longest && !text.Contains('"')
        && !text.EnumerateRunes().Any(r => r == Rune.ReplacementChar || r.Value != ' ' && Rune.GetUnicodeCategory(r) is UnicodeCategory.Control
            or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.SpaceSeparator);

    private static bool Part(string part) => part.Length is > 0 and <= 255 && part == part.Trim() && part is not ("." or "..")
        && part.IndexOfAny(['*', '?']) < 0;

    private static bool RemovableKey(string key)
    {
        if (!Plain(key, 512)) return false;
        var parts = key.Split('\\');
        if (parts.Length < 3 || parts[0] != "HKLM" || !Same(parts[1], "SOFTWARE") || !parts.All(Part)) return false;
        var own = parts[(Same(parts[2], "WOW6432Node") ? 3 : 2)..];
        // The one shared place a program owns a key of its own: its entry in the list of installed programs.
        if (own is [var a, var b, var c, var d, _] && Same(a, "Microsoft") && Same(b, "Windows") && Same(c, "CurrentVersion") && Same(d, "Uninstall"))
            return true;
        return own is [var first, ..] && !SharedKeys.Contains(first, StringComparer.OrdinalIgnoreCase);
    }

    // A leading slash would read as a switch; a trailing backslash is where command line quoting goes wrong.
    private static bool ValueName(string name) => Plain(name, 255) && !name.StartsWith('/') && !name.EndsWith('\\');

    // Windows' own tasks (updates, Defender, repair) are not switched. A trailing dot is refused because the file system drops it.
    private static bool TaskName(string task) => Plain(task, 260) && task.StartsWith('\\')
        && task[1..].Split('\\').All(part => Part(part) && !part.EndsWith('.') && part.IndexOfAny(['/', ':', '<', '>', '|']) < 0)
        && !task.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^[0-9A-Fa-f]{24}\z")]
    private static partial Regex TwelveBytes();

    // Enumerator\device\instance, for example PCI\VEN_8086&DEV_2723\3&11583659&0&FB.
    [GeneratedRegex(@"^[A-Za-z{][A-Za-z0-9_{}\-]*(\\[A-Za-z0-9_&.{}#+\-]+){2}\z")]
    private static partial Regex DeviceId();
}
