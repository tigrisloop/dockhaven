using Dockhaven.Services;

namespace Dockhaven.Tests;

public class ShortcutParsingTests
{
    private const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8;

    private static KeyChord Chord(string text) => KeyChord.TryParse(text, out var chord) ? chord : throw new Xunit.Sdk.XunitException("not a shortcut: " + text);

    [Theory]
    [InlineData("Alt+Shift+Space", Alt | Shift, 0x20)]
    [InlineData("Ctrl+Alt+Up", Ctrl | Alt, 0x26)]
    [InlineData("Ctrl+Alt+Shift+1", Ctrl | Alt | Shift, 0x31)]
    [InlineData("Win+Ctrl+K", Win | Ctrl, 0x4B)]
    [InlineData("F13", 0u, 0x7C)]
    [InlineData("Ctrl+NumPad7", Ctrl, 0x67)]
    [InlineData("Alt+OemComma", Alt, 0xBC)]
    public void AShortcutIsReadAndWrittenAsTheSameText(string text, uint modifiers, int key)
    {
        var chord = Chord(text);
        Assert.Equal((modifiers, key), (chord.Modifiers, chord.Key));
        Assert.Equal(text, chord.ToString());
    }

    [Theory]
    [InlineData("shift+control+alt+d", "Ctrl+Alt+Shift+D")]
    [InlineData(" Ctrl + Alt + down ", "Ctrl+Alt+Down")]
    public void CaseOrderAndSpacesDoNotMatter(string text, string canonical) => Assert.Equal(canonical, Chord(text).ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+Ctrl+A")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Hyper+A")]
    [InlineData("Ctrl+F25")]
    [InlineData("Ctrl+65")]
    public void WhatIsNotAShortcutIsRefused(string? text) => Assert.False(KeyChord.TryParse(text, out _));

    [Theory]
    [InlineData("A", "HotkeysNeedsModifier")]
    [InlineData("Shift+A", "HotkeysNeedsModifier")]
    [InlineData("F5", "HotkeysNeedsModifier")]
    [InlineData("Alt+Tab", "HotkeysReserved")]
    [InlineData("Alt+Shift+Tab", "HotkeysReserved")]
    [InlineData("Alt+F4", "HotkeysReserved")]
    [InlineData("Alt+Esc", "HotkeysReserved")]
    [InlineData("Ctrl+Esc", "HotkeysReserved")]
    [InlineData("Ctrl+Shift+Esc", "HotkeysReserved")]
    [InlineData("Ctrl+Alt+Delete", "HotkeysReserved")]
    [InlineData("Win+L", "HotkeysReserved")]
    [InlineData("Ctrl+C", "HotkeysEssential")]
    [InlineData("Ctrl+V", "HotkeysEssential")]
    [InlineData("Ctrl+Z", "HotkeysEssential")]
    public void KeysThatWouldBreakThePcCannotBeRecorded(string text, string why) => Assert.Equal(why, Chord(text).Refusal);

    [Theory]
    [InlineData("Alt+Shift+Space")]
    [InlineData("Ctrl+Alt+Up")]
    [InlineData("Ctrl+Shift+C")]
    [InlineData("F13")]
    [InlineData("Ctrl+F5")]
    public void OrdinaryShortcutsCanBeRecorded(string text) => Assert.Null(Chord(text).Refusal);

    [Theory]
    [InlineData("Ctrl+Alt+E", "HotkeysAltGr")]
    [InlineData("Ctrl+Alt+Shift+4", "HotkeysAltGr")]
    [InlineData("Ctrl+Alt+OemComma", "HotkeysAltGr")]
    [InlineData("Win+Shift+K", "HotkeysWinKey")]
    [InlineData("Alt+Space", "HotkeysWindowsUses")]
    [InlineData("Alt+PrintScreen", "HotkeysWindowsUses")]
    [InlineData("Ctrl+K", "HotkeysAppsUse")]
    [InlineData("Ctrl+Shift+K", "HotkeysAppsUse")]
    public void RiskyKeysAreWarnedAbout(string text, string warning) => Assert.Contains(warning, Chord(text).Warnings);

    [Theory]
    [InlineData("Alt+Shift+D")]
    [InlineData("Ctrl+Alt+Left")]
    [InlineData("Ctrl+Alt+F5")]
    public void ASafeShortcutHasNoWarning(string text) => Assert.Empty(Chord(text).Warnings);

    [Fact]
    public void ArrowsAreShownAsArrows()
    {
        Assert.Equal("Ctrl+Alt+↓", Chord("Ctrl+Alt+Down").Display);
        Assert.Equal("⌃⌥⇧1", Chord("Ctrl+Alt+Shift+1").Symbols);
    }
}
