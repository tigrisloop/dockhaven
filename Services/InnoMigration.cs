using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.Win32;

namespace Dockhaven.Services;

internal enum MigrationAction { None, Move, AllUsersNotice, PortableNotice, Unsafe }

internal static class InnoMigration
{
    internal const string SetupAsset = AppInstallation.PackId + "-win-Setup.exe";
    internal const string RestartSwitch = "--migrated-from-inno";
    private const string NoticeKey = @"Software\tigrisloop\Dockhaven";
    internal static string PendingCleanup => Path.Combine(AppInstallation.Root, "dockhaven-inno-migration.txt");
    internal static string ReadyEvent(Guid attempt) => $@"Local\Dockhaven.MigrationReady.{attempt:N}";

    internal static MigrationAction Decide(bool installed, bool releaseBuild, InstallScope? scope, bool uncertain) =>
        installed || !releaseBuild ? MigrationAction.None : uncertain ? MigrationAction.Unsafe : scope switch
        {
            InstallScope.CurrentUser => MigrationAction.Move,
            InstallScope.AllUsers => MigrationAction.AllUsersNotice,
            _ => MigrationAction.PortableNotice
        };

    internal static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    internal static bool WasNotified(MigrationAction action)
    {
        using var key = Registry.CurrentUser.OpenSubKey(NoticeKey);
        return key?.GetValue(action.ToString()) is 1;
    }

    internal static void MarkNotified(MigrationAction action)
    {
        using var key = Registry.CurrentUser.CreateSubKey(NoticeKey);
        key.SetValue(action.ToString(), 1);
    }

    internal static bool Overlaps(string left, string right)
    {
        left = Path.TrimEndingDirectorySeparator(Path.GetFullPath(left));
        right = Path.TrimEndingDirectorySeparator(Path.GetFullPath(right));
        return Within(left, right) || Within(right, left);

        static bool Within(string path, string root) => path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsLocalPath(string path) => Regex.IsMatch(path, @"\A[A-Za-z]:\\") &&
        !path[2..].Contains(':') && !path.Contains('/') && !path.Contains('"') && !path.Contains('\0');

    internal static bool HasNoRedirects(string path)
    {
        if (!IsLocalPath(path)) return false;
        for (string? item = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); item is not null; item = Path.GetDirectoryName(item))
        {
            try { if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0) return false; }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return true;
    }

    internal static string? ValidateUninstallCommand(string location, string command)
    {
        if (!IsLocalPath(location)) return null;
        var path = command.Length > 2 && command[0] == '"' && command[^1] == '"' ? command[1..^1] : command;
        if (!IsLocalPath(path) || !Regex.IsMatch(Path.GetFileName(path), @"\Aunins[0-9]+\.exe\z", RegexOptions.IgnoreCase)) return null;
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(location)),
                StringComparison.OrdinalIgnoreCase)) return null;
        return path;
    }

    internal static string? GetUninstaller(string oldExe)
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,
            Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32);
        using var key = root.OpenSubKey(ReleaseUpdate.UninstallKey);
        if (key is null) return null;
        if (key.GetValue("InstallLocation", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string location ||
            key.GetValue("UninstallString", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string command ||
            ValidateUninstallCommand(location, command) is not { } uninstaller ||
            !HasNoRedirects(uninstaller) || !HasNoRedirects(Path.ChangeExtension(uninstaller, ".dat")) ||
            !File.Exists(uninstaller) || !File.Exists(Path.ChangeExtension(uninstaller, ".dat")) ||
            !SafeOldLocation(oldExe, DataFolder.DefaultRoot, DataFolder.Root, AppInstallation.Root) ||
            !string.Equals(ReleaseUpdate.CanonicalPath(Path.Combine(location, AppInstallation.ExeName)), oldExe, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(ReleaseUpdate.CanonicalPath(uninstaller)), Path.GetDirectoryName(oldExe), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The old uninstall registration could not be verified.");
        return uninstaller;
    }

    internal static bool SafeOldLocation(string executable, string defaultData, string activeData, string installRoot)
    {
        var folder = Path.GetDirectoryName(executable);
        return folder is not null && !Overlaps(folder, defaultData) && !Overlaps(folder, activeData) && !Overlaps(folder, installRoot);
    }

    internal static void VerifyDefaultDestination()
    {
        if (!HasNoRedirects(DataFolder.DefaultRoot) || !HasNoRedirects(DataFolder.Root) ||
            !HasNoRedirects(AppInstallation.Root) || Overlaps(AppInstallation.Root, DataFolder.DefaultRoot) ||
            Overlaps(AppInstallation.Root, DataFolder.Root))
            throw new InvalidDataException("The default installation directory overlaps a settings folder or uses a redirect.");
    }

    internal static bool HasCompleteInstallation()
    {
        VerifyDefaultDestination();
        var manifest = Path.Combine(AppInstallation.Root, "current", "sq.version");
        if (!new[] { AppInstallation.Stub, AppInstallation.Current, Path.Combine(AppInstallation.Root, "Update.exe"), manifest }
                .All(file => File.Exists(file) && HasNoRedirects(file))) return false;
        using var reader = XmlReader.Create(manifest, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 65536 });
        return reader.ReadToFollowing("id") && reader.ReadElementContentAsString() == AppInstallation.PackId;
    }

    internal static async Task InstallAsync(string repository, Version version)
    {
        if (HasCompleteInstallation()) return;
        VerifyEmptyDestination();

        var offer = await ReleaseUpdate.CheckAsync(ReleaseUpdate.Client, repository, version).ConfigureAwait(false)
            ?? throw new InvalidDataException("No verified Velopack setup is available for this version.");
        var temp = Path.GetTempPath();
        if (!HasNoRedirects(temp) || Overlaps(temp, DataFolder.DefaultRoot) || Overlaps(temp, DataFolder.Root))
            throw new InvalidDataException("The temporary directory overlaps a settings folder or uses a redirect.");
        var staging = Directory.CreateTempSubdirectory("Dockhaven-migrate-").FullName;
        try
        {
            var setup = Path.Combine(staging, SetupAsset);
            await offer.DownloadAsync(setup).ConfigureAwait(false);
            VerifyEmptyDestination();
            using var lockedSetup = File.Open(setup, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var process = Start(setup, "--silent");
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            if (process.ExitCode != 0 || !HasCompleteInstallation()) throw new IOException("Velopack setup did not finish installing.");
        }
        finally { try { Directory.Delete(staging, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private static void VerifyEmptyDestination()
    {
        VerifyDefaultDestination();
        if (Directory.Exists(AppInstallation.Root) && Directory.EnumerateFileSystemEntries(AppInstallation.Root).Any())
            throw new InvalidDataException("The default installation directory is occupied.");
    }

    internal static void SavePendingMigration(MigrationAction action, string executable)
    {
        var lines = new[] { action.ToString(), executable };
        if (File.Exists(PendingCleanup))
        {
            if (!HasNoRedirects(PendingCleanup) || new FileInfo(PendingCleanup).Length > 8192 ||
                !File.ReadAllLines(PendingCleanup).SequenceEqual(lines)) throw new InvalidDataException();
            return;
        }
        using var writer = new StreamWriter(new FileStream(PendingCleanup, FileMode.CreateNew));
        foreach (var line in lines) writer.WriteLine(line);
    }

    internal static Process Start(string path, params string[] args)
    {
        if (IsElevated() || !ShortcutPolicy.Allowed(path) || !HasNoRedirects(path))
            throw new UnauthorizedAccessException("Open Dockhaven without administrator rights.");
        var info = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(path)! };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new IOException("Windows did not start the process.");
    }
}
