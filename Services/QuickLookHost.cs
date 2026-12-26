using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Dockhaven.Files;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// Space in File Explorer or on the desktop opens the file preview. The hook only looks at the key and queues: it never keeps a
/// key from Windows. What is in front and what is selected is read on a thread of its own, which ends when the feature is off.
/// </summary>
internal sealed class QuickLookHost : IDisposable
{
    private const uint SpaceKey = 0x20, EscapeKey = 0x1B;
    /// <summary>A space this soon after a letter is part of a name being typed to find a file.</summary>
    private const long TypingPause = 1_000;
    /// <summary>A screen reader's key counts as held no longer than this: its release can go unseen (a lock, a Windows prompt).</summary>
    private const long HeldAtMost = 5_000;
    private const long Never = long.MinValue / 2;
    /// <summary>An answer later than this is no longer waited for by the person.</summary>
    private const long TooLate = 2_000;
    /// <summary>After this Explorer counts as hung: the thread is left to it and a new one asks.</summary>
    private const long GivenUp = 10_000;

    private readonly InputHooks _hooks;
    private readonly Func<nint> _front;
    private readonly Func<bool> _modifier;
    private readonly Func<long> _clock;
    private readonly Func<nint, string[]?> _read;
    private readonly Action<Action> _ui;
    private readonly Func<nint, string[], Action, Action> _open;
    private IDisposable? _listening;
    private volatile Worker? _worker;
    private volatile Action? _close; // closes the open preview; null when there is none
    private nint _source;            // the window the preview was opened from
    private string[] _shown = [];
    private long _typed = Never;
    // When Insert or Caps Lock went down; Narrator, NVDA and JAWS have commands with one of them and Space.
    private long _readerKey = Never;
    private bool _spaceDown;

    internal QuickLookHost(InputHooks? hooks = null)
        : this(hooks, GetForegroundWindow, ModifierDown, static () => Environment.TickCount64, ReadSelection, Post(Dispatcher.CurrentDispatcher), OpenPreview) { }

    internal QuickLookHost(InputHooks? hooks, Func<nint> front, Func<bool> modifier, Func<long> clock,
        Func<nint, string[]?> read, Action<Action> ui, Func<nint, string[], Action, Action> open)
    {
        _hooks = hooks ?? InputHooks.Shared;
        (_front, _modifier, _clock, _read, _ui, _open) = (front, modifier, clock, read, ui, open);
    }

    /// <summary>The thread that asks Explorer; none while the feature is off.</summary>
    internal Dispatcher? Reader => _worker?.Thread;

    /// <summary>Off means no hook and no thread.</summary>
    internal void Apply(QuickLookSettings? settings)
    {
        var on = settings?.Enabled == true;
        if (on == (_listening is not null)) return;
        if (on)
        {
            _spaceDown = false;
            _worker = new Worker();
            _listening = _hooks.Keyboard(OnKey);
            return;
        }
        _listening!.Dispose();
        _listening = null;
        _worker?.Stop();
        _worker = null;
        _close?.Invoke();
    }

    public void Dispose() => Apply(null);

    // On the hook thread: memory only.
    private bool OnKey(in HookKey key)
    {
        if (key.Vk == SpaceKey)
        {
            if (key.Up) _spaceDown = false;
            else if (!_spaceDown)
            {
                _spaceDown = true;
                if (_clock() - _typed > TypingPause && _clock() - _readerKey > HeldAtMost && !_modifier()) Look(_front(), _clock());
            }
        }
        // Followed here, not asked of Windows: a screen reader that swallows its key hides it there.
        else if (key.Vk is 0x2D or 0x14) _readerKey = key.Up ? Never : _clock();
        else if (!key.Up)
        {
            // Explorer may have kept the keyboard (Windows can refuse to move it): Esc there closes the preview too.
            if (key.Vk == EscapeKey) { if (_close is not null && _front() == _source) Leave(); }
            else if (Types(key.Vk)) _typed = _clock();
        }
        return false;
    }

    /// <summary>Backspace, digits, letters, the number pad, punctuation, an input method and typed Unicode.</summary>
    private static bool Types(uint vk) => vk is 0x08 or >= 0x30 and <= 0x5A or >= 0x60 and <= 0x6F
        or >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xE2 or 0xE5 or 0xE7;

    // Methods of their own, so that an ordinary key allocates nothing.
    private void Leave() => _ui(() => _close?.Invoke());

    private void Look(nint window, long pressed)
    {
        var worker = _worker;
        if (worker is null) return;
        var since = Interlocked.Read(ref worker.Since);
        if (since != 0)
        {
            if (pressed - since < GivenUp) return; // still waiting for Explorer: presses do not pile up
            worker.Stop();
            _worker = worker = new Worker();
        }
        Interlocked.Exchange(ref worker.Since, pressed);
        worker.Thread.BeginInvoke(() => Ask(worker, window, pressed));
    }

    // On the reading thread.
    private void Ask(Worker worker, nint window, long pressed)
    {
        try
        {
            if (_read(window) is { Length: > 0 } files && ReferenceEquals(worker, _worker) && _clock() - pressed <= TooLate)
                _ui(() => Show(window, files));
        }
        // Explorer can be closed or restarted at any moment; nothing it throws may take the dock down.
        catch (Exception ex) { AppLog.Write($"Quick Look could not read the selection: {ex.GetType().Name} 0x{ex.HResult:X8}"); }
        finally { Interlocked.Exchange(ref worker.Since, 0); }
    }

    // On the window thread.
    private void Show(nint window, string[] files)
    {
        if (_listening is null || _front() != window) return; // switched off, or the person moved on
        if (_close is { } close)
        {
            var same = _shown.SequenceEqual(files, StringComparer.OrdinalIgnoreCase);
            close();
            if (same) return;
        }
        (_source, _shown) = (window, files);
        Action? mine = null;
        mine = _open(window, files, () => { if (ReferenceEquals(_close, mine)) _close = null; });
        _close = mine;
    }

    /// <summary>Space closes the preview, as in macOS; on one of its buttons it presses the button, as everywhere in Windows.</summary>
    internal static bool ClosesPreview(Key key, ModifierKeys modifiers, bool repeat, bool onButton) =>
        key == Key.Space && modifiers == ModifierKeys.None && !repeat && !onButton;

    /// <summary>A thread that may call Explorer: single-threaded apartment, with a message loop.</summary>
    private sealed class Worker
    {
        internal long Since; // when the reading in progress was asked for; 0 while there is none
        internal Dispatcher Thread { get; }

        internal Worker()
        {
            var ready = new TaskCompletionSource<Dispatcher>();
            var thread = new Thread(() =>
            {
                ready.SetResult(Dispatcher.CurrentDispatcher);
                Dispatcher.Run();
            }) { IsBackground = true, Name = "Dockhaven Quick Look" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Thread = ready.Task.GetAwaiter().GetResult();
        }

        /// <summary>Ends the thread once it is free: one that waits for a hung Explorer ends when that answers or goes.</summary>
        internal void Stop() => Thread.BeginInvokeShutdown(DispatcherPriority.Background);
    }

    private static Action<Action> Post(Dispatcher window) => action => window.BeginInvoke(action);

    // Shift, Ctrl, Alt and the two Windows keys: with one of them Space means something else.
    private static bool ModifierDown() => GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0
        || GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0;

    private static string[]? ReadSelection(nint window) =>
        ExplorerSelection.Read(window) is { Length: > 0 } files && !PeekHoldsSpace() ? files : null;

    private static Action OpenPreview(nint from, string[] files, Action closed)
    {
        var preview = new FilePreviewWindow(null, files);
        preview.PreviewKeyDown += (_, e) =>
        {
            if (!ClosesPreview(e.Key, Keyboard.Modifiers, e.IsRepeat, e.OriginalSource is ButtonBase)) return;
            e.Handled = true;
            preview.Close();
        };
        // Back to where Space was pressed, but only when the preview still has the keyboard.
        preview.Closing += (_, _) => { if (preview.IsActive) SetForegroundWindow(from); };
        preview.Closed += (_, _) => closed();
        preview.Show();
        Front(new WindowInteropHelper(preview).Handle, from);
        preview.Activate();
        return preview.Close;
    }

    /// <summary>
    /// Windows lets a program in the background take the keyboard only while it shares the input of the window in front.
    /// A hung window is left alone: sharing with it would hang the dock too.
    /// </summary>
    private static void Front(nint preview, nint inFront)
    {
        var theirs = GetWindowThreadProcessId(inFront, out _);
        var mine = GetCurrentThreadId();
        var shared = theirs != 0 && theirs != mine && !IsHungAppWindow(inFront) && AttachThreadInput(mine, theirs, true);
        try { SetForegroundWindow(preview); }
        finally { if (shared) AttachThreadInput(mine, theirs, false); }
    }

    /// <summary>Whether PowerToys on this PC takes Space for Peek.</summary>
    internal static bool PeekHoldsSpace()
    {
        var running = Process.GetProcessesByName("PowerToys");
        foreach (var process in running) process.Dispose();
        return running.Length > 0 && PeekHoldsSpace(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys"), true);
    }

    internal static bool PeekHoldsSpace(string powerToys, bool running) =>
        PeekHoldsSpace(Text(Path.Combine(powerToys, "settings.json")), Text(Path.Combine(powerToys, "Peek", "settings.json")), running);

    // Null when there is no file, empty when it cannot be read.
    private static string? Text(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 1024 * 1024) return "";
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>
    /// Whether PowerToys Peek opens on Space: PowerToys runs, Peek is on, and its Space option is on. The two texts are its
    /// settings.json and Peek\settings.json, null when there is no such file. Read the way Peek reads them: no settings of its
    /// own mean the option is on, settings without the option mean off. A damaged file counts as on.
    /// </summary>
    internal static bool PeekHoldsSpace(string? general, string? peek, bool running)
    {
        if (!running) return false;
        if (Find(general, "enabled", "Peek") is { ValueKind: JsonValueKind.False }) return false;
        if (peek is null) return true;
        try
        {
            using var document = JsonDocument.Parse(peek);
            if (document.RootElement is { ValueKind: JsonValueKind.Object } root && !root.EnumerateObject().Any()) return true;
        }
        catch (JsonException) { return true; }
        return Find(peek, "properties", "EnableSpaceToActivate", "value") is { ValueKind: JsonValueKind.True };
    }

    private static JsonElement? Find(string? json, params string[] path)
    {
        if (json is null) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var node = document.RootElement;
            foreach (var name in path)
                if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(name, out node)) return null;
            return node.Clone();
        }
        catch (JsonException) { return null; }
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint window);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
