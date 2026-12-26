using System.Diagnostics;
using System.IO;
using System.Reflection;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Dockhaven Recovery puts the pointer back too. Its real reload is replaced before anything is called.</summary>
public class MouseToolsRecoveryTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;

    [Fact]
    public void RecoveryReloadsThePointersWhenANoteWasLeft()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-recovery-pointer-");
        var recovery = Compile(folder.FullName).GetType("Recovery")!;
        var reload = recovery.GetField("ReloadPointer", Hidden)!;
        var reloads = 0;
        var works = false;
        reload.SetValue(null, (Func<bool>)(() => { reloads++; return works; }));
        var restore = recovery.GetMethod("RestorePointer", Hidden)!;
        var note = Path.Combine(folder.FullName, CursorControl.JournalName);
        void Restore() => restore.Invoke(null, [note]);

        Assert.Equal(CursorControl.JournalName, recovery.GetField("PointerNote", Hidden)!.GetValue(null));
        Restore();
        Assert.Equal(0, reloads); // nothing was changed, nothing is reloaded

        File.WriteAllText(note, "changed");
        Restore();
        Assert.True(File.Exists(note)); // Windows refused: the note stays for the next try
        works = true;
        Restore();
        Assert.Equal(2, reloads);
        Assert.False(File.Exists(note));
        // The compiled file stays loaded and locked, so the temporary folder is left to Windows.
    }

    /// <summary>A hung dock cannot be ended: the pointer it hid comes back before anything waits for it. No real dock is asked.</summary>
    [Fact]
    public void RecoveryShowsThePointerBeforeItAsksTheDockToEnd()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-recovery-stop-");
        var recovery = Compile(folder.FullName).GetType("Recovery")!;
        var stop = recovery.GetMethod("StopDock", Hidden, [typeof(string), typeof(string)])!;
        var note = Path.Combine(folder.FullName, CursorControl.JournalName);
        File.WriteAllText(note, "changed");

        var name = @"Local\DockhavenTest-" + Guid.NewGuid().ToString("N");
        using var asked = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".Recovery.Exit");
        var dock = new Mutex(false, name);
        var ends = new Thread(() => { asked.WaitOne(TimeSpan.FromSeconds(10)); dock.Dispose(); }); // a dock that ends when asked
        ends.Start();
        var reloads = 0;
        var askedFirst = true;
        recovery.GetField("ReloadPointer", Hidden)!.SetValue(null, (Func<bool>)(() => { reloads++; askedFirst = asked.WaitOne(0); return true; }));

        using var guard = (Mutex)stop.Invoke(null, [name, note])!;
        ends.Join();
        Assert.Equal(1, reloads);
        Assert.False(askedFirst);
        Assert.True(asked.WaitOne(0));
        Assert.True(File.Exists(note)); // the dock may change the pointer again until it has ended: the note goes afterwards
    }

    private static Assembly Compile(string folder)
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        var library = Path.Combine(folder, Path.GetFileName(folder) + ".dll"); // its own name: a loaded one would be handed out instead
        var compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using var run = Process.Start(new ProcessStartInfo(compiler,
            $"/nologo /warnaserror /target:library /reference:System.Windows.Forms.dll \"/out:{library}\" \"{Path.Combine(root!, "Recovery", "Recovery.cs")}\"")
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var output = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        Assert.True(run.ExitCode == 0, output);
        return Assembly.LoadFrom(library);
    }
}
