using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class KeyboardLayoutsTests
{
    [Theory]
    [InlineData(0x0409, "EN")]
    [InlineData(0x041F, "TR")]
    [InlineData(0x0401, "ع")]
    [InlineData(0x0801, "ع")]
    public void LabelIsShortAndArabicUsesAin(int languageId, string expected) => Assert.Equal(expected, KeyboardLayouts.Label(languageId));

    [Fact]
    public void UnknownLanguageGetsPlaceholder() => Assert.Equal("??", KeyboardLayouts.Label(0x7F7F));

    [Fact]
    public void LanguageIdIsTheLowWord() => Assert.Equal(0x0409, KeyboardLayouts.LanguageId(unchecked((nint)0x04090409)));

    [Fact]
    public void NextWrapsAround()
    {
        nint[] list = [1, 2, 3];
        Assert.Equal((nint)2, KeyboardLayouts.Next(list, 1));
        Assert.Equal((nint)1, KeyboardLayouts.Next(list, 3));
    }

    [Fact]
    public void NextFromUnknownLayoutGoesToFirst() => Assert.Equal((nint)1, KeyboardLayouts.Next([1, 2], 99));

    [Fact]
    public void NextIsNullWithOneLayout()
    {
        Assert.Null(KeyboardLayouts.Next([1], 1));
        Assert.Null(KeyboardLayouts.Next([], 1));
    }
}
