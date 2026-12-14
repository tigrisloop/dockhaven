using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Dockhaven.Services;

internal enum LaunchDecision { UseExistingPath, UseShellUser, RefuseNoShell, RefuseUserMismatch }

internal sealed class DeElevatedLauncher : IDisposable
{
    internal const string HelperSwitch = "--update-as-standard-user";
    internal const string Ready = "ready";
    internal const string Commit = "commit";
    private const string Accepted = "accepted";
    private const uint TokenQuery = 8;
    private const uint LaunchToken = TokenQuery | 1 | 2;
    private const uint QueryProcess = 0x1000;
    private const uint Synchronize = 0x100000;
    private const uint WaitTimeout = 258;
    private const uint CreateSuspended = 4;
    private const int TokenStatistics = 10, TokenSessionId = 12, TokenLinkedToken = 19, TokenElevation = 20;
    private const int TokenIntegrityLevel = 25;
    private static readonly TimeSpan PipeTimeout = TimeSpan.FromSeconds(30);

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

    internal static async Task<DeElevatedLauncher> ConnectAsync()
    {
        using var current = WindowsIdentity.GetCurrent();
        using var linked = ReadLinkedToken(current.AccessToken);
        uint shellPid = ShellPid();
        using var shell = OpenProcess(QueryProcess | Synchronize, false, shellPid);
        if (shell.IsInvalid) throw NativeError("Cannot open the desktop shell");
        using var shellToken = ProcessToken(shell, TokenQuery | 2);
        RequireSameStandardLogon(linked, shellToken);
        if (ReadInt(current.AccessToken, TokenSessionId) != ReadInt(linked, TokenSessionId) ||
            TokenSid(current.AccessToken) != TokenSid(linked))
            throw new InvalidOperationException("The linked token is from a different user or Windows session.");

        if (!DuplicateTokenEx(shellToken, LaunchToken, 0, 2, 1, out var primary))
            throw NativeError("Cannot duplicate the standard shell token");
        using (primary)
        {
            RequireSameStandardLogon(linked, primary);
            var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Dockhaven path unavailable.");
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
                var command = BuildCommandLine(executable,
                    [HelperSwitch, id, Environment.ProcessId.ToString(), shellPid.ToString()]);
                if (!CreateProcessWithTokenW(primary, 0, executable, new StringBuilder(command), 0, 0,
                        Path.GetDirectoryName(executable)!, ref startup, out var child))
                    throw NativeError("Cannot launch the standard-user update helper");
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
    }

    internal async Task<Version?> ReadOfferAsync()
    {
        var response = await ReadResponseAsync(PipeTimeout);
        if (response == "current") return null;
        if (Version.TryParse(response, out var version) && version.Build >= 0 && version.Revision < 0)
            return version;
        throw new InvalidOperationException("The standard-user update helper did not return a release.");
    }

    internal async Task PrepareAsync(bool automatic)
    {
        RequireLiveShell();
        _writer.WriteLine(automatic ? "auto" : "manual");
        if (await ReadResponseAsync(TimeSpan.FromMinutes(11)) != Ready)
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
        if (!Guid.TryParseExact(id, "N", out _) || parentPid == 0 || shellPid == 0 || IsElevated())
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
        var scope = ReleaseUpdate.GetInstallScope();
        if (parent.IsInvalid || shell.IsInvalid || ShellPid() != shellPid ||
            WaitForSingleObject(shell, 0) != WaitTimeout || scope is null)
            throw new InvalidOperationException("The original Windows session or Dockhaven installation is unavailable.");
        using var current = WindowsIdentity.GetCurrent();
        using var shellToken = ProcessToken(shell, TokenQuery | 2); // the duplicate right is needed by WindowsPrincipal.IsInRole
        using var parentToken = ProcessToken(parent, TokenQuery);
        var parentPath = new StringBuilder(32768);
        uint pathLength = (uint)parentPath.Capacity;
        if (!QueryFullProcessImageNameW(parent, 0, parentPath, ref pathLength) ||
            !string.Equals(parentPath.ToString(), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) ||
            ReadInt(parentToken, TokenElevation) == 0 ||
            ReadInt(parentToken, TokenSessionId) != ReadInt(current.AccessToken, TokenSessionId) ||
            TokenSid(parentToken) != current.User?.Value)
            throw new InvalidOperationException("The update helper's parent is not this elevated Dockhaven installation.");
        RequireSameStandardLogon(current.AccessToken, shellToken);

        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var fixture = Checks.OpenLocalUpdateFixture();
        var repository = ReleaseUpdate.Repository ?? throw new InvalidOperationException("Update feed unavailable.");
        var running = Version.Parse(AboutWindow.Version);
        var update = fixture is null ? await ReleaseUpdate.CheckAsync(repository, running, installed: true) :
            await ReleaseUpdate.CheckAsync(fixture, repository, running, installed: true);
        writer.WriteLine(update?.Version.ToString() ?? "current");
        if (update is null) return;
        using var consent = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var approval = await reader.ReadLineAsync(consent.Token);
        if (approval is not ("manual" or "auto") || (approval == "auto" && !Preferences.Read().AutoUpdate)) return;

        var root = Path.Combine(App.DataDirectory, "updates");
        var staging = Path.Combine(root, "standard-user");
        Directory.CreateDirectory(staging);
        using var lease = new FileStream(Path.Combine(staging, "update.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        var partial = Path.Combine(staging, $"download-{Guid.NewGuid():N}.tmp");
        var setup = Path.Combine(staging, "Dockhaven-Setup.exe");
        var staged = false;
        var resumed = false;
        try
        {
            if (fixture is null) await update.DownloadAsync(partial);
            else await update.DownloadAsync(fixture, partial);
            File.Move(partial, setup, overwrite: true);
            staged = true;

            // Lock and reverify the actual executable before Windows maps it. Setup's initial thread stays
            // suspended until the elevated process commits shutdown and its executable has been released.
            using var verified = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read);
            var digest = await System.Security.Cryptography.SHA256.HashDataAsync(verified);
            if (verified.Length != update.Size || !digest.AsSpan().SequenceEqual(update.Digest) ||
                WaitForSingleObject(parent, 0) != WaitTimeout || ShellPid() != shellPid || WaitForSingleObject(shell, 0) != WaitTimeout)
                throw new InvalidOperationException("The staged update or the original Windows session changed.");
            var installDirectory = Path.GetDirectoryName(Environment.ProcessPath)!;
            if (scope != ReleaseUpdate.GetInstallScope())
                throw new InvalidOperationException("Dockhaven's install scope changed while preparing the update.");
            var command = BuildCommandLine(setup, InstallerArguments(installDirectory, scope.Value));
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
            if (!CreateProcessW(setup, new StringBuilder(command), 0, 0, false, CreateSuspended, 0,
                    staging, ref startup, out var installer))
                throw NativeError("Cannot prepare the standard-user installer");
            using var process = new SafeProcessHandle(installer.Process, ownsHandle: true);
            using var thread = new SafeWaitHandle(installer.Thread, ownsHandle: true);
            try
            {
                writer.WriteLine(Ready);
                // The parent closes this pipe on cancellation, including when its dock vetoes shutdown.
                string? request = await reader.ReadLineAsync();
                if (request != Commit || ShellPid() != shellPid || WaitForSingleObject(shell, 0) != WaitTimeout)
                    return;
                writer.WriteLine(Accepted);
                bool parentExited = await Task.Run(() => WaitForSingleObject(parent, 30000) == 0);
                if (!exitAuthorized.WaitOne(0) ||
                    !CanRunInstaller(request, parentExited, ShellPid() == shellPid && WaitForSingleObject(shell, 0) == WaitTimeout))
                {
                    if (request == Commit) AppLog.Write("Update canceled after commit: Dockhaven or its original desktop shell changed.");
                    return;
                }

                TryWriteMarker(root, update.Version);
                if (ResumeThread(thread) != 1)
                {
                    var error = NativeError("Cannot start the prepared standard-user installer");
                    TryDelete(Path.Combine(root, MarkerName));
                    throw error;
                }
                resumed = true;
            }
            finally
            {
                if (!resumed)
                {
                    TerminateProcess(process, 1);
                    WaitForSingleObject(process, 5000);
                }
            }
        }
        finally
        {
            if (!resumed)
            {
                TryDelete(partial);
                if (staged) TryDelete(setup);
            }
        }
    }

    internal static string[] InstallerArguments(string directory, InstallScope scope) =>
        ["/SP-", "/SILENT", "/NORESTART", "/DOCKHAVENUPDATE=1",
            scope == InstallScope.AllUsers ? "/ALLUSERS" : "/CURRENTUSER", $"/DIR={directory}"];

    internal static string BuildCommandLine(string executable, IReadOnlyList<string> arguments)
    {
        return string.Join(" ", new[] { Quote(executable, always: true) }.Concat(arguments.Select(argument =>
            argument.StartsWith("/DIR=", StringComparison.Ordinal) ? "/DIR=" + Quote(argument[5..], always: true) : Quote(argument))));
    }

    private static string Quote(string value, bool always = false)
    {
        if (!always && value.Length > 0 && !value.Any(c => char.IsWhiteSpace(c) || c == '"')) return value;
        // Windows argv parsing requires doubling backslashes before a quote and at the end of a quoted argument.
        return "\"" + System.Text.RegularExpressions.Regex.Replace(value, "(\\\\*)(\"|$)",
            match => match.Groups[1].Value + match.Groups[1].Value +
                     (match.Groups[2].Length != 0 ? "\\\"" : "")) + "\"";
    }

    private const string MarkerName = "elevated-update.flag";

    private static void TryWriteMarker(string directory, Version version)
    {
        try { WriteMarker(directory, version, DateTimeOffset.UtcNow); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { AppLog.Write($"Could not save update restart notice: {ex.Message}"); }
    }

    internal static void WriteMarker(string directory, Version version, DateTimeOffset now)
    {
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, $"{version}\n{now.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            File.Move(temporary, Path.Combine(directory, MarkerName), overwrite: true);
        }
        finally { TryDelete(temporary); }
    }

    internal static bool TakeMarker(string directory, Version running, DateTimeOffset now)
    {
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
            return lines is [var version, var ticks] && version == running.ToString() &&
                long.TryParse(ticks, System.Globalization.CultureInfo.InvariantCulture, out long created) &&
                created <= now.UtcTicks && created >= now.UtcTicks - TimeSpan.FromMinutes(10).Ticks;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { AppLog.Write($"Could not read update restart notice: {ex.Message}"); return false; }
        finally { TryDelete(claimed); }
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
            throw new InvalidOperationException("The desktop shell does not have the original user's standard session token.");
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
            throw NativeError("No linked standard-user token is available");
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
    private static extern uint ResumeThread(SafeWaitHandle thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);
}

