using System.Windows.Automation;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>What is made of Windows' answers. Nothing here asks Windows anything.</summary>
public sealed class SnippetWindowsTests
{
    [Theory]
    [InlineData(true, "Edit", null, null, true)]
    [InlineData(true, "Document", true, true, true)]
    [InlineData(false, "Edit", false, null, false)]     // a text box
    [InlineData(false, "Edit", null, null, false)]      // a text box that does not say
    [InlineData(false, "Edit", true, null, null)]       // a read-only one: keys would go to the program
    [InlineData(false, "Document", null, false, false)] // an editor
    [InlineData(false, "Custom", false, null, false)]
    [InlineData(false, "Document", true, null, null)]   // a web page, also the answer before a browser knows its fields
    [InlineData(false, "Document", null, true, null)]
    [InlineData(false, "Document", false, true, null)]  // two answers that differ: not sure
    [InlineData(false, "Edit", false, true, null)]
    [InlineData(false, "Document", null, null, null)]   // nobody says it can be written to
    [InlineData(false, "Pane", null, null, null)]
    public void OnlyAFieldThatCanBeWrittenToIsSurelyNoPasswordField(bool password, string type, bool? value, bool? text, bool? expected)
    {
        var control = type switch
        {
            "Edit" => ControlType.Edit, "Document" => ControlType.Document, "Custom" => ControlType.Custom, _ => ControlType.Pane
        };
        Assert.Equal(expected, SnippetWindows.Answer(password, control, value, text));
    }

    [Theory]
    [InlineData(0x0409, "d", false)] // English
    [InlineData(0x041F, "d", false)] // Turkish
    [InlineData(0x0401, "ش", false)] // Arabic
    [InlineData(0x0804, "d", true)]  // Chinese
    [InlineData(0x0411, "d", true)]  // Japanese
    [InlineData(0x0412, "d", true)]  // Korean
    [InlineData(0x042A, "d", true)]  // Vietnamese Telex: "dd" becomes one letter
    [InlineData(0x045E, "k", true)]  // Amharic
    [InlineData(0x0473, "k", true)]  // Tigrinya
    [InlineData(0x0478, "k", true)]  // Yi
    [InlineData(0x0439, "n", true)]  // Hindi Phonetic: the Latin letters are composed
    [InlineData(0x0439, "न", false)] // Hindi Traditional types its own script
    [InlineData(0x0439, ";", false)]
    [InlineData(0x0445, "n", true)]  // Bangla
    [InlineData(0x0446, "n", true)]  // Punjabi
    [InlineData(0x0447, "n", true)]  // Gujarati
    [InlineData(0x0448, "n", true)]  // Odia
    [InlineData(0x0849, "n", true)]  // Tamil (Sri Lanka)
    [InlineData(0x044A, "n", true)]  // Telugu
    [InlineData(0x044B, "n", true)]  // Kannada
    [InlineData(0x044C, "n", true)]  // Malayalam
    [InlineData(0x044E, "n", true)]  // Marathi
    [InlineData(0x0461, "n", true)]  // Nepali
    [InlineData(0x4009, "n", false)] // English (India)
    public void KeysAnInputMethodComposesAreNotRead(int language, string typed, bool composes) =>
        Assert.Equal(composes, SnippetWindows.Composes(language, typed));

    [Theory]
    [InlineData(0x0401, true)]  // Arabic
    [InlineData(0x3801, true)]  // Arabic (U.A.E.)
    [InlineData(0x040D, true)]  // Hebrew
    [InlineData(0x0420, true)]  // Urdu
    [InlineData(0x0429, true)]  // Persian
    [InlineData(0x0409, false)]
    [InlineData(0x041F, false)]
    public void RightToLeftKeyboardsAreKnown(int language, bool expected) => Assert.Equal(expected, SnippetWindows.RightToLeft(language));

    [Theory]
    [InlineData("notepad", "", "notepad")]
    [InlineData("ApplicationFrameHost", @"C:\Program Files\WindowsApps\Contoso\Vault.exe", "Vault")]
    [InlineData("applicationframehost", @"C:\Apps\Vault.exe", "Vault")]
    [InlineData("ApplicationFrameHost", "", null)] // the app is not told: nothing expands there
    public void AStoreAppIsNamedByTheProgramInsideItsFrame(string process, string app, string? expected) =>
        Assert.Equal(expected, SnippetWindows.Hosted(process, () => app));
}
