using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Dockhaven.Services;

/// <summary>
/// The four choices of Win+P (PC screen only, Duplicate, Extend, Second screen only) through SetDisplayConfig. A change is a trial: a
/// second copy of Dockhaven (the guard) remembers what was on and puts it back unless the person says "Keep" within 15 seconds. It is a
/// process of its own, so that a black screen repairs itself also when the dock hangs, closes or crashes in those seconds. While the PC
/// is locked, asleep or showing a prompt of Windows the guard may not change anything: it goes on trying until it may.
/// </summary>
internal static class DisplayMode
{
    /// <summary>The values are both DISPLAYCONFIG_TOPOLOGY_ID and the SDC_TOPOLOGY flags.</summary>
    internal enum Mode : uint { PcOnly = 1, Duplicate = 2, Extend = 4, SecondOnly = 8 }

    internal enum Outcome { Ignored, NotChanged, Kept, WentBack, BackFailed, GoingBack }

    /// <summary>The paths and modes of the displays that were on, exactly as QueryDisplayConfig gave them.</summary>
    internal sealed record Layout(byte[] Paths, byte[] Modes);

    /// <summary>SetDisplayConfig: a layout of its own, or (null) a topology named in the flags. A test stands in here.</summary>
    internal delegate int SetConfig(Layout? layout, uint flags);

    internal const uint UseSupplied = 0x20, Validate = 0x40, Apply = 0x80, SaveToDatabase = 0x200, AllowChanges = 0x400;
    internal const string GuardSwitch = "--display-guard";
    private const string GuardName = @"Local\Dockhaven.Display.guard";
    internal const int KeepSeconds = 15;

    /// <summary>The guard's exit codes; not 1 or -1, which is what ending it from outside leaves behind.</summary>
    internal const int Kept = 0, WentBack = 10, Failed = 11, NoWayBack = 12;

    private const int PathSize = 72, ModeSize = 64;
    private const uint AllPaths = 1, ActivePaths = 2, DatabaseCurrent = 4;
    /// <summary>ERROR_ACCESS_DENIED: not the desktop of this session now. ERROR_GEN_FAILURE: the driver, for example right after waking.</summary>
    private const int AccessDenied = 5, GeneralFailure = 31, BusyTries = 5;

    // ---- What there is now --------------------------------------------------------------------

    /// <summary>The mode Windows' database says is on, or null when it cannot be read.</summary>
    internal static Mode? Current()
    {
        if (GetDisplayConfigBufferSizes(DatabaseCurrent, out var paths, out var modes) != 0) return null;
        var error = QueryDisplayConfig(DatabaseCurrent, ref paths, new byte[paths * PathSize], ref modes, new byte[modes * ModeSize], out var topology);
        return ToMode(error, topology);
    }

    internal static Mode? ToMode(int error, uint topology) => error == 0 && Enum.IsDefined((Mode)topology) ? (Mode)topology : null;

    /// <summary>How many monitors are plugged in, on or not (0: not readable).</summary>
    internal static int Connected() => Query(AllPaths) is { } all ? CountConnected(all.Paths) : 0;

    /// <summary>The different targets among all possible paths that Windows calls available.</summary>
    internal static int CountConnected(byte[] paths)
    {
        var targets = new HashSet<(long Adapter, uint Id)>();
        for (var at = 0; at + PathSize <= paths.Length; at += PathSize)
            if (BitConverter.ToInt32(paths, at + 60) != 0) // targetInfo.targetAvailable
                targets.Add((BitConverter.ToInt64(paths, at + 20), BitConverter.ToUInt32(paths, at + 28)));
        return targets.Count;
    }

    /// <summary>With one monitor only "PC screen only" is open; with an unreadable count Windows' own check decides.</summary>
    internal static bool Available(Mode mode, int connected) => mode == Mode.PcOnly || connected != 1;

    private static Layout? Query(uint flags)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (GetDisplayConfigBufferSizes(flags, out var pathCount, out var modeCount) != 0) return null;
            var paths = new byte[pathCount * PathSize];
            var modes = new byte[modeCount * ModeSize];
            var error = QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, 0);
            if (error == 0) return new(paths[..(pathCount * PathSize)], modes[..(modeCount * ModeSize)]);
            if (error != 122 /* ERROR_INSUFFICIENT_BUFFER: a display came between the two calls */) return null;
        }
        return null;
    }

    private static int Set(Layout? layout, uint flags) => layout is null
        ? SetDisplayConfig(0, null, 0, null, flags)
        : SetDisplayConfig(layout.Paths.Length / PathSize, layout.Paths, layout.Modes.Length / ModeSize, layout.Modes, flags);

    // ---- The guard ----------------------------------------------------------------------------

    /// <summary>What the dock and its guard tell each other: named events of this Windows session.</summary>
    internal sealed class Signals(string id) : IDisposable
    {
        internal EventWaitHandle Ready { get; } = Open(id, "ready");
        internal EventWaitHandle Applied { get; } = Open(id, "applied");
        internal EventWaitHandle Keep { get; } = Open(id, "keep");
        internal EventWaitHandle Back { get; } = Open(id, "back");
        internal EventWaitHandle Trying { get; } = Open(id, "trying");

        private static EventWaitHandle Open(string id, string name) => new(false, EventResetMode.ManualReset, $@"Local\Dockhaven.Display.{id}.{name}");

        public void Dispose()
        {
            Ready.Dispose();
            Applied.Dispose();
            Keep.Dispose();
            Back.Dispose();
            Trying.Dispose();
        }
    }

    /// <summary>
    /// A guard is there, this dock's or one of a dock before it. An update must wait then: it ends every process of the install
    /// folder, and with the guard the way back is gone.
    /// </summary>
    internal static bool GuardRuns(string name = GuardName)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var one)) return false;
        one.Dispose();
        return true;
    }

    internal static bool IsGuard(string[] commandLine) => commandLine is [_, GuardSwitch, _, _];

    /// <summary>The whole life of the guard process: "Dockhaven.exe --display-guard dock's-process-id trial-id".</summary>
    internal static int RunGuard(string[] commandLine) => RunGuard(commandLine, () => (Query(ActivePaths), Current()), Set, GuardName);

    internal static int RunGuard(string[] commandLine, Func<(Layout? Now, Mode? Previous)> read, SetConfig set, string only)
    {
        if (commandLine is not [_, GuardSwitch, var process, var id] || !int.TryParse(process, out var dockId) || !Guid.TryParseExact(id, "N", out _))
            return NoWayBack;
        // The last level a program may ask for: at sign-out and shutdown Windows ends this process after the dock, so that there
        // is someone to hear "go back". A refusal changes nothing else, so the answer is not looked at.
        SetProcessShutdownParameters(0x100, 0);
        try
        {
            using var dock = Process.GetProcessById(dockId);
            using var gone = new ManualResetEvent(false) { SafeWaitHandle = new SafeWaitHandle(dock.Handle, ownsHandle: false) };
            using var signals = new Signals(id);
            return Watch(signals, gone, read, set, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(KeepSeconds), only);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            AppLog.Write("Display mode: the guard could not watch the dock: " + ex.Message);
            return NoWayBack;
        }
    }

    /// <summary>
    /// Remembers what is on, says it is ready, gives the dock <paramref name="applyLimit"/> to make the change and the person
    /// <paramref name="keepLimit"/> to keep it. Anything but "keep" (silence, "go back", a dock that is gone) puts the old setup back.
    /// While Windows gives no access it tries again every <paramref name="pace"/> (a second), and still takes "keep" from a person who
    /// is back and sees the picture. <paramref name="only"/> names the one guard there may be: two of them would take turns.
    /// </summary>
    internal static int Watch(Signals signals, WaitHandle dockGone, Func<(Layout? Now, Mode? Previous)> read, SetConfig set, TimeSpan applyLimit, TimeSpan keepLimit,
        string only, TimeSpan? pace = null)
    {
        using var one = new EventWaitHandle(false, EventResetMode.ManualReset, only, out var alone);
        if (!alone)
        {
            AppLog.Write("Display mode: the way back of an earlier change is still waiting, so there is no new change");
            return NoWayBack;
        }
        var before = read();
        if (before is (null, null)) return NoWayBack; // and no "ready": without a way back the dock changes nothing
        signals.Ready.Set();
        WaitHandle.WaitAny([signals.Applied, dockGone], applyLimit);
        if (WaitHandle.WaitAny([signals.Keep, signals.Back, dockGone], keepLimit) == 0) return Kept;
        var back = GoBack(before, set, () =>
        {
            signals.Trying.Set(); // the dock leaves the way back to this process
            return !signals.Keep.WaitOne(pace ?? TimeSpan.FromSeconds(1));
        });
        return back ? WentBack : signals.Keep.WaitOne(0) ? Kept : Failed;
    }

    /// <summary>
    /// The exact layout that was on; failing that the mode it was in; failing that the PC's own screen. <paramref name="wait"/> (none:
    /// each is tried once) pauses before the same one is tried again, while there is no access and a few times for a busy driver; when
    /// it answers false, nothing more is tried.
    /// </summary>
    internal static bool GoBack((Layout? Now, Mode? Previous) before, SetConfig set, Func<bool>? wait = null)
    {
        bool stopped = false, said = false;
        int Try(Layout? layout, uint flags)
        {
            for (var busy = 0; ;)
            {
                var result = set(layout, flags);
                if (wait is null || result != AccessDenied && (result != GeneralFailure || ++busy >= BusyTries)) return result;
                if (result == AccessDenied && !said)
                {
                    said = true;
                    AppLog.Write("Display mode: Windows gives no access now (locked, asleep or one of its prompts), trying again until it does");
                }
                if (wait()) continue;
                stopped = true;
                return result;
            }
        }

        var error = before.Now is { } now ? Try(now, Apply | UseSupplied | AllowChanges | SaveToDatabase) : -1;
        if (error != 0 && !stopped && before.Previous is { } previous) error = Try(null, Apply | (uint)previous);
        if (error != 0 && !stopped && before.Previous != Mode.PcOnly) error = Try(null, Apply | (uint)Mode.PcOnly);
        if (!stopped)
            AppLog.Write(error == 0 ? "Display mode: put the previous display setup back" : $"Display mode: the previous display setup could not be put back (error {error})");
        return error == 0;
    }

    // ---- The dock's side ----------------------------------------------------------------------

    internal interface IGuard : IDisposable
    {
        /// <summary>It has ended by itself: it went back, or it died.</summary>
        bool Over { get; }
        /// <summary>It still runs, and waits for Windows to let it go back.</summary>
        bool Trying { get; }
        /// <summary>The change is made: the seconds to keep it start now.</summary>
        void Applied();
        /// <summary>Tells it to keep or to go back and waits for it to end; its exit code, or null when it does not end.</summary>
        Task<int?> End(bool keep);
        /// <summary>For a session end, which cannot wait long: go back, and give it a moment; its exit code, or null when it still runs.</summary>
        int? GoBackNow();
    }

    private static bool _switching;
    private static IGuard? _guard;
    private static Action? _atSessionEnd;

    /// <summary>A trial of <paramref name="mode"/> from the Control Center.</summary>
    internal static Task<Outcome> Switch(Mode mode, Func<Func<bool>, bool> ask) =>
        Switch(mode, Set, () => (Query(ActivePaths), Current()), GuardProcess.Start, ask);

    /// <summary>
    /// Check, start the guard, change, ask. <paramref name="ask"/> shows the question (it is given "the guard is done already") and
    /// answers true for "Keep". The display calls run off the window thread: they take seconds. <paramref name="again"/> paces the
    /// dock's own way back while there is no access (a second).
    /// </summary>
    internal static async Task<Outcome> Switch(Mode mode, SetConfig set, Func<(Layout? Now, Mode? Previous)> read, Func<Task<IGuard?>> startGuard,
        Func<Func<bool>, bool> ask, Func<bool>? again = null)
    {
        // A guard that still waits for access gets the short "could not be changed", not silence.
        if (_switching) return _guard is { Trying: true } ? Outcome.NotChanged : Outcome.Ignored;
        _switching = true;
        try
        {
            var error = await Task.Run(() => set(null, Validate | (uint)mode));
            if (error != 0)
            {
                AppLog.Write($"Display mode: Windows refused {mode} (error {error})");
                return Outcome.NotChanged;
            }
            var before = await Task.Run(read);
            using var guard = await startGuard();
            if (guard is null) return Outcome.NotChanged;
            _guard = guard;
            _atSessionEnd = () =>
            {
                // Still running: not two ways back at once. Ended without saying it went back or kept: once, here, with no waiting.
                if (guard.GoBackNow() is not (null or Kept or WentBack)) GoBack(before, set);
            };
            error = await Task.Run(() =>
            {
                var result = set(null, Apply | (uint)mode);
                guard.Applied(); // here, not on the window thread: that one may be stuck
                return result;
            });
            if (error != 0) AppLog.Write($"Display mode: {mode} failed (error {error})");
            // Done before the change was: it went back first, and the late change may have undone that.
            var late = guard.Over;
            var keep = error == 0 && !late && ask(() => guard.Over);
            if (keep) _atSessionEnd = null; // nothing left to undo
            var code = await guard.End(keep);
            if (keep && code is not (WentBack or Failed)) return Outcome.Kept;
            // It has not ended because Windows gives it no access yet: it goes on by itself, also when the dock closes.
            if (code is null && guard.Trying) return error != 0 ? Outcome.NotChanged : Outcome.GoingBack;
            // Also when the guard was killed, crashed or hangs, the dock puts it back itself.
            again ??= () =>
            {
                Thread.Sleep(1000);
                return true;
            };
            var back = !late && code == WentBack || await Task.Run(() => GoBack(before, set, again));
            return !back ? Outcome.BackFailed : error != 0 ? Outcome.NotChanged : Outcome.WentBack;
        }
        finally
        {
            _guard = null;
            _atSessionEnd = null;
            _switching = false;
        }
    }

    /// <summary>The Windows session is ending: an unanswered change goes back before the guard is ended with everything else.</summary>
    internal static void GoBackNow() => _atSessionEnd?.Invoke();

    private sealed class GuardProcess(Process process, Signals signals) : IGuard
    {
        internal static Task<IGuard?> Start() => Task.Run<IGuard?>(() =>
        {
            var exe = Environment.ProcessPath;
            if (!ShortcutPolicy.Allowed(exe)) return null;
            var id = Guid.NewGuid().ToString("N");
            var signals = new Signals(id);
            Process? process = null;
            try
            {
                var start = new ProcessStartInfo(exe!) { UseShellExecute = false };
                foreach (var argument in new[] { GuardSwitch, Environment.ProcessId.ToString(), id }) start.ArgumentList.Add(argument);
                process = Process.Start(start);
                for (var wait = 0; process is not null && wait < 100 && !process.HasExited; wait++)
                    if (signals.Ready.WaitOne(100)) return new GuardProcess(process, signals);
                AppLog.Write("Display mode: the guard did not get ready, so nothing is changed");
                if (process is { HasExited: false }) process.Kill();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
            {
                AppLog.Write("Display mode: the guard could not start: " + ex.Message);
            }
            process?.Dispose();
            signals.Dispose();
            return null;
        });

        public bool Over => process.HasExited;

        public bool Trying => signals.Trying.WaitOne(0);

        public void Applied() => signals.Applied.Set();

        public async Task<int?> End(bool keep)
        {
            (keep ? signals.Keep : signals.Back).Set();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try { await process.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { return null; }
            return process.ExitCode;
        }

        public int? GoBackNow()
        {
            signals.Back.Set();
            return process.WaitForExit(3000) ? process.ExitCode : null;
        }

        // Only lets go of the handles: a guard that is still waiting goes on and puts the old setup back.
        public void Dispose()
        {
            process.Dispose();
            signals.Dispose();
        }
    }

    [DllImport("kernel32.dll")] private static extern bool SetProcessShutdownParameters(uint level, uint flags);
    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out int paths, out int modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref int paths, byte[] pathInfo, ref int modes, byte[] modeInfo, nint topology);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref int paths, byte[] pathInfo, ref int modes, byte[] modeInfo, out uint topology);
    [DllImport("user32.dll")] private static extern int SetDisplayConfig(int paths, byte[]? pathInfo, int modes, byte[]? modeInfo, uint flags);
}
