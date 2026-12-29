using System.Globalization;
using System.IO;
using System.Text;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// The text expander between stand-ins: made-up keys go in through the one input hook (a fake Windows), what it types lands in a
/// document held here. No key reaches this PC, its clipboard is not read and no window is asked anything.
/// </summary>
public sealed class SnippetHostTests : IDisposable
{
    private const uint Shift = 0x10, Ctrl = 0x11, Alt = 0x12, Back = 0x08, Enter = 0x0D, Left = 0x25, Z = 'Z';
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-snippethost-");
    private readonly FakeHooks _hooks = new();
    private readonly Fake _pc = new();
    private readonly Queue<SnippetEvent> _pending = new();
    private readonly SnippetStore _store;
    private readonly SnippetHost _host;
    private SnippetsSettings? _settings = new() { Enabled = true };

    public SnippetHostTests()
    {
        _store = new(Path.Combine(_folder.FullName, "snippets.json"));
        _store.Save([new(";addr", "1 Main St"), new(";b", "<b>{cursor}</b>"), new("!!", "{clipboard}"), new(";مر", "مرحبا")]);
        _host = new(() => _settings, _store, _pc, _hooks.Host, _pending.Enqueue);
    }

    public void Dispose()
    {
        _host.Dispose();
        _hooks.Dispose();
        _folder.Delete(true);
    }

    private void Drain()
    {
        while (_pending.TryDequeue(out var next)) _host.Process(next);
    }

    /// <summary>One key down and up, as the person at the PC: a key the hook does not keep does its work in the document.</summary>
    private bool Press(uint vk, bool drain = true, uint flags = 0)
    {
        var swallowed = _hooks.Key(vk, flags: flags);
        if (!swallowed) _pc.Apply(vk);
        _hooks.Key(vk, up: true, flags: flags);
        if (drain) Drain();
        return swallowed;
    }

    private void Type(string text, bool drain = true)
    {
        foreach (var c in text) Press(Fake.KeyFor(c), drain);
    }

    private bool CtrlZ()
    {
        _pc.Held.Add(Ctrl);
        var swallowed = Press(Z, drain: false);
        _pc.Held.Remove(Ctrl);
        Drain();
        return swallowed;
    }

    [Fact]
    public void AKeywordBecomesItsText()
    {
        Type("to ;addr");
        Assert.Equal("to 1 Main St", _pc.Document);
    }

    [Fact]
    public void TheHooksAreThereOnlyWhileTheFeatureIsOnAndHasASnippet()
    {
        Assert.True(_hooks.Has(FakeHooks.Keyboard));
        Assert.True(_hooks.Has(FakeHooks.Mouse));
        _settings = new() { Enabled = false };
        _host.Sync();
        Assert.False(_hooks.Has(FakeHooks.Keyboard));
        Assert.False(_hooks.Has(FakeHooks.Mouse));
        _settings = new() { Enabled = true };
        _store.Save([]);
        Assert.False(_hooks.Has(FakeHooks.Keyboard));
        _store.Save([new(";x", "y")]); // the store tells the host
        Assert.True(_hooks.Has(FakeHooks.Keyboard));
        _settings = null;
        _host.Sync();
        Assert.False(_hooks.Has(FakeHooks.Keyboard));
    }

    [Fact]
    public void OffInstallsNothingAtAll()
    {
        using var hooks = new FakeHooks();
        var store = new SnippetStore(Path.Combine(_folder.FullName, "snippets.json"));
        using var host = new SnippetHost(() => null, store, _pc, hooks.Host);
        Assert.Equal(0, hooks.Installs);
    }

    [Fact]
    public void AfterItIsDisposedNothingBringsTheHookBack()
    {
        _host.Dispose();
        _host.Sync();
        Assert.False(_hooks.Has(FakeHooks.Keyboard));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)] // the check gives no answer
    public void NothingExpandsInAPasswordFieldOrWhenNobodyCanSay(bool? password)
    {
        _pc.Password = password;
        Type(";addr");
        Assert.Equal(";addr", _pc.Document);
        Assert.Equal(0, _pc.Sends);
    }

    [Theory]
    [InlineData("keepass", false)]
    [InlineData("KeePass", false)]
    [InlineData("bitwarden", false)]
    [InlineData("notepad", true)]
    [InlineData(null, false)] // unknown, Dockhaven itself, a program run as administrator, a full-screen app
    public void OnlyAProgramThatIsNotExcludedIsTypedInto(string? program, bool expands)
    {
        _settings = new() { Enabled = true, ExcludedApps = @"C:\Tools\KeePass.exe، bitwarden" };
        _host.Sync();
        _pc.ProgramName = program;
        Type(";addr");
        Assert.Equal(expands ? "1 Main St" : ";addr", _pc.Document);
    }

    [Fact]
    public void WhatIsTypedWhileTheCheckRunsStopsTheExpansion()
    {
        Type(";addr", drain: false);
        Press(Fake.KeyFor('x'), drain: false);
        Drain();
        Assert.Equal(";addrx", _pc.Document);
    }

    [Theory]
    [InlineData("click")]
    [InlineData("window")]
    [InlineData("left")]
    [InlineData("enter")]
    [InlineData("shortcut")]
    [InlineData("other program")]
    public void TheTypedTextIsForgotten(string how)
    {
        Type(";ad");
        switch (how)
        {
            case "click": _hooks.Point(0x201); _hooks.Point(0x202); break;
            case "window": _pc.Front = 2; break;
            case "left": _hooks.Key(Left); _hooks.Key(Left, up: true); break;
            case "enter": _hooks.Key(Enter); _hooks.Key(Enter, up: true); break;
            case "shortcut": _pc.Held.Add(Ctrl); _hooks.Key('V'); _hooks.Key('V', up: true); _pc.Held.Remove(Ctrl); break;
            default: _hooks.Key(0xE7, flags: 0x10); _hooks.Key(0xE7, up: true, flags: 0x10); break;
        }
        Drain();
        Type("dr");
        Assert.Equal(";addr", _pc.Document);
    }

    [Fact]
    public void KeysAnotherProgramTypesNeverExpand()
    {
        foreach (var c in ";addr") Press(Fake.KeyFor(c), flags: 0x10);
        Assert.Equal(";addr", _pc.Document);
    }

    [Fact]
    public void BackspaceTakesTheLastCharacterBack()
    {
        Type(";adx");
        Press(Back);
        Type("dr");
        Assert.Equal("1 Main St", _pc.Document);
    }

    [Fact]
    public void TheBufferIsAsLongAsTheLongestKeyword()
    {
        Type("a long sentence that goes on and on");
        Assert.Equal(";addr".Length, _host.Buffered);
    }

    [Fact]
    public void TheCharacterAfterADeadKeyIsNotGuessed()
    {
        Type(";ad");
        Press(Fake.DeadKey);
        Type("dr");
        Assert.DoesNotContain("Main", _pc.Document);
        Type(";addr"); // and the next word is read again
        Assert.EndsWith("1 Main St", _pc.Document);
    }

    [Fact]
    public void AltGrTypesACharacter()
    {
        _store.Save([new(";@", "me@example.org")]);
        Type(";");
        _pc.Held.UnionWith([Ctrl, Alt]);
        _hooks.Key(Fake.KeyFor('@'));
        _pc.Apply(Fake.KeyFor('@'));
        _hooks.Key(Fake.KeyFor('@'), up: true);
        _pc.OnWait = () => _pc.Held.Clear();
        Drain();
        Assert.Equal("me@example.org", _pc.Document);
    }

    [Fact]
    public void NothingIsTypedWhileAModifierIsStillHeld()
    {
        var waits = 0;
        _pc.OnWait = () => { if (++waits == 3) _pc.Held.Remove(Shift); };
        Type(";add");
        _pc.Held.Add(Shift);
        Type("r");
        Assert.Equal("1 Main St", _pc.Document);
        Assert.Equal(3, waits);
    }

    [Fact]
    public void AModifierThatStaysDownDropsTheExpansion()
    {
        _pc.Held.Add(Shift);
        Type(";addr");
        Assert.Equal(";addr", _pc.Document);
    }

    [Fact]
    public void CtrlZBringsTheKeywordBackOnce()
    {
        Type("to ;addr");
        Assert.True(CtrlZ());
        Assert.Equal("to ;addr", _pc.Document);
        Assert.False(CtrlZ()); // the app's own undo from here
    }

    [Fact]
    public void CtrlZWaitsForCtrlToBeReleased()
    {
        Type(";addr");
        _pc.Held.Add(Ctrl);
        _pc.OnWait = () =>
        {
            Assert.Equal("1 Main St", _pc.Document); // Ctrl+Backspace would delete whole words
            _pc.Held.Remove(Ctrl);
        };
        Assert.True(Press(Z));
        Assert.Equal(";addr", _pc.Document);
    }

    [Theory]
    [InlineData("key")]
    [InlineData("click")]
    [InlineData("window")]
    public void CtrlZBelongsToTheAppOnceSomethingElseHappened(string how)
    {
        Type(";addr");
        if (how == "key") Type("x");
        else if (how == "click") _hooks.Point(0x204);
        else _pc.Front = 2;
        Drain();
        var sends = _pc.Sends;
        Assert.False(CtrlZ());
        Assert.Equal(sends, _pc.Sends);
    }

    [Fact]
    public void TheCursorIsPlacedAndUndoStartsFromThere()
    {
        Type(";b");
        Assert.Equal("<b></b>", _pc.Document);
        Assert.Equal(3, _pc.Caret);
        CtrlZ();
        Assert.Equal(";b", _pc.Document);
        Assert.Equal(2, _pc.Caret);
    }

    [Fact]
    public void TheClipboardTextIsTypedWithItsLines()
    {
        _pc.ClipboardText = "a\r\nb 😀";
        Type("!!");
        Assert.Equal("a\nb 😀", _pc.Document);
        CtrlZ();
        Assert.Equal("!!", _pc.Document);
    }

    [Theory]
    [InlineData("notepad", Shift)]
    [InlineData("EXCEL", Alt)] // Shift+Enter leaves the cell there and types over the one above
    [InlineData("excel", Alt)]
    public void ANewLineIsTypedWithTheKeyThatStaysInTheField(string program, uint modifier)
    {
        _pc.ProgramName = program;
        _pc.ClipboardText = "one\ntwo\nthree";
        Type("!!");
        Assert.Equal("one\ntwo\nthree", _pc.Document);
        Assert.Equal(new[] { (ushort)modifier, (ushort)modifier }, _pc.EnterWith);
    }

    // In a right-to-left paragraph the arrows run the other way, whatever the snippet says, and then Ctrl+Z would
    // erase what was there before the snippet. Nobody can ask an app for the direction: with such a keyboard it is not sure.
    [Fact]
    public void WithARightToLeftKeyboardCtrlZIsLeftToTheAppOnceTheCursorWasMoved()
    {
        _pc.ArabicKeyboard = true;
        Type(";b");
        Assert.Equal(3, _pc.Caret);
        Assert.False(CtrlZ());
        _pc.Front = 2;
        _pc.Caret = _pc.Document.Length;
        Type(";addr"); // no arrow was pressed: nothing to be unsure about
        Assert.True(CtrlZ());
    }

    [Fact]
    public void WhereBackspaceCannotBeCountedCtrlZIsLeftToTheApp()
    {
        _pc.ClipboardText = "👨‍👩‍👧";
        Type("!!");
        Assert.False(CtrlZ());
    }


    /// <summary>A letter and its marks are one Backspace in some editors and several in others: nothing is counted then.</summary>
    [Theory]
    [InlineData("\u0645\u064E\u0631\u0652\u062D\u064E\u0628\u064B\u0627")] // Arabic with its vowel marks
    [InlineData("e\u0301")]
    [InlineData("\u0301 and on")] // joins the letter before the snippet
    public void WithCombiningMarksCtrlZIsLeftToTheApp(string text)
    {
        _pc.ClipboardText = text;
        Type("!!");
        Assert.False(CtrlZ());
    }
    [Fact]
    public void AKeywordInAnotherScriptExpands()
    {
        Type(";مر");
        Assert.Equal("مرحبا", _pc.Document);
    }

    [Fact]
    public void WhatWindowsRefusesToTypeCannotBeUndone()
    {
        _pc.Refuse = true;
        Type(";addr");
        Assert.False(CtrlZ());
    }

    /// <summary>Reading the layout is all it does: no key is sent and the keyboard state is left as it is.</summary>
    [Fact]
    public void TheRealKeyboardLayoutAnswers() => Assert.Contains(new SnippetWindows().Translate(0x20, 0x39, false, false, false), new[] { " ", "" });

    [Fact]
    public void AnotherSettingSavedInBetweenKeepsCtrlZ()
    {
        Type(";addr");
        _host.Sync();
        Assert.True(CtrlZ());
    }

    [Fact]
    public void TheHostsOwnThreadDoesTheWork()
    {
        using var hooks = new FakeHooks();
        using var typed = new ManualResetEventSlim();
        var pc = new Fake { Sent = typed.Set };
        using var host = new SnippetHost(() => _settings, _store, pc, hooks.Host);
        foreach (var c in ";addr")
        {
            hooks.Key(Fake.KeyFor(c));
            pc.Apply(Fake.KeyFor(c));
            hooks.Key(Fake.KeyFor(c), up: true);
        }
        Assert.True(typed.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal("1 Main St", pc.Document);
    }

    /// <summary>A keyboard, a window with a text field and the answers Windows would give.</summary>
    private sealed class Fake : ISnippetSystem
    {
        internal const uint DeadKey = 0xDE;
        private readonly StringBuilder _text = new();

        internal readonly HashSet<uint> Held = [];
        internal nint Front = 1;
        internal string? ProgramName = "notepad";
        internal bool? Password = false;
        internal string ClipboardText = "";
        internal bool Refuse, ArabicKeyboard;
        /// <summary>The modifier held at each Enter that was typed.</summary>
        internal readonly List<ushort> EnterWith = [];
        internal int Caret, Sends;
        internal Action? OnWait, Sent;

        internal string Document => _text.ToString();

        /// <summary>A virtual key that stands for a character, so it can never be taken for Enter or an arrow.</summary>
        internal static uint KeyFor(char c) => 0x1000u + c;

        /// <summary>What a key that reaches the window does there.</summary>
        internal void Apply(uint vk)
        {
            if (Held.Contains(Ctrl) && !Held.Contains(Alt)) return;
            if (vk == Back) Erase();
            else if (vk >= 0x1000) Insert(((char)(vk - 0x1000)).ToString());
        }

        private void Insert(string text)
        {
            _text.Insert(Caret, text);
            Caret += text.Length;
        }

        private void Erase()
        {
            if (Caret == 0) return;
            var count = Caret > 1 && char.IsLowSurrogate(_text[Caret - 1]) ? 2 : 1;
            _text.Remove(Caret -= count, count);
        }

        private void Move(bool right)
        {
            var starts = StringInfo.ParseCombiningCharacters(Document).Append(_text.Length).ToArray();
            Caret = right ? starts.FirstOrDefault(i => i > Caret, _text.Length) : starts.LastOrDefault(i => i < Caret);
        }

        public nint Window() => Front;
        public bool IsDown(int vk) => Held.Contains((uint)vk);
        public bool CapsLock() => false;
        public string? Translate(uint vk, uint scan, bool shift, bool altGr, bool caps) =>
            vk == DeadKey ? null : vk >= 0x1000 ? ((char)(vk - 0x1000)).ToString() : "";
        public string? Program(nint window) => ProgramName;
        public bool? IsPassword() => Password;
        public bool RightToLeftKeyboard() => ArabicKeyboard;
        public string Clipboard() => ClipboardText;
        public void Wait() => OnWait?.Invoke();
        public DateTime Now => new(2026, 3, 9, 14, 5, 0);

        public bool Send(WindowsStartKey.Input[] keys)
        {
            Sends++;
            if (Refuse) return false;
            ushort modifier = 0;
            foreach (var key in keys.Select(input => input.Data.Keyboard))
            {
                Assert.Equal(WindowsStartKey.InputMarker, (uint)key.Extra); // so the hooks of Dockhaven never see it
                if ((key.Flags & WindowsStartKey.KeyUp) != 0)
                {
                    if (key.VirtualKey == modifier) modifier = 0;
                    continue;
                }
                if ((key.Flags & 4) != 0) Insert(((char)key.Scan).ToString());
                else if (key.VirtualKey == Back) { Assert.DoesNotContain(Ctrl, Held); Erase(); }
                else if (key.VirtualKey == Enter) { EnterWith.Add(modifier); Insert("\n"); }
                else if (key.VirtualKey is (ushort)Left or 0x27) Move(right: key.VirtualKey == 0x27);
                else
                {
                    Assert.Contains(key.VirtualKey, new[] { (ushort)Shift, (ushort)Alt });
                    modifier = key.VirtualKey;
                }
            }
            Assert.Equal(0, modifier); // no modifier is left down
            Sent?.Invoke();
            return true;
        }
    }
}
