using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Dockhaven.Services;

internal enum InstallScope { CurrentUser, AllUsers }

internal sealed record ReleaseUpdate(Version Version, Uri Download, long Size, byte[] Digest)
{
    internal const long MaximumInstallerSize = 256 * 1024 * 1024;
    private const string DefaultInstallAppId = "6B7D3F52-1C0E-4C8A-9D6B-5A1E2F7C9D10";
    internal static readonly string UninstallKey = UninstallKeyFor(typeof(ReleaseUpdate).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(item => item.Key == "InstallAppId")?.Value);
    internal static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 1024 * 1024
    };

    static ReleaseUpdate() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("Dockhaven-Updater");

    internal static string? Repository { get; } = typeof(ReleaseUpdate).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(item => item.Key == "UpdateRepository")?.Value;

    /// <summary>Uninstall key of the installer. QA builds pass /p:InstallAppId=&lt;guid&gt; to match an installer built with /DDockhavenAppId.</summary>
    internal static string UninstallKeyFor(string? appId) =>
        $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{{{(Guid.TryParse(appId, out var id) ? id.ToString("D").ToUpperInvariant() : DefaultInstallAppId)}}}_is1";

    internal static bool IsRepository(string? repository) => repository is not null &&
        Regex.IsMatch(repository, @"\A[a-zA-Z0-9-]+/[a-zA-Z0-9_.-]+\z") &&
        repository.Split('/')[1] is not ("." or "..");

    internal static InstallScope? GetInstallScope(string? executable, out bool uncertain, out bool ambiguous)
    {
        var user = ReadInstallLocation(RegistryHive.CurrentUser);
        var machine = ReadInstallLocation(RegistryHive.LocalMachine);
        var scope = ResolveInstallScope(executable, user.Directory, machine.Directory, out ambiguous, user.Readable, machine.Readable);
        uncertain = ambiguous || !user.Readable || !machine.Readable;
        return scope;
    }

    private static (string? Directory, bool Readable) ReadInstallLocation(RegistryHive hive)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive,
                Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32);
            using var key = root.OpenSubKey(UninstallKey);
            if (key is null) return (null, true);
            var value = key.GetValue("InstallLocation", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            return ParseInstallLocation(value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            AppLog.Write($"Could not read the {hive} Dockhaven registration: {ex.Message}");
            return (null, false);
        }
    }

    /// <summary>A key without a usable location does not belong to this copy; only a failed read is unreadable.</summary>
    internal static (string? Directory, bool Readable) ParseInstallLocation(object? value) =>
        value is string directory && ShortcutPolicy.IsLocalFullPath(directory) ? (directory, true) : (null, true);

    internal static InstallScope? ResolveInstallScope(string? executable, string? userDirectory, string? machineDirectory,
        out bool ambiguous, bool userReadable = true, bool machineReadable = true)
    {
        ambiguous = false;
        if (!userReadable || !machineReadable) return null;

        bool Matches(string? directory)
        {
            if (directory is null || !ShortcutPolicy.IsLocalFullPath(directory)) return false;
            try
            {
                return executable is not null && string.Equals(CanonicalPath(Path.Combine(directory, "Dockhaven.exe")),
                    CanonicalPath(executable), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return false; }
        }

        bool userMatches = Matches(userDirectory), machineMatches = Matches(machineDirectory);
        ambiguous = userMatches && machineMatches;
        if (ambiguous) return null;
        if (machineMatches) return InstallScope.AllUsers;
        return userMatches ? InstallScope.CurrentUser : null;
    }

    /// <summary>Full path with 8.3 names, junctions, SUBST and mapped drives resolved when the file exists.</summary>
    internal static string CanonicalPath(string path)
    {
        var full = Path.GetFullPath(path);
        try
        {
            using var handle = File.OpenHandle(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new StringBuilder(1024);
            var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
            if (length is > 0 and < 1024)
            {
                var final = buffer.ToString();
                if (final.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) return @"\\" + final[8..];
                if (final.StartsWith(@"\\?\", StringComparison.Ordinal)) return final[4..];
                return final;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException) { }
        return full;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(Microsoft.Win32.SafeHandles.SafeFileHandle file, StringBuilder path,
        uint length, uint flags);

    internal async Task DownloadAsync(HttpClient client, string path, Action<int>? progress = null,
        CancellationToken cancellation = default, bool overwrite = false)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        using var response = await client.GetAsync(Download, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != Size)
            throw new InvalidDataException("The installer size does not match the release.");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var output = new FileStream(path, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        long written = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, timeout.Token)) > 0)
        {
            written += read;
            if (written > Size) throw new InvalidDataException("The installer exceeds the release size.");
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
            progress?.Invoke((int)(written * 100 / Size));
        }
        if (written != Size || !hash.GetHashAndReset().AsSpan().SequenceEqual(Digest))
            throw new InvalidDataException("The installer failed release verification.");
    }
}
