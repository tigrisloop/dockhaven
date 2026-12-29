using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using Dockhaven.Models;

namespace Dockhaven.Services;

internal enum SnippetKind : byte { Key, Forget, Undo }

[Flags]
internal enum SnippetHeld : byte { None = 0, Shift = 1, Ctrl = 2, Alt = 4, Win = 8 }

/// <summary>What the hook hands to the thread that does the work. <paramref name="Turn"/> counts what the person did: a later
/// number means something else has happened since.</summary>
internal readonly record struct SnippetEvent(SnippetKind Kind, int Turn, nint Window = 0, uint Vk = 0, uint Scan = 0,
    SnippetHeld Held = default, bool Caps = false, SnippetUndo? Undo = null);

/// <summary>The last expansion, so that Ctrl+Z can take it back.</summary>
internal sealed record SnippetUndo(nint Window, int Turn, string Keyword, string Text, int CursorBack);

/// <summary>
/// Expands keywords while "Text snippets" is on and there is a snippet; otherwise there is no hook and no thread. The hook
/// only notes each key and keeps one Ctrl+Z after an expansion; everything else happens on a thread of its own. What is typed
/// stays in memory, no longer than the longest keyword, and is written nowhere.
/// </summary>
internal sealed class SnippetHost : IDisposable
{
    private const uint Injected = 0x10;
    private readonly Func<SnippetsSettings?> _settings;
    private readonly SnippetStore _store;
    private readonly ISnippetSystem _system;
    private readonly InputHooks _hooks;
    private readonly Action<SnippetEvent>? _post;
    private volatile Config _config = new([], [], 0);
    private IDisposable? _keyboard, _mouse;
    private volatile BlockingCollection<SnippetEvent>? _queue;
    private volatile SnippetUndo? _undo;
    private int _turn;
    private bool _holdingZ; // the hook thread's
    private bool _disposed;

    // The working thread's; the lock covers the moment after a restart, when the old thread may still be finishing.
    private readonly StringBuilder _typed = new();
    private nint _typedIn;
    private bool _dead;

    private sealed record Config(IReadOnlyList<Snippet> Snippets, string[] Excluded, int Longest);

    /// <param name="post">Null: a thread of the host's own takes the events. A test takes them itself.</param>
    internal SnippetHost(Func<SnippetsSettings?> settings, SnippetStore store, ISnippetSystem? system = null, InputHooks? hooks = null,
        Action<SnippetEvent>? post = null)
    {
        _settings = settings;
        _store = store;
        _system = system ?? new SnippetWindows();
        _hooks = hooks ?? InputHooks.Shared;
        _post = post;
        _store.Changed += Sync;
        Sync();
    }

    internal int Buffered => _typed.Length;

    /// <summary>Call when the settings have changed.</summary>
    internal void Sync()
    {
        if (_disposed) return; // the settings can still change while Dockhaven is closing
        var settings = _settings();
        var snippets = settings?.Enabled == true ? _store.All : [];
        if (snippets.Count == 0)
        {
            Stop();
            return;
        }
        var excluded = settings!.ExcludedApps.Split([',', '،'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(name => Path.GetFileNameWithoutExtension(name)).ToArray();
        _config = new(snippets, excluded, snippets.Max(snippet => snippet.Keyword.Length));
        if (_keyboard is not null) return;
        if (_post is null)
        {
            var queue = _queue = [];
            var thread = new Thread(() => Work(queue)) { IsBackground = true, Name = "Dockhaven snippets" };
            thread.SetApartmentState(ApartmentState.STA); // the clipboard wants it
            thread.Start();
        }
        _keyboard = _hooks.Keyboard(OnKey);
        _mouse = _hooks.Mouse(OnMouse);
    }

    private void Stop()
    {
        if (_keyboard is null) return;
        _keyboard.Dispose();
        _mouse!.Dispose();
        _keyboard = _mouse = null;
        _holdingZ = false;
        _undo = null;
        Forget();
        var queue = _queue;
        _queue = null;
        queue?.CompleteAdding();
    }

    public void Dispose()
    {
        _disposed = true;
        _store.Changed -= Sync;
        Stop();
    }

    private void Post(in SnippetEvent next)
    {
        if (_post is { } post) post(next);
        else if (_queue is { IsAddingCompleted: false } queue) queue.Add(next);
    }

    // On the hook thread.
    private bool OnKey(in HookKey key)
    {
        var vk = key.Vk;
        if (key.Up)
        {
            if (vk != 'Z' || !_holdingZ) return false;
            _holdingZ = false;
            return true;
        }
        if (vk is 0x10 or 0x11 or 0x12 or 0x14 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5)) return false; // a modifier types nothing
        if ((key.Flags & Injected) != 0)
        {
            Forget(); // another program types: that never expands anything
            return false;
        }
        if (vk == 'Z' && _holdingZ) return true; // held down

        var held = (_system.IsDown(0x10) ? SnippetHeld.Shift : 0) | (_system.IsDown(0x11) ? SnippetHeld.Ctrl : 0)
            | (_system.IsDown(0x12) ? SnippetHeld.Alt : 0) | (_system.IsDown(0x5B) || _system.IsDown(0x5C) ? SnippetHeld.Win : 0);
        var window = _system.Window();
        if (vk == 'Z' && held == SnippetHeld.Ctrl && _undo is { } undo && undo.Turn == Volatile.Read(ref _turn) && undo.Window == window)
        {
            _undo = null;
            _holdingZ = true;
            Post(new(SnippetKind.Undo, undo.Turn, window, Undo: undo));
            return true;
        }
        Post(new(SnippetKind.Key, Interlocked.Increment(ref _turn), window, vk, key.Scan, held, _system.CapsLock()));
        return false;
    }

    // On the hook thread. A press of a button may move the cursor.
    private bool OnMouse(in HookMouse mouse)
    {
        if (mouse.Message is 0x201 or 0x204 or 0x207 or 0x20B) Forget();
        return false;
    }

    private void Forget() => Post(new(SnippetKind.Forget, Interlocked.Increment(ref _turn)));

    private void Work(BlockingCollection<SnippetEvent> queue)
    {
        foreach (var next in queue.GetConsumingEnumerable())
        {
            try { Process(next); }
            catch (Exception ex) { AppLog.Write("Snippets: " + ex.GetType().Name); } // never the message: it could hold typed text
        }
    }

    internal void Process(SnippetEvent next)
    {
        lock (_typed)
        {
            if (next.Undo is { } undo)
            {
                Restore(undo);
                return;
            }
            if (next.Kind == SnippetKind.Forget || next.Window != _typedIn)
            {
                _typed.Clear();
                _dead = false;
            }
            if (next.Kind == SnippetKind.Forget) return;
            _typedIn = next.Window;
            if (Read(next) && SnippetRules.Match(_config.Snippets, _typed.ToString()) is { } snippet) Expand(snippet, next);
        }
    }

    /// <summary>Keeps up with what the key does to the text before the cursor. True when it added a character.</summary>
    private bool Read(in SnippetEvent next)
    {
        var (shift, ctrl, alt) = ((next.Held & SnippetHeld.Shift) != 0, (next.Held & SnippetHeld.Ctrl) != 0, (next.Held & SnippetHeld.Alt) != 0);
        // Ctrl with Alt is AltGr, which types characters; either alone is a shortcut. Tab, Enter, Escape, arrows and the like move on.
        if ((next.Held & SnippetHeld.Win) != 0 || ctrl != alt || next.Vk is 0x09 or 0x0D or 0x1B or (>= 0x21 and <= 0x2F) || ctrl && next.Vk == 0x08)
        {
            _typed.Clear();
            return false;
        }
        if (next.Vk == 0x08)
        {
            if (_typed.Length > 0) _typed.Length -= _typed.Length > 1 && char.IsLowSurrogate(_typed[^1]) ? 2 : 1;
            return false;
        }
        var text = _system.Translate(next.Vk, next.Scan, shift, altGr: ctrl && alt, next.Caps);
        if (text is null or "" || text.Any(char.IsControl) || _dead)
        {
            _typed.Clear();
            _dead = text is null; // what follows a dead key may be composed with it: it is not guessed
            return false;
        }
        _typed.Append(text);
        if (_typed.Length > _config.Longest) _typed.Remove(0, _typed.Length - _config.Longest);
        return true;
    }

    private void Expand(Snippet snippet, in SnippetEvent next)
    {
        _typed.Clear();
        if (next.Turn != Volatile.Read(ref _turn) || _system.Program(next.Window) is not { } program
            || _config.Excluded.Contains(program, StringComparer.OrdinalIgnoreCase)
            || _system.IsPassword() != false // no answer is a no
            || SnippetRules.Expand(snippet.Text, _system.Now, CultureInfo.CurrentCulture, _system.Clipboard) is not { } made
            || !Ready(next.Turn, next.Window)
            || !_system.Send(Keys(0, Runes(snippet.Keyword), made.Text, made.CursorBack,
                altEnter: program.Equals("EXCEL", StringComparison.OrdinalIgnoreCase)))) return;
        // In a right-to-left paragraph the arrows run the other way, and undo would erase what is not from the snippet.
        if (Countable(made.Text) && (made.CursorBack == 0 || !_system.RightToLeftKeyboard()))
            _undo = new(next.Window, next.Turn, snippet.Keyword, made.Text, made.CursorBack);
    }

    private void Restore(SnippetUndo undo)
    {
        _typed.Clear();
        if (Ready(undo.Turn, undo.Window)) _system.Send(Keys(undo.CursorBack, Runes(undo.Text), undo.Keyword, 0));
    }

    /// <summary>
    /// Waits for Shift, Ctrl, Alt and Win to be up (with them held, Backspace and the arrows do other things). False when the
    /// person did something else meanwhile, or holds on for five seconds.
    /// </summary>
    private bool Ready(int turn, nint window)
    {
        for (var tries = 0; tries < 250; tries++)
        {
            if (turn != Volatile.Read(ref _turn) || _system.Window() != window) return false;
            if (!_system.IsDown(0x10) && !_system.IsDown(0x11) && !_system.IsDown(0x12) && !_system.IsDown(0x5B) && !_system.IsDown(0x5C))
                return true;
            _system.Wait();
        }
        return false;
    }

    private static int Runes(string text) => text.EnumerateRunes().Count();

    /// <summary>
    /// Apps disagree how many Backspaces a sign made of several takes (a joined emoji, a flag, a letter with its marks): there
    /// Ctrl+Z is left to the app. The letter in front is the text before the snippet, which a leading mark would join.
    /// </summary>
    private static bool Countable(string text) => new StringInfo("a" + text).LengthInTextElements == Runes(text) + 1;

    /// <summary>The keys that go right, erase, type and go left again, marked as Dockhaven's own.</summary>
    private static WindowsStartKey.Input[] Keys(int right, int erase, string text, int left, bool altEnter = false)
    {
        const uint Unicode = 4;
        var keys = new List<WindowsStartKey.Input>();

        void Tap(ushort key, uint scan, uint flags = 0, int times = 1)
        {
            for (var i = 0; i < times; i++)
            {
                keys.Add(WindowsStartKey.Key(key, flags, scan));
                keys.Add(WindowsStartKey.Key(key, flags | WindowsStartKey.KeyUp, scan));
            }
        }

        Tap(0x27, 0x4D, WindowsStartKey.Extended, right);
        Tap(0x08, 0x0E, times: erase);
        foreach (var c in text)
        {
            if (c != '\n')
            {
                Tap(0, c, Unicode);
                continue;
            }
            // Shift+Enter makes a new line where Enter would send the message. In an Excel cell it leaves the cell: Alt+Enter.
            var (modifier, scan) = altEnter ? ((ushort)0x12, (ushort)0x38) : ((ushort)0x10, (ushort)0x2A);
            keys.Add(WindowsStartKey.Key(modifier, 0, scan));
            Tap(0x0D, 0x1C);
            keys.Add(WindowsStartKey.Key(modifier, WindowsStartKey.KeyUp, scan));
        }
        Tap(0x25, 0x4B, WindowsStartKey.Extended, left);
        return [.. keys];
    }
}
