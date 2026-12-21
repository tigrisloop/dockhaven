using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Dockhaven.Services;

/// <summary>Which token the update helper runs with.</summary>
internal enum HandoffMode
{
    /// <summary>Not elevated: the helper is a copy of this process's own standard token.</summary>
    SameStandardToken,
    /// <summary>Elevated with UAC on: the helper gets the signed-in user's standard token.</summary>
    StandardToken,
    /// <summary>Elevated and Windows has no standard token for this account (UAC off, built-in Administrator): there is nothing lower to drop to, so the helper uses the same token. No rights are gained.</summary>
    SameElevatedToken
}

internal enum LaunchDecision { UseExistingPath, UseShellUser, RefuseNoShell, RefuseUserMismatch }

/// <summary>Why an elevated Dockhaven could not hand the update to the signed-in user's standard session.</summary>
internal enum HandoffProblem
{
    /// <summary>The token has no standard twin: UAC is set to never notify, or this is the built-in Administrator. The update then runs with the same token.</summary>
    NoStandardToken,
    /// <summary>Dockhaven was started as a different administrator than the user signed in to Windows.</summary>
    DifferentUser
}

internal sealed class UpdateHandoffException(HandoffProblem problem, string message) : InvalidOperationException(message)
{
    internal HandoffProblem Problem { get; } = problem;
}

internal sealed class DeElevatedLauncher : IDisposable
{
    internal const string HelperSwitch = "--update-as-standard-user";
    internal const string RecoverySwitch = "--failed-update";
    internal const string Ready = "ready";
    internal const string Commit = "commit";
    private const string Accepted = "accepted";
    private const uint TokenQuery = 8;
    private const uint LaunchToken = TokenQuery | 1 | 2;
    private const uint QueryProcess = 0x1000;
    private const uint Synchronize = 0x100000;
    private const uint WaitTimeout = 258;
    private const int TokenStatistics = 10, TokenSessionId = 12, TokenLinkedToken = 19, TokenElevation = 20;
    private const int TokenIntegrityLevel = 25;
    private static readonly TimeSpan PipeTimeout = TimeSpan.FromSeconds(30);
    // The helper starts cold, then queries GitHub (HttpClient allows 20 s) before it replies.
    private static readonly TimeSpan OfferTimeout = TimeSpan.FromSeconds(90);
    private const uint ParentExitMilliseconds = 90_000;

    private readonly NamedPipeServerStream _pipe;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly EventWaitHandle _exitAuthorized;
    private readonly SafeProcessHandle _shell;
    private readonly uint _shellPid;

    private DeElevatedLauncher(NamedPipeServerStream pipe, EventWaitHandle exitAuthorized, SafeProcessHandle shell, uint shellPid)
    {
        _pipe = pipe;
        _reader = new(pipe, leaveOpen: true);
        _writer = new(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        _exitAuthorized = exitAuthorized;
        _shell = shell;
        _shellPid = shellPid;
    }

    internal static LaunchDecision Decide(bool elevated, string? currentUserSid, string? shellUserSid) =>
        !elevated ? LaunchDecision.UseExistingPath :
        shellUserSid is null ? LaunchDecision.RefuseNoShell :
        currentUserSid is null || !string.Equals(currentUserSid, shellUserSid, StringComparison.Ordinal)
            ? LaunchDecision.RefuseUserMismatch : LaunchDecision.UseShellUser;

    /// <summary>Windows says "no such logon session" (1312) when a token has no linked standard token.</summary>
    internal static HandoffProblem? ProblemForTokenError(int code) => code == 1312 ? HandoffProblem.NoStandardToken : null;

    /// <summary>
    /// The UiText key of the message that tells the user the real reason an update failed, or null to keep the generic message.
    /// An all-users install needs the Windows administrator prompt, so a failed hand-off to it gets its own text.
    /// </summary>
    internal static string? FailureTextKey(Exception ex, InstallScope? scope, bool elevated) => ex switch
    {
        UpdateHandoffException { Problem: HandoffProblem.DifferentUser } => "UpdateDifferentUser",
        InvalidOperationException when scope == InstallScope.AllUsers && !elevated => "UpdateNeedsAdminApproval",
        _ => null
    };

    internal static HandoffMode PlanHandoff(bool elevated, bool hasLinkedToken) =>
        !elevated ? HandoffMode.SameStandardToken : hasLinkedToken ? HandoffMode.StandardToken : HandoffMode.SameElevatedToken;

    /// <summary>The helper may run elevated only when Windows has no standard token for the account to drop to.</summary>
    internal static bool HelperMayRunElevated(bool elevated, bool hasLinkedToken) => !elevated || !hasLinkedToken;

    /// <summary>The same user, Windows session and logon (used when there is no standard token and the shell runs elevated too).</summary>
    internal static bool IsSameLogon(string? expectedSid, int expectedSession, long expectedLogon, string? sid, int session, long logon) =>
        expectedSid is not null && string.Equals(expectedSid, sid, StringComparison.Ordinal) && expectedSession == session && expectedLogon == logon;

    /// <summary>True when Windows has a standard (non-elevated) token for the signed-in account, so an elevated Dockhaven can hand the update to it.</summary>
    internal static bool CanDeElevate()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return HasLinkedToken(identity.AccessToken);
    }

    private static bool HasLinkedToken(SafeAccessTokenHandle token)
    {
        try { using var linked = ReadLinkedToken(token); return true; }
        catch (UpdateHandoffException) { return false; }
    }

    internal static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return ReadInt(identity.AccessToken, TokenElevation) != 0 ||
               new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    internal static bool IsSameStandardLogon(string? expectedSid, int expectedSession, long expectedLogon,
        string? sid, int session, long logon, bool elevated) =>
        !elevated && expectedSession == session && expectedLogon == logon &&
        Decide(true, expectedSid, sid) == LaunchDecision.UseShellUser;

    internal static async Task<DeElevatedLauncher> ConnectAsync(bool elevated)
    {
        using var current = WindowsIdentity.GetCurrent();
        SafeAccessTokenHandle? linked = null;
        try { if (elevated) linked = ReadLinkedToken(current.AccessToken); }
        catch (UpdateHandoffException ex) when (ex.Problem == HandoffProblem.NoStandardToken)
        {
            AppLog.Write("Update: no standard token for this account (UAC off or built-in Administrator); the update runs with the same token.");
        }
        using var linkedToken = linked;
        var mode = PlanHandoff(elevated, linked is not null);
        var expected = linked ?? current.AccessToken;
        uint shellPid = ShellPid();
        using var shell = OpenProcess(QueryProcess | Synchronize, false, shellPid);
        if (shell.IsInvalid) throw NativeError("Cannot open the desktop shell");
        using var shellToken = ProcessToken(shell, TokenQuery | 2);
        if (mode == HandoffMode.SameElevatedToken) RequireSameLogon(expected, shellToken);
        else RequireSameStandardLogon(expected, shellToken);
        if (ReadInt(current.AccessToken, TokenSessionId) != ReadInt(expected, TokenSessionId) ||
            TokenSid(current.AccessToken) != TokenSid(expected))
            throw new InvalidOperationException("The linked token is from a different user or Windows session.");

        using var primary = mode == HandoffMode.StandardToken ? DuplicateStandardToken(shellToken, expected) : null;
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Dockhaven path unavailable.");
        var staging = Path.Combine(App.DataDirectory, "updates");
        // Installed builds are self-contained single files. Run a copy so setup can replace the installed EXE.
        var observer = Path.Combine(staging, ObserverName);
        void CopyObserver()
        {
            Directory.CreateDirectory(staging);
            var source = new FileInfo(executable);
            var cached = new FileInfo(observer);
            if (!cached.Exists || cached.Length != source.Length || cached.LastWriteTimeUtc != source.LastWriteTimeUtc)
            {
                try { File.Copy(executable, observer, overwrite: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // An earlier helper still runs from the shared copy; use its own file instead of failing the check.
                    observer = Path.Combine(staging, $"Dockhaven.UpdateHelper.{Guid.NewGuid():N}.exe");
                    File.Copy(executable, observer, overwrite: false);
                }
            }
        }
        // The destination is controlled by the signed-in user. Do every write at standard-user integrity.
        if (primary is not null) WindowsIdentity.RunImpersonated(primary, CopyObserver);
        else CopyObserver();
        string id = Guid.NewGuid().ToString("N");
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(current.User!, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
            AccessControlType.Allow));
        var pipe = NamedPipeServerStreamAcl.Create(PipeName(id), PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
        DeElevatedLauncher? handoff = null;
        EventWaitHandle? exitAuthorized = null;
        try
        {
            var eventSecurity = new EventWaitHandleSecurity();
            eventSecurity.AddAccessRule(new EventWaitHandleAccessRule(current.User!, EventWaitHandleRights.FullControl,
                AccessControlType.Allow));
            exitAuthorized = EventWaitHandleAcl.Create(false, EventResetMode.ManualReset, EventName(id), out bool created,
                eventSecurity);
            if (!created) throw new InvalidOperationException("The update shutdown event already exists.");
            if (ShellPid() != shellPid || WaitForSingleObject(shell, 0) != WaitTimeout)
                throw new InvalidOperationException("The desktop shell changed during update handoff.");
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = @"winsta0\default" };
            var command = new StringBuilder(BuildCommandLine(observer,
                [HelperSwitch, id, Environment.ProcessId.ToString(), shellPid.ToString()]));
            bool started = primary is not null
                ? CreateProcessWithTokenW(primary, 0, observer, command, 0, 0, staging, ref startup, out var child)
                : CreateProcessW(observer, command, 0, 0, false, 0, 0, staging, ref startup, out child);
            if (!started) throw NativeError("Cannot launch the standard-user update helper");
            using var process = new SafeProcessHandle(child.Process, ownsHandle: true);
            using var thread = new SafeWaitHandle(child.Thread, ownsHandle: true);
            using var timeout = new CancellationTokenSource(PipeTimeout);
            await pipe.WaitForConnectionAsync(timeout.Token);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var clientPid) || clientPid != child.ProcessId)
                throw new InvalidOperationException("Unexpected update helper pipe client.");
            var shellReference = OpenProcess(Synchronize, false, shellPid);
            handoff = new(pipe, exitAuthorized, shellReference, shellPid);
            handoff.RequireLiveShell();
            return handoff;
        }
        catch
        {
            if (handoff is null)
            {
                exitAuthorized?.Dispose();
                pipe.Dispose();
            }
            else handoff.Dispose();
            throw;
        }
    }

    private static SafeAccessTokenHandle DuplicateStandardToken(SafeAccessTokenHandle shell, SafeAccessTokenHandle expected)
    {
        if (!DuplicateTokenEx(shell, LaunchToken, 0, 2, 1, out var primary))
            throw NativeError("Cannot duplicate the standard shell token");
        try
        {
            RequireSameStandardLogon(expected, primary);
            return primary;
        }
        catch
        {
            primary.Dispose();
            throw;
        }
    }

    internal async Task<Version?> ReadOfferAsync()
    {
        string? response;
        try { response = await ReadResponseAsync(OfferTimeout); }
        catch (OperationCanceledException)
        {
            throw new IOException($"The update helper did not answer within {OfferTimeout.TotalSeconds:0} seconds (slow network or helper start).");
        }
        if (response == "current") return null;
        if (Version.TryParse(response, out var version) && version.Build >= 0 && version.Revision < 0)
            return version;
        throw new InvalidOperationException("The standard-user update helper did not return a release.");
    }

    internal async Task PrepareAsync(bool automatic)
    {
        RequireLiveShell();
        _writer.WriteLine(automatic ? "auto" : "manual");
        if (await ReadResponseAsync(TimeSpan.FromMinutes(13)) != Ready)
            throw new InvalidOperationException("The standard-user update helper could not prepare setup.");
        RequireLiveShell();
    }

    internal void CommitShutdown()
    {
        RequireLiveShell();
        _writer.WriteLine(Commit);
        // Wait for acknowledgment before the app closes the server handle during shutdown.
        if (ReadResponseAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult() != Accepted)
            throw new InvalidOperationException("The update helper declined to commit shutdown.");
        _exitAuthorized.Set();
    }

    internal static bool CanRunInstaller(string? request, bool parentExited, bool sameShell) =>
        request == Commit && parentExited && sameShell;

    private async Task<string?> ReadResponseAsync(TimeSpan duration)
    {
        using var timeout = new CancellationTokenSource(duration);
        return await _reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
    }

    private void RequireLiveShell()
    {
        if (_shell.IsInvalid || ShellPid() != _shellPid || WaitForSingleObject(_shell, 0) != WaitTimeout)
            throw new InvalidOperationException("The desktop shell changed during update handoff.");
    }

    public void Dispose()
    {
        // AutoFlush sends each protocol message as it is written. Closing the pipe cancels an uncommitted helper.
        _pipe.Dispose();
        _reader.Dispose();
        _exitAuthorized.Dispose();
        _shell.Dispose();
    }

    internal static async Task RunHelperAsync(string id, uint parentPid, uint shellPid)
    {
        if (!Guid.TryParseExact(id, "N", out _) || parentPid == 0 || shellPid == 0 || !HelperMayRunElevated(IsElevated(), CanDeElevate()))
            throw new InvalidOperationException("An update helper requires standard-user permissions.");
        using var pipe = new NamedPipeClientStream(".", PipeName(id), PipeDirection.InOut, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);
        using var connection = new CancellationTokenSource(PipeTimeout);
        await pipe.ConnectAsync(connection.Token);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverPid) || serverPid != parentPid)
            throw new InvalidOperationException("Unexpected update helper pipe server.");
        using var exitAuthorized = EventWaitHandleAcl.OpenExisting(EventName(id), EventWaitHandleRights.Synchronize);
        using var parent = OpenProcess(QueryProcess | Synchronize, false, parentPid);
        using var shell = OpenProcess(QueryProcess | Synchronize, false, shellPid);
        if (parent.IsInvalid || shell.IsInvalid || ShellPid() != shellPid ||
            WaitForSingleObject(shell, 0) != WaitTimeout)
            throw new InvalidOperationException("The original Windows session or Dockhaven installation is unavailable.");
        using var current = WindowsIdentity.GetCurrent();
        using var shellToken = ProcessToken(shell, TokenQuery | 2); // the duplicate right is needed by WindowsPrincipal.IsInRole
        using var parentToken = ProcessToken(parent, TokenQuery);
        var parentPath = new StringBuilder(32768);
        uint pathLength = (uint)parentPath.Capacity;
        if (!QueryFullProcessImageNameW(parent, 0, parentPath, ref pathLength) ||
            ReadInt(parentToken, TokenSessionId) != ReadInt(current.AccessToken, TokenSessionId) ||
            TokenSid(parentToken) != current.User?.Value)
            throw new InvalidOperationException("The update helper's parent is not in this Windows session.");
        string executable = parentPath.ToString();
        var scope = ReleaseUpdate.GetInstallScope(executable, out _, out _)
            ?? throw new InvalidOperationException("The update helper's parent is not a registered Dockhaven installation.");
        bool parentElevated = ReadInt(parentToken, TokenElevation) != 0;
        if (IsElevated()) RequireSameLogon(current.AccessToken, shellToken); // no standard token exists for this account
        else RequireSameStandardLogon(current.AccessToken, shellToken);

        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var fixture = Checks.OpenLocalUpdateFixture(Path.GetDirectoryName(executable));
        var repository = ReleaseUpdate.Repository ?? throw new InvalidOperationException("Update feed unavailable.");
        if (!ReleaseUpdate.TryParseBuildVersion(AboutWindow.Version, out var running))
            throw new InvalidOperationException($"Unrecognized Dockhaven version '{AboutWindow.Version}'.");
        var update = fixture is null ? await ReleaseUpdate.CheckAsync(repository, running, installed: true) :
            await ReleaseUpdate.CheckAsync(fixture, repository, running, installed: true);
        writer.WriteLine(update?.Version.ToString() ?? "current");
        if (update is null) return;
        using var consent = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var approval = await reader.ReadLineAsync(consent.Token);
        var root = Path.Combine(App.DataDirectory, "updates");
        if (approval is not ("manual" or "auto") ||
            (approval == "auto" && (!ReleaseUpdate.CanPrepare(true, scope, update.Version, ReadFailedVersion(root)) ||
                !Preferences.Read().AutoUpdate))) return;
        var staging = Path.Combine(root, "standard-user");
        Directory.CreateDirectory(staging);
        using var lease = new FileStream(Path.Combine(staging, "update.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        var partial = Path.Combine(staging, $"download-{Guid.NewGuid():N}.tmp");
        var setup = Path.Combine(staging, SetupName);
        try
        {
            if (fixture is null) await update.DownloadAsync(partial);
            else await update.DownloadAsync(fixture, partial);
            File.Move(partial, setup, overwrite: true);

            // Hold the file open for reading from verification through setup exit.
            using var verified = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read);
            var digest = await System.Security.Cryptography.SHA256.HashDataAsync(verified);
            bool SameShell() => ShellPid() == shellPid && WaitForSingleObject(shell, 0) == WaitTimeout;
            if (verified.Length != update.Size || !digest.AsSpan().SequenceEqual(update.Digest) ||
                WaitForSingleObject(parent, 0) != WaitTimeout || !SameShell() ||
                scope != ReleaseUpdate.GetInstallScope(executable, out _, out _))
                throw new InvalidOperationException("The staged update, installation, or Windows session changed.");
            await ObserveSetupAsync(id, setup, executable, scope, update.Version, parentElevated,
                parent, exitAuthorized, reader, writer, SameShell, root);
        }
        finally { TryDelete(partial); }
    }

    private static async Task ObserveSetupAsync(string id, string setup, string executable, InstallScope scope,
        Version version, bool parentElevated, SafeProcessHandle parent, EventWaitHandle exitAuthorized,
        StreamReader reader, StreamWriter writer, Func<bool> sameShell, string root)
    {
        using var ready = CreateSetupEvent("Ready", id);
        using var proceed = CreateSetupEvent("Proceed", id);
        using var cancel = CreateSetupEvent("Cancel", id);
        int? setupExitCode = null;
        bool parentExited = false, parentExitedLate = false;
        // The Inno launcher handles UAC and waits for elevated setup. Setup signals Ready before touching files.
        var start = new ProcessStartInfo(setup)
        {
            Arguments = BuildArguments(InstallerArguments(Path.GetDirectoryName(executable)!, scope)
                .Concat([$"/DOCKHAVENHANDOFF={id}", "/SUPPRESSMSGBOXES", "/NOCLOSEAPPLICATIONS", "/RESTARTEXITCODE=3010"])),
            WorkingDirectory = Path.GetDirectoryName(setup)!
        };
        using var installer = Process.Start(start) ?? throw new InvalidOperationException("Cannot launch update setup.");
        var setupExit = installer.WaitForExitAsync();
        try
        {
            var deadline = Stopwatch.StartNew();
            while (!ready.WaitOne(0))
            {
                if (setupExit.IsCompleted)
                {
                    // Setup ended before it said Ready: the administrator prompt was declined (or setup failed). Remember
                    // this version so the prompt does not come back every six hours; a newer release is tried again.
                    RememberRefusedVersion(root, version);
                    throw new InvalidOperationException($"Update setup ended before shutdown (exit {installer.ExitCode}).");
                }
                if (deadline.Elapsed >= TimeSpan.FromMinutes(2))
                    throw new InvalidOperationException("Update setup did not become ready in time.");
                await Task.WhenAny(setupExit, Task.Delay(100));
            }

            writer.WriteLine(Ready);
            // Closing the pipe cancels an uncommitted handoff, including a veto from the dock.
            string? request = await reader.ReadLineAsync();
            if (request != Commit || !sameShell()) return;
            writer.WriteLine(Accepted);
            parentExited = await Task.Run(() => WaitForSingleObject(parent, ParentExitMilliseconds) == 0);
            if (!exitAuthorized.WaitOne(0) || !CanRunInstaller(request, parentExited, sameShell()) || setupExit.IsCompleted)
                throw new InvalidOperationException("Dockhaven or its original desktop shell changed during the update.");

            TryWriteMarker(root, version, parentElevated);
            proceed.Set();
            await setupExit;
            setupExitCode = installer.ExitCode;
        }
        finally
        {
            cancel.Set();
            bool shutdownAuthorized = exitAuthorized.WaitOne(0);
            if (shutdownAuthorized && !parentExited)
            {
                // Setup is canceled after the deadline. Wait to reopen until the old process releases its mutex.
                var result = await Task.Run(() => WaitForSingleObject(parent, uint.MaxValue));
                parentExited = result == 0;
                parentExitedLate = parentExited;
            }
            if (ShouldRecoverUpdate(shutdownAuthorized, parentExited, setupExitCode))
            {
                try { await setupExit; }
                finally { RecoverUpdate(executable, root, version, setupExitCode, parentExitedLate); }
            }
        }
    }

    private static EventWaitHandle CreateSetupEvent(string stage, string id)
    {
        var security = new EventWaitHandleSecurity();
        using var identity = WindowsIdentity.GetCurrent();
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        security.AddAccessRule(new EventWaitHandleAccessRule(identity.User!, EventWaitHandleRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new EventWaitHandleAccessRule(admins,
            EventWaitHandleRights.Synchronize | EventWaitHandleRights.Modify, AccessControlType.Allow));
        var signal = EventWaitHandleAcl.Create(false, EventResetMode.ManualReset, $@"Local\Dockhaven.Update.Setup{stage}.{id}",
            out bool created, security);
        if (created) return signal;
        signal.Dispose();
        throw new InvalidOperationException("The update setup event already exists.");
    }

    /// <summary>A dock that only exited late is not a setup failure, so it must not block this release's automatic updates.</summary>
    internal static bool ShouldRecordFailedVersion(bool parentExitedLate) => !parentExitedLate;

    /// <summary>Records a version whose setup ended before it was ready (a declined Windows administrator prompt), so automatic updates skip it.</summary>
    internal static void RememberRefusedVersion(string directory, Version version)
    {
        try { WriteFailedVersion(directory, version); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { AppLog.Write($"Could not save the refused update version: {ex.Message}"); }
    }

    internal static bool ShouldRecoverUpdate(bool shutdownAuthorized, bool parentExited, int? setupExitCode) =>
        shutdownAuthorized && parentExited && setupExitCode is not (0 or 3010); // 3010 is success with a reboot pending.

    private static void RecoverUpdate(string executable, string directory, Version version, int? setupExitCode,
        bool parentExitedLate)
    {
        TryDelete(Path.Combine(directory, MarkerName));
        if (ShouldRecordFailedVersion(parentExitedLate))
        {
            try { WriteFailedVersion(directory, version); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { AppLog.Write($"Could not save the failed update version: {ex.Message}"); }
        }
        AppLog.Write($"Update stopped after shutdown (setup exit {setupExitCode?.ToString() ?? "unavailable"}). Reopening Dockhaven.");
        try
        {
            using var restarted = Process.Start(new ProcessStartInfo(executable)
            {
                Arguments = $"--restart {RecoverySwitch} {version}",
                WorkingDirectory = Path.GetDirectoryName(executable)!
            });
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            AppLog.Write($"Could not reopen Dockhaven after a failed update: {ex.Message}");
        }

        var language = Preferences.Read().Arabic ? Models.AppLanguage.Arabic :
            new DockSettingsStore().Load().Settings.Language;
        UiText.Current.SetLanguage(language);
        System.Windows.MessageBox.Show(UiText.Get("UpdateRecovery"), "Dockhaven",
            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
    }

    internal static string[] InstallerArguments(string directory, InstallScope scope) =>
        ["/SP-", "/SILENT", "/NORESTART", "/DOCKHAVENUPDATE=1",
            scope == InstallScope.AllUsers ? "/ALLUSERS" : "/CURRENTUSER", $"/DIR={directory}"];

    internal static string BuildCommandLine(string executable, IReadOnlyList<string> arguments)
    {
        return Quote(executable, always: true) + " " + BuildArguments(arguments);
    }

    private static string BuildArguments(IEnumerable<string> arguments) => string.Join(" ", arguments.Select(argument =>
        argument.StartsWith("/DIR=", StringComparison.Ordinal) ? "/DIR=" + Quote(argument[5..], always: true) : Quote(argument)));

    private static string Quote(string value, bool always = false)
    {
        if (!always && value.Length > 0 && !value.Any(c => char.IsWhiteSpace(c) || c == '"')) return value;
        // Windows argv parsing requires doubling backslashes before a quote and at the end of a quoted argument.
        return "\"" + System.Text.RegularExpressions.Regex.Replace(value, "(\\\\*)(\"|$)",
            match => match.Groups[1].Value + match.Groups[1].Value +
                     (match.Groups[2].Length != 0 ? "\\\"" : "")) + "\"";
    }

    private const string MarkerName = "elevated-update.flag";
    private const string FailedVersionName = "failed-update.flag";
    private const string ObserverName = "Dockhaven.UpdateHelper.exe";
    private const string SetupName = "Dockhaven-Setup.exe";

    internal static void WriteFailedVersion(string directory, Version version) =>
        WriteUpdateFlag(directory, FailedVersionName, version.ToString());

    internal static Version? ReadFailedVersion(string directory)
    {
        try
        {
            return Version.TryParse(File.ReadAllText(Path.Combine(directory, FailedVersionName)), out var failed)
                ? failed : null;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { AppLog.Write($"Could not read the failed update version: {ex.Message}"); return null; }
    }

    private static void TryWriteMarker(string directory, Version version, bool elevated)
    {
        try { WriteMarker(directory, version, DateTimeOffset.UtcNow, elevated); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { AppLog.Write($"Could not save update restart notice: {ex.Message}"); }
    }

    internal static void WriteMarker(string directory, Version version, DateTimeOffset now, bool elevated = true) =>
        WriteUpdateFlag(directory, MarkerName, $"{version}\n{now.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n{elevated}");

    private static void WriteUpdateFlag(string directory, string name, string value)
    {
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, value);
            File.Move(temporary, Path.Combine(directory, name), overwrite: true);
        }
        finally { TryDelete(temporary); }
    }

    internal static bool TakeMarker(string directory, Version running, DateTimeOffset now, out bool elevated)
    {
        elevated = false;
        string claimed = Path.Combine(directory, $"{Guid.NewGuid():N}.flag");
        try
        {
            File.Move(Path.Combine(directory, MarkerName), claimed);
            // The winner owns the file now; a scanner may hold it for a moment, so retry the read briefly.
            string[] lines;
            for (var attempt = 0; ; attempt++)
            {
                try { lines = File.ReadAllLines(claimed); break; }
                catch (IOException) when (attempt < 5) { Thread.Sleep(30); }
            }
            if (lines.Length is not (2 or 3) || lines[0] != running.ToString() ||
                !long.TryParse(lines[1], System.Globalization.CultureInfo.InvariantCulture, out long created) ||
                created > now.UtcTicks || created < now.UtcTicks - TimeSpan.FromMinutes(10).Ticks) return false;

            // Older observers wrote this marker only for an elevated update.
            if (lines.Length == 3) return bool.TryParse(lines[2], out elevated);
            elevated = true;
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { AppLog.Write($"Could not read update restart notice: {ex.Message}"); return false; }
        finally { TryDelete(claimed); }
    }

    internal static async Task CleanStagedUpdateAsync(string directory, bool legacyOnly = false)
    {
        if (!Directory.Exists(directory)) return;
        var staging = Path.Combine(directory, "standard-user");
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                File.Delete(Path.Combine(directory, SetupName)); // The 1.1.5 updater did not use a staging subfolder.
                if (legacyOnly) return;
                // The installer can start the new dock before the observer has released its files.
                FileStream? lease = null;
                try { lease = new FileStream(Path.Combine(staging, "update.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { } // nothing staged
                using (lease)
                {
                    File.Delete(Path.Combine(staging, SetupName));
                    File.Delete(Path.Combine(directory, ObserverName));
                    foreach (var extra in Directory.EnumerateFiles(directory, "Dockhaven.UpdateHelper.*.exe").ToList()) File.Delete(extra);
                }
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 9) AppLog.Write($"Could not clean staged update files: {ex.Message}");
                else await Task.Delay(TimeSpan.FromSeconds(1));
            }
        }
    }

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string PipeName(string id) => $"Dockhaven.Update.{id}";
    private static string EventName(string id) => $@"Local\Dockhaven.Update.Exit.{id}";

    private static uint ShellPid()
    {
        var window = GetShellWindow();
        return window != 0 && GetWindowThreadProcessId(window, out uint pid) != 0 ? pid : 0;
    }

    private static SafeAccessTokenHandle ProcessToken(SafeProcessHandle process, uint rights)
    {
        if (!OpenProcessToken(process, rights, out var token)) throw NativeError("Cannot query the process token");
        return token;
    }

    private static void RequireSameStandardLogon(SafeAccessTokenHandle expected, SafeAccessTokenHandle actual)
    {
        using var identity = new WindowsIdentity(actual.DangerousGetHandle());
        if (!IsSameStandardLogon(TokenSid(expected), ReadInt(expected, TokenSessionId), ReadLogon(expected),
                identity.User?.Value, ReadInt(actual, TokenSessionId), ReadLogon(actual),
                ReadInt(actual, TokenElevation) != 0 || !HasMediumIntegrity(actual) || new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)))
            throw new UpdateHandoffException(HandoffProblem.DifferentUser, "The desktop shell does not have the original user's standard session token.");
    }

    private static void RequireSameLogon(SafeAccessTokenHandle expected, SafeAccessTokenHandle actual)
    {
        using var identity = new WindowsIdentity(actual.DangerousGetHandle());
        if (!IsSameLogon(TokenSid(expected), ReadInt(expected, TokenSessionId), ReadLogon(expected),
                identity.User?.Value, ReadInt(actual, TokenSessionId), ReadLogon(actual)))
            throw new UpdateHandoffException(HandoffProblem.DifferentUser, "The desktop shell belongs to a different user, session or logon than Dockhaven.");
    }

    private static bool HasMediumIntegrity(SafeAccessTokenHandle token)
    {
        int size = 64; // TOKEN_MANDATORY_LABEL with a mandatory integrity SID
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!GetTokenInformationPointer(token, TokenIntegrityLevel, buffer, size, out _))
                throw NativeError("Cannot inspect token integrity");
            var sid = Marshal.ReadIntPtr(buffer);
            var count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
            var level = Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
            return level is >= 0x2000 and < 0x3000;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static string? TokenSid(SafeAccessTokenHandle token)
    {
        using var identity = new WindowsIdentity(token.DangerousGetHandle());
        return identity.User?.Value;
    }

    private static SafeAccessTokenHandle ReadLinkedToken(SafeAccessTokenHandle token)
    {
        var buffer = new byte[IntPtr.Size];
        if (!GetTokenInformation(token, TokenLinkedToken, buffer, buffer.Length, out _))
        {
            var code = Marshal.GetLastWin32Error();
            if (ProblemForTokenError(code) is { } problem)
                throw new UpdateHandoffException(problem, $"No linked standard-user token is available (Windows error {code}): UAC is off or this is the built-in Administrator.");
            throw new Win32Exception(code, $"No linked standard-user token is available (Windows error {code}).");
        }
        return new(IntPtr.Size == sizeof(long) ? (nint)BitConverter.ToInt64(buffer) : BitConverter.ToInt32(buffer));
    }

    private static int ReadInt(SafeAccessTokenHandle token, int field)
    {
        var buffer = new byte[sizeof(int)];
        if (!GetTokenInformation(token, field, buffer, buffer.Length, out _))
            throw NativeError("Cannot inspect Windows token");
        return BitConverter.ToInt32(buffer);
    }

    private static long ReadLogon(SafeAccessTokenHandle token)
    {
        // TOKEN_STATISTICS starts with the token ID and the logon session's AuthenticationId (both LUIDs).
        var buffer = new byte[56];
        if (!GetTokenInformation(token, TokenStatistics, buffer, buffer.Length, out _))
            throw NativeError("Cannot inspect Windows logon session");
        return BitConverter.ToInt64(buffer, sizeof(long));
    }

    private static Win32Exception NativeError(string message)
    {
        int code = Marshal.GetLastWin32Error();
        return new(code, $"{message} (Windows error {code}).");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        internal int Size;
        internal string? Reserved, Desktop, Title;
        internal int X, Y, Width, Height, XChars, YChars, Fill, Flags;
        internal short ShowWindow, ReservedSize;
        internal nint ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        internal nint Process, Thread;
        internal uint ProcessId, ThreadId;
    }

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int field, [Out] byte[] buffer,
        int length, out int requiredLength);

    [DllImport("advapi32.dll", EntryPoint = "GetTokenInformation", SetLastError = true)]
    private static extern bool GetTokenInformationPointer(SafeAccessTokenHandle token, int field, nint buffer,
        int length, out int requiredLength);

    [DllImport("advapi32.dll")]
    private static extern nint GetSidSubAuthorityCount(nint sid);

    [DllImport("advapi32.dll")]
    private static extern nint GetSidSubAuthority(nint sid, uint index);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder path, ref uint size);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(SafeAccessTokenHandle token, uint access, nint attributes,
        int impersonation, int type, out SafeAccessTokenHandle duplicate);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateProcessWithTokenW(SafeAccessTokenHandle token, uint logonFlags, string application,
        StringBuilder command, uint flags, nint environment, string directory, ref StartupInfo startup,
        out ProcessInformation process);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateProcessW(string application, StringBuilder command, nint processSecurity,
        nint threadSecurity, bool inherit, uint flags, nint environment, string directory, ref StartupInfo startup,
        out ProcessInformation process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);
}

